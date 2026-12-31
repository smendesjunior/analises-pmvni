using System.Globalization;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Text.Json.Nodes;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Pmvni.Composicao.Kit;
using Pmvni.Composicao.Web;
using Pmvni.Revisao;
using Windows.Foundation;
using Windows.Graphics.Imaging;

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
    sealed record CampoNoPainel(LinhaDeCampo Linha, string Nome, string Orientacao)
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
    int? criacaoDoGrupoNaJanela;
    // Distingue duas aberturas do mesmo grupo, inclusive nos retornos de IA e foco agendado.
    long versaoJanelaGrupo;

    void EncerrarInteracaoDaJanela()
    {
        avisoDeCampoRecusado = null;
        versaoJanelaGrupo++;
        CancelarIaDaJanela();
        foreach (var campo in camposNoPainel.Values) campo.Linha.FecharPedidoIa();
    }
    /// <summary>A posição escolhida pelo usuário ao arrastar a janela (null = a padrão, junto à borda direita das folhas).</summary>
    Point? posicaoJanelaGrupo;

    internal bool JanelaGrupoAberta => R.JanelaGrupo.Visibility == Visibility.Visible;

    /// <summary>A alça controla a largura da lista de seções. A janela do grupo continua dentro da área das folhas.</summary>
    void AjustarPropriedadesALargura()
    {
        if (Raiz.ActualWidth > 0 && JanelaGrupoAberta) PosicionarJanelaGrupo();
    }

    // ---------- a janela flutuante do grupo (28/11/2026, docs/esbocos-janela) ----------

    /// <summary>Mostra a janela para a seleção atual (item, linha de tabela, figura ou texto do modelo) e, se pedido, põe o foco numa caixa.
    /// 6.1.0: a janela abre rolada no topo (antes ficava na posição deixada pelo grupo anterior, em geral o fim) e, sem caixa pedida,
    /// o foco vai para o primeiro campo.</summary>
    internal void AbrirJanelaGrupo(string? campoEmFoco = null)
    {
        if (sessao?.Atual is null) return;
        var abriu = R.JanelaGrupo.Visibility != Visibility.Visible;
        if (abriu) Movimento.JanelaFlutuante(R.JanelaGrupo, mostrar: true);
        Faixa.Ligar(ComandosApp.ExibirPropriedades, true);
        abrindoJanela = true;
        try { AtualizarPropriedades(); }
        finally { abrindoJanela = false; }
        PosicionarJanelaGrupo();
        AgendarCoresDaFolha();
        if (campoEmFoco is not null && camposNoPainel.ContainsKey(campoEmFoco))
        {
            var versao = versaoJanelaGrupo;
            DispatcherQueue.TryEnqueue(() =>
            {
                if (fechada || !JanelaGrupoAberta || versaoJanelaGrupo != versao ||
                    !camposNoPainel.TryGetValue(campoEmFoco, out var entrada)) return;
                entrada.Linha.Focar();
            });
        }
        else if (RolagemDaJanela.FocarPrimeiroCampo(abriu || grupoMudouNaAtualizacao, campoEmFoco)) FocarPrimeiroCampoDaJanela();
    }

    /// <summary>A janela está sendo aberta por <see cref="AbrirJanelaGrupo"/> (a rolagem volta ao topo).</summary>
    bool abrindoJanela;
    /// <summary>A última <see cref="AtualizarPropriedades"/> trocou o grupo da janela.</summary>
    bool grupoMudouNaAtualizacao;

    /// <summary>Rola o corpo da janela para o topo depois de o conteúdo ser montado (na próxima passada do despachante, quando o layout
    /// já tem o tamanho novo).</summary>
    void RolarJanelaParaOTopo() => DispatcherQueue.TryEnqueue(() =>
    {
        if (fechada || !JanelaGrupoAberta) return;
        R.PropRolagem.UpdateLayout();
        R.PropRolagem.ChangeView(null, 0, null, disableAnimation: true);
    });

    /// <summary>Ao remontar o mesmo grupo (depois de um ✓), a rolagem fica onde estava.</summary>
    void ManterRolagemDaJanela(double antes) => DispatcherQueue.TryEnqueue(() =>
    {
        if (fechada || !JanelaGrupoAberta || Math.Abs(R.PropRolagem.VerticalOffset - antes) < 0.5) return;
        R.PropRolagem.ChangeView(null, antes, null, disableAnimation: true);
    });

    /// <summary>O foco vai para a primeira caixa (ou menu) habilitada do corpo da janela, na ordem em que aparece.</summary>
    void FocarPrimeiroCampoDaJanela() => DispatcherQueue.TryEnqueue(() =>
    {
        if (fechada || !JanelaGrupoAberta) return;
        if (PrimeiroControleEditavel(R.PropConteudo) is { } c) c.Focus(FocusState.Programmatic);
    });

    static Control? PrimeiroControleEditavel(DependencyObject raiz)
    {
        if (raiz is UIElement { Visibility: Visibility.Collapsed }) return null;
        if (raiz is TextBox { IsReadOnly: false, IsEnabled: true } tb) return tb;
        if (raiz is ComboBox { IsEnabled: true } cb) return cb;
        if (raiz is Expander { IsExpanded: false }) return null;   // o que está recolhido não recebe o foco
        for (var i = 0; i < Microsoft.UI.Xaml.Media.VisualTreeHelper.GetChildrenCount(raiz); i++)
            if (PrimeiroControleEditavel(Microsoft.UI.Xaml.Media.VisualTreeHelper.GetChild(raiz, i)) is { } achado) return achado;
        return null;
    }

    /// <summary>Troca o grupo cujas caixas estão na janela (6.1.0). As pendências do grupo anterior, quando a troca não passou pela
    /// pergunta (Desfazer, Refazer, a seleção que sumiu), ficam guardadas e voltam quando o grupo entrar de novo; nada é descartado em
    /// silêncio. Chamado por cada Montar* no lugar de limpar as pendências.</summary>
    void TrocarGrupoNaJanela(string? id)
    {
        var criacao = id is null ? null : sessao?.Revisao.CriacaoDaLinha(id);
        if (grupoNaJanela == id && criacaoDoGrupoNaJanela == criacao) return;
        EncerrarInteracaoDaJanela();
        grupoMudouNaAtualizacao = true;
        if (grupoNaJanela is { } antigo && pendentes.Quantidade > 0)
        {
            // As versões geradas existem só enquanto a janela do mapa está montada.
            // Não prometa restaurar um número de versão que já não terá um desenho.
            if (antigo == MapaDoRelatorio.Linha && pendentes.Pendente(VersoesDoMapa.Campo))
            {
                pendentes.Validado(VersoesDoMapa.Campo);
                MostrarMensagem(InfoBarSeverity.Warning, "Prévia do mapa encerrada", "A versão não validada saiu da janela. O mapa do relatório foi mantido.");
            }
            var guardadas = pendentes.Guardar(antigo, criacaoDoGrupoNaJanela);
            if (guardadas > 0)
                MostrarMensagem(InfoBarSeverity.Informational, "Edições não validadas guardadas",
                    (guardadas == 1 ? "1 edição não validada de " : guardadas + " edições não validadas de ") + NomeDoGrupo(antigo)
                    + (guardadas == 1 ? " ficou guardada e volta" : " ficaram guardadas e voltam")
                    + " quando o grupo for selecionado de novo. Valide no ✓ ou descarte com Esc.");
        }
        pendentes.Limpar();
        grupoNaJanela = id;
        criacaoDoGrupoNaJanela = criacao;
    }

    /// <summary>Antes de preencher os controles, retoma as pendências e compara com o que está gravado agora.</summary>
    void RetomarPendenciasGuardadas(string id, Func<string, string> gravado)
    {
        if (pendentes.Guardadas(id, criacaoDoGrupoNaJanela) == 0) return;
        var voltaram = pendentes.Retomar(id, c => c == CampoJustificativa && sessao is { } s
            ? JustificativaGravada(s.Revisao.Projeto, id) : gravado(c), criacaoDoGrupoNaJanela);
        if (itemNasPropriedades == id && pendentes.Texto(CampoJustificativa) is { } instrucao)
            R.PropJustificativa.Text = instrucao;
        if (voltaram > 0)
            MostrarMensagem(InfoBarSeverity.Informational, "Edições não validadas de volta",
                (voltaram == 1 ? "1 edição não validada voltou" : voltaram + " edições não validadas voltaram") + " para as caixas de " + NomeDoGrupo(id) + ". Valide no ✓ ou descarte com Esc.");
    }

    // Contas e esquadrias são preenchidas antes das caixas de texto comuns.
    void RetomarPendenciasDaTabela(Projeto p, string linha) =>
        RetomarPendenciasGuardadas(linha, c => c == VereditoDaLinha.Campo
            ? VereditoGravado(p, linha) : TabelasRevisao.TextoEfetivo(p, linha, c) ?? "");

    string NomeDoGrupo(string id) =>
        id == TabelasRevisao.ProtocoloCapa ? "capa" : id == MapaDoRelatorio.Linha ? "localização"
        : TabelasRevisao.EhLinha(id) ? TabelasRevisao.Rotulo(id).ToLower(Formatos.Cultura)
        : id.StartsWith("grupo/", StringComparison.Ordinal) || id.StartsWith("modelo/", StringComparison.Ordinal) ? "texto do relatório"
        : sessao?.Revisao.Projeto is { } p && p.Item(id) is { } it && p.NumeroAtual(id) is { } n ? $"item {n:00}" : "item";

    /// <summary>Há um grupo que a janela pode mostrar: o mesmo teste, na mesma ordem, de <see cref="AtualizarPropriedades"/> (texto do
    /// modelo, figura, linha de tabela, item). Sem ele, a janela abria e o próprio AtualizarPropriedades a fechava no mesmo instante.</summary>
    internal bool HaGrupoParaJanela =>
        sessao?.Atual is not null && sessao.Revisao.Projeto is { } p
        && (textoModeloSelecionado is { } chave && TextosDoRelatorio?.ContainsKey(chave) == true
            || FiguraParaPropriedades(p, figuraSelecionada) is not null
            || LinhaSelecionada is not null
            || ItemSelecionado is not null);

    /// <summary>"Janela do grupo" na faixa (2026-11-29): antes ficava sempre habilitada e, sem nada selecionado, o clique abria a janela, que
    /// AtualizarPropriedades fechava na hora ("aparentemente não faz nada"). Agora só fica habilitada com um grupo selecionado (ou com a
    /// janela aberta, para fechá-la); desabilitada, a dica diz o motivo. Chamado no fim de cada AtualizarPropriedades e de AtualizarComandos.</summary>
    internal const string MotivoJanelaGrupoSemSelecao =
        "Selecione um item, uma linha de tabela, uma figura ou um texto nas folhas (ou um item na lista de seções) para abrir a janela dele.";

    void AtualizarComandoJanelaGrupo()
    {
        var motivo = FolhasOcultas ? "Volte às folhas do relatório para usar este comando."
            : sessao?.Atual is null ? "Abra ou importe um relatório para usar este comando."
            : JanelaGrupoAberta || HaGrupoParaJanela ? ""
            : MotivoJanelaGrupoSemSelecao;
        Faixa.Habilitar(ComandosApp.ExibirPropriedades, motivo.Length == 0);
        Faixa.DefinirDica(ComandosApp.ExibirPropriedades, motivo);
        Faixa.Ligar(ComandosApp.ExibirPropriedades, JanelaGrupoAberta);
    }

    /// <summary>Fecha a janela. Com edições não validadas, pergunta antes (Validar tudo, Descartar ou Voltar); false = o usuário voltou.</summary>
    internal async Task<bool> FecharJanelaGrupoAsync()
    {
        var versao = versaoJanelaGrupo;
        if (!await ResolverPendenciasAsync() || versao != versaoJanelaGrupo) return false;
        EncerrarInteracaoDaJanela();
        Movimento.JanelaFlutuante(R.JanelaGrupo, mostrar: false);
        Faixa.Ligar(ComandosApp.ExibirPropriedades, false);
        AtualizarComandoJanelaGrupo();
        return true;
    }

    // Dois comandos de fechamento não devem deixar uma segunda pergunta na fila do ContentDialog.
    bool perguntandoPendencias;

    // Uma resposta da IA pode alterar as caixas enquanto a pergunta está aberta.
    async Task<RespostaFechamento> PerguntarPendenciasDoGrupoAsync()
    {
        if (perguntandoPendencias) return RespostaFechamento.Voltar;
        var versao = versaoJanelaGrupo;
        var origem = sessao;
        if (PreparandoPreviaDoMapa)
        {
            // A geração troca a pendência das marcas pela versão que o usuário poderá validar.
            perguntandoPendencias = true;
            try
            {
                while (PreparandoPreviaDoMapa)
                {
                    await Task.WhenAll(previaDoQuadro, gerandoPrevia);
                    if (versao != versaoJanelaGrupo || !ReferenceEquals(sessao, origem)) return RespostaFechamento.Voltar;
                }
            }
            finally { perguntandoPendencias = false; }
            if (pendentes.Quantidade == 0) return RespostaFechamento.Validar;
        }
        var textos = pendentes.Todas();
        var ilegiveis = pendentes.Ilegiveis();
        RespostaFechamento resposta;
        perguntandoPendencias = true;
        try { resposta = await Perguntas.Atual.PerguntarFechamentoAsync(pendentes.Quantidade); }
        finally { perguntandoPendencias = false; }
        if (resposta == RespostaFechamento.Voltar || versao != versaoJanelaGrupo || !ReferenceEquals(sessao, origem))
            return RespostaFechamento.Voltar;
        if (!textos.SequenceEqual(pendentes.Todas()) || !ilegiveis.SequenceEqual(pendentes.Ilegiveis()))
        {
            MostrarMensagem(InfoBarSeverity.Warning, "Edições alteradas", "As edições mudaram enquanto a pergunta estava aberta. Confira o grupo e tente de novo.");
            return RespostaFechamento.Voltar;
        }
        if (resposta == RespostaFechamento.Validar && versoesDoMapa?.QuadroPendente is not null)
        {
            MostrarMensagem(InfoBarSeverity.Warning, "Quadro do terreno pendente",
                MotivoSemBaseDaPrevia ?? "Atualize o mapa do QGIS antes de validar. As escolhas foram mantidas.");
            return RespostaFechamento.Voltar;
        }
        return resposta == RespostaFechamento.Validar && !PendenciasLegiveis() ? RespostaFechamento.Voltar : resposta;
    }

    // A validação pode recompor as folhas enquanto o usuário continua digitando.
    // Só a mesma edição é consumida. As demais permanecem visíveis para nova conferência.
    void FinalizarPendenciaDoGrupo(string campo, string texto)
    {
        if (pendentes.Texto(campo) != texto) return;
        pendentes.Validado(campo);
        if (campo == VersoesDoMapa.Campo) versoesDoMapa?.Limpar();
    }

    /// <summary>Antes de fechar ou trocar de grupo: sem pendências, segue; com elas, pergunta. Validar aplica cada uma pela rota de sempre.</summary>
    internal async Task<bool> ResolverPendenciasAsync()
    {
        if (grupoNaJanela is not { } grupo || pendentes.Quantidade == 0 && !PreparandoPreviaDoMapa) return true;
        var versao = versaoJanelaGrupo;
        var resposta = await PerguntarPendenciasDoGrupoAsync();
        if (resposta == RespostaFechamento.Voltar) return false;
        // A escolha de veredito entra depois dos valores (o recálculo do valor respeita o veredito manual já dado).
        var todas = pendentes.Todas().OrderBy(t => OrdemDaPendencia(t.Campo)).ToList();
        if (resposta == RespostaFechamento.Descartar) DescartarPendenciasDoGrupo(todas);
        string? recusada = null;
        if (resposta == RespostaFechamento.Validar)
            foreach (var (campo, texto) in todas)
            {
                if (pendentes.Texto(campo) != texto) continue;
                var aplicou = false;
                await TentarAsync(async () => aplicou = await NaFilaDaRevisaoAsync(() =>
                {
                    if (versao != versaoJanelaGrupo || pendentes.Texto(campo) != texto) return Task.FromResult(false);
                    if (campo == VereditoDaLinha.Campo) return AplicarAsync(ComandoDoVereditoPendente(grupo, texto));
                    if (campo == VersoesDoMapa.Campo) return ValidarVersaoDoMapaAsync();
                    if (campo == CampoJustificativa) return AplicarAsync(new DefinirJustificativa(grupo, texto));
                    return EditarTextoAsync(grupo, campo, texto);
                }));
                if (versao != versaoJanelaGrupo) return false;
                if (!ValidacaoDaJanela.LimparPendencia(ValidacaoDaJanela.Decidir(aplicou, ultimosErros.Count > 0)))
                {
                    recusada ??= campo;
                    if (ultimosErros.Count == 0) MostrarMensagem(InfoBarSeverity.Warning, ValidacaoDaJanela.TituloDoAviso, ValidacaoDaJanela.Aviso(Editavel ? null : MotivoRevisaoIndisponivel()));
                }
                else FinalizarPendenciaDoGrupo(campo, texto);
            }
        AtualizarPropriedades();
        if (recusada is not null) VoltarAoCampoRecusado(recusada);
        return recusada is null && pendentes.Quantidade == 0;
    }

    string? avisoDeCampoRecusado;

    // Um quadro pode ter sido recolhido depois da digitação. Revele a caixa sem substituir o rascunho.
    void VoltarAoCampoRecusado(string campo)
    {
        if (!JanelaGrupoAberta || !pendentes.Pendente(campo) || CaixaDaJanela(campo) is not { } caixa) return;
        if (R.AvisoMensagem is { IsOpen: true, Severity: InfoBarSeverity.Warning, Title: "A alteração não foi aplicada" })
            avisoDeCampoRecusado = R.AvisoMensagem.Message;
        if (grupoNaJanela == Capa && LinhaDoCampoDaCapa(campo) is { } linha &&
            R.PropCapa.Children.OfType<Expander>().FirstOrDefault(e => Equals(e.Tag, linha)) is { } quadro)
            quadro.IsExpanded = true;
        var versao = versaoJanelaGrupo;
        DispatcherQueue.TryEnqueue(() =>
        {
            if (fechada || !JanelaGrupoAberta || versao != versaoJanelaGrupo || !pendentes.Pendente(campo) ||
                CaixaDaJanela(campo) != caixa || !caixa.IsLoaded || !caixa.IsEnabled) return;
            caixa.Focus(FocusState.Programmatic);
            caixa.StartBringIntoView(new BringIntoViewOptions { AnimationDesired = false });
        });
    }

    /// <summary>O fim de uma validação de caixa (6.1.0): a pendência sai só se a edição entrou; recusada, o aviso já está na tela; não
    /// aplicada sem aviso (fila ocupada, exceção engolida), a janela avisa e o texto fica na caixa, marcado como não validado.</summary>
    DesfechoDaValidacao ConcluirValidacao(string campo, bool aplicou)
    {
        var desfecho = ValidacaoDaJanela.Decidir(aplicou, ultimosErros.Count > 0);
        if (ValidacaoDaJanela.LimparPendencia(desfecho)) pendentes.Validado(campo);
        else if (desfecho == DesfechoDaValidacao.NaoAplicadaSemAviso)
            MostrarMensagem(InfoBarSeverity.Warning, ValidacaoDaJanela.TituloDoAviso, ValidacaoDaJanela.Aviso(Editavel ? null : MotivoRevisaoIndisponivel()));
        AtualizarRodapeDaJanela();
        return desfecho;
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
    void DescartarPendenciasDoGrupo(IEnumerable<(string Campo, string Texto)> todas)
    {
        var descartadas = todas.Concat(pendentes.Ilegiveis().Select(c => (c, ""))).ToList();
        pendentes.Limpar();
        foreach (var (campo, _) in descartadas)
            if (campo == VersoesDoMapa.Campo) DescartarVersaoDoMapa();
            else if (campo == CampoJustificativa)
            {
                if (itemNasPropriedades is { } id && sessao?.Revisao.Projeto is { } p) R.PropJustificativa.Text = JustificativaGravada(p, id);
            }
            else if (camposNoPainel.TryGetValue(campo, out var c))
            {
                c.Linha.TrocarTexto(c.Caixa.Tag as string ?? "");
                c.Linha.DefinirPendente(false);
            }
            else if (contasNoPainel.TryGetValue(campo, out var conta)) conta.Descartar();
            else if (iguaisNaJanela?.Campo == campo) iguaisNaJanela.Descartar();
            else if (minimoNaJanela?.Campo == campo) minimoNaJanela.Descartar();
            else if (vaosNaJanela.Values.FirstOrDefault(v => v.Campos.Contains(campo)) is { } vao) vao.Descartar();
            else DescartarNaCapa(campo);
        AtualizarContaDasEsquadrias();
        AtualizarRodapeDaJanela();
    }

    /// <summary>O grupo que um clique na folha abre, no formato do <see cref="grupoNaJanela"/>: o bloco do modelo (grupo-…, ou o texto
    /// avulso), a figura, ou o item/linha; null = área sem grupo.</summary>
    string? GrupoDoClique(string? refClicado, string? textoModelo)
    {
        if (textoModelo is not null && TextosDoRelatorio is { } t && t.TryGetValue(textoModelo, out var tm) && FiguraDoRef(refClicado) is null)
        {
            // Os textos da capa se editam na janela da capa (a linha capa/01), não como textos do modelo.
            if (GruposEspeciais.NaCapa(t, textoModelo) && sessao?.Revisao.Projeto is { } pj && TabelasRevisao.Existe(pj, TabelasRevisao.ProtocoloCapa))
                return TabelasRevisao.ProtocoloCapa;
            // E os da localização (e a imagem do mapa), na janela do mapa (a linha localizacao/01).
            if (GruposEspeciais.NaLocalizacao(t, textoModelo) && sessao?.Revisao.Projeto is { } pl && TabelasRevisao.Existe(pl, MapaDoRelatorio.Linha))
                return MapaDoRelatorio.Linha;
            var g = GruposEspeciais.GrupoParaAbrir(t, tm.Grupo ?? textoModelo);
            return g.StartsWith("grupo-", StringComparison.Ordinal) ? "grupo/" + g : "modelo/" + g;
        }
        if (FiguraDoRef(refClicado) is { } fig) return fig;
        return refClicado;
    }

    /// <summary>O usuário escolheu "Voltar" na pergunta das edições não validadas feita por Salvar, Exportar ou Fechar: quem chamou para.</summary>
    internal bool VoltouNasPendencias { get; private set; }

    /// <summary>A caixa de um campo na janela (o roteiro digita nela).</summary>
    internal TextBox? CaixaDaJanela(string campo) => camposNoPainel.TryGetValue(campo, out var c) ? c.Caixa : caixasDosQuadros.GetValueOrDefault(campo);

    /// <summary>Salvar, Exportar e Fechar com edições não validadas na janela: pergunta (Validar tudo, Descartar, Voltar). Validar aplica
    /// cada uma já dentro da vez do comando (sem a fila). Uma edição recusada pela conferência volta a ficar pendente e vira a recusa que
    /// quem fecha o relatório pergunta antes de deixar para trás. Devolve se o projeto mudou e a primeira recusa.</summary>
    async Task<(bool Mudou, RecusaDeEdicao? Recusa)> AplicarPendenciasNaVezAsync(SessaoEdicao s)
    {
        VoltouNasPendencias = false;
        if (grupoNaJanela is not { } grupo || pendentes.Quantidade == 0 && !PreparandoPreviaDoMapa) return (false, null);
        var versao = versaoJanelaGrupo;
        var resposta = await PerguntarPendenciasDoGrupoAsync();
        if (resposta == RespostaFechamento.Voltar || !ReferenceEquals(sessao, s)) { VoltouNasPendencias = true; return (false, null); }
        var todas = pendentes.Todas().OrderBy(t => OrdemDaPendencia(t.Campo)).ToList();
        if (resposta == RespostaFechamento.Descartar) DescartarPendenciasDoGrupo(todas);
        var mudou = false;
        RecusaDeEdicao? recusa = null;
        if (resposta == RespostaFechamento.Validar)
            foreach (var (campo, texto) in todas)
            {
                if (pendentes.Texto(campo) != texto) continue;
                var c = campo == VereditoDaLinha.Campo ? ComandoDoVereditoPendente(grupo, texto)
                    : campo == VersoesDoMapa.Campo ? ComandoDaVersaoDoMapa()
                    : campo == CampoJustificativa ? new DefinirJustificativa(grupo, texto)
                    : ComandoDeEdicao(s.Revisao.Projeto, grupo, campo, texto);
                if (c is null) { VoltouNasPendencias = true; break; }
                var erros = new List<string>();
                try
                {
                    var candidato = s.Revisao.Testar(c);
                    await Task.Run(() => s.Recompositor.Preparar(candidato));
                    if (versao != versaoJanelaGrupo || !ReferenceEquals(sessao, s)) { VoltouNasPendencias = true; break; }
                    if (pendentes.Texto(campo) != texto) continue;
                    if (campo == VersoesDoMapa.Campo)
                        pendentes.ConferirPendenciasDoMapa(s.Revisao.Projeto, candidato, grupo);
                    mudou |= s.Revisao.Aplicar(c) is not null;
                    FinalizarPendenciaDoGrupo(campo, texto);
                    if (campo == VersoesDoMapa.Campo) AtualizarPropriedades();
                    continue;
                }
                catch (ComandoRecusadoException e) { erros.Add(e.Message); }
                catch (RecomposicaoRecusadaException e) { erros.AddRange(e.Erros); }
                if (versao != versaoJanelaGrupo || !ReferenceEquals(sessao, s)) { VoltouNasPendencias = true; break; }
                if (pendentes.Texto(campo) != texto) continue;
                ultimosErros.AddRange(erros);
                recusa ??= new RecusaDeEdicao(grupo, campo, texto, string.Join(" ", erros.Distinct().Take(3)));
            }
        AtualizarPropriedades();
        if (recusa is not null) VoltarAoCampoRecusado(recusa.Campo);
        if (pendentes.Ilegiveis().Count > 0 || pendentes.Todas().Except(todas).Any())
        {
            VoltouNasPendencias = true;
            MostrarMensagem(InfoBarSeverity.Warning, "Edição em andamento", "O grupo mudou durante a validação. Confira as edições pendentes antes de continuar.");
        }
        return (mudou, recusa);
    }

    /// <summary>A ordem em que as pendências entram ao validar tudo: a versão do desenho primeiro (os textos digitados depois valem sobre
    /// ela), o veredito por último (o recálculo do valor respeita o veredito manual já dado).</summary>
    static int OrdemDaPendencia(string campo) => campo == VersoesDoMapa.Campo ? 0 : campo == VereditoDaLinha.Campo ? 2 : 1;

    /// <summary>A largura mínima da janela do grupo (área das folhas estreita); abaixo de <see cref="LarguraEstreitaJanelaGrupo"/> a faixa e
    /// o rodapé empilham.</summary>
    internal const double LarguraMinimaJanelaGrupo = 320;
    const double LarguraEstreitaJanelaGrupo = 472;
    bool? janelaGrupoEstreita;

    /// <summary>5.2.1: estreita, a chave "No relatório" desce para baixo da situação e os botões do rodapé, para baixo do estado.</summary>
    void EstreitarJanelaGrupo(double largura)
    {
        var estreita = largura < LarguraEstreitaJanelaGrupo;
        // O arraste só altera as coordenadas. Reaplicar padding e grade a cada
        // evento do ponteiro invalidava a disposição do conteúdo longo.
        if (janelaGrupoEstreita == estreita) return;
        janelaGrupoEstreita = estreita;
        // A moldura está atrás dos comandos e não desconta sua borda no layout.
        var margem = GeometriaDoMotor.Recuo(MotorInterface.RaioJanelaGrupo.TopLeft, MotorInterface.Raio.TopLeft, 0);
        R.JanelaGrupoCabecalho.Padding = new Thickness(margem, margem, margem, 4);
        R.PropConteudo.Padding = new Thickness(margem, 4, margem, margem);
        R.JanelaGrupoRodape.Padding = new Thickness(margem, 12, margem, margem);
        R.PropTitulo.FontSize = estreita ? Tipografia.Bloco : Tipografia.Resumo;
        Grid.SetRow(R.PropNoPdf, estreita ? 1 : 0);
        Grid.SetColumn(R.PropNoPdf, estreita ? 0 : 1);
        R.PropNoPdf.Margin = new Thickness(0, estreita ? 4 : 0, 0, 0);
        R.PropNoPdf.HorizontalAlignment = estreita ? HorizontalAlignment.Left : HorizontalAlignment.Stretch;
        Grid.SetRow(R.JanelaGrupoRodapeBotoes, estreita ? 1 : 0);
        Grid.SetColumn(R.JanelaGrupoRodapeBotoes, estreita ? 0 : 1);
        Grid.SetColumnSpan(R.JanelaGrupoRodapeBotoes, estreita ? 2 : 1);
        Grid.SetColumnSpan(R.JanelaGrupoRodapeEstado, estreita ? 2 : 1);
        R.JanelaGrupoRodape.RowSpacing = estreita ? 8 : 0;
        // A coluna da direita fica vazia quando estreita: o espaço entre as colunas não sobra (revisão 5.2.1, M7).
        R.JanelaGrupoFaixa.ColumnSpacing = estreita ? 0 : 12;
        R.JanelaGrupoRodape.ColumnSpacing = estreita ? 0 : 8;
    }

    Point LimitarJanelaGrupo(Point p) => ArrasteDeJanela.Limitar(p, R.JanelaGrupo.Width,
        Math.Min(R.JanelaGrupo.ActualHeight, R.JanelaGrupo.MaxHeight), R.AreaCentral.ActualWidth, R.AreaCentral.ActualHeight);

    void MoverJanelaGrupo(Point destino)
    {
        posicaoJanelaGrupo = destino;
        var p = LimitarJanelaGrupo(destino);
        // Mova a camada, deixando o Visual da janela livre para o zoom de abertura.
        // A amostra se desloca ao contrário para ficar alinhada à folha sob o vidro.
        var delta = new System.Numerics.Vector3((float)(p.X - Canvas.GetLeft(R.JanelaGrupo)),
            (float)(p.Y - Canvas.GetTop(R.JanelaGrupo)), 0);
        if (R.CamadaJanelaGrupo.Translation == delta) return;
        R.CamadaJanelaGrupo.Translation = delta;
        R.CoresDaFolha.Translation = -delta;
    }

    /// <summary>A janela fica junto à borda direita das folhas (ou onde o usuário a arrastou), sempre dentro da área das folhas.</summary>
    void PosicionarJanelaGrupo(double? direitaFixa = null)
    {
        // Soltar, redimensionar ou mudar de escala consolida o arraste no layout.
        R.CamadaJanelaGrupo.Translation = default;
        R.CoresDaFolha.Translation = default;
        var area = R.AreaCentral;
        if (area.ActualWidth <= 0 || area.ActualHeight <= 0) return;
        const double margem = DisposicaoVisor.Margem;
        var alturaMaxima = Math.Min(area.ActualHeight, Math.Max(240, area.ActualHeight - 2 * margem));
        if (R.JanelaGrupo.MaxHeight != alturaMaxima) R.JanelaGrupo.MaxHeight = alturaMaxima;
        var largura = Math.Max(Math.Min(LarguraMinimaJanelaGrupo, area.ActualWidth), Math.Min(R.AlcaGrupo.Preferida, area.ActualWidth - 2 * margem));
        // Ao cancelar, a largura preferida pode exceder a área disponível. Volte pelo tamanho visível.
        if (direitaFixa is { } direita && posicaoJanelaGrupo is { } pos)
            posicaoJanelaGrupo = new Point(Math.Max(0, direita - largura), pos.Y);
        if (R.JanelaGrupo.Width != largura) R.JanelaGrupo.Width = largura;
        EstreitarJanelaGrupo(largura);
        var padrao = new Point(area.ActualWidth - largura - margem, margem);
        var p = LimitarJanelaGrupo(posicaoJanelaGrupo ?? padrao);
        Microsoft.UI.Xaml.Controls.Canvas.SetLeft(R.JanelaGrupo, p.X);
        Microsoft.UI.Xaml.Controls.Canvas.SetTop(R.JanelaGrupo, p.Y);
        Microsoft.UI.Xaml.Controls.Canvas.SetLeft(R.CoresDaFolha, -p.X);
        Microsoft.UI.Xaml.Controls.Canvas.SetTop(R.CoresDaFolha, -p.Y);
    }

    // A camada do WebView2 não aparece no fundo que o pincel XAML desfoca.
    // Amostrar só após o movimento da folha assentar e descartar o resultado ao mudar de sessão.
    readonly DispatcherTimer esperaCores = new() { Interval = TimeSpan.FromMilliseconds(Ritmo.Abrir + 16) };
    bool amostrandoCores;

    void AgendarCoresDaFolha()
    {
        if(R.FundoDaJanelaGrupo.Visibility==Visibility.Collapsed)return;
        if (fechada || !JanelaGrupoAberta || !NaTelaDasFolhas) return;
        esperaCores.Stop();
        esperaCores.Start();
    }

    async void AmostrarCoresDaFolha(object? sender, object e)
    {
        if (amostrandoCores) return;
        esperaCores.Stop();
        var navegador = R.Navegador;
        var origem = sessao;
        var versao = versaoJanelaGrupo;
        if (fechada || origem is null || !JanelaGrupoAberta || !NaTelaDasFolhas ||
            navegador.CoreWebView2 is not { } web || navegador.ActualWidth < 1 || navegador.ActualHeight < 1 ||
            R.CoresDaFolha.XamlRoot is null || !Movimento.TransparenciaPermitida) return;
        amostrandoCores = true;
        try
        {
            using var fluxo = new Windows.Storage.Streams.InMemoryRandomAccessStream();
            // Preservar o alfa do Mica nos vãos e nas margens da folha. Em JPEG esses pixels viram preto sob o acrílico.
            await web.CapturePreviewAsync(Microsoft.Web.WebView2.Core.CoreWebView2CapturePreviewImageFormat.Png, fluxo);
            if (fechada || origem != sessao || versao != versaoJanelaGrupo || !JanelaGrupoAberta || esperaCores.IsEnabled) return;
            fluxo.Seek(0);
            var larguraAlvo = navegador.ActualWidth / 8;
            var decodificador = await BitmapDecoder.CreateAsync(fluxo);
            var escala = Math.Min(larguraAlvo / decodificador.PixelWidth,
                256d / Math.Max(decodificador.PixelWidth, decodificador.PixelHeight));
            var largura = Math.Max(1, (int)Math.Round(decodificador.PixelWidth * escala));
            var altura = Math.Max(1, (int)Math.Round(decodificador.PixelHeight * escala));
            var reduzir = new BitmapTransform
            {
                ScaledWidth = (uint)largura, ScaledHeight = (uint)altura, InterpolationMode = BitmapInterpolationMode.Fant
            };
            var dados = await decodificador.GetPixelDataAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied, reduzir,
                ExifOrientationMode.IgnoreExifOrientation, ColorManagementMode.DoNotColorManage);
            if (fechada || origem != sessao || versao != versaoJanelaGrupo || !JanelaGrupoAberta || esperaCores.IsEnabled) return;
            var pixels = dados.DetachPixelData();
            AmostraDoPapel.RetirarBranco(pixels);
            var cores = new Microsoft.UI.Xaml.Media.Imaging.WriteableBitmap(largura, altura);
            using (var destino = cores.PixelBuffer.AsStream()) destino.Write(pixels);
            cores.Invalidate();
            R.CoresDaFolha.Width = navegador.ActualWidth;
            R.CoresDaFolha.Height = navegador.ActualHeight;
            R.CoresDaFolha.Source = cores;
        }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or InvalidOperationException or ArgumentException)
        {
            // Durante a navegação o WebView pode estar sem quadro. O acrílico nativo continua disponível.
            if (!fechada && versao == versaoJanelaGrupo) R.CoresDaFolha.Source = null;
        }
        finally { amostrandoCores = false; }
    }

    /// <summary>Arrastar pelo cabeçalho move a janela (os botões do cabeçalho continuam clicáveis).</summary>
    void LigarArrasteDaJanelaGrupo()
    {
        double? DireitaDoGrupo() => posicaoJanelaGrupo is null ? null : Canvas.GetLeft(R.JanelaGrupo) + R.JanelaGrupo.Width;
        R.AlcaGrupo.LimiteDeAjuste = DireitaDoGrupo;
        R.AlcaGrupo.Ligar(R.JanelaGrupo, 600, () => PosicionarJanelaGrupo(R.AlcaGrupo.LimiteAoPressionar ?? DireitaDoGrupo()));
        ArrasteDeJanela.Ligar(R.JanelaGrupoCabecalho, R.JanelaGrupo, R.AreaCentral, MoverJanelaGrupo, p =>
        {
            posicaoJanelaGrupo = p;
            PosicionarJanelaGrupo();
        });
        esperaCores.Tick += AmostrarCoresDaFolha;
        Closed += (_, _) => esperaCores.Stop();
        R.JanelaGrupo.RegisterPropertyChangedCallback(UIElement.VisibilityProperty, (_, _) =>
        {
            if (JanelaGrupoAberta) return;
            esperaCores.Stop();
            R.CoresDaFolha.Source = null;
        });
        R.AreaCentral.SizeChanged += (_, _) =>
        {
            if (!JanelaGrupoAberta) return;
            filaDeLayout.Solicitar(AjusteDeLayout.JanelaGrupo);
            AgendarCoresDaFolha();
        };
        R.JanelaGrupo.SizeChanged += (_, _) =>
        {
            Movimento.CentralizarZoom(R.JanelaGrupo);
            if (JanelaGrupoAberta) filaDeLayout.Solicitar(AjusteDeLayout.JanelaGrupo);
        };
        R.JanelaGrupo.KeyDown += async (_, e) =>
        {
            if (e.Key != Windows.System.VirtualKey.Escape || e.Handled) return;
            e.Handled = true;
            await FecharJanelaGrupoAsync();
        };
    }

    /// <summary>Propriedades do item ou da linha selecionada.</summary>
    void AtualizarPropriedades()
    {
        if (fechada) return;
        atualizandoPropriedades = true;
        valoresNaJanela = ambienteNaJanela = capaNaJanela = mapaNaJanela = false;
        avisoDoRodape = null;
        R.PropAvisoConferir.IsOpen = false;
        ToolTipService.SetToolTip(R.PropId, null);
        // 6.1.0: ao abrir ou trocar de grupo a janela rola para o topo; ao remontar o mesmo grupo (depois de um ✓) fica onde estava.
        var grupoAntes = grupoNaJanela;
        var rolagemAntes = R.PropRolagem.VerticalOffset;
        grupoMudouNaAtualizacao = false;
        R.PropReauditar.Visibility = Visibility.Collapsed;   // 2026-11-29: só no item de um relatório reauditável (abaixo)
        R.PropEnsinar.Visibility = Visibility.Collapsed;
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
                // A seleção deixou de existir. Fechar sem animar evita mostrar uma janela vazia durante a limpeza.
                Movimento.JanelaFlutuante(R.JanelaGrupo, mostrar: false, animar: false);
                itemNasPropriedades = null;
                TrocarGrupoNaJanela(null);
                assinaturaCampos = assinaturaEsquadrias = "";
                camposNoPainel.Clear();
                R.PropCampos.Children.Clear();
                R.PropTitulo.Text = "";
                R.PropId.Text = "";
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
            ToolTipService.SetToolTip(R.PropId, "Código interno: " + it.Id);
            R.PropNoPdf.IsOn = it.Incluido;
            R.PropNoPdf.IsEnabled = editavel;

            var efetiva = SituacaoEfetiva(it);
            R.PropSituacao.Situacao = efetiva;
            R.PropSituacao.IsEnabled = editavel && it.Incluido;
            var original = it.Situacao.Original is JsonValue v && v.TryGetValue<string>(out var so) ? so : null;
            R.PropSituacaoOriginal.Text = it.Criado ? "Item criado na revisão (sem original)"
                : original == "DECISAO_DO_ANALISTA" ? ""
                : "Original: " + TextoSituacao(original) + (it.Situacao.Revisada is null ? " (sem revisão)" : " · revisada");
            R.JanelaGrupoFaixaSituacao.Visibility = efetiva == "DECISAO_DO_ANALISTA" && R.PropSituacaoOriginal.Text.Length == 0
                ? Visibility.Collapsed : Visibility.Visible;

            // A justificativa que o usuário está digitando (com o foco na caixa) não é trocada pelo valor gravado do mesmo item.
            var digitando = itemNasPropriedades == it.Id && (TemFoco(R.PropJustificativa) || pendentes.Pendente(CampoJustificativa));
            if (!digitando) R.PropJustificativa.Text = it.Situacao.Justificativa ?? "";
            R.PropJustificativa.IsEnabled = editavel && it.Incluido; // item excluído: a instrução da IA fica só para leitura
            R.PropJustificativaAviso.Visibility = Visibility.Collapsed; // a justificativa não é mais exigida (28/11/2026)
            // Correções 2026-11-16: o botão da IA existe em todo item incluído (antes só com a situação revisada); a justificativa é a
            // instrução. Quando ela (ou a situação) muda depois dos textos, o aviso pede o reajuste — nada dispara sozinho.
            R.PropAjustarTexto.Visibility = it.Incluido ? Visibility.Visible : Visibility.Collapsed;
            R.PropEnsinar.Visibility = Visibility.Visible;
            R.PropEnsinar.IsEnabled = !ajustandoComIa;
            R.PropAjustarRotulo.Text = "Ajustar o item com a IA";
            R.JanelaGrupoIaDoGrupo.Visibility = Visibility.Visible;
            R.PropAjustarIcone.Glyph = Glifos.Ia;
            Dicas.SetDescricao(R.PropAjustarTexto, "A IA reajusta o item inteiro (verificação, providência, base legal, referência e, se a justificativa pedir, a situação), com o texto curto como o original. Um Desfazer volta tudo.");
            R.PropAjustarTexto.IsEnabled = editavel && it.Incluido && !ajustandoComIa;
            R.PropAjustarAviso.Text = "A justificativa mudou: reajuste o item (o botão abaixo) ou edite os textos.";
            R.PropAjustarAviso.Visibility = it.Incluido && sessao!.Revisao.ReajustePendente(it.Id) ? Visibility.Visible : Visibility.Collapsed;
            itemNasPropriedades = it.Id;

            var id = it.Id;
            MontarCampos(id, Campos.Editaveis.Select((c, k) => (c, NomesCampos[k])).ToList(), editavel && it.Incluido,
                efetivo: c => DadosEfetivos.TextoEfetivo(p, it, c) ?? "",
                original: c => !it.Campos.TryGetValue(c, out var ct) || ct.Ausente ? (it.Criado ? "(item criado na revisão)" : "(ausente no original)")
                    : ct.Original is JsonValue ov && ov.TryGetValue<string>(out var os) ? Citacoes.Imprimir(os, x => p.NumeroAtual(x), x => p.Item(x)?.NumeroOriginal)
                    : "(sem texto)",
                alterado: c => !it.Criado && it.Campos.TryGetValue(c, out var ct) && ct.Revisado is not null,
                dicaRestaurar: "Volta este campo ao texto original recebido da IA.");
            MostrarObsAConferirNaJanela(p, it, editavel && it.Incluido);
            MostrarReauditarNaJanela(it);
            R.PropRestaurarOriginal.IsEnabled = editavel && !it.Criado && TemRevisao(it);
            AtualizarDicasDasAcoesDePropriedades(it.Criado ? "Este item foi criado na revisão." : null);
            MontarHistoricoDoPainel(p, it.Id);
        }
        finally
        {
            if (!ambienteNaJanela) LimparAmbiente();
            if (!valoresNaJanela) LimparValores();
            if (!capaNaJanela) LimparCapa();
            if (!mapaNaJanela) LimparMapa();
            else R.PropSituacao.Visibility = Visibility.Collapsed;   // a localização usa o menu próprio (LimparMapa a mostra de novo)
            atualizandoPropriedades = false;
            AtualizarComandoJanelaGrupo();
            if (JanelaGrupoAberta)
            {
                if (RolagemDaJanela.VoltarAoTopo(grupoAntes, grupoNaJanela, abrindoJanela)) RolarJanelaParaOTopo();
                else ManterRolagemDaJanela(rolagemAntes);
            }
        }
    }

    /// <summary>Propriedades de uma linha de tabela: rótulo e nome, situação (original e revisada), justificativa, IA, as esquadrias (num
    /// ambiente), cada texto da linha e o histórico dela. "No PDF" fica marcado e desligado: a linha não se exclui.</summary>
    void MontarPropriedadesLinha(Projeto p, string linha)
    {
        if (linha == TabelasRevisao.ProtocoloCapa) { MontarPropriedadesCapa(p); return; }
        if (linha == EdificacoesDoRelatorio.Linha) { MontarPropriedadesEdificacoes(p); return; }
        var editavel = Editavel;
        R.PropVazio.Visibility = Visibility.Collapsed;
        R.PropRolagem.Visibility = Visibility.Visible;
        R.PropId.Text = TabelasRevisao.Rotulo(linha).ToUpper(Formatos.Cultura);
        R.PropTitulo.Text = TabelasRevisao.TextoEfetivo(p, linha, "nome") is { Length: > 0 } nome ? nome : TabelasRevisao.Rotulo(linha);
        R.PropNoPdf.IsOn = TextosRevisados.CampoVisivel(p, linha, "");
        R.PropNoPdf.IsEnabled = editavel &&
            TabelasRevisao.TentarLer(linha, out var bloco, out _) && bloco is TabelasRevisao.Ambientes or TabelasRevisao.Indices or TabelasRevisao.Localizacao;

        var efetiva = TabelasRevisao.SituacaoDeItem(TabelasRevisao.SituacaoEfetiva(p, linha));
        R.JanelaGrupoFaixaSituacao.Visibility = efetiva is null ? Visibility.Collapsed : Visibility.Visible;
        R.PropSituacao.Situacao = efetiva;
        R.PropSituacao.IsEnabled = editavel;
        p.Linhas.TryGetValue(linha, out var rev);
        R.PropSituacaoOriginal.Text = "Original: " + TextoSituacao(TabelasRevisao.SituacaoDeItem(TabelasRevisao.SituacaoOriginal(p, linha)) ?? TabelasRevisao.SituacaoOriginal(p, linha))
                                      + (rev?.Situacao is null ? " (sem revisão)" : " · revisada");

        var digitando = itemNasPropriedades == linha && (TemFoco(R.PropJustificativa) || pendentes.Pendente(CampoJustificativa));
        if (!digitando) R.PropJustificativa.Text = rev?.Justificativa ?? "";
        R.PropJustificativa.IsEnabled = editavel;
        R.PropJustificativaAviso.Visibility = Visibility.Collapsed;
        R.PropAjustarTexto.Visibility = Visibility.Visible;
        R.PropAjustarTexto.IsEnabled = editavel && !ajustandoComIa;
        var pendente = sessao!.Revisao.ReajustePendente(linha);
        R.PropAjustarRotulo.Text = "Rever com a IA";
        R.JanelaGrupoIaDoGrupo.Visibility = Visibility.Visible;
        R.PropAjustarIcone.Glyph = Glifos.Ia;
        Dicas.SetDescricao(R.PropAjustarTexto, "A IA revê a tabela a partir desta linha e considera a justificativa que você escreveu. Você pode desfazer a revisão.");
        R.PropAjustarAviso.Text = "A justificativa mudou. Você pode rever a linha com a IA ou editar os textos.";
        R.PropAjustarAviso.Visibility = pendente ? Visibility.Visible : Visibility.Collapsed;
        itemNasPropriedades = linha;

        // Num ambiente (docs/esbocos-janela/3-ambiente.png): as seções Ambiente, Esquadrias (vãos) e Mínimo exigido com linhas próprias;
        // as caixas de texto do nome, da base do mínimo (e dos valores sem número legível) vão para a vaga delas; o resto, para Textos.
        var ambiente = MontarEsquadrias(p, linha, editavel);
        var caminhos = TabelasRevisao.Caminhos(TabelasRevisao.Original(p, linha)!)
            .Where(c => !ambiente || !camposDoAmbiente.Contains(c))
            .Select(c => (c, ambiente ? NomeNoAmbiente(c) : TabelasRevisao.NomeDoCampo(c))).ToList();
        // Num índice (docs/esbocos-janela/2-indice.png): a seção Valores com as contas (caixas de número e menus); um valor sem conta
        // legível fica na mesma seção como caixa de texto. O resto (nome, descrição, texto da situação) vai para Textos.
        Func<string, Panel?>? vagaDe = null;
        Func<string, string>? orientacao = null;
        Func<string, string>? campoDeVisibilidade = null;
        if (TabelasRevisao.TentarLer(linha, out var blocoDaLinha, out _) && blocoDaLinha == TabelasRevisao.Indices)
        {
            var contas = MontarValores(p, linha, caminhos.Select(c => c.Item1).ToList(), editavel, rev);
            caminhos = caminhos.Where(c => !contas.Contains(c.Item1)).ToList();
            vagaDe = c => vagasDosValores.GetValueOrDefault(c);
        }
        else if (blocoDaLinha == TabelasRevisao.Localizacao)
        {
            // A localização (docs/esbocos-janela/10-mapa.png): situação em menu, prévia do mapa, "Atualizar do QGIS", quadro do terreno,
            // "Ajustar o mapa com a IA" e os dados da base; a caixa do texto da seção vai para "Texto da seção".
            // 6.1.0: os valores da ficha ("Dados do imóvel") são caixas editáveis (dados/N/valor), com o rótulo da linha como nome e a marca
            // "aparece" ligada à visibilidade da linha pelo rótulo; a conclusão da localização fica no fim.
            var textoDaSecao = MontarMapaNaJanela(p, editavel);
            vagaDe = c => c == "texto" ? textoDaSecao : vagasDosDados.GetValueOrDefault(c);
            orientacao = c => c == "texto" ? OrientacaoDoTextoDoMapa : OrientacaoDosCampos.Para(c, linha);
            campoDeVisibilidade = c => MapaDoRelatorio.VisibilidadeDoValor(p, c);
            caminhos = caminhos.Where(c => c.Item1 == "texto" || MapaDoRelatorio.RotuloDoValor(p, c.Item1) is not null)
                .Select(c => (c.Item1, c.Item1 == "texto" ? "Conclusão da localização" : MapaDoRelatorio.RotuloDoValor(p, c.Item1)!)).ToList();
        }
        else if (ambiente)
        {
            vagaDe = c => VagaNoAmbiente(c) is { } vaga ? vagasDoAmbiente.GetValueOrDefault(vaga) : null;
            orientacao = c => VagaNoAmbiente(c) == "minimo" ? OrientacaoDosCampos.DoAmbiente("minimo") : OrientacaoDosCampos.Para(c, linha);
            R.PropTextosTitulo.Visibility = caminhos.Any(c => VagaNoAmbiente(c.Item1) is null) ? Visibility.Visible : Visibility.Collapsed;
        }
        MontarCampos(linha, caminhos, editavel,
            efetivo: c => TabelasRevisao.TextoEfetivo(p, linha, c) ?? "",
            original: c => TabelasRevisao.TextoOriginal(p, linha, c) ?? "",
            alterado: c => rev?.Campos.ContainsKey(c) == true,
            dicaRestaurar: "Volta este texto ao original recebido da IA.", orientacao: orientacao, vagaDe: vagaDe, campoDeVisibilidade: campoDeVisibilidade);
        R.PropRestaurarOriginal.IsEnabled = editavel && (rev?.Revisada == true || linha == MapaDoRelatorio.Linha && MapaRevisado(p));
        AtualizarDicasDasAcoesDePropriedades();
        MontarHistoricoDoPainel(p, linha);
        MostrarReauditarComInstrucaoNaJanela(linha);   // 2026-12-02: só nas tabelas grandes, num relatório reauditável
    }

    void MontarPropriedadesEdificacoes(Projeto p)
    {
        const string id = EdificacoesDoRelatorio.Linha;
        PrepararPropriedadesDeTexto("Localização", "Edificações existentes", TextosRevisados.CampoVisivel(p, id, ""));
        p.Linhas.TryGetValue(id, out var rev);
        var caminhos = TabelasRevisao.Caminhos(TabelasRevisao.Original(p, id)!);
        var temTabela = caminhos.Count > 1;
        string Rotulo(string campo)
        {
            if (campo == "texto") return temTabela ? "Texto no lugar da tabela" : "Texto da seção";
            if (campo.StartsWith("bci/", StringComparison.Ordinal) &&
                TabelasRevisao.TextoOriginal(p, id, campo.Replace("/valor", "/rotulo", StringComparison.Ordinal)) is { Length: > 0 } rotulo)
                return "BCI · " + rotulo;
            return TabelasRevisao.NomeDoCampo(campo);
        }
        var orientacao = temTabela
            ? "O texto substitui a tabela no relatório. Para voltar à tabela, apague o texto e confirme. Se alterar as áreas, confira os totais."
            : "Informe a situação do lote. Esta seção não tem tabela para exibir.";
        MontarCampos(id, caminhos.Select(c => (c, Rotulo(c))).ToList(), Editavel,
            efetivo: c => TabelasRevisao.TextoEfetivo(p, id, c) ?? "",
            original: c => TabelasRevisao.TextoOriginal(p, id, c) ?? "",
            alterado: c => rev?.Campos.ContainsKey(c) == true,
            dicaRestaurar: "Restaura o valor original do campo.",
            orientacao: c => c == "texto" ? orientacao : "");
        R.PropRestaurarOriginal.IsEnabled = Editavel && rev?.Revisada == true;
        AtualizarDicasDasAcoesDePropriedades();
        MontarHistoricoDoPainel(p, id);
    }

    // Os atalhos validam só o campo de texto. Os dados da base e as demais edições continuam disponíveis.
    static PainelQuebra AcoesDasEdificacoes(LinhaDeCampo linha, bool temTabela)
    {
        var acoes = new PainelQuebra { Espaco = 8, EspacoLinhas = 8 };
        void Adicionar(string nome, string glifo, string dica, string texto)
        {
            var botao = new Button { Content = nome };
            IconeDeAcao.SetGlifo(botao, glifo);
            Dicas.Aplicar(botao, nome, dica);
            void Atualizar() => botao.IsEnabled = !linha.Caixa.IsReadOnly && TextoEditado.Normalizar(linha.Caixa.Text) != texto;
            Atualizar();
            linha.Caixa.TextChanged += (_, _) => Atualizar();
            botao.Click += async (_, _) =>
            {
                linha.Caixa.Text = texto;
                await linha.ValidarAsync();
            };
            acoes.Children.Add(botao);
        }
        Adicionar("Sem edificação no lote", Glifos.Marca, "Registra no relatório que o lote não tem edificação.", EdificacoesDoRelatorio.SemEdificacao);
        if (temTabela) Adicionar("Usar tabela", Glifos.Tabela, "Limpa o texto e volta a exibir os dados da tabela.", "");
        return acoes;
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
        Func<string, Panel?>? vagaDe = null, Func<string, string>? campoDeVisibilidade = null)
    {
        // Outro grupo na janela: as pendências do anterior ficam guardadas se ninguém perguntou por elas (6.1.0).
        TrocarGrupoNaJanela(id);
        RetomarPendenciasGuardadas(id, efetivo);
        var ehGrupo = id.StartsWith("grupo/", StringComparison.Ordinal);
        string CampoVisivel(string c) => campoDeVisibilidade?.Invoke(c) ?? c;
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
                var edificacoes = id == EdificacoesDoRelatorio.Linha;
                var podeOcultar = ehGrupo ? TextosDoRelatorio?.ContainsKey(campo) == true
                    : !edificacoes && chaveNota is null && !id.StartsWith("modelo/", StringComparison.Ordinal);
                var ajuda = orientacao?.Invoke(campo) ?? OrientacaoDosCampos.Para(campo, id);
                var linha = new LinhaDeCampo(campo, rotulo, ajuda, editavel, podeOcultar, semColunaDaMarca: edificacoes);
                if (edificacoes)
                {
                    linha.Ia.Visibility = Visibility.Collapsed;
                    if (campo == "texto") destino.Children.Add(AcoesDasEdificacoes(linha, campos.Count > 1));
                }
                ToolTipService.SetToolTip(linha.Restaurar, dicaRestaurar);
                linha.AoDigitar += (c, texto) =>
                {
                    if (grupoNaJanela != id || !camposNoPainel.TryGetValue(c, out var atual) || atual.Linha != linha) return;
                    RegistrarDigitacaoDaJanela(c, texto, linha.Caixa.Tag as string ?? "");
                };
                linha.AoValidar += (c, texto) => ValidarCampoDaJanelaAsync(id, c, texto, linha);
                linha.AoPedirIa += (c, pedido) => PedirIaParaCampoAsync(c, linha, antes => PedirTextoDaIaAsync(id, c, pedido, antes));
                linha.AoRestaurar += c =>
                {
                    pendentes.Validado(c);
                    linha.TrocarTexto(linha.Caixa.Tag as string ?? "");
                    return TentarAsync(() => restaurarCampo?.Invoke(c) ?? AplicarAsync(new RestaurarCampo(id, c)));
                };
                linha.AoMudarVisibilidade += (c, visivel) => TentarAsync(() =>
                    ehGrupo && TextosDoRelatorio?.GetValueOrDefault(c) is { } membro
                        ? AplicarAsync(new DefinirTextoDoModelo(c, membro.Atual == membro.Original ? null : membro.Atual, visivel))
                        : AplicarAsync(new DefinirVisibilidadeDoCampo(id, CampoVisivel(c), visivel)));
                camposNoPainel[campo] = new CampoNoPainel(linha, nome, ajuda);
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
                : projeto is null ? null : TextosRevisados.CampoVisivel(projeto, id, CampoVisivel(campo));
            linha.Mostrar(efetivo(campo), alterado(campo), visivel, pendentes.Pendente(campo));
            // Caixa recém-criada (a janela foi remontada) com edição pendente: o texto digitado volta para ela.
            if (pendentes.Texto(campo) is { } pendente && linha.Caixa.Text != pendente && !TemFoco(linha.Caixa)) linha.TrocarTexto(pendente);
            linha.Restaurar.IsEnabled = editavel;
            linha.MostrarOriginal(mostrarOriginal ? original(campo) : null);
        }
        AtualizarRodapeDaJanela();
    }

    // TextChanging também ocorre durante o layout do WinUI. Guardar o texto já, para Enter e
    // fechamento imediatos, e alterar os outros controles só depois que o evento terminar.
    void RegistrarDigitacaoDaJanela(string campo, string texto, string gravado)
    {
        var antes = pendentes.Pendente(campo);
        pendentes.Digitado(campo, texto, gravado);
        if (antes == pendentes.Pendente(campo)) return;
        var versao = versaoJanelaGrupo;
        DispatcherQueue.TryEnqueue(() =>
        {
            if (fechada || versao != versaoJanelaGrupo || !JanelaGrupoAberta) return;
            // O usuário pode já ter validado, revertido ou retomado a edição.
            if (camposNoPainel.TryGetValue(campo, out var atual))
                atual.Linha.DefinirPendente(pendentes.Pendente(campo));
            else if (grupoNaJanela == Capa && LinhaDoCampoDaCapa(campo) is not null)
                AtualizarMarcasDaCapa();
            AtualizarRodapeDaJanela();
        });
    }

    /// <summary>O rodapé da janela: quantas edições esperam o ✓.</summary>
    void AtualizarRodapeDaJanela()
    {
        var n = pendentes.Quantidade;
        if (n == 0 && avisoDeCampoRecusado is { } avisoResolvido)
        {
            if (R.AvisoMensagem is { Severity: InfoBarSeverity.Warning, Title: "A alteração não foi aplicada" } &&
                R.AvisoMensagem.Message == avisoResolvido) R.AvisoMensagem.IsOpen = false;
            avisoDeCampoRecusado = null;
        }
        // Sem pendências, um veredito mudado à mão fica dito no rodapé ("Divergência aceita manualmente").
        var aviso = n == 0 ? avisoDoRodape : null;
        // Só a versão do mapa espera o ✓: o rodapé diz qual ("Versão 2 ainda não validada").
        var versao = n == 1 && pendentes.Pendente(VersoesDoMapa.Campo) ? versoesDoMapa?.Rodape : null;
        R.JanelaGrupoEstado.Text = aviso ?? versao ?? OrientacaoDosCampos.RotuloDoRodape(n);
        R.JanelaGrupoEstadoIcone.Glyph = n > 0 || aviso is not null ? Glifos.Avisos : Glifos.Marca;
        R.JanelaGrupoEstadoIcone.Style = (Style)Application.Current.Resources[n > 0 || aviso is not null ? "PmvniIconeAcaoAtencao" : "PmvniIconeAcaoSucesso"];
    }

    /// <summary>✓ (ou Enter) numa caixa: aplica pela rota da edição de sempre (recálculo, conferência, Desfazer). Recusado, a edição
    /// continua pendente na caixa.</summary>
    async Task ValidarCampoDaJanelaAsync(string id, string campo, string texto, LinhaDeCampo linha)
    {
        if (atualizandoPropriedades || grupoNaJanela != id || camposNoPainel.GetValueOrDefault(campo)?.Linha != linha) return;
        var gravado = linha.Caixa.Tag as string ?? "";
        // A pendência fica até a edição entrar: recusada (ou não aplicada, 6.1.0), o texto digitado continua na caixa, marcado como não validado.
        pendentes.Digitado(campo, texto, gravado);
        if (!Editavel)
        {
            MostrarMensagem(InfoBarSeverity.Warning, ValidacaoDaJanela.TituloDoAviso, ValidacaoDaJanela.Aviso(MotivoRevisaoIndisponivel()));
            linha.DefinirPendente(pendentes.Pendente(campo));
            return;
        }
        if (TextoEditado.Normalizar(texto) != TextoEditado.Normalizar(gravado))
        {
            var origem = sessao;
            var versao = versaoJanelaGrupo;
            var aplicou = false;
            await TentarAsync(async () => aplicou = await EditarTextoAsync(id, campo, texto));
            if (!ReferenceEquals(sessao, origem) || versao != versaoJanelaGrupo) return;
            if (grupoNaJanela != id || !camposNoPainel.TryGetValue(campo, out var atual)) return;
            linha = atual.Linha;
            if (linha.Caixa.Text != texto && pendentes.Pendente(campo)) return;
            ConcluirValidacao(campo, aplicou);
        }
        else pendentes.Validado(campo);
        linha.DefinirPendente(pendentes.Pendente(campo));
        AtualizarRodapeDaJanela();
    }

    /// <summary>"Melhorar" no pedido à IA de uma caixa: a resposta vai para a caixa como edição pendente (o usuário confere e valida).</summary>
    async Task PedirIaParaCampoAsync(string campo, LinhaDeCampo linha, Func<string, Task<string?>> pedir)
    {
        var antes = linha.Caixa.Text;
        var grupo = grupoNaJanela;
        var gravado = linha.Caixa.Tag as string;
        var origem = sessao;
        var versao = versaoJanelaGrupo;
        if (!JanelaGrupoAberta || camposNoPainel.GetValueOrDefault(campo)?.Linha != linha || linha.Caixa.IsReadOnly) return;
        if (await pedir(antes) is not { } novo || !ReferenceEquals(origem, sessao) || versao != versaoJanelaGrupo ||
            grupoNaJanela != grupo || !JanelaGrupoAberta) return;
        if (string.IsNullOrWhiteSpace(novo))
        {
            MostrarMensagem(InfoBarSeverity.Warning, "A IA devolveu um texto vazio", "O texto da caixa foi mantido.");
            return;
        }
        if (!camposNoPainel.TryGetValue(campo, out var atual) || atual.Caixa.IsReadOnly) return;
        linha = atual.Linha;
        if (linha.Caixa.Text != antes || linha.Caixa.Tag as string != gravado)
        {
            MostrarMensagem(InfoBarSeverity.Warning, "O campo mudou durante a consulta", "Confira o texto atual e repita o pedido à IA.");
            return;
        }
        if (novo == antes)
        {
            MostrarMensagem(InfoBarSeverity.Informational, "Texto mantido pela IA",
                "A resposta repetiu o texto da caixa. O pedido continua aberto para você ajustar a instrução.");
            return;
        }
        linha.TrocarTexto(novo);
        pendentes.Digitado(campo, novo, linha.Caixa.Tag as string ?? "");
        linha.DefinirPendente(pendentes.Pendente(campo));
        linha.FecharPedidoIa();
        AtualizarRodapeDaJanela();
        linha.Focar();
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
        TrocarGrupoNaJanela(linha);
        RetomarPendenciasDaTabela(p, linha);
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
                    pendentes.Ilegivel(c, conta.Digitacao());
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
                pendentes.Pendente(campo), pendentes.Texto(campo), pendentes.Digitacao(campo));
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
        if (ambienteDasEsquadrias == linha) AtualizarContaDasEsquadrias();
    }

    /// <summary>A seção Valores sai (outro tipo de grupo na janela): a faixa e o rodapé voltam ao padrão.</summary>
    void LimparValores()
    {
        if (ambienteDasEsquadrias is not null)
        {
            // A janela do ambiente usa a faixa "pelo cálculo", o título Textos e o aviso do rodapé: só a seção Valores sai.
            assinaturaValores = "";
            contasNoPainel.Clear();
            vagasDosValores.Clear();
            R.PropValoresCorpo.Children.Clear();
            R.PropValores.Visibility = Visibility.Collapsed;
            return;
        }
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
        if (atualizandoPropriedades || !Editavel || grupoNaJanela != linha || pendentes.EhIlegivel(campo)) return;
        var versao = versaoJanelaGrupo;
        if (pendentes.Texto(campo) is { } texto)
        {
            var aplicou = false;
            await TentarAsync(async () => aplicou = await EditarTextoAsync(linha, campo, texto));
            if (versao != versaoJanelaGrupo || pendentes.Pendente(campo) && pendentes.Texto(campo) != texto) return;
            if (ConcluirValidacao(campo, aplicou) != DesfechoDaValidacao.Aplicada) { AtualizarPropriedades(); return; }
        }
        if (campo != "calculo") await AplicarVereditoPendenteAsync(linha);
        AtualizarPropriedades();
    }

    async Task AplicarVereditoPendenteAsync(string linha)
    {
        if (grupoNaJanela != linha || pendentes.Texto(VereditoDaLinha.Campo) is not { } escolha) return;
        var versao = versaoJanelaGrupo;
        var aplicou = false;
        await TentarAsync(async () => aplicou = await NaFilaDaRevisaoAsync(() =>
            versao == versaoJanelaGrupo && pendentes.Texto(VereditoDaLinha.Campo) == escolha
                ? AplicarAsync(ComandoDoVereditoPendente(linha, escolha)) : Task.FromResult(false)));
        if (versao != versaoJanelaGrupo || pendentes.Texto(VereditoDaLinha.Campo) != escolha) return;
        ConcluirValidacao(VereditoDaLinha.Campo, aplicou);
    }

    /// <summary>Uma escolha no menu do chip: "Automático" vale na hora (volta ao cálculo); as outras ficam pendentes até o ✓, com o motivo
    /// na caixa logo abaixo do chip.</summary>
    async Task EscolherVereditoNaJanelaAsync(string linha, Veredito v)
    {
        if (atualizandoPropriedades || !Editavel || grupoNaJanela != linha || sessao?.Revisao.Projeto is not { } p) return;
        p.Linhas.TryGetValue(linha, out var rev);
        if (v == Veredito.Automatico)
        {
            pendentes.Validado(VereditoDaLinha.Campo);
            if (rev?.VereditoManual is not null) await TentarAsync(() => NaFilaDaRevisaoAsync(() => AplicarAsync(new DefinirVeredito(linha, Veredito.Automatico, null))));
            AtualizarPropriedades();
            return;
        }
        var motivo = VereditoDaLinha.LerPendente(pendentes.Texto(VereditoDaLinha.Campo))?.Motivo ?? rev?.MotivoManual ?? "";
        pendentes.Digitado(VereditoDaLinha.Campo, VereditoDaLinha.Pendente(v, motivo), VereditoGravado(p, linha));
        AtualizarVereditosDaJanela(p, linha);
        AtualizarRodapeDaJanela();
        if (contasNoPainel.Values.Append(resultadoNaJanela).FirstOrDefault(c => c?.Motivo?.Visibility == Visibility.Visible)?.Motivo is { } caixa)
            DispatcherQueue.TryEnqueue(() => caixa.Focus(FocusState.Programmatic));
    }

    // ---------- AMBIENTE: nome e iguais, esquadrias (vãos), mínimo e resultado (docs/esbocos-janela/3-ambiente.png) ----------

    /// <summary>As linhas da janela do ambiente: um vão por linha (largura × altura = área, tipo em menu, descrição, ✓ e lixeira), a
    /// linha "Ambientes iguais e piso", o mínimo (piso ÷ fração = mínimo, uma <see cref="LinhaDeConta"/>) e o resultado (vão total ≥ o
    /// chip do veredito). Digitar não aplica: tudo fica em <see cref="pendentes"/> até o ✓ (ou Enter) da linha, que aplica pelo
    /// recálculo determinístico do ambiente (<see cref="Esquadrias.Recalcular"/>, um Desfazer). A conta ao vivo usa o que está nas caixas.</summary>
    readonly Dictionary<int, LinhaDoVao> vaosNaJanela = [];
    LinhaDosIguais? iguaisNaJanela;
    LinhaDeConta? minimoNaJanela, resultadoNaJanela;
    /// <summary>As vagas das caixas de texto do ambiente nas seções do desenho: "nome", "detalhes/0", "minimo" e "base".</summary>
    readonly Dictionary<string, StackPanel> vagasDoAmbiente = new(StringComparer.Ordinal);
    /// <summary>Os campos que a janela do ambiente mostra em linha própria (vãos, resultado, iguais, mínimo como conta): saem da lista de caixas.</summary>
    readonly HashSet<string> camposDoAmbiente = new(StringComparer.Ordinal);
    string assinaturaEsquadrias = "";
    string? ambienteDasEsquadrias, caminhoDoMinimo, minimoPrincipal;
    /// <summary>O aviso sem área de cada vão que o mostra (vaos/N/sem_area → código): caixa de texto logo abaixo da linha do vão.</summary>
    readonly Dictionary<string, string> avisosSemArea = new(StringComparer.Ordinal);
    /// <summary>A janela do ambiente foi montada nesta atualização (senão sai).</summary>
    bool ambienteNaJanela;

    /// <summary>A vaga de uma caixa de texto do ambiente; null = vai para "Textos".</summary>
    string? VagaNoAmbiente(string campo) =>
        campo == "nome" || campo == "detalhes/0" || avisosSemArea.ContainsKey(campo) ? campo
        : campo.StartsWith("minimo/", StringComparison.Ordinal) ? (campo == minimoPrincipal ? "minimo" : "base")
        : null;

    string NomeNoAmbiente(string campo) => VagaNoAmbiente(campo) switch
    {
        "nome" => "Nome do ambiente",
        "detalhes/0" => "Ambientes iguais e piso",
        "minimo" => "Mínimo",
        "base" => "Base do mínimo",
        _ when avisosSemArea.TryGetValue(campo, out var codigo) => "Aviso sem área" + (codigo.Length > 0 ? " · " + codigo : ""),
        _ => TabelasRevisao.NomeDoCampo(campo),
    };

    /// <summary>Monta (ou atualiza no lugar) a janela do ambiente; false se a linha não é um ambiente.</summary>
    bool MontarEsquadrias(Projeto p, string linha, bool editavel)
    {
        if (Esquadrias.Calcular(p, linha) is not { } conta || TabelasRevisao.Original(p, linha) is not { } original) return false;
        ambienteNaJanela = true;
        TrocarGrupoNaJanela(linha);
        RetomarPendenciasDaTabela(p, linha);
        R.PropEsquadrias.Visibility = Visibility.Visible;
        ambienteDasEsquadrias = linha;
        string Texto(string caminho) => TabelasRevisao.TextoEfetivo(p, linha, caminho) ?? "";
        var caminhos = TabelasRevisao.Caminhos(original);
        caminhoDoMinimo = Esquadrias.CaminhoDaContaDoMinimo(p, linha);
        var minimoComoConta = caminhoDoMinimo is not null && ContaEditavel.De(Texto(caminhoDoMinimo)) is { Operador: OperadorConta.Divisao };
        minimoPrincipal = caminhoDoMinimo ?? caminhos.FirstOrDefault(c => c.StartsWith("minimo/", StringComparison.Ordinal) && Esquadrias.LerMinimo([Texto(c)]).Minimo is not null);
        var iguais = caminhos.Contains("detalhes/0") ? AmbienteDaJanela.LerIguais(Texto("detalhes/0")) : null;
        // O aviso de um vão sem área (exigido pela conferência quando a área falta) fica editável numa caixa logo abaixo do vão; também
        // quando já tem texto, para poder ser corrigido ou ocultado.
        avisosSemArea.Clear();
        foreach (var e in conta.Esquadrias)
            if (caminhos.Contains(e.Caminho("sem_area"))
                && (string.IsNullOrWhiteSpace(e.AreaEscrita) || e.Area is null || !string.IsNullOrWhiteSpace(Texto(e.Caminho("sem_area")))))
                avisosSemArea[e.Caminho("sem_area")] = e.Codigo.Trim();
        camposDoAmbiente.Clear();
        foreach (var c in caminhos)
            if ((c.StartsWith("vaos/", StringComparison.Ordinal) && !avisosSemArea.ContainsKey(c)) || c.StartsWith("resultado/", StringComparison.Ordinal)) camposDoAmbiente.Add(c);
        if (minimoComoConta) camposDoAmbiente.Add(caminhoDoMinimo!);
        if (iguais is not null) camposDoAmbiente.Add("detalhes/0");

        var ultimo = conta.Esquadrias.Count - 1;
        var assinatura = linha + "|" + editavel + "|" + (minimoComoConta ? caminhoDoMinimo : "-") + "|" + (minimoPrincipal ?? "-") + "|"
                         + (iguais is null ? "-" : iguais.Quantidade is null ? "p" : "qp") + "|"
                         + string.Join(";", conta.Esquadrias.Select(e => $"{e.Indice},{e.Acrescentada},{e.Largura is not null}"))
                         + "|" + string.Join(",", avisosSemArea.Keys) + "|" + (TabelasRevisao.ProximoAmbiente(p) is not null);
        if (assinatura != assinaturaEsquadrias)
        {
            assinaturaEsquadrias = assinatura;
            assinaturaCampos = "";   // as caixas de texto do ambiente vão para as vagas novas
            vaosNaJanela.Clear();
            vagasDoAmbiente.Clear();
            R.PropAmbienteCorpo.Children.Clear();
            R.PropEsquadriasCorpo.Children.Clear();
            R.PropMinimoCorpo.Children.Clear();
            StackPanel Vaga(Panel onde, string chave)
            {
                var v = new StackPanel { Spacing = 8 };
                vagasDoAmbiente[chave] = v;
                onde.Children.Add(v);
                return v;
            }
            Vaga(R.PropAmbienteCorpo, "nome");
            var vagaIguais = Vaga(R.PropAmbienteCorpo, "detalhes/0");
            iguaisNaJanela = iguais is null ? null : NovaLinhaDosIguais(linha, iguais.Quantidade is not null, editavel);
            if (iguaisNaJanela is not null) vagaIguais.Children.Add(iguaisNaJanela);
            foreach (var e in conta.Esquadrias)
            {
                var vao = NovaLinhaDoVao(linha, e, editavel, removivel: e.Acrescentada && e.Indice == ultimo);
                vaosNaJanela[e.Indice] = vao;
                R.PropEsquadriasCorpo.Children.Add(vao);
                if (avisosSemArea.ContainsKey(e.Caminho("sem_area"))) Vaga(R.PropEsquadriasCorpo, e.Caminho("sem_area"));
            }
            if (editavel) R.PropEsquadriasCorpo.Children.Add(BotaoAdicionarEsquadria(linha));
            var vagaMinimo = Vaga(R.PropMinimoCorpo, "minimo");
            minimoNaJanela = minimoComoConta ? NovaLinhaDoMinimo(linha, caminhoDoMinimo!, editavel) : null;
            if (minimoNaJanela is not null) vagaMinimo.Children.Add(minimoNaJanela);
            resultadoNaJanela = NovaLinhaDoResultado(linha, editavel);
            R.PropMinimoCorpo.Children.Add(resultadoNaJanela);
            Vaga(R.PropMinimoCorpo, "base");
            if (editavel && TabelasRevisao.ProximoAmbiente(p) is not null) R.PropMinimoCorpo.Children.Add(BotaoNovoAmbiente(conta.Divisor));
        }

        // Os valores gravados, no lugar. Uma pendência cujo texto já é o gravado (o ✓ aplicou) deixa de ser pendência.
        foreach (var (campo, texto) in pendentes.Todas().ToList())
            if (camposDoAmbiente.Contains(campo)) pendentes.Digitado(campo, texto, Texto(campo));
        if (pendentes.Texto(VereditoDaLinha.Campo) is { } escolha) pendentes.Digitado(VereditoDaLinha.Campo, escolha, VereditoGravado(p, linha));
        p.Linhas.TryGetValue(linha, out var rev);
        foreach (var (i, vao) in vaosNaJanela)
        {
            if (i >= conta.Esquadrias.Count) continue;
            vao.Mostrar(Texto(vao.CampoCodigo), Texto(vao.CampoTipo), Texto(vao.CampoMedidas), TextosRevisados.CampoVisivel(p, linha, vao.Caminho),
                c => pendentes.Texto(c), vao.Campos.Any(pendentes.Pendente), pendentes.EhIlegivel(vao.CampoMedidas), pendentes.Digitacao(vao.CampoMedidas));
        }
        iguaisNaJanela?.Mostrar(Texto("detalhes/0"), TextosRevisados.CampoVisivel(p, linha, "detalhes/0"), pendentes.Pendente("detalhes/0"), pendentes.Texto("detalhes/0"), pendentes.Digitacao("detalhes/0"));
        if (minimoNaJanela is not null)
        {
            var campo = minimoNaJanela.Campo;
            minimoNaJanela.Mostrar(Texto(campo), rev?.Campos.ContainsKey(campo) == true, TextosRevisados.CampoVisivel(p, linha, campo), pendentes.Pendente(campo), pendentes.Texto(campo), pendentes.Digitacao(campo));
            minimoNaJanela.Restaurar.IsEnabled = editavel;
        }
        resultadoNaJanela?.Mostrar("resultado", false, TextosRevisados.CampoVisivel(p, linha, "resultado"), pendentes.Pendente(VereditoDaLinha.Campo), null);
        AtualizarContaDasEsquadrias();

        // A faixa do topo diz o que a conta gravada dá; o rodapé, o veredito mudado à mão.
        var peloCalculo = AmbienteDaJanela.PeloCalculo(conta);
        R.PropPeloCalculoTexto.Text = peloCalculo ?? "";
        R.PropPeloCalculo.Visibility = peloCalculo is null ? Visibility.Collapsed : Visibility.Visible;
        R.PropSituacaoOriginal.Visibility = peloCalculo is null ? Visibility.Visible : Visibility.Collapsed;
        avisoDoRodape = VereditoDaLinha.Rodape(rev?.VereditoManual);
        return true;
    }

    /// <summary>A janela do ambiente sai (outro tipo de grupo na janela). A faixa e o título "Textos" ficam com a seção Valores, se ela está.</summary>
    void LimparAmbiente()
    {
        if (ambienteDasEsquadrias is null && assinaturaEsquadrias.Length == 0 && R.PropEsquadrias.Visibility == Visibility.Collapsed) return;
        ambienteDasEsquadrias = caminhoDoMinimo = minimoPrincipal = null;
        assinaturaEsquadrias = "";
        vaosNaJanela.Clear();
        vagasDoAmbiente.Clear();
        camposDoAmbiente.Clear();
        avisosSemArea.Clear();
        iguaisNaJanela = null;
        minimoNaJanela = resultadoNaJanela = null;
        R.PropAmbienteCorpo.Children.Clear();
        R.PropEsquadriasCorpo.Children.Clear();
        R.PropMinimoCorpo.Children.Clear();
        R.PropEsquadrias.Visibility = Visibility.Collapsed;
        if (valoresNaJanela) return;
        avisoDoRodape = null;
        R.PropTextosTitulo.Visibility = Visibility.Collapsed;
        R.PropPeloCalculo.Visibility = Visibility.Collapsed;
        R.PropSituacaoOriginal.Visibility = Visibility.Visible;
    }

    /// <summary>O texto digitado numa linha do ambiente vira pendência (comparado com o gravado) e a conta ao vivo se refaz.</summary>
    void DigitadoNoAmbiente(string linha, string campo, string texto)
    {
        if (sessao?.Revisao.Projeto is not { } pj) return;
        pendentes.Digitado(campo, texto, TabelasRevisao.TextoEfetivo(pj, linha, campo) ?? "");
        AtualizarContaDasEsquadrias();
        AtualizarRodapeDaJanela();
    }

    void IlegivelNoAmbiente(string campo, DigitacaoNumerica digitacao)
    {
        pendentes.Ilegivel(campo, digitacao);
        AtualizarContaDasEsquadrias();
        AtualizarRodapeDaJanela();
    }

    LinhaDoVao NovaLinhaDoVao(string linha, Esquadria e, bool editavel, bool removivel)
    {
        var vao = new LinhaDoVao(e.Indice, e.Largura is not null, editavel, removivel, OrientacaoDosCampos.DoAmbiente("vao"));
        vao.AoDigitar += (c, texto) => DigitadoNoAmbiente(linha, c, texto);
        vao.AoFicarIlegivel += c => IlegivelNoAmbiente(c, new(vao.Largura?.Caixa.Text ?? "", vao.Altura?.Caixa.Text));
        vao.AoValidar += _ => ValidarNoAmbienteAsync(linha, vao.Campos);
        vao.AoRemover += async indice =>
        {
            var codigo = vao.Codigo.Text.Trim();
            if (await AplicarNasEsquadriasAsync(linha, _ => [new RemoverAcrescimo(linha, "vaos/" + indice.ToString(CultureInfo.InvariantCulture))], "Esquadria removida: " + codigo))
                foreach (var c in vao.Campos) pendentes.Validado(c);
            AtualizarPropriedades();
        };
        vao.AoMudarVisibilidade += (c, visivel) => TentarAsync(() => AplicarAsync(new DefinirVisibilidadeDoCampo(linha, c, visivel)));
        return vao;
    }

    LinhaDosIguais NovaLinhaDosIguais(string linha, bool comQuantidade, bool editavel)
    {
        var iguais = new LinhaDosIguais("detalhes/0", comQuantidade, editavel, OrientacaoDosCampos.DoAmbiente("iguais"));
        iguais.AoDigitar += (c, texto) => DigitadoNoAmbiente(linha, c, texto);
        iguais.AoFicarIlegivel += c => IlegivelNoAmbiente(c, new(iguais.Piso.Caixa.Text, iguais.Quantidade?.Caixa.Text));
        // Outro piso: a conta do mínimo acompanha quando usava o piso de antes (e não está sendo editada).
        iguais.AoValidar += c => ValidarNoAmbienteAsync(linha, [c], extras: () =>
        {
            if (sessao?.Revisao.Projeto is not { } pj || caminhoDoMinimo is not { } minimo || pendentes.Pendente(minimo)
                || pendentes.Texto(c) is not { } novo || AmbienteDaJanela.LerIguais(novo)?.Piso is not { } pisoNovo) return [];
            var antes = AmbienteDaJanela.LerIguais(TabelasRevisao.TextoEfetivo(pj, linha, c))?.Piso;
            return AmbienteDaJanela.MinimoQueAcompanha(TabelasRevisao.TextoEfetivo(pj, linha, minimo), antes, pisoNovo) is { } texto
                ? [new DefinirCampo(linha, minimo, texto)] : [];
        });
        iguais.AoMudarVisibilidade += (c, visivel) => TentarAsync(() => AplicarAsync(new DefinirVisibilidadeDoCampo(linha, c, visivel)));
        return iguais;
    }

    LinhaDeConta NovaLinhaDoMinimo(string linha, string campo, bool editavel)
    {
        var minimo = new LinhaDeConta(campo, LinhaDeConta.Tipo.Calculo, "Mínimo", OrientacaoDosCampos.DoAmbiente("minimo"), editavel, podeOcultar: true,
            soDivisao: true, unidadeDoResultado: "m²", unidadeDoPrimeiro: "m²");
        ToolTipService.SetToolTip(minimo.Restaurar, "Volta o mínimo ao original recebido da IA.");
        minimo.AoDigitar += (c, texto) => DigitadoNoAmbiente(linha, c, texto);
        minimo.AoFicarIlegivel += c => IlegivelNoAmbiente(c, minimo.Digitacao());
        minimo.AoValidar += c => ValidarNoAmbienteAsync(linha, [c]);
        minimo.AoRestaurar += c =>
        {
            pendentes.Validado(c);
            return TentarAsync(() => AplicarAsync(new RestaurarCampo(linha, c)));
        };
        minimo.AoMudarVisibilidade += (c, visivel) => TentarAsync(() => AplicarAsync(new DefinirVisibilidadeDoCampo(linha, c, visivel)));
        return minimo;
    }

    LinhaDeConta NovaLinhaDoResultado(string linha, bool editavel)
    {
        var resultado = new LinhaDeConta("resultado", LinhaDeConta.Tipo.Resultado, "Resultado", OrientacaoDosCampos.DoAmbiente("resultado"), editavel, podeOcultar: true);
        resultado.AoValidar += _ => ValidarVereditoDoAmbienteAsync(linha);
        resultado.AoEscolherVeredito += v => EscolherVereditoNaJanelaAsync(linha, v);
        resultado.AoDigitarMotivo += motivo =>
        {
            if (sessao?.Revisao.Projeto is not { } pj) return;
            pj.Linhas.TryGetValue(linha, out var r);
            var escolhido = VereditoDaLinha.LerPendente(pendentes.Texto(VereditoDaLinha.Campo))?.Veredito ?? r?.VereditoManual;
            if (escolhido is not { } v || v == Veredito.Automatico) return;
            pendentes.Digitado(VereditoDaLinha.Campo, VereditoDaLinha.Pendente(v, motivo), VereditoGravado(pj, linha));
            AtualizarContaDasEsquadrias();
            AtualizarRodapeDaJanela();
        };
        resultado.AoMudarVisibilidade += (c, visivel) => TentarAsync(() => AplicarAsync(new DefinirVisibilidadeDoCampo(linha, c, visivel)));
        return resultado;
    }

    /// <summary>✓ (ou Enter) numa linha do ambiente: as edições pendentes dos <paramref name="campos"/> (mais as <paramref name="extras"/>)
    /// entram juntas com o recálculo do ambiente, num Desfazer. Com número ilegível o ✓ está desligado; recusado, tudo continua pendente.</summary>
    async Task ValidarNoAmbienteAsync(string linha, IReadOnlyList<string> campos, Func<IReadOnlyList<Comando>>? extras = null)
    {
        if (atualizandoPropriedades || !Editavel || grupoNaJanela != linha || campos.Any(pendentes.EhIlegivel)) return;
        var versao = versaoJanelaGrupo;
        var edicoes = campos.Select(c => (Campo: c, Texto: pendentes.Texto(c))).Where(x => x.Texto is not null).Select(x => (x.Campo, Texto: x.Texto!)).ToList();
        if (edicoes.Count == 0)
        {
            foreach (var c in campos) pendentes.Validado(c);
            AtualizarPropriedades();
            return;
        }
        var descricao = string.Join("; ", edicoes.Select(x => TabelasRevisao.NomeDoCampo(x.Campo) + ": " + TextoEditado.Normalizar(x.Texto)));
        var mais = extras?.Invoke() ?? [];
        if (await AplicarNasEsquadriasAsync(linha, _ => [.. edicoes.Select(x => (Comando)new DefinirCampo(linha, x.Campo, x.Texto)), .. mais], descricao))
        {
            if (versao != versaoJanelaGrupo) return;
            foreach (var (campo, texto) in edicoes)
                if (pendentes.Texto(campo) == texto) pendentes.Validado(campo);
        }
        AtualizarPropriedades();
    }

    /// <summary>✓ do resultado: a escolha de veredito pendente (Aceitar, divergente, não atende, com o motivo) entra (<see cref="DefinirVeredito"/>).</summary>
    async Task ValidarVereditoDoAmbienteAsync(string linha)
    {
        if (atualizandoPropriedades || !Editavel) return;
        await AplicarVereditoPendenteAsync(linha);
        AtualizarPropriedades();
    }

    /// <summary>"Adicionar esquadria": um menu (Janela 1,00 × 1,00 m ou Porta 0,80 × 2,10 m) cria a esquadria e põe o cursor na largura.</summary>
    FrameworkElement BotaoAdicionarEsquadria(string linha)
    {
        var conteudo = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        conteudo.Children.Add(new FontIcon { Glyph = Glifos.Adicionar, FontSize = Tipografia.Glifo16 });
        conteudo.Children.Add(new TextBlock { Text = "Adicionar esquadria" });
        var menu = PartesDoMotor.CriarMenu(Microsoft.UI.Xaml.Controls.Primitives.FlyoutPlacementMode.BottomEdgeAlignedLeft);
        var b = new DropDownButton { Content = conteudo, Flyout = menu, HorizontalAlignment = HorizontalAlignment.Left };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(b, "Adicionar esquadria");
        Dicas.Aplicar(b, "Adicionar esquadria", "Acrescenta uma janela ou uma porta; ajuste as medidas e valide.");
        foreach (var janela in new[] { true, false })
        {
            var cat = janela ? CategoriaEsquadria.Janela : CategoriaEsquadria.Porta;
            var medidas = janela ? "1,00 × 1,00 m" : "0,80 × 2,10 m";
            var item = new MenuFlyoutItem { Text = (janela ? "Janela" : "Porta") + " (" + medidas + ")" };
            Dicas.Aplicar(item, item.Text, "Acrescenta a esquadria ao ambiente e permite ajustar as medidas.");
            item.Click += async (_, _) => await AdicionarEsquadriaAsync(linha, cat, medidas);
            menu.Items.Add(item);
        }
        return b;
    }

    /// <summary>Cria a esquadria (janela ou porta, com a medida padrão) e põe o cursor na largura dela. O roteiro também usa.</summary>
    internal async Task<bool> AdicionarEsquadriaAsync(string linha, CategoriaEsquadria cat, string medidas)
    {
        string? codigo = null;
        var janela = cat == CategoriaEsquadria.Janela;
        var ok = await AplicarNasEsquadriasAsync(linha, conta =>
        {
            codigo = Esquadrias.ProximoCodigo(conta.Esquadrias, cat);
            return [Esquadrias.Nova(linha, codigo, janela ? "Janela" : "Porta", medidas)];
        }, "Esquadria acrescentada (" + (janela ? "janela" : "porta") + " " + medidas + ")");
        if (ok && codigo is not null)
            DispatcherQueue.TryEnqueue(() =>
            {
                if (vaosNaJanela.Values.LastOrDefault(v => v.Codigo.Text == codigo)?.Largura?.Caixa is { } l) { l.Focus(FocusState.Programmatic); l.SelectAll(); }
            });
        return ok;
    }

    /// <summary>"Adicionar ambiente" (pedido do usuário, 2026-11-16: a conta é por ambiente — janelas + portas do ambiente = vão total):
    /// abre um formulário curto (nome, área do piso, divisor do mínimo, pavimento), cria a linha nova na tabela de iluminação e a
    /// seleciona, para acrescentar as janelas e as portas dela. Dá para desfazer.</summary>
    FrameworkElement BotaoNovoAmbiente(decimal? divisorAtual)
    {
        var res = Application.Current.Resources;
        var conteudo = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        conteudo.Children.Add(new FontIcon { Glyph = Glifos.Adicionar, FontSize = Tipografia.Glifo16 });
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
        var criar = new Button { Content = "Adicionar", Style = (Style)res["PmvniBotaoPrimarioStyle"], HorizontalAlignment = HorizontalAlignment.Right };
        IconeDeAcao.SetGlifo(criar, Glifos.Adicionar);
        Dicas.Aplicar(criar, "Adicionar ambiente", "Inclui o ambiente no relatório com os dados de área e pavimento informados.");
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
        formulario.Children.Add(criar);
        var flyout = PartesDoMotor.CriarFlyout(formulario, Microsoft.UI.Xaml.Controls.Primitives.FlyoutPlacementMode.Left);
        botao.Flyout = flyout;
        flyout.Opened += (_, _) => nomeAmb.Focus(FocusState.Programmatic);

        // Enter repetido (ou Enter e clique) enquanto o primeiro espera a fila acrescentaria o mesmo ambiente duas vezes.
        var criando = false;
        async Task Criar()
        {
            if (criando) return;
            criando = true;
            try { await CriarNaVez(); }
            finally { criando = false; }
        }
        async Task CriarNaVez()
        {
            if (nomeAmb.Text.Trim().Length == 0) { RegistroErros.Aviso("ambiente.nomeAmb"); nomeAmb.Focus(FocusState.Programmatic); return; }
            if (RecalculoLinha.LerNumero(piso.Text) is not var (areaPiso, _) || areaPiso <= 0) { RegistroErros.Aviso("ambiente.piso"); piso.Focus(FocusState.Programmatic); return; }
            if (RecalculoLinha.LerNumero(divisor.Text) is not var (div, _) || div <= 0) { RegistroErros.Aviso("ambiente.divisor"); divisor.Focus(FocusState.Programmatic); return; }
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

    /// <summary>A conta em tempo real: com o que está nas caixas (as edições pendentes, nada gravado), a área de cada vão, o vão total, o
    /// chip do resultado e as marcas "Não validado". É determinística (<see cref="Esquadrias.Calcular"/>): sem IA.</summary>
    void AtualizarContaDasEsquadrias()
    {
        if (ambienteDasEsquadrias is not { } linha || sessao?.Revisao.Projeto is not { } p) return;
        var emEdicao = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (campo, texto) in pendentes.Todas())
            if (camposDoAmbiente.Contains(campo)) emEdicao[campo] = texto;
        foreach (var campo in pendentes.Ilegiveis())
            if (camposDoAmbiente.Contains(campo)) emEdicao[campo] = "?";
        if (Esquadrias.Calcular(p, linha, emEdicao) is not { } conta) return;
        foreach (var (i, vao) in vaosNaJanela)
        {
            if (i >= conta.Esquadrias.Count) continue;
            var e = conta.Esquadrias[i];
            vao.MostrarArea(e.Area is { } a ? Esquadrias.TextoArea(a) : "—",
                e.ForaDaSoma ? "Fora da soma: o tipo diz que esta esquadria não conta."
                : e.Area is not null && !e.TemCampoDeArea ? "Fora da conta: o relatório não traz a área desta esquadria."
                : e.FaltaMedida ? "Sem medida legível: o ambiente fica a comprovar." : null);
            vao.DefinirPendente(vao.Campos.Any(pendentes.Pendente));
        }
        iguaisNaJanela?.DefinirPendente(pendentes.Pendente(iguaisNaJanela.Campo));
        minimoNaJanela?.DefinirPendente(pendentes.Pendente(minimoNaJanela.Campo));
        if (resultadoNaJanela is null) return;
        p.Linhas.TryGetValue(linha, out var rev);
        var escolha = VereditoDaLinha.LerPendente(pendentes.Texto(VereditoDaLinha.Campo));
        var veredito = escolha?.Veredito ?? rev?.VereditoManual;
        var motivo = escolha?.Motivo ?? rev?.MotivoManual ?? "";
        resultadoNaJanela.MostrarTotal(AmbienteDaJanela.TextoDoTotal(conta), conta.TextoConta == "—" ? null : conta.TextoConta);
        resultadoNaJanela.MostrarVeredito(AmbienteDaJanela.ChipDoResultado(conta, veredito), veredito ?? Veredito.Automatico,
            veredito is { } v && v != Veredito.Automatico, motivo);
        resultadoNaJanela.DefinirPendente(pendentes.Pendente(VereditoDaLinha.Campo));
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
}
