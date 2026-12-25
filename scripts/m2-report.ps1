# Read-only evidence, scoped to one launch to avoid counting startup encoder probes.
[CmdletBinding()]
param([string]$Log,[string]$AgentLog)
$ErrorActionPreference='Stop'
if (!$Log) {
    $service=(Get-ItemProperty 'HKLM:\SYSTEM\CurrentControlSet\Services\SunshineService').ImagePath.Trim('"')
    $Log=Join-Path (Split-Path (Split-Path $service)) 'config/sunshine.log'
}
if (!$AgentLog) {
    $AgentLog=Get-ChildItem "$env:LOCALAPPDATA/ScreenDeck/agent-*.log" |
        Sort-Object LastWriteTime -Descending | Select-Object -First 1 -ExpandProperty FullName
}
$lines=@(Get-Content -LiteralPath $Log)
$do=$lines | Select-String 'Executing Do Cmd:.*ScreenDeck\.Agent\.exe"?\s+sun-do\b' | Select-Object -Last 1
if (!$do) { return [pscustomobject]@{Stage='No ScreenDeck launch in this log'} }
$time=$do.Line.Substring(1,23)
$session=@()
foreach ($line in ($lines | Select-Object -Skip $do.LineNumber)) {
    if ($line -match 'Sunshine version:|Executing Do Cmd:') {break}
    $session+=$line
    if ($line -match 'Executing Undo Cmd:.*sun-undo\b') { break }
}
$undo=[bool]($session -match 'Executing Undo Cmd:.*sun-undo\b')
$end=if ($undo) {$session[-1].Substring(1,23)} else {'9999-12-31 23:59:59.999'}
$agent=@(Get-Content -LiteralPath $AgentLog | Where-Object { $_.Length -ge 23 -and $_.Substring(0,23) -ge $time })
$tx=$agent | Where-Object {$_.Substring(0,23) -le $end} |
    Select-String 'Sunshine Do ready "?([0-9a-f-]{36})' | Select-Object -First 1
$transaction=if($tx){$tx.Matches[0].Groups[1].Value}
$restore=if ($transaction) {
    $agent | Select-String "RESTORED applied=(True|False) id=$transaction" | Select-Object -First 1
}
$started=[bool]($session -match 'Executing \[Desktop\]|Executing: .*ScreenDeck\.Agent\.exe.*sun-session')
$connected=[bool]($session -match '\bCLIENT CONNECTED\b')
$disconnected=[bool]($session -match '\bCLIENT DISCONNECTED\b')
# Measure only transitions through zero clients in this launch.
$clients=0
$idle=$null
$closed=$null
$gaps=@()
$valid=$true
foreach ($line in $session) {
    if ($line -notmatch '^\[(.{23})\]: Info: (CLIENT CONNECTED|CLIENT DISCONNECTED|.*: Ping Timeout|Async encoder teardown complete)$') {continue}
    $eventName=$Matches[2]
    $stamp=[datetime]::ParseExact($Matches[1],'yyyy-MM-dd HH:mm:ss.fff',[cultureinfo]::InvariantCulture)
    if ($eventName -eq 'CLIENT CONNECTED') {
        if ($null -ne $idle) {$gaps+=($stamp-$idle).TotalSeconds}
        $idle=$closed=$null
        $clients++
    } elseif ($eventName -eq 'Async encoder teardown complete') {
        if ($null -ne $idle) {$closed=$stamp}
    } else {
        if (--$clients -lt 0) {$valid=$false; break}
        if ($clients -eq 0) {$idle=$stamp}
    }
}
$expiry=if ($transaction) {
    $agent | Select-String "Reconnect window expired .*?$transaction" | Select-Object -First 1
}
$connection=$session | Select-String '\bCLIENT CONNECTED\b' | Select-Object -Last 1
$stream=@()
if ($connection) {
    foreach ($record in ($session | Select-Object -Skip $connection.LineNumber)) {
        if ($record -match 'CLIENT DISCONNECTED|: Ping Timeout|Testing for available encoders') {break}
        $stream+=$record
    }
}
$capture=($stream | Select-String 'Capture size\s+:\s+(\d+x\d+)' | Select-Object -Last 1)
$size=if ($capture){$capture.Matches[0].Groups[1].Value}
$details=if ($capture){@($stream | Select-Object -Skip $capture.LineNumber)} else {@()}
$encoder=$details | Select-String 'NvEnc: created encoder .+' | Select-Object -Last 1
$refresh=$details | Select-String 'Display refresh rate \[([^\]]+)\]' | Select-Object -Last 1
$fps=$details | Select-String 'Requested frame rate \[([^\]]+)\]' | Select-Object -Last 1
$portrait=($size -eq '2064x3096' -and [bool]($details -match 'Desktop resolution \[2064x3096\]'))
[pscustomobject]@{
    Launch=$time
    Transaction=$transaction
    DesktopStarted=$started
    ClientConnected=$connected
    CaptureSize=$size
    DisplayRefresh=if ($refresh){$refresh.Matches[0].Groups[1].Value}
    RequestedRate=if ($fps){$fps.Matches[0].Groups[1].Value}
    Encoder=if ($encoder){$encoder.Matches[0].Value}
    HostPortraitEvidence=($started -and $connected -and $portrait -and [bool]$encoder -and [bool]$transaction)
    ClientDisconnected=$disconnected
    ReconnectSeconds=if ($valid) {,$gaps}
    ReconnectedWithin15s=($valid -and @($gaps | Where-Object {$_ -ge 0 -and $_ -lt 15}).Count -gt 0)
    TeardownToExpirySeconds=if ($valid -and $closed -and $expiry) {
        ([datetime]::ParseExact($expiry.Line.Substring(0,23),'yyyy-MM-dd HH:mm:ss.fff',[cultureinfo]::InvariantCulture)-$closed).TotalSeconds
    }
    DisconnectToUndoSeconds=if ($valid -and $idle -and $undo) {
        ([datetime]::ParseExact($end,'yyyy-MM-dd HH:mm:ss.fff',[cultureinfo]::InvariantCulture)-$idle).TotalSeconds
    }
    UndoInvoked=$undo
    VerifiedRestoration=[bool]$restore
    DisconnectToRestoreSeconds=if ($valid -and $idle -and $restore) {
        ([datetime]::ParseExact($restore.Line.Substring(0,23),'yyyy-MM-dd HH:mm:ss.fff',[cultureinfo]::InvariantCulture)-$idle).TotalSeconds
    }
}

