namespace Pmvni.App;

/// <summary>O selo de pendentes sobre o ícone do módulo no trilho (como o do iPhone): o texto do círculo e o nome lido pelo Narrador.
/// Sem tipos WinUI: compilado também nos testes.</summary>
public static class SeloDePendentes
{
    /// <summary>O que o selo mostra: nada (null) sem quantidade conhecida ou com zero; o número de 1 a 99; "99+" acima disso.</summary>
    public static string? Texto(int? quantidade) => quantidade switch
    {
        null or <= 0 => null,
        > 99 => "99+",
        { } n => n.ToString(System.Globalization.CultureInfo.InvariantCulture),
    };

    /// <summary>O nome acessível do item do trilho: o rótulo e, com selo à vista, a descrição dos pendentes ("E-mail, 3 não lidas").
    /// Sem descrição, "N pendentes".</summary>
    public static string NomeAcessivel(string rotulo, int? quantidade, string? descricao)
    {
        if (Texto(quantidade) is null) return rotulo;
        var n = quantidade!.Value;
        return rotulo + ", " + (string.IsNullOrWhiteSpace(descricao) ? (n == 1 ? "1 pendente" : n + " pendentes") : descricao.Trim());
    }

    /// <summary>"1 não lida" / "3 não lidas".</summary>
    public static string NaoLidas(int n) => n == 1 ? "1 não lida" : n + " não lidas";

    /// <summary>"8 encaminhados para meu grupo".</summary>
    public static string Encaminhados(int n) => n == 1 ? "1 encaminhado para meu grupo" : n + " encaminhados para meu grupo";

    /// <summary>"128 processos há mais de 40 dias sem atualização".</summary>
    public static string SemAtualizacao(int n, int dias) => (n == 1 ? "1 processo" : n + " processos") + " há mais de " + dias + " dias sem atualização";
}
