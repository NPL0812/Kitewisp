using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Timer=System.Windows.Forms.Timer;

namespace Kite {
internal sealed class Desk : ApplicationContext {
    internal readonly Preferences Prefs;
    internal Wallpaper Wall {get;private set;}
    Wallpaper pending;
    bool pausePending,deferPending;
    internal bool Switching {get{return pending!=null&&!pending.Stopping;}}
    internal bool SceneActive {get{return (pending!=null&&(!pending.Stopping||deferPending))||(Prefs.UseScene&&Wall.Current.Supported);}}
    sealed class MenuHost : NativeWindow,IDisposable {
        ContextMenuStrip active;
        internal void Show(ContextMenuStrip target,Point screen){
            if(Handle==IntPtr.Zero)CreateHandle(new CreateParams{Caption=Brand.Prefix+"菜单",Style=unchecked((int)0x80000000),ExStyle=0x80});
            active=target;
            Win.SetForegroundWindow(Handle);
            target.Show(screen);
        }
        protected override void WndProc(ref Message m){
            if(active!=null&&active.Visible&&
               ((m.Msg==0x06&&((int)m.WParam.ToInt64()&0xFFFF)==0)||
                (m.Msg==0x1C&&m.WParam==IntPtr.Zero)||
                (m.Msg==0x100&&(int)m.WParam.ToInt64()==0x1B)))active.Close();
            base.WndProc(ref m);
        }
        public void Dispose(){
            active=null;
            if(Handle!=IntPtr.Zero){if(Win.IsWindow(Handle))DestroyHandle();else ReleaseHandle();}
        }
    }
    readonly MenuHost menuHost=new MenuHost();
    Gallery gallery;
    internal readonly PlaybackController Policy;
    internal readonly LoginStart Login;
    readonly PlaybackMonitor monitor;
    readonly bool checking;
    readonly PreferenceWriter saves;
    readonly Stopwatch elapsed=Stopwatch.StartNew();
    bool halfTick;
    internal readonly Meter Meter=new Meter();
    internal readonly Icon Logo=Art.Icon();
    bool choosing;
    readonly Layer clock,moon,bar;
    readonly Island island;
    internal Rectangle IslandBounds {get{return island.Bounds;}}
    internal void FocusDone(){
        if(!closed)tray.ShowBalloonTip(4000,Brand.Prefix+"专注完成","这一段专注结束了，休息一下吧。",ToolTipIcon.None);
    }
    internal Rectangle ClockBounds {get{return clock.Bounds;}}
    internal Rectangle DockBounds {get{return bar.Bounds;}}
    internal void RepositionMoon(){
        if(!checking&&Prefs.Moon&&Prefs.MoonX<0)RefreshLayout();
    }
    readonly Timer heartbeat=new Timer {Interval=1000};
    readonly NotifyIcon tray=new NotifyIcon();
    EventWaitHandle verifyRequest,exitRequest,settingsRequest,libraryRequest;
    readonly bool trial;
    readonly EventWaitHandle showRequest;
    Panel panel;
    internal readonly Updates Updates;
    internal AboutWindow About {get;private set;}
    internal SettingsWindow Options {get;private set;}
    readonly DesktopIcons desktopIcons;
    IconState lastIcons;
    ContextMenuStrip menu;
    Rectangle work;
    Point shellOrigin;
    IntPtr host;
    uint dpi;
    int ticks;
    long lastMinute;
    internal static long ClockMinute(DateTime time){return time.Ticks/TimeSpan.TicksPerMinute;}
    bool closed;
    internal Desk(string mode,EventWaitHandle signal,LoginStart testLogin=null,DesktopIcons testIcons=null) {
        trial=mode=="--trial";
        checking=mode=="--check";
        Login=(checking||trial)?testLogin:new LoginStart();
        desktopIcons=checking?testIcons:trial?null:new DesktopIcons();
        showRequest=signal;
        Prefs=(trial||mode=="--check")?new Preferences():Preferences.Load();
        Updates=new Updates(this,checking||trial);
        Wall=new Wallpaper(Library.Resolve(Prefs.WallpaperKey));
        Policy=new PlaybackController(Prefs,Wall);
        clock=new Layer(this,Widget.Clock);moon=new Layer(this,Widget.Moon);bar=new Layer(this,Widget.Dock);
        island=new Island(this,!checking&&!trial);
        Meter.Read();
        if(checking)return;
        if(!trial){
            heartbeat.Interval=500;
            saves=new PreferenceWriter(Prefs);
            monitor=new PlaybackMonitor();
            monitor.SessionEnding+=OnSessionEnding;
            settingsRequest=new EventWaitHandle(false,EventResetMode.AutoReset,Brand.Ipc+"Performance");
            libraryRequest=new EventWaitHandle(false,EventResetMode.AutoReset,Brand.Ipc+"Library");
            verifyRequest=new EventWaitHandle(false,EventResetMode.AutoReset,Brand.Ipc+"Verify");
            exitRequest=new EventWaitHandle(false,EventResetMode.AutoReset,Brand.Ipc+"Exit");
        }
        tray.Icon=Logo;tray.Text=Brand.Prefix+"单击打开主界面";
        tray.MouseClick+=delegate(object sender,MouseEventArgs e) {
            if(e.Button==MouseButtons.Right) Menu(-1);
            else if(e.Button==MouseButtons.Left) ShowPanel();
        };
        tray.Visible=true;
        RefreshLayout();
        lastIcons=ReadIcons();
        heartbeat.Tick+=Tick;
        heartbeat.Start();
        if(trial) {
            Tests.Report("start",State());
        }else{
            RefreshPlayback();
            var notice=StartupNotice(Prefs,Wall.Current);
            if(notice!=null)Info(notice);
            if(mode=="--library")ShowLibrary();
            else if(mode=="--performance") ShowSettings();
            else if(mode!="--tray") ShowPanel();
        }
    }
    internal static string StartupNotice(Preferences prefs,Project current){
        if(!prefs.UseScene||String.IsNullOrEmpty(prefs.WallpaperKey)||current.Supported)return null;
        return "上次的壁纸已不可用。已保留原选择，可在壁纸库中重新选择或导入。";
    }
    string State() {
        return String.Format("desktop={0} area={1} dpi={2}\r\nclock {3}\r\ndock  {4}\r\nmoon  {5}\r\nwallpaper {6}",host,work,dpi,clock.Describe(),bar.Describe(),moon.Describe(),Policy.Status);
    }
    void Tick(object sender,EventArgs e) {
        if(exitRequest!=null&&exitRequest.WaitOne(0)){Exit();return;}
        if(!trial){
            if(!saves.Tick(elapsed.ElapsedMilliseconds))SaveWarning();
            if(libraryRequest.WaitOne(0))ShowLibrary();
            if(settingsRequest.WaitOne(0))ShowSettings();
            island.Tick();
            RefreshPlayback();
            halfTick=!halfTick;
            if(halfTick)return;
        }
        ticks++;
        if(verifyRequest!=null&&verifyRequest.WaitOne(0)){
            Wall.Verify();
            try{
                Directory.CreateDirectory(Tests.Dir);
                using(var sheet=new Panel(this))
                using(var bmp=new Bitmap(sheet.Width,sheet.Height)){
                    sheet.DrawToBitmap(bmp,new Rectangle(Point.Empty,bmp.Size));
                    bmp.Save(Path.Combine(Tests.Dir,"panel-live.png"),System.Drawing.Imaging.ImageFormat.Png);
                }
                using(var settings=new SettingsWindow(this))
                using(var output=new Bitmap(settings.Width,settings.Height)){
                    settings.DrawToBitmap(output,new Rectangle(Point.Empty,output.Size));
                    output.Save(Path.Combine(Tests.Dir,"performance-live.png"),System.Drawing.Imaging.ImageFormat.Png);
                }
            }catch(Exception ex){Log.Error(ex);}
        }
        if(showRequest!=null&&showRequest.WaitOne(0))ShowPanel();
        // Explorer may finish populating desktop icons after the first layout.
        if(ticks==10&&!trial&&host!=IntPtr.Zero&&Win.IsWindow(host))RepositionMoon();
        if(!trial&&ticks%60==0)Updates.Tick();
        if(ticks%15==0){
            int now=Environment.TickCount;
            Art.Trim(now);Library.TrimSceneInfo(now);
        }
        if(ticks%3==0) {
            if(!trial)SyncIcons(ReadIcons());
            var display=DisplayArea.Primary;
            Point origin=Point.Empty;
            if(host==IntPtr.Zero||!Win.IsWindow(host)||host!=Win.DesktopParent()||!Win.ScreenToClient(host,ref origin)||
                origin!=shellOrigin||display.Dpi!=dpi||display.Work!=work||
                (Prefs.Clock&&!Win.IsWindow(clock.Handle))||!Win.IsWindow(bar.Handle)||(Prefs.Moon&&!Win.IsWindow(moon.Handle))||
                (Prefs.Island&&!Win.IsWindow(island.Handle)))RefreshLayout();
            else if(Prefs.Clock&&Prefs.Meters){
                int cpu=Meter.Cpu,ram=Meter.Ram;
                Meter.Read();
                if(cpu!=Meter.Cpu||ram!=Meter.Ram)clock.Paint();
            }
        }
        // The minutes field alone is unchanged after a one-hour sleep or a
        // timezone change. Include the date and hour when deciding to repaint.
        long minute=ClockMinute(DateTime.Now);
        if(minute!=lastMinute){
            if(minute/30!=lastMinute/30)moon.Paint();
            lastMinute=minute;clock.Paint();
        }
        if(trial) {
            if(ticks==3) {
                using(var sheet=new Panel(this))
                using(var bmp=new Bitmap(sheet.Width,sheet.Height)){
                    sheet.DrawToBitmap(bmp,new Rectangle(Point.Empty,bmp.Size));
                    bmp.Save(Path.Combine(Tests.Dir,"panel-live.png"),System.Drawing.Imaging.ImageFormat.Png);
                    Tests.Report("panel",State());
                    sheet.TestClick(622,126);
                    sheet.TestClick(622,209);
                    if(Prefs.Clock||Prefs.Moon||clock.Handle!=IntPtr.Zero||moon.Handle!=IntPtr.Zero||bar.Handle==IntPtr.Zero)throw new Exception("hide failed");
                    sheet.TestClick(622,126);
                    sheet.TestClick(622,209);
                    sheet.TestClick(567,266);
                    sheet.TestClick(490,456);
                    if(!Prefs.Clock||!Prefs.Moon||Prefs.Theme!=CardTheme.Snow||Prefs.DockZoom!=110||Prefs.ClockZoom!=100)throw new Exception("toggle failed");
                    Tests.Report("dock only",State());
                    sheet.TestClick(470,126);
                    sheet.TestClick(567,209);
                    if(Prefs.DockZoom!=110||Prefs.ClockZoom!=90||Prefs.MoonZoom!=110)throw new Exception("independent scale failed");
                    Tests.Report("clock and moon independent",State());
                    Tests.Report("panel hit targets",State());
                    sheet.TestClick(519,126);
                    if(Prefs.ClockZoom!=100||Prefs.DockZoom!=110||Prefs.MoonZoom!=110)throw new Exception("single reset failed");
                    sheet.TestClick(517,33);
                    if(Prefs.Theme!=CardTheme.Snow||Prefs.ClockZoom!=100||Prefs.DockZoom!=100||Prefs.MoonZoom!=100)throw new Exception("reset failed");
                }
            }
            if(ticks==8){Prefs.Theme=CardTheme.Snow;Prefs.ClockZoom=80;RefreshLayout();Tests.Report("resize",State());}
            if(ticks==10){Prefs.Theme=CardTheme.Dusk;Prefs.ClockZoom=100;RefreshLayout();}
            if(ticks>=15){Tests.Report("done",State());Exit();}
        }
    }
    void RefreshLayout(){
        host=Win.DesktopParent();
        var display=DisplayArea.Primary;
        if(host==IntPtr.Zero||display.Work.Width<100||display.Work.Height<100){
            clock.Dispose();moon.Dispose();bar.Dispose();island.Layout(IntPtr.Zero);return;
        }
        shellOrigin=Point.Empty;
        Win.ScreenToClient(host,ref shellOrigin);
        dpi=display.Dpi;work=display.Work;
        var icons=Prefs.Moon&&(Prefs.MoonX<0||Prefs.MoonY<0)?WidgetPlacement.Icons(host):null;
        Arrange(host,new WidgetLayout(Prefs,work,dpi,bar.RevealIndex,icons));
        lastMinute=ClockMinute(DateTime.Now);
    }
    internal void Arrange(IntPtr parent,WidgetLayout plan){
        clock.Layout(parent,plan);bar.Layout(parent,plan);island.Layout(parent,plan);moon.Layout(parent,plan);
    }
    internal void Reflow(){if(!checking)RefreshLayout();}
    internal void UpdateLayout(){Reflow();Persist();if(panel!=null)panel.Invalidate();}
    internal void ResizeComponent(Widget widget,int percent){
        int old=Prefs.ZoomFor(widget);
        Prefs.SetZoom(widget,percent);
        if(old==Prefs.ZoomFor(widget))return;
        UpdateLayout();
    }
    internal void ChangeTransparency(Widget widget,int? value,bool preview=false){
        if(closed||widget==Widget.Island)return;
        bool changed=!preview&&Prefs.SetTransparency(widget,value);
        var target=widget==Widget.Dock?bar:widget==Widget.Moon?moon:clock;
        target.ApplyTransparency(preview?value:null);
        if(changed)Persist();
    }
    void SaveWarning(){Info("设置保存失败，请检查磁盘空间和 "+Brand.Name+" 所在文件夹的写入权限。");}
    internal void Persist(){
        if(saves!=null&&!closed)saves.Changed(elapsed.ElapsedMilliseconds);
    }
    void OnSessionEnding(){
        RestoreIcons();
        if(saves!=null)saves.Flush(true);
    }
    internal IconState ReadIcons(){return desktopIcons==null?IconState.Unknown:desktopIcons.Observe(host);}
    void RestoreIcons(){
        if(desktopIcons==null||!desktopIcons.NeedsRestore)return;
        try{
            // Explorer may have recreated the desktop after sign-in or resume.
            var current=checking?host:Win.DesktopParent();
            if(!desktopIcons.Restore(current))
                Log.Error(new InvalidOperationException("退出时无法恢复桌面图标，可在 Windows 桌面右键的「查看」菜单中恢复。"));
        }catch(Exception ex){Log.Error(ex);}
    }
    void SyncIcons(IconState current){
        if(current==lastIcons)return;
        lastIcons=current;
        if(current!=IconState.Unknown)RepositionMoon();
        if(panel!=null)panel.Sync();
    }
    internal void SetIconsHidden(bool hide){
        if(desktopIcons==null||closed)return;
        IconState actual=desktopIcons.SetHidden(host,hide);
        SyncIcons(actual);
        if(!checking&&(actual==IconState.Unknown||(actual==IconState.Hidden)!=hide))
            Info("桌面图标状态未能更新。请稍后重试，或在桌面右键菜单的「查看」中切换「显示桌面图标」。");
    }
    internal void ShowPanel() {
        if(closed)return;
        if(panel==null||panel.IsDisposed){
            panel=new Panel(this);
            panel.FormClosed+=delegate{panel=null;};
            panel.Show();
        }else{panel.WindowState=FormWindowState.Normal;panel.Show();panel.BringToFront();}
        panel.Activate();
    }
    internal void ShowSettings(){
        if(closed||trial)return;
        if(Options!=null&&!Options.IsDisposed){
            if(!checking){Options.WindowState=FormWindowState.Normal;Options.Activate();}
            return;
        }
        var window=new SettingsWindow(this);
        Options=window;
        window.FormClosed+=delegate{if(Options==window)Options=null;};
        if(checking)return;
        if(panel!=null&&panel.Visible)window.Show(panel);else window.Show();
        window.Activate();
    }
    internal void ShowLibrary(){
        if(closed||trial||checking)return;
        if(gallery!=null&&!gallery.IsDisposed){
            gallery.WindowState=FormWindowState.Normal;
            gallery.Show();gallery.BringToFront();gallery.Activate();
            return;
        }
        gallery=new Gallery(this);
        gallery.FormClosed+=delegate{gallery=null;};
        gallery.Show();
        gallery.Activate();
    }
    internal void RefreshUpdateBadge(){
        if(panel!=null&&!panel.IsDisposed)panel.Invalidate();
        if(Options!=null&&!Options.IsDisposed)Options.Invalidate();
    }
    internal void StartUpdate(UpdateStage stage){
        if(closed||checking||trial||pending!=null||choosing||(gallery!=null&&gallery.Busy))
            throw new InvalidDataException("请先完成当前操作，再更新程序。");
        if(!saves.Flush(true))throw new InvalidDataException("无法保存设置，已取消更新。");
        stage.Begin(ReadIcons()==IconState.Hidden);
    }
    internal void ShowAbout(){
        if(closed)return;
        if(About==null||About.IsDisposed){
            About=new AboutWindow(Logo,Updates.Open);
            About.FormClosed+=delegate{About=null;};
        }
        if(checking)return;
        About.WindowState=FormWindowState.Normal;
        About.Show();About.Activate();
    }
    string SaveSelection(string key){
        Prefs.WallpaperKey=key;
        Persist();
        return saves.Flush()?null:"壁纸选择未能保存，请检查磁盘空间和目录写入权限。";
    }
    internal async Task<string> Choose(Project item){
        if(!item.Supported)return item.Note;
        if(!item.Exists)return "未找到原文件，请刷新壁纸库。";
        if(pending!=null)return "正在切换壁纸，请稍候。";
        if(closed||checking||trial)return "当前处于测试模式。";
        var next=new Wallpaper(item);
        pending=next;pausePending=deferPending=false;
        if(panel!=null)panel.Sync();
        try{
            var mode=Prefs.Rules.Mode(monitor.Read(Prefs.Rules,Prefs.AllDisplays));
            if(mode!=ActionMode.Stop){
                next.Start(mode==ActionMode.Pause,Prefs.AllDisplays);
                var wait=Stopwatch.StartNew();
                while(true){
                    // The tray and main window remain usable while we wait.
                    // A cancellation wins even if the first frame is now ready.
                    if(closed||pending!=next)return "";
                    if(next.Stopping){
                        // Automatic release defers playback of the new choice.
                        // Manual shutdown cancels that choice instead.
                        if(deferPending)break;
                        return "已取消切换，保留原来的壁纸选择。";
                    }
                    if(next.Playing)break;
                    if(!next.Running)
                        throw new InvalidDataException("未能显示首帧，请检查文件或解码器。");
                    if(wait.ElapsedMilliseconds>(next.WaitingForDesktop?25000:11000)){
                        if(next.WaitingForDesktop)return "Windows 桌面尚未就绪，请稍后重试。";
                        throw new InvalidDataException("未能显示首帧，请检查文件或解码器。");
                    }
                    await Task.Delay(50);
                }
            }
            if(closed)return "";
            var previous=Wall;
            Wall=next;pending=null;
            Policy.Replace(Wall);Policy.ManualPause=pausePending;
            Prefs.UseScene=true;
            previous.Dispose();
            string error=SaveSelection(item.Key);
            RefreshPlayback();
            if(panel!=null)panel.Sync();
            return error;
        }catch(Exception ex){
            Log.Error(ex);return "切换失败，已保留原壁纸。"+ex.Message;
        }finally{
            if(pending==next){
                pending=null;next.Dispose();
                if(!closed&&panel!=null)panel.Sync();
            }
        }
    }
    void RefreshPlayback(){
        if(closed||monitor==null)return;
        // Explorer can still be starting immediately after sign-in. The existing
        // layout timer will retry, without opening settings or starting a failed renderer.
        if(host==IntPtr.Zero&&pending==null&&!Wall.Running&&!Wall.Stopping)return;
        var last=Policy.Reason;
        bool releasing=Wall.Stopping;
        try{
            var reason=monitor.Read(Prefs.Rules,Prefs.AllDisplays);
            // A candidate can spend several seconds preparing a first frame.
            // Apply the same power and foreground rules to it in that interval.
            if(pending!=null&&!pending.Stopping){
                var mode=Prefs.Rules.Mode(reason);
                if(mode==ActionMode.Stop){
                    deferPending=true;
                    pending.RequestStop();
                }else{
                    pending.SetDisplays(Prefs.AllDisplays);
                    pending.SetPaused(pausePending||mode==ActionMode.Pause);
                }
            }
            Policy.Apply(reason);
        }catch(Exception e){
            Policy.Faulted=true;Wall.Stop();Log.Error(e);
            if(gallery!=null)gallery.PlaybackChanged();
            Info(e.Message);
        }
        if(panel!=null&&(last!=Policy.Reason||releasing!=Wall.Stopping))panel.Sync();
    }
    internal void ChangeRules(){
        Persist();RefreshPlayback();
        if(panel!=null)panel.Sync();
    }
    internal void SetScene(bool on){
        if(trial||checking)return;
        if(on&&!Switching&&!Wall.Current.Supported){ShowLibrary();return;}
        if(!on&&pending!=null){deferPending=false;pending.RequestStop();}
        Policy.Faulted=false;Policy.ManualPause=false;
        Prefs.UseScene=on;ChangeRules();
        if(gallery!=null)gallery.PlaybackChanged();
    }
    internal void Playback(){
        if(trial||checking)return;
        if(Switching){
            if(Prefs.Rules.Mode(Policy.Reason)!=ActionMode.Run){ShowSettings();return;}
            pausePending=!pausePending;
            if(Prefs.UseScene&&!Policy.Faulted)Policy.ManualPause=pausePending;
            RefreshPlayback();
            if(panel!=null)panel.Sync();
            return;
        }
        if(!Wall.Current.Supported){ShowLibrary();return;}
        if(!Prefs.UseScene||Policy.Faulted){SetScene(true);return;}
        if(Policy.Blocked){ShowSettings();return;}
        Policy.ManualPause=!Policy.ManualPause;
        if(pending!=null)pausePending=Policy.ManualPause;
        RefreshPlayback();
        if(panel!=null)panel.Sync();
    }
    internal string PlaybackText {
        get{
            if(Switching)return Prefs.Rules.Mode(Policy.Reason)!=ActionMode.Run?"查看规则":pausePending?"继续播放":"暂停播放";
            if(!Wall.Current.Supported)return "选择壁纸";
            if(Policy.Faulted)return "重试加载";
            if(!Prefs.UseScene)return "开启壁纸";
            if(Policy.Blocked)return "查看规则";
            return Policy.ManualPause?"继续播放":"暂停播放";
        }
    }
    internal void Info(string msg) {
        if(panel!=null&&panel.Visible)MessageBox.Show(panel,msg,Brand.Name,MessageBoxButtons.OK,MessageBoxIcon.Information);
        else tray.ShowBalloonTip(4000,Brand.Name,msg,ToolTipIcon.Info);
    }
    internal void OpenFolder() {
        if(!Directory.Exists(Wall.Folder)){Info("没有找到壁纸目录。");return;}
        Launch(Wall.Folder,"");
    }
    void Launch(string path,string args){
        try{using(var p=Process.Start(new ProcessStartInfo(path,args){UseShellExecute=true})){}}
        catch(Exception ex){Info("无法打开该项目。\n"+ex.Message);}
    }
    internal void Activate(int i) {
        if(i<0||i==DockPage.Settings){ShowPanel();return;}
        if(i==DockPage.Add){AddLink();return;}
        if(i==DockPage.Prev||i==DockPage.Next){bar.Turn(i==DockPage.Next?1:-1);return;}
        if(i>=Prefs.Links.Count)return;
        var key=Prefs.Links[i];
        if(key=="@downloads"){Launch(DockItems.Location("@explorer"),"shell:Downloads");return;}
        var path=DockItems.Location(key);
        if(File.Exists(path)||Directory.Exists(path))Launch(path,"");
        else Info("该项目已移动或不可用。右键可从快捷栏移除。");
    }
    internal void AddLink() {
        if(choosing||closed)return;
        choosing=true;
        try{
            using(var picker=new Picker(this)){
                var result=panel==null?picker.ShowDialog():picker.ShowDialog(panel);
                if(result==DialogResult.OK&&!closed)Pin(picker.Chosen);
            }
        }finally{choosing=false;}
    }
    internal void Pin(IEnumerable<string> paths){
        if(paths==null||closed)return;
        int added=DockItems.Append(Prefs.Links,paths);
        if(added==0){Info("这些项目已经在快捷栏中。");return;}
        bar.Reveal(Prefs.Links.Count-1);UpdateLayout();
    }
    internal void Reorder(int from,int to){
        if(from<0||to<0||from>=Prefs.Links.Count||to>=Prefs.Links.Count||from==to)return;
        string item=Prefs.Links[from];
        Prefs.Links.RemoveAt(from);Prefs.Links.Insert(to,item);
        bar.Reveal(to);UpdateLayout();
    }
    void RemoveItem(int i){
        if(i<0||i>=Prefs.Links.Count)return;
        Prefs.Links.RemoveAt(i);
        bar.Reveal(Math.Min(i,Prefs.Links.Count-1));UpdateLayout();
    }
    void Item(string caption,Action click,bool check=false){
        var item=new ToolStripMenuItem(caption.Replace("&","&&")){Checked=check};
        item.Click+=delegate{click();}; menu.Items.Add(item);
    }
    internal void Menu(int index){
        if(menu!=null)menu.Dispose();
        menu=new ContextMenuStrip();
        if(index>=0&&index<Prefs.Links.Count) {
            string name=DockItems.Name(Prefs.Links[index]);
            menu.Items.Add(new ToolStripMenuItem(name.Replace("&","&&")){Enabled=false});
            if(index>0)Item("左移一位",delegate{Reorder(index,index-1);});
            if(index+1<Prefs.Links.Count)Item("右移一位",delegate{Reorder(index,index+1);});
            if(index>1)Item("移到最前",delegate{Reorder(index,0);});
            Item("从快捷栏移除",delegate{RemoveItem(index);});
            menu.Items.Add(new ToolStripSeparator());
        }
        Item("壁纸库…",ShowLibrary);
        Item("桌面布局",ShowPanel);
        Item("设置…",ShowSettings);
        Item("添加快捷项…",AddLink);
        Item("显示图标名称",delegate{Prefs.DockLabels=!Prefs.DockLabels;UpdateLayout();},Prefs.DockLabels);
        Item("锁定位置",delegate{Prefs.Lock=!Prefs.Lock;UpdateLayout();},Prefs.Lock);
        Item("显示时钟",delegate{Prefs.Clock=!Prefs.Clock;UpdateLayout();},Prefs.Clock);
        Item("显示月相与星空",delegate{Prefs.Moon=!Prefs.Moon;UpdateLayout();},Prefs.Moon);
        Item("显示灵动岛",delegate{Prefs.Island=!Prefs.Island;UpdateLayout();},Prefs.Island);
        menu.Items.Add(new ToolStripSeparator());
        Item(Policy.Blocked||(Switching&&Prefs.Rules.Mode(Policy.Reason)!=ActionMode.Run)?Policy.Status+" · 查看规则":PlaybackText,Playback);
        if(SceneActive)Item("关闭动态壁纸",delegate{SetScene(false);});
        if(Wall.Current.Supported)Item("打开壁纸目录",OpenFolder);
        menu.Items.Add(new ToolStripSeparator());
        Item("关于 "+Brand.Name+"…",ShowAbout);
        Item(Brand.Exit,Exit);
        menuHost.Show(menu,Cursor.Position);
    }
    internal void Exit(){
        if(closed)return;
        if(pending!=null)pending.RequestStop();
        closed=true;heartbeat.Stop();Updates.Dispose();OnSessionEnding();tray.Visible=false;
        if(About!=null)About.Close();
        if(Options!=null)Options.Dispose();
        if(gallery!=null)gallery.Dispose();
        if(panel!=null)panel.Close();
        clock.Dispose();moon.Dispose();bar.Dispose();island.Dispose();ExitThread();
    }
    protected override void Dispose(bool disposing) {
        if(disposing){
            Updates.Dispose();
            if(!closed)OnSessionEnding();else RestoreIcons();
            heartbeat.Dispose();clock.Dispose();moon.Dispose();bar.Dispose();
            if(!closed)island.Dispose();
            if(monitor!=null)monitor.Dispose();
            if(settingsRequest!=null)settingsRequest.Dispose();
            if(libraryRequest!=null)libraryRequest.Dispose();
            if(Options!=null)Options.Dispose();
            if(pending!=null){pending.Dispose();pending=null;}
            if(menu!=null)menu.Dispose();
            if(About!=null)About.Dispose();
            menuHost.Dispose();
            if(gallery!=null)gallery.Dispose();
            if(panel!=null)panel.Dispose();
            tray.Visible=false;tray.Dispose();Logo.Dispose();Wall.Dispose();
            if(verifyRequest!=null)verifyRequest.Dispose();
            if(exitRequest!=null)exitRequest.Dispose();
            Library.ClearSceneInfo();Art.ReleaseTools();
        }
        base.Dispose(disposing);
    }
}
internal static class Program {
    [STAThread] static int Main(string[] args) {
        string mode=args.Length>0?args[0]:"";
        bool updated=mode=="--updated",rollback=mode=="--rollback";
        if(updated||rollback){
            if(args.Length<2||args.Length>3)return 2;
            mode="--tray";
        }
        if(mode=="--settings")mode="--performance";
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException);
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        try {
            if(mode=="--apply-update")return UpdateStage.Apply(args);
            if(mode=="--prepare-media")return MediaImport.Prepare(args);
            if(mode=="--wallpaper")return WallpaperHost.MainLoop(args);
            if(mode=="--verify-wall"||mode=="--exit"){
                EventWaitHandle signal;
                if(!EventWaitHandle.TryOpenExisting(mode=="--exit"?Brand.Ipc+"Exit":Brand.Ipc+"Verify",out signal))return 3;
                using(signal)signal.Set();
                return 0;
            }
            if(mode=="--check"){Tests.Check();return 0;}
            bool first;
            using(var gate=new Mutex(true,Brand.Ipc+"Desk"+(mode=="--trial"?".trial":""),out first))
            using(var request=new EventWaitHandle(false,EventResetMode.AutoReset,Brand.Ipc+"DeskShow"+(mode=="--trial"?".trial":""))) {
                if(!first){
                    if(mode=="--tray")return 0;
                    EventWaitHandle library;
                    if(mode=="--library"&&EventWaitHandle.TryOpenExisting(Brand.Ipc+"Library",out library)){
                        using(library)library.Set();return 0;
                    }
                    EventWaitHandle perf;
                    if(mode=="--performance"&&EventWaitHandle.TryOpenExisting(Brand.Ipc+"Performance",out perf)){
                        using(perf)perf.Set();
                    }else request.Set();
                    return 0;
                }
                using(var app=new Desk(mode,request)){
                    // An in-place upgrade can continue a temporary hide for this
                    // session only. The Windows login shortcut remains --tray.
                    bool resume=(updated||rollback)?args.Length==3&&args[2]=="hidden":
                        mode=="--tray"&&args.Length==2&&args[1]=="--resume-hidden-icons";
                    if(resume&&app.ReadIcons()==IconState.Visible)
                        app.SetIconsHidden(true);
                    if(updated||rollback){
                        EventHandler ready=null;
                        ready=delegate{
                            Application.Idle-=ready;
                            UpdateStage.Started(args[1],updated);
                            app.Info(updated?"已更新至 "+Brand.Version+"。":"更新未完成，已重新启动原版本。");
                        };
                        Application.Idle+=ready;
                    }
                    Application.Run(app);
                }
            }
            return 0;
        }catch(Exception e){
            Log.Error(e);
            if(!updated&&mode!="--apply-update"&&mode!="--trial"&&mode!="--check"&&mode!="--wallpaper")MessageBox.Show(Brand.Name+" 暂时无法运行。\n"+e.Message,Brand.Name);
            return 1;
        }
    }
}
}
