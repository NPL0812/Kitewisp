using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;

namespace Kite {
// Integrate a damped spring in elapsed time, not in mouse events or frames.
// Retargeting in mid-flight keeps the old velocity so a reversal is continuous.
internal struct DockSpring {
    internal double Target,Value,Velocity;
    internal bool Active {get{return Target!=Value||Velocity!=0;}}
    internal void Advance(double seconds){
        if(seconds<=0||!Active)return;
        const double decay=21,frequency=31;
        double dx=Value-Target,b=(Velocity+decay*dx)/frequency;
        double f=Math.Exp(-decay*seconds),sin=Math.Sin(frequency*seconds),cos=Math.Cos(frequency*seconds);
        double offset=f*(dx*cos+b*sin);
        Velocity=f*frequency*(b*cos-dx*sin)-decay*offset;
        Value=Target+offset;
        if(seconds>.5||(Math.Abs(offset)<.0025&&Math.Abs(Velocity)<.11)){
            Value=Target;Velocity=0;
        }
    }
}
internal sealed class DockRenderer:IDisposable {
    sealed class Tile:IDisposable {
        internal string IconPath;
        internal int Key,X,Left,Right;
        internal float Drawn;
        internal bool Tip;
        internal DockSpring Spring;
        internal Bitmap Rest,Large;
        public void Dispose(){
            if(Rest!=null){Rest.Dispose();Rest=null;}
            if(Large!=null){Large.Dispose();Large=null;}
        }
    }
    Tile[] tiles;
    Bitmap plate;
    DockPage page;
    float scale;
    int center;
    Color ink;
    CardPalette palette;
    bool dirty,fullPaint;
    double last;
    internal bool Active {get;private set;}
    internal const int HintDelay=480;
    int Px(float value){return (int)Math.Round(value*scale);}
    int At(float value){return Px(value+Art.Margin);}
    // Resting and fully magnified icons are each sampled once from the shell
    // artwork. No filesystem or text operations occur in the animation loop.
    static Bitmap Sprite(Bitmap source,string name,int size){
        var image=new Bitmap(size,size,PixelFormat.Format32bppPArgb);
        try{
            using(var g=Graphics.FromImage(image)){
                Art.Quality(g);
                if(source==null)Art.DrawIcon(g,null,name,0,0,size);
                else if(source.Width==size&&source.Height==size)g.DrawImageUnscaled(source,0,0);
                else using(var edge=new ImageAttributes()){
                    edge.SetWrapMode(WrapMode.TileFlipXY);
                    g.DrawImage(source,new Rectangle(0,0,size,size),0,0,source.Width,source.Height,GraphicsUnit.Pixel,edge);
                }
            }
            return image;
        }catch{image.Dispose();throw;}
    }
    internal void Prepare(Bitmap output,Preferences prefs,DockView view,float scaling){
        if(plate!=null&&page==view.Page&&palette==prefs.Palette&&scale==scaling&&plate.Size==output.Size){
            foreach(var tile in tiles)tile.Spring=default(DockSpring);
            Active=false;fullPaint=dirty=true;Render(output,0);
            return;
        }
        Tile[] previous=tiles!=null&&page!=null&&scale==scaling&&page.Labels==view.Page.Labels?tiles:null;
        if(previous!=null)tiles=null;
        Dispose();
        try{
            page=view.Page;scale=scaling;palette=prefs.Palette;center=page.Labels?42:41;
            ink=palette.DockInk;
            int count=page.Last-page.First;
            tiles=new Tile[count+2+(page.Paged?2:0)];
            plate=new Bitmap(output.Width,output.Height,PixelFormat.Format32bppPArgb);
            var shape=new CardShape(plate.Size,scale,true);
            using(var g=Graphics.FromImage(plate)){
                shape.Begin(g,palette.Base);
                Art.Quality(g);g.ScaleTransform(scale,scale);g.TranslateTransform(Art.Margin,Art.Margin);
                Art.Frame(g,page.Width,page.Height,palette,true);
                if(page.Count>0)Art.Line(g,Art.A(55,ink),page.Tools+5,16,page.Tools+5,page.Height-16,1);
                if(page.Paged){
                    int pages=(page.Count+page.Capacity-1)/page.Capacity;
                    float track=Math.Min(90,page.Tools-60),left=(page.Tools+12-track)/2f;
                    float length=Math.Max(7,track/pages);
                    Art.Box(g,Art.A(50,ink),left,page.Height-6,track,2,1);
                    Art.Box(g,Art.A(208,ink),left+(track-length)*(page.First/page.Capacity)/(pages-1),page.Height-6,length,2,1);
                }
                g.ResetTransform();g.PixelOffsetMode=PixelOffsetMode.Default;
                g.TextRenderingHint=TextRenderingHint.AntiAliasGridFit;g.TextContrast=4;
                var tools=Art.Tools;
                var font=tools.GetFont("Microsoft YaHei UI",Math.Max(12,Px(13.6f)),false);
                var small=tools.GetFont("Microsoft YaHei UI",Math.Max(12,Px(12.9f)),false);
                var latin=tools.GetFont("Segoe UI",Math.Max(12,Px(13.2f)),false);
                var format=tools.Format;
                format.Alignment=StringAlignment.Center;
                for(int i=0;i<tiles.Length;i++){
                    int key=i<count?page.First+i:i==count?DockPage.Add:i==count+1?DockPage.Settings:i==count+2?DockPage.Prev:DockPage.Next;
                    var t=tiles[i]=new Tile{Key=key,X=page.X(key),Tip=true};
                    // Include the maximum lift highlight, spring overshoot and
                    // bicubic fringe. An unchanged neighbour can overlap this band.
                    int radius=Px(i<count?page.Cell*.5f:27)+3;
                    t.Left=At(t.X)-radius;t.Right=At(t.X)+radius;
                    if(key==DockPage.Prev||key==DockPage.Next)continue;
                    string name=key==DockPage.Add?"添加":key==DockPage.Settings?Brand.Name:DockItems.Name(prefs.Links[key]);
                    if(i<count){
                        string link=prefs.Links[key];
                        if(previous!=null){
                            for(int j=0;j<previous.Length;j++){
                                var old=previous[j];
                                if(old!=null&&old.Rest!=null&&old.Large!=null&&old.IconPath==link){
                                    t.Rest=old.Rest;t.Large=old.Large;t.IconPath=link;
                                    old.Rest=old.Large=null;
                                    break;
                                }
                            }
                        }
                        if(t.Rest==null){
                            using(var source=view.ReadIcon(key)){
                                t.Rest=Sprite(source,name,Px(48));
                                t.Large=Sprite(source,name,Px(page.Labels?58:54));
                                // Retry a missing icon on the next rebuild, never on hover.
                                if(source!=null)t.IconPath=link;
                            }
                        }
                    }
                    if(!page.Labels)continue;
                    // Draw on the physical pixel grid. Keeping the caption on the
                    // static layer prevents subpixel shimmer as the artwork lifts.
                    int width=Px(i<count?page.Cell-4:62);
                    var bounds=new Rectangle(At(t.X)-width/2,At(79)-Px(12),width,Px(24));
                    bool english=true;
                    foreach(char ch in name)if(ch>127){english=false;break;}
                    var fit=key==DockPage.Settings?tools.GetFont("Segoe UI",Math.Max(1,Px(13.2f)),false):
                        g.MeasureString(name,font,4096,format).Width<=width?font:english?latin:small;
                    t.Tip=g.MeasureString(name,fit,4096,format).Width>width;
                    format.Alignment=StringAlignment.Center;
                    g.DrawString(name,fit,tools.Brush(ink),bounds,format);
                }
            }
            shape.Finish(plate);
            fullPaint=dirty=true;Render(output,0);
        }finally{
            if(previous!=null)foreach(var old in previous)if(old!=null)old.Dispose();
        }
    }
    internal bool NeedsTip(int key){
        if(tiles!=null)foreach(var t in tiles)if(t.Key==key)return t.Tip;
        return false;
    }
    internal float Level(int key){
        if(tiles!=null)foreach(var t in tiles)if(t.Key==key)return Level(t);
        return 0;
    }
    static float Level(Tile tile){return (float)Math.Max(0,Math.Min(1.15,tile.Spring.Value));}
    void Advance(double now){
        if(!Active){last=now;return;}
        double elapsed=Math.Max(0,(now-last)*.001);last=now;
        if(elapsed<=0)return;
        Active=false;dirty=true;
        foreach(var t in tiles){
            t.Spring.Advance(elapsed);
            Active|=t.Spring.Active;
        }
    }
    internal void Focus(int key,double now){
        Aim(key<0?float.NaN:page.X(key),key,now,true);
    }
    internal void Aim(float x,int key,double now,bool exact=false){
        if(tiles==null)return;
        Advance(now);
        foreach(var t in tiles){
            double weight=key==t.Key?1:0;
            if(!exact&&!float.IsNaN(x)&&t.Rest!=null&&x>=page.X(page.First)-page.Cell*.5f&&x<=page.X(page.Last-1)+page.Cell*.5f){
                // Continuous influence spans the nearest icon and its neighbours.
                double u=Math.Min(1,Math.Max(0,(Math.Abs(t.X-x)/page.Cell-.12)/1.33));
                weight=1-u*u*(3-2*u);
            }
            t.Spring.Target=weight;
            Active|=t.Spring.Active;
        }
    }
    internal bool Render(Bitmap output,double now){
        if(plate==null)return false;
        Advance(now);
        if(!dirty)return false;
        dirty=false;
        int left=output.Width,right=0;
        if(fullPaint){left=0;right=output.Width;fullPaint=false;}
        else foreach(var tile in tiles){
            if(tile.Drawn==Level(tile))continue;
            left=Math.Min(left,tile.Left);
            right=Math.Max(right,tile.Right);
        }
        if(left>=right)return false;
        using(var g=Graphics.FromImage(output)){
            if(left>0||right<output.Width)g.SetClip(new Rectangle(left,0,right-left,output.Height));
            // Copy the edge alpha exactly. SourceOver here would make the
            // corners increasingly opaque with every animation frame.
            g.CompositingMode=CompositingMode.SourceCopy;
            g.DrawImageUnscaled(plate,0,0);
            g.CompositingMode=CompositingMode.SourceOver;
            Art.Quality(g);
            foreach(var item in tiles){
                if(item.Left>=right||item.Right<=left)continue;
                float level=Level(item);
                item.Drawn=level;
                if(item.Rest!=null)DrawItem(g,item,level);
                else DrawTool(g,item,level);
            }
        }
        return true;
    }
    void DrawItem(Graphics g,Tile tile,float level){
        int x=At(tile.X);
        float y=(Art.Margin+center-8*level)*scale;
        float size=(48+(page.Labels?10:6)*level)*scale;
        if(level>.01f){
            var tone=palette.Hover;
            int opacity=(int)(level*(palette.Light?31:36));
            int w=Px(page.Cell-5);
            Art.Box(g,Art.A(opacity,tone),x-w/2,At(2),w,Px(page.Labels?67:76),Px(16));
        }
        if(level==0||level==1){
            var exact=level==0?tile.Rest:tile.Large;
            g.DrawImageUnscaled(exact,x-exact.Width/2,(int)Math.Round(y)-exact.Height/2);
        }else{
            var destination=new RectangleF(x-size/2,y-size/2,size,size);
            g.DrawImage(tile.Large,destination,new RectangleF(0,0,tile.Large.Width,tile.Large.Height),GraphicsUnit.Pixel);
        }
    }
    void DrawTool(Graphics g,Tile t,float level){
        int x=At(t.X);
        if(t.Key==DockPage.Prev||t.Key==DockPage.Next){
            bool next=t.Key==DockPage.Next,enabled=next?page.Last<page.Count:page.First>0;
            int cy=At(page.Height/2),side=next?1:-1;
            if(level>0)Art.Box(g,Art.A((int)(42*level),ink),x-Px(12),cy-Px(18),Px(24),Px(36),Px(10));
            var c=Art.A(enabled?225:65,ink);
            Art.Line(g,c,x-Px(3)*side,cy-Px(6),x+Px(3)*side,cy,2.3f*scale);
            Art.Line(g,c,x-Px(3)*side,cy+Px(6),x+Px(3)*side,cy,2.3f*scale);
            return;
        }
        int y=At(center-7*level);
        float r=Px(21+4*level);
        if(t.Key==DockPage.Add){
            Art.Box(g,Art.A((int)(26+level*37),ink),x-r,y-r,2*r,2*r,r*.62f);
            Art.Line(g,Art.A(236,ink),x-r*.48f,y,x+r*.48f,y,r*.125f);
            Art.Line(g,Art.A(236,ink),x,y-r*.48f,x,y+r*.48f,r*.125f);
        }else{
            int k=(int)(level*28);
            Art.Box(g,Color.FromArgb(119+k,100+k,207+k),x-r,y-r,2*r,2*r,r*.62f);
            Art.Plane(g,x-r*.71f,y-r*.62f,r*1.42f,false);
        }
    }
    public void Dispose(){
        if(plate!=null){plate.Dispose();plate=null;}
        if(tiles!=null){foreach(var t in tiles)if(t!=null)t.Dispose();tiles=null;}
        Active=dirty=false;last=0;
    }
}
}
