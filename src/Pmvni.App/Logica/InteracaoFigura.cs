using Pmvni.Composicao.Figuras;
using Pmvni.Revisao;

namespace Pmvni.App;

/// <summary>Parte de uma marcação sob o mouse no editor de figura.</summary>
public enum AlcaFigura { Nenhuma, Numero, Caixa, CantoSuperiorEsquerdo, CantoSuperiorDireito, CantoInferiorDireito, CantoInferiorEsquerdo, Ponta, Haste, Texto }

/// <summary>O que está sob o mouse: a marcação (id) e a parte dela.</summary>
public sealed record AcertoFigura(string Marcacao, AlcaFigura Alca);

/// <summary>A matemática do editor de figura, sem tela (testável): o que está sob o mouse, a marcação durante um arrasto e o comando que
/// o arrasto gera. Tudo em pixels da figura composta (imagem + margens) e em coordenadas normalizadas da imagem.</summary>
public static class InteracaoFigura
{
    const double Minimo = .005; // Tamanho mínimo de região aceito pelo motor, em cada eixo.

    /// <summary>Se o desenho afastou números sobrepostos, o arrasto começa na altura visível do número.</summary>
    internal static MarcaDesenho MarcaParaArrasto(MedidasFigura m, FormaMarca forma, AlcaFigura alca)
    {
        var marca = forma.Marca;
        if (alca == AlcaFigura.Numero && forma.Numero is { } numero && numero.Y != m.CentroNumero(marca.Lado, marca.Altura).Y)
            return marca with { Altura = numero.Y / m.AlturaImagem };
        return marca;
    }

    /// <summary>O que está em <paramref name="p"/>: primeiro as alças da marcação selecionada (cantos da caixa, ponta da seta), depois, da
    /// camada de cima para a de baixo, o texto, o número, a haste e a caixa. <paramref name="tolerancia"/> em pixels da figura.</summary>
    public static AcertoFigura? Acertar(MedidasFigura m, IReadOnlyList<MarcaDesenho> marcas, Ponto p, string? selecionada, double tolerancia)
    {
        ArgumentNullException.ThrowIfNull(m);
        ArgumentNullException.ThrowIfNull(marcas);
        var formas = GeometriaFigura.Calcular(m, marcas);
        // Em zoom reduzido a tolerância das alças pode alcançar até o centro do número na margem.
        if (p.X < m.Margem || p.X > m.Margem + m.LarguraImagem)
            for (var i = formas.Count - 1; i >= 0; i--)
                if (formas[i].Numero is { } n && Distancia(p, n) <= m.Raio + 2)
                    return new(formas[i].Marca.Id ?? "", AlcaFigura.Numero);
        if (selecionada is not null && formas.FirstOrDefault(f => f.Marca.Id == selecionada) is { } sel)
        {
            if (sel.Caixa is { } c)
            {
                // Com pouco zoom as quatro áreas de clique podem se sobrepor. Escolhe a mais próxima
                // e reserva o miolo para arrastar a região, mesmo quando ela é menor que a tolerância.
                var esquerda = p.X <= (c.X0 + c.X1) / 2;
                var superior = p.Y <= (c.Y0 + c.Y1) / 2;
                var dx = esquerda ? p.X - c.X0 : c.X1 - p.X;
                var dy = superior ? p.Y - c.Y0 : c.Y1 - p.Y;
                var noCentro = dx > (c.X1 - c.X0) / 3 && dy > (c.Y1 - c.Y0) / 3;
                if (!noCentro && Math.Abs(dx) <= tolerancia && Math.Abs(dy) <= tolerancia)
                {
                    if (superior) return new(selecionada, esquerda ? AlcaFigura.CantoSuperiorEsquerdo : AlcaFigura.CantoSuperiorDireito);
                    return new(selecionada, esquerda ? AlcaFigura.CantoInferiorEsquerdo : AlcaFigura.CantoInferiorDireito);
                }
            }
            if (sel.Marca.Tipo == TiposMarcacao.Seta && sel.PontaSeta is { } ponta && Distancia(p, ponta) <= tolerancia * 1.5)
                return new(selecionada, AlcaFigura.Ponta);
        }
        // A ordem das camadas é a de JanelaFigura.Desenhar e SvgFigura.Compor, independentemente
        // da ordem de inclusão. Dentro de cada camada, a última marcação é a que está por cima.
        AcertoFigura? numero = null, seta = null, caixa = null;
        for (var i = formas.Count - 1; i >= 0; i--)
        {
            var f = formas[i];
            var id = f.Marca.Id ?? "";
            if (f.Texto is { } t)
            {
                var (w, h) = GeometriaFigura.TamanhoCaixaTexto(m, f.Marca.Texto ?? "");
                if (Math.Abs(p.X - t.X) <= w / 2 + tolerancia / 2 && Math.Abs(p.Y - t.Y) <= h / 2 + tolerancia / 2) return new(id, AlcaFigura.Texto);
            }
            if (numero is null && f.Numero is { } n && Distancia(p, n) <= m.Raio + 2 + tolerancia / 2)
                numero = new(id, AlcaFigura.Numero);
            if (seta is null && f.InicioSeta is { } a && f.PontaSeta is { } b && DistanciaAoSegmento(p, a, b) <= tolerancia / 2 + m.Traco)
                seta = new(id, f.Marca.Tipo == TiposMarcacao.Seta ? AlcaFigura.Haste : AlcaFigura.Caixa);
            if (caixa is null && f.Caixa is { } c && p.X >= c.X0 - tolerancia / 2 && p.X <= c.X1 + tolerancia / 2 && p.Y >= c.Y0 - tolerancia / 2 && p.Y <= c.Y1 + tolerancia / 2)
                caixa = new(id, AlcaFigura.Caixa);
        }
        return numero ?? seta ?? caixa;
    }

    /// <summary>A marcação como fica com a alça arrastada de <paramref name="inicio"/> até <paramref name="atual"/> (normalizado e limitado à
    /// imagem; a caixa nunca inverte nem some).</summary>
    public static MarcaDesenho Arrastar(MedidasFigura m, MarcaDesenho x, AlcaFigura alca, Ponto inicio, Ponto atual)
    {
        ArgumentNullException.ThrowIfNull(m);
        ArgumentNullException.ThrowIfNull(x);
        // O clique pode ter sido na borda da alça. Preserva essa distância durante todo o gesto.
        if (inicio == atual) return x;
        var dx = (atual.X - inicio.X) / m.LarguraImagem;
        var dy = (atual.Y - inicio.Y) / m.AlturaImagem;
        switch (alca)
        {
            case AlcaFigura.Numero:
            {
                var y = m.CentroNumero(x.Lado, x.Altura).Y;
                var altura = Math.Clamp(y / m.AlturaImagem + dy, 0, 1);
                if (m.CentroNumero(x.Lado, altura).Y == y) altura = x.Altura;
                return x with { Lado = atual.X < m.Margem + m.LarguraImagem / 2.0 ? "esquerda" : "direita", Altura = altura };
            }
            case AlcaFigura.Ponta or AlcaFigura.Haste:
            {
                var alvo = x.Alvo is { Length: 2 } p ? p : new[] { .5, .5 };
                return x with { Alvo = [Math.Clamp(alvo[0] + dx, 0, 1), Math.Clamp(alvo[1] + dy, 0, 1)] };
            }
            case AlcaFigura.Texto when x.Tipo == TiposMarcacao.Texto:
            {
                var texto = x.Texto ?? "";
                var centro = GeometriaFigura.Forma(m, x).Texto!.Value;
                var novo = GeometriaFigura.CentroTexto(m, texto, new Ponto(centro.X + (atual.X - inicio.X), centro.Y + (atual.Y - inicio.Y)));
                if (novo == centro) return x;
                var (nx, ny) = m.ParaNormalizado(novo);
                return x with { Posicao = [nx, ny] };
            }
            case AlcaFigura.Caixa or AlcaFigura.CantoSuperiorEsquerdo or AlcaFigura.CantoSuperiorDireito or AlcaFigura.CantoInferiorDireito or AlcaFigura.CantoInferiorEsquerdo
                when x.Caixa is { Length: 4 } c:
            {
                // A geometria aceita as duas ordens de cantos das regiões importadas.
                var x0 = Math.Clamp(Math.Min(c[0], c[2]), 0, 1);
                var x1 = Math.Clamp(Math.Max(c[0], c[2]), 0, 1);
                var y0 = Math.Clamp(Math.Min(c[1], c[3]), 0, 1);
                var y1 = Math.Clamp(Math.Max(c[1], c[3]), 0, 1);
                if (alca == AlcaFigura.Caixa)
                {
                    dx = Math.Clamp(dx, -x0, 1 - x1);
                    dy = Math.Clamp(dy, -y0, 1 - y1);
                    return x with { Caixa = [x0 + dx, y0 + dy, x1 + dx, y1 + dy], Altura = Math.Clamp(x.Altura + dy, 0, 1) };
                }
                if (alca is AlcaFigura.CantoSuperiorEsquerdo or AlcaFigura.CantoInferiorEsquerdo) x0 = Math.Clamp(x0 + dx, 0, Math.Max(0, x1 - Minimo));
                else x1 = Math.Clamp(x1 + dx, Math.Min(1, x0 + Minimo), 1);
                if (alca is AlcaFigura.CantoSuperiorEsquerdo or AlcaFigura.CantoSuperiorDireito) y0 = Math.Clamp(y0 + dy, 0, Math.Max(0, y1 - Minimo));
                else y1 = Math.Clamp(y1 + dy, Math.Min(1, y0 + Minimo), 1);
                return x with { Caixa = [x0, y0, x1, y1] };
            }
            default:
                return x;
        }
    }

    /// <summary>O comando que grava o arrasto (null se nada mudou).</summary>
    public static Comando? ComandoDoArrasto(string figura, MarcaDesenho antes, MarcaDesenho depois, AlcaFigura alca)
    {
        ArgumentNullException.ThrowIfNull(antes);
        ArgumentNullException.ThrowIfNull(depois);
        var id = antes.Id ?? throw new ArgumentException("Marcação sem id.", nameof(antes));
        if (Igual(antes.Alvo, depois.Alvo) && Igual(antes.Caixa, depois.Caixa) && Igual(antes.Posicao, depois.Posicao) && antes.Lado == depois.Lado
            && Math.Abs(antes.Altura - depois.Altura) < 1e-6)
            return null;
        return alca switch
        {
            AlcaFigura.Numero => new MoverMarcacao(figura, id, Lado: depois.Lado, Altura: depois.Altura),
            AlcaFigura.Ponta or AlcaFigura.Haste => new MoverMarcacao(figura, id, Alvo: depois.Alvo),
            AlcaFigura.Texto => new MoverMarcacao(figura, id, Posicao: depois.Posicao),
            AlcaFigura.Caixa => new MoverMarcacao(figura, id, Caixa: depois.Caixa, Altura: depois.Altura),
            AlcaFigura.Nenhuma => null,
            _ => new RedimensionarMarcacao(figura, id, depois.Caixa!),
        };
    }

    /// <summary>A região mostrada durante o arrasto e gravada na soltura. Para um clique usa o quadrado
    /// padrão. Num traço horizontal ou vertical amplia apenas o eixo curto até o mínimo aceito.</summary>
    public static double[] CaixaDoArrasto(MedidasFigura m, Ponto a, Ponto b)
    {
        var (ax, ay) = m.ParaNormalizado(a);
        var (bx, by) = m.ParaNormalizado(b);
        var x0 = Math.Clamp(Math.Min(ax, bx), 0, 1);
        var y0 = Math.Clamp(Math.Min(ay, by), 0, 1);
        var x1 = Math.Clamp(Math.Max(ax, bx), 0, 1);
        var y1 = Math.Clamp(Math.Max(ay, by), 0, 1);
        var estreita = x1 - x0 < Minimo - 1e-12;
        var baixa = y1 - y0 < Minimo - 1e-12;
        if (estreita && baixa && CaixaDoClique(m, a) is { } clique) return clique;
        if (estreita)
        {
            x0 = Math.Clamp((x0 + x1 - Minimo) / 2, 0, 1 - Minimo);
            x1 = x0 + Minimo;
        }
        if (baixa)
        {
            y0 = Math.Clamp((y0 + y1 - Minimo) / 2, 0, 1 - Minimo);
            y1 = y0 + Minimo;
        }
        return [x0, y0, x1, y1];
    }

    /// <summary>O ponto está sobre a imagem (e não nas margens laterais, onde ficam os números)?</summary>
    public static bool DentroDaImagem(MedidasFigura m, Ponto p)
    {
        ArgumentNullException.ThrowIfNull(m);
        var (nx, ny) = m.ParaNormalizado(p);
        return nx is >= 0 and <= 1 && ny is >= 0 and <= 1;
    }

    /// <summary>A região de um clique sem arrasto com "Marcar região": um quadrado (na tela) de 12% do lado menor da imagem, no mínimo
    /// 24 px, centrado no clique e empurrado para dentro da imagem. Null fora da imagem.</summary>
    public static double[]? CaixaDoClique(MedidasFigura m, Ponto p)
    {
        ArgumentNullException.ThrowIfNull(m);
        if (!DentroDaImagem(m, p)) return null;
        var (nx, ny) = m.ParaNormalizado(p);
        var lado = Math.Max(24, Math.Min(m.LarguraImagem, m.AlturaImagem) * .12);
        var w = Math.Clamp(lado / m.LarguraImagem, Minimo, 1);
        var h = Math.Clamp(lado / m.AlturaImagem, Minimo, 1);
        var x0 = Math.Clamp(nx - w / 2, 0, 1 - w);
        var y0 = Math.Clamp(ny - h / 2, 0, 1 - h);
        return [x0, y0, x0 + w, y0 + h];
    }

    static bool Igual(double[]? a, double[]? b) =>
        a is null ? b is null : b is not null && a.Length == b.Length && a.Zip(b).All(z => Math.Abs(z.First - z.Second) < 1e-6);

    static double Distancia(Ponto a, Ponto b) => Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));

    static double DistanciaAoSegmento(Ponto p, Ponto a, Ponto b)
    {
        var vx = b.X - a.X;
        var vy = b.Y - a.Y;
        var l2 = vx * vx + vy * vy;
        if (l2 == 0) return Distancia(p, a);
        var t = Math.Clamp(((p.X - a.X) * vx + (p.Y - a.Y) * vy) / l2, 0, 1);
        return Distancia(p, new Ponto(a.X + t * vx, a.Y + t * vy));
    }
}
