using System.Net;
using System.Net.Sockets;
using System.Net.Security;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Diagnostics;
using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using Newtonsoft.Json;

namespace FlotsamCoop;

public sealed class Options
{
    public string Listen=IPAddress.Any.ToString(),MaxPlayers="0",WorkerCommand="";
    // Keep the unprivileged standalone Linux default. Explicit mappings override this setting.
    public int Port=OperatingSystem.IsWindows()?Wire.DefaultPort:27015,AdminLimit=4;
    public bool EnableWorkers=false;
    public int Capacity(string dir)
    {
        int cap=0;
        if(MaxPlayers!="auto")cap=Math.Max(0,int.Parse(MaxPlayers));
        // The original 4/4 pair was the built-in ceiling, not an operator preference.
        if(!EnableWorkers&&cap==4&&AdminLimit==4)cap=0;
        if(EnableWorkers){var path=Path.Combine(dir,"capacity.json");
            if(!File.Exists(path))throw new InvalidOperationException("Run Tools/calibrate.py first. No validated worker capacity.");
            var tested=Wire.Parse<Validation>(File.ReadAllText(path));
            if(tested.Build!=Wire.Build||tested.Limit<2||tested.Seconds<900||tested.Machine!=System.Environment.MachineName)throw new InvalidOperationException("No matching two-ship worker validation");
            cap=cap==0?tested.Limit:Math.Min(cap,tested.Limit);
        }
        return cap;
    }
    public sealed class Validation {public string Machine,Build;public int Limit,Seconds;}
}

public static class Program
{
    public static void Private(string path,byte[] data)
    {
        var opts=new FileStreamOptions{Mode=FileMode.CreateNew,Access=FileAccess.Write};
        if(!OperatingSystem.IsWindows())opts.UnixCreateMode=UnixFileMode.UserRead|UnixFileMode.UserWrite;
        using var stream=new FileStream(path,opts);stream.Write(data);
    }
    public static void WritePrivate(string path,string text){
        var tmp=path+"."+Guid.NewGuid().ToString("N");
        try{Private(tmp,System.Text.Encoding.UTF8.GetBytes(text));File.Move(tmp,path,true);}finally{File.Delete(tmp);}
    }
    static int Main(string[] args)
    {
        Console.OutputEncoding=System.Text.Encoding.UTF8;
        string Arg(string key,string fallback){var i=Array.IndexOf(args,key);return i>=0&&i+1<args.Length?args[i+1]:fallback;}
        string dir=Path.GetFullPath(Arg("--data",Path.Combine(AppContext.BaseDirectory,"world")));Directory.CreateDirectory(dir);
        if(!OperatingSystem.IsWindows())File.SetUnixFileMode(dir,UnixFileMode.UserRead|UnixFileMode.UserWrite|UnixFileMode.UserExecute);
        if(args.Contains("--self-test")){using var test=new Ocean(dir,Wire.RandomKey(),2);using var local=new PortServer(test,dir,IPAddress.Loopback.ToString(),0);local.Start();Console.WriteLine("Shared Sea 0.4.4 · SQLite + TLS ready");return 0;}
        if(args.Contains("--set-admin")){WebPanel.SetAdmin(dir,Console.ReadLine());return 0;}
        if(args.Contains("--backup")){
            if(!File.Exists(Path.Combine(dir,"ocean.db")))return 2;
            using var s=new Store(dir);s.Backup(Arg("--backup",Path.Combine(dir,DateTime.UtcNow.ToString("yyyyMMdd-HHmmss")+".db")));return 0;}
        using var guard=new FileStream(Path.Combine(dir,"ocean.lock"),FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None);
        var config=Path.Combine(dir,"server.json");if(!File.Exists(config))File.WriteAllText(config,JsonConvert.SerializeObject(new Options(),Formatting.Indented));
        var opt=Wire.Parse<Options>(File.ReadAllText(config));
        opt.Port=int.Parse(Arg("--port",opt.Port.ToString()));opt.Listen=Arg("--listen",opt.Listen);
        var passFile=Path.Combine(dir,"room.key");var pass=System.Environment.GetEnvironmentVariable("FLOTSAM_ROOM_PASSWORD");
        if(string.IsNullOrWhiteSpace(pass)){
            if(!File.Exists(passFile))Private(passFile,System.Text.Encoding.UTF8.GetBytes(Wire.RoomCode()));
            pass=File.ReadAllText(passFile).Trim();}
        if(pass.Length<8||pass.Length>80)throw new InvalidDataException("Room password must be 8 to 80 characters");
        System.Environment.SetEnvironmentVariable("FLOTSAM_ROOM_PASSWORD",null);
        if(!File.Exists(passFile)||File.ReadAllText(passFile).Trim()!=pass)WritePrivate(passFile,pass);
        bool bench=args.Contains("--calibration");int limit=bench?int.Parse(Arg("--level","2")):opt.Capacity(dir);
        if(bench){if(limit<1||limit>4)throw new InvalidDataException("Invalid test fleet size");opt.Listen=IPAddress.Loopback.ToString();opt.EnableWorkers=true;if(!File.Exists(Path.Combine(dir,"test-only")))throw new InvalidOperationException("Calibration requires an isolated directory");}
        if(opt.EnableWorkers&&(!File.Exists(opt.WorkerCommand.Replace("{slot}","1"))||!Path.IsPathFullyQualified(opt.WorkerCommand)))throw new FileNotFoundException("WorkerCommand must be an absolute path");
        using var ocean=new Ocean(dir,pass,limit,opt.EnableWorkers);
        using var server=new PortServer(ocean,dir,opt.Listen,opt.Port,args.Contains("--lan"));
        if(opt.EnableWorkers&&!bench&&ocean.Count>Wire.Parse<Options.Validation>(File.ReadAllText(Path.Combine(dir,"capacity.json"))).Limit)throw new InvalidOperationException("Existing fleet exceeds validated capacity");
        var stopPath=Path.Combine(dir,"stop.request");File.Delete(stopPath);
        var signal=new CancellationTokenSource();Console.CancelKeyPress+=(_,e)=>{e.Cancel=true;signal.Cancel();};
        using var term=OperatingSystem.IsWindows()?null:PosixSignalRegistration.Create(PosixSignal.SIGTERM,ctx=>{ctx.Cancel=true;signal.Cancel();});
        server.Start();ocean.Log("system","服务启动 · 0.4.4");
        Console.WriteLine($"Flotsam / {opt.Listen}:{server.Port}  capacity={ocean.Limit} workers={opt.EnableWorkers}\nData {dir}");
        int parent=int.Parse(Arg("--parent","0"));var sw=Stopwatch.StartNew();var last=sw.Elapsed;int loops=0;
        var jobs=new Dictionary<int,Process>();var pressure=new Pressure();var logFile=Path.Combine(dir,"status.json");
        while(!signal.IsCancellationRequested&&!File.Exists(stopPath)){
            var now=sw.Elapsed;ocean.Tick((now-last).TotalSeconds);last=now;
            if(loops++%5==0){
                if(parent!=0){try{using var process=Process.GetProcessById(parent);if(process.HasExited)break;}catch(ArgumentException){break;}}
                var load=pressure.Measure();ocean.Sample(load.cpu,load.mem);var active=ocean.WorkerStatus();
                ocean.Busy=load.cpu>75||load.mem>80;
                if(opt.EnableWorkers){foreach(var j in ocean.ScheduleWorkers()){
                    if(jobs.TryGetValue(j.slot,out var proc)&&!proc.HasExited){Console.Error.WriteLine($"Worker {j.slot} is still running, check its login");ocean.Busy=true;ocean.RetryWorker(j.ship);continue;}
                    var command=opt.WorkerCommand.Replace("{slot}",j.slot.ToString());
                    var start=new ProcessStartInfo(command){UseShellExecute=false,CreateNoWindow=true,WindowStyle=ProcessWindowStyle.Hidden,WorkingDirectory=Path.GetDirectoryName(command)};
                    if(OperatingSystem.IsWindows()&&Path.GetFileName(command).Equals("Flotsam.exe",StringComparison.OrdinalIgnoreCase)){
                        foreach(string arg in new[]{"-batchmode","-screen-width","640","-screen-height","400","-logFile","worker.log"})start.ArgumentList.Add(arg);
                    }
                    if(bench)start.Environment["FLOTSAM_CALIBRATION"]="1";
                    if(proc!=null)proc.Dispose();
                    start.Environment["FLOTSAM_WORKER"]=j.ship;start.Environment["FLOTSAM_SLOT"]=j.slot.ToString();start.Environment["FLOTSAM_TOKEN"]=j.token;
                    start.Environment["FLOTSAM_PORT"]=server.Port.ToString();start.Environment["FLOTSAM_PIN"]=server.Pin;
                    try{jobs[j.slot]=Process.Start(start);}catch(Exception e){Console.Error.WriteLine(e.Message);ocean.Busy=true;ocean.RetryWorker(j.ship);}
                }}
                var status=Wire.Json(new{version="0.4.4",pid=System.Environment.ProcessId,port=server.Port,machine=System.Environment.MachineName,
                    time=DateTimeOffset.UtcNow.ToUnixTimeSeconds(),count=ocean.Count,online=ocean.Online,limit=ocean.Limit,cpu=load.cpu,memory=load.mem,busy=ocean.Busy,
                    clock=ocean.Speed,worldDay=ocean.WorldDay,fleet=ocean.WorkerMetrics(),workers=active.workers,progress=active.progress,population=active.pop,parts=active.pieces,mode=opt.EnableWorkers?"worker":"industry"});
                File.WriteAllText(logFile+".tmp",status);File.Move(logFile+".tmp",logFile,true);
            }
            Thread.Sleep(200);
        }
        ocean.Runtime("INFO","Server stopping");ocean.Stopping=true;SpinWait.SpinUntil(()=>!ocean.HasConnections,10000);File.Delete(logFile);foreach(var p in jobs.Values)p.Dispose();return 0;
    }
}

