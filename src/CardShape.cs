using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace Kite {
// Keep the GDI+ artwork at device resolution. Only pixels crossed by a
// circular corner need fractional coverage. The dock bakes this into its plate.
internal struct CardShape {
    internal readonly Rectangle Bounds;
    internal readonly int Diameter;
    internal CardShape(Size size,float scale,bool dock){
        int m=(int)Math.Round(Art.Margin*scale);
        Bounds=Rectangle.FromLTRB(m,m,size.Width-m,size.Height-m);
        Diameter=Math.Min(Math.Min(Bounds.Width,Bounds.Height),(int)Math.Round((dock?46:54)*scale));
    }
    internal void Begin(Graphics g,Color matte){
        g.Clear(Color.Transparent);
        g.SetClip(Bounds);
        g.FillRectangle(Art.Tools.Brush(matte),Bounds);
    }

    // Integrate the covered width over a pixel's height. Mirroring one
    // quarter keeps all four arcs identical, including at fractional DPI.
    static double Left(double radius,double y){
        double dy=Math.Max(0,radius-y);
        return radius-Math.Sqrt(Math.Max(0,radius*radius-dy*dy));
    }
    static int Coverage(double radius,int x,int y){
        const int samples=16;
        double sum=0;
        for(int i=0;i<samples;i++)
            sum+=Math.Max(0,Math.Min(1,x+1-Left(radius,y+(i+.5)/samples)));
        return (int)Math.Round(sum*255/samples);
    }
    static void Apply(IntPtr pixels,int offset,int alpha){
        if(alpha==0){Marshal.WriteInt32(pixels,offset,0);return;}
        if(alpha==255)return;
        int c=Marshal.ReadInt32(pixels,offset);
        int red=(((c>>16)&255)*alpha+127)/255;
        int green=(((c>>8)&255)*alpha+127)/255;
        int blue=((c&255)*alpha+127)/255;
        Marshal.WriteInt32(pixels,offset,(alpha<<24)|(red<<16)|(green<<8)|blue);
    }
    internal void Finish(Bitmap bitmap){
        if(bitmap.PixelFormat!=PixelFormat.Format32bppPArgb||Diameter<2)return;
        var data=bitmap.LockBits(Bounds,ImageLockMode.ReadWrite,PixelFormat.Format32bppPArgb);
        try{
            double radius=Diameter*.5;
            for(int y=0;y<radius;y++){
                int top=y*data.Stride,bottom=(Bounds.Height-1-y)*data.Stride;
                int empty=(int)Left(radius,y+1),end=(int)Math.Ceiling(Left(radius,y));
                for(int x=0;x<end;x++){
                    int a=x<empty?0:Coverage(radius,x,y);
                    int left=x*4,right=(Bounds.Width-1-x)*4;
                    Apply(data.Scan0,top+left,a);Apply(data.Scan0,top+right,a);
                    Apply(data.Scan0,bottom+left,a);Apply(data.Scan0,bottom+right,a);
                }
            }
        }finally{bitmap.UnlockBits(data);}
    }
}
}
