using System.Security.Cryptography;
using System.Text.Json.Nodes;
using Pmvni.Composicao;
using Xunit;

namespace Pmvni.Revisao.Testes;

/// <summary>2026-11-30: o resultado da reauditoria e das vistas refeitas entra no relatório aberto como alteração com histórico (um Desfazer),
/// sem desfazer as edições do analista; os itens se casam pelo id interno da IA.</summary>
public class ResultadoDaIaTestes
{
    static readonly ModeloCarregado Modelo = ModeloOficial.Carregar();

    static ConteudoPacote Importar(Action<JsonObject>? mudar = null)
    {
        var caminho = Ambiente.Corpus("longo.json");
        var dados = JsonFiel.Ler(File.ReadAllBytes(caminho));
        var itens = dados["itens"]!.AsArray();
        for (var i = 0; i < itens.Count; i++) itens[i]!["id"] = $"ia-{i + 1:00}";
        mudar?.Invoke(dados);
        return Importador.Importar(JsonFiel.Escrever(dados), caminho, Modelo, Ambiente.Contexto());
    }

    static SessaoRevisao Sessao(ConteudoPacote c) => new(c.Projeto, c.Historico, Ambiente.Contexto());

    static ItemRevisao DaIa(Projeto p, string id) => p.Itens.Single(i => i.Outros["id"]?.ToString() == id);

    static string Efetivo(Projeto p, string id, string campo) => DadosEfetivos.TextoEfetivo(p, DaIa(p, id), campo)!;

    [Fact]
    public void reauditoria_muda_so_o_que_o_analista_nao_revisou_num_so_desfazer()
    {
        var s = Sessao(Importar());
        s.Aplicar(new DefinirCampo(DaIa(s.Projeto, "ia-01").Id, "verificacao", "Texto do analista."));
        var antes = DadosEfetivos.Gerar(s.Projeto).Json;
        var novo = Importar(d =>
        {
            var itens = d["itens"]!.AsArray();
            itens[0]!["verificacao"] = "Texto novo da auditoria para o primeiro item.";
            itens[1]!["providencia"] = "Providência refeita pela auditoria.";
            itens[1]!["situacao"] = "ATENDE";
            itens[2]!["conferir"] = "a cota da escada não foi confirmada";
        }).Projeto;

        var mescla = ResultadoDaIa.Mesclar(s.Projeto, novo);
        Assert.NotNull(mescla.Lote);
        Assert.Equal(2, mescla.Alterados);
        Assert.Contains(mescla.Preservados, x => x.Contains("verificacao", StringComparison.Ordinal));
        s.Aplicar(mescla.Lote!);

        Assert.Equal("Texto do analista.", Efetivo(s.Projeto, "ia-01", "verificacao"));
        Assert.Equal("Providência refeita pela auditoria.", Efetivo(s.Projeto, "ia-02", "providencia"));
        Assert.Equal("ATENDE", JsonFiel.Ler(DadosEfetivos.Gerar(s.Projeto).Json)["itens"]![1]!["situacao"]!.GetValue<string>());
        Assert.Equal("a cota da escada não foi confirmada", ObsAConferir.Texto(DaIa(s.Projeto, "ia-03")));
        // O que a revisão grava reabre igual; um Desfazer volta ao estado do analista.
        var lido = ProjetoJson.Ler(ProjetoJson.Escrever(s.Projeto));
        Assert.Equal("a cota da escada não foi confirmada", ObsAConferir.Texto(DaIa(lido, "ia-03")));
        s.Desfazer();
        Assert.Equal(antes, DadosEfetivos.Gerar(s.Projeto).Json);
        Assert.Null(ResultadoDaIa.Mesclar(s.Projeto, s.Projeto.Clonar()).Lote);
    }

    [Fact]
    public void reauditoria_de_um_item_nao_mexe_nos_outros()
    {
        var s = Sessao(Importar());
        var novo = Importar(d =>
        {
            var itens = d["itens"]!.AsArray();
            itens[0]!["providencia"] = "Mudou no primeiro.";
            itens[1]!["providencia"] = "Mudou no segundo.";
        }).Projeto;
        var mescla = ResultadoDaIa.Mesclar(s.Projeto, novo, ["ia-02"]);
        s.Aplicar(mescla.Lote!);
        Assert.Equal("Mudou no segundo.", Efetivo(s.Projeto, "ia-02", "providencia"));
        Assert.NotEqual("Mudou no primeiro.", Efetivo(s.Projeto, "ia-01", "providencia"));
    }

    [Fact]
    public void vistas_refeitas_trocam_so_as_imagens_com_desfazer()
    {
        var c = Importar();
        var s = Sessao(c);
        s.Aplicar(new DefinirCampo(DaIa(s.Projeto, "ia-01").Id, "verificacao", "Edição que fica."));
        var png = new byte[] { 0x89, 0x50, 0x4E, 0x47, 1, 2, 3 };
        var chave = "assets/" + Convert.ToHexStringLower(SHA256.HashData(png)) + ".png";
        var projetoNovo = c.Projeto.Clonar();
        projetoNovo.Documento["diagrama"]!["planta"]!["imagem"] = chave;
        var novo = c with { Projeto = projetoNovo, Assets = new Dictionary<string, byte[]> { [chave] = png } };
        var guardadas = new List<byte[]>();

        var (lote, trocadas) = ResultadoDaIa.Vistas(s.Projeto, novo, b => { guardadas.Add(b); return chave; });
        Assert.Equal([VistasDoDiagrama.Planta], trocadas);
        Assert.Single(guardadas);
        s.Aplicar(lote!);

        var diagrama = JsonFiel.Ler(DadosEfetivos.Gerar(s.Projeto).Json)["diagrama"]!;
        Assert.Equal(chave, diagrama["planta"]!["imagem"]!.GetValue<string>());
        Assert.Null(diagrama["volumetria"]!["imagem"]);
        Assert.Null(s.Projeto.Documento["diagrama"]!["planta"]!["imagem"]);   // o recebido não muda
        Assert.Equal("Edição que fica.", Efetivo(s.Projeto, "ia-01", "verificacao"));
        Assert.Equal(chave, VistasDoDiagrama.Imagem(ProjetoJson.Ler(ProjetoJson.Escrever(s.Projeto)), VistasDoDiagrama.Planta));
        Assert.Contains("refeita pela IA", DescricaoHistorico.Texto(s.HistoricoCompleto.Last() with { Tipo = nameof(TrocarVista), Item = "planta", Depois = JsonValue.Create(chave) }, s.Projeto));
        s.Desfazer();
        Assert.Null(VistasDoDiagrama.Imagem(s.Projeto, VistasDoDiagrama.Planta));
        Assert.Throws<ComandoRecusadoException>(() => s.Aplicar(new TrocarVista(VistasDoDiagrama.Planta, "assets/x.jpg")));
    }
}
