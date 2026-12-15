using System;
using UnityEngine;
using UnityEngine.EventSystems;

namespace FlotsamCoop {
    // Fractions of the remaining screen space keep a window docked to the same edge
    // across resolutions. An unset position preserves the original HUD anchors.
    internal sealed class HudPlacement {
        public float X=-1,Y=-1,Scale=1;
    }

    // A single raycast surface behind the child buttons captures the entire gesture,
    // even when the pointer leaves the original bounds or passes over another panel.
    internal sealed class HudWindow : MonoBehaviour, IPointerDownHandler, IDragHandler, IPointerUpHandler, IScrollHandler {
        const float Margin=5,MinScale=.6f,MaxScale=2;
        public Rect Bounds {get;private set;}
        public Vector2 Design {get;private set;}
        public float Scale {get;private set;}
        public bool Pressed {get;private set;}
        public Rect MapArea;
        public Action Focus,Save,Open;
        public Action<Vector2> Pan,Mark;
        public Action<float,Vector2> Zoom;
        public bool Resizing=>Pressed&&edge!=Vector2.zero;
        HudPlacement placement;
        float factor;
        Vector2 viewport,down,previous,edge;
        Rect initial;
        bool moved,panning,header;
        Vector2 Room=>Vector2.Max(Vector2.zero,viewport-Vector2.one*(2*Margin)-Bounds.size);
        float Fit(float zoom){
            float maximum=Mathf.Min(MaxScale,Mathf.Min((viewport.x-2*Margin)/Design.x,(viewport.y-2*Margin)/Design.y));
            maximum=Mathf.Max(.01f,maximum);
            return Mathf.Clamp(zoom,Mathf.Min(MinScale,maximum),maximum);
        }
        void Place(Vector2 point,float zoom){
            Scale=Fit(zoom);var size=Design*Scale;
            var min=Vector2.one*Margin;var max=Vector2.Max(min,viewport-size-min);
            Bounds=new Rect(Vector2.Max(min,Vector2.Min(max,point)),size);
        }
        public void Layout(SeaCanvas ui,Vector2 design,HudPlacement saved,bool right){
            var screen=new Vector2(ui.Width,ui.Height);
            if(Pressed&&(viewport!=screen||factor!=ui.Scale||Design!=design||placement!=saved))Finish();
            if(Pressed)return;
            factor=ui.Scale;viewport=screen;Design=design;placement=saved;
            if(saved.X>=0&&saved.X<=1&&saved.Y>=0&&saved.Y<=1&&saved.Scale>0){
                float zoom=Fit(saved.Scale);
                var free=Vector2.Max(Vector2.zero,viewport-design*zoom-Vector2.one*(2*Margin));
                Place(Vector2.one*Margin+Vector2.Scale(free,new Vector2(saved.X,saved.Y)),zoom);
            }else Place(new Vector2(right?viewport.x-design.x-18:18,86),1);
        }
        Vector2 Position(PointerEventData e)=>new Vector2(e.position.x,Screen.height-e.position.y)/factor;
        Vector2 Local(Vector2 p)=>(p-Bounds.position)/Scale;
        Vector2 Edge(Vector2 point){
            float grip=Mathf.Clamp(7/Scale,4,7);
            return new Vector2(point.x<=grip?-1:point.x>=Design.x-grip?1:0,
                               point.y<=grip?-1:point.y>=Design.y-grip?1:0);
        }
        public Vector2 Highlight(Vector2 mouse)=>Pressed?edge:Bounds.Contains(mouse)?Edge(Local(mouse)):Vector2.zero;
        public void OnPointerDown(PointerEventData e){
            if(Pressed)return;
            var p=Position(e);var local=Local(p);
            if(e.button==PointerEventData.InputButton.Right){if(MapArea.Contains(local))Mark?.Invoke(local);return;}
            if(e.button!=PointerEventData.InputButton.Left)return;
            Focus?.Invoke();Pressed=true;down=previous=p;initial=Bounds;edge=Edge(local);moved=false;
            panning=MapArea.Contains(local);header=Open!=null&&edge==Vector2.zero&&local.y<57;
        }
        public void OnDrag(PointerEventData e){
            if(!Pressed||e.button!=PointerEventData.InputButton.Left)return;
            var p=Position(e);var delta=p-down;
            if(!moved&&delta.sqrMagnitude<9)return;
            moved=true;e.eligibleForClick=false;
            if(panning)Pan?.Invoke((p-previous)/Scale);
            else if(edge==Vector2.zero)Place(initial.position+delta,Scale);
            else{
                // Project corner motion onto the diagonal. Side drags use just their
                // perpendicular component and keep the opposite edge centred.
                var axis=Vector2.Scale(edge,Design);
                float zoom=Fit(initial.width/Design.x+Vector2.Dot(axis,delta)/axis.sqrMagnitude);
                var anchor=(Vector2.one-edge)*.5f;
                Place(initial.position+Vector2.Scale(initial.size-Design*zoom,anchor),zoom);
            }
            previous=p;
        }
        public void OnPointerUp(PointerEventData e){
            if(!Pressed||e.button!=PointerEventData.InputButton.Left)return;
            OnDrag(e);
            var p=Position(e);bool click=header&&!moved&&Bounds.Contains(p)&&Local(p).y<57;
            Finish();if(click)Open();
        }
        public void OnScroll(PointerEventData e){
            var local=Local(Position(e));
            if(!Pressed&&MapArea.Contains(local)&&e.scrollDelta.y!=0)Zoom?.Invoke(Mathf.Clamp(e.scrollDelta.y,-6,6),local);
        }
        void Finish(){
            if(!Pressed)return;
            Pressed=false;
            if(!moved||panning)return;
            var room=Room;
            placement.X=Mathf.Clamp01((Bounds.x-Margin)/Mathf.Max(.001f,room.x));
            placement.Y=Mathf.Clamp01((Bounds.y-Margin)/Mathf.Max(.001f,room.y));
            placement.Scale=Scale;Save?.Invoke();
        }
        void OnDisable()=>Finish();
        void OnApplicationFocus(bool focused){if(!focused)Finish();}
    }
}
