using System;
using System.IO;
using System.Drawing;
using System.Runtime.InteropServices;

namespace Kite {
// Media Foundation frame-server mode, writing to the wallpaper D3D11 back buffer.
// No separate player, browser, codec pack, sound track or network source.
[ComVisible(true),Guid("FEE7C112-E776-42B5-9BBF-0048524E2BD5"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
public interface IMediaEvents {
    [PreserveSig] int EventNotify(uint type,UIntPtr detail,uint code);
}
[ComVisible(true),ClassInterface(ClassInterfaceType.None)]
public sealed class MediaEvents : IMediaEvents {
    internal volatile int Error;
    internal volatile bool CanPlay;
    public int EventNotify(uint type,UIntPtr detail,uint code){
        if(type==5)Error=code==0?-1:unchecked((int)code);
        if(type==14||type==13||type==15)CanPlay=true;
        return 0;
    }
}
internal sealed class VideoPlayer : IDisposable {
    [DllImport("mfplat.dll")]static extern int MFStartup(uint version,uint flags);
    [DllImport("mfplat.dll")]static extern int MFShutdown();
    [DllImport("mfplat.dll")]static extern int MFCreateAttributes(out IntPtr attrs,int count);
    [DllImport("mfplat.dll")]static extern int MFCreateDXGIDeviceManager(out uint token,out IntPtr manager);
    [DllImport("ole32.dll")]static extern int CoCreateInstance(ref Guid cls,IntPtr outer,int ctx,ref Guid iid,out IntPtr result);
    [StructLayout(LayoutKind.Sequential)]struct UV {public float left,top,right,bottom;}
    [StructLayout(LayoutKind.Sequential)]struct Area {public int left,top,right,bottom;}
    delegate int Toggle(IntPtr self,int value);
    delegate int Simple(IntPtr self);
    delegate int SetObject(IntPtr self,ref Guid key,IntPtr value);
    delegate int SetNumber(IntPtr self,ref Guid key,int value);
    delegate int ResetDevice(IntPtr self,IntPtr device,uint token);
    delegate int Make(IntPtr self,int flags,IntPtr attrs,out IntPtr engine);
    delegate int Source(IntPtr self,[MarshalAs(UnmanagedType.BStr)]string url);
    delegate int Measure(IntPtr self,out int w,out int h);
    delegate int Transfer(IntPtr self,IntPtr texture,ref UV src,ref Area dst,IntPtr color);
    delegate int Tick(IntPtr self,out long time);
    static T Method<T>(IntPtr o,int slot) where T:class {
        return (T)(object)Marshal.GetDelegateForFunctionPointer(Marshal.ReadIntPtr(Marshal.ReadIntPtr(o),slot*IntPtr.Size),typeof(T));
    }
    static void Check(int result){if(result<0)Marshal.ThrowExceptionForHR(result);}
    static void Release(ref IntPtr p){if(p!=IntPtr.Zero){Marshal.Release(p);p=IntPtr.Zero;}}
    readonly MediaEvents events=new MediaEvents();
    IntPtr engine,manager;
    bool initialized,paused;
    Tick tick;
    Transfer transfer;
    UV crop;
    Area output;
    internal int Width,Height;
    internal long Time;
    [DllImport("shlwapi.dll",CharSet=CharSet.Unicode,ExactSpelling=true)]
    static extern int SHCreateStreamOnFileEx(string path,uint mode,uint attrs,int create,IntPtr template,out IntPtr stream);
    [DllImport("mfplat.dll")]static extern int MFCreateMFByteStreamOnStreamEx(IntPtr source,out IntPtr stream);
    delegate int MakeStream(IntPtr factory,out IntPtr result);
    delegate int Region(IntPtr stream,IntPtr source,long offset,long length);
    delegate int ByteSource(IntPtr engine,IntPtr stream,[MarshalAs(UnmanagedType.BStr)]string url);
    // IWICStream::InitializeFromIStreamRegion exposes just the MP4 as a
    // seekable native IStream. Media Foundation owns the byte stream after
    // SetSourceFromByteStream. No full-size managed buffer or extracted file.
    static void EmbeddedSource(IntPtr engine,string path,long offset,long length){
        IntPtr factory=IntPtr.Zero,input=IntPtr.Zero,region=IntPtr.Zero,bytes=IntPtr.Zero,extended=IntPtr.Zero;
        try{
            Guid cls=new Guid("cacaf262-9370-4615-a13b-9f5539da4c0a");
            Guid iid=new Guid("ec5ec8a9-c395-4314-9c77-54d7a935ff70");
            Check(CoCreateInstance(ref cls,IntPtr.Zero,1,ref iid,out factory));
            Check(SHCreateStreamOnFileEx(path,0x20,0,0,IntPtr.Zero,out input));
            if(offset<0||length<=0||offset>new FileInfo(path).Length-length)throw new InvalidDataException("无效的视频范围。");
            Check(Method<MakeStream>(factory,14)(factory,out region));
            Check(Method<Region>(region,17)(region,input,offset,length));
            Check(MFCreateMFByteStreamOnStreamEx(region,out bytes));
            Guid ex=new Guid("83015EAD-B1E6-40D0-A98A-37145FFE1AD1");
            Check(Marshal.QueryInterface(engine,ref ex,out extended));
            Check(Method<ByteSource>(extended,45)(extended,bytes,"embedded.mp4"));
        }finally{
            Release(ref extended);Release(ref bytes);Release(ref region);Release(ref input);Release(ref factory);
        }
    }
    internal VideoPlayer(IntPtr device,string file,long offset=0,long length=0){
        if(!File.Exists(file)||new Uri(file).IsUnc)throw new FileNotFoundException("未找到本地视频。",file);
        IntPtr mt=IntPtr.Zero,attr=IntPtr.Zero,factory=IntPtr.Zero,notify=IntPtr.Zero;
        try {
            Check(MFStartup(0x20070,0));initialized=true;
            Guid multi=new Guid("9B7E4E00-342C-4106-A19F-4F2704F689F0");
            Check(Marshal.QueryInterface(device,ref multi,out mt));
            Method<Toggle>(mt,5)(mt,1);
            uint token;
            Check(MFCreateDXGIDeviceManager(out token,out manager));
            Check(Method<ResetDevice>(manager,7)(manager,device,token));
            Check(MFCreateAttributes(out attr,4));
            var set=Method<SetObject>(attr,27);
            var key=new Guid("065702DA-1094-486D-8617-EE7CC4EE4648");
            Check(set(attr,ref key,manager));
            notify=Marshal.GetComInterfaceForObject(events,typeof(IMediaEvents));
            key=new Guid("C60381B8-83A4-41F8-A3D0-DE05076849A9");
            Check(set(attr,ref key,notify));
            key=new Guid("5066893C-8CF9-42BC-8B8A-472212E52726");
            Check(Method<SetNumber>(attr,21)(attr,ref key,87)); // BGRA8
            Guid cls=new Guid("B44392DA-499B-446B-A4CB-005FEAD0E6D5");
            Guid iid=new Guid("4D645ACE-26AA-4688-9BE1-DF3516990B93");
            Check(CoCreateInstance(ref cls,IntPtr.Zero,1,ref iid,out factory));
            const int ForceMute=4,RealTime=8;
            var create=Method<Make>(factory,3);
            // Ask Media Foundation to queue fewer frames for local playback.
            if(create(factory,ForceMute|RealTime,attr,out engine)<0)
                Check(create(factory,ForceMute,attr,out engine));
            Check(Method<Toggle>(engine,35)(engine,1));
            Check(Method<Toggle>(engine,31)(engine,1));
            Check(Method<Toggle>(engine,29)(engine,1));
            tick=Method<Tick>(engine,44); transfer=Method<Transfer>(engine,43);
            // SetSource accepts an absolute Unicode Windows path. Percent-encoding
            // non-ASCII names makes Media Foundation search for a different file.
            if(length>0)EmbeddedSource(engine,file,offset,length);
            else Check(Method<Source>(engine,6)(engine,file));
            Check(Method<Simple>(engine,32)(engine));
        }catch{Dispose();throw;}
        finally{Release(ref factory);Release(ref attr);Release(ref notify);Release(ref mt);}
    }
    internal void Pause(bool value){
        if(paused==value)return;
        Check(Method<Simple>(engine,value?33:32)(engine));paused=value;
    }
    internal bool NextFrame(){
        if(events.Error!=0)throw new InvalidDataException("视频解码失败，错误码 0x"+events.Error.ToString("X8"));
        if(!events.CanPlay)return false;
        long sample;
        int result=tick(engine,out sample);
        if(result!=0){Check(result);return false;}
        if(Width==0){
            Check(Method<Measure>(engine,40)(engine,out Width,out Height));
            if(Width<=0||Height<=0)throw new InvalidDataException("视频尺寸无效。");
            crop=new UV{right=1,bottom=1};
        }
        Time=sample;return true;
    }
    internal void TransferTo(IntPtr target,int width,int height){
        output.right=width;output.bottom=height;
        Check(transfer(engine,target,ref crop,ref output,IntPtr.Zero));
    }
    public void Dispose(){
        if(engine!=IntPtr.Zero){Method<Simple>(engine,42)(engine);Release(ref engine);}
        Release(ref manager);
        if(initialized){MFShutdown();initialized=false;}
        GC.KeepAlive(events);
    }
}
}
