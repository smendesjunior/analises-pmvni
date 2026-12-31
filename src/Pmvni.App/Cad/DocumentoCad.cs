using System.Text;
using ACadSharp;
using ACadSharp.Entities;
using ACadSharp.IO;
using ACadSharp.Objects;
using ACadSharp.Tables;
using ACadSharp.Types.Units;
using CSMath;
using CSMath.Extensions;

namespace Pmvni.App.Cad;

/// <summary>Documento editável em memória. O WebView recebe apenas uma projeção 2D e identificadores da sessão.</summary>
internal sealed partial class DocumentoCad
{
    readonly string? origem;
    readonly CadDocument documento;
    readonly HashSet<string> avisos = new(StringComparer.Ordinal);
    readonly Dictionary<string, Entity> editaveis = new();
    readonly Dictionary<string, FeicaoCad> feicoes = new();
    readonly Dictionary<ulong, string> alteracoes = new();
    readonly HashSet<ulong> deslocadas = new();
    readonly object sincronismo = new();

    DocumentoCad(string? caminho, CadDocument doc, IEnumerable<string> leitura)
    {
        origem = caminho == null ? null : Path.GetFullPath(caminho);
        documento = doc;
        avisos.UnionWith(leitura);
    }

    /// <summary>O nome do arquivo de origem, com a extensão; "Desenho novo" se o desenho nasceu no app.</summary>
    internal string Nome => origem == null ? "Desenho novo" : Path.GetFileName(origem);

    /// <summary>A extensão sugerida para a cópia: a do arquivo de origem (um DXF continua DXF); DWG no desenho novo.</summary>
    internal string ExtensaoDaCopia => origem != null && Path.GetExtension(origem).Equals(".dxf", StringComparison.OrdinalIgnoreCase) ? ".dxf" : ".dwg";

    static CadDocument Ler(string caminho, NotificationEventHandler? notificar = null) =>
        Path.GetExtension(caminho).ToLowerInvariant() switch
        {
            ".dwg" => DwgReader.Read(caminho, new DwgReaderConfiguration { KeepUnknownEntities = true, KeepUnknownNonGraphicalObjects = true }, notificar),
            ".dxf" => DxfReader.Read(caminho, new DxfReaderConfiguration { KeepUnknownEntities = true, KeepUnknownNonGraphicalObjects = true }, notificar),
            _ => throw new InvalidDataException("Escolha um arquivo DWG ou DXF.")
        };

    internal static DocumentoCad Abrir(string caminho)
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        var leitura = new HashSet<string>();
        var doc = Ler(caminho, (_, e) => Registrar(leitura, "Leitura", e));
        return new DocumentoCad(caminho, doc, leitura);
    }

    static void Registrar(HashSet<string> destino, string etapa, NotificationEventArgs e)
    {
        if (e.NotificationType != NotificationType.None && destino.Count < 30)
            destino.Add($"{etapa} ({e.NotificationType}): {e.Message}");
    }

    internal object Modelo(CancellationToken cancelamento = default, int limiteVisitas = 2_000_000)
    {
        lock (sincronismo)
        {
            cancelamento.ThrowIfCancellationRequested();
            editaveis.Clear();
            feicoes.Clear();
            var entidades = new List<FeicaoCad>();
            var layouts = new List<string>();
            var omissoes = new Dictionary<(string Camada, string Motivo), int>();
            var mensagens = new HashSet<string>(avisos, StringComparer.Ordinal);
            var esgotado = false;
            int visitas = 0;
            // Cada célula da matriz custa uma visita, mesmo quando o bloco não tem filhos visíveis.
            bool Visitar()
            {
                cancelamento.ThrowIfCancellationRequested();
                if (visitas < limiteVisitas) { visitas++; return true; }
                esgotado = true;
                return false;
            }
            var coresRgb = new Dictionary<int, string>();
            var unidade = documento.Header.InsUnits;
            var metros = Metros(unidade);
            foreach (var bloco in documento.BlockRecords.Where(b => b == documento.ModelSpace || b.Layout?.IsPaperSpace == true)
                .OrderBy(b => b == documento.ModelSpace ? -1 : b.Layout.TabOrder))
            {
                var layout = bloco == documento.ModelSpace ? "Model" : bloco.Layout.Name;
                layouts.Add(layout);
                var visitados = new HashSet<BlockRecord> { bloco };
                foreach (var e in bloco.Entities)
                {
                    Incluir(e, layout, bloco.Layout, "", p => p, null, PaletaAci[7], 0);
                    if (esgotado) break;
                }
                if (esgotado) break;

                void Incluir(Entity e, string nomeLayout, Layout? papel, string prefixo, Func<XYZ, XYZ> mundo,
                    Layer? herdada, string corBloco, int nivel)
                {
                    if (!Visitar()) return;
                    // Na camada 0 a peça herda a camada da inserção. BYBLOCK herda sua cor, que pode ser outra.
                    var camada = e.Layer;
                    if (herdada != null && camada is null or { Name: "0" }) camada = herdada;
                    void Omitir(string motivo)
                    {
                        var chave = (camada?.Name ?? "0", motivo);
                        omissoes[chave] = omissoes.GetValueOrDefault(chave) + 1;
                    }
                    if (e is AttributeDefinition) return;
                    if (camada?.IsOn == false) { Omitir("camada desligada"); return; }
                    if (camada?.Flags.HasFlag(LayerFlags.Frozen) == true) { Omitir("camada congelada"); return; }
                    if (e.IsInvisible) { Omitir("entidade invisível"); return; }
                    string id = prefixo + e.Handle.ToString("X");
                    var tinta = e.Color;
                    var cor = tinta.IsByBlock ? corBloco :
                        CorDoVisor(tinta.IsByLayer ? camada?.Color ?? Color.Default : tinta, coresRgb) ?? PaletaAci[7];
                    if (e is Insert insercao)
                    {
                        if (insercao.Block is not { } refBloco || nivel >= 24 || !visitados.Add(refBloco))
                        {
                            Omitir("referência de bloco ausente, cíclica ou excessivamente aninhada");
                            return;
                        }
                        try
                        {
                            if (refBloco.IsUnloaded || refBloco.Flags.HasFlag(ACadSharp.Blocks.BlockTypeFlags.XRef) && refBloco.Entities.Count == 0)
                                Omitir($"referência externa sem geometria incorporada ({refBloco.Name})");
                            var t = insercao.GetTransform();
                            foreach (var atributo in insercao.Attributes)
                            {
                                Incluir(atributo, nomeLayout, papel, prefixo, mundo, camada, cor, nivel);
                                if (esgotado) return;
                            }
                            // Em uma matriz, o espaçamento é medido nos eixos girados da inserção, antes da escala do bloco.
                            var giro = Transform.CreateRotation(XYZ.AxisZ, insercao.Rotation);
                            int linhas = Math.Max(1, (int)insercao.RowCount), colunas = Math.Max(1, (int)insercao.ColumnCount);
                            if ((long)linhas * colunas > 100000) throw new InvalidDataException("Matriz de blocos grande demais para o visor.");
                            for (int r = 0; r < linhas; r++)
                                for (int c = 0; c < colunas; c++)
                                {
                                    if (!Visitar()) return;
                                    XYZ delta = giro.ApplyRotation(new XYZ(c * insercao.ColumnSpacing, r * insercao.RowSpacing, 0));
                                    string prefixoFilhos = linhas * colunas == 1 ? id + "/" : $"{id}[{r},{c}]/";
                                    Func<XYZ, XYZ> mundoFilhos = p => mundo(t.ApplyTransform(p) + delta);
                                    foreach (var filho in refBloco.Entities)
                                    {
                                        Incluir(filho, nomeLayout, papel, prefixoFilhos, mundoFilhos, camada, cor, nivel + 1);
                                        if (esgotado) return;
                                    }
                                }
                        }
                        finally { visitados.Remove(refBloco); }
                        return;
                    }
                    if (e is Viewport { RepresentsPaper: true }) return;
                    var feicao = new FeicaoCad { id = id, camada = camada?.Name ?? "0", cor = cor, layout = nomeLayout };
                    bool projetado;
                    try { projetado = GeometriaCad.Extrair(e, feicao, mundo, papel, metros); }
                    catch (Exception ex) when (ex is ArgumentException or KeyNotFoundException or FormatException or ArithmeticException or InvalidOperationException or NotImplementedException or NotSupportedException)
                    {
                        projetado = false;
                    }
                    if (!projetado)
                    {
                        string tipo = e.ObjectName ?? e.GetType().Name;
                        Omitir($"{tipo} sem representação neste visor");
                        return;
                    }
                    if (entidades.Count >= 1000000) throw new InvalidDataException("O desenho ultrapassa um milhão de entidades visíveis.");
                    bool livre = nivel == 0 && e.Layer?.Flags.HasFlag(LayerFlags.Locked) != true;
                    feicao.editavel = livre && e is TextEntity or MText or Dimension;
                    feicao.movel = livre && e is Line or LwPolyline or Polyline2D or Polyline3D;
                    if (feicao.editavel || feicao.movel) editaveis[id] = e;
                    entidades.Add(feicao);
                    feicoes[id] = feicao;
                }
            }
            MarcarEdicao(entidades, cancelamento);
            if (esgotado)
                mensagens.Add($"Geometria parcial. O visor atingiu o limite global de {limiteVisitas} visitas a entidades e instâncias de blocos.");
            foreach (var (chave, quantidade) in omissoes)
                mensagens.Add($"Camada {chave.Camada} · {quantidade} ocorrência(s) omitida(s) por {chave.Motivo}.");
            return new { nome = origem == null ? "Desenho novo.dwg" : Path.GetFileName(origem), unidade = unidade.ToString(), metrosPorUnidade = metros,
                layouts, entidades, avisos = mensagens.ToArray(), projecaoParcial = esgotado };
        }
    }

    internal object ResumoSelecao(IEnumerable<string> ids)
    {
        lock (sincronismo)
        {
            var metros = Metros(documento.Header.InsUnits);
            var unicas = ids.Distinct(StringComparer.Ordinal).Take(31).ToArray();
            if (unicas.Length > 30) throw new InvalidOperationException("Selecione até 30 entidades para a conferência rápida.");
            if (unicas.Any(id => !feicoes.ContainsKey(id)))
                throw new InvalidOperationException("A seleção mudou. Selecione a região atual antes de consultar.");
            var selecionadas = unicas.Select(id =>
            {
                var f = feicoes[id];
                var pontos = f.pontosCota ?? f.pontos;
                double? comprimento = GeometriaDaIaCad.TemComprimento(f) ? GeometriaDaIaCad.Comprimento(f) : null;
                double? m = f.layout == "Model" ? metros : null;
                return new { f.id, f.tipo, f.layout, f.camada, texto = f.texto?[..Math.Min(512, f.texto.Length)], f.medidaFormatada,
                    f.medida, f.tipoCota, f.fatorCota, f.precisao, f.area, f.escalaViewport, f.fechada,
                    comprimento, comprimentoM = comprimento * m, areaM2 = f.area * m * m,
                    inicio = pontos.FirstOrDefault(), fim = pontos.LastOrDefault() };
            }).ToArray();
            return new { unidadeDoModelo = documento.Header.InsUnits.ToString(), metrosPorUnidadeDoModelo = metros, entidades = selecionadas };
        }
    }

    internal void EditarTexto(string id, string texto)
    {
        lock (sincronismo)
        {
            if (texto is null || texto.Length > 32767) throw new ArgumentException("Texto inválido ou muito longo.");
            if (!editaveis.TryGetValue(id, out var e)) throw new InvalidOperationException("Selecione um texto ou uma cota editável.");
            var textoAnterior = MemorizarTexto(e);
            switch (e)
            {
                case Dimension d:
                    var anterior = d.Text;
                    try
                    {
                        d.Text = texto;
                        // O bloco anônimo é a representação que muitos visualizadores desenham sem regenerar a cota.
                        var anotacoes = d.Block?.Entities.Where(item => item is MText or TextEntity).Take(2).ToArray();
                        if (anotacoes?.Length == 1)
                        {
                            string exibido = d.GetMeasurementText();
                            if (anotacoes[0] is MText mt) mt.Value = exibido;
                            else ((TextEntity)anotacoes[0]).Value = exibido;
                        }
                        else if (anotacoes?.Length > 1)
                            throw new InvalidOperationException("A cota contém várias anotações no bloco gráfico. Edite essa cota no CAD de origem.");
                    }
                    catch { d.Text = anterior; throw; }
                    break;
                case TextEntity t: t.Value = texto; break;
                case MText m: m.Value = texto; break;
                default: throw new InvalidOperationException("Entidade sem texto editável.");
            }
            alteracoes[e.Handle] = texto;
            AnotarTexto(e, textoAnterior);
        }
    }

    internal void Mover(string id, double dx, double dy)
    {
        lock (sincronismo)
        {
            if (!double.IsFinite(dx) || !double.IsFinite(dy)) throw new ArgumentException("Informe deslocamentos numéricos finitos.");
            // O deslocamento passa pelo histórico da edição (EdicaoCad.cs); o que segue fica para o que ela não alcança.
            if (MoverComHistorico(id, dx, dy)) return;
            if (!editaveis.TryGetValue(id, out var entidade) || !feicoes.TryGetValue(id, out var f) || !f.movel)
                throw new InvalidOperationException("Selecione uma linha ou polilinha editável fora de um bloco.");
            if (!f.pontos.All(p => double.IsFinite(p[0]+dx) && double.IsFinite(p[1]+dy)))
                throw new ArgumentOutOfRangeException(nameof(dx), "O deslocamento ultrapassa o intervalo das coordenadas.");
            var delta = new XYZ(dx, dy, 0);
            // Fora do histórico: desfazer tudo já não leva ao desenho gravado (EdicaoCad.NoPontoGravado).
            pontoGravadoPerdido = true;
            ResumirHistorico();
            switch (entidade)
            {
                case Line l:
                    l.StartPoint += delta;
                    l.EndPoint += delta;
                    break;
                case Polyline3D pol3:
                    foreach (var v in pol3.Vertices) v.Location += delta;
                    break;
                case IPolyline pol2:
                    // Os vértices 2D e a elevação estão no referencial do objeto. Converte o vetor
                    // solicitado no mapa para esses três eixos, inclusive se a polilinha for inclinada.
                    var plano = new Transform(Matrix4.GetArbitraryAxis(pol2.Normal));
                    var local = new XYZ(delta.Dot(plano.ApplyTransform(XYZ.AxisX)), delta.Dot(plano.ApplyTransform(XYZ.AxisY)), delta.Dot(pol2.Normal));
                    foreach (var v in pol2.Vertices)
                    {
                        if (v.Location is XY xy) v.Location = new XY(xy.X + local.X, xy.Y + local.Y);
                        else if (v.Location is XYZ xyz) v.Location = new XYZ(xyz.X + local.X, xyz.Y + local.Y, xyz.Z);
                    }
                    pol2.Elevation += local.Z;
                    break;
            }
            deslocadas.Add(entidade.Handle);
        }
    }

    static bool MesmosPontos(Entity original, Entity? copia)
    {
        if (copia?.ObjectType != original.ObjectType) return false;
        // Compara os vértices XYZ e as curvaturas; a amostragem 2D do visor não detectaria perda de elevação.
        static IEnumerable<(XYZ ponto, double bulge)> Vertices(Entity e)
        {
            if (e is Line l) return [(l.StartPoint,0), (l.EndPoint,0)];
            var pol = (IPolyline)e;
            return pol.Vertices.Select(v => (v.Location is XYZ p ? p : new XYZ(((XY)v.Location).X, ((XY)v.Location).Y,pol.Elevation), v.Bulge));
        }
        if (original is IPolyline p1 && copia is IPolyline p2 &&
            (p1.IsClosed != p2.IsClosed || p1.Elevation != p2.Elevation || !p1.Normal.Equals(p2.Normal))) return false;
        return Vertices(original).SequenceEqual(Vertices(copia!));
    }

    internal void SalvarCopia(string caminho)
    {
        lock (sincronismo)
        {
            string destino = Path.GetFullPath(caminho);
            if (string.Equals(destino, origem, StringComparison.OrdinalIgnoreCase))
                throw new IOException("Escolha outro nome para preservar o desenho original.");
            string ext = Path.GetExtension(destino).ToLowerInvariant();
            if (ext is not (".dwg" or ".dxf")) throw new IOException("A cópia precisa ter extensão .dwg ou .dxf.");
            string temporario = Path.Combine(Path.GetDirectoryName(destino)!, $".cad-{Guid.NewGuid():N}{ext}");
            try
            {
                var escrita = new HashSet<string>();
                void Notificar(object sender, NotificationEventArgs e)
                {
                    if (e.NotificationType == NotificationType.Error) throw new InvalidDataException(e.Message);
                    Registrar(escrita, "Gravação", e);
                }
                if (ext == ".dwg") DwgWriter.Write(temporario, documento, notification: Notificar);
                else DxfWriter.Write(temporario, documento, notification: Notificar);
                var copia = Ler(temporario);
                foreach (var (handle, esperado) in alteracoes)
                {
                    var lido = copia.GetCadObject(handle) switch
                    {
                        Dimension d => d.Text ?? "",
                        MText m => m.Value ?? "",
                        TextEntity t => t.Value ?? "",
                        _ => null
                    };
                    if (lido != esperado) throw new InvalidDataException($"O texto da entidade {handle:X} não foi preservado ao reabrir a cópia.");
                }
                foreach (var handle in deslocadas)
                    if (!MesmosPontos(documento.GetCadObject<Entity>(handle), copia.GetCadObject(handle) as Entity))
                        throw new InvalidDataException($"A geometria deslocada da entidade {handle:X} não foi preservada ao reabrir a cópia.");
                ConferirCriadas(copia);
                ConferirEdicoes(copia);
                foreach (var bloco in documento.BlockRecords)
                {
                    if (!copia.BlockRecords.TryGetValue(bloco.Name, out var reaberto) ||
                        bloco.Entities.Count != reaberto.Entities.Count ||
                        !bloco.Entities.Select(e => (e.Handle, e.ObjectType)).ToHashSet()
                            .SetEquals(reaberto.Entities.Select(e => (e.Handle, e.ObjectType))))
                        throw new InvalidDataException($"A biblioteca não preservou todas as entidades de {bloco.Name} ao reabrir a cópia.");
                }
                File.Move(temporario, destino, true);
                avisos.UnionWith(escrita);
            }
            finally { if (File.Exists(temporario)) File.Delete(temporario); }
        }
    }

    static double? Metros(UnitsType unidade) => unidade switch
    {
        UnitsType.Meters => 1, UnitsType.Millimeters => .001, UnitsType.Centimeters => .01, UnitsType.Decimeters => .1,
        UnitsType.Kilometers => 1000, UnitsType.Inches => .0254, UnitsType.Feet => .3048, UnitsType.Yards => .9144,
        UnitsType.Miles => 1609.344, UnitsType.Microinches => 2.54e-8, UnitsType.Mils => .0000254,
        UnitsType.Angstroms => 1e-10, UnitsType.Nanometers => 1e-9, UnitsType.Microns => 1e-6,
        UnitsType.Decameters => 10, UnitsType.Hectometers => 100, UnitsType.Gigameters => 1e9,
        UnitsType.USSurveyFeet => 1200d/3937, UnitsType.USSurveyInches => 100d/3937,
        UnitsType.USSurveyYards => 3600d/3937, UnitsType.USSurveyMiles => 6336000d/3937, _ => null
    };
}
