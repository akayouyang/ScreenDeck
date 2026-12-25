param([string]$CompilerBin,[switch]$Offline)
$ErrorActionPreference = 'Stop'
Push-Location "$PSScriptRoot/.."
$oldPath = $env:Path
try {
    if (Test-Path .work/dotnet/dotnet.exe) { $env:Path = "$PWD\.work\dotnet;$env:Path" }
    if (!$CompilerBin -and (Test-Path .work/compiler.txt)) {
        $CompilerBin = (Get-Content .work/compiler.txt -Raw).Trim()
    }
    if ($CompilerBin) { $env:Path = "$(Resolve-Path $CompilerBin);$env:Path" }
    $options = @()
    if ($Offline) {
        $cache = if ($env:NUGET_PACKAGES) {$env:NUGET_PACKAGES} else {"$HOME/.nuget/packages"}
        $options = @('--source', $cache, '-p:NuGetAudit=false')
    }
    & dotnet restore ScreenDeck.sln --locked-mode @options
    if ($LASTEXITCODE) {throw 'Restore failed'}
    & dotnet build ScreenDeck.sln -c Release --no-restore
    if ($LASTEXITCODE) {throw 'Build failed'}
    & dotnet test ScreenDeck.sln -c Release --no-build --logger 'trx;LogFileName=unit.trx' --results-directory artifacts
    if ($LASTEXITCODE) {throw 'Tests failed'}
} finally {
    $env:Path = $oldPath
    Pop-Location
}
