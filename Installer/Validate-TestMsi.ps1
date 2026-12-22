param([Parameter(Mandatory=$true)][string]$InstallerPath,
      [string]$AuthorizedUserSid,
      [switch]$Distribution,
      [switch]$CheckSelection,
      [switch]$CheckPayload,
      [string]$ExpectedVersion = '1.0.4')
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
$service = Row 'SELECT `Name`,`ServiceType`,`StartType`,`StartName`,`Arguments`,`Password` FROM `ServiceInstall`' 6
Assert-True ($service.Values[0] -eq 'FreeMemoryCache' -and $service.Values[1] -eq 16 -and
    $service.Values[2] -eq 3 -and $service.Values[3] -eq 'NT AUTHORITY\LocalService' -and
    !$service.Values[4] -and !$service.Values[5]) 'Servico proprio LocalService, demanda, sem argumentos ou senha'
$sid = Row 'SELECT `Argument` FROM `MsiServiceConfig` WHERE `ConfigType`=5'
$privilege = Row 'SELECT `Argument` FROM `MsiServiceConfig` WHERE `ConfigType`=6'
Assert-True ($sid.Values[0] -eq '3' -and $privilege.Values[0] -eq 'SeIncreaseQuotaPrivilege') 'SID restrito e lista de privilegios minima'
$optional = Row 'SELECT `Level` FROM `Feature` WHERE `Feature`=''CacheService'''
if ($Distribution) {
    Assert-True ($optional.Values[0] -eq 1) 'Componente de limpeza selecionado na instalacao completa'
    $product = Row 'SELECT `Value` FROM `Property` WHERE `Property`=''ProductVersion'''
    $allUsers = Row 'SELECT `Value` FROM `Property` WHERE `Property`=''ALLUSERS'''
    Assert-True ($product.Values[0] -eq $ExpectedVersion -and $allUsers.Values[0] -eq '1') 'Versao do candidato e instalacao por computador'
    if ($ExpectedVersion -eq '1.0.1') {
        $productCode = Row 'SELECT `Value` FROM `Property` WHERE `Property`=''ProductCode'''
        Assert-True ($productCode.Values[0] -eq '{DDBCE8BA-19EB-47E5-882C-917F03B5F44C}') 'Identidade MSI nova e distinta da versao 1.0.0'
    }
    if ($ExpectedVersion -eq '1.0.2') {
        $productCode = Row 'SELECT `Value` FROM `Property` WHERE `Property`=''ProductCode'''
        Assert-True ($productCode.Values[0] -eq '{D452D719-7050-466C-B6B2-9F20E1850CC9}') 'Identidade MSI nova e distinta da versao 1.0.1'
    }
    if ($ExpectedVersion -in @('1.0.3','1.0.4')) {
        $productCode = Row 'SELECT `Value` FROM `Property` WHERE `Property`=''ProductCode'''
        $expectedCode = if ($ExpectedVersion -eq '1.0.4') { '{ED1390B4-2220-4FA1-A96D-B1BA73C55BA8}' } else { '{67B86F88-E5EA-4DC6-A7C0-478350830B02}' }
        Assert-True ($productCode.Values[0] -eq $expectedCode) 'Identidade MSI distinta das versoes anteriores'
        $capture = Row 'SELECT `Type`,`Source`,`Target` FROM `CustomAction` WHERE `Action`=''CaptureOriginalContext''' 3
        $launch = Row 'SELECT `Type`,`Source`,`Target` FROM `CustomAction` WHERE `Action`=''LaunchInstalledMonitor''' 3
        Assert-True ($capture.Values[0] -eq 65 -and $capture.Values[1] -eq 'LaunchGuard' -and $capture.Values[2] -eq 'CaptureOriginalContext' -and
            $launch.Values[0] -eq 65 -and $launch.Values[1] -eq 'LaunchGuard' -and $launch.Values[2] -eq 'LaunchInstalledMonitor') 'Verificador nativo imediato, sincronizado, opcional e sem flag de elevacao'
        $ready = Row 'SELECT `Sequence` FROM `InstallUISequence` WHERE `Action`=''ReadyDialog'''
        $captureSequence = Row 'SELECT `Sequence`,`Condition` FROM `InstallUISequence` WHERE `Action`=''CaptureOriginalContext''' 2
        $execute = Row 'SELECT `Sequence` FROM `InstallUISequence` WHERE `Action`=''ExecuteAction'''
        $success = Row 'SELECT `Sequence` FROM `InstallUISequence` WHERE `Action`=''SuccessDialog'''
        $condition = if ($ExpectedVersion -eq '1.0.4') { 'UILevel=5 AND NOT Installed AND (NOT REMOVE OR REMOVE~="CacheService") AND &Monitor=3 AND NOT REINSTALL AND NOT RESUME AND NOT AFTERREBOOT' }
            else { 'UILevel=5 AND NOT Installed AND NOT REMOVE AND NOT REINSTALL AND NOT RESUME AND NOT AFTERREBOOT' }
        Assert-True ([int]$ready.Values[0] -lt [int]$captureSequence.Values[0] -and [int]$captureSequence.Values[0] -lt [int]$execute.Values[0] -and $captureSequence.Values[1] -eq $condition -and $success.Values[0] -eq -1) 'Captura original antes da execucao administrativa e dialogo de sucesso exclusivo'
        $event = Row 'SELECT `Condition`,`Ordering` FROM `ControlEvent` WHERE `Dialog_`=''SuccessDialog'' AND `Control_`=''Done'' AND `Event`=''DoAction'' AND `Argument`=''LaunchInstalledMonitor''' 2
        $end = Row 'SELECT `Ordering` FROM `ControlEvent` WHERE `Dialog_`=''SuccessDialog'' AND `Control_`=''Done'' AND `Event`=''EndDialog'''
        Assert-True ($event.Values[0] -eq "FreeMemoryLaunchContext AND $condition" -and [int]$event.Values[1] -lt [int]$end.Values[0]) 'Concluir inicia somente em sucesso interativo com contexto original; depois fecha dialogo'
        $hidden = Row 'SELECT `Value` FROM `Property` WHERE `Property`=''MsiHiddenProperties'''
        Assert-True ($hidden.Values[0] -eq 'FreeMemoryLaunchContext') 'Contexto original de usuario oculto no log MSI'
        $guardView = $db.OpenView('SELECT `Data` FROM `Binary` WHERE `Name`=''LaunchGuard''')
        $guardView.Execute() | Out-Null
        $guard = $guardView.Fetch()
        Assert-True ($guard -and $guard.DataSize(1) -gt 0) 'DLL de verificacao presente no MSI'
        $guardSize = $guard.DataSize(1)
        $guardBytes = [Text.Encoding]::GetEncoding(28591).GetBytes($guard.ReadStream(1,$guardSize,1))
        $guardView.Close() | Out-Null
        $peOffset = [BitConverter]::ToInt32($guardBytes,60)
        $guardText = [Text.Encoding]::GetEncoding(28591).GetString($guardBytes)
        Assert-True ($guardBytes.Length -eq $guardSize -and [BitConverter]::ToUInt32($guardBytes,$peOffset) -eq 0x4550 -and [BitConverter]::ToUInt16($guardBytes,$peOffset+4) -eq 0x8664 -and
            $guardText.Contains('CaptureOriginalContext') -and $guardText.Contains('LaunchInstalledMonitor')) 'DLL x64 possui as duas entradas de verificacao de contexto'
    }
    $buildSearch = Row 'SELECT `Root`,`Key`,`Name`,`Type` FROM `RegLocator` WHERE `Signature_`=''WindowsBuildNumber''' 4
    $buildProperty = Row 'SELECT `Signature_` FROM `AppSearch` WHERE `Property`=''OSBUILD'''
    $signatureTable = Row 'SELECT `Name` FROM `_Tables` WHERE `Name`=''Signature'''
    Assert-True ($signatureTable.Values[0] -eq 'Signature') 'Tabela obrigatoria para AppSearch'
    $buildCondition = Row 'SELECT `Condition` FROM `LaunchCondition` WHERE `Condition`=''Installed OR (VersionNT64 AND OSBUILD >= 10240)'''
    Assert-True ($buildSearch.Values[0] -eq 2 -and $buildSearch.Values[1] -eq 'SOFTWARE\Microsoft\Windows NT\CurrentVersion' -and $buildSearch.Values[2] -eq 'CurrentBuildNumber' -and $buildSearch.Values[3] -eq 18 -and $buildProperty.Values[0] -eq 'WindowsBuildNumber' -and $buildCondition.Values[0] -eq 'Installed OR (VersionNT64 AND OSBUILD >= 10240)') 'Compatibilidade detectada pelo build real do Windows'
    foreach ($sequenceTable in @('InstallUISequence','InstallExecuteSequence')) {
        $searchSequence = Row ('SELECT `Sequence` FROM `{0}` WHERE `Action`=''AppSearch''' -f $sequenceTable)
        $conditionSequence = Row ('SELECT `Sequence` FROM `{0}` WHERE `Action`=''LaunchConditions''' -f $sequenceTable)
        Assert-True ([int]$searchSequence.Values[0] -lt [int]$conditionSequence.Values[0]) "Pesquisa do build antes da condicao em $sequenceTable"
    }
    $install = Row 'SELECT `Attributes` FROM `Control` WHERE `Dialog_`=''ReadyDialog'' AND `Control`=''Install'''
    Assert-True (([int]$install.Values[0] -band 8388608) -ne 0) 'Botao de instalacao com escudo UAC'
    $monitorOnly = Row 'SELECT `Argument`,`Ordering` FROM `ControlEvent` WHERE `Dialog_`=''ReadyDialog'' AND `Control_`=''MonitorOnly'' AND `Event`=''Remove''' 2
    $monitorOnlyEnd = Row 'SELECT `Ordering` FROM `ControlEvent` WHERE `Dialog_`=''ReadyDialog'' AND `Control_`=''MonitorOnly'' AND `Event`=''EndDialog'''
    Assert-True ($monitorOnly.Values[0] -eq 'CacheService' -and [int]$monitorOnly.Values[1] -lt [int]$monitorOnlyEnd.Values[0]) 'Somente monitor desmarca o servico antes de continuar'
    $menu = Row 'SELECT `Directory_`,`Target` FROM `Shortcut`' 2
    Assert-True ($menu.Values[0] -eq 'ProgramMenuFolder' -and $menu.Values[1] -match '^\[#F\d+\]$') 'Atalho direto no menu Iniciar'
    $old = Row 'SELECT `VersionMax`,`Attributes` FROM `Upgrade` WHERE `ActionProperty`=''OLDPRODUCTS''' 2
    $newer = Row 'SELECT `VersionMin`,`Attributes` FROM `Upgrade` WHERE `ActionProperty`=''NEWERPRODUCTS''' 2
    Assert-True ($old.Values[0] -eq $ExpectedVersion -and $old.Values[1] -eq 0 -and $newer.Values[0] -eq $ExpectedVersion -and $newer.Values[1] -eq 2) 'Atualizacao de versoes anteriores e bloqueio de downgrade'
    $upgradeCode = Row 'SELECT `Value` FROM `Property` WHERE `Property`=''UpgradeCode'''
    Assert-True ($upgradeCode.Values[0] -eq '{248933E4-0A3C-4A86-B9FA-A479B27162A3}') 'Familia de atualizacao preservada'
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
    $view = $db.OpenView('SELECT `Action`,`Type` FROM `CustomAction`')
    $view.Execute()
    $types = @{}
    while ($record = $view.Fetch()) { $types[$record.StringData(1)] = $record.IntegerData(2) }
    $view.Close()
    if ($ExpectedVersion -in @('1.0.3','1.0.4')) {
        Assert-True ($types.Count -eq 4 -and $types.ClearOldProducts -eq 51 -and $types.ClearNewerProducts -eq 51 -and $types.CaptureOriginalContext -eq 65 -and $types.LaunchInstalledMonitor -eq 65 -and
            $actions -notcontains 'CaptureOriginalContext' -and $actions -notcontains 'LaunchInstalledMonitor') 'Acoes fixas e verificador nativo restrito a UI; nenhuma acao de lancamento na sequencia de execucao'
        $view = $db.OpenView('SELECT `Dialog_`,`Control_`,`Event`,`Argument` FROM `ControlEvent`')
        $view.Execute() | Out-Null
        $launchEvents = 0
        while ($record = $view.Fetch()) {
            if ($record.StringData(3) -eq 'DoAction' -and $record.StringData(4) -eq 'LaunchInstalledMonitor') {
                if ($record.StringData(1) -ne 'SuccessDialog' -or $record.StringData(2) -ne 'Done') { throw 'Evento de lancamento fora do sucesso.' }
                $launchEvents++
            }
        }
        $view.Close() | Out-Null
        Assert-True ($launchEvents -eq 1) 'Lancamento somente pelo botao Concluir de sucesso, sem tarefa ou execucao por instalacao silenciosa'
    } else {
        Assert-True ($types.Count -eq 2 -and @($types.Values | Where-Object {$_ -ne 51}).Count -eq 0) 'Somente acoes de propriedade fixas; nenhuma execucao de comando'
    }
}
$view = $db.OpenView('SELECT `Name`,`Data` FROM `_Streams` WHERE `Name`=''payload.cab''')
$view.Execute()
$cab = $view.Fetch()
Assert-True ($cab -and $cab.StringData(1) -eq 'payload.cab') 'Cabinet interno'
Assert-True ($cab.DataSize(2) -gt 0) 'Cabinet possui dados'
if ($CheckPayload) {
    if (!$Distribution) { throw 'CheckPayload requires -Distribution.' }
    $verificationRoot = Join-Path (Split-Path $PSScriptRoot -Parent) ('.local/verify-' + [guid]::NewGuid().ToString('N'))
    $expanded = Join-Path $verificationRoot 'payload'
    New-Item -ItemType Directory -Path $expanded -Force | Out-Null
    $cabPath = Join-Path $verificationRoot 'payload.cab'
    $stream = [IO.File]::Create($cabPath)
    try {
        $remaining = [long]$cab.DataSize(2)
        $latin1 = [Text.Encoding]::GetEncoding(28591)
        while ($remaining -gt 0) {
            $chunk = $cab.ReadStream(2, [int][Math]::Min(1048576, $remaining), 1)
            if (!$chunk.Length) { throw 'Cabinet stream incompleto.' }
            $bytes = $latin1.GetBytes($chunk)
            $stream.Write($bytes, 0, $bytes.Length)
            $remaining -= $bytes.Length
        }
    } finally { $stream.Dispose() }
    & expand.exe $cabPath '-F:*' $expanded | Out-Null
    if ($LASTEXITCODE -ne 0) { throw 'Falha ao extrair cabinet.' }
}
$view.Close()
$view = $db.OpenView('SELECT `File`,`FileName`,`FileSize` FROM `File`')
$view.Execute()
$files = @()
$fileEntries = @{}
while ($record = $view.Fetch()) {
    $files += $record.StringData(2)
    $fileEntries[$record.StringData(1)] = @{ Name = $record.StringData(2).Split('|')[-1]; Size = $record.IntegerData(3) }
}
$view.Close()
Assert-True (($files -match '\|FreeMemory.exe$').Count -eq 1 -and
    ($files -match '\|FreeMemory.CacheService.exe$').Count -eq 1 -and
    ($files -match '\|authorized.sid$').Count -eq 1) 'Aplicativo, servico e SID no payload'
if ($Distribution) {
    Assert-True (($files -match '\|hostfxr.dll$').Count -eq 2 -and ($files -match '\|coreclr.dll$').Count -eq 2 -and
        ($files -match '\|PresentationFramework.dll$').Count -eq 1) 'Runtime .NET e WPF incluidos no pacote'
}
if ($CheckPayload) {
    $actualFiles = @(Get-ChildItem -LiteralPath $expanded -File)
    Assert-True ($actualFiles.Count -eq $fileEntries.Count) 'Todos os arquivos declarados foram extraidos do MSI'
    foreach ($file in $actualFiles) {
        if (!$fileEntries.ContainsKey($file.Name) -or $fileEntries[$file.Name].Size -ne $file.Length) {
            throw "Tamanho ou arquivo inesperado no cabinet: $($file.Name)"
        }
    }
    $authorizationKey = @($fileEntries.Keys | Where-Object { $fileEntries[$_].Name -eq 'authorized.sid' })
    Assert-True ($authorizationKey.Count -eq 1 -and [IO.File]::ReadAllText((Join-Path $expanded $authorizationKey[0])) -ceq 'S-1-5-4') 'Autorizacao no payload: grupo INTERACTIVE, sem SID pessoal'
    foreach ($exeName in @('FreeMemory.exe','FreeMemory.CacheService.exe')) {
        $key = @($fileEntries.Keys | Where-Object { $fileEntries[$_].Name -eq $exeName })
        Assert-True ($key.Count -eq 1) "$exeName presente no cabinet"
        $exePath = Join-Path $expanded $key[0]
        $reader = [IO.BinaryReader]::new([IO.File]::OpenRead($exePath))
        try {
            $reader.BaseStream.Position = 60
            $peOffset = $reader.ReadInt32()
            $reader.BaseStream.Position = $peOffset
            $architecture = $reader.ReadUInt32() -eq 0x4550 -and $reader.ReadUInt16() -eq 0x8664
            $reader.BaseStream.Position = $peOffset + 24 + 68
            $subsystem = $reader.ReadUInt16()
            $expectedSubsystem = if ($exeName -eq 'FreeMemory.exe') { 2 } else { 3 }
            Assert-True ($architecture -and $subsystem -eq $expectedSubsystem) "$exeName PE x64, subsistema $expectedSubsystem"
        } finally { $reader.Dispose() }
        $versionInfo = [Diagnostics.FileVersionInfo]::GetVersionInfo($exePath)
        Assert-True ($versionInfo.FileVersion -eq "$ExpectedVersion.0") "$exeName versao $ExpectedVersion"
    }
    $runtimeKey = @($fileEntries.Keys | Where-Object { $fileEntries[$_].Name -eq 'FreeMemory.runtimeconfig.json' })
    Assert-True ($runtimeKey.Count -eq 1) 'Configuracao de runtime do aplicativo incluida'
    $runtime = (Get-Content -LiteralPath (Join-Path $expanded $runtimeKey[0]) -Raw | ConvertFrom-Json).runtimeOptions
    Assert-True ($runtime.includedFrameworks.name -contains 'Microsoft.NETCore.App' -and
        $runtime.includedFrameworks.name -contains 'Microsoft.WindowsDesktop.App' -and !$runtime.framework -and !$runtime.frameworks) 'Aplicativo autocontido com runtime .NET e desktop incluidos'
    Assert-True (@($fileEntries.Values | Where-Object { $_.Name -like '*.pdb' }).Count -eq 0) 'Sem arquivos de simbolos de depuracao no pacote'
    $projectPath = Split-Path $PSScriptRoot -Parent
    $currentSid = [Security.Principal.WindowsIdentity]::GetCurrent().User.Value
    $privateValues = @($projectPath, $projectPath.Replace('\','/'), $env:USERPROFILE, $env:USERPROFILE.Replace('\','/'), $currentSid)
    foreach ($file in (@(Get-Item -LiteralPath $path) + $actualFiles)) {
        $bytes = [IO.File]::ReadAllBytes($file.FullName)
        $texts = @($latin1.GetString($bytes), [Text.Encoding]::Unicode.GetString($bytes))
        if ($bytes.Length -gt 1) { $texts += [Text.Encoding]::Unicode.GetString($bytes,1,$bytes.Length-1) }
        foreach ($value in $privateValues) {
            if ($value -and @($texts | Where-Object { $_.IndexOf($value, [StringComparison]::OrdinalIgnoreCase) -ge 0 }).Count) {
                throw "Referencia local ao computador encontrada em $($file.Name)."
            }
        }
    }
    Assert-True $true 'Nenhum caminho do projeto, perfil local ou SID pessoal encontrado no MSI e payload extraido'
}
Write-Output "OK: leitura offline de $($files.Count) arquivos do MSI. Nenhuma instalacao executada."

if ($CheckSelection) {
    if (!$Distribution) { throw 'CheckSelection requires -Distribution.' }
    # Option 1 opens a restricted installer session that cannot change the machine.
    # Only read-only search and costing actions are invoked; no install sequence.
    $session = $installer.OpenPackage($path,1)
    try {
        Assert-True ($session.DoAction('AppSearch') -eq 1 -and
            $session.EvaluateCondition('Installed OR (VersionNT64 AND OSBUILD >= 10240)') -eq 1) "Compatibilidade aceita pelo Windows Installer (build $($session.Property('OSBUILD')))"
        foreach ($action in @('CostInitialize','FileCost','CostFinalize')) {
            Assert-True ($session.DoAction($action) -eq 1) "Sessao restrita: $action"
        }
        Assert-True ($session.FeatureRequestState('Monitor') -eq 3 -and $session.FeatureRequestState('CacheService') -eq 3) 'Instalacao completa seleciona monitor e servico'
        if ($ExpectedVersion -eq '1.0.4') {
            Assert-True ($session.EvaluateCondition('(NOT REMOVE OR REMOVE~="CacheService") AND &Monitor=3') -eq 1) 'Condicao de recurso permite monitor na instalacao completa'
            Assert-True ($session.EvaluateCondition('FreeMemoryLaunchContext') -eq 0) 'Sessao de verificacao sem contexto original nao solicita lancamento'
        }
        $session.FeatureRequestState('CacheService') = 2
        Assert-True ($session.FeatureRequestState('Monitor') -eq 3 -and $session.FeatureRequestState('CacheService') -eq 2) 'Somente monitor deixa o servico ausente'
        if ($ExpectedVersion -eq '1.0.4') {
            Assert-True ($session.EvaluateCondition('(NOT REMOVE OR REMOVE~="CacheService") AND &Monitor=3') -eq 1) 'Condicao de recurso permite Somente monitor sem selecionar servico'
            $session.Property('REMOVE') = 'CacheService'
            Assert-True ($session.EvaluateCondition('(NOT REMOVE OR REMOVE~="CacheService") AND &Monitor=3') -eq 1) 'Condicao permite exclusao apenas do componente opcional'
            $session.Property('REMOVE') = 'ALL'
            Assert-True ($session.EvaluateCondition('(NOT REMOVE OR REMOVE~="CacheService") AND &Monitor=3') -eq 0) 'Condicao rejeita desinstalacao completa'
            $session.Property('REMOVE') = ''
            $session.FeatureRequestState('Monitor') = 2
            Assert-True ($session.EvaluateCondition('(NOT REMOVE OR REMOVE~="CacheService") AND &Monitor=3') -eq 0) 'Condicao rejeita monitor ausente'
        }
    }
    finally { [Runtime.InteropServices.Marshal]::FinalReleaseComObject($session) | Out-Null }
}




