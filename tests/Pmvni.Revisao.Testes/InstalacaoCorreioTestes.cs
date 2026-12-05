using Pmvni.App;
using Xunit;

namespace Pmvni.Revisao.Testes;

public class InstalacaoCorreioTestes
{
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
            Assert.Equal(exe, await InstalacaoCorreio.PrepararAsync(kit, dados));
            File.Delete(hash);
            File.Delete(config);
            Assert.Equal(exe, await InstalacaoCorreio.PrepararAsync(kit, dados));
            Assert.True(File.Exists(config));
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
}
