// Built using Windows' .NET Framework compiler. Does not load the app or driver.
using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Collections.Generic;
using System.Reflection;
using System.Security.Cryptography;
using System.Diagnostics;
using System.Windows.Forms;
using Microsoft.Win32;
using System.Runtime.InteropServices;
using System.Threading;

[assembly:AssemblyTitle("ScreenDeck")]
[assembly:AssemblyVersion("0.2.0.0")]
[assembly:AssemblyFileVersion("0.2.0.0")]
[assembly:AssemblyProduct("ScreenDeck")]
internal sealed partial class Setup {
    const string Product="ScreenDeck 0.2.0";
    const string App="Application", Agent="runtime-m2-session", Prior="preinstall-agent";
    const string Ui="ScreenDeck.App.exe", Remove="Uninstall.exe";
    readonly string root,menu;
    readonly bool sandbox;
    readonly Dictionary<string,string> files=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
    string PathAt(string name){return Path.Combine(root,name);}
    static string Digest(Stream stream){
        using(var sha=SHA256.Create())return BitConverter.ToString(sha.ComputeHash(stream)).Replace("-","");
    }
    static string Hash(string path){using(var s=File.OpenRead(path))return Digest(s);}
    static Stream Resource(string key){
        return Assembly.GetExecutingAssembly().GetManifestResourceStream(key);
    }
    static void Check(bool ok,string message){if(!ok)throw new IOException(message);}
    static void Plain(string path){
        if(Directory.Exists(path)||File.Exists(path))
            Check((File.GetAttributes(path)&FileAttributes.ReparsePoint)==0,"拒绝操作重定向目录或链接："+path);
    }
    Setup(string test,string inventory="inventory"){
        sandbox=test!=null;
        root=sandbox?Path.Combine(test,"root"):Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"ScreenDeck");
        menu=Path.Combine(sandbox?test:Environment.GetFolderPath(Environment.SpecialFolder.Programs),"ScreenDeck");
        using(var reader=new StreamReader(Resource(inventory),Encoding.UTF8)){
            string line;
            while((line=reader.ReadLine())!=null){
                var name=line.Substring(65);
                var parts=name.Split('/');
                Check(parts.Length==2 && (parts[0]==App||parts[0]==Agent) && parts[1]==Path.GetFileName(parts[1]) &&
                    !parts[1].Contains(":") && !parts[1].StartsWith("."),"无效安装清单");
                files.Add(name,line.Substring(0,64));
            }
        }
    }
    static void Runtime(){
        string parent=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),"dotnet","shared","Microsoft.WindowsDesktop.App");
        Check(Directory.Exists(parent)&&Directory.GetDirectories(parent,"8.0.*").Any(x=>File.Exists(Path.Combine(x,"PresentationFramework.dll"))),
            "需要安装 Microsoft .NET 8 桌面运行时（x64）。请先安装运行时，再重新运行安装程序。");
    }
    void Idle(string currentUpgrade=null){
        Plain(root);
        if(Directory.Exists(root))
            foreach(string item in Directory.EnumerateDirectories(root,".upgrade-*"))
                Check(String.Equals(item,currentUpgrade,StringComparison.OrdinalIgnoreCase),
                    "检测到未清理的升级目录。请先核对新旧文件并保留备份："+item);
        Plain(menu);
        foreach(string folder in new[]{App,Agent,Prior,"layouts"})Plain(PathAt(folder));
        Check(!File.Exists(PathAt(@"layouts\pending.json")),"存在待恢复的显示器布局，请先在总览中核对恢复。");
        if(!sandbox){
            foreach(var name in new[]{"ScreenDeck.App","ScreenDeck.Agent"})
                Check(Process.GetProcessesByName(name).Length==0,"请先断开串流、释放虚拟屏并退出 ScreenDeck 托盘程序。");
        }
    }
    // Only two known shortcuts are owned. Never overwrite a colliding entry.
    string LinkPath(string exe){return Path.Combine(menu,exe==Ui?"ScreenDeck.lnk":"卸载 ScreenDeck.lnk");}
    string ProgramPath(string exe){return Path.Combine(PathAt(App),exe);}
    static string Shortcut(string path,string target){
        dynamic shell=Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell",true));
        try{
            dynamic link=shell.CreateShortcut(path);
            try{
                if(target!=null){link.TargetPath=target; link.WorkingDirectory=Path.GetDirectoryName(target);link.Save();}
                return (string)link.TargetPath;
            }finally{Marshal.FinalReleaseComObject(link);}
        }finally{Marshal.FinalReleaseComObject(shell);}
    }
    static bool PointsTo(string link,string exe){
        return File.Exists(link)&&String.Equals(Shortcut(link,null),exe,StringComparison.OrdinalIgnoreCase);
    }
    void Verify(string baseDir,bool complete){
        foreach(var kv in files){
            string path=Path.Combine(baseDir,kv.Key);
            Plain(path);
            Check(File.Exists(path)&&Hash(path)==kv.Value,"文件已改变或缺失，已停止操作："+kv.Key);
        }
        foreach(var folder in new[]{App,Agent}){
            string path=Path.Combine(baseDir,folder);
            Plain(path);
            Check(!Directory.EnumerateDirectories(path).Any(),"检测到额外的子目录，已保留："+path);
            foreach(var file in Directory.GetFiles(path)){
                Plain(file);
                string relative=folder+"/"+Path.GetFileName(file);
                Check(files.ContainsKey(relative)||relative==App+"/"+Remove,"保留未知文件，停止操作："+file);
            }
        }
        if(complete){
            string proof=Path.Combine(baseDir,App,Remove);
            Check(File.Exists(proof),"缺少卸载程序。");
#if INSTALLER
            using(var zip=new ZipArchive(Resource("payload"),ZipArchiveMode.Read))
            using(var stream=zip.GetEntry(App+"/"+Remove).Open())
                Check(Hash(proof)==Digest(stream),"卸载程序校验失败。");
#else
            Check(Hash(proof)==Hash(Application.ExecutablePath),"卸载程序版本不匹配。");
#endif
        }
    }
    // Only remove explicitly identified files. Unknown files prevent empty-directory deletion.
    void ClearStage(string stage){
        foreach(var file in files.Keys.Concat(new[]{App+"/"+Remove})){
            string path=Path.Combine(stage,file);
            if(File.Exists(path))File.Delete(path);
        }
        foreach(var dir in new[]{App,Agent,""}) {
            string path=Path.Combine(stage,dir);
            if(Directory.Exists(path)&&!Directory.EnumerateFileSystemEntries(path).Any())Directory.Delete(path);
        }
    }
    bool Install(bool injectFailure){
        Idle();
        if(Directory.Exists(PathAt(App))){
            var previous=Previous();
            if(previous==null)return false;
            Upgrade(previous,injectFailure);
            return true;
        }
        Check(!Directory.Exists(PathAt(Prior)),"上次安装留有旧版 Agent，请核对后再试。");
        foreach(var exe in new[]{Ui,Remove})Check(!File.Exists(LinkPath(exe)),"存在同名快捷方式，已保留。");
        if(Directory.Exists(PathAt(Agent)))
            Check(File.Exists(PathAt(Agent+@"\ScreenDeck.Agent.exe")),"已有同名目录，未覆盖。");
        Directory.CreateDirectory(root);
        string stage=PathAt(".install-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(stage);
        bool old=false,agent=false,app=false;
        var links=new List<string>();
        try {
            Extract(stage);
            Idle();
            if(Directory.Exists(PathAt(Agent))){Directory.Move(PathAt(Agent),PathAt(Prior));old=true;}
            Directory.Move(Path.Combine(stage,Agent),PathAt(Agent));agent=true;
            if(injectFailure)throw new IOException("SIMULATED");
            Directory.Move(Path.Combine(stage,App),PathAt(App));app=true;
            Directory.CreateDirectory(menu);
            foreach(var exe in new[]{Ui,Remove}){
                Check(!File.Exists(LinkPath(exe)),"快捷方式已变化。");
                Shortcut(LinkPath(exe),ProgramPath(exe));links.Add(exe);
            }
            Verify(root,true);
            return true;
        } catch {
            foreach(var exe in links)if(PointsTo(LinkPath(exe),ProgramPath(exe)))File.Delete(LinkPath(exe));
            if(app)Directory.Move(PathAt(App),Path.Combine(stage,App));
            if(agent)Directory.Move(PathAt(Agent),Path.Combine(stage,Agent));
            if(old)Directory.Move(PathAt(Prior),PathAt(Agent));
            throw;
        } finally {ClearStage(stage);}
    }
    bool Integrated(){
        if(sandbox)return File.Exists(PathAt("mock-integrated"));
        using(var key=Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\SunshineService")){
            if(key==null)return false;
            var svc=((string)key.GetValue("ImagePath")).Trim().Trim('"');
            Check(File.Exists(svc)&&Path.GetFileName(svc).Equals("sunshinesvc.exe",StringComparison.OrdinalIgnoreCase),"无法核对 Sunshine 路径。");
            var dir=Path.Combine(Directory.GetParent(Path.GetDirectoryName(svc)).FullName,"config");
            var conf=File.ReadAllText(Path.Combine(dir,"sunshine.conf"));
            Check(!System.Text.RegularExpressions.Regex.IsMatch(conf,@"(?im)^\s*file_apps\s*="),"自定义 Sunshine 清单，请先人工核对。");
            return File.ReadAllText(Path.Combine(dir,"apps.json")).IndexOf(Agent,StringComparison.OrdinalIgnoreCase)>=0;
        }
    }
    void Uninstall(){
        Idle();
        Verify(root,true);
        // A shortcut may have launched us with Application as the current
        // directory. Windows keeps that directory open until we leave it.
        Environment.CurrentDirectory=root;
        bool old=Directory.Exists(PathAt(Prior));
        if(old)Check(File.Exists(PathAt(Prior+@"\ScreenDeck.Agent.exe")),"旧版 Agent 不完整。");
        if(!old)Check(!Integrated(),"Sunshine 仍引用此 Agent。请在 Sunshine 集成页先卸载入口并确认服务正常。");
        if(!sandbox)Check(!PointsTo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Startup),"ScreenDeck.lnk"),ProgramPath(Ui)),
            "请先在自动化页面关闭登录启动。");
        string stage=PathAt(".remove-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(stage);
        bool app=false,agent=false,restored=false;
        var removed=new List<string>();
        try{
            Directory.Move(PathAt(App),Path.Combine(stage,App));app=true;
            Directory.Move(PathAt(Agent),Path.Combine(stage,Agent));agent=true;
            if(old){Directory.Move(PathAt(Prior),PathAt(Agent));restored=true;}
            Verify(stage,true);
            foreach(var exe in new[]{Ui,Remove}){
                if(PointsTo(LinkPath(exe),ProgramPath(exe))){File.Delete(LinkPath(exe));removed.Add(exe);}
            }
        }catch{
            if(restored)Directory.Move(PathAt(Agent),PathAt(Prior));
            if(agent)Directory.Move(Path.Combine(stage,Agent),PathAt(Agent));
            if(app)Directory.Move(Path.Combine(stage,App),PathAt(App));
            foreach(var exe in removed)Shortcut(LinkPath(exe),ProgramPath(exe));
            if(!Directory.EnumerateFileSystemEntries(stage).Any())Directory.Delete(stage);
            throw;
        }
        ClearStage(stage);
        if(Directory.Exists(menu)&&!Directory.EnumerateFileSystemEntries(menu).Any())Directory.Delete(menu);
    }
    static void MustReject(Action attempt){
        try{attempt();}catch(IOException){return;}
        throw new Exception("Expected a safety stop");
    }
    static void Offline(){
        var cwd=Environment.CurrentDirectory;
        string test=Path.Combine(Environment.CurrentDirectory,"fixture-"+Guid.NewGuid().ToString("N").Substring(0,12));
        Directory.CreateDirectory(test);
        var s=new Setup(test);
        Directory.CreateDirectory(s.root);
        string user=s.PathAt("manual.json");
        File.WriteAllText(user,"preserve");
        Check(s.Install(false)&&!s.Install(false),"fresh install / repeat");
        using(var child=Process.Start(new ProcessStartInfo(s.ProgramPath(Remove),"--offline-test"){
            WorkingDirectory=s.root,UseShellExecute=false,CreateNoWindow=true})){
            Check(child.WaitForExit(15000)&&child.ExitCode==0,"standalone uninstaller inventory");
        }
        Check(PointsTo(s.LinkPath(Ui),s.ProgramPath(Ui))&&PointsTo(s.LinkPath(Remove),s.ProgramPath(Remove)),"shortcuts");
        var binary=s.ProgramPath(Ui);
        var original=File.ReadAllBytes(binary);
        File.AppendAllText(binary,"changed");
        MustReject(s.Uninstall);
        Check(File.ReadAllBytes(binary).Length>original.Length,"changed file removed");
        File.WriteAllBytes(binary,original);
        File.WriteAllText(s.PathAt("mock-integrated"),"yes");
        MustReject(s.Uninstall);
        File.Delete(s.PathAt("mock-integrated"));
        var extra=s.ProgramPath("local.txt");
        File.WriteAllText(extra,"preserve");
        MustReject(s.Uninstall);
        Check(File.ReadAllText(extra)=="preserve","extra file");File.Delete(extra);
        var pending=s.PathAt(@"layouts\pending.json");
        Directory.CreateDirectory(Path.GetDirectoryName(pending));
        File.WriteAllText(pending,"test");MustReject(s.Uninstall);File.Delete(pending);
        try{
            Environment.CurrentDirectory=s.PathAt(App);
            s.Uninstall();
        }finally{Environment.CurrentDirectory=cwd;}
        Check(!Directory.Exists(s.PathAt(App))&&!Directory.Exists(s.PathAt(Agent)),"clean uninstall");
        Directory.CreateDirectory(s.PathAt(Agent));
        var legacy=s.PathAt(Agent+@"\ScreenDeck.Agent.exe");
        File.WriteAllText(legacy,"legacy");
        try{s.Install(true);throw new Exception("failure not injected");}catch(IOException e){if(e.Message!="SIMULATED")throw;}
        Check(File.ReadAllText(legacy)=="legacy","rollback");
        if(Directory.Exists(Path.Combine(cwd,"previous")))s.TestUpgrade(cwd,user,legacy);
        s.Install(false);
        try{s.Uninstall();}finally{Environment.CurrentDirectory=cwd;}
        Check(File.ReadAllText(legacy)=="legacy"&&File.ReadAllText(user)=="preserve","legacy restoration");
        File.Delete(legacy);File.Delete(user);
        Directory.Delete(Path.GetDirectoryName(pending));Directory.Delete(s.PathAt(Agent));Directory.Delete(s.root);Directory.Delete(test);
    }

    [STAThread]
    static int Main(string[] args){
        Application.EnableVisualStyles();
        bool test=args.Length==1&&args[0]=="--offline-test";
        try{
#if INSTALLER
            if(test){Offline();return 0;}
#else
            if(test){
                // Uninstall only copies we create in a unique child of the fixture.
                var source=Environment.CurrentDirectory;
                string isolated=Path.Combine(source,"u-"+Guid.NewGuid().ToString("N").Substring(0,10));
                var copy=new Setup(isolated);
                copy.Verify(source,true);
                foreach(var folder in new[]{App,Agent})Directory.CreateDirectory(copy.PathAt(folder));
                foreach(var file in copy.files.Keys.Concat(new[]{App+"/"+Remove}))
                    File.Copy(Path.Combine(source,file),copy.PathAt(file));
                try{
                    Environment.CurrentDirectory=copy.PathAt(App);
                    copy.Uninstall();
                }finally{Environment.CurrentDirectory=source;}
                Directory.Delete(copy.root);
                Directory.Delete(isolated);
                return 0;
            }
#endif
            var s=new Setup(null);
#if !INSTALLER
            if(String.Equals(Application.ExecutablePath,s.ProgramPath(Remove),StringComparison.OrdinalIgnoreCase)){
                var temp=Path.Combine(Path.GetTempPath(),"ScreenDeck-"+Guid.NewGuid().ToString("N")+".exe");
                File.Copy(Application.ExecutablePath,temp);
                Check(Hash(temp)==Hash(Application.ExecutablePath),"临时卸载程序校验失败。");
                Process.Start(new ProcessStartInfo(temp,"--wait "+Process.GetCurrentProcess().Id){
                    WorkingDirectory=Path.GetDirectoryName(temp),UseShellExecute=false});
                return 0;
            }
            int pid;
            if(args.Length==2&&args[0]=="--wait"&&int.TryParse(args[1],out pid)){
                try{using(var parent=Process.GetProcessById(pid))parent.WaitForExit(5000);}catch(ArgumentException){}
            }
#endif
            using(var mutex=new Mutex(false,@"Local\ScreenDeck.Install",out first)){
                Check(first,"另一个安装或卸载操作正在运行。");
#if INSTALLER
                Runtime();
                s.Idle();
                bool installed=Directory.Exists(s.PathAt(App));
                bool upgrade=installed && s.Previous()!=null;
                var message=(upgrade?"升级 ScreenDeck 0.1.0 → 0.2.0\n替换程序和 Agent，保留原快捷方式及首次安装前的 Agent 备份。":
                    installed?"核验已经安装的 ScreenDeck 0.2.0 文件。":"安装 ScreenDeck 0.2.0，创建开始菜单快捷方式，已有会话版 Agent 将备份并替换。")
                    +"\n\n"+s.root+"\n保留预设、日志和布局，不安装驱动，不修改 Sunshine。\n\n请先结束串流并退出托盘程序。是否继续？";
                if(MessageBox.Show(message,Product,MessageBoxButtons.YesNo,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)!=DialogResult.Yes)return 2;
                bool changed=s.Install(false);
                MessageBox.Show(changed?(upgrade?"升级完成。设置和备份已保留。":"安装成功。请从开始菜单打开 ScreenDeck。"):"已安装相同版本，文件校验通过。",Product);
#else
                if(MessageBox.Show("卸载本版本并移除开始菜单快捷方式？\n如有安装前的 Agent 将恢复原版。保留用户设置、日志、备份和第三方软件。",Product,MessageBoxButtons.YesNo,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)!=DialogResult.Yes)return 2;
                s.Uninstall();
                MessageBox.Show("卸载完成。个人数据已保留。",Product);
#endif
            }
            return 0;
        }catch(Exception ex){
            if(test)File.WriteAllText("setup-test-error.txt",ex.ToString());
            else MessageBox.Show(ex.Message,Product,MessageBoxButtons.OK,MessageBoxIcon.Error);
            return 1;
        }
    }
    static bool first;
}

