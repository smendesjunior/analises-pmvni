using System.Security.Cryptography.X509Certificates;
using Xunit;

namespace Pmvni.Revisao.Testes.DespachosTestes;

public sealed class CertificacaoDeOrigemTestes
{
    [Fact]
    public void Pacote_de_teste_divergente_e_rejeitado_antes_da_instalacao()
    {
        using var pasta = Ambiente.PastaDeTeste("certificacao-divergente");
        var arquivo = AssinaturaFicticia.GravarPfx(pasta, AssinaturaFicticia.Pfx());
        var e = Assert.Throws<AssinaturaDigitalException>(() => CertificacaoPrancha.InstalarNesteWindows(AssinaturaFicticia.Senha, arquivo));
        Assert.Contains("não corresponde", e.Message);
        using var publico = CertificacaoPrancha.CertificadoPublico();
        Assert.False(publico.HasPrivateKey);
        using var titular = CertificadoDigital.AbrirArquivo(arquivo, AssinaturaFicticia.Senha);
        var visto = new PdfAssinado([], new LocalAssinatura(0, 0, 0, 50, 20), titular.Info, DateTimeOffset.Now);
        Assert.Contains("diverge", Assert.Throws<AssinaturaDigitalException>(() =>
            CertificacaoPrancha.Certificar(visto, visto.Quando, titular, publico)).Message);
    }

    [Fact]
    public void Copia_local_com_pacote_de_emissao_ilegivel_consulta_a_segunda_origem()
    {
        using var pasta = Ambiente.PastaDeTeste("certificacao-origens");
        var local = Path.Combine(pasta, "local");
        var fonte = Path.Combine(pasta, "fonte");
        var pastaLocal = Directory.CreateDirectory(Path.Combine(local, CertificadoDoSetor.Pasta));
        var pastaFonte = Directory.CreateDirectory(Path.Combine(fonte, CertificadoDoSetor.Pasta));
        File.WriteAllBytes(Path.Combine(pastaLocal.FullName, "PMVNI-Emissao.pfx"), [1, 2, 3]);
        AssinaturaFicticia.GravarPfx(pastaFonte.FullName, AssinaturaFicticia.Pfx(), "PMVNI-Emissao.pfx");
        using var aberto = CertificadoDoSetor.AbrirDoKit([local, fonte], [fonte], AssinaturaFicticia.Senha, DateTimeOffset.Now);
        Assert.Equal(CertificadoDoSetor.Titular, aberto.Info.Titular);
        Assert.False(File.Exists(CertificadoDoSetor.Caminho(local)));
        using var publico = X509CertificateLoader.LoadCertificateFromFile(CertificadoDoSetor.CaminhoPublico(fonte));
        Assert.Equal(aberto.Certificado.RawData, publico.RawData);
    }

    [Fact]
    public void Consulta_as_origens_na_ordem_sem_criar_na_copia_local()
    {
        using var pasta = Ambiente.PastaDeTeste("certificacao-lista");
        var somenteLocal = CertificadoDoSetor.Kits(pasta, true);
        Assert.Equal(new[] { pasta.Caminho }, somenteLocal.Leitura);
        Assert.Equal(somenteLocal.Leitura, somenteLocal.Criacao);
        var estacao = CertificadoDoSetor.Kits(pasta, false);
        Assert.Equal(pasta.Caminho, estacao.Leitura[0]);
        Assert.DoesNotContain(pasta.Caminho, estacao.Criacao);
        Assert.Equal(estacao.Criacao, estacao.Leitura.Skip(1));
        var arquivos = Directory.CreateDirectory(Path.Combine(pasta, CertificadoDoSetor.Pasta));
        File.WriteAllText(Path.Combine(arquivos.FullName, "PMVNI-Setor-Analise.cer"), "transferência interrompida");
        Assert.Null(CertificadoDoSetor.AbrirInstalado([pasta.Caminho], DateTimeOffset.Now));
        Assert.Empty(CertificadoDoSetor.Kits(null, true).Leitura);
    }
}
