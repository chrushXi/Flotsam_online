using System.Net;
using System.Text;
using System.Security.Cryptography;
namespace FlotsamCoop;

public sealed partial class Ocean
{
    public void Identify(Seat session,IPAddress address,Request req){
        if(address.IsIPv4MappedToIPv6)address=address.MapToIPv4();
        session.Ip=address.ToString();
    }
    public bool Banned(string ip){lock(this)return ip!=null&&db.One("SELECT 1 FROM bans WHERE ip=$0",ip)!=null;}
    static long Now=>DateTimeOffset.UtcNow.ToUnixTimeSeconds();
    long lastSample;
    public int Online{get{lock(this)return ships.Values.Count(s=>s.Seat is {Worker:false});}}
    public void Sample(double cpu,double mem){lock(this){
        if(Now-lastSample<10)return;lastSample=Now;Runtime("STATS",$"online={Online} saves={ships.Count} cpu={cpu}% memory={mem}%");
        journal.Measure(world,lastSample,new(0,elapsed,cpu,mem,Online,Math.Round(Environment.WorkingSet/1048576d,1)));
    }}
    internal ValueTask WebLog(string kind,string message){
        var id=Volatile.Read(ref world);Runtime(kind.ToUpperInvariant(),message);
        return journal.Log(id,Now,kind,message);
    }
    public void Log(string kind,string message){lock(this){
        Runtime(kind.ToUpperInvariant(),message);
        db.Exec("INSERT INTO events(stamp,kind,message) VALUES($0,$1,$2)",Now,kind,message);
        db.Exec("DELETE FROM events WHERE seq <= (SELECT MAX(seq) FROM events)-100000");
    }}
    // Derive context from the stored event alone. No headers, new device data or input secrets.
    public sealed record Entry(long seq,long stamp,string kind,string message){
        public string observed=>kind switch{
            "auth" when message.StartsWith("管理登录未通过 · ",StringComparison.Ordinal)=>"提交管理登录请求",
            "auth" when message.EndsWith(" · 房间密码有误",StringComparison.Ordinal)=>"提交房间登录请求",
            "decoy"=>"模拟页面操作", _=>null};
        public string intent=>observed==null?null:kind=="auth"?"可能尝试登录，原因不明":
            message.Contains(" · save · ")||message.Contains(" · kick · ")?"可能尝试更改模拟设置":
            message.Contains(" · overview · ")||message.Contains(" · players · ")||message.Contains(" · stock · ")||message.Contains(" · logs · ")||message.Contains(" · settings · ")?"可能查看模拟数据":"无法确认";
        public string os=>observed==null?null:"未记录";
        public string Export()=> $"{DateTimeOffset.FromUnixTimeSeconds(stamp):O} [{kind}] {message.Replace('\n',' ')}"+
            (observed==null?"":$" | 观察到的操作 · {observed} | 意图（推测） · {intent} | 操作系统 · {os}");
    }
    public List<Entry> Events(string type,string text,long from,long to,int limit,string category=null){lock(this)return ReadEvents(db,type,text,from,to,limit,category);}
    static List<Entry> ReadEvents(Store db,string type,string text,long from,long to,int limit,string category)=>db.Rows("SELECT seq,stamp,kind,message FROM events WHERE ($5='' OR ($5='game')=(kind IN ('inventory','collect','pickup','bonus','gift','trade','adjust','stock','death'))) AND ($0='' OR kind=$0) AND instr(lower(message),lower($1))>0 AND stamp BETWEEN $2 AND $3 ORDER BY seq DESC LIMIT $4",r=>new Entry(r.GetInt64(0),r.GetInt64(1),r.GetString(2),r.GetString(3)),type??"",text??"",from,to,Math.Clamp(limit,1,10000),category??"");
    string Ip(Ship s)=>s.Seat is {Worker:false}?s.Seat.Ip:db.One("SELECT ip FROM addresses WHERE id=$0",s.Id) as string;
    List<StockChange> Changes(string player=null)=>ReadChanges(db,player);
    static List<StockChange> ReadChanges(Store db,string player=null)=>db.Rows("SELECT id,player,item,quantity,status,created FROM changes WHERE $0 IS NULL OR (player=$0 AND status IN ('queued','sent')) ORDER BY created "+(player==null?"DESC,rowid DESC LIMIT 300":"ASC,rowid ASC LIMIT 1"),r=>new StockChange{Id=r.GetString(0),Player=r.GetString(1),Item=r.GetString(2),Quantity=r.GetInt32(3),Status=r.GetString(4),Created=r.GetInt64(5)},player);
    StockChange Assign(Seat seat){
        var change=Changes(seat.Id).FirstOrDefault();if(change==null)return null;
        if(seat.Assigned==null){seat.Assigned=change.Id;db.Exec("UPDATE changes SET status='sent' WHERE id=$0",change.Id);}
        return change;
    }
    AdminView View(bool includeRoom)=>new AdminView{Room=includeRoom?room:null,Capacity=Limit,ResourceMultiplier=multiplier,Rules=Rules(),
        Incidents=includeRoom?Events("guard","",0,long.MaxValue,4).Select(e=>e.message).ToArray():null,
        Players=ships.Values.OrderBy(s=>s.Slot).Select(s=>new AdminPlayer{Id=s.Id,Name=s.Name,Ip=Ip(s),Slot=s.Slot,MotionHz=s.Seat?.Peer?.Rate??0,Online=s.Seat is {Worker:false},Worker=s.Seat?.Worker==true,Dead=s.Dead,Stock=s.State?.Stock??new(),Population=s.State?.Population??0,Day=(int)WorldDay,Ping=s.State?.PingMs??0,Updated=Convert.ToInt64(db.One("SELECT updated FROM ships WHERE id=$0",s.Id))}).ToArray(),
        Bans=db.Rows("SELECT ip,note,since FROM bans ORDER BY since DESC",r=>new Ban{Ip=r.GetString(0),Note=r.GetString(1),Since=r.GetInt64(2)}).ToArray(),Changes=includeRoom?null:Changes().ToArray()};
    void Disconnect(Ship s,string why){if(s.Seat is {} seat){seat.ClosedReason=why;Leave(seat);}}
    void ResetWorld(){
        var id=Guid.NewGuid().ToString("N");var n=RandomNumberGenerator.GetInt32(1,int.MaxValue);
        db.Atomic(()=>{
            db.Exec("DELETE FROM earnings; DELETE FROM away; DELETE FROM navigation; DELETE FROM industry; DELETE FROM density; DELETE FROM options; DELETE FROM bonus; DELETE FROM ships; DELETE FROM addresses; DELETE FROM tiles; DELETE FROM archive; DELETE FROM trades; DELETE FROM claimed; DELETE FROM changes; DELETE FROM bans; DELETE FROM samples; DELETE FROM invites; DELETE FROM events; DELETE FROM sqlite_sequence;");
            db.Exec("UPDATE ocean SET world=$0,seed=$1,elapsed=0,template=NULL",id,n);
        });
        foreach(var s in ships.Values)if(s.Seat!=null){s.Seat.Peer?.Close();s.Seat.ClosedReason="海域已重置，请重新加入";s.Seat.Ship=null;s.Seat=null;}
        lock(output)output.Clear();multiplier=1;ReadRules();ships.Clear();reservations.Clear();workers.Clear();returning.Clear();deals.Clear();initializer=null;RefreshPeers();world=id;seed=n;elapsed=0;template=null;speed=1;lastSample=0;
        db.Exec("PRAGMA wal_checkpoint(TRUNCATE)");
    }
    static bool ValidName(string n)=>ValidText(n,24)&&!n.Any(c=>char.GetUnicodeCategory(c)==System.Globalization.UnicodeCategory.Format);
    public Reply Manage(ManageCommand q,string source=null){lock(this){
        if(switching)return Error("正在切换世界");
        if(q?.Action==null)return Error("请选择操作");
        var ids=(q.Ids??[]).Distinct().ToArray();var value=q.Value??"";
        if(ids.Length>500||ids.Any(id=>!ValidText(id,120)))return Error("选择无效");
        var selected=ships.Values.Where(s=>ids.Contains(s.Id)).ToArray();
        var action=q.Action;string notice="已完成";
        switch(action){
        case "view":return new(){Admin=View(true)};
        case "freeze":case "thaw":
            bool freeze=action=="freeze";
            if(freeze==(speed==0))return new(){Notice=freeze?"世界已冻结":"世界已运行"};
            int desired=freeze?0:Math.Clamp(Convert.ToInt32(db.One("SELECT value FROM options WHERE name='resumeSpeed'")??1),1,3);
            db.Atomic(()=>{
                if(freeze)db.Exec("INSERT OR REPLACE INTO options VALUES('resumeSpeed',$0)",speed);
                db.Exec("INSERT OR REPLACE INTO options VALUES('clock',$0)",desired);
                db.Exec("UPDATE ocean SET elapsed=$0",elapsed);
            });
            speed=desired;notice=freeze?"世界已冻结":"世界已解冻";break;
        case "rules":
            if(!ChangeRules(q.Rules))return Error("资源 1–25 倍，自动存档 10–86400 秒，保留 1–200 份，策略 0–3，人数不能为负");
            notice=$"海域设置已更新 · 采集 {multiplier}× · 漂浮点 {debris}× · 资源岛 {islands}× · 保存 {saveSeconds} 秒 · 反作弊 {PolicyName[policy]} · 在线上限 {Limit} · 航速 {speed} · 蜜罐 {Honeypot}";break;
        case "multiplier":
            if(q.Quantity is <1 or >25)return Error("全图采集倍率应为 1 到 25 的整数");
            db.Exec("INSERT OR REPLACE INTO options VALUES('multiplier',$0)",q.Quantity);
            multiplier=q.Quantity;notice="全图采集倍率已设为 "+multiplier+"×";break;
        case "password":
            if(value.Length<8||value.Length>80||value.Trim()!=value||value.Any(char.IsControl))return Error("口令需为 8 到 80 个字符，首尾不能有空格");
            Program.WritePrivate(Path.Combine(folder,"room.key"),value);room=value;password=Wire.Hash(value);notice="房间口令已更新";break;
        case "reset":
            if(archiveGate.CurrentCount==0)return Error("世界存档操作进行中");
            if(q.Confirm!="RESET")return Error("请确认重置");ResetWorld();notice="海域已重置";break;
        case "kick":case "ban":case "unban":
            if(ids.Length==0||ids.Any(i=>!IPAddress.TryParse(i,out _)))return Error("请选择有效 IP");
            var addresses=ids.Select(i=>IPAddress.Parse(i).ToString()).ToHashSet();
            if(action!="unban"&&addresses.Any(i=>IPAddress.IsLoopback(IPAddress.Parse(i))))return Error("不能以回环地址封锁本机");
            if(action=="ban"&&q.Note?.Length>100)return Error("备注过长");
            db.Atomic(()=>{foreach(var ip in addresses){if(action=="ban")db.Exec("INSERT OR REPLACE INTO bans VALUES($0,$1,$2)",ip,q.Note??"",Now);if(action=="unban")db.Exec("DELETE FROM bans WHERE ip=$0",ip);}});
            if(action!="unban")foreach(var s in ships.Values.Where(s=>s.Seat is {Worker:false}&&addresses.Contains(s.Seat.Ip)).ToArray())Disconnect(s,action=="ban"?"该 IP 已被封禁":"管理员已将你移出服务器");
            notice=action=="kick"?"已移出":action=="ban"?"已封禁":"已解除封禁";break;
        case "rename":case "invite":
            var name=value.Normalize(NormalizationForm.FormKC).Trim();
            if(!ValidName(name)||ships.Values.Any(s=>s.Name.Equals(name,StringComparison.OrdinalIgnoreCase)))return Error("昵称无效或已被使用");
            if(action=="invite"){if(Convert.ToInt32(db.One("SELECT COUNT(*) FROM invites"))>=100)return Error("预留列表已满");db.Exec("INSERT OR IGNORE INTO invites VALUES($0,$1)",name,Now);notice="已添加待加入昵称";break;}
            if(selected.Length!=1||selected[0].Seat!=null)return Error("请选择一名离线玩家");
            db.Exec("UPDATE ships SET name=$0 WHERE id=$1",name,selected[0].Id);selected[0].Name=name;break;
        case "uninvite":db.Atomic(()=>{foreach(var key in ids)db.Exec("DELETE FROM invites WHERE name=$0",key);});break;
        case "delete":
            if(q.Confirm!="DELETE"||selected.Length==0||selected.Length!=ids.Length||selected.Any(s=>s.Seat!=null))return Error("只能删除已确认的离线浮城");
            db.Atomic(()=>{foreach(var s in selected)db.Exec("DELETE FROM earnings WHERE trip IN (SELECT id FROM away WHERE ship=$0); DELETE FROM away WHERE ship=$0; DELETE FROM navigation WHERE ship=$0; DELETE FROM industry WHERE ship=$0; DELETE FROM bonus WHERE player=$0; DELETE FROM ships WHERE id=$0; DELETE FROM archive WHERE ship=$0; DELETE FROM addresses WHERE id=$0; DELETE FROM changes WHERE player=$0",s.Id);});
            foreach(var s in selected){ships.Remove(s.Id);workers.Remove(s.Id);returning.Remove(s.Id);}break;
        case "stock":case "editStock":
            if(!ValidText(q.Item,120)||q.Quantity is 0 or >99 or < -99)return Error("请选择物品和 1 至 99 的增减量");
            if(action=="editStock"){
                if(ids.Length!=1||db.One("SELECT 1 FROM changes WHERE id=$0 AND status='queued'",ids[0])==null)return Error("只能修改等待中的任务");
                db.Exec("UPDATE changes SET item=$0,quantity=$1 WHERE id=$2",q.Item,q.Quantity,ids[0]);break;
            }
            if(selected.Length==0||selected.Length!=ids.Length||selected.Any(s=>s.Dead||s.Data==null||Convert.ToInt32(db.One("SELECT COUNT(*) FROM changes WHERE player=$0 AND status IN ('queued','sent')",s.Id))>=30))return Error("请选择有效浮城，最多 30 个待办");
            db.Atomic(()=>{foreach(var s in selected)db.Exec("INSERT INTO changes VALUES($0,$1,$2,$3,'queued',$4)",Guid.NewGuid().ToString("N"),s.Id,q.Item,q.Quantity,Now);});notice="已排队，等待浮城确认";break;
        case "cancelStock":
            if(ids.Any(id=>db.One("SELECT 1 FROM changes WHERE id=$0 AND status='sent'",id)!=null))return Error("任务执行中");
            db.Atomic(()=>{foreach(var id in ids)db.Exec("DELETE FROM changes WHERE id=$0",id);});break;
        case "logDelete":
            if(q.Confirm!="DELETE"||ids.Length==0)return Error("请选择日志并确认");db.Atomic(()=>{foreach(var id in ids)db.Exec("DELETE FROM events WHERE seq=$0 AND kind<>'admin'",id);});break;
        case "note":if(!ValidText(value,200))return Error("请填写备注");Log("note",value);break;
        case "editNote":if(ids.Length!=1||!ValidText(value,200))return Error("请选择一条备注");db.Exec("UPDATE events SET message=$0 WHERE seq=$1 AND kind='note'",value,ids[0]);break;
        default:return Error("无法执行该操作");
        }
        if(action=="stock"){foreach(var ship in selected)ship.Seat?.Wake();}
        else if(action is "editStock" or "cancelStock" or "rules" or "freeze" or "thaw" or "multiplier")WakeFleet();
        if(action is "stock" or "editStock")Log("stock",$"{action} · {string.Join(", ",selected.Select(s=>s.Name))} · {ItemTitle(q.Item)} · {q.Quantity:+0;-0}");
        Log("admin",(source??"local")+" · "+action+" · "+string.Join(",",ids.Take(12))+" · "+notice);return new(){Notice=notice};
    }}
}
