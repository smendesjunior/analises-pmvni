namespace Pmvni.Correio.Composicao;

/// <summary>Preferência local por identidade. Mantém a assinatura importada intacta e
/// referencia a imagem do catálogo, sem copiá-la para a conta ou para outras identidades.</summary>
internal sealed record PadraoDeAssinatura(string? Imagem, string? Nome, string? Descricao)
{
    static string Chave(Conta conta, Identidade identidade)
    {
        if (!conta.Minha(identidade.Endereco))
            throw new AvisoComposicao("A assinatura não pertence à conta selecionada.");
        return "composicao/assinatura/v1/" + Conversas.ChaveLocal(conta.Id, identidade.Endereco.ToUpperInvariant());
    }

    internal static Task SalvarAsync(CofreCorreio cofre, Conta conta, Identidade identidade,
        CartaoInstitucional? cartao, bool original, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var chave = Chave(conta, identidade);
        if (original)
        {
            cofre.Apagar(chave);
            return Task.CompletedTask;
        }
        if (cartao is { Pronto: true } or { Html: not null } or { Cid: not null })
            throw new AvisoComposicao("Escolha uma assinatura da identidade ou do catálogo.");
        var preferencia = cartao?.Imagem is { } imagem ? new PadraoDeAssinatura(imagem, null, null) :
            new PadraoDeAssinatura(null, cartao?.Nome, cartao?.Descricao);
        return cofre.GravarAsync(chave, preferencia, ct);
    }

    internal static async Task<(bool Configurado, CartaoInstitucional? Cartao)> ObterAsync(
        CofreCorreio cofre, Conta conta, Identidade identidade, CancellationToken ct)
    {
        var salvo = await cofre.LerAsync<PadraoDeAssinatura>(Chave(conta, identidade), ct).ConfigureAwait(false);
        if (salvo == null) return (false, null);
        if (salvo.Imagem == null) return (true, salvo.Nome != null && salvo.Descricao != null
            ? new(salvo.Nome, salvo.Descricao) : null);
        var cartoes = await CartoesInstitucionais.ListarAsync(cofre, ct).ConfigureAwait(false);
        var escolhido = cartoes.SingleOrDefault(c => c.Imagem == salvo.Imagem);
        if (escolhido == null || !cofre.Existe(salvo.Imagem))
            throw new AvisoComposicao("O cartão padrão não está disponível. Escolha uma assinatura para esta mensagem.");
        return (true, escolhido);
    }
}
