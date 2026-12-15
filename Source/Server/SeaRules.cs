using System.Net;
namespace FlotsamCoop;

public sealed partial class Ocean
{
    int debris,islands,saveSeconds,policy,autoKeep,manualKeep;
    bool autoSave;
    public bool Honeypot{get;private set;}
    static readonly string[] PolicyName={"关闭","仅记录","记录并踢出","记录并封禁 IP"};
    readonly Dictionary<int,int[]> density=new();
    SeaRules Rules()=>new(){Capacity=Limit,Clock=speed,Honeypot=Honeypot,Harvest=multiplier,Debris=debris,Islands=islands,SaveSeconds=saveSeconds,AutoSave=autoSave,AutoKeep=autoKeep,ManualKeep=manualKeep,Guard=policy};
    void ReadRules(){
        int Option(string key,int initial,int lo,int hi)=>Math.Clamp(Convert.ToInt32(db.One("SELECT value FROM options WHERE name=$0",key)??initial),lo,hi);
        Limit=simulation?initialLimit:Option("capacity",initialLimit,0,int.MaxValue);
        speed=Option("clock",1,0,3);Honeypot=Option("honeypot",0,0,1)==1;
        debris=Option("debris",1,1,25);islands=Option("islands",1,1,25);
        autoSave=Option("autoSave",1,0,1)==1;autoKeep=Option("autoKeep",12,1,200);manualKeep=Option("manualKeep",20,1,200);
        saveSeconds=Option("saveSeconds",30,10,86400);policy=Option("guard",1,0,3);
        density.Clear();
        foreach(var row in db.Rows("SELECT tile,debris,islands FROM density",r=>(r.GetInt32(0),r.GetInt32(1),r.GetInt32(2))))density[row.Item1]=[row.Item2,row.Item3];
    }
    Dictionary<int,int[]> Density()=>density.Count==0?null:new(density);
    // Keep a high-water mark per explored tile. Lowering a setting must not despawn an occupied island.
    void EnsureDensity(int tile){
        if(density.ContainsKey(tile))return;
        db.Exec("INSERT INTO density VALUES($0,$1,$2)",tile,debris,islands);density[tile]=[debris,islands];
    }
    bool ChangeRules(SeaRules r){
        if(r==null||r.Capacity<0||r.Clock is <0 or >3||r.Harvest is <1 or >25||r.Debris is <1 or >25||r.Islands is <1 or >25||r.SaveSeconds is <10 or >86400||r.AutoKeep is <1 or >200||r.ManualKeep is <1 or >200||r.Guard is <0 or >3)return false;
        db.Atomic(()=>{
            void Set(string key,int value)=>db.Exec("INSERT OR REPLACE INTO options VALUES($0,$1)",key,value);
            if(r.Capacity.HasValue&&!simulation)Set("capacity",r.Capacity.Value);
            if(r.Clock.HasValue)Set("clock",r.Clock.Value);
            if(r.Honeypot.HasValue)Set("honeypot",r.Honeypot.Value?1:0);
            if(r.AutoSave.HasValue)Set("autoSave",r.AutoSave.Value?1:0);
            if(r.AutoKeep.HasValue)Set("autoKeep",r.AutoKeep.Value);
            if(r.ManualKeep.HasValue)Set("manualKeep",r.ManualKeep.Value);
            Set("multiplier",r.Harvest);Set("debris",r.Debris);Set("islands",r.Islands);Set("saveSeconds",r.SaveSeconds);Set("guard",r.Guard);
            db.Exec("INSERT OR IGNORE INTO density SELECT idx,1,1 FROM tiles");
            db.Exec("UPDATE density SET debris=max(debris,$0), islands=max(islands,$1)",r.Debris,r.Islands);
        });
        if(policy!=r.Guard)foreach(var ship in ships.Values)if(ship.Seat is {} s){s.LastViolation=0;s.Jumps=0;s.LastPosition=0;}
        if(saveSeconds!=r.SaveSeconds||autoSave!=(r.AutoSave??autoSave))archiveTimer=0;
        multiplier=r.Harvest;ReadRules();return true;
    }
    Reply Violation(Seat s,string reason,string refusal){Report(s,reason);return Error(s.ClosedReason??refusal);}
    // Always reject structurally invalid operations, even when discretionary enforcement is disabled.
    bool Report(Seat s,string reason){
        if(policy==0||s.Worker||s.Ship==null)return true;
        var ip=s.Ip;var actor=s.Ship;int action=policy;
        if(action==3&&(!IPAddress.TryParse(ip,out var address)||IPAddress.IsLoopback(address)))action=1;
        long now=Environment.TickCount64;
        if(action==1&&s.LastViolation!=0&&now-s.LastViolation<5000)return true;
        s.LastViolation=now;
        Log("guard",$"{actor.Name} · {ip} · {reason} · {PolicyName[action]}");
        if(action==3){
            db.Exec("INSERT OR REPLACE INTO bans VALUES($0,$1,$2)",ip,"反作弊 · "+reason,Now);
            foreach(var other in ships.Values.Where(x=>x.Seat is {Worker:false}&&x.Seat.Ip==ip).ToArray())Disconnect(other,"反作弊 · IP 已封禁");
        }else if(action==2)Disconnect(actor,"反作弊 · 已移出房间");
        return action==1;
    }
    bool CheckTravel(Seat s,Fleet f){
        if(policy==0||s.Worker)return true;
        long now=Environment.TickCount64;long dt=now-s.LastPosition;
        if(s.LastPosition!=0&&dt<250)return true;
        double dx=f.X-s.PrevX,dz=f.Z-s.PrevZ,max=120+dt*.18;
        // Ignore an isolated teleport, load, pause or handoff. Require three consecutive large jumps.
        s.Jumps=s.LastPosition!=0&&dt<3000&&dx*dx+dz*dz>max*max?s.Jumps+1:0;
        s.LastPosition=now;s.PrevX=f.X;s.PrevZ=f.Z;
        return s.Jumps<3||Report(s,"连续异常位移 · 单次约 "+Math.Round(Math.Sqrt(dx*dx+dz*dz))+" 米");
    }
}
