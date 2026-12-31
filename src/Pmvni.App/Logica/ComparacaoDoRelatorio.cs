using System.Text.Json.Nodes;
using Pmvni.Composicao;
using Pmvni.Revisao;

namespace Pmvni.App;

/// <summary>Usa o mesmo catálogo da janela, com os números atuais e a redação original de cada campo.</summary>
public static class ComparacaoDoRelatorio
{
    public static string Texto(Projeto p, IReadOnlyList<RegistroHistorico> historico, IReadOnlyDictionary<string, TextoDoModelo> catalogo)
    {
        var itens = Comparacao.Diferencas(p, historico);
        var tabelas = Comparacao.DiferencasLinhas(p);
        var blocos = new List<string>();
        var rotulos = new Dictionary<string, string>();
        foreach (var titulo in new[] { GruposEspeciais.Conclusao, GruposEspeciais.Fontes })
            if (GruposEspeciais.Grupo(catalogo, titulo) is { } id)
                foreach (var c in GruposEspeciais.Campos(catalogo, id)) rotulos[c.Chave] = c.Rotulo;
        foreach (var (chave, valor) in p.TextosDoModelo)
        {
            if (chave.StartsWith("campo/", StringComparison.Ordinal) || valor is not JsonObject revisao) continue;
            if (!catalogo.TryGetValue(chave, out var campo))
            {
                var oculto = revisao["visivel"] is JsonValue vis && vis.TryGetValue<bool>(out var mostrar) && !mostrar;
                blocos.Add("Texto sem campo correspondente no modelo atual · " + chave +
                    (oculto ? "\n  Oculto no relatório." : "") + (revisao["texto"] is { } t ? "\n  Revisado: " + t : ""));
                continue;
            }
            if (campo.Atual == campo.Original && campo.Visivel) continue;
            var nome = rotulos.GetValueOrDefault(chave) ?? (campo.Grupo is { } g && catalogo.TryGetValue(g, out var grupo)
                ? grupo.Original + " · " + campo.Original : campo.Original);
            var texto = nome + (campo.Visivel ? "" : "\n  Oculto no relatório.");
            if (campo.Atual != campo.Original)
                texto += "\n  Original: " + Exibir(campo.Original) + "\n  Revisado: " + Exibir(campo.Atual);
            blocos.Add(texto);
        }
        if (p.Mapa is { } mapa)
        {
            var recebido = p.Documento["localizacao"] as JsonObject;
            var mudancas = new List<string> { "Mapa da localização refeito" };
            foreach (var (campo, nome) in new[] { ("imagem", "Imagem"), ("legenda", "Legenda"), ("dados", "Ficha do imóvel"),
                ("edificacoes", "Edificações existentes"), ("indicacao", "Terreno indicado"), ("fonte", "Fonte") })
            {
                var antes = recebido?[campo == "indicacao" ? MapaDoRelatorio.ChaveIndicacao : campo];
                if (!mapa.TryGetPropertyValue(campo, out var atual) && campo != "indicacao" || JsonNode.DeepEquals(antes, atual)) continue;
                mudancas.Add(campo == "fonte" ? $"  Fonte original: {Exibir(antes?.ToString())}\n  Fonte revisada: {Exibir(atual?.ToString())}"
                    : "  " + nome + " · alteração na revisão");
            }
            blocos.Add(string.Join("\n", mudancas));
        }
        if (ComparacaoFiguras.Texto(p) is { Length: > 0 } figuras) blocos.Add(figuras);
        var principal = Comparacao.Texto(itens, Comparacao.CitacoesImportadas(p, historico), tabelas,
            outrasAlteracoes: blocos.Count > 0 || tabelas.Count > 0);
        blocos.Insert(0, principal);
        return string.Join("\n\n", blocos);
    }

    static string Exibir(string? texto) => string.IsNullOrEmpty(texto) ? "(vazio)" : texto;
}
