using System.Threading;
using System;
using System.IO;
using System.Diagnostics;
using System.Text;
using System.Collections.Generic;
using System.Globalization;

namespace Kite {
internal enum Widget { Clock, Moon, Dock, Island }
internal sealed class Preferences {
    static readonly string FileName=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"Kite.ini");
    internal bool Clock=true, Calendar=true, Meters=true, Moon=true, Lock, UseScene;
    internal bool AutoCheck;
    internal long UpdateChecked;
    internal string SkippedUpdate="";
    internal CardTheme Theme;
    internal CardPalette Palette {get{return CardPalette.For(Theme);}}
    // Older versions and local benchmarks use the two-state light flag.
    internal bool Light {
        get{return Palette.Light;}
        set{Theme=value?CardTheme.Snow:CardTheme.Dusk;}
    }
    internal readonly PlaybackRules Rules=new PlaybackRules();
    internal bool Island=true,AllDisplays;
    internal double IslandX=-1,IslandY=-1;
    internal int ClockZoom=100,MoonZoom=100,DockZoom=100,IslandZoom=100;
    // An absent value follows the original theme. A manual setting survives
    // theme changes until that component is reset.
    int? clockTransparency,moonTransparency,dockTransparency;
    // Keep the launch targets more prominent than the two information cards.
    internal static int MaxTransparency(Widget widget){
        return widget==Widget.Dock?40:widget==Widget.Island?0:70;
    }
    internal static int ClampTransparency(Widget widget,int value){
        return Math.Max(0,Math.Min(MaxTransparency(widget),value));
    }
    int? CustomTransparency(Widget widget){
        switch(widget){
            case Widget.Clock:return clockTransparency;
            case Widget.Moon:return moonTransparency;
            case Widget.Dock:return dockTransparency;
            default:return null;
        }
    }
    internal byte AlphaFor(Widget widget,int? preview=null){
        if(widget==Widget.Island)return 255;
        int? value=preview??CustomTransparency(widget);
        if(!value.HasValue)return widget==Widget.Dock?(byte)250:Palette.Alpha;
        return (byte)(((100-ClampTransparency(widget,value.Value))*255+50)/100);
    }
    internal int TransparencyFor(Widget widget){
        return ((255-AlphaFor(widget))*100+127)/255;
    }
    internal bool SetTransparency(Widget widget,int? value){
        if(value.HasValue)value=ClampTransparency(widget,value.Value);
        if(CustomTransparency(widget)==value)return false;
        switch(widget){
            case Widget.Clock:clockTransparency=value;break;
            case Widget.Moon:moonTransparency=value;break;
            case Widget.Dock:dockTransparency=value;break;
            default:return false;
        }
        return true;
    }
    internal int ZoomFor(Widget widget){
        return widget==Widget.Island?IslandZoom:widget==Widget.Dock?DockZoom:widget==Widget.Moon?MoonZoom:ClockZoom;
    }
    internal void SetZoom(Widget widget,int percent){
        int zoom=Math.Max(70,Math.Min(150,percent));
        if(widget==Widget.Island)IslandZoom=zoom;else if(widget==Widget.Dock)DockZoom=zoom;else if(widget==Widget.Moon)MoonZoom=zoom;else ClockZoom=zoom;
    }
    internal double CardX=-1,CardY=-1,MoonX=-1,MoonY=-1,BarX=-1,BarY=-1;
    internal bool DockLabels=true;
    internal string WallpaperKey="";
    internal readonly List<string> Links=new List<string>(DockItems.Defaults);
    internal void ResetLayout(){ CardX=CardY=MoonX=MoonY=BarX=BarY=IslandX=IslandY=-1; ClockZoom=MoonZoom=DockZoom=IslandZoom=100; Lock=false; }
    internal static Preferences Load(string file=null) {
        Preferences s=new Preferences();
        if(file==null)file=FileName;
        if(!File.Exists(file)) return s;
        var entries=new List<string>();
        CardTheme? theme=null;
        int oldZoom=100,clockZoom=0,dockZoom=0,moonZoom=0;
        try {
            foreach(string row in File.ReadAllLines(file)){
                int i=row.IndexOf('='); if(i<1)continue;
                string k=row.Substring(0,i),v=row.Substring(i+1);
                bool on=v=="1";
                if(k.StartsWith("playback.",StringComparison.Ordinal)){s.Rules.Read(k,v);continue;}
                switch(k){
                    case "updates.auto":s.AutoCheck=on;break;
                    case "updates.skip":if(UpdateRelease.ValidVersion(v))s.SkippedUpdate=v;break;
                    case "updates.checked":
                        long stamp;
                        if(long.TryParse(v,NumberStyles.None,CultureInfo.InvariantCulture,out stamp))s.UpdateChecked=stamp;
                        break;
                    case "clock":s.Clock=on;break;
                    case "week":s.Calendar=on;break;
                    case "meters":s.Meters=on;break;
                    case "moon":s.Moon=on;break;
                    case "island":s.Island=on;break;
                    case "wallpaper.all":s.AllDisplays=on;break;
                    case "islandX":s.IslandX=Fraction(v);break;
                    case "islandY":s.IslandY=Fraction(v);break;
                    case "lock":s.Lock=on;break;
                    case "light":s.Light=on;break;
                    case "card.theme":theme=CardPalette.Parse(v);break;
                    case "scene":s.UseScene=on;break;
                    case "wallpaper.key":if(v.Length>0)s.WallpaperKey=v;break;
                    case "clock.transparency":case "moon.transparency":case "dock.transparency":
                        int percent;
                        if(int.TryParse(v,NumberStyles.None,CultureInfo.InvariantCulture,out percent)&&percent<=100)
                            s.SetTransparency(k=="clock.transparency"?Widget.Clock:k=="moon.transparency"?Widget.Moon:Widget.Dock,percent);
                        break;
                    case "zoom":case "clock.zoom":case "moon.zoom":case "dock.zoom":case "island.zoom":
                        int z;
                        if(int.TryParse(v,out z)&&z>=70&&z<=150){
                            if(k=="zoom")oldZoom=z;
                            else if(k=="dock.zoom")dockZoom=z;
                            else if(k=="moon.zoom")moonZoom=z;
                            else if(k=="island.zoom")s.IslandZoom=z;
                            else clockZoom=z;
                        }
                        break;
                    case "moonX":s.MoonX=Fraction(v);break;
                    case "moonY":s.MoonY=Fraction(v);break;
                    case "cardX":s.CardX=Fraction(v);break;
                    case "cardY":s.CardY=Fraction(v);break;
                    case "barX":s.BarX=Fraction(v);break;
                    case "barY":s.BarY=Fraction(v);break;
                    case "dock.labels":s.DockLabels=on;break;
                    case "dock.layout":if(v=="2")s.Links.Clear();break;
                    case "link":case "dock.item":entries.Add(v);break;
                }
            }
        } catch(Exception e){Log.Error(e);}
        if(theme.HasValue)s.Theme=theme.Value;
        s.ClockZoom=clockZoom==0?oldZoom:clockZoom;
        s.MoonZoom=moonZoom==0?s.ClockZoom:moonZoom;
        s.DockZoom=dockZoom==0?oldZoom:dockZoom;
        DockItems.Append(s.Links,entries);
        return s;
    }
    static double Fraction(string v) {
        double x;
        return Double.TryParse(v,NumberStyles.Float,CultureInfo.InvariantCulture,out x)&&x>=0&&x<=1?x:-1;
    }
    internal string Serialize(){
        var b=new StringBuilder();
        b.AppendFormat("clock={0}\nweek={1}\nmeters={2}\ndock={3}\nlock={4}\nlight={5}\nscene={6}\nclock.zoom={7}\ndock.zoom={8}\n",
            Clock?1:0,Calendar?1:0,Meters?1:0,1,Lock?1:0,Light?1:0,UseScene?1:0,ClockZoom,DockZoom);
        b.AppendLine("card.theme="+Theme);
        b.AppendFormat(CultureInfo.InvariantCulture,"cardX={0}\ncardY={1}\nbarX={2}\nbarY={3}\n",CardX,CardY,BarX,BarY);
        b.AppendFormat(CultureInfo.InvariantCulture,"moon={0}\nmoon.zoom={1}\nmoonX={2}\nmoonY={3}\n",Moon?1:0,MoonZoom,MoonX,MoonY);
        b.AppendFormat(CultureInfo.InvariantCulture,"island={0}\nisland.zoom={1}\nislandX={2}\nislandY={3}\n",Island?1:0,IslandZoom,IslandX,IslandY);
        Rules.Write(b);
        b.AppendLine("updates.auto="+(AutoCheck?"1":"0"));
        if(UpdateChecked>0)b.AppendLine("updates.checked="+UpdateChecked.ToString(CultureInfo.InvariantCulture));
        if(SkippedUpdate.Length>0)b.AppendLine("updates.skip="+SkippedUpdate);
        b.AppendLine("wallpaper.key="+WallpaperKey);
        b.AppendLine("wallpaper.all="+(AllDisplays?"1":"0"));
        if(clockTransparency.HasValue)b.Append("clock.transparency=").AppendLine(clockTransparency.Value.ToString(CultureInfo.InvariantCulture));
        if(moonTransparency.HasValue)b.Append("moon.transparency=").AppendLine(moonTransparency.Value.ToString(CultureInfo.InvariantCulture));
        if(dockTransparency.HasValue)b.Append("dock.transparency=").AppendLine(dockTransparency.Value.ToString(CultureInfo.InvariantCulture));
        b.AppendLine("dock.layout=2").AppendLine("dock.labels="+(DockLabels?"1":"0"));
        foreach(string link in Links) b.AppendLine("dock.item="+link);
        return b.ToString();
    }
    internal bool Save(string path=null){return Store(Serialize(),path);}
    internal static bool Store(string content,string path=null){
        if(path==null)path=FileName;
        string temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
        bool owned=false;
        try{
            using(var file=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None)){
                owned=true;
                using(var output=new StreamWriter(file,Encoding.UTF8))output.Write(content);
            }
            if(File.Exists(path))File.Replace(temp,path,null);
            else File.Move(temp,path);
            owned=false;
            return true;
        }catch(Exception ex){Log.Error(ex);return false;}
        finally{if(owned)try{File.Delete(temp);}catch(IOException){}catch(UnauthorizedAccessException){}}
    }
}

internal sealed class Wallpaper : IDisposable {
    internal readonly Project Current;
    internal Wallpaper(Project current){Current=current;}
    internal string Folder {get{return Current.Folder;}}
    internal bool Stopping {get;private set;}
    internal int RendererId {get{return Running?renderer.Id:0;}}
    EventWaitHandle stop,ready,pause,capture,waiting,all,partial,wake;
    bool mirrored;
    Process renderer;
    internal bool Running {get{return Win.Running(renderer);}}
    internal bool Playing {get{return Running&&ready.WaitOne(0);}}
    internal bool WaitingForDesktop {get{return Running&&waiting.WaitOne(0);}}
    internal bool MissingDisplay {get{return mirrored&&Playing&&partial.WaitOne(0);}}
    internal bool Paused {get{return Running&&pause.WaitOne(0);}}
    internal double Megabytes {
        get{
            try{if(Running)return Win.WorkingMiB(renderer.Handle);}
            catch(InvalidOperationException){}
            return 0;
        }
    }
    internal void Start(bool paused,bool allDisplays=false){
        string session=@"Local\KiteScene."+Guid.NewGuid().ToString("N");
        if(Running)return;
        if(!Current.Exists)throw new FileNotFoundException("壁纸文件已移动或未下载完成。请刷新壁纸库并重新选择。");
        Stop();
        stop=new EventWaitHandle(false,EventResetMode.ManualReset,session+".stop");
        ready=new EventWaitHandle(false,EventResetMode.ManualReset,session+".ready");
        pause=new EventWaitHandle(paused,EventResetMode.ManualReset,session+".pause");
        capture=new EventWaitHandle(false,EventResetMode.AutoReset,session+".capture");
        waiting=new EventWaitHandle(false,EventResetMode.ManualReset,session+".waiting");
        all=new EventWaitHandle(allDisplays,EventResetMode.ManualReset,session+".all");
        partial=new EventWaitHandle(false,EventResetMode.ManualReset,session+".partial");
        wake=new EventWaitHandle(false,EventResetMode.AutoReset,session+".wake");
        mirrored=allDisplays;
        using(var current=Process.GetCurrentProcess()){
            var info=new ProcessStartInfo(current.MainModule.FileName,"--wallpaper "+current.Id+" "+session){
                UseShellExecute=false,CreateNoWindow=true,WorkingDirectory=AppDomain.CurrentDomain.BaseDirectory
            };
            string cached=Current.CachedVideo();
            info.EnvironmentVariables["KITE_WALL_FILE"]=cached??Current.Media;
            info.EnvironmentVariables["KITE_WALL_TYPE"]=(cached==null?Current.Mode:Format.Video).ToString();
            renderer=Process.Start(info);
        }
    }
    internal bool CheckExit(){
        if(renderer==null||Running)return false;
        bool unexpected=!Stopping;
        Stop();
        return unexpected;
    }
    internal void RequestStop(){
        if(renderer==null||Stopping)return;
        Stopping=true;
        stop.Set();
    }
    internal void SetPaused(bool state){
        if(!Running||Stopping||Paused==state)return;
        if(state)pause.Set();else pause.Reset();
        wake.Set();
    }
    internal void SetDisplays(bool value){
        if(all==null||mirrored==value)return;
        if(value)all.Set();else all.Reset();
        mirrored=value;wake.Set();
    }
    internal void Verify(){if(Playing&&!Paused&&!Stopping){capture.Set();wake.Set();}}
    internal void Stop(){
        if(stop!=null)stop.Set();
        if(renderer!=null){
            if(Running)renderer.WaitForExit(1800);
            renderer.Dispose();renderer=null;
        }
        foreach(var handle in new[]{ready,stop,pause,capture,waiting,all,partial,wake})if(handle!=null)handle.Dispose();
        ready=stop=pause=capture=waiting=all=partial=wake=null;
        Stopping=false;
    }
    public void Dispose(){Stop();}
}
}
