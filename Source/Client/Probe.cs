using System;
using System.IO;
using System.Linq;
using HarmonyLib;
using BepInEx;
using M4.Session;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace FlotsamCoop
{
    public sealed partial class Coop
    {
#if SEA_TEST
        bool probe,autoStarted,testConnected;
        float nextReport;
#else
        static bool probe=>false;
#endif
        void Isolate(Harmony h){
#if SEA_TEST
            probe=EnvVar("TEST")=="loopback"&&Application.isBatchMode;
            probe|=EnvVar("TEST")=="verify"&&File.Exists(Path.Combine(Paths.GameRootPath,"verify.sandbox"));
#endif
            if(!probe&&!Worker)return;
            var pre=new HarmonyMethod(AccessTools.Method(typeof(Coop),nameof(SkipLocalFiles)));
            h.Patch(AccessTools.Method(typeof(SaveFileMigration),"PopulateSavesToMigrate"),prefix:pre);
            h.Patch(AccessTools.Method(typeof(DefaultUser),"LoadPlayerRunsInDirectory"),prefix:pre);
            h.Patch(AccessTools.Method(typeof(PlayerProfile),"Save"),prefix:pre);
        }
        static bool SkipLocalFiles()=>false;
#if SEA_TEST
        string confirmed;
        void ProbeAction(){
            var file=Path.Combine(Paths.GameRootPath,"action.test");
            if(File.Exists(file)){
                string command=File.ReadAllText(file).Trim();File.Delete(file);
                if(command=="frame")frameRequested=true;
                else if(command=="social"){shown=true;page=1;target=null;dealOpen=false;frameRequested=true;}
                else if(command=="chat"){shown=true;page=2;frameRequested=true;}
                else if(command=="items"){shown=true;page=1;target=status.Members.First(m=>m.Online).Id;gifting=true;frameRequested=true;}
                else if(command=="claim"){var d=status.Deal;if(d!=null&&CanConfirm(d))Send(new Request{Op="confirm",Id=d.Id,Revision=d.Revision});}
                else if(command=="unwrap"){dealOpen=true;frameRequested=true;}
                else if(command=="present"||command=="propose"){var peer=status.Members.First(m=>m.Online);var item=Stock().First(i=>i.Value>1).Key;Send(new Request{Op=command=="present"?"gift":"propose",Item=item,Quantity=1,Target=peer.Id});}
                else if(command=="reply"){var d=status.Deal;var item=Stock().First(i=>i.Value>1&&i.Key!=d.Item).Key;Send(new Request{Op="counter",Id=d.Id,Revision=d.Revision,Item=item,Quantity=1});}
                else if(command=="talk"){Send(new Request{Op="chat",Message="我在灯塔附近，一起出航吗？"});}
                else if(command=="whisper"){Send(new Request{Op="chat",Target=status.Members.First(m=>m.Online).Id,Message="收到了，谢谢！"});}
                else if(command=="hide"){shown=false;}
                else if(command=="locale"){Logger.LogInfo("PROBE language "+I2.Loc.LocalizationManager.CurrentLanguage);}

                else if(command=="view"){var cam=CameraController.Instance.Camera.transform;cam.position=new Vector3(0,60,-45);cam.LookAt(Vector3.zero);frameRequested=true;}
                else if(command=="plus")ClickControl("+");
                else if(command=="minus")ClickControl("−");
                else if(command=="chart")ClickControl("航图  /  "+Meters(hud.Span));
                else if(command=="display")ClickControl(hud.Chart?"小地图   ·   开":"小地图   ·   关");
                else if(command=="switch")ClickControl(hud.Tags?"名牌   ·   开":"名牌   ·   关");
                else if(command=="toggle"){hud.Enabled=!hud.Enabled;StoreDisplay();}
                else if(command=="near")Zoom(1);else if(command=="far")Zoom(-1);else if(command=="open")GameManager.WorldMapManager.WorldMap.Open();
                else if(command=="close")GameManager.WorldMapManager.WorldMap.Close();
                else if(command=="zoom")GameManager.WorldMapManager.WorldMap.WorldCameraController.ZoomController.SetDesiredZoom(.58f,.1f);
                else if(command=="panel")shown=!shown;
                else if(command=="shot"){ScreenCapture.CaptureScreenshot(Path.Combine(Paths.GameRootPath,"actual.png"));Logger.LogInfo("PROBE capture "+Screen.width+"x"+Screen.height);}
                else if(command=="inspect"){
                    var m=GameManager.WorldMapManager.WorldMap;var w=GameManager.WorldManager.World;
                    Logger.LogInfo($"MAP {m.gameObject.activeInHierarchy} {m.transform.position} {m.Townheart.Position} origin {w.FirstTileOffsetX} Cam={m.WorldCameraController.Camera.transform.position} rotation={m.WorldCameraController.Camera.transform.eulerAngles} SRP={UnityEngine.Rendering.GraphicsSettings.currentRenderPipeline}");
                    var rows=m.GetComponentsInChildren<MeshRenderer>(true).Where(r=>r.sharedMaterial).Select(r=>$"{r.name} layer={r.gameObject.layer} enabled={r.enabled}/{r.gameObject.activeSelf} {r.sharedMaterial.name} {r.sharedMaterial.shader.name} pos={r.transform.position} scale={r.transform.lossyScale}");File.WriteAllLines(Path.Combine(Paths.GameRootPath,"map-info.txt"),rows);
                }
                else if(command=="gift"){
                    var peer=status.Members.First(m=>m.Online&&m.State?.Parts!=null);
                    Post(new Request{Op="offer",Target=peer.Id,Item="CannedFood",Quantity=1},r=>Logger.LogInfo("PROBE gift "+r.Id));
                }else if(command=="move"){
                    var world=GameManager.WorldManager.World;var pos=world.TownheartWorldPosition+Vector3.forward*6;
                    if(world.RepositionTownheart(pos,world.TownheartRotation)){var map=GameManager.WorldMapManager?.WorldMap;if(map&&map.Townheart&&map.Townheart.Initialized)map.Townheart.Teleport(pos,world.TownheartRotation);}
                    SaveShip();Logger.LogInfo("PROBE moved "+world.TownheartWorldPosition);
                }else if(command=="gather"){Logger.LogInfo("PROBE "+harvest.TestGather());SaveShip();}
                else if(command=="pause"||command=="play")Post(new Request{Op="speed",Speed=command=="play"?1:0});
                else if(command=="screen"){
                    foreach(var cam in Camera.allCameras)Logger.LogInfo($"PROBE camera={cam.name} mask={cam.cullingMask} pos={cam.transform.position}");
                    var camera=CameraController.Instance.Camera;
                    var tr=camera.transform;var oldPosition=tr.position;var oldRotation=tr.rotation;var center=new Vector3(9,0,0);tr.position=center+new Vector3(0,34,-29);tr.LookAt(center);
                    var rt=RenderTexture.GetTemporary(1280,720,24);var previous=camera.targetTexture;var active=RenderTexture.active;
                    var pixels=new Texture2D(1280,720,TextureFormat.RGB24,false);
                    try{camera.targetTexture=rt;camera.Render();RenderTexture.active=rt;pixels.ReadPixels(new Rect(0,0,1280,720),0,0);pixels.Apply();File.WriteAllBytes(Path.Combine(Paths.GameRootPath,"preview.png"),pixels.EncodeToPNG());}
                    finally{tr.SetPositionAndRotation(oldPosition,oldRotation);camera.targetTexture=previous;RenderTexture.active=active;RenderTexture.ReleaseTemporary(rt);Destroy(pixels);}
                }else if(command=="eat"){var meal=Available().First();if(meal.TakeFromInventory()){Logger.LogInfo("PROBE removed food");SaveShip();}}
            }
            if(status.Deal?.Phase=="offer"&&!status.Deal.Negotiated&&status.Deal.Id!=confirmed){confirmed=status.Deal.Id;if(!CanConfirm(status.Deal)){Logger.LogError(toast);return;}Post(new Request{Op="confirm",Id=confirmed});}
        }
        void TestTick(float now){
            if(!probe)return;
            if(ready&&WorldReady)ProbeAction();
            if(now>=nextReport){nextReport=now+5;if(ready&&WorldReady&&Available().Any()){
                var item=Available().First();var c=Community.PlayerCommunity;Logger.LogInfo($"PROBE prop={Prop(item.Properties.name)} capacity={c.Inventory.GetCapacity(item.Properties)} fits={c.Inventory.FitsItem(item.Properties)} destinations={c.ReturnAvailableStorages(new Item(item.Properties)).Count}");}
                if(ready&&WorldReady)Logger.LogInfo($"PROBE {views.DebugSummary()} indexed={harvest.IndexedCount} clock={GameManager.TimeManager.CurrentDay.CurrentTime:F2} position={GameManager.WorldManager.World.TownheartWorldPosition} stock={Wire.Json(Stock())}");Logger.LogInfo($"PROBE scene={SceneManager.GetActiveScene().name} menu={AtMenu} loading={LoadingScreen.IsLoading} world={WorldReady} entered={entered} ready={ready} players={status?.Count} inhabitants={Community.PlayerCommunity?.Agents?.Count} simulated={simTime:F2} peers={status?.Members?.Length} msg={toast}");}
            if(!testConnected&&AtMenu&&Session.Profile!=null&&!LoadingScreen.IsLoading&&now-started>4){
                if(EnvVar("JOIN_UI")=="1"){JoinViaUi(now);return;}
                testConnected=true;portText=EnvVar("PORT");address=(EnvVar("TEST_ADDRESS")??System.Net.IPAddress.Loopback.ToString())+":"+portText;
                password=EnvVar("TEST_PASS");nick=EnvVar("TEST_NAME")??"test";Connect(EnvVar("TEST_HOST")=="yes");}
            if(entered&&!ready&&!autoStarted&&WorldReady&&hello.Save==null){
                var panel=UnityEngine.Object.FindFirstObjectByType<NewGamePanel>();
                if(panel){var selector=panel.GetComponentInChildren<TownheartSelector>();if(selector){selector.Confirm();return;}
                    autoStarted=true;panel.StartGame();Logger.LogInfo("PROBE started with default crew");}}
            if(File.Exists(Path.Combine(Paths.GameRootPath,"finish.test"))||now-started>900){Logger.LogInfo("PROBE finishing");Exit(true,"test complete");Application.Quit();}
        }
#endif
    }
}


