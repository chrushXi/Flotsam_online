using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.EventSystems;
using UITxt=UnityEngine.UI.Text;
using UIImage=UnityEngine.UI.Image;
using UIBtn=UnityEngine.UI.Button;
using UITextBox=UnityEngine.UI.InputField;
using Object=UnityEngine.Object;

namespace FlotsamCoop {
    // Retained Unity UI with pooled controls. The world map and the city use different cameras,
    // so the overlay remains in screen space and only the ship anchors are projected.
    internal sealed class SeaCanvas : IDisposable {
        // Changing the number of map icons must not reassign a pressed button to another window.
        sealed class Pool {
            public readonly Transform Parent;
            public readonly List<Node> Nodes=new List<Node>();
            public int Used;
            public Pool(Transform parent){Parent=parent;}
            public void Finish(){
                for(int i=Used;i<Nodes.Count;i++){var go=Nodes[i].Rect.gameObject;if(go.activeSelf)go.SetActive(false);}
            }
        }
        readonly Pool main;
        readonly Dictionary<HudWindow,Pool> windows=new Dictionary<HudWindow,Pool>();
        Pool pool;
        int windowCount;
        readonly Dictionary<string,UITextBox> edits=new Dictionary<string,UITextBox>();
        readonly Dictionary<string,Action<string>> onEdit=new Dictionary<string,Action<string>>();
        readonly HashSet<string> usedFields=new HashSet<string>();
        readonly CanvasScaler scaler;
        public readonly Canvas Root;
        public readonly Font Font;
        readonly Sprite round;
        internal float Width,Height,Scale;
        sealed class Node {
            public RectTransform Rect;
            public Graphic Graphic;
            public UIBtn Btn;
            public Action Action;
            public void Fire(){var handler=Action;if(handler!=null)handler();}
        }
        static GameObject Obj(string label,Transform parent){
            var go=new GameObject(label,typeof(RectTransform)){layer=5};
            if(parent)go.transform.SetParent(parent,false);return go;
        }
        public SeaCanvas(){
            var go=Obj("Shared Sea • Fleet HUD",null);Object.DontDestroyOnLoad(go);
            Root=go.AddComponent<Canvas>();Root.renderMode=RenderMode.ScreenSpaceOverlay;Root.sortingOrder=32104;
            main=new Pool(Root.transform);
            scaler=go.AddComponent<CanvasScaler>();scaler.uiScaleMode=CanvasScaler.ScaleMode.ConstantPixelSize;
            go.AddComponent<GraphicRaycaster>();
            Font=Font.CreateDynamicFontFromOSFont(new[]{"Microsoft YaHei UI","Microsoft YaHei","SimHei","Arial"},18);
            var texture=new Texture2D(32,32,TextureFormat.RGBA32,false){wrapMode=TextureWrapMode.Clamp,filterMode=FilterMode.Bilinear};
            for(int x=0;x<32;x++)for(int y=0;y<32;y++)texture.SetPixel(x,y,new Color(1,1,1,Mathf.Clamp01(16f-Vector2.Distance(new Vector2(x,y),new Vector2(15.5f,15.5f)))));
            texture.Apply(false,true);round=Sprite.Create(texture,new Rect(0,0,32,32),new Vector2(.5f,.5f),100,0,SpriteMeshType.FullRect,new Vector4(15,15,15,15));
        }
        public HudWindow CreateWindow(string name){
            var go=Obj(name,Root.transform);go.SetActive(false);
            var hit=go.AddComponent<UIImage>();hit.color=Color.clear;hit.raycastTarget=true;
            var window=go.AddComponent<HudWindow>();windows.Add(window,new Pool(go.transform));return window;
        }
        public void BeginWindow(HudWindow window){
            pool=windows[window];var t=(RectTransform)pool.Parent;
            Place(t,new Rect(window.Bounds.position,window.Design));t.localScale=new Vector3(window.Scale,window.Scale,1);
            int index=main.Used+windowCount++;if(t.GetSiblingIndex()!=index)t.SetSiblingIndex(index);
            if(!t.gameObject.activeSelf)t.gameObject.SetActive(true);
        }
        public void EndWindow(){pool=main;}
        public void Begin(){
            pool=main;main.Used=windowCount=0;foreach(var group in windows.Values)group.Used=0;
            usedFields.Clear();Scale=Mathf.Clamp(Mathf.Min(Screen.height/850f,Screen.width/1200f),.35f,3.2f);
            Width=Screen.width/Scale;Height=Screen.height/Scale;scaler.scaleFactor=Scale;Root.scaleFactor=Scale;
        }
        public void End(bool modal=false){
            main.Finish();
            foreach(var group in windows.Values){
                if(group.Used==0){if(group.Parent.gameObject.activeSelf)group.Parent.gameObject.SetActive(false);}
                else group.Finish();
            }
            bool focused=false;
            foreach(var pair in edits){var field=pair.Value;
                if(!usedFields.Contains(pair.Key)){if(field.gameObject.activeSelf)field.gameObject.SetActive(false);continue;}
                if(field.isFocused)focused=true;
            }
            if((focused||modal)&&Coop.Playing&&GameManager.UIManager){
                if(!IsTyping){priorState=UIManager.State;IsTyping=true;UIManager.SetState(UIState.Typing);}
            }else ReleaseTyping();
        }
        static void Place(RectTransform t,Rect r,float angle=0){
            t.anchorMin=t.anchorMax=t.pivot=new Vector2(0,1);t.anchoredPosition=new Vector2(r.x,-r.y);t.sizeDelta=r.size;t.localEulerAngles=new Vector3(0,0,angle);
        }
        Node Get<T>(Rect r,Color color,float angle=0) where T:Graphic {
            var nodes=pool.Nodes;int used=pool.Used++;
            Node n=null;
            if(used<nodes.Count){n=nodes[used];if(!(n.Graphic is T)){
                // Find a compatible inactive slot before allocating a new one.
                int j=used+1;while(j<nodes.Count&&!(nodes[j].Graphic is T))j++;
                if(j<nodes.Count){nodes[used]=nodes[j];nodes[j]=n;n=nodes[used];}else n=null;
            }}
            if(n==null){var go=Obj(typeof(T).Name,pool.Parent);n=new Node{Rect=(RectTransform)go.transform,Graphic=go.AddComponent<T>()};nodes.Insert(used,n);}
            if(!n.Rect.gameObject.activeSelf)n.Rect.gameObject.SetActive(true);
            int index=pool==main?used+windowCount:used;
            if(n.Rect.GetSiblingIndex()!=index)n.Rect.SetSiblingIndex(index);
            Place(n.Rect,r,angle);n.Graphic.color=color;n.Graphic.raycastTarget=false;n.Action=null;return n;
        }
        public void Block(Rect r,Color color,float radius=0,Action click=null,float angle=0){
            var n=Get<UIImage>(r,color,angle);var graphic=(UIImage)n.Graphic;
            graphic.preserveAspect=false;graphic.sprite=radius<=0?null:round;graphic.type=radius<=0?UIImage.Type.Simple:UIImage.Type.Sliced;
            graphic.pixelsPerUnitMultiplier=radius<=0?1:15f/radius;
            if(click!=null){if(!n.Btn){n.Btn=n.Rect.gameObject.AddComponent<UIBtn>();n.Btn.targetGraphic=graphic;n.Btn.transition=Selectable.Transition.None;n.Btn.navigation=new Navigation{mode=Navigation.Mode.None};n.Btn.onClick.AddListener(n.Fire);}
                n.Action=click;graphic.raycastTarget=true;}
        }
        public void Icon(Rect r,Sprite sprite){if(!sprite)return;var n=Get<UIImage>(r,Color.white);var icon=(UIImage)n.Graphic;icon.sprite=sprite;icon.type=UIImage.Type.Simple;icon.preserveAspect=true;}
        public void Picture(Rect r,Texture texture){var n=Get<RawImage>(r,Color.white);((RawImage)n.Graphic).texture=texture;}
        public void Symbol(Vector2 center,float size,Texture texture,Color tint,float bearing=0){
            var n=Get<RawImage>(new Rect(center.x,center.y,size,size),tint,-bearing);
            n.Rect.pivot=new Vector2(.5f,.5f);n.Rect.anchoredPosition=new Vector2(center.x,-center.y);
            ((RawImage)n.Graphic).texture=texture;
        }
        public float TextWidth(string value,int size){
            var settings=new TextGenerationSettings{font=Font,fontSize=size,fontStyle=FontStyle.Bold,scaleFactor=1,richText=false,lineSpacing=1,alignByGeometry=true,horizontalOverflow=HorizontalWrapMode.Overflow,verticalOverflow=VerticalWrapMode.Overflow};
            return generator.GetPreferredWidth(value,settings);
        }
        readonly TextGenerator generator=new TextGenerator();
        public void Label(Rect r,string text,int size,Color color,TextAnchor anchor,bool bold){
            var n=Get<UITxt>(r,color);var label=(UITxt)n.Graphic;
            label.alignByGeometry=true;label.font=Font;label.fontSize=size;label.alignment=anchor;label.fontStyle=bold?FontStyle.Bold:FontStyle.Normal;label.supportRichText=false;
            label.horizontalOverflow=HorizontalWrapMode.Wrap;label.verticalOverflow=VerticalWrapMode.Truncate;label.resizeTextForBestFit=true;label.resizeTextMinSize=Math.Max(10,size-3);label.resizeTextMaxSize=size;
            if(label.text!=text)label.text=text??"";
        }
        public void Input(string key,Rect bounds,string value,int length,bool password,Action<string> changed){
            usedFields.Add(key);onEdit[key]=changed;
            if(!edits.TryGetValue(key,out var control)){
                var go=Obj(key,Root.transform);var image=go.AddComponent<UIImage>();image.sprite=round;image.type=UIImage.Type.Sliced;image.pixelsPerUnitMultiplier=2.6f;image.color=new Color32(248,242,219,255);
                var child=Obj("Value",go.transform);var rect=(RectTransform)child.transform;rect.anchorMin=Vector2.zero;rect.anchorMax=Vector2.one;rect.offsetMin=new Vector2(10,1);rect.offsetMax=new Vector2(-10,-1);
                var label=child.AddComponent<UITxt>();label.alignByGeometry=true;label.font=Font;label.fontSize=16;label.color=new Color32(19,51,61,255);label.alignment=key=="Chat"?TextAnchor.MiddleLeft:TextAnchor.MiddleCenter;label.supportRichText=false;label.raycastTarget=false;
                control=go.AddComponent<UITextBox>();control.textComponent=label;control.targetGraphic=image;control.navigation=new Navigation{mode=Navigation.Mode.None};
                control.lineType=key=="Chat"?UITextBox.LineType.MultiLineSubmit:UITextBox.LineType.SingleLine;
                if(key=="Chat"){control.customCaretColor=true;control.caretColor=new Color32(15,67,71,255);control.selectionColor=new Color32(58,155,161,100);}control.onValueChanged.AddListener(v=>onEdit[key](v));
                control.asteriskChar='*';edits[key]=control;
            }
            if(!control.gameObject.activeSelf)control.gameObject.SetActive(true);
            Place((RectTransform)control.transform,bounds);
            if(control.characterLimit!=length)control.characterLimit=length;
            var type=password?UITextBox.InputType.Password:UITextBox.InputType.Standard;
            if(control.inputType!=type){control.inputType=type;control.ForceLabelUpdate();}
            if(control.text!=value&&!control.isFocused)control.SetTextWithoutNotify(value??"");
        }
        public bool IsTyping{get;private set;}
        UIState priorState;
        public void ReleaseTyping(){
            if(IsTyping&&GameManager.UIManager&&UIManager.State==UIState.Typing)UIManager.SetState(priorState);
            IsTyping=false;
        }
        public void ClearChat(){if(edits.TryGetValue("Chat",out var field)&&field)field.SetTextWithoutNotify("");}
        public void Dispose(){((IDisposable)generator).Dispose();ReleaseTyping();if(Root)Object.Destroy(Root.gameObject);if(round){Object.Destroy(round.texture);Object.Destroy(round);}if(Font)Object.Destroy(Font);}
    }
}
