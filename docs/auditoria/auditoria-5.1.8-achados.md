# Auditoria do Editor de Relatórios PMVNI 5.1.8 (HEAD a240ca9) — achados consolidados (2026-11-28)

Linhas referem-se ao commit a240ca9. Cada frente de correção deve CONFERIR cada achado no código antes de corrigir (a auditoria foi só de leitura; se o achado não se confirmar, não mexa e relate). Caminhos relativos à raiz do repositório.

## Interface e textos (UI)
- UI-01 alta: src/Pmvni.App/MainWindow.xaml.cs:968 descarta todo comando "processos.*" fora do módulo Processos; o primário de Imóveis é NovoProcesso ("processos.novo", Logica/Faixas.cs:276) e não faz nada. Correção: ComandosApp.ValeForaDeProcessos(id) (com ProcessosNovo) na guarda, como ValeForaDeDespachos. O manipulador já trata moduloAtual != Processos (MainWindow.Pastas.cs:125).
- UI-02 média: faixa de Despachos (Logica/Faixas.cs:146-180) opera a lista ListaDespachos que é Collapsed (Paginas/PaginaDespachos.xaml:39,49) e nunca aparece ("Despachos só cria", MainWindow.Pastas.cs:527). Abrir PDF, Mostrar no Explorador, Ir ao processo, Gerar PDF ficam inalcançáveis; Atualizar lista, Tipo, Só do processo, Agrupar, Ordenar não mudam nada. Correção: tirar esses comandos da faixa de Despachos (manter Novo despacho, Abrir…, Imprimir, Ajuda) e ajustar testes/roteiro (ComandosSemManipulador).
- UI-03 média: Logica/DicasComandos.cs:69 (DespachosNovo cita só correção/aprovação; há 6 tipos), :83 (DespachosFiltroTodos), :136 (ModuloDespachos diz "Lista os despachos já feitos"). Textos: "Cria um despacho: correção, aprovação, retirada, devolução ou uso geral."; "Mostra os despachos de todos os tipos."; "Cria despachos a partir dos modelos do kit."
- UI-04 média: Controles/FaixaDeOpcoes.xaml.cs:412,539-543 + MainWindow.xaml.cs:1028: "Emitir processo aprovado…" fica verde sempre (DestacarPrimario(false) só restiliza o primário) e nunca desabilita (não há Faixa.Habilitar para EmitirProcessoAprovado). Correção: DestacarPrimario restiliza também botaoEmissao; habilitar com !ocupado && documento is not null.
- UI-05 média: verdes fora da regra da 5.1.4: PaginaAcompanhamento.xaml:180 (BotaoEscolherVazio), PaginaNovoRelatorio.xaml:61 ("Importar relatório" no InfoBar), PaginaImoveis.xaml:173 ("Abrir relatório" da ficha do visor). Tirar o Style primário.
- UI-06 média: PaginaNovoRelatorio.xaml:197,220: "Analisar com o ChatGPT" e "…Claude" ambos AccentButtonStyle. Usar PmvniBotaoPrimarioStyle só no provedor escolhido em Ajustes › Modelos da análise; o outro comum.
- UI-07 média: PaginaAcompanhamento.xaml:216 nome acessível "Abrir em Processos" num botão que abre o Explorador. Nome: "Abrir a pasta do processo no Explorador".
- UI-08 média: nome acessível ≠ rótulo: PaginaProcessos.xaml:133 ("Ordenar" × "Classificar"), PaginaRelatorios.xaml:248 ("Sai no relatório" × "No PDF"), PaginaNovoDespacho.xaml:179 ("Pedir à IA" × "Aplicar a instrução").
- UI-09 média: Logica/Faixas.cs:99 rótulo "Emitir Processo Aprovado" (title case, sem reticências) × botão "Emitir processo aprovado…" (FaixaDeOpcoes.xaml.cs:204,256,422). Unificar "Emitir processo aprovado…" na definição e retirar o caso especial de RotuloDoBotao.
- UI-10 média: Logica/Atalhos.cs:15 + MainWindow.xaml.cs:963-972: Ctrl+E fora de Relatórios exporta o relatório escondido. Em MapaImoveis mandar Ctrl+E para ImoveisSalvarPdf; fora de Relatórios/Imóveis ignorar (pôr ArquivoExportarPdf na guarda SoDoRelatorio).
- UI-11 baixa: MainWindow.xaml.cs:1755 a lista de atalhos mostra teclas SoDoRelatorio fora de Relatórios. Filtrar.
- UI-12 baixa: reticências: Faixas.cs:270 "Salvar PDF" (Imóveis) × tela "Salvar PDF…"; Faixas.cs:284 "Editar processo" × "Editar processo…"; "Novo processo" × "Criar processo…" (PaginaNovoRelatorio.xaml:126, PaginaNovoDespacho.xaml:63); PaginaLegislacao.xaml:190 nome "Salvar PDF" do botão "Salvar PDF…".
- UI-13 baixa: "Novo processo" em Acompanhamento (acompanhamento.novo, Faixas.cs:293) acrescenta linha na planilha; em Processos/Imóveis cria pasta. Renomear o de Acompanhamento ("Novo processo na planilha").
- UI-14 baixa: FaixaDeOpcoes.xaml.cs:150,193: InicioRestaurarOriginal ("Restaurar") com Glifos.Restaurar igual ao "Restaurar item". Voltar a Glifos.Desfazer e rotular "Restaurar original".
- UI-15 baixa: DicasComandos.cs:34 dica de Situação sem "ou decisão do analista".
- UI-16 baixa: DicasComandos.cs:36 "traz ele de volta" → "o traz de volta"; :42 "não está ATENDE" → "que não atende"; PaginaNovoRelatorio.xaml:83 dica no infinitivo ("Escolher…" → "Escolhe…"); MainWindow.xaml:122 "..." → "…".
- UI-17 baixa: PaginaImoveis.xaml:208 × DicasComandos.cs:148: duas descrições do Imprimir de Imóveis; usar a mesma.
- UI-18 baixa: PaginaAjustes.xaml:760 "Atualizar kit completo" × título "Atualizar todos" × nome "Atualizar todos os plugins e ferramentas"; :95 "Restaurar padrões" × "Restaurar padrão do kit". Igualar.
- UI-19 baixa: MainWindow.xaml.cs:1441 dica de Exportar PDF desabilitado mostra frase errada como motivo; estado normal DefinirDica(…, ""), motivo do ocupado em AtualizarComandos.
- UI-20 baixa: Logica/ComandosLegislacao.cs:24 Página anterior/Próxima habilitadas no limite; usar paginaLei/totalPaginasLei.
- UI-21 baixa: Controles/EstadoVazio.xaml.cs:93-106 botões por tipo da tela vazia de Despachos não refletem Faixa.Habilitado/motivo.
- UI-22 baixa: ToolTipService.SetToolTip(string) em MainWindow.Acompanhamento.cs:974, MainWindow.ListaLeis.cs:264, MainWindow.xaml:73 → Dicas.Aplicar.
- UI-23 baixa: PaginaNovoRelatorio.xaml:199,222,243 Glyph="&#xE721;" literal → {x:Bind local:Glifos.Ia}.
- UI-24 baixa: Faixas.cs:188 "Importar análise" × :216 "Importar análise da IA…" — renomear o de Processos "Importar análise do processo".
- UI-25 baixa: MainWindow.xaml.cs:1137 tela vazia cita "Arquivo › Importar"; o botão é "Importar análise da IA…".

## Código do app (APP)
- APP-01 alta (CONFIRMADO): MainWindow.Acompanhamento.cs:1308-1331 GuardarPendentes monta o JSON mas não grava (só o comentário "Troca segura (tmp + mover)"). Gravar raiz.ToJsonString() em .tmp e File.Move(tmp, ArquivoPendentes, true).
- APP-02 alta: MainWindow.Acompanhamento.cs:1212-1234 GravarUmaAsync: gravação e releitura no mesmo try; releitura falhando devolve Erro e a alteração já gravada volta à fila (linha duplicada em "Novo processo"). Releitura em try separado; se falhar, Gravou e agendar CarregarPlanilhaAsync.
- APP-03 alta: MainWindow.NovoDespacho.cs:815-850 AplicarInstrucaoAsync não confere Passo == Conteudo nem Preparando após o await da IA; o recibo pode divergir do PDF. Conferir depois do await e desabilitar "Gerar" durante a consulta.
- APP-04 média-alta: MainWindow.NovoRelatorio.cs:1461-1462 Dispose do CTS × Agentes/SessaoNovoRelatorio.cs:361 Cancel() sem catch → ObjectDisposedException aborta o fechamento. try { Cancel(); } catch (ObjectDisposedException) { return false; }.
- APP-05 média: MainWindow.Visor.cs:189-200 após await GarantirVisorAsync não confere se baseImoveis ainda é b ("Ler a base de novo" durante a criação → mapa vazio). Conferir e reabrir, ou geração.
- APP-06 média: nenhum ProcessFailed tratado em Pmvni.App: MainWindow.Bci.cs:25/316 (GPI oculto), MainWindow.Visor.cs:189, MainWindow.Legislacao.cs:134 (leitor da lei). Assinar ProcessFailed e limpar para recriar.
- APP-07 média: MainWindow.NovoRelatorio.cs:1428-1456 + Agentes/JanelaEntrega.cs:13-25 espera do pipe (3 min) dentro da NaFilaAsync, filho não encerrado, tentativas infinitas. Esperar fora da fila, Kill no prazo, limitar tentativas.
- APP-08 média: MainWindow.NovoRelatorio.cs:1461-1523 ConcluirAsync sem try após Remover(e); execucao.json ilegível prende a UI. try/catch + finally atualizando pílula/botões/formulário.
- APP-09 média: MainWindow.Acompanhamento.cs:183-211 CarregarPlanilhaAsync sem geração nem serialização com filaPlanilha (leitura velha sobrescreve, IOException na troca, Progresso escondido). Contador de versão; aguardar filaPlanilha numa variante não reentrante (GravarUmaAsync:1227 já segura o semáforo).
- APP-10 média: MainWindow.NovoDespacho.cs:115-120,819-828 IA do despacho sem estado "consultando", caixa ativa, CancellationToken.None (dois Enter = duas IAs; fechar não cancela). CTS próprio cancelado em FecharNovoDespacho/Descartar; desabilitar a caixa.
- APP-11 média: Despachos/IaDespacho.cs:31 + src/Pmvni.Revisao/Despachos/ConteudoDespacho.cs:202-206: pedido leva só exigências Incluida, resposta faz _pendencias.Clear() → desmarcadas somem, vínculo ItemId perdido. Substituir só as incluídas.
- APP-12 média: MainWindow.Revisao.cs:1259-1285,1342-1359,1180-1193 ajustandoComIa ligado tarde: clique duplo = duas consultas, CTS sobrescrito sem Dispose, Cancelar deixa de funcionar. Ligar na entrada com try/finally.
- APP-13 média: MainWindow.Acompanhamento.cs:1388 ExcluirProcessoAsync zera linhaEscolhida sem MostrarPainel(null)/AtualizarComandos; Editar abre "Novo processo". Corrigir e Editar retorna com linha nula.
- APP-14 média (desempenho): MainWindow.Acompanhamento.cs:91,862-908 e MainWindow.Pesquisa.cs:60: cada letra recria toda a lista. Espera 200-300 ms (DispatcherQueueTimer) e cache do texto normalizado por linha.
- APP-15 média (desempenho): MainWindow.Acompanhamento.cs:178 × MainWindow.xaml.cs:243-245: reativar a janela relê o xlsx inteiro. Comparar LastWriteTimeUtc+tamanho.
- APP-16 baixa-média: MainWindow.Visor.cs:321-327 FichaVisor.Montar sem catch → painel preso em "Consultando o lote…". try/catch com MostrarFichaNativa(null, "A ficha não pôde ser montada.").
- APP-17 baixa-média: MainWindow.Imoveis.cs:72-76,456-458,469-479 GarantirLeitorImoveisAsync sem trava de criação (Cotas durante criação = dois WebView2; Voltar durante criação deixa leitor navegando). Task de criação guardada e reconferir relatorioAberto antes do NavigateToString.
- APP-18 baixa: Logica/ComponentesDoKit.cs:273 Process.Start direto, sem ProcessoInterno/TravaDeProgramas. Usar ProcessoInterno.Iniciar (como ModelosDaAnalise.cs:598).
- APP-19 baixa: MainWindow.Agentes.cs:167-168 "cmd /c" sem /s com caminho do Codex. .exe direto com ArgumentList; .cmd com /d /s /c e recusar " e %.
- APP-20 baixa: janelas soltas: MainWindow.Bci.cs:280 (PDF do boletim), MainWindow.HistoricoAnalises.cs:131; Closed (MainWindow.xaml.cs:254-284) não fecha webVisor. Guardar e fechar no Closed.
- APP-21 baixa: MainWindow.Bci.cs:89 %TEMP%\PMVNI-Boletins nunca limpo; apagar arquivos > 1 dia.
- APP-22 baixa: MainWindow.Imoveis.cs:521-533 PrintToPdfAsync sem try; desabilitar Voltar durante a gravação.
- APP-23 baixa: MainWindow.Bci.cs:63-70 NavegarAsync deixa Pronto assinado no timeout e aceita NavigationCompleted antigo; finally + NavigationId.
- APP-24 baixa: MainWindow.Imoveis.cs:163-166 × 204-205 InvalidarBaseImoveis deixa "Lendo a base QGIS…" na tela; esconder Progresso.
- APP-25 baixa: MainWindow.Pesquisa.cs:121-131 módulo da pesquisa lido na hora da execução da fila; capturar na chamada e descartar se mudou.
- APP-26 baixa: MainWindow.PesquisaGeral.cs:236-341 lista montada 2×, pastaLidaGeral marcada em falha, CTS sem Dispose.
- APP-27 baixa: Impressao/JanelaImpressao.cs:97-108 OperationCanceled vira "O documento não abriu"; ignorar.
- APP-28 baixa: MainWindow.Imprimir.cs:105-130 ImprimirRelatorioAsync/ImprimirLeiAsync não apagam a pasta temporária em falha (como ImprimirDespachoAsync).
- APP-29 baixa: Logica/ModelosDaAnalise.cs:635-645 .tmp no kit mestre fica em falha; try/finally.
- APP-30 baixa: Agentes/SessaoNovoRelatorio.cs:330 + MainWindow.NovoRelatorio.cs:1368 diálogo de decisão sem ct; ct.Register sem Dispose.
- APP-31 baixa: MainWindow.NovoRelatorio.cs:310,1036,1096,1204 _ = AtualizarAchadosAsync(e) só trata IO; trava global lendoAchados; CancelarChatGptAsync não observado.
- APP-32 baixa: Agentes/CatalogoModelosIa.cs:119-123 filtro não cobre CryptographicException/JsonException/TimeoutException (igualar a :191-192).
- APP-33 baixa (desempenho): prévia do despacho refeita a cada tecla (PaginaNovoDespacho.xaml.cs:114 → MainWindow.NovoDespacho.cs:743-757, PaginaNovoDespacho.Folhas.cs:99-128) e filtro de seções (MainWindow.Revisao.cs:87,986-1015). Espera 150-250 ms.
- APP-34 baixa: Despachos/IaDespacho.cs:207-208 File.Delete logo após Kill; WaitForExit(2000) e varrer pmvni-ia-* antigos.
- APP-35 baixa: MainWindow.Ajustes.cs:486-497 TarefaDoKitExiste ReadToEnd antes do WaitForExit; leituras assíncronas + Kill no tempo-limite.

## Bibliotecas (LIB)
- LIB-01 alta: src/Pmvni.Legislacao/AcervoLegislacao.cs:720-724 (LerBytes devolve null em IOException) e :500-521 (Carregar trata como ausente, copia o .bak por cima do catálogo bom; se falhar, catálogo vazio e "PDF recuperado"). Separar "não existe" de "não deu para ler", repetir a leitura (como ComRepeticao), e nunca copiar o .bak sobre catálogo existente ilegível.
- LIB-02 alta: src/Pmvni.Revisao/Pastas/Compactados.cs:118-128 ExtrairZip não limpa caracteres proibidos (":" vira ADS → arquivo vazio; "?*<>|\"" recusa o zip). Limpar cada trecho (GetInvalidFileNameChars + ":", nomes reservados, ponto/espaço final) → "_" com aviso.
- LIB-03 média: Compactados.cs:82-93 compactado dentro de compactado com contadores novos (limites 4 GB/3.000 burlados). Orçamento único pela recursão.
- LIB-04 média: src/Pmvni.Imoveis/Shapefile.cs:171-180,197-198,204-206 + BaseQgis.cs:97: tamanho de registro negativo → laço infinito; n/partes negativos → OverflowException não capturada. Validar.
- LIB-05 média: Shapefile.cs:146-160 LerDbf ignora a marca '*' de registro excluído. Tratar como geometria nula mantendo o índice.
- LIB-06 média: src/Pmvni.Revisao/Pacote.cs:48,261 × Importador.cs:148-153: importação não confere o total de 500 MB; depois toda gravação falha. Conferir a soma na importação e antes do .tmp.
- LIB-07 média: src/Pmvni.Instalador/App.xaml.cs (projeto órfão, fora do .sln e do build) — NÃO corrigir; ver OBS-27.
- LIB-08 baixa: src/Pmvni.Composicao.Web/Legislacao/SegurancaLegislacao.cs:73 + src/Pmvni.Legislacao/ServidorLegislacao.cs:133-135,158 AbrirCorpo sem try no WebResourceRequested; responder 404/403.
- LIB-10 baixa: src/Pmvni.Composicao.Web/Exportador.cs:172-181; AcervoLegislacao.cs:463-468,754-757 sem Flush(true); no Exportador gravar os dois .tmp antes das trocas.
- LIB-11 baixa: src/Pmvni.Composicao.Web/DocumentoWeb.cs:371-375 Delete no finally pode esconder o erro; try/catch silencioso com nova tentativa.
- LIB-12 baixa: src/Pmvni.Composicao/Kit/Diagrama.cs:189,363-364 aviso "Cortes e fachadas insuficientes…" com class t7 recebe data-campo-diagrama="via".
- LIB-13 baixa: src/Pmvni.Acompanhamento/GravadorPlanilha.cs:339-344 calcPr fora de ordem com functionGroups/externalReferences sem definedNames.
- LIB-14 baixa: src/Pmvni.Acompanhamento/LeitorPlanilha.cs:41-42 <row> sem r vira linha 0; usar anterior+1.
- LIB-15 baixa: src/Pmvni.Revisao/Pastas/Arquivamento.cs:61, Processos.cs:77 int.Parse sobre \d+ (Unicode, overflow); [0-9]{1,4} e TryParse.
- LIB-16 baixa: Processos.cs:80-90,146 leitura do PMVNI-ID sem try por pasta.
- LIB-17 baixa: src/Pmvni.Imoveis/MapaLocalizacao.cs:446-449 lote.IsValid recalculado por zona.

## Plugins (PLG) — analise-chatgpt 1.1.5 e analise-claude 1.0.2 (kit = instalado)
- PLG-01 alta (precisa teste): src/Pmvni.Agentes/OrquestradorAnalise.ChatGpt.cs:242-245 passa --plugin-dir com a cópia "analise-claude" da execução (agentes grupo-01…15 de PerfisDoPlugin.cs:93-97), mas o mesmo analise-claude@pmvni-local está instalado e ligado para o usuário: dois plugins de mesmo nome. Isolar (nome próprio para a cópia, ex. analise-claude-exec, ajustando os subagent_type) e testar com processo fictício se possível.
- PLG-02 média: MainWindow.Ajustes.cs:510-535 a página Kit PMVNI só mostra ComponentesDoKit.AnaliseChatGpt; VersaoDoPlugin (:509-510) só lê .codex-plugin; atualizar-kit.ps1 -SomentePlugin → plugins-chatgpt. Acrescentar a linha "Análise de projetos · Claude" (versão instalada por PluginsInstalados.NoClaude, disponível em .claude-plugin\plugin.json, atualização pelo modo plugins-claude do INSTALAR_KIT_PMVNI.cmd).
- PLG-03 média: OrquestradorAnalise.ChatGpt.cs:384 troca o coordenador para gpt-6.1-sol quando RecusaModelo casa (filtro amplo, DiarioAnaliseChatGpt.cs:179-182); texto :202 cita gpt-6.2-sol/gpt-6.1-sol. Plugin 1.1.5 usa só gpt-6.1-terra. Tirar a frase e a troca fixa (seguir grupos.json ou nenhuma).
- PLG-04 média: Localizacao.cs:104-110 FirstOrDefault entre kit configurado → rede → OneDrive → cache; escolher a maior versão válida.
- PLG-05 média: VersaoMinimaAnaliseChatGpt = "1.1.0" (OrquestradorAnalise.ChatGpt.cs:31) → "1.1.5"; mínimo do Claude fixo em Localizacao.cs:120 e texto :26 → constante VersaoMinimaAnaliseClaude = "1.0.2".
- PLG-06 média: TextosAgentes.cs:85-88,64,68 descrevem a rota Claude antiga (janela minimizada, chave Anthropic API, Sonnet/Opus 5.5, Python). Reescrever (Claude Code com a conta Claude, claude-opus-5-5, Node) e subir Ajustes.VersaoAviso.
- PLG-07 baixa-média: MainWindow.Agentes.cs:331-332 Testar do Claude só diz "encontrado"; usar MotivoDoPlugin(Provedor.Claude, …) e ContaClaudeConfirmadaAsync.
- PLG-08 baixa-média: ModelosIa.cs:253,273-276 oferece 5 níveis para todos os modelos Claude; PerfisDoPlugin.cs:122-124 aceita qualquer claude-*. Só oferecer níveis confirmados pela lista do app.
- PLG-09 baixa: rota Gemini obsoleta (ver OBS-24).
- PLG-10 baixa: plugin antigo "analise"/"analise-pro" 4.x obsoleto (Localizacao.cs:128-183, ComponentesDoKit.cs:81-82,209,218,252, PluginsInstalados.cs:18-22, Diagnostico.cs:102-131, FluxoNovoRelatorio.cs:38, TextosAgentes.cs:21-27, DetalhesDasEtapas.cs:67, MainWindow.Agentes.cs:46-47,276-278, NovoDespacho.cs:173-174).
- PLG-11 baixa: docs/migracao-analise-chatgpt.md:3,7 desatualizado (mínimo 0.3.6, "Claude desabilitado").
- PLG-12 info: MainWindow.Ajustes.cs:523-525 e OrquestradorAnalise.ChatGpt.cs:508 sempre usam o resolver-kit.mjs do analise-chatgpt; usar SkillDoPlugin(ProvedorDaAnalise).

## Modelos (MOD)
- MOD-01: src/Pmvni.Imoveis/Pmvni.Imoveis.csproj:18 embute ModeloOficial\rev17\relatorio.css; usar a rev18 (de preferência pela revisão ativa, ModeloOficial.LerArquivo("relatorio.css") ou o mesmo caminho da revisão ativa). Corrigir comentários "rev. 10" (csproj, RelatorioHtml.cs:13,34). Conferir visualmente o relatório de imóveis (.rf 27%).
- MOD-02: ModeloOficial\rev18\dados_modelo.json difere do kit (sha 00597a4a… × kit ed331abf…, `02 - MODELOS DE DOCUMENTOS\RELATORIO\MODELO HTML (USADO PELOS PLUGINS)\dados_modelo.json`); atualizar arquivo e hash em ModeloOficial.cs:42 (só textos _leia/_como mudam).
- MOD-03: ModeloOficial.cs:38 hash de gerar_relatorio.py (não existe mais no kit rev18); remover e ajustar tests/Pmvni.Composicao.Testes/ModeloOficialTestes.cs:39.
- MOD-04: tools/fidelidade.py:65,67,113,132,205 e tools/gerar_referencias.py:22-24 presos à rev15 e a gerar_relatorio.py/validate_template_fidelity.py que não existem. Atualizar para rev18 e documentar que a prova de fidelidade contra o gerador Python acabou (docs/fidelidade.md).
- MOD-05: ModeloOficial rev13–rev16 sem uso → remover; rev17 só depois do MOD-01 (o integrador remove); rev15 depois do MOD-04.
- MOD-06: OrquestradorAnalise.ChatGpt.cs:616 aceita hash legado b59b97a59892… que não corresponde a nenhuma revisão → remover.
- MOD-07: reservas mortas de despacho: src/Pmvni.Revisao .../FonteModelos.cs:21,24 ("01 - PLUGINS/plugins/analise", "skills/analise/references/despacho"), TextosFixos.cs:20 ("01 - PLUGINS/plugins/despacho/skills/despacho/references"), PluginsInstalados.Analise, ComponentesDoKit.cs:81-82,252,310. Ler sempre do kit; remover reservas e corrigir textos de Ajustes que falam no "plugin analise".

## Código obsoleto (OBS) — seguro
- OBS-01 src/Pmvni.App/PonteGeminiWeb.cs (inteiro); OBS-02 Controles/GraficoPizza.cs; OBS-03 Logica/CoresIcones.cs; OBS-04 Recursos/brasao-claro.png, brasao-escuro.png; OBS-05 Recursos/Provedores/gemini-color.svg; OBS-06 ModeloOficial/rev13, rev14, rev16; OBS-07 PaginaAcompanhamento.xaml:112-122 (BotaoNovo/BotaoImportar ocultos).
- OBS-08 acessores do roteiro sem uso (count=1): MainWindow.Agentes.cs:57,131,150; MainWindow.Ajustes.cs:809; MainWindow.Assinatura.cs:18; MainWindow.Diagrama.cs:78; MainWindow.Figuras.cs:20; MainWindow.Imoveis.cs:37,39; MainWindow.Legislacao.cs:50,488,559,561; MainWindow.NovoDespacho.cs:49,57,462,1035; MainWindow.NovoRelatorio.cs:66; MainWindow.Pastas.cs:54,58; MainWindow.PesquisaGeral.cs:55; MainWindow.Propriedades.cs:26-30; MainWindow.Revisao.cs:1159,1162; MainWindow.xaml.cs:65,103; PaginaNovoDespacho.Folhas.cs:59,63; PaginaProcessos.xaml.cs:128 (só o envoltório; manter os métodos internos usados).
- OBS-09 TextosAgentes.cs:9,10,12,37,50-54,55,57-60,68,117 (Secao, UsarConta, UsarChave, PerfilGeminiTitulo, Ficticio*, PerfilFixado*, RotuloPrograma, GeminiLoginAberto); OBS-10 FluxoNovoRelatorio.cs:44-46, FluxoNovoDespacho.cs:30-31 (MaximoPedido, ArrasteAqui, SolteParaAnexar, SemPmvrel); OBS-11 Glifos.cs:73 Glifos.Despachos; OBS-12 DiagnosticoGemini.cs:15-16; OBS-13 SituacaoAnalise62.cs:29-30; OBS-14 MonitorAnaliseChatGpt.cs:34, OrquestradorAnalise.ChatGpt.cs:906-913; OBS-15 CatalogoModelosIa.cs:56-61 JaLida; OBS-16 EstadoVazio.xaml.cs:55, Edicao/SessaoEdicao.cs:104, ItemNavegacao.cs:44; OBS-17 Despachos/IaRecalculoIndices.cs:112-114, Logica/ComponentesDoKit.cs:89-90; OBS-18 MainWindow.ModelosDaAnalise.cs:603-611 EtapasGeminiEfetivas; OBS-19 PaginaNovoRelatorio.xaml.cs:921 Portugues, Pmvni.Imoveis/DeteccaoPesquisa.cs:32-33 Cmp/Sem; OBS-20 Pmvni.Imoveis BaseQgis.cs:153 EdificacoesDa, Cadastro.cs:77 PorLinha, Rotulagem.cs:80-81 Sobrepostos, :115 PrioridadeMarcador; OBS-21 Pmvni.Revisao/Despachos/ConteudoDespacho.cs:198 RemoverExigencia, GrupoDeProcessos.cs:27-31,93-94 Atribuir+AssignProcessToJobObject; OBS-22 Diagnostico.cs:8-11 ContaConectada.
- OBS-23 XAML sem uso: Recursos/MonitorNativo.xaml MnArco{Amarelo,Atencao,Azul,Divisoria,Erro,Info,Marca,Trilho,VerdeVivo}, MnForma{Cinza,VerdeVivo}, MnPonto{Amarelo,Atencao,Azul,Divisoria,Erro,Info,Marca,VerdeVivo} (4 temas), MnCorpoQuebra, MnValorGrande, MnDivisoriaVertical, MnLinha, MnTagIa; PaginaNovoRelatorio.xaml MonitorIndicador, MonitorFundo{Ativo,Sucesso,Erro,Modelo}; Estilos.xaml PmvniMargemPagina, PmvniIconeSeloAtencao, PmvniTrilhoIconeStyle, PmvniTextoAjuda; Recursos/IconesModulos.xaml PmvniIconeAzulEscuro, PmvniIconeVerdeEscuro, PmvniIconeMarromClaro, PmvniTonalFundoPressionado (3 temas).
## Obsoleto — provável (decisão do integrador)
- OBS-24 rota Gemini inteira (MatrizGemini.cs, ModelosDoGemini.cs, DiagnosticoGemini.cs, ramos Provedor.Gemini/ModoAcesso.ContaGemini/PerfilGemini em ~20 arquivos, CartaoGeminiInativo em PaginaNovoRelatorio.xaml:228-249, testes GeminiTestes.cs e OrquestradorGeminiTestes.cs). MANTER: reconhecimento de registros antigos "-gemini" (MainWindow.NovoRelatorio.cs:90-101, "fluxo aposentado") e leitura tolerante de conta_gemini no ajustes.json.
- OBS-25 fluxo antigo do controlador do kit (#if !PMVNI_DISTRIBUICAO em OrquestradorAnalise.cs e OrquestradorAnalise.Local.cs) — só roteiro/testes.
- OBS-26 src/Pmvni.App/MotorPdf/* e tests/motor-pdf.ps1 — fora do csproj; HashServidorDoEditor null em produção; só testes/roteiro.
- OBS-27 src/Pmvni.Instalador — órfão (fora do .sln e do build). MANTER por ora (decisão do usuário).
- OBS-28 rev15 e rev17 (após MOD-01/MOD-04).
- OBS-29 tools/renomear-pasta.*, limpar-copias-de-trabalho.*, conferir-instalacao.*, definir-pasta-qgis.* (uso único); OBS-30 tools/winget (manifestos 0.5.1).
- OBS-31 PaginaSites.cs:389-396 GuardarTudoAsync nunca chamado — provável chamada perdida no fechamento (bug): conferir e chamar no fechamento se for o caso.
- OBS-32 Modelo.cs:12-14 PodemFicarVazios — manter (de propósito).
- OBS-33 PackageReference redundantes: Pmvni.Agentes.csproj:16 (ProtectedData), Pmvni.Revisao.Testes.csproj:12 (PdfPig).
## MANTER (não remover)
ComandosApp.InicioSituacao* (reflexão em testes); Get/Set de propriedades anexadas; campos de structs P/Invoke; AssinaturaPdf.Assinante; chaves XAML montadas em código (IconeTrilho{Modulo}, PmvniIcone{Modulo}, PmvniEsfera*, PmvniCaminho{Marca}, overrides AppBar*/…); PNG dos módulos; tests/corpus/agentes/*.json; compatibilidade .pmvrel/OrdemAntiga/ControleDoLegado/RetomadaLegada/modelos-legados/PluginAntigoTestes; Roteiro.cs; tools/recriar-pc-oculto.cmd, gerar_corpus.py, gerar_referencias.py.
