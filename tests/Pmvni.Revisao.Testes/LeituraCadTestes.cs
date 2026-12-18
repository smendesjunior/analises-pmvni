using System.Text.Json;
using System.Text.Json.Nodes;
using Pmvni.App.Cad;
using Xunit;

namespace Pmvni.Revisao.Testes;

public class LeituraCadTestes
{
    static LeituraDoCarimbo Completar(string linha, double numero, string campo, string valor, int? corte = null)
    {
        var leitura = new LeituraDoCarimbo([], [], [new LinhaDaPrancha(1, "Folha 1", linha, ["a"], 0, 0, 1)]);
        var enviado = JsonSerializer.SerializeToNode(new { linhas = new[] { new { numero = 1, texto = linha[..(corte ?? linha.Length)] } } })!;
        var resposta = new JsonObject { ["campos"] = new JsonObject { [campo] = new JsonObject { ["linha"] = numero, ["valor"] = valor } } };
        return ConferenciaAutomaticaCad.CompletarCarimbo(leitura, resposta.ToJsonString(), enviado);
    }

    [Theory]
    [InlineData("Lote 12", 1.5, "lote", "12", null)]
    [InlineData("Lote 12", 1, "lote", "2", null)]
    [InlineData("Quadra AB", 1, "quadra", "A", null)]
    [InlineData("Escala 1:500", 1, "escala", "1:50", null)]
    [InlineData("Inscrição 01020390100002", 1, "inscricao", "01020390100", null)]
    [InlineData("Responsável pelo projeto Fulano de Tal", 1, "autor", "Fulano de Tal", 16)]
    [InlineData("Autor Ricardo Ribeiro", 1, "autor", "Ricardo", 10)]
    public void rejeita_numero_fracionado_trecho_omitido_ou_valor_parcial(string linha, double numero, string campo, string valor, int? corte) =>
        Assert.Empty(Completar(linha, numero, campo, valor, corte).Campos);

    [Theory]
    [InlineData("Lote 12", "lote", "12")]
    [InlineData("Quadra AB, lote 3", "quadra", "AB")]
    [InlineData("Escala 1 : 500", "escala", "1:500")]
    [InlineData("IMÓVEL DE SÉRGIO COSTA", "proprietario", "Sergio Costa")]
    public void admite_campo_inteiro_da_linha_enviada(string linha, string campo, string valor) =>
        Assert.Equal(valor, Assert.Single(Completar(linha, 1, campo, valor).Campos).Valor);

    [Fact]
    public void rotulo_nao_alcanca_outra_coluna_distante_ou_folha()
    {
        var leitura = ConferenciaAutomaticaCad.LerCarimbo([
            new("a", "F1", "Área do terreno", 0, 100, 1),
            new("b", "F1", "123,45 m²", 320, 100, 1),
            new("c", "F1", "Autor do projeto:", 0, 70, 1),
            new("d", "F2", "Nome Inventado", 0, 68, 1)
        ]);
        Assert.Empty(leitura.Areas);
        Assert.DoesNotContain(leitura.Campos, c => c.Chave == "autor");
    }

    [Fact]
    public void quadro_nao_converte_endereco_e_numero_de_lote_em_area()
    {
        var leitura = ConferenciaAutomaticaCad.LerCarimbo([
            new("a", "F1", "Quadro de áreas", 0, 100, 1),
            new("b", "F1", "Terreno 123,45 m²", 0, 98, 1),
            new("c", "F1", "Endereço da obra: Rua Azul, lote 13", 0, 90, 1),
            new("d", "F1", "Lote 13", 0, 87, 1),
            new("e", "F1", "Pavimento superior 88 m²", 320, 85, 1)
        ]);
        Assert.Equal(123.45, Assert.Single(leitura.Areas).Valor);
    }

    [Fact]
    public void area_do_lote_com_unidade_nao_e_numero_do_lote()
    {
        var leitura = ConferenciaAutomaticaCad.LerCarimbo([new("a", "F1", "Área do lote 400 m²", 0, 100, 1)]);
        Assert.Equal(400, Assert.Single(leitura.Areas).Valor);
        Assert.DoesNotContain(leitura.Campos, c => c.Chave == "lote");
    }

    [Fact]
    public void rotulo_respeita_valor_da_coluna_proxima()
    {
        var leitura = ConferenciaAutomaticaCad.LerCarimbo([
            new("a", "F1", "Área de projeção", 0, 100, 1),
            new("b", "F1", "123,45 m²", 24, 100, 1),
            new("c", "F1", "Autor do projeto:", 0, 70, 1),
            new("d", "F1", "Nome Inventado", 0, 68, 1)
        ]);
        Assert.Equal(123.45, Assert.Single(leitura.Areas).Valor);
        Assert.Equal("Nome Inventado", Assert.Single(leitura.Campos, c => c.Chave == "autor").Valor);
    }
}
