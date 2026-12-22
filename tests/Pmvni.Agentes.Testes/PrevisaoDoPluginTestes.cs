using Xunit;

namespace Pmvni.Agentes.Testes;

public class PrevisaoDoPluginTestes
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Todos_os_itens_conferidos_aguardam_o_fechamento_da_auditoria(bool reauditoria)
    {
        var previsao = new PrevisaoDoPlugin();
        var rodada = new RodadaDoMonitorChatGpt(new(1, "teste", "low"), [new(1, "Grupo", [1])], true);
        var monitor = new MonitorAnaliseChatGpt([rodada], null, null) { Reauditoria = reauditoria };
        string Ler(ProgressoAuditoria auditoria) => previsao.Ler(monitor with { Auditoria = auditoria },
            TimeSpan.FromMinutes(1), "auditar_relatorio", true, false, false, null).Texto;

        Assert.Equal("Em auditoria", Ler(new(0, 0, false)));
        Assert.Equal("Medindo ritmo", Ler(new(0, 1, false)));
        Assert.Equal("Aguardando fechamento", Ler(new(1, 1, false)));
        Assert.Equal(reauditoria ? "Montando relatório" : "Conferindo cobertura", Ler(new(1, 1, true)));
        monitor = monitor with { Revisao = new(28, 8, true) };
        Assert.Equal("Montando relatório", Ler(new(1, 1, true)));
    }
}
