﻿using System.Text;
using System.Text.Json.Nodes;
using Pmvni.Composicao;
using Xunit;

namespace Pmvni.Revisao.Testes;

/// <summary>Veredito manual de uma linha de tabela (índice ou ambiente): Aceitar, Divergente ou Não atende, sempre com motivo. A situação
/// segue o veredito; o recálculo (editar "No projeto", esquadrias) não a sobrescreve; Automático devolve a linha ao cálculo.</summary>
public class VereditoManualTestes
{
    private static readonly ModeloCarregado Modelo = ModeloOficial.Carregar();
    const string TO = "indices/02", A = "ambientes/01";

    private static SessaoRevisao Indices()
    {
        var caminho = Ambiente.Corpus("longo.json");
        var dados = JsonFiel.Ler(File.ReadAllBytes(caminho));
        var indices = dados["indices"]!.AsObject();
        indices["subtitulo"] = "Lote de 360,00 m² (matrícula) • zona ZOC 2.";
        var l = indices["linhas"]!.AsArray()[1]!.AsObject();
        l["icone"] = "to"; l["nome"] = "Taxa de ocupação"; l["calculo"] = "126,40 ÷ 360,00 × 100 = 35,1%.";
        l["projeto"] = "35,1%"; l["limite"] = "≤ 60%"; l["situacao"] = "CONTA_CONFERE"; l["texto"] = "Dentro do limite.";
        var c = Importador.Importar(JsonFiel.Escrever(dados), caminho, Modelo, Ambiente.Contexto());
        return new SessaoRevisao(c.Projeto, c.Historico, Ambiente.Contexto());
    }

    private static SessaoRevisao Quarto()
    {
        var caminho = Ambiente.Corpus("longo.json");
        var dados = JsonFiel.Ler(File.ReadAllBytes(caminho));
        dados["iluminacao"]!["ambientes"]![0] = new JsonObject
        {
            ["icone"] = "bed", ["nome"] = "Quarto 1", ["detalhes"] = new JsonArray("piso 12,00 m²", "Pavimento superior"), ["situacao"] = "NAO_ATENDE",
            ["vaos"] = new JsonArray(new JsonObject { ["codigo"] = "J1", ["medidas"] = "1,50 × 1,20 m", ["tipo"] = "Janela de correr", ["area"] = "1,80 m²", ["sem_area"] = "" }),
            ["minimo"] = new JsonArray(new JsonObject { ["texto"] = "12,00 ÷ 6 = 2,00 m²", ["destaque"] = true }),
            ["situacao_titulo"] = "Conferência por ambiente",
            ["textos"] = new JsonArray("Texto."),
            ["resultado"] = new JsonObject { ["total"] = "1,80 m²", ["conta"] = "J1 1,80 m²", ["comparacao"] = "Mínimo 2,00 m²; confira a esquadria." },
        };
        var c = Importador.Importar(JsonFiel.Escrever(dados), caminho, Modelo, Ambiente.Contexto());
        return new SessaoRevisao(c.Projeto, c.Historico, Ambiente.Contexto());
    }

    static string? Sit(SessaoRevisao s, string id) => TabelasRevisao.SituacaoEfetiva(s.Projeto, id);

    [Fact]
    public void aceitar_com_motivo_muda_a_situacao_e_grava()
    {
        var s = Indices();
        s.Aplicar(new DefinirVeredito(TO, Veredito.NaoAtende, "A prefeitura mediu de outro jeito."));
        Assert.Equal("NAO_ATENDE", Sit(s, TO));
        Assert.True(TabelasRevisao.VereditoEhManual(s.Projeto, TO));
        Assert.Equal("NAO_ATENDE", TabelasRevisao.SituacaoDoVeredito(s.Projeto, TO));
        s.Aplicar(new DefinirVeredito(TO, Veredito.Aceitar, "Aceito pelo analista."));
        Assert.Equal("CONTA_CONFERE", Sit(s, TO));
        Assert.Equal(Veredito.Aceitar, s.Projeto.Linhas[TO].VereditoManual);
        Assert.Equal("Aceito pelo analista.", s.Projeto.Linhas[TO].MotivoManual);
        s.Aplicar(new DefinirVeredito(TO, Veredito.Divergente, "Números não batem."));
        Assert.Equal("DIVERGENCIA", Sit(s, TO));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void sem_motivo_recusa(string? motivo)
    {
        var s = Indices();
        var e = Assert.Throws<ComandoRecusadoException>(() => s.Aplicar(new DefinirVeredito(TO, Veredito.Aceitar, motivo)));
        Assert.Equal("Escreva o motivo da decisão manual.", e.Message);
        Assert.False(TabelasRevisao.VereditoEhManual(s.Projeto, TO));
        Assert.False(s.Projeto.Linhas.ContainsKey(TO));
    }

    [Fact]
    public void veredito_desconhecido_nao_bloqueia_o_recalculo_da_linha()
    {
        var s = Indices();
        Assert.Throws<ComandoRecusadoException>(() => s.Aplicar(new DefinirVeredito(TO, (Veredito)99, "Motivo.")));
        Assert.Empty(s.Pendentes);
        Assert.False(TabelasRevisao.VereditoEhManual(s.Projeto, TO));
        s.Aplicar(RecalculoLinha.AoEditar(s.Projeto, TO, "projeto", "70%").Comando);
        Assert.Equal("NAO_ATENDE", Sit(s, TO));
    }

    [Fact]
    public void editar_no_projeto_depois_do_manual_nao_muda_a_situacao()
    {
        var s = Indices();
        s.Aplicar(new DefinirVeredito(TO, Veredito.Aceitar, "Aceito mesmo assim."));
        // 70% passa de ≤ 60%: o cálculo diria NÃO ATENDE; o manual fica.
        s.Aplicar(RecalculoLinha.AoEditar(s.Projeto, TO, "projeto", "70%").Comando);
        Assert.Equal("CONTA_CONFERE", Sit(s, TO));
        Assert.True(TabelasRevisao.VereditoEhManual(s.Projeto, TO));
        Assert.Equal("70%", TabelasRevisao.TextoEfetivo(s.Projeto, TO, "projeto"));
        Assert.Equal("Aceito mesmo assim.", s.Projeto.Linhas[TO].MotivoManual);
    }

    [Fact]
    public void automatico_volta_ao_calculo_e_desfazer_restaura_tudo()
    {
        var s = Indices();
        s.Aplicar(new DefinirVeredito(TO, Veredito.NaoAtende, "Decisão."));
        s.Aplicar(RecalculoLinha.AoEditar(s.Projeto, TO, "projeto", "30%").Comando);
        Assert.Equal("NAO_ATENDE", Sit(s, TO));   // manual: a edição não reavalia
        s.Aplicar(new DefinirVeredito(TO, Veredito.Automatico, null));
        Assert.False(TabelasRevisao.VereditoEhManual(s.Projeto, TO));
        Assert.Null(s.Projeto.Linhas.GetValueOrDefault(TO)?.MotivoManual);
        Assert.Equal("CONTA_CONFERE", Sit(s, TO));   // 30% ≤ 60%: o cálculo atende
        Assert.Null(TabelasRevisao.SituacaoDoVeredito(s.Projeto, TO));
        // Um Desfazer volta o manual e a situação juntos.
        s.Desfazer();
        Assert.True(TabelasRevisao.VereditoEhManual(s.Projeto, TO));
        Assert.Equal("NAO_ATENDE", Sit(s, TO));
        s.Desfazer(); s.Desfazer();
        Assert.False(TabelasRevisao.VereditoEhManual(s.Projeto, TO));
        Assert.Equal("CONTA_CONFERE", Sit(s, TO));
        Assert.False(s.Projeto.Linhas.ContainsKey(TO));
    }

    [Fact]
    public void esquadria_nova_nao_muda_a_situacao_manual_do_ambiente()
    {
        var s = Quarto();
        Assert.Equal("NAO_ATENDE", Sit(s, A));
        s.Aplicar(new DefinirVeredito(A, Veredito.Divergente, "Medida a conferir na obra."));
        Assert.Equal("DIVERGENCIA", Sit(s, A));
        s.Aplicar(Esquadrias.Recalcular(s.Projeto, A, [Esquadrias.Nova(A, "J2", "Janela", "1,00 × 1,00 m")], "x"));
        Assert.Equal("DIVERGENCIA", Sit(s, A));
        Assert.Equal("2,80 m²", TabelasRevisao.TextoEfetivo(s.Projeto, A, "resultado/total"));
        s.Aplicar(new DefinirVeredito(A, Veredito.Automatico, null));
        Assert.Equal("CONTA_CONFERE", Sit(s, A));
    }

    [Fact]
    public void ida_e_volta_json_com_e_sem_os_campos_novos()
    {
        var s = Indices();
        Assert.DoesNotContain("veredito_manual", Encoding.UTF8.GetString(ProjetoJson.Escrever(s.Projeto)));
        s.Aplicar(new DefinirVeredito(TO, Veredito.Aceitar, "Motivo."));
        var com = ProjetoJson.Escrever(s.Projeto);
        var texto = Encoding.UTF8.GetString(com);
        Assert.Contains("\"veredito_manual\"", texto);
        Assert.Contains("\"motivo_manual\"", texto);
        var lido = ProjetoJson.Ler(com);
        Assert.Equal(Veredito.Aceitar, lido.Linhas[TO].VereditoManual);
        Assert.Equal("Motivo.", lido.Linhas[TO].MotivoManual);
        Assert.Equal(com, ProjetoJson.Escrever(lido));
    }

    [Fact]
    public void rpmvni_antigo_sem_veredito_le_e_grava_igual()
    {
        var s = Indices();
        s.Aplicar(new DefinirSituacao(TO, "NAO_ATENDE"));
        var antigo = ProjetoJson.Escrever(s.Projeto);
        Assert.DoesNotContain("veredito_manual", Encoding.UTF8.GetString(antigo));
        var lido = ProjetoJson.Ler(antigo);
        Assert.Null(lido.Linhas[TO].VereditoManual);
        Assert.False(TabelasRevisao.VereditoEhManual(lido, TO));
        Assert.Equal(antigo, ProjetoJson.Escrever(lido));
    }

    [Fact]
    public void historico_descreve_o_veredito()
    {
        var s = Indices();
        var r = s.Aplicar(new DefinirVeredito(TO, Veredito.Aceitar, "Motivo."))!;
        var t = DescricaoHistorico.Texto(r, s.Projeto);
        Assert.Contains("Índice 02", t);
        Assert.Contains("Aceitar mesmo assim", t);
    }

    [Fact]
    public void restaurar_a_linha_limpa_o_veredito_e_desfazer_devolve()
    {
        var s = Indices();
        s.Aplicar(new DefinirVeredito(TO, Veredito.NaoAtende, "Decisão."));
        s.Aplicar(new RestaurarItemOriginal(TO));
        Assert.False(TabelasRevisao.VereditoEhManual(s.Projeto, TO));
        Assert.False(s.Projeto.Linhas.ContainsKey(TO));
        Assert.Equal("CONTA_CONFERE", Sit(s, TO));
        // O recálculo volta a valer.
        s.Aplicar(RecalculoLinha.AoEditar(s.Projeto, TO, "projeto", "70%").Comando);
        Assert.Equal("NAO_ATENDE", Sit(s, TO));
        s.Desfazer();
        s.Desfazer();
        Assert.Equal(Veredito.NaoAtende, s.Projeto.Linhas[TO].VereditoManual);
        Assert.Equal("Decisão.", s.Projeto.Linhas[TO].MotivoManual);
        Assert.Equal("NAO_ATENDE", Sit(s, TO));
    }

    [Fact]
    public void restaurar_linha_ja_original_nao_registra_nada()
    {
        var s = Indices();
        s.Aplicar(new DefinirVeredito(TO, Veredito.Aceitar, "Motivo."));
        Assert.NotNull(s.Aplicar(new RestaurarItemOriginal(TO)));
        Assert.Null(s.Aplicar(new RestaurarItemOriginal(TO)));
    }

    [Fact]
    public void situacao_escolhida_a_mao_vira_veredito_manual_e_resiste_a_edicao()
    {
        var s = Indices();
        s.Aplicar(new DefinirSituacao(TO, "DIVERGENCIA", DaMao: true));
        Assert.Equal(Veredito.Divergente, s.Projeto.Linhas[TO].VereditoManual);
        Assert.False(string.IsNullOrWhiteSpace(s.Projeto.Linhas[TO].MotivoManual));
        s.Aplicar(RecalculoLinha.AoEditar(s.Projeto, TO, "projeto", "70%").Comando);
        Assert.Equal("DIVERGENCIA", Sit(s, TO));
        Assert.True(TabelasRevisao.VereditoEhManual(s.Projeto, TO));
        // Um Desfazer volta a edição; outro volta a situação e o veredito juntos.
        s.Desfazer();
        s.Desfazer();
        Assert.False(TabelasRevisao.VereditoEhManual(s.Projeto, TO));
        Assert.Equal("CONTA_CONFERE", Sit(s, TO));
        Assert.False(s.Projeto.Linhas.ContainsKey(TO));
    }

    [Fact]
    public void situacao_a_mao_depois_de_aceitar_troca_o_veredito_sem_contradicao()
    {
        var s = Indices();
        s.Aplicar(new DefinirVeredito(TO, Veredito.Aceitar, "Meu motivo."));
        s.Aplicar(new DefinirSituacao(TO, "NAO_ATENDE", DaMao: true));
        Assert.Equal(Veredito.NaoAtende, s.Projeto.Linhas[TO].VereditoManual);
        Assert.Equal("NAO_ATENDE", Sit(s, TO));
        // Automático volta ao cálculo (35,1% ≤ 60% atende).
        s.Aplicar(new DefinirVeredito(TO, Veredito.Automatico, null));
        Assert.False(TabelasRevisao.VereditoEhManual(s.Projeto, TO));
        Assert.Equal("CONTA_CONFERE", Sit(s, TO));
    }

    [Fact]
    public void situacao_a_mao_sem_veredito_equivalente_limpa_o_manual()
    {
        var s = Indices();
        s.Aplicar(new DefinirVeredito(TO, Veredito.Aceitar, "Motivo."));
        s.Aplicar(new DefinirSituacao(TO, "PENDENTE", DaMao: true));
        Assert.False(TabelasRevisao.VereditoEhManual(s.Projeto, TO));
        Assert.Equal("PENDENTE", Sit(s, TO));
        Assert.Null(s.Projeto.Linhas[TO].MotivoManual);
        s.Desfazer();
        Assert.Equal(Veredito.Aceitar, s.Projeto.Linhas[TO].VereditoManual);
        Assert.Equal("CONTA_CONFERE", Sit(s, TO));
    }

    [Fact]
    public void situacao_sem_a_mao_nao_vira_veredito()
    {
        var s = Indices();
        s.Aplicar(new DefinirSituacao(TO, "NAO_ATENDE"));
        Assert.False(TabelasRevisao.VereditoEhManual(s.Projeto, TO));
    }

    [Fact]
    public void rever_com_a_ia_ignora_linhas_com_veredito_manual()
    {
        var s = Indices();
        Assert.True(TabelasRevisao.SituacaoLivreParaIa(s.Projeto, TO));
        s.Aplicar(new DefinirVeredito(TO, Veredito.Aceitar, "Motivo."));
        Assert.False(TabelasRevisao.SituacaoLivreParaIa(s.Projeto, TO));
    }
}
