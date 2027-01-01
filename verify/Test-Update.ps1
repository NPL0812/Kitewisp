# Compile an isolated copy with an ephemeral signing key, local transport and
# no real desktop. Both success and failed startup use the actual installer.
$ErrorActionPreference='Stop'
$repo=Split-Path $PSScriptRoot -Parent
$token=[Guid]::NewGuid().ToString('N')
$dir=Join-Path $PSScriptRoot "test-update-$token"
if((Get-Item -LiteralPath $PSScriptRoot).Attributes -band [IO.FileAttributes]::ReparsePoint){throw 'Unexpected verification path'}
New-Item -ItemType Directory -Path $dir | Out-Null
$rsa=[Security.Cryptography.RSACryptoServiceProvider]::new(3072)
$rsa.PersistKeyInCsp=$false
Push-Location -LiteralPath $dir
try{
    $modulus=[Convert]::ToBase64String($rsa.ExportParameters($false).Modulus)
    Copy-Item -LiteralPath (Join-Path $repo 'src') -Destination $dir -Recurse
    Copy-Item -LiteralPath (Join-Path $repo 'LICENSE'),(Join-Path $repo 'build.ps1') -Destination $dir
    $feed=Get-Content src\UpdateFeed.cs -Raw -Encoding UTF8
    $feed=$feed -replace 'const string Modulus="[^"]+";',('const string Modulus="'+$modulus+'";')
    $fixture=@'
    static bool Fetch(string url,Stream output,int size,Action<int> progress,CancellationToken token){
        string file=url.EndsWith("Kitewisp.update")?"mock.update":"mock.bin";
        using(var input=File.OpenRead(file))Copy(input,output,size,progress,token);
        return true;
    }
    static bool UnusedFetch(
'@
    if(!$feed.Contains('static bool Fetch(')){throw 'Feed entry changed'}
    $feed.Replace('static bool Fetch(',$fixture) | Set-Content src\UpdateFeed.cs -Encoding UTF8
    $brand=(Get-Content src\Brand.cs -Raw -Encoding UTF8).Replace('Local\Kitewisp.','Local\KitewispTest.'+$token+'.')
    $desk=Get-Content src\Desk.cs -Raw -Encoding UTF8
    $fake=@'
    [STAThread] static int Main(string[] args) {
        try{
            if(args[0]=="--apply-update")return UpdateStage.Apply(args);
            if(args[0]=="--updated"||args[0]=="--rollback"){
                if(args[0]=="--updated"&&File.Exists("fail.flag"))return 9;
                UpdateStage.Started(args[1],args[0]=="--updated");
                Thread.Sleep(2400);
                File.WriteAllText("result",args[0]+" "+Brand.Version);
                return 0;
            }
            var stage=new UpdateStage();
            var item=UpdateFeed.Check(CancellationToken.None);
            try{
                stage.Prepare(item,null,CancellationToken.None);
                if(args[0]=="cancel"){stage.Cancel();return 0;}
                if(args[0]=="corrupt")File.AppendAllText(Directory.GetFiles(".",".kite-update-*.part")[0],"!");
                stage.Begin(false);
            }catch{stage.Cancel();throw;}
            return 0;
        }catch(Exception ex){File.WriteAllText("failed.txt",ex.ToString());return 10;}
    }
    static int OriginalMain(string[] args) {
'@
    if(!$desk.Contains('[STAThread] static int Main(string[] args) {')){throw 'Program entry changed'}
    $desk.Replace('[STAThread] static int Main(string[] args) {',$fake) | Set-Content src\Desk.cs -Encoding UTF8
    foreach($version in @('1.0.0','0.9.9')){
        ($brand -replace 'const string Version="[^"]+";',('const string Version="'+$version+'";')) | Set-Content src\Brand.cs -Encoding UTF8
        & .\build.ps1
        Copy-Item -LiteralPath .\Kitewisp.exe -Destination $(if($version -eq '1.0.0'){'mock.bin'}else{'original.bin'})
    }
    $sha=(Get-FileHash mock.bin).Hash
    $old=(Get-FileHash original.bin).Hash
    $body=[Text.Encoding]::UTF8.GetBytes("Kitewisp/windows-x64/1`n1.0.0`n$((Get-Item mock.bin).Length)`n$sha`nTest release")
    $sig=$rsa.SignData($body,[Security.Cryptography.HashAlgorithmName]::SHA256,[Security.Cryptography.RSASignaturePadding]::Pkcs1)
    [IO.File]::WriteAllBytes((Join-Path $dir 'mock.update'),[byte[]]($sig+$body))
    New-Item -Path Wallpapers -ItemType Directory | Out-Null
    Set-Content -LiteralPath Wallpapers\marker -Value 'wallpaper'
    Set-Content -LiteralPath Kite.ini -Value 'pref'
    foreach($case in @('cancel','corrupt','failed-start','success')){
        Copy-Item -LiteralPath original.bin -Destination Kitewisp.exe -Force
        if($case -eq 'failed-start'){New-Item -Path fail.flag -ItemType File | Out-Null}
        $p=Start-Process -FilePath (Join-Path $dir 'Kitewisp.exe') -ArgumentList $case -WorkingDirectory $dir -WindowStyle Hidden -Wait -PassThru
        if($p.ExitCode -ne 0){throw (Get-Content -LiteralPath failed.txt -Raw)}
        if($case -ne 'cancel'){
            $want=if($case -eq 'success'){'--updated 1.0.0'}else{'--rollback 0.9.9'}
            for($n=0;$n -lt 120 -and !(Test-Path result);$n++){Start-Sleep -Milliseconds 100}
            if((Get-Content result -Raw) -ne $want){throw "Unexpected restart in $case"}
            Remove-Item -LiteralPath result
        }
        if($case -eq 'failed-start'){Remove-Item -LiteralPath fail.flag}
        $expected=if($case -eq 'success'){$sha}else{$old}
        if((Get-FileHash Kitewisp.exe).Hash -ne $expected -or (Get-Content Kite.ini) -ne 'pref' -or
            (Get-Content Wallpapers\marker) -ne 'wallpaper' -or (Get-ChildItem -Force -Filter '.kite-update-*')){throw "Integrity failure: $case"}
        Write-Output "Passed: $case, correct executable, configuration, wallpaper and cleanup"
    }
}finally{
    Pop-Location
    $rsa.Dispose()
    $expectedPath=Join-Path $PSScriptRoot "test-update-$token"
    if((Resolve-Path -LiteralPath $dir).Path -eq $expectedPath -and
        !((Get-Item -LiteralPath $dir).Attributes -band [IO.FileAttributes]::ReparsePoint) -and
        !(Get-ChildItem -LiteralPath $dir -Recurse -Force -Attributes ReparsePoint)){
        Remove-Item -LiteralPath $dir -Recurse -Force
    }
}
