namespace Pmvni.App;

/// <summary>A aba ativa usa toda a área à direita das pastas, inclusive durante a pesquisa.</summary>
internal readonly record struct DisposicaoCorreio(bool Pastas, bool Lista, bool Leitura, bool PastasTemporarias,
    double LarguraPastas, double LarguraLista)
{
    internal const int Divisor = 8;
    const int PastasComOutroPainel = 540;
    const int PastasFixas = 862;

    internal bool SomentePastas => Pastas && !Lista && !Leitura;

    // Se uma consulta ainda estiver aberta, Esc só a fecha, mesmo durante um redimensionamento.
    internal bool AlternarTemporarias(ref bool abertas)
    {
        if (!PastasTemporarias && !abertas) return false;
        abertas = !abertas;
        return true;
    }

    internal static DisposicaoCorreio Calcular(double largura, bool lendo, bool leituraAmpla,
        bool recolhidas, bool exibirPastas, double larguraPastas)
    {
        // A leitura ampla recolhe também as pastas. Consultá-las em uma janela
        // estreita ou nesse modo não altera a preferência da aba da lista.
        bool temporarias = lendo && leituraAmpla || largura < PastasFixas;
        bool pastas = temporarias ? exibirPastas : !recolhidas;
        bool soPastas = pastas && largura < PastasComOutroPainel;
        bool lista = !soPastas && !lendo;
        bool leitor = !soPastas && lendo;

        double reserva = (lendo ? 360 : 302) + Divisor;
        double esquerda = !pastas ? 0 : soPastas ? largura :
            Math.Clamp(larguraPastas, 170, Math.Clamp(largura - reserva, 170, 390));
        double meio = lista ? largura - esquerda - (pastas ? Divisor : 0) : 0;
        return new(pastas, lista, leitor, temporarias, esquerda, meio);
    }
}
