# FreeMemory 1.0.7

![Símbolo FreeMemory](App/Assets/FreeMemory.svg)

**Desenvolvido por Nathan Sparapan**

Monitor de memória para Windows 10/11 x64, com interface WPF em português. A tela avançada mantém as dimensões da janela principal e oferece monitoramento de memória e processos. Minimize o aplicativo para a bandeja e use o ícone para restaurar ou sair. O FreeMemory não inicia com o Windows automaticamente.

## Instalação

1. Baixe o MSI x64 da versão 1.0.7 na página de releases.
2. Abra o arquivo por duplo clique. Autorize a instalação pelo mecanismo administrativo normal do Windows.
3. Selecione instalação completa ou deixe ausente o recurso opcional de otimização, para usar somente o monitor.
4. Conclua e abra **FreeMemory** pelo menu Iniciar.

O MSI inclui o runtime .NET 10.0.16, instala por computador e está sem assinatura digital. A interface funciona com as permissões normais da sessão do usuário. A abertura automática na bandeja após instalação está prevista para uma revisão posterior.

A instalação e atualização da versão 1.0.4 para a 1.0.7 foram concluídas com sucesso em um PC Windows. Em outro ambiente Windows gerenciado, a instalação apresentou erros 2203, 2503 e 2502, retorno 1603. Um MSI de controle convencional e inofensivo também falhou nesse ambiente. A causa exata permanece em investigação. Consulte as [notas de versão](RELEASE_NOTES.md).

## Otimização

O botão **Otimizar** solicita uma operação de limpeza do cache residente de arquivos do Windows. A instalação completa inclui um serviço opcional LocalService, iniciado sob demanda, com SID restrito e privilégio mínimo. A comunicação ocorre localmente com autenticação; a desinstalação usa as ações de remoção de serviço do Windows Installer.

A otimização automática é desativada a cada abertura e pode ser desligada a qualquer momento. Ao ativá-la, o monitor checa aproximadamente a cada 60 segundos se existem medições confiáveis de pressão sustentada de memória e excesso de cache de arquivos. O serviço limita a frequência e os pedidos manual e automático são serializados. A falta de informação confiável, autorização ou serviço impede a tentativa automática. O cache contribui para o desempenho do Windows e não há garantia de ganho.

## Desenvolvimento

Use Windows PowerShell 7 e .NET SDK 10 com suporte a WPF. Para compilar e executar o monitor:

```powershell
dotnet build App/FreeMemory.csproj -c Release
dotnet run --project App/FreeMemory.csproj
```

As instruções para gerar o MSI usando WiX e reproduzir testes seguros estão em [BUILD.md](BUILD.md).

## Licença

A licença de distribuição do código ainda precisa ser definida pelo autor.
