namespace FlotsamCoop;
public sealed partial class Ocean {
    // Keep operational output independent of the persistent audit tables and the motion loop.
    readonly Queue<Entry> output=new();long serial;
    public void Runtime(string level,string message){
        lock(output){
            if(output.Count>=3000)output.Dequeue();
            output.Enqueue(new Entry(++serial,Now,level,message));
        }
    }
    public Entry[] Tail(long after,string query){lock(output)return output.Where(e=>e.seq>after&&
        (string.IsNullOrEmpty(query)||(e.kind+" "+e.message).Contains(query,StringComparison.OrdinalIgnoreCase))).TakeLast(after==0?3000:500).ToArray();}
    static string ItemTitle(string id)=>Catalog.Value.TryGetValue(id,out var title)?$"{title} [{id}]":id;
    // Compare with the last committed snapshot, not an uncommitted position/stock poll.
    void AuditInventory(Ship s,Fleet state,string kind,string reference){
        var json=db.One("SELECT state FROM ships WHERE id=$0",s.Id) as string;
        var prior=json==null?new Dictionary<string,int>():Wire.Parse<Fleet>(json).Stock??new();
        var current=state?.Stock??new();
        foreach(string id in prior.Keys.Union(current.Keys)){
            int a=prior.GetValueOrDefault(id),b=current.GetValueOrDefault(id);
            if(a!=b)Log(kind,$"#{s.Slot} {s.Name} · {ItemTitle(id)} · {a} → {b} ({b-a:+0;-0})"+(reference==null?"":" · "+reference));
        }
    }
    void AuditClaims(Ship s,string[] ids,Request q){
        foreach(var group in ids.GroupBy(k=>q.Yields?.GetValueOrDefault(k) is {} v&&ValidText(v,120)?v:k.Split('/').Reverse().Skip(1).FirstOrDefault()??"?"))
            Log("pickup",$"#{s.Slot} {s.Name} · {ItemTitle(group.Key)} × {group.Count()} · {group.First()}");
    }
}
