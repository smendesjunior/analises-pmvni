using System.Globalization;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Pmvni.Acompanhamento;
using LinhaAc = Pmvni.Acompanhamento.LinhaProcesso;
using Coluna = Pmvni.Acompanhamento.Coluna;

namespace Pmvni.App;

/// <summary>O formulário "Novo processo" / "Editar processo" do Acompanhamento (redesenhado em 2026-12-06).
/// <list type="bullet">
/// <item>Cabeçalho próprio: o número do processo em destaque, requerente e profissional, a etiqueta do status (muda ao escolher outro),
/// os dias sem atualização e o contador de alterações.</item>
/// <item>Cartões por seção (Identificação, Andamento, Observação e marcas), em duas colunas quando a janela é larga e empilhados quando
/// estreita; uma rolagem só, a do corpo, quando a janela é baixa (sem rolagem dentro de cartão).</item>
/// <item>Inscrição imobiliária, Local e Profissional preenchidos sozinhos ao abrir (relatório, consulta QGIS, BCI, carimbo da prancha; o
/// endereço vem do cadastro pela inscrição), com a lâmpada no rótulo e a origem no pé do cartão; a coluna da inscrição é criada na
/// planilha ao gravar o primeiro valor.</item>
/// <item>Status, Prioridade e Aprovação como botões-etiqueta nas cores da formatação condicional da planilha (clicar na escolhida de novo
/// deixa em branco); valor fora da lista continua como etiqueta própria.</item>
/// <item>Colunas de marca ("x") como botões de alternar com o glifo de etiqueta; rótulos à esquerda com ícone; lápis no rótulo do
/// campo alterado.</item>
/// <item>Datas digitadas ("5/11/26", "hoje") ou escolhidas no calendário, e apagáveis; Observação em várias linhas.</item>
/// </list>
/// "Gravar na planilha" só fica habilitado com alguma mudança válida; a lógica está em <see cref="FormularioProcesso"/>, coberta por testes.</summary>
public sealed partial class MainWindow
{
    /// <summary>Um campo do formulário: a coluna, o valor da planilha, a leitura do controle (null = inválido, como uma data errada),
    /// o controle que recebe o foco e o lápis que aparece no rótulo quando o valor muda.</summary>
    sealed record CampoDoProcesso(Coluna Coluna, ValorNovo Antes, Func<ValorNovo?> Ler, Control Controle, UIElement? Alterado);

    const double LarguraLarga = 940, LarguraEstreita = 640, EspacoEtiquetas = 8, MargemRolagem = 14;

    static Style Estilo(string chave) => (Style)Application.Current.Resources[chave];

    static string GlifoDoCampo(ChaveColuna k) => k switch
    {
        ChaveColuna.Processo => Glifos.Documento,
        ChaveColuna.Numero => Glifos.Lista,
        ChaveColuna.Requerente => Glifos.Pessoas,
        ChaveColuna.Local => Glifos.Mapa,
        ChaveColuna.Profissional => Glifos.Conta,
        ChaveColuna.Inscricao => Glifos.Chave,
        ChaveColuna.Status => Glifos.Situacao,
        ChaveColuna.Prioridade => Glifos.Alerta,
        ChaveColuna.Aprovacao => Glifos.Validar,
        ChaveColuna.DataInicial => Glifos.Ano,
        ChaveColuna.Recebido => Glifos.Entrada,
        ChaveColuna.Atualizacao => Glifos.Atualizar,
        ChaveColuna.Observacao => Glifos.Comentario,
        _ => Glifos.Texto,
    };

    /// <summary>O formulário do processo (todas as colunas, menos as calculadas). <paramref name="l"/> null = processo novo.</summary>
    async Task EditarProcessoAsync(LinhaAc? l)
    {
        if (planilha is not { AbaPedidaAusente: false } p || !PodeEditarPlanilha(p)) return;
        if (l is not null && !p.Linhas.Contains(l)) return;
        var novo = l is null;
        var hoje = DateTime.Today;
        var campos = new List<CampoDoProcesso>();
        Action atualizar = () => { };
        void Mudou() => atualizar();
        CampoDoProcesso? campoProcesso = null;
        string NumeroNoFormulario() => campoProcesso is null ? l?.ProcessoNormalizado ?? ""
            : FormularioProcesso.NumeroDoProcesso(campoProcesso.Ler() ?? ValorNovo.Vazio);
        Control? focoInicial = null;
        CheckBox? atualizarHoje = null;
        var colAtualizacao = p.Coluna(ChaveColuna.Atualizacao);
        var colStatus = p.Coluna(ChaveColuna.Status);
        detectados.TryGetValue(l?.ProcessoNormalizado ?? "", out var achados);
        // Local, Profissional e Inscrição: a caixa e a nota "Detectado…" embaixo dela (preenchimento automático ao abrir e endereço pela inscrição).
        var automaticos = new Dictionary<ChaveColuna, (TextBox Caixa, Action<string?> Nota)>();
        var fechado = false;
        // A origem de cada valor preenchido sozinho, resumida numa linha no pé do cartão Identificação (a lâmpada no rótulo marca o campo).
        var origens = new Dictionary<ChaveColuna, string>();
        var resumoOrigens = NotaDeOrigens();
        void MostrarOrigens()
        {
            static string Nome(ChaveColuna k) => k switch { ChaveColuna.Inscricao => "Inscrição", ChaveColuna.Local => "Local", _ => "Profissional" };
            var ordem = new[] { ChaveColuna.Inscricao, ChaveColuna.Local, ChaveColuna.Profissional };
            var partes = origens.OrderBy(o => Array.IndexOf(ordem, o.Key)).GroupBy(o => o.Value)
                .Select(g => string.Join(" e ", g.Select(o => Nome(o.Key))) + ": " + g.Key).ToList();
            resumoOrigens.Mostrar(partes.Count == 0 ? null : "Preenchido sozinho — " + string.Join(" · ", partes));
        }

        // ---- cabeçalho: número, pessoas, status, dias e alterações ----
        var seloStatus = new Border { VerticalAlignment = VerticalAlignment.Center };
        void MostrarStatus(string valor) =>
            seloStatus.Child = valor.Length == 0 || colStatus is null ? null : EtiquetaStatus(valor, colStatus.CorDe(valor, null));
        MostrarStatus(novo ? (colStatus is null ? "" : FormularioProcesso.ValorInicialNovo(colStatus)) : l!.Status);
        var contador = new TextBlock { Style = Estilo("PmvniSecondaryTextStyle"), HorizontalAlignment = HorizontalAlignment.Right, TextAlignment = TextAlignment.Right };
        var cabecalho = CabecalhoDoProcesso(p, l, novo, seloStatus, contador);

        // ---- um campo por coluna ----
        FrameworkElement Campo(Coluna c)
        {
            var rotulo = FormularioProcesso.Rotulo(c);
            var antes = FormularioProcesso.ValorAtual(p, l, c);
            var textoAtual = l is null ? "" : p.TextoDe(l, c);
            var lapis = LapisDeAlterado();
            if (c.Tipo == TipoColuna.Lista)
            {
                var inicial = novo ? FormularioProcesso.ValorInicialNovo(c) : textoAtual;
                var menu = FormularioProcesso.Menu(c.Opcoes, inicial);
                // Grade uniforme: Status e Aprovação em duas colunas, Prioridade em três (as datas embaixo também em três).
                var colunasGrupo = c.Chave == ChaveColuna.Prioridade ? 3 : 2;
                var (grupo, escolhido, primeiro) = GrupoDeEtiquetas(c, rotulo, menu, FormularioProcesso.IndiceNoMenu(menu, inicial), colunasGrupo, item =>
                {
                    if (c.Chave == ChaveColuna.Status) MostrarStatus(item?.Valor ?? "");
                    Mudou();
                });
                campos.Add(new(c, antes, () => FormularioProcesso.ValorDoMenu(escolhido()), primeiro, lapis));
                if (c.Chave == ChaveColuna.Status) focoInicial ??= primeiro;
                AutomationProperties.SetName(grupo, rotulo); // cada etiqueta tem o nome próprio ("Status: Despachado")
                return ComRotulo(rotulo, GlifoDoCampo(c.Chave), lapis, null, grupo);
            }
            if (c.Tipo == TipoColuna.Data)
            {
                var data = Planilha.ComoData(l?.Celula(c.Indice) ?? Pmvni.Acompanhamento.Celula.Vazia);
                if (novo && c.Chave == ChaveColuna.DataInicial) data = DateTime.Now;
                if (novo && c.Chave == ChaveColuna.Atualizacao) data = hoje;
                var original = data;
                var textoOriginal = data is null ? textoAtual : FormularioProcesso.TextoData(data);
                var (caixa, linhaData, aviso) = CampoDeData(rotulo, textoOriginal, hoje, Mudou);
                campos.Add(new(c, antes, () =>
                {
                    // Texto da planilha que não é data ("s/d") e não foi mexido: fica como está.
                    if (caixa.Text.Trim() == textoOriginal.Trim()) return novo ? FormularioProcesso.ValorDaData(original, original) : antes;
                    var lida = FormularioProcesso.LerData(caixa.Text, hoje);
                    return lida.Valida ? FormularioProcesso.ValorDaData(original, lida.Data) : null;
                }, caixa, lapis));
                var painel = ComRotulo(rotulo, GlifoDoCampo(c.Chave), lapis, caixa, linhaData);
                painel.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                Grid.SetRow(aviso, 2);
                painel.Children.Add(aviso);
                return painel;
            }
            var multilinha = c.Chave == ChaveColuna.Observacao || textoAtual.Contains('\n') || textoAtual.Contains('\r');
            // AcceptsReturn antes do texto: com ele desligado, a caixa corta o texto na primeira quebra de linha.
            var tb = new TextBox { AcceptsReturn = multilinha, TextWrapping = multilinha || c.Chave is ChaveColuna.Local or ChaveColuna.Requerente ? TextWrapping.Wrap : TextWrapping.NoWrap };
            tb.Text = multilinha ? FormularioProcesso.TextoParaCaixa(textoAtual) : textoAtual;
            var textoInicial = tb.Text; // antes de sugerir o próximo Nº no formulário de inclusão
            if (multilinha)
            {
                tb.MinHeight = 64;
                tb.VerticalAlignment = VerticalAlignment.Stretch;
                tb.MaxHeight = 140;
                if (c.Chave == ChaveColuna.Observacao) tb.PlaceholderText = "Anotações do andamento (Enter quebra a linha)";
                ScrollViewer.SetVerticalScrollBarVisibility(tb, ScrollBarVisibility.Auto);
            }
            if (c.Chave == ChaveColuna.Processo) tb.PlaceholderText = "00000/" + hoje.Year;
            if (c.Tipo == TipoColuna.Numero && c.Chave is not (ChaveColuna.Processo or ChaveColuna.Inscricao))
            {
                tb.InputScope = new InputScope { Names = { new InputScopeName(InputScopeNameValue.Number) } };
                if (novo && c.Chave == ChaveColuna.Numero)
                    tb.Text = ((int)(p.Linhas.Select(x => x.Celula(c.Indice).Numero ?? 0).DefaultIfEmpty(0).Max() + 1)).ToString(CultureInfo.InvariantCulture);
            }
            tb.TextChanged += (_, _) => Mudou();
            var inscricao = c.Chave == ChaveColuna.Inscricao;
            campos.Add(new(c, antes, () => FormularioProcesso.ValorDaCaixa(c, antes, textoInicial, tb.Text), tb, lapis));
            var painelTexto = ComRotulo(rotulo, GlifoDoCampo(c.Chave), lapis, tb);
            if (c.Chave is ChaveColuna.Local or ChaveColuna.Profissional or ChaveColuna.Inscricao)
            {
                // A lâmpada fica no rótulo, depois do lápis; a origem vai para o resumo do cartão.
                var lampada = new FontIcon { Glyph = Glifos.Lampada, FontSize = 13, Style = Estilo("PmvniIconeDestaqueStyle"), VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Left, Visibility = Visibility.Collapsed };
                AutomationProperties.SetAccessibilityView(lampada, Microsoft.UI.Xaml.Automation.Peers.AccessibilityView.Raw);
                var linhaRotulo = (Grid)painelTexto.Children[0];
                Grid.SetColumn(lampada, 3);
                linhaRotulo.Children.Add(lampada);
                var chave = c.Chave;
                void Mostrar(string? fonte)
                {
                    if (fonte is null) origens.Remove(chave); else origens[chave] = fonte;
                    lampada.Visibility = fonte is null ? Visibility.Collapsed : Visibility.Visible;
                    ToolTipService.SetToolTip(lampada, fonte is null ? null : "Preenchido sozinho: " + fonte);
                    MostrarOrigens();
                }
                automaticos[c.Chave] = (tb, Mostrar);
                if (achados?.FirstOrDefault(x => x.Campo == c.Chave) is { Fonte: { Length: > 0 } fonte } && textoAtual.Length > 0) Mostrar(fonte);
                // Digitar no campo tira a marca (o valor passa a ser de quem digitou).
                tb.BeforeTextChanging += (_, _) => { if (tb.FocusState != FocusState.Unfocused) Mostrar(null); };
            }
            if (inscricao)
            {
                tb.PlaceholderText = "00.00.000.0000.000";
                tb.LostFocus += (_, _) =>
                {
                    if (tb.Text != textoInicial && DadosDoProcesso.SoInscricao(tb.Text) is { } d) tb.Text = DadosDoProcesso.InscricaoParaPlanilha(d);
                };
                tb.TextChanged += (_, _) =>
                {
                    if (ajustes.AcompanhamentoDetectar && DadosDoProcesso.SoInscricao(tb.Text) is { Length: 14 } d)
                        _ = EnderecoPelaInscricaoAsync(d);
                };
            }
            return painelTexto;
        }

        // Local pela inscrição: o endereço do cadastro entra no Local quando ele está vazio ou ainda tem o que o app pôs sozinho.
        string? localAutomatico = null;
        async Task EnderecoPelaInscricaoAsync(string inscricao)
        {
            if (!automaticos.TryGetValue(ChaveColuna.Local, out var local)) return;
            var atual = local.Caixa.Text.Trim();
            if (atual.Length > 0 && !string.Equals(atual, localAutomatico, StringComparison.Ordinal)) return;
            var b = await BaseDoCadastroAsync();
            if (fechado || b is null || await Task.Run(() => DetectorProcesso.EnderecoDoCadastro(b, inscricao)) is not { } endereco) return;
            if (fechado || !ajustes.AcompanhamentoDetectar || !automaticos.TryGetValue(ChaveColuna.Inscricao, out var campo) ||
                DadosDoProcesso.SoInscricao(campo.Caixa.Text) != inscricao) return;
            atual = local.Caixa.Text.Trim();
            if (atual.Length > 0 && !string.Equals(atual, localAutomatico, StringComparison.Ordinal)) return;
            localAutomatico = DadosDoProcesso.ParaPlanilha(endereco);
            local.Caixa.Text = localAutomatico;
            local.Nota("cadastro imobiliário pela inscrição");
        }

        // Ao abrir: o que falta (local, profissional, inscrição) é procurado na pasta do processo e entra sozinho, com a origem embaixo.
        async Task DetectarNoDialogoAsync()
        {
            if (l is null || !ajustes.AcompanhamentoDetectar) return;
            if (!automaticos.Values.Any(a => a.Caixa.Text.Trim().Length == 0)) return;
            if (NumeroAno(l.Processo) is not { } na) return;
            var pasta = (await PastasDeProcessoAsync()).FirstOrDefault(x => x.Numero == na.Numero && x.Ano == na.Ano);
            if (pasta is null || fechado) return;
            var b = await BaseDoCadastroAsync();
            Descoberta d;
            try { d = await Task.Run(() => DetectorProcesso.Descobrir(pasta, b)); }
            catch (Exception e) when (e is not OutOfMemoryException) { RegistroErros.Gravar("acompanhamento.detectar-dialogo", e); return; }
            if (fechado || !ajustes.AcompanhamentoDetectar ||
                !string.Equals(NumeroNoFormulario(), l.ProcessoNormalizado, StringComparison.OrdinalIgnoreCase)) return;
            void Por(ChaveColuna k, string? valor, string? fonte)
            {
                if (string.IsNullOrWhiteSpace(valor) || !automaticos.TryGetValue(k, out var a) || a.Caixa.Text.Trim().Length > 0) return;
                a.Caixa.Text = valor;
                a.Nota(fonte ?? "pasta do processo");
                if (k == ChaveColuna.Local) localAutomatico = valor;
            }
            Por(ChaveColuna.Inscricao, d.Inscricao is null ? null : DadosDoProcesso.InscricaoParaPlanilha(d.Inscricao), d.FonteInscricao);
            Por(ChaveColuna.Local, d.Local is null ? null : DadosDoProcesso.ParaPlanilha(d.Local), d.FonteLocal);
            Por(ChaveColuna.Profissional, d.Autor is null ? null : DadosDoProcesso.ParaPlanilha(d.Autor), d.FonteAutor);
        }

        FrameworkElement Marcador(Coluna c)
        {
            var antes = FormularioProcesso.ValorAtual(p, l, c);
            var marca = FormularioProcesso.MarcaDe(p, c, antes.Texto);
            var rotulo = FormularioProcesso.Rotulo(c);
            var conteudo = new Grid { ColumnSpacing = 8 };
            conteudo.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            conteudo.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            conteudo.Children.Add(new FontIcon { Glyph = Glifos.Etiqueta, Style = Estilo("PmvniIconeAcao") });
            var t = new TextBlock { Text = rotulo, VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(t, 1);
            conteudo.Children.Add(t);
            var b = new ToggleButton { Content = conteudo, IsChecked = FormularioProcesso.Marcado(antes.Texto) };
            AutomationProperties.SetName(b, rotulo);
            Dicas.Aplicar(b, rotulo, $"Grava “{marca}” na coluna {c.Titulo}. Desmarque para deixar a célula em branco.");
            b.Checked += (_, _) => Mudou();
            b.Unchecked += (_, _) => Mudou();
            campos.Add(new(c, antes, () => FormularioProcesso.ValorDoMarcador(b.IsChecked == true, marca), b, null));
            return b;
        }

        Grid Grade(int colunas, IEnumerable<(FrameworkElement El, int Largura)> itens, double espaco = 12)
        {
            var g = new Grid { ColumnSpacing = espaco, RowSpacing = 14 };
            for (var i = 0; i < colunas; i++) g.ColumnDefinitions.Add(new ColumnDefinition());
            int linha = 0, coluna = 0;
            foreach (var (el, largura0) in itens)
            {
                var largura = Math.Min(largura0, colunas);
                if (coluna + largura > colunas) { linha++; coluna = 0; }
                while (g.RowDefinitions.Count <= linha) g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                Grid.SetRow(el, linha);
                Grid.SetColumn(el, coluna);
                Grid.SetColumnSpan(el, largura);
                g.Children.Add(el);
                coluna += largura;
            }
            return g;
        }

        // ---- Identificação ----
        // Processo, Nº e Inscrição (curtos) dividem a primeira linha; Requerente, Local e Profissional (nomes e endereços longos) têm cada um a
        // linha inteira. A Inscrição vem para o lado do Nº mesmo que a planilha a tenha em outra posição.
        var ident = FormularioProcesso.Campos(p, SecaoFormulario.Identificacao)
            .OrderBy(c => c.Chave switch { ChaveColuna.Processo => 0, ChaveColuna.Numero => 1, ChaveColuna.Inscricao => 2, _ => 3 }).ToList();
        var corpoIdent = new StackPanel { Spacing = 12 };
        corpoIdent.Children.Add(Grade(6, ident.Select(c => (Campo(c), c.Chave switch { ChaveColuna.Processo => 2, ChaveColuna.Numero => 1, ChaveColuna.Inscricao => 3, _ => 6 }))));
        campoProcesso = campos.FirstOrDefault(x => x.Coluna.Chave == ChaveColuna.Processo);
        corpoIdent.Children.Add(resumoOrigens.Nota);
        var cartaoIdent = ident.Count == 0 ? null : CartaoDeSecao(Glifos.Cadastro, "Identificação", corpoIdent);

        // ---- Andamento: etiquetas em cima, datas embaixo ----
        var andamento = FormularioProcesso.Campos(p, SecaoFormulario.Andamento);
        var corpoAndamento = new StackPanel { Spacing = 14 };
        foreach (var c in andamento.Where(c => c.Tipo == TipoColuna.Lista)) corpoAndamento.Children.Add(Campo(c));
        var datas = andamento.Where(c => c.Tipo != TipoColuna.Lista).ToList();
        if (datas.Count > 0) corpoAndamento.Children.Add(Grade(3, datas.Select(c => (Campo(c), 1)), EspacoEtiquetas));
        if (!novo && colAtualizacao is not null && datas.Contains(colAtualizacao))
        {
            atualizarHoje = new CheckBox { Content = $"Ao gravar, a Atualização passa a ser hoje ({hoje:dd/MM})", IsChecked = true };
            ToolTipService.SetToolTip(atualizarHoje, "Só quando algum campo mudar. Uma data de Atualização digitada vale mais.");
            atualizarHoje.Checked += (_, _) => Mudou();
            atualizarHoje.Unchecked += (_, _) => Mudou();
            corpoAndamento.Children.Add(atualizarHoje);
        }
        var cartaoAndamento = andamento.Count == 0 ? null : CartaoDeSecao(Glifos.Atividade, "Andamento", corpoAndamento);

        // ---- Observação e marcas; outras colunas de texto ----
        var outras = FormularioProcesso.Campos(p, SecaoFormulario.Outras);
        var marcadores = outras.Where(c => FormularioProcesso.EhMarcador(p, c)).ToList();
        // A Observação estica para o cartão acabar na mesma altura do Andamento (os dois cartões alinhados embaixo).
        var corpoObs = new Grid { RowSpacing = 14 };
        void NoCorpoObs(FrameworkElement el, bool estica)
        {
            corpoObs.RowDefinitions.Add(new RowDefinition { Height = estica ? new GridLength(1, GridUnitType.Star) : GridLength.Auto });
            Grid.SetRow(el, corpoObs.RowDefinitions.Count - 1);
            corpoObs.Children.Add(el);
        }
        foreach (var c in FormularioProcesso.Campos(p, SecaoFormulario.Observacao)) NoCorpoObs(Campo(c), true);
        foreach (var c in outras.Except(marcadores)) NoCorpoObs(Campo(c), false);
        if (marcadores.Count > 0)
        {
            var linhaMarcas = new PainelQuebra { Espaco = EspacoEtiquetas, EspacoLinhas = EspacoEtiquetas };
            foreach (var c in marcadores) linhaMarcas.Children.Add(Marcador(c));
            NoCorpoObs(ComRotulo("Marcas", Glifos.Etiqueta, null, null, linhaMarcas), false);
        }
        var cartaoObs = corpoObs.Children.Count == 0 ? null
            : CartaoDeSecao(Glifos.Comentario, marcadores.Count > 0 ? "Observação e marcas" : "Observação", corpoObs);

        var erro = new InfoBar { Severity = InfoBarSeverity.Error, IsClosable = false, IsOpen = false };

        // ---- disposição: duas colunas na janela larga, uma na estreita ----
        var larga = Raiz.ActualWidth >= LarguraLarga + 120;
        FrameworkElement corpo;
        if (larga)
        {
            var g = new Grid { ColumnSpacing = 12, Width = LarguraLarga };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.2, GridUnitType.Star) }); // etiquetas e datas pedem mais largura
            var esquerda = new Grid { RowSpacing = 12 };
            esquerda.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            esquerda.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            if (cartaoIdent is not null) esquerda.Children.Add(cartaoIdent);
            if (cartaoObs is not null) { Grid.SetRow(cartaoObs, 1); esquerda.Children.Add(cartaoObs); }
            var direita = new StackPanel { Spacing = 12 };
            if (cartaoAndamento is not null) direita.Children.Add(cartaoAndamento);
            Grid.SetColumn(direita, 1);
            g.Children.Add(esquerda);
            g.Children.Add(direita);
            corpo = g;
        }
        else
        {
            var s = new StackPanel { Spacing = 12, Width = LarguraEstreita };
            foreach (var cartao in new[] { cartaoIdent, cartaoAndamento, cartaoObs }) if (cartao is not null) s.Children.Add(cartao);
            corpo = s;
        }
        var pilha = new StackPanel { Spacing = 12 };
        pilha.Children.Add(corpo);
        pilha.Children.Add(erro);
        // Uma rolagem só, a do corpo: o ContentDialog do WinUI não rola o conteúdo (o que passa da altura era cortado em janelas baixas).
        // A margem à direita deixa a barra de rolagem fora dos cartões.
        var conteudo = new ScrollViewer
        {
            Content = pilha, Padding = new Thickness(0, 0, MargemRolagem, 0),
            HorizontalScrollMode = ScrollMode.Disabled, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollMode = ScrollMode.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        };

        var dlg = new ContentDialog
        {
            XamlRoot = Raiz.XamlRoot, Title = cabecalho,
            Content = conteudo, Style = Estilo("PmvniDialogoAcrilico"),
            PrimaryButtonText = "Gravar na planilha", CloseButtonText = "Cancelar", DefaultButton = ContentDialogButton.Primary,
            RequestedTheme = Raiz.ActualTheme, IsPrimaryButtonEnabled = false,
        };
        AutomationProperties.SetName(dlg, novo ? "Novo processo" : "Editar processo " + l!.Processo);
        // O corpo nativo tem um recorte próprio e, no tema claro, um preenchimento branco opaco.
        dlg.Resources["OverlayCornerRadius"] = Application.Current.Resources["PmvniRaioJanelaFlutuante"];
        dlg.Resources["ContentDialogTopOverlay"] = new SolidColorBrush(Microsoft.UI.Colors.Transparent);
        dlg.Resources["ContentDialogMaxWidth"] = (larga ? LarguraLarga : LarguraEstreita) + 64.0 + MargemRolagem;
        cabecalho.Width = larga ? LarguraLarga : LarguraEstreita;

        Dictionary<int, ValorNovo> Calcular(out bool invalido)
        {
            var valores = campos.Select(x => (x.Coluna, x.Antes, Agora: x.Ler())).ToList();
            invalido = valores.Any(v => v.Agora is null);
            if (invalido) return [];
            return FormularioProcesso.Mudancas(valores.Select(v => (v.Coluna, v.Antes, v.Agora!)), novo, colAtualizacao, atualizarHoje?.IsChecked == true, hoje);
        }
        atualizar = () =>
        {
            var alterados = 0;
            foreach (var x in campos)
            {
                var v = x.Ler();
                var mudou = !novo && (v is null || !FormularioProcesso.MesmoValor(v, x.Antes, FormularioProcesso.ComparaSemCaixa(x.Coluna)));
                if (mudou) alterados++;
                if (x.Alterado is not null) x.Alterado.Visibility = mudou ? Visibility.Visible : Visibility.Collapsed;
                // A data de Atualização digitada vale mais que "passa a ser hoje": a opção fica desligada enquanto ela for outra.
                if (x.Coluna == colAtualizacao && atualizarHoje is not null) atualizarHoje.IsEnabled = !mudou;
            }
            var mud = Calcular(out var invalido);
            contador.Text = novo ? "Processo novo" : alterados switch { 0 => "Sem alterações", 1 => "1 campo alterado", _ => $"{alterados} campos alterados" };
            // Novo: grava quando há número de processo. Edição: só com alguma mudança (um processo apagado mostra o aviso ao gravar).
            dlg.IsPrimaryButtonEnabled = !invalido && (novo ? NumeroNoFormulario().Length > 0 : mud.Count > 0);
            erro.IsOpen = false;
        };

        Dictionary<int, ValorNovo>? mudancas = null;
        dlg.PrimaryButtonClick += (_, e) =>
        {
            var mud = Calcular(out var invalido);
            var numero = NumeroNoFormulario();
            string? problema = null;
            if (invalido) problema = "Há uma data inválida. Use dd/mm/aaaa (ou deixe em branco).";
            else if (numero.Length == 0) problema = "Informe o número do processo (ex.: 00123/" + hoje.Year + ").";
            else if (p.Linhas.Any(x => x != l && string.Equals(x.ProcessoNormalizado, numero, StringComparison.OrdinalIgnoreCase))) problema = $"O processo {numero} já está na planilha.";
            if (problema is not null)
            {
                erro.Title = "Não dá para gravar ainda";
                erro.Message = problema;
                erro.IsOpen = true;
                if (!invalido) campoProcesso?.Controle.Focus(FocusState.Programmatic); // o foco volta ao campo do problema
                e.Cancel = true;
                return;
            }
            mudancas = mud;
        };
        dlg.Closed += (_, _) => fechado = true;
        dlg.Opened += (_, _) =>
        {
            AplicarSombraDoProcesso(dlg);
            atualizar();
            _ = DetectarNoDialogoAsync();
            // Na edição, o foco vai para o Status (o que mais se muda); no novo, para o número do processo.
            if (novo) campoProcesso?.Controle.Focus(FocusState.Programmatic);
            else (focoInicial ?? campoProcesso?.Controle)?.Focus(FocusState.Programmatic);
        };
        if (await dlg.ShowAsync() != ContentDialogResult.Primary || mudancas is null) return;
        if (mudancas.Count == 0) { MostrarAvisoAcompanhamento(InfoBarSeverity.Informational, "Nada mudou", "A planilha ficou como estava."); return; }
        var numeroFinal = mudancas.TryGetValue(p.Coluna(ChaveColuna.Processo)!.Indice, out var np) ? np.Texto : l?.Processo;
        var gravadas = await GravarNaPlanilhaAsync([new Alteracao(l?.Linha, l?.Processo, mudancas)], novo ? $"Processo {numeroFinal} acrescentado" : $"Processo {numeroFinal} atualizado",
            FormularioProcesso.NovaColunaPara(p, mudancas), origem: p);
        if (novo && gravadas is { Count: 1 } && planilha is { } relida && PodeEditarPlanilha(relida) &&
            string.Equals(relida.Caminho, p.Caminho, StringComparison.OrdinalIgnoreCase) && relida.Aba == p.Aba &&
            relida.Linhas.FirstOrDefault(x => x.Linha == gravadas[0] && string.Equals(x.ProcessoNormalizado, Planilha.ProcessoNormal(numeroFinal ?? ""), StringComparison.OrdinalIgnoreCase)) is { } criado)
        {
            linhaEscolhida = criado;
            PreencherLista();
            if (ajustes.AcompanhamentoDetectar) await DetectarLocalEAutorAsync(manual: false, so: criado.ProcessoNormalizado);
        }
    }

    // O ContentDialog ocupa a tela toda. Só o cartão interno deve projetar a sombra sobre o véu.
    // Se o modelo do WinUI mudar, mantém-se a sombra nativa.
    static void AplicarSombraDoProcesso(ContentDialog dlg)
    {
        if (VisualTreeHelper.GetChildrenCount(dlg) == 0 ||
            VisualTreeHelper.GetChild(dlg, 0) is not FrameworkElement raiz ||
            raiz.FindName("BackgroundElement") is not Border fundo || VisualTreeHelper.GetParent(fundo) is not Grid grade) return;
        var indice = grade.Children.IndexOf(fundo);
        if (indice < 0) return;
        var sombra = new Border
        {
            Style = Estilo("PmvniSombraJanela"),
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            Width = fundo.ActualWidth, Height = fundo.ActualHeight,
        };
        grade.Children.Insert(indice, sombra);
        fundo.Shadow = null;
        fundo.SizeChanged += (_, args) =>
        {
            sombra.Width = args.NewSize.Width;
            sombra.Height = args.NewSize.Height;
        };
    }

    /// <summary>O título do diálogo: selo com o glifo de edição, "Editar processo" pequeno e o número grande, requerente · profissional
    /// embaixo; à direita, a etiqueta do status, os dias sem atualização e o contador de alterações.</summary>
    FrameworkElement CabecalhoDoProcesso(PlanilhaLida p, LinhaAc? l, bool novo, Border seloStatus, TextBlock contador)
    {
        var g = new Grid { ColumnSpacing = 14 };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        g.ColumnDefinitions.Add(new ColumnDefinition());
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var selo = SeloDeGlifo(novo ? Glifos.NovoItem : Glifos.Editar, 44, 20);
        selo.VerticalAlignment = VerticalAlignment.Center;
        g.Children.Add(selo);

        var textos = new StackPanel { Spacing = 0, VerticalAlignment = VerticalAlignment.Center };
        textos.Children.Add(new TextBlock { Text = novo ? "Novo processo" : "Editar processo", Style = Estilo("PmvniSecondaryTextStyle") });
        textos.Children.Add(new TextBlock
        {
            Text = novo ? "Acrescentar à planilha" : l!.Processo, Style = Estilo("SubtitleTextBlockStyle"), TextAlignment = TextAlignment.Left,
            TextTrimming = TextTrimming.CharacterEllipsis, MaxLines = 1,
        });
        var pessoas = l is null ? "" : string.Join(" · ", new[] { l.Texto(ChaveColuna.Requerente), l.Texto(ChaveColuna.Profissional) }.Where(t => t.Length > 0).Select(Titulo));
        if (pessoas.Length > 0)
            textos.Children.Add(new TextBlock { Text = pessoas, Style = Estilo("PmvniSecondaryTextStyle"), TextTrimming = TextTrimming.CharacterEllipsis, MaxLines = 1 });
        Grid.SetColumn(textos, 1);
        g.Children.Add(textos);

        var direita = new StackPanel { Spacing = 6, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
        var etiquetas = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, HorizontalAlignment = HorizontalAlignment.Right };
        etiquetas.Children.Add(seloStatus);
        if (l is not null && p.Coluna(ChaveColuna.DiasSemAtualizacao) is { } dias && l.Dias(DateTime.Today) is { } d)
            etiquetas.Children.Add(Etiqueta(d == 1 ? "1 dia parado" : $"{d} dias parado", dias.CorDe("", d)));
        direita.Children.Add(etiquetas);
        direita.Children.Add(contador);
        Grid.SetColumn(direita, 2);
        g.Children.Add(direita);
        return g;
    }

    /// <summary>Quadrado tonal com um glifo (como os números de passo do app).</summary>
    static Border SeloDeGlifo(string glifo, double lado = 24, double tamanho = 13)
    {
        var b = new Border { Style = Estilo("PmvniSeloPasso"), Width = lado, Height = lado };
        if (lado > 24) b.CornerRadius = new CornerRadius(8);
        b.Child = new TextBlock { Text = glifo, Style = Estilo("PmvniNumeroPasso"), FontFamily = (FontFamily)Application.Current.Resources["SymbolThemeFontFamily"], FontSize = tamanho };
        AutomationProperties.SetAccessibilityView(b, Microsoft.UI.Xaml.Automation.Peers.AccessibilityView.Raw);
        return b;
    }

    /// <summary>O lápis que aparece no rótulo do campo alterado.</summary>
    static FontIcon LapisDeAlterado()
    {
        var f = new FontIcon { Glyph = Glifos.Editar, Style = Estilo("PmvniIconeDestaqueStyle"), Visibility = Visibility.Collapsed, VerticalAlignment = VerticalAlignment.Center };
        ToolTipService.SetToolTip(f, "Alterado");
        return f;
    }

    /// <summary>Rótulo à esquerda (glifo, texto e o lápis de alterado) em cima do controle.</summary>
    static Grid ComRotulo(string rotulo, string glifo, UIElement? lapis, Control? controle, FrameworkElement? conteudo = null)
    {
        var linha = new Grid { ColumnSpacing = 6 };
        linha.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        linha.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        linha.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto }); // o lápis logo depois do texto
        linha.ColumnDefinitions.Add(new ColumnDefinition());
        var icone = new FontIcon { Glyph = glifo, Style = Estilo("PmvniIconeSecundarioStyle"), FontSize = 14, VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetAccessibilityView(icone, Microsoft.UI.Xaml.Automation.Peers.AccessibilityView.Raw);
        linha.Children.Add(icone);
        var texto = new TextBlock { Text = rotulo, Style = Estilo("PmvniSecondaryTextStyle"), TextTrimming = TextTrimming.CharacterEllipsis };
        Grid.SetColumn(texto, 1);
        linha.Children.Add(texto);
        if (lapis is FrameworkElement l) { Grid.SetColumn(l, 2); linha.Children.Add(l); }
        if (controle is not null)
        {
            AutomationProperties.SetName(controle, rotulo);
            AutomationProperties.SetLabeledBy(controle, texto);
        }
        var pilha = new Grid { RowSpacing = 6 };
        pilha.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        pilha.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        pilha.Children.Add(linha);
        var corpo = conteudo ?? controle!;
        Grid.SetRow(corpo, 1);
        pilha.Children.Add(corpo);
        return pilha;
    }

    /// <summary>A linha do pé do cartão Identificação: lâmpada + "Preenchido sozinho — Inscrição e Profissional: prancha 01.pdf · Local: …".
    /// <c>Mostrar(null)</c> esconde.</summary>
    static (FrameworkElement Nota, Action<string?> Mostrar) NotaDeOrigens()
    {
        var g = new Grid { ColumnSpacing = 6, Visibility = Visibility.Collapsed };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        g.ColumnDefinitions.Add(new ColumnDefinition());
        var icone = new FontIcon { Glyph = Glifos.Lampada, FontSize = 12, Style = Estilo("PmvniIconeDestaqueStyle"), VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 2, 0, 0) };
        AutomationProperties.SetAccessibilityView(icone, Microsoft.UI.Xaml.Automation.Peers.AccessibilityView.Raw);
        g.Children.Add(icone);
        var t = new TextBlock { Style = Estilo("PmvniTextoDestaqueStyle"), TextWrapping = TextWrapping.Wrap, HorizontalAlignment = HorizontalAlignment.Left, TextAlignment = TextAlignment.Left };
        Grid.SetColumn(t, 1);
        g.Children.Add(t);
        return (g, texto =>
        {
            t.Text = texto ?? "";
            g.Visibility = string.IsNullOrEmpty(texto) ? Visibility.Collapsed : Visibility.Visible;
        });
    }

    /// <summary>A base QGIS para achar o endereço pela inscrição: a já carregada ou, se a pasta estiver configurada, lida agora.</summary>
    async Task<Imoveis.BaseQgis?> BaseDoCadastroAsync()
    {
        try { return await PastaQgisEmUsoAsync() is { } pasta ? await CarregarBaseAsync(pasta) : null; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>Um cartão de seção: selo tonal com o glifo e o título; o corpo embaixo, esticando até o fim do cartão.</summary>
    static Border CartaoDeSecao(string glifo, string titulo, FrameworkElement corpo)
    {
        var cab = new Grid { ColumnSpacing = 10 };
        cab.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        cab.ColumnDefinitions.Add(new ColumnDefinition());
        cab.Children.Add(SeloDeGlifo(glifo, 28, 14));
        var t = new TextBlock { Text = titulo, Style = Estilo("BodyStrongTextBlockStyle"), TextAlignment = TextAlignment.Left, VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetHeadingLevel(t, Microsoft.UI.Xaml.Automation.Peers.AutomationHeadingLevel.Level2);
        Grid.SetColumn(t, 1);
        cab.Children.Add(t);
        var grade = new Grid { RowSpacing = 16 };
        grade.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grade.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        grade.Children.Add(cab);
        Grid.SetRow(corpo, 1);
        grade.Children.Add(corpo);
        var b = new Border { Style = Estilo("PmvniCartaoStyle"), Child = grade };
        b.Padding = new Thickness(16, 14, 16, 16);
        return b;
    }

    /// <summary>As opções de uma lista como botões coloridos, numa grade de colunas iguais (todos do mesmo tamanho). Cada botão tem o fundo
    /// e o texto da regra da planilha (no tema escuro, invertidos, como na tabela): o não escolhido em tom suave, o escolhido no tom cheio,
    /// com borda na cor do texto e o visto. Uma só fica escolhida; clicar de novo nela deixa o campo em branco.</summary>
    (FrameworkElement Painel, Func<ItemMenu?> Escolhido, Control Primeiro) GrupoDeEtiquetas(Coluna c, string rotulo, IReadOnlyList<ItemMenu> menu, int inicial, int colunas, Action<ItemMenu?> mudou)
    {
        var grade = new Grid { ColumnSpacing = EspacoEtiquetas, RowSpacing = EspacoEtiquetas };
        for (var k = 0; k < colunas; k++) grade.ColumnDefinitions.Add(new ColumnDefinition());
        var botoes = new List<(ToggleButton B, ItemMenu I, FontIcon Visto)>();
        ItemMenu? escolhido = inicial >= 0 && !menu[inicial].Vazio ? menu[inicial] : null;
        var mexendo = false;
        var i = 0;
        foreach (var item in menu.Where(m => !m.Vazio))
        {
            var cores = CoresEtiqueta(c.CorDe(item.Valor, null));
            var conteudo = new Grid { ColumnSpacing = 6 };
            conteudo.ColumnDefinitions.Add(new ColumnDefinition());
            conteudo.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var t = new TextBlock { Text = Titulo(item.Valor) + (item.ForaDaLista ? " *" : ""), VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
            conteudo.Children.Add(t);
            var marcado = ReferenceEquals(item, escolhido);
            var visto = new FontIcon { Glyph = Glifos.Concluido, Style = Estilo("PmvniIconeAcao"), Visibility = marcado ? Visibility.Visible : Visibility.Collapsed };
            AutomationProperties.SetAccessibilityView(visto, Microsoft.UI.Xaml.Automation.Peers.AccessibilityView.Raw);
            Grid.SetColumn(visto, 1);
            conteudo.Children.Add(visto);
            var b = new ToggleButton { Content = conteudo, IsChecked = marcado, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch };
            if (cores is { Fundo: SolidColorBrush fundo, Texto: SolidColorBrush texto })
            {
                // Não escolhido: o fundo da regra em tom suave, sem borda; passar o mouse mostra o tom cheio.
                var suave = new SolidColorBrush(fundo.Color) { Opacity = .5 };
                var borda = new SolidColorBrush(texto.Color);
                var semBorda = new SolidColorBrush(Microsoft.UI.Colors.Transparent);
                b.Resources["ToggleButtonBackground"] = suave;
                b.Resources["ToggleButtonBackgroundPointerOver"] = fundo;
                b.Resources["ToggleButtonBackgroundPressed"] = fundo;
                b.Resources["ToggleButtonBorderBrush"] = semBorda;
                b.Resources["ToggleButtonBorderBrushPointerOver"] = new SolidColorBrush(texto.Color) { Opacity = .35 };
                b.Resources["ToggleButtonBorderBrushPressed"] = borda;
                foreach (var estado in new[] { "", "PointerOver", "Pressed" })
                {
                    b.Resources["ToggleButtonForeground" + estado] = texto;
                    b.Resources["ToggleButtonBackgroundChecked" + estado] = fundo;
                    b.Resources["ToggleButtonForegroundChecked" + estado] = texto;
                    b.Resources["ToggleButtonBorderBrushChecked" + estado] = borda;
                }
                b.BorderThickness = new Thickness(1.5);
            }
            AutomationProperties.SetName(b, $"{rotulo}: {Titulo(item.Valor)}");
            Dicas.Aplicar(b, Titulo(item.Valor), item.ForaDaLista
                ? "Este valor veio da planilha e está fora da lista. Desmarque para limpar o campo."
                : "Seleciona este valor. Clique novamente para deixar o campo em branco.");
            b.Checked += (_, _) =>
            {
                visto.Visibility = Visibility.Visible;
                if (mexendo) return;
                mexendo = true;
                foreach (var (outro, _, _) in botoes) if (outro != b) outro.IsChecked = false;
                mexendo = false;
                escolhido = item;
                mudou(item);
            };
            b.Unchecked += (_, _) =>
            {
                visto.Visibility = Visibility.Collapsed;
                if (mexendo || !ReferenceEquals(escolhido, item)) return;
                escolhido = null;
                mudou(null);
            };
            while (grade.RowDefinitions.Count <= i / colunas) grade.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            Grid.SetRow(b, i / colunas);
            Grid.SetColumn(b, i % colunas);
            grade.Children.Add(b);
            botoes.Add((b, item, visto));
            i++;
        }
        var primeiro = botoes.FirstOrDefault(x => ReferenceEquals(x.I, escolhido)).B ?? botoes[0].B;
        return (grade, () => escolhido, primeiro);
    }

    /// <summary>Campo de data: caixa de texto (digita "05/11/2026", "5/11/26", "05112026" ou "hoje"; o "x" da caixa apaga a data) e o
    /// botão do calendário dentro dela, à esquerda. Texto que não é data mostra o aviso embaixo, e o formulário não grava até corrigir.</summary>
    static (TextBox Caixa, FrameworkElement Linha, TextBlock Aviso) CampoDeData(string rotulo, string texto, DateTime hoje, Action mudou)
    {
        // O calendário fica dentro da caixa, à esquerda (o "x" de apagar do WinUI continua à direita).
        var caixa = new TextBox { Text = texto, PlaceholderText = "dd/mm/aaaa", MaxLength = 12, Padding = new Thickness(36, 5, 6, 6) };
        ToolTipService.SetToolTip(caixa, "Digite a data (05/11/2026, 5/11/26 ou \"hoje\") ou escolha no calendário. Apague para deixar em branco.");
        var aviso = new TextBlock { Text = "Data inválida: use dd/mm/aaaa", Style = Estilo("PmvniTextoErroStyle"), TextAlignment = TextAlignment.Left, Visibility = Visibility.Collapsed };
        var calendario = new CalendarView { SelectionMode = CalendarViewSelectionMode.Single, Language = "pt-BR", FirstDayOfWeek = Windows.Globalization.DayOfWeek.Sunday };
        var janela = new Flyout { Content = calendario, Placement = FlyoutPlacementMode.BottomEdgeAlignedRight };
        var botao = new Button
        {
            Content = new FontIcon { Glyph = Glifos.Ano, Style = Estilo("PmvniIconeAcao") }, Flyout = janela, Style = Estilo("PmvniComandoFaixa"),
            HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(3, 0, 0, 0), Padding = new Thickness(6, 5, 6, 5),
        };
        AutomationProperties.SetName(botao, "Escolher " + rotulo + " no calendário");
        Dicas.Aplicar(botao, "Escolher data", $"Abre o calendário para preencher o campo {rotulo}.");
        var preparando = false;
        janela.Opening += (_, _) =>
        {
            preparando = true;
            calendario.SelectedDates.Clear();
            var atual = FormularioProcesso.LerData(caixa.Text, hoje).Data;
            if (atual is { } d) calendario.SelectedDates.Add(new DateTimeOffset(d));
            calendario.SetDisplayDate(new DateTimeOffset(atual ?? hoje));
            preparando = false;
        };
        calendario.SelectedDatesChanged += (_, e) =>
        {
            if (preparando || e.AddedDates.Count == 0) return;
            caixa.Text = FormularioProcesso.TextoData(e.AddedDates[0].Date);
            janela.Hide();
            caixa.Focus(FocusState.Programmatic);
        };
        caixa.TextChanged += (_, _) =>
        {
            aviso.Visibility = caixa.Text.Trim() == texto.Trim() || FormularioProcesso.LerData(caixa.Text, hoje).Valida ? Visibility.Collapsed : Visibility.Visible;
            mudou();
        };
        // Ao sair do campo, a data digitada de outro jeito fica no formato da planilha.
        caixa.LostFocus += (_, _) =>
        {
            if (caixa.Text.Trim() == texto.Trim()) return;
            if (FormularioProcesso.LerData(caixa.Text, hoje) is { Valida: true, Data: { } d }) caixa.Text = FormularioProcesso.TextoData(d);
        };
        var linha = new Grid();
        linha.Children.Add(caixa);
        linha.Children.Add(botao);
        return (caixa, linha, aviso);
    }
}
