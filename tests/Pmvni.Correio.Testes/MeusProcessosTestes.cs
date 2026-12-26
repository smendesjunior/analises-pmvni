using System.Text.Json;

namespace Pmvni.Correio.Testes;

public class MeusProcessosTestes
{
    static readonly Etiqueta[] etiquetas = [
        new("a", "titular", "Equipe A", "#145929", TipoEtiqueta.Responsavel),
        new("a", "plantao", "Equipe B", "#173ECC", TipoEtiqueta.Responsavel),
        new("a", "todos", "Acompanhar", "#B28800", TipoEtiqueta.Categoria),
        new("b", "titular", "Equipe A", "#145929", TipoEtiqueta.Responsavel)];
    static readonly Conta a = new ServidorEmMemoria().Conta;
    static readonly Conta b = a with { Id = "b", Endereco = "bia@exemplo.invalid" };
    static readonly Preferencias opcoes = new() { Contas = [a, b], Etiquetas = etiquetas };
    static Resumo Item(uint uid, string conta, params string[] marcas) =>
        new(new(conta, "INBOX", 4, uid), "Processo 3210/2026", "Equipe", DateTimeOffset.UnixEpoch.AddHours(uid))
        { MessageId = "id" + uid, Etiquetas = marcas };

    [Fact]
    public void EscolhaUsaContaEChaveMesmoAposRenomearSemTocarNasMarcas()
    {
        var p = EtiquetaAnalista.Configurar(opcoes, [new("a", "titular"), new("a", "titular")], etiquetas);
        var restaurada = JsonSerializer.Deserialize<Preferencias>(JsonSerializer.Serialize(p))!;
        Assert.Single(restaurada.AnalistasDosProcessos);
        Assert.Single(restaurada.Vistas, v => v.PorAnalista);
        var original = Item(1, "a", "titular");
        var herdada = Item(2, "a") with { Referencias = ["id1"] };
        var outra = Item(3, "a", "plantao") with { Referencias = ["id1"] };
        var pessoas = etiquetas.Select(e => e with { Nome = "Renomeada" }).ToArray();
        var cartoes = Conversas.Agrupar([original, outra, herdada, Item(1, "b", "titular")], pessoas)
            .SelectMany(c => c.Cartoes).ToArray();
        var pesquisa = Pesquisa.Interpretar("processo:*") with { Analistas = restaurada.AnalistasDosProcessos };
        Assert.Equal([original.Chave, herdada.Chave], cartoes.Where(pesquisa.Aceita).OrderBy(c => c.Mensagem.Data)
            .Select(c => c.Mensagem.Chave));
        Assert.Equal(["titular"], original.Etiquetas);
        Assert.Empty(herdada.Etiquetas);
        Assert.Equal(4, cartoes.Count(Pesquisa.Interpretar("processo:*").Aceita));
        Assert.Equal(4, cartoes.Count((pesquisa with { Analistas = [] }).Aceita));
    }

    [Fact]
    public void PermiteCategoriaRestaurarPastaERecusarChaveInvalidaSemAbrirEscopo()
    {
        var p = EtiquetaAnalista.Configurar(opcoes with { Vistas = [] }, [new("a", "todos")], etiquetas);
        Assert.True(Assert.Single(p.Vistas).PorAnalista);
        var filtro = Pesquisa.Interpretar("processo:*") with { Analistas = p.AnalistasDosProcessos };
        Assert.True(filtro.Aceita(new(Item(1, "a", "todos"), [], [new(etiquetas[2], false)])));
        Assert.False(filtro.Aceita(new(Item(1, "a") with { Assunto = "Sem protocolo" }, [], [new(etiquetas[2], false)])));
        Assert.Throws<ArgumentException>(() => EtiquetaAnalista.Configurar(p, [new("b", "todos")], etiquetas));
        Assert.Throws<ArgumentException>(() => EtiquetaAnalista.Configurar(p, [new("desconhecida", "todos")], etiquetas));
        var muitas = Enumerable.Range(0, 17).Select(i => etiquetas[0] with { Chave = $"marca{i}" }).ToArray();
        Assert.Throws<ArgumentException>(() => EtiquetaAnalista.Configurar(p, muitas.Select(e => new EtiquetaAnalista("a", e.Chave)), muitas));
        Assert.Single(p.AnalistasDosProcessos);
    }

    [Fact]
    public async Task PesquisaBuscaMarcacaoAntigaERespostaRecenteMantemCursoresEIgnoraOutraConta()
    {
        await using var servidor = new ServidorEmMemoria();
        await using var ignorada = new ServidorEmMemoria { Conta = b };
        for (uint i = 1; i <= 200; i++)
        {
            var m = i == 200 ? Item(i, "a") with { Referencias = ["id1"] } :
                i < 90 ? Item(i, "a", "titular") : Item(i, "a");
            servidor.Itens.Add(m.Chave, (m, ""));
        }
        var consulta = Pesquisa.Interpretar("processo:*") with { Analistas = [new("a", "titular")] };
        var inicio = await Buscador.BuscarAsync([servidor, ignorada], consulta, "INBOX", default);
        Assert.Empty(ignorada.Consultas);
        Assert.Equal(2, inicio.Proximas.Count);
        Assert.Contains(inicio.Proximas, p => p.PorEtiqueta);
        Assert.Contains(inicio.Proximas, p => !p.PorEtiqueta);
        var segunda = await Buscador.BuscarAsync([servidor, ignorada], consulta, "INBOX", default, inicio.Proximas);
        Assert.Single(segunda.Proximas);
        Assert.False(segunda.Proximas[0].PorEtiqueta);
        var unido = inicio.Itens.Concat(segunda.Itens).DistinctBy(m => m.Chave);
        var marcadas = Conversas.Agrupar(unido, etiquetas).SelectMany(c => c.Cartoes).Where(consulta.Aceita).ToArray();
        Assert.Equal(90, marcadas.Length);
        Assert.Contains(marcadas, c => c.Mensagem.Chave.Uid == 200 && c.Marcas[0].Herdada);
        Assert.Empty(ignorada.Consultas);
        Assert.Equal(2, servidor.Consultas.Count(q => q.ChavesEtiquetas != null));
    }
}
