using System;
using System.Drawing;
namespace Kite{
internal static class DisplayStressCheck {
  static void Main(){
    var rand=new Random(227);
    var p=new Preferences();
    for(int j=0;j<40;j++)p.Links.Add("element");
    var widgets=new[]{Widget.Clock,Widget.Dock,Widget.Moon,Widget.Island};
    int bad=0,err=0;
    for(int i=0;i<10000;i++){
       int w=rand.Next(600,4097),h=rand.Next(420,2305);var a=new Rectangle(rand.Next(-600,1),rand.Next(-300,201),w,h);
       p.CardX=rand.NextDouble();p.CardY=rand.NextDouble();p.BarX=rand.NextDouble();p.BarY=rand.NextDouble();
       p.MoonX=rand.NextDouble();p.MoonY=rand.NextDouble();p.IslandX=rand.NextDouble();p.IslandY=rand.NextDouble();
       foreach(Widget widget in widgets)p.SetZoom(widget,rand.Next(7,16)*10);
       uint dpi=(uint)rand.Next(4,13)*24;
       try{
          var grid=new WidgetLayout(p,a,dpi,rand.Next(0,45));
          for(int n=0;n<4;n++){
             var r=grid[widgets[n]].Box;
             if(!a.Contains(r))bad++;
             for(int m=0;m<n;m++)if(grid[widgets[m]].Box.IntersectsWith(r))bad++;
          }
       }catch(Exception){if(err++<3)Console.WriteLine("failed {0} dpi={1}",a,dpi);}
    }
    Console.WriteLine("10000 cases, errors={0}, overlaps/outside={1}",err,bad);
    if(err!=0||bad!=0)throw new Exception("layout check failed");
    var list=new DisplayList();
    list.Scan(true);var d=DisplayArea.Primary;
    Console.WriteLine("current count="+list.Count+" bounds="+d.Bounds+" work="+d.Work+" dpi="+d.Dpi);
    for(int i=0;i<200;i++)list.Scan(true);
    long before=GC.GetAllocatedBytesForCurrentThread();
    for(int i=0;i<500;i++)list.Scan(true);
    long bytes=GC.GetAllocatedBytesForCurrentThread()-before;
    Console.WriteLine("scan bytes/op="+bytes/500.0);
  }
}
}
