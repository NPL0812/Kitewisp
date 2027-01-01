# Build distributable artifacts locally. Never push, tag, publish or export keys.
param([switch]$Sign)
$ErrorActionPreference='Stop'
Add-Type -AssemblyName System.IO.Compression.FileSystem
$root=$PSScriptRoot
$verify=Join-Path $root 'verify'
$token=[Guid]::NewGuid().ToString('N')
$stage=Join-Path $verify "package-$token"
$source=Join-Path $stage 'source'
$bundle=Join-Path $stage 'Kitewisp'
$out=Join-Path $stage 'artifacts'
if((Get-Item -LiteralPath $verify).Attributes -band [IO.FileAttributes]::ReparsePoint){throw 'Unsafe build directory'}
New-Item -Path $stage -ItemType Directory | Out-Null
Push-Location -LiteralPath $root
try{
    foreach($path in @($source,$bundle,$out)){New-Item -ItemType Directory -Path $path | Out-Null}
    $manual=([string][char]0x4f7f)+[char]0x7528+[char]0x8bf4+[char]0x660e+'.md'
    $docs=@('LICENSE','PRIVACY.md','RELEASES.md','SECURITY.md',$manual)
    $files=$docs+@('README.md','README_EN.md','CHANGELOG.md','CONTRIBUTING.md','UPDATES.md','build.ps1','package.ps1','.gitignore',
        '.github/workflows/build.yml','.github/ISSUE_TEMPLATE/bug_report.md','.github/ISSUE_TEMPLATE/feature_request.md',
        'docs/Kitewisp.png','docs/island.png','verify/Test-Update.ps1','verify/Test-WallpaperLogin.ps1',
        'verify/AllWallpaperLogin.cs','verify/DisplayStressCheck.cs','verify/PerformanceReview.cs','verify/ResumeCheck.cs',
        'src/Kite.ico','src/Wallpaper.hlsl','src/app.manifest')
    foreach($cs in Get-ChildItem -LiteralPath src -File -Filter '*.cs'){$files+=('src/'+$cs.Name)}
    foreach($name in $files){
        $inputFile=Get-Item -LiteralPath $name -Force
        if($inputFile.Attributes -band [IO.FileAttributes]::ReparsePoint){throw "Unexpected link: $name"}
        $destination=Join-Path $source $name
        [IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($destination)) | Out-Null
        Copy-Item -LiteralPath $inputFile.FullName -Destination $destination
    }
    $brand=Get-Content -LiteralPath "$source\src\Brand.cs" -Raw -Encoding UTF8
    if($brand -notmatch 'const string Version="(\d+\.\d+\.\d+)"'){throw 'Cannot identify version'}
    $version=$Matches[1]
    $notes=Get-Content -LiteralPath "$source\CHANGELOG.md" -Raw -Encoding UTF8
    $section=[regex]::Match($notes,('(?ms)^## '+[regex]::Escape($version)+'\r?\n(.*?)(?=^## |\z)'))
    if(!$section.Success){throw "Missing CHANGELOG.md section for $version"}
    $notes=($section.Groups[1].Value.Trim() -split '\r?\n\r?\n')[0].Replace("`r","")
    if(!$notes){throw 'Missing release notes'}
    $sourceName="Kitewisp-$version-source.zip"
    $winName="Kitewisp-$version-win-x64.zip"
    [IO.Compression.ZipFile]::CreateFromDirectory($source,(Join-Path $out $sourceName))
    & "$source\build.ps1" -Check
    Set-Location -LiteralPath $root
    $exe=Join-Path $out 'Kitewisp.exe'
    Copy-Item -LiteralPath "$source\Kitewisp.exe" -Destination $exe
    $info=(Get-Item -LiteralPath $exe).VersionInfo
    if($info.ProductVersion -ne $version -or $info.ProductName -ne 'Kitewisp'){throw 'Wrong binary'}
    foreach($name in $docs){Copy-Item -LiteralPath (Join-Path $source $name) -Destination $bundle}
    Copy-Item -LiteralPath $exe -Destination $bundle
    [IO.Compression.ZipFile]::CreateFromDirectory($bundle,(Join-Path $out $winName),[IO.Compression.CompressionLevel]::Optimal,$true)
    if($Sign){
        $pin=[regex]::Match((Get-Content "$source\src\UpdateFeed.cs" -Raw -Encoding UTF8),'const string Modulus="([^"]+)"').Groups[1].Value
        $cert=Get-Item -LiteralPath 'Cert:\CurrentUser\My\A23B3E6179330C02237CE20FB757382C01F56B15'
        $rsa=[System.Security.Cryptography.X509Certificates.RSACertificateExtensions]::GetRSAPrivateKey($cert)
        try{
            if(!$rsa -or [Convert]::ToBase64String($rsa.ExportParameters($false).Modulus) -cne $pin){throw 'Manifest key does not match this application'}
            $size=(Get-Item -LiteralPath $exe).Length
            $hash=(Get-FileHash -Algorithm SHA256 -LiteralPath $exe).Hash
            $body=[Text.Encoding]::UTF8.GetBytes("Kitewisp/windows-x64/1`n$version`n$size`n$hash`n$notes")
            $algorithm=[Security.Cryptography.HashAlgorithmName]::SHA256
            $padding=[Security.Cryptography.RSASignaturePadding]::Pkcs1
            $sig=$rsa.SignData($body,$algorithm,$padding)
            if(!$rsa.VerifyData($body,$sig,$algorithm,$padding) -or $body.Length+$sig.Length -gt 65536 -or $size -gt 64MB){throw 'Invalid manifest'}
            [IO.File]::WriteAllBytes((Join-Path $out 'Kitewisp.update'),[byte[]]($sig+$body))
        }finally{if($rsa){$rsa.Dispose()}}
    }
    $checks=foreach($file in Get-ChildItem -LiteralPath $out -File | Sort-Object Name){
        (Get-FileHash -Algorithm SHA256 -LiteralPath $file.FullName).Hash.ToLowerInvariant()+'  '+$file.Name
    }
    Set-Content -LiteralPath "$out\SHA256SUMS.txt" -Encoding ASCII -Value $checks
    $dist=Join-Path $root 'dist'
    $target=if($Sign){$dist}else{Join-Path $dist "v$version-unsigned"}
    foreach($path in @($dist,$target)){
        if(!(Test-Path -LiteralPath $path)){New-Item -ItemType Directory -Path $path | Out-Null}
        if((Get-Item -LiteralPath $path).Attributes -band [IO.FileAttributes]::ReparsePoint){throw 'Unsafe output directory'}
    }
    foreach($file in Get-ChildItem -LiteralPath $out -File){
        $dest=Join-Path $target $file.Name
        if((Test-Path -LiteralPath $dest) -and ((Get-Item -LiteralPath $dest).Attributes -band ([IO.FileAttributes]::ReparsePoint -bor [IO.FileAttributes]::Directory))){throw 'Unsafe output file'}
        Copy-Item -LiteralPath $file.FullName -Destination $dest -Force
    }
    Write-Output "Prepared local files in $target"
}finally{
    Pop-Location
    if((Resolve-Path -LiteralPath $stage).Path -eq (Join-Path $verify "package-$token") -and
        !((Get-Item -LiteralPath $stage).Attributes -band [IO.FileAttributes]::ReparsePoint) -and
        !(Get-ChildItem -LiteralPath $stage -Recurse -Force -Attributes ReparsePoint)){
        Remove-Item -LiteralPath $stage -Recurse -Force
    }
}
