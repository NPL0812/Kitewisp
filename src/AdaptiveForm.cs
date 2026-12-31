using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Kite {
// Resize from the original design dimensions every time. Repeated DPI changes
// must never multiply rounded button positions or shrink a window permanently.
internal abstract class AdaptiveForm : Form {
    [DllImport("user32.dll")]static extern bool AdjustWindowRectExForDpi(ref Win.Bounds rect,int style,bool menu,int ex,uint dpi);
    int designW,designH;
    float applied;
    bool resizing,restore;
    protected abstract void ScaleContent(float scale);
    protected void FitInitially(int width,int height){
        designW=width;designH=height;
        FitToDisplay(DisplayArea.Primary);
    }
    internal static float FitScale(Size size,Size chrome,DisplayArea screen){
        float availableX=(screen.Work.Width-chrome.Width-24f)/size.Width;
        float availableY=(screen.Work.Height-chrome.Height-30f)/size.Height;
        return Math.Max(.1f,Math.Min(screen.Dpi/96f,Math.Min(availableX,availableY)));
    }
    internal static Point KeepInside(Point position,Size size,Rectangle work){
        return new Point(Math.Max(work.Left,Math.Min(work.Right-size.Width,position.X)),
                         Math.Max(work.Top,Math.Min(work.Bottom-size.Height,position.Y)));
    }
    internal void FitToDisplay(DisplayArea target,Point? suggested=null){
        if(resizing||designW==0||IsDisposed||Disposing||target.Work.Width<100||target.Work.Height<100)return;
        if(WindowState==FormWindowState.Minimized){restore=true;return;}
        resizing=true;
        try{
            var chrome=Size.Empty;
            if(FormBorderStyle!=FormBorderStyle.None){
                var cp=CreateParams;
                var rect=new Win.Bounds();
                if(AdjustWindowRectExForDpi(ref rect,cp.Style,false,cp.ExStyle,target.Dpi))
                    chrome=new Size(rect.right-rect.left,rect.bottom-rect.top);
                else chrome=Size-ClientSize;
            }
            float scale=FitScale(new Size(designW,designH),chrome,target);
            var size=new Size((int)Math.Round(designW*scale),(int)Math.Round(designH*scale));
            if(scale!=applied||ClientSize!=size){
                SuspendLayout();
                try{
                    ClientSize=size;
                    ScaleContent(scale);
                    applied=scale;
                }finally{ResumeLayout(true);}
                Invalidate(true);
            }
            if(Visible||suggested.HasValue)Location=KeepInside(suggested??Location,Size,target.Work);
        }finally{resizing=false;}
    }
    protected override void OnShown(EventArgs e){
        base.OnShown(e);
        if(!IsDisposed)FitToDisplay(DisplayArea.At(Handle));
    }
    protected override void WndProc(ref Message m){
        const int DpiChanged=0x02E0,DisplayChanged=0x007E,SettingsChanged=0x001A,ExitMove=0x0232;
        bool dpi=m.Msg==DpiChanged&&m.LParam!=IntPtr.Zero;
        var r=dpi?(Win.Bounds)Marshal.PtrToStructure(m.LParam,typeof(Win.Bounds)):new Win.Bounds();
        base.WndProc(ref m);
        if(resizing||designW==0||!IsHandleCreated||Disposing||IsDisposed)return;
        if(dpi){
            var target=DisplayArea.At(new Point((r.left+r.right)/2,(r.top+r.bottom)/2));
            target.Dpi=(uint)(m.WParam.ToInt64()&65535);
            FitToDisplay(target,new Point(r.left,r.top));
        }else if(m.Msg==DisplayChanged||m.Msg==SettingsChanged||m.Msg==ExitMove||
                 (restore&&m.Msg==5&&WindowState!=FormWindowState.Minimized)){
            restore=false;FitToDisplay(DisplayArea.At(Handle));
        }
    }
}
}
