using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Pmvni.Revisao;

namespace Pmvni.App;

/// <summary>A janela da capa (28/11/2026, docs/esbocos-janela/7-capa.png). A capa é a linha <c>capa/01</c>: Identificação (tipo e data com
/// menu e calendário; processo, requerente e protocolo em caixas), os quadros (menu de cor e título, destaque e apoio, um ✓ por quadro =
/// um Desfazer) e os pontos a confirmar. A capa não tem situação e está sempre no relatório. Como nas outras caixas, escolher ou digitar
/// não aplica: só o ✓ (ou Enter).</summary>
public sealed partial class MainWindow
{
    const string Capa = TabelasRevisao.ProtocoloCapa;
    /// <summary>O ✓ da linha "Tipo e data" (e o dos quadros, <c>quadros/N</c>).</summary>
    const string LinhaTipoEData = "tipo-e-data";

    /// <summary>A capa foi montada nesta atualização (senão a seção some).</summary>
    bool capaNaJanela;
    string assinaturaCapa = "";
    /// <summary>As vagas das caixas de texto comuns da capa (processo, requerente, protocolo, pontos a confirmar).</summary>
    readonly Dictionary<string, StackPanel> vagasDaCapa = new(StringComparer.Ordinal);
    /// <summary>Os menus da capa: o tipo (<c>rotulo_data</c>) e a cor de cada quadro (<c>quadros/N/cor</c>).</summary>
    readonly Dictionary<string, ComboBox> menusDaCapa = new(StringComparer.Ordinal);
    CalendarDatePicker? dataDaCapa;
    /// <summary>As caixas dos quadros (<c>quadros/N/titulo|destaque|apoio</c>).</summary>
    readonly Dictionary<string, TextBox> caixasDosQuadros = new(StringComparer.Ordinal);
    /// <summary>O ✓ de cada linha com mais de um campo: <see cref="LinhaTipoEData"/> e <c>quadros/N</c>.</summary>
    readonly Dictionary<string, Button> validarDaCapa = new(StringComparer.Ordinal);
    /// <summary>O cabeçalho recolhível de cada quadro: o ponto da cor, o título e o resumo.</summary>
    readonly Dictionary<int, (Ellipse Ponto, TextBlock Titulo, TextBlock Resumo)> cabecalhosDosQuadros = new();
    /// <summary>Os quadros que o usuário deixou abertos (o primeiro começa aberto).</summary>
    readonly HashSet<int> quadrosAbertos = [0];

    /// <summary>Roteiro: o menu de um campo da janela (tipo e cor da capa, prancha da figura).</summary>
    internal ComboBox? MenuDaJanela(string campo) =>
        menusDaCapa.GetValueOrDefault(campo) ?? (camposNoPainel.TryGetValue(campo, out var c) ? c.Linha.Menu : null);

    /// <summary>Roteiro: digita no menu editável de um campo da janela e sai dele, como o usuário (a prancha da figura).</summary>
    internal void DigitarNoMenuDaJanela(string campo, string texto)
    {
        if (camposNoPainel.TryGetValue(campo, out var c)) c.Linha.DigitarNoMenu(texto);
    }

    /// <summary>A linha da janela (o ✓) a que um campo da capa pertence; null se não é um campo com menu ou caixa própria da capa.</summary>
    static string? LinhaDoCampoDaCapa(string campo) =>
        campo is "rotulo_data" or "data" ? LinhaTipoEData
        : campo.StartsWith("quadros/", StringComparison.Ordinal) && campo.Split('/') is { Length: 3 } p ? "quadros/" + p[1] : null;

    static IEnumerable<string> CamposDaLinhaDaCapa(string linha) =>
        linha == LinhaTipoEData ? new[] { "rotulo_data", "data" } : new[] { "cor", "titulo", "destaque", "apoio" }.Select(c => linha + "/" + c);

    void MontarPropriedadesCapa(Projeto p)
    {
        capaNaJanela = true;
        var editavel = Editavel;
        PrepararPropriedadesDeTexto("Capa · página 1", "Processo " + (TabelasRevisao.TextoEfetivo(p, Capa, "processo") ?? ""), true);
        // Faixa: a capa não tem situação e está sempre no relatório (a chave fica ligada e travada).
        R.JanelaGrupoFaixaSituacao.Visibility = Visibility.Visible;
        R.PropSituacaoOriginal.Text = "A capa não tem situação.";
        R.PropNoPdf.Header = "Sempre no relatório";
        R.PropNoPdf.IsOn = true;
        R.PropNoPdf.IsEnabled = false;
        itemNasPropriedades = Capa;
        if (grupoNaJanela != Capa)
        {
            pendentes.Limpar();
            grupoNaJanela = Capa;
        }
        p.Linhas.TryGetValue(Capa, out var rev);
        var caminhos = TabelasRevisao.Caminhos(TabelasRevisao.Original(p, Capa)!);
        var assinatura = editavel + "|" + string.Join(",", caminhos);
        if (assinatura != assinaturaCapa)
        {
            assinaturaCapa = assinatura;
            assinaturaCampos = "";   // as caixas comuns vão para as vagas novas
            MontarEstruturaDaCapa(caminhos, editavel);
        }
        R.PropCapa.Visibility = Visibility.Visible;
        var comuns = caminhos.Where(c => c is "processo" or "requerente" or "protocolo" or "pontos_confirmar")
            .Select(c => (c, TabelasRevisao.NomeDoCampo(c))).ToList();
        MontarCampos(Capa, comuns, editavel,
            efetivo: c => TabelasRevisao.TextoEfetivo(p, Capa, c) ?? "",
            original: c => TabelasRevisao.TextoOriginal(p, Capa, c) ?? "",
            alterado: c => rev?.Campos.ContainsKey(c) == true,
            dicaRestaurar: "Volta este texto ao original recebido da IA.",
            orientacao: OrientacaoDosCampos.DaCapa,
            vagaDe: c => vagasDaCapa.GetValueOrDefault(c));
        AtualizarEscolhasDaCapa(p, editavel);
        R.PropRestaurarOriginal.IsEnabled = editavel && rev?.Revisada == true;
        AtualizarDicasDasAcoesDePropriedades();
        MontarHistoricoDoPainel(p, Capa);
    }

    /// <summary>A capa saiu da janela: a seção some e é remontada na próxima vez.</summary>
    void LimparCapa()
    {
        R.PropCapa.Visibility = Visibility.Collapsed;
        R.PropNoPdf.Header = "No relatório";
        if (assinaturaCapa.Length == 0) return;
        assinaturaCapa = "";
        R.PropCapa.Children.Clear();
        vagasDaCapa.Clear();
        menusDaCapa.Clear();
        caixasDosQuadros.Clear();
        validarDaCapa.Clear();
        cabecalhosDosQuadros.Clear();
        dataDaCapa = null;
    }

    static Style EstiloDaCapa(string chave) => (Style)Application.Current.Resources[chave];

    /// <summary>O resumo do cabeçalho de um quadro: na largura normal, ao lado do título, numa linha com reticências; na janela estreita,
    /// embaixo do ponto e do título, quebrando linha.</summary>
    static void AjustarResumoDoQuadro(TextBlock resumo, bool estreita)
    {
        Grid.SetRow(resumo, estreita ? 1 : 0);
        Grid.SetColumn(resumo, estreita ? 0 : 2);
        Grid.SetColumnSpan(resumo, estreita ? 3 : 1);
        resumo.TextWrapping = estreita ? TextWrapping.Wrap : TextWrapping.NoWrap;
        resumo.TextTrimming = TextTrimming.CharacterEllipsis;
        resumo.MaxLines = estreita ? 0 : 1;   // estreita: sem limite de linhas (nada é cortado)
        if (resumo.Parent is not Grid g) return;
        g.RowSpacing = estreita ? 2 : 0;
        // Estreita, o título também quebra (a coluna dele passa a ocupar o resto da linha).
        g.ColumnDefinitions[1].Width = estreita ? new GridLength(1, GridUnitType.Star) : GridLength.Auto;
    }

    static StackPanel TituloDeSecao(string glifo, string texto, bool primeiro = false)
    {
        var s = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Margin = new Thickness(0, primeiro ? 0 : 8, 0, 0) };
        s.Children.Add(new FontIcon { Glyph = glifo, Style = EstiloDaCapa("PmvniIconeAcaoSecundario") });
        var t = new TextBlock { Text = texto, Style = EstiloDaCapa("PmvniJanelaRotulo") };
        AutomationProperties.SetHeadingLevel(t, Microsoft.UI.Xaml.Automation.Peers.AutomationHeadingLevel.Level3);
        s.Children.Add(t);
        return s;
    }

    static TextBlock RotuloDaCapa(string texto) => new() { Text = texto, Style = EstiloDaCapa("PmvniJanelaRotulo") };

    /// <summary>A linha da janela com o ✓ à direita (a marca da esquerda fica vazia: estes campos não saem da capa).</summary>
    Border LinhaComValidar(UIElement meio, string linha, string nome, bool editavel)
    {
        var grade = new Grid { ColumnSpacing = 12 };
        grade.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(20) });
        grade.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grade.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(32) });
        grade.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(32) });
        Grid.SetColumn((FrameworkElement)meio, 1);
        grade.Children.Add(meio);
        var validar = new Button { Style = EstiloDaCapa("PmvniJanelaBotaoIcone"), VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 26, 0, 0),
            Content = new FontIcon { Glyph = Glifos.Validar, Style = EstiloDaCapa("PmvniIconeAcao") }, IsEnabled = editavel };
        AutomationProperties.SetName(validar, "Validar " + nome);
        Dicas.Aplicar(validar, "Validar", "Aplica a escolha ao relatório (também com Enter). Pode ser desfeita.");
        validar.Click += async (_, _) => await ValidarLinhaDaCapaAsync(linha);
        Grid.SetColumn(validar, 2);
        grade.Children.Add(validar);
        validarDaCapa[linha] = validar;
        return new Border { Style = EstiloDaCapa("PmvniJanelaLinha"), Child = grade };
    }

    void MontarEstruturaDaCapa(IReadOnlyList<string> caminhos, bool editavel)
    {
        R.PropCapa.Children.Clear();
        vagasDaCapa.Clear();
        menusDaCapa.Clear();
        caixasDosQuadros.Clear();
        validarDaCapa.Clear();
        cabecalhosDosQuadros.Clear();
        dataDaCapa = null;
        StackPanel Vaga(string campo)
        {
            var v = new StackPanel();
            vagasDaCapa[campo] = v;
            return v;
        }

        R.PropCapa.Children.Add(TituloDeSecao(Glifos.Texto, "Identificação", primeiro: true));
        if (caminhos.Contains("rotulo_data") || caminhos.Contains("data"))
        {
            var meio = new StackPanel { Spacing = 6 };
            meio.Children.Add(RotuloDaCapa("Tipo e data"));
            // 5.2.1: o menu do tipo e o calendário quebram para a linha de baixo numa janela estreita (antes o calendário era cortado).
            var escolhas = new PainelQuebra { Espaco = 8, EspacoLinhas = 8, CentrarNaLinha = true };
            if (caminhos.Contains("rotulo_data"))
            {
                var tipo = new ComboBox { MinWidth = 120, IsEnabled = editavel, VerticalAlignment = VerticalAlignment.Center };
                AutomationProperties.SetName(tipo, "Tipo do relatório");
                tipo.SelectionChanged += (_, _) => { if (tipo.SelectedItem is string t) RegistrarNaCapa("rotulo_data", t); };
                menusDaCapa["rotulo_data"] = tipo;
                escolhas.Children.Add(tipo);
            }
            if (caminhos.Contains("data"))
            {
                var data = new CalendarDatePicker { DateFormat = "{day.integer(2)}/{month.integer(2)}/{year.full}", IsEnabled = editavel, MinWidth = 120, VerticalAlignment = VerticalAlignment.Center };
                AutomationProperties.SetName(data, "Data do relatório");
                data.DateChanged += (_, e) => { if (e.NewDate is { } d) RegistrarNaCapa("data", TabelasRevisao.DataDaCapa(d.Date)); };
                dataDaCapa = data;
                escolhas.Children.Add(data);
            }
            meio.Children.Add(escolhas);
            meio.Children.Add(LinhaDeCampo.Orientacao(OrientacaoDosCampos.DaCapa(LinhaTipoEData)));
            R.PropCapa.Children.Add(LinhaComValidar(meio, LinhaTipoEData, "tipo e data", editavel));
        }
        foreach (var campo in new[] { "processo", "requerente", "protocolo" })
            if (caminhos.Contains(campo)) R.PropCapa.Children.Add(Vaga(campo));

        var quadros = caminhos.Where(c => c.StartsWith("quadros/", StringComparison.Ordinal))
            .Select(c => int.Parse(c.Split('/')[1], Formatos.Cultura)).Distinct().Order().ToList();
        if (quadros.Count > 0) R.PropCapa.Children.Add(TituloDeSecao(Glifos.Lista, "Quadros da capa"));
        foreach (var n in quadros)
            R.PropCapa.Children.Add(MontarQuadroDaCapa(n, caminhos, editavel));

        if (caminhos.Contains("pontos_confirmar"))
        {
            R.PropCapa.Children.Add(TituloDeSecao(Glifos.Avisos, "Pontos a confirmar"));
            R.PropCapa.Children.Add(Vaga("pontos_confirmar"));
        }
    }

    /// <summary>Um quadro recolhível: no cabeçalho o ponto da cor, o título e o resumo; dentro, o menu de cor, o título, o destaque e o
    /// apoio, com um ✓ para o quadro inteiro.</summary>
    Expander MontarQuadroDaCapa(int n, IReadOnlyList<string> caminhos, bool editavel)
    {
        var prefixo = "quadros/" + n.ToString(Formatos.Cultura);
        var ponto = new Ellipse { Width = 10, Height = 10, VerticalAlignment = VerticalAlignment.Center };
        var titulo = new TextBlock { Style = EstiloDaCapa("PmvniJanelaRotulo"), VerticalAlignment = VerticalAlignment.Center };
        var resumo = new TextBlock { Style = EstiloDaCapa("PmvniSecondaryTextStyle"), VerticalAlignment = VerticalAlignment.Center };
        // O ponto, o título e o resumo numa linha; o resumo longo termina em reticências. Na janela estreita (revisão 5.2.1, M7/N5) o
        // resumo desce para a linha de baixo e quebra, em vez de ser cortado.
        var cabecalho = new Grid { ColumnSpacing = 10 };
        cabecalho.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        cabecalho.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        cabecalho.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        cabecalho.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        cabecalho.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        titulo.TextWrapping = TextWrapping.Wrap;
        Grid.SetColumn(titulo, 1);
        cabecalho.Children.Add(ponto);
        cabecalho.Children.Add(titulo);
        cabecalho.Children.Add(resumo);
        AjustarResumoDoQuadro(resumo, janelaGrupoEstreita);
        cabecalhosDosQuadros[n] = (ponto, titulo, resumo);

        var meio = new StackPanel { Spacing = 6 };
        meio.Children.Add(RotuloDaCapa("Quadro " + (n + 1).ToString(Formatos.Cultura)));
        FrameworkElement? menuDaCor = null, caixaDoTitulo = null;
        if (caminhos.Contains(prefixo + "/cor"))
        {
            var cor = new ComboBox { MinWidth = 120, IsEnabled = editavel };
            AutomationProperties.SetName(cor, "Cor do quadro " + (n + 1).ToString(Formatos.Cultura));
            foreach (var (codigo, nome) in TabelasRevisao.CoresDosQuadros)
            {
                var conteudo = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
                conteudo.Children.Add(new Ellipse { Width = 10, Height = 10, Fill = PincelDaCor(codigo), VerticalAlignment = VerticalAlignment.Center });
                conteudo.Children.Add(new TextBlock { Text = nome, VerticalAlignment = VerticalAlignment.Center });
                cor.Items.Add(new ComboBoxItem { Content = conteudo, Tag = codigo });
            }
            cor.SelectionChanged += (_, _) => { if (cor.SelectedItem is ComboBoxItem { Tag: string c }) RegistrarNaCapa(prefixo + "/cor", c); };
            menusDaCapa[prefixo + "/cor"] = cor;
            menuDaCor = cor;
        }
        if (caminhos.Contains(prefixo + "/titulo"))
            caixaDoTitulo = CaixaDoQuadro(prefixo + "/titulo", "Título do quadro " + (n + 1).ToString(Formatos.Cultura), editavel);
        // 5.2.1: estreita, a caixa do título desce para baixo do menu da cor.
        if (menuDaCor is not null && caixaDoTitulo is not null) meio.Children.Add(Empilhamento.Linha(menuDaCor, caixaDoTitulo, 260));
        else if ((menuDaCor ?? caixaDoTitulo) is { } sozinho) meio.Children.Add(sozinho);
        meio.Children.Add(LinhaDeCampo.Orientacao(OrientacaoDosCampos.DaCapa("quadro")));
        foreach (var (parte, nome) in new[] { ("destaque", "Destaque"), ("apoio", "Apoio") })
        {
            if (!caminhos.Contains(prefixo + "/" + parte)) continue;
            meio.Children.Add(RotuloDaCapa(nome));
            meio.Children.Add(CaixaDoQuadro(prefixo + "/" + parte, nome + " do quadro " + (n + 1).ToString(Formatos.Cultura), editavel));
            meio.Children.Add(LinhaDeCampo.Orientacao(OrientacaoDosCampos.DaCapa(parte)));
        }
        var expander = new Expander
        {
            Header = cabecalho, Content = LinhaComValidar(meio, prefixo, "quadro " + (n + 1).ToString(Formatos.Cultura), editavel),
            HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch, IsExpanded = quadrosAbertos.Contains(n),
        };
        expander.Expanding += (_, _) => quadrosAbertos.Add(n);
        expander.Collapsed += (_, _) => quadrosAbertos.Remove(n);
        return expander;
    }

    static Brush PincelDaCor(string? codigo) =>
        Application.Current.Resources.TryGetValue(codigo == "g" ? "SystemFillColorSuccessBrush" : codigo == "y" ? "SystemFillColorCautionBrush" : "SystemFillColorNeutralBrush", out var o)
            && o is Brush b ? b : new SolidColorBrush(Microsoft.UI.Colors.Gray);

    TextBox CaixaDoQuadro(string campo, string nome, bool editavel)
    {
        var caixa = CartoesDePainel.Caixa("", nome, editavel);
        // Digitar só marca a edição como não validada; Enter aplica o quadro inteiro; Esc volta ao texto gravado.
        caixa.TextChanged += (_, _) => RegistrarNaCapa(campo, caixa.Text);
        caixa.KeyDown += async (_, e) =>
        {
            if (e.Key == Windows.System.VirtualKey.Enter) { e.Handled = true; await ValidarLinhaDaCapaAsync(LinhaDoCampoDaCapa(campo)!); }
            else if (e.Key == Windows.System.VirtualKey.Escape) { e.Handled = true; caixa.Text = caixa.Tag as string ?? ""; }
        };
        caixasDosQuadros[campo] = caixa;
        return caixa;
    }

    /// <summary>Uma escolha ou digitação num campo próprio da capa: fica pendente até o ✓ (igual ao gravado, deixa de ser pendência).</summary>
    void RegistrarNaCapa(string campo, string texto)
    {
        if (atualizandoPropriedades || grupoNaJanela != Capa || sessao?.Revisao.Projeto is not { } p) return;
        pendentes.Digitado(campo, texto, TabelasRevisao.TextoEfetivo(p, Capa, campo) ?? "");
        AtualizarMarcasDaCapa();
        AtualizarRodapeDaJanela();
    }

    void AtualizarMarcasDaCapa()
    {
        foreach (var (linha, botao) in validarDaCapa)
            botao.Style = EstiloDaCapa(CamposDaLinhaDaCapa(linha).Any(pendentes.Pendente) ? "PmvniJanelaBotaoIconeDestaque" : "PmvniJanelaBotaoIcone");
    }

    /// <summary>Os valores gravados nos menus, no calendário e nas caixas dos quadros; um campo com edição pendente mostra o que foi escolhido.</summary>
    void AtualizarEscolhasDaCapa(Projeto p, bool editavel)
    {
        string Gravado(string c) => TabelasRevisao.TextoEfetivo(p, Capa, c) ?? "";
        string Mostrar(string c)
        {
            if (pendentes.Texto(c) is { } emEspera) pendentes.Digitado(c, emEspera, Gravado(c));
            return pendentes.Texto(c) ?? Gravado(c);
        }
        if (menusDaCapa.TryGetValue("rotulo_data", out var tipo))
        {
            var valor = Mostrar("rotulo_data");
            var opcoes = TabelasRevisao.TiposDaCapa.Append(TabelasRevisao.TextoOriginal(p, Capa, "rotulo_data") ?? "").Append(valor)
                .Where(x => x.Length > 0).Distinct(StringComparer.Ordinal).ToList();
            if (!tipo.Items.OfType<string>().SequenceEqual(opcoes))
            {
                tipo.Items.Clear();
                foreach (var o in opcoes) tipo.Items.Add(o);
            }
            if (!Equals(tipo.SelectedItem, valor)) tipo.SelectedItem = valor;
        }
        if (dataDaCapa is { } data)
        {
            var texto = Mostrar("data");
            data.PlaceholderText = texto.Length > 0 ? texto : "dd/mm/aaaa";
            var lida = TabelasRevisao.LerDataDaCapa(texto);
            if (data.Date?.Date != lida) data.Date = lida is { } d ? new DateTimeOffset(d) : null;
        }
        foreach (var (campo, menu) in menusDaCapa.Where(m => m.Key.EndsWith("/cor", StringComparison.Ordinal)))
        {
            var valor = Mostrar(campo);
            var item = menu.Items.OfType<ComboBoxItem>().FirstOrDefault(i => Equals(i.Tag, valor));
            menu.PlaceholderText = item is null ? valor : "";
            if (!ReferenceEquals(menu.SelectedItem, item)) menu.SelectedItem = item;
        }
        foreach (var (campo, caixa) in caixasDosQuadros)
        {
            caixa.Tag = Gravado(campo);
            var valor = Mostrar(campo);
            if (caixa.Text != valor && !TemFoco(caixa)) caixa.Text = valor;
        }
        foreach (var (n, (ponto, titulo, resumo)) in cabecalhosDosQuadros)
        {
            var prefixo = "quadros/" + n.ToString(Formatos.Cultura);
            ponto.Fill = PincelDaCor(Mostrar(prefixo + "/cor"));
            titulo.Text = Mostrar(prefixo + "/titulo");
            var destaque = Mostrar(prefixo + "/destaque");
            var apoio = Mostrar(prefixo + "/apoio");
            resumo.Text = destaque.Length > 0 && apoio.Length > 0 ? destaque + " · " + apoio : destaque + apoio;
        }
        foreach (var b in validarDaCapa.Values) b.IsEnabled = editavel;
        AtualizarMarcasDaCapa();
    }

    /// <summary>"Descartar" na pergunta das pendências: o campo próprio da capa volta ao texto gravado. False se o campo não é da capa.</summary>
    bool DescartarNaCapa(string campo)
    {
        if (LinhaDoCampoDaCapa(campo) is null || sessao?.Revisao.Projeto is not { } p) return false;
        pendentes.Validado(campo);
        var gravado = TabelasRevisao.TextoEfetivo(p, Capa, campo) ?? "";
        if (caixasDosQuadros.TryGetValue(campo, out var caixa)) caixa.Text = gravado;
        AtualizarEscolhasDaCapa(p, Editavel);
        return true;
    }

    /// <summary>✓ (ou Enter) de uma linha da capa com mais de um campo: aplica o que está pendente nela; dois ou mais campos entram num
    /// lote (um Desfazer). Recusada, a edição continua pendente.</summary>
    internal async Task ValidarLinhaDaCapaAsync(string linha)
    {
        if (atualizandoPropriedades || !Editavel || grupoNaJanela != Capa) return;
        var campos = CamposDaLinhaDaCapa(linha).Select(c => (Campo: c, Texto: pendentes.Texto(c))).Where(x => x.Texto is not null).ToList();
        if (campos.Count == 0) return;
        if (campos.Count == 1) await TentarAsync(() => EditarTextoAsync(Capa, campos[0].Campo, campos[0].Texto!));
        else
        {
            var descricao = linha == LinhaTipoEData ? "Capa: tipo e data" : "Capa: quadro " + (int.Parse(linha.Split('/')[1], Formatos.Cultura) + 1).ToString(Formatos.Cultura);
            await TentarAsync(() => NaFilaAsync(() => AplicarAsync(new Lote(Capa, campos.Select(x => (Comando)new DefinirCampo(Capa, x.Campo, x.Texto!)).ToList(), descricao))));
        }
        if (ultimosErros.Count == 0)
            foreach (var (campo, _) in campos) pendentes.Validado(campo);
        if (sessao?.Revisao.Projeto is { } p) AtualizarEscolhasDaCapa(p, Editavel);
        AtualizarRodapeDaJanela();
    }
}
