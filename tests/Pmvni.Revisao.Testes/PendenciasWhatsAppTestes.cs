using Pmvni.App;
using Xunit;

namespace Pmvni.Revisao.Testes;

public class PendenciasWhatsAppTestes
{
    const string Chegada = """
        {"tipo":"pmvni-whatsapp-aviso","id":"42","nome":"Bia","mensagem":"Olá,\nAna","foto":"data:image/png;base64,QUJD"}
        """;

    [Fact]
    public void nova_mensagem_tem_nome_previa_e_foto_apenas_quando_autorizados()
    {
        var entrada = Assert.IsType<ChegadaWhatsApp>(ChegadaWhatsApp.DaPagina(Chegada, true));
        Assert.Equal("Bia", entrada.Nome);
        Assert.Equal("Olá, Ana", entrada.Texto);
        Assert.Equal("data:image/png;base64,QUJD", entrada.Foto);
        Assert.Null(ChegadaWhatsApp.DaPagina(Chegada.Replace("data:image/png;base64,QUJD", "https://exemplo.invalid/a.png"), true)!.Foto);
        var oculto = Assert.IsType<ChegadaWhatsApp>(ChegadaWhatsApp.DaPagina(Chegada, false));
        Assert.Empty(oculto.Nome);
        Assert.Empty(oculto.Texto);
        Assert.Null(oculto.Foto);
        Assert.True(ChegadaWhatsApp.DaPagina("""{"tipo":"pmvni-whatsapp-pronto"}""", true)!.Pronta);
    }

    [Theory]
    [InlineData("null")]
    [InlineData("[]")]
    [InlineData("{")]
    [InlineData("""{"tipo":"pmvni-mensagem-desconhecida"}""")]
    [InlineData("""{"tipo":"pmvni-whatsapp-aviso"}""")]
    [InlineData("""{"tipo":"pmvni-whatsapp-aviso","id":true}""")]
    [InlineData("""{"tipo":"pmvni-whatsapp-aviso","id":"","nome":"Lia"}""")]
    public void rejeita_evento_incompleto_sem_abrir_aviso(string json) =>
        Assert.Null(ChegadaWhatsApp.DaPagina(json, true));

    [Fact]
    public void cada_mensagem_tem_um_aviso_mesmo_com_eventos_intercalados_e_textos_iguais()
    {
        var avisos = new AvisosWhatsApp();
        var a = new ChegadaWhatsApp("a", "Ana", "Oi", "foto");
        var b = a with { Id = "b" };
        Assert.Equal(AcaoAvisoWhatsApp.Novo, avisos.Receber(a, false, 1));
        Assert.Equal(AcaoAvisoWhatsApp.Repetido, avisos.Receber(a, false, 2));
        Assert.Equal(AcaoAvisoWhatsApp.Novo, avisos.Receber(b, false, 3));
        Assert.Equal(AcaoAvisoWhatsApp.Repetido, avisos.Receber(a with { Id = "1", Foto = null }, true, 4));
        Assert.Equal(AcaoAvisoWhatsApp.Vincular, avisos.Receber(b with { Id = "2", Foto = null }, true, 5));
        Assert.Equal(AcaoAvisoWhatsApp.Repetido, avisos.Receber(b with { Id = "2", Foto = null }, true, 6));
        Assert.Equal(AcaoAvisoWhatsApp.Novo, avisos.Receber(a, false, 10000));
    }

    [Fact]
    public void completa_aviso_nativo_sem_repetir_som_nem_perder_outras_mensagens()
    {
        var avisos = new AvisosWhatsApp();
        var nativo = new ChegadaWhatsApp("a", "Bia", "Oi", null);
        Assert.Equal(AcaoAvisoWhatsApp.Novo, avisos.Receber(nativo, true, 900));
        Assert.Equal(AcaoAvisoWhatsApp.Completar, avisos.Receber(nativo with { Id = "b", Foto = "foto" }, false, 930));
        Assert.Equal(AcaoAvisoWhatsApp.Novo, avisos.Receber(nativo with { Id = "c", Texto = "Tudo bem?" }, true, 970));
        Assert.Equal(AcaoAvisoWhatsApp.Novo, avisos.Receber(nativo with { Id = "d", Nome = "Lua" }, false, 980));
        avisos.Reiniciar();
        Assert.Equal(AcaoAvisoWhatsApp.Novo, avisos.Receber(nativo, true, 1000));
    }

    [Fact]
    public void sem_previa_so_a_mesma_identidade_repete_um_aviso()
    {
        var avisos = new AvisosWhatsApp();
        var a = ChegadaWhatsApp.Criar("evento-1", "Contato", "Mensagem privada", "foto", false);
        var b = ChegadaWhatsApp.Criar("evento-2", "Outro", "Outra mensagem", "foto", false);
        Assert.Equal(AcaoAvisoWhatsApp.Novo, avisos.Receber(a, true, 1));
        Assert.Equal(AcaoAvisoWhatsApp.Novo, avisos.Receber(b, false, 2));
        Assert.Equal(AcaoAvisoWhatsApp.Repetido, avisos.Receber(b, false, 3));
        Assert.Equal(AcaoAvisoWhatsApp.Repetido, avisos.Receber(a, false, 4));
        Assert.Equal(AcaoAvisoWhatsApp.Novo, avisos.Receber(a with { Id = "evento-3" }, true, 5));
        Assert.Null(avisos.PedirFoto());
        Assert.Equal(("", "", null), (a.Nome, a.Texto, a.Foto));
    }

    [Fact]
    public void resumo_generico_nao_substitui_o_remetente_e_a_foto()
    {
        var avisos = new AvisosWhatsApp();
        var dom = new ChegadaWhatsApp("a", "Bia", "Oi", "foto");
        var nativo = new ChegadaWhatsApp("b", "", "", null);
        Assert.Equal(AcaoAvisoWhatsApp.Novo, avisos.Receber(dom, false, 300));
        Assert.Equal(AcaoAvisoWhatsApp.Repetido, avisos.Receber(nativo, true, 400));
        avisos.Reiniciar();
        Assert.Equal(AcaoAvisoWhatsApp.Novo, avisos.Receber(nativo, true, 800));
        Assert.Equal(AcaoAvisoWhatsApp.Completar, avisos.Receber(dom, false, 1200));
    }

    [Theory]
    [InlineData("WhatsApp", 0, null)]
    [InlineData("(1) WhatsApp", 1, "1")]
    [InlineData("\u200e(8) WhatsApp Business", 8, "8")]
    [InlineData(" (23) WhatsApp Web ", 23, "23")]
    [InlineData("(99) WhatsApp", 99, "99")]
    [InlineData("(99+) WhatsApp", 100, "99+")]
    [InlineData("(234) WhatsApp", 234, "99+")]
    [InlineData("(42) Opções", null, null)]
    [InlineData("(999999999999999) WhatsApp", null, null)]
    [InlineData("", null, null)]
    public void selo_segue_o_titulo(string titulo, int? esperado, string? selo)
    {
        var total = PendenciasWhatsApp.LerTotal(titulo);
        Assert.Equal(esperado, total);
        Assert.Equal(selo, SeloDePendentes.Texto(total));
    }

    [Theory]
    [InlineData("https://web.whatsapp.com", true)]
    [InlineData("https://web.whatsapp.com:443/send", true)]
    [InlineData("https://web.whatsapp.com.exemplo.invalid/", false)]
    [InlineData("https://web.whatsapp.com:9443/", false)]
    [InlineData("http://web.whatsapp.com/", false)]
    [InlineData("chrome-extension://outro/options.html", false)]
    public void so_a_origem_do_whatsapp_pode_avisar(string endereco, bool esperado) =>
        Assert.Equal(esperado, PendenciasWhatsApp.EhWhatsApp(endereco));

    [Fact]
    public void pagina_sem_numero_no_titulo_atualiza_o_selo_sem_notificar_por_rolagem()
    {
        var p = new PendenciasWhatsApp();
        p.Reiniciar(0);
        Assert.False(p.Atualizar("WhatsApp", 1, 17, 2));
        Assert.Equal(17, p.Total);
        Assert.False(p.Atualizar("WhatsApp", 20000, 0, 4));
        Assert.Equal(4, p.Total);
        Assert.False(p.Atualizar("WhatsApp", 24000, 0, 6));
        Assert.Equal(6, p.Total);
        Assert.False(p.Atualizar("WhatsApp", 28000, 0, 0));
        Assert.Equal(0, p.Total);
        Assert.True(p.Atualizar("WhatsApp", 32000, 1, 3));
        Assert.Equal(3, p.Total);
        Assert.False(p.Atualizar("(1) WhatsApp", 36000, 1, 3));
    }

    [Fact]
    public void aviso_pelo_titulo_so_para_aumento_apos_sincronizar_sem_repetir_evento_recente()
    {
        var p = new PendenciasWhatsApp();
        p.Reiniciar(1000);
        Assert.False(p.Atualizar("WhatsApp", 1500));
        Assert.False(p.Atualizar("(5) WhatsApp", 5000));
        Assert.False(p.Atualizar("(5) WhatsApp", 20000));
        Assert.False(p.Atualizar("WhatsApp", 21000));
        Assert.True(p.Atualizar("(1) WhatsApp", 22000));
        p.RegistrarOcorrencia(22500);
        Assert.False(p.Atualizar("(2) WhatsApp", 23000));
        Assert.Equal(2, p.Total);
        p.Reiniciar(24000);
        Assert.Null(p.Total);
        Assert.False(p.Atualizar("(3) WhatsApp", 45000));
        Assert.True(p.Atualizar("(4) WhatsApp", 46000));
    }

    [Fact]
    public void lista_pronta_sem_entrega_mantem_reserva_apos_sincronizacao()
    {
        var p = new PendenciasWhatsApp();
        p.Reiniciar(0);
        Assert.False(p.Atualizar("WhatsApp", 100));
        p.PaginaPronta(20000);
        Assert.True(p.RecebeAvisosDaPagina);
        Assert.False(p.Atualizar("(5) WhatsApp", 21000));
        p.PaginaPronta(34000);
        Assert.True(p.Atualizar("(6) WhatsApp", 36000));
        Assert.False(p.Atualizar("(6) WhatsApp", 36001, 6, 17));
        Assert.False(p.Atualizar("(6) WhatsApp", 38000, 6, 25));
        Assert.False(p.Atualizar("(5) WhatsApp", 39000));
        p.Reiniciar(41000);
        Assert.False(p.RecebeAvisosDaPagina);
        Assert.False(p.Atualizar("(9) WhatsApp", 56000));
    }

    [Fact]
    public void sinal_de_silencio_nao_transporta_previa_e_bloqueia_reserva_apenas_na_mesma_chegada()
    {
        var sinal = ChegadaWhatsApp.DaPagina(Chegada.Replace("pmvni-whatsapp-aviso", "pmvni-whatsapp-silenciado"), true)!;
        Assert.True(sinal.Silenciada);
        Assert.False(sinal.Pronta);
        Assert.Empty(sinal.Nome);
        Assert.Empty(sinal.Texto);
        Assert.Empty(sinal.Id);
        Assert.Null(sinal.Foto);
        var p = new PendenciasWhatsApp();
        p.Reiniciar(0);
        p.PaginaPronta(0);
        Assert.False(p.Atualizar("WhatsApp", 1000));
        p.RegistrarOcorrencia(16000);
        Assert.False(p.Atualizar("(1) WhatsApp", 17000));
        Assert.False(p.Atualizar("(1) WhatsApp", 25000));
        Assert.True(p.Atualizar("(2) WhatsApp", 26000));
    }

    [Fact]
    public void aproveita_somente_previa_fornecida_pelo_whatsapp()
    {
        var aviso = AvisoDoSistema.WhatsApp("Equipe teste", "Olá!\nPodemos revisar às 14h?", 4, true);
        Assert.Equal("WhatsApp · Equipe teste", aviso.Titulo);
        Assert.Equal("Olá! Podemos revisar às 14h?", aviso.Mensagem);
        Assert.Equal(AssuntoAviso.WhatsApp, aviso.Assunto);
        Assert.Equal("Trecho recebido", AvisoDoSistema.WhatsApp("WhatsApp", "Trecho recebido", null, true).Mensagem);
        Assert.Equal("WhatsApp · Grupo", AvisoDoSistema.WhatsApp("Grupo", "", null, true).Titulo);
    }

    [Theory]
    [InlineData(null, "Nova atividade")]
    [InlineData(0, "Nova atividade")]
    [InlineData(1, "1 não lida.")]
    [InlineData(4, "4 não lidas.")]
    [InlineData(100, "Mais de 99")]
    public void aviso_generico_aproveita_contagem_sem_inventar_remetente(int? total, string trecho)
    {
        var generico = AvisoDoSistema.WhatsApp("WhatsApp", "Você recebeu uma nova mensagem.", total, true);
        Assert.StartsWith(trecho, generico.Mensagem);
        Assert.Equal(generico, AvisoDoSistema.WhatsApp(null, null, total, false));
        Assert.Equal(generico, AvisoDoSistema.WhatsApp("Nome oculto", "Informação privada", total, false));
    }

    [Fact]
    public void visual_integrado_e_local_reversivel_e_independente_de_avisos_e_inicializacao()
    {
        using var pasta = Ambiente.PastaDeTeste("visual-whatsapp");
        File.WriteAllText(Path.Combine(pasta, Ajustes.NomeArquivo),
            """{"previa_whatsapp":false,"iniciar_whatsapp":false}""");
        var ajustes = Ajustes.Carregar(pasta);
        Assert.True(ajustes.VisualWhatsApp);
        ajustes.VisualWhatsApp = false;
        ajustes.Salvar(pasta);
        var relido = Ajustes.Carregar(pasta);
        Assert.False(relido.VisualWhatsApp);
        Assert.False(relido.PreviaWhatsApp);
        Assert.False(relido.IniciarWhatsApp);
        relido.Salvar(pasta, restaurar: true);
        Assert.True(Ajustes.Carregar(pasta).VisualWhatsApp);
        Assert.False(Ajustes.Carregar(pasta).PreviaWhatsApp);
    }

    [Fact]
    public void preferencia_de_privacidade_fica_na_estacao_e_sobrevive_a_restauracao()
    {
        using var pasta = Ambiente.PastaDeTeste("previa-whatsapp");
        var ajustes = Ajustes.Carregar(pasta);
        Assert.True(ajustes.PreviaWhatsApp);
        ajustes.PreviaWhatsApp = false;
        ajustes.Salvar(pasta);
        var anterior = Ajustes.Carregar(pasta);
        Assert.False(anterior.PreviaWhatsApp);
        anterior.Salvar(pasta, restaurar: true);
        Assert.False(Ajustes.Carregar(pasta).PreviaWhatsApp);
    }

    [Fact]
    public void corta_previa_sem_quebrar_emoji_e_limpa_caracteres_de_controle()
    {
        Assert.Equal("oi fim", AvisoDoSistema.Limpar("oi\u202E\n\0 fim", 20));
        Assert.Equal("teste…", AvisoDoSistema.Limpar("teste👩🏽‍💻trabalho", 10));
        Assert.Equal(new string('x', 149) + "…", AvisoDoSistema.WhatsApp("A", new string('x', 200), 1, true).Mensagem);
    }

    [Fact]
    public void todas_as_rotas_tem_acao_e_so_aceitam_assuntos_conhecidos()
    {
        foreach (var assunto in Enum.GetValues<AssuntoAviso>())
        {
            var destino = AvisoDoSistema.Destino(assunto);
            Assert.False(string.IsNullOrWhiteSpace(destino.Acao));
            Assert.Equal(assunto, AvisoDoSistema.Identificar(assunto.ToString()));
            Assert.Contains(destino.Modulo, Faixas.Disponiveis);
        }
        Assert.Equal(Modulo.Despachos, AvisoDoSistema.Destino(AssuntoAviso.Despacho).Modulo);
        Assert.Equal(Modulo.Relatorios, AvisoDoSistema.Destino(AssuntoAviso.Analise).Modulo);
        Assert.Equal(Modulo.WhatsApp, AvisoDoSistema.Destino(AssuntoAviso.WhatsApp).Modulo);
        Assert.Equal(CategoriasAjustes.Kit, AvisoDoSistema.Destino(AssuntoAviso.Kit).Categoria);
        Assert.Equal(CategoriasAjustes.Sobre, AvisoDoSistema.Destino(AssuntoAviso.Atualizacao).Categoria);
        foreach (var valor in new[] { null, "0", "WhatsApp, Analise", "arquivo.exe", "https://exemplo.invalid" })
            Assert.Null(AvisoDoSistema.Identificar(valor));
    }

    [Fact]
    public void agrupa_so_repeticoes_do_mesmo_evento_sem_apagar_outro_processo()
    {
        var fila = new AvisosRecentes();
        var aviso = AvisoDoSistema.Criar(AssuntoAviso.Analise, "Concluída", "Abra o relatório.", "0001/2026");
        Assert.StartsWith("Processo 0001/2026", aviso.Mensagem);
        Assert.True(fila.Aceitar(aviso, 200));
        Assert.False(fila.Aceitar(aviso, 250));
        Assert.True(fila.Aceitar(AvisoDoSistema.Criar(AssuntoAviso.Analise, "Concluída", "Abra o relatório.", "0002/2026"), 300));
        Assert.True(fila.Aceitar(aviso, 4200));
        var mensagem = AvisoDoSistema.WhatsApp("Equipe", "Sim", 2, true);
        Assert.True(fila.Aceitar(mensagem, 5000, "evento-1"));
        Assert.False(fila.Aceitar(mensagem, 5001, "evento-1"));
        Assert.True(fila.Aceitar(mensagem, 5002, "evento-2"));
    }
}
