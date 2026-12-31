using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Pmvni.Revisao;

/// <summary>Ciclo de aprendizado do analista (2026-12-21): o que o analista fez com cada item que a IA gerou num relatório. Tudo calculado
/// do projeto e do histórico; nada aqui muda o relatório nem grava em disco.</summary>
public static partial class VereditoDoAnalista
{
    /// <summary>As descrições dos lotes do histórico que a IA escreveu a pedido do analista («Ajustar com a IA» no item e «Rever com a IA»
    /// nas tabelas). O lote da reauditoria é <see cref="ResultadoDaIa.DescricaoDoLote"/> e não conta como edição do analista.</summary>
    public const string LoteAjustadoPelaIa = "Ajustado pela IA", LoteRevistoPelaIa = "Revisto pela IA";

    /// <summary>O lote com que o assistente do CAD inclui um apontamento como item novo.</summary>
    public const string LoteDoCad = "Apontamento do CAD incluído como item novo";

    const int MaximoDoTitulo = 160, MaximoDoTexto = 2000;

    // O kit renomeia o id repetido entre grupos para <id>-GNN e, se ainda repetir, <id>-GNN-n (montar-dados.mjs).
    [GeneratedRegex(@"-G([0-9]{2})(?:-[0-9]+)?\z", RegexOptions.CultureInvariant)]
    private static partial Regex SufixoDeGrupo();

    // Item que o grupo entregou sem id recebe do kit um id pela posição (G07-1): não identifica o mesmo item em outro relatório.
    [GeneratedRegex(@"\AG([0-9]{2})-[0-9]+\z", RegexOptions.CultureInvariant)]
    private static partial Regex IdPosicional();

    [GeneratedRegex(@"\A(?:processo|protocolo|proc\.?)\s+(?:n[º°o.]+\s*)?", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex RotuloDoProcesso();

    [GeneratedRegex(@"\A(?:OF|GT)-[A-Z0-9]+(?:-[A-Z0-9]+)*\z", RegexOptions.CultureInvariant)]
    private static partial Regex FormatoDoId();

    // Compatibilidade com o tema de gabarito das análises anteriores ao catálogo atual.
    internal static bool TemaConhecido(string? id) => id == "OF-GABARITO" || TemasDaAnalise.GrupoDoId(id) is not null;

    /// <summary>O id estável do catálogo do kit, sem o sufixo de grupo (<c>OF-AFAST-G07</c> → <c>OF-AFAST</c>): só os de ocorrência
    /// frequente (<c>OF-</c>) e de gatilho (<c>GT-</c>). Null para item sem id, com id posicional (<c>G07-1</c>) ou com id livre, que não
    /// identificam o mesmo item em outra análise e por isso não somam entre relatórios.</summary>
    public static string? IdNormalizado(string? idDaIa)
    {
        var id = idDaIa?.Trim();
        if (string.IsNullOrEmpty(id) || IdPosicional().IsMatch(id)) return null;
        var semSufixo = SufixoDeGrupo().Replace(id, "");
        return FormatoDoId().IsMatch(semSufixo) ? semSufixo : null;
    }

    /// <summary>O grupo que o próprio id informa (sufixo <c>-GNN</c> ou id posicional <c>GNN-n</c>); null nos demais.</summary>
    public static int? GrupoDoId(string? idDaIa)
    {
        var id = idDaIa?.Trim();
        if (string.IsNullOrEmpty(id)) return null;
        var m = IdPosicional().Match(id);
        if (!m.Success) m = SufixoDeGrupo().Match(id);
        return m.Success ? int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) : null;
    }

    /// <summary>A chave do relatório: sha256 do <c>original/recebido.json</c>. Não muda com as edições; reemitir substitui o veredito.</summary>
    public static string ChaveDoRelatorio(byte[] recebido)
    {
        ArgumentNullException.ThrowIfNull(recebido);
        return Convert.ToHexStringLower(SHA256.HashData(recebido));
    }

    /// <summary>O resumo (hash) do número do processo da capa (<c>N/AAAA</c>), para casar análises do mesmo processo sem guardar o número;
    /// null se a capa não traz o número no formato.</summary>
    public static string? ChaveDoProcesso(byte[] dadosJson)
    {
        ArgumentNullException.ThrowIfNull(dadosJson);
        try
        {
            if (JsonFiel.Ler(dadosJson)["capa"]?["processo"] is not JsonValue v || !v.TryGetValue<string>(out var texto)) return null;
            var valor = RotuloDoProcesso().Replace(texto.Trim(), "");
            if (ProtocoloProcesso.Ler(valor) is not { } protocolo) return null;
            // A barra pode fazer parte de um protocolo especial. Uma segunda indicação de ano é ambígua.
            if (protocolo.Numero is null && (!Regex.IsMatch(protocolo.Identificador, @"\A[\p{L}0-9][\p{L}0-9._/-]*\z") ||
                !protocolo.Identificador.Any(char.IsLetter) || Regex.IsMatch(protocolo.Identificador, @"/(?:19|20)[0-9]{2}\b"))) return null;
            var numero = protocolo.ToString();
            return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes("pmvni.processo:" + numero)));
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException) { return null; }
    }

    /// <summary>As exigências do rascunho do despacho que vieram de itens do relatório: as marcadas que continuam ligadas ao item e as que a
    /// IA reescreveu (resumo ou instrução), menos as que o analista excluiu da folha.</summary>
    public static ExigenciasDoDespacho DoRascunho(RascunhoDespacho r)
    {
        ArgumentNullException.ThrowIfNull(r);
        var itens = new HashSet<string>(StringComparer.Ordinal);
        foreach (var p in r.Pendencias)
            if (p.Incluida && !p.ItemId.StartsWith("manual-", StringComparison.Ordinal)) itens.Add(p.ItemId);
        foreach (var id in r.ItensSubstituidos)
            if (!r.ExigenciasExcluidas.Contains(id)) itens.Add(id);
        return new ExigenciasDoDespacho(r.Tipo.ToString(), itens);
    }

    /// <summary>O veredito do pacote como está (projeto e histórico), na data <paramref name="agora"/>. Com <paramref name="despacho"/>, é o
    /// veredito da emissão: marca os itens que viraram exigência.</summary>
    public static VereditoDoRelatorio Calcular(ConteudoPacote c, DateTimeOffset agora, ContextoDaAnalise? contexto = null,
        ExigenciasDoDespacho? despacho = null, string? editor = null)
    {
        ArgumentNullException.ThrowIfNull(c);
        return Calcular(c.Projeto, c.Historico, ChaveDoRelatorio(c.Recebido), ChaveDoProcesso(c.Recebido), agora, contexto, despacho, editor,
            DadosSensiveis.TermosDoProcesso(c.Recebido));
    }

    /// <param name="termosDoProcesso">Os dados do próprio processo (<see cref="DadosSensiveis.TermosDoProcesso"/>): o título ou a redação
    /// que trouxer um deles, ou outro dado pessoal reconhecível, não é guardado (o item continua contado).</param>
    public static VereditoDoRelatorio Calcular(Projeto p, IReadOnlyList<RegistroHistorico> historico, string relatorio, string? processo,
        DateTimeOffset agora, ContextoDaAnalise? contexto = null, ExigenciasDoDespacho? despacho = null, string? editor = null,
        IReadOnlyList<string>? termosDoProcesso = null)
    {
        ArgumentNullException.ThrowIfNull(p);
        var termos = DadosSensiveis.IncluirCapaAtual(p, termosDoProcesso);
        string Limpo(string texto, int maximo) => DadosSensiveis.Tem(texto, termos) ? "" : Cortar(texto, maximo);
        ArgumentNullException.ThrowIfNull(historico);
        ArgumentException.ThrowIfNullOrEmpty(relatorio);
        contexto ??= ContextoDaAnalise.Vazio;
        var (autores, doCad) = Autores(historico);
        var daReauditoria = ResultadoDaIa.ValoresDaIa(historico);
        var ordenados = p.Itens.OrderBy(i => i.Ordem).ToList();

        (int? Grupo, int? Secao) Local(ItemRevisao it)
        {
            var id = IdDaIa(it);
            if (id is not null && contexto.Locais.TryGetValue(id, out var local) && local.Grupo is not null) return local;
            return (GrupoDoId(id), null);
        }

        var itens = new List<ItemDoVeredito>();
        var acrescentados = new List<ItemAcrescentado>();
        for (var n = 0; n < ordenados.Count; n++)
        {
            var it = ordenados[n];
            if (it.Criado)
            {
                if (!it.Incluido) continue;   // criado e retirado: não ficou no relatório
                var titulo = Efetivo(p, it, "titulo");
                if (titulo.Length == 0 || titulo == ItemNovo.Textos["titulo"]) continue;   // ainda por preencher
                var providencia = Efetivo(p, it, "providencia");
                if (providencia == ItemNovo.Textos["providencia"]) providencia = "";
                var (grupo, secao) = LocalPelosVizinhos(ordenados, n, Local);
                // Título com dado do processo: o item continua contado como acrescentado, mas sem os textos.
                var tituloLimpo = Limpo(titulo, MaximoDoTitulo);
                acrescentados.Add(new ItemAcrescentado(tituloLimpo, tituloLimpo.Length == 0 ? "" : Limpo(providencia, MaximoDoTexto), Situacao(it), grupo, secao,
                    doCad.Contains(it.Id) ? ItemAcrescentado.DoCad : ItemAcrescentado.DoAnalista));
                continue;
            }

            var alterados = new List<string>();
            var providenciaDe = ItemDoVeredito.Original;
            foreach (var campo in Campos.Editaveis)
            {
                if (!it.Campos.TryGetValue(campo, out var c)) continue;
                if (!TextosRevisados.CampoVisivel(p, it.Id, campo))
                {
                    // Campo que o analista tirou do relatório: é edição dele, à mão.
                    alterados.Add(campo);
                    if (campo == "providencia") providenciaDe = ItemDoVeredito.AMao;
                    continue;
                }
                if (c.Revisado is null) continue;
                var original = c.Original is JsonValue v && v.TryGetValue<string>(out var s) ? DadosEfetivos.Imprimir(p, s) : "";
                if (!c.Ausente && TextoEditado.Normalizar(original) == TextoEditado.Normalizar(DadosEfetivos.Imprimir(p, c.Revisado))) continue;
                if (daReauditoria.TryGetValue((it.Id, campo), out var daIa) && daIa == c.Revisado)
                {
                    // O que a reauditoria gravou e o analista não mexeu depois não é edição do analista.
                    if (campo == "providencia") providenciaDe = ItemDoVeredito.DaReauditoria;
                    continue;
                }
                alterados.Add(campo);
                if (campo == "providencia")
                    providenciaDe = autores.TryGetValue((it.Id, campo), out var autor) && autor == ItemDoVeredito.ComIa ? ItemDoVeredito.ComIa : ItemDoVeredito.AMao;
            }
            var situacaoOriginal = it.Situacao.Original is JsonValue so && so.TryGetValue<string>(out var codigo) ? codigo : "";
            var situacaoFinal = it.Situacao.Revisada ?? situacaoOriginal;
            var reclassificado = situacaoFinal != situacaoOriginal &&
                !(daReauditoria.TryGetValue((it.Id, "situacao"), out var sitDaIa) && sitDaIa == situacaoFinal);
            var visivel = TextosRevisados.CampoVisivel(p, it.Id, "providencia");
            var (g, sec) = Local(it);
            var idOriginal = IdDaIa(it);
            var tema = IdNormalizado(idOriginal);
            if (!TemaConhecido(tema)) tema = null;
            if (idOriginal is not null && (idOriginal.Length > 80 || DadosSensiveis.Tem(idOriginal, termos) ||
                tema is null && !(idOriginal.Length <= 8 && IdPosicional().IsMatch(idOriginal)))) idOriginal = null;
            itens.Add(new ItemDoVeredito
            {
                Item = it.Id,
                Id = tema,
                IdOriginal = idOriginal,
                Titulo = Limpo(OriginalImpresso(p, it, "titulo"), MaximoDoTitulo),
                Grupo = g,
                Secao = sec,
                SituacaoOriginal = situacaoOriginal,
                SituacaoFinal = situacaoFinal,
                Destino = !it.Incluido ? ItemDoVeredito.Removido : alterados.Count > 0 || reclassificado ? ItemDoVeredito.Editado : ItemDoVeredito.Mantido,
                CamposAlterados = alterados,
                Reclassificado = reclassificado,
                Providencia = providenciaDe,
                TextoDaProvidencia = it.Incluido && visivel && providenciaDe == ItemDoVeredito.AMao
                    && Limpo(Efetivo(p, it, "providencia"), MaximoDoTexto) is { Length: > 0 } texto ? texto : null,
                NoDespacho = it.Incluido && despacho?.Itens.Contains(it.Id) == true,
            });
        }
        return new VereditoDoRelatorio
        {
            Relatorio = relatorio, Processo = processo, Em = agora,
            Origem = despacho is null ? VereditoDoRelatorio.DoRelatorio : VereditoDoRelatorio.DoDespacho,
            Despacho = despacho is null ? null : new DespachoDoVeredito(despacho.Tipo, agora),
            Provedor = contexto.Provedor, Plugin = contexto.Plugin, VersaoDoPlugin = contexto.VersaoDoPlugin, InicioDaAnalise = contexto.Inicio,
            Editor = editor, Itens = itens, Acrescentados = acrescentados,
        };
    }

    /// <summary>O id da IA como veio no <c>dados.json</c> (campo <c>id</c> do item); null se não veio.</summary>
    public static string? IdDaIa(ItemRevisao it)
    {
        ArgumentNullException.ThrowIfNull(it);
        var texto = it.Outros["id"] is JsonValue v ? v.TryGetValue<string>(out var s) ? s : v.ToString() : null;
        return string.IsNullOrWhiteSpace(texto) ? null : texto.Trim();
    }

    [GeneratedRegex(@"\s+", RegexOptions.CultureInvariant)]
    private static partial Regex Espacos();

    /// <summary>Uma linha só, com os espaços repetidos reduzidos a um, cortada em <paramref name="maximo"/> caracteres sem partir palavra
    /// (quando há espaço para isso).</summary>
    public static string Cortar(string texto, int maximo)
    {
        ArgumentNullException.ThrowIfNull(texto);
        texto = Espacos().Replace(texto, " ").Trim();
        if (texto.Length <= maximo) return texto;
        var corte = texto.LastIndexOf(' ', maximo);   // o espaço na posição "maximo" também serve: a palavra anterior cabe inteira
        if (corte < maximo / 2) corte = maximo;
        if (corte > 0 && char.IsHighSurrogate(texto[corte - 1])) corte--;
        return texto[..corte].TrimEnd();
    }

    static string Situacao(ItemRevisao it) =>
        it.Situacao.Revisada ?? (it.Situacao.Original is JsonValue v && v.TryGetValue<string>(out var s) ? s : "");

    static string Efetivo(Projeto p, ItemRevisao it, string campo) =>
        TextosRevisados.CampoVisivel(p, it.Id, campo) ? TextoEditado.Normalizar(DadosEfetivos.TextoEfetivo(p, it, campo) ?? "") : "";

    static string OriginalImpresso(Projeto p, ItemRevisao it, string campo) =>
        it.Campos.TryGetValue(campo, out var c) && c.Original is JsonValue v && v.TryGetValue<string>(out var s) ? DadosEfetivos.Imprimir(p, s) : "";

    /// <summary>O item criado não tem grupo no modelo. «Novo item» o põe logo depois do item selecionado (<see cref="CriarItem.DepoisDe"/>):
    /// criado no meio do relatório, herda o grupo e a seção do item da IA que vem antes dele, que é onde o analista o quis. No fim da lista
    /// fica sem grupo: é para onde vai o item criado sem nada selecionado (e o do assistente do CAD), e o último item não diz o assunto.</summary>
    static (int? Grupo, int? Secao) LocalPelosVizinhos(List<ItemRevisao> ordenados, int n, Func<ItemRevisao, (int? Grupo, int? Secao)> local)
    {
        ItemRevisao? antes = null, depois = null;
        for (var i = n - 1; i >= 0 && antes is null; i--) if (!ordenados[i].Criado) antes = ordenados[i];
        for (var i = n + 1; i < ordenados.Count && depois is null; i++) if (!ordenados[i].Criado) depois = ordenados[i];
        if (antes is null || depois is null) return (null, null);
        var a = local(antes);
        return a.Grupo is null ? (null, null) : a;
    }

    /// <summary>Quem escreveu por último cada campo, pelos registros que continuam valendo (o desfeito sai, o refeito volta): à mão
    /// (<see cref="ItemDoVeredito.AMao"/>) ou com a IA a pedido do analista (<see cref="ItemDoVeredito.ComIa"/>); e os itens que o
    /// assistente do CAD criou.</summary>
    static (Dictionary<(string Item, string Campo), string> Autores, HashSet<string> DoCad) Autores(IReadOnlyList<RegistroHistorico> historico)
    {
        var ativos = new SortedDictionary<int, RegistroHistorico>();
        var porN = new Dictionary<int, RegistroHistorico>();
        foreach (var r in historico) porN.TryAdd(r.N, r);
        foreach (var r in historico)
        {
            if (r.Tipo == "desfeito" && r.Ref is { } d) ativos.Remove(d);
            else if (r.Tipo == "refeito" && r.Ref is { } f) { if (porN.TryGetValue(f, out var o)) ativos[f] = o; }
            else ativos[r.N] = r;
        }
        var autores = new Dictionary<(string, string), string>();
        var doCad = new HashSet<string>(StringComparer.Ordinal);
        void Passo(string? tipo, string? item, string? campo, string autor)
        {
            if (item is null) return;
            if (tipo == nameof(DefinirCampo) && campo is not null) autores[(item, campo)] = autor;
            else if (tipo == nameof(DefinirSituacao)) autores[(item, "situacao")] = autor;
            else if (tipo == nameof(RestaurarCampo) && campo is not null) autores.Remove((item, campo));
            else if (tipo == nameof(RestaurarItemOriginal))
                foreach (var chave in autores.Keys.Where(k => k.Item1 == item).ToList()) autores.Remove(chave);
        }
        foreach (var r in ativos.Values)
        {
            if (r.Tipo == nameof(Lote) && r.Depois?["passos"] is JsonArray passos)
            {
                var descricao = r.Depois["descricao"]?.ToString();
                var autor = descricao is LoteAjustadoPelaIa or LoteRevistoPelaIa ? ItemDoVeredito.ComIa
                    : descricao == ResultadoDaIa.DescricaoDoLote ? ItemDoVeredito.DaReauditoria : ItemDoVeredito.AMao;
                foreach (var passo in passos.OfType<JsonObject>())
                {
                    var tipo = passo["tipo"]?.ToString();
                    if (tipo == nameof(CriarItem) && descricao == LoteDoCad && passo["item"]?.ToString() is { } criado) doCad.Add(criado);
                    Passo(tipo, passo["item"]?.ToString(), passo["campo"]?.ToString(), autor);
                }
            }
            else Passo(r.Tipo, r.Item, r.Campo, ItemDoVeredito.AMao);
        }
        return (autores, doCad);
    }
}
