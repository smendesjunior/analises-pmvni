namespace Pmvni.Correio.Testes;

public class ConversasTestes
{
    [Fact]
    public void AlterarPesquisaRepetidaMantemAsOutrasNoLugar()
    {
        var primeira = new VistaSalva("Equipe", "tem:anexo");
        var segunda = primeira with { };
        var outra = VistaSalva.MeusProcessos;
        var opcoes = new Preferencias { Vistas = [primeira, segunda, outra] };
        var editada = segunda with { Nome = "Obras" };
        var resultado = opcoes.AlterarVista(segunda, editada);
        Assert.Equal([primeira, editada, outra], resultado.Vistas);
        Assert.Same(primeira, opcoes.AlterarVista(segunda, null).Vistas[0]);
        Assert.Equal([primeira, outra], opcoes.AlterarVista(segunda, null).Vistas);
        Assert.Throws<InvalidOperationException>(() => resultado.AlterarVista(segunda, null));
        Assert.Throws<ArgumentException>(() => resultado.AlterarVista(null, segunda));
        Assert.Throws<ArgumentException>(() => resultado.AlterarVista(editada, segunda));
        Assert.Throws<ArgumentException>(() => resultado.AlterarVista(null, outra with { Nome = "Outra pasta" }));
    }

    [Fact]
    public void OperadoresIgnoramMaiusculasSemModificarNomesNemTermosLivres()
    {
        const string consulta = "TEM:ANEXO É:NÃO-LIDO IS:STARRED ESTADO:ADIADO pasta:EquipeA \"TEM:ANEXO\"";
        var pesquisa = Pesquisa.Interpretar(consulta);
        Assert.True(pesquisa.Anexos && pesquisa.Remota.NaoLidas && pesquisa.Remota.Estrela);
        Assert.Equal("adiado", pesquisa.Estado);
        Assert.Equal("EquipeA", pesquisa.Pasta);
        Assert.Equal("TEM:ANEXO", pesquisa.Remota.Texto);
        var formulario = Pesquisa.Separar(consulta, paraFormulario: true);
        Assert.True(formulario.Anexos && formulario.NaoLidas && formulario.Estrela);
        Assert.Equal(["ESTADO:ADIADO", "\"TEM:ANEXO\""], formulario.Termos);
    }

    static readonly Etiqueta[] Catalogo = [
        new("a", "antiga", "PROCESSOS JÚNIOR", "#0080ff", TipoEtiqueta.Responsavel),
        new("a", "atual", "PROCESSOS RAFAELA", "#400080", TipoEtiqueta.Responsavel),
        new("a", "urgente", "URGENTE", "#ff0000", TipoEtiqueta.Categoria)];
    static Resumo Mensagem(uint uid, string id, string[] referencias, params string[] etiquetas) =>
        new(new("a", "INBOX", 9, uid), "Processo 007/2026", "Autor <a@example.invalid>", DateTimeOffset.UnixEpoch.AddMinutes(uid))
        { MessageId = id, Referencias = referencias, Etiquetas = etiquetas };
    static readonly Resumo Original = Mensagem(1, "origem", [], "antiga", "urgente");
    static readonly Resumo Resposta = Mensagem(2, "resposta", ["origem"], "atual");
    static readonly Resumo Dupla = Mensagem(3, "dupla", ["resposta"], "antiga", "atual");
    static readonly Resumo Nova = Mensagem(4, "nova", ["origem"]);
    static readonly Resumo Independente = Resposta with { Chave = new("b", "INBOX", 9, 2), Etiquetas = [] };

    [Fact]
    public void DirecaoDoBalaoUsaEnderecoEIdentidadesDaPropriaConta()
    {
        var servidor = new Servidor("mail.exemplo.invalid", 993, "ana");
        var conta = new Conta("a", "ana@exemplo.invalid", servidor, servidor)
        {
            Identidades = [new("Projetos", "projetos@exemplo.invalid")]
        };
        var propria = Original with { De = "Ana <ANA@exemplo.invalid>" };
        var alias = Resposta with { De = "Projetos <projetos@exemplo.invalid>" };
        var externa = Nova with { De = "Projetos <outra@exemplo.invalid>" };
        var conversa = Assert.Single(Conversas.Agrupar([propria, alias, externa], []));
        Assert.Equal([true, true, false], conversa.Cartoes.Select(c => c.Saida(conta)));
        Assert.All(conversa.Cartoes, c => Assert.False(c.Saida(conta with { Id = "b" })));
    }

    [Fact]
    public void DirecaoDoBalaoReconheceCopiaEmEnviadosMesmoDepoisDeRemoverAlias()
    {
        var servidor = new Servidor("mail.exemplo.invalid", 993, "ana");
        var conta = new Conta("a", "ana@exemplo.invalid", servidor, servidor);
        const string enviados = "INBOX.Itens enviados";
        var copia = Original with { Chave = new("a", enviados, 11, 55) };
        var cartao = Assert.Single(Assert.Single(Conversas.Agrupar([copia, Original], [], Original.Chave)).Cartoes);
        Assert.Equal("INBOX", cartao.Mensagem.Chave.Pasta);
        Assert.False(cartao.Saida(conta));
        Assert.False(cartao.Saida(conta, "INBOX"));
        Assert.False(cartao.Saida(conta, "Itens enviados"));
        Assert.False(cartao.Saida(conta with { Id = "b" }, enviados));
        Assert.True(cartao.Saida(conta, enviados));
        Assert.True(cartao.Saida(conta with { Pastas = new() { [FuncaoPasta.Enviados] = enviados } }));
    }

    [Fact]
    public async Task EnviadosReuneAsDuasOrigensDaMesmaContaPaginandoSeparadamente()
    {
        const string principal = "INBOX.Sent", antiga = "INBOX.Enviados";
        PastaRemota[] pastas = [
            new(principal, FuncaoPasta.Enviados), new(antiga) { OutrosEnvios = true },
            new("INBOX", FuncaoPasta.Entrada), new("INBOX.Drafts", FuncaoPasta.Rascunhos),
            new("Outra.Sent") { OutrosEnvios = true, Compartilhada = true },
            new("INBOX.Subpasta.Enviados"), new("Antiga", Selecionavel: false) { OutrosEnvios = true }
        ];
        var origens = PaginaDaLista.OrigensDeEnvios(pastas, principal);
        Assert.Equal([principal, antiga], origens);
        Assert.Equal([antiga], PaginaDaLista.OrigensDeEnvios(pastas, antiga));
        Assert.Empty(PaginaDaLista.OrigensDeEnvios(pastas, "INBOX"));
        Assert.Empty(PaginaDaLista.OrigensDeEnvios(pastas, "INBOX.Drafts"));
        Assert.Empty(PaginaDaLista.OrigensDeEnvios(pastas, "Outra.Sent"));

        await using var remoto = new ServidorEmMemoria();
        void Incluir(Resumo m) => remoto.Itens.Add(m.Chave, (m, ""));
        foreach (string origem in origens)
            for (uint i = 1; i <= (origem == principal ? 16 : 415); i++)
                Incluir(Mensagem(i, $"{origem}.{i}", ["raiz"]) with { Chave = new("a", origem, 4, i) });
        var repetida = remoto.Itens[new("a", principal, 4, 6)].Resumo;
        Incluir(repetida with { Chave = new("a", antiga, 4, 416) });
        var recebidas = new List<Resumo>();
        var cursores = origens.ToDictionary(p => p, _ => new CursorDaLista());
        while (cursores.Count > 0)
        {
            foreach (var (nome, cursor) in cursores.ToArray())
            {
                var pagina = await PaginaDaLista.CarregarAsync(remoto, nome, cursor, default);
                PaginaDaLista.IncluirAusentes(recebidas, pagina.Itens);
                if (pagina.Proxima is { } proxima) cursores[nome] = proxima;
                else cursores.Remove(nome);
            }
        }
        Assert.Equal(432, recebidas.Count);
        var chaves = recebidas.Select(m => m.Chave).ToHashSet();
        var c = Assert.Single(Conversas.Agrupar(recebidas, [], repetida.Chave, chaves));
        var linhas = c.Linhas(chaves, new(), null, enviados: true).ToArray();
        Assert.Equal(431, linhas.Length);
        var selecionada = Assert.Single(linhas, m => m.Mensagem.Chave == repetida.Chave);
        Assert.Equal(2, selecionada.Ocorrencias.Count);
        Assert.Equal(0, remoto.Movimentos);
    }

    [Fact]
    public void EnviadosMostraCadaRespostaComOsPropriosIndicadoresSemIncluirOContextoDaEntrada()
    {
        var a = Resposta with { Chave = new("a", "Sent", 10, 5), Lida = true, Anexos = [new("1", "a.pdf", "application/pdf")] };
        var b = Nova with { Chave = new("a", "Sent", 10, 6), Estrela = true };
        var copia = a with { Chave = new("a", "Todos", 11, 4) };
        var visiveis = new HashSet<Chave> { a.Chave, b.Chave };
        var c = Assert.Single(Conversas.Agrupar([b, Original, copia, a], Catalogo, visiveis: visiveis));
        var envios = c.Linhas(visiveis, new(), null, enviados: true).ToArray();
        Assert.Equal([a, b], envios.Select(l => l.Mensagem));
        Assert.Equal((0, true), c.Indicadores(envios[0], porMensagem: true));
        Assert.Equal((1, false), c.Indicadores(envios[1], porMensagem: true));
        Assert.Contains(envios[0].Marcas, m => m.Herdada && m.Etiqueta.Chave == "urgente");
        Assert.Equal(a, Assert.Single(c.Linhas(visiveis, new(ComAnexos: true), null, enviados: true)).Mensagem);
        Assert.Equal(b, Assert.Single(c.Linhas(visiveis, new(Estrela: true), null, enviados: true)).Mensagem);
        Assert.Equal(b, Assert.Single(c.Linhas(visiveis, new(), null, enviados: false)).Mensagem);
        Assert.Equal(2, c.Linhas(visiveis, new(), Pesquisa.Interpretar("teste"), enviados: false).Count());
    }

    [Fact]
    public void ResultadoDePesquisaNaoAssumeLeituraOuAnexosDeOutraResposta()
    {
        var original = Original with { Lida = true };
        var resposta = Resposta with { Estrela = true, Rascunho = true, Anexos = [new("2", "parecer.pdf", "application/pdf")] };
        var c = Assert.Single(Conversas.Agrupar([original, resposta, Nova], Catalogo));
        Assert.Equal((0, false), c.Indicadores(c.Cartoes[0], porMensagem: true));
        Assert.Equal((1, true), c.Indicadores(c.Cartoes[1], porMensagem: true));
        Assert.Equal((1, false), c.Indicadores(c.Cartoes[2], porMensagem: true));
        Assert.Equal((2, true), c.Indicadores(c.Ultima, porMensagem: false));
        var filtro = Pesquisa.Interpretar("tem:anexo é:estrela é:não-lido");
        Assert.Equal(resposta.Chave, Assert.Single(c.Cartoes, filtro.Aceita).Mensagem.Chave);
    }

    // Casos de testar-etiquetas.cjs, incluindo a consulta ao original após a nova atribuição.
    [Theory]
    [InlineData("origem", "antiga,urgente")]
    [InlineData("resposta", "atual,urgente*")]
    [InlineData("dupla", "antiga,atual,urgente*")]
    [InlineData("nova", "antiga*,atual*,urgente*")]
    public void HerancaNaoRegravaHistorico(string id, string marcas)
    {
        var conversa = Assert.Single(Conversas.Agrupar([Resposta, Nova, Dupla, Original], Catalogo));
        var alvo = conversa.Cartoes.Single(c => c.Mensagem.MessageId == id);
        Assert.Equal(marcas, string.Join(',', alvo.Marcas.Select(m => m.Etiqueta.Chave + (m.Herdada ? "*" : "")).Order()));
        Assert.Equal(["antiga", "urgente"], Original.Etiquetas);
        Assert.Empty(Nova.Etiquetas);
    }

    [Fact]
    public void MesmosIdentificadoresEmOutraConta()
    {
        var conversas = Conversas.Agrupar([Original, Resposta, Independente], Catalogo);
        Assert.Equal(2, conversas.Count);
        Assert.Empty(conversas.Single(c => c.Contem(Independente.Chave)).Ultima.Marcas);
        Assert.NotEqual(conversas[0].Id, conversas[1].Id);
    }

    [Fact]
    public void TodasSoLimpaResponsavel()
    {
        var antes = new FiltroRapido("antiga", true, true, true);
        var atual = antes.Selecionar("atual", Catalogo);
        Assert.Equal("atual", atual.Responsavel);
        Assert.Same(atual, atual.Selecionar("inexistente", Catalogo));
        Assert.Equal(new FiltroRapido("", true, true, true), atual.Selecionar("", Catalogo));
    }

    [Fact]
    public void MesmoAssuntoNaoUneEAssuntoEditadoNaoSepara()
    {
        var editada = Resposta with { Referencias = [], EmRespostaA = "<origem>", Assunto = "Processo 8/2026" };
        var conversa = Conversas.Agrupar([Original, editada, Mensagem(5, "outra", [])], Catalogo);
        Assert.Equal(2, conversa.Count);
        var c = conversa.Single(c => c.Contem(editada.Chave));
        Assert.Equal((7, 2026), c.Cartoes[0].Processo);
        Assert.Equal((8, 2026), c.Cartoes[1].Processo);
    }

    [Fact]
    public void MantemOcorrenciasEGmailNaoDuplicaCartoes()
    {
        var a = Original with { GmailMessageId = 55, GmailThreadId = 42 };
        var copia = a with { Chave = new("a", "Todas", 3, 19) };
        var b = Nova with { GmailMessageId = 56, GmailThreadId = 42, Referencias = [] };
        var c = Assert.Single(Conversas.Agrupar([a, copia, b], Catalogo, copia.Chave));
        Assert.Equal(2, c.Cartoes.Count);
        Assert.Equal(2, c.Cartoes[0].Ocorrencias.Count);
        Assert.Equal(copia.Chave, c.Cartoes[0].Mensagem.Chave);
    }

    [Fact]
    public void EtiquetaPrefereEntradaMesmoSeACopiaNaLixeiraPossuiUidMenor()
    {
        var entrada = Original with { Chave = new("a", "INBOX", 1, 100) };
        var copia = entrada with { Chave = new("a", "Lixeira", 2, 1) };
        var grupo = Assert.Single(Conversas.Agrupar([copia, entrada], Catalogo, preferirEntrada: true));
        var cartao = Assert.Single(grupo.Cartoes);
        Assert.Equal(entrada.Chave, cartao.Mensagem.Chave);
        Assert.Equal(2, cartao.Ocorrencias.Count);
    }

    [Fact]
    public void CiclosAncestraisAusentesEIdsRepetidos()
    {
        var a = Mensagem(1, "a", ["b"]);
        var b = Mensagem(2, "b", ["a"]);
        Assert.Single(Conversas.Agrupar([a, b], Catalogo));
        Assert.Single(Conversas.Agrupar([a, Mensagem(3, "terceira", ["b"])], Catalogo));
        Assert.Equal(3, Conversas.Agrupar([Original, Mensagem(6, "origem", []), Resposta], Catalogo).Count);
    }

    [Fact]
    public void EdicaoDaBuscaPreservaAspasEscopoEFiltrosSemCampoProprio()
    {
        const string termo = "\"de:ana\" estado:pendente outro:termo assunto:\"Vistoria final\" até:2026-12-20 é:estrela tem:anexos";
        var f = Pesquisa.Separar(termo, paraFormulario: true);
        Assert.Equal("\"de:ana\" estado:pendente outro:termo", string.Join(' ', f.Termos));
        Assert.Equal("Vistoria final", f.Campos["assunto"]);
        Assert.Equal("2026-12-20", f.Campos["ate"]);
        Assert.True(f.Estrela && f.Anexos && !f.NaoLidas);
        Assert.Equal(Pesquisa.Interpretar(termo), Pesquisa.Interpretar(string.Join(' ', f.Termos) +
            " assunto:\"Vistoria final\" ate:\"2026-12-20\" é:estrela tem:anexo"));
    }

    [Fact]
    public void BuscaCompostaComAcentosPeriodoEArquivos()
    {
        var consulta = Pesquisa.Interpretar("de:ana para:bia assunto:\"Prancha nova\" tem:anexo etiqueta:Urgente processo:7/2026 arquivo:planta.pdf desde:1/12/2026 até:20/12/2026 é:não-lido é:estrela");
        Assert.Equal("ana", consulta.Remota.De);
        Assert.Equal("bia", consulta.Remota.Para);
        Assert.Equal("Prancha nova", consulta.Remota.Assunto);
        Assert.Equal(new DateTime(2026, 12, 21), consulta.Remota.Antes);
        Assert.True(consulta.Remota.NaoLidas && consulta.Remota.Estrela);
        var msg = Resposta with { Estrela = true, Anexos = [new("2", "planta.pdf", "application/pdf")] };
        var c = Assert.Single(Conversas.Agrupar([msg, Original], Catalogo));
        Assert.True(consulta.Aceita(c.Ultima));
        Assert.False(consulta.Aceita(c.Ultima with { Mensagem = msg with { Lida = true } }));
        Assert.False(consulta.Aceita(c.Ultima with { Mensagem = msg with { Estrela = false } }));
        Assert.False(consulta.Aceita(c.Cartoes[0]));
        Assert.Throws<FormatException>(() => Pesquisa.Interpretar("desde:31/02/2026"));
    }
}
