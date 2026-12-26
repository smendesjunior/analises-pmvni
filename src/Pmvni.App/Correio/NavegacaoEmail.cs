using Pmvni.Correio;

namespace Pmvni.App;

internal enum TipoAbaEmail { Mensagem, Pesquisa, Anexo }

/// <summary>Uma aba guarda endereços e posição. Nem a árvore visual nem o conteúdo MIME
/// permanecem vivos por causa de uma aba inativa.</summary>
internal sealed record AbaEmail(TipoAbaEmail Tipo, string Titulo, string ContaId, string Pasta,
    Chave? Chave = null, string? Parte = null, string? Termo = null,
    AlcancePesquisa Alcance = AlcancePesquisa.Todas, bool Individual = false)
{
    public bool MeusProcessos { get; init; }
    public Pesquisa Consulta(Preferencias opcoes) => Pesquisa.Interpretar(Termo!) with
    {
        Analistas = MeusProcessos ? opcoes.AnalistasDosProcessos : null
    };
    public AbaEmail? Origem { get; set; }
    public Chave? Ancora { get; set; }
    public double Deslocamento { get; set; }
    public HashSet<Chave> Recolhidas { get; } = [];
    public HashSet<Chave> Expandidas { get; } = [];
    public bool Mesma(AbaEmail a) => a.Tipo == Tipo && a.ContaId == ContaId && a.Pasta == Pasta &&
        a.Chave == Chave && a.Parte == Parte && a.Termo == Termo && a.Alcance == Alcance &&
        a.Individual == Individual && a.MeusProcessos == MeusProcessos;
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
    public AbaEmail Abrir(AbaEmail nova)
    {
        var existente = Abas.FirstOrDefault(a => a.Mesma(nova));
        if (existente != null)
        {
            // Reabrir uma mensagem ou anexo por outro caminho deve manter a aba
            // e a posição, mas o comando Voltar pertence à navegação mais recente.
            if (nova.Tipo != TipoAbaEmail.Pesquisa && !ReferenceEquals(nova.Origem, existente))
                existente.Origem = nova.Origem;
            return existente;
        }
        Abas.Add(nova);
        return nova;
    }
}
