# FreeMemory

<img src="App/Assets/FreeMemory.svg" alt="Logotipo do FreeMemory" width="76">

**Monitor de memória para Windows, desenvolvido por Nathan Sparapan.**

O FreeMemory mostra quanta RAM está em uso e ajuda a entender o que está pesando no computador. Ele também pode pedir ao Windows uma limpeza pontual do cache de arquivos. A proposta é dar visibilidade e controle ao usuário, não manter a RAM vazia.

**[Baixar o FreeMemory 1.0.4 x64](https://github.com/Nathansparapan/FreeMemory/releases/tag/v1.0.4)** · [Guia de uso](docs/guia-de-uso.md) · [Arquitetura e build](docs/arquitetura.md)

## O que ele faz

- Mostra RAM total, em uso e disponível numa janela compacta.
- Em **Avançado**, mostra histórico recente, paginação e processos com maior consumo ou crescimento de memória.
- Ao minimizar, continua monitorando na bandeja do Windows. Pelo ícone você pode restaurar a janela ou sair.
- O botão **Otimizar** pede uma limpeza manual. O modo automático é opcional e, quando ativado, verifica as condições aproximadamente a cada 60 segundos. Ele não limpa por obrigação a cada ciclo.
- Não encerra processos, não altera o arquivo de paginação e não envia telemetria.

## Instalação rápida

Baixe o MSI na seção **Releases**. Escolha **Instalar** para usar o componente de limpeza ou **Somente monitor** se quiser apenas acompanhar a memória. O runtime .NET já vem no MSI. O Windows pode pedir autorização administrativa para instalar; o aplicativo em si roda com as permissões normais do usuário.

Ao concluir uma instalação interativa, o instalador tenta abrir o FreeMemory uma vez na bandeja se puder confirmar a sessão original sem elevação. Se o ícone não aparecer, confira os ícones ocultos ou abra **FreeMemory** no menu Iniciar. O aplicativo não inicia com o Windows.

**O MSI 1.0.4 não tem assinatura digital.** Baixe somente desta página e compare o SHA-256 publicado na release. Se a política do computador bloquear a instalação, não a desative.

## Limites

RAM em cache nem sempre é RAM desperdiçada. Parte dela já está disponível para reutilização pelo Windows. O FreeMemory informa a redução de cache observada quando consegue medir antes e depois; isso não garante ganho de FPS ou melhora de desempenho. A limpeza também pode provocar releituras de arquivos.

Para compilar, testar ou entender a separação entre o app e o serviço, veja [Arquitetura e build](docs/arquitetura.md).