using System;
using System.IO;
using System.Text;
using System.Drawing;
using System.Drawing.Imaging;
using System.Drawing.Drawing2D;
using System.Collections.Generic;
using Wic=System.Windows.Media.Imaging;

namespace Kite {
// A time-based player. The wall process owns the decoder, one output canvas
// and (for APNG disposal-to-previous) a small saved rectangle. No frame atlas.
internal sealed class Raster : IDisposable {
    sealed class Part {
        internal long Offset;
        internal int Bytes;
        internal Part(long offset,int bytes){Offset=offset;Bytes=bytes;}
    }
    sealed class Frame {
        internal Rectangle Area;
        internal int DisposeOp;
        internal bool Replace;
        internal readonly List<Part> Parts=new List<Part>();
    }
    readonly List<Frame> frames=new List<Frame>();
    readonly List<long> ends=new List<long>();
    readonly List<Part> palette=new List<Part>();
    FileStream input;
    BinaryReader reader;
    Bitmap canvas,gif,previous;
    bool webp;
    byte[] pngHeader;
    int width,height,index=-1;
    long cycle=-1;
    internal bool Animated {get{return ends.Count>1;}}
    internal int Count {get{return Math.Max(1,ends.Count);}}
    internal long Length {get{return ends.Count==0?0:ends[ends.Count-1];}}
    internal Bitmap Pixels {get{return canvas??gif;}}
    internal int Index {get{return index;}}
    internal double NextImageTime {get{return Animated?(cycle*(double)Length+ends[index])*.001:0;}}
    static void Check(bool valid){if(!valid)throw new InvalidDataException("图片数据不完整或不符合格式。");}
    static void CheckSize(int w,int h){
        if(w<1||h<1||w>16384||h>16384||(long)w*h>64000000)throw new InvalidDataException("图片尺寸超过渲染限制。");
    }
    internal Raster(string path){
        try{
            input=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read|FileShare.Delete);
            reader=new BinaryReader(input);
            string ext=Path.GetExtension(path).ToLowerInvariant();
            if(ext==".webp")ReadWebP();
            if(ext==".png"||ext==".apng")ReadPng();
            if(canvas==null&&frames.Count==0){
                input.Position=0;
                var value=new Bitmap(input);
                canvas=value;
                CheckSize(value.Width,value.Height);
                if(value.RawFormat.Guid==ImageFormat.Gif.Guid&&value.GetFrameCount(FrameDimension.Time)>1) {
                    gif=value;canvas=null;
                    int count=gif.GetFrameCount(FrameDimension.Time);
                    byte[] delay=null;
                    try{delay=gif.GetPropertyItem(0x5100).Value;}catch(ArgumentException){}
                    for(int i=0;i<count;i++){
                        int cs=delay!=null&&delay.Length>=4*(i+1)?BitConverter.ToInt32(delay,4*i):0;
                        AddTime(cs>0?(long)cs*10:100);
                    }
                }
            }else if(frames.Count>0) {
                Check(frames.Count==ends.Count);
                canvas=new Bitmap(width,height,PixelFormat.Format32bppArgb);
            }
            CheckSize(Pixels.Width,Pixels.Height);
            Seek(0);
        }catch{Dispose();throw;}
    }
    void AddTime(long delay){ends.Add(checked(Length+Math.Max(10,delay)));}
    Frame NewFrame(int x,int y,int w,int h,int disposal,bool replace){
        Check(w>0&&h>0&&x>=0&&y>=0&&x<=width-w&&y<=height-h&&disposal>=0&&disposal<=2);
        var frame=new Frame{Area=new Rectangle(x,y,w,h),DisposeOp=disposal,Replace=replace};
        frames.Add(frame);return frame;
    }
    internal bool Seek(long ms){
        if(ends.Count==0){index=0;return false;}
        ms=Math.Max(0,ms);
        long loop=ms/Length,offset=ms%Length;
        int target=ends.BinarySearch(offset+1);
        if(target<0)target=~target;
        if(index==target&&cycle==loop)return false;
        if(gif!=null){
            gif.SelectActiveFrame(FrameDimension.Time,target);
        }else{
            if(loop!=cycle||target<index){
                if(previous!=null){previous.Dispose();previous=null;}
                using(var g=Graphics.FromImage(canvas))g.Clear(Color.Transparent);
                index=-1;
            }
            for(int i=index+1;i<=target;i++)Compose(i);
        }
        cycle=loop;index=target;return true;
    }
    void Compose(int i){
        var frame=frames[i];
        if(i>0){
            var last=frames[i-1];
            if(last.DisposeOp!=0)using(var g=Graphics.FromImage(canvas)){
                g.CompositingMode=CompositingMode.SourceCopy;
                if(last.DisposeOp==1)g.FillRectangle(Brushes.Transparent,last.Area);
                else if(previous!=null){g.DrawImageUnscaled(previous,last.Area.Location);previous.Dispose();previous=null;}
            }
        }
        if(frame.DisposeOp==2)previous=canvas.Clone(frame.Area,PixelFormat.Format32bppArgb);
        using(var ms=new MemoryStream()){
            if(webp)WebFrame(ms,frame);else PngFrame(ms,frame);
            ms.Position=0;
            using(var image=webp?DecodeWebP(ms):new Bitmap(ms))
            using(var g=Graphics.FromImage(canvas)){
                Check(image.Size==frame.Area.Size);
                g.CompositingMode=frame.Replace?CompositingMode.SourceCopy:CompositingMode.SourceOver;
                g.DrawImageUnscaled(image,frame.Area.Location);
            }
        }
    }
    static int Big(byte[] b,int p){return (b[p]<<24)|(b[p+1]<<16)|(b[p+2]<<8)|b[p+3];}
    static int Little24(byte[] b,int p){return b[p]|(b[p+1]<<8)|(b[p+2]<<16);}
    static void PutBig(byte[] b,int p,int x){
        b[p]=(byte)(x>>24);b[p+1]=(byte)(x>>16);b[p+2]=(byte)(x>>8);b[p+3]=(byte)x;
    }
    static void Put24(byte[] b,int p,int x){b[p]=(byte)x;b[p+1]=(byte)(x>>8);b[p+2]=(byte)(x>>16);}
    string Four(){return Encoding.ASCII.GetString(reader.ReadBytes(4));}
    void ReadPng(){
        Check(reader.ReadUInt64()==0x0A1A0A0D474E5089UL);
        int count=0;Frame f=null;
        while(input.Position+12<=input.Length){
            var size=reader.ReadBytes(4);
            int n=Big(size,0);string type=Four();
            long pos=input.Position;
            Check(n>=0&&n<=input.Length-pos-4);
            if(type=="IHDR"){
                Check(n==13);
                pngHeader=reader.ReadBytes(13);
                width=Big(pngHeader,0);height=Big(pngHeader,4);CheckSize(width,height);
            }else if(type=="acTL"){
                Check(n==8);count=Big(reader.ReadBytes(4),0);Check(count>0);
            }else if(type=="fcTL"){
                Check(count>0&&n==26&&frames.Count<count);
                var data=reader.ReadBytes(n);
                f=NewFrame(Big(data,12),Big(data,16),Big(data,4),Big(data,8),data[24],data[25]==0);
                int numerator=data[20]*256+data[21],denominator=data[22]*256+data[23];
                AddTime((long)Math.Round(1000.0*numerator/(denominator==0?100:denominator)));
            }else if(type=="IDAT"){
                if(count==0)return; // ordinary PNG
                if(f!=null)f.Parts.Add(new Part(pos,n));
            }else if(type=="fdAT"){
                Check(f!=null&&n>=4);
                f.Parts.Add(new Part(pos+4,n-4));
            }else if(type=="PLTE"||type=="tRNS")palette.Add(new Part(pos-8,n+12));
            else if(type=="IEND")break;
            input.Position=pos+n+4;
        }
        Check(count==frames.Count&&pngHeader!=null);
        foreach(var frame in frames)Check(frame.Parts.Count>0);
    }
    static readonly uint[] CrcTable=MakeTable();
    static uint[] MakeTable(){
        var table=new uint[256];
        for(uint i=0;i<256;i++){
            uint c=i;
            for(int k=0;k<8;k++)c=(c>>1)^((c&1)!=0?0xedb88320U:0);
            table[i]=c;
        }
        return table;
    }
    static void PngChunk(MemoryStream ms,string type,byte[] data){
        var size=new byte[4];PutBig(size,0,data.Length);
        ms.Write(size,0,4);
        uint crc=0xffffffff;
        foreach(byte c in Encoding.ASCII.GetBytes(type)){ms.WriteByte(c);crc=CrcTable[(crc^c)&255]^(crc>>8);}
        ms.Write(data,0,data.Length);
        foreach(byte c in data)crc=CrcTable[(crc^c)&255]^(crc>>8);
        PutBig(size,0,unchecked((int)~crc));ms.Write(size,0,4);
    }
    byte[] Bytes(Part part){
        input.Position=part.Offset;
        var data=reader.ReadBytes(part.Bytes);Check(data.Length==part.Bytes);return data;
    }
    void PngFrame(MemoryStream ms,Frame f){
        var header=(byte[])pngHeader.Clone();
        PutBig(header,0,f.Area.Width);PutBig(header,4,f.Area.Height);
        ms.Write(new byte[]{137,80,78,71,13,10,26,10},0,8);
        PngChunk(ms,"IHDR",header);
        foreach(var part in palette)ms.Write(Bytes(part),0,part.Bytes);
        foreach(var part in f.Parts)PngChunk(ms,"IDAT",Bytes(part));
        PngChunk(ms,"IEND",new byte[0]);
    }

    void ReadWebP(){
        webp=true;
        Check(Four()=="RIFF");long end=reader.ReadUInt32()+8L;
        Check(end<=input.Length&&Four()=="WEBP");
        bool animation=false;
        while(input.Position+8<=end){
            string type=Four();int n=reader.ReadInt32();long pos=input.Position;
            Check(n>=0&&n<=end-pos);
            if(type=="VP8X"){
                Check(n>=10);var b=reader.ReadBytes(10);
                animation=(b[0]&2)!=0;
                width=Little24(b,4)+1;height=Little24(b,7)+1;CheckSize(width,height);
            }else if(type=="ANMF"){
                Check(animation&&n>=24);
                var b=reader.ReadBytes(16);
                var f=NewFrame(2*Little24(b,0),2*Little24(b,3),Little24(b,6)+1,Little24(b,9)+1,b[15]&1,(b[15]&2)!=0);
                f.Parts.Add(new Part(pos+16,n-16));AddTime(Little24(b,12));
            }
            input.Position=pos+n+(n&1);
        }
        if(animation)Check(frames.Count>0);
        else{input.Position=0;canvas=DecodeWebP(input);}
    }
    void WebFrame(MemoryStream ms,Frame f){
        var data=Bytes(f.Parts[0]);
        bool alpha=Encoding.ASCII.GetString(data,0,4)=="ALPH";
        int pad=data.Length&1;
        using(var b=new BinaryWriter(ms,Encoding.ASCII,true)){
            b.Write(Encoding.ASCII.GetBytes("RIFF"));b.Write(4+data.Length+pad+(alpha?18:0));b.Write(Encoding.ASCII.GetBytes("WEBP"));
            if(alpha){
                b.Write(Encoding.ASCII.GetBytes("VP8X"));b.Write(10);
                byte[] header=new byte[10];header[0]=16;
                Put24(header,4,f.Area.Width-1);Put24(header,7,f.Area.Height-1);b.Write(header);
            }
            b.Write(data);
            if(pad!=0)b.Write((byte)0);
        }
    }
    static Bitmap DecodeWebP(Stream input){
        // WIC uses the already installed Windows WebP decoder. Decode each
        // ANMF rectangle as an ordinary WebP, including its optional alpha.
        var decoder=Wic.BitmapDecoder.Create(input,Wic.BitmapCreateOptions.IgnoreColorProfile,Wic.BitmapCacheOption.OnLoad);
        var src=decoder.Frames[0];
        int w=src.PixelWidth,h=src.PixelHeight;CheckSize(w,h);
        var bgra=new Wic.FormatConvertedBitmap(src,System.Windows.Media.PixelFormats.Bgra32,null,0);
        var image=new Bitmap(w,h,PixelFormat.Format32bppArgb);
        try{
            var bits=image.LockBits(new Rectangle(0,0,w,h),ImageLockMode.WriteOnly,PixelFormat.Format32bppArgb);
            try{bgra.CopyPixels(System.Windows.Int32Rect.Empty,bits.Scan0,bits.Stride*h,bits.Stride);}
            finally{image.UnlockBits(bits);}
            return image;
        }catch{image.Dispose();throw;}
    }
    public void Dispose(){
        if(previous!=null)previous.Dispose();
        if(canvas!=null)canvas.Dispose();
        if(gif!=null)gif.Dispose();
        if(reader!=null)reader.Dispose();else if(input!=null)input.Dispose();
    }
}
}
