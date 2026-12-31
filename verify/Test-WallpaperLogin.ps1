param([switch]$DuringLoad)
# Run from PowerShell. Build in a fresh folder so preferences, events and
# windows remain independent of a running copy of the desktop app.
$ErrorActionPreference='Stop'
$verify=(Resolve-Path -LiteralPath $PSScriptRoot).Path
if((Get-Item -LiteralPath $verify).Attributes -band [IO.FileAttributes]::ReparsePoint){throw 'Unexpected verify path'}
$root=Split-Path -Parent $verify
$case=Join-Path $verify ('LoginBatch-'+[guid]::NewGuid().ToString('N'))
$framework=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$compiler=Join-Path $framework 'csc.exe'
$opts=@('/nologo','/target:exe','/platform:x64','/codepage:65001','/optimize+','/win32manifest:src\app.manifest','/resource:src\Wallpaper.hlsl,Kite.Wallpaper.hlsl','/r:System.Drawing.dll','/r:System.Windows.Forms.dll','/r:System.Web.Extensions.dll',"/r:$framework\WPF\WindowsBase.dll","/r:$framework\WPF\PresentationCore.dll",'/r:System.Xaml.dll','/r:Accessibility.dll')
$meta="$env:WINDIR\System32\WinMetadata"
$opts+=@("/r:$meta\Windows.Media.winmd","/r:$meta\Windows.Foundation.winmd","/r:$meta\Windows.Storage.winmd","/r:$framework\System.Runtime.WindowsRuntime.dll","/r:$framework\System.Runtime.InteropServices.WindowsRuntime.dll","/r:$framework\System.Runtime.dll")


function Set-LoginTestSource([string]$source,[string]$needle,[string]$replacement) {
    $index=$source.IndexOf($needle,[StringComparison]::Ordinal)
    if($index -lt 0 -or $index -ne $source.LastIndexOf($needle,[StringComparison]::Ordinal)){
        throw "Source changed, check test isolation before continuing: $needle"
    }
    return $source.Replace($needle,$replacement)
}

function Remove-LoginTestFolder([string]$path){
    $path=(Resolve-Path -LiteralPath $path).Path
    if([IO.Path]::GetDirectoryName($path) -ne $verify -or [IO.Path]::GetFileName($path) -notmatch '^LoginBatch-[0-9a-f]{32}$' -or
        -not (Test-Path -LiteralPath (Join-Path $path 'isolated.test') -PathType Leaf) -or
        ((Get-Item -LiteralPath $path).Attributes -band [IO.FileAttributes]::ReparsePoint)){throw 'Unexpected login test path'}
    $items=@(Get-ChildItem -LiteralPath $path -Force -Recurse)
    $names=@('expected.txt','isolated.test','Kite.ini','LoginBatch.exe','progress.tsv','render.txt','result.txt','samples.txt','Kite.log',
             'Desk.cs','WallpaperHost.cs','MediaImport.cs','Library.cs')
    foreach($item in $items){
        if(-not $item.FullName.StartsWith($path+'\',[System.StringComparison]::OrdinalIgnoreCase) -or
           ($item.Attributes -band [IO.FileAttributes]::ReparsePoint)){throw 'Unexpected item in login test'}
        if(-not $item.PSIsContainer -and $item.Name -notin $names -and $item.Name -notmatch '^.+-[0-9]+-[0-9]+\.mp4$'){
            throw "Unrecognized test artifact $($item.Name)"
        }
    }
    foreach($item in $items){if(-not $item.PSIsContainer){Remove-Item -LiteralPath $item.FullName}}
    foreach($item in ($items | Where-Object PSIsContainer | Sort-Object {$_.FullName.Length} -Descending)){[IO.Directory]::Delete($item.FullName,$false)}
    [IO.Directory]::Delete($path,$false)
}

$null=New-Item -Path $case -ItemType Directory
$null=New-Item -Path (Join-Path $case 'isolated.test') -ItemType File
Push-Location -LiteralPath $root
try {
    # Use the real preferences, selection, monitor and startup code. Skip the
    # live tray, global control events, widget attachment and desktop icons.
    $deskInit=@'
            if(mode=="--tray"){
                saves=new PreferenceWriter(Prefs);
                monitor=new PlaybackMonitor();
                host=AllWallpaperLogin.Root.Handle;
                RefreshPlayback();
                return;
            }
            heartbeat.Interval=500;
'@
    $sources=@()
    foreach($module in Get-ChildItem -LiteralPath .\src -Filter '*.cs' -File){
        if($module.Name -notin @('Desk.cs','WallpaperHost.cs','MediaImport.cs','Library.cs')){
            $sources+=$module.FullName
            continue
        }
        $text=Get-Content -LiteralPath $module.FullName -Raw -Encoding UTF8
        switch($module.Name){
            'Desk.cs' {
                $text=Set-LoginTestSource $text 'heartbeat.Interval=500;' $deskInit
                $text=Set-LoginTestSource $text 'internal Desk(string mode,' 'internal static Desk ForLoginTest(){return new Desk("--tray",null);} internal Desk(string mode,'
            }
            'WallpaperHost.cs' {
                $text=Set-LoginTestSource $text 'device.Frame((float)motionTime,file);' 'device.Frame((float)motionTime,null,AllWallpaperLogin.Sample);'
            }
            'Library.cs' {
                $text=Set-LoginTestSource $text 'Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"Wallpapers")' 'Path.Combine(AllWallpaperLogin.ProjectRoot,"Wallpapers")'
                # Reuse the real embedded-video cache read-only. Any new
                # extractions still go below the isolated executable.
                $text=Set-LoginTestSource $text 'if(file.Exists&&file.Length==VideoLength)' 'if(!file.Exists)file=new FileInfo(Path.Combine(AllWallpaperLogin.ProjectRoot,"Wallpapers",".video-cache",file.Name)); if(file.Exists&&file.Length==VideoLength)'
            }
            default {
                $text=Set-LoginTestSource $text 'Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"Wallpapers",' 'Path.Combine(AllWallpaperLogin.ProjectRoot,"Wallpapers",'
            }
        }
        $file=Join-Path $case $module.Name
        Set-Content -LiteralPath $file -Value $text -Encoding UTF8
        $sources+=$file
    }
    $exe=Join-Path $case 'LoginBatch.exe'
    & $compiler @opts /main:Kite.AllWallpaperLogin "/out:$exe" @sources 'verify\ResumeCheck.cs' 'verify\AllWallpaperLogin.cs'
    if($LASTEXITCODE -ne 0){throw 'Test compilation failed'}
    if($DuringLoad){ & $exe --during-load }else{ & $exe }
    $result=$LASTEXITCODE
    $log=Join-Path $case 'Kite.log'
    if(Test-Path -LiteralPath $log){Get-Content -LiteralPath $log -Encoding UTF8 -Tail 12}
    if($result -ne 0){throw "Wallpaper recovery test failed ($result)"}
    if($DuringLoad){return}
    $report=Join-Path $verify 'login-batch-last.tsv'
    if((Test-Path -LiteralPath $report) -and ((Get-Item -LiteralPath $report).Attributes -band [IO.FileAttributes]::ReparsePoint)){throw 'Unexpected report path'}
    if(Test-Path -LiteralPath (Join-Path $case 'progress.tsv')){
        Copy-Item -LiteralPath (Join-Path $case 'progress.tsv') -Destination $report
    }
} finally {
    Pop-Location
    Remove-LoginTestFolder $case
}
