# Elementos e movimento do Editor PMVNI

Este manual acompanha o [prompt de manutenção](prompt-interface.md). O Editor preserva as posições e as funções existentes. O catálogo serve para escolher um comportamento de cada vez. Os números de referência seguem as quatro colunas do vídeo, de cima para baixo. As fichas estão agrupadas por uso.

## Composição de referência da versão 10.0.2

A faixa principal conserva título, abas sublinhadas e comandos do módulo. A seleção preenchida de 40 DIP identifica a categoria no Monitor e em Ajustes. Nos painéis de Relatórios, Legislação e E-mail, use `PmvniSegmentos` para escolhas locais. As imagens coloridas de `Recursos/Acoes48` continuam nas ações. Evite acrescentar um segundo fundo ao ícone ou à seta.

| Elemento | Implementação |
| --- | --- |
| Fundo cinza e acrílico | `AparenciaDoMotor` aplica o perfil de vidro aos painéis e cartões. A configuração inicial é 100% de transparência e 10 px de desfoque. O máximo preserva a tinta mínima de leitura. Use `PmvniSuperficieCartaoSobreVidro` nos cartões internos dos menus. Em 0%, com a transparência desligada ou com efeitos reduzidos pelo Windows, o fundo fica opaco. |
| Área de trabalho e laterais | `PmvniPlanoDeTrabalho`, `PmvniVidroPainel` e `PmvniLinhaVidro`. Uma camada difusa por área, sem repetir o filtro em cada item virtualizado. |
| Cartões e contagens | `PmvniSuperficieCartaoElevado`, `PmvniContagemSecao` e `PmvniIndicadorInterativo`. Cada ponto representa uma ocorrência até 18. Acima desse número, a área preenchida mostra a proporção. O texto conserva o valor exato. |
| Monitor | `AnelDoMonitor` usa o tamanho disponível na janela. A trilha, os tempos e as classificações vêm da análise. O atalho no indicador e o menu de classificação usam o mesmo filtro. |
| Diálogos | `VisualDialogos` preserva a ação nativa de fechamento, as validações, o teclado e a área dos comandos. O fundo usa o recorte do conteúdo da janela. |
| Movimento | `Movimento` controla a entrada, a elevação e a seta. O cartão de início mantém a área de clique e o texto imóveis. A redução de movimento do sistema prevalece. |

### Conferência por tela

No modo `--captura`, use perfil de teste, `PMVNI_CAPTURA_APENAS=faixas` e `PMVNI_CAPTURA_MONITOR=1` para observar pausa, classificação e diálogo em 980 e 1600 DIP. Repita em claro e escuro. A captura XAML exclui o conteúdo de sites incorporados e as superfícies externas de composição. Confira também o E-mail com a caixa de testes preenchida. Uma preferência propagada pelo motor não basta para verificar a aparência.

## Onde mudar uma vez

Na versão 9.0.7, o trilho marca o módulo com fundo verde. Os títulos de página, seção e bloco usam `PmvniTituloLivre` sobre a superfície, sem cápsula ou tarja. Preserve as pílulas de processo, os indicadores de estado e a forma dos botões. Ações principais usam #187246 no tema claro com rótulo branco. As áreas de clique, o tamanho da linha e a posição dos painéis permanecem estáveis.

Os caminhos abaixo partem de `src/Pmvni.App`. A aplicação reúne os dicionários no início. Após alterar XAML ou C#, recompile e reabra para conferir.

| Ajuste | Origem da regra | Alcance |
| --- | --- | --- |
| Raio de todas as ações | `Interface/FormasDoMotor.cs` | `RaioUnico` com valor numérico em DIP substitui as variantes no carregamento, inclusive as dos visores HTML. `null` mantém a forma individual. Os cantos na junção do expansor aberto permanecem retos. |
| Forma de uma variante | `Interface/FormasDoMotor.xaml` | Ajuste a chave do cabeçalho, cartão, trilho, seletor superior ou inferior, calendário, diálogo, menu de estouro ou outra ação. O dicionário é carregado antes de `Motor.xaml`. |
| Comandos do Windows | `Interface/PartesDoMotor.cs` | Integre os botões internos pelo controle proprietário. A faixa usa a medida nativa do comando com e sem rótulo. Confira o centro de `ContentViewbox` e a linha dos ícones com tolerância de 1 DIP. |
| Bordas, preenchimentos, superfícies e recuos | `Interface/Motor.xaml` e `Interface/MotorInterface.cs` | Atribua o mesmo recurso ao controle criado por código e ao XAML. Cartões, painéis, menus e janelas flutuantes herdam de `PmvniSuperficieCartao`, `PmvniSuperficiePainel`, `PmvniSuperficieMenu`, `PmvniSuperficieFlutuante` e `PmvniPainelFlutuante`. |
| Menus, flyouts e janelas auxiliares | `Interface/PartesDoMotor.cs` e `Interface/JanelaDoMotor.cs` | Todo `MenuFlyout` e `Flyout` criado em C# sai de `PartesDoMotor.CriarMenu` / `CriarFlyout`. Toda janela auxiliar ou flutuante (`Window`) passa por `JanelaDoMotor.Configurar` / `ConfigurarFlutuante`. |
| Altura e cantos | `Interface/Motor.xaml` e `Interface/FormasDoMotor.xaml` | `PmvniAlturaControle` 32 DIP, `ControlCornerRadius` 11 para campos, pesquisa 17, cartão 16, pílula e botão 16, item de menu 14, menu 22 e painel flutuante 26. Variantes circulares precisam manter raio e diâmetro compatíveis. |
| Botões | `PmvniBaseButton`, `PmvniBaseDestaque`, `PmvniBaseDiscreto` | A altura de linha fica em `PmvniBotaoComum`. Cartões de ação mantêm altura livre. O botão comum usa peso médio. O primário usa fundo verde sólido e peso seminegrito. O raio da faixa segue o do botão. |
| Interruptores | `PmvniBaseToggleSwitch` | O estilo implícito vale também em C#. `PmvniAjusteAlternar` acrescenta alinhamento, largura e rótulos de Ajustes. |
| Botões com estado | `PmvniBaseToggleButton` e `PmvniBaseAppBarToggleButton` | Filtros e ferramentas preservam o estado nativo. Em `PmvniAlternadorFaixa`, só o modo compacto fixa a largura. Em Mais comandos, o ícone original acompanha o rótulo e o visto ocupa uma coluna própria. Ao voltar à faixa, o visto substitui o ícone da opção ligada. |
| Pílulas | `PmvniPilulaVerde` e `PmvniTituloPilula` | Fundo tonal para identificadores e estados. Os títulos das seções ficam livres. O selo compacto usa raio de 12. Texto no tema claro em #115232 sobre #DCEFE3. |
| Temas e materiais | `Recursos/IconesModulos.xaml` e `App.xaml` | Reserve o verde institucional #187246 para ações e estados. Mantenha a base cinza sólida e a tinta neutra do acrílico. A cor sob o vidro vem do conteúdo ao fundo. Preserve Light, Dark e HighContrast e ofereça preenchimento sólido quando o efeito estiver desativado. |
| Variações | `Estilos.xaml` e `Interface/Variantes.xaml` | As telas usam estilos implícitos ou uma chave que deriva da regra central. Um valor atribuído diretamente no controle tem precedência. O modelo do monitor e os cartões iniciais mantêm seus templates. |
| C# e HTML | `Interface/MotorInterface.cs` | Controles criados em código leem as mesmas medidas. A ponte fornece variáveis aos controles de CAD, PDF, leitor PDF de e-mail e Despachos. A aplicação das variáveis depende de cada seletor. |
| Movimento | `Ritmo` e `Controles/Movimento.cs` | Molas reais da GPU (`SpringVector3NaturalMotionAnimation`) na soltura/apontamento de botões, no deslize das pílulas de seleção (`Trilho` e pastas do Correio), na abertura de menus/diálogos e na troca de glifos. Entradas com curva expo ease-out (0,16 / 1 / 0,30 / 1) e saídas assimétricas mais rápidas (145 ms). Sem impacto no layout e desligado em movimento reduzido ou alto contraste. |

## O que a gravação mostra

A referência tem 1.200 quadros em 20 segundos, com 1.440 × 1.080 pixels, 60 fps e sem áudio. As janelas das fichas localizam gestos visíveis e incluem instantes antes e depois. Os tempos de implementação são recomendações ou valores do Editor. A curva original, a fonte e os parâmetros de mola não podem ser recuperados com certeza.

- **Amostras visuais do primeiro quadro.** Fundo #EDEDE8, superfícies #FAFAF7, seleção #E0EFFD, barra #0589FF e zona de soltura #EAF6FE. A compressão afeta os valores. No vídeo os botões têm cerca de 40 px de altura, os cartões têm raio aparente próximo de 20 px e as sombras são difusas. Preserve as medidas atuais do Editor em DIP.
- **Interruptor, quadros 20 a 32.** O centro branco vai aproximadamente de x=676 a x=697. Cerca de 200 ms. O verde aparece durante o percurso. Use o controle nativo e o estado acessível.
- **Tabela, quadros 12 a 29.** A maior parte da reorganização ocupa cerca de 280 ms. Evite animar listas extensas. Preserve seleção por identificador.
- **Expansão, quadros 12 a 25.** A mudança principal ocupa cerca de 220 ms. O cabeçalho continua disponível. Mantenha em texto os avisos importantes.
- **Carrossel, quadros 85 a 131.** A passagem de paisagem para praia leva cerca de 770 ms. Não automatize a troca de figuras técnicas.
- **Anexos, quadros 51 a 52.** A cor da zona muda em cerca de um quadro. O Editor usa entrada em 80 ms e saída imediata, só na área válida. A abertura de um compactado usa o aviso existente, com 2 DIP de deslocamento e 155 ms.
- **Progresso.** O primeiro quadro exibe 64% e 15 de 24. Essa fração é 62,5%. Preserve o cálculo, a origem e a indicação de estimativa já implementados no monitor. Nunca avance a barra por tempo.

## Tipografia, hierarquia e espaçamento

A gravação sugere uma fonte sem serifa de sistema. Os tamanhos abaixo são aproximações pela altura visível, pelo espaçamento e pela relação com os controles, em pixels do vídeo. Não há arquivo de fonte nem metadados que comprovem a família ou o peso originais. As medidas do Editor são valores de projeto em DIP antes da escala do Windows.

| Função observada | Estimativa no vídeo | Aplicação e recurso do motor |
| --- | --- | --- |
| Preço e total principal | 40–44 px, negrito | Métrica isolada de 28 DIP, `PmvniTipoMetrica`. Faixa 24 e página 26, `PmvniTipoPagina`. |
| Relógio e dígitos | 20–26 px, seminegrito | Seção 22, bloco 20, subtítulo 16. Preserve o alinhamento de valores que mudam. |
| Botão, título de cartão e item ativo | 14–15 px, médio a seminegrito | `PmvniTipoBotao` e `PmvniTipoCorpo` 14. Títulos livres com `PmvniPesoNegrito`. |
| Campo, menu e navegação | 13–15 px, regular | `PmvniTipoMenu` 15. Faixa 12, `PmvniTamanhoRotuloFaixa`. Atalhos à direita em cor secundária. |
| Metadados, linhas e datas | 12–13 px | `PmvniTipoDetalhe` 13, `PmvniTipoLegenda` 12. No calendário, preserve área de clique maior que o número. |
| Selo e abreviação | 10–11 px | `PmvniTipoIndicador` 11. Reserve tamanhos menores a contadores compactos com nome acessível. |

A escala fica em `Interface/Tipografia.xaml`. `Tipografia.cs` fornece as mesmas referências para C#. A família é Segoe UI Variable Text com alternativa Segoe UI. Código e registros usam fontes monoespaçadas. Os pesos normal, médio, seminegrito e negrito têm chaves próprias. Os glifos têm escala independente, inclusive `PmvniGlifo16`. Os controles do visor web recebem família e tamanhos pela ponte CSS. Preserve Arial e métricas próprias de pranchas, carimbos, mensagens e documentos.

O vídeo usa intervalos curtos entre ações relacionadas e mais respiro entre grupos. No Editor, ajuste os recuos nomeados de barra, faixa, filtro e menu em `Motor.xaml`. Os espaços de grade que organizam a página são locais. Valide se rótulos longos e atalhos continuam legíveis com escala de texto ampliada.

### Cantos de controles encaixados

Para que os arcos tenham o mesmo centro, use o mesmo afastamento nos dois eixos. O raio externo é a soma do raio interno efetivo, da folga e da espessura da borda externa. Ao medir diretamente entre os contornos, a distância já inclui essa borda. Use `GeometriaDoMotor` e limite o raio de uma pílula à metade da menor dimensão visível.

- Nos menus, os 22 DIP externos correspondem a 14 do item, 7 de folga e 1 de borda. Desconte as margens que o modelo nativo do WinUI já fornece. Nos visores, o motor calcula `--pmvni-recuo-menu` a partir dos dois raios.
- Em barras com largura variável, confira os botões das pontas com e sem rótulo. Preserve as emendas retas de comandos unidos também ao selecionar, pressionar ou navegar pelo teclado. Mantenha o foco visível.
- Nos diálogos e nas janelas com conteúdo rolável, confira os cantos junto às ações do rodapé e ao botão de fechar. Meça o elemento já disposto, incluindo as margens do modelo e a escala da janela.

## Receitas de movimento

| Elemento | O que observar | Regra verificável no Editor |
| --- | --- | --- |
| Botão comum e primário | Em 0,28–0,55 s a ação de publicação muda de texto e contraste. No par de ações, o rótulo volta a salvar. | Ao apontar, ampliar até 2,5% com limite de 2,5 DIP em 135 ms. Pressionar em 90 ms reduz até 5% com limite de 4 DIP no maior lado. Voltar em 165 ms. Centro fixo. |
| Retorno local | O visto substitui o símbolo de cópia. O botão não se desloca. | Troque o glifo em 135 ms após sucesso. Reserve largura e comunique o resultado com texto. Não antecipe a gravação. |
| Menu | O menu já está aberto. De 0,72 a 1,93 s o fundo acompanha os itens. Excluir usa vermelho. | Ao apontar, o item entra de −2 DIP em 135 ms. Origem no centro superior, escala inicial de 97,8% por 96,5%, deslocamento de −6 DIP até zero em 210 ms e opacidade de 42% a 100% em 155 ms. Mantenha Esc, setas e retorno do foco. |
| Alternadores | O interruptor muda trilha e posição. O grupo de círculos muda cor e ícone. | O interruptor usa o mecanismo nativo. Botão alternável recebe pressão. A faixa sinaliza ligado com visto, preservando o realce de ponteiro. |
| Campo e etiquetas | O foco acompanha a digitação. O rótulo continua legível quando há texto. | Não use animação de digitação simulada. Mantenha colagem e foco. Remover etiqueta deve preservar o elemento seguinte ou o botão de inclusão. |
| Abas e painéis | A seleção desliza sem empurrar itens vizinhos. | Na aba, 5 DIP horizontais em 180 ms. Painel lateral, 7 DIP em 215 ms. Janela flutuante, 235 ms para abrir e 165 ms para fechar. |

A direção, a curva, os tempos e os limites compartilhados de pressão e menu estão no código do motor. `Movimento` aplica os efeitos no compositor. Desligue deslocamentos adicionais com movimento reduzido ou alto contraste. Confira sempre o estado final sem animação.

Para medir as transições, use `--captura` com uma pasta de saída, um perfil isolado em `PMVNI_DADOS_DIR` e `PMVNI_CAPTURA_APENAS=movimento`. O arquivo `movimento.json` registra sete rodadas. Compare a primeira abertura separadamente das demais, na mesma escala e com as mesmas opções de animação e transparência. Os intervalos são dos eventos de renderização da interface e não medem a taxa de quadros do monitor.

## Como ler as fichas

Em Anexos, ajuste a altura mínima pelo recurso PmvniAlturaSoltura no motor. A lista de arquivos fica abaixo da área de soltura. O botão permanece com o título e pode passar à linha seguinte em janelas estreitas.

Confira o menu em Acompanhamento → Exportar, a busca e a lista filtrada na mesma tela, as caixas de texto e o calendário em Editar processo, os interruptores em Ajustes → Geral e a área de soltura em Novo relatório → Anexos. No monitor, confira o percentual, as etapas e a expansão dos detalhes. Mantenha cada elemento na função e na posição que já ocupa.

Os arquivos de captura dos testes usam um perfil isolado. A demonstração de arraste aciona o mesmo estado de destino do manipulador DragOver, sem mover fisicamente o ponteiro. O teste em seguida importa um compactado fictício. O calendário abre pelo mesmo seletor usado durante a edição. Os temas claro, escuro e de alto contraste usam recursos próprios.


“Aplicado” identifica os aspectos adaptados na implementação de cada ficha, conforme a coluna de aplicação. “Padrão relacionado” identifica a correspondência no Editor ou um ponto de aplicação possível. “Referência” registra ideias que não justificam criar uma função. A última coluna indica a regra sugerida, sem prometer a implementação dos 34 comportamentos.

## Anexos e andamento

| ID e elemento | No vídeo | Aplicação pontual | Controle e tempo |
| --- | --- | --- | --- |
| **05 · Área de soltura**<br>0,46–1,34 s | A borda tracejada delimita a área. O fundo azul desaparece quando a operação termina. | Área de 104 DIP ou mais sob o título, na largura da categoria. O contorno verde e “Solte aqui para anexar” indicam o destino. **Aplicado** · Movimento.Destino | Grid + AllowDrop<br>80 ms na entrada • saída imediata |
| **06 · Arquivo individual**<br>0,48–1,56 s | O texto de envio dá lugar ao nome do arquivo e o ícone à direita fica verde. | Em Anexos, realce o aviso de abertura do compactado. Mantenha o nome e preserve a mensagem de erro. **Aplicado** · Movimento.Suspenso | TextBlock + FontIcon<br>155 ms • entrada do aviso |
| **03 · Progresso linear**<br>5,58–7,72 s | A barra avança e a legenda alterna entre pausa e atividade. A contagem fica abaixo. | Acompanhe o avanço no controle existente. Use o cálculo do motor e identifique percentuais estimados. **Padrão relacionado** · PmvniBaseProgressBar | ProgressBar<br>Evento real • sem relógio |
| **27 · Progresso circular**<br>1,57–2,93 s | Um arco azul varia ao redor do percentual. A quantidade absoluta fica ao lado. | Mantenha o anel do monitor para o total global e a barra para um lote. Indique quando a duração é desconhecida. **Padrão relacionado** · BarraResumoEtapas | ProgressRing<br>Atualização pelos dados |
| **22 · Indicador de etapas**<br>1,13–2,11 s | O número vira um visto azul e os conectores preservam a ordem das três etapas. | No monitor, diferencie etapa atual, concluída e pendente também em texto. Altere só ao receber confirmação. **Padrão relacionado** · PainelEtapas | ItemsControl + FontIcon<br>135 ms • confirmação |


## Navegação e leitura

| ID e elemento | No vídeo | Aplicação pontual | Controle e tempo |
| --- | --- | --- | --- |
| **01 · Navegação lateral**<br>0,00–1,65 s | O fundo azul acompanha o ponteiro. Ícone e texto mudam de cor juntos. | O trilho destaca o módulo ativo com fundo verde e mantém o indicador. Ao sair com o ponteiro, a seleção persiste. **Aplicado** · Trilho.xaml | Trilho.xaml<br>180 ms • deslocamento curto |
| **02 · Seletor de modo**<br>0,12–1,85 s | Uma cápsula branca desliza entre três opções e se ajusta à largura do rótulo. | Mantenha as abas na faixa superior. Sinalize a vista ativa no espaço que ela já ocupa. **Padrão relacionado** · FaixaDeOpcoes.xaml | SelectorBar<br>180 ms • mudar de vista |
| **16 · Paginação**<br>0,00–1,08 s | O realce branco passa de um número ao seguinte. As setas permanecem nas extremidades. | Em PDF, mantenha a página ativa e o total legíveis. Desative a seta no limite e aceite número direto. **Padrão relacionado** · PmvniBaseNumberBox | NumberBox + Button<br>135 ms • seleção |
| **25 · Lista expansível**<br>0,00–0,78 s | Uma resposta recolhe enquanto outra abre. Os indicadores giram e o contêiner ajusta a altura. | Em Avisos ao anexar, mantenha a quantidade no cabeçalho. Deixe correções críticas sempre visíveis. **Padrão relacionado** · PmvniBaseExpander | Expander<br>Nativo • sem animação extra |
| **26 · Barra sobre imagem**<br>0,00–1,05 s | O disco de seleção passa ao próximo ícone. A barra translúcida continua na frente da fotografia. | Em PDF, agrupe ações de visualização sem cobrir cotas ou texto. Garanta fundo opaco em alto contraste. **Referência** · PmvniBaseCommandBar | CommandBar<br>180 ms • troca de modo |


## Ações e confirmação

| ID e elemento | No vídeo | Aplicação pontual | Controle e tempo |
| --- | --- | --- | --- |
| **08 · Par de comandos**<br>0,32–1,51 s | O botão azul alterna o texto de salvar e salvo. O vizinho neutro mantém o alinhamento. | Comando neutro e ação principal em verde sólido. Os dois reagem ao mouse e à pressão. Só confirme depois de gravar. **Aplicado** · PmvniBotaoComum | Button + AccentButtonStyle<br>90 ms pressionar • 165 ms soltar |
| **11 · Botão com seta**<br>0,45–1,30 s | O texto e a seta mudam no interior da mesma cápsula, sem mover o comando vizinho. | Em um assistente, escreva a ação específica, como Escolher processo. Reserve a largura do maior texto. **Padrão relacionado** · PmvniBarraButtonStyle | Button + FontIcon<br>135 ms • ícone |
| **12 · Confirmação no botão**<br>1,75–2,76 s | O rótulo de publicação alterna com um estado concluído acompanhado por um visto. | Na exportação, só mostre PDF gerado após o retorno da gravação. Evite emissão repetida. **Padrão relacionado** · PmvniBotaoPrimarioStyle | Button + estado<br>155 ms • após sucesso |
| **30 · Comando de painel**<br>0,00–0,87 s | A cápsula alterna entre estado neutro e azul com visto. Só o acionador é visível. | Em Miniaturas, reflita o estado real do painel. Ao fechar pelo teclado, devolva o foco ao comando. **Padrão relacionado** · PmvniAlternadorFaixa | ToggleButton<br>215 ms • painel lateral |
| **34 · Copiar com retorno**<br>0,76–1,96 s | O texto permanece fixo. O símbolo de copiar e o visto verde se alternam na extremidade direita. | Em processos, anuncie Número copiado só após a cópia. Mostre o erro se a área de transferência estiver ocupada. **Padrão relacionado** · Movimento.TrocarGlifo | Button + FontIcon<br>135 ms • retornar após 1,6 s |


## Ajustes e seleção

| ID e elemento | No vídeo | Aplicação pontual | Controle e tempo |
| --- | --- | --- | --- |
| **07 · Controle deslizante**<br>1,08–2,07 s | A alça acompanha o arraste. O preenchimento e o número variam no mesmo eixo. | No zoom do visor, permita setas e um valor exato. Mantenha a escala de impressão independente. **Padrão relacionado** · PmvniBaseSlider | Slider<br>Direto • sem atraso |
| **09 · Atalhos independentes**<br>0,22–1,86 s | Quatro discos alternam preenchimento e contraste do ícone de modo independente. | Os botões de estado usam cantos de cápsula e preenchimento marcado. Na faixa, o visto continua identificando o modo ativo. **Aplicado** · PmvniBaseToggleButton | ToggleButton<br>135 ms • passagem do mouse |
| **10 · Níveis verticais**<br>0,00–1,56 s | Dois recipientes mudam o nível de preenchimento, com ícones fixos junto à base. | Reserve para ajustes contínuos. Prefira um eixo horizontal com valor no painel de edição. **Referência** · PmvniBaseSlider | Slider vertical<br>Direto • sem atraso |
| **15 · Interruptor**<br>0,10–0,83 s | O botão branco atravessa a trilha e o fundo cinza fica verde. O conjunto mantém o tamanho. | A trilha cinza fica verde. O botão branco desliza com o movimento nativo. Nos Ajustes, os rótulos confirmam o estado. **Aplicado** · PmvniBaseToggleSwitch | ToggleSwitch<br>Nativo • referência de 200 ms |
| **18 · Caixa de seleção**<br>0,35–1,18 s | O preenchimento azul e o visto desaparecem. A legenda continua no lugar. | Em formulários, permita clicar na legenda e usar Espaço. Diferencie desmarcado de desabilitado. **Padrão relacionado** · PmvniBaseCheckBox | CheckBox<br>Nativo • resposta imediata |


## Entrada e filtros

| ID e elemento | No vídeo | Aplicação pontual | Controle e tempo |
| --- | --- | --- | --- |
| **23 · Campo com rótulo**<br>0,00–1,58 s | O rótulo diminui dentro do campo ativo, a borda fica azul e o cursor acompanha a digitação. | Campos com raio de 11 DIP e contorno de foco. A pesquisa usa fundo próprio, cantos de 17 DIP e mantém a legenda visível. **Aplicado** · PmvniBaseTextBox | TextBox com Header<br>Foco imediato • sem atraso |
| **28 · Etiquetas removíveis**<br>0,00–2,58 s | A etiqueta sai e o conjunto se reorganiza. Um campo compacto recebe o novo texto. | Em filtros, exponha Remover seguido do nome. Após retirar, devolva o foco ao item seguinte ou a Adicionar. **Padrão relacionado** · PmvniBaseDiscreto | ItemsControl + Button<br>155 ms • reorganizar |
| **29 · Calendário**<br>1,78–2,98 s | As setas trocam o mês e a seleção azul destaca uma única data. A grade se reposiciona. | Na edição de processo, mantenha a entrada por teclado e o calendário. O dia escolhido recebe contorno e o dia atual tem destaque. **Aplicado** · PmvniBaseCalendarDatePicker | CalendarDatePicker<br>Nativo • troca de mês |
| **13 · Ajuste por passos**<br>0,10–1,12 s | Os sinais de menos e mais ficam fixos enquanto o valor central muda. | Em Figuras, incremente medidas com unidade visível e limites. Aceite digitação direta. **Padrão relacionado** · PmvniBaseNumberBox | NumberBox<br>Imediato • sem rolagem |
| **21 · Código em células**<br>0,00–1,14 s | O foco avança célula a célula e os seis dígitos passam a verde quando o campo é preenchido. | Para o número de processo, mantenha um campo único que aceite colar, editar e ler o valor inteiro. **Referência** · PmvniBaseTextBox | TextBox<br>Sem avanço automático |


## Listas e mídia

| ID e elemento | No vídeo | Aplicação pontual | Controle e tempo |
| --- | --- | --- | --- |
| **04 · Tabela ordenável**<br>0,00–0,85 s | A seta de ordenação inverte e as linhas trocam de posição sem deslocar o cabeçalho. | Em Acompanhamento, mantenha o processo selecionado pelo identificador. Preserve a rolagem. **Padrão relacionado** · PmvniBaseListViewItem | ListView + Grid<br>180 ms • lista curta |
| **31 · Menu contextual**<br>0,72–1,93 s | A faixa cinza segue a opção apontada. Ícones e atalhos ficam alinhados e a exclusão usa vermelho. | O menu acrílico usa texto de 15 DIP, realce por item e recuo de 2 DIP em 135 ms. Preserve setas, Esc e foco. **Aplicado** · MenuFlyoutPresenter | MenuFlyout<br>210 ms escala • 155 ms opacidade |
| **24 · Carrossel de imagens**<br>1,17–2,45 s | Duas fotos dividem a moldura durante o deslocamento e o ponto ativo se alonga. | Em Figuras, avance somente sob comando. Mantenha zoom e ações fora da imagem. Sem reprodução automática. **Referência** · Editor de figuras | FlipView + PipsPager<br>215 ms • sob comando |
| **32 · Miniaturas empilhadas**<br>0,81–1,79 s | A foto frontal gira e cede lugar à próxima. As bordas brancas separam os planos. | Use só como prévia de uma coleção. Para comparar pranchas, mostre miniaturas alinhadas com nomes e páginas. **Referência** · PmvniLinhaMiniatura | GridView<br>Sem rotação • 135 ms de realce |
| **17 · Pilha de pessoas**<br>0,00–1,56 s | Cada retrato sobe e cresce ao receber o ponteiro. O último item resume o excedente. | Em E-mail, revele nome e endereço também no foco. Evite sobrepor nomes de responsáveis na tabela. **Referência** · Referência visual | PersonPicture<br>145 ms • elevar 2 DIP |


## Avisos e números

| ID e elemento | No vídeo | Aplicação pontual | Controle e tempo |
| --- | --- | --- | --- |
| **14 · Sino com contador**<br>1,06–1,91 s | Um pequeno selo vermelho aparece no canto do sino e indica uma novidade. | Em Notificações, inclua a contagem no nome acessível. Não repita a animação enquanto houver pendências. **Padrão relacionado** · Notificações | InfoBadge<br>135 ms • uma entrada |
| **33 · Favorito**<br>0,00–0,86 s | O coração preenchido passa ao contorno e a legenda muda junto com ele. | Se houver itens fixados, use o ícone de alfinete com Fixar e Desafixar. Evite símbolos sociais no relatório. **Referência** · Referência visual | ToggleButton<br>135 ms • trocar ícone |
| **19 · Contagem de tempo**<br>1,56–2,82 s | Horas, minutos e segundos usam caixas estáveis. O dígito que muda perde e recupera contraste. | No monitor de análise, prefira tempo decorrido real. Evite sugerir prazo sem estimativa confiável. **Padrão relacionado** · Monitor de análise | TextBlock<br>1 s • sem pulsação |
| **20 · Valor variável**<br>0,22–1,28 s | O preço muda com a quantidade. Os dígitos centrais ganham destaque na troca. | Aproveite apenas a estabilidade dos algarismos em totais. Preserve casas decimais e unidade no laudo. **Referência** · Referência visual | TextBlock<br>Imediato • valor exato |
