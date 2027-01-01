using System;
using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Kite {
// A child of the same shell view as the other widgets. No topmost window,
// desktop-wide hooks or extra background process.
internal sealed class Island : NativeWindow,IDisposable {
    readonly Desk app;
    readonly Preferences prefs;
    readonly bool live;
    internal IslandFace Face {get;private set;}
    readonly Timer motion=new Timer();
    IntPtr parent;
    WidgetSurface surface;
    Bitmap bitmap {get{return surface==null?null:surface.Pixels;}}
    float scale,amount,from;
    bool opening,tracking,down,dragging,ignoreHover;
    long started;
    int duration;
    Point origin,mouse,position;
    IslandAction pressed;
    Rectangle clip,work;
    int diameter,shownSecond=-1,version=-1,shownPosition=-1;
    long shownMinute=-1;
    static long Now {get{return (long)(Stopwatch.GetTimestamp()*(1000.0/Stopwatch.Frequency));}}
    internal bool Expanded {get{return amount>=1;}}
    internal Rectangle Bounds {get{return Handle==IntPtr.Zero?Rectangle.Empty:new Rectangle(position,bitmap.Size);}}
    internal Island(Desk owner,bool enableMedia){
        app=owner;prefs=owner.Prefs;live=enableMedia;
        motion.Tick+=Animate;
    }
    internal void Layout(IntPtr host,WidgetLayout plan=null){
        if(!prefs.Island){
            ReleaseWindow();
            if(Face!=null){Face.Media.Dispose();Face=null;}
            return;
        }
        if(host==IntPtr.Zero){ReleaseWindow();return;}
        if(Face==null)Face=new IslandFace();
        if(Handle==IntPtr.Zero||!Win.IsWindow(Handle)||parent!=host){
            ReleaseWindow();
            CreateHandle(new CreateParams{
                Caption=Brand.Prefix+"灵动岛",Parent=host,Style=0x40000000,
                ExStyle=0x08080080,Width=1,Height=1
            });
            parent=host;
            Win.RedirectKeyed(Handle);
        }
        if(plan==null)plan=WidgetLayout.ForDesktop(prefs,host,0);
        work=plan.Work;
        var slot=plan[Widget.Island];
        scale=slot.Scale;
        var size=slot.Box.Size;
        if(surface==null||!Win.IsWindow(surface.Handle)){
            if(surface!=null)surface.Dispose();
            surface=new WidgetSurface(Handle,size);
            clip=Rectangle.Empty;
        }else if(bitmap.Size!=size){
            surface.Resize(size);
            clip=Rectangle.Empty;
        }
        Move(slot.Box.Location,true);
        Render();Win.ShowWindow(Handle,4);
    }
    void Move(Point target,bool resize=false){
        var a=work;
        position=new Point(Math.Max(a.Left,Math.Min(target.X,a.Right-bitmap.Width)),Math.Max(a.Top,Math.Min(target.Y,a.Bottom-bitmap.Height)));
        target=position;Win.ScreenToClient(parent,ref target);
        Win.SetWindowPos(Handle,IntPtr.Zero,target.X,target.Y,bitmap.Width,bitmap.Height,resize?0x10:0x11);
    }
    internal void Tick(){
        if(Face==null)return;
        long now=Now;
        bool ended=Face.Timer.Check(now);
        if(ended){
            Face.Music=false;
            if(live)app.FocusDone();
        }
        if(Handle==IntPtr.Zero||!Win.IsWindow(Handle))return;
        if(live)Face.Media.Tick(now);
        var clock=DateTime.Now;
        int second=Face.Timer.Seconds(now);
        int progress=Expanded&&Face.Music?(int)Face.Media.Position(now):-1;
        if(ended||shownMinute!=Desk.ClockMinute(clock)||second!=shownSecond||version!=Face.Media.Version||progress!=shownPosition)
            Render();
    }
    void Render(){
        if(bitmap==null||Handle==IntPtr.Zero||!Win.IsWindow(Handle))return;
        long now=Now;var clock=DateTime.Now;
        Face.Media.ShowTimeline(Expanded&&Face.Music);
        shownMinute=Desk.ClockMinute(clock);shownSecond=Face.Timer.Seconds(now);
        version=Face.Media.Version;shownPosition=Expanded&&Face.Music?(int)Face.Media.Position(now):-1;
        Face.Draw(bitmap,scale,amount,now,clock);
        var rect=IslandFace.PhysicalShape(scale,amount);
        int d=IslandFace.Diameter(scale,amount);
        if(clip!=rect||diameter!=d){
            clip=rect;diameter=d;
            // Leave room for the smooth fringe. This region is only a guard
            // around the input surface, never the final visible outline.
            Win.ClipRound(Handle,Rectangle.Inflate(rect,2,2),d+4);
        }
        Present(surface.Present());
    }
    bool smooth;
    void Present(bool composited){
        smooth=composited;
        if(bitmap==null||Handle==IntPtr.Zero||clip.IsEmpty)return;
        using(var g=Graphics.FromHwnd(Handle)){
            // Only the opaque interior accepts input. Draw it 1:1 as well, so
            // the controls stay usable if the shell loses the alpha surface.
            g.Clear(Color.Black);
            float inset=composited?2f:0f;
            using(var inner=Art.Round(clip.X+inset,clip.Y+inset,clip.Width-2*inset,clip.Height-2*inset,diameter*.5f-inset))
                g.SetClip(inner);
            g.DrawImageUnscaled(bitmap,0,0);
        }
    }
    void Change(bool expand,long now){
        if(expand&&amount==0)Face.Music=Face.PreferMusic;
        from=amount;opening=expand;started=now;
        duration=Math.Max(100,(int)((expand?290:230)*Math.Abs((expand?1:0)-from)));
        motion.Stop();motion.Interval=12;motion.Start();
    }
    void Animate(object sender,EventArgs e){
        long now=Now;
        if(duration==0){Change(!opening,now);return;}
        double t=(double)(now-started)/duration;
        amount=from+((opening?1f:0f)-from)*IslandFace.Curve(t);
        if(t>=1){
            amount=opening?1f:0f;
            motion.Stop();duration=0;
            Face.Hot=Expanded&&tracking?Hit(Cursor.Position):IslandAction.None;
        }
        Render();
    }
    void Delay(int ms){
        motion.Stop();motion.Interval=ms;motion.Start();
    }
    IslandAction Hit(Point p){
        return Face.Hit((p.X-position.X)/scale,(p.Y-position.Y)/scale,Expanded);
    }
    void Hover(){
        var point=Cursor.Position;
        if(down){
            if(prefs.Lock||pressed!=IslandAction.None&&pressed!=IslandAction.Expand)return;
            int dx=point.X-mouse.X,dy=point.Y-mouse.Y;
            if(Math.Abs(dx)+Math.Abs(dy)>5)dragging=true;
            if(dragging){
                Move(new Point(origin.X+dx,origin.Y+dy));
                Cursor.Current=Cursors.SizeAll;
            }
            return;
        }
        if(!tracking){
            var t=new Win.Track{size=Marshal.SizeOf(typeof(Win.Track)),flags=2,hwnd=Handle};
            tracking=Win.TrackMouseEvent(ref t);
            if(!ignoreHover){
                if(duration!=0&&!opening)Change(true,Now);
                else if(duration==0){
                    if(!Expanded)Delay(160);
                    else motion.Stop();
                }
            }
        }
        var hot=Hit(point);
        Cursor.Current=hot!=IslandAction.None?Cursors.Hand:prefs.Lock?Cursors.Arrow:Cursors.SizeAll;
        if(hot!=Face.Hot){
            Face.Hot=hot;
            if(Expanded)Render();
        }
    }
    void Leave(){
        tracking=false;ignoreHover=false;
        if(down)return;
        Face.Hot=IslandAction.None;
        if(duration!=0){if(opening)Change(false,Now);}
        else if(Expanded){Render();Delay(260);}
        else motion.Stop();
    }
    internal void DoAction(IslandAction action){
        if(Face==null)return;
        long now=Now;
        switch(action){
            case IslandAction.Expand:if(!opening)Change(true,now);break;
            case IslandAction.Fold:ignoreHover=true;Change(false,now);break;
            case IslandAction.Focus:Face.Music=false;break;
            case IslandAction.Music:
                Face.Music=true;
                if(Face.Media.Unavailable)Face.Media.Retry();
                break;
            case IslandAction.Toggle:Face.Timer.Toggle(now);break;
            case IslandAction.Reset:Face.Timer.Reset(Face.Timer.Minutes);break;
            case IslandAction.Previous:Face.Media.Send(-1);break;
            case IslandAction.MediaToggle:Face.Media.Send(0);break;
            case IslandAction.Next:Face.Media.Send(1);break;
            default:
                if(!Face.Timer.Running&&action>=IslandAction.Five&&action<=IslandAction.FortyFive)
                    Face.Timer.Reset(FocusTimer.Presets[action-IslandAction.Five]);
                break;
        }
        Render();
    }
    void Release(){
        if(!down)return;
        bool moved=dragging;
        down=dragging=false;Win.ReleaseCapture();
        if(moved){
            var a=work;
            prefs.IslandX=(double)(position.X-a.Left)/Math.Max(1,a.Width-bitmap.Width);
            prefs.IslandY=(double)(position.Y-a.Top)/Math.Max(1,a.Height-bitmap.Height);
            app.UpdateLayout();
        }else if(pressed==Hit(Cursor.Position))DoAction(pressed);
        if(!tracking)Leave();
    }
    protected override void WndProc(ref Message m){
        switch(m.Msg){
            case 0x0F:base.WndProc(ref m);Present(smooth);return;
            case 0x14:m.Result=(IntPtr)1;return;
            case 0x21:m.Result=(IntPtr)3;return;
            case 0x20A:
                if((m.WParam.ToInt64()&8)!=0)app.ResizeComponent(Widget.Island,prefs.IslandZoom+((short)(m.WParam.ToInt64()>>16)>0?10:-10));
                return;
            case 0x200:Hover();return;
            case 0x201:
                if(!tracking)Hover();
                if(duration==0)motion.Stop();
                mouse=Cursor.Position;origin=position;down=true;dragging=false;pressed=Hit(mouse);Win.SetCapture(Handle);return;
            case 0x202:Release();return;
            case 0x205:app.Menu(-1);return;
            case 0x215:down=dragging=false;return;
            case 0x2A3:Leave();return;
        }
        base.WndProc(ref m);
    }
    void ReleaseWindow(){
        if(Face!=null)Face.Media.ShowTimeline(false);
        motion.Stop();duration=0;amount=0;tracking=opening=down=dragging=ignoreHover=false;
        parent=IntPtr.Zero;clip=Rectangle.Empty;
        if(surface!=null){surface.Dispose();surface=null;}
        if(Handle!=IntPtr.Zero){if(Win.IsWindow(Handle))DestroyHandle();else ReleaseHandle();}
    }
    public void Dispose(){
        ReleaseWindow();motion.Dispose();
        if(Face!=null){Face.Media.Dispose();Face=null;}
    }
}
}
