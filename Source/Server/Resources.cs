namespace FlotsamCoop;

public sealed partial class Ocean
{
    // One request for the changes made by all agents in a frame. The caller already holds the ocean lock.
    Reply Resources(Seat seat,Request q)
    {
        var release=q.Release??[];var reserve=q.Reserve??[];
        if(release.Length>1000||reserve.Length>1000||release.Concat(reserve).Any(k=>!ValidText(k,220)))return Error("无效资源");
        foreach(var id in release)if(seat.Pending.Remove(id))reservations.Remove(id);
        var denied=new List<string>();
        foreach(var id in reserve){
            if(seat.Pending.Contains(id))continue;
            if(seat.Pending.Count>=1000||reservations.ContainsKey(id)||db.One("SELECT 1 FROM claimed WHERE id=$0",id)!=null){denied.Add(id);continue;}
            reservations.Add(id,seat);seat.Pending.Add(id);seat.RecentlyReleased.Remove(id);
        }
        return new(){Denied=denied.ToArray()};
    }
    static readonly Lazy<Dictionary<string,string>> Catalog=new(()=>{
        var asm=typeof(Ocean).Assembly;
        using var stream=asm.GetManifestResourceStream(asm.GetManifestResourceNames().Single(n=>n.EndsWith(".Console.items.json")));
        using var reader=new StreamReader(stream);return Wire.Parse<Dictionary<string,string>>(reader.ReadToEnd());
    });
    internal static bool Eligible(string key,string item){
        if(string.IsNullOrEmpty(item)||item=="RawFish"||item.StartsWith("QuestItem_")||item.StartsWith("DEPRECATED")||!Catalog.Value.ContainsKey(item))return false;
        var path=key.Split('/');
        return ((path.Length==6&&path[0]=="p")||(path.Length==7&&path[0]=="i"))&&int.TryParse(path[^1],out var n)&&n>=0
            &&(path[^2]==item||path[^2]=="RawFish"&&item is "Gobbler" or "Nibbler" or "Bloated Flounder" or "Bottle Fish");
    }
    Dictionary<string,int> Bonuses(Ship s){
        var rows=db.Rows("SELECT item,amount FROM bonus WHERE player=$0 AND amount>0",r=>(item:r.GetString(0),count:r.GetInt32(1)),s.Id);
        return rows.Count==0?null:rows.ToDictionary(p=>p.item,p=>p.count);
    }
    bool ValidDelivery(Ship s,Dictionary<string,int> items)=>items==null||items.Count<=32&&items.All(p=>p.Value is >0 and <=99 &&
        Convert.ToInt64(db.One("SELECT amount FROM bonus WHERE player=$0 AND item=$1",s.Id,p.Key))>=p.Value);
    // Credit only unique, successfully committed pickups. Debits and the resulting snapshot share the same transaction.
    void ApplyBonus(Ship s,string[] ids,Request q){
        if(q.Delivered!=null)foreach(var p in q.Delivered)
            db.Exec("UPDATE bonus SET amount=amount-$0 WHERE player=$1 AND item=$2; DELETE FROM bonus WHERE player=$1 AND item=$2 AND amount=0",p.Value,s.Id,p.Key);
        if(multiplier==1||q.Yields==null)return;
        foreach(var id in ids)if(q.Yields.TryGetValue(id,out var item)&&Eligible(id,item))
            db.Exec("INSERT INTO bonus VALUES($0,$1,$2) ON CONFLICT(player,item) DO UPDATE SET amount=amount+excluded.amount",s.Id,item,multiplier-1);
    }
}

