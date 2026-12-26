namespace Pmvni.App;

/// <summary>Decide quais painéis cabem sem alterar as larguras escolhidas pelo usuário.</summary>
internal readonly record struct DisposicaoCorreio(bool Pastas, bool Lista, bool Leitura, bool PastasTemporarias,
    double LarguraPastas, double LarguraLista)
{
    internal const int Divisor = 8;
    const int PastasComOutroPainel = 540;
    const int ListaComLeitura = 684;
    const int TresPaineis = 862;

    internal bool SomentePastas => Pastas && !Lista && !Leitura;

    // Se uma consulta ainda estiver aberta, Esc só a fecha, mesmo durante um redimensionamento.
    internal bool AlternarTemporarias(ref bool abertas)
    {
        if (!PastasTemporarias && !abertas) return false;
        abertas = !abertas;
        return true;
    }

    internal static DisposicaoCorreio Calcular(double largura, bool lendo, bool leituraAmpla,
        bool recolhidas, bool exibirPastas, double larguraPastas, double larguraLista, bool pesquisa = false)
    {
        // Na leitura ampla ou com menos de três colunas, Pastas é uma consulta temporária.
        // Se a largura voltar a comportar três colunas, vale a preferência persistida.
        bool ampla = lendo && (leituraAmpla || largura < ListaComLeitura);
        bool temporarias = ampla || largura < TresPaineis;
        bool pastas = temporarias ? exibirPastas : !recolhidas;
        bool soPastas = pastas && largura < PastasComOutroPainel;
        bool lista = !soPastas && !ampla;
        // Uma consulta não deve reservar um leitor vazio nem abrir a primeira mensagem para preenchê-lo.
        bool leitor = !soPastas && (!pesquisa || lendo) && (ampla || largura >= (pastas ? TresPaineis : ListaComLeitura));

        // Reserve espaço para o painel vizinho e para os divisores visíveis.
        double reserva = !leitor ? 302 + Divisor : !lista ? 360 + Divisor : 260 + 376 + 2 * Divisor;
        double esquerda = !pastas ? 0 : soPastas ? largura :
            Math.Clamp(larguraPastas, 170, Math.Clamp(largura - reserva, 170, 390));
        double meio = !lista ? 0 : !leitor ? largura - esquerda - (pastas ? Divisor : 0) :
            Math.Clamp(larguraLista, 260, Math.Clamp(largura - esquerda - 380 - Divisor, 260, 580));
        return new(pastas, lista, leitor, temporarias, esquerda, meio);
    }
}
