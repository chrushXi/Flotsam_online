using System;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
namespace FlotsamCoop {
    // A second TLS stream on the same endpoint. Neither direction waits for the business RPC queue.
    internal sealed class MotionChannel:IDisposable {
        readonly string player,token,pin;
        readonly IPEndPoint address;
        volatile bool stop;
        volatile Link current;
        volatile Pose pose;
        readonly object sync=new object();MotionFrame latest;
        // Large broadcasts may be split across multiple TLS records with the same tick.
        readonly System.Collections.Generic.Dictionary<uint,Pose> poses=new System.Collections.Generic.Dictionary<uint,Pose>();
        long written,read,captured;
        public MotionChannel(Link main,Reply hello){
            address=main.Endpoint;pin=main.PeerPin;player=hello.Player;token=hello.MotionKey;
            new Thread(Run){IsBackground=true,Name="Sea movement"}.Start();
        }
        public void Publish(Pose sample){pose=sample;captured++;}
        public MotionFrame Take(){lock(sync){var f=latest;latest=null;poses.Clear();return f;}}
        public string Metrics()=>"sample="+captured+" sent="+Interlocked.Read(ref written)+" received="+Interlocked.Read(ref read);
        void Run(){
            while(!stop){
                using(var c=new Link())try{
                    current=c;c.Open(address,pin,5000);if(stop)break;
                    var ack=c.Ask(new Request{Op="motion",Id=player,Key=token});if(ack.Notice!="motion")throw new IOException();
                    var stream=c.MotionStream;var one=new Pose[1];var clock=Stopwatch.StartNew();long seq=0;
                    var rx=new Thread(()=>Receive(c,stream)){IsBackground=true,Name="Sea frames"};rx.Start();
                    while(!stop&&rx.IsAlive){
                        double due=clock.Elapsed.TotalSeconds*MotionFrame.Hz;
                        if(due<seq+1){Thread.Sleep(Math.Max(1,(int)((seq+1-due)*1000/MotionFrame.Hz)));continue;}
                        seq=(long)due;one[0]=pose;if(one[0]==null)continue;
                        var bytes=MotionFrame.Pack(seq,one);stream.Write(bytes,0,bytes.Length);Interlocked.Increment(ref written);
                    }
                }catch(Exception){/* Slow snapshots remain authoritative if this optional channel fails. */}
                finally{current=null;}
                for(int i=0;i<20&&!stop;i++)Thread.Sleep(100);
            }
        }
        void Receive(Link c,Stream s){
            try{var reader=new BinaryReader(s);long seq=0;
                while(!stop&&current==c){var f=MotionFrame.Read(reader);if(f.Frame<seq||current!=c)return;seq=f.Frame;
                    Interlocked.Increment(ref read);lock(sync){
                        if(latest!=null&&latest.Frame==f.Frame){foreach(var item in latest.Ships)poses[item.Id]=item;foreach(var item in f.Ships)poses[item.Id]=item;
                            f.Ships=new Pose[poses.Count];poses.Values.CopyTo(f.Ships,0);}
                        else poses.Clear();latest=f;
                    }}
            }catch(Exception){}finally{try{c.Dispose();}catch{}}
        }
        public void Dispose(){stop=true;var c=current;Task.Run(()=>{try{c?.Dispose();}catch{}});}
    }
}
