using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;

internal sealed partial class Setup {
    void Extract(string stage){
        using(var zip=new ZipArchive(Resource("payload"),ZipArchiveMode.Read)){
            foreach(var entry in zip.Entries){
                string key=entry.FullName;
                Check(files.ContainsKey(key)||key==App+"/"+Remove,"安装包包含未知文件。");
                string path=Path.Combine(stage,key);
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                using(var source=entry.Open())
                using(var dest=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None))
                    source.CopyTo(dest);
            }
        }
        Verify(stage,true);
    }

    // Trust only complete release manifests compiled into this installer.
    // Never execute a prior uninstaller to discover which files it owns.
    Setup Identify(string source){
        string proof=Path.Combine(source,App,Remove);
        Plain(proof);
        Check(File.Exists(proof),"旧版卸载程序缺失，未覆盖任何文件。");
        string hash=Hash(proof);
        foreach(string key in Assembly.GetExecutingAssembly().GetManifestResourceNames()
                     .Where(x=>x.StartsWith("previous."))){
            var old=new Setup(sandbox?Directory.GetParent(root).FullName:null,key);
            if(old.files[App+"/"+Remove]!=hash)continue;
            old.Verify(source,false);
            return old;
        }
        throw new IOException("无法识别此版本或文件已变化。仅支持从受支持的 0.1.0、0.2.0、0.2.1、0.2.2、0.3.0、0.4.0 或 0.4.1 升级，禁止降级。原文件已保留。");
    }

    Setup Previous(){
        try{Verify(root,true);return null;}
        catch(IOException){return Identify(root);}
    }

    void Upgrade(Setup old,bool injectFailure){
        foreach(string exe in new[]{Ui,Remove}){
            string link=LinkPath(exe);
            Plain(link);
            Check(!File.Exists(link)||PointsTo(link,ProgramPath(exe)),"快捷方式指向其他程序，已停止升级。");
        }
        if(Directory.Exists(PathAt(Prior)))
            Check(File.Exists(PathAt(Prior+@"\ScreenDeck.Agent.exe")),"首次安装前的 Agent 备份不完整。");
        string work=PathAt(".upgrade-"+Guid.NewGuid().ToString("N"));
        string before=Path.Combine(work,"before"),after=Path.Combine(work,"after");
        Directory.CreateDirectory(before);
        bool savedUi=false,savedAgent=false,newAgent=false,newUi=false;
        try{
            Extract(after);
            Idle(work);
            old.Verify(root,false);
            Directory.Move(PathAt(App),Path.Combine(before,App));savedUi=true;
            Directory.Move(PathAt(Agent),Path.Combine(before,Agent));savedAgent=true;
            Directory.Move(Path.Combine(after,Agent),PathAt(Agent));newAgent=true;
            if(injectFailure)throw new IOException("SIMULATED");
            Directory.Move(Path.Combine(after,App),PathAt(App));newUi=true;
            Verify(root,true);
        }catch(Exception error){
            try{
                if(newUi)Directory.Move(PathAt(App),Path.Combine(after,App));
                if(newAgent)Directory.Move(PathAt(Agent),Path.Combine(after,Agent));
                if(savedAgent)Directory.Move(Path.Combine(before,Agent),PathAt(Agent));
                if(savedUi)Directory.Move(Path.Combine(before,App),PathAt(App));
                old.Verify(root,false);
            }catch(Exception rollback){
                throw new IOException("升级失败，无法确认还原。请勿启动串流，保留目录 "+work+"\n"+error.Message+"\n"+rollback.Message,rollback);
            }
            ClearStage(after);
            Directory.Delete(before);
            Directory.Delete(work);
            throw;
        }
        // Commit has completed. Never roll back using partially cleaned backups.
        try{
            old.Verify(before,false);
            old.ClearStage(before);
            Directory.Delete(after);
            Directory.Delete(work);
        }catch(IOException){
            throw new IOException("升级已生效，旧文件清理未完成。请保留并核对 "+work);
        }
    }

    void TestUpgrade(string cwd,string user,string legacy){
        Check(sandbox,"只允许在副本中运行。");
        string source=Path.Combine(cwd,"previous");
        var old=Identify(source);
        Directory.Move(PathAt(Agent),PathAt(Prior));
        foreach(var folder in new[]{App,Agent})Directory.CreateDirectory(PathAt(folder));
        foreach(string file in old.files.Keys)File.Copy(Path.Combine(source,file),PathAt(file));
        Directory.CreateDirectory(menu);
        foreach(string exe in new[]{Ui,Remove})Shortcut(LinkPath(exe),ProgramPath(exe));
        string stream=PathAt("stream-mode.json"),layout=PathAt(@"placement\panel.json");
        Directory.CreateDirectory(PathAt("placement"));
        File.WriteAllText(stream,"keep-stream");
        File.WriteAllText(user+".bak","keep-manual-backup");
        File.WriteAllText(stream+".bak","keep-stream-backup");
        File.WriteAllText(layout,"keep-layout");
        string extra=ProgramPath("user.txt");
        string interrupted=PathAt(".upgrade-interrupted");
        Directory.CreateDirectory(interrupted);MustReject(()=>Install(false));Directory.Delete(interrupted);
        File.WriteAllText(extra,"mine");MustReject(()=>Install(false));File.Delete(extra);
        string pending=PathAt(@"layouts\pending.json");
        File.WriteAllText(pending,"pending");MustReject(()=>Install(false));File.Delete(pending);
        string binary=ProgramPath(Ui);
        File.AppendAllText(binary,"modified");MustReject(()=>Install(false));
        File.Copy(Path.Combine(source,App,Ui),binary,true);
        try{Install(true);throw new Exception("rollback was not exercised");}
        catch(IOException ex){if(ex.Message!="SIMULATED")throw;}
        old.Verify(root,false);
        Check(File.ReadAllText(user+".bak")=="keep-manual-backup" &&
              File.ReadAllText(stream+".bak")=="keep-stream-backup","rollback preset backups");
        Check(Install(false)&&!Install(false),"upgrade / repeat");
        Check(File.ReadAllText(user)=="preserve"&&File.ReadAllText(PathAt(Prior+@"\ScreenDeck.Agent.exe"))=="legacy","upgrade data");
        foreach(string exe in new[]{Ui,Remove})Check(PointsTo(LinkPath(exe),ProgramPath(exe)),"upgraded shortcut");
        try{Uninstall();}finally{Environment.CurrentDirectory=cwd;}
        Check(File.ReadAllText(legacy)=="legacy","original agent after upgrade");
        Check(File.ReadAllText(stream)=="keep-stream" && File.ReadAllText(layout)=="keep-layout","preserve stream and placement");
        Check(File.ReadAllText(user+".bak")=="keep-manual-backup" &&
              File.ReadAllText(stream+".bak")=="keep-stream-backup","preserve preset backups");
        // Only files created in this isolated upgrade fixture.
        File.Delete(user+".bak");
        File.Delete(stream+".bak");
        File.Delete(stream);
        File.Delete(layout);
        Directory.Delete(Path.GetDirectoryName(layout));
    }
}
