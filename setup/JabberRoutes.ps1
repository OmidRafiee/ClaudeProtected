param([string]$Request)

$ErrorActionPreference='Stop'

function Read-JabberRouteStore([string]$Store) {
    try { Get-NetRoute -AddressFamily IPv4 -PolicyStore $Store -ErrorAction Stop }
    catch { if($_.CategoryInfo.Category -ne 'ObjectNotFound'){throw} }
}

function Test-JabberRoute($Route,$Entry,[int]$Metric) {
    $Route.InterfaceIndex -eq $Entry.InterfaceIndex -and $Route.NextHop -eq $Entry.Gateway -and $Route.RouteMetric -eq $Metric
}

function Restore-JabberRoutes([string]$Ledger) {
    if(!(Test-Path -LiteralPath $Ledger)){return}
    $records=@((Get-Content -LiteralPath $Ledger -Raw | ConvertFrom-Json).Owned)
    foreach($entry in $records){
        foreach($store in 'PersistentStore','ActiveStore'){
            $matching=@(Read-JabberRouteStore $store | Where-Object DestinationPrefix -eq $entry.Prefix)
            foreach($route in $matching){
                if(!(Test-JabberRoute $route $entry 5) -and
                   ($store -ne 'ActiveStore' -or $null -eq $entry.PreviousMetric -or !(Test-JabberRoute $route $entry $entry.PreviousMetric))){
                    throw "Route $($entry.Prefix) in $store was changed. Verify it before retrying removal."
                }
            }
        }
        foreach($store in 'PersistentStore','ActiveStore'){
            $matching=@(Read-JabberRouteStore $store | Where-Object { $_.DestinationPrefix -eq $entry.Prefix -and (Test-JabberRoute $_ $entry 5) })
            if($matching.Count){
                Remove-NetRoute -DestinationPrefix $entry.Prefix -InterfaceIndex $entry.InterfaceIndex -NextHop $entry.Gateway `
                    -PolicyStore $store -Confirm:$false
            }
        }
        if($null -ne $entry.PreviousMetric){
            $prior=@(Read-JabberRouteStore 'ActiveStore' | Where-Object DestinationPrefix -eq $entry.Prefix)
            if(!$prior.Count){
                New-NetRoute -DestinationPrefix $entry.Prefix -InterfaceIndex $entry.InterfaceIndex -NextHop $entry.Gateway `
                    -RouteMetric $entry.PreviousMetric -PolicyStore ActiveStore | Out-Null
            }
        }
    }
    Remove-Item -LiteralPath $Ledger -Force
}

function Add-JabberRoutes([string]$Gateway,[string[]]$Prefixes,[string]$Ledger) {
    $active=@(Read-JabberRouteStore 'ActiveStore')
    $persistent=@(Read-JabberRouteStore 'PersistentStore')
    $defaults=@($active | Where-Object { $_.DestinationPrefix -eq '0.0.0.0/0' -and $_.NextHop -eq $Gateway })
    if($defaults.Count -ne 1){throw "Connect to the company network first. Expected one active default route via $Gateway."}
    $ifIndex=$defaults[0].InterfaceIndex
    $existingLedger=Test-Path -LiteralPath $Ledger
    if($existingLedger){
        $previous=Get-Content -LiteralPath $Ledger -Raw | ConvertFrom-Json
        if($previous.Gateway -ne $Gateway -or $previous.InterfaceIndex -ne $ifIndex -or
           (Compare-Object @($previous.Prefixes | Sort-Object) @($Prefixes | Sort-Object))){
            throw 'The Jabber route journal belongs to a different configuration. Remove those routes first.'
        }
    }

    $owned=@(foreach($prefix in $Prefixes){
        $oldActive=@($active | Where-Object DestinationPrefix -eq $prefix)
        $oldPersistent=@($persistent | Where-Object DestinationPrefix -eq $prefix)
        foreach($route in @($oldActive+$oldPersistent)){
            if($route.InterfaceIndex -ne $ifIndex -or $route.NextHop -ne $Gateway){throw "Conflicting route for $prefix was left intact."}
        }
        if($oldActive.Count -gt 1 -or $oldPersistent.Count -gt 1){throw "Multiple routes for $prefix were left intact."}
        if($oldPersistent.Count){continue}
        if($existingLedger){throw "Persistent route $prefix is missing. Remove the old journal and routes through the removal action first."}
        $metric=if($oldActive.Count){$oldActive[0].RouteMetric}else{$null}
        [pscustomobject]@{Prefix=$prefix;Gateway=$Gateway;InterfaceIndex=$ifIndex;PreviousMetric=$metric}
    })
    if(!$existingLedger -and $owned.Count){
        $record=[pscustomobject]@{Gateway=$Gateway;InterfaceIndex=$ifIndex;Prefixes=@($Prefixes);Owned=$owned}
        $null=[IO.Directory]::CreateDirectory((Split-Path -Parent $Ledger))
        $temporary="$Ledger.$([Guid]::NewGuid().ToString('N')).tmp"
        try {
            [IO.File]::WriteAllText($temporary,($record | ConvertTo-Json -Depth 6))
            [IO.File]::Move($temporary,$Ledger)
        } finally { if([IO.File]::Exists($temporary)){[IO.File]::Delete($temporary)} }
    }

    try {
        foreach($entry in $owned){
            $current=@(Read-JabberRouteStore 'ActiveStore' | Where-Object DestinationPrefix -eq $entry.Prefix)
            if($null -ne $entry.PreviousMetric){
                if($current.Count -ne 1 -or !(Test-JabberRoute $current[0] $entry $entry.PreviousMetric)){throw "Active route changed: $($entry.Prefix)."}
                Remove-NetRoute -DestinationPrefix $entry.Prefix -InterfaceIndex $ifIndex -NextHop $Gateway -PolicyStore ActiveStore -Confirm:$false
            } elseif($current.Count){throw "Active route appeared during setup: $($entry.Prefix)."}
            # With no PolicyStore override, Windows writes to both the active and persistent stores.
            New-NetRoute -DestinationPrefix $entry.Prefix -InterfaceIndex $ifIndex -NextHop $Gateway -RouteMetric 5 | Out-Null
        }
        foreach($store in 'PersistentStore','ActiveStore'){
            $routes=@(Read-JabberRouteStore $store)
            foreach($prefix in $Prefixes){
                $match=@($routes | Where-Object { $_.DestinationPrefix -eq $prefix -and $_.NextHop -eq $Gateway -and $_.InterfaceIndex -eq $ifIndex })
                if($match.Count -ne 1){throw "Could not verify $prefix in $store."}
            }
        }
    } catch {
        if(!$existingLedger -and $owned.Count){Restore-JabberRoutes $Ledger}
        throw
    }
    Write-Host "Verified $($Prefixes.Count) Jabber routes in ActiveStore and PersistentStore via $Gateway."
}

if($MyInvocation.InvocationName -ne '.'){
    $options=[Text.Encoding]::UTF8.GetString([Convert]::FromBase64String($Request)) | ConvertFrom-Json
    if($options.Action -eq 'Apply'){Add-JabberRoutes $options.Gateway @($options.Prefixes) $options.Ledger}
    elseif($options.Action -eq 'Remove'){Restore-JabberRoutes $options.Ledger}
    else{throw 'Invalid Jabber route operation.'}
}
