using Pmvni.Agentes;
using Pmvni.App;
using Xunit;

namespace Pmvni.Revisao.Testes;

public class PastasDaBaseTestes
{
    [Fact]
    public async Task consultas_simultaneas_compartilham_sondagem_mas_o_proximo_acesso_tenta_de_novo()
    {
        var pasta = new PastasDaBase("origem-ficticia", "");
        var chamadas = 0;
        using var inicio = new ManualResetEventSlim();
        using var sair = new ManualResetEventSlim();
        bool Conferir(string _) { Interlocked.Increment(ref chamadas); inicio.Set(); return sair.Wait(TimeSpan.FromSeconds(6)); }
        var primeira = pasta.ResolverAsync(Conferir);
        Assert.True(inicio.Wait(TimeSpan.FromSeconds(2)));
        var segunda = pasta.ResolverAsync(Conferir);
        sair.Set();
        await Task.WhenAll(primeira, segunda);
        Assert.Equal(1, chamadas);
        Assert.Equal("origem-ficticia", await pasta.ResolverAsync(Conferir));
        Assert.Equal(2, chamadas);
    }

    [Fact]
    public async Task resolver_ignora_origens_em_branco_antes_de_consultar_o_disco()
    {
        var consultadas = new List<string>();
        var pastas = new PastasDaBase(" ", "alternativa");
        Assert.Equal("alternativa", await pastas.ResolverAsync(caminho => { consultadas.Add(caminho); return true; }));
        Assert.Equal(new[] { "alternativa" }, consultadas);
        Assert.Null(await new PastasDaBase("", " ").ResolverAsync(_ => true));
    }

    [Theory]
    [InlineData("")]
    [InlineData("  \t ")]
    public void origens_em_branco_voltam_ao_padrao_sem_usar_a_pasta_de_trabalho(string vazia)
    {
        using var pasta = Ambiente.PastaDeTeste("origens-em-branco");
        var ajustes = new Ajustes
        {
            PastaQgisRede = vazia, PastaQgis = vazia,
            PastaAlfrescoRede = vazia, PastaAlfrescoAlternativa = vazia
        };
        ajustes.Salvar(pasta);
        var reaberto = Ajustes.Carregar(pasta);
        Assert.Null(reaberto.PastaQgisRede);
        Assert.Null(reaberto.PastaQgis);
        Assert.Null(reaberto.PastaAlfrescoRede);
        Assert.Null(reaberto.PastaAlfrescoAlternativa);
    }

    [Fact]
    public async Task qgis_usa_a_rede_quando_a_base_esta_disponivel_e_preserva_as_escolhas()
    {
        using var pasta = Ambiente.PastaDeTeste("qgis-origens");
        var rede = Directory.CreateDirectory(Path.Combine(pasta, "rede")).FullName;
        var alternativa = Directory.CreateDirectory(Path.Combine(pasta, "alternativa")).FullName;
        var ajustes = new Ajustes { PastaQgisRede = rede, PastaQgis = alternativa };
        ajustes.Salvar(pasta);
        var reaberto = Ajustes.Carregar(pasta);
        Assert.Null(await reaberto.ResolverPastaQgisAsync());
        File.WriteAllText(Path.Combine(alternativa, "cadastro.sqlite"), "");
        Assert.Equal(alternativa, await reaberto.ResolverPastaQgisAsync());
        File.WriteAllText(Path.Combine(rede, "cadastro.sqlite"), "");
        Assert.Equal(rede, await reaberto.ResolverPastaQgisAsync());
        Directory.Delete(rede, true);
        Assert.Equal(alternativa, await reaberto.ResolverPastaQgisAsync());
    }

    [Fact]
    public async Task alfresco_prefere_a_rede_e_abre_o_pdf_alternativo_quando_falta_na_rede()
    {
        using var pasta = Ambiente.PastaDeTeste("alfresco-origens");
        var rede = Path.Combine(pasta, "rede");
        var alternativa = Path.Combine(pasta, "alternativa");
        var relativo = Path.Combine("2007", "Protocolo 2-2007.pdf");
        var ajustes = new Ajustes { PastaAlfrescoRede = rede, PastaAlfrescoAlternativa = alternativa };
        ajustes.Salvar(pasta);
        var reaberto = Ajustes.Carregar(pasta);
        Directory.CreateDirectory(Path.Combine(alternativa, "2007"));
        File.WriteAllText(Path.Combine(alternativa, relativo), "");
        Assert.Equal(alternativa, await reaberto.ResolverPastaAlfrescoAsync());
        Directory.CreateDirectory(Path.Combine(rede, "2007"));
        Assert.Equal(rede, await reaberto.ResolverPastaAlfrescoAsync());
        Assert.Equal(Path.Combine(alternativa, relativo), await reaberto.ResolverArquivoAlfrescoAsync(relativo));
        File.WriteAllText(Path.Combine(rede, relativo), "");
        Assert.Equal(Path.Combine(rede, relativo), await reaberto.ResolverArquivoAlfrescoAsync(relativo));
        Assert.Null(await reaberto.ResolverArquivoAlfrescoAsync("../fora.pdf"));
    }

    [Fact]
    public void perfil_antigo_com_qgis_em_unc_migra_a_escolha_para_rede()
    {
        using var pasta = Ambiente.PastaDeTeste("qgis-unc-antiga");
        var rede = @"\\servidor\obras\qgis";
        File.WriteAllText(Path.Combine(pasta, Ajustes.NomeArquivo),
            System.Text.Json.JsonSerializer.Serialize(new { pasta_qgis = rede }));
        var a = Ajustes.Carregar(pasta);
        Assert.Equal(rede, a.PastaQgisRede);
        Assert.Null(a.PastaQgis);
        Assert.Equal(rede, CaminhoCompartilhado.Obter(rede));
    }
}
