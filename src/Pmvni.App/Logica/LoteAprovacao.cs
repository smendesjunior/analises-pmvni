using Pmvni.Revisao;

namespace Pmvni.App;

/// <summary>Cada folha tem suas próprias marcas em DIP. Trocar de folha troca só o rascunho em tela.</summary>
internal sealed class FolhaAprovacao(PranchaAprovacao arquivo, int pagina, double largura, double altura)
{
    internal PranchaAprovacao Arquivo { get; } = arquivo;
    internal int Pagina { get; } = pagina;
    internal double Largura { get; } = largura;
    internal double Altura { get; } = altura;

    internal bool TemCarimbo, NotasPosicionadas;
    // Pedido na escolha das observações enquanto o bloco ainda não tem posição: o clique que o posiciona repete-o nas outras folhas.
    internal bool RepetirAoPosicionar;
    internal double X, Y, Nx, Ny;
    internal double LarguraSelo = CarimboAprovado.LarguraPt * MarcasAprovacao.DipPorPonto;
    internal double LarguraNotas = MarcasAprovacao.LarguraNotasDip;
    internal List<ObservacaoPrancha> Escolhidas = [];
    internal bool TemNotas => NotasPosicionadas && Escolhidas.Count > 0;
    internal bool FaltaPosicionar => !NotasPosicionadas && Escolhidas.Count > 0;
    internal bool Marcada => TemCarimbo || TemNotas;

    internal void Desfazer()
    {
        RepetirAoPosicionar = false;
        if (Escolhidas.Count == 0) TemCarimbo = false;
        else
        {
            NotasPosicionadas = false;
            Escolhidas.Clear();
        }
    }

    internal MarcacaoAprovacao ParaPdf()
    {
        if (FaltaPosicionar || !Marcada) throw new InvalidOperationException("Posicione as marcações da folha.");
        PdfSharp.Drawing.XRect? area = null;
        if (TemNotas)
        {
            var bloco = MarcasAprovacao.NotasEmPontos(Nx, Ny, Largura, Altura, LarguraNotas);
            area = new PdfSharp.Drawing.XRect(bloco.X, bloco.Y, bloco.Largura, bloco.Altura);
        }
        var larguraPt = Math.Min(LarguraSelo / MarcasAprovacao.DipPorPonto,
            Math.Min(Largura, Altura * CarimboAprovado.LarguraPt / CarimboAprovado.AlturaPt));
        var selo = MarcasAprovacao.CarimboEmPontos(X, Y, Largura, Altura, larguraPt);
        return new MarcacaoAprovacao(Pagina, TemCarimbo, selo.X, selo.Y, area, Escolhidas.ToArray(), larguraPt);
    }
}

internal sealed class PranchaAprovacao
{
    internal string Caminho { get; }
    internal string Nome => Path.GetFileName(Caminho);
    internal byte[] Original { get; }
    internal string Peticao { get; set; }
    internal FolhaAprovacao[] Folhas { get; }

    internal PranchaAprovacao(string caminho, byte[] original, string peticao, (double Largura, double Altura)[] dimensoes)
    {
        Caminho = caminho;
        Original = original;
        Peticao = peticao;
        if (dimensoes.Length == 0) throw new InvalidDataException($"O arquivo {Nome} não tem páginas.");
        Folhas = dimensoes.Select((d, i) => new FolhaAprovacao(this, i, d.Largura, d.Altura)).ToArray();
    }

    internal MarcacaoAprovacao[] Marcacoes() => Folhas.Where(f => f.Marcada).Select(f => f.ParaPdf()).ToArray();

    internal string Resumo()
    {
        var faltantes = Folhas.Where(f => !f.TemCarimbo).Select(f => f.Pagina + 1).ToArray();
        static string Quantidade(int n, string um, string varios) => $"{n} {(n == 1 ? um : varios)}";
        var folhas = Quantidade(Folhas.Length, "folha", "folhas");
        var carimbos = Quantidade(Folhas.Length - faltantes.Length, "carimbo", "carimbos");
        var notas = Quantidade(Folhas.Sum(f => f.Escolhidas.Count), "observação", "observações");
        var resumo = $"{Nome} · petição {Peticao.Trim()}\n{folhas}, {carimbos} e {notas}";
        return faltantes.Length == 0 ? resumo : resumo + (faltantes.Length == 1 ? "\nFolha" : "\nFolhas") +
            " sem carimbo — " + string.Join(", ", faltantes);
    }
}

internal sealed class LoteAprovacao(IReadOnlyList<PranchaAprovacao> arquivos)
{
    internal IReadOnlyList<PranchaAprovacao> Arquivos { get; } = arquivos;
    internal FolhaAprovacao[] Folhas { get; } = arquivos.SelectMany(a => a.Folhas).ToArray();

    /// <summary>Repete nas outras folhas de todos os PDFs as observações de <paramref name="origem"/>, substituindo as que elas tiverem: a
    /// mesma escolha, a mesma largura e a mesma posição, ajustada só o necessário para o bloco caber em folhas de outro tamanho. Sem
    /// observações na origem, as outras folhas também ficam sem. O carimbo de cada folha não muda, e depois cada folha segue independente.
    /// <paramref name="altura"/> dá a altura do bloco (DIP) na largura em que ele é mostrado.</summary>
    internal void RepetirNotas(FolhaAprovacao origem, Func<double, double> altura)
    {
        if (origem.FaltaPosicionar) throw new InvalidOperationException("Posicione as observações desta folha antes de repeti-las.");
        origem.RepetirAoPosicionar = false;
        foreach (var folha in Folhas)
        {
            if (ReferenceEquals(folha, origem)) continue;
            folha.RepetirAoPosicionar = false;
            folha.Escolhidas = [.. origem.Escolhidas];
            folha.NotasPosicionadas = origem.TemNotas;
            if (!origem.TemNotas) continue;
            folha.LarguraNotas = origem.LarguraNotas;
            double larguraFolha = folha.Largura * MarcasAprovacao.DipPorPonto, alturaFolha = folha.Altura * MarcasAprovacao.DipPorPonto;
            var largura = Math.Min(origem.LarguraNotas, larguraFolha);
            (folha.Nx, folha.Ny) = MarcasAprovacao.Limitar(origem.Nx, origem.Ny, larguraFolha, alturaFolha, largura, altura(largura));
        }
    }

    // Como antes, um PDF pode ter folhas sem marcas ou só com notas. O resumo as identifica antes da emissão.
    internal (FolhaAprovacao Folha, string Motivo)? Pendencia()
    {
        foreach (var arquivo in Arquivos)
        {
            var pendente = arquivo.Folhas.FirstOrDefault(f => f.FaltaPosicionar);
            if (pendente is not null) return (pendente, "Clique na folha para posicionar as observações ou pressione Esc para descartá-las.");
            if (!arquivo.Folhas.Any(f => f.Marcada)) return (arquivo.Folhas[0], "Posicione um carimbo ou observações neste PDF.");
            if (string.IsNullOrWhiteSpace(arquivo.Peticao)) return (arquivo.Folhas[0], "Informe a petição deste PDF.");
        }
        return null;
    }

    internal EmissaoAprovacao PrepararEmissao(string pasta, IReadOnlyDictionary<PranchaAprovacao, byte[]> previas)
    {
        var destinos = Arquivos.Select(a => Path.GetFullPath(a.Caminho)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var itens = new List<CopiaAprovacao>();
        foreach (var arquivo in Arquivos)
        {
            var nome = Path.GetFileNameWithoutExtension(arquivo.Caminho);
            var destino = Path.GetFullPath(Path.Combine(pasta, nome.ToUpperInvariant() + " - APROVADO - PARA COASSINATURA.PDF"));
            if (!destinos.Add(destino))
                throw new IOException("Dois arquivos da seleção têm o mesmo destino. Escolha arquivos com nomes distintos.");
            itens.Add(new CopiaAprovacao(destino, previas[arquivo], arquivo.Folhas.Last(f => f.Marcada).Pagina, File.Exists(destino)));
        }
        return new EmissaoAprovacao(pasta, itens);
    }
}

internal sealed record CopiaAprovacao(string Destino, byte[] Desenhada, int Pagina, bool Substituir);
internal sealed record EmissaoAprovacao(string Pasta, IReadOnlyList<CopiaAprovacao> Itens);
