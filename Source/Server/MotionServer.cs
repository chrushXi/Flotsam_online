using System.Buffers.Binary;
using System.Diagnostics;
namespace FlotsamCoop;

internal sealed class MotionPeer {
    internal readonly uint Id;
    internal readonly CancellationTokenSource Stop;
    internal volatile Pose Latest;
    internal long At;
    internal volatile float Rate;
    internal MotionPeer(string player,CancellationTokenSource stop){Id=Pose.Key(player);Stop=stop;}
    internal void Close(){try{Stop.Cancel();}catch(ObjectDisposedException){}}
}
public sealed partial class Ocean {
    internal MotionPeer AttachMotion(Request q,string ip,CancellationTokenSource end){
        lock(this){
            if(q.Id==null||!ships.TryGetValue(q.Id,out var s)||s.Dead||s.Seat is not {Worker:false} seat||seat.Ip!=ip||seat.MotionKey!=q.Key)return null;
            seat.Peer?.Close();seat.Peer=new MotionPeer(s.Id,end);RefreshPeers();return seat.Peer;
        }
    }
    internal void DetachMotion(string id,MotionPeer peer){lock(this){if(ships.TryGetValue(id,out var s)&&s.Seat?.Peer==peer)s.Seat.Peer=null;RefreshPeers();}}
    volatile MotionPeer[] activePeers=[];
    void RefreshPeers()=>activePeers=ships.Values.Where(s=>s.Seat?.Peer!=null&&!s.Dead).Select(s=>s.Seat.Peer).ToArray();
    internal MotionPeer[] MotionPeers()=>activePeers;
}
public sealed partial class PortServer {
    // Shared frame clock. Slow writers have no pending frame queue and cannot hold up any other connection.
    readonly long origin=Stopwatch.GetTimestamp();
    double Clock=>(Stopwatch.GetTimestamp()-origin)*(double)MotionFrame.Hz/Stopwatch.Frequency;
    async Task Motion(Stream input,Stream output,Request q,string ip,CancellationTokenSource end){
        var peer=ocean.AttachMotion(q,ip,end);if(peer==null)return;
        var token=end.Token;Task writer=null;
        try{
            await Send(output,new Reply{Notice="motion"},token);writer=Broadcast(peer,output);
            var head=new byte[2];var period=Stopwatch.StartNew();int count=0;long seq=0;
            while(!token.IsCancellationRequested){
                end.CancelAfter(6000);await input.ReadExactlyAsync(head,token);int size=BinaryPrimitives.ReadUInt16LittleEndian(head);
                if(size<26||size>26+20*MotionFrame.MaxActors)return;
                var payload=new byte[size];await input.ReadExactlyAsync(payload,token);
                var f=MotionFrame.Decode(payload,1);if(f.Ships.Length!=1||f.Frame<=seq||++count>150)return;
                seq=f.Frame;var p=f.Ships[0];p.Id=peer.Id;
                Interlocked.Exchange(ref peer.At,Environment.TickCount64);peer.Latest=p;
                if(period.ElapsedMilliseconds>=1000){peer.Rate=(float)Math.Round(count/period.Elapsed.TotalSeconds,1);count=0;period.Restart();}
            }
        }finally{peer.Close();ocean.DetachMotion(q.Id,peer);if(writer!=null)await writer;}
    }
    async Task Broadcast(MotionPeer peer,Stream output){
        var token=peer.Stop.Token;long sent=0;
        try{
            while(!token.IsCancellationRequested){
                double clock=Clock;long frame=(long)clock;
                if(frame<=sent){await Task.Delay(Math.Max(1,(int)((sent+1-clock)*1000/MotionFrame.Hz)),token);continue;}
                sent=frame;var mine=peer.Latest;var nearby=new List<Pose>();int length=9;
                if(mine!=null)foreach(var other in ocean.MotionPeers()){
                    if(other==peer||other.Stop.IsCancellationRequested||other.Latest is not {} p||Environment.TickCount64-Interlocked.Read(ref other.At)>500)continue;
                    float dx=mine.X-p.X,dz=mine.Z-p.Z;
                    if(dx*dx+dz*dz>Wire.ViewRange*Wire.ViewRange)continue; // distant ships already travel on the chart feed
                    int bytes=17+p.Actors.Length*20;
                    if(length+bytes>MotionFrame.MaxBytes||nearby.Count==255){
                        await output.WriteAsync(MotionFrame.Pack(frame,nearby.ToArray()),token);nearby.Clear();length=9;
                    }
                    nearby.Add(p);length+=bytes;
                }
                await output.WriteAsync(MotionFrame.Pack(frame,nearby.ToArray()),token);
            }
        }finally{peer.Close();}
    }
}

