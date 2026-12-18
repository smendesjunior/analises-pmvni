using System.Security.Cryptography;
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
    internal double X, Y, Nx, Ny;
    internal double LarguraSelo = CarimboAprovado.LarguraPt * MarcasAprovacao.DipPorPonto;
    internal double LarguraNotas = MarcasAprovacao.LarguraNotasDip;
    internal List<ObservacaoPrancha> Escolhidas = [];
    internal bool TemNotas => NotasPosicionadas && Escolhidas.Count > 0;
    internal bool FaltaPosicionar => !NotasPosicionadas && Escolhidas.Count > 0;
    internal bool Marcada => TemCarimbo || TemNotas;

    internal void Desfazer()
    {
        if (Escolhidas.Count == 0) TemCarimbo = false;
        else
        {
            NotasPosicionadas = false;
            Escolhidas.Clear();
        }
    }

    /// <summary>Passa a ter as mesmas observações de outra folha, na mesma largura de bloco. A posição é a desta folha: a que o bloco
    /// já tinha aqui ou, sem bloco posto, a que ainda vai ser escolhida. A outra folha não muda.</summary>
    internal void RepetirNotasDe(FolhaAprovacao origem)
    {
        Escolhidas = [.. origem.Escolhidas];
        LarguraNotas = origem.LarguraNotas;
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
    internal string? HashDaEntrada { get; private init; }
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

    internal static PranchaAprovacao Abrir(string caminho, DateTimeOffset quando)
    {
        var entrada = File.ReadAllBytes(caminho);
        var baseComRodape = CertificacaoPrancha.AplicarRodapeInstitucional(entrada, quando);
        return new(caminho, baseComRodape, PeticaoDaPrancha.Identificar(caminho) ?? "",
            CarimboAprovado.DimensoesVisiveis(baseComRodape))
        {
            HashDaEntrada = Convert.ToHexStringLower(SHA256.HashData(entrada))
        };
    }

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

    /// <summary>A primeira folha da emissão com observações escolhidas, de onde <paramref name="atual"/> pode repeti-las; nulo quando
    /// nenhuma folha tem observações ou quando a primeira é a própria <paramref name="atual"/>.</summary>
    internal FolhaAprovacao? PrimeiraComNotas(FolhaAprovacao atual)
    {
        var primeira = Folhas.FirstOrDefault(f => f.Escolhidas.Count > 0);
        return ReferenceEquals(primeira, atual) ? null : primeira;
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
            itens.Add(new CopiaAprovacao(destino, previas[arquivo], CopiaAprovacao.EstadoDoDestino(destino),
                arquivo.Caminho, arquivo.HashDaEntrada, arquivo.Peticao.Trim(), arquivo.Marcacoes()));
        }
        return new EmissaoAprovacao(pasta, itens);
    }
}

internal sealed record CopiaAprovacao(string Destino, byte[] Desenhada, EstadoDisco? Anterior,
    string Origem, string? HashDaEntrada, string Peticao, MarcacaoAprovacao[] Marcas)
{
    internal bool Substituir => Anterior is not null;
    internal int Pagina => Marcas[^1].Pagina;

    internal static EstadoDisco? EstadoDoDestino(string caminho)
    {
        try { return EstadoDisco.Ler(caminho); }
        catch (FileNotFoundException) { return null; }
    }

    internal void ConferirDestino()
    {
        var atual = EstadoDoDestino(Destino);
        if (Anterior is null ? atual is not null : !Anterior.MesmoConteudo(atual))
            throw new IOException($"O destino {Path.GetFileName(Destino)} mudou desde a confirmação. Confira a pasta antes de emitir novamente.");
    }

    internal byte[] Assinar(CertificadoAberto signatario, DateTimeOffset quando, bool mostrarCertificado, string? matricula)
    {
        // O original pode ser grande. Releia uma prancha por vez e exija o mesmo conteúdo visto na revisão.
        var entrada = File.ReadAllBytes(Origem);
        if (Convert.ToHexStringLower(SHA256.HashData(entrada)) != HashDaEntrada)
            throw new IOException($"A prancha {Path.GetFileName(Origem)} mudou durante a revisão. Abra a versão atual e confira as marcações.");
        var baseComRodape = CertificacaoPrancha.AplicarRodapeInstitucional(entrada, quando);
        var definitiva = CarimboAprovado.DesenharLote(baseComRodape, Marcas, Peticao, signatario, quando, mostrarCertificado, matricula);
        return CarimboAprovado.Assinar(definitiva, Pagina, signatario, quando).Pdf;
    }
}
