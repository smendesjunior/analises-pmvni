using Pmvni.App;
using Xunit;

namespace Pmvni.Revisao.Testes.DespachosTestes;

public sealed class PublicarPranchasTestes
{
    static EmissaoAprovacao Preparar(string pasta)
    {
        var pranchas = Enumerable.Range(1, 3).Select(i => new PranchaAprovacao(
            Path.Combine(pasta, $"Folha-{i}.pdf"), [(byte)i], "123", [(800, 600)])).ToArray();
        foreach (var p in pranchas) p.Folhas[0].TemCarimbo = true;
        return new LoteAprovacao(pranchas).PrepararEmissao(pasta, pranchas.ToDictionary(p => p, p => p.Original));
    }

    [Fact]
    public async Task Arquivo_modificado_nao_se_passa_por_via_emitida()
    {
        using var pasta = new PastaTeste(Directory.CreateTempSubdirectory("pmvni-prancha-").FullName);
        var lote = Preparar(pasta);
        using var reserva = new ReservaDePranchas();
        var recibos = lote.Gravar(i => i.Desenhada, reserva: reserva);
        var recibo = recibos[0];
        Assert.Equal(lote.Itens[0].Destino, recibo.Destino);
        var via = await recibo.LerConferidaAsync();
        File.WriteAllBytes(recibo.Destino, [99]);
        await Assert.ThrowsAnyAsync<IOException>(() => recibo.LerConferidaAsync());
        Assert.Equal(new byte[] { 99 }, File.ReadAllBytes(recibo.Destino));
        Assert.Equal(via, File.ReadAllBytes(recibo.CaminhoRecuperacao));
    }

    [Fact]
    public void Mudanca_de_mesmo_tamanho_apos_confirmar_nao_e_sobrescrita()
    {
        using var pasta = Ambiente.PastaDeTeste("pranchas-mudanca");
        var destino = Preparar(pasta).Itens.Last().Destino;
        File.WriteAllBytes(destino, [50]);
        var lote = Preparar(pasta);
        File.WriteAllBytes(destino, [51]);
        Assert.ThrowsAny<IOException>(() => lote.Gravar(i => i.Desenhada));
        Assert.Equal(new byte[] { 51 }, File.ReadAllBytes(destino));
        Assert.Single(Directory.GetFiles(pasta));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Destino_que_apareceu_ou_desapareceu_depois_da_conferencia_exige_nova_decisao(bool existia)
    {
        using var pasta = Ambiente.PastaDeTeste("pranchas-externa");
        var destino = Preparar(pasta).Itens[1].Destino;
        if (existia) File.WriteAllBytes(destino, [17]);
        var lote = Preparar(pasta);
        if (existia) File.Delete(destino); else File.WriteAllBytes(destino, [18]);
        Assert.ThrowsAny<IOException>(() => lote.Gravar(i => i.Desenhada));
        Assert.Equal(existia ? 0 : 1, Directory.GetFiles(pasta).Length);
        if (!existia) Assert.Equal(new byte[] { 18 }, File.ReadAllBytes(destino));
    }

    [Fact]
    public void Terceiro_pdf_aberto_sem_permitir_troca_restaura_o_primeiro_e_retira_o_segundo()
    {
        using var pasta = Ambiente.PastaDeTeste("pranchas-bloqueio");
        var destinos = Preparar(pasta).Itens;
        File.WriteAllBytes(destinos[0].Destino, [10]);
        File.WriteAllBytes(destinos[2].Destino, [30]);
        var lote = Preparar(pasta);
        using (File.OpenRead(destinos[2].Destino))
            Assert.ThrowsAny<IOException>(() => lote.Gravar(i => i.Desenhada));
        Assert.Equal(new byte[] { 10 }, File.ReadAllBytes(destinos[0].Destino));
        Assert.False(File.Exists(destinos[1].Destino));
        Assert.Equal(new byte[] { 30 }, File.ReadAllBytes(destinos[2].Destino));
        Assert.Equal(2, Directory.GetFiles(pasta).Length);
        lote.Gravar(i => i.Desenhada);
        Assert.Equal(3, Directory.GetFiles(pasta).Length);
        foreach (var item in lote.Itens) Assert.Equal(item.Desenhada, File.ReadAllBytes(item.Destino));
    }

    [Fact]
    public void Falha_de_assinatura_nao_publica_nenhum_pdf_nem_deixa_temporarios()
    {
        using var pasta = Ambiente.PastaDeTeste("pranchas-assinatura");
        var lote = Preparar(pasta);
        Assert.Throws<InvalidOperationException>(() => lote.Gravar(i =>
            i == lote.Itens[1] ? throw new InvalidOperationException("Simulação") : i.Desenhada));
        Assert.Empty(Directory.GetFiles(pasta).Select(Path.GetFileName));
    }

    [Theory]
    [InlineData("breve")]
    [InlineData("persistente")]
    [InlineData("modificado")]
    public void Falha_de_assinatura_respeita_leitor_e_versao_do_temporario(string caso)
    {
        if (!OperatingSystem.IsWindows()) return;
        using var pasta = new PastaTeste(Directory.CreateTempSubdirectory("pmvni-prancha-").FullName);
        var lote = Preparar(pasta);
        var avisos = new List<Exception>();
        FileStream? leitor = null;
        Thread? liberar = null;
        string? temporario = null;
        try
        {
            Assert.Throws<InvalidOperationException>(() => lote.Gravar(item =>
            {
                if (item != lote.Itens[1]) return item.Desenhada;
                temporario = Assert.Single(Directory.GetFiles(pasta, "*.TMP"));
                leitor = File.Open(temporario, FileMode.Open, FileAccess.ReadWrite, FileShare.Read);
                if (caso == "modificado") { leitor.WriteByte(99); leitor.Flush(); }
                if (caso != "persistente")
                {
                    liberar = new Thread(() => { Thread.Sleep(35); leitor.Dispose(); });
                    liberar.Start();
                }
                throw new InvalidOperationException("Simulação");
            }, avisos.Add));
        }
        finally { liberar?.Join(); leitor?.Dispose(); }
        Assert.Empty(Directory.GetFiles(pasta, "*.pdf"));
        if (caso == "breve")
        {
            Assert.Empty(avisos);
            Assert.False(File.Exists(temporario));
        }
        else
        {
            Assert.Single(avisos);
            Assert.True(File.Exists(temporario));
            if (caso == "modificado") Assert.Equal(new byte[] { 99 }, File.ReadAllBytes(temporario!));
        }
    }
}
