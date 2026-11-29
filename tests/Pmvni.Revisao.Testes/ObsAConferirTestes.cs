using System.IO.Compression;
using System.Text.Json.Nodes;
using Pmvni.Composicao;
using Xunit;

namespace Pmvni.Revisao.Testes;

/// <summary>O campo <c>conferir</c> do item (contrato C1, 29/11/2026): aceito na importação e no pacote, impresso ao fim da verificação enquanto
/// visível, escondido por "Marcar como conferido" (com Desfazer), contado no aviso da abertura; o manifesto aceita <c>avisos</c>.</summary>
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
    public void conferir_do_dados_json_e_aceito_e_sai_ao_fim_da_verificacao_enquanto_visivel()
    {
        var c = Importar(d => d["itens"]![0]!["conferir"] = "a cota da escada não foi confirmada na prancha");
        var s = new SessaoRevisao(c.Projeto, c.Historico, Ambiente.Contexto());
        var it = s.Projeto.Incluidos[0];
        Assert.Equal("a cota da escada não foi confirmada na prancha", ObsAConferir.Texto(it));
        var efetivo = Item(s.Projeto, 0);
        Assert.Null(efetivo["conferir"]);   // o campo não vai ao modelo; o parágrafo, sim
        Assert.Equal("Obs.: resultado a conferir pelo analista — a cota da escada não foi confirmada na prancha.", efetivo["deficits_calculados"]!.AsArray().Last()!.GetValue<string>());
        Assert.Null(Item(s.Projeto, 1)["deficits_calculados"]);

        using var pasta = Ambiente.PastaDeTeste("obs-conferir-render");
        c.ExtrairAssets(pasta);
        string Html() => RelatorioRenderer.Renderizar(DadosEfetivos.Gerar(s.Projeto).Json, Path.Combine(pasta, "dados.json"), new(false, false), Modelo).Html;
        var render = RelatorioRenderer.Renderizar(DadosEfetivos.Gerar(s.Projeto).Json, Path.Combine(pasta, "dados.json"), new(false, false), Modelo);
        Assert.True(render.Ok, string.Join(", ", render.Erros));
        Assert.Contains("Obs.: resultado a conferir pelo analista", Html());
        Assert.Equal(1, ObsAConferir.ItensVisiveis(s.Projeto));
        Assert.StartsWith("1 item com Obs. a conferir", ObsAConferir.Aviso(s.Projeto));

        // "Marcar como conferido": o campo some do relatório (tela e PDF) e da contagem; Desfazer o traz de volta.
        Assert.NotNull(s.Aplicar(new DefinirVisibilidadeDoCampo(it.Id, ObsAConferir.Campo, false)));
        Assert.DoesNotContain("Obs.: resultado a conferir pelo analista", Html());
        Assert.Equal(0, ObsAConferir.ItensVisiveis(s.Projeto));
        Assert.Null(ObsAConferir.Aviso(s.Projeto));
        s.Desfazer();
        Assert.Contains("Obs.: resultado a conferir pelo analista", Html());
        Assert.Equal(1, ObsAConferir.ItensVisiveis(s.Projeto));
        // A marca "aparece" também a traz de volta depois de escondida.
        s.Aplicar(new DefinirVisibilidadeDoCampo(it.Id, ObsAConferir.Campo, false));
        s.Aplicar(new DefinirVisibilidadeDoCampo(it.Id, ObsAConferir.Campo, true));
        Assert.True(ObsAConferir.Visivel(s.Projeto, it));
        // Com a verificação escondida, a Obs. também não sai (não haveria verificação a completar).
        s.Aplicar(new DefinirVisibilidadeDoCampo(it.Id, "verificacao", false));
        Assert.Null(Item(s.Projeto, 0)["deficits_calculados"]);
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
        Assert.Equal(3, ObsAConferir.ItensVisiveis(p));
        Assert.StartsWith("3 itens com Obs. a conferir", ObsAConferir.Aviso(p));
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
