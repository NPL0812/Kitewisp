using System;
using System.Collections.Generic;
using System.Drawing;

namespace Kite {
// Plan the entire group before creating any window. All measurements include
// the cards' transparent margins and the island's fully expanded footprint.
internal sealed class WidgetLayout {
    internal struct Slot {
        internal Rectangle Box;
        internal float Scale;
    }
    readonly Slot[] slots=new Slot[4];
    readonly Rectangle[] taken=new Rectangle[4];
    readonly int[] xs=new int[9],ys=new int[9];
    int count;
    int stackY;
    bool stacked;
    internal readonly Rectangle Work;
    internal int DockLimit;
    internal Slot this[Widget widget]{get{return slots[(int)widget];}}
    internal static WidgetLayout ForDesktop(Preferences p,IntPtr host,int reveal){
        var screen=DisplayArea.Primary;
        var icons=p.Moon&&(p.MoonX<0||p.MoonY<0)?WidgetPlacement.Icons(host):null;
        return new WidgetLayout(p,screen.Work,screen.Dpi,reveal,icons);
    }
    internal WidgetLayout(Preferences p,Rectangle work,uint dpi,int reveal,IList<Rectangle> icons=null){
        Work=work;
        float scale=Math.Max(.75f,dpi/96f);
        // Most screens fit the exact saved positions. Try nearby positions
        // before reducing size on unusually small/high-DPI work areas.
        for(int n=0;;n++){
            count=0;
            // Extreme combinations (for example a remote desktop temporarily
            // reporting a tiny work area at 300% DPI) must not abort startup.
            // Reserve enough height to stack all four even at 150% zoom.
            stacked=n==32;stackY=work.Bottom;
            float fit=stacked?Math.Min(work.Width/540f,work.Height/1700f):scale*(float)Math.Pow(.93,n);
            float dock=fit*p.DockZoom/100f;
            DockLimit=(int)(work.Width/dock)-2*Art.Margin-46;
            var page=new DockPage(p.Links.Count,p.DockLabels,DockLimit,reveal);
            if(!Place(Widget.Dock,page.Width+2*Art.Margin,page.Height+2*Art.Margin,dock,p.BarX,p.BarY,.5,1,0,(int)(22*fit),null))continue;
            if(p.Island&&!Place(Widget.Island,IslandFace.Width,IslandFace.Height,fit*p.IslandZoom/100f,p.IslandX,p.IslandY,.5,0,0,(int)Math.Round(14*fit),null))continue;
            int side=(int)(40*fit),top=(int)(49*fit);
            float clock=fit*p.ClockZoom/100f,moon=fit*p.MoonZoom/100f;
            const int card=Art.CardW+Art.Margin*2;
            bool moonRight=p.CardX>=0&&p.CardX<.5;
            // Preserve the top row with a small temporary adjustment when
            // there is almost enough room. Portrait screens wrap instead.
            if(p.Clock&&p.Moon&&p.Island&&p.CardY<.18&&p.MoonY<.18&&p.IslandY<.18){
                Rectangle center=this[Widget.Island].Box;
                int space=Math.Min(center.Left-work.Left,work.Right-center.Right);
                float limit=(space-1f)/card;
                if(limit>=.76f*Math.Max(clock,moon)){
                    clock=Math.Min(clock,limit);moon=Math.Min(moon,limit);
                }
            }
            if(p.Clock&&!Place(Widget.Clock,card,Art.CardH(p)+2*Art.Margin,clock,p.CardX,p.CardY,1,0,side,top,null))continue;
            if(p.Moon&&!Place(Widget.Moon,card,MoonCard.Height+2*Art.Margin,moon,p.MoonX,p.MoonY,moonRight?1:0,0,side,top,icons))continue;
            return;
        }
    }
    static int Anchor(double value,int space,double fallback,int margin){
        if(value>=0)return (int)Math.Round(value*space);
        return Math.Max(0,Math.Min(space,(int)(fallback*space)+(fallback==1?-margin:margin)));
    }
    bool Place(Widget kind,int w,int h,float request,double u,double v,double defaultX,double defaultY,int padX,int padY,IList<Rectangle> icons){
        float scale=Math.Min(request,Math.Min((float)Work.Width/w,(float)Work.Height/h));
        var size=new Size(Math.Min(Work.Width,(int)Math.Ceiling(w*scale)),Math.Min(Work.Height,(int)Math.Ceiling(h*scale)));
        var desired=new Point(Work.Left+Anchor(u,Work.Width-size.Width,defaultX,padX),
                              Work.Top+Anchor(v,Work.Height-size.Height,defaultY,padY));
        if(stacked){
            stackY-=size.Height;
            slots[(int)kind]=new Slot{Box=new Rectangle(desired.X,stackY,size.Width,size.Height),Scale=scale};
            return true;
        }
        if(icons!=null&&(u<0||v<0)){
            var avoid=new List<Rectangle>(icons);
            for(int i=0;i<count;i++)avoid.Add(taken[i]);
            desired=WidgetPlacement.AutoPlace(Work,size,desired,defaultX==1,avoid);
        }
        // A nearest free rectangle touches an obstacle, an edge or the
        // preferred coordinate on each axis. At most three obstacles here.
        xs[0]=desired.X;ys[0]=desired.Y;
        xs[1]=Work.Left;ys[1]=Work.Top;
        xs[2]=Work.Right-size.Width;ys[2]=Work.Bottom-size.Height;
        for(int i=0;i<count;i++){
            xs[3+2*i]=taken[i].Left-size.Width;xs[4+2*i]=taken[i].Right;
            ys[3+2*i]=taken[i].Top-size.Height;ys[4+2*i]=taken[i].Bottom;
        }
        long best=long.MaxValue;
        Rectangle result=Rectangle.Empty;
        int len=3+2*count;
        for(int j=0;j<len&&best!=0;j++)for(int i=0;i<len&&best!=0;i++){
            var box=new Rectangle(xs[i],ys[j],size.Width,size.Height);
            if(!Work.Contains(box))continue;
            int k=0;while(k<count&&!taken[k].IntersectsWith(box))k++;
            if(k!=count)continue;
            long dx=box.Left-desired.X,dy=box.Top-desired.Y;
            long cost=dx*dx+dy*dy;
            if(cost<best){best=cost;result=box;}
        }
        if(best==long.MaxValue)return false;
        taken[count++]=result;
        slots[(int)kind]=new Slot{Box=result,Scale=scale};
        return true;
    }
}
}
