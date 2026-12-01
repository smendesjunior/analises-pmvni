namespace Pmvni.Composicao.Kit;

/// <summary>Agrupamento da ficha de localização em grupos e colunas (o bloco de <c>main()</c> do gerar_relatorio.py do kit).</summary>
public static class Localizacao
{
    private static readonly string[] OrdemDosGrupos = { "Identificação", "Cadastro e entorno", "Áreas e edificação", "Zona e condicionantes" };

    /// <summary>Coluna (0 ou 1) dos quatro grupos conhecidos.</summary>
    private static int ColunaConhecida(string titulo) => Array.IndexOf(OrdemDosGrupos, titulo) switch { 0 or 1 => 0, _ => 1 };

    /// <summary>
    /// Devolve o equivalente de <c>dict(d['localizacao'], legenda=leg, grupos=grupos, colunas=colunas)</c>
    /// (sem <c>imagem_uri</c>, que depende do arquivo): <c>grupos</c> = lista de {titulo, dados}, em ordem de
    /// aparição e com grupos repetidos reunidos; <c>colunas</c> = duas colunas de grupos (as vazias saem);
    /// <c>legenda</c> = a dos dados ou a padrão.
    /// </summary>
    public static Dictionary<string, object?> Agrupar(IReadOnlyDictionary<string, object?> localizacao)
    {
        var grupos = new List<Dictionary<string, object?>>();
        foreach (var x in Dados.Lista(Dados.Obter(localizacao, "dados", new List<object?>())))
        {
            var t = Dados.Obter(x, "grupo");
            if (!PythonTexto.Verdadeiro(t)) t = "Dados do imóvel";
            Dictionary<string, object?>? g;
            if (grupos.Count == 0 || !Equals(grupos[^1]["titulo"], t))
            {
                g = grupos.FirstOrDefault(gr => Equals(gr["titulo"], t));
                if (g is null)
                {
                    g = new Dictionary<string, object?> { ["titulo"] = t, ["dados"] = new List<object?>() };
                    grupos.Add(g);
                }
            }
            else g = grupos[^1];
            ((List<object?>)g["dados"]!).Add(x);
        }

        List<List<Dictionary<string, object?>>> colunas;
        if (grupos.All(g => g["titulo"] is string s && Array.IndexOf(OrdemDosGrupos, s) >= 0))
        {
            colunas = new List<List<Dictionary<string, object?>>>();
            foreach (var k in new[] { 0, 1 })
                colunas.Add(grupos.Where(g => ColunaConhecida((string)g["titulo"]!) == k)
                    .OrderBy(g => Array.IndexOf(OrdemDosGrupos, (string)g["titulo"]!)).ToList());
        }
        else
        {
            colunas = new List<List<Dictionary<string, object?>>> { new(), new() };
            var soma = new[] { 0, 0 };
            foreach (var g in grupos)
            {
                var k = soma[0] <= soma[1] ? 0 : 1;
                colunas[k].Add(g);
                soma[k] += ((List<object?>)g["dados"]!).Count + 1;
            }
        }

        var legenda = Dados.Obter(localizacao, "legenda");
        if (Equals(Dados.Obter(localizacao, "origem_grafica"), "relatorio_pdf") || PythonTexto.Verdadeiro(Dados.Obter(localizacao, "sem_mapa"))) legenda = new List<object?>();
        else if (!PythonTexto.Verdadeiro(legenda)) legenda = Situacoes.LegendaPadrao;

        var r = new Dictionary<string, object?>();
        foreach (var par in localizacao) r[par.Key] = par.Value;
        // 2026-11-29: observacoes é lista; um texto único (como veio no relatório do processo de Sebastião Lameira) era percorrido
        // letra a letra pelo {% for %} e saía uma letra por linha. Texto vira lista de um item; vazios saem.
        if (r.GetValueOrDefault("observacoes") is string unica)
            r["observacoes"] = string.IsNullOrWhiteSpace(unica) ? new List<object?>() : new List<object?> { unica.Trim() };
        // Só o texto ausente em um recorte antigo recebe complemento. Coordenadas numéricas em % da imagem.
        if (r.GetValueOrDefault("obs_mapa") is { } complemento)
        {
            if (complemento is not IReadOnlyDictionary<string, object?> obs ||
                Dados.Obter(obs, "x_pct") is not long x || x is < 0 or >= 100 ||
                Dados.Obter(obs, "y_pct") is not long y || y is < 0 or >= 100 ||
                Dados.Obter(obs, "largura_pct") is not long largura || largura <= 0 || largura > 100 - x ||
                Dados.Obter(obs, "linhas") is not List<object?> { Count: > 0 } notas ||
                notas.Any(n => n is not IReadOnlyDictionary<string, object?> linha ||
                    Dados.Obter(linha, "texto") is not string texto || string.IsNullOrWhiteSpace(texto) ||
                    Dados.Obter(linha, "fonte") is not string fonte || string.IsNullOrWhiteSpace(fonte)))
                throw new MoldeErro("Confira a posição, o texto e a fonte das observações no quadro do mapa.");
        }
        if (Equals(Dados.Obter(localizacao, "origem_grafica"), "relatorio_pdf")) r["legenda_na_imagem"] = true;
        var blocos = new List<object?>();
        foreach (var grupo in Dados.Lista(Dados.Obter(localizacao, "grupos_bci", new List<object?>())))
        {
            var linhas = Dados.Lista(Dados.Obter(grupo, "dados")).Where(d =>
                Dados.Obter(d, "valor") is string v && !string.IsNullOrWhiteSpace(v) &&
                v is not ("Sem preenchimento" or "Opção marcada sem descrição" or "on" or "off")).ToList();
            if (linhas.Count == 0) continue;
            blocos.Add(new Dictionary<string, object?> { ["titulo"] = Dados.Obter(grupo, "titulo"),
                ["pares"] = linhas.Chunk(2).Select(par => (object?)par.ToList()).ToList() });
        }
        if (blocos.Count > 0 || localizacao.ContainsKey("grupos_bci")) r["grupos_bci"] = blocos;
        r["legenda"] = legenda;
        r["grupos"] = grupos.Cast<object?>().ToList();
        r["colunas"] = colunas.Where(c => c.Count > 0).Select(c => (object?)c.Cast<object?>().ToList()).ToList();
        return r;
    }
}
