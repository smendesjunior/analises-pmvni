using Xunit;

namespace Pmvni.Imoveis.Testes;

public sealed class CacheBaseQgisTestes : IDisposable
{
    readonly string pasta = BaseFicticia.Criar();
    readonly CacheBaseQgis cache = new();
    public void Dispose() => Directory.Delete(pasta, true);

    [Fact]
    public async Task consultas_simultaneas_compartilham_a_mesma_leitura_ate_a_releitura_manual()
    {
        var bases = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => Task.Run(() => cache.Obter(pasta))));
        Assert.All(bases, b => Assert.Same(bases[0], b));
        Assert.Same(bases[0], cache.Obter(Path.Combine(pasta, ".")));
        if (OperatingSystem.IsWindows()) Assert.Same(bases[0], cache.Obter(pasta.ToUpperInvariant()));
        File.WriteAllText(Path.Combine(pasta, "notas.txt"), "sem relação com o cadastro");
        Assert.Same(bases[0], cache.Obter(pasta));
        cache.Invalidar();
        Assert.NotSame(bases[0], cache.Obter(pasta));
    }

    [Fact]
    public void detecta_mudanca_so_no_dbf_e_inclusao_ou_remocao_de_camada()
    {
        var anterior = cache.Obter(pasta);
        var dbf = Path.Combine(pasta, "shapes", "Lotes.dbf");
        File.SetLastWriteTimeUtc(dbf, File.GetLastWriteTimeUtc(dbf).AddMinutes(1));
        var atual = cache.Obter(pasta);
        Assert.NotSame(anterior, atual);
        Assert.Null(atual[Camada.FaixaDominioDer]);
        BaseFicticia.IncluirFaixaDer(pasta);
        var comFaixa = cache.Obter(pasta);
        Assert.NotNull(comFaixa[Camada.FaixaDominioDer]);
        File.Delete(comFaixa[Camada.FaixaDominioDer]!.Fonte.Caminho);
        Assert.Null(cache.Obter(pasta)[Camada.FaixaDominioDer]);
    }

    [Fact]
    public void recarrega_sqlink_e_cadastro_sem_trocar_a_pasta()
    {
        var anterior = cache.Obter(pasta);
        var dir = Directory.CreateDirectory(Path.Combine(pasta, "SQLink PMU")).FullName;
        var csv = Path.Combine(dir, "Calcadas.csv");
        File.WriteAllText(csv, "ID;NOME DA VIA\n1;RUA A\n");
        Assert.Equal(1, cache.Obter(pasta).Mobilidade.Totais["Calcadas"]);
        File.AppendAllText(csv, "2;RUA B\n");
        var atual = cache.Obter(pasta);
        Assert.Equal(2, atual.Mobilidade.Totais["Calcadas"]);
        var sqlite = anterior.Inventario.BaseCadastral!.Caminho;
        File.SetLastWriteTimeUtc(sqlite, File.GetLastWriteTimeUtc(sqlite).AddMinutes(1));
        Assert.NotSame(atual, cache.Obter(pasta));
    }

    [Fact]
    public void cancelamento_e_falha_nao_impedem_nova_leitura_nem_devolvem_a_base_de_outra_pasta()
    {
        var primeira = cache.Obter(pasta);
        Assert.Throws<OperationCanceledException>(() => cache.Obter(pasta, ct: new CancellationToken(true)));
        Assert.Throws<DirectoryNotFoundException>(() => cache.Obter(Path.Combine(pasta, "inexistente")));
        var segunda = BaseFicticia.Criar();
        try
        {
            Assert.NotSame(primeira, cache.Obter(segunda));
            Assert.Equal(pasta, cache.Obter(pasta).Inventario.Pasta);
        }
        finally { Directory.Delete(segunda, true); }
    }

    sealed class Progresso(Action<string> acao) : IProgress<string>
    {
        public void Report(string value) => acao(value);
    }

    [Fact]
    public void camada_bloqueada_nao_fica_ausente_na_sessao_depois_de_liberada()
    {
        var via = Path.Combine(pasta, "shapes", "Logradouro.shp");
        using (File.Open(via, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            var parcial = cache.Obter(pasta);
            Assert.Null(parcial[Camada.Logradouros]);
            Assert.Same(parcial, cache.Obter(pasta));
        }
        var recuperada = cache.Obter(pasta);
        Assert.NotNull(recuperada[Camada.Logradouros]);
        Assert.Same(recuperada, cache.Obter(pasta));
    }

    [Theory]
    [InlineData("[]")]
    [InlineData("null")]
    [InlineData("{\"features\":{}}")]
    public void pesquisa_invalida_mantem_lotes_e_recupera_o_inventario_quando_corrigida(string conteudo)
    {
        var dir = Directory.CreateDirectory(Path.Combine(pasta, "SQLink PMU")).FullName;
        var arquivo = Path.Combine(dir, "Pesquisa ciclistas.geojson");
        const string total = "Pesquisa ciclistas (pontos no GeoJSON)";
        File.WriteAllText(arquivo, conteudo);
        var parcial = cache.Obter(pasta);
        Assert.True(parcial.LeituraIncompleta);
        Assert.NotNull(parcial[Camada.Lotes]);
        Assert.Contains("Inventário indisponível para Pesquisa ciclistas.geojson.", parcial.Avisos);
        Assert.DoesNotContain(total, parcial.Mobilidade.Totais.Keys);

        File.WriteAllText(arquivo, """
            {"features":[
                {"geometry":{"type":"Point","coordinates":[-41.1,-20.3]},"properties":{}},
                {"geometry":{"type":"Point","coordinates":[-41.1,-20.3]},"properties":{}}
            ]}
            """);
        var recuperada = cache.Obter(pasta);
        Assert.False(recuperada.LeituraIncompleta);
        Assert.Equal(2, recuperada.Mobilidade.Totais[total]);
        Assert.Single(recuperada.Mobilidade.FeicoesDoVisor());
    }

    [Fact]
    public void cabecalho_csv_invalido_preserva_a_geometria_e_os_rotulos_da_calcada()
    {
        var dir = Directory.CreateDirectory(Path.Combine(pasta, "SQLink PMU")).FullName;
        File.WriteAllText(Path.Combine(dir, "Calcadas.csv"), "ID;\"NOME DA VIA");
        File.WriteAllText(Path.Combine(dir, "dpgis_calcadas_vni.geojson"), """
            {"crs":"EPSG:31984","features":[{
                "geometry":{"type":"LineString","coordinates":[[300070,7750091],[300160,7750091]]},
                "properties":{"nm_via":"Rua A","pav_calcad":2}
            }]}
            """);
        var parcial = cache.Obter(pasta);
        Assert.True(parcial.LeituraIncompleta);
        Assert.NotNull(parcial[Camada.Lotes]);
        Assert.Contains("Leitura incompleta de SQLink PMU/Calcadas.csv.", parcial.Avisos);
        var calcada = Assert.Single(parcial.Mobilidade.RegistrosDoLogradouro("Rua A"));
        Assert.Equal("2", calcada.Atributos["Pavimentação da calçada"]);
    }

    [Fact]
    public void aviso_persistente_do_sqlink_nao_invalida_a_selecao_mas_dados_diferentes_invalidam()
    {
        var dir = Directory.CreateDirectory(Path.Combine(pasta, "SQLink PMU")).FullName;
        File.WriteAllText(Path.Combine(dir, "Pesquisa ciclistas.geojson"), "{");
        var csv = Path.Combine(dir, "Calcadas.csv");
        File.WriteAllText(csv, "ID;NOME DA VIA\n1;RUA A\n");
        var primeira = cache.Obter(pasta);
        Assert.True(primeira.LeituraIncompleta);
        // A janela do relatório reconfere a base por identidade antes de usar os índices do visor.
        Assert.Same(primeira, cache.Obter(pasta));

        var data = File.GetLastWriteTimeUtc(csv);
        File.WriteAllText(csv, "ID;NOME DA VIA\n2;RUA A\n");
        File.SetLastWriteTimeUtc(csv, data);
        var atual = cache.Obter(pasta);
        Assert.NotSame(primeira, atual);
        Assert.Equal("2", Assert.Single(atual.Mobilidade.Detalhes("RUA A")).Id);
        Assert.Same(atual, cache.Obter(pasta));
    }

    [Fact]
    public void com_um_aviso_persistente_a_recuperacao_de_outra_camada_troca_a_base()
    {
        var dir = Directory.CreateDirectory(Path.Combine(pasta, "SQLink PMU")).FullName;
        File.WriteAllText(Path.Combine(dir, "Pesquisa ciclistas.geojson"), "{");
        BaseQgis semRua;
        using (File.Open(Path.Combine(pasta, "shapes", "Logradouro.shp"), FileMode.Open, FileAccess.Read, FileShare.None))
            semRua = cache.Obter(pasta);
        var comRua = cache.Obter(pasta);
        Assert.NotSame(semRua, comRua);
        Assert.NotNull(comRua[Camada.Logradouros]);
        Assert.Same(comRua, cache.Obter(pasta));
    }

    [Fact]
    public void invalidar_durante_carga_nao_reinstala_a_versao_descartada()
    {
        var convocada = cache.Obter(pasta, new Progresso(t =>
        {
            if (t.StartsWith("Lendo as fontes")) cache.Invalidar();
        }));
        Assert.NotSame(convocada, cache.Obter(pasta));
    }

    [Fact]
    public void atualizacao_continua_nao_publica_base_mista_e_uma_nova_tentativa_funciona()
    {
        var dbf = Path.Combine(pasta, "shapes", "Lotes.dbf");
        Assert.Throws<IOException>(() => cache.Obter(pasta, new Progresso(t =>
        {
            if (t.StartsWith("Lendo as fontes")) File.SetLastWriteTimeUtc(dbf, File.GetLastWriteTimeUtc(dbf).AddMinutes(1));
        })));
        var estavel = cache.Obter(pasta);
        Assert.Same(estavel, cache.Obter(pasta));
    }

    [Fact]
    public void mudanca_durante_a_carga_descarta_a_versao_mista_e_repete_com_as_fontes_novas()
    {
        var leituras = 0;
        var resultado = cache.Obter(pasta, new Progresso(t =>
        {
            if (t.StartsWith("Lendo as fontes") && ++leituras == 1) BaseFicticia.IncluirFaixaDer(pasta);
        }));
        Assert.Equal(2, leituras);
        Assert.NotNull(resultado[Camada.FaixaDominioDer]);
        Assert.Same(resultado, cache.Obter(pasta));
    }
}
