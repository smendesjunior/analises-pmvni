using System.Text.RegularExpressions;

namespace Pmvni.Composicao;

/// <summary>O texto da seção da LOCALIZAÇÃO NA BASE MUNICIPAL (<c>{{ localizacao.texto }}</c>) no modelo oficial, pela chave do texto do
/// modelo. Desde a janela do mapa (28/11/2026) ele se edita pela linha <c>localizacao/01</c>: um pacote antigo que o editou como texto do
/// modelo é migrado ao abrir, e a edição nova como texto do modelo é recusada. A localização vem antes das tabelas no modelo, então o número
/// do texto não depende das trocas que o renderizador faz mais adiante (como na capa, <see cref="CapaDoModelo"/>).</summary>
public static partial class LocalizacaoDoModelo
{
    static readonly Lazy<string?> slot = new(() =>
    {
        var fonte = TextosDoModelo.Instrumentar(RelatorioRenderer.NovasLinhas(ModeloOficial.Carregar().Html));
        var m = Marca().Match(fonte);
        return m.Success ? m.Groups[1].Value : null;
    });

    [GeneratedRegex("""\{% texto_variavel ([a-z0-9-]+) localizacao\.texto %\}""", RegexOptions.CultureInvariant)]
    private static partial Regex Marca();

    /// <summary>A chave é o texto da seção da localização (sem ocorrência nem prefixo de grupo).</summary>
    public static bool Texto(string chave) => slot.Value is { } s && chave == s;
}
