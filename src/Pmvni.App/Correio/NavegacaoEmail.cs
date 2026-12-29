using Pmvni.Correio;

namespace Pmvni.App;

internal enum TipoAbaEmail { Mensagem, Pesquisa, Anexo }
internal enum OrdemMensagens { Data, Remetente, Assunto, Espera }
internal readonly record struct OrdenacaoListaEmail(OrdemMensagens Ordem, bool Inversa, int Prioridade);

// ContaId é a conta da lista. Uma ocorrência da Entrada unificada ou de uma
// pesquisa geral pode pertencer a outra conta, até quando os UIDs coincidem.
internal sealed record EstadoListaEmail(string ContaId, string Pasta, bool Unificada, FiltroRapido Filtro,
    bool AntigasPrimeiro, Chave? Selecionada, double Posicao, int Carregadas, OrdenacaoListaEmail Ordenacao);

/// <summary>Uma aba guarda endereços e posição. Nem a árvore visual nem o conteúdo MIME
/// permanecem vivos por causa de uma aba inativa.</summary>
internal sealed record AbaEmail(TipoAbaEmail Tipo, string Titulo, string ContaId, string Pasta,
    Chave? Chave = null, string? Parte = null, string? Termo = null,
    AlcancePesquisa Alcance = AlcancePesquisa.Todas, bool Individual = false)
{
    public bool MeusProcessos { get; init; }
    public string Titulo { get; private set; } = Titulo;
    public EtiquetaAnalista? EtiquetaExata { get; private init; }
    public bool AtualizarTituloEtiqueta(string titulo)
    {
        if (EtiquetaExata == null || Titulo == titulo) return false;
        Titulo = titulo;
        return true;
    }
    public static AbaEmail DaEtiqueta(Etiqueta etiqueta, string titulo) =>
        new(TipoAbaEmail.Pesquisa, titulo, etiqueta.ContaId, "INBOX", Alcance: AlcancePesquisa.Conta)
        {
            EtiquetaExata = new(etiqueta.ContaId, etiqueta.Chave)
        };

    public Pesquisa Consulta(Preferencias opcoes) => EtiquetaExata is { } exata
        ? new Pesquisa(new()) { EtiquetaExata = exata }
        : Pesquisa.Interpretar(Termo!) with
    {
        Analistas = MeusProcessos ? opcoes.AnalistasDosProcessos : null
    };
    public AbaEmail? Origem { get; set; }
    public EstadoListaEmail? Lista { get; set; }
    public Chave? Ancora { get; set; }
    public double Deslocamento { get; set; }

    // Somente uma escolha explícita nessa aba recolhe a mensagem.
    readonly HashSet<Chave> recolhidas = [];
    public bool Expandida(Chave chave) => !recolhidas.Contains(chave);
    public void DefinirExpansao(Chave chave, bool expandida)
    {
        if (expandida) recolhidas.Remove(chave);
        else recolhidas.Add(chave);
    }
    public void ExpandirTodas() => recolhidas.Clear();

    public bool Mesma(AbaEmail a) => a.Tipo == Tipo && a.ContaId == ContaId && a.Pasta == Pasta &&
        a.Chave == Chave && a.Parte == Parte && a.Termo == Termo && a.Alcance == Alcance &&
        a.Individual == Individual && a.MeusProcessos == MeusProcessos && a.EtiquetaExata == EtiquetaExata;
}

internal sealed class NavegacaoEmail
{
    public List<AbaEmail> Abas { get; } = [];
    public string ContaId { get; set; } = "";
    public string Pasta { get; set; } = "INBOX";
    public FiltroRapido Filtro { get; set; } = new();
    public AlcancePesquisa Alcance { get; set; } = AlcancePesquisa.Todas;
    public bool AntigasPrimeiro { get; set; }
    public bool ListaUnificada { get; set; }
    public int Zoom { get; set; } = 100;
    public Chave? Selecionada { get; set; }
    public Dictionary<string, double> Posicoes { get; } = [];
    public HashSet<string> Recolhidas { get; } = [];
    public HashSet<string> EtiquetasRecolhidas { get; } = [];
    public EstadoListaEmail? UltimaPasta { get; private set; }

    // A origem da lista continua intacta ao trabalhar na mensagem de outra conta.
    public string ContaDaAba(AbaEmail? aba) => aba?.Chave?.ContaId ?? ContaId;

    public EstadoListaEmail CapturarLista(double posicao, int carregadas, OrdenacaoListaEmail ordenacao = default) =>
        new(ContaId, Pasta, ListaUnificada, Filtro, AntigasPrimeiro, Selecionada, posicao, carregadas, ordenacao);

    public void MemorizarLista(AbaEmail? aba, double posicao, int carregadas, OrdenacaoListaEmail ordenacao = default)
    {
        if (aba == null) UltimaPasta = CapturarLista(posicao, carregadas, ordenacao);
        else if (aba.Tipo == TipoAbaEmail.Pesquisa) aba.Lista = CapturarLista(posicao, carregadas, ordenacao);
    }

    public bool MesmaPasta(EstadoListaEmail lista) =>
        ContaId == lista.ContaId && Pasta == lista.Pasta && ListaUnificada == lista.Unificada;

    public void RestaurarLista(EstadoListaEmail lista)
    {
        if (!MesmaPasta(lista)) return;
        Filtro = lista.Filtro;
        AntigasPrimeiro = lista.AntigasPrimeiro;
        Selecionada = lista.Selecionada;
    }

    public bool Aberta(AbaEmail a) => Abas.Any(atual => ReferenceEquals(a, atual));

    // Devolve true se foi fechada a aba selecionada, mesmo antes de terminar a abertura.
    public bool FecharAba(AbaEmail fechar, AbaEmail? atual, AbaEmail? emAbertura) =>
        Abas.RemoveAll(a => ReferenceEquals(a, fechar)) != 0 && ReferenceEquals(fechar, emAbertura ?? atual);

    // Um anexo pode continuar aberto depois que a mensagem de origem foi fechada.
    public AbaEmail? OrigemAberta(AbaEmail? a)
    {
        var origem = a?.Origem;
        if (origem != null && Aberta(origem)) return origem;
        return origem?.Origem is { } consulta && Aberta(consulta) ? consulta : null;
    }

    public AbaEmail Abrir(AbaEmail nova)
    {
        var existente = Abas.FirstOrDefault(a => a.Mesma(nova));
        if (existente != null)
        {
            existente.AtualizarTituloEtiqueta(nova.Titulo);
            // Reabrir uma mensagem ou anexo por outro caminho deve manter a aba
            // e a posição, mas o comando Voltar pertence à navegação mais recente.
            if (nova.Tipo != TipoAbaEmail.Pesquisa && !ReferenceEquals(nova.Origem, existente))
            {
                existente.Origem = nova.Origem;
                existente.Lista = nova.Lista;
            }
            return existente;
        }
        // Uma consulta inválida não pode abrir uma aba nem interromper a leitura.
        if (nova is { Tipo: TipoAbaEmail.Pesquisa, EtiquetaExata: null }) _ = Pesquisa.Interpretar(nova.Termo!);
        Abas.Add(nova);
        return nova;
    }
}
