// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.IO;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Kite {
// Checks and transfers run on demand. State and form changes stay on the UI thread.
internal sealed class Updates:IDisposable {
    readonly Desk app;
    readonly Preferences prefs;
    readonly bool offline;
    internal UpdateWindow Window {get;private set;}
    CancellationTokenSource work;
    bool disposed,manual;
    internal UpdateRelease Release {get;private set;}
    internal bool Downloading {get;private set;}
    internal int Percent {get;private set;}
    internal string Status {get;private set;}
    internal bool Busy {get{return work!=null;}}
    internal bool Badge {get{return Release!=null&&prefs.SkippedUpdate!=Release.Version;}}
    internal Updates(Desk desk,bool disabled){
        app=desk;prefs=app.Prefs;offline=disabled;
        Status="检查 GitHub 上的最新正式版";
    }
    void Refresh(){
        if(disposed)return;
        app.RefreshUpdateBadge();
        if(Window!=null&&!Window.IsDisposed)Window.Sync();
    }
    internal static bool Due(Preferences p,long now){
        return p.AutoCheck&&(p.UpdateChecked<=0||p.UpdateChecked>now||now-p.UpdateChecked>=TimeSpan.TicksPerDay);
    }
    internal void Tick(){
        if(!disposed&&!offline&&!Busy&&Due(prefs,DateTime.UtcNow.Ticks))Check(false);
    }
    internal void Open(){
        if(disposed)return;
        if(Window==null||Window.IsDisposed){
            Window=new UpdateWindow(app);
            Window.FormClosed+=delegate{
                Window=null;
                if(manual)Cancel();
            };
        }
        if(offline)return;
        Window.WindowState=FormWindowState.Normal;
        Window.Show();Window.Activate();
        if(!Busy&&Release==null)Check(true);
        else manual=true;
    }
    internal void Toggle(){
        prefs.AutoCheck=!prefs.AutoCheck;
        if(!prefs.AutoCheck&&!manual)Cancel();
        app.Persist();Refresh();
    }
    internal void Skip(){
        if(Busy||Release==null)return;
        prefs.SkippedUpdate=Badge?Release.Version:"";
        app.Persist();Refresh();
    }
    internal void Cancel(){if(work!=null)work.Cancel();}
    static string Error(Exception ex){
        if(ex is InvalidDataException)return ex.Message;
        if(ex is WebException)return "无法连接 GitHub，请检查网络后重试。";
        if(ex is IOException||ex is UnauthorizedAccessException)return "读写失败，请检查网络、可用空间和目录写入权限。";
        return "暂时无法更新，请稍后重试。";
    }
    static void EnsureUI(){
        if(SynchronizationContext.Current==null)
            SynchronizationContext.SetSynchronizationContext(new WindowsFormsSynchronizationContext());
    }
    internal async void Check(bool requested){
        if(offline||disposed||Busy)return;
        EnsureUI();
        manual=requested;
        work=new CancellationTokenSource();
        var token=work.Token;
        Status="正在检查更新…";
        Refresh();
        try{
            var result=await Task.Run(()=>UpdateFeed.Check(token));
            token.ThrowIfCancellationRequested();
            Release=result!=null&&result.Newer?result:null;
            Status=result==null?"暂未找到正式版更新清单":Release==null?"当前已是最新版本":"发现新版本  v"+Release.Version;
        }catch(Exception ex){
            Status=token.IsCancellationRequested?"已取消检查":Error(ex);
        }finally{
            if(!disposed&&!token.IsCancellationRequested){
                prefs.UpdateChecked=DateTime.UtcNow.Ticks;
                app.Persist();
            }
            work.Dispose();work=null;
            Refresh();
        }
    }
    internal async void Install(){
        if(offline||disposed||Busy||Release==null)return;
        EnsureUI();
        var release=Release;
        var stage=new UpdateStage();
        work=new CancellationTokenSource();
        var token=work.Token;
        var owner=work;
        bool handedOff=false;
        manual=Downloading=true;Percent=0;Status="正在下载  v"+release.Version;
        Refresh();
        IProgress<int> progress=new Progress<int>(delegate(int percent){
            if(disposed||work!=owner)return;
            Percent=percent;
            if(percent==100)Status="正在校验更新文件…";
            if(Window!=null&&!Window.IsDisposed)Window.Invalidate();
        });
        try{
            await Task.Run(delegate{
                try{stage.Prepare(release,progress.Report,token);}
                catch{stage.Cancel();throw;}
            });
            token.ThrowIfCancellationRequested();
            if(disposed)return;
            app.StartUpdate(stage);
            handedOff=true;
            app.Exit();
        }catch(Exception ex){
            Status=token.IsCancellationRequested?"下载已取消":Error(ex);
        }finally{
            if(!handedOff)stage.Cancel();
            work.Dispose();work=null;Downloading=false;
            Refresh();
        }
    }
    public void Dispose(){
        if(disposed)return;
        disposed=true;Cancel();
        if(Window!=null)Window.Dispose();
    }
}
}
