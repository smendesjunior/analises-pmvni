using System.Globalization;
using ACadSharp;
using ACadSharp.Entities;
using ACadSharp.Objects;
using ACadSharp.Tables;
using CSMath;
using CSMath.Extensions;

namespace Pmvni.App.Cad;

/// <summary>O que uma edição devolve à janela: a frase para o usuário e os ids (do visor) que ficam selecionados.</summary>
internal sealed record ResultadoEdicaoCad(string Mensagem, string[] Ids);

/// <summary>Edição do desenho (aba Editar do CAD): desfazer e refazer, excluir, mover, copiar e girar.
/// <para>O histórico vive aqui, junto do documento: cada passo guarda as próprias entidades (não os handles, que mudam quando uma
/// entidade excluída volta) e os valores de antes e de depois. Depois de cada operação a janela reenvia o modelo, então a página
/// mostra sempre o que <see cref="SalvarCopia"/> grava.</para>
/// <para>Mover e girar são feitos por "campos": cada tipo de entidade declara os seus pontos, direções e ângulos
/// (<see cref="Campos"/>); transformar é reescrever esses campos e desfazer é devolver os valores anteriores, sem erro de
/// arredondamento. Um tipo sem campos declarados é recusado com explicação (<see cref="Impedimento"/>) em vez de arriscado. Toda
/// transformação é conferida na hora: a projeção 2D que o visor desenha tem de ser a anterior transformada
/// (<see cref="Confere"/>); se não for, os valores voltam e a entidade é recusada.</para></summary>
internal sealed partial class DocumentoCad
{
    const int LimiteHistorico = 100;
    const string Inclinada = "está em um plano inclinado ou espelhado";
    const string Insegura = "não pôde ser alterada com segurança";

    readonly List<PassoCad> passosDesfazer = new();
    readonly List<PassoCad> passosRefazer = new();
    /// <summary>Entidades alteradas por esta edição, por referência: <see cref="ConferirEdicoes"/> as confere ao gravar.</summary>
    readonly HashSet<Entity> tocadas = new(ReferenceEqualityComparer.Instance);

    // ---------- Histórico ----------

    volatile bool haDesfazer, haRefazer, noPontoGravado = true;
    /// <summary>Passo do desenho gravado, ou null se a gravação corresponde à base do histórico.
    /// <see cref="pontoGravadoPerdido"/> impede que a base seja considerada gravada após uma falha ou descarte.</summary>
    PassoCad? passoGravado;
    bool pontoGravadoPerdido;

    /// <summary>Se há passo a desfazer e a refazer. Sem trava: a faixa pergunta isto na linha da interface, que não pode esperar
    /// uma gravação ou uma leitura do modelo em andamento.</summary>
    internal (bool Desfazer, bool Refazer) Historico() => (haDesfazer, haRefazer);

    /// <summary>Se o desenho está igual ao que foi aberto ou gravado por último (2026-12-11: desfazer tudo apaga o aviso
    /// "Alterações não gravadas"). Sem trava, como <see cref="Historico"/>.</summary>
    internal bool NoPontoGravado => noPontoGravado;

    /// <summary>O estado atual passa a ser o gravado (depois de "Salvar cópia").</summary>
    internal void MarcarGravado()
    {
        lock (sincronismo)
        {
            passoGravado = passosDesfazer.Count > 0 ? passosDesfazer[^1] : null;
            pontoGravadoPerdido = false;
            ResumirHistorico();
        }
    }

    void ResumirHistorico()
    {
        haDesfazer = passosDesfazer.Count > 0;
        haRefazer = passosRefazer.Count > 0;
        noPontoGravado = !pontoGravadoPerdido && ReferenceEquals(passosDesfazer.Count > 0 ? passosDesfazer[^1] : null, passoGravado);
    }

    internal ResultadoEdicaoCad Desfazer() => Percorrer(passosDesfazer, passosRefazer, true);

    internal ResultadoEdicaoCad Refazer() => Percorrer(passosRefazer, passosDesfazer, false);

    ResultadoEdicaoCad Percorrer(List<PassoCad> origemDoPasso, List<PassoCad> destinoDoPasso, bool desfazendo)
    {
        lock (sincronismo)
        {
            if (origemDoPasso.Count == 0)
                throw new InvalidOperationException(desfazendo ? "Não há alteração para desfazer." : "Não há alteração para refazer.");
            var passo = origemDoPasso[^1];
            try
            {
                if (desfazendo) passo.Desfazer(this); else passo.Refazer(this);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                // Um passo pela metade não pode ser repetido nem invertido: o histórico recomeça do estado atual.
                passosDesfazer.Clear();
                passosRefazer.Clear();
                pontoGravadoPerdido = true;
                ResumirHistorico();
                throw new InvalidOperationException("Não foi possível " + (desfazendo ? "desfazer" : "refazer") + " a alteração (" + passo.Nome
                    + "). O histórico foi esvaziado; confira o desenho antes de gravar.", ex);
            }
            origemDoPasso.RemoveAt(origemDoPasso.Count - 1);
            destinoDoPasso.Add(passo);
            ResumirHistorico();
            return new((desfazendo ? "Desfeito: " : "Refeito: ") + passo.Nome + ".", passo.Presentes().SelectMany(IdsDe).ToArray());
        }
    }

    void RegistrarPasso(PassoCad passo)
    {
        passosDesfazer.Add(passo);
        if (passosDesfazer.Count > LimiteHistorico)
        {
            // Desfazer todos os passos restantes volta ao estado logo após o passo descartado.
            // A base anterior deixa de ser alcançável e a gravação nesse passo vira a nova base.
            if (passoGravado is null) pontoGravadoPerdido = true;
            else if (ReferenceEquals(passoGravado, passosDesfazer[0])) passoGravado = null;
            passosDesfazer.RemoveAt(0);
        }
        passosRefazer.Clear();
        ResumirHistorico();
    }

    abstract class PassoCad(string nome)
    {
        public string Nome => nome;
        public abstract void Desfazer(DocumentoCad d);
        public abstract void Refazer(DocumentoCad d);
        /// <summary>As entidades do passo que estão no desenho agora (as que a página seleciona depois de desfazer ou refazer).</summary>
        public abstract IEnumerable<Entity> Presentes();
    }

    /// <summary>Mover ou girar: os valores dos campos de cada entidade, antes e depois.</summary>
    sealed class PassoValores(string nome, List<(Entity Entidade, double[][] Antes, double[][] Depois)> itens) : PassoCad(nome)
    {
        public override void Desfazer(DocumentoCad d) { foreach (var i in itens) { GravarCampos(i.Entidade, i.Antes); d.tocadas.Add(i.Entidade); } }
        public override void Refazer(DocumentoCad d) { foreach (var i in itens) { GravarCampos(i.Entidade, i.Depois); d.tocadas.Add(i.Entidade); } }
        public override IEnumerable<Entity> Presentes() => itens.Select(i => i.Entidade);
    }

    /// <summary>Entidades que entram no desenho (desenhar, copiar) ou saem dele (excluir).</summary>
    sealed class PassoPresenca(string nome, List<Presenca> itens, bool entram) : PassoCad(nome)
    {
        bool presentes = entram;
        public override void Desfazer(DocumentoCad d) => Alternar(d);
        public override void Refazer(DocumentoCad d) => Alternar(d);
        void Alternar(DocumentoCad d)
        {
            if (presentes) d.Retirar(itens); else d.Devolver(itens);
            presentes = !presentes;
        }
        public override IEnumerable<Entity> Presentes() => presentes ? itens.Select(i => i.Entidade) : [];
    }

    /// <summary>Texto editado: o texto da entidade e, na cota, o do bloco gráfico.</summary>
    sealed class PassoTexto(Entity entidade, string?[] antes, string?[] depois) : PassoCad("Editar texto")
    {
        public override void Desfazer(DocumentoCad d) => d.RestaurarTexto(entidade, antes);
        public override void Refazer(DocumentoCad d) => d.RestaurarTexto(entidade, depois);
        public override IEnumerable<Entity> Presentes() => [entidade];
    }

    /// <summary>Uma entidade e o que a prende ao desenho: o bloco dono e, enquanto está fora, os grupos e os contornos de hachura
    /// de que fazia parte.</summary>
    sealed class Presenca(Entity entidade, BlockRecord dono)
    {
        public Entity Entidade => entidade;
        public BlockRecord Dono => dono;
        public List<Group> Grupos { get; } = new();
        public List<Hatch.BoundaryPath> Contornos { get; } = new();
    }

    /// <summary>Chamado por <see cref="Criar"/>: a entidade desenhada entra no histórico.</summary>
    void AnotarCriacao(Entity entidade)
    {
        if (entidade.Owner is BlockRecord dono) RegistrarPasso(new PassoPresenca("Desenhar", [new Presenca(entidade, dono)], true));
    }

    static Entity? AnotacaoDaCota(Dimension d)
    {
        var anotacoes = d.Block?.Entities.Where(item => item is MText or TextEntity).Take(2).ToArray();
        return anotacoes?.Length == 1 ? anotacoes[0] : null;
    }

    /// <summary>Chamado por <see cref="EditarTexto"/> antes de alterar: o texto atual da entidade (e o do gráfico da cota).</summary>
    static string?[] MemorizarTexto(Entity e) => e switch
    {
        Dimension d => [d.Text, AnotacaoDaCota(d) switch { MText m => m.Value, TextEntity t => t.Value, _ => null }],
        MText m => [m.Value],
        TextEntity t => [t.Value],
        _ => [],
    };

    /// <summary>Chamado por <see cref="EditarTexto"/> depois de alterar: a edição entra no histórico.</summary>
    void AnotarTexto(Entity e, string?[] antes)
    {
        tocadas.Add(e);
        RegistrarPasso(new PassoTexto(e, antes, MemorizarTexto(e)));
    }

    void RestaurarTexto(Entity e, string?[] valores)
    {
        if (valores.Length == 0) return;
        switch (e)
        {
            case Dimension d:
                d.Text = valores[0];
                if (valores.Length > 1 && valores[1] is { } exibido)
                {
                    if (AnotacaoDaCota(d) is MText mt) mt.Value = exibido;
                    else if (AnotacaoDaCota(d) is TextEntity te) te.Value = exibido;
                }
                break;
            case MText m: m.Value = valores[0]; break;
            case TextEntity t: t.Value = valores[0]; break;
            default: return;
        }
        // A conferência de textos de SalvarCopia espera o texto que ficou.
        if (e.Handle != 0) alteracoes[e.Handle] = valores[0] ?? "";
        tocadas.Add(e);
    }

    // ---------- Entrada e saída de entidades ----------

    void Retirar(List<Presenca> itens)
    {
        var conjunto = new HashSet<Entity>(itens.Select(i => i.Entidade), ReferenceEqualityComparer.Instance);
        var porEntidade = itens.ToDictionary(i => i.Entidade, i => i, (IEqualityComparer<Entity>)ReferenceEqualityComparer.Instance);
        foreach (var i in itens) { i.Grupos.Clear(); i.Contornos.Clear(); }
        // Um grupo ou uma hachura associativa não podem ficar apontando para a entidade que saiu.
        foreach (var grupo in documento.Groups.ToArray())
            foreach (var membro in grupo.Entities.Where(conjunto.Contains).ToArray())
            {
                grupo.Remove(membro);
                porEntidade[membro].Grupos.Add(grupo);
            }
        foreach (var bloco in documento.BlockRecords)
            foreach (var hachura in bloco.Entities.OfType<Hatch>())
                foreach (var contorno in hachura.Paths)
                {
                    if (contorno.Entities is not { Count: > 0 } lista) continue;
                    foreach (var membro in lista.Where(conjunto.Contains).ToArray())
                    {
                        lista.Remove(membro);
                        porEntidade[membro].Contornos.Add(contorno);
                    }
                }
        foreach (var i in itens)
        {
            ulong handle = i.Entidade.Handle;
            // As conferências antigas de SalvarCopia procuram pelo handle: a entidade que saiu não pode ficar nelas.
            criadas.Remove(handle);
            deslocadas.Remove(handle);
            alteracoes.Remove(handle);
            i.Dono.Entities.Remove(i.Entidade);
        }
    }

    void Devolver(List<Presenca> itens)
    {
        foreach (var i in itens)
        {
            // A entidade volta com outro handle; daqui em diante é conferida por referência (ConferirEdicoes).
            i.Dono.Entities.Add(i.Entidade);
            foreach (var grupo in i.Grupos) grupo.Add(i.Entidade);
            foreach (var contorno in i.Contornos) contorno.Entities.Add(i.Entidade);
            i.Grupos.Clear();
            i.Contornos.Clear();
            tocadas.Add(i.Entidade);
        }
    }

    // ---------- Do id do visor à entidade ----------

    /// <summary>A entidade do espaço de modelo ou de um layout a que o id pertence: ela mesma, ou a inserção de bloco de que o
    /// id é filho ou atributo (um bloco é alterado inteiro).</summary>
    Entity? Topo(string? id)
    {
        if (string.IsNullOrEmpty(id)) return null;
        int fim = 0;
        while (fim < id.Length && Uri.IsHexDigit(id[fim])) fim++;
        if (fim is 0 or > 16 || !ulong.TryParse(id.AsSpan(0, fim), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var handle) || handle == 0)
            return null;
        if (documento.GetCadObject(handle) is not Entity e) return null;
        if (e.Owner is Insert insercao) e = insercao;
        return e.Owner is BlockRecord dono && (dono == documento.ModelSpace || dono.Layout?.IsPaperSpace == true) ? e : null;
    }

    List<Entity> Resolver(IEnumerable<string> ids)
    {
        var vistas = new HashSet<Entity>(ReferenceEqualityComparer.Instance);
        var lista = new List<Entity>();
        foreach (var id in ids ?? [])
            if (Topo(id) is { } e && vistas.Add(e)) lista.Add(e);
        if (lista.Count == 0) throw new InvalidOperationException("Selecione ao menos uma entidade do desenho.");
        return lista;
    }

    /// <summary>Os ids do visor para a entidade: o dela e, no bloco, os dos atributos (os filhos do bloco começam pelo id dele).</summary>
    static IEnumerable<string> IdsDe(Entity e)
    {
        if (e.Handle == 0) yield break;
        yield return e.Handle.ToString("X");
        if (e is Insert insercao)
            foreach (var atributo in insercao.Attributes) yield return atributo.Handle.ToString("X");
    }

    /// <summary>Chamado no fim de <see cref="Modelo"/>: diz à página o que pode ser movido (e copiado), girado e excluído. As peças
    /// de um bloco seguem a inserção a que pertencem.</summary>
    void MarcarEdicao(List<FeicaoCad> entidades, CancellationToken cancelamento)
    {
        var cache = new Dictionary<Entity, (bool Mover, bool Girar, bool Excluir)>(ReferenceEqualityComparer.Instance);
        foreach (var f in entidades)
        {
            cancelamento.ThrowIfCancellationRequested();
            if (Topo(f.id) is not { } e) { f.movel = false; continue; }
            if (!cache.TryGetValue(e, out var pode))
                cache[e] = pode = (MotivoTransformar(e, false) == null, MotivoTransformar(e, true) == null, MotivoExcluir(e) == null);
            (f.movel, f.giravel, f.excluivel) = pode;
            // Peça ou atributo de bloco: a página seleciona e mostra o bloco inteiro ao editar.
            if (e is Insert) f.bloco = e.Handle.ToString("X");
        }
    }

    // ---------- O que pode ser alterado ----------

    static bool EhZ(XYZ normal) => Math.Abs(normal.X) < 1e-9 && Math.Abs(normal.Y) < 1e-9 && normal.Z > 0;

    static bool Travada(Entity e) => e.Layer?.Flags.HasFlag(LayerFlags.Locked) == true;

    static string? MotivoTransformar(Entity e, bool girar) => Travada(e) ? "está em camada travada" : Impedimento(e, girar);

    static string? MotivoExcluir(Entity e) => Travada(e) ? "está em camada travada" : e is Viewport ? "é uma janela de layout" : null;

    /// <summary>Por que a entidade não pode ser movida (ou girada); nulo se pode. Os tipos aceitos são os de <see cref="Campos"/>.</summary>
    static string? Impedimento(Entity e, bool girar)
    {
        switch (e)
        {
            case Line or Point or Face3D or Polyline3D: return null;
            case Circle c: return EhZ(c.Normal) ? null : Inclinada;
            case Ellipse el: return EhZ(el.Normal) ? null : Inclinada;
            // A polilinha 2D inclinada só translada (os vértices ficam no plano dela).
            case IPolyline pol: return !girar || EhZ(pol.Normal) ? null : Inclinada;
            case TextEntity t: return !EhZ(t.Normal) ? Inclinada : t is AttributeBase { MText: { } multilinha } ? Impedimento(multilinha, girar) : null;
            case MText m: return EhZ(m.Normal) ? null : Inclinada;
            case Solid s: return EhZ(s.Normal) ? null : Inclinada;
            case Spline sp: return !girar || EhZ(sp.Normal) ? null : Inclinada;
            case Leader guia: return !girar || EhZ(guia.Normal) ? null : Inclinada;
            case Hatch h:
                if (!EhZ(h.Normal)) return Inclinada;
                return h.Paths.SelectMany(p => p.Edges).All(aresta => aresta is Hatch.BoundaryPath.Line or Hatch.BoundaryPath.Arc
                    or Hatch.BoundaryPath.Ellipse or Hatch.BoundaryPath.Spline or Hatch.BoundaryPath.Polyline)
                    ? null : "tem um contorno que este editor não altera";
            case Dimension d:
                if (d is not (DimensionAligned or DimensionRadius or DimensionDiameter or DimensionAngular3Pt or DimensionAngular2Line))
                    return "é uma cota de um tipo que este editor não altera (ordenada ou de comprimento de arco)";
                if (!EhZ(d.Normal)) return Inclinada;
                if (d.InsertionPoint.X != 0 || d.InsertionPoint.Y != 0) return "tem o gráfico da cota deslocado";
                return d.Block?.Entities.Any(f => f is Insert or Dimension or Viewport || Impedimento(f, girar) != null) == true
                    ? "tem um gráfico de cota que este editor não altera" : null;
            case Insert i:
                if (!EhZ(i.Normal)) return Inclinada;
                if (i.SpatialFilter != null) return "é um bloco recortado";
                return i.Attributes.Select(a => Impedimento(a, girar)).FirstOrDefault(m => m != null);
            case Viewport: return "é uma janela de layout";
            default: return "é de um tipo que este editor não altera";
        }
    }

    // ---------- Campos de cada tipo ----------

    enum TipoCampo { Ponto, Vetor, Angulo, AnguloHorario, Arco, ArcoHorario, Elevacao, AnguloLegivel }

    sealed record Campo(TipoCampo Tipo, Func<double[]> Ler, Action<double[]> Gravar);

    /// <summary>Translação (dx, dy) ou giro de <c>Angulo</c> radianos em torno de (Cx, Cy). Dz só existe na translação de uma
    /// polilinha inclinada (<see cref="NoPlano"/>).</summary>
    readonly record struct Tr(double Cos, double Sin, double Cx, double Cy, double Dx, double Dy, double Dz, double Angulo)
    {
        public static Tr Translacao(double dx, double dy) => new(1, 0, 0, 0, dx, dy, 0, 0);

        public static Tr Giro(double cx, double cy, double graus)
        {
            double g = Math.IEEERemainder(graus, 360);
            // Em múltiplos de 90° o seno e o cosseno são exatos: uma linha horizontal girada continua exatamente vertical.
            var (c, s) = g switch
            {
                90 => (0d, 1d), -90 => (0d, -1d), 180 or -180 => (-1d, 0d),
                _ => (Math.Cos(g * Math.PI / 180), Math.Sin(g * Math.PI / 180)),
            };
            return new(c, s, cx, cy, 0, 0, 0, g * Math.PI / 180);
        }

        public bool Gira => Angulo != 0;
        public (double X, double Y) Ponto(double x, double y) =>
            Gira ? (Cx + Cos * (x - Cx) - Sin * (y - Cy), Cy + Sin * (x - Cx) + Cos * (y - Cy)) : (x + Dx, y + Dy);
        public (double X, double Y) Vetor(double x, double y) => Gira ? (Cos * x - Sin * y, Sin * x + Cos * y) : (x, y);
    }

    static Campo P3(Func<XYZ> ler, Action<XYZ> gravar, TipoCampo tipo = TipoCampo.Ponto) =>
        new(tipo, () => { var p = ler(); return [p.X, p.Y, p.Z]; }, v => gravar(new XYZ(v[0], v[1], v[2])));

    static Campo P2(Func<XY> ler, Action<XY> gravar, TipoCampo tipo = TipoCampo.Ponto) =>
        new(tipo, () => { var p = ler(); return [p.X, p.Y]; }, v => gravar(new XY(v[0], v[1])));

    static Campo A(Func<double> ler, Action<double> gravar, TipoCampo tipo = TipoCampo.Angulo) =>
        new(tipo, () => [ler()], v => gravar(v[0]));

    static Campo Vertice(IVertex v) => new(TipoCampo.Ponto,
        () => v.Location is XYZ p ? [p.X, p.Y, p.Z] : [((XY)v.Location).X, ((XY)v.Location).Y],
        valores => v.Location = valores.Length == 3 ? new XYZ(valores[0], valores[1], valores[2]) : new XY(valores[0], valores[1]));

    static void PontosDaLista(List<XYZ> lista, List<Campo> campos)
    {
        for (int i = 0; i < lista.Count; i++) { int n = i; campos.Add(P3(() => lista[n], v => lista[n] = v)); }
    }

    /// <summary>Os campos que mudam com a entidade, sempre na mesma ordem para a mesma entidade (o histórico guarda só os valores).</summary>
    static List<Campo> Campos(Entity e)
    {
        var campos = new List<Campo>();
        Campos(e, campos);
        return campos;
    }

    static void Campos(Entity e, List<Campo> c)
    {
        switch (e)
        {
            case Line l:
                c.Add(P3(() => l.StartPoint, v => l.StartPoint = v));
                c.Add(P3(() => l.EndPoint, v => l.EndPoint = v));
                break;
            case Point p:
                c.Add(P3(() => p.Location, v => p.Location = v));
                break;
            case Arc a:
                c.Add(P3(() => a.Center, v => a.Center = v));
                c.Add(new(TipoCampo.Arco, () => [a.StartAngle, a.EndAngle], v => { a.StartAngle = v[0]; a.EndAngle = v[1]; }));
                break;
            case Circle ci:
                c.Add(P3(() => ci.Center, v => ci.Center = v));
                break;
            case Ellipse el:
                c.Add(P3(() => el.Center, v => el.Center = v));
                c.Add(P3(() => el.MajorAxisEndPoint, v => el.MajorAxisEndPoint = v, TipoCampo.Vetor));
                break;
            case IPolyline pol:
                foreach (var v in pol.Vertices) c.Add(Vertice(v));
                if (pol is not Polyline3D) c.Add(A(() => pol.Elevation, v => pol.Elevation = v, TipoCampo.Elevacao));
                break;
            case TextEntity t:
                c.Add(P3(() => t.InsertPoint, v => t.InsertPoint = v));
                c.Add(P3(() => t.AlignmentPoint, v => t.AlignmentPoint = v));
                c.Add(A(() => t.Rotation, v => t.Rotation = v));
                if (t is AttributeBase { MText: { } multilinha }) Campos(multilinha, c);
                break;
            case MText m:
                c.Add(P3(() => m.InsertPoint, v => m.InsertPoint = v));
                // A direção do texto: o giro do MText vem dela.
                c.Add(P3(() => m.AlignmentPoint, v => m.AlignmentPoint = v, TipoCampo.Vetor));
                break;
            case Solid s:
                c.Add(P3(() => s.FirstCorner, v => s.FirstCorner = v));
                c.Add(P3(() => s.SecondCorner, v => s.SecondCorner = v));
                c.Add(P3(() => s.ThirdCorner, v => s.ThirdCorner = v));
                c.Add(P3(() => s.FourthCorner, v => s.FourthCorner = v));
                break;
            case Face3D f:
                c.Add(P3(() => f.FirstCorner, v => f.FirstCorner = v));
                c.Add(P3(() => f.SecondCorner, v => f.SecondCorner = v));
                c.Add(P3(() => f.ThirdCorner, v => f.ThirdCorner = v));
                c.Add(P3(() => f.FourthCorner, v => f.FourthCorner = v));
                break;
            case Spline sp:
                PontosDaLista(sp.ControlPoints, c);
                PontosDaLista(sp.FitPoints, c);
                c.Add(P3(() => sp.StartTangent, v => sp.StartTangent = v, TipoCampo.Vetor));
                c.Add(P3(() => sp.EndTangent, v => sp.EndTangent = v, TipoCampo.Vetor));
                break;
            case Leader guia:
                PontosDaLista(guia.Vertices, c);
                c.Add(P3(() => guia.HorizontalDirection, v => guia.HorizontalDirection = v, TipoCampo.Vetor));
                c.Add(P3(() => guia.BlockOffset, v => guia.BlockOffset = v, TipoCampo.Vetor));
                c.Add(P3(() => guia.AnnotationOffset, v => guia.AnnotationOffset = v, TipoCampo.Vetor));
                break;
            case Hatch h:
                CamposDaHachura(h, c);
                break;
            case Dimension d:
                c.Add(P3(() => d.DefinitionPoint, v => d.DefinitionPoint = v));
                c.Add(P3(() => d.TextMiddlePoint, v => d.TextMiddlePoint = v));
                // Nas cotas do app o giro do texto é absoluto (CriacaoCad.NovaCota); nas demais é relativo à linha de cota e não muda.
                if (d.Style?.Name?.StartsWith("PMVNI-Cotas-", StringComparison.Ordinal) == true)
                    c.Add(A(() => d.TextRotation, v => d.TextRotation = v, TipoCampo.AnguloLegivel));
                switch (d)
                {
                    case DimensionAligned al:
                        c.Add(P3(() => al.FirstPoint, v => al.FirstPoint = v));
                        c.Add(P3(() => al.SecondPoint, v => al.SecondPoint = v));
                        if (al is DimensionLinear li) c.Add(A(() => li.Rotation, v => li.Rotation = v));
                        break;
                    case DimensionRadius r: c.Add(P3(() => r.AngleVertex, v => r.AngleVertex = v)); break;
                    case DimensionDiameter di: c.Add(P3(() => di.AngleVertex, v => di.AngleVertex = v)); break;
                    case DimensionAngular3Pt a3:
                        c.Add(P3(() => a3.FirstPoint, v => a3.FirstPoint = v));
                        c.Add(P3(() => a3.SecondPoint, v => a3.SecondPoint = v));
                        c.Add(P3(() => a3.AngleVertex, v => a3.AngleVertex = v));
                        break;
                    case DimensionAngular2Line a2:
                        c.Add(P3(() => a2.FirstPoint, v => a2.FirstPoint = v));
                        c.Add(P3(() => a2.SecondPoint, v => a2.SecondPoint = v));
                        c.Add(P3(() => a2.AngleVertex, v => a2.AngleVertex = v));
                        c.Add(P3(() => a2.DimensionArc, v => a2.DimensionArc = v));
                        break;
                    default: throw new InvalidOperationException("Cota sem campos declarados.");
                }
                // O bloco anônimo é o desenho da cota (linhas, setas e texto): acompanha a cota como corpo rígido.
                if (d.Block is { } grafico)
                    foreach (var peca in grafico.Entities) Campos(peca, c);
                break;
            case Insert i:
                c.Add(P3(() => i.InsertPoint, v => i.InsertPoint = v));
                c.Add(A(() => i.Rotation, v => i.Rotation = v));
                foreach (var atributo in i.Attributes) Campos(atributo, c);
                break;
            default: throw new InvalidOperationException("Entidade sem campos declarados.");
        }
    }

    static void CamposDaHachura(Hatch h, List<Campo> c)
    {
        foreach (var contorno in h.Paths)
            foreach (var aresta in contorno.Edges)
                switch (aresta)
                {
                    case Hatch.BoundaryPath.Line l:
                        c.Add(P2(() => l.Start, v => l.Start = v));
                        c.Add(P2(() => l.End, v => l.End = v));
                        break;
                    case Hatch.BoundaryPath.Arc a:
                        c.Add(P2(() => a.Center, v => a.Center = v));
                        c.Add(new(a.CounterClockWise ? TipoCampo.Arco : TipoCampo.ArcoHorario,
                            () => [a.StartAngle, a.EndAngle], v => { a.StartAngle = v[0]; a.EndAngle = v[1]; }));
                        break;
                    case Hatch.BoundaryPath.Ellipse el:
                        c.Add(P2(() => el.Center, v => el.Center = v));
                        c.Add(P2(() => el.MajorAxisEndPoint, v => el.MajorAxisEndPoint = v, TipoCampo.Vetor));
                        break;
                    case Hatch.BoundaryPath.Spline sp:
                        // Z do ponto de controle é o peso, não uma coordenada.
                        PontosDaLista(sp.ControlPoints, c);
                        for (int i = 0; i < sp.FitPoints.Count; i++) { int n = i; c.Add(P2(() => sp.FitPoints[n], v => sp.FitPoints[n] = v)); }
                        c.Add(P2(() => sp.StartTangent, v => sp.StartTangent = v, TipoCampo.Vetor));
                        c.Add(P2(() => sp.EndTangent, v => sp.EndTangent = v, TipoCampo.Vetor));
                        break;
                    case Hatch.BoundaryPath.Polyline pol:
                        // Z do vértice é a curvatura (bulge).
                        PontosDaLista(pol.Vertices, c);
                        break;
                    default: throw new InvalidOperationException("Contorno de hachura sem campos declarados.");
                }
        for (int i = 0; i < h.SeedPoints.Count; i++) { int n = i; c.Add(P2(() => h.SeedPoints[n], v => h.SeedPoints[n] = v)); }
        if (h.Pattern?.Lines is { Count: > 0 } linhas)
        {
            // O desenho do padrão acompanha a hachura: origem, direção e passo de cada família de linhas. O ângulo do padrão vem
            // antes delas: a biblioteca refaz as linhas quando ele muda, e os valores gravados em seguida são os que ficam.
            c.Add(A(() => h.PatternAngle, v => h.PatternAngle = v));
            foreach (var linha in linhas)
            {
                c.Add(P2(() => linha.BasePoint, v => linha.BasePoint = v));
                c.Add(P2(() => linha.Offset, v => linha.Offset = v, TipoCampo.Vetor));
                c.Add(A(() => linha.Angle, v => linha.Angle = v));
            }
        }
        if (h.GradientColor is { Enabled: true } gradiente) c.Add(A(() => gradiente.Angle, v => gradiente.Angle = v));
    }

    static double[][] Capturar(Entity e) => Campos(e).Select(c => c.Ler()).ToArray();

    static void GravarCampos(Entity e, double[][] valores)
    {
        var campos = Campos(e);
        if (campos.Count != valores.Length) throw new InvalidOperationException("A estrutura da entidade mudou desde a alteração.");
        for (int i = 0; i < campos.Count; i++) campos[i].Gravar(valores[i]);
    }

    static double Volta(double angulo) => angulo - 2 * Math.PI * Math.Floor(angulo / (2 * Math.PI));

    static double[] Calcular(TipoCampo tipo, double[] v, Tr t)
    {
        var r = (double[])v.Clone();
        switch (tipo)
        {
            case TipoCampo.Ponto: (r[0], r[1]) = t.Ponto(v[0], v[1]); break;
            case TipoCampo.Vetor: (r[0], r[1]) = t.Vetor(v[0], v[1]); break;
            case TipoCampo.Elevacao: r[0] = v[0] + t.Dz; break;
            case TipoCampo.Angulo when t.Gira: r[0] = Volta(v[0] + t.Angulo); break;
            case TipoCampo.AnguloHorario when t.Gira: r[0] = Volta(v[0] - t.Angulo); break;
            case TipoCampo.Arco or TipoCampo.ArcoHorario when t.Gira:
                double giro = tipo == TipoCampo.Arco ? t.Angulo : -t.Angulo, varredura = v[1] - v[0];
                r[0] = Volta(v[0] + giro);
                // Volta inteira (0 a 2π): os dois ângulos não podem se igualar depois do giro.
                r[1] = Math.Abs(varredura) >= 2 * Math.PI - 1e-12 ? r[0] + varredura : Volta(v[1] + giro);
                break;
            case TipoCampo.AnguloLegivel when t.Gira:
                // Como em CriacaoCad.NovaCota: o texto da cota nunca fica de cabeça para baixo.
                double a = Math.IEEERemainder(v[0] + t.Angulo, 2 * Math.PI);
                r[0] = a > Math.PI / 2 ? a - Math.PI : a <= -Math.PI / 2 ? a + Math.PI : a;
                break;
        }
        return r;
    }

    /// <summary>A translação no referencial da polilinha 2D inclinada (vértices e elevação ficam no plano dela).</summary>
    static Tr NoPlano(Entity e, Tr t)
    {
        if (e is not IPolyline pol || e is Polyline3D || EhZ(pol.Normal)) return t;
        if (t.Gira) throw new InvalidOperationException("Polilinha inclinada não gira.");
        var plano = new Transform(Matrix4.GetArbitraryAxis(pol.Normal));
        var d = new XYZ(t.Dx, t.Dy, 0);
        return t with { Dx = d.Dot(plano.ApplyTransform(XYZ.AxisX)), Dy = d.Dot(plano.ApplyTransform(XYZ.AxisY)), Dz = d.Dot(pol.Normal) };
    }

    static void Aplicar(Entity e, Tr tr)
    {
        var t = NoPlano(e, tr);
        // Lê tudo antes de gravar: gravar um campo pode mexer em outro (o ângulo do padrão da hachura refaz as linhas dele).
        var campos = Campos(e);
        var novos = campos.Select(campo => Calcular(campo.Tipo, campo.Ler(), t)).ToArray();
        for (int i = 0; i < campos.Count; i++) campos[i].Gravar(novos[i]);
        if (!tr.Gira || e is not Dimension { Block: { } grafico }) return;
        // O texto centrado do gráfico da cota vira junto com o giro do texto: legível, sem sair do lugar.
        foreach (var texto in grafico.Entities.OfType<MText>().Where(m => m.AttachmentPoint == AttachmentPointType.MiddleCenter))
        {
            double a = Math.Atan2(texto.AlignmentPoint.Y, texto.AlignmentPoint.X);
            if (a > Math.PI / 2 || a <= -Math.PI / 2) texto.AlignmentPoint = -texto.AlignmentPoint;
        }
    }

    // ---------- Conferência pela projeção do visor ----------

    /// <summary>O que o visor desenha da entidade (a mesma extração de <see cref="Modelo"/>); no bloco, a posição, os eixos e os
    /// atributos. Nulo se o visor não a desenha.</summary>
    static FeicaoCad? Projetar(Entity e)
    {
        var f = new FeicaoCad { id = "", layout = "", camada = "" };
        try
        {
            if (e is Insert i)
            {
                var t = i.GetTransform();
                f.tipo = "bloco";
                f.pontos = new[] { XYZ.Zero, XYZ.AxisX, XYZ.AxisY }.Select(p => t.ApplyTransform(p))
                    .Concat(i.Attributes.Select(a => a.InsertPoint)).Select(p => new[] { p.X, p.Y }).ToArray();
                return f.pontos.All(p => p.All(double.IsFinite)) ? f : null;
            }
            return GeometriaCad.Extrair(e, f, p => p, null, null) ? f : null;
        }
        catch (Exception ex) when (ex is ArgumentException or KeyNotFoundException or FormatException or ArithmeticException
            or InvalidOperationException or NotImplementedException or NotSupportedException or NullReferenceException)
        {
            return null;
        }
    }

    /// <summary>Se <paramref name="depois"/> é <paramref name="antes"/> transformada por <paramref name="t"/> (nulo: a mesma).</summary>
    static bool Confere(FeicaoCad? antes, FeicaoCad? depois, Tr? t)
    {
        if (antes == null || depois == null) return false;
        // Texto de cota vazio reabre como "" (nulo e vazio são o mesmo texto).
        if (antes.tipo != depois.tipo || antes.fechada != depois.fechada || (antes.texto ?? "") != (depois.texto ?? "") || antes.tipoCota != depois.tipoCota)
            return false;
        var tr = t ?? Tr.Translacao(0, 0);
        double escala = 1;
        foreach (var p in antes.pontos.Concat(depois.pontos)) escala = Math.Max(escala, Math.Max(Math.Abs(p[0]), Math.Abs(p[1])));
        double minX = antes.pontos.Min(p => p[0]), maxX = antes.pontos.Max(p => p[0]), minY = antes.pontos.Min(p => p[1]), maxY = antes.pontos.Max(p => p[1]);
        double tolerancia = 1e-11 * escala + 1e-9 * Math.Max(maxX - minX, maxY - minY);

        bool Perto(double[] a, double[] b)
        {
            var (x, y) = tr.Ponto(a[0], a[1]);
            return Math.Abs(x - b[0]) <= tolerancia && Math.Abs(y - b[1]) <= tolerancia;
        }
        bool Lista(double[][]? a, double[][]? b)
        {
            if (a == null || b == null) return a == null && b == null;
            if (a.Length != b.Length) return false;
            for (int i = 0; i < a.Length; i++) if (!Perto(a[i], b[i])) return false;
            return true;
        }
        static bool Numero(double? a, double? b) =>
            a.HasValue == b.HasValue && (!a.HasValue || Math.Abs(a.Value - b!.Value) <= 1e-9 * Math.Max(1, Math.Abs(a.Value)));

        // O círculo é amostrado sempre a partir de 0°: girado, compara-se o centro (a média das amostras).
        if (antes.tipo == "circulo" && tr.Gira)
        {
            if (antes.pontos.Length != depois.pontos.Length) return false;
            double[] ca = [antes.pontos.Average(p => p[0]), antes.pontos.Average(p => p[1])];
            double[] cd = [depois.pontos.Average(p => p[0]), depois.pontos.Average(p => p[1])];
            if (!Perto(ca, cd)) return false;
        }
        else if (!Lista(antes.pontos, depois.pontos)) return false;
        if ((antes.aneis == null) != (depois.aneis == null) || antes.aneis?.Length != depois.aneis?.Length) return false;
        for (int i = 0; i < (antes.aneis?.Length ?? 0); i++)
            if (!Lista(antes.aneis![i], depois.aneis![i])) return false;
        if (!Lista(antes.pontosCota, depois.pontosCota)) return false;
        if (!Lista(antes.posicaoTexto == null ? null : [antes.posicaoTexto], depois.posicaoTexto == null ? null : [depois.posicaoTexto])) return false;
        if (!Numero(antes.alturaTexto, depois.alturaTexto) || !Numero(antes.medida, depois.medida) || !Numero(antes.area, depois.area)) return false;
        // O giro do texto da cota segue a regra de legibilidade; o do texto comum gira junto.
        if (antes.tipo == "texto")
        {
            if (antes.rotacao.HasValue != depois.rotacao.HasValue) return false;
            if (antes.rotacao.HasValue &&
                Math.Abs(Math.IEEERemainder(depois.rotacao!.Value - antes.rotacao.Value - tr.Angulo, 2 * Math.PI)) > 1e-9) return false;
        }
        return true;
    }

    /// <summary>Transforma e confere; se algo não bate, devolve os valores anteriores e diz por que a entidade ficou de fora.</summary>
    static string? TentarTransformar(Entity e, Tr tr, double[][] antes)
    {
        try
        {
            var projecaoAntes = Projetar(e);
            Aplicar(e, tr);
            if (Capturar(e).All(v => v.All(double.IsFinite)) && Confere(projecaoAntes, Projetar(e), tr)) return null;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException) { }
        GravarCampos(e, antes);
        return Insegura;
    }

    static string Frase(int n, string uma, string varias, int recusadas, string? motivo) =>
        (n == 1 ? uma : $"{n} {varias}") + (recusadas == 0 ? "" : recusadas == 1 ? $" Uma entidade ficou como estava: {motivo}."
            : $" {recusadas} entidades ficaram como estavam; a primeira {motivo}.");

    static InvalidOperationException Recusa(int total, string? motivo) => new(total == 1
        ? $"A entidade selecionada {motivo}."
        : $"Nenhuma das {total} entidades selecionadas pôde ser alterada; a primeira {motivo}.");

    // ---------- Operações ----------

    /// <summary>Desloca as entidades (dx, dy) nas unidades do desenho.</summary>
    internal ResultadoEdicaoCad Transladar(IEnumerable<string> ids, double dx, double dy)
    {
        if (!double.IsFinite(dx) || !double.IsFinite(dy)) throw new ArgumentException("Informe deslocamentos numéricos finitos.");
        if (dx == 0 && dy == 0) throw new ArgumentException("Informe um deslocamento diferente de zero.");
        return Transformar(ids, Tr.Translacao(dx, dy), false, "Mover", "Entidade movida.", "entidades movidas.");
    }

    /// <summary>Gira as entidades em torno de (cx, cy); ângulo em graus, positivo no sentido anti-horário.</summary>
    internal ResultadoEdicaoCad Girar(IEnumerable<string> ids, double cx, double cy, double graus)
    {
        if (!double.IsFinite(cx) || !double.IsFinite(cy) || !double.IsFinite(graus)) throw new ArgumentException("Informe um centro e um ângulo válidos.");
        if (Math.IEEERemainder(graus, 360) == 0) throw new ArgumentException("Informe um ângulo diferente de zero e de voltas inteiras.");
        return Transformar(ids, Tr.Giro(cx, cy, graus), true, "Girar", "Entidade girada.", "entidades giradas.");
    }

    ResultadoEdicaoCad Transformar(IEnumerable<string> ids, Tr tr, bool girar, string nome, string uma, string varias)
    {
        lock (sincronismo)
        {
            var todas = Resolver(ids);
            var feitas = new List<(Entity, double[][], double[][])>();
            string? motivo = null;
            int recusadas = 0;
            foreach (var e in todas)
            {
                string? m = MotivoTransformar(e, girar);
                if (m == null)
                {
                    var antes = Capturar(e);
                    m = TentarTransformar(e, tr, antes);
                    if (m == null) feitas.Add((e, antes, Capturar(e)));
                }
                if (m != null) { recusadas++; motivo ??= m; }
            }
            if (feitas.Count == 0) throw Recusa(todas.Count, motivo);
            foreach (var (e, _, _) in feitas) tocadas.Add(e);
            RegistrarPasso(new PassoValores(nome, feitas));
            return new(Frase(feitas.Count, uma, varias, recusadas, motivo), feitas.SelectMany(f => IdsDe(f.Item1)).ToArray());
        }
    }

    /// <summary>Usado por <see cref="Mover"/>: o deslocamento de uma entidade passa pelo histórico. Falso se esta edição não
    /// alcança a entidade (o chamador segue com a recusa de sempre).</summary>
    bool MoverComHistorico(string id, double dx, double dy)
    {
        if (!double.IsFinite(dx) || !double.IsFinite(dy) || (dx == 0 && dy == 0)) return false;
        if (Topo(id) is not { } e || MotivoTransformar(e, false) != null) return false;
        Transladar([id], dx, dy);
        return true;
    }

    /// <summary>Uma cópia independente: nada nela pode continuar apontando para as listas ou para o gráfico da original.</summary>
    static Entity Clonar(Entity original)
    {
        var copia = (Entity)original.Clone();
        switch (copia)
        {
            case Leader guia:
                guia.Vertices = new List<XYZ>(guia.Vertices);
                break;
            case Hatch h:
                h.SeedPoints = new List<XY>(h.SeedPoints);
                // A cópia não fica associada aos contornos da original.
                foreach (var contorno in h.Paths) contorno.Entities = new List<Entity>();
                h.IsAssociative = false;
                break;
            case Dimension d when ((Dimension)original).Block is { } grafico:
                var bloco = new BlockRecord("*D" + Guid.NewGuid().ToString("N")) { IsAnonymous = true };
                foreach (var peca in grafico.Entities) bloco.Entities.Add((Entity)peca.Clone());
                d.Block = bloco;
                break;
        }
        return copia;
    }

    /// <summary>Copia as entidades para (dx, dy) adiante, na mesma camada e no mesmo espaço; as cópias ficam selecionadas.</summary>
    internal ResultadoEdicaoCad Copiar(IEnumerable<string> ids, double dx, double dy)
    {
        if (!double.IsFinite(dx) || !double.IsFinite(dy)) throw new ArgumentException("Informe deslocamentos numéricos finitos.");
        if (dx == 0 && dy == 0) throw new ArgumentException("Informe um deslocamento diferente de zero: a cópia ficaria sobre a original.");
        lock (sincronismo)
        {
            var tr = Tr.Translacao(dx, dy);
            var todas = Resolver(ids);
            var copias = new List<Presenca>();
            string? motivo = null;
            int recusadas = 0;
            foreach (var e in todas)
            {
                string? m = MotivoTransformar(e, false);
                if (m == null && e.Owner is BlockRecord dono)
                {
                    var original = Capturar(e);
                    Entity? copia = null;
                    bool noDesenho = false;
                    try
                    {
                        copia = Clonar(e);
                        dono.Entities.Add(copia);
                        noDesenho = true;
                        m = TentarTransformar(copia, tr, Capturar(copia));
                        // A original não pode ter saído do lugar (cópia que divide listas com ela).
                        if (m == null && !original.Zip(Capturar(e)).All(par => par.First.AsSpan().SequenceEqual(par.Second))) m = Insegura;
                    }
                    catch (Exception ex) when (ex is not OutOfMemoryException) { m = Insegura; }
                    if (m == null) copias.Add(new Presenca(copia!, dono));
                    else
                    {
                        if (noDesenho) dono.Entities.Remove(copia!);
                        GravarCampos(e, original);
                    }
                }
                else m ??= "não está no desenho";
                if (m != null) { recusadas++; motivo ??= m; }
            }
            if (copias.Count == 0) throw Recusa(todas.Count, motivo);
            foreach (var c in copias) tocadas.Add(c.Entidade);
            RegistrarPasso(new PassoPresenca("Copiar", copias, true));
            return new(Frase(copias.Count, "Entidade copiada.", "entidades copiadas.", recusadas, motivo),
                copias.SelectMany(c => IdsDe(c.Entidade)).ToArray());
        }
    }

    /// <summary>Exclui as entidades do desenho (um bloco sai inteiro, com os atributos).</summary>
    internal ResultadoEdicaoCad Excluir(IEnumerable<string> ids)
    {
        lock (sincronismo)
        {
            var todas = Resolver(ids);
            var conjunto = new HashSet<Entity>(todas, ReferenceEqualityComparer.Instance);
            // O que outra entidade que fica ainda usa: o contorno de recorte de uma janela e a anotação de uma linha de chamada.
            var presas = new Dictionary<Entity, string>(ReferenceEqualityComparer.Instance);
            foreach (var dono in todas.Select(e => e.Owner).OfType<BlockRecord>().Distinct())
                foreach (var vizinha in dono.Entities)
                {
                    if (vizinha is Viewport { Boundary: { } recorte }) presas[recorte] = "é o contorno de recorte de uma janela de layout";
                    if (vizinha is Leader { AssociatedAnnotation: { } anotacao } && !conjunto.Contains(vizinha))
                        presas[anotacao] = "é a anotação de uma linha de chamada; selecione também a linha de chamada";
                }
            var saem = new List<Presenca>();
            string? motivo = null;
            int recusadas = 0;
            foreach (var e in todas)
            {
                string? m = MotivoExcluir(e) ?? presas.GetValueOrDefault(e);
                if (m == null && e.Owner is BlockRecord dono) saem.Add(new Presenca(e, dono));
                else { recusadas++; motivo ??= m ?? "não está no desenho"; }
            }
            if (saem.Count == 0) throw Recusa(todas.Count, motivo);
            Retirar(saem);
            RegistrarPasso(new PassoPresenca("Excluir", saem, false));
            return new(Frase(saem.Count, "Entidade excluída.", "entidades excluídas.", recusadas, motivo), []);
        }
    }

    /// <summary>Chamado por <see cref="SalvarCopia"/>: cada entidade alterada por esta edição que continua no desenho tem de
    /// reabrir, na cópia gravada, com a mesma geometria e o mesmo texto que estão na tela.</summary>
    void ConferirEdicoes(CadDocument copia)
    {
        foreach (var e in tocadas)
        {
            if (e.Handle == 0 || !ReferenceEquals(e.Document, documento)) continue;
            var lida = copia.GetCadObject(e.Handle) as Entity;
            var esperado = Projetar(e);
            // Entidade que o visor não desenha (camada desligada depois da edição, por exemplo): basta ter sido gravada.
            bool ok = lida != null && lida.ObjectType == e.ObjectType && lida.Layer?.Name == e.Layer?.Name
                && (esperado == null || Confere(esperado, Projetar(lida), null));
            if (!ok)
                throw new InvalidDataException($"A entidade {e.Handle:X}, alterada nesta sessão, não foi preservada ao reabrir a cópia. "
                    + "Desfaça a alteração dela (Editar › Desfazer) e grave de novo.");
        }
    }
}
