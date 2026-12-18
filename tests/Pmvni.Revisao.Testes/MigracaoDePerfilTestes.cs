using Pmvni.Composicao.Web;
using Xunit;

namespace Pmvni.Revisao.Testes;

public sealed class MigracaoDePerfilTestes
{
    static string Gravar(string pasta, string nome, string conteudo)
    {
        var caminho = Path.Combine(pasta, nome);
        Directory.CreateDirectory(Path.GetDirectoryName(caminho)!);
        File.WriteAllText(caminho, conteudo);
        return caminho;
    }

    [Fact]
    public void Bloqueio_do_pdf_nao_publica_acervo_parcial_e_permite_nova_tentativa()
    {
        using var p = Ambiente.PastaDeTeste("perfil-ocupado");
        var local = Path.Combine(p, "local");
        var destino = Path.Combine(p, "novo");
        var leis = Path.Combine(local, "legislacao");
        var nova = Path.Combine(destino, "legislacao");
        Gravar(local, "ajustes.json", "original");
        Gravar(leis, "catalogo.json", "catálogo");
        var pdf = Gravar(leis, "sub/lei.pdf", "amostra");
        using (File.Open(pdf, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            var incompleto = PastaDados.Migrar(local, destino);
            Assert.Equal(destino, incompleto.Ajustes);
            Assert.Equal(leis, incompleto.Legislacao);
            Assert.True(incompleto.LeisLocais);
            Assert.False(Directory.Exists(nova));
            Assert.Empty(Directory.EnumerateDirectories(destino));
        }
        var pronto = PastaDados.Migrar(local, destino);
        Assert.Equal(nova, pronto.Legislacao);
        Assert.False(pronto.LeisLocais);
        Assert.Equal("amostra", File.ReadAllText(Path.Combine(nova, "sub", "lei.pdf")));
        Assert.Equal("amostra", File.ReadAllText(pdf));
    }

    [Fact]
    public void Bloqueio_dos_ajustes_nao_interrompe_as_leis_nem_publica_um_arquivo_vazio()
    {
        using var p = Ambiente.PastaDeTeste("perfil-ajustes");
        var local = Path.Combine(p, "local");
        var destino = Path.Combine(p, "novo");
        var ajustes = Gravar(local, "ajustes.json", "configuração antiga");
        Gravar(local, "legislacao/lei.pdf", "amostra");
        using (File.Open(ajustes, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            var bloqueado = PastaDados.Migrar(local, destino);
            Assert.True(bloqueado.AjustesLocais);
            Assert.Equal(local, bloqueado.Ajustes);
            Assert.False(File.Exists(Path.Combine(destino, "ajustes.json")));
            Assert.Equal("amostra", File.ReadAllText(Path.Combine(destino, "legislacao/lei.pdf")));
        }
        var pronto = PastaDados.Migrar(local, destino);
        Assert.Equal(destino, pronto.Ajustes);
        Assert.Equal("configuração antiga", File.ReadAllText(Path.Combine(pronto.Ajustes, "ajustes.json")));
    }

    [Fact]
    public void Nunca_substitui_dados_ja_existentes_no_perfil_novo()
    {
        using var p = Ambiente.PastaDeTeste("perfil-distinto");
        var local = Path.Combine(p, "local");
        var destino = Path.Combine(p, "novo");
        Gravar(local, "ajustes.json", "antigos");
        Gravar(local, "legislacao/outra.pdf", "anterior");
        Gravar(destino, "ajustes.json", "preservar");
        Gravar(destino, "legislacao/catalogo.json", "novo");
        var atual = PastaDados.Migrar(local, destino);
        Assert.Equal("preservar", File.ReadAllText(Path.Combine(atual.Ajustes, "ajustes.json")));
        Assert.Equal("novo", File.ReadAllText(Path.Combine(atual.Legislacao, "catalogo.json")));
        Assert.Single(Directory.GetFiles(atual.Legislacao));
    }

    [Fact]
    public async Task Duas_janelas_recebem_o_mesmo_conjunto_e_entradas_incompletas_nao_acompanham_o_perfil()
    {
        using var p = Ambiente.PastaDeTeste("perfil-duplo");
        var local = Path.Combine(p, "local");
        var destino = Path.Combine(p, "novo");
        var leis = Path.Combine(local, "legislacao");
        Gravar(local, "ajustes.json", "ok");
        Gravar(leis, ".entrada/incompleto.pdf", "transitório");
        Gravar(leis, "catalogo.json.tmp", "transitório");
        Gravar(leis, "catalogo.json.bak", "preservar");
        for (int i = 0; i < 12; i++) Gravar(leis, "norma" + i + ".pdf", i.ToString());
        var resultados = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => Task.Run(() => PastaDados.Migrar(local, destino))));
        foreach (var r in resultados)
        {
            Assert.False(r.AjustesLocais);
            Assert.False(r.LeisLocais);
            Assert.Equal(13, Directory.GetFiles(r.Legislacao).Length);
            Assert.Empty(Directory.GetDirectories(r.Legislacao));
            Assert.Equal("preservar", File.ReadAllText(Path.Combine(r.Legislacao, "catalogo.json.bak")));
        }
        Assert.Single(Directory.GetFiles(destino));
        Assert.Single(Directory.GetDirectories(destino));
        Assert.True(File.Exists(Path.Combine(leis, ".entrada/incompleto.pdf")));
    }
}
