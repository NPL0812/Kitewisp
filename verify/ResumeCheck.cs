using System;
using System.Drawing;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Windows.Forms;
namespace Kite {
// Nothing is attached to Explorer. Only the child renderer uses this test host.
internal sealed class HiddenSurface:DesktopSurface {
    readonly Form root=new Form{ShowInTaskbar=false,FormBorderStyle=FormBorderStyle.None,ClientSize=Screen.PrimaryScreen.Bounds.Size};
    protected override WallpaperTarget Inspect(){
        return new WallpaperTarget{Shell=root.Handle,Parent=root.Handle,Background=root.Handle};
    }
    internal override bool Place(WallpaperTarget t,IntPtr hwnd,Rectangle screen,bool force){
        return Win.GetParent(hwnd)==root.Handle;
    }
}
internal static class ResumeCheck {
    static void Expect(bool ok,string reason){if(!ok)throw new InvalidOperationException(reason);}
    static void Until(Func<bool> done,string why){
        var timer=Stopwatch.StartNew();
        while(!done()){
            if(timer.ElapsedMilliseconds>11000)throw new TimeoutException(why);
            Thread.Sleep(20);
        }
    }
    static void Test(Project p){
        var cfg=new Preferences{UseScene=true,WallpaperKey=p.Key};
        using(var w=new Wallpaper(p)){
            var rules=new PlaybackController(cfg,w);
            rules.Apply(Condition.Desktop);Until(()=>w.Playing,"startup");
            int old=w.RendererId;
            rules.Apply(Condition.Maximized);Thread.Sleep(260);
            Expect(w.Paused&&w.RendererId==old,"automatic pause");
            rules.Apply(Condition.Desktop);Thread.Sleep(260);
            Expect(w.Playing&&!w.Paused&&w.RendererId==old,"resume");
            var sw=Stopwatch.StartNew();rules.Apply(Condition.Fullscreen);
            Until(()=>!w.Running,"fullscreen stop");long ms=sw.ElapsedMilliseconds;
            rules.Apply(Condition.Fullscreen);
            Expect(!w.Running&&w.Megabytes==0&&cfg.UseScene,"release");
            rules.ManualPause=true;rules.Apply(Condition.Desktop);
            Until(()=>w.Playing,"restore after stop");
            Expect(w.RendererId!=old&&w.Paused,"manual pause restored");
            rules.ManualPause=false;rules.Apply(Condition.Desktop);
            Thread.Sleep(400);
            Expect(w.Playing&&!w.Paused,"manual resume");
            cfg.UseScene=false;rules.Apply(Condition.Desktop);Until(()=>!w.Running,"manual off");
            rules.Apply(Condition.Desktop);Expect(!w.Running,"off persists");
            Console.WriteLine("{0} {1} PASS: maximize, resume, fullscreen release {2} ms, restore, manual pause and off",p.Mode,p.Id,ms);
        }
    }
    [STAThread] static int Main(string[] args){
        try{
            Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);
            if(args.Length>0&&args[0]=="--wallpaper")return WallpaperHost.MainLoop(args,new HiddenSurface());
            Expect(new DirectoryInfo(AppDomain.CurrentDomain.BaseDirectory).Name.StartsWith("ImportCase-"),"isolated test required");
            var projects=Library.Scan();
            foreach(var p in projects)if(p.Imported&&(p.Mode==Format.Animated||p.Mode==Format.Video||p.Id=="JPG"))Test(p);
            var embed=projects.Find(p=>p.Mode==Format.Embedded);
            if(embed==null)Console.WriteLine("SKIP embedded video: no matching project");
            else{Test(embed);Expect(embed.CachedVideo()!=null,"embedded cache created");}
            var scene=projects.Find(p=>p.Mode==Format.Scene);
            if(scene==null)Console.WriteLine("SKIP scene: no matching project");
            else Test(scene);
            return 0;
        }catch(Exception ex){Console.WriteLine(ex);return 1;}
    }
}
}
