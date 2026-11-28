using Pmvni.Revisao;

namespace Pmvni.App;

/// <summary>O que a janela do grupo faz ao fechar com edições não validadas (decisão de 28/11/2026).</summary>
public enum RespostaFechamento { Validar, Descartar, Voltar }

/// <summary>As edições digitadas na janela do grupo e ainda não validadas no ✓. Digitar não aplica nada ao relatório: o texto fica aqui
/// até o ✓ (ou Enter), o Esc ou o fechamento da janela. Um texto igual ao gravado (depois de normalizado) não conta como pendente.</summary>
public sealed class EdicoesPendentes
{
    readonly List<(string Campo, string Texto)> pendentes = [];

    public int Quantidade => pendentes.Count;

    public void Digitado(string campo, string texto, string gravado)
    {
        var i = pendentes.FindIndex(p => p.Campo == campo);
        if (TextoEditado.Normalizar(texto) == TextoEditado.Normalizar(gravado))
        {
            if (i >= 0) pendentes.RemoveAt(i);
            return;
        }
        if (i >= 0) pendentes[i] = (campo, texto);
        else pendentes.Add((campo, texto));
    }

    public bool Pendente(string campo) => pendentes.Exists(p => p.Campo == campo);

    public string? Texto(string campo) => pendentes.Find(p => p.Campo == campo).Texto;

    /// <summary>As pendências na ordem em que começaram a ser digitadas.</summary>
    public IReadOnlyList<(string Campo, string Texto)> Todas() => pendentes.ToList();

    public void Validado(string campo) => pendentes.RemoveAll(p => p.Campo == campo);

    public void Limpar() => pendentes.Clear();
}

/// <summary>Os textos "como preencher" que ficam embaixo de cada caixa da janela do grupo (docs/esbocos-janela).</summary>
public static class OrientacaoDosCampos
{
    static readonly Dictionary<string, string> Textos = new(StringComparer.Ordinal)
    {
        ["titulo"] = "Assunto do item em poucas palavras, sem ponto final. Ex.: “Escada: largura e degraus”.",
        ["verificacao"] = "O que foi conferido no projeto: medidas encontradas, mínimo exigido e a conta. Cite os números como estão nas pranchas.",
        ["providencia"] = "O que o requerente deve corrigir ou apresentar. Se não houver nada, comece com “Nenhuma correção”.",
        ["base_legal"] = "Lei, artigo e parágrafo que fundamentam a exigência. Ex.: “Código de Obras (LC nº 70/1990), art. 95”.",
        ["referencia"] = "Prancha e vista onde está a informação, e a figura do relatório. Ex.: “ARQ 02/03, corte BB. Figura 4”.",
        ["prancha"] = "Prancha de onde a figura foi recortada.",
        ["fonte"] = "De onde veio a imagem.",
        ["texto"] = "O que o leitor deve olhar na figura.",
    };

    public const string Padrao = "Escreva como deve sair no relatório.";

    public static string Para(string campo)
    {
        if (campo.StartsWith("marcacao/", StringComparison.Ordinal))
            return campo.EndsWith("/elemento", StringComparison.Ordinal)
                ? "Título da nota: o elemento e o problema, em uma linha."
                : "Texto da nota: o que corrigir ou apresentar, com o item da análise entre parênteses.";
        return Textos.GetValueOrDefault(campo, Padrao);
    }

    /// <summary>O estado das edições no rodapé da janela.</summary>
    public static string RotuloDoRodape(int pendentes) => pendentes switch
    {
        <= 0 => "Sem edições pendentes",
        1 => "1 edição não validada",
        _ => pendentes + " edições não validadas",
    };
}
