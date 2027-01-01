using System.Security.Cryptography;
using System.Text.Json;
using Pmvni.Composicao.Web;
using Xunit;

namespace Pmvni.Web.Testes;

public sealed class PublicacaoPdfTestes : IDisposable
{
    readonly DirectoryInfo pasta = Directory.CreateTempSubdirectory("pmvni-par-");
    string Pdf => Path.Combine(pasta.FullName, "folhas.pdf");
    string Recibo => Exportador.CaminhoReciboDe(Pdf);
    static readonly byte[] Novo = "%PDF-1.7 teste"u8.ToArray();
    static readonly byte[] Json = JsonSerializer.SerializeToUtf8Bytes(new { sha256_pdf = Convert.ToHexStringLower(SHA256.HashData(Novo)) });
    void Anterior()
    {
        File.WriteAllText(Pdf, "versão A");
        File.WriteAllText(Recibo, "recibo A");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Confirma_ambos_antes_da_limpeza(bool substituir)
    {
        if (substituir) Anterior();
        var destino = VersaoExportacao.Ler(Pdf);
        Assert.Equal(substituir, destino.Existe);
        Assert.Null(PublicacaoPdf.Gravar(destino, Novo, Json));
        Assert.Equal(Novo, File.ReadAllBytes(Pdf));
        Assert.Equal(Json, File.ReadAllBytes(Recibo));
        Assert.Equal(2, pasta.GetFiles().Length);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void Mudanca_pede_nova_confirmacao_sem_substituir(bool substituir, bool recibo)
    {
        if (substituir) Anterior();
        var versao = VersaoExportacao.Ler(Pdf);
        var arquivo = recibo ? Recibo : Pdf;
        File.WriteAllText(arquivo, recibo ? "recibo B" : "versão B");
        Assert.Throws<DestinoExportacaoAlteradoException>(() => PublicacaoPdf.Gravar(versao, Novo, Json));
        Assert.EndsWith(" B", File.ReadAllText(arquivo));
        Assert.Equal(substituir ? 2 : 1, pasta.GetFiles().Length);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Falha_intermediaria_restaura_o_par_e_exclui_concorrencia(bool substituir)
    {
        if (substituir) Anterior();
        var destino = VersaoExportacao.Ler(Pdf);
        Assert.Throws<IOException>(() => PublicacaoPdf.Gravar(destino, Novo, Json, etapa =>
        {
            if (etapa != EtapaExportacao.Pdf) return;
            Assert.ThrowsAny<IOException>(() => PublicacaoPdf.Gravar(destino, Novo, Json));
            throw new IOException("interrompida");
        }));
        if (substituir)
        {
            Assert.Equal("versão A", File.ReadAllText(Pdf));
            Assert.Equal("recibo A", File.ReadAllText(Recibo));
        }
        Assert.Equal(substituir ? 2 : 0, pasta.GetFiles().Length);
    }

    [Fact]
    public async Task Cancelamento_mantem_destino_e_exige_consentimento_apos_mudanca()
    {
        var decisoes = 0;
        Task<bool> Cancelar() { decisoes++; return Task.FromResult(false); }
        var ausente = VersaoExportacao.Ler(Pdf);
        Assert.True(await ausente.AutorizarAsync(false, Cancelar));
        Assert.Equal(0, decisoes);
        Assert.False(await ausente.AutorizarAsync(true, Cancelar));
        Anterior();
        Assert.False(await VersaoExportacao.Ler(Pdf).AutorizarAsync(false, Cancelar));
        Assert.Equal(2, decisoes);
        Assert.Equal("versão A", File.ReadAllText(Pdf));
        Assert.Equal("recibo A", File.ReadAllText(Recibo));
    }

    [Fact]
    public void Recibo_incompativel_nao_inicia_publicacao()
    {
        Anterior();
        Assert.Throws<InvalidDataException>(() => PublicacaoPdf.Gravar(VersaoExportacao.Ler(Pdf), [1, 2], Json));
        Assert.Equal(2, pasta.GetFiles().Length);
        Assert.Equal("versão A", File.ReadAllText(Pdf));
        Assert.Equal("recibo A", File.ReadAllText(Recibo));
    }

    [Fact]
    public void Recibo_modificado_entre_trocas_recusa_e_preserva_a_versao_externa()
    {
        Anterior();
        Assert.Throws<DestinoExportacaoAlteradoException>(() => PublicacaoPdf.Gravar(VersaoExportacao.Ler(Pdf), Novo, Json, etapa =>
        {
            if (etapa == EtapaExportacao.Pdf) File.WriteAllText(Recibo, "externo");
        }));
        Assert.Equal("versão A", File.ReadAllText(Pdf));
        Assert.Equal("externo", File.ReadAllText(Recibo));
        Assert.Equal(2, pasta.GetFiles().Length);
    }

    [Fact]
    public void Interferencia_apos_troca_preserva_o_externo_e_a_copia_ate_recuperacao()
    {
        Anterior();
        Assert.ThrowsAny<IOException>(() => PublicacaoPdf.Gravar(VersaoExportacao.Ler(Pdf), Novo, Json, etapa =>
        {
            if (etapa == EtapaExportacao.Pdf) File.WriteAllText(Pdf, "externo");
        }));
        Assert.ThrowsAny<IOException>(() => VersaoExportacao.Ler(Pdf));
        Assert.Equal("externo", File.ReadAllText(Pdf));
        File.Move(Pdf, Pdf + ".externo");
        VersaoExportacao.Ler(Pdf);
        Assert.Equal("versão A", File.ReadAllText(Pdf));
        Assert.Equal("recibo A", File.ReadAllText(Recibo));
        Assert.Equal(3, pasta.GetFiles().Length);
    }

    [Fact]
    public void Recuperacao_confirmada_com_pdf_externo_conserva_ambos_os_backups()
    {
        Anterior();
        var destino = VersaoExportacao.Ler(Pdf);
        Assert.NotNull(PublicacaoPdf.Gravar(destino, Novo, Json, etapa =>
        {
            if (etapa == EtapaExportacao.Confirmada) throw new IOException("limpeza interrompida");
        }));
        File.WriteAllText(Pdf, "externo");
        Assert.ThrowsAny<IOException>(() => VersaoExportacao.Ler(Pdf));
        Assert.Equal("externo", File.ReadAllText(Pdf));
        Assert.Equal(Json, File.ReadAllBytes(Recibo));
        Assert.True(File.Exists(destino.Diario));
        Assert.Equal(2, pasta.GetFiles("*.BAK").Length);
        File.WriteAllBytes(Pdf, Novo);
        VersaoExportacao.Ler(Pdf);
        Assert.Equal(2, pasta.GetFiles().Length);
    }

    [Fact]
    public void Limpeza_pendente_nao_desfaz_a_publicacao_confirmada()
    {
        Anterior();
        var aviso = PublicacaoPdf.Gravar(VersaoExportacao.Ler(Pdf), Novo, Json, etapa =>
        {
            if (etapa == EtapaExportacao.Confirmada) throw new IOException("bloqueio");
        });
        Assert.NotNull(aviso);
        VersaoExportacao.Ler(Pdf);
        Assert.Equal(Novo, File.ReadAllBytes(Pdf));
        Assert.Equal(Json, File.ReadAllBytes(Recibo));
        Assert.Equal(2, pasta.GetFiles().Length);
    }

    public void Dispose() => pasta.Delete(true);
}
