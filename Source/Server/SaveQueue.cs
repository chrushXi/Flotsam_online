using System.Threading.Channels;

namespace FlotsamCoop;

// Exactly one writer for incoming snapshots. Holding the response until COMMIT preserves
// the order of saves, trades, grants and disconnects on each game connection.
internal sealed class SaveQueue : IDisposable
{
    sealed record Work(Ocean.Seat Seat, Request Request, TaskCompletionSource<Reply> Done,long Started);
    readonly Channel<Work> pending=Channel.CreateBounded<Work>(new BoundedChannelOptions(8){
        SingleReader=true,FullMode=BoundedChannelFullMode.Wait,AllowSynchronousContinuations=false});
    readonly Thread writer;
    readonly Ocean world;
    public SaveQueue(Ocean world){
        this.world=world;
        writer=new Thread(Drain){Name="Shared Sea checkpoint writer",IsBackground=true};
        writer.Start();
    }
    public async Task<Reply> Commit(Ocean.Seat seat,Request request,CancellationToken token){
        var done=new TaskCompletionSource<Reply>(TaskCreationOptions.RunContinuationsAsynchronously);
        await pending.Writer.WriteAsync(new Work(seat,request,done,Environment.TickCount64),token);
        // Once queued the work must finish before the session can be released or reused.
        return await done.Task;
    }
    void Drain(){
        while(pending.Reader.WaitToReadAsync().AsTask().GetAwaiter().GetResult()){
            while(pending.Reader.TryRead(out var work)){
                var waiting=Environment.TickCount64-work.Started;
                if(waiting>=500)world.Runtime("WARN",$"checkpoint queue={waiting} ms");
                try{work.Done.SetResult(world.Handle(work.Seat,work.Request));}
                catch(Exception ex){work.Done.SetException(ex);}
            }
        }
    }
    public void Dispose(){pending.Writer.TryComplete();writer.Join();}
}
