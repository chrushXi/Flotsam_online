using System.Text.RegularExpressions;
using System.Diagnostics;

namespace FlotsamCoop;

public sealed partial class Ocean
{
    // Only gameplay state belongs to the timeline. Server options, bans, connection history,
    // credentials and operational audit records always remain those of the running server.
    static readonly string[] WorldTables=["ocean","ships","tiles","density","claimed","bonus","trades","changes","archive","navigation","industry","away","earnings","away_stock"];
    readonly SemaphoreSlim archiveGate=new(1,1);
    double archiveTimer;
    bool switching;
    string History=>Path.Combine(folder,"world-saves");
    public record SaveInfo(string id,string kind,long stamp,long day,long bytes);
    public SaveInfo[] Archives(){
        if(!Directory.Exists(History))return [];
        var result=new List<SaveInfo>();
        foreach(var path in Directory.EnumerateFiles(History,"*.db")){
            string id=Path.GetFileNameWithoutExtension(path);
            var match=Regex.Match(id,@"^(auto|manual|safety)-(\d{17,19})-(\d{1,12})-[0-9a-f]{12}$");
            if(!match.Success||!long.TryParse(match.Groups[2].Value,out var ticks)||ticks>DateTime.MaxValue.Ticks)continue;
            var file=new FileInfo(path);if(!file.Exists||file.LinkTarget!=null)continue;
            result.Add(new(id,match.Groups[1].Value,new DateTimeOffset(ticks,TimeSpan.Zero).ToUnixTimeSeconds(),long.Parse(match.Groups[3].Value),file.Length));
        }
        return result.OrderByDescending(a=>a.id.Split('-')[1],StringComparer.Ordinal).ToArray();
    }
    public async Task<Reply> Archive(ManageCommand command,string source="local"){
        bool restore=command.Action=="worldLoad";
        if(!restore&&command.Action!="worldSave"||restore&&(command.Confirm!="RESTORE"||command.Ids?.Length!=1))return Error("请确认读取世界存档");
        if(Stopping||!await archiveGate.WaitAsync(30000))return Error("世界存档操作进行中，请稍后重试");
        return await Task.Run(()=>RunArchive(restore?"safety":"manual",restore?command.Ids[0]:null,source));
    }
    async Task<Reply> RunArchive(string kind,string target,string source){
        string sync=Guid.NewGuid().ToString("N");bool published=false;
        try{
            if(kind=="safety"&&(target==null||!Archives().Any(a=>a.id==target)))return Error("找不到指定的世界存档");
            lock(this){
                if(Stopping||kind=="auto"&&(!autoSave||speed==0))return Error("自动存档已暂停");
                if(template==null&&kind!="safety")return Error("海域尚未生成");
                foreach(var s in ships.Values)if(!s.Dead&&s.Seat is {Active:true} seat){
                    if(seat.CanSync){seat.Awaiting=sync;seat.Wake();}
                    if(kind=="auto"&&!seat.Worker)seat.WorldAuto=1;
                }
            }
            // Capture a fresh update from each connected simulator. Do not block polling,
            // and never publish a partial save in the middle of a two-party settlement.
            var timer=Stopwatch.StartNew();
            while(true){
                lock(this){
                    if(Stopping)return Error("服务正在关闭");
                    if(kind=="auto"&&(!autoSave||speed==0))return Error("自动存档已暂停");
                    if(ships.Values.All(s=>s.Dead||s.Seat?.Awaiting!=sync)&&!deals.Values.Any(d=>d.Deal.Phase=="stage")){
                        switching=kind=="safety";break;
                    }
                }
                if(timer.Elapsed.TotalSeconds>45)throw new InvalidDataException("浮城同步超时，未切换世界");
                await Task.Delay(75);
            }
            // A production batch started before the cut belongs to this timeline.
            if(industryTask is {} batch)await batch;
            string saved=WriteWorld(kind);published=true;
            if(target!=null)RestoreWorld(target);
            int keep=kind=="safety"?3:kind=="manual"?manualKeep:autoKeep;
            try{foreach(var old in Archives().Where(a=>a.kind==kind).Skip(keep))File.Delete(Path.Combine(History,old.id+".db"));}
            catch(Exception e){Runtime("WARN","存档清理失败 · "+e.GetType().Name);}
            await WebLog("admin",$"{source} · {kind} · {saved}"+(target==null?"":" · restore "+target));
            return new(){Id=saved,Notice=target==null?"世界存档已创建":"世界已回档，请重新加入"};
        }catch(Exception e){
            Runtime("ERROR","World archive · "+e);
            return Error(e is InvalidDataException?e.Message:"世界存档操作失败，请检查服务器日志和可用空间");
        }finally{
            lock(this){
                switching=false;
                foreach(var s in ships.Values)if(s.Seat is {} seat){
                    if(seat.Awaiting==sync)seat.Awaiting=null;
                    if(kind=="auto"&&seat.WorldAuto==1)seat.WorldAuto=published?2:3;
                    seat.Wake();
                }
            }
            archiveGate.Release();
        }
    }
    string WriteWorld(string kind){
        Directory.CreateDirectory(History);
        var temp=Path.Combine(History,Guid.NewGuid().ToString("N")+".tmp");
        try{
            string id;
            using(var copy=new Store(db)){
                copy.Exec("ATTACH DATABASE $0 AS snap",temp);
                copy.Exec("PRAGMA snap.synchronous=FULL");
                double at;
                lock(this){
                    copy.PinSnapshot();at=elapsed;
                    id=$"{kind}-{DateTime.UtcNow.Ticks}-{WorldDay}-{Guid.NewGuid().ToString("N")[..12]}";
                }
                foreach(var table in WorldTables)copy.Exec($"CREATE TABLE snap.{table} AS SELECT * FROM main.{table}");
                copy.Exec("UPDATE snap.ocean SET elapsed=$0",at);
                copy.Exec("CREATE TABLE snap.format(version INTEGER, id TEXT); INSERT INTO snap.format VALUES(1,$0)",id);
                copy.FinishSnapshot();
                if((string)copy.One("PRAGMA snap.integrity_check")!="ok")throw new InvalidDataException("世界存档完整性校验失败");
            }
            File.Move(temp,Path.Combine(History,id+".db"));return id;
        }finally{if(File.Exists(temp))File.Delete(temp);}
    }
    void RestoreWorld(string id){
        lock(this){
            db.Exec("ATTACH DATABASE $0 AS snap",Path.Combine(History,id+".db"));
            try{
                if((string)db.One("PRAGMA snap.integrity_check")!="ok"||db.One("SELECT 1 FROM snap.format WHERE version=1 AND id=$0",id)==null||
                   db.One("SELECT 1 FROM snap.ocean WHERE id=1 AND elapsed>=0 AND length(world)=32")==null)throw new InvalidDataException("世界存档校验失败");
                if(simulation&&Convert.ToInt32(db.One("SELECT COUNT(*) FROM snap.ships"))>initialLimit)throw new InvalidDataException("超出当前模拟容量");
                foreach(var row in db.Rows("SELECT data,extra,state FROM snap.ships WHERE data IS NOT NULL",r=>((byte[])r[0],r[1] as string,r[2] as string))){
                    Snapshots.Check(row.Item1,row.Item2);if(!Valid(Wire.Parse<Fleet>(row.Item3)))throw new InvalidDataException("浮城状态校验失败");
                }
                if(db.One("SELECT template FROM snap.ocean") is byte[] seedData)Snapshots.Check(seedData,null);
                foreach(var json in db.Rows("SELECT marks FROM snap.navigation",r=>r.GetString(0)))Wire.Parse<Waypoint[]>(json);
                db.Atomic(()=>{
                    journal.InvalidateClock();
                    db.Exec("DELETE FROM main.sqlite_sequence WHERE name='claimed'");
                    foreach(var table in WorldTables){
                        db.Exec($"DELETE FROM main.{table}");
                        // Prior releases did not yet record absences. Keep their archives restorable.
                        if(table is "away" or "earnings" or "away_stock"&&db.One("SELECT 1 FROM snap.sqlite_master WHERE type='table' AND name=$0",table)==null)continue;
                        db.Exec($"INSERT INTO main.{table} SELECT * FROM snap.{table}");
                    }
                    db.Exec("DELETE FROM main.ships WHERE data IS NULL AND dead=0; UPDATE main.changes SET status='queued' WHERE status='sent'");
                    db.Exec("DELETE FROM main.addresses WHERE id NOT IN (SELECT id FROM main.ships)");
                });
                foreach(var s in ships.Values)if(s.Seat is {} seat){
                    seat.ClosedReason="世界已回档，请重新加入";seat.Peer?.Close();seat.Ship=null;s.Seat=null;
                }
                ships.Clear();reservations.Clear();workers.Clear();returning.Clear();deals.Clear();initializer=null;
                LoadCurrent();lastSample=0;RefreshPeers();
            }finally{db.Exec("DETACH DATABASE snap");}
        }
    }
}
