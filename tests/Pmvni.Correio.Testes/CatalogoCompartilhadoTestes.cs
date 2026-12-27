using System.Text.Json;

namespace Pmvni.Correio.Testes;

public sealed class CatalogoCompartilhadoTestes
{
    const string Casa = "perfil-local-casa", Trabalho = "perfil-local-trabalho", Outra = "outra-caixa";
    const string Chave = "Equipe=20Norte";

    sealed class Diario : ICatalogoRemoto
    {
        public List<string> Registros { get; } = [];
        public bool Offline { get; set; }
        public bool PerderConfirmacao { get; set; }

        public Task<IReadOnlyList<string>> LerCatalogoAsync(CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            if (Offline) throw new IOException();
            return Task.FromResult<IReadOnlyList<string>>(Registros.ToArray());
        }

        public Task AcrescentarCatalogoAsync(string json, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            if (Offline) throw new IOException();
            Registros.Add(json);
            if (PerderConfirmacao) throw new IOException();
            return Task.CompletedTask;
        }
    }

    static Etiqueta Equipe(string id) => new(id, Chave, "Núcleo Norte", "#2563EB", TipoEtiqueta.Responsavel, 8)
        { OrigemCor = OrigemCorEtiqueta.Local };

    static Preferencias Estacao(string id, params Etiqueta[] etiquetas)
    {
        var conta = new Conta(id, "equipe@laboratorio.invalid", new("imap.invalid", 993, "acesso-privado"),
            new("smtp.invalid", 465, "acesso-privado"))
        {
            Identidades = [new("Nome privado", "equipe@laboratorio.invalid", "assinatura-privada")]
        };
        return new()
        {
            Contas = [conta, conta with { Id = Outra, Endereco = "outra@laboratorio.invalid" }],
            Etiquetas = [.. etiquetas, Equipe(Outra) with { Nome = "etiqueta-privada" }],
            Regras = [new(id, "regra-privada", "", "", "assunto-privado", null, Chave)]
        };
    }

    static Preferencias Reabrir(Preferencias opcoes) =>
        JsonSerializer.Deserialize<Preferencias>(JsonSerializer.Serialize(opcoes))!;

    static Etiqueta Unica(Preferencias opcoes, string id) => Assert.Single(opcoes.Etiquetas, e => e.ContaId == id);

    static Task<Preferencias> Sincronizar(Preferencias opcoes, Diario remoto) =>
        CatalogoCompartilhado.SincronizarAsync(opcoes, opcoes.Contas[0].Id, remoto, default);

    static void ConferirMetadados(string registro)
    {
        using var documento = JsonDocument.Parse(registro);
        var raiz = documento.RootElement;
        Assert.Equal(["Itens", "Versao"], raiz.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal));
        foreach (var item in raiz.GetProperty("Itens").EnumerateArray())
        {
            Assert.Equal(["Campos", "Chave", "Cor", "Id", "Nome", "Ordem", "Tipo"],
                item.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal));
            Assert.True(item.GetProperty("Id").TryGetGuid(out _));
        }
        foreach (var privado in new[] { Casa, Trabalho, Outra, ".invalid", "privad" })
            Assert.DoesNotContain(privado, registro, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task ResponsavelLegadoAnunciadoNaEntradaApareceNoOutroComputadorSemCarregarMensagens()
    {
        var remoto = new Diario();
        var casa = await CatalogoCompartilhado.SincronizarAsync(Estacao(Casa), Casa, remoto, default,
            ["processos=20equipe=20norte", "keyword-legada", "\\Seen"]);
        var trabalho = await Sincronizar(Estacao(Trabalho), remoto);
        var recebida = Unica(trabalho, Trabalho);
        Assert.Equal("processos equipe norte", recebida.Nome);
        Assert.Equal(TipoEtiqueta.Responsavel, recebida.Tipo);
        Assert.Equal(Unica(casa, Casa).Cor, recebida.Cor);
        Assert.Single(remoto.Registros);
    }

    [Fact]
    public async Task PrimeiraSincronizacaoUneEtiquetasExistentesSemExporContasNemReenviarOCache()
    {
        var remoto = new Diario();
        var categoria = new Etiqueta(Trabalho, "urgente", "Urgente", "#CD333C", TipoEtiqueta.Categoria, 3);
        var casa = Estacao(Casa, Equipe(Casa));
        casa = CatalogoCompartilhado.Editar(casa, Unica(casa, Outra) with { Cor = "#669111" }, somenteCor: true);
        casa = await Sincronizar(casa, remoto);
        var trabalho = await Sincronizar(Estacao(Trabalho, categoria), remoto);
        casa = await Sincronizar(Reabrir(casa), remoto);
        Assert.Equal(Outra, Assert.Single(casa.EdicoesEtiquetas).ContaId);
        Assert.Equal("#669111", Unica(casa, Outra).Cor);
        foreach (var (opcoes, id) in new[] { (casa, Casa), (trabalho, Trabalho) })
        {
            Assert.Equal(3, opcoes.Etiquetas.Length);
            Assert.Equal("etiqueta-privada", Unica(opcoes, Outra).Nome);
            var recebidas = opcoes.Catalogo(id, []).OrderBy(e => e.Ordem).ToArray();
            Assert.Equal([categoria.Chave, Chave], recebidas.Select(e => e.Chave));
            Assert.Equal([categoria.Nome, Equipe(id).Nome], recebidas.Select(e => e.Nome));
            Assert.Equal([categoria.Cor, Equipe(id).Cor], recebidas.Select(e => e.Cor));
            Assert.Equal([TipoEtiqueta.Categoria, TipoEtiqueta.Responsavel], recebidas.Select(e => e.Tipo));
            Assert.Equal([3, 8], recebidas.Select(e => e.Ordem));
        }

        Assert.NotEmpty(remoto.Registros);
        Assert.All(remoto.Registros, ConferirMetadados);
        int gravacoes = remoto.Registros.Count;
        trabalho = await Sincronizar(Reabrir(trabalho), remoto);
        await Sincronizar(Reabrir(casa), remoto);
        Assert.Same(trabalho, await Sincronizar(trabalho, remoto));
        Assert.Equal(gravacoes, remoto.Registros.Count);
    }

    [Fact]
    public async Task ChaveImapComOutraCaixaDeLetrasAtualizaUmaUnicaEtiquetaNaContaCerta()
    {
        var remoto = new Diario();
        var casa = await Sincronizar(Estacao(Casa, Equipe(Casa)), remoto);
        var antiga = Equipe(Trabalho) with { Chave = Chave.ToLowerInvariant(), Nome = "Nome antigo" };
        var trabalho = await Sincronizar(Estacao(Trabalho, antiga), remoto);
        Assert.Equal(Equipe(Casa).Nome, Unica(trabalho, Trabalho).Nome);
        trabalho = CatalogoCompartilhado.Editar(trabalho, antiga with { Chave = Chave.ToUpperInvariant(), Nome = "Plantão" });
        trabalho = await Sincronizar(Reabrir(trabalho), remoto);
        casa = await Sincronizar(casa, remoto);
        Assert.Equal("Plantão", Unica(trabalho, Trabalho).Nome);
        Assert.Equal("Plantão", Unica(casa, Casa).Nome);
        Assert.Equal("etiqueta-privada", Unica(casa, Outra).Nome);
    }

    [Fact]
    public async Task GmailDistingueCaminhosComMesmaFolhaEMaiusculasAposAtualizarPastas()
    {
        PastaRemota[] pastas = [new("Área/A") { Gmail = true }, new("Área/a") { Gmail = true }, new("Setor/A") { Gmail = true }];
        var remoto = new Diario();
        var casa = Estacao(Casa).ComMarcadores(Casa, pastas);
        var trabalho = Estacao(Trabalho).ComMarcadores(Trabalho, pastas);
        string[] cores = ["#123456", "#654321", "#FF00FF"];
        for (int i = 0; i < pastas.Length; i++)
        {
            var marca = casa.Catalogo(Casa, []).Single(e => e.Chave == pastas[i].Nome);
            casa = CatalogoCompartilhado.Editar(casa, marca with { Cor = cores[i] }, somenteCor: true);
        }
        await Sincronizar(casa, remoto);
        trabalho = (await Sincronizar(trabalho, remoto)).ComMarcadores(Trabalho, pastas);
        var recebidas = trabalho.Catalogo(Trabalho, []).ToDictionary(e => e.Chave);
        Assert.Equal(3, recebidas.Count);
        Assert.Equal(cores, pastas.Select(p => recebidas[p.Nome].Cor));
        Assert.All(recebidas.Values, e => Assert.True(e.MarcadorGmail));
    }

    [Fact]
    public async Task CorEscolhidaOfflineSobreviveAoReinicioEPreservaEdicaoRemotaDoNomeTipoEOrdem()
    {
        var remoto = new Diario();
        var casa = await Sincronizar(Estacao(Casa, Equipe(Casa)), remoto);
        var trabalho = await Sincronizar(Estacao(Trabalho), remoto);
        remoto.Offline = true;
        var cor = Unica(casa, Casa) with { Cor = "#537E9C", Nome = "Nome da projeção local" };
        casa = CatalogoCompartilhado.Editar(casa, cor, somenteCor: true);
        Assert.Equal(Equipe(Casa).Nome, Unica(casa, Casa).Nome);
        Assert.Equal(cor.Cor, Unica(casa, Casa).Cor);
        var original = JsonSerializer.Serialize(casa);
        await Assert.ThrowsAsync<IOException>(() => Sincronizar(casa, remoto));
        Assert.Equal(original, JsonSerializer.Serialize(casa));

        remoto.Offline = false;
        var renomeada = Unica(trabalho, Trabalho) with { Nome = "Acompanhar", Tipo = TipoEtiqueta.Categoria, Ordem = 17 };
        trabalho = await Sincronizar(CatalogoCompartilhado.Editar(trabalho, renomeada), remoto);
        casa = await Sincronizar(Reabrir(casa), remoto);
        trabalho = await Sincronizar(trabalho, remoto);
        foreach (var etiqueta in new[] { Unica(casa, Casa), Unica(trabalho, Trabalho) })
        {
            Assert.Equal(cor.Cor, etiqueta.Cor);
            Assert.Equal(renomeada.Nome, etiqueta.Nome);
            Assert.Equal(renomeada.Tipo, etiqueta.Tipo);
            Assert.Equal(renomeada.Ordem, etiqueta.Ordem);
        }
        int gravacoes = remoto.Registros.Count;
        await Sincronizar(Reabrir(casa), remoto);
        Assert.Equal(gravacoes, remoto.Registros.Count);
    }

    [Fact]
    public async Task ConflitoUsaOrdemDeGravacaoNoDiarioMesmoComEdicoesLocaisEmOrdemInversa()
    {
        var remoto = new Diario();
        var casa = await Sincronizar(Estacao(Casa, Equipe(Casa)), remoto);
        var trabalho = await Sincronizar(Estacao(Trabalho), remoto);
        trabalho = CatalogoCompartilhado.Editar(trabalho, Unica(trabalho, Trabalho) with { Nome = "Última gravação" });
        casa = CatalogoCompartilhado.Editar(casa, Unica(casa, Casa) with { Nome = "Primeira gravação" });
        casa = await Sincronizar(casa, remoto);
        Assert.Equal("Primeira gravação", Unica(casa, Casa).Nome);
        trabalho = await Sincronizar(trabalho, remoto);
        int gravacoes = remoto.Registros.Count;
        casa = await Sincronizar(Reabrir(casa), remoto);
        Assert.Equal("Última gravação", Unica(casa, Casa).Nome);
        Assert.Equal("Última gravação", Unica(trabalho, Trabalho).Nome);
        Assert.Equal(gravacoes, remoto.Registros.Count);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AppendAceitoSemConfirmacaoNaoDuplicaNemDesfazAlteracaoPosterior(bool outraEdicao)
    {
        var remoto = new Diario();
        var casa = await Sincronizar(Estacao(Casa, Equipe(Casa)), remoto);
        int inicio = remoto.Registros.Count;
        casa = CatalogoCompartilhado.Editar(casa, Unica(casa, Casa) with { Nome = "Revisão" });
        var pendente = JsonSerializer.Serialize(casa);
        remoto.PerderConfirmacao = true;
        await Assert.ThrowsAsync<IOException>(() => Sincronizar(casa, remoto));
        Assert.Equal(pendente, JsonSerializer.Serialize(casa));
        Assert.Equal(inicio + 1, remoto.Registros.Count);

        remoto.PerderConfirmacao = false;
        var trabalho = await Sincronizar(Estacao(Trabalho), remoto);
        Assert.Equal("Revisão", Unica(trabalho, Trabalho).Nome);
        if (outraEdicao)
        {
            var posterior = Unica(trabalho, Trabalho) with { Nome = "Aprovado" };
            await Sincronizar(CatalogoCompartilhado.Editar(trabalho, posterior), remoto);
        }
        casa = await Sincronizar(Reabrir(casa), remoto);
        Assert.Equal(outraEdicao ? "Aprovado" : "Revisão", Unica(casa, Casa).Nome);
        Assert.Empty(casa.EdicoesEtiquetas);
        Assert.Equal(inicio + (outraEdicao ? 2 : 1), remoto.Registros.Count);
        Assert.All(remoto.Registros, ConferirMetadados);
    }

    [Theory]
    [InlineData("{")]
    [InlineData("null")]
    [InlineData("{}")]
    [InlineData("""{"Versao":1,"Itens":[{"Chave":"teste","Nome":"Teste","Cor":"invalida","Tipo":0,"Ordem":0,"Campos":15}]}""")]
    public async Task DocumentoInvalidoInterrompeLeituraSemAlterarCacheOuAcrescentarPendencias(string invalido)
    {
        var remoto = new Diario();
        var casa = await Sincronizar(Estacao(Casa, Equipe(Casa)), remoto);
        casa = CatalogoCompartilhado.Editar(casa, Unica(casa, Casa) with { Nome = "Pendente" });
        remoto.Registros.Add(invalido);
        int gravacoes = remoto.Registros.Count;
        var antes = JsonSerializer.Serialize(casa);
        await Assert.ThrowsAsync<InvalidDataException>(() => Sincronizar(casa, remoto));
        Assert.Equal(antes, JsonSerializer.Serialize(casa));
        Assert.Equal(gravacoes, remoto.Registros.Count);
    }
}
