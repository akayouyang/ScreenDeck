param(
    [Parameter(Mandatory)][string]$Config,
    [Parameter(Mandatory)][string]$Evidence
)
$ErrorActionPreference = 'Stop'
$setting = @(Select-String -LiteralPath $Config -Pattern '^\s*output_name\s*=\s*(\{[0-9a-fA-F-]+\})\s*$')
if ($setting.Count -ne 1) {throw 'Expected one UUID output_name'}
$id = [guid]$setting[0].Matches[0].Groups[1].Value
$samples = 0
$matchesId = 0
$independent = 0
$group = @()
foreach ($line in Get-Content -LiteralPath $Evidence) {
    if ($line -match '^(\{.+\}) predicted=(\{[^}]+\})$') {
        $group += [pscustomobject]@{ Monitor=($Matches[1] | ConvertFrom-Json); Id=[guid]$Matches[2] }
    } elseif ($line -match '^(READY |EXTENDED$)') {
        $samples++
        $vdd = @($group | Where-Object { $_.Monitor.Parsec -and $_.Id -eq $id })
        if ($vdd.Count -eq 1) {
            $matchesId++
            if ($line -match 'extended=True|^EXTENDED$' -and
                @($group | Where-Object { $_.Monitor.Source -eq $vdd[0].Monitor.Source }).Count -eq 1) {
                $independent++
            }
        }
        $group = @()
    } elseif ($line -match '^Open OK') { $group = @() }
}
if (!$samples) {throw 'No hardware evidence'}
[pscustomobject]@{
    Samples=$samples
    MatchingPredictions=$matchesId
    IndependentSources=$independent
    EligibleForCaptureTest=($independent -eq $samples)
}

