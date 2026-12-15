using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using UnityEngine;

namespace FlotsamCoop
{
    public sealed partial class Coop
    {
        sealed class Display
        {
            public bool Enabled=true,Chart=true,Roster=true,Tags=true,Distance=true,Pins=true;
            public float Span=380;
            public HudPlacement Team=new HudPlacement(),Map=new HudPlacement();
        }
        Display hud=new Display();
        SeaChart chart;
        float chartRetry;

        readonly List<Rect> labels=new List<Rect>(4);
        string HudFile=>Path.Combine(dataPath,"hud.json");
        void LoadDisplay(){
            if(Worker)return;
            try{if(File.Exists(HudFile))hud=Wire.Parse<Display>(File.ReadAllText(HudFile))??new Display();hud.Span=Mathf.Clamp(hud.Span,50,50000);}
            catch(Exception e){Logger.LogWarning(e.Message);}
        }
        void StoreDisplay(){try{File.WriteAllText(HudFile,Wire.Json(hud));}catch(Exception ex){toast="无法保存显示设置 · "+ex.Message;}}
        void ClearDisplay(){if(chart!=null)chart.Clear();chart=null;chartRetry=0;labels.Clear();ClearNavigation();}
        void ChartUpdate(){
            if(storeZoomAt>0&&Time.realtimeSinceStartup>=storeZoomAt){storeZoomAt=0;StoreDisplay();}
            if(!ready||!hud.Enabled||shown||!WorldReady||Time.realtimeSinceStartup<chartRetry)return;
            try{var map=GameManager.WorldMapManager?.WorldMap;if(!map)return;
                if(chart==null)chart=new SeaChart();
                if(hud.Chart&&!map.isActiveAndEnabled)chart.Update(GameManager.WorldManager.World);
            }catch(Exception e){chartRetry=Time.realtimeSinceStartup+15;Logger.LogWarning("航图渲染暂缓 · "+e);}
        }
        static readonly Color ink=new Color32(20,52,66,250),bay=new Color32(39,86,98,250),paper=new Color32(255,249,226,255),brass=new Color32(255,190,82,255),foam=new Color32(167,224,211,255),shadow=new Color32(12,30,40,135);
        HudWindow teamWindow,mapWindow;
        bool mapInFront;
        int rosterRows,rosterLast;
        void CreateHudWindows(){
            teamWindow=ui.CreateWindow("Shared Sea • Roster");mapWindow=ui.CreateWindow("Shared Sea • Chart");
            teamWindow.Focus=()=>mapInFront=false;mapWindow.Focus=()=>mapInFront=true;
            teamWindow.Save=mapWindow.Save=StoreDisplay;teamWindow.Open=ToggleMenu;
            mapWindow.MapArea=inset;mapWindow.Mark=MarkAt;mapWindow.Zoom=ZoomAt;
            mapWindow.Pan=delta=>pan=Vector2.ClampMagnitude(pan-Flip(delta)*(hud.Span/inset.width),5000000);
        }
        void LayoutHud(){
            int total=1+(status?.Members?.Length??0);
            rosterLast=(total-1)/6;rosterPage=Mathf.Clamp(rosterPage,0,rosterLast);
            rosterRows=Math.Min(6,total-rosterPage*6);
            teamWindow.Layout(ui,new Vector2(250,90+rosterRows*32+(rosterLast>0?37:0)),hud.Team,true);
            mapWindow.Layout(ui,new Vector2(228,306),hud.Map,false);
        }
        void ResetHudLayout(){
            hud.Team=new HudPlacement();hud.Map=new HudPlacement();mapInFront=false;StoreDisplay();
        }
        void FinishWindow(HudWindow window){
            var edge=window.Highlight(Pointer(ui.Scale));var size=window.Design;
            var color=window.Resizing?brass:foam;
            if(edge.x!=0)Fill(new Rect(edge.x<0?1:size.x-4,11,3,size.y-22),color,1.5f);
            if(edge.y!=0)Fill(new Rect(11,edge.y<0?1:size.y-4,size.x-22,3),color,1.5f);
            if(window.Resizing){
                var tag=new Rect(size.x*.5f-34,size.y*.5f-14,68,28);
                Fill(tag,ink,8);Text(tag,Mathf.RoundToInt(window.Scale*100)+"%",15,brass,TextAnchor.MiddleCenter,true);
            }
            ui.EndWindow();
        }
        // Golden angle spacing with a seeded phase gives all clients the same palette and stable numbers.
        Color Flag(int slot){float hue=(float)(((hello.Seed%65536)/65536d+slot*.618033988749895)%1d);
            return Color.HSVToRGB(hue,.46f+(slot%3)*.095f,1f);}
        SeaCanvas ui;
        void Fill(Rect r,Color c,float radius=0)=>ui.Block(r,c,radius);
        void Card(Rect r){Fill(new Rect(r.x+1,r.y+4,r.width,r.height),shadow,12);Fill(r,ink,12);}
        void Text(Rect r,string text,int size,Color color,TextAnchor anchor=TextAnchor.MiddleCenter,bool bold=false,bool literal=false)=>ui.Label(r,literal?text:SeaLanguage.Get(text),size,color,anchor,bold);
        void SeaButton(Rect r,string title,Action click,bool primary=false){
            ui.Block(r,click==null?shadow:primary?brass:bay,7,click);
            Text(r,title,15,click==null?foam:primary?ink:paper,TextAnchor.MiddleCenter,true);
        }
        void Number(float x,float y,int slot,float radius=10){Fill(new Rect(x-radius-2,y-radius-2,2*radius+4,2*radius+4),ink,radius+2);Fill(new Rect(x-radius,y-radius,2*radius,2*radius),Flag(slot),radius);Text(new Rect(x-radius-2,y-radius-2,2*radius+4,2*radius+4),slot.ToString(),slot>99?11:13,ink,TextAnchor.MiddleCenter,true);}
        static string ShortName(string text,int length){if(text==null||text.Length<=length)return text;int n=length-1;if(char.IsHighSurrogate(text[n-1]))n--;return text.Substring(0,n)+"…";}
        static float DistanceTo(Vector3 local,Fleet f)=>Vector2.Distance(new Vector2(local.x,local.z),new Vector2(f.X,f.Z));
        static string Meters(float n)=>n>=1000?$"{n/1000:0.0} km":$"{n:0} m";
        void Roster(Vector3 me,Member[] members){
            ui.BeginWindow(teamWindow);
            const float x=0,y=0;
            var rows=members.Append(new Member{Id=hello.Player,Name=hello.Notice,Slot=hello.Slot,Online=true}).OrderBy(m=>m.Slot).ToArray();
            int online=rows.Count(m=>m.Online),last=rosterLast,count=rosterRows;
            Card(new Rect(Vector2.zero,teamWindow.Design));
            const float left=13;
            string title=SeaLanguage.Get(host!=null?"局域网":"联机海域");bool waiting=channel?.Waiting==true;
            string latency=SeaLanguage.Get(exitMessage!=null?"交接中":waiting?"等待响应":ping<=0?"连接中":$"{ping:0} ms");
            float mid=y+18,gap=10/ui.Scale;
            float end=x+237,msWidth=Mathf.Min(70,Mathf.Ceil(ui.TextWidth(latency,14))+2),bars=end-msWidth-gap-13;
            float titleWidth=Mathf.Min(bars-x-left-32-2*gap,Mathf.Ceil(ui.TextWidth(title,17))+1);
            Text(new Rect(x+left,mid-13,titleWidth,26),title,17,paper,TextAnchor.MiddleLeft,true);
            float key=x+left+titleWidth+gap;
            Fill(new Rect(key,mid-10.5f,32,21),bay,5);Text(new Rect(key,mid-13,32,26),"F8",13,foam,TextAnchor.MiddleCenter,true);
            var signal=waiting||ping>=160?brass:foam;
            for(int i=0;i<3;i++)Fill(new Rect(bars+i*5,mid+2-i*4,3,4+i*4),signal,1);
            Text(new Rect(end-msWidth,mid-13,msWidth,26),latency,14,signal,TextAnchor.MiddleRight,true);
            Text(new Rect(x+left,y+30,167,19),ShortName(connectedServer,24),13,foam,TextAnchor.MiddleLeft);
            Text(new Rect(x+176,y+30,61,19),online+" / "+(status.Capacity==0?"∞":status.Capacity.ToString()),13,foam,TextAnchor.MiddleRight,true);
            Fill(new Rect(x+13,y+54,224,1),bay);
            for(int i=0;i<count;i++){
                var m=rows[rosterPage*6+i];float top=y+60+i*32;bool self=m.Id==hello.Player;
                if(self||tracked==m.Id)Fill(new Rect(x+7,top,236,30),self?bay:deep,6);
                Number(x+25,top+15,m.Slot,m.Slot>=100?13:10);
                string state=self?"我":m.Dead?"遇难":m.Worker?"托管":!m.Online?"离线":m.State==null?"载入中":hud.Distance?Meters(DistanceTo(me,m.State)):"在线";
                Text(new Rect(x+42,top,125,30),ShortName(m.Name,8),14,paper,TextAnchor.MiddleLeft,self,true);
                Text(new Rect(x+167,top,70,30),state,13,self?brass:foam,TextAnchor.MiddleRight,true);
                ui.Block(new Rect(x+7,top,236,30),Color.clear,0,self||m.Dead||m.State==null?(Action)ToggleMenu:()=>TrackShip(m.Id));
            }
            var worldDay=1+(long)(status.Seconds/Wire.DaySeconds);
            Text(new Rect(x+13,y+60+count*32,224,22),(SeaLanguage.English?"World day ":"世界日  ")+worldDay+"   ·   "+(status.Speed==0?SeaLanguage.Get("已冻结"):status.Speed+"×"),12,foam,TextAnchor.MiddleLeft);
            if(last>0){float bottom=teamWindow.Design.y-37;
                SeaButton(new Rect(x+10,bottom,61,29),"↑",rosterPage==0?null:(Action)(()=>rosterPage--));
                Text(new Rect(x+77,bottom,96,29),(rosterPage+1)+" / "+(last+1),14,foam);
                SeaButton(new Rect(x+179,bottom,61,29),"↓",rosterPage==last?null:(Action)(()=>rosterPage++));}
            FinishWindow(teamWindow);
        }
        void Line(Vector2 a,Vector2 b,float thickness,Color color){
            var d=b-a;ui.Block(new Rect(a.x,a.y-thickness/2,d.magnitude,thickness),color,0,null,-Mathf.Atan2(d.y,d.x)*Mathf.Rad2Deg);
        }
        void Tag(Camera cam,Vector3 point,float scale,int slot,string name,string distance,bool large){
            var p=cam.WorldToScreenPoint(point);if(p.z<0||p.x<0||p.x>Screen.width||p.y<0||p.y>Screen.height)return;
            var tip=new Vector2(p.x/scale,(Screen.height-p.y)/scale);
            float w=Mathf.Clamp(60+name.Length*15,103,224),h=distance==null?30:47;
            float width=Screen.width/scale,height=Screen.height/scale;
            Rect box=default;
            // Alternate left/right and above/below when several ship positions project to the same pixels.
            var limit=new Rect(6,6,width-12,height-12);
            var team=teamWindow.Bounds;
            var chartArea=large?new Rect(10,80,178,80):mapWindow.Bounds;
            for(int i=0;i<24;i++){
                float dx=i%3==0?0:i%3==1?-w-11:w+11;
                float dy=i%6<3?-h-19:19;
                dy+=Mathf.Sign(dy)*(i/6)*(h+7);
                var candidate=new Rect(Mathf.Clamp(tip.x-w/2+dx,limit.x,limit.xMax-w),Mathf.Clamp(tip.y+dy,limit.y,limit.yMax-h),w,h);
                if(i==0)box=candidate;
                var pad=new Rect(candidate.x-4,candidate.y-4,w+8,h+8);
                if((hud.Roster&&pad.Overlaps(team))||((large||hud.Chart)&&pad.Overlaps(chartArea))||labels.Any(r=>r.Overlaps(pad)))continue;
                box=candidate;break;
            }
            labels.Add(box);var anchor=new Vector2(Mathf.Clamp(tip.x,box.x+10,box.xMax-10),Mathf.Clamp(tip.y,box.y,box.yMax));
            if(!large){Line(tip,anchor,2,Flag(slot));Fill(new Rect(tip.x-4,tip.y-4,8,8),Flag(slot),4);}
            tagData.Add((box,slot,name,distance));
        }
        readonly List<(Rect box,int slot,string name,string distance)> tagData=new List<(Rect,int,string,string)>(4);
        void DrawTag(Rect box,int slot,string name,string distance){
            float w=box.width;
            Fill(box,ink,9);Number(box.x+17,box.center.y,slot,9);
            Text(new Rect(box.x+33,box.y+2,w-40,25),ShortName(name,11),15,paper,TextAnchor.MiddleCenter,true);
            if(distance!=null)Text(new Rect(box.x+33,box.y+24,w-40,20),distance,13,foam,TextAnchor.MiddleCenter);
        }
        void DrawHud(float scale,float width,float height){
            
            if(!hud.Enabled||hello==null||status==null)return;
            var map=GameManager.WorldMapManager?.WorldMap;bool big=map&&map.isActiveAndEnabled;
            var w=GameManager.WorldManager.World;var me=FleetView.Position(w);var members=status.Members??Array.Empty<Member>();
            if(chart!=null)DrawNavigation(map,big,me,members,scale,width,height);
            if(big?hud.Pins:hud.Tags){
                labels.Clear();tagData.Clear();var cam=big?map.WorldCameraController?.Camera:CameraController.Instance?.Camera;
                if(cam){
                    var inv=Quaternion.Inverse(FleetView.Facing(w));
                    if(big)Tag(cam,new Vector3(me.x-w.FirstTileOffsetX,0,me.z),scale,hello.Slot,hello.Notice+" · 我",null,true);
                    foreach(var m in members){var f=m.State;if(f==null||m.Dead||(!big&&f.Parts==null))continue;
                        var xyz=big?new Vector3(f.X-w.FirstTileOffsetX,0,f.Z):inv*new Vector3(f.X-me.x,4.5f,f.Z-me.z);
                        Tag(cam,xyz,scale,m.Slot,m.Name+(m.Online?"":m.Worker?" · 托管":" · 离线"),hud.Distance?Meters(DistanceTo(me,f)):null,big);
                    }
                }
            }
            if(big?hud.Pins:hud.Tags)foreach(var t in tagData)DrawTag(t.box,t.slot,t.name,t.distance);
            if(big&&map.WorldCameraController&&map.WorldCameraController.ZoomController){
                var z=map.WorldCameraController.ZoomController;float x=18,y=86;
                SeaButton(new Rect(x,y,36,32),"−",()=>z.SetDesiredZoom(Mathf.Clamp(z.DesiredZoomLevel+.12f,.035f,.99f),.18f));
                SeaButton(new Rect(x+41,y,82,32),"回到我",map.CenterOnTownheart);
                SeaButton(new Rect(x+128,y,36,32),"+",()=>z.SetDesiredZoom(Mathf.Clamp(z.DesiredZoomLevel-.12f,.035f,.99f),.18f));
            }
            bool mini=!big&&hud.Chart&&map&&chart!=null;
            if(mini&&!mapInFront)MiniMap(map,me,members);
            if(hud.Roster)Roster(me,members);
            if(mini&&mapInFront)MiniMap(map,me,members);
        }
    }
}
