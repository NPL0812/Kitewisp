using System;
using System.Drawing;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Kite {
// All coordinates are physical pixels in the virtual desktop. The primary
// monitor contains (0,0); the origin of the shell itself may be negative.
internal struct DisplayArea {
    [StructLayout(LayoutKind.Sequential)]
    struct Info {public int size;public Win.Bounds bounds,work;public uint flags;}
    [DllImport("user32.dll")]static extern IntPtr MonitorFromPoint(Point point,uint fallback);
    [DllImport("user32.dll")]static extern IntPtr MonitorFromWindow(IntPtr window,uint fallback);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]static extern bool GetMonitorInfo(IntPtr monitor,ref Info info);
    [DllImport("shcore.dll")]static extern int GetDpiForMonitor(IntPtr monitor,int type,out uint x,out uint y);
    static readonly int InfoSize=Marshal.SizeOf(typeof(Info));
    internal Rectangle Bounds,Work;
    internal uint Dpi;
    internal static DisplayArea Primary {get{return Read(MonitorFromPoint(Point.Empty,1),true);}}
    internal static DisplayArea At(IntPtr window,bool dpi=true){return Read(MonitorFromWindow(window,2),dpi);}
    internal static DisplayArea At(Point point){return Read(MonitorFromPoint(point,2),true);}
    static DisplayArea Read(IntPtr monitor,bool dpi){
        var info=new Info{size=InfoSize};
        if(monitor==IntPtr.Zero||!GetMonitorInfo(monitor,ref info)){
            var screen=Screen.PrimaryScreen;
            return new DisplayArea{Bounds=screen.Bounds,Work=screen.WorkingArea,Dpi=Win.GetDpiForSystem()};
        }
        uint x=96,y;
        if(dpi&&(GetDpiForMonitor(monitor,0,out x,out y)<0||x==0))x=Win.GetDpiForSystem();
        var r=info.bounds;var a=info.work;
        return new DisplayArea{Bounds=Rectangle.FromLTRB(r.left,r.top,r.right,r.bottom),
            Work=Rectangle.FromLTRB(a.left,a.top,a.right,a.bottom),Dpi=x};
    }
}
internal sealed class DisplayList {
    delegate bool Visit(IntPtr monitor,IntPtr dc,ref Win.Bounds r,IntPtr data);
    [DllImport("user32.dll")]static extern bool EnumDisplayMonitors(IntPtr dc,IntPtr clip,Visit visit,IntPtr data);
    readonly Visit visit;
    readonly List<Rectangle> items=new List<Rectangle>(4);
    internal DisplayList(){visit=AddMonitor;}
    bool AddMonitor(IntPtr monitor,IntPtr dc,ref Win.Bounds r,IntPtr data){
        Add(Rectangle.FromLTRB(r.left,r.top,r.right,r.bottom));return true;
    }
    internal void Add(Rectangle rect){
        if(rect.Width<=0||rect.Height<=0)return;
        for(int i=0;i<items.Count;i++)if(items[i]==rect)return;
        items.Add(rect);
    }
    internal int Count{get{return items.Count;}}
    internal Rectangle this[int i]{get{return items[i];}}
    internal void Reset(Rectangle primary){items.Clear();Add(primary);}
    internal void Scan(bool all){
        Reset(DisplayArea.Primary.Bounds);
        if(all)EnumDisplayMonitors(IntPtr.Zero,IntPtr.Zero,visit,IntPtr.Zero);
    }
}
}
