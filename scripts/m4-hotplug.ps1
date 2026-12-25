param([Parameter(Mandatory)][guid]$ReferenceId,[Parameter(Mandatory)][string]$Evidence,[switch]$AllowTemporaryLayout,
      [ValidateRange(2,5)][int[]]$SkippedRounds=@())
$ErrorActionPreference='Stop'
if(!$AllowTemporaryLayout){throw 'Explicit temporary test approval required'}
$folder=(Resolve-Path -LiteralPath $Evidence).Path
$seen=@()
foreach($i in 1..5){
    if($i -in $SkippedRounds){
        if(!(Test-Path -LiteralPath "$folder/round-$i.skipped")){throw "Missing skip record $i"}
        Write-Output "SKIPPED streaming round $i"
        continue
    }
    $round=Get-Content -Raw -LiteralPath "$folder/round-$i.json"|ConvertFrom-Json
    if(!$round.Transaction -or $seen -contains $round.Transaction -or !$round.HostPortraitEvidence -or !$round.UndoInvoked -or !$round.VerifiedRestoration -or !(Test-Path "$folder/round-$i.pass")){throw "Unverified streaming round $i"}
    $seen+=$round.Transaction
}
$results=New-Item -ItemType Directory -Path "$folder/hotplug"
foreach($i in 1..10){
    $clock=[Diagnostics.Stopwatch]::StartNew()
    $log=Join-Path $results.FullName "cycle-$i.txt"
    & "$PSScriptRoot/m2-smoke.ps1" -ReferenceId $ReferenceId -AllowTemporaryLayout | Out-File -LiteralPath $log
    $lines=Get-Content -LiteralPath $log
    if(@($lines -match 'ready=True pending=True present=1').Count -ne 1 -or
        @($lines -match 'matches=True pending=False').Count -lt 2 -or
        @($lines -match 'ready=False pending=False present=0').Count -lt 2 -or
        !($lines -match '"Name":"LG ULTRAGEAR".*"X":0,"Y":0,"Width":2560,"Height":1440,.*"Parsec":false') -or
        !($lines -match '"X":2560,"Y":0,"Width":2064,"Height":3096,"Numerator":144,"Denominator":1,.*"Parsec":true')){
        throw "Review cycle $i before continuing"
    }
    "PASS cycle $i elapsedMs=$($clock.ElapsedMilliseconds)" | Tee-Object -FilePath "$folder/hotplug/summary.txt" -Append
}
