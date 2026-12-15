using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using UnityEngine;
using M4.Session;

namespace FlotsamCoop
{
    public sealed partial class Coop
    {
        bool reveal,hosting,shown;
        string address="",portText=Wire.DefaultPort.ToString(),password="",nick="",staged,target,give="",amount="1";
        string connectedServer;
        RoomSettings rooms;
        static IEnumerable<Item> Available()=>Community.PlayerCommunity.Inventory.GetAllItems(SubInventoryType.Storage).Where(i=>i!=null&&i.Properties&&!i.IsQuestItem&&!i.Properties.IsSuperItem&&i.MoveToInventory==null&&i.IsAvailable());
        internal static Dictionary<string,int> Stock()=>Available().GroupBy(i=>i.Properties.name).ToDictionary(g=>g.Key,g=>g.Count());
        static readonly Dictionary<string,ItemProperties> catalog=new Dictionary<string,ItemProperties>();
        static ItemProperties Prop(string k){
            if(string.IsNullOrEmpty(k))return null;
            if(catalog.TryGetValue(k,out var cached)&&cached)return cached;
            var found=Resources.FindObjectsOfTypeAll<ItemProperties>().FirstOrDefault(p=>p&&p.Id>=0&&p.name==k);
            if(found)catalog[k]=found;return found;
        }
        bool CanConfirm(Trade d){
            bool giver=d.A==hello.Player;string source=giver?d.Item:d.ForItem;int minus=giver?d.Quantity:d.Want;
            int plus=giver?d.Want:d.Quantity;var dest=Prop(giver?d.ForItem:d.Item);
            if(pending.Count!=0||Available().Count(i=>i.Properties.name==source)<minus){toast="可用库存不足或仍有未结算打捞";return false;}
            if(plus==0)return true;
            if(!dest||dest.IsSuperItem){toast="无法识别交易物品";return false;}
            int room=Community.PlayerCommunity.Storages.Where(st=>st&&st.Buildable&&st.Buildable.BuildPhase==BuildPhase.Finished).Sum(st=>Math.Max(0,st.ReturnAvailableCapacity(dest)));
            if(room<plus){toast="收货仓位不足，至少需要 "+plus+" 个空位";return false;}
            return true;
        }
        static string Label(string k){if(string.IsNullOrEmpty(k))return SeaLanguage.Get("无");var p=Prop(k);if(!p)return k;
            var localized=I2.Loc.LocalizationManager.GetTranslation(p.LocalizedNameTerm,overrideLanguage:SeaLanguage.English?"English":"简体中文");
            if(!string.IsNullOrEmpty(localized))return localized;
            if(fallbackNames.TryGetValue(k,out var pair))return pair[SeaLanguage.English?1:0];return p.LocalizedName??k;}
        static readonly Dictionary<string,string[]> fallbackNames=new Dictionary<string,string[]>{
            ["QuestItem_LighthouseBeacon"] = new[]{"灯塔信标","Lighthouse Beacon"},
            ["Citrus"] = new[]{"柑橘","Citrus"},
            ["DEPRECATED_Grilled_Seaweed_Nibblers"] = new[]{"海藻烤啃咬鱼","Grilled Seaweed Nibblers"},
            ["QuestItem_Shiny"] = new[]{"闪亮物件","Shiny Object"},
            ["RawFish"] = new[]{"生鱼","Raw Fish"},
            ["Goods_Space"] = new[]{"太空垃圾","Space Junk"},
            ["QuestItem_Dully"] = new[]{"黯淡物件","Dull Object"},
            ["QuestItem_EnergyCharge"] = new[]{"能量","Energy Charge"},
            ["Chemicals"] = new[]{"化学品","Chemicals"},
            ["WoodGeneratorEngine"] = new[]{"燃木发电机引擎","Wood Generator Engine"},
            ["QuestItem_HouseKey"] = new[]{"房屋钥匙","House Key"},
            ["DEPRECATED_FishStick_Nibbler"] = new[]{"干啃咬鱼","Dried Nibbler"},
            ["Nibbler Filet"] = new[]{"啃咬鱼片","Nibbler Filet"},
            ["Plastic Sheet"] = new[]{"塑料板","Plastic Sheet"},
        };
        void HandleTrade(Reply r)
        {
            var deal=r.Deal;if(deal==null){if(staged!=null&&r.Notice!="交易成功 "+staged)throw new IOException("交易未完成，需重新加载");staged=null;return;}
            if(deal.Phase!="stage"||staged!=null)return;
            staged=deal.Id;ApplySpeed(0);bool from=deal.A==hello.Player;
            string outgoing=from?deal.Item:deal.ForItem,incoming=from?deal.ForItem:deal.Item;int minus=from?deal.Quantity:deal.Want,plus=from?deal.Want:deal.Quantity;
            if(pending.Count!=0)throw new IOException("打捞尚未结算，已取消交易");
            var items=Available().Where(i=>i.Properties.name==outgoing).Take(minus).ToList();
            if(items.Count!=minus||items.Any(i=>!i.TakeFromInventory()))throw new IOException("物品已被占用，已取消交易");
            for(int i=0;i<plus;i++){
                var prop=Prop(incoming);if(!prop||!Community.PlayerCommunity.Inventory.FitsItem(prop)||!Community.PlayerCommunity.SpawnItemToAvailableStorage(prop))throw new IOException("缺少可用仓位，已取消交易");}
            var snapshot=Snapshot("stage");snapshot.Id=deal.Id;Post(snapshot);ItemNotice("等待双方仓库确认",plus>0?incoming:outgoing,plus>0?plus:minus);
        }
        void Send(Request q){
            string group=q.Op=="speed"||q.Op=="chat"?q.Op:"trade";
            if(channel==null||exitMessage!=null||!sends.Add(group))return;
            Post(q,r=>{
            sends.Remove(group);
            if(r.Error!=null){toast=r.Error;return;}
            if(q.Op=="gift"||q.Op=="propose"||q.Op=="counter")ItemNotice(q.Op=="gift"?"礼物已送出":q.Op=="counter"?"已发送回报价":"交易卡已发送",q.Item,q.Quantity);
            else if(q.Op=="confirm"&&status?.Deal!=null){var d=status.Deal;bool from=d.A==hello.Player;ItemNotice("正在确认",from?d.ForItem:d.Item,from?d.Want:d.Quantity);}
            else toast=r.Notice??"请求已发送";
        });}
    }
}
