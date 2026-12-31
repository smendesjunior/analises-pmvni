using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Pmvni.Composicao.Kit;
using Pmvni.Composicao.Web;
using Pmvni.Composicao.Web.Ponte;
using Pmvni.Revisao;
using Windows.Foundation;

namespace Pmvni.App;

/// <summary>Revisão dos itens no módulo Relatórios (Tarefa 9; desenho §5.3–§5.5 e §8.4): seleção, Página Inicial e Revisão da faixa,
/// painel lateral (Seções | Excluídos | Histórico), Propriedades, menu de contexto da folha e a edição no A4. Todo comando passa por
/// <see cref="AplicarAsync"/>: conclui a edição aberta → <see cref="SessaoRevisao.Testar"/> → <see cref="Recompositor.Preparar"/> do
/// candidato (recusa ⇒ "A alteração não foi aplicada", nada muda) → <see cref="SessaoRevisao.Aplicar"/> → recomposição. A página recebe
/// <c>estadoEditor</c> sempre, também quando nada foi aplicado (sem ele, uma edição recusada ficaria parada na tela).</summary>
public sealed partial class MainWindow
{
    static readonly string[] NomesCampos = ["Título", "Verificação técnica", "Providência", "Base legal", "Referência"];

    string? selecionado;          // id do item selecionado (incluído ou excluído)
    string? ultimoCampo;          // último campo clicado no item selecionado (F2 edita esse; sem ele, a verificação)
    string? itemNasPropriedades;  // item cujos valores estão no painel (a justificativa digitada vai para ele)
    bool mostrarOriginal, somenteAlterados, aplicando, atualizandoPropriedades;
    IReadOnlyList<ItemNavegacao> navegacaoCompleta = [];
    FiltroSituacao filtroSituacao = FiltroSituacao.Todos;
    readonly HashSet<string> secoesRecolhidas = new(StringComparer.Ordinal);
    readonly List<Button> botoesRestaurarExcluidos = [];
    readonly List<string> ultimosErros = [];
    (string Item, string Campo, string Texto)? edicaoRecusada; // o campo que a última conclusão da edição no A4 teve recusado pela conferência

    // ---------- acessores ----------
    internal string? Selecionado => selecionado;
    internal bool Aplicando => aplicando;
    /// <summary>A janela flutuante do grupo está aberta (o antigo painel Propriedades, 28/11/2026).</summary>
    internal bool PropriedadesVisivel => JanelaGrupoAberta;
    internal MenuFlyout? UltimoMenuContexto { get; private set; }
    /// <summary>O último menu aberto pela etiqueta de situação da lista de seções (o roteiro confere as opções).</summary>
    internal MenuFlyout? UltimoMenuEtiqueta { get; private set; }
    internal Flyout? UltimoFlyoutExcluido { get; private set; }

    ItemRevisao? ItemSelecionado => selecionado is null ? null : sessao?.Revisao.Projeto.Item(selecionado);

    /// <summary>A linha de tabela selecionada (ÍNDICES URBANÍSTICOS, ILUMINAÇÃO E VENTILAÇÃO): o id dela (<c>indices/02</c>), ou null.</summary>
    string? LinhaSelecionada => TabelasRevisao.EhLinha(selecionado) && sessao?.Revisao.Projeto is { } p && TabelasRevisao.Existe(p, selecionado) ? selecionado : null;

    bool Editavel => sessao is { SomenteLeitura: false, Atual: not null } && documento is not null && !ocupado;

    string MotivoRevisaoIndisponivel() => sessao switch
    {
        { SomenteLeitura: true } s => s.MotivoSomenteLeitura ?? "O relatório está aberto somente para leitura.",
        { Atual: not null } when ocupado => "Há outra operação em andamento.",
        _ => "Abra um relatório para editar.",
    };

    // ---------- ligação dos controles ----------

    void IniciarRevisao()
    {
        R.AbasPainel.SelectionChanged += (_, _) => MostrarAbaDoPainel();
        R.EtiquetaClicada += async (item, alvo) => await MostrarMenuDaEtiquetaAsync(item, alvo);
        // Painel de navegação (correções 2026-11-15): seções recolhíveis, pesquisa e filtro rápido por situação.
        R.SecaoAlternada += item =>
        {
            if (!secoesRecolhidas.Remove(item.Rotulo)) secoesRecolhidas.Add(item.Rotulo);
            MontarSecoes();
        };
        // Auditoria 2026-11-28: a pesquisa espera 200 ms sem digitação antes de remontar a lista (antes, cada tecla remontava tudo).
        var esperaFiltro = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(200) };
        esperaFiltro.Tick += (_, _) => { esperaFiltro.Stop(); if (!fechada) MontarSecoes(); };
        R.CaixaFiltroSecoes.TextChanged += (_, _) => { esperaFiltro.Stop(); esperaFiltro.Start(); };
        MontarBotoesFiltro();
        R.ListaExcluidos.ItemClick += async (_, e) => { if (e.ClickedItem is FrameworkElement { Tag: string id }) await NaFilaAsync(() => TentarAsync(() => SelecionarAsync(id))); };
        R.BotaoFecharPropriedades.Click += async (_, _) => await FecharJanelaGrupoAsync();
        R.JanelaGrupoConcluir.Click += async (_, _) => await FecharJanelaGrupoAsync();
        R.JanelaGrupoDesfazer.Click += async (_, _) => await ExecutarComandoAsync(ComandosApp.EditarDesfazer);
        R.JanelaGrupoRefazer.Click += async (_, _) => await ExecutarComandoAsync(ComandosApp.EditarRefazer);
        LigarArrasteDaJanelaGrupo();
        R.PropTextosOcultos.Click += async (_, _) => await TentarAsync(EscolherTextoOcultoAsync);
        R.PropNoPdf.Toggled += async (_, _) =>
        {
            if (atualizandoPropriedades) return;
            if (textoModeloSelecionado is { } chave && TextosDoRelatorio?.GetValueOrDefault(chave) is { } texto)
            {
                await TentarAsync(() => AplicarAsync(new DefinirTextoDoModelo(chave, texto.Atual == texto.Original ? null : texto.Atual,
                    R.PropNoPdf.IsOn)));
                return;
            }
            if (sessao?.Revisao.Projeto is { } p && FiguraParaPropriedades(p, figuraSelecionada) is { } f)
            {
                await TentarAsync(() => AplicarAsync(f.Incluida ? new ExcluirFigura(f.Id) : new RestaurarFigura(f.Id)));
                return;
            }
            if (LinhaSelecionada is { } linha && R.PropNoPdf.IsEnabled)
            {
                await TentarAsync(() => AplicarAsync(new DefinirVisibilidadeDoCampo(linha, "", R.PropNoPdf.IsOn)));
                return;
            }
            if (ItemSelecionado is not { } it) return;
            await TentarAsync(() => AplicarAsync(it.Incluido ? new Excluir(it.Id) : new Restaurar(it.Id)));
        };
        R.PropSituacao.Click += (_, _) => MostrarMenuDaSituacaoDaJanela();
        // 6.1.0: a instrução digitada entra nas pendências da janela (como as caixas): a remontagem não a troca pelo gravado, Validar tudo
        // e Descartar a incluem e, se o LostFocus/Enter não conseguir aplicar, nada se perde.
        // Registrar a digitação antes de LostFocus, do clique em Ajustar e de qualquer resposta pendente.
        R.PropJustificativa.TextChanging += (_, _) =>
        {
            if (atualizandoPropriedades || itemNasPropriedades is not { } id || grupoNaJanela != id || sessao?.Revisao.Projeto is not { } p) return;
            RegistrarDigitacaoDaJanela(CampoJustificativa, R.PropJustificativa.Text, JustificativaGravada(p, id));
        };
        R.PropJustificativa.LostFocus += async (_, _) => await AplicarJustificativaAsync();
        R.PropJustificativa.KeyDown += async (_, e) =>
        {
            if (e.Key != Windows.System.VirtualKey.Enter) return;
            e.Handled = true;
            await AjustarTextoComIaAsync();
        };
        R.PropAjustarTexto.Click += async (_, _) => await AjustarTextoComIaAsync();
        R.PropAjustarCancelar.Click += (_, _) => CancelarIa();
        R.PropRestaurarOriginal.Click += async (_, _) => await ExecutarComandoAsync(ComandosApp.InicioRestaurarOriginal);
        BotaoDesfazer.Click += async (_, _) => await ExecutarComandoAsync(ComandosApp.EditarDesfazer);
        BotaoRefazer.Click += async (_, _) => await ExecutarComandoAsync(ComandosApp.EditarRefazer);
        Dicas.AplicarComando(BotaoDesfazer, ComandosApp.EditarDesfazer, "Desfazer");
        Dicas.AplicarComando(BotaoRefazer, ComandosApp.EditarRefazer, "Refazer");
        R.AvisoDesatualizado.Message = SessaoEdicao.TextoDesatualizada;
        R.BotaoRecompor.Click += async (_, _) => await NaFilaAsync(() => TentarAsync(RecomporDesatualizadaAsync));
        AtualizarPropriedades();
    }

    void RegistrarManipuladoresRevisao()
    {
        foreach (var codigo in Faixas.OrdemSituacoes)
            manipuladores[ComandosApp.ComandoDaSituacao(codigo)] = () =>
                ItemSelecionado is { Incluido: true } it ? AplicarAsync(new DefinirSituacao(it.Id, codigo))
                : LinhaSelecionada is { } linha ? AplicarAsync(new DefinirSituacao(linha, TabelasRevisao.SituacaoDeLinha(codigo)!, DaMao: true))
                : Task.CompletedTask;
        manipuladores[ComandosApp.InicioExcluirRestaurar] = () =>
            ItemSelecionado is { } it ? AplicarAsync(it.Incluido ? new Excluir(it.Id) : new Restaurar(it.Id)) : Task.CompletedTask;
        manipuladores[ComandosApp.InicioNovoItem] = NovoItemAsync;
        manipuladores[ComandosApp.InicioEditarTexto] = EditarSelecionadoAsync;
        manipuladores[ComandosApp.InicioOriginal] = () =>
        {
            mostrarOriginal = !mostrarOriginal;
            if (mostrarOriginal && !PropriedadesVisivel) AbrirJanelaGrupo();
            AtualizarPropriedades();
            AtualizarComandos();
            return Task.CompletedTask;
        };
        manipuladores[ComandosApp.InicioRestaurarOriginal] = () =>
            ItemSelecionado is { } it ? AplicarAsync(new RestaurarItemOriginal(it.Id))
            : LinhaSelecionada is { } loc && loc == MapaDoRelatorio.Linha && sessao?.Revisao.Projeto is { } pm ? AplicarAsync(MapaDoRelatorio.Restaurar(pm))
            : LinhaSelecionada is { } linha ? AplicarAsync(new RestaurarItemOriginal(linha))
            : Task.CompletedTask;
        manipuladores[ComandosApp.InicioItemAnterior] = () => IrParaItemAsync(-1);
        manipuladores[ComandosApp.InicioItemProximo] = () => IrParaItemAsync(+1);
        manipuladores[ComandosApp.InicioProximoPendente] = ProximoPendenteAsync;
        manipuladores[ComandosApp.RevisaoMarcas] = AlternarMarcasAsync;
        manipuladores[ComandosApp.RevisaoSomenteAlterados] = () =>
        {
            somenteAlterados = !somenteAlterados;
            MontarSecoes();
            AtualizarComandos();
            return Task.CompletedTask;
        };
        manipuladores[ComandosApp.RevisaoConferencia] = () => Perguntas.Atual.InformarAsync("Conferência", TextoConferencia());
        manipuladores[ComandosApp.RevisaoReauditar] = () => ReauditarAsync([]);
        R.PropReauditar.Click += async (_, _) => { if (acaoReauditarNaJanela is { } acao) await TentarAsync(acao); };
        // 2026-11-29: sem grupo selecionado a janela não tem o que mostrar: avisa o motivo em vez de abrir e fechar no mesmo instante.
        manipuladores[ComandosApp.ExibirPropriedades] = async () =>
        {
            if (PropriedadesVisivel) await FecharJanelaGrupoAsync();
            else if (HaGrupoParaJanela) AbrirJanelaGrupo(ultimoCampo);
            else
            {
                AtualizarComandoJanelaGrupo();
                MostrarMensagem(InfoBarSeverity.Informational, "Janela do grupo", MotivoJanelaGrupoSemSelecao);
            }
        };
        manipuladores[ComandosApp.EditarDesfazer] = () => ExecutarHistoricoAsync(refazer: false);
        manipuladores[ComandosApp.EditarRefazer] = () => ExecutarHistoricoAsync(refazer: true);
        manipuladores[ComandosApp.JanelaRegioes] = AlternarRegiaoAsync;
    }

    static bool LinhaComSituacao(string linha) => linha is not (Capa or EdificacoesDoRelatorio.Linha);

    /// <summary>Habilita, liga e rotula os comandos da revisão pelo item selecionado e pelo estado do relatório.</summary>
    void AtualizarComandosRevisao(bool temRelatorio)
    {
        var editavel = temRelatorio && Editavel;
        AtualizarRestauracaoDosExcluidos(editavel);
        AtualizarComandosFiguras(temRelatorio);
        var it = temRelatorio ? ItemSelecionado : null;
        var linha = temRelatorio ? LinhaSelecionada : null;
        var textosDoGrupo = temRelatorio && (textoModeloSelecionado is not null || figuraSelecionada is not null) && camposNoPainel.Count > 0;
        var incluido = it is { Incluido: true } || linha is not null;
        var podeMudarSituacao = editavel && incluido && (linha is null || LinhaComSituacao(linha));
        Faixa.Habilitar(ComandosApp.InicioSituacao, podeMudarSituacao);
        foreach (var c in Faixas.OrdemSituacoes) Faixa.Habilitar(ComandosApp.ComandoDaSituacao(c), podeMudarSituacao);
        Faixa.Habilitar(ComandosApp.InicioNovoItem, editavel);
        Faixa.Habilitar(ComandosApp.InicioExcluirRestaurar, editavel && it is not null);
        Faixa.DefinirRotulo(ComandosApp.InicioExcluirRestaurar, it is { Incluido: false } ? "Restaurar item" : "Excluir item");
        Faixa.Habilitar(ComandosApp.InicioEditarTexto, editavel && (incluido || textosDoGrupo));
        Faixa.Habilitar(ComandosApp.InicioOriginal, it is not null || linha is not null || textosDoGrupo);
        Faixa.Ligar(ComandosApp.InicioOriginal, mostrarOriginal);
        Faixa.Habilitar(ComandosApp.InicioRestaurarOriginal, editavel && (it is { Criado: false } && TemRevisao(it)
            || linha is not null && TabelasRevisao.Revisada(sessao!.Revisao.Projeto, linha)));
        Faixa.Habilitar(ComandosApp.InicioItemAnterior, temRelatorio);
        Faixa.Habilitar(ComandosApp.InicioItemProximo, temRelatorio);
        Faixa.Habilitar(ComandosApp.InicioProximoPendente, temRelatorio);
        Faixa.Habilitar(ComandosApp.RevisaoMarcas, temRelatorio);
        Faixa.Ligar(ComandosApp.RevisaoMarcas, ajustes.MarcasRevisao);
        Faixa.Habilitar(ComandosApp.RevisaoSomenteAlterados, temRelatorio);
        Faixa.Ligar(ComandosApp.RevisaoSomenteAlterados, somenteAlterados);
        Faixa.Habilitar(ComandosApp.RevisaoConferencia, temRelatorio);
        Faixa.Habilitar(ComandosApp.RevisaoComparar, temRelatorio);
        Faixa.Habilitar(ComandosApp.RevisaoReauditar, temRelatorio && Reauditavel);
        ProcurarExecucaoDoAberto();
        Faixa.Ligar(ComandosApp.ExibirPropriedades, PropriedadesVisivel);
        // O CAD e os demais editores têm histórico próprio. Mantenha o grupo estável enquanto as folhas estão ocupadas.
        var folhasVisiveis = NaTelaDasFolhas && sessao?.Atual is not null;
        GrupoHistorico.Visibility = folhasVisiveis ? Visibility.Visible : Visibility.Collapsed;
        var desfazer = editavel && folhasVisiveis && sessao!.Revisao.PodeDesfazer;
        var refazer = editavel && folhasVisiveis && sessao!.Revisao.PodeRefazer;
        Faixa.Habilitar(ComandosApp.EditarDesfazer, desfazer);
        Faixa.Habilitar(ComandosApp.EditarRefazer, refazer);
        BotaoDesfazer.IsEnabled = desfazer;
        BotaoRefazer.IsEnabled = refazer;
        R.JanelaGrupoDesfazer.IsEnabled = desfazer;
        R.JanelaGrupoRefazer.IsEnabled = refazer;
    }

    // ---------- o fluxo de um comando ----------

    /// <summary>Aplica um comando de revisão (desenho §8.4) e recompõe. Recusado pela sessão ou pela conferência do kit: InfoBar
    /// "A alteração não foi aplicada" com os erros e nada muda.</summary>
    /// <summary>2026-11-30: o campo Referência que cita figura ou item excluído perde a citação (um Desfazer). Roda ao abrir um relatório
    /// gravado antes de a exclusão fazer isso sozinha; sem nada a limpar, não faz nada.</summary>
    internal async Task LimparReferenciasMortasAsync()
    {
        if (sessao is not { SomenteLeitura: false } s) return;
        var limpezas = ReferenciasCruzadas.LimparReferencias(s.Revisao.Projeto);
        if (limpezas.Count == 0) return;
        await AplicarAsync(new Lote(limpezas[0].Item, limpezas, "Citações a figuras e itens excluídos removidas do campo Referência"));
        if (!ReferenceEquals(sessao, s) || ReferenciasCruzadas.LimparReferencias(s.Revisao.Projeto).Count > 0) return;
        var quantos = limpezas.Count == 1 ? "1 campo Referência citava" : limpezas.Count + " campos Referência citavam";
        MostrarMensagem(InfoBarSeverity.Informational, "Referências ajustadas",
            quantos + " figuras ou itens excluídos; essas citações foram removidas. Desfazer volta o texto anterior.");
    }

    /// <summary>Aplica um comando pela fila. Devolve se ele correu até o fim sem recusa (6.1.0): false quando a fila saiu cedo (sem
    /// relatório, outra operação em andamento) ou a conferência recusou — quem valida uma edição na janela do grupo só limpa a pendência
    /// com true.</summary>
    internal Task<bool> AplicarAsync(Comando c) => ExecutarRevisaoAsync(s => s.Revisao.Testar(c), s => s.Revisao.Aplicar(c));

    /// <summary>A edição de um campo pelo host: a mesma rota do <c>editar</c> da página (Enter no A4). Numa linha de tabela, o comando
    /// vem de <see cref="ComandoDeEdicao"/>: a edição do valor (ou do limite) de um índice leva junto o recálculo da situação. Devolve
    /// se a edição entrou (veja <see cref="AplicarAsync"/>).</summary>
    internal Task<bool> EditarTextoAsync(string itemId, string campo, string texto) =>
        NaFilaDaRevisaoAsync(() => AplicarAsync(sessao?.Revisao.Projeto is { } pj ? ComandoDeEdicao(pj, itemId, campo, texto) : new DefinirCampo(itemId, campo, texto)));

    /// <summary>O que a última edição manual de uma linha de tabela recalculou (ou não conseguiu recalcular): vira o aviso ao fim do comando.</summary>
    EdicaoDeLinha? avisoRecalculo;

    /// <summary>O último aviso de recálculo mostrado (o roteiro confere).</summary>
    internal string? UltimoAvisoRecalculo { get; private set; }

    /// <summary>O comando da edição manual de um texto (correções 2026-11-16). Item: <see cref="DefinirCampo"/>. Linha de tabela: o
    /// número digitado sem unidade ganha a do original e, se o texto é o valor no projeto ou o limite de um índice com critério numérico,
    /// a situação e o texto da diferença são refeitos pelo editor, sem IA (<see cref="RecalculoLinha.AoEditar"/>), tudo num só Desfazer.
    /// O critério ilegível não é adivinhado: a edição entra sozinha e o aviso sugere «Rever com a IA».</summary>
    Comando ComandoDeEdicao(Projeto pj, string itemId, string campo, string texto)
    {
        if (itemId.StartsWith("grupo/", StringComparison.Ordinal) && TextosDoRelatorio?.GetValueOrDefault(campo) is { } membro)
            return new DefinirTextoDoModelo(campo, texto == membro.Original ? null : texto, membro.Visivel);
        if (itemId.StartsWith("modelo/", StringComparison.Ordinal) && TextosDoRelatorio?.GetValueOrDefault(itemId[7..]) is { } modelo)
            return new DefinirTextoDoModelo(itemId[7..], texto == modelo.Original ? null : texto, modelo.Visivel);
        if (FiguraParaPropriedades(pj, itemId) is { }) return EdicaoDeFigura(itemId, campo, texto);
        if (itemId == TabelasRevisao.ProtocoloCapa || !TabelasRevisao.EhLinha(itemId)) return new DefinirCampo(itemId, campo, texto);
        texto = IaRecalculoIndices.CompletarUnidade(texto, TabelasRevisao.TextoOriginal(pj, itemId, campo));
        if (!TabelasRevisao.Existe(pj, itemId)) return new DefinirCampo(itemId, campo, texto);
        var e = RecalculoLinha.AoEditar(pj, itemId, campo, texto);
        avisoRecalculo = e.Mensagem is null ? null : e;
        return e.Comando;
    }

    /// <summary>Depois de um comando: diz o que o editor recalculou (ou por que não recalculou) na linha editada à mão.</summary>
    void MostrarAvisoDeRecalculo()
    {
        if (avisoRecalculo is not { Mensagem: { } texto } e) return;
        avisoRecalculo = null;
        if (ultimosErros.Count > 0) return; // a edição foi recusada: o aviso de recusa já está na tela
        UltimoAvisoRecalculo = texto;
        if (e.Recalculado) MostrarMensagem(InfoBarSeverity.Success, "Linha recalculada", texto);
        else MostrarMensagem(InfoBarSeverity.Informational, "Situação não recalculada", texto);
    }

    // ---------- fila de comandos ----------

    // Uma fila só (FIFO) para tudo o que muda o relatório ou depende da tela composta: comandos da faixa e dos atalhos, comandos de
    // revisão (Propriedades, menus, edição no A4) e seleção pela lista. Nada é descartado por chegar durante outro: espera a vez e é
    // conferido de novo contra o projeto como está nessa hora. Quem já está na vez (um manipulador que chama AplicarAsync) não
    // espera de novo: a vez segue no fluxo assíncrono (AsyncLocal).
    readonly SemaphoreSlim fila = new(1, 1);
    static readonly AsyncLocal<bool> naVez = new();
    int naFila;

    async Task NaFilaAsync(Func<Task> acao, CancellationToken ct = default)
    {
        if (naVez.Value) { await acao(); return; }
        naFila++;
        try
        {
            await fila.WaitAsync(ct);
        }
        catch
        {
            naFila--;
            throw;
        }
        try
        {
            naVez.Value = true;
            await acao();
        }
        finally
        {
            naVez.Value = false;
            fila.Release();
            naFila--;
        }
    }

    /// <summary>Uma tarefa solta (fire-and-forget) iniciada de dentro de um comando da fila não herda a vez: o que ela puser na fila espera o comando
    /// atual terminar, em vez de rodar em paralelo com o próximo (a mudança do AsyncLocal fica só no fluxo desta tarefa).</summary>
    static void Soltar(Func<Task> tarefa)
    {
        _ = ForaDaVez(tarefa);
        static async Task ForaDaVez(Func<Task> t)
        {
            naVez.Value = false;
            await t();
        }
    }

    /// <summary><see cref="NaFilaAsync(Func{Task}, CancellationToken)"/> com resultado.</summary>
    async Task<T> NaFilaAsync<T>(Func<Task<T>> acao, CancellationToken ct = default)
    {
        T resultado = default!;
        // Corpo em bloco: com uma expressão, o lambda viraria Func<Task<T>> e chamaria esta mesma sobrecarga sem fim.
        Func<Task> semResultado = async () => { resultado = await acao(); };
        await NaFilaAsync(semResultado, ct);
        return resultado;
    }

    /// <summary>"«Excluir item» não está disponível agora: selecione um item…" — todo comando que não pode rodar diz por quê.</summary>
    void AvisarIndisponivel(string id)
    {
        var rotulo = RotuloDoComando(id);
        string motivo;
        if (id == ComandosApp.ArquivoImprimir)
        {
            // Imprimir vale em vários módulos: o motivo é o do módulo à vista (a dica do botão desabilitado).
            var porque = Faixa.Dica(id).Trim().TrimEnd('.');
            MostrarMensagem(InfoBarSeverity.Informational, "Comando indisponível", $"«{rotulo}» não está disponível agora: {(porque.Length > 0 ? char.ToLowerInvariant(porque[0]) + porque[1..] : "não há documento para imprimir")}.");
            return;
        }
        if (id.StartsWith("processos.", StringComparison.Ordinal) || id.StartsWith("despachos.", StringComparison.Ordinal))
        {
            MostrarMensagem(InfoBarSeverity.Informational, "Comando indisponível", $"«{rotulo}» não está disponível agora: {MotivoIndisponivelDasPastas(id)}.");
            return;
        }
        if (moduloAtual != Modulo.Relatorios)
        {
            var dica = Faixa.Dica(id).Trim();
            var explicacao = dica.Length > 0 ? dica : moduloAtual switch
            {
                Modulo.Correio => "Confira a pasta e a mensagem selecionadas.",
                Modulo.WhatsApp when NucleoWhatsApp is null => "Confira se o WhatsApp abriu e use Atualizar para tentar novamente.",
                _ => ""
            };
            MostrarMensagem(InfoBarSeverity.Informational, "Comando indisponível",
                $"«{rotulo}» não está disponível em {Modulos.Rotulo(moduloAtual)} neste momento." +
                (explicacao.Length == 0 ? "" : " " + explicacao));
            return;
        }
        if (!visualizacaoDisponivel) motivo = "a visualização ainda não está pronta";
        else if (ocupado) motivo = "aguarde a operação em andamento terminar";
        else if (sessao?.Atual is null) motivo = "abra ou importe um relatório";
        else if (sessao.SomenteLeitura && id is not (ComandosApp.ArquivoSalvarComo or ComandosApp.ArquivoExportarPdf)) motivo = "o relatório está aberto somente para leitura";
        else if (LinhaSelecionada is not null && id == ComandosApp.InicioExcluirRestaurar)
            motivo = "as linhas das tabelas não se excluem; edite os textos ou a situação";
        else if (ItemSelecionado is { Criado: true } && id == ComandosApp.InicioRestaurarOriginal)
            motivo = "o item foi criado na revisão e não tem original";
        else if (ItemSelecionado is null && LinhaSelecionada is null && (id.StartsWith("inicio.", StringComparison.Ordinal) && id is not (ComandosApp.InicioItemAnterior or ComandosApp.InicioItemProximo or ComandosApp.InicioProximoPendente or ComandosApp.InicioNovoItem)))
            motivo = "selecione um item nas folhas ou na lista de seções";
        else if (ItemSelecionado is { Incluido: false } && (id == ComandosApp.InicioEditarTexto || ComandosApp.SituacaoDoComando(id) is not null || id == ComandosApp.InicioSituacao))
            motivo = "o item selecionado está excluído (restaure-o antes)";
        else if (id == ComandosApp.EditarDesfazer) motivo = "não há nada para desfazer";
        else if (id == ComandosApp.EditarRefazer) motivo = "não há nada para refazer";
        else if (id == ComandosApp.ArquivoExportarPdf) motivo = Faixa.Dica(id);
        else motivo = "não há o que fazer com o relatório como está";
        MostrarMensagem(InfoBarSeverity.Informational, "Comando indisponível", $"«{rotulo}» não está disponível agora: {motivo}.");
    }

    string RotuloDoComando(string id)
    {
        if (RotulosForaDaFaixa.TryGetValue(id, out var r)) return r;
        // Ctrl+1 … Ctrl+5 (lista de atalhos): "Ir para Relatórios" etc.
        if (Modulos.DoComando(id) is { } m) return "Ir para " + Modulos.Rotulo(m);
        var f = Faixa.Rotulo(id);
        return f.Length > 0 ? f : Faixas.CartoesDaTelaInicial(moduloAtual).FirstOrDefault(c => c.Id == id)?.Rotulo ?? id;
    }

    static readonly IReadOnlyDictionary<string, string> RotulosForaDaFaixa = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        [ComandosApp.EditarDesfazer] = "Desfazer",
        [ComandosApp.EditarRefazer] = "Refazer",
        [ComandosApp.JanelaRegioes] = "Alternar entre faixa, painel, folhas e propriedades",
        [ComandosApp.PesquisaFocar] = "Pesquisar no app (ajustes, funções, arquivos, leis)",
        [ComandosApp.InicioItemAnterior] = "Item anterior",
        [ComandosApp.InicioItemProximo] = "Próximo item",
        [ComandosApp.InicioExcluirRestaurar] = "Excluir ou restaurar o item",
        [ComandosApp.ArquivoAbrir] = "Abrir relatório",
        [ComandosApp.ArquivoImportar] = "Importar análise da IA",
        [ComandosApp.ArquivoSalvar] = "Salvar relatório",
        [ComandosApp.ArquivoSalvarComo] = "Salvar relatório como",
        [ComandosApp.ArquivoImprimir] = "Imprimir ou salvar como PDF",
        // Fora da faixa de Despachos desde a auditoria 2026-11-28; ficam no menu da lista e no roteiro.
        [ComandosApp.DespachosAbrirPdf] = "Abrir PDF",
    };

    // Ao abrir outro relatório, a gravação do anterior pode ainda estar na fila.
    // Os dois podem ter campos com os mesmos identificadores, como capa/01.
    Task<bool> NaFilaDaRevisaoAsync(Func<Task<bool>> acao)
    {
        var origem = sessao;
        return NaFilaAsync(() =>
        {
            if (ReferenceEquals(origem, sessao)) return acao();
            ultimosErros.Clear();
            Recusar(["O relatório mudou antes da aplicação da edição. Confira o relatório aberto."]);
            return Task.FromResult(false);
        });
    }

    Task<bool> ExecutarHistoricoAsync(bool refazer) =>
        ExecutarRevisaoAsync(null, s => pendentes.AplicarHistorico(s.Revisao, grupoNaJanela, refazer));

    /// <summary><paramref name="testar"/>: o projeto como ficaria (null = não precisa testar: desfazer e refazer voltam a estados que já
    /// foram compostos); <paramref name="aplicar"/>: aplica e devolve o registro (null = nada mudou). Entra na fila: um comando que chega
    /// durante outro espera a vez e é testado contra o projeto de então.</summary>
    Task<bool> ExecutarRevisaoAsync(Func<SessaoEdicao, Projeto>? testar, Func<SessaoEdicao, RegistroHistorico?> aplicar) =>
        NaFilaDaRevisaoAsync(() => ExecutarNaVezAsync(testar, aplicar));

    /// <summary>Devolve se o comando correu até o fim sem recusa (6.1.0). As saídas cedo (sem relatório, outra operação em andamento)
    /// registram o motivo em <see cref="ultimosErros"/>, para quem só confere a lista também não as tomar por sucesso.</summary>
    async Task<bool> ExecutarNaVezAsync(Func<SessaoEdicao, Projeto>? testar, Func<SessaoEdicao, RegistroHistorico?> aplicar)
    {
        if (sessao is not { Atual: not null } s)
        {
            avisoRecalculo = null;
            ultimosErros.Clear();
            Recusar(["Nenhum relatório aberto."]);
            return false;
        }
        if (ocupado)
        {
            avisoRecalculo = null;
            // Abrir, importar ou exportar chamados fora da fila (o roteiro): a alteração não entra e a página volta ao estado do host.
            ultimosErros.Clear();
            Recusar(["Outra operação ainda está em andamento; tente de novo em seguida."]);
            await s.EnviarEstadoAsync();
            return false;
        }
        aplicando = true;
        ultimosErros.Clear();
        var estadoEnviado = false;
        try
        {
            if (s.SomenteLeitura) { Recusar([s.MotivoSomenteLeitura ?? "O relatório está aberto somente para leitura."]); return false; }
            var recompor = false;
            Preparado? preparado = null;
            try
            {
                // O texto de um campo em edição entra antes (como o Enter). Se o comando seguinte for recusado, a tela ainda é recomposta
                // com o texto aplicado: tela e modelo nunca ficam diferentes.
                recompor = await ConcluirEdicaoAbertaAsync(s) == true;
                if (testar is not null)
                {
                    var candidato = testar(s);
                    preparado = await Task.Run(() => s.Recompositor.Preparar(candidato));
                    // Inclui quem começou a digitar enquanto o candidato era preparado, inclusive ao restaurar o original.
                    pendentes.ConferirPendenciasDoMapa(s.Revisao.Projeto, candidato, grupoNaJanela);
                }
                var mapa = s.Revisao.Projeto.Mapa;
                if (aplicar(s) is not null) recompor = true; // sem efeito: o candidato é o projeto de agora e vale como preparado
                // Antes do próximo await, substitua as caixas antigas para que não recebam digitação na ficha nova.
                if (grupoNaJanela is MapaDoRelatorio.Linha or EdificacoesDoRelatorio.Linha && !ReferenceEquals(mapa, s.Revisao.Projeto.Mapa))
                    AtualizarPropriedades();
            }
            catch (ComandoRecusadoException e) { Recusar([e.Message]); preparado = null; }
            catch (RecomposicaoRecusadaException e) { Recusar(e.Erros); preparado = null; }
            if (!recompor) return ultimosErros.Count == 0;
            estadoEnviado = true; // a recomposição manda o estado do editor (no finally dela)
            var r = await s.RecomporAsync(preparado);
            MostrarRecomposicao(r);
            return ultimosErros.Count == 0;
        }
        catch (Exception e)
        {
            var texto = Erro(e);
            ultimosErros.Add(texto);
            // A alteração entrou no relatório e só a tela ficou para trás: o aviso de folhas desatualizadas (com Recompor) diz isso.
            if (s.Desatualizada) MostrarMensagem(InfoBarSeverity.Error, "As folhas não foram recompostas", texto + ". A alteração foi aplicada ao relatório; use Recompor.");
            else MostrarMensagem(InfoBarSeverity.Error, "Não foi possível aplicar a alteração", texto);
            // Com a alteração aplicada e só a tela para trás, a remontagem da janela já tira a pendência (o texto é o gravado).
            return false;
        }
        finally
        {
            if (!estadoEnviado) await s.EnviarEstadoAsync();
            aplicando = false;
            AtualizarPaineis();
            AtualizarComandos();
            MostrarAvisoDeRecalculo();
        }
    }

    /// <summary>Campo em edição no A4: conclui antes (como o Enter) e aplica o texto, sem recompor ainda. Devolve true se mudou o projeto,
    /// false se havia edição mas nada mudou (texto igual ou recusado: a página espera o estado do editor) e null se não havia edição.</summary>
    async Task<bool?> ConcluirEdicaoAbertaAsync(SessaoEdicao s)
    {
        edicaoRecusada = null;
        if (documento is null) return null;
        JsonElement d;
        try { d = await documento.ChamarAsync("concluirEdicao", new { }, LimiteTela); }
        catch (Exception e) { Debug.WriteLine("[concluirEdicao] " + e.Message); return null; }
        if (!d.TryGetProperty("ref", out var rf) || rf.GetString() is not { } item
            || !d.TryGetProperty("campo", out var cp) || cp.GetString() is not { } campo
            || !d.TryGetProperty("texto", out var tx) || tx.GetString() is not { } texto)
            return null; // semEdicao
        var c = ComandoDeEdicao(s.Revisao.Projeto, item, campo, texto);
        try
        {
            var candidato = s.Revisao.Testar(c);
            await Task.Run(() => s.Recompositor.Preparar(candidato));
            return s.Revisao.Aplicar(c) is not null;
        }
        catch (ComandoRecusadoException e) { ultimosErros.Add(e.Message); edicaoRecusada = (item, campo, texto); }
        catch (RecomposicaoRecusadaException e) { ultimosErros.AddRange(e.Erros); edicaoRecusada = (item, campo, texto); }
        avisoRecalculo = null; // recusada: nada foi recalculado
        return false;
    }

    /// <summary>O texto de um campo em edição que a conferência recusou ao concluir antes de fechar, com o motivo.</summary>
    internal sealed record RecusaDeEdicao(string Item, string Campo, string Texto, string Motivo);

    /// <summary>Salvar, Exportar, Fechar (e Abrir outro, que fecha) concluem antes o campo em edição no A4, como o Enter: o texto digitado
    /// entra no relatório e a tela é recomposta; o arquivo e o PDF nunca saem sem ele. Recusado pela conferência: o aviso de sempre e a
    /// página volta ao texto anterior. Recomposição que falha: a sessão fica desatualizada (exportar recusa até recompor). Devolve a recusa (o
    /// texto e o motivo) quando a conferência não aceitou o campo em edição: quem fecha o relatório pergunta antes de deixar o texto para trás;
    /// null = nada a dizer (sem edição, texto igual ou aplicado).</summary>
    async Task<RecusaDeEdicao?> ConcluirEdicaoAntesAsync(SessaoEdicao s)
    {
        VoltouNasPendencias = false;   // a resposta de uma pergunta antiga não vale para este comando
        if (s.SomenteLeitura || s.Atual is null || ocupado || !ReferenceEquals(sessao, s)) return null;
        ultimosErros.Clear();
        // 28/11/2026: as edições não validadas da janela do grupo são perguntadas antes (a folha não edita mais).
        var (daJanela, recusaDaJanela) = await AplicarPendenciasNaVezAsync(s);
        var mudou = await ConcluirEdicaoAbertaAsync(s);
        if (daJanela && mudou is null) mudou = true;
        if (mudou is null && recusaDaJanela is null) return null;
        try
        {
            if (recusaDaJanela is not null)
            {
                MostrarMensagem(InfoBarSeverity.Warning, "A alteração não foi aplicada", string.Join(Environment.NewLine, ultimosErros.Distinct().Take(8)));
                if (mudou == true) MostrarRecomposicao(await s.RecomporAsync());
                return recusaDaJanela;
            }
            if (mudou == false)
            {
                var recusa = edicaoRecusada is var (item, campo, texto) && ultimosErros.Count > 0
                    ? new RecusaDeEdicao(item, campo, texto, string.Join(" ", ultimosErros.Distinct().Take(3)))
                    : null;
                if (ultimosErros.Count > 0) Recusar(ultimosErros.ToList());
                await s.EnviarEstadoAsync();
                return recusa;
            }
            var r = await s.RecomporAsync();
            MostrarRecomposicao(r);
        }
        catch (Exception e)
        {
            ultimosErros.Add(Erro(e));
            MostrarMensagem(InfoBarSeverity.Error, "Não foi possível aplicar a alteração", Erro(e));
        }
        finally
        {
            AtualizarPaineis();
            AtualizarComandos();
            MostrarAvisoDeRecalculo();
        }
        return null;
    }

    /// <summary>"Voltar à edição": o campo volta a ser editado no A4 com o texto que a conferência recusou (a página já voltou ao anterior).</summary>
    async Task DevolverEdicaoAsync(RecusaDeEdicao r)
    {
        if (documento is null || sessao is null || !Editavel) return;
        // A janela do grupo volta com o texto recusado na caixa, ainda pendente (28/11/2026).
        if (selecionado != r.Item && (sessao.Revisao.Projeto.Item(r.Item) is not null || TabelasRevisao.EhLinha(r.Item))) await SelecionarAsync(r.Item);
        AbrirJanelaGrupo(r.Campo);
        if (CaixaDaJanela(r.Campo) is { } caixa && caixa.Text != r.Texto) caixa.Text = r.Texto;
    }

    /// <summary>"Recompor" do aviso de folhas desatualizadas: compõe de novo o relatório como está (a alteração já foi aplicada). true = a tela
    /// voltou a mostrar o relatório atual (e a exportação volta a valer).</summary>
    internal async Task<bool> RecomporDesatualizadaAsync()
    {
        if (sessao is not { Atual: not null } s || ocupado) return false;
        try
        {
            var r = await s.RecomporAsync();
            MostrarRecomposicao(r);
            return true;
        }
        catch (Exception e)
        {
            MostrarMensagem(InfoBarSeverity.Error, "Não foi possível recompor", Erro(e));
            return false;
        }
        finally
        {
            AtualizarPaineis();
            AtualizarComandos();
        }
    }

    void Recusar(IReadOnlyList<string> erros)
    {
        ultimosErros.AddRange(erros);
        MostrarMensagem(InfoBarSeverity.Warning, "A alteração não foi aplicada", string.Join(Environment.NewLine, erros.Distinct().Take(8)));
    }

    // ---------- seleção e navegação entre itens ----------

    /// <summary>Seleciona o item (null = nenhum): nas folhas (com rolagem, se ele está incluído), nas Propriedades e na faixa.</summary>
    internal async Task SelecionarAsync(string? itemId)
    {
        // Revisão final: trocar de grupo por qualquer caminho (lista, Alt+↑/↓, Próximo pendente, etiqueta, excluídos) pergunta antes pelas
        // edições não validadas da janela; "Voltar" mantém o grupo.
        if ((itemId != selecionado || textoModeloSelecionado is not null || figuraSelecionada is not null) && !await ResolverPendenciasAsync()) return;
        textoModeloSelecionado = figuraSelecionada = null;
        if (sessao is not { } s) return;
        var it = itemId is null ? null : s.Revisao.Projeto.Item(itemId);
        var linha = itemId is not null && TabelasRevisao.Existe(s.Revisao.Projeto, itemId);
        if (itemId is not null && it is null && !linha) throw new ArgumentException("O item não existe no relatório.", nameof(itemId));
        if (itemId != selecionado) ultimoCampo = null;
        selecionado = itemId;
        s.Selecao = itemId;
        MarcarSelecionadoNaLista();
        AtualizarPropriedades();
        AtualizarComandos();
        if (documento is null || s.Atual is null) return;
        try
        {
            if (it is { Incluido: true } || linha) await documento.ChamarAsync("selecionar", new { @ref = itemId, rolar = true }, LimiteTela);
            else await documento.ChamarAsync("selecionar", new { @ref = (string?)null, rolar = false }, LimiteTela);
        }
        catch (ErroWebException e) { Debug.WriteLine("[selecionar] " + e.Codigo); }
    }

    /// <summary>◂ Item / Item ▸ (Alt+↑/↓): o incluído anterior ou seguinte ao selecionado (de um excluído, pela posição dele).</summary>
    async Task IrParaItemAsync(int passo)
    {
        if (sessao?.Atual is null) return;
        var p = sessao.Revisao.Projeto;
        var incluidos = p.Incluidos;
        if (incluidos.Count == 0) return;
        ItemRevisao? alvo;
        if (ItemSelecionado is not { } atual) alvo = passo > 0 ? incluidos[0] : incluidos[^1];
        else if (passo > 0) alvo = incluidos.FirstOrDefault(i => i.Ordem > atual.Ordem) ?? (atual.Incluido ? null : incluidos[^1]);
        else alvo = incluidos.LastOrDefault(i => i.Ordem < atual.Ordem) ?? (atual.Incluido ? null : incluidos[0]);
        if (alvo is not null) await SelecionarAsync(alvo.Id);
    }

    async Task ProximoPendenteAsync()
    {
        if (sessao?.Atual is null) return;
        var id = Pendencias.Proximo(sessao.Revisao.Projeto, selecionado);
        if (id is null)
        {
            MostrarMensagem(InfoBarSeverity.Success, "Nada pendente", "Nenhum item incluído tem situação diferente de ATENDE.");
            return;
        }
        await SelecionarAsync(id);
    }

    // ---------- novo item ----------

    /// <summary>O id do último item criado por «Novo item» (o roteiro confere).</summary>
    internal string? UltimoItemCriado { get; private set; }

    /// <summary>«Novo item» (correções 2026-11-16): cria um item de análise logo depois do item selecionado (sem item selecionado, no
    /// fim), com os mesmos campos dos outros e os textos de <see cref="ItemNovo"/> para trocar. É um comando como os demais: entra no
    /// histórico, Desfazer o tira, vai para o .rpmvni, o PDF e o resumo. Depois de criado, fica selecionado, com as Propriedades abertas.</summary>
    internal async Task NovoItemAsync()
    {
        if (sessao is not { Revisao.Projeto: { } p } s) return;
        if (!Editavel) { AvisarIndisponivel(ComandosApp.InicioNovoItem); return; }
        if (!await ResolverPendenciasAsync()) return;
        string id;
        using (var rng = System.Security.Cryptography.RandomNumberGenerator.Create())
            do id = IdItem.Novo(DateTimeOffset.UtcNow, rng); while (p.Item(id) is not null);
        var depois = ItemSelecionado?.Id;
        await AplicarAsync(new CriarItem(id, depois));
        if (!ReferenceEquals(sessao, s) || p.Item(id) is null) return;   // recusado: o aviso já está na tela
        UltimoItemCriado = id;
        await TentarAsync(() => SelecionarAsync(id));
        AbrirJanelaGrupo("titulo");
        MostrarMensagem(InfoBarSeverity.Success, "Novo item",
            $"ITEM {p.NumeroAtual(id):00} criado{(depois is null ? " no fim do relatório" : "")}. Preencha o título, a situação e os textos na janela do item. "
            + "Enquanto houver campos por preencher, o relatório fica em rascunho. Desfazer tira o item.");
    }

    // ---------- edição: só na janela do grupo (28/11/2026) ----------

    /// <summary>Editar texto / F2: abre a janela do grupo selecionado com o foco no último campo clicado (ou na verificação). A folha não
    /// é mais editável: toda edição passa pela janela.</summary>
    Task EditarSelecionadoAsync()
    {
        if (!Editavel) { AvisarIndisponivel(ComandosApp.InicioEditarTexto); return Task.CompletedTask; }
        if (ItemSelecionado is not null) AbrirJanelaGrupo(ultimoCampo ?? "verificacao");
        else if (LinhaSelecionada is { } linha) AbrirJanelaGrupo(ultimoCampo ?? TabelasRevisao.CampoPadrao(linha));
        else if (figuraSelecionada is not null || textoModeloSelecionado is not null)
            AbrirJanelaGrupo(ultimoCampo ?? camposNoPainel.Keys.FirstOrDefault());
        return Task.CompletedTask;
    }

    /// <summary>Duplo clique (ou Enter) num campo da folha: seleciona o grupo e abre a janela com o foco nesse campo.</summary>
    async Task AbrirJanelaNoCampoAsync(string itemId, string campo)
    {
        if (sessao is null) return;
        if (selecionado != itemId && !await ResolverPendenciasAsync()) return;
        if (selecionado != itemId) await SelecionarAsync(itemId);
        if (selecionado != itemId) return;
        ultimoCampo = campo;
        AbrirJanelaGrupo(campo);
    }

    // ---------- mensagens de interação da página ----------

    /// <summary>Eventos de interação da página (id <c>evento-N</c>; as respostas às chamadas do host não passam por aqui).</summary>
    async Task AoEventoDaPaginaAsync(MensagemWeb m)
    {
        var d = m.Dados;
        string? Texto(string nome) => d.TryGetProperty(nome, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
        double Numero(string nome) => d.TryGetProperty(nome, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : 0;
        switch (m.Tipo)
        {
            case "menuContexto":
            case "selecionado":
            {
                // Os dois cliques selecionam o mesmo grupo. No botão direito, Editar abre a janela pelo menu.
                if (sessao is not { } origem) break;
                var menu = m.Tipo == "menuContexto";
                var refClicado = Texto("ref");
                var campoClicado = Texto("campo");
                var modelo = campoClicado is null ? Texto("textoModelo") : null;
                var grupo = GrupoDoClique(refClicado, modelo);
                if (grupo != grupoNaJanela && !await ResolverPendenciasAsync())
                {
                    if (ReferenceEquals(sessao, origem)) await origem.EnviarEstadoAsync();
                    break;
                }
                if (!ReferenceEquals(sessao, origem)) break;
                if (modelo is not null && TextosDoRelatorio?.ContainsKey(modelo) == true && FiguraDoRef(refClicado) is null)
                {
                    // A capa e a localização têm editores próprios, inclusive para os textos do modelo.
                    if (grupo == TabelasRevisao.ProtocoloCapa || grupo == MapaDoRelatorio.Linha)
                        SelecionadoNaPagina(grupo, null);
                    else SelecionarTextoDoModelo(modelo, focar: !menu);
                }
                else SelecionadoNaPagina(refClicado, campoClicado);
                if (menu)
                {
                    if (HaGrupoParaJanela) MostrarMenuContexto(new Point(Numero("x"), Numero("y")));
                }
                else if (selecionado is not null || figuraSelecionada is not null) AbrirJanelaGrupo(campoClicado);
                break;
            }
            case "pedirEdicao":
                if (Texto("ref") is { } r && Texto("campo") is { } c) await NaFilaAsync(() => AbrirJanelaNoCampoAsync(r, c));
                else if (FiguraDoRef(Texto("ref")) is { } fig) AbrirEditorFigura(fig); // duplo clique numa figura (Etapa 4)
                break;
            case "editar":
                if (sessao is null) break;
                // Chegando durante outro comando, a edição espera a vez na fila (nunca é descartada).
                if (Texto("ref") is { } item && Texto("campo") is { } campo && Texto("texto") is { } texto)
                    await EditarTextoAsync(item, campo, texto);
                else await sessao.EnviarEstadoAsync(); // mensagem incompleta: a página espera o estado
                break;
            case "edicaoCancelada":
                if (sessao is not null) await NaFilaAsync(() => sessao?.EnviarEstadoAsync() ?? Task.CompletedTask);
                break;
            case "atalho":
                // Uma mensagem da WebView pode chegar após a navegação para outro módulo ou para o formulário.
                if (NaTelaDasFolhas && Texto("tecla") is { } tecla && Atalhos.Comando(tecla) is { } id) await ExecutarComandoAsync(id);
                break;
            case "excluidoClicado":
                if (Texto("id") is { } excl) MostrarFlyoutExcluido(excl, new Point(Numero("x"), Numero("y")));
                break;
        }
    }

    void SelecionadoNaPagina(string? @ref, string? campo)
    {
        if (sessao is not { } s) return;
        textoModeloSelecionado = null;
        figuraSelecionada = FiguraDoRef(@ref); // clique numa figura (Etapa 4)
        if (@ref is not null && s.Revisao.Projeto.Item(@ref) is null && !TabelasRevisao.Existe(s.Revisao.Projeto, @ref)) @ref = null;
        selecionado = @ref;
        ultimoCampo = @ref is null ? null : campo;
        s.Selecao = @ref;
        MarcarSelecionadoNaLista();
        AtualizarPropriedades();
        AtualizarComandos();
    }

    /// <summary>Menu de contexto de um item nas folhas, com comandos de visualização e revisão.</summary>
    void MostrarMenuContexto(Point ponto)
    {
        if (LinhaSelecionada is { } linha) { MostrarMenuContextoLinha(linha, ponto); return; }
        if (textoModeloSelecionado is not null || figuraSelecionada is not null)
        {
            var grupo = PartesDoMotor.CriarMenu();
            AdicionarVisualizacaoAoMenu(grupo);
            grupo.Items.Add(ItemDoMenu("Editar texto", Glifos.Editar, ComandosApp.InicioEditarTexto));
            if (figuraSelecionada is not null)
                grupo.Items.Add(ItemDoMenu("Editar figura", Glifos.Editar, ComandosApp.FigurasEditar));
            UltimoMenuContexto = grupo;
            grupo.ShowAt(R.Navegador, new FlyoutShowOptions { Position = ponto });
            return;
        }
        if (ItemSelecionado is not { } it) return;
        var menu = PartesDoMotor.CriarMenu();
        var situacao = new MenuFlyoutSubItem { Text = "Situação", Icon = new FontIcon { Glyph = Glifos.Situacao, Style = (Microsoft.UI.Xaml.Style)Microsoft.UI.Xaml.Application.Current.Resources["PmvniIconeAcao"] }, IsEnabled = Faixa.Habilitado(ComandosApp.InicioSituacao) };
        Dicas.AplicarComando(situacao, ComandosApp.InicioSituacao, situacao.Text);
        var efetiva = SituacaoEfetiva(it);
        foreach (var c in Faixas.OrdemSituacoes)
        {
            var id = ComandosApp.ComandoDaSituacao(c);
            var i = new ToggleMenuFlyoutItem { Text = Situacoes.Sit[c].Texto, IsChecked = c == efetiva, IsEnabled = Faixa.Habilitado(id) };
            Dicas.AplicarComando(i, id, i.Text);
            i.Click += async (_, _) => await ExecutarComandoAsync(id);
            situacao.Items.Add(i);
        }
        AdicionarVisualizacaoAoMenu(menu);
        menu.Items.Add(situacao);
        menu.Items.Add(ItemDoMenu("Editar…", Glifos.Editar, ComandosApp.InicioEditarTexto));
        menu.Items.Add(ItemDoMenu("Novo item abaixo", Glifos.NovoItem, ComandosApp.InicioNovoItem));
        if (it.Incluido) menu.Items.Add(new MenuFlyoutSeparator());
        menu.Items.Add(ItemDoMenu(it.Incluido ? "Excluir item" : "Restaurar item", it.Incluido ? Glifos.Excluir : Glifos.Restaurar, ComandosApp.InicioExcluirRestaurar));
        UltimoMenuContexto = menu;
        menu.ShowAt(R.Navegador, new FlyoutShowOptions { Position = ponto });
    }

    /// <summary>Clique na etiqueta de situação de um item da lista de seções (correções 2026-11-15): seleciona o item e abre, junto da
    /// etiqueta, o menu das situações (a atual marcada). A escolha segue o mesmo caminho da faixa e do botão direito.</summary>
    async Task MostrarMenuDaEtiquetaAsync(ItemNavegacao item, FrameworkElement alvo)
    {
        if (item.Ref is not { } id || sessao?.Revisao.Projeto.Item(id) is null) return;
        await NaFilaAsync(() => TentarAsync(() => SelecionarAsync(id)));
        if (ItemSelecionado is not { } it || it.Id != id) return;
        var menu = PartesDoMotor.CriarMenu(FlyoutPlacementMode.BottomEdgeAlignedRight);
        var efetiva = SituacaoEfetiva(it);
        foreach (var c in Faixas.OrdemSituacoes)
        {
            var comando = ComandosApp.ComandoDaSituacao(c);
            var i = new ToggleMenuFlyoutItem { Text = Situacoes.Sit[c].Texto, IsChecked = c == efetiva, IsEnabled = Faixa.Habilitado(comando) };
            Dicas.AplicarComando(i, comando, i.Text);
            var codigo = c;
            i.Click += async (_, _) => await MudarSituacaoPelaEtiquetaAsync(id, codigo);
            menu.Items.Add(i);
        }
        UltimoMenuEtiqueta = menu;
        menu.ShowAt(alvo);
    }

    /// <summary>A situação escolhida no menu da etiqueta: o comando da faixa (<see cref="DefinirSituacao"/>, com histórico e desfazer).
    /// A justificativa não é exigida (28/11/2026).</summary>
    internal async Task MudarSituacaoPelaEtiquetaAsync(string itemId, string codigo)
    {
        if (selecionado != itemId) await NaFilaAsync(() => TentarAsync(() => SelecionarAsync(itemId)));
        if (ItemSelecionado is not { } it || it.Id != itemId || SituacaoEfetiva(it) == codigo) return;
        await ExecutarComandoAsync(ComandosApp.ComandoDaSituacao(codigo));
    }

    /// <summary>A etiqueta de situação da janela do grupo: o menu das situações (a atual marcada); a escolha segue o caminho da faixa
    /// (vale para item e linha de tabela, que é o que está selecionado).</summary>
    void MostrarMenuDaSituacaoDaJanela()
    {
        if (sessao?.Revisao.Projeto is not { } p) return;
        var efetiva = LinhaSelecionada is { } linha ? TabelasRevisao.SituacaoDeItem(TabelasRevisao.SituacaoEfetiva(p, linha))
            : ItemSelecionado is { } it ? SituacaoEfetiva(it) : null;
        var menu = PartesDoMotor.CriarMenu(FlyoutPlacementMode.BottomEdgeAlignedLeft);
        foreach (var c in Faixas.OrdemSituacoes)
        {
            var comando = ComandosApp.ComandoDaSituacao(c);
            var i = new ToggleMenuFlyoutItem { Text = Situacoes.Sit[c].Texto, IsChecked = c == efetiva, IsEnabled = Editavel && Faixa.Habilitado(comando) };
            Dicas.AplicarComando(i, comando, i.Text);
            i.Click += async (_, _) => await ExecutarComandoAsync(comando);
            menu.Items.Add(i);
        }
        UltimoMenuEtiqueta = menu;
        menu.ShowAt(R.PropSituacao);
    }


    /// <summary>Botão direito sobre uma linha de tabela: Situação ▸ (a justificativa não é exigida),
    /// Editar texto, Restaurar original, Original ⇄, Propriedades. A linha não se exclui.</summary>
    void MostrarMenuContextoLinha(string linha, Point ponto)
    {
        var menu = PartesDoMotor.CriarMenu();
        var situacao = new MenuFlyoutSubItem { Text = "Situação", Icon = new FontIcon { Glyph = Glifos.Situacao, Style = (Microsoft.UI.Xaml.Style)Microsoft.UI.Xaml.Application.Current.Resources["PmvniIconeAcao"] }, IsEnabled = Faixa.Habilitado(ComandosApp.InicioSituacao) };
        Dicas.AplicarComando(situacao, ComandosApp.InicioSituacao, situacao.Text);
        var efetiva = TabelasRevisao.SituacaoDeItem(TabelasRevisao.SituacaoEfetiva(sessao!.Revisao.Projeto, linha));
        foreach (var c in Faixas.OrdemSituacoes)
        {
            var id = ComandosApp.ComandoDaSituacao(c);
            var i = new ToggleMenuFlyoutItem { Text = Situacoes.Sit[c].Texto, IsChecked = c == efetiva, IsEnabled = Faixa.Habilitado(id) };
            Dicas.AplicarComando(i, id, i.Text);
            i.Click += async (_, _) => await ExecutarComandoAsync(id);
            situacao.Items.Add(i);
        }
        AdicionarVisualizacaoAoMenu(menu);
        if (LinhaComSituacao(linha)) menu.Items.Add(situacao);
        menu.Items.Add(ItemDoMenu("Editar…", Glifos.Editar, ComandosApp.InicioEditarTexto));
        menu.Items.Add(new MenuFlyoutSeparator());
        menu.Items.Add(ItemDoMenu("Restaurar original", Glifos.Desfazer, ComandosApp.InicioRestaurarOriginal));
        UltimoMenuContexto = menu;
        menu.ShowAt(R.Navegador, new FlyoutShowOptions { Position = ponto });
    }

    void AdicionarVisualizacaoAoMenu(MenuFlyout menu)
    {
        var original = new ToggleMenuFlyoutItem
        {
            Text = "Original", Icon = new FontIcon { Glyph = Glifos.Original, Style = (Microsoft.UI.Xaml.Style)Microsoft.UI.Xaml.Application.Current.Resources["PmvniIconeAcao"] },
            IsChecked = mostrarOriginal, IsEnabled = Faixa.Habilitado(ComandosApp.InicioOriginal),
        };
        original.Click += async (_, _) => await ExecutarComandoAsync(ComandosApp.InicioOriginal);
        Dicas.AplicarComando(original, ComandosApp.InicioOriginal, original.Text);
        menu.Items.Add(original);
        menu.Items.Add(new MenuFlyoutSeparator());
    }

    MenuFlyoutItem ItemDoMenu(string texto, string glifo, string id)
    {
        var i = new MenuFlyoutItem { Text = texto, Icon = new FontIcon { Glyph = glifo, Style = (Microsoft.UI.Xaml.Style)Microsoft.UI.Xaml.Application.Current.Resources["PmvniIconeAcao"] }, IsEnabled = Faixa.Habilitado(id) };
        Dicas.AplicarComando(i, id, i.Text);
        if (Atalhos.Tecla(id) is { } t)
        {
            i.KeyboardAcceleratorTextOverride = Atalhos.Legivel(t);
            // A raiz e as folhas já tratam a mesma tecla fora do item de menu.
            foreach (var (mods, tecla) in Teclas(t))
                i.KeyboardAccelerators.Add(new KeyboardAccelerator { Modifiers = mods, Key = tecla, ScopeOwner = i });
        }
        i.Click += async (_, _) => await ExecutarComandoAsync(id);
        return i;
    }

    /// <summary>Clique na marca "ITEM EXCLUÍDO NN": o título do item excluído e Restaurar.</summary>
    void MostrarFlyoutExcluido(string id, Point ponto)
    {
        if (id.StartsWith(SessaoEdicao.PrefixoFiguraOculta, StringComparison.Ordinal)
            || id.StartsWith(SessaoEdicao.PrefixoCampoOculto, StringComparison.Ordinal)) { MostrarFlyoutOculto(id, ponto); return; }
        if (sessao?.Revisao.Projeto is not { } p || p.Item(id) is not { Incluido: false } it) return;
        var painel = new StackPanel { Spacing = 8, MaxWidth = 300 };
        painel.Children.Add(new TextBlock { Text = it.Criado ? "Item novo excluído" : $"Item {it.NumeroOriginal:00} excluído", Style = (Style)Application.Current.Resources["PmvniAjusteTitulo"] });
        painel.Children.Add(CartoesDePainel.Apoio(DadosEfetivos.TextoEfetivo(p, it, "titulo") ?? "(sem título)"));
        var restaurar = new Button { Content = "Restaurar item", IsEnabled = Editavel };
        IconeDeAcao.SetGlifo(restaurar, Glifos.Restaurar);
        Dicas.Aplicar(restaurar, "Restaurar item", "Traz este item excluído de volta para o relatório.", motivo: Editavel ? null : MotivoRevisaoIndisponivel());
        var flyout = PartesDoMotor.CriarFlyout(painel);
        restaurar.Click += async (_, _) => { flyout.Hide(); await TentarAsync(() => AplicarAsync(new Restaurar(id))); };
        painel.Children.Add(restaurar);
        UltimoFlyoutExcluido = flyout;
        flyout.ShowAt(R.Navegador, new FlyoutShowOptions { Position = ponto });
        _ = NaFilaAsync(() => TentarAsync(() => SelecionarAsync(id)));
    }

    /// <summary>2026-11-29: a etiqueta "FIGURA OCULTA NN" ou "CAMPO OCULTO" foi clicada: diz o que está fora do relatório e oferece
    /// mostrar de novo.</summary>
    void MostrarFlyoutOculto(string id, Point ponto)
    {
        if (sessao?.Revisao.Projeto is not { } p) return;
        string titulo, apoio, acao;
        Comando comando;
        if (id.StartsWith(SessaoEdicao.PrefixoFiguraOculta, StringComparison.Ordinal))
        {
            var figura = id[SessaoEdicao.PrefixoFiguraOculta.Length..];
            var figuras = p.Figuras ?? [];
            var i = figuras.FindIndex(f => f.Id == figura);
            if (i < 0 || figuras[i].Incluida) return;
            titulo = $"Figura {i + 1:00} fora do relatório";
            apoio = figuras[i].TextoBase("titulo") is { Length: > 0 } t ? t : figuras[i].TextoBase("prancha");
            acao = "Mostrar no relatório";
            comando = new RestaurarFigura(figura);
        }
        else
        {
            var resto = id[SessaoEdicao.PrefixoCampoOculto.Length..];
            var corte = resto.LastIndexOf('|');
            if (corte <= 0) return;
            var (alvo, campo) = (resto[..corte], resto[(corte + 1)..]);
            titulo = $"Campo “{SessaoEdicao.NomeDoCampo(campo)}” oculto";
            apoio = "Este campo não aparece no relatório.";
            acao = "Mostrar o campo";
            comando = new DefinirVisibilidadeDoCampo(alvo, campo, true);
        }
        var painel = new StackPanel { Spacing = 8, MaxWidth = 300 };
        painel.Children.Add(new TextBlock { Text = titulo, Style = (Style)Application.Current.Resources["PmvniAjusteTitulo"] });
        if (apoio.Length > 0) painel.Children.Add(CartoesDePainel.Apoio(apoio));
        var mostrar = new Button { Content = acao, IsEnabled = Editavel };
        IconeDeAcao.SetGlifo(mostrar, Glifos.Restaurar);
        var flyout = PartesDoMotor.CriarFlyout(painel);
        mostrar.Click += async (_, _) => { flyout.Hide(); await TentarAsync(() => AplicarAsync(comando)); };
        painel.Children.Add(mostrar);
        UltimoFlyoutExcluido = flyout;
        flyout.ShowAt(R.Navegador, new FlyoutShowOptions { Position = ponto });
    }

    // ---------- Revisão e Exibir ----------

    async Task AlternarMarcasAsync()
    {
        ajustes.MarcasRevisao = !ajustes.MarcasRevisao;
        SalvarAjustes();
        AtualizarComandos();
        SincronizarAjustes();   // a chave da página Ajustes acompanha a faixa (o primeiro clique nela volta a valer)
        if (sessao is { Atual: not null } s) await s.EnviarEstadoAsync();
    }

    /// <summary>A Conferência mostra as pendências do rascunho e os avisos sobre citações literais.</summary>
    internal string TextoConferencia()
    {
        if (sessao?.Atual is not { } r) return "Nenhum relatório aberto.";
        var p = sessao.Revisao.Projeto;
        var erros = r.Preparado.ErrosFinais.Distinct().ToList();
        // Tarefa 16: as citações a itens excluídos agora estão nos erros (ReferenciasCruzadas); aqui ficam só os avisos.
        var avisos = ConferenciaRevisao.Avisos(p).Distinct().ToList();
        var sb = new StringBuilder();
        if (erros.Count == 0 && avisos.Count == 0) return "A conferência não encontrou pendências nem avisos.";
        sb.AppendLine(erros.Count == 0 ? "Nenhuma pendência encontrada." : $"Pendências do rascunho ({erros.Count})");
        foreach (var e in erros) sb.AppendLine("• " + e);
        if (avisos.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine($"Avisos ({avisos.Count})");
            foreach (var a in avisos) sb.AppendLine("• " + a);
        }
        return sb.ToString().TrimEnd();
    }

    /// <summary>F6: faixa → painel lateral → folhas → janela do grupo (só as regiões visíveis), a partir de onde o foco está.</summary>
    async Task AlternarRegiaoAsync()
    {
        var regioes = new List<FrameworkElement> { Faixa };
        if (R.TextoVazio.Visibility == Visibility.Visible) regioes.Add(R.TextoVazio);
        else if (PainelVisivel) regioes.Add(R.PainelNavegacao);
        if (sessao?.Atual is not null) regioes.Add(R.Navegador);
        if (PropriedadesVisivel) regioes.Add(R.JanelaGrupo);
        var foco = Raiz.XamlRoot is null ? null : FocusManager.GetFocusedElement(Raiz.XamlRoot) as DependencyObject;
        var atual = regioes.FindIndex(r => Contem(r, foco));
        var proxima = regioes[(atual + 1) % regioes.Count];
        if (ReferenceEquals(proxima, R.Navegador)) { FocoWeb.Tentar(R.Navegador, FocusState.Keyboard); return; }
        if (FocusManager.FindFirstFocusableElement(proxima) is { } alvo) await FocusManager.TryFocusAsync(alvo, FocusState.Keyboard);
    }

    static bool Contem(DependencyObject regiao, DependencyObject? e)
    {
        for (; e is not null; e = VisualTreeHelper.GetParent(e)) if (ReferenceEquals(e, regiao)) return true;
        return false;
    }

    /// <summary>Caixa de texto com o foco: Delete, Ctrl+Z e Ctrl+Y são dela; Alt+↑/↓ numa lista de opções também.</summary>
    bool TeclaDoControleComFoco(string id)
    {
        var foco = Raiz.XamlRoot is null ? null : FocusManager.GetFocusedElement(Raiz.XamlRoot);
        if (moduloAtual == Modulo.Correio && id == ComandosApp.PesquisaFocar && foco is RichEditBox) return true;
        if (foco is TextBox or PasswordBox or RichEditBox or AutoSuggestBox)
            return id is ComandosApp.InicioExcluirRestaurar or ComandosApp.EditarDesfazer or ComandosApp.EditarRefazer
                or ComandosApp.LegislacaoCopiar or ComandosApp.LegislacaoCopiarCitacao
                or ComandosApp.CadEditarExcluir or ComandosApp.CadEditarDesfazer or ComandosApp.CadEditarRefazer;
        if (foco is ComboBox) return id is ComandosApp.InicioItemAnterior or ComandosApp.InicioItemProximo;
        return false;
    }

    // ---------- painéis ----------

    void AtualizarPaineis()
    {
        if (fechada) return;
        MontarSecoes();
        MontarExcluidos();
        MontarHistorico();
        AtualizarPropriedades();
    }

    void LimparPaineis()
    {
        selecionado = ultimoCampo = itemNasPropriedades = figuraSelecionada = null;
        textoModeloSelecionado = null;
        mostrarOriginal = false;
        navegacaoCompleta = [];
        somenteAlterados = false;
        filtroSituacao = FiltroSituacao.Todos;
        secoesRecolhidas.Clear();
        R.CaixaFiltroSecoes.Text = "";
        R.AbasPainel.SelectedItem = R.AbaSecoes;
        pendentes.Limpar(); // Impede que a troca do grupo guarde novamente uma edição do relatório anterior.
        pendentes.EsquecerGuardadas();
        AtualizarPaineis();
    }

    /// <summary>A lista de seções e itens, com situação e "alterado", passada pelo filtro do painel (<see cref="FiltroNavegacao"/>):
    /// filtro rápido por situação, pesquisa, Somente alterados e seções recolhidas (com o contador de itens de cada seção).</summary>
    void MontarSecoes()
    {
        var p = sessao?.Revisao.Projeto;
        foreach (var i in navegacaoCompleta)
        {
            if (i.Ref is not null && !i.Secao && p?.Item(i.Ref) is { } it)
            {
                i.Situacao = SituacaoEfetiva(it);
                i.Alterado = Comparacao.ItemAlterado(p, it);
            }
        }
        var entradas = navegacaoCompleta.Select(i => new EntradaNavegacao(i.Rotulo, i.Secao, i.Situacao, i.Alterado)).ToList();
        var r = FiltroNavegacao.Aplicar(entradas, filtroSituacao, R.CaixaFiltroSecoes.Text, somenteAlterados, secoesRecolhidas);
        itensNavegacao.Clear();
        var totalItensVisiveis = 0;
        foreach (var k in r.Visiveis)
        {
            var i = navegacaoCompleta[k];
            if (i.Secao)
            {
                i.Contagem = r.ItensPorSecao.TryGetValue(k, out var n) ? n : 0;
                i.Recolhida = secoesRecolhidas.Contains(i.Rotulo);
            }
            i.Selecionado = i.Ref is not null && i.Ref == selecionado;
            i.OrdemNoFiltro = i.Situacao is null ? 0 : ++totalItensVisiveis;
            itensNavegacao.Add(i);
        }
        R.TotalItensFiltrados = totalItensVisiveis;
        AtualizarBotoesFiltro(r.ItensPorFiltro);
        if (folhaAtual > 0) MarcarItemAtual(folhaAtual);
    }

    /// <summary>Marca na lista o item selecionado (fundo mais claro e barra fina), sem remontar a lista.</summary>
    void MarcarSelecionadoNaLista()
    {
        foreach (var i in navegacaoCompleta) i.Selecionado = i.Ref is not null && i.Ref == selecionado;
    }

    /// <summary>Os botões do filtro rápido (Todos, Não atende, Falta comprovar, Divergentes, Atende), criados uma vez.</summary>
    void MontarBotoesFiltro()
    {
        R.BotoesFiltro.Children.Clear();
        FiltroSituacao[] ordemVisual = [FiltroSituacao.Todos, FiltroSituacao.Atende, FiltroSituacao.NaoAtende, FiltroSituacao.Divergentes, FiltroSituacao.FaltaComprovar];
        foreach (var f in ordemVisual)
        {
            var b = new ToggleButton { Tag = f, IsChecked = f == filtroSituacao };
            Pilulas.Estilizar(b); // o filtro escolhido acende na cor de destaque, como no WinStatusBar
            // O painel mede cada filtro com a contagem e passa o botão inteiro à linha seguinte quando necessário.
            b.MinHeight = MotorInterface.Altura;
            b.Height = double.NaN;
            b.Padding = (Thickness)Application.Current.Resources["PmvniRecuoFiltroSituacao"];
            b.CornerRadius = (CornerRadius)Application.Current.Resources["PmvniRaioBotaoSituacao"];
            b.ActualThemeChanged += (_, _) => AtualizarBotoesFiltro(contagensFiltro);
            var filtro = f;
            b.Click += (_, _) =>
            {
                filtroSituacao = filtro;
                MontarSecoes();
            };
            R.BotoesFiltro.Children.Add(b);
        }
        AtualizarBotoesFiltro(FiltroNavegacao.Ordem.ToDictionary(f => f, _ => 0));
    }

    IReadOnlyDictionary<FiltroSituacao, int> contagensFiltro = new Dictionary<FiltroSituacao, int>();

    /// <summary>Cada botão: bolinha na cor da situação (a mesma da etiqueta do relatório), o nome e a contagem em segundo plano — dá para
    /// ler a situação pela cor antes do texto (2026-11-17: "essa apresentação visual precisa melhorar").</summary>
    void AtualizarBotoesFiltro(IReadOnlyDictionary<FiltroSituacao, int> contagens)
    {
        contagensFiltro = contagens;
        foreach (var b in R.BotoesFiltro.Children.OfType<ToggleButton>())
        {
            if (b.Tag is not FiltroSituacao f) continue;
            var n = contagens.TryGetValue(f, out var c) ? c : 0;
            var ligado = f == filtroSituacao;
            var conteudo = new Grid { ColumnSpacing = 6, VerticalAlignment = VerticalAlignment.Center };
            if (ligado && f == FiltroSituacao.Todos) conteudo.Children.Add(new FontIcon { Glyph = Glifos.Marca, FontSize = Tipografia.Glifo12 });
            if (EtiquetasSituacao.CoresDaClasse(FiltroNavegacao.Classe(f), b.ActualTheme == ElementTheme.Dark) is { } cores)
                conteudo.Children.Add(new Microsoft.UI.Xaml.Shapes.Ellipse
                {
                    Width = 8, Height = 8, VerticalAlignment = VerticalAlignment.Center,
                    Fill = new Microsoft.UI.Xaml.Media.SolidColorBrush(Windows.UI.Color.FromArgb((byte)(cores.Ponto >> 24), (byte)(cores.Ponto >> 16), (byte)(cores.Ponto >> 8), (byte)cores.Ponto)),
                });
            if (conteudo.Children.Count > 0) conteudo.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
            var rotulo = new TextBlock { Text = FiltroNavegacao.Rotulo(f), TextWrapping = TextWrapping.Wrap, Style = (Style)Application.Current.Resources["PmvniTextoLegenda"] };
            Grid.SetColumn(rotulo, conteudo.ColumnDefinitions.Count);
            conteudo.ColumnDefinitions.Add(new() { Width = new GridLength(1, GridUnitType.Star) });
            conteudo.Children.Add(rotulo);
            if (n > 0)
            {
                var total = new TextBlock { Text = n.ToString(CultureInfo.InvariantCulture), VerticalAlignment = VerticalAlignment.Center,
                    Style = (Style)Application.Current.Resources[ligado ? "PmvniTextoLegenda" : "PmvniSecondaryTextStyle"] };
                Grid.SetColumn(total, conteudo.ColumnDefinitions.Count);
                conteudo.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
                conteudo.Children.Add(total);
            }
            b.Content = conteudo;
            b.IsChecked = ligado;
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(b, $"Mostrar {FiltroNavegacao.Rotulo(f).ToLowerInvariant()}, {n} itens");
            var dica = DicasComandos.Livre(FiltroNavegacao.Rotulo(f), DicasComandos.DescricaoFiltro(f));
            if (Dicas.De(b) != dica) Dicas.Aplicar(b, dica);
        }
    }

    // A lista é criada com o relatório ainda ocupado. Liberar e as mudanças de trava
    // devem atualizar tanto o botão quanto a explicação de indisponibilidade.
    void AtualizarRestauracaoDosExcluidos(bool editavel)
    {
        if (botoesRestaurarExcluidos.Count == 0) return;
        var dica = DicasComandos.Livre("Restaurar item", "Traz este item excluído de volta para o relatório.",
            motivo: editavel ? null : MotivoRevisaoIndisponivel());
        foreach (var botao in botoesRestaurarExcluidos)
        {
            if (botao.IsEnabled != editavel) botao.IsEnabled = editavel;
            if (Dicas.De(botao) != dica) Dicas.Aplicar(botao, dica);
        }
    }

    void MontarExcluidos()
    {
        var p = sessao?.Revisao.Projeto;
        var excluidos = p is null ? [] : p.Itens.Where(i => !i.Incluido).OrderBy(i => i.Ordem).ToList();
        R.AbaExcluidos.Text = $"Excluídos ({excluidos.Count})";
        botoesRestaurarExcluidos.Clear();
        R.ListaExcluidos.Items.Clear();
        foreach (var x in excluidos)
        {
            var linha = new Grid { Tag = x.Id, ColumnSpacing = 8, MinHeight = 32 };
            linha.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            linha.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var numero = x.Criado ? "novo" : x.NumeroOriginal.ToString("00", CultureInfo.InvariantCulture);
            var tituloExcluido = $"{numero}  {DadosEfetivos.TextoEfetivo(p!, x, "titulo") ?? ""}";
            var texto = new TextBlock { Text = tituloExcluido, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
            ToolTipService.SetToolTip(texto, tituloExcluido); // M11: o título inteiro na dica
            linha.Children.Add(texto);
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(linha, $"Item excluído {numero}, {DadosEfetivos.TextoEfetivo(p!, x, "titulo") ?? ""}");
            // B6: botão pequeno com borda (sem borda, parecia texto).
            var restaurar = new Button { Content = "Restaurar item", Style = (Style)Application.Current.Resources["PmvniPainelBotaoPequeno"] };
            IconeDeAcao.SetGlifo(restaurar, Glifos.Restaurar);
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(restaurar, $"Restaurar o item {numero}");
            botoesRestaurarExcluidos.Add(restaurar);
            var id = x.Id;
            restaurar.Click += async (_, _) => await TentarAsync(() => AplicarAsync(new Restaurar(id)));
            Grid.SetColumn(restaurar, 1);
            linha.Children.Add(restaurar);
            R.ListaExcluidos.Items.Add(linha);
        }
        AtualizarRestauracaoDosExcluidos(Editavel);
        MostrarAbaDoPainel();
    }

    void MontarHistorico()
    {
        if (sessao is not { } s) { R.ListaHistorico.ItemsSource = null; return; }
        var p = s.Revisao.Projeto;
        R.ListaHistorico.ItemsSource = s.Revisao.HistoricoCompleto.Reverse().Select(r => $"{Hora(r.DataUtc)} · {r.Usuario} · {DescricaoHistorico.Texto(r, p)}").ToList();
    }

    void MostrarAbaDoPainel()
    {
        var aba = R.AbasPainel.SelectedItem;
        R.ListaNavegacao.Visibility = ReferenceEquals(aba, R.AbaSecoes) || aba is null ? Visibility.Visible : Visibility.Collapsed;
        R.PainelFiltros.Visibility = R.ListaNavegacao.Visibility;
        var excl = ReferenceEquals(aba, R.AbaExcluidos);
        R.ListaExcluidos.Visibility = excl && R.ListaExcluidos.Items.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        R.TextoSemExcluidos.Visibility = excl && R.ListaExcluidos.Items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        R.ListaHistorico.Visibility = ReferenceEquals(aba, R.AbaHistorico) ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>O campo das pendências que guarda a instrução para a IA (a "justificativa") digitada na janela do grupo (6.1.0).</summary>
    internal const string CampoJustificativa = "justificativa";

    /// <summary>A instrução gravada do grupo (item ou linha), para as pendências compararem.</summary>
    static string JustificativaGravada(Projeto p, string id) =>
        (TabelasRevisao.EhLinha(id) ? TabelasRevisao.Justificativa(p, id) : p.Item(id)?.Situacao.Justificativa) ?? "";

    /// <summary>Enter ou sair da caixa da instrução: aplica o que está pendente. Se a edição não entrar (fila ocupada, recusa), a
    /// pendência fica e a caixa não é trocada pelo gravado (6.1.0).</summary>
    async Task AplicarJustificativaAsync()
    {
        if (atualizandoPropriedades || itemNasPropriedades is not { } id || grupoNaJanela != id ||
            sessao is not { Revisao.Projeto: { } p } origem) return;
        var versao = versaoJanelaGrupo;
        var texto = R.PropJustificativa.Text;
        if (TabelasRevisao.EhLinha(id) ? !TabelasRevisao.Existe(p, id) : p.Item(id) is null) return;
        if (TextoEditado.Normalizar(texto) == TextoEditado.Normalizar(JustificativaGravada(p, id))) { pendentes.Validado(CampoJustificativa); AtualizarRodapeDaJanela(); return; }
        if (!Editavel)
        {
            MostrarMensagem(InfoBarSeverity.Warning, ValidacaoDaJanela.TituloDoAviso, ValidacaoDaJanela.Aviso(MotivoRevisaoIndisponivel()));
            return;
        }
        var aplicou = false;
        // LostFocus e o clique em Ajustar podem chegar juntos. O segundo só verifica o que
        // o primeiro gravou. Uma instrução mais nova continua pendente, inclusive em outro grupo.
        bool MesmaInstrucao() => ReferenceEquals(sessao, origem) && versao == versaoJanelaGrupo &&
            grupoNaJanela == id && R.PropJustificativa.Text == texto;
        await TentarAsync(() => NaFilaAsync(async () =>
        {
            if (!MesmaInstrucao()) return;
            aplicou = TextoEditado.Normalizar(JustificativaGravada(p, id)) == TextoEditado.Normalizar(texto) ||
                await AplicarAsync(new DefinirJustificativa(id, texto));
        }));
        if (MesmaInstrucao()) ConcluirValidacao(CampoJustificativa, aplicou);
    }

    // ---------- IA na revisão (ajustar o item, rever a tabela) ----------

    bool ajustandoComIa;
    CancellationTokenSource? cancelamentoIa;
    DispatcherTimer? relogioIa;
    readonly Stopwatch tempoIa = new();
    string descricaoIa = "", etapaIa = "";
    /// <summary>Uma pergunta da revisão à IA. Só vale entre <see cref="IniciarEsperaIa"/> e <see cref="TerminarEsperaIa"/> (o Cancelar a interrompe).</summary>
    async Task<string> PerguntarNaRevisaoAsync(string prompt)
    {
        var ct = cancelamentoIa?.Token ?? throw new InvalidOperationException("Consulta fora da janela de edição.");
        ct.ThrowIfCancellationRequested();
        if (Argumentos.Atual.Captura is not null)
        {
            if (respostaIaDeTeste is { } simular)
            {
                var resposta = await simular(prompt, ct);
                ct.ThrowIfCancellationRequested();
                return resposta;
            }
            if (Environment.GetEnvironmentVariable("PMVNI_CAPTURA_MAPA_PROVEDOR") != "1" || !mapaNaJanela)
                throw new InvalidOperationException("Falta a resposta local de IA para o roteiro de captura.");
        }
        var pecas = await LerPecasAsync();
        ct.ThrowIfCancellationRequested();
        // A IA, o modelo e o nível de Ajustes › Inteligência artificial › Modelos de IA (2026-11-17; padrão: o Codex com Terra 6.1, baixo),
        // sem abrir arquivo nenhum: o pedido leva tudo.
        var ia = PrepararIa(pecas, ModeloIaAjuste.Limite);
        descricaoIa = ia.Descricao;
        AtualizarEsperaIa();
        ct.ThrowIfCancellationRequested();
        var saida = await IaDespacho.PerguntarAsync(ia.Claude, ia.Codex, prompt, ct, null, null, ia.Opcoes);
        ct.ThrowIfCancellationRequested(); // inclusive ao voltar à interface depois da resposta do provedor
        return saida;
    }

    /// <summary>Começa a espera: o botão da IA desabilita, aparecem o anel, o tempo ("Consultando a IA (Terra 6.1, esforço baixo)… 0:07")
    /// e o Cancelar.</summary>
    void IniciarEsperaIa()
    {
        ajustandoComIa = true;
        cancelamentoIa?.Dispose(); // auditoria 2026-11-28: nunca sobrescreve um cancelamento sem descartá-lo
        cancelamentoIa = new CancellationTokenSource();
        descricaoIa = etapaIa = "";
        tempoIa.Restart();
        if (relogioIa is null)
        {
            relogioIa = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            relogioIa.Tick += (_, _) => AtualizarEsperaIa();
        }
        if (janelaAtiva && R.Visibility == Visibility.Visible) relogioIa.Start();
        AtualizarEsperaIa();
    }

    void SincronizarRelogioRevisao()
    {
        if (ajustandoComIa && janelaAtiva && R.Visibility == Visibility.Visible) relogioIa?.Start();
        else relogioIa?.Stop();
    }

    void TerminarEsperaIa()
    {
        ajustandoComIa = false;
        relogioIa?.Stop();
        tempoIa.Stop();
        cancelamentoIa?.Dispose();
        cancelamentoIa = null;
        if (fechada) return;
        AtualizarEsperaIa();
        AtualizarPropriedades();
    }

    void AtualizarEsperaIa()
    {
        if (fechada) return;
        var vis = ajustandoComIa ? Visibility.Visible : Visibility.Collapsed;
        R.PropAjustarProgresso.Visibility = vis;
        R.PropAjustarCancelar.Visibility = vis;
        R.PropAjustarCancelar.IsEnabled = cancelamentoIa is { IsCancellationRequested: false };
        R.PropAjustarAnel.IsActive = ajustandoComIa;
        if (ajustandoComIa)
        {
            R.PropAjustarTexto.IsEnabled = false;
            AtualizarDicasDasAcoesDePropriedades();
        }
        R.PropAjustarEstado.Text = !ajustandoComIa ? ""
            : (etapaIa.Length > 0 ? etapaIa : "Consultando a IA") + (descricaoIa.Length > 0 ? " (" + descricaoIa + ")" : "") + "… " + ModeloIaAjuste.Tempo(tempoIa.Elapsed);
    }

    /// <summary>O Cancelar da espera: encerra o programa da IA; nada muda no relatório.</summary>
    internal void CancelarIa()
    {
        try { cancelamentoIa?.Cancel(); } catch (ObjectDisposedException) { }
        AtualizarEsperaIa();
    }

    /// <summary>A janela do grupo é dona só dos ajustes rápidos e da prévia do mapa.
    /// A análise e a reauditoria continuam independentes no monitor.</summary>
    void CancelarIaDaJanela()
    {
        if (ajustandoComIa) CancelarIa();
        geracaoDoMapa?.Cancel();
    }

    void MostrarErroDaIa(Exception e)
    {
        if (fechada) return;
        if (e is OperationCanceledException)
        {
            MostrarMensagem(InfoBarSeverity.Informational, "Consulta à IA cancelada", "Nada mudou no item.");
            return;
        }
        // Auditoria 2026-11-16: nenhum erro da IA (JSON, tempo, rede, processo) derruba o editor; o detalhe vai para o registro.
        RegistroErros.Gravar("ia", e);
        MostrarMensagem(InfoBarSeverity.Error, "A IA não respondeu", e is InvalidOperationException or IOException ? e.Message : "A chamada à IA falhou: " + Erro(e));
    }

    /// <summary>"Ajustar o item com a IA": grava a justificativa digitada e manda à IA o item, a situação e a justificativa (com ou sem
    /// mudança de situação). A IA reajusta o item inteiro, com cada campo no tamanho do original, e a resposta é conferida
    /// (<see cref="IaAjusteItem.Problemas"/>): grande demais ou narrando a revisão, volta uma vez para encurtar; se insistir, nada entra.
    /// O que entra é UMA alteração (um Desfazer): os campos e, se o revisor não fixou a situação e a IA a mudou, a situação.</summary>
    internal async Task AjustarTextoComIaAsync()
    {
        if (ajustandoComIa || !Editavel || sessao is not { } origem || !JanelaGrupoAberta ||
            itemNasPropriedades is not { } id || id != grupoNaJanela || !R.PropJustificativa.IsEnabled) return;
        var versao = versaoJanelaGrupo;
        var instrucao = TextoEditado.Normalizar(R.PropJustificativa.Text);
        // Auditoria 2026-11-28: a espera liga já na entrada, antes do primeiro await (gravar a justificativa); antes ela ligava depois, e um
        // clique duplo abria duas consultas, com o cancelamento da primeira sobrescrito (o Cancelar deixava de valer para ela).
        IniciarEsperaIa();
        try
        {
            await AplicarJustificativaAsync();
            if (cancelamentoIa?.IsCancellationRequested != false || !ReferenceEquals(sessao, origem) ||
                versao != versaoJanelaGrupo || !JanelaGrupoAberta || grupoNaJanela != id || !Editavel) return;
            if (TextoEditado.Normalizar(JustificativaGravada(origem.Revisao.Projeto, id)) != instrucao ||
                TextoEditado.Normalizar(R.PropJustificativa.Text) != instrucao)
            {
                MostrarMensagem(InfoBarSeverity.Warning, "Instrução pendente", "Confira a instrução e tente novamente.");
                return;
            }
            if (TabelasRevisao.EhLinha(id)) await RecalcularTabelaNaVezAsync(id);
            else await AjustarItemNaVezAsync(id);
        }
        catch (Exception e) { MostrarErroDaIa(e); }
        finally { TerminarEsperaIa(); }
    }

    // Inclui os valores ainda sem ✓, que não aparecem no histórico. Uma edição posterior
    // invalida a resposta inteira, pois as contas e a situação dependem dos demais campos.
    Func<bool> ConferenciaDoGrupo(SessaoEdicao origem)
    {
        var versao = versaoJanelaGrupo;
        var registros = origem.Revisao.HistoricoCompleto.Count;
        var digitadas = pendentes.Todas();
        var ilegiveis = pendentes.Ilegiveis();
        return () => !fechada && JanelaGrupoAberta && versao == versaoJanelaGrupo && ReferenceEquals(sessao, origem) &&
            registros == origem.Revisao.HistoricoCompleto.Count && digitadas.SequenceEqual(pendentes.Todas()) &&
            ilegiveis.SequenceEqual(pendentes.Ilegiveis()) && cancelamentoIa?.IsCancellationRequested == false;
    }

    bool ConferirRespostaDoGrupo(Func<bool> atual)
    {
        if (atual()) return true;
        if (!fechada && cancelamentoIa?.IsCancellationRequested == false)
            MostrarMensagem(InfoBarSeverity.Warning, "Resposta da IA descartada", "O relatório ou a instrução mudou durante a consulta. Confira os valores e repita o pedido.");
        return false;
    }

    // A fila pode concluir primeiro uma edição do A4 ou abrir outro relatório. Só aplique o lote
    // se a sessão e a revisão ainda forem aquelas em que a resposta foi comparada aos campos atuais.
    Task<bool> AplicarResultadoDaRevisaoAsync(SessaoEdicao origem, Lote lote, Func<bool> aindaValido)
    {
        var registros = origem.Revisao.HistoricoCompleto.Count;
        void Conferir(SessaoEdicao atual)
        {
            if (!aindaValido() || !ReferenceEquals(atual, origem) ||
                atual.Revisao.HistoricoCompleto.Count != registros)
                throw new ComandoRecusadoException("O ajuste foi cancelado ou o relatório mudou antes da aplicação. Sua edição foi preservada.");
        }
        return ExecutarRevisaoAsync(atual => { Conferir(atual); return atual.Revisao.Testar(lote); },
            atual => { Conferir(atual); return atual.Revisao.Aplicar(lote); });
    }

    string ContextoParaAjuste(Projeto p, string id) => grupoNaJanela == id
        ? "\nContexto da janela selecionada (dados atuais para interpretar o pedido): " + JsonSerializer.Serialize(ContextoDaJanela(p, id))
        : "";

    /// <summary>O corpo de <see cref="AjustarTextoComIaAsync"/> para um item; só roda com a espera já ligada.</summary>
    async Task AjustarItemNaVezAsync(string id)
    {
        if (sessao is not { Revisao.Projeto: { } p } s || p.Item(id) is not { Incluido: true } it || !Editavel) return;
        var atual = ConferenciaDoGrupo(s);
        var justificativa = it.Situacao.Justificativa ?? "";
        var original = it.Situacao.Original is JsonValue v && v.TryGetValue<string>(out var so) ? so : null;
        var situacao = SituacaoEfetiva(it) ?? "NAO_COMPROVADO";
        var fixa = it.Situacao.Revisada is not null || situacao == "DECISAO_DO_ANALISTA";
        var campos = Campos.Editaveis.ToDictionary(c => c, c => DadosEfetivos.TextoEfetivo(p, it, c) ?? "");
        var originais = Campos.Editaveis.ToDictionary(c => c, c =>
            it.Campos.TryGetValue(c, out var ct) && ct.Original is JsonValue ov && ov.TryGetValue<string>(out var os)
                ? Citacoes.Imprimir(os, x => p.NumeroAtual(x), x => p.Item(x)?.NumeroOriginal) : "");
        var limites = IaAjusteItem.Limites(originais, campos);
        var instrucao = string.IsNullOrWhiteSpace(justificativa)
            ? "Revisar a clareza do item, mantendo os fatos e a situação. Usar o infinitivo nas providências."
            : justificativa;
        var prompt = IaAjusteItem.Prompt(original, situacao, fixa, instrucao, campos, limites) + ContextoParaAjuste(p, id);

        try
        {
            var novos = IaAjusteItem.Ler(await PerguntarNaRevisaoAsync(prompt));
            if (!ConferirRespostaDoGrupo(atual)) return;
            if (novos is { Count: > 0 } && IaAjusteItem.Problemas(novos, limites) is { Count: > 0 } recusados)
            {
                // Grande demais ou contando a história da revisão: uma segunda chance, dizendo o que foi recusado.
                etapaIa = "Pedindo um texto mais curto";
                novos = IaAjusteItem.Ler(await PerguntarNaRevisaoAsync(IaAjusteItem.PromptCorrecao(prompt, novos, recusados)));
                if (!ConferirRespostaDoGrupo(atual)) return;
            }
            if (novos is not { Count: > 0 })
            {
                MostrarMensagem(InfoBarSeverity.Warning, "Ajustar com a IA", "A resposta da IA não veio no formato esperado; nada mudou.");
                return;
            }
            if (IaAjusteItem.Problemas(novos, limites) is { Count: > 0 } problemas)
            {
                MostrarMensagem(InfoBarSeverity.Warning, "Ajustar com a IA",
                    "A IA não manteve o texto curto como o original, mesmo depois de um segundo pedido; nada mudou. " + string.Join("; ", problemas.Take(4)) + ". Tente de novo ou edite o texto à mão.");
                return;
            }
            var comandos = new List<Comando>();
            var ignorados = 0;
            var sugerida = novos.TryGetValue("situacao", out var sit) && sit != situacao ? sit : null;
            if (sugerida is not null && !fixa && SituacaoEfetiva(it) == situacao) comandos.Add(new DefinirSituacao(id, sugerida));
            foreach (var campo in Campos.Editaveis)
            {
                if (!novos.TryGetValue(campo, out var texto) || texto.Trim().Length == 0) continue;
                if (TextoEditado.Normalizar(texto) == TextoEditado.Normalizar(campos[campo])) continue;
                if (pendentes.Pendente(campo)) { ignorados++; continue; }
                comandos.Add(new DefinirCampo(id, campo, texto));
            }
            if (comandos.Count == 0)
            {
                if (!s.Revisao.RegistrarConferenciaSemAlteracoes(id, ignorados))
                {
                    MostrarMensagem(InfoBarSeverity.Warning, "Resposta da IA descartada", "Há campos com alterações pendentes. Confira o texto atual e repita o ajuste.");
                    return;
                }
                MostrarMensagem(InfoBarSeverity.Success, "Ajustar com a IA", "A IA manteve o texto: nada mudou.");
                return;
            }
            if (!await AplicarResultadoDaRevisaoAsync(s, new Lote(id, comandos, "Ajustado pela IA"), atual)) return;
            var textos = comandos.Count(c => c is DefinirCampo);
            MostrarMensagem(InfoBarSeverity.Success, "Ajustar com a IA",
                $"A IA reajustou o item ({textos} {(textos == 1 ? "campo" : "campos")}"
                + (comandos.Any(c => c is DefinirSituacao) ? $"; situação: {TextoSituacao(sugerida)}" : "") + "). Confira; um Desfazer volta tudo."
                + (sugerida is not null && fixa ? $" A IA sugeriu {TextoSituacao(sugerida)}, mas a situação que você escolheu foi mantida." : "")
                + (ignorados > 0 ? $" Sugestões ignoradas em campos pendentes de validação: {ignorados}." : ""));
        }
        catch (Exception e) { MostrarErroDaIa(e); }
    }

    /// <summary>Linha de tabela: a IA refaz as contas das linhas do mesmo bloco a partir da linha selecionada (editada ou não) e da
    /// justificativa, e devolve textos e situações; tudo entra como UMA alteração (um Desfazer), com a justificativa que a IA deu quando
    /// a situação de outra linha muda.
    /// Só roda com a espera já ligada (<see cref="IniciarEsperaIa"/>).</summary>
    async Task RecalcularTabelaNaVezAsync(string linhaEditada)
    {
        if (sessao is not { Revisao.Projeto: { } p } s || !Editavel || !TabelasRevisao.TentarLer(linhaEditada, out var bloco, out _)) return;
        var atual = ConferenciaDoGrupo(s);
        var linhas = new Dictionary<string, Dictionary<string, string>>(StringComparer.Ordinal);
        var blocosJuntos = new[] { bloco };
        foreach (var id in TabelasRevisao.Ids(p).Where(i => TabelasRevisao.TentarLer(i, out var b, out _) && blocosJuntos.Contains(b)))
        {
            var d = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var c in TabelasRevisao.Caminhos(TabelasRevisao.Original(p, id)!)) d[c] = TabelasRevisao.TextoEfetivo(p, id, c) ?? "";
            d["situacao"] = TabelasRevisao.SituacaoDeItem(TabelasRevisao.SituacaoEfetiva(p, id)) ?? "";
            linhas[id] = d;
        }
        var editados = p.Linhas.TryGetValue(linhaEditada, out var rev) ? rev.Campos.Keys.ToList() : [];
        var justificativa = TabelasRevisao.Justificativa(p, linhaEditada);
        var prompt = IaRecalculoIndices.Prompt(bloco, linhaEditada, linhas, justificativa, editados) + ContextoParaAjuste(p, linhaEditada);

        try
        {
            var saida = await PerguntarNaRevisaoAsync(prompt);
            if (!ConferirRespostaDoGrupo(atual)) return;
            if (IaRecalculoIndices.Ler(saida, linhas.Keys) is not { } novas)
            {
                MostrarMensagem(InfoBarSeverity.Warning, "Rever com a IA", "A resposta da IA não veio no formato esperado; nada mudou.");
                return;
            }
            var novosVaos = IaRecalculoIndices.LerNovosVaos(saida, linhas.Keys);
            var ambientes = bloco == TabelasRevisao.Ambientes;
            var comandos = new List<Comando>();
            var trabalho = p;            // o projeto como fica com o que já foi aceito (cópias de Testar; o da sessão só muda no fim)
            int mudou = 0, ignoradas = 0, acrescentadas = 0, contas = 0;
            foreach (var id in linhas.Keys)
            {
                novas.TryGetValue(id, out var campos);
                novosVaos.TryGetValue(id, out var vaos);
                if (campos is null && vaos is null) continue;
                var antes = linhas[id];
                var daLinha = new List<Comando>();
                var textos = 0;
                var recalculou = false;
                // Esquadrias pedidas na instrução ("adicionar a porta de 80x210"): entram com a área calculada pelo editor.
                if (ambientes && vaos is not null)
                    foreach (var (codigo, tipo, medidas) in vaos)
                    {
                        try
                        {
                            var conta = Esquadrias.Calcular(trabalho, id);
                            var categoria = Esquadrias.Categoria(codigo, tipo.Length > 0 ? tipo : "Porta");
                            var usados = (conta?.Esquadrias ?? []).Select(e => e.Codigo)
                                .Concat(daLinha.OfType<AcrescentarVao>().Select(v => v.Codigo)).ToHashSet(StringComparer.OrdinalIgnoreCase);
                            var cod = codigo.Length > 0 && !usados.Contains(codigo) ? codigo : ProximoCodigoLivre(usados, categoria);
                            daLinha.Add(Esquadrias.Nova(id, cod, tipo.Length > 0 ? tipo : categoria == CategoriaEsquadria.Janela ? "Janela" : "Porta", medidas));
                        }
                        catch (ComandoRecusadoException) { ignoradas++; }
                    }
                string? situacaoDaIa = null, motivo = null;
                foreach (var (caminho, texto) in campos ?? [])
                {
                    if (caminho == "situacao") { situacaoDaIa = texto; continue; }
                    if (caminho == "justificativa") { motivo = texto; continue; }
                    if (!antes.ContainsKey(caminho)) { ignoradas++; continue; }
                    // No ambiente, a área de cada vão e o vão total são conta do editor, não da IA.
                    if (TextoEditado.Normalizar(texto) == TextoEditado.Normalizar(antes[caminho])) continue;
                    if (ambientes && (caminho.StartsWith("resultado/", StringComparison.Ordinal) || caminho.EndsWith("/area", StringComparison.Ordinal)) ||
                        id == linhaEditada && (editados.Contains(caminho) || pendentes.Pendente(caminho)))
                    {
                        ignoradas++;
                        continue;
                    }
                    daLinha.Add(new DefinirCampo(id, caminho, texto));
                    textos++;
                }
                if (ambientes && daLinha.Count > 0)
                {
                    // A conta do ambiente (áreas, vão total, mínimo, situação) é refeita pelo editor depois das mudanças da IA.
                    try
                    {
                        var n = daLinha.Count;
                        daLinha = Esquadrias.Recalcular(trabalho, id, daLinha, "").Comandos.ToList();
                        recalculou = daLinha.Count > n;
                    }
                    catch (ComandoRecusadoException) { ignoradas++; continue; }
                }
                // Nunca aceitar um veredito avulso da IA para iluminação e ventilação.
                // Até quando a resposta só traz "situacao", vale a conta local das esquadrias.
                if (ambientes && situacaoDaIa is not null && situacaoDaIa != antes["situacao"]) ignoradas++;
                if (!ambientes && TabelasRevisao.SituacaoLivreParaIa(trabalho, id) && situacaoDaIa is not null && antes["situacao"].Length > 0 && TabelasRevisao.SituacaoDeLinha(situacaoDaIa) is { } codigoSituacao
                    && situacaoDaIa != antes["situacao"])
                {
                    daLinha.Add(new DefinirSituacao(id, codigoSituacao));
                    if (string.IsNullOrWhiteSpace(TabelasRevisao.Justificativa(p, id)))
                        daLinha.Add(new DefinirJustificativa(id, "IA: " + (motivo is { } j && j.Trim().Length > 0 ? j : "Recalculado a partir de " + TabelasRevisao.Rotulo(linhaEditada) + ".")));
                    textos++;
                }
                if (daLinha.Count == 0) continue;
                try
                {
                    trabalho = s.Revisao.Testar(new Lote(linhaEditada, [.. comandos, .. daLinha], "Revisto pela IA"));
                    comandos.AddRange(daLinha);
                    acrescentadas += daLinha.OfType<AcrescentarVao>().Count();
                    if (recalculou) contas++;
                    mudou += textos;
                }
                catch (ComandoRecusadoException) { ignoradas++; }
            }
            if (comandos.Count == 0)
            {
                if (!s.Revisao.RegistrarConferenciaSemAlteracoes(linhaEditada, ignoradas))
                {
                    MostrarMensagem(InfoBarSeverity.Warning, "Rever com a IA", "As sugestões foram descartadas durante a conferência. Confira os valores atuais e repita o recálculo.");
                    return;
                }
                MostrarMensagem(InfoBarSeverity.Success, "Rever com a IA", "A IA conferiu a tabela a partir de " + TabelasRevisao.Rotulo(linhaEditada) + ": nada mudou.");
                return;
            }
            if (!await AplicarResultadoDaRevisaoAsync(s, new Lote(linhaEditada, comandos, "Revisto pela IA"), atual)) return;
            var partes = new List<string>();
            if (acrescentadas > 0) partes.Add($"{acrescentadas} {(acrescentadas == 1 ? "esquadria acrescentada" : "esquadrias acrescentadas")}");
            if (mudou > 0) partes.Add($"{mudou} {(mudou == 1 ? "texto atualizado" : "textos atualizados")}");
            if (contas > 0) partes.Add("a conta do ambiente refeita pelo editor (área, vão total, mínimo e situação)");
            MostrarMensagem(InfoBarSeverity.Success, "Rever com a IA",
                $"Revisão a partir de {TabelasRevisao.Rotulo(linhaEditada)}: {string.Join("; ", partes)}. Confira; um Desfazer volta tudo."
                + (ignoradas > 0 ? $" {ignoradas} {(ignoradas == 1 ? "mudança não foi aplicada" : "mudanças não foram aplicadas")} (valor preservado ou recusado pela conferência)." : ""));
        }
        catch (Exception e) { MostrarErroDaIa(e); }
    }

    /// <summary>"P1", "P2"…, "J3": o primeiro código da categoria que ainda não está em uso no ambiente.</summary>
    static string ProximoCodigoLivre(IReadOnlySet<string> usados, CategoriaEsquadria categoria)
    {
        var letra = categoria == CategoriaEsquadria.Porta ? "P" : categoria == CategoriaEsquadria.Janela ? "J" : "V";
        for (var n = 1; ; n++)
            if (!usados.Contains(letra + n.ToString(CultureInfo.InvariantCulture))) return letra + n.ToString(CultureInfo.InvariantCulture);
    }

    // ---------- auxiliares ----------

    static string? SituacaoEfetiva(ItemRevisao it) =>
        it.Situacao.Revisada ?? (it.Situacao.Original is JsonValue v && v.TryGetValue<string>(out var s) ? s : null);

    static bool TemRevisao(ItemRevisao it) => it.Situacao.Revisada is not null || it.Campos.Values.Any(c => c.Revisado is not null);

    static string TextoSituacao(string? codigo) =>
        codigo is not null && Situacoes.Sit.TryGetValue(codigo, out var t) ? t.Texto : codigo ?? "(sem situação)";

    /// <summary>"14:32" (hoje) ou "13/11 14:32", na hora local.</summary>
    static string Hora(DateTimeOffset utc)
    {
        var local = utc.ToLocalTime();
        return local.Date == DateTime.Today ? local.ToString("HH:mm", Formatos.Cultura) : local.ToString("dd/MM HH:mm", Formatos.Cultura);
    }
}
