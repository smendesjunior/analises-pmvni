using System.Text.Json.Nodes;
using Pmvni.App;
using Pmvni.Composicao;
using Xunit;

namespace Pmvni.Revisao.Testes;

/// <summary>Conclusão e Fontes na janela do grupo (28/11/2026): só os textos que vêm dos dados se editam; os títulos fixos do modelo não.
/// Clicar numa fonte abre a janela das Fontes inteira.</summary>
public class GruposConclusaoFontesTestes
{
    static readonly ModeloCarregado Modelo = ModeloOficial.Carregar();

    static (IReadOnlyDictionary<string, TextoDoModelo> Textos, JsonObject Dados) Render()
    {
        var caminho = Ambiente.Corpus("curto.json");
        var c = Importador.Importar(File.ReadAllBytes(caminho), caminho, Modelo, Ambiente.Contexto());
        using var pasta = Ambiente.PastaDeTeste("conclusao-fontes");
        c.ExtrairAssets(pasta);
        var json = DadosEfetivos.Gerar(c.Projeto).Json;
        var r = RelatorioRenderer.Renderizar(json, Path.Combine(pasta, "dados.json"), new OpcoesRender(true, false, EditarTextos: true), Modelo);
        Assert.True(r.Ok, string.Join("; ", r.Erros));
        return (r.Textos, JsonFiel.Ler(json).AsObject());
    }

    [Fact]
    public void textos_que_vem_dos_dados_sao_marcados_como_variaveis()
    {
        var (textos, dados) = Render();
        Assert.False(Assert.Single(textos.Values, t => t.Original == "CONCLUSÃO").Variavel);
        Assert.True(Assert.Single(textos.Values, t => t.Original == dados["conclusao"]!.GetValue<string>()).Variavel);
    }

    [Fact]
    public void conclusao_mostra_so_o_texto_da_conclusao()
    {
        var (textos, dados) = Render();
        var grupo = GruposEspeciais.Grupo(textos, GruposEspeciais.Conclusao);
        Assert.NotNull(grupo);
        var campos = GruposEspeciais.Campos(textos, grupo!);
        var c = Assert.Single(campos);
        Assert.Equal("Conclusão", c.Rotulo);
        Assert.Equal(dados["conclusao"]!.GetValue<string>(), textos[c.Chave].Original);
        Assert.StartsWith("Resumir em 3 ou 4 frases", c.Orientacao);
    }

    [Fact]
    public void fontes_mostram_rotulo_texto_e_link_de_cada_fonte_e_clicar_numa_abre_todas()
    {
        var (textos, dados) = Render();
        var grupo = GruposEspeciais.Grupo(textos, GruposEspeciais.Fontes)!;
        var campos = GruposEspeciais.Campos(textos, grupo);
        var fontes = dados["fontes"]!.AsArray();
        var esperados = fontes.Select((f, i) => new[] { $"Fonte {i + 1} · nome", $"Fonte {i + 1} · texto" }
            .Concat(f!["url"] is JsonValue u && u.TryGetValue<string>(out var url) && url.Length > 0 ? [$"Fonte {i + 1} · link"] : [])).SelectMany(x => x).ToList();
        Assert.Equal(esperados, campos.Select(c => c.Rotulo));
        Assert.Equal(fontes[0]!["rotulo"]!.GetValue<string>(), textos[campos[0].Chave].Original);
        Assert.DoesNotContain(campos, c => textos[c.Chave].Original == "FONTES E REFERÊNCIAS");
        // Clicar numa fonte (o bloco .rf dela) abre a janela das Fontes inteira.
        var umaFonte = textos[campos[1].Chave].Grupo!;
        Assert.Equal(grupo, GruposEspeciais.GrupoParaAbrir(textos, umaFonte));
        Assert.Equal("outro", GruposEspeciais.GrupoParaAbrir(textos, "outro"));
    }
}
