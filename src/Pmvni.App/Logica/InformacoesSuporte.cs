namespace Pmvni.App;

internal static class InformacoesSuporte
{
    internal static string Copiar(Func<string, bool> copiar, string versao, string sistema, string runtime, string? executavel, string dados)
    {
        var texto = $"Análise de Projetos – PMVNI {versao}\nWindows: {sistema}\nRuntime: {runtime}\nExecutável: {executavel}\nDados: {dados}";
        return copiar(texto)
            ? "Informações copiadas. Cole no e-mail ao relatar um problema."
            : "Não foi possível copiar as informações. Verifique se outro aplicativo está usando a área de transferência e tente de novo.";
    }
}
