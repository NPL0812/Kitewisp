using System;
using System.Drawing;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Kite {
internal static class Win {
    [DllImport("kernel32.dll")]static extern IntPtr GetCurrentProcess();
    [DllImport("kernel32.dll")]static extern uint WaitForSingleObject(IntPtr handle,uint timeout);
    [DllImport("kernel32.dll")]static extern bool K32GetProcessMemoryInfo(IntPtr process,out ProcessMemory result,int bytes);
    [StructLayout(LayoutKind.Sequential)]struct ProcessMemory {
        public uint cb,faults;
        public UIntPtr peak,workingSet,peakPaged,paged,peakNonPaged,nonPaged,pageFile,peakPageFile;
    }
    static readonly int ProcessMemorySize=Marshal.SizeOf(typeof(ProcessMemory));
    // Read only the requested process, without System.Diagnostics process-list snapshots.
    internal static double WorkingMiB(IntPtr process){
        ProcessMemory memory;
        if(process==IntPtr.Zero)process=GetCurrentProcess();
        return K32GetProcessMemoryInfo(process,out memory,ProcessMemorySize)?memory.workingSet.ToUInt64()/1048576.0:0;
    }
    internal static bool Running(System.Diagnostics.Process process){
        if(process==null)return false;
        uint status=WaitForSingleObject(process.Handle,0);
        return status==258||(status==0xffffffff&&!process.HasExited);
    }
    internal delegate bool EnumProc(IntPtr h, IntPtr p);
    [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc cb, IntPtr p);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] internal static extern IntPtr FindWindowEx(IntPtr w, IntPtr last, string cls, string name);
    [DllImport("user32.dll")] internal static extern bool IsWindow(IntPtr h);
    [DllImport("user32.dll")] internal static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] internal static extern IntPtr GetParent(IntPtr h);
    [DllImport("user32.dll")] internal static extern IntPtr ChildWindowFromPointEx(IntPtr h,Point p,uint flags);
    [DllImport("user32.dll")] internal static extern int GetWindowLong(IntPtr h,int i);
    [DllImport("user32.dll")] internal static extern uint GetDpiForWindow(IntPtr h);
    [DllImport("user32.dll")] internal static extern uint GetDpiForSystem();
    [DllImport("user32.dll")] internal static extern bool GetWindowRect(IntPtr h,out Bounds rect);
    [DllImport("user32.dll")] internal static extern bool ScreenToClient(IntPtr h,ref Point p);
    [DllImport("user32.dll")] internal static extern IntPtr SetCapture(IntPtr h);
    [DllImport("user32.dll")] internal static extern bool ReleaseCapture();
    [DllImport("user32.dll")] internal static extern bool TrackMouseEvent(ref Track t);
    [DllImport("user32.dll")] internal static extern bool SetWindowPos(IntPtr w,IntPtr after,int x,int y,int width,int height,int flags);
    [DllImport("user32.dll")] internal static extern IntPtr SendMessage(IntPtr h,int m,IntPtr w,IntPtr l);
    [DllImport("user32.dll")] internal static extern bool ShowWindow(IntPtr h,int cmd);
    [DllImport("user32.dll")] internal static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll")] internal static extern bool DestroyIcon(IntPtr h);
    [DllImport("dwmapi.dll")] internal static extern int DwmSetWindowAttribute(IntPtr h, int key,ref int val,int size);
    [DllImport("user32.dll",SetLastError=true)] static extern bool SetLayeredWindowAttributes(IntPtr hwnd,uint key,byte alpha,uint flags);
    [DllImport("gdi32.dll")] static extern IntPtr CreateRoundRectRgn(int left,int top,int right,int bottom,int w,int h);
    [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr h);
    [DllImport("user32.dll",SetLastError=true)] static extern int SetWindowRgn(IntPtr hwnd,IntPtr region,bool redraw);
    [DllImport("kernel32.dll")] internal static extern bool GetSystemTimes(out ulong idle,out ulong kernel,out ulong user);
    [DllImport("kernel32.dll")] internal static extern bool GlobalMemoryStatusEx(ref Memory mem);

    [StructLayout(LayoutKind.Sequential)] internal struct Bounds {public int left,top,right,bottom;}
    [StructLayout(LayoutKind.Sequential)] internal struct Track {public int size,flags; public IntPtr hwnd;public uint hover;}
    [StructLayout(LayoutKind.Sequential)] internal struct Memory {
        public uint size,load;
        public ulong total,free,totalPage,freePage,totalVirtual,freeVirtual,extendedVirtual;
    }

    // Windows 11 uses a layered icon view above WorkerW. Add our own sibling,
    // never reparent Explorer or the wallpaper renderer.
    internal static IntPtr DesktopParent() {
        var shell=FindWindowEx(IntPtr.Zero,IntPtr.Zero,"Progman",null);
        if(shell!=IntPtr.Zero){
            var view=FindWindowEx(shell,IntPtr.Zero,"SHELLDLL_DefView",null);
            if(view!=IntPtr.Zero&&FindWindowEx(view,IntPtr.Zero,"SysListView32",null)!=IntPtr.Zero)
                return (GetWindowLong(view,-20)&0x80000)!=0?shell:view;
        }
        return FindDesktopParent();
    }
    static IntPtr FindDesktopParent(){
        IntPtr host=IntPtr.Zero;
        EnumWindows(delegate(IntPtr w,IntPtr unused) {
            IntPtr def=FindWindowEx(w,IntPtr.Zero,"SHELLDLL_DefView",null);
            if(def==IntPtr.Zero || FindWindowEx(def,IntPtr.Zero,"SysListView32",null)==IntPtr.Zero) return true;
            var prog=FindWindowEx(IntPtr.Zero,IntPtr.Zero,"Progman",null);
            if(w!=prog && w!=FindWorker(w)) return true;
            host=(GetWindowLong(def,-20)&0x80000)!=0?w:def;
            return false;
        },IntPtr.Zero);
        return host;
    }
    static IntPtr FindWorker(IntPtr test) {
        var w=IntPtr.Zero;
        while((w=FindWindowEx(IntPtr.Zero,w,"WorkerW",null))!=IntPtr.Zero && w!=test){}
        return w;
    }
    // The raised Windows 11 shell has no redirected GDI bitmap. Give each child
    // its own redirected surface. An HWND can pass hit testing while a per-pixel
    // UpdateLayeredWindow surface underneath this shell is entirely invisible.
    internal static void Redirect(IntPtr hwnd,byte opacity) {
        if(!SetLayeredWindowAttributes(hwnd,0,opacity,2))
            throw new Win32Exception(Marshal.GetLastWin32Error());
    }
    internal static void RedirectKeyed(IntPtr hwnd,byte? opacity=null) {
        if(!SetLayeredWindowAttributes(hwnd,0,opacity??255,opacity.HasValue?3u:1u))
            throw new Win32Exception(Marshal.GetLastWin32Error());
    }
    internal static void ClipRound(IntPtr hwnd,Rectangle bounds,int diameter,bool redraw=true){
        IntPtr clip=CreateRoundRectRgn(bounds.Left,bounds.Top,bounds.Right+1,bounds.Bottom+1,diameter,diameter);
        if(clip==IntPtr.Zero)throw new InvalidOperationException("无法创建桌面组件圆角区域。");
        // Ownership transfers to Windows on success.
        if(SetWindowRgn(hwnd,clip,redraw)==0){
            int code=Marshal.GetLastWin32Error();
            DeleteObject(clip);
            throw new Win32Exception(code);
        }
    }
}

internal class Meter {
    ulong previousTotal,previousIdle;
    internal int Cpu=-1, Ram=-1;
    internal void Read() {
        ulong idle,kernel,user;
        if(Win.GetSystemTimes(out idle,out kernel,out user)){
            ulong total=kernel+user;
            if(previousTotal>0 && total>previousTotal && idle>=previousIdle)
                Cpu=Math.Max(0,Math.Min(100,(int)Math.Round(100.0-100.0*(idle-previousIdle)/(total-previousTotal))));
            previousIdle=idle; previousTotal=total;
        }
        Win.Memory mem=new Win.Memory {size=(uint)Marshal.SizeOf(typeof(Win.Memory))};
        if(Win.GlobalMemoryStatusEx(ref mem)) Ram=(int)mem.load;
    }
}
}
