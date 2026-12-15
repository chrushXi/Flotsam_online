namespace FlotsamCoop;

public sealed partial class Ocean {
    // One private read-only WAL connection, used serially by the console scheduler. Only copy
    // volatile game fields under a nonblocking lock. All queries and encoding happen outside it.
    internal sealed class AdminReader : IDisposable {
        readonly Ocean owner;
        readonly Store sql;
        sealed record Snapshot(string Id,int Speed,double Time,SeaRules Rules,AdminPlayer[] Players,long At);
        Snapshot last;
        public AdminReader(Ocean world){owner=world;sql=new Store(world.db,true);Capture();}
        void Capture(){
            if(!Monitor.TryEnter(owner))return;
            try{
                var players=owner.ships.Values.Select(s=>new AdminPlayer{Id=s.Id,Name=s.Name,Slot=s.Slot,Ip=s.Seat?.Ip,
                    Online=s.Seat is {Worker:false},Worker=s.Seat?.Worker==true,Dead=s.Dead,MotionHz=s.Seat?.Peer?.Rate??0,
                    Ping=s.State?.PingMs??0,Day=(int)owner.WorldDay,Stock=s.State?.Stock??new(),Population=s.State?.Population??0}).ToArray();
                last=new(owner.world,owner.speed,owner.elapsed,owner.Rules(),players,Now);
            }finally{Monitor.Exit(owner);}
        }
        public List<Entry> Events(string type,string text,long from,long to,int limit,string category)=>ReadEvents(sql,type,text,from,to,limit,category);
        public object Dashboard(int minutes,string page){
            Capture();var s=last;if(s==null)return new{pending=true};
            var all=s.Players.OrderBy(x=>x.Slot).ToArray();
            bool overview=page is "overview" or "bootstrap",people=overview||page is "players" or "stock" or "income";
            sql.PinSnapshot();
            try{
                if((string)sql.One("SELECT world FROM ocean")!=s.Id)return new{pending=true};
                if(people){
                    var stored=sql.Rows("SELECT s.id,s.updated,a.ip FROM ships s LEFT JOIN addresses a ON a.id=s.id",r=>(id:r.GetString(0),time:r.GetInt64(1),ip:r[2] as string)).ToDictionary(r=>r.id);
                    foreach(var p in all){var row=stored.GetValueOrDefault(p.Id);p.Updated=row.time;if(!p.Online)p.Ip=row.ip;}
                }
                var fleet=new AdminView{Capacity=s.Rules.Capacity??0,ResourceMultiplier=s.Rules.Harvest,Rules=s.Rules,
                    Players=people?all:[],Bans=page is "bans" or "bootstrap"?sql.Rows("SELECT ip,note,since FROM bans ORDER BY since DESC",r=>new Ban{Ip=r.GetString(0),Note=r.GetString(1),Since=r.GetInt64(2)}).ToArray():[],
                    Changes=page is "stock" or "bootstrap"?ReadChanges(sql).ToArray():[]};
                return new{version="0.4.4",world=s.Id,limit=fleet.Capacity,online=all.Count(x=>x.Online),speed=s.Speed,elapsed=s.Time,worldDay=1+(long)(s.Time/Wire.DaySeconds),
                    simulation=owner.simulation,uptime=Environment.TickCount64,now=Now,stale=Now-s.At>1,
                    disk=overview?Math.Round(new DriveInfo(Path.GetPathRoot(owner.folder)).AvailableFreeSpace/1073741824d,1):0,
                    saves=all.Length,loot=overview?sql.One("SELECT COUNT(*) FROM claimed"):null,trades=overview?sql.One("SELECT COUNT(*) FROM trades"):null,
                    samples=overview?sql.Rows("SELECT stamp,cpu,memory,online,rss FROM samples WHERE stamp>=$0 ORDER BY stamp",r=>new[]{r.GetDouble(0),r.GetDouble(1),r.GetDouble(2),r.GetDouble(3),r.GetDouble(4)},Now-Math.Clamp(minutes,1,1440)*60):null,
                    fleet,invites=page is "players" or "bootstrap"?sql.Rows("SELECT name FROM invites ORDER BY created DESC",r=>r.GetString(0)):null,
                    reports=page=="income"||overview?Reports(page=="income"?20:1):null};
            }finally{sql.FinishSnapshot();}
        }
        object[] Reports(int limit){
            var rows=sql.Rows("""
                WITH trips AS (SELECT id,ship,start,end,row_number() OVER(PARTITION BY ship ORDER BY id DESC) n FROM away)
                SELECT t.id,t.ship,t.start,t.end,e.kind,e.item,e.qty FROM trips t LEFT JOIN earnings e ON e.trip=t.id
                WHERE n<=$0 ORDER BY t.id DESC,e.kind,e.qty DESC,e.item
                """,r=>new{id=r.GetInt64(0),ship=r.GetString(1),start=r.GetInt64(2),end=r.IsDBNull(3)?0:r.GetInt64(3),kind=r[4] as string,item=r[5] as string,qty=r.IsDBNull(6)?0:r.GetInt64(6)},limit);
            return rows.GroupBy(x=>new{x.id,x.ship,x.start,x.end}).Select(g=>(object)new{g.Key.id,g.Key.ship,g.Key.start,g.Key.end,items=g.Where(x=>x.kind!=null).Select(x=>new{x.kind,x.item,x.qty}).ToArray()}).ToArray();
        }
        public void Dispose()=>sql.Dispose();
    }
}
