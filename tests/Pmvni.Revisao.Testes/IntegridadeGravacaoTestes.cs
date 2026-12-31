using System.Text.Json.Nodes;
using Pmvni.App;
using Xunit;

namespace Pmvni.Revisao.Testes;

public sealed class IntegridadeGravacaoTestes : IDisposable
{
    readonly PastaTeste pasta = new(Directory.CreateTempSubdirectory("pmvni-gravacao-").FullName);
    string Arquivo => Path.Combine(pasta, "teste.rpmvni");
    static readonly DateTimeOffset Inicio = DateTimeOffset.UnixEpoch;
    static readonly InfoTrava Dono = new("Estação", "Teste", Environment.ProcessId, Inicio, Inicio);
    static readonly RegistroHistorico Registro = new(1, Inicio, "Teste", "editar", null, null, null, null, null);

    static ConteudoPacote Conteudo(string versao) => new(
        new Manifesto("1.0.0", versao, 1, new string('a', 64), Inicio, new Dictionary<string, string>()),
        "{}"u8.ToArray(), new Projeto { Documento = new JsonObject { ["itens"] = new JsonArray() } },
        [], new Dictionary<string, byte[]>());

    [Fact]
    public void Diario_parcial_informa_o_ultimo_registro_e_preserva_a_cauda()
    {
        using (var d = Diario.Iniciar(pasta, Arquivo, "versao")) d.Registrar(Registro);
        var caminho = Diario.CaminhoDe(pasta, Arquivo);
        File.AppendAllText(caminho, "incompleto\n" + HistoricoJsonl.Linha(Registro with { N = 2 }));
        var original = File.ReadAllBytes(caminho);
        var rec = Diario.Ler(pasta, Arquivo, "versao", out var aviso);
        var decisao = RecuperacaoAbertura.Decidir(rec, [], aviso);
        Assert.Equal(AcaoRecuperacao.Perguntar, decisao.Acao);
        Assert.Equal(1, decisao.Comandos);
        Assert.Contains("linha 3", decisao.Motivo);
        Assert.Contains("número 1", decisao.Motivo);
        Assert.Equal(original, File.ReadAllBytes(Diario.Arquivar(pasta, Arquivo)));
    }

    [Fact]
    public void Diario_bloqueado_e_cabecalho_invalido_nao_parecem_ausencia_de_alteracoes()
    {
        using var d = new DiarioDaSessao(pasta);
        Assert.True(d.Iniciar(Arquivo, "v", []));
        d.Fechar(true);
        var caminho = Diario.CaminhoDe(pasta, Arquivo);
        File.WriteAllText(caminho, "inválido");
        using (File.Open(caminho, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            Assert.Null(Diario.Ler(pasta, Arquivo, "v", out var falha));
            Assert.Contains("Não foi possível ler", falha);
            Assert.False(d.Iniciar(Arquivo, "v", []));
            Assert.False(d.Fechar(false));
        }
        Assert.Null(Diario.Ler(pasta, Arquivo, "v", out var aviso));
        Assert.Contains("cabeçalho", aviso);
        Assert.Equal("inválido", File.ReadAllText(caminho));
    }

    [Fact]
    public void Descarte_apos_falha_de_escrita_remove_tambem_o_prefixo()
    {
        static IEnumerable<RegistroHistorico> ComFalha()
        {
            yield return Registro;
            throw new IOException("gravação interrompida");
        }
        using var d = new DiarioDaSessao(pasta);
        Assert.False(d.Iniciar(Arquivo, "v", ComFalha()));
        Assert.False(d.Ativo);
        Assert.Single(Diario.Ler(pasta, Arquivo, "v")!.Registros);
        Assert.True(d.Fechar(false));
        Assert.Null(Diario.Ler(pasta, Arquivo, "v", out var aviso));
        Assert.Null(aviso);
    }

    [Fact]
    public void Mesmo_pid_e_instante_nao_autorizam_uma_sessao_anterior_a_gravar()
    {
        var baseDisco = Pacote.Gravar(Arquivo, Conteudo("inicial"), null);
        using var antiga = Trava.Adquirir(Arquivo, Dono, () => Inicio).Adquirida!;
        File.Delete(Trava.CaminhoDe(Arquivo));
        using var nova = Trava.Adquirir(Arquivo, Dono, () => Inicio).Adquirida!;
        Assert.False(antiga.Bater());
        Assert.Throws<TravaPerdidaException>(() => Pacote.Gravar(Arquivo, Conteudo("antiga"), baseDisco, trava: antiga));
        antiga.Dispose();
        Assert.True(nova.Bater());
        Assert.True(baseDisco.MesmoConteudo(EstadoDisco.Ler(Arquivo)));
        Pacote.Gravar(Arquivo, Conteudo("nova"), baseDisco, trava: nova);
        Assert.Equal("nova", Pacote.Ler(Arquivo).Conteudo.Manifesto.AppVersao);
    }

    [Fact]
    public async Task Fila_confere_posse_na_hora_de_gravar()
    {
        var disco = Pacote.Gravar(Arquivo, Conteudo("inicial"), null);
        var gravador = new GravadorPacote(Arquivo, disco, () => null);
        await Assert.ThrowsAsync<TravaPerdidaException>(() => gravador.GravarAsync(() => Conteudo("antiga")));
        Assert.True(disco.MesmoConteudo(EstadoDisco.Ler(Arquivo)));
    }

    [Fact]
    public async Task Duas_trocas_da_mesma_base_tem_um_unico_vencedor()
    {
        var disco = Pacote.Gravar(Arquivo, Conteudo("inicial"), null);
        using var barreira = new Barrier(2);
        using var pronto = new ManualResetEventSlim();
        Task<string?> Gravar(string versao) => Task.Run(() =>
        {
            try
            {
                Pacote.Gravar(Arquivo, Conteudo(versao), disco, () =>
                {
                    pronto.Set();
                    Assert.True(barreira.SignalAndWait(TimeSpan.FromSeconds(20)));
                });
                return versao;
            }
            catch (ConflitoNoDiscoException) { return null; }
        });
        var primeira = Gravar("uma");
        Assert.True(pronto.Wait(TimeSpan.FromSeconds(20)));
        var vencedora = Assert.Single((await Task.WhenAll(primeira, Gravar("outra"))).OfType<string>());
        Assert.Equal(vencedora, Pacote.Ler(Arquivo).Conteudo.Manifesto.AppVersao);
        Assert.True(disco.MesmoConteudo(EstadoDisco.Ler(Arquivo + ".bak")));
    }

    public void Dispose() => pasta.Dispose();
}
