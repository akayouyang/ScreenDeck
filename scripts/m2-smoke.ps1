param([switch]$AllowTemporaryLayout,[Parameter(Mandatory)][guid]$ReferenceId,[switch]$CheckGraphics,
      [string]$AgentPath="$env:LOCALAPPDATA\ScreenDeck\runtime-m2-session\ScreenDeck.Agent.exe")
$ErrorActionPreference='Stop'
if (!$AllowTemporaryLayout) { throw 'Temporary display permission required' }
$agent=(Resolve-Path -LiteralPath $AgentPath).Path
$svc=(Get-CimInstance Win32_Service -Filter "Name='SunshineService'").PathName.Trim('"')
$config=Join-Path (Split-Path (Split-Path $svc)) 'config'
$log=Join-Path $config 'sunshine.log'
function Confirm-Idle {
    $count=$null
    foreach ($item in (Select-String -Path $log -Pattern 'Sunshine version:|: Info: Process terminated$|CLIENT CONNECTED|CLIENT DISCONNECTED')) {
        if ($item.Line -match 'Sunshine version:|: Info: Process terminated$') {$count=0}
        elseif ($null -ne $count) {
            if ($item.Line -match 'CLIENT CONNECTED') {$count++} else {$count--}
        }
    }
    if ($count -ne 0 -or (Get-Process parsecd,parsec,parsecvdd,ScreenDeck.Agent -ErrorAction SilentlyContinue)) { throw 'Check session state' }
    $port=47989
    if ((Get-Content "$config/sunshine.conf" -Raw) -match '(?m)^\s*port\s*=\s*(\d+)') { $port=[int]$Matches[1] }
    $server=([xml](curl.exe --noproxy '*' -fsS --max-time 3 "http://127.0.0.1:$port/serverinfo")).root
    if ($server.currentgame -ne '0' -or $server.state -ne 'SUNSHINE_SERVER_FREE') {throw 'Sunshine busy'}
}
function Confirm-Baseline {
    $state=& $agent verify $ReferenceId | Write-Output
    $state
    if ($LASTEXITCODE -or "$state" -notmatch 'matches=True pending=False') { throw 'Baseline mismatch' }
    $status=& $agent status | Write-Output
    if ($LASTEXITCODE -or "$status" -notmatch 'ready=False pending=False present=0') {throw 'Unclean session'}
    $status[0]
}
Confirm-Idle
Confirm-Baseline
$vars=@{SUNSHINE_APP_NAME='ScreenDeck - vivo Portrait';SUNSHINE_CLIENT_WIDTH='2064';SUNSHINE_CLIENT_HEIGHT='3096';SUNSHINE_CLIENT_FPS='144';SUNSHINE_CLIENT_HDR='false'}
$before=@{}
try {
    foreach($key in $vars.Keys) {
        $before[$key]=[Environment]::GetEnvironmentVariable($key)
        [Environment]::SetEnvironmentVariable($key,$vars[$key])
    }
    & $agent sun-do | Write-Output
    if ($LASTEXITCODE) { throw 'Do failed' }
    try {
        $active=& $agent status | Write-Output
        $active
        if ($LASTEXITCODE -or "$active" -notmatch 'ready=True pending=True present=1') {throw 'Resident not ready'}
        Start-Sleep -Seconds 3
        $again=& $agent status | Write-Output
        if ($LASTEXITCODE -or "$again" -notmatch 'ready=True pending=True present=1') {throw 'Resident lost'}
        & (Join-Path (Split-Path $svc) 'dxgi-info.exe') | Select-String 'Device Name|Output Name|Resolution|AttachedToDesktop' | ForEach-Object Line
        if ($CheckGraphics) {
            $ui=(Resolve-Path "$PSScriptRoot/../artifacts/M3-Gpu/ScreenDeck.App.exe").Path
            $work=New-Item -ItemType Directory -Path "$PSScriptRoot/../artifacts/gpu-active" -Force
            $check=Start-Process -FilePath $ui -ArgumentList '--check-ui' -WorkingDirectory $work.FullName -WindowStyle Hidden -PassThru
            if (!$check.WaitForExit(20000) -or $check.ExitCode -ne 0) {throw 'Graphics UI check failed'}
            Get-Content -LiteralPath (Join-Path $work.FullName 'gpu-status.txt') -Encoding utf8
        }
    } finally {
        & $agent sun-undo | Write-Output
        if ($LASTEXITCODE) {throw 'Undo failed'}
    }
} finally {
    foreach($key in $before.Keys) { [Environment]::SetEnvironmentVariable($key,$before[$key]) }
    Confirm-Baseline
    Confirm-Idle
}
