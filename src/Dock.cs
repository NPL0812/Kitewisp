using System;
using System.IO;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Kite {
internal static class DockItems {
    // Portable identifiers keep the five Windows destinations independent of
    // redirected user folders and allow them to be moved or unpinned too.
    internal static readonly string[] Defaults={"@explorer","@downloads","@documents","@pictures","@calc"};
    static readonly string[] Names={"资源管理器","下载","文档","图片","计算器"};
    internal static string Name(string key) {
        int n=Array.IndexOf(Defaults,key);
        if(n>=0)return Names[n];
        string name=Path.GetFileName(key);
        if(String.IsNullOrEmpty(name))return key;
        switch(Path.GetExtension(name).ToLowerInvariant()){
            case ".lnk":case ".url":case ".exe":case ".appref-ms":
                string stem=Path.GetFileNameWithoutExtension(name);
                return stem.Length==0?name:stem;
        }
        return name;
    }
    internal static string Location(string key) {
        switch(key) {
            case "@explorer":return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),"explorer.exe");
            case "@downloads":return "shell:Downloads";
            case "@documents":return Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
            case "@pictures":return Environment.GetFolderPath(Environment.SpecialFolder.MyPictures);
            case "@calc":return Path.Combine(Environment.SystemDirectory,"calc.exe");
            default:return key;
        }
    }
    internal static string Normalize(string item) {
        if(Array.IndexOf(Defaults,item)>=0)return item;
        if(String.IsNullOrWhiteSpace(item)||item.IndexOfAny(new[]{'\r','\n','\0'})>=0)return null;
        try{
            if(!Path.IsPathRooted(item))return null;
            string p=Path.GetFullPath(item);
            if(p.Length>Path.GetPathRoot(p).Length)p=p.TrimEnd('\\','/');
            return p;
        }catch(Exception){return null;}
    }
    internal static int Append(List<string> list,IEnumerable<string> input){
        var seen=new HashSet<string>(list,StringComparer.OrdinalIgnoreCase);
        int before=list.Count;
        foreach(string raw in input) {
            var path=Normalize(raw);
            if(path!=null&&seen.Add(path))list.Add(path);
        }
        return list.Count-before;
    }
    internal static List<string> DesktopChoices(){
        var results=new List<string>();
        foreach(var id in new[]{Environment.SpecialFolder.DesktopDirectory,Environment.SpecialFolder.CommonDesktopDirectory}){
            try{
                string dir=Environment.GetFolderPath(id);
                if(String.IsNullOrEmpty(dir))continue;
                foreach(var f in new DirectoryInfo(dir).EnumerateFileSystemInfos()){
                    if((f.Attributes&(FileAttributes.Hidden|FileAttributes.System))==0)results.Add(f.FullName);
                }
            }catch(IOException){}catch(UnauthorizedAccessException){}
        }
        results.Sort(delegate(string a,string b){
            int x=IsProgram(a)?0:1,y=IsProgram(b)?0:1;
            return x!=y?x-y:StringComparer.CurrentCultureIgnoreCase.Compare(Name(a),Name(b));
        });
        return results;
    }
    static bool IsProgram(string path){
        switch(Path.GetExtension(path).ToLowerInvariant()){
            case ".lnk":case ".exe":case ".url":case ".appref-ms":return true;
            default:return false;
        }
    }
}

internal sealed class DockPage {
    internal const int Prev=int.MaxValue-3,Next=int.MaxValue-2,Add=int.MaxValue-1,Settings=int.MaxValue;
    internal readonly int Count,First,Last,Capacity,Width,Height,Cell,Tools;
    internal readonly bool Paged,Labels;
    internal DockPage(int count,bool labels,int widthLimit,int reveal){
        Count=count;Labels=labels;Cell=labels?76:60;Height=labels?99:82;
        int fixedWidth=labels?160:140;
        Paged=count>1&&count*Cell+fixedWidth>widthLimit;
        Capacity=Math.Max(1,(widthLimit-fixedWidth-(Paged?62:0))/Cell);
        int item=Math.Min(Math.Max(0,reveal),Math.Max(0,count-1));
        First=Paged?item/Capacity*Capacity:0;
        Last=Math.Min(count,First+Capacity);
        int cells=Last-First;
        Tools=12+(Paged?62:0)+Cell*cells;
        Width=cells*Cell+fixedWidth+(Paged?62:0);
    }
    internal int X(int index){
        if(index==Prev)return 26;
        if(index==Next)return Tools-16;
        if(index==Add)return Tools+(Labels?42:37);
        if(index==Settings)return Tools+(Labels?106:94);
        return 12+(Paged?31:0)+(index-First)*Cell+Cell/2;
    }
    internal int Hit(float x,float y){
        if(y<4||y>Height-4||x<3||x>Width-3)return -1;
        if(Paged&&Math.Abs(X(Prev)-x)<15)return First==0?-1:Prev;
        if(Paged&&Math.Abs(X(Next)-x)<15)return Last==Count?-1:Next;
        if(Math.Abs(x-X(Add))<27)return Add;
        if(Math.Abs(x-X(Settings))<27)return Settings;
        for(int i=First;i<Last;i++)if(Math.Abs(x-X(i))<Cell/2-1)return i;
        return -1;
    }
}

// The Shell resolves .lnk overrides, file associations, apps and special
// folder artwork. Request icons only so photos never turn into thumbnails.
internal static class ShellArtwork {
    [ComImport,Guid("BCC18B79-BA16-442F-80C4-8A59C30C463B"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IImageFactory {
        [PreserveSig]int GetImage(Size requested,uint flags,out IntPtr bitmap);
    }
    [StructLayout(LayoutKind.Sequential)] struct Header {
        public uint size;public int width,height;public ushort planes,bits;
        public uint compression,imageSize;public int x,y;public uint used,important;
    }
    [StructLayout(LayoutKind.Sequential)] struct NativeBitmap {
        public int type,w,h,row;public ushort planes,bits;public IntPtr data;
    }
    [DllImport("shell32.dll",CharSet=CharSet.Unicode,ExactSpelling=true)]
    static extern int SHCreateItemFromParsingName(string path,IntPtr context,ref Guid iid,[MarshalAs(UnmanagedType.Interface)]out IImageFactory factory);
    [DllImport("gdi32.dll",EntryPoint="GetObjectW")] static extern int GetObject(IntPtr o,int n,out NativeBitmap obj);
    [DllImport("gdi32.dll")] static extern int GetDIBits(IntPtr dc,IntPtr b,uint start,uint height,IntPtr data,ref Header info,uint colors);
    [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr obj);
    [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr w);
    [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr w,IntPtr dc);

    static Bitmap Resolve(string path,int size) {
        if(String.IsNullOrEmpty(path))return null;
        Guid id=typeof(IImageFactory).GUID;
        IImageFactory factory;
        if(SHCreateItemFromParsingName(path,IntPtr.Zero,ref id,out factory)<0||factory==null)return null;
        IntPtr handle=IntPtr.Zero;
        try {
            // Ask for the largest real icon. SCALEUP can turn an existing 48px
            // icon into a soft 96px bitmap that would be resampled again.
            uint flags=size==256?5u:0x104u;
            if(factory.GetImage(new Size(size,size),flags,out handle)<0||handle==IntPtr.Zero)return null;
            NativeBitmap native;
            if(GetObject(handle,Marshal.SizeOf(typeof(NativeBitmap)),out native)==0||native.w<=0||native.h<=0||native.w>512||native.h>512)return null;
            int w=native.w,h=native.h;
            var dst=new Bitmap(w,h,PixelFormat.Format32bppArgb);
            bool ok=false;
            try{
                var header=new Header{size=40,width=w,height=-h,planes=1,bits=32};
                var bits=dst.LockBits(new Rectangle(0,0,w,h),ImageLockMode.WriteOnly,PixelFormat.Format32bppArgb);
                IntPtr dc=GetDC(IntPtr.Zero);
                try{ok=GetDIBits(dc,handle,0,(uint)h,bits.Scan0,ref header,0)==h;}
                finally{ReleaseDC(IntPtr.Zero,dc);dst.UnlockBits(bits);}
                if(ok){
                    ok=false;
                    for(int y=1;y<h&&!ok;y+=4)for(int x=1;x<w;x+=4)if(dst.GetPixel(x,y).A>10){ok=true;break;}
                }
                return ok?dst:null;
            }finally{if(!ok)dst.Dispose();}
        }finally{
            if(handle!=IntPtr.Zero)DeleteObject(handle);
            Marshal.FinalReleaseComObject(factory);
        }
    }
    internal static Bitmap Read(string key,int size=96) {
        try{
            string source=DockItems.Location(key);
            if(key=="@calc"){
                var app=Resolve(@"shell:AppsFolder\Microsoft.WindowsCalculator_8wekyb3d8bbwe!App",size);
                if(app!=null)return app;
            }
            var result=Resolve(source,size);
            if(result!=null)return result;
            if(File.Exists(source))using(var icon=Icon.ExtractAssociatedIcon(source))if(icon!=null)return icon.ToBitmap();
        }catch(Exception){ }
        return null;
    }
}

// Keep only the visible page's keys. A full shell icon is needed briefly
// while rendering the two sizes used by the animation.
internal sealed class DockView : IDisposable {
    readonly List<string> keys=new List<string>();
    internal DockPage Page;
    int limit;
    internal void Layout(Preferences prefs,int available,int reveal) {
        var links=prefs.Links;
        if(Page!=null&&limit==available&&Page.Count==links.Count&&Page.Labels==prefs.DockLabels&&
           (Page.Count==0||(reveal>=Page.First&&reveal<Page.Last))){
            int i=Page.First;
            while(i<Page.Last&&keys[i-Page.First]==links[i])i++;
            if(i==Page.Last)return;
        }
        Page=new DockPage(links.Count,prefs.DockLabels,available,reveal);
        limit=available;keys.Clear();
        for(int i=Page.First;i<Page.Last;i++)keys.Add(links[i]);
    }
    internal Bitmap ReadIcon(int index){return ShellArtwork.Read(keys[index-Page.First],256);}
    public void Dispose(){keys.Clear();Page=null;}
}
}
