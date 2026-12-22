using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Pmvni.Composicao.Kit;

namespace Pmvni.Revisao;

public sealed record TransicaoDeSituacao(string Original, string Final, int Quantidade);

/// <summary>Cada tema conta uma vez por relatório, mesmo aparecendo em vários itens ou grupos.</summary>
public sealed record ReincidenciaDoTema(string Id, int Relatorios, int Reclassificados);

/// <summary>O que se conserva de uma emissão para a estatística. A chave é o hash do original, estável nas reemissões.
/// Os únicos textos permitidos são códigos do catálogo e de situação.</summary>
public sealed record RevisaoHistorica(string Relatorio, DateTimeOffset Em, bool Rascunho, int ExigenciasVinculadas, int ExigenciasManuais,
    int Mantidos, int Editados, int Retirados, int Acrescentados, int RedacoesAlteradas, int VerificacoesAlteradas, int ProvidenciasAlteradas,
    int ReclassificadosSemVerificacao, IReadOnlyList<TransicaoDeSituacao> Transicoes, IReadOnlyList<string> Temas, IReadOnlyList<string> TemasReclassificados,
    int VerificacoesOcultadas, int ProvidenciasOcultadas);

/// <summary>Recibos conta os de correção. Ignorados inclui os sem comprovação suficiente, as cópias e as emissões substituídas.
/// Falhas conta problemas de leitura ou de formato. O acervo não contém caminhos nem dados da capa.</summary>
public sealed record AcervoDeRevisoes(IReadOnlyList<RevisaoHistorica> Relatorios, int Pacotes, int Recibos, int Ignorados, int Falhas, DateTimeOffset? ImportadoEm)
{
    public static AcervoDeRevisoes Vazio { get; } = new([], 0, 0, 0, 0, null);
}

/// <summary>O destino dos itens originais é exclusivo. Alterações de redação e de situação podem coincidir no mesmo item.
/// "Alteradas" inclui os campos ocultados, conforme o veredito do Editor. Os pacotes permitem separar o que foi ocultado do que
/// teve a redação revista. Essa distinção, os rascunhos e as exigências referem-se apenas aos históricos com despacho conferido.</summary>
public sealed record ResumoDasRevisoes(int Relatorios, int Historicos, int Rascunhos, int Gerados, int Mantidos, int Editados, int Retirados,
    int Acrescentados, int Reclassificados, int RedacoesAlteradas, int VerificacoesAlteradas, int ProvidenciasAlteradas, int ExigenciasVinculadas,
    int ExigenciasManuais, int ReclassificadosSemVerificacao, IReadOnlyList<TransicaoDeSituacao> Transicoes, IReadOnlyList<ReincidenciaDoTema> Reincidencias,
    int VerificacoesReescritasHistoricas, int VerificacoesOcultadasHistoricas, int ProvidenciasReescritasHistoricas, int ProvidenciasOcultadasHistoricas);

/// <summary>Leitura explícita do acervo. Nunca escreve na árvore dos processos, cria veredito ou fornece uma lição à IA.</summary>
public static class HistoricoDasRevisoes
{
    const int MaximoRecibo = 2 * 1024 * 1024, MaximoAcervo = 32 * 1024 * 1024;
    const string Nome = "historico-revisoes-v1.json";
    static readonly JsonSerializerOptions Opcoes = new()
    {
        AllowDuplicateProperties = false, UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        RespectNullableAnnotations = true, RespectRequiredConstructorParameters = true,
    };

    static bool Chave(string? s) => s is { Length: 64 } && s.All(char.IsAsciiHexDigitLower);

    static bool Ilegivel(Exception e) => e is IOException or UnauthorizedAccessException or InvalidDataException or PacoteInvalidoException
        or JsonException or InvalidOperationException or ArgumentException or NotSupportedException or FormatException or OverflowException or KeyNotFoundException;

    /// <summary>Leitura síncrona, para Task.Run. Cancelar interrompe a operação sem guardar um resultado parcial.</summary>
    public static AcervoDeRevisoes LerAcervo(string raizProcessos, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(raizProcessos);
        ct.ThrowIfCancellationRequested();
        if (Processos.EhLink(raizProcessos)) return AcervoDeRevisoes.Vazio with { Falhas = 1 };
        var processos = Processos.Listar(raizProcessos, ct);
        var leitura = new LeituraDoAcervo(ct) { Falhas = processos.Avisos.Count };
        foreach (var p in processos.Itens)
        {
            ct.ThrowIfCancellationRequested();
            leitura.LerProcesso(p.Pasta);
        }
        ct.ThrowIfCancellationRequested();
        return leitura.Concluir();
    }

    sealed record Exportacao(string Pasta, string Pacote, DateTimeOffset Em, bool Rascunho, string Pdf);
    sealed record Correcao(string Pasta, string Pacote, DateTimeOffset Em, string Pdf, string Docx,
        IReadOnlyDictionary<string, string> Exigencias, int? Historico);

    sealed class LeituraDoAcervo(CancellationToken ct)
    {
        int pacotes, recibos;
        public int Falhas { get; set; }
        readonly Dictionary<string, RevisaoHistorica> relatorios = new(StringComparer.Ordinal);
        readonly HashSet<string> ambiguos = new(StringComparer.Ordinal);

        public AcervoDeRevisoes Concluir()
        {
            var lista = relatorios.Values.Where(r => !ambiguos.Contains(r.Relatorio)).OrderBy(r => r.Relatorio, StringComparer.Ordinal).ToArray();
            return new(lista, pacotes, recibos, recibos - lista.Length, Falhas, DateTimeOffset.UtcNow);
        }

        // Pacotes na raiz do processo ou nas pastas de etapa. Não percorre as árvores de anexos.
        // Nunca abre um caminho fornecido pelo recibo, mesmo que o PDF, DOCX ou pacote tenha mudado de nome.
        List<FileInfo> ArquivosDoProcesso(string pasta)
        {
            var arquivos = new List<FileInfo>();
            void Listar(string caminho, bool raiz)
            {
                try
                {
                    foreach (var entrada in new DirectoryInfo(caminho).EnumerateFileSystemInfos())
                    {
                        ct.ThrowIfCancellationRequested();
                        if ((entrada.Attributes & FileAttributes.ReparsePoint) != 0 && Processos.EhLink(entrada.FullName)) continue;
                        if (entrada is DirectoryInfo && raiz && (Etapas.ComData.IsMatch(entrada.Name) || Etapas.PastaDeRelatorio(entrada.FullName)))
                            Listar(entrada.FullName, false);
                        else if (entrada is FileInfo f && (EhRecibo(f) || f.Extension.ToLowerInvariant() is ".rpmvni" or ".docx" or ".pdf")) arquivos.Add(f);
                    }
                }
                catch (Exception e) when (Ilegivel(e)) { Falhas++; }
            }
            Listar(pasta, true);
            return arquivos;
        }

        (List<Exportacao>, List<Correcao>) LerRecibos(IEnumerable<FileInfo> arquivos)
        {
            var exportacoes = new List<Exportacao>();
            var correcoes = new List<Correcao>();
            foreach (var f in arquivos.Where(EhRecibo))
            {
                ct.ThrowIfCancellationRequested();
                try
                {
                    using var fs = EstadoDisco.Abrir(f.FullName);
                    if (fs.Length > MaximoRecibo) { Falhas++; continue; }
                    var o = JsonNode.Parse(fs, documentOptions: new() { MaxDepth = 32, AllowDuplicateProperties = false })?.AsObject();
                    if (o is null) { Falhas++; continue; }
                    var tipo = o["tipo"]?.GetValue<string>();
                    if (tipo is not (null or "correcao")) continue;
                    if (tipo is not null) recibos++;
                    if (o["recibo_versao"]?.GetValue<int>() != ReciboDespacho.Versao ||
                        !DateTimeOffset.TryParseExact(o["gerado_em"]?.GetValue<string>(), "yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture,
                            DateTimeStyles.AssumeUniversal, out var em)) { Falhas++; continue; }

                    if (tipo is null)
                    {
                        var sha = Hash(o["sha256_pacote"]);
                        if (sha is not null && o["rascunho"] is JsonValue v && v.TryGetValue<bool>(out var rascunho)
                            && Hash(o["sha256_pdf"]) is { } pdf)
                            exportacoes.Add(new(f.DirectoryName!, sha, em, rascunho, pdf));
                    }
                    else if (Hash(o["relatorio"]?["sha256_pacote"]) is { } pacote && Hash(o["pdf"]?["sha256"]) is { } pdf
                        && Hash(o["docx"]?["sha256"]) is { } docx && o["docx"]?["validacao"]?.GetValue<string>() == "OK"
                        && LerExigencias(o["exigencias"]) is { } exigencias)
                        correcoes.Add(new(f.DirectoryName!, pacote, em, pdf, docx, exigencias, o["relatorio"]?["historico_n"]?.GetValue<int>()));
                }
                catch (Exception e) when (Ilegivel(e)) { Falhas++; }
            }
            return (exportacoes, correcoes);
        }

        // Descarta o restante do recibo imediatamente. Só precisa da situação de cada item para confrontar com o pacote.
        IReadOnlyDictionary<string, string>? LerExigencias(JsonNode? no)
        {
            if (no is not JsonArray { Count: > 0 } lista) return null;
            var itens = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var e in lista)
            {
                ct.ThrowIfCancellationRequested();
                if (e?["item"]?.GetValue<string>() is not { Length: > 0 } id || e["situacao"]?.GetValue<string>() is not { } situacao
                    || !itens.TryAdd(id, situacao)) return null;
                if (id.StartsWith("manual-", StringComparison.Ordinal)
                    && (string.IsNullOrWhiteSpace(id[7..]) || situacao is not ("NAO ATENDE" or "NAO_ATENDE"))) return null;
            }
            return itens;
        }

        public void LerProcesso(string pasta)
        {
            var arquivos = ArquivosDoProcesso(pasta);
            var (exportacoes, correcoes) = LerRecibos(arquivos);
            var hashes = new Dictionary<string, string?>(StringComparer.Ordinal);
            bool Confere(string diretorio, string extensao, string sha)
            {
                foreach (var f in arquivos)
                {
                    ct.ThrowIfCancellationRequested();
                    if (f.DirectoryName != diretorio || !f.Extension.Equals(extensao, StringComparison.OrdinalIgnoreCase)) continue;
                    if (!hashes.TryGetValue(f.FullName, out var hash))
                    {
                        try { hash = EstadoDisco.Ler(f.FullName, ct).Sha256; }
                        catch (Exception e) when (Ilegivel(e)) { Falhas++; hash = null; }
                        hashes[f.FullName] = hash;
                    }
                    if (hash == sha) return true;
                }
                return false;
            }

            // Só abre PDFs e DOCX de uma cadeia com pacote e dois recibos. Um mesmo pacote pode ter sido copiado para
            // outra etapa. Reúna as exportações antes de escolher a que já existia ao emitir cada despacho.
            var referencias = correcoes.Select(d => d.Pacote).ToHashSet(StringComparer.Ordinal);
            var candidatas = exportacoes.Where(r => referencias.Contains(r.Pacote)).ToLookup(r => r.Pasta, StringComparer.Ordinal);
            var copias = new List<(FileInfo Arquivo, string Sha)>();
            foreach (var f in arquivos.Where(f => f.Extension.Equals(".rpmvni", StringComparison.OrdinalIgnoreCase)))
            {
                ct.ThrowIfCancellationRequested();
                pacotes++;
                if (!candidatas.Contains(f.DirectoryName!)) continue;
                try
                {
                    var sha = EstadoDisco.Ler(f.FullName, ct).Sha256;
                    if (candidatas[f.DirectoryName!].Any(r => r.Pacote == sha)) copias.Add((f, sha));
                }
                catch (Exception e) when (Ilegivel(e)) { Falhas++; }
            }

            foreach (var grupo in copias.GroupBy(c => c.Sha, StringComparer.Ordinal))
            {
                ct.ThrowIfCancellationRequested();
                try
                {
                    var sha = grupo.Key;
                    var pastas = grupo.Select(c => c.Arquivo.DirectoryName!).Distinct(StringComparer.Ordinal);
                    var recibosPdf = pastas.SelectMany(p => candidatas[p]).Where(r => r.Pacote == sha && Confere(r.Pasta, ".pdf", r.Pdf))
                        .OrderByDescending(r => r.Em).ToList();
                    if (recibosPdf.Count == 0) continue;
                    var aberto = Pacote.Ler(grupo.First().Arquivo.FullName, completarMapa: false);
                    ct.ThrowIfCancellationRequested();
                    if (aberto.SomenteLeitura || aberto.Disco.Sha256 != sha || !OriginalConfere(aberto.Conteudo)) { Falhas++; continue; }
                    foreach (var d in correcoes.Where(d => d.Pacote == sha))
                    {
                        ct.ThrowIfCancellationRequested();
                        try
                        {
                            var pdf = recibosPdf.FirstOrDefault(r => r.Em <= d.Em);
                            if (pdf is null || recibosPdf.Any(r => r.Em == pdf.Em && r.Rascunho != pdf.Rascunho)) continue;
                            if (!Confere(d.Pasta, ".pdf", d.Pdf) || !Confere(d.Pasta, ".docx", d.Docx)) continue;
                            Incluir(aberto.Conteudo, d, pdf.Rascunho);
                        }
                        catch (Exception e) when (Ilegivel(e)) { Falhas++; }
                    }
                }
                catch (Exception e) when (Ilegivel(e)) { Falhas++; }
            }
        }

        static bool EhRecibo(FileInfo f) => f.Name.EndsWith(NomesDespacho.ExtensaoRecibo, StringComparison.OrdinalIgnoreCase);

        static string? Hash(JsonNode? no)
        {
            var s = no?.GetValue<string>().ToLowerInvariant();
            return Chave(s) ? s : null;
        }

        // O manifesto verifica os bytes de cada parte. Para medir uma revisão, a base de comparação do projeto precisa
        // ser o que veio no recebido.json, com a mesma conversão de citações que o importador fez.
        bool OriginalConfere(ConteudoPacote c)
        {
            var itens = c.Projeto.Itens.Where(i => !i.Criado).OrderBy(i => i.NumeroOriginal).ToArray();
            if (JsonFiel.Ler(c.Recebido)["itens"] is not JsonArray originais || originais.Count != itens.Length) return false;
            var ids = itens.Select(i => i.Id).ToArray();
            for (var n = 0; n < itens.Length; n++)
            {
                ct.ThrowIfCancellationRequested();
                var item = itens[n];
                if (item.NumeroOriginal != n + 1 || originais[n] is not JsonObject o || !JsonNode.DeepEquals(o["id"], item.Outros["id"])
                    || !JsonNode.DeepEquals(o["situacao"], item.Situacao.Original)
                    || !Situacoes.SitItem.Contains(o["situacao"]?.GetValue<string>() ?? "")
                    || item.Situacao.Revisada is { } nova && !Situacoes.SitItem.Contains(nova)) return false;
                foreach (var campo in Campos.Editaveis)
                {
                    var existe = item.Campos.TryGetValue(campo, out var valor) && !valor.Ausente;
                    if (existe != o.ContainsKey(campo)) return false;
                    if (!existe) continue;
                    var recebido = o[campo];
                    if (recebido is JsonValue v && v.TryGetValue<string>(out var texto))
                    {
                        if (Citacoes.Converter(texto, ids).Texto != valor!.Original?.GetValue<string>()) return false;
                    }
                    else if (!JsonNode.DeepEquals(recebido, valor!.Original)) return false;
                }
            }
            return true;
        }

        void Incluir(ConteudoPacote c, Correcao d, bool rascunho)
        {
            if (d.Historico is { } n && n != c.Historico.Count) return;
            var incluidos = c.Projeto.Itens.Where(i => i.Incluido).ToDictionary(i => i.Id, StringComparer.Ordinal);
            var vinculados = new HashSet<string>(StringComparer.Ordinal);
            foreach (var (id, situacao) in d.Exigencias)
            {
                ct.ThrowIfCancellationRequested();
                if (id.StartsWith("manual-", StringComparison.Ordinal)) continue;
                if (!incluidos.TryGetValue(id, out var it) || situacao != (it.Situacao.Revisada ?? it.Situacao.Original?.ToString())) return;
                vinculados.Add(id);
            }
            var v = VereditoDoAnalista.Calcular(c, d.Em, despacho: new ExigenciasDoDespacho("correcao", vinculados));
            var atual = Reduzir(v, c.Projeto) with
            {
                Rascunho = rascunho, ExigenciasVinculadas = vinculados.Count, ExigenciasManuais = d.Exigencias.Count - vinculados.Count
            };
            if (relatorios.TryGetValue(v.Relatorio, out var anterior))
            {
                if (anterior.Em > atual.Em) return;
                if (anterior.Em == atual.Em)
                {
                    // Duas emissões incompatíveis no mesmo segundo não têm ordem confiável.
                    if (JsonSerializer.Serialize(anterior, Opcoes) != JsonSerializer.Serialize(atual, Opcoes)) ambiguos.Add(v.Relatorio);
                    return;
                }
            }
            ambiguos.Remove(v.Relatorio);
            relatorios[v.Relatorio] = atual;
        }
    }

    static RevisaoHistorica Reduzir(VereditoDoRelatorio v, Projeto? projeto = null)
    {
        var incluidos = v.Itens.Where(i => i.Destino is ItemDoVeredito.Mantido or ItemDoVeredito.Editado).ToArray();
        var mudaram = incluidos.Where(i => i.Reclassificado && i.SituacaoOriginal != i.SituacaoFinal
            && Situacoes.SitItem.Contains(i.SituacaoOriginal) && Situacoes.SitItem.Contains(i.SituacaoFinal)).ToArray();
        static string[] Temas(IEnumerable<ItemDoVeredito> itens) => itens.Select(i => i.Id).OfType<string>()
            .Where(id => TemasDaAnalise.GrupoDoId(id) is not null).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
        int Ocultados(string campo) => projeto is null ? 0
            : incluidos.Count(i => i.CamposAlterados.Contains(campo) && !TextosRevisados.CampoVisivel(projeto, i.Item, campo));
        return new(v.Relatorio, v.Em, false, 0, 0, incluidos.Count(i => i.Destino == ItemDoVeredito.Mantido),
            incluidos.Count(i => i.Destino == ItemDoVeredito.Editado), v.Itens.Count(i => i.Destino == ItemDoVeredito.Removido),
            v.Acrescentados.Count, incluidos.Count(i => i.CamposAlterados.Count != 0), incluidos.Count(i => i.CamposAlterados.Contains("verificacao")),
            incluidos.Count(i => i.CamposAlterados.Contains("providencia")),
            mudaram.Count(i => !i.CamposAlterados.Contains("verificacao") || projeto is not null && !TextosRevisados.CampoVisivel(projeto, i.Item, "verificacao")),
            Agrupar(mudaram.Select(i => new TransicaoDeSituacao(i.SituacaoOriginal, i.SituacaoFinal, 1))), Temas(incluidos), Temas(mudaram),
            Ocultados("verificacao"), Ocultados("providencia"));
    }

    static TransicaoDeSituacao[] Agrupar(IEnumerable<TransicaoDeSituacao> transicoes) =>
        transicoes.GroupBy(t => (t.Original, t.Final)).Select(g => new TransicaoDeSituacao(g.Key.Original, g.Key.Final, g.Sum(t => t.Quantidade)))
            .OrderByDescending(t => t.Quantidade).ThenBy(t => t.Original, StringComparer.Ordinal).ThenBy(t => t.Final, StringComparer.Ordinal).ToArray();

    /// <summary>Une por hash do original. Uma revisão posterior substitui a antiga sem apagar as contagens exclusivas do despacho.</summary>
    public static ResumoDasRevisoes Resumir(AcervoDeRevisoes acervo, IEnumerable<VereditoDoRelatorio> atuais)
    {
        ArgumentNullException.ThrowIfNull(acervo);
        ArgumentNullException.ThrowIfNull(atuais);
        var historicos = acervo.Relatorios;
        var unicos = historicos.ToDictionary(r => r.Relatorio, StringComparer.Ordinal);
        foreach (var v in atuais)
        {
            if (!Chave(v.Relatorio) || unicos.TryGetValue(v.Relatorio, out var anterior) && anterior.Em >= v.Em) continue;
            unicos[v.Relatorio] = Reduzir(v);
        }
        var lista = unicos.Values;
        var transicoes = Agrupar(lista.SelectMany(r => r.Transicoes));
        var reincidencias = lista.SelectMany(r => r.TemasReclassificados).GroupBy(id => id, StringComparer.Ordinal)
            .Where(g => g.Count() >= 2).Select(g => new ReincidenciaDoTema(g.Key, lista.Count(r => r.Temas.Contains(g.Key)), g.Count()))
            .OrderByDescending(g => g.Reclassificados).ThenBy(g => g.Id, StringComparer.Ordinal).ToArray();
        var mantidos = lista.Sum(r => r.Mantidos);
        var editados = lista.Sum(r => r.Editados);
        var retirados = lista.Sum(r => r.Retirados);
        return new(lista.Count, historicos.Count, historicos.Count(r => r.Rascunho), mantidos + editados + retirados, mantidos, editados,
            retirados, lista.Sum(r => r.Acrescentados), transicoes.Sum(t => t.Quantidade), lista.Sum(r => r.RedacoesAlteradas),
            lista.Sum(r => r.VerificacoesAlteradas), lista.Sum(r => r.ProvidenciasAlteradas), historicos.Sum(r => r.ExigenciasVinculadas),
            historicos.Sum(r => r.ExigenciasManuais), lista.Sum(r => r.ReclassificadosSemVerificacao), transicoes, reincidencias,
            historicos.Sum(r => r.VerificacoesAlteradas - r.VerificacoesOcultadas), historicos.Sum(r => r.VerificacoesOcultadas),
            historicos.Sum(r => r.ProvidenciasAlteradas - r.ProvidenciasOcultadas), historicos.Sum(r => r.ProvidenciasOcultadas));
    }

    static bool Valido(AcervoDeRevisoes a)
    {
        if (a.Relatorios is null || a.Pacotes < a.Relatorios.Count || a.Recibos < a.Relatorios.Count ||
            a.Ignorados != a.Recibos - a.Relatorios.Count || a.Falhas < 0 || (a.Relatorios.Count > 0 && a.ImportadoEm is null)) return false;
        var chaves = new HashSet<string>(StringComparer.Ordinal);
        long total = 0;
        foreach (var r in a.Relatorios)
        {
            if (r is null || !Chave(r.Relatorio) || !chaves.Add(r.Relatorio) || r.Mantidos < 0 || r.Editados < 0 || r.Retirados < 0
                || r.Acrescentados < 0 || r.RedacoesAlteradas < 0 || r.RedacoesAlteradas > r.Editados || r.ExigenciasManuais < 0
                || r.ExigenciasVinculadas < 0 || r.VerificacoesAlteradas < 0 || r.VerificacoesAlteradas > r.RedacoesAlteradas
                || r.ProvidenciasAlteradas < 0 || r.ProvidenciasAlteradas > r.RedacoesAlteradas || r.ReclassificadosSemVerificacao < 0
                || r.VerificacoesOcultadas < 0 || r.VerificacoesOcultadas > r.VerificacoesAlteradas
                || r.ProvidenciasOcultadas < 0 || r.ProvidenciasOcultadas > r.ProvidenciasAlteradas
                || r.Transicoes is null || r.Temas is null || r.TemasReclassificados is null) return false;
            if (r.Transicoes.Any(t => t is null || !Situacoes.SitItem.Contains(t.Original) || !Situacoes.SitItem.Contains(t.Final)
                || t.Original == t.Final || t.Quantidade <= 0)) return false;
            var reclassificados = r.Transicoes.Sum(t => (long)t.Quantidade);
            if (reclassificados > r.Editados || r.ReclassificadosSemVerificacao > reclassificados
                || r.Temas.Any(id => TemasDaAnalise.GrupoDoId(id) is null) || r.Temas.Distinct().Count() != r.Temas.Count
                || r.TemasReclassificados.Except(r.Temas).Any() || r.TemasReclassificados.Distinct().Count() != r.TemasReclassificados.Count
                || r.TemasReclassificados.Count > reclassificados) return false;
            total += (long)r.Mantidos + r.Editados + r.Retirados + r.Acrescentados + r.ExigenciasVinculadas + r.ExigenciasManuais;
            if (total > int.MaxValue) return false;
        }
        return true;
    }

    static string Arquivo(string raizDados)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(raizDados);
        var pasta = Path.Combine(raizDados, ArmazemDeVereditos.NomeDaPasta);
        var destino = Path.Combine(pasta, Nome);
        if (Processos.EhLink(raizDados) || Processos.EhLink(pasta) || Processos.EhLink(destino))
            throw new IOException("A pasta ou o arquivo de histórico é um link.");
        return destino;
    }

    public static void Gravar(string raizDados, AcervoDeRevisoes acervo)
    {
        ArgumentNullException.ThrowIfNull(acervo);
        if (!Valido(acervo)) throw new InvalidDataException("O histórico contém dados inválidos.");
        var bytes = JsonSerializer.SerializeToUtf8Bytes(acervo, Opcoes);
        if (bytes.Length > MaximoAcervo) throw new InvalidDataException("O histórico excede o limite de tamanho.");
        var destino = Arquivo(raizDados);
        Directory.CreateDirectory(Path.GetDirectoryName(destino)!);
        ArmazemDeVereditos.EscreverTrocando(destino, bytes);
    }

    public static AcervoDeRevisoes Ler(string raizDados)
    {
        try
        {
            var arquivo = Arquivo(raizDados);
            if (!File.Exists(arquivo)) return AcervoDeRevisoes.Vazio;
            using var fs = EstadoDisco.Abrir(arquivo);
            if (fs.Length <= MaximoAcervo && JsonSerializer.Deserialize<AcervoDeRevisoes>(fs, Opcoes) is { } a && Valido(a)) return a;
        }
        catch (Exception e) when (Ilegivel(e)) { }
        return AcervoDeRevisoes.Vazio with { Falhas = 1 };
    }

    public static void Apagar(string raizDados)
    {
        var arquivo = Arquivo(raizDados);
        if (File.Exists(arquivo)) File.Delete(arquivo);
    }
}
