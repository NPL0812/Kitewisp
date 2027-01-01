using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace Kite {
internal sealed class SettingsWindow : Sheet {
    LoginState loginState;
    Condition reason;
    bool enabled,missingDisplay;
    static readonly string[] Actions={"运行","暂停","停止并释放"};
    static readonly string[] Tips={"继续渲染动态壁纸","保留当前画面，不再渲染新帧","停止壁纸进程，释放内存和显卡资源"};
    static readonly int[] Widths={73,73,117};
    internal SettingsWindow(Desk desk):base(desk,Brand.Settings,550,587){
        ReadState();
    }
    protected override void ReadState(){
        reason=app.Policy.Reason;enabled=app.SceneActive;
        missingDisplay=s.AllDisplays&&app.Wall.MissingDisplay;
        loginState=app.Login==null?LoginState.Unavailable:app.Login.Read();
    }
    protected override void RefreshStatus(){
        var prior=loginState;var oldReason=reason;bool oldEnabled=enabled,oldMissing=missingDisplay;
        ReadState();
        if(loginState!=prior||reason!=oldReason||enabled!=oldEnabled||missingDisplay!=oldMissing)Invalidate();
    }
    void ToggleLogin(){
        if(app.Login==null)return;
        try{
            var actual=app.Login.Read();
            if(actual!=loginState){Sync();return;}
            app.Login.Set(actual!=LoginState.On);
        }catch(Exception ex){
            MessageBox.Show(this,"开机自启动设置未生效。\n"+ex.Message,Text,MessageBoxButtons.OK,MessageBoxIcon.Information);
        }
        Sync();
    }
    void LoginRow(Graphics g){
        bool on=loginState==LoginState.On;
        string label=on?"已开启":"已关闭";
        if(loginState==LoginState.WindowsDisabled)label="系统已禁用";
        if(loginState==LoginState.Conflict)label="同名冲突";
        if(loginState==LoginState.Unavailable)label="无法读取";
        Art.Box(g,Color.White,22,64,506,82,17);
        bool focus=Area(g,388,82,123,46,"仅对当前 Windows 账户生效，关闭后不影响本次运行",ToggleLogin);
        if(focus)Art.Box(g,Art.C(0xF4F1FE),388,82,123,46,12);
        using(var pen=new Pen(accent,1.9f){StartCap=LineCap.Round,EndCap=LineCap.Round}){
            g.DrawArc(pen,43,84,16,16,-50,280);
            g.DrawLine(pen,51,82,51,91);
        }
        Art.Text(g,"开机自启动",70,76,220,31,15.5f,ink,true);
        Art.Text(g,"登录 Windows 后在托盘运行，自动加载桌面。",43,105,341,26,12.5f,muted);
        Art.Text(g,label,390,84,65,42,12.5f,on?accent:muted,false,2);
        Switch(g,466,95,on);
    }
    void Performance(Graphics g){
        Art.Box(g,Color.White,22,160,506,320,17);
        Art.Text(g,"\uEC4A",40,172,22,34,17,accent,false,1,"Segoe MDL2 Assets");
        Art.Text(g,"性能设置",70,172,111,34,15.5f,ink,true);
        Art.Text(g,s.AllDisplays?"所有屏幕联动":"主屏壁纸",148,173,146,33,12,muted);
        bool reset=Area(g,401,173,110,32,"只恢复五项播放规则的默认值",delegate{s.Rules.Reset();app.ChangeRules();});
        if(reset)Art.Box(g,line,401,173,110,32,11);
        Art.Text(g,"恢复默认",407,173,95,32,12.5f,accent,false,2);
        for(int i=0;i<s.Rules.Values.Length;i++){
            int row=i,y=216+i*43;
            bool active=enabled&&(int)app.Policy.Reason==i;
            Art.Text(g,PlaybackRules.Labels[i],43,y,169,35,13.5f,active?accent:ink,active);
            if(active)Art.Box(g,accent,202,y+14,6,6,3);
            Art.Box(g,Art.C(0xF2F0F8),231,y,275,35,11);
            int x=234;
            for(int n=0;n<3;n++){
                var value=(ActionMode)n;
                bool selected=s.Rules.Values[row]==value;
                bool focus=Area(g,x,y+3,Widths[n],29,PlaybackRules.Labels[i]+"时"+Tips[n],delegate{
                    s.Rules.Values[row]=value;app.ChangeRules();
                });
                if(selected||focus)Art.Box(g,selected?accent:Art.C(0xE4DFF8),x,y+3,Widths[n],29,9);
                Art.Text(g,Actions[n],x,y+3,Widths[n],29,13,selected?Color.White:(focus?accent:muted),selected,1);
                x+=Widths[n]+3;
            }
        }
        Art.Line(g,line,43,435,506,435,1);
        Art.Text(g,"暂停会保留画面，停止会释放壁纸内存。条件解除后自动恢复。",43,440,463,31,12.5f,muted);
    }
    void Displays(Graphics g){
        Art.Box(g,Color.White,22,493,506,73,17);
        Art.Text(g,"\uE7F4",40,503,22,28,16,accent,false,1,"Segoe MDL2 Assets");
        Art.Text(g,"壁纸显示范围",70,502,174,30,15,ink,true);
        Art.Text(g,missingDisplay?"部分副屏未就绪，可切换范围重试。":"组件留在主屏，各屏按比例铺满。",43,532,254,23,12,missingDisplay?Art.C(0xAC581F):muted);
        Art.Box(g,Art.C(0xF2F0F8),302,512,204,35,11);
        for(int i=0;i<2;i++){
            bool both=i==1,selected=s.AllDisplays==both;
            int x=305+100*i;
            bool hover=Area(g,x,515,98,29,both?"所有屏幕播放同一壁纸，按前台窗口统一暂停或停止":"仅在主屏显示壁纸",delegate{
                if(s.AllDisplays!=both){s.AllDisplays=both;app.ChangeRules();}
            });
            if(selected||hover)Art.Box(g,selected?accent:Art.C(0xE4DFF8),x,515,98,29,9);
            Art.Text(g,both?"所有屏幕":"仅主屏",x,515,98,29,13,selected?Color.White:ink,selected,1);
        }
    }
    protected override void Draw(Graphics g){
        Art.Text(g,"\uE713",21,13,34,40,21,accent,false,1,"Segoe MDL2 Assets");
        Art.Text(g,Brand.Settings,64,12,150,42,19,ink,true);
        const string version="v"+Brand.Version;
        int width=40+(int)Math.Ceiling(g.MeasureString(version,Art.Tools.GetFont("Segoe UI",13,true),160,Art.Tools.Format).Width);
        bool focus=Area(g,216,18,width,30,"关于 "+Brand.Name+" · 查看版本、作者和许可",app.ShowAbout);
        Art.Box(g,focus?Art.C(0xE0D9FB):Art.C(0xEEEBFA),216,20,width,26,13);
        Art.Text(g,"\uE946",225,20,15,26,13,accent,false,1,"Segoe MDL2 Assets");
        Art.Text(g,version,245,20,width-36,26,13,accent,true,0,"Segoe UI");
        bool check=Area(g,362,15,116,36,"从 GitHub 检查正式版，管理自动检查",app.Updates.Open);
        Art.Box(g,check?Art.C(0xE0D9FB):Art.C(0xEEEBFA),362,16,116,34,11);
        Art.Text(g,"\uE895",370,16,24,34,14,accent,false,1,"Segoe MDL2 Assets");
        Art.Text(g,app.Updates.Badge?"发现新版":"检查更新",394,16,74,34,13,accent,true,1);
        if(app.Updates.Badge)Art.Box(g,Art.C(0xE95969),467,15,9,9,4.5f);
        CloseButton(g);
        LoginRow(g);
        Performance(g);
        Displays(g);
    }
}
}
