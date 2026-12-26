# E-mail nativo · interface e acessibilidade

Ensaios de 26/12/2026 no Editor de Relatórios PMVNI 9.0.0, Windows x64, .NET 10 e WinUI 3. Todas as mensagens e identidades foram inventadas. O Editor usou duas contas de laboratório, servidor local em `127.0.0.1` e diretórios exclusivos em TEMP para dados e kit. O programa de ensaio dos controles não abre contas. Os caminhos abaixo são relativos à raiz do repositório. As capturas e os registros são artefatos locais da validação.

## O que verificar na tela

- Na Entrada, o ponto e o texto em negrito identificam mensagens não lidas. A seleção usa fundo verde nos temas claro e escuro. O painel sem mensagem selecionada oferece pesquisa pelo atalho Ctrl+K, busca avançada e pesquisas salvas.
- O responsável aparece em uma etiqueta arredondada com ícone de pessoa. As categorias usam o ícone de etiqueta. Uma corrente na lista e a palavra **herdada** no cartão distinguem a origem. O botão **Etiquetas** fica junto aos selos. Tanto o botão como os selos abrem a edição. Uma mensagem sem marca mostra **Adicionar etiqueta** no cartão e um atalho na linha ao passar o ponteiro ou receber foco pelo teclado.
- Os cartões exibem o nome da pasta da conta. Quando o nome difere do caminho do servidor, a dica preserva o caminho original. O número do processo tem a mesma apresentação usada em Alvarás.
- Na janela de escrita, um único número de processo reconhecido no assunto ganha o mesmo selo à direita. Tab leva do assunto ao selo e Enter abre o processo. A pesquisa de pastas só começa ao acionar o botão.
- Com o cartão recolhido, a faixa de etiquetas ocupa o espaço entre o autor e a hora quando cabe inteira. Na largura menor, aparece logo abaixo do remetente. A prévia dá lugar aos nomes dos anexos quando o texto ainda não chegou. O assunto da conversa continua na dica do autor.
- Os anexos ficam em uma faixa de 56 DIP, com nome, tamanho, miniatura ou tipo do arquivo, menu de ações e acesso a **Salvar no processo**. Quando há mais anexos do que espaço, aparecem os controles de avanço e retorno. A faixa também aceita as setas, Home, End e Shift com a roda do mouse.

O cenário integrado em `artifacts/correio-previa/editor-normal-004518/` cobre Entrada, conversa, seletor de etiquetas, resposta rápida, pesquisa e ajustes nos dois temas. As capturas `entrada-1066.png`, `leitura-850.png` e `leitura-600.png` mostram a passagem de três para dois e um painel. As capturas posteriores do ensaio de escala já incluem o número do processo conforme Alvarás.

## Uso de espaço e escalas

Na janela integrada com escala de 150%, a área cliente de 1.585 × 923 unidades independentes de pixels (DIP) reservou 1.507 × 799 DIP para o e-mail na Entrada. A lista tinha 733 DIP de altura. Abrir a segunda aba consumiu 40 DIP. Com 1.051 × 654 DIP de área cliente, a Entrada manteve três painéis e 464 DIP de lista. Os números estão em `artifacts/correio-previa/editor-normal-004518/medidas.txt`.

O programa de ensaio carregou os XAML da página e do cartão e os estilos do produto numa janela de teste fora da tela. A escala da janela permaneceu em 150%. O teste aplicou a escala somente ao conteúdo hospedado em `DesktopWindowXamlSource` e verificou `XamlRoot.RasterizationScale` antes de capturar. Os dois temas passaram nas 31 verificações de posição e tamanho por escala. A amostra de 1.000 × 620 DIP mostrou cinco linhas completas de mensagens com prévia e quinze de navegação lateral.

| Escala conferida | PNG em claro e escuro | Largura solicitada no ensaio estreito | Verificações aprovadas na leitura estreita |
| --- | --- | --- | --- |
| 100% | 1.000 × 620 | 399 DIP | 28 de 28 |
| 125% | 1.250 × 775 | 380 DIP | 28 de 28 |
| 150% | 1.500 × 930 | 399 DIP | 28 de 28 |
| 175% | 1.750 × 1.085 | 415 DIP | 28 de 28 |
| 200% | 2.000 × 1.240 | 375 DIP | 28 de 28 |

Os registros em `artifacts/correio-previa/limites-atual-<escala>-Light.png.log`, `limites-atual-<escala>-Dark.png.log` e `limites-atual-estreito-<escala>.png.log` acompanham os PNGs. O ensaio estreito usa um nome longo de responsável e dois cartões no painel de leitura. A verificação permite um DIP de arredondamento. Confere a altura da faixa de anexos e a posição dentro de cada cartão, inclusive abaixo da área visível por rolagem. Textos longos podem ser abreviados com reticências. Em outra amostra de 494 DIP de lista, as mesmas mensagens ocuparam cinco linhas completas na apresentação padrão e oito na compacta, conforme `efeitos-1.png.log` e `efeitos-2.png.log`.

## Contraste das etiquetas e iniciais

O cálculo leu os coeficientes de `CoresEmail.Paleta` e os pares dos avatares em `EstiloEmail.cs`. Reproduziu a mistura e o truncamento de cada canal para 8 bits. Para cada uma das 16.777.216 entradas RGB por tema, comparou as luminâncias relativas sRGB do texto e do fundo opaco do selo. A razão foi calculada com a soma de 0,05 a cada luminância, dividindo a maior pela menor.

| Par de cores | Menor razão observada | Entrada ou par correspondente |
| --- | --- | --- |
| Texto do selo em tema claro | 4,952144 para 1 | `#FFFFFF` |
| Texto do selo em tema escuro | 7,277434 para 1 | `#FEFEFE` |
| Iniciais dos nove avatares | 5,654354 para 1 | `#FCDCD0` e `#8C4029` |

O roteiro local `artifacts/correio-previa/Contraste.mjs` produziu `contraste.txt`. O cálculo cobre os pares definidos pelo código. Não mede o conteúdo do e-mail, as bordas, os efeitos do monitor, os fundos translúcidos nem as cores escolhidas pelo usuário para alto contraste.

## Marca da Prefeitura em alto contraste

No teste com fundo escuro do Windows Sandbox, o cabeçalho exibia a arte para fundo claro. A leitura do nome era difícil. Agora o Editor compara a luminância da cor de janela do Windows com o ponto em que os verdes das duas artes têm o mesmo contraste. Usa a versão mais legível para **Projetos**, mantém as dimensões e volta a usar a arte do tema quando o alto contraste é desativado.

Em fundo `#202020`, a razão de contraste do nome passou de 1,02 para 14,87, e a de **Projetos** passou de 1,99 para 10,12. A captura original está em `artifacts/correio-evidencias/capturas/matriz-contraste/captura-entrada-menor.png`. A verificação com alto contraste real está em `artifacts/correio-evidencias/capturas/contraste-logo-previas/captura-entrada-menor.png`.

Um controle WinUI isolado realizou 18 trocas com cores simuladas, incluindo o retorno ao tema normal. Em fundos personalizados de luminância intermediária, as duas artes existentes têm limites. Em `#808080`, o maior contraste possível para **Projetos** é 2,45 para 1. A tabela de cores e os registros do ensaio ficam em `artifacts/correio-evidencias/auditoria-interface/marca/`.

## Botões da janela principal

Na captura no tema escuro, os símbolos de minimizar, maximizar e fechar estavam pretos sobre um fundo escuro. A razão de contraste variava de 1,59 a 1,63. Em sistemas compatíveis, o Editor sincroniza [PreferredTheme da barra nativa](https://learn.microsoft.com/en-us/windows/windows-app-sdk/api/winrt/microsoft.ui.windowing.appwindowtitlebar.preferredtheme?view=windows-app-sdk-1.8) com o tema efetivo da página. O alto contraste devolve o controle ao Windows, com o valor original `Legacy`.

O auditor executou 60 verificações no Editor com temas iniciais claro e escuro, trocas com a página aberta e retorno ao padrão do sistema em E-mail, Relatórios e Processos. As 60 preservaram o foco lógico. As 12 em alto contraste simulado retornaram a `Legacy`. A prova anterior de alto contraste real da marca ocorreu antes deste ajuste dos botões.

Para confirmar o resultado visual, o auditor usou `PrintWindow` na própria janela de teste, fora da tela e identificada pelo processo. Na imagem estabilizada de 2.400 × 1.397 pixels, os três símbolos eram brancos no tema escuro, com contraste entre 13,91 e 14,12, e pretos no tema claro, com contraste entre 18,59 e 18,94. O fundo translúcido pode mudar em outra área de trabalho. Os registros `claro.txt`, `escuro.txt`, `contraste-nativo.tsv` e as imagens `janela-claro.png` e `janela-escuro.png` estão em `artifacts/correio-evidencias/auditoria-interface/titulo/`. O levantamento inicial está em `artifacts/correio-evidencias/auditoria-interface/marca/contraste-titulo.tsv`.

## Processo no assunto da janela de escrita

A interpretação do assunto é a mesma usada para anexos. Duas referências ao mesmo número, mesmo com zeros à esquerda, geram um selo. Datas e referências a processos distintos deixam o campo livre. O clique abre um destino único, permite escolher entre pastas homônimas ou avisa qual protocolo não pôde ser aberto. O editor de mensagens pode continuar aberto sobre outros módulos. O cartão e o comando de salvar anexos permanecem vinculados à página de e-mail.

Os 18 casos de `DestinoProcessoCorreioTestes` usaram processos inventados. Verificaram seleção, cancelamento, referência ausente, troca de página ou de pasta raiz durante a ação, edição do assunto com consulta pendente e a escolha ou criação de outro destino ao salvar anexos.

No programa de ensaio do painel, 25 verificações de layout e interação e 52 verificações de limites passaram. A linha do assunto permaneceu com 32 DIP. Com um processo de seis dígitos, mais de 900 caracteres e escalas de 100%, 125%, 150%, 175% e 200%, o campo conservou pelo menos 320 DIP nas medidas com selo. Abaixo de 420 DIP úteis, o selo cedeu toda a largura ao campo e a edição recebeu o foco se ele estava no botão. Também foram conferidos a abertura da resposta em linha em uma janela da mesma largura e o estado do rascunho após o cancelamento. O ensaio do painel acionou o botão pelo provedor de automação e usou um destino simulado.

Em `artifacts/correio-previa/assunto-final/`, os registros são `Painel.txt`, `limites.txt` e `testes.log`. As imagens incluem `assunto-teclado.png`, `assunto-ausente.png`, `assunto-destacar.png`, `novo-claro-150.png` e `novo-escuro-200.png`.

Na verificação da dica, os campos **Assunto** e **Para** deixavam de refletir o texto inicial quando o rascunho era preenchido antes de a janela carregar. Ambos agora leem o valor ao carregar e atualizam a mesma dica durante a edição. O ensaio repetiu as 52 verificações de limites e acrescentou quatro por escala, totalizando 72 aprovações em `dicas.txt`. Para um assunto de 940 caracteres, a dica manteve o texto atualizado e limitou a exibição a seis linhas de até 320 DIP.

O provedor interno do controle isolado não expôs os padrões de texto e valor diretamente. Um cliente externo do UI Automation, limitado à janela de teste identificada por processo e posição fora da tela, leu os dois padrões. O campo manteve o nome **Assunto**, o identificador `Correio.Assunto` e conteúdo idêntico nos 39 caracteres iniciais e nos 73 após editar. As comparações estão em `artifacts/correio-previa/assunto-final/UIA.txt`.

No Editor integrado, o primeiro ensaio com uma pasta homônima recém-criada encontrou uma falha. O seletor devolvia a pasta certa, mas a lista de Processos ainda não a conhecia e desfazia a seleção. Ao abrir um destino ausente da lista em memória, a página agora relê o acervo. No segundo ensaio, a pasta continuou selecionada após a leitura. O cancelamento e a mudança de assunto com a escolha ainda aberta preservaram o módulo de origem.

O servidor IMAP local confirmou o assunto no envelope e no MIME do rascunho antes e depois da alteração. Abrir o processo ou cancelar a escolha preservou a revisão. Só a edição do assunto gerou outra revisão. A prova utilizou janelas fora da tela, com foco lógico e registro de pedidos de ativação, sem assumir o primeiro plano do Windows. A reprodução inicial e a verificação estão em `artifacts/correio-evidencias/auditoria-interface/selo-em-edicao/antes.txt` e `artifacts/correio-evidencias/auditoria-interface/selo-em-edicao/claro/ensaio.txt`.

## Foco, seleção e reciclagem

Os ensaios abaixo usam o gerenciador de foco do WinUI e os provedores de automação dos controles. Os registros estão em `artifacts/correio-previa/`.

| Ensaio | Resultado | Registro |
| --- | --- | --- |
| Seleção de uma mensagem e em lote | 11 e 12 verificações aprovadas, incluindo conta, origem herdada, traço sem alteração, pesquisa sem acentos, preservação dos dados e das alterações ao filtrar | `seletor-teste-10.png.txt` e `seletor-lote-teste-10.png.txt` |
| Passagem entre grupos com Tab e setas | Em oito dimensões, o foco passou da pesquisa por dois responsáveis até a primeira categoria. A categoria foi alternada pelo provedor do controle | `seletor-foco-grande-9.png.log` a `-14` e `seletor-foco-lote-15.png.log` a `-16` |
| Lista de 1.505 etiquetas | 27 caixas materializadas de início. Após 80 deslocamentos entre opções, a seta para cima voltou à pesquisa. A seleção continuou após ir ao fim da lista e retornar | `seletor-foco-grande-sequencia-11.png.log` |
| Remoção de filtros | O foco passou ao filtro seguinte e voltou a **Filtros e ordenação** ao remover o último | `filtros-foco-8.png.log` |
| Ajustes em 360, 1.080, 415 e 976 DIP | A mudança de colunas preservou o foco em **Adicionar conta**. Quatro alternâncias de notificações mantiveram o foco e a visibilidade correta das opções | `ajustes-foco-8.png.log` |
| Lista com 10 mil entradas | Seis contêineres materializados no início e dezesseis após ir ao fim e retornar. O primeiro e o último itens apareceram nas respectivas extremidades | `virtual-7.png.log` |
| Atalho em mensagens sem marcas | O alvo de 24 × 24 DIP deixou de aceitar cliques enquanto invisível. A passagem simulada do ponteiro mostrou e ocultou o atalho sem mudar a altura da linha. O foco pelo teclado tornou a exibi-lo e o provedor acionou o botão uma vez | `interacao-10.png.log` |
| Seletor no Editor integrado | A ação do cartão e o atalho da linha abriram o seletor individual nos dois temas. Uma abertura individual e outra em lote em cada tema confirmaram foco na pesquisa e em Equipe A. O provedor alternou essa etiqueta e o teste cancelou o diálogo | `editor-normal-004518/medidas.txt` |
| Faixa com 250 arquivos | De quatro a cinco itens materializados ao abrir. O foco alcançou os destinos previstos com direita, End, esquerda e Home nas cinco escalas. O controle de avanço desativou ao atingir o fim e o de retorno ao voltar ao início | `muitos-<escala>-precisao.png.log` |
| Cancelamento e rolagem | Em uma janela estreita, remover a faixa cancelou dois pedidos em andamento. Nenhum item ou miniatura sobrou. Em outro ensaio, a faixa fora de vista só recebeu imagem depois de rolar até ela | `muitos-cancelar-4.png.log` e `muitos-oculto-5.png.log` |
| Padrão de interface do projeto | 27 testes aprovados | `padrao9.txt` |

A verificação com o ponteiro do Windows em uma Sandbox a 150% confirmou o atalho na linha sob o cursor. A imagem está em `artifacts/correio-evidencias/capturas/ponteiro-claro/captura-etiqueta-rapida.png`. O arquivo `ponteiro.jsonl` na mesma pasta registra a entrada e a saída do ponteiro. Este ensaio ocorreu separadamente da verificação do alvo de 24 DIP.

Com 250 anexos a 125%, a largura inicial de 186 DIP arredondava para 186,4 DIP por item. A extensão total excedia a previsão em 100 DIP. O cálculo atualizado divide o espaço entre os anexos que cabem inteiros e usa um número inteiro de pixels por item na escala atual. A diferença acumulada caiu para 0,0015 DIP a 125% e ficou abaixo de 0,002 DIP nas cinco escalas. Os registros de comparação são `muitos-125-diagnostico.png.log` e `muitos-125-precisao.png.log`.

O programa de ensaio usa imagens de teste. No Editor com o servidor sintético, um PNG e a primeira página de um PDF apareceram na abertura em tema claro e na reabertura em escuro. O cache usa uma cópia independente dos pixels. A miniatura do PDF recebeu o selo de tipo no canto. A conversa com seis anexos inclui dois arquivos CSV de mesmo nome, identificados por **1 de 2** e **2 de 2**, com ações separadas. As capturas são `editor-verificacao-010004/interativa.png` e `editor-verificacao-010004/interativa-escuro.png`. A captura `interativa-analista.png` da mesma pasta mostra responsáveis homônimos distinguidos pela conta no filtro de Meus processos.

Na Sandbox, o ensaio percorreu uma faixa com seis anexos e voltou ao início. Verificou que as imagens fora da área visível deixaram de referenciar a origem e que a primeira reapareceu ao retornar. O evento `miniaturas` em `artifacts/correio-evidencias/capturas/miniaturas-claro/estado.json` registra duas imagens, um PDF, dois homônimos e o resultado da liberação. As capturas `captura-anexos-*.png` acompanham o registro.

Os nomes acessíveis dos dois arquivos `medicoes.csv` contêm **1 de 2** e **2 de 2**. O botão de abertura preencheu toda a região entre a miniatura e o menu, com 136 DIP na amostra larga e 188 DIP na estreita. Os registros são `muitos-ordinal-amplo.png.log` e `muitos-estreito-atingivel.png.log`.

## Ajustes, filtros e pesquisa

O Editor de teste capturou oito estados em cada uma de três áreas úteis, a 150%. As capturas e o arquivo `medidas.txt` estão em `artifacts/correio-previa/editor-normal-012320/`. A variação de contas nos Ajustes usa uma cópia das preferências em memória e inclui uma conta pausada, servidores e endereços longos e um estado sem contas. O alerta de conexão foi provocado pelo ensaio.

| Área útil | Tema | Lista sob o alerta com quatro filtros | Campos de texto inteiros na abertura da busca |
| --- | --- | --- | --- |
| 585 × 552 DIP | Escuro | 504 × 224,7 DIP | 7 de 12 |
| 858 × 596 DIP | Claro | 257,3 × 256,7 DIP | 7 de 12 |
| 1.051 × 646 DIP | Claro | 257,3 × 307,3 DIP | 9 de 12 |

O nome, o endereço e os servidores aparecem por inteiro nas dicas. A tela sem contas apresenta **Adicionar conta** antes da opção de migração. As ações de escolha do analista, pesquisas e imagens autorizadas ficam agrupadas em **Neste computador**. As capturas de 200% em `ajustes-foco-longos-200.png` e `ajustes-foco-vazia-200.png` registram a largura de 390 DIP. Os respectivos arquivos `.png.log` mostram quatro alternâncias das notificações, com foco preservado e opções visíveis somente quando habilitadas. A remoção dos três filtros a 200% devolveu o foco ao comando de filtros, conforme `filtros-foco-todos-200.png.log`.

Com duas colunas e margem para o contorno de foco, a altura do conteúdo da busca caiu de 1.018 para 494 DIP. Com 385,3 DIP úteis, a rolagem vertical caiu de 632,7 para 108,7 DIP. Compare `auxiliares-antes/avancada-1066.png` e `editor-normal-013002/avancada-1066.png`. Na repetição integrada dos três tamanhos, o botão padrão da busca passou a ser **Pesquisar**. A confirmação comum manteve **Cancelar**. Na pasta `editor-normal-013002/`, o arquivo `medidas.txt` registra o botão padrão de cada janela e `pesquisada-*.png` mostra o resultado após invocar o botão pelo provedor de automação.

No programa de ensaio dos controles, a busca em áreas de 808 e 390 DIP de largura percorreu os 16 controles por ordem de Tab em cada uma das cinco escalas. As 160 posições conferidas incluíram a última data, visível ao rolar pelo foco. A seleção parcial de texto no campo **De** foi preservada ao reduzir a largura e restaurá-la. Os registros são `avancada-teclado-<escala>.png.log` e `avancada-estreita-fim-<escala>.png.log`.

No Windows Sandbox, com o foco em **Palavras e filtros**, a tecla Enter pesquisou **Parecer** e abriu a aba com os resultados. Ctrl+W fechou essa aba. A pasta `artifacts/correio-evidencias/capturas/busca-avancada/` contém `captura-busca-avancada.png` e `captura-resultado-avancado.png`.

## Cartões recolhidos

Em conversa longa, a primeira disposição das etiquetas ao lado do remetente deixou o selo **4321/2026** cair sobre a prévia quando o WinUI arredondou a largura da faixa a 150%. A correção reserva dois pixels físicos no cálculo da largura, sem remover o número nem o botão **Adicionar etiqueta**. A captura inicial está em `artifacts/correio-evidencias/auditoria-interface/historico-compacto-1/restaurada.png`. A captura conferida após estreitar e restaurar a janela está em `artifacts/correio-evidencias/auditoria-interface/historico/claro/restaurada.png`.

O ensaio de controles verificou dois cartões em quatro larguras, três conjuntos de marcas e cinco escalas. As 120 medições confirmaram o foco preservado e os limites horizontais e verticais dos selos no cabeçalho. Com 955,3 DIP úteis e escala de 150%, cada cartão recolhido ocupou 72,7 DIP sem prévia e 95,3 DIP com uma linha de prévia. As capturas e os respectivos registros têm os prefixos `cabecalho-adicionar-fim-`, `cabecalho-selos-fim-` e `cabecalho-longo-fim-` em `artifacts/correio-previa/`.

## Trilho da prévia isolada

O bloqueio das outras páginas na prévia chegou a destacar todos os ícones com o fundo que o WinUI aplica aos botões desativados. Na revisão, a cor de fundo dos 16 apresentadores de botão foi `#00FFFFFF`, com opacidade zero nos dois temas. O trilho continuou bloqueado, preservando o destaque do módulo ativo. As capturas `interativa.png` e `interativa-escuro.png`, o registro `interativa-trilho.txt` e as configurações da janela em `pronta.json` estão em `artifacts/correio-previa/editor-verificacao-015705/`. Esta janela ficou fora da tela e foi fechada ao concluir o ensaio. A prévia isolada bloqueia o acesso a pastas de processos. O teste do selo usa uma cópia separada, com pastas fictícias.

## Movimento no Editor integrado

Uma cópia descartável do código em TEMP executou o cenário `correio-visual` duas vezes, com servidores locais independentes de 10 mil mensagens. A janela permaneceu fora da tela. Somente nessa cópia, uma sonda envolveu a chamada real de `StartAnimation` em um lote do compositor por transição. O registro compara a posição e a elevação de destino com `Translation` na notificação de conclusão.

- Na primeira execução, a sonda liberou o movimento durante o cenário respeitando as preferências de animação e alto contraste do Windows. A sessão permitia animações e efeitos avançados, com alto contraste desligado. Os 97 lotes observados terminaram sem divergência nos três eixos. A medição abrangeu a troca entre Enviados e Entrada, cinco aberturas de histórico, o texto após o carregamento, a expansão e o recolhimento do cartão, a faixa de anexos, as miniaturas, a resposta rápida e os atalhos da lista. O registro é `artifacts/correio-previa/editor-normal-005839/movimento.txt`.
- Na segunda execução, o bloqueio do modo de autoteste permaneceu ativo. O cenário terminou com 54 tentativas suprimidas e nenhum lote iniciado. O registro é `artifacts/correio-previa/editor-reduzido-005928/movimento.txt`. Essa execução não altera a preferência de acessibilidade do Windows.

Nos temas claro e escuro, o cartão com dois anexos passou de 220,67 DIP a 150 DIP de altura e voltou à altura original. O botão de expansão manteve o foco, e as duas miniaturas reapareceram. As medidas e as capturas estão em `editor-normal-005839/medidas.txt`, `recolhida-claro.png`, `reaberta-claro.png` e nas respectivas versões em escuro.

Os totais das execuções podem diferir. Alguns gestos com efeitos desativados nem chegam a registrar a transição. A sonda também evita contar duas vezes uma animação ainda em curso. Os deslocamentos observados foram de 4 a 18 DIP e as durações programadas, de 175 a 285 ms. A notificação do lote pode chegar antes ou depois desse intervalo, conforme o processamento do compositor e da fila da interface. Esse ensaio não mede taxa de quadros nem garante fluidez visual em outro computador.

O Editor integrado informou `DesktopAcrylicBackdrop`. O programa de ensaio dos controles usou cores alternativas para registrar os elementos em `RenderTargetBitmap`. Capturas estáticas não medem o desfoque do fundo da área de trabalho. O teste com cinco escalas cobre o conteúdo WinUI hospedado, sem abranger a troca de monitor de uma janela inteira. Os testes de foco programático não substituem a validação de teclado e leitor de tela por uma pessoa.

## Menus compartilhados do Editor

Em uma cópia separada do executável, o ensaio usou uma linha inventada de Alvarás, com dois documentos de exemplo. O botão **Ver 2 PDFs** abriu o menu duas vezes. O ensaio reabriu a mesma instância uma terceira vez. Não consultou o acervo nem abriu os documentos. Em Despachos, chamou o menu de contexto da folha pela função da faixa, abriu o submenu **Novo despacho**, recolheu e reabriu o mesmo submenu, nos dois temas. O ensaio usou o provedor de expansão do WinUI, sem executar os comandos da folha.

Nas nove aberturas, o apresentador usou `AcrylicBrush` e raio de 14 DIP. Cada abertura iniciou um lote do compositor. Os nove terminaram com escala e opacidade unitárias e posição original. Na repetição com os efeitos bloqueados pelo modo de autoteste, os mesmos nove apresentadores abriram sem iniciar lotes. Os registros `medidas.txt`, `movimento.txt` e as capturas estão em `artifacts/correio-previa/editor-normal-010616/` e `artifacts/correio-previa/editor-reduzido-010655/`.
