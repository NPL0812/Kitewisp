using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Globalization;
using System.Windows.Forms;

namespace Kite {
internal static class Art {
    [ThreadStatic]static DrawingTools tools;
    internal static DrawingTools Tools {get{return tools??(tools=new DrawingTools());}}
    internal static void Trim(int now){if(tools!=null)tools.Trim(now);}
    internal static void ReleaseTools(){if(tools!=null){tools.Dispose();tools=null;}}
    internal static Color C(int hex) {return Color.FromArgb(255,(hex>>16)&255,(hex>>8)&255,hex&255);}
    internal static Color A(int a, Color c){return Color.FromArgb(a,c);}
    internal static GraphicsPath Round(float x,float y,float w,float h,float r) {
        var p=new GraphicsPath();
        AddRound(p,x,y,w,h,r);
        return p;
    }
    static void AddRound(GraphicsPath p,float x,float y,float w,float h,float r){
        float d=Math.Min(r*2,Math.Min(w,h));
        if(d<=0) p.AddRectangle(new RectangleF(x,y,w,h));
        else{
            p.AddArc(x,y,d,d,180,90); p.AddArc(x+w-d,y,d,d,270,90);
            p.AddArc(x+w-d,y+h-d,d,d,0,90); p.AddArc(x,y+h-d,d,d,90,90);
            p.CloseFigure();
        }
    }
    internal static void Box(Graphics g,Color color,float x,float y,float w,float h,float r) {
        if(w<=0||h<=0)return;
        var tool=Tools;
        tool.BoxPath.Reset();AddRound(tool.BoxPath,x,y,w,h,r);
        g.FillPath(tool.Brush(color),tool.BoxPath);
    }
    internal static void Line(Graphics g,Color c,float x,float y,float x1,float y1,float width) {
        g.DrawLine(Tools.LinePen(c,width),x,y,x1,y1);
    }
    internal static void Text(Graphics g,string s,float x,float y,float w,float h,float size,Color c,
        bool bold=false,int align=0,string face="Microsoft YaHei") {
        var tool=Tools;
        tool.Format.Alignment=(StringAlignment)align;
        g.DrawString(s,tool.GetFont(face,size,bold),tool.Brush(c),new RectangleF(x,y,w,h),tool.Format);
    }
    internal static void Plane(Graphics g,float x,float y,float size,bool dark) {
        var state=g.Save();
        g.TranslateTransform(x,y);g.ScaleTransform(size/48f,size/48f);
        Color pale=dark?C(0x8271DE):C(0xCEC3FF);
        Color blue=dark?C(0x51419D):C(0x8DE4FF);
        Color top=dark?C(0x6555B7):Color.White;
        g.FillPolygon(Tools.Brush(pale),new[]{new Point(0,14),new Point(48,1),new Point(13,26),new Point(14,40)});
        g.FillPolygon(Tools.Brush(blue),new[]{new Point(14,40),new Point(18,24),new Point(26,30)});
        g.FillPolygon(Tools.Brush(top),new[]{new Point(0,14),new Point(48,1),new Point(13,21)});
        using(var b=new LinearGradientBrush(new Point(18,15),new Point(39,39),top,dark?pale:C(0xF4C5F5)))
            g.FillPolygon(b,new[]{new Point(18,24),new Point(48,1),new Point(39,39)});
        g.Restore(state);
    }
    internal static void Quality(Graphics g) {
        g.SmoothingMode=SmoothingMode.AntiAlias;g.InterpolationMode=InterpolationMode.HighQualityBicubic;
        g.PixelOffsetMode=PixelOffsetMode.HighQuality;g.TextRenderingHint=TextRenderingHint.AntiAlias;
        g.CompositingQuality=CompositingQuality.HighSpeed;
    }
    internal static Bitmap Logo(int size) {
        Bitmap b=new Bitmap(size,size);
        using(var g=Graphics.FromImage(b)){
            Quality(g);g.ScaleTransform(size/64f,size/64f);
            using(var p=Round(1,1,62,62,17))
            using(var gradient=new LinearGradientBrush(new Point(8,0),new Point(52,64),C(0xB599F7),C(0x5749BF)))g.FillPath(gradient,p);
            Plane(g,10,13,43,false);
        }return b;
    }
    internal static Icon Icon() {
        using(var b=Logo(64)){
            IntPtr pointer=b.GetHicon();
            try{using(var ico=System.Drawing.Icon.FromHandle(pointer))return (Icon)ico.Clone();}
            finally{Win.DestroyIcon(pointer);}
        }
    }
    internal const int Margin=12;
    internal const int CardW=332;
    internal static int CardH(Preferences s){return 127+(s.Calendar?77:0)+(s.Meters?51:0);}
    internal static Bitmap Widget(bool dock,Preferences s,Meter m,DateTime now,float scale,int hover,DockView view) {
        int w=dock?view.Page.Width:CardW,h=dock?view.Page.Height:CardH(s);
        var surface=new Bitmap((int)Math.Ceiling((w+2*Margin)*scale),(int)Math.Ceiling((h+2*Margin)*scale),PixelFormat.Format32bppPArgb);
        DrawWidget(surface,dock,s,m,now,scale,hover,view);
        return surface;
    }
    internal static void DrawWidget(Bitmap surface,bool dock,Preferences s,Meter m,DateTime now,float scale,int hover,DockView view) {
        if(dock){
            using(var preview=new DockRenderer()){
                preview.Prepare(surface,s,view,scale);
                if(hover>=0){preview.Focus(hover,0);preview.Render(surface,1000);}
            }
            return;
        }
        var outline=new CardShape(surface.Size,scale,false);
        using(var g=Graphics.FromImage(surface)){
            outline.Begin(g,s.Light?C(0xF6F3FF):C(0x29233E));
            Quality(g);g.ScaleTransform(scale,scale);g.TranslateTransform(Margin,Margin);
            Frame(g,CardW,CardH(s),s.Light,false);
            PaintClock(g,s,m,now,hover,scale);
        }
        outline.Finish(surface);
    }
    // Align labels to the final device grid. The card artwork stays in
    // design units and can use fractional coordinates for smooth geometry.
    internal static void CardText(Graphics g,float scale,string value,float x,float y,float w,float h,float size,Color color,
        bool bold=false,int align=0,string face="Microsoft YaHei"){
        g.ResetTransform();g.PixelOffsetMode=PixelOffsetMode.Default;
        g.TextRenderingHint=TextRenderingHint.AntiAliasGridFit;g.TextContrast=4;
        Text(g,value,(float)Math.Round((Margin+x)*scale),(float)Math.Round((Margin+y)*scale),
            (float)Math.Round(w*scale),(float)Math.Round(h*scale),Math.Max(1,(float)Math.Round(size*scale,MidpointRounding.AwayFromZero)),
            color,bold,align,face);
        g.PixelOffsetMode=PixelOffsetMode.Half;
        g.ScaleTransform(scale,scale);g.TranslateTransform(Margin,Margin);
    }
    internal static void Frame(Graphics g,int w,int h,bool light,bool dock){
        int r=dock?23:27;
        for(int i=10;i>=1;i--)Box(g,A(2+(10-i)/2,C(0x231442)),-i*.75f,3-i*.75f,w+i*1.5f,h+i*1.5f,r+i);
        using(var p=Round(0,0,w,h,r))
        using(var brush=new LinearGradientBrush(new Point(0,0),new Point(w,h),
            light?A(240,C(0xFFFBFF)):A(222,C(0x302848)),light?A(221,C(0xEEE9FF)):A(202,C(0x211E39))))
        using(var pen=new Pen(A(light?215:88,Color.White),1)){
            g.FillPath(brush,p);g.DrawPath(pen,p);
        }
    }
    static void PaintClock(Graphics g,Preferences s,Meter m,DateTime now,int hover,float scale) {
        Color ink=s.Light?C(0x2F2847):Color.White;
        Color dim=s.Light?C(0x685D82):C(0xE3DAF6);
        Color pop=s.Light?C(0x7060BD):C(0xD6C1FF);
        Color line=A(s.Light?28:37,ink);
        const string weekdays="一二三四五六日";
        int day=((int)now.DayOfWeek+6)%7;
        using(var trail=new GraphicsPath())
        using(var pen=new Pen(A(155,pop),1.6f){DashPattern=new float[]{2.1f,3.2f},DashCap=DashCap.Round}){
            trail.AddBezier(222,100,244,101,264,82,246,74);
            trail.AddBezier(246,74,228,66,235,102,263,79);
            trail.AddBezier(263,79,271,73,275,64,276,58);
            g.DrawPath(pen,trail);
        }
        if(hover==0)Box(g,A(36,ink),244,13,70,64,20);
        Plane(g,254,24,49,s.Light);
        Spark(g,233,40,4,pop);Spark(g,291,82,3,dim);Spark(g,217,61,2,pop);
        CardText(g,scale,now.ToString("HH':'mm",CultureInfo.InvariantCulture),20,3,216,85,72,ink,false,0,"Segoe UI Semilight");
        CardText(g,scale,now.ToString("yyyy 年 M 月 d 日",CultureInfo.InvariantCulture)+"   ·   星期"+weekdays[day],25,84,215,25,14,dim);
        int bottom=119;
        if(s.Calendar){
            Line(g,line,24,bottom,CardW-24,bottom,1);
            var monday=now.Date.AddDays(-day);
            for(int i=0;i<7;i++){
                int x=19+42*i;
                Color color=i==day?pop:(i>=5?pop:dim);
                CardText(g,scale,weekdays[i].ToString(),x,bottom+10,42,20,12,color,false,1);
                if(i==day)Box(g,pop,x+6,bottom+34,30,30,15);
                CardText(g,scale,monday.AddDays(i).Day.ToString(),x,bottom+33,42,31,16,i==day?(s.Light?Color.White:C(0x302149)):ink,true,1,"Segoe UI");
            }
            bottom+=77;
        }
        if(s.Meters){
            Line(g,line,24,bottom,CardW-24,bottom,1);
            for(int i=0;i<2;i++){
                int x=25+i*151,v=i==0?m.Cpu:m.Ram;
                CardText(g,scale,i==0?"CPU":"RAM",x,bottom+8,58,19,11,dim,true,0,"Segoe UI");
                CardText(g,scale,v<0?"—":v+"%",x+60,bottom+8,70,19,12,ink,true,2,"Segoe UI");
                Box(g,A(43,ink),x,bottom+33,130,4,2);
                if(v>=0)Box(g,i==0?pop:(s.Light?C(0x268F9F):C(0x90E0DF)),x,bottom+33,1.3f*v,4,2);
            }
        }
    }
    static void Spark(Graphics g,int x,int y,int r,Color c) {
        g.FillPolygon(Tools.Brush(c),new[]{new Point(x,y-r*2),new Point(x+r/2,y-r/2),new Point(x+r*3/2,y),new Point(x+r/2,y+r/2),new Point(x,y+r*2),new Point(x-r/2,y+r/2),new Point(x-r*3/2,y),new Point(x-r/2,y-r/2)});
    }

    internal static void DrawIcon(Graphics g,Bitmap image,string name,float x,float y,float size){
        if(image!=null){
            g.DrawImage(image,new RectangleF(x,y,size,size),new RectangleF(0,0,image.Width,image.Height),GraphicsUnit.Pixel);
            return;
        }
        // Missing desktop targets retain a recognizable initial and remain removable.
        Box(g,C(0x71649A),x+3,y+3,size-6,size-6,size*.22f);
        Text(g,name.Length==0?"?":StringInfo.GetNextTextElement(name),x,y,size,size,size*.45f,Color.White,true,1);
    }
}
}
