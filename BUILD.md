# Build e validação da versão 1.0.7

Requisitos: Windows x64, PowerShell 7, SDK .NET 10 e WiX Toolset 6.0.2 com extensão UI 6.0.2. Na raiz do projeto, instale as ferramentas de autoria localmente:

```powershell
dotnet tool install wix --version 6.0.2 --tool-path .local/wix
.local/wix/wix.exe extension add WixToolset.UI.wixext/6.0.2
./Installer/Build-Msi.ps1
.local/wix/wix.exe msi validate dist/qa/FreeMemory-1.0.7-wix-QA-x64.msi
```

O gerador usa o SDK e publica o aplicativo e o serviço com runtime autocontido 10.0.16. Em ambiente com SDK instalado globalmente, use o dotnet do PATH; o script também admite um SDK local. Caso escolha um caminho diferente de WiX, use o parâmetro WixPath. O MSI de release foi preservado byte a byte; uma nova compilação pode gerar metadados de pacote diferentes.

O MSI mínimo de controle é opcional para diagnóstico em ambiente de teste autorizado:

```powershell
./Installer/Build-WixControl.ps1
.local/wix/wix.exe msi validate dist/qa/FreeMemory-QA-Control-x64.msi
```

Testes de política e bandeja (sem limpeza real):

```powershell
dotnet run --project Tests/FreeMemory.Tests.csproj -c Release
dotnet run --project Tests/Ui/FreeMemory.UiTests.csproj -c Release -- --sem-janela
```

Os testes de instalação limpa, upgrade, modo somente monitor e desinstalação devem ser executados em Windows autorizado. Confirme o serviço pelo SCM e o aplicativo com token comum. Não altere ACLs, UAC ou segurança do Windows. O aviso WIX1149 sobre MsiServiceConfig exige verificar o serviço registrado; a configuração esperada foi confirmada no PC de teste da versão 1.0.7.

Os binários, cache de ferramentas, arquivos de log, diretórios de desenvolvimento locais e instaladores anteriores não fazem parte deste código-fonte.
