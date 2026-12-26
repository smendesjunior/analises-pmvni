# E-mail no Editor PMVNI · memória, sincronização e avisos

## Método

A referência é o Editor 8.7.11, revisão `b8b42cb9a6a2bf134dfc2d2c293590cbe2554e43`. A medição inclui o Thunderbird do pacote anterior, sua extensão e os auxiliares iniciados pelo Editor. O novo cliente usa a página WinUI e a biblioteca de correio do próprio Editor. As sondas são aplicadas a cópias isoladas de ambos os projetos e compiladas em Release x64 autocontido. Não são distribuídas no produto.

O pacote antigo inclui o Thunderbird 162 e a extensão Cartões de correio Fluent 1.5.21. O SHA-256 do arquivo de distribuição usado como referência foi `a5926672f6cc21f5bd6120b9287ed19aee59d7f05200155eef1e7cc158cffe33`. O adaptador de ensaio arquivado tem SHA-256 `0b0c02ae19194272a68582b901e1f97ed930cc73f091c6864505e6bdc84a6243`. Uma segunda extração do código anterior produziu os três fontes instrumentados idênticos byte a byte.

Na validação sem elevação, uma abertura de PDF expirou antes de o aplicativo anterior receber a ordem. O segundo adaptador de ensaio, SHA-256 `77d8237486fc81376b75c51a10794a87a6675c1413a5a22ce52cee9d37b6f5f2`, reenvia o sinal apenas quando a ordem ainda aguarda leitura após 1,2 segundo. O receptor recolhe a ordem antes de executá-la. Essa mudança na automação de teste preserva o código do aplicativo anterior, os arquivos sintéticos e os períodos de medição.

Na terceira execução da referência sem elevação, a automação aguardou 60 segundos sem receber a resposta ao comando que descarta a composição. As verificações da janela não indicaram entrada externa nem minimização. O laboratório preservou a execução interrompida em `artifacts/correio-evidencias/interrupcao-compositor-8.7.11`. Como ela não chegou aos 30 ciclos, todos os seus dados ficaram fora do cálculo. O registro não distingue falha de sinalização de um bloqueio no próprio cliente anterior.

A repetição do último par usou nova máquina descartável com a mesma configuração e os mesmos binários. Para preservar a condição de extração quente, o laboratório preparou o conteúdo autocontido com os próprios executáveis, encerrados na validação de argumentos antes da criação da janela ou das contas. Verificou as somas SHA-256 e as duas pastas de extração antes de medir. O material de repetição está em `artifacts/correio-evidencias/aquecimento-extracao.zip`, SHA-256 `50f241e6698a2554b6fff39697e5b2cce91b46da5a7ec7ddc62a66b93210165d`. O cache de arquivos do sistema operacional pode diferir entre as duas sessões.

Os comandos para repetir e auditar o ensaio ficam no [roteiro do laboratório](../../tools/correio-laboratorio/README.md). As evidências locais ficam em `artifacts/correio-evidencias`, fora do controle de versão. O resumo preserva por rodada o hash do executável, o hash da coleta, as etapas, as origens dos processos, o perfil de energia e a dimensão efetiva da janela. É possível refazer os cálculos a partir de cada `amostras.jsonl`.

### Ambiente e controles

- Windows 11, compilação 26100, [Windows Sandbox](https://learn.microsoft.com/en-us/windows/security/application-security/application-isolation/windows-sandbox/windows-sandbox-cli) sem rede externa e com a área de transferência desabilitada. A máquina descartável recebeu 8 GiB de RAM e 20 processadores lógicos. O esquema de energia foi Equilibrado. O WebView2 foi o runtime 159.0.4402.78 da própria imagem.
- Tema claro, 1600 × 940 pixels físicos, escala de 150%. O relatório permaneceu aberto. As capturas em tema claro e escuro usam execuções curtas separadas e são rejeitadas pelo agregador.
- Três execuções independentes por versão, com pasta de dados nova a cada início. A primeira faz a extração a frio do executável único. A segunda e a terceira reutilizam apenas a extração. Os caches da aplicação e a caixa de teste são recriados. O cache de arquivos do Windows pode sobreviver à primeira abertura.
- Duas contas fictícias no domínio reservado `laboratorio.invalid`. Uma começa com 10.000 mensagens na Entrada, a outra com 160. Há quatro mensagens não lidas no total. A conversa de 110 mensagens se distribui entre Entrada e Enviados, com alteração de assunto, respostas, imagens e anexos. Há assuntos semelhantes sem vínculo, um PDF sintético e um arquivo de 12 MiB.
- Servidor IMAP/SMTP controlado por loopback e TLS. O cliente anterior usa sessões PREAUTH por conta na máquina descartável. O nativo autentica com senha de ensaio e verifica o certificado efêmero por impressão SHA-256. Os tempos de conexão local não estimam latência de um provedor externo.
- A preparação do perfil descartável anterior ocorre antes de iniciar o Editor. Na versão nativa a primeira gravação das contas protegidas entra no trecho de ativação. Por isso, o tempo dessa ativação inclui trabalhos diferentes e não serve para projetar o tempo habitual de autenticação.

### Sequência e janelas

| Etapa | Trabalho e verificação | Janela para a mediana |
|---|---|---|
| Relatórios | Editor sem correio por 5 minutos | Últimos 30 segundos |
| Segundo plano | Iniciar as duas contas, confirmar selo 4, entregar uma mensagem após 1 minuto, confirmar selo 5 e completar 5 minutos | Últimos 30 segundos |
| Entrada | Exibir a primeira página com a caixa já em 10.001 itens, rolar e pesquisar Parecer | Do 5º ao 20º segundo da lista |
| Conversa | Abrir o histórico, expandir e rolar | Do 5º ao 20º segundo após abrir |
| Composição | Abrir o parecer e o PDF, criar mensagem, anexar 12 MiB e descartar | Do 5º ao 20º segundo com o compositor aberto |
| Retorno | Repetir 30 vezes a abertura da caixa, a leitura, o fechamento e a volta a Relatórios. Aguardar 60 segundos | Últimos 30 segundos |

Os picos abrangem a etapa completa, inclusive as transições. O pico de segundo plano inclui o início da sincronização. O de Entrada inclui rolagem e pesquisa. Na janela da mediana de conversa, as duas versões expandem um cartão e mostram a barra de resposta. Depois dessa janela o nativo também expande o histórico completo e abre o editor de resposta em linha. Esse trabalho extra entra no pico nativo da conversa. O de composição inclui a abertura do PDF e o descarte. O de retorno inclui os 30 ciclos. A primeira ativação da caixa e a abertura da conversa são cronometradas separadamente da estabilização.

Os marcos de tempo observam a interface de cada cliente. No anterior, a janela integrada informa a lista e confirma uma pasta de ao menos dez mil itens na base local. A abertura da conversa termina quando a aba de mensagem fica ativa. No nativo, a lista tem ao menos uma linha com contêiner visual e o histórico precisa conter o cartão solicitado. Em ambos, a expansão e a rolagem ocorrem depois desses marcos. A comparação inclui a espera pela sinalização de cada aplicativo e o trabalho adiado até o primeiro acesso. É distinta de medir a latência isolada do servidor ou o tempo até o último pixel renderizado.

O cronômetro da conversa inclui uma leitura de resumo por UID em `LocalizarNaEntradaAsync`, além da validação normal de `AbrirAlvoAsync`. O roteiro usa essa consulta adicional para localizar a mensagem sintética antes de selecionar o cartão. As duas revisões nativas usam o mesmo roteiro.

### Como a coleta atribui consumo

O coletor acompanha a árvore do PID criado para a rodada, identifica cada processo pelo par PID e instante de criação, registra o pai e a origem relativa do executável e mantém o vínculo se um lançador intermediário sair. Inclui os processos do [WebView2](https://learn.microsoft.com/en-us/microsoft-edge/webview2/concepts/process-model) da sessão. O script, o servidor, o shell da máquina virtual e os programas independentes ficam fora da árvore.

O intervalo nominal é de 250 ms. A [estrutura PROCESS_MEMORY_COUNTERS_EX2](https://learn.microsoft.com/en-us/windows/win32/api/psapi/ns-psapi-process_memory_counters_ex2) fornece os dois números de memória. A soma de `PrivateWorkingSetSize` mede páginas físicas privadas residentes. A soma de `PrivateUsage` mede memória privada comprometida, inclusive a parte que pode estar fora da RAM. Cada soma é dividida por 1.048.576 para obter MiB. Páginas compartilhadas não entram como custo privado. A CPU usa a variação do tempo de usuário e núcleo de todos os PIDs, dividida pelo tempo observado e pelo número de processadores lógicos.

Para cada cenário, a mediana de cada rodada é calculada antes de obter a mediana das rodadas. O adicional do correio subtrai a referência sem correio da própria rodada. O pico mostrado é o maior valor observado nas três execuções. A diferença é o valor nativo menos o anterior, em unidades físicas e em porcentagem do anterior. Quando a base é zero, a variação percentual não é definida.

O método não atribui memória de processos compartilhados de sistema ou de GPU externa à árvore. Processos e picos mais curtos que o intervalo de coleta podem escapar. O número de processos é um indicador auxiliar. O critério de RAM considera a árvore inteira, inclusive o aumento dentro do Editor. A inspeção de objetos vivos no nativo usa referências fracas e uma coleta explícita apenas depois do fim do intervalo medido.

## Contraprova com servidor independente

O [GreenMail 2.1.18](https://greenmail-mail-test.github.io/greenmail/) foi executado em Java no Windows Sandbox, somente com os serviços IMAPS e SMTPS disponíveis em loopback. O Editor usou o transporte MailKit. Após a saída do cliente .NET, o cliente IMAP da biblioteca padrão do Python abriu novas conexões em modo de leitura. Esse ensaio exercitou um servidor independente do simulador das medições. Nenhum serviço de e-mail público participou.

| Conta de ensaio | Pasta | Mensagem | Cópias encontradas |
|---|---|---|---:|
| Ana | Enviados | Parecer com PDF | 1 |
| Bia | Entrada | Parecer com PDF, lido e sinalizado | 1 |
| Bia | Enviados | Resposta | 1 |
| Ana | Entrada | Resposta com referência ao parecer | 1 |

As duas submissões SMTP concluíram sem reenvio. O cliente recuperou a edição protegida, confirmou o PDF baixado byte a byte e desfez a cópia intacta. Uma cópia alterada com o mesmo tamanho e data foi preservada. O ensaio cancelou a exportação de duas formas, antes de iniciá-la e após o progresso confirmar o primeiro cartão. Em ambos os casos o destino ficou sem PDF final. A exportação seguinte incluiu os dois cartões do histórico. A evidência está em `artifacts/correio-evidencias/greenmail/cancelamento-intermediario`.

O primeiro teste revelou divergência de tamanho. O servidor informou 983 octetos para uma parte MIME de 842 octetos. A diferença de 141 octetos correspondia exatamente ao cabeçalho MIME daquela parte. O teste repetido com o transporte corrigido confirmou o fim do corpo e a igualdade do anexo. Os registros ficam em `artifacts/correio-evidencias/greenmail`, incluindo o diagnóstico anterior, o resultado conferido pelo segundo cliente e o histórico sintético.

## Verificação do instrumento

Na primeira série de três execuções por versão, a árvore inteira passou de 559,93 para 141,96 MiB privados em segundo plano. As 19.260 amostras foram válidas. Os dois clientes receberam a mensagem de teste e atualizaram o selo. Essa série, em `artifacts/correio-evidencias/medicoes`, teve privilégios elevados. A Central do Windows ficou indisponível e a exposição da janela variou. Os números servem ao diagnóstico do instrumento.

Duas tentativas da terceira execução nativa foram interrompidas com interação na janela. Ficaram fora do cálculo em `interacao` e `interacao-2`. A repetição ocorreu com a janela além do limite direito do monitor virtual, preservando o tamanho e a escala. As 349 observações do estado da janela registraram a mesma posição externa, sem minimização ou entrada adicional. O laboratório passou a aplicar essa condição igualmente aos dois clientes.

O [Windows App SDK 1.8](https://github.com/microsoft/WindowsAppSDK/blob/release/1.8-stable/dev/Common/Security.IntegrityLevel.h#L15) considera elevado o processo com nível de integridade alto, mesmo se a conta já estiver sem privilégios de administrador. A sonda executada na máquina descartável reduziu apenas a própria integridade, de 12.288 para 8.192. O cliente WinUI então confirmou suporte aos [avisos de aplicativos autocontidos](https://learn.microsoft.com/en-us/windows/apps/package-and-deploy/self-contained-deploy/deploy-self-contained-apps#dependencies-on-additional-msix-packages) sem instalar pacotes.

A primeira verificação nesse contexto gerou um identificador positivo, consultou a Central de Notificações do Windows e conferiu que o aviso privado continha a chave opaca da chegada. Não continha endereço de e-mail ou número de processo. Ao entregar a chave ao manipulador do Editor, a mensagem de UID 10.001 apareceu no histórico. O cliente externo IMAP confirmou as contagens e a preservação de palavra-chave desconhecida. O registro dessa verificação está em `artifacts/correio-evidencias/avisos/privado-sem-elevacao`.

### Ação do Windows e diferença de privilégios

Em três sessões de teste do convidado, a automação de acessibilidade encontrou o aviso privado, expandiu o banner e acionou **Abrir conversa**. O Shell de WDAGUtilityAccount está elevado e iniciou uma segunda instância. Essa instância não recebeu o conteúdo de ativação. As três tentativas ficaram arquivadas em `artifacts/correio-evidencias/avisos/acionamento-wdag`, fora das medições. A limitação afeta a prova do clique completo nesse ambiente.

| Condição do processo de ativação no convidado | Resultado |
|---|---|
| Iniciado pelo Shell elevado | A API não ofereceu suporte ao registro |
| Nova cópia com privilégios comuns, integridade média | Registro aceito. A espera pelos argumentos expirou com HRESULT 0x800705B4 |
| PID de ativação preservado, integridade reduzida apenas na sonda | Registro aceito. Mesma expiração |

O [código da API](https://github.com/microsoft/WindowsAppSDK/blob/release/1.8-stable/dev/AppNotifications/AppNotificationManager.cpp#L84) aguarda o argumento que a ativação COM deve entregar. As duas intervenções no processo secundário foram exclusivamente diagnósticas, sem alteração do Editor, de contas ou de permissões na estação.

Em uma sessão interativa de integridade média, a prova complementar usou uma identidade de aplicativo exclusiva do laboratório, definida por `SetCurrentProcessExplicitAppUserModelID`. Um cliente local chamou [INotificationActivationCallback::Activate](https://learn.microsoft.com/en-us/windows/win32/api/notificationactivationcallback/nf-notificationactivationcallback-inotificationactivationcallback-activate) no servidor do executável de teste. A chamada produziu exatamente um evento `NotificationInvoked`. O Editor abriu a mensagem esperada. O teste removeu o aviso e o registro exclusivo. O botão visual não foi localizado a tempo nessa rodada, portanto o resultado comprova o callback e o destino. O registro está em `artifacts/correio-evidencias/avisos/ativacao-com/eventos.txt`.

Na máquina descartável, o roteiro equivalente confirmou a ativação com o identificador dinâmico `NotificationGUID` criado pelo Windows App SDK para o caminho temporário do executável. Ambos os processos estavam em integridade média. O cliente 7756 recebeu o argumento real de **Abrir conversa** pela entrada padrão, conferiu o registro local e chamou `Activate`. O processo 7856, já aberto, recebeu exatamente um evento, exibiu a mensagem de UID 10.001 e encerrou o registro sem erro. Não restaram processos órfãos. O histórico do próprio aplicativo confirmou novamente a privacidade do aviso. O ensaio consultou somente o registro do seu executável e os avisos da sua identidade de teste.

Os registros dessa rodada estão em `artifacts/correio-evidencias/avisos/callback-convidado`. A prova separada pelo destino direto está em `destino-0628`. A ativação por API com os dois processos comuns está validada. Permanece a limitação do acionamento visual pelo shell elevado da Sandbox.

## Medição intermediária com avisos do Windows

A comparação intermediária usou o Editor 8.7.11 e uma cópia de desenvolvimento do 9.0.0 anterior ao ajuste de leitura das chegadas e da conversa. Houve três rodadas válidas para cada cliente. As 19.614 amostras foram aproveitadas. As 2.182 observações de janela confirmaram a posição fora da tela, sem minimização ou alteração da última entrada. A Central do Windows confirmou o aviso privado em todas as três rodadas nativas.

| Indicador | 8.7.11 | 9.0.0 intermediário |
|---|---:|---:|
| RAM física privada em repouso | 544,90 MiB | 149,38 MiB |
| Faixa observada | 542,79 a 562,52 MiB | 144,38 a 152,68 MiB |
| Adicional sobre Relatórios | 401,10 MiB | 7,38 MiB |
| Memória privada comprometida | 844,94 MiB | 264,18 MiB |
| CPU de toda a árvore | 0,0468% | 0,0079% |
| Processos | 14 | 8 |
| Entrega até o selo atualizado | 3.737 ms | 354 ms |
| Primeira lista utilizável | 478 ms | 741 ms |
| Abertura da conversa | 566 ms | 961 ms |
| Retorno depois de 30 ciclos | 551,72 MiB | 276,77 MiB |

Nessa compilação, a chegada de uma mensagem já solicitava 75 envelopes da Entrada de Ana. A primeira exibição da pasta trouxe outros 75. O código de monitoramento e a operação de abertura pediam independentemente a primeira página da mesma conta. A aplicação passou a consultar a faixa de UIDs recebida. A abertura de conversa também passou a verificar o histórico de forma progressiva.

Os tempos de acesso não incluem o mesmo preparo prévio. Na referência, antes da conversa, já haviam sido baixadas 10.272 seções e 20.707.598 bytes. No cliente intermediário, as 16 leituras foram prévias parciais com 660 bytes somados. Nas amostras próximas ao primeiro acesso, a busca de prévias começou depois de a lista ficar utilizável. As tabelas, a identificação dos executáveis e os registros integrais dessa revisão ficam em `artifacts/correio-evidencias/medicoes-windows-intermediaria`.

### Crescimento detectado ao repetir 180 aberturas

O diagnóstico prolongado da versão intermediária encontrou crescimento contínuo no processo principal. A queda em repouso após os 30 ciclos iniciais escondia esse comportamento. A tabela usa as medianas dos blocos de 30 e distingue a RAM física do compromisso privado. Os dados vêm de `retencao.json` da mesma pasta de evidências.

| Ciclos | RAM da árvore (MiB) | RAM do Editor (MiB) | Comprometida do Editor (MiB) | Gerenciada (MiB) | Identificadores |
|---|---:|---:|---:|---:|---:|
| 1–30 | 263,45 | 192,76 | 309,45 | 12,06 | 1.914 |
| 31–60 | 285,02 | 214,30 | 371,30 | 12,28 | 2.033,5 |
| 61–90 | 294,14 | 223,78 | 430,87 | 11,64 | 2.132,5 |
| 91–120 | 298,48 | 228,23 | 482,68 | 12,22 | 2.262,5 |
| 121–150 | 310,52 | 239,64 | 538,53 | 11,76 | 2.393 |
| 151–180 | 316,16 | 245,33 | 592,84 | 12,10 | 2.492,5 |
| Após 60 s | 318,22 | 247,81 | 614,51 | 12,24 | 2.551 |
| Após coleta | 299,75 | 229,34 | 592,04 | 7,72 | 2.496 |

O contador de objetos GDI permaneceu em 51 e o de USER encerrou em 52. As duas referências de página e as duas listas de histórico ainda vivas após 60 segundos desapareceram com a coleta. A memória gerenciada e esses contadores isolados não explicam o crescimento observado. Essa revisão falhou no critério de estabilização, mesmo com a redução da RAM em segundo plano.

Nos últimos 60 ciclos, a tendência linear por ciclo no processo do Editor foi de +4,04 identificadores, +1,76 MiB de compromisso privado e +0,24 MiB de RAM física. A duração mediana de um ciclo nos seis blocos ficou entre 1,92 e 2,08 s, já incluído um segundo de espera programada. O último bloco terminou em 2,01 s, sem piora contínua nos tempos.

## Diagnóstico de memória no Windows Sandbox com e sem GPU virtual

A revisão seguinte corrigiu dois acúmulos de identificadores. A troca entre módulos passou a reutilizar os controladores de material da janela. A prévia de PDF passou a usar um dispositivo compartilhado. A contagem de identificadores estabilizou nas repetições de 180 ciclos descritas a seguir. Ainda havia crescimento da memória privada comprometida no processo do Editor na máquina virtual.

### Como as variantes foram comparadas

O ensaio variou somente a configuração gráfica do Windows Sandbox dentro de cada par. Em Windows 11 x64 compilação 26100, a primeira sessão usou a GPU virtual padrão. A segunda incluiu `<vGPU>Disable</vGPU>` na configuração descartável. O [Windows Sandbox usa o renderizador por software WARP quando a GPU virtual está desativada](https://learn.microsoft.com/en-us/windows/security/application-security/application-isolation/windows-sandbox/windows-sandbox-configure-using-wsb-file). A estação manteve as próprias preferências. As duas sessões usaram 8 GiB configurados, 20 processadores lógicos, energia equilibrada, escala de 150%, tema claro, área interna da janela de 1.052 × 618,67 unidades lógicas fora da área interativa e dados sintéticos. As verificações mantiveram desativadas a rede externa e as integrações com o computador.

Os testes de diagnóstico usaram a conta padrão do convidado, que possui nível de integridade alto. Confirmaram o recebimento da mensagem, o selo e a resolução do destino. A prova de entrega pela Central do Windows em integridade média pertence à comparação principal. Os resultados abaixo são independentes das três repetições de cada versão. O diretório `artifacts/correio-evidencias/diagnostico-grafico` reúne as contagens, as validações de ambiente e os resumos por módulo. O manifesto `hashes.csv` permite conferir esses arquivos.

A sonda contou, no próprio processo, regiões contíguas de exatamente 32 KiB com `MEM_COMMIT`, `MEM_PRIVATE` e `PAGE_READWRITE`. Usou a [consulta de estado das regiões do processo](https://learn.microsoft.com/en-us/windows/win32/api/memoryapi/nf-memoryapi-virtualquery) sem ler o seu conteúdo. Contar regiões evidencia um padrão de alocação. A RAM privada residente e a memória comprometida continuaram a ser obtidas separadamente pelo coletor da árvore.

Uma primeira execução exploratória com 200 ciclos alternou o acesso à caixa e à mensagem, a presença de miniaturas, o material da janela e a posição do Editor. Os 20 ciclos completos acrescentaram 924 regiões de 32 KiB. Os 20 sem miniaturas acrescentaram 943. Com o material da janela fixo, o acréscimo foi de 949. Houve 930 novas regiões em 20 ciclos com a janela na tela e 951 em mais 20 fora dela. Esses blocos sucessivos serviram para selecionar as variantes da contraprova.

### Contraprova em 170 operações

As duas máquinas executaram o mesmo binário instrumentado em uma sequência de 17 blocos de dez operações. Entre a abertura da interface e o encerramento, 81 observações da janela no primeiro ambiente e 83 no segundo confirmaram a posição fora da tela sem minimização. O indicador de último evento de entrada permaneceu constante em cada sessão. A quantidade de regiões privadas de 32 KiB passou de 127 para 3.500 com a GPU virtual e de 3 para 8 com WARP. A diferença de tamanho agregado dessas regiões foi de 105,41 MiB e 0,16 MiB, respectivamente.

| Operação | Variação média de regiões por ciclo com GPU virtual | Variação média com WARP |
|---|---:|---:|
| Abrir a Entrada e voltar a Relatórios | +25,9 | 0,0 |
| Abrir a Entrada, abrir e fechar a mensagem e voltar | +45,8 | +0,3 |
| Alternar o módulo sem construir a página de e-mail nem a faixa | +13,5 | −0,1 |
| Trocar a lista sem carregar prévias | +28,7 | 0,0 |
| Construir a página sem exibi-la | −0,1 | 0,0 |
| Exibir a página vazia sem reconstruir a faixa | +21,8 | 0,0 |
| Abrir e fechar a mensagem na mesma página | +21,3 | 0,0 |
| Abrir a mensagem e trocar módulos sem reconstruir a faixa | +45,1 | +0,1 |
| Repouso final | −0,1 | 0,0 |

### Pilhas de alocação no convidado

Durante os blocos de lista, mensagem, faixa e troca de módulo, o [Windows Performance Recorder](https://learn.microsoft.com/en-us/windows-hardware/test/wpt/wpr-command-line-options) registrou o perfil `VirtualAllocation` na máquina descartável. O processamento local do ETL restringiu a contagem ao PID da cópia de teste. Cada alocação de 32 KiB foi associada à pilha pelo identificador do processo, pelo da thread e pelo carimbo de tempo em unidades de 100 nanossegundos. Os totais contam chamadas. Várias chamadas podem usar a mesma área de memória. A ausência de liberação observada se limita à janela registrada.

| Eventos do rastreamento completo | GPU virtual | WARP |
|---|---:|---:|
| PID da cópia de teste | 7752 | 7576 |
| Alocações de 32 KiB | 1.004 | 29 |
| Pilhas com correspondência exata | 1.004 | 29 |
| Pilhas que passaram por igd10um64xe.dll | 986 | 0 |
| Pilhas que passaram por igd10um64xe.dll e dwmcorei.dll | 977 | 0 |
| Alocações sem liberação correspondente observada | 983 | 4 |

No convidado com GPU virtual, 977 chamadas passaram por `win32u.dll`, `d3d11.dll`, `igd10um64xe.dll`, `d3d11.dll` e `dwmcorei.dll`. As 977 permaneceram sem liberação correspondente durante o trecho. O segundo convidado carregou `d3d10warp.dll` e não carregou o módulo gráfico da Intel. A diferença localiza a maior parte do crescimento residual nesse caminho de composição gráfica virtualizado. O resultado se aplica ao caminho de renderização observado nessa VM.

A duração do rastreamento incluiu partes de ciclos diferentes nas duas máquinas. Para conferir a conclusão com exatamente as mesmas operações, a análise restringiu os eventos aos 46 ciclos completos de 13 a 58. Foram 966 pedidos de 32 KiB em 41,550 s com GPU virtual e 27 em 44,837 s com WARP. Houve 940 e 0 pilhas com os dois módulos gráficos, respectivamente.

Também foram verificadas as chamadas de todos os tamanhos com `MEM_COMMIT`. A sonda somou as páginas de 4 KiB solicitadas no período, descontou solicitações duplicadas e retirou as páginas liberadas antes do fim do intervalo. Os resultados abaixo incluem apenas as páginas observadas durante o recorte. Uma página pode pertencer a uma região criada anteriormente, e os componentes podem reutilizar ou liberar as páginas depois do trecho. Esses totais não medem o crescimento líquido da memória privada nem comprovam vazamento.

| Páginas ainda sem liberação observada no recorte | GPU virtual (MiB) | WARP (MiB) |
|---|---:|---:|
| Driver Intel | 30,57 | 0,00 |
| WinUI | 15,98 | 10,76 |
| Texto em DirectWrite | 4,59 | 5,26 |
| Renderização por software | 2,34 | 7,11 |
| Direct2D | 2,30 | 2,40 |
| PDF do Windows | 1,38 | 1,30 |
| Conjunto de todas as pilhas | 76,04 | 40,70 |

As linhas de módulos mostram os grupos principais. Cada pilha entrou em um único grupo, priorizando os módulos gráficos específicos sobre o WinUI. Os outros grupos e os eventos de liberação estão nos arquivos `intervalo-alinhado-*.json`. O resumo inclui apenas chamadas da cópia do Editor, sem conteúdo de mensagens ou endereços de memória.

### Repetição independente dos 180 ciclos

Uma segunda verificação retomou a sonda de 180 ciclos sem as alterações dos ensaios de componentes ou o rastreamento ETW. Os 1.074 arquivos da entrada, incluindo o executável e o gerador das mensagens de teste, foram conferidos por SHA-256. A extração dos arquivos do Editor começou com a pasta vazia nas duas sessões. As leituras desse par são do processo principal, em MiB, com amostragem a cada 250 ms. Houve 213 observações válidas da janela com a GPU virtual e 187 com WARP, todas sem minimização e sem entrada do usuário. Cada intervalo indica a mediana de 30 retornos a Relatórios. As duas últimas linhas são leituras pontuais da mesma rodada.

| Ciclos | RAM com GPU virtual | RAM com WARP | Comprometida com GPU virtual | Comprometida com WARP | Identificadores com GPU virtual | Identificadores com WARP |
|---|---:|---:|---:|---:|---:|---:|
| 1–30 | 186,04 | 188,52 | 276,91 | 217,74 | 1.781,5 | 1.522,5 |
| 31–60 | 205,87 | 204,81 | 336,23 | 233,79 | 1.787,5 | 1.539 |
| 61–90 | 218,12 | 208,33 | 393,08 | 235,19 | 1.796 | 1.523 |
| 91–120 | 222,57 | 209,84 | 448,28 | 238,36 | 1.781 | 1.539 |
| 121–150 | 233,16 | 220,99 | 500,64 | 247,78 | 1.807,5 | 1.539 |
| 151–180 | 240,63 | 227,02 | 549,98 | 253,91 | 1.791,5 | 1.541 |
| Após 60 s | 250,61 | 212,34 | 582,29 | 236,82 | 1.765 | 1.505 |
| Após coleta | 228,61 | 212,83 | 556,16 | 238,41 | 1.746 | 1.486 |

Nos 180 ciclos, a tendência linear da memória privada comprometida foi de 1,818 MiB por ciclo com a GPU virtual e 0,241 com WARP. Nos últimos 60 ciclos, a inclinação linear da memória privada comprometida foi de 1,764 MiB por ciclo com a GPU virtual e 0,193 com WARP. Houve 163 e 176 miniaturas de PDF concluídas, respectivamente. As duas execuções abriram o histórico de 110 mensagens, confirmaram a resposta rápida e desenharam o PDF. Depois da coleta diagnóstica, nenhuma referência fraca de página ou de lista de histórico continuava viva. O encerramento deixou zero processos órfãos.

### Verificação na estação

Na sonda isolada da estação com os dados fictícios, os ciclos 21 a 180 tiveram entre 9 e 20 regiões de 32 KiB. A mediana foi 14 e a inclinação linear foi -0,0045 região por ciclo. A mediana dos identificadores foi 1.815. A memória privada comprometida do Editor passou de 367,71 MiB no ciclo 180 a 346,36 MiB após 10 s de repouso e a 324,12 MiB depois da coleta. Após a coleta explícita não havia referências vivas a páginas ou listas. O roteiro da estação usou esperas menores que o do convidado. Essa execução verifica o comportamento das regiões de 32 KiB fora da máquina virtual. Não permite concluir que a memória permanecerá estável em outras cargas ou durações. Seus valores não entram no comparativo de RAM das versões.

### Integridade e limites da contraprova

O custo do caminho gráfico virtualizado permanece incluído nas medições com GPU virtual. Os números de WARP pertencem a um ensaio isolado e não substituem nenhum valor da linha de base. A aceleração do Windows permaneceu inalterada na estação e no produto. Somente a VM de diagnóstico usou a opção de desativar a GPU virtual.

| Material da verificação | SHA-256 |
|---|---|
| Executável de 170 operações | `c59d86adab3b41ebafc2bc333ceb58593351f64ef092a0b5dd0b0acea58a17cb` |
| Executável dos 180 ciclos | `69cda9246fb14f842e8ab1ae870a6211a26d2b5d68dd53037d02a48bb76ed40d` |
| Manifesto de entradas dos 180 ciclos | `8d00b0af1a75b0533f373177eac9c4737624cae54ee569ef4a46e03944165e1a` |
| ETL da GPU virtual | `ad7c90c63090c9ef06f98a132b0e3f6093764cc41c909dd969a48bdaaf50eb77` |
| ETL com WARP | `a034c8560d12fd086d271adaa7a94f66a1d723ffd3a73504f3f6ecee11afcb51` |
| Contadores da estação | `a34f5b2edb08c69bfc4683bb3a244c8c06cd2921786e3d68e0f557a54534ddaf` |

## Interface na janela do Editor

O teste de interação teve três execuções independentes no Windows Sandbox a 150%, com 26 capturas por execução. Estão em `artifacts/correio-evidencias/capturas`, nos diretórios `matriz-claro`, `matriz-escuro` e `matriz-contraste`. Cada diretório contém um inventário SHA-256, as etapas da janela, o resultado do autoteste e a conferência do servidor. As imagens e os movimentos do ponteiro ficaram fora das medições de memória.

- Nos temas claro e escuro, a janela ativou `DesktopAcrylicBackdrop`. O alto contraste do sistema foi habilitado somente na máquina descartável e restaurado no final. A página detectou a preferência e não pediu o acrílico. A primeira execução revelou baixo contraste da imagem institucional no cabeçalho. A correção passou a escolher a variante da arte pela luminosidade do fundo.
- Na largura intermediária de 975 DIPs, o ponteiro revelou a ação de etiqueta na linha. O seletor distinguiu a categoria herdada da responsabilidade direta. O ensaio editou uma mensagem e depois três em lote. A área ampliada para 1.547 DIPs permitiu conferir também o rótulo `Etiquetas · Equipe A +2` na faixa, além das marcas da lista e do cartão.
- A faixa de seis anexos incluiu dois homônimos. A rolagem apresentou as duas miniaturas de imagem e o PDF. O teste verificou a liberação dos recursos fora da faixa visível e a abertura da imagem ampliada.
- O leitor recuperou o texto do HTML truncado. A sonda confirmou a ausência do script e da ponte para o aplicativo. Registrou uma imagem externa bloqueada e nenhuma tentativa de requisição pelo navegador ou pelo carregador de imagens.
- O teclado do convidado abriu a pesquisa por Ctrl+F e Ctrl+K. Esc fechou o campo, Enter abriu os resultados e Ctrl+W fechou a aba. Uma interrupção programada do IMAP permitiu verificar a indicação de falha e a reconexão.
- Uma segunda sessão IMAP leu 10.001 e 160 mensagens nas respectivas entradas e 54 enviadas em cada conta. Confirmou a alteração em lote e a preservação da palavra-chave desconhecida. As três rodadas terminaram sem processos órfãos.

As rodadas adicionais de `busca-avancada` e `contraste-logo-previas` têm 28 imagens cada. Confirmaram que Enter em **Palavras e filtros** apresentou os resultados de Parecer e que Ctrl+W fechou a nova aba. A última imagem de Entrada em largura estreita confirmou visualmente a nova arte e as prévias. A execução inteira com prévias fez 11 pedidos parciais de até 1.536 bytes, retornando 500 bytes no total e 121 no maior trecho. Somados aos demais pedidos de corpo, houve 23 leituras e 20.463 bytes. O ensaio equivalente anterior teve 12 leituras e 19.963 bytes. São números da caixa fictícia nessa sequência de redimensionamentos e interações.

### Troca de tema com a caixa aberta

A revisão das 06h28 UTC manteve os itens da caixa durante a troca de tema e ao restaurar a preferência anterior. As rodadas `matriz-titulo-escuro` e `matriz-titulo-contraste` incluem 30 capturas cada. O teste confirmou novamente as etiquetas, as miniaturas, o bloqueio da imagem externa, a recuperação da conexão e a navegação por teclado.

| Tema do Editor | Alto contraste do Windows | Tema dos botões nativos | Menor contraste observado |
|---|---|---|---:|
| Claro | Desligado | Light | 16,19 |
| Escuro | Desligado | Dark | 12,59 |
| Ambos | Ligado | Legacy | 16,29 |

Os arquivos `contraste-titulo.csv` mostram as leituras individuais de minimizar, maximizar e fechar. Em cada captura de 1.603 × 1.000 pixels a 150%, a medição comparou o fundo local em (x − 16, 35) com o pixel de maior contraste em uma área de 21 × 23 pixels centrada em (x, 35). A coluna x contém o centro de cada glifo. A razão usa a luminância relativa das cores em sRGB. Em alto contraste, a marca e os três botões ficaram claros sobre o cabeçalho escuro nas duas escolhas de tema.
