using MimeKit;

namespace Pmvni.Correio.Composicao;

/// <summary>Um contato ou grupo da conta indicada. O grupo já vem expandido, para revisão antes de enviar.</summary>
public sealed record SugestaoDeContato(string Nome, string Enderecos)
{
    public override string ToString() => string.IsNullOrWhiteSpace(Nome) ? Enderecos : $"{Nome} · {Enderecos}";
}

/// <summary>
/// Contrato da composição com as sessões do Editor. Uma mensagem passada a um delegado pertence
/// ao chamador e os seus fluxos só são válidos até o retorno. RecuperarAsync transfere a propriedade.
/// SalvarRascunhoAsync só devolve uma chave após a confirmação no servidor.
/// </summary>
public sealed record ServicosDeComposicao(
    CofreCorreio Cofre,
    Func<IReadOnlyList<Conta>> Contas,
    Func<string, IReadOnlyList<SugestaoDeContato>> Contatos,
    Func<string, MimeMessage, Chave?, long, CancellationToken, Task<Chave>> SalvarRascunhoAsync,
    Func<string, MimeMessage, Chave?, IProgress<double>?, CancellationToken, Task<ResultadoEnvio>> EnviarAsync,
    Func<string, string, MimeMessage, CancellationToken, Task> ProtegerAsync,
    Func<string, string, CancellationToken, Task<MimeMessage?>> RecuperarAsync,
    Func<string, string, CancellationToken, Task> ApagarAsync,
    Func<Chave, CancellationToken, Task> DescartarAsync,
    Action<string> Avisar,
    Func<string, MimeMessage, CancellationToken, Task<Chave>>? SalvarModeloAsync = null,
    Func<string, string, CancellationToken, Task<bool>>? BloquearReenvioAsync = null,
    Func<Chave, CancellationToken, Task<MimeMessage>>? AbrirRascunhoAsync = null,
    Func<string, string, SegurancaIdentidade?>? SegurancaIdentidade = null,
    Func<string, string, VinculoIdentidade?>? Vinculo = null)
{
    public Func<string, MimeMessage, Chave?, IProgress<double>?, CancellationToken, Task<ResultadoEnvio>>? EnviarComCopiaAsync { get; init; }
    public Func<Chave, string, CancellationToken, Task<bool>>? RascunhoUnicoAsync { get; init; }
}
