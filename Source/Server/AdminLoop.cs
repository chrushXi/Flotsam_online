using System.Collections.Concurrent;
using System.Net.WebSockets;
using System.Text;
using Microsoft.AspNetCore.Http;
using Newtonsoft.Json;
namespace FlotsamCoop;

// Requests and their async continuations run here. Waiting for a browser never blocks the loop.
internal sealed class AdminLoop : TaskScheduler, IDisposable {
    readonly BlockingCollection<Task> jobs=new();
    readonly Thread thread;
    public AdminLoop(string name){
        thread=new Thread(()=>{foreach(var task in jobs.GetConsumingEnumerable())TryExecuteTask(task);}){Name=name,IsBackground=true};
        thread.Start();
    }
    protected override IEnumerable<Task> GetScheduledTasks()=>jobs.ToArray();
    protected override bool TryExecuteTaskInline(Task task,bool previouslyQueued)=>false;
    protected override void QueueTask(Task task)=>jobs.Add(task);
    public Task<T> Run<T>(Func<Task<T>> work)=>Task.Factory.StartNew(work,CancellationToken.None,TaskCreationOptions.DenyChildAttach,this).Unwrap();
    public void Dispose(){jobs.CompleteAdding();thread.Join();jobs.Dispose();}
}

sealed partial class WebPanel : IDisposable {
    readonly AdminLoop loop=new("Shared Sea web console"),commands=new("Shared Sea admin commands");
    readonly Ocean.AdminReader reader;
    readonly SemaphoreSlim requests=new(96),streams=new(32);
    public async Task Dispatch(HttpContext c,CancellationToken shutdown){
        if(!requests.Wait(0)){c.Response.StatusCode=503;return;}
        try{
            using var stop=shutdown.Register(c.Abort);
            await loop.Run(async()=>{await Serve(c);return true;});
        }finally{requests.Release();}
    }
    bool Valid(string key,string ip){lock(sessions)return sessions.TryGetValue(key,out var session)&&session.until>Now&&session.ip==ip;}
    static bool IsPage(string page)=>page is "overview" or "players" or "stock" or "bans" or "security" or "game" or "runtime" or "history" or "rules" or "settings" or "income";
    static bool LiveAction(string action)=>action is "stock" or "editStock" or "cancelStock" or "freeze" or "thaw" or "rules" or "multiplier"
        or "kick" or "ban" or "unban" or "invite" or "uninvite" or "rename" or "delete" or "note" or "editNote" or "logDelete" or "worldSave" or "worldLoad";

    // HTTPS and WSS share the command queue. Never wait for the game lock on the UI scheduler.
    Task<Reply> Execute(ManageCommand q,string key,string ip)=>commands.Run(async()=>{
        if(!Valid(key,ip))return new Reply{Error="请登录"};
        var reply=q.Action is "worldSave" or "worldLoad"?await ocean.Archive(q,ip):ocean.Manage(q,ip);
        if(q.Action=="view")await ocean.WebLog("admin","查看口令 · "+ip);
        if(q.Action=="rules"&&reply.Error==null&&!ocean.Honeypot)lock(attempts){foreach(var addr in previews.Keys)attempts[addr]=7;previews.Clear();}
        return reply;
    });
    sealed class LiveRequest {
        public string Page {get;set;}
        public int Generation {get;set;}
        public int Minutes {get;set;}=60;
        public long Cursor {get;set;}
        public ManageCommand Filter {get;set;}
        public string RequestId {get;set;}
        public ManageCommand Command {get;set;}
    }
    static async Task<LiveRequest> ReadLive(WebSocket socket,byte[] buffer,CancellationToken token){
        int n=0;
        while(true){
            var part=await socket.ReceiveAsync(new ArraySegment<byte>(buffer,n,buffer.Length-n),token);
            if(part.MessageType==WebSocketMessageType.Close)return null;
            if(part.MessageType!=WebSocketMessageType.Text)throw new InvalidDataException();
            n+=part.Count;
            if(part.EndOfMessage)break;
            if(n==buffer.Length)throw new InvalidDataException();
        }
        var msg=Wire.Parse<LiveRequest>(new UTF8Encoding(false,true).GetString(buffer,0,n));
        if(msg==null||msg.Command==null&&(!IsPage(msg.Page)||msg.RequestId!=null)||
            msg.Command!=null&&(msg.Page!=null||!Guid.TryParseExact(msg.RequestId,"N",out _)))throw new InvalidDataException();
        return msg;
    }
    object Snapshot(LiveRequest sub){
        var page=sub.Page;
        var runtime=page=="runtime"?ocean.Tail(sub.Cursor,null):null;
        if(runtime?.Length>0)sub.Cursor=runtime[^1].seq;
        var q=sub.Filter??new();
        return new {generation=sub.Generation,page,runtime,
            metrics=reader.Dashboard(sub.Minutes,page),
            history=page=="history"?ocean.Archives():null,
            logs=page is "game" or "security"?reader.Events(q.Item,q.Value,q.From,q.To>0?q.To:long.MaxValue,500,page):null};
    }
    // A disconnected browser cannot cancel an accepted mutation. Track it until completion,
    // even after its socket is gone, and drain outstanding work before stopping the schedulers.
    readonly HashSet<Task> running=new();
    async Task<object> Receipt(LiveRequest msg,string key,string ip){
        var id=msg.RequestId;
        object Reject(string error)=>new{ack=id,error};
        if(!LiveAction(msg.Command.Action))return Reject("此操作不支持实时通道");
        Task<Reply> task;
        lock(running){
            if(running.Count>=32)return Reject("请稍后再试");
            lock(sessions){
                if(!Valid(key,ip))return Reject("请登录");
                var ids=sessions[key].Commands;
                if(ids.Count>=8192)return Reject("本次登录操作次数已满，请重新登录");
                if(!ids.Add(Guid.ParseExact(id,"N")))return Reject("请求已受理，请核对操作记录");
            }
            task=Execute(msg.Command,key,ip);running.Add(task);
        }
        try{
            var reply=await task;
            return new{ack=id,error=reply.Error,result=new{reply.Id,reply.Notice}};
        }catch(Exception ex){
            ocean.Runtime("ERROR","管理操作 · "+ex.GetType().Name);
            return Reject("操作结果未知，请先核对记录，切勿重复提交");
        }finally{lock(running)running.Remove(task);}
    }
    async Task Live(HttpContext c,string ip){
        var req=c.Request;var key=req.Cookies[Cookie]??"";
        if(!req.IsHttps||!c.WebSockets.IsWebSocketRequest||req.Headers.Origin!="https://"+req.Host.Value){await Fail(c,403,"请求来源不符");return;}
        if(!Valid(key,ip)){await Fail(c,401,"请登录");return;}
        if(!streams.Wait(0)){await Fail(c,503,"连接数已满");return;}
        try{
            using var socket=await c.WebSockets.AcceptWebSocketAsync();
            using var life=CancellationTokenSource.CreateLinkedTokenSource(c.RequestAborted);
            var buffer=new byte[65536];
            Task<LiveRequest> read=null;
            // One receive and one writer per socket. Receipts never write from a worker thread.
            async Task Send(object frame){
                var bytes=Encoding.UTF8.GetBytes(Wire.Json(frame));
                life.CancelAfter(8000);
                await socket.SendAsync(new ArraySegment<byte>(bytes),WebSocketMessageType.Text,true,life.Token);
                life.CancelAfter(Timeout.Infinite);
            }
            async Task Close(WebSocketCloseStatus status,string reason){
                life.CancelAfter(2000);await socket.CloseOutputAsync(status,reason,life.Token);
            }
            try{
                life.CancelAfter(10000);read=ReadLive(socket,buffer,life.Token);
                var sub=await read;life.CancelAfter(Timeout.Infinite);
                if(sub?.Command!=null)throw new InvalidDataException();
                var pending=new List<Task<object>>(4);
                var tick=Task.CompletedTask;long previous=0;
                if(sub!=null)read=ReadLive(socket,buffer,life.Token);
                while(sub!=null&&socket.State==WebSocketState.Open){
                    life.Token.ThrowIfCancellationRequested();
                    if(!Valid(key,ip)){await Close(WebSocketCloseStatus.PolicyViolation,"Login required");return;}
                    if(tick.IsCompleted){
                        previous=Environment.TickCount64;tick=Task.Delay(1000,life.Token);
                        await Send(Snapshot(sub));
                    }
                    var done=pending.FirstOrDefault(t=>t.IsCompleted);
                    if(done!=null){pending.Remove(done);await Send(await done);continue;}
                    if(read.IsCompleted){
                        var msg=await read;if(msg==null)break;
                        if(msg.Command!=null){
                            if(pending.Count>=4)await Send(new{ack=msg.RequestId,error="请稍后再试"});
                            else pending.Add(Receipt(msg,key,ip));
                        }else{
                            sub=msg;int wait=(int)Math.Max(0,50-(Environment.TickCount64-previous));
                            tick=Task.Delay(wait,life.Token);
                        }
                        read=ReadLive(socket,buffer,life.Token);continue;
                    }
                    await Task.WhenAny(pending.Cast<Task>().Append(read).Append(tick));
                }
                if(socket.State==WebSocketState.CloseReceived)await Close(WebSocketCloseStatus.NormalClosure,"");
            }catch(Exception ex)when(ex is InvalidDataException or JsonException or ArgumentException){
                try{await Close(WebSocketCloseStatus.InvalidPayloadData,"Invalid message or size over 64 KiB");}catch{socket.Abort();}
            }catch(Exception ex)when(ex is OperationCanceledException or IOException or WebSocketException){socket.Abort();}
            finally{life.Cancel();if(read!=null)try{await read;}catch{}}
        }finally{streams.Release();}
    }
    public void Dispose(){
        Task[] draining;lock(running)draining=running.ToArray();
        try{Task.WhenAll(draining).GetAwaiter().GetResult();}catch{ /* Reported by Receipt. */ }
        commands.Dispose();loop.Dispose();reader.Dispose();
    }
}
