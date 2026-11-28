# Janela flutuante de edição por grupo — Fase 1 — Plano de implementação

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Trocar a edição na folha e o painel Propriedades por uma janela flutuante, aberta ao clicar num grupo, com caixas que só aplicam no ✓, IA por caixa, marca de visibilidade, situação em etiqueta e chave "No relatório".

**Architecture:** O conteúdo que hoje o painel Propriedades monta (`MainWindow.Propriedades.cs`, `MainWindow.TextosDoRelatorio.cs`) passa a ser montado dentro de uma janela sobreposta à folha (`JanelaGrupo`, um `Border` arrastável num `Canvas` por cima do `Navegador` em `PaginaRelatorios.xaml`). A lógica sem WinUI (edições pendentes, textos de orientação, decisão ao fechar) fica em `Pmvni.App/Logica/JanelaGrupo.cs`, compilada também pelos testes. A coluna do painel Propriedades e o comando `exibir.propriedades` saem.

**Tech Stack:** C# / .NET 10, WinUI 3, WebView2 (`paginador.js` sem mudança), xUnit (`tests/Pmvni.Revisao.Testes`), roteiro da tela (`src/Pmvni.App/Roteiro.cs`, rodado por `tools/roteiro.cmd`).

**Spec:** `docs/esbocos-janela/LEIA-ME.md` e os PNG de `docs/esbocos-janela/` (0-padroes e 1 a 10).

## Global Constraints

- Glifos só de `Logica/Glifos.cs` (Segoe Fluent): validar ``, IA `Glifos.Ia` (``), enviar ``, restaurar `Glifos.Restaurar`, desfazer `Glifos.Desfazer`, refazer `Glifos.Refazer`, histórico ``, fechar `Glifos.Fechar`, orientação ``. Novos glifos entram em `Glifos.cs` com nome.
- Botão só de ícone: 32 × 32 px. Botão com texto: altura 32 px, glifo 14 px. Caixas: altura mínima 32 px. Rótulo 12 px semibold acima; orientação 12 px em `TextFillColorSecondaryBrush` abaixo.
- Destaque `#1E7A46` (já é o `SystemAccentColor` do app). Cores das situações: as de `EtiquetasSituacao`.
- Textos da interface em português do Brasil, frases curtas, sem jargão técnico.
- Digitar não aplica: só ✓ ou Enter aplica; Esc volta ao gravado.
- Mudar a situação não exige justificativa.
- Fechar com edição pendente pergunta: "Validar tudo", "Descartar", "Voltar".
- O painel Propriedades sai de vez.
- Toda build termina com a limpeza de `tools/build-release.ps1` (regra do usuário).

## Fora desta fase (planos próprios depois)

- **Fase 2:** cálculo editável nos índices e ambientes (operadores e comparação em menu), veredito com menu e etiqueta "Manual" com motivo (campo novo no `.rpmvni`), situação seguindo o veredito.
- **Fase 3:** chamada ligada ao índice, capa com menus de tipo, data e cor dos quadros, prancha da figura em menu, situação e volumetria remodeladas pela IA com versões, mapa simples ligado ao QGIS com o quadro do terreno.

Nesta fase esses grupos já abrem na janela nova com as caixas de texto que têm hoje.

## Review Focus

1. Clicar em outro item com edição pendente: a janela pergunta antes de trocar de grupo (mesma regra do fechar).
2. Desfazer (Ctrl+Z) com a janela aberta: o conteúdo da janela acompanha o desfeito, e a caixa em edição não perde o texto digitado.
3. Item excluído (fora do PDF): a janela abre só para leitura, com a chave "No relatório" desligada e a opção de religar.
4. Janela estreita (1366 px): a janela flutuante cabe na área da folha e pode ser arrastada sem sair dela.
5. A IA responde com texto inválido ou é cancelada: a caixa continua como estava e nada fica pendente.

---

### Task 1: A justificativa deixa de ser exigida

**Files:**
- Modify: `src/Pmvni.Revisao/ConferenciaRevisao.cs` (`Erros`, `FaltaJustificativa`)
- Modify: `src/Pmvni.Revisao/Pendencias.cs:26`
- Modify: `src/Pmvni.Revisao/RecalculoIndices.cs:158` (texto que manda escrever justificativa)
- Test: `tests/Pmvni.Revisao.Testes/ConferenciaRevisaoTestes.cs`

**Interfaces:**
- Produces: `ConferenciaRevisao.Erros(Projeto)` não lista mais "sem justificativa"; `ConferenciaRevisao.FaltaJustificativa` e `TabelasRevisao.FaltaJustificativa` são removidos.

- [ ] **Step 1: Ajustar os testes.** Em `ConferenciaRevisaoTestes.cs`, os testes que esperam o erro "sem justificativa" passam a esperar `Erros(p)` vazio depois de `s.Aplicar(new DefinirSituacao(id, "ATENDE"))` sem justificativa. Novo teste `SituacaoMudadaSemJustificativaNaoBloqueia` (item e linha de índice).
- [ ] **Step 2: Rodar e ver falhar.** `dotnet test tests/Pmvni.Revisao.Testes -c Release --filter ConferenciaRevisaoTestes` → FAIL.
- [ ] **Step 3: Implementar.** Tirar os dois laços de justificativa de `Erros`; `Pendencias.Pendente` fica `Motor.SituacaoEfetiva(it) != "ATENDE"`; apagar os dois `FaltaJustificativa` e seus usos no app (`MainWindow.Propriedades.cs:132,184`, `MainWindow.Revisao.cs:859`); a frase de `RecalculoIndices.cs:158` passa a "Confira-a na janela do índice."
- [ ] **Step 4: Rodar.** O mesmo filtro e depois `dotnet test tests/Pmvni.Revisao.Testes -c Release` → PASS.
- [ ] **Step 5: Commit** `Revisão: mudar a situação não exige mais justificativa`.

### Task 2: Lógica da janela (pendências, orientação, fechar)

**Files:**
- Create: `src/Pmvni.App/Logica/JanelaGrupo.cs`
- Test: `tests/Pmvni.Revisao.Testes/JanelaGrupoTestes.cs`

**Interfaces:**
- Produces:
  - `public enum RespostaFechamento { Validar, Descartar, Voltar }`
  - `public sealed class EdicoesPendentes` com `void Digitado(string campo, string texto, string gravado)` (registra se `TextoEditado.Normalizar(texto) != TextoEditado.Normalizar(gravado)`, remove se igual), `bool Pendente(string campo)`, `string? Texto(string campo)`, `IReadOnlyList<(string Campo, string Texto)> Todas()` (na ordem de digitação), `void Validado(string campo)`, `void Limpar()`, `int Quantidade`.
  - `public static class OrientacaoDosCampos` com `string Para(string campo)`: textos de `docs/esbocos-janela` — `titulo` "Assunto do item em poucas palavras, sem ponto final. Ex.: “Escada: largura e degraus”."; `verificacao` "O que foi conferido no projeto: medidas encontradas, mínimo exigido e a conta. Cite os números como estão nas pranchas."; `providencia` "O que o requerente deve corrigir ou apresentar. Se não houver nada, comece com “Nenhuma correção”."; `base_legal` "Lei, artigo e parágrafo que fundamentam a exigência. Ex.: “Código de Obras (LC nº 70/1990), art. 95”."; `referencia` "Prancha e vista onde está a informação, e a figura do relatório. Ex.: “ARQ 02/03, corte BB. Figura 4”."; figura `titulo` "O que a figura mostra, em uma linha."; `prancha` "Prancha de onde a figura foi recortada."; `fonte` "De onde veio a imagem."; `texto` (legenda) "O que o leitor deve olhar na figura."; nota `…/elemento` "Título da nota: o elemento e o problema, em uma linha."; nota `…/texto` "Texto da nota: o que corrigir ou apresentar, com o item da análise entre parênteses."; qualquer outro campo → "Escreva como deve sair no relatório."
  - `public static string RotuloDoRodape(int pendentes)`: 0 → "Sem edições pendentes"; 1 → "1 edição não validada"; n → "{n} edições não validadas".

- [ ] **Step 1: Escrever os testes** `JanelaGrupoTestes`: `DigitarIgualAoGravadoNaoFicaPendente`, `DigitarDiferenteFicaPendenteEValidarLimpa`, `TodasSaemNaOrdemDeDigitacao`, `OrientacaoDeCampoDesconhecidoEhAPadrao`, `RodapeConjugaPlural` (0, 1, 3 com os textos acima).
- [ ] **Step 2: Rodar e ver falhar.** `dotnet test tests/Pmvni.Revisao.Testes -c Release --filter JanelaGrupoTestes` → não compila.
- [ ] **Step 3: Implementar** `Logica/JanelaGrupo.cs` (o projeto de testes já compila `Logica\*.cs`).
- [ ] **Step 4: Rodar** o filtro → PASS.
- [ ] **Step 5: Commit** `Janela do grupo: pendências, orientação e rodapé`.

### Task 3: Pergunta ao fechar com pendências

**Files:**
- Modify: `src/Pmvni.App/Perguntas.cs` (interface `IPerguntas` e a implementação com `ContentDialog`)
- Modify: `src/Pmvni.App/Roteiro.cs` (`PerguntasFixas`)

**Interfaces:**
- Produces: `Task<RespostaFechamento> PerguntarFechamentoAsync(int pendentes)` em `IPerguntas`. Diálogo: título "Há edições não validadas", texto `RotuloDoRodape(pendentes)` + " nesta janela.", botões "Validar tudo" (primário), "Descartar" (secundário), "Voltar" (fechar). `PerguntasFixas` responde a propriedade `Fechamento` (padrão `Validar`) e registra em `Feitas` "fechamento {n}".

- [ ] **Step 1: Implementar** o método nas duas classes.
- [ ] **Step 2: Compilar** `dotnet build src/Pmvni.App -c Release -p:Platform=x64` → sem erros.
- [ ] **Step 3: Commit** `Pergunta ao fechar a janela com edições pendentes`.

### Task 4: Peças visuais da janela

**Files:**
- Create: `src/Pmvni.App/Controles/LinhaDeCampo.cs`
- Modify: `src/Pmvni.App/Estilos.xaml` (estilos `PmvniJanelaGrupo*`)
- Modify: `src/Pmvni.App/Logica/Glifos.cs` (`Validar = ""`, `Enviar = ""`, `Historico = ""`, `Orientacao = ""`, se ainda não existirem com outro nome)

**Interfaces:**
- Produces: `sealed class LinhaDeCampo : Border` com
  - construtor `LinhaDeCampo(string campo, string rotulo, string orientacao, bool editavel, bool podeOcultar)`;
  - propriedades `TextBox Caixa`, `CheckBox? Visivel`, `Button Validar`, `Button Ia`, `Border Marca` (etiqueta "Não validado"), `Button Restaurar` (etiqueta "alterado" + Restaurar, como hoje);
  - eventos `event Func<string, string, Task>? AoValidar` (campo, texto), `event Func<string, string, Task>? AoPedirIa` (campo, pedido), `event Func<string, bool, Task>? AoMudarVisibilidade`, `event Action<string, string>? AoDigitar` (campo, texto);
  - método `void Mostrar(string gravado, bool pendente, bool alterado, bool? visivel)` que troca valores sem roubar o foco da caixa (mesma regra de `TemFoco` de hoje);
  - layout: colunas `20 | * | 32 | 32`, espaçamento 12, padding 12, fundo `CardBackgroundFillColorDefaultBrush`, canto 6; a linha da IA aparece abaixo da caixa ao clicar em IA (caixa de pedido + botão "Melhorar" com `Glifos.Enviar`) e some depois da resposta; Enter na caixa = Validar, Esc = volta ao gravado.

- [ ] **Step 1: Implementar** `LinhaDeCampo` e os estilos, seguindo `docs/esbocos-janela/0-padroes.png`.
- [ ] **Step 2: Compilar** o app → sem erros.
- [ ] **Step 3: Commit** `Peças da janela do grupo: linha de campo`.

### Task 5: A janela flutuante no lugar do painel Propriedades

**Files:**
- Modify: `src/Pmvni.App/Paginas/PaginaRelatorios.xaml` (sai a coluna 2 `PainelPropriedades`; entra, sobre o `Navegador`, um `Canvas x:Name="CamadaJanelaGrupo"` com o `Border x:Name="JanelaGrupo"`: cabeçalho `JanelaGrupoTipo`, `JanelaGrupoTitulo`, botões `JanelaGrupoDesfazer`, `JanelaGrupoRefazer`, `JanelaGrupoHistorico` (abre um `Flyout` com `PropHistorico`), `JanelaGrupoFechar`; faixa `JanelaGrupoSituacao` (uma `EtiquetaSituacao`), `JanelaGrupoNoRelatorio` (`ToggleSwitch`); corpo `ScrollViewer` com `PropCampos`; rodapé `JanelaGrupoEstado`, `PropRestaurarOriginal`, `JanelaGrupoConcluir`)
- Modify: `src/Pmvni.App/MainWindow.Propriedades.cs` → renomear para `MainWindow.JanelaGrupo.cs`
- Modify: `src/Pmvni.App/MainWindow.xaml.cs` (linhas 360, 447-466, 1069, 1094: saem as referências a `PainelPropriedades` e `ExibirPropriedades`)
- Modify: `src/Pmvni.App/Logica/ComandosApp.cs` (sai `ExibirPropriedades`), `src/Pmvni.App/Logica/Ajustes.cs` (o campo `PainelPropriedades` fica só para ler arquivos antigos, marcado `[Obsolete]`)

**Interfaces:**
- Consumes: `EdicoesPendentes`, `RespostaFechamento`, `IPerguntas.PerguntarFechamentoAsync`, `LinhaDeCampo`.
- Produces (em `MainWindow`):
  - `void AbrirJanelaGrupo(string? campoEmFoco = null)`: mostra a janela para a seleção atual (item, linha, figura ou texto do modelo), posicionada à direita do grupo clicado, dentro da área da folha;
  - `Task<bool> FecharJanelaGrupoAsync()`: com pendências chama `PerguntarFechamentoAsync`; `Validar` aplica todas pela rota de `EditarTextoAsync`, `Descartar` limpa, `Voltar` devolve `false`;
  - `bool JanelaGrupoAberta`.
  - Arrastar: `PointerPressed/Moved/Released` no cabeçalho, limitado ao `Canvas`.
  - Largura fixa 560 px; altura máxima = altura da área da folha − 32.

- [ ] **Step 1: Mover** o XAML do conteúdo do painel para a janela e apagar a coluna 2.
- [ ] **Step 2: Trocar** em `MainWindow.JanelaGrupo.cs` o que mostrava/recolhia o painel (`AjustarPropriedadesALargura`, `MostrarPropriedades`, `PropriedadesVisivel`) por `AbrirJanelaGrupo`/`FecharJanelaGrupoAsync`/`JanelaGrupoAberta`.
- [ ] **Step 3: Faixa de estado.** `PropSituacao` (ComboBox) → `JanelaGrupoSituacao` (etiqueta que abre o menu de `MostrarMenuDaEtiquetaAsync`); `PropNoPdf` → `JanelaGrupoNoRelatorio` (mesmos comandos de hoje: `Excluir`/`Restaurar` no item, `DefinirVisibilidadeDoCampo(linha, "", …)` na linha, `DefinirTextoDoModelo` no bloco, `ExcluirFigura`/`RestaurarFigura` na figura). Saem `PropJustificativa*` e `PropAjustar*` (o "Ajustar o item com a IA" do item inteiro).
- [ ] **Step 4: Compilar** o app → sem erros.
- [ ] **Step 5: Commit** `Janela flutuante no lugar do painel Propriedades`.

### Task 6: Caixas com validação, IA por caixa e visibilidade à esquerda

**Files:**
- Modify: `src/Pmvni.App/MainWindow.JanelaGrupo.cs` (`MontarCampos`, `AplicarCampoDoPainelAsync`)
- Modify: `src/Pmvni.App/MainWindow.TextosDoRelatorio.cs` (`EditarCampoComIaAsync`, `MontarPropriedadesTextoDoModelo`, `MontarPropriedadesFigura`)

**Interfaces:**
- Consumes: `LinhaDeCampo`, `EdicoesPendentes`, `OrientacaoDosCampos.Para`, `RotuloDoRodape`.
- Produces: `Task EditarCampoComIaAsync(string id, string campo, string nome, string pedido)` (o pedido vem da linha da IA, não mais de `PedirTextoAsync`); a resposta entra como texto **pendente** na caixa (o usuário valida com ✓).

- [ ] **Step 1:** `MontarCampos` cria uma `LinhaDeCampo` por campo; o `CheckBox` de visibilidade vai para a coluna da esquerda (hoje é `ControleVisibilidade`); a orientação vem de `OrientacaoDosCampos.Para(campo)`.
- [ ] **Step 2:** `LostFocus` deixa de aplicar. `AoDigitar` → `pendentes.Digitado(...)`, marca "Não validado", ✓ com estilo de destaque, rodapé com `RotuloDoRodape`. `AoValidar` → `EditarTextoAsync` e `pendentes.Validado`.
- [ ] **Step 3:** IA: `AoPedirIa` → `EditarCampoComIaAsync(id, campo, nome, pedido)`; resposta válida vira pendente; inválida ou cancelada mostra o aviso de hoje e não toca na caixa.
- [ ] **Step 4:** Nos grupos do modelo (`grupo-…`), os botões de navegação viram `Button`s com estilo de botão com texto e glifo `Glifos.AbrirGrupo` (``), no topo do corpo.
- [ ] **Step 5: Compilar e abrir** um `.rpmvni` pelo `tools/roteiro.cmd` ou pelo app (via `explorer.exe`): digitar não aplica, ✓ aplica, Esc volta, IA preenche e espera o ✓.
- [ ] **Step 6: Commit** `Janela do grupo: validar no ✓, IA por caixa e visibilidade à esquerda`.

### Task 7: A folha deixa de ser editável

**Files:**
- Modify: `src/Pmvni.App/MainWindow.Revisao.cs` (`AoEventoDaPaginaAsync`, `IniciarEdicaoAsync`, `EditarSelecionadoAsync`, `SelecionadoNaPagina`, `MostrarMenuContexto`)

**Interfaces:**
- Consumes: `AbrirJanelaGrupo`, `FecharJanelaGrupoAsync`, `JanelaGrupoAberta`.

- [ ] **Step 1:** `selecionado` → se a janela tem pendências e o grupo é outro, `FecharJanelaGrupoAsync()`; `Voltar` reseleciona o grupo anterior. Depois `SelecionadoNaPagina` e `AbrirJanelaGrupo(campo)`.
- [ ] **Step 2:** `pedirEdicao` e o comando "Editar texto" (F2) → `AbrirJanelaGrupo(campo)` com foco na caixa; `IniciarEdicaoAsync` e a chamada `editarCampo` à página saem (o `paginador.js` fica como está).
- [ ] **Step 3:** Clique fora de qualquer grupo (ref nulo) e Esc com a janela em foco → `FecharJanelaGrupoAsync()`.
- [ ] **Step 4:** O menu de contexto troca "Editar texto" por "Editar…" (abre a janela).
- [ ] **Step 5: Commit** `Folha só para leitura: o clique abre a janela do grupo`.

### Task 8: Roteiro da tela, build e limpeza

**Files:**
- Modify: `src/Pmvni.App/Roteiro.cs` (passos 688, 762-795, 825, 957, 993-1005 e os que leem `TextoPropriedadesTitulo`)
- Modify: `CHANGELOG.md`, `README.md` (módulo Relatórios), `docs/notas-tecnicas.md`
- Modify: `recriar.json` só se mudar alguma dependência (não deve mudar)

- [ ] **Step 1:** No roteiro, `TextoPropriedadesTitulo` passa a ler `JanelaGrupoTitulo`; o passo das Propriedades recolhendo vira "fechar a janela"; os passos de edição na folha viram "abrir a janela, digitar, ✓"; novo passo "fechar com pendência" com `PerguntasFixas.Fechamento = Descartar` e conferência de que o texto não mudou; o passo da justificativa passa a esperar exportação liberada.
- [ ] **Step 2:** `dotnet test EditorRelatoriosPMVNI.sln -c Release -p:Platform=x64` → todos passam.
- [ ] **Step 3:** Rodar o roteiro fora do pacote: `explorer.exe tools\roteiro.cmd`; ler o resultado que ele grava e conferir "todo verde".
- [ ] **Step 4:** `powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\tools\build-release.ps1 -SemGitHub` → executável em `Aplicativo\` e limpeza feita.
- [ ] **Step 5: Commit** `Janela flutuante de edição por grupo (fase 1)`.
