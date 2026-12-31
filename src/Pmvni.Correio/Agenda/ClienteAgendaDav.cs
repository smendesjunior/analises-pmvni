using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using Pmvni.Correio.Migracao;

namespace Pmvni.Correio.Agenda;

/// <summary>
/// Uma sessão curta por ação explícita. Usa a URL da coleção, sem descobrir outros serviços,
/// seguir redirecionamentos nem enviar a autenticação do e-mail. Não grava no servidor ao ler.
/// </summary>
internal sealed class ClienteAgendaDav : IDisposable
{
    const int LimiteDeRecursos = 4096, LimiteDeIndice = 2 * 1024 * 1024, LimiteTotal = 16 * 1024 * 1024;
    static readonly XNamespace Dav = "DAV:";
    static readonly HttpMethod PropFind = new("PROPFIND");
    const string Consulta = """<?xml version="1.0" encoding="utf-8"?><D:propfind xmlns:D="DAV:"><D:prop><D:getetag/><D:resourcetype/></D:prop></D:propfind>""";

    readonly HttpClient http;
    readonly ProvedorCorreio provedor;
    readonly Uri raiz;
    readonly bool cartoes;
    readonly bool assinatura;
    readonly AuthenticationHeaderValue? autenticacao;

    internal ClienteAgendaDav(ProvedorCorreio provedor, string? senha, HttpMessageHandler? transporte = null)
    {
        if (provedor.Tipo is not (TipoProvedor.CardDav or TipoProvedor.CalDav or TipoProvedor.Ics))
            throw new InvalidOperationException("Use um provedor de contatos ou calendário.");
        raiz = ProvedoresAgenda.Validar(provedor);
        ProvedoresAgenda.VerificarAcesso(provedor, senha);
        this.provedor = provedor;
        cartoes = provedor.Tipo == TipoProvedor.CardDav;
        assinatura = provedor.Tipo == TipoProvedor.Ics;
        if (!string.IsNullOrEmpty(senha))
        {
            var dados = Encoding.UTF8.GetBytes(provedor.Usuario + ":" + senha);
            autenticacao = new("Basic", Convert.ToBase64String(dados));
            Array.Clear(dados);
        }
        http = new HttpClient(transporte ?? new HttpClientHandler
        {
            AllowAutoRedirect = false, UseCookies = false, UseDefaultCredentials = false,
            MaxResponseHeadersLength = 32, CheckCertificateRevocationList = true
        }) { Timeout = TimeSpan.FromSeconds(35) };
    }

    internal async Task<LeituraDav> LerAsync(Preferencias atuais, IProgress<string>? progresso, CancellationToken ct)
    {
        ProvedoresAgenda.Conferir(atuais, provedor);
        var antesPessoas = atuais.Pessoas.Where(p => p.ContaId == provedor.ContaId && p.Remoto?.ProvedorId == provedor.Id).ToArray();
        var antesAgenda = atuais.Agenda.Where(a => a.ContaId == provedor.ContaId && a.Remoto?.ProvedorId == provedor.Id).ToArray();
        var porCartao = antesPessoas.ToLookup(p => p.Remoto!.Recurso);
        var porEvento = antesAgenda.ToLookup(a => a.Remoto!.Recurso);
        var pessoas = new List<PessoaCorreio>();
        var agenda = new List<Compromisso>();
        var indice = assinatura ? new Dictionary<string, string?> { [""] = null } : await ListarAsync(ct).ConfigureAwait(false);
        int lidos = 0, reutilizados = 0, limite = LimiteTotal;
        void Reutilizar(string recurso)
        {
            // Uma ETag evita o GET, mas não elimina o custo do recurso na
            // coleção final. Conte cada representação UTF-8, inclusive no 304.
            var bytes = porCartao[recurso].Sum(p => (long)Encoding.UTF8.GetByteCount(p.VCard ?? "")) +
                porEvento[recurso].Sum(a => (long)Encoding.UTF8.GetByteCount(a.Ics ?? ""));
            if (bytes > limite || bytes > Intercambio.Limite) throw Excesso();
            limite -= (int)bytes;
            pessoas.AddRange(porCartao[recurso]);
            agenda.AddRange(porEvento[recurso]);
            reutilizados++;
        }
        using var duracao = CancellationTokenSource.CreateLinkedTokenSource(ct);
        duracao.CancelAfter(TimeSpan.FromMinutes(5));
        foreach (var (recurso, etag) in indice)
        {
            duracao.Token.ThrowIfCancellationRequested();
            if (lidos + reutilizados == 0 || (lidos + reutilizados) % 16 == 0)
                progresso?.Report($"Conferindo {lidos + reutilizados + 1} de {indice.Count}…");
            var revisoes = porCartao[recurso].Select(p => p.Remoto!).Concat(porEvento[recurso].Select(a => a.Remoto!));
            if (Forte(etag) && revisoes.Any() && revisoes.All(r => !r.Ausente && r.ETag == etag))
            {
                Reutilizar(recurso);
                continue;
            }

            using var req = Pedido(HttpMethod.Get, recurso);
            if (Forte(etag)) req.Headers.IfMatch.Add(EntityTagHeaderValue.Parse(etag!));
            else if (assinatura && revisoes.FirstOrDefault() is { Ausente: false, ETag: { } anterior } && Forte(anterior) &&
                     revisoes.All(r => !r.Ausente && r.ETag == anterior))
                req.Headers.IfNoneMatch.Add(EntityTagHeaderValue.Parse(anterior));

            using var tempo = Prazo(duracao.Token);
            using var resposta = await http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, tempo.Token).ConfigureAwait(false);
            var recebido = resposta.Headers.ETag?.ToString();
            // Há assinaturas ICS que devolvem 200 e a mesma ETag forte mesmo após If-None-Match.
            // A revisão já existe por inteiro e pode ser reutilizada sem carregar o calendário de novo.
            if (req.Headers.IfNoneMatch.SingleOrDefault() is { } consultado &&
                (resposta.StatusCode == HttpStatusCode.NotModified ||
                 resposta.StatusCode == HttpStatusCode.OK && recebido == consultado.ToString()))
            {
                if (recebido != null && recebido != consultado.ToString()) throw CatalogoAgenda.Conflito();
                Reutilizar(recurso);
                continue;
            }
            Exigir(resposta, HttpStatusCode.OK);
            if (Forte(etag) && recebido != null && etag != recebido) throw CatalogoAgenda.Conflito();
            var confirmado = recebido ?? etag;
            using var fluxo = await CorpoAsync(resposta.Content, Math.Min(limite, Intercambio.Limite), tempo.Token).ConfigureAwait(false);
            limite -= checked((int)fluxo.Length);
            var remoto = new ReferenciaDav(provedor.Id, recurso, confirmado, assinatura || !Forte(confirmado));
            if (cartoes)
            {
                var lote = await Intercambio.LerVCardAsync(fluxo, provedor.ContaId, provedor.Id, tempo.Token).ConfigureAwait(false);
                foreach (var p in lote)
                    pessoas.Add(p with { Remoto = remoto with
                    { SomenteLeitura = remoto.SomenteLeitura || lote.Length != 1 || RequerPreservacao(p.VCard) } });
            }
            else
            {
                var lote = await Intercambio.LerIcsAsync(fluxo, provedor.ContaId, provedor.Id, tempo.Token).ConfigureAwait(false);
                foreach (var a in lote)
                    agenda.Add(a with { Remoto = remoto with
                    { SomenteLeitura = remoto.SomenteLeitura || lote.Length != 1 || RequerPreservacao(a.Ics) } });
            }
            lidos++;
        }

        // Uma coleção ICS pode gerar vários componentes com sua própria
        // moldura VCALENDAR. Também confira o tamanho do resultado normalizado.
        if (pessoas.Sum(p => (long)Encoding.UTF8.GetByteCount(p.VCard ?? "")) +
            agenda.Sum(a => (long)Encoding.UTF8.GetByteCount(a.Ics ?? "")) > LimiteTotal) throw Excesso();
        if (pessoas.Any(p => p.Grupo))
        {
            // Membros referenciados por UID podem estar em outros recursos da coleção CardDAV.
            var resolvidos = Intercambio.LerVCard(string.Concat(pessoas.Select(p => p.VCard)), provedor.ContaId, provedor.Id, ct);
            if (resolvidos.Length != pessoas.Count) throw CatalogoAgenda.Conflito();
            for (int i = 0; i < pessoas.Count; i++)
                if (pessoas[i].Grupo) pessoas[i] = pessoas[i] with { Enderecos = resolvidos[i].Enderecos };
        }

        var contatosAtuais = pessoas.Select(p => p.Origem).ToHashSet();
        var eventosAtuais = agenda.Select(a => a.Origem).ToHashSet();
        if (contatosAtuais.Count != pessoas.Count || eventosAtuais.Count != agenda.Count)
            throw new InvalidDataException("Há identificadores repetidos na coleção. Os dados anteriores foram preservados.");
        foreach (var p in antesPessoas.Where(p => !contatosAtuais.Contains(p.Origem)))
            pessoas.Add(p with { Remoto = p.Remoto! with { Ausente = true, SomenteLeitura = true } });
        foreach (var a in antesAgenda.Where(a => !eventosAtuais.Contains(a.Origem)))
            agenda.Add(a with { Remoto = a.Remoto! with { Ausente = true, SomenteLeitura = true } });
        ct.ThrowIfCancellationRequested();
        return new(provedor, antesPessoas, antesAgenda, [.. pessoas], [.. agenda], lidos, reutilizados);
    }

    async Task<Dictionary<string, string?>> ListarAsync(CancellationToken ct)
    {
        using var tempo = Prazo(ct);
        using var req = Pedido(PropFind, "");
        req.Headers.Add("Depth", "1");
        req.Content = new StringContent(Consulta, Encoding.UTF8, "application/xml");
        using var resposta = await http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, tempo.Token).ConfigureAwait(false);
        Exigir(resposta, HttpStatusCode.MultiStatus);
        using var dados = await CorpoAsync(resposta.Content, LimiteDeIndice, tempo.Token).ConfigureAwait(false);
        using var xml = XmlReader.Create(dados, new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = LimiteDeIndice,
            IgnoreComments = true, IgnoreProcessingInstructions = true
        });
        var raizXml = XDocument.Load(xml, LoadOptions.None).Root;
        if (raizXml?.Name != Dav + "multistatus" || !raizXml.Elements(Dav + "response").Any()) throw Incompleto();
        var recursos = new Dictionary<string, string?>(StringComparer.Ordinal);
        foreach (var item in raizXml.Elements(Dav + "response"))
        {
            tempo.Token.ThrowIfCancellationRequested();
            if (item.Element(Dav + "status") is { } estado && !Sucesso(estado)) throw Incompleto();
            var href = item.Element(Dav + "href")?.Value;
            if (string.IsNullOrWhiteSpace(href)) throw Incompleto();
            var recurso = Caminho(href);
            if (recurso.Length == 0) continue;
            var props = item.Elements(Dav + "propstat").Where(p => Sucesso(p.Element(Dav + "status")))
                .Elements(Dav + "prop").ToArray();
            if (props.Length == 0) throw Incompleto();
            if (props.Elements(Dav + "resourcetype").Elements(Dav + "collection").Any()) continue;
            var etag = props.Elements(Dav + "getetag").FirstOrDefault()?.Value.Trim();
            if (recurso.EndsWith('/') || !recursos.TryAdd(recurso, Forte(etag) ? etag : null)) throw Incompleto();
            if (recursos.Count > LimiteDeRecursos) throw Excesso();
        }
        return recursos;

        static bool Sucesso(XElement? status) => status?.Value.Split(' ', StringSplitOptions.RemoveEmptyEntries)
            is [_, "200", ..];
    }

    internal async Task<ReferenciaDav> SalvarAsync(string id, string registro, ReferenciaDav? anterior, CancellationToken ct)
    {
        if (assinatura || string.IsNullOrWhiteSpace(id) || RequerPreservacao(registro)) throw SomenteLeitura();
        if (anterior != null) Editavel(anterior);
        string recurso = anterior?.Recurso ?? Conversas.ChaveLocal(provedor.Id, id) + (cartoes ? ".vcf" : ".ics");
        using var req = Pedido(HttpMethod.Put, recurso);
        if (anterior == null) req.Headers.IfNoneMatch.Add(EntityTagHeaderValue.Any);
        else req.Headers.IfMatch.Add(EntityTagHeaderValue.Parse(anterior.ETag!));
        req.Content = new StringContent(registro, Encoding.UTF8, cartoes ? "text/vcard" : "text/calendar");
        if (req.Content.Headers.ContentLength > Intercambio.Limite) throw Excesso();
        using var tempo = Prazo(ct);
        using var resposta = await http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, tempo.Token).ConfigureAwait(false);
        Exigir(resposta, HttpStatusCode.Created, HttpStatusCode.NoContent, HttpStatusCode.OK);
        var etag = resposta.Headers.ETag?.ToString();
        return new(provedor.Id, recurso, etag, !Forte(etag));
    }

    internal async Task ExcluirAsync(ReferenciaDav anterior, CancellationToken ct)
    {
        Editavel(anterior);
        using var req = Pedido(HttpMethod.Delete, anterior.Recurso);
        req.Headers.IfMatch.Add(EntityTagHeaderValue.Parse(anterior.ETag!));
        if (!cartoes) req.Headers.Add("Schedule-Reply", "F");
        using var tempo = Prazo(ct);
        using var resposta = await http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, tempo.Token).ConfigureAwait(false);
        Exigir(resposta, HttpStatusCode.NoContent, HttpStatusCode.OK);
    }

    void Editavel(ReferenciaDav referencia)
    {
        if (assinatura || referencia.ProvedorId != provedor.Id || referencia.Ausente || referencia.SomenteLeitura ||
            !Forte(referencia.ETag) || string.IsNullOrEmpty(referencia.Recurso)) throw SomenteLeitura();
    }

    internal static bool RequerPreservacao(string? dados)
    {
        if (dados == null) return false;
        // Evita que uma edição local envie convites pelo servidor, desfaça recorrências ou
        // substitua referências e dados estruturados que não são editáveis neste formulário.
        int telefones = 0, empresas = 0, registros = 0;
        using var leitor = new StringReader(dados.Replace("\r\n ", "").Replace("\r\n\t", ""));
        while (leitor.ReadLine() is { } linha)
        {
            var chave = linha.Split(':', 2)[0].Split(';', 2)[0].Split('.')[^1].ToUpperInvariant();
            if (chave is "ATTENDEE" or "ORGANIZER" or "METHOD" or "RECURRENCE-ID" or "RRULE" or "RDATE" or
                "EXDATE" or "EXRULE" or "X-ADDRESSBOOKSERVER-MEMBER" or "ATTACH" ||
                chave == "TEL" && ++telefones > 1 || chave == "ORG" && ++empresas > 1 ||
                chave == "MEMBER" && !linha.Contains(":mailto:", StringComparison.OrdinalIgnoreCase)) return true;
            if (chave == "BEGIN" && !linha.Equals("BEGIN:VCALENDAR", StringComparison.OrdinalIgnoreCase) && ++registros > 1) return true;
        }
        return false;
    }

    HttpRequestMessage Pedido(HttpMethod metodo, string recurso)
    {
        Uri destino = raiz;
        if (recurso.Length != 0)
        {
            if (Caminho(recurso) != recurso || recurso.EndsWith('/')) throw Incompleto();
            destino = new Uri(raiz, recurso);
        }
        else if (metodo != PropFind && !(metodo == HttpMethod.Get && assinatura)) throw Incompleto();
        var req = new HttpRequestMessage(metodo, destino);
        req.Headers.Authorization = autenticacao;
        return req;
    }

    string Caminho(string href)
    {
        if (href.Length > 4096 || href.Contains('\\') || href.Any(char.IsControl) ||
            !Uri.TryCreate(raiz, href, out var uri) || uri.Scheme != Uri.UriSchemeHttps ||
            !string.Equals(uri.IdnHost, raiz.IdnHost, StringComparison.OrdinalIgnoreCase) ||
            uri.Port != raiz.Port || uri.UserInfo.Length != 0 || uri.Query.Length != 0 || uri.Fragment.Length != 0)
            throw Incompleto();
        if (uri.AbsolutePath.TrimEnd('/') == raiz.AbsolutePath.TrimEnd('/')) return "";
        if (!uri.AbsolutePath.StartsWith(raiz.AbsolutePath, StringComparison.Ordinal)) throw Incompleto();
        var recurso = uri.AbsolutePath[raiz.AbsolutePath.Length..];
        var nome = Uri.UnescapeDataString(recurso.TrimEnd('/'));
        if (nome is "" or "." or ".." || nome.Any(char.IsControl) || nome.IndexOfAny(['/', '\\', ':', '?', '#', '%']) >= 0)
            throw Incompleto();
        return recurso;
    }

    static bool Forte(string? etag) => etag?.Length <= 512 && EntityTagHeaderValue.TryParse(etag, out var tag) &&
        !tag.IsWeak && tag.Tag != "*";

    static async Task<Stream> CorpoAsync(HttpContent conteudo, int limite, CancellationToken ct)
    {
        if (limite < 1 || conteudo.Headers.ContentLength > limite) throw Excesso();
        await conteudo.LoadIntoBufferAsync(limite, ct).ConfigureAwait(false);
        return await conteudo.ReadAsStreamAsync(ct).ConfigureAwait(false);
    }

    static CancellationTokenSource Prazo(CancellationToken ct)
    {
        var prazo = CancellationTokenSource.CreateLinkedTokenSource(ct);
        prazo.CancelAfter(TimeSpan.FromSeconds(40));
        return prazo;
    }

    static void Exigir(HttpResponseMessage resposta, params HttpStatusCode[] esperados)
    {
        if (esperados.Contains(resposta.StatusCode)) return;
        throw resposta.StatusCode switch
        {
            HttpStatusCode.PreconditionFailed or HttpStatusCode.Conflict => CatalogoAgenda.Conflito(),
            HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden =>
                new InvalidOperationException("O provedor recusou o acesso. Confira a autenticação e as permissões."),
            >= HttpStatusCode.MultipleChoices and < HttpStatusCode.BadRequest =>
                new InvalidOperationException("O provedor redirecionou o pedido. Confira a URL final da coleção."),
            _ => new InvalidOperationException($"O provedor respondeu com o código {(int)resposta.StatusCode}. Atualize para conferir o resultado.")
        };
    }

    static InvalidDataException Incompleto() => new("A listagem da coleção está incompleta ou contém um caminho fora do endereço autorizado.");
    static InvalidDataException Excesso() => new("Atualização incompleta. A coleção excedeu 4.096 recursos, 8 MiB por item ou 16 MiB no total. Os dados anteriores foram preservados.");
    static InvalidOperationException SomenteLeitura() => new("O recurso é somente leitura. Atualize a coleção ou salve uma cópia local.");
    public void Dispose() => http.Dispose();
}
