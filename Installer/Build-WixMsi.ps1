param([string]$OutputDirectory, [string]$RuntimeVersion = '10.0.16', [string]$WixPath)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
if (!$OutputDirectory) { $OutputDirectory = Join-Path $root 'dist/qa' }
if (!$WixPath) { $WixPath = Join-Path $root '.local/wix/wix.exe' }
$dotnet = 'dotnet'
$localSdk = Join-Path $root '.local/dotnet'
if (Test-Path -LiteralPath (Join-Path $localSdk 'dotnet.exe')) {
    $dotnet = Join-Path $localSdk 'dotnet.exe'
    $env:DOTNET_ROOT = $localSdk
    $env:DOTNET_CLI_HOME = Join-Path $root '.local'
    $env:NUGET_PACKAGES = Join-Path $root '.local/nuget'
}
if (!(Test-Path -LiteralPath $WixPath)) { throw 'Install WiX 6.0.2 and WixToolset.UI.wixext 6.0.2 locally first.' }
$stage = Join-Path $root ('.local/wix-1.0.7-' + [guid]::NewGuid().ToString('N'))
$app = Join-Path $stage 'app'; $service = Join-Path $stage 'service'; $state = Join-Path $stage 'state'
New-Item -ItemType Directory -Force -Path $app,$service,$state,$OutputDirectory | Out-Null
$options = @('-c','Release','-r','win-x64','--self-contained','true',"-p:RuntimeFrameworkVersion=$RuntimeVersion",'-p:SatelliteResourceLanguages=pt-BR','-p:Version=1.0.7','-p:DebugType=None','-p:DebugSymbols=false','-p:ContinuousIntegrationBuild=true','-p:NuGetAudit=false','-p:UseSharedCompilation=false','--nologo','-m:1')
& $dotnet publish (Join-Path $root 'App/FreeMemory.csproj') @options --artifacts-path (Join-Path $stage 'app-artifacts') -o $app
if ($LASTEXITCODE) { throw 'App publish failed' }
& $dotnet publish (Join-Path $root 'Service/FreeMemory.CacheService.csproj') @options --artifacts-path (Join-Path $stage 'service-artifacts') -o $service
if ($LASTEXITCODE) { throw 'Service publish failed' }
[IO.File]::WriteAllText((Join-Path $service 'authorized.sid'),'S-1-5-4',[Text.Encoding]::ASCII)
[IO.File]::WriteAllText((Join-Path $state 'cooldown.txt'),'0',[Text.Encoding]::ASCII)

# Harvest one file per component with the exact deterministic GUID from the former MSI.
# The generated XML is ordinary WiX source, not a hand-authored MSI database.
$ns = 'http://wixtoolset.org/schemas/v4/wxs'
$xml = [xml]"<Wix xmlns='$ns'><Fragment /></Wix>"
$fragment = $xml.DocumentElement.FirstChild
function Add-Node($parent,[string]$name,[hashtable]$attributes) {
    $node = $xml.CreateElement($name,$ns)
    foreach ($key in $attributes.Keys) { $node.SetAttribute($key,[string]$attributes[$key]) }
    $parent.AppendChild($node) | Out-Null
    return ,$node
}
function Component-Guid([string]$key) {
    $digest = [Security.Cryptography.SHA256]::HashData([Text.Encoding]::UTF8.GetBytes("FreeMemory.Test.$key"))
    ([guid]::new([byte[]]$digest[0..15])).ToString('B').ToUpperInvariant()
}
$serviceSid = 'S-1-5-80-3749799093-652020150-267598019-2604110233-2036380277'
$folderAcl = "O:BAD:P(A;OICI;FA;;;SY)(A;OICI;FA;;;BA)(A;OICI;0x1200A9;;;BU)(A;OICI;0x1200A9;;;$serviceSid)"
$stateAcl = "O:BAD:P(A;OICI;FA;;;SY)(A;OICI;FA;;;BA)(A;OICI;0x1200A9;;;$serviceSid)"
$stateFileAcl = "O:BAD:P(A;;FA;;;SY)(A;;FA;;;BA)(A;;0x12019F;;;$serviceSid)"
$serviceAcl = 'D:P(A;;GA;;;SY)(A;;GA;;;BA)(A;;CCLCRP;;;S-1-5-4)'
$index = 0; $dirIndex = 0
foreach ($group in @(@{Root=$app;Dir='InstallFolder';Id='MonitorFiles'},@{Root=$service;Dir='ServiceDir';Id='ServiceFiles'},@{Root=$state;Dir='StateDir';Id='StateFiles'})) {
    $directoryRoot = Add-Node $fragment 'DirectoryRef' @{Id=$group.Dir}
    $directoryMap = @{}; $directoryMap[$group.Root] = @{Id=$group.Dir;Node=$directoryRoot}
    foreach ($dir in (Get-ChildItem -LiteralPath $group.Root -Directory -Recurse | Sort-Object {$_.FullName.Length})) {
        $dirIndex++; $id = 'PayloadDir' + $dirIndex
        $node = Add-Node $directoryMap[$dir.Parent.FullName].Node 'Directory' @{Id=$id;Name=$dir.Name}
        $directoryMap[$dir.FullName] = @{Id=$id;Node=$node}
    }
    $componentGroup = Add-Node $fragment 'ComponentGroup' @{Id=$group.Id}
    foreach ($file in (Get-ChildItem -LiteralPath $group.Root -File -Recurse | Where-Object Extension -ne '.pdb' | Sort-Object FullName)) {
        $index++; $relative = $file.FullName.Substring($group.Root.Length).TrimStart('\').Replace('\','/')
        $attrs = @{Id=('PayloadComponent'+$index);Guid=(Component-Guid "$($group.Dir)/$relative");Directory=$directoryMap[$file.DirectoryName].Id;Bitness='always64'}
        if ($group.Dir -eq 'StateDir') { $attrs.NeverOverwrite='yes' }
        $component = Add-Node $componentGroup 'Component' $attrs
        $fileNode = Add-Node $component 'File' @{Id=('PayloadFile'+$index);Source=$file.FullName;KeyPath='yes'}
        if ($group.Dir -eq 'InstallFolder' -and $file.Name -eq 'FreeMemory.exe') {
            $folder = Add-Node $component 'CreateFolder' @{}
            Add-Node $folder 'PermissionEx' @{Id='ProtectApp';Sddl=$folderAcl} | Out-Null
            Add-Node $fileNode 'Shortcut' @{Id='FreeMemoryMenu';Directory='ProgramMenuFolder';Name='FreeMemory';Advertise='yes';Icon='FreeMemoryIcon.ico';WorkingDirectory='InstallFolder'} | Out-Null
        }
        if ($group.Dir -eq 'ServiceDir' -and $file.Name -eq 'FreeMemory.CacheService.exe') {
            $folder = Add-Node $component 'CreateFolder' @{}
            Add-Node $folder 'PermissionEx' @{Id='ProtectService';Sddl=$folderAcl} | Out-Null
            $install = Add-Node $component 'ServiceInstall' @{Id='InstallCacheService';Name='FreeMemoryCache';DisplayName='FreeMemory - limpeza manual';Type='ownProcess';Start='demand';ErrorControl='normal';Vital='yes';Account='NT AUTHORITY\LocalService';Description='Operacao fixa de limpeza de cache sob demanda'}
            Add-Node $install 'PermissionEx' @{Id='ProtectScm';Sddl=$serviceAcl} | Out-Null
            $config = Add-Node $install 'ServiceConfig' @{Id='RestrictedSid';ServiceSid='restricted';OnInstall='yes';OnReinstall='yes'}
            Add-Node $config 'RequiredPrivilege' @{Name='SeIncreaseQuotaPrivilege'} | Out-Null
            Add-Node $component 'ServiceControl' @{Id='ControlCache';Name='FreeMemoryCache';Stop='both';Remove='uninstall';Wait='yes'} | Out-Null
        }
        if ($group.Dir -eq 'StateDir') {
            $folder = Add-Node $component 'CreateFolder' @{}
            Add-Node $folder 'PermissionEx' @{Id='ProtectState';Sddl=$stateAcl} | Out-Null
            Add-Node $fileNode 'PermissionEx' @{Id='ProtectCooldown';Sddl=$stateFileAcl} | Out-Null
            Add-Node $component 'RemoveFile' @{Id='RemoveCooldown';Name='cooldown.txt';On='uninstall'} | Out-Null
        }
    }
}
$harvest = Join-Path $stage 'Payload.wxs'; $xml.Save($harvest)
$output = Join-Path $OutputDirectory 'FreeMemory-1.0.7-wix-QA-x64.msi'
& $WixPath build (Join-Path $PSScriptRoot 'Wix/FreeMemory.wxs') $harvest -arch x64 -culture pt-BR -ext WixToolset.UI.wixext -d "IconPath=$(Join-Path $root 'App/Assets/FreeMemory.ico')" -d "InformationPath=$(Join-Path $PSScriptRoot 'Wix/Information.rtf')" -out $output
if ($LASTEXITCODE) { throw 'WiX build failed' }
Get-FileHash -LiteralPath $output -Algorithm SHA256
