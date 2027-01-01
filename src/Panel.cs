using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace Kite {
internal sealed class Panel : Sheet {
    Bitmap cover,logo;
    Project shown;
    string status;
    IconState icons;
    double mb,wallMb;
    internal Panel(Desk desk):base(desk,Brand.Name,692,543){
        logo=Art.Logo(64);
        ReadState();
        AllowDrop=true;
        DragEnter+=delegate(object sender,DragEventArgs e){if(e.Data.GetDataPresent(DataFormats.FileDrop))e.Effect=DragDropEffects.Copy;};
        DragDrop+=delegate(object sender,DragEventArgs e){app.Pin(e.Data.GetData(DataFormats.FileDrop) as string[]);};
    }
    protected override void Dispose(bool disposing){
        if(disposing){
            if(cover!=null)cover.Dispose();
            if(logo!=null)logo.Dispose();
        }
        base.Dispose(disposing);
    }
    protected override void ReadState(){
        if(shown!=app.Wall.Current){
            if(cover!=null)cover.Dispose();
            shown=app.Wall.Current;
            cover=shown.Thumbnail(400,268);
        }
        mb=Win.WorkingMiB(IntPtr.Zero);
        wallMb=app.Wall.Megabytes;
        status=app.Policy.Status;
        icons=app.ReadIcons();
    }
    protected override void RefreshStatus(){
        var oldStatus=status;var oldIcons=icons;var last=shown;
        double oldBase=mb,oldWall=wallMb;
        ReadState();
        if(shown!=last||oldStatus!=status||oldIcons!=icons)Invalidate();
        else if(Math.Round(oldBase,1)!=Math.Round(mb,1)||Math.Round(oldWall,1)!=Math.Round(wallMb,1)){
            InvalidatePart(22,495,300,40);
        }
    }
    void Component(Graphics g,int y,Widget widget,string title,bool on){
        bool clock=widget==Widget.Clock,dock=widget==Widget.Dock,island=widget==Widget.Island;
        string name=island?"灵动岛":dock?"快捷栏":clock?"时钟":"月相";
        if(!dock){
            Action toggle=delegate{if(island)s.Island=!s.Island;else if(clock)s.Clock=!s.Clock;else s.Moon=!s.Moon;app.UpdateLayout();};
            bool over=Area(g,308,y-3,141,40,"显示或隐藏"+title,toggle);
            over|=Area(g,597,y-3,53,40,"显示或隐藏"+title,toggle);
            if(over)Art.Box(g,line,597,y-3,53,40,11);
            Switch(g,605,y+7,on);
        }else Art.Text(g,"常显",597,y,53,34,12.5f,muted,false,1);
        if(clock){
            using(var p=new Pen(accent,1.45f){StartCap=LineCap.Round,EndCap=LineCap.Round}){
                g.DrawEllipse(p,317,y+9,16,16);
                g.DrawLines(p,new[]{new PointF(325,y+12),new PointF(325,y+17),new PointF(329,y+19)});
            }
        }else if(island){
            Art.Box(g,accent,315,y+11,21,12,6);
            Art.Box(g,Color.White,318,y+14.5f,5,5,2.5f);
            Art.Line(g,Color.White,328,y+17,332,y+17,1.4f);
        }else if(!dock){
            using(var p=new GraphicsPath()){
                p.AddBezier(328,y+8,313,y+7,314,y+28,328,y+25);
                p.AddBezier(328,y+25,331,y+24,333,y+22,334,y+19);
                p.AddBezier(334,y+19,327,y+22,323,y+13,328,y+8);
                using(var edge=new Pen(accent,1.4f))g.DrawPath(edge,p);
            }
            Art.Line(g,accent,333,y+8,333,y+14,1.3f);
            Art.Line(g,accent,330,y+11,336,y+11,1.3f);
        }else Art.Text(g,"\uECAA",313,y,24,34,17,accent,false,1,"Segoe MDL2 Assets");
        Art.Text(g,title,345,y,111,34,14,ink,true);
        Button(g,455,y,33,"－","仅缩小"+name+" 10%",delegate{app.ResizeComponent(widget,s.ZoomFor(widget)-10);});
        Button(g,552,y,33,"＋","仅放大"+name+" 10%",delegate{app.ResizeComponent(widget,s.ZoomFor(widget)+10);});
        bool focus=Area(g,489,y,62,34,"单击将"+name+"恢复至 100%",delegate{app.ResizeComponent(widget,100);});
        Art.Text(g,s.ZoomFor(widget)+"%",489,y,62,34,14,focus?accent:ink,true,1,"Segoe UI");
    }
    void Option(Graphics g,int x,int y,int width,string title,bool value,bool enabled,Action click){
        bool focus=Area(g,x-4,y,width,28,title,delegate{if(enabled){click();app.UpdateLayout();}});
        Color color=enabled?(focus?accent:muted):Art.C(0xA9A5BC);
        Art.Box(g,value&&enabled?accent:line,x,y+7,14,14,4);
        if(value){
            var inkCheck=enabled?Color.White:color;
            Art.Line(g,inkCheck,x+3,y+14,x+6,y+17,1.6f);
            Art.Line(g,inkCheck,x+6,y+17,x+11,y+11,1.6f);
        }
        Art.Text(g,title,x+21,y,width-25,28,12.5f,color);
    }
    void IconRow(Graphics g){
        bool enabled=icons!=IconState.Unknown;
        if(Area(g,308,382,343,40,"关闭窗口后仍在托盘运行。退出 "+Brand.Name+" 时恢复图标原来的显示状态。",delegate{
            if(enabled)app.SetIconsHidden(icons!=IconState.Hidden);
        })&&enabled)Art.Box(g,Art.C(0xF6F4FE),308,382,343,40,10);
        for(int i=0;i<4;i++)Art.Box(g,enabled?accent:muted,317+(i%2)*9,394+(i/2)*9,6.6f,6.6f,1.8f);
        Art.Text(g,"隐藏桌面图标",345,384,145,36,14,enabled?ink:muted);
        Art.Text(g,enabled?"仅本次运行":"桌面未就绪",468,384,119,36,12,muted,false,2);
        Switch(g,605,392,icons==IconState.Hidden);
    }

    const int RailLeft=97,RailWidth=110,FirstRow=400,RowStep=32;
    static readonly Widget[] TransparentItems={Widget.Clock,Widget.Moon,Widget.Dock};
    static readonly string[] ItemNames={"时钟","月相","快捷栏"};
    static readonly string[] TransparencyTips=Array.ConvertAll(TransparentItems,
        widget=>"透明度上限 "+Preferences.MaxTransparency(widget)+"%，向右拖动更透明。滚轮微调，点击百分数恢复默认值。");
    int dragging=-1,preview=-1;
    int RowAt(Point pt,bool railOnly){
        float x=pt.X/LayoutScale,y=pt.Y/LayoutScale;
        if(x<(railOnly?RailLeft-9:39)||x>(railOnly?RailLeft+RailWidth+9:256))return -1;
        for(int i=0;i<TransparentItems.Length;i++)if(Math.Abs(y-FirstRow-i*RowStep)<=14)return i;
        return -1;
    }
    void Nudge(Widget kind,int step){
        int value=s.TransparencyFor(kind);
        int next=Preferences.ClampTransparency(kind,value+step);
        if(value==next)return;
        app.ChangeTransparency(kind,next);
        Invalidate();
    }
    void Slide(int x){
        var kind=TransparentItems[dragging];
        int percent=Preferences.ClampTransparency(kind,(int)Math.Round(Preferences.MaxTransparency(kind)*(x/LayoutScale-RailLeft)/RailWidth));
        if(preview==percent)return;
        preview=percent;
        app.ChangeTransparency(kind,percent,true);
        InvalidatePart(84,FirstRow+RowStep*dragging-14,174,28);
    }
    void EndSlide(bool cancel){
        if(dragging<0)return;
        var kind=TransparentItems[dragging];
        int final=preview;
        dragging=preview=-1;
        if(Capture)Capture=false;
        if(cancel||final<0||final==s.TransparencyFor(kind))app.ChangeTransparency(kind,null,true);
        else app.ChangeTransparency(kind,final);
        Invalidate();
    }
    protected override void OnMouseDown(MouseEventArgs e){
        int row=RowAt(e.Location,true);
        if(e.Button==MouseButtons.Left&&row>=0){
            dragging=row;Capture=true;Slide(e.X);return;
        }
        base.OnMouseDown(e);
    }
    protected override void OnMouseMove(MouseEventArgs e){
        if(dragging>=0){Slide(e.X);return;}
        base.OnMouseMove(e);
    }
    protected override void OnMouseUp(MouseEventArgs e){
        if(e.Button==MouseButtons.Left&&dragging>=0){
            Slide(e.X);EndSlide(false);return;
        }
        base.OnMouseUp(e);
    }
    protected override void OnMouseCaptureChanged(EventArgs e){
        if(!Capture)EndSlide(false);
        base.OnMouseCaptureChanged(e);
    }
    protected override void OnMouseWheel(MouseEventArgs e){
        int row=RowAt(e.Location,false);
        if(row>=0&&dragging<0){Nudge(TransparentItems[row],Math.Sign(e.Delta));return;}
        base.OnMouseWheel(e);
    }
    protected override bool ProcessCmdKey(ref Message msg,Keys code){
        if(dragging>=0){
            if(code==Keys.Escape){EndSlide(true);return true;}
            if(code==Keys.Tab||code==Keys.Return||code==Keys.Space||code==Keys.Left||code==Keys.Right)return true;
        }
        return base.ProcessCmdKey(ref msg,code);
    }
    void TransparencyRow(Graphics g,int row,bool register){
        var kind=TransparentItems[row];
        int y=FirstRow+row*RowStep;
        int value=dragging==row?preview:s.TransparencyFor(kind);
        bool focus=register&&Area(g,87,y-14,170,28,TransparencyTips[row],
            delegate{app.ChangeTransparency(kind,null);},step=>Nudge(kind,step));
        bool active=dragging==row||focus;
        float knob=RailLeft+(float)RailWidth*value/Preferences.MaxTransparency(kind);
        Art.Text(g,ItemNames[row],42,y-14,55,28,13,ink);
        Art.Box(g,Art.C(0xE6E3F2),RailLeft,y-2.5f,RailWidth,5,2.5f);
        if(value>0)Art.Box(g,accent,RailLeft,y-2.5f,knob-RailLeft,5,2.5f);
        if(active)Art.Box(g,Art.C(0xEDE9FC),knob-10,y-10,20,20,10);
        Art.Box(g,accent,knob-7,y-7,14,14,7);
        Art.Box(g,Color.White,knob-4,y-4,8,8,4);
        Art.Text(g,value+"%",217,y-15,37,29,13,active?accent:ink,true,2,"Segoe UI");
    }
    void TransparencyCard(Graphics g){
        Art.Box(g,Color.White,23,341,249,148,20);
        Art.Text(g,"组件透明度",42,350,121,32,15.5f,ink,true);
        bool reset=Area(g,174,350,84,32,"恢复时钟、月相和快捷栏的默认透明度",delegate{
            foreach(var kind in TransparentItems)app.ChangeTransparency(kind,null);
        });
        if(reset)Art.Box(g,line,174,350,84,32,9);
        Art.Text(g,"恢复默认",174,350,79,32,12.5f,accent,false,2);
        for(int i=0;i<TransparentItems.Length;i++)TransparencyRow(g,i,true);
    }
    void DrawMeter(Graphics g){
        Art.Box(g,mb<95?Art.C(0x48AE9F):Art.C(0xDC8751),28,512,8,8,4);
        Art.Text(g,"基础  "+mb.ToString("0.0")+" MiB     壁纸  "+wallMb.ToString("0.0")+" MiB",45,497,292,37,12.5f,ink);
    }
    protected override bool PaintPartial(Graphics g){
        var clip=g.ClipBounds;
        if(dragging>=0&&clip.Left>=80&&clip.Right<=262&&clip.Top>=381&&clip.Bottom<=482){
            g.FillRectangle(Art.Tools.Brush(Color.White),clip);
            TransparencyRow(g,dragging,false);
            return true;
        }
        if(clip.Top<491||clip.Right>325)return false;
        DrawMeter(g);return true;
    }
    protected override void Draw(Graphics g){
        g.DrawImage(logo,24,17,32,32);
        Art.Text(g,Brand.Name,66,12,165,41,21,ink,true,0,"Segoe UI");
        bool library=Area(g,354,15,103,36,"浏览或导入壁纸",app.ShowLibrary);
        Art.Box(g,library?Art.C(0xE0D9FB):Art.C(0xEDE9FC),354,15,103,36,11);
        using(var frame=Art.Round(368,26,18,14,3))
        using(var outline=new Pen(accent,1.35f){LineJoin=LineJoin.Round}){
            g.DrawPath(outline,frame);
            g.DrawEllipse(outline,372,29,2.5f,2.5f);
            g.DrawLines(outline,new[]{new Point(369,38),new Point(374,34),new Point(377,36),new Point(381,31),new Point(386,36)});
        }
        Art.Text(g,"壁纸库",390,15,57,36,13.5f,accent,true,1);
        var over=Area(g,469,14,91,38,"重置四个组件的位置和大小，解除位置锁定",delegate{s.ResetLayout();app.UpdateLayout();});
        Art.Text(g,"重置布局",469,14,91,38,13,over?accent:muted,false,1);
        Art.Line(g,Art.C(0xDDD8EC),568,23,568,43,1);
        bool gear=Area(g,580,14,39,38,"设置 · 开机自启动与性能",app.ShowSettings);
        if(gear)Art.Box(g,line,580,14,39,38,10);
        Art.Text(g,"\uE713",580,14,39,38,19,gear?accent:ink,false,1,"Segoe MDL2 Assets");
        if(app.Updates.Badge)Art.Box(g,Art.C(0xE95969),609,17,9,9,4.5f);
        CloseButton(g);

        Art.Box(g,Color.White,23,65,249,263,20);
        using(var path=Art.Round(34,76,227,152,14)){
            var state=g.Save();g.SetClip(path);
            if(cover!=null)g.DrawImage(cover,34,76,227,152);
            else{Art.Box(g,accent,34,76,227,152,14);Art.Plane(g,110,115,65,false);}
            using(var b=new LinearGradientBrush(new Point(0,124),new Point(0,229),Art.A(0,Art.C(0x211530)),Art.A(237,Art.C(0x211530))))g.FillRectangle(b,34,125,227,104);
            g.Restore(state);
        }
        Art.Box(g,Color.FromArgb(177,37,28,60),45,87,105,25,13);
        Art.Box(g,status=="独立播放"?Art.C(0x85E0D5):Art.C(0xE3C7FC),55,96,7,7,4);
        Art.Text(g,status,69,87,80,25,11.5f,Color.White);
        Art.Text(g,shown.Title,49,163,200,34,shown.Title.Length>10?16:20,Color.White,true);
        Art.Text(g,shown.Supported?shown.Source+"    /    "+shown.Kind:"可导入图片、动图或视频",50,193,206,22,12,Art.C(0xF4EBFF));
        bool libraryHot=Area(g,34,76,227,152,shown.Title+" · 打开壁纸库",app.ShowLibrary);
        Art.Box(g,libraryHot?accent:Color.FromArgb(172,37,28,60),171,87,79,25,13);
        Art.Text(g,shown.Supported?"更换壁纸":"壁纸库",171,87,79,25,11.5f,Color.White,true,1);
        if(Area(g,37,232,222,43,"关闭后释放壁纸内存，下次启动沿用此选项",delegate{app.SetScene(!app.SceneActive);}))Art.Box(g,Art.C(0xF8F6FF),37,232,222,43,9);
        Art.Text(g,"独立动态壁纸",43,232,165,43,14,ink);
        Switch(g,215,243,app.SceneActive);
        if(!shown.Supported&&!app.Switching){
            Button(g,42,280,210,"选择或导入壁纸",app.Policy.Hint,app.ShowLibrary,true);
        }else{
            Button(g,42,280,111,app.PlaybackText,app.Policy.Blocked?app.Policy.Hint:"由 "+Brand.Name+" 直接播放本地场景",app.Playback,true);
            if(shown.Supported)Button(g,161,280,91,"打开目录","打开当前壁纸所在的文件夹",app.OpenFolder);
        }

        TransparencyCard(g);

        Art.Box(g,Color.White,288,65,381,424,20);
        Art.Text(g,"桌面布局",314,73,125,35,16,ink,true);
        bool lockOn=Area(g,525,73,120,34,"锁定后，桌面组件不能被意外拖动",delegate{s.Lock=!s.Lock;app.Persist();});
        Art.Text(g,s.Lock?"\uE72E":"\uE785",545,73,22,34,14,s.Lock||lockOn?accent:muted,false,1,"Segoe MDL2 Assets");
        Art.Text(g,s.Lock?"已锁定":"锁定位置",565,73,75,34,12.5f,s.Lock||lockOn?accent:muted,false,2);
        Component(g,109,Widget.Clock,"时钟与日期",s.Clock);
        Option(g,345,148,106,"本周日历",s.Calendar,s.Clock,delegate{s.Calendar=!s.Calendar;});
        Option(g,455,148,162,"处理器与内存",s.Meters,s.Clock,delegate{s.Meters=!s.Meters;});
        Art.Line(g,line,314,181,643,181,1);
        Component(g,192,Widget.Moon,"月相与星空",s.Moon);
        Art.Line(g,line,314,237,643,237,1);
        Component(g,249,Widget.Dock,"快捷启动栏",true);
        Option(g,345,288,145,"显示图标名称",s.DockLabels,true,delegate{s.DockLabels=!s.DockLabels;});
        if(Area(g,524,287,121,31,"多选桌面项目、程序、文件或文件夹",app.AddLink))Art.Box(g,line,524,287,121,31,9);
        Art.Text(g,"＋ 批量添加",524,287,119,31,12.5f,accent,false,2);
        Art.Line(g,line,314,324,643,324,1);
        Component(g,334,Widget.Island,"灵动岛",s.Island);
        Art.Line(g,line,314,378,643,378,1);
        IconRow(g);
        Art.Line(g,line,314,426,643,426,1);
        Art.Text(g,"卡片配色",316,434,76,45,14,ink);
        Art.Box(g,Art.C(0xF2F0F8),392,438,254,37,11);
        for(int i=0;i<CardPalette.Count;i++){
            var palette=CardPalette.For((CardTheme)i);
            int x=395+i*62;
            bool selected=s.Theme==palette.Theme;
            bool focus=Area(g,x,441,62,31,"切换至"+palette.Name+"配色",delegate{
                if(s.Theme==palette.Theme)return;
                s.Theme=palette.Theme;app.UpdateLayout();
            });
            if(selected||focus)Art.Box(g,selected?Color.White:Art.C(0xFAF9FE),x,441,62,31,9);
            var swatch=palette.Light?palette.End:palette.Start;
            Art.Box(g,palette.Light?Art.A(160,palette.Accent):swatch,x+8,450,13,13,6.5f);
            Art.Box(g,swatch,x+9,451,11,11,5.5f);
            if(selected){
                var tick=palette.Light?palette.Ink:Color.White;
                Art.Line(g,tick,x+11,456,x+14,459,1.5f);
                Art.Line(g,tick,x+14,459,x+18,454,1.5f);
            }
            Art.Text(g,palette.Name,x+22,441,35,31,13,selected?ink:focus?accent:muted,selected,1);
        }
        DrawMeter(g);
        Art.Text(g,app.Policy.Blocked?app.Policy.Hint:"拖动调整位置，右键打开菜单",323,497,232,37,12.5f,muted,false,1);
        bool stop=Area(g,558,497,112,37,Brand.Exit+" 并关闭动态壁纸",app.Exit);
        Art.Text(g,Brand.Exit,558,497,104,37,13,stop?accent:muted,false,2);
    }
}
}
