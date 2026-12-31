using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Pmvni.Revisao;

/// <summary>Tipos de obra da aprovação (caixas, nesta ordem).</summary>
public enum Intervencao { ObraNova, AlteracaoDeObra, AmpliacaoDeObra }

/// <summary>Uma exigência do despacho de correção, derivada de um item do relatório (situação ≠ ATENDE). Só o <see cref="RascunhoDespacho"/> a muda.</summary>
public sealed class PendenciaDespacho
{
    public string ItemId { get; internal set; } = "";
    public int Numero { get; internal set; }
    public string Situacao { get; internal set; } = "";
    public string Titulo { get; internal set; } = "";
    public string Grupo { get; internal set; } = "";
    public string Texto { get; internal set; } = "";
    public string Fundamento { get; internal set; } = "";
    public bool Incluida { get; internal set; } = true;
    public string TextoOriginal { get; internal set; } = "";
    public string FundamentoOriginal { get; internal set; } = "";
    public string GrupoOriginal { get; internal set; } = "";

    /// <summary>O texto ou o fundamento difere do que veio do relatório.</summary>
    public bool Editada => Texto != TextoOriginal || Fundamento != FundamentoOriginal;

    internal string Rotulo => "ITEM " + Numero.ToString("D2", CultureInfo.InvariantCulture);
}

/// <summary>Falta preencher algo (ver <see cref="RascunhoDespacho.Faltando"/>): o despacho não é congelado.</summary>
public sealed class DespachoIncompletoException(IReadOnlyList<string> faltando) : Exception("Falta preencher: " + string.Join("; ", faltando))
{
    public IReadOnlyList<string> Faltando { get; } = faltando;
}

/// <summary>Exigência pronta para o DOCX: o texto e, num segundo run, o fundamento (<c>" (fundamento)."</c>).</summary>
public sealed record ExigenciaFinal(string Texto, string Fundamento)
{
    /// <summary>O texto formatado no editor (sem o ponto final, que vai depois do fundamento); null = texto puro.</summary>
    public TextoRico? Rico { get; init; }
}

public sealed record GrupoFinal(string Titulo, IReadOnlyList<ExigenciaFinal> Exigencias);

/// <summary>O despacho congelado: o que vai para o DOCX. <see cref="Corpo"/>: aprovação = os 4 parágrafos fixos resolvidos; correção = o fechamento.</summary>
public sealed record DespachoFinal(TipoDespacho Tipo, string Protocolo, string Requerente, string Assunto, string DataPorExtenso,
    IReadOnlyList<GrupoFinal> Grupos, IReadOnlyList<string> Corpo, string? Destinatario = null)
{
    public DateOnly DataEmissao => Etapas.LerDataEmissao(DataPorExtenso)
        ?? throw new InvalidOperationException(ConteudoDespacho.DataInvalida);
    public bool ExigenciasComBolinhas { get; init; }
    public IReadOnlyDictionary<string, string>? ValoresFormulario { get; init; }

    /// <summary>Os parágrafos do <see cref="Corpo"/> formatados no editor (mesma ordem; null = texto puro). Um item pode virar vários
    /// parágrafos no DOCX (as quebras e listas do editor).</summary>
    public IReadOnlyList<TextoRico?>? CorpoRico { get; init; }

    /// <summary>Os campos do formulário (retirada, devolução, uso geral) formatados no editor, pelo nome do campo.</summary>
    public IReadOnlyDictionary<string, TextoRico>? FormularioRico { get; init; }

    /// <summary>O grupo do cabeçalho (título "INFORMAÇÕES GERAIS", protocolo, requerente e assunto) ficou fora do despacho (2026-12-06,
    /// sistema de grupos): os parágrafos dele saem do DOCX.</summary>
    public bool CabecalhoOculto { get; init; }
    public IReadOnlySet<string> CamposCabecalhoOcultos { get; init; } = new HashSet<string>();

    /// <summary>O destinatário ("AO PROFISSIONAL RESPONSÁVEL:") ficou fora do despacho (2026-12-06): o parágrafo dele sai do DOCX.</summary>
    public bool DestinatarioOculto { get; init; }

    /// <summary>Correção e aprovação: os campos de uma linha formatados no editor (<c>cabecalho:protocolo|requerente|assunto|destinatario</c>
    /// e <c>grupo:&lt;título&gt;</c>), cada um num parágrafo só (<see cref="TextoRico.EmUmaLinha"/>).</summary>
    public IReadOnlyDictionary<string, TextoRico>? CamposRicos { get; init; }

    /// <summary>Os parágrafos fixos do modelo com o texto trocado na janela do grupo, pelo índice do parágrafo no modelo (o título
    /// "INFORMAÇÕES GERAIS", o título e os textos fixos da retirada, da devolução e do uso geral).</summary>
    public IReadOnlyDictionary<int, TextoRico>? TextosDoModelo { get; init; }

    /// <summary>Retirada, devolução e uso geral: os índices dos parágrafos do modelo (com o fecho, <see cref="FormularioDespacho.Paragrafos"/>)
    /// que ficaram fora do despacho; null = nenhum.</summary>
    public IReadOnlySet<int>? ParagrafosOcultos { get; init; }

    /// <summary>Os tamanhos de letra escolhidos no editor (a validação aceita o <c>w:sz</c> deles).</summary>
    public IEnumerable<double> TamanhosDoEditor => TextosFormatados.SelectMany(r => r.Tamanhos).Distinct();
    public IEnumerable<string> FontesDoEditor => TextosFormatados.SelectMany(r => r.Paragrafos).SelectMany(p => p.TodosOsTrechos)
        .Select(t => t.Fonte).OfType<string>().Distinct();

    IEnumerable<TextoRico> TextosFormatados => Grupos.SelectMany(g => g.Exigencias).Select(e => e.Rico).Concat(CorpoRico ?? []).Concat(FormularioRico?.Values ?? [])
            .Concat(CamposRicos?.Values ?? []).Concat(TextosDoModelo?.Values ?? [])
            .OfType<TextoRico>();
}

public enum EstiloPrevia { Titulo, Rotulo, Destinatario, Grupo, Corpo, Data, Assinatura, Vazio }

/// <summary>Um parágrafo da prévia de texto. <see cref="Faltando"/> preenchido = campo a preencher (o texto leva "[preencher: …]", só na tela).</summary>
/// <see cref="Chave"/>: o campo editável por trás do parágrafo (<c>cabecalho:protocolo|requerente|assunto</c> ou <c>exigencia:&lt;id&gt;</c>), para editar
/// direto na prévia; <see cref="Valor"/> é o texto do campo (sem rótulo nem fundamento).
/// <see cref="Trechos"/>: o parágrafo em trechos, como no DOCX (negrito do valor, número da exigência); um trecho com <see cref="TrechoPrevia.Chave"/>
/// é editável clicando nele na folha. <see cref="Modelo"/>: o índice do parágrafo do modelo cuja formatação vale (−1 = o padrão).
public sealed record ParagrafoPrevia(string Texto, EstiloPrevia Estilo, string? Faltando, string? Chave = null, string? Valor = null,
    IReadOnlyList<TrechoPrevia>? Trechos = null, int Modelo = -1)
{
    /// <summary>O grupo do parágrafo (2026-12-06, sistema de grupos dos despachos; ver <see cref="GruposDespacho"/>): clicar nele na folha abre
    /// a janela do grupo. null = parágrafo fora dos grupos (data, destinatário, assinatura, textos do modelo).</summary>
    public string? Grupo { get; init; }

    /// <summary>O parágrafo é de um grupo que está fora do despacho: só a prévia o mostra (apagado), para o grupo poder voltar; o DOCX não o traz.</summary>
    public bool Oculto { get; init; }

    /// <summary>Os trechos do parágrafo; sem trechos definidos, o texto todo num trecho só (editável pela <see cref="Chave"/>, se houver).</summary>
    public IReadOnlyList<TrechoPrevia> TrechosOuTexto => Trechos ?? [new TrechoPrevia(Texto, false, Chave, Faltando, Valor)];
}

/// <summary>Um trecho de um parágrafo da prévia. <see cref="Chave"/> preenchida = editável na folha (ver <see cref="ConteudoDespacho.AplicarEdicao"/>);
/// <see cref="Valor"/> é o texto que o editor recebe (sem o "[preencher: …]" nem a pontuação do fundamento); <see cref="Faltando"/> = a preencher.</summary>
public sealed record TrechoPrevia(string Texto, bool Negrito = false, string? Chave = null, string? Faltando = null, string? Valor = null)
{
    /// <summary>O texto formatado no editor (o que a folha mostra no lugar de <see cref="Texto"/>); null = texto puro.</summary>
    public TextoRico? Rico { get; init; }

    /// <summary>O texto do modelo, num parágrafo fixo cujo texto se edita (<see cref="ConteudoDespacho.ChaveTexto"/>): a janela o mostra
    /// como original e o "Restaurar" volta a ele.</summary>
    public string? Original { get; init; }
}

/// <summary>O despacho em edição. Todo texto do usuário passa por <see cref="TextoEditado.Normalizar"/> (texto puro, uma linha).</summary>
public sealed class RascunhoDespacho
{
    readonly List<PendenciaDespacho> _pendencias;
    readonly HashSet<Intervencao> _intervencoes = new();
    readonly string _protocoloOriginal, _requerenteOriginal, _assuntoOriginal;

    internal RascunhoDespacho(TipoDespacho tipo, string protocolo, string requerente, string assunto, DateOnly data, List<PendenciaDespacho> pendencias)
    {
        Tipo = tipo;
        Protocolo = _protocoloOriginal = protocolo;
        Requerente = _requerenteOriginal = requerente;
        Assunto = _assuntoOriginal = assunto;
        Data = data;
        _pendencias = pendencias;
    }

    public TipoDespacho Tipo { get; }
    public string Protocolo { get; private set; }
    public string Requerente { get; private set; }
    public string Assunto { get; private set; }
    public string? Destinatario { get; private set; }
    public DateOnly Data { get; }
    public bool ExigenciasComBolinhas { get; set; }
    public IReadOnlyList<PendenciaDespacho> Pendencias => _pendencias;
    public IReadOnlySet<Intervencao> Intervencoes => _intervencoes;
    readonly Dictionary<string, string> textosDoCorpo = new(StringComparer.Ordinal);
    public IReadOnlyDictionary<string, string> TextosDoCorpo => textosDoCorpo;
    public void EditarTrechoDoCorpo(string chave, string texto) => textosDoCorpo[chave] = Puro(chave, texto);

    /// <summary>O texto puro como o campo guarda: o texto do uso geral e o texto de um parágrafo do modelo (<c>texto:&lt;n&gt;</c>) mantêm as
    /// linhas; os outros viram uma linha só.</summary>
    internal static string Puro(string chave, string texto) =>
        chave == "formulario:Texto" || ConteudoDespacho.IndiceDoTexto(chave) is not null ? texto.ReplaceLineEndings("\n").Trim() : TextoEditado.Normalizar(texto);

    /// <summary>O texto de um parágrafo fixo do modelo (o título "INFORMAÇÕES GERAIS", o título da devolução…) trocado na janela do grupo
    /// (2026-12-06); null = o do modelo.</summary>
    public string? TextoDoModelo(int indice) => textosDoCorpo.GetValueOrDefault(ConteudoDespacho.ChaveTexto(indice));

    readonly Dictionary<string, TextoRico> ricos = new(StringComparer.Ordinal);

    /// <summary>Guarda a formatação do editor para o campo <paramref name="chave"/> (null ou sem formatação = tira).</summary>
    public void DefinirRico(string chave, TextoRico? rico)
    {
        ArgumentNullException.ThrowIfNull(chave);
        if (rico is null || !rico.TemFormatacao) ricos.Remove(chave);
        else ricos[chave] = rico;
    }

    /// <summary>Traz a formatação dos campos de outro rascunho (troca de relatório, de etapa ou rascunho guardado): cada uma só vale
    /// enquanto o texto do campo for o dela (<see cref="Rico"/>).</summary>
    public void CopiarFormatacao(RascunhoDespacho de)
    {
        ArgumentNullException.ThrowIfNull(de);
        ExigenciasComBolinhas = de.ExigenciasComBolinhas;
        foreach (var (k, v) in de.ricos) ricos[k] = v;
    }

    /// <summary>A formatação do campo, se ainda vale: o texto puro dela é o texto atual do campo (<paramref name="valorAtual"/>). Mudou
    /// o texto por outro caminho (cartão do passo 2, IA), a formatação deixa de valer e o campo volta a texto puro.</summary>
    public TextoRico? Rico(string chave, string valorAtual) =>
        ricos.TryGetValue(chave, out var r) && Puro(chave, r.TextoPlano) == valorAtual ? r : null;

    internal IReadOnlyList<TrechoPrevia> TrechosDoCorpo(ParagrafoFixo paragrafo)
    {
        var partes = Regex.Split(paragrafo.Texto, @"(\{intervencao\}|\{area\})");
        var trechos = new List<TrechoPrevia>();
        for (var i = 0; i < partes.Length; i++)
        {
            var original = partes[i];
            if (original.Length == 0) continue;
            if (original is TextosFixos.LacunaIntervencao or TextosFixos.LacunaArea)
            {
                if (GrupoVisivel(MarcaDoParagrafo(paragrafo.Id))) trechos.Add(new TrechoPrevia(original));
                continue;
            }
            var chave = $"corpo:{paragrafo.Id}:{i}";
            var valor = textosDoCorpo.GetValueOrDefault(chave, original.Trim());
            var texto = (char.IsWhiteSpace(original[0]) ? " " : "") + valor
                + (char.IsWhiteSpace(original[^1]) ? " " : "");
            var rico = Rico(chave, valor);
            if (partes.Length == 3 && textosDoCorpo.ContainsKey(chave))
            {
                // Na aprovação o trecho depois do campo pode passar de um ponto a uma frase e vice-versa.
                // O espaço de separação fica fora do campo editável e sai só uma vez no DOCX.
                texto = valor;
                if (valor.Length > 0 && i == 0 && !"([{".Contains(valor[^1])) texto += " ";
                if (valor.Length > 0 && i == 2 && !".,;:!?…)]}".Contains(valor[0])) texto = " " + texto;
                rico = rico?.Aparado(semPontoFinal: false);
            }
            trechos.Add(new TrechoPrevia(texto, Chave: chave, Valor: valor) { Rico = rico });
        }
        return trechos;
    }

    public string AreaTotal { get; private set; } = "";

    /// <summary>A data por extenso que vai no despacho: a da pasta da etapa ou a escrita na prévia (correções 2026-11-15).</summary>
    public string DataPorExtenso => _dataEditada ?? Etapas.DataPorExtenso(Data);
    string? _dataEditada;

    public bool ProtocoloEditado => Protocolo != _protocoloOriginal;
    public string ProtocoloOriginal => _protocoloOriginal;
    public bool RequerenteEditado => Requerente != _requerenteOriginal;
    public bool AssuntoEditado => Assunto != _assuntoOriginal;

    /// <summary>Os campos que diferem do que veio do relatório e do modelo: <c>cabecalho:protocolo|requerente|assunto</c> e
    /// <c>exigencia:&lt;id&gt;:texto|fundamento|grupo</c>.</summary>
    public IReadOnlySet<string> CamposEditados
    {
        get
        {
            var s = new SortedSet<string>(StringComparer.Ordinal);
            if (ProtocoloEditado) s.Add("cabecalho:protocolo");
            if (RequerenteEditado) s.Add("cabecalho:requerente");
            if (Destinatario is not null) s.Add("cabecalho:destinatario");
            if (AssuntoEditado) s.Add("cabecalho:assunto");
            s.UnionWith(textosDoCorpo.Keys);
            if (_dataEditada is not null) s.Add("cabecalho:data");
            foreach (var p in _pendencias)
            {
                if (p.Texto != p.TextoOriginal) s.Add("exigencia:" + p.ItemId + ":texto");
                if (p.Fundamento != p.FundamentoOriginal) s.Add("exigencia:" + p.ItemId + ":fundamento");
                if (p.Grupo != p.GrupoOriginal) s.Add("exigencia:" + p.ItemId + ":grupo");
            }
            // Os grupos postos fora do despacho (2026-12-06): entram no recibo como "<grupo>:oculto".
            if (!CabecalhoVisivel) s.Add(GruposDespacho.Cabecalho + ":oculto");
            foreach (var o in ocultos) s.Add(o + ":oculto");
            return s;
        }
    }

    public void DefinirCabecalho(string campo, string texto)
    {
        var t = TextoEditado.Normalizar(texto);
        switch (campo)
        {
            case "protocolo": Protocolo = t; break;
            case "requerente": Requerente = t; break;
            case "assunto": Assunto = t; break;
            case "destinatario": Destinatario = t; break;
            case "data": _dataEditada = t == Etapas.DataPorExtenso(Data) ? null : t; break;
            default: throw new ArgumentException("Campo de cabeçalho desconhecido: " + campo, nameof(campo));
        }
    }

    PendenciaDespacho Pendencia(string itemId) =>
        _pendencias.FirstOrDefault(p => p.ItemId == itemId) ?? throw new ArgumentException("Exigência desconhecida: " + itemId, nameof(itemId));

    public void DefinirTexto(string itemId, string texto) => Pendencia(itemId).Texto = TextoEditado.Normalizar(texto);

    public void DefinirFundamento(string itemId, string texto) => Pendencia(itemId).Fundamento = TextoEditado.Normalizar(texto);

    public void DefinirGrupo(string itemId, string texto) => Pendencia(itemId).Grupo = TextoEditado.Normalizar(texto);

    /// <summary>Troca o título de um grupo em todas as exigências dele (edição do título na prévia).</summary>
    public void RenomearGrupo(string antigo, string novo)
    {
        var t = TextoEditado.Normalizar(novo);
        foreach (var p in _pendencias.Where(p => p.Grupo == antigo)) p.Grupo = t;
    }

    public void Marcar(string itemId, bool incluida) => Pendencia(itemId).Incluida = incluida;

    // ---------- resumo da IA (2026-12-07: a IA reescreve o despacho do relatório de forma resumida) ----------

    /// <summary>O resumo da IA já foi aplicado a este rascunho: ao recuperar o rascunho (ou trocar a etapa) ele não é refeito.</summary>
    public bool ResumoIaAplicado { get; private set; }

    public void DefinirResumoIa(bool aplicado) => ResumoIaAplicado = aplicado;

    /// <summary>Os itens do relatório cujas exigências a IA trocou (<see cref="SubstituirExigencias"/>): ao remontar o rascunho a partir do
    /// relatório (recuperação, troca de etapa), eles não voltam por cima das exigências reescritas.</summary>
    readonly SortedSet<string> substituidos = new(StringComparer.Ordinal);

    public IReadOnlySet<string> ItensSubstituidos => substituidos;

    /// <summary>2026-12-21 (aprendizado do analista): dos <see cref="ItensSubstituidos"/>, os que o analista excluiu da folha
    /// (<see cref="ExcluirExigencia"/>): esses não viraram exigência; os demais foram reescritos pela IA e seguem no despacho.</summary>
    readonly SortedSet<string> excluidas = new(StringComparer.Ordinal);

    public IReadOnlySet<string> ExigenciasExcluidas => excluidas;

    /// <summary>Tira a exigência do rascunho (o item do relatório que a IA já resumiu, ao remontar). Id desconhecido: nada muda.</summary>
    public void Remover(string itemId)
    {
        ArgumentNullException.ThrowIfNull(itemId);
        _pendencias.RemoveAll(p => p.ItemId == itemId);
    }

    /// <summary>"Excluir exigência" na folha: a exigência sai do rascunho com a formatação dela. A que veio do relatório ou do modelo fica
    /// anotada como as trocadas pela IA, para não voltar quando o rascunho for remontado. Id desconhecido: nada muda.</summary>
    public void ExcluirExigencia(string itemId)
    {
        ArgumentNullException.ThrowIfNull(itemId);
        if (_pendencias.All(p => p.ItemId != itemId)) return;
        if (!itemId.StartsWith("manual-", StringComparison.Ordinal)) { substituidos.Add(itemId); excluidas.Add(itemId); }
        Remover(itemId);
        foreach (var chave in ricos.Keys.Where(k => k.StartsWith("exigencia:" + itemId + ":", StringComparison.Ordinal)).ToList()) ricos.Remove(chave);
    }

    /// <summary>Ao remontar o rascunho a partir do relatório (recuperação, troca de etapa ou de relatório): o que a IA já trocou em
    /// <paramref name="de"/> não volta — os itens substituídos saem deste rascunho e a marca do resumo passa junto.</summary>
    public void CopiarResumoIa(RascunhoDespacho de)
    {
        ArgumentNullException.ThrowIfNull(de);
        ResumoIaAplicado = de.ResumoIaAplicado;
        excluidas.UnionWith(de.excluidas);
        foreach (var id in de.substituidos)
        {
            substituidos.Add(id);
            Remover(id);
        }
    }

    // ---------- grupos (2026-12-06: o sistema de grupos dos relatórios nos despachos) ----------

    /// <summary>Os parágrafos do corpo postos fora do despacho: <c>paragrafo:&lt;id do texto fixo&gt;</c> e <c>bloco:&lt;n&gt;</c> (ver <see cref="GruposDespacho"/>).</summary>
    readonly SortedSet<string> ocultos = new(StringComparer.Ordinal);

    /// <summary>O cabeçalho (título, protocolo, requerente e assunto) aparece no despacho.</summary>
    public bool CabecalhoVisivel { get; private set; } = true;

    /// <summary>Os grupos do corpo que estão fora do despacho (sem o cabeçalho nem as exigências, que têm marcação própria).</summary>
    public IReadOnlySet<string> GruposOcultos => ocultos;

    /// <summary>O grupo aparece no despacho? Título de grupo de exigências: aparece se alguma exigência dele aparece.</summary>
    internal const string PrefixoCampoCabecalho = "campo-cabecalho:";
    public bool CampoCabecalhoVisivel(string chave) => CabecalhoVisivel && !ocultos.Contains(PrefixoCampoCabecalho + chave);

    public void DefinirCampoCabecalhoVisivel(string chave, bool visivel, IReadOnlyList<CampoGrupo> campos)
    {
        if (!campos.Any(c => c.Chave == chave)) return;
        if (!CabecalhoVisivel)
        {
            foreach (var c in campos) ocultos.Add(PrefixoCampoCabecalho + c.Chave);
            CabecalhoVisivel = true;
        }
        DefinirGrupoVisivel(PrefixoCampoCabecalho + chave, visivel);
    }

    static string MarcaDoParagrafo(string id) => GruposDespacho.Paragrafo("variavel-" + id);

    public void IncluirVariavel(string grupo, bool incluir)
    {
        if (Tipo != TipoDespacho.Aprovacao) return;
        foreach (string id in new[] { TextosFixos.Area, TextosFixos.Pedido })
            if (grupo == GruposDespacho.Paragrafo(id)) DefinirGrupoVisivel(MarcaDoParagrafo(id), incluir);
    }

    bool VariavelVisivel(string id) => GrupoVisivel(GruposDespacho.Paragrafo(id)) && GrupoVisivel(MarcaDoParagrafo(id));

    public bool GrupoVisivel(string grupo)
    {
        ArgumentNullException.ThrowIfNull(grupo);
        if (grupo == GruposDespacho.Cabecalho) return CabecalhoVisivel;
        if (GruposDespacho.IdDaExigencia(grupo) is { } id) return _pendencias.FirstOrDefault(p => p.ItemId == id)?.Incluida ?? false;
        if (GruposDespacho.TituloDoGrupo(grupo) is { } titulo) return _pendencias.Any(p => p.Incluida && p.Grupo == titulo);
        return !ocultos.Contains(grupo);
    }

    /// <summary>"No despacho: Aparece/Fora" da janela do grupo. Título de grupo: todas as exigências dele entram ou saem juntas.</summary>
    public void DefinirGrupoVisivel(string grupo, bool visivel)
    {
        ArgumentNullException.ThrowIfNull(grupo);
        if (grupo == GruposDespacho.Cabecalho) { CabecalhoVisivel = visivel; return; }
        if (GruposDespacho.IdDaExigencia(grupo) is { } id) { Marcar(id, visivel); return; }
        if (GruposDespacho.TituloDoGrupo(grupo) is { } titulo)
        {
            foreach (var p in _pendencias.Where(p => p.Grupo == titulo)) p.Incluida = visivel;
            return;
        }
        if (!GruposDespacho.EhParagrafo(grupo) && !grupo.StartsWith(PrefixoCampoCabecalho, StringComparison.Ordinal)) throw new ArgumentException("Grupo desconhecido: " + grupo, nameof(grupo));
        if (visivel) ocultos.Remove(grupo); else ocultos.Add(grupo);
    }

    /// <summary>O campo difere do que veio do relatório ou do modelo (texto ou formatação): a janela marca "Alterado" e oferece "Restaurar".</summary>
    public bool CampoAlterado(string chave)
    {
        ArgumentNullException.ThrowIfNull(chave);
        if (ricos.ContainsKey(chave)) return true;
        if (chave.StartsWith("grupo:", StringComparison.Ordinal))
        {
            var titulo = chave["grupo:".Length..];
            return _pendencias.Any(p => p.Grupo == titulo && p.Grupo != p.GrupoOriginal);
        }
        return CamposEditados.Contains(chave);
    }

    /// <summary>"Restaurar" na janela do grupo: o campo volta ao que veio do relatório ou do modelo (texto e formatação). O tipo de obra e a
    /// área da aprovação não têm original (o editor não os preenche) e não mudam.</summary>
    public void RestaurarCampo(string chave)
    {
        ArgumentNullException.ThrowIfNull(chave);
        ricos.Remove(chave);
        var partes = chave.Split(':', 3);
        switch (partes[0])
        {
            case "cabecalho" when partes.Length == 2:
                switch (partes[1])
                {
                    case "protocolo": Protocolo = _protocoloOriginal; break;
                    case "requerente": Requerente = _requerenteOriginal; break;
                    case "assunto": Assunto = _assuntoOriginal; break;
                    case "destinatario": Destinatario = null; break;
                    case "data": _dataEditada = null; break;
                }
                break;
            case "corpo" or "formulario" or "texto":
                textosDoCorpo.Remove(chave);
                break;
            case "grupo" when partes.Length >= 2:
                var titulo = chave["grupo:".Length..];
                foreach (var p in _pendencias.Where(p => p.Grupo == titulo)) p.Grupo = p.GrupoOriginal;
                break;
            case "exigencia" when partes.Length == 3 && _pendencias.FirstOrDefault(p => p.ItemId == partes[1]) is { } x:
                if (partes[2] == "texto") x.Texto = x.TextoOriginal;
                else if (partes[2] == "fundamento") x.Fundamento = x.FundamentoOriginal;
                else if (partes[2] == "grupo") x.Grupo = x.GrupoOriginal;
                break;
        }
    }

    /// <summary>Uma foto do rascunho (Desfazer e Refazer da janela do grupo): tudo o que o usuário pode mudar.</summary>
    public sealed class Estado
    {
        internal string Protocolo = "", Requerente = "", Assunto = "", Area = "", IntervencaoManual = "";
        internal bool ProtocoloEditado, RequerenteEditado, AssuntoEditado;
        internal string? Destinatario, Data;
        internal List<PendenciaDespacho> Pendencias = [];
        internal HashSet<Intervencao> Intervencoes = [];
        internal Dictionary<string, string> Corpo = new(StringComparer.Ordinal);
        internal Dictionary<string, TextoRico> Ricos = new(StringComparer.Ordinal);
        internal bool ExigenciasComBolinhas;
        internal bool Cabecalho = true;
        internal SortedSet<string> Ocultos = new(StringComparer.Ordinal);
        /// <summary>2026-12-07: o resumo da IA já foi aplicado, e os itens do relatório que ele trocou.</summary>
        internal bool ResumoIa;
        internal SortedSet<string> Substituidos = new(StringComparer.Ordinal);
        /// <summary>2026-12-21: dos substituídos, os que o analista excluiu da folha.</summary>
        internal SortedSet<string> Excluidas = new(StringComparer.Ordinal);
        internal string Assinatura => string.Join("\u0001", Protocolo, Requerente, Assunto, Area, IntervencaoManual, Destinatario, Data, Cabecalho,
            ExigenciasComBolinhas, ResumoIa, string.Join(",", Substituidos), string.Join(",", Excluidas),
            string.Join(",", Intervencoes.Order()), string.Join(",", Ocultos),
            string.Join("|", Pendencias.Select(p => $"{p.ItemId}\u0002{p.Grupo}\u0002{p.Texto}\u0002{p.Fundamento}\u0002{p.Incluida}")),
            string.Join("|", Corpo.OrderBy(c => c.Key, StringComparer.Ordinal).Select(c => c.Key + "=" + c.Value)),
            string.Join("|", Ricos.OrderBy(c => c.Key, StringComparer.Ordinal).Select(c => c.Key + "=" + TextoRicoJson.Escrever(c.Value).ToJsonString())));

        /// <summary>As duas fotos têm o mesmo conteúdo (um Desfazer entre elas não mudaria nada).</summary>
        public bool Igual(Estado outro)
        {
            // ToString perde a cor do marca-texto e os estilos em tabelas. Comparar os valores também evita
            // confundir um separador digitado no campo com a divisão entre dois campos.
            static (string, string, string, string, bool) Dados(PendenciaDespacho p) =>
                (p.ItemId, p.Grupo, p.Texto, p.Fundamento, p.Incluida);
            return outro is not null && Protocolo == outro.Protocolo && Requerente == outro.Requerente && Assunto == outro.Assunto
                && Area == outro.Area && IntervencaoManual == outro.IntervencaoManual && Destinatario == outro.Destinatario
                && ExigenciasComBolinhas == outro.ExigenciasComBolinhas
                && Data == outro.Data && Cabecalho == outro.Cabecalho && ResumoIa == outro.ResumoIa
                && Substituidos.SetEquals(outro.Substituidos) && Intervencoes.SetEquals(outro.Intervencoes) && Ocultos.SetEquals(outro.Ocultos)
                && Excluidas.SetEquals(outro.Excluidas)
                && Pendencias.Select(Dados).SequenceEqual(outro.Pendencias.Select(Dados))
                && Corpo.Count == outro.Corpo.Count && Corpo.All(c => outro.Corpo.TryGetValue(c.Key, out var texto) && texto == c.Value)
                && Ricos.Count == outro.Ricos.Count && Ricos.All(c => c.Value.MesmoConteudo(outro.Ricos.GetValueOrDefault(c.Key)));
        }

        // ---------- rascunho guardado em disco (2026-12-07: cada revisão do despacho é gravada sozinha) ----------

        public JsonObject ParaJson()
        {
            var o = new JsonObject
            {
                ["protocolo"] = Protocolo, ["requerente"] = Requerente, ["assunto"] = Assunto, ["area"] = Area,
                ["protocolo_editado"] = ProtocoloEditado, ["requerente_editado"] = RequerenteEditado, ["assunto_editado"] = AssuntoEditado,
                ["intervencao_manual"] = IntervencaoManual, ["destinatario"] = Destinatario, ["data"] = Data, ["cabecalho"] = Cabecalho,
                ["intervencoes"] = new JsonArray(Intervencoes.Order().Select(i => (JsonNode)JsonValue.Create(i.ToString())).ToArray()),
                ["ocultos"] = new JsonArray(Ocultos.Select(x => (JsonNode)JsonValue.Create(x)).ToArray()),
                ["exigencias_com_bolinhas"] = ExigenciasComBolinhas,
                ["resumo_ia"] = ResumoIa,
                ["substituidos"] = new JsonArray(Substituidos.Select(x => (JsonNode)JsonValue.Create(x)).ToArray()),
                ["excluidas"] = new JsonArray(Excluidas.Select(x => (JsonNode)JsonValue.Create(x)).ToArray()),
                ["corpo"] = new JsonObject(Corpo.OrderBy(c => c.Key, StringComparer.Ordinal).Select(c => KeyValuePair.Create(c.Key, (JsonNode?)c.Value))),
                ["ricos"] = new JsonObject(Ricos.OrderBy(c => c.Key, StringComparer.Ordinal).Select(c => KeyValuePair.Create(c.Key, (JsonNode?)TextoRicoJson.Escrever(c.Value)))),
            };
            var ps = new JsonArray();
            foreach (var p in Pendencias)
                ps.Add(new JsonObject
                {
                    ["id"] = p.ItemId, ["numero"] = p.Numero, ["situacao"] = p.Situacao, ["titulo"] = p.Titulo, ["grupo"] = p.Grupo,
                    ["grupo_original"] = p.GrupoOriginal, ["texto"] = p.Texto, ["texto_original"] = p.TextoOriginal,
                    ["fundamento"] = p.Fundamento, ["fundamento_original"] = p.FundamentoOriginal, ["incluida"] = p.Incluida,
                });
            o["pendencias"] = ps;
            return o;
        }

        /// <summary>Lê o que <see cref="ParaJson"/> gravou; um campo que falta fica no padrão.</summary>
        public static Estado DeJson(JsonObject o)
        {
            ArgumentNullException.ThrowIfNull(o);
            static string S(JsonNode? n) => n is JsonValue v && v.TryGetValue<string>(out var s) ? s : "";
            static string? N(JsonNode? n) => n is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;
            // Rascunhos antigos não distinguiam campos herdados de edições manuais. Preserve os valores deles.
            bool Editado(string chave) => o[chave] is not JsonValue v || !v.TryGetValue<bool>(out var editado) || editado;
            var e = new Estado
            {
                Protocolo = S(o["protocolo"]), Requerente = S(o["requerente"]), Assunto = S(o["assunto"]), Area = S(o["area"]),
                ProtocoloEditado = Editado("protocolo_editado"), RequerenteEditado = Editado("requerente_editado"), AssuntoEditado = Editado("assunto_editado"),
                IntervencaoManual = S(o["intervencao_manual"]), Destinatario = N(o["destinatario"]), Data = N(o["data"]),
                Cabecalho = o["cabecalho"] is not JsonValue c || !c.TryGetValue<bool>(out var cab) || cab,
                ExigenciasComBolinhas = o["exigencias_com_bolinhas"] is JsonValue b && b.TryGetValue<bool>(out var bolinhas) && bolinhas,
                ResumoIa = o["resumo_ia"] is JsonValue ri && ri.TryGetValue<bool>(out var resumo) && resumo,
            };
            foreach (var x in (o["substituidos"] as JsonArray ?? []).Select(S).Where(x => x.Length > 0)) e.Substituidos.Add(x);
            foreach (var x in (o["excluidas"] as JsonArray ?? []).Select(S).Where(x => x.Length > 0)) e.Excluidas.Add(x);
            foreach (var i in (o["intervencoes"] as JsonArray ?? []).Select(S))
                if (Enum.TryParse<Intervencao>(i, out var iv) && Enum.IsDefined(iv)) e.Intervencoes.Add(iv);
            foreach (var x in (o["ocultos"] as JsonArray ?? []).Select(S).Where(x => x.Length > 0)) e.Ocultos.Add(x);
            foreach (var (k, v) in o["corpo"] as JsonObject ?? []) e.Corpo[k] = S(v);
            foreach (var (k, v) in o["ricos"] as JsonObject ?? [])
                if (TextoRicoJson.Ler(v) is { } r) e.Ricos[k] = r;
            foreach (var p in (o["pendencias"] as JsonArray ?? []).OfType<JsonObject>())
                e.Pendencias.Add(new PendenciaDespacho
                {
                    ItemId = S(p["id"]), Numero = p["numero"] is JsonValue nv && nv.TryGetValue<int>(out var n) ? n : 0,
                    Situacao = S(p["situacao"]), Titulo = S(p["titulo"]), Grupo = S(p["grupo"]), GrupoOriginal = S(p["grupo_original"]),
                    Texto = S(p["texto"]), TextoOriginal = S(p["texto_original"]), Fundamento = S(p["fundamento"]),
                    FundamentoOriginal = S(p["fundamento_original"]),
                    Incluida = p["incluida"] is not JsonValue iv2 || !iv2.TryGetValue<bool>(out var inc) || inc,
                });
            return e;
        }
    }

    /// <summary>O usuário mudou algo que vale guardar (campo, formatação, exigência escrita, marcada fora ou fora de ordem, grupo oculto).</summary>
    public bool TemAlteracoes =>
        CamposEditados.Count > 0 || ricos.Count > 0 || _intervencoes.Count > 0 || AreaTotal.Length > 0 || IntervencaoManual.Length > 0
        || ExigenciasComBolinhas || ResumoIaAplicado || substituidos.Count > 0
        || _pendencias.Any(p => !p.Incluida || p.ItemId.StartsWith("manual-", StringComparison.Ordinal))
        || !_pendencias.Select(p => p.Numero).SequenceEqual(_pendencias.Select(p => p.Numero).Order());

    static PendenciaDespacho Copia(PendenciaDespacho p) => new()
    {
        ItemId = p.ItemId, Numero = p.Numero, Situacao = p.Situacao, Titulo = p.Titulo, Grupo = p.Grupo, Texto = p.Texto, Fundamento = p.Fundamento,
        Incluida = p.Incluida, TextoOriginal = p.TextoOriginal, FundamentoOriginal = p.FundamentoOriginal, GrupoOriginal = p.GrupoOriginal,
    };

    public Estado Salvar() => new()
    {
        Protocolo = Protocolo, Requerente = Requerente, Assunto = Assunto, Area = AreaTotal, IntervencaoManual = IntervencaoManual,
        ProtocoloEditado = ProtocoloEditado, RequerenteEditado = RequerenteEditado, AssuntoEditado = AssuntoEditado,
        Destinatario = Destinatario, Data = _dataEditada, Pendencias = _pendencias.Select(Copia).ToList(), Intervencoes = [.. _intervencoes],
        ExigenciasComBolinhas = ExigenciasComBolinhas,
        Corpo = new(textosDoCorpo, StringComparer.Ordinal), Ricos = new(ricos, StringComparer.Ordinal), Cabecalho = CabecalhoVisivel,
        Ocultos = new(ocultos, StringComparer.Ordinal), ResumoIa = ResumoIaAplicado, Substituidos = new(substituidos, StringComparer.Ordinal),
        Excluidas = new(excluidas, StringComparer.Ordinal),
    };

    /// <summary>Ao reabrir, preserva o cabeçalho da origem atual nos campos que o usuário não editou.</summary>
    public void RecuperarEdicoes(Estado e)
    {
        Restaurar(e);
        if (!e.ProtocoloEditado) Protocolo = _protocoloOriginal;
        if (!e.RequerenteEditado) Requerente = _requerenteOriginal;
        if (!e.AssuntoEditado) Assunto = _assuntoOriginal;
    }

    /// <summary>Volta o rascunho à foto (no lugar: quem guarda o rascunho continua com o mesmo objeto).</summary>
    public void Restaurar(Estado e)
    {
        ArgumentNullException.ThrowIfNull(e);
        Protocolo = e.Protocolo; Requerente = e.Requerente; Assunto = e.Assunto; AreaTotal = e.Area; IntervencaoManual = e.IntervencaoManual;
        Destinatario = e.Destinatario; _dataEditada = e.Data; CabecalhoVisivel = e.Cabecalho;
        _pendencias.Clear(); _pendencias.AddRange(e.Pendencias.Select(Copia));
        _intervencoes.Clear(); _intervencoes.UnionWith(e.Intervencoes);
        textosDoCorpo.Clear(); foreach (var (k, v) in e.Corpo) textosDoCorpo[k] = v;
        ricos.Clear(); foreach (var (k, v) in e.Ricos) ricos[k] = v;
        ocultos.Clear(); ocultos.UnionWith(e.Ocultos);
        ExigenciasComBolinhas = e.ExigenciasComBolinhas;
        ResumoIaAplicado = e.ResumoIa;
        substituidos.Clear(); substituidos.UnionWith(e.Substituidos);
        excluidas.Clear(); excluidas.UnionWith(e.Excluidas);
    }

    /// <summary>O grupo das exigências novas (o título do grupo do modelo).</summary>
    public string GrupoPadrao { get; init; } = "";

    /// <summary>Na remontagem com relatório, mantém o id das exigências manuais para recuperar a posição e a formatação.
    /// A numeração interna começa depois dos itens do relatório atual, que pode ter recebido novos itens.</summary>
    public void CopiarExigenciasManuais(RascunhoDespacho de)
    {
        ArgumentNullException.ThrowIfNull(de);
        var ids = _pendencias.Select(p => p.ItemId).ToHashSet(StringComparer.Ordinal);
        var numero = _pendencias.Count == 0 ? 0 : _pendencias.Max(p => p.Numero);
        foreach (var p in de.Pendencias)
        {
            if (!p.ItemId.StartsWith("manual-", StringComparison.Ordinal) || !ids.Add(p.ItemId)) continue;
            var copia = Copia(p);
            copia.Numero = ++numero;
            _pendencias.Add(copia);
        }
    }

    /// <summary>Exigência escrita à mão ou pela IA (sem item do relatório). Devolve o id.</summary>
    public string AdicionarExigencia(string texto = "", string fundamento = "", string? grupo = null, string? depoisDe = null)
    {
        var numero = _pendencias.Count == 0 ? 1 : _pendencias.Max(p => p.Numero) + 1;
        var id = "manual-" + Guid.NewGuid().ToString("N")[..8];
        var t = TextoEditado.Normalizar(texto);
        var f = TextoEditado.Normalizar(fundamento);
        var indice = depoisDe is null ? _pendencias.Count : _pendencias.FindIndex(p => p.ItemId == depoisDe) + 1;
        if (depoisDe is not null && indice == 0) throw new ArgumentException("A exigência de origem não existe.", nameof(depoisDe));
        var g = depoisDe is null ? TextoEditado.Normalizar(grupo ?? GrupoPadrao) : _pendencias[indice - 1].Grupo;
        _pendencias.Insert(indice, new PendenciaDespacho
        {
            ItemId = id, Numero = numero, Situacao = "NAO ATENDE", Titulo = "", Grupo = g, GrupoOriginal = g,
            Texto = t, TextoOriginal = "", Fundamento = f, FundamentoOriginal = "",
        });
        return id;
    }

    /// <summary>Troca as exigências incluídas pelas da resposta da IA a uma instrução de modificação. Auditoria 2026-11-28: a IA só recebe
    /// as incluídas, então só elas são trocadas (antes a lista inteira era apagada e as desmarcadas sumiam com o vínculo ao item do
    /// relatório). As novas entram juntas, na ordem da resposta, no lugar da primeira incluída (no fim, se nenhuma estava incluída); as
    /// desmarcadas ficam onde estavam, com o <see cref="PendenciaDespacho.ItemId"/>, o texto e a marcação.</summary>
    public void SubstituirExigencias(IEnumerable<(string Grupo, string Texto, string Fundamento)> novas)
    {
        ArgumentNullException.ThrowIfNull(novas);
        var lista = novas.ToList();
        // Antes da primeira incluída só há desmarcadas: depois de tirar as incluídas, o índice dela é o lugar das novas.
        var lugar = _pendencias.FindIndex(p => p.Incluida);
        // 2026-12-07: os itens do relatório trocados ficam anotados, para não voltarem por cima das novas ao remontar o rascunho.
        foreach (var p in _pendencias.Where(p => p.Incluida && !p.ItemId.StartsWith("manual-", StringComparison.Ordinal))) substituidos.Add(p.ItemId);
        _pendencias.RemoveAll(p => p.Incluida);
        if (lugar < 0) lugar = _pendencias.Count;
        var inicio = _pendencias.Count;
        foreach (var (g, t, f) in lista) AdicionarExigencia(t, f, string.IsNullOrWhiteSpace(g) ? null : g);
        var adicionadas = _pendencias.GetRange(inicio, _pendencias.Count - inicio);
        _pendencias.RemoveRange(inicio, adicionadas.Count);
        _pendencias.InsertRange(lugar, adicionadas);
    }

    /// <summary>Move a exigência <paramref name="delta"/> posições (negativo = para cima), parando nas pontas.</summary>
    public void Mover(string itemId, int delta)
    {
        var p = Pendencia(itemId);
        var i = _pendencias.IndexOf(p);
        var j = Math.Clamp(i + delta, 0, _pendencias.Count - 1);
        if (i == j) return;
        _pendencias.RemoveAt(i);
        _pendencias.Insert(j, p);
    }

    public void DefinirIntervencao(Intervencao i, bool marcada)
    {
        if (marcada) _intervencoes.Add(i);
        else _intervencoes.Remove(i);
    }

    /// <summary>Tipo de obra digitado à mão (além dos três de marcar); "" = nenhum.</summary>
    public string IntervencaoManual { get; private set; } = "";

    public void DefinirIntervencaoManual(string? texto) => IntervencaoManual = TextoEditado.Normalizar(texto ?? "");

    /// <summary>O tipo de obra como entra no texto: os marcados e o digitado.</summary>
    public string TextoIntervencao => ConteudoDespacho.Intervencoes(_intervencoes, IntervencaoManual);

    public void DefinirArea(string texto) => AreaTotal = TextoEditado.Normalizar(texto);

    /// <summary>O que o usuário ainda precisa preencher, na ordem da tela; vazio = pode gerar.</summary>
    internal FormularioDespacho? Formulario { get; init; }
    internal string ValorFormulario(string campo) => campo switch
    {
        "Protocolo" => Protocolo, "Requerente" => Requerente, "Assunto" => Assunto, "Data" => DataPorExtenso,
        _ => textosDoCorpo.GetValueOrDefault("formulario:" + campo, campo switch
        {
            "Título" => "USO GERAL", "Prazo" => "24 horas",
            "Encaminhamento" => "A solicitação foi atendida. Arquive-se.", _ => ""
        })
    };

    /// <summary>Os parágrafos do modelo de formulário que não vão ao DOCX: os do cabeçalho, se ele está fora, e os blocos ocultos.</summary>
    internal IReadOnlySet<int> BlocosOcultos()
    {
        var s = new SortedSet<int>(ocultos.Select(GruposDespacho.IndiceDoBloco).OfType<int>());
        if (Formulario is { } f)
            s.UnionWith(f.IndicesDoCabecalho.Where(i => !CampoCabecalhoVisivel(f.ChaveLinhaCabecalho(i))));
        return s;
    }

    HashSet<int> SemCampos() => BlocosOcultos().Concat(Formulario!.Blocos().Where(i => TextoDoModelo(i) is not null)).ToHashSet();

    public IReadOnlyList<string> Faltando()
    {
        var dataInvalida = DataPorExtenso.Length > 0 && Etapas.LerDataEmissao(DataPorExtenso) is null;
        if (Formulario is not null)
        {
            var fora = SemCampos();
            var campos = Formulario.Campos.Where(c => string.IsNullOrWhiteSpace(ValorFormulario(c)) && !Formulario.SoEm(c, fora)).ToList();
            if (DataPorExtenso.Length == 0 && !campos.Contains(ConteudoDespacho.FaltaData)) campos.Add(ConteudoDespacho.FaltaData);
            if (dataInvalida) campos.Add(ConteudoDespacho.DataInvalida);
            return campos;
        }
        var f = new List<string>();
        if (CampoCabecalhoVisivel("cabecalho:protocolo") && Protocolo.Length == 0) f.Add(ConteudoDespacho.FaltaProtocolo);
        if (CampoCabecalhoVisivel("cabecalho:requerente") && Requerente.Length == 0) f.Add(ConteudoDespacho.FaltaRequerente);
        if (CampoCabecalhoVisivel("cabecalho:assunto") && Assunto.Length == 0) f.Add(ConteudoDespacho.FaltaAssunto);
        if (DataPorExtenso.Length == 0) f.Add(ConteudoDespacho.FaltaData);
        if (dataInvalida) f.Add(ConteudoDespacho.DataInvalida);
        if (Tipo == TipoDespacho.Correcao)
        {
            var marcadas = _pendencias.Where(p => p.Incluida).ToList();
            if (marcadas.Count == 0) f.Add(ConteudoDespacho.FaltaExigencia);
            foreach (var p in marcadas)
            {
                if (p.Texto.Length == 0) f.Add(p.Rotulo + ": texto da exigência");
                if (p.Grupo.Length == 0) f.Add(p.Rotulo + ": grupo");
            }
        }
        else
        {
            if (VariavelVisivel(TextosFixos.Pedido) && _intervencoes.Count == 0 && IntervencaoManual.Length == 0) f.Add(ConteudoDespacho.FaltaIntervencao);
            if (VariavelVisivel(TextosFixos.Area) && !ConteudoDespacho.AreaValida(AreaTotal)) f.Add(ConteudoDespacho.FaltaArea);
        }
        return f;
    }

    /// <summary>O despacho pronto para o DOCX. Lança <see cref="DespachoIncompletoException"/> se <see cref="Faltando"/> não estiver vazio.</summary>
    public DespachoFinal Congelar(TextosFixos tx)
    {
        ArgumentNullException.ThrowIfNull(tx);
        if (tx.Tipo != Tipo) throw new ArgumentException("Os textos fixos são de outro tipo de despacho.", nameof(tx));
        var faltando = Faltando();
        if (faltando.Count > 0) throw new DespachoIncompletoException(faltando);

        var grupos = new List<GrupoFinal>();
        var corpo = new List<string>();
        if (Tipo == TipoDespacho.Correcao)
        {
            var marcadas = _pendencias.Where(p => p.Incluida).ToList();
            foreach (var titulo in marcadas.Select(p => p.Grupo).Distinct(StringComparer.Ordinal))
                grupos.Add(new GrupoFinal(titulo,
                    marcadas.Where(p => p.Grupo == titulo).Select(p => ConteudoDespacho.Exigencia(p.Texto, p.Fundamento,
                        Rico("exigencia:" + p.ItemId + ":texto", p.Texto))).ToList()));

        }
        var corpoRico = new List<TextoRico?>();
        foreach (var p in tx.Paragrafos.Where(p => GrupoVisivel(GruposDespacho.Paragrafo(p.Id))))
        {
            // A área formatada na janela (2026-12-06) entra como trecho formatado no lugar da lacuna.
            var area = Rico(ConteudoDespacho.ChaveArea, AreaTotal);
            var trechos = TrechosDoCorpo(p).Select(t => area is not null && t.Chave is null && t.Texto == TextosFixos.LacunaArea
                ? new TrechoPrevia(AreaTotal, Chave: ConteudoDespacho.ChaveArea, Valor: AreaTotal) { Rico = area } : t).ToList();
            string Resolvido(TrechoPrevia t) => t.Chave is null ? ConteudoDespacho.Resolver(t.Texto, TextoIntervencao, AreaTotal) : t.Texto;
            corpo.Add(string.Concat(trechos.Select(Resolvido)));
            corpoRico.Add(trechos.Any(t => t.Rico is not null) ? CorpoFormatado(trechos, Resolvido) : null);
        }
        var semCampos = Formulario is null ? null : SemCampos();
        var formularioRico = Formulario?.Campos.Where(c => !Formulario.SoEm(c, semCampos!)).Select(c => (c, Rico(FormularioDespacho.ChaveDoCampo(c), ValorFormulario(c))))
            .Where(x => x.Item2 is not null).ToDictionary(x => x.c, x => x.Item2!, StringComparer.Ordinal);
        var blocos = Formulario is null ? null : BlocosOcultos();
        // Os campos de uma linha formatados (correção e aprovação) e os parágrafos fixos do modelo com o texto trocado (todos os tipos).
        var linhas = new Dictionary<string, TextoRico>(StringComparer.Ordinal);
        if (Formulario is null)
        {
            void Linha(string chave, string valor) { if (Rico(chave, valor) is { } x) linhas[chave] = x; }
            Linha("cabecalho:protocolo", Protocolo);
            Linha("cabecalho:requerente", Requerente);
            Linha("cabecalho:assunto", Assunto);
            if (Destinatario is { } dest) Linha("cabecalho:destinatario", dest);
            foreach (var g in grupos) Linha("grupo:" + g.Titulo, g.Titulo);
        }
        var textos = textosDoCorpo.Keys.Select(k => (Indice: ConteudoDespacho.IndiceDoTexto(k), Chave: k)).Where(x => x.Indice is not null)
            .ToDictionary(x => x.Indice!.Value, x => Rico(x.Chave, textosDoCorpo[x.Chave]) ?? TextoRico.DeTexto(textosDoCorpo[x.Chave]));
        Formulario?.ComporBlocosEditados(this, textos);
        return new DespachoFinal(Tipo, Protocolo, Requerente, Assunto, DataPorExtenso, grupos, corpo, Destinatario)
        {
            ExigenciasComBolinhas = ExigenciasComBolinhas,
            CabecalhoOculto = !CabecalhoVisivel,
            CamposCabecalhoOcultos = ocultos.Where(k => k.StartsWith(PrefixoCampoCabecalho, StringComparison.Ordinal))
                .Select(k => k[PrefixoCampoCabecalho.Length..]).ToHashSet(StringComparer.Ordinal),
            DestinatarioOculto = !GrupoVisivel(GruposDespacho.Destinatario),
            CamposRicos = linhas.Count > 0 ? linhas : null,
            TextosDoModelo = textos.Count > 0 ? textos : null,
            ParagrafosOcultos = blocos is { Count: > 0 } ? blocos : null,
            ValoresFormulario = Formulario?.Campos.Where(c => !Formulario.SoEm(c, semCampos!)).ToDictionary(c => c, ValorFormulario),
            CorpoRico = corpoRico.Any(c => c is not null) ? corpoRico : null,
            FormularioRico = formularioRico is { Count: > 0 } ? formularioRico : null,
        };
    }

    /// <summary>Um parágrafo fixo com trechos formatados: os textos fixos entram como texto puro; o primeiro parágrafo de cada trecho
    /// formatado continua o parágrafo corrente e os seguintes abrem parágrafos novos. O alinhamento e a lista do primeiro parágrafo
    /// formatado valem para o parágrafo em que ele cai.</summary>
    internal static TextoRico CorpoFormatado(IReadOnlyList<TrechoPrevia> trechos, Func<TrechoPrevia, string> resolvido)
    {
        var paragrafos = new List<ParagrafoRico>();
        var atual = new List<TrechoRico>();
        var alinhamento = AlinhamentoRico.Padrao;
        var lista = ListaRica.Nenhuma;
        foreach (var t in trechos)
        {
            if (t.Rico is not { } rico) { atual.Add(new TrechoRico(resolvido(t), t.Negrito)); continue; }
            // Os espaços que separam o trecho dos fixos vizinhos (o trecho guarda o valor aparado).
            var antes = t.Texto.Length > 0 && char.IsWhiteSpace(t.Texto[0]) ? " " : "";
            var depois = t.Texto.Length > 0 && char.IsWhiteSpace(t.Texto[^1]) ? " " : "";
            for (var i = 0; i < rico.Paragrafos.Count; i++)
            {
                var p = rico.Paragrafos[i];
                if (p.Tabela is not null)
                {
                    // A tabela fica entre parágrafos: fecha o corrente (se tiver algo) e entra inteira.
                    if (atual.Count > 0) paragrafos.Add(new ParagrafoRico(atual, alinhamento, lista));
                    paragrafos.Add(p);
                    atual = [];
                    alinhamento = AlinhamentoRico.Padrao;
                    lista = ListaRica.Nenhuma;
                    continue;
                }
                if (i > 0 && rico.Paragrafos[i - 1].Tabela is null)
                {
                    paragrafos.Add(new ParagrafoRico(atual, alinhamento, lista));
                    atual = [];
                    alinhamento = AlinhamentoRico.Padrao;
                    lista = ListaRica.Nenhuma;
                }
                if (p.Alinhamento != AlinhamentoRico.Padrao) alinhamento = p.Alinhamento;
                if (p.Lista != ListaRica.Nenhuma) lista = p.Lista;
                if (i == 0 && antes.Length > 0) atual.Add(new TrechoRico(antes));
                atual.AddRange(p.Trechos);
            }
            if (depois.Length > 0) atual.Add(new TrechoRico(depois));
        }
        paragrafos.Add(new ParagrafoRico(atual, alinhamento, lista));
        return new TextoRico(paragrafos);
    }
}

/// <summary>O conteúdo do despacho derivado do relatório revisado (desenho §10.3): determinístico, sem IA, sem nada inventado. O que falta vira
/// campo que o usuário preenche.</summary>
public static class ConteudoDespacho
{
    internal const string DataInvalida = "Informe uma data válida, como 10 de março de 2026 ou 10/03/2026.";
    internal const string FaltaProtocolo = "Protocolo nº", FaltaRequerente = "Requerente", FaltaAssunto = "Assunto",
        FaltaExigencia = "Ao menos uma exigência marcada", FaltaData = "Data",
        FaltaIntervencao = "Tipo de obra (obra nova, alteração de obra ou ampliação de obra)",
        FaltaArea = "Área total a construir (m², ex.: 210,52)";

    static readonly string[] NomesIntervencao = { "obra nova", "alteração de obra", "ampliação de obra" };

    public static string Intervencoes(IEnumerable<Intervencao> i) => Intervencoes(i, null);

    /// <summary>Com <paramref name="manual"/> (o tipo digitado à mão) no fim da lista.</summary>
    public static string Intervencoes(IEnumerable<Intervencao> i, string? manual)
    {
        ArgumentNullException.ThrowIfNull(i);
        var nomes = i.Distinct().Order().Select(x => NomesIntervencao[(int)x]).ToList();
        if (!string.IsNullOrWhiteSpace(manual)) nomes.Add(manual.Trim());
        return nomes.Count switch
        {
            0 => "",
            1 => nomes[0],
            _ => string.Join(", ", nomes.Take(nomes.Count - 1)) + " e " + nomes[^1],
        };
    }

    public static bool AreaValida(string area) => !string.IsNullOrWhiteSpace(area);

    /// <summary>Aparar; tirar um ponto final do fundamento; o ponto final do texto passa para depois do parêntese:
    /// <c>("Apresentar a cota", " (LC 70/1990).")</c>. Auditoria 2026-12-07 (padronização dos despachos): toda exigência termina em ponto
    /// final — texto sem pontuação final ganha o ponto depois do fundamento (<c>("Corrigir a área", " (LC 70/1990).")</c>) ou, sem
    /// fundamento, no próprio <see cref="ExigenciaFinal.Fundamento"/> (<c>("Corrigir a área", ".")</c>), para o texto formatado do editor
    /// continuar igual ao texto puro. Texto que termina em outra pontuação (";", ":", "?", "!") fica como está.</summary>
    public static ExigenciaFinal Exigencia(string providencia, string baseLegal, TextoRico? rico = null)
    {
        ArgumentNullException.ThrowIfNull(providencia);
        ArgumentNullException.ThrowIfNull(baseLegal);
        var texto = providencia.Trim();
        var fundamento = baseLegal.Trim();
        if (fundamento.EndsWith('.')) fundamento = fundamento[..^1].TrimEnd();
        if (texto.Length == 0) return new ExigenciaFinal(texto, fundamento.Length == 0 ? "" : " (" + fundamento + ").");
        var pontoFinal = texto.EndsWith('.');
        var outraPontuacao = !pontoFinal && texto[^1] is ';' or ':' or '?' or '!' or '…';
        if (pontoFinal) texto = texto[..^1].TrimEnd();
        var fecho = outraPontuacao ? "" : ".";
        var formatado = rico?.Aparado(semPontoFinal: fundamento.Length > 0, apararAntesDoPonto: true);
        if (fundamento.Length == 0) return new ExigenciaFinal(texto + (pontoFinal ? "." : ""), pontoFinal ? "" : fecho) { Rico = formatado };
        return new ExigenciaFinal(texto, " (" + fundamento + ")" + fecho) { Rico = formatado };
    }

    internal static string Resolver(string texto, string intervencao, string area) =>
        texto.Replace(TextosFixos.LacunaIntervencao, intervencao, StringComparison.Ordinal).Replace(TextosFixos.LacunaArea, area, StringComparison.Ordinal);

    /// <summary>(número, ano) do processo da capa pela regra do kit; null se fora do formato.</summary>
    internal static (int Numero, int Ano)? ProcessoDaCapa(string? capa)
    {
        if (ProtocoloProcesso.Ler(capa) is not { Numero: { } n, Ano: var ano } || n > 9999999) return null;
        return (n, ano);
    }

    /// <summary>O protocolo efetivamente impresso deve continuar identificando a pasta vinculada ou a capa do relatório.</summary>
    public static void ExigirProtocolo(Processo processo, string protocolo, string? protocoloDaCapa)
    {
        var esperado = processo.Protocolo ?? protocoloDaCapa;
        if (esperado is null || string.Equals(protocolo.Trim(), esperado.Trim(), StringComparison.OrdinalIgnoreCase)) return;
        // Identificadores livres são literais. Somente os números admitem zeros e separadores equivalentes.
        if (processo.Numero is not null || processo.Protocolo is null)
        {
            var numero = ProcessoDaCapa(esperado);
            if (numero is not null && ProcessoDaCapa(protocolo) == numero) return;
        }
        throw new InvalidOperationException($"O protocolo do despacho ({protocolo}) difere do processo vinculado ({esperado}). Corrija o protocolo ou selecione o processo correspondente.");
    }

    static string? Texto(JsonNode? n) => n is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;

    /// <summary>Os itens efetivos (só os incluídos, na ordem, com texto e situação revisados) com o id de cada um.</summary>
    internal static List<(string Id, int Numero, JsonObject Item)> Itens(Projeto p, out JsonObject documento)
    {
        var g = DadosEfetivos.Gerar(p);
        documento = JsonFiel.Ler(g.Json);
        var itens = (documento["itens"] as JsonArray ?? new JsonArray()).ToList();
        var lista = itens.Select((x, i) => (g.IdsDosItens[i], i + 1, x as JsonObject ?? new JsonObject())).ToList();
        AplicarOcultos(documento, lista);
        return lista;
    }

    /// <summary>Marca no item que a providência (a exigência) está oculta no relatório: o despacho não a traz (2026-12-07).</summary>
    internal const string ProvidenciaOculta = "_providencia_oculta";

    /// <summary>2026-12-07: os campos ocultos no relatório (<c>_campos_ocultos</c>: "itens/N/campo") valem também no despacho, como no PDF
    /// do relatório: o campo oculto fica em branco (fundamento, título) e o item cuja providência — ou o item inteiro — está oculto não
    /// vira exigência. Antes o despacho lia os campos sem olhar a visibilidade e trazia o que o relatório não mostra.</summary>
    static void AplicarOcultos(JsonObject documento, List<(string Id, int Numero, JsonObject Item)> itens)
    {
        if (documento["_campos_ocultos"] is not JsonArray caminhos) return;
        foreach (var c in caminhos)
        {
            if (Texto(c) is not { } caminho) continue;
            var partes = caminho.Split('/');
            if (partes.Length < 2 || partes[0] != "itens" || !int.TryParse(partes[1], NumberStyles.None, CultureInfo.InvariantCulture, out var i)
                || i < 0 || i >= itens.Count) continue;
            var item = itens[i].Item;
            if (partes.Length == 2 || partes[2] == "providencia") { item[ProvidenciaOculta] = true; continue; }
            if (partes.Length == 3 && item[partes[2]] is JsonValue) item[partes[2]] = "";
        }
    }

    internal static string SituacaoDe(JsonObject item) => Texto(item["situacao"]) ?? item["situacao"]?.ToJsonString() ?? "";

    /// <summary>Despacho sem relatório (correções 2026-11-15): o cabeçalho do processo e nenhuma exigência (o usuário escreve ou pede à IA).</summary>
    public static RascunhoDespacho MontarEmBranco(TipoDespacho t, InfoModelo m, DateOnly data, string protocolo, string requerente)
    {
        ArgumentNullException.ThrowIfNull(m);
        if (!RegistroModelos.TiposEmitidos.Contains(t)) throw new ArgumentOutOfRangeException(nameof(t), t, "Tipo de despacho não emitido.");
        return new RascunhoDespacho(t, protocolo ?? "", requerente ?? "", m.Assunto, data, []) { GrupoPadrao = m.TituloGrupo, Formulario = m.Formulario };
    }

    public static RascunhoDespacho Montar(TipoDespacho t, Projeto p, InfoModelo m, EtapaDespacho etapa)
    {
        ArgumentNullException.ThrowIfNull(p);
        ArgumentNullException.ThrowIfNull(m);
        ArgumentNullException.ThrowIfNull(etapa);
        if (!RegistroModelos.TiposEmitidos.Contains(t)) throw new ArgumentOutOfRangeException(nameof(t), t, "Tipo de despacho não emitido.");
        if (m.Tipo != t) throw new ArgumentException("O modelo é de outro tipo de despacho.", nameof(m));
        var itens = Itens(p, out var doc);
        var capa = doc["capa"] as JsonObject;
        var pendencias = new List<PendenciaDespacho>();
        // Tarefa 15: a mesma regra da correção automática (ResumoExigencias), sem IA: itens incluídos com situação efetiva ≠ ATENDE, na ordem.
        if (t == TipoDespacho.Correcao)
            foreach (var x in ResumoExigencias.Pendentes(ResumoExigencias.DosItens(itens)))
                pendencias.Add(new PendenciaDespacho
                {
                    ItemId = x.Id, Numero = x.Numero, Situacao = x.Situacao, Titulo = x.Titulo,
                    Grupo = m.TituloGrupo, GrupoOriginal = m.TituloGrupo,
                    Texto = x.Texto, TextoOriginal = x.Texto, Fundamento = x.Fundamento, FundamentoOriginal = x.Fundamento,
                });
        return new RascunhoDespacho(t, Texto(capa?["processo"]) ?? "", Texto(capa?["requerente"]) ?? "", m.Assunto, etapa.Data, pendencias) { GrupoPadrao = m.TituloGrupo, Formulario = m.Formulario };
    }

    /// <summary>O que não deixa abrir o despacho: processo da capa diferente do da pasta ou fora do formato, pacote somente leitura e
    /// correção sem nenhum item pendente.
    /// <para>2026-11-30 (decisão do usuário, definitiva): os erros da conferência do relatório (citações a itens ou figuras excluídos,
    /// contradições de tabela, campos por preencher, conferência do kit) NÃO bloqueiam o despacho. Eles continuam bloqueando só a
    /// exportação do relatório; o despacho é emitido mesmo assim. Não voltar a somar <see cref="ConferenciaRevisao.Erros"/> nem a
    /// conferência do kit aqui.</para></summary>
    public static IReadOnlyList<string> Bloqueios(TipoDespacho t, PacoteAberto pacote, Processo processo) =>
        Bloqueios(t, pacote.Conteudo.Projeto, processo, pacote.SomenteLeitura).Distinct(StringComparer.Ordinal).ToList();

    public static IReadOnlyList<string> Bloqueios(TipoDespacho t, Projeto p, Processo processo, bool somenteLeitura)
    {
        ArgumentNullException.ThrowIfNull(p);
        ArgumentNullException.ThrowIfNull(processo);
        var b = new List<string>();
        var itens = Itens(p, out var doc);
        var capa = Texto((doc["capa"] as JsonObject)?["processo"]);
        var lido = ProcessoDaCapa(capa);
        if (processo.Numero is null && processo.Protocolo is { } protocolo)
        {
            if (!string.Equals(capa?.Trim(), protocolo, StringComparison.OrdinalIgnoreCase))
                b.Add($"O processo da capa ({capa}) difere do processo da pasta ({protocolo}).");
        }
        else if (lido is null)
            b.Add("O processo da capa (" + capa + ") não está no formato número/ano; confira o relatório.");
        else if (processo.Numero is { } n && processo.Ano is { } a && (lido.Value.Numero != n || lido.Value.Ano != a))
            b.Add("O processo da capa (" + capa + ") não é o da pasta ("
                  + string.Create(CultureInfo.InvariantCulture, $"{n:D4}/{a}") + "). Confira se o relatório é deste processo.");
        if (somenteLeitura)
            b.Add("Este relatório foi gravado por uma versão mais nova do editor (somente leitura); o despacho não pode ser emitido a partir dele.");
        if (t == TipoDespacho.Correcao && ResumoExigencias.Pendentes(ResumoExigencias.DosItens(itens)).Count == 0)
            b.Add(ResumoExigencias.DosItens(itens).Any(x => x.Situacao == "DECISAO_DO_ANALISTA")
                ? "Há itens que aguardam decisão do analista. Ainda não há exigência definida para o despacho de correção."
                : "Nenhum item incluído tem situação diferente de ATENDE: não há exigência para o despacho de correção.");
        return b;
    }

    /// <summary>Aprovação com itens ≠ ATENDE: pede confirmação (a lista vai para o recibo).</summary>
    public static IReadOnlyList<string> Avisos(TipoDespacho t, Projeto p)
    {
        ArgumentNullException.ThrowIfNull(p);
        if (t != TipoDespacho.Aprovacao) return Array.Empty<string>();
        var pendentes = ResumoExigencias.DosItens(Itens(p, out _)).Where(x => x.Incluido && x.Situacao != "ATENDE")
            .Select(x => "ITEM " + x.Numero.ToString("D2", CultureInfo.InvariantCulture)).ToList();
        if (pendentes.Count == 0) return Array.Empty<string>();
        var quantos = pendentes.Count == 1 ? "1 item" : pendentes.Count.ToString(CultureInfo.InvariantCulture) + " itens";
        return new[] { "O relatório tem " + quantos + " com situação diferente de ATENDE (" + string.Join(", ", pendentes) + "). Emitir a aprovação mesmo assim?" };
    }


    internal static string Preencher(string? falta) => "[preencher: " + falta + "]";

    /// <summary>O número da exigência no despacho ("01. "), em negrito antes do texto (correções 2026-11-15: como os despachos do kit).</summary>
    public static string Numero(int n) => n.ToString("D2", CultureInfo.InvariantCulture) + ". ";

    internal static string MarcadorExigencia(int n, bool bolinhas) => bolinhas ? "• " : Numero(n);

    /// <summary>As chaves dos trechos editáveis na prévia (correções 2026-11-15).</summary>
    public const string ChaveIntervencao = "aprovacao:intervencao", ChaveArea = "aprovacao:area";

    /// <summary>Os nomes do tipo de obra, na ordem das caixas.</summary>
    public static IReadOnlyList<string> NomesDasIntervencoes => NomesIntervencao;

    public static (IReadOnlyList<string> Marcadas, string Outro) LerIntervencao(string valor)
    {
        var partes = Regex.Split(TextoEditado.Normalizar(valor), @"(\s*,\s*| e )", RegexOptions.CultureInvariant);
        var marcadas = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var manual = new StringBuilder();
        for (var i = 0; i < partes.Length; i += 2)
        {
            var nome = partes[i].Trim();
            if (nome.Length == 0) continue;
            if (NomesIntervencao.Contains(nome, StringComparer.OrdinalIgnoreCase)) marcadas.Add(nome);
            else
            {
                if (manual.Length > 0) manual.Append(partes[i - 1]);
                manual.Append(nome);
            }
        }
        return (NomesIntervencao.Where(marcadas.Contains).ToList(), manual.ToString());
    }

    /// <summary>Aplica ao rascunho a edição de um trecho da prévia: <c>cabecalho:protocolo|requerente|assunto|data</c>,
    /// <c>grupo:&lt;título atual&gt;</c>, <c>exigencia:&lt;id&gt;[:texto|:fundamento]</c>, <see cref="ChaveArea"/> e <see cref="ChaveIntervencao"/>
    /// (os nomes do tipo de obra separados por vírgula ou " e ", como aparecem no texto). false = chave desconhecida (nada muda).</summary>
    public static bool AplicarEdicao(RascunhoDespacho r, string chave, string texto)
    {
        ArgumentNullException.ThrowIfNull(r);
        ArgumentNullException.ThrowIfNull(chave);
        texto ??= "";
        var partes = chave.Split(':', 3);
        switch (partes[0])
        {
            case "formulario" when partes.Length == 2 && r.Formulario?.Campos.Contains(partes[1]) == true:
            case "corpo" when partes.Length == 3:
            case "texto" when IndiceDoTexto(chave) is not null:
                r.EditarTrechoDoCorpo(chave, texto);
                return true;
            case "cabecalho" when partes.Length == 2 && partes[1] is "protocolo" or "requerente" or "assunto" or "destinatario" or "data":
                r.DefinirCabecalho(partes[1], texto);
                return true;
            case "grupo" when partes.Length >= 2:
                r.RenomearGrupo(chave["grupo:".Length..], texto);
                return true;
            case "exigencia" when partes.Length >= 2 && r.Pendencias.Any(p => p.ItemId == partes[1]):
                var campo = partes.Length == 3 ? partes[2] : "texto";
                if (campo == "fundamento") r.DefinirFundamento(partes[1], texto);
                else if (campo == "texto") r.DefinirTexto(partes[1], texto);
                else if (campo == "grupo") r.DefinirGrupo(partes[1], texto);   // a janela da exigência (2026-12-06)
                else return false;
                return true;
            case "aprovacao" when chave == ChaveArea:
                r.DefinirArea(texto);
                return true;
            case "aprovacao" when chave == ChaveIntervencao:
                var (nomes, manual) = LerIntervencao(texto);
                for (var i = 0; i < NomesIntervencao.Length; i++)
                    r.DefinirIntervencao((Intervencao)i, nomes.Contains(NomesIntervencao[i]));
                r.DefinirIntervencaoManual(manual);
                return true;
            default:
                return false;
        }
    }

    /// <summary>Trechos de redação livre recebem o cursor na folha, inclusive quando ainda estão vazios.</summary>
    public static bool RedacaoNaFolha(string chave) =>
        chave.StartsWith("exigencia:", StringComparison.Ordinal) && chave.EndsWith(":texto", StringComparison.Ordinal)
        || chave.StartsWith("corpo:", StringComparison.Ordinal) || IndiceDoTexto(chave) is not null
        || chave is "formulario:Descrição do material" or "formulario:Encaminhamento" or "formulario:Texto";

    /// <summary>As chaves editadas no editor de texto formatado (negrito, tamanho, alinhamento, listas…): o texto da exigência, os
    /// trechos do corpo e os campos do formulário que não são do cabeçalho. Os demais (protocolo, data, grupo, fundamento, tipo de obra,
    /// área) continuam na caixa de uma linha.</summary>
    public static bool AceitaFormatacao(string chave) =>
        chave is not null
        && ((chave.StartsWith("exigencia:", StringComparison.Ordinal) && chave.EndsWith(":texto", StringComparison.Ordinal))
            || chave.StartsWith("corpo:", StringComparison.Ordinal)
            || chave.StartsWith("formulario:", StringComparison.Ordinal)
            || IndiceDoTexto(chave) is not null
            || EmUmaLinha(chave));

    /// <summary>2026-12-06 (todas as janelas com o editor completo): os campos de uma linha também se formatam, e o texto formatado deles
    /// fica numa linha só (<see cref="TextoRico.EmUmaLinha"/>): protocolo, requerente, assunto, destinatário, título do grupo de
    /// exigências, área e o título do uso geral.</summary>
    public static bool EmUmaLinha(string chave) =>
        chave is "cabecalho:protocolo" or "cabecalho:requerente" or "cabecalho:assunto" or "cabecalho:destinatario" or ChaveArea
        or "formulario:Título" or "formulario:Processo retirado" or "formulario:Processo devolvido" or "formulario:Prazo"
        || chave.StartsWith("grupo:", StringComparison.Ordinal);

    /// <summary>A chave do texto de um parágrafo fixo do modelo (o índice dele no modelo; ver <see cref="RascunhoDespacho.TextoDoModelo"/>).</summary>
    public static string ChaveTexto(int indice) => "texto:" + indice.ToString(CultureInfo.InvariantCulture);

    public static int? IndiceDoTexto(string chave) =>
        chave is not null && chave.StartsWith("texto:", StringComparison.Ordinal)
        && int.TryParse(chave.AsSpan("texto:".Length), NumberStyles.None, CultureInfo.InvariantCulture, out var i) ? i : null;

    /// <summary>Aplica o texto formatado do editor: o texto puro vai ao rascunho como em <see cref="AplicarEdicao"/> e a formatação fica
    /// guardada para a prévia e o DOCX. false = chave desconhecida ou sem formatação aceita (nada muda).</summary>
    public static bool AplicarEdicaoRica(RascunhoDespacho r, string chave, TextoRico rico)
    {
        ArgumentNullException.ThrowIfNull(r);
        ArgumentNullException.ThrowIfNull(rico);
        if (!AceitaFormatacao(chave)) return false;
        if (EmUmaLinha(chave)) rico = rico.EmUmaLinha();
        // A exigência guarda uma linha só: os parágrafos do editor viram espaços no texto puro (a formatação mantém as quebras).
        var chaveTexto = chave.StartsWith("exigencia:", StringComparison.Ordinal) ? chave[..^":texto".Length] + ":texto" : chave;
        if (!AplicarEdicao(r, chaveTexto, rico.TextoPlano)) return false;
        // O título do grupo é a chave dele: a formatação fica com o título novo.
        if (chave.StartsWith("grupo:", StringComparison.Ordinal))
        {
            r.DefinirRico(chave, null);
            chave = "grupo:" + TextoEditado.Normalizar(rico.TextoPlano);
        }
        r.DefinirRico(chave, rico);
        return true;
    }

    /// <summary>A prévia: os parágrafos na ordem do DOCX (textos do modelo, valores, grupos, exigências numeradas, textos fixos, data e
    /// assinatura), em trechos como no DOCX, com o índice do parágrafo do modelo cuja formatação vale. O que falta aparece como
    /// "[preencher: …]" com <see cref="ParagrafoPrevia.Faltando"/>. Os trechos variáveis levam a chave para editar na folha.</summary>
    public static IReadOnlyList<ParagrafoPrevia> Previa(InfoModelo m, RascunhoDespacho r, TextosFixos tx) => Previa(m, r, tx, false);

    /// <param name="comOcultos">A prévia da tela (2026-12-06): os grupos que estão fora do despacho também vêm, com
    /// <see cref="ParagrafoPrevia.Oculto"/>, para a folha os mostrar apagados e o grupo poder voltar. false = só o que vai ao DOCX.</param>
    public static IReadOnlyList<ParagrafoPrevia> Previa(InfoModelo m, RascunhoDespacho r, TextosFixos tx, bool comOcultos)
    {
        ArgumentNullException.ThrowIfNull(m);
        ArgumentNullException.ThrowIfNull(r);
        ArgumentNullException.ThrowIfNull(tx);
        if (m.Formulario is { } formulario) return formulario.Previa(m, r, comOcultos);
        var lista = new List<ParagrafoPrevia>();
        var antesDoProtocolo = true;
        var depoisDaAssinatura = false;
        var corpoPosto = false;
        var primeiraVaga = m.Paragrafos.ToList().FindIndex(p => p.Papel == PapelParagrafo.Vaga);

        void Rotulo(int i, string rotulo, string valor, string falta, string chave)
        {
            var cabecalhoFora = !r.CampoCabecalhoVisivel(chave);
            if (cabecalhoFora && !comOcultos) return;
            var semValor = valor.Length == 0;
            var mostrado = semValor ? Preencher(falta) : valor;
            lista.Add(new ParagrafoPrevia(rotulo + " " + mostrado, EstiloPrevia.Rotulo, semValor ? falta : null, chave, valor,
                [new TrechoPrevia(rotulo + " "), new TrechoPrevia(mostrado, true, chave, semValor ? falta : null, valor) { Rico = r.Rico(chave, valor) }], i)
                { Grupo = GruposDespacho.Cabecalho, Oculto = cabecalhoFora });
        }

        for (var i = 0; i < m.Paragrafos.Count; i++)
        {
            var p = m.Paragrafos[i];
            switch (p.Papel)
            {
                case PapelParagrafo.Protocolo:
                    antesDoProtocolo = false;
                    // O título do cabeçalho ("INFORMAÇÕES GERAIS"), logo antes do protocolo, é do grupo do cabeçalho.
                    if (lista.Count > 0 && lista[^1] is { Estilo: EstiloPrevia.Titulo } tituloCabecalho && tituloCabecalho.Modelo == i - 1)
                    {
                        lista.RemoveAt(lista.Count - 1);
                        var cabecalhoFora = !r.CampoCabecalhoVisivel(ChaveTexto(i - 1));
                        if (!cabecalhoFora || comOcultos) lista.Add(TextoDoModelo(tituloCabecalho, r) with { Grupo = GruposDespacho.Cabecalho, Oculto = cabecalhoFora });
                    }
                    Rotulo(i, PreenchimentoDocx.RotuloProtocolo, r.Protocolo, FaltaProtocolo, "cabecalho:protocolo");
                    break;
                case PapelParagrafo.Requerente: Rotulo(i, PreenchimentoDocx.RotuloRequerente, r.Requerente, FaltaRequerente, "cabecalho:requerente"); break;
                case PapelParagrafo.Assunto: Rotulo(i, PreenchimentoDocx.RotuloAssunto, r.Assunto, FaltaAssunto, "cabecalho:assunto"); break;
                case PapelParagrafo.Destinatario:
                    // 2026-12-06: o destinatário é um grupo (aparece ou sai do despacho; texto no editor completo).
                    var destinatario = r.Destinatario ?? p.Texto;
                    var destinatarioFora = !r.GrupoVisivel(GruposDespacho.Destinatario);
                    if (destinatarioFora && !comOcultos) break;
                    lista.Add(new ParagrafoPrevia(destinatario, EstiloPrevia.Destinatario, null, "cabecalho:destinatario", destinatario,
                        [new TrechoPrevia(destinatario, false, "cabecalho:destinatario", null, destinatario) { Rico = r.Rico("cabecalho:destinatario", destinatario) }], i)
                        { Grupo = GruposDespacho.Destinatario, Oculto = destinatarioFora });
                    break;
                case PapelParagrafo.Grupo: Exigencias(lista, r, tx, i, primeiraVaga, comOcultos); break;
                case PapelParagrafo.Vaga:
                    // As vagas recebem as exigências e o fechamento (correção, já postos no lugar do grupo) ou o corpo da aprovação (na 1ª vaga).
                    if (r.Tipo == TipoDespacho.Aprovacao && !corpoPosto) CorpoAprovacao(lista, r, tx, i, comOcultos);
                    corpoPosto = true;
                    break;
                case PapelParagrafo.Data:
                    var corte = p.Texto.IndexOf(PreenchimentoDocx.MarcaData, StringComparison.Ordinal);
                    var antes = corte < 0 ? p.Texto : p.Texto[..corte];
                    var depois = corte < 0 ? "" : p.Texto[(corte + PreenchimentoDocx.MarcaData.Length)..];
                    var data = r.DataPorExtenso;
                    var semData = data.Length == 0;
                    var mostrada = semData ? Preencher(FaltaData) : data;
                    lista.Add(new ParagrafoPrevia(antes + mostrada + depois, EstiloPrevia.Data, semData ? FaltaData : null, "cabecalho:data", data,
                        [new TrechoPrevia(antes), new TrechoPrevia(mostrada, false, "cabecalho:data", semData ? FaltaData : null, data), new TrechoPrevia(depois)], i));
                    break;
                case PapelParagrafo.LinhaAssinatura:
                    depoisDaAssinatura = true;
                    lista.Add(new ParagrafoPrevia(p.Texto, EstiloPrevia.Assinatura, null, Modelo: i));
                    break;
                default:
                    var estilo = p.Texto.Trim().Length == 0 ? EstiloPrevia.Vazio
                        : depoisDaAssinatura ? EstiloPrevia.Assinatura
                        : antesDoProtocolo ? EstiloPrevia.Titulo : EstiloPrevia.Corpo;
                    lista.Add(new ParagrafoPrevia(p.Texto, estilo, null, Modelo: i));
                    break;
            }
        }
        return lista;
    }

    /// <summary>Um parágrafo fixo do modelo num grupo (2026-12-06): o texto dele vira um trecho editável (<see cref="ChaveTexto"/>), com o
    /// texto trocado e a formatação, se houver.</summary>
    internal static ParagrafoPrevia TextoDoModelo(ParagrafoPrevia p, RascunhoDespacho r)
    {
        if (p.Modelo < 0 || p.Texto.Trim().Length == 0) return p;
        var chave = ChaveTexto(p.Modelo);
        var valor = r.TextoDoModelo(p.Modelo) ?? p.Texto.Trim();
        var negrito = p.Trechos is { Count: > 0 } ts && ts.All(t => t.Negrito);
        return p with { Texto = valor, Chave = chave, Valor = valor,
            Trechos = [new TrechoPrevia(valor, negrito, chave, null, valor) { Rico = r.Rico(chave, valor), Original = p.Texto.Trim() }] };
    }

    static void Exigencias(List<ParagrafoPrevia> lista, RascunhoDespacho r, TextosFixos tx, int iGrupo, int iVaga, bool comOcultos)
    {
        var marcadas = r.Pendencias.Where(p => p.Incluida).ToList();
        // Com os ocultos (a prévia da tela), as exigências fora do despacho aparecem no lugar delas, apagadas e sem número.
        var mostradas = comOcultos ? r.Pendencias.ToList() : marcadas;
        if (marcadas.Count == 0) lista.Add(new ParagrafoPrevia(Preencher(FaltaExigencia), EstiloPrevia.Corpo, FaltaExigencia, Modelo: iVaga));
        var n = 0;
        foreach (var grupo in mostradas.Select(p => p.Grupo).Distinct(StringComparer.Ordinal))
        {
            var doGrupo = mostradas.Where(p => p.Grupo == grupo).ToList();
            var chaveGrupo = "grupo:" + grupo;
            var idTitulo = GruposDespacho.Titulo(grupo);
            var tituloFora = !doGrupo.Any(p => p.Incluida);
            if (grupo.Length == 0)
            {
                var falta = doGrupo[0].Rotulo + ": grupo";
                lista.Add(new ParagrafoPrevia(Preencher(falta), EstiloPrevia.Grupo, tituloFora ? null : falta, chaveGrupo, "",
                    [new TrechoPrevia(Preencher(falta), true, chaveGrupo, tituloFora ? null : falta, "")], iGrupo) { Grupo = idTitulo, Oculto = tituloFora });
            }
            else lista.Add(new ParagrafoPrevia(grupo, EstiloPrevia.Grupo, null, chaveGrupo, grupo,
                    [new TrechoPrevia(grupo, true, chaveGrupo, null, grupo) { Rico = r.Rico(chaveGrupo, grupo) }], iGrupo)
                { Grupo = idTitulo, Oculto = tituloFora });
            foreach (var p in doGrupo)
            {
                var chave = "exigencia:" + p.ItemId;
                var idGrupo = GruposDespacho.Exigencia(p.ItemId);
                var numero = p.Incluida ? MarcadorExigencia(++n, r.ExigenciasComBolinhas) : "";
                if (p.Texto.Length == 0)
                {
                    var falta = p.Rotulo + ": texto da exigência";
                    lista.Add(new ParagrafoPrevia(numero + Preencher(falta), EstiloPrevia.Corpo, p.Incluida ? falta : null, chave, "",
                        [new TrechoPrevia(numero, true), new TrechoPrevia(Preencher(falta), false, chave + ":texto", p.Incluida ? falta : null, "")], iVaga)
                        { Grupo = idGrupo, Oculto = !p.Incluida });
                    continue;
                }
                var e = Exigencia(p.Texto, p.Fundamento, r.Rico(chave + ":texto", p.Texto));
                var trechos = new List<TrechoPrevia> { new(numero, true), new(e.Texto, false, chave + ":texto", null, p.Texto) { Rico = e.Rico } };
                if (e.Fundamento.Length > 0) trechos.Add(new TrechoPrevia(e.Fundamento, false, chave + ":fundamento", null, p.Fundamento));
                lista.Add(new ParagrafoPrevia(numero + e.Texto + e.Fundamento, EstiloPrevia.Corpo, null, chave, p.Texto, trechos, iVaga)
                    { Grupo = idGrupo, Oculto = !p.Incluida });
            }
        }
        if (tx.Paragrafos.FirstOrDefault(p => p.Id == "fechamento") is { } f)
        {
            var id = GruposDespacho.Paragrafo(f.Id);
            var fora = !r.GrupoVisivel(id);
            if (fora && !comOcultos) return;
            var trechos = r.TrechosDoCorpo(f);
            lista.Add(new ParagrafoPrevia(string.Concat(trechos.Select(t => t.Texto)), EstiloPrevia.Corpo, null, Trechos: trechos, Modelo: iVaga)
                { Grupo = id, Oculto = fora });
        }
    }

    static void CorpoAprovacao(List<ParagrafoPrevia> lista, RascunhoDespacho r, TextosFixos tx, int iVaga, bool comOcultos)
    {
        var intervencao = r.TextoIntervencao;
        var areaOk = AreaValida(r.AreaTotal);
        foreach (var p in tx.Paragrafos)
        {
            var id = GruposDespacho.Paragrafo(p.Id);
            var fora = !r.GrupoVisivel(id);
            if (fora && !comOcultos) continue;
            string? falta = null;
            var trechos = new List<TrechoPrevia>();
            foreach (var trecho in r.TrechosDoCorpo(p))
            {
                if (trecho.Chave is not null) { trechos.Add(trecho); continue; }
                if (trecho.Texto == TextosFixos.LacunaIntervencao)
                {
                    var f = intervencao.Length == 0 ? FaltaIntervencao : null;
                    falta = f ?? falta;
                    trechos.Add(new TrechoPrevia(f is null ? intervencao : Preencher(f), false, ChaveIntervencao, f, intervencao));
                }
                else
                {
                    var f = areaOk ? null : FaltaArea;
                    falta = f ?? falta;
                    trechos.Add(new TrechoPrevia(f is null ? r.AreaTotal : Preencher(f), false, ChaveArea, f, r.AreaTotal) { Rico = f is null ? r.Rico(ChaveArea, r.AreaTotal) : null });
                }
            }
            lista.Add(new ParagrafoPrevia(string.Concat(trechos.Select(t => t.Texto)), EstiloPrevia.Corpo, falta, Trechos: trechos, Modelo: iVaga)
                { Grupo = id, Oculto = fora });
        }
    }
}
