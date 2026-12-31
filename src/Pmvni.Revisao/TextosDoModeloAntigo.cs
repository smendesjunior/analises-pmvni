using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Pmvni.Composicao;

namespace Pmvni.Revisao;

/// <summary>Os modelos rev. 18 anteriores endereçavam os textos pelo número do trecho. A versão do
/// manifesto é a da criação, e uma edição pode ter vindo de um Editor posterior.</summary>
internal static class TextosDoModeloAntigo
{
    static readonly Regex Posicao = new(@"\A(grupo-[a-z]+-)?([1-9][0-9]*)(/.*)?\z", RegexOptions.CultureInvariant);

    internal static bool SemVinculo(string chave) => Posicao.IsMatch(chave);

    // Posições conferidas no HTML com a conta nominal usada pela janela. A área da capa ficou
    // igual. A partir de 5.4.6 as três sequências diferem pelo diagrama (17) e pelas instruções (4).
    static readonly DateTimeOffset SemDiagrama = new(2026, 12, 8, 1, 55, 24, TimeSpan.Zero);
    static readonly DateTimeOffset InstrucoesNovas = new(2026, 12, 9, 18, 4, 2, TimeSpan.Zero);

    internal static void Migrar(Projeto p, Manifesto m, IReadOnlyList<RegistroHistorico> historico)
    {
        if (p.TextosDoModelo.Count == 0) return;
        var comparar = (p.Documento["config"] as JsonObject)?["tipo"]?.ToString() == "comparativo";
        var ultimaEdicao = historico.Where(h => h.Item == "modelo" && h.Campo is not null)
            .ToLookup(h => h.Campo!, StringComparer.Ordinal);
        foreach (var (chave, valor) in p.TextosDoModelo.ToList())
        {
            var partes = Posicao.Match(chave);
            if (!partes.Success || !int.TryParse(partes.Groups[2].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var n)) continue;
            var data = ultimaEdicao[chave].LastOrDefault()?.DataUtc;
            var id = Identificar(m, n, comparar, data >= m.CriadoEm ? data : null);
            if (id is null) continue; // fica no pacote com a chave antiga, fora do HTML e identificado em Comparar
            var destino = partes.Groups[1].Value + id + partes.Groups[3].Value;
            if (p.TextosDoModelo.ContainsKey(destino)) continue;
            p.TextosDoModelo.Remove(chave);
            if (destino == CamposDoModelo.Conclusao && valor is JsonObject campo &&
                campo["texto"] is JsonValue v && v.TryGetValue<string>(out var texto))
            {
                var fixos = Motor.CitacoesAtuais(p, TextosRevisados.OriginalConclusao(p));
                campo["texto"] = Citacoes.Converter(texto, p.Incluidos.Select(i => i.Id).ToList(), fixos).Texto;
            }
            p.TextosDoModelo[destino] = valor;
        }
        TextosRevisados.MigrarTextosDaCapa(p);
        TextosRevisados.MigrarTextoDaLocalizacao(p);
    }

    static string? Identificar(Manifesto m, int n, bool comparar, DateTimeOffset? data)
    {
        if (m.TemplateRevisao != 18 || !Version.TryParse(m.AppVersao, out var versao)) return null;
        // A comparação insere 32 trechos logo antes de ANÁLISE em todas as versões em que existe.
        var extra = comparar ? 32 : 0;
        var semDiagrama = m.Sha256Css.Equals("7bb079e35dcdfdb7e638ef1a9e1d87441712b39f56d9a4e0067c9f740904916d", StringComparison.OrdinalIgnoreCase);
        var comDiagrama = m.Sha256Css.Equals("602068b76684b960f45fac8cfcfa07fde82ab68839a4d7a8bed785438f59ac22", StringComparison.OrdinalIgnoreCase);
        if (!semDiagrama && !comDiagrama)
            return n <= 27 && versao >= new Version(4, 7, 0) && versao < new Version(5, 4, 6)
                ? CamposDoModelo.ChaveAnterior(n, comparar) : null;
        if (semDiagrama != (versao >= new Version(6, 1, 0)) || versao < new Version(5, 4, 6)) return null;
        if (n <= 66 + extra || versao >= new Version(6, 1, 16)) return CamposDoModelo.ChaveAnterior(n, comparar);
        if (n > 254 + extra) return null;

        // Se o histórico não restringir a edição a uma sequência única, não adivinhar.
        // Uma posição fora do último trecho da sequência não pode ter sido criada nela.
        var destinos = new HashSet<int>();
        var ultima = comparar ? 271 : 241;
        if (comDiagrama && n <= ultima + 13)
            destinos.Add(n == 67 + extra || n > 136 + extra && n <= 153 + extra || n == 236 + extra
                ? 0 : n <= 136 + extra ? n + 4 : n - 13);
        if ((semDiagrama || data is null || data >= SemDiagrama) && n <= ultima - 4)
            destinos.Add(n == 67 + extra || n == 219 + extra ? 0 : n + 4);
        if ((data is null || data >= InstrucoesNovas) && n <= ultima) destinos.Add(n);
        return destinos.Count == 1 ? CamposDoModelo.ChaveAnterior(destinos.Single(), comparar) : null;
    }
}
