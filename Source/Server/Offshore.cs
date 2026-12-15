using System.Globalization;
using System.IO.Compression;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace FlotsamCoop;

public sealed partial class Ocean
{
    Task industryTask;
    void AdvanceIndustry(double seconds){
        if(simulation)return; // Original game workers own the whole town in this mode.
        foreach(var s in ships.Values)if(s.Seat==null&&!s.Dead&&s.Data!=null&&!s.NoFactory)s.IdleTime+=seconds;
        if(industryTask is {IsCompleted:false})return;
        var jobs=ships.Values.Where(s=>s.IdleTime>=10&&s.Seat==null&&!s.Dead&&s.Data!=null&&!s.NoFactory)
            .Select(s=>(ship:s,data:s.Data,extra:s.Extra,lease:s.Occupation,dt:s.IdleTime,state:s.State,
                progress:db.One("SELECT progress FROM industry WHERE ship=$0",s.Id) as string)).ToArray();
        if(jobs.Length==0)return;
        // Parse and compress detached copies off the game thread. Login, rollback and freeze
        // invalidate the result before it can be committed to a different timeline or owner.
        industryTask=Task.Run(()=>Parallel.ForEach(jobs,new ParallelOptions{MaxDegreeOfParallelism=2},job=>{
            var s=job.ship;
            try{
                var factory=new Offshore(job.data,job.state,job.progress);
                var result=factory.Advance(job.dt,job.extra,keys=>{
                    lock(this)return keys.Where(k=>!reservations.ContainsKey(k)&&db.One("SELECT 1 FROM claimed WHERE id=$0",k)==null).ToHashSet();
                });
                lock(this){
                    if(switching||speed==0||s.Seat!=null||s.Occupation!=job.lease||s.Data!=job.data||ships.GetValueOrDefault(s.Id)!=s)return;
                    double remaining=Math.Max(0,s.IdleTime-job.dt);
                    if(result==null){s.NoFactory=true;return;}
                    if(result.Data==null&&result.Progress==(job.progress??"{}")){s.IdleTime=remaining;return;}
                    // A second town or an online player may have acquired a candidate while we were encoding.
                    if(factory.Pickups.Keys.Any(k=>reservations.ContainsKey(k)||db.One("SELECT 1 FROM claimed WHERE id=$0",k)!=null))return;
                    db.Atomic(()=>{
                        db.Exec("INSERT OR REPLACE INTO industry VALUES($0,$1)",s.Id,result.Progress);
                        if(result.Data==null)return;
                        AuditInventory(s,result.State,"inventory","离线生产");
                        var ids=factory.Pickups.Keys.ToArray();
                        if(ids.Length>0){
                            var request=new Request{Yields=factory.Pickups};
                            foreach(var key in ids)db.Exec("INSERT INTO claimed(id,owner) VALUES($0,$1)",key,s.Id);
                            ApplyBonus(s,ids,request);AuditClaims(s,ids,request);
                        }
                        RecordIncome(s,factory.Income);
                        db.Exec("UPDATE ships SET data=$0,state=$1,extra=$2,updated=unixepoch() WHERE id=$3",result.Data,Wire.Json(result.State),factory.UpdatedExtra??job.extra,s.Id);
                    });
                    s.IdleTime=remaining;
                    if(result.Data!=null){s.Data=result.Data;s.State=result.State;s.Extra=factory.UpdatedExtra??job.extra;WakeFleet();Runtime("INDUSTRY",$"#{s.Slot} · {result.Made} 件入库");}
                }
            }catch(Exception e){lock(this){if(s.Occupation==job.lease)s.IdleTime=0;}Runtime("ERROR",$"离线生产 #{s.Slot} · {e.Message}");}
        }));
    }
}

// Standalone production simulation for the supported build. The recipe index is resolved
// through the world's GUID table. Never manufacture a missing recipe, input or storage slot.
internal sealed partial class Offshore
{
    record Rule(bool Farm,double Power,double Duration,bool Crew,string[] Inputs,string[] Outputs);
    static readonly Dictionary<string,(string Name,int Tags)> items=new();
    static readonly Dictionary<string,(int Dry,int Liquid)> storage=new();
    static readonly Dictionary<(string Building,string Recipe),Rule> rules=new();
    static Offshore(){
        using var reader=new StreamReader(typeof(Offshore).Assembly.GetManifestResourceStream("industry.rules"));
        static string[] Parts(string list)=>list.Split(',',StringSplitOptions.RemoveEmptyEntries).SelectMany(x=>Enumerable.Repeat(x.Split(':')[0],int.Parse(x.Split(':')[1]))).ToArray();
        while(reader.ReadLine() is {} line){var c=line.Split('|');
            if(c[0]=="i")items[c[1]]=(c[2],int.Parse(c[3]));
            if(c[0]=="s")storage[c[1]]=(int.Parse(c[2]),int.Parse(c[3]));
            if(c[0]=="r")rules[(c[1],c[4])]=new(c[2]=="Farm",double.Parse(c[3],CultureInfo.InvariantCulture),double.Parse(c[5],CultureInfo.InvariantCulture),bool.Parse(c[6]),Parts(c[7]),Parts(c[8]));
        }
    }
    internal record Result(byte[] Data,Fleet State,string Progress,int Made);
    readonly JObject root;
    readonly JToken town;
    readonly List<JToken> buildings;
    readonly JArray guids;
    readonly Dictionary<string,double> progress;
    readonly Fleet state;
    readonly Dictionary<string,int> index=new();
    readonly Dictionary<int,int> limits=new();
    record Bin(JToken Slot,JToken Filter,int Capacity,int Kind);
    readonly List<Bin> bins=new();
    int made,next;
    static IEnumerable<JToken> ArrayOf(JToken a)=>a is JArray list?list.Children():[];
    static JToken Component(JToken b,string key)=>ArrayOf(b["Extendables"]).FirstOrDefault(x=>(string)x["__type"]==key+":#");
    static JToken Slot(JToken b,int k)=>ArrayOf(b["Inventory"]?["_subInventories"]).FirstOrDefault(x=>(int?)x["SubInventoryType"]==k);
    static IEnumerable<JToken> Stock(JToken slot)=>ArrayOf(slot?["Items"]);
    static int Grid(JToken b)=>(int?)Component(b,"EnergyGridBuildableComponent")?["_connectorPersistentData"]?["_energyGrid"]?["i"]??-1;
    string GuidAt(JToken token)=>token?.Type==JTokenType.Integer&&(int)token>=0&&(int)token<guids.Count?(string)guids[(int)token]:"";
    public Offshore(byte[] data,Fleet current,string previous){
        using var stream=new GZipStream(new MemoryStream(data),CompressionMode.Decompress);
        using var reader=new StreamReader(stream,Encoding.UTF8);
        using var json=new JsonTextReader(reader){DateParseHandling=DateParseHandling.None,MaxDepth=128};
        root=JObject.Load(json);town=ArrayOf(root["Communities"]).First(x=>(int?)x["Type"]==1);
        guids=root["PersistentProperties"]?["_persistentPropertiesGuids"] as JArray??[];
        buildings=ArrayOf(town["Buildables"]).Where(b=>(int?)b["BuildPhase"]==1&&(bool?)b["IsActive"]==true).ToList();
        state=current;progress=previous==null?new():Wire.Parse<Dictionary<string,double>>(previous);
    }
    public Result Advance(double dt,string extra,Func<string[],HashSet<string>> available){
        var orders=ReadOrders(extra);
        var shops=buildings.Where(x=>Component(x,"Producer")!=null).ToArray();
        if(shops.Length==0&&orders==null||guids.Count==0||state==null||state.Population<1)return null;
        for(int i=0;i<guids.Count;i++)index[(string)guids[i]]=i;
        foreach(var l in ArrayOf(root["ResourceLimits"]?["_limitDictionary"]))limits[(int)l["Key"]]=(int)l["Value"];
        foreach(var b in buildings){
            if(!storage.TryGetValue(GuidAt(b["PropertiesIndex"]),out var cap))continue;
            foreach(int k in new[]{0,6})if(Slot(b,k) is {} slot&&(k==0?cap.Dry:cap.Liquid)>0)
                bins.Add(new(slot,Component(b,"Storage"),k==0?cap.Dry:cap.Liquid,k));
        }
        next=checked(root.Descendants().OfType<JProperty>().Where(x=>x.Name=="PersistentIndex"&&x.Value.Type==JTokenType.Integer).Select(x=>(int)x.Value).DefaultIfEmpty(0).Max()+1);
        double labor=dt*Math.Min(state.Population,ArrayOf(town["Agents"]).Count());
        if(orders!=null)Gather(orders,dt,ref labor,available);
        foreach(var shop in shops){
            var p=Component(shop,"Producer");if(p["Recipes"] is not JArray recipes||recipes.Count==0)continue;
            var queue=p["QueuedRecipes"] as JArray??[];
            var type=GuidAt(shop["PropertiesIndex"]);
            bool farm=rules.TryGetValue((type,GuidAt(recipes[0]["PropertiesIndex"])),out var first)&&first.Farm;
            for(int lane=0;lane<(farm?queue.Count:1);lane++){
                double budget=dt;
                for(int round=0;round<64&&budget>0;round++){
                    JToken job=lane<queue.Count?queue[lane]:null;
                    int stage=(int?)job?["RecipeStage"]??0;
                    // In-transit cargo and items awaiting export are still bound to Unity projects.
                    if(stage is not (0 or 2 or 3))break;
                    int ri=stage>0?(int)job["RecipeIndex"]:farm?(int?)p["SelectedRecipeIndex"]??-1:
                        Enumerable.Range(0,recipes.Count).Where(i=>(int?)recipes[i]["AmountToProduce"]!=0).OrderBy(i=>(int?)recipes[i]["QueueIndex"]).FirstOrDefault(-1);
                    if(ri<0||ri>=recipes.Count)break;
                    var order=recipes[ri];var key=GuidAt(order["PropertiesIndex"]);
                    if(!rules.TryGetValue((type,key),out var rule)||rule.Outputs.Length==0||rule.Duration<=0)break;
                    int amount=(int?)order["AmountToProduce"]??0;if(!farm&&amount==0)break;
                    string work=$"{shop["PersistentIndex"]}/{lane}/{key}";
                    double started=stage==0?0:(double?)job["Progress"]??0;
                    double left=rule.Duration-started;
                    if(!Complete(shop,stage==0?null:job,rule,Math.Max(0,left),false))break;
                    double time=progress.GetValueOrDefault(work);
                    double add=Math.Min(Math.Max(0,left-time),rule.Crew?Math.Min(labor,budget):budget);
                    if(time+add+1e-6<left){progress[work]=time+add;if(rule.Crew)labor-=add;break;}
                    if(!Complete(shop,stage==0?null:job,rule,Math.Max(0,left),true)) {progress.Remove(work);break;}
                    if(rule.Crew)labor-=add;budget-=add;progress.Remove(work);
                    if(!farm){if(amount>0)order["AmountToProduce"]=amount-1;if(job!=null)job.Remove();}
                    else{job["RecipeIndex"]=-1;job["ItemIndices"]=null;job["RecipeStage"]=0;job["Progress"]=0;}
                }
            }
        }
        if(made==0&&Pickups.Count==0)return new(null,null,Wire.Json(progress),0);
        var updated=Wire.Parse<Fleet>(Wire.Json(state));updated.Production+=made;
        updated.Stock=bins.Where(b=>b.Kind==0).SelectMany(b=>Stock(b.Slot)).Where(i=>(bool?)i["IsReserved"]==false)
            .Select(i=>GuidAt(i["pi"])).Where(items.ContainsKey).GroupBy(g=>items[g].Name).ToDictionary(g=>g.Key,g=>g.Count());
        using var bytes=new MemoryStream();
        using(var zip=new GZipStream(bytes,CompressionLevel.Fastest,true))using(var writer=new StreamWriter(zip,new UTF8Encoding(false)))
        using(var json=new JsonTextWriter(writer))root.WriteTo(json);
        var data=bytes.ToArray();Snapshots.Check(data,UpdatedExtra);return new(data,updated,Wire.Json(progress),made+Pickups.Count);
    }
    bool Complete(JToken shop,JToken job,Rule rule,double seconds,bool commit){
        var bound=ArrayOf(job?["ItemIndices"]).Select(i=>(int)i).ToHashSet();
        var sources=job==null?bins.SelectMany(b=>Stock(b.Slot)):Stock(Slot(shop,3)).Where(i=>bound.Contains((int)i["PersistentIndex"]));
        var spend=new List<JToken>();
        foreach(var g in rule.Inputs){
            var found=sources.FirstOrDefault(i=>GuidAt(i["pi"])==g&&(bool?)i["IsReserved"]==false&&!spend.Any(j=>ReferenceEquals(j,i)));
            if(found==null)return false;spend.Add(found);
        }
        if(job!=null&&bound.Count!=spend.Count)return false;
        var destinations=new List<(Bin Bin,int Pi)>();
        foreach(var g in rule.Outputs){
            if(!items.TryGetValue(g,out var def)||!index.TryGetValue(g,out int pi))return false;
            int limit=limits.GetValueOrDefault(pi,-1);
            if(limit>=0&&bins.Sum(b=>Stock(b.Slot).Count(i=>(int)i["pi"]==pi))+destinations.Count(d=>d.Pi==pi)>=limit)return false;
            int kind=(def.Tags&1048576)!=0?6:0;
            var bin=bins.FirstOrDefault(b=>b.Kind==kind&&
                (kind==6||b.Filter!=null&&(((int?)b.Filter["i_acceptedTags"]??(int?)b.Filter["_acceptedTags"]??0)&def.Tags)!=0&&
                (b.Filter["_acceptedIndices"] is not JArray filter||filter.Any(v=>(int)v==pi)))&&
                Stock(b.Slot).Count(i=>!spend.Any(s=>ReferenceEquals(s,i)))+ArrayOf(b.Slot["IncomingItems"]).Count()+destinations.Count(d=>d.Bin==b)<b.Capacity);
            if(bin==null)return false;destinations.Add((bin,pi));
        }
        if(rule.Power>0){
            int grid=Grid(shop);if(grid<0)return false;
            var cells=buildings.Where(b=>Grid(b)==grid).Select(b=>Component(b,"EnergyStorage")).Where(x=>x!=null).ToArray();
            double cost=rule.Power*seconds;
            if(cells.Sum(c=>(double)c["EnergyAmount"])<cost)return false;
            if(!commit)return true;
            foreach(var c in cells){double have=(double)c["EnergyAmount"],used=Math.Min(cost,have);c["EnergyAmount"]=have-used;cost-=used;}
        }
        if(!commit)return true;
        foreach(var i in spend){Count("spent",items[GuidAt(i["pi"])].Name);i.Remove();}
        foreach(var d in destinations){
            Count("made",items[GuidAt(d.Pi)].Name);
            if(d.Bin.Slot["Items"] is not JArray)d.Bin.Slot["Items"]=new JArray();
            ((JArray)d.Bin.Slot["Items"]).Add(new JObject{{"PersistentIndex",checked(next++)},{"IsReserved",false},{"IsSalvageAble",true},{"pi",d.Pi}});made++;
        }
        return true;
    }
}
