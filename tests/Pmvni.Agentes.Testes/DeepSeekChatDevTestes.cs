#if PMVNI_DEEPSEEK_DEV
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Pmvni.Agentes;
using Pmvni.Revisao;
using Xunit;

namespace Pmvni.Agentes.Testes;

[Collection("Ambiente")]
public sealed class DeepSeekChatDevTestes
{
    static readonly int[][] Plano = Enumerable.Range(1, 28).Chunk(6).ToArray();

    [Fact]
    public void Aceita_as_28_secoes_com_recalculo_e_auditoria_completos()
    {
        var verificacoes = DeepSeekChatDev.Validar(Resposta(), Plano);
        Assert.Equal(Enumerable.Range(1, 28), verificacoes.Select(v => v.Secao));
    }

    [Fact]
    public async Task Uma_janela_de_login_em_uso_impede_uma_segunda_analise_do_mesmo_perfil()
    {
        using var pasta = Ambiente.PastaDeTeste(nameof(Uma_janela_de_login_em_uso_impede_uma_segunda_analise_do_mesmo_perfil));
        var perfil = Path.Combine(pasta.Caminho, "perfil");
        using var trava = new FileStream(perfil + ".editor.lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        var agente = new DeepSeekChatDev("node.exe", pasta.Caminho, perfil, Ambiente.RaizKit);

        var erro = await Assert.ThrowsAsync<InvalidOperationException>(() => agente.AnalisarFicticioAsync(pasta.Caminho));
        Assert.Contains("perfil DeepSeek já está em uso", erro.Message);
        Assert.False(Directory.Exists(Path.Combine(pasta.Caminho, "execucoes")));
    }

    [Fact]
    public async Task Percorre_15_grupos_com_transporte_simulado_qgis_real_e_entrega_editavel()
    {
        using var pasta = Ambiente.PastaDeTeste(nameof(Percorre_15_grupos_com_transporte_simulado_qgis_real_e_entrega_editavel));
        var ferramentas = Path.GetFullPath(Path.Combine(Ambiente.PastaTestes, "..", "src", "Pmvni.Agentes", "DeepSeekChat"));
        var node = Environment.GetEnvironmentVariable("PMVNI_DEEPSEEK_NODE") ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "nodejs", "node.exe");
        var agente = new DeepSeekChatDev(node, ferramentas, Path.Combine(pasta.Caminho, "perfil"), Ambiente.RaizKit)
        {
            TransporteDeTeste = async (execucao, ct) =>
            {
                var plano = new int[5][];
                for (int i = 0; i < plano.Length; i++)
                {
                    var roteiro = await File.ReadAllTextAsync(Path.Combine(execucao, $"Roteiro-lote-{i + 1}.txt"), ct);
                    plano[i] = Regex.Matches(roteiro, @"(?m)^SEÇÃO (\d+)")
                        .Select(m => int.Parse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture)).ToArray();
                }
                var feedback = Resposta(plano);
                await File.WriteAllTextAsync(Path.Combine(execucao, "resposta.json"), feedback.ToJsonString(), ct);
            },
        };
        var progs = Path.GetDirectoryName(node);
        var anteriores = TravaDeProgramas.Permitidos;
        if (progs is not null && Directory.Exists(progs)) TravaDeProgramas.Permitidos = [progs];
        DeepSeekChatDev.Resultado resultado;
        try { resultado = await agente.AnalisarFicticioAsync(pasta.Caminho); }
        finally { TravaDeProgramas.Permitidos = anteriores; }
        Assert.Contains("DESPACHO 01 - ", resultado.Arquivo, StringComparison.Ordinal);
        var pacote = Pacote.Ler(resultado.Arquivo, completarMapa: false);
        Assert.False(pacote.SomenteLeitura);
        Assert.Equal(28, pacote.Conteudo.Projeto.Itens.Count);
        var mapa = pacote.Conteudo.Projeto.Documento["localizacao"]!["imagem"]!.ToString();
        Assert.Contains(mapa, pacote.Conteudo.Assets.Keys);
        var local = JsonNode.Parse(await File.ReadAllTextAsync(Path.Combine(resultado.Registro, "qgis-local.json")))!;
        Assert.Equal("CONSULTADA", local["situacao"]!.ToString());
        Assert.Equal("01020030004001", local["candidatos"]![0]!["inscricao"]!.ToString());
    }

    [Theory]
    [InlineData("ausente")]
    [InlineData("duplicada")]
    [InlineData("outro-lote")]
    [InlineData("sem-fonte")]
    [InlineData("indice-incorreto")]
    [InlineData("controle-ausente")]
    [InlineData("sem-pensamento-profundo")]
    public void Recusa_respostas_incompletas_ou_incoerentes(string erro)
    {
        var resposta = Resposta();
        var lote = resposta["lotes"]![0]!["secoes"]!.AsArray();
        switch (erro)
        {
            case "ausente": lote.RemoveAt(0); break;
            case "duplicada": lote[0]!["secao"] = 2; break;
            case "outro-lote": lote[0]!["secao"] = 7; resposta["lotes"]![1]!["secoes"]![0]!["secao"] = 1; break;
            case "sem-fonte": lote[0]!["referencia"] = "Ausência de peça"; break;
            case "indice-incorreto": resposta["auditoria"]!["ocupacao"] = 26; break;
            case "controle-ausente": resposta["auditoria"]!["controles"]!.AsArray().RemoveAt(0); break;
            case "sem-pensamento-profundo": resposta["modo"] = "Normal"; break;
        }
        Assert.Throws<InvalidDataException>(() => DeepSeekChatDev.Validar(resposta, Plano));
    }

    static JsonObject Resposta(int[][]? plano = null)
    {
        var lotes = (plano ?? Plano).Select(secoes => new JsonObject { ["secoes"] = new JsonArray(secoes.Select(secao => new JsonObject
            { ["secao"] = secao, ["estado"] = "ANALISADO", ["referencia"] = "P01 p. 1", ["evidencia"] = "Evidência fictícia da página." }).ToArray()) }).ToArray();
        var controles = new[] { "cotas", "areas_indices", "esquadrias_ambientes", "qgis_identidade", "topografia_condicionantes", "operacao_fisica", "compatibilizacao", "conclusoes_pendencias" };
        return new() { ["modo"] = "Pensamento Profundo", ["lotes"] = new JsonArray(lotes), ["auditoria"] = new JsonObject
        {
            ["ocupacao"] = 25, ["aproveitamento"] = 0.375m, ["permeabilidade"] = 20,
            ["controles"] = new JsonArray(controles.Select(id => new JsonObject
                { ["id"] = id, ["estado"] = "ANALISADO", ["evidencia"] = "Controle fictício." }).ToArray()),
        } };
    }
}
#endif
