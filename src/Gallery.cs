using System;
using System.Drawing;
using System.Windows.Forms;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading.Tasks;

namespace Kite {
internal sealed class Gallery : AdaptiveForm {
    const int W=908,H=676,Columns=5,PerPage=Columns*3,CloseId=50,SyncId=51,Back=52,Forward=53,Apply=54,Clear=55,Import=56;
    static readonly string[] Filters={"全部","本地导入","创意工坊","视频","动图","图片","场景"};
    static readonly int[] Tabs={24,108,217,326,411,492,573,654};
    readonly Color paper=Art.C(0xF7F6FC),ink=Art.C(0x26233C),muted=Art.C(0x746F87),accent=Art.C(0x7056CC);
    readonly Desk app;
    readonly TextBox query=new TextBox();
    readonly ToolTip tip=new ToolTip{InitialDelay=550};
    readonly Timer search=new Timer{Interval=160};
    // Keep at most one previous page for quick filtering. Only scaled images
    // are retained, and a single timer releases off-page images after a pause.
    const int SpareBytes=2*1024*1024;
    readonly Timer expire=new Timer{Interval=20000};
    struct Cover {internal Project Item;internal Bitmap Image;}
    readonly List<Cover> covers=new List<Cover>(PerPage*2);
    int onPage,thumbCount;
    readonly List<Project> visible=new List<Project>();
    readonly Cover[] thumbs=new Cover[PerPage];
    readonly Bitmap logo=Art.Logo(64);
    readonly int[] counts=new int[Filters.Length];
    float scale;
    Font queryFont;
    int filter,page,hot=-1,selected=-1,down=-1;
    bool busy,importing;
    internal bool Busy {get{return busy;}}
    System.Threading.CancellationTokenSource cancelImport;
    Task<ImportResult> activeImport;
    string message;
    List<Project> projects;
    int First {get{return page*PerPage;}}
    int Pages {get{return Math.Max(1,(visible.Count+PerPage-1)/PerPage);}}
    internal int Count {get{return projects.Count;}}
    internal int Results {get{return visible.Count;}}
    internal Bitmap CoverAt(int index){return thumbs[index].Image;}
    internal int ExtraCoverBytes {get{return (covers.Count-onPage)*Px(162)*Px(104)*4;}}
    internal void ReleaseExtraCovers(){TrimCovers(onPage);}
    internal Project Selected {get{return selected>=0&&selected<visible.Count?visible[selected]:null;}}
    bool CanApply {get{return !busy&&!search.Enabled&&Selected!=null&&Selected.Supported&&!Current(Selected);}}
    bool Current(Project p){return app.Wall.Current.Key==p.Key&&app.Prefs.UseScene&&!app.Policy.Faulted;}
    internal void PlaybackChanged(){
        if(IsDisposed)return;
        if(!busy)message=null;
        Invalidate();
    }
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]static extern IntPtr SendMessage(IntPtr h,int msg,IntPtr w,string text);
    internal Gallery(Desk owner){
        app=owner;
        Text=Brand.Gallery;Icon=app.Logo;
        StartPosition=FormStartPosition.CenterScreen;
        FormBorderStyle=FormBorderStyle.None;AutoScaleMode=AutoScaleMode.None;
        DoubleBuffered=true;KeyPreview=true;BackColor=paper;
        query.BorderStyle=BorderStyle.None;query.BackColor=Color.White;query.ForeColor=ink;
        query.MaxLength=100;
        FitInitially(W,H);
        query.HandleCreated+=delegate{SendMessage(query.Handle,0x1501,(IntPtr)1,"搜索名称或创意工坊 ID");};
        Controls.Add(query);
        query.TextChanged+=delegate{
            search.Stop();
            // Keep the old thumbnails while typing, but never act on a stale
            // selection or a mouse press that began before the text changed.
            selected=hot=down=-1;message=null;tip.SetToolTip(this,null);
            if(!busy)search.Start();
            Invalidate();
        };
        search.Tick+=delegate{ApplyFilter();};
        expire.Tick+=delegate{ReleaseExtraCovers();};
        AllowDrop=true;
        DragEnter+=CheckDrop;
        DragOver+=CheckDrop;
        DragDrop+=async delegate(object sender,DragEventArgs e){
            CheckDrop(sender,e);
            if(e.Effect==DragDropEffects.Copy)await ImportFiles(e.Data.GetData(DataFormats.FileDrop) as string[]);
        };
        Reload();
    }
    void CheckDrop(object sender,DragEventArgs e){
        e.Effect=!busy&&e.Data.GetDataPresent(DataFormats.FileDrop)&&(e.AllowedEffect&DragDropEffects.Copy)!=0
            ?DragDropEffects.Copy:DragDropEffects.None;
    }
    protected override void ScaleContent(float value){
        scale=value;
        var old=queryFont;
        query.Font=queryFont=new Font("Microsoft YaHei UI",Math.Max(7,13*scale),FontStyle.Regular,GraphicsUnit.Pixel);
        query.Bounds=new Rectangle(Px(398),Px(26),Px(190),Px(22));
        if(old!=null)old.Dispose();
        hot=down=-1;
        if(projects!=null){ClearImages();LoadThumbnails();}
    }
    int Px(int x){return (int)Math.Round(x*scale);}
    protected override void OnHandleCreated(EventArgs e){
        base.OnHandleCreated(e);
        int mode=2;Win.DwmSetWindowAttribute(Handle,33,ref mode,4);
    }
    void Reload(){
        projects=Library.Scan();
        ClearImages();
        int current=projects.FindIndex(p=>Current(p));
        if(current>0){var p=projects[current];projects.RemoveAt(current);projects.Insert(0,p);}
        Array.Clear(counts,0,counts.Length);
        foreach(var item in projects)
            for(int i=0;i<counts.Length;i++)if(Matches(item,i))counts[i]++;
        ApplyFilter();
    }
    static bool Matches(Project item,int type){
        switch(type){
            case 1:return item.Imported;
            case 2:return item.Source=="创意工坊";
            case 3:return item.Mode==Format.Video||item.Mode==Format.Embedded;
            case 4:return item.Mode==Format.Animated;
            case 5:return item.Mode==Format.Still;
            case 6:return item.Mode==Format.Scene;
            default:return true;
        }
    }
    void TrimCovers(int keep){
        expire.Stop();
        int remove=covers.Count-keep;
        if(remove<=0)return;
        for(int i=0;i<remove;i++)covers[i].Image.Dispose();
        covers.RemoveRange(0,remove);
    }
    void ClearImages(){Array.Clear(thumbs,0,thumbs.Length);thumbCount=onPage=0;TrimCovers(0);}
    protected override void OnDeactivate(EventArgs e){
        if(!Disposing&&!IsDisposed)ReleaseExtraCovers();
        base.OnDeactivate(e);
    }
    internal void ApplyFilter(){
        search.Stop();
        string word=query.Text.Trim();
        visible.Clear();
        foreach(var item in projects){
            if(!Matches(item,filter))continue;
            if(word.Length==0||item.SearchText.IndexOf(word,StringComparison.OrdinalIgnoreCase)>=0)visible.Add(item);
        }
        SelectPage(0);
    }
    internal void SelectPage(int index){
        page=Math.Max(0,Math.Min(index,Pages-1));selected=visible.Count==0?-1:First;
        message=null;hot=down=-1;tip.SetToolTip(this,null);
        LoadThumbnails();
        Invalidate();
    }
    // Explicit paging leaves the search box. Typing a new query still keeps
    // the caret there when the delayed filter resets the list to page one.
    void TurnPage(int step){
        int target=page+step;
        if(target<0||target>=Pages)return;
        ActiveControl=null;
        SelectPage(target);
    }
    void LoadThumbnails(){
        int w=Px(162),h=Px(104);
        Array.Clear(thumbs,0,thumbs.Length);
        thumbCount=onPage=0;
        int missing=0;
        // Most recently used entries go last. Identity is valid only within
        // this scan and DPI. F5, import and rescaling discard all old images.
        for(int i=First;i<Math.Min(visible.Count,First+PerPage);i++){
            Project item=visible[i];
            Bitmap image=null;
            for(int j=0;j<covers.Count;j++){
                if(covers[j].Item!=item)continue;
                image=covers[j].Image;covers.RemoveAt(j);break;
            }
            if(image==null)missing++;
            thumbs[thumbCount++]=new Cover{Item=item,Image=image};
        }
        TrimCovers(Math.Min(PerPage,SpareBytes/(w*h*4)));
        if(missing>0)FillPage(thumbs,thumbCount,w,h,missing);
        for(int i=0;i<thumbCount;i++){
            if(thumbs[i].Image==null)continue;
            covers.Add(thumbs[i]);onPage++;
        }
        if(covers.Count>onPage)expire.Start();
    }
    static void FillPage(Cover[] page,int count,int width,int height,int missing){
        // Each decoder owns a distinct slot. Join before touching the UI or
        // cache. Use the calling thread alone for small updates.
        Action<int> decode=i=>{
            if(page[i].Image==null)page[i].Image=page[i].Item.Thumbnail(width,height);
        };
        if(missing>=4&&Environment.ProcessorCount>=4)
            Parallel.For(0,count,new ParallelOptions{MaxDegreeOfParallelism=2},decode);
        else for(int i=0;i<count;i++)decode(i);
    }
    protected override void Dispose(bool disposing){
        if(disposing){
            if(cancelImport!=null){
                cancelImport.Cancel();
                // Wait only for the background file operation, never for its UI
                // continuation. A disconnected network share must not block exit.
                var worker=activeImport;
                if(worker!=null&&!worker.IsCompleted){
                    try{worker.Wait(1200);}catch(AggregateException ex){Log.Error(ex.GetBaseException());}
                }
            }
            ClearImages();expire.Dispose();search.Dispose();tip.Dispose();logo.Dispose();if(queryFont!=null)queryFont.Dispose();
        }
        base.Dispose(disposing);
    }
    protected override void OnFormClosing(FormClosingEventArgs e){
        if(busy&&e.CloseReason==CloseReason.UserClosing)e.Cancel=true;
        base.OnFormClosing(e);
    }
    static Rectangle Tile(int n){return new Rectangle(24+(n%Columns)*174,116+(n/Columns)*151,162,138);}
    int Hit(Point point){
        int x=(int)(point.X/scale),y=(int)(point.Y/scale);
        if(busy)return -1;
        if(y>=12&&y<=56){
            if(x>=846)return CloseId;
            if(x>=764&&x<838)return SyncId;
            if(x>=637&&x<755)return Import;
            if(x>=590&&x<625&&query.TextLength>0)return Clear;
        }
        if(y>=68&&y<=103)for(int i=0;i<Filters.Length;i++)if(x>=Tabs[i]&&x<Tabs[i+1])return i;
        if(search.Enabled)return -1;
        if(visible.Count==0&&x>=393&&x<515&&y>=330&&y<366)return Import;
        if(y>564&&y<605){
            if(x>=657&&x<733&&page>0)return Back;
            if(x>=811&&x<=884&&page+1<Pages)return Forward;
        }
        if(x>=743&&x<=884&&y>=614&&y<=659&&CanApply)return Apply;
        for(int i=0;i<thumbCount;i++)if(Tile(i).Contains(x,y))return 100+i;
        return -1;
    }
    void RedrawHover(int before,int after){
        if((before>=0&&before<100)||(after>=0&&after<100)){Invalidate();return;}
        if(before>=100)InvalidateTile(before-100);
        if(after>=100)InvalidateTile(after-100);
    }
    void InvalidateTile(int index){
        var r=Rectangle.Inflate(Tile(index),5,5);
        Invalidate(Rectangle.FromLTRB(Px(r.Left),Px(r.Top),Px(r.Right),Px(r.Bottom)));
    }
    protected override void OnMouseMove(MouseEventArgs e){
        int k=Hit(e.Location);
        if(k!=hot){
            int previous=hot;
            hot=k;Cursor=k>=0?Cursors.Hand:Cursors.Default;
            string hint=null;
            if(k>=100){
                var p=visible[First+k-100];
                hint=p.Title+"\n"+p.Source+" · "+p.Id+"\n"+p.Note;
            }
            tip.SetToolTip(this,hint);RedrawHover(previous,hot);
        }
        base.OnMouseMove(e);
    }
    protected override void OnMouseLeave(EventArgs e){int previous=hot;hot=-1;RedrawHover(previous,-1);base.OnMouseLeave(e);}
    protected override void OnMouseDown(MouseEventArgs e){
        if(e.Button==MouseButtons.Left){
            down=Hit(e.Location);
            if(down<0&&e.Y<Px(60)&&!busy){Win.ReleaseCapture();Win.SendMessage(Handle,0xA1,(IntPtr)2,IntPtr.Zero);}
        }
        base.OnMouseDown(e);
    }
    protected override void OnMouseUp(MouseEventArgs e){
        int hit=down;down=-1;
        if(e.Button==MouseButtons.Left&&hit>=0&&hit==Hit(e.Location))ChooseArea(hit);
        base.OnMouseUp(e);
    }
    protected override void OnMouseDoubleClick(MouseEventArgs e){
        int tile=Hit(e.Location);
        if(e.Button==MouseButtons.Left&&tile>=100&&First+tile-100==selected&&CanApply)ApplySelection();
        base.OnMouseDoubleClick(e);
    }
    protected override void OnMouseWheel(MouseEventArgs e){
        if(!busy&&!search.Enabled&&e.Delta!=0)TurnPage(e.Delta<0?1:-1);
        base.OnMouseWheel(e);
    }
    protected override bool ProcessCmdKey(ref Message msg,Keys key){
        if(key==Keys.Escape){if(!busy)Close();return true;}
        if(busy)return true;
        if(key==(Keys.Control|Keys.O)){PickFiles();return true;}
        if(key==(Keys.Control|Keys.F)){query.Focus();query.SelectAll();return true;}
        if(key==Keys.F5){ChooseArea(SyncId);return true;}
        if(key==Keys.PageDown||key==Keys.PageUp){
            if(search.Enabled)ApplyFilter();
            TurnPage(key==Keys.PageUp?-1:1);return true;
        }
        if(key==Keys.Enter){
            if(search.Enabled||query.Focused){search.Stop();ApplyFilter();ActiveControl=null;}else if(CanApply)ApplySelection();
            return true;
        }
        if(key==Keys.Down||key==Keys.Up||(!query.Focused&&(key==Keys.Left||key==Keys.Right))){
            if(search.Enabled){search.Stop();ApplyFilter();}
            // Move focus with the selection, so Enter acts on the highlighted
            // tile instead of resetting the filtered list to its first tile.
            ActiveControl=null;
            int target=selected+(key==Keys.Down?Columns:key==Keys.Up?-Columns:key==Keys.Left?-1:1);
            if(target>=0&&target<visible.Count){
                if(target/PerPage!=page)SelectPage(target/PerPage);
                selected=target;message=null;Invalidate();
            }
            return true;
        }
        return base.ProcessCmdKey(ref msg,key);
    }
    internal void TestFilter(int index,string text){
        query.Text=text;search.Stop();filter=index;ApplyFilter();
    }
    internal void ChooseArea(int area){
        if(busy)return;
        if(area==CloseId){Close();return;}
        if(area==Clear){query.Clear();query.Focus();return;}
        if(area==Import){PickFiles();return;}
        if(area==SyncId){Library.ClearSceneInfo();Reload();return;}
        if(search.Enabled&&area>=Back){ApplyFilter();return;}
        if(area==Back||area==Forward){TurnPage(area==Back?-1:1);return;}
        if(area==Apply){if(CanApply)ApplySelection();return;}
        if(area>=100&&area<100+thumbCount){
            selected=First+area-100;message=null;ActiveControl=null;Invalidate();
        }else if(area>=0&&area<Filters.Length){filter=area;ApplyFilter();}
    }
    async void PickFiles(){
        using(var dialog=new OpenFileDialog{Title="选择要导入的壁纸",Multiselect=true,
            RestoreDirectory=true,CheckFileExists=true,Filter=MediaImport.Filter}){
            if(dialog.ShowDialog(this)==DialogResult.OK&&!IsDisposed)await ImportFiles(dialog.FileNames);
        }
    }
    internal async Task ImportFiles(string[] files){
        if(busy||files==null||files.Length==0||IsDisposed)return;
        if(search.Enabled)ApplyFilter();
        busy=importing=true;search.Stop();query.Enabled=false;hot=down=-1;tip.SetToolTip(this,null);
        cancelImport=new System.Threading.CancellationTokenSource();
        var cancel=cancelImport.Token;
        int added=0,repeated=0,failed=0;
        string first=null,reason=null;
        try{
            for(int i=0;i<files.Length;i++){
                string path=files[i];
                message="正在导入 "+(i+1)+" / "+files.Length+"    "+System.IO.Path.GetFileName(path);
                Invalidate();
                activeImport=Task.Run(()=>MediaImport.One(path,cancel));
                var result=await activeImport;
                if(cancel.IsCancellationRequested||IsDisposed)return;
                if(result.Error!=null){
                    failed++;
                    if(reason==null)reason=result.Error+"（"+System.IO.Path.GetFileName(path)+"）";
                }else{
                    if(result.Duplicate)repeated++;else added++;
                    if(first==null)first=result.Key;
                }
            }
            if(first!=null){
                filter=1;query.Clear();Reload();
                int index=visible.FindIndex(p=>p.Key==first);
                if(index>=0){
                    if(index/PerPage!=page)SelectPage(index/PerPage);
                    selected=index;
                }
                ActiveControl=null;
            }
            var parts=new List<string>();
            if(added!=0)parts.Add("已导入 "+added+" 张");
            if(repeated!=0)parts.Add("已有 "+repeated+" 张");
            if(failed!=0)parts.Add("跳过 "+failed+" 个文件，"+reason);
            else parts.Add("双击卡片或点击「应用壁纸」即可切换");
            message=String.Join("  ·  ",parts);
        }catch(Exception ex){
            Log.Error(ex);message="处理文件时出错，请刷新查看已导入的壁纸。";
        }finally{
            activeImport=null;
            cancelImport.Dispose();cancelImport=null;
            busy=importing=false;
            if(!IsDisposed){query.Enabled=true;Invalidate();}
        }
    }
    async void ApplySelection(){
        if(!CanApply)return;
        Project choice=Selected;
        busy=true;search.Stop();query.Enabled=false;message="正在准备壁纸，保留当前画面直到加载完成…";Invalidate();
        try{
            string error=await app.Choose(choice);
            if(IsDisposed)return;
            message=error??(app.Policy.Blocked?"已记住选择，当前性能规则限制播放。":"已应用，下次启动 "+Brand.Name+" 将自动使用这张壁纸。");
        }catch(Exception ex){Log.Error(ex);message="切换失败，请刷新后重试。";}
        finally{busy=false;if(!IsDisposed){query.Enabled=true;Invalidate();}}
    }
    void SmallButton(Graphics g,int x,int y,int width,int id,string title,bool enabled){
        Art.Box(g,enabled&&hot==id?Art.C(0xE2DBFA):Art.C(0xEFECFA),x,y,width,31,10);
        Art.Text(g,title,x,y,width,31,13,enabled?accent:Art.C(0xABA5C1),true,1);
    }
    void Header(Graphics g){
        g.DrawImage(logo,24,19,34,34);
        Art.Text(g,Brand.Gallery,69,13,186,45,19,ink,true);
        Art.Text(g,"共 "+counts[0]+" 张",255,15,100,44,13,muted);
        Art.Box(g,Color.White,361,17,264,37,12);
        using(var pen=new Pen(muted,1.6f))g.DrawEllipse(pen,375,28,12,12);
        Art.Line(g,muted,385,38,390,43,1.6f);
        if(query.TextLength>0)Art.Text(g,"×",590,17,33,37,19,muted,false,1);
        Art.Box(g,busy?Art.C(0xB4ABCD):hot==Import?Art.C(0x5745BA):accent,637,17,118,37,12);
        Art.Text(g,importing?"正在导入…":"＋ 导入壁纸",637,17,118,37,13.5f,Color.White,true,1);
        SmallButton(g,764,20,74,SyncId,"刷新",!busy);
        if(hot==CloseId)Art.Box(g,Art.C(0xE8E5F2),847,17,36,36,11);
        Art.Line(g,muted,860,30,870,40,1.7f);Art.Line(g,muted,870,30,860,40,1.7f);
        for(int n=0;n<Filters.Length;n++){
            int x=Tabs[n],width=Tabs[n+1]-x-7;
            if(n==filter||n==hot)Art.Box(g,n==filter?accent:Art.C(0xE9E4F9),x,68,width,33,11);
            Art.Text(g,Filters[n]+" "+counts[n],x,68,width,33,13,n==filter?Color.White:ink,n==filter,1);
        }
        Art.Text(g,"可拖入动图、图片或视频",658,68,226,33,12.5f,muted,false,2);
    }
    protected override void OnPaint(PaintEventArgs e){
        Graphics g=e.Graphics;Art.Quality(g);g.ScaleTransform(scale,scale);
        var clip=g.ClipBounds;
        if(clip.Top<110)Header(g);
        if(visible.Count==0){
            string empty=query.TextLength>0?"没有匹配的壁纸，试试其他名称或分类。":filter==1?"还没有导入壁纸":filter==0?"壁纸库里还没有壁纸":"该分类下还没有壁纸";
            Art.Text(g,empty,25,239,858,55,17,ink,true,1);
            Art.Text(g,"将文件拖到这里，或按 Ctrl + O 选择多个文件",25,284,858,32,13,muted,false,1);
            SmallButton(g,393,331,122,Import,"选择文件",!busy);
        }
        for(int i=0;i<thumbCount;i++){
            var r=Tile(i);int x=r.X,y=r.Y;
            if(!clip.IntersectsWith(Rectangle.Inflate(r,5,5)))continue;
            var p=visible[First+i];
            bool active=selected==First+i;
            if(active||hot==100+i)Art.Box(g,active?accent:Art.C(0xC6B8F7),x-3,y-3,r.Width+6,144,16);
            Art.Box(g,Color.White,x,y,r.Width,138,13);
            using(var shape=Art.Round(x,y,r.Width,112,13)){
                var state=g.Save();g.SetClip(shape);
                if(CoverAt(i)!=null)g.DrawImage(CoverAt(i),x,y,r.Width,104);
                else{Art.Box(g,Art.C(0xDBD5F1),x,y,r.Width,106,0);Art.Plane(g,x+61,y+30,40,true);}
                g.Restore(state);
            }
            Art.Box(g,Color.White,x,y+102,r.Width,10,0);
            if(Current(p)){
                Art.Box(g,accent,x+8,y+8,63,23,8);
                Art.Text(g,"当前使用",x+8,y+8,63,23,11,Color.White,true,1);
            }
            int badge=p.Badge.Length<=2?44:67;
            Art.Box(g,Art.A(198,Art.C(0x231D35)),r.Right-8-badge,y+72,badge,23,8);
            Art.Text(g,p.Badge,r.Right-8-badge,y+72,badge,23,11.5f,Color.White,false,1);
            Art.Text(g,p.Title,x+10,y+102,r.Width-19,36,13.3f,active?accent:ink,active);
        }
        if(clip.Bottom>=562)Footer(g);
        base.OnPaint(e);
    }
    void Footer(Graphics g){
        Art.Text(g,"显示 "+visible.Count+" 张    ·    双击卡片应用壁纸",25,563,560,37,12.5f,muted);
        SmallButton(g,657,566,74,Back,"上一页",page>0);
        Art.Text(g,(page+1)+" / "+Pages,731,563,80,37,13,ink,true,1);
        SmallButton(g,810,566,74,Forward,"下一页",page+1<Pages);
        Art.Line(g,Art.C(0xE4DEEF),24,604,884,604,1);
        var item=Selected;
        if(item!=null)Art.Text(g,item.Title+"    ·    "+item.Source+" / "+item.Id,25,611,702,25,14.5f,ink,true);
        if(message!=null||item!=null)Art.Text(g,message??item.Note,25,item==null?621:638,702,26,12.5f,message==null?muted:accent);
        string button=busy&&!importing?"正在加载…":item!=null&&Current(item)?"使用中":"应用壁纸";
        Art.Box(g,CanApply?(hot==Apply?Art.C(0x5745BA):accent):Art.C(0xE4E0F0),743,616,141,41,12);
        Art.Text(g,button,743,616,141,41,14,CanApply?Color.White:muted,true,1);
    }
}
}
