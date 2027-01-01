// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Drawing;
using System.IO;
using System.Windows.Forms;

namespace Kite {
// The license is loaded only while the user is viewing this window.
internal sealed class AboutWindow : AdaptiveForm {
    readonly Label heading=new Label();
    readonly Label notice=new Label();
    readonly Button update=new Button();
    readonly TextBox license=new TextBox();
    Font titleFont,bodyFont,codeFont;

    internal static string LicenseText(){
        using(var input=typeof(AboutWindow).Assembly.GetManifestResourceStream("Kitewisp.LICENSE")){
            if(input==null)return "GNU General Public License v3.0     https://www.gnu.org/licenses/gpl-3.0.html";
            using(var reader=new StreamReader(input))
                return reader.ReadToEnd().Replace("\r\n","\n").Replace("\n",Environment.NewLine);
        }
    }
    internal AboutWindow(Icon icon,Action check){
        Text="关于 "+Brand.Name;Icon=icon;
        StartPosition=FormStartPosition.CenterScreen;
        FormBorderStyle=FormBorderStyle.FixedDialog;
        MinimizeBox=MaximizeBox=false;AutoScaleMode=AutoScaleMode.None;
        BackColor=Art.C(0xF7F6FC);ForeColor=Art.C(0x26233C);
        heading.Text=Brand.Name+"   "+Brand.Version;
        notice.Text=Brand.Copyright+"     ·     "+Brand.License+"\r\n"+
            "你可以按下方许可条款修改和再分发本软件。本软件不提供担保。\r\n"+
            "第三方壁纸、场景及预览素材由各自的权利人授权。";
        license.Multiline=true;license.ReadOnly=true;license.WordWrap=false;
        license.ScrollBars=ScrollBars.Both;license.BackColor=Color.White;
        license.ForeColor=ForeColor;license.BorderStyle=BorderStyle.FixedSingle;
        license.MaxLength=0;license.Text=LicenseText();license.Select(0,0);
        update.Text="检查更新";update.FlatStyle=FlatStyle.Flat;update.FlatAppearance.BorderSize=0;
        update.ForeColor=Art.C(0x604BB6);update.BackColor=Art.C(0xEAE6FA);
        update.Click+=delegate{check();};
        Controls.AddRange(new Control[]{heading,notice,license,update});
        FitInitially(700,530);
    }
    protected override void ScaleContent(float scale){
        var title=titleFont;var body=bodyFont;var code=codeFont;
        heading.Font=titleFont=new Font("Segoe UI",22*scale,FontStyle.Bold,GraphicsUnit.Pixel);
        notice.Font=bodyFont=new Font("Microsoft YaHei UI",13*scale,GraphicsUnit.Pixel);
        license.Font=codeFont=new Font("Consolas",13*scale,GraphicsUnit.Pixel);
        heading.Bounds=Rectangle.Round(new RectangleF(24*scale,15*scale,515*scale,35*scale));
        update.Font=bodyFont;
        update.Bounds=Rectangle.Round(new RectangleF(554*scale,16*scale,121*scale,33*scale));
        notice.Bounds=Rectangle.Round(new RectangleF(24*scale,57*scale,652*scale,72*scale));
        license.Bounds=Rectangle.Round(new RectangleF(24*scale,132*scale,652*scale,374*scale));
        if(title!=null)title.Dispose();
        if(body!=null)body.Dispose();
        if(code!=null)code.Dispose();
    }
    protected override bool ProcessCmdKey(ref Message msg,Keys key){
        if(key==Keys.Escape){Close();return true;}
        return base.ProcessCmdKey(ref msg,key);
    }
    protected override void Dispose(bool disposing){
        base.Dispose(disposing);
        if(disposing){
            if(titleFont!=null){titleFont.Dispose();titleFont=null;}
            if(bodyFont!=null){bodyFont.Dispose();bodyFont=null;}
            if(codeFont!=null){codeFont.Dispose();codeFont=null;}
        }
    }
}
}
