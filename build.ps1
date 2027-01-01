param([switch]$Check,[switch]$Stage)
$ErrorActionPreference='Stop'
Set-Location -LiteralPath $PSScriptRoot
$csc=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path -LiteralPath $csc)) { throw 'The Windows .NET Framework 4.x compiler is unavailable.' }
$release='Kitewisp.exe'
$name=$release
if($Stage){$name='Kitewisp.next.exe'}
New-Item -Path 'verify' -ItemType Directory -Force | Out-Null
$compilerOptions=@('/nologo','/target:winexe','/platform:x64','/codepage:65001','/optimize+','/win32manifest:src\app.manifest','/resource:src\Wallpaper.hlsl,Kite.Wallpaper.hlsl','/r:Accessibility.dll','/r:System.Drawing.dll','/r:System.Windows.Forms.dll','/r:System.Web.Extensions.dll','/r:System.Runtime.Serialization.dll')
$compilerOptions+='/resource:LICENSE,Kitewisp.LICENSE'
$wpf=Join-Path (Split-Path -Parent $csc) 'WPF'
$compilerOptions+="/r:$wpf\WindowsBase.dll"
$compilerOptions+="/r:$wpf\PresentationCore.dll"
$compilerOptions+='/r:System.Xaml.dll'
# Desktop .NET projects can reference the built-in Windows media session API.
$meta=Join-Path $env:WINDIR 'System32\WinMetadata'
$runtime=Split-Path -Parent $csc
$compilerOptions+=@("/r:$meta\Windows.Media.winmd","/r:$meta\Windows.Foundation.winmd","/r:$meta\Windows.Storage.winmd","/r:$runtime\System.Runtime.dll","/r:$runtime\System.Runtime.InteropServices.WindowsRuntime.dll","/r:$runtime\System.Runtime.WindowsRuntime.dll")
if (Test-Path -LiteralPath 'src\Kite.ico') {$compilerOptions+='/win32icon:src\Kite.ico'}
# csc embeds the output filename in the assembly and Explorer properties.
# Compile under the final name even while the installed version is running.
$destination=Join-Path $PSScriptRoot $name
$output=$destination
$staging=$null
if($Stage){
  $verify=(Get-Item -LiteralPath (Join-Path $PSScriptRoot 'verify'))
  if($verify.Attributes -band [IO.FileAttributes]::ReparsePoint){throw 'Unexpected staging parent'}
  if((Test-Path -LiteralPath $destination) -and ((Get-Item -LiteralPath $destination).Attributes -band
      ([IO.FileAttributes]::ReparsePoint -bor [IO.FileAttributes]::Directory))){throw 'Unexpected staging destination'}
  $staging=New-Item -ItemType Directory -Path (Join-Path $verify.FullName ('stage-'+[Guid]::NewGuid().ToString('N')))
  $output=Join-Path $staging.FullName $release
}
try{
  & $csc @compilerOptions "/out:$output" 'src\*.cs'
  if($LASTEXITCODE -ne 0){throw 'C# compilation failed'}
  if($Stage){Move-Item -LiteralPath $output -Destination $destination -Force}
}finally{
  if($staging){
    if(Test-Path -LiteralPath $output){Remove-Item -LiteralPath $output}
    [IO.Directory]::Delete($staging.FullName,$false)
  }
}
if($Check) {
  $test = Start-Process -FilePath (Join-Path $PSScriptRoot $name) -ArgumentList '--check' -WindowStyle Hidden -Wait -PassThru
  if($test.ExitCode -ne 0) {Get-Content -LiteralPath Kite.log -Tail 12;throw 'Check failed'}
  Get-Content -LiteralPath 'verify\checks.txt' -Encoding UTF8
}
