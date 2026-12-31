using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using System.Collections.Generic;

namespace Kite {
internal abstract class Sheet : AdaptiveForm {
    struct ActionArea {
        internal Rectangle Rect;
        internal Action Click;
        internal Action<int> Nudge;
        internal string Tip;
    }
    protected readonly Desk app;
    protected readonly Preferences s;
    readonly List<ActionArea> areas=new List<ActionArea>();
    protected readonly Color ink=Art.C(0x26243E),muted=Art.C(0x706D85),accent=Art.C(0x6C55CE),line=Art.C(0xEAE7F1);
    readonly Timer refresh=new Timer {Interval=3000};
    readonly ToolTip help=new ToolTip{InitialDelay=460,ReshowDelay=100};
    readonly int designWidth;
    float dpi;
    protected float LayoutScale {get{return dpi;}}
    int hot=-1,key=-1,pressed=-1;
    internal void Sync(){if(!IsDisposed){ReadState();Invalidate();}}
    protected abstract void ReadState();
    protected abstract void RefreshStatus();
    protected abstract void Draw(Graphics g);
    protected virtual bool PaintPartial(Graphics g){return false;}
    protected void InvalidatePart(float x,float y,float width,float height){
        Invalidate(Rectangle.Ceiling(new RectangleF(x*dpi,y*dpi,width*dpi,height*dpi)));
    }
    protected Sheet(Desk desk,string title,int width,int height) {
        app=desk;s=app.Prefs;designWidth=width;
        FormBorderStyle=FormBorderStyle.None;DoubleBuffered=true;AutoScaleMode=AutoScaleMode.None;
        StartPosition=FormStartPosition.CenterScreen;Text=title;Icon=desk.Logo;
        BackColor=Art.C(0xF7F6FC);KeyPreview=true;
        FitInitially(width,height);
        refresh.Tick+=delegate{if(Visible&&WindowState!=FormWindowState.Minimized)RefreshStatus();};
    }
    protected override void ScaleContent(float scale){dpi=scale;}
    protected override void OnVisibleChanged(EventArgs e){
        base.OnVisibleChanged(e);
        if(!Disposing&&!IsDisposed)refresh.Enabled=Visible;
    }
    protected override void OnActivated(EventArgs e){
        base.OnActivated(e);Sync();
    }
    protected override void OnHandleCreated(EventArgs e){
        base.OnHandleCreated(e);
        int mode=2;Win.DwmSetWindowAttribute(Handle,33,ref mode,4);
    }
    protected override void Dispose(bool disposing) {
        if(disposing){refresh.Dispose();help.Dispose();}
        base.Dispose(disposing);
    }
    protected bool Area(Graphics g,int x,int y,int w,int h,string tip,Action action,Action<int> nudge=null) {
        int i=areas.Count;
        areas.Add(new ActionArea{Rect=new Rectangle(x,y,w,h),Click=action,Tip=tip,Nudge=nudge});
        if(key==i)using(var p=new Pen(accent,1){DashStyle=DashStyle.Dot})g.DrawRectangle(p,x-1,y-1,w+2,h+2);
        return hot==i||key==i;
    }
    int Find(Point pos) {
        var pt=new Point((int)(pos.X/dpi),(int)(pos.Y/dpi));
        for(int i=areas.Count-1;i>=0;i--)if(areas[i].Rect.Contains(pt))return i;
        return -1;
    }
    protected override void OnMouseMove(MouseEventArgs e) {
        int v=Find(e.Location);
        if(hot!=v){hot=v;key=-1;help.SetToolTip(this,hot<0?null:areas[hot].Tip);Invalidate();}
        Cursor=hot>=0?Cursors.Hand:Cursors.Default;
        base.OnMouseMove(e);
    }
    protected override void OnMouseLeave(EventArgs e){hot=-1;Invalidate();base.OnMouseLeave(e);}
    protected override void OnMouseDown(MouseEventArgs e){
        if(e.Button==MouseButtons.Left){
            pressed=Find(e.Location);
            if(pressed<0&&e.Y<60*dpi){Win.ReleaseCapture();Win.SendMessage(Handle,0xA1,(IntPtr)2,IntPtr.Zero);}
        }
        base.OnMouseDown(e);
    }
    protected override void OnMouseUp(MouseEventArgs e){
        var hit=pressed;pressed=-1;
        if(e.Button==MouseButtons.Left&&hit>=0&&hit==Find(e.Location))ClickArea(hit);
        base.OnMouseUp(e);
    }
    void ClickArea(int id) {
        areas[id].Click();
        Sync();
    }
    internal void TestClick(int x,int y) {
        var evt=new MouseEventArgs(MouseButtons.Left,1,(int)(x*dpi),(int)(y*dpi),0);
        OnMouseDown(evt);OnMouseUp(evt);
    }
    internal bool TestKey(Keys code){
        var msg=new Message();
        return ProcessCmdKey(ref msg,code);
    }
    protected override bool ProcessCmdKey(ref Message msg, Keys code) {
        if(code==Keys.Escape){Close();return true;}
        if(areas.Count>0){
            if(key>=0&&key<areas.Count&&areas[key].Nudge!=null&&(code==Keys.Left||code==Keys.Right)){
                areas[key].Nudge(code==Keys.Left?-1:1);return true;
            }
            if(code==Keys.Tab||code==(Keys.Shift|Keys.Tab)){
                if(code==Keys.Tab)key=(key+1)%areas.Count;
                else key=key<=0?areas.Count-1:key-1;
                Invalidate();return true;
            }
            if((code==Keys.Return||code==Keys.Space)&&key>=0&&key<areas.Count){ClickArea(key);return true;}
        }
        return base.ProcessCmdKey(ref msg,code);
    }
    protected void Switch(Graphics g,int x,int y,bool on) {
        Art.Box(g,on?accent:Art.C(0xD9D6E4),x,y,36,21,11);
        Art.Box(g,Color.White,x+(on?18:3),y+3,15,15,8);
    }
    protected void Button(Graphics g,int x,int y,int w,string text,string tip,Action click,bool primary=false){
        bool active=Area(g,x,y,w,34,tip,click);
        Art.Box(g,primary?(active?Art.C(0x5844B6):accent):(active?Art.C(0xE0D9FB):Art.C(0xEEEBFA)),x,y,w,34,10);
        Art.Text(g,text,x,y,w,34,13,primary?Color.White:accent,true,1);
    }
    protected void CloseButton(Graphics g){
        int x=designWidth-60;
        if(Area(g,x,14,38,38,"关闭窗口，保留桌面组件",Close))Art.Box(g,line,x,14,38,38,10);
        Art.Line(g,muted,x+14,28,x+24,38,1.7f);Art.Line(g,muted,x+24,28,x+14,38,1.7f);
    }
    protected override void OnPaint(PaintEventArgs e){
        var g=e.Graphics;Art.Quality(g);g.ScaleTransform(dpi,dpi);
        if(areas.Count==0||!PaintPartial(g)){
            areas.Clear();
            Draw(g);
        }
        base.OnPaint(e);
    }
}
}
