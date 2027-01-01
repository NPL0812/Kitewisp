using System;
using System.Drawing;
using System.Windows.Forms;
using System.Runtime.InteropServices;

namespace Kite {
internal sealed class Layer : NativeWindow, IDisposable {
    readonly Desk app;
    readonly Preferences s;
    readonly Widget kind;
    readonly bool dock,moon;
    Point position, mouseStart, origin;
    Size currentSize;
    WidgetSurface layer;
    Bitmap surface {get{return layer==null?null:layer.Pixels;}}
    CardShape shape;
    bool composited;
    // Reuse the current window pixels on a position-only layout pass.
    // Store what was actually painted, not a reference to mutable preferences.
    CardTheme drawnTheme;
    bool drawnCalendar,drawnMeters;
    long drawnMinute;
    int drawnCpu,drawnRam;
    byte opacity;
    readonly DockView view=new DockView();
    int reveal;
    Rectangle work;
    internal int RevealIndex {get{return reveal;}}
    DockDrop drops;
    DockHint hint;
    DockRenderer strip;
    Timer motion,hintDelay;
    double lastPresent;
    static double NowMs {get{return System.Diagnostics.Stopwatch.GetTimestamp()*(1000.0/System.Diagnostics.Stopwatch.Frequency);}}
    internal void Reveal(int index){reveal=Math.Max(0,index);}
    internal void Turn(int direction){
        var page=view.Page;
        if(page==null||!page.Paged)return;
        if(direction>0&&page.Last>=page.Count||direction<0&&page.First==0)return;
        Reveal(page.First+direction*page.Capacity);app.Reflow();
    }
    float scale;
    int hover=-1, pressed=-1;
    bool tracking,down,dragging;
    internal IntPtr Parent;
    internal Layer(Desk owner,Widget widget) {
        app=owner;s=app.Prefs;kind=widget;
        dock=kind==Widget.Dock;moon=kind==Widget.Moon;
    }
    internal bool Enabled {get{return dock||(moon?s.Moon:s.Clock);}}
    internal Rectangle Bounds {get{return Handle==IntPtr.Zero?Rectangle.Empty:new Rectangle(position,currentSize);}}
    internal void Layout(IntPtr host,WidgetLayout plan=null) {
        if(host==IntPtr.Zero||!Enabled) { Dispose();return; }
        if(Handle==IntPtr.Zero||!Win.IsWindow(Handle)||Parent!=host) {
            Dispose();
            CreateHandle(new CreateParams {
                Caption=Brand.Prefix+(dock?"快捷栏":moon?"月相":"时钟"), Parent=host,
                Style=0x40000000, ExStyle=0x08080080, Width=1,Height=1
            });
            Parent=host;
            if(dock)drops=new DockDrop(Handle,app.Pin);
        }
        if(plan==null)plan=WidgetLayout.ForDesktop(s,host,reveal);
        work=plan.Work;
        var slot=plan[kind];
        var previousPage=view.Page;
        if(dock){
            view.Layout(s,plan.DockLimit,reveal);
            reveal=view.Page.First;
        }
        if(layer!=null&&composited&&slot.Scale==scale&&slot.Box.Size==currentSize&&
           previousPage==view.Page&&Win.IsWindow(layer.Handle)&&Win.GetParent(layer.Handle)==Handle&&
           Win.GetParent(Handle)==host&&ArtworkCurrent()){
            // The shell's origin can shift while our saved position stays put.
            Win.Bounds box;
            if(position!=slot.Box.Location||!Win.GetWindowRect(Handle,out box)||
               box.left!=position.X||box.top!=position.Y){
                CancelHint();Move(slot.Box.Location);
            }
            if(opacity!=s.AlphaFor(kind))ApplyTransparency();
            if((Win.GetWindowLong(Handle,-16)&0x10000000)==0)Win.ShowWindow(Handle,4);
            return;
        }
        if(dock) {
            hover=-1;
            if(strip==null){
                strip=new DockRenderer();
                motion=new Timer{Interval=10};
                motion.Tick+=delegate{AnimateDock(NowMs);};
                hintDelay=new Timer{Interval=DockRenderer.HintDelay};
                hintDelay.Tick+=delegate{ShowHint();};
            }
            motion.Stop();CancelHint();
        }
        scale=slot.Scale;currentSize=slot.Box.Size;
        shape=new CardShape(currentSize,scale,dock);
        bool live=layer!=null&&Win.IsWindow(layer.Handle)&&(Win.GetWindowLong(Handle,-16)&0x10000000)!=0;
        if(!live){
            Move(slot.Box.Location);
            ApplyTransparency();
            Win.SetWindowPos(Handle,IntPtr.Zero,0,0,currentSize.Width,currentSize.Height,0x12);
            Win.ClipRound(Handle,Rectangle.Inflate(shape.Bounds,2,2),shape.Diameter+4);
            if(layer!=null)layer.Dispose();
            layer=new WidgetSurface(Handle,currentSize);
            composited=false;
            Paint();
            Win.ShowWindow(Handle,4);
            return;
        }
        // Live resize: render the new DIB offscreen before touching any HWND
        // geometry, so the colour-keyed host never flashes bare on screen.
        layer.Resize(currentSize);
        RenderArtwork();
        position=ClampPosition(slot.Box.Location);
        var client=position;
        Win.ScreenToClient(Parent,ref client);
        ApplyTransparency();
        Win.ClipRound(Handle,Rectangle.Inflate(shape.Bounds,2,2),shape.Diameter+4,false);
        Win.SetWindowPos(Handle,IntPtr.Zero,client.X,client.Y,currentSize.Width,currentSize.Height,0x10);
        composited=layer.Present();
        DrawInput();
    }
    internal void ApplyTransparency(int? preview=null){
        if(!Enabled||Handle==IntPtr.Zero||!Win.IsWindow(Handle))return;
        byte alpha=s.AlphaFor(kind,preview);
        // Only change the existing host's global opacity. Don't recreate or
        // repaint the artwork or lose the per-pixel coverage of its corners.
        Win.RedirectKeyed(Handle,alpha);
        opacity=alpha;
    }
    bool ArtworkCurrent(){
        if(drawnTheme!=s.Theme)return false;
        if(dock)return true;
        long minute=Desk.ClockMinute(DateTime.Now);
        if(moon)return minute/30==drawnMinute/30;
        return drawnMinute==minute&&drawnCalendar==s.Calendar&&drawnMeters==s.Meters&&
            (!s.Meters||(drawnCpu==app.Meter.Cpu&&drawnRam==app.Meter.Ram));
    }
    Point ClampPosition(Point pt){
        var a=work;
        return new Point(Math.Max(a.Left,Math.Min(pt.X,a.Right-currentSize.Width)),Math.Max(a.Top,Math.Min(pt.Y,a.Bottom-currentSize.Height)));
    }
    void Move(Point pt) {
        position=ClampPosition(pt);
        pt=position;
        Win.ScreenToClient(Parent,ref pt);
        Win.SetWindowPos(Handle,IntPtr.Zero,pt.X,pt.Y,0,0,0x11);
    }
    void RenderArtwork(){
        // Composite directly onto the window's reusable backing bitmap.
        if(dock)strip.Prepare(surface,s,view,scale);
        else{
            DateTime now=DateTime.Now;
            if(moon)MoonCard.Draw(surface,s.Palette,now,scale);
            else Art.DrawWidget(surface,false,s,app.Meter,now,scale,hover,view);
            drawnMinute=Desk.ClockMinute(now);
            drawnCalendar=s.Calendar;drawnMeters=s.Meters;
            drawnCpu=app.Meter.Cpu;drawnRam=app.Meter.Ram;
        }
        drawnTheme=s.Theme;
    }
    internal void Paint() {
        if(!Enabled||Handle==IntPtr.Zero||!Win.IsWindow(Handle)||surface==null)return;
        RenderArtwork();
        Present();
    }
    void Present() {
        bool wasComposited=composited;
        composited=layer.Present();
        if(!composited||!wasComposited)DrawInput();
    }
    void DrawInput(){
        if(surface==null||Handle==IntPtr.Zero||!Win.IsWindow(Handle)||currentSize.Width<=0||currentSize.Height<=0)return;
        var box=shape.Bounds;
        int pad=composited?2:0;
        if(box.Width<=pad*2||box.Height<=pad*2)return;
        using(var back=new Bitmap(currentSize.Width,currentSize.Height,System.Drawing.Imaging.PixelFormat.Format32bppRgb))
        using(var buf=Graphics.FromImage(back))
        using(var core=Art.Round(box.X+pad,box.Y+pad,box.Width-2*pad,box.Height-2*pad,Math.Max(0,shape.Diameter*.5f-pad))){
            buf.Clear(Color.Black);
            // A solid hit area avoids click-through holes in black icons.
            // Blit from an offscreen buffer so WM_PAINT/resize never flashes black.
            if(composited)buf.FillPath(Art.Tools.Brush(moon?s.Palette.MoonBase:s.Palette.Base),core);
            else{buf.SetClip(core);buf.DrawImage(surface,0,0,currentSize.Width,currentSize.Height);}
            using(var g=Graphics.FromHwnd(Handle))g.DrawImage(back,0,0,currentSize.Width,currentSize.Height);
        }
    }
    int Hit(Point screen) {
        float x=(screen.X-position.X)/scale-Art.Margin,y=(screen.Y-position.Y)/scale-Art.Margin;
        if(moon)return -1;
        if(!dock) return x>244 && x<314 && y>13&&y<77?0:-1;
        return view.Page==null?-1:view.Page.Hit(x,y);
    }
    void CancelHint(){
        if(hintDelay!=null)hintDelay.Stop();
        if(hint!=null&&hint.Visible)hint.Hide();
    }
    void ShowHint(){
        hintDelay.Stop();
        if(down||hover<0||strip==null||view.Page==null||Hit(Cursor.Position)!=hover||!strip.NeedsTip(hover))return;
        var page=view.Page;
        string name=hover==DockPage.Next?"下一页":hover==DockPage.Prev?"上一页":
            hover==DockPage.Add?"添加快捷项":hover==DockPage.Settings?Brand.Name+" 主界面":DockItems.Name(s.Links[hover]);
        if(page.Paged&&(hover==DockPage.Prev||hover==DockPage.Next))
            name+="   "+(page.First/page.Capacity+1)+" / "+((page.Count-1)/page.Capacity+1);
        if(hint==null)hint=new DockHint();
        hint.At(name,new Point(position.X+(int)((page.X(hover)+Art.Margin)*scale),position.Y),position.Y+currentSize.Height);
    }
    void AnimateDock(double now){
        if(strip==null||surface==null)return;
        if(strip.Render(surface,now)){Present();lastPresent=now;}
        if(!strip.Active)motion.Stop();
    }
    void TargetDock(int target,float x,bool exact){
        if(strip==null||view.Page==null)return;
        if(hover!=target){
            CancelHint();hover=target;
            if(!down&&target>=0&&strip.NeedsTip(target))hintDelay.Start();
        }
        double now=NowMs;
        if(exact)strip.Focus(target,now);
        else strip.Aim(x,target,now);
        // Mouse events may arrive faster than display refresh. Coalesce them
        // while allowing high-refresh displays to update between timer ticks.
        if(now-lastPresent>=8)AnimateDock(now);
        if(strip.Active&&!motion.Enabled)motion.Start();
    }
    void MouseMove() {
        var pt=Cursor.Position;
        if(down&&!s.Lock){
            int dx=pt.X-mouseStart.X,dy=pt.Y-mouseStart.Y;
            if(Math.Abs(dx)+Math.Abs(dy)>5)dragging=true;
            if(dragging) {
                if(dock&&pressed>=0&&pressed<s.Links.Count) {
                    int slot=Hit(pt);
                    if(slot<0||slot>=s.Links.Count)slot=-1;
                    if(slot!=hover)TargetDock(slot,float.NaN,true);
                    Cursor.Current=slot<0?Cursors.No:Cursors.Hand;
                }else Move(new Point(origin.X+dx,origin.Y+dy));
                return;
            }
        }
        if(!tracking){
            var t=new Win.Track{size=Marshal.SizeOf(typeof(Win.Track)),flags=2,hwnd=Handle};
            tracking=Win.TrackMouseEvent(ref t);
        }
        int target=Hit(pt);
        Cursor.Current=target>=0?Cursors.Hand:(s.Lock?Cursors.Arrow:Cursors.SizeAll);
        if(dock){
            if(view.Page==null||strip==null)return;
            float y=(pt.Y-position.Y)/scale-Art.Margin;
            float x=y>=4&&y<=view.Page.Height-4?(pt.X-position.X)/scale-Art.Margin:float.NaN;
            TargetDock(target,x,false);
        }else if(hover!=target){hover=target;Paint();}
    }
    void Release() {
        if(!down)return;
        bool moved=dragging;
        down=dragging=false;
        Win.ReleaseCapture();
        if(moved&&dock&&pressed>=0&&pressed<s.Links.Count){
            int slot=Hit(Cursor.Position);
            if(slot>=0&&slot<s.Links.Count)app.Reorder(pressed,slot);
            return;
        }
        if(moved) {
            var a=work;
            double x=(double)(position.X-a.Left)/Math.Max(1,a.Width-currentSize.Width);
            double y=(double)(position.Y-a.Top)/Math.Max(1,a.Height-currentSize.Height);
            if(dock){s.BarX=x;s.BarY=y;}
            else if(moon){s.MoonX=x;s.MoonY=y;}
            else{s.CardX=x;s.CardY=y;}
            app.UpdateLayout();
        }else if(pressed>=0&&pressed==Hit(Cursor.Position)) app.Activate(dock?pressed:-1);
    }
    protected override void WndProc(ref Message m) {
        switch(m.Msg) {
            case 0x0F:base.WndProc(ref m);DrawInput();return;
            case 0x14:m.Result=(IntPtr)1;return;
            case 0x21:m.Result=(IntPtr)3;return; // MA_NOACTIVATE
            case 0x233:if(drops!=null)drops.Receive(m.WParam);return;
            case 0x20A:
                int step=(short)(m.WParam.ToInt64()>>16)>0?1:-1;
                if((m.WParam.ToInt64()&8)!=0)app.ResizeComponent(kind,s.ZoomFor(kind)+step*10);
                else if(dock)Turn(-step);
                return;
            case 0x201:
                CancelHint();
                down=true;dragging=false;origin=position;mouseStart=Cursor.Position;
                pressed=Hit(mouseStart);Win.SetCapture(Handle);return;
            case 0x200:MouseMove();return;
            case 0x202:Release();return;
            case 0x205:CancelHint();app.Menu(dock?Hit(Cursor.Position):-1);return;
            case 0x215:down=dragging=false;return;
            case 0x2A3:
                tracking=false;CancelHint();
                if(dock)TargetDock(-1,float.NaN,true);
                else if(hover!=-1){hover=-1;Paint();}
                return;
        }
        base.WndProc(ref m);
    }
    internal string Describe() {
        if(Handle==IntPtr.Zero)return "hidden";
        Win.Bounds r;Win.GetWindowRect(Handle,out r);
        var testPoint=new Point(r.left+(int)(((dock?34:274)+Art.Margin)*scale),r.top+(int)(45*scale));
        var client=testPoint;Win.ScreenToClient(Parent,ref client);
        return String.Format("{0} visible={1} parent={2} position={3},{4} size={5}x{6} scale={7} hit={8} inFront={9}",Handle,Win.IsWindowVisible(Handle),Win.GetParent(Handle),r.left,r.top,r.right-r.left,r.bottom-r.top,scale,Hit(testPoint),Win.ChildWindowFromPointEx(Parent,client,7)==Handle);
    }
    public void Dispose(){
        if(motion!=null){motion.Dispose();motion=null;}
        if(hintDelay!=null){hintDelay.Dispose();hintDelay=null;}
        if(strip!=null){strip.Dispose();strip=null;}
        if(drops!=null){drops.Dispose();drops=null;}
        if(hint!=null){hint.Dispose();hint=null;}
        view.Dispose();
        if(layer!=null){layer.Dispose();layer=null;}
        if(Handle!=IntPtr.Zero){if(Win.IsWindow(Handle))DestroyHandle();else ReleaseHandle();}
        Parent=IntPtr.Zero;down=dragging=tracking=false;hover=-1;
    }
}
}
