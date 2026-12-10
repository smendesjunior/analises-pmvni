using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Pmvni.Revisao;
using Windows.Foundation;

namespace Pmvni.App;

/// <summary>A janela flutuante do grupo do despacho (2026-12-06, pedido do usuário: "o mesmo sistema de grupos dos relatórios em todos os
/// tipos de despacho"). Clicar num grupo da folha (cabeçalho, exigência, título de grupo, parágrafo) abre a janela dele, montada a partir
/// de <see cref="GruposDespacho.Descrever"/>: "No despacho: Aparece/Fora", as caixas de uma linha (<see cref="LinhaDeCampo"/>, como no
/// relatório: ✓ ou Enter aplica) e, no texto do despacho, o editor de texto completo (<see cref="EditorTextoDespacho"/> embutido, com
/// todas as ferramentas). "Concluir" aplica o que falta e fecha; Fechar ou Esc perguntam antes de perder edições. A mesma janela abre vazia
/// para escrever uma exigência nova (Página Inicial › Adicionar exigência). Quem muda o rascunho é a janela principal
/// (MainWindow.NovoDespacho.cs), pelos eventos abaixo; depois de cada mudança ela chama <see cref="AtualizarJanelaGrupo"/>.</summary>
public sealed partial class PaginaNovoDespacho
{
    /// <summary>A descrição atual de um grupo (null = ele não existe mais).</summary>
    internal Func<string, GrupoDespacho?>? DescreverGrupo { get; set; }

    /// <summary>O título de grupo que uma exigência nova recebe (o último grupo do despacho, ou o padrão).</summary>
    internal Func<string>? GrupoDaExigenciaNova { get; set; }

    /// <summary>As edições de um "✓" ou do "Concluir" (um Desfazer volta todas juntas).</summary>
    internal event Action<IReadOnlyList<EdicaoDeCampo>>? GrupoEditado;
    /// <summary>"No despacho": o grupo e se aparece.</summary>
    internal event Action<string, bool>? GrupoVisibilidade;
    /// <summary>"Restaurar" de uma caixa: a chave do campo.</summary>
    internal event Action<string>? CampoRestaurado;
    /// <summary>"Restaurar original" do rodapé: as chaves de todos os campos do grupo.</summary>
    internal event Action<IReadOnlyList<string>>? GrupoRestaurado;
    /// <summary>Mover acima/abaixo: o id da exigência e o sentido.</summary>
    internal event Action<string, int>? ExigenciaMovida;
    /// <summary>"Concluir" na exigência nova: o título do grupo, o texto formatado e o fundamento.</summary>
    internal event Action<string, TextoRico, string>? ExigenciaCriada;
    internal event Action? DesfazerPedido;
    internal event Action? RefazerPedido;

    /// <summary>Id do grupo na janela; null = fechada.</summary>
    internal string? GrupoAberto { get; private set; }
    const string IdExigenciaNova = "nova-exigencia";
    internal bool JanelaGrupoAberta => GrupoAberto is not null;
    internal bool GrupoAguardandoIa => camposNaJanela.Any(c => c.Editor?.AguardandoIa == true);
    internal bool GrupoComEdicao => GrupoAguardandoIa || camposNaJanela.Any(c => Lido(c) is not null);

    internal GrupoDespacho? ContextoDoCampo(string chave)
    {
        if (grupoNaJanela is not { } grupo || camposNaJanela.All(c => c.Campo.Chave != chave)) return null;
        return grupo with { Campos = camposNaJanela.Select(c => Lido(c) is { } e
            ? c.Campo with { Valor = e.Texto, Rico = e.Rico } : c.Campo).ToArray() };
    }

    GrupoDespacho? grupoNaJanela;
    readonly List<CampoNaJanela> camposNaJanela = [];
    Point? posicaoJanelaGrupo;
    bool janelaGrupoLigada;
    bool sincronizandoJanela;
    bool perguntandoFechamento;

    /// <summary>Uma caixa da janela: o campo descrito e o controle que o edita.</summary>
    sealed class CampoNaJanela
    {
        public required CampoGrupo Campo { get; set; }
        public LinhaDeCampo? Linha { get; init; }
        public EditorTextoDespacho? Editor { get; init; }
        public TextoRico? Carregado { get; set; }
        /// <summary>O editor completo já recebeu o texto (a caixa só o aceita depois de aparecer na tela); antes disso ele não é lido.</summary>
        public bool Pronto { get; set; }
        public Border? MarcaAlterado { get; init; }
        public Border? MarcaPendente { get; init; }
        public Button? Restaurar { get; init; }
        public StackPanel? BlocoOriginal { get; init; }
        public TextBlock? TextoOriginal { get; init; }
        public List<CheckBox>? Opcoes { get; init; }
        public TextBox? Outro { get; init; }
    }

    /// <summary>O editor completo da janela aberta (captura); null = nenhum.</summary>
    internal EditorTextoDespacho? EditorDaJanela => camposNaJanela.FirstOrDefault(c => c.Editor is not null)?.Editor;

    /// <summary>Habilita os botões Desfazer e Refazer do cabeçalho da janela.</summary>
    internal void DefinirDesfazer(bool podeDesfazer, bool podeRefazer)
    {
        GrupoDesfazer.IsEnabled = podeDesfazer;
        GrupoRefazer.IsEnabled = podeRefazer;
    }

    void LigarJanelaGrupo()
    {
        if (janelaGrupoLigada) return;
        janelaGrupoLigada = true;
        ArrasteDeJanela.Ligar(JanelaGrupoCabecalho, JanelaGrupo, AreaPrevia, p => { posicaoJanelaGrupo = p; PosicionarJanelaGrupo(); });
        AreaPrevia.SizeChanged += (_, _) => { if (JanelaGrupoAberta) PosicionarJanelaGrupo(); };
        JanelaGrupo.SizeChanged += (_, _) => { if (JanelaGrupoAberta) PosicionarJanelaGrupo(); };
        JanelaGrupo.KeyDown += async (_, e) =>
        {
            if (e.Key != Windows.System.VirtualKey.Escape || e.Handled) return;
            e.Handled = true;
            await FecharJanelaGrupoAsync();
        };
        GrupoFechar.Click += async (_, _) => await FecharJanelaGrupoAsync();
        GrupoConcluir.Click += (_, _) => Concluir();
        GrupoDesfazer.Click += (_, _) => DesfazerPedido?.Invoke();
        GrupoRefazer.Click += (_, _) => RefazerPedido?.Invoke();
        GrupoRestaurar.Click += (_, _) =>
        {
            if (grupoNaJanela is { } g) GrupoRestaurado?.Invoke(g.Campos.Select(c => c.Chave).ToList());
        };
        GrupoNoDespacho.Toggled += (_, _) =>
        {
            if (!sincronizandoJanela && GrupoAberto is { } id && id != IdExigenciaNova) GrupoVisibilidade?.Invoke(id, GrupoNoDespacho.IsOn);
        };
        GrupoAcima.Click += (_, _) => { if (GruposDespacho.IdDaExigencia(GrupoAberto ?? "") is { } id) ExigenciaMovida?.Invoke(id, -1); };
        GrupoAbaixo.Click += (_, _) => { if (GruposDespacho.IdDaExigencia(GrupoAberto ?? "") is { } id) ExigenciaMovida?.Invoke(id, 1); };
    }

    /// <summary>Abre (ou troca) a janela do grupo <paramref name="grupo"/>, com o foco na caixa de <paramref name="foco"/> (o trecho clicado).
    /// Com edições não aplicadas no grupo que estava aberto, pergunta antes.</summary>
    internal async void AbrirGrupo(string grupo, string? foco)
    {
        if (GrupoAberto == grupo) { Focar(foco); return; }
        if (JanelaGrupoAberta && !await FecharJanelaGrupoAsync()) return;
        if (DescreverGrupo?.Invoke(grupo) is not { } g) return;
        LigarJanelaGrupo();
        GrupoAberto = grupo;
        Montar(g, new Dictionary<string, EdicaoDeCampo>());
        MostrarJanela();
        Focar(foco);
    }

    /// <summary>A janela vazia de uma exigência nova: grupo, texto (editor completo) e fundamento; "Concluir" a põe no fim do despacho.</summary>
    internal async void AbrirExigenciaNova()
    {
        if (JanelaGrupoAberta && !await FecharJanelaGrupoAsync()) return;
        LigarJanelaGrupo();
        GrupoAberto = IdExigenciaNova;
        var grupo = GrupoDaExigenciaNova?.Invoke() ?? "";
        Montar(new GrupoDespacho(IdExigenciaNova, "Exigência nova", "Escreva a exigência", true, null,
        [
            new CampoGrupo("nova:grupo", "Grupo", TipoCampoGrupo.Linha, grupo, null, null, false),
            new CampoGrupo("nova:texto", "Texto da exigência", TipoCampoGrupo.Rico, "", TextoRico.DeTexto(""), null, false),
            new CampoGrupo("nova:fundamento", "Fundamento", TipoCampoGrupo.Linha, "", null, null, false),
        ]), new Dictionary<string, EdicaoDeCampo>());
        MostrarJanela();
        Focar("nova:texto");
    }

    void MostrarJanela()
    {
        JanelaGrupo.Visibility = Visibility.Visible;
        PosicionarJanelaGrupo();
    }

    void PosicionarJanelaGrupo()
    {
        var w = AreaPrevia.ActualWidth;
        var h = AreaPrevia.ActualHeight;
        if (w <= 0 || h <= 0) return;
        const double margem = 16;
        JanelaGrupo.MaxHeight = Math.Min(h, Math.Max(240, h - 2 * margem));
        var largura = Math.Max(Math.Min(360, w), Math.Min(560, w - 2 * margem));
        if (JanelaGrupo.Width != largura) JanelaGrupo.Width = largura;
        var p = ArrasteDeJanela.Limitar(posicaoJanelaGrupo ?? new Point(w - largura - margem, margem), largura,
            Math.Min(JanelaGrupo.ActualHeight, JanelaGrupo.MaxHeight), w, h);
        Canvas.SetLeft(JanelaGrupo, p.X);
        Canvas.SetTop(JanelaGrupo, p.Y);
    }

    /// <summary>O despacho mudou (uma edição aplicada, Desfazer, a IA): a janela aberta mostra os valores novos e guarda o que ainda
    /// não foi aplicado; o grupo que deixou de existir fecha a janela. Auditoria 2026-12-07: com os mesmos campos, a janela é atualizada
    /// no lugar (<see cref="AtualizarNoLugar"/>) — o foco, o cursor e uma consulta à IA em outro campo continuam; só com campos
    /// diferentes (outro grupo, trecho que apareceu ou sumiu) ela é remontada.</summary>
    internal void AtualizarJanelaGrupo()
    {
        if (GrupoAberto is not { } id || id == IdExigenciaNova) return;
        if (DescreverGrupo?.Invoke(id) is not { } g) { FecharJanelaGrupo(); return; }
        if (grupoNaJanela is { } atual && GruposNaJanela.MesmaEstrutura(atual, g)) { AtualizarNoLugar(g); return; }
        Montar(g, Pendentes().ToDictionary(e => e.Chave));
    }

    /// <summary>Os valores novos nas caixas que já existem: a caixa com edição pendente mantém o que foi digitado; a sem pendência recebe
    /// o valor gravado (o editor completo só é recarregado se o texto gravado mudou de fato).</summary>
    void AtualizarNoLugar(GrupoDespacho g)
    {
        grupoNaJanela = g;
        Cabecalho(g, g.Id == IdExigenciaNova);
        for (var i = 0; i < g.Campos.Count && i < camposNaJanela.Count; i++)
        {
            var c = camposNaJanela[i];
            var campo = g.Campos[i];
            var pendenteAntes = Lido(c) is not null;
            c.Campo = campo;
            if (c.Linha is { } linha)
            {
                if (!pendenteAntes) linha.TrocarTexto(campo.Valor);
                linha.Mostrar(campo.Valor, campo.Alterado, null, Lido(c) is not null);
                linha.MostrarOriginal(campo.Original is { } o && campo.Alterado ? o : null);
                continue;
            }
            if (c.Editor is { } editor)
            {
                var gravado = campo.Rico ?? TextoRico.DeTexto(campo.Valor);
                var antes = c.Carregado ?? gravado;
                c.Carregado = gravado;
                // Sem pendência e com o gravado mudado (✓ de outra caixa, Desfazer, IA): a caixa recebe o texto novo. Com pendência, o
                // digitado fica (quem digita não perde o texto), avaliado contra o gravado novo.
                if (c.Pronto && !pendenteAntes && GruposNaJanela.RicoMudou(gravado, antes)) editor.Carregar(gravado);
                if (c.MarcaAlterado is { } ma) ma.Visibility = campo.Alterado ? Visibility.Visible : Visibility.Collapsed;
                if (c.Restaurar is { } rb) rb.Visibility = campo.Alterado ? Visibility.Visible : Visibility.Collapsed;
                if (c.BlocoOriginal is { } bo) bo.Visibility = campo.Original is not null && campo.Alterado ? Visibility.Visible : Visibility.Collapsed;
                if (c.TextoOriginal is { } to) to.Text = campo.Original ?? "";
                if (c.MarcaPendente is { } mp) mp.Visibility = Lido(c) is not null ? Visibility.Visible : Visibility.Collapsed;
                continue;
            }
            if (c.Opcoes is { } opcoes && !pendenteAntes)
            {
                var (marcadas, outro) = GruposNaJanela.LerIntervencao(campo.Valor);
                foreach (var o in opcoes) o.IsChecked = marcadas.Contains((string)o.Content, StringComparer.OrdinalIgnoreCase);
                if (c.Outro is { } caixa && caixa.Text != outro) caixa.Text = outro;
            }
        }
        AtualizarEstado();
    }

    /// <summary>Fecha sem perguntar (o despacho foi trocado ou saiu da edição).</summary>
    internal void FecharJanelaGrupo()
    {
        foreach (var c in camposNaJanela) c.Editor?.CancelarIa();
        GrupoAberto = null;
        grupoNaJanela = null;
        camposNaJanela.Clear();
        GrupoCampos.Children.Clear();
        JanelaGrupo.Visibility = Visibility.Collapsed;
        editorAberto = null;
    }

    /// <summary>Fechar (✕ ou Esc): com edições não aplicadas, pergunta (Aplicar / Descartar / Voltar). false = a janela continua aberta.</summary>
    internal async Task<bool> FecharJanelaGrupoAsync()
    {
        if (perguntandoFechamento) return false;
        if (!JanelaGrupoAberta) return true;
        var pendentes = GrupoAberto == IdExigenciaNova
            ? camposNaJanela.Count(c => c.Editor is { } editor ? c.Pronto && editor.Ler().TextoPlano.Trim().Length > 0 : Lido(c) is not null)
            : Pendentes().Count;
        if (pendentes > 0)
        {
            var id = GrupoAberto;
            RespostaFechamento resposta;
            perguntandoFechamento = true;
            try { resposta = await Perguntas.Atual.PerguntarFechamentoAsync(pendentes); }
            finally { perguntandoFechamento = false; }
            if (GrupoAberto != id) return false;
            switch (resposta)
            {
                case RespostaFechamento.Voltar: return false;
                case RespostaFechamento.Validar: return Concluir();
            }
        }
        FecharJanelaGrupo();
        return true;
    }

    /// <summary>"Concluir": aplica o que falta (ou cria a exigência nova) e fecha. false = faltou o texto da exigência nova.</summary>
    bool Concluir()
    {
        if (GrupoAberto == IdExigenciaNova)
        {
            var texto = camposNaJanela.FirstOrDefault(c => c.Editor is not null)?.Editor?.Ler() ?? TextoRico.DeTexto("");
            if (texto.TextoPlano.Trim().Length == 0)
            {
                MostrarEstado(0, "Escreva o texto da exigência antes de concluir.");
                EditorDaJanela?.Caixa.Focus(FocusState.Programmatic);
                return false;
            }
            var grupo = camposNaJanela.FirstOrDefault(c => c.Campo.Chave == "nova:grupo")?.Linha?.Caixa.Text ?? "";
            var fundamento = camposNaJanela.FirstOrDefault(c => c.Campo.Chave == "nova:fundamento")?.Linha?.Caixa.Text ?? "";
            FecharJanelaGrupo();
            ExigenciaCriada?.Invoke(grupo.Trim(), texto, fundamento.Trim());
            return true;
        }
        var edicoes = Pendentes();
        FecharJanelaGrupo();
        if (edicoes.Count > 0) GrupoEditado?.Invoke(edicoes);
        return true;
    }

    /// <summary>O que foi digitado e ainda não foi aplicado, na ordem das caixas.</summary>
    List<EdicaoDeCampo> Pendentes()
    {
        var lista = new List<EdicaoDeCampo>();
        foreach (var c in camposNaJanela)
            if (Lido(c) is { } e) lista.Add(e);
        return lista;
    }

    static EdicaoDeCampo? Lido(CampoNaJanela c)
    {
        if (c.Linha is { } l)
            return GruposNaJanela.LinhaMudou(l.Caixa.Text, c.Campo.Valor) ? new EdicaoDeCampo(c.Campo.Chave, l.Caixa.Text, null) : null;
        if (c.Editor is { } e && c.Carregado is { } carregado)
        {
            // Auditoria 2026-12-07: a caixa ainda não carregada está vazia; lida, o vazio virava uma edição que apagava o texto.
            if (!c.Pronto) return null;
            var novo = e.Ler();
            return GruposNaJanela.RicoPendente(c.Pronto, novo, carregado) ? new EdicaoDeCampo(c.Campo.Chave, novo.TextoPlano, novo) : null;
        }
        if (c.Opcoes is { } opcoes)
        {
            var texto = GruposNaJanela.Intervencao(opcoes.Where(x => x.IsChecked == true).Select(x => (string)x.Content), c.Outro?.Text ?? "");
            return GruposNaJanela.LinhaMudou(texto, c.Campo.Valor) ? new EdicaoDeCampo(c.Campo.Chave, texto, null) : null;
        }
        return null;
    }

    /// <summary>Monta a janela do grupo <paramref name="g"/>; <paramref name="manter"/>: o que estava digitado e não aplicado volta às caixas.</summary>
    void Montar(GrupoDespacho g, IReadOnlyDictionary<string, EdicaoDeCampo> manter)
    {
        foreach (var c in camposNaJanela) c.Editor?.CancelarIa();
        var nova = g.Id == IdExigenciaNova;
        grupoNaJanela = g;
        Cabecalho(g, nova);

        camposNaJanela.Clear();
        GrupoCampos.Children.Clear();
        if (g.Campos.Count == 0)
            GrupoCampos.Children.Add(LinhaDeCampo.Orientacao(
                "Este parágrafo não tem texto para editar. Aqui você escolhe se ele aparece no despacho (No despacho: Aparece/Fora)."));
        foreach (var campo in g.Campos)
        {
            manter.TryGetValue(campo.Chave, out var digitado);
            var c = campo.Tipo switch
            {
                TipoCampoGrupo.Rico => CampoRico(campo, digitado),
                TipoCampoGrupo.Intervencao => CampoIntervencao(campo, digitado),
                _ => CampoLinha(campo, digitado, nova),
            };
            camposNaJanela.Add(c);
        }
        AtualizarEstado();
        editorAberto = EditorDaJanela;
    }

    /// <summary>O cabeçalho da janela (tipo, título, "No despacho", situação, mover, Restaurar e Concluir) com o grupo <paramref name="g"/>.</summary>
    void Cabecalho(GrupoDespacho g, bool nova)
    {
        sincronizandoJanela = true;
        try
        {
            GrupoTipo.Text = g.Tipo;
            GrupoTitulo.Text = g.Titulo;
            AutomationProperties.SetName(JanelaGrupo, g.Tipo + ": " + g.Titulo);
            GrupoFaixa.Visibility = nova ? Visibility.Collapsed : Visibility.Visible;
            GrupoNoDespacho.IsOn = g.Visivel;
            GrupoSituacao.Situacao = g.Situacao;
            GrupoBlocoSituacao.Visibility = g.Situacao is null ? Visibility.Collapsed : Visibility.Visible;
            var exigencia = GruposDespacho.IdDaExigencia(g.Id) is not null;
            GrupoBlocoMover.Visibility = exigencia ? Visibility.Visible : Visibility.Collapsed;
            // Sem situação nem posição, o "No despacho" vai para a esquerda (alinhado com os cartões, sem um vão vazio antes dele).
            Grid.SetColumn(GrupoNoDespacho, exigencia || g.Situacao is not null ? 1 : 0);
            GrupoRestaurar.Visibility = nova ? Visibility.Collapsed : Visibility.Visible;
            GrupoRestaurar.IsEnabled = g.Campos.Any(c => c.Alterado);
            DicasDeBotoesDoDespacho.Atualizar(GrupoRestaurar, "Nada foi alterado neste grupo.");
            GrupoConcluir.Content = nova ? "Adicionar ao despacho" : "Concluir";
            AutomationProperties.SetName(GrupoConcluir, nova ? "Adicionar a exigência ao despacho" : "Concluir e fechar a janela");
        }
        finally { sincronizandoJanela = false; }
    }

    CampoNaJanela CampoLinha(CampoGrupo campo, EdicaoDeCampo? digitado, bool nova)
    {
        var linha = new LinhaDeCampo(campo.Chave, campo.Rotulo, OrientacaoDoCampo(campo.Chave), true, false, semColunaDaMarca: true);
        linha.Ia.Visibility = Visibility.Collapsed;
        if (nova) linha.Validar.Visibility = Visibility.Collapsed;
        linha.Mostrar(campo.Valor, campo.Alterado, null, false);
        if (digitado is not null) linha.TrocarTexto(digitado.Texto);
        linha.MostrarOriginal(campo.Original is { } o && campo.Alterado ? o : null);
        var c = new CampoNaJanela { Campo = campo, Linha = linha };
        linha.AoDigitar += (_, _) => AtualizarEstado();
        linha.AoValidar += (chave, texto) =>
        {
            if (nova) return Task.CompletedTask;
            if (GruposNaJanela.LinhaMudou(texto, c.Campo.Valor)) GrupoEditado?.Invoke([new EdicaoDeCampo(chave, texto, null)]);
            return Task.CompletedTask;
        };
        linha.AoRestaurar += chave => { CampoRestaurado?.Invoke(chave); return Task.CompletedTask; };
        GrupoCampos.Children.Add(linha);
        linha.DefinirPendente(Lido(c) is not null);
        return c;
    }

    CampoNaJanela CampoRico(CampoGrupo campo, EdicaoDeCampo? digitado)
    {
        var restaurar = CartoesDePainel.BotaoPequeno(Glifos.Restaurar, "Restaurar", "Restaurar " + campo.Rotulo, "Volta este texto ao original.");
        restaurar.Visibility = campo.Alterado ? Visibility.Visible : Visibility.Collapsed;
        restaurar.Click += (_, _) => CampoRestaurado?.Invoke(campo.Chave);
        var cabeca = new PainelQuebra { Espaco = 8, EspacoLinhas = 4, CentrarNaLinha = true, MinHeight = 20 };
        cabeca.Children.Add(new TextBlock { Text = campo.Rotulo, Style = (Style)Application.Current.Resources["PmvniJanelaRotulo"] });
        // A marca "Alterado" existe sempre (escondida quando não vale), para a atualização no lugar poder ligá-la e desligá-la.
        var marcaAlterado = new Border { Style = (Style)Application.Current.Resources["PmvniPainelMarca"], Visibility = campo.Alterado ? Visibility.Visible : Visibility.Collapsed,
            Child = new TextBlock { Text = "Alterado", Style = (Style)Application.Current.Resources["PmvniPainelMarcaTexto"] } };
        cabeca.Children.Add(marcaAlterado);
        var marcaPendente = new Border { Style = (Style)Application.Current.Resources["PmvniJanelaMarcaPendente"], Visibility = Visibility.Collapsed,
            Child = new TextBlock { Text = "Não aplicado", Style = (Style)Application.Current.Resources["PmvniPainelMarcaTexto"] } };
        cabeca.Children.Add(marcaPendente);
        cabeca.Children.Add(restaurar);

        var janela = XamlRoot?.Size ?? default;
        var alturaMaxima = double.IsFinite(janela.Height) && janela.Height > 0 ? Math.Max(240, janela.Height - 240) : 600;
        var chave = campo.Chave;
        // Os campos de uma linha (protocolo, requerente, assunto, títulos, área) usam o mesmo editor, mais baixo e sem o pedido à IA.
        var curto = ConteudoDespacho.EmUmaLinha(chave);
        Func<string, string, CancellationToken, Task<string>>? ia = PedirAIaNoEditor is { } pedir && !chave.StartsWith("nova:", StringComparison.Ordinal) && !curto
            ? (instrucao, md, ct) => pedir(chave, instrucao, md, ct) : null;
        var altura = curto ? (56d, Math.Min(160d, alturaMaxima)) : (ConteudoDespacho.IndiceDoTexto(chave) is not null ? 96d : 180d, alturaMaxima);
        var editor = new EditorTextoDespacho(campo.Rotulo, layout?.Fonte ?? "Verdana", layout?.TamanhoPt ?? 10, 480, altura, (480, alturaMaxima), ia, embutido: true)
        {
            AlinhamentoBase = AlinhamentoRico.Justificado,
        };
        var carregado = campo.Rico ?? TextoRico.DeTexto(campo.Valor);
        // O bloco do original existe sempre (escondido quando não vale), para a atualização no lugar poder mostrá-lo.
        var textoOriginal = CartoesDePainel.Valor(campo.Original ?? "");
        textoOriginal.Opacity = 0.75;
        textoOriginal.IsTextSelectionEnabled = true;
        var deOnde = ConteudoDespacho.IndiceDoTexto(chave) is not null ? "Original do modelo" : "Original do relatório";
        var blocoOriginal = new StackPanel { Spacing = 2, Children = { CartoesDePainel.Apoio(deOnde), textoOriginal },
            Visibility = campo.Original is not null && campo.Alterado ? Visibility.Visible : Visibility.Collapsed };
        var c = new CampoNaJanela
        {
            Campo = campo, Editor = editor, Carregado = carregado, MarcaAlterado = marcaAlterado, MarcaPendente = marcaPendente, Restaurar = restaurar,
            BlocoOriginal = blocoOriginal, TextoOriginal = textoOriginal,
        };
        var bloco = new StackPanel { Spacing = 6 };
        bloco.Children.Add(cabeca);
        bloco.Children.Add(editor.Painel);
        if (OrientacaoDoCampo(chave) is { } orientacao && orientacao != OrientacaoPadrao) bloco.Children.Add(LinhaDeCampo.Orientacao(orientacao));
        bloco.Children.Add(blocoOriginal);
        GrupoCampos.Children.Add(new Border { Style = (Style)Application.Current.Resources["PmvniJanelaLinha"], Child = bloco });
        // Carrega quando a caixa existe na tela (o RichEditBox só aceita o documento depois de carregado). Até lá a caixa não é lida
        // (CampoNaJanela.Pronto): vazia, ela parecia uma edição que apagava o texto (auditoria 2026-12-07).
        editor.Caixa.Loaded += (_, _) =>
        {
            if (c.Pronto) return;
            editor.Carregar(digitado?.Rico ?? c.Carregado ?? carregado);
            c.Pronto = true;
            marcaPendente.Visibility = Lido(c) is not null ? Visibility.Visible : Visibility.Collapsed;
            AtualizarEstado();
        };
        editor.Mudou += () =>
        {
            if (!c.Pronto) return;
            marcaPendente.Visibility = Lido(c) is not null ? Visibility.Visible : Visibility.Collapsed;
            AtualizarEstado();
        };
        editor.Confirmar += () => Concluir(); // Ctrl+Enter no editor = Concluir
        return c;
    }

    CampoNaJanela CampoIntervencao(CampoGrupo campo, EdicaoDeCampo? digitado)
    {
        var (marcadas, outro) = GruposNaJanela.LerIntervencao(digitado?.Texto ?? campo.Valor);
        var painel = new StackPanel { Spacing = 4 };
        painel.Children.Add(new TextBlock { Text = campo.Rotulo, Style = (Style)Application.Current.Resources["PmvniJanelaRotulo"] });
        var opcoes = ConteudoDespacho.NomesDasIntervencoes
            .Select(n => new CheckBox { Content = n, IsChecked = marcadas.Contains(n, StringComparer.OrdinalIgnoreCase) }).ToList();
        foreach (var o in opcoes)
        {
            o.Click += (_, _) => AtualizarEstado();
            painel.Children.Add(o);
        }
        // Opção manual (2026-11-17, pedido do usuário): outro tipo de obra, digitado.
        var caixaOutro = new TextBox { Header = "Outro (digitar)", PlaceholderText = "Ex.: regularização de obra", Text = outro };
        AutomationProperties.SetName(caixaOutro, "Outro tipo de obra");
        caixaOutro.TextChanged += (_, _) => AtualizarEstado();
        painel.Children.Add(caixaOutro);
        painel.Children.Add(LinhaDeCampo.Orientacao("O editor não preenche o tipo de obra: ele vem do projeto aprovado."));
        GrupoCampos.Children.Add(new Border { Style = (Style)Application.Current.Resources["PmvniJanelaLinha"], Child = painel });
        return new CampoNaJanela { Campo = campo, Opcoes = opcoes, Outro = caixaOutro };
    }

    static string OrientacaoDoCampo(string chave) => chave switch
    {
        "cabecalho:protocolo" => "Número do protocolo como está no processo. Ex.: 12345/2026.",
        "cabecalho:requerente" => "Nome do requerente como está no processo.",
        "cabecalho:assunto" => "Assunto do processo, em maiúsculas como no modelo.",
        ConteudoDespacho.ChaveArea => "A área total a construir do projeto aprovado, em m². Ex.: 210,52.",
        _ when chave.EndsWith(":fundamento", StringComparison.Ordinal) => "Lei e artigo da exigência, entre parênteses no despacho. Ex.: LC 70/1990, art. 10.",
        _ when chave.EndsWith(":grupo", StringComparison.Ordinal) || chave.StartsWith("grupo:", StringComparison.Ordinal) =>
            "Título do grupo de exigências (em maiúsculas no despacho). Exigências com o mesmo grupo saem juntas.",
        "cabecalho:destinatario" => "A quem o despacho se dirige, como no modelo.",
        _ when ConteudoDespacho.IndiceDoTexto(chave) is not null => "Texto fixo do modelo do kit: o que você escrever aqui vai ao despacho no lugar dele.",
        _ => OrientacaoPadrao,
    };

    const string OrientacaoPadrao = "Enter ou ✓ aplica ao despacho; Esc volta ao texto aplicado.";

    /// <summary>O rodapé e a marca "Não validado" de cada caixa.</summary>
    void AtualizarEstado()
    {
        if (GrupoAberto == IdExigenciaNova) { MostrarEstado(0, null); return; }
        var n = 0;
        foreach (var c in camposNaJanela)
        {
            var pendente = Lido(c) is not null;
            if (pendente) n++;
            c.Linha?.DefinirPendente(pendente);
        }
        MostrarEstado(n, null);
    }

    void MostrarEstado(int pendentes, string? aviso)
    {
        GrupoEstado.Text = aviso ?? (GrupoAberto == IdExigenciaNova ? "Escreva o texto e clique em Adicionar ao despacho." : GruposNaJanela.Rodape(pendentes));
        var atencao = pendentes > 0 || aviso is not null;
        GrupoEstadoIcone.Glyph = atencao ? Glifos.Avisos : Glifos.Marca;
        GrupoEstadoIcone.Style = (Style)Application.Current.Resources[atencao ? "PmvniIconeAcaoAtencao" : "PmvniIconeAcaoSucesso"];
    }

    /// <summary>O foco na caixa do trecho clicado (ou na primeira), trazida à vista.</summary>
    void Focar(string? chave)
    {
        var c = camposNaJanela.FirstOrDefault(x => x.Campo.Chave == chave) ?? camposNaJanela.FirstOrDefault();
        if (c is null) return;
        Control? alvo = c.Linha?.Caixa ?? (Control?)c.Editor?.Caixa ?? c.Opcoes?.FirstOrDefault();
        if (alvo is null) return;
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            if (!camposNaJanela.Contains(c) || alvo.XamlRoot is null) return;
            alvo.Focus(FocusState.Programmatic);
            // O começo do campo cabe na janela sem rolar: a lista fica no topo (o cartão de cima à vista, inteiro); senão, rola até ele.
            var y = alvo.TransformToVisual(GrupoCampos).TransformPoint(default).Y;
            if (y + Math.Min(alvo.ActualHeight, 120) <= GrupoRolagem.ViewportHeight) GrupoRolagem.ChangeView(null, 0, null, true);
            else
            {
                // Rola até o começo do cartão do campo (nenhum cartão fica cortado no alto da lista).
                DependencyObject cartao = alvo;
                while (Microsoft.UI.Xaml.Media.VisualTreeHelper.GetParent(cartao) is { } pai && pai != GrupoCampos) cartao = pai;
                var topo = ((UIElement)cartao).TransformToVisual(GrupoCampos).TransformPoint(default).Y;
                GrupoRolagem.ChangeView(null, Math.Max(0, topo - GrupoCampos.Padding.Top), null, true);
            }
        });
    }
}
