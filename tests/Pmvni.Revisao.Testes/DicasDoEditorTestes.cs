using Pmvni.App;
using Xunit;

namespace Pmvni.Revisao.Testes;

/// <summary>Faixa "Você sabia?" do cabeçalho (2026-12-02): as 50 curiosidades das normas e a ordem sem repetição seguida.</summary>
public class DicasDoEditorTestes
{
    [Fact]
    public void sao_50_curiosidades_25_de_cada_lei()
    {
        Assert.Equal(50, DicasDoEditor.Todas.Count);
        Assert.Equal(25, DicasDoEditor.Todas.Count(d => d.Categoria == DicasDoEditor.CodigoDeObras));
        Assert.Equal(25, DicasDoEditor.Todas.Count(d => d.Categoria == DicasDoEditor.Pdm));
        Assert.Equal(50, DicasDoEditor.Todas.Select(d => d.Texto).Distinct().Count());
    }

    [Fact]
    public void cada_curiosidade_termina_citando_a_propria_lei_e_o_dispositivo()
    {
        Assert.All(DicasDoEditor.Todas, d =>
        {
            Assert.Matches(@"\(" + System.Text.RegularExpressions.Regex.Escape(d.Categoria) + @", (arts?\. |Anexo )[^)]+\)\.$", d.Texto);
            Assert.DoesNotContain("Você sabia", d.Texto);   // o selo já diz
            Assert.InRange(d.Texto.Length, 40, 175);
        });
    }

    [Fact]
    public void sequencia_nunca_repete_em_seguida_e_mostra_todas_antes_de_repetir()
    {
        var s = new SequenciaDeDicas(DicasDoEditor.Todas, sorteio: new Random(7));
        var anterior = s.Atual;
        var primeiraRodada = new List<DicaDoEditor>();
        for (var i = 0; i < DicasDoEditor.Todas.Count * 20; i++)
        {
            var d = s.Proxima();
            Assert.NotEqual(anterior, d);
            anterior = d;
            if (i < DicasDoEditor.Todas.Count - 1) primeiraRodada.Add(d);
        }
        Assert.Equal(primeiraRodada.Count, primeiraRodada.Distinct().Count());
    }

    [Fact]
    public void sequencia_com_uma_dica_so_nao_falha()
    {
        var unica = new DicaDoEditor(DicasDoEditor.Pdm, "Uma só (PDM, art. 1º).");
        var s = new SequenciaDeDicas([unica]);
        Assert.Same(unica, s.Proxima());
        Assert.Throws<ArgumentException>(() => new SequenciaDeDicas([]));
    }
}
