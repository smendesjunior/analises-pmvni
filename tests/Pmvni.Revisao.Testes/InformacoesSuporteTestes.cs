using Pmvni.App;
using Xunit;

namespace Pmvni.Revisao.Testes;

public class InformacoesSuporteTestes
{
    [Theory]
    [InlineData(true, "Informações copiadas.")]
    [InlineData(false, "Não foi possível copiar as informações.")]
    public void confirma_apenas_quando_o_sistema_aceita_o_texto(bool aceitou, string inicio)
    {
        var tentativas = new List<string>();
        var mensagem = InformacoesSuporte.Copiar(texto => { tentativas.Add(texto); return aceitou; },
            "versão de teste", "sistema", "runtime", "editor.exe", "pasta de teste");
        Assert.Equal("Análise de Projetos – PMVNI versão de teste\nWindows: sistema\nRuntime: runtime\nExecutável: editor.exe\nDados: pasta de teste",
            Assert.Single(tentativas));
        Assert.StartsWith(inicio, mensagem);
    }
}
