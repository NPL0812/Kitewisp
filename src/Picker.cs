using System;
using System.Drawing;
using System.Collections.Generic;
using System.IO;
using System.Windows.Forms;

namespace Kite {
internal sealed class Picker : AdaptiveForm {
    const int Columns=3,Rows=6,PerPage=Columns*Rows;
    const int W=748,H=571;
    float dpi;
    readonly Preferences prefs;
    readonly List<string> items=new List<string>();
    readonly HashSet<string> selected=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    readonly List<Bitmap> images=new List<Bitmap>();
    readonly ToolTip tip=new ToolTip{InitialDelay=400};
    readonly Button accept,all,prev,next;
    Font buttonFont;
    readonly Color ink=Art.C(0x292540),muted=Art.C(0x716E86),accent=Art.C(0x705BCD);
    int page,hot=-1,focused=-1;
    int First {get{return page*PerPage;}}
    int Pages {get{return Math.Max(1,(items.Count+PerPage-1)/PerPage);}}
    int Last {get{return Math.Min(First+PerPage,items.Count);}}
    internal IEnumerable<string> Chosen {get{foreach(string item in items)if(selected.Contains(item))yield return item;}}
    internal Picker(Desk app,IEnumerable<string> candidates=null){
        prefs=app.Prefs;
        Text="添加到快捷栏";Icon=app.Logo;
        DoubleBuffered=true;StartPosition=FormStartPosition.CenterScreen;
        AutoScaleMode=AutoScaleMode.None;FormBorderStyle=FormBorderStyle.FixedDialog;
        MaximizeBox=MinimizeBox=false;BackColor=Art.C(0xF7F6FC);KeyPreview=true;
        FitInitially(W,H);
        foreach(var key in DockItems.Defaults)if(!prefs.Links.Contains(key))items.Add(key);
        DockItems.Append(items,candidates??DockItems.DesktopChoices());
        var pinned=new HashSet<string>(prefs.Links,StringComparer.OrdinalIgnoreCase);
        items.RemoveAll(pinned.Contains);
        all=Make("全选本页",619,24,102,ToggleAll,false);
        prev=Make("上一页",25,456,80,delegate{ShowPage(page-1);},false);
        next=Make("下一页",185,456,80,delegate{ShowPage(page+1);},false);
        Make("＋ 文件或程序",25,510,128,PickFiles,false);
        Make("＋ 文件夹",162,510,102,PickFolder,false);
        var cancel=Make("取消",497,510,80,delegate{DialogResult=DialogResult.Cancel;},false);
        accept=Make("添加",588,510,134,delegate{DialogResult=DialogResult.OK;},true);
        AcceptButton=accept;CancelButton=cancel;
        AllowDrop=true;
        DragEnter+=delegate(object sender,DragEventArgs e){if(e.Data.GetDataPresent(DataFormats.FileDrop))e.Effect=DragDropEffects.Copy;};
        DragDrop+=delegate(object sender,DragEventArgs e){Include(e.Data.GetData(DataFormats.FileDrop) as string[]);};
        ShowPage(0);
    }
    protected override void ScaleContent(float scale){
        dpi=scale;
        var old=buttonFont;
        buttonFont=new Font("Microsoft YaHei UI",Math.Max(7,13*dpi),FontStyle.Regular,GraphicsUnit.Pixel);
        foreach(Control c in Controls){
            if(!(c is Button)||!(c.Tag is Rectangle))continue;
            var bounds=(Rectangle)c.Tag;
            c.Bounds=new Rectangle(Px(bounds.X),Px(bounds.Y),Px(bounds.Width),Px(bounds.Height));
            c.Font=buttonFont;
        }
        if(old!=null)old.Dispose();
        hot=-1;
    }
    int Px(int n){return (int)Math.Round(n*dpi);}
    Button Make(string text,int x,int y,int w,Action act,bool primary){
        var b=new Button{Text=text,Tag=new Rectangle(x,y,w,35),Bounds=new Rectangle(Px(x),Px(y),Px(w),Px(35)),
            Font=buttonFont,
            BackColor=primary?accent:Art.C(0xEBE7FA),ForeColor=primary?Color.White:Art.C(0x604BB8),
            FlatStyle=FlatStyle.Flat,Cursor=Cursors.Hand,UseVisualStyleBackColor=false};
        b.FlatAppearance.BorderSize=0;
        b.FlatAppearance.MouseOverBackColor=primary?Art.C(0x5943B1):Art.C(0xE0DAF5);
        b.Click+=delegate{act();};Controls.Add(b);return b;
    }
    void ClearImages(){foreach(var b in images)if(b!=null)b.Dispose();images.Clear();}
    protected override void Dispose(bool disposing){
        if(disposing){ClearImages();tip.Dispose();if(buttonFont!=null)buttonFont.Dispose();}
        base.Dispose(disposing);
    }
    void ShowPage(int index){
        page=Math.Max(0,Math.Min(Pages-1,index));hot=focused=-1;
        tip.SetToolTip(this,null);ClearImages();
        for(int i=First;i<Last;i++)images.Add(ShellArtwork.Read(items[i]));
        prev.Visible=next.Visible=Pages>1;prev.Enabled=page>0;next.Enabled=page+1<Pages;
        Sync();
    }
    void Sync(){
        bool full=true;
        for(int i=First;i<Last;i++)if(!selected.Contains(items[i])){full=false;break;}
        all.Enabled=items.Count>0;all.Text=full&&all.Enabled?"取消本页":"全选本页";
        accept.Enabled=selected.Count>0;
        accept.Text=accept.Enabled?"添加 "+selected.Count+" 项":"添加";
        Invalidate();
    }
    internal void Toggle(int i){
        if(i<0||i>=items.Count)return;
        if(!selected.Add(items[i]))selected.Remove(items[i]);
        Sync();
    }
    internal void ToggleAll(){
        bool choose=false;
        for(int i=First;i<Last;i++)if(!selected.Contains(items[i])){choose=true;break;}
        for(int i=First;i<Last;i++){if(choose)selected.Add(items[i]);else selected.Remove(items[i]);}
        Sync();
    }
    internal void Include(string[] paths){
        if(paths==null||paths.Length==0)return;
        var pinned=new HashSet<string>(prefs.Links,StringComparer.OrdinalIgnoreCase);
        int target=-1;
        foreach(var raw in paths){
            string p=DockItems.Normalize(raw);
            if(p==null||pinned.Contains(p))continue;
            int i=items.FindIndex(v=>String.Equals(v,p,StringComparison.OrdinalIgnoreCase));
            if(i<0){i=items.Count;items.Add(p);}
            selected.Add(items[i]);if(target<0)target=i;
        }
        if(target>=0)ShowPage(target/PerPage);
        else MessageBox.Show(this,"所选项目已在快捷栏中。",Text);
    }
    void PickFiles(){
        using(var f=new OpenFileDialog{Title="选择文件、程序或快捷方式",Filter="所有文件|*.*",Multiselect=true,DereferenceLinks=false,CheckFileExists=true,RestoreDirectory=true})
            if(f.ShowDialog(this)==DialogResult.OK)Include(f.FileNames);
    }
    void PickFolder(){
        using(var f=new FolderBrowserDialog{Description="添加文件夹到快捷栏",ShowNewFolderButton=false})
            if(f.ShowDialog(this)==DialogResult.OK)Include(new[]{f.SelectedPath});
    }
    static Rectangle Tile(int n){return new Rectangle(25+(n%Columns)*235,78+(n/Columns)*62,227,55);}
    int Hit(Point p){
        Point pt=new Point((int)(p.X/dpi),(int)(p.Y/dpi));
        for(int i=First;i<Last;i++)if(Tile(i-First).Contains(pt))return i;
        return -1;
    }
    protected override void OnMouseMove(MouseEventArgs e){
        int i=Hit(e.Location);
        if(i!=hot){
            hot=i;Cursor=i<0?Cursors.Default:Cursors.Hand;
            tip.SetToolTip(this,i<0?null:DockItems.Name(items[i])+"\n"+DockItems.Location(items[i]));Invalidate();
        }
        base.OnMouseMove(e);
    }
    protected override void OnMouseLeave(EventArgs e){hot=-1;Invalidate();base.OnMouseLeave(e);}
    protected override void OnMouseClick(MouseEventArgs e){
        if(e.Button==MouseButtons.Left){focused=Hit(e.Location);Toggle(focused);}base.OnMouseClick(e);
    }
    protected override void OnMouseWheel(MouseEventArgs e){
        if((e.Delta<0&&page+1<Pages)||(e.Delta>0&&page>0))ShowPage(page+(e.Delta<0?1:-1));
        base.OnMouseWheel(e);
    }
    void MoveFocus(int target){
        if(items.Count==0)return;
        target=Math.Max(0,Math.Min(items.Count-1,target));
        if(target/PerPage!=page)ShowPage(target/PerPage);
        focused=target;Invalidate();
    }
    internal bool Navigate(Keys k){
        if(k==(Keys.Control|Keys.A)){ToggleAll();return true;}
        if(k==Keys.PageUp||k==Keys.PageDown){
            int destination=Math.Max(0,Math.Min(Pages-1,page+(k==Keys.PageUp?-1:1)));
            MoveFocus(destination*PerPage+Math.Max(0,focused-First));return true;
        }
        if(k==Keys.Space&&focused>=0){Toggle(focused);return true;}
        if(k==Keys.Up||k==Keys.Down||k==Keys.Left||k==Keys.Right){
            int d=k==Keys.Up?-Columns:k==Keys.Down?Columns:k==Keys.Left?-1:1;
            MoveFocus(focused<0?First:focused+d);return true;
        }
        return false;
    }
    protected override bool ProcessCmdKey(ref Message msg,Keys k){
        return Navigate(k)||base.ProcessCmdKey(ref msg,k);
    }
    protected override void OnPaint(PaintEventArgs e){
        var g=e.Graphics;Art.Quality(g);g.ScaleTransform(dpi,dpi);
        Art.Text(g,"选择快捷项",25,13,165,32,19,ink,true);
        Art.Text(g,"可多选桌面项目，或把文件和文件夹拖到这里",26,43,510,22,13,muted);
        if(items.Count==0)Art.Text(g,"桌面项目已全部添加，可从下方选择其他文件或文件夹。",25,180,W-50,110,15,muted,false,1);
        for(int i=First;i<Last;i++){
            var r=Tile(i-First);
            string key=items[i];
            bool on=selected.Contains(key);
            if(on||focused==i)Art.Box(g,on?accent:Art.C(0xBAACE8),r.X,r.Y,r.Width,r.Height,12);
            Art.Box(g,on?Art.C(0xF0ECFF):hot==i?Art.C(0xF3EFFF):Color.White,r.X+1,r.Y+1,r.Width-2,r.Height-2,11);
            Art.DrawIcon(g,images[i-First],DockItems.Name(key),r.X+10,r.Y+8,39);
            Art.Text(g,DockItems.Name(key),r.X+57,r.Y,132,55,13.3f,on?accent:ink,on);
            int x=r.Right-30,y=r.Y+19;
            Art.Box(g,on?accent:Art.C(0xD4CFE3),x,y,17,17,6);
            if(on){Art.Line(g,Color.White,x+4,y+8,x+7,y+11,2);Art.Line(g,Color.White,x+7,y+11,x+13,y+5,2);}
            else Art.Box(g,Color.White,x+1,y+1,15,15,5);
        }
        if(Pages>1)Art.Text(g,(page+1)+" / "+Pages,105,456,80,35,13,ink,false,1);
        Art.Text(g,"可选 "+items.Count+" 项     已选 "+selected.Count+" 项",330,456,390,35,13,muted,false,2);
        Art.Line(g,Art.C(0xE3DFEF),25,498,722,498,1);
        base.OnPaint(e);
    }
}
}
