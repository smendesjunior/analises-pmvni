using MimeKit;

namespace Pmvni.Correio;

public enum Tls { Direto, StartTls }
public enum Autenticacao { Senha, SenhaDeAplicativo, OAuth2 }
public enum CopiaEnviados { Confirmar, Servidor, Editor }
public enum FuncaoPasta { Comum, Entrada, Enviados, Rascunhos, Modelos, Arquivo, Spam, Lixeira, Todas }
public record Servidor(string Host, int Porta, string Usuario, Tls Tls = Tls.Direto,
    Autenticacao Autenticacao = Autenticacao.Senha);
public record Identidade(string Nome, string Endereco, string Assinatura = "", string? ResponderPara = null)
{
    public bool? AssinaturaHtml { get; init; }
}
public record Conta(string Id, string Endereco, Servidor Imap, Servidor Smtp)
{
    public string Nome { get; init; } = "";
    public Identidade[] Identidades { get; init; } = [];
    public Dictionary<FuncaoPasta, string> Pastas { get; init; } = [];
    public CopiaEnviados Copia { get; init; } = CopiaEnviados.Confirmar;
    public long? LimiteBytes { get; init; }
    public bool Ativa { get; init; } = true;
    public bool Minha(string email) => Endereco.Equals(email, StringComparison.OrdinalIgnoreCase) ||
        Identidades.Any(i => i.Endereco.Equals(email, StringComparison.OrdinalIgnoreCase));
    public override string ToString() => string.IsNullOrWhiteSpace(Nome) ? Endereco : $"{Nome} · {Endereco}";
}

public sealed record PastaRemota(string Nome, FuncaoPasta Funcao = FuncaoPasta.Comum, char Delimitador = '/',
    bool Assinada = true, bool Selecionavel = true, int? Total = null, int? NaoLidas = null, uint? UidValidity = null)
{
    public bool Gmail { get; init; }
    // Prefixo do espaço pessoal padrão de CREATE e RENAME, já com o delimitador.
    public string PrefixoRaiz { get; init; } = "";
    public bool Compartilhada { get; init; }
    // Uma pasta histórica pode contribuir com a lista sem virar destino de novas cópias.
    public bool OutrosEnvios { get; init; }
}
public readonly record struct Chave(string ContaId, string Pasta, uint UidValidity, uint Uid);
public sealed record AnexoRemoto(string Parte, string Nome, string Tipo, long? Bytes = null, string? Cid = null);
internal sealed record OrigemPrevia(Chave Chave, string Secao, string Transferencia, string? Charset, bool Html);
public sealed record Resumo(Chave Chave, string Assunto, string De, DateTimeOffset Data)
{
    public string Para { get; init; } = "";
    public string Cc { get; init; } = "";
    public string ResponderPara { get; init; } = "";
    public string Previa { get; init; } = "";
    internal OrigemPrevia? OrigemPrevia { get; init; }
    public string MessageId { get; init; } = "";
    public string EmRespostaA { get; init; } = "";
    public string[] Referencias { get; init; } = [];
    public ulong? GmailThreadId { get; init; }
    public ulong? GmailMessageId { get; init; }
    internal bool UsaMarcadoresGmail => GmailMessageId.HasValue || GmailThreadId.HasValue || MarcadoresGmail;
    [System.Text.Json.Serialization.JsonInclude]
    internal bool MarcadoresGmail { get; init; }
    internal StringComparer ComparadorEtiquetas => Etiqueta.Comparador(UsaMarcadoresGmail);
    public string[] Etiquetas { get; init; } = [];
    public AnexoRemoto[] Anexos { get; init; } = [];
    internal AnexoRemoto[] ImagensIncorporadas { get; init; } = [];
    internal AnexoRemoto[] PartesParaLeitura => ImagensIncorporadas.Length == 0 ? Anexos :
        Anexos.Length == 0 ? ImagensIncorporadas : [.. Anexos, .. ImagensIncorporadas];
    public bool Lida { get; init; }
    public bool Estrela { get; init; }
    public bool Rascunho { get; init; }
    [System.Text.Json.Serialization.JsonInclude]
    internal bool Automatica { get; init; }
    public bool Respondida { get; init; }
    public long Bytes { get; init; }
    public ulong? ModSeq { get; init; }
}
public sealed record CorpoMensagem(string Texto, string? Html = null, string? Cabecalhos = null, bool Truncado = false)
{
    // No multipart/alternative, text/plain pode existir só com quebras de linha.
    // Preserve o texto útil exatamente como recebido, inclusive a indentação.
    internal static string ExtrairTexto(string? simples, string? html) =>
        string.IsNullOrWhiteSpace(simples) && !string.IsNullOrWhiteSpace(html)
            ? HtmlSeguro.Texto(html) : simples ?? "";

    internal static string ExtrairTexto(MimeMessage original)
    {
        // Evite decodificar HTML de um EML grande quando o texto já é suficiente.
        var simples = original.TextBody;
        return string.IsNullOrWhiteSpace(simples) ? ExtrairTexto(simples, original.HtmlBody) : simples;
    }
}
public sealed record Alteracao(bool? Lida = null, bool? Estrela = null, string[]? Adicionar = null,
    string[]? Remover = null, bool? Respondida = null, ulong? SeModSeq = null);
public sealed record ConsultaRemota(string? Texto = null, string? De = null, string? Para = null,
    string? Assunto = null, string? Corpo = null, DateTime? Desde = null, DateTime? Antes = null,
    bool NaoLidas = false, bool Estrela = false, string[]? Referencias = null, ulong? GmailThreadId = null,
    string? MessageId = null)
{
    internal bool Cabecalhos { get; init; }
    internal bool PorFaixas { get; init; }
    public const int MaximoChavesEtiquetas = 16;
    // Limite inclusivo da retomada de Enviados, restrito a uma geração da pasta.
    internal uint? UidMinimo { get; init; }
    // Expansão de uma página de Enviados em uma única busca por lote do Gmail.
    internal ulong[]? ConversasGmail { get; init; }
    // O dicionário pertence apenas à execução corrente de EtapasHistoricoAsync.
    internal (Chave Alvo, IReadOnlyDictionary<Chave, Resumo> Lidos)? Historico { get; init; }
    // Reserve tag, UID SEARCH, CHARSET, paginação, predicados comuns e parênteses.
    internal const int OrcamentoReferencias = 8192 - 512;
    internal static int BytesReferencia(string id) => 3 *
        (40 + System.Text.Encoding.UTF8.GetByteCount(id) + id.Count(c => c is '"' or '\\'));
    // null omite o filtro. Uma lista vazia significa que nenhuma marca desta conta corresponde.
    public string[]? ChavesEtiquetas { get; init; }
}
public sealed record PaginaRemota(IReadOnlyList<Resumo> Itens, bool HaMais, uint UidValidity, int? Total = null)
{
    // Uma faixa de conteúdo pode ser concluída sem nenhuma ocorrência.
    internal uint? ContinuarAntesDe { get; init; }
}
public sealed record FaixaChegadas(IReadOnlyList<Resumo> Itens, uint UidValidity, uint ProximoUid);
public sealed record AvisoCaixa(int? NaoLidas, uint UidValidity, uint? ProximoUid, bool Online = true)
{
    // Compare apenas dentro da mesma sessão. Inclui invalidações sem alteração no UIDNEXT.
    public long RevisaoRemota { get; init; }
}
public enum AceiteSmtp { Aceito, Parcial, Incerto, Recusado }
public sealed record ReciboSmtp(AceiteSmtp Estado, string[] Aceitos, string[] Recusados)
{
    public string? Detalhe { get; init; }
}
public enum EstadoEnvio { Concluido, CopiaPendente, AConfirmar, Parcial, Recusado }
public sealed record ResultadoEnvio(EstadoEnvio Estado, string Mensagem, string[] Recusados);

/// <summary>Uma instância por conta. Nunca recebe índice de linha como destino de escrita.</summary>
public interface ICorreioRemoto : IAsyncDisposable
{
    Conta Conta { get; }
    Task TestarAsync(CancellationToken ct);
    Task<IReadOnlyList<PastaRemota>> PastasAsync(CancellationToken ct);
    Task CriarPastaAsync(string? pai, string nome, CancellationToken ct);
    Task RenomearPastaAsync(string pasta, string? pai, string novoNome, CancellationToken ct);
    Task AssinarAsync(string pasta, bool assinar, CancellationToken ct);
    Task RemoverPastaAsync(string pasta, CancellationToken ct);
    Task<FaixaChegadas> ChegadasAsync(uint desde, uint ateExclusivo, CancellationToken ct);
    Task<PaginaRemota> PaginaAsync(string pasta, uint? antesUid, int limite, CancellationToken ct);
    Task<PaginaRemota> BuscarAsync(string pasta, ConsultaRemota consulta, uint? antesUid, int limite, CancellationToken ct);
    Task<Resumo> ResumoAsync(Chave chave, CancellationToken ct);
    async Task<IReadOnlyList<Resumo>> AtualizarResumosAsync(IReadOnlyList<Chave> chaves, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var resultado = new List<Resumo>(chaves.Count);
        foreach (var chave in chaves.Distinct())
            resultado.Add(await ResumoAsync(chave, ct).ConfigureAwait(false));
        return resultado;
    }
    Task<string> PreviaAsync(Resumo resumo, CancellationToken ct) => Task.FromResult(resumo.Previa);
    Task<CorpoMensagem> CorpoAsync(Chave chave, CancellationToken ct);
    Task SalvarAnexoAsync(Chave chave, string parte, Stream destino, CancellationToken ct);
    const int LimiteMiniatura = 1536 * 1024;
    Task<bool> ObterParaMiniaturaAsync(Chave chave, string parte, Stream destino, CancellationToken ct);
    Task OriginalAsync(Chave chave, Stream destino, CancellationToken ct);
    Task<Resumo> AlterarAsync(Chave chave, Alteracao alteracao, CancellationToken ct);
    Task<Chave?> MoverAsync(Chave chave, string destino, bool copiar, CancellationToken ct);
    Task ExcluirAsync(Chave chave, CancellationToken ct);
    Task<Chave?> AnexarAsync(string pasta, MimeMessage mensagem, bool rascunho, CancellationToken ct);
    Task<Chave?> ProcurarMessageIdAsync(string pasta, string id, CancellationToken ct);
    Task<ReciboSmtp> EnviarAsync(MimeMessage mensagem, IProgress<double>? progresso, CancellationToken ct);
    Task MonitorarAsync(Action<AvisoCaixa> avisar, CancellationToken ct);
}
