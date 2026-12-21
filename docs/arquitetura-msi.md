# Arquitetura da edição MSI em teste

**Status:** a edição portátil foi validada em execução. Há código compilável do serviço e cliente, protocolo limitado, verificação de arquivos protegidos, controle do intervalo de limpeza e gerador MSI sem dependências de empacotamento externas. Os testes são sem limpeza real. O pacote modelo ainda não é uma distribuição assinada e não foi instalado. Toda a aceitação real do serviço em Windows isolado permanece pendente.

## Experiência de instalação e uso

O MSI de teste por máquina disponibiliza a opção de limpeza mediante `ENABLECACHE=1` na instalação administrativa. O pacote gerado inclui o SID exato de uma conta de usuário comum selecionada para o teste. A apresentação de uma opção gráfica no MSI e a assinatura do instalador são requisitos da distribuição futura. O consentimento UAC é tratado pelo Windows Installer no momento da instalação. A opção não é necessária para monitorar memória.

Após instalação e autorização do componente, o FreeMemory continua executando com manifesto asInvoker. Cada clique em Otimizar solicita uma operação a um serviço do Windows. Os cliques não exigem elevação adicional enquanto a instalação e a autorização do usuário estiverem válidas. Não há armazenamento de credenciais. A instalação, inicialização e reinicialização do serviço não executam limpeza automaticamente.

Mecanismo oficial: [UAC](https://learn.microsoft.com/pt-br/windows/security/application-security/application-control/user-account-control/how-it-works), [Windows Installer e configuração de serviços](https://learn.microsoft.com/windows/win32/msi/using-services-configuration), [serviços do Windows](https://learn.microsoft.com/en-us/windows/win32/Services/about-services).

## Identidade e privilégios do serviço

A proposta inicial é um executável de serviço dedicado (processo próprio, serviço opcional com inicialização sob demanda), sob a conta interna `NT AUTHORITY\LocalService`, com SID próprio de serviço e restrição de escrita. A documentação da Microsoft informa que essa conta possui `SeIncreaseQuotaPrivilege` desabilitado por padrão e acesso local limitado. A função de limpeza de cache exige habilitar esse privilégio.

- Configurar `SERVICE_SID_TYPE_RESTRICTED` e `SERVICE_CONFIG_REQUIRED_PRIVILEGES_INFO` via tabela `MsiServiceConfig`, conservando somente `SeIncreaseQuotaPrivilege` e os privilégios estritamente exigidos pelo transporte escolhido. O SCM conserva `SeChangeNotifyPrivilege` por compatibilidade.
- No início do serviço e antes da limpeza, exigir identidade LocalService, SID próprio e token restrito. O protótipo também verifica os LUIDs dos privilégios no token, rejeitando qualquer um além de `SeIncreaseQuotaPrivilege` e `SeChangeNotifyPrivilege`.
- Fazer a identificação/autorização do cliente no menor nível necessário. O código de limpeza eleva temporariamente o privilégio já atribuído ao token do serviço, restaura o estado e nunca opera sob o token do cliente.
- A lista de privilégios exigidos limita o token, mas não concede direitos novos. Uma política local ou de domínio pode remover `SeIncreaseQuotaPrivilege` da conta. Nessa condição, a limpeza fica indisponível e o serviço não deve ser habilitado.
- Avaliar se `SetSystemFileCacheSize(-1,-1,0)` realmente funciona sob o SID restrito e privilégio exigido, usando uma máquina virtual Windows descartável. A documentação confirma a presença padrão do privilégio, porém não confirma a execução sob essa configuração específica. Se falhar, a arquitetura fica bloqueada até existir um mecanismo compatível com identidade restrita. Não usar LocalSystem ou conta de administrador para contornar esse bloqueio, nem alterar política de segurança.

Referências: [conta LocalService](https://learn.microsoft.com/windows/win32/services/localservice-account), [privilégios requeridos de serviço](https://learn.microsoft.com/windows/win32/api/winsvc/ns-winsvc-service_required_privileges_infow), [MsiServiceConfig](https://learn.microsoft.com/windows/win32/msi/msiserviceconfig-table), [SetSystemFileCacheSize](https://learn.microsoft.com/windows/win32/api/memoryapi/nf-memoryapi-setsystemfilecachesize).

## Implantação e integridade

- O serviço, suas dependências e o arquivo `authorized.sid` ficam em `%ProgramFiles%\FreeMemory\Service`, com ACLs que permitem escrita apenas a administradores e instalador confiáveis. O protótipo verifica caminho, proprietários confiáveis, ACLs e ausência de pontos de reanálise antes de iniciar. Assinatura digital do MSI/binários e verificação de integridade da origem são requisitos da distribuição futura, além da proteção de ACL já projetada. O executável portátil em uma pasta de desenvolvimento não é elevado.
- Usar as tabelas `ServiceInstall`, `ServiceControl` e `MsiServiceConfig`, com rollback e desinstalação adequados. Conceder início e consulta de estado apenas ao grupo local designado durante a instalação e não conceder alteração de configuração, comandos definidos pelo usuário, parada, mudança de ACL ou exclusão.
- Usar caminho completo e corretamente delimitado no registro do serviço, carregar bibliotecas somente de locais confiáveis, ignorar os argumentos de inicialização e evitar código extensível, scripts, plugins e executáveis filhos no serviço.
- O gerador MSI de teste incorpora um SID canônico individual fornecido no momento da geração. A ACL do SCM concede consulta e início ao SID, e a ACL do pipe concede somente acesso aos dados. O serviço também compara esse SID com o usuário autenticado e exige logon interativo. O usuário de desktop não recebe privilégio administrativo. Uma configuração de grupo ou interface de seleção de contas pode ser avaliada posteriormente.

Referências: [segurança do SCM e dos serviços](https://learn.microsoft.com/windows/win32/services/service-security-and-access-rights), [boas práticas do Windows Installer](https://learn.microsoft.com/windows/win32/msi/windows-installer-best-practices).

## Comunicação e operação fixa

O protótipo utiliza um pipe nomeado local, com `PIPE_REJECT_REMOTE_CLIENTS`, DACL explícita, primeira e única instância. O cliente fornece um token em nível de identificação; o servidor compara o SID do usuário com o SID exato configurado e exige o grupo INTERACTIVE. O cliente verifica o executável instalado e seu caminho na configuração protegida do SCM, o PID do servidor do pipe, a sessão 0 e o estado em execução do serviço antes do envio. Uma sondagem real confirmou que a conta interativa consegue verificar o PID e a sessão, mas não abrir um handle do processo LocalService. Cada conexão aceita uma única mensagem fixa de quatro bytes, `FMC1`. A resposta é limitada a 4096 bytes. As ACLs e o funcionamento da identificação com os privilégios restritos ainda exigem validação da operação real.

Protocolo mínimo com versão fixa, tamanho limitado, timeout e apenas um pedido sem parâmetros: executar uma limpeza do cache residente de arquivos. Rejeitar mensagens desconhecidas, payload extra, caminhos, comandos, PID alvo, nomes de DLL, opções arbitrárias e pedidos de repetição. O serviço executa uma chamada documentada `SetSystemFileCacheSize` com os valores fixos de limpeza e flags zero. Ele não descarta working sets de processos, altera o pagefile ou acessa jogos.

O protótipo atende uma conexão por execução, registra o instante da tentativa antes de chamar a API e aplica o intervalo mínimo global de 60 segundos. O estado fica no arquivo preexistente `%ProgramData%\FreeMemoryCache\cooldown.txt`, cuja ACL concede escrita ao SID restrito do serviço sem direito de exclusão ou alteração da ACL. Ausência, formato inválido ou relógio retrocedido impedem a nova limpeza. Ele inicia sob demanda, aguarda o pedido por tempo limitado, atende no máximo uma operação e encerra. A escolha de 60 segundos é inicial e deve ser avaliada nos testes.

Referências: [segurança de pipes nomeados](https://learn.microsoft.com/windows/win32/ipc/named-pipe-security-and-access-rights), [CreateNamedPipe](https://learn.microsoft.com/windows/win32/api/namedpipeapi/nf-namedpipeapi-createnamedpipew), [identificação do cliente](https://learn.microsoft.com/windows/win32/ipc/impersonating-a-named-pipe-client).

## Resposta, medições e indisponibilidade

O serviço reutiliza o componente de limpeza da versão portátil. A resposta pelo pipe verificado contém estado da operação, detalhe de falha quando aplicável e leituras separadas antes/depois. O cliente apresenta redução observada de cache, zero, ausência de dados, limitação de frequência, acesso negado ou erro. Uma redução de cache não é medida de ganho de RAM disponível nem demonstra que a limpeza causou a variação de outras aplicações.

Se o serviço não estiver instalado, tiver sido removido, estiver incompatível ou o usuário não estiver autorizado, o monitor portátil permanece disponível, informa a impossibilidade de limpeza e apresenta processos de maior memória privada para revisão manual. Se a autorização da instalação for negada ou cancelada, a opção de limpeza privilegiada permanece indisponível.

## Desinstalação e validação necessária

O MSI deverá parar e remover o serviço, remover seus binários e configuração, entradas de autorização, ACLs específicas do componente, estado local e grupo criado pelo próprio pacote, se aplicável. Não remover grupos pré-existentes ou alterar direitos de contas compartilhadas. Verificar rollback, atualização, reparo, reinstalação e remoção completa; o aplicativo deve funcionar como monitor após a remoção.

## Gerar e validar o MSI em Windows isolado

O gerador `Installer/Build-TestMsi.ps1` utiliza o SDK .NET 10, o COM Windows Installer para autoria de banco de dados e makecab para compactação. Ele não executa msiexec. O pacote modelo está configurado com um SID fictício e destina-se à verificação offline das tabelas e do gabinete, não à instalação funcional.

Na máquina virtual descartável, com Windows x64 e .NET Desktop 10, obtenha o SID do usuário comum que será autorizado (antes da instalação):

```powershell
whoami /user
```

Em uma máquina de build, gere o MSI específico, substituindo o SID pelo valor exato da conta da VM:

```powershell
powershell.exe -NoProfile -File Installer/Build-TestMsi.ps1 -AuthorizedUserSid 'S-1-5-21-...-1001'
```

A conta deve ser um usuário real do Windows, com SID de conta local ou de domínio e RID a partir de 1000, ou o SID canônico da conta Windows vinculada à identidade em nuvem. Verifique a origem dos binários e a soma SHA-256 emitida pela geração. Transfira `dist/installer/FreeMemory-Test.msi` à VM e, somente nela, solicite a instalação com a opção de limpeza:

```powershell
msiexec.exe /i FreeMemory-Test.msi ENABLECACHE=1
```

O MSI de teste é exclusivamente para a VM e ainda não é assinado. Verifique o consentimento administrativo, reinicie, entre como o usuário comum selecionado, abra o FreeMemory a partir de Program Files e clique em Otimizar manualmente. Em uma instalação sem `ENABLECACHE=1`, somente o monitor deve ser instalado. Após os testes, desinstale pela configuração de aplicativos ou `msiexec.exe /x FreeMemory-Test.msi` dentro da VM.

Para verificar o MSI modelo sem qualquer instalação:

```powershell
powershell.exe -NoProfile -File Installer/Validate-TestMsi.ps1 -InstallerPath dist/installer/FreeMemory-Test-Template.msi -AuthorizedUserSid 'S-1-5-21-111111111-222222222-333333333-1001'
```

O teste offline passou para o pacote de 14 arquivos (gabinete presente, serviço sob demanda, configuração LocalService/SID restrito, autorização SCM para o SID escolhido, ACLs e ações de desinstalação). Os 20 testes automatizados de histórico, limpeza e protocolo passaram. O executável do serviço, invocado diretamente em desenvolvimento, retornou o erro 1063 do Windows, que indica a ausência de uma inicialização pelo SCM. A execução via SCM e o comportamento real de ACL/pipe/privilégio ainda não foram comprovados.

Antes de disponibilizar a edição MSI:
1. Testar instalação com consentimento explícito e recusa/cancelamento no Windows, em VM isolada.
2. Confirmar o token sob LocalService com SID restrito e os privilégios mínimos, medir a operação real sem elevar a UI e restaurar o estado de privilégio.
3. Testar usuários autorizados e não autorizados, outra sessão, conexão remota, cliente falso, endpoint falso, alteração de arquivos, pedidos malformados, concorrência, cooldown e reinício do serviço.
4. Verificar métricas antes/depois, retorno de zero, permissões ausentes, falhas, serviço ausente e indisponibilidade dos contadores.
5. Validar desinstalação e rollback sem serviços ou permissões residuais causados pelo pacote.

Nenhuma instalação, autorização administrativa, registro de serviço ou limpeza global foi executada nesta etapa.
