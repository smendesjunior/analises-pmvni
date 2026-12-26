using System.Net;
using System.Text;

namespace Pmvni.Correio.Composicao;

internal enum TipoLista { Nenhum, Marcadores, Numeros }
internal enum AlinhamentoTexto { Esquerda, Centro, Direita, Justificado }

internal readonly record struct Trecho(string Texto, bool Negrito = false, bool Italico = false,
    bool Sublinhado = false, bool Tachado = false, string? Link = null, string? Cid = null,
    TipoLista Lista = TipoLista.Nenhum, AlinhamentoTexto Alinhamento = AlinhamentoTexto.Esquerda,
    int Tamanho = 0, string? Cor = null, string? Familia = null, string? Realce = null, int Recuo = 0,
    bool Sobrescrito = false, bool Subscrito = false);

/// <summary>
/// Traduz os intervalos de formatação do RichEdit para as duas alternativas MIME.
/// Nem o RTF do editor nem os códigos dos campos HYPERLINK saem na mensagem.
/// </summary>
internal sealed class DocumentoRico
{
    readonly StringBuilder html = new(), texto = new(), linha = new(), linhaSimples = new();
    TipoLista lista;
    Trecho paragrafo;
    int numero, colunas;
    bool tabela, emCelula, inicioLinha = true, ignorarQuebra, depoisDeTabela;

    internal void Adicionar(Trecho trecho)
    {
        if (trecho.Cid != null)
        {
            Iniciar(trecho);
            linha.Append("<img src=\"cid:").Append(WebUtility.HtmlEncode(trecho.Cid))
                .Append("\" alt=\"").Append(WebUtility.HtmlEncode(trecho.Texto)).Append("\" style=\"max-width:100%;height:auto\">");
            linhaSimples.Append('[').Append(trecho.Texto).Append(']');
            return;
        }
        int inicio = 0;
        for (int i = 0; i < trecho.Texto.Length; i++)
        {
            char c = trecho.Texto[i];
            if (c is not ('\r' or '\n' or '\v' or '\uFFF9' or '\uFFFB' or '\u0007')) continue;
            if (i > inicio) Escrever(trecho, trecho.Texto[inicio..i]);
            inicio = i + 1;
            if (c == '\uFFF9')
            {
                if (!inicioLinha) FecharLinha(true);
                TrocarLista(TipoLista.Nenhum);
                if (!tabela) html.Append("<table border=\"1\" cellpadding=\"5\" cellspacing=\"0\">");
                html.Append("<tr>");
                tabela = true;
                emCelula = true;
                depoisDeTabela = false;
                ignorarQuebra = true;
                colunas = 0;
            }
            else if (c == '\u0007' && emCelula)
                FecharCelula();
            else if (c == '\uFFFB' && emCelula)
            {
                if (!inicioLinha) FecharCelula();
                html.Append("</tr>");
                texto.Append('\n');
                emCelula = false;
                ignorarQuebra = true;
                depoisDeTabela = true;
            }
            else if (ignorarQuebra && c is '\r' or '\n')
                ignorarQuebra = false;
            else if (c is '\r' or '\n' or '\v')
            {
                if (c == '\n' && i > 0 && trecho.Texto[i - 1] == '\r') continue;
                if (emCelula || c == '\v')
                {
                    linha.Append("<br>");
                    linhaSimples.Append('\n');
                    inicioLinha = false;
                }
                else if (depoisDeTabela) FecharTabela();
                else { Iniciar(trecho); FecharLinha(true); }
            }
        }
        if (inicio < trecho.Texto.Length) Escrever(trecho, trecho.Texto[inicio..]);
    }

    void Iniciar(Trecho trecho)
    {
        if (depoisDeTabela) FecharTabela();
        ignorarQuebra = false;
        if (!inicioLinha) return;
        inicioLinha = false;
        paragrafo = trecho;
    }

    void Escrever(Trecho t, string valor)
    {
        Iniciar(t);
        string? url = LinkPermitido(t.Link);
        var corpo = WebUtility.HtmlEncode(valor);
        if (t.Negrito) corpo = "<strong>" + corpo + "</strong>";
        if (t.Italico) corpo = "<em>" + corpo + "</em>";
        if (t.Sublinhado) corpo = "<u>" + corpo + "</u>";
        if (t.Tachado) corpo = "<s>" + corpo + "</s>";
        if (t.Sobrescrito) corpo = "<sup>" + corpo + "</sup>";
        else if (t.Subscrito) corpo = "<sub>" + corpo + "</sub>";
        var estilo = "";
        if (HtmlSeguro.Familia(t.Familia) is { } familia) estilo += $"font-family:{familia};";
        if (t.Tamanho is >= 8 and <= 49) estilo += $"font-size:{t.Tamanho}pt;";
        if (t.Cor is { Length: 7 } cor && cor[0] == '#' && cor.Skip(1).All(Uri.IsHexDigit)) estilo += $"color:{cor};";
        if (t.Realce is { Length: 7 } realce && realce[0] == '#' && realce.Skip(1).All(Uri.IsHexDigit)) estilo += $"background-color:{realce};";
        if (estilo.Length != 0) corpo = $"<span style=\"{estilo}\">{corpo}</span>";
        if (url != null)
        {
            corpo = $"<a href=\"{WebUtility.HtmlEncode(url)}\">{corpo}</a>";
            if (url != valor) valor += $" ({url})";
        }
        linha.Append(corpo);
        linhaSimples.Append(valor);
    }

    internal static string? LinkPermitido(string? valor)
    {
        if (valor is not { Length: > 0 and <= 4096 } || valor.Any(char.IsControl)) return null;
        var alvo = valor.Trim().Trim('"');
        if (!Uri.TryCreate(alvo, UriKind.Absolute, out var uri)) return null;
        if (uri.Scheme == "mailto" && !alvo.Contains('?') && Enderecamento.TentarLer(alvo["mailto:".Length..], out _)) return alvo;
        if (uri.Scheme is not ("https" or "http") || !uri.IsDefaultPort || uri.UserInfo.Length != 0 || string.IsNullOrEmpty(uri.Host)) return null;
        return uri.AbsoluteUri;
    }

    void TrocarLista(TipoLista nova)
    {
        if (nova == lista) return;
        if (lista != TipoLista.Nenhum) html.Append(lista == TipoLista.Numeros ? "</ol>" : "</ul>");
        if (nova != TipoLista.Nenhum) html.Append(nova == TipoLista.Numeros ? "<ol>" : "<ul>");
        lista = nova;
        numero = 0;
    }

    void FecharLinha(bool quebra)
    {
        TrocarLista(paragrafo.Lista);
        string elemento = lista == TipoLista.Nenhum ? "div" : "li";
        string alinhamento = paragrafo.Alinhamento switch
        {
            AlinhamentoTexto.Centro => ";text-align:center",
            AlinhamentoTexto.Direita => ";text-align:right",
            AlinhamentoTexto.Justificado => ";text-align:justify",
            _ => ""
        };
        if (paragrafo.Recuo is > 0 and <= 144) alinhamento += $";margin-left:{paragrafo.Recuo}pt";
        html.Append('<').Append(elemento).Append(" style=\"white-space:pre-wrap").Append(alinhamento)
            .Append("\">").Append(linha.Length == 0 ? "<br>" : linha.ToString()).Append("</").Append(elemento).Append('>');
        if (lista == TipoLista.Numeros) texto.Append(++numero).Append(". ");
        if (lista == TipoLista.Marcadores) texto.Append("• ");
        texto.Append(linhaSimples);
        if (quebra) texto.Append('\n');
        ReiniciarLinha();
    }

    void FecharCelula()
    {
        html.Append("<td>").Append(linha).Append("</td>");
        if (colunas++ > 0) texto.Append('\t');
        texto.Append(linhaSimples);
        ReiniciarLinha();
    }

    void ReiniciarLinha()
    {
        linha.Clear();
        linhaSimples.Clear();
        inicioLinha = true;
    }

    void FecharTabela()
    {
        if (tabela) html.Append("</table>");
        tabela = depoisDeTabela = false;
    }

    internal ConteudoEditado Concluir()
    {
        if (emCelula)
        {
            if (!inicioLinha) FecharCelula();
            html.Append("</tr>");
        }
        FecharTabela();
        if (!inicioLinha) FecharLinha(false);
        TrocarLista(TipoLista.Nenhum);
        return new(texto.ToString(), html.ToString());
    }
}
