using Pmvni.App;
using Xunit;

namespace Pmvni.Revisao.Testes;

public class SessaoSitesTestes
{
    const Modulo Site = Modulo.Gpi;
    static readonly string Host = new Uri(Modulos.Endereco(Site)).Host;
    static CookieSite Cookie(string nome) => new(nome, "fictício", Host, "/", true, true, 1);

    [Fact]
    public void saida_local_so_e_revertida_com_consentimento_documento_valido_e_cookie_exclusivo()
    {
        if (!OperatingSystem.IsWindows()) return;
        using var pasta = Ambiente.PastaDeTeste("sessao-local");
        var meu = Cookie("do-portal");
        var compartilhado = meu with { Dominio = ".el.com.br" };
        var externo = meu with { Dominio = "identidade.exemplo.invalid" };
        var outro = meu with { Dominio = "outro." + Host };
        Assert.True(CofreSites.Exclusivo(Site, meu.Dominio));
        Assert.False(CofreSites.Exclusivo(Site, compartilhado.Dominio));
        Assert.False(CofreSites.Exclusivo(Site, externo.Dominio));
        Assert.False(CofreSites.Exclusivo(Site, outro.Dominio));
        CofreSites.GuardarCookies(pasta, Modulo.Essencial, [externo]);
        CofreSites.Sair(pasta, Site);
        Assert.False(CofreSites.LembrarSessao(pasta, Site, [meu], documentoValido: true, confirmado: false));
        Assert.False(CofreSites.LembrarSessao(pasta, Site, [meu], documentoValido: false, confirmado: true));
        Assert.False(CofreSites.LembrarSessao(pasta, Site, [compartilhado, externo], true, true));
        Assert.True(CofreSites.Saiu(pasta, Site));
        Assert.Empty(CofreSites.LerCookies(pasta, Site));
        Assert.True(CofreSites.LembrarSessao(pasta, Site, [externo, meu, compartilhado], true, true));
        Assert.Equal(meu, Assert.Single(CofreSites.LerCookies(pasta, Site)));
        Assert.False(CofreSites.Saiu(pasta, Site));
        CofreSites.Sair(pasta, Site);
        Assert.Equal(externo, Assert.Single(CofreSites.LerCookies(pasta, Modulo.Essencial)));
    }

    [Fact]
    public async Task nova_entrada_recupera_falha_transitoria_e_parcial_sem_substituir_sessao_atual()
    {
        var restauracao = new RestauracaoSites();
        var chamadas = 0;
        var repostos = new List<string>();
        Task<IEnumerable<ChaveCookieSite>> Perfil()
        {
            if (++chamadas == 1) throw new IOException();
            return Task.FromResult<IEnumerable<ChaveCookieSite>>([new(Host.ToUpperInvariant(), "/", "presente")]);
        }
        Task<ResultadoRestauracao> Entrar() => restauracao.TentarAsync(Perfil,
            () => [Cookie("presente"), Cookie("primeiro"), Cookie("segundo")], c =>
            {
                if (c.Nome == "segundo" && chamadas == 2) throw new InvalidOperationException();
                repostos.Add(c.Nome);
            }, _ => { });
        Assert.Equal(ResultadoRestauracao.Falha, await Entrar());
        Assert.Equal(ResultadoRestauracao.Parcial, await Entrar());
        Assert.Equal(["primeiro"], repostos);
        Assert.Equal(ResultadoRestauracao.Completa, await Entrar());
        Assert.Equal(["primeiro", "segundo"], repostos);
        Assert.Equal(ResultadoRestauracao.Completa, await Entrar());
        Assert.Equal(3, chamadas);
    }

    [Fact]
    public async Task tentativas_simultaneas_compartilham_a_leitura_e_respeitam_saida_durante_a_espera()
    {
        var restauracao = new RestauracaoSites();
        var ler = new TaskCompletionSource<IEnumerable<ChaveCookieSite>>(TaskCreationOptions.RunContinuationsAsynchronously);
        var saiu = false;
        var chamadas = 0;
        var repostos = 0;
        Task<ResultadoRestauracao> Entrar() => restauracao.TentarAsync(() => { chamadas++; return ler.Task; },
            () => saiu ? [] : [Cookie("fictício")], _ => repostos++, _ => { });
        var a = Entrar();
        var b = Entrar();
        saiu = true;
        ler.SetResult([]);
        Assert.Equal(ResultadoRestauracao.Completa, await a);
        Assert.Equal(ResultadoRestauracao.Completa, await b);
        Assert.Equal(1, chamadas);
        Assert.Equal(0, repostos);
    }

    [Fact]
    public async Task candidata_invalida_preserva_a_anterior_e_falha_no_perfil_reinstala_a_copia_valida()
    {
        using var pasta = Ambiente.PastaDeTeste("extensao-sites");
        var destino = Directory.CreateDirectory(Path.Combine(pasta, "ativa")).FullName;
        var origem = Directory.CreateDirectory(Path.Combine(pasta, "candidata")).FullName;
        string Manifesto(string dir) => Path.Combine(dir, "manifest.json");
        const string anterior = """{"name":"Teste","version":"1.0","manifest_version":3}""";
        const string candidata = """{"name":"Teste","version":"2.0","manifest_version":3}""";
        File.WriteAllText(Manifesto(destino), anterior);
        File.WriteAllText(Manifesto(origem), "{}");
        var ativa = anterior;
        var recusada = true;
        var remocoes = 0;
        Task<EstadoExtensaoSite> Instalar() => ExtensaoSite.AtualizarAsync(origem, destino, true,
            () => { remocoes++; ativa = ""; return Task.CompletedTask; },
            () =>
            {
                var manifesto = File.ReadAllText(Manifesto(destino));
                if (recusada && manifesto == candidata) throw new IOException();
                ativa = manifesto;
                return Task.CompletedTask;
            }, _ => { });
        Assert.Equal(EstadoExtensaoSite.AnteriorMantida, await Instalar());
        Assert.Equal(0, remocoes);
        Assert.Equal(anterior, ativa);
        File.WriteAllText(Manifesto(origem), candidata);
        Assert.Equal(EstadoExtensaoSite.AnteriorMantida, await Instalar());
        Assert.Equal(1, remocoes);
        Assert.Equal(anterior, ativa);
        Assert.Equal(anterior, File.ReadAllText(Manifesto(destino)));
        recusada = false;
        Assert.Equal(EstadoExtensaoSite.Atualizada, await Instalar());
        Assert.Equal(candidata, ativa);
    }
}
