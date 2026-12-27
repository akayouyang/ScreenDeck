#Requires -Version 7.0
# Build the isolated UI exercise (framework-dependent .NET 8 desktop).
$ErrorActionPreference='Stop'
Push-Location "$PSScriptRoot/.."
$oldPath=$env:Path
try{
    if(Test-Path .work/dotnet/dotnet.exe){$env:Path="$PWD\.work\dotnet;$env:Path"}
    $version=([xml](Get-Content Directory.Build.props -Raw)).Project.PropertyGroup.Version
    $stage=(New-Item -Type Directory "artifacts/demo-$([guid]::NewGuid().ToString('N'))").FullName
    $folder="$stage/app"
    $preview=New-Item -Type Directory "$stage/preview"
    $archive="ScreenDeck-LayoutDemo-$version-win-x64.zip"
    dotnet publish src/ScreenDeck.App -c Release --no-restore -p:LayoutDemo=true -p:DebugType=None -o $folder -v:q
    if($LASTEXITCODE){throw 'Demo build failed'}
    if(!(Test-Path "$folder/ScreenDeck.LayoutDemo.exe") -or
       (Get-ChildItem $folder -Recurse -Include '*.ps1','ScreenDeck.Native.dll','ScreenDeck.Agent*','Uninstall.exe','ScreenDeck.App.exe')){
        throw 'Unexpected packaged files'
    }
    Push-Location $preview.FullName
    try{
        dotnet "$folder/ScreenDeck.LayoutDemo.dll" --preview-offline
        if($LASTEXITCODE -or (Get-Item demo.png).Length -lt 1024){throw "Demo render failed at $preview"}
    }finally{Pop-Location}
    Copy-Item third_party/parsec-vdd/LICENSE "$folder/parsec-vdd-MIT.txt"
    Copy-Item LICENSE,THIRD_PARTY_NOTICES.md,third_party/release/*,third_party/libdisplaydevice-LICENSE,docs/LAYOUT-DEMO.md $folder
    $output=(New-Item -ItemType Directory -Force artifacts/release).FullName
    [IO.Compression.ZipFile]::CreateFromDirectory($folder,"$stage/$archive")
    Copy-Item "$stage/$archive" $output -Force
    "$( (Get-FileHash "$output/$archive").Hash )  $archive" | Set-Content "$output/$archive.sha256" -Encoding ascii
    "PASS demo: $folder"
}finally{$env:Path=$oldPath;Pop-Location}
