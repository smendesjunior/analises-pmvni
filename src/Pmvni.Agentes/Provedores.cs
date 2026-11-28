namespace Pmvni.Agentes;

/// <summary>Os agentes locais: o ChatGPT (Codex CLI + plugin analise) e o Claude (rota Claude do plugin analise, pelo Claude Code).</summary>
public enum Provedor { ChatGpt, Claude }

/// <summary>Como o programa se autentica: pelo login dele (<c>Conta</c>) ou por chave de API entregue só como variável do processo filho.</summary>
public enum ModoAcesso { Conta, Chave }

public static class Provedores
{
    public static IReadOnlyList<Provedor> Ativos { get; } = Array.AsReadOnly(new[] { Provedor.ChatGpt, Provedor.Claude });

    /// <summary>O sufixo que versões antigas gravaram para a rota Google/Gemini, que saiu do editor. Só para ler registros antigos (histórico,
    /// <c>execucao.json</c>): nada roda por ele.</summary>
    public const string SufixoGeminiAntigo = "gemini";
    /// <summary>O rótulo de uma análise antiga da rota Google/Gemini no histórico.</summary>
    public const string NomeGeminiAntigo = "Gemini (antigo)";
    public const string RotaDesativada = "Esta análise foi feita pela rota Google/Gemini, que saiu do editor, e não pode ser retomada. Use o Codex ou o Claude para uma nova análise.";

    public static string Nome(Provedor p) => p switch { Provedor.ChatGpt => "ChatGPT", _ => "Claude" };

    /// <summary>Em nomes de arquivo e pastas: <c>chatgpt</c> ou <c>claude</c>.</summary>
    public static string Sufixo(Provedor p) => p switch { Provedor.ChatGpt => "chatgpt", _ => "claude" };

    /// <summary>O provedor gravado num registro (<see cref="Sufixo"/>); null para qualquer outro valor, inclusive o <see cref="SufixoGeminiAntigo"/>.</summary>
    public static Provedor? DoSufixo(string? sufixo) => sufixo switch { "chatgpt" => Provedor.ChatGpt, "claude" => Provedor.Claude, _ => null };

    /// <summary>A variável com que o programa aceita a chave (<c>codex exec</c> lê CODEX_API_KEY; o Claude Code, ANTHROPIC_API_KEY).</summary>
    public static string VariavelChave(Provedor p) => p switch { Provedor.ChatGpt => "CODEX_API_KEY", _ => "ANTHROPIC_API_KEY" };

    /// <summary>A análise roda pelo controlador do kit (Python: <c>iniciar</c>/<c>situacao</c>, seis etapas, segue sozinha): o Claude. O ChatGPT é o Codex
    /// como processo filho do editor.</summary>
    public static bool PeloKit(Provedor p) => p != Provedor.ChatGpt;

    /// <summary>Variáveis de chave que nunca passam do ambiente do editor para o processo filho (o kit também as remove dos filhos). As do Google
    /// continuam na lista: uma chave que esteja no ambiente do Windows não deve chegar a nenhum processo filho.</summary>
    public static IReadOnlyList<string> VariaveisRemovidas { get; } = new[]
    {
        "OPENAI_API_KEY", "CODEX_API_KEY", "ANTHROPIC_API_KEY", "ANTHROPIC_AUTH_TOKEN", "GEMINI_API_KEY", "GOOGLE_API_KEY",
    };
}
