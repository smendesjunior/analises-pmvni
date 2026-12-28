namespace Pmvni.Correio.Testes.Migracao;

public sealed class CoresDoPerfilTestes
{
    [Theory]
    [InlineData(OrigemCorEtiqueta.Automatica, "#123456")]
    [InlineData(OrigemCorEtiqueta.Local, "#456789")]
    public async Task ImportarCorDaMesmaChavePreservaEdicaoLocalEReversao(OrigemCorEtiqueta origem, string cor)
    {
        using var ensaio = new PerfilSintetico();
        ensaio.Preencher();
        await using var central = ensaio.Abrir();
        const string email = "ana@exemplo.invalid";
        var conta = new Conta("nativa", email, new("imap.exemplo.invalid", 993, email, Tls.Direto, Autenticacao.OAuth2),
            new("smtp.exemplo.invalid", 465, email)) { Ativa = false };
        var existente = new Etiqueta(conta.Id, "DONO", "Manter nome", "#456789", TipoEtiqueta.Responsavel)
            { OrigemCor = origem };
        await central.AlterarAsync(p => p with { Contas = [conta], Etiquetas = [existente] });
        await ensaio.Migrador.PrepararAtualizacaoAsync(central, null, default);
        var resultado = Assert.Single(central.Opcoes.Etiquetas, e =>
            e.Chave.Equals("dono", StringComparison.OrdinalIgnoreCase));
        Assert.Equal("DONO", resultado.Chave);
        Assert.Equal("Manter nome", resultado.Nome);
        Assert.Equal(cor, resultado.Cor);
        await ensaio.Migrador.RestaurarAsync(central, default);
        Assert.Equal(existente, Assert.Single(central.Opcoes.Etiquetas));
    }
}
