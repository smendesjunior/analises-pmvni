using Pmvni.App;
using Xunit;

namespace Pmvni.Revisao.Testes;

public sealed class DetectorProcessoTestes
{
    [Fact]
    public void Indice_de_pastas_preserva_literal_e_recusa_sufixo_parcial()
    {
        using var raiz = Ambiente.PastaDeTeste("detector-chave");
        var a = Processos.DaPasta(Path.Combine(raiz, "15.004 - 2099 - Exemplo A"));
        var b = Processos.DaPasta(Path.Combine(raiz, "15004 - 2099 - Exemplo B"));
        var c = Processos.DaPasta(Path.Combine(raiz, "001AB - 2099 - Exemplo C"));
        var d = Processos.DaPasta(Path.Combine(raiz, "1234567 - 2099 - Exemplo D"));
        var indice = DetectorProcesso.IndexarPastas([a, b, c, d]);
        Assert.Null(indice[new("15004", 2099)]);
        Assert.Equal(c, indice[ProtocoloProcesso.Ler("001ab/ 2099")!.Value]);
        Assert.Equal(d, indice[ProtocoloProcesso.Ler("1.234.567/2099")!.Value]);
        Assert.Null(ProtocoloProcesso.Ler("1111/2099-A"));
        Assert.NotEqual(ProtocoloProcesso.Ler("15.00/2099"), ProtocoloProcesso.Ler("1500/2099"));
        Assert.NotEqual(ProtocoloProcesso.Ler("A 1/2099"), ProtocoloProcesso.Ler("A1/2099"));
    }

    [Theory]
    [InlineData("2222/2099")]
    [InlineData("1111/2099-A")]
    [InlineData("")]
    public void Capa_de_outro_processo_bloqueia_o_preenchimento_e_nao_mistura_fontes(string protocolo)
    {
        using var raiz = Ambiente.PastaDeTeste("detector-divergente");
        var p = CriacaoProcesso.Criar(raiz, 1111, 2099, "Exemplo").Processo;
        var pasta = Directory.CreateDirectory(Path.Combine(p.Pasta, ".pmvni-ai", "exec"));
        File.WriteAllBytes(Path.Combine(pasta.FullName, "dados.json"), RelatorioFicticio.CurtoJson(protocolo));
        Criar(p.Pasta, "consulta_qgis.json", 1, Atual);
        var d = DetectorProcesso.Descobrir(p, null);
        Assert.True(d.Vazia);
        Assert.Contains("1111/2099", d.Conflito);
        Assert.Contains("dados.json", d.Conflito);
    }

    [Fact]
    public void Pacote_usa_a_capa_efetiva_e_confere_o_protocolo_depois_da_revisao()
    {
        using var raiz = Ambiente.PastaDeTeste("detector-efetivo");
        var p = CriacaoProcesso.Criar(raiz, "15.004", 2099, "Exemplo").Processo;
        var caminho = ArquivoGerado.Caminho(Path.Combine(p.Pasta, "revisado.rpmvni"));
        var conteudo = RelatorioFicticio.Curto("15004/2099");
        var s = new SessaoRevisao(conteudo.Projeto, conteudo.Historico, Ambiente.Contexto());
        s.Aplicar(new DefinirCampo(TabelasRevisao.ProtocoloCapa, "quadros/2/destaque", "Pessoa Revisada"));
        var estado = Pacote.Gravar(caminho, conteudo, null);
        var d = DetectorProcesso.Descobrir(p, null);
        Assert.Equal("Pessoa Revisada", d.Autor);
        Assert.Contains(Path.GetFileName(caminho), d.FonteAutor);
        s.Aplicar(new DefinirCampo(TabelasRevisao.ProtocoloCapa, "processo", "15005/2099"));
        Pacote.Gravar(caminho, conteudo, estado);
        var divergente = DetectorProcesso.Descobrir(p, null);
        Assert.True(divergente.Vazia);
        Assert.NotNull(divergente.Conflito);
    }

    [Fact]
    public void Inscricoes_divergentes_no_relatorio_nao_recebem_valor_de_outra_fonte()
    {
        using var raiz = Ambiente.PastaDeTeste("detector-unidades");
        var p = CriacaoProcesso.Criar(raiz, "AB-42", 2099, "Exemplo").Processo;
        var pasta = Directory.CreateDirectory(Path.Combine(p.Pasta, ".pmvni-ai", "exec"));
        File.WriteAllText(Path.Combine(pasta.FullName, "dados.json"), """
            {"capa":{"processo":"AB-42/2099"},"localizacao":{"dados":[
              {"rotulo":"Inscrição","valor":"01011180077001"},{"rotulo":"Inscrição","valor":"01011180077002"}]}}
            """);
        Criar(p.Pasta, "consulta_qgis.json", 1, Atual);
        var d = DetectorProcesso.Descobrir(p, null);
        Assert.True(d.Vazia);
        Assert.Contains("inscrições divergentes", d.Conflito);
    }

    [Theory]
    [InlineData("RESPONSÁVEL TÉCNICO PELA EXECUÇÃO: CAIO DA OBRA", null)]
    [InlineData("RESPONSÁVEL TÉCNICO PELA OBRA: CAIO DA OBRA\nAUTOR DO PROJETO: RITA EXEMPLO", "RITA EXEMPLO")]
    [InlineData("RESPONSÁVEL TÉCNICO: CAIO DA OBRA\nAUTOR DO PROJETO: RITA EXEMPLO", "RITA EXEMPLO")]
    [InlineData("RESPONSÁVEL TÉCNICO: CAIO DA OBRA", "CAIO DA OBRA")]
    [InlineData("AUTORA DO PROJETO: RITA EXEMPLO", "RITA EXEMPLO")]
    [InlineData("RESPONSÁVEL TÉCNICA PELO PROJETO: RITA EXEMPLO", "RITA EXEMPLO")]
    [InlineData("AUTOR DO PROJETO: ANA TESTE\nAUTOR DO PROJETO: CAIO TESTE", null)]
    public void Autor_do_projeto_nao_e_o_responsavel_pela_execucao(string texto, string? nome) =>
        Assert.Equal(nome, DetectorProcesso.DoTexto(texto, "amostra").Autor);

    [Fact]
    public void Pastas_duplicadas_nao_sao_escolhidas_pela_ordem_de_enumeracao()
    {
        using var raiz = Ambiente.PastaDeTeste("protocolo-duplicado");
        var a = Processos.DaPasta(Path.Combine(raiz, "0011 - 2099 - Exemplo A"));
        var b = Processos.DaPasta(Path.Combine(raiz, "0011 - 2099 - Exemplo B"));
        var unica = Processos.DaPasta(Path.Combine(raiz, "0011 - 2098 - Exemplo C"));
        var indice = DetectorProcesso.IndexarPastas([a, b, unica, unica]);
        Assert.Null(indice[new("11", 2099)]);
        Assert.Equal(unica, indice[new("11", 2098)]);
        Assert.Null(DetectorProcesso.IndexarPastas([b, a])[new("11", 2099)]);
    }

    [Fact]
    public void Cancelar_interrompe_cada_uma_das_buscas()
    {
        using var raiz = Ambiente.PastaDeTeste("detectar-cancelado");
        var p = Processos.DaPasta(raiz);
        var ct = new CancellationToken(true);
        Assert.Throws<OperationCanceledException>(() => DetectorProcesso.IndexarPastas([p], ct));
        Assert.Throws<OperationCanceledException>(() => DetectorProcesso.Inscricao(raiz, ct));
        Assert.Throws<OperationCanceledException>(() => DetectorProcesso.Descobrir(p, null, ct));
    }

    const string Atual = "01011180077001";
    const string Antiga = "01011180088002";

    static string Criar(string raiz, string nome, int dia, string? inscricao = null)
    {
        var caminho = Path.Combine(raiz, nome);
        Directory.CreateDirectory(Path.GetDirectoryName(caminho)!);
        File.WriteAllText(caminho, inscricao is null ? "exemplo" : $$"""{"inscricao":"{{inscricao}}"}""");
        File.SetLastWriteTimeUtc(caminho, new DateTime(2099, 1, dia, 12, 0, 0, DateTimeKind.Utc));
        return caminho;
    }

    [Theory]
    [InlineData("HISTÓRICO")]
    [InlineData("DOCUMENTOS/backup")]
    [InlineData("DOCUMENTOS/RELATORIO_02_2099-02-01")]
    [InlineData("PROJETO/DESPACHO 03 - 2099-02-01")]
    [InlineData("PROJETO/local-cache")]
    [InlineData("temp")]
    [InlineData(".git")]
    public void Consulta_ignora_historico_independentemente_da_data_de_copia(string pasta)
    {
        using var raiz = Ambiente.PastaDeTeste("consulta-vigente");
        Criar(raiz, ".pmvni-ai/rodada/consulta_qgis.json", 1, Atual);
        Criar(raiz, pasta + "/EVIDENCIA_QGIS.json", 2, Antiga);
        Assert.Equal(Atual, DetectorProcesso.Inscricao(raiz));
        Assert.Equal(Atual, DetectorProcesso.Descobrir(Processos.DaPasta(raiz), null).Inscricao);
    }

    [Fact]
    public void Uma_consulta_bloqueada_nao_impede_a_leitura_das_demais()
    {
        using var raiz = Ambiente.PastaDeTeste("consulta-livre");
        Criar(raiz, "levantamento/gis_consulta.json", 1, Atual);
        var ocupado = Criar(raiz, "EVIDENCIA_QGIS.json", 2, Antiga);
        using var bloqueio = File.Open(ocupado, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        Assert.Equal(Atual, DetectorProcesso.Inscricao(raiz));
    }

    [Theory]
    [InlineData("HISTÓRICO")]
    [InlineData("backup")]
    [InlineData("local-cache")]
    public void Bci_da_pasta_de_historico_nao_preenche_planilha(string pasta)
    {
        using var raiz = Ambiente.PastaDeTeste("bci-atual");
        Criar(raiz, $"DOCUMENTOS/BCI - atual - {Atual}.pdf", 1);
        Criar(raiz, $"DOCUMENTOS/{pasta}/BCI - antigo - {Antiga}.pdf", 2);
        var d = DetectorProcesso.Descobrir(Processos.DaPasta(raiz), null);
        Assert.Equal(Atual, d.Inscricao);
        Assert.Contains("atual", d.FonteInscricao);
    }

    [Fact]
    public void Empate_de_data_com_imoveis_diferentes_nao_escolhe_primeiro_da_pasta()
    {
        using var raiz = Ambiente.PastaDeTeste("inscricoes-distintas");
        Criar(raiz, $"DOCUMENTOS/BCI - A - {Atual}.pdf", 1);
        Criar(raiz, $"DOCUMENTOS/BCI - B - {Antiga}.pdf", 1);
        Criar(raiz, "gis_consulta.json", 2, Atual);
        Criar(raiz, "consulta_qgis.json", 2, Antiga);
        Assert.Null(DetectorProcesso.Inscricao(raiz));
        Assert.Null(DetectorProcesso.Descobrir(Processos.DaPasta(raiz), null).Inscricao);
    }

    [Theory]
    [InlineData("AUTOR DO PROJETO\nENDEREÇO DA OBRA")]
    [InlineData("PROJETISTA:\nRESPONSÁVEL TÉCNICO")]
    [InlineData("RESPONSÁVEL TÉCNICO: A DEFINIR")]
    [InlineData("AUTORIA: SEM INFORMAÇÃO")]
    [InlineData("AUTOR DO PROJETO: A INFORMAR")]
    [InlineData("AUTOR DO PROJETO: NÃO CONSTA")]
    [InlineData("AUTOR DO PROJETO: PROJETO ARQUITETÔNICO")]
    public void Outro_rotulo_ou_texto_provisorio_nao_vira_nome(string texto) =>
        Assert.Null(DetectorProcesso.DoTexto(texto, "ensaio").Autor);

    [Fact]
    public void Nome_na_linha_abaixo_deve_ser_mantido_sem_o_numero_do_conselho()
    {
        var d = DetectorProcesso.DoTexto("AUTOR DO PROJETO:\nANA DE EXEMPLO – CAU 12345\nENDEREÇO DA OBRA: RUA DA AMOSTRA, 10", "amostra");
        Assert.Equal("ANA DE EXEMPLO", d.Autor);
        Assert.Equal("RUA DA AMOSTRA, 10", d.Local);
    }
}
