using System;
using System.Linq;
using System.IO;
using System.Net;
using System.Runtime.InteropServices;
using System.Text;
using System.Collections.Generic;
using Newtonsoft.Json;

namespace FlotsamCoop {
    // Windows DPAPI, current logon only. Room codes never enter logs or JSON as plaintext.
    internal static class SecretStore {
        [StructLayout(LayoutKind.Sequential)] struct Blob {public int Length;public IntPtr Buffer;}
        [DllImport("crypt32.dll",SetLastError=true)] static extern bool CryptProtectData(ref Blob data,IntPtr description,IntPtr entropy,IntPtr reserved,IntPtr prompt,int flags,out Blob result);
        [DllImport("crypt32.dll",SetLastError=true)] static extern bool CryptUnprotectData(ref Blob data,IntPtr description,IntPtr entropy,IntPtr reserved,IntPtr prompt,int flags,out Blob result);
        [DllImport("kernel32.dll")]static extern IntPtr LocalFree(IntPtr address);
        static byte[] ConvertBytes(byte[] data,bool encrypt){
            var handle=GCHandle.Alloc(data,GCHandleType.Pinned);var src=new Blob{Length=data.Length,Buffer=handle.AddrOfPinnedObject()};var dst=new Blob();var nil=IntPtr.Zero;
            try{bool ok=encrypt?CryptProtectData(ref src,nil,nil,nil,nil,1,out dst):CryptUnprotectData(ref src,nil,nil,nil,nil,1,out dst);
                if(!ok)throw new IOException("无法读取此 Windows 账户的口令");var result=new byte[dst.Length];Marshal.Copy(dst.Buffer,result,0,dst.Length);return result;
            }finally{if(dst.Buffer!=nil)LocalFree(dst.Buffer);handle.Free();Array.Clear(data,0,data.Length);}
        }
        internal static string Protect(string text)=>Convert.ToBase64String(ConvertBytes(Encoding.UTF8.GetBytes(text),true));
        internal static string Read(string value)=>Encoding.UTF8.GetString(ConvertBytes(Convert.FromBase64String(value),false));
    }
    internal sealed class Bookmark {
        public string Address,Name,Code;
        [JsonIgnore] public string Password=>SecretStore.Read(Code);
    }
    internal sealed class RoomSettings {
        readonly string folder;
        public RoomSettings(string folder){this.folder=folder;}
        string Prefs=>Path.Combine(folder,"last-room.json");
        string ListFile=>Path.Combine(folder,"servers.json");
        string PinFile(IPEndPoint server)=>Path.Combine(folder,Wire.Hash(server.ToString())+".pin");
        public static bool ValidPin(string value)=>value!=null&&value.Length==64&&value.All(Uri.IsHexDigit);
        public string LoadName(){
            if(!File.Exists(Prefs))return "";
            var old=Wire.Parse<string[]>(File.ReadAllText(Prefs));if(old==null||old.Length==0)return "";
            if(old.Length>=4&&ValidPin(old[3])&&IPAddress.TryParse(old[1],out var ip)&&ServerAddress.TryPort(old[2],out var port)){
                var server=new IPEndPoint(ip,port);if(!File.Exists(PinFile(server)))Remember(server,old[3]);}
            return old[0]??"";
        }
        public void SaveName(string name)=>File.WriteAllText(Prefs,Wire.Json(new[]{name}));
        public static string Display(IPEndPoint ep)=>ep.Port==Wire.DefaultPort?ep.Address.ToString():ep.ToString();
        public List<Bookmark> Load(){
            if(!File.Exists(ListFile))return new List<Bookmark>();var values=Wire.Parse<List<Bookmark>>(File.ReadAllText(ListFile));
            return (values??new List<Bookmark>()).Where(r=>r!=null&&ServerAddress.TryParse(r.Address,out _,out _)&&r.Name!=null&&r.Code!=null).GroupBy(r=>r.Address).Select(g=>g.First()).ToList();
        }
        public List<Bookmark> Update(string prior,IPEndPoint ep,string name,string pass){
            if(ep==null&&ServerAddress.TryParse(prior,out var original,out _))File.Delete(PinFile(original));
            var list=Load();list.RemoveAll(r=>r.Address==prior||ep!=null&&r.Address==Display(ep));
            if(ep!=null)list.Insert(0,new Bookmark{Address=Display(ep),Name=name,Code=SecretStore.Protect(pass)});
            var tmp=ListFile+".tmp";File.WriteAllText(tmp,Wire.Json(list));if(File.Exists(ListFile))File.Replace(tmp,ListFile,null);else File.Move(tmp,ListFile);return list;
        }
        public string KnownPin(IPEndPoint server){
            string file=PinFile(server);if(!File.Exists(file))return null;
            string value=File.ReadAllText(file).Trim();if(!ValidPin(value))throw new InvalidDataException("连接记录损坏，请删除记录后重新添加");return value.ToUpperInvariant();
        }
        public void Remember(IPEndPoint server,string pin){if(!ValidPin(pin))throw new InvalidDataException("连接记录无效");File.WriteAllText(PinFile(server),pin.ToUpperInvariant());}
        public string Identity(string pin){
            if(!ValidPin(pin))throw new InvalidDataException("服务器身份无效");var file=Path.Combine(folder,pin.ToUpperInvariant()+".key");
            if(!File.Exists(file))File.WriteAllText(file,Wire.RandomKey());return File.ReadAllText(file).Trim();
        }
    }
}
