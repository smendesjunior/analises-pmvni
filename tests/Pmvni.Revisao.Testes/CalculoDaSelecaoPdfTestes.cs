using System.Text.Json;
using Pmvni.App;
using Xunit;

namespace Pmvni.Revisao.Testes;

public class CalculoDaSelecaoPdfTestes
{
    static JsonElement Regiao(string texto, int pagina=1, string? referencia=null) =>
        JsonSerializer.SerializeToElement(new { page=pagina, reference=referencia, text=texto, surroundingText="Desnível 9 m", pts=new[]{new[]{0,0},new[]{20,30}} });

    [Fact]
    public void Vincula_as_unidades_ao_rotulo_de_cada_recorte_e_ignora_entorno()
    {
        var dados = CalculoDaSelecaoPdf.Ler("Rampa", [Regiao("Projeção horizontal 12 m"),Regiao("Desnível: 60 cm")]);
        Assert.Equal(new double?[] {.6,12}, dados.Valores);
        Assert.Contains("60 cm", dados.Origens[0]);
        Assert.Contains("12 m", dados.Origens[1]);
        Assert.Null(CalculoDaSelecaoPdf.Ler("Rampa",[Regiao("Projeção horizontal 12 m")]).Valores[0]);
    }

    [Fact]
    public void Nao_mistura_vistas_ou_arquivos_e_nao_usa_ordem_dos_cliques()
    {
        var a=Regiao("Área de projeção 90 m²");
        foreach(var b in new[]{Regiao("Área do lote 300 m²",2), Regiao("Área do lote 300 m²",1,"revisao")})
            Assert.All(CalculoDaSelecaoPdf.Ler("Ocupação",[a,b]).Valores, v=>Assert.Null(v));
        var distancias=JsonSerializer.SerializeToElement(new { page=1, kind="Distância", lengthM=3, scale=new{k=.01} });
        Assert.All(CalculoDaSelecaoPdf.Ler("Rampa",[distancias,distancias]).Valores, v=>Assert.Null(v));
    }

    [Fact]
    public void Prioriza_medida_calibrada_e_descarta_gabarito_e_numeros_soltos()
    {
        var ret=JsonSerializer.SerializeToElement(new { page=1, kind="Medir retângulo", sidesM=new[]{2.5,4}, scale=new{k=.01}, text="7 x 9 m" });
        Assert.Equal(new double?[]{2.5,4},CalculoDaSelecaoPdf.Ler("Áreas",[ret]).Valores);
        var medida=JsonSerializer.SerializeToElement(new { page=1, kind="Distância", lengthM=1.25, scale=new{k=.01} });
        Assert.Equal(1.25,Assert.Single(CalculoDaSelecaoPdf.Ler("Unidades",[medida]).Valores));
        var modelo=JsonSerializer.SerializeToElement(new { page=1, kind="Gabarito", template=new{width=2,height=3}, text="2 x 3 m" });
        Assert.All(CalculoDaSelecaoPdf.Ler("Áreas",[modelo]).Valores, v=>Assert.Null(v));
    }

    [Fact]
    public void Nao_faz_conta_com_texto_truncado_ou_outra_medida_da_mesma_vista()
    {
        var parcial=JsonSerializer.SerializeToElement(new { page=1, kind="Retângulo",
            text="Desnível 50 cm. Projeção horizontal 10 m", textTruncated=true });
        Assert.All(CalculoDaSelecaoPdf.Ler("Rampa",[parcial]).Valores, v=>Assert.Null(v));
        var outra=Regiao("Desnível 70 cm");
        Assert.All(CalculoDaSelecaoPdf.Ler("Rampa",[parcial,outra]).Valores, v=>Assert.Null(v));
    }

    [Fact]
    public void Corte_de_palavra_exige_conferencia_antes_da_conta_automatica()
    {
        // A palavra cortada pode ser "não", uma unidade ou uma segunda cota.
        var cortada = JsonSerializer.SerializeToElement(new { page=1, textCut=true,
            text="Área computável 200 m² Área do terreno 400 m²" });
        Assert.All(CalculoDaSelecaoPdf.Ler("Aproveitamento",[cortada]).Valores, v=>Assert.Null(v));
        var integra = JsonSerializer.SerializeToElement(new { page=1, textCut=false, textTruncated=false,
            textUnavailable=false, text="Área computável 200 m² Área do terreno 400 m²" });
        Assert.Equal(new double?[] { 200,400 }, CalculoDaSelecaoPdf.Ler("Aproveitamento",[integra]).Valores);
    }

    [Fact]
    public void Lados_invalidos_e_medida_simulada_nao_entram_na_conta()
    {
        var ret=JsonSerializer.SerializeToElement(new { page=1, kind="Medir retângulo", sidesM="2,4", scale=new{k=.01} });
        Assert.All(CalculoDaSelecaoPdf.Ler("Áreas",[ret]).Valores, v=>Assert.Null(v));
        var molde=JsonSerializer.SerializeToElement(new { page=1, kind="Medir retângulo", template=new{width=2,height=3},
            sidesM=new[]{2,3}, scale=new{k=.01} });
        Assert.All(CalculoDaSelecaoPdf.Ler("Áreas",[molde]).Valores, v=>Assert.Null(v));
    }

    [Fact]
    public void Historico_acompanha_somente_a_evidencia_ativa()
    {
        JsonElement[] a=[Regiao("abc")];
        Assert.True(CalculoDaSelecaoPdf.MesmasRegioes(a,[Regiao("abc")]));
        Assert.False(CalculoDaSelecaoPdf.MesmasRegioes(a,[Regiao("abc",2)]));
        Assert.False(CalculoDaSelecaoPdf.MesmasRegioes(a,[Regiao("abc",1,"rev")]));
        Assert.False(CalculoDaSelecaoPdf.MesmasRegioes(a,[Regiao("abc"),Regiao("def")]));
        Assert.False(CalculoDaSelecaoPdf.MesmasRegioes(a,[JsonSerializer.SerializeToElement(new{page=1,pts=new[]{new[]{0,0},new[]{40,50}}})]));
    }
}
