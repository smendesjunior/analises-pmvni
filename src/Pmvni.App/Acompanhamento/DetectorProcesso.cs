using System.Text.RegularExpressions;
using Pmvni.Acompanhamento;
using Pmvni.Revisao;
using UglyToad.PdfPig;
using UglyToad.PdfPig.DocumentLayoutAnalysis.TextExtractor;

namespace Pmvni.App;

/// <summary>Procura o local, o autor do projeto e a inscrição imobiliária de um processo nos arquivos que o editor já conhece (2026-11-17;
/// inscrição em 2026-12-06), nesta ordem:
/// 1) o relatório analisado mais recente (.rpmvni ou dados*.json da IA: capa com LOCALIZAÇÃO e AUTORIA, inscrição da localização);
/// 2) a consulta QGIS do processo (EVIDENCIA_QGIS.json, gis_consulta.json…: a inscrição do lote);
/// 3) o PDF do BCI que o editor grava em DOCUMENTOS ("BCI - FULANO - 01011180077002.PDF");
/// 4) o carimbo das pranchas em PDF da pasta PROJETO ("AUTOR DO PROJETO:", "ENDEREÇO:", "INSCRIÇÃO IMOBILIÁRIA:"…).
/// Achada a inscrição, o endereço vem do cadastro da base QGIS (vale mais que o local escrito no relatório ou na prancha).
/// Só lê. Sem UI: roda fora da thread da janela.</summary>
static class DetectorProcesso
{
    const long LimiteJson = 30L * 1024 * 1024;
    const long LimitePdf = 80L * 1024 * 1024;
    static readonly HashSet<string> NomesConsulta = new(StringComparer.OrdinalIgnoreCase)
        { "EVIDENCIA_QGIS.json", "gis_consulta.json", "cadastro_consulta.json", "consulta_qgis.json" };

    public static Descoberta Descobrir(Processo p, Pmvni.Imoveis.BaseQgis? baseQgis, CancellationToken ct = default)
    {
        DetalheProcesso detalhe;
        try { detalhe = Processos.Detalhar(p, ct); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return Descoberta.Nada; }

        var d = Descoberta.Nada;
        foreach (var r in detalhe.Relatorios)
        {
            ct.ThrowIfCancellationRequested();
            if (d.Completa) break;
            try
            {
                byte[] json;
                if (r.Tipo == TipoRelatorio.Pacote) json = Pacote.Ler(r.Caminho).Conteudo.Recebido;
                else
                {
                    if (LerJson(r.Caminho, ct) is not { } dados) continue;
                    json = dados;
                }
                d = d.Completar(DadosDoProcesso.DaCapa(json, "relatório " + Path.GetFileName(r.Caminho)));
            }
            catch (Exception e) when (e is not (OutOfMemoryException or OperationCanceledException)) { }
        }

        if (string.IsNullOrWhiteSpace(d.Inscricao) && Inscricao(p.Pasta, ct) is { } insc)
            d = d.Completar(new Descoberta(null, null, null, null, insc, "consulta QGIS"));
        if (string.IsNullOrWhiteSpace(d.Inscricao) && InscricaoDoBci(detalhe.Documentos, ct) is { } bci)
            d = d.Completar(new Descoberta(null, null, null, null, bci.Inscricao, "BCI " + bci.Arquivo));

        if (!d.Completa)
            foreach (var pdf in detalhe.Projeto.Where(a => a.Caminho.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase) &&
                         a.Tamanho <= LimitePdf && Processos.PecaAtual(a))
                         .OrderByDescending(a => a.AlteradoUtc).Take(5))
            {
                ct.ThrowIfCancellationRequested();
                if (d.Completa) break;
                d = d.Completar(DoCarimbo(pdf.Caminho));
            }

        ct.ThrowIfCancellationRequested();
        // Com a inscrição, o endereço é o do cadastro.
        if (!string.IsNullOrWhiteSpace(d.Inscricao) && baseQgis is not null && EnderecoDoCadastro(baseQgis, d.Inscricao) is { } endereco)
            d = d with { Local = endereco, FonteLocal = $"cadastro imobiliário (inscrição {DadosDoProcesso.InscricaoParaPlanilha(d.Inscricao)})" };
        return d;
    }

    /// <summary>O endereço do cadastro para a inscrição (14 algarismos, ou os 11 do terreno): "Rua X, 120, Bairro"; null se não achar ou se o
    /// terreno tiver endereços diferentes.</summary>
    public static string? EnderecoDoCadastro(Pmvni.Imoveis.BaseQgis baseQgis, string inscricao)
    {
        var n = Pmvni.Imoveis.Inscricoes.Normalizar(inscricao) ?? string.Concat(inscricao.Where(char.IsAsciiDigit));
        if (n.Length < 11) return null;
        // Se houver endereços distintos, o cadastro pede conferência. Não assumir o primeiro.
        return baseQgis.Cadastro.EnderecoDaInscricao(n);
    }

    /// <summary>Chave única para preencher a planilha. Um valor nulo identifica duas pastas diferentes com o mesmo protocolo.</summary>
    internal static IReadOnlyDictionary<(int Numero, int Ano), Processo?> IndexarPastas(IEnumerable<Processo> pastas, CancellationToken ct = default)
    {
        var indice = new Dictionary<(int, int), Processo?>(pastas.TryGetNonEnumeratedCount(out int total) ? total : 0);
        foreach (var pasta in pastas)
        {
            ct.ThrowIfCancellationRequested();
            if (pasta.Numero is not { } n || pasta.Ano is not { } ano) continue;
            if (!indice.TryAdd((n, ano), pasta) && indice[(n, ano)] is { } anterior &&
                !string.Equals(pasta.Pasta, anterior.Pasta, StringComparison.OrdinalIgnoreCase)) indice[(n, ano)] = null;
        }
        return indice;
    }

    /// <summary>Uma única inscrição entre os documentos legíveis mais recentes, sem desempate pela ordem da pasta.</summary>
    static (string Inscricao, string Arquivo)? MaisRecente(IEnumerable<ArquivoEncontrado> arquivos, Func<ArquivoEncontrado, string?> ler,
        CancellationToken ct)
    {
        (string Inscricao, string Arquivo)? resultado = null;
        DateTime? data = null;
        foreach (var f in arquivos.OrderByDescending(a => a.AlteradoUtc))
        {
            ct.ThrowIfCancellationRequested();
            if (data is not null && data != f.AlteradoUtc) break;
            string? inscricao;
            try { inscricao = ler(f); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { continue; }
            if (inscricao is null) continue;
            if (resultado is { } anterior && anterior.Inscricao != inscricao) return null;
            data = f.AlteradoUtc;
            resultado ??= (inscricao, Path.GetFileName(f.Caminho));
        }
        return resultado;
    }

    // Reutiliza a enumeração já feita em Detalhar, inclusive a verificação de atalhos e junções.
    static (string Inscricao, string Arquivo)? InscricaoDoBci(IReadOnlyList<ArquivoEncontrado> documentos, CancellationToken ct) =>
        MaisRecente(documentos.Where(a => a.Caminho.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase)
            && Path.GetFileName(a.Caminho).StartsWith("BCI", StringComparison.OrdinalIgnoreCase) && Processos.PecaAtual(a)),
            a => DadosDoProcesso.InscricaoDoBci(a.Caminho), ct);

    /// <summary>A inscrição do lote da consulta QGIS mais recente da pasta do processo (até 3 níveis).</summary>
    internal static string? Inscricao(string pasta, CancellationToken ct = default)
    {
        var arquivos = Processos.ConsultasDoProcesso(pasta, NomesConsulta, ct);
        return MaisRecente(arquivos.Where(f => f.Tamanho <= LimiteJson), f =>
            LerJson(f.Caminho, ct) is { } json ? DadosDoProcesso.InscricaoDaConsulta(json) : null, ct)?.Inscricao;
    }

    static byte[]? LerJson(string arquivo, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        using var f = new FileStream(arquivo, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete, 81920, FileOptions.SequentialScan);
        var tamanho = f.Length;
        if (tamanho is <= 0 or > LimiteJson) return null;
        var bytes = new byte[(int)tamanho];
        for (int pos = 0; pos < bytes.Length;)
        {
            ct.ThrowIfCancellationRequested();
            int lido = f.Read(bytes, pos, Math.Min(81920, bytes.Length - pos));
            if (lido == 0) return null;
            pos += lido;
        }
        return bytes;
    }

    static readonly Regex RotuloAutor = new(@"^(?:(?<projeto>AUTOR(?:IA|A)?|PROJETISTA)|RESPONS[ÁA]VEL\s+T[ÉE]CNIC[OA]|PROFISSIONAL\s+RESPONS[ÁA]VEL)(?:\s+(?:ARQUITET[ÔO]NICO|ESTRUTURAL|(?<projeto>(?:DO|PELO)\s+PROJETO)|(?<execucao>(?:DA|PELA)\s+(?:OBRA|EXECU[ÇC][ÃA]O))|T[ÉE]CNIC[OA]))*\b\s*[:\-–—]?\s*(?<v>.*)$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    static readonly Regex RotuloLocal = new(@"^(?:ENDERE[ÇC]O(?:\s+DA\s+OBRA)?|LOCAL(?:\s+DA\s+OBRA)?|LOCALIZA[ÇC][ÃA]O|LOGRADOURO)\b\s*[:\-–]\s*(?<v>.+)$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    static readonly Regex Registro = new(@"\s*[-–,]?\s*\b(?:CAU|CREA|RRT|ART|REGISTRO)\b.*$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>O carimbo da primeira página da prancha: o texto depois de "AUTOR DO PROJETO" (ou na linha de baixo) e o "ENDEREÇO:".</summary>
    internal static Descoberta DoCarimbo(string pdf)
    {
        try
        {
            using var doc = PdfDocument.Open(pdf);
            if (doc.NumberOfPages == 0) return Descoberta.Nada;
            var texto = ContentOrderTextExtractor.GetText(doc.GetPage(1));
            return DoTexto(texto, "prancha " + Path.GetFileName(pdf));
        }
        catch (Exception e) when (e is not OutOfMemoryException) { return Descoberta.Nada; }
    }

    internal static Descoberta DoTexto(string texto, string fonte)
    {
        var linhas = texto.ReplaceLineEndings("\n").Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).ToList();
        string? autor = null, local = null;
        int melhor = 0;
        bool divergente = false;
        for (var i = 0; i < linhas.Count; i++)
        {
            if (RotuloAutor.Match(linhas[i]) is { Success: true } ma && !ma.Groups["execucao"].Success)
            {
                var v = Registro.Replace(ma.Groups["v"].Value, "").Trim(' ', ':', '-', '–', '—');
                if (v.Length == 0 && i + 1 < linhas.Count) v = Registro.Replace(linhas[i + 1], "").Trim(' ', ':', '-', '–', '—');
                if (NomeValido(v) && DadosDoProcesso.ValorIdentificado(v))
                {
                    int prioridade = ma.Groups["projeto"].Success ? 2 : 1;
                    if (prioridade > melhor) { autor = v; melhor = prioridade; divergente = false; }
                    else if (prioridade == melhor && Planilha.Normal(autor) != Planilha.Normal(v)) divergente = true;
                }
            }
            if (local is null && RotuloLocal.Match(linhas[i]) is { Success: true } ml)
            {
                var v = ml.Groups["v"].Value.Trim(' ', ':', '-', '–');
                if (v.Length >= 6 && v.Length <= 120 && v.Any(char.IsLetter) && DadosDoProcesso.ValorIdentificado(v)) local = v;
            }
        }
        if (divergente) autor = null;
        var inscricao = DadosDoProcesso.InscricaoNoTexto(texto);
        return new Descoberta(local, local is null ? null : fonte, autor, autor is null ? null : fonte, inscricao, inscricao is null ? null : fonte);
    }

    static bool NomeValido(string v)
    {
        if (v.Length is < 5 or > 70 || !v.Contains(' ') || v.Contains(':') || v.Any(char.IsDigit) ||
            v.Count(char.IsLetter) < 5 || RotuloAutor.IsMatch(v)) return false;
        var n = Planilha.Normal(v);
        return n is not ("endereco da obra" or "local da obra" or "inscricao imobiliaria" or "nome do proprietario" or
            "dados do projeto" or "area construida" or "nome do profissional") && !n.StartsWith("projeto ", StringComparison.Ordinal);
    }
}
