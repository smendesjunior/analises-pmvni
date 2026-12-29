using System.Diagnostics;

namespace Pmvni.App;

/// <summary>Progresso da barra entre compacta (0) e aberta (1), medido a partir do primeiro quadro.</summary>
internal sealed class TransicaoDoTrilho
{
    long? inicio;
    double origem, destino;
    internal double Abertura { get; private set; }
    internal bool EmCurso => Abertura != destino;
    internal bool Abrindo => destino == 1;
    internal double Duracao => (Abrindo ? 255 : 205) * Math.Abs(destino - origem);

    internal void Iniciar(bool abrir)
    {
        var novo = abrir ? 1 : 0;
        if (novo == destino) return;
        destino = novo;
        origem = Abertura;
        inicio = null;
    }

    internal void Concluir(bool aberta) => Abertura = destino = aberta ? 1 : 0;

    // Os nomes longos podem precisar de toda a largura entre o ícone e o selo.
    internal static double ProgressoRotulo(int indice, double abertura, double minimo)
    {
        if (abertura >= 1) return 1;
        var inicio = Math.Max(minimo, .45 + Math.Min(indice, 14) * .022);
        return abertura <= inicio ? 0 : Math.Min(1, (abertura - inicio) / Math.Min(.3, 1 - inicio));
    }

    internal void Avancar(long agora)
    {
        if (!EmCurso) return;
        // Carregar um módulo durante o clique pode ocupar a UI antes do próximo quadro.
        // Esse tempo não faz parte da animação de recolher a barra.
        inicio ??= agora;
        var t = Stopwatch.GetElapsedTime(inicio.Value, agora).TotalMilliseconds / Duracao;
        // A curva começa e termina em repouso, inclusive ao inverter o gesto.
        Abertura = Amostra(t);
    }

    internal double Amostra(double t) => t >= 1 ? destino : origem + (destino - origem) * t * t * (3 - 2 * t);
}
