using System;
using System.ComponentModel;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Kite {
// Explorer's raised desktop doesn't reliably composite a per-pixel layered
// window directly. Keep a redirected, colour-keyed input window and put the
// premultiplied pixels in a non-interactive child inside that window.
internal sealed class WidgetSurface : NativeWindow,IDisposable {
    [StructLayout(LayoutKind.Sequential)]
    struct DibHeader {
        public int size,width,height;
        public ushort planes,bits;
        public int compression,bytes,xppm,yppm,colors,important;
    }
    [DllImport("gdi32.dll",SetLastError=true)]static extern IntPtr CreateCompatibleDC(IntPtr source);
    [DllImport("gdi32.dll",SetLastError=true)]static extern IntPtr CreateDIBSection(IntPtr dc,ref DibHeader header,uint usage,out IntPtr pixels,IntPtr section,uint offset);
    [DllImport("gdi32.dll")]static extern IntPtr SelectObject(IntPtr dc,IntPtr obj);
    [DllImport("gdi32.dll")]static extern bool DeleteObject(IntPtr obj);
    [DllImport("gdi32.dll")]static extern bool DeleteDC(IntPtr dc);
    [DllImport("user32.dll",SetLastError=true)]static extern bool UpdateLayeredWindow(IntPtr window,IntPtr dst,IntPtr pos,ref Size size,IntPtr src,ref Point start,uint key,ref int blend,uint flags);
    IntPtr dc,dib,previous;
    internal Bitmap Pixels {get;private set;}

    internal WidgetSurface(IntPtr parent,Size size){
        try{
            dc=CreateCompatibleDC(IntPtr.Zero);
            if(dc==IntPtr.Zero)throw new Win32Exception(Marshal.GetLastWin32Error());
            Allocate(size);
            CreateHandle(new CreateParams{Parent=parent,Style=0x40000000,ExStyle=0x080800A0,Width=size.Width,Height=size.Height});
        }catch{Dispose();throw;}
    }
    internal void Resize(Size size){
        if(Pixels!=null&&Pixels.Size==size)return;
        Allocate(size);
    }
    void Allocate(Size size){
        var header=new DibHeader{size=Marshal.SizeOf(typeof(DibHeader)),width=size.Width,height=-size.Height,planes=1,bits=32};
        IntPtr address;
        IntPtr nextDib=CreateDIBSection(dc,ref header,0,out address,IntPtr.Zero,0);
        if(nextDib==IntPtr.Zero||address==IntPtr.Zero)throw new Win32Exception(Marshal.GetLastWin32Error());
        Bitmap nextPixels=null;
        try{
            // GDI+ and the compositor share the same top-down BGRA storage.
            nextPixels=new Bitmap(size.Width,size.Height,size.Width*4,PixelFormat.Format32bppPArgb,address);
        }catch{
            DeleteObject(nextDib);
            throw;
        }
        IntPtr replaced=SelectObject(dc,nextDib);
        if(replaced==IntPtr.Zero){
            nextPixels.Dispose();
            DeleteObject(nextDib);
            throw new Win32Exception(Marshal.GetLastWin32Error());
        }
        if(previous==IntPtr.Zero)previous=replaced;
        if(Pixels!=null)Pixels.Dispose();
        if(dib!=IntPtr.Zero)DeleteObject(dib);
        dib=nextDib;
        Pixels=nextPixels;
    }
    bool shown;
    internal bool Present(){
        if(Handle==IntPtr.Zero)return false;
        var size=Pixels.Size;
        var start=Point.Empty;
        int blend=0x01ff0000; // AC_SRC_OVER, opacity 255, AC_SRC_ALPHA
        if(!UpdateLayeredWindow(Handle,IntPtr.Zero,IntPtr.Zero,ref size,dc,ref start,0,ref blend,2)){
            Win.ShowWindow(Handle,0);shown=false;return false;
        }
        if(!shown){Win.ShowWindow(Handle,4);shown=true;}
        return true;
    }
    public void Dispose(){
        if(Handle!=IntPtr.Zero){if(Win.IsWindow(Handle))DestroyHandle();else ReleaseHandle();}
        if(Pixels!=null){Pixels.Dispose();Pixels=null;}
        if(previous!=IntPtr.Zero){SelectObject(dc,previous);previous=IntPtr.Zero;}
        if(dib!=IntPtr.Zero){DeleteObject(dib);dib=IntPtr.Zero;}
        if(dc!=IntPtr.Zero){DeleteDC(dc);dc=IntPtr.Zero;}
    }
}
}
