using System.Globalization;
using System.Reflection;
using System.Text.Json;
using NetTopologySuite.Geometries;

namespace Pmvni.Imoveis;

/// <summary>Visualizador QGIS (2026-11-28): o mapa navegável da aba Imóveis. As camadas da base já carregada (<see cref="BaseQgis"/>) vão
/// para a página do visualizador num JSON compacto: coordenadas em decímetros inteiros, relativas a uma origem, por feição, com o rótulo
/// que o mapa mostra. A página (<c>visor.html</c>, embutida) desenha em canvas, sem biblioteca e sem internet; só a imagem de satélite,
/// opcional, vem da rede. Nada é gravado na pasta QGIS.</summary>
public static class DadosVisor
{
    /// <summary>Uma camada do visualizador: a camada da base, o identificador na página, o tipo de desenho, o campo do rótulo e se começa
    /// ligada. A ordem da lista é a ordem de desenho (de baixo para cima). Pedido do usuário (2026-11-28): todas as camadas começam ligadas;
    /// só a imagem de satélite (no painel do app) começa desligada.</summary>
    public sealed record DefCamada(Camada Camada, string Id, string Nome, string Tipo, string? CampoRotulo, bool Visivel);

    public static IReadOnlyList<DefCamada> Camadas { get; } =
    [
        new(Camada.Zoneamento, "zoneamento", "Zoneamento", "poligono", "ZONA", true),
        new(Camada.Auc, "auc", "Áreas urbanas consolidadas", "poligono", null, true),
        new(Camada.PerimetroUrbano, "perimetro", "Perímetro urbano", "poligono", null, true),
        new(Camada.Loteamentos, "loteamentos", "Loteamentos", "poligono", "nome", true),
        new(Camada.Bairros, "bairros", "Bairros", "poligono", "BAIRRO", true),
        new(Camada.Numeracao, "numeracao", "Numeração predial", "ponto", "NUMERO", true),
        new(Camada.Quadras, "quadras", "Quadras", "poligono", "QUADRA", true), // ligada, como no mapa do relatório
        new(Camada.FaixaDominioDer, "der", "Faixa de domínio do DER", "poligono", null, true),
        new(Camada.HidroApp, "hidro", "Hidrografia", "linha", null, true),
        new(Camada.CursosAgerh, "agerh", "Nomes dos cursos d'água", "linha", "nom_hidrog", true),
        new(Camada.Logradouros, "logradouros", "Logradouros", "linha", "NomeLogra", true),
        new(Camada.Lotes, "lotes", "Lotes", "poligono", "InscImob", true),
        new(Camada.Edificacoes, "edificacoes", "Edificações", "poligono", null, true),
        new(Camada.NumerosLote, "numeros", "Números de lote", "ponto", "LOTE", true),
        new(Camada.Limite, "limite", "Limite municipal", "poligono", null, true),
    ];

    /// <summary>Posição do único perímetro com o nome indicado na camada. Homônimos pedem conferência.</summary>
    public static int? LocalizarLoteamento(IReadOnlyList<Feicao> feicoes, string nome)
    {
        static string SemPrefixo(string valor) => System.Text.RegularExpressions.Regex.Replace(
            valor.Trim(), @"^loteamento\s+", "", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        var procurado = SemPrefixo(nome);
        if (procurado.Length == 0) return null;
        int? posicao = null;
        for (int i = 0; i < feicoes.Count; i++)
        {
            var f = feicoes[i];
            if (f.Geometria is not (Polygon or MultiPolygon) || f.Geometria.IsEmpty ||
                f.Atributo("nome") is not { } rotulo || !Pesquisa.Corresponde(SemPrefixo(rotulo), Condicao.Igual, procurado)) continue;
            if (posicao.HasValue) return null;
            posicao = i;
        }
        return posicao;
    }

    /// <summary>O JSON das camadas para a página: <c>{origem, extensao, camadas:[{id, nome, tipo, visivel, f:[{g, r?, l?, w?}]}]}</c>.
    /// <c>g</c> são as partes (anéis ou linhas) em pares x,y planos; <c>r</c> o rótulo; <c>l</c> o ponto do rótulo (polígonos);
    /// <c>w</c>, na hidrografia, a maior largura da faixa de APP em metros (o atributo APP; "1530" = 15 e 30 m). Nos logradouros, <c>r</c> é
    /// o nome como o mapa do relatório escreve, <c>a</c> a forma abreviada (quando difere) e <c>t</c> = 1 marca as rodovias. Antes dos
    /// logradouros vai a camada derivada <c>dnit</c> (a faixa da BR-262, veja <see cref="FaixaBr262"/>).</summary>
    public static byte[] Gerar(BaseQgis b, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var presentes = Camadas.Where(d => b[d.Camada] is not null).ToList();
        var env = new Envelope();
        Envelope? limite = null, lotes = null;
        foreach (var d in presentes)
        {
            var camada = new Envelope();
            foreach (var f in b[d.Camada]!.Feicoes)
            {
                ct.ThrowIfCancellationRequested();
                if (f.Geometria is { IsEmpty: false } g) camada.ExpandToInclude(g.EnvelopeInternal);
            }
            if (camada.IsNull) continue;
            env.ExpandToInclude(camada);
            if (d.Camada == Camada.Limite) limite = camada;
            if (d.Camada == Camada.Lotes) lotes = camada;
        }
        if (env.IsNull)
        {
            // Sem feições utilizáveis, o desenho e o fundo cartográfico ainda usam coordenadas do município.
            var sede = Utm.DeGraus(-20.3389, -41.1353);
            env = new Envelope(sede.X - 1000, sede.X + 1000, sede.Y - 1000, sede.Y + 1000);
        }
        var ox = Math.Floor(env.MinX);
        var oy = Math.Floor(env.MinY);
        // A vista inicial: o limite municipal; sem ele, os lotes; sem eles, tudo.
        var inicial = limite ?? lotes ?? env;
        var rotulosInscricao = RotulosDeInscricao(b, ct);

        using var ms = new MemoryStream();
        using (var w = new Utf8JsonWriter(ms))
        {
            w.WriteStartObject();
            w.WriteStartArray("origem"); w.WriteNumberValue(ox); w.WriteNumberValue(oy); w.WriteEndArray();
            w.WriteStartArray("extensao");
            if (!inicial.IsNull)
                foreach (var v in new[] { inicial.MinX - ox, inicial.MinY - oy, inicial.MaxX - ox, inicial.MaxY - oy }) w.WriteNumberValue(Math.Round(v * 10));
            w.WriteEndArray();
            EscreverBairros(w, b, ox, oy, ct);
            w.WriteStartArray("camadas");
            foreach (var d in presentes)
            {
                ct.ThrowIfCancellationRequested();
                var cam = b[d.Camada]!;
                if (d.Camada == Camada.Logradouros) FaixaBr262(w, cam, ox, oy, ct); // a faixa da BR-262 logo antes das ruas, como no relatório
                w.WriteStartObject();
                w.WriteString("id", d.Id);
                w.WriteString("nome", d.Nome);
                w.WriteString("tipo", d.Tipo);
                w.WriteBoolean("visivel", d.Visivel);
                w.WriteStartArray("f");
                for (var i = 0; i < cam.Feicoes.Count; i++)
                {
                    ct.ThrowIfCancellationRequested();
                    var f = cam.Feicoes[i];
                    w.WriteStartObject();
                    Geometria(w, f.Geometria, ox, oy, ct);
                    if (d.Camada == Camada.Edificacoes)
                    {
                        ct.ThrowIfCancellationRequested();
                        try
                        {
                            if (b.PosicaoDoLoteDaEdificacao(f) is { } posicao) w.WriteNumber("loteConfirmado", posicao);
                        }
                        catch (TopologyException) { /* Uma projeção inválida fica sem vínculo no visor. */ }
                    }
                    // Em 2D o preenchimento par-ímpar basta. No 3D cada bloco precisa da sua própria
                    // casca e dos furos correspondentes para não transformar um segundo bloco em pátio.
                    if (d.Camada == Camada.Edificacoes && f.Geometria is MultiPolygon { NumGeometries: > 1 } blocos)
                    {
                        w.WriteStartArray("aneisPorBloco");
                        for (var j = 0; j < blocos.NumGeometries; j++)
                            w.WriteNumberValue(1 + ((Polygon)blocos.GetGeometryN(j)).NumInteriorRings);
                        w.WriteEndArray();
                    }
                    if (d.Camada == Camada.Logradouros && f.Atributo("NomeLogra") is { Length: > 0 } logra)
                    {
                        // o nome como o relatório escreve ("BR 262" → "BR-262"), a forma abreviada quando difere e a marca de rodovia
                        // (desenhada em amarelo, por cima das ruas)
                        var nome = MapaLocalizacao.NomeRua(logra.Trim());
                        w.WriteString("r", nome);
                        if (b.Mobilidade.TrechoDoEixo(f.Indice) is not null) w.WriteNumber("trechoQgis", f.Indice);
                        if (MapaLocalizacao.NomeAbreviado(logra.Trim()) is var abrev && abrev != nome) w.WriteString("a", abrev);
                        if (MapaLocalizacao.EhRodovia(logra.Trim())) w.WriteNumber("t", 1);
                        if (MapaLocalizacao.EhBr262(logra)) w.WriteBoolean("br262", true);
                    }
                    else if (d.CampoRotulo is { } campo && f.Atributo(campo) is { Length: > 0 } rotulo) w.WriteString("r", rotulo.Trim());
                    if (d.Camada == Camada.NumerosLote && f.Geometria is Point ponto)
                    {
                        if (b.LoteDoNumero(ponto) is { } unico)
                        {
                            w.WriteNumber("loteConfirmado", b.PosicaoDoLote(unico));
                            if (Inscricoes.Normalizar(unico.Atributo("InscImob")) is { } inscricao)
                                w.WriteString("inscricao", Inscricoes.Formatar(inscricao));
                        }
                        else w.WriteNull("loteConfirmado");
                    }
                    if (d.Camada is Camada.Lotes or Camada.Edificacoes && rotulosInscricao.TryGetValue(f, out var ri))
                    {
                        w.WriteString("i", ri.Texto);
                        w.WriteStartArray("li"); w.WriteNumberValue(Math.Round((ri.X - ox) * 10)); w.WriteNumberValue(Math.Round((ri.Y - oy) * 10)); w.WriteEndArray();
                        if (ri.Angulo != 0) w.WriteNumber("ai", ri.Angulo);
                        w.WriteNumber("ti", Math.Round(ri.LadoMaior, 1));
                        w.WriteNumber("tc", Math.Round(ri.LadoMenor, 1));
                    }
                    if (d.Tipo == "poligono" && d.CampoRotulo is not null && d.Camada != Camada.Lotes && f.Geometria is { IsEmpty: false } gp)
                    {
                        var p = PontoDoRotulo(gp);
                        w.WriteStartArray("l"); w.WriteNumberValue(Math.Round((p.X - ox) * 10)); w.WriteNumberValue(Math.Round((p.Y - oy) * 10)); w.WriteEndArray();
                    }
                    if (d.Camada == Camada.HidroApp)
                    {
                        if (MapaLocalizacao.FaixaApp(f.Atributo("APP")) is { Count: > 0 } app) w.WriteNumber("w", app[^1]);
                        if (f.Atributo("TIPO")?.StartsWith("Canaliz", StringComparison.OrdinalIgnoreCase) == true)
                            w.WriteBoolean("canalizado", true);
                    }
                    w.WriteEndObject();
                }
                w.WriteEndArray();
                w.WriteEndObject();
            }
            foreach (var grupo in b.Mobilidade.FeicoesDoVisor().GroupBy(f=>f.Tema))
            {
                var id = grupo.Key switch {
                    "Via" => "pmuVias", "Calçada" => "pmuCalcadas", "Ponto de ônibus" => "pmuOnibus",
                    "Sinalização viária" => "pmuPlacas", "Pesquisa de ciclistas" => "pmuCiclistas",
                    "Pesquisa de logística urbana" => "pmuLogistica", _ => null
                };
                if (id == null) continue;
                w.WriteStartObject();
                w.WriteString("id",id);
                w.WriteString("nome","SQLink · " + grupo.Key);
                w.WriteString("tipo",grupo.First().Forma is Point ? "ponto" : "linha");
                w.WriteBoolean("visivel",id == "pmuVias");
                w.WriteStartArray("f");
                foreach (var f in grupo)
                {
                    ct.ThrowIfCancellationRequested();
                    w.WriteStartObject();
                    var trecho = b.Mobilidade.TrechoDaFeicaoPmu(f.Indice);
                    Geometria(w, trecho?.Eixo.Geometria ?? f.Forma, ox, oy, ct);
                    if (trecho is not null) w.WriteNumber("trechoQgis", trecho.Eixo.Indice);
                    w.WriteNumber("refPmu",f.Indice);
                    var detalhe = b.Mobilidade.DetalhesDoVisor(f.Indice);
                    if (detalhe.Piso > 0) w.WriteNumber("piso", detalhe.Piso);
                    if (!string.IsNullOrWhiteSpace(detalhe.Placa)) w.WriteString("placaVertical", detalhe.Placa);
                    if (detalhe.Abrigo) w.WriteBoolean("abrigo", true);
                    if (b.Mobilidade.LarguraDoVisor(f.Indice) is { } largura)
                    {
                        w.WriteNumber("larguraM",largura.Metros);
                        if (largura.SemPavimento) w.WriteBoolean("semPavimento",true);
                    }
                    w.WriteString("r",string.IsNullOrWhiteSpace(f.Via) ? grupo.Key : f.Via);
                    w.WriteEndObject();
                }
                w.WriteEndArray();
                w.WriteEndObject();
            }
            w.WriteEndArray();
            w.WriteEndObject();
        }
        return ms.ToArray();
    }

    /// <summary>O rótulo da inscrição imobiliária desenhado no lote ou na edificação: o texto formatado, o ponto (dentro da forma), o
    /// ângulo do lado maior em graus (0 quando a forma é quase quadrada) e os lados do menor retângulo que contém a forma, em metros.</summary>
    sealed record RotuloInscricao(string Texto, double X, double Y, int Angulo, double LadoMaior, double LadoMenor);

    /// <summary>2026-12-02 (pedido do usuário): a inscrição de cada lote e de cada edificação no próprio polígono, e não só junto ao ponto
    /// do número do lote (lotes sem ponto de número ficavam sem inscrição). A página escreve "Lote …" e "Edif. …" (pedido do usuário:
    /// prefixo em todas). Toda edificação com inscrição ganha rótulo, inclusive a que tem a mesma do lote, e cada inscrição de
    /// edificação aparece uma vez por lote, na maior edificação que a tem.</summary>
    static Dictionary<Feicao, RotuloInscricao> RotulosDeInscricao(BaseQgis b, CancellationToken ct)
    {
        var saida = new Dictionary<Feicao, RotuloInscricao>(ReferenceEqualityComparer.Instance);
        static string? Texto(Feicao f) => f.Atributo("InscImob")?.Trim() is { Length: > 0 } t ? Inscricoes.Formatar(t) : null;
        static string Chave(Feicao f) => Inscricoes.Normalizar(f.Atributo("InscImob")) ?? f.Atributo("InscImob")?.Trim() ?? "";
        static RotuloInscricao? Rotulo(Feicao f)
        {
            if (Texto(f) is not { } t || f.Geometria is not { IsEmpty: false } g) return null;
            // Retângulo paralelo aos eixos, sem furos. O centro está no interior e o envelope
            // já é o retângulo mínimo. Preserve a orientação dos rótulos quase quadrados.
            if (g is Polygon { IsRectangle: true })
            {
                var e = g.EnvelopeInternal;
                var centro = e.Centre;
                return new(t, centro.X, centro.Y, e.Height >= 1.3 * e.Width ? 90 : 0,
                    Math.Max(e.Width, e.Height), Math.Min(e.Width, e.Height));
            }
            var p = PontoDoRotulo(g);
            var (angulo, maior, menor) = Retangulo(g);
            return new(t, p.X, p.Y, angulo, maior, menor);
        }
        if (b[Camada.Lotes] is { } lotes)
            foreach (var f in lotes.Feicoes)
            {
                ct.ThrowIfCancellationRequested();
                if (Rotulo(f) is { } r) saida[f] = r;
            }
        if (b[Camada.Edificacoes] is not { } edificacoes) return saida;
        // Só agrupar pelo lote que contém a projeção inteira. Um centro na divisa ou fora da malha
        // não pode suprimir o rótulo de outro prédio com a mesma inscrição.
        var escolhidas = new Dictionary<(Feicao Suporte, string Insc), Feicao>();
        foreach (var e in edificacoes.Feicoes)
        {
            ct.ThrowIfCancellationRequested();
            if (Texto(e) is null || e.Geometria is not { IsEmpty: false } ge) continue;
            var chave = (b.LoteDaEdificacao(e) ?? e, Chave(e));
            if (!escolhidas.TryGetValue(chave, out var atual) || ge.Area > atual.Geometria!.Area) escolhidas[chave] = e;
        }
        foreach (var e in escolhidas.Values)
        {
            ct.ThrowIfCancellationRequested();
            if (Rotulo(e) is { } re) saida[e] = re;
        }
        return saida;
    }

    /// <summary>O menor retângulo que contém a forma: a direção do lado maior em graus no sentido anti-horário (−90 a 90; 0 quando o
    /// retângulo é quase quadrado) e os dois lados em metros. A página gira o rótulo nessa direção quando ele não cabe deitado e, na
    /// edificação, só escreve a inscrição se ela couber dentro do prédio.</summary>
    static (int Angulo, double Maior, double Menor) Retangulo(Geometry g)
    {
        var env = g.EnvelopeInternal;
        var padrao = (0, Math.Max(env.Width, env.Height), Math.Min(env.Width, env.Height));
        try
        {
            if (NetTopologySuite.Algorithm.MinimumDiameter.GetMinimumRectangle(g) is not Polygon ret) return padrao;
            var c = ret.ExteriorRing.Coordinates;
            if (c.Length < 4) return padrao;
            double l1 = c[0].Distance(c[1]), l2 = c[1].Distance(c[2]);
            var maior = Math.Max(l1, l2); var menor = Math.Min(l1, l2);
            if (maior < 1.3 * menor) return (0, maior, menor);
            var (a, z) = l1 >= l2 ? (c[0], c[1]) : (c[1], c[2]);
            var ang = Math.Atan2(z.Y - a.Y, z.X - a.X) * 180 / Math.PI;
            if (ang > 90) ang -= 180; else if (ang < -90) ang += 180;
            return ((int)Math.Round(ang), maior, menor);
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or TopologyException) { return padrao; }
    }

    static void EscreverBairros(Utf8JsonWriter w, BaseQgis b, double ox, double oy, CancellationToken ct)
    {
        // O visor já desenha o polígono da camada de bairros. Não dissolver milhares de lotes
        // para reconstruir limites que seriam descartados logo após a transferência.
        var temBairros = b[Camada.Bairros] is { Feicoes.Count: > 0 };
        var nomesPorLote = new Dictionary<Feicao, HashSet<string>>(ReferenceEqualityComparer.Instance);
        foreach (var r in b.Cadastro.Registros)
        {
            ct.ThrowIfCancellationRequested();
            if (TextosConsulta.Baixada(r)) continue;
            var nome = r.Bairro.Trim();
            if (nome.Length == 0) continue;
            var (vinculo, lotes) = b.Vincular(r.InscricaoMunicipal);
            if (vinculo is not (VinculoMapa.Confirmado or VinculoMapa.MesmoTerreno) ||
                lotes[0].Geometria is not { IsEmpty: false }) continue;
            if (!nomesPorLote.TryGetValue(lotes[0], out var nomes))
                nomesPorLote[lotes[0]] = nomes = new(StringComparer.OrdinalIgnoreCase);
            nomes.Add(nome);
        }

        var bairros = nomesPorLote.Where(p => p.Value.Count == 1)
            .GroupBy(p => p.Value.Single(), StringComparer.OrdinalIgnoreCase)
            .OrderByDescending(g => g.Count()).ThenBy(g => g.Key, StringComparer.OrdinalIgnoreCase);
        w.WriteStartArray("bairros");
        foreach (var bairro in bairros)
        {
            var geometrias = bairro.Select(p => p.Key.Geometria!).ToArray();
            var centros = geometrias.Select(g => g.EnvelopeInternal.Centre).ToArray();
            var meio = new Coordinate(centros.Average(p => p.X), centros.Average(p => p.Y));
            var indice = Enumerable.Range(0, centros.Length).MinBy(i => centros[i].Distance(meio));
            var ponto = PontoDoRotulo(geometrias[indice]);
            w.WriteStartObject();
            w.WriteString("nome", bairro.Key);
            w.WriteNumber("x", Math.Round((ponto.X - ox) * 10));
            w.WriteNumber("y", Math.Round((ponto.Y - oy) * 10));
            if (!temBairros && ContornoDoBairro(geometrias) is { } contorno) Geometria(w, contorno, ox, oy, ct);
            w.WriteEndObject();
        }
        w.WriteEndArray();
    }

    /// <summary>Contorno aproximado de um bairro (2026-11-30): a base não tem limites oficiais de bairro, só o nome no cadastro. Os lotes do
    /// bairro, alargados <see cref="FolgaBairro"/> m (o vão das ruas fecha) e recolhidos de volta, viram uma mancha; partes menores que
    /// <see cref="ParteMinimaBairro"/> m² (lotes isolados, em geral cadastro fora do lugar) saem, salvo se forem a única. Null se a
    /// geometria falhar.</summary>
    static Geometry? ContornoDoBairro(IReadOnlyList<Geometry> lotes)
    {
        const double FolgaBairro = 12, ParteMinimaBairro = 2500;
        try
        {
            var alargados = lotes.Where(g => g is { IsEmpty: false }).Select(g => g.Buffer(FolgaBairro, 4)).ToList();
            if (alargados.Count == 0) return null;
            var mancha = NetTopologySuite.Operation.Union.CascadedPolygonUnion.Union(alargados).Buffer(-FolgaBairro, 4);
            var partes = Enumerable.Range(0, mancha.NumGeometries).Select(mancha.GetGeometryN).Where(p => p is Polygon && !p.IsEmpty).ToList();
            if (partes.Count == 0) return null;
            var grandes = partes.Where(p => p.Area >= ParteMinimaBairro).ToList();
            var resultado = Shapefile.Fabrica.BuildGeometry(grandes.Count > 0 ? grandes : [partes.MaxBy(p => p.Area)!]);
            return NetTopologySuite.Simplify.DouglasPeuckerSimplifier.Simplify(resultado, 1.0);
        }
        catch (Exception e) when (e is TopologyException or ArgumentException or InvalidOperationException) { return null; }
    }

    /// <summary>O <c>g</c> de uma feição: as partes em decímetros relativos à origem, sem vértice repetido no decímetro.</summary>
    static void Geometria(Utf8JsonWriter w, Geometry? geo, double ox, double oy, CancellationToken ct)
    {
        w.WriteStartArray("g");
        if (geo is { IsEmpty: false } g)
            foreach (var parte in Partes(g))
            {
                w.WriteStartArray();
                long px = long.MinValue, py = long.MinValue;
                for (var i = 0; i < parte.Length; i++)
                {
                    if ((i & 1023) == 0) ct.ThrowIfCancellationRequested();
                    var c = parte[i];
                    var x = (long)Math.Round((c.X - ox) * 10);
                    var y = (long)Math.Round((c.Y - oy) * 10);
                    if (x == px && y == py) continue; // vértice repetido no decímetro
                    w.WriteNumberValue(x);
                    w.WriteNumberValue(y);
                    px = x; py = y;
                }
                w.WriteEndArray();
            }
        w.WriteEndArray();
    }

    /// <summary>Referência estimada da BR-262 a partir do eixo da base de logradouros, sujeita à confirmação pelo DNIT.</summary>
    static void FaixaBr262(Utf8JsonWriter w, CamadaCarregada ruas, double ox, double oy, CancellationToken ct)
    {
        var eixos = ruas.Feicoes.Where(f => f.Geometria is LineString or MultiLineString && MapaLocalizacao.EhBr262(f.Atributo("NomeLogra") ?? ""))
            .Select(f => f.Geometria!).ToList();
        if (eixos.Count == 0) return;
        ct.ThrowIfCancellationRequested();
        Geometry eixo;
        try { eixo = Shapefile.Fabrica.BuildGeometry(eixos).Union(); }
        catch (TopologyException) { eixo = Shapefile.Fabrica.BuildGeometry(eixos); }
        const double dominio = MapaLocalizacao.FaixaDominioBr262;
        ct.ThrowIfCancellationRequested();
        Geometry faixa;
        try { faixa = eixo.Buffer(dominio, 8); }
        catch (TopologyException) { return; }
        w.WriteStartObject();
        w.WriteString("id", "dnit");
        w.WriteString("nome", "BR-262 · referência estimada de 40 m (confirmar com o DNIT)");
        w.WriteString("tipo", "poligono");
        w.WriteBoolean("visivel", true);
        w.WriteStartArray("f");
        w.WriteStartObject();
        Geometria(w, faixa, ox, oy, ct);
        w.WriteString("r", $"BR-262: referência estimada de {dominio:0} m do eixo (confirmar com o DNIT)");
        w.WriteNumber("w", dominio);
        w.WriteEndObject();
        w.WriteEndArray();
        w.WriteEndObject();
    }

    /// <summary>As partes desenháveis: os anéis (casca e furos) de cada polígono, as linhas, ou o ponto.</summary>
    static IEnumerable<Coordinate[]> Partes(Geometry g)
    {
        switch (g)
        {
            case Polygon p:
                yield return p.ExteriorRing.Coordinates;
                foreach (var furo in p.InteriorRings) yield return furo.Coordinates;
                break;
            case Point pt:
                yield return [pt.Coordinate];
                break;
            case LineString l:
                yield return l.Coordinates;
                break;
            case GeometryCollection col:
                for (var i = 0; i < col.NumGeometries; i++)
                    foreach (var parte in Partes(col.GetGeometryN(i))) yield return parte;
                break;
        }
    }

    /// <summary>Ponto do rótulo de um polígono: o ponto interior do maior polígono (dentro da forma, mesmo em formas côncavas).</summary>
    static Coordinate PontoDoRotulo(Geometry g)
    {
        var maior = g;
        if (g is GeometryCollection col && col.NumGeometries > 0)
            maior = Enumerable.Range(0, col.NumGeometries).Select(col.GetGeometryN).MaxBy(x => x.Area) ?? g;
        try { return maior.InteriorPoint.Coordinate; }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or NetTopologySuite.Geometries.TopologyException) { return maior.EnvelopeInternal.Centre; }
    }

    /// <summary>A página do visualizador (HTML com o script e o estilo), embutida neste assembly.</summary>
    public static byte[] Pagina() => Recurso("visor.html");

    public static async Task<byte[]> Municipio3dAsync(string? pastaQgis, Action? aoRecuperarModelo = null)
    {
        if (!string.IsNullOrWhiteSpace(pastaQgis))
        {
            var pasta = Path.Combine(pastaQgis, "Visor 3D");
            try
            {
                using var manifesto = JsonDocument.Parse(await ModeloMunicipal3d.LerLimitadoAsync(Path.Combine(pasta, "versao.json"), 64 * 1024));
                var raiz = manifesto.RootElement;
                if (raiz.ValueKind == JsonValueKind.Object &&
                    raiz.TryGetProperty("versao", out var versao) && versao.ToString() == "5.4" &&
                    raiz.TryGetProperty("schema", out var schema) && schema.ValueKind == JsonValueKind.Number &&
                    schema.TryGetInt32(out var formato) && formato == 1 &&
                    raiz.TryGetProperty("sha256", out var hash) && hash.ValueKind == JsonValueKind.String)
                {
                    var dados = await ModeloMunicipal3d.LerLimitadoAsync(Path.Combine(pasta, "municipio3d.json"), 128 * 1024 * 1024);
                    if (string.Equals(Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(dados)),
                        hash.GetString(), StringComparison.OrdinalIgnoreCase) && ModeloMunicipal3d.Valido(dados)) return dados;
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or InvalidDataException)
            {
                System.Diagnostics.Debug.WriteLine(e.Message);
            }
            aoRecuperarModelo?.Invoke();
        }
        return Recurso("municipio3d.json");
    }

    public static byte[] Recurso(string nome)
    {
        using var s = Assembly.GetExecutingAssembly().GetManifestResourceStream(nome)
            ?? throw new InvalidOperationException("A página do Visualizador QGIS não está no programa.");
        var dados = new byte[checked((int)s.Length)];
        s.ReadExactly(dados);
        return dados;
    }
}

/// <summary>Uma linha da ficha do lote no visualizador: rótulo, valor e o tom do valor (<c>ok</c>, <c>alerta</c>, <c>erro</c> ou nulo).</summary>
public sealed record LinhaFicha(string Rotulo, string Valor, string? Tom = null);

/// <summary>A ficha do lote clicado no visualizador. <see cref="Inscricao"/> é a do cadastro quando o lote tem registro
/// (<see cref="NoCadastro"/>); senão, a do desenho. <see cref="X"/>/<see cref="Y"/> são UTM e <see cref="Lat"/>/<see cref="Lon"/> graus,
/// do ponto interior do lote.</summary>
public sealed record FichaLote(int Indice, string Inscricao, string InscricaoFormatada, bool NoCadastro, IReadOnlyList<LinhaFicha> Linhas,
    double X, double Y, double Lat, double Lon)
{
    public Feicao? LoteSelecionado { get; init; }
    public bool Edificacao { get; init; }
    public bool PodeGerarRelatorio => LoteSelecionado is not null && !ConflitoCadastral;
    public bool ConflitoCadastral { get; init; }

    // Cada parcial do GPI substitui Linhas por meio de "with", sem trocar o lote ou a edificação.
    public bool MesmaSelecaoParaRelatorio(FichaLote? atual) =>
        PodeGerarRelatorio && atual is { PodeGerarRelatorio: true } && Indice == atual.Indice &&
        Edificacao == atual.Edificacao && Inscricao == atual.Inscricao && NoCadastro == atual.NoCadastro &&
        ReferenceEquals(LoteSelecionado, atual.LoteSelecionado);
}

public static class FichaVisor
{
    static readonly CultureInfo Br = CultureInfo.GetCultureInfo("pt-BR");
    public static IReadOnlyList<int> IndicesDosLotes(BaseQgis b, RegistroCadastro r) =>
        b.Vincular(r).Lotes.Select(b.PosicaoDoLote).ToArray();

    public static FichaLote? MontarEdificacao(BaseQgis b, int indice)
    {
        if (b[Camada.Edificacoes] is not { } camada || (uint)indice >= (uint)camada.Feicoes.Count) return null;
        var edificio = camada.Feicoes[indice];
        if (edificio.Geometria is not { IsEmpty: false } geo) return null;
        var inscricao = Inscricoes.Normalizar(edificio.Atributo("InscImob")) ?? "";
        var cadastro = inscricao.Length > 0 ? b.Cadastro.RegistroUnico(inscricao) : null;
        var lote = b.LoteDaEdificacao(edificio);
        var conflito = cadastro is not null && lote is not null && b.Vincular(cadastro).Lotes is { Count: > 0 } candidatos
            && !candidatos.Contains(lote);
        var linhas = new List<LinhaFicha> { new("Seleção", "Edificação"), new("Área de projeção", M2(geo.Area)) };
        if (cadastro is null) linhas.Add(new("Cadastro", "Sem correspondência para a inscrição da edificação.", "alerta"));
        else
        {
            linhas.Add(new("Contribuinte", cadastro.Contribuinte));
            linhas.Add(new("Endereço", cadastro.Endereco));
            linhas.Add(new("Situação", cadastro.Situacao));
        }
        if (lote is null) linhas.Add(new("Vínculo com o mapa", "Projeção sem lote único. Selecione um lote para gerar o relatório.", "alerta"));
        else if (conflito) linhas.Add(new("Vínculo com o mapa", "O cadastro aponta outro lote. Confira as inscrições e selecione o terreno no mapa.", "erro"));
        else
        {
            if (Inscricoes.Terreno(lote.Atributo("InscImob") ?? "") is { } chave && Inscricoes.Terreno(inscricao) is { } outra && chave != outra)
                linhas.Add(new("Vínculo com o mapa", "Inscrições de terrenos diferentes. Conferir o vínculo espacial.", "alerta"));
            AdicionarCondicionantes(b, lote.Geometria!, linhas);
        }
        var ponto = geo.InteriorPoint;
        var (lat, lon) = Utm.ParaGraus(ponto.X, ponto.Y);
        return new FichaLote(indice, inscricao, Inscricoes.Formatar(inscricao), cadastro is not null, linhas, ponto.X, ponto.Y, lat, lon)
            { LoteSelecionado = lote, Edificacao = true, ConflitoCadastral = conflito };
    }

    /// <summary>Monta a ficha do lote na posição <paramref name="indice"/> da camada de lotes; null se a posição não existe.</summary>
    public static FichaLote? Montar(BaseQgis b, int indice, CancellationToken ct = default)
    {
        if (b[Camada.Lotes] is not { } lotes || indice < 0 || indice >= lotes.Feicoes.Count) return null;
        var f = lotes.Feicoes[indice];
        if (f.Geometria is not { IsEmpty: false } geo) return null;
        var noDesenho = f.Atributo("InscImob")?.Trim() ?? "";
        var normal = Inscricoes.Normalizar(noDesenho);
        var registro = normal is null ? null : b.Cadastro.RegistroUnico(normal);
        var linhas = new List<LinhaFicha>();
        void L(string rotulo, string? valor, string? tom = null) { if (!string.IsNullOrWhiteSpace(valor)) linhas.Add(new(rotulo, valor.Trim(), tom)); }

        if (registro is not null)
        {
            L("Contribuinte", registro.Contribuinte);
            L("Endereço", registro.Endereco);
            L("Bairro", registro.Bairro);
            L("Situação", registro.Situacao, TextosConsulta.Baixada(registro) ? "alerta" : null);
        }
        else if (normal is not null && b.Cadastro.PorInscricao(normal).Count > 0)
            L("Cadastro", "Sem registro ativo único para esta inscrição. Confira as duplicidades e a situação cadastral.", "alerta");
        else L("Cadastro", noDesenho.Length == 0 ? "Lote sem inscrição no desenho" : "Inscrição do desenho sem registro vigente no cadastro", "alerta");

        // A análise do relatório (zona, frente, APP…) a partir do registro; sem registro, de um registro só com a inscrição do desenho.
        var r = registro ?? new RegistroCadastro(-1, new Dictionary<string, string?> { ["inscricao_municipal"] = normal ?? noDesenho });
        var a = b.AnalisarSelecionado(r, f, ct);
        var lote = a?.Lote ?? geo;
        if (a is not null && a.Vinculo != VinculoMapa.Confirmado) L("Vínculo com o mapa", TextosConsulta.Rotulo(a.Vinculo), "alerta");
        // Quadra e número do lote do desenho, só o que a base tem (sem quadra, a linha é só "Lote").
        var quadra = a?.Quadra?.Trim();
        var numero = a?.NumeroLoteDesenho?.Trim();
        if (!string.IsNullOrEmpty(quadra) && !string.IsNullOrEmpty(numero)) L("Quadra e lote", $"Quadra {quadra} · Lote {numero}");
        else if (!string.IsNullOrEmpty(numero)) L("Lote", numero);
        else L("Quadra", quadra);
        L("Loteamento", a?.Loteamento);
        var areaBase = AnaliseImovel.Numero(f.Atributo("AREA"));
        L("Área do terreno", areaBase is > 0 ? $"{M2(areaBase.Value)} (base)" : $"{M2(lote.Area)} (calculada)");
        if (a?.Frentes.FirstOrDefault() is { } frente)
            L("Testada", $"{frente.Testada.ToString("N2", Br)} m (estimativa pelo eixo) · {MapaLocalizacao.NomeRua(frente.Logradouro)}");
        if (b[Camada.Edificacoes] is not null)
        {
            var edif = a?.Edificacoes.Sum(e => e.AreaNoLote) ?? 0;
            L("Edificações (projeção)", edif > 0 ? M2(edif) : b[Camada.Edificacoes]!.CoberturaIncompleta
                ? CondicionantesTerritoriais.Incompleta : "Nenhuma no desenho");
        }
        AdicionarCondicionantes(b, lote, linhas, a);

        var ponto = lote.InteriorPoint.Coordinate;
        var (lat, lon) = Utm.ParaGraus(ponto.X, ponto.Y);
        var insc = registro?.InscricaoMunicipal ?? normal ?? noDesenho;
        if (a is not null)
            foreach (var via in MobilidadePmu.ViasDoImovel(a))
            {
                var testada = b.Mobilidade.NaTestada(b,a,via, aceitarInscricaoAnterior: true);
                if (testada.Count > 0 && a.Vinculo == VinculoMapa.InscricaoAnterior) L("Referência SQLink","Geometria da inscrição anterior, pendente de confirmação.");
                if (testada.Count > 0)
                    foreach (var local in testada) L("SQLink · "+via,local.Resumo);
                if (!testada.Any(t => t.Tabela == "Via") && b.Mobilidade.ReferenciaDoLogradouro(a.Lote, via) is { Vazia: false } referencia)
                {
                    L("SQLink · "+via,MobilidadePmu.GranularidadeLote);
                    foreach (var dado in referencia.Proximos) L("SQLink · "+via,dado.Resumo);
                    if (referencia.Outros.Count > 0) L("SQLink · "+via,"Outros trechos: "+MobilidadePmu.ListarIds(referencia.Outros));
                }
            }
        return new FichaLote(indice, insc, Inscricoes.Formatar(insc), registro is not null, linhas, ponto.X, ponto.Y, lat, lon) { LoteSelecionado = f };
    }

    static void AdicionarCondicionantes(BaseQgis b, Geometry lote, List<LinhaFicha> linhas, AnaliseImovel? analise = null)
    {
        const string indisponivel = CondicionantesTerritoriais.Indisponivel;
        var parciais = Enum.GetValues<Camada>().Where(c => b[c]?.CoberturaIncompleta == true).Select(FontesQgis.Rotulo).ToArray();
        if (parciais.Length > 0) linhas.Add(new("Cobertura incompleta", string.Join(", ", parciais), "alerta"));
        var zona = analise?.Zoneamento ?? ZoneamentoLote.Consultar(b, lote);
        var partes = zona.Zona.Length == 0 && zona.Partes.Count > 0
            ? " · " + string.Join(", ", zona.Partes.Select(p => $"{p.Zona} {p.Percentual.ToString("N2", Br)}%")) : "";
        linhas.Add(new("Zona", zona.Descricao + partes, zona.Zona.Length == 0 ? "alerta" : null));
        var cursos = CondicionantesTerritoriais.Cursos(b, lote);
        var agua = CondicionantesTerritoriais.Hidrografia(b, cursos);
        linhas.Add(new("APP", string.Join(" · ", new[] { agua.Chip, agua.Valor, agua.Nota }.Where(v => v is not null)),
            agua.Alerta == "r" ? "erro" : agua.Alerta == "a" || agua.Valor == indisponivel ? "alerta" : null));
        if (CondicionantesTerritoriais.AreaVerde(b, lote) is { } verde)
            linhas.Add(new("Área verde / APP", verde + " · conferir a identificação na base", "alerta"));
        if (CondicionantesTerritoriais.Rodovia(b, lote, MapaLocalizacao.FaixaDominioBr262) is { } br)
            linhas.Add(new("BR-262", $"Eixo a {br.DistanciaEixo.ToString("N1", Br)} m · referência estimada de {br.Dominio:0} m. Confirmar o trecho com o DNIT.", "alerta"));
        else if (CondicionantesTerritoriais.FaltaEixoBr262(b) is { } falta) linhas.Add(new("BR-262", falta, "alerta"));
        if (b[Camada.FaixaDominioDer] is { Feicoes.Count: > 0 })
        {
            var der = MapaLocalizacao.SituacaoFaixaDer(b, lote);
            var parcial = b[Camada.FaixaDominioDer]!.CoberturaIncompleta;
            linhas.Add(new("Faixa DER", der?.TrimEnd('.') ?? (parcial ? CondicionantesTerritoriais.Incompleta : "Sem sobreposição na base"),
                der is not null ? "erro" : parcial ? "alerta" : null));
        }
        else linhas.Add(new("Faixa DER", indisponivel, "alerta"));
        var perimetro = analise is null ? CondicionantesTerritoriais.Cobertura(b, lote, Camada.PerimetroUrbano, "NOME") : analise.PerimetroUrbano;
        var auc = analise is null ? CondicionantesTerritoriais.Cobertura(b, lote, Camada.Auc, "Perímetro", "Perimetro") : analise.Auc;
        void Cobertura(string nome, string? resultado, string fora) =>
            linhas.Add(new(nome, resultado is null ? indisponivel : resultado.Length == 0 ? fora : resultado,
                resultado is null || resultado.StartsWith("Cobertura") || resultado.StartsWith("Geometria") ? "alerta" : null));
        Cobertura("Perímetro urbano", perimetro, "Fora do perímetro urbano da base");
        Cobertura("AUC", auc, "Fora das AUCs da base");
    }

    static string M2(double v) => $"{v.ToString("N2", Br)} m²";
}

/// <summary>Os endereços do Google Maps abertos pela aba Imóveis (no navegador do Windows).</summary>
public static class GoogleMaps
{
    /// <summary>O município, quando não há ponto a mostrar.</summary>
    public const string Municipio = "https://www.google.com/maps/place/Venda+Nova+do+Imigrante,+ES";

    /// <summary>Um ponto (graus) com o marcador do Google Maps.</summary>
    public static string Ponto(double lat, double lon) =>
        $"https://www.google.com/maps/search/?api=1&query={lat.ToString("F6", CultureInfo.InvariantCulture)},{lon.ToString("F6", CultureInfo.InvariantCulture)}";

    /// <summary>Um ponto UTM (SIRGAS 2000 / UTM 24S) com o marcador do Google Maps.</summary>
    public static string PontoUtm(double x, double y)
    {
        var (lat, lon) = Utm.ParaGraus(x, y);
        return Ponto(lat, lon);
    }
}
