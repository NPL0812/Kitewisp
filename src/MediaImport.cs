using System;
using System.IO;
using System.Drawing;
using System.Drawing.Imaging;
using System.Text;
using System.Security.Cryptography;
using System.Threading;
using System.Diagnostics;
using System.Windows.Forms;
using System.Web.Script.Serialization;

namespace Kite {
internal sealed class ImportResult {
    internal string Key,Error;
    internal bool Duplicate;
}
internal static class MediaImport {
    internal const string Images="*.gif;*.webp;*.apng;*.png;*.jpg;*.jpeg;*.bmp";
    internal const string Movies="*.mp4;*.m4v;*.wmv;*.mov;*.webm";
    internal const string Filter="壁纸文件|"+Images+";"+Movies+"|动图和图片|"+Images+"|视频|"+Movies;
    internal static string Root {get{return Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"Wallpapers","Imports");}}
    internal static bool HasExtension(string patterns,string ext){
        return !String.IsNullOrEmpty(ext)&&Array.IndexOf(patterns.Split(';'),"*"+ext.ToLowerInvariant())>=0;
    }
    // Both ComputeHash and CopyTo read in chunks. Stop at a chunk boundary
    // rather than finishing a large video after the gallery is disposed.
    sealed class ImportInput:FileStream {
        readonly CancellationToken cancel;
        internal ImportInput(string path,CancellationToken cancel)
            :base(path,FileMode.Open,FileAccess.Read,FileShare.Read,131072,FileOptions.SequentialScan){
            this.cancel=cancel;
        }
        public override int Read(byte[] buffer,int offset,int count){
            cancel.ThrowIfCancellationRequested();
            return base.Read(buffer,offset,count);
        }
    }
    static string Identity(Stream stream){
        using(var hash=SHA256.Create())return BitConverter.ToString(hash.ComputeHash(stream)).Replace("-","").ToLowerInvariant();
    }
    static bool Duplicate(string id,string folder,CancellationToken cancel){
        if(!Directory.Exists(folder))return false;
        var item=Library.ImportedProject(id);
        if(item==null)return false;
        using(var preview=item.Thumbnail(32,20))if(preview==null)return false;
        using(var s=new ImportInput(item.Media,cancel))
            return Identity(s)==id;
    }
    // Replace only an incomplete private import. Preserve the damaged files
    // outside the visible catalogue, and roll back if publishing fails.
    static void Publish(string temp,string folder,string token){
        if(!Directory.Exists(folder)){Directory.Move(temp,folder);return;}
        var dir=new DirectoryInfo(folder);
        if(!String.Equals(dir.Parent.FullName,Path.GetFullPath(Root),StringComparison.OrdinalIgnoreCase)||
           (dir.Attributes&FileAttributes.ReparsePoint)!=0)throw new InvalidDataException("无法安全修复库内副本");
        foreach(var entry in dir.GetFileSystemInfos()){
            string name=entry.Name;
            if((entry.Attributes&(FileAttributes.Directory|FileAttributes.ReparsePoint))!=0||
               (name!="project.json"&&name!="cover.png"&&name!="kind.txt"&&!name.StartsWith("asset.",StringComparison.Ordinal)))
                throw new InvalidDataException("导入目录内有其他文件，已保留原目录");
        }
        string backup=Path.Combine(Root,".damaged-"+token);
        Directory.Move(folder,backup);
        try{Directory.Move(temp,folder);}
        catch{if(!Directory.Exists(folder))Directory.Move(backup,folder);throw;}
    }
    static void CopyAsset(FileStream src,string path){
        src.Position=0;
        using(var copy=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None,131072))
            src.CopyTo(copy,131072);
    }
    static void Probe(string token,string file,string title,CancellationToken cancel){
        cancel.ThrowIfCancellationRequested();
        var start=new ProcessStartInfo(Application.ExecutablePath,"--prepare-media "+token){
            UseShellExecute=false,CreateNoWindow=true,WorkingDirectory=AppDomain.CurrentDomain.BaseDirectory
        };
        start.EnvironmentVariables["KITE_IMPORT_FILE"]=file;
        start.EnvironmentVariables["KITE_IMPORT_TITLE"]=title;
        using(var job=Process.Start(start)){
            var watch=Stopwatch.StartNew();
            while(!job.WaitForExit(100)){
                if(!cancel.IsCancellationRequested&&watch.ElapsedMilliseconds<35000)continue;
                // Only the private --prepare-media child for this staging folder.
                try{if(!job.HasExited)job.Kill();}catch(InvalidOperationException){}
                job.WaitForExit(2000);
                cancel.ThrowIfCancellationRequested();
                throw new InvalidDataException("解码超时");
            }
            cancel.ThrowIfCancellationRequested();
            if(job.ExitCode!=0)throw new InvalidDataException("无法解码该文件");
        }
    }
    // Never publish a partial import. Hold the source open with write sharing
    // disabled until probing and copying are both complete.
    internal static ImportResult One(string source,CancellationToken cancel=default(CancellationToken)){
        string temp=null;
        try{
            cancel.ThrowIfCancellationRequested();
            if(!File.Exists(source))return new ImportResult{Error="请选择本地文件"};
            string ext=Path.GetExtension(source).ToLowerInvariant();
            if(!HasExtension(Images,ext)&&!HasExtension(Movies,ext))return new ImportResult{Error="文件类型无法播放"};
            string title=Path.GetFileNameWithoutExtension(source);
            if(String.IsNullOrWhiteSpace(title))title="本地壁纸";
            string id,folder;
            string token=Guid.NewGuid().ToString("N");
            using(var src=new ImportInput(source,cancel)){
                if(src.Length==0)throw new InvalidDataException("空文件");
                id=Identity(src);
                folder=Path.Combine(Root,id);
                if(Duplicate(id,folder,cancel))return new ImportResult{Key="import:"+id,Duplicate=true};
                cancel.ThrowIfCancellationRequested();
                string fresh=Path.Combine(Root,".stage-"+token);
                if(Directory.Exists(fresh))throw new IOException();
                Directory.CreateDirectory(fresh);temp=fresh;
                Storage.CheckSpace(temp,src.Length);
                string asset=Path.Combine(temp,"asset"+ext);
                // Media Foundation only accepts local inputs. Preserve support
                // for files picked on network shares by staging those first.
                bool stageFirst=src.Name.StartsWith(@"\\",StringComparison.Ordinal);
                if(stageFirst)CopyAsset(src,asset);
                Probe(token,stageFirst?asset:src.Name,title,cancel);
                if(!File.Exists(Path.Combine(temp,"cover.png"))||!File.Exists(Path.Combine(temp,"project.json")))
                    throw new InvalidDataException("预览生成失败");
                if(!stageFirst){
                    Storage.CheckSpace(temp,src.Length);
                    CopyAsset(src,asset);
                }
            }
            cancel.ThrowIfCancellationRequested();
            Publish(temp,folder,token);
            temp=null;
            return new ImportResult{Key="import:"+id};
        }catch(OperationCanceledException){return new ImportResult{Error="已取消导入"};}
         catch(InvalidDataException ex){return new ImportResult{Error=ex.Message};}
         catch(UnauthorizedAccessException){return new ImportResult{Error="文件或导入目录无访问权限"};}
         catch(IOException){return new ImportResult{Error="无法读写文件，请检查空间和文件占用"};}
         catch(Exception ex){Log.Error(ex);return new ImportResult{Error="导入失败"};}
        finally{
            if(temp!=null)try{
                foreach(var path in Directory.GetFiles(temp)){
                    string name=Path.GetFileName(path);
                    if(name=="project.json"||name=="kind.txt"||name=="cover.png"||name.StartsWith("asset.",StringComparison.Ordinal))File.Delete(path);
                }
                if(Directory.GetFileSystemEntries(temp).Length==0)Directory.Delete(temp);
            }catch(IOException){}catch(UnauthorizedAccessException){}
        }
    }
    internal static int Prepare(string[] args){
        Guid token;
        if(args.Length!=2||!Guid.TryParseExact(args[1],"N",out token))return 2;
        string dir=Path.Combine(Root,".stage-"+token.ToString("N"));
        try{
            if(!Directory.Exists(dir)||(File.GetAttributes(dir)&FileAttributes.ReparsePoint)!=0)return 2;
            string file=Environment.GetEnvironmentVariable("KITE_IMPORT_FILE");
            string title=Environment.GetEnvironmentVariable("KITE_IMPORT_TITLE");
            if(String.IsNullOrWhiteSpace(file)||!Path.IsPathRooted(file)||file.StartsWith(@"\\",StringComparison.Ordinal)||!File.Exists(file))return 2;
            string ext=Path.GetExtension(file).ToLowerInvariant(),cover=Path.Combine(dir,"cover.png");
            string type;
            if(HasExtension(Movies,ext)){
                MovieCover(file,cover);type="video";
            }else if(HasExtension(Images,ext)){
                using(var raster=new Raster(file)){
                    type=raster.Animated?"animation":"image";
                    if(raster.Animated){
                        raster.Seek(raster.Length/4);
                        raster.Seek(raster.Length/2);
                        raster.Seek(raster.Length-1);
                        raster.Seek(raster.Length/3);
                    }
                    var src=raster.Pixels;
                    double scale=Math.Min(1,640.0/Math.Max(src.Width,src.Height));
                    int w=Math.Max(1,(int)Math.Round(src.Width*scale)),h=Math.Max(1,(int)Math.Round(src.Height*scale));
                    using(var thumb=new Bitmap(w,h,PixelFormat.Format32bppArgb)){
                        using(var g=Graphics.FromImage(thumb)){
                            Art.Quality(g);g.Clear(Art.C(0x242136));g.DrawImage(src,new Rectangle(0,0,w,h));
                        }
                        thumb.Save(cover,ImageFormat.Png);
                    }
                }
            }else return 2;
            var json=new JavaScriptSerializer().Serialize(new {title=title,type=type,file="asset"+ext,preview="cover.png",size=new FileInfo(file).Length});
            File.WriteAllText(Path.Combine(dir,"project.json"),json,Encoding.UTF8);
            return 0;
        }catch(Exception){return 1;}
    }
    static void MovieCover(string file,string path){
        using(var f=new Form{ShowInTaskbar=false,FormBorderStyle=FormBorderStyle.None,ClientSize=new Size(480,300)})
        using(var d=new GraphicsDevice(f.Handle,480,300,file,true))
        using(var best=new Bitmap(480,300,PixelFormat.Format32bppRgb))
        using(var canvas=Graphics.FromImage(best)){
            var sw=Stopwatch.StartNew();
            int target=0,score=-1;
            Action<Bitmap> examine=delegate(Bitmap b){
                int lit=0;
                for(int y=10;y<b.Height;y+=20)for(int x=10;x<b.Width;x+=20)
                    if(b.GetPixel(x,y).GetBrightness()>.09f)lit++;
                if(lit>score){score=lit;canvas.DrawImageUnscaled(b,0,0);}
            };
            while(sw.ElapsedMilliseconds<10000){
                Application.DoEvents();
                d.Frame(0,null,d.FrameCount==target?examine:null);
                if(d.FrameCount>target){
                    if(score>16||target>=100)break;
                    target+=20;
                }
                Thread.Sleep(8);
            }
            if(score<0)throw new InvalidDataException("视频没有画面");
            best.Save(path,ImageFormat.Png);
        }
    }
}
}
