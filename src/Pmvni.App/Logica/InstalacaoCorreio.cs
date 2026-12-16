using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;

namespace Pmvni.App;

internal static class InstalacaoCorreio
{
    internal static string Executavel(string raiz) => Path.Combine(raiz, "Editor-5.7.8-Correio-1", "Correio", "thunderbird.exe");

    internal static string PastaDoTema(string raiz) => Path.Combine(raiz, "Editor-5.7.8-Correio-1", "Tema");

    /// <summary>2026-12-11: uma preparação por vez neste processo. O E-mail e Ajustes › Kit chamam <see cref="PrepararAsync"/> cada um por
    /// si; o instalador do tema abre um Thunderbird oculto (sem as variáveis do Editor e offline) com o perfil do módulo, e o E-mail,
    /// aberto nesse meio-tempo, incorporava essa instância como se fosse a dele.</summary>
    static readonly SemaphoreSlim preparo = new(1, 1);

    /// <summary>Espera terminar uma preparação em andamento (de Ajustes › Kit, por exemplo) antes de procurar ou iniciar o Thunderbird.</summary>
    internal static async Task AguardarPreparoAsync()
    {
        await preparo.WaitAsync();
        preparo.Release();
    }

    internal static async Task<string> PrepararAsync(string kit, string dadosLocais)
    {
        await preparo.WaitAsync();
        try { return await PrepararSemEsperaAsync(kit, dadosLocais); }
        finally { preparo.Release(); }
    }

    static string PastaDoComplemento(string kit)
    {
        var complemento = Path.Combine(kit, "06 - COMPLEMENTOS", "Correio");
        return Directory.Exists(complemento) ? complemento : Path.Combine(kit, "Complementos", "Correio");
    }

    internal static string? HashDoPacote(string kit)
    {
        var arquivo = Path.Combine(PastaDoComplemento(kit), "Aplicativo.sha256");
        if (!File.Exists(arquivo)) return null;
        var hash = File.ReadAllText(arquivo).Trim();
        if (hash.Length != 64 || !hash.All(Uri.IsHexDigit))
            throw new InvalidDataException("O identificador do pacote de e-mail é inválido. Atualize o kit PMVNI.");
        return hash;
    }

    internal static bool PrecisaPreparar(string kit, string dadosLocais)
    {
        var raiz = Path.Combine(dadosLocais, "PMVNI", "Correio");
        var hash = HashDoPacote(kit) ?? throw new IOException("O pacote de e-mail está indisponível. Confira a pasta do kit PMVNI.");
        if (EmDia(raiz, hash)) return false;
        var pasta = PastaDoComplemento(kit);
        var zip = Path.Combine(pasta, "Aplicativo.zip");
        if (!File.Exists(Path.Combine(pasta, "Correio.ps1")) || !File.Exists(zip))
            throw new IOException("Faltam arquivos do e-mail. Atualize o kit PMVNI antes de instalar o módulo.");
        ConferirVersaoDoPerfil(raiz, zip);
        return true;
    }

    static async Task<string> PrepararSemEsperaAsync(string kit, string dadosLocais)
    {
        var complemento = PastaDoComplemento(kit);
        var raiz = Path.Combine(dadosLocais, "PMVNI", "Correio");
        var script = Path.Combine(complemento, "Correio.ps1");
        var executavel = Executavel(raiz);
        var perfil = Path.Combine(raiz, "Perfil");
        var marcador = Path.Combine(raiz, "correio-pmvni-v1.json");
        bool Instalado() => File.Exists(executavel)
            && File.Exists(Path.Combine(perfil, "chrome", "userChrome.css"))
            && File.Exists(Path.Combine(perfil, "extensions", "cartoes-fluent@local.invalid.xpi"));

        string Pronto()
        {
            ConferirVersaoDoPerfil(raiz);
            return ConfigurarServidorMunicipal(executavel);
        }
        var esperado = HashDoPacote(kit);
        if (esperado is null)
        {
            if (Instalado()) return Pronto(); // Uso local quando o kit de rede está indisponível.
            throw new IOException("O complemento de e-mail ainda não está disponível. Confira a pasta do kit nos Ajustes e atualize o kit PMVNI.");
        }
        if (Instalado() && PacoteAtual(marcador, esperado)) return Pronto();
        if (!File.Exists(script)) throw new FileNotFoundException("O instalador do complemento de e-mail está ausente no kit PMVNI.");
        // Uma estação ainda pode ter o script antigo, que abre o perfil antes de conferir a versão.
        ConferirVersaoDoPerfil(raiz, Path.Combine(complemento, "Aplicativo.zip"));

        var (codigo, erro) = await ExecutarScriptAsync(script, complemento, dadosLocais, "-PrepararModulo", "-PerfilNovo", "-SemAtalhos");
        if (codigo != 0)
            throw new IOException(erro.Length == 0 ? "Falha ao preparar o e-mail. Confira o kit e tente novamente." : erro.Split('\n')[0].Trim());
        if (!Instalado() || !PacoteAtual(marcador, esperado))
            throw new IOException("A instalação do complemento ficou incompleta. Atualize o kit e tente novamente.");
        return Pronto();
    }

    // Mesmo sem rede ou com o SHA já registrado, o perfil pode ter sido aberto por
    // um Thunderbird mais recente. A versão do Editor não informa essa compatibilidade.
    static void ConferirVersaoDoPerfil(string raiz, string? pacote = null)
    {
        var perfil = Path.Combine(raiz, "Perfil", "compatibility.ini");
        if (!File.Exists(perfil)) return;
        var anterior = File.ReadLines(perfil).FirstOrDefault(l => l.StartsWith("LastVersion=", StringComparison.Ordinal));
        if (anterior is null) return;
        var partes = anterior["LastVersion=".Length..].Trim().Split('_', '/');
        string[] linhas;
        if (pacote is null)
        {
            var ini = Path.Combine(Path.GetDirectoryName(Executavel(raiz))!, "application.ini");
            linhas = File.Exists(ini) ? File.ReadAllLines(ini) : [];
        }
        else
        {
            using var zip = System.IO.Compression.ZipFile.OpenRead(pacote);
            using var leitor = new StreamReader(zip.GetEntry("Correio/application.ini")?.Open()
                ?? throw new IOException("O pacote de e-mail não informa a versão do Thunderbird. Atualize o kit PMVNI."));
            linhas = leitor.ReadToEnd().Split('\n');
        }
        string? Valor(string chave) => linhas.FirstOrDefault(l => l.StartsWith(chave, StringComparison.Ordinal))?[chave.Length..].Trim();
        if (!Version.TryParse(partes[0], out var ultima) || !Version.TryParse(Valor("Version="), out var instalada))
            throw new IOException("Não foi possível conferir a versão do Thunderbird. Atualize o kit PMVNI. O perfil foi preservado.");
        if (ultima > instalada || (ultima == instalada && partes.Length > 1 &&
            string.CompareOrdinal(partes[1], Valor("BuildID=")) > 0))
        {
            // A partir do pacote 162 o instalador preserva revisões mais novas da mesma série.
            if (pacote is not null && instalada.Major >= 162 && ultima.Major == instalada.Major && File.Exists(Executavel(raiz)))
            {
                ConferirVersaoDoPerfil(raiz);
                return;
            }
            throw new IOException($"O perfil requer Thunderbird {ultima} ou uma compilação mais recente. Atualize o kit PMVNI e reabra o Editor. O perfil foi preservado.");
        }
    }

    /// <summary>Roda um script do complemento no Windows PowerShell 5.1, sem janela, com o <c>LOCALAPPDATA</c> do módulo. Devolve o
    /// código de saída e o que o script escreveu na saída de erro.</summary>
    static async Task<(int Codigo, string Erro)> ExecutarScriptAsync(string script, string pasta, string dadosLocais, params string[] argumentos)
    {
        var pastaPowerShell = Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0");
        var inicio = new ProcessStartInfo(Path.Combine(pastaPowerShell, "powershell.exe"))
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            WorkingDirectory = pasta,
            RedirectStandardError = true,
            StandardErrorEncoding = CodePagesEncodingProvider.Instance.GetEncoding(CultureInfo.CurrentCulture.TextInfo.OEMCodePage)
        };
        // O hospedeiro pode herdar módulos do PowerShell 7, incompatíveis com o Windows PowerShell 5.1.
        inicio.Environment["PSModulePath"] = Path.Combine(pastaPowerShell, "Modules");
        inicio.Environment["LOCALAPPDATA"] = dadosLocais;
        foreach (var argumento in new[] { "-NoLogo", "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-File", script })
            inicio.ArgumentList.Add(argumento);
        foreach (var argumento in argumentos) inicio.ArgumentList.Add(argumento);
        using var processo = Process.Start(inicio) ?? throw new IOException("O Windows não conseguiu iniciar a preparação do e-mail.");
        var lerErro = processo.StandardError.ReadToEndAsync();
        await processo.WaitForExitAsync();
        return (processo.ExitCode, (await lerErro).Trim());
    }

    // ---------- conferência da personalização a cada abertura (2026-12-11) ----------

    const string IdDaExtensao = "cartoes-fluent@local.invalid";
    const string InicioDoBloco = "// PMVNI-TEMA INICIO";
    const string FimDoBloco = "// PMVNI-TEMA FIM";
    const string PreferenciaDasFolhas = "toolkit.legacyUserProfileCustomizations.stylesheets";

    /// <summary>2026-12-11 (usuário: em alguns computadores o e-mail aparecia como o Thunderbird padrão, com a barra dele além da do
    /// Editor). Até aqui o Editor só conferia se o programa, o <c>userChrome.css</c> e o arquivo da extensão existiam; nada conferia se
    /// a personalização estava de fato valendo. Antes de cada arranque (com o Thunderbird do módulo fechado), confere e refaz, no perfil
    /// do módulo, a partir da pasta <c>Tema</c> do pacote instalado:
    /// <list type="bullet">
    /// <item>o bloco de preferências do <c>user.js</c> (é ele que liga o <c>userChrome.css</c>);</item>
    /// <item>as folhas de estilo e os ícones de <c>chrome</c>;</item>
    /// <item>a extensão: registrada, ativa e na versão do pacote. Um arquivo .xpi solto no perfil não basta (o Thunderbird só carrega
    /// a extensão registrada no <c>extensions.json</c>); se ela não estiver ativa, o instalador do tema do próprio pacote roda de novo.</item>
    /// </list>
    /// Não toca em contas, mensagens nem nas demais preferências. Devolve o que consertou (vazio = estava tudo certo).</summary>
    internal static async Task<IReadOnlyList<string>> ConferirPersonalizacaoAsync(string raiz, string dadosLocais)
    {
        var feito = new List<string>();
        var tema = PastaDoTema(raiz);
        var perfil = Path.Combine(raiz, "Perfil");
        var executavel = Executavel(raiz);
        if (!Directory.Exists(tema) || !Directory.Exists(perfil) || !File.Exists(executavel))
            throw new IOException("Faltam arquivos do complemento de e-mail. Atualize o kit PMVNI e tente abrir o e-mail novamente.");
        await preparo.WaitAsync();
        try
        {
            // Com o perfil em uso nada se altera: o Thunderbird regrava esses arquivos ao sair.
            if (PerfilEmUso(perfil)) throw new IOException("O perfil do e-mail está em uso. Aguarde o fechamento e tente novamente.");
            if (GarantirPreferencias(perfil, tema)) feito.Add("preferências do tema (user.js)");
            int copiados = CopiarFolhasDoTema(perfil, tema);
            if (copiados > 0) feito.Add($"{copiados} arquivo(s) de estilo");
            var script = Path.Combine(tema, "Instalar.ps1");
            if (!ExtensaoAtiva(perfil, tema))
            {
                // Uma tentativa por abertura explícita. Sem a extensão o Editor aguardaria uma resposta impossível.
                if (!File.Exists(script))
                    throw new IOException("A extensão do e-mail precisa de reparo. O instalador do tema está ausente. Atualize o kit PMVNI.");
                var (codigo, erro) = await ExecutarScriptAsync(script, tema, dadosLocais,
                    "-ThunderbirdPath", executavel, "-ProfilePath", perfil, "-SkipShortcuts");
                if (codigo != 0 || !ExtensaoAtiva(perfil, tema))
                    throw new IOException("A extensão do e-mail não ficou ativa no perfil. " +
                        (erro.Length == 0 ? "O instalador do tema terminou sem explicar o motivo." : erro.Split('\n')[0].Trim()));
                feito.Add("extensão do e-mail reinstalada");
            }
            return feito;
        }
        finally { preparo.Release(); }
    }

    /// <summary>O diário da personalização, em <c>%LOCALAPPDATA%\PMVNI\Correio\personalizacao.log</c>: o que foi refeito e o que falhou,
    /// para diagnosticar um computador em que o e-mail abriu sem a interface do Editor. Sem dados de contas nem de mensagens.</summary>
    internal static void Anotar(string raiz, string texto)
    {
        try
        {
            var arquivo = Path.Combine(raiz, "personalizacao.log");
            if (File.Exists(arquivo) && new FileInfo(arquivo).Length > 256 * 1024) File.Delete(arquivo);
            File.AppendAllText(arquivo, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture) + " " +
                texto.ReplaceLineEndings(" ") + Environment.NewLine, new UTF8Encoding(false));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    static bool PerfilEmUso(string perfil)
    {
        var trava = Path.Combine(perfil, "parent.lock");
        if (!File.Exists(trava)) return false;
        try
        {
            using var aberta = new FileStream(trava, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            return false;
        }
        catch (IOException) { return true; }
        catch (UnauthorizedAccessException) { return true; }
    }

    /// <summary>As linhas <c>user_pref(...)</c> do tema, como o instalador do pacote as escreve a partir de <c>Preferencias.txt</c>. A que
    /// liga o <c>userChrome.css</c> entra sempre, mesmo que o arquivo do pacote falte ou não a traga.</summary>
    static List<string> LinhasDoTema(string tema)
    {
        var linhas = new List<string>();
        var arquivo = Path.Combine(tema, "Preferencias.txt");
        if (File.Exists(arquivo))
            foreach (var linha in File.ReadAllLines(arquivo))
            {
                var m = System.Text.RegularExpressions.Regex.Match(linha, @"^([\w.-]+) = (true|false|\d+|""[a-z-]+"")$");
                if (m.Success) linhas.Add($"user_pref(\"{m.Groups[1].Value}\", {m.Groups[2].Value});");
            }
        var folhas = $"user_pref(\"{PreferenciaDasFolhas}\", true);";
        linhas.RemoveAll(l => l.StartsWith($"user_pref(\"{PreferenciaDasFolhas}\"", StringComparison.Ordinal));
        linhas.Insert(0, folhas);
        return linhas;
    }

    /// <summary>Refaz o bloco PMVNI-TEMA do <c>user.js</c> se faltar alguma linha dele; o que o usuário tiver fora do bloco fica como está.</summary>
    static bool GarantirPreferencias(string perfil, string tema)
    {
        var arquivo = Path.Combine(perfil, "user.js");
        var atual = File.Exists(arquivo) ? File.ReadAllText(arquivo) : "";
        var linhas = LinhasDoTema(tema);
        int inicio = atual.IndexOf(InicioDoBloco, StringComparison.Ordinal);
        int fim = inicio < 0 ? -1 : atual.IndexOf(FimDoBloco, inicio, StringComparison.Ordinal);
        var bloco = inicio >= 0 && fim > inicio ? atual[inicio..fim] : "";
        if (linhas.All(l => bloco.Contains(l, StringComparison.Ordinal))) return false;
        var fora = inicio >= 0 && fim > inicio ? atual[..inicio] + atual[(fim + FimDoBloco.Length)..] : atual;
        var texto = new StringBuilder(fora.Trim());
        if (texto.Length > 0) texto.Append("\r\n");
        texto.Append(InicioDoBloco).Append("\r\n");
        foreach (var linha in linhas) texto.Append(linha).Append("\r\n");
        texto.Append(FimDoBloco).Append("\r\n");
        GravarTexto(arquivo, texto.ToString());
        return true;
    }

    /// <summary>Copia para <c>Perfil\chrome</c> os arquivos do tema que faltam ou diferem dos do pacote (os demais ficam como estão).</summary>
    static int CopiarFolhasDoTema(string perfil, string tema)
    {
        var origem = Path.Combine(tema, "chrome");
        if (!Directory.Exists(origem)) return 0;
        int copiados = 0;
        foreach (var arquivo in Directory.EnumerateFiles(origem, "*", SearchOption.AllDirectories))
        {
            var destino = Path.Combine(perfil, "chrome", Path.GetRelativePath(origem, arquivo));
            if (File.Exists(destino) && new FileInfo(destino).Length == new FileInfo(arquivo).Length &&
                File.ReadAllBytes(destino).AsSpan().SequenceEqual(File.ReadAllBytes(arquivo))) continue;
            Directory.CreateDirectory(Path.GetDirectoryName(destino)!);
            var temporario = destino + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.Copy(arquivo, temporario, overwrite: true);
                File.Move(temporario, destino, overwrite: true);
            }
            finally { File.Delete(temporario); }
            copiados++;
        }
        return copiados;
    }

    /// <summary>A extensão está registrada no perfil, ativa, sem bloqueio do usuário nem de compatibilidade, e na versão do pacote.</summary>
    internal static bool ExtensaoAtiva(string perfil, string tema)
    {
        var instalada = Path.Combine(perfil, "extensions", IdDaExtensao + ".xpi");
        if (!File.Exists(instalada) || !Directory.Exists(tema)) return false;
        try
        {
            // O registro pode referir-se à mesma versão e o XPI no perfil estar truncado ou diferente.
            var arquivos = Directory.EnumerateFiles(tema, "cartoes-fluent-*.xpi").Take(2).ToArray();
            if (arquivos.Length != 1) return false;
            var xpi = arquivos[0];
            if (new FileInfo(xpi).Length == 0 || new FileInfo(instalada).Length != new FileInfo(xpi).Length) return false;
            var versaoDoPacote = Path.GetFileNameWithoutExtension(xpi)["cartoes-fluent-".Length..];
            using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(perfil, "extensions.json")));
            if (doc.RootElement.ValueKind != JsonValueKind.Object ||
                !doc.RootElement.TryGetProperty("addons", out var extensoes) || extensoes.ValueKind != JsonValueKind.Array) return false;
            foreach (var e in extensoes.EnumerateArray())
            {
                if (e.ValueKind != JsonValueKind.Object || !e.TryGetProperty("id", out var id) ||
                    id.ValueKind != JsonValueKind.String || id.GetString() != IdDaExtensao) continue;
                static bool Marcado(JsonElement o, string nome) => o.TryGetProperty(nome, out var v) && v.ValueKind == JsonValueKind.True;
                if (!Marcado(e, "active") || Marcado(e, "userDisabled") || Marcado(e, "appDisabled") || Marcado(e, "softDisabled")) return false;
                if (!e.TryGetProperty("version", out var versao) || versao.ValueKind != JsonValueKind.String ||
                    versao.GetString() != versaoDoPacote) return false;
                using var pacote = File.OpenRead(xpi);
                using var copia = File.OpenRead(instalada);
                return System.Security.Cryptography.SHA256.HashData(pacote).AsSpan()
                    .SequenceEqual(System.Security.Cryptography.SHA256.HashData(copia));
            }
            return false;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { return false; }
    }

    /// <summary>2026-12-11: o Thunderbird do pacote traz o atualizador ligado (canal release) e a extensão só aceita a versão do pacote
    /// (<c>strict_max_version</c>): uma atualização feita por ele mesmo desativaria a extensão e deixaria o Thunderbird padrão dentro do
    /// Editor. A política da pasta do programa desliga a atualização própria; o Thunderbird do módulo só muda pelo kit.</summary>
    static void GravarPoliticas(string executavel)
    {
        const string politicas = """
            {
              "policies": {
                "DisableAppUpdate": true
              }
            }
            """;
        var arquivo = Path.Combine(Path.GetDirectoryName(executavel)!, "distribution", "policies.json");
        if (File.Exists(arquivo) && File.ReadAllText(arquivo) == politicas) return;
        Directory.CreateDirectory(Path.GetDirectoryName(arquivo)!);
        GravarTexto(arquivo, politicas);
    }

    static void GravarTexto(string arquivo, string conteudo)
    {
        var temporario = arquivo + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temporario, conteudo, new UTF8Encoding(false));
            File.Move(temporario, arquivo, overwrite: true);
        }
        finally { File.Delete(temporario); }
    }

    internal static string ConfigurarServidorMunicipal(string executavel)
    {
        // O assistente do Thunderbird consulta isp/<domínio>.xml na pasta do executável.
        const string xml = """
            <clientConfig version="1.1">
              <emailProvider id="vendanova.es.gov.br">
                <domain>vendanova.es.gov.br</domain>
                <displayName>E-mail da Prefeitura de Venda Nova do Imigrante</displayName>
                <displayShortName>Locaweb</displayShortName>
                <incomingServer type="imap">
                  <hostname>email-ssl.com.br</hostname><port>993</port><socketType>SSL</socketType>
                  <authentication>password-cleartext</authentication><username>%EMAILADDRESS%</username>
                </incomingServer>
                <outgoingServer type="smtp">
                  <hostname>email-ssl.com.br</hostname><port>465</port><socketType>SSL</socketType>
                  <authentication>password-cleartext</authentication><username>%EMAILADDRESS%</username>
                </outgoingServer>
              </emailProvider>
            </clientConfig>
            """;
        var pasta = Directory.CreateDirectory(Path.Combine(Path.GetDirectoryName(executavel)!, "isp"));
        var arquivo = Path.Combine(pasta.FullName, "vendanova.es.gov.br.xml");
        if (!File.Exists(arquivo) || File.ReadAllText(arquivo) != xml)
        {
            var temporario = arquivo + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllText(temporario, xml);
                File.Move(temporario, arquivo, overwrite: true);
            }
            finally { File.Delete(temporario); }
        }
        CorreioSoImap.Instalar(executavel);
        GravarPoliticas(executavel);
        return executavel;
    }

    /// <summary>Restaura a primeira aba de correio na Entrada da própria conta. A raiz IMAP
    /// abre a central da conta mesmo com a aba certa selecionada. Preserva as demais pastas,
    /// mensagens e pesquisas e retira as abas de configuração da sessão.</summary>
    internal static void NormalizarSessao(string perfil)
    {
        foreach (var nome in new[] { "session.json", "session.json.backup" })
        {
            var arquivo = Path.Combine(perfil, nome);
            try
            {
                if (!File.Exists(arquivo)) continue;
                if (System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(arquivo)) is not System.Text.Json.Nodes.JsonObject raiz ||
                    raiz["windows"] is not System.Text.Json.Nodes.JsonArray janelas) continue;
                bool mudou = false;
                foreach (var janela in janelas)
                {
                    if (janela?["tabs"] is not System.Text.Json.Nodes.JsonObject grupo ||
                        grupo["tabs"] is not System.Text.Json.Nodes.JsonArray abas) continue;
                    for (int i = abas.Count - 1; i >= 0; i--)
                        if (AbaDeConfiguracoes(abas[i])) { abas.RemoveAt(i); mudou = true; }
                    int correio = -1;
                    for (int i = 0; i < abas.Count && correio < 0; i++)
                        if (Modo(abas[i]) == "mail3PaneTab") correio = i;
                    if (correio > 0)
                    {
                        var aba = abas[correio];
                        abas.RemoveAt(correio);
                        abas.Insert(0, aba);
                        mudou = true;
                    }
                    if (correio >= 0 && abas[0]?["state"] is System.Text.Json.Nodes.JsonObject estado &&
                        estado["folderURI"] is System.Text.Json.Nodes.JsonValue pasta && pasta.TryGetValue(out string? uri) &&
                        Uri.TryCreate(uri, UriKind.Absolute, out var endereco) && endereco.Scheme == "imap" && endereco.Host.Length > 0)
                    {
                        // Conservar a grafia do usuário escapado, do servidor e da porta que o Thunderbird usa como chave.
                        int fim = uri.IndexOfAny(['/', '?', '#'], "imap://".Length);
                        var entrada = (fim < 0 ? uri : uri[..fim]) + "/INBOX";
                        if (uri != entrada)
                        {
                            estado["folderURI"] = entrada;
                            mudou = true;
                        }
                    }
                    if (correio >= 0 && (grupo["selectedIndex"] is not System.Text.Json.Nodes.JsonValue sel ||
                        !sel.TryGetValue(out int indice) || indice != 0))
                    {
                        grupo["selectedIndex"] = 0;
                        mudou = true;
                    }
                }
                if (!mudou) continue;
                var temporario = arquivo + "." + Guid.NewGuid().ToString("N") + ".tmp";
                try
                {
                    File.WriteAllText(temporario, raiz.ToJsonString(), new UTF8Encoding(false));
                    File.Move(temporario, arquivo, overwrite: true);
                }
                finally { File.Delete(temporario); }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException) { }
        }

        static string? Modo(System.Text.Json.Nodes.JsonNode? aba) =>
            aba?["mode"] is System.Text.Json.Nodes.JsonValue v && v.TryGetValue(out string? s) ? s : null;

        static bool AbaDeConfiguracoes(System.Text.Json.Nodes.JsonNode? aba)
        {
            var modo = Modo(aba);
            if (modo == "preferencesTab") return true;
            if (modo != "contentTab") return false;
            var uri = aba?["state"]?["tabURI"] is System.Text.Json.Nodes.JsonValue v && v.TryGetValue(out string? s) ? s : "";
            return uri.StartsWith("about:preferences", StringComparison.OrdinalIgnoreCase)
                || uri.StartsWith("about:accountsettings", StringComparison.OrdinalIgnoreCase)
                || uri.StartsWith("about:addons", StringComparison.OrdinalIgnoreCase);
        }
    }

    internal static bool EmDia(string raiz, string hash)
    {
        if (!File.Exists(Executavel(raiz)) ||
            !File.Exists(Path.Combine(raiz, "Perfil", "chrome", "userChrome.css")) ||
            !File.Exists(Path.Combine(raiz, "Perfil", "extensions", "cartoes-fluent@local.invalid.xpi")) ||
            !PacoteAtual(Path.Combine(raiz, "correio-pmvni-v1.json"), hash)) return false;
        try { ConferirVersaoDoPerfil(raiz); return true; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
    }

    static bool PacoteAtual(string arquivo, string esperado)
    {
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(arquivo));
            return doc.RootElement.ValueKind == JsonValueKind.Object
                && doc.RootElement.TryGetProperty("pacoteSha256", out var hash)
                && hash.ValueKind == JsonValueKind.String
                && string.Equals(hash.GetString(), esperado, StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { return false; }
    }
}
