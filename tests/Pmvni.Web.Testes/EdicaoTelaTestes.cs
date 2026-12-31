using System.Security.Cryptography;
using System.Text.Json;
using Pmvni.Composicao;
using Pmvni.Composicao.Web;
using Pmvni.Composicao.Web.Ponte;
using Pmvni.Revisao;
using Xunit;
using Xunit.Abstractions;

namespace Pmvni.Web.Testes;

/// <summary>Tarefa 7 da Etapa 2: seleção, campos (data-campo), edição no A4, marcas de revisão fora das folhas, âncora de rolagem,
/// atalhos e menu de contexto, no paginador. WebView2 real; cliques e teclas por CDP (Input.dispatch*). A "tela" é o host que
/// recebe o plano aplicado (como o WebView2 visível do app); o relatório vem do pacote, com os refs de sessão (it_…).</summary>
public sealed class EdicaoTelaTestes : IClassFixture<TelaFixture>
{
    static readonly ModeloCarregado Modelo = ModeloOficial.Carregar();
    static readonly TimeSpan Limite = TimeSpan.FromSeconds(30);
    readonly HostOculto comp, tela;
    readonly ITestOutputHelper saida;

    public EdicaoTelaTestes(TelaFixture f, ITestOutputHelper saida)
    {
        comp = f.Composicao;
        tela = f.Tela;
        this.saida = saida;
    }

    // ---------- marcação dos campos ----------

    [Fact]
    public async Task estado_editor_marca_campos_sem_mudar_texto_nem_medidas()
    {
        using var a = await AbrirAsync("longo");
        var textoAntes = await tela.Documento.TextoPorFolhaAsync();
        var medidasAntes = await MedidasAsync();
        Assert.Equal(0, (await Js("document.querySelectorAll('[data-campo]').length")).GetInt32());

        var r = await EstadoAsync(null, true);
        var marcados = r.GetProperty("camposMarcados").GetInt32();
        Assert.True(marcados >= 300, "campos marcados: " + marcados);
        Assert.Equal(0, r.GetProperty("marcasDesenhadas").GetInt32());
        Assert.Equal(marcados, (await Js("document.querySelectorAll('section.folha [data-campo]').length")).GetInt32());
        Assert.Equal(textoAntes, await tela.Documento.TextoPorFolhaAsync());
        AssertMedidasIguais(medidasAntes, await MedidasAsync());

        // Cada um dos 60 itens tem os 5 campos, só nos pedaços dentro das folhas; o fluxo de medida e o HTML do relatório ficam limpos.
        foreach (var campo in new[] { "titulo", "verificacao", "providencia", "base_legal", "referencia" })
        {
            var refs = await Js($$"""new Set([...document.querySelectorAll('section.folha .card[data-ref] [data-campo="{{campo}}"]')].map(e => e.closest('.card').getAttribute('data-ref'))).size""");
            Assert.Equal(60, refs.GetInt32());
        }
        Assert.Equal(0, (await Js("document.querySelectorAll('div.folha.pmvni-medida [data-campo]').length")).GetInt32());
        Assert.DoesNotContain("data-campo=", a.E.Render.Html);
        Assert.DoesNotContain("data-pmvni", a.E.Render.Html);

        // O título: o texto depois de "ITEM NN — " fica num span; o texto do card não muda.
        var titulo = Titulo(a.Pacote.Projeto.Itens[0]);
        var ct = await Js($$"""(() => { const ct = document.querySelector('section.folha .card[data-ref="{{a.Ids[0]}}"] .ct'); const s = ct.querySelector('span[data-campo="titulo"]'); return { texto: ct.textContent, span: s.textContent, antes: s.previousSibling.textContent }; })()""");
        Assert.Equal("ITEM 01 — " + titulo, ct.GetProperty("texto").GetString());
        Assert.Equal(titulo, ct.GetProperty("span").GetString());
        Assert.Equal(" — ", ct.GetProperty("antes").GetString());

        // Estado repetido não duplica nada; campos desligados desfazem a marcação por inteiro.
        Assert.Equal(marcados, (await EstadoAsync(null, true)).GetProperty("camposMarcados").GetInt32());
        Assert.Equal(textoAntes, await tela.Documento.TextoPorFolhaAsync());
        Assert.Equal(0, (await EstadoAsync(null, false)).GetProperty("camposMarcados").GetInt32());
        Assert.Equal(0, (await Js("document.querySelectorAll('[data-campo]').length")).GetInt32());
        Assert.Equal(textoAntes, await tela.Documento.TextoPorFolhaAsync());
        AssertMedidasIguais(medidasAntes, await MedidasAsync());
        Assert.Equal(" — " + titulo, (await Js($$"""document.querySelector('section.folha .card[data-ref="{{a.Ids[0]}}"] .ct').lastChild.textContent""")).GetString());
        Assert.Equal(1, (await Js($$"""document.querySelector('section.folha .card[data-ref="{{a.Ids[0]}}"] .ct').children.length""")).GetInt32()); // só span.id
    }

    [Fact]
    public async Task estado_editor_invalido_responde_erro()
    {
        using var a = await AbrirAsync("curto");
        var ex = await Assert.ThrowsAsync<ErroWebException>(() => tela.Documento.ChamarAsync("estadoEditor",
            new { selecao = 3, campos = true, marcas = new { visiveis = false, alterados = Array.Empty<string>(), excluidos = Array.Empty<string>() } }, Limite));
        Assert.Equal("estado_invalido", ex.Codigo);
        ex = await Assert.ThrowsAsync<ErroWebException>(() => tela.Documento.ChamarAsync("estadoEditor",
            new { selecao = (string?)null, campos = true, marcas = new { visiveis = true, alterados = Array.Empty<string>(), excluidos = new[] { new { id = "x", rotulo = "01", ancora = "y", lado = "ao lado" } } } }, Limite));
        Assert.Equal("estado_invalido", ex.Codigo);
    }

    // ---------- seleção ----------

    [Fact]
    public async Task clique_no_card_envia_selecionado_com_o_id()
    {
        using var a = await AbrirAsync("longo");
        using var ev = new Eventos(tela.Documento);
        await EstadoAsync(null, true);
        var item = a.Ids[2]; // ITEM 03
        await RolarAsync(item);

        var (x, y) = await PontoDoCampoAsync(item, "verificacao");
        await ClicarAsync(x, y);
        var m = await ev.ProximoAsync("selecionado");
        Assert.StartsWith("evento-", m.Id);
        Assert.Equal(item, m.Dados.GetProperty("ref").GetString());
        Assert.Equal("verificacao", m.Dados.GetProperty("campo").GetString());
        var pedacos = (await Js($$"""document.querySelectorAll('section.folha .card[data-ref="{{item}}"]').length""")).GetInt32();
        Assert.True(pedacos >= 1);
        Assert.Equal(pedacos, (await Js("document.querySelectorAll('[data-pmvni-selecionado]').length")).GetInt32());
        Assert.Equal(pedacos, (await Js($$"""document.querySelectorAll('section.folha .card[data-ref="{{item}}"][data-pmvni-selecionado]').length""")).GetInt32());
        var contorno = await Js($$"""(() => { const c = getComputedStyle(document.querySelector('section.folha .card[data-ref="{{item}}"]')); return c.outlineStyle + ' ' + c.outlineWidth; })()""");
        Assert.Equal("solid 2px", contorno.GetString());

        // O título e a etiqueta de situação: o campo é o do título; fora de campo, null.
        (x, y) = await PontoDoCampoAsync(item, "titulo");
        await ClicarAsync(x, y);
        Assert.Equal("titulo", (await ev.ProximoAsync("selecionado")).Dados.GetProperty("campo").GetString());
        var pilula = await Js($$"""(() => { const r = document.querySelector('section.folha .card[data-ref="{{item}}"] .ch').getBoundingClientRect(); return { x: r.right - 4, y: r.top + r.height / 2 }; })()""");
        await ClicarAsync(pilula.GetProperty("x").GetDouble(), pilula.GetProperty("y").GetDouble());
        var semCampo = await ev.ProximoAsync("selecionado");
        Assert.Equal(item, semCampo.Dados.GetProperty("ref").GetString());
        Assert.Equal(JsonValueKind.Null, semCampo.Dados.GetProperty("campo").ValueKind);

        // Fora de item (a margem cinza): ref nulo e a seleção some.
        await ClicarAsync(3, 300);
        var fora = await ev.ProximoAsync("selecionado");
        Assert.Equal(JsonValueKind.Null, fora.Dados.GetProperty("ref").ValueKind);
        Assert.Equal(JsonValueKind.Null, fora.Dados.GetProperty("campo").ValueKind);
        Assert.Equal(0, (await Js("document.querySelectorAll('[data-pmvni-selecionado]').length")).GetInt32());
        Assert.Empty(tela.Documento.Descartadas);
    }

    [Fact]
    public async Task selecionar_marca_todos_os_pedacos_e_rola()
    {
        using var a = await AbrirAsync("extremos");
        await EstadoAsync(null, true);
        var longo = a.Ids[1]; // a verificação de 9 000 caracteres atravessa folhas
        var r = await tela.Documento.ChamarAsync("selecionar", new { @ref = longo, rolar = true }, Limite);
        Assert.Equal(longo, r.GetProperty("ref").GetString());
        Assert.Equal(JsonValueKind.Null, r.GetProperty("campo").ValueKind);
        var pedacos = (await Js($$"""document.querySelectorAll('section.folha .card[data-ref="{{longo}}"]').length""")).GetInt32();
        Assert.True(pedacos >= 2, "pedaços: " + pedacos);
        Assert.Equal(pedacos, (await Js($$"""document.querySelectorAll('section.folha .card[data-ref="{{longo}}"][data-pmvni-selecionado]').length""")).GetInt32());
        Assert.Equal(pedacos, (await Js("document.querySelectorAll('[data-pmvni-selecionado]').length")).GetInt32());
        var topo = (await Js($$"""document.querySelector('section.folha .card[data-ref="{{longo}}"]').getBoundingClientRect().top""")).GetDouble();
        Assert.InRange(topo, -2, 1400);

        // Troca a seleção por um item de outra folha e limpa.
        await tela.Documento.ChamarAsync("selecionar", new { @ref = a.Ids[0], rolar = false }, Limite);
        Assert.Equal(0, (await Js($$"""document.querySelectorAll('[data-pmvni-selecionado]:not([data-ref="{{a.Ids[0]}}"])').length""")).GetInt32());
        await tela.Documento.ChamarAsync("selecionar", new { @ref = (string?)null, rolar = false }, Limite);
        Assert.Equal(0, (await Js("document.querySelectorAll('[data-pmvni-selecionado]').length")).GetInt32());

        var ex = await Assert.ThrowsAsync<ErroWebException>(() => tela.Documento.ChamarAsync("selecionar", new { @ref = "it_nao_existe", rolar = false }, Limite));
        Assert.Equal("ref_inexistente", ex.Codigo);

        // A seleção também vem no estado do editor.
        await EstadoAsync(a.Ids[3], true);
        Assert.Equal(1, (await Js($$"""document.querySelectorAll('section.folha .card[data-ref="{{a.Ids[3]}}"][data-pmvni-selecionado]').length""")).GetInt32());
    }

    // ---------- edição no A4 ----------

    [Fact]
    public async Task duplo_clique_pede_edicao_e_enter_envia_texto_puro()
    {
        using var a = await AbrirAsync("longo");
        using var ev = new Eventos(tela.Documento);
        await EstadoAsync(null, true);
        var item = a.Ids[2];
        await RolarAsync(item);
        var antes = await TextoDoCampoAsync(item, "verificacao");

        var (x, y) = await PontoDoCampoAsync(item, "verificacao");
        await ClicarAsync(x, y, 2);
        var pedido = await ev.ProximoAsync("pedirEdicao");
        Assert.Equal(item, pedido.Dados.GetProperty("ref").GetString());
        Assert.Equal("verificacao", pedido.Dados.GetProperty("campo").GetString());

        var ini = await tela.Documento.ChamarAsync("editarCampo", new { @ref = item, campo = "verificacao", texto = "Texto A" }, Limite);
        Assert.Equal(item, ini.GetProperty("ref").GetString());
        Assert.Equal("verificacao", ini.GetProperty("campo").GetString());
        Assert.Equal("plaintext-only", (await Js("document.querySelector('[contenteditable]').getAttribute('contenteditable')")).GetString());
        Assert.Equal(1, (await Js("document.querySelectorAll('[contenteditable]').length")).GetInt32());
        Assert.True((await Js("document.activeElement === document.querySelector('[contenteditable]')")).GetBoolean());
        Assert.Equal("Texto A", (await Js("document.querySelector('[contenteditable]').textContent")).GetString());

        ev.Descartar();
        await InserirTextoAsync(" B");
        await TeclaAsync("Enter", "Enter", 13);
        var editar = await ev.ProximoAsync("editar");
        Assert.StartsWith("evento-", editar.Id);
        Assert.Equal(item, editar.Dados.GetProperty("ref").GetString());
        Assert.Equal("verificacao", editar.Dados.GetProperty("campo").GetString());
        Assert.Equal("Texto A B", editar.Dados.GetProperty("texto").GetString());
        Assert.Equal(0, (await Js("document.querySelectorAll('[contenteditable]').length")).GetInt32());
        // Durante a edição nada mais foi ao host além do Enter.
        Assert.False(await ev.HouveAsync("selecionado", 300));
        Assert.False(await ev.HouveAsync("atalho", 100));

        // O host recusou (ou nada mudou) e manda o estado de novo: a tela volta ao texto original.
        await EstadoAsync(null, true);
        Assert.Equal(antes, await TextoDoCampoAsync(item, "verificacao"));
        Assert.Equal(0, (await Js("[...document.querySelectorAll('section.folha [data-campo]')].filter(e => e.style.visibility !== '').length")).GetInt32());
    }

    // ---------- linhas das tabelas (índices, iluminação e ventilação) ----------

    [Fact]
    public async Task linhas_das_tabelas_se_selecionam_e_editam_como_os_itens()
    {
        using var a = await AbrirAsync("longo");
        using var ev = new Eventos(tela.Documento);
        var textoAntes = await TextoPorFolhaNormalizadoAsync();
        var medidasAntes = await MedidasAsync();
        await EstadoAsync(null, true);

        // Cada linha tem o id do bloco e da posição; o texto e a medida das folhas não mudam.
        var ids = await Js("[...new Set([...document.querySelectorAll('section.folha tr[data-pmvni-linha]')].map(e => e.getAttribute('data-pmvni-linha')))].join(',')");
        Assert.Equal(string.Join(",", Enumerable.Range(1, 6).Select(i => $"indices/{i:00}").Concat(Enumerable.Range(1, 12).Select(i => $"ambientes/{i:00}"))), ids.GetString());
        Assert.Equal(textoAntes, await TextoPorFolhaNormalizadoAsync());
        AssertMedidasIguais(medidasAntes, await MedidasAsync());

        string Linha(string id) => $"[...document.querySelectorAll('section.folha tr[data-pmvni-linha=\"{id}\"]')].find(e => !e.closest('[data-pmvni-oculto]'))";
        async Task<string?> Campo(string id, string campo) =>
            (await Js($$"""(() => { const e = {{Linha(id)}}.querySelector('[data-campo="{{campo}}"]'); return e ? e.textContent : null; })()""")).GetString();
        var ind = TabelasRevisao.Original(a.Pacote.Projeto, "indices/02")!;
        Assert.Equal(ind["calculo"]!.GetValue<string>(), await Campo("indices/02", "calculo"));
        Assert.Equal(ind["projeto"]!.GetValue<string>(), await Campo("indices/02", "projeto"));
        Assert.Equal(ind["texto"]!.GetValue<string>(), await Campo("indices/02", "texto"));
        var amb = TabelasRevisao.Original(a.Pacote.Projeto, "ambientes/03")!;
        Assert.Equal(amb["vaos"]![1]!["codigo"]!.GetValue<string>(), await Campo("ambientes/03", "vaos/1/codigo"));
        Assert.Equal(amb["vaos"]![1]!["medidas"]!.GetValue<string>(), await Campo("ambientes/03", "vaos/1/medidas"));
        Assert.Equal(amb["vaos"]![1]!["area"]!.GetValue<string>(), await Campo("ambientes/03", "vaos/1/area"));
        Assert.Equal(amb["vaos"]![0]!["sem_area"]!.GetValue<string>(), await Campo("ambientes/03", "vaos/0/sem_area"));
        Assert.Equal(amb["detalhes"]![1]!.GetValue<string>(), await Campo("ambientes/03", "detalhes/1"));
        Assert.Equal(amb["minimo"]![0]!["texto"]!.GetValue<string>(), await Campo("ambientes/03", "minimo/0/texto"));
        Assert.Equal(amb["textos"]![0]!.GetValue<string>(), await Campo("ambientes/03", "textos/0"));

        // Selecionar pelo host: rola até a linha e a contorna.
        var sel = await tela.Documento.ChamarAsync("selecionar", new { @ref = "indices/02", rolar = true }, Limite);
        Assert.Equal("indices/02", sel.GetProperty("ref").GetString());
        Assert.Equal(1, (await Js("document.querySelectorAll('tr[data-pmvni-selecionado]').length")).GetInt32());

        // Clique na célula: selecionado com o ref da linha e o campo; duplo clique pede a edição.
        var ponto = await Js($$"""(() => { const r = {{Linha("indices/02")}}.querySelector('[data-campo="calculo"]').getClientRects()[0]; return { x: r.left + 10, y: r.top + 6 }; })()""");
        ev.Descartar();
        await ClicarAsync(ponto.GetProperty("x").GetDouble(), ponto.GetProperty("y").GetDouble());
        var m = await ev.ProximoAsync("selecionado");
        Assert.Equal("indices/02", m.Dados.GetProperty("ref").GetString());
        Assert.Equal("calculo", m.Dados.GetProperty("campo").GetString());
        await ClicarAsync(ponto.GetProperty("x").GetDouble(), ponto.GetProperty("y").GetDouble(), 2);
        var pedido = await ev.ProximoAsync("pedirEdicao");
        Assert.Equal("indices/02", pedido.Dados.GetProperty("ref").GetString());
        Assert.Equal("calculo", pedido.Dados.GetProperty("campo").GetString());

        // A etiqueta de situação: a linha, sem campo (o menu de contexto muda a situação).
        var pilula = await Js($$"""(() => { const r = {{Linha("indices/02")}}.querySelector('.pill').getBoundingClientRect(); return { x: r.left + 4, y: r.top + r.height / 2 }; })()""");
        ev.Descartar();
        await ClicarAsync(pilula.GetProperty("x").GetDouble(), pilula.GetProperty("y").GetDouble());
        var semCampo = await ev.ProximoAsync("selecionado");
        Assert.Equal("indices/02", semCampo.Dados.GetProperty("ref").GetString());
        Assert.Equal(JsonValueKind.Null, semCampo.Dados.GetProperty("campo").ValueKind);

        // Edição de parte de um texto ("código • medidas"): só as medidas entram em edição; Enter devolve o texto puro.
        await tela.Documento.ChamarAsync("editarCampo", new { @ref = "ambientes/03", campo = "vaos/1/medidas", texto = "2,00 × 1,70 m" }, Limite);
        Assert.Equal(amb["vaos"]![1]!["codigo"]!.GetValue<string>() + " • 2,00 × 1,70 m",
            (await Js("document.querySelector('[contenteditable]').parentElement.textContent")).GetString());
        ev.Descartar();
        await InserirTextoAsync("!");
        await TeclaAsync("Enter", "Enter", 13);
        var editar = await ev.ProximoAsync("editar");
        Assert.Equal("ambientes/03", editar.Dados.GetProperty("ref").GetString());
        Assert.Equal("vaos/1/medidas", editar.Dados.GetProperty("campo").GetString());
        Assert.Equal("2,00 × 1,70 m!", editar.Dados.GetProperty("texto").GetString());

        // O host manda o estado de novo (sem aplicar): a tela volta ao original; desmarcar devolve o texto corrido.
        await EstadoAsync(null, true);
        Assert.Equal(amb["vaos"]![1]!["medidas"]!.GetValue<string>(), await Campo("ambientes/03", "vaos/1/medidas"));
        await EstadoAsync(null, false);
        Assert.Equal(0, (await Js("document.querySelectorAll('[data-campo], [data-pmvni-envolto]').length")).GetInt32());
        Assert.Equal(textoAntes, await TextoPorFolhaNormalizadoAsync());
        await Js("window.scrollTo(0, 0); 0"); // as medidas são da janela: volta ao topo, como no começo
        AssertMedidasIguais(medidasAntes, await MedidasAsync());

        // Campo inválido para a linha: recusado.
        var ex = await Assert.ThrowsAsync<ErroWebException>(() => tela.Documento.ChamarAsync("editarCampo", new { @ref = "indices/02", campo = "Calculo!", texto = "x" }, Limite));
        Assert.Equal("edicao_invalida", ex.Codigo);
    }

    [Fact]
    public async Task edificacoes_formam_um_grupo_do_titulo_ate_o_bci_mesmo_em_varias_folhas()
    {
        using var a = await AbrirAsync("longo", p =>
        {
            p.Documento["localizacao"]!["edificacoes"] = JsonSerializer.SerializeToNode(new
            {
                linhas = Enumerable.Range(1, 80).Select(n => new
                {
                    numero = n, inscricao = $"0000{n:00}", cadastro = $"Unidade {n}",
                    area_unidade = "20,00 m²", projecao = "10,00 m²", esta = n == 1,
                }),
                total = "Total de 80 unidades", total_area_unidades = "1.600,00 m²", total_projecao = "800,00 m²",
                bci = new[] { new { rotulo = "Pavimentos", valor = "2" } },
            });
        });
        using var ev = new Eventos(tela.Documento);
        var antes = await TextoPorFolhaNormalizadoAsync();
        await EstadoAsync(null, true);
        Assert.Equal(antes, await TextoPorFolhaNormalizadoAsync());

        // A linha final fica em outra folha. Os índices dos campos precisam corresponder ao quadro original.
        var folhas = await Js("""
            (() => {
                const tabelas = [...document.querySelectorAll('section.folha table.tb.edificacoes')].filter(t => t.getClientRects().length);
                document.querySelector('section.folha .sec.edificacoes h2').click();
                const linhas = tabelas.flatMap(t => [...t.tBodies[0].rows]).filter(r => r.getClientRects().length);
                const linha = linhas.find(r => r.cells[0].textContent === '80');
                for (const celula of [...linha.cells].slice(1)) celula.click();
                for (const celula of linhas.at(-1).cells) celula.querySelector('b').click();
                document.querySelector('section.folha table.lft.edificacoes .lfv b').click();
                return new Set(tabelas.map(t => t.closest('section.folha'))).size;
            })()
            """);
        Assert.True(folhas.GetInt32() > 1);
        foreach (var campo in new string?[] { null, "linhas/79/inscricao", "linhas/79/cadastro", "linhas/79/area_unidade",
                     "linhas/79/projecao", "total", "total_area_unidades", "total_projecao", "bci/0/valor" })
        {
            var m = await ev.ProximoAsync("selecionado");
            Assert.Equal("edificacoes/01", m.Dados.GetProperty("ref").GetString());
            Assert.Equal(campo, m.Dados.GetProperty("campo").GetString());
        }
        Assert.True((await Js("""
            [...document.querySelectorAll('section.folha .edificacoes')].filter(e => e.getClientRects().length)
                .every(e => e.hasAttribute('data-pmvni-selecionado'))
            """)).GetBoolean());
    }

    [Fact]
    public async Task texto_que_substitui_a_tabela_de_edificacoes_continua_clicavel()
    {
        using var a = await AbrirAsync("longo", p =>
        {
            p.Documento["localizacao"]!["edificacoes"] = JsonSerializer.SerializeToNode(new { texto = "Não há edificação no lote." });
        });
        using var ev = new Eventos(tela.Documento);
        await EstadoAsync(null, true);
        Assert.Equal(0, (await Js("document.querySelectorAll('section.folha table.edificacoes').length")).GetInt32());
        await Js("document.querySelector('section.folha .sec.edificacoes p').click()");
        var m = await ev.ProximoAsync("selecionado");
        Assert.Equal("edificacoes/01", m.Dados.GetProperty("ref").GetString());
        Assert.Equal("texto", m.Dados.GetProperty("campo").GetString());
    }

    [Fact]
    public async Task pendencia_nominal_nao_desloca_os_textos_editaveis_do_ambiente()
    {
        using var a = await AbrirAsync("longo", p =>
        {
            var ambiente = p.Documento["iluminacao"]!["ambientes"]![2]!;
            foreach (var minimo in ambiente["minimo"]!.AsArray()) minimo!["texto"] = "A confirmar";
            ambiente["textos"] = new System.Text.Json.Nodes.JsonArray("Primeira observação", "Segunda observação");
        });
        using var ev = new Eventos(tela.Documento);
        await EstadoAsync(null, true);
        await Js("""
            (() => {
                const linha = [...document.querySelectorAll('section.folha tr[data-pmvni-linha="ambientes/03"]')]
                    .find(e => !e.closest('[data-pmvni-oculto]'));
                const avisos = [...linha.cells[3].querySelectorAll('.st')];
                avisos.find(e => e.textContent.startsWith('Conta nominal pendente')).click();
                avisos.find(e => e.textContent === 'Primeira observação').click();
                avisos.find(e => e.textContent === 'Segunda observação').click();
            })()
            """);
        var aviso = await ev.ProximoAsync("selecionado");
        Assert.Equal("ambientes/03", aviso.Dados.GetProperty("ref").GetString());
        Assert.Equal(JsonValueKind.Null, aviso.Dados.GetProperty("campo").ValueKind);
        Assert.Equal("textos/0", (await ev.ProximoAsync("selecionado")).Dados.GetProperty("campo").GetString());
        Assert.Equal("textos/1", (await ev.ProximoAsync("selecionado")).Dados.GetProperty("campo").GetString());
    }

    // ---------- indicação de clique e de edição ----------

    [Fact]
    public async Task tudo_o_que_se_clica_mostra_a_indicacao_como_o_item()
    {
        using var a = await AbrirAsync("longo");
        using var ev = new Eventos(tela.Documento);
        var medidasAntes = await MedidasAsync();
        await EstadoAsync(null, true);
        AssertMedidasIguais(medidasAntes, await MedidasAsync());

        const string Estilo = "(e) => { const c = getComputedStyle(e); return c.cursor + '|' + c.outlineStyle + ' ' + c.outlineWidth + ' ' + c.outlineOffset + '|' + c.outlineColor; }";
        async Task<string> EstiloDe(string seletor) => (await Js($"({Estilo})({seletor})")).GetString()!;
        async Task MoverAsync(string seletor)
        {
            await Js($"{seletor}.scrollIntoView({{ block: 'center', behavior: 'instant' }}); 0");
            var p = await Js($"(() => {{ const r = {seletor}.getClientRects()[0]; return {{ x: r.left + Math.min(r.width / 2, 20), y: r.top + Math.min(r.height / 2, 5) }}; }})()");
            await tela.CdpAsync("Input.dispatchMouseEvent", Json(new { type = "mouseMoved", x = p.GetProperty("x").GetDouble(), y = p.GetProperty("y").GetDouble(), button = "none", buttons = 0 }));
        }

        // 2026-12-04: com o modelo da 5.4.6 (commit 2e1721e) o ITEM 03 do corpus longo passou a atravessar as folhas 3 e 4 (o título
        // numa, os campos na outra). O teste usa o pedaço do cartão que tem a verificação, pela posição (os campos somem no somente leitura).
        var cards = $"document.querySelectorAll('section.folha .card[data-ref=\"{a.Ids[2]}\"]')";
        var pedaco = (await Js($"[...{cards}].findIndex(e => e.querySelector('[data-campo=\"verificacao\"]'))")).GetInt32();
        Assert.True(pedaco >= 0, "o ITEM 03 não tem o campo verificação na tela");
        var card = $"{cards}[{pedaco}]";
        const string Figura = "document.querySelector('section.folha .area .fig[data-ref]')";
        const string Linha = "[...document.querySelectorAll('section.folha tr[data-pmvni-linha=\"indices/02\"]')].find(e => !e.closest('[data-pmvni-oculto]'))";
        var celula = $"{Linha}.querySelector('td[data-campo=\"calculo\"]')";
        const string Leve = "rgba(26, 115, 232, 0.45)";

        // Seta de clique em todo bloco clicável: item, figura e linha de tabela (6.1.0: o diagrama saiu do relatório).
        Assert.Equal(0, (await Js("document.querySelectorAll('section.folha svg.dg').length")).GetInt32());
        foreach (var s in new[] { card, Figura, Linha })
            Assert.StartsWith("pointer|", await EstiloDe(s));

        // Sob o mouse: o contorno do item em azul claro (na linha da tabela, por dentro); no campo, o contorno fino arredondado
        // (na célula, por dentro e sem arredondar).
        await MoverAsync(Figura);
        Assert.Equal($"pointer|solid 1px 1px|{Leve}", await EstiloDe(Figura));
        await MoverAsync(celula);
        Assert.Equal($"pointer|solid 1px -1px|{Leve}", await EstiloDe(Linha));
        Assert.Equal("solid 1px -2px|0px", (await Js($"(() => {{ const c = getComputedStyle({celula}); return c.outlineStyle + ' ' + c.outlineWidth + ' ' + c.outlineOffset + '|' + c.borderTopLeftRadius; }})()")).GetString());
        var campo = $"{card}.querySelector('[data-campo=\"verificacao\"]')";
        await MoverAsync(campo);
        Assert.Equal("solid 1px 1px|4px", (await Js($"(() => {{ const c = getComputedStyle({campo}); return c.outlineStyle + ' ' + c.outlineWidth + ' ' + c.outlineOffset + '|' + c.borderTopLeftRadius; }})()")).GetString());
        Assert.Equal($"pointer|solid 1px 1px|{Leve}", await EstiloDe(card));
        await Js("window.scrollTo(0, 0); 0"); // as medidas são da janela: volta ao topo, como no começo
        AssertMedidasIguais(medidasAntes, await MedidasAsync()); // nada disso muda a medida

        // Clique na figura: selecionada com o contorno cheio do item (antes, a figura não ganhava contorno nenhum).
        var figRef = (await Js($"{Figura}.getAttribute('data-ref')")).GetString()!;
        await MoverAsync(Figura);
        var pf = await Js($"(() => {{ const r = {Figura}.getBoundingClientRect(); return {{ x: r.left + 20, y: r.top + 8 }}; }})()");
        ev.Descartar();
        await ClicarAsync(pf.GetProperty("x").GetDouble(), pf.GetProperty("y").GetDouble());
        Assert.Equal(figRef, (await ev.ProximoAsync("selecionado")).Dados.GetProperty("ref").GetString());
        Assert.Equal(1, (await Js("document.querySelectorAll('[data-pmvni-selecionado]').length")).GetInt32());
        Assert.Equal("pointer|solid 2px 1px|rgb(26, 115, 232)", await EstiloDe(Figura));
        Assert.Equal(figRef, (await tela.Documento.ChamarAsync("selecionar", new { @ref = figRef, rolar = true }, Limite)).GetProperty("ref").GetString());

        // No PDF e na impressão, nada aparece.
        await tela.CdpAsync("Emulation.setEmulatedMedia", """{"media":"print"}""");
        try
        {
            Assert.StartsWith("auto|none ", await EstiloDe(Figura));
            Assert.StartsWith("auto|none ", await EstiloDe(card));
        }
        finally { await tela.CdpAsync("Emulation.setEmulatedMedia", """{"media":""}"""); }

        // Durante a edição de um campo, os cliques fora dele não valem: a seta de clique some.
        await tela.Documento.ChamarAsync("editarCampo", new { @ref = a.Ids[2], campo = "verificacao", texto = "x" }, Limite);
        Assert.DoesNotContain("pointer", await EstiloDe(Figura));
        await TeclaAsync("Escape", "Escape", 27);
        await ev.ProximoAsync("edicaoCancelada");
        Assert.StartsWith("pointer|", await EstiloDe(Figura));

        // Somente leitura (campos desligados): os blocos continuam selecionáveis, mas nenhum campo se oferece para edição.
        await EstadoAsync(null, false);
        Assert.Equal(0, (await Js("document.querySelectorAll('section.folha [data-campo]').length")).GetInt32());
        Assert.StartsWith("pointer|", await EstiloDe(card));
        Assert.Empty(tela.Documento.Descartadas);
    }

    [Fact]
    public async Task edicao_do_titulo_mantem_o_prefixo_do_item()
    {
        using var a = await AbrirAsync("curto");
        using var ev = new Eventos(tela.Documento);
        await EstadoAsync(null, true);
        var item = a.Ids[0];
        await tela.Documento.ChamarAsync("editarCampo", new { @ref = item, campo = "titulo", texto = "Novo título" }, Limite);
        Assert.Equal("ITEM 01 — Novo título", (await Js($$"""document.querySelector('section.folha .card[data-ref="{{item}}"] .ct').textContent""")).GetString());
        Assert.Equal("SPAN", (await Js("document.querySelector('[contenteditable]').tagName")).GetString());
        await InserirTextoAsync("!");
        await TeclaAsync("Enter", "Enter", 13);
        var editar = await ev.ProximoAsync("editar");
        Assert.Equal("titulo", editar.Dados.GetProperty("campo").GetString());
        Assert.Equal("Novo título!", editar.Dados.GetProperty("texto").GetString());
    }

    [Fact]
    public async Task esc_cancela_e_restaura()
    {
        using var a = await AbrirAsync("longo");
        using var ev = new Eventos(tela.Documento);
        await EstadoAsync(null, true);
        var item = a.Ids[4];
        var texto0 = await TextoPorFolhaNormalizadoAsync();
        var original = await TextoDoCampoAsync(item, "providencia");

        await tela.Documento.ChamarAsync("editarCampo", new { @ref = item, campo = "providencia", texto = "Rascunho que será descartado" }, Limite);
        await InserirTextoAsync(" mais");
        Assert.Equal("Rascunho que será descartado mais", (await Js("document.querySelector('[contenteditable]').textContent")).GetString());
        await TeclaAsync("Escape", "Escape", 27);
        var cancelada = await ev.ProximoAsync("edicaoCancelada");
        Assert.Equal(item, cancelada.Dados.GetProperty("ref").GetString());
        Assert.Equal("providencia", cancelada.Dados.GetProperty("campo").GetString());
        Assert.Equal(original, await TextoDoCampoAsync(item, "providencia"));
        Assert.Equal(0, (await Js("document.querySelectorAll('[contenteditable]').length")).GetInt32());
        Assert.Equal(0, (await Js("document.querySelectorAll('[data-pmvni-editando]').length")).GetInt32());
        Assert.Equal(texto0, await TextoPorFolhaNormalizadoAsync());
        Assert.False(await ev.HouveAsync("editar", 300));
    }

    [Fact]
    public async Task colar_html_vira_texto_puro()
    {
        using var a = await AbrirAsync("curto");
        using var ev = new Eventos(tela.Documento);
        await EstadoAsync(null, true);
        var item = a.Ids[1];
        await tela.Documento.ChamarAsync("editarCampo", new { @ref = item, campo = "verificacao", texto = "Antes " }, Limite);

        await InserirTextoAsync("<b>x</b>\nlinha");
        Assert.Equal(0, (await Js("document.querySelectorAll('[data-campo] b, [contenteditable] b').length")).GetInt32());

        // Colar HTML da área de transferência: só o texto simples entra, em uma linha.
        var colou = await Js("""
            (() => {
              const el = document.querySelector('[contenteditable]');
              const dt = new DataTransfer();
              dt.setData('text/html', '<i>y</i><img src=x onerror=alert(1)>');
              dt.setData('text/plain', 'y1\r\ny2');
              const e = new ClipboardEvent('paste', { clipboardData: dt, bubbles: true, cancelable: true });
              el.dispatchEvent(e);
              return e.defaultPrevented;
            })()
            """);
        Assert.True(colou.GetBoolean());
        await InserirTextoAsync(" & < > \" ' 😀");
        Assert.Equal(0, (await Js("document.querySelectorAll('[contenteditable] *:not(br)').length")).GetInt32());
        await TeclaAsync("Enter", "Enter", 13);
        var texto = (await ev.ProximoAsync("editar")).Dados.GetProperty("texto").GetString()!;
        Assert.Contains("<b>x</b>", texto);
        Assert.Contains("linha", texto);
        Assert.Contains("y1 y2", texto);
        Assert.Contains("& < > \" ' 😀", texto);
        Assert.DoesNotContain("\n", texto);
        Assert.DoesNotContain("\r", texto);
        Assert.DoesNotContain("<i>", texto);
        Assert.Equal(0, (await Js("document.querySelectorAll('[data-campo] b, [data-campo] i, [data-campo] img').length")).GetInt32());
    }

    [Fact]
    public async Task campo_dividido_edita_no_primeiro_pedaco()
    {
        using var a = await AbrirAsync("extremos");
        using var ev = new Eventos(tela.Documento);
        await EstadoAsync(null, true);
        var item = a.Ids[1];
        var seletor = $$"""section.folha .card[data-ref="{{item}}"] [data-campo="verificacao"]""";
        var originais = (await Js($$"""[...document.querySelectorAll('{{seletor}}')].map(e => e.textContent)""")).EnumerateArray().Select(e => e.GetString()!).ToList();
        Assert.True(originais.Count >= 2, "pedaços da verificação: " + originais.Count);
        Assert.True(originais.Sum(t => t.Length) >= 8000);

        var novo = "NOVO " + new string('x', 9000 - 5);
        await tela.Documento.ChamarAsync("editarCampo", new { @ref = item, campo = "verificacao", texto = novo }, Limite);
        var estado = await Js($$"""
            (() => {
              const todos = [...document.querySelectorAll('{{seletor}}')];
              return { n: todos.length, primeiro: todos[0].textContent.length, editavel: todos[0].hasAttribute('contenteditable'),
                       outrosEditaveis: todos.slice(1).filter(e => e.hasAttribute('contenteditable')).length,
                       ocultos: todos.slice(1).filter(e => getComputedStyle(e).visibility === 'hidden').length,
                       primeiroVisivel: getComputedStyle(todos[0]).visibility,
                       editaveisNoDocumento: document.querySelectorAll('[contenteditable]').length };
            })()
            """);
        Assert.Equal(originais.Count, estado.GetProperty("n").GetInt32());
        Assert.Equal(novo.Length, estado.GetProperty("primeiro").GetInt32());
        Assert.True(estado.GetProperty("editavel").GetBoolean());
        Assert.Equal(0, estado.GetProperty("outrosEditaveis").GetInt32());
        Assert.Equal(originais.Count - 1, estado.GetProperty("ocultos").GetInt32());
        Assert.Equal("visible", estado.GetProperty("primeiroVisivel").GetString());
        Assert.Equal(1, estado.GetProperty("editaveisNoDocumento").GetInt32());

        await TeclaAsync("Escape", "Escape", 27);
        await ev.ProximoAsync("edicaoCancelada");
        var depois = (await Js($$"""[...document.querySelectorAll('{{seletor}}')].map(e => e.textContent)""")).EnumerateArray().Select(e => e.GetString()!).ToList();
        Assert.Equal(originais, depois);
        Assert.Equal(0, (await Js($$"""[...document.querySelectorAll('{{seletor}}')].filter(e => e.style.visibility !== '' || e.hasAttribute('contenteditable')).length""")).GetInt32());
    }

    [Fact]
    public async Task concluir_edicao_devolve_o_texto_ou_sem_edicao()
    {
        using var a = await AbrirAsync("curto");
        await EstadoAsync(null, true);
        var item = a.Ids[0];
        var vazio = await tela.Documento.ChamarAsync("concluirEdicao", new { }, Limite);
        Assert.Empty(vazio.EnumerateObject());

        var ex = await Assert.ThrowsAsync<ErroWebException>(() => tela.Documento.ChamarAsync("editarCampo", new { @ref = "it_nao_existe", campo = "titulo", texto = "x" }, Limite));
        Assert.Equal("campo_inexistente", ex.Codigo);
        ex = await Assert.ThrowsAsync<ErroWebException>(() => tela.Documento.ChamarAsync("editarCampo", new { @ref = item, campo = "situacao", texto = "x" }, Limite));
        Assert.Equal("edicao_invalida", ex.Codigo);

        await tela.Documento.ChamarAsync("editarCampo", new { @ref = item, campo = "base_legal", texto = "Art. 1º" }, Limite);
        await InserirTextoAsync(" e art. 2º");
        var r = await tela.Documento.ChamarAsync("concluirEdicao", new { }, Limite);
        Assert.Equal(item, r.GetProperty("ref").GetString());
        Assert.Equal("base_legal", r.GetProperty("campo").GetString());
        Assert.Equal("Art. 1º e art. 2º", r.GetProperty("texto").GetString());
        Assert.Equal(0, (await Js("document.querySelectorAll('[contenteditable]').length")).GetInt32());
        Assert.Empty((await tela.Documento.ChamarAsync("concluirEdicao", new { }, Limite)).EnumerateObject());
    }

    // ---------- marcas de revisão ----------

    [Fact]
    public async Task marcas_ficam_fora_das_folhas_e_fora_do_pdf()
    {
        using var a = await AbrirAsync("longo");
        using var ev = new Eventos(tela.Documento);
        await EstadoAsync(null, true);
        var textoAntes = await tela.Documento.TextoPorFolhaAsync();
        var pdfAntes = await tela.Documento.ImprimirPdfAsync();
        var infoAntes = InfoPdf.Ler(pdfAntes);

        var alterado = a.Ids[1];
        var ancora = a.Ids[7];
        var excluido = new { id = "it_EXCLUIDO_07", rotulo = "07", ancora, lado = "antes" };
        var r = await EstadoAsync(null, true, Marcas(true, [alterado], [excluido]));
        Assert.Equal(2, r.GetProperty("marcasDesenhadas").GetInt32());

        // Fora das folhas: a camada é filha do <body>, nenhuma marca está dentro de section.folha.
        Assert.Equal(0, (await Js("document.querySelectorAll('section.folha .pmvni-marca').length")).GetInt32());
        Assert.Equal(0, (await Js("document.querySelectorAll('section.folha #pmvni-camada').length")).GetInt32());
        Assert.Equal("BODY", (await Js("document.getElementById('pmvni-camada').parentElement.tagName")).GetString());
        Assert.Equal("ITEM EXCLUÍDO 07", (await Js("document.querySelector('#pmvni-camada .pmvni-marca-excl').textContent")).GetString());
        var pedacos = (await Js($$"""document.querySelectorAll('section.folha .card[data-ref="{{alterado}}"]').length""")).GetInt32();
        Assert.Equal(pedacos, (await Js("document.querySelectorAll('#pmvni-camada .pmvni-marca-traco').length")).GetInt32());

        // O traço azul (3 px) fica à esquerda do pedaço alterado, na margem cinza, com a altura dele.
        var traco = await Js($$"""
            (() => {
              const t = document.querySelector('#pmvni-camada .pmvni-marca-traco').getBoundingClientRect();
              const card = document.querySelector('section.folha .card[data-ref="{{alterado}}"]');
              const c = card.getBoundingClientRect(), f = card.closest('section.folha').getBoundingClientRect();
              return { w: t.width, h: t.height, dh: t.height - c.height, dy: t.top - c.top, direita: t.right, folhaEsq: f.left, cor: getComputedStyle(document.querySelector('#pmvni-camada .pmvni-marca-traco')).backgroundColor };
            })()
            """);
        Assert.InRange(traco.GetProperty("w").GetDouble(), 2.9, 3.1);
        Assert.InRange(traco.GetProperty("dh").GetDouble(), -1, 1);
        Assert.InRange(traco.GetProperty("dy").GetDouble(), -1, 1);
        Assert.True(traco.GetProperty("direita").GetDouble() <= traco.GetProperty("folhaEsq").GetDouble() + 0.01, "o traço deve ficar na margem cinza");

        // O botão fica na margem cinza, na altura do topo do item âncora.
        var botao = await Js($$"""
            (() => {
              const b = document.querySelector('#pmvni-camada .pmvni-marca-excl').getBoundingClientRect();
              const card = document.querySelector('section.folha .card[data-ref="{{ancora}}"]');
              const c = card.getBoundingClientRect(), f = card.closest('section.folha').getBoundingClientRect();
              return { centro: b.top + b.height / 2, topoItem: c.top, direita: b.right, esquerda: b.left, folhaEsq: f.left, h: b.height };
            })()
            """);
        Assert.InRange(botao.GetProperty("centro").GetDouble() - botao.GetProperty("topoItem").GetDouble(), -2, 2);
        Assert.True(botao.GetProperty("direita").GetDouble() <= botao.GetProperty("folhaEsq").GetDouble() + 0.01);
        Assert.True(botao.GetProperty("esquerda").GetDouble() >= 0);

        // A linha vermelha atravessa a folha de lado a lado, na altura onde o item excluído estava; fica na camada (fora
        // das folhas), não recebe cliques e some na impressão junto com a camada.
        var linha = await Js($$"""
            (() => {
              const linhas = document.querySelectorAll('#pmvni-camada .pmvni-marca-linha');
              const l = linhas[0].getBoundingClientRect(), e = getComputedStyle(linhas[0]);
              const card = document.querySelector('section.folha .card[data-ref="{{ancora}}"]');
              const c = card.getBoundingClientRect(), f = card.closest('section.folha').getBoundingClientRect();
              return { n: linhas.length, centro: l.top + l.height / 2, topoItem: c.top, h: l.height, dEsq: l.left - f.left, dDir: l.right - f.right,
                       cor: e.backgroundColor, cliques: e.pointerEvents, dentroDeFolha: !!linhas[0].closest('section.folha') };
            })()
            """);
        Assert.Equal(1, linha.GetProperty("n").GetInt32());
        Assert.InRange(linha.GetProperty("centro").GetDouble() - linha.GetProperty("topoItem").GetDouble(), -2, 2);
        Assert.InRange(linha.GetProperty("h").GetDouble(), 1.9, 2.1);
        Assert.InRange(linha.GetProperty("dEsq").GetDouble(), -0.5, 0.5);
        Assert.InRange(linha.GetProperty("dDir").GetDouble(), -0.5, 0.5);
        Assert.Equal("rgb(196, 43, 28)", linha.GetProperty("cor").GetString());
        Assert.Equal("none", linha.GetProperty("cliques").GetString());
        Assert.False(linha.GetProperty("dentroDeFolha").GetBoolean());

        // Nem a medida, nem o texto, nem o PDF mudam.
        Assert.Equal(textoAntes, await tela.Documento.TextoPorFolhaAsync());
        var pdfDepois = await tela.Documento.ImprimirPdfAsync();
        var infoDepois = InfoPdf.Ler(pdfDepois);
        Assert.Equal(infoAntes.Paginas, infoDepois.Paginas);
        Assert.Equal(a.C.Folhas, infoDepois.Paginas);
        await AssertPaginasIguaisAsync(pdfAntes, pdfDepois, "marcas");

        // O botão leva ao host o id do excluído e o ponto do clique.
        await RolarAsync(ancora);
        var centro = await Js("(() => { const b = document.querySelector('#pmvni-camada .pmvni-marca-excl').getBoundingClientRect(); return { x: b.left + b.width / 2, y: b.top + b.height / 2 }; })()");
        var (cx, cy) = (centro.GetProperty("x").GetDouble(), centro.GetProperty("y").GetDouble());
        await ClicarAsync(cx, cy);
        var clicado = await ev.ProximoAsync("excluidoClicado");
        Assert.StartsWith("evento-", clicado.Id);
        Assert.Equal("it_EXCLUIDO_07", clicado.Dados.GetProperty("id").GetString());
        Assert.InRange(clicado.Dados.GetProperty("x").GetDouble(), cx - 1, cx + 1);
        Assert.InRange(clicado.Dados.GetProperty("y").GetDouble(), cy - 1, cy + 1);
        Assert.False(await ev.HouveAsync("selecionado", 300), "o botão de excluído não é clique em item");

        // "depois": na base do item anterior.
        var depois = new { id = "it_EXCLUIDO_07", rotulo = "07", ancora = a.Ids[6], lado = "depois" };
        await EstadoAsync(null, true, Marcas(true, [], [depois]));
        var base_ = await Js($$"""
            (() => {
              const b = document.querySelector('#pmvni-camada .pmvni-marca-excl').getBoundingClientRect();
              const pedacos = [...document.querySelectorAll('section.folha .card[data-ref="{{a.Ids[6]}}"]')];
              const l = document.querySelector('#pmvni-camada .pmvni-marca-linha').getBoundingClientRect();
              return { centro: b.top + b.height / 2, linha: l.top + l.height / 2, base: pedacos[pedacos.length - 1].getBoundingClientRect().bottom };
            })()
            """);
        Assert.InRange(base_.GetProperty("centro").GetDouble() - base_.GetProperty("base").GetDouble(), -2, 2);
        Assert.InRange(base_.GetProperty("linha").GetDouble() - base_.GetProperty("base").GetDouble(), -2, 2);

        // Marcas desligadas: a camada some e o estado volta ao de antes.
        Assert.Equal(0, (await EstadoAsync(null, true, Marcas(false, [alterado], [excluido]))).GetProperty("marcasDesenhadas").GetInt32());
        Assert.Equal(0, (await Js("document.querySelectorAll('#pmvni-camada, .pmvni-marca').length")).GetInt32());
        Assert.Equal(textoAntes, await tela.Documento.TextoPorFolhaAsync());
    }

    [Fact]
    public async Task marcas_acompanham_o_zoom_e_o_botao_mantem_o_tamanho()
    {
        using var a = await AbrirAsync("longo");
        var alterado = a.Ids[1];
        var ancora = a.Ids[3];
        var excluido = new { id = "it_EXCLUIDO_04", rotulo = "04", ancora, lado = "antes" };
        var outro = new { id = "it_EXCLUIDO_05", rotulo = "05", ancora, lado = "antes" };
        await EstadoAsync(alterado, true, Marcas(true, [alterado], [excluido, outro]));
        double? larguraDoBotao = null;
        foreach (var zoom in new[] { 1.0, 0.5, 0.75, 2.0 })
        {
            await tela.Documento.ChamarAsync("definirZoom", new { zoom }, Limite);
            var m = await Js($$"""
                (() => {
                  const item = document.querySelector('section.folha .card[data-ref="{{alterado}}"]');
                  const card = item.getBoundingClientRect();
                  const t = document.querySelector('#pmvni-camada .pmvni-marca-traco').getBoundingClientRect();
                  const alvo = document.querySelector('section.folha .card[data-ref="{{ancora}}"]');
                  const b = document.querySelector('#pmvni-camada .pmvni-marca-excl').getBoundingClientRect();
                  const botoes = [...document.querySelectorAll('#pmvni-camada .pmvni-marca-excl')];
                  const espaco = botoes[1].getBoundingClientRect().top - b.bottom;
                  const f = alvo.closest('section.folha').getBoundingClientRect();
                  const l = document.querySelector('#pmvni-camada .pmvni-marca-linha').getBoundingClientRect();
                  return { espaco, botoes: botoes.length, selecionado: item.hasAttribute('data-pmvni-selecionado'), dLinha: l.top + l.height / 2 - alvo.getBoundingClientRect().top, alturaLinha: l.height, dLinhaEsq: l.left - f.left, dLinhaDir: l.right - f.right, dTopo: t.top - card.top, dAltura: t.height - card.height, larguraTraco: t.width, direitaTraco: t.right - f.left,
                           dCentro: b.top + b.height / 2 - alvo.getBoundingClientRect().top, direitaBotao: b.right - f.left, larguraBotao: b.width, alturaBotao: b.height };
                })()
                """);
            Assert.Equal(2, m.GetProperty("botoes").GetInt32());
            Assert.True(m.GetProperty("selecionado").GetBoolean());
            Assert.InRange(m.GetProperty("espaco").GetDouble(), 1.8, 2.2);
            Assert.InRange(m.GetProperty("dTopo").GetDouble(), -1, 1);
            Assert.InRange(m.GetProperty("dAltura").GetDouble(), -1.5, 1.5);
            Assert.InRange(m.GetProperty("larguraTraco").GetDouble(), 2.9, 3.1); // 3 px de tela em qualquer zoom
            Assert.True(m.GetProperty("direitaTraco").GetDouble() < 0, $"zoom {zoom}: traço dentro da folha");
            Assert.InRange(m.GetProperty("dCentro").GetDouble(), -1.5, 1.5);
            Assert.InRange(m.GetProperty("dLinha").GetDouble(), -1.5, 1.5);
            Assert.InRange(m.GetProperty("alturaLinha").GetDouble(), 1.9, 2.1); // 2 px de tela em qualquer zoom
            Assert.InRange(m.GetProperty("dLinhaEsq").GetDouble(), -0.5, 0.5);
            Assert.InRange(m.GetProperty("dLinhaDir").GetDouble(), -0.5, 0.5);
            Assert.InRange(m.GetProperty("direitaBotao").GetDouble(), -6.2, -5.8);
            Assert.InRange(m.GetProperty("alturaBotao").GetDouble(), 17.9, 18.1);
            larguraDoBotao ??= m.GetProperty("larguraBotao").GetDouble();
            Assert.InRange(m.GetProperty("larguraBotao").GetDouble(), larguraDoBotao.Value - 0.5, larguraDoBotao.Value + 0.5);
        }
    }

    [Fact]
    public async Task marcas_visiveis_alargam_a_margem_esquerda()
    {
        using var a = await AbrirAsync("curto");
        try
        {
            // Janela estreita: a folha reserva 24 px para a sombra e 72 px à esquerda com marcas.
            await tela.CdpAsync("Emulation.setDeviceMetricsOverride", """{"width":800,"height":1400,"deviceScaleFactor":1,"mobile":false}""");
            await Task.Delay(300);
            await EstadoAsync(null, true, Marcas(false));
            Assert.InRange(await EsquerdaDaFolhaAsync(), 23.5, 24.5);
            await tela.Documento.ChamarAsync("definirZoom", new { ajustar = "largura" }, Limite);
            async Task ConferirMargemDireitaAsync()
            {
                var margem = await Js("document.documentElement.clientWidth - document.querySelector('section.folha').getBoundingClientRect().right");
                Assert.InRange(margem.GetDouble(), 23.5, 24.5);
            }
            await ConferirMargemDireitaAsync();
            await EstadoAsync(null, true, Marcas(true, [a.Ids[0]]));
            Assert.InRange(await EsquerdaDaFolhaAsync(), 71.5, 72.5);
            await ConferirMargemDireitaAsync();
            // Com item excluído, a margem cresce até caber a etiqueta "ITEM EXCLUÍDO NN" inteira, sem sair da janela.
            var excluido = new { id = "it_EXCLUIDO_02", rotulo = "02", ancora = a.Ids[1], lado = "antes" };
            await EstadoAsync(null, true, Marcas(true, [], [excluido]));
            var etiqueta = await Js("(() => { const b = document.querySelector('#pmvni-camada .pmvni-marca-excl').getBoundingClientRect(); return { esquerda: b.left, direita: b.right }; })()");
            Assert.True(etiqueta.GetProperty("esquerda").GetDouble() >= 0, "a etiqueta do excluído deve caber na margem");
            Assert.True(etiqueta.GetProperty("direita").GetDouble() <= await EsquerdaDaFolhaAsync() + 0.01);
            await ConferirMargemDireitaAsync();
            await EstadoAsync(null, true, Marcas(true, [a.Ids[0]]));
            Assert.InRange(await EsquerdaDaFolhaAsync(), 71.5, 72.5);
            await EstadoAsync(null, true, Marcas(false));
            Assert.InRange(await EsquerdaDaFolhaAsync(), 23.5, 24.5);
            await ConferirMargemDireitaAsync();
        }
        finally
        {
            await tela.CdpAsync("Emulation.setDeviceMetricsOverride", """{"width":0,"height":0,"deviceScaleFactor":1,"mobile":false}""");
        }
    }

    // ---------- âncora de rolagem ----------

    [Fact]
    public async Task ancora_restaura_a_rolagem_depois_de_recarregar()
    {
        using var a = await AbrirAsync("longo");
        await EstadoAsync(null, true);
        await RolarAsync(a.Ids[29]); // ITEM 30
        await Js("window.scrollBy(0, 37); 0");
        var scroll0 = (await Js("window.scrollY")).GetDouble();
        var ancora = await tela.Documento.ChamarAsync("obterAncora", new { }, Limite);
        var ref0 = ancora.GetProperty("ref").GetString();
        var desl0 = ancora.GetProperty("deslocamentoPx").GetDouble();
        Assert.False(string.IsNullOrEmpty(ref0));
        Assert.Contains(ref0!, a.Ids);
        saida.WriteLine($"âncora: {ref0}, deslocamento {desl0:0.0} px, rolagem {scroll0:0.0}");

        // Recarrega o documento e aplica o plano: a rolagem volta ao zero e a âncora a restaura.
        await RecarregarAsync(a);
        Assert.Equal(0, (await Js("window.scrollY")).GetDouble(), 1);
        var r = await EstadoAsync(null, true, null, new { @ref = ref0, deslocamentoPx = desl0 });
        Assert.True(r.GetProperty("camposMarcados").GetInt32() >= 300);
        var depois = await tela.Documento.ChamarAsync("obterAncora", new { }, Limite);
        Assert.Equal(ref0, depois.GetProperty("ref").GetString());
        Assert.InRange(Math.Abs(depois.GetProperty("deslocamentoPx").GetDouble() - desl0), 0, 2);
        Assert.InRange(Math.Abs((await Js("window.scrollY")).GetDouble() - scroll0), 0, 2);

        // O deslocamento é em px sem zoom: com outro zoom a âncora cai no mesmo ponto do mesmo item.
        await tela.Documento.ChamarAsync("definirZoom", new { zoom = 0.5 }, Limite);
        await EstadoAsync(null, true, null, new { @ref = ref0, deslocamentoPx = desl0 });
        var emMeio = await tela.Documento.ChamarAsync("obterAncora", new { }, Limite);
        Assert.Equal(ref0, emMeio.GetProperty("ref").GetString());
        Assert.InRange(Math.Abs(emMeio.GetProperty("deslocamentoPx").GetDouble() - desl0), 0, 2);

        // Se a própria seção sair do PDF, a tela volta ao ponto de leitura.
        await RecarregarAsync(a);
        await EstadoAsync(null, true, null, new { @ref = (string?)null, texto = "oculto", deslocamentoPx = 0, y = scroll0 });
        Assert.InRange(Math.Abs((await Js("window.scrollY")).GetDouble() - scroll0), 0, 2);

        // Âncora de um item que não existe mais: ignorada, sem erro.
        await EstadoAsync(null, true, null, new { @ref = "it_sumiu", deslocamentoPx = 5 });
    }

    // ---------- atalhos e menu de contexto ----------

    [Fact]
    public async Task teclado_abre_capa_indice_e_ambiente_pelo_alvo_em_foco()
    {
        using var a = await AbrirAsync("longo");
        using var ev = new Eventos(tela.Documento);
        await EstadoAsync(a.Ids[0], true);
        await TeclaAsync("Tab", "Tab", 9);
        Assert.Equal("capa/01", (await Js("document.activeElement.getAttribute('data-pmvni-alvo')")).GetString());
        await TeclaAsync("Enter", "Enter", 13);
        Assert.Equal("capa/01", (await ev.ProximoAsync("selecionado")).Dados.GetProperty("ref").GetString());
        foreach (var id in new[] { "indices/01", "ambientes/01" })
        {
            var estado = await Js($$"""
                (() => {
                  const alvos = document.querySelectorAll('[data-pmvni-alvo="{{id}}"]');
                  const alvo = alvos[0];
                  alvo.focus();
                  return alvos.length === 1 && alvo.tabIndex === 0 && !!alvo.getAttribute('aria-label') && alvo === document.activeElement;
                })()
                """);
            Assert.True(estado.GetBoolean(), id);
            await TeclaAsync("F2", "F2", 113);
            Assert.Equal(id, (await ev.ProximoAsync("selecionado")).Dados.GetProperty("ref").GetString());
        }
        Assert.DoesNotContain("data-pmvni-alvo", a.E.Render.Html);
    }

    [Fact]
    public async Task atalhos_da_lista_vao_ao_host_e_os_outros_nao()
    {
        using var a = await AbrirAsync("curto");
        using var ev = new Eventos(tela.Documento);
        await EstadoAsync(null, true);
        await Js("window.__dp = []; document.addEventListener('keydown', e => window.__dp.push([e.key, e.ctrlKey, e.altKey, e.shiftKey, e.defaultPrevented])); 0");

        var atalhos = new (string Nome, string Key, string Code, int Vk, int Mods)[]
        {
            ("Ctrl+O", "o", "KeyO", 79, 2), ("Ctrl+I", "i", "KeyI", 73, 2), ("Ctrl+S", "s", "KeyS", 83, 2),
            ("Ctrl+Shift+S", "S", "KeyS", 83, 10), ("Ctrl+E", "e", "KeyE", 69, 2), ("Ctrl+Z", "z", "KeyZ", 90, 2),
            ("Ctrl+Y", "y", "KeyY", 89, 2), ("Ctrl+F", "f", "KeyF", 70, 2), ("Ctrl+P", "p", "KeyP", 80, 2),
            ("Ctrl+F", "k", "KeyK", 75, 2),
            ("Alt+ArrowUp", "ArrowUp", "ArrowUp", 38, 1), ("Alt+ArrowDown", "ArrowDown", "ArrowDown", 40, 1),
            ("Delete", "Delete", "Delete", 46, 0), ("F2", "F2", "F2", 113, 0), ("F6", "F6", "F6", 117, 0),
            ("Ctrl+0", "0", "Digit0", 48, 2), ("Ctrl+Plus", "=", "Equal", 187, 2), ("Ctrl+Plus", "+", "Equal", 187, 10),
            ("Ctrl+Plus", "+", "NumpadAdd", 107, 2), ("Ctrl+Minus", "-", "Minus", 189, 2), ("Ctrl+Minus", "-", "NumpadSubtract", 109, 2),
        };
        foreach (var (nome, key, code, vk, mods) in atalhos)
        {
            await TeclaAsync(key, code, vk, mods);
            var m = await ev.ProximoAsync("atalho");
            Assert.StartsWith("evento-", m.Id);
            Assert.Equal(nome, m.Dados.GetProperty("tecla").GetString());
        }
        var vistos = await Js("window.__dp");
        Assert.Equal(atalhos.Length, vistos.GetArrayLength());
        Assert.All(vistos.EnumerateArray(), v => Assert.True(v[4].GetBoolean(), "preventDefault faltando em " + v));

        // Fora da lista: nada vai ao host e o navegador segue seu caminho.
        ev.Descartar();
        await TeclaAsync("K", "KeyK", 75, 10); // Ctrl+Shift+K
        await TeclaAsync("k", "KeyK", 75, 4);  // Meta+K
        await TeclaAsync("a", "KeyA", 65, 0);
        await TeclaAsync("Delete", "Delete", 46, 2);
        Assert.False(await ev.HouveAsync("atalho", 1000));
        var ultimos = await Js("window.__dp.slice(-4)");
        Assert.All(ultimos.EnumerateArray(), v => Assert.False(v[4].GetBoolean()));

        // Durante a edição, Ctrl+Z / Ctrl+Y e os demais atalhos são do campo: nada vai ao host.
        await tela.Documento.ChamarAsync("editarCampo", new { @ref = a.Ids[0], campo = "titulo", texto = "Abc" }, Limite);
        ev.Descartar();
        await TeclaAsync("z", "KeyZ", 90, 2);
        await TeclaAsync("y", "KeyY", 89, 2);
        await TeclaAsync("s", "KeyS", 83, 2);
        await TeclaAsync("k", "KeyK", 75, 2);
        await TeclaAsync("Delete", "Delete", 46, 0);
        await TeclaAsync("F2", "F2", 113, 0);
        Assert.False(await ev.HouveAsync("atalho", 1000));
        await TeclaAsync("Escape", "Escape", 27);
        await ev.ProximoAsync("edicaoCancelada");
        // E depois da edição os atalhos voltam.
        await TeclaAsync("s", "KeyS", 83, 2);
        Assert.Equal("Ctrl+S", (await ev.ProximoAsync("atalho")).Dados.GetProperty("tecla").GetString());
    }

    [Fact]
    public async Task clique_e_menu_identificam_o_mesmo_texto_do_modelo()
    {
        using var a = await AbrirAsync("longo");
        using var ev = new Eventos(tela.Documento);
        await EstadoAsync(null, true);
        var ponto = await Js("""
            (() => {
              for (const e of document.querySelectorAll('section.folha pmvni-texto[data-texto-modelo]')) {
                if (e.closest('.card,.fig,[data-pmvni-linha]') || !e.textContent.trim()) continue;
                e.scrollIntoView({block:'center'});
                const r = e.getClientRects()[0];
                if (!r || r.width < 10) continue;
                const x = r.left + 5, y = r.top + r.height / 2;
                if (e.contains(document.elementFromPoint(x,y))) return {x, y, chave:e.dataset.textoModelo};
              }
              return null;
            })()
            """);
        Assert.Equal(JsonValueKind.Object, ponto.ValueKind);
        var x = ponto.GetProperty("x").GetDouble();
        var y = ponto.GetProperty("y").GetDouble();
        foreach (var (botao, tipo) in new[] { ("left", "selecionado"), ("right", "menuContexto") })
        {
            await ClicarAsync(x, y, 1, botao);
            var m = await ev.ProximoAsync(tipo);
            Assert.True(m.Dados.TryGetProperty("textoModelo", out var chave), tipo + " perdeu o texto do modelo");
            Assert.Equal(ponto.GetProperty("chave").GetString(), chave.GetString());
        }
    }

    [Fact]
    public async Task botao_direito_envia_menu_de_contexto()
    {
        using var a = await AbrirAsync("longo");
        using var ev = new Eventos(tela.Documento);
        await EstadoAsync(null, true);
        var item = a.Ids[2];
        await RolarAsync(item);

        var (x, y) = await PontoDoCampoAsync(item, "referencia");
        await ClicarAsync(x, y, 1, "right");
        var m = await ev.ProximoAsync("menuContexto");
        Assert.StartsWith("evento-", m.Id);
        Assert.Equal(item, m.Dados.GetProperty("ref").GetString());
        Assert.Equal("referencia", m.Dados.GetProperty("campo").GetString());
        var largura = (await Js("document.documentElement.clientWidth")).GetDouble();
        var altura = (await Js("window.innerHeight")).GetDouble();
        var mx = m.Dados.GetProperty("x").GetDouble();
        var my = m.Dados.GetProperty("y").GetDouble();
        Assert.InRange(mx, 0, largura);
        Assert.InRange(my, 0, altura);
        Assert.InRange(mx, x - 1, x + 1);
        Assert.InRange(my, y - 1, y + 1);
        Assert.True((await Js($$"""document.querySelectorAll('section.folha .card[data-ref="{{item}}"][data-pmvni-selecionado]').length""")).GetInt32() > 0, "o botão direito seleciona o item");

        // Fora de item: ref e campo nulos (o host decide o menu).
        await ClicarAsync(3, 300, 1, "right");
        var fora = await ev.ProximoAsync("menuContexto");
        Assert.Equal(JsonValueKind.Null, fora.Dados.GetProperty("ref").ValueKind);
        Assert.Equal(JsonValueKind.Null, fora.Dados.GetProperty("campo").ValueKind);
    }

    // ---------- apoio ----------

    sealed record Aberto(ConteudoPacote Pacote, Recompositor Rec, Preparado E, ResultadoComposicao C, IReadOnlyList<string> Ids) : IDisposable
    {
        public void Dispose() => Rec.Dispose();
    }

    /// <summary>Recebe os eventos da web (id <c>evento-N</c>) e deixa esperar o próximo de um tipo.</summary>
    sealed class Eventos : IDisposable
    {
        readonly DocumentoWeb doc;
        readonly List<MensagemWeb> todos = new();
        int cursor;

        public Eventos(DocumentoWeb d)
        {
            doc = d;
            doc.Recebida += Ouvir;
        }

        void Ouvir(MensagemWeb m)
        {
            if (m.Id.StartsWith("evento-", StringComparison.Ordinal)) lock (todos) todos.Add(m);
        }

        public async Task<MensagemWeb> ProximoAsync(string tipo, int ms = 10000)
        {
            var fim = DateTime.UtcNow.AddMilliseconds(ms);
            while (true)
            {
                lock (todos)
                    for (var i = cursor; i < todos.Count; i++)
                        if (todos[i].Tipo == tipo) { cursor = i + 1; return todos[i]; }
                if (DateTime.UtcNow >= fim) throw new TimeoutException($"O evento '{tipo}' não chegou em {ms} ms (recebidos: {string.Join(", ", Tipos())}).");
                await Task.Delay(25);
            }
        }

        /// <summary>Espera <paramref name="ms"/> e diz se chegou (desde o último consumo) algum evento do tipo.</summary>
        public async Task<bool> HouveAsync(string tipo, int ms)
        {
            await Task.Delay(ms);
            lock (todos) return todos.Skip(cursor).Any(m => m.Tipo == tipo);
        }

        /// <summary>Esquece o que já chegou.</summary>
        public void Descartar() { lock (todos) cursor = todos.Count; }

        IEnumerable<string> Tipos() { lock (todos) return todos.Select(m => m.Tipo).ToList(); }

        public void Dispose() => doc.Recebida -= Ouvir;
    }

    async Task<Aberto> AbrirAsync(string caso, Action<Projeto>? preparar = null)
    {
        var pacote = Importar(caso);
        preparar?.Invoke(pacote.Projeto);
        var rec = new Recompositor(pacote, Modelo);
        try
        {
            var e = rec.Preparar(pacote.Projeto);
            var c = await rec.ComporAsync(e, comp);
            await tela.Documento.CarregarAsync(e.Render, e.Config);
            await tela.Documento.AplicarPlanoAsync(c.Plano);
            await tela.CdpAsync("Emulation.setFocusEmulationEnabled", """{"enabled":true}""");
            await tela.Documento.ChamarAsync("definirZoom", new { zoom = 1.0 }, Limite);
            await Js("window.scrollTo(0, 0); 0");
            await GarantirTecladoAsync();
            return new Aberto(pacote, rec, e, c, pacote.Projeto.Itens.Select(i => i.Id).ToList());
        }
        catch
        {
            rec.Dispose();
            throw;
        }
    }

    async Task RecarregarAsync(Aberto a)
    {
        await tela.Documento.CarregarAsync(a.E.Render, a.E.Config);
        await tela.Documento.AplicarPlanoAsync(a.C.Plano);
        await tela.Documento.ChamarAsync("definirZoom", new { zoom = 1.0 }, Limite);
        await GarantirTecladoAsync();
    }

    static object Marcas(bool visiveis, string[]? alterados = null, object[]? excluidos = null) =>
        new { visiveis, alterados = alterados ?? [], excluidos = excluidos ?? [] };

    Task<JsonElement> EstadoAsync(string? selecao, bool campos, object? marcas = null, object? ancora = null)
    {
        var dados = new Dictionary<string, object?>
        {
            ["selecao"] = selecao, ["campos"] = campos, ["marcas"] = marcas ?? Marcas(false),
        };
        if (ancora is not null) dados["ancora"] = ancora;
        return tela.Documento.ChamarAsync("estadoEditor", dados, Limite);
    }

    Task RolarAsync(string @ref) => tela.Documento.ChamarAsync("rolarPara", new { @ref }, Limite);

    async Task<double> EsquerdaDaFolhaAsync() =>
        (await Js("document.querySelector('section.folha').getBoundingClientRect().left")).GetDouble();

    async Task<(double X, double Y)> PontoDoCampoAsync(string id, string campo, int pedaco = 0)
    {
        var p = await Js($$"""
            (() => {
              const e = [...document.querySelectorAll('section.folha .card[data-ref="{{id}}"] [data-campo="{{campo}}"]')][{{pedaco}}];
              const r = e.getClientRects()[0];
              return { x: r.left + Math.min(r.width / 2, 40), y: r.top + Math.min(r.height / 2, 6) };
            })()
            """);
        return (p.GetProperty("x").GetDouble(), p.GetProperty("y").GetDouble());
    }

    async Task<string> TextoDoCampoAsync(string id, string campo) =>
        (await Js($$"""[...document.querySelectorAll('section.folha .card[data-ref="{{id}}"] [data-campo="{{campo}}"]')].map(e => e.textContent).join('|')""")).GetString()!;

    async Task<string> TextoPorFolhaNormalizadoAsync() => string.Join("\n", await tela.Documento.TextoPorFolhaAsync());

    /// <summary>Retângulos de tudo o que fica direto na área de cada folha (as medidas da paginação).</summary>
    async Task<double[][]> MedidasAsync() =>
        JsonSerializer.Deserialize<double[][]>((await Js("""
            [...document.querySelectorAll('section.folha .area > *')].map(e => { const r = e.getBoundingClientRect(); return [r.x, r.y, r.width, r.height]; })
            """)).GetRawText())!;

    static void AssertMedidasIguais(double[][] esperado, double[][] atual)
    {
        Assert.Equal(esperado.Length, atual.Length);
        for (var i = 0; i < esperado.Length; i++)
            for (var j = 0; j < 4; j++)
                Assert.True(Math.Abs(esperado[i][j] - atual[i][j]) <= 0.01, $"medida {i}/{j}: {esperado[i][j]} x {atual[i][j]}");
    }

    async Task ClicarAsync(double x, double y, int cliques = 1, string botao = "left")
    {
        var mask = botao == "right" ? 2 : 1;
        await tela.CdpAsync("Input.dispatchMouseEvent", Json(new { type = "mouseMoved", x, y, button = "none", buttons = 0 }));
        for (var n = 1; n <= cliques; n++)
        {
            await tela.CdpAsync("Input.dispatchMouseEvent", Json(new { type = "mousePressed", x, y, button = botao, buttons = mask, clickCount = n }));
            await tela.CdpAsync("Input.dispatchMouseEvent", Json(new { type = "mouseReleased", x, y, button = botao, buttons = 0, clickCount = n }));
        }
    }

    /// <summary>Logo depois de carregar, a primeira tecla às vezes não chega à página do host oculto (o teclado ainda não chegou a
    /// ela): manda Shift (fora da lista de atalhos, sem efeito) até a página registrar um keydown. Falha claramente se não chegar.</summary>
    async Task GarantirTecladoAsync()
    {
        await Js("window.__teclado = 0; window.__ouvirTeclado = () => window.__teclado++; window.addEventListener('keydown', window.__ouvirTeclado, true); 0");
        for (var i = 0; i < 40 && (await Js("window.__teclado")).GetInt32() == 0; i++)
        {
            await TeclaAsync("Shift", "ShiftLeft", 16);
            await Task.Delay(50);
        }
        var chegou = (await Js("window.__teclado")).GetInt32() > 0;
        await Js("window.removeEventListener('keydown', window.__ouvirTeclado, true); 0");
        Assert.True(chegou, "O teclado não chegou à página (40 tentativas com Shift).");
    }

    async Task TeclaAsync(string key, string code, int vk, int modificadores = 0)
    {
        await tela.CdpAsync("Input.dispatchKeyEvent", Json(new { type = "rawKeyDown", key, code, windowsVirtualKeyCode = vk, nativeVirtualKeyCode = vk, modifiers = modificadores }));
        await tela.CdpAsync("Input.dispatchKeyEvent", Json(new { type = "keyUp", key, code, windowsVirtualKeyCode = vk, nativeVirtualKeyCode = vk, modifiers = modificadores }));
    }

    Task InserirTextoAsync(string texto) => tela.CdpAsync("Input.insertText", Json(new { text = texto }));

    static string Json(object o) => JsonSerializer.Serialize(o);

    async Task<JsonElement> Js(string expressao)
    {
        var r = await tela.CdpAsync("Runtime.evaluate", Json(new { expression = expressao, returnByValue = true, awaitPromise = true }));
        using var doc = JsonDocument.Parse(r);
        if (doc.RootElement.TryGetProperty("exceptionDetails", out var ex)) throw new InvalidOperationException("JS: " + ex.GetRawText());
        var resultado = doc.RootElement.GetProperty("result");
        return resultado.TryGetProperty("value", out var v) ? v.Clone() : default;
    }

    async Task AssertPaginasIguaisAsync(byte[] a, byte[] b, string nome)
    {
        var dir = Path.Combine(Ambiente.RaizRepositorio(), "tests", "saida", "edicao");
        Directory.CreateDirectory(dir);
        var pa = Path.Combine(dir, nome + "-antes.pdf");
        var pb = Path.Combine(dir, nome + "-depois.pdf");
        await File.WriteAllBytesAsync(pa, a);
        await File.WriteAllBytesAsync(pb, b);
        using var entradaA = File.OpenRead(pa).AsRandomAccessStream();
        using var entradaB = File.OpenRead(pb).AsRandomAccessStream();
        var da = await Windows.Data.Pdf.PdfDocument.LoadFromStreamAsync(entradaA);
        var db = await Windows.Data.Pdf.PdfDocument.LoadFromStreamAsync(entradaB);
        await ComparacaoDePaginas.ConferirAsync(da, db, a, b);
    }

    static string CaminhoCorpus(string caso) => Path.Combine(Ambiente.RaizRepositorio(), "tests", "corpus", caso + ".json");

    static ContextoUsuario Contexto() =>
        new("teste", () => new DateTimeOffset(2026, 11, 14, 12, 0, 0, TimeSpan.Zero), RandomNumberGenerator.Create());

    static ConteudoPacote Importar(string caso)
    {
        var caminho = CaminhoCorpus(caso);
        return Importador.Importar(File.ReadAllBytes(caminho), caminho, Modelo, Contexto());
    }

    static string Titulo(ItemRevisao it) => ((System.Text.Json.Nodes.JsonValue)it.Campos["titulo"].Original!).GetValue<string>();
}
