using System.Globalization;
using System.Text.Json.Nodes;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Pmvni.Composicao.Kit;
using Pmvni.Composicao.Web;
using Pmvni.Revisao;
using Windows.Foundation;

namespace Pmvni.App;

/// <summary>O painel Propriedades do relatório (correções 2026-11-16): seções em cartões com cabeçalho — ESTADO (no PDF, situação,
/// justificativa, IA), ESQUADRIAS (só numa linha de ambiente: janelas e portas com largura × altura editáveis e a conta em tempo real),
/// CONTEÚDO (os textos, editáveis aqui mesmo) e HISTÓRICO. A parte fixa está em PaginaRelatorios.xaml; o que depende do item é montado
/// aqui com as peças de <see cref="CartoesDePainel"/>. O painel é atualizado depois de cada comando: quando a estrutura não mudou (o
/// mesmo item, os mesmos campos), os valores são trocados no lugar, sem recriar as caixas — quem está digitando em outra caixa não
/// perde o foco nem o texto.</summary>
public sealed partial class MainWindow
{
    /// <summary>Um campo de texto do cartão Conteúdo.</summary>
    sealed record CampoNoPainel(LinhaDeCampo Linha)
    {
        public TextBox Caixa => Linha.Caixa;
    }

    readonly Dictionary<string, CampoNoPainel> camposNoPainel = new(StringComparer.Ordinal);
    string assinaturaCampos = "";

    bool TemFoco(Control? c) => c is not null && Raiz.XamlRoot is not null && ReferenceEquals(FocusManager.GetFocusedElement(Raiz.XamlRoot), c);

    /// <summary>As edições digitadas na janela do grupo e ainda não validadas (28/11/2026): só o ✓ ou o Enter aplicam.</summary>
    readonly EdicoesPendentes pendentes = new();
    /// <summary>O grupo cujas caixas estão na janela (o id que <see cref="MontarCampos"/> recebeu), para as pendências.</summary>
    string? grupoNaJanela;
    /// <summary>A posição escolhida pelo usuário ao arrastar a janela (null = a padrão, junto à borda direita das folhas).</summary>
    Point? posicaoJanelaGrupo;

    internal bool JanelaGrupoAberta => R.JanelaGrupo.Visibility == Visibility.Visible;
    internal int PendenciasDaJanela => pendentes.Quantidade;

    /// <summary>A largura da lista de seções antes de o app a estreitar (null = não estreitou): volta quando a janela fica larga de novo.</summary>
    double? larguraNavegacaoAntes;

    /// <summary>Há um item ou uma linha de tabela (ambiente, área) selecionada nas folhas.</summary>
    bool HaSelecaoNasPropriedades => sessao?.Atual is not null && (ItemSelecionado is not null || LinhaSelecionada is not null);

    /// <summary>Auditoria de interface (2026-11-17): em janelas estreitas (notebook 1366 px) a lista de seções estreita (no máximo 30% da
    /// janela) e volta à largura de antes quando a janela fica larga. A janela do grupo continua dentro da área das folhas.</summary>
    void AjustarPropriedadesALargura()
    {
        var largura = Raiz.ActualWidth;
        if (largura <= 0) return;
        var estreita = largura < 1400;
        var teto = Math.Max(280, Math.Round(largura * 0.3));
        if (estreita && R.PainelNavegacao.Width > teto)
        {
            larguraNavegacaoAntes ??= R.PainelNavegacao.Width;
            R.PainelNavegacao.Width = teto;
        }
        else if (!estreita && larguraNavegacaoAntes is { } antes)
        {
            R.PainelNavegacao.Width = antes;
            larguraNavegacaoAntes = null;
        }
        if (JanelaGrupoAberta) PosicionarJanelaGrupo();
    }

    // ---------- a janela flutuante do grupo (28/11/2026, docs/esbocos-janela) ----------

    /// <summary>Mostra a janela para a seleção atual (item, linha de tabela, figura ou texto do modelo) e, se pedido, põe o foco numa caixa.</summary>
    internal void AbrirJanelaGrupo(string? campoEmFoco = null)
    {
        if (sessao?.Atual is null) return;
        R.JanelaGrupo.Visibility = Visibility.Visible;
        Faixa.Ligar(ComandosApp.ExibirPropriedades, true);
        AtualizarPropriedades();
        PosicionarJanelaGrupo();
        if (campoEmFoco is not null && camposNoPainel.TryGetValue(campoEmFoco, out var entrada))
            DispatcherQueue.TryEnqueue(() => entrada.Caixa.Focus(FocusState.Programmatic));
    }

    /// <summary>Fecha a janela. Com edições não validadas, pergunta antes (Validar tudo, Descartar ou Voltar); false = o usuário voltou.</summary>
    internal async Task<bool> FecharJanelaGrupoAsync()
    {
        if (!await ResolverPendenciasAsync()) return false;
        R.JanelaGrupo.Visibility = Visibility.Collapsed;
        Faixa.Ligar(ComandosApp.ExibirPropriedades, false);
        return true;
    }

    /// <summary>Antes de fechar ou trocar de grupo: sem pendências, segue; com elas, pergunta. Validar aplica cada uma pela rota de sempre.</summary>
    internal async Task<bool> ResolverPendenciasAsync()
    {
        if (pendentes.Quantidade == 0 || grupoNaJanela is not { } grupo) return true;
        var resposta = await Perguntas.Atual.PerguntarFechamentoAsync(pendentes.Quantidade);
        if (resposta == RespostaFechamento.Voltar) return false;
        if (resposta == RespostaFechamento.Validar && !PendenciasLegiveis()) return false;
        // A escolha de veredito entra depois dos valores (o recálculo do valor respeita o veredito manual já dado).
        var todas = pendentes.Todas().OrderBy(t => t.Campo == VereditoDaLinha.Campo).ToList();
        var descartadas = todas.Concat(pendentes.Ilegiveis().Select(c => (c, ""))).ToList();
        pendentes.Limpar();
        if (resposta == RespostaFechamento.Descartar) DescartarNasCaixas(descartadas);
        var recusada = false;
        if (resposta == RespostaFechamento.Validar)
            foreach (var (campo, texto) in todas)
            {
                var gravado = GravadoNaJanela(grupo, campo) ?? "";
                await TentarAsync(() => campo == VereditoDaLinha.Campo
                    ? NaFilaAsync(() => AplicarAsync(ComandoDoVereditoPendente(grupo, texto)))
                    : EditarTextoAsync(grupo, campo, texto));
                // Recusada pela conferência: a edição volta a ficar pendente e a janela fica neste grupo (nada se perde).
                if (ultimosErros.Count > 0) { pendentes.Digitado(campo, texto, GravadoNaJanela(grupo, campo) ?? gravado); recusada = true; }
            }
        AtualizarPropriedades();
        return !recusada;
    }

    /// <summary>"Validar tudo" com um número que não se lê numa caixa: nada é aplicado (o texto de antes não é o que a caixa mostra);
    /// a janela fica, com o aviso. False = há número ilegível.</summary>
    bool PendenciasLegiveis()
    {
        if (pendentes.Ilegiveis().Count == 0) return true;
        MostrarMensagem(InfoBarSeverity.Warning, "Número inválido na janela", "Corrija o número da caixa ou descarte a edição antes de continuar.");
        return false;
    }

    /// <summary>"Descartar": as caixas voltam ao texto gravado, inclusive a que está com o cursor (a remontagem não mexe nela).</summary>
    void DescartarNasCaixas(IEnumerable<(string Campo, string Texto)> descartadas)
    {
        foreach (var (campo, _) in descartadas)
            if (camposNoPainel.TryGetValue(campo, out var c))
            {
                c.Linha.TrocarTexto(c.Caixa.Tag as string ?? "");
                c.Linha.DefinirPendente(false);
            }
            else if (contasNoPainel.TryGetValue(campo, out var conta)) conta.Descartar();
        AtualizarRodapeDaJanela();
    }

    /// <summary>O grupo que um clique na folha abre, no formato do <see cref="grupoNaJanela"/>: o bloco do modelo (grupo-…, ou o texto
    /// avulso), a figura, ou o item/linha; null = área sem grupo.</summary>
    string? GrupoDoClique(string? refClicado, string? textoModelo)
    {
        if (textoModelo is not null && TextosDoRelatorio is { } t && t.TryGetValue(textoModelo, out var tm) && FiguraDoRef(refClicado) is null)
        {
            var g = GruposEspeciais.GrupoParaAbrir(t, tm.Grupo ?? textoModelo);
            return g.StartsWith("grupo-", StringComparison.Ordinal) ? "grupo/" + g : "modelo/" + g;
        }
        if (FiguraDoRef(refClicado) is { } fig) return fig;
        return refClicado;
    }

    /// <summary>O usuário escolheu "Voltar" na pergunta das edições não validadas feita por Salvar, Exportar ou Fechar: quem chamou para.</summary>
    internal bool VoltouNasPendencias { get; private set; }

    /// <summary>A caixa de um campo na janela (o roteiro digita nela).</summary>
    internal TextBox? CaixaDaJanela(string campo) => camposNoPainel.TryGetValue(campo, out var c) ? c.Caixa : null;

    /// <summary>A linha de conta (cálculo, no projeto, limite) da janela do índice (o roteiro usa).</summary>
    internal LinhaDeConta? ContaDaJanela(string campo) => contasNoPainel.GetValueOrDefault(campo);

    /// <summary>O texto gravado de um campo da janela (o que as pendências comparam): o da caixa, o do índice ou o do veredito.</summary>
    string? GravadoNaJanela(string grupo, string campo)
    {
        if (CaixaDaJanela(campo)?.Tag is string t) return t;
        if (sessao?.Revisao.Projeto is not { } p) return null;
        if (campo == VereditoDaLinha.Campo) return VereditoGravado(p, grupo);
        return contasNoPainel.ContainsKey(campo) ? TabelasRevisao.TextoEfetivo(p, grupo, campo) : null;
    }

    /// <summary>O ✓ de um campo da janela (o roteiro usa).</summary>
    internal Task ValidarNaJanelaAsync(string campo) =>
        camposNoPainel.TryGetValue(campo, out var c) ? c.Linha.ValidarAsync() : Task.CompletedTask;

    /// <summary>Salvar, Exportar e Fechar com edições não validadas na janela: pergunta (Validar tudo, Descartar, Voltar). Validar aplica
    /// cada uma já dentro da vez do comando (sem a fila). Uma edição recusada pela conferência volta a ficar pendente e vira a recusa que
    /// quem fecha o relatório pergunta antes de deixar para trás. Devolve se o projeto mudou e a primeira recusa.</summary>
    async Task<(bool Mudou, RecusaDeEdicao? Recusa)> AplicarPendenciasNaVezAsync(SessaoEdicao s)
    {
        VoltouNasPendencias = false;
        if (pendentes.Quantidade == 0 || grupoNaJanela is not { } grupo) return (false, null);
        var resposta = await Perguntas.Atual.PerguntarFechamentoAsync(pendentes.Quantidade);
        if (resposta == RespostaFechamento.Voltar || resposta == RespostaFechamento.Validar && !PendenciasLegiveis()) { VoltouNasPendencias = true; return (false, null); }
        var todas = pendentes.Todas().OrderBy(t => t.Campo == VereditoDaLinha.Campo).ToList();
        var descartadas = todas.Concat(pendentes.Ilegiveis().Select(c => (c, ""))).ToList();
        pendentes.Limpar();
        if (resposta == RespostaFechamento.Descartar) DescartarNasCaixas(descartadas);
        var mudou = false;
        RecusaDeEdicao? recusa = null;
        if (resposta == RespostaFechamento.Validar)
            foreach (var (campo, texto) in todas)
            {
                var c = campo == VereditoDaLinha.Campo ? ComandoDoVereditoPendente(grupo, texto) : ComandoDeEdicao(s.Revisao.Projeto, grupo, campo, texto);
                var erros = new List<string>();
                try
                {
                    var candidato = s.Revisao.Testar(c);
                    await Task.Run(() => s.Recompositor.Preparar(candidato));
                    mudou |= s.Revisao.Aplicar(c) is not null;
                    continue;
                }
                catch (ComandoRecusadoException e) { erros.Add(e.Message); }
                catch (RecomposicaoRecusadaException e) { erros.AddRange(e.Erros); }
                ultimosErros.AddRange(erros);
                pendentes.Digitado(campo, texto, GravadoNaJanela(grupo, campo) ?? "");
                recusa ??= new RecusaDeEdicao(grupo, campo, texto, string.Join(" ", erros.Distinct().Take(3)));
            }
        AtualizarPropriedades();
        return (mudou, recusa);
    }

    /// <summary>A janela fica junto à borda direita das folhas (ou onde o usuário a arrastou), sempre dentro da área das folhas.</summary>
    void PosicionarJanelaGrupo()
    {
        var area = R.AreaCentral;
        if (area.ActualWidth <= 0 || area.ActualHeight <= 0) return;
        const double margem = 16;
        R.JanelaGrupo.MaxHeight = Math.Max(240, area.ActualHeight - 2 * margem);
        var largura = Math.Max(320, Math.Min(560, area.ActualWidth - 2 * margem));
        if (R.JanelaGrupo.Width != largura) R.JanelaGrupo.Width = largura;
        var padrao = new Point(area.ActualWidth - largura - margem, margem);
        var p = posicaoJanelaGrupo ?? padrao;
        var x = Math.Clamp(p.X, 0, Math.Max(0, area.ActualWidth - largura));
        var y = Math.Clamp(p.Y, 0, Math.Max(0, area.ActualHeight - Math.Min(R.JanelaGrupo.ActualHeight, R.JanelaGrupo.MaxHeight)));
        Microsoft.UI.Xaml.Controls.Canvas.SetLeft(R.JanelaGrupo, x);
        Microsoft.UI.Xaml.Controls.Canvas.SetTop(R.JanelaGrupo, y);
    }

    /// <summary>Arrastar pelo cabeçalho move a janela (os botões do cabeçalho continuam clicáveis).</summary>
    void LigarArrasteDaJanelaGrupo()
    {
        Point? inicio = null;
        Point origem = default;
        var cabecalho = R.JanelaGrupoCabecalho;
        cabecalho.PointerPressed += (_, e) =>
        {
            if (e.OriginalSource is DependencyObject o && Ancestral<Button>(o) is not null) return;
            inicio = e.GetCurrentPoint(R.AreaCentral).Position;
            origem = new Point(Microsoft.UI.Xaml.Controls.Canvas.GetLeft(R.JanelaGrupo), Microsoft.UI.Xaml.Controls.Canvas.GetTop(R.JanelaGrupo));
            cabecalho.CapturePointer(e.Pointer);
        };
        cabecalho.PointerMoved += (_, e) =>
        {
            if (inicio is not { } i) return;
            var agora = e.GetCurrentPoint(R.AreaCentral).Position;
            posicaoJanelaGrupo = new Point(origem.X + agora.X - i.X, origem.Y + agora.Y - i.Y);
            PosicionarJanelaGrupo();
        };
        void Soltar(object _, PointerRoutedEventArgs e) { inicio = null; cabecalho.ReleasePointerCapture(e.Pointer); }
        cabecalho.PointerReleased += Soltar;
        cabecalho.PointerCaptureLost += (_, _) => inicio = null;
        R.AreaCentral.SizeChanged += (_, _) => { if (JanelaGrupoAberta) PosicionarJanelaGrupo(); };
        R.JanelaGrupo.SizeChanged += (_, _) => { if (JanelaGrupoAberta) PosicionarJanelaGrupo(); };
        R.JanelaGrupo.KeyDown += async (_, e) =>
        {
            if (e.Key != Windows.System.VirtualKey.Escape || e.Handled) return;
            e.Handled = true;
            await FecharJanelaGrupoAsync();
        };
    }

    static T? Ancestral<T>(DependencyObject o) where T : DependencyObject
    {
        for (var a = o; a is not null; a = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetParent(a))
            if (a is T t) return t;
        return null;
    }

    /// <summary>Propriedades do item ou da linha selecionada.</summary>
    void AtualizarPropriedades()
    {
        if (fechada) return;
        atualizandoPropriedades = true;
        valoresNaJanela = false;
        avisoDoRodape = null;
        try
        {
            var p = sessao?.Revisao.Projeto;
            var it = sessao?.Atual is null ? null : ItemSelecionado;
            R.PropTextosOcultos.Visibility = p is not null &&
                (TextosDoRelatorio?.Values.Any(t => !t.Visivel) == true || p.Figuras?.Any(f => !f.Incluida) == true ||
                    TextosRevisados.CamposOcultos(p).Count > 0)
                ? Visibility.Visible : Visibility.Collapsed;
            AjustarPropriedadesALargura(); // antes do retorno da linha de tabela: escolher um ambiente também reabre o painel
            if (textoModeloSelecionado is { } chave && TextosDoRelatorio?.GetValueOrDefault(chave) is { } texto)
            {
                MontarPropriedadesTextoDoModelo(chave, texto);
                return;
            }
            if (p is not null && FiguraParaPropriedades(p, figuraSelecionada) is { } figura)
            {
                MontarPropriedadesFigura(p, figura);
                return;
            }
            if (p is not null && sessao?.Atual is not null && LinhaSelecionada is { } linha)
            {
                MontarPropriedadesLinha(p, linha);
                return;
            }
            if (p is null || it is null)
            {
                // Nada selecionado: a janela fecha (as pendências do grupo anterior já foram resolvidas por quem trocou a seleção).
                itemNasPropriedades = grupoNaJanela = null;
                pendentes.Limpar();
                assinaturaCampos = assinaturaEsquadrias = "";
                camposNoPainel.Clear();
                R.PropCampos.Children.Clear();
                R.PropTitulo.Text = "";
                R.PropId.Text = "";
                R.JanelaGrupo.Visibility = Visibility.Collapsed;
                Faixa.Ligar(ComandosApp.ExibirPropriedades, false);
                return;
            }
            var editavel = Editavel;
            R.PropVazio.Visibility = Visibility.Collapsed;
            R.PropRolagem.Visibility = Visibility.Visible;
            // Cabeçalho da janela (docs/esbocos-janela/1-item.png): o tipo e o número em cima, o título do item embaixo.
            R.PropId.Text = p.NumeroAtual(it.Id) is { } n ? $"ITEM {n:00} · ANÁLISE" : it.Criado ? "ITEM NOVO · FORA DO RELATÓRIO" : $"ITEM EXCLUÍDO · ERA O {it.NumeroOriginal:00}";
            R.PropTitulo.Text = DadosEfetivos.TextoEfetivo(p, it, "titulo") is { Length: > 0 } t ? t : "(sem título)";
            // O código interno do item só na dica (auditoria de interface: "it_01M7…" à vista não dizia nada ao analista).
            ToolTipService.SetToolTip(R.PropTitulo, "Código interno: " + it.Id);
            R.PropNoPdf.IsOn = it.Incluido;
            R.PropNoPdf.IsEnabled = editavel;

            var efetiva = SituacaoEfetiva(it);
            R.JanelaGrupoFaixaSituacao.Visibility = Visibility.Visible;
            R.PropSituacao.Situacao = efetiva;
            R.PropSituacao.IsEnabled = editavel && it.Incluido;
            var original = it.Situacao.Original is JsonValue v && v.TryGetValue<string>(out var so) ? so : null;
            R.PropSituacaoOriginal.Text = it.Criado ? "item criado na revisão (sem original)"
                : "original: " + TextoSituacao(original) + (it.Situacao.Revisada is null ? " (sem revisão)" : " · revisada");

            // A justificativa que o usuário está digitando (com o foco na caixa) não é trocada pelo valor gravado do mesmo item.
            var digitando = itemNasPropriedades == it.Id && TemFoco(R.PropJustificativa);
            if (!digitando) R.PropJustificativa.Text = it.Situacao.Justificativa ?? "";
            R.PropJustificativa.IsEnabled = editavel && it.Incluido; // item excluído: a instrução da IA fica só para leitura
            R.PropJustificativaAviso.Visibility = Visibility.Collapsed; // a justificativa não é mais exigida (28/11/2026)
            // Correções 2026-11-16: o botão da IA existe em todo item incluído (antes só com a situação revisada); a justificativa é a
            // instrução. Quando ela (ou a situação) muda depois dos textos, o aviso pede o reajuste — nada dispara sozinho.
            R.PropAjustarTexto.Visibility = it.Incluido ? Visibility.Visible : Visibility.Collapsed;
            R.PropAjustarRotulo.Text = "Ajustar o item com a IA";
            R.JanelaGrupoIaDoGrupo.Visibility = Visibility.Visible;
            R.PropAjustarIcone.Glyph = Glifos.Ia;
            Dicas.SetDescricao(R.PropAjustarTexto, "A IA reajusta o item inteiro (verificação, providência, base legal, referência e, se a justificativa pedir, a situação), com o texto curto como o original. Um Desfazer volta tudo.");
            R.PropAjustarTexto.IsEnabled = editavel && it.Incluido && !ajustandoComIa;
            R.PropAjustarAviso.Text = "A justificativa mudou: reajuste o item (o botão abaixo) ou edite os textos.";
            R.PropAjustarAviso.Visibility = it.Incluido && ReajustePendente(p, it.Id, it.Situacao.Justificativa) ? Visibility.Visible : Visibility.Collapsed;
            itemNasPropriedades = it.Id;

            R.PropEsquadrias.Visibility = Visibility.Collapsed;
            assinaturaEsquadrias = "";
            var id = it.Id;
            MontarCampos(id, Campos.Editaveis.Select((c, k) => (c, NomesCampos[k])).ToList(), editavel && it.Incluido,
                efetivo: c => DadosEfetivos.TextoEfetivo(p, it, c) ?? "",
                original: c => !it.Campos.TryGetValue(c, out var ct) || ct.Ausente ? (it.Criado ? "(item criado na revisão)" : "(ausente no original)")
                    : ct.Original is JsonValue ov && ov.TryGetValue<string>(out var os) ? Citacoes.Imprimir(os, x => p.NumeroAtual(x), x => p.Item(x)?.NumeroOriginal)
                    : "(sem texto)",
                alterado: c => !it.Criado && it.Campos.TryGetValue(c, out var ct) && ct.Revisado is not null,
                dicaRestaurar: "Volta este campo ao texto original recebido da IA.");
            R.PropRestaurarOriginal.IsEnabled = editavel && !it.Criado && TemRevisao(it);
            AtualizarDicasDasAcoesDePropriedades(it.Criado ? "Este item foi criado na revisão." : null);
            MontarHistoricoDoPainel(p, it.Id);
        }
        finally
        {
            if (!valoresNaJanela) LimparValores();
            atualizandoPropriedades = false;
        }
    }

    /// <summary>Propriedades de uma linha de tabela: rótulo e nome, situação (original e revisada), justificativa, IA, as esquadrias (num
    /// ambiente), cada texto da linha e o histórico dela. "No PDF" fica marcado e desligado: a linha não se exclui.</summary>
    void MontarPropriedadesLinha(Projeto p, string linha)
    {
        var editavel = Editavel;
        R.PropVazio.Visibility = Visibility.Collapsed;
        R.PropRolagem.Visibility = Visibility.Visible;
        R.PropId.Text = TabelasRevisao.Rotulo(linha).ToUpper(Formatos.Cultura);
        R.PropTitulo.Text = TabelasRevisao.TextoEfetivo(p, linha, "nome") is { Length: > 0 } nome ? nome : TabelasRevisao.Rotulo(linha);
        R.PropNoPdf.IsOn = TextosRevisados.CampoVisivel(p, linha, "");
        R.PropNoPdf.IsEnabled = editavel &&
            TabelasRevisao.TentarLer(linha, out var bloco, out _) && bloco is TabelasRevisao.Ambientes or TabelasRevisao.Indices or TabelasRevisao.Chamadas;

        var efetiva = TabelasRevisao.SituacaoDeItem(TabelasRevisao.SituacaoEfetiva(p, linha));
        R.JanelaGrupoFaixaSituacao.Visibility = efetiva is null ? Visibility.Collapsed : Visibility.Visible;
        R.PropSituacao.Situacao = efetiva;
        R.PropSituacao.IsEnabled = editavel;
        p.Linhas.TryGetValue(linha, out var rev);
        R.PropSituacaoOriginal.Text = "original: " + TextoSituacao(TabelasRevisao.SituacaoDeItem(TabelasRevisao.SituacaoOriginal(p, linha)) ?? TabelasRevisao.SituacaoOriginal(p, linha))
                                      + (rev?.Situacao is null ? " (sem revisão)" : " · revisada");

        var digitando = itemNasPropriedades == linha && TemFoco(R.PropJustificativa);
        if (!digitando) R.PropJustificativa.Text = rev?.Justificativa ?? "";
        R.PropJustificativa.IsEnabled = editavel;
        R.PropJustificativaAviso.Visibility = Visibility.Collapsed;
        R.PropAjustarTexto.Visibility = Visibility.Visible;
        R.PropAjustarTexto.IsEnabled = editavel && !ajustandoComIa;
        var pendente = ReajustePendente(p, linha, rev?.Justificativa);
        R.PropAjustarRotulo.Text = "Rever com a IA";
        R.JanelaGrupoIaDoGrupo.Visibility = Visibility.Visible;
        R.PropAjustarIcone.Glyph = Glifos.Ia;
        Dicas.SetDescricao(R.PropAjustarTexto, "A IA revê a tabela a partir desta linha e considera a justificativa que você escreveu. Você pode desfazer a revisão.");
        R.PropAjustarAviso.Text = "A justificativa mudou. Você pode rever a linha com a IA ou editar os textos.";
        R.PropAjustarAviso.Visibility = pendente ? Visibility.Visible : Visibility.Collapsed;
        itemNasPropriedades = linha;

        // Num ambiente, as esquadrias (vãos) e a conta delas ficam no cartão próprio; o Conteúdo fica com os outros textos.
        var ambiente = MontarEsquadrias(p, linha, editavel);
        var caminhos = TabelasRevisao.Caminhos(TabelasRevisao.Original(p, linha)!)
            .Where(c => !ambiente || !(c.StartsWith("vaos/", StringComparison.Ordinal) || c.StartsWith("resultado/", StringComparison.Ordinal)))
            .Select(c => (c, TabelasRevisao.NomeDoCampo(c))).ToList();
        // Num índice (docs/esbocos-janela/2-indice.png): a seção Valores com as contas (caixas de número e menus); um valor sem conta
        // legível fica na mesma seção como caixa de texto. O resto (nome, descrição, texto da situação) vai para Textos.
        Func<string, Panel?>? vagaDe = null;
        if (TabelasRevisao.TentarLer(linha, out var blocoDaLinha, out _) && blocoDaLinha == TabelasRevisao.Indices)
        {
            var contas = MontarValores(p, linha, caminhos.Select(c => c.Item1).ToList(), editavel, rev);
            caminhos = caminhos.Where(c => !contas.Contains(c.Item1)).ToList();
            vagaDe = c => vagasDosValores.GetValueOrDefault(c);
        }
        MontarCampos(linha, caminhos, editavel,
            efetivo: c => TabelasRevisao.TextoEfetivo(p, linha, c) ?? "",
            original: c => TabelasRevisao.TextoOriginal(p, linha, c) ?? "",
            alterado: c => rev?.Campos.ContainsKey(c) == true,
            dicaRestaurar: "Volta este texto ao original recebido da IA.", vagaDe: vagaDe);
        R.PropRestaurarOriginal.IsEnabled = editavel && rev?.Revisada == true;
        AtualizarDicasDasAcoesDePropriedades();
        MontarHistoricoDoPainel(p, linha);
    }

    void AtualizarDicasDasAcoesDePropriedades(string? motivoOriginal = null)
    {
        void Atualizar(Button botao, string nome, string descricao, string? motivo)
        {
            var dica = DicasComandos.Livre(nome, descricao, motivo: botao.IsEnabled ? null : motivo);
            if (Dicas.De(botao) != dica) Dicas.Aplicar(botao, dica);
        }

        var bloqueio = Editavel ? null : MotivoRevisaoIndisponivel();
        var motivoIa = ajustandoComIa ? "Já há uma consulta à IA em andamento." : bloqueio;
        Atualizar(R.PropAjustarTexto, R.PropAjustarRotulo.Text, Dicas.GetDescricao(R.PropAjustarTexto), motivoIa);
        Atualizar(R.PropAjustarCancelar, "Cancelar", Dicas.GetDescricao(R.PropAjustarCancelar),
            "O cancelamento já foi solicitado.");
        if (!ajustandoComIa)
            Atualizar(R.PropRestaurarOriginal, "Restaurar original", Dicas.GetDescricao(R.PropRestaurarOriginal),
                bloqueio ?? motivoOriginal ?? "Não há alterações para restaurar.");
    }

    void MontarHistoricoDoPainel(Projeto p, string id)
    {
        R.PropHistorico.Children.Clear();
        var registros = sessao!.Revisao.HistoricoCompleto.Where(r => r.Item == id).Reverse().ToList();
        if (registros.Count == 0) R.PropHistorico.Children.Add(CartoesDePainel.Apoio("Sem alterações."));
        foreach (var r in registros)
        {
            var linha = new Grid { ColumnSpacing = 8 };
            linha.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            linha.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var hora = CartoesDePainel.Apoio(Hora(r.DataUtc));
            hora.Margin = new Thickness(0, 2, 0, 0);
            linha.Children.Add(hora);
            var texto = new TextBlock { Text = DescricaoHistorico.Texto(r, p), TextWrapping = TextWrapping.Wrap };
            Grid.SetColumn(texto, 1);
            linha.Children.Add(texto);
            R.PropHistorico.Children.Add(linha);
        }
    }

    // ---------- as caixas da janela do grupo ----------

    /// <summary>As caixas do grupo (<see cref="LinhaDeCampo"/>): marca "aparece no relatório" à esquerda, rótulo, caixa, orientação e, à
    /// direita, ✓ e IA. Digitar não aplica: fica em <see cref="pendentes"/> até o ✓ ou o Enter, que passam pela rota da edição de sempre
    /// (<see cref="EditarTextoAsync"/>, com o recálculo e o Desfazer). Com Original ⇄ ligado, o texto original aparece embaixo.</summary>
    void MontarCampos(string id, IReadOnlyList<(string Campo, string Nome)> campos, bool editavel, Func<string, string> efetivo, Func<string, string> original,
        Func<string, bool> alterado, string dicaRestaurar, Func<string, Task>? restaurarCampo = null, Func<string, string>? orientacao = null,
        Func<string, Panel?>? vagaDe = null)
    {
        // Outro grupo na janela: as pendências do anterior já foram resolvidas por quem trocou a seleção (ResolverPendenciasAsync).
        if (grupoNaJanela != id)
        {
            pendentes.Limpar();
            grupoNaJanela = id;
        }
        var ehGrupo = id.StartsWith("grupo/", StringComparison.Ordinal);
        var assinatura = id + "|" + editavel + "|" + string.Join(",", campos.Select(c => c.Campo));
        if (assinatura != assinaturaCampos)
        {
            assinaturaCampos = assinatura;
            camposNoPainel.Clear();
            R.PropCampos.Children.Clear();
            // Os campos com vaga própria (os valores de um índice sem conta legível) vão para ela, não para a lista dos textos.
            if (vagaDe is not null)
                foreach (var (campo, _) in campos)
                    vagaDe(campo)?.Children.Clear();
            var gruposDeMarcacao = new Dictionary<string, StackPanel>();
            foreach (var (campo, nome) in campos)
            {
                Panel destino = vagaDe?.Invoke(campo) ?? R.PropCampos;
                var rotulo = nome;
                var chaveNota = campo.StartsWith("marcacao/", StringComparison.Ordinal) ? campo[..campo.LastIndexOf('/')] : null;
                if (chaveNota is not null)
                {
                    // As notas de uma figura: um cartão por nota (título e texto), com a inclusão da nota inteira no topo.
                    var titulo = nome.Split(" · ")[0];
                    rotulo = campo.EndsWith("/elemento", StringComparison.Ordinal) ? "Título da nota" : "Texto da nota";
                    if (!gruposDeMarcacao.TryGetValue(chaveNota, out var corpo))
                    {
                        var cartao = CartoesDePainel.Cartao(titulo, Glifos.Figuras, out corpo);
                        gruposDeMarcacao.Add(chaveNota, corpo);
                        R.PropCampos.Children.Add(cartao);
                        if (editavel)
                        {
                            var gravada = sessao?.Revisao.Projeto is { } proj && FiguraParaPropriedades(proj, id)?.Buscar(chaveNota[9..])?.Gravada == true;
                            corpo.Children.Add(ControleVisibilidade(id, chaveNota, titulo, gravada ? "Incluir legenda (marca gravada na imagem)" : "Incluir no relatório"));
                        }
                    }
                    destino = corpo;
                }
                // A marca "aparece no relatório" da esquerda: nos textos de um bloco do modelo, nos itens, linhas e figuras (não nas notas,
                // que têm a inclusão no cartão, nem no texto avulso do modelo, que usa a chave da faixa).
                var podeOcultar = ehGrupo ? TextosDoRelatorio?.ContainsKey(campo) == true
                    : chaveNota is null && !id.StartsWith("modelo/", StringComparison.Ordinal);
                var linha = new LinhaDeCampo(campo, rotulo, orientacao?.Invoke(campo) ?? OrientacaoDosCampos.Para(campo, id), editavel, podeOcultar);
                ToolTipService.SetToolTip(linha.Restaurar, dicaRestaurar);
                linha.AoDigitar += (c, texto) =>
                {
                    pendentes.Digitado(c, texto, linha.Caixa.Tag as string ?? "");
                    linha.DefinirPendente(pendentes.Pendente(c));
                    AtualizarRodapeDaJanela();
                };
                linha.AoValidar += (c, texto) => ValidarCampoDaJanelaAsync(id, c, texto, linha);
                linha.AoPedirIa += (c, pedido) => PedirIaParaCampoAsync(rotulo, c, pedido, linha);
                linha.AoRestaurar += c =>
                {
                    pendentes.Validado(c);
                    linha.TrocarTexto(linha.Caixa.Tag as string ?? "");
                    return TentarAsync(() => restaurarCampo?.Invoke(c) ?? AplicarAsync(new RestaurarCampo(id, c)));
                };
                linha.AoMudarVisibilidade += (c, visivel) => TentarAsync(() =>
                    ehGrupo && TextosDoRelatorio?.GetValueOrDefault(c) is { } membro
                        ? AplicarAsync(new DefinirTextoDoModelo(c, membro.Atual == membro.Original ? null : membro.Atual, visivel))
                        : AplicarAsync(new DefinirVisibilidadeDoCampo(id, c, visivel)));
                camposNoPainel[campo] = new CampoNoPainel(linha);
                destino.Children.Add(linha);
            }
        }
        // Os valores, no lugar: a caixa em que o usuário está digitando (ou com edição pendente) fica como está.
        var projeto = sessao?.Revisao.Projeto;
        foreach (var (campo, _) in campos)
        {
            var linha = camposNoPainel[campo].Linha;
            // Uma pendência cujo texto já é o gravado (o ✓ aplicou, ou o evento de digitação chegou depois) deixa de ser pendência.
            if (pendentes.Texto(campo) is { } emEspera) pendentes.Digitado(campo, emEspera, efetivo(campo));
            bool? visivel = ehGrupo ? TextosDoRelatorio?.GetValueOrDefault(campo)?.Visivel
                : projeto is null ? null : TextosRevisados.CampoVisivel(projeto, id, campo);
            linha.Mostrar(efetivo(campo), alterado(campo), visivel, pendentes.Pendente(campo));
            // Caixa recém-criada (a janela foi remontada) com edição pendente: o texto digitado volta para ela.
            if (pendentes.Texto(campo) is { } pendente && linha.Caixa.Text != pendente && !TemFoco(linha.Caixa)) linha.TrocarTexto(pendente);
            linha.Restaurar.IsEnabled = editavel;
            linha.MostrarOriginal(mostrarOriginal ? original(campo) : null);
        }
        AtualizarRodapeDaJanela();
    }

    /// <summary>O rodapé da janela: quantas edições esperam o ✓.</summary>
    void AtualizarRodapeDaJanela()
    {
        var n = pendentes.Quantidade;
        // Sem pendências, um veredito mudado à mão fica dito no rodapé ("Divergência aceita manualmente").
        var aviso = n == 0 ? avisoDoRodape : null;
        R.JanelaGrupoEstado.Text = aviso ?? OrientacaoDosCampos.RotuloDoRodape(n);
        R.JanelaGrupoEstadoIcone.Glyph = n > 0 || aviso is not null ? Glifos.Avisos : Glifos.Marca;
        R.JanelaGrupoEstadoIcone.Style = (Style)Application.Current.Resources[n > 0 || aviso is not null ? "PmvniIconeAcaoAtencao" : "PmvniIconeAcaoSucesso"];
    }

    /// <summary>✓ (ou Enter) numa caixa: aplica pela rota da edição de sempre (recálculo, conferência, Desfazer). Recusado, a edição
    /// continua pendente na caixa.</summary>
    async Task ValidarCampoDaJanelaAsync(string id, string campo, string texto, LinhaDeCampo linha)
    {
        if (atualizandoPropriedades || !Editavel) return;
        var gravado = linha.Caixa.Tag as string ?? "";
        // A pendência fica até a edição entrar: recusada, o texto digitado continua na caixa, marcado como não validado.
        pendentes.Digitado(campo, texto, gravado);
        if (TextoEditado.Normalizar(texto) != TextoEditado.Normalizar(gravado))
        {
            await TentarAsync(() => EditarTextoAsync(id, campo, texto));
            if (ultimosErros.Count == 0) pendentes.Validado(campo);
        }
        else pendentes.Validado(campo);
        linha.DefinirPendente(pendentes.Pendente(campo));
        AtualizarRodapeDaJanela();
    }

    /// <summary>"Melhorar" no pedido à IA de uma caixa: a resposta vai para a caixa como edição pendente (o usuário confere e valida).</summary>
    async Task PedirIaParaCampoAsync(string nome, string campo, string pedido, LinhaDeCampo linha)
    {
        var antes = linha.Caixa.Text;
        var grupo = grupoNaJanela;
        if (await PedirTextoDaIaAsync(nome, pedido, antes) is not { } novo || linha.Caixa.Text != antes) return;
        // A janela pode ter mudado de grupo durante a consulta: a resposta não vai para outro item.
        if (grupoNaJanela != grupo || !camposNoPainel.TryGetValue(campo, out var atual) || !ReferenceEquals(atual.Linha, linha)) return;
        linha.TrocarTexto(novo);
        pendentes.Digitado(campo, novo, linha.Caixa.Tag as string ?? "");
        linha.DefinirPendente(pendentes.Pendente(campo));
        linha.FecharPedidoIa();
        AtualizarRodapeDaJanela();
        linha.Caixa.Focus(FocusState.Programmatic);
    }

    // ---------- VALORES: as contas de uma linha de índice (docs/esbocos-janela/2-indice.png) ----------

    static readonly string[] CamposDeConta = ["calculo", "projeto", "limite"];

    /// <summary>As linhas de conta da janela (cálculo, no projeto, limite) e a vaga de cada valor na seção Valores (uma linha de conta,
    /// ou a caixa de texto de sempre quando a conta não se lê).</summary>
    readonly Dictionary<string, LinhaDeConta> contasNoPainel = new(StringComparer.Ordinal);
    readonly Dictionary<string, StackPanel> vagasDosValores = new(StringComparer.Ordinal);
    string assinaturaValores = "";
    /// <summary>A seção Valores foi montada nesta atualização (senão some, junto com a faixa "pelo cálculo").</summary>
    bool valoresNaJanela;
    /// <summary>O que o rodapé diz sem pendências quando o veredito foi mudado à mão.</summary>
    string? avisoDoRodape;

    static string RotuloDaConta(string campo) => campo switch { "calculo" => "Cálculo", "projeto" => "No projeto", _ => "Limite da zona" };

    static bool ContaLegivel(string campo, string? texto) => campo switch
    {
        "calculo" => ContaEditavel.De(texto) is not null,
        "projeto" => RecalculoLinha.LerMedida(texto) is not null && VereditoDaLinha.TrocarValor(texto, 0m, 0) is not null,
        _ => LimiteEditavel.De(texto) is not null,
    };

    /// <summary>O veredito gravado da linha como texto de pendência ("" no automático).</summary>
    static string VereditoGravado(Projeto p, string linha) =>
        p.Linhas.TryGetValue(linha, out var r) && r.VereditoManual is { } v ? VereditoDaLinha.Pendente(v, r.MotivoManual) : "";

    static Comando ComandoDoVereditoPendente(string linha, string texto) =>
        VereditoDaLinha.LerPendente(texto) is var (v, motivo) ? new DefinirVeredito(linha, v, motivo) : new DefinirVeredito(linha, Veredito.Automatico, null);

    /// <summary>Monta (ou atualiza no lugar) a seção Valores de um índice; devolve os campos que viraram linha de conta (os outros
    /// valores ficam com a caixa de texto, na vaga deles).</summary>
    HashSet<string> MontarValores(Projeto p, string linha, IReadOnlyCollection<string> caminhos, bool editavel, LinhaRevisao? rev)
    {
        valoresNaJanela = true;
        // Outro grupo na janela: as pendências do anterior já foram resolvidas por quem trocou a seleção (como em MontarCampos).
        if (grupoNaJanela != linha)
        {
            pendentes.Limpar();
            grupoNaJanela = linha;
        }
        var presentes = CamposDeConta.Where(caminhos.Contains).ToList();
        var legiveis = presentes.Where(c => ContaLegivel(c, TabelasRevisao.TextoEfetivo(p, linha, c))).ToHashSet();
        var assinatura = linha + "|" + editavel + "|" + string.Join(",", presentes) + "|" + string.Join(",", legiveis);
        if (assinatura != assinaturaValores)
        {
            assinaturaValores = assinatura;
            assinaturaCampos = "";   // as caixas de texto dos valores sem conta vão para as vagas novas
            contasNoPainel.Clear();
            vagasDosValores.Clear();
            R.PropValoresCorpo.Children.Clear();
            foreach (var campo in presentes)
            {
                var vaga = new StackPanel();
                vagasDosValores[campo] = vaga;
                R.PropValoresCorpo.Children.Add(vaga);
                if (!legiveis.Contains(campo)) continue;
                var tipo = campo switch { "calculo" => LinhaDeConta.Tipo.Calculo, "projeto" => LinhaDeConta.Tipo.Projeto, _ => LinhaDeConta.Tipo.Limite };
                var conta = new LinhaDeConta(campo, tipo, RotuloDaConta(campo), OrientacaoDosCampos.DaConta(campo), editavel, podeOcultar: true);
                ToolTipService.SetToolTip(conta.Restaurar, "Volta este valor ao original recebido da IA.");
                conta.AoDigitar += (c, texto) =>
                {
                    if (sessao?.Revisao.Projeto is not { } pj) return;
                    pendentes.Digitado(c, texto, TabelasRevisao.TextoEfetivo(pj, linha, c) ?? "");
                    AtualizarVereditosDaJanela(pj, linha);
                    AtualizarRodapeDaJanela();
                };
                conta.AoFicarIlegivel += c =>
                {
                    if (sessao?.Revisao.Projeto is not { } pj) return;
                    pendentes.Ilegivel(c);
                    AtualizarVereditosDaJanela(pj, linha);
                    AtualizarRodapeDaJanela();
                };
                conta.AoValidar += c => ValidarContaDaJanelaAsync(linha, c);
                conta.AoEscolherVeredito += v => EscolherVereditoNaJanelaAsync(linha, v);
                conta.AoDigitarMotivo += motivo =>
                {
                    if (sessao?.Revisao.Projeto is not { } pj) return;
                    pj.Linhas.TryGetValue(linha, out var r);
                    var escolhido = VereditoDaLinha.LerPendente(pendentes.Texto(VereditoDaLinha.Campo))?.Veredito ?? r?.VereditoManual;
                    if (escolhido is not { } v || v == Veredito.Automatico) return;
                    pendentes.Digitado(VereditoDaLinha.Campo, VereditoDaLinha.Pendente(v, motivo), VereditoGravado(pj, linha));
                    AtualizarVereditosDaJanela(pj, linha);
                    AtualizarRodapeDaJanela();
                };
                conta.AoRestaurar += c =>
                {
                    pendentes.Validado(c);
                    return TentarAsync(() => AplicarAsync(new RestaurarCampo(linha, c)));
                };
                conta.AoMudarVisibilidade += (c, visivel) => TentarAsync(() => AplicarAsync(new DefinirVisibilidadeDoCampo(linha, c, visivel)));
                contasNoPainel[campo] = conta;
                vaga.Children.Add(conta);
            }
        }
        foreach (var (campo, conta) in contasNoPainel)
        {
            var gravado = TabelasRevisao.TextoEfetivo(p, linha, campo) ?? "";
            if (pendentes.Texto(campo) is { } emEspera) pendentes.Digitado(campo, emEspera, gravado);
            conta.Mostrar(gravado, rev?.Campos.ContainsKey(campo) == true, TextosRevisados.CampoVisivel(p, linha, campo),
                pendentes.Pendente(campo), pendentes.Texto(campo));
            conta.Restaurar.IsEnabled = editavel;
        }
        if (pendentes.Texto(VereditoDaLinha.Campo) is { } escolha) pendentes.Digitado(VereditoDaLinha.Campo, escolha, VereditoGravado(p, linha));
        AtualizarVereditosDaJanela(p, linha);

        R.PropValores.Visibility = Visibility.Visible;
        R.PropTextosTitulo.Visibility = Visibility.Visible;
        var peloCalculo = VereditoDaLinha.PeloCalculo(TabelasRevisao.TextoEfetivo(p, linha, "calculo"), TabelasRevisao.TextoEfetivo(p, linha, "projeto"),
            TabelasRevisao.TextoEfetivo(p, linha, "limite"));
        R.PropPeloCalculoTexto.Text = peloCalculo ?? "";
        R.PropPeloCalculo.Visibility = peloCalculo is null ? Visibility.Collapsed : Visibility.Visible;
        R.PropSituacaoOriginal.Visibility = peloCalculo is null ? Visibility.Visible : Visibility.Collapsed;
        avisoDoRodape = VereditoDaLinha.Rodape(rev?.VereditoManual);
        return legiveis;
    }

    /// <summary>Os chips de veredito, a caixa do motivo e as marcas de pendência das linhas de conta, com os valores ainda não validados
    /// (o chip acompanha o que está nas caixas). O veredito manual e o motivo ficam na linha que decide: "No projeto" quando ele difere
    /// da conta, senão o limite.</summary>
    void AtualizarVereditosDaJanela(Projeto p, string linha)
    {
        string? Valor(string c) => pendentes.Texto(c) ?? TabelasRevisao.TextoEfetivo(p, linha, c);
        p.Linhas.TryGetValue(linha, out var rev);
        var escolha = VereditoDaLinha.LerPendente(pendentes.Texto(VereditoDaLinha.Campo));
        var veredito = escolha?.Veredito ?? rev?.VereditoManual;
        var motivo = escolha?.Motivo ?? rev?.MotivoManual ?? "";
        var (calculo, projeto, limite) = (Valor("calculo"), Valor("projeto"), Valor("limite"));
        var temProjeto = contasNoPainel.ContainsKey("projeto");
        var temLimite = contasNoPainel.ContainsKey("limite");
        var decide = temProjeto && (VereditoDaLinha.Difere(calculo, projeto) || !temLimite) ? "projeto" : temLimite ? "limite" : null;
        var manual = veredito is { } v && v != Veredito.Automatico;
        var vereditoPendente = pendentes.Pendente(VereditoDaLinha.Campo);
        foreach (var (campo, conta) in contasNoPainel)
        {
            var aqui = campo == decide;
            if (campo == "projeto") conta.MostrarVeredito(VereditoDaLinha.DoProjeto(calculo, projeto, aqui ? veredito : null), veredito ?? Veredito.Automatico, aqui && manual, motivo);
            else if (campo == "limite") conta.MostrarVeredito(VereditoDaLinha.DoLimite(calculo, projeto, limite, aqui ? veredito : null), veredito ?? Veredito.Automatico, aqui && manual, motivo);
            conta.DefinirPendente(pendentes.Pendente(campo) || aqui && vereditoPendente);
        }
    }

    /// <summary>A seção Valores sai (outro tipo de grupo na janela): a faixa e o rodapé voltam ao padrão.</summary>
    void LimparValores()
    {
        avisoDoRodape = null;
        if (assinaturaValores.Length == 0 && R.PropValores.Visibility == Visibility.Collapsed) return;
        assinaturaValores = "";
        contasNoPainel.Clear();
        vagasDosValores.Clear();
        R.PropValoresCorpo.Children.Clear();
        R.PropValores.Visibility = Visibility.Collapsed;
        R.PropTextosTitulo.Visibility = Visibility.Collapsed;
        R.PropPeloCalculo.Visibility = Visibility.Collapsed;
        R.PropSituacaoOriginal.Visibility = Visibility.Visible;
    }

    /// <summary>✓ (ou Enter) numa linha de conta: o texto reescrito do campo entra pela rota da edição de sempre (o motor refaz o
    /// resultado, o "No projeto", a situação e os diagramas); no "No projeto" e no limite, a escolha de veredito pendente entra em seguida
    /// (<see cref="DefinirVeredito"/>, que exige o motivo). Recusado, continua pendente.</summary>
    async Task ValidarContaDaJanelaAsync(string linha, string campo)
    {
        // Número ilegível na linha: o ✓ fica desligado; nada velho é aplicado no lugar do que a caixa mostra.
        if (atualizandoPropriedades || !Editavel || pendentes.EhIlegivel(campo)) return;
        if (pendentes.Texto(campo) is { } texto)
        {
            await TentarAsync(() => EditarTextoAsync(linha, campo, texto));
            if (ultimosErros.Count > 0) { AtualizarPropriedades(); return; }
            pendentes.Validado(campo);
        }
        if (campo != "calculo" && pendentes.Texto(VereditoDaLinha.Campo) is { } escolha)
        {
            await TentarAsync(() => NaFilaAsync(() => AplicarAsync(ComandoDoVereditoPendente(linha, escolha))));
            if (ultimosErros.Count == 0) pendentes.Validado(VereditoDaLinha.Campo);
        }
        AtualizarPropriedades();
    }

    /// <summary>Uma escolha no menu do chip: "Automático" vale na hora (volta ao cálculo); as outras ficam pendentes até o ✓, com o motivo
    /// na caixa logo abaixo do chip.</summary>
    async Task EscolherVereditoNaJanelaAsync(string linha, Veredito v)
    {
        if (atualizandoPropriedades || !Editavel || sessao?.Revisao.Projeto is not { } p) return;
        p.Linhas.TryGetValue(linha, out var rev);
        if (v == Veredito.Automatico)
        {
            pendentes.Validado(VereditoDaLinha.Campo);
            if (rev?.VereditoManual is not null) await TentarAsync(() => NaFilaAsync(() => AplicarAsync(new DefinirVeredito(linha, Veredito.Automatico, null))));
            AtualizarPropriedades();
            return;
        }
        var motivo = VereditoDaLinha.LerPendente(pendentes.Texto(VereditoDaLinha.Campo))?.Motivo ?? rev?.MotivoManual ?? "";
        pendentes.Digitado(VereditoDaLinha.Campo, VereditoDaLinha.Pendente(v, motivo), VereditoGravado(p, linha));
        AtualizarVereditosDaJanela(p, linha);
        AtualizarRodapeDaJanela();
        if (contasNoPainel.Values.FirstOrDefault(c => c.Motivo?.Visibility == Visibility.Visible)?.Motivo is { } caixa)
            DispatcherQueue.TryEnqueue(() => caixa.Focus(FocusState.Programmatic));
    }

    // ---------- ESQUADRIAS: janelas e portas do ambiente, com a conta em tempo real ----------

    /// <summary>Uma esquadria no painel: as caixas do código, do tipo, da largura e da altura (as duas últimas só com medidas legíveis) e
    /// o texto da área.</summary>
    sealed class EsquadriaNoPainel
    {
        public int Indice;
        public TextBox Codigo = null!, Tipo = null!;
        public TextBox? Largura, Altura, Medidas;
        public TextBlock Area = null!;
        public TextBlock Nota = null!;            // o texto do alerta (embaixo das medidas)
        public FrameworkElement NotaBloco = null!; // o alerta inteiro (ícone + texto): aparece só quando há o que avisar
    }

    readonly List<EsquadriaNoPainel> esquadriasNoPainel = [];
    string assinaturaEsquadrias = "";
    string? ambienteDasEsquadrias, caminhoDoMinimo;
    TextBlock? esqTotal, esqConta, esqMinimo, esqResultado, esqAviso;
    TextBox? esqPiso, esqDivisor;

    static string Num(decimal v) => Esquadrias.TextoDoNumero(v);

    /// <summary>Monta (ou atualiza no lugar) o cartão Esquadrias da linha; false se a linha não é um ambiente.</summary>
    bool MontarEsquadrias(Projeto p, string linha, bool editavel)
    {
        if (Esquadrias.Calcular(p, linha) is not { } conta)
        {
            R.PropEsquadrias.Visibility = Visibility.Collapsed;
            assinaturaEsquadrias = "";
            ambienteDasEsquadrias = null;
            return false;
        }
        R.PropEsquadrias.Visibility = Visibility.Visible;
        ambienteDasEsquadrias = linha;
        caminhoDoMinimo = Esquadrias.CaminhoDaContaDoMinimo(p, linha);
        var ultimo = conta.Esquadrias.Count - 1;
        var assinatura = linha + "|" + editavel + "|" + (caminhoDoMinimo ?? "-") + "|"
                         + string.Join(";", conta.Esquadrias.Select(e => $"{e.Indice},{e.Categoria},{e.Acrescentada},{e.Largura is not null},{e.TemCampoDeArea}"));
        assinatura += "|" + string.Join(",", TextosRevisados.CamposOcultos(p).Where(c => c.Alvo == linha).Select(c => c.Campo));
        if (assinatura != assinaturaEsquadrias)
        {
            assinaturaEsquadrias = assinatura;
            esquadriasNoPainel.Clear();
            var corpo = R.PropEsquadriasCorpo;
            corpo.Children.Clear();
            foreach (var (categoria, titulo) in new[] { (CategoriaEsquadria.Janela, "Janelas"), (CategoriaEsquadria.Porta, "Portas"), (CategoriaEsquadria.Outro, "Outros vãos") })
            {
                var doGrupo = conta.Esquadrias.Where(e => e.Categoria == categoria).ToList();
                if (doGrupo.Count == 0 && categoria == CategoriaEsquadria.Outro) continue;
                // Cabeçalho do grupo: o nome e, colado nele, a quantidade num selo; as esquadrias; e o botão de acrescentar do grupo.
                var cabecalhoGrupo = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
                var tituloGrupo = CartoesDePainel.Rotulo(titulo);
                tituloGrupo.VerticalAlignment = VerticalAlignment.Center;
                cabecalhoGrupo.Children.Add(tituloGrupo);
                var selo = CartoesDePainel.Marca(doGrupo.Count.ToString(CultureInfo.InvariantCulture));
                selo.VerticalAlignment = VerticalAlignment.Center;
                cabecalhoGrupo.Children.Add(selo);
                var grupo = new StackPanel { Spacing = 8 };
                grupo.Children.Add(cabecalhoGrupo);
                foreach (var e in doGrupo) grupo.Children.Add(LinhaDaEsquadria(linha, e, editavel, e.Indice == ultimo));
                if (editavel && categoria != CategoriaEsquadria.Outro) grupo.Children.Add(BotaoAdicionarEsquadria(linha, categoria));
                corpo.Children.Add(grupo);
                corpo.Children.Add(CartoesDePainel.Separador());
            }
            // A conta: vão total, mínimo exigido (piso ÷ divisor) e resultado, refeitos a cada tecla.
            esqTotal = CartoesDePainel.Valor("", forte: true);
            esqConta = CartoesDePainel.Apoio("");
            esqMinimo = CartoesDePainel.Valor("", forte: true);
            esqResultado = new TextBlock();
            esqAviso = CartoesDePainel.Apoio("");
            corpo.Children.Add(CartoesDePainel.Linha("Vão total", esqTotal));
            corpo.Children.Add(esqConta);
            esqPiso = esqDivisor = null;
            if (conta.Piso is not null && conta.Divisor is not null && caminhoDoMinimo is not null)
            {
                esqPiso = CartoesDePainel.CaixaDeNumero("", "Área do piso, em metros quadrados", editavel);
                esqDivisor = CartoesDePainel.CaixaDeNumero("", "Divisor da área do piso", editavel, 48);
                var contaMinimo = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
                contaMinimo.Children.Add(esqPiso);
                contaMinimo.Children.Add(new TextBlock { Text = "m² ÷", VerticalAlignment = VerticalAlignment.Center });
                contaMinimo.Children.Add(esqDivisor);
                contaMinimo.Children.Add(new TextBlock { Text = "=", VerticalAlignment = VerticalAlignment.Center });
                esqMinimo.VerticalAlignment = VerticalAlignment.Center;
                contaMinimo.Children.Add(esqMinimo);
                corpo.Children.Add(CartoesDePainel.Campo("Mínimo exigido (piso ÷ divisor)", contaMinimo));
                foreach (var caixa in new[] { esqPiso, esqDivisor })
                {
                    caixa.TextChanged += (_, _) => AtualizarContaDasEsquadrias();
                    caixa.KeyDown += async (_, e) => { if (e.Key == Windows.System.VirtualKey.Enter) { e.Handled = true; await AplicarMinimoAsync(); } };
                    caixa.LostFocus += (_, _) => AoSairDe(() => !TemFoco(esqPiso) && !TemFoco(esqDivisor), AplicarMinimoAsync);
                }
            }
            else corpo.Children.Add(CartoesDePainel.Linha("Mínimo exigido", esqMinimo));
            corpo.Children.Add(CartoesDePainel.Linha("Resultado", esqResultado));
            corpo.Children.Add(esqAviso);
            if (editavel && TabelasRevisao.ProximoAmbiente(p) is not null)
            {
                corpo.Children.Add(CartoesDePainel.Separador());
                corpo.Children.Add(BotaoNovoAmbiente(conta.Divisor));
            }
        }
        // Os valores gravados, no lugar (a caixa com o foco fica como está).
        foreach (var n in esquadriasNoPainel)
        {
            var e = conta.Esquadrias[n.Indice];
            Por(n.Codigo, e.Codigo);
            Por(n.Tipo, e.Tipo);
            if (n.Largura is not null && e.Largura is { } l && e.Altura is { } a) { Por(n.Largura, Num(l)); Por(n.Altura!, Num(a)); }
            if (n.Medidas is not null) Por(n.Medidas, e.Medidas);
        }
        if (esqPiso is not null && conta.Piso is { } piso && conta.Divisor is { } divisor)
        {
            Por(esqPiso, Num(piso));
            Por(esqDivisor!, divisor.ToString("0.##", Formatos.Cultura));
        }
        AtualizarContaDasEsquadrias();
        return true;

        void Por(TextBox caixa, string texto)
        {
            caixa.Tag = texto;
            if (!TemFoco(caixa)) caixa.Text = texto;
        }
    }

    /// <summary>Depois de uma caixa perder o foco: se o foco saiu do grupo dela (não foi para a caixa vizinha), aplica.</summary>
    void AoSairDe(Func<bool> saiuDoGrupo, Func<Task> aplicar) =>
        DispatcherQueue.TryEnqueue(async () => { if (!fechada && saiuDoGrupo()) await aplicar(); });

    /// <summary>Uma esquadria (redesenho 2026-11-16): bloco com o código num selo de destaque, o tipo como título e a área à direita, em
    /// destaque; embaixo, só a largura × altura (caixas compactas com legenda) e, quando preciso, um alerta com ícone. Tudo editável no
    /// lugar: código, tipo e medidas (a conta se refaz a cada tecla).</summary>
    FrameworkElement LinhaDaEsquadria(string linha, Esquadria e, bool editavel, bool ultima)
    {
        var res = Application.Current.Resources;
        var n = new EsquadriaNoPainel { Indice = e.Indice };
        var ordinal = (e.Indice + 1).ToString(CultureInfo.InvariantCulture);

        n.Codigo = CartoesDePainel.Caixa("", $"Código da esquadria {ordinal}", editavel);
        n.Codigo.TextWrapping = TextWrapping.NoWrap;
        n.Codigo.Width = 46;
        n.Codigo.MinWidth = 0;
        n.Codigo.MinHeight = 0;
        n.Codigo.Height = 32;   // selo, tipo e área numa linha só, centrados na mesma altura (antes cada um tinha a sua)
        n.Codigo.VerticalContentAlignment = VerticalAlignment.Center;
        n.Codigo.Padding = new Thickness(5, 5, 0, 0);   // a caixa do WinUI põe o texto no topo: o espaço de cima o centra nos 32
        n.Codigo.TextAlignment = TextAlignment.Left;
        n.Codigo.CornerRadius = new CornerRadius(6);
        n.Codigo.BorderThickness = new Thickness(0);
        n.Codigo.Background = (Microsoft.UI.Xaml.Media.Brush)res["AccentFillColorDefaultBrush"];
        n.Codigo.Foreground = (Microsoft.UI.Xaml.Media.Brush)res["TextOnAccentFillColorPrimaryBrush"];
        n.Codigo.VerticalAlignment = VerticalAlignment.Center;

        n.Tipo = CartoesDePainel.Caixa("", $"Tipo da esquadria {ordinal}", editavel);
        n.Tipo.TextWrapping = TextWrapping.NoWrap;
        n.Tipo.MinWidth = 0;
        n.Tipo.BorderThickness = new Thickness(0);
        n.Tipo.Background = new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.Transparent);
        n.Tipo.Padding = new Thickness(6, 5, 6, 0);
        n.Tipo.MinHeight = 0;
        n.Tipo.Height = 32;
        n.Tipo.VerticalContentAlignment = VerticalAlignment.Center;
        n.Tipo.VerticalAlignment = VerticalAlignment.Center;

        n.Area = new TextBlock { Style = (Style)res["PmvniPainelValorForte"], HorizontalAlignment = HorizontalAlignment.Right };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(n.Area, $"Área da esquadria {ordinal}");

        foreach (var (caixa, parte) in new[] { (n.Codigo, "codigo"), (n.Tipo, "tipo") })
        {
            caixa.KeyDown += async (_, ev) =>
            {
                if (ev.Key == Windows.System.VirtualKey.Enter) { ev.Handled = true; await AplicarTextoDaEsquadriaAsync(linha, e.Indice, parte, caixa); }
                else if (ev.Key == Windows.System.VirtualKey.Escape) { ev.Handled = true; caixa.Text = caixa.Tag as string ?? ""; }
            };
            caixa.LostFocus += async (_, _) => await AplicarTextoDaEsquadriaAsync(linha, e.Indice, parte, caixa);
        }

        var grade = new Grid { ColumnSpacing = 8, RowSpacing = 8 };
        grade.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grade.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grade.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        for (var r = 0; r < 5; r++) grade.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        void Por(FrameworkElement el, int linhaGrade, int coluna, int vao = 1)
        {
            Grid.SetRow(el, linhaGrade);
            Grid.SetColumn(el, coluna);
            Grid.SetColumnSpan(el, vao);
            grade.Children.Add(el);
        }
        Por(n.Codigo, 0, 0);
        Por(n.Tipo, 0, 1);
        Por(n.Area, 0, 2);

        // Medidas: "largura × altura m", com a legenda pequena em cima de cada caixa; alinhadas com o tipo (o selo fica sozinho à esquerda).
        TextBlock Legenda(string s) => CartoesDePainel.Rotulo(s);   // LARGURA / ALTURA em maiúsculas, como os outros rótulos do painel
        TextBlock Sinal(string s) => new() { Text = s, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 7), Foreground = (Microsoft.UI.Xaml.Media.Brush)res["TextFillColorSecondaryBrush"] };
        var medidas = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Margin = new Thickness(6, 0, 0, 0) };
        if (e.Largura is not null)
        {
            n.Largura = CartoesDePainel.CaixaDeNumero("", $"Largura da esquadria {ordinal}, em metros", editavel, 64);
            n.Altura = CartoesDePainel.CaixaDeNumero("", $"Altura da esquadria {ordinal}, em metros", editavel, 64);
            StackPanel ComLegenda(string legenda, TextBox caixa) { var s = new StackPanel { Spacing = 2 }; s.Children.Add(Legenda(legenda)); s.Children.Add(caixa); return s; }
            medidas.Children.Add(ComLegenda("largura", n.Largura));
            medidas.Children.Add(Sinal("×"));
            medidas.Children.Add(ComLegenda("altura", n.Altura));
            medidas.Children.Add(Sinal("m"));
            foreach (var caixa in new[] { n.Largura, n.Altura })
            {
                caixa.TextChanged += (_, _) => AtualizarContaDasEsquadrias();   // tempo real: nada é gravado enquanto digita
                caixa.GotFocus += (_, _) => caixa.SelectAll();
                caixa.KeyDown += async (_, ev) =>
                {
                    if (ev.Key == Windows.System.VirtualKey.Enter) { ev.Handled = true; await AplicarMedidasAsync(linha, n); }
                    else if (ev.Key == Windows.System.VirtualKey.Escape) { ev.Handled = true; n.Largura.Text = n.Largura.Tag as string ?? ""; n.Altura.Text = n.Altura.Tag as string ?? ""; }
                };
                caixa.LostFocus += (_, _) => AoSairDe(() => !TemFoco(n.Largura) && !TemFoco(n.Altura), () => AplicarMedidasAsync(linha, n));
            }
        }
        else
        {
            // Medidas que não são "largura × altura": o texto inteiro, editável (escrito como 0,80 × 2,10 m, vira conta).
            n.Medidas = CartoesDePainel.Caixa("", $"Medidas da esquadria {ordinal}", editavel);
            n.Medidas.PlaceholderText = "largura × altura";
            n.Medidas.MinWidth = 160;
            var caixa = n.Medidas;
            caixa.KeyDown += async (_, ev) => { if (ev.Key == Windows.System.VirtualKey.Enter) { ev.Handled = true; await AplicarTextoDaEsquadriaAsync(linha, e.Indice, "medidas", caixa); } };
            caixa.LostFocus += async (_, _) => await AplicarTextoDaEsquadriaAsync(linha, e.Indice, "medidas", caixa);
            var s = new StackPanel { Spacing = 2 };
            s.Children.Add(Legenda("medidas"));
            s.Children.Add(caixa);
            medidas.Children.Add(s);
        }
        Por(medidas, 1, 1, 2);   // as medidas usam também a coluna da área: no painel estreito não cabiam ao lado dela

        if (e.Acrescentada)
        {
            var extras = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, HorizontalAlignment = HorizontalAlignment.Right };
            var marca = CartoesDePainel.Marca("novo");
            marca.HorizontalAlignment = HorizontalAlignment.Right;
            extras.Children.Add(marca);
            if (ultima && editavel)
            {
                var remover = CartoesDePainel.BotaoPequeno(Glifos.Excluir, "Remover", $"Remover a esquadria {ordinal}", "Tira esta esquadria que você acrescentou e refaz a conta. Desfazer a traz de volta.");
                remover.Click += async (_, _) => await AplicarNasEsquadriasAsync(linha, _ => [new RemoverAcrescimo(linha, "vaos/" + e.Indice.ToString(CultureInfo.InvariantCulture))],
                    "Esquadria removida: " + e.Codigo);
                extras.Children.Add(remover);
            }
            Por(extras, 3, 1, 2);
        }

        // Alerta (só quando há): ícone de atenção + texto, na coluna do conteúdo.
        n.Nota = CartoesDePainel.Apoio("");
        var alerta = new Grid { ColumnSpacing = 6, Margin = new Thickness(6, 0, 0, 0), Visibility = Visibility.Collapsed };   // Grid: o texto quebra na largura do bloco
        alerta.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        alerta.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        alerta.Children.Add(new FontIcon { Glyph = Glifos.Avisos, FontSize = 16, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 2, 0, 0), Style = (Style)res["PmvniIconeAtencaoStyle"] });
        Grid.SetColumn(n.Nota, 1);
        alerta.Children.Add(n.Nota);
        n.NotaBloco = alerta;
        Por(alerta, 2, 1, 2);
        if (editavel && sessao?.Revisao.Projeto is { } projeto)
        {
            var caminho = $"vaos/{e.Indice}";
            var acoes = new StackPanel { Spacing = 2 };
            acoes.Children.Add(ControleVisibilidade(linha, caminho, $"Esquadria {ordinal}"));
            var detalhes = new Expander { Header = "Campos da esquadria" };
            var opcoes = new StackPanel { Spacing = 4 };
            foreach (var (parte, nome) in new[] { ("codigo", "Código"), ("tipo", "Tipo"), ("medidas", "Medidas"), ("area", "Área"), ("sem_area", "Aviso") })
            {
                var campo = caminho + "/" + parte;
                if (!TabelasRevisao.Editavel(projeto, linha, campo)) continue;
                var botoes = new StackPanel { Spacing = 2 };
                botoes.Children.Add(ControleVisibilidade(linha, campo, nome, "Exibir " + nome.ToLowerInvariant()));
                var ia = CartoesDePainel.BotaoPequeno(Glifos.Ia, "Rever " + nome.ToLowerInvariant() + " com a IA", nome, "Edita o campo da esquadria.");
                ia.Click += async (_, _) => await TentarAsync(() => EditarCampoComIaAsync(linha, campo, nome));
                botoes.Children.Add(ia);
                opcoes.Children.Add(botoes);
            }
            detalhes.Content = opcoes;
            acoes.Children.Add(detalhes);
            Por(acoes, 4, 1, 2);
        }

        esquadriasNoPainel.Add(n);
        return new Border
        {
            Child = grade,
            Padding = new Thickness(10, 10, 12, 10),
            CornerRadius = new CornerRadius(8),
            BorderThickness = new Thickness(1),
            Background = (Microsoft.UI.Xaml.Media.Brush)res["CardBackgroundFillColorSecondaryBrush"],
            BorderBrush = (Microsoft.UI.Xaml.Media.Brush)res["CardStrokeColorDefaultBrush"],
        };
    }

    /// <summary>"Adicionar janela" / "Adicionar porta" no fim do grupo: cria a esquadria com a medida padrão (janela 1,00 × 1,00 m; porta
    /// 0,80 × 2,10 m) e põe o cursor na largura dela, para ajustar.</summary>
    FrameworkElement BotaoAdicionarEsquadria(string linha, CategoriaEsquadria cat)
    {
        var janela = cat == CategoriaEsquadria.Janela;
        var nome = janela ? "Adicionar janela" : "Adicionar porta";
        var conteudo = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        conteudo.Children.Add(new FontIcon { Glyph = Glifos.Adicionar, FontSize = 16 });
        conteudo.Children.Add(new TextBlock { Text = nome });
        var b = new Button
        {
            Content = conteudo, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Center,
            Padding = new Thickness(10, 6, 10, 7),
            Style = (Style)Application.Current.Resources["PmvniBotaoTextoDestaqueStyle"],
        };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(b, nome);
        Dicas.Aplicar(b, nome, janela ? "Acrescenta uma janela de 1,00 × 1,00 m; ajuste as medidas e a conta se refaz. Dá para desfazer."
            : "Acrescenta uma porta de 0,80 × 2,10 m; ajuste as medidas e a conta se refaz. Dá para desfazer.");
        b.Click += async (_, _) =>
        {
            string? codigo = null;
            var medidas = janela ? "1,00 × 1,00 m" : "0,80 × 2,10 m";
            var ok = await AplicarNasEsquadriasAsync(linha, conta =>
            {
                codigo = Esquadrias.ProximoCodigo(conta.Esquadrias, cat);
                return [Esquadrias.Nova(linha, codigo, janela ? "Janela" : "Porta", medidas)];
            }, "Esquadria acrescentada (" + (janela ? "janela" : "porta") + " " + medidas + ")");
            if (ok && codigo is not null)
                DispatcherQueue.TryEnqueue(() =>
                {
                    if (esquadriasNoPainel.LastOrDefault(x => x.Codigo.Text == codigo)?.Largura is { } l) { l.Focus(FocusState.Programmatic); l.SelectAll(); }
                });
        };
        return b;
    }

    /// <summary>"Adicionar ambiente" (pedido do usuário, 2026-11-16: a conta é por ambiente — janelas + portas do ambiente = vão total):
    /// abre um formulário curto (nome, área do piso, divisor do mínimo, pavimento), cria a linha nova na tabela de iluminação e a
    /// seleciona, para acrescentar as janelas e as portas dela. Dá para desfazer.</summary>
    FrameworkElement BotaoNovoAmbiente(decimal? divisorAtual)
    {
        var res = Application.Current.Resources;
        var conteudo = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        conteudo.Children.Add(new FontIcon { Glyph = Glifos.Adicionar, FontSize = 16 });
        conteudo.Children.Add(new TextBlock { Text = "Adicionar ambiente…" });
        var botao = new Button { Content = conteudo, HorizontalAlignment = HorizontalAlignment.Stretch };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(botao, "Adicionar ambiente");
        Dicas.Aplicar(botao, "Adicionar ambiente…", "Acrescenta um ambiente à tabela de iluminação e ventilação; depois você põe as janelas e as portas dele e a conta se faz sozinha.");

        TextBox Caixa(string nome, string exemplo) { var c = new TextBox { PlaceholderText = exemplo }; Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(c, nome); return c; }
        var nomeAmb = Caixa("Nome do ambiente", "ex.: Banheiro social");
        var piso = Caixa("Área do piso, em metros quadrados", "ex.: 3,50");
        var divisor = Caixa("Divisor do mínimo", "ex.: 8");
        divisor.Text = divisorAtual is { } d ? d.ToString("0.##", Formatos.Cultura) : "";
        var pavimento = Caixa("Pavimento (opcional)", "ex.: Térreo");
        var erro = new TextBlock { TextWrapping = TextWrapping.Wrap, Visibility = Visibility.Collapsed, Style = (Style)res["PmvniTextoErroStyle"], TextAlignment = TextAlignment.Left };
        var criar = new Button { Content = "Adicionar", Style = (Style)res["PmvniBotaoPrimarioStyle"], HorizontalAlignment = HorizontalAlignment.Right };
        IconeDeAcao.SetGlifo(criar, Glifos.Adicionar);
        var linhaPisoDivisor = new Grid { ColumnSpacing = 8 };
        linhaPisoDivisor.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        linhaPisoDivisor.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var campoPiso = CartoesDePainel.Campo("Área do piso (m²)", piso);
        var campoDivisor = CartoesDePainel.Campo("Divisor", divisor);
        Grid.SetColumn(campoDivisor, 1);
        linhaPisoDivisor.Children.Add(campoPiso);
        linhaPisoDivisor.Children.Add(campoDivisor);
        var formulario = new StackPanel { Spacing = 12, Width = 300 };
        formulario.Children.Add(new TextBlock { Text = "Novo ambiente", Style = (Style)res["PmvniAjusteTitulo"] });
        formulario.Children.Add(CartoesDePainel.Campo("Nome", nomeAmb));
        formulario.Children.Add(linhaPisoDivisor);
        formulario.Children.Add(CartoesDePainel.Campo("Pavimento", pavimento));
        formulario.Children.Add(CartoesDePainel.Apoio("Mínimo exigido = área do piso ÷ divisor. Depois de criar, acrescente as janelas e as portas."));
        formulario.Children.Add(erro);
        formulario.Children.Add(criar);
        var flyout = new Flyout { Content = formulario, Placement = Microsoft.UI.Xaml.Controls.Primitives.FlyoutPlacementMode.Left };
        botao.Flyout = flyout;
        flyout.Opened += (_, _) => { erro.Visibility = Visibility.Collapsed; nomeAmb.Focus(FocusState.Programmatic); };

        async Task Criar()
        {
            void Erro(string texto) { erro.Text = texto; erro.Visibility = Visibility.Visible; }
            if (nomeAmb.Text.Trim().Length == 0) { Erro("Escreva o nome do ambiente."); nomeAmb.Focus(FocusState.Programmatic); return; }
            if (RecalculoLinha.LerNumero(piso.Text) is not var (areaPiso, _) || areaPiso <= 0) { Erro("A área do piso tem de ser um número (por exemplo, 3,50)."); piso.Focus(FocusState.Programmatic); return; }
            if (RecalculoLinha.LerNumero(divisor.Text) is not var (div, _) || div <= 0) { Erro("O divisor tem de ser um número maior que zero (por exemplo, 8)."); divisor.Focus(FocusState.Programmatic); return; }
            if (!Editavel || sessao is not { } s) return;
            string? criado = null;
            await TentarAsync(() => NaFilaAsync(async () =>
            {
                if (!ReferenceEquals(sessao, s) || TabelasRevisao.ProximoAmbiente(s.Revisao.Projeto) is not { } id) return;
                await AplicarAsync(new AcrescentarAmbiente(id, nomeAmb.Text, areaPiso, div, pavimento.Text));
                if (ultimosErros.Count == 0 && TabelasRevisao.Existe(s.Revisao.Projeto, id)) criado = id;
            }));
            if (criado is null) return;
            flyout.Hide();
            nomeAmb.Text = piso.Text = pavimento.Text = "";
            await TentarAsync(() => SelecionarAsync(criado));
            MostrarMensagem(InfoBarSeverity.Success, "Novo ambiente", TabelasRevisao.Rotulo(criado) + " acrescentado. Agora adicione as janelas e as portas dele; um Desfazer o tira.");
        }
        criar.Click += async (_, _) => await Criar();
        foreach (var c in new[] { nomeAmb, piso, divisor, pavimento })
            c.KeyDown += async (_, e) => { if (e.Key == Windows.System.VirtualKey.Enter) { e.Handled = true; await Criar(); } };
        return botao;
    }

    /// <summary>"1,50 × 1,20" das caixas de uma esquadria; null se alguma não é número (a conta mostra "—").</summary>
    static string? MedidasDigitadas(EsquadriaNoPainel n) =>
        n.Largura is null ? n.Medidas?.Text : Esquadrias.LerMedidas(n.Largura.Text.Trim() + " × " + n.Altura!.Text.Trim()) is null ? null : n.Largura.Text.Trim() + " × " + n.Altura.Text.Trim();

    /// <summary>O texto da conta do mínimo com o piso e o divisor das caixas; null se não são números (ou o divisor é zero).</summary>
    string? MinimoDigitado() =>
        esqPiso is null || esqDivisor is null ? null
        : RecalculoLinha.LerNumero(esqPiso.Text) is var (piso, _) && RecalculoLinha.LerNumero(esqDivisor.Text) is var (divisor, _) && piso > 0 && divisor > 0
            ? Esquadrias.TextoDaContaDoMinimo(piso, divisor) : null;

    /// <summary>A conta em tempo real: com o que está digitado nas caixas (nada gravado), a área de cada vão, o vão total, o mínimo e o
    /// resultado. É determinística (<see cref="Esquadrias.Calcular"/>): sem IA.</summary>
    void AtualizarContaDasEsquadrias()
    {
        if (ambienteDasEsquadrias is not { } linha || sessao?.Revisao.Projeto is not { } p || esqTotal is null) return;
        var emEdicao = new Dictionary<string, string>(StringComparer.Ordinal);
        var pendente = false;
        foreach (var n in esquadriasNoPainel)
        {
            var caminho = "vaos/" + n.Indice.ToString(CultureInfo.InvariantCulture) + "/medidas";
            if (n.Largura is not null)
            {
                emEdicao[caminho] = MedidasDigitadas(n) ?? "?";
                pendente |= n.Largura.Text != (n.Largura.Tag as string) || n.Altura!.Text != (n.Altura.Tag as string);
            }
        }
        if (esqPiso is not null && caminhoDoMinimo is not null)
        {
            emEdicao[caminhoDoMinimo] = MinimoDigitado() ?? "?";
            pendente |= esqPiso.Text != (esqPiso.Tag as string) || esqDivisor!.Text != (esqDivisor.Tag as string);
        }
        if (Esquadrias.Calcular(p, linha, emEdicao) is not { } conta) return;
        foreach (var n in esquadriasNoPainel)
        {
            if (n.Indice >= conta.Esquadrias.Count) continue;
            var e = conta.Esquadrias[n.Indice];
            n.Area.Text = e.Area is { } a ? Esquadrias.TextoArea(a) : "—";
            var semArea = e.Area is not null && !e.TemCampoDeArea;
            n.Nota.Text = semArea ? "Fora da conta: o relatório não traz a área desta esquadria." : "";
            n.NotaBloco.Visibility = semArea ? Visibility.Visible : Visibility.Collapsed;
        }
        esqTotal.Text = conta.TextoTotal;
        esqConta!.Text = conta.TextoConta == "—" ? "Nenhuma esquadria com área." : conta.TextoConta;
        esqMinimo!.Text = esqPiso is not null ? conta.TextoDoMinimo : conta.TextoMinimo;
        esqResultado!.Style = CartoesDePainel.EstiloDoResultado(conta.Atende);
        esqResultado.Text = conta.Situacao == "PENDENTE" ? "FALTA COMPROVAR (falta " + conta.TextoPendencia + ")"
            : conta.Atende is not { } atende || conta.Total is not { } total || conta.Minimo is not { } minimo
            ? "Sem como comparar"
            : atende ? (total == minimo ? "Conta nominal confere (no limite)" : "Conta nominal confere (sobram " + Esquadrias.TextoArea(total - minimo) + ")")
            : "Conta nominal não confere (faltam " + conta.TextoFalta + ")";
        var gravada = TabelasRevisao.SituacaoDeItem(TabelasRevisao.SituacaoEfetiva(p, linha));
        esqAviso!.Text = pendente ? "Conta com o que está digitado. Enter (ou sair da caixa) aplica; Esc desiste."
            : conta.Atende is { } r && gravada is not null && (gravada == "ATENDE") != r
                ? "A situação gravada da linha (" + TextoSituacao(gravada) + ") não é a desta conta: ela foi dada na análise. Editar uma medida ou adicionar uma esquadria a recalcula."
                : "Conta do editor (sem IA): área = largura × altura; vão total = soma das áreas.";
    }

    /// <summary>Aplica uma mudança nas esquadrias junto com o recálculo do ambiente (<see cref="Esquadrias.Recalcular"/>), num só
    /// Desfazer, e diz o resultado. As edições são montadas na vez do comando, sobre o projeto de então. false = recusado.</summary>
    async Task<bool> AplicarNasEsquadriasAsync(string linha, Func<ContaAmbiente, IReadOnlyList<Comando>> edicoes, string descricao)
    {
        if (!Editavel || sessao is not { } s) return false;
        var aplicado = false;
        await TentarAsync(() => NaFilaAsync(async () =>
        {
            if (!ReferenceEquals(sessao, s) || Esquadrias.Calcular(s.Revisao.Projeto, linha) is not { } conta) return;
            Lote lote;
            try { lote = Esquadrias.Recalcular(s.Revisao.Projeto, linha, edicoes(conta), descricao); }
            catch (ComandoRecusadoException e)
            {
                ultimosErros.Clear();
                Recusar([e.Message]);
                return;
            }
            await AplicarAsync(lote);
            if (ultimosErros.Count > 0 || Esquadrias.Calcular(s.Revisao.Projeto, linha) is not { } depois) return;
            aplicado = true;
            MostrarMensagem(InfoBarSeverity.Success, "Esquadrias",
                $"{TabelasRevisao.Rotulo(linha)} recalculado pelo editor (sem IA): vão total {depois.TextoTotal}"
                + (depois.Minimo is not null ? $"; mínimo {depois.TextoMinimo}" : "")
                + $"; situação {TextoSituacao(TabelasRevisao.SituacaoDeItem(TabelasRevisao.SituacaoEfetiva(s.Revisao.Projeto, linha)))}. Confira o texto da situação; um Desfazer volta tudo.");
        }));
        return aplicado;
    }

    /// <summary>Largura × altura digitadas: grava as medidas ("1,70 × 1,20 m") e refaz a conta. Ilegíveis: as caixas voltam ao gravado.</summary>
    async Task AplicarMedidasAsync(string linha, EsquadriaNoPainel n)
    {
        if (n.Largura is null || n.Altura is null || n.Largura.IsReadOnly) return;
        if (n.Largura.Text == (n.Largura.Tag as string) && n.Altura.Text == (n.Altura.Tag as string)) return;
        if (Esquadrias.LerMedidas(n.Largura.Text.Trim() + " × " + n.Altura.Text.Trim()) is not var (l, a))
        {
            MostrarMensagem(InfoBarSeverity.Warning, "Esquadrias", "Largura e altura têm de ser números (por exemplo, 0,80 e 2,10); as medidas voltaram ao que estava gravado.");
            n.Largura.Text = n.Largura.Tag as string ?? "";
            n.Altura.Text = n.Altura.Tag as string ?? "";
            return;
        }
        var texto = Esquadrias.TextoMedidas(l, a);
        n.Largura.Tag = n.Largura.Text;   // já a caminho: perder o foco logo depois do Enter não aplica duas vezes
        n.Altura.Tag = n.Altura.Text;
        var caminho = "vaos/" + n.Indice.ToString(CultureInfo.InvariantCulture) + "/medidas";
        await AplicarNasEsquadriasAsync(linha, _ => [new DefinirCampo(linha, caminho, texto)], "Medidas de " + n.Codigo.Text.Trim() + ": " + texto);
    }

    /// <summary>O código, o tipo ou as medidas em texto de uma esquadria: grava e refaz a conta (o código aparece na conta do vão total).</summary>
    async Task AplicarTextoDaEsquadriaAsync(string linha, int indice, string parte, TextBox caixa)
    {
        if (atualizandoPropriedades || caixa.IsReadOnly) return;
        var gravado = caixa.Tag as string ?? "";
        var texto = caixa.Text;
        if (TextoEditado.Normalizar(texto) == TextoEditado.Normalizar(gravado)) return;
        caixa.Tag = texto;
        var caminho = "vaos/" + indice.ToString(CultureInfo.InvariantCulture) + "/" + parte;
        if (!await AplicarNasEsquadriasAsync(linha, _ => [new DefinirCampo(linha, caminho, texto)], TabelasRevisao.NomeDoCampo(caminho) + ": " + TextoEditado.Normalizar(texto)))
            caixa.Text = caixa.Tag as string == texto ? gravado : caixa.Tag as string ?? gravado;
    }

    /// <summary>O piso e o divisor digitados: grava a conta do mínimo ("12,00 ÷ 6 = 2,00 m²") e refaz a comparação.</summary>
    async Task AplicarMinimoAsync()
    {
        if (esqPiso is null || esqDivisor is null || esqPiso.IsReadOnly || ambienteDasEsquadrias is not { } linha || caminhoDoMinimo is not { } caminho) return;
        if (esqPiso.Text == (esqPiso.Tag as string) && esqDivisor.Text == (esqDivisor.Tag as string)) return;
        if (MinimoDigitado() is not { } texto)
        {
            MostrarMensagem(InfoBarSeverity.Warning, "Esquadrias", "A área do piso e o divisor têm de ser números maiores que zero; voltaram ao que estava gravado.");
            esqPiso.Text = esqPiso.Tag as string ?? "";
            esqDivisor.Text = esqDivisor.Tag as string ?? "";
            return;
        }
        esqPiso.Tag = esqPiso.Text;
        esqDivisor.Tag = esqDivisor.Text;
        await AplicarNasEsquadriasAsync(linha, _ => [new DefinirCampo(linha, caminho, texto)], "Mínimo exigido: " + texto);
    }
}
