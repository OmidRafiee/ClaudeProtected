[CmdletBinding()]
param([switch]$Verify)
$ErrorActionPreference='Stop'
$root=Split-Path -Parent $PSScriptRoot
$project=Join-Path $root 'ClaudeProtected.sln'
$out=Join-Path $PSScriptRoot 'out'
$payload=Join-Path $out 'payload'
$null=New-Item -ItemType Directory -Force -Path $payload
$msbuild=Get-Command MSBuild.exe -ErrorAction SilentlyContinue
if($msbuild){$engine=$msbuild.Source}
else {
    $locator=Join-Path ([Environment]::GetFolderPath('ProgramFilesX86')) 'Microsoft Visual Studio\Installer\vswhere.exe'
    if(Test-Path -LiteralPath $locator){
        $engine=& $locator -latest -products '*' -requires Microsoft.Component.MSBuild -find 'MSBuild\**\Bin\MSBuild.exe' | Select-Object -First 1
    }
}
if($engine){& $engine $project /t:Rebuild /p:Configuration=Release /nologo /v:minimal}
else{& dotnet msbuild $project /t:Rebuild /p:Configuration=Release /nologo /v:minimal}
if($LASTEXITCODE -ne 0){throw 'Visual Studio project build failed.'}

$app=Join-Path $root 'src\ClaudeProtection\bin\Release\ClaudeProtection.exe'
$installer=Join-Path $root 'setup'
$appSource=Join-Path $root 'src\ClaudeProtection'
$version=[Reflection.AssemblyName]::GetAssemblyName($app).Version
$short=$version.ToString(3)
$names=@('Uninstall.cmd','Setup.ps1','JabberRoutes.ps1','Register-Claude-QUIC-Rules.cmd','Test-Claude-UDP443.cmd',
    'Test-Claude-UDP443.ps1','v2rayN-Claude-Proxy-Rule.json')
Copy-Item -LiteralPath $app -Destination $payload -Force
foreach($file in $names){Copy-Item -LiteralPath (Join-Path $installer $file) -Destination $payload -Force}
Copy-Item -LiteralPath (Join-Path $root 'docs\README-fa.md') -Destination (Join-Path $payload 'README-fa.txt') -Force

$csc=Join-Path $env:SystemRoot 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
& $csc /nologo /target:library /warnaserror+ /codepage:65001 /r:System.Web.Extensions.dll "/out:$payload\SetupNative.dll" "$installer\SetupNative.cs" "$appSource\BrowserPolicyStore.cs"
if($LASTEXITCODE -ne 0){throw 'Installer support build failed.'}
$archive=Join-Path $out 'payload.zip'
$packageFiles=@($names+@('ClaudeProtection.exe','SetupNative.dll','README-fa.txt')|ForEach-Object {Join-Path $payload $_})
Compress-Archive -LiteralPath $packageFiles -DestinationPath $archive -Force
$exe=Join-Path $out "ClaudeProtection-Setup-$short.exe"
& $csc /nologo /target:exe /warnaserror+ /codepage:65001 /r:System.IO.Compression.dll /r:System.IO.Compression.FileSystem.dll "/win32icon:$appSource\Assets\ProtectionOff.ico" "/resource:$archive,Payload" "/out:$exe" "$installer\SetupBootstrap.cs"
if($LASTEXITCODE -ne 0){throw 'Standalone installer build failed.'}
if($Verify){
    & $exe --verify-payload
    if($LASTEXITCODE -ne 0){throw 'The installer could not read its embedded files.'}
    & powershell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $payload 'Test-Claude-UDP443.ps1') -SelfTest
    if($LASTEXITCODE -ne 0){throw 'The QUIC diagnostic parser failed its self-test.'}
}
Write-Host "Installer: $exe"
