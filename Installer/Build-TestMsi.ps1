param(
    [string]$AuthorizedUserSid,
    [string]$OutputDirectory,
    [switch]$Distribution,
    [string]$RuntimeVersion = '10.0.16'
)

# This script authors x64 MSI packages without installing them.
# It does not call msiexec or register/start a service.
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$distributionVersion = '1.0.4'
$distributionProductCode = '{ED1390B4-2220-4FA1-A96D-B1BA73C55BA8}'
if ($Distribution) {
    if ($AuthorizedUserSid) { throw 'Distribution accepts local interactive users; do not supply a personal SID.' }
    $sid = [Security.Principal.SecurityIdentifier]::new('S-1-5-4')
    if (!$OutputDirectory) { $OutputDirectory = Join-Path $root 'dist/release' }
} else {
    if (!$AuthorizedUserSid) { throw 'Specify AuthorizedUserSid for a personalized test package.' }
    $sid = [Security.Principal.SecurityIdentifier]::new($AuthorizedUserSid)
    $isLocalOrDomain = $sid.IsAccountSid() -and [uint32]($sid.Value.Split('-')[-1]) -ge 1000
    $isCloudAccount = $sid.Value -match '^S-1-12-1-(\d+-){3}\d+$'
    if ($sid.Value -ne $AuthorizedUserSid -or !($isLocalOrDomain -or $isCloudAccount)) {
        throw 'Provide the canonical SID of the intended standard Windows user.'
    }
    if (!$OutputDirectory) { $OutputDirectory = Join-Path $root 'dist/installer' }
}
$serviceSid = 'S-1-5-80-3749799093-652020150-267598019-2604110233-2036380277'
$stage = Join-Path $root ('.local/msi-' + [guid]::NewGuid().ToString('N'))
$appDir = Join-Path $stage 'app'
$serviceDir = Join-Path $stage 'service'
$stateDir = Join-Path $stage 'state'
$tables = Join-Path $stage 'tables'
New-Item -ItemType Directory -Force -Path $appDir,$serviceDir,$stateDir,$tables,$OutputDirectory | Out-Null

[string[]]$runtimeOptions = if ($Distribution) { @('-r','win-x64','--self-contained','true',"-p:RuntimeFrameworkVersion=$RuntimeVersion",'-p:SatelliteResourceLanguages=pt-BR',"-p:Version=$distributionVersion",'-p:DebugType=None','-p:DebugSymbols=false','-p:ContinuousIntegrationBuild=true') } else { @('--no-self-contained') }
dotnet publish (Join-Path $root 'App/FreeMemory.csproj') -c Release @runtimeOptions --artifacts-path (Join-Path $stage 'app-artifacts') -o $appDir --nologo -m:1 -p:NuGetAudit=false -p:UseSharedCompilation=false
if ($LASTEXITCODE -ne 0) { throw 'App publish failed.' }
dotnet publish (Join-Path $root 'Service/FreeMemory.CacheService.csproj') -c Release @runtimeOptions --artifacts-path (Join-Path $stage 'service-artifacts') -o $serviceDir --nologo -m:1 -p:NuGetAudit=false -p:UseSharedCompilation=false
if ($LASTEXITCODE -ne 0) { throw 'Service publish failed.' }
[IO.File]::WriteAllText((Join-Path $serviceDir 'authorized.sid'), $sid.Value, [Text.Encoding]::ASCII)
[IO.File]::WriteAllText((Join-Path $stateDir 'cooldown.txt'), '0', [Text.Encoding]::ASCII)

$packageName = if ($Distribution) { "FreeMemory-$distributionVersion-x64-candidato.msi" } else { 'FreeMemory-Test.msi' }
$msiPath = Join-Path $stage $packageName
$installer = New-Object -ComObject WindowsInstaller.Installer
$db = $installer.OpenDatabase($msiPath,3)

function Import-Table([string]$name, [string[]]$columns, [string[]]$types, [string[]]$keys, $rows) {
    $file = "$name.idt"
    $lines = [Collections.Generic.List[string]]::new()
    $lines.Add(($columns -join [char]9))
    $lines.Add(($types -join [char]9))
    $encoding = [Text.Encoding]::ASCII
    if ($Distribution) {
        $lines.Add(((@('1252',$name) + $keys) -join [char]9))
        $encoding = [Text.Encoding]::GetEncoding(1252)
    } else { $lines.Add(((@($name) + $keys) -join [char]9)) }
    foreach ($row in $rows) {
        if ($row.Count -ne $columns.Count) { throw "Incorrect column count in $name." }
        $lines.Add(($row -join [char]9))
    }
    [IO.File]::WriteAllLines((Join-Path $tables $file), $lines, $encoding)
    $db.Import($tables,$file)
}

function New-ComponentGuid([string]$key) {
    $sha = [Security.Cryptography.SHA256]::Create()
    try { $hash = $sha.ComputeHash([Text.Encoding]::UTF8.GetBytes("FreeMemory.Test.$key")) }
    finally { $sha.Dispose() }
    ([guid]::new([byte[]]$hash[0..15])).ToString('B').ToUpperInvariant()
}

$productName = if ($Distribution) { 'FreeMemory' } else { 'FreeMemory - isolated test' }
$productVersion = if ($Distribution) { $distributionVersion } else { '0.3.3' }
$productCode = if ($Distribution) { $distributionProductCode } else { '{8235F73B-C361-490F-9E66-3F4C8FA53E48}' }
$secureProperties = if ($Distribution) { 'OLDPRODUCTS;NEWERPRODUCTS;OSBUILD' } else { 'ENABLECACHE' }
$properties = @(
    ,@('ProductName',$productName)
    ,@('ProductVersion',$productVersion)
    ,@('Manufacturer','Nathan Sparapan')
    ,@('ProductLanguage','1046')
    ,@('ProductCode',$productCode)
    ,@('UpgradeCode','{248933E4-0A3C-4A86-B9FA-A479B27162A3}')
    ,@('ALLUSERS','1')
    ,@('INSTALLLEVEL','1')
    ,@('SecureCustomProperties',$secureProperties)
    ,@('ARPNOMODIFY','1')
    ,@('ARPCOMMENTS','Desenvolvido por Nathan Sparapan')
)
if ($Distribution) { $properties += ,@('DefaultUIFont','NormalFont'); $properties += ,@('MsiLogging','voicewarmupx'); $properties += ,@('ARPPRODUCTICON','FreeMemoryIcon.ico'); $properties += ,@('ARPNOREPAIR','1'); $properties += ,@('MsiHiddenProperties','FreeMemoryLaunchContext') }
Import-Table 'Property' @('Property','Value') @('s72','l0') @('Property') $properties

$directories = @(
    ,@('TARGETDIR','','SourceDir')
    ,@('ProgramFiles64Folder','TARGETDIR','.')
    ,@('InstallFolder','ProgramFiles64Folder','FreeMem|FreeMemory')
    ,@('ServiceDir','InstallFolder','Service')
    ,@('CommonAppDataFolder','TARGETDIR','.')
    ,@('StateDir','CommonAppDataFolder','FMCache|FreeMemoryCache')
)
if ($Distribution) { $directories += ,@('ProgramMenuFolder','TARGETDIR','.') }

$serviceLevel = if ($Distribution) { 1 } else { 0 }
$serviceDescription = if ($Distribution) { 'Limpeza manual autorizada para usuários interativos locais' } else { 'Componente restrito autorizado pelo administrador apenas para o SID selecionado' }
$features = @(
    ,@('Monitor','','FreeMemory','Monitor de memoria',1,1,'InstallFolder',24)
    ,@('CacheService','Monitor','Limpeza manual',$serviceDescription,2,$serviceLevel,'InstallFolder',8)
)
Import-Table 'Feature' @('Feature','Feature_Parent','Title','Description','Display','Level','Directory_','Attributes') @('s38','S38','L64','L255','I2','i2','S72','i2') @('Feature') $features
if (!$Distribution) { Import-Table 'Condition' @('Feature_','Level','Condition') @('s38','i2','S255') @('Feature_','Level') (,@('CacheService',1,'ENABLECACHE="1"')) }
$launchConditions = @(,@('VersionNT64','Windows x64 is required.'))
if ($Distribution) {
    $launchConditions = @(
        ,@('Installed OR (VersionNT64 AND OSBUILD >= 10240)','O FreeMemory requer Windows 10 ou Windows 11 de 64 bits.')
        ,@('ALLUSERS=1','A instalação precisa ser realizada para todo o computador.')
        ,@('NOT NEWERPRODUCTS','Já existe uma versão mais recente do FreeMemory instalada.')
    )
    $upgradeRows = @(
        ,@('{248933E4-0A3C-4A86-B9FA-A479B27162A3}','',$productVersion,'',0,'','OLDPRODUCTS')
        ,@('{248933E4-0A3C-4A86-B9FA-A479B27162A3}',$productVersion,'','',2,'','NEWERPRODUCTS')
    )
    Import-Table 'Upgrade' @('UpgradeCode','VersionMin','VersionMax','Language','Attributes','Remove','ActionProperty') @('s38','S20','S20','S255','i4','S255','s72') @('UpgradeCode','VersionMin','VersionMax','Language','Attributes') $upgradeRows
    # The two property-only actions discard caller-supplied product-code lists
    # before the execute sequence discovers related installed products itself.
    $clearUpgradeProperties = @(
        ,@('ClearOldProducts',51,'OLDPRODUCTS','[FreeMemoryEmpty]')
        ,@('ClearNewerProducts',51,'NEWERPRODUCTS','[FreeMemoryEmpty]')
        ,@('CaptureOriginalContext',65,'LaunchGuard','CaptureOriginalContext')
        ,@('LaunchInstalledMonitor',65,'LaunchGuard','LaunchInstalledMonitor')
    )
    Import-Table 'CustomAction' @('Action','Type','Source','Target') @('s72','i2','S72','S255') @('Action') $clearUpgradeProperties
    & (Join-Path $PSScriptRoot 'Build-LaunchGuard.ps1') -OutputDirectory $stage -RunTests
    $binaryTable = $db.OpenView('CREATE TABLE `Binary` (`Name` CHAR(72) NOT NULL, `Data` OBJECT NOT NULL PRIMARY KEY `Name`)')
    $binaryTable.Execute()
    $binaryTable.Close()
    $binaryView = $db.OpenView('INSERT INTO `Binary` (`Name`, `Data`) VALUES (?, ?)')
    $binaryRecord = $installer.CreateRecord(2)
    $binaryRecord.StringData(1) = 'LaunchGuard'
    $binaryRecord.SetStream(2,(Join-Path $stage 'LaunchGuard.dll'))
    $binaryView.Execute($binaryRecord)
    $binaryView.Close()
    # VersionNT reports 603 on Windows 10/11 for MSI compatibility. Read the
    # actual OS build from the 64-bit registry using a native MSI search.
    # AppSearch requires the Signature table even for a registry-only lookup.
    Import-Table 'Signature' @('Signature','FileName','MinVersion','MaxVersion','MinSize','MaxSize','MinDate','MaxDate','Languages') @('s72','l255','S20','S20','I4','I4','I4','I4','S255') @('Signature') @()
    Import-Table 'AppSearch' @('Property','Signature_') @('s72','s72') @('Property','Signature_') (,@('OSBUILD','WindowsBuildNumber'))
    Import-Table 'RegLocator' @('Signature_','Root','Key','Name','Type') @('s72','i2','s255','S255','I2') @('Signature_') (,@('WindowsBuildNumber',2,'SOFTWARE\Microsoft\Windows NT\CurrentVersion','CurrentBuildNumber',18))
}
Import-Table 'LaunchCondition' @('Condition','Description') @('s255','l255') @('Condition') $launchConditions

$fileRows = [Collections.Generic.List[object[]]]::new()
$components = [Collections.Generic.List[object[]]]::new()
$featureComponents = [Collections.Generic.List[object[]]]::new()
$ddf = [Collections.Generic.List[string]]::new()
$ddf.Add('.OPTION EXPLICIT')
$ddf.Add('.Set Cabinet=ON')
$ddf.Add('.Set Compress=ON')
$ddf.Add('.Set CompressionType=MSZIP')
$ddf.Add('.Set CabinetNameTemplate=payload.cab')
$ddf.Add(".Set DiskDirectory1=`"$stage`"")
$ddf.Add('.Set MaxDiskSize=0')
$index = 0
$serviceComponent = ''
$monitorComponent = ''
$stateComponent = ''
$stateFile = ''
$monitorFile = ''
$directoryIndex = 0
$groups = @(
    @{ Path=$appDir; Directory='InstallFolder'; Feature='Monitor' }
    @{ Path=$serviceDir; Directory='ServiceDir'; Feature='CacheService' }
    @{ Path=$stateDir; Directory='StateDir'; Feature='CacheService' }
)
foreach ($group in $groups) {
    $directoryMap = @{}
    $directoryMap[$group.Path] = $group.Directory
    foreach ($child in (Get-ChildItem -LiteralPath $group.Path -Directory -Recurse | Sort-Object { $_.FullName.Length })) {
        $directoryIndex++
        $directoryKey = 'D{0:D4}' -f $directoryIndex
        $parentKey = $directoryMap[$child.Parent.FullName]
        if (!$parentKey) { throw "Missing parent directory for $($child.FullName)." }
        $directoryMap[$child.FullName] = $directoryKey
        $directories += ,@($directoryKey,$parentKey,"$directoryKey|$($child.Name)")
    }
    foreach ($item in (Get-ChildItem -LiteralPath $group.Path -File -Recurse | Where-Object Extension -ne '.pdb' | Sort-Object FullName)) {
        $index++
        $fileKey = 'F{0:D4}' -f $index
        $component = 'C{0:D4}' -f $index
        $extension = $item.Extension.TrimStart('.').ToUpperInvariant()
        if ($extension.Length -gt 3) { $extension = $extension.Substring(0,3) }
        $shortName = $fileKey
        if ($extension) { $shortName += ".$extension" }
        $flags = 256
        if ($group.Directory -eq 'StateDir') { $flags += 128; $stateComponent = $component; $stateFile = $fileKey }
        if ($group.Directory -eq 'InstallFolder' -and $item.Name -eq 'FreeMemory.exe') { $monitorComponent = $component; $monitorFile = $fileKey }
        if ($group.Directory -eq 'ServiceDir' -and $item.Name -eq 'FreeMemory.CacheService.exe') { $serviceComponent = $component }
        $version = ''
        if ($Distribution -and $item.Extension -in @('.dll','.exe')) {
            $info = [Diagnostics.FileVersionInfo]::GetVersionInfo($item.FullName)
            if ($info.FileVersion) { $version = '{0}.{1}.{2}.{3}' -f $info.FileMajorPart,$info.FileMinorPart,$info.FileBuildPart,$info.FilePrivatePart }
        }
        $relativePath = $item.FullName.Substring($group.Path.Length).TrimStart('\').Replace('\','/')
        $targetDirectory = $directoryMap[$item.DirectoryName]
        if (!$targetDirectory) { throw "Missing target directory for $($item.FullName)." }
        $fileRows.Add(@($fileKey,$component,"$shortName|$($item.Name)",$item.Length,$version,'',16896,$index))
        $components.Add(@($component,(New-ComponentGuid "$($group.Directory)/$relativePath"),$targetDirectory,$flags,'',$fileKey))
        $featureComponents.Add(@($group.Feature,$component))
        $ddf.Add("`"$($item.FullName)`" $fileKey")
    }
}
if (!$serviceComponent -or !$monitorComponent -or !$stateComponent) { throw 'Expected executable or state file is missing.' }
Import-Table 'Directory' @('Directory','Directory_Parent','DefaultDir') @('s72','S72','l255') @('Directory') $directories
Import-Table 'Component' @('Component','ComponentId','Directory_','Attributes','Condition','KeyPath') @('s72','S38','s72','i2','S255','S72') @('Component') $components
Import-Table 'File' @('File','Component_','FileName','FileSize','Version','Language','Attributes','Sequence') @('s72','s72','l255','i4','S72','S20','I2','i2') @('File') $fileRows
Import-Table 'FeatureComponents' @('Feature_','Component_') @('s38','s72') @('Feature_','Component_') $featureComponents
Import-Table 'Media' @('DiskId','LastSequence','DiskPrompt','Cabinet','VolumeLabel','Source') @('i2','i2','L64','S255','S32','S72') @('DiskId') (,@(1,$index,'','#payload.cab','',''))

$folders = @(
    ,@('InstallFolder',$monitorComponent)
    ,@('ServiceDir',$serviceComponent)
    ,@('StateDir',$stateComponent)
)
Import-Table 'CreateFolder' @('Directory_','Component_') @('s72','s72') @('Directory_','Component_') $folders
Import-Table 'RemoveFile' @('FileKey','Component_','FileName','DirProperty','InstallMode') @('s72','s72','L255','s72','i2') @('FileKey') (,@('RemoveCooldown',$stateComponent,'cooldown.txt','StateDir',2))
if ($Distribution) {
    Import-Table 'Shortcut' @('Shortcut','Directory_','Name','Component_','Target','Arguments','Description','Hotkey','Icon_','IconIndex','ShowCmd','WkDir') @('s72','s72','l128','s72','s72','S255','L255','I2','S72','I2','I2','S72') @('Shortcut') (,@('FreeMemoryMenu','ProgramMenuFolder','FreeMemory',$monitorComponent,"[#$monitorFile]",'','Monitor de memória do Windows','','FreeMemoryIcon.ico',0,1,'InstallFolder'))
}
Import-Table 'ServiceInstall' @('ServiceInstall','Name','DisplayName','ServiceType','StartType','ErrorControl','LoadOrderGroup','Dependencies','StartName','Password','Arguments','Component_','Description') @('s72','s255','L255','i4','i4','i4','S255','S255','S255','S255','S255','s72','L255') @('ServiceInstall') (,@('InstallCacheService','FreeMemoryCache','FreeMemory - limpeza manual',16,3,32769,'','','NT AUTHORITY\LocalService','','',$serviceComponent,'Operacao fixa de limpeza de cache sob demanda'))
Import-Table 'ServiceControl' @('ServiceControl','Name','Event','Arguments','Wait','Component_') @('s72','s255','i2','S255','I2','s72') @('ServiceControl') (,@('ControlCache','FreeMemoryCache',162,'',1,$serviceComponent))
$serviceConfig = @(
    ,@('RestrictedSid','FreeMemoryCache',5,5,'3',$serviceComponent)
    ,@('RequiredPrivilege','FreeMemoryCache',5,6,'SeIncreaseQuotaPrivilege',$serviceComponent)
)
Import-Table 'MsiServiceConfig' @('MsiServiceConfig','Name','Event','ConfigType','Argument','Component_') @('s72','s255','i4','i4','S255','s72') @('MsiServiceConfig') $serviceConfig

$folderAcl = "O:BAD:P(A;OICI;FA;;;SY)(A;OICI;FA;;;BA)(A;OICI;0x1200A9;;;BU)(A;OICI;0x1200A9;;;$serviceSid)"
$stateAcl = "O:BAD:P(A;OICI;FA;;;SY)(A;OICI;FA;;;BA)(A;OICI;0x1200A9;;;$serviceSid)"
$stateFileAcl = "O:BAD:P(A;;FA;;;SY)(A;;FA;;;BA)(A;;0x12019F;;;$serviceSid)"
$serviceAcl = "D:P(A;;GA;;;SY)(A;;GA;;;BA)(A;;CCLCRP;;;$($sid.Value))"
$locks = @(
    ,@('ProtectApp','InstallFolder','CreateFolder',$folderAcl,'')
    ,@('ProtectService','ServiceDir','CreateFolder',$folderAcl,'')
    ,@('ProtectState','StateDir','CreateFolder',$stateAcl,'')
    ,@('ProtectCooldown',$stateFile,'File',$stateFileAcl,'')
    ,@('ProtectScm','InstallCacheService','ServiceInstall',$serviceAcl,'')
)
Import-Table 'MsiLockPermissionsEx' @('MsiLockPermissionsEx','LockObject','Table','SDDLText','Condition') @('s72','s72','s32','s0','S255') @('MsiLockPermissionsEx') $locks

$execute = @(
    ,@('LaunchConditions','',100)
    ,@('ValidateProductID','',700)
    ,@('CostInitialize','',800)
    ,@('FileCost','',900)
    ,@('CostFinalize','',1000)
    ,@('InstallValidate','',1400)
    ,@('InstallInitialize','',1500)
    ,@('ProcessComponents','',1600)
    ,@('UnpublishFeatures','',1800)
    ,@('StopServices','VersionNT',1900)
    ,@('DeleteServices','VersionNT',2000)
    ,@('RemoveFiles','',3500)
    ,@('RemoveFolders','',3600)
    ,@('CreateFolders','',3700)
    ,@('InstallFiles','',4000)
    ,@('InstallServices','VersionNT',5800)
    ,@('MsiConfigureServices','VersionNT',5850)
    ,@('RegisterUser','',6000)
    ,@('RegisterProduct','',6100)
    ,@('PublishFeatures','',6300)
    ,@('PublishProduct','',6400)
    ,@('InstallFinalize','',6600)
)
if ($Distribution) {
    $execute += ,@('ClearOldProducts','',40)
    $execute += ,@('ClearNewerProducts','',45)
    $execute += ,@('FindRelatedProducts','NOT Installed',50)
    $execute += ,@('AppSearch','',90)
    $execute += ,@('RemoveExistingProducts','OLDPRODUCTS',1520)
    $execute += ,@('RemoveShortcuts','',3200)
    $execute += ,@('CreateShortcuts','',4500)
}
Import-Table 'InstallExecuteSequence' @('Action','Condition','Sequence') @('s72','S255','I2') @('Action') $execute
if ($Distribution) {
    # Native MSI dialogs. Only the client-side launch guard is allowed to start
    # the monitor, after verifying the original non-elevated interactive logon.
    $launchCondition = 'UILevel=5 AND NOT Installed AND (NOT REMOVE OR REMOVE~="CacheService") AND &Monitor=3 AND NOT REINSTALL AND NOT RESUME AND NOT AFTERREBOOT'
    $dialogs = @(
        ,@('ReadyDialog',50,50,370,220,3,'Instalação do FreeMemory','Install','Install','Cancel')
        ,@('ProgressDialog',50,50,370,150,5,'FreeMemory','Cancel','','Cancel')
        ,@('CancelDialog',50,50,260,100,3,'Cancelar instalação','No','No','No')
        ,@('SuccessDialog',50,50,370,135,3,'FreeMemory','Done','Done','Done')
        ,@('FailureDialog',50,50,370,155,3,'FreeMemory','Close','Close','Close')
    )
    Import-Table 'Dialog' @('Dialog','HCentering','VCentering','Width','Height','Attributes','Title','Control_First','Control_Default','Control_Cancel') @('s72','i2','i2','i2','i2','I4','L128','s50','S50','S50') @('Dialog') $dialogs
    $styles = @(
        ,@('NormalFont','Segoe UI',9,'',0)
        ,@('TitleFont','Segoe UI',17,'',1)
        ,@('CaptionFont','Segoe UI',10,'',1)
    )
    Import-Table 'TextStyle' @('TextStyle','FaceName','Size','Color','StyleBits') @('s72','l32','i2','I4','I2') @('TextStyle') $styles
    $controls = @(
        ,@('ReadyDialog','Title','Text',18,14,334,29,3,'',"{\TitleFont}FreeMemory $productVersion",'','')
        ,@('ReadyDialog','Intro','Text',18,50,334,35,3,'','Monitor de memória para Windows. O instalador inclui os componentes .NET necessários.','','')
        ,@('ReadyDialog','Permission','Text',18,91,334,18,3,'','{\CaptionFont}Autorização da limpeza manual','','')
        ,@('ReadyDialog','PermissionText','Text',18,111,334,49,3,'','A instalação completa autoriza os usuários conectados localmente a usar Otimizar, com o serviço restrito e intervalo mínimo de 60 segundos.','','')
        ,@('ReadyDialog','Credit','Text',18,164,334,16,3,'','Desenvolvido por Nathan Sparapan','','')
        ,@('ReadyDialog','MonitorOnly','PushButton',18,184,116,23,8388611,'','Somente monitor','Install','')
        ,@('ReadyDialog','Install','PushButton',170,184,94,23,8388611,'','&Instalar','Cancel','')
        ,@('ReadyDialog','Cancel','PushButton',274,184,78,23,3,'','Cancelar','MonitorOnly','')
        ,@('ProgressDialog','Title','Text',18,14,334,28,3,'','{\TitleFont}Configurando FreeMemory','','')
        ,@('ProgressDialog','Status','Text',18,53,334,22,3,'','Aguarde enquanto o Windows prepara os componentes.','','')
        ,@('ProgressDialog','Progress','ProgressBar',18,82,334,12,1,'','','','')
        ,@('ProgressDialog','Cancel','PushButton',274,114,78,23,3,'','Cancelar','Cancel','')
        ,@('CancelDialog','Text','Text',15,12,230,31,3,'','Deseja cancelar a instalação?','','')
        ,@('CancelDialog','Yes','PushButton',92,61,70,22,3,'','Sim','No','')
        ,@('CancelDialog','No','PushButton',174,61,70,22,3,'','Não','Yes','')
        ,@('SuccessDialog','Title','Text',18,14,334,29,3,'','{\TitleFont}Operação concluída','','')
        ,@('SuccessDialog','Text','Text',18,51,334,45,3,'','Em uma instalação interativa, o FreeMemory abre na bandeja ao concluir, se a sessão do usuário puder ser confirmada. O atalho fica no menu Iniciar.','','')
        ,@('SuccessDialog','Done','PushButton',270,101,82,22,3,'','Concluir','Done','')
        ,@('FailureDialog','Title','Text',18,14,334,29,3,'','{\TitleFont}Instalação não concluída','','')
        ,@('FailureDialog','Text','Text',18,50,334,29,3,'','O Windows Installer não conseguiu concluir a operação.','','')
        ,@('FailureDialog','Log','Text',18,82,334,35,3,'','Log de diagnóstico: [MsiLogFileLocation]','','')
        ,@('FailureDialog','Close','PushButton',270,121,82,22,3,'','Fechar','Close','')
    )
    Import-Table 'Control' @('Dialog_','Control','Type','X','Y','Width','Height','Attributes','Property','Text','Control_Next','Help') @('s72','s50','s20','i2','i2','i2','i2','I4','S72','L0','S50','L50') @('Dialog_','Control') $controls
    $events = @(
        ,@('ReadyDialog','Install','EndDialog','Return','1',1)
        ,@('ReadyDialog','MonitorOnly','Remove','CacheService','1',1)
        ,@('ReadyDialog','MonitorOnly','EndDialog','Return','1',2)
        ,@('ReadyDialog','Cancel','EndDialog','Exit','1',1)
        ,@('ProgressDialog','Cancel','SpawnDialog','CancelDialog','1',1)
        ,@('CancelDialog','Yes','EndDialog','Exit','1',1)
        ,@('CancelDialog','No','EndDialog','Return','1',1)
        ,@('SuccessDialog','Done','DoAction','LaunchInstalledMonitor',"FreeMemoryLaunchContext AND $launchCondition",1)
        ,@('SuccessDialog','Done','EndDialog','Return','1',2)
        ,@('FailureDialog','Close','EndDialog','Return','1',1)
    )
    Import-Table 'ControlEvent' @('Dialog_','Control_','Event','Argument','Condition','Ordering') @('s72','s50','s50','s255','S255','I2') @('Dialog_','Control_','Event','Argument','Condition') $events
    Import-Table 'EventMapping' @('Dialog_','Control_','Event','Attribute') @('s72','s50','s50','s50') @('Dialog_','Control_','Event') (,@('ProgressDialog','Progress','SetProgress','Progress'))
    $ui = @(
        ,@('AppSearch','',90)
        ,@('LaunchConditions','',100)
        ,@('ValidateProductID','',700)
        ,@('CostInitialize','',800)
        ,@('FileCost','',900)
        ,@('CostFinalize','',1000)
        ,@('ReadyDialog','NOT Installed',1250)
        ,@('CaptureOriginalContext',$launchCondition,1260)
        ,@('ProgressDialog','',1270)
        ,@('ExecuteAction','',1300)
        ,@('SuccessDialog','',-1)
        ,@('FailureDialog','',-3)
    )
    Import-Table 'InstallUISequence' @('Action','Condition','Sequence') @('s72','S255','I2') @('Action') $ui

    $iconTable = $db.OpenView('CREATE TABLE `Icon` (`Name` CHAR(72) NOT NULL, `Data` OBJECT NOT NULL PRIMARY KEY `Name`)')
    $iconTable.Execute()
    $iconTable.Close()
    $iconView = $db.OpenView('INSERT INTO `Icon` (`Name`, `Data`) VALUES (?, ?)')
    $iconRecord = $installer.CreateRecord(2)
    $iconRecord.StringData(1) = 'FreeMemoryIcon.ico'
    $iconRecord.SetStream(2,(Join-Path $root 'App/Assets/FreeMemory.ico'))
    $iconView.Execute($iconRecord)
    $iconView.Close()
}

$ddfPath = Join-Path $stage 'payload.ddf'
[IO.File]::WriteAllLines($ddfPath,$ddf,[Text.Encoding]::ASCII)
Push-Location $stage
try { & makecab.exe /F $ddfPath | Out-Null; if ($LASTEXITCODE -ne 0) { throw 'Cabinet authoring failed.' } }
finally { Pop-Location }
$cab = Join-Path $stage 'payload.cab'
if (!(Test-Path -LiteralPath $cab)) { throw 'Cabinet not found.' }
$view = $db.OpenView('INSERT INTO `_Streams` (`Name`, `Data`) VALUES (?, ?)')
$record = $installer.CreateRecord(2)
$record.StringData(1) = 'payload.cab'
$record.SetStream(2,$cab)
$view.Execute($record)
$view.Close()

$summary = $db.SummaryInformation(20)
$summary.Property(1) = 1252
$summary.Property(2) = 'Installation Database'
$summary.Property(3) = if ($Distribution) { "FreeMemory $productVersion - instalação x64" } else { 'FreeMemory isolated test package' }
$summary.Property(4) = 'Nathan Sparapan'
$summary.Property(7) = 'x64;1046'
$summary.Property(9) = ([guid]::NewGuid()).ToString('B').ToUpperInvariant()
$summary.Property(14) = 500
$summary.Property(15) = 2
$summary.Property(18) = 'FreeMemory offline MSI authoring'
$summary.Persist()
$db.Commit()
[Runtime.InteropServices.Marshal]::FinalReleaseComObject($summary) | Out-Null
[Runtime.InteropServices.Marshal]::FinalReleaseComObject($record) | Out-Null
[Runtime.InteropServices.Marshal]::FinalReleaseComObject($view) | Out-Null
[Runtime.InteropServices.Marshal]::FinalReleaseComObject($db) | Out-Null

$target = Join-Path $OutputDirectory $packageName
Copy-Item -LiteralPath $msiPath -Destination $target -Force
Get-FileHash -Algorithm SHA256 -LiteralPath $target
if ($Distribution) {
    Write-Output 'MSI de distribuição x64 sem assinatura digital, com runtime incluído. Limpeza manual autorizada para usuários interativos locais.'
} else {
    Write-Output "Unsigned TEST MSI only. Selected user SID: $($sid.Value). Service is optional (ENABLECACHE=1)."
}

