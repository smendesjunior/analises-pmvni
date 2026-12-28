namespace Pmvni.Correio.Migracao;

public sealed record ResumoContaMigrada(string Id, string Nome, string Endereco, int Identidades,
    int Etiquetas, int Regras, string[] Avisos)
{
    public int Assinaturas { get; init; }
    public FiltroAnterior[] FiltrosPendentes { get; init; } = [];
    public VinculoAnterior[] VinculosPendentes { get; init; } = [];
    public override string ToString() =>
        $"{Nome} · {Identidades} identidade(s), {Assinaturas} assinatura(s), {Etiquetas} etiqueta(s), {Regras} regra(s)";
}

public sealed record FiltroAnterior(string Nome, string Condicao, string[] Acoes, string Motivo, bool Ativa)
{
    public override string ToString() => $"{Nome} · {(Ativa ? "ativo" : "inativo")} no perfil anterior";
}

public sealed record VinculoAnterior(string Endereco, string Campo, string Origem, string Motivo)
{
    public override string ToString() => $"{Endereco} · {Campo}";
}

public sealed record AssinaturaPendente(string ContaId, string Endereco, string NomeArquivo, string Motivo)
{
    public string EstadoOriginal { get; init; } = "";
    public override string ToString() => $"{Endereco} · {NomeArquivo} · {Motivo}";
}

public sealed record ItemLocal(string Id, string Pasta, string Assunto, string? ContaSugerida, FuncaoPasta Funcao,
    string Motivo, long Bytes, string Backup)
{
    public string Remetente { get; init; } = "";
    public DateTimeOffset? Data { get; init; }
    public string Etiquetas { get; init; } = "";
    public bool Permite(Conta conta) => conta.Ativa && (ContaSugerida == null || ContaSugerida == conta.Id);
    public override string ToString() => $"{Pasta} · {Assunto} · {Motivo}";
}

public sealed record RelatorioMigracao(bool Encontrado, string Backup, string[] Avisos, ResumoContaMigrada[] Contas,
    ItemLocal[] Pendentes, long Bytes = 0, int Arquivos = 0, int Pessoas = 0, int Compromissos = 0,
    int Cartoes = 0, int Provedores = 0)
{
    public AssinaturaPendente[] AssinaturasPendentes { get; init; } = [];
    // Relatórios salvos antes da limpeza automática precisam de nova conferência.
    public bool? TodasAsContasReconhecidas { get; init; }
    public string Resumo => !Encontrado ? "Nenhum perfil anterior do Editor foi encontrado." :
        $"{Contas.Length} conta(s) IMAP, {Arquivos} arquivo(s), {Bytes / 1048576d:N1} MiB. " +
        (Backup.Length == 0 ? "Inventário somente leitura." :
            $"{Pessoas} contato(s) e lista(s), {Compromissos} compromisso(s) e tarefa(s), " +
            $"{Cartoes} cartão(ões), {Provedores} provedor(es), {Pendentes.Length} mensagem(ns) local(is) para revisar. " +
            "Use Conectar conta nas caixas que pedem autenticação.");
}

internal sealed record EntradaPerfil(string Relativo, long Tamanho, long Modificado, string? Sha256 = null, bool Pasta = false);
internal sealed record MensagemLocal(ItemLocal Item, string Arquivo, long Inicio, bool Mbox, string Sha256);

internal sealed partial class LeitorDePerfil(string perfil, string perfilOriginal)
{
    readonly List<Conta> contas = [];
    readonly List<Etiqueta> etiquetas = [];
    readonly List<RegraLocal> regras = [];
    readonly List<PessoaCorreio> pessoas = [];
    readonly List<Compromisso> agenda = [];
    readonly List<ProvedorCorreio> provedores = [];
    readonly List<SegurancaIdentidade> seguranca = [];
    readonly List<VinculoIdentidade> vinculos = [];
    readonly List<ResumoContaMigrada> resumos = [];
    readonly List<MensagemLocal> locais = [];
    readonly List<AssinaturaPendente> pendencias = [];
    readonly HashSet<string> avisos = new(StringComparer.Ordinal);
    readonly Dictionary<string, string> prefs = new(StringComparer.Ordinal);
    internal IReadOnlyList<MensagemLocal> Locais => locais;
    internal string Raiz => perfil;
    internal string Origem => perfilOriginal;
    internal int Cartoes { get; set; }
    internal void Avisar(string aviso) => avisos.Add(aviso);

    internal RelatorioMigracao Relatorio(string backup, IReadOnlyList<EntradaPerfil> arquivos) => new(true,
        backup, avisos.Order().ToArray(), [.. resumos], locais.Select(m => m.Item).ToArray(),
        arquivos.Sum(a => a.Tamanho), arquivos.Count(a => !a.Pasta), pessoas.Count, agenda.Count, Cartoes, provedores.Count)
        { AssinaturasPendentes = [.. pendencias], TodasAsContasReconhecidas = todasAsContasReconhecidas };

    internal Preferencias Preferencias() => new()
    {
        Contas = [.. contas], Etiquetas = [.. etiquetas], Regras = [.. regras], Provedores = [.. provedores],
        ReferenciasEtiquetas = [.. referencias],
        SegurancaIdentidades = [.. seguranca], VinculosIdentidades = [.. vinculos],
        Pessoas = pessoas.DistinctBy(p => p.Origem).ToArray(), Agenda = agenda.DistinctBy(a => a.Origem).ToArray(),
        Compacta = Valor("mail.uidensity") == "0",
        RecentesPrimeiro = Ativa("extensions.cartoes-fluent.conversationNewestFirst"),
        Notificar = Ativa("mail.biff.show_alert", true),
        MostrarPrevia = Ativa("mail.biff.alert.show_preview"),
        Silenciosa = !Ativa("mail.biff.play_sound", true)
    };
}
