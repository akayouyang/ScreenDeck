[CmdletBinding()]
param([ValidateSet('status','install','repair','uninstall','rollback')][string]$Action='status',
      [string]$Backup,[switch]$Apply,[switch]$SessionVersion)
$ErrorActionPreference='Stop'
$agent="$env:LOCALAPPDATA\ScreenDeck\runtime-m2\ScreenDeck.Agent.exe"
if ($SessionVersion) {
    $agent="$env:LOCALAPPDATA\ScreenDeck\runtime-m2-session\ScreenDeck.Agent.exe"
}
if ($Action -eq 'status') {
    & $agent sun-status | Out-Host
    if ($LASTEXITCODE) {throw 'Sunshine status check failed'}
    return
}
$stage=Join-Path "$env:LOCALAPPDATA\ScreenDeck\backups" ((Get-Date -Format 'yyyyMMdd-HHmmss')+'-'+[guid]::NewGuid().ToString('N'))
$arguments=@('sun-plan',$Action,$stage)
if ($Action -eq 'rollback') {
    if (!$Backup) {throw 'Provide the original backup directory'}
    $arguments+=(Resolve-Path -LiteralPath $Backup).Path
}
$output=& $agent @arguments | Write-Output
if ($LASTEXITCODE) {throw 'Plan failed'}
$change=$output | ConvertFrom-Json
"Backup and plan: $stage"
if ($change.Before -eq $change.After) { 'No catalog change required'; return }
if (!$Apply) {'Preview only'; return}
$helper=Join-Path $PSScriptRoot 'sunshine-apply.ps1'
$opts=@('-NoProfile','-NonInteractive','-ExecutionPolicy','Bypass','-File',('"{0}"' -f $helper),
    '-Stage',('"{0}"' -f $stage),'-Before',$change.Before,'-After',$change.After,'-Configuration',$change.Configuration)
$proc=Start-Process -FilePath "$env:WINDIR\System32\WindowsPowerShell\v1.0\powershell.exe" -Verb RunAs -WindowStyle Hidden -PassThru -ArgumentList $opts
$proc.WaitForExit()
switch ($proc.ExitCode) {
    0 { 'Service restarted, startup checks passed' }
    20 { throw 'Preflight or write failed. No replacement committed' }
    21 { throw 'Startup verification failed. Original restored and restarted' }
    22 { throw 'Rollback could not be verified. Stop and inspect backup' }
    23 { throw 'External edit detected. Refused to overwrite changes' }
    default { throw "Helper failed ($($proc.ExitCode)). Inspect service and backups" }
}
# The helper has verified both file hashes after restart. A rollback can
# intentionally restore an older entry that the current agent rejects.
if ($Action -in 'rollback','uninstall') { 'Catalog verified against plan'; return }
& $agent sun-status | Out-Host
if ($LASTEXITCODE) {throw 'Post-install catalog verification failed'}
