using Pmvni.Revisao;

namespace Pmvni.App;

/// <summary>A matemática das marcas da emissão do projeto aprovado (carimbo e bloco de observações), sem tela (testável): posição
/// limitada à folha, o que está sob o ponteiro, a reescolha das observações e a conversão para os pontos do PDF. Na tela tudo está em
/// DIP da folha (96 por polegada, a partir do canto superior esquerdo); no PDF, em pontos (72 por polegada).</summary>
public static class MarcasAprovacao
{
    public const double DipPorPonto = 96d / 72;

    /// <summary>Largura do bloco de observações na tela, em DIP (no PDF, a mesma largura convertida em pontos).</summary>
    public const double LarguraNotasDip = 420;

    /// <summary>Deslocamento, em DIP da folha, abaixo do qual soltar o botão sobre uma marca conta como clique e não como arraste.</summary>
    public const double LimiarArraste = 4;

    public static double LarguraNotas(double larguraFolha) => Math.Min(LarguraNotasDip, larguraFolha);

    /// <summary>Canto superior esquerdo de uma marca de <paramref name="largura"/> × <paramref name="altura"/> mantida por inteiro dentro da
    /// folha (quando a marca é maior que a folha, fica encostada no canto superior esquerdo).</summary>
    public static (double X, double Y) Limitar(double x, double y, double larguraFolha, double alturaFolha, double largura, double altura) =>
        (Math.Clamp(x, 0, Math.Max(0, larguraFolha - largura)), Math.Clamp(y, 0, Math.Max(0, alturaFolha - altura)));

    public static bool Contem(double x, double y, double largura, double altura, double px, double py) =>
        largura > 0 && altura > 0 && px >= x && px <= x + largura && py >= y && py <= y + altura;

    /// <summary>Posição do carimbo em pontos do PDF, a partir da posição na tela (DIP), dentro da página de
    /// <paramref name="larguraPagina"/> × <paramref name="alturaPagina"/> pontos.</summary>
    public static (double X, double Y) CarimboEmPontos(double x, double y, double larguraPagina, double alturaPagina) =>
        Limitar(x / DipPorPonto, y / DipPorPonto, larguraPagina, alturaPagina, CarimboAprovado.LarguraPt, CarimboAprovado.AlturaPt);

    /// <summary>Espaço das observações em pontos do PDF: da posição na tela (DIP) até o pé da página, na largura do bloco.</summary>
    public static (double X, double Y, double Largura, double Altura) NotasEmPontos(double x, double y, double larguraPagina, double alturaPagina)
    {
        var largura = Math.Min(LarguraNotasDip / DipPorPonto, larguraPagina);
        var topo = Math.Clamp(y / DipPorPonto, 0, Math.Max(0, alturaPagina - 1));
        return (Math.Clamp(x / DipPorPonto, 0, Math.Max(0, larguraPagina - largura)), topo, largura, alturaPagina - topo);
    }

    /// <summary>Quais itens da lista de escolha aparecem marcados: os que já estão no bloco posto.</summary>
    public static bool[] Marcadas(IReadOnlyList<ObservacaoPrancha> itens, IReadOnlyCollection<ObservacaoPrancha> atuais) =>
        itens.Select(atuais.Contains).ToArray();

    /// <summary>A nova escolha, na ordem da lista, com a observação criada agora (se houver) no fim. Ela substitui o bloco inteiro.</summary>
    public static List<ObservacaoPrancha> Reescolher(IReadOnlyList<ObservacaoPrancha> itens, IReadOnlyList<bool> marcadas, ObservacaoPrancha? nova)
    {
        if (itens.Count != marcadas.Count) throw new ArgumentException("A lista de marcação não corresponde às observações.", nameof(marcadas));
        var escolha = itens.Where((_, i) => marcadas[i]).ToList();
        if (nova is not null && !escolha.Contains(nova)) escolha.Add(nova);
        return escolha;
    }
}

/// <summary>O arraste de uma marca já posta na prancha. Até o ponteiro se afastar <see cref="MarcasAprovacao.LimiarArraste"/> do ponto
/// em que foi pressionado, o gesto ainda pode ser um clique e a marca não se mexe.</summary>
public sealed class ArrasteMarca
{
    double origemX, origemY, inicioX, inicioY;
    public bool Ativo { get; private set; }
    public bool Moveu { get; private set; }

    public void Iniciar(double marcaX, double marcaY, double ponteiroX, double ponteiroY)
    {
        (origemX, origemY, inicioX, inicioY) = (marcaX, marcaY, ponteiroX, ponteiroY);
        Ativo = true;
        Moveu = false;
    }

    /// <summary>Nova posição da marca com o ponteiro em (<paramref name="px"/>, <paramref name="py"/>), limitada à folha; nulo enquanto o
    /// gesto ainda é um clique.</summary>
    public (double X, double Y)? Mover(double px, double py, double larguraFolha, double alturaFolha, double largura, double altura)
    {
        if (!Ativo) return null;
        double dx = px - inicioX, dy = py - inicioY;
        if (!Moveu && Math.Sqrt(dx * dx + dy * dy) < MarcasAprovacao.LimiarArraste) return null;
        Moveu = true;
        return MarcasAprovacao.Limitar(origemX + dx, origemY + dy, larguraFolha, alturaFolha, largura, altura);
    }

    public void Encerrar() => Ativo = false;
}
