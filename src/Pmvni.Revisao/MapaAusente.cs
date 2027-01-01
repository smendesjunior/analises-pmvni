using System.Security.Cryptography;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Pmvni.Revisao;

/// <summary>Gera o mapa nativo da localização (contrato C2, 29/11/2026) ao abrir um pacote: devolve o PNG e já pôs na
/// <paramref name="localizacao"/> a legenda, a ficha e a fonte do mapa gerado; ou null com o <paramref name="motivo"/> curto
/// ("pasta da base QGIS não configurada", "tempo esgotado"…). Quem chama põe a imagem entre os assets. A implementação do Editor
/// (base QGIS dos Ajustes, prazo e try/catch da importação) fica no Pmvni.Agentes (<c>MapaNativo.AoAbrir</c>).</summary>
public delegate byte[]? GerarMapaNativo(JsonObject documento, JsonObject localizacao, out string motivo);

/// <summary>A localização sem imagem ao abrir um pacote (29/11/2026). Um <c>.rpmvni</c> do gerador novo dos plugins traz
/// <c>origem_grafica = "mapa_nativo"</c> sem <c>imagem</c> (o Editor gera o mapa na importação feita pelo orquestrador); aberto direto
/// (análise manual, pacote copiado de outro PC), a conferência do modelo recusaria o relatório ("Localização: mapa não encontrado").
/// Diretriz do contrato: nada impede a abertura, a falta vira <c>conferir</c> no item. Ao ler o pacote, uma localização sem imagem
/// válida (mapa nativo não gerado, <c>sem_mapa</c> sem imagem, imagem que não está no pacote) recebe o mapa gerado pela base QGIS
/// (só o mapa nativo, quando há gerador) ou o aviso de mapa indisponível embutido no Editor, com a Obs. a conferir no item da
/// localização. Como as outras migrações da leitura (<see cref="TextosRevisados.MigrarTextosDaCapa"/>), a mudança fica no projeto
/// em memória e vai para o arquivo quando o analista salvar; até lá, abrir de novo refaz o mesmo (a Obs. não se repete).</summary>
public static class MapaAusente
{
    // Só o texto que o Editor acrescentou pode ser retirado ao gerar o mapa mais tarde.
    // A chave fica em Outros, fora de Chaves, portanto não é exportada no dados.json.
    const string AvisoPendente = "_aviso_pendente_mapa_nativo";
    const string InicioDoAviso = "mapa de localização ainda não gerado (";
    const string FimDoAviso = "); gere pela janela do mapa";

    /// <summary>O mesmo padrão de nome de asset do pacote (<c>assets/&lt;sha256&gt;.&lt;ext&gt;</c>).</summary>
    static readonly Regex NomeAsset = new("^assets/[0-9a-f]{64}\\.(png|jpg|webp|gif)$", RegexOptions.CultureInvariant);

    static readonly Lazy<byte[]> aviso = new(() =>
    {
        using var s = typeof(MapaAusente).Assembly.GetManifestResourceStream("Pmvni.AvisoMapaIndisponivel.png")
            ?? throw new InvalidOperationException("O aviso de mapa indisponível não está embutido no Editor.");
        using var m = new MemoryStream();
        s.CopyTo(m);
        return m.ToArray();
    });

    /// <summary>O PNG "MAPA INDISPONÍVEL" embutido no Editor (o mesmo do kit; cópia).</summary>
    public static byte[] AvisoPng => (byte[])aviso.Value.Clone();

    /// <summary>A chave do aviso entre os assets (<c>assets/&lt;sha256&gt;.png</c>).</summary>
    public static string ChaveDoAviso { get; } = Chave(aviso.Value);

    /// <summary><c>assets/&lt;sha256&gt;.png</c> de um PNG.</summary>
    public static string Chave(byte[] png) => "assets/" + Convert.ToHexStringLower(SHA256.HashData(png)) + ".png";

    /// <summary>Os bytes começam pela assinatura PNG.</summary>
    public static bool EhPng(byte[]? b) => b is [0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a, _, ..];

    /// <summary>O item que recebe a Obs. do mapa: o da localização ou do território (os mesmos termos da importação); sem nenhum,
    /// <see cref="ObsAConferir.Acrescentar"/> usa o último incluído.</summary>
    public static ItemRevisao? ItemDaLocalizacao(Projeto p) => ObsAConferir.ItemPorAssunto(p, "localiza", "zoneamento", "territ", "lote", "app ");

    /// <summary>Completa a localização sem imagem válida (ver o resumo da classe). <paramref name="imagens"/> são os assets do pacote
    /// (o mapa gerado ou o aviso entra neles). <paramref name="gerar"/> null: não consulta a base QGIS (o aviso direto). Nunca lança:
    /// uma falha do gerador vira o aviso. Também tira o quadro de observações <c>obs_mapa</c> que o modelo não consegue pôr na imagem
    /// (sem a posição em % dela, como o gerador novo manda no mapa nativo, ou de uma imagem que foi trocada): o modelo recusaria o
    /// relatório; as linhas vão para a Obs. Devolve o que mudou (null se nada).</summary>
    public static AjusteDoMapa? Completar(Projeto p, IDictionary<string, byte[]> imagens, GerarMapaNativo? gerar)
    {
        ArgumentNullException.ThrowIfNull(p);
        ArgumentNullException.ThrowIfNull(imagens);
        if (p.Documento["localizacao"] is not JsonObject loc) return null;
        bool Valida(JsonNode? no) => no is JsonValue v && v.TryGetValue<string>(out var s) && NomeAsset.IsMatch(s) && imagens.ContainsKey(s);
        var obs = new List<string>();
        var gerado = false;
        void Obs(string motivo)
        {
            obs.Add(motivo);
            ObsAConferir.Acrescentar(p, null, motivo, ItemDaLocalizacao);
        }

        var origem = loc["origem_grafica"]?.ToString();
        var consulta = (p.Documento["_conferencia_chatgpt"] as JsonObject)?["consulta_qgis"] as JsonObject;
        var legado = origem == "relatorio_pdf" || (origem is null && loc["grafica_brilliant"] is JsonValue marca
            && marca.TryGetValue<bool>(out var antiga) && antiga);
        var tentarDeNovo = gerar is not null && loc["imagem"]?.ToString() == ChaveDoAviso && loc["sem_mapa"] is null
            && consulta?["resultado"]?.ToString() is "CONFIRMADO" or "CANDIDATO";
        // O mapa refeito na janela é o que sai no relatório: com a imagem dele no pacote, só sai a imagem quebrada do recebido.
        if (p.Mapa is { } refeito && refeito.ContainsKey("imagem") && Valida(refeito["imagem"]))
        {
            if (loc.ContainsKey("imagem") && !Valida(loc["imagem"])) loc.Remove("imagem");
        }
        // Um recorte do relatório cadastral é evidência documental, mesmo quando a imagem está íntegra.
        // O mapa revisado na janela (acima) tem precedência sobre a localização recebida.
        else if (!Valida(loc["imagem"]) || legado || tentarDeNovo)
        {
            // A cópia do gerador é descartada se a base estiver indisponível. Mesmo nessa situação
            // uma consulta só ao PDF não confirma o lote para a próxima atualização manual.
            if (consulta?["modalidade"]?.ToString() == "RELATORIO_PDF" && loc["situacao"]?.ToString() == "CONFIRMADO")
                loc["situacao"] = "A_CONFIRMAR";
            MapaDoRelatorio.GuardarObservacoes(loc);
            var semMapa = loc["sem_mapa"] as JsonObject;
            string? falta = null;
            if ((origem == "mapa_nativo" || legado || tentarDeNovo) && semMapa is null)
            {
                string motivo;
                byte[]? png = null;
                if (gerar is null) motivo = "a base QGIS não foi consultada ao abrir o relatório";
                else
                {
                    // O gerador já tem prazo e try/catch; este é o último anteparo: nada que ele lance impede a abertura.
                    var copia = (JsonObject)loc.DeepClone();
                    MapaDoRelatorio.RetirarFonteDoMapa(copia);
                    try { png = gerar(p.Documento, copia, out motivo); }
                    catch (Exception e) { motivo = "falha ao gerar o desenho"; System.Diagnostics.Trace.WriteLine("Mapa ao abrir: " + e); }
                    if (EhPng(png))
                    {
                        var chave = Chave(png!);
                        imagens[chave] = png!;
                        // Edições da ficha usam dados/N/valor. Não desloque uma edição para outro
                        // rótulo ao acrescentar as linhas da base na abertura de um pacote antigo.
                        if (p.Linhas.TryGetValue(MapaDoRelatorio.Linha, out var revisao)
                            && revisao.Campos.Keys.Any(k => MapaDoRelatorio.IndiceDoValor(k) is not null)
                            && loc["dados"] is JsonArray originais && copia["dados"] is JsonArray novos)
                        {
                            var ficha = (JsonArray)originais.DeepClone();
                            foreach (var dado in novos.OfType<JsonObject>())
                                if (!originais.OfType<JsonObject>().Any(o => o["rotulo"]?.ToString() == dado["rotulo"]?.ToString()
                                    && o["valor"]?.ToString() == dado["valor"]?.ToString()))
                                    ficha.Add(dado.DeepClone());
                            copia["dados"] = ficha;
                        }
                        // O novo desenho não pode deslocar células já revisadas para outra inscrição.
                        if (EdificacoesDoRelatorio.TemEdicaoDaTabela(p))
                            copia["edificacoes"] = loc["edificacoes"]?.DeepClone();
                        MapaDoRelatorio.RetirarFonteDoMapa(loc);
                        foreach (var (k, v) in copia) if (k != "imagem") loc[k] = v?.DeepClone();
                        // O gerador remove o quadro antigo quando a base já não traz edificações e não há BCI.
                        if (!copia.ContainsKey("edificacoes")) loc.Remove("edificacoes");
                        loc["imagem"] = chave;
                        loc.Remove("sem_mapa");
                        loc.Remove("legenda_na_imagem");
                        loc.Remove("grafica_brilliant");
                        loc["origem_grafica"] = "mapa_nativo";
                        if (tentarDeNovo) RetirarAvisoPendente(p);
                        gerado = true;
                    }
                    else if (string.IsNullOrWhiteSpace(motivo)) motivo = "falha ao gerar o desenho";
                }
                if (!gerado && tentarDeNovo)
                {
                    // A referência pode ter sobrevivido sem o PNG. Reponha o asset antes da
                    // conferência do pacote, sem acrescentar outra vez a pendência do item.
                    if (!imagens.ContainsKey(ChaveDoAviso)) imagens[ChaveDoAviso] = AvisoPng;
                    MapaDoRelatorio.RetirarFonteDoMapa(loc);
                    return null;
                }
                if (!gerado) falta = InicioDoAviso + motivo.Trim().TrimEnd('.') + FimDoAviso;
            }
            else if (semMapa is not null)
                falta = "mapa de localização indisponível (" + (semMapa["motivo"]?.ToString() is { Length: > 0 } m ? m.Trim().TrimEnd('.') : "registrado na análise")
                    + "); confira a localização do lote";
            else
                falta = "mapa de localização ainda não gerado (a imagem do mapa não está no pacote); gere pela janela do mapa";

            if (falta is not null)
            {
                imagens[ChaveDoAviso] = AvisoPng;
                loc["imagem"] = ChaveDoAviso;
                MapaDoRelatorio.RetirarFonteDoMapa(loc);
                loc["legenda"] = new JsonArray();
                loc.Remove("legenda_na_imagem");
                loc.Remove("grafica_brilliant");
                loc.Remove("origem_grafica");
                var item = ItemDaLocalizacao(p) ?? p.Incluidos.LastOrDefault();
                var anterior = item is null ? null : ObsAConferir.Texto(item);
                Obs(falta);
                if (item is not null && falta.StartsWith(InicioDoAviso, StringComparison.Ordinal)
                    && falta.EndsWith(FimDoAviso, StringComparison.Ordinal) && ObsAConferir.Texto(item) != anterior)
                    item.Outros[AvisoPendente] = falta;
            }
            // As observações postas sobre a imagem recebida (em % dela) não valem para a imagem nova (como no mapa refeito na janela).
            // 2026-11-29: com o mapa nativo gerado, as linhas da IA já estão desenhadas no quadro do lote (com as calculadas da base): saem
            // sem virar Obs. Sem mapa, elas vão para a Obs. a conferir, para não se perderem.
            if (loc.ContainsKey("obs_mapa"))
            {
                if (gerado) loc.Remove("obs_mapa");
                else TirarObsDoMapa(loc, Obs);
            }
        }
        if (loc.ContainsKey("obs_mapa") && !ObsDoMapaValida(loc["obs_mapa"])) TirarObsDoMapa(loc, Obs);
        return gerado || obs.Count > 0 ? new AjusteDoMapa(gerado, obs) : null;
    }

    static void RetirarAvisoPendente(Projeto p)
    {
        foreach (var item in p.Itens)
        {
            if (item.Outros[AvisoPendente] is not JsonValue marca || !marca.TryGetValue<string>(out var aviso)
                || !aviso.StartsWith(InicioDoAviso, StringComparison.Ordinal) || !aviso.EndsWith(FimDoAviso, StringComparison.Ordinal)) continue;
            item.Outros.Remove(AvisoPendente);
            if (ObsAConferir.Texto(item) is not { } texto) continue;
            // O próprio aviso contém "; ". Procure o trecho inteiro, entre limites de motivos.
            var motivos = "; " + texto + "; ";
            var trecho = "; " + aviso + "; ";
            var indice = motivos.IndexOf(trecho, StringComparison.Ordinal);
            if (indice < 0 || indice != motivos.LastIndexOf(trecho, StringComparison.Ordinal)) continue;
            var restante = motivos.Replace(trecho, "; ", StringComparison.Ordinal);
            ResultadoDaIa.DefinirObs(p, item.Id, restante == "; " ? null : JsonValue.Create(restante[2..^2]));
        }
    }

    /// <summary>Tira o <c>obs_mapa</c>; as linhas com texto vão para a Obs. a conferir (o analista decide onde citá-las).</summary>
    static void TirarObsDoMapa(JsonObject loc, Action<string> obs)
    {
        // obs_mapa que não é objeto (lista, texto): o indexador por chave lançaria InvalidOperationException e a abertura cairia.
        var linhas = ((loc["obs_mapa"] as JsonObject)?["linhas"] as JsonArray ?? []).OfType<JsonObject>()
            .Select(l => (Texto: l["texto"]?.ToString()?.Trim().TrimEnd('.', ';', ' ') ?? "", Fonte: l["fonte"]?.ToString()?.Trim().TrimEnd('.', ';', ' ') ?? ""))
            .Where(l => l.Texto.Length > 0)
            .Select(l => l.Fonte.Length > 0 ? l.Texto + " (" + l.Fonte + ")" : l.Texto).ToList();
        loc.Remove("obs_mapa");
        if (linhas.Count > 0) obs("observações do mapa que não entraram no desenho: " + string.Join(" / ", linhas).Replace("; ", ", ", StringComparison.Ordinal));
    }

    /// <summary>O quadro de observações que o modelo põe sobre a imagem (a mesma regra de <c>Localizacao.Agrupar</c> do kit): posição
    /// inteira em % da imagem e linhas com texto e fonte.</summary>
    static bool ObsDoMapaValida(JsonNode? no)
    {
        static long? Inteiro(JsonNode? n) => n is JsonValue v && v.TryGetValue<long>(out var i) ? i : null;
        static bool Texto(JsonNode? n) => n is JsonValue v && v.TryGetValue<string>(out var s) && !string.IsNullOrWhiteSpace(s);
        return no is JsonObject o && Inteiro(o["x_pct"]) is { } x && x is >= 0 and < 100 && Inteiro(o["y_pct"]) is { } y && y is >= 0 and < 100
            && Inteiro(o["largura_pct"]) is { } largura && largura > 0 && largura <= 100 - x
            && o["linhas"] is JsonArray { Count: > 0 } linhas && linhas.All(l => l is JsonObject lo && Texto(lo["texto"]) && Texto(lo["fonte"]));
    }
}

/// <summary>O que <see cref="MapaAusente.Completar"/> mudou ao abrir: <see cref="MapaGerado"/> = o mapa nativo foi gerado pela base
/// QGIS; <see cref="Obs"/> = as Obs. a conferir registradas no item da localização (aviso de mapa indisponível, observações do mapa).</summary>
public sealed record AjusteDoMapa(bool MapaGerado, IReadOnlyList<string> Obs)
{
    public override string ToString() =>
        string.Join("; ", (MapaGerado ? new[] { "mapa de localização gerado pela base QGIS ao abrir o relatório" } : []).Concat(Obs));
}
