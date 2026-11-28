using System.Text.Json.Nodes;
using Pmvni.Revisao;
using Xunit;

namespace Pmvni.Agentes.Testes;

/// <summary>A rota Google/Gemini saiu do editor. Um registro antigo dela (<c>execucao.json</c> com <c>"provedor": "gemini"</c>, pasta <c>…-gemini</c>)
/// continua no histórico com um rótulo neutro, sem exceção e sem esconder os outros; ele nunca é acompanhado nem retomado.</summary>
[Collection("Ambiente")]
public sealed class RotaGeminiAntigaTestes
{
    /// <summary>Um registro antigo do Gemini, gravado como as versões anteriores gravavam (fixture em <c>tests\corpus\gemini-antigo</c>).</summary>
    static string RegistroAntigo(Processo processo, string nome = "2026-11-20_100000-gemini", Action<JsonObject>? mudar = null)
    {
        string editor;
        using (var outro = RegistroExecucao.Criar(processo.Pasta, Provedor.Claude, DateTime.Now)) editor = Path.GetDirectoryName(outro.Pasta)!;
        var pasta = Directory.CreateDirectory(Path.Combine(editor, nome)).FullName;
        var json = JsonNode.Parse(File.ReadAllText(Ambiente.Corpus("gemini-antigo/execucao.json")))!.AsObject();
        json["processo"] = processo.Pasta;
        mudar?.Invoke(json);
        File.WriteAllText(Path.Combine(pasta, "execucao.json"), json.ToJsonString());
        return pasta;
    }

    [Fact]
    public void historico_lista_a_analise_antiga_do_gemini_com_rotulo_neutro()
    {
        using var t = Ambiente.PastaDeTeste("gemini-antigo-historico");
        var processo = Ambiente.NovoProcesso(t);
        var antigo = RegistroAntigo(processo);

        var item = Assert.IsType<AnaliseHistorica>(AnaliseHistorica.Ler(processo, antigo));
        Assert.Null(item.Provedor);
        Assert.True(item.Legada);
        Assert.Equal("Gemini (antigo)", item.NomeDoProvedor);
        Assert.Contains("Gemini (antigo)", item.Identificacao);
        Assert.Equal("interrompida", item.Situacao);
        Assert.Equal("analista-ficticio", item.Usuario);

        // Na lista, ao lado das análises do ChatGPT e do Claude (que seguem com o provedor delas).
        var itens = AnaliseHistorica.Listar(Path.Combine(t, "processos"));
        Assert.Contains(itens, h => h.Legada && h.Registro == antigo);
        Assert.All(itens.Where(h => !h.Legada), h => Assert.Equal(Provedor.Claude, h.Provedor));

        // Um provedor desconhecido (nem do editor, nem o Gemini antigo) continua fora da lista, sem exceção.
        var estranho = RegistroAntigo(processo, "2026-11-21_100000-outro", j => j["provedor"] = "outro");
        Assert.Null(AnaliseHistorica.Ler(processo, estranho));
    }

    [Fact]
    public void retomada_da_analise_antiga_do_gemini_e_recusada_e_as_outras_seguem()
    {
        using var t = Ambiente.PastaDeTeste("gemini-antigo-retomada");
        var processo = Ambiente.NovoProcesso(t);
        // Pelo execucao.json e, sem ele legível, pelo sufixo da pasta.
        Assert.Null(RegistroExecucao.ProvedorDoKit(RegistroAntigo(processo)));
        var semJson = Directory.CreateDirectory(Path.Combine(t, "2026-11-22_100000-gemini")).FullName;
        Assert.Null(RegistroExecucao.ProvedorDoKit(semJson));
        var quebrado = RegistroAntigo(processo, "2026-11-23_100000-gemini");
        File.WriteAllText(Path.Combine(quebrado, "execucao.json"), "{ não é json");
        Assert.Null(RegistroExecucao.ProvedorDoKit(quebrado));
        // Um registro do Claude continua sendo do Claude (como sempre, também sem o provedor gravado).
        using var claude = RegistroExecucao.Criar(processo.Pasta, Provedor.Claude, DateTime.Now);
        claude.Atualizar(j => j["provedor"] = "claude");
        Assert.Equal(Provedor.Claude, RegistroExecucao.ProvedorDoKit(claude.Pasta));
        Assert.Equal(Provedor.Claude, RegistroExecucao.ProvedorDoKit(Directory.CreateDirectory(Path.Combine(t, "2026-11-24_100000-claude")).FullName));

        // A mensagem de quem tenta retomar diz por que não dá.
        Assert.Contains("Gemini", Provedores.RotaDesativada);
        Assert.Contains("não pode ser retomada", Provedores.RotaDesativada);
    }

    [Fact]
    public void registros_antigos_do_gemini_nao_entram_na_previsao()
    {
        using var t = Ambiente.PastaDeTeste("gemini-antigo-previsao");
        var processo = Ambiente.NovoProcesso(t);
        var antigo = RegistroAntigo(processo, mudar: j => j[FluxoLinear.Chave] = FluxoLinear.Assinatura);
        using var claude = RegistroExecucao.Criar(processo.Pasta, Provedor.Claude, DateTime.Now);
        claude.Atualizar(j => { j["provedor"] = "claude"; j[FluxoLinear.Chave] = FluxoLinear.Assinatura; j["inicio"] = "2026-11-21T10:00:00Z"; });

        var inicios = FluxoLinear.IniciosMarcados([antigo, claude.Pasta]);
        Assert.Equal([Provedor.Claude], inicios.Keys);
        Assert.Equal(Provedores.DoSufixo("claude"), Provedor.Claude);
        Assert.Null(Provedores.DoSufixo(Provedores.SufixoGeminiAntigo));
        // A pasta de controle da antiga rota não tem provedor.
        Assert.Null(ProgressoLocal.ProvedorDaPasta(Path.Combine(processo.Pasta, ".pmvni-ai", "analise-google")));
    }
}
