#Requires -Version 7.0
param([switch]$Offline,[string[]]$PreviousPayload=@())
$ErrorActionPreference='Stop'
Push-Location "$PSScriptRoot/.."
$oldPath=$env:Path
try {
    if(Test-Path .work/dotnet/dotnet.exe){$env:Path="$PWD\.work\dotnet;$env:Path"}
    if(Test-Path .work/compiler.txt){$env:Path="$(Get-Content .work/compiler.txt -Raw | ForEach-Object Trim);$env:Path"}
    & ./scripts/build.ps1 -Offline:$Offline
    & ./scripts/test-m2-report.ps1
    & ./scripts/test-sunshine-files.ps1
    $version=([xml](Get-Content Directory.Build.props -Raw)).Project.PropertyGroup.Version
    if($version -notmatch '^\d+\.\d+\.\d+$'){throw 'Invalid version'}
    $name="ScreenDeck-$version-win-x64"
    $stage=(New-Item -Type Directory "artifacts/pack-$([guid]::NewGuid().ToString('N'))").FullName
    $bundle=(New-Item -Type Directory "$stage/$name").FullName
    $payload="$stage\payload"
    $app="$payload\Application"
    $agent="$payload/runtime-m2-session"
    dotnet publish src/ScreenDeck.App -c Release --no-restore -p:DebugType=None -o $app -v:q
    if($LASTEXITCODE){throw 'UI publish failed'}
    dotnet publish src/ScreenDeck.Agent -c Release --no-restore -p:DebugType=None -p:SunshineHost=true -o $agent -v:q
    if($LASTEXITCODE){throw 'Agent publish failed'}
    foreach($file in @("$app/ScreenDeck.App.exe","$app/sunshine-apply.ps1","$agent/ScreenDeck.Agent.exe","$agent/ScreenDeck.Native.dll")){
        if(!(Test-Path $file -PathType Leaf)){throw "Missing $file"}
    }
    Copy-Item -Path LICENSE,THIRD_PARTY_NOTICES.md,third_party/release/*,third_party/libdisplaydevice-LICENSE,docs/USER-GUIDE.md -Destination $bundle
    Copy-Item third_party/parsec-vdd/LICENSE "$bundle/parsec-vdd-MIT.txt"
    Copy-Item "$bundle/*" $app
    function Write-Checksums($dir,$path){
        Get-ChildItem $dir -File -Recurse | Sort-Object FullName | ForEach-Object {
            $relative=[IO.Path]::GetRelativePath($dir,$_.FullName).Replace('\','/')
            "$( (Get-FileHash $_.FullName).Hash ) $relative"
        } | Set-Content $path -Encoding utf8NoBOM
    }
    Write-Checksums $payload "$stage/inventory"
    $compiler="$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
    $options=@('/nologo','/codepage:65001','/platform:x64','/target:winexe','/optimize+','/r:System.dll','/r:System.Core.dll','/r:Microsoft.CSharp.dll','/r:System.Windows.Forms.dll','/r:System.Drawing.dll','/r:System.IO.Compression.dll','/r:System.IO.Compression.FileSystem.dll',"/resource:$stage\inventory,inventory")
    $options+='/win32icon:src\ScreenDeck.App\ScreenDeck.ico'
    $sources=@('.\packaging\Setup.cs','.\packaging\Upgrade.cs')
    & $compiler @options "/out:$app\Uninstall.exe" @sources
    if($LASTEXITCODE){throw 'Uninstaller compile failed'}
    Copy-Item "$app/Uninstall.exe" $bundle
    Write-Checksums $payload "$stage/$name.inventory"
    $preview=(New-Item -ItemType Directory "$stage/preview").FullName
    Push-Location $preview
    try {
        dotnet "$app/ScreenDeck.App.dll" --preview-offline
        if($LASTEXITCODE){throw "UI preview failed: $preview"}
        foreach($image in 'overview','active','recovery','landscape','tablet','seamless','dock','dock-right','sizes','history','demo','ruler','ruler-vertical','repair'){
            if((Get-Item "$image.png").Length -lt 1024){throw "Invalid preview: $image"}
        }
        Write-Output "PASS isolated overview states: $preview"
    } finally {Pop-Location}
    $zip=[IO.Compression.ZipFile]::Open("$stage/payload.zip",'Create')
    try {
        foreach($file in Get-ChildItem $payload -File -Recurse){
            $key=[IO.Path]::GetRelativePath($payload,$file.FullName).Replace('\','/')
            [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip,$file.FullName,$key,'Optimal')
        }
    }finally{$zip.Dispose()}
    $exe="ScreenDeck-Setup-$version-x64.exe"
    $known=@('0.1.0-2a8a','0.1.0-ff73','0.2.0-4c72','0.2.1-ff40','0.2.2-78da','0.3.0-11a9','0.4.0-9cb6','0.4.1-65a5')
    $uninstallers=@{}
    $tested=@{}
    foreach($key in $known){
        $manifest=Get-Item -LiteralPath "packaging/$key.sha256"
        $entries=@{}
        foreach($line in Get-Content -LiteralPath $manifest.FullName){
            if($line -cnotmatch '^([A-F0-9]{64}) ((?:Application|runtime-m2-session)/[A-Za-z0-9][A-Za-z0-9._-]*)$'){
                throw "Invalid upgrade inventory line in $key"
            }
            $entries.Add($Matches[2],$Matches[1])
        }
        foreach($required in 'Application/Uninstall.exe','Application/ScreenDeck.App.exe','runtime-m2-session/ScreenDeck.Agent.exe','runtime-m2-session/ScreenDeck.Native.dll'){
            if(!$entries.ContainsKey($required)){throw "Missing $required in $key"}
        }
        $uninstallers.Add($entries['Application/Uninstall.exe'],$key)
        $options+="/resource:$($manifest.FullName),previous.$($manifest.BaseName)"
    }
    & $compiler @options /define:INSTALLER "/resource:$stage\payload.zip,payload" "/out:$bundle\$exe" @sources
    if($LASTEXITCODE){throw 'Installer compile failed'}
    if((Get-Item "$bundle/$exe").VersionInfo.FileVersion -ne "$version.0"){throw 'Version mismatch'}
    Write-Checksums $bundle "$bundle/SHA256SUMS.txt"
    [IO.Compression.ZipFile]::CreateFromDirectory($bundle,"$stage/$name.zip")
    $check="$stage/verified"
    [IO.Compression.ZipFile]::ExtractToDirectory("$stage/$name.zip",$check)
    foreach($line in Get-Content "$check/SHA256SUMS.txt"){
        $hash,$entry=$line -split ' ',2
        if((Get-FileHash "$check/$entry").Hash -ne $hash){throw "Mismatch: $entry"}
    }
    $p=Start-Process "$check/$exe" -ArgumentList '--offline-test' -WorkingDirectory $stage -WindowStyle Hidden -PassThru -Wait
    if($p.ExitCode -ne 0){throw "Sandbox failed ($($p.ExitCode)): $stage/setup-test-error.txt"}
    if(Get-ChildItem $stage -Filter 'fixture-*'){throw 'Installation fixture residue'}
    $fixtureNumber=0; foreach($old in $PreviousPayload){
        $proof=(Get-FileHash -LiteralPath (Join-Path $old 'Application/Uninstall.exe')).Hash
        if(!$uninstallers.ContainsKey($proof)){throw "Unrecognized previous payload: $old"}
        $tested.Add($uninstallers[$proof],$true)
        $fixtureNumber++; $test=(New-Item -ItemType Directory "$stage/u$fixtureNumber").FullName
        Copy-Item -LiteralPath (Resolve-Path $old).Path -Destination "$test/previous" -Recurse
        $p=Start-Process "$check/$exe" -ArgumentList '--offline-test' -WorkingDirectory $test -WindowStyle Hidden -PassThru -Wait
        if($p.ExitCode -ne 0 -or (Get-ChildItem $test -Filter 'fixture-*')){throw "Upgrade failed: $test/setup-test-error.txt"}
        Write-Output "PASS prior payload upgrade, rollback and uninstall: $old"
    }
    Write-Output "Prior inventories exercised: $($tested.Count)/$($known.Count)"
    $output=(New-Item -ItemType Directory -Force artifacts/release).FullName
    Copy-Item "$stage/$name.zip" $output -Force
    "$( (Get-FileHash "$output/$name.zip").Hash )  $name.zip" | Set-Content "$output/$name.zip.sha256" -Encoding ascii
    Write-Output "PASS package checksums, offline installation and removal: $output/$name.zip"
} finally {
    $env:Path=$oldPath
    Pop-Location
}
