using System.Globalization;
using System.Text.RegularExpressions;

namespace Pmvni.App;

// Só o nome do assunto e um identificador efêmero vão nos argumentos de ativação.
// Não aceite arquivos, endereços ou comandos vindos de uma notificação.
internal enum AssuntoAviso { WhatsApp, Analise, Comparativo, Despacho, Pranchas, Exportacao, Gravacao, Kit, Atualizacao }

internal sealed record AvisoDoSistema(AssuntoAviso Assunto, string Titulo, string Mensagem)
{
    internal static (Modulo Modulo, string Acao, string? Categoria) Destino(AssuntoAviso assunto) => assunto switch
    {
        AssuntoAviso.WhatsApp => (Modulo.WhatsApp, "Abrir WhatsApp", null),
        AssuntoAviso.Despacho => (Modulo.Despachos, "Ver despachos", null),
        AssuntoAviso.Kit => (Modulo.Ajustes, "Ver kit PMVNI", CategoriasAjustes.Kit),
        AssuntoAviso.Atualizacao => (Modulo.Ajustes, "Ver atualização", CategoriasAjustes.Sobre),
        AssuntoAviso.Analise or AssuntoAviso.Comparativo or AssuntoAviso.Pranchas or
            AssuntoAviso.Exportacao or AssuntoAviso.Gravacao => (Modulo.Relatorios, "Ver relatórios", null),
        _ => throw new ArgumentOutOfRangeException(nameof(assunto))
    };

    internal static AssuntoAviso? Identificar(string? valor) =>
        Enum.TryParse<AssuntoAviso>(valor, out var assunto) && Enum.IsDefined(assunto) && assunto.ToString() == valor ? assunto : null;

    internal static string Limpar(string? texto, int limite)
    {
        // Preserve os emojis compostos. Não deixe controles de direção ou quebras
        // injetarem linhas nem corte uma sequência UTF-16 no meio.
        if (string.IsNullOrWhiteSpace(texto)) return "";
        var linha = Regex.Replace(texto, @"[\s\p{Cc}\u061C\u200B\u200E\u200F\u202A-\u202E\u2066-\u2069\uFEFF\uFFFE\uFFFF]+", " ").Trim();
        if (linha.Length <= limite) return linha;
        int fim = 0;
        foreach (var indice in StringInfo.ParseCombiningCharacters(linha))
        {
            if (indice >= limite) break;
            fim = indice;
        }
        return linha[..fim].TrimEnd() + "…";
    }

    internal static AvisoDoSistema Criar(AssuntoAviso assunto, string titulo, string mensagem, string? protocolo = null)
    {
        var numero = Limpar(protocolo, 36);
        var contexto = numero.Length == 0 ? "" : "Processo " + numero + " · ";
        return new(assunto, Limpar(titulo, 80), Limpar(contexto + mensagem, 160));
    }

    internal static AvisoDoSistema WhatsApp(string? titulo, string? corpo, int? total, bool mostrarPrevia)
    {
        // Só o que a própria notificação autorizada fornece. Nunca busque contatos,
        // texto da conversa ou o remetente em outra área do navegador.
        static bool Generico(string s) => s.TrimEnd('.', '!', '…').ToLowerInvariant() is
            "" or "whatsapp" or "whatsapp web" or "nova mensagem" or "você recebeu uma nova mensagem" or
            "você tem uma nova mensagem" or "new message" or "you have a new message" or "you received a new message";
        var origem = mostrarPrevia ? Limpar(titulo, 60) : "";
        var previa = mostrarPrevia ? Limpar(corpo, 150) : "";
        var cabecalho = Generico(origem) ? "WhatsApp" : $"WhatsApp · {origem}";
        if (Generico(previa) || previa == origem)
            previa = total switch
            {
                1 => "1 não lida. Abra o WhatsApp para conferir.",
                > 99 => "Mais de 99 não lidas. Veja as conversas pendentes.",
                > 1 => $"{total} não lidas. Veja as conversas pendentes.",
                _ => "Nova atividade. Abra o WhatsApp para ver a conversa."
            };
        return Criar(AssuntoAviso.WhatsApp, cabecalho, previa);
    }
}

// Só guarda impressões digitais efêmeras, sem nomes ou conteúdo de conversas.
internal sealed class AvisosRecentes
{
    readonly Dictionary<int, long> vistos = new();
    internal bool Aceitar(AvisoDoSistema aviso, long agora, string? identificador = null)
    {
        var chave = HashCode.Combine(aviso, identificador);
        lock (vistos)
        {
            foreach (var k in vistos.Where(par => agora - par.Value >= 4000).Select(par => par.Key).ToArray())
                vistos.Remove(k);
            return vistos.TryAdd(chave, agora);
        }
    }
}
