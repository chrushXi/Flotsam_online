using System.Buffers;
using System.Diagnostics;
using System.IO.Pipelines;
using System.Net;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Connections;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace FlotsamCoop;
public sealed partial class PortServer:IDisposable
{
    readonly WebApplication app;
    readonly Ocean ocean;
    readonly X509Certificate2 cert;
    readonly WebPanel web;
    readonly CancellationTokenSource stopping=new();
    readonly SaveQueue checkpoints;
    
    public int Port {get;private set;}
    public string Pin=>Wire.Hash(cert.RawData);
    public PortServer(Ocean ocean,string dir,string ip,int port,bool lan=false){
        this.ocean=ocean;var path=Path.Combine(dir,"server.pfx");
        if(!File.Exists(path)){
            using var k=RSA.Create(3072);var r=new CertificateRequest("CN=flotsam.local",k,HashAlgorithmName.SHA256,RSASignaturePadding.Pkcs1);
            var san=new SubjectAlternativeNameBuilder();san.AddDnsName("flotsam.local");san.AddIpAddress(IPAddress.Loopback);r.CertificateExtensions.Add(san.Build());
            using var tmp=r.CreateSelfSigned(DateTimeOffset.UtcNow.AddHours(-1),DateTimeOffset.UtcNow.AddYears(5));
            Program.Private(path,tmp.Export(X509ContentType.Pfx));}
        cert=X509CertificateLoader.LoadPkcs12FromFile(path,null,OperatingSystem.IsWindows()?X509KeyStorageFlags.DefaultKeySet:X509KeyStorageFlags.EphemeralKeySet);
        if(lan||File.Exists(Path.Combine(dir,"admin.hash")))web=new WebPanel(dir,ocean,lan);
        var builder=WebApplication.CreateSlimBuilder(new WebApplicationOptions{Args=[],ContentRootPath=dir,ApplicationName=typeof(PortServer).Assembly.GetName().Name});
        builder.Logging.ClearProviders();builder.WebHost.ConfigureKestrel(o=>{
            o.AddServerHeader=false;o.Limits.MaxRequestBodySize=65536;o.Limits.KeepAliveTimeout=TimeSpan.FromSeconds(30);
            o.Limits.RequestHeadersTimeout=TimeSpan.FromSeconds(12);
            o.Listen(IPAddress.Parse(ip),port,listen=>{
                listen.Protocols=HttpProtocols.Http1;
                listen.Use(next=>async c=>{
                    try{
                        int first=await Peek(c.Transport.Input,c.ConnectionClosed);
                        if(first==22){await next(c);return;}
                        if(web!=null&&first=='G'){
                            const string page="<!doctype html><meta charset=utf-8><title>Shared Sea</title><script>location.replace('https://'+location.host+'/')</script>请用 HTTPS 访问管理端";
                            var headers="HTTP/1.1 200 OK\r\nCache-Control: no-store\r\nContent-Type: text/html; charset=utf-8\r\nConnection: close\r\nContent-Length: "+Encoding.UTF8.GetByteCount(page)+"\r\n\r\n";
                            await c.Transport.Output.WriteAsync(Encoding.UTF8.GetBytes(headers+page));}
                    }catch(Exception ex)when(ex is IOException or OperationCanceledException or AuthenticationException or ObjectDisposedException){}
                });
                listen.UseHttps(cert,https=>{https.SslProtocols=SslProtocols.Tls12|SslProtocols.Tls13;https.HandshakeTimeout=TimeSpan.FromSeconds(10);});
                listen.Use(next=>async c=>{
                    int first=await Peek(c.Transport.Input,c.ConnectionClosed);
                    if(first!=0){if(first>0&&web!=null)await next(c);return;}
                    await Game(c);
                });
            });
        });
        app=builder.Build();checkpoints=new SaveQueue(ocean);
        if(web!=null)app.UseWebSockets(new WebSocketOptions{KeepAliveInterval=TimeSpan.FromSeconds(20)});
        app.Run(ctx=>web==null?Task.CompletedTask:web.Dispatch(ctx,stopping.Token));
    }
    static async Task<int> Peek(PipeReader reader,CancellationToken token){
        using var limit=CancellationTokenSource.CreateLinkedTokenSource(token);limit.CancelAfter(10000);
        var result=await reader.ReadAsync(limit.Token);var data=result.Buffer;
        int value=data.IsEmpty?-1:data.FirstSpan[0];reader.AdvanceTo(data.Start,data.Start);return value;
    }
    public void Start(){app.StartAsync().GetAwaiter().GetResult();Port=new Uri(app.Urls.Single()).Port;}
    static async Task<Request> Read(Stream stream,int max,CancellationToken token){
        byte[] head=new byte[4];await stream.ReadExactlyAsync(head,token);int n=System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(head);
        if(n<2||n>max)throw new InvalidDataException();var data=new byte[n];await stream.ReadExactlyAsync(data,token);
        return Wire.Parse<Request>(new UTF8Encoding(false,true).GetString(data))??throw new InvalidDataException();
    }
    static async Task Send(Stream stream,Reply reply,CancellationToken token){
        var bytes=Encoding.UTF8.GetBytes(Wire.Json(reply));if(bytes.Length>Wire.MaxFrame)throw new InvalidDataException();
        // One TLS write per frame, so the length prefix never waits on a separate packet.
        var frame=new byte[bytes.Length+4];System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(frame,bytes.Length);
        bytes.CopyTo(frame,4);await stream.WriteAsync(frame,token);
    }
    Reply Login(Ocean.Seat seat,Request req,IPAddress ip){
        Reply welcome;
        lock(failures){
            int failed=failures.GetValueOrDefault(ip);
            welcome=failed>=6?new Reply{Error="该 IP 已锁定至服务重启"}:ocean.Login(seat,req,IPAddress.IsLoopback(ip));
            if(welcome.Error=="房间密码有误"){
                failures[ip]=++failed;
            }else if(welcome.Error==null)failures.Remove(ip);
        }
        return welcome;
    }
    // The main socket remains strictly ordered. Only opted-in clients get intermediate frames.
    static async Task<Reply> WithProgress(Task<Reply> work,bool enabled,Stream output,CancellationToken token){
        if(!enabled)return await work;
        try{
            while(!work.IsCompleted){
                try{return await work.WaitAsync(TimeSpan.FromMilliseconds(1500),token);}
                catch(TimeoutException){
                    if(work.IsCompleted)break;
                    await Send(output,new Reply{Waiting=true},token);
                }
            }
            return await work;
        }catch{
            // Finish any already admitted mutation before the seat can be released or reused.
            if(!work.IsCompleted)try{await work;}catch{}
            throw;
        }
    }
    async Task Game(ConnectionContext c){
        string phase="hello";var seat=new Ocean.Seat();var ip=((IPEndPoint)c.RemoteEndPoint).Address;
        using var deadline=CancellationTokenSource.CreateLinkedTokenSource(c.ConnectionClosed,stopping.Token);
        var token=deadline.Token;var input=c.Transport.Input.AsStream(true);var output=c.Transport.Output.AsStream(true);
        try{
            deadline.CancelAfter(10000);var req=await Read(input,4096,token);ocean.Identify(seat,ip,req);
            phase=req.Op=="motion"?"motion":"login";if(req.Op=="motion"){await Motion(input,output,req,seat.Ip,deadline);return;}
            if(req.Op=="ping"){await Send(output,ocean.Banned(seat.Ip)?new Reply{Error="该 IP 已被封禁"}:new Reply{Notice="pong",Count=ocean.Online,Capacity=ocean.Limit},token);return;}
            deadline.CancelAfter(Wire.WaitLimitSeconds*1000);
            var welcome=await WithProgress(Task.Run(()=>Login(seat,req,ip)),req.Progress,output,token);
            if(welcome.Error!=null)ocean.Log("auth",$"{ip} · {welcome.Error}");
            if(welcome.Error!=null)await Task.Delay(250,token);
            await Send(output,welcome,token);if(welcome.Error!=null)return;
            var bucket=Stopwatch.StartNew();int count=0;
            Task<bool> changed=null;
            while(!token.IsCancellationRequested){
                phase="read";deadline.CancelAfter(150000);
                var incoming=Read(input,Wire.MaxFrame,token);
                // Only this loop writes to the stream. A push cannot interrupt a response or progress frame.
                if(seat.Live)while(!incoming.IsCompleted){
                    changed??=seat.Changed.WaitAsync(1000,token);
                    if(await Task.WhenAny(incoming,changed)==incoming)break;
                    await changed;changed=null;
                    var update=ocean.Push(seat,out var busy);
                    // A signal often arrives just before the mutating transaction releases its lock.
                    // Keep the notification pending and yield to any inbound request during contention.
                    for(int delay=8;busy;delay=Math.Min(120,delay*2)){
                        if(await Task.WhenAny(incoming,Task.Delay(delay,token))==incoming){seat.Wake();break;}
                        token.ThrowIfCancellationRequested();update=ocean.Push(seat,out busy);
                    }
                    if(update==null)continue;
                    await Send(output,update,token);
                    if(update.Error!=null)return;
                }
                var q=await incoming;if(q.Op=="bye")break;
                if(bucket.ElapsedMilliseconds>=1000){count=0;bucket.Restart();}if(++count>120)break;
                phase=q.Op switch{"save"=>"save","poll"=>"poll","state"=>"state","stage"=>"stage",_=>"request"};
                deadline.CancelAfter(Wire.WaitLimitSeconds*1000);
                var started=Stopwatch.GetTimestamp();
                var work=q.Op is "save" or "seed" or "stage"
                    ?checkpoints.Commit(seat,q,token):Task.Run(()=>ocean.Handle(seat,q));
                var reply=await WithProgress(work,q.Progress,output,token);
                var ms=(int)Stopwatch.GetElapsedTime(started).TotalMilliseconds;
                if(q.Op is "poll" or "state")reply.ServerMs=ms;
                if(ms>=500)ocean.Runtime("WARN",$"{phase} processing {ms} ms");
                phase+="/send";await Send(output,reply,token);
                if(seat.ClosedReason!=null)break;
            }
        }catch(Exception e)when(e is IOException or OperationCanceledException or ObjectDisposedException){if(phase!="motion"&&!stopping.IsCancellationRequested&&e is not EndOfStreamException)await ocean.WebLog("network",$"{ip} · {phase} · {e.GetType().Name}");}
        catch(Exception e){ocean.Log("error","联机请求 · "+e.GetType().Name);}
        finally{deadline.Cancel();ocean.Leave(seat);}
    }
    public void Dispose(){stopping.Cancel();using var t=new CancellationTokenSource(5000);try{app.StopAsync(t.Token).GetAwaiter().GetResult();}catch(OperationCanceledException){}app.DisposeAsync().AsTask().GetAwaiter().GetResult();web?.Dispose();checkpoints.Dispose();cert.Dispose();stopping.Dispose();}
    // Room and management failures have independent, process-lifetime lockouts.
    readonly Dictionary<IPAddress,int> failures=new();
}
