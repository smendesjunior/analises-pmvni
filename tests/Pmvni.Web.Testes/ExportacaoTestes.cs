using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using Pmvni.Composicao;
using Pmvni.Composicao.Web;
using Pmvni.Composicao.Web.Ponte;
using Xunit;
using Xunit.Abstractions;

namespace Pmvni.Web.Testes;

public sealed class ExportacaoFixture : IAsyncLifetime
{
    public HostOculto Host = null!;
    public async Task InitializeAsync() => Host = await HostOculto.CriarAsync(1000, 1200);
    public async Task DisposeAsync() => await Host.DisposeAsync();
}

/// <summary>Tarefa 8: aplicar o plano sem medir, texto por folha, captura e exportação do PDF com recibo.
/// A tela e o PDF aplicam o plano calculado no host oculto, logo compartilham a composição.</summary>
public sealed class ExportacaoTestes : IClassFixture<ExportacaoFixture>
{
    static readonly ModeloCarregado Modelo = ModeloOficial.Carregar();
    static readonly string[] Corpus = ["curto", "longo", "extremos", "estouro", "sem_opcionais"];
    readonly HostOculto host;
    readonly ITestOutputHelper saida;

    public ExportacaoTestes(ExportacaoFixture f, ITestOutputHelper saida)
    {
        host = f.Host;
        this.saida = saida;
    }

    [Fact]
    public async Task VerificadorMantemDadosCabecalhoEReciboDaMesmaLeituraEmRascunho()
    {
        var raiz = Directory.CreateTempSubdirectory("pmvni-leitura-");
        try
        {
            var caminho = Path.Combine(raiz.FullName, "dados.json");
            File.Copy(CaminhoCorpus("curto"), caminho);
            var dados = await File.ReadAllBytesAsync(caminho);
            var render = RelatorioRenderer.Renderizar(dados, caminho, new(false, true), Modelo);
            await File.WriteAllTextAsync(caminho, """{"config":{"orgao":"Outro órgão"}}""");
            var cfg = ConfigFolhas.PadraoDeBytes(Modelo, dados);
            Assert.NotEqual(ConfigFolhas.PadraoDeDados(Modelo, caminho), cfg);
            var pdf = Path.Combine(raiz.FullName, "rascunho.pdf");
            var x = await Exportador.ExportarAsync(render, cfg, pdf, dados, Modelo, rascunho: true);
            using var recibo = JsonDocument.Parse(await File.ReadAllBytesAsync(x.CaminhoRecibo));
            Assert.Equal(Sha(dados), recibo.RootElement.GetProperty("sha256_dados").GetString());
            Assert.Equal(PlanoQuebras.Sha256De(render.Html), recibo.RootElement.GetProperty("sha256_html").GetString());
            Assert.True(recibo.RootElement.GetProperty("rascunho").GetBoolean());
        }
        finally { raiz.Delete(true); }
    }

    [Fact]
    public async Task impressao_nativa_publica_em_destino_profundo_do_kit()
    {
        var raiz = Directory.CreateTempSubdirectory("pmvni-teste-pdf-");
        var pasta = raiz.FullName;
        while (pasta.Length < 255)
            pasta = Path.Combine(pasta, "recuperacao-da-exportacao");
        var pdf = Path.Combine(pasta, "RELATORIO.PDF");
        try
        {
            var dados = CaminhoCorpus("curto");
            await Exportador.ExportarAnaliseAsync(dados, pdf, impressaoNativa: true);
            await Exportador.ConferirPdfAnaliseAsync(dados, pdf);
            Assert.True(File.Exists(Exportador.CaminhoReciboDe(pdf)));
        }
        finally { raiz.Delete(true); }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task recibo_bloqueado_preserva_o_pdf_anterior(bool haviaPdf)
    {
        var pasta = Directory.CreateTempSubdirectory("pmvni-recibo-bloqueado-");
        var pdf = Path.Combine(pasta.FullName, "relatorio.pdf");
        var recibo = Exportador.CaminhoReciboDe(pdf);
        try
        {
            if (haviaPdf) await File.WriteAllTextAsync(pdf, "PDF anterior");
            await File.WriteAllTextAsync(recibo, "Recibo anterior");
            using (File.Open(recibo, FileMode.Open, FileAccess.Read, FileShare.None))
            {
                var erro = await Record.ExceptionAsync(() =>
                    Exportador.ExportarAnaliseAsync(CaminhoCorpus("curto"), pdf, impressaoNativa: true));
                Assert.True(erro is IOException or UnauthorizedAccessException, erro?.ToString());
            }
            Assert.Equal("Recibo anterior", await File.ReadAllTextAsync(recibo));
            Assert.Equal(haviaPdf, File.Exists(pdf));
            if (haviaPdf) Assert.Equal("PDF anterior", await File.ReadAllTextAsync(pdf));
            Assert.Equal(haviaPdf ? 2 : 1, pasta.GetFiles().Length);
        }
        finally { pasta.Delete(true); }
    }

    [Fact]
    public void conferencia_identifica_as_duas_linhas_quando_to_e_tp_sao_trocadas()
    {
        var pdf = Pmvni.Legislacao.Testes.Ficticios.PdfLegislacaoFicticio.Gerar([["74,13%", "10,63%"]]);
        var to = new TrechoImpresso("74,13%", "Taxa de ocupação", 69d / 595, 58d / 842, 122d / 595, 76d / 842);
        var tp = new TrechoImpresso("10,63%", "Taxa de permeabilidade", 69d / 595, 76d / 842, 122d / 595, 94d / 842);
        ConferenciaImpressao.Conferir(pdf, [[to, tp]]);
        var erro = Assert.Throws<InvalidDataException>(() => ConferenciaImpressao.Conferir(pdf,
            [[to with { Texto = tp.Texto }, tp with { Texto = to.Texto }]]));
        Assert.Contains(to.Campo, erro.Message);
        Assert.Contains(tp.Campo, erro.Message);
    }

    [Fact]
    public void conferencia_exige_o_valor_com_sinal_na_linha_e_folha_corretas()
    {
        var pdf = Pmvni.Legislacao.Testes.Ficticios.PdfLegislacaoFicticio.Gerar([["-1,25", "11"], ["1,25"]]);
        TrechoImpresso Linha(string valor, int linha) => new(valor, "tabela", 69d / 595, (58d + linha * 18) / 842,
            115d / 595, (76d + linha * 18) / 842);
        TrechoImpresso[][] esperado = [[Linha("-1,25", 0), Linha("11", 1)], [Linha("1,25", 0)]];
        ConferenciaImpressao.Conferir(pdf, esperado);
        foreach (var trocado in new[] { Linha("1,25", 0), Linha("1", 1), Linha("11", 0) })
            Assert.Throws<InvalidDataException>(() => ConferenciaImpressao.Conferir(pdf, [[trocado], esperado[1]]));
        Assert.Throws<InvalidDataException>(() => ConferenciaImpressao.Conferir(pdf, [esperado[1], esperado[0]]));
    }

    [Fact]
    public async Task pdf_final_com_varias_folhas_preserva_as_medidas_de_cada_item()
    {
        var temp = Path.Combine(Path.GetTempPath(), "pmvni-itens-" + Guid.NewGuid().ToString("N") + ".json");
        var pdf = Path.ChangeExtension(temp, ".pdf");
        try
        {
            var dados = JsonNode.Parse(File.ReadAllText(CaminhoCorpus("curto")))!;
            var itens = dados["itens"]!.AsArray();
            for (var i = 1; i <= 18; i++)
            {
                var item = itens[0]!.DeepClone();
                item["titulo"] = $"Corte de teste {i}";
                item["verificacao"] = $"Na prancha {i}, cota de piso -{i},25 m e altura livre {i},40 m.";
                itens.Add(item);
            }
            await File.WriteAllTextAsync(temp, dados.ToJsonString());
            var cfg = ConfigFolhas.PadraoDeDados(Modelo, temp);
            var plano = await PlanoDaTela(RelatorioRenderer.Renderizar(temp, new OpcoesRender(false, true), Modelo), cfg);
            var resultado = await Exportador.ExportarFinalAsync(temp, cfg, pdf, plano, Modelo);
            Assert.True(resultado.Folhas >= 3);
            var bytesAnteriores = await File.ReadAllBytesAsync(pdf);
            dados["capa"]!.AsObject().Remove("pontos_confirmar");
            await File.WriteAllTextAsync(temp, dados.ToJsonString());
            await Assert.ThrowsAsync<ConferenciaFinalException>(() => Exportador.ExportarFinalAsync(temp, cfg, pdf, plano, Modelo));
            Assert.Equal(bytesAnteriores, await File.ReadAllBytesAsync(pdf));
        }
        finally { File.Delete(temp); File.Delete(pdf); File.Delete(Exportador.CaminhoReciboDe(pdf)); }
    }

    [Fact]
    public async Task aplicar_plano_reproduz_as_mesmas_folhas()
    {
        foreach (var caso in Corpus)
        {
            var r = RenderCorpus(caso);
            await host.Documento.CarregarAsync(r, Cfg(caso));
            var c = await host.Documento.ComporDetalhadoAsync();
            var composto = await host.Documento.TextoPorFolhaAsync();
            Assert.Equal(c.Folhas, composto.Count);
            Assert.All(composto, t => Assert.False(string.IsNullOrWhiteSpace(t), caso + ": folha sem texto"));

            // Mesmo documento (depois de compor) e documento recém-carregado, sem compor: as mesmas folhas.
            var a = await host.Documento.AplicarPlanoAsync(c.Plano);
            Assert.Equal(c.Folhas, a.Folhas);
            Assert.Equal(composto, await host.Documento.TextoPorFolhaAsync());
            var alturas = c.Plano.Estouros.Where(e => e.LarguraMm is null).Select(e => e.Folha).Distinct().Order().ToArray();
            Assert.Equal(alturas, a.FolhasQueTransbordam);

            await host.Documento.CarregarAsync(r, Cfg(caso));
            var b = await host.Documento.AplicarPlanoAsync(c.Plano);
            Assert.Equal(c.Folhas, b.Folhas);
            Assert.Equal(composto, await host.Documento.TextoPorFolhaAsync());
            saida.WriteLine($"{caso}: {c.Folhas} folhas, transbordam [{string.Join(",", b.FolhasQueTransbordam)}]");
        }
    }

    [Fact]
    public async Task plano_de_outro_documento_recusado()
    {
        var curto = RenderCorpus("curto");
        await host.Documento.CarregarAsync(curto, Cfg("curto"));
        var plano = await host.Documento.ComporAsync();

        var longo = RenderCorpus("longo");
        await host.Documento.CarregarAsync(longo, Cfg("longo"));
        var ex = await Assert.ThrowsAsync<ArgumentException>(() => host.Documento.AplicarPlanoAsync(plano));
        Assert.Contains("outro documento", ex.Message);
        Assert.Empty(await host.Documento.TextoPorFolhaAsync()); // nada foi montado

        // O paginador também recusa por conta própria (sha do plano ≠ sha do documento) e valida o plano.
        var cfg = Cfg("longo");
        object Pedido(object p, string sha) => new
        {
            plano = p, sha256Documento = sha, refs = Array.Empty<object>(),
            config = new { cabecalhoUri = cfg.CabecalhoUri, rodapeEsquerda = cfg.RodapeEsquerda, rodapeDireitaModelo = cfg.RodapeDireitaModelo },
        };
        var shaLongo = PlanoQuebras.Sha256De(longo.Html);
        var web = await Assert.ThrowsAsync<ErroWebException>(() =>
            host.Documento.ChamarAsync("aplicarPlano", Pedido(plano, shaLongo), TimeSpan.FromSeconds(30)));
        Assert.Equal("plano_de_outro_documento", web.Codigo);
        var invalido = await Assert.ThrowsAsync<ErroWebException>(() =>
            host.Documento.ChamarAsync("aplicarPlano", Pedido(plano with { Sha256Html = shaLongo, Escala = 2 }, shaLongo), TimeSpan.FromSeconds(30)));
        Assert.Equal("plano_invalido", invalido.Codigo);
        var fora = await Assert.ThrowsAsync<ErroWebException>(() => host.Documento.ChamarAsync("aplicarPlano",
            Pedido(plano with { Sha256Html = shaLongo, InicioDasFolhas = [new PosicaoFluxo([9999], null, null, false)] }, shaLongo),
            TimeSpan.FromSeconds(30)));
        Assert.Equal("plano_invalido", fora.Codigo);
    }

    [Fact]
    public async Task plano_aplicado_com_escala_150_nao_muda_conteudo_das_folhas()
    {
        await using var tela = await HostOculto.CriarAsync(1000, 1200);
        await tela.CdpAsync("Emulation.setDeviceMetricsOverride", """{"width":0,"height":0,"deviceScaleFactor":1.5,"mobile":false}""");
        foreach (var caso in new[] { "longo", "extremos", "estouro" })
        {
            var r = RenderCorpus(caso);
            await host.Documento.CarregarAsync(r, Cfg(caso));
            var c = await host.Documento.ComporDetalhadoAsync();
            var composto = await host.Documento.TextoPorFolhaAsync();

            await tela.Documento.CarregarAsync(r, Cfg(caso));
            Assert.Equal(1.5, await Js(tela, "devicePixelRatio"));
            Assert.Equal("screen", await JsTexto(tela, "matchMedia('print').matches ? 'print' : 'screen'"));
            var a = await tela.Documento.AplicarPlanoAsync(c.Plano);
            Assert.Equal(c.Folhas, a.Folhas);
            Assert.Equal(c.Plano.Escala.ToString("R", System.Globalization.CultureInfo.InvariantCulture), await JsTexto(tela, "getComputedStyle(document.documentElement).getPropertyValue('--pmvni-k').trim()"));
            Assert.Equal(composto, await tela.Documento.TextoPorFolhaAsync());
            saida.WriteLine($"{caso}: k = {c.Plano.Escala}, {a.Folhas} folhas; na tela (DSF 1,5) transbordam [{string.Join(",", a.FolhasQueTransbordam)}]");
        }
    }

    [Fact]
    public async Task capturar_folha_gera_png_do_tamanho_da_folha()
    {
        await host.Documento.CarregarAsync(RenderCorpus("curto"), Cfg("curto"));
        var c = await host.Documento.ComporDetalhadoAsync();
        Assert.True(c.Folhas >= 2);
        var (l96, a96) = TamanhoPng(await host.Documento.CapturarFolhaAsync(2, 96));
        Assert.InRange(l96, 793, 795);   // 210 mm a 96 dpi = 793,7 px
        Assert.InRange(a96, 1122, 1124); // 297 mm = 1122,5 px
        var (l150, a150) = TamanhoPng(await host.Documento.CapturarFolhaAsync(1, 150));
        Assert.InRange(l150, 1239, 1242);  // 210 mm a 150 dpi = 1240,2 px
        Assert.InRange(a150, 1752, 1756);  // 297 mm = 1754,0 px
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => host.Documento.CapturarFolhaAsync(c.Folhas + 1, 96));
    }

    [Fact]
    public async Task exportacao_recusada_com_estouro()
    {
        var r = RenderCorpus("estouro");
        var pdf = CaminhoSaida("estouro.pdf");
        var recibo = Exportador.CaminhoReciboDe(pdf);
        File.Delete(pdf);
        File.Delete(recibo);
        var ex = await Assert.ThrowsAsync<ExportacaoRecusadaException>(() => Exportador.ExportarAsync(r, Cfg("estouro"), pdf, CaminhoCorpus("estouro"), Modelo));
        saida.WriteLine(ex.Message);
        var e = Assert.Single(ex.Estouros);
        Assert.Equal(3, e.Folha);
        Assert.Equal("secao-2", e.Ref);
        Assert.Matches(@"Bloco .*secao-2.* excede a página 3", ex.Message);
        // Só folha, ref e medidas: nunca o texto do conteúdo (nem o título da seção).
        Assert.All(r.Refs.Where(x => x.Rotulo is { Length: > 3 }), x => Assert.DoesNotContain(x.Rotulo!, ex.Message));
        Assert.False(File.Exists(pdf));
        Assert.False(File.Exists(recibo));
    }

    [Fact]
    public async Task exportacao_final_recusada_com_campo_entre_colchetes()
    {
        var origem = CaminhoCorpus("curto");
        var temp = Path.Combine(Path.GetDirectoryName(origem)!, "tmp-colchetes-" + Guid.NewGuid().ToString("N")[..8] + ".json");
        var pdf = CaminhoSaida("colchetes.pdf");
        File.Delete(pdf); File.Delete(Exportador.CaminhoReciboDe(pdf));
        try
        {
            var no = JsonNode.Parse(File.ReadAllText(origem))!;
            no["capa"]!["requerente"] = "[Nome do requerente]";
            File.WriteAllText(temp, no.ToJsonString());
            // Em rascunho (a visão da tela) o relatório abre; na exportação final a conferência do kit recusa.
            Assert.True(RelatorioRenderer.Renderizar(temp, new OpcoesRender(false, true), Modelo).Ok);
            Assert.False(RelatorioRenderer.Renderizar(temp, new OpcoesRender(false, false), Modelo).Ok);
            var planoTemp = await PlanoDaTela(RelatorioRenderer.Renderizar(temp, new OpcoesRender(false, true), Modelo), ConfigFolhas.PadraoDeDados(Modelo, temp));
            var ex = await Assert.ThrowsAsync<ConferenciaFinalException>(() => Exportador.ExportarFinalAsync(temp, ConfigFolhas.PadraoDeDados(Modelo, temp), pdf, planoTemp, Modelo));
            Assert.Contains(ex.Erros, e => e.Contains("colchetes") && e.Contains("[Nome do requerente]"));
            Assert.False(File.Exists(pdf));
            Assert.False(File.Exists(Exportador.CaminhoReciboDe(pdf)));
            // Sem colchetes, a mesma rota exporta; o recibo diz que não é rascunho e leva o sha256 dos bytes renderizados.
            var ok = await Exportador.ExportarFinalAsync(origem, Cfg("curto"), pdf, await PlanoDaTela(RenderCorpus("curto"), Cfg("curto")), Modelo);
            Assert.True(File.Exists(ok.CaminhoPdf));
            using var recibo = JsonDocument.Parse(await File.ReadAllBytesAsync(ok.CaminhoRecibo));
            Assert.False(recibo.RootElement.GetProperty("rascunho").GetBoolean());
            Assert.Equal(Sha(File.ReadAllBytes(origem)), recibo.RootElement.GetProperty("sha256_dados").GetString());
        }
        finally { File.Delete(temp); }
    }

    /// <summary>D2: o PDF é a impressão das folhas que a tela mostra. Se o dados.json mudar depois de aberto, o HTML final
    /// não é o da tela e a exportação recusa, sem gravar PDF nem recibo; com outro plano (inícios ou escala), também.</summary>
    [Fact]
    public async Task exportacao_final_recusada_se_o_arquivo_mudou_depois_de_aberto()
    {
        var origem = CaminhoCorpus("curto");
        var temp = Path.Combine(Path.GetDirectoryName(origem)!, "tmp-muda-" + Guid.NewGuid().ToString("N")[..8] + ".json");
        var pdf = CaminhoSaida("muda.pdf");
        var recibo = Exportador.CaminhoReciboDe(pdf);
        File.Delete(pdf); File.Delete(recibo);
        try
        {
            File.Copy(origem, temp);
            var cfg = ConfigFolhas.PadraoDeDados(Modelo, temp);
            var tela = RelatorioRenderer.Renderizar(temp, new OpcoesRender(false, true), Modelo); // o que o app abre (rascunho)
            var plano = await PlanoDaTela(tela, cfg);

            var no = JsonNode.Parse(File.ReadAllText(temp))!;
            no["capa"]!["requerente"] = "REQUERENTE ALTERADO DEPOIS DE ABRIR";
            File.WriteAllText(temp, no.ToJsonString());
            var ex = await Assert.ThrowsAsync<ExportacaoDivergenteException>(() => Exportador.ExportarFinalAsync(temp, cfg, pdf, plano, Modelo));
            Assert.Equal("O arquivo mudou desde que foi aberto; reabra antes de exportar.", ex.Message);
            Assert.False(File.Exists(pdf));
            Assert.False(File.Exists(recibo));

            // Arquivo de volta como foi aberto, mas plano da tela diferente do que a exportação compõe: recusado também.
            File.Copy(origem, temp, overwrite: true);
            foreach (var outro in new[] { plano with { Escala = 1.2 }, plano with { InicioDasFolhas = plano.InicioDasFolhas.Take(1).ToArray() } })
            {
                var dif = await Assert.ThrowsAsync<ExportacaoDivergenteException>(() => Exportador.ExportarFinalAsync(temp, cfg, pdf, outro, Modelo));
                Assert.Equal(ExportacaoDivergenteException.ComposicaoDiferente, dif.Message);
                Assert.False(File.Exists(pdf));
                Assert.False(File.Exists(recibo));
            }
            // E com o plano certo, exporta.
            Assert.True(File.Exists((await Exportador.ExportarFinalAsync(temp, cfg, pdf, plano, Modelo)).CaminhoPdf));
        }
        finally { File.Delete(temp); File.Delete(pdf); File.Delete(recibo); }
    }

    [Fact]
    public void comparacao_de_folhas_considera_caminhos_e_alturas_das_figuras_por_valor()
    {
        var plano = new PlanoQuebras(1, [new PosicaoFluxo([0], null, null, false)], [], "abc", 1, []);
        Assert.True(Exportador.MesmasFolhas(plano, plano with { Figuras = [] }));
        var tela = plano with { Figuras = [new AjusteFigura([1, 2], 160)] };
        static PlanoQuebras Ler(PlanoQuebras p) => PlanoQuebras.DeJson(JsonSerializer.SerializeToElement(p, Mensagens.Opcoes));
        Assert.True(Exportador.MesmasFolhas(tela, Ler(tela)));
        Assert.False(Exportador.MesmasFolhas(tela, plano));
        Assert.False(Exportador.MesmasFolhas(tela, plano with { Figuras = [new AjusteFigura([1, 2], 161)] }));
        Assert.False(Exportador.MesmasFolhas(tela, plano with { Figuras = [new AjusteFigura([1, 3], 160)] }));
        foreach (var ajuste in new[] { new AjusteFigura([], 100), new AjusteFigura([1, -1], 100),
            new AjusteFigura([1], 0), new AjusteFigura([1], -1), null! })
            Assert.Throws<InvalidDataException>(() => Ler(plano with { Figuras = [ajuste] }));
    }

    [Fact]
    public async Task divergencia_de_figura_avisa_no_editor_e_no_recibo_mas_recusa_na_exportacao_estrita()
    {
        var pasta = Directory.CreateTempSubdirectory("pmvni-aviso-figura-");
        var pdf = Path.Combine(pasta.FullName, "relatorio.pdf");
        try
        {
            var caminho = CaminhoCorpus("curto");
            var preparado = new Preparado(await File.ReadAllBytesAsync(caminho), caminho, RenderCorpus("curto"), Cfg("curto"), [], []);
            var plano = await PlanoDaTela(preparado.Render, preparado.Config);
            var outro = plano with { Figuras = [new AjusteFigura([1, 2], 157)] };
            var erro = await Assert.ThrowsAsync<ExportacaoDivergenteException>(() =>
                Exportador.ExportarFinalAsync(caminho, preparado.Config, pdf, outro, Modelo));
            Assert.Equal(ExportacaoDivergenteException.ComposicaoDiferente, erro.Message);
            Assert.Empty(pasta.GetFiles());
            var x = await Exportador.ExportarPreparadoAsync(preparado, pdf, Modelo, Sha(preparado.Dados), outro);
            Assert.True(File.Exists(x.CaminhoPdf));
            var aviso = Assert.Single(x.Avisos, a => a.Contains("figuras"));
            using var recibo = JsonDocument.Parse(await File.ReadAllBytesAsync(x.CaminhoRecibo));
            Assert.Contains(aviso, recibo.RootElement.GetProperty("avisos_impressao").EnumerateArray().Select(a => a.GetString()));
        }
        finally { pasta.Delete(true); }
    }

    /// <summary>Conteúdo além da borda lateral da área (nada cortado): aplicarPlano informa as folhas, só informativo.</summary>
    [Fact]
    public async Task conteudo_alem_da_borda_da_area_e_informado()
    {
        var r = Ambiente.Resultado("<p>curto</p><p style=\"white-space:nowrap\">" + string.Concat(Enumerable.Repeat("PALAVRA ", 60)) + "</p>");
        await host.Documento.CarregarAsync(r, Ambiente.Cfg);
        var c = await host.Documento.ComporDetalhadoAsync();
        var a = await host.Documento.AplicarPlanoAsync(c.Plano);
        Assert.Equal(new[] { 1 }, a.FolhasQueTransbordamNaLargura);
        Assert.Equal(new[] { 1 }, a.FolhasMarcadas);
        await host.Documento.CarregarAsync(Ambiente.Resultado("<p>cabe na área</p>"), Ambiente.Cfg);
        var b = await host.Documento.AplicarPlanoAsync(await host.Documento.ComporAsync());
        Assert.Empty(b.FolhasQueTransbordamNaLargura);
        foreach (var caso in new[] { "curto", "longo", "extremos" })
        {
            var rc = RenderCorpus(caso);
            await host.Documento.CarregarAsync(rc, Cfg(caso));
            var x = await host.Documento.AplicarPlanoAsync(await host.Documento.ComporAsync());
            saida.WriteLine($"{caso}: além da borda lateral nas folhas [{string.Join(",", x.FolhasQueTransbordamNaLargura)}]");
            // 2026-11-29: o selo INFORMAÇÕES DIVERGENTES quebra linha na tabela de índices (modelo corrigido): nenhum corpus passa da borda.
            Assert.Empty(x.FolhasQueTransbordamNaLargura);
        }
    }

    [Fact]
    public async Task pdf_tem_o_mesmo_numero_de_folhas()
    {
        var resumo = new JsonArray();
        foreach (var caso in Corpus.Where(c => c != "estouro"))
        {
            var r = RenderCorpus(caso);
            await host.Documento.CarregarAsync(r, Cfg(caso));
            var c = await host.Documento.ComporDetalhadoAsync();

            var pdf = CaminhoSaida(caso + ".pdf");
            var x = await Exportador.ExportarAsync(r, Cfg(caso), pdf, CaminhoCorpus(caso), Modelo);
            var bytes = await File.ReadAllBytesAsync(pdf);
            var info = InfoPdf.Ler(bytes);
            var (paginasWin, larguraWin, alturaWin) = await LerComWindows(pdf);
            saida.WriteLine($"{caso}: folhas {c.Folhas}, exportadas {x.Folhas}, páginas {info.Paginas} (Windows.Data.Pdf {paginasWin}); " +
                $"página {info.LarguraMm:0.###} × {info.AlturaMm:0.###} mm (Windows.Data.Pdf {larguraWin:0.###} × {alturaWin:0.###})");
            Assert.Equal(c.Folhas, x.Folhas);
            Assert.Equal(x.Folhas, info.Paginas);
            Assert.Equal((uint)x.Folhas, paginasWin);
            Assert.Equal(c.Plano.ParaJson(), x.Plano.ParaJson()); // o host novo compõe igual
            Assert.InRange(info.LarguraMm, 209.5, 210.5);
            Assert.InRange(info.AlturaMm, 296.5, 297.5);
            Assert.InRange(larguraWin, 209.5, 210.5);
            Assert.InRange(alturaWin, 296.5, 297.5);
            Assert.Equal(info.LarguraMm, x.LarguraPaginaMm);
            Assert.Equal(info.AlturaMm, x.AlturaPaginaMm);
            resumo.Add(new JsonObject
            {
                ["caso"] = caso, ["folhas"] = c.Folhas, ["paginas"] = info.Paginas, ["paginasWindows"] = paginasWin,
                ["larguraMm"] = Math.Round(info.LarguraMm, 3), ["alturaMm"] = Math.Round(info.AlturaMm, 3), ["escala"] = c.Plano.Escala,
                ["bytes"] = bytes.Length,
            });
        }
        File.WriteAllText(CaminhoSaida("exportacao-corpus.json"), resumo.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
    }

    /// <summary>Tarefa 9 (achado da V2/V3 em <c>longo</c>): com k &gt; 1 a área é diagramada com 254k mm de altura e pintada
    /// em 1/k. Na impressão, o Chromium fragmentava o conteúdo da área pelo layout NÃO escalado (28 + 254k mm passa da folha)
    /// e empurrava o bloco indivisível do pé da folha (a PROVIDÊNCIA do ITEM 05 na folha 2) para a página seguinte, onde ele
    /// era recortado: sumia do PDF, embora estivesse na tela. Corrigido com <c>contain: size</c> na área das folhas (caixa
    /// monolítica: o conteúdo dela não se fragmenta). Conferência: as linhas (y) com tinta na área útil de cada folha da tela
    /// também têm tinta na página do PDF (±3 px da captura de 96 dpi).</summary>
    [Theory]
    [InlineData("longo")]
    [InlineData("extremos")]
    public async Task pdf_com_escala_mostra_as_mesmas_linhas_que_a_tela(string caso)
    {
        var r = Ambiente.ComLinhaLarga(RenderCorpus(caso)); // 2026-11-29: força a escala de impressão (k > 1)
        var pdf = CaminhoSaida("linhas-" + caso + ".pdf");
        var x = await Exportador.ExportarAsync(r, Cfg(caso), pdf, CaminhoCorpus(caso), Modelo);
        Assert.True(x.Plano.Escala > 1);

        await using var tela = await HostOculto.CriarAsync(1024, 1400);
        await tela.CdpAsync("Emulation.setDeviceMetricsOverride", """{"width":0,"height":0,"deviceScaleFactor":1,"mobile":false}""");
        await tela.Documento.CarregarAsync(r, Cfg(caso));
        await tela.Documento.AplicarPlanoAsync(x.Plano);

        using var entrada = File.OpenRead(pdf).AsRandomAccessStream();
        var doc = await Windows.Data.Pdf.PdfDocument.LoadFromStreamAsync(entrada);
        Assert.Equal((uint)x.Folhas, doc.PageCount);
        var falhas = new List<string>();
        for (var i = 1; i <= x.Folhas; i++)
        {
            var (lt, at, pt) = await Decodificar(new MemoryStream(await tela.Documento.CapturarFolhaAsync(i, 96)).AsRandomAccessStream());
            using var pagina = doc.GetPage((uint)(i - 1));
            using var fluxo = new Windows.Storage.Streams.InMemoryRandomAccessStream();
            await pagina.RenderToStreamAsync(fluxo); // tamanho do Windows.Data.Pdf (DIPs × escala do monitor)
            var (lp, ap, pp) = await Decodificar(fluxo);
            Assert.Equal(lt / (double)at, lp / (double)ap, 2);
            int[] Faixa(int altura, int largura) => [(int)(28 * altura / 297.0), (int)(282 * altura / 297.0), (int)(14 * largura / 210.0), (int)(196 * largura / 210.0)];
            var ft = Faixa(at, lt);
            var fp = Faixa(ap, lp);
            var linhasTela = LinhasComTinta(pt, lt, ft[0], ft[1], ft[2], ft[3]);
            // linhas do PDF levadas para a escala da captura (mm iguais)
            var linhasPdf = LinhasComTinta(pp, lp, fp[0], fp[1], fp[2], fp[3]).Select(y => (int)Math.Round(y * at / (double)ap)).ToHashSet();
            // 2026-12-04: ±3 px (era ±2). Desde a 5.4.6 (commit 2e1721e) os títulos dos cartões da capa saem em maiúsculas: o acento de
            // "PARÂMETROS URBANÍSTICOS" (1 px de altura a 96 dpi) fica 3 px acima das letras na tela e colado a elas no PDF, e era
            // contado como linha sumida (folha 1 do longo, y = 328), embora esteja no PDF. Um bloco que some continua acusando dezenas de linhas.
            var faltam = linhasTela.Count(y => !Enumerable.Range(y - 3, 7).Any(linhasPdf.Contains));
            if (faltam > 0) falhas.Add($"folha {i}: {faltam} de {linhasTela.Count} linhas com tinta na tela sem tinta no PDF");
        }
        Assert.True(falhas.Count == 0, caso + ": " + string.Join("; ", falhas));
    }

    static async Task<(int Largura, int Altura, byte[] Bgra)> Decodificar(Windows.Storage.Streams.IRandomAccessStream fluxo)
    {
        fluxo.Seek(0);
        var dec = await Windows.Graphics.Imaging.BitmapDecoder.CreateAsync(fluxo);
        var px = await dec.GetPixelDataAsync(Windows.Graphics.Imaging.BitmapPixelFormat.Bgra8, Windows.Graphics.Imaging.BitmapAlphaMode.Ignore,
            new Windows.Graphics.Imaging.BitmapTransform(), Windows.Graphics.Imaging.ExifOrientationMode.IgnoreExifOrientation,
            Windows.Graphics.Imaging.ColorManagementMode.DoNotColorManage);
        return ((int)dec.PixelWidth, (int)dec.PixelHeight, px.DetachPixelData());
    }

    /// <summary>Linhas y (em [y0; y1)) com algum pixel escuro (cinza &lt; 100: texto; não as barras coloridas dos cartões nem
    /// os fundos claros) entre x0 e x1.</summary>
    static HashSet<int> LinhasComTinta(byte[] bgra, int largura, int y0, int y1, int x0, int x1)
    {
        var linhas = new HashSet<int>();
        for (var y = y0; y < y1; y++)
            for (var c = x0; c < x1; c++)
            {
                var o = (y * largura + c) * 4;
                if (0.114 * bgra[o] + 0.587 * bgra[o + 1] + 0.299 * bgra[o + 2] < 100) { linhas.Add(y); break; }
            }
        return linhas;
    }

    [Fact]
    public async Task recibo_gravado_com_hashes()
    {
        var r = RenderCorpus("curto");
        var pdf = CaminhoSaida("recibo-curto.pdf");
        var x = await Exportador.ExportarAsync(r, Cfg("curto"), pdf, CaminhoCorpus("curto"), Modelo);
        Assert.Equal(Exportador.CaminhoReciboDe(pdf), x.CaminhoRecibo);
        Assert.Equal(Path.Combine(Path.GetDirectoryName(pdf)!, "recibo-curto.recibo-editor.json"), x.CaminhoRecibo);
        using var doc = JsonDocument.Parse(await File.ReadAllBytesAsync(x.CaminhoRecibo));
        var j = doc.RootElement;
        Assert.Equal(new[] { "recibo_versao", "modelo_revisao", "sha256_modelo", "sha256_dados", "sha256_html", "rascunho", "plano_versao", "webview2",
            "sha256_pdf", "folhas", "gerado_em", "pagina_mm" }, j.EnumerateObject().Select(p => p.Name));
        Assert.True(j.GetProperty("rascunho").GetBoolean()); // ExportarAsync sem dizer o contrário: rascunho
        Assert.Equal(1, j.GetProperty("recibo_versao").GetInt32());
        Assert.Equal(ModeloOficial.Revisao, j.GetProperty("modelo_revisao").GetRawText());
        var modelo = j.GetProperty("sha256_modelo").Deserialize<Dictionary<string, string>>()!;
        Assert.Equal(Modelo.Sha256.OrderBy(p => p.Key, StringComparer.Ordinal), modelo.OrderBy(p => p.Key, StringComparer.Ordinal));
        Assert.Equal(Sha(File.ReadAllBytes(CaminhoCorpus("curto"))), j.GetProperty("sha256_dados").GetString());
        Assert.Equal(PlanoQuebras.Sha256De(r.Html), j.GetProperty("sha256_html").GetString());
        Assert.Equal(PlanoQuebras.VersaoAtual, j.GetProperty("plano_versao").GetInt32());
        Assert.Matches(@"^\d+\.\d+\.\d+\.\d+", j.GetProperty("webview2").GetString());
        var bytes = File.ReadAllBytes(pdf);
        Assert.Equal(Sha(bytes), j.GetProperty("sha256_pdf").GetString());
        Assert.Equal(x.Sha256Pdf, j.GetProperty("sha256_pdf").GetString());
        Assert.Equal(InfoPdf.Ler(bytes).Paginas, j.GetProperty("folhas").GetInt32());
        Assert.Equal(x.Folhas, j.GetProperty("folhas").GetInt32());
        var gerado = DateTimeOffset.Parse(j.GetProperty("gerado_em").GetString()!, System.Globalization.CultureInfo.InvariantCulture);
        Assert.InRange(gerado, DateTimeOffset.UtcNow.AddMinutes(-5), DateTimeOffset.UtcNow.AddMinutes(1));
        Assert.InRange(j.GetProperty("pagina_mm").GetProperty("largura").GetDouble(), 209.5, 210.5);
        Assert.InRange(j.GetProperty("pagina_mm").GetProperty("altura").GetDouble(), 296.5, 297.5);
    }

    [Fact]
    public void leitor_de_pdf_conta_paginas_e_le_o_tamanho()
    {
        // PDF mínimo à mão: 2 páginas A4 (595,28 × 841,89 pt) herdando o MediaBox do nó /Pages.
        var texto = "%PDF-1.4\n1 0 obj << /Type /Catalog /Pages 2 0 R >> endobj\n"
            + "2 0 obj << /Type /Pages /Kids [3 0 R 4 0 R] /Count 2 /MediaBox [0 0 595.28 841.89] >> endobj\n"
            + "3 0 obj << /Type /Page /Parent 2 0 R >> endobj\n4 0 obj << /Type/Page /Parent 2 0 R >> endobj\ntrailer << /Root 1 0 R >>\n%%EOF";
        var info = InfoPdf.Ler(System.Text.Encoding.Latin1.GetBytes(texto));
        Assert.Equal(2, info.Paginas);
        Assert.InRange(info.LarguraMm, 209.99, 210.01);
        Assert.InRange(info.AlturaMm, 296.99, 297.01);
        Assert.Throws<InvalidDataException>(() => InfoPdf.Ler(System.Text.Encoding.Latin1.GetBytes(texto.Replace("/Count 2", "/Count 3"))));
        Assert.Throws<InvalidDataException>(() => InfoPdf.Ler(System.Text.Encoding.Latin1.GetBytes("%PDF-1.5\n1 0 obj << /Type /ObjStm /N 3 >> endobj")));
        Assert.Throws<InvalidDataException>(() => InfoPdf.Ler([1, 2, 3]));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void leitor_de_pdf_abre_os_fluxos_de_objetos_do_word(bool comprimir)
    {
        // Como o Word grava (2026-12-07): as páginas, o nó /Pages e a fonte dentro de um /ObjStm comprimido; antes o leitor recusava.
        var objetos = new[]
        {
            (2, "<</Type/Pages/Count 2/Kids[3 0 R 4 0 R]>>"),
            (3, "<</Type/Page/Parent 2 0 R/MediaBox[0 0 595.32 841.92]/Resources<</Font<</F1 5 0 R>>>>>>"),
            (4, "<</Type/Page/Parent 2 0 R/MediaBox[0 0 595.32 841.92]/Resources<</Font<</F1 5 0 R>>>>>>"),
            (5, "<</Type/Font/Subtype/TrueType/BaseFont/BCDEEE+Verdana>>"),
        };
        var corpo = new System.Text.StringBuilder();
        var cabecalho = new System.Text.StringBuilder();
        foreach (var (n, o) in objetos) { cabecalho.Append(n).Append(' ').Append(corpo.Length).Append(' '); corpo.Append(o).Append('\n'); }
        var dados = System.Text.Encoding.Latin1.GetBytes(cabecalho.ToString() + corpo);
        using var comprimido = new MemoryStream();
        using (var z = new System.IO.Compression.ZLibStream(comprimido, System.IO.Compression.CompressionLevel.Optimal, leaveOpen: true)) z.Write(dados);
        var fluxo = comprimir ? comprimido.ToArray() : dados;
        var filtro = comprimir ? "/Filter/FlateDecode" : "";
        var pdf = new MemoryStream();
        void Escrever(string s) => pdf.Write(System.Text.Encoding.Latin1.GetBytes(s));
        Escrever("%PDF-1.7\n1 0 obj\n<</Type/Catalog/Pages 2 0 R>>\nendobj\n");
        Escrever($"6 0 obj\n<</Type/ObjStm/N 4/First {cabecalho.Length}{filtro}/Length {fluxo.Length}>>\nstream\n");
        pdf.Write(fluxo);
        Escrever("\nendstream\nendobj\ntrailer\n<</Root 1 0 R>>\n%%EOF");
        var bytes = pdf.ToArray();

        var info = InfoPdf.Ler(bytes);
        Assert.Equal(2, info.Paginas);
        Assert.InRange(info.LarguraMm, 209.9, 210.1);
        Assert.Equal(new[] { "Verdana" }, InfoPdf.Fontes(bytes));
    }

    [Theory]
    [InlineData("2147483647", "4", "4")]
    [InlineData("1", "4", "2147483647")]
    [InlineData("1", "999999999999999", "4")]
    public void leitor_recusa_indices_de_fluxos_fora_dos_limites(string n, string primeiro, string tamanho)
    {
        var texto = $"%PDF-1.7\n1 0 obj\n<</Type/ObjStm/N {n}/First {primeiro}/Length {tamanho}>>\nstream\n2 0 \nendstream\nendobj\n%%EOF";
        Assert.Throws<InvalidDataException>(() => InfoPdf.Ler(System.Text.Encoding.Latin1.GetBytes(texto)));
    }

    // ---------- apoio ----------

    /// <summary>Plano composto no host oculto, como o app faz ao abrir (o que a tela mostra).</summary>
    async Task<PlanoQuebras> PlanoDaTela(ResultadoRender r, ConfigFolhas cfg)
    {
        Assert.True(r.Ok, string.Join("; ", r.Erros));
        await host.Documento.CarregarAsync(r, cfg);
        return await host.Documento.ComporAsync();
    }

    static ConfigFolhas Cfg(string caso) => ConfigFolhas.PadraoDeDados(Modelo, CaminhoCorpus(caso));

    static string CaminhoCorpus(string caso) => Path.Combine(Ambiente.RaizRepositorio(), "tests", "corpus", caso + ".json");

    static string CaminhoSaida(string nome)
    {
        var pasta = Path.Combine(Ambiente.RaizRepositorio(), "tests", "saida", "exportacao");
        Directory.CreateDirectory(pasta);
        return Path.Combine(pasta, nome);
    }

    static ResultadoRender RenderCorpus(string caso)
    {
        var r = RelatorioRenderer.Renderizar(CaminhoCorpus(caso), new OpcoesRender(false, true), Modelo);
        Assert.True(r.Ok, string.Join("; ", r.Erros));
        return r;
    }

    static string Sha(byte[] b) => Convert.ToHexStringLower(SHA256.HashData(b));

    static (int largura, int altura) TamanhoPng(byte[] png)
    {
        Assert.True(png.Length > 24 && png[1] == 'P' && png[2] == 'N' && png[3] == 'G', "não é PNG");
        return (System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(16)),
            System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(20)));
    }

    /// <summary>Leitura independente do PDF (Windows.Data.Pdf): páginas e tamanho da 1ª página (DIPs → mm).</summary>
    static async Task<(uint paginas, double larguraMm, double alturaMm)> LerComWindows(string caminho)
    {
        using var entrada = File.OpenRead(caminho).AsRandomAccessStream();
        var doc = await Windows.Data.Pdf.PdfDocument.LoadFromStreamAsync(entrada);
        using var pagina = doc.GetPage(0);
        return (doc.PageCount, pagina.Size.Width * 25.4 / 96, pagina.Size.Height * 25.4 / 96);
    }

    static async Task<double> Js(HostOculto h, string expressao) => (await Avaliar(h, expressao)).GetDouble();
    static async Task<string> JsTexto(HostOculto h, string expressao) => (await Avaliar(h, expressao)).GetString()!;

    static async Task<JsonElement> Avaliar(HostOculto h, string expressao)
    {
        var r = await h.CdpAsync("Runtime.evaluate", JsonSerializer.Serialize(new { expression = expressao, returnByValue = true, awaitPromise = true }));
        using var doc = JsonDocument.Parse(r);
        if (doc.RootElement.TryGetProperty("exceptionDetails", out var ex)) throw new InvalidOperationException("JS: " + ex.GetRawText());
        return doc.RootElement.GetProperty("result").GetProperty("value").Clone();
    }
}
