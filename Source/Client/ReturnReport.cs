using System;
using System.Linq;
using UnityEngine;

namespace FlotsamCoop {
    public sealed partial class Coop {
        ReturnView returnReport;
        // Freeze the two checkpoints on entry. Live production and incoming grants continue behind the panel.
        sealed class ReturnView {
            public readonly AwayReport Data;
            public readonly string Period,Duration,Summary;
            public readonly int Up,Down;
            public int Page;
            public ReturnView(AwayReport data){
                Data=data;
                var start=DateTimeOffset.FromUnixTimeSeconds(data.Start).ToLocalTime();
                var end=DateTimeOffset.FromUnixTimeSeconds(data.End).ToLocalTime();
                bool en=SeaLanguage.English;
                var span=end-start;
                string elapsed=span.Days>0?(en?$"{span.Days}d {span.Hours}h":$"{span.Days} 天 {span.Hours} 小时"):
                    span.Hours>0?(en?$"{span.Hours}h {span.Minutes}m":$"{span.Hours} 小时 {span.Minutes} 分钟"):
                    span.Minutes>0?(en?$"{span.Minutes} min":$"{span.Minutes} 分钟"):(en?"< 1 min":"不足 1 分钟");
                Duration=(data.Partial?(en?"Recorded  ":"已记录  "):(en?"Away  ":"离线  "))+elapsed;
                string fmt=start.Year==end.Year?"MM/dd HH:mm":"yyyy/MM/dd HH:mm";
                Period=start.ToString(fmt)+"   –   "+end.ToString(start.Date==end.Date?"HH:mm":fmt);
                Up=data.Items.Count(i=>i.Delta>0);Down=data.Items.Count(i=>i.Delta<0);
                Summary=data.Partial?(en?"Since the first available record":"从服务器开始记录时算起"):
                    (en?"Available stock at logout and login":"下线至上线期间的可用库存");
            }
        }
        void DismissReport(){returnReport=null;ui.ReleaseTyping();}
        void DrawReturnReport(){
            var view=returnReport;var data=view.Data;var items=data.Items;
            bool en=SeaLanguage.English;
            const float width=770,pitch=51;
            int size=Mathf.Clamp(Mathf.FloorToInt((ui.Height-332)/pitch),1,8);
            int pages=Math.Max(1,(items.Length+size-1)/size);
            view.Page=Math.Min(view.Page,pages-1);
            int first=view.Page*size,rows=Math.Min(items.Length,size);
            float height=291+Math.Max(1,rows)*pitch+(pages>1?45:0);
            float left=Mathf.Round((ui.Width-width)/2),top=Mathf.Round((ui.Height-height)/2);
            Rect At(float x,float y,float w,float h)=>new Rect(left+x,top+y,w,h);
            Color mint=new Color32(116,236,183,255),salmon=new Color32(255,160,135,255),muted=new Color32(178,207,212,255);
            Color positive=new Color32(24,81,75,255),negative=new Color32(91,55,58,255),neutral=new Color32(35,71,85,255);
            // The backdrop captures clicks, while SeaCanvas keeps the game's input in its non-gameplay state.
            ui.Block(new Rect(0,0,ui.Width,ui.Height),new Color32(4,19,30,155),0,()=>{});
            Fill(At(-5,6,width+10,height+5),shadow,22);Fill(At(-1,-1,width+2,height+2),bay,18);
            Fill(At(0,0,width,height),deep,17);
            // A small bound logbook, drawn with the same geometry as the HUD.
            Fill(At(28,24,47,47),brass,12);Fill(At(41,34,22,27),deep,3);
            Fill(At(44,36,17,23),brass,1);Fill(At(48,41,10,2),deep);Fill(At(48,46,8,2),deep);
            for(int i=0;i<3;i++)Fill(At(39,39+i*7,6,2),deep);
            Text(At(89,18,340,36),"离线报告",27,paper,TextAnchor.MiddleLeft,true);
            Text(At(90,55,351,23),view.Summary,15,muted,TextAnchor.MiddleLeft,false,true);
            Text(At(427,20,315,31),view.Duration,20,brass,TextAnchor.MiddleRight,true,true);
            Text(At(410,53,332,24),view.Period,15,muted,TextAnchor.MiddleRight,false,true);
            void Stat(int index,int number,string word,Color bg,Color color){
                float x=28+242*index;Fill(At(x,94,230,48),bg,9);
                Text(At(x+4,94,222,48),en?$"{number} {(number==1?"type":"types")} {SeaLanguage.Get(word).ToLowerInvariant()}":$"{word}   {number} 种",18,color,TextAnchor.MiddleCenter,true,true);
            }
            if(view.Up+view.Down==0){
                Fill(At(28,94,714,48),neutral,9);Text(At(28,94,714,48),"可用库存没有变化",18,foam,TextAnchor.MiddleCenter,true);
            }else{
                Stat(0,view.Up,"增加",positive,mint);Stat(1,view.Down,"减少",negative,salmon);Stat(2,items.Length-view.Up-view.Down,"持平",neutral,muted);
            }
            Text(At(45,151,238,42),"可用库存",16,muted,TextAnchor.MiddleLeft,true);
            Text(At(280,151,130,42),data.Partial?"记录开始时":"下线时",16,muted);
            Text(At(411,151,130,42),"上线时",16,muted);
            Text(At(554,151,180,42),"净变化",16,muted);
            if(items.Length==0)Text(At(28,196,714,pitch),"两个时间点的仓库均无可用物资",17,paper);
            for(int i=0;i<rows&&first+i<items.Length;i++){
                var r=items[first+i];float y=195+i*pitch;int d=r.Delta;
                var tint=d>0?mint:d<0?salmon:muted;
                Fill(At(28,y,714,48),i%2==0?ink:new Color32(17,48,62,255),7);
                ItemIcon(left+40,top+y+5,38,r.Item);
                Text(At(89,y,188,48),Label(r.Item),17,paper,TextAnchor.MiddleLeft,true,true);
                Text(At(280,y,130,48),r.Before.ToString(),19,muted);
                Text(At(411,y,130,48),r.After.ToString(),20,paper,TextAnchor.MiddleCenter,true);
                if(d!=0)Fill(At(566,y+7,156,34),d>0?positive:negative,7);
                string change=d==0?SeaLanguage.Get("持平"):SeaLanguage.Get(d>0?"增加":"减少")+"   "+(d>0?"+":"−")+Math.Abs(d);
                Text(At(568,y,152,48),change,17,tint,TextAnchor.MiddleCenter,true,true);
            }
            if(pages>1){
                float y=height-130;
                SeaButton(At(215,y,105,33),"上一页",view.Page>0?(Action)(()=>view.Page--):null);
                Text(At(320,y,130,33),$"{view.Page+1} / {pages}",16,foam);
                SeaButton(At(450,y,105,33),"下一页",view.Page+1<pages?(Action)(()=>view.Page++):null);
            }
            Fill(At(28,height-82,714,1),bay);
            var button=At((width-218)/2,height-64,218,43);
            ui.Block(button,button.Contains(Pointer(ui.Scale))?new Color32(255,211,124,255):brass,9,DismissReport);
            Text(button,"我知道了",18,deep,TextAnchor.MiddleCenter,true);
        }
    }
}
