// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Kite {
// All paths belong to one random transaction in the executable directory.
// The old, running build supplies the short-lived installer and rollback logic.
internal sealed class UpdateStage {
    const string Prefix=".kite-update-";
    readonly string id,root,program,helper,backup,download,manifest;
    internal UpdateStage():this(Guid.NewGuid()){}
    UpdateStage(Guid token){
        id=token.ToString("N");
        root=AppDomain.CurrentDomain.BaseDirectory;
        program=Path.Combine(root,"Kitewisp.exe");
        string stem=Path.Combine(root,Prefix+id);
        helper=stem+".exe";backup=stem+".bak";download=stem+".part";manifest=stem+".update";
    }
    static bool Same(string a,string b){return String.Equals(a,b,StringComparison.OrdinalIgnoreCase);}
    string Signal {get{return Brand.Ipc+"Ready."+id;}}
    internal void Prepare(UpdateRelease release,Action<int> progress,CancellationToken token){
        if(!Same(Application.ExecutablePath,program))throw new IOException("请先将主程序命名为 Kitewisp.exe 再更新。");
        Storage.CheckSpace(root,release.Size+new FileInfo(program).Length*2);
        using(var output=new FileStream(download,FileMode.CreateNew,FileAccess.Write,FileShare.None)){
            UpdateFeed.Download(release,output,progress,token);
            output.Flush(true);
        }
        token.ThrowIfCancellationRequested();
        release.Validate(download);
        using(var file=new FileStream(manifest,FileMode.CreateNew,FileAccess.Write,FileShare.None))
            file.Write(release.Manifest,0,release.Manifest.Length);
        File.Copy(program,helper);
        token.ThrowIfCancellationRequested();
    }
    internal void Begin(bool hidden){
        using(var self=Process.GetCurrentProcess())
        using(var worker=Launch(helper,"--apply-update "+id+" "+self.Id+(hidden?" hidden":""))){}
    }
    Process Launch(string path,string args){
        return Process.Start(new ProcessStartInfo(path,args){WorkingDirectory=root,UseShellExecute=false,CreateNoWindow=true});
    }
    static void Remove(string path){
        try{File.Delete(path);}catch(IOException){}catch(UnauthorizedAccessException){}
    }
    internal void Cancel(){
        Remove(download);Remove(manifest);Remove(helper);
    }
    // The restarted process removes the installer after Windows releases it.
    internal static void Started(string token,bool success){
        Guid key;
        if(!Guid.TryParseExact(token,"N",out key))return;
        var stage=new UpdateStage(key);
        if(success){
            EventWaitHandle ready;
            if(!EventWaitHandle.TryOpenExisting(stage.Signal,out ready))return;
            using(ready)ready.Set();
        }
        Task.Run(delegate{
            for(int i=0;i<80&&File.Exists(stage.helper);i++){
                Thread.Sleep(250);Remove(stage.helper);
            }
        });
    }
    internal static int Apply(string[] args){
        Guid key;int pid;
        if((args.Length!=3&&args.Length!=4)||!Guid.TryParseExact(args[1],"N",out key)||!int.TryParse(args[2],out pid)||pid<=0)return 2;
        var stage=new UpdateStage(key);
        if(!Same(stage.helper,Application.ExecutablePath))return 2;
        return stage.Replace(pid,args.Length==4&&args[3]=="hidden");
    }
    int Replace(int parent,bool hidden){
        bool replaced=false;
        string suffix=hidden?" hidden":"";
        try{
            try{
                using(var proc=Process.GetProcessById(parent)){
                    if(!proc.HasExited&&!proc.WaitForExit(30000))return 3;
                }
            }catch(ArgumentException){} // The parent already exited.
            if(File.Exists(backup)||new FileInfo(manifest).Length>UpdateRelease.ManifestLimit)throw new InvalidDataException();
            var release=UpdateRelease.Parse(File.ReadAllBytes(manifest));
            if(!release.Newer||FileVersionInfo.GetVersionInfo(program).ProductVersion!=Brand.Version)
                throw new InvalidDataException("版本已经变化，请重新检查。");
            release.Validate(download);
            // Give a wallpaper renderer or an antivirus scanner time to release the image.
            for(int i=0;;i++){
                try{File.Replace(download,program,backup);replaced=true;break;}
                catch(IOException){if(i==15||File.Exists(backup))throw;Thread.Sleep(250);}
            }
            release.Validate(program);
            using(var ready=new EventWaitHandle(false,EventResetMode.ManualReset,Signal))
            using(var child=Launch(program,"--updated "+id+suffix)){
                for(int i=0;i<180&&!child.HasExited;i++){
                    if(ready.WaitOne(250)&&!child.WaitForExit(1200)){
                        Remove(backup);
                        return 0;
                    }
                }
                // Only this launch belongs to us. Never terminate by process name.
                if(!child.HasExited){child.Kill();child.WaitForExit(5000);}
                throw new InvalidOperationException("新版没有完成启动。");
            }
        }catch(Exception ex){
            Log.Error(ex);
            try{
                if(replaced){
                    for(int i=0;;i++){
                        try{File.Replace(backup,program,null);break;}
                        catch(IOException){if(i==20)throw;Thread.Sleep(250);}
                    }
                }
                using(var old=Launch(program,"--rollback "+id+suffix)){}
            }catch(Exception restore){
                Log.Error(restore);
                MessageBox.Show("自动恢复未完成。请检查程序目录和 Kite.log。\n保留的旧版路径为\n"+backup,Brand.Name);
            }
            return 1;
        }finally{
            Remove(download);Remove(manifest);
        }
    }
}
}
