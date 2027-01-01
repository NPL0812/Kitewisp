using System;
using System.IO;
using System.Drawing;
using System.Diagnostics;
using System.Threading;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Kite {
// The wallpaper is rendered in a separate instance. A parent PID and per-session
// stop event prevent orphaned renderers even if the control panel crashes.
internal sealed class WallpaperHost : NativeWindow,IDisposable {
    readonly Process parent;
    readonly EventWaitHandle stop,pause,ready,capture,waiting,all,partial,wake;
    readonly IntPtr[] signals;
    readonly DisplayList displays=new DisplayList();
    sealed class Mirror:NativeWindow,IDisposable {
        internal readonly Rectangle Area;
        internal Mirror(Rectangle area){Area=area;}
        internal void Attach(IntPtr worker){
            var origin=Area.Location;
            Win.ScreenToClient(worker,ref origin);
            CreateHandle(new CreateParams{Caption=Brand.Prefix+"扩展屏壁纸",Parent=worker,Style=0x46000000,ExStyle=0x08080080,
                X=origin.X,Y=origin.Y,Width=Area.Width,Height=Area.Height});
            Win.Redirect(Handle,255);
        }
        protected override void WndProc(ref Message m){
            if(m.Msg==0x84){m.Result=(IntPtr)(-1);return;}
            if(m.Msg==0x14){m.Result=(IntPtr)1;return;}
            base.WndProc(ref m);
        }
        public void Dispose(){
            if(Handle!=IntPtr.Zero){if(Win.IsWindow(Handle))DestroyHandle();else ReleaseHandle();}
        }
    }
    Mirror[] mirrors;
    bool primaryOnly,missingDisplay;
    bool useFileFallback;
    long videoOffset,videoLength;
    readonly DesktopSurface desktop;
    WallpaperTarget layout;
    readonly Stopwatch timer=Stopwatch.StartNew();
    readonly string media;
    readonly Format mode;
    IntPtr worker;
    GraphicsDevice device;
    Rectangle screen;
    bool closed;
    int missing,failures;
    long nextCheck;
    double motionTime,lastDraw;
    static readonly IntPtr Z=IntPtr.Zero;
    [StructLayout(LayoutKind.Sequential)]
    struct NativeMessage {
        public IntPtr hwnd;
        public uint message;
        public UIntPtr wParam;
        public IntPtr lParam;
        public uint time;
        public int x,y;
        public uint reserved;
    }
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]
    static extern bool PeekMessage(out NativeMessage message,IntPtr window,uint first,uint last,uint flags);
    [DllImport("user32.dll",SetLastError=true)]
    static extern uint MsgWaitForMultipleObjectsEx(uint count,[In] IntPtr[] handles,uint ms,uint mask,uint flags);
    // Wait for commands, shell messages, parent exit, or the next scheduled
    // frame/check, whichever comes first. Handles live until Run returns.
    void WaitForWork(double milliseconds){
        if(milliseconds<=0)return;
        const uint allInput=0x04ff;
        uint result=MsgWaitForMultipleObjectsEx((uint)signals.Length,signals,(uint)Math.Ceiling(milliseconds),allInput,0);
        if(result==0||result==1)closed=true;
        else if(result==0xffffffff)throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
    }
    internal static void PumpMessages(){
        // Even with an empty queue, DoEvents sets up a nested WinForms loop.
        // PM_NOREMOVE leaves queued messages for normal WinForms dispatch.
        NativeMessage pending;
        if(PeekMessage(out pending,Z,0,0,0))Application.DoEvents();
    }
    internal WallpaperHost(int pid,string token,DesktopSurface desktop=null) {
        this.desktop=desktop??new DesktopSurface();
        media=Environment.GetEnvironmentVariable("KITE_WALL_FILE");
        if(!Enum.TryParse(Environment.GetEnvironmentVariable("KITE_WALL_TYPE"),out mode)
            ||mode==Format.Unsupported||!File.Exists(media)||!Path.IsPathRooted(media)||media.StartsWith(@"\\"))
            throw new InvalidDataException("无法载入本地壁纸。");
        parent=Process.GetProcessById(pid);
        stop=EventWaitHandle.OpenExisting(token+".stop");
        pause=EventWaitHandle.OpenExisting(token+".pause");
        ready=EventWaitHandle.OpenExisting(token+".ready");
        capture=EventWaitHandle.OpenExisting(token+".capture");
        waiting=EventWaitHandle.OpenExisting(token+".waiting");
        all=EventWaitHandle.OpenExisting(token+".all");
        partial=EventWaitHandle.OpenExisting(token+".partial");
        wake=EventWaitHandle.OpenExisting(token+".wake");
        signals=new[]{stop.SafeWaitHandle.DangerousGetHandle(),parent.Handle,wake.SafeWaitHandle.DangerousGetHandle()};
    }
    void Detach() {
        ready.Reset();
        primaryOnly=missingDisplay=false;partial.Reset();
        if(device!=null){device.Dispose();device=null;}
        if(mirrors!=null){
            foreach(var item in mirrors)if(item!=null)item.Dispose();
            mirrors=null;
        }
        if(Handle!=Z){if(Win.IsWindow(Handle))DestroyHandle();else ReleaseHandle();}
        worker=Z;
    }
    bool Attach(WallpaperTarget target){
        worker=target.Parent;
        screen=displays[0];
        var point=screen.Location;
        Win.ScreenToClient(worker,ref point);
        CreateHandle(new CreateParams{
            Caption=Brand.Prefix+"动态壁纸",Parent=worker,Style=0x46000000,ExStyle=0x08080080,
            X=point.X,Y=point.Y,Width=screen.Width,Height=screen.Height
        });
        Win.Redirect(Handle,255);
        string source=media;
        if(mode==Format.Embedded)using(var scene=new Scene(media)){
            if(scene.VideoLength<=0)throw new InvalidDataException("场景内的视频已更改。");
            if(!useFileFallback){
                videoOffset=scene.VideoOffset;videoLength=scene.VideoLength;
            }else{
                // Some Windows codecs only accept a normal file. Use the old
                // extraction path once, never loop on an unwritable volume.
                videoOffset=videoLength=0;
                try{source=scene.CacheVideo();}
                catch(IOException ex){Log.Error(ex);closed=true;return false;}
                catch(UnauthorizedAccessException ex){Log.Error(ex);closed=true;return false;}
            }
        }
        mirrors=new Mirror[displays.Count-1];
        for(int i=0;i<mirrors.Length;i++)mirrors[i]=new Mirror(displays[i+1]);
        if(mirrors.Length>0){
            try{
                var extra=new GraphicsDevice.Output[mirrors.Length];
                for(int i=0;i<mirrors.Length;i++){
                    mirrors[i].Attach(worker);
                    extra[i]=new GraphicsDevice.Output(mirrors[i].Handle,displays[i+1].Size);
                }
                device=CreateRenderer(source,extra);
            }catch(Exception ex){
                // If an output cannot be created, keep playing on the primary.
                // Retry initialization on a topology or display-mode change.
                if(!(ex is System.ComponentModel.Win32Exception)&&!(ex is ExternalException)&&
                   !(ex is OutOfMemoryException)&&!(ex is ArgumentException))throw;
                foreach(var item in mirrors)item.Dispose();
                primaryOnly=true;Log.Error(ex);
            }
        }
        if(device==null)device=CreateRenderer(source,null);
        var preload=Stopwatch.StartNew();
        do{
            PumpMessages();
            if(stop.WaitOne(0)||!Win.Running(parent)){closed=true;return false;}
            device.Frame((float)motionTime,null);
            if(device.FrameCount>0)break;
            if(preload.ElapsedMilliseconds>(videoLength>0?4000:8500))throw new InvalidDataException("视频首帧解码超时。");
            stop.WaitOne(8);
        }while(true);
        // Decoding the first frame can take longer than Explorer's startup.
        // Re-read the shell before presenting it and signalling readiness.
        if(!desktop.TryFind(timer.ElapsedMilliseconds,out layout)||layout.Parent!=worker||
           !PlaceAll(layout,true))return false;
        device.Frame((float)motionTime,null);
        lastDraw=timer.Elapsed.TotalSeconds;
        return true;
    }
    GraphicsDevice CreateRenderer(string source,GraphicsDevice.Output[] extra){
        return new GraphicsDevice(Handle,screen.Width,screen.Height,source,mode==Format.Video||mode==Format.Embedded,
            mode==Format.Still||mode==Format.Animated,extra,videoOffset,videoLength);
    }
    bool PlaceAll(WallpaperTarget target,bool force){
        if(!desktop.Place(target,Handle,screen,force))return false;
        // A temporary placement failure on one secondary must not discard a
        // healthy primary or make the decoder reload the file every second.
        bool degraded=primaryOnly;
        if(!primaryOnly)foreach(var item in mirrors){
            if(desktop.Place(target,item.Handle,item.Area,force))continue;
            degraded=true;
            if(Win.IsWindowVisible(item.Handle))Win.ShowWindow(item.Handle,0);
        }
        if(degraded!=missingDisplay){
            missingDisplay=degraded;
            if(degraded)partial.Set();else partial.Reset();
        }
        return true;
    }
    bool Changed(){
        if(displays[0]!=screen||mirrors.Length!=displays.Count-1)return true;
        for(int i=0;i<mirrors.Length;i++){
            var item=mirrors[i];
            if(item.Area!=displays[i+1]||(!primaryOnly&&(!Win.IsWindow(item.Handle)||Win.GetParent(item.Handle)!=worker)))return true;
        }
        return false;
    }
    internal bool EnsureSurface(){
        WallpaperTarget current;
        if(!desktop.TryFind(timer.ElapsedMilliseconds,out current))return false;
        desktop.ReadDisplays(displays,all.WaitOne(0));
        if(displays.Count==0)return false;
        if(device!=null&&(worker!=current.Parent||!Win.IsWindow(Handle)||Win.GetParent(Handle)!=worker||
            Changed()))Detach();
        if(device==null){
            if(!Attach(current))return false;
        }else{
            // Explorer can replace WorkerW or reorder it above a still-valid
            // wallpaper HWND. Repair that without restarting the video.
            bool replaced=current.Icons!=layout.Icons||current.Background!=layout.Background;
            if(!PlaceAll(current,replaced))return false;
            layout=current;
        }
        missing=0;waiting.Reset();ready.Set();
        return true;
    }
    void Run(){
        double nextFrame=0,second=0;
        bool paused=false;
        while(!closed&&!stop.WaitOne(0)) {
            PumpMessages();
            if(closed)break;
            double now=timer.Elapsed.TotalSeconds;
            try{
                if(timer.ElapsedMilliseconds>=nextCheck||device==null) {
                    if(!Win.Running(parent))break;
                    nextCheck=timer.ElapsedMilliseconds+1000;
                    if(!EnsureSurface()){
                        if(closed)break;
                        waiting.Set();Detach();paused=false;
                        // A missing shell is transient. Stay interruptible instead
                        // of turning a slow logon into a permanent playback error.
                        ++missing;stop.WaitOne(missing<10?350:1200);continue;
                    }
                }
                if(!Win.IsWindow(Handle)){Detach();paused=false;continue;}
                now=timer.Elapsed.TotalSeconds;
                if(capture.WaitOne(0)&&!pause.WaitOne(0)){
                    Directory.CreateDirectory(Tests.Dir);
                    string a=Path.Combine(Tests.Dir,"desktop-a.png");
                    Capture(a);
                    second=now+1.5;
                    WriteReport(false,String.Format(
                        "Started {0:O}\r\nWorkspace {1}\r\nGPU hardware={2}, texture={3}x{4}, output={5}x{6}, hwnd={7}, host={8}, visible={9}, frames={10}, seconds={11:F2}\r\n",
                        DateTime.Now,media,!device.Software,device.SourceWidth,device.SourceHeight,screen.Width,screen.Height,Handle,worker,Win.IsWindowVisible(Handle),device.FrameCount,motionTime)
                        +"Desktop "+layout.Details+Environment.NewLine);
                }
                if(pause.WaitOne(0)){
                    second=0;
                    device.PauseVideo(true);
                    paused=true;WaitForWork(nextCheck-timer.ElapsedMilliseconds);continue;
                }
                if(paused){device.PauseVideo(false);nextFrame=now;}
                if((mode==Format.Still||mode==Format.Animated)&&!device.Animated&&second==0){
                    paused=false;WaitForWork(nextCheck-timer.ElapsedMilliseconds);continue;
                }
                if(now<nextFrame){WaitForWork((nextFrame-now)*1000);continue;}
                if(!paused) motionTime+=Math.Max(0,Math.Min(.15,now-lastDraw));
                lastDraw=now;paused=false;
                double delay=1.0/(device.Software?12:(device.Animated?60:30));
                nextFrame=Math.Max(nextFrame+delay,now+delay*.5);
                if(second!=0&&now>=second){
                    Capture(Path.Combine(Tests.Dir,"desktop-b.png"));
                    WriteReport(true,String.Format("Ended {0:O}, frames={1}, seconds={2:F2}\r\n",DateTime.Now,device.FrameCount,motionTime));
                    second=0;
                }else device.Frame((float)motionTime,null);
                if(device.FrameCount>=90)failures=0;
                // A slow GIF may hold the same frame over many 60 Hz ticks.
                // Bound the sleep below the clock's 150 ms catch-up clamp.
                if(device.Animated)nextFrame=Math.Max(nextFrame,now+Math.Min(.1,device.NextImageTime-motionTime));
                WaitForWork((nextFrame-timer.Elapsed.TotalSeconds)*1000);
            }catch(Exception ex){
                bool shellLost=worker!=Z&&(!Win.IsWindow(worker)||!Win.IsWindow(Handle));
                Detach();paused=false;
                if(shellLost){waiting.Set();stop.WaitOne(400);continue;}
                // Both synchronous stream rejection and delayed decoder
                // errors must retry through the file-based player.
                if(mode==Format.Embedded&&!useFileFallback&&videoLength>0&&
                   (ex is ExternalException||ex is InvalidDataException||ex is IOException||
                    ex is NotSupportedException||ex is ArgumentException||ex is EntryPointNotFoundException||
                    ex is UnauthorizedAccessException||ex is InvalidCastException)){
                    useFileFallback=true;nextCheck=0;continue;
                }
                Log.Error(ex);
                if(++failures>=3)break;
                stop.WaitOne(700);
            }
        }
    }
    static void WriteReport(bool append,string text){
        // A busy diagnostic report must not restart a healthy renderer.
        try{
            string path=Path.Combine(Tests.Dir,"render.txt");
            if(append)File.AppendAllText(path,text);else File.WriteAllText(path,text);
        }catch(IOException e){Log.Error(e);}
        catch(UnauthorizedAccessException e){Log.Error(e);}
    }
    void Capture(string file){
        int previous=device.FrameCount;
        for(int n=0;n<80&&!stop.WaitOne(0);n++){
            device.Frame((float)motionTime,file);
            if(device.FrameCount!=previous)return;
            PumpMessages();stop.WaitOne(10);
        }
    }
    protected override void WndProc(ref Message m) {
        if(m.Msg==0x84){m.Result=(IntPtr)(-1);return;}
        if(m.Msg==0x14){m.Result=(IntPtr)1;return;}
        // WM_QUERYENDSESSION asks for consent. Windows can still cancel.
        if(m.Msg==0x11){m.Result=(IntPtr)1;return;}
        if(m.Msg==0x16){if(m.WParam!=Z)closed=true;m.Result=Z;return;}
        base.WndProc(ref m);
    }
    public void Dispose(){
        Detach();parent.Dispose();stop.Dispose();ready.Dispose();pause.Dispose();capture.Dispose();waiting.Dispose();all.Dispose();partial.Dispose();wake.Dispose();
    }
    internal static int MainLoop(string[] args,DesktopSurface desktop=null) {
        if(args.Length!=3)return 2;
        using(var host=new WallpaperHost(Int32.Parse(args[1]),args[2],desktop))host.Run();
        return 0;
    }
}
}
