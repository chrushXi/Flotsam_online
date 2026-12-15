using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using Newtonsoft.Json;

namespace FlotsamCoop
{
    public static class Wire
    {
        public const int WaitLimitSeconds=120;
        public const int Version=2, DefaultPort=80, MaxFrame=16*1024*1024, MaxSave=8*1024*1024;
        public const int MaxMarks=5, DaySeconds=900;
        public const float ViewRange=160, TradeRange=40;
        public const string Build="24830B47DB1BC737C107425D131DA4A6F36715BF19416AF1E4A1212875E9E698";
        public static string Hex(byte[] bytes)=>BitConverter.ToString(bytes).Replace("-", "");
        public static string Hash(byte[] bytes){using(var sha=SHA256.Create())return Hex(sha.ComputeHash(bytes));}
        public static string Hash(string text)=>Hash(Encoding.UTF8.GetBytes(text));
        public static string RoomCode()
        {
            var digits=new char[8];var bytes=new byte[16];int i=0;
            using(var rng=RandomNumberGenerator.Create())while(i<digits.Length){
                rng.GetBytes(bytes);foreach(var b in bytes){if(b>=250)continue;digits[i++]=(char)('0'+b%10);if(i==digits.Length)break;}}
            return new string(digits);
        }
        public static string RandomKey(){var b=new byte[32];using(var rng=RandomNumberGenerator.Create())rng.GetBytes(b);return Hex(b);}
        static readonly JsonSerializerSettings Settings=new JsonSerializerSettings {MaxDepth=24,NullValueHandling=NullValueHandling.Ignore,TypeNameHandling=TypeNameHandling.None,FloatParseHandling=FloatParseHandling.Double,DateParseHandling=DateParseHandling.None,MetadataPropertyHandling=MetadataPropertyHandling.Ignore};
        public static string Json(object data)=>JsonConvert.SerializeObject(data,Settings);
        public static T Parse<T>(string data)=>JsonConvert.DeserializeObject<T>(data,Settings);
        static void Fill(Stream s,byte[] b){int off=0;while(off<b.Length){int got=s.Read(b,off,b.Length-off);if(got==0)throw new EndOfStreamException();off+=got;}}
        public static T Read<T>(Stream s,int max=MaxFrame) where T:class
        {
            var h=new byte[4];Fill(s,h);int n=(h[0]<<24)|(h[1]<<16)|(h[2]<<8)|h[3];
            if(n<2||n>max)throw new InvalidDataException("Invalid packet size");
            var b=new byte[n];Fill(s,b);return Parse<T>(new UTF8Encoding(false,true).GetString(b))??throw new InvalidDataException();
        }
        public static void Write(Stream s,object data)
        {
            var b=Encoding.UTF8.GetBytes(Json(data));int n=b.Length;if(n>MaxFrame)throw new InvalidDataException("Packet too large");
            var block=new byte[n+4];block[0]=(byte)(n>>24);block[1]=(byte)(n>>16);block[2]=(byte)(n>>8);block[3]=(byte)n;
            Buffer.BlockCopy(b,0,block,4,n);s.Write(block,0,block.Length);s.Flush();
        }
    }
    public sealed class Link:IDisposable
    {
        TcpClient tcp;
        readonly object io=new object(); SslStream ssl;
        public IPEndPoint Endpoint {get;private set;}
        public string PeerPin {get;private set;}
        public void Open(IPEndPoint server,string expectedPin=null,int timeout=7000)
        {
            if(expectedPin!=null&&(expectedPin.Length!=64||!Array.TrueForAll(expectedPin.ToCharArray(),Uri.IsHexDigit)))
                throw new ArgumentException("服务器身份记录损坏");
            Endpoint=server;tcp=new TcpClient(server.AddressFamily){NoDelay=true,ReceiveTimeout=timeout<7000?timeout:35000,SendTimeout=timeout<7000?timeout:35000};
            var pending=tcp.BeginConnect(server.Address,server.Port,null,null);
            using(var wait=pending.AsyncWaitHandle) if(!wait.WaitOne(timeout))throw new TimeoutException("连接超时");
            tcp.EndConnect(pending);
            bool mismatch=false,certificateChecked=false;
            ssl=new SslStream(tcp.GetStream(),false,(_,cert,chain,errors)=>{
                certificateChecked=true;
                if(cert==null)return false;
                string actual=Wire.Hash(cert.GetRawCertData());
                if(expectedPin!=null){
                    mismatch=!string.Equals(expectedPin,actual,StringComparison.OrdinalIgnoreCase);
                    if(mismatch)return false;
                }else{
                    // First use: only accept the game's self-issued certificate, then pin it after login.
                    using(var leaf=new X509Certificate2(cert)){
                        var now=DateTime.UtcNow;
                        if(leaf.Subject!="CN=flotsam.local"||leaf.Issuer!=leaf.Subject||
                            now<leaf.NotBefore.ToUniversalTime()||now>leaf.NotAfter.ToUniversalTime())return false;
                    }
                }
                PeerPin=actual;return true;
            });
            // Use the requested IP as the TLS target. The certificate CN is not a routing hostname.
            try{ssl.AuthenticateAsClient(server.Address.ToString(),null,SslProtocols.Tls12,false);}
            catch(Exception ex) when(mismatch){throw new AuthenticationException("服务器身份已更改，请确认地址后删除旧记录再添加",ex);}
            catch(Exception ex) when(certificateChecked&&PeerPin==null){throw new AuthenticationException("服务器证书无效，请核对地址和系统时间",ex);}
            catch(Exception ex) when(ex is IOException||ex is SocketException||ex is AuthenticationException){
                throw new AuthenticationException("TLS 握手失败，请检查联机服务和端口映射",ex);
            }
            if(PeerPin==null)throw new AuthenticationException("无法验证服务器证书");
        }
        readonly Dictionary<string,Piece[]> offline=new Dictionary<string,Piece[]>();
        void RestoreFleet(Member[] members){
            if(members==null)return;
            var keep=new HashSet<string>();
            foreach(var m in members){
                if(m.Online||m.Dead||m.Worker||m.State==null)continue;
                if(m.ReuseParts&&offline.TryGetValue(m.Id,out var parts))m.State.Parts=parts;
                if(m.State.Parts!=null){keep.Add(m.Id);offline[m.Id]=m.State.Parts;}
            }
            if(keep.Count!=offline.Count)foreach(var id in new List<string>(offline.Keys))if(!keep.Contains(id))offline.Remove(id);
        }
        public volatile bool Waiting;
        // Negotiated only after hello. Keep one reader and one serialized writer on the TLS stream.
        // Publish the exact wire order, so a trade completion cannot overtake its checkpoint.
        readonly System.Collections.Concurrent.ConcurrentQueue<Reply> frames=new System.Collections.Concurrent.ConcurrentQueue<Reply>();
        readonly System.Collections.Concurrent.BlockingCollection<Reply> receipts=new System.Collections.Concurrent.BlockingCollection<Reply>(1);
        volatile Exception disconnected;
        public bool Streaming {get;private set;}
        public void StartStream(){
            if(Streaming)throw new InvalidOperationException();
            Streaming=true;
            new System.Threading.Thread(Receive){IsBackground=true,Name="Sea updates"}.Start();
        }
        void Receive(){
            try{
                while(true){
                    var reply=Wire.Read<Reply>(ssl);
                    if(reply.Waiting){Waiting=true;continue;}
                    Waiting=false;
                    if(frames.Count>=256)throw new IOException("状态接收积压，请重连");
                    if(reply.Pushed)RestoreFleet(reply.Members);
                    frames.Enqueue(reply);
                    if(!reply.Pushed&&!receipts.TryAdd(reply))throw new IOException("响应顺序异常");
                }
            }catch(Exception ex){disconnected=ex;receipts.CompleteAdding();}
        }
        public Reply PeekFrame(){
            var failure=disconnected;
            if(frames.TryPeek(out var r))return r;
            if(failure!=null)throw new IOException("联机中断",failure);
            return null;
        }
        public void DropFrame(){frames.TryDequeue(out _);}

        public Reply Ask(Request request){
            lock(io){
                request.Progress=request.Op!="ping"&&request.Op!="motion";
                request.CacheOffline=request.Op=="poll";
                Wire.Write(ssl,request);
                try{
                    if(Streaming){
                        if(!receipts.TryTake(out var ack,Wire.WaitLimitSeconds*1000))throw new IOException("服务器响应超时",disconnected);
                        return ack;
                    }
                    long started=System.Diagnostics.Stopwatch.GetTimestamp();
                    while(true){
                        var reply=Wire.Read<Reply>(ssl);
                        if(!reply.Waiting){if(request.CacheOffline)RestoreFleet(reply.Members);return reply;}
                        if(!request.Progress||System.Diagnostics.Stopwatch.GetTimestamp()-started>Wire.WaitLimitSeconds*System.Diagnostics.Stopwatch.Frequency)
                            throw new IOException("服务器同步超时");
                        Waiting=true; // progress is neither a receipt nor a reason to replay the request
                    }
                }finally{Waiting=false;}
            }
        }
        // Dedicated duplex stream only after the motion handshake. One reader and one writer.
        public Stream MotionStream=>ssl;
        public void Dispose(){tcp?.Close();ssl?.Dispose();}
    }
    public sealed partial class Request
    {
        [JsonProperty(DefaultValueHandling=DefaultValueHandling.Ignore)] public bool Progress,CacheOffline,CanSync,Live;
        public string SyncId;
        public Waypoint[] Marks;
        public string Op,Name,Key,Password,Build,Target,Id,Resource,Layout,Worker;
        public ManageCommand Manage;
        public string Adjustment,AdjustmentError;
        public int Protocol,Speed,Tile,Cursor,Quantity,Want,Revision;
        public string Message;
        public string Item,ForItem;
        public Fleet State;
        public byte[] Save;
        public string[] Commit,Release,Reserve;
        public Dictionary<string,string> Yields;
        public Dictionary<string,int> Delivered;
        public string Extra;
    }
    public sealed class Reply
    {
        [JsonProperty(DefaultValueHandling=DefaultValueHandling.Ignore)] public bool Waiting,Live,Pushed;
        [JsonProperty(DefaultValueHandling=DefaultValueHandling.Ignore)] public int ServerMs;
        [JsonProperty(DefaultValueHandling=DefaultValueHandling.Ignore)] public int WorldAuto;
        // Personal login snapshot only. Do not attach to Member, Fleet or periodic updates.
        public AwayReport Report;
        public Fleet Anchor;
        public string Error,Player,World,Id,Extra,Notice,MotionKey,SyncId;
        public Waypoint[] Marks;
        public SeaRules Rules;
        public Dictionary<int,int[]> Density;
        public int Slot,Seed,Speed,Capacity,Cursor,Count;
        public double Seconds;
        public bool Fresh,Dead,Yield,Busy,Stopping;
        public byte[] Save;
        public Member[] Members;
        public Loot[] Taken;
        public string[] Denied;
        public int ResourceMultiplier;
        public Dictionary<string,int> Bonus;
        public Trade Deal;
        public AdminView Admin;
        public StockChange Adjustment;
        public ChatLine[] Messages;
    }
    public sealed class AwayReport {
        public long Start,End;
        public bool Partial;
        public ResourceChange[] Items;
    }
    public sealed class ResourceChange {
        public string Item;
        public int Before,After;
        [JsonIgnore] public int Delta=>After-Before;
    }
    public sealed class ManageCommand {
        public string Action,Value,Item,Note,Confirm,Category;
        public SeaRules Rules;
        public long From,To;
        public string[] Ids;
        public int Quantity;
    }
    public sealed class SeaRules {
        public int? Capacity,Clock;
        public bool? Honeypot,AutoSave;
        public int? AutoKeep,ManualKeep;
        public int Harvest=1,Debris=1,Islands=1,SaveSeconds=30,Guard=1;
    }
    public sealed class AdminView {
        public SeaRules Rules;
        public string[] Incidents;
        public AdminPlayer[] Players;
        public Ban[] Bans;
        public StockChange[] Changes;
        public string Room;
        public int Capacity,ResourceMultiplier;
    }
    public sealed class AdminPlayer {
        public string Id,Name,Ip;
        public int Slot,Population,Day;
        public float Ping,MotionHz;
        public bool Online,Dead,Worker;
        public long Updated;
        public Dictionary<string,int> Stock;
    }
    public sealed class Ban {public string Ip,Note;public long Since;}
    public sealed class StockChange {public string Id,Player,Item,Status;public int Quantity;public long Created;}
    public sealed class Waypoint { public float X,Z; }
    public sealed class Member
    {
        public string Id,Name;
        public int Slot;
        public bool Online,Worker,Dead;
        public Waypoint[] Marks;
        [JsonProperty(DefaultValueHandling=DefaultValueHandling.Ignore)] public bool ReuseParts;
        public Fleet State;
    }
    public sealed class Fleet
    {
        public float X,Z,Yaw,SimSeconds,PingMs;
        public int Population,Day,Production;
        public Piece[] Parts;
        public Dictionary<string,int> Stock;
        public float Distance(Fleet other){if(other==null)return float.PositiveInfinity;float dx=X-other.X,dz=Z-other.Z;return (float)Math.Sqrt(dx*dx+dz*dz);}
        public Fleet Far()=>new Fleet{X=X,Z=Z,Yaw=Yaw,Population=Population,Day=Day,PingMs=PingMs};
    }
    public sealed class Piece
    {
        public string Id,Kind,Asset,Action;
        public int Variant,Animation;
        public float X,Y,Z,Yaw,Phase;
    }
    public sealed class Loot {public int Seq;public string Id,Owner;}
    public sealed class Trade
    {
        public string Id,A,B,Item,ForItem,Phase;
        public int Quantity,Want;
        public bool ConfirmA,ConfirmB,Gift,Negotiated;
        public int Revision;
        public string Turn,Remark;
    }
    public sealed class ChatLine {
        public string From,Name,To,Text;
        public long Time;
    }
}

