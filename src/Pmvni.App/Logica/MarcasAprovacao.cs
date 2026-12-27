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

    /// <summary>Menor largura do bloco de observações, em DIP (a letra não muda de tamanho: o texto só reflui).</summary>
    public const double LarguraMinimaNotasDip = 200;

    /// <summary>Muda a largura do bloco de observações arrastando uma lateral: puxando a esquerda, a lateral direita fica parada; puxando a
    /// direita, a esquerda fica parada. Fica entre <see cref="LarguraMinimaNotasDip"/> e a largura da folha. Tudo em DIP da folha.</summary>
    public static (double X, double Largura) RedimensionarNotas(bool ladoEsquerdo, double x, double largura, double deslocamento, double larguraFolha)
    {
        var direita = x + largura;
        var nova = ladoEsquerdo ? largura - deslocamento : largura + deslocamento;
        var maxima = Math.Max(0, ladoEsquerdo ? direita : larguraFolha - x);
        nova = Math.Clamp(nova, Math.Min(LarguraMinimaNotasDip, maxima), maxima);
        return (ladoEsquerdo ? direita - nova : x, nova);
    }

    /// <summary>Canto superior esquerdo de uma marca de <paramref name="largura"/> × <paramref name="altura"/> mantida por inteiro dentro da
    /// folha (quando a marca é maior que a folha, fica encostada no canto superior esquerdo).</summary>
    public static (double X, double Y) Limitar(double x, double y, double larguraFolha, double alturaFolha, double largura, double altura) =>
        (Math.Clamp(x, 0, Math.Max(0, larguraFolha - largura)), Math.Clamp(y, 0, Math.Max(0, alturaFolha - altura)));

    public static bool Contem(double x, double y, double largura, double altura, double px, double py) =>
        largura > 0 && altura > 0 && px >= x && px <= x + largura && py >= y && py <= y + altura;

    /// <summary>Mantém o carimbo proporcional em folhas pequenas. Todas as medidas devem estar na mesma unidade.</summary>
    internal static double AjustarLarguraCarimbo(double largura, double larguraFolha, double alturaFolha, int rotacao = 0)
    {
        if (rotacao is 90 or 270) (larguraFolha, alturaFolha) = (alturaFolha, larguraFolha);
        var ajustada = Math.Min(largura, Math.Min(larguraFolha, alturaFolha * CarimboAprovado.LarguraPt / CarimboAprovado.AlturaPt));
        // O arredondamento da proporção inversa pode devolver 144,00000000000003 para uma folha de 144 DIP.
        while (ajustada > 0 && CarimboAprovado.AlturaPara(ajustada) > alturaFolha)
            ajustada = Math.BitDecrement(ajustada);
        return ajustada;
    }

    /// <summary>Posição do carimbo em pontos do PDF, a partir da posição na tela (DIP), dentro da página de
    /// <paramref name="larguraPagina"/> × <paramref name="alturaPagina"/> pontos. <paramref name="largura"/> é a largura do carimbo em pontos
    /// (nula = tamanho padrão).</summary>
    public static (double X, double Y) CarimboEmPontos(double x, double y, double larguraPagina, double alturaPagina,
        double? largura = null, int rotacao = 0)
    {
        var caixa = CarimboAprovado.Caixa(largura ?? CarimboAprovado.LarguraPt, rotacao);
        return Limitar(x / DipPorPonto, y / DipPorPonto, larguraPagina, alturaPagina, caixa.Largura, caixa.Altura);
    }

    /// <summary>Menor e maior tamanho do carimbo, em relação ao padrão.</summary>
    public const double EscalaMinimaCarimbo = 0.5, EscalaMaximaCarimbo = 2.5;

    /// <summary>Distância, em pixels da tela, até a lateral do carimbo em que o ponteiro pega a lateral para redimensionar.</summary>
    public const double AlcanceLateral = 7;

    /// <summary>Redimensiona o carimbo arrastando uma lateral, na proporção da arte: puxando a esquerda, a lateral direita fica parada;
    /// puxando a direita, a esquerda fica parada; o topo nunca se move. O tamanho fica entre <see cref="EscalaMinimaCarimbo"/> e
    /// <see cref="EscalaMaximaCarimbo"/> do padrão e o carimbo continua inteiro dentro da folha. Tudo em DIP da folha.</summary>
    /// <returns>A nova esquerda da caixa e a nova largura da arte antes de girar.</returns>
    public static (double X, double Largura) RedimensionarCarimbo(bool ladoEsquerdo, double x, double y, double largura,
        double deslocamento, double larguraFolha, double alturaFolha, double larguraPadrao, int rotacao = 0)
    {
        if (deslocamento == 0) return (x, largura);
        var direita = x + CarimboAprovado.Caixa(largura, rotacao).Largura;
        // Em pé, a alça horizontal altera a altura da arte. Converta a distância para a largura original.
        var delta = rotacao is 90 or 270 ? deslocamento * CarimboAprovado.LarguraPt / CarimboAprovado.AlturaPt : deslocamento;
        var nova = ladoEsquerdo ? largura - delta : largura + delta;
        var maxima = Math.Max(0, AjustarLarguraCarimbo(larguraPadrao * EscalaMaximaCarimbo,
            ladoEsquerdo ? direita : larguraFolha - x, alturaFolha - y, rotacao));
        nova = Math.Clamp(nova, Math.Min(larguraPadrao * EscalaMinimaCarimbo, maxima), maxima);
        return (ladoEsquerdo ? direita - CarimboAprovado.Caixa(nova, rotacao).Largura : x, nova);
    }

    /// <summary>Qual lateral do carimbo (em <paramref name="x"/>, <paramref name="y"/>, de <paramref name="largura"/> × <paramref name="altura"/>)
    /// está sob o ponto: verdadeiro para a esquerda, falso para a direita, nulo para nenhuma. <paramref name="alcance"/> em DIP da folha.</summary>
    public static bool? LateralEm(double x, double y, double largura, double altura, double px, double py, double alcance)
    {
        if (largura <= 0 || altura <= 0 || py < y || py > y + altura) return null;
        if (Math.Abs(px - x) <= alcance) return true;
        if (Math.Abs(px - (x + largura)) <= alcance) return false;
        return null;
    }

    /// <summary>Espaço das observações em pontos do PDF: da posição na tela (DIP) até o pé da página, na largura do bloco
    /// (<paramref name="larguraDip"/>, na tela; o padrão é <see cref="LarguraNotasDip"/>).</summary>
    public static (double X, double Y, double Largura, double Altura) NotasEmPontos(double x, double y, double larguraPagina, double alturaPagina,
        double larguraDip = LarguraNotasDip)
    {
        var largura = Math.Min(larguraDip / DipPorPonto, larguraPagina);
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
