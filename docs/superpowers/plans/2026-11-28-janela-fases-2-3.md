# Janela do grupo — Fases 2 e 3 (cálculo, veredito, chamada, capa, figura, diagramas, mapa) Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** completar a janela flutuante conforme o desenho aprovado: cálculos editáveis com menus, veredito com menu e etiqueta "Manual", situação seguindo o veredito, chamada ligada ao índice, capa com menus, prancha da figura em menu, situação e volumetria remodeladas pela IA com versões, e o mapa simples ligado ao QGIS.

**Architecture:** a lógica nova fica testável em `src/Pmvni.Revisao` (e em `src/Pmvni.App/Logica`, que o projeto de testes compila); a janela (`MainWindow.JanelaGrupo.cs`, `LinhaDeCampo`) só monta controles e chama comandos existentes. Toda mudança de dado passa por `Comando` → `SessaoRevisao` (um Desfazer), nunca por escrita direta no projeto.

**Tech Stack:** WinUI 3 / .NET 10, xUnit, WebView2 (folha), Pmvni.Imoveis (QGIS).

**Spec:** `docs/esbocos-janela/LEIA-ME.md` e os PNG `2-indice.png`, `3-ambiente.png`, `4-chamada.png`, `5-figura.png`, `7-capa.png`, `8-situacao.png`, `9-volumetria.png`, `10-mapa.png`; decisões do usuário na memória `editor-pmvni-janela-flutuante` e no plano da fase 1 (`2026-11-28-janela-flutuante-grupos.md`).

## Global Constraints

- Nenhum símbolo é digitado: comparação, operadores e escolhas são menus (`MenuFlyout`/`ComboBox` no padrão Fluent do app).
- Digitar não aplica: só o ✓ (ou Enter) aplica; o rodapé conta as edições não validadas (`EdicoesPendentes`). Nada de aplicar em `LostFocus` nas caixas novas.
- Botões da janela 32 px (`PmvniJanelaBotaoIcone`/`PmvniJanelaBotaoIconeDestaque`), sem `FontSize` em botões, glifos só de `Logica/Glifos.cs` (um nome por glifo; reutilize os existentes), dicas ≤ 15 palavras (`DicasComandosTestes`, `PadraoInterfaceTestes`).
- Destaque `#1E7A46`; textos de interface em português do Brasil, sem jargão.
- Valor calculado é só leitura; veredito sempre com menu: Automático, Aceitar mesmo assim, Marcar como divergente, Marcar como não atende. Mudado à mão: etiqueta "Manual" e motivo obrigatório.
- Situação segue o veredito sozinha (automático ou manual); mudar a situação à mão não exige justificativa.
- `.rpmvni` antigos continuam abrindo; campos novos são opcionais na leitura (`ProjetoJson`).
- Não editar `paginador.js`; não mexer no cabeçalho/rodapé (fixos).
- Build: `dotnet build src/Pmvni.App/Pmvni.App.csproj -c Debug -p:Platform=x64 -v q`; testes: `dotnet test tests/Pmvni.Revisao.Testes -c Release -p:Platform=x64` (e `tests/Pmvni.Imoveis.Testes`, `tests/Pmvni.Web.Testes` quando tocados).
- Arquivos: preservar BOM/CRLF de cada arquivo como está; não deixar saídas de build/teste soltas no repositório.
- Commits pequenos por tarefa, mensagem em português, terminando com `Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>`.

## Review Focus

1. Conta com número em formato brasileiro com milhar (`44.474,88`) e sem unidade: editar pela janela não pode corromper o texto do cálculo nem perder a unidade.
2. Veredito manual seguido de nova edição do valor: a situação manual não pode ser sobrescrita pelo recálculo; "Automático" volta ao cálculo.
3. `.rpmvni` antigo sem os campos novos (veredito, ligação da chamada) abre e grava igual (ida e volta).
4. Chamada cujo título não casa com nenhum índice: janela funciona sem ligação, sem erro.
5. IA devolvendo JSON inválido ou vazio na remodelação/ajuste do mapa: nenhuma versão é criada, aviso claro, nada aplicado.

---

### Task 1: Conta editável do índice (modelo e texto)

**Files:**
- Modify: `src/Pmvni.Revisao/ContaIndice.cs`
- Create: `src/Pmvni.Revisao/ContaEditavel.cs`
- Test: `tests/Pmvni.Revisao.Testes/ContaEditavelTestes.cs`

**Interfaces:**
- Produces: `enum OperadorConta { Divisao, Multiplicacao }`; `enum Comparacao { NoMinimo, NoMaximo }`; `sealed record ContaEditavel(decimal A, string UnidadeA, OperadorConta Operador, decimal B, string UnidadeB, bool VezesCem)` com `decimal Resultado`, `int Casas`, `string Texto(string? original)` (reescreve o texto do campo `calculo` preservando o que vem antes/depois da conta e a formatação pt-BR com milhar, resultado arredondado como `ContaIndice`), `static ContaEditavel? De(string? calculo)`; `sealed record LimiteEditavel(Comparacao Comparacao, decimal Valor, string Unidade)` com `string Texto()` ("≥ 10%", "≤ 60%", "≥ 3,00 m") e `static LimiteEditavel? De(string? limite)` usando `RecalculoLinha.LerCriterio`.
- `ContaIndice.Ler` passa a aceitar também `a × b = r` (operador multiplicação), mantendo tudo que já lê.

- [ ] Testes primeiro: ida e volta de `"44.474,88 m² ÷ 44.998,00 m² × 100 = 98,8%"` (De → trocar A → Texto) mantém milhar e unidades; `a × b`; conta sem unidade; texto com prefixo descritivo ("Área permeável: 126,40 ÷ 360,00 × 100 = 35,1%") preserva o prefixo; `LimiteEditavel` lê "mínimo de 10%", "≤ 60 %", "até 2 pavimentos" e escreve "≥ 10%"/"≤ 60%"; `De` devolve null para texto sem conta.
- [ ] Ver falhar, implementar, ver passar; suíte `Pmvni.Revisao.Testes` verde; commit.

### Task 2: Veredito manual (dado, comando, recálculo)

**Files:**
- Modify: `src/Pmvni.Revisao/Linhas.cs` (`LinhaRevisao`), `src/Pmvni.Revisao/Comandos.cs`, `src/Pmvni.Revisao/RecalculoIndices.cs` (`Reavaliar`/`mantem`), `src/Pmvni.Revisao/Esquadrias.cs` (`Recalcular`), `src/Pmvni.Revisao/ProjetoJson.cs`, `src/Pmvni.Revisao/Historico.cs` (descrição)
- Test: `tests/Pmvni.Revisao.Testes/VereditoManualTestes.cs`

**Interfaces:**
- Produces: `enum Veredito { Automatico, Aceitar, Divergente, NaoAtende }`; `sealed record DefinirVeredito(string Item, Veredito Veredito, string? Motivo) : Comando(Item)`; em `LinhaRevisao`: `Veredito? VereditoManual`, `string? MotivoManual` (gravados no `.rpmvni` como `veredito_manual` e `motivo_manual`, opcionais); `static string? TabelasRevisao.SituacaoDoVeredito(Projeto, string linha)` e `bool TabelasRevisao.VereditoEhManual(Projeto, string linha)`.
- Regras: `Aceitar` → situação `CONTA_CONFERE` (índice) / `ATENDE` equivalente do ambiente; `Divergente` → `DIVERGENCIA`; `NaoAtende` → `NAO_ATENDE`. Motivo obrigatório (vazio → `ComandoRecusadoException("Escreva o motivo da decisão manual.")`). `Automatico` limpa o manual e reavalia pelo cálculo no mesmo `Lote`. Com veredito manual, `Reavaliar` e `Esquadrias.Recalcular` não mudam a situação da linha (mas continuam refazendo resultado e diferenças). Desfazer volta tudo de uma vez.
- [ ] Testes primeiro: aceitar com motivo muda situação e grava; sem motivo recusa; editar "No projeto" depois do manual não muda a situação; Automático reavalia; ida e volta JSON com e sem campos; `.rpmvni` antigo lê sem veredito; Desfazer restaura situação anterior.
- [ ] Implementar, suíte verde, commit.

### Task 3: Janela do índice com valores, menus e veredito

**Files:**
- Create: `src/Pmvni.App/Controles/LinhaDeConta.cs` (UserControl: caixas numéricas com unidade, menus de operador/comparação, chip de resultado só leitura, chip de veredito com menu e etiqueta "Manual", caixa de motivo; ✓ à direita), `src/Pmvni.App/Logica/VereditoDaLinha.cs` (textos do chip: "98,84 ≥ 10 · atende", "aceito: difere 0,10 pp", etc.)
- Modify: `src/Pmvni.App/MainWindow.JanelaGrupo.cs` (`MontarPropriedadesLinha` para `indices/*`: seções "Valores" — Cálculo, No projeto, Limite da zona — e "Textos" — Descrição, Texto da situação; o resto dos campos continua como `LinhaDeCampo`), `src/Pmvni.App/Logica/JanelaGrupo.cs` (`OrientacaoDosCampos`: orientações do desenho 2-indice.png; corrigir `texto` de índice que hoje mostra a orientação de figura), `src/Pmvni.App/Estilos.xaml` se precisar de estilo de chip.
- Test: `tests/Pmvni.Revisao.Testes/VereditoDaLinhaTestes.cs`; roteiro em `src/Pmvni.App/Roteiro.cs` (etapa nova: editar o divisor pela janela, validar e conferir resultado e situação; aceitar com motivo e conferir "Manual").

**Interfaces:**
- Consumes: `ContaEditavel`, `LimiteEditavel` (T1); `DefinirVeredito`, `TabelasRevisao.VereditoEhManual` (T2); `EditarTextoAsync(id, campo, texto)`; `EdicoesPendentes`.
- Comportamento: mudar número ou operador marca pendente (rodapé conta); ✓ grava o texto reescrito do campo (`calculo`, `projeto` ou `limite`) pela rota de sempre, que já refaz resultado, "No projeto", situação e diagramas; o chip mostra o veredito atual; menu do chip aplica `DefinirVeredito` (pede o motivo na caixa logo abaixo; o ✓ da linha aplica veredito + motivo). A faixa do topo mostra "pelo cálculo: atende o limite" ao lado da etiqueta de situação. Linha sem conta legível: cai no `LinhaDeCampo` de texto, como hoje.
- [ ] Testes de `VereditoDaLinha` primeiro (textos do chip para atende, não atende, difere, manual); implementar; build; suíte verde; commit.

### Task 4: Janela do ambiente com ✓ (esquadrias, mínimo e resultado)

**Files:**
- Modify: `src/Pmvni.App/MainWindow.JanelaGrupo.cs` (`MontarEsquadrias`, `LinhaDaEsquadria`, mínimo), `src/Pmvni.App/Logica/JanelaGrupo.cs` (orientações do desenho 3-ambiente.png)
- Test: `tests/Pmvni.Revisao.Testes/EsquadriasTestes.cs` (casos novos se a lógica mudar); roteiro (editar largura, ver pendente, ✓ aplica).

**Interfaces:**
- Consumes: `LinhaDeConta` (T3) para "Mínimo" (piso ÷ fração = mínimo) e "Resultado" (vão total, comparação ≥, chip de veredito com `DefinirVeredito`).
- Comportamento conforme 3-ambiente.png: seção "Ambiente" (Nome; "Ambientes iguais e piso"), "Esquadrias (vãos)" com cada vão numa linha (largura × altura = área só leitura, tipo em menu Janela/Porta/Outro, descrição) com ✓ e lixeira, "+ Adicionar esquadria"; "Mínimo exigido" (Mínimo, Resultado, Base do mínimo). As caixas deixam de aplicar em `LostFocus`: entram em `EdicoesPendentes` e só o ✓ aplica (`AplicarNasEsquadriasAsync`). A conta ao vivo (`AtualizarContaDasEsquadrias`) continua mostrando o resultado antes do ✓.
- [ ] Teste/roteiro primeiro onde houver lógica; implementar; build; suíte verde; commit.

### Task 5: Chamada ligada ao índice

**Files:**
- Create: `src/Pmvni.Revisao/LigacaoChamadas.cs`
- Modify: `src/Pmvni.Revisao/RecalculoIndices.cs` (quando a situação de um índice muda, a chamada ligada acompanha no mesmo `Lote`), `src/Pmvni.App/MainWindow.JanelaGrupo.cs` (faixa: "segue o Índice NN" + botão "Abrir índice"; etiqueta "Ligado ao Índice NN" no Texto), `src/Pmvni.App/Logica/JanelaGrupo.cs` (orientações do 4-chamada.png)
- Test: `tests/Pmvni.Revisao.Testes/LigacaoChamadasTestes.cs`

**Interfaces:**
- Produces: `static string? LigacaoChamadas.IndiceDaChamada(Projeto p, string linhaChamada)` (casa o `titulo` da chamada com o `nome` do índice, normalizado: sem acento, minúsculas, sem sigla entre parênteses; ou o `ancora` conhecido → índice; null quando não casa); `static string SituacaoDaChamada(string situacaoIndice)` (mapa de `Situacoes.SitIndice` para as situações válidas de chamada — conferir `Composicao/Kit/Situacoes.cs`).
- Regra: a chamada segue o índice enquanto a situação dela for a que o índice daria (não foi mudada à mão); mudada à mão, fica.
- [ ] Testes primeiro (casa por título com e sem acento/sigla; não casa → null; mudar situação do índice arrasta a chamada ligada; chamada com situação manual não muda); implementar; suíte verde; commit.

### Task 6: Capa com menus e Figura com prancha em menu

**Files:**
- Modify: `src/Pmvni.Revisao/Linhas.cs` (`capa/01` passa a expor `rotulo_data`, `data`, `processo`, `requerente`, `protocolo`, `quadros/N/cor|titulo|destaque|apoio`, `pontos_confirmar`), validação de `cor` contra as classes aceitas pelo kit e pelo modelo (`modelo_relatorio.html`, `Conferencia.cs`), `src/Pmvni.App/MainWindow.JanelaGrupo.cs` (janela da capa conforme 7-capa.png: Tipo e data — menu ANÁLISE/REANÁLISE + `CalendarDatePicker`; Processo; Requerente; Protocolo; Quadros com menu de cor e título, destaque, apoio; Pontos a confirmar; faixa "A capa não tem situação" e "Sempre no relatório" travado), `MontarPropriedadesFigura` (Prancha em `ComboBox` editável com as sugestões de `RecortePrancha.SugerirPrancha` dos PDFs do processo + pranchas das outras figuras; notas numeradas com título e texto como no 5-figura.png), `src/Pmvni.App/Logica/JanelaGrupo.cs` (orientações)
- Test: `tests/Pmvni.Revisao.Testes/CapaEditavelTestes.cs`, `tests/Pmvni.Revisao.Testes/PranchasDaFiguraTestes.cs` (lista de pranchas sem repetição, ordenada)

**Interfaces:**
- Produces: `static IReadOnlyList<string> PranchasDaFigura.Opcoes(string? pmvrel, IEnumerable<string?> pranchasExistentes)` em `Logica`.
- [ ] Testes primeiro (capa: cada campo novo editável e gravado; cor inválida recusada; data no formato do kit; pranchas); implementar; suíte verde; commit.

### Task 7: Situação e volumetria simples, remodeladas pela IA com versões

**Files:**
- Create: `src/Pmvni.App/Logica/VersoesDoDiagrama.cs`
- Modify: `src/Pmvni.App/MainWindow.Diagrama.cs`, `src/Pmvni.App/MainWindow.JanelaGrupo.cs` (janela de `planta/01` e `volumetria/01` conforme 8-situacao.png e 9-volumetria.png: prévia do desenho, "Ampliar", seção "Remodelar com a IA" com pedido, botão "Remodelar", sugestões em botões, versões em botões; "Textos do desenho" com `LinhaDeCampo`)
- Test: `tests/Pmvni.Revisao.Testes/VersoesDoDiagramaTestes.cs`

**Interfaces:**
- Produces: `sealed class VersoesDoDiagrama` (por vista: `Original`, `Adicionar(string rotulo, IReadOnlyList<Comando> comandos)`, `Escolhida`, `Escolher(int)`, `Limpar()`), guardando os comandos que a IA propôs (`IaRecalculoIndices.Ler`/`LerNovasChamadas`) sem aplicar.
- Comportamento: "Remodelar" chama a IA existente (`AjustarDiagramaComIaAsync` refatorado para devolver os comandos em vez de aplicar); cada resposta vira uma versão; clicar numa versão mostra a prévia (SVG de `Diagrama.PlantaSvg`/`VolumetriaSvg` sobre o projeto candidato de `SessaoRevisao.Testar`); o ✓ aplica a versão escolhida como um `Lote` (um Desfazer). Resposta inválida: nenhuma versão, aviso. Rodapé: "Versão N ainda não validada".
- [ ] Testes primeiro (adicionar/escolher/limpar versões; versão 1 = original sem comandos); implementar; suíte verde; commit.

### Task 8: Mapa simples ligado ao QGIS com o quadro do terreno

**Files:**
- Modify: `src/Pmvni.Imoveis/...` (`OpcoesMapa`: quais dados entram no quadro do terreno — Inscrição, Proprietário, Endereço, Área na base, Área declarada, Zoneamento; e ajustes de enquadramento/vizinhos que a IA pode pedir), `src/Pmvni.App/MainWindow.JanelaGrupo.cs` + arquivo novo `src/Pmvni.App/MainWindow.Mapa.cs` (janela da localização conforme 10-mapa.png: situação da identificação em menu Confirmado/A confirmar/Divergente, prévia do mapa, "Atualizar do QGIS" (refaz pelo `MapaParaAnalise.Gerar` com a base de Ajustes), "Ampliar", escolhas do quadro do terreno, "Ajustar o mapa com a IA" (a IA traduz o pedido em `OpcoesMapa`, nunca muda dados), dados da base só leitura com marcas para tirar linhas da tabela, texto da seção), `src/Pmvni.Revisao` (comando que troca `localizacao.imagem/legenda/dados` por um mapa novo num `Lote`, com Desfazer)
- Test: `tests/Pmvni.Imoveis.Testes/QuadroDoTerrenoTestes.cs` (opções escolhem as linhas do quadro), `tests/Pmvni.Revisao.Testes/MapaDoRelatorioTestes.cs` (comando de troca e Desfazer)

**Interfaces:**
- Consumes: `Imoveis.MapaParaAnalise.Gerar`, `MapaLocalizacao.Gerar`, `ImagemPng`.
- O quadro do terreno fica no canto superior esquerdo do mapa (já é o `MapaSvg.QuadroDoLote`); as escolhas só filtram o que aparece nele.
- Sem pasta QGIS configurada: botões de atualizar/ajustar desabilitados com o motivo.
- [ ] Testes primeiro; implementar; suítes verdes; commit.

### Task 9: Documentação, roteiro e conferência final

- [ ] `CHANGELOG.md` (Em preparação), `README.md`, `docs/notas-tecnicas.md` (seções novas), roteiro com as etapas novas; rodar o roteiro fora do pacote (`explorer.exe tools\roteiro.cmd` com a publicação de teste em `tests/saida/publicacao-roteiro`) e conferir tudo verde; commit.
