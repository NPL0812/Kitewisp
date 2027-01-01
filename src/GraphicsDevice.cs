using System;
using System.IO;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Reflection;
using System.Collections.Generic;
using System.Text;

namespace Kite {
// A small D3D11 binding limited to the texture + full screen pass we use.
// Method slots follow d3d11.h / dxgi.h, including the IUnknown entries.
internal sealed class GraphicsDevice : IDisposable {
    [StructLayout(LayoutKind.Sequential)] struct Swap {
        public uint w,h,n,d,format,scanline,scaling,samples,quality,usage,buffers;
        public IntPtr output;
        public uint windowed,effect,flags;
    }
    [StructLayout(LayoutKind.Sequential)] struct Texture {
        public int w,h,mips,layers,format,samples,quality,usage,bind,cpu,misc;
    }
    [StructLayout(LayoutKind.Sequential)] struct Initial {public IntPtr data;public int pitch,slice;}
    [StructLayout(LayoutKind.Sequential)] struct BufferInfo {public int size,usage,bind,cpu,misc,stride;}
    [StructLayout(LayoutKind.Sequential)] struct Sampler {
        public int filter,u,v,w; public float bias;public int maxAniso,compare;
        public float r,g,b,a,minLod,maxLod;
    }
    [StructLayout(LayoutKind.Sequential)] struct Region {public float x,y,w,h,near,far;}
    [StructLayout(LayoutKind.Sequential)] struct Mapped {public IntPtr bytes;public int pitch,size;}
    [DllImport("d3d11.dll")] static extern int D3D11CreateDeviceAndSwapChain(IntPtr adapter,int driver,IntPtr software,uint flags,IntPtr levels,uint count,uint sdk,ref Swap desc,out IntPtr chain,out IntPtr device,out int level,out IntPtr context);
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)] static extern IntPtr LoadLibraryEx(string file,IntPtr reserved,uint flags);
    [DllImport("kernel32.dll",CharSet=CharSet.Ansi,ExactSpelling=true,SetLastError=true)] static extern IntPtr GetProcAddress(IntPtr module,string name);
    [DllImport("kernel32.dll")] static extern bool FreeLibrary(IntPtr module);
    delegate int Compile(byte[] src,UIntPtr size,string source,IntPtr defines,IntPtr include,string entry,string target,uint flags,uint more,out IntPtr code,out IntPtr errors);
    delegate int Adapter(IntPtr device,out IntPtr adapter);
    delegate int Parent(IntPtr adapter,ref Guid id,out IntPtr factory);
    delegate int NewChain(IntPtr factory,IntPtr device,ref Swap config,out IntPtr chain);
    delegate int GetBuffer(IntPtr a,int index,ref Guid id,out IntPtr texture);
    delegate int CreateView(IntPtr a,IntPtr texture,IntPtr info,out IntPtr result);
    delegate int NewTexture(IntPtr a,ref Texture info,IntPtr source,out IntPtr result);
    delegate int NewBuffer(IntPtr a,ref BufferInfo info,IntPtr data,out IntPtr result);
    delegate int NewShader(IntPtr a,IntPtr data,UIntPtr size,IntPtr link,out IntPtr result);
    delegate int NewSampler(IntPtr a,ref Sampler desc,out IntPtr value);
    delegate int SwapBuffers(IntPtr a,uint interval,uint flags);
    delegate IntPtr GetData(IntPtr a);
    delegate UIntPtr GetSize(IntPtr a);
    delegate void Target(IntPtr a,int count,ref IntPtr target,IntPtr depth);
    delegate void Viewport(IntPtr a,int count,ref Region viewport);
    delegate void Topology(IntPtr a,int kind);
    delegate void SetShader(IntPtr a,IntPtr shader,IntPtr linkage,int count);
    delegate void Bind(IntPtr a,int start,int n,[In]IntPtr[] targets);
    delegate void Update(IntPtr a,IntPtr dest,int sub,IntPtr box,[In]float[] src,int row,int slice);
    delegate void UpdatePixels(IntPtr a,IntPtr dest,int sub,IntPtr box,IntPtr src,int row,int slice);
    delegate void Draw(IntPtr a,int count,int start);
    delegate void Copy(IntPtr a,IntPtr dest,IntPtr src);
    delegate int Map(IntPtr a,IntPtr src,int sub,int kind,int flags,out Mapped result);
    delegate void Unmap(IntPtr a,IntPtr src,int sub);
    static T Call<T>(IntPtr obj,int index) where T:class {
        IntPtr fn=Marshal.ReadIntPtr(Marshal.ReadIntPtr(obj),index*IntPtr.Size);
        return (T)(object)Marshal.GetDelegateForFunctionPointer(fn,typeof(T));
    }
    static void Ok(int hr){if(hr<0)Marshal.ThrowExceptionForHR(hr);}
    readonly Stack<IntPtr> objects=new Stack<IntPtr>();
    readonly float[] uniforms=new float[44];
    internal struct Output {
        internal IntPtr Window;
        internal Size Size;
        internal Output(IntPtr handle,Size size){Window=handle;Size=size;}
    }
    sealed class Display {
        internal int Width,Height;
        internal IntPtr Chain,Back,Target;
        internal Region View;
        internal SwapBuffers Present;
    }
    readonly Display[] displays;
    int width,height;
    IntPtr dx,ctx,constants,videoTexture,videoView;
    Target setTarget;
    Viewport setViewport;
    Bind resources;
    IntPtr[] videoBinding;
    float sourceRatio;
    Update update;
    Draw draw;
    internal bool Software;
    internal int FrameCount;
    internal int Mip;
    internal int SourceWidth,SourceHeight;
    VideoPlayer video;
    Raster raster;
    IntPtr pixelTexture;
    UpdatePixels uploadFrame;
    internal bool Animated {get{return raster!=null&&raster.Animated;}}
    internal double NextImageTime {get{return raster.NextImageTime;}}
    internal bool IsVideo {get{return video!=null;}}
    internal void PauseVideo(bool state){if(video!=null)video.Pause(state);}
    internal GraphicsDevice(IntPtr hwnd,int w,int h,string project,bool movie=false,bool rasterSource=false,Output[] extra=null,long offset=0,long length=0) {
        width=w;height=h;
        displays=new Display[1+(extra==null?0:extra.Length)];
        try {
            var desc=new Swap {w=(uint)w,h=(uint)h,format=87,samples=1,usage=32,buffers=1,output=hwnd,windowed=1,effect=0};
            int level;IntPtr chain;
            int hr=D3D11CreateDeviceAndSwapChain(IntPtr.Zero,1,IntPtr.Zero,32,IntPtr.Zero,0,7,ref desc,out chain,out dx,out level,out ctx);
            if(hr<0){
                Software=true;
                Ok(D3D11CreateDeviceAndSwapChain(IntPtr.Zero,5,IntPtr.Zero,32,IntPtr.Zero,0,7,ref desc,out chain,out dx,out level,out ctx));
            }
            objects.Push(dx);objects.Push(ctx);
            displays[0]=Register(chain,w,h);
            if(displays.Length>1)AddDisplays(extra,desc);
            if(movie){
                video=new VideoPlayer(dx,project,offset,length);
                return;
            }
            if(rasterSource){PreparePipeline(null);LoadRaster(project);}
            else using(var scene=new Scene(project)){PreparePipeline(scene);Load(scene);}
        }catch{Dispose();throw;}
    }
    Display Register(IntPtr chain,int w,int h){
        objects.Push(chain);
        var d=new Display{Chain=chain,Width=w,Height=h,View=new Region{w=w,h=h,far=1}};
        Guid texId=new Guid("6f15aaf2-d208-4e89-9ab4-489535d34f9c");
        Ok(Call<GetBuffer>(chain,9)(chain,0,ref texId,out d.Back));objects.Push(d.Back);
        d.Present=Call<SwapBuffers>(chain,8);
        width=Math.Max(w,width);height=Math.Max(h,height);
        return d;
    }
    // Use the factory belonging to the active device. Each output owns a
    // separate swap chain, but the decoder, textures and clock are shared.
    void AddDisplays(Output[] extra,Swap desc){
        Guid deviceId=new Guid("54ec77fa-1377-44e6-8c32-88fd5f44c84c");
        Guid factoryId=new Guid("7b7166ec-21c7-44ae-b21a-c9ae321ae369");
        IntPtr dev=IntPtr.Zero,adapter=IntPtr.Zero,factory=IntPtr.Zero;
        try{
            Ok(Marshal.QueryInterface(dx,ref deviceId,out dev));
            Ok(Call<Adapter>(dev,7)(dev,out adapter));
            Ok(Call<Parent>(adapter,6)(adapter,ref factoryId,out factory));
            var create=Call<NewChain>(factory,10);
            for(int i=0;i<extra.Length;i++){
                var target=extra[i];IntPtr next;
                desc.output=target.Window;desc.w=(uint)target.Size.Width;desc.h=(uint)target.Size.Height;
                Ok(create(factory,dx,ref desc,out next));
                displays[i+1]=Register(next,target.Size.Width,target.Size.Height);
            }
        }finally{
            if(factory!=IntPtr.Zero)Marshal.Release(factory);
            if(adapter!=IntPtr.Zero)Marshal.Release(adapter);
            if(dev!=IntPtr.Zero)Marshal.Release(dev);
        }
    }
    void PreparePipeline(Scene scene){
        foreach(var d in displays){
            Ok(Call<CreateView>(dx,9)(dx,d.Back,IntPtr.Zero,out d.Target));objects.Push(d.Target);
        }
        setTarget=Call<Target>(ctx,33);
        setViewport=Call<Viewport>(ctx,44);
        Call<Topology>(ctx,24)(ctx,4);
        string source;
        using(var s=new StreamReader(Assembly.GetExecutingAssembly().GetManifestResourceStream("Kite.Wallpaper.hlsl")))source=s.ReadToEnd();
        // Only fixed, validated numeric options enter the built-in shader.
        // Compile once for this renderer, with unused texture reads removed.
        var options=String.Format(System.Globalization.CultureInfo.InvariantCulture,
            "#define MEDIA {0}\n#define SWAY_PASSES {1}\n#define BLOOM {2}\n",
            scene==null?(IsVideo?2:1):0,scene==null?0:scene.Passes.Count,
            scene!=null&&scene.Bloom>0?1:0);
        byte[] code=Encoding.UTF8.GetBytes(options+source);
        // Release the compiler and its private heap before decoding any texture.
        const uint SearchSystem32=0x800;
        IntPtr compiler=LoadLibraryEx("d3dcompiler_47.dll",IntPtr.Zero,SearchSystem32);
        if(compiler==IntPtr.Zero)throw new System.ComponentModel.Win32Exception();
        try{
            IntPtr entry=GetProcAddress(compiler,"D3DCompile");
            if(entry==IntPtr.Zero)throw new System.ComponentModel.Win32Exception();
            var compile=(Compile)Marshal.GetDelegateForFunctionPointer(entry,typeof(Compile));
            Shader(compile,code,true);Shader(compile,code,false);
        }finally{FreeLibrary(compiler);}
        IntPtr sampler;
        var description=new Sampler {filter=0x15,u=3,v=3,w=3,maxAniso=1,compare=1,maxLod=1000};
        Ok(Call<NewSampler>(dx,23)(dx,ref description,out sampler));objects.Push(sampler);
        Call<Bind>(ctx,10)(ctx,0,1,new[]{sampler});
        var b=new BufferInfo {size=uniforms.Length*4,bind=4};
        Ok(Call<NewBuffer>(dx,3)(dx,ref b,IntPtr.Zero,out constants));objects.Push(constants);
        Call<Bind>(ctx,16)(ctx,0,1,new[]{constants});
        update=Call<Update>(ctx,48);
        draw=Call<Draw>(ctx,13);
    }
    void Shader(Compile compile,byte[] bytes,bool vertex) {
        IntPtr code,error;
        int hr=compile(bytes,(UIntPtr)bytes.Length,null,IntPtr.Zero,IntPtr.Zero,vertex?"VS":"PS",vertex?"vs_4_0":"ps_4_0",0x8000,0,out code,out error);
        try {
            if(hr<0&&error!=IntPtr.Zero) throw new InvalidOperationException(Marshal.PtrToStringAnsi(Call<GetData>(error,3)(error)));
            Ok(hr);
            IntPtr shader;
            Ok(Call<NewShader>(dx,vertex?12:15)(dx,Call<GetData>(code,3)(code),Call<GetSize>(code,4)(code),IntPtr.Zero,out shader));
            objects.Push(shader);
            Call<SetShader>(ctx,vertex?11:9)(ctx,shader,IntPtr.Zero,0);
        }finally{
            if(code!=IntPtr.Zero)Marshal.Release(code);
            if(error!=IntPtr.Zero)Marshal.Release(error);
        }
    }
    IntPtr TextureView(IntPtr pixels,int w,int h,int row,int format,bool editable=false) {
        var t=new Texture {w=w,h=h,mips=1,layers=1,format=format,samples=1,usage=editable?0:1,bind=8};
        var src=new Initial {data=pixels,pitch=row,slice=row*h};
        IntPtr native=Marshal.AllocHGlobal(Marshal.SizeOf(typeof(Initial)));
        IntPtr texture=IntPtr.Zero,view;
        try{
            Marshal.StructureToPtr(src,native,false);
            Ok(Call<NewTexture>(dx,5)(dx,ref t,native,out texture));
            Ok(Call<CreateView>(dx,7)(dx,texture,IntPtr.Zero,out view));
            if(editable){pixelTexture=texture;objects.Push(texture);texture=IntPtr.Zero;}
            objects.Push(view);return view;
        }finally{if(texture!=IntPtr.Zero)Marshal.Release(texture);Marshal.FreeHGlobal(native);}
    }
    IntPtr TextureView(byte[] pixels,int w,int h,int row,int format){
        var handle=GCHandle.Alloc(pixels,GCHandleType.Pinned);
        try{return TextureView(handle.AddrOfPinnedObject(),w,h,row,format);}
        finally{handle.Free();}
    }

    void PrepareVideo(){
        PreparePipeline(null);
        // Media Foundation rounds fractional source crops to whole pixels,
        // leaving a black line on some aspect ratios. Transfer the uncropped
        // frame once and let the GPU sample it at each output's pixel centres.
        var t=new Texture{w=SourceWidth,h=SourceHeight,mips=1,layers=1,format=87,samples=1,bind=40};
        Ok(Call<NewTexture>(dx,5)(dx,ref t,IntPtr.Zero,out videoTexture));objects.Push(videoTexture);
        Ok(Call<CreateView>(dx,7)(dx,videoTexture,IntPtr.Zero,out videoView));objects.Push(videoView);
        resources=Call<Bind>(ctx,8);videoBinding=new IntPtr[1];
        sourceRatio=(float)SourceWidth/SourceHeight;
    }
    void LoadRaster(string file){
        raster=new Raster(file);
        try{
            var bm=raster.Pixels;
            SourceWidth=bm.Width;SourceHeight=bm.Height;
            sourceRatio=(float)bm.Width/bm.Height;
            Scene.Upload(bm,delegate(IntPtr ptr,int w,int h,int row){
                var image=TextureView(ptr,w,h,row,87,Animated);
                Call<Bind>(ctx,8)(ctx,0,1,new[]{image});
            });
            if(Animated)uploadFrame=Call<UpdatePixels>(ctx,48);
        }finally{if(!Animated){raster.Dispose();raster=null;}}
    }
    void UploadFrame(IntPtr ptr,int w,int h,int row){
        uploadFrame(ctx,pixelTexture,0,IntPtr.Zero,ptr,row,row*h);
    }
    void Load(Scene scene){
        sourceRatio=scene.Ratio;
        uniforms[40]=scene.Particles;
        uniforms[3]=scene.Bloom;
        uniforms[4]=.96078f;uniforms[5]=.72941f;uniforms[6]=.96471f;uniforms[7]=scene.Threshold;
        for(int i=0;i<scene.Passes.Count;i++){
            Scene.Pass p=scene.Passes[i];
            int n=8+4*i;
            uniforms[n]=p.Speed;uniforms[n+1]=p.Scale;uniforms[n+2]=p.Power;uniforms[n+3]=p.Phase;
            float cosine=(float)Math.Cos(p.Direction),sine=(float)Math.Sin(p.Direction);
            float span=scene.Ratio*p.Ratio,amp=.005f*p.Strength*p.Strength;
            uniforms[n+16]=cosine;uniforms[n+17]=sine;
            uniforms[n+18]=(cosine/span-sine*span)*amp;
            uniforms[n+19]=(sine/span+cosine*span)*amp;
        }
        IntPtr[] views=new IntPtr[4];
        while(Mip+1<scene.Levels&&(scene.Width>>(Mip+1))>=width*.9&&(scene.Height>>(Mip+1))>=height*.9)Mip++;
        scene.ImageLevel(Mip,(ptr,w,h,row)=>{views[0]=TextureView(ptr,w,h,row,87);SourceWidth=w;SourceHeight=h;});
        if(scene.Bloom>0){
            if(Mip==scene.Levels-1)views[3]=views[0];
            else scene.ImageLevel(scene.Levels-1,(ptr,w,h,row)=>{views[3]=TextureView(ptr,w,h,row,87);});
        }
        if(scene.Passes.Count>0){
            // R8, RG8 or RGBA8 UNORM. The shader only samples active passes.
            int format=scene.MaskChannels==1?61:scene.MaskChannels==2?49:28;
            scene.UploadMasks((ptr,w,h,row)=>views[1]=TextureView(ptr,w,h,row,format),true);
            var noise=new byte[256*256];new Random(366357).NextBytes(noise);
            views[2]=TextureView(noise,256,256,256,61);
        }
        Call<Bind>(ctx,8)(ctx,0,4,views);
    }
    internal void Frame(float time,string capture,Action<Bitmap> inspect=null) {
        if(video!=null){
            if(!video.NextFrame())return;
            SourceWidth=video.Width;SourceHeight=video.Height;
            var d=displays[0];
            if(displays.Length==1&&(long)d.Width*SourceHeight==(long)d.Height*SourceWidth){
                video.TransferTo(d.Back,d.Width,d.Height);
                if(capture!=null||inspect!=null)ReadOutput(0,inspect,capture);
                Ok(d.Present(d.Chain,0,0));FrameCount++;
                return;
            }
            if(videoTexture==IntPtr.Zero)PrepareVideo();
            videoBinding[0]=IntPtr.Zero;resources(ctx,0,1,videoBinding);
            video.TransferTo(videoTexture,SourceWidth,SourceHeight);
            videoBinding[0]=videoView;resources(ctx,0,1,videoBinding);
        }
        if(Animated){
            if(raster.Seek((long)Math.Round(time*1000.0)))Scene.Upload(raster.Pixels,UploadFrame);
            else if(FrameCount>=2&&capture==null&&inspect==null)return;
        }
        uniforms[0]=time;
        for(int i=0;i<displays.Length;i++){
            var d=displays[i];
            float aspect=(float)d.Width/d.Height;
            uniforms[1]=Math.Min(1f,aspect/sourceRatio);
            uniforms[2]=Math.Min(1f,sourceRatio/aspect);
            if(displays.Length>1||FrameCount==0){
                setTarget(ctx,1,ref d.Target,IntPtr.Zero);
                setViewport(ctx,1,ref d.View);
            }
            update(ctx,constants,0,IntPtr.Zero,uniforms,0,0);
            draw(ctx,3,0);
            if(i==0&&(capture!=null||inspect!=null))ReadOutput(0,inspect,capture);
        }
        foreach(var d in displays)Ok(d.Present(d.Chain,0,0));
        FrameCount++;
    }
    // A readback callback may use the borrowed bitmap only until Unmap.
    internal void ReadOutput(int index,Action<Bitmap> inspect,string file=null) {
        var d=displays[index];
        int width=d.Width,height=d.Height;
        var t=new Texture {w=width,h=height,mips=1,layers=1,format=87,samples=1,usage=3,cpu=0x20000};
        IntPtr memory;
        Ok(Call<NewTexture>(dx,5)(dx,ref t,IntPtr.Zero,out memory));
        try{
            Call<Copy>(ctx,47)(ctx,memory,d.Back);
            Mapped m;
            Ok(Call<Map>(ctx,14)(ctx,memory,0,1,0,out m));
            try{
                using(var image=new Bitmap(width,height,m.pitch,PixelFormat.Format32bppRgb,m.bytes)){
                    if(inspect!=null)inspect(image);
                    if(file!=null)image.Save(file,ImageFormat.Png);
                }
            }finally{Call<Unmap>(ctx,15)(ctx,memory,0);}
        }finally{Marshal.Release(memory);}
    }
    public void Dispose(){
        if(raster!=null){raster.Dispose();raster=null;}
        if(video!=null){video.Dispose();video=null;}
        while(objects.Count!=0){var p=objects.Pop();if(p!=IntPtr.Zero)Marshal.Release(p);}
    }
}
}
