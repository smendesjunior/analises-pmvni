namespace Pmvni.App;

[Flags]
internal enum AjusteDeLayout
{
    Nenhum = 0, Margens = 1, Largura = 2, Pesquisa = 4, Atalho = 8, Dica = 16,
    Regioes = 32, Lista = 64, JanelaGrupo = 128, Escala = 256,
}

/// <summary>Só na thread da interface. Guarde os motivos, nunca medidas intermediárias do arraste.</summary>
internal sealed class FilaDeLayout(Func<bool> agendar)
{
    AjusteDeLayout pendentes;

    internal void Solicitar(AjusteDeLayout ajuste)
    {
        if (ajuste == AjusteDeLayout.Nenhum) return;
        var primeiro = pendentes == AjusteDeLayout.Nenhum;
        pendentes |= ajuste;
        if (primeiro && !agendar()) pendentes = AjusteDeLayout.Nenhum;
    }

    internal AjusteDeLayout Retirar()
    {
        // Libere a fila antes de aplicar. Uma nova medição pode pedir outra passada.
        var ajustes = pendentes;
        pendentes = AjusteDeLayout.Nenhum;
        return ajustes;
    }
}

/// <summary>Medidas da janela em pixels da tela e dos controles em DIPs.</summary>
internal static class LayoutDaJanela
{
    // O WinUI só aceita larguras finitas e não negativas. Descarte a medição inteira se um lado for inválido.
    internal static (double Esquerda, double Direita)? MargensDoTitulo(int esquerda, int direita, double escala)
    {
        if (esquerda < 0 || direita < 0 || !double.IsFinite(escala) || escala <= 0) return null;
        var e = esquerda / escala;
        var d = direita / escala;
        return double.IsFinite(e) && double.IsFinite(d) ? (e, d) : null;
    }

    // Uma janela gravada em outro monitor pode ter só uma borda dentro da nova área útil.
    internal static JanelaGuardada Restaurar(JanelaGuardada salva, int esquerda, int topo, int largura, int altura)
    {
        var l = Math.Min(salva.Largura, largura);
        var a = Math.Min(salva.Altura, altura);
        return salva with
        {
            X = Math.Clamp(salva.X, esquerda, esquerda + largura - l),
            Y = Math.Clamp(salva.Y, topo, topo + altura - a),
            Largura = l,
            Altura = a,
        };
    }

    // As margens do resultado ocupam 20 e as bordas da moldura mais 2.
    // Reserve 120 para digitar sempre que couber, mantendo as reticências e a dica.
    internal static double LimiteResultado(double larguraDaBusca) => Math.Clamp(larguraDaBusca - 142, 24, 200);

    internal static bool FaixaCompacta(double largura, string rotulos, Modulo modulo, bool? escolhaPdf) =>
        modulo == Modulo.Pdf && escolhaPdf is bool escolha ? escolha
            : rotulos switch { "sempre" => false, "icones" => true, _ => largura < 1000 };
}
