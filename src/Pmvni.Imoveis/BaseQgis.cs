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

    BaseQgis(Inventario inventario, Cadastro cadastro, List<string> avisos)
    {
        Inventario = inventario;
        Cadastro = cadastro;
        Avisos = avisos;
        LidaEm = DateTimeOffset.Now;
    }

    public CamadaCarregada? this[Camada c] => camadas.GetValueOrDefault(c);

    /// <summary>Os 11 primeiros dígitos da inscrição (distrito, setor, quadra e lote), sem a unidade: identificam o terreno.</summary>
    public static string? Terreno(string inscricao) => inscricao.Length == 14 && inscricao.All(char.IsAsciiDigit) ? inscricao[..11] : null;

    public static BaseQgis Carregar(string pasta, IProgress<string>? progresso = null, CancellationToken ct = default)
    {
        progresso?.Report("Conferindo os arquivos da pasta…");
        var inv = FontesQgis.Verificar(pasta, ct);
        if (!inv.Utilizavel) throw new FileNotFoundException(inv.Avisos.FirstOrDefault() ?? "Base QGIS não encontrada.");
        progresso?.Report("Lendo as fontes da base…");
        var cad = inv.BaseCadastral is { } fonteCadastro ? Cadastro.Carregar(fonteCadastro.Caminho, ct) : Cadastro.SemFonte();
        var avisos = new List<string>(inv.Avisos);
        var b = new BaseQgis(inv, cad, avisos) { Mobilidade = MobilidadePmu.Carregar(inv.Pasta, avisos, ct) };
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
                var feicoes = Shapefile.Ler(fonte.Caminho, ct);
                var invalidas = 0;
                var validas = new List<Feicao>(feicoes.Count);
                foreach (var f in feicoes)
                {
                    if (f.Geometria is not { IsEmpty: false } g) continue;
                    if (g is Polygon or MultiPolygon && !g.IsValid)
                    {
                        invalidas++;
                        // Se nem o buffer 0 conserta, a feição fica como está em vez de derrubar a carga da base inteira.
                        Geometry corrigida;
                        try { corrigida = g.Buffer(0); }
                        catch (TopologyException) { corrigida = g; }
                        validas.Add(f with { Geometria = corrigida });
                    }
                    else validas.Add(f);
                }
                if (invalidas > 0) avisos.Add($"{FontesQgis.Rotulo(camada)}: {invalidas} geometria(s) inválida(s) corrigida(s) só na memória (buffer 0) para os cálculos.");
                b.camadas[camada] = new CamadaCarregada(camada, fonte, validas, Shapefile.EhGeografico(fonte.Caminho));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException)
            {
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
                Acrescentar(b.lotesPorInscricao, Inscricoes.Normalizar(i) ?? i, f);
                if (Inscricoes.Terreno(i) is { } t) Acrescentar(b.lotesPorTerreno, t, f);
            }
        if (b[Camada.Edificacoes] is { } edificacoes)
            foreach (var f in edificacoes.Feicoes)
                if (Inscricoes.Normalizar(f.Atributo("InscImob")) is { } insc)
                    Acrescentar(b.edificacoesPorInscricao, insc, f);
        if (b[Camada.Logradouros] is { } ruas) b.Mobilidade.AssociarEixos(ruas.Feicoes, ct);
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
        if (this[Camada.Lotes] is null) return (VinculoMapa.SemLote, []);
        if (lotesPorInscricao.TryGetValue(Inscricoes.Normalizar(inscricao) ?? inscricao, out var exatos))
            return exatos.Count == 1 ? (VinculoMapa.Confirmado, exatos) : (VinculoMapa.Ambiguo, exatos);
        if (Inscricoes.Terreno(inscricao) is { } t && lotesPorTerreno.TryGetValue(t, out var mesmos))
        {
            var distintos = mesmos.Select(f => Inscricoes.Normalizar(f.Atributo("InscImob"))).Distinct(StringComparer.Ordinal).Count();
            return distintos == 1 && mesmos.Count == 1 ? (VinculoMapa.MesmoTerreno, mesmos) : (VinculoMapa.Ambiguo, mesmos);
        }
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
        LoteDaEdificacao(edificacao) is { } lote ? posicoesDosLotes[lote.Indice] : null;

    Feicao? LocalizarLoteDaEdificacao(Feicao edificacao)
    {
        if (edificacao.Geometria is not (Polygon or MultiPolygon) || this[Camada.Lotes] is not { } lotes) return null;
        var g = edificacao.Geometria;
        Feicao? encontrado = null;
        foreach (var lote in lotes.Perto(g.EnvelopeInternal))
        {
            var poligono = lote.Geometria!;
            if (!poligono.Relate(g, "T********")) continue; // tocar a borda do vizinho não ocupa o vizinho
            if (encontrado is not null || !poligono.Covers(g)) return null;
            encontrado = lote;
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
                Digitos(registro.InscricaoMunicipal).Contains(numero, StringComparison.Ordinal);
            if (!encontrouDocumento && !encontrouInscricao &&
                !Pesquisa.Corresponde(registro.Endereco, Condicao.Contem, valor) &&
                !Cadastro.Campos.Any(c => Pesquisa.Corresponde(registro.Campo(c.Id), Condicao.Contem, valor)))
                continue;

            foreach (var lote in Vincular(registro).Lotes)
            {
                if (lote.Geometria is not { IsEmpty: false, Dimension: NetTopologySuite.Geometries.Dimension.Surface }) continue;
                var inscricao = Inscricoes.Formatar(lote.Atributo("InscImob") ?? registro.InscricaoMunicipal);
                var endereco = registro.Endereco;
                lotes.TryAdd(posicoesDosLotes[lote.Indice], string.IsNullOrWhiteSpace(endereco) ? inscricao : $"{inscricao} · {endereco}");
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

    internal static AnaliseImovel Montar(BaseQgis b, RegistroCadastro r, (VinculoMapa, IReadOnlyList<Feicao>) selecao, CancellationToken ct)
    {
        var insc = r.InscricaoMunicipal;
        var (vinculo, lotes) = selecao;
        var naoConsultadas = Enum.GetValues<Camada>().Where(c => b[c] is null).Select(FontesQgis.Rotulo).ToList();
        var unidades = BaseQgis.Terreno(insc) is { } t
            ? b.Cadastro.Registros.Where(x => x.LinhaFonte != r.LinhaFonte && x.InscricaoMunicipal.StartsWith(t, StringComparison.Ordinal)).ToList()
            : [];
        if (lotes.Count == 0)
            return new AnaliseImovel { Registro = r, Vinculo = vinculo, NaoConsultadas = naoConsultadas, UnidadesDoTerreno = unidades };

        var geoms = lotes.Select(f => f.Geometria!).ToList();
        Geometry lote;
        try { lote = geoms.Count == 1 ? geoms[0] : NetTopologySuite.Operation.Union.UnaryUnionOp.Union(geoms); }
        catch (TopologyException) { lote = Shapefile.Fabrica.BuildGeometry(geoms).Buffer(0); }
        double? areaArm = lotes.Sum(f => Numero(f.Atributo("AREA")) ?? 0) is var s && s > 0 ? s : null;
        ct.ThrowIfCancellationRequested();

        // Zonas: a parte do lote em cada zona (nunca "a primeira zona").
        var zonas = new List<ParteZona>();
        if (b[Camada.Zoneamento] is { } zon)
        {
            var porZona = new Dictionary<string, double>(StringComparer.Ordinal);
            foreach (var z in zon.Perto(lote.EnvelopeInternal))
                if (z.Geometria!.Intersects(lote))
                {
                    double a;
                    // Geometria inválida na base: a zona fica de fora, como no resto do módulo, sem derrubar a análise.
                    try { a = z.Geometria.Intersection(lote).Area; }
                    catch (NetTopologySuite.Geometries.TopologyException) { continue; }
                    if (a < 0.01) continue;
                    var nome = z.Atributo("ZONA") ?? "(sem nome)";
                    porZona[nome] = porZona.GetValueOrDefault(nome) + a;
                }
            var total = lote.Area;
            // Sobras de encaixe do desenho (menos de 5 m² e de 0,5% do lote) não contam como parte em outra zona.
            zonas = porZona.Where(p => p.Value >= 5 || (total > 0 && p.Value / total >= 0.005))
                .OrderByDescending(p => p.Value).Select(p => new ParteZona(p.Key, p.Value, total > 0 ? p.Value / total * 100 : 0)).ToList();
        }

        // Confrontantes: lotes a menos de 0,5 m, com o comprimento da divisa comum e a direção a partir do centro do lote.
        var confrontantes = new List<Confrontante>();
        if (b[Camada.Lotes] is { } camLotes)
        {
            var env = lote.EnvelopeInternal.Copy();
            env.ExpandBy(ToleranciaDivisa);
            var borda = lote.Boundary;
            var centro = lote.Centroid.Coordinate;
            var vizinhos = camLotes.Perto(env).Where(f => !lotes.Contains(f) && f.Geometria!.IsWithinDistance(lote, ToleranciaDivisa))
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
                var cad = i is null ? null : b.Cadastro.PorInscricao(i).FirstOrDefault();
                confrontantes.Add(new Confrontante(n++, i, Direcao(Azimute(centro, v.Meio)), v.Divisa, cad?.Endereco, cad?.Situacao, v.F.Geometria!));
            }
        }
        ct.ThrowIfCancellationRequested();

        // Frente: logradouros a até 40 m; a testada é a parte da borda do lote a até (distância mínima + 5 m) do eixo da via.
        var frentes = new List<Frente>();
        if (b[Camada.Logradouros] is { } ruas)
        {
            var env = lote.EnvelopeInternal.Copy();
            env.ExpandBy(RaioRua);
            var candidatos = ruas.Perto(env).Select(f => (F: f, D: f.Geometria!.Distance(lote))).Where(x => x.D <= RaioRua)
                .GroupBy(x => x.F.Atributo("NomeLogra") ?? "(sem nome)").Select(g => g.OrderBy(x => x.D).First()).OrderBy(x => x.D).Take(3).ToList();
            foreach (var (f, d) in candidatos)
            {
                double testada;
                try { testada = lote.Boundary.Intersection(f.Geometria!.Buffer(d + 5)).Length; }
                catch (TopologyException) { continue; }
                frentes.Add(new Frente(f.Atributo("NomeLogra") ?? "(sem nome)", d, testada));
            }
        }

        var edificacoes = ProjecoesNoLote(b, lote);

        var ponto = lote.InteriorPoint;
        string? Contem(Camada c, string campo) => b[c]?.Perto(ponto.EnvelopeInternal).FirstOrDefault(f => f.Geometria!.Covers(ponto))?.Atributo(campo);
        var quadra = b[Camada.Quadras]?.Perto(ponto.EnvelopeInternal).FirstOrDefault(f => f.Geometria!.Covers(ponto));
        var numeros = b[Camada.NumerosLote]?.Perto(lote.EnvelopeInternal).Where(f => lote.Covers(f.Geometria!)).Select(f => f.Atributo("LOTE")).Where(x => x is not null).Distinct().ToList();
        var perUrb = b[Camada.PerimetroUrbano] is { } pu
            ? (pu.Perto(ponto.EnvelopeInternal).FirstOrDefault(f => f.Geometria!.Covers(ponto)) is { } p ? p.Atributo("NOME") ?? "Dentro do perímetro urbano" : "Fora do perímetro urbano")
            : null;

        return new AnaliseImovel
        {
            Registro = r, Vinculo = vinculo, Lotes = lotes, Lote = lote, AreaArmazenada = areaArm, Zonas = zonas,
            Confrontantes = confrontantes, Frentes = frentes, Edificacoes = edificacoes,
            PerimetroUrbano = perUrb, Auc = Contem(Camada.Auc, "Perímetro") ?? (b[Camada.Auc] is null ? null : ""),
            Loteamento = Contem(Camada.Loteamentos, "nome"), Quadra = quadra?.Atributo("QUADRA"), ZonaDaQuadra = quadra?.Atributo("ZONA"),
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
