using System.Collections.Concurrent;
using System.Globalization;
using NetTopologySuite.Geometries;
using NetTopologySuite.Index.Strtree;

namespace Pmvni.Imoveis;

/// <summary>Uma camada carregada: as feições com geometria e o índice espacial.</summary>
public sealed class CamadaCarregada
{
    public Camada Camada { get; }
    public ArquivoFonte Fonte { get; }
    public IReadOnlyList<Feicao> Feicoes { get; }
    public bool Geografica { get; }
    public bool CoberturaIncompleta { get; init; }
    readonly STRtree<Feicao> indice = new();

    public CamadaCarregada(Camada camada, ArquivoFonte fonte, IReadOnlyList<Feicao> feicoes, bool geografica)
    {
        Camada = camada;
        Fonte = fonte;
        Feicoes = feicoes;
        Geografica = geografica;
        foreach (var f in feicoes) if (f.Geometria is { IsEmpty: false } g) indice.Insert(g.EnvelopeInternal, f);
        indice.Build();
    }

    public IEnumerable<Feicao> Perto(Envelope e) => indice.Query(e);
}

/// <summary>A base QGIS da pasta escolhida: o cadastro (SQLite) e as camadas vetoriais, carregados uma vez (somente leitura) e mantidos
/// enquanto a pasta não muda. Camada que falta ou não abre fica de fora com aviso; o relatório diz o que não foi consultado.</summary>
public sealed class BaseQgis
{
    public MobilidadePmu Mobilidade { get; private set; } = new();
    public Inventario Inventario { get; }
    public string Identidade => Inventario.Identidade;
    public Cadastro Cadastro { get; }
    public DateTimeOffset LidaEm { get; }
    readonly Dictionary<Camada, CamadaCarregada> camadas = [];
    readonly Dictionary<string, List<Feicao>> lotesPorInscricao = new(StringComparer.Ordinal);
    readonly Dictionary<string, List<Feicao>> lotesPorTerreno = new(StringComparer.Ordinal);
    readonly Dictionary<string, List<Feicao>> edificacoesPorInscricao = new(StringComparer.Ordinal);
    readonly Dictionary<int, int> posicoesDosLotes = [];
    readonly Dictionary<long, List<RegistroCadastro>> candidatosPorNumero = [];
    readonly ConcurrentDictionary<Feicao, Feicao?> lotesDasEdificacoes = new(ReferenceEqualityComparer.Instance);
    public IReadOnlyList<string> Avisos { get; }
    internal bool LeituraIncompleta { get; private set; }

    BaseQgis(Inventario inventario, Cadastro cadastro, List<string> avisos)
    {
        Inventario = inventario;
        Cadastro = cadastro;
        Avisos = avisos;
        LidaEm = DateTimeOffset.Now;
    }

    public CamadaCarregada? this[Camada c] => camadas.GetValueOrDefault(c);

    /// <summary>Índice do registro no SHP/DBF para a posição no visor, que omite registros sem geometria válida.</summary>
    public int? PosicaoDaFeicaoLote(int indice) => posicoesDosLotes.TryGetValue(indice, out var posicao) ? posicao : null;

    internal int PosicaoDoLote(Feicao lote) => posicoesDosLotes[lote.Indice];

    internal bool TemEixoBr262 { get; private set; }

    // Antes da quantização do visor, rejeitar números sobre uma divisa ou em polígonos sobrepostos.
    internal Feicao? LoteDoNumero(Point ponto)
    {
        if (this[Camada.Lotes] is not { } lotes) return null;
        Feicao? unico = null;
        foreach (var f in lotes.Perto(ponto.EnvelopeInternal))
        {
            if (!f.Geometria!.Covers(ponto)) continue;
            if (unico is not null || !f.Geometria.Contains(ponto)) return null;
            unico = f;
        }
        return unico;
    }

    internal List<string> NumerosNoLote(Geometry area, IReadOnlyList<Feicao> lotes)
    {
        if (this[Camada.NumerosLote] is not { } numeros) return [];
        var manual = lotes is [{ Indice: < 0 }];
        return numeros.Perto(area.EnvelopeInternal)
            .Where(n => n.Geometria is Point ponto && area.Covers(ponto)
                && (manual || LoteDoNumero(ponto) is { } unico && lotes.Contains(unico)))
            .Select(n => n.Atributo("LOTE")?.Trim() ?? "").Where(v => v.Length > 0)
            .Distinct().Order(StringComparer.Ordinal).ToList();
    }

    /// <summary>Os 11 primeiros dígitos da inscrição (distrito, setor, quadra e lote), sem a unidade: identificam o terreno.</summary>
    public static string? Terreno(string inscricao) => inscricao.Length == 14 && inscricao.All(char.IsAsciiDigit) ? inscricao[..11] : null;

    public static BaseQgis Carregar(string pasta, IProgress<string>? progresso = null, CancellationToken ct = default)
    {
        progresso?.Report("Conferindo os arquivos da pasta…");
        return Ler(FontesQgis.Verificar(pasta, ct), progresso, ct);
    }

    internal static BaseQgis Ler(Inventario inv, IProgress<string>? progresso, CancellationToken ct)
    {
        if (!inv.Utilizavel) throw new FileNotFoundException(inv.Avisos.FirstOrDefault() ?? "Base QGIS não encontrada.");
        progresso?.Report("Lendo as fontes da base…");
        var cad = inv.BaseCadastral is { } fonteCadastro ? Cadastro.Carregar(fonteCadastro.Caminho, ct) : Cadastro.SemFonte();
        var avisos = new List<string>(inv.Avisos);
        var b = new BaseQgis(inv, cad, avisos) { Mobilidade = MobilidadePmu.Carregar(inv.Pasta, avisos, ct) };
        b.LeituraIncompleta = inv.LeituraParcial || avisos.Count > inv.Avisos.Count;
        b.IndexarNumerosDoCadastro(ct);
        foreach (var (camada, fonte) in inv.Camadas)
        {
            ct.ThrowIfCancellationRequested();
            if (fonte is null) continue;
            progresso?.Report($"Lendo {FontesQgis.Rotulo(camada).ToLowerInvariant()}…");
            try
            {
                if (camada == Camada.FaixaDominioDer)
                {
                    // O cruzamento exige a mesma referência espacial da camada de lotes.
                    var prjLotes = Path.ChangeExtension(inv.Camadas[Camada.Lotes]?.Caminho, ".prj");
                    var prjFaixa = Path.ChangeExtension(fonte.Caminho, ".prj");
                    var referencia = File.Exists(prjFaixa) ? File.ReadAllText(prjFaixa).Trim() : "";
                    if (referencia.Length == 0 || !File.Exists(prjLotes) ||
                        !string.Equals(referencia, File.ReadAllText(prjLotes).Trim(), StringComparison.OrdinalIgnoreCase))
                    {
                        avisos.Add("Faixa do DER sem referência espacial compatível com os lotes. Cruzamento indisponível.");
                        continue;
                    }
                }
                var geografica = Shapefile.EhGeografico(fonte.Caminho);
                var feicoes = Shapefile.Ler(fonte.Caminho, geografica, exigirCorrespondencia: true, ct);
                var dimensao = camada switch
                {
                    Camada.HidroApp or Camada.CursosAgerh or Camada.Logradouros => Dimension.Curve,
                    Camada.NumerosLote or Camada.Numeracao => Dimension.Point,
                    _ => Dimension.Surface,
                };
                var corrigidas = 0;
                var descartadas = 0;
                var validas = new List<Feicao>(feicoes.Count);
                foreach (var f in feicoes)
                {
                    ct.ThrowIfCancellationRequested();
                    if (f.Geometria is not { IsEmpty: false } g) continue;
                    if (g.Dimension != dimensao) throw new InvalidDataException("tipo de geometria incompatível com a camada");
                    if (!g.IsValid)
                    {
                        if (dimensao != Dimension.Surface) { descartadas++; continue; }
                        Geometry corrigida;
                        try { corrigida = g.Buffer(0); }
                        catch (TopologyException) { descartadas++; continue; }
                        if (corrigida.IsEmpty || !corrigida.IsValid) { descartadas++; continue; }
                        corrigidas++;
                        validas.Add(f with { Geometria = corrigida });
                    }
                    else validas.Add(f);
                }
                var rotulo = FontesQgis.Rotulo(camada);
                var semForma = feicoes.Count - validas.Count - descartadas - feicoes.Count(f => f.Excluida);
                if (semForma > 0) avisos.Add($"{rotulo} tem {semForma} registro(s) sem geometria.");
                if (corrigidas > 0) avisos.Add($"{rotulo} teve {corrigidas} geometria(s) inválida(s) corrigida(s) só na memória (buffer 0) para os cálculos.");
                if (descartadas > 0) avisos.Add($"{rotulo} teve {descartadas} geometria(s) inválida(s) descartada(s).");
                if (validas.Count == 0) { avisos.Add($"{rotulo} sem geometrias utilizáveis. Cruzamento indisponível."); continue; }
                var parcial = semForma + corrigidas + descartadas > 0;
                if (parcial) avisos.Add($"{rotulo} com cobertura incompleta. Confira as feições na fonte.");
                b.camadas[camada] = new CamadaCarregada(camada, fonte, validas, geografica) { CoberturaIncompleta = parcial };
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException)
            {
                b.LeituraIncompleta = true;
                avisos.Add($"{FontesQgis.Rotulo(camada)} não abriu ({e.Message}).");
            }
        }
        if (b[Camada.Lotes] is { } lotes)
            for (var posicao = 0; posicao < lotes.Feicoes.Count; posicao++)
            {
                var f = lotes.Feicoes[posicao];
                // O visor e a ficha usam a posição na lista de feições que têm geometria.
                b.posicoesDosLotes.Add(f.Indice, posicao);
                if (f.Atributo("InscImob") is not { Length: > 0 } i) continue;
                // A chave normalizada (2026-11-17): pontos, sufixos e lote com 3 ou 5 dígitos no desenho não impedem a ligação.
                if (Inscricoes.Normalizar(i) is not { } chave) continue;
                Acrescentar(b.lotesPorInscricao, chave, f);
                Acrescentar(b.lotesPorTerreno, chave[..11], f);
            }
        if (b[Camada.Edificacoes] is { } edificacoes)
            foreach (var f in edificacoes.Feicoes)
                if (Inscricoes.Normalizar(f.Atributo("InscImob")) is { } insc)
                    Acrescentar(b.edificacoesPorInscricao, insc, f);
        if (b[Camada.Logradouros] is { } ruas)
        {
            b.TemEixoBr262 = ruas.Feicoes.Any(f => MapaLocalizacao.EhBr262(f.Atributo("NomeLogra") ?? ""));
            b.Mobilidade.AssociarEixos(ruas.Feicoes, ct);
        }
        return b;
    }

    static void Acrescentar(Dictionary<string, List<Feicao>> d, string k, Feicao f)
    {
        if (!d.TryGetValue(k, out var l)) d[k] = l = [];
        l.Add(f);
    }

    /// <summary>A ligação do registro com o desenho: inscrição igual (pela chave normalizada de <see cref="Inscricoes"/>; zeros contam);
    /// sem ela, um lote só do mesmo terreno (distrito, setor, quadra e lote, ignorando a unidade: as unidades de um condomínio caem no lote
    /// do condomínio).</summary>
    public (VinculoMapa Vinculo, IReadOnlyList<Feicao> Lotes) Vincular(string inscricao)
    {
        if (this[Camada.Lotes] is null || Inscricoes.Normalizar(inscricao) is not { } chave) return (VinculoMapa.SemLote, []);
        if (lotesPorInscricao.TryGetValue(chave, out var exatos))
            return exatos.Count == 1 ? (VinculoMapa.Confirmado, exatos) : (VinculoMapa.Ambiguo, exatos);
        if (lotesPorTerreno.TryGetValue(chave[..11], out var mesmos))
            return mesmos.Count == 1 ? (VinculoMapa.MesmoTerreno, mesmos) : (VinculoMapa.Ambiguo, mesmos);
        return (VinculoMapa.SemLote, []);
    }

    /// <summary>A ligação do registro: a da inscrição; sem lote, a da inscrição anterior do mesmo registro (renumeração no cadastro com o
    /// desenho ainda no número antigo). Nunca vale como lote confirmado.</summary>
    public (VinculoMapa Vinculo, IReadOnlyList<Feicao> Lotes) Vincular(RegistroCadastro r)
    {
        var v = Vincular(r.InscricaoMunicipal);
        if (v.Vinculo != VinculoMapa.SemLote) return v;
        if (r.Campo("inscricao_municipal_anterior") is { Length: > 0 } anterior)
        {
            var pelaAnterior = Vincular(anterior);
            if (pelaAnterior.Vinculo != VinculoMapa.SemLote)
                return (pelaAnterior.Vinculo == VinculoMapa.Ambiguo ? VinculoMapa.Ambiguo : VinculoMapa.InscricaoAnterior, pelaAnterior.Lotes);
        }

        if (Inscricoes.Normalizar(r.InscricaoMunicipal) is not { } chave ||
            !edificacoesPorInscricao.TryGetValue(chave, out var edificacoes)) return v;
        Feicao? unico = null;
        foreach (var edificacao in edificacoes)
        {
            var candidato = LoteDaEdificacao(edificacao);
            if (candidato is null || (unico is not null && !ReferenceEquals(unico, candidato))) return v;
            unico = candidato;
        }
        return unico is null ? v : (VinculoMapa.PelaEdificacao, [unico]);
    }

    /// <summary>Somente um lote que contenha toda a projeção, sem sobreposição de área com outro lote, identifica o terreno da edificação.</summary>
    public Feicao? LoteDaEdificacao(Feicao edificacao) =>
        lotesDasEdificacoes.GetOrAdd(edificacao, static (e, b) => b.LocalizarLoteDaEdificacao(e), this);

    internal int? PosicaoDoLoteDaEdificacao(Feicao edificacao) =>
        LoteDaEdificacao(edificacao) is { } lote ? PosicaoDoLote(lote) : null;

    Feicao? LocalizarLoteDaEdificacao(Feicao edificacao)
    {
        if (edificacao.Geometria is not (Polygon or MultiPolygon) || this[Camada.Lotes] is not { } lotes) return null;
        var g = edificacao.Geometria;
        Feicao? encontrado = null;
        foreach (var lote in lotes.Perto(g.EnvelopeInternal))
        {
            var poligono = lote.Geometria!;
            try
            {
                if (!poligono.Relate(g, "T********")) continue; // tocar a borda do vizinho não ocupa o vizinho
                if (encontrado is not null || !poligono.Covers(g)) return null;
                encontrado = lote;
            }
            catch (NetTopologySuite.Geometries.TopologyException) { continue; }
        }
        return encontrado;
    }

    // Uma consulta de 14 dígitos pode encontrar uma inscrição, um documento ou um trecho de outro campo.
    // O índice só reduz os candidatos. A comparação original continua decidindo quais entram, na ordem do cadastro.
    void IndexarNumerosDoCadastro(CancellationToken ct)
    {
        foreach (var registro in Cadastro.Registros)
        {
            ct.ThrowIfCancellationRequested();
            if (Inscricoes.Normalizar(registro.InscricaoMunicipal) is { } chave && chave != registro.InscricaoMunicipal)
                Indexar(chave);
            Indexar(registro.Endereco);
            Indexar(registro.Campo("n_documento"));
            foreach (var campo in Cadastro.Campos) Indexar(registro.Campo(campo.Id));

            void Indexar(string? texto)
            {
                if (texto is null || texto.Length < Inscricoes.Digitos) return;
                long chave = 0;
                int total = 0;
                foreach (var c in texto)
                {
                    if (!char.IsAsciiDigit(c)) continue;
                    // Janela dos últimos 14 dígitos. A largura fixa preserva os zeros iniciais.
                    chave = (chave * 10 + (c - '0')) % 100_000_000_000_000L;
                    if (++total < Inscricoes.Digitos) continue;
                    if (!candidatosPorNumero.TryGetValue(chave, out var lista)) candidatosPorNumero[chave] = lista = [];
                    if (lista.Count == 0 || !ReferenceEquals(lista[^1], registro)) lista.Add(registro);
                }
            }
        }
    }

    /// <summary>Busca local do seletor. Documentos pessoais servem só para localizar o lote e ficam fora do resultado.</summary>
    public IReadOnlyList<(int Posicao, string Rotulo)> BuscarLotesNoCadastro(string valor, CancellationToken ct = default)
    {
        valor = valor.Trim();
        if (valor.Length is 0 or > Pesquisa.MaximoValor) return [];
        static string Digitos(string? texto) => new((texto ?? "").Where(char.IsAsciiDigit).ToArray());
        var numero = valor.All(c => char.IsAsciiDigit(c) || char.IsWhiteSpace(c) || c is '.' or '-' or '/')
            ? Digitos(valor) : "";
        var documento = numero.Length is 11 or 14;
        var lotes = new Dictionary<int, string>();
        ct.ThrowIfCancellationRequested();
        IReadOnlyList<RegistroCadastro> candidatos = numero.Length == Inscricoes.Digitos
            ? candidatosPorNumero.GetValueOrDefault(long.Parse(numero, CultureInfo.InvariantCulture)) ?? []
            : Cadastro.Registros;
        foreach (var registro in candidatos)
        {
            ct.ThrowIfCancellationRequested();
            var encontrouDocumento = documento && Digitos(registro.Campo("n_documento")) == numero;
            var encontrouInscricao = numero.Length >= 3 &&
                (Digitos(registro.InscricaoMunicipal).Contains(numero, StringComparison.Ordinal) ||
                 (numero.Length == Inscricoes.Digitos && Inscricoes.Normalizar(registro.InscricaoMunicipal) == numero));
            if (!encontrouDocumento && !encontrouInscricao &&
                !Pesquisa.Corresponde(registro.Endereco, Condicao.Contem, valor) &&
                !Cadastro.Campos.Any(c => Pesquisa.Corresponde(registro.Campo(c.Id), Condicao.Contem, valor)))
                continue;

            foreach (var lote in Vincular(registro).Lotes)
            {
                if (lote.Geometria is not { IsEmpty: false, Dimension: NetTopologySuite.Geometries.Dimension.Surface }) continue;
                var inscricao = Inscricoes.Formatar(lote.Atributo("InscImob") ?? registro.InscricaoMunicipal);
                var endereco = registro.Endereco;
                lotes.TryAdd(PosicaoDoLote(lote), string.IsNullOrWhiteSpace(endereco) ? inscricao : $"{inscricao} · {endereco}");
                if (lotes.Count == 12) return lotes.Select(l => (l.Key, l.Value)).ToArray();
            }
        }
        return lotes.Select(l => (l.Key, l.Value)).ToArray();
    }

    /// <summary>O vínculo sem montar a análise.</summary>
    public VinculoMapa VinculoRapido(string inscricao) => Vincular(inscricao).Vinculo;

    /// <summary>O vínculo do registro (com a inscrição anterior) sem montar a análise (para a coluna da tabela de resultados).</summary>
    public VinculoMapa VinculoRapido(RegistroCadastro r) => Vincular(r).Vinculo;

    /// <summary>Monta a análise territorial do registro (o que a base mostra; nunca uma conclusão normativa).</summary>
    public AnaliseImovel Analisar(RegistroCadastro r, CancellationToken ct = default) => AnaliseImovel.Montar(this, r, Vincular(r), ct);

    public AnaliseImovel AnalisarSelecionado(RegistroCadastro r, Feicao lote, CancellationToken ct = default)
    {
        var (vinculo, candidatos) = Vincular(r);
        if (r.LinhaFonte < 0 || candidatos.Count != 1 || !ReferenceEquals(candidatos[0], lote))
            vinculo = VinculoMapa.Selecionado;
        return AnaliseImovel.Montar(this, r, (vinculo, [lote]), ct);
    }
}

// ---------- análise ----------

public sealed record ParteZona(string Zona, double Area, double Percentual);
public sealed record Confrontante(int Numero, string? Inscricao, string Direcao, double Divisa, string? Endereco, string? Situacao, Geometry Geometria);
public sealed record Frente(string Logradouro, double Distancia, double Testada);
public sealed record Edificacao(string? Inscricao, double AreaNoLote, double AreaArmazenada);

/// <summary>O resultado dos cruzamentos de um imóvel. Com o lote não identificado com segurança (<see cref="Conclusivo"/> falso), zona e
/// APP são só informativos.</summary>
public sealed class AnaliseImovel
{
    public required RegistroCadastro Registro { get; init; }
    public required VinculoMapa Vinculo { get; init; }
    public IReadOnlyList<Feicao> Lotes { get; init; } = [];
    public Geometry? Lote { get; init; }
    public double? AreaArmazenada { get; init; }
    public IReadOnlyList<ParteZona> Zonas { get; init; } = [];
    internal ZoneamentoLote? Zoneamento { get; init; }
    public IReadOnlyList<Confrontante> Confrontantes { get; init; } = [];
    public IReadOnlyList<Frente> Frentes { get; init; } = [];
    public IReadOnlyList<Edificacao> Edificacoes { get; init; } = [];
    public string? PerimetroUrbano { get; init; }
    public string? Auc { get; init; }
    public string? Loteamento { get; init; }
    public string? Quadra { get; init; }
    public string? ZonaDaQuadra { get; init; }
    public string? NumeroLoteDesenho { get; init; }
    public IReadOnlyList<RegistroCadastro> UnidadesDoTerreno { get; init; } = [];
    public IReadOnlyList<string> NaoConsultadas { get; init; } = [];
    public bool Conclusivo => Vinculo == VinculoMapa.Confirmado && Lote is not null;

    const double ToleranciaDivisa = 0.5;   // m: lotes a menos disso dividem a mesma linha
    const double RaioRua = 40;              // m: logradouros candidatos à frente

    // Um canto isolado é contado nas duas bordas e ganha comprimento artificial com o buffer.
    // Mesmo com um único contato exato, outros vértices próximos podem indicar uma divisa imprecisa.
    internal static bool ContatoEmVerticeIsolado(Geometry a, Geometry b, double tolerancia)
    {
        try
        {
            if (!a.Relate(b, "F***0****")) return false;
            IEnumerable<Coordinate> Proximos(Geometry origem, Geometry destino) =>
                origem.Coordinates.Where(p => destino.IsWithinDistance(origem.Factory.CreatePoint(p), tolerancia));
            return Proximos(a, b).Concat(Proximos(b, a)).Distinct().Take(2).Count() == 1;
        }
        catch (TopologyException) { return false; }
    }

    internal static AnaliseImovel Montar(BaseQgis b, RegistroCadastro r, (VinculoMapa, IReadOnlyList<Feicao>) selecao, CancellationToken ct)
    {
        var insc = r.InscricaoMunicipal;
        var (vinculo, lotes) = selecao;
        var naoConsultadas = Enum.GetValues<Camada>().Where(c => b[c] is null).Select(FontesQgis.Rotulo).ToList();
        var unidades = b.Cadastro.DoMesmoTerreno(insc).Where(x => x.LinhaFonte != r.LinhaFonte).ToList();
        if (lotes.Count == 0)
            return new AnaliseImovel { Registro = r, Vinculo = vinculo, NaoConsultadas = naoConsultadas, UnidadesDoTerreno = unidades };

        var geoms = lotes.Select(f => f.Geometria!).ToList();
        Geometry lote;
        try { lote = geoms.Count == 1 ? geoms[0] : NetTopologySuite.Operation.Union.UnaryUnionOp.Union(geoms); }
        catch (TopologyException) { lote = Shapefile.Fabrica.BuildGeometry(geoms).Buffer(0); }
        double? areaArm = lotes.Sum(f => Numero(f.Atributo("AREA")) ?? 0) is var s && s > 0 ? s : null;
        ct.ThrowIfCancellationRequested();

        var zoneamento = ZoneamentoLote.Consultar(b, lote);

        // Confrontantes: lotes a menos de 0,5 m, com o comprimento da divisa comum e a direção a partir do centro do lote.
        var confrontantes = new List<Confrontante>();
        if (b[Camada.Lotes] is { } camLotes)
        {
            var env = lote.EnvelopeInternal.Copy();
            env.ExpandBy(ToleranciaDivisa);
            var borda = lote.Boundary;
            var centro = lote.Centroid.Coordinate;
            var vizinhos = camLotes.Perto(env)
                .Where(f => !lotes.Contains(f) && f.Geometria is { } g && g.IsWithinDistance(lote, ToleranciaDivisa)
                    && !ContatoEmVerticeIsolado(lote, g, ToleranciaDivisa))
                .Select(f =>
                {
                    Geometry comum;
                    // Geometria inválida na base: o vizinho fica de fora (divisa 0), sem derrubar a análise.
                    try { comum = borda.Intersection(f.Geometria!.Buffer(ToleranciaDivisa)); }
                    catch (TopologyException) { return (F: f, Divisa: 0.0, Meio: f.Geometria!.EnvelopeInternal.Centre); }
                    return (F: f, Divisa: comum.Length, Meio: comum.IsEmpty ? f.Geometria!.InteriorPoint.Coordinate : comum.Centroid.Coordinate);
                })
                .Where(v => v.Divisa >= 0.3)
                .OrderBy(v => Azimute(centro, v.Meio)).ToList();
            var n = 1;
            foreach (var v in vizinhos)
            {
                var i = v.F.Atributo("InscImob");
                var cad = i is null ? null : b.Cadastro.RegistroUnico(i);
                confrontantes.Add(new Confrontante(n++, i, Direcao(Azimute(centro, v.Meio)), v.Divisa, cad?.Endereco, cad?.Situacao, v.F.Geometria!));
            }
        }
        ct.ThrowIfCancellationRequested();

        // Trechos do mesmo logradouro podem dividir ou duplicar a frente.
        var frentes = new List<Frente>();
        if (b[Camada.Logradouros] is { } ruas)
        {
            var env = lote.EnvelopeInternal.Copy();
            env.ExpandBy(RaioRua);
            var candidatos = ruas.Perto(env).Select(f => (F: f, D: f.Geometria!.Distance(lote))).Where(x => x.D <= RaioRua)
                .GroupBy(x => x.F.Atributo("NomeLogra") ?? "(sem nome)", StringComparer.OrdinalIgnoreCase)
                .OrderBy(g => g.Min(x => x.D));
            var vizinhos = b[Camada.Lotes]?.Perto(env).Where(f => !lotes.Contains(f)).ToArray() ?? [];
            foreach (var grupo in candidatos)
            {
                ct.ThrowIfCancellationRequested();
                var testada = TestadaEstimada.Medir(lote, grupo.Select(x => x.F.Geometria!), vizinhos, RaioRua);
                if (testada >= 0.5) frentes.Add(new Frente(grupo.Key, grupo.Min(x => x.D), testada));
                if (frentes.Count == 3) break;
            }
        }

        var edificacoes = ProjecoesNoLote(b, lote);

        var ponto = lote.InteriorPoint;
        var quadra = b[Camada.Quadras]?.Perto(ponto.EnvelopeInternal).FirstOrDefault(f => f.Geometria!.Covers(ponto));
        var numeros = b.NumerosNoLote(lote, lotes);
        var perUrb = CondicionantesTerritoriais.Cobertura(b, lote, Camada.PerimetroUrbano, "NOME");
        var auc = CondicionantesTerritoriais.Cobertura(b, lote, Camada.Auc, "Perímetro", "Perimetro");

        return new AnaliseImovel
        {
            Registro = r, Vinculo = vinculo, Lotes = lotes, Lote = lote, AreaArmazenada = areaArm, Zonas = zoneamento.Partes, Zoneamento = zoneamento,
            Confrontantes = confrontantes, Frentes = frentes, Edificacoes = edificacoes,
            PerimetroUrbano = perUrb == "" ? "Fora do perímetro urbano da base" : perUrb, Auc = auc,
            Loteamento = CondicionantesTerritoriais.Cobertura(b, lote, Camada.Loteamentos, "nome"), Quadra = quadra?.Atributo("QUADRA"), ZonaDaQuadra = quadra?.Atributo("ZONA"),
            NumeroLoteDesenho = numeros is { Count: > 0 } ? string.Join(", ", numeros) : null,
            UnidadesDoTerreno = unidades, NaoConsultadas = naoConsultadas,
        };
    }

    /// <summary>2026-12-07 (usuário): a ÚNICA conta da projeção das edificações no lote, para a análise, o mapa, o resumo e a capa — cada bloco
    /// da camada que toca o lote entra com a área RECORTADA pelo lote (telhado dentro da divisa; não é área construída), descartando sobras
    /// de encaixe menores que 1 m². Com <paramref name="feicoes"/>, devolve também a feição de cada bloco (para o desenho do mapa).</summary>
    public static List<Edificacao> ProjecoesNoLote(BaseQgis b, Geometry lote, List<Feicao>? feicoes = null)
    {
        var edificacoes = new List<Edificacao>();
        if (b[Camada.Edificacoes] is { } ed)
            foreach (var f in ed.Perto(lote.EnvelopeInternal).Where(f => f.Geometria is { IsEmpty: false, Dimension: Dimension.Surface } && f.Geometria.Intersects(lote)))
            {
                double a;
                try { a = f.Geometria!.Intersection(lote).Area; }
                catch (TopologyException) { continue; }
                if (a < 1) continue;
                edificacoes.Add(new Edificacao(f.Atributo("InscImob"), a, Numero(f.Atributo("area")) ?? f.Geometria.Area));
                feicoes?.Add(f);
            }
        return edificacoes;
    }

    internal static double? Numero(string? s) =>
        s is not null && double.TryParse(s.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : null;

    /// <summary>Azimute (0 = norte, sentido horário) do ponto <paramref name="b"/> visto de <paramref name="a"/>.</summary>
    static double Azimute(Coordinate a, Coordinate b)
    {
        var az = Math.Atan2(b.X - a.X, b.Y - a.Y) * 180 / Math.PI;
        return az < 0 ? az + 360 : az;
    }

    static string Direcao(double az) => ((int)Math.Round(az / 45) % 8) switch
    {
        0 => "Norte", 1 => "Nordeste", 2 => "Leste", 3 => "Sudeste", 4 => "Sul", 5 => "Sudoeste", 6 => "Oeste", _ => "Noroeste",
    };
}
