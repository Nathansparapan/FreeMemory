param([Parameter(Mandatory=$true)][string]$InstallerPath,
      [string]$AuthorizedUserSid,
      [switch]$Distribution)
$ErrorActionPreference = 'Stop'
if ($Distribution) { $AuthorizedUserSid = 'S-1-5-4' }
if (!$AuthorizedUserSid) { throw 'Provide AuthorizedUserSid for a personalized test package, or use -Distribution.' }
$path = (Resolve-Path -LiteralPath $InstallerPath).Path
$installer = New-Object -ComObject WindowsInstaller.Installer
$db = $installer.OpenDatabase($path,0)
function Row([string]$sql,[int]$count=1) {
    $view = $db.OpenView($sql)
    $view.Execute() | Out-Null
    $record = $view.Fetch()
    if (!$record) { throw "Missing data: $sql" }
    $values = for ($i=1; $i -le $count; $i++) { $record.StringData($i) }
    $view.Close() | Out-Null
    [pscustomobject]@{ Values = @($values) }
}
function Assert-True($condition,[string]$message) {
    if (!$condition) { throw $message }
    Write-Output "OK: $message"
}
$summary = $db.SummaryInformation(0)
Assert-True ($summary.Property(7) -eq 'x64;1046' -and $summary.Property(14) -eq 500) 'MSI x64, Windows Installer 5'
$service = Row 'SELECT `Name`,`ServiceType`,`StartType`,`StartName`,`Arguments` FROM `ServiceInstall`' 5
Assert-True ($service.Values[0] -eq 'FreeMemoryCache' -and $service.Values[1] -eq 16 -and
    $service.Values[2] -eq 3 -and $service.Values[3] -eq 'NT AUTHORITY\LocalService' -and
    !$service.Values[4]) 'Servico proprio LocalService, demanda, sem argumentos'
$sid = Row 'SELECT `Argument` FROM `MsiServiceConfig` WHERE `ConfigType`=5'
$privilege = Row 'SELECT `Argument` FROM `MsiServiceConfig` WHERE `ConfigType`=6'
Assert-True ($sid.Values[0] -eq '3' -and $privilege.Values[0] -eq 'SeIncreaseQuotaPrivilege') 'SID restrito e lista de privilegios minima'
$optional = Row 'SELECT `Level` FROM `Feature` WHERE `Feature`=''CacheService'''
if ($Distribution) {
    Assert-True ($optional.Values[0] -eq 1) 'Componente de limpeza selecionado na instalacao completa'
    $product = Row 'SELECT `Value` FROM `Property` WHERE `Property`=''ProductVersion'''
    $allUsers = Row 'SELECT `Value` FROM `Property` WHERE `Property`=''ALLUSERS'''
    Assert-True ($product.Values[0] -eq '1.0.0' -and $allUsers.Values[0] -eq '1') 'Versao final e instalacao por computador'
    $install = Row 'SELECT `Attributes` FROM `Control` WHERE `Dialog_`=''ReadyDialog'' AND `Control`=''Install'''
    Assert-True (([int]$install.Values[0] -band 8388608) -ne 0) 'Botao de instalacao com escudo UAC'
    $menu = Row 'SELECT `Directory_`,`Target` FROM `Shortcut`' 2
    Assert-True ($menu.Values[0] -eq 'ProgramMenuFolder' -and $menu.Values[1] -match '^\[#F\d+\]$') 'Atalho direto no menu Iniciar'
    $old = Row 'SELECT `VersionMax`,`Attributes` FROM `Upgrade` WHERE `ActionProperty`=''OLDPRODUCTS''' 2
    Assert-True ($old.Values[0] -eq '1.0.0' -and $old.Values[1] -eq 0) 'Atualizacao de versoes anteriores sem substituir versao igual ou superior'
} else {
    $condition = Row 'SELECT `Condition` FROM `Condition` WHERE `Feature_`=''CacheService'''
    Assert-True ($optional.Values[0] -eq 0 -and $condition.Values[0] -eq 'ENABLECACHE="1"') 'Componente opcional requer opt-in'
}
$acl = Row 'SELECT `SDDLText` FROM `MsiLockPermissionsEx` WHERE `MsiLockPermissionsEx`=''ProtectScm'''
$descriptor = [Security.AccessControl.RawSecurityDescriptor]::new($acl.Values[0])
$ace = @($descriptor.DiscretionaryAcl | Where-Object { $_.SecurityIdentifier.Value -eq $AuthorizedUserSid })
Assert-True ($ace.Count -eq 1 -and $ace[0].AccessMask -eq 21 -and $descriptor.DiscretionaryAcl.Count -eq 3) 'SCM: SID exato recebe apenas consulta e inicio'
foreach ($name in @('ProtectApp','ProtectService','ProtectState','ProtectCooldown')) {
    $record = Row ('SELECT `SDDLText` FROM `MsiLockPermissionsEx` WHERE `MsiLockPermissionsEx`=''{0}''' -f $name)
    $security = [Security.AccessControl.RawSecurityDescriptor]::new($record.Values[0])
    Assert-True ($security.ControlFlags.HasFlag([Security.AccessControl.ControlFlags]::DiscretionaryAclProtected)) "$name DACL protegida"
}
$stateRule = @($security.DiscretionaryAcl | Where-Object {
    $_.SecurityIdentifier.Value -eq 'S-1-5-80-3749799093-652020150-267598019-2604110233-2036380277'
})
Assert-True ($stateRule.Count -eq 1 -and $stateRule[0].AccessMask -eq 0x12019F) 'SID do servico pode ler e gravar apenas o estado sem excluir ou modificar ACL'
$control = Row 'SELECT `Event` FROM `ServiceControl`'
Assert-True (($control.Values[0] -band 160) -eq 160 -and ($control.Values[0] -band 1) -eq 0) 'Desinstalacao para e exclui servico; instalacao sem inicio'
$remove = Row 'SELECT `FileName`,`InstallMode` FROM `RemoveFile`' 2
Assert-True ($remove.Values[0] -eq 'cooldown.txt' -and $remove.Values[1] -eq 2) 'Estado de intervalo removido na desinstalacao'
$view = $db.OpenView('SELECT `Action` FROM `InstallExecuteSequence`')
$view.Execute()
$actions = @()
while ($record = $view.Fetch()) { $actions += $record.StringData(1) }
$view.Close()
Assert-True ($actions -contains 'MsiConfigureServices' -and $actions -contains 'DeleteServices' -and
    $actions -notcontains 'StartServices') 'Sequencia MSI configura e remove sem iniciar'
$initialize = (Row 'SELECT `Sequence` FROM `InstallExecuteSequence` WHERE `Action`=''InstallInitialize''').Values[0]
$finalize = (Row 'SELECT `Sequence` FROM `InstallExecuteSequence` WHERE `Action`=''InstallFinalize''').Values[0]
$fileAction = (Row 'SELECT `Sequence` FROM `InstallExecuteSequence` WHERE `Action`=''InstallFiles''').Values[0]
Assert-True ([int]$initialize -lt [int]$fileAction -and [int]$fileAction -lt [int]$finalize) 'Acoes de instalacao dentro da transacao'
if ($Distribution) {
    $removeOld = (Row 'SELECT `Sequence` FROM `InstallExecuteSequence` WHERE `Action`=''RemoveExistingProducts''').Values[0]
    $componentsAction = (Row 'SELECT `Sequence` FROM `InstallExecuteSequence` WHERE `Action`=''ProcessComponents''').Values[0]
    Assert-True ([int]$initialize -lt [int]$removeOld -and [int]$removeOld -lt [int]$componentsAction) 'Substituicao da versao anterior no inicio da transacao'
    $view = $db.OpenView('SELECT `Type` FROM `CustomAction`')
    $view.Execute()
    $types = @()
    while ($record = $view.Fetch()) { $types += $record.IntegerData(1) }
    $view.Close()
    Assert-True ($types.Count -eq 2 -and @($types | Where-Object {$_ -ne 51}).Count -eq 0) 'Somente acoes de propriedade fixas; nenhuma execucao de comando'
}
$view = $db.OpenView('SELECT `Name`,`Data` FROM `_Streams` WHERE `Name`=''payload.cab''')
$view.Execute()
$cab = $view.Fetch()
Assert-True ($cab -and $cab.StringData(1) -eq 'payload.cab') 'Cabinet interno'
Assert-True ($cab.DataSize(2) -gt 0) 'Cabinet possui dados'
$view.Close()
$view = $db.OpenView('SELECT `FileName` FROM `File`')
$view.Execute()
$files = @()
while ($record = $view.Fetch()) { $files += $record.StringData(1) }
$view.Close()
Assert-True (($files -match '\|FreeMemory.exe$').Count -eq 1 -and
    ($files -match '\|FreeMemory.CacheService.exe$').Count -eq 1 -and
    ($files -match '\|authorized.sid$').Count -eq 1) 'Aplicativo, servico e SID no payload'
if ($Distribution) {
    Assert-True (($files -match '\|hostfxr.dll$').Count -eq 2 -and ($files -match '\|coreclr.dll$').Count -eq 2 -and
        ($files -match '\|PresentationFramework.dll$').Count -eq 1) 'Runtime .NET e WPF incluidos no pacote'
}
Write-Output "OK: leitura offline de $($files.Count) arquivos do MSI. Nenhuma instalacao executada."




