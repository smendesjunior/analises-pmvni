using Pmvni.App;
using Pmvni.Composicao;
using Pmvni.Composicao.Kit;
using Xunit;

namespace Pmvni.Revisao.Testes;

/// <summary>Tarefa 7 (docs/esbocos-janela/8-situacao.png e 9-volumetria.png): a situação e a volumetria simples, remodeladas pela IA com
/// versões. Cada resposta válida da IA vira uma versão (os comandos propostos, sem aplicar); a versão 1 é o original, sem comandos; o ✓
/// aplica a escolhida num Lote (um Desfazer). Resposta inválida ou vazia não cria versão (Review Focus 5).</summary>
public class VersoesDoDiagramaTestes
{
    private static readonly ModeloCarregado Modelo = ModeloOficial.Carregar();

    private static SessaoRevisao Sessao()
    {
        var c = Importador.Importar(File.ReadAllBytes(Ambiente.Corpus("longo.json")), Ambiente.Corpus("longo.json"), Modelo, Ambiente.Contexto());
        return new SessaoRevisao(c.Projeto, c.Historico, Ambiente.Contexto());
    }

    static IReadOnlyList<Comando> Um(string texto = "frente 6,00 m") => [new DefinirCampo("planta/01", "frente", texto)];

    [Fact]
    public void versao_1_e_o_original_sem_comandos()
    {
        var v = new VersoesDoDiagrama(Diagrama.VistaPlanta);
        Assert.Equal("planta", v.Vista);
        var original = Assert.Single(v.Todas);
        Assert.Same(original, v.Original);
        Assert.Same(original, v.Escolhida);
        Assert.Equal(1, original.Numero);
        Assert.True(original.Original);
        Assert.Empty(original.Comandos);
        Assert.Equal("Versão 1 · original", original.Nome);
        Assert.False(v.Pendente);
        Assert.Null(v.Rodape);
    }

    [Fact]
    public void adicionar_cria_a_versao_seguinte_e_a_escolhe()
    {
        var v = new VersoesDoDiagrama(Diagrama.VistaVolumetria);
        var dois = v.Adicionar("fundos em destaque", Um());
        Assert.Equal(2, dois.Numero);
        Assert.Equal("Versão 2 · fundos em destaque", dois.Nome);
        Assert.Same(dois, v.Escolhida);
        Assert.True(v.Pendente);
        Assert.Equal("Versão 2 ainda não validada", v.Rodape);
        var tres = v.Adicionar("altura total", Um("frente 7,00 m"));
        Assert.Equal(3, tres.Numero);
        Assert.Equal(3, v.Todas.Count);
        // A IA que não muda nada não vira versão (seria igual ao original).
        Assert.Throws<ArgumentException>(() => v.Adicionar("nada", []));
        Assert.Equal(3, v.Todas.Count);
    }

    [Fact]
    public void escolher_troca_a_versao_e_o_original_nao_fica_pendente()
    {
        var v = new VersoesDoDiagrama(Diagrama.VistaPlanta);
        v.Adicionar("a", Um());
        v.Adicionar("b", Um("x"));
        v.Escolher(2);
        Assert.Equal(2, v.Escolhida.Numero);
        Assert.Equal("Versão 2 ainda não validada", v.Rodape);
        v.Escolher(1);
        Assert.True(v.Escolhida.Original);
        Assert.False(v.Pendente);
        Assert.Throws<ArgumentOutOfRangeException>(() => v.Escolher(4));
        Assert.Throws<ArgumentOutOfRangeException>(() => v.Escolher(0));
    }

    [Fact]
    public void limpar_volta_so_ao_original()
    {
        var v = new VersoesDoDiagrama(Diagrama.VistaPlanta);
        v.Adicionar("a", Um());
        v.Limpar();
        Assert.Single(v.Todas);
        Assert.True(v.Escolhida.Original);
        Assert.Equal(2, v.Adicionar("de novo", Um()).Numero);
    }

    [Fact]
    public void rotulo_do_pedido_e_curto()
    {
        Assert.Equal("destaque a faixa de fundos", VersoesDoDiagrama.RotuloDoPedido("  Destaque a faixa de fundos  "));
        Assert.Equal("mostre a área pavimentada frontal…", VersoesDoDiagrama.RotuloDoPedido("Mostre a área pavimentada frontal separada do acesso de veículos."));
        Assert.Equal("remodelada", VersoesDoDiagrama.RotuloDoPedido("   "));
        Assert.Equal("vista dos fundos", VersoesDoDiagrama.RotuloDoPedido("Vista dos fundos."));
    }

    [Fact]
    public void faixa_diz_as_chamadas_da_vista()
    {
        var s = Sessao();
        Assert.Equal([1, 2, 3, 4], VersoesDoDiagrama.ChamadasDaVista(s.Projeto, Diagrama.VistaPlanta));
        Assert.Equal([5, 6], VersoesDoDiagrama.ChamadasDaVista(s.Projeto, Diagrama.VistaVolumetria));
        Assert.Equal("O desenho não tem situação; os índices são julgados nas chamadas 1 a 4.", VersoesDoDiagrama.TextoDaFaixa([1, 2, 3, 4]));
        Assert.Equal("O desenho não tem situação; os índices são julgados nas chamadas 1, 3 e 5.", VersoesDoDiagrama.TextoDaFaixa([1, 3, 5]));
        Assert.Equal("O desenho não tem situação; os índices são julgados na chamada 5.", VersoesDoDiagrama.TextoDaFaixa([5]));
        Assert.Equal("O desenho não tem situação; esta vista ainda não tem chamadas.", VersoesDoDiagrama.TextoDaFaixa([]));
        Assert.Equal(3, VersoesDoDiagrama.Sugestoes(Diagrama.VistaPlanta).Count);
        Assert.Equal(3, VersoesDoDiagrama.Sugestoes(Diagrama.VistaVolumetria).Count);
    }

    [Fact]
    public void textos_do_desenho_tem_orientacao_propria()
    {
        Assert.Equal("Nome da via, como na matrícula ou no BCI.", OrientacaoDosCampos.Para("via", "planta/01"));
        Assert.Equal("Corte e altura mostrados à direita.", OrientacaoDosCampos.Para("altura_direita/1", "volumetria/01"));
        Assert.Contains("Afastamento", OrientacaoDosCampos.Para("lateral/0", "planta/01"));
        Assert.Equal(OrientacaoDosCampos.Padrao, OrientacaoDosCampos.Para("outro", "planta/01"));
        Assert.Equal(OrientacaoDosCampos.Padrao, OrientacaoDosCampos.Para("via", "indices/01"));
    }

    [Fact]
    public void resposta_valida_vira_comandos_sem_aplicar()
    {
        var s = Sessao();
        var linhas = VersoesDoDiagrama.LinhasDaVista(s.Projeto, Diagrama.VistaVolumetria);
        Assert.Equal(["chamadas/05", "chamadas/06", "volumetria/01"], linhas.Keys.Order(StringComparer.Ordinal));
        var saida = """
            {"volumetria/01": {"altura_direita/1": "10,83 m", "via": ""},
             "chamadas/05": {"texto": "Telhado conferido."},
             "novas_chamadas": [{"ancora": "altura", "titulo": "Altura total", "texto": "10,83 m acima do acesso.", "situacao": "NAO_ATENDE"}]}
            """;
        var antes = DadosEfetivos.Gerar(s.Projeto).Json;
        var comandos = VersoesDoDiagrama.ComandosDaResposta(saida, s.Projeto, linhas, Diagrama.VistaVolumetria);
        Assert.NotNull(comandos);
        Assert.Equal(3, comandos.Count);   // o texto vazio é ignorado
        Assert.Contains(new DefinirCampo("volumetria/01", "altura_direita/1", "10,83 m"), comandos);
        Assert.Contains(comandos, c => c is AcrescentarChamada { Item: "chamadas/07", Vista: "volumetria" });
        Assert.Equal(antes, DadosEfetivos.Gerar(s.Projeto).Json);   // nada foi aplicado

        // A prévia da versão é o projeto candidato (SessaoRevisao.Testar), e o ✓ aplica tudo num só Desfazer.
        var v = new VersoesDoDiagrama(Diagrama.VistaVolumetria);
        var versao = v.Adicionar("altura total", comandos);
        var lote = VersoesDoDiagrama.Lote(versao, s.Projeto, Diagrama.VistaVolumetria);
        var previa = Diagrama.Previa(DadosEfetivos.Gerar(s.Testar(lote)).Json, Diagrama.VistaVolumetria);
        Assert.Contains("10,83 m", previa.Svg, StringComparison.Ordinal);
        Assert.Equal(antes, DadosEfetivos.Gerar(s.Projeto).Json);
        s.Aplicar(lote);
        Assert.Equal("10,83 m", TabelasRevisao.TextoEfetivo(s.Projeto, "volumetria/01", "altura_direita/1"));
        Assert.True(TabelasRevisao.Existe(s.Projeto, "chamadas/07"));
        s.Desfazer();
        Assert.Equal(antes, DadosEfetivos.Gerar(s.Projeto).Json);
    }

    [Fact]
    public void a_previa_pode_ser_calculada_numa_copia_feita_antes_fora_da_sessao()
    {
        // 5.2.1: a janela copia o projeto na thread da tela e testa a versão fora dela; o resultado é o mesmo de Testar e a sessão não muda.
        var s = Sessao();
        var antes = DadosEfetivos.Gerar(s.Projeto).Json;
        var lote = VersoesDoDiagrama.Lote(new VersoesDoDiagrama(Diagrama.VistaPlanta).Adicionar("a", Um()), s.Projeto, Diagrama.VistaPlanta);
        var copia = s.Projeto.Clonar();
        var naCopia = Task.Run(() => SessaoRevisao.TestarNaCopia(copia, lote)).GetAwaiter().GetResult();
        Assert.Same(copia, naCopia);
        Assert.Equal(DadosEfetivos.Gerar(s.Testar(lote)).Json, DadosEfetivos.Gerar(naCopia).Json);
        Assert.Equal(antes, DadosEfetivos.Gerar(s.Projeto).Json);
        Assert.Equal("frente 6,00 m", TabelasRevisao.TextoEfetivo(naCopia, "planta/01", "frente"));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("não sei")]
    [InlineData("{\"outra/01\": {\"x\": \"y\"}}")]
    [InlineData("[1, 2]")]
    [InlineData("{\"volumetria/01\": \"texto solto\"}")]
    public void resposta_invalida_ou_vazia_nao_vira_versao(string saida)
    {
        var s = Sessao();
        var linhas = VersoesDoDiagrama.LinhasDaVista(s.Projeto, Diagrama.VistaVolumetria);
        Assert.Null(VersoesDoDiagrama.ComandosDaResposta(saida, s.Projeto, linhas, Diagrama.VistaVolumetria));
    }

    [Fact]
    public void resposta_sem_mudanca_devolve_lista_vazia()
    {
        var s = Sessao();
        var linhas = VersoesDoDiagrama.LinhasDaVista(s.Projeto, Diagrama.VistaPlanta);
        Assert.Empty(VersoesDoDiagrama.ComandosDaResposta("{}", s.Projeto, linhas, Diagrama.VistaPlanta)!);
        var igual = "{\"planta/01\": {\"frente\": \"" + linhas["planta/01"]["frente"] + "\"}}";
        Assert.Empty(VersoesDoDiagrama.ComandosDaResposta(igual, s.Projeto, linhas, Diagrama.VistaPlanta)!);
    }

    [Fact]
    public void lote_renumera_a_chamada_nova_se_outra_entrou_antes()
    {
        var s = Sessao();
        var linhas = VersoesDoDiagrama.LinhasDaVista(s.Projeto, Diagrama.VistaPlanta);
        var saida = """{"novas_chamadas": [{"vista": "planta", "ancora": "frente", "titulo": "Afastamento frontal", "texto": "1,20 m.", "situacao": "NAO_ATENDE"}]}""";
        var comandos = VersoesDoDiagrama.ComandosDaResposta(saida, s.Projeto, linhas, Diagrama.VistaPlanta)!;
        var versao = new VersoesDoDiagrama(Diagrama.VistaPlanta).Adicionar("frontal", comandos);
        // Outra chamada entrou depois da proposta: a da versão passa a ser a 8.
        s.Aplicar(new AcrescentarChamada("chamadas/07", "lote", "Outra", "x", "NAO_ATENDE", "planta"));
        var lote = VersoesDoDiagrama.Lote(versao, s.Projeto, Diagrama.VistaPlanta);
        Assert.Equal("planta/01", lote.Item);
        Assert.Contains(lote.Comandos, c => c is AcrescentarChamada { Item: "chamadas/08" });
        s.Aplicar(lote);
        Assert.True(TabelasRevisao.Existe(s.Projeto, "chamadas/08"));
    }
}
