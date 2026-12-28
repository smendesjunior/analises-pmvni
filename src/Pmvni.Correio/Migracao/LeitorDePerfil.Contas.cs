using System.Globalization;
using System.Text.Json;
using Pmvni.Correio.Transporte;

namespace Pmvni.Correio.Migracao;

internal sealed partial class LeitorDePerfil
{
    const string PrefixoConta = "mail.account.";
    const string PrefixoServidor = "mail.server.";
    const string PrefixoTag = "mailnews.tags.";
    const string PrefixoContato = "ldap_2.servers.";
    const string PrefixoAgenda = "calendar.registry.";
    const string PrefixoChat = "messenger.account.";
    const string OrigemPerfil = "perfil-editor/";
    const int MaximoPrefs = 16 * 1024 * 1024;
    static readonly StringComparer Igual = StringComparer.OrdinalIgnoreCase;
    static readonly string[] Prefixos =
    [
        PrefixoConta, PrefixoServidor, "mail.accountmanager.", "mail.identity.", "mail.smtp.", "mail.smtpserver.",
        "mail.receipt.", "mail.dsn.", PrefixoTag, "mailnews.labels.", PrefixoContato, PrefixoAgenda, PrefixoChat, "mail.biff.",
        "mail.uidensity", "extensions.cartoes-fluent.conversationNewestFirst"
    ];

    string Valor(string nome, string padrao = "") => prefs.TryGetValue(nome, out var valor) &&
        !string.IsNullOrWhiteSpace(valor) ? valor.Trim() : padrao;
    bool Ativa(string nome, bool padrao = false) => bool.TryParse(Valor(nome), out var valor) ? valor : padrao;
    int Numero(string nome, int padrao = 0) => int.TryParse(Valor(nome), NumberStyles.Integer,
        CultureInfo.InvariantCulture, out int n) ? n : padrao;
    static string[] Lista(string nomes) => nomes.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);

    IEnumerable<string> Identificadores(string prefixo) => prefs.Keys.Where(k => k.StartsWith(prefixo, StringComparison.Ordinal))
        .Select(k => k[prefixo.Length..].Split('.')[0]).Where(k => k.Length > 0 && k != "default").Distinct();

    async Task LerPrefsAsync(CancellationToken ct)
    {
        await LerArquivoPrefsAsync("prefs.js", ct).ConfigureAwait(false);
        await LerArquivoPrefsAsync("user.js", ct).ConfigureAwait(false);
        // Perfis anteriores ao serviço de tags ainda podem guardar os cinco rótulos originais.
        for (int i = 1; i <= 5; i++)
        {
            var chave = $"{PrefixoTag}$label{i}.";
            if (prefs.ContainsKey(chave + "tag") || !prefs.TryGetValue($"mailnews.labels.description.{i}", out var nome))
                continue;
            prefs[chave + "tag"] = nome;
            if (prefs.TryGetValue($"mailnews.labels.color.{i}", out var cor)) prefs.TryAdd(chave + "color", cor);
        }
    }

    async Task LerArquivoPrefsAsync(string nome, CancellationToken ct)
    {
        var arquivo = new FileInfo(MigradorCorreio.Resolver(Raiz, nome));
        if (!arquivo.Exists)
        {
            if (nome == "prefs.js") Avisar("O perfil não contém prefs.js. Confira os itens locais antes de configurar as contas.");
            return;
        }
        if (arquivo.Length > MaximoPrefs) throw new InvalidDataException("O arquivo de preferências ultrapassa 16 MiB.");
        using var leitor = arquivo.OpenText();
        while (await leitor.ReadLineAsync(ct).ConfigureAwait(false) is { } linha)
        {
            // Não avaliar JavaScript nem interpretar comandos ou chamadas de plugins.
            var texto = linha.Trim();
            if (!texto.StartsWith("user_pref(\"", StringComparison.Ordinal) || !texto.EndsWith(");", StringComparison.Ordinal)) continue;
            int fim = texto.IndexOf("\",", 11, StringComparison.Ordinal);
            if (fim <= 11) continue;
            var chave = texto[11..fim];
            if (!Prefixos.Any(p => chave.StartsWith(p, StringComparison.Ordinal)) ||
                chave.Contains("password", StringComparison.OrdinalIgnoreCase) ||
                chave.Contains("token", StringComparison.OrdinalIgnoreCase) ||
                chave.Contains("secret", StringComparison.OrdinalIgnoreCase)) continue;
            try
            {
                using var json = JsonDocument.Parse(texto[(fim + 2)..^2], new JsonDocumentOptions { MaxDepth = 2 });
                if (json.RootElement.ValueKind is JsonValueKind.String or JsonValueKind.Number or JsonValueKind.True or JsonValueKind.False)
                    prefs[chave] = json.RootElement.ToString();
            }
            catch (JsonException)
            {
                Avisar("Algumas preferências não eram valores simples. Elas permanecem na cópia integral.");
            }
        }
    }

    bool todasAsContasReconhecidas = true;

    internal async Task LerContasAsync(bool somenteInventario, CancellationToken ct)
    {
        await LerPrefsAsync(ct).ConfigureAwait(false);
        var configuradas = Lista(Valor("mail.accountmanager.accounts"));
        var todas = configuradas.Concat(Identificadores(PrefixoConta)).Distinct(StringComparer.Ordinal);
        foreach (var chave in todas)
        {
            ct.ThrowIfCancellationRequested();
            var prefixo = PrefixoConta + chave + ".";
            var servidor = Valor(prefixo + "server");
            var s = PrefixoServidor + servidor + ".";
            var tipo = Valor(s + "type").ToLowerInvariant();
            if (tipo is "none" or "im") continue;
            if (tipo != "imap")
            {
                todasAsContasReconhecidas = false;
                if (tipo.Length == 0) continue;
                Avisar("Há uma conta de outro protocolo. Confira o inventário e recupere as mensagens locais manualmente.");
                continue;
            }
            var problemas = new HashSet<string>();
            var destinos = new List<VinculoAnterior>();
            var filtros = new List<FiltroAnterior>();
            if (configuradas.Length > 0 && !configuradas.Contains(chave))
                problemas.Add("Conta fora da lista ativa do perfil. Confira se deve ser retomada.");
            var imap = ServidorDoPerfil(s, false, "", problemas);
            var ids = Lista(Valor(prefixo + "identities")).Distinct().Select(id => "mail.identity." + id + ".").ToArray();
            var nome = Valor(s + "name", chave);
            var email = ids.Select(i => Intercambio.Email(Valor(i + "useremail"))).FirstOrDefault(e => e is not null);
            if (imap is null || email is null)
            {
                todasAsContasReconhecidas = false;
                Avisar("Conta IMAP sem servidor, usuário ou identidade inequívoca. Reconfigure manualmente.");
                resumos.Add(new("", nome, email ?? "", 0, 0, 0, ["Dados insuficientes para migrar esta conta."]));
                continue;
            }
            // Duas contas com o mesmo endereço de exibição não necessariamente compartilham a caixa.
            var idConta = "perfil-" + Conversas.ChaveLocal(chave, $"{servidor}\0{imap.Host}\0{imap.Porta}\0{imap.Usuario}");
            var identidades = new List<Identidade>();
            var pastas = new Dictionary<FuncaoPasta, string>();
            Servidor? smtp = null;
            foreach (var i in ids)
            {
                var endereco = Intercambio.Email(Valor(i + "useremail"));
                if (endereco == null)
                {
                    todasAsContasReconhecidas = false;
                    problemas.Add("Uma identidade requer correção de endereço.");
                    destinos.Add(new(email, "Identidade", ReferenciaCurta(i[14..^1]), "Confira o endereço da identidade anterior."));
                    continue;
                }
                var identidade = new Identidade(Valor(i + "fullName"), endereco,
                    ResponderPara: Intercambio.Email(Valor(i + "reply_to")));
                if (!somenteInventario)
                    identidade = await AssinaturaAsync(i, idConta, identidade, problemas, ct).ConfigureAwait(false);
                identidades.Add(identidade);
                var chaveSmtp = Valor(i + "smtpServer", Valor("mail.smtp.defaultserver"));
                var origemSmtp = ServidorDoPerfil("mail.smtpserver." + chaveSmtp + ".", true, imap.Usuario, problemas);
                if (origemSmtp != null)
                {
                    smtp ??= origemSmtp;
                    if (smtp != origemSmtp)
                    {
                        problemas.Add("A conta usa servidores SMTP distintos. Revise o servidor de cada identidade.");
                        destinos.Add(new(endereco, "SMTP", $"{origemSmtp.Host} · {origemSmtp.Porta}",
                            "Esta identidade usava outro SMTP. Confirme o servidor antes de enviar."));
                    }
                }
                else
                {
                    todasAsContasReconhecidas = false;
                    problemas.Add("O SMTP de uma identidade precisa de confirmação.");
                    destinos.Add(new(endereco, "SMTP", ReferenciaCurta(chaveSmtp),
                        "O servidor não foi identificado. Revise a conta e confirme o vínculo da identidade."));
                }
                var especiais = new Dictionary<FuncaoPasta, string>();
                var revisar = new List<FuncaoPasta>();
                foreach (var (campo, funcao) in new[]
                {
                    ("fcc_folder", FuncaoPasta.Enviados), ("draft_folder", FuncaoPasta.Rascunhos),
                    ("stationery_folder", FuncaoPasta.Modelos), ("archive_folder", FuncaoPasta.Arquivo)
                })
                {
                    var uri = Valor(i + campo);
                    if (uri.Length == 0) continue;
                    var pasta = PastaImap(uri, imap, Valor(s + "namespace.personal"));
                    if (pasta == null)
                    {
                        problemas.Add("Há pasta local ou de outra conta. Confira os destinos remotos antes do uso.");
                        revisar.Add(funcao);
                        destinos.Add(new(endereco, funcao.ToString(), OrigemPasta(uri),
                            "Destino local, de outra conta ou inválido. Confira a pasta e confirme o vínculo da identidade."));
                        continue;
                    }
                    especiais[funcao] = pasta;
                    if (!pastas.TryAdd(funcao, pasta) && pastas[funcao] != pasta)
                    {
                        problemas.Add("Há destinos distintos por identidade. Confira a pasta especial antes de usar.");
                        destinos.Add(new(endereco, funcao.ToString(), TextoRelatorio(pasta),
                            "Esta identidade usava outra pasta. Confira o destino antes de continuar."));
                    }
                }
                vinculos.Add(new(idConta, endereco, origemSmtp, especiais, Ativa(i + "compose_html", true),
                    Ativa(i + "auto_quote", true), Ativa(i + "sig_on_reply", true), Ativa(i + "sig_on_fwd"))
                    { RevisarSmtp = origemSmtp == null, RevisarPastas = [.. revisar] });
                var criptografia = new SegurancaIdentidade(idConta, endereco, Ativa(i + "sign_mail"),
                    Numero(i + "encryptionpolicy") > 0, Valor(i + "signing_cert_name"), Valor(i + "encryption_cert_name"),
                    Valor(i + "openpgp_key_id"), Ativa(i + "request_return_receipt_on", Ativa("mail.receipt.request_return_receipt_on")),
                    Ativa(i + "dsn_always_request_on", Ativa("mail.dsn.always_request_on")));
                seguranca.Add(criptografia);
                if (criptografia.ChavePgp.Length > 0) problemas.Add("OpenPGP identificado. Revise as chaves no perfil preservado.");
                if (criptografia.Assinar || criptografia.Criptografar)
                    problemas.Add("Confira a proteção da identidade e os certificados no Windows. Nenhuma chave privada foi importada.");
            }
            if (smtp == null)
            {
                problemas.Add("Servidor SMTP ausente ou ambíguo. Configure-o antes de autenticar.");
                smtp = new Servidor("", 465, imap.Usuario);
            }
            var conta = new Conta(idConta, email, imap, smtp)
            {
                Nome = nome, Identidades = [.. identidades], Pastas = pastas, Ativa = false, Copia = CopiaEnviados.Confirmar
            };
            contas.Add(conta);
            int anteriores = etiquetas.Count, originais = regras.Count;
            LerEtiquetas(conta);
            if (!somenteInventario) await LerRegrasAsync(conta, s, problemas, filtros, ct).ConfigureAwait(false);
            resumos.Add(new(idConta, nome, email, identidades.Count, etiquetas.Count - anteriores,
                regras.Count - originais, [.. problemas])
            {
                VinculosPendentes = [.. destinos],
                FiltrosPendentes = [.. filtros],
                Assinaturas = somenteInventario
                    ? ids.Count(i => Valor(i + "htmlSigText").Length > 0 || Ativa(i + "attach_signature"))
                    : identidades.Count(i => i.Assinatura.Length > 0)
            });
            foreach (var problema in problemas) Avisar(problema);
        }
        LerProvedores();
    }

    static string TextoRelatorio(string valor, int limite = 256)
    {
        var texto = new string(valor.Take(limite).Where(c => !char.IsControl(c) &&
            c is not ('\u202A' or '\u202B' or '\u202C' or '\u202D' or '\u202E' or '\u2066' or '\u2067' or '\u2068' or '\u2069')).ToArray());
        return valor.Length > limite ? texto + "…" : texto;
    }

    static string ReferenciaCurta(string valor) => valor.Length is > 0 and <= 128 &&
        valor.All(c => char.IsLetterOrDigit(c) || c is '_' or '-') ? valor : "Referência ausente ou inválida";

    static string OrigemPasta(string texto)
    {
        if (!Uri.TryCreate(texto, UriKind.Absolute, out var uri) || uri.Scheme is not ("imap" or "mailbox"))
            return "Destino não identificado";
        var pasta = Uri.UnescapeDataString(uri.AbsolutePath.Trim('/'));
        return TextoRelatorio((uri.Scheme == "mailbox" ? "Pasta local" : uri.Host) + " · " + pasta);
    }

    Servidor? ServidorDoPerfil(string prefixo, bool smtp, string usuarioPadrao, HashSet<string> problemas)
    {
        var host = Valor(prefixo + "realhostname", Valor(prefixo + "hostname"));
        var usuario = Valor(prefixo + "realuserName", Valor(prefixo + "userName", Valor(prefixo + "username", usuarioPadrao)));
        if (host.Length == 0 || usuario.Length == 0) return null;
        var tipo = Numero(prefixo + (smtp ? "try_ssl" : "socketType"), -1);
        var porta = Numero(prefixo + "port", -1);
        if (tipo is not (2 or 3)) problemas.Add("TLS precisa de revisão. A conexão sem criptografia permanece bloqueada.");
        var tls = tipo == 3 || tipo != 2 && porta is 993 or 465 ? Tls.Direto : Tls.StartTls;
        if (porta == -1) porta = tls == Tls.Direto ? (smtp ? 465 : 993) : (smtp ? 587 : 143);
        var metodo = Numero(prefixo + "authMethod", 3);
        if (metodo is not (3 or 10)) problemas.Add("Confira o método de autenticação antes de ativar a conta.");
        var servidor = new Servidor(host, porta, usuario, tls, metodo == 10 ? Autenticacao.OAuth2 : Autenticacao.Senha);
        try { ContaProvedor.Validar(servidor); return servidor; }
        catch (ArgumentException) { return null; }
    }

    internal static string? PastaImap(string texto, Servidor servidor, string espaco)
    {
        if (!Uri.TryCreate(texto, UriKind.Absolute, out var uri) || uri.Scheme != "imap" ||
            !Igual.Equals(servidor.Host, uri.Host) || uri.Port > 0 && uri.Port != servidor.Porta ||
            !Igual.Equals(Uri.UnescapeDataString(uri.UserInfo), servidor.Usuario) ||
            uri.Query.Length != 0 || uri.Fragment.Length != 0) return null;
        var pasta = Uri.UnescapeDataString(uri.AbsolutePath.Trim('/'));
        if (pasta.Length == 0 || pasta.Any(char.IsControl)) return null;
        var prefixo = espaco.Trim().Trim('"');
        return prefixo.EndsWith('.') ? pasta.Replace('/', '.') : pasta;
    }

    string? Relativo(string valor)
    {
        if (string.IsNullOrWhiteSpace(valor)) return null;
        if (valor.StartsWith("[ProfD]", StringComparison.Ordinal)) valor = valor[7..].TrimStart('/', '\\');
        if (valor.StartsWith('[') || valor.StartsWith(@"\\", StringComparison.Ordinal)) return null;
        if (Path.IsPathRooted(valor)) valor = Path.GetRelativePath(Origem, valor);
        if (valor.Split('/', '\\').Any(c => c is "" or "." or ".." || c.Contains(':'))) return null;
        return MigradorCorreio.Resolver(Raiz, valor);
    }

    void LerEtiquetas(Conta conta)
    {
        var tags = prefs.Keys.Where(k => k.StartsWith(PrefixoTag, StringComparison.Ordinal) &&
            k.EndsWith(".tag", StringComparison.Ordinal)).Select(k => k[PrefixoTag.Length..^4])
            .OrderBy(k => Valor(PrefixoTag + k + ".ordinal", k), StringComparer.Ordinal)
            .ThenBy(k => k, StringComparer.Ordinal).ToArray();
        var responsaveis = tags.Select(k => Etiqueta.Responsavel(Valor(PrefixoTag + k + ".tag")))
            .OfType<string>().Distinct(Igual).ToArray();
        int ordem = 0;
        foreach (string chave in tags)
        {
            var nome = Valor(PrefixoTag + chave + ".tag");
            if (chave.Length == 0 || nome.Length == 0 || nome.Any(char.IsControl)) continue;
            var cor = Valor(PrefixoTag + chave + ".color");
            bool informada = PaletaEtiquetasEmail.Valida(cor);
            if (!informada) cor = PaletaEtiquetasEmail.Automatica(chave, gmail: false);
            var folha = Etiqueta.Folha(nome);
            var responsavel = Etiqueta.Responsavel(nome) != null || responsaveis.Any(r => Etiqueta.MesmoNome(r, folha));
            etiquetas.Add(new(conta.Id, chave, nome, cor,
                responsavel ? TipoEtiqueta.Responsavel : TipoEtiqueta.Categoria, ordem++)
            {
                ImportadaImap = true,
                OrigemCor = informada ? OrigemCorEtiqueta.Importada : OrigemCorEtiqueta.Automatica,
                OrdemOriginal = prefs.GetValueOrDefault(PrefixoTag + chave + ".ordinal")
            });
        }
    }

    void LerProvedores()
    {
        void Incluir(string id, TipoProvedor tipo, string nome, string endereco, string usuario)
        {
            if (tipo != TipoProvedor.Conversa)
            {
                if (!Uri.TryCreate(endereco, UriKind.Absolute, out var uri) || uri.Scheme is not ("https" or "ldaps") ||
                    uri.UserInfo.Length != 0 || uri.Query.Length != 0 || uri.Fragment.Length != 0)
                {
                    Avisar("Um provedor tem endereço local, inseguro ou com parâmetros privados. Revise a cópia protegida.");
                    endereco = "";
                }
            }
            else if (Uri.CheckHostName(endereco) == UriHostNameType.Unknown) endereco = "";
            provedores.Add(new(id, tipo, nome, endereco, usuario));
        }

        foreach (var id in Identificadores(PrefixoContato))
        {
            var k = PrefixoContato + id + ".";
            var cardDav = Valor(k + "carddav.url");
            var uri = Valor(k + "uri");
            if (cardDav.Length == 0 && !uri.StartsWith("ldap", StringComparison.OrdinalIgnoreCase)) continue;
            Incluir(OrigemPerfil + "contatos/" + id, cardDav.Length > 0 ? TipoProvedor.CardDav : TipoProvedor.Ldap,
                Valor(k + "description", id), cardDav.Length > 0 ? cardDav : uri, Valor(k + "carddav.username"));
        }
        foreach (var id in Identificadores(PrefixoAgenda))
        {
            var k = PrefixoAgenda + id + ".";
            string tipo = Valor(k + "type").ToLowerInvariant();
            if (tipo is "storage" or "") continue;
            Incluir(OrigemPerfil + "agenda/" + id, tipo switch
            {
                "caldav" => TipoProvedor.CalDav, "ics" => TipoProvedor.Ics, _ => TipoProvedor.Outro
            }, Valor(k + "name", id), Valor(k + "uri"), Valor(k + "username"));
        }
        foreach (var id in Identificadores(PrefixoChat))
        {
            var k = PrefixoChat + id + ".";
            var protocolo = Valor(k + "prpl", Valor(k + "protocol", id));
            var login = Valor(k + "name");
            var servidor = Valor(k + "options.server");
            if (login.LastIndexOf('@') is > 0 and var posicao)
            {
                if (servidor.Length == 0) servidor = login[(posicao + 1)..];
                if (protocolo == "prpl-irc") login = login[..posicao];
            }
            Incluir(OrigemPerfil + "conversa/" + id, TipoProvedor.Conversa, Valor(k + "alias", protocolo), servidor, login);
            int porta = Numero(k + "options.port");
            provedores[^1] = provedores[^1] with
            {
                Protocolo = protocolo, Porta = porta is > 0 and <= 65535 ? porta : null,
                Seguranca = protocolo == "prpl-irc" || porta == 5223 ? Tls.Direto : Tls.StartTls
            };
            Avisar("Conta de conversa instantânea preservada para revisão, separada do histórico de e-mails.");
        }
    }
}
