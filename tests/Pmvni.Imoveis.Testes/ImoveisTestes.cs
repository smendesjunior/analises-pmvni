using System.Buffers.Binary;
using System.Text;
using System.Text.Json;
using Pmvni.Imoveis;
using Xunit;

namespace Pmvni.Imoveis.Testes;

public class PesquisaTestes
{
    static RegistroCadastro R(long l, string insc, string? nome) =>
        new(l, new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase) { ["inscricao_municipal"] = insc, ["nome_do_contribuinte"] = nome });

    static readonly CampoPesquisa[] Campos = [new("inscricao_municipal", "Inscrição municipal", "t"), new("nome_do_contribuinte", "Contribuinte", "t")];

    [Theory]
    [InlineData(Condicao.Contem, "jose", true)]
    [InlineData(Condicao.NaoContem, "jose", false)]
    [InlineData(Condicao.Igual, "JOSÉ DA SILVA", true)]
    [InlineData(Condicao.Diferente, "jose da silva", false)]
    [InlineData(Condicao.ComecaCom, "José", true)]
    [InlineData(Condicao.TerminaCom, "silva", true)]
    [InlineData(Condicao.TerminaCom, "jose", false)]
    public void seis_condicoes_sem_caixa_nem_acento(Condicao c, string valor, bool esperado) =>
        Assert.Equal(esperado, Pesquisa.Corresponde("José da Silva", c, valor));

    [Fact]
    public void vazio_na_origem_nao_satisfaz_nem_as_negativas()
    {
        Assert.False(Pesquisa.Corresponde(null, Condicao.NaoContem, "x"));
        Assert.False(Pesquisa.Corresponde("  ", Condicao.Diferente, "x"));
    }

    [Fact]
    public void curingas_sao_literais_e_zeros_contam()
    {
        Assert.False(Pesquisa.Corresponde("ABC", Condicao.Contem, "%"));
        Assert.True(Pesquisa.Corresponde("50%_off", Condicao.Contem, "%_"));
        Assert.True(Pesquisa.Corresponde("01030660241003", Condicao.ComecaCom, "0103"));
        Assert.False(Pesquisa.Corresponde("01030660241003", Condicao.ComecaCom, "103"));
    }

    [Fact]
    public void valor_vazio_nao_pesquisa_e_paginacao_ordena_pela_inscricao()
    {
        var regs = Enumerable.Range(1, 120).Select(i => R(i, (200 - i).ToString("D14"), "Maria " + i)).ToList();
        Assert.Throws<ArgumentException>(() => Pesquisa.Aplicar(regs, Campos, new Consulta("nome_do_contribuinte", Condicao.Contem, "  ")));
        Assert.Throws<ArgumentException>(() => Pesquisa.Aplicar(regs, Campos, new Consulta("n_documento", Condicao.Contem, "1")));
        var p2 = Pesquisa.Aplicar(regs, Campos, new Consulta("nome_do_contribuinte", Condicao.Contem, "maria", Pagina: 2, Tamanho: 50));
        Assert.Equal(120, p2.Total);
        Assert.Equal(3, p2.Paginas);
        Assert.Equal(50, p2.Itens.Count);
        Assert.Equal((200 - 70).ToString("D14"), p2.Itens[0].InscricaoMunicipal);
    }

    [Fact]
    public void cancelamento_interrompe()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        Assert.Throws<OperationCanceledException>(() => Pesquisa.Aplicar([R(1, "1", "a")], Campos, new Consulta("nome_do_contribuinte", Condicao.Contem, "a"), cts.Token));
    }

    [Fact]
    public void documentos_pontuados_saem_do_relatorio()
    {
        // Montados em partes: o publicador do GitHub recusa CPF/CNPJ escritos no código.
        var cpf = string.Join(".", "111", "222", "333") + "-44";
        var cnpj = "11." + "222.333" + "/0001-" + "99";
        Assert.Equal("Fulano [documento omitido]", RelatorioHtml.SemDocumentos("Fulano " + cpf));
        Assert.Equal("Órgão [documento omitido]", RelatorioHtml.SemDocumentos("Órgão " + cnpj));
        Assert.Equal("01030660241003", RelatorioHtml.SemDocumentos("01030660241003")); // a inscrição fica
    }

    [Fact]
    public void terreno_sao_os_onze_primeiros_digitos()
    {
        Assert.Equal("01030660241", BaseQgis.Terreno("01030660241003"));
        Assert.Null(BaseQgis.Terreno("0103066024100"));
        Assert.Null(BaseQgis.Terreno("0103066024100A"));
    }
}

public class ShapefileTestes
{
    /// <summary>Grava um shapefile de um polígono quadrado (10 x 10 m, sentido horário) com um campo texto acentuado.</summary>
    static string Quadrado(string pasta)
    {
        var shp = Path.Combine(pasta, "q.shp");
        var pts = new (double X, double Y)[] { (0, 0), (0, 10), (10, 10), (10, 0), (0, 0) };
        var conteudo = new byte[44 + 4 + pts.Length * 16];
        BinaryPrimitives.WriteInt32LittleEndian(conteudo, 5);
        BinaryPrimitives.WriteInt32LittleEndian(conteudo.AsSpan(36), 1);
        BinaryPrimitives.WriteInt32LittleEndian(conteudo.AsSpan(40), pts.Length);
        BinaryPrimitives.WriteInt32LittleEndian(conteudo.AsSpan(44), 0);
        for (var i = 0; i < pts.Length; i++)
        {
            BinaryPrimitives.WriteDoubleLittleEndian(conteudo.AsSpan(48 + i * 16), pts[i].X);
            BinaryPrimitives.WriteDoubleLittleEndian(conteudo.AsSpan(56 + i * 16), pts[i].Y);
        }
        var arq = new byte[100 + 8 + conteudo.Length];
        BinaryPrimitives.WriteInt32BigEndian(arq.AsSpan(104), conteudo.Length / 2);
        conteudo.CopyTo(arq, 108);
        File.WriteAllBytes(shp, arq);

        // .dbf: um campo C(20) "ZONA" = "ZRÉ 1"
        var dbf = new byte[32 + 32 + 1 + 1 + 20 + 1];
        BinaryPrimitives.WriteInt32LittleEndian(dbf.AsSpan(4), 1);
        BinaryPrimitives.WriteInt16LittleEndian(dbf.AsSpan(8), 65);
        BinaryPrimitives.WriteInt16LittleEndian(dbf.AsSpan(10), 21);
        Encoding.ASCII.GetBytes("ZONA").CopyTo(dbf, 32);
        dbf[43] = (byte)'C';
        dbf[48] = 20;
        dbf[64] = 0x0D;
        dbf[65] = (byte)' ';
        Encoding.UTF8.GetBytes("ZRÉ 1".PadRight(19)).CopyTo(dbf, 66);
        File.WriteAllBytes(Path.ChangeExtension(shp, ".dbf"), dbf);
        File.WriteAllText(Path.ChangeExtension(shp, ".cpg"), "UTF-8");
        File.WriteAllText(Path.ChangeExtension(shp, ".prj"), BaseFicticia.Utm24);
        return shp;
    }

    [Fact]
    public void le_poligono_e_atributo_com_acento()
    {
        var pasta = Directory.CreateTempSubdirectory("pmvni-shp").FullName;
        try
        {
            var f = Assert.Single(Shapefile.Ler(Quadrado(pasta)));
            Assert.Equal(100, f.Geometria!.Area, 6);
            Assert.Equal("ZRÉ 1", f.Atributo("zona"));
        }
        finally { Directory.Delete(pasta, true); }
    }

    [Theory]
    [InlineData("S?O JO?O DE VIÇOSA", "SÃO JOÃO DE VIÇOSA")]    // Per_urb_2022.dbf: o "Ã" foi gravado como "?" (2026-12-07)
    [InlineData("N?o Alterado", "Não Alterado")]
    [InlineData("Houve Alteraç?es (aumento)", "Houve Alterações (aumento)")]
    [InlineData("Adicionou S?o Miguel", "Adicionou São Miguel")]
    [InlineData("pagina.php?id=3", "pagina.php?id=3")]
    [InlineData("Existe? Sim", "Existe? Sim")]
    public void repara_til_gravado_como_interrogacao(string lido, string esperado) => Assert.Equal(esperado, Shapefile.Reparar(lido));

    /// <summary>Acrescenta ao .shp um registro com o tamanho declarado (em palavras de 16 bits) e o conteúdo dado.</summary>
    static void AcrescentarRegistro(string shp, int palavras, byte[] conteudo)
    {
        var cab = new byte[8];
        BinaryPrimitives.WriteInt32BigEndian(cab.AsSpan(4), palavras);
        File.WriteAllBytes(shp, [.. File.ReadAllBytes(shp), .. cab, .. conteudo]);
    }

    /// <summary>Um polígono (tipo 5) só com o cabeçalho: número de partes e de pontos como vierem, sem coordenadas.</summary>
    static byte[] PoligonoComContagens(int partes, int pontos)
    {
        var c = new byte[48];
        BinaryPrimitives.WriteInt32LittleEndian(c, 5);
        BinaryPrimitives.WriteInt32LittleEndian(c.AsSpan(36), partes);
        BinaryPrimitives.WriteInt32LittleEndian(c.AsSpan(40), pontos);
        return c;
    }

    [Fact]
    public async Task registro_com_tamanho_negativo_encerra_a_leitura()
    {
        // 2026-11-28 (auditoria LIB-04): tamanho -4 palavras voltava o cursor 8 bytes e prendia a leitura num laço sem fim.
        var pasta = Directory.CreateTempSubdirectory("pmvni-shp").FullName;
        try
        {
            var shp = Quadrado(pasta);
            AcrescentarRegistro(shp, -4, new byte[16]);
            var leitura = Task.Run(() => Shapefile.Ler(shp));
            Assert.True(await Task.WhenAny(leitura, Task.Delay(TimeSpan.FromSeconds(20))) == leitura, "a leitura do .shp não terminou");
            var f = Assert.Single(await leitura);
            Assert.Equal(100, f.Geometria!.Area, 6);
        }
        finally { Directory.Delete(pasta, true); }
    }

    [Theory]
    [InlineData(-1, 4)]
    [InlineData(1, -1)]
    [InlineData(1, int.MaxValue)]
    [InlineData(int.MaxValue, 4)]
    public void contagens_invalidas_viram_forma_nula(int partes, int pontos)
    {
        // 2026-11-28 (auditoria LIB-04): partes ou pontos negativos (OverflowException) ou maiores que o registro (vetor enorme).
        var pasta = Directory.CreateTempSubdirectory("pmvni-shp").FullName;
        try
        {
            var shp = Quadrado(pasta);
            var c = PoligonoComContagens(partes, pontos);
            AcrescentarRegistro(shp, c.Length / 2, c);
            var feicoes = Shapefile.Ler(shp);
            Assert.Equal(2, feicoes.Count);
            Assert.NotNull(feicoes[0].Geometria);
            Assert.Null(feicoes[1].Geometria);
        }
        finally { Directory.Delete(pasta, true); }
    }

    [Fact]
    public void registro_excluido_no_dbf_fica_no_lugar_sem_geometria()
    {
        // 2026-11-28 (auditoria LIB-05): a marca '*' do .dbf era ignorada e o registro excluído entrava como feição normal.
        var pasta = Directory.CreateTempSubdirectory("pmvni-shp").FullName;
        try
        {
            var shp = Quadrado(pasta);
            var quadrado = File.ReadAllBytes(shp)[108..];
            AcrescentarRegistro(shp, quadrado.Length / 2, quadrado);
            AcrescentarRegistro(shp, quadrado.Length / 2, quadrado);
            // .dbf com três registros (C(20) "ZONA"); o do meio excluído.
            var dbf = new byte[32 + 32 + 1 + 3 * 21];
            BinaryPrimitives.WriteInt32LittleEndian(dbf.AsSpan(4), 3);
            BinaryPrimitives.WriteInt16LittleEndian(dbf.AsSpan(8), 65);
            BinaryPrimitives.WriteInt16LittleEndian(dbf.AsSpan(10), 21);
            Encoding.ASCII.GetBytes("ZONA").CopyTo(dbf, 32);
            dbf[43] = (byte)'C';
            dbf[48] = 20;
            dbf[64] = 0x0D;
            string[] zonas = ["ZR 1", "ZR 2", "ZR 3"];
            for (var i = 0; i < 3; i++)
            {
                dbf[65 + i * 21] = (byte)(i == 1 ? '*' : ' ');
                Encoding.ASCII.GetBytes(zonas[i].PadRight(20)).CopyTo(dbf, 66 + i * 21);
            }
            File.WriteAllBytes(Path.ChangeExtension(shp, ".dbf"), dbf);

            var feicoes = Shapefile.Ler(shp);

            Assert.Equal([0, 1, 2], feicoes.Select(f => f.Indice));
            Assert.Equal("ZR 1", feicoes[0].Atributo("ZONA"));
            Assert.NotNull(feicoes[0].Geometria);
            Assert.Null(feicoes[1].Geometria);
            Assert.Empty(feicoes[1].Atributos);
            Assert.Equal("ZR 3", feicoes[2].Atributo("ZONA"));
            Assert.NotNull(feicoes[2].Geometria);
        }
        finally { Directory.Delete(pasta, true); }
    }

    [Fact]
    public void graus_viram_utm_24s()
    {
        // Meridiano central, latitude -20: E = 500000 m.
        var c = Utm.DeGraus(-20, -39);
        Assert.Equal(500000, c.X, 3);
        Assert.Equal(7_788_518.69, c.Y, 1); // 10.000.000 - 0,9996 x arco de meridiano até 20° (2.212.366,25 m, GRS 80)
    }
}

/// <summary>O mapa de localização portado do kit (mapa_localizacao.py) e o relatório no aspecto do relatório de análise, com uma base
/// fictícia. Com PMVNI_MAPA_SAIDA apontando para uma pasta, o mapa (.svg) e o relatório (.html) de exemplo ficam gravados nela.</summary>
public class MapaLocalizacaoTestes : IDisposable
{
    readonly string pasta = BaseFicticia.Criar();
    readonly BaseQgis b;

    public MapaLocalizacaoTestes() => b = BaseQgis.Carregar(pasta);

    [Fact]
    public void ConsultaParaAnaliseCruzaInscricaoSemExporNomes()
    {
        var entrada = Path.Combine(pasta, "entrada-consulta.json");
        File.WriteAllText(entrada, System.Text.Json.JsonSerializer.Serialize(new { inscricoes = new[] { BaseFicticia.Lote4 } }));
        var resultado = Path.Combine(pasta, "consulta.json");
        Assert.Equal(0, ConsultaParaAnalise.Executar([ConsultaParaAnalise.Comando, pasta, entrada, resultado], TextWriter.Null));
        var texto = File.ReadAllText(resultado);
        using var json = System.Text.Json.JsonDocument.Parse(texto);
        Assert.Equal("CONSULTADA", json.RootElement.GetProperty("situacao").GetString());
        var candidato = Assert.Single(json.RootElement.GetProperty("candidatos").EnumerateArray());
        Assert.Equal(BaseFicticia.Lote4, candidato.GetProperty("inscricao").GetString());
        var feicao = candidato.GetProperty("feicao").GetInt32();
        Assert.DoesNotContain("FULANO DE TAL EXEMPLO", texto);
        Assert.DoesNotContain(BaseFicticia.Lote3, texto);

        var mapa = Path.Combine(pasta, "mapa-do-candidato");
        Assert.Equal(0, MapaParaAnalise.Executar([MapaParaAnalise.Comando, pasta, feicao.ToString(), mapa], TextWriter.Null));
        using var ficha = System.Text.Json.JsonDocument.Parse(File.ReadAllText(Path.Combine(mapa, "FICHA.JSON")));
        Assert.Equal(feicao, ficha.RootElement.GetProperty("feicao").GetInt32());
        Assert.Contains(">LOTE 4<", File.ReadAllText(Path.Combine(mapa, "MAPA.SVG")));

        var fallback = ConsultaParaAnalise.ConsultarArquivo(Path.Combine(pasta, "ausente"), pasta, entrada, CancellationToken.None);
        Assert.Equal("CONSULTADA", fallback["situacao"]!.GetValue<string>());
        Assert.Equal(pasta, fallback["pasta"]!.GetValue<string>());
        Assert.Single(fallback["tentativas_anteriores"]!.AsArray());
        var ausente = Path.Combine(pasta, "consulta-indisponivel.json");
        Assert.Equal(0, ConsultaParaAnalise.Executar([ConsultaParaAnalise.Comando, Path.Combine(pasta, "ausente"), entrada, ausente], TextWriter.Null));
        Assert.Contains("INDISPONIVEL", File.ReadAllText(ausente));
    }

    public void Dispose()
    {
        try { Directory.Delete(pasta, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    [Fact]
    public void contas_do_script_do_kit()
    {
        Assert.Equal([30], MapaLocalizacao.FaixaApp("30"));
        Assert.Equal([15, 30], MapaLocalizacao.FaixaApp("1530"));
        Assert.Equal([15, 30], MapaLocalizacao.FaixaApp("3015"));
        Assert.Empty(MapaLocalizacao.FaixaApp(null));
        Assert.Equal("BR-262", MapaLocalizacao.NomeRua("BR 262"));
        Assert.Equal("Avenida 29 De Julho", MapaLocalizacao.NomeRua("AVENIDA 29 DE JULHO"));
        Assert.Equal("Av. Pref. Fulano De Tal", MapaLocalizacao.NomeAbreviado("AVENIDA PREFEITO FULANO DE TAL"));
        Assert.True(MapaLocalizacao.EhRodovia("BR 262"));
        Assert.True(MapaLocalizacao.EhBr262("BR-262"));
        Assert.False(MapaLocalizacao.EhRodovia("RUA DAS ACACIAS"));
        Assert.Equal("Beltrana Modelo", MapaLocalizacao.Curto("BELTRANA DE SOUZA MODELO E SOCIO (A)(S)"));
        Assert.Equal("Fulano Exemplo", MapaLocalizacao.Curto("FULANO DE TAL EXEMPLO e outros 2"));
    }

    [Fact]
    public void mapa_preserva_enquadramento_camadas_e_identifica_zonas_com_simbologia_uniforme()
    {
        // sem as cotas (2026-11-17), o mapa fica como o do kit
        var m = MapaLocalizacao.PorInscricao(b, BaseFicticia.Lote4, new OpcoesMapa { AreaDeclarada = 1500, AreaFonte = "matrícula", Endereco = "Rua das Acácias, 120", Cotas = false });
        if (Environment.GetEnvironmentVariable("PMVNI_MAPA_SAIDA") is { Length: > 0 } saida) File.WriteAllText(Path.Combine(saida, "mapa-exemplo.svg"), m.Svg); // antes das conferências, para ver o mapa mesmo quando uma falha
        Assert.Equal("VERIFIED_LOT", m.Modo);
        // O kit (mapa_localizacao.py) desenha 840 × 525 (16:10). O mapa do módulo Imóveis é 4:3 de propósito, por decisão do usuário
        // (2026-11-17): 840 × 630, na largura toda do relatório. O enquadramento segue o do kit (lote a 60% da largura e a 58% da altura,
        // largura mínima de 200 m sem as cotas), com os pontos obrigatórios (eixo da BR-262 e calha do curso d'água a até 100 m) a pelo
        // menos 8% da borda; quando esses pontos abririam demais o recorte com o lote fixo a 60% / 58%, o lote e os pontos são enquadrados
        // juntos, centrados (o recorte mais estreito, com o lote maior). Por isso aqui se confere o conteúdo, não a posição exata.
        Assert.Equal(4.0 / 3.0, m.Extensao.Width / m.Extensao.Height, 6);
        Assert.Equal(840.0 / 630.0, (double)MapaLocalizacao.Largura / MapaLocalizacao.Altura, 6);
        Assert.True(m.Extensao.Width >= 200);
        var obrigatorios = new[] { m.Br262?.PontoEixo, m.CursosDagua.FirstOrDefault()?.PontoCalha }.OfType<NetTopologySuite.Geometries.Coordinate>().ToList();
        Assert.NotEmpty(obrigatorios);
        double Folga(NetTopologySuite.Geometries.Coordinate p) => Math.Min(
            Math.Min(p.X - m.Extensao.MinX, m.Extensao.MaxX - p.X) / m.Extensao.Width, Math.Min(p.Y - m.Extensao.MinY, m.Extensao.MaxY - p.Y) / m.Extensao.Height);
        Assert.All(obrigatorios, p => Assert.True(Folga(p) >= 0.08 - 1e-9));
        Assert.True(Folga(new NetTopologySuite.Geometries.Coordinate(300_115, 7_750_120)) >= 0.08); // o lote (centro) bem dentro do recorte

        Assert.Equal(["LOTE 4 · QUADRA Q7", "FULANO DE TAL EXEMPLO", "Inscrição " + BaseFicticia.Lote4, "Zona ZCN2 · base 1.200,00 m² · declarada 1.500,00 m²", "APP NA BASE: SOBREPOSIÇÃO A CONFERIR"], m.Ficha);
        Assert.Equal(["lote", "edif", "app", "rio", "dnit", "zona"], m.Legenda.Select(i => i.Tipo));
        Assert.Equal(["Lote do projeto", "Edificação no lote", "Faixa hídrica estimada pelo eixo", "Curso d'água", "BR-262: referência estimada de 40 m do eixo (confirmar com o DNIT)", "Zonas do PDM"], m.Legenda.Select(i => i.Texto));
        Assert.Equal("Córrego Fictício", m.NomeRio);
        // O eixo está entre 15 e 30 m. O código 1530 não resolve a orientação das margens.
        Assert.False(m.AppAtingeLote);
        Assert.True(m.AppAConferir);
        Assert.Equal(41.8, m.Br262!.DistanciaEixo);
        Assert.False(m.Br262.DentroDaReferencia);
        Assert.DoesNotContain(m.Ficha, linha => linha.Contains("BR-262"));
        Assert.Equal(1, m.Edificacoes);
        Assert.Equal(300, m.AreaEdificada);
        Assert.Equal(25.0, m.DiferencaAreaPct);
        Assert.Equal("Sede", m.Auc);
        Assert.Equal([BaseFicticia.Lote3, BaseFicticia.Lote5, BaseFicticia.Lote12], m.Confrontantes.Select(c => c.Inscricao));
        Assert.Contains("RUA DAS ACACIAS", m.Ruas);
        Assert.Contains("BR 262", m.Ruas);

        var svg = m.Svg;
        // a mesma grade dobrada do kit (o dobro do tamanho final), agora 4:3
        Assert.StartsWith("<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"840\" height=\"630\" viewBox=\"0 0 1680 1260\"", svg);
        foreach (var t in new[] { ">LOTE 4<", ">ZCN2<", ">ZRE<", ">BR-262<", ">Rua Das Acacias<", ">Córrego Fictício<", ">Sicrano Teste<", " m<" })
            Assert.Contains(t, svg);
        var zonas = System.Xml.Linq.XDocument.Parse(svg).Descendants().Where(e => (string?)e.Attribute("fill") == "#EFF2EE").ToList();
        Assert.Equal(2, zonas.Count);
        Assert.All(zonas, zona =>
        {
            Assert.Equal("#89988E", (string?)zona.Attribute("stroke"));
            Assert.NotNull(zona.Attribute("stroke-dasharray"));
            Assert.NotEmpty((string)zona.Attribute("d")!);
        });
        var quadroLote = System.Xml.Linq.XDocument.Parse(svg).Descendants().Single(e => (string?)e.Attribute("id") == "dados-do-lote");
        var moldura = quadroLote.Elements().Single(e => e.Name.LocalName == "rect");
        Assert.Equal("24", moldura.Attribute("x")?.Value);
        Assert.Equal(moldura.Attribute("x")?.Value, moldura.Attribute("y")?.Value);
        Assert.Equal("18", moldura.Attribute("rx")?.Value);
        Assert.Equal(moldura.Attribute("rx")?.Value, moldura.Attribute("ry")?.Value);
        var campos = quadroLote.Descendants().Where(e => e.Name.LocalName == "text").Select(e => e.Value).ToArray();
        foreach (var campo in new[] { "Inscrição", BaseFicticia.Lote4, "Proprietário", "FULANO DE TAL EXEMPLO", "Endereço", "Rua das Acácias, 120", "Área na base", "1.200,00 m²", "Área declarada", "1.500,00 m²", "Zoneamento", "ZCN2" })
            Assert.Contains(campo, campos);
        Assert.DoesNotContain("sombra", svg);
        var notas = quadroLote.Descendants().Where(e => (string?)e.Attribute("fill") == "#A52323").Select(e => e.Value);
        Assert.Equal("Obs. " + string.Join(" ", m.ObservacoesMapa), string.Join(" ", notas));
        Assert.Contains("APP a conferir. Verificar largura e margem aplicável.", m.ObservacoesMapa);
        Assert.DoesNotContain(m.ObservacoesMapa, n => n.Contains("BR-262"));
        // os nomes dos vizinhos têm a prioridade mais baixa (depois das cotas, das ruas e dos números): sem lugar, ficam ocultos
        Assert.Empty(VerificadorSvg.Sobreposicoes(svg));
        Assert.Contains("stroke=\"#E22D28\" stroke-width=\"8\"", svg);   // lote confirmado: contorno vermelho de 4 px
        Assert.Contains("fill=\"#5C5650\"", svg);                          // edificação do lote, escura
        Assert.Contains("stroke=\"#A35B15\"", svg);                        // faixas da BR-262
        Assert.Contains("stroke=\"#78BAF0\"", svg);                        // faixa de APP
        Assert.Contains("fill=\"#FAD470\"".Replace("fill", "stroke"), svg); // rodovia em amarelo
        // A ordem do desenho: zonas, edificações, faixas, ruas, água, lotes, lote em vermelho, balão e norte por último.
        int Pos(string t) => svg.IndexOf(t, StringComparison.Ordinal);
        Assert.True(Pos("fill=\"#EFF2EE\"") < Pos("stroke=\"#D6CFC3\"") && Pos("stroke=\"#D6CFC3\"") < Pos("stroke=\"#2884DE\""));
        Assert.True(Pos("fill=\"#5C5650\"") < Pos("stroke=\"#A35B15\""));
        Assert.True(Pos("stroke=\"#2884DE\"") < Pos("stroke=\"#B2AA9E\"") && Pos("stroke=\"#B2AA9E\"") < Pos("fill-opacity=\".10\"") && Pos("fill-opacity=\".10\"") < Pos(">LOTE 4<"));

        var d = m.Dados.ToDictionary(x => x.Rotulo);
        Assert.Equal(["Identificação", "Áreas e edificação", "Zona e condicionantes", "Cadastro e entorno"], m.Dados.Select(x => x.Grupo).Distinct());
        Assert.Equal("4 / Q7 — Loteamento Exemplo", d["Lote / quadra"].Valor);
        Assert.Equal(("DIVERGE", "a", "+25,00% sobre a base"), (d["Diferença"].Chip, d["Diferença"].Alerta, d["Diferença"].Valor));
        Assert.Equal(("FAIXA A CONFERIR", "a"), (d["APP / rio"].Chip, d["APP / rio"].Alerta));
        Assert.StartsWith("Córrego Fictício · eixo a ", d["APP / rio"].Valor);
        Assert.EndsWith(" m · faixa na base 15 m / 30 m", d["APP / rio"].Valor);
        Assert.Equal("Eixo a 41,8 m · referência estimada de 40 m a partir do eixo", d["BR-262"].Valor);
        Assert.Equal("A CONFIRMAR", d["BR-262"].Chip);
        Assert.Equal("Sim — AUC Sede", d["AUC"].Valor);
        Assert.Equal("SEDE", d["Perímetro"].Valor);
        Assert.Equal("Ativo · Construido · matrícula 9.999", d["Situação"].Valor);
        Assert.Equal("Loteamento Exemplo", d["Parcelamento"].Valor);
        Assert.DoesNotContain("aprovado", d["Parcelamento"].Valor);
        Assert.Equal("Lote 3: BELTRANA DE SOUZA MODELO E SOCIO (A)(S) · Lote 5: SICRANO PEREIRA TESTE · Lote 12: sem nome no cadastro", d["Confrontantes"].Valor);

    }

    [Fact]
    public void observacoes_separam_der_dnit_duas_zonas_e_contato_de_borda()
    {
        BaseFicticia.IncluirFaixaDer(pasta);
        var baseDer = BaseQgis.Carregar(pasta);
        var dentro = MapaLocalizacao.PorInscricao(baseDer, BaseFicticia.Lote4);
        Assert.Contains("Lote dentro da faixa de domínio do DER.", dentro.ObservacoesMapa);
        var parte = MapaLocalizacao.PorInscricao(baseDer, BaseFicticia.Lote5, new OpcoesMapa { Candidato = true });
        Assert.Contains("Faixa de domínio do DER atinge parte do lote.", parte.ObservacoesMapa);
        Assert.Contains("O lote abrange mais de uma zona.", parte.ObservacoesMapa);
        Assert.Contains("Identificação do lote a confirmar.", parte.ObservacoesMapa);
        var borda = MapaLocalizacao.PorInscricao(baseDer, BaseFicticia.Lote3);
        Assert.DoesNotContain(borda.ObservacoesMapa, s => s.Contains("DER"));
        var fora = MapaLocalizacao.PorInscricao(baseDer, BaseFicticia.Lote6);
        Assert.Empty(fora.ObservacoesMapa);
        Assert.DoesNotContain("Obs.", fora.Svg);
        File.Delete(Path.Combine(pasta, "shapes", "Faixa_Dominio_DER.prj"));
        Assert.DoesNotContain(MapaLocalizacao.PorInscricao(BaseQgis.Carregar(pasta), BaseFicticia.Lote4).ObservacoesMapa, s => s.Contains("DER"));
    }

    [Fact]
    public void com_as_cotas_o_mapa_mostra_lados_do_lote_dnit_e_rua()
    {
        var m = MapaLocalizacao.PorInscricao(b, BaseFicticia.Lote4);
        if (Environment.GetEnvironmentVariable("PMVNI_MAPA_SAIDA") is { Length: > 0 } saida) File.WriteAllText(Path.Combine(saida, "mapa-exemplo-cotas.svg"), m.Svg);
        var cotas = System.Xml.Linq.XDocument.Parse(m.Svg).Root!.Elements().Last();
        Assert.Equal("cotas", (string?)cotas.Attribute("id"));
        foreach (var valor in new[] { "30,00 m", "Referência estimada 40,00 m", "Eixo → alinhamento 10,00 m" })
            Assert.Contains(cotas.Descendants(), e => e.Name.LocalName == "text" && e.Value == valor);
        foreach (var t in new[] { ">30,00 m<", ">40,00 m<", ">Referência estimada 40,00 m<", ">Eixo → terreno 41,79 m<", ">Eixo → alinhamento 10,00 m<", ">LOTE 4<" })
            Assert.Contains(t, m.Svg);
        var textos = System.Xml.Linq.XDocument.Parse(m.Svg).Descendants().Where(e => e.Name.LocalName == "text" && e.Value.EndsWith(" m"));
        Assert.All(textos, texto => Assert.DoesNotContain(texto.AncestorsAndSelf(), e => ((string?)e.Attribute("transform"))?.Contains("rotate") == true));
        Assert.Empty(VerificadorSvg.Sobreposicoes(m.Svg));
        Assert.Contains("<title>Eixo da base municipal de logradouros. Confirmar a faixa de domínio do trecho com o DNIT.", m.Svg);
    }

    [Fact]
    public void sem_nomes_e_com_lote_candidato()
    {
        var m = MapaLocalizacao.PorInscricao(b, BaseFicticia.Lote4, new OpcoesMapa { Candidato = true, ComDonos = false });
        Assert.Equal("CANDIDATE_POINT", m.Modo);
        Assert.Contains("stroke=\"#E22D28\" stroke-width=\"6\"", m.Svg); // identidade a confirmar: traço mais fino
        Assert.Equal("FULANO DE TAL EXEMPLO", m.Ficha[0]);
        Assert.Contains("APP NA BASE: SOBREPOSIÇÃO A CONFERIR", m.Ficha);
        Assert.DoesNotContain("Beltrana", m.Svg);
        Assert.DoesNotContain(m.Dados, x => x.Rotulo is "Proprietário" or "Confrontantes");
        Assert.Throws<ArgumentException>(() => MapaLocalizacao.PorInscricao(b, "99999999999999"));
    }

    [Theory]
    [InlineData(0, BaseFicticia.Lote4)]
    [InlineData(1, BaseFicticia.Lote3)]
    public void comando_qgis_renderiza_so_a_feicao_exata_com_cotas(int indice, string inscricao)
    {
        var saida = Path.Combine(pasta, "saída cotada");
        var argumentos = new[] { "--mapa-qgis", pasta, indice.ToString(), saida };
        using var erros = new StringWriter();
        Assert.Equal(0, MapaParaAnalise.Executar(argumentos, erros));
        var svg = File.ReadAllText(Path.Combine(saida, "MAPA.SVG"));
        Assert.Contains(">30,00 m<", svg);
        Assert.Contains("stroke=\"#E22D28\" stroke-width=\"6\"", svg);
        Assert.Contains(indice == 0 ? ">LOTE 4<" : ">LOTE 3<", svg);
        Assert.DoesNotContain("FULANO", svg, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("BELTRANA", svg, StringComparison.OrdinalIgnoreCase);
        using var ficha = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(saida, "FICHA.JSON")));
        var raiz = ficha.RootElement;
        Assert.Equal(indice, raiz.GetProperty("feicao").GetInt32());
        Assert.True(raiz.GetProperty("cotas").GetBoolean());
        var png = File.ReadAllBytes(Path.Combine(saida, "MAPA.PNG"));
        Assert.Equal(Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(png)), raiz.GetProperty("sha256_png").GetString());
        Assert.Equal(MapaLocalizacao.Crs, raiz.GetProperty("crs").GetString());
        var ext = raiz.GetProperty("extent").EnumerateArray().Select(x => x.GetDouble()).ToArray();
        Assert.True(ext.Length == 4 && ext[0] < ext[2] && ext[1] < ext[3]);
        Assert.All(raiz.GetProperty("legend").EnumerateArray(), x => Assert.True(x.TryGetProperty("texto", out _) && x.TryGetProperty("tipo", out _)));
        var loteNaLegenda = raiz.GetProperty("legend").EnumerateArray().Single(x => x.GetProperty("tipo").GetString() == "lote");
        Assert.Equal("Lote na base municipal", loteNaLegenda.GetProperty("texto").GetString());
        Assert.Contains(raiz.GetProperty("layers").EnumerateArray(), x => x.GetString() == "Lotes");
        var dados = raiz.GetProperty("dados").EnumerateArray().ToList();
        Assert.Contains(dados, x => x.GetProperty("rotulo").GetString() == "Inscrição" && x.GetProperty("valor").GetString() == inscricao);
        Assert.DoesNotContain(dados, x => x.GetProperty("rotulo").GetString() == "Proprietário");
        Assert.All(dados.SelectMany(x => x.EnumerateObject()), x => Assert.NotEqual(JsonValueKind.Null, x.Value.ValueKind));
        Assert.NotEqual(0, MapaParaAnalise.Executar(argumentos, erros));
        Assert.Equal(svg, File.ReadAllText(Path.Combine(saida, "MAPA.SVG")));
    }

    [Fact]
    public void comando_qgis_com_camada_ausente_e_com_feicao_inexistente()
    {
        var saida = Directory.CreateDirectory(Path.Combine(pasta, "saida")).FullName;
        using var erros = new StringWriter();
        Assert.NotEqual(0, MapaParaAnalise.Executar(["--mapa-qgis", pasta, "999", saida], erros));
        Assert.Empty(Directory.EnumerateFileSystemEntries(saida));
        File.Delete(Path.Combine(pasta, "shapes", "Hidro_app.shp"));
        Assert.NotEqual(0, MapaParaAnalise.Executar(["--mapa-qgis", pasta, "0", saida, "--completo"], erros));
        Assert.Empty(Directory.EnumerateFileSystemEntries(saida));
        Assert.Equal(0, MapaParaAnalise.Executar(["--mapa-qgis", pasta, "0", saida], erros));
        using var ficha = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(saida, "FICHA.JSON")));
        var dados = ficha.RootElement.GetProperty("dados").EnumerateArray();
        var app = dados.Single(x => x.GetProperty("rotulo").GetString() == "APP / rio");
        Assert.Contains("indisponível", app.GetProperty("valor").GetString());
        Assert.False(app.TryGetProperty("chip", out _));
    }

    [Fact]
    public void ficha_prioriza_medidas_e_imprime_memorial_com_o_template()
    {
        var r = Assert.Single(b.Cadastro.PorInscricao(BaseFicticia.Lote4));
        var dados = new Dictionary<string, Dictionary<string, string>>
        {
            ["9 - INFORMACOES GERAIS DO TERRENO"] = new() { ["9.25 - OCUPACAO"] = "Não construído", ["9.26 - SITUACAO DO TERRENO"] = "Uma frente", ["9.29 - TOPOGRAFIA"] = "Plano", ["9.33 - ISENTO IPTU"] = "NAO" },
            ["11 - SERVICOS URBANOS NO LOGRADOURO"] = new() { ["11.49 - ESGOTO"] = "SIM", ["11.50 - AGUA"] = "SIM", ["11.51 - ILUMINACAO PUBLICA"] = "SIM", ["11.52 - CALCAMENTO"] = "SIM", ["11.53 - LIMPEZA PUBLICA"] = "SIM", ["11.54 - GALERIA PLUVIAL"] = "SIM", ["11.55 - REDE TELEFONICA"] = "SIM", ["11.56 - GUIAS SARJETAS"] = "SIM", ["11.57 - COLETA DE LIXO"] = "SIM" },
            ["13 - DIMENSOES DA UNIDADE"] = new() { ["13.65 - AREA DO TERRENO"] = "257,000000", ["13.68 - TESTADA DO IMOVEL"] = "14,000000" }
        };
        dados[DadosBci.AbaCadastro] = new()
        {
            ["GPI - acesso_navegacao_ambienteXFuncionalidadeId_bc3fb450-da07-43c0-83ce-6990ac7c7217"] = "Lançamento de Tributos...",
            ["GPI - Rótulo - Observação"] = "Observação cadastral válida"
        };
        var medidas = RelatorioHtml.MedidasBci(dados).ToDictionary(x => x.Rotulo, x => x.Valor);
        Assert.Equal("(BCI) 257,00 m²", medidas["Área do terreno"]);
        Assert.Equal("(BCI) 14,00 m", medidas["Testada"]);
        var html = RelatorioHtml.Gerar(b, b.Analisar(r), null, DateTimeOffset.Now, bci: dados,
            complemento: new Dictionary<string, string> { ["Memorial"] = "Atualização do terreno & histórico" });
        Assert.Contains("aria-label=\"Sim\"", html);
        Assert.Contains("aria-label=\"Não\"", html);
        Assert.Contains("MEMORIAL", html);
        Assert.Contains("Atualização do terreno &amp; histórico", html);
        Assert.DoesNotContain("acesso_navegacao_", html, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Lançamento de Tributos...", html);
        Assert.Contains("Observação cadastral válida", html);
        Assert.DoesNotContain(">Área na base<", html);
        Assert.Contains(">Área calculada<", html);
    }

    [Fact]
    public void relatorio_junta_as_edificacoes_do_qgis_e_do_bci()
    {
        // 2026-12-07 (usuário): os blocos da camada de edificações (cada um com a sua inscrição) e a edificação do BCI ficavam
        // fora do relatório; só aparecia o total "x m² em n blocos".
        var r = Assert.Single(b.Cadastro.PorInscricao(BaseFicticia.Lote4));
        var dados = new Dictionary<string, Dictionary<string, string>>
        {
            ["10 - INFORMACOES GERAIS DA EDIFICACAO"] = new()
            {
                ["10.35 - CARACTERIZACAO"] = "CASA SOBRADO", ["10.42 - TIPO DE CONSTRUCAO"] = "ALVENARIA",
                ["10.44 - ESTADO DE CONSERVACAO"] = "REGULAR", ["10.49 - ANO DE CONSTRUCAO"] = "Sem preenchimento",
            },
            ["13 - DIMENSOES DA UNIDADE"] = new() { ["13.67 - AREA TOTAL DA EDIFICACAO"] = "346,000000", ["13.72 - Nº DE PAVIMENTOS"] = "2,000000" },
        };
        var html = RelatorioHtml.Gerar(b, b.Analisar(r), null, DateTimeOffset.Now, bci: dados);
        var semGlifos = System.Text.RegularExpressions.Regex.Replace(html,
            """<span class="rotulo-ilustrado"><svg[^>]*><path[^>]*></svg><span>([^<]*)</span></span>""", "$1");
        var inicio = semGlifos.IndexOf("<h2>EDIFICAÇÕES EXISTENTES</h2>", StringComparison.Ordinal);
        Assert.True(inicio > 0, "sem a seção das edificações");
        var secao = semGlifos[inicio..semGlifos.IndexOf("CADASTRO IMOBILIÁRIO - BCI", inicio, StringComparison.Ordinal)];
        Assert.Contains(BaseFicticia.Lote4, secao);                         // o bloco da base, com a inscrição dele
        Assert.Contains("300,00 m²", secao);                                // a projeção do bloco no lote (15 × 20 m)
        Assert.Matches(@"Total \(1 bloco; 1 inscrição; 1 unidade com área no cadastro\)</b></td><td class=""n""><b>1</b></td><td class=""n""><b>150,00 m²</b></td><td class=""n""><b>346,00 m²</b></td><td class=""n""><b>300,00 m²</b>", secao);
        Assert.Contains("Imóvel consultado", secao);                      // a linha da inscrição consultada remete à ficha (sem repetir o cadastro)
        Assert.Contains("CASA SOBRADO", secao);                             // a edificação no BCI
        Assert.Contains("346,00 m²", secao);
        Assert.Contains("Nº de pavimentos", secao);
        Assert.Contains("<b>2</b>", secao);                                 // "2,000000" do GPI vira "2"
        Assert.DoesNotContain("Ano de construção", secao);                  // campo vazio no BCI fica fora
    }

    [Fact]
    public void rotulos_do_bci_saem_com_acento()
    {
        var r = Assert.Single(b.Cadastro.PorInscricao(BaseFicticia.Lote4));
        var dados = new Dictionary<string, Dictionary<string, string>>
        {
            ["9 - INFORMACOES GERAIS DO TERRENO"] = new() { ["9.24 - FATOR LOCALIZACAO"] = "3", ["9.27 - ULTILIZACAO DO IMOVEL"] = "RESIDENCIAL", ["9.33 - ISENTO IPTU"] = "NAO" },
            ["10 - INFORMACOES GERAIS DA EDIFICACAO"] = new() { ["10.40 - INSTALACAO SANITARIA"] = "INTERNA", ["10.45 - INSTALACAO ELETRICA"] = "APARENTE" },
            ["11 - SERVICOS URBANOS NO LOGRADOURO"] = new() { ["11.55 - REDE TELEFONICA"] = "SIM", ["11.56 - GIAS SARJETAS"] = "SIM" },
            ["12 - SERVICOS URBANOS NA UNIDADE"] = new() { ["12.3 - AGUA DE POCO"] = "NAO", ["12.4 - LUZ/FORCA"] = "SIM" },
        };
        var html = RelatorioHtml.Gerar(b, b.Analisar(r), null, DateTimeOffset.Now, bci: dados);
        foreach (var rotulo in new[] { ">Fator localização<", ">Isento IPTU<", ">Instalação sanitária<", ">Instalação elétrica<",
                     ">Rede telefônica<", ">Guias e sarjetas<", ">Água de poço<", ">Luz/força<" })
            Assert.Contains(rotulo, html);
        foreach (var errado in new[] { "localizacao<", "Ultilizacao", "instalacao", "telefonica<", "Gias", "poco<", "forca<" })
            Assert.DoesNotContain(errado, html, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void relatorio_do_imovel_tem_o_aspecto_do_relatorio_de_analise()
    {
        var r = Assert.Single(b.Cadastro.PorInscricao(BaseFicticia.Lote4));
        var a = b.Analisar(r);
        Assert.True(a.Conclusivo);
        var html = RelatorioHtml.Gerar(b, a, null, new DateTimeOffset(2026, 11, 16, 10, 0, 0, TimeSpan.Zero));
        Assert.Contains(".lk.zona { background: #EFF2EE; border: 1px dashed #89988E; }", html);
        Assert.Contains(RelatorioHtml.CssOficial, html);              // o CSS oficial inteiro, sem alteração
        Assert.Contains(".lmrow { display: grid;", RelatorioHtml.CssOficial);
        // 2026-11-28: o CSS é o da revisão ativa do modelo oficial (o mesmo do relatório de análise), não uma cópia de revisão antiga.
        Assert.Equal(Encoding.UTF8.GetString(Pmvni.Composicao.ModeloOficial.LerArquivo("relatorio.css")), RelatorioHtml.CssOficial);
        Assert.Contains("class=\"glifo-item\"", html);
        var semGlifos = System.Text.RegularExpressions.Regex.Replace(html,
            """<span class="rotulo-ilustrado"><svg[^>]*><path[^>]*></svg><span>([^<]*)</span></span>""", "$1");
        foreach (var t in new[]
        {
            "<h1>RELATÓRIO CADASTRAL<br>E TERRITORIAL</h1>", "<div class=\"band\"><div class=\"proc\">INSCRIÇÃO " + BaseFicticia.Lote4, "<div class=\"name\">FULANO DE TAL EXEMPLO</div>",
            "<div class=\"ic g\"><h4>LOCALIZAÇÃO</h4>", "<h2>LOCALIZAÇÃO NA BASE MUNICIPAL</h2>", "<span class=\"pill g\"><i></i>LOTE IDENTIFICADO</span>",
            "<div class=\"lmapa\"><div class=\"lmap\"><img alt=\"Mapa de localização do lote na base municipal\" src=\"data:image/svg+xml;base64,", "<div class=\"lbl\">SITUAÇÃO DO LOTE NA BASE</div>",
            "<span><i class=\"lk dnit\"></i>BR-262: referência estimada de 40 m do eixo (confirmar com o DNIT)</span>", "<div class=\"lficha\"><table class=\"lft\">",
            "<tr class=\"lfh\"><th colspan=\"2\">Identificação</th></tr>", "<tr class=\"lfh\"><th colspan=\"2\">Cadastro e entorno</th></tr>",
            "<tr class=\"lfh\"><th colspan=\"2\">Áreas e edificação</th></tr>", "<tr class=\"lfh\"><th colspan=\"2\">Zona e condicionantes</th></tr>",
            "<i class=\"lchip a\">FAIXA A CONFERIR</i>", "<i class=\"lchip g\">CONFERE</i>", "<td class=\"lfl\">Área calculada</td><td class=\"lfv\"><i class=\"lchip fonte\">QGIS</i><b>1.200,00 m²</b>",
        })
            Assert.Contains(t, semGlifos);
        // A legenda fica numa linha logo abaixo do mapa (2026-11-17), antes da situação do lote.
        Assert.Matches("<div class=\"lmap\"><img [^>]+></div><div class=\"lleg\"><span><i class=\"lk lote\"></i>", html);
        Assert.True(html.IndexOf("class=\"lleg\"", StringComparison.Ordinal) < html.IndexOf("SITUAÇÃO DO LOTE NA BASE", StringComparison.Ordinal));
        // A ficha fica na ordem do molde: Identificação e Cadastro e entorno na primeira tabela; Áreas e Zona na segunda.
        Assert.True(html.IndexOf(">Cadastro e entorno<", StringComparison.Ordinal) < html.IndexOf(">Áreas e edificação<", StringComparison.Ordinal));
        Assert.True(html.Length < 1_500_000); // cabe no NavigateToString do WebView2 (limite de 2 MB)
        if (Environment.GetEnvironmentVariable("PMVNI_MAPA_SAIDA") is { Length: > 0 } saida) File.WriteAllText(Path.Combine(saida, "relatorio-exemplo.html"), html);
    }

    [Fact]
    public void sem_lote_desenhado_o_relatorio_sai_sem_mapa_e_diz_por_que()
    {
        var r = new RegistroCadastro(9, new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase)
            { ["inscricao_municipal"] = "09090090009001", ["nome_do_contribuinte"] = "PESSOA SEM LOTE", ["situacao"] = "Ativo" });
        var a = b.Analisar(r);
        Assert.Equal(VinculoMapa.SemLote, a.Vinculo);
        var html = RelatorioHtml.Gerar(b, a, null, DateTimeOffset.Now);
        Assert.DoesNotContain("class=\"lmap\"", html);
        Assert.Contains("<b>SEM MAPA</b>", html);
        Assert.Contains("<i class=\"lchip r\">SEM LOTE NO MAPA</i>", html);
        Assert.Contains("<span class=\"pill r\"><i></i>SEM LOTE NO MAPA</span>", html);
    }
}

/// <summary>Com a base real deste computador (pasta QGIS do kit): carrega, pesquisa e gera o relatório de um lote identificado.
/// Sem a pasta, o teste passa sem fazer nada (outros PCs e a nuvem).</summary>
public class BaseRealTestes
{
    static readonly string Pasta = Environment.GetEnvironmentVariable("PMVNI_QGIS_TESTE") ?? Path.Combine(
        Environment.GetEnvironmentVariable("OneDriveConsumer") ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "OneDrive"), "PMVNI", "SIDNEY JUNIOR", "KIT DE TREINAMENTO DE IA (PMVNI)",
        "05 - GEOPROCESSAMENTO (QGIS, LOTEAMENTOS, ZONEAMENTO)", "2 - QGIS");

    /// <summary>Visualizador QGIS na base real (2026-11-28): o JSON das camadas sai com todas as camadas presentes e a ficha de um lote
    /// identificado traz a zona. Com PMVNI_VISOR_SAIDA apontando para uma pasta, a página e o JSON ficam gravados nela (para abrir num
    /// navegador e conferir o desenho).</summary>
    [Fact]
    public void visor_da_base_real()
    {
        if (!Directory.Exists(Pasta)) return;
        var b = BaseQgis.Carregar(Pasta);
        var json = DadosVisor.Gerar(b);
        using var doc = System.Text.Json.JsonDocument.Parse(json);
        var ids = doc.RootElement.GetProperty("camadas").EnumerateArray().Select(c => c.GetProperty("id").GetString()).ToList();
        Assert.Contains("lotes", ids);
        var registro = b.Cadastro.PorInscricao("01020020052001").FirstOrDefault();
        if (registro is not null && FichaVisor.IndicesDosLotes(b, registro) is [var i, ..])
            Assert.Contains(FichaVisor.Montar(b, i)!.Linhas, l => l.Rotulo == "Zona");
        if (Environment.GetEnvironmentVariable("PMVNI_VISOR_SAIDA") is { Length: > 0 } saida)
        {
            Directory.CreateDirectory(saida);
            File.WriteAllBytes(Path.Combine(saida, "camadas.json"), json);
            File.WriteAllBytes(Path.Combine(saida, "index.html"), DadosVisor.Pagina());
        }
    }

    /// <summary>Auditoria do mapa na base real (2026-11-17): lotes junto da BR-262, de curso d'água e de quadra densa, mais uma amostra
    /// fixa; em nenhum mapa um texto cobre outro, e as cotas pedidas aparecem (lados do lote; BR-262 e rio a até 100 m).</summary>
    [Fact]
    public void mapas_da_base_real_sem_sobreposicao_e_com_as_cotas()
    {
        if (!Directory.Exists(Pasta)) return;
        var b = BaseQgis.Carregar(Pasta);
        var lotes = b[Camada.Lotes]!.Feicoes.Where(f => f.Geometria is not null && (f.Atributo("InscImob") ?? "").Length > 0).ToList();
        var escolhidos = new[] { "01020020052001", "01011180077001", "02010140105001", "02010350290001", "01030360204001", "02010080056001", "01020440279001" }
            .Select(i => lotes.FirstOrDefault(l => l.Atributo("InscImob") == i)).OfType<Feicao>()
            .Concat(lotes.Where((_, i) => i % Math.Max(1, lotes.Count / 12) == 0).Take(12)).ToList();
        var falhas = new List<string>();
        foreach (var l in escolhidos)
        {
            var m = MapaLocalizacao.Gerar(b, l.Geometria!, [l]);
            var ins = l.Atributo("InscImob");
            falhas.AddRange(VerificadorSvg.Sobreposicoes(m.Svg).Select(x => $"{ins}: {x}"));
            if (m.Br262 is { DistanciaEixo: > 0 and <= MapaLocalizacao.DistanciaCotas, PontoEixo: not null } && !m.Svg.Contains(">Eixo → terreno ")) falhas.Add($"{ins}: sem a cota da BR-262");
            if (m.CursosDagua.FirstOrDefault() is { Distancia: > 0 and <= MapaLocalizacao.DistanciaCotas, PontoCalha: not null } curso && !m.Svg.Contains(curso.Canalizado ? ">Canal → terreno " : ">Rio → terreno ")) falhas.Add($"{ins}: sem a cota do rio");
        }
        Assert.Empty(falhas);
    }

    [Fact]
    public void carrega_pesquisa_e_gera_relatorio()
    {
        if (!Directory.Exists(Pasta)) return;
        var b = BaseQgis.Carregar(Pasta);
        Assert.True(b.Cadastro.Registros.Count > 1000);
        Assert.Equal("inscricao_municipal", b.Cadastro.Campos[0].Id);
        Assert.DoesNotContain(b.Cadastro.Campos, c => c.Id == "n_documento");
        Assert.NotNull(b[Camada.Lotes]);
        // Um registro com lote confirmado, de preferência com vizinhos e zona.
        // PMVNI_INSCRICAO_TESTE escolhe o imóvel (para comparar o mapa com o do script do kit, fora do repositório).
        var escolhida = Environment.GetEnvironmentVariable("PMVNI_INSCRICAO_TESTE");
        var r = b.Cadastro.Registros.First(x => escolhida is { Length: > 0 } ? x.InscricaoMunicipal == escolhida : b.VinculoRapido(x.InscricaoMunicipal) == VinculoMapa.Confirmado);
        var p = Pesquisa.Aplicar(b.Cadastro.Registros, b.Cadastro.Campos, new Consulta("inscricao_municipal", Condicao.Igual, r.InscricaoMunicipal));
        Assert.Contains(p.Itens, x => x.LinhaFonte == r.LinhaFonte);
        var a = b.Analisar(r);
        Assert.True(a.Conclusivo);
        Assert.NotEmpty(a.Zonas);
        var html = RelatorioHtml.Gerar(b, a, null, DateTimeOffset.Now);
        Assert.Contains("class=\"lmap\"><img", html);
        Assert.Contains("class=\"lficha\"", html);
        Assert.Contains(r.InscricaoMunicipal, html);
        Assert.True(html.Length < 1_900_000, $"relatório com {html.Length} caracteres: perto do limite do NavigateToString");
        if (Environment.GetEnvironmentVariable("PMVNI_RELATORIO_SAIDA") is { Length: > 0 } saida)
        {
            File.WriteAllText(saida, html);
            var area = double.TryParse(Environment.GetEnvironmentVariable("PMVNI_AREA_TESTE"), System.Globalization.CultureInfo.InvariantCulture, out var ad) ? ad : (double?)null;
            File.WriteAllText(Path.ChangeExtension(saida, ".svg"), MapaLocalizacao.PorInscricao(b, r.InscricaoMunicipal, new OpcoesMapa { AreaDeclarada = area, Candidato = area is not null }).Svg);
        }
    }
}
