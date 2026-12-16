using System.Runtime.InteropServices;
using Pmvni.App;
using Xunit;

namespace Pmvni.Revisao.Testes;

public class DiagnosticoNativoTestes
{
    [Fact]
    public void falha_sem_pilha_registra_so_contexto_tecnico_e_metodos_da_notificacao()
    {
        var erro = new COMException(@"relatório confidencial em C:\Dados\Rascunho.pdf", unchecked((int)0x8000FFFF));
        var texto = DiagnosticoNativo.Capturar(erro, () => new(Modulo.Relatorios, 2, typeof(Button), typeof(Border)));
        Assert.NotNull(texto);
        Assert.Contains("modulo: Relatorios", texto);
        Assert.Contains("aba: 2", texto);
        Assert.Contains("foco: Button", texto);
        Assert.Contains("popup: Border", texto);
        Assert.Contains("notificacao:", texto);
        Assert.Contains(nameof(DiagnosticoNativoTestes), texto);
        Assert.DoesNotContain("confidencial", texto);
        Assert.DoesNotContain("Rascunho", texto);
        Assert.DoesNotContain(@"\", texto);
    }

    [Fact]
    public void distingue_validacao_da_gravacao_e_da_atualizacao_da_previa()
    {
        var erro = new COMException("conteúdo privado");
        var texto = DiagnosticoNativo.Capturar(erro, () => new(Modulo.Relatorios, 1, typeof(Button), null,
            new(EstadoGravacao.NaoSalvo, Aplicando: false, EdicaoPendente: true, PreviaDesatualizada: true, AmostrandoCores: false)));
        Assert.Contains("gravacao: NaoSalvo", texto);
        Assert.Contains("aplicando: False", texto);
        Assert.Contains("edicao pendente: True", texto);
        Assert.Contains("previa desatualizada: True", texto);
        Assert.Contains("amostrando cores: False", texto);
        Assert.DoesNotContain("privado", texto);
        Assert.DoesNotContain("gravacao:", DiagnosticoNativo.Capturar(erro, () => default));
    }

    [Fact]
    public void desmontagem_da_interface_nao_substitui_a_falha_original()
    {
        var texto = DiagnosticoNativo.Capturar(new COMException(), () => throw new InvalidOperationException("texto privado"));
        Assert.Contains("interface indisponível", texto);
        Assert.DoesNotContain("texto privado", texto);
    }

    [Fact]
    public void erros_com_pilha_ou_nao_nativos_nao_consultam_a_interface()
    {
        static void Falhar() => throw new COMException();
        var comPilha = Assert.Throws<COMException>(Falhar);
        var chamadas = 0;
        foreach (var erro in new Exception?[] { null, comPilha, new InvalidOperationException() })
            Assert.Null(DiagnosticoNativo.Capturar(erro, () => { chamadas++; return default; }));
        Assert.Equal(0, chamadas);
    }

    sealed class Button { }
    sealed class Border { }
}
