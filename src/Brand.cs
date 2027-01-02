// SPDX-License-Identifier: GPL-3.0-only
using System.Reflection;

[assembly: AssemblyTitle(Kite.Brand.Name)]
[assembly: AssemblyProduct(Kite.Brand.Name)]
[assembly: AssemblyDescription("动态壁纸与桌面组件")]
[assembly: AssemblyCopyright(Kite.Brand.Copyright)]
[assembly: AssemblyVersion(Kite.Brand.Version+".0")]
[assembly: AssemblyFileVersion(Kite.Brand.Version+".0")]
[assembly: AssemblyInformationalVersion(Kite.Brand.Version)]

namespace Kite {
internal static class Brand {
    internal const string Name="Kitewisp";
    internal const string Version="1.0.0";
    internal const string Copyright="Copyright © 2026 NPL0812";
    internal const string ContactEmail="194385352@qq.com";
    internal const string License="GPL-3.0-only";
    internal const string Ipc=@"Local\Kitewisp.";
    internal const string Prefix=Name+" · ";
    internal const string Exit="退出 "+Name;
    internal const string Settings=Prefix+"设置";
    internal const string Gallery=Prefix+"壁纸库";
    internal const string LoginDescription="登录 Windows 时在托盘启动 "+Name;
}
}
