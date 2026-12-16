using System.Text.Json.Nodes;
using Pmvni.Composicao;
using Xunit;

namespace Pmvni.Revisao.Testes;

/// <summary>Tarefa 8 (docs/esbocos-janela/10-mapa.png): a localização vira a linha <c>localizacao/01</c> (situação da identificação e texto
/// da seção) e o mapa novo do QGIS entra por <see cref="TrocarMapa"/> (imagem, legenda e ficha juntas, um Desfazer). O documento recebido
/// nunca muda; as linhas da ficha se tiram do relatório pela visibilidade do campo (pelo rótulo).</summary>
public class MapaDoRelatorioTestes
{
    private static readonly ModeloCarregado Modelo = ModeloOficial.Carregar();
    const string Loc = MapaDoRelatorio.Linha;

    private static ConteudoPacote Importar(string caso = "longo")
    {
        var caminho = Ambiente.Corpus(caso + ".json");
        return Importador.Importar(File.ReadAllBytes(caminho), caminho, Modelo, Ambiente.Contexto());
    }

    private static SessaoRevisao Sessao(ConteudoPacote c) => new(c.Projeto, c.Historico, Ambiente.Contexto());

    private static JsonObject Gerado(Projeto p) => JsonFiel.Ler(DadosEfetivos.Gerar(p).Json);

    const string ImagemNova = "assets/" + "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef" + ".png";

    static JsonObject MapaNovo(Projeto p, string rotulo = "Inscrição", string valor = "01050280146001") => MapaDoRelatorio.Novo(ImagemNova,
        new JsonArray { new JsonObject { ["tipo"] = "lote", ["texto"] = "Lote do projeto" } },
        MapaDoRelatorio.Mesclar(new JsonArray
        {
            new JsonObject { ["grupo"] = "Identificação", ["rotulo"] = rotulo, ["valor"] = valor },
            new JsonObject { ["grupo"] = "Identificação", ["rotulo"] = "Lote / quadra", ["valor"] = "18-A / 07" },
            new JsonObject { ["grupo"] = "Zona e condicionantes", ["rotulo"] = "Zona (2025)", ["valor"] = "ZRE" },
        }, MapaDoRelatorio.Dados(p)),
        new JsonObject { ["quadro"] = new JsonArray("Inscricao", "Zoneamento") }, "Base municipal: Lotes. SIRGAS.");

    [Fact]
    public void a_localizacao_e_uma_linha_com_situacao_e_o_texto_da_secao()
    {
        var p = Importar().Projeto;
        Assert.True(TabelasRevisao.Existe(p, Loc));
        Assert.Contains(Loc, TabelasRevisao.Ids(p));
        // 6.1.0: além do texto da seção, o valor de cada linha da ficha ("Dados do imóvel") é editável em dados/N/valor.
        var caminhos = TabelasRevisao.Caminhos(TabelasRevisao.Original(p, Loc)!);
        Assert.Equal("texto", caminhos[0]);
        Assert.Equal(1 + MapaDoRelatorio.Dados(p).Count, caminhos.Count);
        Assert.Equal(MapaDoRelatorio.CampoDoValor(0), caminhos[1]);
        Assert.Equal("A_CONFIRMAR", TabelasRevisao.SituacaoOriginal(p, Loc));
        Assert.Equal("LOCALIZAÇÃO", TabelasRevisao.Rotulo(Loc));
        Assert.False(TabelasRevisao.Existe(Importar("curto").Projeto, Loc));   // sem localização no relatório, sem linha
        Assert.Equal(4, MapaDoRelatorio.Legenda(p).Count);
        Assert.Equal(16, MapaDoRelatorio.Dados(p).Count);
        Assert.StartsWith("assets/", MapaDoRelatorio.Imagem(p));
    }

    [Fact]
    public void situacao_da_identificacao_aceita_as_do_kit()
    {
        var s = Sessao(Importar());
        s.Aplicar(new DefinirSituacao(Loc, "CONFIRMADO"));
        Assert.Equal("CONFIRMADO", Gerado(s.Projeto)["localizacao"]!["situacao"]!.GetValue<string>());
        // O kit (SIT_LOCAL) só tem Confirmado e A confirmar: "Divergente" fica desligado no menu, com o motivo.
        Assert.Throws<ComandoRecusadoException>(() => s.Aplicar(new DefinirSituacao(Loc, "DIVERGENCIA")));
        Assert.Throws<ComandoRecusadoException>(() => s.Aplicar(new DefinirSituacao(Loc, "CONTA_CONFERE")));
        Assert.Throws<ComandoRecusadoException>(() => s.Aplicar(new DefinirVeredito(Loc, Veredito.Aceitar, "motivo")));
        s.Aplicar(new DefinirSituacao(Loc, "A_CONFIRMAR"));
        Assert.False(s.Projeto.Linhas.ContainsKey(Loc));   // voltou à original: sem revisão
        Assert.Equal(["CONFIRMADO", "A_CONFIRMAR"], MapaDoRelatorio.Situacoes.Select(x => x.Codigo));
    }

    [Fact]
    public void caminho_incompleto_e_linha_invalida_nao_interrompem_a_leitura_da_ficha()
    {
        var p = RelatorioFicticio.Curto().Projeto;
        p.Documento["localizacao"] = JsonNode.Parse("""{"dados":["linha sem campos",{"rotulo":"Lote","grupo":"Cadastro","valor":"A"}]}""");
        Assert.Null(MapaDoRelatorio.IndiceDoValor("dados/valor"));
        Assert.Null(MapaDoRelatorio.IndiceDoValor("dados//valor"));
        Assert.Null(MapaDoRelatorio.RotuloDoValor(p, "dados/0/valor"));
        Assert.Equal("", MapaDoRelatorio.GrupoDoValor(p, "dados/0/valor"));
        Assert.Equal("Lote", MapaDoRelatorio.RotuloDoValor(p, "dados/1/valor"));
        Assert.Equal("Cadastro", MapaDoRelatorio.GrupoDoValor(p, "dados/1/valor"));
    }

    [Fact]
    public void valores_da_ficha_se_editam_e_seguem_o_mapa_refeito()
    {
        // 6.1.0 ("Dados do imóvel"): o valor de cada linha da ficha é texto editável (dados/N/valor) com o DefinirCampo de sempre.
        var s = Sessao(Importar());
        var documento = s.Projeto.Documento.DeepClone();
        var campo = MapaDoRelatorio.CampoDoValor(1);
        Assert.Equal(1, MapaDoRelatorio.IndiceDoValor(campo));
        Assert.Null(MapaDoRelatorio.IndiceDoValor("dados/Lote / quadra"));
        Assert.Null(MapaDoRelatorio.IndiceDoValor("texto"));
        Assert.Equal("Dado 2", MapaDoRelatorio.RotuloDoValor(s.Projeto, campo));
        Assert.Equal("Identificação", MapaDoRelatorio.GrupoDoValor(s.Projeto, campo));
        Assert.Equal("Dado 2 da ficha do imóvel", TabelasRevisao.NomeDoCampo(campo));
        s.Aplicar(new DefinirCampo(Loc, campo, "1.000,00 m²"));
        Assert.Equal("1.000,00 m²", TabelasRevisao.TextoEfetivo(s.Projeto, Loc, campo));
        Assert.Equal("1.000,00 m²", Gerado(s.Projeto)["localizacao"]!["dados"]![1]!["valor"]!.GetValue<string>());
        Assert.Equal("Dado 2", Gerado(s.Projeto)["localizacao"]!["dados"]![1]!["rotulo"]!.GetValue<string>());
        Assert.True(JsonNode.DeepEquals(documento, s.Projeto.Documento));
        // A troca direta também mantém a edição no dado de origem.
        var original = MapaDoRelatorio.Dados(s.Projeto)[1]!["valor"]!.ToString();
        s.Aplicar(new TrocarMapa(Loc, MapaNovo(s.Projeto)));
        Assert.Equal("Dado 2", MapaDoRelatorio.RotuloDoValor(s.Projeto, campo));
        Assert.Equal("1.000,00 m²", Gerado(s.Projeto)["localizacao"]!["dados"]![1]!["valor"]!.GetValue<string>());
        // Restaurar o campo volta ao valor da base.
        s.Aplicar(new RestaurarCampo(Loc, campo));
        Assert.Equal(original, Gerado(s.Projeto)["localizacao"]!["dados"]![1]!["valor"]!.GetValue<string>());
        // Vazio continua recusado, como todo texto de tabela.
        Assert.Throws<ComandoRecusadoException>(() => s.Aplicar(new DefinirCampo(Loc, campo, "  ")));
    }

    [Fact]
    public void texto_da_secao_se_edita_e_o_documento_nao_muda()
    {
        var s = Sessao(Importar());
        var documento = s.Projeto.Documento.DeepClone();
        s.Aplicar(new DefinirCampo(Loc, "texto", "A matrícula e o BCI identificam o mesmo lote."));
        Assert.Equal("A matrícula e o BCI identificam o mesmo lote.", Gerado(s.Projeto)["localizacao"]!["texto"]!.GetValue<string>());
        Assert.True(JsonNode.DeepEquals(documento, s.Projeto.Documento));
        Assert.Throws<ComandoRecusadoException>(() => s.Aplicar(new DefinirCampo(Loc, "fonte", "outra")));
        // A marca "aparece no relatório" da caixa do texto tira o texto da seção.
        s.Aplicar(new DefinirVisibilidadeDoCampo(Loc, "texto", false));
        Assert.Contains("localizacao/texto", Gerado(s.Projeto)["_campos_ocultos"]!.AsArray().Select(x => x!.GetValue<string>()));
    }

    [Fact]
    public void trocar_o_mapa_e_um_desfazer_e_volta_byte_a_byte()
    {
        var s = Sessao(Importar());
        var antes = DadosEfetivos.Gerar(s.Projeto).Json;
        var lote = new Lote(Loc, [new TrocarMapa(Loc, MapaNovo(s.Projeto)), new DefinirSituacao(Loc, "CONFIRMADO")], "Mapa atualizado do QGIS");
        Assert.NotNull(s.Aplicar(lote));
        var g = Gerado(s.Projeto)["localizacao"]!;
        Assert.Equal(ImagemNova, g["imagem"]!.GetValue<string>());
        Assert.Single(g["legenda"]!.AsArray());
        Assert.Equal("01050280146001", g["dados"]!.AsArray()[0]!["valor"]!.GetValue<string>());
        Assert.Equal(3 + 16, g["dados"]!.AsArray().Count);   // as linhas das peças (rótulos que a base não tem) ficam
        Assert.Equal("Base municipal: Lotes. SIRGAS.", g["fonte"]!.GetValue<string>());
        Assert.Equal("CONFIRMADO", g["situacao"]!.GetValue<string>());
        Assert.Equal(ImagemNova, MapaDoRelatorio.Imagem(s.Projeto));
        Assert.Equal(["Inscricao", "Zoneamento"], MapaDoRelatorio.Opcoes(s.Projeto)!["quadro"]!.AsArray().Select(x => x!.GetValue<string>()));
        Assert.True(TabelasRevisao.Revisada(s.Projeto, Loc) || s.Projeto.Mapa is not null);

        s.Desfazer();
        Assert.Null(s.Projeto.Mapa);
        Assert.Equal(antes, DadosEfetivos.Gerar(s.Projeto).Json);
        s.Refazer();
        Assert.Equal(ImagemNova, MapaDoRelatorio.Imagem(s.Projeto));
        // O mesmo mapa outra vez não muda nada (nada é registrado).
        Assert.Null(s.Aplicar(new TrocarMapa(Loc, (JsonObject)s.Projeto.Mapa!.DeepClone())));
        // Voltar ao mapa recebido: TrocarMapa sem mapa.
        var recebida = s.Projeto.Documento["localizacao"]!["imagem"]!.GetValue<string>();
        s.Aplicar(new TrocarMapa(Loc, null));
        Assert.Null(s.Projeto.Mapa);
        Assert.Equal(recebida, Gerado(s.Projeto)["localizacao"]!["imagem"]!.GetValue<string>());
        Assert.Equal("CONFIRMADO", Gerado(s.Projeto)["localizacao"]!["situacao"]!.GetValue<string>());   // a situação é outra revisão
    }

    [Fact]
    public void o_mapa_novo_tira_as_observacoes_postas_sobre_a_imagem_recebida()
    {
        var c = Importar();
        c.Projeto.Documento["localizacao"]!["obs_mapa"] = new JsonObject { ["x_pct"] = 2 };
        c.Projeto.Documento["localizacao"]!["legenda_na_imagem"] = true;
        var s = Sessao(c);
        Assert.NotNull(Gerado(s.Projeto)["localizacao"]!["obs_mapa"]);
        s.Aplicar(new TrocarMapa(Loc, MapaNovo(s.Projeto)));
        Assert.Null(Gerado(s.Projeto)["localizacao"]!["obs_mapa"]);
        Assert.Null(Gerado(s.Projeto)["localizacao"]!["legenda_na_imagem"]);
        Assert.NotNull(s.Projeto.Documento["localizacao"]!["obs_mapa"]);   // o recebido não muda
    }

    [Fact]
    public void mapa_invalido_e_recusado_sem_mudar_nada()
    {
        var s = Sessao(Importar());
        var bom = MapaNovo(s.Projeto);
        JsonObject Com(string chave, JsonNode? valor) { var m = (JsonObject)bom.DeepClone(); m[chave] = valor; return m; }
        Assert.Throws<ComandoRecusadoException>(() => s.Aplicar(new TrocarMapa(Loc, Com("imagem", "C:/x.png"))));
        Assert.Throws<ComandoRecusadoException>(() => s.Aplicar(new TrocarMapa(Loc, Com("imagem", "assets/../x.png"))));
        Assert.Throws<ComandoRecusadoException>(() => s.Aplicar(new TrocarMapa(Loc, Com("legenda", "lote"))));
        Assert.Throws<ComandoRecusadoException>(() => s.Aplicar(new TrocarMapa(Loc, Com("dados", new JsonArray { new JsonObject { ["rotulo"] = "a", ["valor"] = "b" } }))));
        Assert.Throws<ComandoRecusadoException>(() => s.Aplicar(new TrocarMapa(Loc, Com("dados", new JsonArray { "a", "b", "c" }))));
        Assert.Throws<ComandoRecusadoException>(() => s.Aplicar(new TrocarMapa("indices/01", bom)));
        Assert.Null(s.Aplicar(new TrocarMapa(Loc, null)));   // já é o recebido
        Assert.Null(s.Projeto.Mapa);
        Assert.False(s.PodeDesfazer);
        var semLocalizacao = Sessao(Importar("curto"));
        Assert.Throws<ComandoRecusadoException>(() => semLocalizacao.Aplicar(new TrocarMapa(Loc, bom)));
    }

    [Fact]
    public void mesclar_troca_as_linhas_da_base_e_guarda_as_das_pecas()
    {
        var anteriores = new JsonArray
        {
            new JsonObject { ["grupo"] = "Identificação", ["rotulo"] = "Inscrição", ["valor"] = "velha" },
            new JsonObject { ["grupo"] = "Identificação", ["rotulo"] = "Matrícula", ["valor"] = "6.222" },
        };
        var novos = new JsonArray { new JsonObject { ["grupo"] = "Identificação", ["rotulo"] = "Inscrição", ["valor"] = "nova" } };
        var m = MapaDoRelatorio.Mesclar(novos, anteriores);
        Assert.Equal(["Inscrição=nova", "Matrícula=6.222"], m.Select(d => d!["rotulo"] + "=" + d["valor"]));
        Assert.Single(novos);   // não muda as listas recebidas
        Assert.Equal(2, anteriores.Count);
    }

    [Fact]
    public void linhas_da_ficha_saem_do_relatorio_pelo_rotulo_e_seguem_apos_trocar_o_mapa()
    {
        var s = Sessao(Importar());
        var rotulo = MapaDoRelatorio.Dados(s.Projeto)[1]!["rotulo"]!.GetValue<string>();
        s.Aplicar(new DefinirVisibilidadeDoCampo(Loc, MapaDoRelatorio.CampoDoDado(rotulo), false));
        Assert.Contains(rotulo, MapaDoRelatorio.Ocultos(s.Projeto));
        Assert.DoesNotContain(Gerado(s.Projeto)["localizacao"]!["dados"]!.AsArray(), d => d!["rotulo"]!.GetValue<string>() == rotulo);
        Assert.Equal(16, MapaDoRelatorio.Dados(s.Projeto).Count);   // a lista da janela mostra todas (só leitura, com a marca)
        s.Aplicar(new TrocarMapa(Loc, MapaNovo(s.Projeto)));
        Assert.DoesNotContain(Gerado(s.Projeto)["localizacao"]!["dados"]!.AsArray(), d => d!["rotulo"]!.GetValue<string>() == rotulo);
        s.Aplicar(new DefinirVisibilidadeDoCampo(Loc, MapaDoRelatorio.CampoDoDado(rotulo), true));
        Assert.Contains(Gerado(s.Projeto)["localizacao"]!["dados"]!.AsArray(), d => d!["rotulo"]!.GetValue<string>() == rotulo);
        // "No relatório" desligado: a seção inteira sai.
        s.Aplicar(new DefinirVisibilidadeDoCampo(Loc, "", false));
        Assert.Null(Gerado(s.Projeto)["localizacao"]);
        Assert.Equal(DadosEfetivos.Gerar(s.Projeto).Json, DadosEfetivos.Gerar(s.Projeto).Json);
    }

    [Fact]
    public void restaurar_original_volta_mapa_situacao_e_texto_num_desfazer()
    {
        var s = Sessao(Importar());
        var antes = DadosEfetivos.Gerar(s.Projeto).Json;
        s.Aplicar(new TrocarMapa(Loc, MapaNovo(s.Projeto)));
        s.Aplicar(new DefinirSituacao(Loc, "CONFIRMADO"));
        s.Aplicar(new DefinirCampo(Loc, "texto", "Outro texto."));
        s.Aplicar(new DefinirCampo(Loc, MapaDoRelatorio.CampoDoValor(1), "14 / 03"));
        var depois = DadosEfetivos.Gerar(s.Projeto).Json;
        s.Aplicar(MapaDoRelatorio.Restaurar(s.Projeto));
        Assert.Equal(antes, DadosEfetivos.Gerar(s.Projeto).Json);
        Assert.Null(s.Projeto.Mapa);
        s.Desfazer();
        Assert.Equal(depois, DadosEfetivos.Gerar(s.Projeto).Json);
    }

    [Fact]
    public void projeto_json_guarda_o_mapa_e_o_antigo_abre_e_grava_igual()
    {
        var c = Importar();
        var semMapa = ProjetoJson.Escrever(c.Projeto);
        Assert.DoesNotContain("\"mapa\"", System.Text.Encoding.UTF8.GetString(semMapa));
        Assert.Equal(semMapa, ProjetoJson.Escrever(ProjetoJson.Ler(semMapa)));   // .rpmvni antigo: ida e volta igual

        var s = Sessao(c);
        s.Aplicar(new TrocarMapa(Loc, MapaNovo(s.Projeto)));
        var lido = ProjetoJson.Ler(ProjetoJson.Escrever(s.Projeto));
        Assert.True(JsonNode.DeepEquals(s.Projeto.Mapa, lido.Mapa));
        Assert.Equal(DadosEfetivos.Gerar(s.Projeto).Json, DadosEfetivos.Gerar(lido).Json);
        Assert.True(JsonNode.DeepEquals(s.Projeto.Mapa, s.Projeto.Clonar().Mapa));
    }

    [Fact]
    public void pacote_exige_a_imagem_do_mapa_novo_entre_os_assets()
    {
        var c = Importar();
        var s = Sessao(c);
        var png = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNkYAAAAAYAAjCB0C8AAAAASUVORK5CYII=");
        var chave = "assets/" + Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(png)) + ".png";
        var mapa = MapaNovo(s.Projeto);
        mapa["imagem"] = chave;
        s.Aplicar(new TrocarMapa(Loc, mapa));
        var pasta = Directory.CreateTempSubdirectory("pmvni-mapa").FullName;
        try
        {
            var comImagem = Path.Combine(pasta, "com.rpmvni");
            var assets = new Dictionary<string, byte[]>(c.Assets) { [chave] = png };
            Pacote.Gravar(comImagem, c with { Projeto = s.Projeto.Clonar(), Assets = assets }, esperado: null);
            var lido = Pacote.Ler(comImagem);
            Assert.Equal(chave, MapaDoRelatorio.Imagem(lido.Conteudo.Projeto));
            var semImagem = Path.Combine(pasta, "sem.rpmvni");
            // A gravação relê o que gravou: sem a imagem do mapa novo, recusa (e nada fica no lugar).
            Assert.Throws<PacoteInvalidoException>(() => Pacote.Gravar(semImagem, c with { Projeto = s.Projeto.Clonar() }, esperado: null));
            Assert.False(File.Exists(semImagem));
        }
        finally { Directory.Delete(pasta, true); }
    }

    [Fact]
    public void o_diario_reaplica_a_troca_do_mapa()
    {
        var c = Importar();
        var s = Sessao(c);
        s.Aplicar(new TrocarMapa(Loc, MapaNovo(s.Projeto)));
        s.Aplicar(new DefinirVisibilidadeDoCampo(Loc, MapaDoRelatorio.CampoDoDado("Inscrição"), false));
        var outra = Sessao(Importar());
        outra.Reaplicar(s.Pendentes);
        Assert.True(JsonNode.DeepEquals(s.Projeto.Mapa, outra.Projeto.Mapa));
        Assert.Equal(DadosEfetivos.Gerar(s.Projeto).Json, DadosEfetivos.Gerar(outra.Projeto).Json);
        Assert.Contains("Mapa", DescricaoHistorico.Texto(s.HistoricoCompleto.First(r => r.Tipo == nameof(TrocarMapa)), s.Projeto));
    }

    // ---------- fix round 1: pacote antigo com o texto da localização editado como texto do modelo ----------

    static string ChaveDoTexto(ConteudoPacote c, string nomePasta)
    {
        using var pasta = Ambiente.PastaDeTeste(nomePasta);
        c.ExtrairAssets(pasta);
        var r = RelatorioRenderer.Renderizar(DadosEfetivos.Gerar(c.Projeto).Json, Path.Combine(pasta, "dados.json"), new OpcoesRender(true, false, EditarTextos: true), Modelo);
        Assert.True(r.Ok, string.Join("; ", r.Erros));
        var texto = c.Projeto.Documento["localizacao"]!["texto"]!.GetValue<string>();
        return Assert.Single(r.Textos, t => t.Value.Variavel && t.Value.Original == texto).Key;
    }

    [Fact]
    public void o_texto_da_localizacao_no_modelo_e_o_texto_da_linha()
    {
        var chave = ChaveDoTexto(Importar(), "loc-chave");
        Assert.True(LocalizacaoDoModelo.Texto(chave));
        Assert.False(LocalizacaoDoModelo.Texto(chave + "/1"));
        Assert.False(LocalizacaoDoModelo.Texto("1"));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void pacote_antigo_com_o_texto_no_modelo_abre_com_a_revisao_na_linha_da_localizacao(bool visivel)
    {
        var c = Importar();
        var chave = ChaveDoTexto(c, "loc-migracao");
        c.Projeto.TextosDoModelo[chave] = new JsonObject { ["texto"] = "Texto editado no pacote antigo.", ["visivel"] = visivel };
        var lido = ProjetoJson.Ler(ProjetoJson.Escrever(c.Projeto));
        Assert.False(lido.TextosDoModelo.ContainsKey(chave));
        Assert.Equal("Texto editado no pacote antigo.", TabelasRevisao.TextoEfetivo(lido, Loc, "texto"));
        Assert.Equal(visivel, TextosRevisados.CampoVisivel(lido, Loc, "texto"));
        Assert.Equal("Texto editado no pacote antigo.", Gerado(lido)["localizacao"]!["texto"]!.GetValue<string>());
        // Só o oculto, sem texto: a linha não ganha revisão de texto.
        c.Projeto.TextosDoModelo[chave] = new JsonObject { ["texto"] = null, ["visivel"] = false };
        var soOculto = ProjetoJson.Ler(ProjetoJson.Escrever(c.Projeto));
        Assert.False(soOculto.Linhas.ContainsKey(Loc));
        Assert.False(TextosRevisados.CampoVisivel(soOculto, Loc, "texto"));
    }

    [Fact]
    public void texto_da_localizacao_como_texto_do_modelo_e_recusado()
    {
        var c = Importar();
        var chave = ChaveDoTexto(c, "loc-recusa");
        var s = Sessao(c);
        var e = Assert.Throws<ComandoRecusadoException>(() => s.Aplicar(new DefinirTextoDoModelo(chave, "outro", true)));
        Assert.Equal("O texto da localização se edita na janela do mapa.", e.Message);
        Assert.False(s.PodeDesfazer);
    }
}
