namespace Pmvni.Kit;

internal sealed class Pedido(string[] args)
{
    public string[] Args => args;
    public bool Tem(string chave) => args.Contains("--" + chave, StringComparer.OrdinalIgnoreCase);
    public string? Valor(string chave)
    {
        for (int i = 0; i < args.Length; i++)
        {
            if (args[i].StartsWith("--" + chave + "=", StringComparison.OrdinalIgnoreCase)) return args[i][(chave.Length + 3)..];
            if (args[i].Equals("--" + chave, StringComparison.OrdinalIgnoreCase)) return args.ElementAtOrDefault(i + 1);
        }
        return null;
    }
    public bool Silencioso => Tem("nao-interativo") || Tem("sem-janela") ||
        (!Tem("janela") && (Tem("sim") || Valor("eventos") != null || Valor("saida") != null || Valor("teste-raiz") != null));
    public string Modo
    {
        get
        {
            for (int i = 0; i < args.Length; i++)
            {
                var a = args[i].ToLowerInvariant();
                if (a is "--processos" or "--fonte" or "--pasta-local" or "--kit-local" or "--espelho" or "--saida" or "--teste-raiz" or "--eventos")
                {
                    i++;
                    continue;
                }
                if (a is "--help" or "--ajuda" or "-ajuda" or "/?" or "-?" or "-h" or "/h") return "ajuda";
                if (!a.StartsWith("--", StringComparison.Ordinal)) return a;
            }
            return "";
        }
    }
    public string Configuracao => Path.Combine(Valor("pasta-local") ?? (Valor("teste-raiz") is string teste
        ? Path.Combine(teste, "home", "Documentos", "PMVNI")
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "PMVNI")), "instalacao.json");
}
