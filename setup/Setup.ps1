[CmdletBinding()]
param(
    [ValidateSet('Install','Uninstall','Quic','QuicRemove')][string]$Mode='Install',
    [string]$InstallRoot=(Join-Path $env:LOCALAPPDATA 'Programs\ClaudeProtection'),
    [string]$StateRoot=(Join-Path $env:LOCALAPPDATA 'ClaudeProtectionSetup'),
    [string]$StartupDirectory=[Environment]::GetFolderPath('Startup'),
    [string]$ClaudeSettingsPath,
    [string]$V2RayHome,
    [int]$ProxyPort,
    [string[]]$DirectPrograms=@('OUTLOOK.EXE','outlook.exe','olk.exe','CiscoJabber.exe'),
    [string]$DirectGitSshAddress,
    [ValidateRange(1,65535)][int]$DirectGitSshPort=22,
    [string[]]$DirectDomainControllers=@(),
    [string[]]$DirectLdapDiscoveryServers=@(),
    [string[]]$DirectSmbServers=@(),
    [string[]]$DirectJabberHosts=@(),[string]$JabberGateway,
    [string[]]$LocalZones=@(),[string[]]$LocalDnsServers=@(),
    [switch]$SplitDns,[switch]$Tun,[switch]$Browser,[switch]$Quic,
    [switch]$NoStartup,[switch]$NoPrompts,[switch]$TestMode
)
$ErrorActionPreference='Stop'
$setupVersion='7.0.20'
$utf8=New-Object Text.UTF8Encoding($false)
$InstallRoot=[IO.Path]::GetFullPath($InstallRoot)
$StateRoot=[IO.Path]::GetFullPath($StateRoot)
$data=Join-Path $InstallRoot 'Data'
$app=Join-Path $InstallRoot 'ClaudeProtection.exe'
$marker=Join-Path $InstallRoot 'installed.mode'
$stateFile=Join-Path $StateRoot 'installation.json'
$upgradeFile=Join-Path $StateRoot 'upgrade.json'
$payloadFiles=@('ClaudeProtection.exe','Setup.ps1','SetupNative.dll','JabberRoutes.ps1','Uninstall.cmd',
    'Register-Claude-QUIC-Rules.cmd','Test-Claude-UDP443.cmd','Test-Claude-UDP443.ps1','README-fa.txt','v2rayN-Claude-Proxy-Rule.json')
$jabberLedger=Join-Path $env:LOCALAPPDATA 'ClaudeProtectionJabberRoutes\routes.json'
$arp='HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\ClaudeProtectionSetup'
$programs=[Environment]::GetFolderPath('Programs')
$zone=@($LocalZones)
$dnsIp=@($LocalDnsServers)
$tsetmcDomain='tsetmc.com'
$tsetmcHosts=@('www.tsetmc.com','old.tsetmc.com','cdn.tsetmc.com')
if(!$ClaudeSettingsPath) {
    $cloudRoot=$env:CLAUDE_CONFIG_DIR
    if(!$cloudRoot){$cloudRoot=Join-Path $env:USERPROFILE '.claude'}
    $ClaudeSettingsPath=Join-Path $cloudRoot 'settings.json'
}

if($TestMode) {
    $fixture=[IO.Path]::GetFullPath((Split-Path -Parent $StateRoot)).TrimEnd('\')+'\'
    if($fixture -notmatch '(?i)\\SetupFixture-[^\\]+\\[^\\]+\\$'){throw 'TestMode requires an isolated setup fixture.'}
    $programs=Join-Path $fixture 'programs'
    foreach($requested in @($InstallRoot,$StateRoot,$StartupDirectory,$ClaudeSettingsPath,$V2RayHome)){
        if(!$requested -or ![IO.Path]::GetFullPath($requested).StartsWith($fixture,[StringComparison]::OrdinalIgnoreCase)){
            throw 'TestMode paths must stay inside the fixture.'
        }
    }
}

function Read-Raw([string]$Path) {
    if([IO.File]::Exists($Path)){return [Convert]::ToBase64String([IO.File]::ReadAllBytes($Path))}
    return $null
}

function Write-Raw([string]$Path,$Content) {
    if($null -eq $Content){
        if([IO.File]::Exists($Path)){[IO.File]::Delete($Path)}
        return
    }
    $dir=Split-Path -Parent $Path
    $null=[IO.Directory]::CreateDirectory($dir)
    $tmp=Join-Path $dir ('.claude-setup-'+[Guid]::NewGuid().ToString('N')+'.tmp')
    try {
        [IO.File]::WriteAllBytes($tmp,[Convert]::FromBase64String($Content))
        if([IO.File]::Exists($Path)){[IO.File]::Replace($tmp,$Path,[NullString]::Value)}
        else{[IO.File]::Move($tmp,$Path)}
    } finally { if([IO.File]::Exists($tmp)){[IO.File]::Delete($tmp)} }
}

function Bytes-For([string]$Text) {
    return [Convert]::ToBase64String($utf8.GetBytes($Text))
}

function Read-Json([string]$Path) {
    return ConvertFrom-Json -InputObject ([IO.File]::ReadAllText($Path))
}

function Json($Value) {
    return ConvertTo-Json -InputObject $Value -Depth 75 -Compress
}

function Property($Object,[string]$Name) {
    if($null -ne $Object){$entry=$Object.PSObject.Properties[$Name];if($entry){return $entry.Value}}
    return $null
}

function Put($Object,[string]$Name,$Value) {
    $Object|Add-Member -NotePropertyName $Name -NotePropertyValue $Value -Force
}

function Ask-Yes([string]$Question,[bool]$Default=$false) {
    $suffix=if($Default){'[Y/n]'}else{'[y/N]'}
    $reply=Read-Host "$Question $suffix"
    if(!$reply){return $Default}
    return ($reply -match '^(y|yes)$')
}

function Save-Journal {
    Write-Raw $stateFile (Bytes-For (Json $script:journal))
}

function Register-Change($Entry) {
    $script:journal.Changes=@($script:journal.Changes)+@($Entry)
    Save-Journal
}

function Set-OwnedFile([string]$Path,$After,[string]$Kind='File') {
    $before=Read-Raw $Path
    if($before -ceq $After -and $Kind -ne 'Startup'){return}
    Register-Change ([pscustomobject]@{Kind=$Kind;Path=$Path;Before=$before;After=$After})
    if((Read-Raw $Path) -cne $before){throw "File changed during setup: $Path"}
    Write-Raw $Path $After
}

function Install-StartMenuShortcut {
    if(!$programs){return}
    $path=Join-Path $programs 'Claude Protection.lnk'
    if(Test-Path -LiteralPath $path){return}
    $staged=Join-Path $StateRoot ('shortcut-'+[Guid]::NewGuid().ToString('N')+'.lnk')
    try {
        $shell=New-Object -ComObject WScript.Shell
        $link=$shell.CreateShortcut($staged)
        $link.TargetPath=$app
        $link.WorkingDirectory=$InstallRoot
        $link.Description='Claude Protection'
        $link.Save()
        Set-OwnedFile $path (Read-Raw $staged)
    } finally { if([IO.File]::Exists($staged)){[IO.File]::Delete($staged)} }
}

function Default-V2RayHome {
    $desktop=[Environment]::GetFolderPath('DesktopDirectory')
    foreach($base in @($desktop,(Join-Path $env:USERPROFILE 'Desktop'),$PSScriptRoot)){
        foreach($tail in @('v2rayN-windows-64\v2rayN-windows-64','v2rayN-windows-64','v2rayN')){
            $candidate=Join-Path $base $tail
            if(Test-Path -LiteralPath (Join-Path $candidate 'guiConfigs\guiNDB.db')){return $candidate}
        }
    }
    $process=Get-Process v2rayN,vMB -ErrorAction SilentlyContinue|Where-Object Path|Select-Object -First 1
    if($process){return Split-Path -Parent $process.Path}
    return ''
}

function Find-ClaudeExecutables {
    $candidates=@()
    $homeDir=$env:USERPROFILE
    $local=Join-Path $homeDir '.local\bin\claude.exe'
    if(Test-Path -LiteralPath $local){$candidates+=@([pscustomobject]@{Label='Claude Code (terminal)';Path=$local})}
    foreach($location in @('.vscode\extensions','.vscode-insiders\extensions')){
        $dirs=Get-ChildItem -LiteralPath (Join-Path $homeDir $location) -Directory -ErrorAction SilentlyContinue |
            Where-Object Name -Like 'anthropic.claude-code-*'
        foreach($dir in $dirs){
            $bin=Join-Path $dir.FullName 'resources\native-binary\claude.exe'
            if(Test-Path -LiteralPath $bin){$candidates+=@([pscustomobject]@{Label='Claude Code (VS Code)';Path=$bin})}
        }
    }
    foreach($dir in @('Programs\Claude','AnthropicClaude','Claude')){
        $bin=Join-Path (Join-Path $env:LOCALAPPDATA $dir) 'Claude.exe'
        if(Test-Path -LiteralPath $bin){$candidates+=@([pscustomobject]@{Label='Claude Desktop';Path=$bin})}
    }
    $packages=Get-AppxPackage -Name '*Claude*' -ErrorAction SilentlyContinue
    foreach($package in $packages){
        $bin=Join-Path $package.InstallLocation 'app\Claude.exe'
        if(Test-Path -LiteralPath $bin){$candidates+=@([pscustomobject]@{Label='Claude Desktop';Path=$bin})}
    }
    $firewall=Get-Item 'HKLM:\SYSTEM\CurrentControlSet\Services\SharedAccess\Parameters\FirewallPolicy\FirewallRules' -ErrorAction SilentlyContinue
    if($firewall){
        foreach($name in $firewall.GetValueNames()){
            $row=[string]$firewall.GetValue($name)
            if($row -match '(?i)\|App=([^|]*\\WindowsApps\\Claude_[^|]*\\app\\Claude\.exe)\|' -and (Test-Path -LiteralPath $Matches[1])){
                $candidates+=@([pscustomobject]@{Label='Claude Desktop';Path=$Matches[1]})
            }
        }
    }
    return @($candidates|Sort-Object Path -Unique)
}

function SQL($Value) {
    if($null -eq $Value){return 'NULL'}
    return "'"+([string]$Value).Replace("'","''")+"'"
}

function Db-Set([string]$Db,[string]$Table,[string]$Id,[string[]]$Names,$Before,$After) {
    $equal=$true
    for($i=0;$i -lt $Names.Count;$i++){if(([string]$Before[$i]) -cne ([string]$After[$i])){$equal=$false}}
    if($equal){return}
    $Entry=[pscustomobject]@{Kind='Database';Path=$Db;Table=$Table;Id=$Id;Columns=$Names;Before=@($Before);After=@($After)}
    Register-Change $Entry
    return (Db-Update $Entry $Before $After)
}

function Db-Update($Entry,$Expected,$Desired) {
    $new=@();$conditions=@()
    for($i=0;$i -lt $Entry.Columns.Count;$i++){
        $col=$Entry.Columns[$i]
        $new+=$col+'='+ (SQL $Desired[$i])
        $conditions+=$col+' IS '+(SQL $Expected[$i])
    }
    return "UPDATE $($Entry.Table) SET $($new -join ',') WHERE Id=$(SQL $Entry.Id) AND $($conditions -join ' AND ');"
}

function Direct-IPv4Routes([string[]]$Addresses,[string]$Setting) {
    foreach($entry in $Addresses){
        $text=([string]$entry).Trim()
        $ip=$null
        if(![Net.IPAddress]::TryParse($text,[ref]$ip) -or
           $ip.AddressFamily -ne [Net.Sockets.AddressFamily]::InterNetwork -or $ip.ToString() -cne $text -or
           [Net.IPAddress]::IsLoopback($ip) -or $ip.GetAddressBytes()[0] -eq 0 -or $ip.GetAddressBytes()[0] -ge 224){
            throw "$Setting requires unicast IPv4 addresses such as 192.0.2.10."
        }
        "$text/32"
    }
}

function Append-ProxyExceptions([string]$Current,[string]$Separator,[string[]]$Hosts) {
    $present=@($Current -split [regex]::Escape($Separator) | ForEach-Object {$_.Trim()})
    $missing=@($Hosts|Where-Object {$_ -notin $present})
    if(!$missing.Count -or '*' -in $present){return $Current}
    (@($Current.TrimEnd([char]$Separator)|Where-Object {$_})+$missing) -join $Separator
}

function Setup-V2Ray {
    param([string]$HomePath,[string]$GuiPath)
    $db=Join-Path $HomePath 'guiConfigs\guiNDB.db'
    $active=[SetupNative]::ReadRows($db,'SELECT Id, RuleSet, RuleNum FROM RoutingItem WHERE IsActive=1;')
    if($active.Count -ne 1){throw 'Expected exactly one active v2rayN routing profile.'}
    $row=$active[0].Values
    $claudeDomains=@('claude.ai','claude.com','anthropic.com','claudeusercontent.com','cluade.ir','claude.ir')|ForEach-Object {'domain:'+$_}
    $directDomains=@($zone+@('ir',$tsetmcDomain)|ForEach-Object {'domain:'+$_})
    $prefix=@(
        [ordered]@{Id=[Guid]::NewGuid().ToString('N');Enabled=$true;Remarks='Claude Protector - Claude via proxy';OutboundTag='proxy';Domain=$claudeDomains},
        [ordered]@{Id=[Guid]::NewGuid().ToString('N');Enabled=$true;Remarks='Claude Protector - Iran and local domains direct';OutboundTag='direct';Domain=$directDomains},
        [ordered]@{Id=[Guid]::NewGuid().ToString('N');Enabled=$true;Remarks='Claude Protector - Iran geosite direct';OutboundTag='direct';Domain=@('geosite:ir')}
    )
    if($DirectPrograms.Count) {
        $appRule=[ordered]@{Id=[Guid]::NewGuid().ToString('N');Enabled=$true;Remarks='Claude Protector - Outlook and Jabber direct';OutboundTag='direct';Process=@($DirectPrograms)}
        $prefix=@($prefix[0],$appRule)+@($prefix|Select-Object -Skip 1)
    }
    if($SplitDns) {
        $prefix+=@([ordered]@{Id=[Guid]::NewGuid().ToString('N');Enabled=$true;Remarks='Claude Protector - Local DNS direct';OutboundTag='direct';Ip=$dnsIp;Port='53';Network='tcp,udp'})
    }
    if($DirectGitSshAddress) {
        $prefix+=@([ordered]@{Id=[Guid]::NewGuid().ToString('N');Enabled=$true;Remarks='Claude Protector - Git SSH direct';OutboundTag='direct';Ip=$sshRoutes;Port=[string]$DirectGitSshPort;Network='tcp'})
    }
    $domainServices=@(
        @{Name='Domain Kerberos';Ip=$controllerRoutes;Port='88';Network='tcp,udp'},
        @{Name='Domain LDAP TCP';Ip=$controllerRoutes;Port='389';Network='tcp'},
        @{Name='Domain LDAP discovery';Ip=@(($controllerRoutes+$ldapDiscoveryRoutes) | Select-Object -Unique);Port='389';Network='udp'},
        @{Name='Domain SMB';Ip=@(($controllerRoutes+$smbRoutes) | Select-Object -Unique);Port='445';Network='tcp'}
    )
    foreach($service in $domainServices | Where-Object {$_.Ip.Count -gt 0}){
        $prefix+=@([ordered]@{Id=[Guid]::NewGuid().ToString('N');Enabled=$true;Remarks="Claude Protector - $($service.Name) direct";OutboundTag='direct';Ip=$service.Ip;Port=$service.Port;Network=$service.Network})
    }
    if($jabberRoutes.Count){
        $prefix+=@([ordered]@{Id=[Guid]::NewGuid().ToString('N');Enabled=$true;Remarks='Claude Protector - Jabber servers direct';OutboundTag='direct';Ip=$jabberRoutes;Network='tcp,udp'})
    }
    $rules=$prefix+@([ordered]@{Id=[Guid]::NewGuid().ToString('N');Enabled=$true;Remarks='Claude Protector - remaining TCP and UDP via proxy';OutboundTag='proxy';Network='tcp,udp'})
    $sqlChanges=@(Db-Set $db 'RoutingItem' $row[0] @('RuleSet','RuleNum') @($row[1],$row[2]) @((Json @($rules)),[string]$rules.Count))
    if($SplitDns) {
        $xray=[SetupNative]::ReadRows($db,'SELECT Id,NormalDNS,UseSystemHosts,DomainStrategy4Freedom FROM DNSItem WHERE CoreType=2 AND Enabled=1;')
        if($xray.Count -ne 1){throw 'Local DNS requires one enabled Xray DNS template in v2rayN.'}
        $v=$xray[0].Values
        $custom=ConvertFrom-Json -InputObject $v[1]
        if($null -eq (Property $custom 'servers')){throw 'The Xray DNS template has no server list.'}
        $scoped=@($zone|ForEach-Object {'domain:'+$_})
        $corps=@(
            [ordered]@{address=$dnsIp[0];domains=$scoped;skipFallback=$true;tag='claude-protector-local-dns'},
            [ordered]@{address=$dnsIp[1];domains=$scoped;skipFallback=$true;finalQuery=$true;tag='claude-protector-local-dns'}
        )
        $others=@($custom.servers|Where-Object {$_ -and ($_ -notin $dnsIp) -and ((Property $_ 'address') -notin $dnsIp)})
        Put $custom 'servers' @($corps+$others)
        $hosts=Property $custom 'hosts'
        if($hosts){
            foreach($hostName in @($hosts.PSObject.Properties.Name)){
                $normalized=$hostName -replace '^(?:domain|full):',''
                if(@($zone|Where-Object {$normalized -eq $_ -or $normalized.EndsWith('.'+$_,[StringComparison]::OrdinalIgnoreCase)}).Count){
                    $hosts.PSObject.Properties.Remove($hostName)
                }
            }
        }
        $sqlChanges+=@(Db-Set $db 'DNSItem' $v[0] @('NormalDNS','UseSystemHosts','DomainStrategy4Freedom') @($v[1],$v[2],$v[3]) @((Json $custom),'0','ForceIP'))
        $tunRows=[SetupNative]::ReadRows($db,'SELECT Id,NormalDNS,TunDNS FROM DNSItem WHERE CoreType=24 AND Enabled=1;')
        if($tunRows.Count -gt 1){throw 'Multiple enabled sing-box DNS templates were found.'}
        if($tunRows.Count -eq 1) {
            $s=$tunRows[0].Values
            $cols=@('NormalDNS','TunDNS')
            $old=@($s[1],$s[2])
            $new=@()
            foreach($item in $old){
                if([string]::IsNullOrWhiteSpace($item)){$new+=@($item);continue}
                $setting=ConvertFrom-Json -InputObject $item
                if($null -eq (Property $setting 'servers')){throw 'The sing-box DNS template has no server list.'}
                $tagA='claude-protector-local-primary';$tagB='claude-protector-local-secondary'
                $servers=@($setting.servers|Where-Object {$_ -and $_.tag -notin @($tagA,$tagB)})
                $rulesDns=@($setting.rules|Where-Object {$_ -and $_.server -notin @($tagA,$tagB)})
                $modern=@($servers|Where-Object {Property $_ 'type'}).Count -gt 0
                $a=if($modern){[ordered]@{type='udp';tag=$tagA;server=$dnsIp[0]}}else{[ordered]@{tag=$tagA;address=$dnsIp[0]}}
                $b=if($modern){[ordered]@{type='udp';tag=$tagB;server=$dnsIp[1]}}else{[ordered]@{tag=$tagB;address=$dnsIp[1]}}
                Put $setting 'servers' @(@($a,$b)+$servers)
                Put $setting 'rules' @(@(
                    [ordered]@{domain_suffix=$zone;query_type=@(33);server=$tagB},
                    [ordered]@{domain_suffix=$zone;server=$tagA}
                )+$rulesDns)
                $new+=@(Json $setting)
            }
            $sqlChanges+=@(Db-Set $db 'DNSItem' $s[0] $cols $old $new)
        } elseif($Tun){throw 'Local DNS in TUN requires an enabled sing-box DNS template.'}
    }
    $sqlChanges=@($sqlChanges|Where-Object {$_})
    if($sqlChanges.Count){[SetupNative]::Apply($db,[string[]]$sqlChanges)}
    $guiObject=Read-Json $GuiPath
    $systemProxy=Property $guiObject 'SystemProxyItem'
    $exceptions=Property $systemProxy 'SystemProxyExceptions'
    $mergedExceptions=Append-ProxyExceptions $exceptions ';' $tsetmcHosts
    $changeExceptions=$systemProxy -is [pscustomobject] -and $exceptions -cne $mergedExceptions
    if($changeExceptions){Put $systemProxy 'SystemProxyExceptions' $mergedExceptions}
    if($Tun){
        $tunSettings=Property $guiObject 'TunModeItem'
        if(!$tunSettings){throw 'This v2rayN version has no supported TUN settings object.'}
        Put $tunSettings 'EnableTun' $true
        Put $tunSettings 'StrictRoute' $false
    }
    if($Tun -or $changeExceptions){Set-OwnedFile $GuiPath (Bytes-For (Json $guiObject)) 'GuiConfig'}
}

function Set-ClaudeProxy([int]$Port) {
    $path=[IO.Path]::GetFullPath($ClaudeSettingsPath)
    $before=Read-Raw $path
    $settings=if($before){Read-Json $path}else{[pscustomobject]@{}}
    if($settings -isnot [pscustomobject]){throw 'Claude Code settings must contain a JSON object.'}
    $claudeEnv=Property $settings 'env'
    $hadEnv=$null -ne $claudeEnv
    if(!$hadEnv){$claudeEnv=[pscustomobject]@{};Put $settings 'env' $claudeEnv}
    if($claudeEnv -isnot [pscustomobject]){throw 'Claude Code env setting is not a JSON object.'}
    $proxy="http://127.0.0.1:$Port"
    $desired=[ordered]@{HTTP_PROXY=$proxy;HTTPS_PROXY=$proxy}
    $noProxy=if($claudeEnv.PSObject.Properties['NO_PROXY']){[string]$claudeEnv.NO_PROXY}else{'localhost,127.0.0.1,::1'}
    if(('.'+$tsetmcDomain) -notin @($noProxy -split ','|ForEach-Object {$_.Trim()})){
        $desired.NO_PROXY=Append-ProxyExceptions $noProxy ',' @($tsetmcDomain)
    }
    $edits=@()
    foreach($key in $desired.Keys){
        $entry=$claudeEnv.PSObject.Properties[$key]
        if($entry -and $entry.Value -is [string] -and $entry.Value -ceq $desired[$key]){continue}
        $edits+=@([pscustomobject]@{Key=$key;Present=[bool]$entry;Before=if($entry){$entry.Value}else{$null};After=$desired[$key]})
        Put $claudeEnv $key $desired[$key]
    }
    if(!$edits.Count){return}
    $after=Bytes-For (Json $settings)
    Register-Change ([pscustomobject]@{Kind='Claude';Path=$path;Before=$before;After=$after;HadEnv=$hadEnv;Edits=$edits})
    if((Read-Raw $path) -cne $before){throw 'Claude Code settings changed during setup.'}
    Write-Raw $path $after
}

function Restore-Claude($entry) {
    $raw=Read-Raw $entry.Path
    if($raw -ceq $entry.Before){return}
    if($raw -ceq $entry.After){Write-Raw $entry.Path $entry.Before;return}
    if(!$raw){return}
    $obj=Read-Json $entry.Path
    $envObj=Property $obj 'env'
    if(!$envObj){return}
    if($envObj -isnot [pscustomobject]){throw 'Claude Code env was edited after installation.'}
    $conflicts=@()
    foreach($v in $entry.Edits){
        $current=$envObj.PSObject.Properties[$v.Key]
        if($current -and $current.Value -ceq $v.After){
            if($v.Present){Put $envObj $v.Key $v.Before}else{$envObj.PSObject.Properties.Remove($v.Key)}
        } elseif($current -and (!$v.Present -or $current.Value -cne $v.Before)){$conflicts+=@($v.Key)}
    }
    if(!$entry.HadEnv -and @($envObj.PSObject.Properties).Count -eq 0){$obj.PSObject.Properties.Remove('env')}
    Write-Raw $entry.Path (Bytes-For (Json $obj))
    if($conflicts.Count){throw ('Claude Code settings changed after installation: '+($conflicts -join ', '))}
}

function Restore-Entry($entry) {
    switch($entry.Kind) {
        'Claude' { Restore-Claude $entry; return }
        'JabberRoutes' { if(Test-Path -LiteralPath $jabberLedger){Elevated-JabberRoutes 'Remove'}; return }
        'GuiConfig' {
            $raw=Read-Raw $entry.Path
            if($raw -ceq $entry.Before){return}
            if($raw -ceq $entry.After){Write-Raw $entry.Path $entry.Before;return}
            if(!$raw){throw 'The v2rayN GUI configuration was removed.'}
            $now=Read-Json $entry.Path
            $was=ConvertFrom-Json -InputObject ($utf8.GetString([Convert]::FromBase64String($entry.Before)).TrimStart([char]0xfeff))
            $installed=ConvertFrom-Json -InputObject $utf8.GetString([Convert]::FromBase64String($entry.After))
            $owned=@{TunModeItem=@('EnableTun','StrictRoute');SystemProxyItem=@('SystemProxyExceptions')}
            foreach($section in $owned.Keys){
                $currentSection=Property $now $section
                $previousSection=Property $was $section
                $installedSection=Property $installed $section
                foreach($key in $owned[$section]){
                    $previous=Property $previousSection $key
                    $installedValue=Property $installedSection $key
                    $current=Property $currentSection $key
                    if($previous -ceq $installedValue -or $current -ceq $previous){continue}
                    if($current -cne $installedValue){throw "v2rayN setting $key was edited after installation."}
                    if($previousSection.PSObject.Properties[$key]){Put $currentSection $key $previous}
                    else{$currentSection.PSObject.Properties.Remove($key)}
                }
            }
            Write-Raw $entry.Path (Bytes-For (Json $now))
            return
        }
        'Database' {
            $cols=$entry.Columns -join ','
            $rows=[SetupNative]::ReadRows($entry.Path,"SELECT $cols FROM $($entry.Table) WHERE Id=$(SQL $entry.Id);")
            if($rows.Count -ne 1){throw 'v2rayN row no longer exists.'}
            $now=$rows[0].Values
            $isBefore=$true;$isAfter=$true
            for($i=0;$i -lt $entry.Columns.Count;$i++){
                if([string]$now[$i] -cne [string]$entry.Before[$i]){$isBefore=$false}
                if([string]$now[$i] -cne [string]$entry.After[$i]){$isAfter=$false}
            }
            if($isBefore){return}
            if(!$isAfter){throw 'v2rayN settings changed after installation.'}
            [SetupNative]::Apply($entry.Path,[string[]]@((Db-Update $entry $now $entry.Before)))
            return
        }
        default {
            $raw=Read-Raw $entry.Path
            if($raw -ceq $entry.Before){return}
            if($entry.Kind -eq 'Startup'){
                if(!$raw){Write-Raw $entry.Path $entry.Before;return}
                $ownedCommand=('"{0}" --background' -f $app).Replace('"','""')
                $owned=@('Option Explicit','Dim shell','Set shell = CreateObject("WScript.Shell")',('shell.Run "'+$ownedCommand+'", 0, False')) -join [Environment]::NewLine
                if([IO.File]::ReadAllText($entry.Path).Trim() -ceq $owned.Trim()){
                    Write-Raw $entry.Path $entry.Before;return
                }
            }
            if($raw -cne $entry.After){throw "File changed after installation: $($entry.Path)"}
            Write-Raw $entry.Path $entry.Before
        }
    }
}

function Run-Quic([bool]$Add) {
    $method=if($Add){'--quic-on'}else{'--quic-off'}
    $paths=@()
    if($Add){
        $found=@(Find-ClaudeExecutables)
        $again=Join-Path $data 'quic-targets.json'
        if($found.Count){[IO.File]::WriteAllText($again,(Json @($found)),$utf8)}
        $paths=@($found|ForEach-Object Path)
    } else {
        $ledger=Join-Path $data 'owned-quic.txt'
        if(Test-Path -LiteralPath $ledger){$paths=@(Get-Content -LiteralPath $ledger|Where-Object {$_}|Sort-Object -Unique)}
    }
    foreach($path in $paths){
        $p=Start-Process -FilePath $app -ArgumentList "$method ""$path""" -WindowStyle Hidden -Wait -PassThru
        if($p.ExitCode -ne 0){throw "Windows could not change the UDP/443 rule for $path (exit $($p.ExitCode))."}
    }
    Write-Host "QUIC targets processed: $($paths.Count)"
}

function Elevated-Quic([string]$Action) {
    if($TestMode){return}
    $priv=[Security.Principal.WindowsPrincipal]::new([Security.Principal.WindowsIdentity]::GetCurrent())
    if($priv.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)){
        Run-Quic ($Action -eq 'Quic');return
    }
    $parameters="-NoProfile -ExecutionPolicy Bypass -File ""$PSCommandPath"" -Mode $Action -InstallRoot ""$InstallRoot"""
    $proc=Start-Process -FilePath (Join-Path $PSHOME 'powershell.exe') -ArgumentList $parameters -Verb RunAs -Wait -PassThru -WindowStyle Hidden
    if($proc.ExitCode -ne 0){throw 'The elevated firewall operation did not complete.'}
}

function Elevated-JabberRoutes([string]$Action) {
    if($TestMode){throw 'Use the isolated Jabber route fixture for route changes.'}
    $scriptPath=Join-Path $PSScriptRoot 'JabberRoutes.ps1'
    $request=[Convert]::ToBase64String($utf8.GetBytes((Json @{Action=$Action;Gateway=$JabberGateway;Prefixes=$jabberRoutes;Ledger=$jabberLedger})))
    $priv=[Security.Principal.WindowsPrincipal]::new([Security.Principal.WindowsIdentity]::GetCurrent())
    if($priv.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)){
        & $scriptPath -Request $request
        return
    }
    $arguments="-NoProfile -ExecutionPolicy Bypass -File ""$scriptPath"" -Request $request"
    $proc=Start-Process -FilePath (Join-Path $PSHOME 'powershell.exe') -ArgumentList $arguments -Verb RunAs -Wait -PassThru -WindowStyle Hidden
    if($proc.ExitCode -ne 0){throw "The elevated Jabber route operation ($Action) did not complete."}
}

function Rollback {
    $problems=@()
    if(!$TestMode){
        try {
            if(Test-Path -LiteralPath (Join-Path $data 'owned-quic.txt')){Elevated-Quic 'QuicRemove'}
        } catch { $problems+=@($_.Exception.Message) }
        try {
            if(Test-Path -LiteralPath (Join-Path $data 'browser-policy-backup.json')){
                $pending=[SetupNative]::BrowserPolicies($data,$true)
                if($pending){throw 'Windows did not restore browser policy. The backup was retained.'}
            }
        } catch { $problems+=@($_.Exception.Message) }
    }
    $edits=@($script:journal.Changes)
    for($i=$edits.Count-1;$i -ge 0;$i--){
        try{Restore-Entry $edits[$i]}catch{$problems+=@($_.Exception.Message)}
    }
    return $problems
}

function Assert-OwnedInstall {
    if($script:journal.Root -ine $InstallRoot -or !(Test-Path -LiteralPath $marker) -or
       [IO.File]::ReadAllText($marker).Trim() -cne $script:journal.Token){throw 'Install folder identity check failed.'}
    $rootInfo=Get-Item -LiteralPath $InstallRoot -Force
    if($rootInfo.Attributes -band [IO.FileAttributes]::ReparsePoint){throw 'Install directory is a link.'}
    $expectedRoot=[IO.Path]::GetFullPath($script:journal.Root)
    if($rootInfo.FullName -ine $expectedRoot){throw 'Install path resolved outside the recorded root.'}
}

function Stop-InstalledProtector {
    $running=$false
    if(!$TestMode){
        foreach($p in @(Get-Process ClaudeProtection -ErrorAction SilentlyContinue)){
            if($p.Path -and $p.Path -ieq $app){
                $running=$true
                Stop-Process -Id $p.Id
                if(!$p.WaitForExit(4000)){throw 'Claude Protection is still running.'}
            }
        }
    }
    return $running
}

function Installed-PayloadPath([string]$Name) {
    if($Name -cnotin $payloadFiles){throw "Unexpected Setup file: $Name"}
    $path=Join-Path $InstallRoot $Name
    $item=Get-Item -LiteralPath $path -Force -ErrorAction SilentlyContinue
    if($item -and ($item.PSIsContainer -or ($item.Attributes -band [IO.FileAttributes]::ReparsePoint))){
        throw "Setup cannot replace a directory or link: $path"
    }
    return $path
}

function Restore-InterruptedUpgrade {
    if(![IO.File]::Exists($upgradeFile)){return}
    $pending=Read-Json $upgradeFile
    if($pending.Token -cne $script:journal.Token -or $pending.Root -ine $InstallRoot){throw 'Upgrade backup belongs to a different installation.'}
    foreach($file in $pending.Files){
        $path=Installed-PayloadPath $file.Name
        $current=Read-Raw $path
        if($current -cne $file.Before -and $current -cne $file.After){throw "File changed after upgrade started: $path"}
    }
    foreach($file in $pending.Files){
        $path=Installed-PayloadPath $file.Name
        if((Read-Raw $path) -cne $file.Before){Write-Raw $path $file.Before}
    }
    if(!$TestMode){Set-ItemProperty -LiteralPath $arp -Name 'DisplayVersion' -Value $pending.PreviousVersion}
    [IO.File]::Delete($upgradeFile)
}

function Update-OwnedInstall {
    $script:journal=Read-Json $stateFile
    Assert-OwnedInstall
    $previousVersion=$null
    if(!$TestMode){
        $registered=Get-ItemProperty -LiteralPath $arp
        if($registered.ProtectorToken -cne $script:journal.Token -or $registered.InstallLocation -ine $InstallRoot -or !$registered.DisplayVersion){
            throw 'The Windows uninstall registration does not match this installation.'
        }
        $previousVersion=$registered.DisplayVersion
    }
    # Read the complete incoming package before closing the running app or touching installed files.
    $incoming=@{}
    foreach($name in $payloadFiles){
        $incoming[$name]=Read-Raw (Join-Path $PSScriptRoot $name)
        if($null -eq $incoming[$name]){throw "Setup package is missing $name."}
    }
    $running=Stop-InstalledProtector
    try {
        Restore-InterruptedUpgrade
        if(!$TestMode){$previousVersion=Get-ItemPropertyValue -LiteralPath $arp -Name 'DisplayVersion'}
        $files=@(foreach($name in $payloadFiles){
            $before=Read-Raw (Installed-PayloadPath $name)
            if($before -cne $incoming[$name]){[pscustomobject]@{Name=$name;Before=$before;After=$incoming[$name]}}
        })
        $backup=@{Root=$InstallRoot;Token=$script:journal.Token;PreviousVersion=$previousVersion;Files=$files}
        Write-Raw $upgradeFile (Bytes-For (Json $backup))
        try {
            foreach($file in $files){
                $path=Installed-PayloadPath $file.Name
                if((Read-Raw $path) -cne $file.Before){throw "File changed during upgrade: $path"}
                Write-Raw $path $file.After
            }
            if(!$TestMode){Set-ItemProperty -LiteralPath $arp -Name 'DisplayVersion' -Value $setupVersion}
            [IO.File]::Delete($upgradeFile)
        } catch {
            Restore-InterruptedUpgrade
            throw
        }
        Write-Host "Updated Claude Protection to $setupVersion in $InstallRoot. Existing settings were kept."
    } finally {
        if($running -and ![IO.File]::Exists($upgradeFile)){
            try { Start-Process -FilePath $app -ArgumentList '--background' -WindowStyle Hidden }
            catch { Write-Warning "Open Claude Protection again from Start: $($_.Exception.Message)" }
        }
    }
}

function Remove-OwnedInstall {
    Assert-OwnedInstall
    $expectedRoot=$InstallRoot
    foreach($file in ($payloadFiles+@('Claude-UDP443-Traffic-Result.txt'))){
        $path=Join-Path $InstallRoot $file
        if(Test-Path -LiteralPath $path){Remove-Item -LiteralPath $path -Force}
    }
    if(Test-Path -LiteralPath $data){
        $d=Get-Item -LiteralPath $data -Force
        if($d.Parent.FullName -ine $expectedRoot -or ($d.Attributes -band [IO.FileAttributes]::ReparsePoint)){
            throw 'App data directory failed the install-root check.'
        }
        $nested=@(Get-ChildItem -LiteralPath $data -Force|Where-Object {$_.PSIsContainer})
        if($nested.Count){throw 'The app data folder contains unowned subdirectories. Keep them separately before retrying.'}
        foreach($f in @(Get-ChildItem -LiteralPath $data -Force -File)){Remove-Item -LiteralPath $f.FullName -Force}
        Remove-Item -LiteralPath $data
    }
    if(!$TestMode -and (Test-Path -LiteralPath $arp)){
        if((Get-ItemProperty -LiteralPath $arp).ProtectorToken -eq $script:journal.Token){Remove-Item -LiteralPath $arp -Force}
    }
    if(Test-Path -LiteralPath $marker){Remove-Item -LiteralPath $marker -Force}
    if(!(Get-ChildItem -LiteralPath $InstallRoot -Force|Select-Object -First 1)){Remove-Item -LiteralPath $InstallRoot}
    [IO.File]::Delete($stateFile)
    if(!$script:journal.StateFolderExisted -and !(Get-ChildItem -LiteralPath $StateRoot -Force|Select-Object -First 1)){
        Remove-Item -LiteralPath $StateRoot
    }
}

if($Mode -in @('Quic','QuicRemove')){
    if(!(Test-Path -LiteralPath $marker)){throw 'Install Claude Protection first.'}
    Elevated-Quic $Mode
    exit 0
}

$native=Join-Path $PSScriptRoot 'SetupNative.dll'
$null=[Reflection.Assembly]::LoadFrom($native)
if($InstallRoot -eq $StateRoot -or $StateRoot.StartsWith($InstallRoot.TrimEnd('\')+'\',[StringComparison]::OrdinalIgnoreCase)){
    throw 'The journal must be outside the install folder.'
}
$sha=[Security.Cryptography.SHA256]::Create()
try { $lockId=[Convert]::ToBase64String($sha.ComputeHash($utf8.GetBytes($StateRoot.ToUpperInvariant()))).Replace('/','_').Replace('+','-') }
finally { $sha.Dispose() }
$setupLock=[Threading.Mutex]::new($false,"Local\ClaudeProtectionSetup-$lockId")
try { $acquired=$setupLock.WaitOne(0) }
catch [Threading.AbandonedMutexException] { $acquired=$true }
if(!$acquired){throw 'Another Claude Protection setup or uninstall is running.'}
if($Mode -eq 'Uninstall'){
    if(!(Test-Path -LiteralPath $stateFile)){throw 'No setup journal was found.'}
    $script:journal=Read-Json $stateFile
    if([IO.Path]::GetFullPath($script:journal.Root) -ine $InstallRoot){throw 'Setup journal belongs to a different install folder.'}
    if(!$TestMode -and $script:journal.V2RayHome -and (Get-Process v2rayN,vMB -ErrorAction SilentlyContinue)){
        throw 'Exit v2rayN before uninstalling so its routing and DNS settings can be restored safely.'
    }
    Assert-OwnedInstall
    $null=Stop-InstalledProtector
    Restore-InterruptedUpgrade
    $issues=@(Rollback)
    if($issues.Count){throw ("Uninstall needs attention. The journal was kept: "+($issues -join ' | '))}
    Remove-OwnedInstall
    Write-Host 'Uninstalled. Installer-owned settings and rules were restored.'
    exit 0
}

if(Test-Path -LiteralPath $stateFile){Update-OwnedInstall;exit 0}
if(Test-Path -LiteralPath $InstallRoot){throw 'The install folder already exists. Use another clean folder or uninstall first.'}
if(!$V2RayHome -and !$TestMode){$V2RayHome=Default-V2RayHome}
if(!$NoPrompts){
    Write-Host "Claude Protection Setup $setupVersion"
    Write-Host 'This setup backs up the active routing profile and replaces its rules with the Iran/local-direct profile.'
    $candidate=Read-Host "v2rayN folder (Enter for detected: $V2RayHome; type skip to install UI only)"
    if($candidate -eq 'skip'){$V2RayHome=''}elseif($candidate){$V2RayHome=$candidate.Trim('"')}
    if($V2RayHome){
        $zonesText=Read-Host 'Optional local domain suffixes for direct routing, comma-separated (Enter to skip)'
        if($zonesText){$zone=@($zonesText -split ','|ForEach-Object {$_.Trim().TrimEnd('.')})}
        $SplitDns=($zone.Count -gt 0) -and (Ask-Yes 'Configure split DNS for the local domains')
        if($SplitDns){
            $serverText=Read-Host 'Two local DNS IPv4 addresses, comma-separated'
            $dnsIp=@($serverText -split ','|ForEach-Object {$_.Trim()})
        }
        $Tun=Ask-Yes 'Enable v2rayN TUN and turn Strict Route off' $true
        $programAnswer=Read-Host 'Direct apps in TUN (Enter for Outlook and Jabber; commas to customize; skip for none)'
        if($programAnswer -eq 'skip'){$DirectPrograms=@()}
        elseif($programAnswer){$DirectPrograms=@($programAnswer -split ','|ForEach-Object {$_.Trim()})}
        $sshAddressHint=if($DirectGitSshAddress){$DirectGitSshAddress}else{'skip'}
        $sshAnswer=Read-Host "Git SSH server IPv4 for direct routing (Enter for $sshAddressHint)"
        if($sshAnswer -eq 'skip'){$DirectGitSshAddress=''}
        elseif($sshAnswer){$DirectGitSshAddress=$sshAnswer}
        if($DirectGitSshAddress){
            $sshPortAnswer=Read-Host "Git SSH destination port (Enter for $DirectGitSshPort)"
            if($sshPortAnswer){
                $portNumber=0
                if(![int]::TryParse($sshPortAnswer,[ref]$portNumber)){throw 'Git SSH port must be an integer from 1 to 65535.'}
                $DirectGitSshPort=$portNumber
            }
        }
        $controllerAnswer=Read-Host 'Optional domain controller IPv4 addresses (Kerberos, LDAP and SMB; comma-separated)'
        if($controllerAnswer){$DirectDomainControllers=$controllerAnswer -split ','}
        $ldapAnswer=Read-Host 'Optional additional LDAP discovery server IPv4 addresses (comma-separated)'
        if($ldapAnswer){$DirectLdapDiscoveryServers=$ldapAnswer -split ','}
        $smbAnswer=Read-Host 'Optional additional SMB server IPv4 addresses (comma-separated)'
        if($smbAnswer){$DirectSmbServers=$smbAnswer -split ','}
        $jabberAnswer=Read-Host 'Optional Jabber IPv4 addresses to bypass TUN persistently (comma-separated)'
        if($jabberAnswer){$DirectJabberHosts=$jabberAnswer -split ','}
        if($DirectJabberHosts.Count){
            $gatewayAnswer=Read-Host "Company network IPv4 gateway (Enter to use $JabberGateway)"
            if($gatewayAnswer){$JabberGateway=$gatewayAnswer.Trim()}
        }
    }
    $Quic=Ask-Yes 'Add UDP/443 block rules for detected Claude applications' $true
    $Browser=Ask-Yes 'Apply browser policies that block Claude until the Protector proxy verifies its Xray routing'
    $NoStartup=!(Ask-Yes 'Start Claude Protection at Windows sign-in' $true)
}
if(!$TestMode -and $V2RayHome -and (Get-Process v2rayN,vMB -ErrorAction SilentlyContinue)){
    if($NoPrompts){throw 'Exit v2rayN before installing its routing or DNS changes.'}
    Read-Host 'Exit v2rayN from the notification area, then press Enter'|Out-Null
    if(Get-Process v2rayN,vMB -ErrorAction SilentlyContinue){throw 'v2rayN is still running.'}
}
foreach($suffix in $zone){
    if($suffix -notmatch '^(?:[A-Za-z0-9](?:[A-Za-z0-9-]{0,61}[A-Za-z0-9])?\.)+[A-Za-z0-9](?:[A-Za-z0-9-]{0,61}[A-Za-z0-9])?$'){
        throw 'Local suffixes must be domain names such as internal.example.'
    }
}
if($SplitDns){
    if(!$zone.Count -or $dnsIp.Count -ne 2 -or $dnsIp[0] -eq $dnsIp[1]){
        throw 'Split DNS requires at least one local domain and two distinct IPv4 resolvers.'
    }
    foreach($server in $dnsIp){
        $address=$null
        if(![Net.IPAddress]::TryParse($server,[ref]$address) -or $address.AddressFamily -ne [Net.Sockets.AddressFamily]::InterNetwork -or
           [Net.IPAddress]::IsLoopback($address) -or $address.Equals([Net.IPAddress]::Any)){
            throw 'Each resolver must be a reachable, non-loopback IPv4 address.'
        }
    }
}
foreach($directProgram in $DirectPrograms){
    if($directProgram -notmatch '^[A-Za-z0-9][A-Za-z0-9 ._-]{0,120}\.exe$'){
        throw 'Direct app entries must be executable names such as OUTLOOK.EXE.'
    }
}
$DirectGitSshAddress=([string]$DirectGitSshAddress).Trim()
$sshRoutes=@()
if($DirectGitSshAddress){
    $sshRoutes=@(Direct-IPv4Routes @($DirectGitSshAddress) 'Git SSH direct routing')
}
$controllerRoutes=@(Direct-IPv4Routes $DirectDomainControllers 'Domain controllers' | Select-Object -Unique)
$ldapDiscoveryRoutes=@(Direct-IPv4Routes $DirectLdapDiscoveryServers 'LDAP discovery servers' | Select-Object -Unique)
$smbRoutes=@(Direct-IPv4Routes $DirectSmbServers 'SMB servers' | Select-Object -Unique)
$jabberRoutes=@(Direct-IPv4Routes $DirectJabberHosts 'Jabber hosts' | Select-Object -Unique)
if($jabberRoutes.Count){
    if(!$V2RayHome -or !$JabberGateway){throw 'Jabber bypass requires a v2rayN profile and the company network gateway.'}
    $JabberGateway=@(Direct-IPv4Routes @($JabberGateway) 'Jabber gateway')[0].Split('/')[0]
}
if(!$V2RayHome -and ($sshRoutes.Count -or $controllerRoutes.Count -or $ldapDiscoveryRoutes.Count -or $smbRoutes.Count)){
    throw 'Direct service routing requires a v2rayN profile.'
}
$gui=$null
if($V2RayHome){
    $V2RayHome=[IO.Path]::GetFullPath($V2RayHome)
    $gui=Join-Path $V2RayHome 'guiConfigs\guiNConfig.json'
    if(!(Test-Path -LiteralPath $gui) -or !(Test-Path -LiteralPath (Join-Path $V2RayHome 'guiConfigs\guiNDB.db'))){
        throw 'Select the v2rayN directory containing guiConfigs\guiNConfig.json and guiNDB.db.'
    }
    if(!$ProxyPort){
        $profile=Read-Json $gui
        $inbounds=@($profile.Inbound | Where-Object { $_ -and $_.LocalPort -gt 0 })
        if($inbounds.Count){$ProxyPort=[int]$inbounds[0].LocalPort}
    }
    if(!$NoPrompts){
        $answer=Read-Host "v2rayN local HTTP or Mixed proxy port (Enter to use $ProxyPort)"
        if($answer){$ProxyPort=[int]$answer}
    }
    if($ProxyPort -lt 1 -or $ProxyPort -gt 65535 -or $ProxyPort -eq 37863){throw 'Enter a valid local v2rayN proxy port.'}
}
if(!$TestMode -and !(Get-Command node.exe -ErrorAction SilentlyContinue) -and
   !(Test-Path -LiteralPath (Join-Path $env:ProgramFiles 'nodejs\node.exe'))){
    Write-Warning 'Node.js 22+ is required for VPN/IP tests and the local Protector proxy. Install it before using the app.'
}

$script:journal=[pscustomobject]@{Schema=1;Root=$InstallRoot;Token=[Guid]::NewGuid().ToString('N');Changes=@();V2RayHome=$V2RayHome;StateFolderExisted=(Test-Path -LiteralPath $StateRoot)}
Save-Journal
try {
    $null=[IO.Directory]::CreateDirectory($data)
    [IO.File]::WriteAllText($marker,$script:journal.Token,$utf8)
    foreach($file in $payloadFiles){
        Copy-Item -LiteralPath (Join-Path $PSScriptRoot $file) -Destination (Join-Path $InstallRoot $file)
    }
    Install-StartMenuShortcut
    $legacy=Join-Path $StartupDirectory 'Claude Proxy Watchdog.vbs'
    $standard=Join-Path $StartupDirectory 'ClaudeProtection.vbs'
    $startupFile=if((Test-Path -LiteralPath $legacy) -and [IO.File]::ReadAllText($legacy).Contains('ClaudeProtection')){$legacy}else{$standard}
    [IO.File]::WriteAllText((Join-Path $data 'startup-file.txt'),(Split-Path -Leaf $startupFile),$utf8)
    if(!$NoStartup){
        $command=('"{0}" --background' -f $app).Replace('"','""')
        $vbs=@('Option Explicit','Dim shell','Set shell = CreateObject("WScript.Shell")',('shell.Run "'+$command+'", 0, False')) -join [Environment]::NewLine
        Set-OwnedFile $startupFile (Bytes-For ($vbs+[Environment]::NewLine)) 'Startup'
    } else {
        Register-Change ([pscustomobject]@{Kind='Startup';Path=$startupFile;Before=(Read-Raw $startupFile);After=(Read-Raw $startupFile)})
    }
    if($V2RayHome){
        Setup-V2Ray $V2RayHome $gui
        Set-ClaudeProxy $ProxyPort
        $core=Join-Path $V2RayHome 'binConfigs\config.json'
        [IO.File]::WriteAllText((Join-Path $data 'protection-state.txt'),'on',$utf8)
        [IO.File]::WriteAllText((Join-Path $data 'connection.json'),(Json @{XrayConfig=$core;XrayPort=$ProxyPort}),$utf8)
    }
    if($jabberRoutes.Count){
        $anotherJournal=Test-Path -LiteralPath $jabberLedger
        $routeChange=[pscustomobject]@{Kind='JabberRoutes'}
        if(!$anotherJournal){Register-Change $routeChange}
        Elevated-JabberRoutes 'Apply'
        if($anotherJournal){Register-Change $routeChange}
    }
    $targets=@(Find-ClaudeExecutables)
    [IO.File]::WriteAllText((Join-Path $data 'quic-targets.json'),(Json @($targets)),$utf8)
    if($Quic){Elevated-Quic 'Quic'}
    if($Browser -and !$TestMode){
        $pending=[SetupNative]::BrowserPolicies($data,$false)
        if($pending){throw 'Windows could not apply the optional browser policy.'}
    }
    if(!$TestMode){
        if(Test-Path -LiteralPath $arp){throw 'A previous uninstall entry already exists.'}
        $null=New-Item -Path $arp -Force
        New-ItemProperty -LiteralPath $arp -Name 'ProtectorToken' -Value $script:journal.Token|Out-Null
        New-ItemProperty -LiteralPath $arp -Name 'DisplayName' -Value 'Claude Protection'|Out-Null
        New-ItemProperty -LiteralPath $arp -Name 'DisplayVersion' -Value $setupVersion|Out-Null
        New-ItemProperty -LiteralPath $arp -Name 'InstallLocation' -Value $InstallRoot|Out-Null
        New-ItemProperty -LiteralPath $arp -Name 'DisplayIcon' -Value ('"{0}",0' -f $app)|Out-Null
        $uninstaller=Join-Path $InstallRoot 'Uninstall.cmd'
        $uninstallCommand='"{0}" /d /c ""{1}""' -f $env:ComSpec,$uninstaller
        New-ItemProperty -LiteralPath $arp -Name 'UninstallString' -Value $uninstallCommand|Out-Null
    }
    Write-Host "Installed in $InstallRoot"
    if($V2RayHome){Write-Host 'Start v2rayN again and open a fresh Claude Code session.'}
    if(!$TestMode -and !$NoPrompts -and (Ask-Yes 'Open Claude Protection now' $true)){Start-Process -FilePath $app}
}
catch {
    $message=$_.Exception.Message
    try {
        $issues=@(Rollback)
        if(!$issues.Count){Remove-OwnedInstall}
        else {Write-Warning ('Automatic rollback incomplete. Keep the installation journal: '+($issues -join ' | '))}
    } catch {Write-Warning ('Automatic rollback incomplete: '+$_.Exception.Message)}
    throw $message
}
