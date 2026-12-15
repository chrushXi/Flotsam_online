#if SEA_TEST
using System;
using BepInEx;
using UnityEngine;
using System.IO;
namespace FlotsamCoop {
    public sealed partial class Coop {
        bool frameRequested;int joinStep;float stepAt;
        bool ClickControl(string title){
            foreach(var text in ui.Root.GetComponentsInChildren<UnityEngine.UI.Text>())if(text.text==title){
                var hits=new System.Collections.Generic.List<UnityEngine.EventSystems.RaycastResult>();
                var e=new UnityEngine.EventSystems.PointerEventData(UnityEngine.EventSystems.EventSystem.current){position=text.rectTransform.TransformPoint(text.rectTransform.rect.center)};
                UnityEngine.EventSystems.EventSystem.current.RaycastAll(e,hits);
                if(hits.Count>0){var target=hits[0].gameObject.GetComponentInParent<UnityEngine.UI.Button>();if(target&&target.transform.IsChildOf(ui.Root.transform)){
                    target.onClick.Invoke();Logger.LogInfo("PROBE activated "+title);return true;}}
            }
            return false;
        }
        void JoinViaUi(float now){
            if(now<stepAt||ui==null)return;stepAt=now+.4f;
            if(joinStep==0){if(ClickControl("多人游戏    /    F8"))joinStep++;return;}
            if(joinStep==1){
                var edits=ui.Root.GetComponentsInChildren<UnityEngine.UI.InputField>();
                if(edits.Length!=3)return;
                foreach(var field in edits)if(field.name=="Address"&&field.text!="")throw new InvalidDataException("Unexpected address on startup");
                Logger.LogInfo("PROBE join form: blank IP, no port or pin field");
                frameRequested=true;stepAt=now+1.3f;
                joinStep++;return;
            }
            if(joinStep==2){
                var edits=ui.Root.GetComponentsInChildren<UnityEngine.UI.InputField>();
                foreach(var box in edits)switch(box.name){
                    case "Nick":box.text=EnvVar("TEST_NAME");break;
                    case "Room":box.text=EnvVar("TEST_PASS");break;
                    case "Address":box.text=EnvVar("TEST_ADDRESS")+(string.IsNullOrEmpty(EnvVar("PORT"))?"":":"+EnvVar("PORT"));break;
                    default:throw new InvalidDataException("Unexpected input "+box.name);
                }
                joinStep++;return;
            }
            if(joinStep==3){
                var folder=Paths.GameRootPath;File.Copy(Path.Combine(folder,"frame.png"),Path.Combine(folder,"join-blank.png"),true);
                frameRequested=true;joinStep++;stepAt=now+1.3f;return;
            }
            if(ClickControl("连接并加入"))testConnected=true;
        }
        void SaveTexture(RenderTexture rt,string file){
            var active=RenderTexture.active;var pixels=new Texture2D(rt.width,rt.height,TextureFormat.RGB24,false);
            try{RenderTexture.active=rt;pixels.ReadPixels(new Rect(0,0,rt.width,rt.height),0,0);pixels.Apply();File.WriteAllBytes(Path.Combine(Paths.GameRootPath,file+".png"),pixels.EncodeToPNG());}
            finally{Destroy(pixels);RenderTexture.active=active;}
        }
        void CaptureHud(){
            frameRequested=false;var map=GameManager.WorldMapManager?.WorldMap;
            var cam=!ready?Camera.main:map&&map.isActiveAndEnabled?map.WorldCameraController.Camera:CameraController.Instance?.Camera;
            var rt=RenderTexture.GetTemporary(Screen.width,Screen.height,24);var prev=RenderTexture.active;var target=cam?cam.targetTexture:null;
            var scene=RenderTexture.GetTemporary(Screen.width,Screen.height,24);
            var backdrop=new GameObject("Game camera pixels",typeof(RectTransform),typeof(UnityEngine.UI.RawImage));
            var layer=(RectTransform)backdrop.transform;layer.SetParent(ui.Root.transform,false);layer.SetAsFirstSibling();layer.anchorMin=Vector2.zero;layer.anchorMax=Vector2.one;layer.offsetMin=layer.offsetMax=Vector2.zero;
            backdrop.GetComponent<UnityEngine.UI.RawImage>().texture=scene;backdrop.GetComponent<UnityEngine.UI.RawImage>().raycastTarget=false;
            var go=new GameObject("Canvas verification");var overlay=go.AddComponent<Camera>();overlay.enabled=false;
            try{
                
                if(cam){cam.targetTexture=scene;cam.Render();cam.targetTexture=target;SaveTexture(scene,"scene");}else backdrop.SetActive(false);
                overlay.orthographic=true;overlay.cullingMask=1<<30;overlay.clearFlags=cam?CameraClearFlags.Depth:CameraClearFlags.SolidColor;overlay.targetTexture=rt;overlay.orthographicSize=Screen.height/2f;
                foreach(var t in ui.Root.GetComponentsInChildren<Transform>(true))t.gameObject.layer=30;
                ui.Root.renderMode=RenderMode.ScreenSpaceCamera;ui.Root.worldCamera=overlay;ui.Root.planeDistance=10;Canvas.ForceUpdateCanvases();overlay.Render();SaveTexture(rt,"frame");
                Logger.LogInfo($"PROBE drew chart={chart?.Drawn} tags={labels.Count} rtt={ping:F0} big={map&&map.isActiveAndEnabled} elements={ui.Root.transform.childCount} events={UnityEngine.EventSystems.EventSystem.current}");
            }finally{
                backdrop.SetActive(false);Destroy(backdrop);RenderTexture.ReleaseTemporary(scene);
                ui.Root.renderMode=RenderMode.ScreenSpaceOverlay;ui.Root.worldCamera=null;foreach(var t in ui.Root.GetComponentsInChildren<Transform>(true))t.gameObject.layer=5;
                if(cam)cam.targetTexture=target;overlay.targetTexture=null;Destroy(go);RenderTexture.active=prev;RenderTexture.ReleaseTemporary(rt);
            }
        }
    }
}
#endif
