using System.Text.Json;
using Pmvni.App;
using Xunit;

namespace Pmvni.Revisao.Testes.DespachosTestes;

public sealed class OrtografiaDespachoTestes
{
    [Fact]
    public void envia_as_palavras_portuguesas_e_o_alvo_do_clique_sem_comandos_do_navegador()
    {
        var resposta = OrtografiaDespacho.Responder(17, true, true, "adiconal", 151, 342.5,
            ["&adicional", "condicionado", "dicionário", "ortografia", "idioma", "ar-condicionado",
             "adicionais", "Adicionar ao dicionário", "Verificar ortografia"]);
        Assert.NotNull(resposta);
        var json = JsonSerializer.SerializeToElement(resposta, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        Assert.Equal("sugestoes", json.GetProperty("tipo").GetString());
        Assert.Equal(17, json.GetProperty("versao").GetInt32());
        Assert.Equal("adiconal", json.GetProperty("trecho").GetString());
        Assert.Equal(151, json.GetProperty("x").GetDouble());
        Assert.Equal(342.5, json.GetProperty("y").GetDouble());
        Assert.Equal(new[] { "adicional", "condicionado", "dicionário", "ortografia", "idioma", "ar-condicionado" },
            json.GetProperty("itens").EnumerateArray().Select(i => i.GetString()));
    }

    [Fact]
    public void preserva_a_ordem_e_tira_aceleradores_repeticoes_acoes_e_controles()
    {
        var r = OrtografiaDespacho.Responder(2, true, false, "texto fora da seleção", 10, 16,
            [null, "", "  ", "Add to dictionary", "Spell check", "Adicionar ao dicionário", "Verificar ortografia",
             "Configurações de ortografia", "Ortografia e gramática", "Idiomas…", "Mais...", "ortografia\tF7", "ação\noutra",
             "nº 123", "A&B", "Con&ferência", "Conferência", "casa de máquinas", "d’água", "guarda-corpo", "uma frase muito longa"]);
        Assert.NotNull(r);
        Assert.Null(r.Trecho);
        Assert.Equal(new[] { "Conferência", "casa de máquinas", "d’água", "guarda-corpo" }, r.Itens);
    }

    [Theory]
    [InlineData(false, true, "resutado", 3, 5)]
    [InlineData(true, true, " ", 8, 5)]
    [InlineData(true, true, null, 7, 9)]
    [InlineData(true, true, "dois termos", 4, 5)]
    [InlineData(true, true, "obra@dominio", 4, 5)]
    [InlineData(true, true, "NBR-9050", 4, 5)]
    [InlineData(true, false, null, double.NaN, 1)]
    [InlineData(true, false, null, 1, double.PositiveInfinity)]
    public void descarta_alvos_invalidos(bool editavel, bool selecao, string? trecho, double x, double y)
    {
        Assert.Null(OrtografiaDespacho.Responder(1, editavel, selecao, trecho, x, y, ["resultado"]));
    }

    [Fact]
    public void palavra_selecionada_sem_sugestao_util_nao_gera_mensagem()
    {
        Assert.Null(OrtografiaDespacho.Responder(1, true, true, "aplicável", 0, 0,
            ["aplicável", "Adicionar ao dicionário", new string('a', 81)]));
    }

    [Fact]
    public async Task menu_do_webview_com_rotulos_vazios_recupera_apenas_a_palavra_marcada()
    {
        var chamadas = 0;
        var r = await OrtografiaDespacho.DoMenuAsync(8, true, true, "resutado", 10, 20,
            ["", "", ""], palavra =>
            {
                chamadas++;
                Assert.Equal("resutado", palavra);
                return ["resutado", "resultado", "resultado", "casa\nnova", "resultados"];
            });
        Assert.NotNull(r);
        Assert.Equal(1, chamadas);
        Assert.Equal("resutado", r.Trecho);
        Assert.Equal(8, r.Versao);
        Assert.Equal(new[] { "resultado", "resultados" }, r.Itens);
    }

    [Fact]
    public async Task respeita_sugestoes_do_webview_e_nao_consulta_o_dicionario_sem_sinal_de_erro()
    {
        static string[] NaoConsultar(string _) => throw new Xunit.Sdk.XunitException("Consulta inesperada.");
        var comSugestao = await OrtografiaDespacho.DoMenuAsync(8, true, true, "resutado", 10, 20, ["", "resultado"], NaoConsultar);
        Assert.Equal("resultado", Assert.Single(comSugestao!.Itens));
        Assert.Null(await OrtografiaDespacho.DoMenuAsync(8, true, true, "resutado", 10, 20, [], NaoConsultar));
        Assert.Null(await OrtografiaDespacho.DoMenuAsync(8, true, true, "resutado", 10, 20, ["Ignorar tudo"], NaoConsultar));
        Assert.Null(await OrtografiaDespacho.DoMenuAsync(8, true, false, null, 10, 20, [""], NaoConsultar));
        Assert.Null(await OrtografiaDespacho.DoMenuAsync(8, false, true, "resutado", 10, 20, [""], NaoConsultar));
        Assert.Null(await OrtografiaDespacho.DoMenuAsync(8, true, true, "resutado final", 10, 20, [""], NaoConsultar));
        Assert.Null(await OrtografiaDespacho.DoMenuAsync(8, true, true, "resutado", 10, double.NaN, [""], NaoConsultar));
    }

    [Fact]
    public async Task ausencia_do_idioma_ou_falha_do_sistema_preserva_menu_sem_trocas()
    {
        Assert.Null(await OrtografiaDespacho.DoMenuAsync(8, true, true, "resutado", 10, 20, [""], _ => []));
        Assert.Null(await OrtografiaDespacho.DoMenuAsync(8, true, true, "resutado", 10, 20, [""],
            _ => throw new System.Runtime.InteropServices.COMException()));
    }
}
