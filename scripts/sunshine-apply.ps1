# Change a single file, retaining the other file as a drift check.
param(
    [Parameter(Mandatory)][string]$Stage,
    [Parameter(Mandatory)][ValidatePattern('^[A-F0-9]{64}$')][string]$Before,
    [Parameter(Mandatory)][ValidatePattern('^[A-F0-9]{64}$')][string]$After,
    [Parameter(Mandatory)][ValidatePattern('^[A-F0-9]{64}$')][string]$Configuration,
    [switch]$Adapter
)
$ErrorActionPreference='Stop'
$service='SunshineService'
function Get-Digest([byte[]]$Bytes) {
    $sha=[Security.Cryptography.SHA256]::Create()
    try { [BitConverter]::ToString($sha.ComputeHash($Bytes)).Replace('-','') }
    finally { $sha.Dispose() }
}
function Assert-Idle {
    if ((Get-Service $service).Status -ne 'Running') {throw 'Service not running'}
    $events=Select-String -LiteralPath $log -Pattern 'Sunshine version:|: Info: Process terminated$|CLIENT CONNECTED|CLIENT DISCONNECTED'
    $count=$null
    foreach ($entry in $events) {
        if ($entry.Line -match 'Sunshine version:|: Info: Process terminated$') {$count=0}
        elseif ($null -ne $count) {
            if ($entry.Line -match 'CLIENT CONNECTED') {$count++} else {$count--}
        }
    }
    if ($null -eq $count -or $count -ne 0 -or (Get-Process ScreenDeck.Agent -ErrorAction SilentlyContinue)) {
        throw 'Cannot confirm idle service'
    }
    $port=47989
    if ((Get-Content -LiteralPath $conf -Raw) -match '(?m)^\s*port\s*=\s*(\d+)') { $port=[int]$Matches[1] }
    $request=[Net.HttpWebRequest]::Create("http://127.0.0.1:$port/serverinfo")
    $request.Proxy=$null
    $request.Timeout=3000
    $request.AllowAutoRedirect=$false
    $response=$request.GetResponse()
    try {
        $reader=[IO.StreamReader]::new($response.GetResponseStream())
        try {$server=([xml]$reader.ReadToEnd()).root} finally {$reader.Dispose()}
    } finally {$response.Dispose()}
    if ($server.currentgame -ne '0' -or $server.state -ne 'SUNSHINE_SERVER_FREE') {throw 'Sunshine busy'}
}
function Write-NewFile([string]$Path,[byte[]]$Data) {
    $stream=[IO.File]::Open($Path,'CreateNew','Write','None')
    try { $stream.Write($Data,0,$Data.Length); $stream.Flush($true) }
    finally { $stream.Dispose() }
}
function Restart-Checked {
    $old=@(Get-Process sunshine -ErrorAction SilentlyContinue | ForEach-Object Id)
    $start=Get-Date
    Restart-Service -Name $service -ErrorAction Stop
    for ($i=0;$i -lt 100;$i++) {
        Start-Sleep -Seconds 1
        $new=Get-Process sunshine -ErrorAction SilentlyContinue | Where-Object {$_.Id -notin $old}
        if (!$new -or !(Test-Path -LiteralPath $log)) { continue }
        $lines=Get-Content -LiteralPath $log -Tail 500
        $startup=$lines | Select-String 'Sunshine version:' | Select-Object -Last 1
        if (!$startup) { continue }
        $stamp=[datetime]::ParseExact($startup.Line.Substring(1,23),'yyyy-MM-dd HH:mm:ss.fff',[cultureinfo]::InvariantCulture)
        if ($stamp -lt $start.AddSeconds(-2)) {continue}
        $recent=$lines | Select-Object -Skip $startup.LineNumber
        if ($recent -match '(?i)(error|fatal): .*(apps\.json|parse.*app|application list)') {throw 'Catalog parse failure'}
        if ($recent -match 'Configuration UI available at' -and $recent -match 'Found .*encoder:') {return}
    }
    throw 'Sunshine did not become ready'
}
$written=$false
try {
    $svc=(Get-ItemProperty -LiteralPath 'HKLM:\SYSTEM\CurrentControlSet\Services\SunshineService').ImagePath.Trim('"')
    if ((Split-Path $svc -Leaf) -ne 'sunshinesvc.exe') {throw 'Unsupported service'}
    $root=Join-Path (Split-Path (Split-Path $svc)) 'config'
    $apps=Join-Path $root 'apps.json'
    $conf=Join-Path $root 'sunshine.conf'
    $log=Join-Path $root 'sunshine.log'
    if ($Adapter) {
        $target=$conf; $other=$apps
        $payload=[IO.File]::ReadAllBytes((Join-Path $Stage 'sunshine.next.conf'))
        $original=[IO.File]::ReadAllBytes((Join-Path $Stage 'sunshine.conf'))
        $secondary=Join-Path $Stage 'apps.original.json'
        $key=[regex]'(?im)^[ \t]*adapter_name[ \t]*=[ \t]*[^\r\n]*(?:\r?\n|\z)'
        $utf8=[Text.UTF8Encoding]::new($false,$true)
        $a=$utf8.GetString($original).TrimStart([char]0xfeff)
        $b=$utf8.GetString($payload).TrimStart([char]0xfeff)
        if ($key.Matches($a).Count -gt 1 -or $key.Matches($b).Count -gt 1 -or
            $key.Replace($a,'') -cne $key.Replace($b,'')) {throw 'Unexpected configuration change'}
    } else {
        $target=$apps; $other=$conf
        $payload=[IO.File]::ReadAllBytes((Join-Path $Stage 'apps.next.json'))
        $original=[IO.File]::ReadAllBytes((Join-Path $Stage 'apps.original.json'))
        $secondary=Join-Path $Stage 'sunshine.conf'
        $doc=[Text.Encoding]::UTF8.GetString($payload).TrimStart([char]0xfeff) | ConvertFrom-Json
        if ($null -eq $doc.apps -or $null -eq $doc.env) {throw 'Invalid app catalog'}
    }
    if ((Get-Digest $payload) -ne $After -or (Get-Digest $original) -ne $Before -or
        (Get-FileHash -LiteralPath $secondary).Hash -ne $Configuration) {throw 'Backup or staged file changed'}
    Assert-Idle
    $nonce=[guid]::NewGuid().ToString('N')
    $oldCopy=Join-Path $root "apps.$nonce.original"
    $tmp=Join-Path $root "apps.$nonce.new"
    if ((Get-FileHash $target).Hash -ne $Before -or (Get-FileHash $other).Hash -ne $Configuration) {throw 'Configuration drift'}
    Write-NewFile $tmp $payload
    [IO.File]::Replace($tmp,$target,$oldCopy)
    $written=$true
    if ((Get-FileHash $oldCopy).Hash -ne $Before -or (Get-FileHash $target).Hash -ne $After) {throw 'Unexpected file version'}
    Restart-Checked
    if ((Get-FileHash $target).Hash -ne $After -or (Get-FileHash $other).Hash -ne $Configuration) {throw 'Verification mismatch'}
    Remove-Item -LiteralPath $oldCopy
    exit 0
} catch {
    if ($written) {
        if ((Get-FileHash $target).Hash -ne $After) {exit 23}
        try {
            $failed=Join-Path $root "apps.$nonce.failed"
            [IO.File]::Replace($oldCopy,$target,$failed)
            Restart-Checked
            if ((Get-FileHash $target).Hash -ne $Before) {exit 22}
            Remove-Item -LiteralPath $failed
            exit 21
        } catch {exit 22}
    }
    Write-Error $_ -ErrorAction Continue
    exit 20
}
