using System.Text.Json.Nodes;
using Pmvni.Agentes;
using Pmvni.Composicao;
using Xunit;

namespace Pmvni.Revisao.Testes;

/// <summary>A localização sem imagem ao abrir um pacote (29/11/2026, contrato C2): pacotes REAIS do gerador novo dos dois plugins
/// (<c>tests/corpus/agentes/gerador-*-mapa-nativo-sem-imagem.rpmvni</c>: <c>origem_grafica = "mapa_nativo"</c> sem <c>imagem</c> e
/// <c>obs_mapa</c> só com as linhas) abertos pelo mesmo caminho da sessão (<see cref="Pacote.Ler"/> com o gerador do mapa dos Ajustes)
/// e renderizados no modelo oficial como o Recompositor. Sem pasta QGIS, o mapa cai no aviso embutido e a falta vira Obs. a conferir;
/// o relatório abre sempre.</summary>
public sealed class MapaAusenteTestes
{
    static readonly ModeloCarregado Modelo = ModeloOficial.Carregar();

    const string ObsDasLinhas = "observações do mapa que não entraram no desenho: APP em parte do lote (camada APP)";

    public static TheoryData<string> PacotesDoGerador => new()
    {
        "gerador-claude-mapa-nativo-sem-imagem.rpmvni",
        "gerador-chatgpt-mapa-nativo-sem-imagem.rpmvni",
    };

    static string Corpus(string nome) => Ambiente.Corpus(Path.Combine("agentes", nome));

    /// <summary>Extrai os assets e renderiza o dados.json efetivo como o Recompositor da sessão: em rascunho (o que abre a tela; recusa =
    /// o relatório não abre) e, na conferência final (que só lista pendências na tela), nenhum erro da localização.</summary>
    static ResultadoRender Renderizar(ConteudoPacote c, string pasta)
    {
        c.ExtrairAssets(pasta);
        var json = DadosEfetivos.Gerar(c.Projeto, apresentarContaNominal: true).Json;
        var caminho = Path.Combine(pasta, "dados.json");
        var rascunho = RelatorioRenderer.Renderizar(json, caminho, new OpcoesRender(false, true, ImagensSoNaPasta: true, EditarTextos: true), Modelo);
        if (rascunho.Ok)
            Assert.DoesNotContain(RelatorioRenderer.Renderizar(json, caminho, new OpcoesRender(false, false, ImagensSoNaPasta: true, EditarTextos: true), Modelo).Erros,
                e => e.StartsWith("Localização", StringComparison.Ordinal));
        return rascunho;
    }

    static IEnumerable<string> Conferir(Projeto p) => p.Itens.Select(ObsAConferir.Texto).OfType<string>();

    [Theory]
    [MemberData(nameof(PacotesDoGerador))]
    public void pacote_do_gerador_sem_pasta_qgis_abre_com_o_aviso_embutido_e_conferir(string nome)
    {
        using var pasta = Ambiente.PastaDeTeste("mapa-ausente");
        // O defeito: a localização como veio (sem imagem) é recusada pelo modelo.
        var cru = Pacote.Ler(Corpus(nome), completarMapa: false).Conteudo;
        var locCru = cru.Projeto.Documento["localizacao"]!;
        Assert.Equal("mapa_nativo", locCru["origem_grafica"]!.GetValue<string>());
        Assert.Null(locCru["imagem"]);
        ((JsonObject)locCru).Remove("obs_mapa");   // (o obs_mapa sem posição também derruba o modelo: ver abaixo)
        Assert.Contains(Renderizar(cru, Path.Combine(pasta, "cru")).Erros, e => e.StartsWith("Localização: mapa não encontrado", StringComparison.Ordinal));

        // O caminho da sessão: o gerador dos Ajustes sem pasta QGIS configurada.
        var aberto = Pacote.Ler(Corpus(nome), gerarMapa: OrquestradorAnalise.MapaNativoAoAbrir(null));
        var c = aberto.Conteudo;
        var loc = c.Projeto.Documento["localizacao"]!;
        Assert.Equal(MapaAusente.ChaveDoAviso, loc["imagem"]!.GetValue<string>());
        Assert.Equal(MapaAusente.AvisoPng, c.Assets[MapaAusente.ChaveDoAviso]);
        Assert.Null(loc["origem_grafica"]);
        Assert.Null(loc["obs_mapa"]);
        Assert.Null(loc["sem_mapa"]);   // a feição é conhecida: a janela do mapa pode gerar o mapa depois
        var ajuste = Assert.IsType<AjusteDoMapa>(aberto.MapaCompletado);
        Assert.False(ajuste.MapaGerado);
        Assert.Equal(["mapa de localização ainda não gerado (pasta da base QGIS não configurada); gere pela janela do mapa", ObsDasLinhas], ajuste.Obs);
        var conferir = Assert.Single(Conferir(c.Projeto));
        Assert.All(ajuste.Obs, o => Assert.Contains(o, conferir, StringComparison.Ordinal));

        var r = Renderizar(c, Path.Combine(pasta, "aberto"));
        Assert.True(r.Ok, string.Join("; ", r.Erros));
        Assert.DoesNotContain("mapa de localização ainda não gerado (pasta da base QGIS não configurada)", r.Html,
            StringComparison.Ordinal);

        // Salvo pelo analista: a mudança vai para o arquivo; reaberto, nada se repete.
        var salvo = Path.Combine(pasta, "salvo.rpmvni");
        Pacote.Gravar(salvo, c, null);
        var reaberto = Pacote.Ler(salvo, gerarMapa: OrquestradorAnalise.MapaNativoAoAbrir(null));
        Assert.Null(reaberto.MapaCompletado);
        Assert.Equal(conferir, Assert.Single(Conferir(reaberto.Conteudo.Projeto)));
        Assert.Equal(MapaAusente.ChaveDoAviso, reaberto.Conteudo.Projeto.Documento["localizacao"]!["imagem"]!.GetValue<string>());

        // Sem gerador (despacho, verificador) e com a pasta QGIS fora do alcance: o mesmo aviso, com o motivo.
        Assert.Contains("a base QGIS não foi consultada", Pacote.Ler(Corpus(nome)).MapaCompletado!.Obs[0], StringComparison.Ordinal);
        var foraDoAlcance = Pacote.Ler(Corpus(nome), gerarMapa: OrquestradorAnalise.MapaNativoAoAbrir(Path.Combine(pasta, "base-ausente")));
        Assert.Contains("(pasta da base QGIS fora do alcance)", foraDoAlcance.MapaCompletado!.Obs[0], StringComparison.Ordinal);
        Assert.True(Renderizar(foraDoAlcance.Conteudo, Path.Combine(pasta, "fora")).Ok);
    }

    [Fact]
    public void retomada_sem_base_repoe_o_png_ausente_no_pacote_sem_repetir_a_pendencia()
    {
        using var pasta = Ambiente.PastaDeTeste("mapa-retomada");
        var semBase = OrquestradorAnalise.MapaNativoAoAbrir(null);
        var c = Pacote.Ler(Corpus("gerador-claude-mapa-nativo-sem-imagem.rpmvni"), gerarMapa: semBase).Conteudo;
        c.Projeto.Documento["_conferencia_chatgpt"] = JsonNode.Parse("""{"consulta_qgis":{"resultado":"CONFIRMADO","feicao":1}}""");
        var nota = Assert.Single(Conferir(c.Projeto));
        var imagens = new Dictionary<string, byte[]>(c.Assets);
        Assert.True(imagens.Remove(MapaAusente.ChaveDoAviso));
        var incompleto = Path.Combine(pasta, "incompleto.rpmvni");
        Pacote.Gravar(incompleto, c with { Assets = imagens }, null);

        var recuperado = Pacote.Ler(incompleto, gerarMapa: semBase).Conteudo;
        Assert.Equal(nota, Assert.Single(Conferir(recuperado.Projeto)));
        Assert.Equal(MapaAusente.AvisoPng, recuperado.Assets[MapaAusente.ChaveDoAviso]);
        var salvo = Path.Combine(pasta, "recuperado.rpmvni");
        Pacote.Gravar(salvo, recuperado, null);
        var relido = Pacote.Ler(salvo, completarMapa: false).Conteudo;
        Assert.Equal(MapaAusente.ChaveDoAviso, MapaDoRelatorio.Imagem(relido.Projeto));
        Assert.Equal(MapaAusente.AvisoPng, relido.Assets[MapaAusente.ChaveDoAviso]);
        Assert.Equal(nota, Assert.Single(Conferir(relido.Projeto)));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void retomada_com_mapa_retira_so_o_aviso_automatico_intacto(bool avisoEditado)
    {
        using var pasta = Ambiente.PastaDeTeste("mapa-notas");
        var aberto = Pacote.Ler(Corpus("gerador-chatgpt-mapa-nativo-sem-imagem.rpmvni"), gerarMapa: OrquestradorAnalise.MapaNativoAoAbrir(null));
        var c = aberto.Conteudo;
        c.Projeto.Documento["_conferencia_chatgpt"] = JsonNode.Parse("""{"consulta_qgis":{"resultado":"CANDIDATO","feicao":1}}""");
        var item = Assert.Single(c.Projeto.Itens, i => ObsAConferir.Texto(i) is not null);
        var aviso = aberto.MapaCompletado!.Obs[0];
        var texto = avisoEditado ? aviso.Replace("pasta da base QGIS não configurada", "aguardar o levantamento") : aviso;
        var manual = "Conferir divisa; consultar o croqui";
        item.Outros[ObsAConferir.Campo] = $"{manual}; {texto}; {ObsDasLinhas}";
        var salvo = Path.Combine(pasta, "retomar.rpmvni");
        Pacote.Gravar(salvo, c, null);

        var retomado = Pacote.Ler(salvo, gerarMapa: (JsonObject _, JsonObject _, out string motivo) =>
        {
            motivo = "";
            return ModeloOficial.LerArquivo("exemplo_mapa.png");
        });
        Assert.True(retomado.MapaCompletado!.MapaGerado);
        Assert.Equal(avisoEditado ? $"{manual}; {texto}; {ObsDasLinhas}" : $"{manual}; {ObsDasLinhas}",
            Assert.Single(Conferir(retomado.Conteudo.Projeto)));
        Assert.DoesNotContain("_aviso_pendente_mapa_nativo", System.Text.Encoding.UTF8.GetString(DadosEfetivos.Gerar(c.Projeto).Json));
    }

    [Fact]
    public void mapa_nativo_nao_reaproveita_edificacoes_retiradas_pelo_gerador()
    {
        var p = RelatorioFicticio.Curto().Projeto;
        p.Documento["localizacao"] = JsonNode.Parse("""{"origem_grafica":"mapa_nativo","edificacoes":{"total":"2"}}""");
        var ajuste = MapaAusente.Completar(p, new Dictionary<string, byte[]>(), (JsonObject _, JsonObject loc, out string motivo) =>
        {
            motivo = "";
            loc.Remove("edificacoes");
            return ModeloOficial.LerArquivo("exemplo_mapa.png");
        });
        Assert.True(ajuste?.MapaGerado);
        Assert.Null(p.Documento["localizacao"]!["edificacoes"]);
    }

    [Fact]
    public void assinatura_png_corrompida_nao_confirma_a_geracao_do_mapa()
    {
        var p = RelatorioFicticio.Curto().Projeto;
        p.Documento["localizacao"] = JsonNode.Parse("""{"origem_grafica":"mapa_nativo","edificacoes":{"total":"2"}}""");
        var imagens = new Dictionary<string, byte[]>();
        var ajuste = MapaAusente.Completar(p, imagens, (JsonObject _, JsonObject loc, out string motivo) =>
        {
            motivo = "";
            loc.Remove("edificacoes");
            return [0x89, 0x50, 0x4e, 0x47, 0, 0, 0, 0, 1];
        });
        Assert.False(ajuste?.MapaGerado);
        Assert.Equal(MapaAusente.ChaveDoAviso, MapaDoRelatorio.Imagem(p));
        Assert.Equal("2", p.Documento["localizacao"]!["edificacoes"]!["total"]!.ToString());
        Assert.Equal(MapaAusente.AvisoPng, Assert.Single(imagens).Value);
    }

    [Fact]
    public void gerador_que_lanca_cai_no_aviso_e_o_que_gera_poe_o_mapa()
    {
        using var pasta = Ambiente.PastaDeTeste("mapa-ausente-gerador");
        var nome = "gerador-claude-mapa-nativo-sem-imagem.rpmvni";
        var falhou = Pacote.Ler(Corpus(nome), gerarMapa: (JsonObject _, JsonObject _, out string motivo) => throw new InvalidOperationException("DLL ausente"));
        Assert.Contains("(falha ao gerar o desenho)", falhou.MapaCompletado!.Obs[0], StringComparison.Ordinal);
        Assert.True(Renderizar(falhou.Conteudo, Path.Combine(pasta, "falhou")).Ok);

        var png = ModeloOficial.LerArquivo("exemplo_mapa.png");
        var gerado = Pacote.Ler(Corpus(nome), gerarMapa: (JsonObject _, JsonObject loc, out string motivo) =>
        {
            motivo = "";
            loc["legenda"] = new JsonArray(new JsonObject { ["tipo"] = "lote", ["texto"] = "Lote consultado" });
            return png;
        });
        var loc = gerado.Conteudo.Projeto.Documento["localizacao"]!;
        Assert.Equal(MapaAusente.Chave(png), loc["imagem"]!.GetValue<string>());
        Assert.Single(loc["legenda"]!.AsArray());
        Assert.Equal("mapa_nativo", loc["origem_grafica"]!.GetValue<string>());
        Assert.True(gerado.MapaCompletado!.MapaGerado);
        // 2026-11-29: com o mapa nativo gerado, as linhas do obs_mapa vão desenhadas no quadro do lote (o gerador as recebe): nenhuma Obs.
        Assert.Empty(gerado.MapaCompletado.Obs);
        Assert.Null(loc["obs_mapa"]);
        Assert.True(Renderizar(gerado.Conteudo, Path.Combine(pasta, "gerado")).Ok);
    }

    [Fact]
    public void sem_mapa_sem_imagem_tambem_abre_com_o_aviso()
    {
        using var pasta = Ambiente.PastaDeTeste("mapa-ausente-sem-mapa");
        // Um pacote real reescrito com "sem_mapa" e sem imagem (como a importação deixava sem o PNG do plugin).
        var c = Pacote.Ler(Corpus("gerador-chatgpt-mapa-nativo-sem-imagem.rpmvni"), completarMapa: false).Conteudo;
        var loc = (JsonObject)c.Projeto.Documento["localizacao"]!;
        loc.Remove("origem_grafica");
        loc.Remove("obs_mapa");
        loc["sem_mapa"] = new JsonObject { ["motivo"] = "O lote não foi localizado na base municipal.", ["evidencia"] = "Consulta à base municipal." };
        var semMapa = Path.Combine(pasta, "sem-mapa.rpmvni");
        Pacote.Gravar(semMapa, c, null);
        Assert.Null(Pacote.Ler(semMapa, completarMapa: false).Conteudo.Projeto.Documento["localizacao"]!["imagem"]);

        var aberto = Pacote.Ler(semMapa, gerarMapa: OrquestradorAnalise.MapaNativoAoAbrir(null));
        var lido = aberto.Conteudo.Projeto.Documento["localizacao"]!;
        Assert.Equal(MapaAusente.ChaveDoAviso, lido["imagem"]!.GetValue<string>());
        Assert.NotNull(lido["sem_mapa"]);   // a lacuna registrada pela análise fica
        Assert.Equal(["mapa de localização indisponível (O lote não foi localizado na base municipal); confira a localização do lote"], aberto.MapaCompletado!.Obs);
        var r = Renderizar(aberto.Conteudo, Path.Combine(pasta, "render"));
        Assert.True(r.Ok, string.Join("; ", r.Erros));
    }
}
