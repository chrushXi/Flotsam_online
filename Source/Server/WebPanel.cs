using System.Net;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Http;
using Newtonsoft.Json;
namespace FlotsamCoop;

sealed partial class WebPanel
{
    readonly Ocean ocean;readonly string folder;
    sealed record Session(long until,string ip) {
        // IDs live for the full login, including reconnects. Never evict an ID and accept it again.
        public readonly HashSet<Guid> Commands=new();
    }
    readonly Dictionary<string,Session> sessions=new();
    // A lockout never mints a real cookie. The isolated preview has no access to management handlers.
    readonly Dictionary<string,int> attempts=new();
    readonly Dictionary<string,int> previews=new();
    readonly HashSet<string> checking=new();
    async Task SignIn(HttpContext c,string ip,string value,CookieOptions cookie){
        int failures;bool acquired;
        lock(attempts){failures=attempts.GetValueOrDefault(ip);acquired=checking.Add(ip);}
        if(!acquired){await Fail(c,429,"请稍后再试");return;}
        try{
            if(failures>=6){
                bool preview=false;
                lock(attempts)if(ocean.Honeypot&&failures==6){attempts[ip]=7;previews[ip]=0;preview=true;}
                if(preview){c.Response.Cookies.Delete(Cookie,cookie);await ocean.WebLog("decoy","隔离演示 · "+ip);await Json(c,new{preview=true});return;}
                await Fail(c,429,"该 IP 已锁定至服务重启");return;
            }
            if(!signing.Wait(0)){await Fail(c,429,"请稍后再试");return;}
            bool ok;try{ok=Verify(value);}finally{signing.Release();}
            if(!ok){
                lock(attempts)attempts[ip]=++failures;
                await ocean.WebLog("auth",$"管理登录未通过 · {ip} · {failures}/6");
                await Fail(c,401,"管理密码错误");return;
            }
            lock(attempts)attempts.Remove(ip);
            string key=Wire.RandomKey();lock(sessions){while(sessions.Count>=32)sessions.Remove(sessions.MinBy(x=>x.Value.until).Key);sessions[key]=new(Now+14400,ip);}
            c.Response.Cookies.Append(Cookie,key,cookie);await ocean.WebLog("auth","管理登录 · "+ip);await Json(c,new{ok=true});
        }finally{lock(attempts)checking.Remove(ip);}
    }
    async Task Preview(HttpContext c,string ip,string action){
        int step=-1;
        lock(attempts){if(ocean.Honeypot&&previews.TryGetValue(ip,out int n)&&n<5){step=previews[ip]=n+1;if(step==5)previews.Remove(ip);}}
        if(step<0){await Fail(c,403,"请登录");return;}
        string operation=action switch{"overview" or "players" or "stock" or "logs" or "settings" or "save" or "kick" or "logout"=>action,_=>"other"};
        await ocean.WebLog("decoy",$"{ip} · {operation} · {step}/5");await Json(c,new{end=step==5});
    }
    readonly SemaphoreSlim signing=new(2);
    readonly Dictionary<string,byte[]> assets=new();
    const string Cookie="__Host-Sea";
    static long Now=>DateTimeOffset.UtcNow.ToUnixTimeSeconds();
    readonly bool localSetup;
    public WebPanel(string dir,Ocean world,bool lan=false){localSetup=lan;folder=dir;ocean=world;this.reader=new Ocean.AdminReader(world);
        var assembly=typeof(WebPanel).Assembly;
        foreach(string path in assembly.GetManifestResourceNames().Where(n=>n.Contains(".Console."))){
            using var src=assembly.GetManifestResourceStream(path);using var bytes=new MemoryStream();src.CopyTo(bytes);assets["/"+path.Split(".Console.")[1]]=bytes.ToArray();}
    }
    static byte[] Derive(string value,byte[] salt)=>Rfc2898DeriveBytes.Pbkdf2(value,salt,600000,HashAlgorithmName.SHA256,32);
    public static void SetAdmin(string dir,string value){
        if(value==null||value.Length is <12 or >128||value.Any(char.IsControl)||value!=value.Trim())throw new InvalidDataException("管理密码需为 12 到 128 个字符");
        if(File.Exists(Path.Combine(dir,"room.key"))&&File.ReadAllText(Path.Combine(dir,"room.key")).Trim()==value)throw new InvalidDataException("请使用独立管理密码");
        var salt=RandomNumberGenerator.GetBytes(16);Program.WritePrivate(Path.Combine(dir,"admin.hash"),Convert.ToBase64String(salt)+"."+Convert.ToBase64String(Derive(value,salt)));
    }
    bool Verify(string value){if(value==null||value.Length is <12 or >128)return false;
        var pair=File.ReadAllText(Path.Combine(folder,"admin.hash")).Trim().Split('.');
        return CryptographicOperations.FixedTimeEquals(Convert.FromBase64String(pair[1]),Derive(value,Convert.FromBase64String(pair[0])));}
    static async Task Json(HttpContext c,object value,int status=200){c.Response.StatusCode=status;c.Response.ContentType="application/json; charset=utf-8";await c.Response.WriteAsync(Wire.Json(value));}
    static Task Fail(HttpContext c,int status,string value)=>Json(c,new{error=value},status);
    public async Task Serve(HttpContext c){
        var h=c.Response.Headers;h.CacheControl="no-store";h["Content-Security-Policy"]="default-src 'self'; object-src 'none'; base-uri 'none'; form-action 'self'; frame-ancestors 'none'";
        h["Referrer-Policy"]="no-referrer";h["X-Content-Type-Options"]="nosniff";h["X-Frame-Options"]="DENY";
        var req=c.Request;var path=req.Path.Value;string ip=c.Connection.RemoteIpAddress?.ToString()??"";
        try{
            if(req.Method=="GET"&&assets.TryGetValue(path=="/"?"/index.html":path,out var file)){
                c.Response.ContentType=path.EndsWith(".json")?"application/json; charset=utf-8":path.EndsWith(".js")?"text/javascript; charset=utf-8":path.EndsWith(".css")?"text/css; charset=utf-8":path.EndsWith(".png")?"image/png":"text/html; charset=utf-8";
                await c.Response.Body.WriteAsync(file);return;}
            if(!path.StartsWith("/api/")){await Fail(c,404,"无此页面");return;}
            if(path=="/api/live"){await Live(c,ip);return;}
            if(req.Method!="POST"||!req.HasJsonContentType()||req.Headers["X-Sea"]!="1"||req.Headers.TryGetValue("Origin",out var origin)&&origin!="https://"+req.Host.Value){await Fail(c,403,"请求来源不符");return;}
            var token=req.Cookies[Cookie]??"";bool valid=Valid(token,ip);
            if(localSetup&&!File.Exists(Path.Combine(folder,"admin.hash"))){
                if(!IPAddress.IsLoopback(c.Connection.RemoteIpAddress)||!IPAddress.TryParse(req.Host.Host,out var host)||!IPAddress.IsLoopback(host)){await Fail(c,403,"请先在服务器本机初始化管理密码");return;}
                if(path!="/api/setup"){await Json(c,new{setup=true});return;}
                using var body=new StreamReader(req.Body,Encoding.UTF8);var init=Wire.Parse<ManageCommand>(await body.ReadToEndAsync(c.RequestAborted));
                lock(sessions){if(File.Exists(Path.Combine(folder,"admin.hash")))throw new InvalidDataException("已初始化");SetAdmin(folder,init?.Value);}
                await ocean.WebLog("admin","本机初始化管理密码");await Json(c,new{ok=true});return;
            }
            if(path is not ("/api/login" or "/api/preview")&&!valid){await Fail(c,401,"请登录");return;}
            using var bodyReader=new StreamReader(req.Body,Encoding.UTF8);var q=Wire.Parse<ManageCommand>(await bodyReader.ReadToEndAsync(c.RequestAborted))??new();
            var cookie=new CookieOptions{HttpOnly=true,Secure=true,SameSite=SameSiteMode.Strict,Path="/",MaxAge=TimeSpan.FromHours(4)};
            if(path=="/api/login"){await SignIn(c,ip,q.Value,cookie);return;}
            if(path=="/api/preview"){await Preview(c,ip,q.Action);return;}
            if(path=="/api/runtime"){await Json(c,ocean.Tail(q.From,q.Value));return;}
            if(path=="/api/logout"){lock(sessions)sessions.Remove(token);await ocean.WebLog("auth","管理登出 · "+ip);c.Response.Cookies.Delete(Cookie,cookie);await Json(c,new{ok=true});return;}
            if(path=="/api/dashboard"){
                var page=IsPage(q.Category)?q.Category:"bootstrap";
                await Json(c,reader.Dashboard(q.Quantity>0?q.Quantity:60,page));return;
            }
            if(path is "/api/logs" or "/api/export"){
                var data=reader.Events(q.Item,q.Value,q.From,q.To>0?q.To:long.MaxValue,path.EndsWith("export")?10000:500,q.Category);
                if(path.EndsWith("export")){h.ContentDisposition="attachment; filename=shared-sea.log";c.Response.ContentType="text/plain; charset=utf-8";
                    await c.Response.WriteAsync(string.Join("\n",data.Select(e=>e.Export())));}
                else await Json(c,data);return;}
            if(path!="/api/manage"){await Fail(c,404,"无此页面");return;}
            if(q.Action=="adminPassword"){
                if(!Verify(q.Note)){await ocean.WebLog("auth","原密码有误 · "+ip);await Fail(c,400,"原密码有误");return;}
                SetAdmin(folder,q.Value);lock(sessions)sessions.Clear();await ocean.WebLog("admin","管理密码已更改");await Json(c,new{ok=true});return;}
            if(q.Action=="password"&&Verify(q.Value)){await Fail(c,400,"请使用独立房间口令");return;}
            if(q.Action=="worldList"){await Json(c,ocean.Archives());return;}
            var reply=await Execute(q,token,ip);
            if(reply.Error!=null){await Fail(c,400,reply.Error);return;}
            await Json(c,reply);
        }catch(Exception e)when(e is InvalidDataException or JsonException or ArgumentException or BadHttpRequestException){await Fail(c,400,e is InvalidDataException?e.Message:"输入格式无效");}
        catch(Exception e)when(e is not OperationCanceledException){ocean.Runtime("ERROR","管理请求 · "+e.GetType().Name);if(!c.Response.HasStarted)await Fail(c,500,"操作失败");}
    }
}

