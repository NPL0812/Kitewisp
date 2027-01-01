using System;
using System.IO;
using System.IO.MemoryMappedFiles;
using System.Runtime.InteropServices;
using System.Text;
using System.Drawing;
using System.Drawing.Imaging;
using System.Collections.Generic;
using Map=System.Collections.Generic.Dictionary<string,object>;
namespace Kite {
// Inspect data-only PKG tables. No packaged shaders or scripts are executed.
// The browser reads headers and small JSON entries; pixels are decoded by the
// wallpaper process only after a selection is made.
internal sealed class Scene : IDisposable {
    readonly FileStream data;
    readonly BinaryReader r;
    MemoryMappedFile mapped;
    // A read-only, bounded window into an existing package. Creating a view
    // doesn't make another copy of the texture or write a temporary file.
    Stream Slice(int count){
        if(mapped==null)mapped=MemoryMappedFile.CreateFromFile(data,null,0,MemoryMappedFileAccess.Read,null,HandleInheritability.None,true);
        return mapped.CreateViewStream(data.Position,count,MemoryMappedFileAccess.Read);
    }
    readonly Dictionary<string,Entry> index = new Dictionary<string,Entry>(StringComparer.OrdinalIgnoreCase);
    readonly long start;
    struct Entry {internal int Offset,Length;}
    internal class Pass {
        internal string Texture;
        internal float Phase,Power,Ratio,Scale,Direction,Speed,Strength;
    }
    internal readonly List<Pass> Passes=new List<Pass>();
    internal float Bloom,Threshold;
    internal long VideoOffset,VideoLength;
    internal int MaskWidth=1,MaskHeight=1,Width,Height,Levels,Particles;
    internal float Ratio {get{return (float)Width/Height;}}
    internal bool Simplified;
    string imageName;
    static void Check(bool ok){if(!ok)throw new InvalidDataException("场景包或纹理格式尚不兼容。");}
    string ReadName(){
        int n=r.ReadInt32();Check(n>0&&n<=2048);
        return Encoding.UTF8.GetString(r.ReadBytes(n)).Replace('\\','/');
    }
    Entry Seek(string name){
        Entry e;if(!index.TryGetValue(name,out e))throw new InvalidDataException("场景使用了外部材质或模型，"+Brand.Name+" 无法独立加载。");
        data.Position=start+e.Offset;return e;
    }
    Map Json(string name){
        var e=Seek(name);Check(e.Length<=4194304);
        return JsonFields.Parse(Encoding.UTF8.GetString(r.ReadBytes(e.Length)).TrimStart('\uFEFF'));
    }
    internal Scene(string path){
        data=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read|FileShare.Delete);
        r=new BinaryReader(data,Encoding.UTF8);
        try {
            string ver=ReadName();int number;
            Check(ver.StartsWith("PKGV")&&int.TryParse(ver.Substring(4),out number)&&number>=11&&number<=23);
            int count=r.ReadInt32();Check(count>0&&count<=4096);
            for(int i=0;i<count;i++){
                string name=ReadName();
                index.Add(name,new Entry{Offset=r.ReadInt32(),Length=r.ReadInt32()});
            }
            start=data.Position;
            foreach(var e in index.Values)Check(e.Length>=0&&e.Offset>=0&&start+e.Offset+e.Length<=data.Length);
            Inspect();
        }catch{Dispose();throw;}
    }
    void Inspect(){
        var json=Json("scene.json");
        var general=json.Sub("general");
        bool bloom=Object.Equals(general.Get("bloom"),true);
        Bloom=bloom?Math.Max(0,Math.Min(.32f,general.Number("bloomstrength"))):0;
        Threshold=Math.Min(.96f,Math.Max(0,general.Number("bloomthreshold",.5f)));
        Map main=null;
        int layers=0;
        foreach(var row in json.ListOf("objects")){
            var obj=row as Map;
            if(obj==null||!obj.IsVisible())continue;
            string particle=obj.Str("particle").ToLowerInvariant();
            if(particle.Length>0){
                if(particle.Contains("snow"))Particles|=1;
                if(particle.Contains("fireflies")||particle.Contains("sparkle"))Particles|=2;
                if(particle.Contains("ember"))Particles|=4;
                if(particle.Contains("fog"))Particles|=8;
                Simplified=true;
            }
            if(obj.Str("image").Length==0){Simplified=true;continue;}
            string size=obj.Str("size");
            float x;
            if(float.TryParse(size.Split(' ')[0],System.Globalization.NumberStyles.Float,System.Globalization.CultureInfo.InvariantCulture,out x)&&x<16){Simplified=true;continue;}
            if(main==null)main=obj;
            layers++;
        }
        if(layers!=1)throw new InvalidDataException(layers>1?"该场景包含 "+layers+" 个可见图层，暂不支持多层合成及关联动画。":"此项目依赖模型、脚本或粒子系统，缺少独立画面。");
        var model=Json(main.Str("image"));
        var materials=Json(model.Str("material")).ListOf("passes");
        Check(materials.Length>0);
        imageName="materials/"+(materials[0] as Map).ListOf("textures").At(0)+".tex";
        int levels;
        long limit=Header(imageName,0,out levels);
        Levels=levels;
        Width=r.ReadInt32();Height=r.ReadInt32();int compressed=r.ReadInt32();r.ReadInt32();int bytes=r.ReadInt32();
        Check(Width>0&&Height>0&&Width<=16384&&Height<=16384&&(long)Width*Height<=64000000&&compressed==0&&bytes>12&&bytes<=limit-data.Position);
        long pos=data.Position;
        byte[] sig=r.ReadBytes(12);
        if(Encoding.ASCII.GetString(sig,4,4)=="ftyp"){
            VideoOffset=pos;VideoLength=bytes;Simplified=true;return;
        }
        Check((sig[0]==137&&sig[1]==80)||(sig[0]==255&&sig[1]==216));
        foreach(var item in main.ListOf("effects")){
            var effect=item as Map;
            if(effect==null||!effect.IsVisible())continue;
            if(effect.Str("file")!="effects/foliagesway/effect.json"){Simplified=true;continue;}
            foreach(var pass in effect.ListOf("passes")){
                var block=pass as Map;
                if(block==null||Passes.Count>=4){Simplified=true;continue;}
                var values=block.Sub("constantshadervalues");
                var p=new Pass{
                    Phase=values.Number("phase",.5f),Power=values.Number("power",1),Ratio=values.Number("ratio",.3f),
                    Scale=values.Number("scale",.05f),Direction=values.Number("scrolldirection"),
                    Speed=values.Number("speeduv",5),Strength=values.Number("strength",.4f)
                };
                Check(p.Ratio>=.005f&&p.Power>0&&p.Ratio<=20&&Math.Abs(p.Strength)<=2);
                var mask=block.ListOf("textures").At(1);
                if(!String.IsNullOrEmpty(mask)){
                    p.Texture="materials/"+mask+".tex";
                    Header(p.Texture,9,out levels);
                    int w=r.ReadInt32(),h=r.ReadInt32();
                    Check(w>0&&h>0&&w<=16384&&h<=16384&&(long)w*h<=10000000&&(MaskWidth==1||MaskWidth==w&&MaskHeight==h));
                    MaskWidth=w;MaskHeight=h;
                }
                Passes.Add(p);
            }
        }
        if(Passes.Count==0&&Particles==0)throw new InvalidDataException("暂时无法还原此项目的动态效果。");
    }
    long Header(string name,int format,out int levels){
        var entry=Seek(name);long origin=data.Position;
        Check(entry.Length>=88&&Encoding.ASCII.GetString(r.ReadBytes(18))=="TEXV0005\0TEXI0001\0"&&r.ReadInt32()==format);
        data.Position=origin+46;
        string version=Encoding.ASCII.GetString(r.ReadBytes(9));
        Check((version=="TEXB0003\0"||version=="TEXB0004\0")&&r.ReadInt32()==1);
        data.Position=origin+(version=="TEXB0003\0"?63:67);
        levels=r.ReadInt32();Check(levels>0&&levels<=16);
        return origin+entry.Length;
    }
    internal void ImageLevel(int level,Action<IntPtr,int,int,int> upload){
        int levels;long limit=Header(imageName,0,out levels);Check(level>=0&&level<levels);
        for(int i=0;i<=level;i++) {
            int w=r.ReadInt32(),h=r.ReadInt32(),packed=r.ReadInt32();r.ReadInt32();int n=r.ReadInt32();
            Check(w>0&&h>0&&w<=Width&&h<=Height&&packed==0&&n>=12&&n<=96000000&&data.Position+n<=limit);
            if(i!=level){data.Position+=n;continue;}
            using(var stream=Slice(n))
            using(var src=new Bitmap(stream)){
                Check(w==src.Width&&h==src.Height);
                Upload(src,upload);
            }
        }
    }
    internal static void Upload(Bitmap src,Action<IntPtr,int,int,int> upload){
        int w=src.Width,h=src.Height;
        Check(w>0&&h>0&&w<=16384&&h<=16384&&(long)w*h<=64000000);
        var bits=src.LockBits(new Rectangle(0,0,w,h),ImageLockMode.ReadOnly,PixelFormat.Format32bppArgb);
        try{Check(bits.Stride>0);upload(bits.Scan0,w,h,bits.Stride);}
        finally{src.UnlockBits(bits);}
    }
    internal int MaskChannels {get{return Passes.Count<=1?1:Passes.Count==2?2:4;}}
    internal void UploadMasks(Action<IntPtr,int,int,int> upload,bool compact=false){
        // Interleave only the required channels one row at a time. The upload callback
        // consumes the native bitmap synchronously; nothing retains its pointer.
        var channels=new MaskChannel[Passes.Count];
        try{
            for(int i=0;i<channels.Length;i++){
                if(Passes[i].Texture==null)continue;
                int levels;long limit=Header(Passes[i].Texture,9,out levels);
                Check(r.ReadInt32()==MaskWidth&&r.ReadInt32()==MaskHeight);
                int size=MaskWidth*MaskHeight;
                int packed=r.ReadInt32(),raw=r.ReadInt32(),n=r.ReadInt32();
                Check(n>0&&n<=size+size/255+32&&data.Position+n<=limit);
                Check((packed==1&&raw==size)||(packed==0&&n==size));
                channels[i]=new MaskChannel(Slice(n),packed==1);
            }
            int step=compact?MaskChannels:4,stride=checked(MaskWidth*step);
            var row=new byte[stride];
            for(int i=0;i<channels.Length;i++)
                if(channels[i]==null)for(int j=i;j<stride;j+=step)row[j]=255;
            IntPtr pixels=Marshal.AllocHGlobal(checked(stride*MaskHeight));
            try{
                for(int y=0;y<MaskHeight;y++){
                    for(int i=0;i<channels.Length;i++){
                        var mask=channels[i];
                        if(mask!=null)for(int j=i;j<stride;j+=step)row[j]=mask.Next();
                    }
                    Marshal.Copy(row,0,IntPtr.Add(pixels,stride*y),stride);
                }
                foreach(var mask in channels)if(mask!=null)mask.Finish();
                upload(pixels,MaskWidth,MaskHeight,stride);
            }finally{Marshal.FreeHGlobal(pixels);}
        }finally{foreach(var mask in channels)if(mask!=null)mask.Dispose();}
    }
    // Materialize only the selected embedded MP4, using an atomic, private
    // cache entry in the project. Do not extract path names from the package.
    internal static string VideoPath(string source,long length){
        string name=Path.GetFileName(Path.GetDirectoryName(source));
        return Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"Wallpapers",".video-cache",
            name+"-"+File.GetLastWriteTimeUtc(source).Ticks+"-"+length+".mp4");
    }
    internal string CacheVideo(){
        Check(VideoLength>0&&VideoLength<=data.Length-VideoOffset);
        string dest=VideoPath(data.Name,VideoLength);
        if(File.Exists(dest)&&new FileInfo(dest).Length==VideoLength)return dest;
        string dir=Path.GetDirectoryName(dest);
        Directory.CreateDirectory(dir);
        Storage.CheckSpace(dir,VideoLength);
        var temp=dest+"."+Guid.NewGuid().ToString("N")+".tmp";
        try{
            data.Position=VideoOffset;
            using(var output=new FileStream(temp,FileMode.CreateNew,FileAccess.Write)){
                long left=VideoLength;byte[] buffer=new byte[131072];
                while(left>0){
                    int n=data.Read(buffer,0,(int)Math.Min(left,buffer.Length));
                    Check(n>0);output.Write(buffer,0,n);left-=n;
                }
            }
            if(File.Exists(dest))File.Replace(temp,dest,null);else File.Move(temp,dest);
            return dest;
        }finally{if(File.Exists(temp))File.Delete(temp);}
    }
    // A raw LZ4 match can address at most 65535 previous bytes. This fixed
    // history also handles overlapping matches across row and window boundaries.
    sealed class MaskChannel:IDisposable {
        readonly Stream stream;
        readonly byte[] history;
        int written,literals,match,distance,token;
        bool needOffset;
        internal MaskChannel(Stream input,bool compressed){
            stream=input;
            if(compressed)history=new byte[65536];
        }
        int Read(){
            int b=stream.ReadByte();Check(b>=0);return b;
        }
        int Length(int count){
            if(count==15){
                int extra;
                do{extra=Read();count=checked(count+extra);}while(extra==255);
            }
            return count;
        }
        internal byte Next(){
            if(history==null)return (byte)Read();
            if(literals==0&&match==0&&!needOffset){
                token=Read();literals=Length(token>>4);needOffset=true;
            }
            byte value;
            if(literals>0){literals--;value=(byte)Read();}
            else{
                if(needOffset){
                    distance=Read()|(Read()<<8);
                    Check(distance>0&&distance<=written);
                    match=checked(4+Length(token&15));needOffset=false;
                }
                value=history[(written-distance)&65535];match--;
            }
            history[written&65535]=value;
            written++;
            return value;
        }
        internal void Finish(){
            Check(literals==0&&match==0);
            if(history!=null&&!needOffset&&stream.Position+1==stream.Length)Check(Read()==0);
            Check(stream.Position==stream.Length);
        }
        public void Dispose(){stream.Dispose();}
    }
    internal static byte[] DecodeBlock(byte[] a,int capacity){
        using(var channel=new MaskChannel(new MemoryStream(a,false),true)){
            var result=new byte[capacity];
            for(int i=0;i<capacity;i++)result[i]=channel.Next();
            channel.Finish();return result;
        }
    }
    public void Dispose(){if(mapped!=null)mapped.Dispose();r.Dispose();}
}
}
