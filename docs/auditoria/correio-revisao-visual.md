# Revisão independente do e-mail no Editor 9

Em 26/12/2026, a revisão usou Windows x64, .NET 10 e WinUI 3. Os dados de teste, contas e mensagens são fictícios. A compilação e os perfis ficaram em diretórios temporários separados. O servidor de laboratório aceitou conexões locais em `127.0.0.1`.

As evidências ficam em `artifacts/correio-evidencias/auditoria-interface/`. Em `editor/` estão capturas e resultados do Editor 9.0.0 em Release, com os caminhos locais omitidos dos arquivos JSON. Em `sonda/` estão medições de controles WinUI em uma janela de ensaio com dados sintéticos. A sonda usa o fundo alternativo dos pincéis acrílicos ao capturar e substitui a carga de miniaturas por uma amostra local.

## Ponteiro, teclado e destino dos comandos

Na revisão independente, o teste enviou eventos de teclado e ponteiro no Windows Sandbox a 150%, com o Editor em nível de integridade médio. O programa instrumentado registrou o identificador das mensagens fictícias em cada ação. O diretório local `artifacts/correio-evidencias/gestos` contém o relatório, 21 capturas e a relação de hashes. Duas rodadas finais passaram pelas 22 etapas e pelas quatro verificações de encerramento.

| Gesto | Falha que o ensaio procurou | Resultado observado |
| --- | --- | --- |
| Clique secundário e teclado | Agir na linha já selecionada em vez da linha sob o ponteiro | Etiquetas abriu no item apontado. A tecla de contexto e Shift+F10 respeitaram o foco. A segunda sessão IMAP confirmou o destino. |
| Arrastar ao Arquivo | O contêiner da pasta bloqueava a entrega ao controle da lista | Com 9999 selecionada, apenas a mensagem de origem 9940 foi movida. A releitura conferiu o Message-ID na pasta de destino. |
| Dois cliques na mesma posição | A barra de abas apareceu e o segundo clique atingiu 10001 | A aba, o foco e a seleção ficaram em 9999. Cliques rápidos em duas posições diferentes e Enter continuaram a escolher as respectivas mensagens. |
| Segundo clique durante a consulta | Um aviso sumiu e a linha 9941 passou a ocupar a posição do primeiro clique | Com o servidor atrasado em 2,8 s, a seleção voltou a 9999 ainda durante a espera e permaneceu assim após a resposta. |
| Rolagem e troca de pasta | Um contêiner reciclado podia exibir marcas da linha anterior | As duas rodadas registraram 66 e 67 reciclagens. Meus processos exibiu os selos corretos. Ao voltar, nenhum número permaneceu na linha errada. |

O WinUI emitiu dois eventos `ItemClick` quando o segundo toque alcançou outro item. Uma simulação separada de 40 combinações conferiu também a entrega de `DoubleTapped` antes ou depois do segundo clique, inclusive sobre um rascunho vizinho. A simulação cobre a ordem dos eventos e complementa a prova nativa.

### Nova conferência com menos linhas fora da tela

O roteiro repetiu os gestos depois de reduzir a reserva de controles do WinUI e preservar a árvore de pastas durante atualizações sem mudanças. Em cada rodada, o Editor representou 450 mensagens em 394 linhas. A lista manteve 15 ou 16 contêineres nas extremidades. Três percursos de ida e volta provocaram 87 reciclagens na rodada normal e 84 na rodada com atraso de 2,8 segundos. A seleção, os selos das duas linhas de **Meus processos** e a remoção dos selos ao voltar à Entrada ficaram corretos.

As duas atualizações sem mudança nas pastas preservaram a árvore, o contêiner de Arquivo e a seleção. O botão de ação rápida de 24 × 24 DIP apareceu por ponteiro e por foco, aceitou clique e Enter e deixou de interceptar cliques depois de oculto. A conferência por outra sessão IMAP identificou a mensagem 10001 como destino da etiqueta e a 9940 como a única movida ao Arquivo. Na outra conta permaneceram 160 mensagens. Os 19 arquivos com hashes conferidos ficam em `artifacts/correio-evidencias/gestos-lotes`.

### Posição no histórico e conteúdo após o salto

Uma ordem de rolagem enviada ao primeiro item anunciou a posição certa por alguns milissegundos. A medição posterior dos cartões trouxe a lista de volta ao final. A linha do tempo mostrou que a consulta IMAP já havia terminado. A primeira execução de **Expandir todas** em uma leitura nova reproduziu o problema. Uma aba já utilizada podia ocultar a falha. Em outro teste, o salto para **Novas mensagens** deixou células com a altura provisória e sem texto.

A expansão agora prende o início antes de acrescentar os cartões. O clique no aviso reconecta a lista ao bloco pronto e restaura a direção da chegada. Em cada ordem, a roda levou aos dois extremos de uma conversa com 110 mensagens. Enquanto o leitor estava na mensagem antiga, a posição variou menos de 0,001 DIP em 4,262 s com as recentes no fim e 3,524 s com as recentes no topo. O clique exibiu o novo corpo nas duas ordens. A conversa seguinte voltou a exibir a última mensagem.

As 13 etapas desta verificação específica estão em `artifacts/correio-evidencias/gestos-historico/ordens`. Os 27 arquivos conferidos incluem as provas anteriores à correção em `salto` e `antes`. As duas rodadas de 22 etapas da lista são anteriores ao ajuste de leitura.

O autoteste do Editor agora aciona a primeira expansão antes de reutilizar qualquer aba. Uma prova adicional, no meio da lista com as recentes no topo, detectou um deslocamento de 28 DIP causado por **Carregar mais recentes**. O cabeçalho conserva o espaço que ocupava enquanto o aviso já oferece acesso à chegada. Na repetição de `correio-historico`, o teste confirmou a posição antes do clique e o texto do novo cartão depois dele em ambas as ordens. Na primeira expansão ficaram sete cartões materializados para 110 mensagens. As imagens e o registro de execução estão em `gestos-integrados/ancoragem`.

## Seleção e etiquetas

| Falha reproduzida | Correção | Verificação |
| --- | --- | --- |
| Uma etiqueta comum a três mensagens mudava para o traço no primeiro clique e conservava um segundo visto. A remoção ficava vazia. | A caixa nativa concentra a marca. Só uma distribuição inicialmente parcial aceita o traço. | Em `sonda/seletor-auditoria-lote-antes.png.auditoria.txt` e `sonda/seletor-auditoria-lote-100-Light-r1.png.auditoria.txt`, compare a transição de Equipe B e a chave de remoção. |
| Dois responsáveis homônimos da mesma conta pareciam iguais. | A chave aparece abaixo dos nomes repetidos e faz parte do nome acessível. O identificador da caixa acompanha o item ao filtrar. | `editor/claro/lote.png` e `editor/escuro/lote.png` mostram as duas chaves de Fiscalização. O ensaio estreito usa a largura de 375 DIP. |
| O campo de pesquisa tinha raio de 10 DIP. Ao buscar sem resultados, deslocava-se verticalmente 117 DIP. | O campo segue o raio padrão de 4 DIP. O painel conserva a altura inicial durante a busca. | Nas cinco escalas, a coordenada vertical do campo permaneceu igual ao filtrar, esvaziar e limpar a busca. Os arquivos `sonda/*.png.auditoria.txt` registram as coordenadas. |

O cenário optativo `correio-seletor` percorreu as opções com foco de teclado, cruzou o limite entre responsáveis e categorias, voltou ao campo de busca, alternou as três situações possíveis de uma etiqueta mista e preservou a proposta depois da rolagem e da pesquisa sem acentos. O catálogo tinha 1.505 opções e sete a nove caixas realizadas na abertura. O teste contou os contêineres que entraram na fila de reciclagem. Os arquivos `editor/*/ensaio.txt` e `historico/*/seletor.txt` registram as contagens.

O cenário `correio-interacoes` rodou na mesma sessão, antes e depois de `correio-seletor` em execuções distintas. Verificou a primeira ação do menu de contexto, o estilo comum do menu, a alteração no servidor local, a escolha da conta no filtro de **Meus processos**, a volta após abrir a conversa e a pesquisa livre. Consulte `editor/*/autoteste.json`, `editor/*/interacoes.txt`, `editor/*/etiquetas.png` e `editor/*/escolher-analista.png`.

O ensaio complementar em `historico-inicial/homonimos-ana.png` e `historico-inicial/homonimos-ana.txt` usou uma cópia do Editor com instrumentação temporária. Foram inseridas duas etiquetas de nome Fiscalização na mesma conta de laboratório. As chaves `fiscal1` e `fiscal2` ficaram visíveis na tela de **Meus processos**, e os nomes acessíveis identificaram etiqueta, chave, tipo e conta. A verificação aguardou a atualização da lista ao alternar a busca para Equipe A.

## Lista, leitura e anexos

| Escala do XamlRoot | Tema | Área da sonda em DIP | Linhas completas da lista | Elementos dentro dos limites |
| --- | --- | --- | --- | --- |
| 100% | Claro | 1.100 × 650 | 6 | 29 |
| 125% | Escuro | 1.040 × 630,4 | 5 | 29 |
| 150% | Claro | 1.250 × 720 | 7 | 29 |
| 175% | Claro | 1.100 × 680 | 6 | 29 |
| 200% | Escuro | 1.024 × 660 | 6 | 29 |

Os arquivos `sonda/limites-interacao-cores-*` mostram os dois cartões, o selo de protocolo, os controles internos e os anexos. A estrela e o atalho de etiqueta mediram 24 × 24 DIP, com raio de 4 DIP. A sonda simulou a entrada e a saída do ponteiro, conferiu que o atalho invisível não recebia cliques, moveu o foco de teclado para o atalho e acionou uma vez a ação via UI Automation. A altura da mensagem permaneceu constante em cada escala.

A avaliação de contraste usou os pincéis finais opacos de texto e fundo dos selos. Foram 4.096 combinações de RGB em passos de 17 por canal, cinco cores do catálogo fictício e a cor alternativa para uma entrada inválida. A menor razão medida foi de 4,952 no tema claro e 7,340 no escuro. O ensaio cobre os selos coloridos. A revisão do alto contraste conferiu no código a troca para recursos do sistema. Não houve mudança nas configurações de acessibilidade do computador.

A lista de 10.000 mensagens realizou 9 controles no início, 34 ao chegar ao fim e 38 no retorno. A faixa com 250 anexos começou com quatro controles e duas imagens. A navegação por Próximo, setas, End e Home atingiu os arquivos esperados. Depois de liberar a faixa, restaram zero itens e zero miniaturas. Consulte `sonda/virtual-150-r1.png.log`, `sonda/muitos-150-r2.png.log` e `sonda/muitos-cancelar-150-r2.png.log`.

## Abertura de uma conversa extensa

A lista media os painéis vazios antes da montagem dos cartões e antecipava conteúdo em excesso. Em `PaginaCorreio.Conversa.cs`, a estimativa de 128 DIP vale apenas enquanto o painel aguarda a montagem. O método que insere o cartão retira a estimativa para que a altura final seja a do conteúdo. Um painel devolvido à fila de reciclagem volta a ter a estimativa.

Na sonda a 150%, com 1.140 × 680 DIP e 110 mensagens sintéticas com anexos, a revisão mediu a primeira chamada de `CompositionTarget.Rendering` depois de atribuir a coleção. Contar apenas a conclusão do lote de animações produzia uma medida prematura ao desativar movimento. O ensaio anterior ao ajuste registrou 887 ms e 19 cartões realizados. Duas repetições com a estimativa registraram 126 e 116 ms no primeiro quadro e 8 cartões depois da espera. As três chegaram ao fim da lista e retornaram à primeira mensagem. Consulte `sonda/efeitos-controlado-4.png.log`, `sonda/efeitos-128d-5.png.log` e `sonda/efeitos-128d-6.png.log`. Os tempos dependem da carga da máquina e descrevem a sonda local.

Na cópia instrumentada do Editor com IMAP local, a conversa curta teve uma única mensagem e a longa teve 110, com mensagens enviadas e recebidas. Ao trazer mais antigas, o cartão de índice 0 passou ao índice 30 e continuou no topo. Sua posição vertical passou de 28 para 0 DIP, retirando do topo o botão de carregamento. O foco de teclado foi mantido ao recolher, expandir e carregar as anteriores. Após o encaixe, o excesso de altura medido nas células foi de 0 DIP. Consulte `historico-inicial/historico.txt` e as capturas `historico-inicial/antes-da-insercao.png` e `historico-inicial/apos-insercao.png`.

A seguir, duas execuções com o mesmo desenho dos cartões compararam a reserva para rolagem do `ItemsStackPanel`. Com a redução de `CacheLength` de 4 para 1, o maior número de cartões realizados nas etapas medidas passou de 27 para 12. Os registros estão em `historico-inicial/historico.txt` e `historico-cache1/historico.txt`. As contagens medem quantos controles foram montados. O consumo de memória do processo é medido separadamente.

O ensaio também mostrou que, após o corpo assíncrono chegar, a lista podia parar 122 DIP antes do fim. Isso escondia as ações da última mensagem e podia indicar indevidamente que a leitura estava longe das mensagens recentes. A correção usa a ancoragem vertical nativa do visor conforme a ordem da conversa. Uma mensagem única conserva a leitura no início.

Ao compactar os cartões recolhidos, a menor altura medida na mesma conversa passou de 130 para 72,67 DIP. O primeiro desenho compacto deixou o número do processo fora do cabeçalho ao voltar de uma largura de 490 DIP, em escala de 150%. Veja a falha em `historico-compacto-1/restaurada.png`. A revisão reservou espaço para o arredondamento das medidas em pixels. O teste agora confere os quatro limites de cada selo dentro do cabeçalho, com tolerância de 1 DIP. As capturas corrigidas estão em `historico/claro/restaurada.png` e `historico/escuro/restaurada.png`.

O cenário optativo `correio-historico` abriu uma mensagem isolada, depois uma conversa com 110 mensagens no IMAP local. Criou uma resposta fictícia em Enviados e entregou seu resumo à página. A primeira janela de 30 mensagens passou a 31, a 61 ao buscar as anteriores e a 111 ao expandir o histórico. A última mensagem ficou inteira após o carregamento do corpo, tanto no topo como no fim. O teste conferiu o foco no botão ao recolher e reabrir o cartão, e a posição da mensagem ao inserir as anteriores. Ao expandir todas, o teste aguardou os corpos e complementos da primeira tela e conferiu o início da conversa. Nessa etapa, foram montados 20 cartões no tema claro e 16 no escuro. Consulte `historico/*/ensaio.txt` e `historico/*/historico-completo.png`.

### Repetição com uma resposta em edição

A nova rodada executou `correio-historico`, `correio-seletor` e `correio-interacoes` nessa ordem em escuro e em ordem inversa em claro. Quando uma conversa com três mensagens ganhou um quarto item durante a escrita de uma resposta, o teste preservou a mesma instância do editor, seu texto, a mensagem respondida e o foco. As capturas estão em `regressao/*/ramo-confirmado.png`.

Na expansão para 111 mensagens, a lista tinha nove cartões montados no tema escuro e oito no claro no momento da amostra. O seletor de 1.505 opções abriu com 12 caixas no escuro e 14 no claro. A quantidade de elementos criados varia com a janela e o momento da captura. Consulte `regressao/*/ensaio.json`, `regressao/*/historico.txt`, `regressao/*/seletor.txt` e `regressao/*/interacoes.txt`.

## Marca institucional em alto contraste

A captura `artifacts/correio-evidencias/capturas/matriz-contraste/captura-entrada-menor.png` revelou a marca com cores escuras sobre fundo escuro. A revisão passou a escolher a arte pela luminância do fundo indicado pelo Windows. Em um controle WinUI a 150%, a prova isolada executou o cálculo de `AcompanharContrasteDaMarca` e usou os SVGs da aplicação com entradas de acessibilidade simuladas. As 18 transições escolheram o recurso esperado, inclusive ao restaurar o tema comum. Os arquivos `marca/*.png.log` registram cada troca.

No fundo `#202020`, a razão de contraste calculada para o nome do município passou de 1,02 para 14,87 e para a palavra Projetos de 1,99 para 10,12. Em fundos personalizados de luminosidade intermediária, essas duas artes têm um limite. Em `#808080`, por exemplo, a melhor das duas chega a 2,45 para Projetos. Os cálculos em `marca/contraste.tsv` usam as cores de preenchimento dos SVGs. A prova isolada manteve as configurações do Windows intactas. A revisão da captura de alto contraste em `artifacts/correio-evidencias/capturas/contraste-logo-previas/captura-entrada-menor.png`, na rodada wm8-c do laboratório, confirmou a marca clara no Editor 9.0.0 sobre fundo escuro.

## Processo no assunto e retorno à escrita

Uma cópia instrumentada do Editor 9.0.0 executou o fluxo de composição com pastas temporárias e duas revisões de um rascunho no IMAP local. A prova manteve a janela fora da tela, contou as solicitações de ativação e verificou o foco lógico dos controles WinUI. A transferência do primeiro plano do Windows não foi medida. O cenário adicional `correio-selo-auditoria` existe apenas nessa cópia de ensaio.

O selo abriu a pasta correta a partir de E-mail, Relatórios e Processos. A criação de uma segunda pasta com o mesmo número após a primeira visita ao acervo reproduziu uma falha. O diálogo reconhecia a escolha, mas o módulo descartava a pasta nova, ainda ausente da lista carregada anteriormente. Consulte `selo-em-edicao/antes.txt`. Com a correção, o Editor atualizou o acervo ao detectar o caminho ausente. As provas nos dois temas confirmaram a pasta selecionada após a leitura, o foco ao cancelar e a preservação do rascunho ao retornar ao e-mail.

Ao mudar o assunto com uma escolha em andamento, a confirmação anterior perdeu a validade. O novo número sem pasta gerou um aviso e manteve a mensagem em edição. Somente a alteração do assunto gerou nova revisão. A sonda conferiu o identificador da mensagem, o assunto e o corpo do original MIME recuperado do servidor e comparou o assunto e o identificador do envelope IMAP. Consulte `selo-em-edicao/*/ensaio.txt`, `selo-em-edicao/*/opcoes.png` e `selo-em-edicao/*/sem-pasta.png`.

### Distribuição dos controles

A 150%, a janela passou por 23 larguras úteis entre 335,33 e 1.105,33 DIP em cada tema. A tabela soma controles visíveis em cada medida. O mesmo botão pode participar de várias medidas.

| Região | Medições no claro | Medições no escuro | Controles visíveis por largura |
| --- | ---: | ---: | ---: |
| Comandos de escrita | 209 | 209 | 6 a 11 |
| Formatação | 280 | 280 | 6 a 24 |
| Assunto e processo | 37 | 37 | 1 a 2 |

A menor largura medida foi 30 DIP, assim como a menor altura. As 1.052 medições não registraram sobreposição horizontal, glifos fora dos limites nem rótulos de comandos truncados. A linha do assunto manteve apenas o campo quando tinha menos de 420 DIP. Ao perder espaço, o selo devolveu o foco ao campo de texto. As capturas e medidas por largura estão em `selo-em-edicao/*/janela-*.png` e `selo-em-edicao/*/medidas.txt`.

O trilho principal teve 15 botões de módulo habilitados, um selecionado e nenhum realce adicional de interação. A conferência abrangeu o estado inicial, a abertura temporária e o retorno ao modo compacto, nos dois temas. Consulte `selo-em-edicao/*/barra.png`, `selo-em-edicao/*/barra-aberta.png` e `selo-em-edicao/*/barra-restaurada.png`.

## Controles nativos da janela

Nos arquivos `artifacts/correio-evidencias/capturas/matriz-escuro/captura-entrada-menor.png` e `artifacts/correio-evidencias/capturas/matriz-claro/captura-entrada-menor.png`, a barra do sistema desenhou os glifos de minimizar, maximizar e fechar em preto nos dois temas. A amostra usou o fundo mais frequente em uma região de 20 × 21 pixels de cada glifo. A razão calculada do preto sobre o verde escuro ficou entre 1,59 e 1,63. Com branco sobre esses mesmos fundos, o cálculo vai de 12,89 a 13,21. A tabela de referência está em `marca/contraste-titulo.tsv`.

Na cópia WinUI com o ajuste de `AppWindow.TitleBar.PreferredTheme`, foram 30 verificações com tema inicial claro e 30 com tema inicial escuro em E-mail, Relatórios e Processos. Ao alternar entre claro, escuro e padrão, a barra acompanhou o tema efetivo da página. Nas 12 verificações com o sinal de alto contraste simulado, a barra voltou a `Legacy`. O foco permaneceu no botão do módulo nas 60 verificações. Consulte `titulo/claro.txt` e `titulo/escuro.txt`. As imagens `titulo/*-foco-barra*.png` mostram o realce adicional de um botão que recebeu foco explícito de teclado.

Na captura nativa com `PrintWindow`, a sonda conferiu o processo e a posição fora da área de trabalho antes de registrar a janela de 2.400 × 1.397 pixels. Em cada amostra de 20 × 21 pixels, o cálculo compara a cor mais frequente do fundo com a mais clara ou escura do glifo. O Windows desenhou os três símbolos em branco sobre o fundo escuro, com contraste de 13,91 a 14,12, e em preto sobre o claro, com contraste de 18,59 a 18,94. O fundo varia com o material da janela. Consulte `titulo/janela-escuro.png`, `titulo/janela-claro.png` e `titulo/contraste-nativo.tsv`. O cenário `correio-historico` passou nas duas execuções.

## Janela de escrita

A captura do painel XAML omitia os controles nativos de **Escrever e-mail**. Com `PrintWindow` restrito à janela destacada do processo de laboratório, a imagem `escrita/antes-escuro.png` mostrou a barra clara acima do conteúdo escuro. A janela estava fora da tela e em segundo plano. O Windows esmaece o título e os botões nesse estado.

A barra nativa agora acompanha o tema efetivo do painel e volta ao modo do sistema em alto contraste. A prova em `escrita/ciclo-de-janelas.txt` abriu seis janelas de escrita vazias. Houve 42 verificações de tema, foco no assunto e ausência de gravação, incluindo 12 com alto contraste simulado. Para cada janela, o teste solicitou uma atualização de cor após o fechamento e conferiu que o controle fechado ignorou o pedido. A sonda não encontrou nenhum dos seis painéis nas referências fracas após a coleta forçada. A coleta fez parte apenas dessa medição.

Nas capturas `escrita/janela-escuro.png` e `escrita/janela-claro.png`, de 1.245 × 937 pixels a 150%, o sistema desenhou o fundo do título em `#202020` e `#F3F3F3`, respectivamente. Os glifos da janela **inativa** atingiram razões de 3,60 a 3,74 no escuro e 2,71 a 2,80 no claro. Consulte `escrita/contraste-da-barra.tsv`. A prova não alterou o tratamento de janela inativa do Windows, nem colocou a janela em primeiro plano.

### Gravação automática

Na prova de controle com a barra original do sistema, quatro mudanças de tema dispararam `RichEditBox.TextChanged`. A sessão sinalizou uma edição e o IMAP atribuiu outro UID após a espera de 4,6 s, embora o texto simples e o HTML continuassem iguais. O registro `escrita/alteracao-visual-antes.txt` compara a serialização do documento e os identificadores ao primeiro rascunho salvo. O campo `uid=False` indica que a revisão mudou.

Com a comparação do conteúdo na troca de tema, o Editor preservou o UID após a mesma espera. A mudança de assunto, a aplicação de negrito sem editar o texto e a primeira digitação após a troca de tema geraram as revisões esperadas. A conferência incluiu o HTML do MIME retornado pelo IMAP e a atualização da dica após o evento de edição do assunto. Foram 51 verificações em cada execução, incluindo o retorno após escolher uma pasta e o lote abaixo. Os registros estão em `escrita/ensaio-claro.txt` e `escrita/ensaio-escuro.txt`.

### Lote de arquivos

Na janela com um anexo, a sonda incluiu 24 arquivos de texto de uma só vez. O evento `VectorChanged` da lista contou 324 inserções e 24 reinícios. Ao remover um arquivo, os totais subiram para 348 e 25. A sonda recuperou o MIME do IMAP local e conferiu nomes, ordem e conteúdo de cada anexo. Consulte `escrita/lote-antes.txt` e `escrita/lote-antes.png`. A medição de bytes usa `GC.GetTotalAllocatedBytes` do processo durante a operação. Ela inclui alocações concomitantes e exclui a memória nativa do WinUI.

Com a inserção de cada cartão uma vez, a sonda mediu 24 inserções, sem reinício da lista. Remover um item preservou os demais cartões. Tanto o modelo quanto a cópia no servidor mantiveram os arquivos restantes na ordem original. As medidas de tempo e alocação são amostras locais de uma execução por condição.

| Execução | Tempo do lote | Alocação gerenciada | Inserções | Reinícios |
| --- | ---: | ---: | ---: | ---: |
| Claro antes do ajuste | 696 ms | 7.909.384 bytes | 324 | 24 |
| Claro após o ajuste, `escrita/lote-claro.txt` | 172 ms | 2.612.808 bytes | 24 | 0 |
| Escuro após o ajuste, `escrita/lote-escuro.txt` | 190 ms | 2.373.136 bytes | 24 | 0 |

### Lista de anexos durante a escrita

A conferência do contador usou 25 arquivos entre 1 byte e 1 MiB. Em cada tema, a sonda conferiu 15 larguras externas de janela, de 350 a 1.350 DIP, a 150%. Com o contador visível, couberam dois cartões a 350 e 535 DIP, seis a 830 DIP e dez a 1.350 DIP. Essas larguras incluem a moldura da janela. Em 535 DIP, por exemplo, a largura da lista foi de 450,7 DIP. Os nomes longos aparecem abreviados e a dica conserva o nome completo.

O botão abriu a lista dos 25 anexos e permitiu voltar sem gravar. Ao remover o segundo, o foco continuou no botão e a legenda visível e o nome acessível passaram a indicar 24 arquivos. O teste comparou a ordem, os nomes e todos os bytes com o MIME do servidor. Ao reduzir o total de dois para um, o contador desapareceu e o foco voltou ao corpo. A retirada do último arquivo recolheu a faixa. Confira `contador/*/janela.png`, `contador/*/faixa-350.png`, `contador/*/conferir.png` e `contador/*/ensaio.txt`.

Na coleta imediata após cinco fechamentos, permaneceram vivas duas referências fracas no claro e quatro no escuro. A prova estendida repetiu 12 ciclos por tema, aguardou o processamento das últimas notificações e verificou os painéis de escrita e os botões de contagem. Ao fim, nenhuma das 24 referências por tema permaneceu viva. Consulte `contador/*/doze-janelas.txt`.

### Cor aplicada pelo autor

Uma segunda regressão apareceu ao aplicar cor de fonte antes da troca de tema. Sobre o primeiro trecho do texto de laboratório, o WinUI substituiu o vermelho `#B11132` pela cor padrão, conservando o realce `#C4DBCF`. Após 3,95 s, o servidor já tinha outra revisão sem a cor escolhida. O comportamento apareceu nos dois sentidos da troca. As capturas e os trechos de HTML sintético estão em `cores/antes-escuro/cores.txt`, `cores/antes-claro/cores.txt` e `cores/antes-claro/cores-alternado.png`.

Separar o tema da folha do tema da janela preservou as cores e o histórico de edição. Após a primeira edição, a folha mantém sua aparência enquanto os comandos seguem a escolha de tema do aplicativo. Na reabertura de HTML, o editor prepara o controle antes de inserir o conteúdo formatado. A cor automática usada para leitura precisa se distinguir de uma cor explícita da mensagem. Conferi visualmente se o parágrafo sem estilo permanecia legível e verifiquei que o HTML gravado não recebia a cor da interface.

Em cópia isolada do Editor, cada tema inicial passou por quatro ensaios de 26 verificações, num total de 208. Usei vermelho sobre fundo claro, preto ou branco explícito com realce, fonte Consolas e reabertura de uma cor neutra no tema oposto. Todos incluíram negrito, um parágrafo comum e uma edição após a reabertura. A alternância de tema preservou o identificador da revisão, inclusive após a espera da gravação automática. Uma alteração de texto gerou nova revisão. Verifiquei a mensagem MIME no servidor de ensaio antes e depois da edição, além de Desfazer e Refazer. O caso de fonte não aplica cor explícita.

As capturas e os registros estão em `cores/*/cores-reaberto.png`, `cores/*/familia-reaberto.png`, `cores/*/neutra-outro-tema-reaberto.png`, `cores/*/cores.txt`, `cores/*/familia.txt`, `cores/*/neutra.txt` e `cores/*/neutra-outro-tema.txt`. Cada diretório indica o tema inicial.

### Cores iguais à cor de leitura

Antes da correção, o texto branco sobre o verde `#185A3D` aparecia certo no tema escuro e perdia o branco ao salvar. No tema claro, a mesma condição retirava o preto sobre o realce `#C4DBCF`. A sessão de laboratório reproduziu o defeito inserindo HTML pela rotina de colagem e atribuindo a cor diretamente ao RichEdit. O original MIME conserva apenas o realce nos registros `cores/antes-escuro/colagem.txt` e `cores/antes-claro/colagem.txt`. Os registros de gravação bem-sucedida nesses arquivos indicam que o servidor aceitou a mensagem.

Na revisão, o editor associa uma cor de exibição próxima à escolha explícita quando esta coincide com a cor de leitura. O HTML recebe o RGB exato escolhido pelo autor. A prova repetiu a inserção de HTML e executou a ação do seletor de cores. A mensagem recuperada do servidor conservou os dois estilos e deixou intactos os parágrafos ao redor. O comando **Cor automática** retirou só a cor da fonte e **Desfazer** recuperou a escolha anterior. Os resultados estão em `cores/escuro/colagem.txt` e `cores/claro/colagem.txt`. O teste não leu nem alterou a área de transferência do usuário.

### Digitação depois de colar HTML ou inserir uma tabela

O RichEdit deixava o intervalo inserido selecionado. Em ambos os temas, colar dois parágrafos depois de “Antes” e continuar a escrever substituía os dois parágrafos pela palavra nova. A seleção ia da posição 6 até a 20. Com o ajuste, o cursor ficou na posição 20, a tecla acrescentou texto e Desfazer retirou só o acréscimo. Os registros estão em `cursor/antes-escuro/colagem.txt`, `cursor/antes-claro/colagem.txt` e `cursor/tabela-inicial-*/colagem.txt`.

Com uma tabela de duas linhas e duas colunas entre os parágrafos “Antes” e “Fim”, a primeira digitação também substituía toda a seleção. O MIME recuperado no laboratório ficou sem células. A gravação indicada como bem-sucedida no registro confirma o recebimento dessa versão pelo servidor. As evidências estão em `cursor/tabela-inicial-*/tabela.txt`, `cursor/tabela-inicial-*/tabela-antes.png` e `cursor/tabela-inicial-*/tabela-digitada.png`.

Depois do ajuste, o editor conservou o foco e posicionou o cursor na primeira célula. Nos dois temas, a digitação gravou “Item A” na primeira das quatro células com os parágrafos ao redor intactos. Desfazer manteve a grade vazia. Refazer recuperou o conteúdo editado. Consulte `cursor/escuro/tabela.txt`, `cursor/claro/tabela.txt`, `cursor/escuro/tabela-digitada.png` e `cursor/claro/tabela-digitada.png`.

Em tema escuro, o texto digitado imediatamente após a inserção aparecia preto sobre fundo cinza-escuro. A nova tabela recebe a cor de leitura da folha. Na captura escura, a razão de contraste do preenchimento do texto passou de 1,30 para 16,10. Na clara, a medida permaneceu em 17,22. A medição em `cursor/contraste.csv` usa a maior razão entre a cor do fundo e as cores de pelo menos quatro pixels no interior do trecho, excluindo bordas e cursor. O HTML do servidor conservou a fonte sem impor a cor da interface ao destinatário.

## Regressão no conjunto integrado

Na cópia com a paleta, o cursor e a tabela corrigidos, repeti as 208 verificações de formatação e os dois fluxos de 25 anexos. Conferi a persistência das mensagens no servidor de laboratório e a integridade dos 24 arquivos restantes depois da remoção. A faixa manteve a altura de 80 DIP nas larguras ensaiadas. Veja `integrado/*/anexos.txt`, `integrado/*/faixa-350.png`, `integrado/*/faixa-830.png` e `integrado/*/faixa-1350.png`.

Os três cenários de histórico, seletor e interações passaram em duas ordens. Na abertura do seletor havia nove caixas no escuro e doze no claro. No histórico expandido com 111 mensagens havia nove cartões montados no escuro e oito no claro. Com uma resposta em andamento, o editor manteve o texto e o foco na chegada da quarta mensagem. Os registros estão em `integrado/*/regressao.json`, `integrado/*/seletor.txt`, `integrado/*/historico.txt` e `integrado/*/interacoes.txt`.

Na captura inicial do ramo de quatro mensagens, uma transição ainda deixava três cartões quase transparentes. Repeti a prova com a lista, o painel de leitura e a página em sequência. Após a transição, a lista de 994,7 × 514,7 DIP mostrava o fim da primeira mensagem e as outras três completas. A posição foi de 73,3 DIP, o limite inferior. A volta ao topo e ao fim preservou o foco da resposta, que manteve altura de 196 DIP. Os resultados são iguais nos dois temas. Em `integrado/*/ramo/coluna400.csv`, a coluna Visiveis conta os pixels com alfa acima de 64 em x = 400. Em cada tema, a contagem passou de 123 na primeira captura para 726 com a lista estabilizada. Veja também `integrado/*/ramo/ensaio.txt`, `integrado/*/ramo/ramo-0-leitura.png`, `integrado/*/ramo/ramo-4-leitura.png` e `integrado/*/ramo/ramo-4-pagina.png`.

Ao repetir a abertura e o fechamento da janela de escrita doze vezes por tema, quatro das 24 referências fracas continuavam vivas após 2,73 s de espera e coletas. Uma segunda prova, sem instrumentação no seletor de cores, identificou individualmente os painéis e botões a cada seis fechamentos. Nos dois temas, após 18 janelas e mais de onze segundos em repouso, ainda havia duas referências vivas, ambas da última janela. Todas as anteriores tinham sido liberadas. Essa prova acompanha objetos gerenciados e não mede a memória privada do processo. Consulte `integrado/*/memoria.txt`.

Repeti as 18 aberturas e os fechamentos com o retorno do foco à lista de mensagens. No escuro, as 36 referências já tinham sido liberadas antes da transferência de foco. No claro, o painel e o botão da última janela ainda estavam vivos após 11,84 s de inatividade. Na primeira coleta após o retorno à lista, 670 ms depois, todos tinham sido liberados. Nos dois temas, as 36 referências continuaram livres após entrar em Relatórios e voltar para E-mail. Não houve acúmulo progressivo de painéis nessa sequência. Consulte `integrado/*/memoria-retorno.txt`.

A conferência dos 478 arquivos C#, XAML e de projeto de Pmvni.App e Pmvni.Correio está em `integrado/conferencia-fontes.txt`. Na cópia usada para observar o retorno e os cartões, 474 arquivos eram idênticos. As diferenças nos quatro restantes permitiam chamar os ensaios, registrar medidas, evitar a ativação do Editor e manter as janelas de escrita fora da tela.

## Movimento e transparência

Em `artifacts/correio-previa/editor-normal-005839/movimento.txt`, as cinco notificações de término do lote de animação do histórico ficaram entre 331 e 459 ms, com duração programada de 285 ms. A notificação depende também da carga da interface. Em `artifacts/correio-previa/editor-reduzido-005928/movimento.txt`, 54 efeitos foram suprimidos e nenhum iniciado. São execuções instrumentadas do Editor. O autoteste comum desativa os efeitos controlados pelo aplicativo. Os controles do WinUI ainda podem executar suas próprias transições. No menu de contexto o teste integrado conferiu o estilo compartilhado e o uso de `AcrylicBrush` quando o sistema permitia transparência.

## Separação entre prévia e aplicativo

Na prévia interativa, a desativação de todo o trilho de módulos realçava também os glifos inativos. A captura posterior `artifacts/correio-previa/editor-verificacao-010004/interativa.png` mostra somente o módulo ativo marcado. Essa desativação fazia parte da preparação da prévia. O código do Editor manteve o comportamento da navegação principal.
