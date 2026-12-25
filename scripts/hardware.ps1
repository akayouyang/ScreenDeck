# Requires explicit local consent. Does not change display settings.
param([switch]$AllowHotplug, [string]$SunshineLog)
$ErrorActionPreference = 'Stop'
if (!$AllowHotplug) { throw 'Review README and opt in with -AllowHotplug' }
$agent = (Resolve-Path "$PSScriptRoot/../src/ScreenDeck.Agent/bin/Release/net8.0-windows/ScreenDeck.Agent.exe").Path
function Assert-IdleDesktop {
    if (Get-Process -Name parsecd,parsec,parsecvdd -ErrorAction SilentlyContinue) { throw 'Parsec process present' }
    if (Get-Process -Name sunshine -ErrorAction SilentlyContinue) {
        if (!$SunshineLog) { throw 'Supply -SunshineLog to check for sessions' }
        $event = Select-String -LiteralPath $SunshineLog -Pattern 'CLIENT CONNECTED|CLIENT DISCONNECTED|Sunshine version:' | Select-Object -Last 1
        if (!$event -or $event.Line -match 'CLIENT CONNECTED') { throw 'Cannot confirm idle Sunshine' }
    }
}
function Read-Baseline {
    $result = & $agent probe
    if ($LASTEXITCODE -or $result[0] -ne 'Driver Ready present=0') {throw 'Unsafe baseline'}
    $result -join "|"
}
Assert-IdleDesktop
$baseline = Read-Baseline
foreach ($mode in 'test-normal','test-normal','test-watchdog','crash') {
    Assert-IdleDesktop
    if ((Read-Baseline) -ne $baseline) {throw 'Topology changed'}
    Write-Output "Starting $mode"
    if ($mode -eq 'crash') {
        $info = [Diagnostics.ProcessStartInfo]::new($agent,'test-normal')
        $info.UseShellExecute = $false
        $info.RedirectStandardOutput = $true
        $info.CreateNoWindow = $true
        $child = [Diagnostics.Process]::Start($info)
        try {
            while ($null -ne ($line = $child.StandardOutput.ReadLine())) {
                Write-Output $line
                if ($line -match '^READY index=\d+ present=1 ') {break}
            }
            if (!$line -or $child.HasExited) {throw 'No live test monitor'}
            $timer = [Diagnostics.Stopwatch]::StartNew()
            $child.Kill()
            $child.WaitForExit()
            if (!$child.ExitCode) {throw 'Test child exited normally'}
            $stable = 0
            while ($timer.Elapsed.TotalSeconds -lt 18 -and $stable -lt 3) {
                Start-Sleep -Milliseconds 350
                try {
                    if ((Read-Baseline) -eq $baseline) { $stable++ } else { $stable=0 }
                } catch { $stable=0 }
            }
            if ($stable -lt 3) {throw 'Crash cleanup timeout'}
            Write-Output "Crash baseline confirmed after $($timer.ElapsedMilliseconds) ms"
        } finally { $child.Dispose() }
    } else {
        & $agent $mode
        if ($LASTEXITCODE) {throw "$mode failed"}
    }
    if ((Read-Baseline) -ne $baseline) {throw 'Baseline mismatch'}
    Write-Output "PASS $mode"
}
