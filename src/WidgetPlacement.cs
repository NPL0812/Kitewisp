using System;
using System.Collections.Generic;
using System.Drawing;
using System.Runtime.InteropServices;

namespace Kite {
internal static class WidgetPlacement {
    [DllImport("oleacc.dll")]
    static extern int AccessibleObjectFromWindow(IntPtr window,uint obj,ref Guid iid,
        [MarshalAs(UnmanagedType.Interface)]out Accessibility.IAccessible view);
    // Ask the shell for icon bounds only. No file names, images or shortcuts.
    internal static List<Rectangle> Icons(IntPtr parent){
        var result=new List<Rectangle>();
        if(parent==IntPtr.Zero||!Win.IsWindow(parent))return result;
        IntPtr def=Win.FindWindowEx(parent,IntPtr.Zero,"SHELLDLL_DefView",null);
        IntPtr list=Win.FindWindowEx(def==IntPtr.Zero?parent:def,IntPtr.Zero,"SysListView32",null);
        if(list==IntPtr.Zero||!Win.IsWindowVisible(list))return result;
        Accessibility.IAccessible view=null;
        try{
            var iid=typeof(Accessibility.IAccessible).GUID;
            if(AccessibleObjectFromWindow(list,unchecked((uint)-4),ref iid,out view)!=0||view==null)return result;
            int count=Math.Min(view.accChildCount,512);
            for(int i=1;i<=count;i++){
                int x,y,w,h;
                view.accLocation(out x,out y,out w,out h,i);
                if(w>0&&h>0&&w<1024&&h<1024)result.Add(new Rectangle(x,y,w,h));
            }
        }catch(COMException){}catch(InvalidCastException){}catch(ArgumentException){}
        finally{if(view!=null&&Marshal.IsComObject(view))Marshal.ReleaseComObject(view);}
        return result;
    }
    internal static Point AutoPlace(Rectangle area,Size size,Point ideal,bool right,IList<Rectangle> avoid){
        int left=area.Left,rightLimit=Math.Max(left,area.Right-size.Width);
        int bottom=Math.Max(area.Top,area.Bottom-size.Height);
        var best=new Point(Math.Min(rightLimit,Math.Max(left,ideal.X)),Math.Min(bottom,Math.Max(area.Top,ideal.Y)));
        if(avoid.Count==0)return best;
        int mid=left+(rightLimit-left)/2;
        int step=Math.Max(10,size.Height/16);
        long score=long.MaxValue;
        // Keep the original alignment whenever the upper edge has room.
        int start=right?Math.Max(mid,best.X):Math.Min(mid,best.X);
        for(int y=best.Y;y<=bottom;y+=step){
            for(int x=start;right?x>=mid:x<=mid;x+=right?-step:step){
                var box=new Rectangle(x,y,size.Width,size.Height);
                long overlap=0;
                foreach(var item in avoid){
                    Rectangle r=Rectangle.Intersect(item,box);
                    overlap+=(long)r.Width*r.Height;
                }
                long value=overlap*10000+Math.Abs(x-ideal.X)+2L*Math.Abs(y-ideal.Y);
                if(value<score){score=value;best=box.Location;}
                if(overlap==0)break;
            }
            if(2L*Math.Abs(y+step-ideal.Y)>score)break;
        }
        return best;
    }
}
}
