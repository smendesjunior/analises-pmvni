using System.Text.Json;
using Xunit;

namespace Pmvni.Imoveis.Testes;

/// <summary>Visualizador QGIS (2026-11-28): UTM ↔ graus, o JSON das camadas para a página, a ficha do lote e os endereços do Google Maps,
/// com a base fictícia.</summary>
public class VisorTestes : IDisposable
{
    readonly string pasta = BaseFicticia.Criar();
    readonly BaseQgis b;

    public VisorTestes() => b = BaseQgis.Carregar(pasta);

    [Fact]
    public async Task Camadas_sao_compartilhadas_e_a_troca_de_base_interrompe_a_geracao_anterior()
    {
        var comecou = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var contagem = 0;
        var outra = BaseQgis.Carregar(pasta);
        var preparo = new PreparacaoVisor((baseAtual, ct) =>
        {
            Interlocked.Increment(ref contagem);
            if (ReferenceEquals(b, baseAtual))
            {
                comecou.SetResult();
                if (!SpinWait.SpinUntil(() => ct.IsCancellationRequested, TimeSpan.FromSeconds(5)))
                    throw new TimeoutException("A geração da base anterior continuou ativa.");
                ct.ThrowIfCancellationRequested();
            }
            return [42];
        });
        var primeira = preparo.Obter(b);
        await comecou.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Same(primeira, preparo.Obter(b));
        var segunda = preparo.Obter(outra);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => primeira);
        Assert.Equal(new byte[] { 42 }, await segunda);
        Assert.Same(segunda, preparo.Obter(outra));
        Assert.Equal(2, contagem);
        preparo.Invalidar();
        Assert.Null(preparo.Atual);
        Assert.Null(preparo.Base);
    }

    [Fact]
    public async Task Preparo_com_falha_pode_ser_refeito_e_os_dados_do_visor_permanecem_iguais()
    {
        var falhar = true;
        var preparo = new PreparacaoVisor((baseAtual, ct) => falhar
            ? throw new IOException("Falha simulada") : DadosVisor.Gerar(baseAtual, ct));
        await Assert.ThrowsAsync<IOException>(() => preparo.Obter(b));
        falhar = false;
        Assert.Equal(DadosVisor.Gerar(b), await preparo.Obter(b));
        preparo.Invalidar();
        preparo.Invalidar();
    }

    [Fact]
    public void Rotulos_de_retangulos_respeitam_centro_orientacao_e_proporcao()
    {
        static (double, double)[] Ret(double x, int largura, int altura) =>
            [(x, 7750100), (x, 7750100 + altura), (x + largura, 7750100 + altura), (x + largura, 7750100), (x, 7750100)];
        BaseFicticia.Gravar(Path.Combine(pasta, "shapes", "Lotes.shp"), 5, ["InscImob"],
            (Ret(300100, 35, 20), [BaseFicticia.Lote3]), (Ret(300200, 35, 40), [BaseFicticia.Lote4]),
            (Ret(300300, 17, 40), [BaseFicticia.Lote5]), (Ret(300400, 20, 26), [BaseFicticia.Lote6]));
        using var doc = JsonDocument.Parse(DadosVisor.Gerar(BaseQgis.Carregar(pasta)));
        var lotes = doc.RootElement.GetProperty("camadas").EnumerateArray().Single(l => l.GetProperty("id").GetString() == "lotes").GetProperty("f");
        var dados = lotes.EnumerateArray().ToArray();
        Assert.Equal([0, 0, 90, 90], dados.Select(l => l.TryGetProperty("ai", out var angulo) ? angulo.GetInt32() : 0));
        Assert.Equal([35, 40, 40, 26], dados.Select(l => l.GetProperty("ti").GetInt32()));
        foreach (var lote in dados)
            for (var i = 0; i < 2; i++)
                Assert.Equal((lote.GetProperty("g")[0][i].GetInt32() + lote.GetProperty("g")[0][4 + i].GetInt32()) / 2,
                    lote.GetProperty("li")[i].GetInt32());
    }

    public void Dispose()
    {
        try { Directory.Delete(pasta, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    [Fact]
    public void perimetro_exige_nome_completo_e_unico_na_camada()
    {
        var feicoes = b[Camada.Loteamentos]!.Feicoes;
        Assert.Equal(0, DadosVisor.LocalizarLoteamento(feicoes, "EXEMPLO"));
        Assert.Equal(0, DadosVisor.LocalizarLoteamento(feicoes, "Loteamento Exemplo"));
        Assert.Null(DadosVisor.LocalizarLoteamento(feicoes, "Exem"));
        Assert.Null(DadosVisor.LocalizarLoteamento([feicoes[0], feicoes[0]], "Exemplo"));
    }

    [Fact]
    public async Task cena_usa_dados_do_kit_compativel_e_recupera_embutidos_se_o_arquivo_divergir()
    {
        var diretorio = Directory.CreateDirectory(Path.Combine(pasta, "Visor 3D")).FullName;
        var bytes = JsonSerializer.SerializeToUtf8Bytes(new { ox = 0, oy = 500, nx = 2, ny = 2, dx = 12, dy = 12,
            terrain = "ZABkAGQAZAA=", buildings = Array.Empty<object>() });
        var hash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes));
        await File.WriteAllTextAsync(Path.Combine(diretorio, "versao.json"), JsonSerializer.Serialize(new { versao = "5.4", schema = 1, sha256 = hash }));
        var arquivo = Path.Combine(diretorio, "municipio3d.json");
        await File.WriteAllBytesAsync(arquivo, bytes);
        Assert.Equal(bytes, await DadosVisor.Municipio3dAsync(pasta));
        await File.WriteAllTextAsync(arquivo, "[]");
        Assert.Equal(DadosVisor.Recurso("municipio3d.json"), await DadosVisor.Municipio3dAsync(pasta));
        var incompleto = "{}"u8.ToArray();
        var hashIncompleto = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(incompleto));
        await File.WriteAllTextAsync(Path.Combine(diretorio, "versao.json"), JsonSerializer.Serialize(new { versao = "5.4", schema = 1, sha256 = hashIncompleto }));
        await File.WriteAllBytesAsync(arquivo, incompleto);
        var recuperado = false;
        var modelo = await DadosVisor.Municipio3dAsync(pasta, () => recuperado = true);
        Assert.True(recuperado);
        Assert.Equal(DadosVisor.Recurso("municipio3d.json"), modelo);
    }

    [Theory]
    [InlineData("nx", "1")]
    [InlineData("ny", "1000000000")]
    [InlineData("dy", "0")]
    [InlineData("ox", "1e900")]
    [InlineData("terrain", "\"AA==\"")]
    [InlineData("terrain", "\"!!!!!!!!!!!!\"")]
    [InlineData("terrain", "\"AAAAAAAAAAA=\"")]
    [InlineData("landmarks", "{\"1\":{\"parts\":[{\"color\":\"#fff\",\"tri\":[1,2]}]}}")]
    [InlineData("buildings", "[[1,2,\"Cadastro\",[]]]")]
    [InlineData("roads", "[[true,\"Rua\",[[1,2],[3,null]]]]")]
    [InlineData("lotBuildings", "[[\"Lote\",1,2,null]]")]
    public void cena_recusa_modelo_externo_inconsistente(string campo, string valor)
    {
        var modelo = JsonSerializer.SerializeToNode(new { ox = 0, oy = 1, nx = 2, ny = 2, dx = 10, dy = 10,
            terrain = "ZABkAGQAZAA=", buildings = Array.Empty<object>() })!;
        modelo[campo] = System.Text.Json.Nodes.JsonNode.Parse(valor);
        Assert.False(ModeloMunicipal3d.Valido(JsonSerializer.SerializeToUtf8Bytes(modelo)));
    }

    [Theory]
    [InlineData(-20.3389, -41.1353)]   // Venda Nova do Imigrante
    [InlineData(-19.5, -39.0)]
    [InlineData(-21.2, -41.9)]
    public void utm_volta_aos_mesmos_graus(double lat, double lon)
    {
        var c = Utm.DeGraus(lat, lon);
        var (lat2, lon2) = Utm.ParaGraus(c.X, c.Y);
        Assert.Equal(lat, lat2, 7);
        Assert.Equal(lon, lon2, 7);
    }

    [Fact]
    public void lotes_e_edificacoes_levam_a_inscricao_mesmo_quando_e_a_do_lote()
    {
        using var doc = JsonDocument.Parse(DadosVisor.Gerar(b));
        var camadas = doc.RootElement.GetProperty("camadas").EnumerateArray().ToDictionary(c => c.GetProperty("id").GetString()!);
        var lotes = camadas["lotes"].GetProperty("f").EnumerateArray().ToList();
        var lote4 = lotes.First(f => f.GetProperty("r").GetString() == BaseFicticia.Lote4);
        Assert.Equal("01.02.003.0004.001", lote4.GetProperty("i").GetString());
        Assert.Equal(2, lote4.GetProperty("li").GetArrayLength());
        Assert.False(lote4.TryGetProperty("m", out _));
        // 2026-12-02: as edificações da base fictícia têm a inscrição do lote onde estão e, mesmo assim, ganham o rótulo "Edif. …"
        var inscricoesLotes = lotes.Where(f => f.TryGetProperty("i", out _)).Select(f => f.GetProperty("i").GetString()).ToHashSet();
        var rotuladas = camadas["edificacoes"].GetProperty("f").EnumerateArray().Where(f => f.TryGetProperty("i", out _)).ToList();
        Assert.NotEmpty(rotuladas);
        Assert.All(rotuladas, f => { Assert.Contains(f.GetProperty("i").GetString(), inscricoesLotes); Assert.Equal(2, f.GetProperty("li").GetArrayLength()); });
    }

    [Fact]
    public void json_traz_as_camadas_com_coordenadas_relativas_e_rotulos()
    {
        using var doc = JsonDocument.Parse(DadosVisor.Gerar(b));
        var raiz = doc.RootElement;
        Assert.Equal(2, raiz.GetProperty("origem").GetArrayLength());
        Assert.Equal(4, raiz.GetProperty("extensao").GetArrayLength());
        var camadas = raiz.GetProperty("camadas").EnumerateArray().ToDictionary(c => c.GetProperty("id").GetString()!);
        Assert.Contains("lotes", camadas.Keys);
        Assert.Contains("zoneamento", camadas.Keys);
        var lotes = camadas["lotes"].GetProperty("f").EnumerateArray().ToList();
        Assert.Contains(lotes, f => f.TryGetProperty("r", out var r) && r.GetString() == BaseFicticia.Lote4);
        // O lote 4 (30 × 40 m): o anel em decímetros, fechado, com coordenadas não negativas (relativas à origem).
        var anel = lotes.First(f => f.GetProperty("r").GetString() == BaseFicticia.Lote4).GetProperty("g")[0].EnumerateArray().Select(v => v.GetInt64()).ToList();
        Assert.All(anel, v => Assert.True(v >= 0));
        var xs = anel.Where((_, i) => i % 2 == 0).ToList();
        var ys = anel.Where((_, i) => i % 2 == 1).ToList();
        Assert.Equal(300, xs.Max() - xs.Min());
        Assert.Equal(400, ys.Max() - ys.Min());
        // Zonas com o ponto do rótulo; hidrografia com a largura da APP quando o atributo é plausível.
        Assert.All(camadas["zoneamento"].GetProperty("f").EnumerateArray(), f => Assert.Equal(2, f.GetProperty("l").GetArrayLength()));
    }

    [Fact]
    public void json_traz_a_faixa_da_br262_e_as_rodovias_como_o_mapa_do_relatorio()
    {
        using var doc = JsonDocument.Parse(DadosVisor.Gerar(b));
        var lista = doc.RootElement.GetProperty("camadas").EnumerateArray().Select(c => c.GetProperty("id").GetString()).ToList();
        Assert.Equal(lista.IndexOf("logradouros") - 1, lista.IndexOf("dnit"));   // logo antes das ruas
        var camadas = doc.RootElement.GetProperty("camadas").EnumerateArray().ToDictionary(c => c.GetProperty("id").GetString()!);
        // A referência do eixo é estimada. O visor não delimita faixa adicional.
        Assert.Equal([MapaLocalizacao.FaixaDominioBr262],
            camadas["dnit"].GetProperty("f").EnumerateArray().Select(f => f.GetProperty("w").GetDouble()).ToArray());
        var ruas = camadas["logradouros"].GetProperty("f").EnumerateArray().ToList();
        var br = ruas.Single(f => f.GetProperty("r").GetString() == "BR-262");
        Assert.Equal(1, br.GetProperty("t").GetInt32());
        Assert.Equal(2, ruas.Count(f => !f.TryGetProperty("t", out _)));
        // a avenida leva também a forma abreviada, que o mapa usa quando o nome inteiro não cabe no trecho
        Assert.Contains(ruas, f => f.TryGetProperty("a", out var a) && a.GetString()!.StartsWith("Av. "));
    }

    [Fact]
    public void ficha_do_lote_traz_cadastro_zona_app_e_coordenadas()
    {
        var registro = b.Cadastro.PorInscricao(BaseFicticia.Lote4).First();
        var indices = FichaVisor.IndicesDosLotes(b, registro);
        Assert.Single(indices);
        var ficha = FichaVisor.Montar(b, indices[0])!;
        Assert.True(ficha.NoCadastro);
        Assert.Equal(BaseFicticia.Lote4, ficha.Inscricao);
        Assert.Equal("01.02.003.0004.001", ficha.InscricaoFormatada);
        var linhas = ficha.Linhas.ToDictionary(l => l.Rotulo);
        Assert.Equal("alerta", linhas["APP"].Tom);
        Assert.Contains("FAIXA A CONFERIR", linhas["APP"].Valor);
        Assert.Contains("DNIT", linhas["BR-262"].Valor);
        Assert.Contains("Zona", linhas.Keys);
        Assert.Contains("Área do terreno", linhas.Keys);
        var (lat, lon) = Utm.ParaGraus(ficha.X, ficha.Y);
        Assert.Equal(lat, ficha.Lat, 9);
        Assert.Equal(lon, ficha.Lon, 9);
        Assert.Null(FichaVisor.Montar(b, -1));
        Assert.Null(FichaVisor.Montar(b, 99_999));
    }

    [Fact]
    public void lote_sem_cadastro_gera_relatorio_com_o_poligono_e_numero_escolhidos()
    {
        var lote = b.Vincular(BaseFicticia.Lote12).Lotes.Single();
        var posicao = b[Camada.Lotes]!.Feicoes.ToList().IndexOf(lote);
        var ficha = FichaVisor.Montar(b, posicao)!;
        Assert.False(ficha.NoCadastro);
        Assert.Same(lote, ficha.LoteSelecionado);
        var html = RelatorioHtml.GerarLoteSemCadastro(b, ficha, [], true);
        Assert.Contains("Relatório territorial do lote", html);
        Assert.Contains("Quadra Q7 · Lote 12", System.Net.WebUtility.HtmlDecode(html));
        Assert.Contains("data:image/svg+xml", html);
    }

    [Fact]
    public void usa_lote_que_contem_a_edificacao_sem_confundir_inscricao_ou_unir_dois_terrenos()
    {
        BaseFicticia.IncluirEdificacoesComInscricaoPropria(pasta);
        var baseLocal = BaseQgis.Carregar(pasta);
        var reg = baseLocal.Cadastro.PorInscricao(BaseFicticia.Sucessora).Single();
        var ficha = FichaVisor.MontarEdificacao(baseLocal, 0)!;
        var lote = baseLocal.Vincular(BaseFicticia.Lote4).Lotes.Single();
        Assert.Equal(reg.InscricaoMunicipal, ficha.Inscricao);
        Assert.Same(lote, ficha.LoteSelecionado);
        var a = baseLocal.AnalisarSelecionado(reg, ficha.LoteSelecionado!);
        Assert.Equal(VinculoMapa.PelaEdificacao, a.Vinculo);
        Assert.False(a.Conclusivo);
        Assert.Equal(1200, a.Lote!.Area);  // o terreno, não a projeção de 300 m²
        Assert.Equal("4", a.NumeroLoteDesenho);
        var relatorio = RelatorioHtml.Gerar(baseLocal, a, [], DateTimeOffset.Now);
        Assert.Contains("data:image/svg+xml", relatorio);
        Assert.DoesNotContain("SEM LOTE NO MAPA", relatorio);
        Assert.Null(FichaVisor.MontarEdificacao(baseLocal, 1)!.LoteSelecionado);
        Assert.Equal(VinculoMapa.SemLote, baseLocal.Vincular(baseLocal.Cadastro.PorInscricao(BaseFicticia.Baixada).Single()).Vinculo);
    }

    [Fact]
    public void ficha_marca_a_faixa_do_der()
    {
        BaseFicticia.IncluirFaixaDer(pasta);
        var baseDer = BaseQgis.Carregar(pasta);
        var i = FichaVisor.IndicesDosLotes(baseDer, baseDer.Cadastro.PorInscricao(BaseFicticia.Lote4).First())[0];
        var der = FichaVisor.Montar(baseDer, i)!.Linhas.Single(l => l.Rotulo == "Faixa DER");
        Assert.Equal("erro", der.Tom);
        Assert.Equal("Lote dentro da faixa de domínio do DER", der.Valor);
    }

    [Fact]
    public void google_maps_usa_ponto_com_ponto_decimal()
    {
        Assert.Equal("https://www.google.com/maps/search/?api=1&query=-20.338900,-41.135300", GoogleMaps.Ponto(-20.3389, -41.1353));
        var c = Utm.DeGraus(-20.3389, -41.1353);
        Assert.Equal(GoogleMaps.Ponto(-20.3389, -41.1353), GoogleMaps.PontoUtm(c.X, c.Y));
    }

    [Fact]
    public void pagina_do_visualizador_esta_embutida()
    {
        var html = System.Text.Encoding.UTF8.GetString(DadosVisor.Pagina());
        Assert.Contains("<title>Visualizador QGIS</title>", html);
        Assert.Contains("camadas.json", html);
    }
}
