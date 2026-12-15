using System;
using System.IO;
using System.Net;
using System.Linq;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;
using I2.Loc;
using HarmonyLib;
namespace FlotsamCoop {
    public sealed partial class Coop {
        sealed class Reach {public int Ms,Online,Limit;public string Reason;}
        sealed class Row {public Bookmark Server;public Task<Reach> Ping;public Reach Status;}
        readonly List<Row> directory=new List<Row>();
        static readonly SemaphoreSlim checks=new SemaphoreSlim(4);
        int roomPage,rosterPage,chatPeers,tradePeers;string editing,removeRoom,adjusting;
        bool form;float refreshAt;
        void LoadPrefs(){rooms=new RoomSettings(dataPath);if(Worker)return;
            try{nick=rooms.LoadName();ReadDirectory();}catch(Exception){toast="本机记录读取失败";}}
        void SavePrefs(){if(Worker)return;try{rooms.SaveName(nick);
            if(host!=null){File.WriteAllText(Path.Combine(dataPath,"lan.dat"),SecretStore.Protect(password));return;}
            if(ServerAddress.TryParse(address,out var ep,out _)){rooms.Update(editing,ep,nick,password);ReadDirectory();editing=null;}
        }catch(Exception){toast="无法保存本机记录";}}
        void ReadDirectory(){directory.Clear();directory.AddRange(rooms.Load().Select(b=>new Row{Server=b}));roomPage=0;form=directory.Count==0;}
        void OpenLobby(bool local){hosting=local;reveal=false;removeRoom=editing=null;address="";password="";portText=Wire.DefaultPort.ToString();
            if(local){try{string file=Path.Combine(dataPath,"lan.dat"),key=Path.Combine(root,"Server-Windows","world","room.key");if(File.Exists(key))password=File.ReadAllText(key).Trim();else if(File.Exists(file))password=SecretStore.Read(File.ReadAllText(file));}catch{}if(password.Length==0)password=Wire.RoomCode();}
            else{form=directory.Count==0;RefreshRows();}
        }
        void FillRoom(Bookmark b,bool join){
            address=b.Address;editing=b.Address;nick=b.Name;password="";reveal=false;removeRoom=null;
            try{password=b.Password;}catch{toast="请重新输入口令";join=false;}
            form=!join;if(join)Connect(false);
        }
        void SaveEdit(){if(!ServerAddress.TryParse(address,out var ep,out var error)){toast=error;return;}
            if(string.IsNullOrWhiteSpace(nick)||password.Length<8||password.Trim()!=password){toast="请填写昵称和至少 8 位口令";return;}
            try{rooms.Update(editing,ep,nick.Trim(),password);ReadDirectory();OpenLobby(false);toast="已保存";}catch{toast="保存失败";}}
        void RemoveBookmark(Bookmark b){
            if(removeRoom!=b.Address){removeRoom=b.Address;return;}
            try{rooms.Update(b.Address,null,null,null);ReadDirectory();OpenLobby(false);toast="已移除记录";}catch{toast="移除失败";}}
        async Task<Reach> Measure(Bookmark b){
            if(!ServerAddress.TryParse(b.Address,out var ep,out _))return new Reach{Reason="地址无效"};
            // A cold TLS handshake can time out once. Keep the row pending until a fresh socket confirms the failure.
            for(int attempt=0;attempt<2;attempt++){
                if(attempt>0)await Task.Delay(280).ConfigureAwait(false);
                await checks.WaitAsync().ConfigureAwait(false);
                try{
                    using(var conn=new Link()){
                        conn.Open(ep,rooms.KnownPin(ep),attempt==0?3500:5500);
                        var sw=Stopwatch.StartNew();var r=conn.Ask(new Request{Op="ping"});
                        if(r.Notice!="pong")return new Reach{Reason=r.Error??"服务未就绪"};
                        if(r.Capacity>0&&r.Count>=r.Capacity)return new Reach{Reason="服务器已满"};
                        return new Reach{Ms=Math.Max(1,(int)sw.ElapsedMilliseconds),Online=r.Count,Limit=r.Capacity};
                    }
                }catch(InvalidDataException){return new Reach{Reason="检查连接记录"};}
                catch(System.Security.Authentication.AuthenticationException ex)when(ex.Message.Contains("身份已更改")){return new Reach{Reason="身份已更改"};}
                catch(Exception ex)when(ex is IOException||ex is System.Net.Sockets.SocketException||ex is TimeoutException||ex is System.Security.Authentication.AuthenticationException){ }
                catch{return new Reach{Reason="无法连接"};}
                finally{checks.Release();}
            }
            return new Reach{Reason="无法连接"};
        }
        void RefreshRows(){refreshAt=Time.realtimeSinceStartup+15;
            foreach(var r in directory)if(r.Ping==null){r.Status=null;r.Ping=Task.Run(()=>Measure(r.Server));}}
        void UpdateDirectory(float now){
            if(!shown||connecting!=null)return;
            if(link!=null)return;
            if(hosting||form)return;
            foreach(var row in directory)if(row.Ping!=null&&row.Ping.IsCompleted){row.Status=row.Ping.IsFaulted?new Reach{Reason="无法连接"}:row.Ping.Result;row.Ping=null;}
            if(now>=refreshAt)RefreshRows();
        }
        void ClearRoomUi(){adjusting=null;rosterPage=chatPeers=tradePeers=0;chatBusy=false;messages.Clear();unread=chatPage=0;whisper=null;chatText="";lastDeal=null;dealOpen=false;editing=null;form=directory.Count==0;refreshAt=0;}
        void ApplyAdjustment(StockChange change){
            if(change==null||saving||change.Id==adjusting||staged!=null||pending.Count!=0||status.Deal!=null||!ready)return;
            adjusting=change.Id;
            void Reject(string reason){Post(new Request{Op="adjustFailed",Adjustment=change.Id,AdjustmentError=reason});toast=reason;}
            var prop=Prop(change.Item);int count=Math.Abs(change.Quantity);
            if(!prop||prop.IsSuperItem||count<1||count>99){Reject("物品不可用");return;}
            if(change.Quantity>0){
                int space=Community.PlayerCommunity.Storages.Where(st=>st&&st.Buildable&&st.Buildable.BuildPhase==BuildPhase.Finished).Sum(st=>Math.Max(0,st.ReturnAvailableCapacity(prop)));
                if(space<count){Reject("仓位不足");return;}
                for(int i=0;i<count;i++)if(!Community.PlayerCommunity.SpawnItemToAvailableStorage(prop))throw new IOException("仓位变化，调整已回滚");
            }else{
                var items=Available().Where(i=>i.Properties==prop).Take(count).ToArray();
                if(items.Length<count){Reject("可用库存不足");return;}
                if(items.Any(i=>!i.TakeFromInventory()))throw new IOException("库存变化，调整已回滚");
            }
            var snap=Snapshot("save");snap.Adjustment=change.Id;SubmitSave(snap,()=>{toast="仓库调整   "+Label(change.Item)+"  "+change.Quantity.ToString("+0;-0");tipItem=change.Item;});
        }
        static void Chinese(){
            if(!Settings.IsInitialized||Settings.Instance.GameplayPlayerData==null)return;
            var languages=LocalizationManager.GetAllLanguages();int idx=languages.FindIndex(l=>l=="简体中文"||l.Equals("Chinese (Simplified)",StringComparison.OrdinalIgnoreCase));
            if(idx<0)return;Settings.Instance.GameplayPlayerData.SelectedLanguageIndex=idx;
            if(LocalizationManager.CurrentLanguage!=languages[idx])LocalizationManager.CurrentLanguage=languages[idx];
        }
        void EnableChinese(Harmony h){
            if(Worker||!File.Exists(Path.Combine(dataPath,"chinese.enabled")))return;
            try{h.Patch(AccessTools.Method(typeof(Settings),"i_Apply"),prefix:new HarmonyMethod(AccessTools.Method(typeof(Coop),nameof(Chinese))));
                Settings.InvokeOnInitialized(Chinese);Logger.LogInfo("SHARED_SEA_LANGUAGE enabled");}catch(Exception e){Logger.LogWarning(e.Message);}
        }
    }
}
