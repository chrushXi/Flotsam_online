using System;
using System.Linq;
using System.Collections.Generic;
using UnityEngine;
namespace FlotsamCoop {
    public sealed partial class Coop {
        readonly List<ChatLine> messages=new List<ChatLine>();
        string whisper,chatText="",lastDeal;int unread,chatPage;bool dealOpen,gifting,choosing;
        void ItemNotice(string title,string item,int count){
            toast=title+(string.IsNullOrEmpty(item)||count<1?"":"   "+Label(item)+"  × "+count);tipItem=item;
        }
        void DeliveryNotice(Trade d){
            bool sent=d.A==hello.Player;
            if(d.Gift)ItemNotice(sent?"对方已领取":"已领取礼物",d.Item,d.Quantity);
            else ItemNotice("交易完成 · 收到",sent?d.ForItem:d.Item,sent?d.Want:d.Quantity);
        }
        void Social(Reply r){
            foreach(var line in r.Messages??Array.Empty<ChatLine>()){
                messages.Add(line);if(messages.Count>160)messages.RemoveAt(0);
                if(line.From!=hello.Player&&(!shown||page!=2||line.To!=null&&whisper!=line.From)){
                    unread++;toast=SeaLanguage.Get(line.To==null?"公频":"私信")+"  ·  "+line.Name+"   "+line.Text;chatTip=true;}
            }
            var d=r.Deal;if(d==null){lastDeal=null;choosing=false;dealOpen=false;return;}
            string key=d.Id+"/"+d.Revision;if(lastDeal==key)return;
            if(lastDeal==null||!lastDeal.StartsWith(d.Id+"/",StringComparison.Ordinal))dealOpen=false;
            lastDeal=key;choosing=false;give="";amount="1";offerPage=0;
            if(d.Phase=="offer"&&(d.Turn==hello.Player||!d.Negotiated)){
                bool counter=d.A==hello.Player&&d.Want>0;
                ItemNotice(d.Gift?"收到礼物":d.Remark??"收到交易邀请",counter?d.ForItem:d.Item,counter?d.Want:d.Quantity);
            }
        }
        void ItemIcon(float x,float y,float size,string item){var prop=Prop(item);if(!prop)return;
            var sprite=prop.InventorySprite?prop.InventorySprite:prop.ToggleSprite.Off;if(sprite)ui.Icon(new Rect(x,y,size,size),sprite);}
        void GiftBox(float x,float y,float s){
            var red=new Color32(226,93,66,255);var gold=new Color32(255,210,98,255);
            void P(float a,float b,float w,float h,Color c,float r=2)=>Fill(new Rect(x+a*s,y+b*s,w*s,h*s),c,r*s);
            P(6,16,32,24,red,4);P(4,12,36,9,gold);P(19,12,6,28,gold);P(18,12,8,9,red);
            P(9,2,14,12,gold,6);P(21,2,14,12,gold,6);P(12,5,8,6,red,3);P(24,5,8,6,red,3);P(19,7,6,6,gold,3);
        }
        void SocialAlerts(float width,float height){var d=status?.Deal;
            if(unread==0&&d?.Phase!="offer")return;
            var team=teamWindow.Bounds;bool follow=hud.Enabled&&hud.Roster;
            float right=follow?Mathf.Clamp(team.xMax,280,width-10):width-18;
            float top=follow?team.yMax+12:86;
            if(top+120>height)top=Mathf.Max(5,team.y-128);
            if(d!=null&&d.Phase=="offer"){
                float x=right-270,y=top;var r=new Rect(x,y,270,74);Card(r);
                if(d.Gift)GiftBox(x+8,y+15,1);else{Fill(new Rect(x+12,y+20,36,34),bay,7);Text(new Rect(x+12,y+20,36,34),"⇄",22,brass);}
                var key=d.A==hello.Player&&d.Want>0?d.ForItem:d.Item;
                Heading(x+49,y+4,166,d.Turn==hello.Player?d.Gift?"打开礼物":"查看报价":"等待对方");
                Text(new Rect(x+49,y+38,166,26),ShortName(Label(key),9)+"  × "+(d.A==hello.Player&&d.Want>0?d.Want:d.Quantity),14,paper);ItemIcon(x+215,y+15,43,key);
                ui.Block(r,Color.clear,0,()=>{shown=true;page=1;dealOpen=true;});}
            if(unread>0)SeaButton(new Rect(right-170,top+(d?.Phase=="offer"?83:0),170,37),"新消息   "+unread,()=>{shown=true;page=2;var line=messages.LastOrDefault();whisper=line?.To!=null?line.From:null;chatPage=0;},true);
        }
        bool chatBusy;
        void SendChat(){
            if(chatBusy||string.IsNullOrWhiteSpace(chatText)||!string.IsNullOrEmpty(Input.compositionString)||exitMessage!=null)return;
            var text=chatText;var peer=whisper;chatBusy=true;
            Post(new Request{Op="chat",Message=text.Replace('\n',' ').Replace('\r',' ').Replace('\t',' '),Target=peer},r=>{
                chatBusy=false;if(r.Error!=null){toast=r.Error;return;}
                if(chatText==text&&peer==whisper){chatText="";ui.ClearChat();}chatPage=0;
            });
        }
        void ChatUi(float x,float y){
            var members=(status.Members??Array.Empty<Member>()).Where(m=>m.Online&&!m.Dead).ToArray();unread=0;
            void B(float dx,float dy,float w,string label,Action fn,bool on=false)=>SeaButton(new Rect(x+dx,y+dy,w,36),label,fn,on);
            int ends=Math.Max(0,(members.Length-1)/3);chatPeers=Mathf.Clamp(chatPeers,0,ends);
            B(0,0,98,"公频",()=>{whisper=null;chatPage=0;},whisper==null);int n=0;
            if(ends>0){B(104,0,36,"‹",chatPeers>0?(Action)(()=>chatPeers--):null);B(554,0,36,"›",chatPeers<ends?(Action)(()=>chatPeers++):null);}
            foreach(var m in members.Skip(3*chatPeers).Take(3))B(145+n++*136,0,130,"私聊 · "+ShortName(m.Name,5),()=>{whisper=m.Id;chatPage=0;},whisper==m.Id);
            var lines=messages.Where(l=>whisper==null?l.To==null:l.To!=null&&(l.From==whisper||l.To==whisper)).Reverse().ToArray();
            var pages=new List<List<ChatLine>>{new List<ChatLine>()};int filled=0;
            int Height(ChatLine line)=>32+20*Mathf.Clamp((line.Text.Length+33)/34,1,6);
            foreach(var line in lines){int h=Height(line)+5;if(filled+h>266){pages.Add(new List<ChatLine>());filled=0;}pages[pages.Count-1].Add(line);filled+=h;}
            int max=pages.Count-1;chatPage=Math.Min(max,chatPage);float t=y+43;
            var visible=pages[chatPage];
            for(int i=visible.Count-1;i>=0;i--){var l=visible[i];float h=Height(l);Fill(new Rect(x,t,590,h),l.From==hello.Player?bay:deep,7);
                Text(new Rect(x+13,t+2,560,22),l.Name,14,brass,TextAnchor.MiddleLeft,true,true);
                Text(new Rect(x+13,t+24,564,h-26),l.Text,15,paper,TextAnchor.UpperLeft,false,true);t+=h+5;}
            if(lines.Length==0)Text(new Rect(x+12,y+132,550,36),whisper==null?"向船队打个招呼":"仅你和对方可见",16,foam,TextAnchor.MiddleLeft);
            B(0,312,132,"较早消息",chatPage<max?(Action)(()=>chatPage++):null);Heading(x+140,y+312,310,(chatPage+1)+" / "+(max+1));B(458,312,132,"最新消息",chatPage>0?(Action)(()=>chatPage=0):null);
            ui.Input("Chat",new Rect(x,y+359,467,79),chatText,180,false,v=>chatText=v);
            Text(new Rect(x+480,y+361,110,27),chatText.Length+" / 180",14,foam);
            B(480,400,110,chatBusy?"发送中…":"发送",chatBusy?null:(Action)SendChat,true);
        }
        void TradeUI(float x,float y){
            void B(float dx,float dy,float w,string label,Action fn,bool primary=false)=>SeaButton(new Rect(x+dx,y+dy,w,38),label,fn,primary);
            var members=status.Members??Array.Empty<Member>();var d=status.Deal;
            var here=FleetView.Position(GameManager.WorldManager.World);
            bool Near(Member m)=>m.Online&&!m.Dead&&m.State!=null&&DistanceTo(here,m.State)<=Wire.TradeRange;
            void ReplyTo(string op,string msg=null){Send(new Request{Op=op,Id=d.Id,Revision=d.Revision,Message=msg});}
            if(d!=null&&!choosing){bool sender=d.A==hello.Player;var other=members.FirstOrDefault(m=>m.Id==(sender?d.B:d.A));
                if(!sender&&d.Gift&&!dealOpen){GiftBox(x+240,y+88,2.5f);Heading(x,y+222,590,(other?.Name??"船长")+" 送来了一份礼物");ui.Block(new Rect(x+223,y+74,144,135),Color.clear,0,()=>dealOpen=true);B(140,302,310,"打开礼物",()=>dealOpen=true,true);return;}
                Heading(x,y+2,590,d.Gift?(sender?"送给 ":"来自 ")+other?.Name:(SeaLanguage.English?"With ":"与 ")+other?.Name+" 交易");
                void CardItem(float left,float width,string title,string item,int count){Fill(new Rect(x+left,y+54,width,172),deep,12);Heading(x+left,y+65,width,title);if(count>0){ItemIcon(x+left+width/2-36,y+100,72,item);Text(new Rect(x+left,y+178,width,36),Label(item)+"   × "+count,17,paper,TextAnchor.MiddleCenter,true);}else Heading(x+left,y+120,width,"待选择");}
                if(d.Gift)CardItem(92,406,sender?"我的礼物":"收到的礼物",d.Item,d.Quantity);
                else{CardItem(0,287,sender?"我给出":"对方给出",d.Item,d.Quantity);CardItem(303,287,sender?"对方给出":"我给出",d.ForItem,d.Want);}
                if(d.Phase=="stage"){Heading(x,y+270,590,"正在交付…");return;}
                bool mine=!d.Negotiated||d.Turn==hello.Player;
                Heading(x,y+237,590,mine?d.Remark??(d.Gift?"礼物已送达":"轮到你回应"):"等待对方回应");
                if(mine&&!d.Gift){int index=0;foreach(var msg in new[]{"再加一点","太多了","换一种物品"}){B(index++*200,282,190,msg,()=>ReplyTo("bargain",msg));}
                    B(0,337,590,"选择我的物品",()=>{choosing=true;give="";amount="1";offerPage=0;},d.Want==0);}
                B(0,397,286,mine?"婉拒":"撤回",()=>ReplyTo("reject"));
                B(304,397,286,d.Gift?sender?"已送出":"领取":"同意交易",mine&&(d.Gift||d.Want>0)?(Action)(()=>{if(CanConfirm(d))ReplyTo("confirm");}):null,true);return;}
            var peer=members.FirstOrDefault(m=>m.Id==target&&Near(m));
            if(peer==null&&d==null){Heading(x,y+28,590,"选择附近的船长   /   40 m");if(members.Length==0)Heading(x,y+173,590,"附近暂无其他船只");int index=0;
                int end=Math.Max(0,(members.Length-1)/3);tradePeers=Mathf.Clamp(tradePeers,0,end);
                if(end>0){B(0,386,110,"上一页",tradePeers>0?(Action)(()=>tradePeers--):null);Heading(x+120,y+386,350,(tradePeers+1)+" / "+(end+1));B(480,386,110,"下一页",tradePeers<end?(Action)(()=>tradePeers++):null);}
                foreach(var m in members.Skip(tradePeers*3).Take(3)){float t=87+index++*95;Fill(new Rect(x,y+t,590,79),deep,9);Heading(x+9,y+t+8,250,ShortName(m.Name,13));Text(new Rect(x+9,y+t+40,250,29),!m.Online?"离线":m.State==null?"载入中":Meters(DistanceTo(here,m.State)),14,foam);
                    void Pick(bool gift){target=m.Id;gifting=gift;offerPage=0;give="";amount="1";}
                    B(263,t+20,145,"赠与",Near(m)?(Action)(()=>Pick(true)):null);B(423,t+20,149,"发起交易",Near(m)?(Action)(()=>Pick(false)):null,true);}
                return;}
            B(0,3,110,"返回",()=>{target=null;choosing=false;});Heading(x+118,y+3,354,d!=null?"选择回报价":(gifting?"送给 ":SeaLanguage.English?"With ":"与 ")+peer.Name+(gifting?"":" 交易"));
            var items=Stock().Where(kv=>d==null||kv.Key!=(d.A==hello.Player?d.ForItem:d.Item)).OrderBy(kv=>Label(kv.Key)).ToList();int last=Math.Max(0,(items.Count-1)/8);offerPage=Math.Min(offerPage,last);int j=0;
            foreach(var pair in items.Skip(offerPage*8).Take(8)){
                string id=pair.Key;float left=x+(j%2)*300,top=y+56+(j/2)*60;j++;var box=new Rect(left,top,290,53);
                ui.Block(box,give==id?brass:bay,8,()=>{give=id;amount="1";});ItemIcon(left+10,top+5,42,id);
                Text(new Rect(left+56,top,221,53),Label(id)+"   × "+pair.Value,16,give==id?ink:paper);}
            if(items.Count==0)Heading(x,y+132,590,"暂无可用物资");
            B(0,302,108,"上一页",offerPage>0?(Action)(()=>offerPage--):null);B(482,302,108,"下一页",offerPage<last?(Action)(()=>offerPage++):null);
            Heading(x+117,y+302,356,(offerPage+1)+" / "+(last+1));
            Heading(x,y+388,88,"数量");void Step(int offset){int.TryParse(amount,out int n);int available=items.FirstOrDefault(kv=>kv.Key==give).Value;amount=Mathf.Clamp(n+offset,1,available>0?Math.Min(available,99):99).ToString();}
            B(94,388,43,"−",()=>Step(-1));ui.Input("Amount",new Rect(x+145,y+388,84,38),amount,2,false,v=>amount=v);B(237,388,43,"+",()=>Step(1));
            B(300,388,290,d!=null?"发送回报价":gifting?"送出礼物":"发送交易卡",()=>{
                if(!int.TryParse(amount,out int n)||n<1||n>99||!items.Any(v=>v.Key==give&&v.Value>=n)){toast="请选择物品和有效数量";return;}
                Send(new Request{Op=d!=null?"counter":gifting?"gift":"propose",Target=peer?.Id,Item=give,Quantity=n,Id=d?.Id,Revision=d?.Revision??0});choosing=false;target=null;
            },true);
        }
    }
}
