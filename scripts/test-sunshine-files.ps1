# Test only the file replacement branch. PowerShell 7 launches a Windows PowerShell fixture.
$ErrorActionPreference='Stop'
$src=Get-Content "$PSScriptRoot/sunshine-apply.ps1" -Raw
$head=$src.Substring(0,$src.IndexOf('function Assert-Idle'))
$write=$src.Substring($src.IndexOf('function Write-NewFile'),$src.IndexOf('function Restart-Checked')-$src.IndexOf('function Write-NewFile'))
$body=$src.Substring($src.IndexOf('    $apps=Join-Path $root'))
$mock='
function Assert-Idle { if ($env:SCREENDECK_TEST -eq "busy") {throw "busy fixture"} }
function Restart-Checked {
    if ($env:SCREENDECK_TEST -eq "rollback" -and !$script:attempted) {
        $script:attempted=$true
        throw "synthetic startup failure"
    }
}
$root=Join-Path $Stage "fixture"
$written=$false
try {
'
$code=$head+$write+$mock+$body
if($code -match 'Restart-Service|Get-ItemProperty|Start-Process|Get-Service|HKLM:'){throw 'Fixture contains system calls'}
$prior=$env:SCREENDECK_TEST
try {
    foreach($kind in 'gpu','apps'){
        foreach($case in 'ok','busy','rollback','drift','extra'){
            if($kind -eq 'apps' -and $case -eq 'extra'){continue}
            $stage=[IO.Directory]::CreateTempSubdirectory('ScreenDeck-FileTest-').FullName
            try {
                $root=New-Item -ItemType Directory -Path "$stage/fixture"
                $mockPath=Join-Path $stage 'fixture.ps1'
                [IO.File]::WriteAllText($mockPath,$code)
                [IO.File]::WriteAllText("$root/apps.json",'{"env":{},"apps":[{"name":"Desktop"}]}')
                [IO.File]::WriteAllText("$root/sunshine.conf","locale = zh"+[Environment]::NewLine)
                Copy-Item "$root/apps.json" "$stage/apps.original.json"
                Copy-Item "$root/sunshine.conf" "$stage/sunshine.conf"
                if($kind -eq 'gpu'){
                    $target="$root/sunshine.conf"; $other="$root/apps.json"; $next="$stage/sunshine.next.conf"
                    $content="adapter_name = Example GPU"+[Environment]::NewLine+[IO.File]::ReadAllText($target)
                    if($case -eq 'extra'){$content+='port = 46000'}
                    [IO.File]::WriteAllText($next,$content)
                } else {
                    $target="$root/apps.json"; $other="$root/sunshine.conf"; $next="$stage/apps.next.json"
                    [IO.File]::WriteAllText($next,'{"env":{},"apps":[{"name":"Desktop"},{"name":"Example"}]}')
                }
                $before=(Get-FileHash $target).Hash
                $after=(Get-FileHash $next).Hash
                $config=(Get-FileHash $other).Hash
                if($case -eq 'drift'){[IO.File]::AppendAllText($next,' ')}
                $params=@('-NoProfile','-NonInteractive','-File',$mockPath,'-Stage',$stage,'-Before',$before,'-After',$after,'-Configuration',$config)
                if($kind -eq 'gpu'){$params+='-Adapter'}
                $env:SCREENDECK_TEST=$case
                $report=& "$env:WINDIR/System32/WindowsPowerShell/v1.0/powershell.exe" @params 2>&1
                $rc=$LASTEXITCODE
                $expected=switch($case){'ok'{0} 'rollback'{21} default{20}}
                $want=if($case -eq 'ok'){$after}else{$before}
                if($rc -ne $expected -or (Get-FileHash $target).Hash -ne $want -or (Get-FileHash $other).Hash -ne $config){
                    throw "$kind $case exit=$rc expected=$expected $report"
                }
                "PASS $kind $case"
            } finally {
                foreach($dir in "$stage/fixture",$stage) {
                    Get-ChildItem -LiteralPath $dir -File | Remove-Item
                    Remove-Item -LiteralPath $dir
                }
            }
        }
    }
} finally {$env:SCREENDECK_TEST=$prior}
