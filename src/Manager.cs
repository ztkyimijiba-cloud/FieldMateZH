using System;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Security.Cryptography;
using System.Threading;
using System.Windows.Forms;

[assembly: AssemblyTitle("FieldMate 简体中文插件")]
[assembly: AssemblyVersion("1.0.0.0")]

internal sealed class Installer
{
    internal readonly string home, program, active, parked;
    internal Installer()
    {
        home = new DirectoryInfo(AppDomain.CurrentDomain.BaseDirectory).FullName;
        program = Path.Combine(Directory.GetParent(home.TrimEnd(Path.DirectorySeparatorChar)).FullName, "ProgramR3");
        active = Path.Combine(program,"zh");
        parked = Path.Combine(home,"已停用");
    }
    static void Require(bool ok,string message) { if (!ok) throw new InvalidOperationException(message); }
    static void CheckPath(string path)
    {
        for (var d = new DirectoryInfo(path); d != null; d = d.Parent)
            Require((File.GetAttributes(d.FullName) & FileAttributes.ReparsePoint) == 0,
                    "发现目录链接或重解析点，已停止操作。\n" + d.FullName);
    }
    static bool Exists(string path)
    {
        try { File.GetAttributes(path); return true; }
        catch (FileNotFoundException) { return false; }
        catch (DirectoryNotFoundException) { return false; }
    }
    static string Digest(Stream stream)
    {
        using (var hash=SHA256.Create()) return BitConverter.ToString(hash.ComputeHash(stream)).Replace("-","");
    }
    static void VerifyFile(string path,string expected)
    {
        CheckPath(path);
        using (var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read)) {
            Require(input.Length < 8000000 && Digest(input)==expected,
                    "文件与已验证版本不符，请保留现场并检查文件。\n"+path);
        }
    }
    static Stream Embedded(int i)
    {
        var input=typeof(Installer).Assembly.GetManifestResourceStream(Package.Payload[i,0]);
        Require(input!=null,"缺少内置语言资源。");
        return input;
    }
    internal void VerifyVersion()
    {
        CheckPath(program);
        for(int i=0;i<Package.Originals.GetLength(0);i++)
            VerifyFile(Path.Combine(program,Package.Originals[i,0]),Package.Originals[i,1]);
        for(int i=0;i<Package.Payload.GetLength(0);i++)
            using (var input=Embedded(i)) Require(Digest(input)==Package.Payload[i,1],"插件资源校验失败。");
        foreach(string folder in new[]{"zh-CN","zh-Hans","zh-CHS"}){
            var dir=Path.Combine(program,folder);
            if(Exists(dir)){
                CheckPath(dir);
                for(int i=0;i<Package.Payload.GetLength(0);i++)
                    Require(!Exists(Path.Combine(dir,Package.Payload[i,0])),"检测到优先级更高的中文包，已停止启用。");
            }
        }
    }
    static void InspectPack(string dir)
    {
        CheckPath(dir);
        Require(Directory.GetFileSystemEntries(dir).Length==Package.Payload.GetLength(0),
                "语言目录中有其他文件或文件不完整，已停止操作。\n"+dir);
        for(int i=0;i<Package.Payload.GetLength(0);i++)
            VerifyFile(Path.Combine(dir, Package.Payload[i,0]),Package.Payload[i,1]);
    }
    internal bool Installed()
    {
        CheckPath(home); CheckPath(program);
        bool present=Exists(active);
        if(present) InspectPack(active);
        if(Exists(parked)){
            Require(!present,"同时发现启用和停用目录，请先核对两份资源。");
            InspectPack(parked);
        }
        return present;
    }
    static void RequireClosed()
    {
        var processes=Process.GetProcessesByName("FMFieldMate");
        foreach(var p in processes) p.Dispose();
        Require(processes.Length==0,"请先正常退出 FieldMate，再重试。");
    }
    void Prepare()
    {
        string tmp=Path.Combine(home,"stage-"+Guid.NewGuid().ToString("N"));
        Require(!Exists(tmp),"临时目录已存在。");
        Directory.CreateDirectory(tmp);
        try {
            CheckPath(tmp);
            for(int i=0;i<Package.Payload.GetLength(0);i++){
                using(var src=Embedded(i))
                using(var dst=new FileStream(Path.Combine(tmp,Package.Payload[i,0]),FileMode.CreateNew,FileAccess.Write,FileShare.None)){
                    src.CopyTo(dst);
                    dst.Flush(true);
                }
            }
            InspectPack(tmp);
            Directory.Move(tmp,parked);
        } catch(Exception ex) {
            throw new IOException("准备失败，未切换语言。暂存位置为 "+tmp+"\n"+ex.Message,ex);
        }
    }
    internal void Switch(bool enable)
    {
        using(var gate=new Mutex(false,@"Local\FieldMateZH_R302_368c097c")) {
            bool locked=false;
            try {
                try{locked=gate.WaitOne(0);}catch(AbandonedMutexException){locked=true;}
                Require(locked,"另一窗口正在切换语言。");
                RequireClosed();
                Require(Installed()!=enable,"状态已经改变，请重新检查。");
                if(enable){
                    VerifyVersion();
                    Require(CultureInfo.CurrentUICulture.TwoLetterISOLanguageName=="zh","当前 Windows 界面语言并非中文，未启用。");
                    if(!Exists(parked)) Prepare();
                    VerifyVersion();
                }
                var from=enable?parked:active;
                var to=enable?active:parked;
                InspectPack(from);
                RequireClosed();
                Directory.Move(from,to);
                try { InspectPack(to); }
                catch(Exception err){
                    if(enable){
                        try{CheckPath(to);Directory.Move(to,from);}
                        catch(Exception rollback){throw new IOException("启用后校验失败且未能撤回，请勿启动 FieldMate。\n"+rollback.Message,err);}
                    }
                    throw;
                }
            } finally { if(locked) gate.ReleaseMutex(); }
        }
    }
}

internal sealed class Manager : Form
{
    readonly Installer plugin=new Installer();
    readonly Label state=new Label(), detail=new Label();
    readonly Button action=new Button(), check=new Button();
    bool enabledPack;
    static readonly Color navy=Color.FromArgb(24,48,73), teal=Color.FromArgb(0,105,96);
    Label Line(string s,int x,int y,int width,int h,float size,bool bold,Color c) {
        var l=new Label {Text=s,Bounds=new Rectangle(x,y,width,h),ForeColor=c,Font=new Font("Microsoft YaHei UI",size,bold?FontStyle.Bold:FontStyle.Regular),UseMnemonic=false};
        Controls.Add(l); return l;
    }
    internal Manager()
    {
        Text="FieldMate 简体中文插件";
        Font=new Font("Microsoft YaHei UI",10);
        BackColor=Color.White; ForeColor=navy;
        StartPosition=FormStartPosition.CenterScreen; MaximizeBox=false;
        FormBorderStyle=FormBorderStyle.FixedDialog;
        ClientSize=new Size(570,400); AutoScaleMode=AutoScaleMode.None;
        Line("FieldMate   /   R3.02.00",26,20,500,25,10,true,teal);
        Line("简体中文语言包",24,46,515,48,19,true,navy);
        Line("主界面 826 条     ·     输入回路检查 64 条     ·     零点调整 20 条",27,100,525,28,10,false,navy);
        Controls.Add(new Panel{Bounds=new Rectangle(28,142,514,1),BackColor=Color.FromArgb(210,222,228)});
        state.Bounds=new Rectangle(25,160,520,34);state.Font=new Font(Font,FontStyle.Bold);
        detail.Bounds=new Rectangle(25,196,520,72); detail.UseMnemonic=false;detail.AutoEllipsis=true;
        Controls.Add(state); Controls.Add(detail);
        Line("切换前请退出 FieldMate。还原后可从原快捷方式启动。",26,281,520,31,9,false,Color.DimGray);
        check.Text="重新检查";check.Bounds=new Rectangle(27,329,123,43);
        action.Bounds=new Rectangle(375,329,167,43);action.ForeColor=Color.White;
        action.FlatStyle=FlatStyle.Flat;action.FlatAppearance.BorderSize=0;action.BackColor=teal;
        Controls.Add(check);Controls.Add(action);
        check.Click+=delegate { Inspect(); };
        action.Click+=delegate {
            bool enable=!enabledPack;
            string question=enable?"将把三个中文资源文件添加到 ProgramR3\\zh。\n原文件、注册表和设备配置保持不变。\n\n确认启用简体中文吗？":"将把本插件的三个文件移回插件文件夹。\n\n确认还原原版界面吗？";
            if(MessageBox.Show(this,question,Text,MessageBoxButtons.YesNo,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)!=DialogResult.Yes)return;
            try{ plugin.Switch(enable); }
            catch(Exception err){ MessageBox.Show(this,err.Message,Text,MessageBoxButtons.OK,MessageBoxIcon.Warning); }
            Inspect();
        };
        Shown+=delegate { Inspect(); };
    }
    void Inspect()
    {
        action.Enabled=false; action.Text="切换语言"; state.ForeColor=Color.Firebrick;
        try{
            enabledPack=plugin.Installed();
            if(enabledPack) { action.Text="还原原版";action.Enabled=true; }
            plugin.VerifyVersion();
            if(CultureInfo.CurrentUICulture.TwoLetterISOLanguageName!="zh")
                throw new InvalidOperationException("当前界面语言为 "+CultureInfo.CurrentUICulture.Name+"，此语言包仅适用于中文 Windows 界面。");
            state.ForeColor=teal;
            state.Text=enabledPack?"已启用简体中文    ·    文件校验通过":"原版界面    ·    文件校验通过";
            detail.Text=enabledPack?"请从原快捷方式打开 FieldMate。\n独立工具、设备厂商提供的页面和历史记录可能仍显示英文。":"此插件仅添加界面文字，保留原程序、设备数据和系统设置。\n启用后请从原快捷方式打开 FieldMate。";
            action.Text=enabledPack?"还原原版":"启用简体中文";action.Enabled=true;
        }catch(Exception err){
            state.Text=action.Enabled?"检测到版本或环境变化，可还原原版":"未通过检查，已暂停切换";
            detail.Text=err.Message;
        }
    }
    [STAThread] static void Main(){
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        Application.Run(new Manager());
    }
}
