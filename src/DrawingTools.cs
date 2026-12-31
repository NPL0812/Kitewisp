using System;
using System.Drawing;
using System.Drawing.Drawing2D;
namespace Kite {
// Borrowed only for synchronous drawing on the UI thread. Each object has a
// fixed owner and is disposed on eviction or when the desk closes.
internal sealed class DrawingTools:IDisposable {
    internal const int FontLimit=32,IdleMs=90000;
    struct Slot {
        internal string Face;
        internal float Size;
        internal bool Bold;
        internal Font Value;
        internal int Used;
        internal long Order;
    }
    readonly Slot[] fonts=new Slot[FontLimit];
    readonly SolidBrush brush=new SolidBrush(Color.Black);
    readonly Pen pen=new Pen(Color.Black,1){StartCap=LineCap.Round,EndCap=LineCap.Round};
    internal readonly GraphicsPath BoxPath=new GraphicsPath();
    internal readonly StringFormat Format=StringFormat.GenericTypographic;
    long counter;
    internal DrawingTools(){
        Format.LineAlignment=StringAlignment.Center;
        Format.FormatFlags=StringFormatFlags.NoWrap;
        Format.Trimming=StringTrimming.EllipsisCharacter;
    }
    internal Font GetFont(string face,float size,bool bold){
        int index=0;
        for(int i=0;i<fonts.Length;i++){
            if(fonts[i].Value!=null&&fonts[i].Size==size&&fonts[i].Bold==bold&&fonts[i].Face==face){
                fonts[i].Used=Environment.TickCount;fonts[i].Order=++counter;
                return fonts[i].Value;
            }
            if(fonts[i].Order<fonts[index].Order)index=i;
        }
        var value=new Font(face,size,bold?FontStyle.Bold:FontStyle.Regular,GraphicsUnit.Pixel);
        Release(index);
        fonts[index]=new Slot{Face=face,Size=size,Bold=bold,Value=value,Used=Environment.TickCount,Order=++counter};
        return value;
    }
    internal SolidBrush Brush(Color c){brush.Color=c;return brush;}
    internal Pen LinePen(Color c,float width){pen.Color=c;pen.Width=width;return pen;}
    void Release(int index){
        if(fonts[index].Value==null)return;
        fonts[index].Value.Dispose();
        fonts[index]=default(Slot);
    }
    internal void Trim(int now){
        for(int i=0;i<fonts.Length;i++)
            if(fonts[i].Value!=null&&unchecked((uint)(now-fonts[i].Used))>=IdleMs)Release(i);
    }
    internal int Count {
        get{int n=0;foreach(var slot in fonts)if(slot.Value!=null)n++;return n;}
    }
    public void Dispose(){
        for(int i=0;i<fonts.Length;i++)Release(i);
        brush.Dispose();pen.Dispose();BoxPath.Dispose();Format.Dispose();
    }
}
}
