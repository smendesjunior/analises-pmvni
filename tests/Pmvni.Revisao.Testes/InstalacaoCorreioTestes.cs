using Pmvni.App;
using Xunit;

namespace Pmvni.Revisao.Testes;

public class InstalacaoCorreioTestes
{
    [Theory]
    [InlineData("162.0_20261203224436/20261203224436", false)]
    [InlineData("161.0.1_20261130122300/20261130122300", true)]
    [InlineData("161.0_20261129000000/20261129000000", false)]
    public async Task recusa_abrir_perfil_mais_novo_mesmo_com_pacote_em_dia_ou_sem_rede(string anterior, bool semRede)
    {
        var dados = Directory.CreateTempSubdirectory("pmvni-versao-").FullName;
        try
        {
            var raiz = Path.Combine(dados, "PMVNI", "Correio");
            var programa = Directory.CreateDirectory(Path.GetDirectoryName(InstalacaoCorreio.Executavel(raiz))!).FullName;
            var perfil = Path.Combine(raiz, "Perfil");
            var complemento = Directory.CreateDirectory(Path.Combine(dados, "06 - COMPLEMENTOS", "Correio")).FullName;
            var hash = new string('a', 64);
            if (!semRede) File.WriteAllText(Path.Combine(complemento, "Aplicativo.sha256"), hash);
            File.WriteAllText(Path.Combine(raiz, "correio-pmvni-v1.json"), "{\"pacoteSha256\":\"" + hash + "\"}");
            File.WriteAllText(Path.Combine(programa, "thunderbird.exe"), "teste");
            File.WriteAllText(Path.Combine(programa, "application.ini"), "[App]\r\nVersion=161.0\r\nBuildID=20261120171716\r\n");
            Directory.CreateDirectory(Path.Combine(perfil, "extensions"));
            File.WriteAllText(Path.Combine(perfil, "extensions", "cartoes-fluent@local.invalid.xpi"), "xpi");
            Directory.CreateDirectory(Path.Combine(perfil, "chrome"));
            File.WriteAllText(Path.Combine(perfil, "chrome", "userChrome.css"), "tema");
            var compatibilidade = Path.Combine(perfil, "compatibility.ini");
            var conteudo = $"[Compatibility]\r\nLastVersion={anterior}\r\n";
            File.WriteAllText(compatibilidade, conteudo);
            var erro = await Assert.ThrowsAsync<IOException>(() => InstalacaoCorreio.PrepararAsync(dados, dados));
            Assert.Contains(anterior.Split('_')[0], erro.Message);
            Assert.False(InstalacaoCorreio.EmDia(raiz, hash));
            Assert.Equal(conteudo, File.ReadAllText(compatibilidade));
            // Um kit antigo ainda pode ter o instalador sem a conferência antes da troca.
            File.WriteAllText(Path.Combine(complemento, "Aplicativo.sha256"), new string('b', 64));
            var acionado = Path.Combine(complemento, "acionado");
            File.WriteAllText(Path.Combine(complemento, "Correio.ps1"), "Set-Content (Join-Path $PSScriptRoot 'acionado') 'sim'");
            Assert.Throws<IOException>(() => InstalacaoCorreio.PrecisaPreparar(dados, dados));
            using (var zip = System.IO.Compression.ZipFile.Open(Path.Combine(complemento, "Aplicativo.zip"), System.IO.Compression.ZipArchiveMode.Create))
            using (var arquivo = new StreamWriter(zip.CreateEntry("Correio/application.ini").Open()))
                arquivo.Write("[App]\nVersion=161.0\nBuildID=20261120171716\n");
            await Assert.ThrowsAsync<IOException>(() => InstalacaoCorreio.PrepararAsync(dados, dados));
            Assert.False(File.Exists(acionado));
            File.WriteAllText(Path.Combine(complemento, "Aplicativo.sha256"), hash);
            File.WriteAllText(compatibilidade, "[Compatibility]\nLastVersion=160.0_20261015000000/20261015000000\n");
            Assert.Equal(InstalacaoCorreio.Executavel(raiz), await InstalacaoCorreio.PrepararAsync(dados, dados));
        }
        finally { Directory.Delete(dados, true); }
    }

    [Theory]
    [InlineData("06 - COMPLEMENTOS")]
    [InlineData("Complementos")]
    public async Task prepara_atualiza_e_reutiliza_o_perfil_local(string pastaComplementos)
    {
        var pasta = Directory.CreateTempSubdirectory("pmvni-correio-").FullName;
        try
        {
            var dados = Path.Combine(pasta, "Dados locais");
            var kit = Path.Combine(pasta, "Kit de teste");
            var complemento = Directory.CreateDirectory(Path.Combine(kit, pastaComplementos, "Correio")).FullName;
            var hash = Path.Combine(complemento, "Aplicativo.sha256");
            var script = Path.Combine(complemento, "Correio.ps1");
            File.WriteAllText(hash, new string('a', 64));
            File.WriteAllText(script, """
                param([switch]$PrepararModulo, [switch]$PerfilNovo, [switch]$SemAtalhos)
                $ErrorActionPreference='Stop'
                if (!$PrepararModulo -or !$PerfilNovo -or !$SemAtalhos) { exit 8 }
                if ((Get-FileHash -LiteralPath $PSCommandPath).Hash.Length -ne 64) { exit 9 }
                $raiz = Join-Path $env:LOCALAPPDATA 'PMVNI\Correio'
                foreach ($nome in 'Editor-5.7.8-Correio-1\Correio\thunderbird.exe','Perfil\chrome\userChrome.css','Perfil\extensions\cartoes-fluent@local.invalid.xpi') {
                    $arq = Join-Path $raiz $nome
                    [IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($arq)) | Out-Null
                    [IO.File]::WriteAllText($arq,'teste')
                }
                $hash = [IO.File]::ReadAllText((Join-Path $PSScriptRoot 'Aplicativo.sha256'))
                [IO.File]::WriteAllText((Join-Path $raiz 'correio-pmvni-v1.json'),(@{pacoteSha256=$hash} | ConvertTo-Json))
                [IO.File]::AppendAllText((Join-Path $raiz 'preparos'),'x')
                """);
            var exe = await InstalacaoCorreio.PrepararAsync(kit, dados);
            Assert.True(File.Exists(exe));
            var cfg = Path.Combine(Path.GetDirectoryName(exe)!, CorreioSoImap.NomeCfg);
            var inicial = File.ReadAllText(cfg);
            Assert.Contains("lockPref(\"mail.shell.checkDefaultClient\", false)", inicial);
            Assert.Contains("lockPref(\"mail.winsearch.firstRunDone\", true)", inicial);
            Assert.DoesNotContain("mail.winsearch.enable", inicial);
            var config = Path.Combine(Path.GetDirectoryName(exe)!, "isp", "vendanova.es.gov.br.xml");
            var provedor = System.Xml.Linq.XDocument.Load(config).Root!.Element("emailProvider")!;
            Assert.Equal("vendanova.es.gov.br", provedor.Element("domain")!.Value);
            foreach (var (nome, tipo, porta) in new[] { ("incomingServer", "imap", "993"), ("outgoingServer", "smtp", "465") })
            {
                var servidor = provedor.Element(nome)!;
                Assert.Equal(tipo, servidor.Attribute("type")!.Value);
                Assert.Equal(porta, servidor.Element("port")!.Value);
                Assert.Equal("email-ssl.com.br", servidor.Element("hostname")!.Value);
                Assert.Equal("%EMAILADDRESS%", servidor.Element("username")!.Value);
                Assert.Equal("SSL", servidor.Element("socketType")!.Value);
                Assert.Equal("password-cleartext", servidor.Element("authentication")!.Value);
            }
            var raiz = Path.Combine(dados, "PMVNI", "Correio");
            var testemunho = Path.Combine(raiz, "Perfil", "testemunho");
            File.WriteAllText(testemunho, "perfil anterior");
            Assert.Equal(exe, await InstalacaoCorreio.PrepararAsync(kit, dados));
            Assert.Equal("x", File.ReadAllText(Path.Combine(raiz, "preparos")));
            File.WriteAllText(hash, new string('b', 64));
            File.WriteAllText(cfg, "// configuração anterior");
            Assert.Equal(exe, await InstalacaoCorreio.PrepararAsync(kit, dados));
            Assert.Equal(inicial, File.ReadAllText(cfg));
            File.Delete(hash);
            File.Delete(config);
            File.Delete(cfg);
            Assert.Equal(exe, await InstalacaoCorreio.PrepararAsync(kit, dados));
            Assert.True(File.Exists(config));
            Assert.Equal(inicial, File.ReadAllText(cfg));
            Assert.Equal("xx", File.ReadAllText(Path.Combine(raiz, "preparos")));
            Assert.Equal("perfil anterior", File.ReadAllText(testemunho));
        }
        finally { Directory.Delete(pasta, true); }
    }

    [Fact]
    public void abertura_fria_volta_a_caixa_de_entrada_sem_aba_de_configuracoes()
    {
        var pasta = Directory.CreateTempSubdirectory("pmvni-sessao-").FullName;
        try
        {
            var sessao = Path.Combine(pasta, "session.json");
            File.WriteAllText(sessao, """
                {"rev":0,"windows":[{"type":"3pane","tabs":{"rev":0,"selectedIndex":2,"tabs":[
                  {"mode":"addressBookTab","state":{}},
                  {"mode":"mail3PaneTab","state":{"firstTab":true,"folderURI":"imap://a/INBOX"}},
                  {"mode":"preferencesTab","state":{"paneID":"paneGeneral"}},
                  {"mode":"contentTab","state":{"tabURI":"about:addons"}},
                  {"mode":"contentTab","state":{"tabURI":"https://exemplo.invalid"}}]}}]}
                """);
            InstalacaoCorreio.NormalizarSessao(pasta);
            var grupo = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(sessao))!["windows"]![0]!["tabs"]!;
            Assert.Equal(0, (int)grupo["selectedIndex"]!);
            var modos = grupo["tabs"]!.AsArray().Select(a => (string)a!["mode"]!).ToArray();
            Assert.Equal(["mail3PaneTab", "addressBookTab", "contentTab"], modos);
            // Sessão já limpa e arquivo inválido: nada muda e nada falha.
            var antes = File.ReadAllText(sessao);
            InstalacaoCorreio.NormalizarSessao(pasta);
            Assert.Equal(antes, File.ReadAllText(sessao));
            File.WriteAllText(Path.Combine(pasta, "session.json.backup"), "{quebrado");
            InstalacaoCorreio.NormalizarSessao(pasta);
            Assert.Equal("{quebrado", File.ReadAllText(Path.Combine(pasta, "session.json.backup")));
            Assert.Empty(Directory.GetFiles(pasta, "*.tmp"));
        }
        finally { Directory.Delete(pasta, true); }
    }

    [Theory]
    [InlineData("imap://conta%40dominio.invalid@servidor.invalid", "imap://conta%40dominio.invalid@servidor.invalid/INBOX")]
    [InlineData("imap://outra@servidor.invalid:993/INBOX/Enviados", "imap://outra@servidor.invalid:993/INBOX")]
    [InlineData("mailbox://local/rascunhos", "mailbox://local/rascunhos")]
    [InlineData("imap:///sem-servidor", "imap:///sem-servidor")]
    public void abre_na_entrada_da_conta_sem_alterar_as_outras_abas(string anterior, string destino)
    {
        var pasta = Directory.CreateTempSubdirectory("pmvni-entrada-").FullName;
        try
        {
            string[] arquivos = [Path.Combine(pasta, "session.json"), Path.Combine(pasta, "session.json.backup")];
            foreach (var arquivo in arquivos)
                File.WriteAllText(arquivo, $$$"""
                    {"windows":[{"tabs":{"selectedIndex":0,"tabs":[
                      {"mode":"mail3PaneTab","state":{"firstTab":true,"folderURI":"{{{anterior}}}","messagePaneVisible":false}},
                      {"mode":"mail3PaneTab","state":{"folderURI":"imap://outra/Arquivo"}},
                      {"mode":"mailMessageTab","state":{"messageURI":"imap-message://outra/INBOX#1"}}
                    ]}}]}
                    """);
            InstalacaoCorreio.NormalizarSessao(pasta);
            foreach (var arquivo in arquivos)
            {
                var abas = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(arquivo))!["windows"]![0]!["tabs"]!["tabs"]!;
                Assert.Equal(destino, (string?)abas[0]!["state"]!["folderURI"]);
                Assert.False((bool)abas[0]!["state"]!["messagePaneVisible"]!);
                Assert.Equal("imap://outra/Arquivo", (string?)abas[1]!["state"]!["folderURI"]);
                Assert.Equal("imap-message://outra/INBOX#1", (string?)abas[2]!["state"]!["messageURI"]);
            }
        }
        finally { Directory.Delete(pasta, true); }
    }

    [Fact]
    public void correio_recebe_o_autoconfig_que_mantem_tudo_no_imap()
    {
        var pasta = Directory.CreateTempSubdirectory("pmvni-correio-imap-").FullName;
        try
        {
            var exe = Path.Combine(pasta, "Correio", "thunderbird.exe");
            InstalacaoCorreio.ConfigurarServidorMunicipal(exe);
            var prefs = File.ReadAllText(Path.Combine(pasta, "Correio", "defaults", "pref", CorreioSoImap.NomePreferencias));
            var cfg = File.ReadAllText(Path.Combine(pasta, "Correio", CorreioSoImap.NomeCfg));
            Assert.Contains("pref(\"general.config.filename\", \"pmvni.cfg\");", prefs);
            Assert.Contains("general.config.sandbox_enabled\", false", prefs);
            // O autoconfig ignora a primeira linha do arquivo: ela precisa ser comentário.
            Assert.StartsWith("// ", cfg);
            Assert.DoesNotContain("\r", cfg);
            Assert.Contains("\"mail-startup-done\"", cfg);
            Assert.Contains("copyMessages(", cfg);
            Assert.Contains("fccReplyFollowsParent = false", cfg);
            Assert.Contains("PMVNI_EDITOR_NAV", cfg);
            Assert.Contains("PMVNI_EDITOR_THEME", cfg);
            Assert.Contains("@layer pmvni-editor", cfg);
            var antes = File.GetLastWriteTimeUtc(Path.Combine(pasta, "Correio", CorreioSoImap.NomeCfg));
            InstalacaoCorreio.ConfigurarServidorMunicipal(exe);
            Assert.Equal(antes, File.GetLastWriteTimeUtc(Path.Combine(pasta, "Correio", CorreioSoImap.NomeCfg)));
            Assert.Empty(Directory.GetFiles(pasta, "*.tmp", SearchOption.AllDirectories));

            var node = Environment.GetEnvironmentVariable("PATH")!.Split(Path.PathSeparator)
                .Select(d => Path.Combine(d.Trim('"'), "node.exe")).FirstOrDefault(File.Exists);
            if (node is null) return;
            var copia = Path.Combine(pasta, "cfg.js");
            File.WriteAllText(copia, cfg);
            using var p = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(node, [Path.Combine(AppContext.BaseDirectory, "correio-imap.cjs"), copia])
                { UseShellExecute = false, RedirectStandardError = true, CreateNoWindow = true })!;
            var erro = p.StandardError.ReadToEnd();
            p.WaitForExit();
            Assert.True(p.ExitCode == 0, erro);
        }
        finally { Directory.Delete(pasta, true); }
    }

    /// <summary>2026-12-11: a cada abertura o Editor confere se a personalização está valendo no perfil (não só se os arquivos existem)
    /// e refaz o que faltar: o bloco do user.js que liga o userChrome.css e as folhas de estilo. A extensão só conta como ativa se estiver
    /// registrada, ativa e na versão do pacote.</summary>
    [Fact]
    public async Task personalizacao_e_conferida_e_refeita_a_cada_abertura()
    {
        var dados = Directory.CreateTempSubdirectory("pmvni-correio-tema-").FullName;
        try
        {
            var raiz = Path.Combine(dados, "PMVNI", "Correio");
            var exe = InstalacaoCorreio.Executavel(raiz);
            var tema = InstalacaoCorreio.PastaDoTema(raiz);
            var perfil = Path.Combine(raiz, "Perfil");
            Directory.CreateDirectory(Path.GetDirectoryName(exe)!);
            File.WriteAllText(exe, "teste");
            Directory.CreateDirectory(Path.Combine(tema, "chrome", "Icons"));
            File.WriteAllText(Path.Combine(tema, "chrome", "userChrome.css"), "novo");
            File.WriteAllText(Path.Combine(tema, "chrome", "Icons", "a.svg"), "<svg/>");
            File.WriteAllText(Path.Combine(tema, "Preferencias.txt"), "widget.windows.mica = true\nlinha ignorada\npdfjs.defaultZoomValue = \"page-width\"\n");
            File.WriteAllText(Path.Combine(tema, "cartoes-fluent-1.5.19.xpi"), "xpi");
            Directory.CreateDirectory(Path.Combine(perfil, "chrome"));
            Directory.CreateDirectory(Path.Combine(perfil, "extensions"));
            File.WriteAllText(Path.Combine(perfil, "chrome", "userChrome.css"), "velho");
            File.WriteAllText(Path.Combine(perfil, "user.js"), "user_pref(\"minha.preferencia\", 1);\r\n");
            var registro = Path.Combine(perfil, "extensions.json");
            static string Registro(string versao, bool ativa) =>
                "{\"addons\":[{\"id\":\"outra@exemplo\",\"active\":true},{\"id\":\"cartoes-fluent@local.invalid\",\"version\":\"" + versao +
                "\",\"active\":" + (ativa ? "true" : "false") + ",\"userDisabled\":false,\"appDisabled\":" + (ativa ? "false" : "true") + "}]}";

            // Sem o arquivo da extensão no perfil, ou sem registro, ela não está ativa.
            File.WriteAllText(registro, Registro("1.5.19", true));
            Assert.False(InstalacaoCorreio.ExtensaoAtiva(perfil, tema));
            File.WriteAllText(Path.Combine(perfil, "extensions", "cartoes-fluent@local.invalid.xpi"), "xpi");
            Assert.True(InstalacaoCorreio.ExtensaoAtiva(perfil, tema));
            // Registro ativo, mesma versão e tamanho, conteúdo divergente. Sem instalador, falhar antes de esperar 60 s.
            var pacotePerfil = Path.Combine(perfil, "extensions", "cartoes-fluent@local.invalid.xpi");
            File.WriteAllText(pacotePerfil, "xxx");
            Assert.False(InstalacaoCorreio.ExtensaoAtiva(perfil, tema));
            File.WriteAllText(registro, Registro("1.5.18", true));
            File.WriteAllText(pacotePerfil, "xpi");
            Assert.False(InstalacaoCorreio.ExtensaoAtiva(perfil, tema));
            File.WriteAllText(registro, Registro("1.5.19", false));
            Assert.False(InstalacaoCorreio.ExtensaoAtiva(perfil, tema));
            File.WriteAllText(registro, Registro("1.5.19", true));

            // Com a extensão ativa, só o user.js e as folhas de estilo são refeitos (sem Instalar.ps1 no pacote de teste, nada mais roda).
            var feito = await InstalacaoCorreio.ConferirPersonalizacaoAsync(raiz, dados);
            Assert.Equal(2, feito.Count);
            var usuario = File.ReadAllText(Path.Combine(perfil, "user.js"));
            Assert.StartsWith("user_pref(\"minha.preferencia\", 1);", usuario);
            Assert.Contains("// PMVNI-TEMA INICIO\r\nuser_pref(\"toolkit.legacyUserProfileCustomizations.stylesheets\", true);\r\n", usuario);
            Assert.Contains("user_pref(\"widget.windows.mica\", true);", usuario);
            Assert.Contains("user_pref(\"pdfjs.defaultZoomValue\", \"page-width\");", usuario);
            Assert.DoesNotContain("ignorada", usuario);
            Assert.EndsWith("// PMVNI-TEMA FIM\r\n", usuario);
            Assert.Equal("novo", File.ReadAllText(Path.Combine(perfil, "chrome", "userChrome.css")));
            Assert.Equal("<svg/>", File.ReadAllText(Path.Combine(perfil, "chrome", "Icons", "a.svg")));

            File.WriteAllText(pacotePerfil, "");
            var erro = await Assert.ThrowsAsync<IOException>(() => InstalacaoCorreio.ConferirPersonalizacaoAsync(raiz, dados));
            Assert.Contains("instalador do tema", erro.Message);
            File.WriteAllText(pacotePerfil, "xpi");

            // Em dia: nada é regravado.
            Assert.Empty(await InstalacaoCorreio.ConferirPersonalizacaoAsync(raiz, dados));
            Assert.Equal(usuario, File.ReadAllText(Path.Combine(perfil, "user.js")));

            // O bloco perdeu a linha que liga o userChrome.css: volta, sem duplicar o bloco.
            File.WriteAllText(Path.Combine(perfil, "user.js"), usuario.Replace("user_pref(\"toolkit.legacyUserProfileCustomizations.stylesheets\", true);\r\n", ""));
            Assert.Single(await InstalacaoCorreio.ConferirPersonalizacaoAsync(raiz, dados));
            Assert.Equal(usuario, File.ReadAllText(Path.Combine(perfil, "user.js")));
            Assert.Empty(Directory.GetFiles(raiz, "*.tmp", SearchOption.AllDirectories));

            // A política da pasta do programa desliga a atualização própria do Thunderbird.
            InstalacaoCorreio.ConfigurarServidorMunicipal(exe);
            Assert.Contains("\"DisableAppUpdate\": true", File.ReadAllText(Path.Combine(Path.GetDirectoryName(exe)!, "distribution", "policies.json")));
        }
        finally { Directory.Delete(dados, true); }
    }
}
