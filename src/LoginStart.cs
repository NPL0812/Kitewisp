using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;
using System.Windows.Forms;
using Microsoft.Win32;

namespace Kite {
internal enum LoginState { Off, On, WindowsDisabled, Conflict, Unavailable }

// The current user's visible Startup shortcut is the source of truth. Opening
// settings and reading Kite.ini never register the app or change Windows policy.
internal sealed class LoginStart {
    const string FileName=Brand.Name+".lnk";
    const string Arguments="--tray";
    readonly string folder,exe;
    readonly bool production;
    internal LoginStart(string testFolder=null){
        production=testFolder==null;
        folder=testFolder??Environment.GetFolderPath(Environment.SpecialFolder.Startup,Environment.SpecialFolderOption.DoNotVerify);
        exe=Application.ExecutablePath;
    }
    internal string LinkPath {get{return Path.Combine(folder,FileName);}}
    static readonly Guid ShellLinkClass=new Guid("00021401-0000-0000-C000-000000000046");
    [ComImport,Guid("000214F9-0000-0000-C000-000000000046"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IShellLinkW {
        void GetPath([Out,MarshalAs(UnmanagedType.LPWStr)]StringBuilder path,int count,IntPtr details,int flags);
        void GetIDList(out IntPtr list);
        void SetIDList(IntPtr list);
        void GetDescription([Out,MarshalAs(UnmanagedType.LPWStr)]StringBuilder text,int count);
        void SetDescription([MarshalAs(UnmanagedType.LPWStr)]string text);
        void GetWorkingDirectory([Out,MarshalAs(UnmanagedType.LPWStr)]StringBuilder path,int count);
        void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)]string path);
        void GetArguments([Out,MarshalAs(UnmanagedType.LPWStr)]StringBuilder args,int count);
        void SetArguments([MarshalAs(UnmanagedType.LPWStr)]string args);
        void GetHotkey(out short key);
        void SetHotkey(short key);
        void GetShowCmd(out int cmd);
        void SetShowCmd(int cmd);
        void GetIconLocation([Out,MarshalAs(UnmanagedType.LPWStr)]StringBuilder path,int count,out int index);
        void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)]string path,int index);
        void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)]string path,int flags);
        void Resolve(IntPtr owner,int flags);
        void SetPath([MarshalAs(UnmanagedType.LPWStr)]string path);
    }
    static IShellLinkW NewLink(){
        return (IShellLinkW)Activator.CreateInstance(Type.GetTypeFromCLSID(ShellLinkClass,true));
    }
    bool Ours(){
        var link=NewLink();
        try{
            ((IPersistFile)link).Load(LinkPath,0);
            // A longer path or argument cannot match. Leave room for at least
            // one mismatching character and a terminator when COM truncates.
            var path=new StringBuilder(Math.Max(260,exe.Length+2));
            var args=new StringBuilder(64);
            link.GetPath(path,path.Capacity,IntPtr.Zero,4);
            link.GetArguments(args,args.Capacity);
            return String.Equals(path.ToString(),exe,StringComparison.OrdinalIgnoreCase)&&args.ToString()==Arguments;
        }finally{Marshal.FinalReleaseComObject(link);}
    }
    bool BlockedByWindows(){
        if(!production)return false;
        // A Task Manager decision is shown to the user, never overwritten.
        using(var k=Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\StartupFolder",false)){
            var bytes=k==null?null:k.GetValue(FileName) as byte[];
            return bytes!=null&&bytes.Length>0&&(bytes[0]==3||bytes[0]==7);
        }
    }
    internal LoginState Read(){
        try{
            if(String.IsNullOrEmpty(folder))return LoginState.Unavailable;
            if(!File.Exists(LinkPath))return LoginState.Off;
            if((File.GetAttributes(LinkPath)&FileAttributes.ReparsePoint)!=0||!Ours())return LoginState.Conflict;
            return BlockedByWindows()?LoginState.WindowsDisabled:LoginState.On;
        }catch(Exception){return LoginState.Unavailable;}
    }
    internal void Set(bool enabled){
        var state=Read();
        if(state==LoginState.Conflict)throw new IOException("启动文件夹里已有同名的其他快捷方式，已保留原文件。");
        if(state==LoginState.Unavailable)throw new IOException("无法读取当前账户的启动文件夹。");
        if(!enabled){
            if(state!=LoginState.Off)File.Delete(LinkPath);
            if(Read()!=LoginState.Off)throw new IOException("未能移除 "+Brand.Name+" 的启动快捷方式。");
            return;
        }
        if(state==LoginState.On)return;
        if(state==LoginState.Off){
            Directory.CreateDirectory(folder);
            var shortcut=NewLink();
            try{
                shortcut.SetPath(exe);
                shortcut.SetWorkingDirectory(Path.GetDirectoryName(exe));
                shortcut.SetArguments(Arguments);
                shortcut.SetDescription(Brand.LoginDescription);
                shortcut.SetIconLocation(exe,0);
                if(File.Exists(LinkPath))throw new IOException("同名快捷方式已存在，无法覆盖。");
                ((IPersistFile)shortcut).Save(LinkPath,true);
            }finally{Marshal.FinalReleaseComObject(shortcut);}
        }
        var result=Read();
        if(result==LoginState.WindowsDisabled)throw new IOException("Windows 已禁用此启动项。请在 Windows 设置 → 应用 → 启动 中启用 "+Brand.Name+"。");
        if(result!=LoginState.On)throw new IOException("未能确认启动快捷方式，请检查启动文件夹的权限。");
    }
}
}
