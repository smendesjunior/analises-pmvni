using System.Globalization;
using System.Text;
using ACadSharp;
using ACadSharp.Entities;
using ACadSharp.Tables;
using ACadSharp.Types.Units;
using CSMath;
using CSMath.Extensions;

namespace Pmvni.App.Cad;

internal sealed partial class DocumentoCad
{
    readonly HashSet<ulong> criadas = new();
    readonly Dictionary<double, DimensionStyle> estilosCriados = new();

    internal static DocumentoCad Novo()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        var doc = new CadDocument();
        doc.Header.InsUnits = UnitsType.Meters;
        doc.Header.TextHeightDefault = .15;
        return new DocumentoCad(null, doc, []);
    }

    internal string Criar(string ferramenta, string layout, double[][] pontos, string? texto = null, double? altura = null)
    {
        lock (sincronismo)
        {
            if (pontos is null || pontos.Length is 0 or > 100000 || pontos.Any(p => p is not {Length: 2} || !p.All(double.IsFinite)))
                throw new ArgumentException("Indique pontos válidos no desenho.");
            if (altura.HasValue && (!double.IsFinite(altura.Value) || altura <= 0))
                throw new ArgumentException("A altura do texto deve ser maior que zero.");
            var espaco = layout == "Model" ? documento.ModelSpace :
                documento.Layouts.FirstOrDefault(l => l.IsPaperSpace && l.Name == layout)?.AssociatedBlock
                ?? throw new InvalidOperationException("O layout selecionado não existe.");
            var ps = pontos.Select(p => new XYZ(p[0],p[1],0)).ToArray();
            if (ps.Zip(ps.Skip(1)).Any(par => par.First.Equals(par.Second)))
                throw new ArgumentException("Dois pontos consecutivos coincidem. Escolha outra posição.");
            double h = altura ?? AlturaPadrao(espaco);
            var camada = CamadaParaCriar();
            Entity entidade;
            switch (ferramenta)
            {
                case "linha" when ps.Length == 2:
                    entidade = new Line(ps[0],ps[1]);
                    break;
                case "polilinha" when ps.Length >= 2:
                case "poligono" when ps.Length >= 3:
                    var pol = new LwPolyline {IsClosed = ferramenta == "poligono"};
                    if (pol.IsClosed && ps[0].Equals(ps[^1])) ps = ps[..^1];
                    if (pol.IsClosed && ps.Distinct().Take(3).Count() < 3)
                        throw new ArgumentException("Um polígono precisa de três vértices distintos.");
                    foreach (var ponto in ps) pol.Vertices.Add(new LwPolyline.Vertex(new XY(ponto.X,ponto.Y)));
                    entidade = pol;
                    break;
                case "texto" when ps.Length == 1:
                    if (string.IsNullOrWhiteSpace(texto) || texto.Length > 32767)
                        throw new ArgumentException("Informe um texto de até 32.767 caracteres.");
                    if (texto.Contains('\n') || texto.Contains('\r'))
                        entidade = new MText { Value = texto.ReplaceLineEndings("\\P"), InsertPoint = ps[0], Height = h, Style = documento.Header.CurrentTextStyle };
                    else
                        entidade = new TextEntity { Value = texto, InsertPoint = ps[0], Height = h, Style = documento.Header.CurrentTextStyle };
                    break;
                case "cotaAlinhada" or "cotaLinear" or "cotaHorizontal" or "cotaVertical" when ps.Length == 3:
                    entidade = NovaCota(ferramenta, ps, h);
                    break;
                default: throw new ArgumentException("A quantidade de pontos não corresponde à ferramenta.");
            }
            entidade.Layer = camada;
            espaco.Entities.Add(entidade);
            criadas.Add(entidade.Handle);
            AnotarCriacao(entidade);
            return entidade.Handle.ToString("X");
        }
    }

    Layer CamadaParaCriar()
    {
        bool Livre(Layer l) => l.IsOn && (l.Flags & (LayerFlags.Locked | LayerFlags.Frozen | LayerFlags.XrefDependent)) == 0;
        if (documento.Layers.TryGetValue(documento.Header.CurrentLayerName, out var atual) && Livre(atual)) return atual;
        string nome = "PMVNI-CAD";
        for (int i=2; documento.Layers.TryGetValue(nome, out var existente); i++)
        {
            if (Livre(existente)) return existente;
            nome = $"PMVNI-CAD-{i}";
        }
        var camada = new Layer(nome);
        documento.Layers.Add(camada);
        return camada;
    }

    double AlturaPadrao(BlockRecord espaco)
    {
        if (espaco.Layout?.IsPaperSpace == true)
            return espaco.Layout.PaperUnits == ACadSharp.Objects.PlotPaperUnits.Inches ? .1 : 2.5;
        double h = documento.Header.TextHeightDefault;
        return double.IsFinite(h) && h > 0 ? h : 1;
    }

    DimensionStyle EstiloDeCota(double h)
    {
        if (estilosCriados.TryGetValue(h, out var estilo)) return estilo;
        // Texto, folgas e setas no mesmo referencial da geometria; traz a precisão decimal do estilo em uso.
        string baseNome = "PMVNI-Cotas-" + h.ToString("R",CultureInfo.InvariantCulture);
        string nome = baseNome;
        for (int i=2; documento.DimensionStyles.TryGetValue(nome,out var existente); i++)
        {
            if (existente.TextHeight == h && existente.ScaleFactor == 1 && existente.LinearScaleFactor == 1
                && existente.ArrowSize == h*.7 && existente.DimensionLineGap == h*.3)
                return estilosCriados[h] = existente;
            nome = $"{baseNome}-{i}";
        }
        estilo = new DimensionStyle(nome)
        {
            TextHeight = h, ScaleFactor = 1, LinearScaleFactor = 1, ArrowSize = h*.7,
            ExtensionLineOffset = h*.2, ExtensionLineExtension = h*.35, DimensionLineGap = h*.3,
            DecimalPlaces = Math.Clamp(documento.Header.CurrentDimensionStyle.DecimalPlaces,(short)0,(short)8),
            DecimalSeparator = ',', Style = documento.Header.CurrentTextStyle
        };
        documento.DimensionStyles.Add(estilo);
        return estilosCriados[h] = estilo;
    }

    DimensionAligned NovaCota(string ferramenta, XYZ[] p, double h)
    {
        var a = p[0]; var b = p[1]; var alvo = p[2];
        double dx = b.X-a.X, dy = b.Y-a.Y;
        XYZ eixo;
        DimensionAligned cota;
        if (ferramenta == "cotaAlinhada")
        {
            eixo = (b-a).Normalize();
            cota = new DimensionAligned();
        }
        else
        {
            bool vertical = ferramenta switch
            {
                "cotaHorizontal" => false, "cotaVertical" => true,
                _ when dx == 0 => true, _ when dy == 0 => false,
                _ => Margem(alvo.X,a.X,b.X) > Margem(alvo.Y,a.Y,b.Y)
            };
            eixo = vertical ? XYZ.AxisY : XYZ.AxisX;
            cota = new DimensionLinear { Rotation = vertical ? Math.PI/2 : 0 };
        }
        // A definição DXF/DWG é o pé da segunda linha auxiliar na linha de cota, mesmo que o terceiro clique esteja longe dele.
        var normal = new XYZ(-eixo.Y,eixo.X,0);
        var p1 = a + normal * (alvo-a).Dot(normal);
        var p2 = b + normal * (alvo-b).Dot(normal);
        double medida = Math.Abs((b-a).Dot(eixo));
        if (!(medida > 0) || !double.IsFinite(medida) || !double.IsFinite(p1.X+p1.Y+p2.X+p2.Y))
            throw new ArgumentException("Os pontos não definem uma medida válida nesta direção.");
        cota.FirstPoint = a; cota.SecondPoint = b; cota.DefinitionPoint = p2;
        double angulo = Math.Atan2(eixo.Y,eixo.X);
        if (angulo > Math.PI/2 || angulo <= -Math.PI/2) angulo += Math.PI;
        cota.TextRotation = angulo;
        var estilo = EstiloDeCota(h);
        cota.Style = estilo;
        var cima = new XYZ(-Math.Sin(angulo),Math.Cos(angulo),0);
        cota.TextMiddlePoint = p1 + (p2-p1)*.5 + cima*(estilo.DimensionLineGap + h*.5);
        cota.IsTextUserDefinedLocation = true;
        // Cria a imagem gráfica anônima da DIMENSION junto com a entidade editável. Isso permite
        // que leitores que não regeneram cotas também exibam linhas auxiliares, setas e texto.
        var bloco = new BlockRecord("*D" + Guid.NewGuid().ToString("N")) {IsAnonymous = true};
        bloco.Entities.Add(new Line(p1,p2));
        Extensao(a,p1);
        Extensao(b,p2);
        var dir = (p2-p1).Normalize();
        Seta(p1,dir);
        Seta(p2,-dir);
        bloco.Entities.Add(new MText
        {
            Value = cota.GetMeasurementText(), InsertPoint = cota.TextMiddlePoint, Height = h,
            AlignmentPoint = new XYZ(Math.Cos(angulo),Math.Sin(angulo),0), AttachmentPoint = AttachmentPointType.MiddleCenter, Style = estilo.Style
        });
        cota.Block = bloco;
        return cota;

        void Extensao(XYZ baseLinha, XYZ ponta)
        {
            var v = ponta-baseLinha;
            if (v.GetLength() == 0) return;
            var d = v.Normalize();
            var folga = Math.Min(estilo.ExtensionLineOffset, v.GetLength()/2);
            bloco.Entities.Add(new Line(baseLinha + d*folga, ponta + d*estilo.ExtensionLineExtension));
        }
        void Seta(XYZ ponta, XYZ sentido)
        {
            double tamanho = Math.Min(estilo.ArrowSize,medida/4);
            var largura = new XYZ(-sentido.Y,sentido.X,0) * (tamanho*.16);
            var cauda = ponta + sentido*tamanho;
            bloco.Entities.Add(new Solid {FirstCorner = ponta, SecondCorner = cauda+largura, ThirdCorner = cauda-largura, FourthCorner = cauda-largura});
        }
    }

    static double Margem(double valor, double a, double b) => Math.Max(Math.Min(a,b)-valor,valor-Math.Max(a,b));

    void ConferirCriadas(CadDocument copia)
    {
        foreach (var handle in criadas)
        {
            var e = documento.GetCadObject<Entity>(handle);
            var lido = copia.GetCadObject(handle) as Entity;
            bool ok = lido?.Layer.Name == e.Layer.Name && (e, lido) switch
            {
                (Line or IPolyline, _) => MesmosPontos(e,lido),
                (TextEntity t, TextEntity r) => t.Value == r.Value && t.InsertPoint.Equals(r.InsertPoint) && t.Height == r.Height,
                (MText m, MText r) => m.Value == r.Value && m.InsertPoint.Equals(r.InsertPoint) && m.Height == r.Height,
                (DimensionAligned d, DimensionAligned r) => d.FirstPoint.Equals(r.FirstPoint) && d.SecondPoint.Equals(r.SecondPoint)
                    && d.DefinitionPoint.Equals(r.DefinitionPoint) && d.TextMiddlePoint.Equals(r.TextMiddlePoint)
                    && Math.Abs(d.Measurement-r.Measurement) <= 1e-10*Math.Max(1,d.Measurement)
                    && r.Block?.Entities.OfType<MText>().Any(t => !string.IsNullOrWhiteSpace(t.Value)) == true,
                _ => false
            };
            if (!ok) throw new InvalidDataException($"A entidade criada {handle:X} mudou ao reabrir a cópia.");
        }
    }
}
