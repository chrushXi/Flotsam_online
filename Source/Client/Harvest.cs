using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using UnityEngine;
using System.Reflection;

namespace FlotsamCoop
{
    internal sealed class Harvest
    {
        static readonly FieldInfo Loose=AccessTools.Field(typeof(PointOfInterestSpawner),"_flotsamSpawners"),
            Composite=AccessTools.Field(typeof(PointOfInterestSpawner),"_compositedFlotsamSpawners"),
            Contents=AccessTools.Field(typeof(FlotsamSpawner),"_compositionInventory");
        // A remote pickup can empty a composition before Unity retires its spawner.
        internal static bool HasStock(PointOfInterestSpawner poi){
            bool AnyStock(FieldInfo field){
                if(!(field.GetValue(poi) is FlotsamSpawnerGroup group)||group.Spawners==null)return false;
                foreach(var sp in group.Spawners)
                    if(Contents.GetValue(sp) is CompositionInventory inventory&&!inventory.IsEmpty)return true;
                return false;
            }
            return AnyStock(Loose)||AnyStock(Composite);
        }
        readonly Dictionary<Item,string> indexed=new Dictionary<Item,string>();
        readonly Dictionary<LandmarkRescueable,string> survivors=new Dictionary<LandmarkRescueable,string>();
        readonly HashSet<string> reserved=new HashSet<string>();
        // InventorySlot.TakeItem cancels the local reservation before raising OnItemTaken.
        // Keep the network lock until the outermost TakeItem has returned and the save commits.
        readonly Dictionary<Item,int> taking=new Dictionary<Item,int>();
        Coop owner;bool applying;
#if SEA_TEST
        internal int IndexedCount=>indexed.Count;
        internal string TestGather(){
            foreach(var pair in indexed.OrderBy(x=>x.Value,StringComparer.Ordinal).ToArray()){
                if(!pair.Key.Inventory||pair.Key.IsReserved||owner.Gone(pair.Value)||!pair.Key.Reserve())continue;
                var item=pair.Key.Inventory.TakeItem(pair.Key);
                if(item==null)return "reservation denied "+pair.Value;
                if(!Community.PlayerCommunity.SpawnItemToAvailableStorage(item.Properties))throw new InvalidOperationException("probe storage full");
                return "gathered "+pair.Value;
            }return "no reachable resource";
        }
#endif
        // Only hand off the original game's active salvage markers, not map waypoints.
        // Persistent indices are valid while TryGetWorldPersistentData owns the snapshot.
        public Dictionary<string,int[]> Orders(){
            var orders=new Dictionary<string,int[]>();
            foreach(var marker in Community.PlayerCommunity.Markers){
                if(!marker||marker.ManuallyRemoved||marker.PersistentIndex<0||marker.Project==null||marker.Project.AssignmentLimit==0||marker.SalvageableItemsInRadius==null)continue;
                foreach(var item in marker.SalvageableItemsInRadius){
                    if(item==null||item.PersistentIndex<0||item.IsReserved||item.Project!=null||!item.IsSalvageAble||!item.Inventory||item.IsQuestItem||!item.Properties||item.Properties.IsSuperItem)continue;
                    if(!marker.ReturnIsItemFilterToggled(item.Properties)||!indexed.TryGetValue(item,out var key)||!key.StartsWith("p/",StringComparison.Ordinal)||owner.Gone(key))continue;
                    orders[key]=new[]{marker.PersistentIndex,item.PersistentIndex};
                    if(orders.Count==512)return orders;
                }
            }
            return orders.Count==0?null:orders;
        }
        public void Reset(Coop game){owner=game;indexed.Clear();survivors.Clear();reserved.Clear();taking.Clear();}
        static string Key(string kind,int tile,Vector2 p)=>kind+"/"+tile+"/"+Mathf.RoundToInt(p.x*100)+"/"+Mathf.RoundToInt(p.y*100);
        // The remaining stack size identifies each unit even if Unity re-creates all pickup objects.
        void Index(string site,List<Item> items)
        {
            foreach(var group in items.Where(i=>i!=null&&i.Properties).GroupBy(i=>i.Properties.name)){
                var pool=site+"/"+group.Key;var list=group.ToList();var occupied=new HashSet<string>();
                foreach(var item in list)if(indexed.TryGetValue(item,out var old))occupied.Add(old);
                int num=0;
                foreach(var item in list){if(indexed.ContainsKey(item))continue;
                    string key;do{key=pool+"/"+num++;}while(occupied.Contains(key)||owner.Applied(key));
                    indexed[item]=key;occupied.Add(key);
                }
            }
        }
        public void Scan()
        {
            var present=new HashSet<Item>();var compositions=new Dictionary<Item,CompositionInventory>();
            survivors.Clear();
            foreach(var tile in GameManager.WorldManager.World.Tiles){
                foreach(var poi in tile.PointsOfInterest){if(poi.State!=ISpawnerState.Interactable)continue;
                    var items=new List<Item>();foreach(var field in new[]{Loose,Composite}){
                        var group=field.GetValue(poi) as FlotsamSpawnerGroup;if(group?.Spawners==null)continue;
                        foreach(var sp in group.Spawners){var contents=Contents.GetValue(sp) as CompositionInventory;if(contents==null)continue;
                            foreach(var item in contents.ReturnAllItems()){items.Add(item);present.Add(item);compositions[item]=contents;}}
                    }Index(Key("p",tile.Index,poi.TilePosition),items);
                }
                foreach(var site in tile.Landmarks){if(!site.LandmarkBehaviour||!site.LandmarkBehaviour.Landmark)continue;
                    var island=site.LandmarkBehaviour.Landmark;var siteId=Key("i",tile.Index,site.TilePosition);int n=0;
                    foreach(var target in island.GetComponentsInChildren<LandmarkInteractableWithComposition>(true)){
                        n++;if(!target.Inventory)continue;var items=target.Inventory.ReturnAllItems(SubInventoryType.Composition);if(items==null)continue;
                        Index(siteId+"/"+n,items);foreach(var i in items)present.Add(i);
                    }
                    n=0;foreach(var npc in island.GetComponentsInChildren<LandmarkRescueable>(true)){
                        var id=siteId+"/r/"+n++;survivors[npc]=id;
                        if(owner.Gone(id)&&!npc.IsRescued&&!reserved.Contains(id)){
                            AccessTools.PropertySetter(typeof(LandmarkRescueable),"IsRescued").Invoke(npc,new object[]{true});
                            if(npc.Actor&&npc.Actor.gameObject.activeSelf)npc.Actor.gameObject.SetActive(false);
                        }
                    }
                }
            }
            applying=true;try{
                foreach(var e in indexed.ToArray()){
                    var item=e.Key;var id=e.Value;
                    if(taking.ContainsKey(item))continue;
                    if(!present.Contains(item)){indexed.Remove(item);if(reserved.Remove(id))owner.Release(id);continue;}
                    if(owner.Gone(id)&&!owner.Applied(id)&&!item.IsReserved){
                        if(compositions.TryGetValue(item,out var comp))comp.TakeItem(item);else if(item.Inventory)item.Inventory.TakeItem(item);else continue;
                        owner.MarkApplied(id);indexed.Remove(item);
                    }
                }
            }finally{applying=false;}
        }
        public bool Hold(Item item,out string key){key=null;if(applying||!Coop.Playing)return true;
            if(!indexed.TryGetValue(item,out key)){
                if(item.Inventory is FlotsamInventory||item.SubInventory==SubInventoryType.Composition&&item.Inventory&&item.Inventory.GetComponentInParent<Landmark>()){
                    Scan();if(!indexed.TryGetValue(item,out key))return !(item.Inventory is FlotsamInventory f&&f.GetComponent<Flotsam>()?.IsPointOfInterest==true);
                }else return true;
            }
            if(owner.Gone(key))return false;if(reserved.Contains(key))return true;
            if(!owner.Reserve(key))return false;reserved.Add(key);return true;}
        public bool BeginTake(Item item,out string key){
            key=null;if(item==null||applying)return true;
            if(!Hold(item,out var held))return false;
            if(held!=null){if(!owner.Confirmed(held))return false;key=held;taking.TryGetValue(item,out var depth);taking[item]=depth+1;}
            return true;
        }
        // Delay only this assignment until the server grants the pickup. Never stall Unity or take a disputed item.
        public IEnumerator WaitForPickup(ItemToHaul job,IEnumerator original){
            var item=job.Item;
            if(!Hold(item,out var key)){RemoveJob(job);yield break;}
            if(key!=null){
                while(Coop.Playing&&reserved.Contains(key)&&!owner.Confirmed(key)&&!owner.Gone(key)&&job.HasValidProject())yield return null;
                if(!Coop.Playing||!job.HasValidProject())yield break;
                if(!reserved.Contains(key)||!owner.Confirmed(key)){RemoveJob(job);yield break;}
            }
            yield return original;
        }
        static void RemoveJob(ItemToHaul job){
            var assignment=AccessTools.Field(typeof(ItemToHaul),"_projectAssignment").GetValue(job) as ProjectAssignment;
            if(assignment!=null&&job.State==ItemToHaul.HaulState.Pickup)assignment.RemoveItemToHaul(job);
        }
        public void Cancel(Item item){
            if(item!=null&&!taking.ContainsKey(item)&&indexed.TryGetValue(item,out var key)&&reserved.Remove(key))owner.Release(key);
        }
        public void Denied(string key){
            if(!reserved.Remove(key))return;
            foreach(var pair in indexed)if(pair.Value==key){if(pair.Key.IsReserved)pair.Key.CancelReservation();break;}
        }
        public void Done(Item item,string key,Item result){
            if(key==null||!taking.TryGetValue(item,out var depth))return;
            if(depth>1){taking[item]=depth-1;return;}
            taking.Remove(item);
            if(result!=null){indexed.Remove(item);reserved.Remove(key);owner.Collected(key,result);owner.MarkApplied(key);}
            else if(!item.IsReserved)Cancel(item);
        }
        public bool Rescue(LandmarkRescueable npc,out string key){key=null;if(!Coop.Playing||npc.IsRescued)return true;
            if(!survivors.TryGetValue(npc,out key)){Scan();if(!survivors.TryGetValue(npc,out key))return true;}
            if(reserved.Contains(key))return true;if(!owner.Reserve(key))return false;reserved.Add(key);return true;}
        public void EndRescue(string key,bool success){if(key==null)return;reserved.Remove(key);if(success)owner.Collected(key);else owner.Release(key);}
    }
    public sealed partial class Coop
    {
        readonly HashSet<string> applied=new HashSet<string>();
        internal bool Applied(string k)=>applied.Contains(k);
        internal void MarkApplied(string k)=>applied.Add(k);
        sealed class ExtraData { public Dictionary<int,TileGrowth> Expansion; public float PlayTime;public string Ids;public string[] Applied;public Dictionary<string,int[]> Gather; }
        static void Hooks(Harmony h)
        {
            void Add(Type t,string name,string pre=null,string post=null,Type[] args=null){
                var m=AccessTools.Method(t,name,args)??throw new MissingMethodException(t.FullName,name);
                HarmonyMethod Handler(string n)=>n==null?null:new HarmonyMethod(AccessTools.Method(typeof(Coop),n));
                h.Patch(m,Handler(pre),Handler(post),null,post==nameof(AfterTake)?Handler(nameof(TakeFailed)):null,null);
            }
            Add(typeof(WorldPersistentData),"Restore",nameof(BeforeRestore));
            Add(typeof(FlotsamInputManager),"GetCameraZoom",nameof(ChartWheel));
            Add(typeof(TileProperties),"get_GameMode",nameof(OnlineClassic));
            Add(typeof(PlayerRun),"Save",nameof(LocalSave),null,new[]{typeof(PajamaLlama.Persistence.SaveInfo)});
            Add(typeof(PlayerRun),"OnAutosave",nameof(AutoSave));Add(typeof(PlayerRun),"End",nameof(EndRun));Add(typeof(StoryManager),"EndGame",nameof(EndGame));
            Add(typeof(GameSpeedManager),"SetGameSpeedAndTimeScale",nameof(AllowSpeed));Add(typeof(TimeManager),"CanApplySleepSpeed",nameof(Sleep));
            Add(typeof(WorldManager),"ReturnTileGenerationSeed",nameof(TileSeed));Add(typeof(World),"GetNextWorldTile",nameof(BeforeTile),nameof(AfterTile));
            Add(typeof(ItemToHaul),"IncrementStateCoroutine",null,nameof(WrapPickup));
            Add(typeof(Item),"Reserve",nameof(ReserveItem),nameof(AfterReserve));Add(typeof(Item),"CancelReservation",null,nameof(CancelItem));
            Add(typeof(FlotsamInventory),"TakeItem",nameof(BeforeTake),nameof(AfterTake));Add(typeof(Inventory),"TakeItem",nameof(BeforeTake),nameof(AfterTake));
            Add(typeof(LandmarkRescueable),"Rescue",nameof(BeforeRescue),nameof(AfterRescue));Add(typeof(LandmarkRescueable),"IsRescuedCoroutine",null,nameof(WrapRescue));
        }
        static void WrapPickup(ItemToHaul __instance,ref IEnumerator __result){
            if(Playing&&__instance.State==ItemToHaul.HaulState.Pickup&&__instance.Item!=null)__result=Instance.harvest.WaitForPickup(__instance,__result);
        }
        static bool ReserveItem(Item __instance)=>!Playing||__instance.IsReserved||Instance.harvest.Hold(__instance,out _);
        static void AfterReserve(Item __instance,bool __result){if(Playing&&!__result&&!__instance.IsReserved)Instance.harvest.Cancel(__instance);}
        static void CancelItem(Item __instance,bool __result){if(Playing&&__result)Instance.harvest.Cancel(__instance);}
        static bool BeforeTake(Item __0,out string __state){__state=null;return !Playing||Instance.harvest.BeginTake(__0,out __state);}
        static void AfterTake(Item __0,Item __result,string __state){if(Playing&&__state!=null)Instance.harvest.Done(__0,__state,__result);}
        static void TakeFailed(Item __0,string __state,Exception __exception){if(__exception!=null&&Playing&&__state!=null)Instance.harvest.Done(__0,__state,null);}
        static bool BeforeRescue(LandmarkRescueable __instance,out string __state){__state=null;return !Playing||Instance.harvest.Rescue(__instance,out __state);}
        static void AfterRescue(LandmarkRescueable __instance,string __state){if(Playing&&__state!=null)Instance.harvest.EndRescue(__state,__instance.IsRescued);}
        static void WrapRescue(LandmarkRescueable __instance,ref IEnumerator __result){if(Playing)__result=Guard(__instance,__result);}
        static IEnumerator Guard(LandmarkRescueable npc,IEnumerator routine){if(!Instance.harvest.Rescue(npc,out string key))yield break;
            try{
                if(key!=null){while(Playing&&Instance.claimVersions.ContainsKey(key)&&!Instance.Confirmed(key)&&!Instance.Gone(key))yield return null;
                    if(!Playing||!Instance.Confirmed(key))yield break;}
                while(routine.MoveNext())yield return routine.Current;}finally{if(Playing)Instance.harvest.EndRescue(key,npc.IsRescued);}}
    }
}
