# 参与 Kitewisp 开发

## 报告问题

在「设置」顶部查看版本。请说明 Windows 版本、屏幕数量和缩放比例，列出能复现问题的最短步骤、预期结果和实际现象。涉及壁纸时说明文件格式和播放规则即可。安全问题请走[私密报告流程](SECURITY.md)。

## 构建和测试

在 Windows 11 x64 的独立可写目录中使用 PowerShell。构建使用系统自带的 .NET Framework 4.8 编译器和 Windows 接口，无需安装 NuGet 包。

~~~powershell
.\build.ps1 -Check
~~~

自检结果位于 `verify/checks.txt`。若同目录的程序仍在运行，使用 `.\build.ps1 -Stage -Check` 生成 `Kitewisp.next.exe`。替换文件前先从托盘完全退出运行中的版本。

可选的播放测试需要本地可用素材、图形设备和交互式 Windows 桌面。测试在独立临时目录建立配置，读取本机壁纸库。没有适用素材时会输出 `SKIP`。

~~~powershell
.\verify\Test-WallpaperLogin.ps1 -DuringLoad
.\verify\Test-WallpaperLogin.ps1
~~~

第一条检查切换期间的暂停、停止和取消，需要视频及另一项可播放素材。第二条逐项检查保存和恢复，可能耗时数分钟。输出的报告可能包含媒体名称。

## 提交前

1. 让一次改动解决一个明确问题。说明行为变化、兼容性及实际完成的测试。
2. 新增依赖前先讨论用途、许可及部署影响。优先复用系统组件。
3. 检查 `git status --short` 和 `git diff --cached`。只提交可公开分发的源码和素材，排除本地配置、截图、日志、壁纸和二进制文件。
4. 核对 `git var GIT_AUTHOR_IDENT` 和 `git var GIT_COMMITTER_IDENT`。如需隐藏邮箱，请使用 GitHub 邮箱设置中提供的 noreply 地址。
5. 请确认有权以 [GPL-3.0-only](LICENSE) 提交相关贡献，并保留适用的版权声明。

## 发布版本

请从同一份已核对的源码构建程序并生成源码包。发布预编译程序时，将对应源码包放在同一发布页面，保留许可全文和版权声明。发布前在新目录中解压源码包，运行自检，检查压缩包中没有配置、缓存、调试样张或第三方素材。不要直接压缩正在使用的程序目录。
