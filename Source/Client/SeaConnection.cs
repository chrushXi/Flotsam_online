using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using M4.Session;
using PajamaLlama.Persistence;
using UnityEngine;

namespace FlotsamCoop
{
    // One ordered writer per connection. Only the main thread owns callbacks and game objects.
    internal sealed class SeaConnection
    {
        sealed class Work { public Task<Reply> Result; public Action<Reply> Complete; public string Kind; public float Ms; }
        readonly Queue<Work> replies=new Queue<Work>();
        readonly Link client;
        Task tail=Task.CompletedTask;
        volatile bool closed;
        readonly Action<Reply> update;
        public SeaConnection(Link link,Action<Reply> update){client=link;this.update=update;if(update!=null)client.StartStream();}
        public int Count=>replies.Count;
        public float LastPing;
        public bool Waiting=>client.Waiting;
        public void Post(Request q,Action<Reply> complete=null){
            if(closed||replies.Count>=128)throw new IOException("网络请求积压，请重连后再试");
            var job=new Work{Kind=q.Op,Complete=complete};
            job.Result=tail.ContinueWith(previous=>{
                if(previous.IsFaulted)throw previous.Exception.GetBaseException();
                if(closed)throw new OperationCanceledException();
                if(q.Frozen!=null){q.Save=SaveCopy.Encode(q.Frozen);q.Frozen=null;}
                if(q.Save!=null){
                    using(var bytes=new MemoryStream()){
                        using(var zip=new GZipStream(bytes,System.IO.Compression.CompressionLevel.Fastest,true))zip.Write(q.Save,0,q.Save.Length);
                        q.Save=bytes.ToArray();
                    }
                    if(q.Save.Length>Wire.MaxSave)throw new InvalidDataException("存档超出传输限制");
                }
                var timer=Stopwatch.StartNew();Reply r;
                try{r=client.Ask(q);}catch(Exception e){throw new IOException("Network operation "+q.Op+" after "+timer.ElapsedMilliseconds+" ms",e);}
                job.Ms=Math.Max(1,(float)timer.Elapsed.TotalMilliseconds-r.ServerMs);
                if(r.Error!=null&&(complete==null||q.Op=="state"||q.Op=="poll"||q.Op=="stage"||q.Op=="seed"||q.Op=="save"&&r.Error!="交易结算中"))throw new IOException(r.Error);
                return r;
            },CancellationToken.None,TaskContinuationOptions.None,TaskScheduler.Default);
            tail=job.Result;replies.Enqueue(job);
        }
        public void Pump(){
            int budget=12;
            while(!closed&&budget-->0){
                // Check completion first. The reader enqueues every earlier push before it
                // completes a receipt, even when both arrive during this Unity frame.
                bool complete=replies.Count>0&&replies.Peek().Result.IsCompleted;
                var frame=client.Streaming?client.PeekFrame():null;
                if(frame!=null&&frame.Pushed){
                    client.DropFrame();if(frame.Error!=null)throw new IOException(frame.Error);update(frame);continue;
                }
                if(!complete)break;
                var job=replies.Dequeue();var r=job.Result.GetAwaiter().GetResult();
                if(client.Streaming){
                    if(!ReferenceEquals(frame,r))throw new IOException("响应顺序异常");
                    client.DropFrame();
                }
                if(job.Kind=="poll"||job.Kind=="state")LastPing=job.Ms;
                job.Complete?.Invoke(r);
            }
        }
        public void Close(){
            closed=true;replies.Clear();var t=tail;
            Task.Run(()=>{try{client.Dispose();}catch{}});
            t.ContinueWith(task=>{var ignored=task.Exception;},TaskScheduler.Default);
        }
    }
    public sealed partial class Coop
    {
        SeaConnection channel;
        bool polling,saving,requestQuit,quitAllowed,bonusBusy;
        string exitMessage;
        float exitStarted,bonusRetry;
        readonly HashSet<string> sends=new HashSet<string>();
        readonly HashSet<string> confirmedClaims=new HashSet<string>();
        readonly Dictionary<string,int> claimVersions=new Dictionary<string,int>();
        int claimVersion;
        internal bool Confirmed(string key)=>confirmedClaims.Contains(key)&&!Gone(key);
        readonly HashSet<string> wants=new HashSet<string>(),drops=new HashSet<string>();
        readonly Dictionary<string,string> yields=new Dictionary<string,string>();
        readonly Dictionary<string,int> delivered=new Dictionary<string,int>();
        readonly HashSet<string> inSave=new HashSet<string>();
        void ClearNetwork(){
            motion?.Dispose();motion=null;channel?.Close();channel=null;polling=saving=bonusBusy=false;
            syncRequest=null;
            sends.Clear();confirmedClaims.Clear();claimVersions.Clear();wants.Clear();drops.Clear();yields.Clear();delivered.Clear();inSave.Clear();exitMessage=null;bonusRetry=0;
        }
        void Post(Request q,Action<Reply> complete=null)=>channel.Post(q,complete);
        internal bool Reserve(string key){
            if(Gone(key)||staged!=null||exitMessage!=null||hasEnded)return false;
            drops.Remove(key);wants.Add(key);claimVersions[key]=++claimVersion;return true;
        }
        internal void Collected(string key,Item item=null){
            confirmedClaims.Remove(key);claimVersions.Remove(key);pending.Add(key);
            if(item!=null&&item.Properties&&!item.IsQuestItem&&!item.Properties.IsSuperItem)yields[key]=item.Properties.name;
            nextSave=Math.Min(nextSave,Time.realtimeSinceStartup+2.5f);
        }
        internal bool Gone(string k)=>taken.Contains(k)||pending.Contains(k);
        internal void Release(string key){confirmedClaims.Remove(key);claimVersions.Remove(key);if(!Gone(key)&&!wants.Remove(key))drops.Add(key);}
        void FlushResources(){
            if(wants.Count==0&&drops.Count==0)return;
            var q=new Request{Op="resources",Reserve=wants.ToArray(),Release=drops.ToArray()};wants.Clear();drops.Clear();
            var batch=q.Reserve.ToDictionary(k=>k,k=>claimVersions.TryGetValue(k,out var id)?id:0);
            void Result(string key,bool ok){
                if(pending.Contains(key)){if(!ok)throw new IOException("救援地点已被其他船队领取，请重新载入");return;}
                if(!claimVersions.TryGetValue(key,out int current)||current!=batch[key])return;
                if(ok){confirmedClaims.Add(key);return;}
                claimVersions.Remove(key);confirmedClaims.Remove(key);harvest.Denied(key);nextScan=0;
                toast="其他船队已预订这份物资";
            }
            if(hello.ResourceMultiplier==0){ // previous release, no batch support
                foreach(var id in q.Release)Post(new Request{Op="release",Resource=id});
                foreach(var id in q.Reserve)Post(new Request{Op="reserve",Resource=id},r=>Result(id,r.Error==null));
                return;
            }
            Post(q,r=>{
                if(r.Error!=null&&r.Error!="交易结算中")throw new IOException(r.Error);
                var rejected=new HashSet<string>(r.Error==null?r.Denied??Array.Empty<string>():q.Reserve);
                foreach(var id in q.Reserve)Result(id,!rejected.Contains(id));
            });
        }
        bool fallbackCopy;
        string syncRequest;
        Request Snapshot(string op){
            var timer=Stopwatch.StartNew();var state=views.Capture(simTime);state.PingMs=ping;
            if(!GameManager.PersistenceManager.TryGetWorldPersistentData(out var world))throw new IOException("无法安全创建浮城快照");
            WorldPersistentData frozen=null;byte[] bytes=null;Dictionary<string,int[]> orders=null;
            try{
                if(!Worker)orders=harvest.Orders();
                if(!fallbackCopy){
                    try{frozen=SaveCopy.Freeze(world);}
                    catch(Exception e){fallbackCopy=true;Logger.LogWarning("SHARED_SEA native save fallback: "+e);}
                }
                if(frozen==null){
                    bytes=PersistenceLifeCycle.Serialize(world,false);
                    if(bytes==null||bytes.Length>48*1024*1024)throw new IOException("浮城快照无效或过大");
                }
            }finally{PersistenceLifeCycle.OnPostPersistenceAction();}
            var commit=pending.Where(k=>!inSave.Contains(k)).ToArray();
            var q=new Request{Op=op,SyncId=syncRequest,Marks=Worker?null:waypoints.ToArray(),Frozen=frozen,Save=bytes,Extra=Wire.Json(new ExtraData{Expansion=expansion,Ids=views.Metadata(),PlayTime=GameManager.TimeManager.ReturnTotalTimePlayed(),Applied=applied.ToArray(),Gather=orders}),State=state,Commit=commit};
            if(commit.Length!=0)q.Yields=commit.Where(yields.ContainsKey).ToDictionary(k=>k,k=>yields[k]);
            if(delivered.Count>0)q.Delivered=new Dictionary<string,int>(delivered);
            if(timer.ElapsedMilliseconds>50)Logger.LogWarning("SHARED_SEA snapshot main thread "+timer.ElapsedMilliseconds+" ms");
            return q;
        }
        void CheckSave(float now){
            if(saving||now<nextSave||status.Deal?.Phase=="stage"||staged!=null||channel.Count>=5)return;
            SaveShip();
        }
        void SaveShip(){
            if(!ready||staged!=null||hasEnded||!WorldReady||Community.PlayerCommunity.Agents.Count==0)return;
            if(saving){nextSave=Math.Min(nextSave,Time.realtimeSinceStartup+.5f);return;}
            SubmitSave(Snapshot("save"));
        }
        void SubmitSave(Request q,Action confirmed=null){
            FlushResources();saving=true;nextSave=Time.realtimeSinceStartup+15;
            inSave.UnionWith(q.Commit);delivered.Clear();
            Post(q,r=>{
                saving=false;inSave.Clear();
                if(r.Error!=null){
                    if(q.Commit.Length!=0||q.Adjustment!=null||q.Delivered!=null)throw new IOException(r.Error);
                    nextSave=0;return;
                }
                foreach(var key in q.Commit){taken.Add(key);pending.Remove(key);yields.Remove(key);}
                if(syncRequest==q.SyncId)syncRequest=null;else if(syncRequest!=null)nextSave=0;
                if(exitMessage!=null)Logger.LogInfo("SHARED_SEA checkpoint acknowledged during handoff");
                confirmed?.Invoke();
            });
        }
        void GrantBonus(Reply r,float now){
            if(r.Bonus==null||now<bonusRetry||saving||bonusBusy||staged!=null||r.Deal!=null||pending.Count!=0||r.Adjustment!=null||exitMessage!=null)return;
            bonusRetry=now+4;int budget=12;
            foreach(var pair in r.Bonus){
                var p=Prop(pair.Key);if(!p||p.IsSuperItem||(p.Tags&Item.Tags.Quest)!=0)continue;
                int added=0;
                while(budget>0&&added<pair.Value&&Community.PlayerCommunity.Inventory.FitsItem(p)&&Community.PlayerCommunity.SpawnItemToAvailableStorage(p)){added++;budget--;}
                if(added>0)delivered[pair.Key]=added;if(budget==0)break;
            }
            if(delivered.Count==0)return;
            var first=delivered.First();bonusBusy=true;SubmitSave(Snapshot("save"),()=>{bonusBusy=false;ItemNotice("采集加成已入库",first.Key,first.Value);});
        }
        float quitDeadline;
        void QuitAfterUnload(){
            // The game must release active salvage projects before Unity destroys their markers.
            quitDeadline=Time.realtimeSinceStartup+12;
            if(!AtMenu&&!LoadingScreen.IsLoading&&Session.Profile?.ActiveRun!=null){
                try{Session.Profile.EndRun();}catch(Exception ex){Logger.LogWarning(ex);quitDeadline=Time.realtimeSinceStartup;}
            }
        }
        bool WantsQuit(){
            if(quitAllowed)return true;
            if(requestQuit)return false;
            if(link==null||!ready)return true;
            requestQuit=true;if(exitMessage==null)Exit(true,"已关闭");return false;
        }
        void DrainExit(float now){
            if(now-exitStarted>Wire.WaitLimitSeconds+5){Logger.LogWarning("SHARED_SEA handoff timed out; latest actions may be unconfirmed");Exit(false,"交接超时，服务器将从最近一次同步继续运行");return;}
            if(channel.Count!=0||saving)return;
            if(finalSave&&WorldReady&&!hasEnded&&staged==null){finalSave=false;SaveShip();if(saving)return;}
            Logger.LogInfo("SHARED_SEA handoff queue drained");
            Exit(false,exitMessage);
        }
        bool finalSave;
    }
}

