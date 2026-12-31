using System.Text;
using System.Text.RegularExpressions;
using Pmvni.Composicao.Kit;

namespace Pmvni.Composicao;

/// <summary>Opções do render (as do kit: <c>--instrucoes</c> e <c>--rascunho</c>; rascunho vale também com instruções).
/// <see cref="ImagensSoNaPasta"/>: as imagens só podem estar dentro da pasta do dados.json (sem <c>..</c>; a pasta de trabalho de um
/// pacote aberto). Caminho absoluto ou de rede é recusado sempre, e <c>..</c> só dentro da pasta do processo (<see cref="CaminhoImagem"/>);
/// só <c>.png .jpg .jpeg .webp .gif</c> com assinatura conferida; recusado conta como imagem não encontrada.</summary>
public sealed record OpcoesRender(bool Instrucoes, bool Rascunho, bool ImagensSoNaPasta = false, bool UsarProfissionalLocal = true, bool EditarTextos = false);

/// <summary>Elemento do HTML que o paginador (Tarefa 6+) precisa reconhecer: seletor CSS, posição (0 = primeiro) entre os
/// elementos do mesmo seletor, id estável e, nas seções, o texto do h2. Os refs NÃO alteram o HTML.</summary>
public sealed record RefElemento(string Seletor, int Indice, string Id, string? Rotulo)
{
    [System.Text.Json.Serialization.JsonIgnore]
    public string? ChaveDoModelo { get; init; }
}

/// <summary>Identifica cada figura recebida com a mesma chave na revisão e na prévia.</summary>
public static class IdFigura
{
    public static string Registrar(string? recebido, int indice, HashSet<string> usados)
    {
        if (!string.IsNullOrEmpty(recebido) && usados.Add(recebido)) return recebido;
        var raiz = "figura-" + (indice + 1).ToString(System.Globalization.CultureInfo.InvariantCulture);
        var id = raiz;
        for (var sufixo = 2; !usados.Add(id); sufixo++)
            id = raiz + "-" + sufixo.ToString(System.Globalization.CultureInfo.InvariantCulture);
        return id;
    }
}

/// <summary>Resultado do render. Com erros de conferência, <see cref="Html"/> é "" e <see cref="Refs"/> é vazio.</summary>
public sealed record ResultadoRender(string Html, IReadOnlyList<string> Erros, IReadOnlyList<RefElemento> Refs)
{
    public const string AvisoDiagnostico = "A prévia em texto não pode ser impressa ou exportada. Confira a estrutura dos campos e as imagens do relatório.";
    public bool SomenteDiagnostico { get; init; }
    public bool Ok => Erros.Count == 0 && !SomenteDiagnostico;
    public IReadOnlyDictionary<string, TextoDoModelo> Textos { get; init; } = new Dictionary<string, TextoDoModelo>();
}

/// <summary>Dados (dados.json) → HTML do relatório, byte a byte igual ao <c>texto</c> que <c>main()</c> do gerar_relatorio.py do kit
/// entrega ao Edge. A conferência é a mesma do kit e, havendo erros, nada é renderizado.</summary>
public static class RelatorioRenderer
{
    // O título do BCI fica diretamente na seção. Os demais têm um div intermediário.
    private static readonly Regex Secao = new(@"<div class=""sec(?: [^""]*)?"">(?:<div>)?<h2>(.*?)</h2>", RegexOptions.CultureInvariant | RegexOptions.Singleline);

    private static readonly IReadOnlyDictionary<string, Func<object?, object?>> FiltrosDeAnalise =
        new Dictionary<string, Func<object?, object?>>(Filtros.Todos, StringComparer.Ordinal)
        {
            ["pill"] = valor => SituacaoInterna(valor) ? new Seguro("") : Filtros.Todos["pill"](valor),
            ["pill_vao"] = valor => SituacaoInterna(valor) ? new Seguro("") : Filtros.Todos["pill_vao"](valor),
            ["cor"] = valor => SituacaoInterna(valor) ? "" : Filtros.Todos["cor"](valor),
        };

    private static bool SituacaoInterna(object? valor) => Equals(valor, "DECISAO_DO_ANALISTA");

    public static ResultadoRender Renderizar(string caminhoDados, OpcoesRender op, ModeloCarregado m) =>
        Renderizar(File.ReadAllBytes(Path.GetFullPath(caminhoDados)), caminhoDados, op, m);

    /// <summary>Como <see cref="Renderizar(string, OpcoesRender, ModeloCarregado)"/>, com os bytes do dados.json já lidos
    /// (<paramref name="caminhoDados"/> só dá a pasta das imagens): quem precisa do sha256 dos bytes exatos que geraram o
    /// HTML lê o arquivo uma vez só.</summary>
    public static ResultadoRender Renderizar(byte[] bytesDados, string caminhoDados, OpcoesRender op, ModeloCarregado m)
    {
        try { return Renderizar(bytesDados, caminhoDados, op, m, previaComAvisos: false); }
        catch (ImagemInvalida e) { return new ResultadoRender("", [e.Message], []); }
    }

    sealed class ImagemInvalida(string erro) : IOException(erro);

    /// <summary>Confere os campos, o molde e as marcações. O importador copia as imagens depois,
    /// com os limites do pacote. O HTML intermediário não precisa incorporar cópias em base64.</summary>
    public static IReadOnlyList<string> ConferirImportacao(byte[] bytesDados, string caminhoDados, OpcoesRender op,
        ModeloCarregado m, long limitePorImagem) =>
        Renderizar(bytesDados, caminhoDados, op, m, previaComAvisos: false, limiteNaImportacao: limitePorImagem).Erros;

    public static ResultadoRender PreviaParaRevisao(byte[] bytesDados, string caminhoDados, OpcoesRender op, ModeloCarregado m)
    {
        try { return Renderizar(bytesDados, caminhoDados, op with { Rascunho = true, ImagensSoNaPasta = true }, m, previaComAvisos: true); }
        catch (Exception e) when (e is MoldeErro or IOException or UnauthorizedAccessException)
        {
            // Uma seção inválida ou imagem indisponível não impede a leitura da entrega com avisos.
            // A exportação continua sujeita à conferência completa, inclusive das imagens.
            var recebido = new Dictionary<string, object?>(Dados.Dict(JsonModelo.Ler(new UTF8Encoding(false, true).GetString(bytesDados))));
            AplicarCamposOcultos(recebido);
            var campos = Conferencia.TextosDeRevisao(recebido).Select(campo =>
                "<div class='sec'><div><h2>" + System.Net.WebUtility.HtmlEncode(campo.Campo) +
                "</h2></div></div><pre style='white-space:pre-wrap;overflow-wrap:anywhere'>" +
                System.Net.WebUtility.HtmlEncode(campo.Texto) + "</pre>");
            // O WebView injeta o paginador no <head> antes de carregar a prévia.
            return new ResultadoRender("<!doctype html><html lang='pt-BR'><head><meta charset='utf-8'></head><body><h1>Relatório para revisão</h1>" +
                "<p>Prévia em texto para diagnóstico. Confira as imagens e os campos antes de exportar.</p>" +
                string.Concat(campos) + "</body></html>", [], []) { SomenteDiagnostico = true };
        }
    }

    static ResultadoRender Renderizar(byte[] bytesDados, string caminhoDados, OpcoesRender op, ModeloCarregado m, bool previaComAvisos,
        long? limiteNaImportacao = null)
    {
        ArgumentNullException.ThrowIfNull(bytesDados);
        var arquivo = Path.GetFullPath(caminhoDados);
        var baseDir = Path.GetDirectoryName(arquivo)!;
        // read_text(encoding='utf-8-sig'): UTF-8 estrito, sem o BOM.
        var json = new UTF8Encoding(false, true).GetString(bytesDados);
        var d = new Dictionary<string, object?>(Dados.Dict(JsonModelo.Ler(json)));
        var editarTextos = op.EditarTextos || Equals(Dados.Obter(d, "_edicao_do_relatorio"), true);
        if (op.UsarProfissionalLocal && Profissional.Atual is { } pro)
            d["assinatura"] = new Dictionary<string, object?>
            {
                ["nome"] = pro.NomeLinha ?? "",
                ["cargo"] = pro.Cargo()
            };

        var estrito = op.ImagensSoNaPasta;
        var conferir = limiteNaImportacao.HasValue;
        var revisoes = Dados.Obter(d, "_textos_da_revisao") as IReadOnlyDictionary<string, object?> ?? new Dictionary<string, object?>();
        var original = Dados.Obter(d, CamposDoModelo.Conclusao);
        if (!conferir && revisoes.Count > 0)
        {
            // A conferência lê o que será publicado. O original só volta ao montar o catálogo
            // (comparação e restauração), inclusive se contiver um marcador já preenchido.
            var conclusao = Dados.Obter(revisoes, CamposDoModelo.Conclusao) as IReadOnlyDictionary<string, object?>;
            var grupo = Dados.Obter(revisoes, CamposDoModelo.GrupoConclusao) as IReadOnlyDictionary<string, object?>;
            original = conclusao?.GetValueOrDefault("original") as string ?? original;
            if (conclusao?.GetValueOrDefault("texto") is string texto) d[CamposDoModelo.Conclusao] = texto;
            if (Equals(conclusao?.GetValueOrDefault("visivel"), false) || Equals(grupo?.GetValueOrDefault("visivel"), false))
                d[CamposDoModelo.Conclusao] = "";
            d["_textos_da_revisao"] = revisoes.Where(r => r.Key != CamposDoModelo.Conclusao).ToDictionary();
        }
        var conferidas = new HashSet<string>(StringComparer.Ordinal);
        var errosImagem = new List<string>();
        bool ImagemDisponivel(string rel)
        {
            if (conferidas.Contains(rel)) return true;
            if (CaminhoImagem.Resolver(baseDir, rel, estrito) is not { } c) return false;
            if (!CaminhoImagem.ImagemAceita(rel, c, limiteNaImportacao, out var erro))
            {
                if (erro is null) return false;
                errosImagem.Add(erro);
            }
            // O arquivo existe. Se for inválido, informar o motivo em vez de "imagem não encontrada".
            return conferidas.Add(rel);
        }
        var erros = Conferencia.Conferir(d, ImagemDisponivel, op.Rascunho || op.Instrucoes);
        if (errosImagem.Count > 0) erros = [.. erros, .. errosImagem];
        // A janela precisa continuar acessível para o analista completar uma conclusão vazia.
        if (!conferir && editarTextos && op.Rascunho && erros.Count > 0)
            erros = erros.Where(e => e != "Campo obrigatório ausente: conclusao").ToList();
        if (!previaComAvisos && erros.Count > 0) return new ResultadoRender("", erros, Array.Empty<RefElemento>());
        if (!conferir && revisoes.Count > 0) d[CamposDoModelo.Conclusao] = original;
        AplicarCamposOcultos(d);

        var ctx = new Dictionary<string, object?>();
        foreach (var par in d) ctx[par.Key] = par.Value;
        ctx["instrucoes"] = op.Instrucoes;
        ctx["css"] = new Seguro(NovasLinhas(m.Css));
        var config = Dados.Obter(d, "config", new Dictionary<string, object?>());
        ctx["cabecalho_svg"] = new Seguro(Cabecalho.CabecalhoUri(Dados.Txt(Dados.Obter(config, "orgao", Cabecalho.OrgaoPadrao)), m.Brasao));
        var itens = Dados.Lista(Dados.Exigir(d, "itens"));
        // 2026-12-06: o relatório comparativo de projetos usa o mesmo molde, com os rótulos e as seções dele (Kit/Comparativo.cs).
        var comparativo = Comparativo.Eh(d);
        ctx["resumo"] = comparativo ? Comparativo.Resumo(itens)
            : Conferencia.Resumo(itens.Where(item => !SituacaoInterna(Dados.Obter(item, "situacao"))));
        AplicarApresentacao(ctx, "indices", "linhas");
        AplicarApresentacao(ctx, "iluminacao", "ambientes");
        var loc = Dados.Obter(d, "localizacao");
        if (PythonTexto.Verdadeiro(loc))
        {
            var l = Localizacao.Agrupar(Dados.Dict(loc));
            if (!l.ContainsKey("origem_grafica") && PythonTexto.Verdadeiro(Dados.Obter(loc, "grafica_brilliant")))
                l["origem_grafica"] = "legado";
            var imagem = conferir ? null : LerImagem(baseDir, Dados.Exigir(loc, "imagem"), estrito);
            l["imagem_uri"] = imagem is null ? new Seguro("data:,") : DataUriImagem(imagem);
            // Os pacotes antigos deste recorte já traziam a legenda no PNG e também nos dados.
            // Só reconhecer o conteúdo conferido: outros mapas vetoriais requerem a legenda do JSON.
            if (imagem is not null && !l.ContainsKey("legenda_na_imagem") && Equals(Dados.Obter(l, "origem_grafica"), "terra_vetorial"))
                l["legenda_na_imagem"] = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(imagem))
                    == "E200F404DD28CC2A271B722D91BB3A810DE69BE2348BDD969C8D91AE6A882FCB";
            ctx["localizacao"] = l;
        }

        var figuras = Dados.Lista(Dados.Obter(d, "figuras", new List<object?>()));
        var temMarcacoesEditaveis = false;
        ctx["figuras"] = figuras.Select(f =>
        {
            var nova = new Dictionary<string, object?>();
            foreach (var par in Dados.Dict(f)) nova[par.Key] = par.Value;
            // Marcações editáveis (Etapa 4, editor de figuras): a figura sai como SVG (imagem base + camada de marcações). Sem a chave
            // "marcacoes" (o dados.json do kit), nada muda: o HTML é o do kit byte a byte.
            if (Dados.Obter(f, "marcacoes") is { } marcacoes && Figuras.SvgFigura.DoDados(marcacoes) is { Count: > 0 } marcas)
            {
                temMarcacoesEditaveis = true;
                try
                {
                    var imagem = LerImagem(baseDir, Dados.Exigir(f, "imagem"), estrito, limiteNaImportacao);
                    if (conferir)
                    {
                        Figuras.SvgFigura.Preparar(imagem, marcas);
                        nova["imagem_uri"] = new Seguro("data:,");
                    }
                    else nova["imagem_uri"] = new Seguro(Figuras.SvgFigura.DataUri(imagem, marcas));
                }
                catch (InvalidOperationException e) { throw new MoldeErro(e.Message); }
            }
            else nova["imagem_uri"] = conferir ? new Seguro("data:,") : DataUriImagem(LerImagem(baseDir, Dados.Exigir(f, "imagem"), estrito));
            return (object?)nova;
        }).ToList();

        var textos = editarTextos || revisoes.Count > 0 ? new TextosDoModelo(revisoes) : null;
        var fonte = NovasLinhas(m.Html);
        if (comparativo) fonte = Comparativo.AplicarAoMolde(fonte);
        if (loc is not null && Dados.Obter(loc, "edificacoes") is IReadOnlyDictionary<string, object?> quadro)
            fonte = PrepararEdificacoes(fonte, !string.IsNullOrWhiteSpace(Dados.Obter(quadro, "texto") as string));
        if (loc is not null && Dados.Obter(loc, "origem_grafica") is ("mapa_nativo" or "relatorio_pdf"))
        {
            fonte = fonte.Replace("{% if localizacao.origem_grafica %}{% else %}{{ localizacao.situacao|pill }}{% endif %}",
                "{{ localizacao.situacao|pill }}", StringComparison.Ordinal);
        }
        if (loc is not null && Equals(Dados.Obter(loc, "estilo_zoneamento"), "neutro"))
            fonte = fonte.Replace(".mapa-composto .lk.zona { background:#CEB0EF; border:1px dashed #674395; }",
                ".mapa-composto .lk.zona { background:#EFF2EE; border:1px dashed #89988E; }", StringComparison.Ordinal);
        if (Dados.Obter(ctx, "iluminacao") is IReadOnlyDictionary<string, object?> iluminacao &&
            !PythonTexto.Verdadeiro(Dados.Obter(iluminacao, "ambientes")) &&
            Dados.Obter(iluminacao, "sem_calculo") is IReadOnlyDictionary<string, object?>)
        {
            // Conserve a tabela no molde para manter os identificadores dos textos já revisados.
            fonte = fonte.Replace("<table class=\"tb ilu\">", "{% if iluminacao.ambientes %}<table class=\"tb ilu\">", StringComparison.Ordinal)
                .Replace("</tbody></table>\n<div class=\"obs\">{% if iluminacao.abrangencia %}", """
                    </tbody></table>{% else %}<!--sem-slot--><div class="obs"><b>Cálculo não realizado</b><p>{{ iluminacao.sem_calculo.motivo }}</p><p><b>Evidência:</b> {{ iluminacao.sem_calculo.evidencia }}</p></div><!--/sem-slot-->{% endif %}
                    <div class="obs">{% if iluminacao.abrangencia %}
                    """, StringComparison.Ordinal);
        }
        if (editarTextos) fonte = CamposDoModelo.ComContaNominal(fonte);
        if (textos is not null) fonte = TextosDoModelo.Instrumentar(fonte);
        var html = Molde.Compilar(fonte).Renderizar(ctx, comparativo ? Comparativo.Filtros : FiltrosDeAnalise, textos);
        if (conferir) return new ResultadoRender("", erros, []);
        if (temMarcacoesEditaveis)
            html = html.Replace(" <span class=\"ids\">()</span>", "", StringComparison.Ordinal);
        if (textos is not null) html = GruposDoModelo.Aplicar(html, textos.Campos, revisoes);
        if (editarTextos && textos is not null) html = MarcarMapaDaLocalizacao(html);
        var refs = MontarRefs(html, html.Contains("<div class=\"card ") ? itens : [], html.Contains("<div class=\"fig\">") ? figuras : []);
        if (figuras.Any(f => Dados.Obter(f, Figuras.AparenciaFigura.Chave) is not null))
        {
            var indice = 0;
            html = Regex.Replace(html, "<div class=\"fig\">", m =>
            {
                if (indice >= figuras.Count || Dados.Obter(figuras[indice++], Figuras.AparenciaFigura.Chave)
                    is not IReadOnlyDictionary<string, object?> a) return m.Value;
                var estilo = Figuras.AparenciaFigura.Ler(k => a.GetValueOrDefault(k)?.ToString()).Estilo();
                return estilo.Length == 0 ? m.Value : $"<div class=\"fig\" style=\"{estilo}\">";
            });
        }
        return new ResultadoRender(html, previaComAvisos ? [] : erros, refs)
        {
            Textos = textos?.Campos ?? new Dictionary<string, TextoDoModelo>(),
        };
    }

    static readonly Regex PrimeiroTextoDoModelo = new("data-texto-modelo=\"([^\"]+)\"", RegexOptions.CultureInvariant);
    const string ImagemDoMapa = "<img alt=\"Mapa de localização do lote na base municipal\"";

    /// <summary>A seção inteira é um único grupo editável. As classes se repetem nas tabelas para o paginador
    /// reconhecer também as continuações. O texto do analista substitui os dois quadros, sem renumerar o modelo.</summary>
    static string PrepararEdificacoes(string fonte, bool substituir)
    {
        const string abertura = "<!--sem-slot-->{% if localizacao.edificacoes %}";
        var inicio = fonte.IndexOf(abertura, StringComparison.Ordinal);
        if (inicio < 0) return fonte;
        inicio += abertura.Length;
        var fim = fonte.IndexOf("{% endif %}<!--/sem-slot-->", inicio, StringComparison.Ordinal);
        if (fim < 0) throw new MoldeErro("O modelo não fecha a seção de edificações existentes.");
        var bloco = substituir
            ? """<div class="sec edificacoes"><div><h2>EDIFICAÇÕES EXISTENTES</h2><p>{{ localizacao.edificacoes.texto }}</p></div></div>"""
            : fonte[inicio..fim]
                .Replace("<div class=\"sec\">", "<div class=\"sec edificacoes\">", StringComparison.Ordinal)
                .Replace("<table class=\"tb\">", "<table class=\"tb edificacoes\">", StringComparison.Ordinal)
                .Replace("<table class=\"lft bci-pares\">", "<table class=\"lft bci-pares edificacoes\">", StringComparison.Ordinal);
        return fonte[..inicio] + bloco + fonte[fim..];
    }

    /// <summary>Na tela de edição (28/11/2026, janela do mapa): a imagem do mapa leva a chave do primeiro texto do bloco da localização,
    /// para o clique nela abrir a janela da localização (como o clique nos textos do bloco). O impresso não muda.</summary>
    internal static string MarcarMapaDaLocalizacao(string html)
    {
        var bloco = html.IndexOf("<div class=\"locblk", StringComparison.Ordinal);
        if (bloco < 0) return html;
        var img = html.IndexOf(ImagemDoMapa, bloco, StringComparison.Ordinal);
        if (img < 0) return html;
        var chave = PrimeiroTextoDoModelo.Match(html, bloco, img - bloco);
        if (!chave.Success) return html;
        return html.Insert(img + "<img".Length, " data-texto-modelo=\"" + chave.Groups[1].Value + "\"");
    }

    internal static void AplicarCamposOcultos(Dictionary<string, object?> dados)
    {
        if (Dados.Obter(dados, "_campos_ocultos") is not List<object?> caminhos) return;
        foreach (var caminho in caminhos.OfType<string>())
        {
            var partes = caminho.Split('/');
            object? no = dados;
            for (var i = 0; i < partes.Length; i++)
            {
                var ultimo = i == partes.Length - 1;
                if (no is Dictionary<string, object?> objeto && objeto.TryGetValue(partes[i], out var filho))
                {
                    if (ultimo && filho is string) objeto[partes[i]] = "";
                    no = filho;
                }
                else if (no is List<object?> lista && int.TryParse(partes[i], out var indice) && indice >= 0 && indice < lista.Count)
                {
                    no = lista[indice];
                    if (ultimo && no is string) lista[indice] = "";
                }
                else break;
                if (ultimo && no is Dictionary<string, object?> oculto) oculto["_oculto_na_revisao"] = true;
            }
        }
    }

    // A situação técnica original fica nos dados. O gerador do kit usa a apresentação na tabela impressa.
    private static void AplicarApresentacao(Dictionary<string, object?> contexto, string grupo, string chave)
    {
        var tabela = Dados.Obter(contexto, grupo);
        if (!PythonTexto.Verdadeiro(tabela)) return;
        var linhas = Dados.Lista(Dados.Obter(tabela, chave, new List<object?>()));
        for (var i = 0; i < linhas.Count; i++)
        {
            var apresentacao = Dados.Obter(linhas[i], "apresentacao");
            var linha = new Dictionary<string, object?>(Dados.Dict(linhas[i]));
            // Um nome de ícone enviado fora do catálogo não deve invalidar a tabela inteira.
            if (Dados.Obter(linha, "icone") is not string { Length: > 0 } icone)
                linha["icone"] = grupo == "iluminacao" ? "bed" : "plot";
            else if (!Icones.Ic.ContainsKey(icone))
                linha["icone"] = grupo == "iluminacao" ? "sun" : "plot";
            linhas[i] = linha;
            if (!PythonTexto.Verdadeiro(apresentacao)) continue;
            var situacao = Dados.Obter(apresentacao, "situacao") as string;
            if (grupo == "iluminacao" && Equals(Dados.Obter(linha, "situacao"), "DIVERGENCIA") &&
                (situacao == "DECISAO_DO_ANALISTA" || Equals(Dados.Obter(apresentacao, "situacao_adicional"), "DECISAO_DO_ANALISTA")))
                linha["situacao_adicional"] = "DECISAO_DO_ANALISTA";
            else if (!string.IsNullOrEmpty(situacao))
                linha["situacao"] = situacao;
            if (Dados.Obter(apresentacao, "nota") is string { Length: > 0 } nota)
            {
                if (grupo == "indices")
                    linha["texto"] = Dados.Obter(linha, "texto") is string { Length: > 0 } texto && texto != nota ? texto + " " + nota : nota;
                else
                {
                    var textos = Dados.Lista(Dados.Obter(linha, "textos", new List<object?>())).Where(t => !Equals(t, nota)).ToList();
                    textos.Insert(0, nota);
                    linha["textos"] = textos;
                }
            }
        }
        contexto[grupo] = new Dictionary<string, object?>(Dados.Dict(tabela)) { [chave] = linhas };
    }

    /// <summary><c>Path.read_text()</c> do Python converte \r\n e \r em \n; o gerador do kit lê o molde e o CSS assim.</summary>
    internal static string NovasLinhas(string s) => s.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');

    private static Seguro DataUriImagem(byte[] imagem) =>
        new("data:" + CaminhoImagem.MimePelaAssinatura(imagem) + ";base64," + Convert.ToBase64String(imagem));

    private static byte[] LerImagem(string baseDir, object? imagem, bool estrito, long? limite = null)
    {
        var rel = imagem as string ?? throw new MoldeErro("unsupported operand type(s) for /: 'PosixPath' and '" + PythonTexto.NomeTipo(imagem) + "'");
        // A conferência já recusou um caminho inaceitável; esta é a segunda barreira (nunca lê fora do permitido).
        var caminho = CaminhoImagem.Resolver(baseDir, rel, estrito) ?? throw new MoldeErro("caminho de imagem recusado: " + rel);
        if (!CaminhoImagem.ExtensaoPermitida(rel)) throw new MoldeErro("imagem em formato não aceito: " + rel);
        using var origem = File.OpenRead(caminho);
        if (origem.Length > (limite ?? ImagemDoRelatorio.LimiteBytes)) throw new ImagemInvalida("Imagem maior que o limite do relatório: " + rel);
        var bytes = GC.AllocateUninitializedArray<byte>(checked((int)origem.Length));
        origem.ReadExactly(bytes);
        if (!ImagemDoRelatorio.Valida(bytes)) throw new ImagemInvalida("Imagem inválida, incompleta ou com dimensões excessivas: " + rel);
        return bytes;
    }

    private static string IdOu(object? item, int i, string prefixo)
    {
        var id = item is IReadOnlyDictionary<string, object?> dic ? Dados.Obter(dic, "id") : null;
        return PythonTexto.Verdadeiro(id) ? Dados.Txt(id) : prefixo + (i + 1).ToString(System.Globalization.CultureInfo.InvariantCulture);
    }

    private static List<RefElemento> MontarRefs(string html, List<object?> itens, List<object?> figuras)
    {
        var refs = new List<RefElemento>();
        for (var i = 0; i < itens.Count; i++) refs.Add(new RefElemento(".card", i, IdOu(itens[i], i, "item-"), null));
        var idsFiguras = new HashSet<string>(StringComparer.Ordinal);
        for (var i = 0; i < figuras.Count; i++)
        {
            var id = IdFigura.Registrar(Dados.Obter(figuras[i], "id") as string, i, idsFiguras);
            refs.Add(new RefElemento(".fig", i, id, null));
        }
        var n = 0;
        foreach (Match s in Secao.Matches(html))
        {
            var rotulo = Regex.Replace(s.Groups[1].Value, "</?pmvni-texto[^>]*>", "", RegexOptions.CultureInvariant);
            var chave = Regex.Match(s.Groups[1].Value, "<pmvni-texto data-texto-modelo=\"([^\"]+)\"", RegexOptions.CultureInvariant);
            refs.Add(new RefElemento(".sec", n, "secao-" + (n + 1).ToString(System.Globalization.CultureInfo.InvariantCulture), System.Net.WebUtility.HtmlDecode(rotulo))
            {
                ChaveDoModelo = chave.Success ? System.Net.WebUtility.HtmlDecode(chave.Groups[1].Value) : null
            });
            n++;
        }
        return refs;
    }
}
