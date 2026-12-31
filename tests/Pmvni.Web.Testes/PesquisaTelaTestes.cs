using System.Security.Cryptography;
using System.Text.Json;
using Pmvni.Composicao;
using Pmvni.Composicao.Web;
using Pmvni.Composicao.Web.Ponte;
using Pmvni.Revisao;
using Xunit;

namespace Pmvni.Web.Testes;

/// <summary>Tarefa 11 da Etapa 2: a pesquisa no relatório (realce pela CSS Custom Highlight API) não cria nada no DOM, não muda o
/// texto nem a medida das folhas e não chega ao PDF. WebView2 real; a "tela" é o host que recebe o plano aplicado.</summary>
public sealed class PesquisaTelaTestes : IClassFixture<TelaFixture>
{
    static readonly ModeloCarregado Modelo = ModeloOficial.Carregar();
    static readonly TimeSpan Limite = TimeSpan.FromSeconds(30);
    readonly HostOculto comp, tela;

    public PesquisaTelaTestes(TelaFixture f)
    {
        comp = f.Composicao;
        tela = f.Tela;
    }

    /// <summary>Contador independente da pesquisa da página: texto de cada nó da área útil sem acento nem caixa (remove as marcas
    /// combinantes da decomposição NFD), ocorrências não sobrepostas, fora do que o paginador oculta.</summary>
    const string ContadorJs = """
        (termo) => {
          const sem = (s) => s.normalize('NFD').replace(/[̀-ͯ]/g, '').toLowerCase();
          const alvo = sem(termo);
          let total = 0;
          for (const area of document.querySelectorAll('section.folha > .area')) {
            const w = document.createTreeWalker(area, NodeFilter.SHOW_TEXT);
            for (let n = w.nextNode(); n; n = w.nextNode()) {
              if (n.parentElement.closest('[data-pmvni-oculto], style, script')) continue;
              total += sem(n.data).split(alvo).length - 1;
            }
          }
          return total;
        }
        """;

    [Fact]
    public async Task pesquisa_realca_sem_mudar_o_dom_e_navega()
    {
        using var a = await AbrirAsync("longo");
        var textoAntes = await tela.Documento.TextoPorFolhaAsync();
        var elementosAntes = (await Js("document.body.querySelectorAll('*').length")).GetInt32();
        var contados = (await Js($"({ContadorJs})('VERIFICAÇÃO')")).GetInt32();
        Assert.True(contados >= 60, "o contador independente achou só " + contados);

        // Sem acento e sem caixa: o mesmo total que o contador de "VERIFICAÇÃO".
        var r = await PesquisarAsync("verificacao", 0);
        Assert.Equal(contados, r.GetProperty("total").GetInt32());
        Assert.Equal(1, r.GetProperty("atual").GetInt32());
        Assert.Equal(contados, (await Js("CSS.highlights.get('pmvni-busca').size")).GetInt32());
        Assert.Equal(1, (await Js("CSS.highlights.get('pmvni-busca-atual').size")).GetInt32());
        Assert.Equal(contados, (await PesquisarAsync("VERIFICAÇÃO", 0)).GetProperty("total").GetInt32());

        // Nenhum elemento novo no body, nenhuma mudança de texto.
        Assert.Equal(elementosAntes, (await Js("document.body.querySelectorAll('*').length")).GetInt32());
        Assert.Equal(textoAntes, await tela.Documento.TextoPorFolhaAsync());
        Assert.Equal(0, (await Js("document.querySelectorAll('section.folha mark, section.folha [data-pmvni-busca]').length")).GetInt32());

        // Navega: 1 → 2 → ... → total → 1 (volta ao começo); -1 volta ao fim; cada passo rola até a ocorrência.
        await PesquisarAsync("verificacao", 0);
        var ids = a.Ids.ToHashSet();
        for (var esperado = 2; esperado <= contados; esperado++)
        {
            var p = await PesquisarAsync("verificacao", 1);
            Assert.Equal(esperado, p.GetProperty("atual").GetInt32());
            if (esperado <= 4 || esperado == contados)
            {
                Assert.Contains(p.GetProperty("ref").GetString()!, ids);
                Assert.True(await OcorrenciaAtualVisivelAsync(), $"a ocorrência {esperado} deve estar à vista depois do passo");
            }
        }
        var volta = await PesquisarAsync("verificacao", 1);
        Assert.Equal(1, volta.GetProperty("atual").GetInt32());
        Assert.True(await OcorrenciaAtualVisivelAsync());
        var anterior = await PesquisarAsync("verificacao", -1);
        Assert.Equal(contados, anterior.GetProperty("atual").GetInt32());
        Assert.Equal(contados, anterior.GetProperty("total").GetInt32());
        // Passo 0 com o mesmo termo mantém a ocorrência atual.
        Assert.Equal(contados, (await PesquisarAsync("verificacao", 0)).GetProperty("atual").GetInt32());
        Assert.Equal(elementosAntes, (await Js("document.body.querySelectorAll('*').length")).GetInt32());
        Assert.Equal(textoAntes, await tela.Documento.TextoPorFolhaAsync());

        // O termo do título do ITEM 10 acha o item certo.
        var titulo = Titulo(a.Pacote.Projeto.Itens[9]);
        var dez = await PesquisarAsync(titulo, 0);
        Assert.True(dez.GetProperty("total").GetInt32() >= 1);
        Assert.Equal(a.Ids[9], dez.GetProperty("ref").GetString());

        // Sem ocorrência: total 0, atual 0, ref nulo e nada realçado; termo vazio limpa tudo.
        var nenhuma = await PesquisarAsync("zzzzqxj", 0);
        Assert.Equal(0, nenhuma.GetProperty("total").GetInt32());
        Assert.Equal(0, nenhuma.GetProperty("atual").GetInt32());
        Assert.Equal(JsonValueKind.Null, nenhuma.GetProperty("ref").ValueKind);
        var limpa = await PesquisarAsync("", 0);
        Assert.Equal(0, limpa.GetProperty("total").GetInt32());
        Assert.Equal(0, (await Js("CSS.highlights.size")).GetInt32());
        Assert.Equal(elementosAntes, (await Js("document.body.querySelectorAll('*').length")).GetInt32());
        Assert.Equal(textoAntes, await tela.Documento.TextoPorFolhaAsync());
        Assert.Empty(tela.Documento.Descartadas);
    }

    [Fact]
    public async Task pesquisa_so_com_espacos_limpa_realces_sem_mover_a_folha()
    {
        using var a = await AbrirAsync("curto");
        foreach (var termo in new[] { " ", "   ", "\t\u00a0 ", " \u0301" })
        {
            var frase = await PesquisarAsync("verificação técnica", 0);
            Assert.True(frase.GetProperty("total").GetInt32() > 0);
            var y = (await Js("window.scrollY")).GetDouble();

            var limpa = await PesquisarAsync(termo, 0);
            Assert.Equal(0, limpa.GetProperty("total").GetInt32());
            Assert.Equal(0, limpa.GetProperty("atual").GetInt32());
            Assert.Equal(JsonValueKind.Null, limpa.GetProperty("ref").ValueKind);
            Assert.Equal(0, (await Js("CSS.highlights.size")).GetInt32());
            Assert.Equal(y, (await Js("window.scrollY")).GetDouble());

            await Js("window.dispatchEvent(new Event('afterprint'))");
            Assert.Equal(0, (await Js("CSS.highlights.size")).GetInt32());
        }
    }

    [Fact]
    public async Task recompor_sem_primeiro_bloco_mantem_a_ocorrencia_selecionada()
    {
        using var a = await AbrirAsync("curto");
        await Js("""
            document.querySelector('section.folha > .area').insertAdjacentHTML('beforeend',
              '<p data-ref="qa">XQZ</p><p data-ref="qb">XQZ XQZ</p><p data-ref="qc">XQZ</p>');
            """);
        await PesquisarAsync("XQZ", 0);
        await PesquisarAsync("XQZ", 1);
        var antes = await PesquisarAsync("XQZ", 1);
        Assert.Equal("qb", antes.GetProperty("ref").GetString());
        await Js("document.querySelector('[data-ref=qa]').remove()");
        var depois = await tela.Documento.ChamarAsync("pesquisar",
            new { termo = "XQZ", passo = 0, atual = 3, referencia = "qb", ordemNoBloco = 2 }, Limite);
        Assert.Equal(2, depois.GetProperty("atual").GetInt32());
        Assert.Equal("qb", depois.GetProperty("ref").GetString());
        Assert.Equal(2, depois.GetProperty("ordemNoBloco").GetInt32());
    }

    [Fact]
    public async Task pesquisa_com_acentos_decompostos_realca_os_intervalos_originais()
    {
        using var a = await AbrirAsync("curto");
        await Js("""
            (() => {
              const area = document.querySelector('section.folha > .area');
              area.append('📍 A\u0301rea QZX Ac\u0327a\u0303o A\u0301 | QZX Ação Á');
              const oculto = document.createElement('pmvni-texto');
              oculto.style.display = 'none';
              oculto.textContent = 'QZX Ação Á';
              area.append(oculto);
            })()
            """);
        var r = await PesquisarAsync("qzx acao a", 0);
        Assert.Equal(2, r.GetProperty("total").GetInt32());
        var realces = await Js("[...CSS.highlights.get('pmvni-busca')].map(r => r.toString())");
        Assert.Equal("QZX Ac\u0327a\u0303o A\u0301", realces[0].GetString());
        Assert.Equal("QZX Ação Á", realces[1].GetString());
        var decomposto = await PesquisarAsync("QZX Ac\u0327a\u0303o A\u0301", 0);
        Assert.Equal(2, decomposto.GetProperty("total").GetInt32());
    }

    [Fact]
    public async Task pesquisa_frase_entre_estilos_com_um_realce_por_ocorrencia()
    {
        using var a = await AbrirAsync("longo");
        await Js("""
            (() => {
              const areas = document.querySelectorAll('section.folha > .area');
              areas[0].insertAdjacentHTML('afterbegin',
                '<p data-ref="a">📍 Q<em>ZX</em>&nbsp;  <b>Ac</b>\u0327a\u0303o <pmvni-texto>A</pmvni-texto><i>\u0301</i>.</p>');
              areas[areas.length - 1].insertAdjacentHTML('afterbegin',
                '<p data-ref="b"><strong>QZX A</strong><span>ção</span> Á!</p>');
              window.folhasAntes = [...areas].map(area => area.outerHTML);
            })()
            """);
        var textoAntes = await tela.Documento.TextoPorFolhaAsync();
        const string termo = "qzx acao a";
        var primeira = await PesquisarAsync(termo, 0);
        Assert.Equal(2, primeira.GetProperty("total").GetInt32());
        Assert.Equal("a", primeira.GetProperty("ref").GetString());
        var realces = await Js("[...CSS.highlights.get('pmvni-busca')].map(r => r.toString())");
        Assert.Equal(2, realces.GetArrayLength());
        Assert.Equal("QZX\u00a0  Ac\u0327a\u0303o A\u0301", realces[0].GetString());
        Assert.Equal("QZX Ação Á", realces[1].GetString());

        var segunda = await PesquisarAsync(termo, 1);
        Assert.Equal(2, segunda.GetProperty("atual").GetInt32());
        Assert.Equal("b", segunda.GetProperty("ref").GetString());
        Assert.Equal("QZX Ação Á", (await Js("[...CSS.highlights.get('pmvni-busca-atual')][0].toString()")).GetString());
        Assert.True(await OcorrenciaAtualVisivelAsync());
        Assert.Equal("a", (await PesquisarAsync(termo, -1)).GetProperty("ref").GetString());
        Assert.Equal(2, (await PesquisarAsync("QZX AÇÃO Á", 0)).GetProperty("total").GetInt32());
        Assert.Equal(textoAntes, await tela.Documento.TextoPorFolhaAsync());
        Assert.True((await Js("[...document.querySelectorAll('section.folha > .area')].every((area, i) => area.outerHTML === window.folhasAntes[i])")).GetBoolean());
    }

    [Fact]
    public async Task pesquisa_nao_junta_blocos_campos_ocultos_ou_folhas()
    {
        using var a = await AbrirAsync("longo");
        await Js("""
            (() => {
              const areas = document.querySelectorAll('section.folha > .area');
              areas[0].insertAdjacentHTML('beforeend',
                '<p>QZ1</p><p>X</p>' +
                '<p>QZ2<span style="display:block">X</span></p>' +
                '<p>QZ3<pmvni-texto style="display:none">QZX</pmvni-texto>X</p>' +
                '<p>QZ4<span data-pmvni-oculto>QZX</span>X</p>' +
                '<span data-ref="a">QZ5</span><span data-ref="b">X</span>' +
                '<table><tr><td>QZ6</td><td>X</td></tr></table>' +
                '<span>QZ7</span>');
              areas[1].insertAdjacentHTML('afterbegin', '<span>X</span>');
            })()
            """);
        foreach (var termo in new[] { "QZX", "QZ1X", "QZ2X", "QZ3X", "QZ4X", "QZ5X", "QZ6X", "QZ7X" })
            Assert.Equal(0, (await PesquisarAsync(termo, 0)).GetProperty("total").GetInt32());
    }

    [Fact]
    public async Task pesquisa_com_zoom_traz_para_a_tela_as_ocorrencias_dos_dois_lados()
    {
        using var a = await AbrirAsync("curto");
        await tela.Documento.ChamarAsync("definirZoom", new { zoom = 3.0 }, Limite);
        await Js("""
            (() => {
              const area = document.querySelector('section.folha > .area');
              for (const lado of ['right', 'left']) {
                const span = document.createElement('span');
                span.style.cssText = 'position:absolute;top:50px;' + lado + ':0';
                span.textContent = 'QZX321';
                area.append(span);
              }
              window.scrollTo(0, 0);
            })()
            """);
        foreach (var passo in new[] { 0, 1 })
        {
            var r = await PesquisarAsync("QZX321", passo);
            Assert.Equal(2, r.GetProperty("total").GetInt32());
            Assert.True((await Js("""
                (() => {
                  const r = [...CSS.highlights.get('pmvni-busca-atual')][0].getBoundingClientRect();
                  return r.width > 0 && r.left >= 0 && r.right <= document.documentElement.clientWidth;
                })()
                """)).GetBoolean());
        }
    }

    [Fact]
    public async Task pesquisa_refeita_depois_de_recompor_mantem_a_ocorrencia_sem_rolar()
    {
        using var a = await AbrirAsync("longo");
        await PesquisarAsync("verificacao", 0);
        await PesquisarAsync("verificacao", 1);
        var tres = await PesquisarAsync("verificacao", 1);
        Assert.Equal(3, tres.GetProperty("atual").GetInt32());
        var total = tres.GetProperty("total").GetInt32();

        // Recompor troca o documento (o estado da página recomeça) e o host reancora a rolagem; a pesquisa é refeita com a
        // ocorrência atual (3) e não rola: quem manda na rolagem é a âncora do host.
        await tela.Documento.CarregarAsync(a.E.Render, a.E.Config);
        await tela.Documento.AplicarPlanoAsync(a.C.Plano);
        await tela.Documento.ChamarAsync("definirZoom", new { zoom = 1.0 }, Limite);
        await Js("window.scrollTo(0, 1500); 0");
        var yAntes = (await Js("window.scrollY")).GetDouble();
        Assert.Equal(0, (await Js("CSS.highlights.size")).GetInt32());

        var r = await tela.Documento.ChamarAsync("pesquisar", new { termo = "verificacao", passo = 0, atual = 3 }, Limite);

        Assert.Equal(total, r.GetProperty("total").GetInt32());
        Assert.Equal(3, r.GetProperty("atual").GetInt32());
        Assert.Equal(yAntes, (await Js("window.scrollY")).GetDouble());
        Assert.Equal(total, (await Js("CSS.highlights.get('pmvni-busca').size")).GetInt32());
        Assert.Equal(1, (await Js("CSS.highlights.get('pmvni-busca-atual').size")).GetInt32());

        // Uma ocorrência além do total fica na última; "atual" só vale com passo 0 e a partir de 1.
        var alem = await tela.Documento.ChamarAsync("pesquisar", new { termo = "verificacao", passo = 0, atual = total + 50 }, Limite);
        Assert.Equal(total, alem.GetProperty("atual").GetInt32());
        var ex = await Assert.ThrowsAsync<ErroWebException>(() => tela.Documento.ChamarAsync("pesquisar", new { termo = "verificacao", passo = 1, atual = 3 }, Limite));
        Assert.Equal("pesquisa_invalida", ex.Codigo);
        ex = await Assert.ThrowsAsync<ErroWebException>(() => tela.Documento.ChamarAsync("pesquisar", new { termo = "verificacao", passo = 0, atual = 0 }, Limite));
        Assert.Equal("pesquisa_invalida", ex.Codigo);
        await PesquisarAsync("", 0);
    }

    [Fact]
    public async Task pesquisa_invalida_responde_erro()
    {
        using var a = await AbrirAsync("curto");
        var ex = await Assert.ThrowsAsync<ErroWebException>(() => tela.Documento.ChamarAsync("pesquisar", new { termo = 3, passo = 0 }, Limite));
        Assert.Equal("pesquisa_invalida", ex.Codigo);
        ex = await Assert.ThrowsAsync<ErroWebException>(() => tela.Documento.ChamarAsync("pesquisar", new { termo = "a", passo = 2 }, Limite));
        Assert.Equal("pesquisa_invalida", ex.Codigo);
    }

    [Fact]
    public async Task pesquisa_nao_entra_no_pdf()
    {
        using var a = await AbrirAsync("longo");
        var pdfSem = await tela.Documento.ImprimirPdfAsync();
        // No modelo oficial, o número do item e o título ficam em elementos diferentes.
        const string termo = "1 — Item de teste";
        var r = await PesquisarAsync(termo, 0);
        Assert.True(r.GetProperty("total").GetInt32() > 1);
        Assert.Equal(a.Ids[0], r.GetProperty("ref").GetString());
        Assert.Equal(1, (await Js("CSS.highlights.get('pmvni-busca-atual').size")).GetInt32());
        await PesquisarAsync(termo, 1);
        await Js("""
            (() => {
              window.marcadaAntes = [...CSS.highlights.get('pmvni-busca-atual')][0];
              window.semRealcesNaImpressao = false;
              window.addEventListener('beforeprint', () => {
                window.semRealcesNaImpressao = !CSS.highlights.has('pmvni-busca') && !CSS.highlights.has('pmvni-busca-atual');
              }, {once: true});
            })()
            """);
        var pdfCom = await tela.Documento.ImprimirPdfAsync();
        Assert.True((await Js("window.semRealcesNaImpressao")).GetBoolean(), "Os realces da pesquisa chegaram à impressão.");
        Assert.Equal(r.GetProperty("total").GetInt32(), (await Js("CSS.highlights.get('pmvni-busca').size")).GetInt32());
        Assert.True((await Js("CSS.highlights.get('pmvni-busca-atual').has(window.marcadaAntes)")).GetBoolean());

        var iA = InfoPdf.Ler(pdfSem);
        var iB = InfoPdf.Ler(pdfCom);
        Assert.Equal(a.C.Folhas, iA.Paginas);
        Assert.Equal(iA.Paginas, iB.Paginas);
        Assert.Equal(await comp.Documento.TextoPorFolhaAsync(), await tela.Documento.TextoPorFolhaAsync());

        // Página a página, os pixels são os mesmos: o realce só vale em @media screen.
        var dir = Path.Combine(Ambiente.RaizRepositorio(), "tests", "saida", "pesquisa");
        Directory.CreateDirectory(dir);
        var pa = Path.Combine(dir, "sem.pdf");
        var pb = Path.Combine(dir, "com.pdf");
        await File.WriteAllBytesAsync(pa, pdfSem);
        await File.WriteAllBytesAsync(pb, pdfCom);
        using var entradaA = File.OpenRead(pa).AsRandomAccessStream();
        var da = await Windows.Data.Pdf.PdfDocument.LoadFromStreamAsync(entradaA);
        using var entradaB = File.OpenRead(pb).AsRandomAccessStream();
        var db = await Windows.Data.Pdf.PdfDocument.LoadFromStreamAsync(entradaB);
        await ComparacaoDePaginas.ConferirAsync(da, db, pdfSem, pdfCom);

        // E o realce aparece de fato na tela (cor de fundo do ::highlight só em mídia de tela): a regra existe e é de tela.
        var css = (await Js("document.getElementById('pmvni-pesquisa-css').textContent")).GetString()!;
        Assert.StartsWith("\n@media screen", css);
        Assert.DoesNotContain("@media print", css);
        await PesquisarAsync("", 0);
    }

    // ---------- apoio ----------

    sealed record Aberto(ConteudoPacote Pacote, Recompositor Rec, Preparado E, ResultadoComposicao C, IReadOnlyList<string> Ids) : IDisposable
    {
        public void Dispose() => Rec.Dispose();
    }

    async Task<Aberto> AbrirAsync(string caso)
    {
        var caminho = Path.Combine(Ambiente.RaizRepositorio(), "tests", "corpus", caso + ".json");
        var contexto = new ContextoUsuario("teste", () => new DateTimeOffset(2026, 11, 14, 12, 0, 0, TimeSpan.Zero), RandomNumberGenerator.Create());
        var pacote = Importador.Importar(File.ReadAllBytes(caminho), caminho, Modelo, contexto);
        var rec = new Recompositor(pacote, Modelo);
        try
        {
            var e = rec.Preparar(pacote.Projeto);
            var c = await rec.ComporAsync(e, comp);
            await tela.Documento.CarregarAsync(e.Render, e.Config);
            await tela.Documento.AplicarPlanoAsync(c.Plano);
            await tela.Documento.ChamarAsync("definirZoom", new { zoom = 1.0 }, Limite);
            await Js("window.scrollTo(0, 0); 0");
            return new Aberto(pacote, rec, e, c, pacote.Projeto.Itens.Select(i => i.Id).ToList());
        }
        catch
        {
            rec.Dispose();
            throw;
        }
    }

    Task<JsonElement> PesquisarAsync(string termo, int passo) => tela.Documento.ChamarAsync("pesquisar", new { termo, passo }, Limite);

    /// <summary>A ocorrência atual (o único intervalo de pmvni-busca-atual) está dentro da janela.</summary>
    async Task<bool> OcorrenciaAtualVisivelAsync() => (await Js("""
        (() => {
          const r = [...CSS.highlights.get('pmvni-busca-atual')][0].getBoundingClientRect();
          return r.height > 0 && r.top >= 0 && r.bottom <= window.innerHeight;
        })()
        """)).GetBoolean();

    static string Json(object o) => JsonSerializer.Serialize(o);

    async Task<JsonElement> Js(string expressao)
    {
        var r = await tela.CdpAsync("Runtime.evaluate", Json(new { expression = expressao, returnByValue = true, awaitPromise = true }));
        using var doc = JsonDocument.Parse(r);
        if (doc.RootElement.TryGetProperty("exceptionDetails", out var ex)) throw new InvalidOperationException("JS: " + ex.GetRawText());
        var resultado = doc.RootElement.GetProperty("result");
        return resultado.TryGetProperty("value", out var v) ? v.Clone() : default;
    }

    static string Titulo(ItemRevisao it) => ((System.Text.Json.Nodes.JsonValue)it.Campos["titulo"].Original!).GetValue<string>();
}
