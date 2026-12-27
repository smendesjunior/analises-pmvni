using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Pmvni.Correio;

namespace Pmvni.App;

public sealed partial class PaginaCorreio
{
    // Guarde apenas o catálogo e os modelos da lateral. O ListView cria os ícones
    // e pincéis das linhas visíveis, inclusive quando há milhares de etiquetas.
    sealed class EtiquetasDaConta(Conta conta, Preferencias opcoes, IReadOnlyList<string> chaves)
    {
        readonly Dictionary<string, Etiqueta> porChave = opcoes.Catalogo(conta.Id, [], chaves)
            .ToDictionary(e => e.Chave, opcoes.ComparadorEtiquetas(conta.Id));
        LinhaPastaEmail[]? linhas;
        HashSet<string>? repetidos;

        public bool Registrar(Conversa conversa)
        {
            bool mudou = false;
            foreach (var cartao in conversa.Cartoes)
                foreach (var marca in cartao.Marcas)
                    if (marca.Etiqueta.ContaId == conta.Id && porChave.TryAdd(marca.Etiqueta.Chave, marca.Etiqueta))
                        mudou = true;
            if (mudou) { linhas = null; repetidos = null; }
            return mudou;
        }

        string Rotulo(Etiqueta e)
        {
            if (repetidos == null)
            {
                var titulos = new HashSet<string>(StringComparer.CurrentCultureIgnoreCase);
                repetidos = new(StringComparer.CurrentCultureIgnoreCase);
                foreach (var t in porChave.Values)
                    if (!titulos.Add(t.Nome)) repetidos.Add(t.Nome);
            }
            return repetidos.Contains(e.Nome) ? $"{e.Nome} · {e.Chave}" : e.Nome;
        }

        public string? TituloDaAba(string chave, bool variasContas) =>
            porChave.TryGetValue(chave, out var e) ? Rotulo(e) + (variasContas ? " · " + conta.Endereco : "") : null;

        public LinhaPastaEmail[] Linhas()
        {
            if (linhas != null) return linhas;
            return linhas = porChave.Values.OrderByDescending(e => e.Tipo).ThenBy(e => e.Ordem)
                .ThenBy(e => e.Nome, StringComparer.CurrentCultureIgnoreCase).ThenBy(e => e.Chave, StringComparer.Ordinal)
                .Select(e => new LinhaPastaEmail(conta.Id, Rotulo(e),
                    e.Tipo == TipoEtiqueta.Responsavel ? Glifos.Pessoas : Glifos.Etiqueta, nivel: 2,
                    etiqueta: e, endereco: conta.Endereco)).ToArray();
        }
    }

    IReadOnlyList<string> ChavesDaEntrada(string conta) =>
        consultadas.TryGetValue(conta, out var consulta) && central.Ativa(conta) &&
        ReferenceEquals(central.Sessao(conta), consulta.Sessao) ? consulta.Chaves : [];

    async Task RenovarEtiquetasDaEntradaAsync(Conta conta, ConsultaPastas consulta, IMigracaoDePastas servidor,
        CancellationToken ct)
    {
        try
        {
            // Uma leitura por atualização de pastas. Nenhum SEARCH, corpo ou anexo.
            var chaves = await servidor.ChavesDaEntradaAsync(ct);
            if (ct.IsCancellationRequested || !Ativa || !ReferenceEquals(consultadas.GetValueOrDefault(conta.Id), consulta) ||
                !central.Ativa(conta.Id) || !ReferenceEquals(central.Sessao(conta.Id), consulta.Sessao) ||
                consulta.Chaves.SequenceEqual(chaves, StringComparer.OrdinalIgnoreCase)) return;
            consulta.Chaves = chaves;
            var novo = new EtiquetasDaConta(conta, Opcoes, chaves);
            foreach (var linha in linhas)
                if (linha.Mensagem.Chave.ContaId == conta.Id) novo.Registrar(linha.Conversa);
            etiquetasLaterais[conta.Id] = novo;
            MontarPastas();
            if (!consulta.Contando && consulta.NaoLidasPorEtiqueta == null) AgendarContagem(conta.Id);
        }
        catch (Exception) when (!Ativa || ct.IsCancellationRequested) { }
        catch (Exception)
        {
            // A listagem de pastas continua válida se o servidor negar EXAMINE.
            if (ReferenceEquals(consultadas.GetValueOrDefault(conta.Id), consulta))
                Informar("Não foi possível atualizar as etiquetas da Entrada. As etiquetas conhecidas foram mantidas.",
                    InfoBarSeverity.Warning);
        }
    }

    readonly Dictionary<string, EtiquetasDaConta> etiquetasLaterais = [];
    Etiqueta[]? etiquetasExibidas;
    ReferenciaEtiqueta[]? referenciasExibidas;
    string[]? marcadoresExibidos;
    Conta[]? contasExibidas;

    bool CatalogoLateralMudou(Preferencias p) => !ReferenceEquals(etiquetasExibidas, p.Etiquetas) ||
        !ReferenceEquals(referenciasExibidas, p.ReferenciasEtiquetas) ||
        !ReferenceEquals(marcadoresExibidos, p.ContasGmail) || !ReferenceEquals(contasExibidas, p.Contas);

    bool AtualizarCatalogoLateral(Preferencias p)
    {
        if (!CatalogoLateralMudou(p)) return false;
        (etiquetasExibidas, referenciasExibidas, marcadoresExibidos, contasExibidas) =
            (p.Etiquetas, p.ReferenciasEtiquetas, p.ContasGmail, p.Contas);
        etiquetasLaterais.Clear();
        foreach (var conta in p.Contas) etiquetasLaterais[conta.Id] = new(conta, p, ChavesDaEntrada(conta.Id));
        return true;
    }

    void AdicionarGrupoEtiquetas(List<LinhaPastaEmail> itens, Conta conta)
    {
        bool recolhido = navegacao.EtiquetasRecolhidas.Contains(conta.Id);
        itens.Add(new(conta.Id, "Etiquetas", Glifos.Etiqueta, nivel: 1, cabecalho: true,
            recolhida: recolhido, grupoEtiquetas: true, endereco: conta.Endereco));
        if (recolhido || !etiquetasLaterais.TryGetValue(conta.Id, out var catalogo)) return;
        var linhasDaConta = catalogo.Linhas();
        if (linhasDaConta.Length > 0)
        {
            ExibirContagem(conta.Id, linhasDaConta);
            itens.AddRange(linhasDaConta);
        }
        else itens.Add(new(conta.Id, "Nova etiqueta…", Glifos.Adicionar, nivel: 2, criarEtiqueta: true, endereco: conta.Endereco));
    }

    LinhaPastaEmail? LinhaDaEtiqueta(IEnumerable<LinhaPastaEmail> itens, EtiquetaAnalista filtro)
    {
        var comparar = Opcoes.ComparadorEtiquetas(filtro.ContaId);
        return itens.FirstOrDefault(l => l.ContaId == filtro.ContaId && l.Etiqueta != null &&
            comparar.Equals(l.Etiqueta.Chave, filtro.Chave));
    }

    void AtualizarTitulosDasEtiquetas()
    {
        bool mudou = false;
        foreach (var a in navegacao.Abas)
        {
            if (a.EtiquetaExata is not { } filtro || !etiquetasLaterais.TryGetValue(filtro.ContaId, out var catalogo) ||
                catalogo.TituloDaAba(filtro.Chave, Opcoes.Contas.Length > 1) is not { } titulo) continue;
            mudou |= a.AtualizarTituloEtiqueta(titulo);
            if (ReferenceEquals(aba, a) && Titulo != titulo)
                Titulo = PastaAtual.Text = titulo;
        }
        if (mudou) MontarAbas();
    }

    internal Task AbrirEtiquetaAsync(LinhaPastaEmail linha)
    {
        if (linha.Etiqueta is not { } etiqueta || !central.Ativa(etiqueta.ContaId))
        {
            MontarPastas();
            Informar("Reconecte a conta para consultar as etiquetas.");
            return Task.CompletedTask;
        }
        var titulo = linha.Titulo + (Opcoes.Contas.Length > 1 ? " · " + linha.Endereco : "");
        var nova = AbaEmail.DaEtiqueta(etiqueta, titulo);
        var destino = navegacao.Abrir(nova);
        return ReferenceEquals(nova, destino) ? PesquisarNaAbaAsync(destino) : SelecionarAbaAsync(destino);
    }

    static readonly Windows.UI.ViewManagement.AccessibilitySettings contrasteLateral = new();
    void PrepararIconeLateral(FrameworkElement elemento, DataContextChangedEventArgs e) =>
        PintarIconeLateral((FontIcon)elemento, e.NewValue as LinhaPastaEmail);
    void TemaIconeLateral(FrameworkElement elemento, object e) =>
        PintarIconeLateral((FontIcon)elemento, elemento.DataContext as LinhaPastaEmail);

    static void PintarIconeLateral(FontIcon icone, LinhaPastaEmail? linha)
    {
        if (linha?.Etiqueta is not { } etiqueta || contrasteLateral.HighContrast)
        {
            // O mesmo contêiner pode voltar a exibir uma pasta comum.
            icone.ClearValue(IconElement.ForegroundProperty);
            return;
        }
        var cor = CoresEmail.CorEtiqueta(etiqueta);
        static double Linear(byte canal)
        {
            double valor = canal / 255.0;
            return valor <= .04045 ? valor / 12.92 : Math.Pow((valor + .055) / 1.055, 2.4);
        }
        // Preserve a cor do catálogo quando ela se distingue inclusive do fundo
        // selecionado. Para as demais, use a variante de texto do selo no tema atual.
        var luz = .2126 * Linear(cor.R) + .7152 * Linear(cor.G) + .0722 * Linear(cor.B);
        icone.Foreground = (icone.ActualTheme == ElementTheme.Dark ? luz < .35 : luz > .20)
            ? CoresEmail.Paleta(etiqueta, icone.ActualTheme).Texto : new SolidColorBrush(cor);
    }
}
