using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using UnityEngine;
using M4.Session;
namespace FlotsamCoop {
    public sealed partial class Coop {
        int page,offerPage;float uiRetry;
        static readonly Color coral=new Color32(248,136,103,255),deep=new Color32(12,39,52,255),seafoam=new Color32(95,212,187,255);
        void ToggleMenu(){if(returnReport!=null)return;shown=!shown;page=0;target=null;choosing=false;if(shown&&link==null&&connecting==null)OpenLobby(false);}
        void LateUpdate(){
            if(Worker||quitting||Time.realtimeSinceStartup<uiRetry)return;
            try{
                if(!AtMenu&&!entered){if(ui!=null)ui.Root.gameObject.SetActive(false);return;}
                if(ui==null){ui=new SeaCanvas();CreateHudWindows();}if(!ui.Root.gameObject.activeSelf)ui.Root.gameObject.SetActive(true);
                if(returnReport!=null&&ready&&WorldReady&&exitMessage==null&&!AtMenu){
                    ui.Begin();DrawReturnReport();ui.End(modal:true);return;
                }
                if(!ui.IsTyping&&Input.GetKeyDown(KeyCode.F8))ToggleMenu();
                if(ready&&!ui.IsTyping&&Input.GetKeyDown(KeyCode.F9)){hud.Enabled=!hud.Enabled;StoreDisplay();}
                ui.Begin();ChartUpdate();var width=ui.Width;var height=ui.Height;
                if(ready&&WorldReady){
                    LayoutHud();var map=GameManager.WorldMapManager?.WorldMap;
                    if(map&&map.isActiveAndEnabled){var mouse=Pointer(ui.Scale);
                        bool over=hud.Enabled&&(new Rect(18,86,210,110).Contains(mouse)||hud.Roster&&(teamWindow.Pressed||teamWindow.Bounds.Contains(mouse)));
                        if(shown||over)map.AddMovementBlocker(this);else map.RemoveMovementBlocker(this);}
                    if(!shown)DrawHud(ui.Scale,width,height);
                }
                if(!ready&&AtMenu&&!shown&&!LoadingScreen.IsLoading){var box=new Rect(width-210,20,190,44);Fill(new Rect(box.x,box.y+4,190,44),shadow,10);SeaButton(box,"多人游戏    /    F8",ToggleMenu,true);}
                if(ready&&!shown)SocialAlerts(width,height);
                if(shown&&!LoadingScreen.IsLoading)CaptainPanel(width,height);
                bool showAuto=ready&&autoPhase!=0&&exitMessage==null&&!LoadingScreen.IsLoading&&Time.realtimeSinceStartup<autoUntil;
                if(showAuto)SaveIndicator(width,autoPhase==1);
                if(Time.realtimeSinceStartup<tipUntil&&!string.IsNullOrEmpty(tip)&&!LoadingScreen.IsLoading){
                    float w=Mathf.Clamp(100+tip.Length*16,260,710);var r=new Rect((width-w)/2,showAuto?57:22,w,48);Card(r);Fill(new Rect(r.x+12,r.y+11,4,26),seafoam,2);
                    if(tipItem!=null)ItemIcon(r.x+18,r.y+6,36,tipItem);Text(new Rect(r.x+(tipItem!=null?54:22),r.y,w-(tipItem!=null?66:44),48),ShortName(chatTip?tip:SeaLanguage.Get(tip),SeaLanguage.English?83:46),16,paper,chatTip?TextAnchor.MiddleLeft:TextAnchor.MiddleCenter,false,true);}
                ui.End();
#if SEA_TEST
                if(probe&&frameRequested)CaptureHud();
#endif
            }catch(Exception ex){uiRetry=Time.realtimeSinceStartup+3;Logger.LogError("船队界面 · "+ex);}
        }
        void CopyCode(){GUIUtility.systemCopyBuffer=password;toast="已复制口令";}
        int autoPhase;float autoUntil;
        void SaveIndicator(float width,bool busy){
            float w=SeaLanguage.English?255:235,x=(width-w)*.5f;
            Fill(new Rect(x,10,w,38),shadow,15);Fill(new Rect(x,8,w,38),deep,15);
            var center=new Vector2(x+23,27);
            if(busy){
                float start=Time.realtimeSinceStartup*6;
                for(int i=0;i<10;i++){
                    float a=start+i*.56f,alpha=.15f+i*.09f;
                    Fill(new Rect(center.x+Mathf.Cos(a)*8-2,center.y+Mathf.Sin(a)*8-2,4,4),new Color(seafoam.r,seafoam.g,seafoam.b,alpha),2);
                }
            }else{
                Line(center+new Vector2(-8,0),center+new Vector2(-2,6),3,seafoam);
                Line(center+new Vector2(-2,6),center+new Vector2(8,-6),3,seafoam);
            }
            Text(new Rect(x+37,8,w-47,38),busy?"大世界正在自动存档…":"大世界已自动存档",16,paper,TextAnchor.MiddleCenter,true);
        }
        void Heading(float x,float y,float w,string text){Text(new Rect(x,y,w,36),text,16,foam,TextAnchor.MiddleCenter,true);}
        void CaptainPanel(float width,float height){
            float x=(width-638)*.5f,y=(height-590)*.5f;var box=new Rect(x,y,638,590);
            ui.Block(new Rect(0,0,width,height),new Color32(5,24,36,145),0,ToggleMenu);Card(box);ui.Block(box,Color.clear,0,()=>{});
            Fill(new Rect(x+288,y+1,62,4),brass,2);
            Text(new Rect(x+62,y+9,514,44),link==null?"多人游戏":hasEnded?"海上救援":"船长室",23,paper,TextAnchor.MiddleCenter,true);
            SeaButton(new Rect(x+20,y+13,96,35),SeaLanguage.English?"中文":"English",SeaLanguage.Switch);
            SeaButton(new Rect(x+580,y+13,38,35),"×",ToggleMenu);x+=24;y+=64;
            void B(float dx,float dy,float w,string title,Action click,bool primary=false)=>SeaButton(new Rect(x+dx,y+dy,w,40),title,click,primary);
            void L(float row,string text)=>Heading(x,y+row,590,text);
            if(problem!=null){L(130,problem);return;}
            if(connecting!=null){L(170,"正在连接…");return;}
            if(link==null){
                B(0,0,289,"加入服务器",()=>OpenLobby(false),!hosting);B(301,0,289,"局域网联机",()=>OpenLobby(true),hosting);
                if(!hosting&&!form){RoomList(x,y+55);return;}
                void Field(int row,string title,string key,string text,int len,Action<string> save,bool hide=false){float top=y+72+row*89;
                    Heading(x+50,top,490,title);ui.Input(key,new Rect(x+50,top+36,490,41),text,len,hide,save);}
                if(hosting)Field(0,"监听端口","Port",portText,5,v=>portText=v);
                else Field(0,"服务器 IP  /  IP:端口","Address",address,80,v=>address=v);
                Field(1,"船长昵称","Nick",nick,24,v=>nick=v);Field(2,"房间口令","Room",password,80,v=>password=v,!reveal);
                B(50,346,154,reveal?"隐藏口令":"显示口令",()=>reveal=!reveal);
                if(hosting){B(218,346,154,"随机生成",()=>{password=Wire.RoomCode();reveal=true;});B(386,346,154,"复制口令",CopyCode);}
                else{B(218,346,154,"保存记录",SaveEdit);B(386,346,154,"返回列表",directory.Count>0?(Action)(()=>OpenLobby(false)):null);}
                bool allowed=Session.Profile!=null&&!LoadingScreen.IsLoading;
                B(50,439,490,!allowed?"正在载入玩家档案…":hosting?"创建局域网房间":editing==null?"连接并加入":"保存并加入",allowed?(Action)(()=>Connect(hosting)):null,true);return;
            }
            if(exitMessage!=null){L(160,"正在交接船只，等待服务器确认…");return;}
            if(hasEnded){L(95,"本船居民已全部遇难");B(0,220,289,"重新开船",()=>{if(sends.Add("rebirth"))Post(new Request{Op="rebirth"},r=>{sends.Remove("rebirth");if(r.Error==null)Enter(r);else toast=r.Error;});},true);B(301,220,289,"离开",()=>Exit(false,"已退出"));return;}
            if(!ready||!WorldReady){L(150,"浮城载入中…");return;}
            int tabs=3;float step=600f/tabs;
            for(int i=0;i<tabs;i++){int n=i;B(i*step,0,step-10,new[]{"船队",status.Deal==null?"赠与和交易":status.Deal.Gift?"礼物":"交易报价","聊天"+(unread>0?" ("+unread+")":"")}[i],()=>{page=n;target=null;choosing=false;},page==n);}
            if(page==1){TradeUI(x,y+52);return;}if(page==2){ChatUi(x,y+54);return;}
            L(72,$"{hello.Notice}     /     {1+(status.Members?.Count(m=>m.Online)??0)} 人在线     /     {ping:0} ms");
            void Toggle(int n,string name,bool enabled,Action change)=>B((n%3)*200,136+n/3*53,190,name+(enabled?"   ·   开":"   ·   关"),()=>{change();StoreDisplay();},enabled);
            Toggle(0,"显示 F9",hud.Enabled,()=>hud.Enabled=!hud.Enabled);Toggle(1,"小地图",hud.Chart,()=>hud.Chart=!hud.Chart);Toggle(2,"船队",hud.Roster,()=>hud.Roster=!hud.Roster);
            Toggle(3,"名牌",hud.Tags,()=>hud.Tags=!hud.Tags);Toggle(4,"距离",hud.Distance,()=>hud.Distance=!hud.Distance);Toggle(5,"地图标记",hud.Pins,()=>hud.Pins=!hud.Pins);
            Text(new Rect(x,y+239,427,40),"拖动标题或小地图顶栏移动，拖动边框等比缩放",15,foam,TextAnchor.MiddleLeft);
            B(436,239,154,"重置布局",ResetHudLayout);
            L(287,"当前航速   "+status.Speed+"×");
            L(333,"采集  "+Math.Max(1,status.ResourceMultiplier)+"×      漂浮点  "+(status.Rules?.Debris??1)+"×      资源岛  "+(status.Rules?.Islands??1)+"×");
            L(389,host!=null?"关闭本机房间后，世界将停止运行":status.Speed==0?"世界已由管理员冻结":"下线后浮城留在海域，世界继续运行");
            if(staged==null)B(0,444,590,host==null?"下线":"下线并关闭本机房间",()=>Exit(true,"已下线"),true);
        }
        void RoomList(float x,float y){
            void B(float dx,float dy,float w,string title,Action click,bool primary=false)=>SeaButton(new Rect(x+dx,y+dy,w,37),title,click,primary);
            Heading(x,y,275,"最近加入");Heading(x+280,y,112,"延迟");B(404,0,86,"刷新",RefreshRows);B(500,0,90,"添加",()=>{form=true;address=password="";editing=null;reveal=false;},true);
            int index=0;foreach(var row in directory.Skip(roomPage*5).Take(5)){
                var b=row.Server;var reach=row.Status;float top=50+index++*68;bool live=reach!=null&&reach.Reason==null;
                ui.Block(new Rect(x,y+top,590,60),deep,9);var col=live?seafoam:reach==null?foam:coral;
                Text(new Rect(x+2,y+top+3,275,29),ShortName(b.Address,30),16,paper,TextAnchor.MiddleCenter,true);
                Text(new Rect(x+2,y+top+30,275,24),ShortName(b.Name,18)+(live?"   /   "+reach.Online+" 人在线":""),13,foam);
                Text(new Rect(x+279,y+top+10,112,40),live?reach.Ms+" ms":reach?.Reason??"检测中",14,col);
                Action join=live?(Action)(()=>FillRoom(b,true)):null;
                ui.Block(new Rect(x,y+top,392,60),Color.clear,0,join);B(394,top+11,61,"加入",join,live);B(462,top+11,55,"编辑",()=>FillRoom(b,false));B(524,top+11,60,removeRoom==b.Address?"确认":"移除",()=>RemoveBookmark(b));
            }
            if(directory.Count>5){B(0,404,150,"上一页",roomPage>0?(Action)(()=>roomPage--):null);Heading(x+160,y+404,270,(roomPage+1)+" / "+((directory.Count+4)/5));B(440,404,150,"下一页",(roomPage+1)*5<directory.Count?(Action)(()=>roomPage++):null);}
        }
    }
}
