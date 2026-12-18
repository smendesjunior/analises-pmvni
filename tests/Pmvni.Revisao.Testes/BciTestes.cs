using Pmvni.App;
using Xunit;

namespace Pmvni.Revisao.Testes;

public class BciTestes
{
    [Theory]
    [InlineData(401, "text/html; charset=utf-8", "401", "text/html")]
    [InlineData(502, "application/json", "502", "application/json")]
    [InlineData(900, "text/html/01020390100002", "?", "outro")]
    public void diario_do_boletim_descarta_inscricao_e_resposta_livre(int status, string tipo, string codigo, string formato)
    {
        var resposta = System.Text.Json.JsonSerializer.SerializeToElement(new
        {
            status, tipo, erro = "Cadastro 01020390100002\r\nFulano", base64 = "dado-privado"
        });
        Assert.Equal($"status {codigo}\t{formato}", DiagnosticoGpi.Boletim(resposta));
    }

    [Fact]
    public void diario_de_tempos_preserva_medicoes_sem_conteudo_da_pagina()
    {
        var r = new ResultadoBci(EstadoBci.Falha, Detalhe: "Fulano", Passo: "ficha\n01020390100002");
        var linha = DiagnosticoGpi.Tempos(r, 200, [("sessao", 80), ("aba 01020390100002", 70), ("Fulano", 50)]);
        Assert.Contains("sessao 80", linha);
        Assert.Contains("aba 70", linha);
        Assert.DoesNotContain("01020390100002", linha);
        Assert.DoesNotContain("Fulano", linha);
        Assert.DoesNotContain("\n", linha);
        Assert.Equal("status ?\toutro", DiagnosticoGpi.Boletim(System.Text.Json.JsonSerializer.SerializeToElement(
            new { status = "200\t01020390100002", tipo = false })));
    }

    sealed class GpiFalso : IAdaptadorGpi
    {
        public bool Sessao = true, Tela = true, Emitiu;
        public List<CandidatoGpi> Linhas = [new("01020390100002", "Cadastro Imobiliario")];
        public FichaGpi? Ficha = new("01020390100002", "2026", true);
        public TaskCompletionSource? Trava;
        public int Emissoes, Pesquisas;
        public FichaGpi? Visivel;
        public Task<FichaGpi?> ConferirAbertaAsync(string i, CancellationToken ct) => Task.FromResult(Visivel);
        public Action<string>? Concluir;
        Task<T> Resposta<T>(string etapa, T valor)
        {
            Concluir?.Invoke(etapa);
            return Task.FromResult(valor);
        }
        public Task<bool> GarantirSessaoAsync(CancellationToken ct) => Resposta("sessão", Sessao);
        public Task<bool> AbrirManutencaoAsync(CancellationToken ct) => Resposta("manutenção", Tela);
        public async Task<IReadOnlyList<CandidatoGpi>> PesquisarExatoAsync(string i, CancellationToken ct)
        {
            Pesquisas++;
            if (Trava is { } t) await t.Task.WaitAsync(ct);
            Concluir?.Invoke("pesquisa");
            return Linhas;
        }
        public Task<FichaGpi?> AbrirConsultaAsync(string i, CancellationToken ct) => Resposta("ficha", Ficha);
        public Task<byte[]?> EmitirAsync(string i, CancellationToken ct) { Emissoes++; Emitiu = true; return Task.FromResult<byte[]?>("%PDF-1.4"u8.ToArray()); }
    }

    static Task<ResultadoBci> G(GpiFalso g, string insc = "01.02.039.0100.002", CancellationToken ct = default) =>
        new CoordenadorBci(g, _ => { }).GerarAsync(insc, ct);

    [Theory]
    [InlineData("sessão")]
    [InlineData("manutenção")]
    [InlineData("pesquisa")]
    [InlineData("ficha")]
    public async Task cancelamento_prevalece_sobre_resposta_tardia_da_pagina(string etapa)
    {
        using var cts = new CancellationTokenSource();
        var g = new GpiFalso { Concluir = p => { if (p == etapa) cts.Cancel(); } };
        if (etapa == "sessão") g.Sessao = false;
        if (etapa == "manutenção") g.Tela = false;
        if (etapa == "pesquisa") g.Linhas.Clear();
        if (etapa == "ficha") g.Ficha = null;
        Assert.Equal(EstadoBci.Cancelado, (await G(g, ct: cts.Token)).Estado);
        Assert.False(g.Emitiu);
    }

    [Theory]
    [InlineData("01020390100002", "01020390100002")]
    [InlineData("01.02.039.0100-002", "01020390100002")]
    [InlineData("0102039010000", null)]
    [InlineData("010203901000020", null)]
    [InlineData("0102039010000A", null)]
    [InlineData("", null)]
    public void chave_estrita_so_aceita_14_algarismos(string v, string? esperado) => Assert.Equal(esperado, ChaveBci.Estrita(v));

    [Fact]
    public async Task caminho_feliz_emite_uma_vez()
    {
        var g = new GpiFalso();
        var r = await G(g);
        Assert.Equal(EstadoBci.Aberto, r.Estado);
        Assert.Equal("2026", r.Ano);
        Assert.Equal(1, g.Emissoes);
    }

    [Fact]
    public async Task sem_sessao_nao_emite()
    {
        var g = new GpiFalso { Sessao = false };
        Assert.Equal(EstadoBci.LoginNecessario, (await G(g)).Estado);
        Assert.False(g.Emitiu);
    }

    [Fact]
    public async Task zero_e_varios_candidatos_e_outro_tipo()
    {
        Assert.Equal(EstadoBci.NaoEncontrado, (await G(new GpiFalso { Linhas = [] })).Estado);
        Assert.Equal(EstadoBci.NaoEncontrado, (await G(new GpiFalso { Linhas = [new("01020390100002", "Cadastro Mobiliario")] })).Estado);
        Assert.Equal(EstadoBci.NaoEncontrado, (await G(new GpiFalso { Linhas = [new("01020390100001", "Cadastro Imobiliario")] })).Estado); // mesmo lote, outra unidade
        var g = new GpiFalso { Linhas = [new("01020390100002", "Cadastro Imobiliario"), new("01020390100002", "01 Cadastro Imobiliario")] };
        Assert.Equal(EstadoBci.Ambiguo, (await G(g)).Estado);
        Assert.False(g.Emitiu);
    }

    [Fact]
    public async Task ficha_divergente_ou_em_edicao_nao_emite()
    {
        var g = new GpiFalso { Ficha = new("01020390100001", "2026", true) };
        Assert.Equal(EstadoBci.ConferenciaFalhou, (await G(g)).Estado);
        var h = new GpiFalso { Ficha = new("01020390100002", "2026", false) };
        Assert.Equal(EstadoBci.ConferenciaFalhou, (await G(h)).Estado);
        Assert.False(g.Emitiu || h.Emitiu);
    }

    [Fact]
    public async Task dois_cliques_simultaneos_geram_uma_emissao_e_cancelamento_libera()
    {
        var g = new GpiFalso { Trava = new() };
        var c = new CoordenadorBci(g, _ => { });
        using var cts = new CancellationTokenSource();
        var primeiro = c.GerarAsync("01020390100002", cts.Token);
        Assert.Equal(EstadoBci.Ocupado, (await c.GerarAsync("01020390100002", default)).Estado);
        cts.Cancel();
        Assert.Equal(EstadoBci.Cancelado, (await primeiro).Estado);
        g.Trava = null;
        Assert.Equal(EstadoBci.Aberto, (await c.GerarAsync("01020390100002", default)).Estado);
        Assert.Equal(1, g.Emissoes);
    }

    [Theory]
    [InlineData("01020390100002", true, "2026", 1)]
    [InlineData("01020390100001", true, "2026", 2)]
    [InlineData("01020390100002", false, "2026", 2)]
    [InlineData("01020390100002", true, "2025", 2)]
    [InlineData(null, false, "", 2)]
    public async Task emitir_apos_ler_revalida_a_ficha_antes_de_evitar_a_segunda_pesquisa(string? id, bool consulta, string ano, int pesquisas)
    {
        var g = new GpiFalso { Visivel = id == null ? null : new(id, ano, consulta) };
        var c = new CoordenadorBci(g, _ => { });
        Assert.Equal(EstadoBci.Aberto, (await c.GerarAsync("01.02.039.0100-002", default, (_,_) => Task.CompletedTask)).Estado);
        Assert.Equal(0, g.Emissoes);
        Assert.Equal(EstadoBci.Aberto, (await c.GerarAsync("01020390100002", default)).Estado);
        Assert.Equal(pesquisas, g.Pesquisas);
        Assert.Equal(1, g.Emissoes);
        Assert.Equal(EstadoBci.Aberto, (await c.GerarAsync("01020390100002", default)).Estado);
        Assert.Equal(pesquisas + 1, g.Pesquisas);
    }

    [Theory]
    [InlineData("")]
    [InlineData("    ")]
    [InlineData("0000")]
    [InlineData("202")]
    [InlineData("20260")]
    [InlineData("20X6")]
    public async Task ano_ilegivel_nas_duas_leituras_exige_nova_pesquisa(string ano)
    {
        const string id = "01020390100002";
        var ficha = new FichaGpi(id, ano, true);
        var g = new GpiFalso { Ficha = ficha, Visivel = ficha };
        var c = new CoordenadorBci(g, _ => { });

        Assert.Equal(EstadoBci.Aberto, (await c.GerarAsync(id, default, (_, _) => Task.CompletedTask)).Estado);
        Assert.Equal(EstadoBci.Aberto, (await c.GerarAsync(id, default)).Estado);
        Assert.Equal(2, g.Pesquisas);
        Assert.Equal(1, g.Emissoes);
    }

    [Fact]
    public async Task emitir_apos_ler_confere_sessao_e_nao_reaproveita_para_outro_imovel()
    {
        var g = new GpiFalso();
        g.Visivel = g.Ficha;
        var c = new CoordenadorBci(g, _ => { });
        await c.GerarAsync("01020390100002", default, (_,_) => Task.CompletedTask);
        Assert.Equal(EstadoBci.NaoEncontrado, (await c.GerarAsync("01020390100001", default)).Estado);
        await c.GerarAsync("01020390100002", default, (_,_) => Task.CompletedTask);
        g.Sessao = false;
        Assert.Equal(EstadoBci.LoginNecessario, (await c.GerarAsync("01020390100002", default)).Estado);
        Assert.Equal(0, g.Emissoes);
    }

    [Fact]
    public void cookie_do_site_pelo_dominio()
    {
        Assert.True(CofreSites.DoSite(".el.com.br", "gpi12.cloud.el.com.br"));
        Assert.True(CofreSites.DoSite("gpi12.cloud.el.com.br", "gpi12.cloud.el.com.br"));
        Assert.False(CofreSites.DoSite("essencialbpms.com.br", "gpi12.cloud.el.com.br"));
    }

    [Fact]
    public void cofre_guarda_le_e_sair_apaga()
    {
        var raiz = Path.Combine(Path.GetTempPath(), "pmvni-cofre-" + Guid.NewGuid().ToString("N"));
        try
        {
            CofreSites.GuardarCookies(raiz, Modulo.Gpi, [new("JSESSIONID", "abc", "gpi12.cloud.el.com.br", "/", true, true, 1)]);
            CofreSites.GuardarLogin(raiz, Modulo.Gpi, new(" fulano ", "s3nha"));
            Assert.Single(CofreSites.LerCookies(raiz, Modulo.Gpi));
            Assert.Equal("fulano", CofreSites.LerLogin(raiz, Modulo.Gpi)!.Usuario);
            Assert.DoesNotContain("s3nha", File.ReadAllText(Directory.GetFiles(Path.Combine(raiz, "segredos"), "*login*")[0]));
            CofreSites.AtualizarLogin(raiz, Modulo.Gpi, "novo.usuario", "");
            Assert.Equal(new CredencialSite("novo.usuario", "s3nha"), CofreSites.LerLogin(raiz, Modulo.Gpi));
            CofreSites.Sair(raiz, Modulo.Gpi);
            Assert.Empty(CofreSites.LerCookies(raiz, Modulo.Gpi));
            Assert.Null(CofreSites.LerLogin(raiz, Modulo.Gpi));
            Assert.True(CofreSites.Saiu(raiz, Modulo.Gpi));
            CofreSites.Voltou(raiz, Modulo.Gpi);
            Assert.False(CofreSites.Saiu(raiz, Modulo.Gpi));
        }
        finally { try { Directory.Delete(raiz, true); } catch (IOException) { } }
    }

    static PistasProcesso P(string nome, string? requerente, string? insc = null, string? texto = null) =>
        new(new Pmvni.Revisao.Processo(@"C:p\" + nome, nome, 1, 2026, requerente), insc, texto);

    [Fact]
    public void vinculo_pela_inscricao_lote_requerente_e_documentos()
    {
        const string I = "01011180077002", C = "JOANILSON GALAVOTE MOREIRA E SOCIO (A) (S)";
        Assert.Equal(VinculoBci.InscricaoExata, VinculoBci.Pontuar(I, C, P("a", "FULANO DE TAL", I)).Nota);
        Assert.Equal(VinculoBci.MesmoLote, VinculoBci.Pontuar(I, C, P("b", "FULANO DE TAL", "01011180077001")).Nota);
        Assert.Equal(VinculoBci.Requerente, VinculoBci.Pontuar(I, C, P("c", "Joanilson Galavote Moreira")).Nota);
        Assert.Equal(VinculoBci.InscricaoNoPdf, VinculoBci.Pontuar(I, C, P("d", "X Y", texto: "Inscrição: 01.01.118.0077.002 matrícula")).Nota);
        Assert.Equal(VinculoBci.NomeNoPdf, VinculoBci.Pontuar(I, C, P("e", "X Y", texto: "outorgante JOANILSON GALAVOTE MOREIRA, brasileiro")).Nota);
        Assert.Equal(0, VinculoBci.Pontuar(I, C, P("f", "OUTRA PESSOA", texto: "inscrição 010111800770021 x")).Nota);   // número maior não vale
    }

    [Theory]
    [InlineData("Outorgada: Ana da Lima, brasileira.", "ANA LIMA", true)]
    [InlineData("JOSE LIMA", "José de Lima e Sócios", true)]
    [InlineData("MARIANA LIMA", "ANA LIMA", false)]
    [InlineData("ANA LIMARES", "ANA LIMA", false)]
    [InlineData("ANA MARIA LIMA", "ANA LIMA", false)]
    [InlineData("ANA\nLIMA", "ANA LIMA", true)]
    [InlineData("ANA\r\nLIMA", "ANA LIMA", true)]
    [InlineData("ANA\fLIMA", "ANA LIMA", false)]
    [InlineData("ANA LIMA", "ANA E SOCIOS", false)]
    public void vinculo_por_nome_exige_palavras_inteiras_na_mesma_pagina(string texto, string nome, bool esperado)
    {
        var nota = VinculoBci.Pontuar("01011180077002", nome, P("a", null, texto: texto));
        Assert.Equal(esperado ? VinculoBci.NomeNoPdf : 0, nota.Nota);
    }

    [Fact]
    public void inscricao_nao_combina_numeros_de_paginas_ou_arquivos_diferentes()
    {
        Assert.True(VinculoBci.InscricaoNoTexto("0101118\n0077002", "01011180077002"));
        Assert.False(VinculoBci.InscricaoNoTexto("0101118\f0077002", "01011180077002"));
    }

    [Fact]
    public void socios_do_cadastro_tambem_ligam_o_processo()
    {
        var campos = new Dictionary<string, string?>
        {
            ["nome_do_contribuinte"] = "FULANO DE TAL SILVA E SOCIO (A)(S)",
            ["nomes_razoes_encontrados"] = "FULANO DE TAL SILVA; BELTRANA SOUZA | beltrana souza",
            ["logradouro"] = "RUA SAO BRAZ",
        };
        var socios = VinculoBci.Socios(campos, campos["nome_do_contribuinte"]);
        Assert.Equal(["BELTRANA SOUZA"], socios);
        // A coluna real da base QGIS: nomes com CPF/CNPJ, separados por vírgula.
        var reais = VinculoBci.Socios(new Dictionary<string, string?>
        {
            ["vinculos"] = "FULANO DE TAL SILVA 00000000191, BELTRANA SOUZA LIMA 00000000272, IMOBILIARIA EXEMPLO LTDA  00.000.000/0001-91",
        }, campos["nome_do_contribuinte"]);
        Assert.Equal(["BELTRANA SOUZA LIMA", "IMOBILIARIA EXEMPLO LTDA"], reais);
        const string I = "09090090009001";
        var n = VinculoBci.Pontuar(I, campos["nome_do_contribuinte"], socios, P("g", "Beltrana Souza"));
        Assert.Equal(VinculoBci.Requerente, n.Nota);
        Assert.Contains("sócio", n.Motivo);
        Assert.Equal(VinculoBci.NomeNoPdf, VinculoBci.Pontuar(I, campos["nome_do_contribuinte"], socios, P("h", "X Y", texto: "outorgada BELTRANA SOUZA, brasileira")).Nota);
    }

    [Fact]
    public void socios_separados_por_barra_identificam_o_nome_isolado_sem_partir_cnpj_ou_razao_social()
    {
        var campos = new Dictionary<string, string?>
        {
            ["vinculos"] = "ANA EXEMPLO 00000000000 / BETO TESTE/IMOBILIÁRIA FICTÍCIA S/A 00.000.000/0001-91",
            ["socios"] = "Beto Teste / ANA EXEMPLO"
        };
        var socios = VinculoBci.Socios(campos, "ANA EXEMPLO");
        Assert.Equal(["BETO TESTE", "IMOBILIÁRIA FICTÍCIA S/A"], socios);
        var nota = VinculoBci.Pontuar("09090090009001", "ANA EXEMPLO", socios, P("a", null, texto: "Outorgante Beto Teste"));
        Assert.Equal(VinculoBci.NomeNoPdf, nota.Nota);
    }

    [Fact]
    public void escolha_unica_empate_e_nenhum()
    {
        var a = new NotaProcesso(P("a", null).Processo, 100, ""); var b = new NotaProcesso(P("b", null).Processo, 50, "");
        Assert.Same(a, VinculoBci.Escolher([a, b]).Escolhido);
        var (e, emp) = VinculoBci.Escolher([a, a with { Processo = b.Processo }]);
        Assert.Null(e); Assert.Equal(2, emp.Count);
        Assert.Null(VinculoBci.Escolher([a with { Nota = 0 }]).Escolhido);
    }
}
