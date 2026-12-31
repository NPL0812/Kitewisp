using System;
using System.Drawing;
using System.Text;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Windows.Forms;
using ComData=System.Runtime.InteropServices.ComTypes.IDataObject;

namespace Kite {
[ComVisible(true),Guid("00000122-0000-0000-C000-000000000046"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
public interface IFileDropTarget {
    [PreserveSig]int DragEnter([MarshalAs(UnmanagedType.Interface)]ComData data,int flags,long point,ref int effect);
    [PreserveSig]int DragOver(int flags,long point,ref int effect);
    [PreserveSig]int DragLeave();
    [PreserveSig]int Drop([MarshalAs(UnmanagedType.Interface)]ComData data,int flags,long point,ref int effect);
}

// File drops only register the original paths. Returning COPY or LINK ensures
// Explorer never treats a pin as a move, even when the user holds Shift.
[ComVisible(true),ClassInterface(ClassInterfaceType.None)]
public sealed class DockDrop : IFileDropTarget,IDisposable {
    [DllImport("ole32.dll")] static extern int RegisterDragDrop(IntPtr h,[MarshalAs(UnmanagedType.Interface)]IFileDropTarget target);
    [DllImport("ole32.dll")] static extern int RevokeDragDrop(IntPtr h);
    [DllImport("ole32.dll")] static extern void ReleaseStgMedium(ref STGMEDIUM medium);
    [DllImport("shell32.dll")] static extern void DragAcceptFiles(IntPtr h,bool yes);
    [DllImport("shell32.dll")] static extern void DragFinish(IntPtr drop);
    [DllImport("shell32.dll",CharSet=CharSet.Unicode)]static extern uint DragQueryFile(IntPtr drop,uint index,StringBuilder file,uint count);
    readonly IntPtr hwnd;
    readonly Action<string[]> pin;
    readonly bool registered;
    internal bool Registered{get{return registered;}}
    int chosen;
    internal DockDrop(IntPtr window,Action<string[]> add){
        hwnd=window;pin=add;Application.OleRequired();
        try{registered=RegisterDragDrop(window,this)==0;}
        catch(COMException){registered=false;}
        if(!registered)DragAcceptFiles(window,true);
    }
    static FORMATETC Format(){
        return new FORMATETC{cfFormat=15,tymed=TYMED.TYMED_HGLOBAL,dwAspect=DVASPECT.DVASPECT_CONTENT,lindex=-1};
    }
    internal static int NonMoving(int effects){return (effects&4)!=0?4:(effects&1);}
    public int DragEnter(ComData data,int flags,long pt,ref int effect){
        var format=Format();chosen=0;
        try{if(data.QueryGetData(ref format)==0)chosen=NonMoving(effect);}catch(COMException){}
        effect=chosen;return 0;
    }
    public int DragOver(int flags,long pt,ref int effect){effect=chosen;return 0;}
    public int DragLeave(){chosen=0;return 0;}
    public int Drop(ComData data,int flags,long pt,ref int effect){
        effect=0;
        try{
            if(chosen==0)return 0;
            var format=Format();STGMEDIUM medium;
            data.GetData(ref format,out medium);
            try{if(medium.tymed==TYMED.TYMED_HGLOBAL){Read(medium.unionmember);effect=chosen;}}
            finally{ReleaseStgMedium(ref medium);}
        }catch(Exception ex){Log.Error(ex);}
        chosen=0;return 0;
    }
    internal void Receive(IntPtr drop){try{Read(drop);}finally{DragFinish(drop);}}
    void Read(IntPtr drop){
        uint n=DragQueryFile(drop,UInt32.MaxValue,null,0);
        if(n==0)return;
        var paths=new string[n];
        for(uint i=0;i<n;i++){
            uint count=DragQueryFile(drop,i,null,0)+1;
            var item=new StringBuilder((int)count);
            DragQueryFile(drop,i,item,count);paths[i]=item.ToString();
        }
        pin(paths);
    }
    public void Dispose(){
        if(!Win.IsWindow(hwnd))return;
        if(registered)RevokeDragDrop(hwnd);else DragAcceptFiles(hwnd,false);
    }
}

internal sealed class DockHint : Form {
    readonly Label caption;
    readonly Timer timeout=new Timer{Interval=3500};
    protected override bool ShowWithoutActivation {get{return true;}}
    protected override CreateParams CreateParams {
        get{var p=base.CreateParams;p.ExStyle|=0x080000A0;return p;}
    }
    internal DockHint(){
        FormBorderStyle=FormBorderStyle.None;ShowInTaskbar=false;
        AutoScaleMode=AutoScaleMode.None;StartPosition=FormStartPosition.Manual;
        BackColor=Art.C(0x312B46);ForeColor=Color.White;
        caption=new Label{AutoEllipsis=true,UseMnemonic=false,Dock=DockStyle.Fill,TextAlign=ContentAlignment.MiddleCenter,
            Font=new Font("Microsoft YaHei UI",9.5f)};
        Controls.Add(caption);timeout.Tick+=delegate{Hide();timeout.Stop();};
    }
    internal void At(string name,Point top,int bottom){
        var area=Screen.PrimaryScreen.WorkingArea;
        var size=TextRenderer.MeasureText(name,caption.Font);
        int width=Math.Min(area.Width,Math.Min(600,size.Width+24));
        int height=size.Height+14;
        int x=Math.Max(area.X,Math.Min(top.X-width/2,area.Right-width));
        int y=top.Y-height-1;
        if(y<area.Top)y=bottom+1;
        caption.Text=name;
        Bounds=new Rectangle(x,y,width,height);
        Show();timeout.Stop();timeout.Start();
    }
    protected override void Dispose(bool disposing){
        if(disposing){timeout.Dispose();caption.Font.Dispose();}
        base.Dispose(disposing);
    }
}
}
