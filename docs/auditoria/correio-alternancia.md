# Trocas rápidas entre Relatórios e E-mail

Esta prova de 26/12/2026 investiga a liberação das páginas do WinUI durante uma sequência mais rápida que a navegação habitual. A [comparação de versões](correio-memoria.md) mede o conjunto do Editor e seus processos auxiliares, o repouso, os avisos e os tempos de uso. Aqui a unidade de observação é apenas o processo do Editor 9 em duas compilações instrumentadas de desenvolvimento. Cada uma completou 600 ciclos. Houve carga concorrente de compilações e outros ensaios em parte das duas séries. São observações de estresse, sem garantia de repetição do mesmo percentual.

## O que provocava o acúmulo

O diagnóstico encontrou páginas anteriores enquanto a fila de finalização do WinRT aguardava a liberação dos objetos na thread da janela. Uma página em desuso podia continuar alcançável por eventos de controles até a conclusão dessa etapa. As tentativas de inserir apenas uma espera fixa de 180 ou 380 ms tiveram resultados muito diferentes conforme a carga.

O Editor mantém no máximo seis referências fracas. Quando a volta ocorre em menos de 1,5 segundo e pelo menos quatro páginas já retiradas ainda existem, o código devolve a vez à fila da janela e observa a finalização em uma única tarefa de trabalho. A janela continua disponível. Se a espera se prolongar, um indicador aparece após 150 ms, com limite adicional de 500 ms. A aplicação não solicita coleta de lixo. A fila de eventos e o escalonamento podem estender o tempo efetivo observado. Uma tarefa pendente é compartilhada pelas próximas solicitações. Cada navegação descarta o resultado das aberturas que perderam a vez.

As regras ficam em `Logica/RetornoAoCorreio.cs` e `MainWindow.Correio.cs`. Os testes em `RetornoAoCorreioTestes.cs` cobrem inclusive uma espera que nunca termina. O autoteste `correio-unificada` alterna seis vezes sem aguardar a abertura anterior, confirma que Relatórios ficou ativo e confere as abas e uma única página no retorno.

## Como reproduzir

Os registros locais estão em `artifacts/correio-evidencias/alternancia`. A partir da raiz da versão 9.0.0 no Windows x64, com os requisitos do [laboratório](../../tools/correio-laboratorio/README.md), execute o roteiro local abaixo. A opção `--preparar` verifica a instrumentação em cópia separada. A segunda linha compila em Release x64 e executa o caso. A pasta de trabalho original, o kit e o perfil do usuário ficam fora da execução. O diretório de saída indicado no início contém a cópia da compilação e os dados de laboratório.

```powershell
python -B -X utf8 .\artifacts\correio-evidencias\alternancia\repetir.py --preparar
python -B -X utf8 .\artifacts\correio-evidencias\alternancia\repetir.py --ciclos 600
```

O servidor TLS local gera duas contas de ensaio e uma caixa com dez mil mensagens. Cada volta abre E-mail, aguarda a primeira linha materializada, abre a conversa do UID 10000, espera 160 ms, fecha a aba e volta a Relatórios. A sonda mede o processo após 100 ms em Relatórios. Nos múltiplos de 60 anteriores ao fim, mede novamente após mais 2,5 segundos. O teto preventivo de 1.150 MiB comprometidos encerra a sequência e invalida a contagem se alcançado.

O CSV registra a referência no ciclo 0, as medições normais nos ciclos 1 a 600 e as pausas intermediárias com o sinal negativo. A linha 601 mede após dez segundos em Relatórios. A linha 602 mede depois de três coletas de diagnóstico com finalização, cada uma seguida por 550 ms livres para a janela. Essas coletas existem unicamente no executável instrumentado e só acontecem depois da última medição de uso. O arquivo de instrumentação é local e fica fora da distribuição.

## Medições do processo do Editor

As células com três números mostram a mediana, o percentil 95 e o máximo das 600 amostras de ciclo encerrado. Os máximos representam os pontos de amostragem. Uma alocação e liberação entre dois pontos pode passar despercebida. As duas rodadas tiveram 11 linhas ativas na lista em cada abertura e nenhuma aba restante na saída. A segunda série antecede o ajuste dos comandos **Expandir todas** e **Novas mensagens**, que não participam deste roteiro.

| Indicador | Espera fixa | Fila de finalização |
| --- | ---: | ---: |
| RAM privada residente em MiB | 500,38 / 683,48 / 843,87 | 397,19 / 433,18 / 434,18 |
| Memória privada comprometida em MiB | 554,79 / 773,93 / 955,02 | 434,57 / 465,67 / 466,50 |
| Páginas anteriores ainda alcançáveis | 5 / 24 / 35 | 3 / 5 / 9 |
| Listas de histórico ainda alcançáveis | 5 / 24 / 35 | 3 / 5 / 9 |
| Abertura até a lista em ms | 636,5 / 1.211 / 2.221 | 431,5 / 889 / 1.365 |
| Da lista à abertura da conversa em ms | 297 / 575 / 1.520 | 232,5 / 459 / 718 |
| Ciclos com espera registrada | 449 | 197 |
| RAM residente após dez segundos em MiB | 832,21 | 419,91 |
| Páginas após dez segundos | 35 | 3 |
| Páginas após três coletas de diagnóstico | 0 | 1 |

A mediana de RAM residente passou de 428,76 para 429,43 MiB nos dois últimos grupos de 100 ciclos da segunda série. A maior quantidade de páginas antigas nesses grupos foi seis e cinco, respectivamente. A última conferência da série registrou uma página e sua lista, ambas da volta 600. A verificação que exige zero objetos vivos sinalizou essa leitura. Os registros são `espera-fixa-600.csv` e `finalizacao-600.csv`.

A verificação complementar de duas variantes anteriores, com 185 e 200 ciclos, encontrou zero páginas depois das três coletas. A primeira usava o mesmo intervalo de observação, sem indicador de demora. A segunda usava uma janela menor. Esse resultado não substitui o último da série de 600. A ausência de acúmulo de centenas de páginas foi observada. Não há comprovação de liberação de todos os objetos no exato instante da última amostra.
