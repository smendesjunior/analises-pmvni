using System.Globalization;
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
    internal int RotacaoSelo { get; private set; }
    internal double LarguraNotas = MarcasAprovacao.LarguraNotasDip;
    internal List<ObservacaoPrancha> Escolhidas = [];
    internal bool TemNotas => NotasPosicionadas && Escolhidas.Count > 0;
    internal bool FaltaPosicionar => !NotasPosicionadas && Escolhidas.Count > 0;
    internal bool Marcada => TemCarimbo || TemNotas;

    // Só as marcações desta folha entram no histórico. As observações são imutáveis,
    // mas a lista de cada passo precisa ser independente da seleção em edição.
    readonly record struct Estado((bool Tem, double X, double Y, double Largura, int Rotacao) Selo,
        (bool Postas, double X, double Y, double Largura) Notas, ObservacaoPrancha[] Escolhidas);
    readonly Stack<Estado> desfazer = new(), refazer = new();
    internal bool PodeDesfazer => desfazer.Count > 0;
    internal bool PodeRefazer => refazer.Count > 0;
    Estado Capturar() => new((TemCarimbo, X, Y, LarguraSelo, RotacaoSelo),
        (NotasPosicionadas, Nx, Ny, LarguraNotas), [.. Escolhidas]);

    void Restaurar(Estado estado)
    {
        (TemCarimbo, X, Y, LarguraSelo, RotacaoSelo) = estado.Selo;
        (NotasPosicionadas, Nx, Ny, LarguraNotas) = estado.Notas;
        Escolhidas = [.. estado.Escolhidas];
    }

    internal void Alterar(Action editar)
    {
        var antes = Capturar();
        try { editar(); }
        catch { Restaurar(antes); throw; }
        if (antes.Selo == (TemCarimbo, X, Y, LarguraSelo, RotacaoSelo) &&
            antes.Notas == (NotasPosicionadas, Nx, Ny, LarguraNotas) && antes.Escolhidas.SequenceEqual(Escolhidas)) return;
        // Escolher um bloco novo e clicar para posicioná-lo são uma inclusão. Desfazer
        // deve retirar o bloco, sem deixá-lo de novo preso ao ponteiro. Se houve outra
        // operação entre a escolha e o clique, preserve o passo intermediário.
        var completouInclusao = !antes.Notas.Postas && antes.Escolhidas.Length > 0 && TemNotas &&
            desfazer.TryPeek(out var inicio) && inicio.Escolhidas.Length == 0 && inicio.Selo == antes.Selo;
        if (!completouInclusao) desfazer.Push(antes);
        refazer.Clear();
    }

    void Percorrer(Stack<Estado> origem, Stack<Estado> destino)
    {
        if (!origem.TryPop(out var estado)) return;
        destino.Push(Capturar());
        Restaurar(estado);
    }

    internal void Desfazer() => Percorrer(desfazer, refazer);
    internal void Refazer() => Percorrer(refazer, desfazer);

    internal void GirarCarimbo()
    {
        if (!TemCarimbo) return;
        Alterar(() =>
        {
            var antes = CarimboAprovado.Caixa(LarguraSelo, RotacaoSelo);
            RotacaoSelo = (RotacaoSelo + 90) % 360;
            var largura = Largura * MarcasAprovacao.DipPorPonto;
            var altura = Altura * MarcasAprovacao.DipPorPonto;
            LarguraSelo = MarcasAprovacao.AjustarLarguraCarimbo(LarguraSelo, largura, altura, RotacaoSelo);
            var depois = CarimboAprovado.Caixa(LarguraSelo, RotacaoSelo);
            // Mantém o centro, exceto quando é preciso trazer a caixa de volta para dentro da folha.
            (X, Y) = MarcasAprovacao.Limitar(X + (antes.Largura - depois.Largura) / 2,
                Y + (antes.Altura - depois.Altura) / 2, largura, altura, depois.Largura, depois.Altura);
        });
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
        var larguraPt = MarcasAprovacao.AjustarLarguraCarimbo(LarguraSelo / MarcasAprovacao.DipPorPonto, Largura, Altura, RotacaoSelo);
        var selo = MarcasAprovacao.CarimboEmPontos(X, Y, Largura, Altura, larguraPt, RotacaoSelo);
        return new MarcacaoAprovacao(Pagina, TemCarimbo, selo.X, selo.Y, area, Escolhidas.ToArray(), larguraPt, RotacaoSelo);
    }
}

internal sealed class PranchaAprovacao
{
    internal string Caminho { get; }
    internal string Nome => Path.GetFileName(Caminho);
    readonly PdfReservado original;
    readonly ReservaDePranchas? reserva;
    internal byte[] Original => original.Ler();
    internal PdfReservado ReservarPrevia(byte[] pdf) => reserva?.Guardar(Caminho, true, pdf) ?? new PdfReservado(pdf);
    internal string? HashDaEntrada { get; private init; }
    internal string Peticao { get; set; }
    internal string? AvisoPeticao { get; private init; }
    internal string Profissional { get; set; } = "";
    internal string Requerente { get; set; } = "";
    // A edição preserva o que foi digitado. A conferência e a emissão mostram só os nomes publicáveis.
    internal string ProfissionalPublico => LeitorDadosPrancha.NomeSeguro(Profissional);
    internal string RequerentePublico => LeitorDadosPrancha.NomeSeguro(Requerente);
    static readonly string[] FormatosAlvara = ["d/M/yyyy", "ddMMyyyy", "d M yyyy", "d-M-yyyy", "d.M.yyyy"];

    // Só normaliza datas completas. Uma entrada inválida permanece disponível para correção.
    internal static string NormalizarDataAlvara(string valor)
    {
        var texto = valor.Trim();
        return DateOnly.TryParseExact(texto, FormatosAlvara, CultureInfo.InvariantCulture, DateTimeStyles.None, out var data)
            ? data.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture) : texto;
    }

    internal string DataAlvara
    {
        get;
        set => field = NormalizarDataAlvara(value);
    } = "";
    internal DateOnly? Alvara => DateOnly.TryParseExact(DataAlvara, "dd/MM/yyyy", CultureInfo.InvariantCulture,
        DateTimeStyles.None, out var data) ? data : null;
    internal string? Url { get; set; }
    internal string? IdDrive { get; set; }
    internal FolhaAprovacao[] Folhas { get; }

    internal PranchaAprovacao(string caminho, byte[] original, string peticao, (double Largura, double Altura)[] dimensoes,
        ReservaDePranchas? reserva = null)
    {
        Caminho = caminho;
        this.reserva = reserva;
        this.original = reserva?.Guardar(caminho, false, original) ?? new PdfReservado(original);
        Peticao = peticao;
        if (dimensoes.Length == 0) throw new InvalidDataException($"O arquivo {Nome} não tem páginas.");
        Folhas = dimensoes.Select((d, i) => new FolhaAprovacao(this, i, d.Largura, d.Altura)).ToArray();
    }

    internal MarcacaoAprovacao[] Marcacoes() => Folhas.Where(f => f.Marcada).Select(f => f.ParaPdf()).ToArray();

    internal static (string Peticao, string? Aviso) ResolverPeticao(string impressa, bool revisar, string? caminho)
    {
        if (revisar) return ("", "A leitura da petição no PDF foi inconclusiva ou encontrou números diferentes. Confira o campo.");
        if (impressa.Length == 0) return (caminho ?? "", null);
        if (caminho != null && !string.Equals(caminho, impressa, StringComparison.OrdinalIgnoreCase))
            return ("", $"A petição do PDF ({impressa}) difere da indicada no caminho ({caminho}). Confira o campo.");
        return (impressa, null);
    }

    internal static PranchaAprovacao Abrir(string caminho, DateTimeOffset quando, CancellationToken ct = default, ReservaDePranchas? reserva = null)
    {
        var entrada = ReservaDePranchas.LerEntrada(caminho, ct);
        ct.ThrowIfCancellationRequested();
        var baseComRodape = CertificacaoPrancha.AplicarRodapeInstitucional(entrada, quando);
        var dados = LeitorDadosPrancha.Ler(entrada, out var revisar, ct);
        var (peticao, aviso) = ResolverPeticao(dados.Peticao, revisar, PeticaoDaPrancha.Identificar(caminho));
        ct.ThrowIfCancellationRequested();
        return new(caminho, baseComRodape, peticao, CarimboAprovado.DimensoesVisiveis(baseComRodape), reserva)
        {
            AvisoPeticao = aviso,
            Profissional = dados.Profissional,
            Requerente = dados.Requerente,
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
        var identificacao = string.IsNullOrWhiteSpace(Peticao) ? Nome : $"{Nome} · petição {Peticao.Trim()}";
        if (ProfissionalPublico is { Length: > 0 } profissional) identificacao += $"\nProfissional: {profissional}";
        if (RequerentePublico is { Length: > 0 } requerente) identificacao += $"\nRequerente ou proprietário: {requerente}";
        var resumo = $"{identificacao}\n{folhas}, {carimbos} e {notas}";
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

    internal enum Campo { Marcacoes, Alvara }

    internal (FolhaAprovacao Folha, string Motivo, Campo Alvo)? Pendencia(bool exigirQr = false)
    {
        foreach (var arquivo in Arquivos)
        {
            var pendente = arquivo.Folhas.FirstOrDefault(f => f.FaltaPosicionar);
            if (pendente is not null) return (pendente, "Clique na folha para posicionar as observações ou pressione Esc para descartá-las.", Campo.Marcacoes);
            if ((exigirQr || arquivo.Url != null) && !arquivo.Folhas.Any(f => f.TemCarimbo))
                return (arquivo.Folhas[0], "Posicione o carimbo com QR em pelo menos uma folha deste PDF.", Campo.Marcacoes);
            if (!arquivo.Folhas.Any(f => f.Marcada))
                return (arquivo.Folhas[0], "Posicione um carimbo ou observações neste PDF.", Campo.Marcacoes);
            if (arquivo.DataAlvara.Length != 0 && arquivo.Alvara == null)
                return (arquivo.Folhas[0], "Confira a data do alvará. Use dd/mm/aaaa ou deixe em branco se ainda não foi emitido.", Campo.Alvara);
        }
        return null;
    }

    internal EmissaoAprovacao PrepararEmissao(string pasta, IReadOnlyDictionary<PranchaAprovacao, byte[]> previas) =>
        PrepararEmissao(pasta, a => new PdfReservado(previas[a]));

    internal EmissaoAprovacao PrepararEmissao(string pasta, Func<PranchaAprovacao, PdfReservado> previa)
    {
        var destinos = Arquivos.Select(a => Path.GetFullPath(a.Caminho)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var itens = new List<CopiaAprovacao>();
        foreach (var arquivo in Arquivos)
        {
            var nome = Path.GetFileNameWithoutExtension(arquivo.Caminho);
            var destino = Path.GetFullPath(Path.Combine(pasta, nome.ToUpperInvariant() + " - APROVADO.PDF"));
            if (!destinos.Add(destino))
                throw new IOException("Dois arquivos da seleção têm o mesmo destino. Escolha arquivos com nomes distintos.");
            itens.Add(new CopiaAprovacao(destino, previa(arquivo), CopiaAprovacao.EstadoDoDestino(destino),
                arquivo.Caminho, arquivo.HashDaEntrada, arquivo.Peticao.Trim(), arquivo.Marcacoes(), arquivo.Alvara, arquivo.Url, arquivo.IdDrive)
            {
                Profissional = arquivo.ProfissionalPublico,
                Requerente = arquivo.RequerentePublico,
            });
        }
        return new EmissaoAprovacao(pasta, itens);
    }
}

internal sealed record CopiaAprovacao(string Destino, PdfReservado Previa, EstadoDisco? Anterior,
    string Origem, string? HashDaEntrada, string Peticao, MarcacaoAprovacao[] Marcas,
    DateOnly? Alvara = null, string? Url = null, string? IdDrive = null)
{
    internal byte[] Desenhada => Previa.Ler();
    internal string Profissional { get; init; } = "";
    internal string Requerente { get; init; } = "";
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
        var entrada = ReservaDePranchas.LerEntrada(Origem, default);
        if (Convert.ToHexStringLower(SHA256.HashData(entrada)) != HashDaEntrada)
            throw new IOException($"A prancha {Path.GetFileName(Origem)} mudou durante a revisão. Abra a versão atual e confira as marcações.");
        var baseComRodape = CertificacaoPrancha.AplicarRodapeInstitucional(entrada, quando);
        var definitiva = CarimboAprovado.DesenharLote(baseComRodape, Marcas, Peticao, signatario, quando,
            mostrarCertificado, matricula, Alvara, Url, IdDrive, profissional: Profissional, requerente: Requerente);
        return CarimboAprovado.Assinar(definitiva, Pagina, signatario, quando).Pdf;
    }
}
