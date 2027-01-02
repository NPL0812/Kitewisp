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
    readonly Label contact=new Label();
    readonly LinkLabel email=new LinkLabel();
    readonly Button copy=new Button();
    readonly Timer resetCopy=new Timer{Interval=2000};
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
        foreach(var button in new[]{update,copy}){
            button.FlatStyle=FlatStyle.Flat;button.FlatAppearance.BorderSize=0;
            button.ForeColor=Art.C(0x604BB6);button.BackColor=Art.C(0xEAE6FA);
        }
        update.Text="检查更新";
        update.Click+=delegate{check();};
        contact.Text="联系作者";contact.TextAlign=ContentAlignment.MiddleLeft;
        email.Name="AuthorEmail";email.Text=Brand.ContactEmail;
        email.TextAlign=ContentAlignment.MiddleLeft;email.LinkColor=update.ForeColor;
        email.ActiveLinkColor=Art.C(0x493497);email.LinkBehavior=LinkBehavior.HoverUnderline;
        email.AccessibleName="写邮件给作者 "+Brand.ContactEmail;
        email.LinkClicked+=delegate{
            try{
                using(var client=System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(
                    "mailto:"+Brand.ContactEmail){UseShellExecute=true})){}
            }catch(System.ComponentModel.Win32Exception){
                MessageBox.Show(this,"无法打开默认邮件应用，请点击「复制邮箱」后手动写信。",Text);
            }
        };
        copy.Text="复制邮箱";copy.Name="CopyEmail";
        copy.Click+=delegate{
            try{Clipboard.SetText(Brand.ContactEmail);copy.Text="已复制";}
            catch(System.Runtime.InteropServices.ExternalException){copy.Text="请重试";}
            resetCopy.Stop();resetCopy.Start();
        };
        resetCopy.Tick+=delegate{resetCopy.Stop();copy.Text="复制邮箱";};
        Controls.AddRange(new Control[]{heading,update,notice,contact,email,copy,license});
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
        notice.Bounds=Rectangle.Round(new RectangleF(24*scale,57*scale,652*scale,65*scale));
        contact.Font=email.Font=copy.Font=bodyFont;
        contact.Bounds=Rectangle.Round(new RectangleF(24*scale,125*scale,68*scale,30*scale));
        email.Bounds=Rectangle.Round(new RectangleF(94*scale,125*scale,165*scale,30*scale));
        copy.Bounds=Rectangle.Round(new RectangleF(265*scale,125*scale,90*scale,30*scale));
        license.Bounds=Rectangle.Round(new RectangleF(24*scale,169*scale,652*scale,337*scale));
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
            resetCopy.Dispose();
            if(titleFont!=null){titleFont.Dispose();titleFont=null;}
            if(bodyFont!=null){bodyFont.Dispose();bodyFont=null;}
            if(codeFont!=null){codeFont.Dispose();codeFont=null;}
        }
    }
}
}
