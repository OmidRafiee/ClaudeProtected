$ErrorActionPreference='Stop'
. (Join-Path $PSScriptRoot '..\setup\JabberRoutes.ps1')
$fixture=Join-Path $PSScriptRoot "..\build\out\JabberRoutes-$([Guid]::NewGuid().ToString('N'))"
$ledger=Join-Path $fixture 'routes.json'
$gateway='192.0.2.1'
$prefixes=@('192.0.2.10/32','192.0.2.11/32','192.0.2.12/32')
$script:failDestination=''
$script:routes=@(
    [pscustomobject]@{DestinationPrefix='0.0.0.0/0';NextHop=$gateway;InterfaceIndex=27;RouteMetric=25;Store='ActiveStore'},
    [pscustomobject]@{DestinationPrefix=$prefixes[0];NextHop=$gateway;InterfaceIndex=27;RouteMetric=7;Store='ActiveStore'},
    [pscustomobject]@{DestinationPrefix=$prefixes[2];NextHop=$gateway;InterfaceIndex=27;RouteMetric=9;Store='ActiveStore'},
    [pscustomobject]@{DestinationPrefix=$prefixes[2];NextHop=$gateway;InterfaceIndex=27;RouteMetric=9;Store='PersistentStore'}
)
function Get-NetRoute { param($AddressFamily,$PolicyStore,$ErrorAction) $script:routes | Where-Object Store -eq $PolicyStore }
function New-NetRoute {
    param($DestinationPrefix,$InterfaceIndex,$NextHop,$RouteMetric,$PolicyStore)
    if(!$PolicyStore -and $DestinationPrefix -eq $script:failDestination){throw 'simulated failure'}
    $stores=if($PolicyStore){@($PolicyStore)}else{@('ActiveStore','PersistentStore')}
    foreach($store in $stores){
        $script:routes+=@([pscustomobject]@{DestinationPrefix=$DestinationPrefix;NextHop=$NextHop;InterfaceIndex=$InterfaceIndex;RouteMetric=$RouteMetric;Store=$store})
    }
}
function Remove-NetRoute {
    param($DestinationPrefix,$InterfaceIndex,$NextHop,$PolicyStore,$Confirm)
    $script:routes=@($script:routes | Where-Object { !($_.DestinationPrefix -eq $DestinationPrefix -and $_.InterfaceIndex -eq $InterfaceIndex -and $_.NextHop -eq $NextHop -and $_.Store -eq $PolicyStore) })
}
function Snapshot { ($script:routes | Sort-Object DestinationPrefix,Store | ConvertTo-Json -Compress) }

$before=Snapshot
$script:failDestination=$prefixes[1]
try { Add-JabberRoutes $gateway $prefixes $ledger; throw 'expected simulated failure' }
catch { if($_.Exception.Message -ne 'simulated failure'){throw} }
if((Test-Path -LiteralPath $ledger) -or (Snapshot) -cne $before){throw 'Failed installation did not restore existing routes.'}

$script:failDestination=''
Add-JabberRoutes $gateway $prefixes $ledger
$after=Snapshot
Add-JabberRoutes $gateway $prefixes $ledger
if((Snapshot) -cne $after){throw 'Rerunning setup changed the existing routes.'}
$changed=@($script:routes | Where-Object { $_.DestinationPrefix -eq $prefixes[0] -and $_.Store -eq 'ActiveStore' })[0]
$changed.RouteMetric=100
try { Restore-JabberRoutes $ledger; throw 'expected conflict' }
catch { if($_.Exception.Message -notlike '*was changed*'){throw} }
if(!(Test-Path -LiteralPath $ledger) -or $changed.RouteMetric -ne 100){throw 'Conflict or journal was lost.'}
$changed.RouteMetric=5
Restore-JabberRoutes $ledger
if((Test-Path -LiteralPath $ledger) -or (Snapshot) -cne $before){throw 'Uninstall did not restore the original routes.'}
Write-Host 'Jabber route persistence, retry, conflict handling and uninstall restoration passed.'
