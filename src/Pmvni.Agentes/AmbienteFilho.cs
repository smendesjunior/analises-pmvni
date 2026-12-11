namespace Pmvni.Agentes;

/// <summary>O ambiente do processo filho (desenho §12.9): as chaves herdadas saem sempre; só a variável do provedor entra, e só no modo chave.
/// Claude: a rota vai declarada em <see cref="VariavelRota"/> (<c>api</c> só no modo chave; <c>conta</c> nos demais).</summary>
public static class AmbienteFilho
{
    /// <summary>A variável com que o editor declara ao processo filho do Claude se ele usa a conta (<c>conta</c>) ou a API (<c>api</c>). Nunca é herdada.</summary>
    public const string VariavelRota = "PMVNI_ANALISE_PRO_ROTA";

    /// <summary>A variável com que o editor diz à sessão da IA qual é o kit dos Ajustes (contrato C5); o <c>resolver-kit.mjs</c> dos plugins a lê
    /// antes de <c>PMVNI_KIT_ROOT</c> (legado) e do <c>pmvni-kit.json</c>.</summary>
    public const string VariavelKit = "PMVNI_KIT_RAIZ";

    /// <summary>Põe o kit dos Ajustes no ambiente da sessão; sem pasta válida, a variável herdada sai (o plugin cai no <c>pmvni-kit.json</c>).
    /// O antigo <c>PMVNI_KIT_ROOT</c> nunca passa adiante.</summary>
    public static void AplicarKit(IDictionary<string, string?> env, string? pastaKit)
    {
        env.Remove("PMVNI_KIT_ROOT");
        if (!string.IsNullOrWhiteSpace(pastaKit) && Directory.Exists(pastaKit)) env[VariavelKit] = Path.GetFullPath(pastaKit);
        else env.Remove(VariavelKit);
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
        if (p is Provedor.Claude or Provedor.Antigravity) env[VariavelRota] = m == ModoAcesso.Chave ? "api" : "conta";
    }
}
