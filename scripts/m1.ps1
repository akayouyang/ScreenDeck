# Run only from the local interactive desktop with explicit permission.
[CmdletBinding()]
param(
    [ValidateSet('Check','Validate','Extend','Crash','Timeout','PortraitCheck','PortraitRun')][string]$Stage='Check',
    [switch]$AllowHotplug,
    [switch]$AllowTemporaryLayout,
    [guid]$ReferenceId,
    [string]$SunshineLog
)
$ErrorActionPreference = 'Stop'
$agent = (Resolve-Path "$PSScriptRoot/../src/ScreenDeck.Agent/bin/Release/net8.0-windows/ScreenDeck.Agent.exe").Path
function Invoke-ScreenDeck {
    param([string[]]$Commands)
    & $agent @Commands
    if ($LASTEXITCODE) { throw "ScreenDeck failed ($LASTEXITCODE) $Commands" }
}
if ($Stage -eq 'Check') {
    foreach ($command in 'backup','drill-crash','drill-timeout') { Invoke-ScreenDeck @($command) }
    return
}
if (!$AllowHotplug) { throw 'This stage temporarily adds one virtual monitor' }
if ($Stage -notin 'Validate','PortraitCheck' -and !$AllowTemporaryLayout) { throw 'This stage also changes the temporary Windows display layout' }
if (Get-Process -Name parsecd,parsec,parsecvdd -ErrorAction SilentlyContinue) {throw 'Other Parsec process present'}
if (Get-Process -Name sunshine -ErrorAction SilentlyContinue) {
    if (!$SunshineLog) {throw 'Supply -SunshineLog for an idle-session check'}
    $events = Select-String -LiteralPath $SunshineLog -Pattern 'CLIENT CONNECTED|CLIENT DISCONNECTED|Sunshine version:'
    $sessions = $null
    foreach ($event in $events) {
        if ($event.Line -match 'Sunshine version:') { $sessions = 0 }
        elseif ($null -ne $sessions) {
            if ($event.Line -match 'CLIENT CONNECTED') { $sessions++ }
            else { $sessions-- }
        }
    }
    if ($null -eq $sessions -or $sessions -ne 0) {throw 'Cannot confirm idle Sunshine'}
}
$command = @{Validate='trial-validate'; Extend='trial'; Crash='trial-crash'; Timeout='trial-timeout'}[$Stage]
if ($ReferenceId) { Invoke-ScreenDeck @("verify",$ReferenceId.ToString()) }
try {
    if ($Stage -eq "PortraitCheck") { Invoke-ScreenDeck @("inspect-modes","--temporary") }
    elseif ($Stage -eq "PortraitRun") {
        Invoke-ScreenDeck @("start","vivo","--temporary")
        try {
            $timer=[Diagnostics.Stopwatch]::StartNew()
            foreach ($second in 0,15,30,45,60) {
                $remaining=1000*$second - $timer.ElapsedMilliseconds
                if ($remaining -gt 0) {Start-Sleep -Milliseconds $remaining}
                $status=Invoke-ScreenDeck @("status")
                "Elapsed $($timer.ElapsedMilliseconds) ms"
                $status
                if ($status[0] -ne "ready=True pending=True present=1") {throw "Lost resident session"}
                $vdd=@($status | Where-Object { $_ -match '^\{' } | ForEach-Object {
                    ($_ -split " predicted=")[0] | ConvertFrom-Json
                } | Where-Object Parsec)
                if ($vdd.Count -ne 1 -or $vdd[0].Width -ne 2064 -or $vdd[0].Height -ne 3096 -or
                    $vdd[0].Rotation -ne 1 -or $vdd[0].Denominator -le 0 -or
                    [Math]::Abs($vdd[0].Numerator/$vdd[0].Denominator-144) -ge 0.01) {
                    throw "Unexpected portrait mode"
                }
            }
        } finally { Invoke-ScreenDeck @("stop") }
    }
    else { Invoke-ScreenDeck @($command,"--temporary") }
}
finally {
    if ($ReferenceId) { Invoke-ScreenDeck @("verify",$ReferenceId.ToString()) }
    Invoke-ScreenDeck @("probe")
}



