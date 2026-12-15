using System.Diagnostics;
using System.Threading.Channels;

namespace FlotsamCoop;

// A slow filesystem flush must not hold the ocean lock for statistics or HTTP sign-in.
// Gameplay, inventory and trade records still commit together on the original FULL connection.
internal sealed class JournalWriter : IDisposable
{
    internal sealed record Sample(int Epoch,double Elapsed,double Cpu,double Memory,int Online,double Rss);
    sealed record Record(string World,long Stamp,string Kind,string Message,Sample Metrics);
    readonly Channel<Record> queue=Channel.CreateBounded<Record>(new BoundedChannelOptions(1024){SingleReader=true});
    readonly Store store;
    readonly Action<string,string> report;
    readonly Thread writer;
    public JournalWriter(Store main,Action<string,string> report){
        this.report=report;store=new Store(main);
        writer=new Thread(Drain){Name="Shared Sea journal",IsBackground=true};writer.Start();
    }
    int epoch;
    internal void InvalidateClock()=>Interlocked.Increment(ref epoch);
    public void Measure(string world,long stamp,Sample sample){
        if(!queue.Writer.TryWrite(new(world,stamp,null,null,sample with {Epoch=Volatile.Read(ref epoch)})))report("WARN","Statistics queue full");
    }
    public ValueTask Log(string world,long stamp,string kind,string message)=>queue.Writer.WriteAsync(new(world,stamp,kind,message,null));
    void Drain(){
        var batch=new List<Record>(32);
        while(queue.Reader.WaitToReadAsync().AsTask().GetAwaiter().GetResult()){
            batch.Clear();while(batch.Count<32&&queue.Reader.TryRead(out var record))batch.Add(record);
            var timer=Stopwatch.StartNew();
            try{
                // Only the expendable clock/graph samples may use buffered WAL writes.
                store.Exec(batch.Any(r=>r.Kind!=null)?"PRAGMA synchronous=FULL":"PRAGMA synchronous=NORMAL");
                store.Atomic(()=>{
                    var world=(string)store.One("SELECT world FROM ocean");
                    foreach(var r in batch){
                        if(r.World!=world)continue; // A reset invalidates work queued for the old ocean.
                        if(r.Metrics is {} m){
                            if(m.Epoch!=Volatile.Read(ref epoch))continue;
                            store.Exec("UPDATE ocean SET elapsed=max(elapsed,$0)",m.Elapsed);
                            store.Exec("INSERT OR REPLACE INTO samples VALUES($0,$1,$2,$3,$4)",r.Stamp,m.Cpu,m.Memory,m.Online,m.Rss);
                            store.Exec("DELETE FROM samples WHERE stamp<$0",r.Stamp-86400);
                        }else{
                            store.Exec("INSERT INTO events(stamp,kind,message) VALUES($0,$1,$2)",r.Stamp,r.Kind,r.Message);
                            store.Exec("DELETE FROM events WHERE seq <= (SELECT MAX(seq) FROM events)-100000");
                        }
                    }
                });
                if(timer.ElapsedMilliseconds>=500)report("WARN",$"Journal commit {timer.ElapsedMilliseconds} ms ({batch.Count} records)");
            }catch(Exception e){
                string text=$"Journal write failed ({batch.Count} records): {e.GetType().Name}";
                report("ERROR",text);Console.Error.WriteLine(text);
            }
        }
    }
    public void Dispose(){queue.Writer.TryComplete();writer.Join();store.Dispose();}
}
