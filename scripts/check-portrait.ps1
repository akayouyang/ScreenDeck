# Reads recorded status samples and the user's existing output_name only.
param([Parameter(Mandatory)][string]$Evidence,[Parameter(Mandatory)][string]$Config)
$ErrorActionPreference='Stop'
$setting=@(Select-String -LiteralPath $Config -Pattern '^\s*output_name\s*=\s*(\{[0-9a-fA-F-]+\})\s*$')
if ($setting.Count -ne 1) {throw 'Expected exactly one output UUID'}
$expected=[guid]$setting[0].Matches[0].Groups[1].Value
$rows=@()
$sample=$null
$ended=$false
$verified=$false
foreach($line in Get-Content -LiteralPath $Evidence) {
    if ($line -match '^Elapsed (\d+) ms$') {
        $sample=[pscustomobject]@{Millis=[int]$Matches[1];Ready=$false;Outputs=@()}
        $rows+=$sample
    } elseif ($line -eq 'STOPPED') {
        $sample=$null
        $ended=$true
    } elseif ($ended -and $line -match '^VALIDATED id=.+ matches=True pending=False$') {
        $verified=$true
    } elseif ($null -ne $sample) {
        if ($line -eq 'ready=True pending=True present=1') {$sample.Ready=$true}
        if ($line -match '^(\{.+\}) predicted=(\{[^}]+\})$') {
            $sample.Outputs+=[pscustomobject]@{Screen=($Matches[1] | ConvertFrom-Json);Id=[guid]$Matches[2]}
        }
    }
}
if (!$ended -or !$verified -or $rows.Count -ne 5 -or $rows[-1].Millis -lt 60000) {
    throw 'Missing full session, stop or baseline verification'
}
foreach($row in $rows) {
    $vdd=@($row.Outputs | Where-Object { $_.Screen.Parsec })
    $panel=@($row.Outputs | Where-Object { !$_.Screen.Parsec -and $_.Screen.X -eq 0 -and $_.Screen.Y -eq 0 })
    if (!$row.Ready -or $vdd.Count -ne 1 -or !$panel.Count) {throw 'Incomplete session'}
    $screen=$vdd[0].Screen
    if ($screen.Width -ne 2064 -or $screen.Height -ne 3096 -or $screen.Rotation -ne 1 -or
        $screen.Denominator -le 0 -or $screen.Numerator -ne (144*$screen.Denominator) -or
        $screen.X -lt $panel[0].Screen.Width -or !$screen.Source -or
        @($row.Outputs | Where-Object {$_.Screen.Source -eq $screen.Source}).Count -ne 1) {
        throw "Incorrect portrait mode or clone at $($row.Millis) ms"
    }
    [pscustomobject]@{ElapsedMs=$row.Millis; Portrait=$true; Independent=$true; OutputNameMatches=($expected -eq $vdd[0].Id)}
}
