namespace Pmvni.App;

/// <summary>Dimensões em DIPs da superfície inteira, incluindo a moldura que envolve o WebView2.</summary>
internal readonly record struct DisposicaoVisor(double Largura, double Altura, bool FichaAberta, double Ficha = 300, double Painel = DisposicaoVisor.LarguraCamadas)
{
    public const int LarguraCamadas = 336;
    public const int Borda = 1, Margem = 6, Espaco = 8, AlturaBotao = 32, LarguraIcone = 36;
    public int LarguraFicha => Math.Min((int)Math.Round(Ficha), (int)(Largura / 2));
    public int Direita => FichaAberta ? LarguraFicha + Margem : 0;
    public bool RodapeFixo => Altura - 2 * Margem >= 350;
    int Livre => (int)Largura - Direita;

    // Na primeira linha reservamos 160 para a busca e 96 para as ferramentas e os recuos.
    public bool Estreita => Livre < 350 + 160 + 96;
    public int Topo => Estreita ? Margem + AlturaBotao + Espaco : Margem;
    public int TopoCamadas => Topo + AlturaBotao + Espaco;
    // Em mapas baixos as ferramentas do HTML usam duas colunas de 32.
    public int LarguraPainel => Math.Clamp(Livre - 2 * Margem - Espaco -
        (Altura - 2 * Borda <= 355 ? 66 : 38), 0, (int)Math.Round(Painel));

    // A segunda linha encolhe primeiro os rótulos. Satélite também existe na lista de camadas.
    const int Reserva = 2 * Margem + 2 * Espaco + 38 + Espaco;
    public int Camadas => Livre >= Reserva + 100 + 2 * LarguraIcone ? 100 : LarguraIcone;
    public int Satelite => Livre >= Reserva + 100 + 96 + LarguraIcone ? 96 :
        Livre >= 2 * Margem + 2 * Espaco + 3 * LarguraIcone ? LarguraIcone : 0;
    public int Rua => Livre >= Reserva + 100 + 96 + 120 ? 120 :
        Livre >= 2 * Margem + Espaco + 2 * LarguraIcone ? LarguraIcone : 0;
    public int InicioSatelite => Margem + Camadas + Espaco;
    public int InicioRua => InicioSatelite + (Satelite > 0 ? Satelite + Espaco : 0);
    public int RecuoBusca => Math.Max(0, Math.Min(Livre, InicioRua + (Rua > 0 ? Rua + Espaco : 0)) - Borda);
}
