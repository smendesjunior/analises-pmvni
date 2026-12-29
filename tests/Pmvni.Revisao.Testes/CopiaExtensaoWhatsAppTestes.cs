using System.Text.Json;
using Pmvni.App;
using Xunit;

namespace Pmvni.Revisao.Testes;

public class CopiaExtensaoWhatsAppTestes : IDisposable
{
    readonly string raiz = Directory.CreateTempSubdirectory("pmvni-extensao-").FullName;
    string Origem => Path.Combine(raiz, "Origem");
    string Copias => Path.Combine(raiz, "Copias");
    string Destino => Path.Combine(Copias, "original_1.0");
    string Conteudo => File.ReadAllText(Path.Combine(Destino, "script.js"));

    public CopiaExtensaoWhatsAppTestes()
    {
        Directory.CreateDirectory(Path.Combine(Origem, "_metadata"));
        Directory.CreateDirectory(Destino);
        File.WriteAllText(Path.Combine(Origem, "script.js"), "nova");
        File.WriteAllText(Path.Combine(Destino, "script.js"), "anterior");
    }

    public void Dispose() => Directory.Delete(raiz, recursive: true);

    [Fact]
    public void reconhece_a_extensao_pela_copia_importada_quando_o_webview_troca_o_id()
    {
        Assert.True(CopiaExtensaoWhatsApp.Identificar("outro", Destino, "original", Copias));
        Assert.True(CopiaExtensaoWhatsApp.Identificar("outro", Destino + Path.DirectorySeparatorChar, "original", Copias));
        Assert.True(CopiaExtensaoWhatsApp.Identificar("original", Origem, "original", Copias));
        Assert.False(CopiaExtensaoWhatsApp.Identificar("outro", Path.Combine(Origem, "original_1.0"), "original", Copias));
        Assert.False(CopiaExtensaoWhatsApp.Identificar("outro", Path.Combine(Copias, "original2_1.0"), "original", Copias));
    }

    [Fact]
    public void reconhece_o_id_da_extensao_pela_chave_antes_de_instalar()
    {
        using var manifesto = JsonDocument.Parse("""{"key":"YWJj"}""");
        Assert.True(CopiaExtensaoWhatsApp.EhAtendimentoAntigo(manifesto.RootElement, id => id == "lkhibglpipabmpokebebeanofnkocccd"));
        Assert.False(CopiaExtensaoWhatsApp.EhAtendimentoAntigo(manifesto.RootElement, id => id == "outra"));
    }

    [Fact]
    public void sem_chave_so_reconhece_o_pacote_antigo_completo()
    {
        using var pacote = JsonDocument.Parse("""
            {
                "description": "Assinatura, atendentes, atalhos e backup Google para o WhatsApp Web.",
                "options_page": "login.html",
                "action": { "default_popup": "popup.html" },
                "background": { "service_worker": "background.js" }
            }
            """);
        using var outro = JsonDocument.Parse("""{"key":"!", "options_page":"login.html", "action":{"default_popup":"popup.html"}}""");
        Assert.True(CopiaExtensaoWhatsApp.EhAtendimentoAntigo(pacote.RootElement, _ => false));
        Assert.False(CopiaExtensaoWhatsApp.EhAtendimentoAntigo(outro.RootElement, _ => true));
    }

    [Fact]
    public async Task erro_ao_ler_a_origem_nao_remove_a_extensao_instalada()
    {
        var liberou = false;
        await Assert.ThrowsAsync<DirectoryNotFoundException>(() => CopiaExtensaoWhatsApp.InstalarAsync(
            Path.Combine(Origem, "indisponivel"), Destino, () => { liberou = true; return Task.CompletedTask; }, () => Task.FromResult(true)));
        Assert.False(liberou);
        Assert.Equal("anterior", Conteudo);
        Assert.Single(Directory.GetDirectories(Copias));
    }

    [Fact]
    public async Task recusa_do_webview_recupera_a_copia_e_permite_tentar_novamente()
    {
        await Assert.ThrowsAsync<IOException>(() => CopiaExtensaoWhatsApp.InstalarAsync(
            Origem, Destino, () => Task.CompletedTask, () => Task.FromException<bool>(new IOException("Recusada"))));
        Assert.Equal("anterior", Conteudo);
        Assert.Single(Directory.GetDirectories(Copias));
        var lida = await CopiaExtensaoWhatsApp.InstalarAsync(Origem, Destino, () => Task.CompletedTask, () => Task.FromResult(Conteudo));
        Assert.Equal("nova", lida);
        Assert.False(Directory.Exists(Path.Combine(Destino, "_metadata")));
        Assert.Single(Directory.GetDirectories(Copias));
    }
}
