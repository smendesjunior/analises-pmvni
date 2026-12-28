using System.Text.RegularExpressions;

namespace Pmvni.App;

/// <summary>Prioriza contadores globais. Os marcadores da lista podem estar filtrados ou fora da tela.</summary>
internal sealed partial class PendenciasWhatsApp
{
    static readonly Uri Origem = new(Modulos.Endereco(Modulo.WhatsApp));

    internal static bool EhWhatsApp(string endereco) =>
        Uri.TryCreate(endereco, UriKind.Absolute, out var uri) &&
        uri.Scheme == Origem.Scheme && uri.Host == Origem.Host && uri.Port == Origem.Port;

    [GeneratedRegex(@"^[\s\p{Cf}]*(?:\(([0-9]+)(\+?)\)[\s\p{Cf}]*)?WhatsApp\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Titulo();

    internal static int? LerTotal(string titulo)
    {
        var m = Titulo().Match(titulo);
        if (!m.Success) return null;
        if (!m.Groups[1].Success) return 0;
        if (!int.TryParse(m.Groups[1].Value, out var n)) return null;
        return n == 99 && m.Groups[2].Length > 0 ? 100 : n;
    }

    // Executado só na página principal, inclusive quando oculta. Não trafegam nomes, mensagens ou HTML.
    internal const string LerPagina = """
        (() => {
          if (window !== window.top || location.origin !== "https://web.whatsapp.com") return null;
          const limpar = s => (s || "").replace(/\p{Cf}/gu, "").replace(/\s+/g, " ").trim();
          const numero = s => {
            const m = limpar(s).match(/^(\d{1,7})(\+?)$/);
            return m ? +m[1] + (m[2] ? 1 : 0) : 0;
          };
          function pendentes(el) {
            const rotulo = limpar(el.getAttribute("aria-label"));
            const m = rotulo.match(/(\d+\+?)\s*(?:(?:mensage(?:m|ns)|conversas?|mensajes?|chats?)\s+(?:não lid[ao]s?|no leíd[ao]s?)|unread (?:messages?|chats?))/i);
            if (m) return numero(m[1]);
            if (/^(?:não lid[ao]s?|unread|no leídos?|mensage(?:m|ns) não lid[ao]s?|unread messages?)$/i.test(rotulo)
                || el.matches('[data-testid*="unread-count"],[data-testid*="unread-badge"]'))
              return numero(el.textContent);
            return 0;
          }
          const lista = document.querySelector("#pane-side") || document.querySelector('#side [role="grid"], #side [role="list"]');
          const botoes = document.querySelectorAll(
            '[aria-label^="Conversas" i],[aria-label^="Chats" i],[title="Conversas" i],[title="Chats" i],'
            + '[data-icon^="chats-"],[data-icon="chats"],[data-testid="chat-list-tab"],#unread-filter');
          let geral = 0;
          for (const item of botoes) {
            if (lista?.contains(item) || item.closest("#main")) continue;
            const botao = item.closest('button,[role="button"],[role="tab"]') || item;
            if (botao.contains(lista) || botao.matches('[role="list"],[role="grid"]')) continue;
            geral = Math.max(geral, pendentes(botao), numero(botao.textContent));
            for (const el of botao.querySelectorAll('span,div[dir], [aria-label]'))
              geral = Math.max(geral, pendentes(el), numero(el.textContent));
          }
          for (const el of document.querySelectorAll('nav [aria-label], [role="navigation"] [aria-label], header [aria-label]')) {
            if (!el.closest("#pane-side,#main") && /conversas?|chats?|mensage(?:m|ns)|messages?/i.test(el.getAttribute("aria-label")))
              geral = Math.max(geral, pendentes(el));
          }
          if (!lista && !geral) return null;
          const linhas = new Map();
          for (const el of lista?.querySelectorAll('[aria-label*="lid" i],[aria-label*="unread" i],[aria-label*="leíd" i],[data-testid*="unread"]') || []) {
            const n = pendentes(el);
            if (!n) continue;
            const linha = el.closest('[role="listitem"],[role="row"],[data-testid="cell-frame-container"]') || el;
            linhas.set(linha, Math.max(n, linhas.get(linha) || 0));
          }
          return { geral, visiveis: [...linhas.values()].reduce((a, b) => a + b, 0) };
        })()
        """;

    internal int? Total { get; private set; }
    int? ultimoGlobal;
    internal bool RecebeAvisosDaPagina { get; private set; }
    long? ultimaOcorrencia;
    long inicio;

    internal void Reiniciar(long agora)
    {
        inicio = agora;
        Total = ultimoGlobal = null;
        RecebeAvisosDaPagina = false;
        ultimaOcorrencia = null;
    }

    // A primeira lista dá início à sincronização. Sua presença não garante que
    // todas as conversas estejam no DOM (filtro, rolagem ou página em segundo plano).
    internal void PaginaPronta(long agora)
    {
        if (RecebeAvisosDaPagina) return;
        RecebeAvisosDaPagina = true;
        inicio = agora;
    }

    // Tanto uma entrega quanto uma mensagem intencionalmente silenciada
    // dispensam o aviso de reserva quando a contagem muda logo em seguida.
    internal void RegistrarOcorrencia(long agora) => ultimaOcorrencia = agora;

    // Rolar ou filtrar muda os marcadores visíveis, mas não significa que chegou mensagem.
    internal bool Atualizar(string titulo, long agora, int? geral = null, int visiveis = 0)
    {
        var anterior = ultimoGlobal;
        var doTitulo = LerTotal(titulo);
        ultimoGlobal = doTitulo is > 0 ? doTitulo : geral ?? doTitulo;
        // O botão pode contar conversas em vez de mensagens. Uma conversa pode ter várias não lidas.
        Total = visiveis > ultimoGlobal.GetValueOrDefault() ? visiveis : ultimoGlobal;
        return agora - inicio >= 15000 && ultimoGlobal > anterior &&
            (ultimaOcorrencia is not { } ultima || agora - ultima > 8000);
    }
}
