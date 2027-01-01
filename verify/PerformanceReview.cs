using System;
using System.IO;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Reflection;
using System.Security.Cryptography;
using System.Windows.Forms;

namespace Kite {
// Build with /main:Kite.PerformanceReview. No registration, screen capture,
// settings writes, or forced collections. All bitmaps stay in memory.
internal static class PerformanceReview {
    static void Measure(string label,int count,Action<int> work){
        var times=new double[5];
        var bytes=new double[5];
        for(int i=0;i<Math.Min(4,count);i++)work(i);
        var sw=new Stopwatch();
        for(int batch=0;batch<5;batch++){
            long start=GC.GetAllocatedBytesForCurrentThread();
            sw.Restart();
            for(int i=0;i<count;i++)work(i);
            sw.Stop();
            bytes[batch]=(GC.GetAllocatedBytesForCurrentThread()-start)/(double)count;
            times[batch]=sw.Elapsed.TotalMilliseconds/count;
        }
        Array.Sort(times);Array.Sort(bytes);
        Console.WriteLine("{0,-28} ms={1,9:F4}  bytes={2,10:F0}  n={3} x 5",label,times[2],bytes[2],count);
    }
    static void Digest(HashAlgorithm hash,Bitmap bitmap){
        var data=bitmap.LockBits(new Rectangle(Point.Empty,bitmap.Size),ImageLockMode.ReadOnly,bitmap.PixelFormat);
        try{
            var row=new byte[bitmap.Width*4];
            for(int y=0;y<bitmap.Height;y++){
                Marshal.Copy(IntPtr.Add(data.Scan0,data.Stride*y),row,0,row.Length);
                hash.TransformBlock(row,0,row.Length,null,0);
            }
        }finally{bitmap.UnlockBits(data);}
    }
    static void Report(string what,HashAlgorithm hash){
        hash.TransformFinalBlock(new byte[0],0,0);
        Console.WriteLine("pixels "+what+" "+BitConverter.ToString(hash.Hash).Replace("-",""));
    }
    static void Dock(Preferences p,float scale,int width,bool pixels){
        using(var view=new DockView())
        using(var renderer=new DockRenderer()){
            view.Layout(p,width,0);
            var page=view.Page;
            using(var image=new Bitmap((int)Math.Ceiling((page.Width+24)*scale),(int)Math.Ceiling((page.Height+24)*scale),PixelFormat.Format32bppPArgb)){
                renderer.Prepare(image,p,view,scale);
                double now=0;
                Action<int> sweep=i=>{
                    float x=(float)(page.Width*(.50+.49*Math.Sin(i*.052)));
                    now+=13;
                    renderer.Aim(x,page.Hit(x,32),now);
                    renderer.Render(image,now);
                };
                if(!pixels){Measure("Dock sweep "+scale,180,sweep);return;}
                using(var hash=SHA256.Create()){
                    Digest(hash,image);
                    for(int i=0;i<100;i++){
                        sweep(i);
                        if(i%7==1)Digest(hash,image);
                    }
                    foreach(int key in new[]{DockPage.Add,DockPage.Settings,page.First,-1}){
                        renderer.Focus(key,now+=5);
                        renderer.Render(image,now+=68);Digest(hash,image);
                        renderer.Render(image,now+=550);Digest(hash,image);
                    }
                    Report("dock "+scale+" labels="+p.DockLabels+" page="+page.Paged,hash);
                }
            }
        }
    }
    static void GalleryBench(Desk d){
        Measure("Library scan",4,i=>Library.Scan());
        Measure("Open gallery",2,i=>{using(var g=new Gallery(d)){}});
        using(var g=new Gallery(d)){
            var hwnd=g.Handle;
            Console.WriteLine("Gallery projects="+g.Count);
            Measure("All / workshop",6,i=>g.TestFilter(i%2==0?0:2,""));
            Measure("Scenes / all",6,i=>g.TestFilter(i%2==0?6:0,""));
            Measure("Page 1 / 2",6,i=>g.SelectPage((i+1)%2));
            if(g.Results==0)return;
            var flags=BindingFlags.NonPublic|BindingFlags.Instance;
            var move=(Action<MouseEventArgs>)Delegate.CreateDelegate(typeof(Action<MouseEventArgs>),g,typeof(Gallery).GetMethod("OnMouseMove",flags));
            var paint=(Action<PaintEventArgs>)Delegate.CreateDelegate(typeof(Action<PaintEventArgs>),g,typeof(Gallery).GetMethod("OnPaint",flags));
            Rectangle bounds=Rectangle.Empty;
            g.Invalidated+=delegate(object sender,InvalidateEventArgs arg){bounds=bounds.IsEmpty?arg.InvalidRect:Rectangle.Union(bounds,arg.InvalidRect);};
            using(var bmp=new Bitmap(g.Width,g.Height,PixelFormat.Format32bppPArgb))
            using(var canvas=Graphics.FromImage(bmp)){
                Measure("Gallery hover",26,i=>{
                    bounds=Rectangle.Empty;
                    move(new MouseEventArgs(MouseButtons.None,0,(110+174*(i%2))*g.Width/908,160*g.Height/676,0));
                    if(bounds.IsEmpty)throw new Exception("missing repaint");
                    canvas.ResetTransform();canvas.SetClip(bounds);
                    using(var e=new PaintEventArgs(canvas,bounds))paint(e);
                });
            }
        }
    }
    static void SceneBench(bool pixels){
        using(var window=new Form{ShowInTaskbar=false,FormBorderStyle=FormBorderStyle.None,ClientSize=new Size(1280,720)}){
            foreach(var p in Library.Scan()){
                if(p.Mode!=Format.Scene)continue;
                using(var scene=new Scene(p.Media))Console.WriteLine("{0}: masks={1}, bloom={2}, flags={3}",p.Id,scene.Passes.Count,scene.Bloom,scene.Particles);
                using(var device=new GraphicsDevice(window.Handle,1280,720,p.Media)){
                    if(pixels){
                        using(var hash=SHA256.Create()){
                            foreach(float t in new[]{0f,.55f,2.2f})device.Frame(t,null,b=>Digest(hash,b));
                            Report(p.Id,hash);
                        }
                    }else{
                        int n=0;
                        Measure("D3D frame "+p.Id,25,i=>device.Frame((++n)/30f,null));
                    }
                }
            }
        }
    }
    [STAThread] static int Main(string[] args){
        Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);
        bool pixels=Array.IndexOf(args,"pixels")>=0;
        try{
            var p=Preferences.Load();
            if(Array.IndexOf(args,"gpu")>=0){SceneBench(pixels);return 0;}
            using(var d=new Desk("--check",null))
            using(var window=new Form{ShowInTaskbar=false}){
                var s=d.Prefs;
                s.Links.Clear();s.Links.AddRange(p.Links);s.DockLabels=p.DockLabels;
                s.ClockZoom=p.ClockZoom;s.DockZoom=p.DockZoom;s.MoonZoom=p.MoonZoom;
                s.Island=false;s.Meters=p.Meters;s.Theme=p.Theme;
                var display=DisplayArea.Primary;
                Console.WriteLine("DPI="+display.Dpi+" shortcuts="+s.Links.Count);
                if(!pixels){
                    var root=window.Handle;
                    Measure("Layout same widgets",18,i=>d.Arrange(root,new WidgetLayout(s,display.Work,display.Dpi,0)));
                    GalleryBench(d);
                }else{
                    using(var bmp=new Bitmap(534,342,PixelFormat.Format32bppPArgb))
                    using(var hash=SHA256.Create()){
                        foreach(var theme in new[]{CardTheme.Snow,CardTheme.Dusk}){
                            MoonCard.Draw(bmp,CardPalette.For(theme),new DateTime(2026,12,31,8,0,0,DateTimeKind.Utc),1.5f);Digest(hash,bmp);
                        }
                        Report("moon",hash);
                    }
                }
                Dock(s,display.Dpi/96f*s.DockZoom/100f,2000,pixels);
                Dock(s,1.75f,1100,pixels);
                s.DockLabels=false;s.Theme=s.Palette.Light?CardTheme.Dusk:CardTheme.Snow;
                Dock(s,.875f,660,pixels);
                if(pixels){Dock(s,.45f,550,true);Dock(s,2.15f,1250,true);}
            }
            return 0;
        }catch(Exception e){Console.Error.WriteLine(e);return 1;}
    }
}
}
