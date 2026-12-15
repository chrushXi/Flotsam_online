using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace FlotsamCoop {
    public sealed partial class Coop {
        // Coordinates below are local to the chart window, before its UI scale.
        static readonly Rect inset=new Rect(12,24,204,204);
        readonly List<Waypoint> waypoints=new List<Waypoint>(Wire.MaxMarks);
        readonly HashSet<int> chartCells=new HashSet<int>();
        Vector2 pan,center;
        string tracked;
        float storeZoomAt;
        static Vector2 XZ(Vector3 v)=>new Vector2(v.x,v.z);
        static Vector2 Flip(Vector2 p)=>new Vector2(p.x,-p.y);
        Vector2 Plot(Vector2 world)=>inset.center+Flip(world-center)*(inset.width/hud.Span);
        Vector2 Unplot(Vector2 pixel)=>center+Flip(pixel-inset.center)*(hud.Span/inset.width);
        static Vector2 Pointer(float scale)=>new Vector2(Input.mousePosition.x,Screen.height-Input.mousePosition.y)/scale;
        static bool ChartWheel(ref float __result){
            var c=Instance;
            if(Playing&&c.returnReport!=null){__result=0;return false;}
            if(!Playing||c.Worker||c.ui==null||c.shown||!c.hud.Enabled||!c.WorldReady||c.ui.Scale<=0)return true;
            var mouse=Pointer(c.ui.Scale);
            bool Over(HudWindow window)=>window&&window.isActiveAndEnabled&&(window.Pressed||window.Bounds.Contains(mouse));
            if(!Over(c.mapWindow)&&!Over(c.teamWindow))return true;
            __result=0;return false;
        }
        void ClearNavigation(){
            if(storeZoomAt>0)StoreDisplay();storeZoomAt=0;waypoints.Clear();pan=Vector2.zero;tracked=null;
        }
        void TrackShip(string id){tracked=tracked==id?null:id;}
        void ZoomAt(float steps,Vector2 mouse){
            float before=hud.Span;hud.Span=Mathf.Clamp(before*Mathf.Pow(1.24f,-steps),50,50000);
            var delta=Flip(mouse-inset.center)*((before-hud.Span)/inset.width);pan+=delta;center+=delta;
            storeZoomAt=Time.realtimeSinceStartup+.65f;
        }
        void Zoom(int steps)=>ZoomAt(steps,inset.center);
        void MarkAt(Vector2 mouse){
            for(int i=waypoints.Count-1;i>=0;i--){
                var mark=waypoints[i];var pos=Plot(new Vector2(mark.X,mark.Z));
                if((mouse-pos+Vector2.up*6).sqrMagnitude<=144){waypoints.RemoveAt(i);return;}
            }
            if(waypoints.Count>=Wire.MaxMarks){toast="航标已满，右键已有标记可取消";return;}
            var p=Unplot(mouse);waypoints.Add(new Waypoint{X=p.x,Z=p.y});nextPoll=0;
        }
        static bool Inside(Rect rect,Vector2 p,float margin)=>p.x>=rect.x+margin&&p.x<=rect.xMax-margin&&p.y>=rect.y+margin&&p.y<=rect.yMax-margin;
        static bool Cut(float v,float d,float min,float max,ref float lo,ref float hi){
            if(Mathf.Abs(d)<.0001f)return v>=min&&v<=max;
            float a=(min-v)/d,b=(max-v)/d;lo=Mathf.Max(lo,Mathf.Min(a,b));hi=Mathf.Min(hi,Mathf.Max(a,b));return lo<=hi;
        }
        void CourseLine(Rect box,Vector2 a,Vector2 b,Color color){
            var d=b-a;float lo=0,hi=1;
            if(!Cut(a.x,d.x,box.x+1,box.xMax-1,ref lo,ref hi)||!Cut(a.y,d.y,box.y+1,box.yMax-1,ref lo,ref hi))return;
            b=a+d*hi;a+=d*lo;if((a-b).sqrMagnitude<1)return;
            Line(a,b,3,shadow);Line(a,b,1.6f,color);
        }
        void Symbol(string art,Vector2 p,float size,Color color,float heading=0)=>ui.Symbol(p,size,chart.Art(art),color,heading);
        void Beacon(Rect box,Vector2 a,Vector2 point,int slot,int n){
            var color=Flag(slot);CourseLine(box,a,point,color);
            if(!Inside(box,point,2))return;
            var head=new Vector2(Mathf.Clamp(point.x,box.x+11,box.xMax-11),Mathf.Clamp(point.y-9,box.y+12,box.yMax-12));
            Symbol("Pin",head,25,ink);Symbol("Pin",head,21,color);
            Text(new Rect(head.x-9,head.y-11,18,17),n.ToString(),11,ink,TextAnchor.MiddleCenter,true);
        }
        void ShipIcon(Vector2 p,float yaw,int slot,bool large){
            float size=large?42:Mathf.Clamp(32-Mathf.Log(hud.Span/380,2)*4,18,40);
            Symbol("Ship",p,size,Color.white,yaw);Number(p.x,p.y,slot,large?9:Mathf.Clamp(size*.245f,6.5f,9));
        }
        void DrawMiniResources(){
            chartCells.Clear();int count=0;
            foreach(var site in chart.Sites){
                var p=Plot(site.Point);
                float size=Mathf.Clamp((site.Island?26:18)-Mathf.Log(hud.Span/380,2)*3,7,28);
                if(!Inside(inset,p,size/2+2)||!site.Available)continue;
                int grid=Mathf.CeilToInt(size*.86f);int key=(int)(p.x/grid)*10000+(int)(p.y/grid);
                if(!chartCells.Add(key))continue;
                if(!site.Island)Fill(new Rect(p.x-size*.58f,p.y-size*.58f,size*1.16f,size*1.16f),new Color(1,1,.82f,.43f),size*.58f);
                if(site.Icon)ui.Icon(new Rect(p.x-size/2,p.y-size/2,size,size),site.Icon);else Symbol(site.Art,p,size,Color.white);
                if(++count>=86)break;
            }
        }
        void MiniMap(WorldMap map,Vector3 here,Member[] members){
            ui.BeginWindow(mapWindow);
            var rect=inset;var me=XZ(here);center=me+pan;var origin=Plot(me);var world=GameManager.WorldManager.World;
            Card(new Rect(Vector2.zero,mapWindow.Design));
            Fill(new Rect(rect.center.x-21,11,42,4),mapWindow.Pressed?brass:foam,2);
            ui.Picture(rect,chart.Image);
            DrawMiniResources();
            float radius=Engine.ReturnRange()*rect.width/hud.Span;
            if(radius>=16&&radius<=rect.width*.51f&&Inside(rect,origin,radius)){
                Symbol("Ring",origin,2*radius, new Color(.08f,.27f,.4f,.57f));
                for(int i=0;i<4;i++){
                    float a=Mathf.PI*.5f*i;var p=origin+new Vector2(Mathf.Sin(a),-Mathf.Cos(a))*radius*.93f;
                    if(Inside(rect,p,7))Symbol("Course",p,13,i==0?brass:paper,i*90);
                }
            }
            void DrawMarks(Vector2 from,int slot,IList<Waypoint> marks){
                if(marks==null)return;
                for(int i=0;i<marks.Count;i++)Beacon(rect,from,Plot(new Vector2(marks[i].X,marks[i].Z)),slot,i+1);
            }
            foreach(var m in members)if(!m.Dead&&m.State!=null){var p=Plot(new Vector2(m.State.X,m.State.Z));DrawMarks(p,m.Slot,m.Marks);}
            DrawMarks(origin,hello.Slot,waypoints);
            if(hud.Pins)foreach(var m in members){
                if(m.Dead||m.State==null)continue;var p=Plot(new Vector2(m.State.X,m.State.Z));var d=p-rect.center;
                if(!Inside(rect,p,18)){
                    var edge=rect.center+d*((rect.width*.5f-12)/Mathf.Max(1,Mathf.Abs(d.x),Mathf.Abs(d.y)));
                    Number(edge.x,edge.y,m.Slot,7);continue;
                }
                if((p-origin).sqrMagnitude<22*22){var dir=p-origin;if(dir.sqrMagnitude<1)dir=Vector2.right;var moved=origin+dir.normalized*23;
                    if(Inside(rect,moved,18)){Line(p,moved,1,ink);p=moved;}}
                ShipIcon(p,m.State.Yaw,m.Slot,false);
            }
            if(Inside(rect,origin,18))ShipIcon(origin,FleetView.Facing(world).eulerAngles.y,hello.Slot,false);
            else if(Inside(rect,origin,10))Number(origin.x,origin.y,hello.Slot,8);
            var compass=new Rect(rect.x+7,rect.y+7,22,22);Fill(compass,ink,11);Text(compass,"N",13,paper,TextAnchor.MiddleCenter,true);
            float x=rect.x,b=rect.yMax+7;
            SeaButton(new Rect(x,b,30,29),"−",hud.Span>=50000?null:(Action)(()=>Zoom(-1)));
            SeaButton(new Rect(x+174,b,30,29),"+",hud.Span<=50?null:(Action)(()=>Zoom(1)));
            SeaButton(new Rect(x+35,b,134,29),"航图  /  "+Meters(hud.Span),map.Open);
            SeaButton(new Rect(x,b+34,62,25),"回船",()=>pan=Vector2.zero);
            Text(new Rect(x+62,b+34,47,25),waypoints.Count+" / 5",13,foam);
            SeaButton(new Rect(x+109,b+34,95,25),"清空航标",waypoints.Count==0?null:(Action)waypoints.Clear);
            FinishWindow(mapWindow);
        }
        void DrawNavigation(WorldMap map,bool big,Vector3 me,Member[] members,float scale,float width,float height){
            var cam=big?map.WorldCameraController?.Camera:CameraController.Instance?.Camera;if(!cam)return;
            var w=GameManager.WorldManager.World;var rect=new Rect(0,0,width,height);
            Vector3 Project(float x,float z){
                var p=cam.WorldToScreenPoint(big?new Vector3(x-w.FirstTileOffsetX,0,z):Quaternion.Inverse(FleetView.Facing(w))*new Vector3(x-me.x,0,z-me.z));
                return new Vector3(p.x/scale,(Screen.height-p.y)/scale,p.z);
            }
            if(big){
                void DrawMarks(Vector3 from,int slot,IList<Waypoint> marks){
                    if(marks==null||from.z<=0)return;
                    for(int i=0;i<marks.Count;i++){var p=Project(marks[i].X,marks[i].Z);if(p.z>0)Beacon(rect,from,p,slot,i+1);}
                }
                foreach(var m in members){
                    var f=m.State;if(f==null||m.Dead)continue;var p=Project(f.X,f.Z);DrawMarks(p,m.Slot,m.Marks);
                    if(hud.Pins&&p.z>0&&Inside(rect,p,5)){
                        var fore=Quaternion.Euler(0,f.Yaw,0)*Vector3.forward;var dir=Project(f.X+fore.x,f.Z+fore.z)-p;
                        ShipIcon(p,Mathf.Atan2(dir.x,-dir.y)*Mathf.Rad2Deg,m.Slot,true);
                    }
                }
                DrawMarks(Project(me.x,me.z),hello.Slot,waypoints);
                if(waypoints.Count>0)SeaButton(new Rect(18,125,164,29),"清空航标",waypoints.Clear);
            }
            if(tracked==null)return;
            var friend=members.FirstOrDefault(m=>m.Id==tracked);
            if(friend==null||friend.Dead){tracked=null;return;}
            if(friend.State==null)return;
            var pos=Project(friend.State.X,friend.State.Z);
            if(pos.z>0&&rect.Contains(pos)&&(big||friend.State.Parts!=null))return;
            Vector2 vec=(Vector2)pos-rect.center;if(pos.z<0)vec=-vec;if(vec.sqrMagnitude<1)vec=Vector2.up;
            var edge=rect.center+vec*Mathf.Min((width/2-78)/Mathf.Max(.001f,Mathf.Abs(vec.x)),(height/2-88)/Mathf.Max(.001f,Mathf.Abs(vec.y)));
            // Leave enough room for both the direction arrow and the two-line label.
            bool Blocked(Vector2 p){
                var box=new Rect(p.x-76,p.y-23,152,91);
                return hud.Roster&&teamWindow.Bounds.Overlaps(box)||hud.Chart&&!big&&mapWindow.Bounds.Overlaps(box);
            }
            if(Blocked(edge)){
                var step=(rect.center-edge).normalized*12;
                for(int i=0;i<64&&Blocked(edge);i++)edge+=step;
            }
            float angle=Mathf.Atan2(vec.x,-vec.y)*Mathf.Rad2Deg;var color=Flag(friend.Slot);
            Symbol("Arrow",edge,37,ink,angle);Symbol("Arrow",edge,29,color,angle);
            Fill(new Rect(edge.x-72,edge.y+20,144,44),ink,9);
            Text(new Rect(edge.x-70,edge.y+21,140,22),ShortName(friend.Name,10),14,color,TextAnchor.MiddleCenter,true,true);
            Text(new Rect(edge.x-70,edge.y+41,140,21),Meters(DistanceTo(me,friend.State)),13,paper);
        }
    }
}
