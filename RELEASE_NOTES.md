# Notas de versão — FreeMemory 1.0.7

- Instalador MSI convencional WiX Toolset 6.0.2 com interface padrão em português, runtime integrado e suporte a instalação por computador.
- Instalação completa ou somente monitor; serviço opcional de otimização sob demanda e remoção prevista pelo Windows Installer.
- Bandeja do Windows, instância única e otimização automática opt-in. Depois da instalação, abra o aplicativo pelo menu Iniciar. O lançamento automático após Concluir está previsto para uma revisão posterior.
- Compilação e validação ICE sem supressões concluídas. 26 grupos de testes de regressão passaram.
- Teste real do MSI de controle no Windows doméstico: instalação e desinstalação bem-sucedidas. MSI FreeMemory 1.0.7: instalação completa e atualização real a partir de 1.0.4 bem-sucedidas pela associação normal do Windows. Serviço registrado com conta LocalService, início sob demanda, SID restrito e SeIncreaseQuotaPrivilege.
- Em ambiente Windows corporativo, um MSI de controle inofensivo e o FreeMemory apresentaram 2203 (-2147287035, acesso negado), 2503, 2502 e retorno 1603. A causa exata permanece indeterminada. O sucesso no PC doméstico não comprova compatibilidade com todos os ambientes. Instalação somente monitor e desinstalação real do FreeMemory 1.0.7 ainda não foram confirmadas.
- O MSI desta revisão não possui assinatura digital.

SHA-256 do MSI aprovado: C1EB2CD8DE564461B9695050F536960FB2A2777128EB877B4561A7172D81379C.
