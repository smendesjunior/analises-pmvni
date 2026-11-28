using System.Text;
using Pmvni.Composicao;
using Pmvni.Composicao.Web;
using Xunit;

namespace Pmvni.Web.Testes;

/// <summary>Cabeçalho e rodapé das folhas seguem sempre o modelo (28/11/2026): alterações antigas em _textos_da_revisao são ignoradas e
/// os dois não entram no catálogo de textos editáveis.</summary>
public sealed class CabecalhoRodapeFixosWebTestes
{
    [Fact]
    public void cabecalho_e_rodape_ignoram_alteracoes_antigas_e_nao_sao_editaveis()
    {
        var m = ModeloOficial.Carregar();
        const string dados = """{"config":{"orgao":"ÓRGÃO X"},"_textos_da_revisao":{"cabecalho":{"texto":"TROCADO","visivel":true},"rodape-esquerda":{"visivel":false},"rodape-direita":{"texto":"P {n}/{t}","visivel":true}}}""";
        var textos = new Dictionary<string, TextoDoModelo>();
        var c = ConfigFolhas.PadraoDeBytes(m, Encoding.UTF8.GetBytes(dados), textos);
        Assert.Equal(ConfigFolhas.Padrao(m, "ÓRGÃO X"), c);
        Assert.Empty(textos);
    }
}
