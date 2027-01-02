# Kitewisp

**Desktop widgets and live wallpapers for Windows 11 x64** · [简体中文](README.md) · [GPL-3.0-only](LICENSE)

Kitewisp places images, animations and videos behind desktop icons. A clock, moon phase card, shortcut dock and focus timer can run independently on the primary display. Full-screen applications release the wallpaper process by default.

## [⬇️ Download Kitewisp for Windows 11 x64 (portable ZIP)](https://github.com/NPL0812/Kitewisp/releases/download/v1.0.0/Kitewisp-1.0.0-win-x64.zip)

Right-click the downloaded ZIP, select **Extract All** and choose a writable location such as Documents. Open the extracted `Kitewisp` folder and double-click **`Kitewisp.exe`**.

The link above is all you need to run Kitewisp. The green **Code** button’s **Download ZIP** option downloads the source code.

**Contact the author** · [194385352@qq.com](mailto:194385352@qq.com)

![Kitewisp with an empty wallpaper library and widget controls](docs/Kitewisp.png)

## Getting started

1. The interface is in Simplified Chinese. On first launch, the clock, moon phase and shortcut dock appear on your desktop. Live wallpapers are off by default.
2. Open **壁纸库** (Wallpaper library) to import a local image, GIF, animated WebP, APNG or video. Double-click a card to apply it. Video support depends on installed Windows codecs.
3. Use **桌面布局** (Desktop layout) to adjust widgets. The gear opens **设置** (Settings), where you can choose playback rules, displays and optional startup at sign-in. Click the version number for license details.
4. Closing the window keeps the tray app running. Right-click the paper plane and select **退出 Kitewisp** to quit.

Kitewisp can read some locally installed Steam Workshop projects. It does not run wallpaper web pages, scripts or external wallpaper applications. Some scenes render only the main image or video layer. Third-party wallpapers are not included.

![Focus and media controls with sample data](docs/island.png)

## Building from source

On Windows 11 x64 with .NET Framework 4.8, run the following in PowerShell from a writable source directory. No NuGet packages are required.

~~~powershell
.\build.ps1 -Check
~~~

The build produces `Kitewisp.exe` and writes local test results to `verify/checks.txt`. Exit any copy running from that folder before rebuilding.

## Updates and privacy

Open **设置 → 检查更新** to check for stable GitHub Releases. Daily background checks are off by default. Downloads require confirmation and are verified against a signed manifest. For manual upgrades, quit the previous version from the tray. Replace the executable and retain `Kite.ini` and `Wallpapers/`. Missing files leave your selection intact. The app never substitutes a different wallpaper automatically.

Preferences can contain personal file paths. Test output can contain previews and media titles. Review and redact these before sharing. See the [privacy notes](PRIVACY.md), [security reporting instructions](SECURITY.md) and [contribution guide](CONTRIBUTING.md) in Chinese. Please report security issues privately through GitHub Security Advisories when available.

## License

Copyright © 2026 NPL0812

The source code and original app icon are distributed under [GNU GPL version 3 only](LICENSE). Third-party artwork, previews, media and other application icons remain subject to their respective rights and licenses.
