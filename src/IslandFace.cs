using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;

namespace Kite {
internal sealed class FocusTimer {
    internal static readonly int[] Presets={5,15,25,45};
    internal int Minutes=25;
    long left=1500000,deadline;
    internal bool Running {get;private set;}
    internal bool Finished {get;private set;}
    internal bool Active {get{return Running||Finished||left!=Minutes*60000L;}}
    internal int Seconds(long now){
        return (int)(((Running?Math.Max(0,deadline-now):left)+999)/1000);
    }
    internal void Reset(int minutes){
        Minutes=minutes;left=minutes*60000L;Running=Finished=false;
    }
    internal bool Check(long now){
        if(!Running||now<deadline)return false;
        left=0;Running=false;Finished=true;return true;
    }
    internal void Toggle(long now){
        // The heartbeat owns completion and the one-shot notification.
        // A pause click in the last fraction of a tick must not consume it.
        if(Running&&now>=deadline)return;
        if(Finished)Reset(Minutes);
        if(Running){left=deadline-now;Running=false;}
        else {deadline=now+left;Running=true;}
    }
}
internal enum IslandAction { None, Expand, Fold, Focus, Music, Toggle, Reset, Previous, MediaToggle, Next, Five, Fifteen, TwentyFive, FortyFive }

internal sealed class IslandFace {
    internal const int SmallWidth=158,SmallHeight=40,Width=348,Height=170;
    internal readonly FocusTimer Timer=new FocusTimer();
    internal readonly IslandMedia Media=new IslandMedia();
    internal bool Music;
    internal IslandAction Hot;
    internal bool PreferMusic {get{return !Timer.Active&&Media.Available;}}
    static readonly string[] Days={"周日","周一","周二","周三","周四","周五","周六"};
    static readonly string[] PresetText={"5 分钟","15 分钟","25 分钟","45 分钟"};
    static readonly Color Ink=Art.C(0xFAFAFD),Sub=Art.C(0xAFB0BB),Mint=Art.C(0x63E6CA),Lilac=Art.C(0xC5B4FF),
        Dim=Art.C(0x50505A),Soft=Art.C(0x202126),Over=Art.C(0x34353D),Black=Art.C(0x060608);
    internal static RectangleF Shape(float fraction){
        float w=SmallWidth+(Width-SmallWidth)*fraction;
        return new RectangleF((Width-w)*.5f,0,w,SmallHeight+(Height-SmallHeight)*fraction);
    }
    internal static Rectangle PhysicalShape(float scale,float fraction){
        var r=Shape(fraction);
        return Rectangle.FromLTRB((int)Math.Round(r.Left*scale),0,(int)Math.Round(r.Right*scale),(int)Math.Round(r.Height*scale));
    }
    internal static int Diameter(float scale,float fraction){return (int)Math.Round((40+18*fraction)*scale);}
    internal static float Curve(double t){
        t=Math.Max(0,Math.Min(1,t));
        // An initially quick expansion, then settle softly at the target.
        return (float)(1-Math.Pow(1-t,3)*(1+1.3*t));
    }
    internal IslandAction Hit(float x,float y,bool opened){
        if(!opened)return IslandAction.Expand;
        if(y<44){
            if(x>=289)return IslandAction.Fold;
            if(x>=16&&x<89)return IslandAction.Focus;
            if(x>=92&&x<165)return IslandAction.Music;
        }
        if(Music){
            if(Media.Available&&y>=121){
                if(x>=87&&x<=138&&Media.CanPrevious)return IslandAction.Previous;
                if(x>=148&&x<=200&&Media.CanToggle)return IslandAction.MediaToggle;
                if(x>=210&&x<=261&&Media.CanNext)return IslandAction.Next;
            }
        }else{
            if(y>=52&&y<=108){
                if(x>=222&&x<=268)return IslandAction.Reset;
                if(x>=277&&x<=329)return IslandAction.Toggle;
            }
            if(!Timer.Running&&y>=120&&y<=155&&x>=19&&x<329){
                int col=(int)(x-19)/79;
                if(x-19-col*79<73)return IslandAction.Five+col;
            }
        }
        return IslandAction.None;
    }
    float factor,dx,dy;
    void DesignUnits(Graphics g){
        g.ResetTransform();g.ScaleTransform(factor,factor);g.TranslateTransform(dx,dy);
        g.PixelOffsetMode=PixelOffsetMode.Half;
    }
    void Text(Graphics g,string s,float x,float y,float w,float h,float size,Color color,bool bold=false,int align=0,bool numeric=false){
        // Hint the glyphs at the final device size even at fractional DPI.
        g.ResetTransform();g.PixelOffsetMode=PixelOffsetMode.Default;
        float pixels=(float)Math.Round(size*factor,MidpointRounding.AwayFromZero);
        Art.Text(g,s,(float)Math.Round((x+dx)*factor),(float)Math.Round((y+dy)*factor),
            (float)Math.Round(w*factor),(float)Math.Round(h*factor),pixels,color,bold,align,numeric?"Segoe UI":"Microsoft YaHei UI");
        DesignUnits(g);
    }
    static void Dot(Graphics g,float x,float y,float r,Color color){
        g.FillEllipse(Art.Tools.Brush(color),x-r,y-r,r*2,r*2);
    }
    static void Arc(Graphics g,Color color,float x,float y,float radius,float pen,float start,float sweep){
        if(sweep>0)g.DrawArc(Art.Tools.LinePen(color,pen),x-radius,y-radius,2*radius,2*radius,start,sweep);
    }
    static void TimerGlyph(Graphics g,float x,float y,Color c,float r){
        Arc(g,c,x,y+1,r,1.6f,-90,360);
        Art.Line(g,c,x,y+1,x+r*.49f,y+1-r*.53f,1.8f);
        Art.Line(g,c,x-2,y-r-2,x+2,y-r-2,1.6f);
    }
    static void Note(Graphics g,float x,float y,float k,Color c){
        Art.Line(g,c,x-3*k,y+3*k,x-3*k,y-5*k,1.8f*k);
        Art.Line(g,c,x-3*k,y-5*k,x+5*k,y-6.5f*k,2.3f*k);
        Art.Line(g,c,x+5*k,y-6.5f*k,x+5*k,y+2*k,1.8f*k);
        Dot(g,x-4.65f*k,y+4*k,2.45f*k,c);Dot(g,x+3.35f*k,y+2.5f*k,2.45f*k,c);
    }
    static void Play(Graphics g,float x,float y,float k,bool pause,Color c){
        if(pause){
            Art.Box(g,c,x-6*k,y-8*k,4.6f*k,16*k,1.7f*k);
            Art.Box(g,c,x+1.4f*k,y-8*k,4.6f*k,16*k,1.7f*k);
        }else{
            using(var p=new GraphicsPath()){
                p.AddLine(x-5*k,y-7*k,x+7*k,y);
                p.AddLine(x+7*k,y,x-5*k,y+7*k);
                p.CloseFigure();
                g.FillPath(Art.Tools.Brush(c),p);
                using(var edge=new Pen(c,2.5f*Math.Abs(k)){LineJoin=LineJoin.Round})g.DrawPath(edge,p);
            }
        }
    }
    static void Rings(Graphics g,float x,float y){
        Arc(g,Art.C(0x7E79FD),x,y,10,3,-76,295);
        Arc(g,Mint,x,y,6,3,-88,232);
        Dot(g,x,y,2,Art.C(0xF9B7D3));
    }
    void Cover(Graphics g,float x,float y,float d){
        if(Media.Cover!=null){
            using(var path=Art.Round(x,y,d,d,d*.23f))
            using(var image=new TextureBrush(Media.Cover,WrapMode.TileFlipXY)){
                image.TranslateTransform(x,y);
                image.ScaleTransform(d/Media.Cover.Width,d/Media.Cover.Height);
                g.FillPath(image,path);
            }
        }else{
            using(var path=Art.Round(x,y,d,d,d*.23f))
            using(var b=new LinearGradientBrush(new PointF(x,y),new PointF(x+d,y+d),Art.C(0xB692FF),Art.C(0x4937B3)))g.FillPath(b,path);
            Note(g,x+d*.5f,y+d*.52f,d/26,Ink);
        }
    }
    void Signal(Graphics g,float x,float y){
        if(!Media.Playing){Play(g,x,y,.65f,true,Lilac);return;}
        for(int i=0;i<5;i++){
            float h=i==1?8:i==3?6:i==2?4:2;
            Art.Line(g,i<3?Lilac:Mint,x+4*i-8,y-h,x+4*i-8,y+h,2.45f);
        }
    }
    internal static string TimeText(int seconds){
        return (seconds/60).ToString("00")+":"+(seconds%60).ToString("00");
    }
    void Small(Graphics g,long now,DateTime clock){
        if(Timer.Active){
            float ratio=Timer.Seconds(now)/(Timer.Minutes*60f);
            Dot(g,24,20,11,Art.C(0x162F2B));
            Arc(g,Mint,24,20,10,2.3f,-90,Timer.Finished?360:ratio*360);
            if(Timer.Finished){
                Art.Line(g,Mint,20,20,23,23,1.7f);Art.Line(g,Mint,23,23,28,17,1.7f);
                Text(g,"专注完成",42,0,96,39,15,Ink,true,1);
            }else{
                Play(g,24,20,.44f,Timer.Running,Mint);
                Text(g,TimeText(Timer.Seconds(now)),42,-1,65,40,19,Ink,true,1,true);
                Text(g,Timer.Running?"专注":"暂停",107,0,40,39,13,Mint,true,1);
            }
        }else if(Media.Available){
            Cover(g,9,7,26);
            Text(g,Media.Title.Length==0?(Media.Playing?"正在播放":"已暂停"):Media.Title,43,0,78,39,13.5f,Ink,true);
            Signal(g,136,20);
        }else{
            Rings(g,24,20);
            Text(g,clock.ToString("HH:mm"),39,-1,62,40,19,Ink,true,1,true);
            Art.Line(g,Art.C(0x3C3D45),106,14,106,26,1.2f);
            Text(g,Days[(int)clock.DayOfWeek],110,0,38,39,13,Sub,true,1);
        }
    }
    void Header(Graphics g,DateTime clock){
        for(int i=0;i<2;i++){
            bool music=i==1,selected=music==Music;
            float x=16+i*76;
            Color active=music?Lilac:Mint;
            bool hot=Hot==(music?IslandAction.Music:IslandAction.Focus);
            if(selected||hot)Art.Box(g,selected?Art.A(38,active):Soft,x,12,73,29,15);
            Color c=selected?active:hot?Ink:Sub;
            if(music)Note(g,x+18,27,.94f,c);else TimerGlyph(g,x+18,26,c,6.1f);
            Text(g,music?"媒体":"专注",x+30,12,34,28,13,c,true,1);
        }
        Text(g,clock.ToString("HH:mm"),217,11,74,29,14,Sub,true,2,true);
        if(Hot==IslandAction.Fold)Dot(g,316,26,14,Over);
        Art.Line(g,Ink,311,28,316,23,1.8f);Art.Line(g,Ink,316,23,321,28,1.8f);
    }
    void Focus(Graphics g,long now){
        int seconds=Timer.Seconds(now);
        float ratio=seconds/(Timer.Minutes*60f);
        Arc(g,Art.C(0x1E3D38),48,81,23,4,-90,360);
        Arc(g,Mint,48,81,23,4,-90,ratio*360);
        TimerGlyph(g,48,80,Mint,9);
        Text(g,TimeText(seconds),84,45,132,65,40,Ink,true,0,true);
        Color reset=Hot==IslandAction.Reset?Over:Soft;
        Dot(g,245,80,20,reset);
        Arc(g,Ink,245,80,7.7f,1.9f,-135,295);
        Art.Line(g,Ink,239,70,239,75,1.8f);Art.Line(g,Ink,239,75,244,75,1.8f);
        Dot(g,303,80,24,Hot==IslandAction.Toggle?Art.C(0xA0FCE8):Mint);
        Play(g,303,80,1.07f,Timer.Running,Black);
        if(Timer.Running){
            Text(g,"专注中",23,119,72,26,13,Mint,true);
            Text(g,Timer.Minutes+" 分钟",241,119,84,26,13,Sub,false,2);
            Art.Box(g,Soft,23,148,302,4,2);
            Art.Box(g,Mint,23,148,302*(1-ratio),4,2);
        }else for(int i=0;i<4;i++){
            bool selected=Timer.Minutes==FocusTimer.Presets[i],hot=Hot==IslandAction.Five+i;
            int x=19+79*i;
            Art.Box(g,hot?Over:selected?Art.C(0x183832):Soft,x,122,73,30,15);
            Text(g,PresetText[i],x,122,73,29,13,selected?Mint:Ink,selected,1);
        }
    }
    void Player(Graphics g,long now){
        if(!Media.Available){
            Cover(g,25,72,55);
            Text(g,Media.Unavailable?"媒体控制暂不可用":"暂无播放内容",96,68,234,32,16,Ink,true);
            Text(g,Media.Unavailable?"点「媒体」重试":"在支持系统媒体控制的应用中播放",96,101,234,24,12.5f,Sub);
            return;
        }
        Cover(g,22,52,49);
        Text(g,Media.Title.Length==0?"媒体播放":Media.Title,83,51,212,26,16,Ink,true);
        Text(g,Media.Artist.Length>0?Media.Artist:Media.Playing?"正在播放":"已暂停",83,77,212,23,13,Sub);
        Signal(g,313,77);
        if(Media.Duration>0&&Media.Duration<86400){
            double t=Media.Position(now);
            Art.Box(g,Over,23,113,302,3.5f,2);
            Art.Box(g,Lilac,23,113,(float)(t*302/Media.Duration),3.5f,2);
            Text(g,TimeText((int)t),23,123,62,26,12,Sub,false,0,true);
            Text(g,TimeText((int)Media.Duration),261,123,64,26,12,Sub,false,2,true);
        }
        for(int i=-1;i<=1;i++){
            int x=174+61*i;
            bool enabled=i==0?Media.CanToggle:i==1?Media.CanNext:Media.CanPrevious;
            bool hot=Hot==(i==0?IslandAction.MediaToggle:i>0?IslandAction.Next:IslandAction.Previous);
            if(hot&&enabled)Dot(g,x,141,18,Over);
            Color c=enabled?Ink:Dim;
            if(i==0)Play(g,x,141,1.1f,Media.Playing,c);
            else{
                Play(g,x-2*i,141,.75f*i,false,c);
                Art.Line(g,c,x+i*6,135,x+i*6,147,2.6f);
            }
        }
    }
    // Draw into a single fixed-size buffer. Only its rounded visible region
    // changes while opening, so the rest of the desktop keeps receiving input.
    internal void Draw(Bitmap bitmap,float scale,float amount,long now,DateTime clock){
        using(var g=Graphics.FromImage(bitmap)){
            g.Clear(Color.Transparent);Art.Quality(g);
            g.TextRenderingHint=TextRenderingHint.AntiAliasGridFit;g.TextContrast=4;
            factor=scale;
            var r=Shape(amount);
            var pixels=PhysicalShape(scale,amount);
            float radius=Diameter(scale,amount)*.5f;
            Art.Box(g,Black,pixels.X,pixels.Y,pixels.Width,pixels.Height,radius);
            // During a transition the full-size controls can extend beyond the
            // pill. Keep them and the fade inside its opaque core only.
            bool moving=amount>0&&amount<1;
            if(moving){
                using(var interior=Art.Round(pixels.X+2,2,pixels.Width-4,pixels.Height-4,radius-2))
                    g.SetClip(interior);
            }
            if(amount<.52f){
                dx=(Width-SmallWidth)*.5f;dy=(r.Height-SmallHeight)*.18f;
                DesignUnits(g);
                Small(g,now,clock);
            }else{
                dx=0;dy=(r.Height-Height)*.24f;
                DesignUnits(g);
                Header(g,clock);
                if(Music)Player(g,now);else Focus(g,now);
            }
            g.ResetTransform();
            if(moving){
                int shade=(int)(255*Math.Min(1,amount<.52f?amount/.44f:(1-amount)/.48f));
                g.FillRectangle(Art.Tools.Brush(Art.A(shade,Black)),pixels);
                g.ResetClip();
            }
            float stroke=Math.Max(1,(float)Math.Round(scale));
            using(var edge=Art.Round(pixels.X+stroke,stroke,pixels.Width-2*stroke,pixels.Height-2*stroke,radius-stroke))
                g.DrawPath(Art.Tools.LinePen(Art.C(0x303037),stroke),edge);
        }
    }
}
}
