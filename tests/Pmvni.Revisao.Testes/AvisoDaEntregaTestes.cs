using Pmvni.Agentes;
using Pmvni.App;
using System.Text;
using Xunit;

namespace Pmvni.Revisao.Testes;

public class AvisoDaEntregaTestes
{
    [Fact]
    public void Indices_da_proposta_preservam_a_origem_sem_contaminar_outro_item_ou_uma_revisao_sem_tabela()
    {
        var bytes = Encoding.UTF8.GetBytes("""
            {"versao_esquema":"1.0.0","app_versao":"8.2.0","template_revisao":18,"sha256_css":"aa",
             "criado_em":"2026-12-22T00:00:00.0000000Z","partes":{},"avisos":[
             {"tipo":"conferencia_indice","mensagem":"Resultado divergente.","itens":[]},
             {"tipo":"conferencia_indice","mensagem":"Resultado divergente.","itens":[]},
             {"tipo":"conferencia_indice","mensagem":"Rever o limite.","itens":[]},
             {"tipo":"conferencia_indice","mensagem":"Item de teste.","itens":["X"]},
             {"mensagem":"Índices, linha 2 (to). Mensagem antiga.","itens":[]},
             {"tipo":3,"mensagem":"Outra ressalva.","itens":[]}]}
            """);
        var recebido = Manifesto.Ler(bytes);
        var salvo = Manifesto.Ler(recebido.Escrever());
        foreach (var m in new[] { recebido, salvo })
        {
            Assert.Equal(6, m.Avisos.Count);
            Assert.Empty(AvisoDaEntrega.IndicesDaProposta(m.Avisos, false));
            Assert.Equal(["Resultado divergente.", "Rever o limite."], AvisoDaEntrega.IndicesDaProposta(m.Avisos, true));
            var abrir = AvisoDaEntrega.Abertura(m.Avisos, null)!;
            Assert.Contains("Proposta da IA · Rever o limite.", abrir.Mensagem);
            Assert.DoesNotContain("Item de teste.", abrir.Mensagem);
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Conferencia_da_proposta_aparece_com_a_mescla_sem_expor_os_detalhes_na_tela_bloqueada(bool parcial)
    {
        var texto = parcial ? "32/33 itens." : null;
        var aviso = AvisoDaEntrega.Aplicacao("Revisão", "Uma linha mantida.", true, texto, conferirIndices: true);
        Assert.Equal(TomDaEntrega.Atencao, aviso.Tom);
        Assert.Contains("Uma linha mantida.", aviso.Mensagem);
        Assert.Contains("índices", aviso.Mensagem);
        Assert.Equal(parcial, aviso.Mensagem.Contains("32/33", StringComparison.Ordinal));
        var soIndices = AvisoDaEntrega.Aplicacao("Revisão", "Aplicada.", false, texto, conferirIndices: true);
        Assert.Equal(TomDaEntrega.Atencao, soIndices.Tom);
        var avisoSistema = AvisoDaEntrega.Notificacao(false, true, null, texto, conferirIndices: true);
        Assert.Equal(TomDaEntrega.Atencao, avisoSistema.Tom);
        Assert.DoesNotContain("32/33", avisoSistema.Mensagem);
        Assert.DoesNotContain("índices", avisoSistema.Mensagem);
        Assert.DoesNotContain("não aplicadas", avisoSistema.Mensagem);
        Assert.Equal(parcial, avisoSistema.Titulo == AvisoDaEntrega.ReauditoriaPendente);
        Assert.Equal(TomDaEntrega.Sucesso, AvisoDaEntrega.Notificacao(false, true, null).Tom);
    }

    const string Parcial = "Conferência pendente na entrega original. 8/15 grupos e 15/28 seções confirmados. 0/21 itens auditados.";

    [Theory]
    [InlineData(Parcial)]
    [InlineData("26/31 itens auditados. Revisão de 20/28 seções e 7/8 controles.")]
    [InlineData("31/31 itens auditados. A versão atual difere da auditada.")]
    public void Abertura_preserva_cobertura_recuperacao_e_avisos_gerais_sem_duplicar(string cobertura)
    {
        var aviso = AvisoDaEntrega.Abertura(
            [new(cobertura, []), new("Só do item", ["1"]), new(cobertura, []), new("Outra ressalva.", [])],
            "Diário recuperado.");

        Assert.NotNull(aviso);
        Assert.Equal(TomDaEntrega.Atencao, aviso.Tom);
        Assert.Equal(string.Join(Environment.NewLine, cobertura, "Outra ressalva.", "Diário recuperado."), aviso.Mensagem);
        Assert.Null(AvisoDaEntrega.Importacao(Provedor.ChatGpt, "entrega.rpmvni", null,
            abriu: true, paraRevisao: false, avisoJaExibido: true));
    }

    [Fact]
    public void Aviso_de_item_nao_rebaixa_a_entrega_e_recuperacao_sozinha_e_informativa()
    {
        Assert.Null(AvisoDaEntrega.Abertura([new("Do item", ["2"]), new(" ", [])], null));
        var recuperacao = AvisoDaEntrega.Abertura([], "Alterações recuperadas.");
        Assert.Equal(TomDaEntrega.Informacao, recuperacao?.Tom);
        Assert.Equal("Alterações recuperadas.", recuperacao?.Mensagem);
        var integra = AvisoDaEntrega.Importacao(Provedor.ChatGpt, "entrega.rpmvni", null,
            abriu: true, paraRevisao: false, avisoJaExibido: false);
        Assert.Equal(TomDaEntrega.Sucesso, integra?.Tom);
        Assert.Equal("Relatório importado", integra?.Titulo);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Oferta_sem_abrir_a_sessao_nao_confirma_auditoria_nem_herda_aviso_de_outro_processo(bool paraRevisao)
    {
        var oferta = AvisoDaEntrega.Importacao(Provedor.ChatGpt, "entrega.rpmvni", null,
            abriu: false, paraRevisao, avisoJaExibido: true);
        Assert.NotNull(oferta);
        Assert.Equal(paraRevisao ? TomDaEntrega.Atencao : TomDaEntrega.Informacao, oferta.Tom);
        Assert.DoesNotContain("concluída", oferta.Titulo);
        Assert.DoesNotContain(Parcial, oferta.Mensagem);
    }

    [Fact]
    public void Versao_para_revisao_aberta_nao_recebe_sucesso()
    {
        var aviso = AvisoDaEntrega.Importacao(Provedor.ChatGpt, "entrega.rpmvni", null,
            abriu: true, paraRevisao: true, avisoJaExibido: false);
        Assert.Equal(TomDaEntrega.Atencao, aviso?.Tom);
        Assert.Null(AvisoDaEntrega.Importacao(Provedor.ChatGpt, "entrega.rpmvni", null,
            abriu: true, paraRevisao: true, avisoJaExibido: true));
    }

    [Fact]
    public void Notificacao_distingue_pendencia_sem_copiar_texto_do_pacote_para_o_Windows()
    {
        var aviso = AvisoDaEntrega.Notificacao(paraRevisao: false, reauditoria: false, Parcial + @" C:\privado\arquivo");
        Assert.Equal(TomDaEntrega.Atencao, aviso.Tom);
        Assert.Contains("conferência pendente", aviso.Titulo);
        Assert.DoesNotContain("privado", aviso.Mensagem);
        Assert.DoesNotContain("concluída", aviso.Titulo);
        Assert.Equal("Relatório para revisão", AvisoDaEntrega.Notificacao(true, false, Parcial).Titulo);
    }

    [Fact]
    public void Notificacao_preserva_analise_integra_e_reauditoria_independente_da_cobertura_original()
    {
        var ok = AvisoDaEntrega.Notificacao(false, false, null);
        Assert.Equal(TomDaEntrega.Sucesso, ok.Tom);
        Assert.Equal("Análise concluída", ok.Titulo);
        var revisao = AvisoDaEntrega.Notificacao(false, true, Parcial);
        Assert.Equal(TomDaEntrega.Sucesso, revisao.Tom);
        Assert.Equal("Reauditoria concluída", revisao.Titulo);
        Assert.Equal("Relatório para revisão", AvisoDaEntrega.Notificacao(true, true, null).Titulo);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Reauditoria_parcial_soma_ressalvas_sem_ocultar_o_resultado_da_aplicacao(bool comIncompatibilidades)
    {
        var cobertura = AvisoDaEntrega.CoberturaDaReauditoria(true, false, 32, 33, 28, 8, false);
        var aviso = AvisoDaEntrega.Aplicacao("Reauditoria", "Resultado da aplicação.", comIncompatibilidades, cobertura);
        Assert.Equal(TomDaEntrega.Atencao, aviso.Tom);
        Assert.Contains("32/33", aviso.Mensagem);
        Assert.Contains("Resultado da aplicação.", aviso.Mensagem);
        var sistema = AvisoDaEntrega.Notificacao(false, true, Parcial, cobertura, comIncompatibilidades);
        Assert.Equal(TomDaEntrega.Atencao, sistema.Tom);
        Assert.Contains("Reauditoria", sistema.Titulo);
        Assert.DoesNotContain("concluída", sistema.Titulo);
        Assert.DoesNotContain("0/21", sistema.Mensagem);
        Assert.DoesNotContain("32/33", sistema.Mensagem);
        Assert.Contains("cobertura", sistema.Mensagem);
        Assert.Equal(comIncompatibilidades, sistema.Mensagem.Contains("não aplicadas", StringComparison.Ordinal));
    }

    [Fact]
    public void Incompatibilidade_da_mescla_avisa_sem_rebaixar_a_cobertura_ou_afetar_a_proxima_tarefa()
    {
        var ressalva = AvisoDaEntrega.Notificacao(false, true, Parcial, null, incompatibilidades: true);
        Assert.Equal(TomDaEntrega.Atencao, ressalva.Tom);
        Assert.Equal("Reauditoria concluída com ressalvas", ressalva.Titulo);
        Assert.Contains("não aplicadas", ressalva.Mensagem);
        Assert.DoesNotContain("cobertura", ressalva.Mensagem);
        Assert.DoesNotContain("0/21", ressalva.Mensagem);
        Assert.Equal("Reauditoria concluída", AvisoDaEntrega.Notificacao(false, true, null).Titulo);
        Assert.Equal("Análise concluída", AvisoDaEntrega.Notificacao(false, false, null).Titulo);
    }

    [Fact]
    public void Reauditoria_considera_apenas_o_escopo_solicitado_e_provas_da_propria_execucao()
    {
        Assert.Null(AvisoDaEntrega.CoberturaDaReauditoria(false, true, 1, 1, 0, 0, false));
        Assert.Null(AvisoDaEntrega.CoberturaDaReauditoria(true, true, 33, 33, 28, 8, false));
        Assert.Null(AvisoDaEntrega.CoberturaDaReauditoria(true, false, 0, 0, 0, 0, false));
        var parcial = AvisoDaEntrega.CoberturaDaReauditoria(false, false, 1, 2, 0, 0, false);
        Assert.Contains("1/2", parcial);
        Assert.DoesNotContain("seções", parcial);
        Assert.DoesNotContain("controles", parcial);
        var integral = AvisoDaEntrega.CoberturaDaReauditoria(true, false, 33, 33, 27, 7, false);
        Assert.Contains("27/28", integral);
        Assert.Contains("7/8", integral);
        Assert.Contains("fechamento", AvisoDaEntrega.CoberturaDaReauditoria(true, false, 33, 33, 28, 8, false));
        Assert.Contains("versão", AvisoDaEntrega.CoberturaDaReauditoria(true, false, 0, 33, 0, 0, true));
        Assert.Equal(TomDaEntrega.Sucesso, AvisoDaEntrega.Aplicacao("Revisão", "Aplicada.", false, null).Tom);
        Assert.Equal(TomDaEntrega.Atencao, AvisoDaEntrega.Aplicacao("Revisão", "Linhas mantidas.", true, null).Tom);
    }
}
