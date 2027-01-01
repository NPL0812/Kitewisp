// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Drawing;
using System.Windows.Forms;

namespace Kite {
internal sealed class UpdateWindow:Sheet {
    readonly Updates updates;
    readonly TextBox notes=new TextBox();
    Font notesFont;
    internal UpdateWindow(Desk desk):base(desk,Brand.Prefix+"软件更新",510,421){
        updates=app.Updates;
        notes.ReadOnly=true;notes.Multiline=true;notes.WordWrap=true;notes.BorderStyle=BorderStyle.None;
        notes.BackColor=Color.White;notes.ForeColor=muted;notes.ScrollBars=ScrollBars.Vertical;
        notes.TabStop=false;
        Controls.Add(notes);
        FitNotes(LayoutScale);
        ReadState();
    }
    void FitNotes(float scale){
        var old=notesFont;
        notes.Font=notesFont=new Font("Microsoft YaHei UI",13*scale,GraphicsUnit.Pixel);
        notes.Bounds=Rectangle.Round(new RectangleF(44*scale,147*scale,422*scale,78*scale));
        if(old!=null)old.Dispose();
    }
    protected override void ScaleContent(float scale){
        base.ScaleContent(scale);
        if(notes!=null&&notes.Parent!=null)FitNotes(scale);
    }
    protected override void Dispose(bool disposing){
        base.Dispose(disposing);
        if(disposing&&notesFont!=null){notesFont.Dispose();notesFont=null;}
    }
    protected override void RefreshStatus(){}
    protected override void ReadState(){
        var release=updates.Release;
        string text=release==null?"更新来自 GitHub Releases。只在你确认后下载程序。\r\n更新时将保留壁纸、快捷项和个人设置。":
            release.Notes.Replace("\r\n","\n").Replace("\n","\r\n");
        if(notes.Text!=text){notes.Text=text;notes.Select(0,0);}
    }
    protected override void Draw(Graphics g){
        Art.Text(g,"\uE895",23,13,34,40,20,accent,false,1,"Segoe MDL2 Assets");
        Art.Text(g,"软件更新",65,12,104,42,19,ink,true);
        Art.Text(g,"当前版本  v"+Brand.Version,186,14,248,38,13,muted,false,2);
        CloseButton(g);
        Art.Box(g,Color.White,22,64,466,225,17);
        var item=updates.Release;
        Art.Text(g,updates.Status,42,76,428,36,15,ink,true);
        Art.Text(g,item==null?"正式版通道":("更新内容   ·   "+Math.Ceiling(item.Size/1024.0)+" KB"),43,109,300,29,12.5f,accent,true);
        if(item!=null&&!updates.Busy){
            bool focus=Area(g,334,108,135,30,"只影响自动更新提醒",updates.Skip);
            Art.Text(g,updates.Badge?"跳过此版本":"恢复版本提醒",334,108,131,30,12.5f,focus?accent:muted,false,2);
        }
        // DrawToBitmap on a hidden form omits native edit controls.
        if(!Visible)using(var format=new StringFormat{Trimming=StringTrimming.EllipsisCharacter})
            g.DrawString(notes.Text,Art.Tools.GetFont("Microsoft YaHei UI",13,false),Art.Tools.Brush(muted),new RectangleF(44,147,422,78),format);
        if(updates.Downloading){
            Art.Box(g,line,44,248,356,7,3.5f);
            Art.Box(g,accent,44,248,356*updates.Percent/100f,7,3.5f);
            Art.Text(g,updates.Percent+"%",400,235,65,32,13,accent,true,2,"Segoe UI");
        }else{
            Art.Line(g,line,44,235,465,235,1);
            Art.Text(g,item==null?"下载后会验证发布签名和文件完整性。":"更新后自动重启，保留壁纸、快捷项和个人设置。",43,242,425,32,12.5f,muted);
        }
        bool over=Area(g,24,296,462,51,"只检查版本，不自动下载或安装",updates.Toggle);
        if(over)Art.Box(g,Art.C(0xEEEBFA),24,296,462,51,11);
        Art.Text(g,"每天自动检查更新",42,301,220,40,14,ink);
        Switch(g,428,310,s.AutoCheck);
        if(updates.Busy){
            Button(g,350,364,138,updates.Downloading?"取消下载":"取消检查","取消当前操作",updates.Cancel);
        }else if(item!=null){
            Button(g,22,364,109,"重新检查","刷新正式版信息",delegate{updates.Check(true);});
            Button(g,230,364,108,"稍后再说","保留更新提示",Close);
            Button(g,350,364,138,"立即更新","下载、校验并重新启动",updates.Install,true);
        }else{
            Button(g,230,364,108,"关闭","返回",Close);
            Button(g,350,364,138,"检查更新","从 GitHub 检查正式版",delegate{updates.Check(true);},true);
        }
    }
}
}
