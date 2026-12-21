# FreeMemory

![Símbolo FreeMemory](App/Assets/FreeMemory.svg)

**Desenvolvido por Nathan Sparapan**

Monitor de memória para Windows, escrito em C# com WPF e interface em português do Brasil. A janela compacta reúne o uso de RAM física e a limpeza manual do cache de arquivos. A tela avançada é dedicada ao monitoramento de memória e processos dentro da mesma janela.

## Como executar

Requisitos: Windows com o SDK do .NET 10 (incluindo o runtime de desktop). O projeto não utiliza pacotes NuGet externos.

Abra o PowerShell na raiz do projeto:

```powershell
dotnet run --project App/FreeMemory.csproj
```

Para compilar a versão Release:

```powershell
dotnet build App/FreeMemory.csproj -c Release
```

O executável ficará em `App/bin/Release/net10.0-windows/FreeMemory.exe`. Ele exige o runtime .NET Desktop 10 instalado.

## Interface

A tela compacta mostra a RAM total, em uso e disponível. Clique em **Avançado** (Alt+A) para consultar os indicadores, gráficos dos últimos 60 segundos e rankings de processos. A janela conserva sua dimensão e o conteúdo possui rolagem interna. Clique em **Voltar** (Alt+V) ou pressione Esc para voltar. Use Tab e Shift+Tab para alternar o foco e Espaço para acionar os botões.

## Otimização portátil

**Otimizar** (Alt+O) solicita uma única limpeza manual do cache residente de arquivos do Windows, pela API pública `SetSystemFileCacheSize`, com ambos os tamanhos iguais a `(SIZE_T)-1` e flags zero. Os limites atuais do cache são preservados. A operação requer `SeIncreaseQuotaPrivilege`. O monitor inicia com as permissões normais do usuário e usa o privilégio apenas se ele já estiver atribuído ao token, restaurando seu estado depois da solicitação.

O executável portátil não instala nem registra o componente de limpeza. Se o serviço opcional estiver ausente, tenta a operação com o token atual. Quando o Windows negar a permissão, o painel informa zero bytes liberados e lista os processos acessíveis com maior memória privada. **Sobre a autorização** explica como a edição MSI configura a autorização durante a instalação. O monitor permanece disponível com suas permissões normais.

A edição instalável em teste inclui o código do serviço restrito opcional e um gerador de MSI. O objetivo é oferecer uma limpeza por clique sem novos avisos UAC, uma vez que o administrador tenha instalado e autorizado o componente para o usuário selecionado. Os artefatos são separados: `dist/portable/FreeMemory.exe` e `dist/installer/FreeMemory-Test-Template.msi`. O MSI modelo contém um SID fictício, está sem assinatura e serve para verificar o pacote; gere o MSI específico para a conta da máquina virtual antes de tentar a instalação. O serviço real ainda não foi validado em ambiente isolado. Consulte [Arquitetura e roteiro de validação da edição MSI](docs/arquitetura-msi.md).

### Revisão 0.3.1 do instalador

O MSI personalizado para a conta de Nathan foi gerado em `dist/installer/FreeMemory-Nathan.msi`. A sequência de execução foi revisada e a autorização aceita o SID exato de uma conta Windows vinculada à identidade em nuvem. O Windows Installer confirmou a seleção de recursos com e sem o componente de limpeza, sem executar a instalação.

Se a instalação pelo Explorador retornar 2503/2502, abra `dist/installer/Instalar-FreeMemory.cmd`. Esse iniciador confere o hash do MSI personalizado, solicita ao Windows a elevação explícita do Windows Installer, seleciona o componente opcional e grava o log detalhado em `FreeMemory-install.log`. O iniciador foi verificado no modo `--verify-only`, sem instalar o programa.

Para solicitar a instalação de teste com o componente opcional, use um PowerShell aberto como administrador:

```powershell
msiexec.exe /i "D:\Projeto FreeMemory\dist\installer\FreeMemory-Nathan.msi" ENABLECACHE=1 /L*V "D:\Projeto FreeMemory\FreeMemory-install.log"
```

O log detalhado permite identificar a primeira falha caso o Windows Installer retorne outro erro. O erro 2503 da versão modelo foi acompanhado do erro 2502; o motivo inicial da falha não estava no log resumido do Windows. A instalação real da revisão ainda precisa ser validada.

### Revisão 0.3.2 do componente instalado

A instalação 0.3.1 foi confirmada pelo log MSI. No primeiro acionamento em conta comum, o Windows recusou com código 5 a abertura do processo LocalService pela interface. Uma sondagem sem transmitir solicitação de limpeza confirmou o PID informado pelo pipe, a correspondência com o SCM e a sessão 0. A revisão 0.3.2 usa essa identidade e revalida a configuração protegida do serviço; a interface não precisa obter um handle do processo LocalService.

Para atualizar a instalação de teste 0.3.1, feche as janelas do FreeMemory e abra `dist/installer/Atualizar FreeMemory.lnk`. O iniciador usa o MSI atualizado com `REINSTALL=ALL REINSTALLMODE=vamus`, solicita UAC para a atualização e grava `FreeMemory-update.log`. Abra novamente o executável instalado após a atualização. A limpeza real ainda deve ser confirmada por um clique manual.

### Revisão 0.3.3 da comunicação

A instalação 0.3.2 foi confirmada. Uma sondagem com mensagem rejeitada antes da limpeza mostrou que o serviço terminava com código 31 também sem uma solicitação válida. Foi reproduzida a exceção de modo de leitura no pipe nativo encapsulado por `NamedPipeServerStream`: o .NET inicia o modo em bytes até que o modo de mensagem seja configurado explicitamente. A revisão configura esse modo antes da leitura e mantém a validação da mensagem fixa. O teste de regressão em Windows valida mensagens corretas e inválidas, a identidade do cliente e a recepção de uma resposta fictícia após o encerramento do lado servidor, sem acessar a API de limpeza. Os 21 testes passaram.

O mesmo atalho `Atualizar FreeMemory.lnk` atualiza a instalação 0.3.2 para 0.3.3. O MSI personalizado foi recompilado e verificado offline.

Para verificar a ação, o aplicativo coleta `Memory\System Cache Resident Bytes` e o valor de RAM disponível via `GetPerformanceInfo` imediatamente antes e depois da solicitação:

- Redução observada: apresenta os valores de cache antes/depois e a diferença observada.
- Zero: a chamada foi concluída, mas o cache não diminuiu na leitura seguinte.
- Permissão negada, cancelada ou indisponível: informa zero bytes liberados pela ação e sugestões de processos.
- Falha: apresenta o retorno da operação.
- Dados insuficientes: se a leitura inicial estiver indisponível, a limpeza não é executada. Se a leitura posterior estiver indisponível, o retorno da API é apresentado sem afirmar uma quantidade liberada.
- Limite de frequência do componente instalado: aguardam-se pelo menos 60 segundos entre tentativas.

A RAM disponível inclui o cache standby reutilizável. As medidas de cache e RAM disponível são independentes e podem variar devido à atividade do sistema. A limpeza pode provocar releituras de arquivos. A otimização não promete FPS e não descarta o working set de aplicações, altera o pagefile, encerra processos ou executa limpeza periódica.

## Indicadores

- **RAM física em uso:** total físico menos RAM disponível.
- **Memória comprometida:** memória virtual comprometida no sistema e seu limite atual.
- **Paginação:** páginas lidas e escritas em disco por segundo (Pages Input/sec e Pages Output/sec). Podem incluir arquivos mapeados em memória. Um valor ausente aparece como “—”.
- **Processos:** até 20 processos acessíveis por ranking, por memória privada comprometida e por crescimento positivo em até 60 segundos. O histórico usa PID + horário de início do processo e mostra o intervalo efetivamente medido.

A coleta ocorre aproximadamente a cada dois segundos em segundo plano e conserva até 40 amostras recentes durante no máximo 60 segundos. Processos encerrados ou inacessíveis são ignorados. O aplicativo mantém os dados na memória local da sessão e não envia telemetria.

## Identidade visual

O logotipo vetorial está em `App/Assets/FreeMemory.svg`, com representação equivalente para WPF em `App/Assets/Logo.xaml`. O ícone do executável contém tamanhos de 16 a 256 px. Para regenerar o ícone:

```powershell
powershell.exe -STA -File App/Assets/Build-Icon.ps1
```

## Testes

Os testes de histórico de processos e de resultados de otimização/autorização são executados sem limpar a memória do Windows:

```powershell
dotnet run --project Tests/FreeMemory.Tests.csproj
```

Para testar os resultados da interface com valores fictícios de limpeza, execute explicitamente o modo de simulação:

```powershell
dotnet run --project App/FreeMemory.csproj -- --simular-otimizacao
dotnet run --project App/FreeMemory.csproj -- --simular-otimizacao=zero
dotnet run --project App/FreeMemory.csproj -- --simular-otimizacao=permissao
dotnet run --project App/FreeMemory.csproj -- --simular-otimizacao=negada
dotnet run --project App/FreeMemory.csproj -- --simular-otimizacao=cancelada
dotnet run --project App/FreeMemory.csproj -- --simular-otimizacao=autorizada
dotnet run --project App/FreeMemory.csproj -- --simular-otimizacao=falha
```

O modo de simulação sinaliza a limpeza fictícia na interface e mantém a coleta real do monitor. “Autorizada”, “negada” e “cancelada” representam possíveis resultados da futura autorização administrativa da edição instalável. Nenhum UAC ou serviço real é acionado. Abra Avançado, percorra as métricas e os rankings, volte à tela compacta e verifique que a dimensão da janela permanece constante.

A limpeza nativa, a instalação e remoção do serviço, o reboot e o clique autorizado em conta comum continuam pendentes de validação prática em ambiente isolado. Os contadores PDH de paginação dependem de disponibilidade e acesso no Windows.

Validações desta revisão: 20 testes automatizados, ambas as telas com dimensão constante a 125% de DPI, sete cenários de otimização simulada e leitura offline das tabelas e do gabinete do MSI. O binário do serviço recusou a execução direta fora do SCM. Não houve ambiente Hyper-V acessível nem Windows Sandbox disponível para a validação real.

Referências técnicas:
- [Informações de desempenho de memória](https://learn.microsoft.com/windows/win32/memory/memory-performance-information)
- [Coleta de contadores](https://learn.microsoft.com/windows/win32/perfctrs/collecting-performance-data)
- [SetSystemFileCacheSize](https://learn.microsoft.com/windows/win32/api/memoryapi/nf-memoryapi-setsystemfilecachesize)
- [AdjustTokenPrivileges](https://learn.microsoft.com/windows/win32/api/securitybaseapi/nf-securitybaseapi-adjusttokenprivileges)

## Licença

A licença de distribuição do código ainda precisa ser definida pelo autor.
