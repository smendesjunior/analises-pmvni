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

/// <summary>O formulário "Novo processo" / "Editar processo" do Acompanhamento.
/// <list type="bullet">
/// <item>Cabeçalho próprio: o número do processo em destaque, requerente e profissional, a etiqueta do status (muda ao escolher outro),
/// os dias sem atualização. O contador de alterações acompanha os comandos no rodapé.</item>
/// <item>Identificação e notas à esquerda, andamento à direita. Em janelas estreitas os cartões se empilham.
/// Só o corpo rola quando a janela é baixa.</item>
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

    const double LarguraLarga = 960, LarguraEstreita = 640, EspacoEtiquetas = 7;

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
        using var leituraAutomatica = CancellationTokenSource.CreateLinkedTokenSource(vidaAcompanhamento.Token);
        var tokenLeitura = leituraAutomatica.Token;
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

        // ---- cabeçalho: número, pessoas, status e dias ----
        var seloStatus = new Border { VerticalAlignment = VerticalAlignment.Center };
        void MostrarStatus(string valor) =>
            seloStatus.Child = valor.Length == 0 || colStatus is null ? null : EtiquetaStatus(valor, colStatus.CorDe(valor, null));
        MostrarStatus(novo ? (colStatus is null ? "" : FormularioProcesso.ValorInicialNovo(colStatus)) : l!.Status);
        var contador = new TextBlock { Name = "AlteracoesProcesso", Style = Estilo("PmvniSecondaryTextStyle"), TextWrapping = TextWrapping.Wrap };
        var cabecalho = CabecalhoDoProcesso(p, l, novo, seloStatus);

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
                tb.MinHeight = 56;
                tb.VerticalAlignment = VerticalAlignment.Stretch;
                tb.MaxHeight = 140;
                if (c.Chave == ChaveColuna.Observacao) tb.PlaceholderText = "Anotações do andamento (Enter quebra a linha)";
                ScrollViewer.SetVerticalScrollBarVisibility(tb, ScrollBarVisibility.Auto);
            }
            if (c.Chave == ChaveColuna.Processo) tb.PlaceholderText = "00000/" + hoje.Year;
            if (c.Tipo == TipoColuna.Numero && c.Chave is not (ChaveColuna.Processo or ChaveColuna.Inscricao))
            {
                if (c.Chave == ChaveColuna.Numero) tb.MinWidth = 0;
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
                var lampada = new FontIcon { Glyph = Glifos.Lampada, FontSize = Tipografia.Glifo13, Style = Estilo("PmvniIconeDestaqueStyle"), VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Left, Visibility = Visibility.Collapsed };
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
            var raiz = ajustes.PastaProcessosEfetiva;
            Descoberta d;
            try
            {
                var pastas = await PastasPorProtocoloAsync(tokenLeitura);
                if (fechado || !pastas.TryGetValue(na, out var pasta) || pasta is null) return;
                var b = await BaseDoCadastroAsync();
                d = await Task.Run(() => DetectorProcesso.Descobrir(pasta, b, tokenLeitura), tokenLeitura);
            }
            catch (OperationCanceledException) when (tokenLeitura.IsCancellationRequested) { return; }
            catch (Exception e) when (e is not OutOfMemoryException) { RegistroErros.Gravar("acompanhamento.detectar-dialogo", e); return; }
            if (fechado || tokenLeitura.IsCancellationRequested || !ajustes.AcompanhamentoDetectar || raiz != ajustes.PastaProcessosEfetiva ||
                !string.Equals(NumeroNoFormulario(), l.ProcessoNormalizado, StringComparison.OrdinalIgnoreCase)) return;
            void Por(ChaveColuna k, string? valor, string? fonte)
            {
                if (string.IsNullOrWhiteSpace(valor) || !automaticos.TryGetValue(k, out var a) || a.Caixa.Text.Trim().Length > 0) return;
                a.Caixa.Text = valor;
                a.Nota(fonte ?? "pasta do processo");
                if (k == ChaveColuna.Local) localAutomatico = valor;
            }
            Por(ChaveColuna.Inscricao, d.Inscricao is null ? null : DadosDoProcesso.InscricaoParaPlanilha(d.Inscricao), d.FonteInscricao);
            var digitada = automaticos.TryGetValue(ChaveColuna.Inscricao, out var campo) ? campo.Caixa.Text : l.Texto(ChaveColuna.Inscricao);
            if (DadosDoProcesso.EnderecoCompativel(digitada, d.Inscricao))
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

        // ---- Identificação ----
        // Processo, Nº e Inscrição (curtos) dividem a primeira linha; Requerente, Local e Profissional (nomes e endereços longos) têm cada um a
        // linha inteira. A Inscrição vem para o lado do Nº mesmo que a planilha a tenha em outra posição.
        var ident = FormularioProcesso.Campos(p, SecaoFormulario.Identificacao)
            .OrderBy(c => c.Chave switch { ChaveColuna.Processo => 0, ChaveColuna.Numero => 1, ChaveColuna.Inscricao => 2, _ => 3 }).ToList();
        var corpoIdent = new StackPanel { Spacing = 10 };
        var curtos = new Grid { ColumnSpacing = 8 };
        foreach (var c in ident)
        {
            var campo = Campo(c);
            if (c.Chave is ChaveColuna.Processo or ChaveColuna.Numero or ChaveColuna.Inscricao)
            {
                // O número do processo deve caber mesmo com o botão de limpar do TextBox visível.
                var largura = c.Chave switch
                {
                    ChaveColuna.Numero => new GridLength(52),
                    ChaveColuna.Inscricao => new GridLength(1.12, GridUnitType.Star),
                    _ => new GridLength(1, GridUnitType.Star),
                };
                Grid.SetColumn(campo, curtos.ColumnDefinitions.Count);
                curtos.ColumnDefinitions.Add(new ColumnDefinition { Width = largura });
                curtos.Children.Add(campo);
            }
            else corpoIdent.Children.Add(campo);
        }
        if (curtos.Children.Count > 0)
        {
            corpoIdent.Children.Insert(0, curtos);
            curtos.SizeChanged += (_, e) =>
            {
                // Em larguras muito pequenas, nem o número nem a inscrição cabem ao lado dos outros campos.
                var empilhar = e.NewSize.Width < 332;
                if (empilhar == (curtos.RowDefinitions.Count > 0)) return;
                curtos.RowDefinitions.Clear();
                curtos.RowSpacing = empilhar ? 10 : 0;
                for (var i = 0; i < curtos.Children.Count; i++)
                {
                    if (empilhar) curtos.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                    var campo = (FrameworkElement)curtos.Children[i];
                    Grid.SetRow(campo, empilhar ? i : 0);
                    Grid.SetColumn(campo, empilhar ? 0 : i);
                    Grid.SetColumnSpan(campo, empilhar ? curtos.ColumnDefinitions.Count : 1);
                }
            };
        }
        campoProcesso = campos.FirstOrDefault(x => x.Coluna.Chave == ChaveColuna.Processo);
        corpoIdent.Children.Add(resumoOrigens.Nota);

        // ---- Andamento: etiquetas em cima, datas embaixo ----
        var andamento = FormularioProcesso.Campos(p, SecaoFormulario.Andamento);
        var corpoAndamento = new StackPanel { Spacing = 12 };
        foreach (var c in andamento.Where(c => c.Tipo == TipoColuna.Lista)) corpoAndamento.Children.Add(Campo(c));
        var datas = andamento.Where(c => c.Tipo != TipoColuna.Lista).ToList();
        if (datas.Count > 0)
        {
            if (corpoAndamento.Children.Count > 0) corpoAndamento.Children.Add(new Border { Style = Estilo("PmvniAjusteDivisoria") });
            var linhaDatas = new GradeAdaptavel { MaxColunas = Math.Min(3, datas.Count), LarguraMinima = 132, Espaco = EspacoEtiquetas };
            foreach (var c in datas) linhaDatas.Children.Add(Campo(c));
            corpoAndamento.Children.Add(linhaDatas);
        }
        if (!novo && colAtualizacao is not null && datas.Contains(colAtualizacao))
        {
            atualizarHoje = new CheckBox { Content = $"Atualizar para hoje ao gravar ({hoje:dd/MM})", IsChecked = true };
            ToolTipService.SetToolTip(atualizarHoje, "Só quando algum campo mudar. Uma data de Atualização digitada vale mais.");
            atualizarHoje.Checked += (_, _) => Mudou();
            atualizarHoje.Unchecked += (_, _) => Mudou();
            corpoAndamento.Children.Add(atualizarHoje);
        }

        // ---- Observação e marcas; outras colunas de texto ----
        var outras = FormularioProcesso.Campos(p, SecaoFormulario.Outras);
        var marcadores = outras.Where(c => FormularioProcesso.EhMarcador(p, c)).ToList();
        // A Observação estica para o cartão acabar na mesma altura do Andamento (os dois cartões alinhados embaixo).
        var corpoObs = new Grid { RowSpacing = 10 };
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
        // Uma superfície por coluna. O espaço que sobra à esquerda vai para a anotação.
        var esquerda = new Grid { RowSpacing = 12 };
        if (ident.Count > 0)
        {
            esquerda.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            esquerda.Children.Add(SecaoDoProcesso(Glifos.Cadastro, "Identificação", corpoIdent));
        }
        if (corpoObs.Children.Count > 0)
        {
            if (ident.Count > 0)
            {
                var linha = new Border { Style = Estilo("PmvniAjusteDivisoria") };
                Grid.SetRow(linha, esquerda.RowDefinitions.Count);
                esquerda.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                esquerda.Children.Add(linha);
            }
            var titulo = marcadores.Count > 0 ? "Observação e marcas" : "Observação";
            var notas = SecaoDoProcesso(Glifos.Comentario, titulo, corpoObs);
            Grid.SetRow(notas, esquerda.RowDefinitions.Count);
            esquerda.RowDefinitions.Add(new RowDefinition());
            esquerda.Children.Add(notas);
        }
        var corpo = new Grid();
        corpo.ColumnDefinitions.Add(new ColumnDefinition());
        corpo.ColumnDefinitions.Add(new ColumnDefinition());
        corpo.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        corpo.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var dados = CartaoDoProcesso(esquerda);
        var situacao = CartaoDoProcesso(SecaoDoProcesso(Glifos.Atividade, "Andamento", corpoAndamento));
        if (esquerda.Children.Count > 0) corpo.Children.Add(dados);
        if (andamento.Count > 0) corpo.Children.Add(situacao);
        var erro = new InfoBar { Severity = InfoBarSeverity.Error, IsClosable = false, IsOpen = false };
        var pilha = new StackPanel();
        pilha.Children.Add(corpo);
        pilha.Children.Add(erro);
        // Uma rolagem só, a do corpo: o ContentDialog do WinUI não rola o conteúdo (o que passa da altura era cortado em janelas baixas).
        // A margem à direita deixa a barra de rolagem fora dos cartões.
        var conteudo = new ScrollViewer
        {
            Content = pilha, Padding = MotorInterface.RecuoRolagem,
            Margin = new Thickness(0, 0, -MotorInterface.RecuoRolagem.Right, 0),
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
        dlg.Resources["ContentDialogPadding"] = VisualDialogos.RecuoJanela;
        dlg.Resources["ContentDialogMaxWidth"] = LarguraLarga + 48;
        dlg.Resources["ContentDialogMaxHeight"] = 860d;

        // Conservar os controles (e o que já foi digitado) ao mudar o tamanho ou a escala da janela.
        void Dispor(double largura)
        {
            var disponivel = Math.Max(278, largura - 64);
            var ladoALado = disponivel >= 828 && corpo.Children.Count == 2;
            cabecalho.Width = corpo.Width = Math.Min(disponivel, ladoALado ? LarguraLarga : LarguraEstreita);
            corpo.ColumnSpacing = ladoALado ? 12 : 0;
            corpo.RowSpacing = !ladoALado && corpo.Children.Count == 2 ? 12 : 0;
            corpo.ColumnDefinitions[1].Width = ladoALado ? new GridLength(1.2, GridUnitType.Star) : new GridLength(0);
            Grid.SetRow(situacao, !ladoALado && corpo.Children.Count == 2 ? 1 : 0);
            Grid.SetColumn(situacao, ladoALado ? 1 : 0);
        }
        void Redimensionar(object sender, SizeChangedEventArgs e) => Dispor(e.NewSize.Width);
        Dispor(Raiz.ActualWidth);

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
        int[] automaticas = [];
        dlg.PrimaryButtonClick += (_, e) =>
        {
            var mud = Calcular(out var invalido);
            var numero = NumeroNoFormulario();
            string? problema = null;
            if (invalido) problema = "Há uma data inválida. Use dd/mm/aaaa (ou deixe em branco).";
            else if (numero.Length == 0) problema = "Informe o número do processo (ex.: 00123/" + hoje.Year + ").";
            else if (FormularioProcesso.NumeroEmUso(p, l, numero)) problema = $"O processo {numero} já está na planilha.";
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
            automaticas = campos.Where(x => x.Antes.EhVazio && origens.ContainsKey(x.Coluna.Chave))
                .Select(x => x.Coluna.Indice).ToArray();
        };
        dlg.Closed += (_, _) =>
        {
            fechado = true;
            leituraAutomatica.Cancel();
            Raiz.SizeChanged -= Redimensionar;
        };
        dlg.Opened += (_, _) =>
        {
            Raiz.SizeChanged += Redimensionar;
            DisporRodapeDoProcesso(dlg, contador);
            AplicarSombraDoProcesso(dlg);
            atualizar();
            _ = DetectarNoDialogoAsync();
            // Na edição, o foco vai para o Status (o que mais se muda); no novo, para o número do processo.
            if (novo) campoProcesso?.Controle.Focus(FocusState.Programmatic);
            else (focoInicial ?? campoProcesso?.Controle)?.Focus(FocusState.Programmatic);
        };
        // Ao recuperar o foco, o WinUI pode deslocar a tabela para o primeiro item.
        // Cancelar devolve a posição anterior, desde que a lista não tenha mudado.
        var vertical = LocalizarRolagem(Ac.Lista)?.VerticalOffset ?? 0;
        var horizontal = Ac.RolagemTabela.HorizontalOffset;
        var linhasAoAbrir = processosNaTela;
        if (await filaDialogos.MostrarAsync(dlg) != ContentDialogResult.Primary || mudancas is null)
        {
            if (l is not null && (vertical > 0 || horizontal > 0))
                DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
                {
                    if (fechada || moduloAtual != Modulo.Acompanhamento || LinhaEscolhida?.ProcessoNormalizado != l.ProcessoNormalizado ||
                        !linhasAoAbrir.SequenceEqual(processosNaTela)) return;
                    LocalizarRolagem(Ac.Lista)?.ChangeView(null, vertical, null, disableAnimation: true);
                    Ac.RolagemTabela.ChangeView(horizontal, null, null, disableAnimation: true);
                });
            return;
        }
        if (mudancas.Count == 0) { MostrarAvisoAcompanhamento(InfoBarSeverity.Informational, "Nada mudou", "A planilha ficou como estava."); return; }
        var numeroFinal = mudancas.TryGetValue(p.Coluna(ChaveColuna.Processo)!.Indice, out var np) ? np.Texto : l?.Processo;
        var lote = FormularioProcesso.AlteracoesParaGravar(l, mudancas, automaticas);
        var gravadas = await GravarNaPlanilhaAsync(lote, novo ? $"Processo {numeroFinal} acrescentado" : $"Processo {numeroFinal} atualizado",
            FormularioProcesso.NovaColunaPara(p, mudancas), origem: p);
        if (gravadas is { Count: > 0 } && gravadas.All(n => n == gravadas[0]) && planilha is { } relida && PodeEditarPlanilha(relida) &&
            string.Equals(relida.Caminho, p.Caminho, StringComparison.OrdinalIgnoreCase) && relida.Aba == p.Aba &&
            relida.Linhas.FirstOrDefault(x => x.Linha == gravadas[0] && string.Equals(x.ProcessoNormalizado, Planilha.ProcessoNormal(numeroFinal ?? ""), StringComparison.OrdinalIgnoreCase)) is { } gravada)
        {
            // A releitura pode mover a linha pela classificação ou o usuário pode ter corrigido o número.
            // Reaproveitar a tabela já filtrada, sem abrir outra edição nem limpar a busca.
            if (processosNaTela.Contains(gravada)) RevelarProcesso(gravada);
            if (novo && ajustes.AcompanhamentoDetectar) await DetectarLocalEAutorAsync(manual: false, so: gravada.ProcessoNormalizado);
        }
    }

    // Manter os botões do ContentDialog preserva Enter, Esc, validação e automação do WinUI.
    // A grade nativa reserva a coluna central para o botão secundário, que aqui não é usado.
    static void DisporRodapeDoProcesso(ContentDialog dlg, TextBlock contador)
    {
        if (VisualTreeHelper.GetChildrenCount(dlg) == 0 ||
            VisualTreeHelper.GetChild(dlg, 0) is not FrameworkElement raiz ||
            raiz.FindName("CommandSpace") is not Grid rodape || rodape.ColumnDefinitions.Count != 5 ||
            raiz.FindName("PrimaryButton") is not Button gravar || raiz.FindName("CloseButton") is not Button cancelar)
        {
            if (dlg.Content is ScrollViewer { Content: StackPanel pilha }) pilha.Children.Insert(0, contador);
            return;
        }
        rodape.Background = null; // o acrílico já cobre a janela inteira
        VisualDialogos.AlinharRodape(dlg);
        gravar.VerticalAlignment = cancelar.VerticalAlignment = VerticalAlignment.Bottom;
        rodape.ColumnDefinitions[2].Width = GridLength.Auto;
        rodape.ColumnDefinitions[4].Width = GridLength.Auto;
        Grid.SetColumn(cancelar, 2);
        Grid.SetColumn(gravar, 4);
        contador.Margin = new Thickness(0, 0, 8, 0);
        rodape.Children.Add(contador);
        rodape.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        rodape.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        void Ajustar(double largura)
        {
            var compacto = largura < 480;
            cancelar.MinWidth = compacto ? 86 : 110;
            gravar.MinWidth = compacto ? 148 : 180;
            Grid.SetRow(cancelar, compacto ? 1 : 0);
            Grid.SetRow(gravar, compacto ? 1 : 0);
            Grid.SetColumnSpan(contador, compacto ? 5 : 1);
            rodape.RowSpacing = compacto ? 6 : 0;
        }
        Ajustar(rodape.ActualWidth);
        rodape.SizeChanged += (_, e) => Ajustar(e.NewSize.Width);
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
    /// embaixo; à direita, a etiqueta do status e os dias sem atualização.</summary>
    FrameworkElement CabecalhoDoProcesso(PlanilhaLida p, LinhaAc? l, bool novo, Border seloStatus)
    {
        var g = new Grid { ColumnSpacing = 14 };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        g.ColumnDefinitions.Add(new ColumnDefinition());
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var selo = SeloDeGlifo(novo ? Glifos.NovoItem : Glifos.Editar, 44, 20);
        selo.CornerRadius = (CornerRadius)Application.Current.Resources["PmvniRaioBotaoDialogo"];
        selo.VerticalAlignment = VerticalAlignment.Top;
        g.Children.Add(selo);

        var textos = new StackPanel { Spacing = 0, VerticalAlignment = VerticalAlignment.Center };
        textos.Children.Add(new TextBlock { Text = novo ? "Novo processo" : "Editar processo", Style = Estilo("PmvniSecondaryTextStyle") });
        textos.Children.Add(new TextBlock
        {
            Text = novo ? "Acrescentar à planilha" : l!.Processo, Style = Estilo("PmvniTextoSecao"), TextAlignment = TextAlignment.Left,
            TextTrimming = TextTrimming.CharacterEllipsis, MaxLines = 1,
        });
        var pessoas = l is null ? "" : string.Join(" · ", new[] { l.Texto(ChaveColuna.Requerente), l.Texto(ChaveColuna.Profissional) }.Where(t => t.Length > 0).Select(Titulo));
        if (pessoas.Length > 0)
            textos.Children.Add(new TextBlock { Text = pessoas, Style = Estilo("PmvniSecondaryTextStyle"), TextTrimming = TextTrimming.CharacterEllipsis, MaxLines = 1 });
        Grid.SetColumn(textos, 1);
        g.Children.Add(textos);

        var etiquetas = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Center };
        etiquetas.Children.Add(seloStatus);
        if (l is not null && p.Coluna(ChaveColuna.DiasSemAtualizacao) is { } dias && l.Dias(DateTime.Today) is { } d)
        {
            var prazo = Etiqueta(d switch { 0 => "Atualizado hoje", 1 => "Parado há 1 dia", _ => $"Parado há {d} dias" }, dias.CorDe("", d));
            if (prazo is Border { Child: TextBlock legenda } fundo)
            {
                var linha = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
                fundo.Child = linha;
                linha.Children.Add(new FontIcon { Glyph = Glifos.Relogio, FontSize = Tipografia.Glifo12, Foreground = legenda.Foreground });
                linha.Children.Add(legenda);
            }
            etiquetas.Children.Add(prazo);
        }
        Grid.SetColumn(etiquetas, 2);
        g.Children.Add(etiquetas);
        g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        g.SizeChanged += (_, e) =>
        {
            var abaixo = e.NewSize.Width < 450;
            etiquetas.Orientation = e.NewSize.Width < 620 ? Orientation.Vertical : Orientation.Horizontal;
            Grid.SetRow(etiquetas, abaixo ? 1 : 0);
            Grid.SetColumn(etiquetas, abaixo ? 0 : 2);
            Grid.SetColumnSpan(etiquetas, abaixo ? 3 : 1);
            g.RowSpacing = abaixo ? 6 : 0;
        };
        return g;
    }

    /// <summary>Quadrado tonal com um glifo (como os números de passo do app).</summary>
    static Border SeloDeGlifo(string glifo, double lado = 24, double tamanho = 13)
    {
        var b = new Border { Style = Estilo("PmvniSeloPasso"), Width = lado, Height = lado };
        if (lado > 24) b.CornerRadius = MotorInterface.RaioCartao;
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
        var linha = new Grid { ColumnSpacing = 5 };
        linha.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        linha.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        linha.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto }); // o lápis logo depois do texto
        linha.ColumnDefinitions.Add(new ColumnDefinition());
        var icone = new FontIcon { Glyph = glifo, Style = Estilo("PmvniIconeSecundarioStyle"), FontSize = Tipografia.Glifo14, VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetAccessibilityView(icone, Microsoft.UI.Xaml.Automation.Peers.AccessibilityView.Raw);
        linha.Children.Add(icone);
        var texto = new TextBlock { Text = rotulo, Style = Estilo("PmvniSecondaryTextStyle"), TextTrimming = TextTrimming.CharacterEllipsis };
        ToolTipService.SetToolTip(texto, rotulo);
        Grid.SetColumn(texto, 1);
        linha.Children.Add(texto);
        if (lapis is FrameworkElement l) { Grid.SetColumn(l, 2); linha.Children.Add(l); }
        if (controle is not null)
        {
            AutomationProperties.SetName(controle, rotulo);
            AutomationProperties.SetLabeledBy(controle, texto);
        }
        var pilha = new Grid { RowSpacing = 4 };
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
        var icone = new FontIcon { Glyph = Glifos.Lampada, FontSize = Tipografia.Glifo12, Style = Estilo("PmvniIconeDestaqueStyle"), VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 2, 0, 0) };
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

    static Border CartaoDoProcesso(FrameworkElement conteudo) => new()
    {
        Style = Estilo("PmvniCartaoStyle"), CornerRadius = MotorInterface.RaioRotulo,
        Padding = new Thickness(16, 14, 16, 16), Child = conteudo,
    };

    static Grid SecaoDoProcesso(string glifo, string titulo, FrameworkElement corpo)
    {
        var cab = new Grid { ColumnSpacing = 10 };
        cab.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        cab.ColumnDefinitions.Add(new ColumnDefinition());
        var icone = new FontIcon { Glyph = glifo, Style = Estilo("PmvniIconeDestaqueStyle"), FontSize = Tipografia.Glifo18 };
        AutomationProperties.SetAccessibilityView(icone, Microsoft.UI.Xaml.Automation.Peers.AccessibilityView.Raw);
        cab.Children.Add(icone);
        var t = new TextBlock { Text = titulo, Style = Estilo("PmvniTextoForte"), FontSize = Tipografia.Grupo, TextAlignment = TextAlignment.Left, VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetHeadingLevel(t, Microsoft.UI.Xaml.Automation.Peers.AutomationHeadingLevel.Level2);
        Grid.SetColumn(t, 1);
        cab.Children.Add(t);
        var grade = new Grid { RowSpacing = 12 };
        grade.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grade.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        grade.Children.Add(cab);
        Grid.SetRow(corpo, 1);
        grade.Children.Add(corpo);
        return grade;
    }

    /// <summary>As cores da planilha identificam o ponto do status e a opção escolhida.
    /// Clicar de novo nela deixa o campo em branco. O visto também funciona em alto contraste.</summary>
    (FrameworkElement Painel, Func<ItemMenu?> Escolhido, Control Primeiro) GrupoDeEtiquetas(Coluna c, string rotulo, IReadOnlyList<ItemMenu> menu, int inicial, int colunas, Action<ItemMenu?> mudou)
    {
        var status = c.Chave == ChaveColuna.Status;
        var grade = new GradeAdaptavel { MaxColunas = colunas, LarguraMinima = status ? 202 : 106, Espaco = EspacoEtiquetas };
        var botoes = new List<(ToggleButton B, ItemMenu I)>();
        ItemMenu? escolhido = inicial >= 0 && !menu[inicial].Vazio ? menu[inicial] : null;
        var mexendo = false;
        foreach (var item in menu.Where(m => !m.Vazio))
        {
            var cor = c.CorDe(item.Valor, null);
            var cores = CoresEtiqueta(cor);
            var conteudo = new Grid { ColumnSpacing = 6 };
            conteudo.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            conteudo.ColumnDefinitions.Add(new ColumnDefinition());
            conteudo.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            if (status)
            {
                var ponto = new Microsoft.UI.Xaml.Shapes.Ellipse { Width = 8, Height = 8, VerticalAlignment = VerticalAlignment.Center,
                    Fill = cores?.Texto ?? CorDaFatia(cor, botoes.Count) };
                AutomationProperties.SetAccessibilityView(ponto, Microsoft.UI.Xaml.Automation.Peers.AccessibilityView.Raw);
                conteudo.Children.Add(ponto);
            }
            var t = new TextBlock
            {
                Text = Titulo(item.Valor) + (item.ForaDaLista ? " *" : ""),
                VerticalAlignment = VerticalAlignment.Center, TextAlignment = status ? TextAlignment.Left : TextAlignment.Center,
                TextWrapping = TextWrapping.Wrap, TextTrimming = TextTrimming.CharacterEllipsis, MaxLines = 2,
            };
            Grid.SetColumn(t, 1);
            conteudo.Children.Add(t);
            var marcado = ReferenceEquals(item, escolhido);
            var visto = new FontIcon { Glyph = Glifos.Validar, Style = Estilo("PmvniIconeAcao"), FontSize = Tipografia.Glifo14 };
            AutomationProperties.SetAccessibilityView(visto, Microsoft.UI.Xaml.Automation.Peers.AccessibilityView.Raw);
            Grid.SetColumn(visto, 2);
            conteudo.Children.Add(visto);
            void Destacar(bool ativo)
            {
                visto.Visibility = ativo ? Visibility.Visible : Visibility.Collapsed;
                t.FontWeight = ativo ? Tipografia.PesoForte : Tipografia.PesoNormal;
            }
            Destacar(marcado);
            var b = new ToggleButton
            {
                Content = conteudo, IsChecked = marcado, Padding = MotorInterface.RecuoPainelComandos,
                HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch,
                VerticalAlignment = VerticalAlignment.Stretch, MinHeight = MotorInterface.Altura,
            };
            if (cores is { Fundo: SolidColorBrush fundo, Texto: SolidColorBrush texto })
            {
                // Não substituir os pincéis nativos de repouso, foco nem alto contraste.
                var borda = new SolidColorBrush(texto.Color) { Opacity = .8 };
                foreach (var estado in new[] { "", "PointerOver", "Pressed" })
                {
                    b.Resources["ToggleButtonBackgroundChecked" + estado] = fundo;
                    b.Resources["ToggleButtonForegroundChecked" + estado] = texto;
                    b.Resources["ToggleButtonBorderBrushChecked" + estado] = borda;
                }
            }
            AutomationProperties.SetName(b, $"{rotulo}: {Titulo(item.Valor)}");
            Dicas.Aplicar(b, Titulo(item.Valor), item.ForaDaLista
                ? "Este valor veio da planilha e está fora da lista. Desmarque para limpar o campo."
                : "Seleciona este valor. Clique novamente para deixar o campo em branco.");
            b.Checked += (_, _) =>
            {
                Destacar(true);
                if (mexendo) return;
                mexendo = true;
                foreach (var (outro, _) in botoes) if (outro != b) outro.IsChecked = false;
                mexendo = false;
                escolhido = item;
                mudou(item);
            };
            b.Unchecked += (_, _) =>
            {
                Destacar(false);
                if (mexendo || !ReferenceEquals(escolhido, item)) return;
                escolhido = null;
                mudou(null);
            };
            grade.Children.Add(b);
            botoes.Add((b, item));
        }
        var primeiro = botoes.FirstOrDefault(x => ReferenceEquals(x.I, escolhido)).B ?? botoes[0].B;
        return (grade, () => escolhido, primeiro);
    }

    /// <summary>Campo de data: caixa de texto (digita "05/11/2026", "5/11/26", "05112026" ou "hoje"; o "x" da caixa apaga a data) e o
    /// botão do calendário dentro dela, à esquerda. Texto que não é data mostra o aviso embaixo, e o formulário não grava até corrigir.</summary>
    static (TextBox Caixa, FrameworkElement Linha, TextBlock Aviso) CampoDeData(string rotulo, string texto, DateTime hoje, Action mudou)
    {
        // O calendário fica dentro da caixa, à esquerda (o "x" de apagar do WinUI continua à direita).
        var caixa = new TextBox { Text = texto, PlaceholderText = "dd/mm/aaaa", MaxLength = 12, Padding = MotorInterface.RecuoBuscaCurta };
        ToolTipService.SetToolTip(caixa, "Digite a data (05/11/2026, 5/11/26 ou \"hoje\") ou escolha no calendário. Apague para deixar em branco.");
        var aviso = new TextBlock { Text = "Data inválida: use dd/mm/aaaa", Style = Estilo("PmvniTextoErroStyle"), TextAlignment = TextAlignment.Left, Visibility = Visibility.Collapsed };
        var calendario = new CalendarView { SelectionMode = CalendarViewSelectionMode.Single, Language = "pt-BR", FirstDayOfWeek = Windows.Globalization.DayOfWeek.Sunday };
        var janela = new Flyout { Content = calendario, Placement = FlyoutPlacementMode.BottomEdgeAlignedRight };
        var botao = new Button
        {
            Content = new FontIcon { Glyph = Glifos.Ano, Style = Estilo("PmvniIconeAcao") }, Flyout = janela, Style = Estilo("PmvniComandoFaixa"),
            HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(3, 0, 0, 0), Padding = MotorInterface.RecuoIconeDenso,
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
