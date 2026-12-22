# Guia de uso

## Instalar

1. Abra a [release do FreeMemory 1.0.4](https://github.com/Nathansparapan/FreeMemory/releases/tag/v1.0.4) e baixe o MSI para Windows x64.
2. Escolha **Instalar** para adicionar o componente opcional de limpeza, ou **Somente monitor** para instalar apenas o aplicativo. Autorize a instalação pelo Windows se você tiver permissão.
3. Ao clicar em **Concluir**, o ícone pode aparecer na bandeja, perto do relógio, inclusive entre os ícones ocultos. Se o instalador não conseguir lançar o app na sessão original com permissões comuns, use o menu Iniciar.

## Usar

- **Tela inicial:** consulte a RAM total, em uso e disponível. **Avançado** mostra o histórico e os processos; não é necessário entender esses gráficos para usar o app.
- **Otimizar:** solicita uma limpeza pontual do cache de arquivos. Zero não é necessariamente erro: a quantidade pode não ter diminuído ou não pôde ser medida. Leia o estado exibido no aplicativo.
- **Otimização automática:** vem desligada a cada abertura. Se você ativar, o aplicativo verifica aproximadamente a cada 60 segundos se há pressão sustentada de memória e cache suficiente para justificar a ação. Sem serviço autorizado ou sem leituras confiáveis, não há limpeza automática.
- **Bandeja:** minimizar não encerra o monitor. Clique no ícone para restaurar ou escolha **Sair** no menu dele para parar o monitoramento e as verificações.

## Se algo não sair como esperado

- **Não abriu após instalar:** procure nos ícones ocultos. Se não estiver lá, abra o FreeMemory pelo menu Iniciar.
- **Otimizar não está autorizado:** confira se você instalou a edição completa. Em **Somente monitor**, acompanhe a RAM e os processos sem precisar instalar um serviço. Não rode o aplicativo como administrador só para contornar a configuração.
- **Falha na instalação:** anote o código, a versão do Windows e o nome do arquivo MSI. Ao relatar o problema, remova nomes de usuário, caminhos pessoais e outros dados sensíveis de capturas e logs.
- **Desinstalar:** feche o FreeMemory pela bandeja e use **Configurações → Aplicativos → Aplicativos instalados**. A desinstalação da edição completa foi configurada para remover também o serviço do FreeMemory.

O MSI é sem assinatura digital. Confira o SHA-256 da release; ele verifica os bytes do download, não substitui uma assinatura de editor.