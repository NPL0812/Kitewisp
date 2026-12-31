using System;
using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

namespace Kite {
internal enum ActionMode { Run, Pause, Stop }
internal enum Condition { Fullscreen, Maximized, Focus, Battery, DisplayOff, Desktop }

internal sealed class PlaybackRules {
    internal static readonly string[] Keys={"fullscreen","maximized","focus","battery","displayOff"};
    internal static readonly string[] Labels={"其他应用全屏","其他应用最大化","普通窗口在前台","使用电池供电","显示器休眠"};
    internal static readonly string[] ShortNames={"全屏","最大化","前台窗口","电池供电","屏幕休眠","桌面"};
    static readonly ActionMode[] Default={ActionMode.Stop,ActionMode.Pause,ActionMode.Run,ActionMode.Stop,ActionMode.Stop};
    internal readonly ActionMode[] Values=(ActionMode[])Default.Clone();

    internal void Reset(){Array.Copy(Default,Values,Default.Length);}
    internal void Read(string key,string value){
        for(int i=0;i<Keys.Length;i++) if(key=="playback."+Keys[i]){
            if(value=="run")Values[i]=ActionMode.Run;
            if(value=="pause")Values[i]=ActionMode.Pause;
            if(value=="stop")Values[i]=ActionMode.Stop;
        }
    }
    internal void Write(StringBuilder text){
        for(int i=0;i<Keys.Length;i++)text.Append("playback.").Append(Keys[i]).Append('=').AppendLine(Values[i].ToString().ToLowerInvariant());
    }
    internal ActionMode Mode(Condition reason){return reason==Condition.Desktop?ActionMode.Run:Values[(int)reason];}
    // Foreground cases are mutually exclusive. Power conditions can impose a stricter rule.
    internal Condition Choose(Condition window,bool battery,bool screenOff){
        Condition reason=window;
        if(battery&&Mode(Condition.Battery)>=Mode(reason))reason=Condition.Battery;
        if(screenOff&&Mode(Condition.DisplayOff)>=Mode(reason))reason=Condition.DisplayOff;
        return reason;
    }
}

internal sealed class PlaybackMonitor : NativeWindow,IDisposable {
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern bool IsIconic(IntPtr w);
    [DllImport("user32.dll")] static extern bool IsZoomed(IntPtr w);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr w,out int pid);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern int GetClassName(IntPtr w,[Out] char[] name,int n);
    [ThreadStatic]static char[] nameBuffer;
    static readonly string[] shellClasses={"Progman","WorkerW","Shell_TrayWnd","Shell_SecondaryTrayWnd",
        "NotifyIconOverflowWindow","#32768","XamlExplorerHostIslandWindow","Windows.UI.Core.CoreWindow.Desktop"};
    static bool IsShellClass(IntPtr window){
        var buffer=nameBuffer??(nameBuffer=new char[96]);
        int count=GetClassName(window,buffer,buffer.Length);
        foreach(string cls in shellClasses){
            if(cls.Length!=count)continue;
            int n=0;
            while(n<count&&buffer[n]==cls[n])n++;
            if(n==count)return true;
        }
        return false;
    }
    [StructLayout(LayoutKind.Sequential)]struct Power {
        internal byte line,battery,percent,saver;
        internal uint remaining,full;
    }
    [DllImport("kernel32.dll")]static extern bool GetSystemPowerStatus(out Power status);
    [DllImport("user32.dll")] static extern bool GetClientRect(IntPtr w,out Win.Bounds rect);
    [DllImport("user32.dll")] static extern bool ClientToScreen(IntPtr w,ref Point point);
    [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr w,int attr,out Win.Bounds bounds,int length);
    [DllImport("user32.dll",SetLastError=true)] static extern IntPtr RegisterPowerSettingNotification(IntPtr w,ref Guid id,int flags);
    [DllImport("user32.dll")] static extern bool UnregisterPowerSettingNotification(IntPtr id);
    static readonly Guid DisplayGuid=new Guid("6FE69556-704A-47A0-8F24-C28D936FDA47");
    static readonly int ownPid=CurrentPid();
    static int CurrentPid(){using(var p=Process.GetCurrentProcess())return p.Id;}
    IntPtr registration;
    bool off,suspended;
    internal event Action SessionEnding;
    internal PlaybackMonitor(){
        // A hidden top-level window receives both monitor and system power changes.
        CreateHandle(new CreateParams {Caption=Brand.Prefix+"电源状态",Style=unchecked((int)0x80000000),ExStyle=0x08000080});
        Guid id=DisplayGuid;
        registration=RegisterPowerSettingNotification(Handle,ref id,0);
        if(registration==IntPtr.Zero)Log.Error(new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error()));
    }
    protected override void WndProc(ref Message msg){
        // WM_ENDSESSION with TRUE confirms logoff; never react to a cancelled shutdown.
        if(msg.Msg==0x16&&msg.WParam!=IntPtr.Zero&&SessionEnding!=null)SessionEnding();
        if(msg.Msg==0x218){
            int code=msg.WParam.ToInt32();
            if(code==0x8013&&msg.LParam!=IntPtr.Zero &&
               (Guid)Marshal.PtrToStructure(msg.LParam,typeof(Guid))==DisplayGuid&&Marshal.ReadInt32(msg.LParam,16)>=4)
                off=Marshal.ReadInt32(msg.LParam,20)==0; // 2 is dimmed, still visible
            if(code==4)suspended=true;
            if(code==7||code==18){suspended=false;off=false;}
        }
        base.WndProc(ref msg);
    }
    static bool Covers(Rectangle a,Rectangle b){
        return a.Left<=b.Left+2&&a.Top<=b.Top+2&&a.Right>=b.Right-2&&a.Bottom>=b.Bottom-2;
    }
    internal static Condition Classify(Rectangle monitor,Rectangle area,Rectangle bounds,Rectangle client,bool zoom,bool caption){
        if(!bounds.IntersectsWith(monitor))return Condition.Desktop;
        if(Covers(client,monitor)||(!caption&&Covers(bounds,monitor)&&!zoom))return Condition.Fullscreen;
        // GetWindowRect can include a maximized window's invisible resize
        // border on an adjacent display. Ignore a border-only intersection.
        if(zoom&&client.Width>0&&client.Height>0&&!client.IntersectsWith(monitor)&&!Covers(bounds,area))
            return Condition.Desktop;
        if(zoom||Covers(bounds,area))return Condition.Maximized;
        return Condition.Focus;
    }
    internal static Condition WindowCondition(IntPtr w,bool allDisplays=false){
        if(w==IntPtr.Zero||!Win.IsWindowVisible(w)||IsIconic(w))return Condition.Desktop;
        int pid;GetWindowThreadProcessId(w,out pid);
        if(pid==ownPid)return Condition.Desktop;
        if(IsShellClass(w))return Condition.Desktop;
        Win.Bounds frame,inside;
        if(DwmGetWindowAttribute(w,9,out frame,16)!=0&&!Win.GetWindowRect(w,out frame))return Condition.Desktop;
        var rect=Rectangle.FromLTRB(frame.left,frame.top,frame.right,frame.bottom);
        var origin=Point.Empty;
        var client=Rectangle.Empty;
        if(GetClientRect(w,out inside)&&ClientToScreen(w,ref origin))
            client=new Rectangle(origin,new Size(inside.right,inside.bottom));
        int style=Win.GetWindowLong(w,-16);
        bool caption=(style&0xc00000)==0xc00000;
        var screen=allDisplays?DisplayArea.At(w,false):DisplayArea.Primary;
        return Classify(screen.Bounds,screen.Work,rect,client,IsZoomed(w),caption);
    }
    internal Condition Read(PlaybackRules rules,bool allDisplays=false){
        Power power;
        bool battery=GetSystemPowerStatus(out power)&&power.line==0&&power.battery!=128;
        return rules.Choose(WindowCondition(GetForegroundWindow(),allDisplays),battery,off||suspended);
    }
    public void Dispose(){
        if(registration!=IntPtr.Zero){UnregisterPowerSettingNotification(registration);registration=IntPtr.Zero;}
        if(Handle!=IntPtr.Zero)DestroyHandle();
    }
}

// Only the owner of the wallpaper process can stop it and re-create it later.
// Never persist an automatic stop as a user disabling their wallpaper.
internal sealed class PlaybackController {
    Wallpaper wall;
    readonly Preferences prefs;
    internal bool ManualPause,Faulted;
    internal Condition Reason=Condition.Desktop;
    internal ActionMode Automatic {get{return prefs.Rules.Mode(Reason);}}
    internal bool Blocked {get{return prefs.UseScene&&wall.Current.Supported&&!Faulted&&Automatic!=ActionMode.Run;}}
    internal PlaybackController(Preferences data,Wallpaper scene){prefs=data;wall=scene;}
    internal void Replace(Wallpaper next){wall=next;Faulted=ManualPause=false;}
    internal ActionMode Desired {
        get{
            if(!prefs.UseScene||Faulted||Automatic==ActionMode.Stop)return ActionMode.Stop;
            return ManualPause?ActionMode.Pause:Automatic;
        }
    }
    internal void Apply(Condition reason){
        Reason=reason;
        if(wall.CheckExit()) {
            wall.Stop();Faulted=true;
            throw new InvalidOperationException("壁纸渲染器已退出，请在设置中重试。");
        }
        // Preserve the selection when the original file is missing.
        // No file polling or repeated attempts to launch a missing renderer.
        if(!wall.Current.Supported||Desired==ActionMode.Stop){wall.RequestStop();return;}
        if(wall.Stopping)return;
        if(!wall.Running)wall.Start(Desired==ActionMode.Pause,prefs.AllDisplays);
        else{wall.SetDisplays(prefs.AllDisplays);wall.SetPaused(Desired==ActionMode.Pause);}
    }
    internal string Status {
        get{
            if(!wall.Current.Supported)return "未选择";
            if(!prefs.UseScene)return "已关闭";
            if(Faulted)return "载入失败";
            if(wall.Stopping)return "正在释放";
            if(Automatic==ActionMode.Stop)return "自动停止";
            if(wall.WaitingForDesktop)return "等待桌面";
            if(!wall.Playing)return "正在载入";
            if(ManualPause)return "手动暂停";
            return wall.Paused?"自动暂停":"独立播放";
        }
    }
    internal string Hint {
        get{
            if(!wall.Current.Supported)return "请在壁纸库中选择或导入壁纸";
            if(!prefs.UseScene)return "壁纸已关闭，仅运行桌面组件";
            if(Faulted)return "壁纸加载失败，可点击重试";
            if(wall.Stopping)return "正在释放壁纸资源";
            if(Automatic==ActionMode.Stop)return PlaybackRules.ShortNames[(int)Reason]+" · 已释放壁纸内存";
            if(wall.WaitingForDesktop)return "等待 Windows 桌面就绪，正在自动重试";
            if(ManualPause)return "已手动暂停，点击继续可恢复";
            if(Automatic==ActionMode.Pause)return PlaybackRules.ShortNames[(int)Reason]+" · 已自动暂停";
            return "规则修改后自动保存";
        }
    }
}
}
