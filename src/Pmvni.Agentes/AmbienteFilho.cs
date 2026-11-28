namespace Pmvni.Agentes;

/// <summary>O ambiente do processo filho (desenho §12.9): as chaves herdadas saem sempre; só a variável do provedor entra, e só no modo chave.
/// Claude: a rota vai declarada em <see cref="VariavelRota"/> (<c>api</c> só no modo chave; <c>conta</c> nos demais).</summary>
public static class AmbienteFilho
{
    /// <summary>A variável com que o editor declara ao processo filho do Claude se ele usa a conta (<c>conta</c>) ou a API (<c>api</c>). Nunca é herdada.</summary>
    public const string VariavelRota = "PMVNI_ANALISE_PRO_ROTA";

    public static void AplicarKit(IDictionary<string, string?> env, string? pastaKit)
    {
        if (!string.IsNullOrWhiteSpace(pastaKit) && Directory.Exists(pastaKit)) env["PMVNI_KIT"] = pastaKit;
    }

    static readonly string[] Declaradas =
    {
        VariavelRota,
        RotaCodex.Variavel,     // a rota do Codex só vale quando o editor a declara: nunca herdada
    };

    public static void Aplicar(IDictionary<string, string?> env, Provedor p, ModoAcesso m, string? chave)
    {
        if (m == ModoAcesso.Chave && string.IsNullOrWhiteSpace(chave))
            throw new ArgumentException("O modo chave de API precisa de uma chave.", nameof(chave));

        foreach (var nome in env.Keys.Where(k => Provedores.VariaveisRemovidas.Contains(k, StringComparer.OrdinalIgnoreCase)
                                                 || Declaradas.Contains(k, StringComparer.OrdinalIgnoreCase)).ToList())
            env.Remove(nome);
        if (m == ModoAcesso.Chave) env[Provedores.VariavelChave(p)] = chave;
        if (p == Provedor.Claude) env[VariavelRota] = m == ModoAcesso.Chave ? "api" : "conta";
    }
}
