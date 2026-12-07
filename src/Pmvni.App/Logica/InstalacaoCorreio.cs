using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;

namespace Pmvni.App;

internal static class InstalacaoCorreio
{
    internal static string Executavel(string raiz) => Path.Combine(raiz, "Editor-5.7.8-Correio-1", "Correio", "thunderbird.exe");

    internal static async Task<string> PrepararAsync(string kit, string dadosLocais)
    {
        var complemento = Path.Combine(kit, "06 - COMPLEMENTOS", "Correio");
        if (!Directory.Exists(complemento))
            complemento = Path.Combine(kit, "Complementos", "Correio");
        var raiz = Path.Combine(dadosLocais, "PMVNI", "Correio");
        var script = Path.Combine(complemento, "Correio.ps1");
        var arqHash = Path.Combine(complemento, "Aplicativo.sha256");
        var executavel = Executavel(raiz);
        var perfil = Path.Combine(raiz, "Perfil");
        var marcador = Path.Combine(raiz, "correio-pmvni-v1.json");
        bool Instalado() => File.Exists(executavel)
            && File.Exists(Path.Combine(perfil, "chrome", "userChrome.css"))
            && File.Exists(Path.Combine(perfil, "extensions", "cartoes-fluent@local.invalid.xpi"));

        if (!File.Exists(arqHash))
        {
            if (Instalado()) return ConfigurarServidorMunicipal(executavel); // Uso local quando o kit de rede está indisponível.
            throw new IOException("O complemento de e-mail ainda não está disponível. Confira a pasta do kit nos Ajustes e atualize o kit PMVNI.");
        }
        var esperado = (await File.ReadAllTextAsync(arqHash)).Trim();
        if (esperado.Length != 64 || !esperado.All(Uri.IsHexDigit))
            throw new InvalidDataException("O identificador do pacote de e-mail é inválido. Atualize o kit PMVNI.");
        if (Instalado() && PacoteAtual(marcador, esperado)) return ConfigurarServidorMunicipal(executavel);
        if (!File.Exists(script)) throw new FileNotFoundException("O instalador do complemento de e-mail está ausente no kit PMVNI.");

        var pastaPowerShell = Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0");
        var inicio = new ProcessStartInfo(Path.Combine(pastaPowerShell, "powershell.exe"))
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            WorkingDirectory = complemento,
            RedirectStandardError = true,
            StandardErrorEncoding = CodePagesEncodingProvider.Instance.GetEncoding(CultureInfo.CurrentCulture.TextInfo.OEMCodePage)
        };
        // O hospedeiro pode herdar módulos do PowerShell 7, incompatíveis com o Windows PowerShell 5.1.
        inicio.Environment["PSModulePath"] = Path.Combine(pastaPowerShell, "Modules");
        inicio.Environment["LOCALAPPDATA"] = dadosLocais;
        foreach (var argumento in new[] { "-NoLogo", "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass",
                     "-File", script, "-PrepararModulo", "-PerfilNovo", "-SemAtalhos" })
            inicio.ArgumentList.Add(argumento);
        using var processo = Process.Start(inicio) ?? throw new IOException("O Windows não conseguiu iniciar a preparação do e-mail.");
        var lerErro = processo.StandardError.ReadToEndAsync();
        await processo.WaitForExitAsync();
        var erro = (await lerErro).Trim();
        if (processo.ExitCode != 0)
            throw new IOException(erro.Length == 0 ? "Falha ao preparar o e-mail. Confira o kit e tente novamente." : erro.Split('\n')[0].Trim());
        if (!Instalado() || !PacoteAtual(marcador, esperado))
            throw new IOException("A instalação do complemento ficou incompleta. Atualize o kit e tente novamente.");
        return ConfigurarServidorMunicipal(executavel);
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
        return executavel;
    }

    /// <summary>2026-12-05 (usuário: numa abertura fria o E-mail às vezes abria nas configurações): o Thunderbird restaura as abas do
    /// <c>session.json</c>, e a aba de preferências aberta por Ajustes › Correio (ou pela faixa) voltava selecionada; a extensão só
    /// abre a caixa de entrada quando a primeira aba de correio está à frente. Antes de cada arranque, tira as abas de
    /// configurações e põe a primeira aba de correio no início, selecionada. Falha de leitura ou formato desconhecido: não mexe.</summary>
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

    internal static bool EmDia(string raiz, string hash) => File.Exists(Executavel(raiz))
        && File.Exists(Path.Combine(raiz, "Perfil", "chrome", "userChrome.css"))
        && File.Exists(Path.Combine(raiz, "Perfil", "extensions", "cartoes-fluent@local.invalid.xpi"))
        && PacoteAtual(Path.Combine(raiz, "correio-pmvni-v1.json"), hash);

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
