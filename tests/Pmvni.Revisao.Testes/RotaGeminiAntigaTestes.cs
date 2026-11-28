using System.Text.Json.Nodes;
using Pmvni.Agentes;
using Pmvni.App;
using Xunit;

namespace Pmvni.Revisao.Testes;

/// <summary>A rota Google/Gemini saiu do editor. Os arquivos que versões antigas gravaram com ela (<c>ajustes.json</c>, a decisão de modelos do kit)
/// continuam abrindo sem erro e sem perder o resto; o que era do Gemini volta ao padrão atual.</summary>
public class RotaGeminiAntigaTestes
{
    [Fact]
    public void ajustes_antigos_com_o_gemini_abrem_e_voltam_ao_padrao_sem_perder_o_resto()
    {
        using var pasta = Ambiente.PastaDeTeste("gemini-antigo-ajustes");
        var arquivo = Path.Combine(pasta.Caminho, Ajustes.NomeArquivo);
        File.Copy(Ambiente.Corpus("gemini-antigo/ajustes.json"), arquivo);

        var a = Ajustes.Carregar(pasta.Caminho);
        // O arquivo não foi tratado como corrompido: o resto vale.
        Assert.False(File.Exists(Path.Combine(pasta.Caminho, "ajustes.corrompido.json")));
        Assert.Equal("escuro", a.Tema);
        Assert.Single(a.Recentes);
        Assert.Equal("4.0.0", a.PluginsVistos["chatgpt.analise"]);
        // Só os agentes do editor; o modo "conta_gemini" (que só o Gemini tinha) volta ao padrão, a conta.
        Assert.Equal([Provedor.ChatGpt, Provedor.Claude], a.Agentes.Keys.Order());
        Assert.Equal(ModoAcesso.Conta, a.Agentes[Provedor.ChatGpt].Modo);
        Assert.Equal(Ajustes.VersaoAviso, a.Agentes[Provedor.ChatGpt].AvisoVersao);
        Assert.Equal(ModoAcesso.Chave, a.Agentes[Provedor.Claude].Modo);
        Assert.Equal(@"C:\Python\python.exe", a.Agentes[Provedor.Claude].Executavel);
        // A IA da revisão escolhida como "gemini" volta a "Escolha por mim".
        Assert.Equal(EscolhaIa.Automatico, a.IaRevisaoFonte);

        // Gravado de novo, o trecho do Gemini some e nada mais muda.
        a.Salvar(pasta.Caminho);
        var j = JsonNode.Parse(File.ReadAllText(arquivo))!;
        Assert.Equal(["chatgpt", "claude"], j["agentes"]!.AsObject().Select(k => k.Key).Order());
        Assert.Equal("conta", (string?)j["agentes"]!["chatgpt"]!["modo"]);
        Assert.Equal("chave", (string?)j["agentes"]!["claude"]!["modo"]);
        Assert.DoesNotContain("perfil_api", j.ToJsonString(), StringComparison.Ordinal);
        Assert.Equal("escuro", (string?)j["tema"]);
        var b = Ajustes.Carregar(pasta.Caminho);
        Assert.Equal((ModoAcesso.Conta, ModoAcesso.Chave), (b.Agentes[Provedor.ChatGpt].Modo, b.Agentes[Provedor.Claude].Modo));
    }

    [Fact]
    public void decisao_de_modelos_da_rota_gemini_nao_e_reconhecida()
    {
        // O kit de uma análise antiga do Gemini pedindo outro modelo: o editor não a trata (não há rota para responder), sem exceção.
        const string Decisao = """{"rota":"gemini","perfil":"conta_ultra","etapa":"analyze","modelo_recusado":"gemini-4-hydrogen","etapas":{"analyze":{"modelo":"gemini-4-hydrogen","nivel":"alto"}}}""";
        Assert.Null(EscolhaModelosDaExecucao.Ler(Decisao));
        Assert.NotNull(EscolhaModelosDaExecucao.Ler(Decisao.Replace("\"gemini\"", "\"claude\"", StringComparison.Ordinal)
            .Replace("gemini-4-hydrogen", "claude-opus-5-5", StringComparison.Ordinal)));
    }
}
