using System.Security.Cryptography;
using System.Text.Json;
using Pmvni.App;
using Pmvni.Legislacao;
using Pmvni.Legislacao.Testes.Ficticios;
using Windows.Media.Ocr;
using Xunit;

namespace Pmvni.Web.Testes;

public sealed class OcrLegislacaoTestes : IDisposable
{
    readonly string pasta = Path.Combine(Ambiente.RaizRepositorio(), "tests", "saida", "legislacao-web", Guid.NewGuid().ToString("N"));
    readonly string pdf, cache;
    readonly Anexo lei;

    public OcrLegislacaoTestes()
    {
        Directory.CreateDirectory(pasta);
        var bytes = PdfLegislacaoFicticio.Gerar([["CONTEUDO DA PRIMEIRA PAGINA"], ["LEI MUNICIPAL DE TESTE"]]);
        var sha = Convert.ToHexStringLower(SHA256.HashData(bytes));
        pdf = Path.Combine(pasta, "copia.pdf");
        File.WriteAllBytes(pdf, bytes);
        lei = new Anexo("lg_teste", sha, "Teste", Esfera.Municipal, "lei.pdf", bytes.Length, 2, [2], DateTimeOffset.UtcNow, null);
        cache = Path.Combine(pasta, "v1", sha + ".json");
        Directory.CreateDirectory(Path.GetDirectoryName(cache)!);
    }

    [Fact]
    public async Task usa_somente_paginas_sem_texto_e_confere_o_hash_antes_de_aceitar_o_cache()
    {
        File.WriteAllText(cache, """{"1":"não usar", "2":"texto auxiliar", "3":"fora do PDF"}""");
        var resultado = await OcrLegislacao.LerAsync(pasta, pdf, lei, CancellationToken.None);
        var pagina = Assert.Single(resultado);
        Assert.Equal(2, pagina.Key);
        Assert.Equal("texto auxiliar", pagina.Value);
        Assert.Empty(await OcrLegislacao.LerAsync(pasta, pdf, lei with { PaginasSemTexto = [] }, CancellationToken.None));

        var outros = File.ReadAllBytes(pdf);
        outros[^1] ^= 1;
        File.WriteAllBytes(pdf, outros);
        Assert.Empty(await OcrLegislacao.LerAsync(pasta, pdf, lei, CancellationToken.None));
    }

    [Fact]
    public async Task guarda_paginas_em_branco_sem_reprocessar_e_respeita_cancelamento()
    {
        File.WriteAllText(cache, """{"2":""}""");
        Assert.Empty(await OcrLegislacao.LerAsync(pasta, pdf, lei, CancellationToken.None));
        var cobertura = await OcrLegislacao.LerAsync(pasta, pdf, lei, CancellationToken.None, incluirVazias: true);
        Assert.Equal("", cobertura[2]);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => OcrLegislacao.LerAsync(pasta, pdf, lei, new CancellationToken(true)));
        Assert.Equal("""{"2":""}""", File.ReadAllText(cache));
    }

    [Fact]
    public async Task cache_invalido_refaz_apenas_a_pagina_solicitada_sem_modificar_o_pdf()
    {
        File.WriteAllText(cache, "{");
        var resultado = await OcrLegislacao.LerAsync(pasta, pdf, lei, CancellationToken.None);
        if (OcrEngine.AvailableRecognizerLanguages.Count > 0 && OcrEngine.TryCreateFromUserProfileLanguages() is not null)
        {
            var pagina = Assert.Single(resultado);
            Assert.Equal(2, pagina.Key);
            Assert.Contains("MUNICIPAL", pagina.Value, StringComparison.OrdinalIgnoreCase);
            Assert.Equal(pagina, Assert.Single(JsonSerializer.Deserialize<Dictionary<int, string>>(File.ReadAllText(cache))!));
        }
        Assert.Equal(lei.Sha256, Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(pdf))));
    }

    sealed class Extrator : IExtratorPdf
    {
        public Task<ResultadoExtracao> ExtrairAsync(string caminhoPdf, IProgress<(int Pagina, int Total)>? progresso, CancellationToken ct) =>
            Task.FromResult(new ResultadoExtracao(["Texto do PDF", ""]));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task sessao_inclui_ocr_so_na_pesquisa_ao_carregar_ou_ao_anexar(bool indiceJaAberto)
    {
        File.WriteAllText(cache, """{"2":"afastamento"}""");
        await using var sessao = new SessaoLegislacao(Path.Combine(pasta, "acervo"), () => Task.FromResult<IExtratorPdf>(new Extrator()), pastaOcr: pasta);
        var terminou = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int avisos = 0;
        sessao.OcrConcluido += () => { Interlocked.Increment(ref avisos); terminou.TrySetResult(); };
        if (indiceJaAberto) await sessao.IndiceAsync();
        var (anexados, recusas) = await sessao.AnexarAsync([pdf], null, CancellationToken.None);
        Assert.Empty(recusas);
        var anexo = Assert.Single(anexados);
        var indice = await sessao.IndiceAsync();
        await terminou.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.False(sessao.PreparandoOcr);
        var resultado = Assert.Single(indice.Pesquisar("afastamento").Resultados);
        Assert.True(resultado.Ocr);
        Assert.Equal(2, resultado.Pagina);
        Assert.False(Assert.Single(indice.Pesquisar("texto do pdf").Resultados).Ocr);
        Assert.Equal(["Texto do PDF", ""], sessao.Acervo.TextoPorPagina(anexo.Id));
        Assert.Equal([2], Assert.Single(sessao.Acervo.Listar()).PaginasSemTexto);
        await sessao.RenomearAsync(anexo.Id, "Novo nome");
        Assert.Same(indice, await sessao.IndiceAsync());
        Assert.False(sessao.PreparandoOcr);
        Assert.Equal(1, Volatile.Read(ref avisos));
        await sessao.ExcluirAsync(anexo.Id);
        Assert.Empty(indice.Pesquisar("afastamento").Resultados);
    }

    public void Dispose()
    {
        try { Directory.Delete(pasta, true); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}
