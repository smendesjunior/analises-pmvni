using System.Text.Json;
using Pmvni.Agentes;
using Pmvni.App;
using Xunit;

namespace Pmvni.Revisao.Testes;

public sealed class ModeloPranchaTestes
{
    [Fact]
    public void Cada_pagina_lembra_seu_provedor_modelo_e_esforco_sem_alterar_a_revisao()
    {
        using var pasta = Ambiente.PastaDeTeste("modelos-prancha");
        var ajustes = new Ajustes { ModeloPdf = "claude:claude-sonnet-5-5#high", ModeloCad = "chatgpt:gpt-6.2-astra#xhigh" };
        ajustes.Salvar(pasta);
        var a = Ajustes.Carregar(pasta);
        Assert.Equal(ajustes.ModeloCad, a.ModeloCad);
        Assert.Equal(ajustes.ModeloPdf, a.ModeloPdf);
        Assert.Equal(EscolhaIa.Automatico, a.IaRevisaoFonte);
        a.ModeloPdf = "antigravity:gemini-4-neon-xhigh";
        a.Salvar(pasta);
        var b = Ajustes.Carregar(pasta);
        Assert.Equal(a.ModeloPdf, b.ModeloPdf);
        Assert.Equal(ajustes.ModeloCad, b.ModeloCad);
        b.RestaurarPadrao();
        Assert.Equal(ModeloPrancha.Padrao, b.ModeloCad);
        Assert.Equal(ModeloPrancha.Padrao, b.ModeloPdf);
    }

    [Fact]
    public void Escolha_invalida_nao_quebra_a_abertura_nem_apaga_modelo_fora_do_catalogo_da_outra_pagina()
    {
        using var pasta = Ambiente.PastaDeTeste("modelo-invalido");
        new Ajustes { ModeloCad = "chatgpt:--invalido", ModeloPdf = "antigravity:futuro-5-high" }.Salvar(pasta);
        var ajuste = Ajustes.Carregar(pasta);
        Assert.Equal(ModeloPrancha.Padrao, ajuste.ModeloCad);
        Assert.Equal("antigravity:futuro-5-high", ajuste.ModeloPdf);
        Assert.Throws<InvalidOperationException>(() => ModeloPrancha.Ler(ajuste.ModeloPdf).Programa(new("codex.exe", "claude.exe")));
    }

    [Theory]
    [InlineData("")]
    [InlineData("local:modelo")]
    [InlineData("claude:--model")]
    [InlineData("chatgpt:abc xyz")]
    [InlineData("chatgpt:abc\n")]
    [InlineData("chatgpt:abc#invalido")]
    [InlineData("claude:xy#ultra")]
    [InlineData("antigravity:xy#high")]
    public void Recusa_opcao_malformada(string chave) =>
        Assert.Throws<InvalidOperationException>(() => ModeloPrancha.Ler(chave));

    [Fact]
    public void Seletores_incluem_todos_os_modelos_e_niveis_inclusive_sem_nivel_e_sem_duplicar()
    {
        var ids = ModeloPrancha.DoAgy("Fetching available models...\ngemini-4-neon-xhigh\tNeon\nclaude-opus-5-5-low\tOpus\r\n"
            + "gemini-pro-orchestrator\tOrchestrator\ngemini-4-neon-xhigh\tNeon\n--opcao\tinválido");
        var lista = ModeloPrancha.Opcoes([new("gpt-6.2-astra", "Astra", ["low", "xhigh"], "low")],
            [new("claude-opus-5-5", "Opus", ["low"], "low"), new("claude-opus-5-5", "Opus", ["low", "high"], null),
                new("claude-haiku", "Haiku", [], null)], ids);
        Assert.Equal(new[] { "chatgpt:gpt-6.2-astra", "chatgpt:gpt-6.2-astra#low", "chatgpt:gpt-6.2-astra#xhigh",
            "claude:claude-opus-5-5", "claude:claude-opus-5-5#low", "claude:claude-opus-5-5#high", "claude:claude-haiku",
            "antigravity:gemini-4-neon-xhigh", "antigravity:claude-opus-5-5-low", "antigravity:gemini-pro-orchestrator" },
            lista.Select(m => m.Chave));
        Assert.All(lista, m => Assert.Equal(m, ModeloPrancha.Ler(m.Chave)));
    }

    [Fact]
    public void Codex_envia_imagens_em_ordem_e_mantem_apenas_a_conta_e_o_esforco_escolhidos()
    {
        var m = ModeloPrancha.Ler("chatgpt:gpt-6.2-astra#xhigh");
        var (entrada, opcoes) = m.Preparar("codex.exe", "Leia.", ["pasta com espaço/a.png", "b.png"], ["-c", "model_provider=\"openai\""]);
        Assert.Equal("Leia.", entrada);
        Assert.Equal(new[] { "-c", "model_provider=\"openai\"", "-m", "gpt-6.2-astra", "-c", "model_reasoning_effort=\"xhigh\"",
            "--image", "pasta com espaço/a.png", "--image", "b.png" }, opcoes.ArgumentosCodex);
        var cmd = IaDespacho.Montar(null, "codex.exe", "pasta", true, [], opcoes);
        Assert.Contains("--ephemeral", cmd.Argumentos);
        Assert.Contains("shell_tool", cmd.Argumentos);
        var env = new Dictionary<string, string?> { ["OPENAI_API_KEY"] = "exemplo" };
        opcoes.Ambiente!(env);
        Assert.Empty(env);
    }

    [Fact]
    public void Claude_recebe_os_png_na_entrada_padrao_sem_duplicar_o_formato_da_saida()
    {
        var m = ModeloPrancha.Ler("claude:claude-sonnet-5-5#high");
        var (entrada, opcoes) = m.Preparar("claude.exe", "Leia.\nSó os dígitos.", ["QUJD", "REVG"], []);
        var cmd = IaDespacho.Montar("claude.exe", null, "pasta", false, [], opcoes);
        var args = cmd.Argumentos.ToList();
        Assert.Single(args, a => a == "--output-format");
        Assert.Equal("stream-json", args[args.IndexOf("--output-format") + 1]);
        Assert.Equal("stream-json", args[args.IndexOf("--input-format") + 1]);
        Assert.Equal("", args[args.IndexOf("--tools") + 1]);
        Assert.Equal("high", args[args.IndexOf("--effort") + 1]);
        Assert.Contains("--no-session-persistence", args);
        Assert.DoesNotContain("QUJD", args);
        Assert.Single(entrada.Split('\n', StringSplitOptions.RemoveEmptyEntries));
        using var doc = JsonDocument.Parse(entrada);
        var conteudo = doc.RootElement.GetProperty("message").GetProperty("content");
        Assert.Equal("image/png", conteudo[0].GetProperty("source").GetProperty("media_type").GetString());
        Assert.Equal("QUJD", conteudo[0].GetProperty("source").GetProperty("data").GetString());
        Assert.Equal("REVG", conteudo[1].GetProperty("source").GetProperty("data").GetString());
        Assert.Equal("Leia.\nSó os dígitos.", conteudo[2].GetProperty("text").GetString());
        Assert.Equal("ok", m.Resultado("""{"type":"result","result":"ok","is_error":false}"""));
        Assert.Throws<InvalidOperationException>(() => m.Resultado("""{"type":"result","result":"erro","is_error":true}"""));
        var texto = m.Preparar("claude.exe", "CAD", [], []);
        Assert.Equal("CAD", texto.Entrada);
        Assert.False(texto.Opcoes.ClaudeStreamJson);
    }

    [Fact]
    public void Antigravity_menciona_somente_os_recortes_e_recusa_troca_de_modelo_ou_resposta_interrompida()
    {
        var m = ModeloPrancha.Ler("antigravity:gemini-4-neon-xhigh");
        var (entrada, opcoes) = m.Preparar("agy.exe", "Leia.", ["dir/a.png", "dir/b.png"], []);
        var cmd = Assert.IsType<IaDespacho.ComandoIa>(opcoes.ComandoPontual);
        Assert.Equal("agy.exe", cmd.Programa);
        Assert.Equal(new[] { "--model", "gemini-4-neon-xhigh", "--sandbox", "--disable-slash-commands",
            "--input-format", "stream-json", "--output-format", "stream-json", "-p=" }, cmd.Argumentos);
        Assert.False(opcoes.SemArquivos);
        Assert.True(m.Preparar("agy.exe", "CAD", [], []).Opcoes.SemArquivos);
        var env = new Dictionary<string, string?> { ["GOOGLE_APPLICATION_CREDENTIALS"] = "exemplo", ["GEMINI_API_KEY"] = "exemplo" };
        opcoes.Ambiente!(env);
        Assert.Equal("conta", Assert.Single(env).Value);
        using var doc = JsonDocument.Parse(entrada);
        var texto = doc.RootElement.GetProperty("message").GetProperty("content").GetString();
        Assert.EndsWith("@a.png\n@b.png\nLeia.", texto);
        Assert.Equal("ok", m.Resultado("""
            {"init":{"model":"gemini-4-neon-xhigh"}}
            {"step_update":{"status":"ACTIVE"}}
            {"result":{"status":"SUCCESS","response":"ok"}}
            """));
        Assert.Throws<InvalidOperationException>(() => m.Resultado("""{"init":{"model":"outro"}}"""));
        Assert.Throws<InvalidOperationException>(() => m.Resultado("""{"result":{"status":"ERROR","response":"parcial"}}"""));
        Assert.Throws<InvalidOperationException>(() => m.Resultado("""{"result":{"error":"falha"}}"""));
    }
}
