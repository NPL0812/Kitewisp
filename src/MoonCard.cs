using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;

namespace Kite {
// Low-order solar/lunar longitude terms give a decorative phase estimate.
// The calendar date is local. All observers use the same UTC instant for light.
internal struct MoonPhase {
    internal double Angle;
    internal double Fraction {get{return .5-.5*Math.Cos(Angle*Math.PI/180);}}
    internal string Name {
        get{
            if(Angle<8||Angle>=352)return "新月";
            if(Angle<82)return "蛾眉月";
            if(Angle<98)return "上弦月";
            if(Angle<172)return "盈凸月";
            if(Angle<188)return "满月";
            if(Angle<262)return "亏凸月";
            if(Angle<278)return "下弦月";
            return "残月";
        }
    }
    static double Sin(double degrees){return Math.Sin(degrees*Math.PI/180);}
    internal static MoonPhase At(DateTime time){
        double days=(time.ToUniversalTime()-new DateTime(2000,1,1,12,0,0,DateTimeKind.Utc)).TotalDays;
        double d=297.8501921+12.19074912*days;
        double sun=357.5291092+.98560028*days;
        double moon=134.9633964+13.06499295*days;
        double lat=93.272095+13.22935024*days;
        double angle=d+6.289*Sin(moon)+1.274*Sin(2*d-moon)+.658*Sin(2*d)
            +.214*Sin(2*moon)-2.101*Sin(sun)-.114*Sin(2*lat)-.059*Sin(2*d-2*moon)
            -.057*Sin(2*d-sun-moon)+.053*Sin(2*d+moon)+.046*Sin(2*d-sun)
            +.041*Sin(sun-moon)-.035*Sin(d)-.031*Sin(sun+moon)-.020*Sin(2*sun);
        return new MoonPhase{Angle=(angle%360+360)%360};
    }
    static readonly ChineseLunisolarCalendar Lunar=new ChineseLunisolarCalendar();
    internal static string DateLabel(DateTime date){
        if(date<Lunar.MinSupportedDateTime||date>Lunar.MaxSupportedDateTime)return "今日月相";
        int m=Lunar.GetMonth(date),day=Lunar.GetDayOfMonth(date),leap=Lunar.GetLeapMonth(Lunar.GetYear(date));
        string prefix=leap==m?"闰":"";
        if(leap>0&&m>=leap)m--;
        string text=day==10?"初十":day==20?"二十":day==30?"三十":
            (day<10?"初":day<20?"十":"廿")+"一二三四五六七八九"[day%10-1];
        return "农历"+prefix+"正二三四五六七八九十冬腊"[m-1]+"月"+text;
    }
}

internal static class MoonCard {
    internal const int Height=204;
    const int Width=Art.CardW;
    static Color C(int rgb){return Art.C(rgb);}
    static Color A(int alpha,Color color){return Art.A(alpha,color);}
    static void Dot(Graphics g,float x,float y,float r,Color color){
        g.FillEllipse(Art.Tools.Brush(color),x-r,y-r,2*r,2*r);
    }
    static void Glow(Graphics g,float x,float y,float r,Color color){
        using(var shape=new GraphicsPath()){
            shape.AddEllipse(x-r,y-r,2*r,2*r);
            using(var glow=new PathGradientBrush(shape)){
                glow.CenterColor=color;glow.SurroundColors=new[]{A(0,color)};
                g.FillPath(glow,shape);
            }
        }
    }
    static void Star(Graphics g,float x,float y,float r,Color color){
        var state=g.Save();g.TranslateTransform(x,y);g.ScaleTransform(.82f*r,r);
        using(var p=new GraphicsPath()){
            p.AddBezier(0,-1,.12f,-.21f,.15f,-.14f,1,0);
            p.AddBezier(1,0,.15f,.14f,.12f,.21f,0,1);
            p.AddBezier(0,1,-.12f,.21f,-.15f,.14f,-1,0);
            p.AddBezier(-1,0,-.15f,-.14f,-.12f,-.21f,0,-1);
            g.FillPath(Art.Tools.Brush(color),p);
        }
        g.Restore(state);
    }
    static void Sky(Graphics g,bool light){
        using(var b=new LinearGradientBrush(new Point(0,0),new Point(0,Height),Color.White,Color.Black)){
            var blend=new ColorBlend(5);
            blend.Positions=new[]{0f,.36f,.64f,.84f,1f};
            blend.Colors=light?new[]{C(0xC6C9F9),C(0xE7E4FF),C(0xFBEEFF),C(0xFFDAD8),C(0xB6B9F0)}:
                new[]{C(0x201D40),C(0x2C2852),C(0x494074),C(0xA784BD),C(0x704F9D)};
            b.InterpolationColors=blend;
            g.FillRectangle(b,0,0,Width,Height);
        }
        var random=new Random(2811);
        Color star=light?C(0x6051B6):C(0xE0E6FF);
        for(int i=0;i<127;i++){
            float x=random.Next(Width),y=random.Next(166);
            if(x>166&&x<306&&y>27&&y<126)continue;
            Dot(g,x,y,random.Next(3,10)/10f,A(random.Next(45,186),star));
        }
        // Cassiopeia's five stars drawn as a small W.
        var points=new[]{new PointF(232,16),new PointF(249,28),new PointF(265,15),new PointF(283,28),new PointF(305,11)};
        using(var pen=new Pen(A(100,star),.75f))g.DrawLines(pen,points);
        for(int i=0;i<points.Length;i++){
            var p=points[i];
            Glow(g,p.X,p.Y,5,A(95,star));Dot(g,p.X,p.Y,i==2?2:1.3f,star);
        }
        Star(g,265,15,5,light?Color.White:C(0xFFF7E6));
        Star(g,34,43,5,star);Star(g,20,109,3,star);
        Star(g,145,37,8,light?Color.White:C(0xDDD3FF));
        Star(g,155,48,3,star);Star(g,311,94,5,star);
        Star(g,158,110,4,light?Color.White:C(0xFFE6C7));
        using(var tail=new LinearGradientBrush(new Point(202,6),new Point(165,28),A(0,star),star))
        using(var pen=new Pen(tail,1.1f))g.DrawLine(pen,202,6,165,28);
        Dot(g,165,28,1.25f,star);
    }
    static void Disc(Graphics g,MoonPhase phase,bool light){
        const float r=49;
        var state=g.Save();g.TranslateTransform(87,81);
        Glow(g,0,0,87,A((int)(55+phase.Fraction*110),light?Color.White:C(0xBDBAFF)));
        using(var orbit=new Pen(A(95,light?C(0x7664B8):C(0xE9DAFF)),.7f)){
            g.DrawArc(orbit,-58,-58,116,116,204,100);
            orbit.DashPattern=new[]{2f,4f};g.DrawArc(orbit,-58,-58,116,116,14,126);
        }
        Dot(g,-53,-24,2,light?C(0x8573B5):C(0xFFDFB1));
        Dot(g,56,15,1.9f,light?C(0x8573B5):C(0xCAEDFF));
        g.RotateTransform(-14);
        var shade=light?C(0x817BBC):C(0x353159);
        Dot(g,0,0,r,shade);
        // Orthographic projection of the lit hemisphere. Mirror the limb
        // after full moon so waxing light is on the right and waning on the left.
        var limb=new PointF[162];
        double sign=phase.Angle<180?1:-1,terminator=1-2*phase.Fraction;
        for(int j=0;j<=80;j++){
            double t=j*Math.PI/80;
            float x=(float)(r*sign*Math.Sin(t)),y=(float)(-r*Math.Cos(t));
            limb[j]=new PointF(x,y);
            limb[161-j]=new PointF((float)(x*terminator),y);
        }
        using(var face=new GraphicsPath()){
            face.AddPolygon(limb);
            using(var b=new LinearGradientBrush(new Point(-28,-45),new Point(30,44),C(0xFFFAE8),light?C(0xFFF2CF):C(0xD0D6FF)))
                g.FillPath(b,face);
            var clip=g.Save();g.SetClip(face,CombineMode.Intersect);
            var maria=light?C(0xC39672):C(0x847BB9);
            // A handful of lunar seas and small craters, stable across phases.
            foreach(var spot in new[]{new Point(-19,-18),new Point(-27,-5),new Point(-11,-13),new Point(10,-19),new Point(19,-10),new Point(26,4),new Point(-25,12)}){
                Dot(g,spot.X,spot.Y,spot.X<0?11:8,A(25,maria));
            }
            var rand=new Random(178);
            using(var rim=new Pen(A(95,Color.White),.75f))
            for(int i=0;i<48;i++){
                int x=rand.Next(-45,45),y=rand.Next(-45,45);
                float size=rand.Next(6,41)/10f;
                if(x*x+y*y>1950)continue;
                Dot(g,x,y,size,A(rand.Next(16,48),maria));
                if(size>2.4f)g.DrawArc(rim,x-size,y-size,2*size,2*size,25,126);
            }
            g.Restore(clip);
        }
        using(var edge=new Pen(A(164,Color.White),.9f))g.DrawEllipse(edge,-r,-r,2*r,2*r);
        g.Restore(state);
    }
    static void Ridge(Graphics g,Color tint,params int[] heights){
        var path=new PointF[heights.Length+2];
        for(int i=0;i<heights.Length;i++)path[i]=new PointF(Width*i/(heights.Length-1f),heights[i]);
        path[heights.Length]=new PointF(Width,Height+1);path[heights.Length+1]=new PointF(0,Height+1);
        using(var b=new SolidBrush(tint))g.FillPolygon(b,path);
    }
    static void Pine(Graphics g,Brush brush,PointF[] points,float x,float y,float h){
        g.FillRectangle(brush,x-h*.023f,y-h*.72f,h*.046f,h*.72f);
        for(int i=0;i<4;i++){
            float top=y-h+h*i*.174f,w=h*(.09f+i*.032f),bottom=top+h*.35f;
            points[0]=new PointF(x,top);points[1]=new PointF(x-w,bottom);
            points[2]=new PointF(x,bottom-h*.05f);points[3]=new PointF(x+w,bottom);
            g.FillPolygon(brush,points);
        }
    }
    static void Landscape(Graphics g,bool light){
        Ridge(g,light?C(0xC2B8E8):C(0x74649C),131,142,139,154,148,158,142,136,148,152,145,157,141,129,140,132,122);
        Ridge(g,light?C(0xA59CD6):C(0x50457C),145,154,160,154,165,171,160,152,163,167,161,151,157,149,151,139,132);
        Ridge(g,light?C(0x847FC0):C(0x393466),158,165,167,178,182,175,168,174,177,172,162,159,161,150,153);
        var near=light?C(0x575589):C(0x211F42);
        Ridge(g,near,166,175,180,188,192,194,192,189,186,179,173,170,168,160,154);
        var random=new Random(606);
        var points=new PointF[4];
        using(var b=new SolidBrush(near)){
            for(int x=0;x<Width;x+=random.Next(4,10)){
                float dist=Math.Abs(x-137)/195f;
                if(x>204&&x<244||dist<.25f)continue;
                Pine(g,b,points,x,204-42*dist,random.Next(9,28)*dist);
            }
            Pine(g,b,points,17,184,52);Pine(g,b,points,32,189,39);Pine(g,b,points,53,196,31);
            Pine(g,b,points,286,176,47);Pine(g,b,points,303,171,35);Pine(g,b,points,318,165,52);
            g.FillRectangle(b,212,166,21,14);
            g.FillPolygon(b,new[]{new Point(208,168),new Point(220,157),new Point(228,157),new Point(237,168)});
            g.FillRectangle(b,228,155,2,8);
        }
        Glow(g,220,171,18,A(103,C(0xFFC58C)));
        using(var pane=new SolidBrush(C(0xFFE4A1))){
            g.FillRectangle(pane,216,169,2,4);g.FillRectangle(pane,219,169,2,4);g.FillRectangle(pane,227,169,2,3);
        }
        using(var smoke=new Pen(A(123,Color.White),1.2f))
            g.DrawBezier(smoke,229,153,219,148,240,145,230,139);
        for(int i=0;i<12;i++)Dot(g,random.Next(75,195),random.Next(171,192),.8f,A(173,C(0xFFE1A7)));
    }
    internal static void Draw(Bitmap surface,bool light,DateTime now,float scale){
        var phase=MoonPhase.At(now);
        var outline=new CardShape(surface.Size,scale,false);
        using(var g=Graphics.FromImage(surface)){
            outline.Begin(g,light?C(0xE7E4FF):C(0x29233E));
            Art.Quality(g);g.ScaleTransform(scale,scale);g.TranslateTransform(Art.Margin,Art.Margin);
            using(var frame=Art.Round(0,0,Width,Height,27)){
                Sky(g,light);Disc(g,phase,light);Landscape(g,light);
                Color ink=light?C(0x38325F):C(0xFFFDF9),dim=light?C(0x554D81):C(0xDDD9FE);
                Art.CardText(g,scale,MoonPhase.DateLabel(now),159,36,153,24,13,dim,false,1);
                Art.CardText(g,scale,phase.Name,156,55,159,52,31,ink,true,1);
                Art.CardText(g,scale,"亮面约占 "+Math.Round(phase.Fraction*100)+"%",156,103,159,24,13,dim,false,1);
                using(var edge=new Pen(A(95,Color.White),1))g.DrawPath(edge,frame);
            }
        }
        outline.Finish(surface);
    }
}
}
