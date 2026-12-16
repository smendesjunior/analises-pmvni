using System.Text.Json.Nodes;
using Pmvni.Composicao;
using Xunit;

namespace Pmvni.Revisao.Testes;

/// <summary>Cabeçalho e rodapé seguem sempre o modelo (decisão de 28/11/2026): não se editam nem se ocultam, e alterações antigas gravadas
/// num .rpmvni saem ao abrir (e somem do arquivo na próxima gravação).</summary>
public class CabecalhoRodapeFixosTestes
{
    static readonly ModeloCarregado Modelo = ModeloOficial.Carregar();

    static SessaoRevisao Sessao()
    {
        var caminho = Ambiente.Corpus("curto.json");
        var c = Importador.Importar(File.ReadAllBytes(caminho), caminho, Modelo, Ambiente.Contexto());
        return new SessaoRevisao(c.Projeto, c.Historico, Ambiente.Contexto());
    }

    [Theory]
    [InlineData("cabecalho")]
    [InlineData("rodape-esquerda")]
    [InlineData("rodape-direita")]
    public void cabecalho_e_rodape_nao_se_editam_nem_se_ocultam(string chave)
    {
        var s = Sessao();
        var e1 = Assert.Throws<ComandoRecusadoException>(() => s.Aplicar(new DefinirTextoDoModelo(chave, "PÁGINA {n} DE {t} · TESTE", true)));
        Assert.Equal("O cabeçalho e o rodapé seguem o modelo e não se editam.", e1.Message);
        Assert.Throws<ComandoRecusadoException>(() => s.Aplicar(new DefinirTextoDoModelo(chave, null, false)));
        Assert.False(s.Projeto.TextosDoModelo.ContainsKey(chave));
    }

    [Fact]
    public void recuperar_diario_antigo_nao_restaura_edicoes_de_cabecalho_ou_rodape()
    {
        var s = new SessaoRevisao(new Projeto(), [], Ambiente.Contexto());
        var edicao = new JsonObject { ["texto"] = "Texto antigo", ["visivel"] = false };
        s.Reaplicar(new[] { "cabecalho", "rodape-esquerda", "rodape-direita" }.Select((chave, i) =>
            new RegistroHistorico(i + 1, DateTimeOffset.UnixEpoch, "teste", nameof(DefinirTextoDoModelo),
                "modelo", chave, null, edicao, null)));
        Assert.Empty(s.Projeto.TextosDoModelo);
        s.Desfazer();
        s.Refazer();
        Assert.Empty(s.Projeto.TextosDoModelo);
    }

    [Fact]
    public void alteracao_antiga_do_cabecalho_e_do_rodape_sai_ao_abrir()
    {
        var s = Sessao();
        var json = JsonNode.Parse(ProjetoJson.Escrever(s.Projeto))!.AsObject();
        json["textos_do_modelo"] = new JsonObject
        {
            ["cabecalho"] = new JsonObject { ["texto"] = "ÓRGÃO TROCADO", ["visivel"] = true },
            ["rodape-esquerda"] = new JsonObject { ["texto"] = null, ["visivel"] = false },
            ["rodape-direita"] = new JsonObject { ["texto"] = "PÁG. {n}/{t}", ["visivel"] = true },
            ["12"] = new JsonObject { ["texto"] = "Texto do corpo revisado", ["visivel"] = true },
        };
        var lido = ProjetoJson.Ler(System.Text.Encoding.UTF8.GetBytes(json.ToJsonString()));
        Assert.Equal(new[] { "12" }, lido.TextosDoModelo.Select(t => t.Key));
        var regravado = JsonNode.Parse(ProjetoJson.Escrever(lido))!["textos_do_modelo"]!.AsObject();
        Assert.Equal(new[] { "12" }, regravado.Select(t => t.Key));
    }
}
