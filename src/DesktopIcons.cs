using System;
using System.Runtime.InteropServices;

namespace Kite {
// Explorer owns the "View / Show desktop icons" option. Treat the list
// window's own visible bit as authoritative even while its parent is covered.
internal enum IconState { Unknown, Visible, Hidden }
internal class DesktopIcons {
    [DllImport("user32.dll")]static extern IntPtr GetShellWindow();
    [DllImport("user32.dll")]static extern uint GetWindowThreadProcessId(IntPtr hwnd,out uint pid);
    [DllImport("user32.dll",SetLastError=true)]
    static extern IntPtr SendMessageTimeout(IntPtr hwnd,int message,IntPtr wParam,IntPtr lParam,uint flags,uint timeout,out IntPtr result);

    static IntPtr ShellView(IntPtr host){
        if(host==IntPtr.Zero||!Win.IsWindow(host))return IntPtr.Zero;
        var view=Win.FindWindowEx(host,IntPtr.Zero,"SHELLDLL_DefView",null);
        if(view==IntPtr.Zero)view=host; // classic desktop parent is DefView itself
        var shell=GetShellWindow();
        uint explorer,owner;
        if(shell==IntPtr.Zero||GetWindowThreadProcessId(shell,out explorer)==0||
           GetWindowThreadProcessId(view,out owner)==0||owner!=explorer)return IntPtr.Zero;
        return view;
    }
    static IconState FromView(IntPtr view){
        if(view==IntPtr.Zero)return IconState.Unknown;
        var list=Win.FindWindowEx(view,IntPtr.Zero,"SysListView32",null);
        if(list==IntPtr.Zero)return IconState.Unknown;
        int style=Win.GetWindowLong(list,-16);
        if(style==0||!Win.IsWindow(list))return IconState.Unknown;
        return (style&0x10000000)!=0?IconState.Visible:IconState.Hidden;
    }
    internal virtual IconState Read(IntPtr host){return FromView(ShellView(host));}
    protected virtual void Change(IntPtr host,IconState expected){
        var view=ShellView(host);
        if(FromView(view)!=expected)return;
        // Same command that Explorer uses for "Show desktop icons". Never
        // hide the shell window itself or send a second toggle after timeout.
        IntPtr unused;
        SendMessageTimeout(view,0x0111,(IntPtr)0x7402,IntPtr.Zero,0x23,1200,out unused);
    }
    // Only undo a change that this instance made and verified. Explorer's
    // pre-existing state, or a later change in its View menu, belongs to Windows.
    IconState original=IconState.Unknown;
    internal bool NeedsRestore {get{return original!=IconState.Unknown;}}
    internal IconState Observe(IntPtr host){
        var state=Read(host);
        if(state==original)original=IconState.Unknown;
        return state;
    }
    internal IconState SetHidden(IntPtr host,bool hide){
        var before=Observe(host);
        var requested=hide?IconState.Hidden:IconState.Visible;
        if(before==IconState.Unknown||before==requested)return before;
        Change(host,before);
        var after=Read(host);
        if(after==requested)original=original==requested?IconState.Unknown:before;
        return after;
    }
    internal bool Restore(IntPtr host){
        if(!NeedsRestore)return true;
        var current=Observe(host);
        if(!NeedsRestore)return true;
        if(current==IconState.Unknown)return false;
        Change(host,current);
        Observe(host);
        return !NeedsRestore;
    }
}
}
