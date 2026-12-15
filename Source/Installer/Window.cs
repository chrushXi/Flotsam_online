using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Threading.Tasks;
using System.Windows.Forms;
using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace SeaSetup {
    static class Program {
        [DllImport("user32.dll")] static extern bool SetProcessDPIAware();
        [STAThread] static int Main(string[] args){
            SetProcessDPIAware();Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);
            try{
                if(args.Length==2){
                    if(args[0]=="--detect")return String.Equals(Package.Locate(),Path.GetFullPath(args[1]),StringComparison.OrdinalIgnoreCase)?0:20;
                    if(args[0]=="--preview"||args[0]=="--preview-en"){if(args[0].EndsWith("-en"))Ui.English=true;using(var form=new Window()){form.Preview(args[1]);}return 0;}
                    var pack=new Package(args[1]);
                    if(args[0]=="--chinese-on"||args[0]=="--chinese-off"){pack.Language(args[0]=="--chinese-on");return 0;}
                    if(args[0]=="--status")return 10+(int)pack.Status;
                    if(args[0]=="--upgrade"||args[0]=="--install"||args[0]=="--uninstall"||args[0]=="--repair"){pack.Apply(args[0].Substring(2),(n,t)=>{});return 0;}
                    return 3;
                }
                Application.Run(new Window());return 0;
            }catch(Exception e){if(args.Length==0)MessageBox.Show(Ui.T(e.Message),Ui.T("同一片海"),MessageBoxButtons.OK,MessageBoxIcon.Error);return 1;}
        }
    }
    static class Ui {
        const string Key=@"HKEY_CURRENT_USER\Software\FlotsamSharedSea";
        public static bool English=Read();
        static bool Read(){try{return (string)Registry.GetValue(Key,"Language",null)=="en";}catch{return false;}}
        public static void Toggle(){English=!English;try{Registry.SetValue(Key,"Language",English?"en":"zh");}catch{}}
        static readonly string[][] phrases={
            new[]{"浮游世界联机插件    /    SHARED SEA   0.4.4","Flotsam Multiplayer    /    0.4.4"},
            new[]{"请选择包含 Flotsam.exe 的游戏目录。","Select the folder containing Flotsam.exe."},
            new[]{"校验完成，可通过 Epic 启动游戏并按 F8。","Verified. Launch via Epic and press F8."},
            new[]{"游戏目录不可写，请用管理员身份重新运行安装器。","Game folder is read-only. Run setup as administrator."},
            new[]{"安装记录缺失或损坏，可重新登记插件并修复。","Install record missing or corrupt. Repair to restore it."},
            new[]{"选择包含 Flotsam.exe 的文件夹","Select the folder containing Flotsam.exe"},
            new[]{"要移除联机插件吗？玩家身份与存档将保留。","Remove the plugin and keep your identity and saves?"},
            new[]{"从游戏右上角进入多人游戏，或按 F8。","Open Multiplayer in the top right of the game, or press F8."},
            new[]{"已卸载插件。保留了共用或已修改的组件。","Uninstalled. Shared or modified components retained."},
            new[]{"已卸载联机插件，保留身份、设置与存档。","Uninstalled. Identity, settings and saves retained."},
            new[]{"浮游世界联机安装器  ·  同一片海","Flotsam Multiplayer Setup  ·  Shared Sea"},
            new[]{"已启用中文修复   /   点击关闭","Chinese fix active   /   Disable"},
            new[]{"请先关闭游戏和本机服务器，再重试。","Close the game and LAN server, then try again."},
            new[]{"正在查找 Flotsam.exe…","Finding Flotsam.exe…"},
            new[]{"已启用中文修复，下次启动游戏生效。","Chinese fix enabled for the next launch."},
            new[]{"目标文件已变化，请重新检测。","Files changed. Scan again."},
            new[]{"已安装更新的插件，不能降级。","A newer plugin is installed. Downgrade blocked."},
            new[]{"其他版本文件已存在，未覆盖","Existing component left unchanged"},
            new[]{"请先退出游戏和本机服务器。","Close the game and LAN server first."},
            new[]{"部分文件被占用，恢复副本在","Files in use. Recovery copy at"},
            new[]{" 个文件需要更新或修复。"," files to update or repair."},
            new[]{"已安装  ·  文件完整","Installed and verified"},
            new[]{"检测到链接路径，未修改","Linked path left unchanged"},
            new[]{"游戏已识别，可以安装。","Game found. Ready to install."},
            new[]{"保留身份、设置与存档。","Identity, settings and saves retained."},
            new[]{"文件路径超出游戏目录","Path outside game folder"},
            new[]{"请先安装或修复插件","Install or repair the plugin first"},
            new[]{"核对组件和安装记录","Checking components and installation records"},
            new[]{"所有联机组件已就绪","All components ready"},
            new[]{"解包本机开服组件","Unpacking LAN server"},
            new[]{"改动文件已备份到","Backup saved to"},
            new[]{"修复中文重启失效","Keep Chinese enabled after restart"},
            new[]{"已关闭中文修复。","Chinese fix disabled."},
            new[]{"正在检查游戏目录","Checking game folder"},
            new[]{"安装包校验失败","Package verification failed"},
            new[]{"验证文件完整性","Verifying files"},
            new[]{"写入后校验失败","File verification failed"},
            new[]{"检测到文件冲突","File conflict"},
            new[]{"已有外部组件","External component found"},
            new[]{"解包联机组件","Unpacking multiplayer components"},
            new[]{"正在检测插件","Checking installation"},
            new[]{"有新版本可用","Update available"},
            new[]{"未找到游戏","Game not found"},
            new[]{"未识别游戏","Game not detected"},
            new[]{"版本不兼容","Incompatible version"},
            new[]{"操作未完成","Operation failed"},
            new[]{"未知操作","Unknown action"},
            new[]{"同一片海","Shared Sea"},
            new[]{"游戏位置","Game location"},
            new[]{"选择目录","Browse"},
            new[]{"重新检测","Scan"},
            new[]{"安装插件","Install"},
            new[]{"一键修复","Repair"},
            new[]{"中文修复","Chinese fix"},
            new[]{"尚未安装","Not installed"},
            new[]{"需要修复","Repair needed"},
            new[]{"检测完成","Scan complete"},
            new[]{"卸载确认","Confirm removal"},
            new[]{"一键升级","Upgrade"},
            new[]{"移除 ","Removing "},
            new[]{"写入 ","Writing "},
            new[]{"有 ","Found "},
            new[]{"卸载","Uninstall"},
        };
        public static string T(string s){if(!English||String.IsNullOrEmpty(s))return s;foreach(var pair in phrases)s=s.Replace(pair[0],pair[1]);return s;}
    }
    sealed class Window:Form {
        static readonly Color sea=Color.FromArgb(20,62,72),teal=Color.FromArgb(34,104,105),pale=Color.FromArgb(216,235,227),cream=Color.FromArgb(250,248,236),gold=Color.FromArgb(249,184,78),sub=Color.FromArgb(70,103,102);
        readonly Label state,body,path,task,pct;readonly Button choose,detect,install,repair,uninstall,lang,language;readonly Panel track,bar;bool busy;string dir;Package pkg;
        Font Type(int px,bool bold=false)=>new Font("Microsoft YaHei UI",px,bold?FontStyle.Bold:FontStyle.Regular,GraphicsUnit.Pixel);
        Label Txt(string text,int x,int y,int width,int height,int size,Color color,bool bold=false){var l=new Label{Tag=text,Text=Ui.T(text),Location=new Point(x,y),Size=new Size(width,height),ForeColor=color,Font=Type(size,bold),BackColor=Color.Transparent,AutoEllipsis=true,TextAlign=ContentAlignment.MiddleCenter};Controls.Add(l);return l;}
        Button Btn(string title,int x,int y,int w,int h,Color color,Color fg,EventHandler click){var b=new Button{Tag=title,Text=Ui.T(title),TextAlign=ContentAlignment.MiddleCenter,Padding=new Padding(0,0,0,2),Bounds=new Rectangle(x,y,w,h),BackColor=color,ForeColor=fg,FlatStyle=FlatStyle.Flat,UseVisualStyleBackColor=false,Cursor=Cursors.Hand,Font=Type(h>40?16:14,true)};b.FlatAppearance.BorderSize=0;b.Click+=click;Controls.Add(b);return b;}
        public Window(){
            Text=Ui.T("浮游世界联机安装器  ·  同一片海");ClientSize=new Size(666,510);MaximizeBox=false;FormBorderStyle=FormBorderStyle.FixedSingle;BackColor=cream;StartPosition=FormStartPosition.CenterScreen;DoubleBuffered=true;AutoScaleMode=AutoScaleMode.None;
            Icon=Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            using(var stream=System.Reflection.Assembly.GetExecutingAssembly().GetManifestResourceStream("sea.logo"))
            using(var image=Image.FromStream(stream))Controls.Add(new PictureBox{Image=new Bitmap(image),Bounds=new Rectangle(44,14,72,72),SizeMode=PictureBoxSizeMode.Zoom,BackColor=sea});
            Txt("同一片海",136,9,394,48,30,cream,true);Txt("浮游世界联机插件    /    SHARED SEA   0.4.4",133,54,400,28,14,pale,true);
            Txt("游戏位置",36,122,594,28,15,teal,true);path=Txt("正在查找 Flotsam.exe…",36,158,381,35,16,sea,true);
            choose=Btn("选择目录",424,153,98,38,pale,sea,Pick);detect=Btn("重新检测",531,153,99,38,pale,sea,async(s,e)=>await Scan(null));
            state=Txt("正在检测插件",36,217,580,34,22,sea,true);body=Txt("",37,254,590,45,14,sub);
            task=Txt("",37,305,509,28,14,teal);pct=Txt("",555,305,75,28,14,teal,true);pct.TextAlign=ContentAlignment.MiddleRight;
            track=new Panel{Bounds=new Rectangle(37,341,592,7),BackColor=pale};bar=new Panel{BackColor=teal,Bounds=new Rectangle(0,0,0,7)};track.Controls.Add(bar);Controls.Add(track);
            install=Btn("安装插件",37,373,242,48,gold,sea,async(s,e)=>await Change(pkg?.Status==State.Upgrade?"upgrade":"install"));repair=Btn("一键修复",290,373,165,48,teal,Color.White,async(s,e)=>await Change("repair"));uninstall=Btn("卸载",466,373,163,48,pale,sea,async(s,e)=>await Change("uninstall"));
            lang=Btn("修复中文重启失效",174,436,455,43,pale,sea,async(s,e)=>{
                try{var fresh=new Package(dir);bool enable=!fresh.ChineseEnabled;fresh.Language(enable);await Scan(dir,enable?"已启用中文修复，下次启动游戏生效。":"已关闭中文修复。");}
                catch(Exception ex){MessageBox.Show(this,Ui.T(ex.Message),Ui.T("中文修复"));}});
            language=Btn("English",37,436,126,43,pale,sea,async(s,e)=>{
                Ui.Toggle();Text=Ui.T("浮游世界联机安装器  ·  同一片海");foreach(Control c in Controls)if(c.Tag is string label)c.Text=Ui.T(label);
                language.Text=Ui.English?"中文":"English";await Scan(dir);
            });language.Text=Ui.English?"中文":"English";
            Shown+=async(s,e)=>await Scan(null);FormClosing+=(s,e)=>{if(busy)e.Cancel=true;};
            using(var g=CreateGraphics()){var scale=g.DpiX/96f;if(scale>1.01f)Scale(new SizeF(scale,scale));}
        }
        protected override void OnPaint(PaintEventArgs e){base.OnPaint(e);var g=e.Graphics;g.SmoothingMode=SmoothingMode.AntiAlias;float z=ClientSize.Width/666f;g.ScaleTransform(z,z);
            using(var a=new SolidBrush(sea))using(var b=new SolidBrush(teal))using(var sun=new SolidBrush(gold))using(var sail=new SolidBrush(cream))using(var border=new Pen(pale,1)){
                g.FillRectangle(a,0,0,666,111);g.FillEllipse(sun,554,23,40,40);
                g.FillPolygon(sail,new[]{new Point(580,14),new Point(580,72),new Point(538,72)});g.FillPolygon(sail,new[]{new Point(586,34),new Point(616,72),new Point(586,72)});g.FillPolygon(sun,new[]{new Point(529,77),new Point(623,77),new Point(607,90),new Point(543,90)});
                for(int n=-1;n<=17;n++)g.FillEllipse(b,n*40,94+(n%2)*4,63,23);g.FillRectangle(b,0,108,666,9);
                g.DrawLine(border,37,206,629,206);
            }
        }
        void SetProgress(int n,string label){bar.Width=track.Width*n/100;task.Text=Ui.T(label);pct.Text=n+"%";}
        void SetBusy(bool flag){busy=flag;UseWaitCursor=flag;choose.Enabled=detect.Enabled=!flag;language.Enabled=!flag;install.Text=Ui.T(pkg?.Status==State.Upgrade?"一键升级":"安装插件");install.Enabled=!flag&&(pkg?.Status==State.Clean||pkg?.Status==State.Upgrade);repair.Enabled=!flag&&(pkg?.Status==State.Ready||pkg?.Status==State.Repair);uninstall.Enabled=!flag&&pkg?.Tracked==true;lang.Enabled=!flag&&pkg?.Status==State.Ready;lang.Text=Ui.T(pkg?.ChineseEnabled==true?"已启用中文修复   /   点击关闭":"修复中文重启失效");}
        void Display(Package p,string message=null){pkg=p;dir=p.Root;path.Text=dir??Ui.T("未找到游戏");state.Text=Ui.T(new[]{"未识别游戏","版本不兼容","尚未安装","已安装  ·  文件完整","需要修复","检测到文件冲突","有新版本可用"}[(int)p.Status]);body.Text=Ui.T(p.Detail);SetProgress(message!=null||p.Status==State.Ready?100:0,message??(p.Status==State.Ready?"所有联机组件已就绪":"检测完成"));SetBusy(false);}
        async Task Scan(string location,string message=null){SetBusy(true);try{var p=await Task.Run(()=>new Package(location??Package.Locate()));Display(p,message);}catch(Exception ex){Display(new Package(null));body.Text=Ui.T(ex.Message);}}
        async void Pick(object sender,EventArgs e){using(var f=new FolderBrowserDialog{Description=Ui.T("选择包含 Flotsam.exe 的文件夹"),ShowNewFolderButton=false,SelectedPath=dir??""})if(f.ShowDialog(this)==DialogResult.OK)await Scan(f.SelectedPath);}
        async Task Change(string verb){
            if(verb=="uninstall"&&MessageBox.Show(this,Ui.T("要移除联机插件吗？玩家身份与存档将保留。"),Ui.T("卸载确认"),MessageBoxButtons.YesNo,MessageBoxIcon.Question)!=DialogResult.Yes)return;
            var location=dir;SetBusy(true);SetProgress(1,"正在检查游戏目录");string result=null;
            try{var p=await Task.Run(()=>{var fresh=new Package(location);fresh.Apply(verb,(n,t)=>Invoke(new Action(()=>SetProgress(n,t))));return fresh;});result=p.Detail;
                try{Registry.SetValue(@"HKEY_CURRENT_USER\Software\FlotsamSharedSea","Game",location);}catch{}
            }catch(Exception ex){MessageBox.Show(this,Ui.T(ex is UnauthorizedAccessException?"游戏目录不可写，请用管理员身份重新运行安装器。":ex.Message),Ui.T("操作未完成"),MessageBoxButtons.OK,MessageBoxIcon.Warning);}
            await Scan(location,result);
        }
        internal void Preview(string target){var h=Handle;foreach(Control c in Controls){var child=c.Handle;}Display(new Package(Package.Locate()));using(var bmp=new Bitmap(Width,Height)){DrawToBitmap(bmp,new Rectangle(0,0,Width,Height));bmp.Save(target,System.Drawing.Imaging.ImageFormat.Png);}}
    }
}

