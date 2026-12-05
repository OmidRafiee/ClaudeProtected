param([switch]$SelfTest)
$ErrorActionPreference = 'Stop'

function Count-FreshEvents([xml]$Document,[DateTimeOffset]$Since) {
    $drops=0
    $allows=0
    foreach($type in $Document.SelectNodes("//*[local-name()='type']")) {
        if($type.InnerText -notmatch '^FWPM_NET_EVENT_TYPE_(?:CLASSIFY_DROP(?:_MAC)?|CLASSIFY_ALLOW)$'){continue}
        $eventNode=$type.ParentNode
        $date=$eventNode.SelectSingleNode("./*[local-name()='header']/*[translate(local-name(),'ABCDEFGHIJKLMNOPQRSTUVWXYZ','abcdefghijklmnopqrstuvwxyz')='timestamp']")
        if(!$date){continue}
        $time=[DateTimeOffset]::MinValue
        if(![DateTimeOffset]::TryParse($date.InnerText,[Globalization.CultureInfo]::InvariantCulture,
            [Globalization.DateTimeStyles]::AssumeUniversal,[ref]$time) -or $time -lt $Since){continue}
        if($type.InnerText -like '*_DROP*'){$drops++}else{$allows++}
    }
    [pscustomobject]@{Blocked=$drops;Allowed=$allows}
}

if($SelfTest) {
    $doc=[xml]'<wfp><netEvents><item><header><timeStamp>2026-12-02T10:00:00Z</timeStamp></header><type>FWPM_NET_EVENT_TYPE_CLASSIFY_ALLOW</type></item><item><header><timeStamp>2026-12-02T10:00:04Z</timeStamp></header><type>FWPM_NET_EVENT_TYPE_CLASSIFY_DROP</type></item><item><header><timeStamp>2026-12-02T10:00:05Z</timeStamp></header><type>FWPM_NET_EVENT_TYPE_CLASSIFY_ALLOW</type></item></netEvents></wfp>'
    $sample=Count-FreshEvents $doc ([DateTimeOffset]::Parse('2026-12-02T10:00:02Z'))
    if($sample.Blocked -ne 1 -or $sample.Allowed -ne 1){throw 'Event parser self-test failed.'}
    'Event parser self-test passed.'
    return
}

$principal=[Security.Principal.WindowsPrincipal]::new([Security.Principal.WindowsIdentity]::GetCurrent())
if(!$principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    throw 'Right-click Test-Claude-UDP443.cmd and choose Run as administrator.'
}

$targets=Join-Path $PSScriptRoot 'Data\quic-targets.json'
if(!(Test-Path -LiteralPath $targets)){throw 'Run Register-Claude-QUIC-Rules.cmd to discover Claude executables first.'}
$apps=[ordered]@{}
foreach($target in @(ConvertFrom-Json -InputObject ([IO.File]::ReadAllText($targets)))){
    if(!$target -or !$target.Path){continue}
    $label=[string]$target.Label
    $i=2
    $key=$label
    while($apps.Contains($key)){$key="$label [$i]";$i++}
    $apps[$key]=$target.Path
}
if(!$apps.Count){throw 'No Claude executables were discovered.'}
$netsh=Join-Path $env:SystemRoot 'System32\netsh.exe'
$option=(& $netsh wfp show options optionsfor=netevents 2>&1) -join ' '
if($LASTEXITCODE -ne 0){throw 'Could not query Windows Filtering Platform diagnostics.'}
$wasOff=$option -match '(?i)\b(?:off|disabled|false)\b'
$wasOn=$option -match '(?i)\b(?:on|enabled|true)\b'
if(!$wasOff -and !$wasOn){Write-Host 'Using the existing WFP diagnostic setting.'}

$report=Join-Path $PSScriptRoot 'Claude-UDP443-Traffic-Result.txt'
$result=New-Object 'System.Collections.Generic.List[string]'
$changed=$false
try {
    if($wasOff -and !$wasOn){
        $update=& $netsh wfp set options netevents=on 2>&1
        if($LASTEXITCODE -ne 0){throw 'Could not enable temporary WFP event buffering.'}
        $changed=$true
    }
    $start=[DateTimeOffset]::UtcNow
    $result.Add('Start (UTC): '+$start.ToString('o'))
    Write-Host 'Open Claude Desktop normally now and use or reload Claude. Leave this window open for 45 seconds.'
    Start-Sleep -Seconds 45
    foreach($app in $apps.GetEnumerator()){
        if(!(Test-Path -LiteralPath $app.Value)){ $result.Add($app.Key+': executable has moved'); continue }
        $file=Join-Path ([IO.Path]::GetTempPath()) ('claude-wfp-'+[Guid]::NewGuid().ToString('N')+'.xml')
        try {
            $query=& $netsh wfp show netevents "file=$file" protocol=17 remoteport=443 ("appid="+$app.Value) 2>&1
            if($LASTEXITCODE -ne 0 -or !(Test-Path -LiteralPath $file)){
                $result.Add($app.Key+': WFP query failed')
                continue
            }
            $counts=Count-FreshEvents ([xml][IO.File]::ReadAllText($file)) $start
            $result.Add($app.Key+': blocked='+$counts.Blocked+'; allowed='+$counts.Allowed)
        } catch { $result.Add($app.Key+': Could not read WFP results') }
        finally { if(Test-Path -LiteralPath $file){Remove-Item -LiteralPath $file -Force} }
    }
}
finally {
    if($changed){
        $restore=& $netsh wfp set options netevents=off 2>&1
        if($LASTEXITCODE -ne 0){$result.Add('Windows did not restore the previous WFP buffering setting.')}
    }
    [IO.File]::WriteAllLines($report,$result,[Text.UTF8Encoding]::new($true))
}
$result
Write-Host ('Result file: '+$report)
