using Xunit;

namespace Pmvni.Revisao.Testes.DespachosTestes;

/// <summary>O certificado genérico do Setor de Análise e Aprovação de Projetos (2026-12-07): criado no kit com a senha do pacote de emissão,
/// reaproveitado depois, recusado com outra senha. Tudo em pastas de teste; nada toca a rede nem o repositório do Windows.</summary>
public sealed class CertificadoDoSetorTestes
{
    static readonly DateTimeOffset Agora = new(2027, 1, 15, 10, 0, 0, TimeSpan.FromHours(-3));

    static string KitComEmissao(PastaTeste pasta)
    {
        var kit = Path.Combine(pasta, "kit");
        Directory.CreateDirectory(Path.Combine(kit, CertificadoDoSetor.Pasta));
        AssinaturaFicticia.GravarPfx(Path.Combine(kit, CertificadoDoSetor.Pasta),
            AssinaturaFicticia.Pfx(de: Agora.AddDays(-1), ate: Agora.AddYears(1)), "PMVNI-Emissao.pfx");
        return kit;
    }

    [Fact]
    public void Cria_no_kit_com_a_senha_da_emissao_e_reaproveita_depois()
    {
        using var pasta = Ambiente.PastaDeTeste("certificado-setor");
        var kit = KitComEmissao(pasta);
        string impressao;
        using (var c = CertificadoDoSetor.AbrirDoKit([kit], [kit], AssinaturaFicticia.Senha, Agora))
        {
            Assert.Equal(CertificadoDoSetor.Titular, c.Info.Titular);
            Assert.Null(CertificadoDigital.Problema(c.Certificado, Agora));
            impressao = c.Info.ImpressaoDigital;
        }
        Assert.True(File.Exists(CertificadoDoSetor.Caminho(kit)));
        Assert.True(File.Exists(CertificadoDoSetor.CaminhoPublico(kit)));
        Assert.Empty(Directory.GetFiles(Path.Combine(kit, CertificadoDoSetor.Pasta), "*.tmp"));
        // O .pfx exige a senha; sem ela, não abre.
        Assert.Throws<AssinaturaDigitalException>(() => CertificadoDigital.AbrirArquivo(CertificadoDoSetor.Caminho(kit), ""));
        // Outra estação (só leitura do kit) recebe o mesmo certificado; nada é recriado.
        using var outra = CertificadoDoSetor.AbrirDoKit([kit], [], AssinaturaFicticia.Senha, Agora);
        Assert.Equal(impressao, outra.Info.ImpressaoDigital);
    }

    [Fact]
    public void Senha_diferente_da_emissao_nao_cria_nada()
    {
        using var pasta = Ambiente.PastaDeTeste("certificado-setor-senha");
        var kit = KitComEmissao(pasta);
        var e = Assert.Throws<AssinaturaDigitalException>(() => CertificadoDoSetor.AbrirDoKit([kit], [kit], "outra-senha", Agora));
        Assert.Equal(CertificadoDoSetor.SenhaErrada, e.Message);
        Assert.False(File.Exists(CertificadoDoSetor.Caminho(kit)));
    }

    [Fact]
    public void Sem_kit_acessivel_o_motivo_fica_claro()
    {
        using var pasta = Ambiente.PastaDeTeste("certificado-setor-sem-kit");
        var kit = KitComEmissao(pasta);
        var e = Assert.Throws<AssinaturaDigitalException>(() =>
            CertificadoDoSetor.AbrirDoKit([kit], [Path.Combine(pasta, "rede-inexistente")], AssinaturaFicticia.Senha, Agora));
        Assert.Equal(CertificadoDoSetor.Indisponivel, e.Message);
    }

    [Fact]
    public void Senha_automatica_vem_do_arquivo_ao_lado_do_pacote_de_emissao()
    {
        using var pasta = Ambiente.PastaDeTeste("certificado-setor-senha-auto");
        var kit = KitComEmissao(pasta);
        Assert.Null(CertificadoDoSetor.SenhaAutomatica([kit]));
        File.WriteAllText(Path.Combine(kit, CertificadoDoSetor.Pasta, "PMVNI-Emissao.senha"), AssinaturaFicticia.Senha + "\r\n");
        Assert.Equal(AssinaturaFicticia.Senha, CertificadoDoSetor.SenhaAutomatica([kit]));
    }
}
