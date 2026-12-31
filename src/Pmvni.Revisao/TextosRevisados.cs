using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Pmvni.Composicao;

namespace Pmvni.Revisao;

public sealed record DefinirTextoDoModelo(string Chave, string? Texto, bool Visivel) : Comando("modelo");
public sealed record DefinirVisibilidadeDoCampo(string Alvo, string Campo, bool Visivel) : Comando(Alvo);

public static class TextosRevisados
{
    static readonly Regex ChaveValida = new(@"\A(?:(?:grupo-[a-z]+-)?(?:conclusao|titulo-conclusao|[vf][0-9a-f]{32}|d[0-9a-f]{32}-[0-9]+)(?:/[A-Za-z0-9_.~%-]+)*|cabecalho|rodape-esquerda|rodape-direita)\z", RegexOptions.CultureInvariant);

    internal static string? OriginalConclusao(Projeto p) =>
        p.Documento[CamposDoModelo.Conclusao] is JsonValue v && v.TryGetValue<string>(out var texto) ? texto : null;

    internal static string? Conclusao(Projeto p, bool incluirOculta = false)
    {
        var campo = p.TextosDoModelo[CamposDoModelo.Conclusao] as JsonObject;
        var grupo = p.TextosDoModelo[CamposDoModelo.GrupoConclusao] as JsonObject;
        if (!incluirOculta && (Oculto(campo) || Oculto(grupo))) return null;
        return campo?["texto"] is JsonValue v && v.TryGetValue<string>(out var texto) ? texto : OriginalConclusao(p);

        static bool Oculto(JsonObject? o) => o?["visivel"] is JsonValue v && v.TryGetValue<bool>(out var ativo) && !ativo;
    }

    internal static Efeito? Calcular(Projeto projeto, DefinirTextoDoModelo comando)
    {
        if (comando.Chave.Length > 256 || !ChaveValida.IsMatch(comando.Chave))
            throw new ComandoRecusadoException("O campo do modelo não é reconhecido.");
        if (CabecalhoOuRodape(comando.Chave))
            throw new ComandoRecusadoException("O cabeçalho e o rodapé seguem o modelo e não se editam.");
        // Capa (28/11/2026): os rótulos fixos seguem o modelo; os textos que vêm dos dados se editam na janela da capa (capa/01).
        if (CapaDoModelo.Fixo(comando.Chave))
            throw new ComandoRecusadoException("Os rótulos fixos da capa seguem o modelo e não se editam.");
        if (CapaDoModelo.NaCapa(comando.Chave))
            throw new ComandoRecusadoException("Os textos da capa se editam na janela da capa.");
        if (LocalizacaoDoModelo.Texto(comando.Chave))
            throw new ComandoRecusadoException("O texto da localização se edita na janela do mapa.");
        var antes = projeto.TextosDoModelo[comando.Chave];
        var texto = comando.Texto is null ? null : TextoEditado.Normalizar(comando.Texto);
        if (comando.Chave == CamposDoModelo.Conclusao && texto is not null)
        {
            var atual = Conclusao(projeto, incluirOculta: true);
            texto = OriginalConclusao(projeto) is { } original && texto == DadosEfetivos.Imprimir(projeto, original)
                ? null
                : Citacoes.Converter(texto, projeto.Incluidos.Select(i => i.Id).ToList(), Motor.CitacoesAtuais(projeto, atual)).Texto;
        }
        JsonObject? depois = texto is not null || !comando.Visivel
            ? new JsonObject { ["texto"] = texto, ["visivel"] = comando.Visivel }
            : null;
        return JsonNode.DeepEquals(antes, depois) ? null
            : new Efeito(nameof(DefinirTextoDoModelo), comando.Item, comando.Chave, antes?.DeepClone(), depois);
    }

    /// <summary>Cabeçalho e rodapé seguem sempre o modelo (28/11/2026): não se editam, e alterações antigas saem ao abrir o pacote.</summary>
    public static bool CabecalhoOuRodape(string chave) => chave is "cabecalho" or "rodape-esquerda" or "rodape-direita";

    /// <summary>Pacotes de antes de 28/11/2026: um texto da capa alterado como texto do modelo passa para a linha <c>capa/01</c> (o texto
    /// vira a revisão do campo, e o oculto vira o campo oculto), para a janela da capa valer no impresso, com Desfazer e Restaurar. Os
    /// rótulos fixos e os blocos da capa seguem o modelo: a alteração antiga sai. Na próxima gravação só fica a forma nova.</summary>
    internal static void MigrarTextosDaCapa(Projeto p)
    {
        if (p.TextosDoModelo.Count == 0 || TabelasRevisao.Original(p, TabelasRevisao.ProtocoloCapa) is null) return;
        foreach (var (chave, valor) in p.TextosDoModelo.ToList())
        {
            if (chave.StartsWith(PrefixoCampo, StringComparison.Ordinal) || !CapaDoModelo.NaCapa(chave)) continue;
            p.TextosDoModelo.Remove(chave);
            if (chave.StartsWith("grupo-", StringComparison.Ordinal) || CapaDoModelo.Campo(chave) is not { } campo
                || !TabelasRevisao.Editavel(p, TabelasRevisao.ProtocoloCapa, campo)) continue;
            if (valor?["texto"] is JsonValue v && v.TryGetValue<string>(out var texto) && TextoEditado.Normalizar(texto) is { Length: > 0 } revisado)
            {
                if (!p.Linhas.TryGetValue(TabelasRevisao.ProtocoloCapa, out var r)) p.Linhas[TabelasRevisao.ProtocoloCapa] = r = new LinhaRevisao();
                if (revisado == TabelasRevisao.TextoOriginal(p, TabelasRevisao.ProtocoloCapa, campo)) r.Campos.Remove(campo);
                else r.Campos[campo] = revisado;
                if (r.Vazia) p.Linhas.Remove(TabelasRevisao.ProtocoloCapa);
            }
            // O oculto só passa para os campos com a marca "aparece" na janela da capa; nos outros (tipo, data, quadros) o usuário
            // não teria como mostrar o campo de novo.
            if (campo is "processo" or "requerente" or "protocolo" or "pontos_confirmar"
                && valor?["visivel"] is JsonValue vis && vis.TryGetValue<bool>(out var visivel) && !visivel)
                p.TextosDoModelo[ChaveCampo(TabelasRevisao.ProtocoloCapa, campo)] = false;
        }
    }

    /// <summary>Pacotes de antes da janela do mapa (28/11/2026): o texto da localização alterado como texto do modelo passa para a linha
    /// <c>localizacao/01</c> (o texto vira a revisão do campo <c>texto</c>; o oculto vira o campo oculto, que a caixa da janela mostra com a
    /// marca "aparece"). Na próxima gravação só fica a forma nova.</summary>
    internal static void MigrarTextoDaLocalizacao(Projeto p)
    {
        if (p.TextosDoModelo.Count == 0 || TabelasRevisao.Original(p, MapaDoRelatorio.Linha) is null) return;
        foreach (var (chave, valor) in p.TextosDoModelo.ToList())
        {
            if (!LocalizacaoDoModelo.Texto(chave)) continue;
            p.TextosDoModelo.Remove(chave);
            if (valor?["texto"] is JsonValue v && v.TryGetValue<string>(out var texto) && TextoEditado.Normalizar(texto) is { Length: > 0 } revisado)
            {
                if (!p.Linhas.TryGetValue(MapaDoRelatorio.Linha, out var r)) p.Linhas[MapaDoRelatorio.Linha] = r = new LinhaRevisao();
                if (revisado == TabelasRevisao.TextoOriginal(p, MapaDoRelatorio.Linha, "texto")) r.Campos.Remove("texto");
                else r.Campos["texto"] = revisado;
                if (r.Vazia) p.Linhas.Remove(MapaDoRelatorio.Linha);
            }
            if (valor?["visivel"] is JsonValue vis && vis.TryGetValue<bool>(out var visivel) && !visivel)
                p.TextosDoModelo[ChaveCampo(MapaDoRelatorio.Linha, "texto")] = false;
        }
    }

    internal static void Definir(Projeto projeto, string chave, JsonNode? valor)
    {
        // O diário de recuperação também pode conter alterações anteriores ao modelo fixo.
        if (valor is null || CabecalhoOuRodape(chave)) projeto.TextosDoModelo.Remove(chave);
        // Idem para o texto da localização, migrado para a linha localizacao/01.
        else if (LocalizacaoDoModelo.Texto(chave)) projeto.TextosDoModelo.Remove(chave);
        // Desfazer ou refazer um registro antigo sobre um texto da capa não traz de volta a alteração pelo modelo (ela foi migrada).
        else if (!chave.StartsWith(PrefixoCampo, StringComparison.Ordinal) && CapaDoModelo.NaCapa(chave)) projeto.TextosDoModelo.Remove(chave);
        else projeto.TextosDoModelo[chave] = valor.DeepClone();
    }

    const string PrefixoCampo = "campo/";

    internal static string ChaveCampo(string alvo, string campo) =>
        PrefixoCampo + Uri.EscapeDataString(alvo) + "/" + Uri.EscapeDataString(campo);

    public static bool CampoVisivel(Projeto p, string alvo, string campo) => !p.TextosDoModelo.ContainsKey(ChaveCampo(alvo, campo));

    public static IReadOnlyList<(string Alvo, string Campo)> CamposOcultos(Projeto p) =>
        p.TextosDoModelo.Select(o => o.Key.Split('/')).Where(k => k.Length == 3 && k[0] == "campo")
            .Select(k => (Alvo: Uri.UnescapeDataString(k[1]), Campo: Uri.UnescapeDataString(k[2])))
            .Where(c => c.Campo != ObsAConferir.Campo)
            // Uma marcação removida já não tem o que exibir. A chave fica no projeto para o desfazer.
            .Where(c => p.Figuras is null || !c.Campo.StartsWith("marcacao/", StringComparison.Ordinal)
                || p.Figuras.FirstOrDefault(f => f.Id == c.Alvo)?.Buscar(c.Campo.Split('/')[1]) is not null)
            .ToArray();

    internal static Efeito? Calcular(Projeto p, DefinirVisibilidadeDoCampo comando)
    {
        if (comando.Alvo.Length > 128 || comando.Campo.Length > 128)
            throw new ComandoRecusadoException("O campo não é reconhecido.");
        var chave = ChaveCampo(comando.Alvo, comando.Campo);
        var antes = p.TextosDoModelo[chave];
        var depois = comando.Visivel ? null : JsonValue.Create(false);
        return JsonNode.DeepEquals(antes, depois) ? null
            : new Efeito(nameof(DefinirVisibilidadeDoCampo), comando.Alvo, chave, antes?.DeepClone(), depois);
    }
}
