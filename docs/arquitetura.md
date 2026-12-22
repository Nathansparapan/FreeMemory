# Arquitetura, compilação e testes

| Pasta | Papel |
| --- | --- |
| `App/` | Interface WPF, bandeja, monitoramento e comandos do usuário. |
| `Core/` | Modelos, histórico e política de otimização automática. |
| `Windows/` | Coleta de métricas, integração com Windows e cliente local do serviço. |
| `Service/` | Componente opcional de limpeza, com privilégios limitados e solicitação local autenticada. |
| `Installer/` | Geração e verificação dos MSIs e do lançamento pós-instalação. |
| `Tests/` | Regressões de lógica, comunicação, interface e contexto de lançamento. |

O monitor roda como o usuário atual. O serviço opcional, autorizado no MSI, é separado da interface e executa apenas a operação de cache prevista, com limites de frequência. O automático depende do serviço instalado, não pede elevação e não executa em cada ciclo por padrão. A interface distingue uma redução observada no cache de uma garantia de memória disponível.

## Compilar no Windows

Use o SDK .NET 10. A criação do MSI também requer Visual Studio Build Tools com C++ x64 e Windows SDK. Execute na raiz do repositório:

```powershell
dotnet build App/FreeMemory.csproj -c Release
dotnet run --project Tests/FreeMemory.Tests.csproj -c Release
./Installer/Build-Msi.ps1
./Installer/Validate-TestMsi.ps1 -InstallerPath dist/release/FreeMemory-1.0.4-x64-candidato.msi -Distribution -CheckSelection -CheckPayload
```

O script de validação verifica o conteúdo sem instalar o aplicativo. Para validação integral, use Windows isolado: instalação interativa com autorização administrativa, lançamento na bandeja como usuário comum, funcionamento com e sem serviço, atualização e desinstalação. Uma compilação local produz seus próprios artefatos; não compare seu hash com o binário publicado como teste de compilação reprodutível.

Builds, logs, caches e configurações locais não fazem parte do código publicado.