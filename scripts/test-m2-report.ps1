# Synthetic log fragments for parser tests. No display or service operations.
$ErrorActionPreference='Stop'
$dir=New-Item -ItemType Directory -Path (Join-Path ([IO.Path]::GetTempPath()) ('ScreenDeck-parser-'+[guid]::NewGuid()))
$log=Join-Path $dir 'sample.log'
$agent=Join-Path $dir 'sample-agent.log'
try {
    $id=[guid]::NewGuid()
    $sample=@(
        '[2000-01-01 10:00:00.000]: Info: Sunshine version: test'
        'Capture size       : 2064x3096'
        '[2000-01-01 10:00:01.000]: Info: Desktop resolution [2064x3096]'
        '[2000-01-01 10:00:01.001]: Info: NvEnc: created encoder probe'
        '[2000-01-01 10:00:02.000]: Info: Executing Do Cmd: ["C:\test\ScreenDeck.Agent.exe" sun-do]'
        '[2000-01-01 10:00:05.000]: Info: Executing [Desktop]'
        '[2000-01-01 10:00:06.000]: Info: CLIENT CONNECTED'
    )
    $sample | Set-Content $log
    @("2000-01-01 10:00:04.000 [INF] Sunshine Do ready $id on display",
      "2000-01-01 10:04:00.000 [INF] RESTORED applied=False id=$id") | Set-Content $agent
    $first=& "$PSScriptRoot/m2-report.ps1" -Log $log -AgentLog $agent
    if ($first.HostPortraitEvidence -or $first.UndoInvoked) {throw 'Counted encoder probe or missed session boundary'}
    @('Capture size       : 2064x3096'
      '[2000-01-01 10:00:07.000]: Info: Desktop resolution [2064x3096]'
      '[2000-01-01 10:00:07.000]: Info: Display refresh rate [144Hz]'
      '[2000-01-01 10:00:07.000]: Info: Requested frame rate [60/1 exactly 60 fps]'
      '[2000-01-01 10:00:07.000]: Info: NvEnc: created encoder test'
      '[2000-01-01 10:03:00.000]: Info: CLIENT DISCONNECTED'
      '[2000-01-01 10:03:00.100]: Info: Async encoder teardown complete'
      '[2000-01-01 10:03:04.500]: Info: CLIENT CONNECTED'
      'Capture size       : 2064x3096'
      '[2000-01-01 10:03:05.000]: Info: Desktop resolution [2064x3096]'
      '[2000-01-01 10:03:05.000]: Info: Display refresh rate [144Hz]'
      '[2000-01-01 10:03:05.000]: Info: NvEnc: created encoder resumed'
      '[2000-01-01 10:03:14.000]: Info: CLIENT DISCONNECTED'
      '[2000-01-01 10:03:14.100]: Info: Async encoder teardown complete'
      '[2000-01-01 10:03:30.000]: Info: Executing Undo Cmd: ["C:\test\ScreenDeck.Agent.exe" sun-undo]') | Add-Content $log
    "2000-01-01 10:03:29.200 [INF] Reconnect window expired $id" | Add-Content $agent
    $second=& "$PSScriptRoot/m2-report.ps1" -Log $log -AgentLog $agent
    if (!$second.HostPortraitEvidence -or !$second.ClientDisconnected -or !$second.UndoInvoked -or
        !$second.VerifiedRestoration -or $second.DisplayRefresh -ne '144Hz') {throw 'Missing expected evidence'}
    if ($second.DisconnectToRestoreSeconds -ne 46 -or $second.Encoder -notmatch 'resumed' -or
        !$second.ReconnectedWithin15s -or $second.ReconnectSeconds[0] -ne 4.5 -or
        $second.TeardownToExpirySeconds -ne 15.1 -or $second.DisconnectToUndoSeconds -ne 16) {throw 'Incorrect reconnect timing'}
    (Get-Content $log).Replace('2064x3096','2560x1440').Replace('10:03:00.000','10:02:49.500') | Set-Content $log
    if ((& "$PSScriptRoot/m2-report.ps1" -Log $log -AgentLog $agent).ReconnectedWithin15s) {throw 'Late reconnect accepted'}
    if ((& "$PSScriptRoot/m2-report.ps1" -Log $log -AgentLog $agent).HostPortraitEvidence) {throw 'Wrong display accepted'}
    'PASS synthetic evidence parsing, probe exclusion, wrong capture rejection'
} finally {
    Remove-Item -LiteralPath $log,$agent -ErrorAction SilentlyContinue
    Remove-Item -LiteralPath $dir.FullName
}
