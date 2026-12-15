using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;
using Microsoft.Win32;

[assembly: AssemblyTitle("同一片海 · 浮游世界联机安装器")]
[assembly: AssemblyVersion("0.4.4.0")]
[assembly: AssemblyProduct("Flotsam Shared Sea")]
namespace SeaSetup {
    public sealed class Entry { public string path {get;set;} public string sha {get;set;} }
    enum State { Missing, Unsupported, Clean, Ready, Repair, Conflict, Upgrade }
    sealed class Package {
        internal const string Client=@"BepInEx\plugins\SharedSea\FlotsamCoop.dll",Host=@"FlotsamMultiplayer\Server-Windows\FlotsamServer.exe",Manifest=@"BepInEx\config\SharedSea\install.json",Managed=@"Flotsam_Data\Managed\Assembly-CSharp.dll";
        static readonly JavaScriptSerializer Json=new JavaScriptSerializer();
        static readonly StringComparer Eq=StringComparer.OrdinalIgnoreCase;
        static readonly Assembly App=Assembly.GetExecutingAssembly();
        static readonly Entry[] Entries=ReadList();
        static Entry[] ReadList(){using(var s=new StreamReader(App.GetManifestResourceStream("sea.manifest")))return Json.Deserialize<Entry[]>(s.ReadToEnd());}
        internal static string Hash(string path){using(var f=File.OpenRead(path))using(var h=SHA256.Create())return BitConverter.ToString(h.ComputeHash(f)).Replace("-","");}
        internal static bool Game(string dir)=>!string.IsNullOrWhiteSpace(dir)&&File.Exists(Path.Combine(dir,"Flotsam.exe"))&&File.Exists(Path.Combine(dir,Managed));
        internal static string Locate(){
            var candidates=new List<string>();var folder=new DirectoryInfo(AppDomain.CurrentDomain.BaseDirectory);
            for(int i=0;i<3&&folder!=null;i++,folder=folder.Parent)candidates.Add(folder.FullName);
            try{candidates.Add((string)Registry.GetValue(@"HKEY_CURRENT_USER\Software\FlotsamSharedSea","Game",null));}catch{}
            var shared=Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
            var library=Path.Combine(shared,@"Epic\EpicGamesLauncher\Data\Manifests");
            try{if(Directory.Exists(library))foreach(string item in Directory.EnumerateFiles(library,"*.item"))try{
                var data=Json.Deserialize<Dictionary<string,object>>(File.ReadAllText(item));
                if(data.TryGetValue("InstallLocation",out var p)&&p is string loc)candidates.Add(loc);
            }catch{}}catch{}
            try{var file=Path.Combine(shared,@"Epic\UnrealEngineLauncher\LauncherInstalled.dat");
                var data=Json.Deserialize<Dictionary<string,object>>(File.ReadAllText(file));
                foreach(Dictionary<string,object> item in (System.Collections.IEnumerable)data["InstallationList"])candidates.Add((string)item["InstallLocation"]);
            }catch{}
            foreach(var drive in DriveInfo.GetDrives().Where(x=>x.DriveType==DriveType.Fixed))foreach(var rel in new[]{@"Epic Games\Flotsam",@"Program Files\Epic Games\Flotsam",@"Games\Flotsam",@"Games\Epic Games\Flotsam",@"SteamLibrary\steamapps\common\Flotsam",@"Program Files (x86)\Steam\steamapps\common\Flotsam"})candidates.Add(Path.Combine(drive.Name,rel));
            return candidates.Where(Game).Distinct(Eq).FirstOrDefault();
        }
        internal string Root,Detail,Backup;
        internal State Status;
        internal bool Tracked;
        readonly Dictionary<string,string> owned=new Dictionary<string,string>(Eq),actual=new Dictionary<string,string>(Eq);
        bool brokenManifest;
        string Target(string rel){
            var p=Path.GetFullPath(Path.Combine(Root,rel));
            if(!p.StartsWith(Root+"\\",StringComparison.OrdinalIgnoreCase))throw new IOException("文件路径超出游戏目录");
            for(var d=p;d!=null&&!Eq.Equals(d,Root);d=Path.GetDirectoryName(d)){
                try{if((File.GetAttributes(d)&FileAttributes.ReparsePoint)!=0)throw new IOException("检测到链接路径，未修改 "+d);}catch(FileNotFoundException){}catch(DirectoryNotFoundException){}
            }
            return p;
        }
        internal Package(string root){
            if(!Game(root)){Status=State.Missing;Detail="请选择包含 Flotsam.exe 的游戏目录。";return;}
            Root=Path.GetFullPath(root).TrimEnd('\\');string record=Target(Manifest);
            var known=new HashSet<string>(Entries.Select(e=>e.path),Eq);
            if(File.Exists(record))try{
                var list=Json.Deserialize<Entry[]>(File.ReadAllText(record));
                foreach(var item in list){if(item==null||item.path==null||!known.Contains(item.path)||item.sha==null||item.sha.Length!=64||!item.sha.All(Uri.IsHexDigit))throw new InvalidDataException();owned.Add(item.path,item.sha);}
                if(list.Length==0)brokenManifest=true;
            }catch{brokenManifest=true;owned.Clear();}
            Tracked=owned.Count>0;
            int issues=0;string conflict=null;
            foreach(var e in Entries){
                var p=Target(e.path);string found=File.Exists(p)?Hash(p):null;actual.Add(e.path,found);
                // The 0.2.1/0.2.2 installer left a pre-staged, identical local server untracked.
                if(e.path==Host&&found=="4248CBEA0545D3CA90FEA6BE156C374DFD9B977997A131D4FD087833CE583D2E"&&!owned.ContainsKey(Host))owned.Add(Host,found);
                if(found!=e.sha){issues++;if(found!=null&&!owned.ContainsKey(e.path))conflict=e.path;}
            }
            if(actual[Client]!=null&&owned.ContainsKey(Client)){
                try{
                    var installed=AssemblyName.GetAssemblyName(Target(Client));var bundled=App.GetName().Version;
                    if(installed.Name=="FlotsamCoop"&&installed.Version>bundled){Status=State.Conflict;Detail="已安装更新的插件，不能降级。";return;}
                    if(installed.Name=="FlotsamCoop"&&installed.Version<bundled&&conflict==null){
                        Status=State.Upgrade;Detail=installed.Version.ToString(3)+"  →  "+bundled.ToString(3)+"     保留身份、设置与存档。";return;
                    }
                }catch(BadImageFormatException){}catch(FileLoadException){}
            }
            if(conflict!=null){Status=State.Conflict;Detail="其他版本文件已存在，未覆盖 "+conflict;return;}
            if(issues==0&&Tracked&&!brokenManifest){Status=State.Ready;Detail="从游戏右上角进入多人游戏，或按 F8。";return;}
            Status=Tracked||brokenManifest||actual[Client]!=null?State.Repair:State.Clean;
            Detail=Status==State.Clean?"游戏已识别，可以安装。":brokenManifest||!Tracked?"安装记录缺失或损坏，可重新登记插件并修复。":"有 "+issues+" 个文件需要更新或修复。";
        }
        const string Chinese=@"BepInEx\config\SharedSea\chinese.enabled";
        internal bool ChineseEnabled=>Root!=null&&File.Exists(Target(Chinese));
        internal void Language(bool enable){
            if(Status!=State.Ready)throw new IOException("请先安装或修复插件");
            string file=Target(Chinese);
            if(enable)File.WriteAllText(file,"zh-CN");else if(File.Exists(file))File.Delete(file);
        }
        internal void Apply(string verb,Action<int,string> progress){
            bool remove=verb=="uninstall";
            if(remove?!Tracked:Status==State.Missing||Status==State.Unsupported||Status==State.Conflict)throw new IOException(Detail);
            if(verb=="upgrade"&&Status!=State.Upgrade)throw new IOException(Detail);
            if(verb!="upgrade"&&verb!="install"&&verb!="repair"&&!remove)throw new ArgumentException("未知操作");
            foreach(var process in Process.GetProcessesByName("Flotsam").Concat(Process.GetProcessesByName("FlotsamServer")))using(process){
                string file;try{file=process.MainModule.FileName;}catch{throw new IOException("请先退出游戏和本机服务器。");}
                if(Eq.Equals(file,Target("Flotsam.exe"))||Eq.Equals(file,Target(Host)))throw new IOException("请先关闭游戏和本机服务器，再重试。");
            }
            var record=Target(Manifest);var scratch=Target(".sharedsea-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(scratch);
            var revert=new Stack<Action>();var next=new List<Entry>();var changes=new List<Entry>();var keep=new List<string>();
            bool otherMods=false;
            if(remove)foreach(var dir in new[]{@"BepInEx\plugins",@"BepInEx\patchers"}){
                var path=Target(dir);if(Directory.Exists(path))foreach(var f in Directory.GetFileSystemEntries(path)){
                    if(Eq.Equals(f,Path.GetDirectoryName(Target(Client)))){if(Directory.GetFileSystemEntries(f).Any(v=>!Eq.Equals(v,Target(Client))))otherMods=true;}
                    else if(Directory.Exists(f)||f.EndsWith(".dll",StringComparison.OrdinalIgnoreCase))otherMods=true;
                }
            }
            void BackupChanged(string rel){
                if(Backup==null)Backup=Path.Combine("FlotsamMultiplayer","Backups","repair-"+DateTime.Now.ToString("yyyyMMdd-HHmmss-fff"));
                var dest=Target(Path.Combine(Backup,rel));Directory.CreateDirectory(Path.GetDirectoryName(dest));File.Copy(Target(rel),dest);
            }
            void Swap(string dest,string source){
                string old=Path.Combine(scratch,"old-"+Guid.NewGuid().ToString("N"));bool had=File.Exists(dest);
                if(had)File.Move(dest,old);
                revert.Push(()=>{if(File.Exists(dest))File.Delete(dest);if(had)File.Move(old,dest);});
                if(source!=null){Directory.CreateDirectory(Path.GetDirectoryName(dest));File.Move(source,dest);}
            }
            bool cleaned=true;
            try{
                progress(6,"核对组件和安装记录");
                foreach(var e in Entries){
                    bool mine=owned.TryGetValue(e.path,out var prior);string got=actual[e.path];
                    if(remove){if(!mine||got==null)continue;
                        if((otherMods&&e.path!=Client&&e.path!=Host)||(!Eq.Equals(got,prior)&&e.path!=Client)){keep.Add(e.path);continue;}
                        if(!Eq.Equals(got,prior))BackupChanged(e.path);
                    }else{
                        if(got==e.sha){if(mine||e.path==Client)next.Add(e);continue;}
                        if(got!=null&&!mine)throw new IOException("已有外部组件 "+e.path);
                        if(got!=null&&(!Eq.Equals(prior,got)||e.path==Host||e.path==Client))BackupChanged(e.path);next.Add(e);
                    }
                    changes.Add(e);
                }
                if(!remove&&brokenManifest)BackupChanged(Manifest);
                var files=new Dictionary<string,string>(Eq);
                if(!remove)using(var zip=new ZipArchive(App.GetManifestResourceStream("sea.payload"),ZipArchiveMode.Read)){
                    long bytes=0,total=changes.Sum(e=>zip.GetEntry(e.path.Replace('\\','/')).Length);byte[] buffer=new byte[131072];int last=-1;
                    foreach(var e in changes){
                        string staged=Path.Combine(scratch,files.Count.ToString());var z=zip.GetEntry(e.path.Replace('\\','/'));
                        using(var input=z.Open())using(var f=File.Create(staged)){int n;while((n=input.Read(buffer,0,buffer.Length))>0){f.Write(buffer,0,n);bytes+=n;int pct=10+(int)(50*bytes/Math.Max(1,total));if(pct!=last){progress(pct,e.path==Host?"解包本机开服组件":"解包联机组件");last=pct;}}}
                        if(Hash(staged)!=e.sha)throw new IOException("安装包校验失败 "+e.path);files[e.path]=staged;
                    }
                }
                int i=0;foreach(var e in changes){
                    var dst=Target(e.path);var old=File.Exists(dst)?Hash(dst):null;if(old!=actual[e.path])throw new IOException("目标文件已变化，请重新检测。");
                    Swap(dst,remove?null:files[e.path]);i++;progress((remove?10:62)+(remove?75:24)*i/changes.Count,(remove?"移除 ":"写入 ")+Path.GetFileName(dst));
                }
                progress(91,"验证文件完整性");
                if(!remove){foreach(var e in Entries)if(!File.Exists(Target(e.path))||Hash(Target(e.path))!=e.sha)throw new IOException("写入后校验失败 "+e.path);
                    var tmp=Path.Combine(scratch,"installed.json");File.WriteAllText(tmp,Json.Serialize(next),new UTF8Encoding(false));Swap(record,tmp);
                }else Swap(record,null);
                revert.Clear();
                if(keep.Count>0)Detail="已卸载插件。保留了共用或已修改的组件。";
                else Detail=remove?"已卸载联机插件，保留身份、设置与存档。":"校验完成，可通过 Epic 启动游戏并按 F8。";
                if(Backup!=null)Detail+=" 改动文件已备份到 "+Backup;
                progress(100,Detail);
            }catch{while(revert.Count>0)try{revert.Pop()();}catch{cleaned=false;}if(!cleaned)throw new IOException("部分文件被占用，恢复副本在 "+scratch);throw;}
            finally{if(cleaned)try{foreach(string file in Directory.EnumerateFiles(scratch))File.Delete(file);Directory.Delete(scratch);}catch(IOException){}}
        }
    }
}
