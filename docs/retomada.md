# Retomada do FreeMemory

Copia do codigo local apos a interrupcao pela cota do Codex. Preserve as mudancas e confira os arquivos antes de retomar. A ultima versao informada como testada antes da interrupcao foi 0.3.3, com 21 testes e comunicacao simulada com o servico; ha alteracoes posteriores ainda nao validadas.

1. Revise App, Windows, Service, Installer e Tests antes de reconstruir.
2. Compile em Windows e rode os testes conforme o README.
3. Separe simulacao do teste real do MSI. Nao instale servico nem limpe cache sem autorizacao. Falta confirmar o fluxo instalado com conta comum, sem novo UAC, e a remocao do servico na desinstalacao.

Nao inclua logs, dist, bin, obj ou .local no repositorio. Nao publique ainda.
