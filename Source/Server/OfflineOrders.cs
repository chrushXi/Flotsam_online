using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace FlotsamCoop;

public sealed partial class Ocean {
    void SaveBaseline(string id,Fleet confirmed,long since,bool partial){
        if(confirmed?.Stock==null)return;
        db.Exec("INSERT OR IGNORE INTO away_stock SELECT id,$1,$2,$3 FROM away WHERE ship=$0 AND end IS NULL",
            id,since,partial,Wire.Json(confirmed.Stock));
    }
    // Only active trips need a stock baseline. Historical earnings remain in the admin ledger.
    AwayReport FinishAway(Ship s){
        var end=Now;
        var baseline=db.Rows("SELECT b.trip,b.since,b.partial,b.stock FROM away a JOIN away_stock b ON b.trip=a.id WHERE a.ship=$0 AND a.end IS NULL",
            r=>(trip:r.GetInt64(0),since:r.GetInt64(1),partial:r.GetBoolean(2),stock:r.GetString(3)),s.Id).SingleOrDefault();
        db.Exec("UPDATE away SET end=max(start,$0) WHERE ship=$1 AND end IS NULL",end,s.Id);
        if(baseline.stock==null)return null;
        db.Exec("DELETE FROM away_stock WHERE trip=$0",baseline.trip);
        if(s.Dead||s.Data==null||s.State?.Stock==null)return null;
        var before=Wire.Parse<Dictionary<string,int>>(baseline.stock);var after=s.State.Stock;
        var rows=before.Keys.Union(after.Keys).Select(k=>new ResourceChange{
            Item=k,Before=before.GetValueOrDefault(k),After=after.GetValueOrDefault(k)
        }).Where(r=>r.Before!=0||r.After!=0).OrderByDescending(r=>Math.Abs(r.Delta)).ThenBy(r=>r.Item,StringComparer.Ordinal);
        return new AwayReport{Start=baseline.since,End=Math.Max(baseline.since,end),Partial=baseline.partial,Items=rows.ToArray()};
    }
    void BeginAway(Ship s,Fleet confirmed){
        var start=Now;
        db.Exec("INSERT OR IGNORE INTO away(ship,start) VALUES($0,$1)",s.Id,start);
        SaveBaseline(s.Id,confirmed,start,false);
        db.Exec("DELETE FROM earnings WHERE trip IN (SELECT id FROM away WHERE ship=$0 ORDER BY id DESC LIMIT -1 OFFSET 20); DELETE FROM away WHERE id IN (SELECT id FROM away WHERE ship=$0 ORDER BY id DESC LIMIT -1 OFFSET 20)",s.Id);
    }
    // Called inside the same transaction as the inventory, snapshot and pickup receipts.
    void RecordIncome(Ship s,Dictionary<(string kind,string item),int> counts){
        if(counts.Count==0)return;
        var trip=db.One("SELECT id FROM away WHERE ship=$0 AND end IS NULL",s.Id);
        if(trip==null)return;
        foreach(var (key,n) in counts)db.Exec("INSERT INTO earnings VALUES($0,$1,$2,$3) ON CONFLICT(trip,kind,item) DO UPDATE SET qty=qty+excluded.qty",trip,key.kind,key.item,n);
    }
    void RecordWorker(Ship s,Fleet next){
        var stored=db.One("SELECT state FROM ships WHERE id=$0",s.Id) as string;
        if(stored==null)return;
        var before=Wire.Parse<Fleet>(stored).Stock??new();var after=next.Stock??new();
        var counts=new Dictionary<(string,string),int>();
        foreach(var item in before.Keys.Union(after.Keys)){
            int change=after.GetValueOrDefault(item)-before.GetValueOrDefault(item);
            if(change!=0)counts[(change>0?"received":"used",item)]=Math.Abs(change);
        }
        RecordIncome(s,counts);
    }
}

internal sealed partial class Offshore {
    internal readonly Dictionary<(string kind,string item),int> Income=new();
    internal readonly Dictionary<string,string> Pickups=new();
    internal string UpdatedExtra;
    void Count(string kind,string name)=>Income[(kind,name)]=Income.GetValueOrDefault((kind,name))+1;
    static JObject ReadOrders(string text){
        if(string.IsNullOrEmpty(text)||!text.Contains("\"Gather\""))return null;
        try{
            var extra=Wire.Parse<JObject>(text);
            return extra?["Gather"] is JObject {Count:>0 and <=512}?extra:null;
        }catch(JsonException){return null;}
    }
    // Only the client's saved, filtered marker orders are eligible. Match them back to the
    // actual loose item in this exact snapshot. A waypoint is never considered a work order.
    void Gather(JObject extra,double dt,ref double labor,Func<string[],HashSet<string>> available){
        if(labor<10||bins.Count==0)return;
        var orders=(JObject)extra["Gather"];
        var marks=ArrayOf(town["Markers"]).ToDictionary(m=>(int)m["PersistentIndex"]);
        if(marks.Count==0)return;
        var projects=ArrayOf(town["Projects"]).ToDictionary(p=>(int)p["PersistentIndex"]);
        var applied=extra["Applied"] as JArray??new JArray();
        var seen=applied.Values<string>().ToHashSet();
        var open=available(orders.Properties().Select(x=>x.Name).Where(k=>k.Length<=220&&!seen.Contains(k)).ToArray());
        if(open.Count==0)return;
        var sources=new Dictionary<int,(JToken item,string site)>();
        foreach(var tile in ArrayOf(root["GameWorld"]["_tiles"]))foreach(var site in ArrayOf(tile["_pointOfInterestSpawners"])){
            var pos=site["_worldPosition"];if(pos==null)continue;
            int x=(int)MathF.Round((float)pos["x"]*100),z=(int)MathF.Round((float)pos["z"]*100);
            var prefix=$"p/{tile["_index"]}/{x}/{z}/";
            foreach(var pile in ArrayOf(site["_flotsamSpawners"]).Concat(ArrayOf(site["_compositedFlotsamSpawner"])))
                foreach(var item in ArrayOf(pile["_items"]))if((int?)item["PersistentIndex"] is >=0)sources[(int)item["PersistentIndex"]]=(item,prefix);
        }
        var work=new Dictionary<int,double>();
        foreach(var order in orders.Properties().ToArray()){
            if(labor<10||Pickups.Count>=64)break;
            if(!open.Contains(order.Name)||order.Value is not JArray {Count:2} pair||pair.Any(v=>v.Type!=JTokenType.Integer))continue;
            int mid=(int)pair[0],iid=(int)pair[1];
            if(!marks.TryGetValue(mid,out var marker)||!projects.TryGetValue((int?)marker["ProjectPersistentIndex"]??-1,out var project))continue;
            int workers=(int?)project["AgentLimit"]??0;
            if(workers==0||!sources.TryGetValue(iid,out var source))continue;
            var item=source.item;int pi=(int?)item["pi"]??-1;
            if((bool?)item["IsReserved"]!=false||(bool?)item["IsSalvageAble"]!=true||!items.TryGetValue(GuidAt(item["pi"]),out var def))continue;
            if(!ArrayOf(marker["_allowedItemPropertyIndices"]).Any(i=>(int?)i["Key"]==pi&&(bool?)i["Value"]==true))continue;
            string prefix=source.site+def.Name+"/";
            if(!order.Name.StartsWith(prefix,StringComparison.Ordinal)||!int.TryParse(order.Name[prefix.Length..],out var index)||index<0||order.Name!=prefix+index)continue;
            if(!Ocean.Eligible(order.Name,def.Name))continue;
            if(work.GetValueOrDefault(mid)+10>dt*(workers<0?state.Population:workers))continue;
            int limit=limits.GetValueOrDefault(pi,-1);
            if(limit>=0&&bins.Sum(b=>Stock(b.Slot).Count(i=>(int)i["pi"]==pi))>=limit)continue;
            var bin=bins.FirstOrDefault(b=>b.Kind==0&&b.Filter!=null&&
                (((int?)b.Filter["i_acceptedTags"]??(int?)b.Filter["_acceptedTags"]??0)&def.Tags)!=0&&
                (b.Filter["_acceptedIndices"] is not JArray filter||filter.Any(v=>(int)v==pi))&&
                Stock(b.Slot).Count()+ArrayOf(b.Slot["IncomingItems"]).Count()<b.Capacity);
            if(bin==null)continue;
            var pile=item.Ancestors().OfType<JObject>().First();item.Remove();if(!ArrayOf(pile["_items"]).Any())pile.Remove();
            if(bin.Slot["Items"] is not JArray)bin.Slot["Items"]=new JArray();
            ((JArray)bin.Slot["Items"]).Add(item);sources.Remove(iid);
            labor-=10;work[mid]=work.GetValueOrDefault(mid)+10;
            Pickups.Add(order.Name,def.Name);Count("gather",def.Name);applied.Add(order.Name);order.Remove();
        }
        if(Pickups.Count>0){
            var world=root["GameWorld"];world["_salvagedItemCount"]=checked(((int?)world["_salvagedItemCount"]??0)+Pickups.Count);
            extra["Applied"]=applied;UpdatedExtra=extra.ToString(Formatting.None);
        }
    }
}

