using System;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Collections.Generic;
using BepInEx;
using HarmonyLib;
using M4.Session;
using PajamaLlama.Fltsm;
using UnityEngine;
using UnityEngine.SceneManagement;
using Env=System.Environment;
using Object=UnityEngine.Object;

namespace FlotsamCoop
{
    [BepInPlugin("local.flotsam.sharedsea","Shared Sea / 浮游世界联机","0.4.4")]
    public sealed partial class Coop:BaseUnityPlugin
    {
        internal static Coop Instance;
        internal static bool InWorld=>Instance!=null&&Instance.entered;
        internal static bool Playing=>InWorld&&Instance.ready;
        internal static string EnvVar(string name)=>Env.GetEnvironmentVariable("FLOTSAM_"+name);
        string root,dataPath;
        Link link;
        MotionChannel motion;
        double sampleAt;
        bool chatTip;
        Task<(Link,Reply)> connecting;
        Process host;
        string worker,problem,fatal,tip="",tipItem;
        float tipUntil;
        string toast{get=>tip;set{chatTip=false;tip=value??"";tipItem=null;tipUntil=Time.realtimeSinceStartup+4;}}
        Reply hello,status;
        bool entered,ready,leaving,hasEnded,quitting,workerStarted,savedBackground;
        float nextPoll,nextScan,nextSave,started,worldSince,simTime,ping;
        int cursor;
        readonly HashSet<int> checkedTiles=new HashSet<int>();
        readonly HashSet<string> pending=new HashSet<string>();
        readonly HashSet<string> taken=new HashSet<string>();
        readonly FleetView views=new FleetView();
        readonly Harvest harvest=new Harvest();
        internal bool Worker=>!string.IsNullOrEmpty(worker);
        bool AtMenu=>SceneManager.GetActiveScene().name=="_01_MainMenu";
        bool WorldReady=>GameManager.Initialized&&!LoadingScreen.IsLoading&&GameManager.WorldManager!=null&&GameManager.WorldManager.World!=null&&GameManager.PersistenceManager!=null&&!GameManager.PersistenceManager.IsLoadingSave&&GameManager.TimeManager!=null&&GameManager.TimeManager.Initialized&&Community.PlayerCommunity!=null;
        void Awake()
        {
            Instance=this;Application.wantsToQuit+=WantsQuit;worker=EnvVar("WORKER");root=Path.Combine(Paths.GameRootPath,"FlotsamMultiplayer");
            dataPath=Path.Combine(Paths.GameRootPath,"BepInEx","config","SharedSea");Directory.CreateDirectory(dataPath);
            var patcher=new Harmony("local.flotsam.sharedsea");
            try{Isolate(patcher);Hooks(patcher);EnableChinese(patcher);Logger.LogInfo("SHARED_SEA_READY protocol="+Wire.Version+" patches="+patcher.GetPatchedMethods().Count());}
            catch(Exception ex){patcher.UnpatchSelf();problem="无法接入此版本，请检查日志";Logger.LogError(ex);return;}
            if(Worker||probe){Application.runInBackground=true;Application.targetFrameRate=30;}
            SeaLanguage.Load(dataPath);started=Time.realtimeSinceStartup;LoadPrefs();LoadDisplay();
        }
        void Connect(bool local)
        {
            if(connecting!=null||link!=null||problem!=null)return;
            IPEndPoint server;
            if(local||Worker){
                if(!ServerAddress.TryPort(portText,out var portNumber)){toast="端口应在 1 至 65535 之间";return;}
                server=new IPEndPoint(IPAddress.Loopback,portNumber);
            }else if(!ServerAddress.TryParse(address,out server,out var invalid)){toast=invalid;return;}
            int port=server.Port;
            if(!Worker&&string.IsNullOrWhiteSpace(nick)){toast="请先输入船长昵称";return;}
            if(local&&string.IsNullOrWhiteSpace(password)){password=Wire.RoomCode();reveal=true;}
            if(!Worker&&(password.Length<8||password.Length>80||password.Trim()!=password)){toast="口令需为 8 到 80 个字符，首尾不能有空格";return;}
            if(local&&!File.Exists(Path.Combine(root,"Server-Windows","FlotsamServer.exe"))){toast="缺少开服组件，请用安装器修复";return;}
            toast="正在连接…";var name=nick.Trim();var pass=password;string fp=null;
            connectedServer=server.ToString();
            var pid=Process.GetCurrentProcess().Id;var code=Worker?EnvVar("TOKEN"):null;
            connecting=Task.Run(()=>{
                if(local){
                    var folder=Path.Combine(root,"Server-Windows");var exe=Path.Combine(folder,"FlotsamServer.exe");
                    var home=Path.Combine(folder,"world");Directory.CreateDirectory(home);
                    var psi=new ProcessStartInfo(exe,"--lan --port "+port+" --parent "+pid+(probe?" --listen "+IPAddress.Loopback:"")){WorkingDirectory=folder,UseShellExecute=false,CreateNoWindow=true,WindowStyle=ProcessWindowStyle.Hidden};
                    psi.EnvironmentVariables["FLOTSAM_ROOM_PASSWORD"]=pass;
                    host=Process.Start(psi);var report=Path.Combine(home,"status.json");bool startedHost=false;
                    for(int attempt=0;attempt<150;attempt++){
                        if(host.HasExited)throw new IOException("开服失败，检查端口或服务端配置");
                        if(File.Exists(report)){try{var r=Wire.Parse<ServerStatus>(File.ReadAllText(report));if(r.pid==host.Id){startedHost=true;break;}}catch(IOException){}}
                        Thread.Sleep(100);
                    }
                    if(!startedHost)throw new TimeoutException("启动服务器超时");
                }
                if(Worker&&string.IsNullOrWhiteSpace(code))throw new InvalidDataException("缺少模拟凭据");
                if(Worker)fp=EnvVar("PIN");else if(!local)fp=rooms.KnownPin(server);
                for(int n=0;n<24;n++){
                    var c=new Link();try{
                        c.Open(server,fp);fp=c.PeerPin;
                        if(code==null)code=rooms.Identity(fp);
                        var r=c.Ask(new Request{Op="hello",Protocol=Wire.Version,CanSync=true,Live=!Worker,Key=code,Name=name,Password=pass,Worker=worker});
                        if(r.Error==null){
                            if(!Worker&&!local)rooms.Remember(server,fp);
                            return(c,r);
                        }
                        if(r.Error!="交接中"&&r.Error!="首艘船正在生成海域，请稍后再试")throw new IOException(r.Error);
                    }catch{c.Dispose();throw;}
                    c.Dispose();Thread.Sleep(1000);
                }throw new TimeoutException("后台船只交接未完成");
            });
        }
        sealed class ServerStatus { public int pid=0; }
        void Enter(Reply result)
        {
            hello=result;status=result;waypoints.Clear();if(result.Marks!=null)waypoints.AddRange(result.Marks);nextScan=0;hasEnded=result.Dead;
            if(hasEnded){toast="本船已全员遇难，可以重新开船";return;}
            if(Session.Profile==null||!AtMenu)throw new InvalidOperationException("请在 Epic 登录完成后从主菜单加入");
            // This build's experimental Classic asset contains no start generators.
            // Retain the menu terrain asset's persistence ID, change only the online mode getter.
            var menu=Resources.FindObjectsOfTypeAll<MainMenu>().First(m=>m&&m.gameObject.scene.isLoaded);
            var setup=(GameSetup)AccessTools.Field(typeof(MainMenu),"_gameSetup").GetValue(menu);
            setup.IsTutorial=false;var tile=setup.TileProperties;
            var starts=AccessTools.Field(typeof(TileProperties),"_startSubTileGenerators");
            if(!tile||!tile.TileGenerator||!(starts.GetValue(tile) is Array generators)||generators.Length==0)throw new InvalidOperationException("未找到可用起始海域");
            entered=true;ready=false;leaving=false;worldSince=Time.realtimeSinceStartup;nextPoll=0;simTime=0;clockAligned=false;
            savedBackground=Application.runInBackground;Application.runInBackground=true;
            var info=string.IsNullOrEmpty(result.Extra)?new ExtraData():Wire.Parse<ExtraData>(result.Extra);priorPlayTime=info.PlayTime;ResetExpansion(info);applied.Clear();applied.UnionWith(info.Applied??Array.Empty<string>());views.Reset(info.Ids);harvest.Reset(this);checkedTiles.Clear();taken.Clear();pending.Clear();cursor=0;
            PersistenceManager.ClearSnapShot();
            if(result.Save!=null){
                if(result.Save.Length<10||result.Save.Length>Wire.MaxSave||result.Save[0]!=31||result.Save[1]!=139)throw new InvalidDataException("存档格式与当前版本不同");
                AccessTools.Field(typeof(PersistenceManager),"_snapShot").SetValue(null,result.Save);
                if(!PersistenceManager.SetRestoreSnapShot())throw new InvalidDataException("快照加载失败");
            }
            WorldManager.SetTileProperties(tile);
            var sessionRun=new PlayerRun(Session.Profile,setup);
            // The multiplayer run never enters the local list of saved single-player games.
            Session.Profile.LoadRun(sessionRun);shown=false;toast="正在载入联机海域";Logger.LogInfo("Shared Sea: loading classic "+tile.name+" slot="+hello.Slot+" restored="+(result.Save!=null));
        }
        bool calibration;int production;float nextTrip;Vector3 startPoint;
        void Produced(GameEvent e){production++;}
        // Only isolated load tests move the original world. Live offline towns stay under their owner's orders.
        void CalibrationTrip(){
            if(simTime<nextTrip)return;
            nextTrip=simTime+50;
            var w=GameManager.WorldManager.World;var pos=(w.TownheartWorldPosition-startPoint).sqrMagnitude>1?startPoint:startPoint+Vector3.forward*6;
            var tile=w.Tiles.FirstOrDefault(t=>t.WorldBounds.Contains(new Vector2(pos.x,pos.z)));
            if(tile==null||!(bool)AccessTools.Method(typeof(WorldTile),"IsPossibleTownPosition").Invoke(tile,new object[]{new Rect(pos.x-5,pos.z-5,10,10)}))return;
            if(w.RepositionTownheart(pos,w.TownheartRotation)){var map=GameManager.WorldMapManager?.WorldMap;if(map&&map.Townheart&&map.Townheart.Initialized)map.Townheart.Teleport(pos,w.TownheartRotation);}
        }
        void FirstFrame()
        {
            var town=Community.PlayerCommunity;var w=GameManager.WorldManager.World;
            if(town.Agents.Count==0||town.Buildables.Count==0||w.Tiles.Count==0)return;
            if(WorldManager.GameMode!=GameMode.Classic)throw new InvalidOperationException("当前场景不是经典模式");
            if(hello.Save==null){var seed=Snapshot("seed");Post(seed);hello.Seconds=0;}
            if(!hello.Fresh&&hello.Anchor is {} anchor){
                var pos=new Vector3(anchor.X-w.FirstTileOffsetX,w.TownheartWorldPosition.y,anchor.Z);
                var rot=Quaternion.Euler(0,anchor.Yaw,0);
                if(((w.TownheartWorldPosition-pos).sqrMagnitude>.0001f||Quaternion.Angle(w.TownheartRotation,rot)>.05f)&&
                   w.Tiles.Any(t=>t.WorldBounds.Contains(new Vector2(pos.x,pos.z)))&&w.RepositionTownheart(pos,rot)){
                    var map=GameManager.WorldMapManager?.WorldMap;
                    if(map&&map.Townheart&&map.Townheart.Initialized)map.Townheart.Teleport(pos,rot);
                }
            }
            if(hello.Fresh&&hello.Slot>1){
                bool placed=false;
                var origin=w.TownheartWorldPosition;var t=w.Tiles[0];var test=AccessTools.Method(typeof(WorldTile),"IsPossibleTownPosition");
                for(int i=0;i<128;i++){
                    int spot=hello.Slot-2+i;int ring=1;while(spot>=6*ring){spot-=6*ring;ring++;}
                    var pos=origin+Quaternion.Euler(0,360f*spot/(6*ring)+ring*17f,0)*Vector3.right*(20*ring);
                    var bounds=new Rect(pos.x-5,pos.z-5,10,10);
                    if(!t.WorldBounds.Contains(bounds.center)||!(bool)test.Invoke(t,new object[]{bounds}))continue;
                    if(w.RepositionTownheart(pos,w.TownheartRotation)){placed=true;var map=GameManager.WorldMapManager?.WorldMap;if(map&&map.Townheart&&map.Townheart.Initialized)map.Townheart.Teleport(pos,w.TownheartRotation);break;}
                }
                if(!placed)throw new InvalidOperationException("没有找到安全的独立起始船位");
            }
            calibration=Worker&&EnvVar("CALIBRATION")=="1";production=0;
            if(calibration){startPoint=w.TownheartWorldPosition;nextTrip=30;GameEventDispatcher.AddListener(GameEventType.ProducerItemProduced,Produced);GameEventDispatcher.AddListener(GameEventType.ItemsProduced,Produced);}
            town.Name=hello.Notice;VerifyMap();ready=true;sampleAt=0;nextPoll=0;
            if(!Worker&&!hello.Fresh&&hello.Report?.Items!=null){
                shown=false;returnReport=new ReturnView(hello.Report);hello.Report=null;
            }
            // Start the high-frequency channel only when another human joins.
            harvest.Scan();SaveShip();ApplySpeed(hello.Speed);toast="已连接 · "+town.Name;Logger.LogInfo($"SHARED_SEA_WORLD buildings={town.Buildables.Count} agents={town.Agents.Count} tiles={w.Tiles.Count} stock={Stock().Count}");
        }
        void VerifyMap()
        {
            foreach(var t in GameManager.WorldManager.World.Tiles){if(checkedTiles.Contains(t.Index))continue;
                string hash=Wire.Hash(string.Join("|",t.Landmarks.Take(BaseCount(t)).Select(l=>Mathf.RoundToInt(l.TilePosition.x*10)+","+Mathf.RoundToInt(l.TilePosition.y*10)).OrderBy(x=>x,StringComparer.Ordinal)));
                Post(new Request{Op="layout",Tile=t.Index,Layout=hash},r=>{if(r.Error!=null)throw new IOException(r.Error);if(r.Density!=null)status.Density=r.Density;});checkedTiles.Add(t.Index);}
        }
        void Update()
        {
            if(problem!=null||quitting)return;
            try{Run();}catch(Exception e){
                Logger.LogError(e);
                var reason=e is System.Security.Authentication.AuthenticationException?e.Message:e.GetBaseException().Message;
                if(e.GetBaseException() is System.Net.Sockets.SocketException||reason.IndexOf("transport",StringComparison.OrdinalIgnoreCase)>=0||e.GetBaseException() is EndOfStreamException)reason="网络连接中断，请重新加入海域";
                Exit(false,link==null?reason:"联机中断 · "+reason);
            }
        }
        void Run()
        {
            float now=Time.realtimeSinceStartup;
            if(requestQuit&&link==null){
                bool unloaded=AtMenu&&!LoadingScreen.IsLoading;
                if(!quitAllowed&&(unloaded||now>=quitDeadline)){
                    if(unloaded)Logger.LogInfo("SHARED_SEA world unloaded before quit");
                    else Logger.LogWarning("SHARED_SEA world unload timed out after handoff");
                    quitAllowed=true;Application.Quit();
                }
                return;
            }
            channel?.Pump();
            if(exitMessage!=null){DrainExit(now);return;}
            if(!Worker){UpdateDirectory(now);}
#if SEA_TEST
            TestTick(now);
#endif
            if(fatal!=null){string f=fatal;fatal=null;throw new IOException(f);}
            if(Worker&&workerStarted&&link==null&&connecting==null){Application.Quit(2);return;}
            if(Worker&&!workerStarted){if(now-started>120){Logger.LogError("Worker: timeout waiting for Epic profile and main menu");Application.Quit(2);return;}
                if(AtMenu&&Session.Profile!=null&&!LoadingScreen.IsLoading){workerStarted=true;portText=EnvVar("PORT");Connect(false);}}
            if(connecting!=null&&connecting.IsCompleted){var c=connecting;connecting=null;var result=c.GetAwaiter().GetResult();link=result.Item1;channel=new SeaConnection(link,result.Item2.Live?ReceivePoll:null);Logger.LogInfo("SHARED_SEA transport TLS · "+(link.Streaming?"push":"compatibility"));nick=result.Item2.Notice;ping=0;reveal=false;SavePrefs();Enter(result.Item2);}
            if(link==null)return;
            if(entered&&!ready){if(now-worldSince>140&&!WorldReady)throw new TimeoutException("载入海域超时");if(WorldReady&&SceneManager.GetActiveScene().name=="_02_GameWorld")FirstFrame();}
            if(ready&&AtMenu){Exit(true,"已离开海域");return;}
            if(ready&&WorldReady&&Community.PlayerCommunity.Agents.Count==0&&!hasEnded){GameEnding();if(hasEnded){Exit(true,"本船居民全部遇难，重连后可以重新开船");return;}}
            if(ready&&WorldReady){
                if(UIManager.State!=UIState.GameTimePaused)simTime+=Time.deltaTime;
                if(calibration)CalibrationTrip();
                if(motion!=null){
                    double frame=Stopwatch.GetTimestamp()*(double)MotionFrame.Hz/Stopwatch.Frequency;
                    if(frame>=sampleAt){sampleAt=Math.Floor(frame)+1;motion.Publish(views.Sample());}
                    views.Accept(motion.Take(),status.Members,now);
                }
                views.Move();ExpandOne();
                if(now>=nextScan){VerifyMap();harvest.Scan();nextScan=now+.65f;}
                if(channel.Count<5)FlushResources();
                CheckSave(now);
            }
            if(!polling&&now>=nextPoll&&channel.Count<4){
                nextPoll=now+(link.Streaming?1f:ready?(Worker?.25f:.105f):1f);
                var req=new Request{Op=link.Streaming?"state":"poll",Cursor=cursor,Marks=Worker?null:waypoints.ToArray(),State=ready&&WorldReady?views.Capture(simTime,true):null};
                if(req.State!=null){req.State.PingMs=ping;req.State.Production=production;}
                polling=true;Post(req,ReceiveState);
            }
        }
        void ReceiveState(Reply r){
            polling=false;if(exitMessage!=null)return;
            var now=Time.realtimeSinceStartup;var ms=channel.LastPing;ping=ping<=0?ms:Mathf.Lerp(ping,ms,.32f);
            if(r.ServerMs>=500||ms>=500)Logger.LogWarning($"SHARED_SEA poll network={ms:0} ms server={r.ServerMs} ms");
            if(!link.Streaming)ReceivePoll(r);
        }
        void ReceivePoll(Reply r){
            if(exitMessage!=null)return;
            float now=Time.realtimeSinceStartup;
            var previousOffer=status?.Deal;status=r;cursor=r.Cursor;
            if(r.WorldAuto==1){autoPhase=1;autoUntil=now+Wire.WaitLimitSeconds;}
            if(r.WorldAuto==2){autoPhase=2;autoUntil=now+2;}
            if(r.WorldAuto==3){autoPhase=0;toast="大世界自动存档失败";}
            if(r.SyncId!=null&&syncRequest!=r.SyncId){syncRequest=r.SyncId;nextSave=0;}
            if(r.Notice!=null){if(previousOffer!=null&&r.Notice=="交易成功 "+previousOffer.Id)DeliveryNotice(previousOffer);else toast=r.Notice;}
            foreach(var k in r.Taken??Array.Empty<Loot>())taken.Add(k.Id);
            if((r.Yield||r.Stopping)&&staged==null){Exit(true,"浮城已交接");return;}
            if(!ready||!WorldReady||hasEnded)return;
            if(!Worker){
                bool needMotion=hello.MotionKey!=null&&r.Members!=null&&r.Members.Any(m=>m.Online&&!m.Dead);
                if(needMotion&&motion==null){sampleAt=0;motion=new MotionChannel(link,hello);}
                if(!needMotion&&motion!=null){motion.Dispose();motion=null;}
                views.Receive(r.Members);Social(r);ApplyAdjustment(r.Adjustment);
            }
            HandleTrade(r);ApplySpeed(staged==null? r.Speed:0);
            if(staged==null){AlignClock(r);GrantBonus(r,now);}
        }
        internal void GameEnding(){
            if(!ready||leaving||hasEnded||exitMessage!=null)return;
            try{
                if(Community.PlayerCommunity.Agents.Count==0){Post(new Request{Op="death",State=new Fleet()});hasEnded=true;}
                else if(staged==null&&WorldReady){FlushResources();Post(Snapshot("save"));}
                Exit(true,hasEnded?"本船居民全部遇难，重连后可以重新开船":"已离开海域",false);
            }catch(Exception ex){Logger.LogError(ex);fatal=ex.Message;}
        }
        void Exit(bool handoff,string message,bool capture=true)
        {
            if(leaving)return;
            if(handoff&&link!=null&&ready&&!quitting){
                if(exitMessage!=null)return;
                exitMessage=message;exitStarted=Time.realtimeSinceStartup;finalSave=capture;
                if(WorldReady&&!hasEnded)ApplySpeed(0);FlushResources();toast="正在交接船只，等待服务器确认…";return;
            }
            leaving=true;bool back=entered;bool retry=link==null&&form;var priorEdit=editing;
            returnReport=null;if(ui!=null)ui.ReleaseTyping();
            if(ready&&GameManager.WorldMapManager?.WorldMap)GameManager.WorldMapManager.WorldMap.RemoveMovementBlocker(this);
            bool releaseMarkers=ready&&back&&!quitting&&!AtMenu&&WorldReady;
            ready=false;entered=false;hasEnded=false;staged=null;toast=message;shown=true;page=0;target=null;
            // Release only our disposable scene after the final snapshot. The server keeps its
            // saved orders. Disable the multiplayer reservation hooks before stopping projects.
            if(releaseMarkers){
                foreach(var marker in Community.PlayerCommunity.Markers.ToArray()){
                    if(!marker||marker.ManuallyRemoved||marker.Project==null)continue;
                    try{marker.Remove();}catch(Exception e){Logger.LogWarning("SHARED_SEA marker unload: "+e.Message);}
                }
            }
            if(back){PersistenceManager.ClearSnapShot();Application.runInBackground=savedBackground;}
            ClearRoomUi();if(retry){form=true;editing=priorEdit;}if(link!=null&&!hosting){address="";password="";reveal=false;}
            autoPhase=0;autoUntil=0;ClearNetwork();link=null;views.Clear();ClearDisplay();status=null;hello=null;
            if(host!=null){try{if(!host.HasExited)File.WriteAllText(Path.Combine(root,"Server-Windows","world","stop.request"),"stop");}catch(Exception e){Logger.LogWarning(e.Message);}host.Dispose();host=null;}
            if(requestQuit&&!quitting)QuitAfterUnload();else if(!quitting){if(Worker){Logger.LogInfo(message);Application.Quit();}else if(back&&!AtMenu&&!LoadingScreen.IsLoading&&Session.Profile?.ActiveRun!=null)Session.Profile.EndRun();}
            leaving=false;
        }
        void OnApplicationQuit(){quitting=true;Exit(true,"已关闭");}
        void OnDestroy(){Application.wantsToQuit-=WantsQuit;ui?.Dispose();if(Instance==this){quitting=true;Exit(true,"已关闭");Instance=null;}}
        bool changing;
        float priorPlayTime;
        static void BeforeRestore(){if(InWorld&&GameManager.TimeManager)GameManager.TimeManager.LastSavedPlayTime=Instance.priorPlayTime;}
        bool clockAligned;
        TMPro.TMP_Text dayLabel;int displayedDay;string dayCaption;
        void AlignClock(Reply r){
            var day=GameManager.TimeManager.CurrentDay;if(day==null||day.DayLength<=0)return;
            // Keep local day reports intact. Display the shared calendar even on a newly joined ship.
            int worldDay=(int)(r.Seconds/day.DayLength)+1;
            if(!dayLabel||displayedDay!=worldDay||dayLabel.text!=dayCaption){
                if(!dayLabel){var clock=UnityEngine.Object.FindFirstObjectByType<DayClock>();
                    if(clock)dayLabel=AccessTools.Field(typeof(DayClock),"_dayText")?.GetValue(clock) as TMPro.TMP_Text;}
                if(dayLabel){displayedDay=worldDay;dayCaption=SeaLanguage.English?"Day "+worldDay:"第 "+worldDay+" 天";dayLabel.text=dayCaption;}
            }
            float phase=(float)(r.Seconds%day.DayLength);
            float drift=Mathf.Abs(phase-day.CurrentTime);
            if(!clockAligned||Mathf.Min(drift,day.DayLength-drift)>2){day.SetPercentualTime(phase/day.DayLength);clockAligned=true;}
        }
        void ApplySpeed(int speed)
        {
            changing=true;try{var mode=GameSpeedManager.GameSpeed;
                if(mode==GameSpeed.Paused){GameSpeedManager.Unpause();mode=GameSpeedManager.GameSpeed;}
                if(speed==0){if(mode!=GameSpeed.Zero)GameSpeedManager.ToggleGameSpeedZero();}
                else{var wanted=speed==1?GameSpeed.One:speed==2?GameSpeed.Two:GameSpeed.Three;if(mode!=wanted)GameSpeedManager.SetGameSpeed(wanted);}
            }finally{changing=false;}
        }
        
        static bool OnlineClassic(ref GameMode __result){if(!InWorld)return true;__result=GameMode.Classic;return false;}
        static bool LocalSave()=>!InWorld;
        static bool AutoSave()=>!InWorld;
        static void EndRun(){if(Playing)Instance.GameEnding();}
        static void EndGame(){if(Playing)Instance.GameEnding();}
        static bool AllowSpeed()=>!Playing||Instance.changing;
        static bool Sleep()=>!Playing;
        
        static bool TileSeed(ref int __result){if(!InWorld)return true;__result=Instance.TileSeedValue();return false;}
        int TileSeedValue(){var tiles=GameManager.WorldManager?.World?.Tiles;int i=tiles==null||tiles.Count==0?0:tiles[tiles.Count-1].Index+1;return unchecked(hello.Seed+104729*i);}
        static void BeforeTile(out UnityEngine.Random.State __state){__state=default;if(InWorld){__state=UnityEngine.Random.state;UnityEngine.Random.InitState(Instance.TileSeedValue());}}
        static void AfterTile(UnityEngine.Random.State __state){if(InWorld)UnityEngine.Random.state=__state;}
    }
}


