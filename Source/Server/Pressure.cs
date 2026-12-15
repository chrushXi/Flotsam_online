using System.Runtime.InteropServices;
namespace FlotsamCoop;
public sealed class Pressure
{
    [DllImport("kernel32.dll")]static extern bool GetSystemTimes(out long idle,out long kernel,out long user);
    [DllImport("kernel32.dll")]static extern bool GlobalMemoryStatusEx(ref Mem data);
    [StructLayout(LayoutKind.Sequential)]struct Mem{public uint Size,Load;public ulong A,B,C,D,E,F,G;}
    long prevTotal,prevIdle;
    public (double cpu,double mem) Measure()
    {
        long total,idle;double ram;
        if(OperatingSystem.IsWindows()){
            GetSystemTimes(out idle,out long kernel,out long user);total=kernel+user;
            var m=new Mem{Size=(uint)Marshal.SizeOf<Mem>()};GlobalMemoryStatusEx(ref m);ram=m.Load;
        }else{
            var v=File.ReadLines("/proc/stat").First().Split(' ',StringSplitOptions.RemoveEmptyEntries).Skip(1).Take(8).Select(long.Parse).ToArray();total=v.Sum();idle=v[3]+v[4];
            var lines=File.ReadAllLines("/proc/meminfo");double Value(string key)=>long.Parse(lines.First(s=>s.StartsWith(key+":")).Split(' ',StringSplitOptions.RemoveEmptyEntries)[1]);
            ram=100*(1-Value("MemAvailable")/Value("MemTotal"));
        }
        double cpu=prevTotal==0||total==prevTotal?0:100*(1-(double)(idle-prevIdle)/(total-prevTotal));prevTotal=total;prevIdle=idle;
        return(Math.Round(cpu,2),Math.Round(ram,2));
    }
}
