# Registros do fluxo antigo de análise

Fixtures dos testes de compatibilidade (`FluxoAntigoTestes` em Pmvni.Agentes.Testes e `AjustesTestes` em Pmvni.Revisao.Testes):
o que o Editor 5.1.9 e anteriores gravavam com o plugin antigo `analise` do kit PMVNI (rota ChatGPT pelo `executar_analise_62.py`
e rota Claude pelo `pro_runtime.py`).

- `execucao-chatgpt-interrompida.json`: execução da rota ChatGPT parada no meio (pode ser listada; não pode ser retomada).
- `execucao-claude-concluida.json`: execução da rota Claude com o relatório já importado (`pmvrel`): ele abre pelo histórico.
- `execucao-campos-estranhos.json`: os mesmos campos com tipos trocados; a leitura não pode lançar exceção.
- `ajustes.json`: ajustes com a lista `execucoes_claude` do fluxo antigo, ao lado de ajustes atuais que não podem se perder.
