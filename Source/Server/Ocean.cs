using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace FlotsamCoop;

public sealed partial class Ocean : IDisposable
{
    internal sealed class Ship
    {
        public string Id,Name,Identity,Extra;
        public byte[] Data;
        public bool Dead;
        public int Slot;
        internal double IdleTime;
        internal bool NoFactory;
        internal long Occupation;
        public Fleet State;
        public Waypoint[] Marks;
        public Seat Seat;
    }
    public sealed class Seat
    {
        internal Ship Ship;
        internal bool Worker,GiveUp,Active,Reset;
        internal string Notice,Ip,ClosedReason;
        
        internal bool CanSync,Live,Subscribed;
        internal int StreamCursor;
        internal readonly SemaphoreSlim Changed=new(0,1);
        internal void Wake(){if(!Live)return;lock(Changed)if(Changed.CurrentCount==0)Changed.Release();}
        internal int WorldAuto;
        internal string Awaiting;
        internal Dictionary<string,Fleet> Offline=new();
        internal string Assigned;
        internal long LastChat;
        internal string MotionKey=Wire.RandomKey();
        internal MotionPeer Peer;
        internal long LastViolation,LastPosition;
        internal int Jumps;
        internal float PrevX,PrevZ;
        internal Queue<ChatLine> Messages=new();
        internal DateTime Last=DateTime.UtcNow;
        internal HashSet<string> Pending=new(),RecentlyReleased=new();
        public string Id=>Ship?.Id;
    }
    sealed class Exchange
    {
        public Trade Deal;
        public DateTime Until=DateTime.UtcNow.AddSeconds(60);
        public Dictionary<string,Request> Staged=new();
        public bool Has(string id)=>Deal.A==id||Deal.B==id;
    }
    readonly Store db;
    readonly JournalWriter journal;
    readonly Dictionary<string,Ship> ships=new();
    readonly Dictionary<string,Seat> reservations=new();
    readonly Dictionary<string,(string key,DateTime expiry)> workers=new();
    readonly Dictionary<string,DateTime> returning=new();
    readonly Dictionary<string,Exchange> deals=new();
    string password,world,room;
    readonly string folder;
    int seed,multiplier;
    byte[] template;
    double elapsed;
    int speed=1;
    string initializer;
    readonly int initialLimit;readonly bool simulation;
    public int Limit {get;private set;}
    public volatile bool Busy,Stopping;
    public int Count{get{lock(this)return ships.Count;}}
    public bool HasConnections{get{lock(this)return ships.Values.Any(s=>s.Seat!=null);}}
    public int Speed=>speed;
    public long WorldDay=>1+(long)(elapsed/Wire.DaySeconds);
    public Ocean(string dir,string pass,int capacity,bool simulation=false)
    {
        folder=dir;room=pass;db=new Store(dir);password=Wire.Hash(pass);this.simulation=simulation;initialLimit=Limit=capacity;
        db.Exec("UPDATE changes SET status='queued' WHERE status='sent'");
        LoadCurrent();journal=new JournalWriter(db,Runtime);
    }
    void LoadCurrent(){
        multiplier=Math.Clamp(Convert.ToInt32(db.One("SELECT value FROM options WHERE name='multiplier'")),1,25);
        ReadRules();
        world=(string)db.One("SELECT world FROM ocean");seed=Convert.ToInt32(db.One("SELECT seed FROM ocean"));
        elapsed=Convert.ToDouble(db.One("SELECT elapsed FROM ocean"));template=(byte[])db.One("SELECT template FROM ocean");
        db.Exec("DELETE FROM ships WHERE data IS NULL AND dead=0");
        foreach(var s in db.Rows("SELECT id,name,slot,identity,dead,data,extra,state FROM ships ORDER BY slot",r=>new Ship{
            Id=r.GetString(0),Name=r.GetString(1),Slot=r.GetInt32(2),Identity=r.GetString(3),Dead=r.GetBoolean(4),
            Data=r.IsDBNull(5)?null:(byte[])r[5],Extra=r.IsDBNull(6)?null:r.GetString(6),State=r.IsDBNull(7)?null:Wire.Parse<Fleet>(r.GetString(7))}))ships.Add(s.Id,s);
        foreach(var row in db.Rows("SELECT ship,marks FROM navigation",r=>(r.GetString(0),r.GetString(1))))
            if(ships.TryGetValue(row.Item1,out var owner))owner.Marks=Wire.Parse<Waypoint[]>(row.Item2);
        // A restart or restore may leave a previously online town with no open report.
        db.Atomic(()=>{
            var now=Now;
            db.Exec("INSERT OR IGNORE INTO away(ship,start) SELECT id,$0 FROM ships WHERE data IS NOT NULL AND dead=0",now);
            // Old rooms, interrupted sessions and pre-report archives have no exact departure stock.
            // Start at the first known inventory. Never replace a baseline on a later restart.
            foreach(var id in db.Rows("SELECT ship FROM away WHERE end IS NULL AND id NOT IN (SELECT trip FROM away_stock)",r=>r.GetString(0)))
                if(ships.TryGetValue(id,out var s)&&!s.Dead)SaveBaseline(id,s.State,now,true);
        });
        archiveTimer=0;
    }
    public object[] WorkerMetrics(){lock(this)return ships.Values.Where(s=>s.Seat is {Worker:true,Active:true}&&s.State!=null).Select(s=>(object)new{
        slot=s.Slot,seconds=s.State.SimSeconds,agents=s.State.Population,parts=s.State.Parts?.Length??0,x=s.State.X,z=s.State.Z,
        produced=s.State.Production,stock=s.State.Stock?.Values.Sum()??0,working=s.State.Parts?.Count(p=>p.Kind=="agent"&&!string.IsNullOrEmpty(p.Action)&&p.Action!="idle")??0,
        ageMs=(int)(DateTime.UtcNow-s.Seat.Last).TotalMilliseconds,latency=s.State.PingMs}).ToArray();}
    public void Backup(string path){lock(this)db.Backup(path);}
    public void Tick(double seconds)
    {
        lock(this){if(switching||Stopping)return;
        if(template!=null&&speed>0){elapsed+=seconds*speed;
            AdvanceIndustry(seconds*speed);
            if(autoSave&&(archiveTimer+=seconds)>=saveSeconds&&archiveGate.Wait(0)){
                archiveTimer=0;_=Task.Run(()=>RunArchive("auto",null,"timer"));
            }
        }
        foreach(var d in deals.Values.Where(d=>d.Until<DateTime.UtcNow).ToArray())Abort(d);}
    }
    static Reply Error(string error)=>new(){Error=error};
    static bool ValidText(string s,int n)=>!string.IsNullOrWhiteSpace(s)&&s.Length<=n&&!s.Any(c=>char.IsControl(c)||c=='<'||c=='>');
    public static bool Valid(Fleet f)=> f!=null && float.IsFinite(f.X)&&float.IsFinite(f.Z)&&float.IsFinite(f.Yaw)&&float.IsFinite(f.SimSeconds)&&float.IsFinite(f.PingMs)
        && f.Population is >=0 and <=10000 && (f.Parts?.Length??0)<=3000 && (f.Stock?.Count??0)<=512
        && (f.Stock==null||f.Stock.All(p=>ValidText(p.Key,120)&&p.Value>=0&&p.Value<=1000000))
        && (f.Parts==null||f.Parts.All(p=>p!=null && ValidText(p.Id,80) && (p.Kind is "boat" or "agent" or "building") && ValidText(p.Asset,140)
            && (p.Action?.Length??0)<80 && float.IsFinite(p.X)&&float.IsFinite(p.Y)&&float.IsFinite(p.Z)&&float.IsFinite(p.Yaw)&&float.IsFinite(p.Phase)));
    public void RetryWorker(string id){lock(this){workers.Remove(id);returning[id]=DateTime.UtcNow.AddSeconds(5);}}
    public (string ship,int slot,string token)[] ScheduleWorkers()
    {
        lock(this){var jobs=new List<(string,int,string)>();if(Stopping||switching)return jobs.ToArray();
        foreach(var s in ships.Values){if(s.Dead||s.Seat!=null||s.Data==null||returning.GetValueOrDefault(s.Id)>DateTime.UtcNow||
            workers.TryGetValue(s.Id,out var w)&&w.expiry>DateTime.UtcNow)continue;
            var token=Wire.RandomKey();workers[s.Id]=(token,DateTime.UtcNow.AddMinutes(3));jobs.Add((s.Id,s.Slot,token));}
        return jobs.ToArray();}
    }
    public (int workers,double progress,int pop,int pieces) WorkerStatus()
    {
        lock(this){var active=ships.Values.Where(s=>s.Seat is {Worker:true,Active:true}&&s.State!=null).ToList();
        return(active.Count,active.Sum(s=>(double)s.State.SimSeconds),active.Sum(s=>s.State.Population),active.Sum(s=>s.State.Parts?.Length??0));}
    }
    public Reply Login(Seat seat,Request req,bool local)
    {
        lock(this){
        if(Stopping||switching||seat.Ship!=null||req.Op!="hello")return Error("服务未就绪");
        if(req.Protocol!=Wire.Version)return Error("联机协议不兼容，请更新插件");
        if(Banned(seat.Ip))return Error("该 IP 已被封禁");
        Ship s;AwayReport report=null;
        if(req.Worker!=null){
            if(!local || !workers.TryGetValue(req.Worker,out var w)||w.expiry<DateTime.UtcNow||w.key!=req.Key||!ships.TryGetValue(req.Worker,out s)||s.Seat!=null||s.Dead||s.Data==null)return Error("模拟实例无效");
            workers.Remove(s.Id);seat.Worker=true;
        }else{
            if(req.Password==null||!CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(Wire.Hash(req.Password)),Encoding.ASCII.GetBytes(password)))return Error("房间密码有误");
            if(!ValidText(req.Name,24)||req.Key?.Length!=64||!Regex.IsMatch(req.Key,"^[0-9A-Fa-f]{64}$"))return Error("玩家身份或名称无效");
            var name=req.Name.Normalize(NormalizationForm.FormKC).Trim();
            if(!ValidText(name,24)||name.Any(c=>char.GetUnicodeCategory(c)==System.Globalization.UnicodeCategory.Format))return Error("请使用有效的船长昵称");
            string identity=Wire.Hash(world+req.Key);
            s=ships.Values.FirstOrDefault(x=>x.Identity==identity);
            if(ships.Values.Any(x=>x!=s&&string.Equals(x.Name.Normalize(NormalizationForm.FormKC),name,StringComparison.OrdinalIgnoreCase)))
                return Error("该名称已被使用，请换名或恢复原身份文件");

            if(s?.Seat is not {Worker:false}&&Limit>0&&Online>=Limit)return Error("服务器已满，请稍后再试");
            if(s==null){
                if(Busy||simulation&&ships.Count>=initialLimit)return Error("服务器繁忙，请稍后再试");
                if(template==null&&initializer!=null)return Error("首艘船正在生成海域，请稍后再试");
                s=new Ship{Id=Guid.NewGuid().ToString("N"),Slot=Enumerable.Range(1,ships.Count+1).First(i=>ships.Values.All(x=>x.Slot!=i)),Identity=identity,Name=name};
                db.Exec("INSERT INTO ships(id,slot,name,identity) VALUES($0,$1,$2,$3)",s.Id,s.Slot,s.Name,s.Identity);ships.Add(s.Id,s);
            }
            if(s.Seat!=null){if(s.Seat.Worker){s.Seat.GiveUp=true;returning[s.Id]=DateTime.UtcNow.AddSeconds(45);return Error("交接中");}return Error("这艘船已在另一台设备上线");}
            if(template==null&&initializer!=null&&initializer!=s.Id)return Error("正在创建海域");
            db.Atomic(()=>{
                if(s.Name!=name)db.Exec("UPDATE ships SET name=$0 WHERE id=$1",name,s.Id);
                if(seat.Ip!=null)db.Exec("INSERT OR REPLACE INTO addresses VALUES($0,$1)",s.Id,seat.Ip);
                db.Exec("DELETE FROM invites WHERE name=$0",name);
                report=FinishAway(s);
                Log("join",name+" · "+seat.Ip);
            });s.Name=name;
            workers.Remove(s.Id);returning.Remove(s.Id);if(template==null)initializer=s.Id;
        }
        s.Occupation++;s.IdleTime=0;s.NoFactory=false;seat.CanSync=req.CanSync;seat.Live=req.Live&&!seat.Worker;s.Seat=seat;seat.Ship=s;WakeFleet();var welcome=Welcome(s);welcome.Report=report;return welcome;}
    }
    Reply Welcome(Ship s)=>new(){Live=s.Seat.Live,Anchor=s.Dead?null:s.State?.Far(),Marks=s.Marks,MotionKey=s.Seat.Worker?null:s.Seat.MotionKey,Rules=Rules(),Density=Density(),ResourceMultiplier=multiplier,Player=s.Id,Slot=s.Slot,World=world,Seed=seed,Speed=speed,Seconds=elapsed,Dead=s.Dead,
        Capacity=Limit,Count=Online,Save=s.Dead?null:s.Data??template,Extra=s.Extra,Fresh=s.Data==null,Notice=s.Name};
    public void Leave(Seat seat)
    {
        lock(this){var s=seat.Ship;if(s==null||s.Seat!=seat)return;
        seat.Offline.Clear();seat.Awaiting=null;
        var json=s.Data==null?null:db.One("SELECT state FROM ships WHERE id=$0",s.Id) as string;
        var confirmed=json==null?null:Wire.Parse<Fleet>(json);
        if(!seat.Worker)db.Atomic(()=>{
            Log("leave",s.Name+" · "+seat.Ip);
            if(s.Data!=null&&!s.Dead)BeginAway(s,confirmed);
        });
        if(seat.Assigned!=null)db.Exec("UPDATE changes SET status='queued' WHERE id=$0 AND status='sent'",seat.Assigned);
        foreach(var k in seat.Pending)reservations.Remove(k);seat.Pending.Clear();s.Seat=null;
        if(deals.TryGetValue(s.Id,out var e))Abort(e);
        if(initializer==s.Id)initializer=null;
        if(s.Data==null&&!s.Dead){db.Exec("DELETE FROM ships WHERE id=$0",s.Id);db.Exec("DELETE FROM addresses WHERE id=$0",s.Id);ships.Remove(s.Id);}
        else if(s.Data!=null){
            // On an abrupt disconnect keep the last accepted position and beacons, while
            // inventory and buildings always come from the last committed transaction.
            bool moved=confirmed!=null&&s.State!=null&&(s.State.X!=confirmed.X||s.State.Z!=confirmed.Z||s.State.Yaw!=confirmed.Yaw);
            if(moved){confirmed.X=s.State.X;confirmed.Z=s.State.Z;confirmed.Yaw=s.State.Yaw;}
            s.State=confirmed;
            if(moved||s.Marks!=null)db.Atomic(()=>{
                if(moved)db.Exec("UPDATE ships SET state=$0 WHERE id=$1",Wire.Json(confirmed),s.Id);
                if(s.Marks!=null)db.Exec("INSERT OR REPLACE INTO navigation VALUES($0,$1)",s.Id,Wire.Json(s.Marks));
            });
        }
        seat.Peer?.Close();seat.Peer=null;seat.Ship=null;RefreshPeers();WakeFleet();}
    }
    public Reply Handle(Seat seat,Request q){
        long begin=System.Diagnostics.Stopwatch.GetTimestamp();long? stored=null;
        if(q.Op is "save" or "stage" or "seed")stored=Snapshots.Check(q.Save,q.Extra);
        long checkedAt=System.Diagnostics.Stopwatch.GetTimestamp();
        long acquired=checkedAt;
        Monitor.Enter(this);
        try{acquired=System.Diagnostics.Stopwatch.GetTimestamp();var s=seat.Ship;if(s==null||s.Seat!=seat||seat.Reset)return Error(seat.ClosedReason??"请从服务器重新加载浮城");
        if(switching)return Error("世界已回档，请重新加入");
        if(q.Marks!=null&&!seat.Worker&&(q.Marks.Length>Wire.MaxMarks||q.Marks.Any(p=>p==null||!float.IsFinite(p.X)||!float.IsFinite(p.Z)||Math.Abs(p.X)>10000000||Math.Abs(p.Z)>10000000)))return Error("航标无效");
        if(q.Op=="manage")return Violation(seat,"越权管理请求","请使用网页管理端");
        if(q.Op=="adjustFailed"&&seat.Assigned!=null&&q.Adjustment==seat.Assigned){
            db.Exec("UPDATE changes SET status=$0 WHERE id=$1",ValidText(q.AdjustmentError,60)?q.AdjustmentError:"仓位或资源不足",q.Adjustment);
            Log("stock",s.Name+" · 调整未执行");seat.Assigned=null;return new();
        }
        seat.Last=DateTime.UtcNow;
        if(s.Dead && q.Op!="rebirth" && q.Op is not ("poll" or "state"))return Error("本船已结束");
        deals.TryGetValue(s.Id,out var exchange);
        if(exchange?.Deal.Phase=="stage" && q.Op is not ("poll" or "state" or "stage" or "reject" or "death" or "release" or "chat" or "layout"))return Error("交易结算中");
        if(q.State!=null&&!Valid(q.State))return Violation(seat,"浮城状态包含无效数值","浮城状态无效");
        if(stored.HasValue&&q.State?.Stock!=null&&q.Op!="seed"&&policy!=0){
            long reported=q.State.Stock.Values.Sum(n=>(long)n);
            if(reported>stored+5 && !Report(seat,$"仓库数量异常 · 上报 {reported}，快照 {stored}"))return Error(seat.ClosedReason);
        }
        switch(q.Op){
            case "state" when seat.Live:
            case "poll" when !seat.Live:
                if(q.State!=null&&!s.Dead&&exchange?.Deal.Phase!="stage"){if(!CheckTravel(seat,q.State))return Error(seat.ClosedReason);s.State=q.State;seat.Active=true;}
                if(!seat.Worker&&q.Marks!=null)s.Marks=q.Marks;
                if(seat.Live){
                    if(!seat.Subscribed){seat.Subscribed=true;seat.Wake();}
                    return new();
                }
                return Poll(seat,q.Cursor,exchange,q.CacheOffline);
            case "seed":
                if(initializer!=s.Id||template!=null||seat.Worker)return Error("海域已有初始存档");
                db.Exec("UPDATE ocean SET template=$0",q.Save);template=q.Save;initializer=null;return new();
            case "layout":
                if(q.Tile<0||!ValidText(q.Layout,100))return Error("区块无效");
                db.Exec("INSERT OR IGNORE INTO tiles VALUES($0,$1)",q.Tile,q.Layout);
                if((string)db.One("SELECT layout FROM tiles WHERE idx=$0",q.Tile)!=q.Layout)return Error("海域区块不一致，已停止同步以保护存档");EnsureDensity(q.Tile);return new(){Density=Density()};
            case "speed":
                return Error("请使用网页管理端");
            case "resources":
                return Resources(seat,q);
            case "reserve":
                if(!ValidText(q.Resource,220)||seat.Pending.Count>=1000)return Error("无效资源");
                if(reservations.TryGetValue(q.Resource,out var owner)&&owner!=seat||db.One("SELECT owner FROM claimed WHERE id=$0",q.Resource)!=null)return Error("该资源已被领取或预留");
                reservations[q.Resource]=seat;seat.Pending.Add(q.Resource);return new();
            case "release":
                if(q.Resource!=null&&seat.Pending.Remove(q.Resource)){
                    reservations.Remove(q.Resource);if(seat.RecentlyReleased.Count>=1000)seat.RecentlyReleased.Clear();seat.RecentlyReleased.Add(q.Resource);
                }return new();
            case "save":
                if(template==null||q.State==null||q.State.Population<1)return Error("无有效浮城");
                var ids=(q.Commit??[]).Distinct().ToArray();
                if(ids.Length>1000||ids.Any(id=>!ValidText(id,220)))return Error("资源提交无效");
                // An old client may release while taking. Reclaim only a still-free, never-claimed item.
                if(ids.Any(id=>!seat.Pending.Contains(id)&&(!seat.RecentlyReleased.Contains(id)||reservations.ContainsKey(id)||db.One("SELECT owner FROM claimed WHERE id=$0",id)!=null)))return Error("资源已由他人取得，请重新加载");
                if(q.Adjustment!=null&&q.Adjustment!=seat.Assigned)return Error("库存调整已过期");
                if(!ValidDelivery(s,q.Delivered))return Violation(seat,"采集奖励超出可领取余额","额外物资已结算，请重新载入浮城");
                db.Atomic(()=>{WriteSave(s,q);ApplyBonus(s,ids,q);AuditClaims(s,ids,q);foreach(string k in ids)db.Exec("INSERT INTO claimed(id,owner) VALUES ($0,$1)",k,s.Id);
                    if(q.Adjustment!=null)db.Exec("UPDATE changes SET status='done' WHERE player=$0 AND id=$1",s.Id,q.Adjustment);});
                if(q.Adjustment!=null){seat.Assigned=null;Log("stock",s.Name+" · 库存调整已保存");}
                AcceptSave(s,q);foreach(string k in ids){reservations.Remove(k);seat.Pending.Remove(k);seat.RecentlyReleased.Remove(k);}return new();
            case "death":
                if(exchange!=null)Abort(exchange);if(s.Data==null||q.State?.Population!=0)return Error("死亡状态无效");
                db.Atomic(()=>{AuditInventory(s,null,"death",null);db.Exec("DELETE FROM industry WHERE ship=$0; DELETE FROM navigation WHERE ship=$0; DELETE FROM bonus WHERE player=$0; INSERT INTO archive SELECT id,data,extra,unixepoch() FROM ships WHERE id=$0",s.Id);
                    db.Exec("UPDATE ships SET dead=1,data=NULL,extra=NULL,state=NULL WHERE id=$0",s.Id);});
                s.Data=null;s.Extra=null;s.State=null;s.Marks=null;s.Dead=true;seat.Active=false;seat.Peer?.Close();seat.Peer=null;RefreshPeers();
                return new(){Dead=true};
            case "rebirth":
                if(!s.Dead||seat.Worker||template==null)return Error("无法重开");s.Dead=false;
                db.Exec("UPDATE ships SET dead=0 WHERE id=$0",s.Id);return Welcome(s);
            case "chat":
                if(seat.Worker||!ValidText(q.Message,180))return Error("消息为空或超过 180 字");
                if(Environment.TickCount64-seat.LastChat<400)return Error("发送太快了");
                if(q.Target!=null&&(!ships.TryGetValue(q.Target,out var recipient)||recipient==s||recipient.Seat is not {Worker:false}))return Error("对方不在线");
                seat.LastChat=Environment.TickCount64;
                var line=new ChatLine{From=s.Id,Name=s.Name,Text=q.Message.Trim(),To=q.Target,Time=Now};
                foreach(var dest in ships.Values.Where(v=>v.Seat is {Worker:false}&&(q.Target==null||v==s||v.Id==q.Target))){
                    var list=dest.Seat.Messages;if(list.Count>=50)list.Dequeue();list.Enqueue(line);dest.Seat.Wake();
                }return new();
            case "offer":case "gift":case "propose":return Offer(s,q);
            case "counter":case "bargain":return ProcessTrade(s,q,exchange);
            case "confirm":case "reject":case "stage":return ProcessTrade(s,q,exchange);
            default:return Error("未知操作");
        }}finally{
            try{if(q.Op is "chat" or "stage" or "offer" or "propose" or "counter" or "bargain" or "gift" or "confirm" or "reject" or "save" or "death" or "adjustFailed")WakeFleet();}
            finally{Monitor.Exit(this);}
            long end=System.Diagnostics.Stopwatch.GetTimestamp();
            if(System.Diagnostics.Stopwatch.GetElapsedTime(begin,end).TotalMilliseconds>=500){
                static long Ms(long a,long b)=>(long)System.Diagnostics.Stopwatch.GetElapsedTime(a,b).TotalMilliseconds;
                string phase=q.Op is "save" or "stage" or "poll" or "state" or "seed"?q.Op:"request";
                Runtime("WARN",$"{phase} check={Ms(begin,checkedAt)} ms lock={Ms(checkedAt,acquired)} ms execute={Ms(acquired,end)} ms");
            }
        }
    }
    void WriteSave(Ship s,Request q){
        var deal=q.Op=="stage"?deals.GetValueOrDefault(s.Id)?.Deal:null;
        string kind=deal!=null?(deal.Gift?"gift":"trade"):q.Adjustment!=null?"adjust":q.Delivered?.Count>0?"bonus":q.Commit?.Length>0?"collect":"inventory";
        if(s.Seat.Worker)RecordWorker(s,q.State);
        AuditInventory(s,q.State,kind,deal?.Id??q.Adjustment);
        if(!s.Seat.Worker&&q.Marks!=null)db.Exec("INSERT OR REPLACE INTO navigation VALUES($0,$1)",s.Id,Wire.Json(q.Marks));
        db.Exec("DELETE FROM industry WHERE ship=$0",s.Id);
        db.Exec("UPDATE ships SET data=$0,extra=$1,state=$2,updated=unixepoch() WHERE id=$3",q.Save,q.Extra,Wire.Json(q.State),s.Id);

    }
    void AcceptSave(Ship s,Request q){Runtime("SAVE",$"#{s.Slot} {q.Save.Length} bytes · {q.Op}");s.Data=q.Save;s.Extra=q.Extra;s.State=q.State;s.Seat.Active=true;
        if(!s.Seat.Worker&&q.Marks!=null)s.Marks=q.Marks;
        if(s.Seat.Awaiting==q.SyncId)s.Seat.Awaiting=null;}
    Member[] Roster(Seat seat,bool cache){
        var rows=new List<Member>(ships.Count);var next=new Dictionary<string,Fleet>();
        foreach(var x in ships.Values.OrderBy(t=>t.Slot)){
            if(x==seat.Ship||x.Seat==null&&x.Data==null&&!x.Dead)continue;
            var row=new Member{Id=x.Id,Slot=x.Slot,Name=x.Name,Online=x.Seat is {Worker:false},Worker=x.Seat is {Worker:true},Dead=x.Dead,Marks=x.Marks};
            var f=x.State;
            if(f!=null&&!x.Dead){
                bool near=f.Distance(seat.Ship.State)<=Wire.ViewRange;
                row.State=f.Far();
                if(near&&x.Seat==null&&cache&&f.Parts!=null){
                    // A saved town is immutable until its owner returns. Send the model only on entry/change.
                    next[x.Id]=f;row.ReuseParts=seat.Offline.GetValueOrDefault(x.Id)==f;
                    if(!row.ReuseParts)row.State.Parts=f.Parts;
                }else if(near)row.State=f;
            }
            rows.Add(row);
        }
        seat.Offline=next;return rows.ToArray();
    }
    // Called with the ocean lock held. Changes coalesce while a player is busy saving.
    void WakeFleet(){foreach(var ship in ships.Values)ship.Seat?.Wake();}
    internal Reply Push(Seat seat,out bool busy){
        busy=!Monitor.TryEnter(this);if(busy)return null;
        try{
            if(seat.Ship==null||seat.Ship.Seat!=seat||seat.Reset)return new(){Pushed=true,Error=seat.ClosedReason??"请从服务器重新加载浮城"};
            if(!seat.Subscribed||switching)return null;
            var r=Poll(seat,seat.StreamCursor,deals.GetValueOrDefault(seat.Id),true);
            r.Pushed=true;seat.StreamCursor=r.Cursor;
            if(r.Taken.Length==500)seat.Wake();
            return r;
        }finally{Monitor.Exit(this);}
    }
    Reply Poll(Seat seat,int cursor,Exchange exchange,bool cache)
    {
        var s=seat.Ship;
        var claimed=db.Rows("SELECT seq,id,owner FROM claimed WHERE seq>$0 ORDER BY seq LIMIT 500",r=>new Loot{Seq=r.GetInt32(0),Id=r.GetString(1),Owner=r.GetString(2)},Math.Max(0,cursor));
        var r=new Reply{WorldAuto=seat.WorldAuto,SyncId=seat.Awaiting,Rules=Rules(),Density=Density(),ResourceMultiplier=multiplier,Player=s.Id,Seconds=elapsed,Speed=speed,Capacity=Limit,Count=Online,Busy=Busy,Dead=s.Dead,Yield=seat.GiveUp,Stopping=Stopping,
            Cursor=claimed.Count==0?cursor:claimed[^1].Seq,Taken=claimed.ToArray(),Notice=seat.Notice,Deal=exchange?.Deal,
            Members=Roster(seat,cache)};
        if(!seat.Worker&&seat.Active&&!s.Dead&&exchange==null&&seat.Pending.Count==0&&s.Data!=null)r.Adjustment=Assign(seat);
        if(exchange==null&&r.Adjustment==null&&seat.Active&&!s.Dead&&s.Data!=null)r.Bonus=Bonuses(s);
        if(seat.Messages.Count>0){r.Messages=seat.Messages.ToArray();seat.Messages.Clear();}
        if(seat.WorldAuto>1)seat.WorldAuto=0;
        seat.Notice=null;return r;
    }
    static int Stock(Fleet f,string k)=>k==null?0:f?.Stock?.GetValueOrDefault(k)??0;
    static bool Pair(Ship a,Ship b)=>a!=b && a.Data!=null && b.Data!=null&&a.Seat is {Active:true,Worker:false} && b.Seat is {Active:true,Worker:false}&&a.State?.Distance(b.State)<=Wire.TradeRange;
    Reply Offer(Ship a,Request q)
    {
        if(q.Target==null||!ships.TryGetValue(q.Target,out var b)||!Pair(a,b))return Error("双方须在线且靠近");
        if(a.Seat.Assigned!=null||b.Seat.Assigned!=null||deals.ContainsKey(a.Id)||deals.ContainsKey(b.Id))return Error("已有交易");
        if(q.Quantity is <1 or >99||q.Want is <0 or >99||!ValidText(q.Item,120)||Stock(a.State,q.Item)<q.Quantity||
            q.Want>0&&(!ValidText(q.ForItem,120)||q.ForItem==q.Item||Stock(b.State,q.ForItem)<q.Want))return Error("可用库存不足或物品无效");
        var e=new Exchange{Deal=new Trade{A=a.Id,B=b.Id,Id=Guid.NewGuid().ToString("N"),Item=q.Item,ForItem=q.Want>0?q.ForItem:null,Quantity=q.Quantity,Want=q.Want,Phase="offer"}};
        if(q.Op!="offer"){
            var d=e.Deal;d.Gift=q.Op=="gift";d.Negotiated=true;d.ForItem=null;d.Want=0;d.ConfirmA=d.Gift;d.Turn=b.Id;d.Revision=1;
            e.Until=DateTime.UtcNow.AddMinutes(3);
        }
        var deal=e.Deal;
        Log(deal.Gift?"gift":"trade",$"{a.Name} → {b.Name} · {ItemTitle(deal.Item)} × {deal.Quantity} · offer · {deal.Id}");
        deals[a.Id]=deals[b.Id]=e;return new(){Id=e.Deal.Id};
    }
    void Abort(Exchange e)
    {
        var d=e.Deal;Log(d.Gift?"gift":"trade",$"{ships[d.A].Name} ↔ {ships[d.B].Name} · cancelled · {d.Id}");foreach(var id in new[]{d.A,d.B}){deals.Remove(id);var seat=ships[id].Seat;
            if(seat!=null){seat.Notice="交易取消";if(d.Phase=="stage")seat.Reset=true;}}
    }
    Reply ProcessTrade(Ship s,Request q,Exchange e)
    {
        if(e==null||q.Id!=e.Deal.Id)return Error("交易已结束");var d=e.Deal;var a=ships[d.A];var b=ships[d.B];
        if(q.Op=="reject"||!Pair(a,b)){Abort(e);return new(){Notice="交易取消"};}
        if(d.Negotiated&&d.Phase=="offer"){
            if(q.Revision!=d.Revision||d.Turn!=s.Id)return Error("对方已更新报价");
            if(!d.Gift&&q.Op is "counter" or "bargain"){
                if(q.Op=="counter"){
                    if(!ValidText(q.Item,120)||q.Quantity is <1 or >99||Stock(s.State,q.Item)<q.Quantity||q.Item==(s==a?d.ForItem:d.Item))return Error("可用库存不足或报价无效");
                    if(s==a){d.Item=q.Item;d.Quantity=q.Quantity;}else{d.ForItem=q.Item;d.Want=q.Quantity;}
                    d.ConfirmA=s==a;d.ConfirmB=s==b;d.Remark="对方更新了报价";
                }else{
                    if(q.Message is not ("再加一点" or "太多了" or "换一种物品"))return Error("请选择议价内容");
                    d.Remark=q.Message;d.ConfirmA=d.ConfirmB=false;
                }
                Log("trade",$"{s.Name} · {q.Op} · "+(q.Op=="counter"?$"{ItemTitle(q.Item)} × {q.Quantity}":q.Message)+" · "+d.Id);
                d.Turn=s==a?b.Id:a.Id;d.Revision++;e.Until=DateTime.UtcNow.AddMinutes(3);return new(){Notice="已发送"};
            }
            if(q.Op=="confirm"&&!d.Gift&&d.Want==0)return Error("请先选择回报价");
            if(q.Op=="confirm"){d.Turn=s==a?b.Id:a.Id;d.Revision++;}
        }
        if(q.Op=="confirm"&&d.Phase=="offer"){
            if(Stock(a.State,d.Item)<d.Quantity||Stock(b.State,d.ForItem)<d.Want){Abort(e);return Error("对方的库存已变化");}
            if(s==a)d.ConfirmA=true;else d.ConfirmB=true;
            if(d.ConfirmA&&d.ConfirmB){if(a.Seat.Pending.Count>0||b.Seat.Pending.Count>0){Abort(e);return Error("有未完成的打捞，请稍后再试");}
                d.Phase="stage";e.Until=DateTime.UtcNow.AddSeconds(30);}
            return new();}
        if(q.Op!="stage"||d.Phase!="stage"||e.Staged.ContainsKey(s.Id)||q.State==null||q.State.Population<1)return Error("交易阶段错误");
        int sign=s==a?-1:1;
        if(Stock(q.State,d.Item)!=Stock(s.State,d.Item)+sign*d.Quantity || d.Want>0&&Stock(q.State,d.ForItem)!=Stock(s.State,d.ForItem)-sign*d.Want){Abort(e);return Error("库存变化，请重新载入");}
        e.Staged[s.Id]=q;
        if(e.Staged.Count==2){db.Atomic(()=>{WriteSave(a,e.Staged[a.Id]);WriteSave(b,e.Staged[b.Id]);db.Exec("INSERT INTO trades VALUES($0,$1,unixepoch())",d.Id,Wire.Json(d));});
            foreach(var ship in new[]{a,b}){AcceptSave(ship,e.Staged[ship.Id]);ship.Seat.Notice="交易成功 "+d.Id;deals.Remove(ship.Id);}}
        return new();
    }
    public void Dispose(){
        Stopping=true;archiveGate.Wait();industryTask?.GetAwaiter().GetResult();
        lock(this){journal.Dispose();db.Exec("UPDATE ocean SET elapsed=$0",elapsed);db.Dispose();}
    }
}
