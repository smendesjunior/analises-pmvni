using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using ACadSharp.Entities;
using ACadSharp.Tables;

namespace Pmvni.App.Cad;

// Assistente de IA do CAD (2026-12-11): o que ele lê do desenho. O resumo enxuto que vai à IA ("Perguntar ao desenho" e "Comando por
// frase"), as medições que a IA pode pedir ao app (área, comprimento, distância, contagens) e o que o plano do comando por frase
// precisa saber de cada entidade. Todos os números saem daqui, do cálculo; a IA só os cita. Só leitura: nada aqui altera o desenho
// (as alterações do plano são as operações de CriacaoCad.cs, DocumentoCad.cs e EdicaoCad.cs, chamadas em PlanoCad.Aplicar).

/// <summary>O resultado de uma medição pedida pela IA: os dados (voltam para a IA em JSON), a linha que a tela mostra em "medidas
/// pedidas ao app" e as entidades usadas.</summary>
internal sealed record MedidaCad(object Dados, string Rotulo, IReadOnlyList<string> Ids);

/// <summary>Usado durante uma única pergunta. Repetir uma medição com os mesmos dados não acrescenta evidência.</summary>
internal sealed class MedicoesSolicitadasCad
{
    readonly List<(string Nome, JsonObject? Args)> anteriores = [];

    internal bool Registrar(string nome, JsonObject? args)
    {
        if (anteriores.Any(a => a.Nome == nome && JsonNode.DeepEquals(a.Args, args))) return false;
        anteriores.Add((nome, args));
        return true;
    }
}

/// <summary>O que o comando por frase precisa saber de uma entidade para conferir o plano: o que a edição permite nela.</summary>
internal sealed record AlvoDoPlanoCad(string Id, string Tipo, string Layout, bool Movel, bool Giravel, bool Excluivel, bool Editavel, string TextoAtual);

internal sealed partial class DocumentoCad
{
    // Chamado dentro de sincronismo. Uma seleção parcialmente inválida não pode virar outra medição.
    HashSet<string>? SelecaoDaIa(string layout, IReadOnlyCollection<string> ids)
    {
        if (ids.Count == 0) return null;
        var selecao = new HashSet<string>(ids, StringComparer.Ordinal);
        if (selecao.Any(id => !feicoes.TryGetValue(id, out var f) || f.layout != layout))
            throw new InvalidOperationException("A seleção mudou ou contém entidades de outro layout. Selecione de novo.");
        return selecao;
    }

    /// <summary>O resumo estruturado do layout (ou só das entidades em <paramref name="ids"/>) para a IA: contagens, contornos fechados
    /// com área e perímetro, textos agrupados, cotas, blocos e janelas. As listas são cortadas em <paramref name="limite"/> (os textos,
    /// no dobro); o que ficou de fora a IA pede pelas medições de <see cref="MedirParaIa"/>.</summary>
    internal object ResumoParaIa(string layout, IReadOnlyCollection<string> ids, int limite = 40)
    {
        lock (sincronismo)
        {
            var metros = Metros(documento.Header.InsUnits);
            // Só converte para metros quando a unidade do Model não é o metro (senão o valor seria repetido).
            double? m = layout == "Model" && metros is > 0d and not 1d ? metros : null;
            var selecao = SelecaoDaIa(layout, ids);
            var escopo = feicoes.Values.Where(f => f.layout == layout && (selecao is null || selecao.Contains(f.id))).ToList();

            var tipos = escopo.GroupBy(f => f.tipo).OrderByDescending(g => g.Count()).ToDictionary(g => g.Key, g => g.Count());
            var camadas = escopo.GroupBy(f => f.camada, StringComparer.OrdinalIgnoreCase).OrderByDescending(g => g.Count()).Take(limite)
                .Select(g => new { nome = g.Key, entidades = g.Count() }).ToArray();
            var fechados = escopo.Where(f => f.area is { } a && Math.Abs(a) > 0).ToList();
            var contornos = fechados.OrderByDescending(f => Math.Abs(f.area!.Value)).Take(limite).Select(f => new
            {
                f.id, f.tipo, f.camada,
                area = GeometriaDaIaCad.Arred(Math.Abs(f.area!.Value)),
                areaM2 = m is { } k ? GeometriaDaIaCad.Arred(Math.Abs(f.area!.Value) * k * k) : (double?)null,
                perimetro = GeometriaDaIaCad.Arred(GeometriaDaIaCad.Comprimento(f)),
                caixa = GeometriaDaIaCad.Caixa(f),
            }).ToArray();
            var comTexto = escopo.Where(f => f.tipo == "texto" && !string.IsNullOrWhiteSpace(f.texto)).ToList();
            var textos = comTexto.GroupBy(f => GeometriaDaIaCad.Limpo(f.texto!, 120), StringComparer.Ordinal)
                .OrderByDescending(g => g.Count()).ThenBy(g => g.Key, StringComparer.Ordinal).Take(limite * 2)
                .Select(g => new { texto = g.Key, quantidade = g.Count(), g.First().camada, ids = g.Take(5).Select(f => f.id).ToArray() }).ToArray();
            var todasCotas = escopo.Where(f => f.tipo == "cota").ToList();
            var cotas = todasCotas.Take(limite).Select(f => new
            {
                f.id, tipo = f.tipoCota,
                valor = f.medida is { } v ? GeometriaDaIaCad.Arred(v * (f.fatorCota ?? 1)) : (double?)null,
                texto = GeometriaDaIaCad.TextoDe(f) is { Length: > 0 } t ? GeometriaDaIaCad.Limpo(t, 60) : null,
            }).ToArray();
            var insercoes = InsercoesDaIa(layout, selecao);
            var blocos = insercoes.GroupBy(i => i.Nome, StringComparer.OrdinalIgnoreCase).OrderByDescending(g => g.Count()).Take(limite)
                .Select(g => new { nome = g.Key, quantidade = g.Count(), ids = g.Where(i => i.Id is not null).Take(5).Select(i => i.Id!).ToArray() }).ToArray();
            var janelas = escopo.Where(f => f.tipo == "viewport").Take(20)
                .Select(f => new { f.id, escala = f.escalaViewport is { } e ? GeometriaDaIaCad.Arred(e) : (double?)null }).ToArray();

            var cortes = new List<string>();
            if (fechados.Count > contornos.Length) cortes.Add($"contornosFechados mostra os {contornos.Length} maiores de {fechados.Count}");
            if (comTexto.Count > textos.Sum(t => t.quantidade)) cortes.Add($"textos mostra os mais repetidos ({textos.Sum(t => t.quantidade)} de {comTexto.Count})");
            if (todasCotas.Count > cotas.Length) cortes.Add($"cotas mostra {cotas.Length} de {todasCotas.Count}");
            if (selecao is { Count: > 60 }) cortes.Add($"selecionadas detalha 60 de {selecao.Count} entidades");
            return new
            {
                desenho = Nome,
                layout,
                unidade = documento.Header.InsUnits.ToString(),
                metrosPorUnidade = layout == "Model" ? metros : null,
                escopo = selecao is null ? "layout inteiro" : "somente a seleção",
                entidades = escopo.Count,
                tipos,
                camadas,
                contornosFechados = contornos,
                textos,
                cotas,
                blocos,
                janelas = janelas.Length > 0 ? janelas : null,
                selecionadas = selecao is null ? null : escopo.Take(60).Select(f => GeometriaDaIaCad.Detalhe(f, m)).ToArray(),
                listasCortadas = cortes.Count > 0 ? string.Join("; ", cortes) + ". Peça uma medição para o que faltar." : null,
            };
        }
    }

    /// <summary>Uma medição pedida pela IA, feita pelo app sobre o layout (ou só sobre a seleção, se houver). O nome e os argumentos
    /// vêm da IA: tudo é conferido aqui, e o que não vale sai como <see cref="ArgumentException"/> com a explicação, que volta para ela.
    /// Ferramentas: <c>area {ids}</c>, <c>comprimento {ids}</c>, <c>distancia {a, b}</c> (id ou [x, y]), <c>contar {tipo, camada, texto,
    /// bloco}</c>, <c>textos {padrao, camada}</c>, <c>entidades {ids}</c> e <c>camada {nome}</c>.</summary>
    internal MedidaCad MedirParaIa(string ferramenta, JsonObject? args, string layout, IReadOnlyCollection<string> ids)
    {
        lock (sincronismo)
        {
            var metros = Metros(documento.Header.InsUnits);
            double? m = layout == "Model" && metros is > 0d and not 1d ? metros : null;
            var un = layout == "Model" && metros is 1d ? "m" : "un.";
            var selecao = SelecaoDaIa(layout, ids);
            IEnumerable<FeicaoCad> Escopo() => feicoes.Values.Where(f => f.layout == layout && (selecao is null || selecao.Contains(f.id)));
            FeicaoCad Uma(string id) => (selecao is null || selecao.Contains(id)) && feicoes.TryGetValue(id, out var f) && f.layout == layout ? f
                : throw new ArgumentException($"A entidade {id} não pertence ao escopo da consulta.");
            string[] Ids(int maximo)
            {
                var lista = (args?["ids"] as JsonArray)?.Select(no => GeometriaDaIaCad.Texto(no)
                    ?? throw new ArgumentException("Informe cada entidade por seu identificador de texto."))
                    .Distinct(StringComparer.Ordinal).ToArray() ?? [];
                if (lista.Length == 0) throw new ArgumentException("Informe em ids as entidades a medir.");
                if (lista.Length > maximo) throw new ArgumentException($"Informe até {maximo} entidades por medição.");
                return lista;
            }
            double? M(double v, int potencia) => m is { } k ? GeometriaDaIaCad.Arred(v * Math.Pow(k, potencia)) : (double?)null;

            switch (ferramenta)
            {
                case "area":
                {
                    var areas = Ids(50).Select(Uma).Select(f => f.area is { } a && Math.Abs(a) > 0
                        ? new { f.id, area = Math.Abs(a) }
                        : throw new ArgumentException($"A entidade {f.id} ({f.tipo}) não é um contorno fechado com área calculada.")).ToArray();
                    var soma = areas.Sum(i => i.area);
                    var itens = areas.Select(i => new { i.id, area = GeometriaDaIaCad.Arred(i.area) }).ToArray();
                    return new MedidaCad(new { itens, soma = GeometriaDaIaCad.Arred(soma), somaM2 = M(soma, 2) },
                        $"área de {itens.Length} contorno(s) = {GeometriaDaIaCad.Fmt(soma)} {(un == "m" ? "m²" : "un.²")}", itens.Select(i => i.id).ToArray());
                }
                case "comprimento":
                {
                    var comprimentos = Ids(50).Select(Uma).Select(f => GeometriaDaIaCad.TemComprimento(f)
                        ? new { f.id, comprimento = GeometriaDaIaCad.Comprimento(f), f.fechada }
                        : throw new ArgumentException($"A entidade {f.id} ({f.tipo}) não tem comprimento.")).ToArray();
                    var soma = comprimentos.Sum(i => i.comprimento);
                    var itens = comprimentos.Select(i => new { i.id, comprimento = GeometriaDaIaCad.Arred(i.comprimento), i.fechada }).ToArray();
                    return new MedidaCad(new { itens, soma = GeometriaDaIaCad.Arred(soma), somaM = M(soma, 1) },
                        $"comprimento de {itens.Length} entidade(s) = {GeometriaDaIaCad.Fmt(soma)} {un}", itens.Select(i => i.id).ToArray());
                }
                case "distancia":
                {
                    (double[][] Pontos, bool Fechada, string? Id) Alvo(string nome)
                    {
                        if (GeometriaDaIaCad.Texto(args?[nome]) is { } id)
                        {
                            var f = Uma(id);
                            return (f.pontos, f.fechada || f.tipo == "hachura", f.id);
                        }
                        if (GeometriaDaIaCad.Ponto(args?[nome]) is { } p) return ([p], false, null);
                        throw new ArgumentException($"Informe em {nome} o id de uma entidade ou um ponto [x, y].");
                    }
                    var a = Alvo("a");
                    var b = Alvo("b");
                    var (d, de, ate) = GeometriaDaIaCad.Distancia(a.Pontos, a.Fechada, b.Pontos, b.Fechada);
                    var usadas = new[] { a.Id, b.Id }.Where(i => i is not null).Select(i => i!).Distinct(StringComparer.Ordinal).ToArray();
                    return new MedidaCad(new { distancia = GeometriaDaIaCad.Arred(d), distanciaM = M(d, 1), de = GeometriaDaIaCad.ArredP(de), ate = GeometriaDaIaCad.ArredP(ate) },
                        $"menor distância = {GeometriaDaIaCad.Fmt(d)} {un}", usadas);
                }
                case "contar":
                {
                    if (GeometriaDaIaCad.Texto(args?["bloco"]) is { } padraoBloco)
                    {
                        var combina = GeometriaDaIaCad.Padrao(padraoBloco);
                        var achadas = InsercoesDaIa(layout, selecao).Where(i => combina(i.Nome)).ToList();
                        var porNome = achadas.GroupBy(i => i.Nome, StringComparer.OrdinalIgnoreCase).OrderByDescending(g => g.Count()).Take(20)
                            .Select(g => new { nome = g.Key, quantidade = g.Count() }).ToArray();
                        var citadas = achadas.Where(i => i.Id is not null).Select(i => i.Id!).Take(20).ToArray();
                        return new MedidaCad(new { quantidade = achadas.Count, blocos = porNome, ids = citadas },
                            $"blocos «{GeometriaDaIaCad.Limpo(padraoBloco, 40)}» = {achadas.Count}", citadas);
                    }
                    string? tipo = GeometriaDaIaCad.Texto(args?["tipo"]), camada = GeometriaDaIaCad.Texto(args?["camada"]), texto = GeometriaDaIaCad.Texto(args?["texto"]);
                    if (tipo is null && camada is null && texto is null) throw new ArgumentException("Informe tipo, camada, texto ou bloco para contar.");
                    var naCamada = camada is null ? null : GeometriaDaIaCad.Padrao(camada);
                    var noTexto = texto is null ? null : GeometriaDaIaCad.Padrao(texto);
                    var achados = Escopo().Where(f => (tipo is null || f.tipo.Equals(tipo, StringComparison.OrdinalIgnoreCase))
                        && (naCamada is null || naCamada(f.camada))
                        && (noTexto is null || GeometriaDaIaCad.TextoDe(f) is { } t && noTexto(t))).ToList();
                    var porCamada = achados.GroupBy(f => f.camada, StringComparer.OrdinalIgnoreCase).OrderByDescending(g => g.Count()).Take(10)
                        .Select(g => new { camada = g.Key, quantidade = g.Count() }).ToArray();
                    var primeiras = achados.Take(20).Select(f => f.id).ToArray();
                    var filtro = string.Join(", ", new[] { tipo, camada is null ? null : "camada " + camada, texto is null ? null : "texto «" + texto + "»" }.Where(s => s is not null));
                    return new MedidaCad(new { quantidade = achados.Count, porCamada, ids = primeiras },
                        $"contagem ({GeometriaDaIaCad.Limpo(filtro, 60)}) = {achados.Count}", primeiras);
                }
                case "textos":
                {
                    string? padrao = GeometriaDaIaCad.Texto(args?["padrao"]), camada = GeometriaDaIaCad.Texto(args?["camada"]);
                    var noTexto = padrao is null ? null : GeometriaDaIaCad.Padrao(padrao);
                    var naCamada = camada is null ? null : GeometriaDaIaCad.Padrao(camada);
                    var achados = Escopo().Where(f => GeometriaDaIaCad.TextoDe(f) is { Length: > 0 } t && (noTexto is null || noTexto(t)) && (naCamada is null || naCamada(f.camada))).ToList();
                    var itens = achados.Take(40).Select(f => new
                    {
                        f.id, f.tipo, texto = GeometriaDaIaCad.Limpo(GeometriaDaIaCad.TextoDe(f)!, 160), f.camada,
                        posicao = (f.posicaoTexto ?? f.pontos.FirstOrDefault()) is { Length: 2 } p ? GeometriaDaIaCad.ArredP(p) : null,
                    }).ToArray();
                    return new MedidaCad(new { quantidade = achados.Count, itens },
                        $"textos{(padrao is null ? "" : " «" + GeometriaDaIaCad.Limpo(padrao, 40) + "»")} = {achados.Count}", itens.Take(20).Select(i => i.id).ToArray());
                }
                case "entidades":
                {
                    var itens = Ids(30).Select(Uma).ToArray();
                    return new MedidaCad(new { itens = itens.Select(f => GeometriaDaIaCad.Detalhe(f, m)).ToArray() },
                        $"dados de {itens.Length} entidade(s)", itens.Select(f => f.id).ToArray());
                }
                case "camada":
                {
                    var nome = GeometriaDaIaCad.Texto(args?["nome"]) ?? throw new ArgumentException("Informe em nome a camada.");
                    var chave = GeometriaDaIaCad.Chave(nome);
                    var exatas = Escopo().Where(f => GeometriaDaIaCad.Chave(f.camada) == chave).ToList();
                    if (exatas.Count == 0)
                    {
                        var combina = GeometriaDaIaCad.Padrao(nome);
                        exatas = Escopo().Where(f => combina(f.camada)).ToList();
                    }
                    if (exatas.Count == 0) throw new ArgumentException($"Nenhuma entidade na camada «{nome}» neste escopo.");
                    double comprimento = exatas.Where(f => GeometriaDaIaCad.TemComprimento(f)).Sum(f => GeometriaDaIaCad.Comprimento(f));
                    double area = exatas.Where(f => f.area is not null).Sum(f => Math.Abs(f.area!.Value));
                    return new MedidaCad(new
                    {
                        camadas = exatas.Select(f => f.camada).Distinct(StringComparer.OrdinalIgnoreCase).Take(10).ToArray(),
                        entidades = exatas.Count,
                        tipos = exatas.GroupBy(f => f.tipo).ToDictionary(g => g.Key, g => g.Count()),
                        comprimentoTotal = GeometriaDaIaCad.Arred(comprimento), comprimentoTotalM = M(comprimento, 1),
                        areaDosContornosFechados = GeometriaDaIaCad.Arred(area), areaDosContornosFechadosM2 = M(area, 2),
                        ids = exatas.Take(20).Select(f => f.id).ToArray(),
                    }, $"camada «{GeometriaDaIaCad.Limpo(nome, 40)}» = {exatas.Count} entidade(s)", exatas.Take(20).Select(f => f.id).ToArray());
                }
                default:
                    throw new ArgumentException($"Ferramenta desconhecida: {GeometriaDaIaCad.Limpo(ferramenta, 40)}. Use area, comprimento, distancia, contar, textos, entidades ou camada.");
            }
        }
    }

    /// <summary>As inserções de bloco do layout (as de primeiro nível, visíveis), com o nome do bloco e um traço de cada uma no visor
    /// (o que a tela destaca quando a IA cita o bloco). Com seleção, só as inserções que têm algum traço selecionado.</summary>
    List<(string Nome, string? Id)> InsercoesDaIa(string layout, HashSet<string>? selecao)
    {
        var saida = new List<(string Nome, string? Id)>();
        if (EspacoDaIa(layout) is not { } espaco) return saida;
        var filhos = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var id in feicoes.Keys)
        {
            int corte = id.IndexOfAny(['/', '[']);
            if (corte > 0 && (selecao is null || selecao.Contains(id))) filhos.TryAdd(id[..corte], id);
        }
        foreach (var insercao in espaco.Entities.OfType<Insert>())
        {
            if (insercao.Block is not { } bloco || insercao.IsInvisible || insercao.Layer?.IsOn == false
                || insercao.Layer?.Flags.HasFlag(LayerFlags.Frozen) == true) continue;
            filhos.TryGetValue(insercao.Handle.ToString("X"), out var filho);
            if (selecao is not null && filho is null) continue;
            saida.Add((bloco.Name, filho));
        }
        return saida;
    }

    BlockRecord? EspacoDaIa(string layout) => layout == "Model" ? documento.ModelSpace
        : documento.Layouts.FirstOrDefault(l => l.IsPaperSpace && l.Name == layout)?.AssociatedBlock;

    /// <summary>O contexto do comando por frase: a unidade do desenho, a altura de texto usual e as entidades selecionadas (até 60) com
    /// os pontos, para a IA montar o plano em coordenadas do desenho.</summary>
    internal object ContextoDoPlano(string layout, IReadOnlyCollection<string> ids)
    {
        lock (sincronismo)
        {
            var espaco = EspacoDaIa(layout) ?? throw new InvalidOperationException("O layout selecionado não existe.");
            var selecionadas = (SelecaoDaIa(layout, ids) ?? []).Take(60).Select(id =>
            {
                var f = feicoes[id];
                return new
                {
                    f.id, f.tipo, f.camada,
                    texto = GeometriaDaIaCad.TextoDe(f) is { Length: > 0 } t ? GeometriaDaIaCad.Limpo(t, 160) : null,
                    fechada = f.fechada ? true : (bool?)null,
                    pontos = f.pontos.Length <= 16 ? f.pontos.Select(GeometriaDaIaCad.ArredP).ToArray() : null,
                    caixa = GeometriaDaIaCad.Caixa(f),
                    alturaTexto = f.alturaTexto is { } h ? GeometriaDaIaCad.Arred(h) : (double?)null,
                    podeMover = f.movel,
                    podeGirar = f.giravel,
                    podeExcluir = f.excluivel,
                    podeEditarTexto = f.editavel && editaveis.ContainsKey(id),
                };
            }).ToArray();
            return new
            {
                desenho = Nome,
                layout,
                unidade = documento.Header.InsUnits.ToString(),
                metrosPorUnidade = layout == "Model" ? Metros(documento.Header.InsUnits) : null,
                alturaDeTextoPadrao = GeometriaDaIaCad.Arred(AlturaPadrao(espaco)),
                selecionadas,
            };
        }
    }

    /// <summary>A entidade como o plano do comando por frase a vê (o que a edição permite nela: <c>movel</c>, <c>giravel</c> e
    /// <c>excluivel</c> vêm de <c>EdicaoCad.MarcarEdicao</c>); null se o id não existe no desenho à vista.</summary>
    internal AlvoDoPlanoCad? AlvoDoPlano(string id)
    {
        lock (sincronismo)
        {
            if (!feicoes.TryGetValue(id, out var f)) return null;
            return new AlvoDoPlanoCad(f.id, f.tipo, f.layout, f.movel, f.giravel, f.excluivel, f.editavel && editaveis.ContainsKey(id),
                f.textoOriginal ?? f.texto ?? "");
        }
    }

    // "Desfazer plano": a única leitura do histórico de EdicaoCad.cs feita pelo assistente. O passo do topo logo depois de aplicar o
    // plano é a marca; o plano só é desfeito de uma vez se ela ainda está no topo (nada foi feito, desfeito ou refeito depois).

    /// <summary>O passo do topo do histórico de desfazer (a marca de um plano recém-aplicado); null com o histórico vazio.</summary>
    internal object? MarcaDoHistorico()
    {
        lock (sincronismo) return passosDesfazer.Count > 0 ? passosDesfazer[^1] : null;
    }

    /// <summary>Os <paramref name="passos"/> mais recentes do histórico ainda são os do plano marcado por <paramref name="marca"/>.</summary>
    internal bool PlanoNoTopoDoHistorico(object marca, int passos)
    {
        lock (sincronismo) return passos > 0 && passosDesfazer.Count >= passos && ReferenceEquals(passosDesfazer[^1], marca);
    }

    /// <summary>O layout existe no desenho (o Model ou um layout de papel).</summary>
    internal bool TemLayout(string layout)
    {
        lock (sincronismo) return EspacoDaIa(layout) is not null;
    }
}

/// <summary>Contas e textos do resumo para a IA, sobre a projeção 2D do visor (<see cref="FeicaoCad"/>). Sem estado.</summary>
internal static class GeometriaDaIaCad
{
    static readonly CultureInfo PtBr = CultureInfo.GetCultureInfo("pt-BR");

    internal static double Arred(double v) => Math.Round(v, 4, MidpointRounding.AwayFromZero);
    internal static double[] ArredP(double[] p) => [Arred(p[0]), Arred(p[1])];
    internal static string Fmt(double v) => v.ToString("#,##0.####", PtBr);

    internal static double Dist(double[] a, double[] b)
    {
        double dx = a[0] - b[0], dy = a[1] - b[1];
        return Math.Sqrt(dx * dx + dy * dy);
    }

    /// <summary>Linhas e curvas têm comprimento (as curvas, pelo polígono do visor: 64 a 128 trechos por arco ou círculo).</summary>
    internal static bool TemComprimento(FeicaoCad f) => f.tipo is "linha" or "polilinha" or "arco" or "circulo" or "elipse" or "spline" && f.pontos.Length > 1;

    /// <summary>O comprimento da linha ou da curva; numa entidade fechada, o perímetro.</summary>
    internal static double Comprimento(FeicaoCad f)
    {
        var ps = f.pontos;
        double soma = 0;
        for (int i = 1; i < ps.Length; i++) soma += Dist(ps[i - 1], ps[i]);
        if (f.fechada && ps.Length > 2) soma += Dist(ps[^1], ps[0]);
        return soma;
    }

    /// <summary>[x mínimo, y mínimo, x máximo, y máximo] da entidade; null sem pontos.</summary>
    internal static double[]? Caixa(FeicaoCad f)
    {
        double x0 = double.PositiveInfinity, y0 = double.PositiveInfinity, x1 = double.NegativeInfinity, y1 = double.NegativeInfinity;
        void Somar(double[][] pontos)
        {
            foreach (var p in pontos)
            {
                if (p.Length < 2 || !double.IsFinite(p[0]) || !double.IsFinite(p[1])) continue;
                x0 = Math.Min(x0, p[0]); x1 = Math.Max(x1, p[0]); y0 = Math.Min(y0, p[1]); y1 = Math.Max(y1, p[1]);
            }
        }
        Somar(f.pontos);
        if (f.aneis is not null) foreach (var anel in f.aneis) Somar(anel);
        return double.IsFinite(x0) ? [Arred(x0), Arred(y0), Arred(x1), Arred(y1)] : null;
    }

    /// <summary>O texto de um texto, ou o que a cota mostra; null nas demais entidades.</summary>
    internal static string? TextoDe(FeicaoCad f) => f.tipo switch
    {
        "texto" => f.texto,
        "cota" => f.medidaFormatada ?? f.texto,
        _ => null,
    };

    /// <summary>Os dados de uma entidade para a IA (seleção e a medição <c>entidades</c>).</summary>
    internal static object Detalhe(FeicaoCad f, double? metros)
    {
        double? comprimento = TemComprimento(f) ? Comprimento(f) : null;
        double? area = f.area is { } a && Math.Abs(a) > 0 ? Math.Abs(a) : null;
        return new
        {
            f.id, f.tipo, f.camada,
            texto = TextoDe(f) is { Length: > 0 } t ? Limpo(t, 160) : null,
            fechada = f.fechada ? true : (bool?)null,
            comprimento = comprimento is { } c ? Arred(c) : (double?)null,
            comprimentoM = comprimento is { } cm && metros is { } k1 ? Arred(cm * k1) : (double?)null,
            area = area is { } ar ? Arred(ar) : (double?)null,
            areaM2 = area is { } am && metros is { } k2 ? Arred(am * k2 * k2) : (double?)null,
            valorDaCota = f.tipo == "cota" && f.medida is { } v ? Arred(v * (f.fatorCota ?? 1)) : (double?)null,
            escala = f.escalaViewport is { } e ? Arred(e) : (double?)null,
            caixa = Caixa(f),
        };
    }

    /// <summary>A menor distância entre duas entidades (ou pontos), com os dois pontos mais próximos.</summary>
    internal static (double Distancia, double[] De, double[] Ate) Distancia(double[][] a, bool fechadaA, double[][] b, bool fechadaB)
    {
        if (a.Length == 0 || b.Length == 0) throw new ArgumentException("Entidade sem pontos para medir.");
        int na = Math.Max(1, Trechos(a, fechadaA)), nb = Math.Max(1, Trechos(b, fechadaB));
        if ((long)na * nb > 4_000_000) throw new ArgumentException("As entidades têm vértices demais para medir a distância entre elas.");
        var melhor = (D: double.PositiveInfinity, P: a[0], Q: b[0]);
        for (int i = 0; i < na; i++)
        {
            double[] a0 = a[i], a1 = a[(i + 1) % a.Length];
            for (int j = 0; j < nb; j++)
            {
                var atual = EntreTrechos(a0, a1, b[j], b[(j + 1) % b.Length]);
                if (atual.D >= melhor.D) continue;
                melhor = atual;
                if (melhor.D == 0) return melhor;
            }
        }
        return melhor;
    }

    static int Trechos(double[][] p, bool fechada) => p.Length < 2 ? 0 : fechada && p.Length > 2 ? p.Length : p.Length - 1;

    static (double D, double[] P, double[] Q) EntreTrechos(double[] a0, double[] a1, double[] b0, double[] b1)
    {
        // Trechos que se cruzam: distância zero no ponto do cruzamento.
        double rx = a1[0] - a0[0], ry = a1[1] - a0[1], sx = b1[0] - b0[0], sy = b1[1] - b0[1];
        double den = rx * sy - ry * sx;
        if (Math.Abs(den) > 1e-14)
        {
            double t = ((b0[0] - a0[0]) * sy - (b0[1] - a0[1]) * sx) / den, u = ((b0[0] - a0[0]) * ry - (b0[1] - a0[1]) * rx) / den;
            if (t is >= 0 and <= 1 && u is >= 0 and <= 1)
            {
                double[] x = [a0[0] + t * rx, a0[1] + t * ry];
                return (0, x, x);
            }
        }
        // Senão, a menor distância está numa das quatro pontas.
        var melhor = (D: double.PositiveInfinity, P: a0, Q: b0);
        foreach (var (ponta, s0, s1, emA) in new[] { (a0, b0, b1, true), (a1, b0, b1, true), (b0, a0, a1, false), (b1, a0, a1, false) })
        {
            var perto = MaisPerto(ponta, s0, s1);
            var d = Dist(ponta, perto);
            if (d < melhor.D) melhor = emA ? (d, ponta, perto) : (d, perto, ponta);
        }
        return melhor;
    }

    static double[] MaisPerto(double[] p, double[] s0, double[] s1)
    {
        double dx = s1[0] - s0[0], dy = s1[1] - s0[1], q = dx * dx + dy * dy;
        if (q <= 0) return s0;
        double t = Math.Clamp(((p[0] - s0[0]) * dx + (p[1] - s0[1]) * dy) / q, 0, 1);
        return [s0[0] + t * dx, s0[1] + t * dy];
    }

    /// <summary>O texto de um argumento da IA (sem espaços nas pontas); null se não é texto ou está vazio.</summary>
    internal static string? Texto(JsonNode? no) =>
        no is JsonValue v && v.TryGetValue<string>(out var s) && !string.IsNullOrWhiteSpace(s) ? s.Trim() : null;

    /// <summary>Um número finito de um argumento da IA; null se não é número.</summary>
    internal static double? Numero(JsonNode? no) =>
        no is JsonValue v && v.TryGetValue<double>(out var d) && double.IsFinite(d) ? d : null;

    /// <summary>Um ponto [x, y] de um argumento da IA; null se não são dois números finitos.</summary>
    internal static double[]? Ponto(JsonNode? no) =>
        no is JsonArray { Count: 2 } a && Numero(a[0]) is { } x && Numero(a[1]) is { } y ? new[] { x, y } : null;

    /// <summary>Texto de prancha numa linha só, cortado em <paramref name="maximo"/> caracteres.</summary>
    internal static string Limpo(string texto, int maximo)
    {
        var limpo = Regex.Replace(texto.Replace("\\P", " ", StringComparison.Ordinal), @"\s+", " ").Trim();
        return limpo.Length > maximo ? limpo[..(maximo - 1)] + "…" : limpo;
    }

    /// <summary>Maiúsculas e sem acentos: «Área» e «AREA» são o mesmo texto para as buscas da IA.</summary>
    internal static string Chave(string texto)
    {
        var decomposto = texto.Normalize(NormalizationForm.FormD);
        var saida = new StringBuilder(decomposto.Length);
        foreach (var c in decomposto)
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark) saida.Append(char.ToUpperInvariant(c));
        return saida.ToString();
    }

    /// <summary>O teste de um padrão de busca da IA: contém o trecho (sem diferenciar maiúsculas nem acentos); com <c>*</c> ou <c>?</c>,
    /// curingas. Nada de expressão regular vinda da IA.</summary>
    internal static Func<string, bool> Padrao(string padrao)
    {
        var chave = Chave(padrao.Trim());
        if (chave.Length > 200) throw new ArgumentException("Padrão de busca longo demais.");
        if (!chave.Contains('*') && !chave.Contains('?')) return texto => Chave(texto).Contains(chave, StringComparison.Ordinal);
        var expressao = new Regex(Regex.Escape(chave).Replace("\\*", ".*", StringComparison.Ordinal).Replace("\\?", ".", StringComparison.Ordinal),
            RegexOptions.CultureInvariant | RegexOptions.Singleline, TimeSpan.FromMilliseconds(250));
        return texto =>
        {
            try { return expressao.IsMatch(Chave(texto)); }
            catch (RegexMatchTimeoutException) { return false; }
        };
    }
}
