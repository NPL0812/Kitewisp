using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Text;
using System.Threading;
using System.Windows.Forms;
namespace Kite {
// A fresh UI process and real child renderer are used for every saved selection.
// Test-WallpaperLogin.ps1 builds isolated copies of the UI and renderer.
internal static class AllWallpaperLogin {
    static readonly string Base=AppDomain.CurrentDomain.BaseDirectory;
    internal static readonly string ProjectRoot=new DirectoryInfo(Base).Parent.Parent.FullName;
    static readonly string LogFile=Path.Combine(Base,"progress.tsv");
    internal static Form Root;
    static void Check(bool ok,string reason){if(!ok)throw new InvalidOperationException(reason);}
    static void Pump(Func<bool> condition,int timeout,string why){
        var watch=Stopwatch.StartNew();
        while(!condition()){
            if(watch.ElapsedMilliseconds>timeout)throw new TimeoutException(why);
            Application.DoEvents();Thread.Sleep(15);
        }
    }
    // The renderer samples the borrowed GPU readback before it is unmapped.
    // Only the counts cross the process boundary. No screenshots are written.
    static readonly string Samples=Path.Combine(Base,"samples.txt");
    static int[] first;
    internal static void Sample(Bitmap image){
        int count=((image.Width+4)/9)*((image.Height+4)/9);
        bool initial=first==null;
        if(initial)first=new int[count];
        int i=0,lit=0,changed=0;
        for(int y=4;y<image.Height;y+=9)for(int x=4;x<image.Width;x+=9){
            Color pixel=image.GetPixel(x,y);
            if(initial)first[i]=pixel.ToArgb();
            else{
                Color old=Color.FromArgb(first[i]);
                if(pixel.R+pixel.G+pixel.B>55||old.R+old.G+old.B>55)lit++;
                if(pixel.ToArgb()!=first[i])changed++;
            }
            i++;
        }
        if(initial)return;
        first=null;
        File.WriteAllLines(Samples,new[]{image.Width+"x"+image.Height,lit.ToString(),changed.ToString()});
    }
    static bool FramePair(Wallpaper w,out int lit,out int changed,out string output){
        string log=Path.Combine(Tests.Dir,"render.txt");
        if(File.Exists(log))File.Delete(log);
        if(File.Exists(Samples))File.Delete(Samples);
        w.Verify();
        Pump(delegate{
            Check(w.Running,"renderer exited during verification");
            if(!File.Exists(log)||!File.Exists(Samples))return false;
            try{
                // The renderer still needs write access to append its end time.
                using(var input=new FileStream(log,FileMode.Open,FileAccess.Read,FileShare.ReadWrite))
                using(var reader=new StreamReader(input))return reader.ReadToEnd().Contains("Ended ");
            }
            catch(IOException){return false;}
        },10500,"capture");
        var lines=File.ReadAllLines(log);
        string path=w.Current.CachedVideo()??w.Current.Media;
        Check(lines[1].Equals("Workspace "+path,StringComparison.OrdinalIgnoreCase)||
            lines[1].Equals("Workspace "+w.Current.Media,StringComparison.OrdinalIgnoreCase),"rendered a different source");
        Check(lines[2].Contains("GPU hardware=True"),"GPU unavailable");
        var data=File.ReadAllLines(Samples);
        output=data[0];lit=int.Parse(data[1]);changed=int.Parse(data[2]);
        var size=Screen.PrimaryScreen.Bounds.Size;
        Check(output==size.Width+"x"+size.Height,"unexpected target size");
        return lit>5&&(changed>0||w.Current.Mode==Format.Still);
    }
    static void Cold(){
        string[] expected=File.ReadAllLines(Path.Combine(Base,"expected.txt"));
        var sw=Stopwatch.StartNew();
        using(var d=Desk.ForLoginTest()){
            try{
                Check(d.Prefs.UseScene&&d.Prefs.WallpaperKey==expected[0],"selection not saved");
                var w=d.Wall;
                Check(w.Current.Key==expected[0]&&w.Current.Mode.ToString()==expected[1],"wrong restored key or mode");
                Check(w.Current.Media.Equals(expected[2],StringComparison.OrdinalIgnoreCase),"wrong restored file");
                Pump(()=>w.Playing,12000,"first frame");
                var ms=sw.ElapsedMilliseconds;
                int lit=0,changed=0;string output="";
                bool ok=false;
                for(int i=0;i<4&&!ok;i++)ok=FramePair(w,out lit,out changed,out output);
                Check(ok,"dark or unchanged image");
                File.WriteAllText(Path.Combine(Base,"result.txt"),String.Join("\t",new[]{ms.ToString(),output,lit.ToString(),changed.ToString(),"PASS"}));
            }finally{d.Exit();}
        }
    }
    // Only the isolated monitor receives the simulated power change. Check
    // both child processes before the UI can observe the candidate's first frame.
    static bool RuleDuringLoad(Project original,Project target,ActionMode rule,bool disable){
        var cfg=new Preferences{UseScene=true,WallpaperKey=original.Key};
        for(int i=0;i<cfg.Rules.Values.Length;i++)cfg.Rules.Values[i]=ActionMode.Run;
        Check(cfg.Save(),"power test preferences");
        using(var d=Desk.ForLoginTest()){
            try{
                Pump(()=>d.Wall.Playing,12000,"original renderer");
                var job=d.Choose(target);
                Check(!job.IsCompleted,"waiting for first frame");
                const System.Reflection.BindingFlags flags=System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance;
                var pending=(Wallpaper)typeof(Desk).GetField("pending",flags).GetValue(d);
                var monitor=(PlaybackMonitor)typeof(Desk).GetField("monitor",flags).GetValue(d);
                var off=typeof(PlaybackMonitor).GetField("off",flags);
                d.Prefs.Rules.Values[(int)Condition.DisplayOff]=rule;
                off.SetValue(monitor,true);
                d.ChangeRules();
                bool responded=rule==ActionMode.Stop?pending.Stopping&&d.Wall.Stopping:pending.Paused&&d.Wall.Paused;
                if(disable)d.SetScene(false);
                Pump(()=>job.IsCompleted,13500,"transition while display is off");
                off.SetValue(monitor,false);
                d.ChangeRules();
                if(!disable)Pump(()=>{d.ChangeRules();return d.Wall.Playing&&!d.Wall.Paused;},12000,"display wake");
                d.Exit();
                var saved=Preferences.Load();
                bool selected=saved.WallpaperKey==(disable?cfg.WallpaperKey:target.Key)&&saved.UseScene==!disable;
                Console.WriteLine("{0} display off during load: {1}, manual off={2}, both responded={3}, saved correctly={4}",
                    responded&&selected?"PASS":"FAIL",rule,disable,responded,selected);
                return responded&&selected;
            }finally{d.Exit();}
        }
    }
    static int DuringLoad(){
        int errors=0;
        var projects=Library.Scan();
        var target=projects.Find(p=>p.Mode==Format.Video)??projects.Find(p=>p.Mode==Format.Embedded);
        var original=projects.Find(p=>p!=target&&p.Mode==Format.Scene)??projects.Find(p=>p!=target);
        if(target==null||original==null){
            Console.WriteLine("SKIP switch test: requires a video and another playable project");
            return 0;
        }
        if(!RuleDuringLoad(original,target,ActionMode.Pause,false))errors++;
        if(!RuleDuringLoad(original,target,ActionMode.Stop,false))errors++;
        if(!RuleDuringLoad(original,target,ActionMode.Stop,true))errors++;
        foreach(string action in new[]{"disable","pause","pause-resume","disable-enable","exit"}){
            var cfg=new Preferences{UseScene=true,WallpaperKey=original.Key};
            for(int i=0;i<cfg.Rules.Values.Length;i++)cfg.Rules.Values[i]=ActionMode.Run;
            Check(cfg.Save(),"temporary preferences");
            using(var d=Desk.ForLoginTest()){
                try{
                    Pump(()=>d.Wall.Playing,12000,"initial wallpaper");
                    var old=d.Wall;
                    var job=d.Choose(target);
                    Check(!job.IsCompleted,"expected an asynchronous switch");
                    if(action=="disable"||action=="disable-enable")d.SetScene(false);
                    if(action=="disable-enable")d.SetScene(true);
                    if(action=="pause"||action=="pause-resume")d.Playback();
                    if(action=="pause-resume")d.Playback();
                    if(action=="exit")d.Exit();
                    Pump(()=>job.IsCompleted,13500,"settle switch");
                    d.Exit();
                    var saved=Preferences.Load();
                    bool pause=action=="pause";
                    bool ok=pause||action=="pause-resume"
                        ? String.IsNullOrEmpty(job.Result)&&d.Wall.Playing&&d.Wall.Paused==pause&&d.Policy.ManualPause==pause&&saved.WallpaperKey==target.Key
                        : d.Wall==old&&saved.WallpaperKey==cfg.WallpaperKey&&saved.UseScene==(action!="disable");
                    Console.WriteLine("{0} {1}: saved enabled={2}, old selection={3}, paused={4}",ok?"PASS":"FAIL",action,
                        saved.UseScene,d.Wall==old,d.Wall.Paused);
                    if(!ok)errors++;
                }finally{d.Exit();}
            }
        }
        Check(!File.Exists(Path.Combine(Base,"Kite.log")),"unexpected errors during normal switch cancellation");
        var missing=new Preferences{WallpaperKey="workshop:00000000000000000000"};
        for(int i=0;i<missing.Rules.Values.Length;i++)missing.Rules.Values[i]=ActionMode.Run;
        Check(missing.Save(),"missing wallpaper fixture");
        using(var d=Desk.ForLoginTest()){
            try{
                Check(!d.Wall.Current.Supported&&!d.Wall.Running,"missing project must not start a renderer");
                Check(Preferences.Load().WallpaperKey==missing.WallpaperKey,"preserve missing selection");
                var result=d.Choose(original);
                Pump(()=>result.IsCompleted,13500,"choose replacement");
                Check(String.IsNullOrEmpty(result.Result)&&Preferences.Load().WallpaperKey==original.Key,"save explicit replacement");
                Console.WriteLine("PASS missing selection retained until the user chooses another project");
            }finally{d.Exit();}
        }
        return errors;
    }
    static int Batch(){
        var all=Library.Scan();
        if(all.Count==0){Console.WriteLine("SKIP login test: empty library");return 0;}
        Check(!File.Exists(Path.Combine(Base,"Kite.ini")),"use an empty sandbox");
        Console.WriteLine("Total="+all.Count);
        File.WriteAllText(LogFile,"Key\tKind\tTitle\tStartupMs\tOutput\tLit\tChanged\tResult\r\n",Encoding.UTF8);
        int failed=0;
        foreach(var p in all){
            string row=p.Key+"\t"+p.Kind+"\t"+p.Title.Replace('\t',' ')+"\t";
            try{
                var cfg=new Preferences{UseScene=false};
                for(int i=0;i<cfg.Rules.Values.Length;i++)cfg.Rules.Values[i]=ActionMode.Run;
                Check(cfg.Save(),"fixture");
                using(var d=Desk.ForLoginTest()){
                    try{
                        var job=d.Choose(p);
                        Pump(()=>job.IsCompleted,13500,"apply");
                        Check(String.IsNullOrEmpty(job.Result)&&d.Wall.Playing,"selection: "+job.Result);
                    }finally{d.Exit();}
                }
                var stored=Preferences.Load();
                Check(stored.UseScene&&stored.WallpaperKey==p.Key,"save on apply");
                File.WriteAllLines(Path.Combine(Base,"expected.txt"),new[]{p.Key,p.Mode.ToString(),p.Media});
                string result=Path.Combine(Base,"result.txt");
                if(File.Exists(result))File.Delete(result);
                using(var child=Process.Start(new ProcessStartInfo(Application.ExecutablePath,"--tray"){
                    UseShellExecute=false,CreateNoWindow=true,WorkingDirectory=Path.GetTempPath()
                })){
                    if(!child.WaitForExit(65000))throw new TimeoutException("cold process");
                    Check(child.ExitCode==0&&File.Exists(result),"cold start failed");
                }
                row+=File.ReadAllText(result);
            }catch(TimeoutException){throw;}
            catch(Exception ex){
                failed++;row+="\t\t\t\tFAIL "+ex.Message.Replace('\n',' ').Replace('\r',' ');
            }
            File.AppendAllText(LogFile,row+"\r\n",Encoding.UTF8);
            Console.WriteLine(row);Console.Out.Flush();
        }
        Console.WriteLine("Tested="+all.Count+" failed="+failed);
        Check(!File.Exists(Path.Combine(Base,"Kite.log")),"unexpected renderer error during login test");
        return failed;
    }
    [STAThread] static int Main(string[] args){
        Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);
        try{
            Check(new DirectoryInfo(Base).Name.StartsWith("LoginBatch-")&&File.Exists(Path.Combine(Base,"isolated.test")),"isolated run only");
            if(args.Length>0&&args[0]=="--wallpaper")return WallpaperHost.MainLoop(args,new HiddenSurface());
            using(Root=new Form{ShowInTaskbar=false,FormBorderStyle=FormBorderStyle.None,ClientSize=Screen.PrimaryScreen.Bounds.Size}){
                var hwnd=Root.Handle;
                if(args.Length>0&&args[0]=="--tray"){Cold();return 0;}
                if(args.Length>0&&args[0]=="--during-load")return DuringLoad();
                return Batch();
            }
        }catch(Exception e){Console.WriteLine(e);Log.Error(e);return 1;}
    }
}
}
