using System.Buffers.Binary;
using System.Text.Json.Nodes;
using Xunit;

namespace Pmvni.Agentes.Testes;

public sealed class VistasDoGrupoTestes
{
    const string Planta = """
        <svg xmlns="http://www.w3.org/2000/svg" width="216" height="140" viewBox="0 0 216 140">
          <rect width="216" height="140" fill="#fff"/>
          <g fill="none" stroke="#345678" stroke-width="2">
            <polygon points="4,8 120,8 110,120 8,122"/>
            <path d="M 32 12 L 45 15 Q 62 40 55 85 C60,87 72,95 80,98 Z"/>
            <line x1="140" x2="140" y1="12" y2="125" stroke-dasharray="4 2"/>
          </g>
          <text x="155" y="75" transform="rotate(-90 155 75)" font-family="Arial" font-size="12">Área 1</text>
        </svg>
        """;
    const string Volume = """
        <svg xmlns="http://www.w3.org/2000/svg" width="300" height="200" viewBox="0 0 300 200">
          <polygon points="15,43 60,8 130,42 90,75" fill="#467a9d"/>
          <polyline points="15,43 15,108 90,141 130,108 130,42" fill="none" stroke="black"/>
        </svg>
        """;

    static JsonObject Desenho(string planta = Planta, string volume = Volume) =>
        new() { ["planta_svg"] = planta, ["volumetria_svg"] = volume, ["nota"] = "" };

    [Fact]
    public void Esquema_fechado_so_para_desenhos_e_nota_sem_arquivo_ou_selo()
    {
        var esquema = VistasDoGrupo.Esquema();
        Assert.Equal("object", esquema["type"]!.ToString());
        Assert.False(esquema["additionalProperties"]!.GetValue<bool>());
        var nomes = new[] { "nota", "planta_svg", "volumetria_svg" };
        Assert.Equal(nomes, esquema["required"]!.AsArray().Select(n => n!.ToString()).Order());
        var campos = esquema["properties"]!.AsObject();
        Assert.Equal(nomes, campos.Select(p => p.Key).Order());
        Assert.All(campos, p => Assert.Equal("string", p.Value!["type"]!.ToString()));
    }

    [Theory]
    [InlineData("planta-editor.png")]
    [InlineData("volumetria-editor.svg")]
    [InlineData("planta.png")]
    public void Nao_reenvia_desenho_anterior_apos_pendencia_visual_ou_rasterizacao(string anterior)
    {
        var pasta = Directory.CreateTempSubdirectory("pmvni-raster-");
        try
        {
            var f = JsonNode.Parse("""{"id_execucao":"abc","planta":{"situacao":"pendente"},"volumetria":{"situacao":"pendente"}}""")!.AsObject();
            bool Pode(string id="abc") => VistasDoGrupo.PrimeiraRasterizacao(pasta.FullName,f,id);
            Assert.False(Pode());
            File.WriteAllText(Path.Combine(pasta.FullName,"planta.svg"),Planta);
            File.WriteAllText(Path.Combine(pasta.FullName,"volumetria.svg"),Volume);
            Assert.True(Pode());
            Assert.False(Pode("outra"));
            f["planta"]!["motivo"]="Cotas pequenas demais";
            Assert.False(Pode());
            f["planta"]!.AsObject().Remove("motivo");
            File.WriteAllText(Path.Combine(pasta.FullName,anterior),"arquivo anterior");
            Assert.False(Pode());
            Assert.Contains("83,0625 × 54 mm",VistasDoGrupo.Pedido("kit","abc"));
        }
        finally { pasta.Delete(recursive:true); }
    }

    [Fact]
    public void Pedidos_separam_desenho_e_conferencia_visual_da_vista_realmente_disponivel()
    {
        var pedido = VistasDoGrupo.Pedido("plugin local", "execucao-12");
        foreach (var termo in new[] { "execucao-12", "plugin local", "composicao-grafica.md", "pedido_para_ia",
                     "planta_svg", "volumetria_svg", "nota", "viewBox", "sem inventar", "vazia" })
            Assert.Contains(termo, pedido);
        var conferir = VistasDoGrupo.PedidoDeConferencia("plugin local", "execucao-12", [Path.GetFullPath("volumetria-editor.png")]);
        foreach (var termo in new[] { "execucao-12", "volumetria-editor.svg", "volumetria-editor.png", "grafica.json",
                     "perfil-grafica.json", "terra_vetorial", "sha256_png", "geometria", "fontes", "comparacao_fontes", "legibilidade", "largura_mm" })
            Assert.Contains(termo, conferir);
        Assert.DoesNotContain("planta-editor.png", conferir);
        Assert.DoesNotContain(Path.GetFullPath("volumetria-editor.png"), conferir);
    }

    [Fact]
    public void Rasteriza_duas_vistas_reais_preserva_dimensoes_e_nao_atesta_conferencia()
    {
        if (!OperatingSystem.IsWindows()) return;
        using var pasta = Ambiente.PastaDeTeste("vistas");
        var resposta = Desenho();
        resposta["nota"] = "../fora.png";
        var pngs = VistasDoGrupo.Rasterizar(pasta, resposta, default);
        Assert.Equal(new[] { Path.Combine(pasta, "planta-editor.png"), Path.Combine(pasta, "volumetria-editor.png") }, pngs);
        Assert.Equal(4, Directory.GetFiles(pasta).Length);
        foreach (var (arquivo, largura, altura) in new[] { (pngs[0], 216, 140), (pngs[1], 300, 200) })
        {
            var imagem = File.ReadAllBytes(arquivo);
            Assert.Equal(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }, imagem[..8]);
            Assert.Equal(largura, BinaryPrimitives.ReadInt32BigEndian(imagem.AsSpan(16)));
            Assert.Equal(altura, BinaryPrimitives.ReadInt32BigEndian(imagem.AsSpan(20)));
            Assert.True(File.Exists(Path.ChangeExtension(arquivo, ".svg")));
        }
        Assert.False(File.Exists(Path.Combine(pasta, "grafica.json")));
    }

    [Theory]
    [InlineData("<script>texto</script>")]
    [InlineData("<image href='arquivo-local.png'/>")]
    [InlineData("<use href='#vista'/>")]
    [InlineData("<g xml:base='file:///pasta/'/>")]
    [InlineData("<foreignObject/>")]
    [InlineData("<style>rect{fill:red}</style>")]
    [InlineData("<rect onload='texto'/>")]
    [InlineData("<rect style='fill:red'/>")]
    [InlineData("<rect fill='u&#114;l(../outra.svg)'/>")]
    [InlineData("<text font-family='../arquivo.ttf'>X</text>")]
    [InlineData("<path d='../outra.svg'/>")]
    [InlineData("<path d='M 1 1 L 5'/>")]
    [InlineData("<svg/>")]
    [InlineData("<animate/>")]
    [InlineData("<g xmlns='urn:outra'/>")]
    public void Rejeita_elementos_atributos_e_referencias_estranhos(string insercao)
    {
        using var pasta = Ambiente.PastaDeTeste("svg-recusa");
        var resposta = Desenho(Planta.Replace("</svg>", insercao + "</svg>"), "");
        Assert.Empty(VistasDoGrupo.Rasterizar(pasta, resposta, default));
        Assert.Empty(Directory.GetFileSystemEntries(pasta));
    }

    [Fact]
    public void Recusa_dtd_instrucao_de_estilo_dimensoes_invalidas_e_desenho_ausente()
    {
        using var pasta = Ambiente.PastaDeTeste("svg-recusa");
        foreach (var svg in new[]
        {
            "", "desenho.svg", "<svg>", "<!DOCTYPE svg>" + Planta, "<?xml-stylesheet href='externo'?>" + Planta,
            Planta.Replace("width=\"216\"", "width=\"8193\""), Planta.Replace("height=\"140\"", "height=\"-2\""),
            Planta.Replace("viewBox", "atributo"), Planta.Replace("0 0 216 140", "0 0 NaN 140"),
            Planta.Replace("<g ", new string(' ', 1_000_000) + "<g "),
            Planta.Replace("<g ", string.Concat(Enumerable.Repeat("<g>", 120)) + "<g ").Replace("</g>", string.Concat(Enumerable.Repeat("</g>", 121))),
        })
            Assert.Empty(VistasDoGrupo.Rasterizar(pasta, Desenho(svg, ""), default));
        Assert.Empty(Directory.GetFileSystemEntries(pasta));
    }

    [Fact]
    public void Falha_parcial_nao_reutiliza_saida_antiga_nem_apaga_a_vista_boa()
    {
        if (!OperatingSystem.IsWindows()) return;
        using var pasta = Ambiente.PastaDeTeste("vistas-parcial");
        var primeiro = Assert.Single(VistasDoGrupo.Rasterizar(pasta, Desenho(Planta, "inválido"), default));
        var png = File.ReadAllBytes(primeiro);
        var svg = File.ReadAllText(Path.ChangeExtension(primeiro, ".svg"));
        var segundo = Assert.Single(VistasDoGrupo.Rasterizar(pasta, Desenho("<svg/>", Volume), default));
        Assert.Equal("volumetria-editor.png", Path.GetFileName(segundo));
        Assert.Equal(png, File.ReadAllBytes(primeiro));
        Assert.Equal(svg, File.ReadAllText(Path.ChangeExtension(primeiro, ".svg")));
        Assert.Equal(4, Directory.GetFiles(pasta).Length);
    }

    [Fact]
    public void Cancelamento_nao_deixa_arquivos_e_nenhuma_resposta_escolhe_o_destino()
    {
        using var pasta = Ambiente.PastaDeTeste("vistas-cancelar");
        Assert.Throws<OperationCanceledException>(() => VistasDoGrupo.Rasterizar(pasta, Desenho(), new CancellationToken(true)));
        var r = Desenho();
        r["caminho"] = "../fora.svg";
        Assert.Empty(VistasDoGrupo.Rasterizar(pasta, r, default));
        Assert.Empty(Directory.GetFileSystemEntries(pasta));
    }

    [Fact]
    public void Arquivo_png_em_uso_preserva_o_par_de_arquivos_e_permite_outra_vista()
    {
        if (!OperatingSystem.IsWindows()) return;
        using var pasta = Ambiente.PastaDeTeste("vistas-trava");
        var png = Assert.Single(VistasDoGrupo.Rasterizar(pasta, Desenho(Planta, ""), default));
        var original = File.ReadAllBytes(png);
        var svg = Path.ChangeExtension(png, ".svg");
        var antes = File.ReadAllText(svg);
        using (File.Open(png, FileMode.Open, FileAccess.Read, FileShare.Read))
            Assert.Equal("volumetria-editor.png", Path.GetFileName(Assert.Single(VistasDoGrupo.Rasterizar(pasta, Desenho(Volume, Volume), default))));
        Assert.Equal(antes, File.ReadAllText(svg));
        Assert.Equal(original, File.ReadAllBytes(png));
        Assert.Equal(4, Directory.GetFiles(pasta).Length);
    }

    [Fact]
    public void Juncoes_na_pasta_da_execucao_nao_redirecionam_arquivos()
    {
        if (!OperatingSystem.IsWindows()) return;
        using var pasta = Ambiente.PastaDeTeste("vistas-juncao");
        using var outra = Ambiente.PastaDeTeste("vistas-limite");
        var link = Path.Combine(pasta, "ponte");
        if (!Ambiente.CriarJuncao(link, outra)) return;
        try
        {
            Assert.Empty(VistasDoGrupo.Rasterizar(link, Desenho(), default));
            Assert.Empty(Directory.GetFileSystemEntries(outra));
        }
        finally { Directory.Delete(link); }
    }

    [Fact]
    public void Destino_simbolico_preserva_arquivo_de_outra_pasta_e_aceita_o_painel_independente()
    {
        if (!OperatingSystem.IsWindows()) return;
        using var pasta = Ambiente.PastaDeTeste("vistas-link");
        using var outra = Ambiente.PastaDeTeste("vistas-alvo");
        var link = Path.Combine(pasta, "planta-editor.png");
        var alvo = Path.Combine(outra, "preservar.txt");
        File.WriteAllText(alvo, "íntegro");
        try { File.CreateSymbolicLink(link, alvo); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return; }
        try
        {
            var segundo = Assert.Single(VistasDoGrupo.Rasterizar(pasta, Desenho(), default));
            Assert.Equal("volumetria-editor.png", Path.GetFileName(segundo));
            Assert.Equal("íntegro", File.ReadAllText(alvo));
            Assert.NotNull(new FileInfo(link).LinkTarget);
            Assert.False(File.Exists(Path.Combine(pasta, "planta-editor.svg")));
        }
        finally { File.Delete(link); }
    }

    [Fact]
    public void Recusa_pasta_relativa_sem_gravar_no_diretorio_corrente()
    {
        using var pasta = Ambiente.PastaDeTeste("vistas-rel", mesmoVolume: true);
        var relativa = Path.GetRelativePath(Environment.CurrentDirectory, pasta);
        Assert.False(Path.IsPathRooted(relativa));
        Assert.Empty(VistasDoGrupo.Rasterizar(relativa, Desenho(), default));
        Assert.Empty(Directory.GetFileSystemEntries(pasta));
    }

    [Fact]
    public void Rejeita_referencias_trocadas_e_uma_vista_sem_geometria()
    {
        using var pasta = Ambiente.PastaDeTeste("vistas-vazia");
        var vazia = """<svg xmlns="http://www.w3.org/2000/svg" width="40" height="40" viewBox="0 0 40 40"><text>Teste</text></svg>""";
        Assert.Empty(VistasDoGrupo.Rasterizar(pasta, Desenho(vazia, ""), default));
        Assert.Throws<ArgumentException>(() => VistasDoGrupo.PedidoDeConferencia("p", "id", [Path.GetFullPath("outro.png")]));
        Assert.Throws<ArgumentException>(() => VistasDoGrupo.Pedido("p", "id\noutro"));
        Assert.Throws<ArgumentException>(() => VistasDoGrupo.PedidoDeConferencia("p", "", [Path.GetFullPath("planta-editor.png")]));
        Assert.Empty(Directory.GetFileSystemEntries(pasta));
    }
}
