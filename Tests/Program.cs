using FlotsamCoop;
using System.Net.WebSockets;
using Newtonsoft.Json.Linq;
using System.IO.Compression;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Security.Authentication;
using System.Diagnostics;

string dir=Path.Combine(Path.GetTempPath(),"FlotsamCoopTests-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(dir);
int passed=0;
void Check(bool ok,string name){if(!ok)throw new Exception(name);Console.WriteLine("PASS "+name);passed++;}
Check(Enumerable.Range(0,100).All(_=>System.Text.RegularExpressions.Regex.IsMatch(Wire.RoomCode(),"^[0-9]{8}$")),"eight digit room codes");
IPEndPoint Parse(string text){
 if(!ServerAddress.TryParse(text,out var endpoint,out string message))throw new Exception(message);
 return endpoint;
}
if(OperatingSystem.IsWindows())Check(new Options().Port==80,"Windows host defaults to the join port");
Check(Parse("127.0.0.1").Equals(new IPEndPoint(IPAddress.Loopback,80)),"plain loopback defaults to 80");
Check(Parse("192.0.2.42").Port==80&&Parse(" 192.0.2.42:58080 ").Port==58080&&Parse("192.0.2.42").Port==80,"bare IP never inherits previous port");
Check(Parse("127.0.0.1:1").Port==1&&Parse("127.0.0.1:65535").Port==65535&&Parse("127.0.0.1：8080").Port==8080,"port boundaries and Chinese colon");
Check(Parse("[::1]:58080").Port==58080&&Parse("::1").Equals(new IPEndPoint(IPAddress.IPv6Loopback,80)),"IPv6 endpoint syntax");
foreach(var input in new[]{null,"", "  ", "127.1", "2130706433", "127.0.0.256", "127.0.0.1:", "127.0.0.1:0", "127.0.0.1:-1", "127.0.0.1:65536", "127.0.0.1:80:90", "127.0.0.1:abc", "127.0.0.1:80/path", "http://127.0.0.1", "[::1]:", "[::1]80", "[127.0.0.1]:80", "0.0.0.0", "::"}){
 if(ServerAddress.TryParse(input,out var invalid,out var error)||invalid!=null||string.IsNullOrEmpty(error))throw new Exception("Accepted invalid endpoint: "+input);
}
Check(true,"reject blank, malformed, abbreviated, ambiguous and out-of-range addresses");
var settingsDir=Directory.CreateDirectory(Path.Combine(dir,"player")).FullName;
var settings=new RoomSettings(settingsDir);var prefs=Path.Combine(settingsDir,"last-room.json");
var legacy=Wire.RandomKey();var legacyServer=Parse("127.0.0.1:58080");var other=Parse("127.0.0.1");
Check(settings.LoadName()==""&&settings.KnownPin(legacyServer)==null,"no preconfigured server");
File.WriteAllText(prefs,Wire.Json(new[]{"船长","127.0.0.1","58080",legacy}));
Check(settings.LoadName()=="船长"&&settings.KnownPin(legacyServer)==legacy&&settings.KnownPin(other)==null,"legacy nickname and pin migrate per IP and port");
settings.SaveName("船长");Check(Wire.Parse<string[]>(File.ReadAllText(prefs)).SequenceEqual(new[]{"船长"}),"no address or credentials saved in preferences");
var key=settings.Identity(legacy);Check(key==new RoomSettings(settingsDir).Identity(legacy.ToLowerInvariant()),"reuse saved ship identity by certificate");
File.WriteAllText(Path.Combine(settingsDir,Wire.Hash(other.ToString())+".pin"),"invalid");
try{settings.KnownPin(other);throw new Exception("corrupt pin ignored");}catch(InvalidDataException){Check(true,"invalid stored certificate blocks automatic trust");}
using(var listener=new TcpListener(IPAddress.Loopback,0)){
 listener.Start();
 var close=Task.Run(()=>{using var peer=listener.AcceptTcpClient();});
 try{using var l=new Link();l.Open((IPEndPoint)listener.LocalEndpoint,null);throw new Exception("missing TLS accepted");}
 catch(AuthenticationException ex){Check(ex.Message.Contains("TLS 握手失败")&&ex.InnerException!=null,"TLS disconnect gives a handshake-specific error and retains cause");}
 close.GetAwaiter().GetResult();
}
var pass=Wire.RandomKey();var ak=Wire.RandomKey();var bk=Wire.RandomKey();var id="";string pin="";
byte[] Save(string tag){using var m=new MemoryStream();using(var z=new GZipStream(m,CompressionMode.Compress))z.Write(Encoding.UTF8.GetBytes(Wire.Json(new{GameWorld=new{_tiles=new[]{1}},Communities=new[]{new{Type=1}},GameTime=new{Days=new[]{1}},PersistentProperties=new{},tag})));return m.ToArray();}
Fleet Ship(float x,int amount,int water=0)=>new(){X=x,Population=3,Parts=[new(){Kind="agent",Asset="Drifter",Id="1"}],Stock=new(){{"plastic",amount},{"water",water}}};
Request Hello(string name,string key)=>new(){Op="hello",Name=name,Password=pass,Key=key,Build=Wire.Build,Protocol=Wire.Version};
Request Snap(string tag,int n,float x=0,int w=0)=>new(){Op="save",State=Ship(x,n,w),Save=Save(tag)};
Link Connect(PortServer port){var l=new Link();l.Open(new IPEndPoint(IPAddress.Loopback,port.Port),port.Pin);return l;}
using(var world=new Ocean(dir,pass,2))using(var port=new PortServer(world,dir,"127.0.0.1",0)){
 port.Start();pin=port.Pin;
 // The certificate's CN cannot be sent as a routing name for an IP connection.
 using(var listener=new TcpListener(IPAddress.Loopback,0)){
  listener.Start();
  var observe=Task.Run(()=>{
   using var peer=listener.AcceptTcpClient();peer.ReceiveTimeout=5000;
   using var tls=new SslStream(peer.GetStream());
   using var cert=X509CertificateLoader.LoadPkcs12FromFile(Path.Combine(dir,"server.pfx"),null);
   tls.AuthenticateAsServer(cert,false,SslProtocols.Tls12,false);
   return tls.TargetHostName;
  });
  using var l=new Link();l.Open((IPEndPoint)listener.LocalEndpoint,null);
  string target=observe.GetAwaiter().GetResult();
  Check(l.PeerPin==pin&&(string.IsNullOrEmpty(target)||target==IPAddress.Loopback.ToString()),"IP join never presents a fixed DNS routing name");
 }
 var endpoint=Parse("127.0.0.1:"+port.Port);
 using(var auto=new Link()){auto.Open(endpoint,null);Check(auto.PeerPin==pin,"automatic first-use TLS fingerprint");}
 settings.Remember(endpoint,pin);
 using(var known=new Link()){known.Open(endpoint,new RoomSettings(settingsDir).KnownPin(endpoint));Check(known.PeerPin==pin,"stored certificate reconnect");}
 try{using var bad=new Link();bad.Open(new IPEndPoint(IPAddress.Loopback,port.Port),Wire.RandomKey());throw new Exception("pin accepted");}catch(AuthenticationException ex){Check(ex.Message.Contains("身份已更改"),"TLS rejects mismatched pin and reports certificate change");}
 using(var wrong=Connect(port)){var h=Hello("a",ak);h.Password="wrong";Check(wrong.Ask(h).Error!=null,"room password");}
 using(var wrong=Connect(port)){var h=Hello("a",ak);h.Build="wrong";h.Protocol++;Check(wrong.Ask(h).Error!=null,"protocol mismatch");}
 using var a=Connect(port);var firstHello=Hello("甲",ak);firstHello.Build="other";var aa=a.Ask(firstHello);id=aa.Player;Check(id!=null&&aa.Fresh,"first player has no privileges");
 using(var blocked=Connect(port))Check(blocked.Ask(Hello("b",bk)).Error!=null,"join blocked during map creation");
 Check(a.Ask(new(){Op="seed",Save=Save("0")}).Error==null&&a.Ask(Snap("a0",5)).Error==null,"seed + first checkpoint");
 using var b=Connect(port);var bb=b.Ask(Hello("乙",bk));Check(bb.Player!=id&&bb.Save.SequenceEqual(Save("0"))&&aa.Seed==bb.Seed,"private ships and shared map");
 Check(b.Ask(Snap("b0",0,9,3)).Error==null,"second checkpoint");
 Check(a.Ask(new(){Op="poll"}).Members.Single().Slot==bb.Slot&&aa.Slot==1&&bb.Slot==2,"stable roster slots");
 using(var dup=Connect(port))Check(dup.Ask(Hello(" 甲 ",Wire.RandomKey())).Error.Contains("名称已被使用"),"name conflict");
 using(var dup=Connect(port))Check(dup.Ask(Hello("乙",ak)).Error.Contains("名称已被使用"),"cannot impersonate from existing identity");
 using(var dup=Connect(port))Check(dup.Ask(Hello("甲",ak)).Error!=null,"exclusive simulation");
 using(var full=Connect(port))Check(full.Ask(Hello("c",Wire.RandomKey())).Error!=null,"capacity");
 Check(a.Ask(new(){Op="layout",Tile=0,Layout="same"}).Error==null&&b.Ask(new(){Op="layout",Tile=0,Layout="other"}).Error!=null,"tile conflict");
 Check(b.Ask(new(){Op="speed",Speed=0}).Error!=null&&a.Ask(new(){Op="speed",Speed=2}).Error!=null,"no in-game speed administration");
 Check(b.Ask(new(){Op="poll",State=Ship(500,0,3)}).Members[0].State.Parts==null&&b.Ask(new(){Op="poll",State=Ship(9,0,3)}).Members[0].State.Parts.Length==1,"near/far replicas");
 using(var ping=new Link()){ping.Open(endpoint);Check(ping.Ask(new(){Op="ping"}).Notice=="pong"&&world.Count==2,"status check creates no ship");}
 Check(a.Ask(new(){Op="manage",Manage=new(){Action="view"}}).Error!=null,"normal players cannot manage");
 Check(a.Ask(new(){Op="chat",Message="hello",Target=bb.Player}).Error==null&&b.Ask(new(){Op="poll"}).Messages.Single().From==aa.Player,"private chat");
 var proposal=a.Ask(new(){Op="propose",Target=bb.Player,Item="plastic",Quantity=1});
 var order=b.Ask(new(){Op="poll"}).Deal;
 Check(order.Turn==bb.Player&&order.Want==0&&b.Ask(new(){Op="counter",Item="water",Quantity=1,Id=proposal.Id,Revision=1}).Error==null,"recipient picks return item");
 Check(a.Ask(new(){Op="confirm",Id=proposal.Id,Revision=1}).Error!=null&&a.Ask(new(){Op="bargain",Id=proposal.Id,Revision=2,Message="再加一点"}).Error==null,"stale price refused + bargain");
 Check(b.Ask(new(){Op="counter",Item="water",Quantity=2,Id=proposal.Id,Revision=3}).Error==null&&a.Ask(new(){Op="poll"}).Deal.Want==2,"counteroffer visible to sender");
 a.Ask(new(){Op="reject",Id=proposal.Id});
 var gift=a.Ask(new(){Op="gift",Target=bb.Player,Item="plastic",Quantity=1});var present=b.Ask(new(){Op="poll"}).Deal;
 Check(present.Gift&&present.ConfirmA&&!present.ConfirmB&&present.Turn==bb.Player,"gift awaits one-click claim");
 b.Ask(new(){Op="reject",Id=gift.Id});
 var q=new Request{Op="reserve",Resource="tile0/resource"};var first=Task.Run(()=>a.Ask(q));var second=Task.Run(()=>b.Ask(q));Task.WaitAll(first,second);
 bool won=first.Result.Error==null;Check(won!=(second.Result.Error==null),"simultaneous loot reservation");var win=won?a:b;var snap=won?Snap("a0",5):Snap("b0",0,9,3);snap.Commit=[q.Resource];
 Check(win.Ask(snap).Error==null&&a.Ask(q).Error!=null&&b.Ask(new(){Op="poll"}).Taken.Length==1,"loot committed with checkpoint");
 string Deal(){var offer=a.Ask(new(){Op="offer",Target=bb.Player,Item="plastic",Quantity=2,ForItem="water",Want=1});if(offer.Error!=null)throw new Exception(offer.Error);var c=new Request{Op="confirm",Id=offer.Id};a.Ask(c);b.Ask(c);return offer.Id;}
 var trade=Deal();var sa=Snap("a1",3,0,1);sa.Op="stage";sa.Id=trade;var sb=Snap("b1",2,9,2);sb.Op="stage";sb.Id=trade;
 Check(a.Ask(sa).Error==null&&b.Ask(sb).Error==null&&a.Ask(new(){Op="poll"}).Notice.Contains("交易成功"),"two-phase trade");
 Check(a.Ask(sa).Error!=null,"duplicate trade refused");
 Check(world.Events("trade","",0,long.MaxValue,100,"game").Any(e=>e.message.Contains(trade)&&e.message.Contains("→")),"two-sided trade deltas have a transaction id");
 var interrupted=Deal();var pending=Snap("rollback",1,0,2);pending.Op="stage";pending.Id=interrupted;Check(a.Ask(pending).Error==null,"trade prepare");
 b.Dispose();Thread.Sleep(150);Check(a.Ask(new(){Op="poll"}).Error!=null,"disconnect invalidates uncommitted exchange");a.Dispose();Thread.Sleep(150);
 using(var full=Connect(port))Check(full.Ask(Hello("3",Wire.RandomKey())).Error==null,"offline saves free online slots");
 var jobs=world.ScheduleWorkers();Check(jobs.Length==2,"two worker reservations");
 var j=jobs.Single(v=>v.ship==id);using var worker=Connect(port);var w=Hello("",j.token);w.Worker=id;Check(worker.Ask(w).Save.SequenceEqual(Save("a1")),"worker sees last committed save");
 using(var returner=Connect(port))Check(returner.Ask(Hello("甲",ak)).Error=="交接中"&&worker.Ask(new(){Op="poll"}).Yield,"exclusive worker handoff");worker.Dispose();Thread.Sleep(100);
 using var a2=Connect(port);using var b2=Connect(port);var joined=a2.Ask(Hello("甲",ak));b2.Ask(Hello("乙",bk));Check(joined.Player==id&&joined.Save.SequenceEqual(Save("a1")),"reconnect identity and rollback");
 a2.Dispose();Thread.Sleep(100);Check(b2.Ask(new(){Op="speed",Speed=3}).Error!=null,"no captain migration");
 world.Backup(Path.Combine(dir,"copy.db"));Check(File.Exists(Path.Combine(dir,"copy.db")),"live SQLite backup");
}
using(var world=new Ocean(dir,pass,2))using(var port=new PortServer(world,dir,"127.0.0.1",0)){
 port.Start();using var l=Connect(port);var restored=l.Ask(Hello("甲",ak));Check(port.Pin==pin&&restored.Player==id&&restored.Save.SequenceEqual(Save("a1"))&&l.Ask(new(){Op="poll"}).Taken.Length==1,"server restart");
 Check(l.Ask(new(){Op="death",State=new(){Population=0}}).Dead&&l.Ask(new(){Op="rebirth"}).Save.SequenceEqual(Save("0")),"independent death and rebirth");
}
using(var world=new Ocean(Path.Combine(dir,"four"),pass,4))using(var port=new PortServer(world,Path.Combine(dir,"four"),"127.0.0.1",0)){
 port.Start();var links=new List<Link>();for(int i=0;i<4;i++){var l=Connect(port);links.Add(l);l.Ask(Hello("Fleet"+i,Wire.RandomKey()));if(i==0)l.Ask(new(){Op="seed",Save=Save("4")});l.Ask(Snap("4",3,i));}
 using(var dup=Connect(port))Check(dup.Ask(Hello("  ＦLEET0 ",Wire.RandomKey())).Error.Contains("名称已被使用"),"normalized duplicate name");
 var sw=Stopwatch.StartNew();Parallel.ForEach(links,l=>{for(int n=0;n<100;n++){var r=l.Ask(new(){Op="poll",State=Ship(n,3)});if(r.Members.Length!=3)throw new Exception("missing player");}});Check(true,"4 TLS clients x 100 updates in "+sw.ElapsedMilliseconds+"ms");links.ForEach(l=>l.Dispose());
}
var many=Path.Combine(dir,"many");
using(var world=new Ocean(many,pass,0))using(var port=new PortServer(world,many,"127.0.0.1",0)){
 port.Start();var clients=new List<Link>();for(int i=0;i<18;i++){var l=Connect(port);clients.Add(l);var h=l.Ask(Hello("Crew"+i,Wire.RandomKey()));if(h.Slot!=i+1)throw new Exception(h.Error);if(i==0)l.Ask(new(){Op="seed",Save=Save("18")});l.Ask(Snap("18",2,i));}
 Check(world.Online==18&&clients[0].Ask(new(){Op="poll"}).Members.Length==17,"18 online without four-player limit");
 Check(world.Manage(new(){Action="rules",Rules=new(){Capacity=7,Clock=2,Harvest=25,Debris=25,Islands=25}}).Error==null&&world.Online==18,"hot limit does not disconnect players");
 using(var full=Connect(port))Check(full.Ask(Hello("Another",Wire.RandomKey())).Error.Contains("已满"),"full room notice");
 clients.ForEach(l=>l.Dispose());SpinWait.SpinUntil(()=>world.Online==0,3000);
 Check(world.Count==18&&world.Online==0,"offline saves do not consume seats");
 Check(world.Events(null,"",0,long.MaxValue,99,"game").All(e=>e.kind=="inventory")&&world.Events(null,"",0,long.MaxValue,99,"game").Count==18&&world.Events(null,"",0,long.MaxValue,99,"security").Any(e=>e.kind=="join"),"separate game and security trails");
}
using(var world=new Ocean(many,pass,4)){var r=world.Manage(new(){Action="view"}).Admin.Rules;Check(world.Limit==7&&r.Clock==2&&r.Harvest==25&&r.Islands==25&&r.Debris==25,"limits and 25x persist");}
var opsDir=Directory.CreateDirectory(Path.Combine(dir,"operations")).FullName;
using(var world=new Ocean(opsDir,pass,4)){
 var local=new Ocean.Seat();var remote=new Ocean.Seat();var otherSeat=new Ocean.Seat();
 world.Identify(local,IPAddress.Loopback,new());world.Identify(remote,IPAddress.Parse("192.0.2.9"),new());world.Identify(otherSeat,IPAddress.Parse("192.0.2.10"),new());
 Reply M(string action,string[] ids=null,string value=null,int qty=0)=>world.Manage(new(){Action=action,Ids=ids,Value=value,Item="plastic",Quantity=qty,Confirm=action=="reset"?"RESET":"DELETE"});
 var a=world.Login(local,Hello("host",ak),true);world.Handle(local,new(){Op="seed",Save=Save("start")});world.Handle(local,Snap("local",5));
 var b=world.Login(remote,Hello("visitor",bk),false);world.Handle(remote,Snap("guest",5));world.Login(otherSeat,Hello("third",Wire.RandomKey()),false);world.Handle(otherSeat,Snap("other",1));
 Check(world.Handle(local,new(){Op="manage",Manage=new(){Action="reset",Confirm="RESET"}}).Error!=null,"loopback without owner grant is not admin");
 world.Handle(local,new(){Op="chat",Target=b.Player,Message="private"});Check(world.Handle(otherSeat,new(){Op="poll"}).Messages==null,"private message invisible to third player");
 var loot=new Request{Op="reserve",Resource="wood/1"};world.Handle(local,loot);world.Handle(local,new(){Op="release",Resource=loot.Resource});
 var snap=Snap("take",6);snap.Commit=[loot.Resource];Check(world.Handle(local,snap).Error==null,"take after local cancellation commits once");
 Check(world.Handle(local,snap).Error!=null,"claimed item cannot commit twice");
 loot.Resource="wood/2";world.Handle(local,loot);world.Handle(local,new(){Op="release",Resource=loot.Resource});world.Handle(remote,loot);snap.Commit=[loot.Resource];Check(world.Handle(local,snap).Error!=null,"late take cannot steal another reservation");
 world.Handle(remote,new(){Op="release",Resource=loot.Resource});
 Check(M("view").Admin.ResourceMultiplier==1&&M("multiplier",qty:26).Error!=null&&M("multiplier",qty:0).Error!=null,"multiplier defaults and limits");
 Check(world.Handle(remote,new(){Op="manage",Manage=new(){Action="multiplier",Quantity=8}}).Error!=null,"only an admin can change the map multiplier");
 Check(M("multiplier",qty:3).Error==null&&world.Handle(remote,new(){Op="poll"}).ResourceMultiplier==3,"map multiplier propagated to fleet");
 const string wood="p/0/-35/55/WetWood/1",island="i/0/-2/15/1/PlasticBuoyant/2",rescue="i/0/-2/15/r/1";
 var batch=new Request{Op="resources",Reserve=[wood,island,rescue]};
 Check(world.Handle(local,batch).Denied.Length==0&&world.Handle(remote,batch).Denied.Length==3,"batched exclusive resource claims");
 var gather=Snap("gather",6);gather.Commit=batch.Reserve;gather.Yields=new(){[wood]="WetWood",[island]="PlasticBuoyant",[rescue]="WetWood"};
 Check(world.Handle(local,gather).Error==null&&world.Handle(local,gather).Error!=null,"multiplied resources cannot be committed twice");
 var bonus=world.Handle(local,new(){Op="poll"}).Bonus;
 Check(bonus.Count==2&&bonus["WetWood"]==2&&bonus["PlasticBuoyant"]==2&&world.Handle(remote,new(){Op="poll"}).Bonus==null,"only collector credited, rescue excluded");
 var give=Snap("partial",7);give.Delivered=new(){["WetWood"]=1};Check(world.Handle(local,give).Error==null&&world.Handle(local,new(){Op="poll"}).Bonus["WetWood"]==1,"partial delivery for limited storage");
 give.Delivered["WetWood"]=2;Check(world.Handle(local,give).Error!=null,"overdraw blocked");
 give.Delivered=new(){["WetWood"]=1,["PlasticBuoyant"]=2};Check(world.Handle(local,give).Error==null&&world.Handle(local,give).Error!=null&&world.Handle(local,new(){Op="poll"}).Bonus==null,"delivery saved atomically without replay");
 Check(world.Handle(remote,new(){Op="chat",Message=new string('海',180)}).Error==null&&world.Handle(remote,new(){Op="chat",Message=new string('海',181)}).Error!=null,"180 character chat limit");
 Check(M("stock",[b.Player],qty:2).Error==null,"enqueue inventory adjustment");var change=world.Handle(remote,new(){Op="poll"}).Adjustment;var inventory=Snap("stock",7);inventory.Adjustment=change.Id;
 Check(world.Handle(remote,inventory).Error==null&&world.Handle(remote,inventory).Error!=null&&world.Handle(remote,new(){Op="poll"}).Adjustment==null,"inventory commit is atomic and cannot replay");
 Check(M("kick",["192.0.2.9"]).Error==null&&world.Handle(remote,new(){Op="poll"}).Error!=null&&world.Count==3,"kick IP retains saved ship");
 Check(M("ban",["192.0.2.9","192.0.2.10"]).Error==null&&world.Online==1&&world.Login(remote,Hello("visitor",bk),false).Error!=null,"batch IP ban");
 Check(M("unban",["192.0.2.9"]).Error==null&&M("rename",[b.Player],"guest").Error==null,"unban and rename");
 Check(M("password",value:"testing-rotated").Error==null&&world.Login(remote,Hello("guest",bk),false).Error!=null,"old password rejected after rotation");
 Check(world.Manage(new(){Action="reset"}).Error!=null&&world.Count==3,"reset requires confirmation");
 Check(M("reset").Error==null&&world.Count==0&&world.Online==0&&M("view").Admin.Bans.Length==0&&M("view").Admin.ResourceMultiplier==1&&world.Handle(local,snap).Error!=null,"reset removes players, bans and stale saves");
 var fresh=new Ocean.Seat();var h=Hello("new",ak);h.Password="testing-rotated";var start=world.Login(fresh,h,true);Check(start.World!=a.World&&start.Save==null&&start.Slot==1,"fresh ocean after reset");
}
var optDir=Path.Combine(dir,"multiplier");
using(var world=new Ocean(optDir,pass,4)){var seat=new Ocean.Seat();world.Identify(seat,IPAddress.Loopback,new());world.Login(seat,Hello("host",ak),true);Check(world.Handle(seat,new(){Op="manage",Manage=new(){Action="multiplier",Quantity=4}}).Error!=null&&world.Manage(new(){Action="multiplier",Quantity=4}).Error==null,"LAN player cannot administer");}
using(var world=new Ocean(optDir,pass,4))Check(world.Manage(new(){Action="view"}).Admin.ResourceMultiplier==4,"multiplier persists after restart");
var guardDir=Path.Combine(dir,"rules");
using(var world=new Ocean(guardDir,pass,4)){
 var owner=new Ocean.Seat();var visitor=new Ocean.Seat();var remoteIp=IPAddress.Parse("192.0.2.44");
 world.Identify(owner,IPAddress.Loopback,new());world.Identify(visitor,remoteIp,new());
 world.Login(owner,Hello("home",ak),true);world.Handle(owner,new(){Op="seed",Save=Save("sea")});world.Handle(owner,Snap("host",9));
 var guest=world.Login(visitor,Hello("guest",bk),false);world.Handle(visitor,Snap("guest",4));
 Check(guest.Rules.Guard==1&&guest.Rules.SaveSeconds==30&&guest.Rules.Harvest==1,"safe defaults for existing worlds");
 Reply SetRules(int guard,int debris=2,int islands=3,int seconds=55)=>world.Manage(new(){Action="rules",Rules=new(){Guard=guard,Debris=debris,Islands=islands,SaveSeconds=seconds,Harvest=4}});
 var tile=new Request{Op="layout",Tile=0,Layout="first"};world.Handle(owner,tile);
 Check(SetRules(4).Error!=null&&SetRules(0,0).Error!=null&&SetRules(1,2,26).Error!=null&&SetRules(1,2,2,9).Error!=null&&SetRules(1,1,1,86401).Error!=null,"rule boundaries and atomic validation");
 Check(SetRules(0).Error==null&&world.Manage(new(){Action="view"}).Admin.Rules.Guard==0&&world.Handle(visitor,new(){Op="poll"}).Density[0].SequenceEqual(new[]{2,3}),"Web changes density on existing tiles");
 int Incidents()=>world.Events("guard","",0,long.MaxValue,50).Count;
 var bad=new Request{Op="manage",Manage=new(){Action="rules",Rules=new(){Guard=3}}};
 Check(world.Handle(visitor,bad).Error!=null&&Incidents()==0&&world.Online==2,"off keeps authorization but no guard log");
 SetRules(1,1,1);world.Handle(visitor,bad);world.Handle(visitor,bad);
 Check(Incidents()==1&&world.Online==2&&world.Manage(new(){Action="view"}).Admin.Incidents.Length==1,"record only and suppress duplicates");
 var newer=world.Handle(visitor,new(){Op="layout",Tile=1,Layout="next"});
 Check(newer.Density[0].SequenceEqual(new[]{2,3})&&newer.Density[1].SequenceEqual(new[]{1,1}),"lower density preserves old tiles, applies to new ones");
 SetRules(2);world.Handle(visitor,new(){Op="poll",State=Ship(2000,1)});
 Check(world.Online==2,"isolated movement jump is not punished");
 var over=Snap("grant",2);over.Delivered=new(){["WetWood"]=99};
 Check(world.Handle(visitor,over).Error!=null&&world.Online==1&&!world.Banned(remoteIp.ToString())&&Incidents()==2,"kick preserves ship and permits reconnect");
 Check(world.Login(visitor,Hello("guest",bk),false).Player==guest.Player,"kicked player can rejoin");
 SetRules(3);world.Handle(visitor,bad);
 Check(world.Online==1&&world.Banned(remoteIp.ToString())&&Incidents()==3&&world.Login(visitor,Hello("guest",bk),false).Error!=null,"automatic IP ban with audit");
 world.Handle(owner,over);Check(!world.Banned("127.0.0.1")&&world.Online==1,"LAN owner protected from automatic lockout");
}
using(var world=new Ocean(guardDir,pass,4)){
 var rules=world.Manage(new(){Action="view"}).Admin.Rules;
 Check(rules.Guard==3&&rules.Harvest==4&&rules.SaveSeconds==55&&rules.Islands==3&&rules.Debris==2,"all rules persist across restarts");
 world.Manage(new(){Action="reset",Confirm="RESET"});rules=world.Manage(new(){Action="view"}).Admin.Rules;
 Check(rules.Guard==1&&rules.Harvest==1&&rules.SaveSeconds==30&&rules.Islands==1&&rules.Debris==1,"reset clears all rule overrides");
}
var motionDir=Path.Combine(dir,"motion");
using(var world=new Ocean(motionDir,pass,4))using(var port=new PortServer(world,motionDir,"127.0.0.1",0)){
 port.Start();using var a=Connect(port);using var b=Connect(port);
 var wa=a.Ask(Hello("A",ak));a.Ask(new(){Op="seed",Save=Save("start")});a.Ask(Snap("one",2));var wb=b.Ask(Hello("B",bk));b.Ask(Snap("two",3));
 Link JoinMotion(Reply w){var link=Connect(port);Check(link.Ask(new(){Op="motion",Id=w.Player,Key=w.MotionKey}).Notice=="motion","authenticated motion connection");return link;}
 using var ma=JoinMotion(wa);using var mb=JoinMotion(wb);
 using var reader=new BinaryReader(mb.MotionStream);var watch=Stopwatch.StartNew();int frames=0;long last=0;bool seen=false;
 while(watch.ElapsedMilliseconds<2000){var bytes=MotionFrame.Pack(++frames,[new Pose{X=28,Actors=[new(){Id=21,X=3.5f}]}]);ma.MotionStream.Write(bytes);mb.MotionStream.Write(bytes);
  var frame=MotionFrame.Read(reader);if(frame.Frame<=last)throw new Exception("motion order");last=frame.Frame;
  if(frame.Ships.Length==1&&frame.Ships[0].Id==Pose.Key(wa.Player)&&frame.Ships[0].Actors[0].X==3.5f)seen=true;
 }
 Check(seen&&frames>95&&frames<145,"duplex motion relay, poses and increasing ticks: "+frames+" broadcasts / 2 s");
 ma.Dispose();Check(a.Ask(new(){Op="poll"}).Members.Length==1,"motion fallback keeps gameplay");
 a.Dispose();Thread.Sleep(150);bool ended=false;try{using var again=JoinMotion(wa);}catch(IOException){ended=true;}Check(ended,"motion session ends with main connection");
}
if(OperatingSystem.IsWindows()){
 var list=settings.Update(null,Parse("127.0.0.1"),"host",pass);Check(list.Count==1&&list[0].Password==pass&&!File.ReadAllText(Path.Combine(settingsDir,"servers.json")).Contains(pass),"encrypted room history round trip");
 var changed=settings.Update(list[0].Address,Parse("127.0.0.1:1234"),"new name",bk);Check(changed.Count==1&&changed[0].Password==bk&&changed[0].Name=="new name","edit saved address, nickname and room code");
 Check(settings.Update(changed[0].Address,null,null,null).Count==0,"delete bookmark");
}
var historyDir=Path.Combine(dir,"history");
using(var world=new Ocean(historyDir,pass,4)){
 var a=new Ocean.Seat();var b=new Ocean.Seat();var request=Hello("甲",ak);request.CanSync=true;
 var first=world.Login(a,request,true);world.Handle(a,new(){Op="seed",Save=Save("seed")});world.Handle(a,Snap("before",3));
 world.Login(b,Hello("乙",bk),true);world.Handle(b,Snap("second",2));
 Reply Config(bool auto,int keep=2)=>world.Manage(new(){Action="rules",Rules=new(){AutoSave=auto,AutoKeep=keep,ManualKeep=2,SaveSeconds=10}});
 Reply SaveWorld()=>world.Archive(new(){Action="worldSave"}).GetAwaiter().GetResult();
 Reply Restore(string id)=>world.Archive(new(){Action="worldLoad",Ids=[id],Confirm="RESTORE"}).GetAwaiter().GetResult();
 Check(Config(false,0).Error!=null&&Config(false,201).Error!=null&&Config(false).Error==null,"history bounds and disable automatic saves");
 world.Tick(1800);Check(world.WorldDay==3&&world.Archives().Length==0,"server calendar independent of autosaves");
 var saving=world.Archive(new(){Action="worldSave"});string sync=null;
 Check(SpinWait.SpinUntil(()=>{sync=world.Handle(a,new(){Op="poll"}).SyncId;return sync!=null;},3000)&&!saving.IsCompleted,"server requests a live sync before manual save");
 var fresh=Snap("shared",9);fresh.SyncId=sync;fresh.Marks=[new(){X=32,Z=-54}];world.Handle(a,fresh);
 var manual=saving.GetAwaiter().GetResult();Check(manual.Id!=null&&world.Archives().Single().kind=="manual","manual world save when auto is disabled");
 world.Leave(a);world.Leave(b);
 world.Tick(900);world.Sample(0,0);Check(world.WorldDay==4&&world.Online==0,"empty world advances");
 a=new();world.Login(a,Hello("甲",ak),true);world.Handle(a,new(){Op="reserve",Resource="future"});var later=Snap("after",1);later.Commit=["future"];world.Handle(a,later);
 world.Handle(a,new(){Op="layout",Tile=33,Layout="later"});world.Manage(new(){Action="freeze"});world.Tick(1800);
 Check(world.WorldDay==4&&world.Speed==0,"freeze stops empty and populated world clocks");
 Check(Restore("missing").Error!=null&&world.Count==2,"refuse unknown archive without mutating the world");
 var restored=Restore(manual.Id);Check(restored.Error==null&&world.Speed==0&&world.WorldDay==3&&world.Online==0,"full rollback keeps administrative freeze");
 Check(world.Handle(a,Snap("stale",99)).Error!=null&&world.Archives().Any(x=>x.kind=="safety"),"invalidate pre-rollback writers and retain safety copy");
 var after=new Ocean.Seat();var result=world.Login(after,Hello("甲",ak),true);var fleet=world.Handle(after,new(){Op="poll"});
 Check(result.Save.SequenceEqual(Save("shared"))&&result.Marks.Single().X==32&&fleet.Taken.Length==0&&fleet.Density==null&&fleet.Members.Single().State.Population==3&&!fleet.Members.Single().Online,"restore ships, offline roster, inventory, chart marks, layout and claims");
 world.Leave(after);world.Manage(new(){Action="thaw"});Config(true);
 for(int n=0;n<4;n++){
   world.Tick(11);var m=SaveWorld();Check(m.Error==null,"concurrent manual and scheduled backup "+n);
 }
 var history=world.Archives();Check(history.Count(x=>x.kind=="auto")==2&&history.Count(x=>x.kind=="manual")==2&&history.Count(x=>x.kind=="safety")==1,"independent rotations and protection copy");
 var broken=history.First(x=>x.kind=="auto");File.WriteAllText(Path.Combine(historyDir,"world-saves",broken.id+".db"),"corrupt");
 Check(Restore(broken.id).Error!=null&&world.Count==2&&world.WorldDay==3,"invalid backup rejected without overwriting active world");
}
using(var world=new Ocean(historyDir,pass,4)){
 Check(world.WorldDay==3&&world.Count==2&&world.Manage(new(){Action="view"}).Admin.Rules.AutoKeep==2,"restored clock and retention survive restart, stale samples ignored");
}
using(var world=new Ocean(Path.Combine(dir,"industry"),pass,4)){
 var a=new Ocean.Seat();var b=new Ocean.Seat();var hello=Hello("甲",ak);hello.CanSync=true;world.Login(a,hello,true);world.Handle(a,new(){Op="seed",Save=Save("map")});
 var order=new {AmountToProduce=2,QueueIndex=0,PropertiesIndex=3};
 var bin=new {SubInventoryType=0,Items=Enumerable.Range(0,2).Select(i=>new{PersistentIndex=i,pi=1,IsReserved=false,IsSalvageAble=true}).ToArray()};
 var factory=new {GameWorld=new{_tiles=new[]{1}},GameTime=new{Days=new[]{1}},Communities=new[]{new{Type=1,Agents=new[]{1,2,3},Buildables=new object[]{
  new{BuildPhase=1,IsActive=true,PropertiesIndex=0,PersistentIndex=0,Inventory=new{_subInventories=new[]{bin}},Extendables=new[]{new{__type="Storage:#",i_acceptedTags=1064703}}},
  new{BuildPhase=1,IsActive=true,PropertiesIndex=2,PersistentIndex=1,Extendables=new[]{new{__type="Producer:#",Recipes=new[]{order},QueuedRecipes=Array.Empty<int>()}}}
 }}},PersistentProperties=new{_persistentPropertiesGuids=new[]{"5824855ef3ac0f940b54683897eb6348","0717bdb24d6d3d44d8c7745628f54057","6c5fd029b3ea78e4dae1dd1838c59cc7","f9def8435bb758e4fa8b7fcfea248905","37c8e8c1c0054d847b45725763967c12"}}};
 using var ms=new MemoryStream();using(var zip=new GZipStream(ms,CompressionMode.Compress,true))zip.Write(Encoding.UTF8.GetBytes(Wire.Json(factory)));
 var work=new Request{Op="save",Save=ms.ToArray(),State=new(){Population=3,Stock=new(){{"WetWood",2}}}};
 Check(world.Handle(a,work).Error==null,"workshop sync");
 world.Manage(new(){Action="rules",Rules=new(){SaveSeconds=10,AutoSave=true}});world.Tick(10);
 Reply alarm=null;Check(SpinWait.SpinUntil(()=>{alarm=world.Handle(a,new(){Op="poll"});return alarm.WorldAuto==1&&alarm.SyncId!=null;},2000),"world auto indicator only on scheduled save");
 work.SyncId=alarm.SyncId;world.Handle(a,work);
 Check(SpinWait.SpinUntil(()=>world.Handle(a,new(){Op="poll"}).WorldAuto==2,3000)&&world.Archives().Single().kind=="auto","world auto completion only after atomic publication");
 world.Manage(new(){Action="rules",Rules=new(){AutoSave=false}});
 world.Handle(a,new(){Op="poll",State=Ship(24,99),Marks=[new(){X=3,Z=5}]});world.Leave(a);
 world.Login(b,Hello("乙",bk),true);var moored=world.Handle(b,new(){Op="poll",State=Ship(25,0)}).Members.Single();
 Check(!moored.Online&&moored.State.X==24&&moored.Marks.Single().Z==5&&moored.State.Stock["WetWood"]==2,"disconnect retains position and marker but not speculative stock");world.Leave(b);
 Dictionary<string,int> Inventory()=>world.Manage(new(){Action="view"}).Admin.Players.Single().Stock;
 world.Manage(new(){Action="freeze"});world.Tick(900);Check(Inventory()["WetWood"]==2&&world.WorldDay==1,"freeze holds production and calendar");
 world.Manage(new(){Action="thaw"});world.Tick(31);Check(SpinWait.SpinUntil(()=>Inventory().GetValueOrDefault("DriedWood")==1,3000)&&Inventory()["WetWood"]==1,"offline ship converts one input to one output");
 world.Tick(901);Check(SpinWait.SpinUntil(()=>Inventory().GetValueOrDefault("DriedWood")==2,3000)&&!Inventory().ContainsKey("WetWood")&&world.WorldDay==2,"empty sea completes queue and advances a day");
 var rejoin=world.Login(new Ocean.Seat(),hello,true);Check(rejoin.Anchor.X==24&&rejoin.Marks.Length==1&&Snapshots.Check(rejoin.Save,null)==2,"ship rejoins at its last position with the updated inventory");
}

// End-to-end test: a new client gets notifications while an old client still uses ordered polling.
{
 var d=Path.Combine(dir,"delivery");using var world=new Ocean(d,pass,3);using var host=new PortServer(world,d,"127.0.0.1",0,true);host.Start();
 using var push=Connect(host);var intro=Hello("新船",ak);intro.Live=true;intro.CanSync=true;
 var welcome=push.Ask(intro);Check(welcome.Live,"TCP subscription negotiated");push.StartStream();
 var events=new List<Reply>();
 Reply Ask(Request req){var ack=push.Ask(req);while(push.PeekFrame() is {} frame){push.DropFrame();if(frame.Pushed)events.Add(frame);else if(frame==ack)return ack;else throw new Exception("incorrect receipt");}throw new Exception("missing receipt");}
 Reply Wait(Func<Reply,bool> eligible){
  Reply result=null;
  SpinWait.SpinUntil(()=>{while(push.PeekFrame() is {} frame){push.DropFrame();if(!frame.Pushed)throw new Exception("unexpected ack");events.Add(frame);}return (result=events.FirstOrDefault(eligible))!=null;},3500);
  if(result!=null)events.Remove(result);return result;
 }
 Check(Ask(new(){Op="seed",Save=Save("a")}).Error==null&&Ask(Snap("new",3)).Error==null&&Ask(new(){Op="state",State=Ship(0,3)}).Error==null&&Wait(r=>r.Members!=null)!=null,"initial pushed roster and ordered save receipts");
 using var oldClient=Connect(host);Check(!oldClient.Ask(Hello("老船",bk)).Live&&oldClient.Ask(Snap("old",1)).Error==null,"oldClient client on same port");
 Check(oldClient.Ask(new(){Op="chat",Message="hello"}).Error==null&&Wait(r=>r.Messages?.Any(m=>m.Text=="hello")==true)!=null,"idle TCP client receives chat without poll");
 Check(world.Manage(new(){Action="stock",Ids=[welcome.Player],Item="plastic",Quantity=2}).Error==null,"queue live adjustment");
 var grant=Wait(r=>r.Adjustment!=null)?.Adjustment;Check(grant?.Quantity==2,"unsolicited inventory adjustment");
 var applied=Snap("adjusted",5);applied.Adjustment=grant.Id;
 Check(Ask(applied).Error==null&&Ask(applied).Error!=null,"single receipt, repeated inventory mutation rejected");
 Check(Ask(new(){Op="chat",Message="ok"}).Error==null&&oldClient.Ask(new(){Op="poll"}).Messages.Any(m=>m.Text=="ok"),"new to oldClient chat recipient");
 var address=new Uri($"https://127.0.0.1:{host.Port}");var cookies=new CookieContainer();
 using var handler=new HttpClientHandler{CookieContainer=cookies,ServerCertificateCustomValidationCallback=(_,cert,_,_)=>Wire.Hash(cert.RawData)==host.Pin};
 using var http=new HttpClient(handler){BaseAddress=address,Timeout=TimeSpan.FromSeconds(5)};http.DefaultRequestHeaders.Add("X-Sea","1");
 string Post(string path,object value){using var resp=http.PostAsync("/api/"+path,new StringContent(Wire.Json(value),Encoding.UTF8,"application/json")).GetAwaiter().GetResult();resp.EnsureSuccessStatusCode();return resp.Content.ReadAsStringAsync().GetAwaiter().GetResult();}
 var secret=Wire.RandomKey();Post("setup",new{Value=secret});Post("login",new{Value=secret});
 using var limit=new CancellationTokenSource(30000);
 ClientWebSocket OpenConsole(){
  var socket=new ClientWebSocket();socket.Options.Cookies=cookies;socket.Options.RemoteCertificateValidationCallback=(_,cert,_,_)=>Wire.Hash(cert.GetRawCertData())==host.Pin;
  socket.Options.SetRequestHeader("Origin",address.GetLeftPart(UriPartial.Authority));
  socket.ConnectAsync(new Uri($"wss://127.0.0.1:{host.Port}/api/live"),limit.Token).GetAwaiter().GetResult();return socket;
 }
 using var initial=OpenConsole();var ws=initial;
 void SendLive(object data)=>ws.SendAsync(new ArraySegment<byte>(Encoding.UTF8.GetBytes(Wire.Json(data))),WebSocketMessageType.Text,true,limit.Token).GetAwaiter().GetResult();
 void Subscribe(string page)=>SendLive(new{Page=page,Generation=1});
 string Issue(ManageCommand command,string id=null){id??=Guid.NewGuid().ToString("N");SendLive(new{RequestId=id,Command=command});return id;}
 string ReadFrame(){
  var buffer=new byte[16384];using var bytes=new MemoryStream();WebSocketReceiveResult msg;
  do{msg=ws.ReceiveAsync(new ArraySegment<byte>(buffer),limit.Token).GetAwaiter().GetResult();bytes.Write(buffer,0,msg.Count);}while(!msg.EndOfMessage);
  return Encoding.UTF8.GetString(bytes.ToArray());
 }
 JObject Ack(string id){while(true){var msg=JObject.Parse(ReadFrame());if(msg["ack"]==null)continue;if((string)msg["ack"]!=id)throw new Exception("uncorrelated WSS command");return msg;}}
 Subscribe("overview");Check(ReadFrame().Contains("\"page\":\"overview\""),"first authenticated WSS frame");
 lock(world){var timer=Stopwatch.StartNew();Check(ReadFrame().Contains("\"online\":2")&&ReadFrame().Contains("\"online\":2")&&timer.Elapsed.TotalSeconds is >1.5 and <3.5,"one-second WSS snapshots during game lock contention");
  world.Runtime("INFO","independent-test");Subscribe("runtime");Check(ReadFrame().Contains("independent-test"),"runtime push independent of game lock");
  Check(Post("logs",new{}).Contains("join"),"read-only audit connection while game locked");}
 Check(Ack(Issue(new(){Action="view"}))["error"]!=null&&Ack(Issue(new(){Action="unknown"}))["error"]!=null,"WSS allowlist excludes room access and unknown commands");
 Check(Ack(Issue(new(){Action="stock",Quantity=0}))["error"]!=null,"correlated WSS validation failure");
 Check(Ack(Issue(new(){Action="note",Value="from socket"}))["result"]?["Notice"]!=null,"WSS command receipt by request id");
 Check(Post("manage",new{Action="note",Value="from HTTPS"}).Contains("Notice"),"HTTPS compatibility route");
 var saveRequest=Issue(new(){Action="worldSave"});var syncRequest=Wait(r=>r.SyncId!=null);
 Check(syncRequest!=null,"WSS manual archive requests a fresh client save");
 Subscribe("history");Check(ReadFrame().Contains("\"page\":\"history\""),"change subscriptions while a command is running");
 var cadence=Stopwatch.StartNew();
 Check(Ack(Issue(new(){Action="note",Value="during archive"}))["error"]==null,"second WSS command can finish before the archive");
 Check(ReadFrame().Contains("\"page\":\"history\"")&&ReadFrame().Contains("\"page\":\"history\"")&&cadence.Elapsed.TotalSeconds is >1.5 and <3.5&&world.Archives().Length==0,"one-second WSS delivery during pending manual archive");
 var savedState=Snap("wss",5);savedState.SyncId=syncRequest.SyncId;
 Check(Ask(savedState).Error==null&&(string)Ack(saveRequest)["result"]?["Id"]==world.Archives().Single().id,"delayed archive receipt reaches the original request");
 var addOne=new ManageCommand{Action="stock",Ids=[welcome.Player],Item="plastic",Quantity=1};
 string adjustmentId;
 lock(world){
  adjustmentId=Issue(addOne);Subscribe("stock");
  Check(ReadFrame().Contains("\"page\":\"stock\""),"UI remains responsive while stock waits for game lock");
  ws.Abort(); // The write has been accepted, but its receipt cannot reach the browser.
 }
 using var reconnected=OpenConsole();ws=reconnected;Subscribe("stock");ReadFrame();
 Check((string)Ack(Issue(addOne,adjustmentId))["error"]=="请求已受理，请核对操作记录","same login rejects duplicate WSS command across reconnect");
 var afterDrop=Wait(r=>r.Adjustment?.Quantity==1)?.Adjustment;
 var deposit=Snap("once",6);deposit.Adjustment=afterDrop?.Id;
 Check(afterDrop!=null&&Ask(deposit).Error==null,"stock mutation acknowledged after lost management receipt");
 var changes=JObject.Parse(Post("dashboard",new{Category="stock"}))["fleet"]["Changes"].ToObject<StockChange[]>();
 Check(changes.Count(c=>c.Quantity==1&&c.Id==afterDrop.Id&&c.Status=="done")==1&&changes.Length==2,"one stock adjustment after lost WSS receipt and reconnect");
 Check(Ack(Issue(new(){Action="uninvite",Ids=Enumerable.Range(1,400).Select(i=>Guid.NewGuid().ToString("N")).ToArray()}))["error"]==null,"valid batch command above 8 KiB");
 Post("logout",new{});while(ReadFrame().Length>0){}Check(ws.CloseStatus==WebSocketCloseStatus.PolicyViolation,"logout revokes active WSS subscription");
}
{
 var path=Path.Combine(dir,"salvage");using var world=new Ocean(path,pass,3);var a=new Ocean.Seat();var b=new Ocean.Seat();
 string pickupId="p/0/100/200/WetWood/0";
 var pile=new{_items=new[]{new{PersistentIndex=47,IsReserved=false,IsSalvageAble=true,pi=1}}};
 var point=new{_worldPosition=new{x=1,z=2},_flotsamSpawners=new[]{pile}};
 var bin=new{SubInventoryType=0,Items=Array.Empty<int>()};
 var building=new{BuildPhase=1,IsActive=true,PropertiesIndex=0,PersistentIndex=0,Inventory=new{_subInventories=new[]{bin}},Extendables=new[]{new{__type="Storage:#",i_acceptedTags=1064703}}};
 var town=new{Type=1,Agents=new[]{1},Buildables=new[]{building},Markers=new[]{new{PersistentIndex=7,ProjectPersistentIndex=5,_allowedItemPropertyIndices=new[]{new{Key=1,Value=true}}}},Projects=new[]{new{PersistentIndex=5,AgentLimit=1}}};
 var data=new{GameWorld=new{_tiles=new[]{new{_index=0,_pointOfInterestSpawners=new[]{point}}}},GameTime=new{Days=new[]{1}},Communities=new[]{town},PersistentProperties=new{_persistentPropertiesGuids=new[]{"5824855ef3ac0f940b54683897eb6348","0717bdb24d6d3d44d8c7745628f54057"}}};
 using var encoded=new MemoryStream();using(var zip=new GZipStream(encoded,CompressionMode.Compress,true))zip.Write(Encoding.UTF8.GetBytes(Wire.Json(data)));
 var job=new Request{Op="save",Save=encoded.ToArray(),State=new(){Population=1,Stock=new()},Extra=Wire.Json(new{Gather=new Dictionary<string,int[]>{{pickupId,[7,47]}},Applied=Array.Empty<string>()})};
 string first=world.Login(a,Hello("木",ak),true).Player;world.Handle(a,new(){Op="seed",Save=Save("Z")});string second=world.Login(b,Hello("海",bk),true).Player;
 Check(world.Handle(a,job).Error==null&&world.Handle(b,job).Error==null,"two saved orders for the same pickup");
 world.Manage(new(){Action="rules",Rules=new(){Harvest=3,AutoSave=false}});world.Leave(a);world.Leave(b);
 using var db=new Store(path);long Count(string sql)=>Convert.ToInt64(db.One(sql));
 world.Manage(new(){Action="freeze"});world.Tick(120);Check(Count("SELECT count(*) FROM claimed")==0,"freeze blocks salvage");world.Manage(new(){Action="thaw"});
 world.Tick(12);Check(SpinWait.SpinUntil(()=>Count("SELECT COUNT(*) FROM claimed")==1,3500),"offline gather without a producer building");
 world.Tick(12);var archive=world.Archive(new(){Action="worldSave"}).GetAwaiter().GetResult();
 Check(Count("SELECT SUM(qty) FROM earnings WHERE kind='gather'")==1&&Count("SELECT SUM(amount) FROM bonus")==2&&Count("SELECT COUNT(*) FROM claimed")==1,"exclusive claim, one receipt and pending bonus excluded from reports");
 string winner=(string)db.One("SELECT owner FROM claimed");var joined=world.Login(new Ocean.Seat(),winner==first?Hello("木",ak):Hello("海",bk),true);
 Check(joined.Extra.Contains(pickupId)&&Snapshots.Check(joined.Save,joined.Extra)==1&&Count("SELECT COUNT(*) FROM away WHERE end IS NOT NULL")==1,"rejoin restores actual cargo and closes the report");
 Check(archive.Id!=null&&world.Archive(new(){Action="worldLoad",Ids=[archive.Id],Confirm="RESTORE"}).GetAwaiter().GetResult().Error==null&&Count("SELECT COUNT(*) FROM away WHERE end IS NULL")==2&&Count("SELECT SUM(qty) FROM earnings")==1,"report restored with world timeline");
}

if(Environment.GetEnvironmentVariable("SEA_TEST_STALL")=="1"){
 var stallDir=Path.Combine(dir,"lag");using var world=new Ocean(stallDir,pass,2);using var port=new PortServer(world,stallDir,"127.0.0.1",0);
 port.Start();using var link=Connect(port);link.Ask(Hello("等待",ak));link.Ask(new(){Op="seed",Save=Save("init")});link.Ask(Snap("a",1));
 Task<Reply> slow;
 lock(world){slow=Task.Run(()=>link.Ask(new(){Op="poll"}));Thread.Sleep(37000);}
 var poll=slow.GetAwaiter().GetResult();Check(poll.Error==null&&poll.ServerMs>35000&&link.Ask(new(){Op="poll"}).Error==null,"37s server stall survives with no replay or disconnect");
}

Console.WriteLine($"{passed} checks passed. Test data: {dir}");

