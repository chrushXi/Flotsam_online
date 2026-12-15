using System;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Net.Sockets;

namespace FlotsamCoop
{
    internal static class ServerAddress
    {
        public static bool TryPort(string text,out int port)
        {
            port=0;
            return !string.IsNullOrEmpty(text)&&text.Length<=5&&text.All(c=>c>='0'&&c<='9')
                &&int.TryParse(text,NumberStyles.None,CultureInfo.InvariantCulture,out port)&&port>=1&&port<=65535;
        }

        public static bool TryParse(string input,out IPEndPoint endpoint,out string error)
        {
            endpoint=null;
            var host=(input??"").Trim().Replace('：',':');
            if(host.Length==0){error="请输入服务器 IP";return false;}
            error="请输入有效的 IP 或 IP:端口，IPv6 带端口时请用 [IP]:端口";
            string suffix=null;
            bool brackets=host.StartsWith("[",StringComparison.Ordinal);
            if(brackets){
                int end=host.IndexOf(']');
                if(end<2)return false;
                if(end+1<host.Length){if(host[end+1]!=':')return false;suffix=host.Substring(end+2);}
                host=host.Substring(1,end-1);
            }else{
                int colon=host.IndexOf(':');
                if(colon>=0&&colon==host.LastIndexOf(':')){suffix=host.Substring(colon+1);host=host.Substring(0,colon);}
            }
            if(host.Any(c=>char.IsWhiteSpace(c)||c=='%'||c=='/'||c=='['||c==']')||!IPAddress.TryParse(host,out var ip))return false;
            // Reject short, hexadecimal and octal forms accepted by IPAddress.TryParse.
            if(ip.AddressFamily==AddressFamily.InterNetwork&&(brackets||host!=ip.ToString()))return false;
            if(ip.IsIPv4MappedToIPv6)ip=ip.MapToIPv4();
            if(ip.Equals(IPAddress.Any)||ip.Equals(IPAddress.IPv6Any)||ip.Equals(IPAddress.Broadcast))return false;
            int port=Wire.DefaultPort;
            if(suffix!=null&&!TryPort(suffix,out port)){error="冒号后请填写 1 至 65535 之间的端口";return false;}
            endpoint=new IPEndPoint(ip,port);error=null;return true;
        }
    }
}
