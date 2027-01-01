using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using Microsoft.Win32;
using Map=System.Collections.Generic.Dictionary<string,object>;

namespace Kite {
internal static class JsonFields {
    internal static Map Parse(string content) {
        if(content.Length>4194304)throw new InvalidDataException("项目说明过大。");
        // The framework JSON reader avoids initializing the ASP.NET serializer
        // and its application configuration in both the UI and the renderer.
        // Older packages may use non-standard JSON accepted by the old reader.
        try{
            var limits=new System.Xml.XmlDictionaryReaderQuotas{MaxDepth=80,MaxStringContentLength=4194304,
                MaxArrayLength=4194304,MaxNameTableCharCount=4194304};
            using(var reader=System.Runtime.Serialization.Json.JsonReaderWriterFactory.CreateJsonReader(
                Encoding.UTF8.GetBytes(content),limits)){
                reader.MoveToContent();
                var result=Read(reader) as Map;
                if(result==null||reader.MoveToContent()!=System.Xml.XmlNodeType.None)throw new InvalidDataException("缺少有效的项目说明。");
                return result;
            }
        }catch(System.Xml.XmlException){return Legacy(content);}
         catch(FormatException){return Legacy(content);}
         catch(OverflowException){return Legacy(content);}
         catch(System.Runtime.Serialization.SerializationException){return Legacy(content);}
    }
    static Map Legacy(string content){
        // No type resolver. Only plain JSON metadata, never HTML or scene scripts.
        var parser=new JavaScriptSerializer{MaxJsonLength=4194304,RecursionLimit=80};
        var result=parser.DeserializeObject(content) as Map;
        if(result==null)throw new InvalidDataException("缺少有效的项目说明。");
        return result;
    }
    static object Read(System.Xml.XmlDictionaryReader reader){
        string type=reader.GetAttribute("type");
        if(type=="object"||type=="array"){
            bool empty=reader.IsEmptyElement;
            var map=type=="object"?new Map():null;
            var items=map==null?new List<object>():null;
            reader.ReadStartElement();
            if(!empty){
                while(reader.MoveToContent()==System.Xml.XmlNodeType.Element){
                    if(map==null)items.Add(Read(reader));
                    else{
                        string key=reader.GetAttribute("item")??reader.LocalName;
                        map[key]=Read(reader);
                    }
                }
                reader.ReadEndElement();
            }
            return map!=null?(object)map:items.ToArray();
        }
        string value=reader.ReadElementContentAsString();
        if(type=="null")return null;
        if(type=="boolean")return value=="true";
        if(type=="number"){
            long integer;
            if(long.TryParse(value,System.Globalization.NumberStyles.Integer,System.Globalization.CultureInfo.InvariantCulture,out integer))return integer;
            return System.Xml.XmlConvert.ToDouble(value);
        }
        return value;
    }
    internal static object Get(this Map obj,string key) {
        object v; return obj!=null&&obj.TryGetValue(key,out v)?v:null;
    }
    internal static string Str(this Map obj,string key){return obj.Get(key) as string??"";}
    internal static Map Sub(this Map obj,string key){return obj.Get(key) as Map;}
    internal static object[] ListOf(this Map obj,string key){return obj.Get(key) as object[]??new object[0];}
    internal static string At(this object[] list,int i){return i<list.Length?(list[i] as string??""):"";}
    internal static float Number(this Map obj,string key,float fallback=0) {
        object value=obj.Get(key);
        if(value is Map)value=((Map)value).Get("value");
        if(value==null||value is bool)return fallback;
        float result;
        return float.TryParse(Convert.ToString(value,System.Globalization.CultureInfo.InvariantCulture),System.Globalization.NumberStyles.Float,
            System.Globalization.CultureInfo.InvariantCulture,out result)&&Math.Abs(result)<100000?result:fallback;
    }
    internal static bool IsVisible(this Map obj) {
        object value=obj.Get("visible");
        if(value is Map)value=((Map)value).Get("value");
        return !(value is bool)||((bool)value);
    }
}

internal enum Format { Unsupported,Scene,Video,Embedded,Still,Animated }
internal sealed class Project {
    internal string Key,Title,Source,Folder,Media,Preview,Kind,Note;
    internal Format Mode;
    internal long VideoLength;
    // Existing compatible cache files still work. A miss normally plays
    // from the package; only a codec that rejects the stream needs a copy.
    internal string CachedVideo(){
        if(Mode!=Format.Embedded||VideoLength<=0)return null;
        try{
            var file=new FileInfo(Scene.VideoPath(Media,VideoLength));
            if(file.Exists&&file.Length==VideoLength)return file.FullName;
        }catch(IOException){}catch(UnauthorizedAccessException){}
        return null;
    }
    internal bool Supported {get{return Mode!=Format.Unsupported;}}
    internal bool Exists {get{return Supported&&File.Exists(Media);}}
    internal bool Imported {get{return Key.StartsWith("import:",StringComparison.Ordinal);}}
    internal string Badge {get{return Kind;}}
    string searchText;
    internal string SearchText {
        get{
            if(searchText==null)searchText=Title+" "+Id+" "+Kind+" "+Source;
            return searchText;
        }
    }
    internal string Id {get{return Imported?Path.GetExtension(Media).TrimStart('.').ToUpperInvariant():Path.GetFileName(Folder);}}
    internal static Project Empty(){
        return new Project{Key="",Title="选择一张壁纸",Kind="图片与视频",Source="本地导入",
            Mode=Format.Unsupported,Note="打开壁纸库选择或导入文件。"};
    }
    internal Bitmap Thumbnail(int width,int height){
        if(String.IsNullOrEmpty(Preview)||!File.Exists(Preview))return null;
        Bitmap b=null;
        try{
            using(var stream=new FileStream(Preview,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete)){
                if(stream.Length>48*1024*1024)return null;
                // Avoid handing a multi-frame GIF to GDI+ for a static thumbnail.
                // Retain the color tables and first image, terminate the GIF there.
                using(var first=GifPreview(stream))
                using(var header=Image.FromStream((Stream)first??stream,false,false)){
                    if(header.Width>16384||header.Height>16384||(long)header.Width*header.Height>64000000)return null;
                    // Check dimensions before full decode. Let GDI+ read JPEG
                    // data directly: its managed stream adapter allocates a
                    // fresh byte array for every block requested by the codec.
                    bool jpeg=first==null&&header.RawFormat.Guid==System.Drawing.Imaging.ImageFormat.Jpeg.Guid;
                    using(var native=jpeg?Image.FromFile(Preview,false):null){
                        var img=native??header;
                        // Keep one bounded, detached frame. Do not retain GIF decoders.
                        b=new Bitmap(width,height);
                        using(var g=Graphics.FromImage(b)){
                            float scale=Math.Max((float)width/img.Width,(float)height/img.Height);
                            float w=width/scale,h=height/scale;
                            g.InterpolationMode=InterpolationMode.HighQualityBicubic;
                            using(var edge=new System.Drawing.Imaging.ImageAttributes()){
                                edge.SetWrapMode(WrapMode.TileFlipXY);
                                g.DrawImage(img,new Rectangle(0,0,width,height),(img.Width-w)/2,(img.Height-h)*.22f,w,h,GraphicsUnit.Pixel,edge);
                            }
                        }
                        return b;
                    }
                }
            }
        }catch(Exception){if(b!=null)b.Dispose();return null;}
    }
    static MemoryStream GifPreview(FileStream stream){
        int magic=stream.ReadByte();stream.Position=0;
        if(magic!='G'||stream.Length<13)return null;
        using(var reader=new BinaryReader(stream,Encoding.ASCII,true)){
            var header=reader.ReadBytes(13);
            if(header[1]!='I'||header[2]!='F'){stream.Position=0;return null;}
            int packed=header[10];
            if((packed&128)!=0)stream.Position+=6<<(packed&7);
            while(stream.Position<stream.Length){
                int block=reader.ReadByte();
                if(block==0x21)reader.ReadByte(); // extension label
                else if(block==0x2c){
                    stream.Position+=8;
                    packed=reader.ReadByte();
                    if((packed&128)!=0)stream.Position+=6<<(packed&7);
                    reader.ReadByte(); // LZW minimum code size
                }else break;
                int count;
                while((count=reader.ReadByte())!=0)stream.Position+=count;
                if(block==0x2c){
                    int n=(int)stream.Position;
                    if(n>=stream.Length||n>4*1024*1024)break;
                    stream.Position=0;
                    byte[] bytes=new byte[n+1];
                    int pos=0;
                    while(pos<n){
                        int got=stream.Read(bytes,pos,n-pos);
                        if(got==0)throw new EndOfStreamException();
                        pos+=got;
                    }
                    bytes[n]=0x3b;
                    return new MemoryStream(bytes,false);
                }
            }
        }
        stream.Position=0;return null;
    }
}

internal static class Library {
    internal static readonly string LocalRoot=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"Wallpapers");
    static bool WorkshopId(string id){return Regex.IsMatch(id,@"\A[0-9]{1,20}\z");}
    // Only retain the classification of an unchanged package, never its
    // streams, texture data or JSON graph. Refresh always rechecks from disk.
    sealed class SceneInfo {
        internal long Bytes,Modified,Video;
        internal Format Mode;
        internal string Kind,Note;
    }
    const int SceneCapacity=64;
    static int lastUse;
    static readonly Dictionary<string,SceneInfo> scenes=new Dictionary<string,SceneInfo>(StringComparer.OrdinalIgnoreCase);
    internal static void ClearSceneInfo(){lock(scenes)scenes.Clear();}
    internal static void TrimSceneInfo(int now){
        lock(scenes)if(scenes.Count>0&&unchecked((uint)(now-lastUse))>=90000)scenes.Clear();
    }
    internal static int CachedSceneCount {get{lock(scenes)return scenes.Count;}}
    static void DescribeScene(Project p){
        var file=new FileInfo(p.Media);
        long bytes=file.Length,stamp=file.LastWriteTimeUtc.Ticks;
        SceneInfo info;
        lock(scenes){lastUse=Environment.TickCount;scenes.TryGetValue(p.Media,out info);}
        if(info==null||info.Bytes!=bytes||info.Modified!=stamp){
            info=new SceneInfo{Bytes=bytes,Modified=stamp};
            try{
                using(var scene=new Scene(p.Media)){
                    info.Video=scene.VideoLength;
                    if(info.Video>0){
                        info.Mode=Format.Embedded;info.Kind="视频主层";
                        info.Note="播放内嵌视频，省略音乐、文字和音频频谱。";
                    }else{
                        info.Mode=Format.Scene;info.Kind=scene.Simplified?"简化场景":"动态场景";
                        info.Note=scene.Simplified?"保留主图与动态效果，省略脚本、文字及部分原版特效。":"直接渲染场景中的动态效果。";
                    }
                }
            }catch(InvalidDataException ex){info.Mode=Format.Unsupported;info.Note=ex.Message;}
            lock(scenes){
                if(scenes.Count>=SceneCapacity)scenes.Clear();
                scenes[p.Media]=info;
            }
        }
        p.Mode=info.Mode;p.Kind=info.Kind;p.Note=info.Note;p.VideoLength=info.Video;
    }
    internal static string LocalFile(string folder,string relative){
        if(String.IsNullOrWhiteSpace(relative)||Path.IsPathRooted(relative)||relative.IndexOf(':')>=0)return null;
        var root=Path.GetFullPath(folder).TrimEnd('\\')+"\\";
        var path=Path.GetFullPath(Path.Combine(root,relative));
        return path.StartsWith(root,StringComparison.OrdinalIgnoreCase)&&File.Exists(path)?path:null;
    }
    static IEnumerable<string> Folders(string path){
        try{return Directory.Exists(path)?Directory.GetDirectories(path):new string[0];}
        catch(UnauthorizedAccessException){return new string[0];}catch(IOException){return new string[0];}
    }
    static HashSet<string> SteamLibraries() {
        var paths=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        string install=null;
        try{using(var k=Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam"))if(k!=null)install=k.GetValue("SteamPath") as string;}catch(Exception){}
        if(!String.IsNullOrEmpty(install))paths.Add(install.Replace('/','\\'));
        paths.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),"Steam"));
        foreach(string root in new List<string>(paths)){
            var file=Path.Combine(root,@"steamapps\libraryfolders.vdf");
            if(!File.Exists(file))continue;
            try{
                foreach(Match m in Regex.Matches(File.ReadAllText(file),@"""path""\s*""([^""]+)""")){
                    string path=m.Groups[1].Value.Replace(@"\\",@"\");
                    if(Path.IsPathRooted(path)&&!path.StartsWith(@"\\"))paths.Add(path);
                }
            }catch(IOException){}catch(UnauthorizedAccessException){}
        }
        return paths;
    }
    internal static List<Project> Scan(){
        var table=new Dictionary<string,Project>(StringComparer.OrdinalIgnoreCase);
        // Prefer a locally retained workshop copy over a second Steam listing.
        Collect(table,LocalRoot,"local","本地");
        foreach(string root in SteamLibraries()) {
            var apps=Path.Combine(root,"steamapps");
            var engine=Path.Combine(apps,@"common\wallpaper_engine\projects");
            Collect(table,Path.Combine(apps,@"workshop\content\431960"),"workshop","创意工坊");
            Collect(table,Path.Combine(engine,"myprojects"),"personal","我的项目");
            Collect(table,Path.Combine(engine,"defaultprojects"),"default","内置");
        }
        Collect(table,MediaImport.Root,"import","本地导入");
        var result=new List<Project>(table.Values);

        result.Sort(delegate(Project a,Project b){
            int x=Group(a),y=Group(b);
            if(x!=y)return x-y;
            if(a.Imported&&b.Imported)return StringComparer.CurrentCultureIgnoreCase.Compare(a.Title,b.Title);
            return StringComparer.OrdinalIgnoreCase.Compare(b.Key,a.Key);
        });
        return result;
    }
    static int Group(Project p){return p.Imported?0:p.Source=="内置"?2:1;}
    // Imported wallpapers can be reopened at sign-in without reading Steam.
    internal static Project ImportedProject(string id){
        if(!Regex.IsMatch(id,@"\A[0-9a-f]{64}\z"))return null;
        var table=new Dictionary<string,Project>();
        Collect(table,MediaImport.Root,"import","本地导入",id);
        Project item;
        return table.TryGetValue("import:"+id,out item)?item:null;
    }
    static void Collect(Dictionary<string,Project> table,string baseDir,string prefix,string label,string single=null){
        foreach(var folder in single==null?Folders(baseDir):new[]{Path.Combine(baseDir,single)}){
            string id=Path.GetFileName(folder);
            if(id.StartsWith(".",StringComparison.Ordinal))continue;
            if(prefix=="import"&&!Regex.IsMatch(id,@"\A[0-9a-f]{64}\z"))continue;
            if(prefix=="local"&&id.Equals("Imports",StringComparison.OrdinalIgnoreCase))continue;
            string key=prefix+":"+id;
            if(table.ContainsKey(key))continue;
            string file=Path.Combine(folder,"project.json");
            bool bare=!File.Exists(file);
            if(bare&&(prefix!="local"||!File.Exists(Path.Combine(folder,"scene.pkg"))))continue;
            var p=new Project{Folder=folder,Source=label,Key=key,Title=id,Note="项目格式暂不支持。",Kind="其他"};
            try{
                if(!bare&&new FileInfo(file).Length>4194304)throw new InvalidDataException("项目说明过大。");
                var meta=bare?new Map():JsonFields.Parse(File.ReadAllText(file,Encoding.UTF8));
                if(prefix=="local"&&WorkshopId(id)&&(bare||Convert.ToString(meta.Get("workshopid"))==id)){
                    key=p.Key="workshop:"+id;
                    if(table.ContainsKey(key))continue;
                    p.Source="创意工坊";
                }
                var title=meta.Str("title").Trim();
                if(title.Length>0)p.Title=Regex.Replace(title,@"\s+"," ");
                p.Preview=LocalFile(folder,meta.Str("preview"))??LocalFile(folder,"preview.jpg")??LocalFile(folder,"preview.gif");
                string type=meta.Str("type").ToLowerInvariant();
                string source=meta.Str("file");
                var media=LocalFile(folder,source);
                string ext=Path.GetExtension(source).ToLowerInvariant();
                if(prefix=="import"){
                    long size;
                    if(source!="asset"+ext||media==null||p.Preview==null||meta.Str("preview")!="cover.png"||
                       !long.TryParse(Convert.ToString(meta.Get("size")),out size)||size<=0||new FileInfo(media).Length!=size||
                       new FileInfo(p.Preview).Length==0)continue;
                    if(type=="video"){if(!MediaImport.HasExtension(MediaImport.Movies,ext))continue;}
                    else if((type!="image"&&type!="animation")||!MediaImport.HasExtension(MediaImport.Images,ext))continue;
                }
                if(type=="web"||ext==".html"||ext==".htm"){
                    p.Kind="网页";p.Note="网页壁纸需要浏览器及页面脚本，"+Brand.Name+" 不执行网页代码。";
                }else if(type=="video"||ext==".mp4"){
                    p.Kind="视频";
                    if(media==null)p.Note="未找到视频文件，可能尚未下载完成。";
                    else if(!MediaImport.HasExtension(MediaImport.Movies,ext))p.Note="当前视频播放器不支持 "+ext+" 格式。";
                    else{p.Media=media;p.Mode=Format.Video;p.Note="本地视频 · 静音循环播放";}
                }else if(type=="image"||type=="animation"||MediaImport.HasExtension(MediaImport.Images,ext)){
                    if(media!=null&&MediaImport.HasExtension(MediaImport.Images,ext)){
                        bool motion=type=="animation";
                        if(prefix!="import")using(var raster=new Raster(media))motion=raster.Animated;
                        p.Kind=motion?"动图":"图片";
                        p.Mode=motion?Format.Animated:Format.Still;p.Media=media;
                        p.Note=motion?"按原始帧间隔循环播放":"本地静态图片";
                        if(p.Preview==null)p.Preview=media;
                    }
                }else if(type=="scene"||ext==".json"||File.Exists(Path.Combine(folder,"scene.pkg"))){
                    p.Kind="场景";
                    p.Media=LocalFile(folder,"scene.pkg");
                    if(p.Media==null){
                        p.Note=media==null?"场景资源尚未下载完整。":"独立场景文件依赖原引擎的材质、模型或粒子资源。";
                    }else DescribeScene(p);
                }else if(type=="application"||ext==".exe")p.Note="这是外部应用，"+Brand.Name+" 不会启动它。";
            }catch(InvalidDataException e){p.Note=e.Message;}
             catch(Exception){p.Note="无法读取项目说明或场景文件。";}
            if(p.Exists)table.Add(key,p);
        }
    }
    internal static Project Resolve(string key){
        // First launch never scans Steam or picks a wallpaper on the user's behalf.
        if(String.IsNullOrEmpty(key))return Project.Empty();
        if(key.StartsWith("import:",StringComparison.Ordinal))
            return ImportedProject(key.Substring(7))??Project.Empty();
        if(key.StartsWith("workshop:",StringComparison.Ordinal)){
            string id=key.Substring(9);
            if(!WorkshopId(id))return Project.Empty();
            var found=new Dictionary<string,Project>();
            Collect(found,LocalRoot,"local","本地",id);
            Project item;
            if(found.TryGetValue(key,out item))return item;
            foreach(var root in SteamLibraries()){
                Collect(found,Path.Combine(root,@"steamapps\workshop\content\431960"),"workshop","创意工坊",id);
                if(found.TryGetValue(key,out item))return item;
            }
            return Project.Empty();
        }
        var all=Scan();
        var selected=all.Find(p=>p.Key==key);
        // Older builds may have saved an identified local copy under local:<id>.
        if(selected==null&&key.StartsWith("local:",StringComparison.Ordinal)&&WorkshopId(key.Substring(6)))
            selected=all.Find(p=>p.Key=="workshop:"+key.Substring(6)&&Path.GetDirectoryName(p.Folder)==LocalRoot);
        return selected??Project.Empty();
    }
}
}
