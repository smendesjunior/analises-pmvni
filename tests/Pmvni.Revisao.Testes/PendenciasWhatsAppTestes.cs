using Pmvni.App;
using Xunit;

namespace Pmvni.Revisao.Testes;

public class PendenciasWhatsAppTestes
{
    [Theory]
    [InlineData("WhatsApp", 0, null)]
    [InlineData("(1) WhatsApp", 1, "1")]
    [InlineData("\u200e(8) WhatsApp Business", 8, "8")]
    [InlineData(" (23) WhatsApp Web ", 23, "23")]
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
    public void aviso_pelo_titulo_so_para_aumento_apos_sincronizar_e_sem_aviso_da_pagina()
    {
        var p = new PendenciasWhatsApp();
        p.Reiniciar(1000);
        Assert.False(p.Atualizar("WhatsApp", 1500));
        Assert.False(p.Atualizar("(5) WhatsApp", 5000));
        Assert.False(p.Atualizar("(5) WhatsApp", 20000));
        Assert.False(p.Atualizar("WhatsApp", 21000));
        Assert.True(p.Atualizar("(1) WhatsApp", 22000));
        p.RecebeAvisosDaPagina = true;
        Assert.False(p.Atualizar("(2) WhatsApp", 23000));
        Assert.Equal(2, p.Total);
        p.Reiniciar(24000);
        Assert.Null(p.Total);
        Assert.False(p.Atualizar("(3) WhatsApp", 45000));
        Assert.True(p.Atualizar("(4) WhatsApp", 46000));
    }
}
