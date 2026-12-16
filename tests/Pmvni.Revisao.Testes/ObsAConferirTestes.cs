using System.IO.Compression;
using System.Text.Json.Nodes;
using Pmvni.Composicao;
using Xunit;

namespace Pmvni.Revisao.Testes;

/// <summary>O aviso de conferência pertence à janela do item e não é renderizado no relatório.</summary>
public class ObsAConferirTestes
{
    private static readonly ModeloCarregado Modelo = ModeloOficial.Carregar();

    private static ConteudoPacote Importar(Action<JsonObject>? mudar = null)
    {
        var caminho = Ambiente.Corpus("curto.json");
        var dados = JsonFiel.Ler(File.ReadAllBytes(caminho));
        mudar?.Invoke(dados);
        return Importador.Importar(JsonFiel.Escrever(dados), caminho, Modelo, Ambiente.Contexto());
    }

    private static JsonObject Item(Projeto p, int i) => (JsonObject)JsonFiel.Ler(DadosEfetivos.Gerar(p).Json)["itens"]![i]!;

    [Fact]
    public void aviso_e_situacao_interna_ficam_na_janela_sem_alterar_o_texto_tecnico()
    {
        const string motivo = "a cota da escada não foi confirmada na prancha";
        const string observacaoTecnica = "A planta informa largura de 1,20 m.";
        var c = Importar(d =>
        {
            d["itens"]![0]!["conferir"] = motivo;
            d["itens"]![0]!["situacao"] = "DECISAO_DO_ANALISTA";
            d["itens"]![0]!["deficits_calculados"] = new JsonArray(observacaoTecnica);
        });
        var s = new SessaoRevisao(c.Projeto, c.Historico, Ambiente.Contexto());
        var it = s.Projeto.Incluidos[0];
        Assert.Equal(motivo, ObsAConferir.TextoNaJanela(s.Projeto, it));
        var efetivo = Item(s.Projeto, 0);
        Assert.Equal("DECISAO_DO_ANALISTA", efetivo["situacao"]!.ToString());
        Assert.Null(efetivo["conferir"]);
        Assert.Equal(observacaoTecnica, Assert.Single(efetivo["deficits_calculados"]!.AsArray())!.ToString());

        using var pasta = Ambiente.PastaDeTeste("obs-conferir-render");
        c.ExtrairAssets(pasta);
        var render = RelatorioRenderer.Renderizar(DadosEfetivos.Gerar(s.Projeto).Json, Path.Combine(pasta, "dados.json"), new(false, false), Modelo);
        Assert.True(render.Ok, string.Join(", ", render.Erros));
        Assert.Contains(observacaoTecnica, render.Html);
        Assert.DoesNotContain(motivo, render.Html);
        Assert.DoesNotContain("O ANALISTA DEVE CONFERIR", render.Html);
        Assert.DoesNotContain("Obs.: resultado a conferir pelo analista", render.Html);

        Assert.NotNull(s.Aplicar(new DefinirVisibilidadeDoCampo(it.Id, ObsAConferir.Campo, false)));
        Assert.Null(ObsAConferir.TextoNaJanela(s.Projeto, it));
        Assert.Empty(TextosRevisados.CamposOcultos(s.Projeto));
        s.Desfazer();
        Assert.Equal(motivo, ObsAConferir.TextoNaJanela(s.Projeto, it));

        it.Outros.Remove("conferir");
        Assert.NotNull(ObsAConferir.TextoNaJanela(s.Projeto, it));
    }

    [Fact]
    public void nota_normativa_invalida_preserva_o_aviso_na_janela()
    {
        var it = new ItemRevisao { Id = "it_a", Situacao = new() { Original = "DECISAO_DO_ANALISTA" } };
        it.Outros["id"] = "CI-01";
        var p = new Projeto { Itens = [it] };
        const string padrao = "Conferir a verificação técnica e a base legal do item.";
        p.Documento["notas_pendencias_normativas"] = new JsonArray();
        Assert.Equal(padrao, ObsAConferir.TextoNaJanela(p, it));
        var notas = new JsonObject { ["CI-01"] = "  " };
        p.Documento["notas_pendencias_normativas"] = notas;
        Assert.Equal(padrao, ObsAConferir.TextoNaJanela(p, it));
        notas["CI-01"] = "Conferir a altura.";
        Assert.Equal("Conferir a altura.", ObsAConferir.TextoNaJanela(p, it));
    }

    [Fact]
    public void motivo_composto_do_mapa_nao_se_repete_entre_outros_avisos()
    {
        var it = new ItemRevisao { Id = "it_a" };
        var p = new Projeto { Itens = [it] };
        const string mapa = "mapa de localização ainda não gerado (base indisponível); gere pela janela do mapa";
        ObsAConferir.Acrescentar(p, null, "primeiro");
        ObsAConferir.Acrescentar(p, null, mapa);
        ObsAConferir.Acrescentar(p, null, "último");
        ObsAConferir.Acrescentar(p, null, mapa + ".");
        Assert.Equal("primeiro; " + mapa + "; último", ObsAConferir.Texto(it));
    }

    [Fact]
    public void editor_acrescenta_motivos_sem_repetir_e_no_item_certo()
    {
        var c = Importar(d =>
        {
            var itens = d["itens"]!.AsArray();
            for (var i = 0; i < itens.Count; i++) itens[i]!["id"] = "CI-" + (i + 1).ToString("00");
        });
        var p = c.Projeto;
        Assert.Equal(["CI-02"], ObsAConferir.Acrescentar(p, ["CI-02"], "a auditoria não confirmou o perfil do grupo"));
        ObsAConferir.Acrescentar(p, ["CI-02"], "a auditoria não confirmou o perfil do grupo.");
        ObsAConferir.Acrescentar(p, ["CI-02"], "o mapa não foi gerado");
        Assert.Equal("a auditoria não confirmou o perfil do grupo; o mapa não foi gerado", ObsAConferir.Texto(p.Incluidos[1]));
        Assert.Contains(ObsAConferir.Campo, p.Incluidos[1].Chaves);
        // Sem item identificável: o último incluído (ou a reserva indicada).
        ObsAConferir.Acrescentar(p, ["nao-existe"], "motivo sem item");
        Assert.Equal("motivo sem item", ObsAConferir.Texto(p.Incluidos[^1]));
        ObsAConferir.Acrescentar(p, null, "na capa", pr => pr.Incluidos[0]);
        Assert.Equal("na capa", ObsAConferir.Texto(p.Incluidos[0]));
        Assert.Equal(3, p.Incluidos.Count(i => ObsAConferir.TextoNaJanela(p, i) is not null));
    }

    [Fact]
    public void pacote_com_conferir_e_avisos_no_manifesto_abre_e_regrava_sem_perder_nada()
    {
        using var pasta = Ambiente.PastaDeTeste("obs-conferir-pacote");
        var c = Importar();
        // Como o gerador grava: o campo em projeto.itens[].outros.conferir e nas chaves; o manifesto com avisos.
        ObsAConferir.Acrescentar(c.Projeto, null, "a vista de implantação não foi conferida", p => p.Incluidos[0]);
        c = c with { Manifesto = c.Manifesto with { Avisos = [new("a vista de implantação não foi conferida", ["CI-01"])] } };
        var arquivo = Path.Combine(pasta, "relatorio.rpmvni");
        Pacote.Gravar(arquivo, c, null);
        var aberto = Pacote.Ler(arquivo);
        Assert.False(aberto.SomenteLeitura);
        Assert.Equal("a vista de implantação não foi conferida", ObsAConferir.Texto(aberto.Conteudo.Projeto.Incluidos[0]));
        var aviso = Assert.Single(aberto.Conteudo.Manifesto.Avisos);
        Assert.Equal(["CI-01"], aviso.Itens);
        // Regravado (o Editor salva), o campo e os avisos continuam.
        Pacote.Gravar(arquivo, aberto.Conteudo, aberto.Disco);
        Assert.Single(Pacote.Ler(arquivo).Conteudo.Manifesto.Avisos);
        using (var zip = ZipFile.OpenRead(arquivo))
        {
            using var leitor = new StreamReader(zip.GetEntry("manifesto.json")!.Open());
            Assert.Contains("\"avisos\"", leitor.ReadToEnd());
        }
        // Sem avisos, o manifesto não ganha o campo; avisos ilegíveis são ignorados (só rastreio).
        Assert.DoesNotContain("avisos", System.Text.Encoding.UTF8.GetString(Importar().Manifesto.Escrever()));
        var bruto = JsonFiel.Ler(Importar().Manifesto.Escrever());
        bruto["avisos"] = JsonNode.Parse("""[{"x":1},{"mensagem":"ok","itens":["CI-03",5]}]""");
        var lido = Manifesto.Ler(JsonFiel.Escrever(bruto));
        Assert.Equal("ok", Assert.Single(lido.Avisos).Mensagem);
        Assert.Equal(["CI-03"], lido.Avisos[0].Itens);
    }
}
