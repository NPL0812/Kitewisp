using System;
using System.IO;
using System.Drawing;
using System.Drawing.Imaging;
using System.Diagnostics;
using System.Text;
using Keys=System.Windows.Forms.Keys;

namespace Kite {
internal static class Tests {
    internal static string Dir {get{return Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"verify");}}
    internal static void Report(string label,string info){
        Directory.CreateDirectory(Dir);
        using(var p=Process.GetCurrentProcess())
            File.AppendAllText(Path.Combine(Dir,"trial.txt"),String.Format("{0:O} {1}  working={2:F2} MiB  private={3:F2} MiB\r\n{4}\r\n",DateTime.Now,label,p.WorkingSet64/1048576.0,p.PrivateMemorySize64/1048576.0,info),Encoding.UTF8);
    }
    static void Require(bool ok,string what) {if(!ok)throw new Exception("Test failed: "+what);}
    // Model the cold sign-in sequence independently of the user's real shell.
    // Some Windows 11 builds show the layered icon view before WorkerW exists.
    sealed class TestDesktop : DesktopSurface {
        internal WallpaperTarget Snapshot;
        internal int Requests;
        internal bool Immediate;
        protected override WallpaperTarget Inspect(){return Snapshot;}
        protected override void RequestBackground(IntPtr shell){
            Requests++;
            if(Immediate){Snapshot.Background=(IntPtr)32;Snapshot.Icons=(IntPtr)12;}
        }
    }
    sealed class FakeIcons : DesktopIcons {
        internal IconState State=IconState.Visible;
        internal int Requests;
        internal override IconState Read(IntPtr host){return State;}
        protected override void Change(IntPtr host,IconState expected){
            Requests++;
            State=expected==IconState.Visible?IconState.Hidden:IconState.Visible;
        }
    }
    static void CheckIconSession(){
        var icons=new FakeIcons();
        using(var desk=new Desk("--check",null,null,icons)){
            using(var layout=new Panel(desk))using(var image=new Bitmap(layout.Width,layout.Height)){
                layout.DrawToBitmap(image,new Rectangle(Point.Empty,image.Size));
                layout.TestClick(622,402);
                Require(icons.NeedsRestore&&icons.State==IconState.Hidden,"hide until exit");
            }
            Require(icons.NeedsRestore&&icons.State==IconState.Hidden,"closing layout is not exiting");
            desk.Exit();
            Require(!icons.NeedsRestore&&icons.State==IconState.Visible,"explicit exit restores");
        }
        Require(icons.Requests==2,"dispose after exit does not toggle twice");
        using(var desk=new Desk("--check",null,null,icons)){
            Require(desk.ReadIcons()==IconState.Visible,"no automatic hide on restart");
            desk.SetIconsHidden(true);
        }
        Require(icons.State==IconState.Visible&&!icons.NeedsRestore,"message loop disposal restores icons");
        icons.State=IconState.Hidden;
        using(var desk=new Desk("--check",null,null,icons)){
            desk.SetIconsHidden(true);
            Require(!icons.NeedsRestore,"never claim preexisting hide");
        }
        Require(icons.State==IconState.Hidden,"preserve preexisting hidden state");
        using(var desk=new Desk("--check",null,null,icons)){
            desk.SetIconsHidden(false);
            Require(icons.State==IconState.Visible,"temporary show");
        }
        Require(icons.State==IconState.Hidden,"restore preexisting hidden state after temporary show");
        icons.State=IconState.Visible;
        using(var desk=new Desk("--check",null,null,icons)){
            desk.SetIconsHidden(true);
            icons.State=IconState.Visible;desk.ReadIcons();
            icons.State=IconState.Hidden;desk.ReadIcons();
        }
        Require(icons.State==IconState.Hidden&&!icons.NeedsRestore,"honor later manual changes in Explorer");
        icons.State=IconState.Visible;
        icons.SetHidden(IntPtr.Zero,true);icons.State=IconState.Unknown;
        Require(!icons.Restore(IntPtr.Zero)&&icons.NeedsRestore,"avoid blind toggles while Explorer unavailable");
        icons.State=IconState.Hidden;
        Require(icons.Restore(IntPtr.Zero)&&icons.State==IconState.Visible,"retry after Explorer returns");
        File.WriteAllText(Path.Combine(Dir,"icons-session.txt"),"PASS: panel closed, explicit exit, disposal, startup hidden and visible, manual override, unavailable shell, restore exactly once.",Encoding.UTF8);
    }
    static void CheckDrawingLifetime(){
        using(var control=new System.Windows.Forms.Control()){
            control.CreateControl();
            int calls=0;
            control.BeginInvoke(new Action(delegate{calls++;}));
            WallpaperHost.PumpMessages();
            Require(calls==1,"wallpaper dispatches a posted callback");
            WallpaperHost.PumpMessages();
            Require(calls==1,"idle wallpaper does not repeat callbacks");
        }
        using(var tools=new DrawingTools()){
            var font=tools.GetFont("Segoe UI",14,false);
            Require(Object.ReferenceEquals(font,tools.GetFont("Segoe UI",14,false)),"font reuse");
            Require(!Object.ReferenceEquals(font,tools.GetFont("Segoe UI",14,true)),"bold face isolated");
            Require(Object.ReferenceEquals(tools.Brush(Color.Black),tools.Brush(Color.White)),"brush reuse");
            for(int i=0;i<DrawingTools.FontLimit*2;i++)tools.GetFont("Segoe UI",10+i,false);
            Require(tools.Count==DrawingTools.FontLimit,"font cap");
            tools.Trim(Environment.TickCount);
            Require(tools.Count==DrawingTools.FontLimit,"no early eviction");
            tools.Trim(unchecked(Environment.TickCount+DrawingTools.IdleMs+1));
            Require(tools.Count==0,"drop idle fonts");
            Require(tools.GetFont("Segoe UI",14,false).Size==14,"recreate after expiry");
        }
        using(var self=Process.GetCurrentProcess()){
            Require(Win.Running(self)&&Win.WorkingMiB(self.Handle)>0&&Win.WorkingMiB(IntPtr.Zero)>0,"native process readings");
        }
        var config=new Preferences();
        using(var view=new DockView()){
            view.Layout(config,1200,0);
            var original=view.Page;
            view.Layout(config,1200,0);
            Require(view.Page==original,"unchanged dock can reuse sprites");
            config.Links.Reverse();view.Layout(config,1200,0);
            Require(view.Page!=original,"reorder invalidates sprites");
            config.DockLabels=false;view.Layout(config,1200,0);
            Require(!view.Page.Labels,"label change invalidates sprites");
        }
    }
    static void CheckSaveQueue(){
        var prefs=new Preferences();
        int attempts=0;bool allow=true;
        string saved=null;
        var queue=new PreferenceWriter(prefs,delegate(string value){
            attempts++;
            if(!allow)return false;
            saved=value;return true;
        });
        for(int i=0;i<100;i++){
            prefs.ClockZoom=i%2==0?110:120;
            queue.Changed(i*25);queue.Tick(i*25);
        }
        Require(attempts==0&&queue.Tick(2475+PreferenceWriter.QuietMs-1)&&attempts==0,"no writes during zoom");
        Require(queue.Tick(2475+PreferenceWriter.QuietMs)&&attempts==1&&saved==prefs.Serialize(),"coalesced last edit");
        prefs.ClockZoom=100;queue.Changed(4000);
        prefs.ClockZoom=120;queue.Changed(4040);
        Require(queue.Tick(6000)&&attempts==1,"return to saved state avoids a write");
        queue.Changed(7000);
        Require(queue.Flush()&&attempts==1,"no changes on same button");
        prefs.MoonZoom=140;queue.Changed(8000);
        Require(queue.Flush(true)&&attempts==2&&saved==prefs.Serialize(),"exit during delay");
        allow=false;prefs.DockZoom=130;queue.Changed(9000);
        Require(!queue.Tick(11000)&&attempts==3,"detect write failure");
        for(int n=0;n<172800;n++)queue.Tick(11500+n*500L);
        Require(attempts==3,"no retry storm after write failure in 24 simulated hours");
        allow=true;
        Require(queue.Flush(true)&&saved==prefs.Serialize()&&attempts==4,"one final retry on exit");
        Require(queue.Flush(true)&&attempts==4,"idempotent exit");
    }
    static void CheckUpdates(){
        var p=new Preferences();
        long now=DateTime.UtcNow.Ticks;
        Require(!p.AutoCheck&&!Updates.Due(p,now),"no update network on a new installation");
        p.AutoCheck=true;
        Require(Updates.Due(p,now),"opt in to daily checks");
        p.UpdateChecked=now;
        Require(!Updates.Due(p,now+TimeSpan.TicksPerDay-1)&&Updates.Due(p,now+TimeSpan.TicksPerDay),"daily update check");
        p.AutoCheck=false;p.SkippedUpdate="1.2.3";
        Require(!Updates.Due(p,now+TimeSpan.TicksPerDay),"opt out of updates");
        string ini=Path.Combine(Dir,"update-"+Guid.NewGuid().ToString("N")+".ini");
        try{
            Require(p.Save(ini)&&Preferences.Load(ini).Serialize()==p.Serialize(),"update preferences round trip");
        }finally{if(File.Exists(ini))File.Delete(ini);}
        Require(UpdateRelease.ValidVersion("12.1.10")&&!UpdateRelease.ValidVersion("1.2.3-beta")&&
            !UpdateRelease.ValidVersion("../1.0.0")&&!UpdateRelease.ValidVersion("1.0.0.0"),"stable versions only");
        Require(UpdateFeed.Allowed(new Uri("https://release-assets.githubusercontent.com/x"))&&
            !UpdateFeed.Allowed(new Uri("http://github.com/x"))&&!UpdateFeed.Allowed(new Uri("https://github.com.example.org/x"))&&
            !UpdateFeed.Allowed(new Uri("https://github.com:444/x")),"only GitHub HTTPS redirects");
        var token=System.Threading.CancellationToken.None;
        var bytes=new byte[66001];int percent=-1;
        using(var input=new MemoryStream(bytes))
        using(var output=new MemoryStream()){
            UpdateFeed.Copy(input,output,bytes.Length,n=>percent=n,token);
            Require(output.Length==bytes.Length&&percent==100,"complete update download");
            foreach(int expected in new[]{0,bytes.Length-1,bytes.Length+1}){
                input.Position=0;bool failed=false;
                try{UpdateFeed.Copy(input,Stream.Null,expected,null,token);}catch(InvalidDataException){failed=true;}
                Require(failed,"reject oversized or short response");
            }
            input.Position=0;bool canceled=false;
            using(var stop=new System.Threading.CancellationTokenSource()){
                try{UpdateFeed.Copy(input,Stream.Null,bytes.Length,n=>stop.Cancel(),stop.Token);}
                catch(OperationCanceledException){canceled=true;}
            }
            Require(canceled&&input.Position<bytes.Length,"cancel during download");
        }
        using(var rsa=new System.Security.Cryptography.RSACryptoServiceProvider(2048)){
            rsa.PersistKeyInCsp=false;
            var text=Encoding.UTF8.GetBytes("Kitewisp/windows-x64/1\n"+Brand.Version+"\n12\n"+new string('a',64)+"\n更新内容");
            var sig=rsa.SignData(text,"SHA256");
            byte[] data=new byte[sig.Length+text.Length];
            sig.CopyTo(data,0);text.CopyTo(data,sig.Length);
            var item=UpdateRelease.Verify(data,rsa);
            Require(!item.Newer&&item.Notes=="更新内容","same version not installed");
            bool rejected=false;
            try{item.Validate(System.Windows.Forms.Application.ExecutablePath);}catch(InvalidDataException){rejected=true;}
            Require(rejected,"reject file mismatch");
            data[data.Length-1]^=1;rejected=false;
            try{UpdateRelease.Verify(data,rsa);}catch(InvalidDataException){rejected=true;}
            Require(rejected,"reject tampered manifest");
        }
    }
    static void CheckDesktopStartup(){
        var test=new TestDesktop();
        WallpaperTarget view;
        Require(!test.TryFind(0,out view)&&test.Requests==0,"logon before Explorer");
        test.Snapshot=new WallpaperTarget{Shell=(IntPtr)9,Parent=(IntPtr)9,Layered=true,Icons=(IntPtr)10};
        Require(!test.TryFind(50,out view)&&test.Requests==1,"layered icons alone are not a wallpaper host");
        Require(!test.TryFind(950,out view)&&test.Requests==1,"requests are throttled");
        for(int i=1;i<=25;i++)Require(!test.TryFind(1000*i,out view),"wait through delayed logon");
        Require(test.Requests>1&&test.Requests<11,"slow shell retry interval");
        test.Snapshot.Background=(IntPtr)30;
        Require(test.TryFind(27000,out view)&&view.Background==(IntPtr)30,"late WorkerW discovered");
        test.Snapshot.Background=IntPtr.Zero;test.Immediate=true;
        Require(test.TryFind(27100,out view)&&view.Background==(IntPtr)32&&view.Icons==(IntPtr)12,"refresh handles after split request");
        test.Snapshot=new WallpaperTarget{Shell=(IntPtr)40,Parent=(IntPtr)40,Layered=true,Icons=(IntPtr)41};
        Require(test.TryFind(27200,out view)&&view.Parent==(IntPtr)40,"Explorer replacement");
        Require(DesktopSurface.Between((IntPtr)1,(IntPtr)3,(IntPtr)5,h=>(IntPtr)(h.ToInt32()+1)),"icons above wallpaper above static background");
        Require(!DesktopSurface.Between((IntPtr)1,(IntPtr)4,(IntPtr)2,h=>(IntPtr)(h.ToInt32()+1)),"static background blocking wallpaper");
        Require(!DesktopSurface.Between((IntPtr)2,(IntPtr)1,(IntPtr)4,h=>(IntPtr)(h.ToInt32()+1)),"wallpaper blocking icons");
        Require(!DesktopSurface.Between((IntPtr)2,(IntPtr)3,(IntPtr)4,h=>h),"bounded traversal while shell changes");
        Require(!DesktopSurface.Between((IntPtr)1,(IntPtr)3,(IntPtr)4,h=>IntPtr.Zero),"missing background sibling");
        File.WriteAllText(Path.Combine(Dir,"login-regression.txt"),"PASS: no shell, icon-only desktop, delayed WorkerW (25 s simulated), bounded retries, recreated icons, replacement shell, occlusion and icon order.",Encoding.UTF8);
    }

    static void CheckRoundedEdges(Bitmap b,CardShape shape){
        var r=shape.Bounds;
        Require(b.GetPixel(r.Left-1,r.Top+r.Height/2).A==0&&b.GetPixel(r.Left,r.Top).A==0,"card margin transparent");
        Require(b.GetPixel(r.Left+r.Width/2,r.Top+r.Height/2).A==255,"opaque card body before layer opacity");
        int partial=0;
        for(int y=0;y<shape.Diameter/2;y++)for(int x=0;x<shape.Diameter/2;x++){
            int a=b.GetPixel(r.Left+x,r.Top+y).A;
            if(a>0&&a<255)partial++;
            Require(a==b.GetPixel(r.Right-1-x,r.Top+y).A&&a==b.GetPixel(r.Left+x,r.Bottom-1-y).A&&
                a==b.GetPixel(r.Right-1-x,r.Bottom-1-y).A,"four matching corner masks");
        }
        Require(partial>=shape.Diameter/2,"card has subpixel corner coverage");
    }
    static string ThemeSuffix(CardTheme theme){
        if(theme==CardTheme.Dusk)return "";
        return theme==CardTheme.Snow?"-light":"-"+theme.ToString().ToLowerInvariant();
    }
    static void CheckCardEdges(){
        var prefs=new Preferences{Meters=false};
        var time=new DateTime(2026,12,28,20,16,0);
        using(var dock=new DockView()){
            dock.Layout(prefs,1240,0);
            foreach(float scale in new[]{.7f,1f,1.125f,1.25f,1.5f,1.875f,2.25f}){
                foreach(CardTheme theme in Enum.GetValues(typeof(CardTheme))){
                    prefs.Theme=theme;
                    using(var card=Art.Widget(false,prefs,new Meter(),time,scale,-1,null)){
                        var shape=new CardShape(card.Size,scale,false);
                        CheckRoundedEdges(card,shape);
                        MoonCard.Draw(card,prefs.Palette,time,scale);
                        CheckRoundedEdges(card,shape);
                        Art.DrawWidget(card,false,prefs,new Meter(),time,scale,0,null);
                        CheckRoundedEdges(card,shape);
                    }
                    using(var item=Art.Widget(true,prefs,null,time,scale,0,dock))
                        CheckRoundedEdges(item,new CardShape(item.Size,scale,true));
                }
            }
        }
    }
    static void CheckDockMotion(DockView view,Preferences prefs){
        var p=view.Page;int key=p.First+2;
        using(var frame=new Bitmap(p.Width+24,p.Height+24,PixelFormat.Format32bppPArgb))
        using(var renderer=new DockRenderer()){
            renderer.Prepare(frame,prefs,view,1);
            CheckRoundedEdges(frame,new CardShape(frame.Size,1,true));
            using(var initial=(Bitmap)frame.Clone()){
                Require(!renderer.Active&&!renderer.Render(frame,0),"no idle animation");
                renderer.Aim(p.X(key),key,1);
                renderer.Render(frame,33);
                float rising=renderer.Level(key);
                Require(rising>.1f&&rising<1&&renderer.Level(key+1)>0&&renderer.Level(key+1)<rising&&renderer.Level(key-2)==0,"continuous dock wave");
                renderer.Render(frame,103);
                Require(renderer.Level(key)>1&&renderer.Level(key)<=1.15f,"small bounded overshoot");
                renderer.Render(frame,740);
                Require(!renderer.Active&&renderer.Level(key)==1,"spring settles at rest");
                CheckRoundedEdges(frame,new CardShape(frame.Size,1,true));
                for(int y=Art.Margin+70;y<Art.Margin+89;y+=2)
                    for(int x=22;x<frame.Width-20;x+=3)
                        Require(frame.GetPixel(x,y)==initial.GetPixel(x,y),"stationary captions");
                renderer.Aim((p.X(key)+p.X(key+1))*.5f,-1,750);
                renderer.Render(frame,1300);
                Require(renderer.Level(key)>.6f&&Math.Abs(renderer.Level(key)-renderer.Level(key+1))<.001,"smooth across click boundary");
                for(int i=0;i<60;i++){
                    double t=1310+7*i;
                    float x=(float)(p.X(key)+Math.Sin(i*.36)*p.Cell*1.9);
                    renderer.Aim(x,p.Hit(x,30),t);
                    renderer.Render(frame,t);
                }
                renderer.Focus(-1,1750);
                renderer.Render(frame,2300);
                Require(!renderer.Active&&!renderer.Render(frame,2400),"leave stops animation");
                for(int y=0;y<frame.Height;y+=3)for(int x=0;x<frame.Width;x+=3)
                    Require(frame.GetPixel(x,y)==initial.GetPixel(x,y),"no stale hover after reversal");
            }
        }
        var a=new DockSpring{Target=1};var b=a;
        a.Advance(.12);
        for(int n=0;n<12;n++)b.Advance(.01);
        Require(Math.Abs(a.Value-b.Value)<.00001,"elapsed time motion invariant");
    }
    static void CheckRestoredIcon(){
        string path=Path.Combine(Dir,"restored-"+Guid.NewGuid().ToString("N")+".ico");
        var p=new Preferences();
        p.Links.Clear();p.Links.Add(path);p.Links.Add("@explorer");
        bool created=false;
        try{
            using(var view=new DockView())
            using(var renderer=new DockRenderer()){
                view.Layout(p,1200,0);
                using(var first=new Bitmap(view.Page.Width+24,view.Page.Height+24,PixelFormat.Format32bppPArgb))
                    renderer.Prepare(first,p,view,1);
                using(var file=new FileStream(path,FileMode.CreateNew,FileAccess.Write)){
                    created=true;SystemIcons.Information.Save(file);
                }
                p.Links.RemoveAt(1);view.Layout(p,1200,0);
                using(var icon=view.ReadIcon(0))Require(icon!=null,"restored icon is readable");
                using(var output=new Bitmap(view.Page.Width+24,view.Page.Height+24,PixelFormat.Format32bppPArgb)){
                    // Same-brightness changes must invalidate the plate too.
                    foreach(var theme in new[]{CardTheme.Dusk,CardTheme.Ocean,CardTheme.Snow,CardTheme.Celadon}){
                        p.Theme=theme;renderer.Prepare(output,p,view,1);
                        using(var fresh=Art.Widget(true,p,null,DateTime.Now,1,-1,view))
                            for(int y=12;y<output.Height-12;y+=3)for(int x=12;x<output.Width-12;x+=3)
                                Require(output.GetPixel(x,y)==fresh.GetPixel(x,y),"restored icon and theme match a fresh dock");
                    }
                }
            }
        }finally{if(created)File.Delete(path);}
    }
    static void CheckDock(Desk desk){
        CheckRestoredIcon();
        var cfg=desk.Prefs;
        Require(cfg.Links.Count==5&&cfg.DockLabels,"stock icons");
        using(var view=new DockView()){
            view.Layout(cfg,1450,0);
            using(var icon=view.ReadIcon(0))Require(icon!=null&&icon.Width>=48&&icon.PixelFormat==PixelFormat.Format32bppArgb,"shell explorer straight-alpha icon");
            CheckDockMotion(view,cfg);
            foreach(CardTheme theme in Enum.GetValues(typeof(CardTheme))){
                cfg.Theme=theme;
                using(var b=Art.Widget(true,cfg,desk.Meter,DateTime.Now,1.5f,-1,view))
                    b.Save(Path.Combine(Dir,"dock"+ThemeSuffix(theme)+".png"),ImageFormat.Png);
            }
        }
        cfg.Theme=CardTheme.Dusk;
        var test=new Preferences();
        string file=Path.Combine(Dir,"dock-"+Guid.NewGuid().ToString("N")+".ini");
        try{
            var lines=new StringBuilder();
            for(int n=0;n<103;n++)lines.AppendLine("link="+Path.Combine(Dir,"示例 "+n+".lnk"));
            File.WriteAllText(file,lines.ToString(),Encoding.UTF8);
            test=Preferences.Load(file);
            Require(test.Links.Count==108,"old lists beyond six load in full");
            Require(DockItems.Append(test.Links,new[]{test.Links[9].ToUpperInvariant(),Dir,Dir})==1,"folder and deduplication");
            test.Links.RemoveAt(2);
            test.Links.Reverse();test.DockLabels=false;
            Require(test.Save(file),"save order");
            var read=Preferences.Load(file);
            Require(read.Links.Count==test.Links.Count&&!read.DockLabels,"count and label setting");
            for(int j=0;j<test.Links.Count;j++)Require(read.Links[j]==test.Links[j],"order");
            read.Links.Clear();Require(read.Save(file)&&Preferences.Load(file).Links.Count==0,"empty bar persists");
        }finally{if(File.Exists(file))File.Delete(file);}
        Require(DockDrop.NonMoving(7)==4&&DockDrop.NonMoving(3)==1&&DockDrop.NonMoving(2)==0,"drop never moves");
        foreach(int w in new[]{390,660,1080,1636,2560})
        foreach(int n in new[]{0,1,5,7,18,33,107,500})
        foreach(bool labels in new[]{true,false}){
            int seen=0;
            do{
                var page=new DockPage(n,labels,w,seen);
                Require(page.Width<=w&&page.First==seen&&page.Last>=page.First,"page bounds");
                Require(page.Hit(page.X(DockPage.Add),30)==DockPage.Add&&page.Hit(page.X(DockPage.Settings),30)==DockPage.Settings,"tool targets");
                if(page.First>0)Require(page.Hit(page.X(DockPage.Prev),30)==DockPage.Prev,"previous page");
                if(page.Last<n)Require(page.Hit(page.X(DockPage.Next),30)==DockPage.Next,"next page");
                for(int i=page.First;i<page.Last;i++)Require(page.Hit(page.X(i),30)==i,"page hit");
                seen=page.Last;
            }while(seen<n);
            Require(seen==n,"all items reachable");
        }
        var shortcuts=new string[22];
        for(int i=0;i<shortcuts.Length;i++)shortcuts[i]=Path.Combine(Dir,"picker-"+i+".lnk");
        using(var picker=new Picker(desk,shortcuts)){
            for(int i=0;i<19;i++)picker.Navigate(Keys.Right);
            Require(picker.Navigate(Keys.Space),"picker crossing page keeps focus");
            picker.Navigate(Keys.PageUp);picker.Navigate(Keys.Space);
            var chosen=new System.Collections.Generic.List<string>(picker.Chosen);
            Require(chosen.Count==2&&chosen[0]==shortcuts[0]&&chosen[1]==shortcuts[18],"keyboard selection across pages");
        }
        string[] samples={ApplicationPath(),Dir,Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),"notepad.exe"),Path.Combine(Environment.SystemDirectory,"mspaint.exe"),Path.Combine(Dir,"checks.txt")};
        using(var f=new Picker(desk,samples)){
            using(var bmp=new Bitmap(f.Width,f.Height)){
                f.Toggle(0);f.Toggle(2);
                f.DrawToBitmap(bmp,new Rectangle(Point.Empty,bmp.Size));
                bmp.Save(Path.Combine(Dir,"picker-test.png"),ImageFormat.Png);
                Require(new System.Collections.Generic.List<string>(f.Chosen).Count==2,"picker multiselect");
                f.ToggleAll();
                Require(new System.Collections.Generic.List<string>(f.Chosen).Count==samples.Length,"select all");
            }
        }
    }
    static string ApplicationPath(){return System.Windows.Forms.Application.ExecutablePath;}
    static void CheckLibrary(Desk desk){
        var projects=Library.Scan();
        var ids=new System.Collections.Generic.HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach(var item in projects){
            Require(ids.Add(item.Key),"duplicate wallpaper "+item.Key);
            Require(item.Supported&&item.Exists,"library contains only playable local items");
        }
        Require(Library.LocalFile(Dir,@"..\Kite.ini")==null,"no parent traversal");
        foreach(var item in projects){
            if(!item.Key.StartsWith("workshop:")&&!item.Imported)continue;
            var direct=Library.Resolve(item.Key);
            Require(direct.Key==item.Key&&direct.Mode==item.Mode&&direct.Media==item.Media,"direct restore "+item.Key);
            if(item.Mode==Format.Embedded){
                Require(item.VideoLength>0,"embedded video range");
                string cached=item.CachedVideo();
                Require(cached==null||new FileInfo(cached).Length==item.VideoLength,"video cache length");
            }
        }
        Require(Library.CachedSceneCount<=64,"bounded scene metadata");
        Library.TrimSceneInfo(unchecked(Environment.TickCount+100000));
        Require(Library.CachedSceneCount==0,"release idle metadata");
        var reread=Library.Scan();
        Require(reread.Count==projects.Count&&projects.TrueForAll(p=>reread.Exists(r=>r.Key==p.Key&&r.Mode==p.Mode)),"scene cache parity");
        using(var g=new Gallery(desk))using(var b=new Bitmap(g.Width,g.Height)){
            Require(g.Text==Brand.Gallery,"gallery window title");
            Require(g.Count==projects.Count,"gallery size");
            if(desk.Wall.Current.Supported)
                Require(g.Selected!=null&&g.Selected.Key==desk.Wall.Current.Key,"selected wallpaper");
            else Require((g.Selected==null)==(projects.Count==0),"gallery without a default wallpaper");
            g.DrawToBitmap(b,new Rectangle(Point.Empty,b.Size));
            b.Save(Path.Combine(Dir,"library.png"),ImageFormat.Png);
            var original=g.CoverAt(0);
            g.TestFilter(0,"");
            Require(original==g.CoverAt(0),"same item reuses its cover");
            g.ChooseArea(51);
            Require(original==null||original!=g.CoverAt(0),"refresh discards stale covers");
            if(g.Results>15){
                g.SelectPage(1);
                Require(g.Selected!=null&&g.Selected.Key!=desk.Wall.Current.Key,"next page");
                Require(g.ExtraCoverBytes<=2*1024*1024,"off-page thumbnail limit");
                var current=g.CoverAt(0);
                g.ReleaseExtraCovers();
                Require(g.ExtraCoverBytes==0&&current==g.CoverAt(0),"release off-page covers only");
                g.DrawToBitmap(b,new Rectangle(Point.Empty,b.Size));
            }
            var initial=desk.Wall;
            ((System.Windows.Forms.TextBox)g.Controls[0]).Text="__no_result_before_delayed_search_5720__";
            Require(g.Selected==null,"typing clears stale selection immediately");
            g.ChooseArea(54);
            Require(g.Selected==null&&g.Results==0&&desk.Wall==initial,"rapid apply cannot use previous results");
            g.TestFilter(1,"");Require(g.Results==projects.FindAll(p=>p.Imported).Count,"local imports");
            if(g.Results==0){
                g.DrawToBitmap(b,new Rectangle(Point.Empty,b.Size));
                b.Save(Path.Combine(Dir,"import-empty.png"),ImageFormat.Png);
            }
            if(projects.Count>0){
                g.TestFilter(0,projects[0].Id);Require(g.Results>0,"id search");
            }
            g.TestFilter(2,"");Require(g.Results==projects.FindAll(p=>p.Source=="创意工坊").Count,"workshop");
            g.TestFilter(3,"");Require(g.Results==projects.FindAll(p=>p.Mode==Format.Video||p.Mode==Format.Embedded).Count,"videos");
            g.TestFilter(4,"");Require(g.Results==projects.FindAll(p=>p.Mode==Format.Animated).Count,"animation");
            g.TestFilter(5,"");Require(g.Results==projects.FindAll(p=>p.Mode==Format.Still).Count,"still");
            g.TestFilter(6,"");Require(g.Results==projects.FindAll(p=>p.Mode==Format.Scene).Count,"scenes");
            var before=desk.Wall.Current;
            var blocked=new Project{Mode=Format.Unsupported,Note="无法播放"};
            Require(desk.Choose(blocked).Result==blocked.Note&&desk.Wall.Current==before,"unsupported preserves wallpaper");
            g.TestFilter(0,"no-match-456473723");Require(g.Results==0&&g.Selected==null,"empty query");
        }
        string path=Path.Combine(Dir,"library-"+Guid.NewGuid().ToString("N")+".ini");
        try{
            var p=new Preferences{WallpaperKey=projects.Count==0?"workshop:123456789":projects[0].Key};
            Require(p.Save(path)&&Preferences.Load(path).WallpaperKey==p.WallpaperKey,"wall key persistence");
        }finally{if(File.Exists(path))File.Delete(path);}
        File.WriteAllText(Path.Combine(Dir,"catalog-check.txt"),"Unique="+projects.Count+" playable="+projects.FindAll(p=>p.Supported).Count+"  Filters, paging, search, persistence, unsupported selection and path validation passed.",Encoding.UTF8);
    }
    static Size WindowSize(Layer layer){
        Win.Bounds rect;
        Require(Win.GetWindowRect(layer.Handle,out rect),"read widget bounds");
        return new Size(rect.right-rect.left,rect.bottom-rect.top);
    }
    static void CheckMoon(){
        var newMoon=new DateTime(2024,4,8,18,21,0,DateTimeKind.Utc);
        var full=new DateTime(2024,3,25,7,0,0,DateTimeKind.Utc);
        Require(MoonPhase.At(newMoon).Name=="新月"&&MoonPhase.At(newMoon).Fraction<.01,"new moon near solar eclipse");
        Require(MoonPhase.At(full).Name=="满月"&&MoonPhase.At(full).Fraction>.99,"full moon");
        Require(MoonPhase.At(newMoon.AddDays(7)).Name=="上弦月","waxing quarter");
        Require(MoonPhase.DateLabel(new DateTime(2024,2,10))=="农历正月初一","lunar new year");
        Require(MoonPhase.DateLabel(new DateTime(2023,3,22))=="农历闰二月初一","leap month");
        Require(MoonPhase.DateLabel(new DateTime(2150,1,1))=="今日月相","calendar fallback");
        var area=new Rectangle(-100,30,1680,960);
        var obstacle=new Rectangle(-80,65,190,320);
        var size=new Size(450,280);
        var ideal=new Point(-50,90);
        var pos=WidgetPlacement.AutoPlace(area,size,ideal,false,new[]{obstacle});
        Require(pos.Y==ideal.Y&&!obstacle.IntersectsWith(new Rectangle(pos,size))&&area.Contains(new Rectangle(pos,size)),"avoid icon columns");
        var right=WidgetPlacement.AutoPlace(area,size,new Point(1080,90),true,new[]{new Rectangle(1350,30,80,240)});
        Require(right.Y==90&&right.X+size.Width<=1350,"mirrored auto placement");
        foreach(CardTheme theme in Enum.GetValues(typeof(CardTheme))){
            using(var b=new Bitmap(534,342,PixelFormat.Format32bppPArgb)){
                MoonCard.Draw(b,CardPalette.For(theme),DateTime.Now,1.5f);
                Require(b.GetPixel(0,0).A==0&&b.GetPixel(150,130).A>200,"moon bounds");
                b.Save(Path.Combine(Dir,"moon"+ThemeSuffix(theme)+".png"),ImageFormat.Png);
            }
        }
        using(var b=new Bitmap(356,228,PixelFormat.Format32bppPArgb)){
            for(int i=0;i<31;i++)MoonCard.Draw(b,CardPalette.For(CardTheme.Dusk),newMoon.AddDays(i),1);
        }
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    static extern int GetWindowRgn(IntPtr window,IntPtr region);
    [System.Runtime.InteropServices.DllImport("gdi32.dll")]
    static extern IntPtr CreateRectRgn(int left,int top,int right,int bottom);
    [System.Runtime.InteropServices.DllImport("gdi32.dll")]
    static extern bool PtInRegion(IntPtr region,int x,int y);
    [System.Runtime.InteropServices.DllImport("gdi32.dll")]
    static extern bool DeleteObject(IntPtr obj);
    static void CheckIslandRegion(Island island,bool expanded){
        var region=CreateRectRgn(0,0,0,0);
        try{
            Require(GetWindowRgn(island.Handle,region)>0,"desktop island region");
            var size=island.Bounds.Size;
            Require(PtInRegion(region,size.Width/2,size.Height/9)&&!PtInRegion(region,0,0),"island rounded hit area");
            Require(PtInRegion(region,size.Width/2,size.Height*3/4)==expanded,"folded island leaves desktop clickable");
        }finally{DeleteObject(region);}
    }
    static void FinishMotion(Island island,bool expanded){
        var watch=Stopwatch.StartNew();
        do{
            System.Windows.Forms.Application.DoEvents();
            System.Threading.Thread.Sleep(8);
        }while(watch.ElapsedMilliseconds<420);
        Require(island.Expanded==expanded,"island animation target");
        CheckIslandRegion(island,expanded);
    }
    static void CheckIslandPixels(){
        var face=new IslandFace();
        var time=new DateTime(2026,12,28,18,9,0);
        using(var cover=Art.Logo(128)){
            face.Media.Available=face.Media.Playing=true;
            face.Media.Cover=cover;face.Media.Title=Brand.Name;
            foreach(float scale in new[]{.70f,1f,1.25f,1.5f,1.875f,2.25f}){
                var size=new Size((int)Math.Ceiling(IslandFace.Width*scale),(int)Math.Ceiling(IslandFace.Height*scale));
                using(var bitmap=new Bitmap(size.Width,size.Height,PixelFormat.Format32bppPArgb)){
                    foreach(float amount in new[]{0f,.24f,.52f,.6f,.72f,.90f,1f}){
                        face.Music=amount==.6f||amount==1;
                        face.Draw(bitmap,scale,amount,0,time);
                        Rectangle r=IslandFace.PhysicalShape(scale,amount);
                        int radius=IslandFace.Diameter(scale,amount)/2;
                        Require(bitmap.GetPixel(r.Left,r.Top).A==0&&bitmap.GetPixel(r.Left+radius,r.Top+radius).A==255,"clear corners and opaque island body");
                        int partial=0;
                        for(int y=0;y<radius;y++)
                            for(int x=0;x<radius;x++){
                                int a=bitmap.GetPixel(r.Left+x,r.Top+y).A;
                                if(a>0&&a<255)partial++;
                            }
                        Require(partial>radius/2,"antialiased island curve across DPI");
                        if(r.Left>0)for(int y=0;y<r.Bottom;y+=3)
                            Require(bitmap.GetPixel(r.Left-1,y).A==0&&bitmap.GetPixel(r.Right,y).A==0,"no spill beside island");
                        if(r.Bottom<size.Height)for(int x=0;x<size.Width;x+=3)
                            Require(bitmap.GetPixel(x,r.Bottom).A==0,"no controls below opening island");
                    }
                }
            }
            face.Media.Cover=null;
        }
        face.Media.Dispose();
    }
    static void CheckIsland(Desk desk,Panel panel){
        CheckIslandPixels();
        var timer=new FocusTimer();
        Require(!timer.Active&&timer.Seconds(20)==1500,"default 25 minutes");
        timer.Reset(5);timer.Toggle(100);
        Require(timer.Seconds(101)==300&&timer.Seconds(1100)==299,"seconds round up");
        timer.Toggle(1650);
        Require(!timer.Running&&timer.Seconds(500000)==299,"pause preserves partial second");
        timer.Toggle(500000);
        Require(!timer.Check(798449)&&timer.Check(798450)&&!timer.Check(900000),"finish once across a long gap");
        timer.Toggle(1000000);Require(timer.Running&&timer.Seconds(1000000)==300,"restart after completion");
        timer.Toggle(1300010);
        Require(timer.Check(1300250)&&timer.Finished&&!timer.Check(1300500),"last-tick pause does not consume reminder");
        float last=-1;
        for(int i=0;i<=60;i++){
            float value=IslandFace.Curve(i/60d);
            Require(value>=last&&value>=0&&value<=1,"island movement monotonic");last=value;
        }
        var s=desk.Prefs;
        using(var parent=new System.Windows.Forms.Form{ShowInTaskbar=false})
        using(var island=new Island(desk,false)){
            island.Layout(parent.Handle);
            Require(s.Island&&Win.GetParent(island.Handle)==parent.Handle&&(Win.GetWindowLong(island.Handle,-20)&8)==0,"desktop child, never topmost");
            Require(Math.Abs(island.Bounds.Left+island.Bounds.Width/2-System.Windows.Forms.Screen.PrimaryScreen.WorkingArea.Width/2-System.Windows.Forms.Screen.PrimaryScreen.WorkingArea.Left)<=1,"top center");
            CheckIslandRegion(island,false);
            panel.TestClick(622,351);island.Layout(parent.Handle);
            Require(!s.Island&&island.Handle==IntPtr.Zero&&island.Face==null&&s.Moon&&s.Clock,"island independent release");
            panel.TestClick(622,351);panel.TestClick(568,351);island.Layout(parent.Handle);
            Require(s.Island&&s.IslandZoom==110&&s.MoonZoom==100&&s.DockZoom==100&&s.ClockZoom==100,"island independent zoom");
            Win.SendMessage(island.Handle,0x20A,(IntPtr)((-120<<16)|8),IntPtr.Zero);
            Require(s.IslandZoom==100,"island wheel");
            island.Layout(parent.Handle);
            var face=island.Face;
            island.DoAction(face.Hit(174,15,false));
            FinishMotion(island,true);
            island.DoAction(face.Hit(55,135,true));
            Require(face.Timer.Minutes==5,"select duration");
            island.DoAction(face.Hit(303,80,true));
            Require(face.Timer.Running&&face.Hit(55,135,true)==IslandAction.None,"running guards duration");
            island.DoAction(face.Hit(303,80,true));
            Require(!face.Timer.Running,"pause timer");
            island.DoAction(face.Hit(245,80,true));
            Require(!face.Timer.Active,"timer reset");
            island.DoAction(face.Hit(125,24,true));
            Require(face.Music&&face.Hit(174,141,true)==IslandAction.None,"empty media controls");
            face.Media.Available=true;face.Media.Playing=true;
            face.Media.CanPrevious=face.Media.CanNext=face.Media.CanToggle=true;
            face.Media.Offset=11;face.Media.Duration=20;face.Media.Stamp=100;
            Require(face.Media.Position(3100)==14&&face.Media.Position(12345)==20,"media progress and clamp");
            Require(face.Hit(113,141,true)==IslandAction.Previous&&face.Hit(174,141,true)==IslandAction.MediaToggle&&face.Hit(235,141,true)==IslandAction.Next,"player targets");
            island.DoAction(face.Hit(316,24,true));
            FinishMotion(island,false);
            island.Tick();
            s.ResetLayout();
        }
    }

    static void CheckTransparency(Desk desk,Panel panel){
        var prefs=desk.Prefs;
        var before=prefs.Serialize();
        string file=Path.Combine(Dir,"opacity-"+Guid.NewGuid().ToString("N")+".ini");
        try{
            Require(prefs.AlphaFor(Widget.Clock)==230&&prefs.AlphaFor(Widget.Moon)==230&&prefs.AlphaFor(Widget.Dock)==250,"legacy dark opacity");
            Require(!prefs.SetTransparency(Widget.Island,75)&&prefs.AlphaFor(Widget.Island)==255,"island unaffected");
            for(int i=0;i<=100;i++){
                desk.ChangeTransparency(Widget.Clock,i,true);
                int cards=((100-Math.Min(70,i))*255+50)/100;
                int dock=((100-Math.Min(40,i))*255+50)/100;
                Require(prefs.AlphaFor(Widget.Clock,i)==cards&&prefs.AlphaFor(Widget.Moon,i)==cards,"preview keeps cards readable");
                Require(prefs.AlphaFor(Widget.Dock,i)==dock,"preview preserves shortcut visibility");
            }
            Require(before==prefs.Serialize(),"preview never changes saved preferences");
            panel.TestClick(152,400);
            Require(Math.Abs(prefs.TransparencyFor(Widget.Clock)-35)<=1&&prefs.AlphaFor(Widget.Moon)==230&&prefs.AlphaFor(Widget.Dock)==250,"clock slider is independent");
            panel.TestClick(152,464);
            Require(Math.Abs(prefs.TransparencyFor(Widget.Dock)-20)<=1,"dock uses its entire slider");
            panel.TestClick(92,432);panel.TestClick(211,464);
            Require(prefs.AlphaFor(Widget.Moon)==255&&prefs.AlphaFor(Widget.Dock)==153,"opaque moon and visible dock at maximum transparency");
            panel.TestClick(211,432);
            Require(prefs.AlphaFor(Widget.Moon)==77,"moon transparency capped at 70 percent");
            Require(prefs.Save(file),"save transparency");
            var restored=Preferences.Load(file);
            Require(restored.Serialize()==prefs.Serialize(),"independent transparency round trip");
            foreach(var theme in new[]{CardTheme.Ocean,CardTheme.Celadon,CardTheme.Snow,CardTheme.Dusk}){
                panel.TestClick(426+62*(int)theme,456);
                Require(prefs.Theme==theme&&prefs.Save(file),"choose and save card theme");
                var saved=Preferences.Load(file);
                saved.ResetLayout();
                Require(saved.Theme==theme&&saved.AlphaFor(Widget.Clock)==prefs.AlphaFor(Widget.Clock)&&
                    saved.AlphaFor(Widget.Moon)==77&&saved.AlphaFor(Widget.Dock)==153,"theme and overrides survive reload and layout reset");
            }
            restored.Theme=CardTheme.Snow;restored.ResetLayout();
            Require(restored.AlphaFor(Widget.Clock)==prefs.AlphaFor(Widget.Clock)&&restored.AlphaFor(Widget.Dock)==153,"explicit transparency independent of layout and theme");
            panel.TestClick(239,432);
            Require(prefs.AlphaFor(Widget.Moon)==230&&prefs.AlphaFor(Widget.Dock)==153,"reset one percentage only");
            panel.TestClick(213,366);
            Require(before==prefs.Serialize(),"reset all transparency without changing layout");
            File.WriteAllText(file,"card.theme=Ocean\nlight=1\n",Encoding.UTF8);
            Require(Preferences.Load(file).Theme==CardTheme.Ocean,"named theme wins over legacy flag in either order");
            File.WriteAllText(file,"light=1\ncard.theme=999\n",Encoding.UTF8);
            Require(Preferences.Load(file).Theme==CardTheme.Snow,"unknown theme uses legacy setting");
            File.WriteAllText(file,"light=0\n",Encoding.UTF8);
            Require(Preferences.Load(file).Theme==CardTheme.Dusk&&!Preferences.Load(file).AutoCheck,"legacy dark and no automatic update checks");
            File.WriteAllText(file,"clock.transparency=100\nmoon.transparency=99\ndock.transparency=100\n",Encoding.UTF8);
            var legacy=Preferences.Load(file);
            Require(legacy.TransparencyFor(Widget.Clock)==70&&legacy.TransparencyFor(Widget.Moon)==70&&legacy.TransparencyFor(Widget.Dock)==40,"old invisible widgets recover automatically");
            Require(legacy.Serialize().Contains("dock.transparency=40"),"normalize old dock settings on next save");
            File.WriteAllText(file,"light=1\nclock.transparency=-1\nmoon.transparency=101\ndock.transparency=x\n",Encoding.UTF8);
            var defaults=Preferences.Load(file);
            Require(defaults.Theme==CardTheme.Snow&&defaults.AlphaFor(Widget.Clock)==243&&defaults.AlphaFor(Widget.Moon)==243&&defaults.AlphaFor(Widget.Dock)==250,"ignore invalid values and inherit light theme");
        }finally{if(File.Exists(file))File.Delete(file);}
    }

    static void CheckScale(Desk desk,Panel panel){
        string path=Path.Combine(Dir,"scale-"+Guid.NewGuid().ToString("N")+".ini");
        try{
            File.WriteAllText(path,"zoom=90\n",Encoding.UTF8);
            var p=Preferences.Load(path);
            Require(p.ClockZoom==90&&p.DockZoom==90,"inherit old zoom");
            Require(p.Moon&&p.MoonZoom==90,"inherit old zoom for moon");
            File.WriteAllText(path,"clock.zoom=120\ndock.zoom=80\ndock=0\n",Encoding.UTF8);
            var upgrade=Preferences.Load(path);
            Require(upgrade.Moon&&upgrade.MoonZoom==120&&upgrade.ClockZoom==120&&upgrade.DockZoom==80,"upgrade uses prior clock size");
            Require(upgrade.Island&&upgrade.IslandZoom==100&&upgrade.IslandX<0,"upgrade adds centered island");
            p.AllDisplays=true;p.Island=false;p.IslandX=.2;p.IslandY=.5;p.SetZoom(Widget.Island,130);
            p.SetZoom(Widget.Dock,130);
            Require(p.ClockZoom==90&&p.DockZoom==130,"dock size independent");
            p.SetZoom(Widget.Clock,80);
            p.SetZoom(Widget.Moon,110);p.Moon=false;p.MoonX=.12;p.MoonY=.21;
            Require(p.Save(path),"save independent scales");
            var stored=Preferences.Load(path);
            Require(stored.AllDisplays,"persist mirrored wallpaper");
            Require(stored.ClockZoom==80&&stored.DockZoom==130,"read independent scales");
            Require(!stored.Moon&&stored.MoonZoom==110&&stored.MoonX==.12&&stored.MoonY==.21&&stored.Clock,"persist moon independently");
            stored.SetZoom(Widget.Dock,200);stored.SetZoom(Widget.Clock,20);
            Require(stored.ClockZoom==70&&stored.DockZoom==150,"zoom limits");
            Require(!stored.Island&&stored.IslandZoom==130&&stored.IslandX==.2&&stored.IslandY==.5,"island preferences");
            stored.ResetLayout();
            Require(!stored.Island&&stored.IslandZoom==100&&stored.IslandX<0&&stored.IslandY<0,"island reset keeps switch");
            Require(stored.ClockZoom==100&&stored.DockZoom==100&&stored.MoonZoom==100&&stored.MoonX<0&&stored.MoonY<0&&!stored.Moon,"reset layout preserves visibility");
            var prefs=desk.Prefs;
            panel.TestClick(568,266);panel.TestClick(568,266);
            Require(prefs.ClockZoom==100&&prefs.DockZoom==120,"rapid dock scaling");
            panel.TestClick(470,126);
            Require(prefs.ClockZoom==90&&prefs.DockZoom==120,"clock only");
            panel.TestClick(519,266);
            Require(prefs.ClockZoom==90&&prefs.DockZoom==100,"reset only dock");
            panel.TestClick(519,126);
            Require(prefs.ClockZoom==100&&prefs.DockZoom==100,"reset only clock");
            panel.TestClick(568,209);
            Require(prefs.ClockZoom==100&&prefs.MoonZoom==110&&prefs.DockZoom==100,"panel moon only");
            panel.TestClick(519,209);
            Require(prefs.MoonZoom==100,"reset moon");
            panel.TestClick(352,162);panel.TestClick(474,162);
            Require(!prefs.Calendar&&!prefs.Meters,"calendar and meters");
            panel.TestClick(352,162);panel.TestClick(474,162);
            panel.TestClick(352,302);Require(!prefs.DockLabels,"toggle labels");
            panel.TestClick(352,302);
            // Exercise the real wheel handler and child windows on a hidden form.
            // The check-mode Desk deliberately never refreshes Explorer's layout.
            using(var parent=new System.Windows.Forms.Form{ShowInTaskbar=false})
            using(var clock=new Layer(desk,Widget.Clock))
            using(var moon=new Layer(desk,Widget.Moon))
            using(var dock=new Layer(desk,Widget.Dock)){
                // A small desktop can shrink the entire group to fit. Test wheel
                // independence with ample space; CheckDisplays covers tight layouts.
                Action layout=delegate{
                    var plan=new WidgetLayout(prefs,new Rectangle(0,0,1920,1080),96,0);
                    clock.Layout(parent.Handle,plan);
                    dock.Layout(parent.Handle,plan);
                    moon.Layout(parent.Handle,plan);
                };
                layout();
                var startMoon=WindowSize(moon);
                panel.TestClick(622,126);layout();
                Require(!prefs.Clock&&prefs.Moon&&clock.Handle==IntPtr.Zero&&moon.Handle!=IntPtr.Zero,"clock off alone");
                panel.TestClick(622,209);layout();
                panel.TestClick(622,266);layout();
                Require(!prefs.Clock&&!prefs.Moon&&moon.Handle==IntPtr.Zero&&dock.Enabled&&dock.Handle!=IntPtr.Zero,"dock remains visible");
                panel.TestClick(622,126);layout();
                Require(prefs.Clock&&!prefs.Moon&&clock.Handle!=IntPtr.Zero,"moon off alone");
                panel.TestClick(622,209);layout();
                Require(moon.Handle!=IntPtr.Zero&&clock.Handle!=IntPtr.Zero&&dock.Handle!=IntPtr.Zero,"all widgets on");
                var startClock=WindowSize(clock);var startDock=WindowSize(dock);
                Win.SendMessage(dock.Handle,0x20A,(IntPtr)((120<<16)|8),IntPtr.Zero);
                layout();
                var enlarged=WindowSize(dock);
                Require(prefs.DockZoom==110&&prefs.ClockZoom==100&&enlarged.Height>startDock.Height&&
                        WindowSize(clock)==startClock,"Ctrl+wheel only resizes dock");
                Win.SendMessage(clock.Handle,0x20A,(IntPtr)((-120<<16)|8),IntPtr.Zero);
                layout();
                var reduced=WindowSize(clock);
                Require(prefs.ClockZoom==90&&prefs.DockZoom==110&&reduced.Width<startClock.Width&&
                        WindowSize(dock)==enlarged,"Ctrl+wheel only resizes clock");
                Win.SendMessage(moon.Handle,0x20A,(IntPtr)((120<<16)|8),IntPtr.Zero);
                layout();
                Require(prefs.MoonZoom==110&&WindowSize(moon).Width>startMoon.Width&&WindowSize(dock)==enlarged&&WindowSize(clock)==reduced,"moon wheel independent");
                File.WriteAllText(Path.Combine(Dir,"widget-scale.txt"),
                    "PASS: clock / dock\r\n100% / 100%  "+startClock+" / "+startDock+
                    "\r\n100% / 110%  "+startClock+" / "+enlarged+"\r\n90% / 110%  "+reduced+" / "+enlarged+
                    "\r\nMoon: 100% "+startMoon+" -> 110% "+WindowSize(moon)+", both toggles independent, persistent dock.",Encoding.UTF8);
                prefs.ResetLayout();
            }
        }finally{if(File.Exists(path))File.Delete(path);}
    }

    static void CheckDisplays(){
        var primary=new Rectangle(0,0,1920,1080);
        var left=new Rectangle(-1080,-400,1080,1920);
        var above=new Rectangle(0,-1440,2560,1440);
        var screens=new DisplayList();
        screens.Add(primary);screens.Add(left);screens.Add(above);screens.Add(primary);
        Require(screens.Count==3&&screens[0]==primary&&screens[1]==left&&screens[2]==above,"negative monitor positions and clone deduplication");
        screens.Scan(false);Require(screens.Count==1&&screens[0]==DisplayArea.Primary.Bounds,"primary only");
        screens.Scan(true);Require(screens.Count>=1&&screens[0]==DisplayArea.Primary.Bounds,"primary first");
        var externallyPlaced=AdaptiveForm.KeepInside(new Point(3800,2200),new Size(900,710),left);
        Require(left.Contains(new Rectangle(externallyPlaced,new Size(900,710))),"dialog returns to work area");
        var p=new Preferences{ClockZoom=120,MoonZoom=120,DockZoom=90,Meters=false,
            CardX=.981,CardY=.01,MoonX=.014,MoonY=0,BarX=.52,BarY=1};
        Require(!p.AllDisplays,"primary is the default");
        var widgets=new[]{Widget.Clock,Widget.Moon,Widget.Island,Widget.Dock};
        var sizes=new[]{new Size(1024,768),new Size(1280,720),new Size(1366,768),new Size(1920,1080),
            new Size(1080,1920),new Size(720,1280),new Size(2560,1440),new Size(3840,2160),new Size(3440,1440)};
        var original=new WidgetLayout(p,new Rectangle(0,0,2560,1440),120,0);
        string saved=p.Serialize();
        foreach(var size in sizes)foreach(uint dpi in new uint[]{96,120,144,168,192,240}){
            var work=new Rectangle(0,20,size.Width,size.Height-(int)dpi/2);
            var plan=new WidgetLayout(p,work,dpi,0);
            for(int i=0;i<widgets.Length;i++){
                var slot=plan[widgets[i]];
                Require(slot.Scale>0&&work.Contains(slot.Box),"all widgets on screen");
                for(int j=0;j<i;j++)Require(!slot.Box.IntersectsWith(plan[widgets[j]].Box),"expanded island and widgets do not overlap");
            }
        }
        var restored=new WidgetLayout(p,new Rectangle(0,0,2560,1440),120,0);
        foreach(var kind in widgets)Require(restored[kind].Box==original[kind].Box,"layout round trip");
        Require(saved==p.Serialize(),"adaptive layout never saves temporary changes");
        p.IslandZoom=p.ClockZoom=p.MoonZoom=p.DockZoom=150;
        p.CardX=p.MoonX=p.BarX=p.IslandX=.5;p.CardY=p.MoonY=p.BarY=p.IslandY=.5;
        var tiny=new Rectangle(0,0,600,420);
        var tight=new WidgetLayout(p,tiny,288,0);
        for(int i=0;i<widgets.Length;i++){
            var r=tight[widgets[i]].Box;
            Require(tiny.Contains(r),"extreme zoom fits");
            for(int j=0;j<i;j++)Require(!r.IntersectsWith(tight[widgets[j]].Box),"extreme zoom wraps");
        }
    }

    static void CheckRules(Desk desk){
        var cfg=desk.Prefs;
        var logic=desk.Policy;
        var rules=cfg.Rules;
        var screen=new Rectangle(0,0,2560,1440);
        var area=new Rectangle(0,0,2560,1380);
        Require(PlaybackMonitor.Classify(screen,area,screen,screen,false,false)==Condition.Fullscreen,"borderless fullscreen");
        Require(PlaybackMonitor.Classify(screen,area,screen,screen,true,true)==Condition.Fullscreen,"fullscreen client");
        Require(PlaybackMonitor.Classify(screen,area,new Rectangle(-8,-8,2576,1396),new Rectangle(0,40,2560,1340),true,true)==Condition.Maximized,"maximize bounds");
        Require(PlaybackMonitor.Classify(screen,area,area,area,false,false)==Condition.Maximized,"borderless working area");
        Require(PlaybackMonitor.Classify(screen,area,new Rectangle(2560,0,1920,1080),Rectangle.Empty,true,true)==Condition.Desktop,"secondary");
        Require(PlaybackMonitor.Classify(screen,area,new Rectangle(11,11,800,640),Rectangle.Empty,false,true)==Condition.Focus,"normal");
        Require(rules.Mode(Condition.Fullscreen)==ActionMode.Stop&&rules.Mode(Condition.Maximized)==ActionMode.Pause&&rules.Mode(Condition.Focus)==ActionMode.Run,"defaults");
        Require(rules.Choose(Condition.Focus,true,false)==Condition.Battery,"battery");
        Require(rules.Choose(Condition.Maximized,false,true)==Condition.DisplayOff,"sleep");
        rules.Read("playback.fullscreen","run");
        Require(rules.Mode(rules.Choose(Condition.Fullscreen,true,false))==ActionMode.Stop,"stricter power policy");
        rules.Read("playback.fullscreen","unknown");
        var b=new StringBuilder();
        rules.Write(b);
        Require(b.ToString().Contains("playback.fullscreen=run"),"save policy");
        rules.Reset();
        cfg.UseScene=true;
        logic.ManualPause=true;
        logic.Reason=Condition.Fullscreen;
        Require(logic.Desired==ActionMode.Stop,"unload over manual pause");
        logic.Reason=Condition.Desktop;
        Require(logic.Desired==ActionMode.Pause,"retain manual pause after stop");
        logic.ManualPause=false;cfg.UseScene=false;
        Require(logic.Desired==ActionMode.Stop,"manual off persists");
    }
    static byte[] SyntheticPng(int w,int h){
        using(var b=new Bitmap(w,h,PixelFormat.Format32bppArgb))
        using(var ms=new MemoryStream()){
            using(var g=Graphics.FromImage(b))g.Clear(Color.FromArgb(255,64,48,120));
            b.Save(ms,ImageFormat.Png);
            return ms.ToArray();
        }
    }
    static byte[] SyntheticTex(int format,params Tuple<int,int,byte[]>[] levels){
        using(var ms=new MemoryStream())
        using(var w=new BinaryWriter(ms,Encoding.ASCII)){
            w.Write(Encoding.ASCII.GetBytes("TEXV0005\0TEXI0001\0"));
            w.Write(format);w.Write(new byte[24]);
            w.Write(Encoding.ASCII.GetBytes("TEXB0003\0"));
            w.Write(1);w.Write(new byte[4]);w.Write(levels.Length);
            foreach(var lv in levels){
                w.Write(lv.Item1);w.Write(lv.Item2);
                w.Write(0);w.Write(format==9?lv.Item3.Length:0);w.Write(lv.Item3.Length);
                w.Write(lv.Item3);
            }
            return ms.ToArray();
        }
    }
    static void WriteSyntheticPackage(Stream file){
        var entries=new[]{
            Tuple.Create("scene.json",Encoding.UTF8.GetBytes("{\"general\":{\"bloom\":true,\"bloomstrength\":0.2,\"bloomthreshold\":0.5},\"objects\":[{\"visible\":true,\"size\":\"64 32\",\"image\":\"models/test.json\",\"effects\":[{\"visible\":true,\"file\":\"effects/foliagesway/effect.json\",\"passes\":[{\"textures\":[\"\",\"mask0\"],\"constantshadervalues\":{\"strength\":0.4,\"ratio\":0.3,\"power\":1}},{\"textures\":[\"\",\"mask1\"],\"constantshadervalues\":{\"strength\":0.3,\"ratio\":0.3,\"power\":1}},{\"textures\":[\"\",\"mask2\"],\"constantshadervalues\":{\"strength\":0.2,\"ratio\":0.3,\"power\":1}}]}]}]}")),
            Tuple.Create("models/test.json",Encoding.UTF8.GetBytes("{\"material\":\"materials/test.json\"}")),
            Tuple.Create("materials/test.json",Encoding.UTF8.GetBytes("{\"passes\":[{\"textures\":[\"base\"]}]}")),
            Tuple.Create("materials/base.tex",SyntheticTex(0,Tuple.Create(64,32,SyntheticPng(64,32)),Tuple.Create(32,16,SyntheticPng(32,16)))),
            Tuple.Create("materials/mask0.tex",SyntheticTex(9,Tuple.Create(16,16,new byte[256]))),
            Tuple.Create("materials/mask1.tex",SyntheticTex(9,Tuple.Create(16,16,new byte[256]))),
            Tuple.Create("materials/mask2.tex",SyntheticTex(9,Tuple.Create(16,16,new byte[256])))
        };
        using(var w=new BinaryWriter(file,Encoding.UTF8,true)){
            Action<string> writeName=s=>{var bytes=Encoding.UTF8.GetBytes(s);w.Write(bytes.Length);w.Write(bytes);};
            writeName("PKGV0020");w.Write(entries.Length);
            int offset=0;
            foreach(var e in entries){writeName(e.Item1);w.Write(offset);w.Write(e.Item2.Length);offset+=e.Item2.Length;}
            foreach(var e in entries)w.Write(e.Item2);
        }
    }
    static void CheckMetadata(){
        var obj=JsonFields.Parse("{\"title\":\"星空\\u0026海\",\"workshopid\":3663578058,\"values\":[true,null,{},[]],\"gain\":{\"value\":1.25e-2},\"a b\":\"月\"}");
        var values=obj.ListOf("values");
        Require(obj.Str("title")=="星空&海"&&obj.Str("a b")=="月"&&Convert.ToString(obj.Get("workshopid"))=="3663578058","project names and large IDs");
        Require(values.Length==4&&Object.Equals(values[0],true)&&values[1]==null&&values[2]!=null&&
            ((object[])values[3]).Length==0&&obj.Number("gain")==.0125f,"nested scene values");
        Require(JsonFields.Parse("{'title':'legacy'}").Str("title")=="legacy","legacy project parser fallback");
    }
    static void CheckScene(){
        CheckMetadata();
        // Never create or delete a directory in the user's wallpaper library.
        string file=Path.Combine(Dir,"scene-check-"+Guid.NewGuid().ToString("N")+".pkg");
        bool created=false;
        try{
            using(var output=new FileStream(file,FileMode.CreateNew,FileAccess.Write,FileShare.None)){
                created=true;
                WriteSyntheticPackage(output);
            }
            using(var scene=new Scene(file)){
                Require(scene.Passes.Count==3,"sway passes");
                scene.UploadMasks((ptr,w,h,row)=>Require(ptr!=IntPtr.Zero&&w==16&&h==16&&row==w*4,"masks"));
                scene.ImageLevel(1,(addr,w,h,row)=>Require(w==32&&h==16&&row>=4*w,"native image"));
                scene.Passes.RemoveAt(2);
                scene.Passes[1].Texture=null;
                scene.UploadMasks((ptr,w,h,row)=>Require(row==2*w&&System.Runtime.InteropServices.Marshal.ReadByte(ptr,0)==0&&
                    System.Runtime.InteropServices.Marshal.ReadByte(ptr,row*h-1)==255,"two-channel mask and unmasked pass"),true);
                scene.Passes.RemoveAt(1);
                scene.UploadMasks((ptr,w,h,row)=>Require(row==w,"one-channel mask"),true);
            }
        }finally{if(created)File.Delete(file);}
    }
    static void CheckMissingWallpaper(){
        var prefs=new Preferences();
        var first=Library.Resolve(prefs.WallpaperKey);
        Require(!prefs.UseScene&&prefs.WallpaperKey==""&&!first.Supported&&Desk.StartupNotice(prefs,first)==null,
            "first launch leaves the wallpaper unselected even with local projects");
        prefs.UseScene=true;prefs.WallpaperKey="workshop:00000000000000000000";
        var empty=Library.Resolve(prefs.WallpaperKey);
        Require(!empty.Supported&&!Library.Resolve("import:missing").Supported,"missing projects never substitute another wallpaper");
        using(var wall=new Wallpaper(empty)){
            var policy=new PlaybackController(prefs,wall);
            string saved=prefs.Serialize();
            policy.Apply(Condition.Desktop);policy.Apply(Condition.Fullscreen);policy.Apply(Condition.Desktop);
            Require(!wall.Running&&!policy.Faulted&&!policy.Blocked&&prefs.Serialize()==saved,"missing wallpaper preserves preferences");
            string notice=Desk.StartupNotice(prefs,empty);
            Require(notice!=null&&notice.Contains("保留原选择"),"missing wallpaper notice");
            prefs.UseScene=false;
            Require(Desk.StartupNotice(prefs,empty)==null,"no disabled startup notification");
        }
    }
    internal static void Check(){
        Directory.CreateDirectory(Dir);
        string license=AboutWindow.LicenseText();
        Require(license.Contains("GNU GENERAL PUBLIC LICENSE")&&license.Contains("END OF TERMS AND CONDITIONS"),
            "embedded GNU GPL v3 license");
        Require(System.Windows.Forms.Application.ProductVersion==Brand.Version,"product version");
        CheckScene();CheckMissingWallpaper();
        CheckUpdates();CheckDesktopStartup();CheckDisplays();CheckCardEdges();CheckMoon();CheckIconSession();CheckSaveQueue();CheckDrawingLifetime();
        var noon=new DateTime(2026,12,27,12,35,0);
        Require(Desk.ClockMinute(noon)==Desk.ClockMinute(noon.AddSeconds(59)),"no redundant clock refresh");
        Require(Desk.ClockMinute(noon)!=Desk.ClockMinute(noon.AddHours(1))&&
                Desk.ClockMinute(noon)!=Desk.ClockMinute(noon.AddDays(1)),"same minute after sleep or time zone change");
        var decoded=Scene.DecodeBlock(new byte[]{0x11,7,1,0},6);
        Require(decoded.Length==6&&decoded[5]==7,"LZ4 match");
        bool invalid=false;
        try{Scene.DecodeBlock(new byte[]{0,0,0},4);}catch(InvalidDataException){invalid=true;}
        Require(invalid,"invalid LZ4 offset");
        var repeated=new System.Collections.Generic.List<byte>{0x1f,42,1,0};
        int extra=70000-1-19;
        while(extra>=255){repeated.Add(255);extra-=255;}
        repeated.Add((byte)extra);
        var wrapped=Scene.DecodeBlock(repeated.ToArray(),70000);
        Require(wrapped[0]==42&&wrapped[65536]==42&&wrapped[69999]==42,"mask history across 64 KiB");
        bool truncated=false;
        try{Scene.DecodeBlock(new byte[]{0x20,1},2);}catch(InvalidDataException){truncated=true;}
        Require(truncated,"truncated mask");
        bool tooLong=false;
        try{Scene.DecodeBlock(new byte[]{0x11,7,1,0},5);}catch(InvalidDataException){tooLong=true;}
        Require(tooLong,"oversized mask");
        // Exercise the real shortcut format outside all Windows startup folders.
        string sandbox=Path.Combine(Dir,"login-test-"+Guid.NewGuid().ToString("N"));
        var login=new LoginStart(sandbox);
        Require(Path.GetFileName(login.LinkPath)=="Kitewisp.lnk"&&System.Windows.Forms.Application.ProductName=="Kitewisp","Kitewisp product and login shortcut");
        Require(login.Read()==LoginState.Off&&!Directory.Exists(sandbox),"startup defaults to off");
        var icons=new FakeIcons();
        using(var desk=new Desk("--check",null,login,icons)) {
            CheckRules(desk);
            var prefs=desk.Prefs;
            using(var p=new Panel(desk))using(var b=new Bitmap(p.Width,p.Height)) {
                Require(p.Text==Brand.Name,"main window title");
                p.DrawToBitmap(b,new Rectangle(Point.Empty,b.Size));
                b.Save(Path.Combine(Dir,"settings.png"),ImageFormat.Png);
                CheckTransparency(desk,p);CheckScale(desk,p);CheckIsland(desk,p);
                Require(!Directory.Exists(sandbox),"opening settings must not register");
                Require(icons.Requests==0&&desk.Options==null,"layout does not change desktop or open options");
                p.TestClick(622,402);
                Require(icons.State==IconState.Hidden&&icons.Requests==1,"layout hides icons");
                desk.SetIconsHidden(true);
                Require(icons.Requests==1,"repeated hide is idempotent");
                p.TestClick(515,33);
                Require(icons.State==IconState.Hidden&&login.Read()==LoginState.Off,"layout reset leaves icons and startup untouched");
                p.TestClick(622,402);
                Require(icons.State==IconState.Visible&&icons.Requests==2,"layout restores icons");
                icons.State=IconState.Unknown;p.Sync();
                p.DrawToBitmap(b,new Rectangle(Point.Empty,b.Size));p.TestClick(622,402);
                Require(icons.Requests==2,"cannot toggle absent Explorer");
                icons.State=IconState.Visible;p.Sync();
                p.DrawToBitmap(b,new Rectangle(Point.Empty,b.Size));
                p.TestClick(600,33);
                var window=desk.Options;
                Require(window!=null&&window.Handle!=p.Handle&&login.Read()==LoginState.Off,"gear opens separate settings form");
                Require(window.Text==Brand.Settings,"settings window title");
                p.TestClick(600,33);
                Require(desk.Options==window,"reuse existing settings form");
                using(var output=new Bitmap(window.Width,window.Height)){
                    window.DrawToBitmap(output,new Rectangle(Point.Empty,output.Size));
                    window.TestClick(422,33);
                    var updates=desk.Updates.Window;
                    Require(updates!=null&&!desk.Updates.Busy,"update entry with no check-mode network");
                    using(var preview=new Bitmap(updates.Width,updates.Height)){
                        updates.DrawToBitmap(preview,new Rectangle(Point.Empty,preview.Size));
                        preview.Save(Path.Combine(Dir,"updates.png"),ImageFormat.Png);
                        updates.TestClick(442,320);
                        Require(prefs.AutoCheck,"enable daily checks");
                        updates.TestClick(442,320);
                        Require(!prefs.AutoCheck,"disable daily checks");
                    }
                    updates.Close();
                    window.TestClick(258,33);
                    var about=desk.About;
                    Require(about!=null&&about.Text=="关于 "+Brand.Name,"settings version opens About");
                    var email=about.Controls["AuthorEmail"] as System.Windows.Forms.LinkLabel;
                    var copy=about.Controls["CopyEmail"] as System.Windows.Forms.Button;
                    Require(email!=null&&email.Text==Brand.ContactEmail&&copy!=null&&email.Right<=copy.Left,"author email and copy button");
                    desk.ShowAbout();
                    Require(desk.About==about&&desk.Options==window,"reuse About without closing settings");
                    Require(!prefs.AllDisplays&&window.TestKey(Keys.Shift|Keys.Tab)&&window.TestKey(Keys.Return)&&prefs.AllDisplays,
                        "first reverse tab reaches the last display option");
                    Require(window.TestKey(Keys.Shift|Keys.Tab)&&window.TestKey(Keys.Space)&&!prefs.AllDisplays,
                        "reverse tab to primary display");
                    window.TestClick(485,105);
                    Require(login.Read()==LoginState.On,"isolated auto start");
                    Require(new LoginStart(sandbox).Read()==LoginState.On,"re-read active shortcut");
                    for(int row=0;row<5;row++)for(int n=0;n<3;n++){
                        window.TestClick(269+78*n,233+row*43);
                        Require((int)prefs.Rules.Values[row]==n,"rule click "+row+"/"+n);
                    }
                    window.TestClick(451,529);
                    Require(prefs.AllDisplays,"mirror wallpaper toggle");
                    window.TestClick(468,189);
                    Require(prefs.AllDisplays,"performance reset preserves wallpaper scope");
                    window.TestClick(350,529);
                    Require(!prefs.AllDisplays,"restore primary wallpaper");
                    Require(prefs.Rules.Mode(Condition.Focus)==ActionMode.Run&&prefs.Rules.Mode(Condition.Maximized)==ActionMode.Pause,"reset rules");
                    Require(login.Read()==LoginState.On&&icons.Requests==2,"rule reset cannot affect startup or icons");
                    window.TestClick(485,105);
                    Require(login.Read()==LoginState.Off&&!File.Exists(login.LinkPath),"remove isolated shortcut only");
                    window.DrawToBitmap(output,new Rectangle(Point.Empty,output.Size));
                    output.Save(Path.Combine(Dir,"performance.png"),ImageFormat.Png);
                    window.TestClick(509,34);
                    Require(window.IsDisposed&&desk.Options==null&&!p.IsDisposed,"close settings leaves layout open");
                }
            }
            Directory.Delete(sandbox);
            CheckDock(desk);
            CheckLibrary(desk);
            var m=new Meter {Cpu=13,Ram=47};
            foreach(CardTheme theme in Enum.GetValues(typeof(CardTheme))){
                prefs.Theme=theme;
                using(var b=Art.Widget(false,prefs,m,DateTime.Now,1.25f,-1,null)) {
                    Require(b.GetPixel(0,0).A==0,"transparent edge");
                    Require(b.GetPixel(60,60).A>190,"card content");
                    b.Save(Path.Combine(Dir,theme==CardTheme.Snow?"light.png":"clock"+ThemeSuffix(theme)+".png"),ImageFormat.Png);
                }
            }
            for(int i=0;i<50;i++){
                prefs.Calendar=i%2==0;prefs.Meters=i%3==0;
                using(var b=Art.Widget(false,prefs,m,new DateTime(2027,1,1,23,59,0),.7f+.2f*(i%5),0,null))
                    Require(b.Width>0,"render");
            }
            File.WriteAllText(Path.Combine(Dir,"checks.txt"),
                "Passed: update settings, opt out, daily throttle, stable versions, HTTPS redirects, bounded transfer, cancellation, signed manifest and tampering.\r\n"+
                "Passed: "+Brand.Name+" "+Brand.Version+" "+Brand.License+" embedded license.\r\n"+
                "Passed: metadata reader and legacy fallback, compact mask channels, isolated test scene, first launch without auto-selection, missing wallpaper startup, disabled notices and preference retention.\r\n"+
                "Passed: Kitewisp product, main window, settings version link, About, wallpaper gallery and startup shortcut.\r\n"+
                "Passed: reuse active gallery covers, bounded off-page previews, release on idle, explicit refresh.\r\n"+
                "Passed: initial Shift+Tab selects the last control, consecutive reverse navigation with Enter and Space.\r\n"+
                "Passed: pending wallpaper search blocks stale selection, keyboard picker paging, focus timer completion at pause boundary.\r\n"+
                "Passed: independent clock, moon and dock opacity sliders, preview-only drag, single and group reset, persistence, untouched island, clock, moon and dock antialiased corners in four themes at seven scales, legacy theme migration, restored shortcut icon after removal, adaptive widget layout at 54 sizes and DPI combinations, monitor scope and reset, negative display origins, bounded reusable fonts, idle scene expiry, dock reuse, native process counters, streamed masks, debounced config writes and failure backoff, dock hover, rebound, reversal, stationary labels, idle, moon phases, lunar leap month, icon avoidance, clock and moon toggles, always-visible dock, independent scaling of four widgets, desktop island placement and clipping, animation, focus timer, media buttons and timeline, legacy zoom and individual resets, seven wallpaper filters, dock legacy import (103), ordering and label visibility after load, multi-selection and deduplication, page hit tests up to 500 items at five widths, both icon layouts, non-moving drops, isolated login shortcut, reset independence, power priority, separate settings window, gear and layout, temporary icons and restoration on exit, 15 rule choices, local scene, masks, alpha, 50 redraws.\r\n",Encoding.UTF8);
        }
    }
}
}
