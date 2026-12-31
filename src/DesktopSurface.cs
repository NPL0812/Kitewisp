using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Kite {
// On the layered Windows 11 desktop, Progman and a layered DefView already
// exist at login, even when DefView is still painting the static wallpaper.
// The visible WorkerW behind the icons is what distinguishes a split desktop.
internal struct WallpaperTarget {
    internal IntPtr Shell, Parent, Icons, Background;
    internal bool Layered;
    internal bool Ready {
        get{return Parent!=IntPtr.Zero&&Background!=IntPtr.Zero&&(!Layered||Icons!=IntPtr.Zero);}
    }
    internal string Details {
        get{return String.Format("parent={0} icons={1} background={2} layered={3}",Parent,Icons,Background,Layered);}
    }
}
internal class DesktopSurface {
    static readonly IntPtr None=IntPtr.Zero;
    [DllImport("user32.dll",SetLastError=true)]
    static extern IntPtr SendMessageTimeout(IntPtr w,int msg,IntPtr a,IntPtr b,uint flags,uint ms,out IntPtr result);
    [DllImport("user32.dll")]static extern IntPtr GetWindow(IntPtr window,uint command);
    [DllImport("user32.dll")]static extern uint GetWindowThreadProcessId(IntPtr w,out uint pid);
    long nextRequest;
    IntPtr previousShell;

    static bool CoversPrimary(IntPtr w) {
        Win.Bounds r;
        if(w==None||!Win.IsWindowVisible(w)||!Win.GetWindowRect(w,out r))return false;
        var area=DisplayArea.Primary.Bounds;
        return r.left<=area.Left&&r.top<=area.Top&&r.right>=area.Right&&r.bottom>=area.Bottom;
    }
    protected virtual WallpaperTarget Inspect(){
        var target=new WallpaperTarget();
        var shell=Win.FindWindowEx(None,None,"Progman",null);
        if(shell==None)return target;
        target.Shell=shell;
        var icons=Win.FindWindowEx(shell,None,"SHELLDLL_DefView",null);
        target.Layered=(Win.GetWindowLong(shell,-20)&0x200000)!=0;
        if(target.Layered){
            if(icons==None||(Win.GetWindowLong(icons,-20)&0x80000)==0)return target;
            target.Parent=shell;target.Icons=icons;
            var bg=None;
            while((bg=Win.FindWindowEx(shell,bg,"WorkerW",null))!=None){
                if(CoversPrimary(bg)){target.Background=bg;break;}
            }
            return target;
        }
        // Classic Explorer keeps the icon view and the background in distinct
        // top-level windows. Never attach to another application's WorkerW.
        var view=Win.DesktopParent();
        if(view==None)return target;
        var top=Win.GetParent(view);
        uint shellPid;GetWindowThreadProcessId(shell,out shellPid);
        var legacy=top;
        while((legacy=Win.FindWindowEx(None,legacy,"WorkerW",null))!=None){
            uint pid;GetWindowThreadProcessId(legacy,out pid);
            if(pid!=shellPid||!CoversPrimary(legacy)||Win.FindWindowEx(legacy,None,"SHELLDLL_DefView",null)!=None)continue;
            target.Parent=target.Background=legacy;break;
        }
        return target;
    }
    protected virtual void RequestBackground(IntPtr shell){
        // Explorer's split-desktop request. Bound the wait while it is starting;
        // the return value alone does not mean WorkerW is ready.
        IntPtr ignored;
        SendMessageTimeout(shell,0x052C,(IntPtr)13,(IntPtr)1,2,1000,out ignored);
    }
    internal bool TryFind(long now,out WallpaperTarget target){
        target=Inspect();
        if(target.Ready){previousShell=target.Shell;nextRequest=0;return true;}
        if(target.Shell==None)return false;
        if(target.Shell!=previousShell||now>=nextRequest){
            previousShell=target.Shell;
            nextRequest=now+3000;
            RequestBackground(target.Shell);
            // The request can recreate the icon view. Never reuse the old handles.
            target=Inspect();
        }
        return target.Ready;
    }
    internal static bool Between(IntPtr icons,IntPtr wallpaper,IntPtr background,Func<IntPtr,IntPtr> next){
        if(icons==None||wallpaper==None||background==None)return false;
        bool found=false;
        var w=icons;
        for(int i=0;i<256;i++){
            w=next(w);
            if(w==None)return false;
            if(w==background)return found;
            if(w==wallpaper)found=true;
        }
        return false;
    }
    static readonly Func<IntPtr,IntPtr> NextSibling=Below;
    static IntPtr Below(IntPtr w){return GetWindow(w,2);} // GW_HWNDNEXT
    static bool Positioned(WallpaperTarget layout,IntPtr window,Rectangle screen){
        Win.Bounds r;
        if(!Win.IsWindowVisible(window)||Win.GetParent(window)!=layout.Parent||!Win.GetWindowRect(window,out r))return false;
        if(r.left!=screen.Left||r.top!=screen.Top||r.right!=screen.Right||r.bottom!=screen.Bottom)return false;
        return !layout.Layered||Between(layout.Icons,window,layout.Background,NextSibling);
    }
    internal virtual void ReadDisplays(DisplayList displays,bool all){displays.Scan(all);}
    internal virtual bool Place(WallpaperTarget layout,IntPtr window,Rectangle screen,bool force){
        if(!layout.Ready||window==None||!Win.IsWindow(window)||Win.GetParent(window)!=layout.Parent)return false;
        if(!force&&Positioned(layout,window,screen))return true;
        var pt=screen.Location;
        if(!Win.ScreenToClient(layout.Parent,ref pt))return false;
        // Change only our window. The shell, icons, and all other apps keep
        // their existing parents and stacking order.
        if(!Win.SetWindowPos(window,layout.Icons,pt.X,pt.Y,screen.Width,screen.Height,0x50))return false;
        if(!Win.IsWindowVisible(window))Win.ShowWindow(window,4);
        return Positioned(layout,window,screen);
    }
}
}
