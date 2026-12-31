using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Pmvni.Imoveis;

static class Html
{
    /// <summary>Escapa só o que o HTML e o XML exigem (os acentos ficam como estão: o documento é UTF-8).</summary>
    public static string E(string? s) => string.IsNullOrEmpty(s) ? "" : s.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;").Replace("\"", "&quot;").Replace("'", "&#39;");
}

/// <summary>O relatório cadastral e territorial de um imóvel em HTML A4, com o aspecto do relatório técnico de análise do kit: usa o CSS
/// oficial do modelo (o da revisão ativa de <see cref="Pmvni.Composicao.ModeloOficial"/>, sem alteração) e as mesmas peças — capa com a faixa de identificação e os quatro quadros, o bloco
/// LOCALIZAÇÃO NA BASE MUNICIPAL (o mapa do kit, com legenda, situação, observações e fonte) e a ficha em tabelas com os
/// grupos Identificação, Cadastro e entorno, Áreas e edificação e Zona e condicionantes, com as etiquetas. Depois vêm os quadros próprios
/// da consulta (confrontantes, geometria, cadastro completo, fontes e ressalvas), nas tabelas do mesmo modelo. Só o que a base mostra: sem
/// índices urbanísticos, sem documentos pessoais, com as ressalvas de método.</summary>
public static partial class RelatorioHtml
{
    static readonly CultureInfo Br = CultureInfo.GetCultureInfo("pt-BR");
    static string M2(double v) => v.ToString("N2", Br) + " m²";
    static string M(double v) => v.ToString("N2", Br) + " m";
    static string Pc(double v) => v.ToString("N1", Br) + "%";

    static readonly Lazy<string> cssOficial = new(() =>
    {
        // 2026-11-28: o mesmo arquivo do relatório de análise (revisão ativa do modelo oficial), não mais uma cópia presa à rev. 17.
        using var f = new MemoryStream(Pmvni.Composicao.ModeloOficial.LerArquivo("relatorio.css"), writable: false);
        using var l = new StreamReader(f, Encoding.UTF8);
        return l.ReadToEnd();
    });

    /// <summary>O CSS oficial do relatório do kit, byte a byte o da revisão ativa de <c>Pmvni.Composicao\ModeloOficial</c>.</summary>
    public static string CssOficial => cssOficial.Value;

    /// <summary>Complementos do CSS oficial para as consultas de imóveis. A impressão sempre usa a largura do A4,
    /// independentemente do tamanho da janela de visualização.</summary>
    static readonly string CssDaFolha = $$"""
        @page { size: A4; margin: 12mm 14mm 14mm; }
        .folha { width: 210mm; max-width: 100%; background: #fff; padding: 12mm 14mm; overflow-wrap: anywhere; }
        @media screen {
          html, body { background: transparent; }
          .folha {
            margin: 24px auto;
            --sombra-ampla: rgba(0,0,0,.16);
            --sombra-curta: rgba(0,0,0,.08);
            box-shadow: 0 0 0 1px rgba(0,0,0,.09), 0 2px 6px var(--sombra-curta), 0 8px 22px -4px var(--sombra-ampla);
          }
        }
        @media screen and (prefers-color-scheme: dark) {
          .folha { --sombra-ampla: rgba(0,0,0,.36); --sombra-curta: rgba(0,0,0,.18); }
        }
        @media screen and (forced-colors: active) {
          html, body { background: Canvas; }
          .folha { outline: 1px solid CanvasText; }
        }
        .cabp { display: block; width: 100%; height: auto; margin-bottom: 4mm; }
        .cabp, .sec, .bci-legenda, .folha table thead { break-after: avoid; }
        .sec, .ttl-row, .band, .ic, .confirm, .note, .rodape { break-inside: avoid; }
        .band .name { min-width: 0; padding: 5px 10px; }
        .band .proc { flex: none; }
        .ic > .lchip { vertical-align: 1px; margin-right: 5px; }
        .ic > .lchip + b { display: inline; }
        .ic > span { display: block; }
        .folha table :is(td,th), .rotulo-ilustrado { overflow-wrap: anywhere; }
        .folha .tb td.n, .folha .tb th.n { text-align: right; padding-inline: 4px; }
        .folha .tb td.n .lchip.fonte { display: block; width: fit-content; margin: 0 0 2px auto; }
        .folha .edificacoes :is(th,td) { padding-inline: 4px; }
        .folha .edificacoes td.n { font-size: 8.8pt; }
        .folha .edificacoes thead th { letter-spacing: normal; vertical-align: middle; }
        .edificacoes tbody tr:last-child:has(td[colspan="3"]) { break-before: avoid; }
        .rotulo-ilustrado {display:inline-grid;grid-template-columns:1.05em minmax(0,1fr);align-items:baseline;column-gap:.45em;max-width:100%;vertical-align:baseline}
        .folha .rotulo-ilustrado > span {font:inherit;color:inherit;letter-spacing:inherit}
        .rotulo-ilustrado .glifo-item {align-self:start;margin:.15em 0 0;}
        .glifo-item {width:1.05em;height:1.05em;display:inline-block;vertical-align:-.16em;margin-right:.45em;fill:none;stroke:var(--cor-glifo);stroke-width:1.8;stroke-linecap:round;stroke-linejoin:round;print-color-adjust:exact;}
        .lft th .glifo-item,.tb th .glifo-item {stroke:currentColor}
        .bci-bloco { color:#142d47; }
        .bci-legenda { display:flex; align-items:center; gap:12px; margin:2px 0 8px; font-size:8pt; }
        .bci-bloco:not(:has(td .bci-sinal)) > .bci-legenda { display: none; }
        .bci-legenda span { display:inline-flex; align-items:center; gap:4px; }
        .bci-sinal { display:inline-flex; justify-content:center; align-items:center; width:16px; height:16px; border-radius:50%; font: bold 12px/1 "Segoe UI Symbol",sans-serif; print-color-adjust:exact; }
        .bci-sim { color:#14633b; background:#dff2e6; } .bci-nao { color:#a82b30; background:#fbe4e4; }
        .bci-memorial > p { font-size: var(--texto-dado); line-height: 1.45; margin: 0 0 5px; orphans: 2; widows: 2; }
        .locblk { break-inside: auto; }
        .lmapa { break-inside: avoid; margin-top: 2px; }
        .lmapa .lmap { border-radius: 8px; }
        .lmapa .lleg { display: flex; flex-wrap: wrap; justify-content: center; gap: 2px 9px; margin: 4px 0 0; line-height: 1.2; }
        .lmapa .lleg span { gap: 4px; max-width: 100%; }
        .lmapa .lk { width: 12px; height: 8px; border-radius: 2px; }
        .lmapa .lk.zona { background: {{MapaSvg.FundoZona}}; border: 1px dashed {{MapaSvg.LimiteZona}}; }
        .lmapa .lk.dnit { background: rgba(242,150,40,.09); border: 1px dashed {{MapaSvg.BordaFaixa}}; }
        .lmapa .lk.lote { background: rgba(226,45,40,.10); }
        .lmapa .lk.app { background: rgba(120,186,240,.28); }
        .lmapa .lk.rio { height: 3px; }
        .locblk > .lside { display: grid; grid-template-columns: 1fr 1fr; gap: 1px 12px; margin-top: 6px; break-inside: avoid; }
        .locblk > .lside .src { grid-column: 1 / -1; margin-top: 2px; padding-top: 0; }
        .rodape { margin-top: 12px; border-top: .6pt solid var(--line); padding-top: 5px; display: flex; justify-content: space-between; gap: 6px; color: #637083; break-before: avoid; }
        @media screen and (max-width: 210mm) {
          .folha { margin: 12px auto; padding: 16px; }
          .tabela { overflow-x: auto; }
          .tabela > table { min-width: 580px; }
          .tabela > .edificacoes { min-width: 680px; }
          .ttl h1 { font-size: clamp(15pt,4vw,25pt); }
          .band .proc { font-size: 11pt; }
          .sec { flex-wrap: wrap; gap: 4px; }
          .folha .sec h2 { font-size: 14pt; }
        }
        @media screen and (max-width: 560px) {
          .ttl-row, .band, .rodape { flex-direction: column; align-items: stretch; gap: 6px; }
          .dates { flex-direction: row; border: 0; padding-left: 0; }
          .dates b { font-size: 10pt; }
          .band .proc { clip-path: none; padding-inline: 10px; text-align: center; }
          .info, .locblk > .lside { grid-template-columns: minmax(0,1fr); }
          .confirm, .note { display: grid; grid-template-columns: auto 1fr; gap: 6px; }
          .confirm em, .note em { display: none; }
          .confirm span:last-child, .note span:last-child { grid-column: 1 / -1; }
          .rf { grid-template-columns: minmax(0,1fr); gap: 2px; }
          .folha .lft td { padding-inline: 5px; }
        }
        @media print {
          html, body { background: #fff; }
          .folha { margin: 0; width: auto; padding: 0; box-shadow: none; }
          .lmapa .lmap { width: fit-content; max-width: 100%; margin: 0 auto; }
          .lmapa .lmap img { width: auto; max-width: 100%; max-height: 118mm; }
          .folha .lficha .lft td { padding-block: 3px; }
          .refs { break-after: avoid; }
          .refs .rf { padding-block: 3px; }
          .folha .refs .rf > * { font-size: 8.75pt; line-height: 1.32; }
          .demarcacao h1 { margin: 0; }
          .demarcacao .sec { margin: 8px 0 4px; }
          .demarcacao .rf { grid-template-columns: 30% minmax(0,1fr); padding-block: 3px; }
          .folha .demarcacao .rf > * { font-size: 8.75pt; }
          .demarcacao .lmapa .lmap img { max-height: 106mm; }
          .demarcacao .lficha .lft { margin-block: 4px; }
          .demarcacao .lficha + .rf { break-before: avoid; }
        }
        """;

    static StringBuilder Iniciar(string titulo, byte[]? brasao) =>
        new StringBuilder("<!DOCTYPE html><html lang=\"pt-BR\"><head><meta charset=\"utf-8\"><meta name=\"viewport\" content=\"width=device-width, initial-scale=1\"><title>")
            .Append(Html.E(titulo)).Append("</title><style>").Append(CssOficial).Append('\n').Append(CssDaFolha)
            .Append("</style></head><body><div class=\"folha\">").Append(Cabecalho(brasao));

    static void InserirMapa(StringBuilder s, string descricao, string imagem, IReadOnlyList<ItemLegenda>? legenda = null, string? alvo = null)
    {
        s.Append("<div class=\"lmapa\"><div class=\"lmap\"><img alt=\"").Append(Html.E(descricao))
            .Append("\" src=\"").Append(Html.E(imagem)).Append("\"></div>");
        if (legenda is { Count: > 0 })
        {
            s.Append("<div class=\"lleg\">");
            foreach (var item in legenda)
                s.Append($"<span><i class=\"lk {Html.E(item.Tipo)}\"></i>{Html.E(item.Tipo == "lote" && alvo is not null ? alvo : item.Texto)}</span>");
            s.Append("</div>");
        }
        s.Append("</div>");
    }

    public static string Gerar(BaseQgis b, AnaliseImovel a, byte[]? brasao, DateTimeOffset geradoEm, bool cotas = true, IReadOnlyDictionary<string, Dictionary<string, string>>? bci = null, string? avisoBci = null, IReadOnlyDictionary<string, string>? complemento = null, DateTime? leituraBciUtc = null)
    {
        var r = a.Registro;
        // 2026-12-07 (usuário): o BCI prevalece sobre o QGIS em todo o relatório (capa, mapa, ficha, quadros); o QGIS só preenche o que o
        // BCI não tem. E a projeção das edificações é uma conta só (recorte pelo lote), usada na capa, na ficha, no mapa e no quadro.
        var c = DadosBci.Consolidar(r, bci);
        var projecao = a.Edificacoes.Sum(e => e.AreaNoLote);
        var s = Iniciar("Relatório cadastral e territorial " + r.InscricaoMunicipal, brasao);

        var mapa = MapaLocalizacao.DaAnalise(b, a, new OpcoesMapa
        {
            Endereco = SemDocumentos(c.EnderecoCompleto),
            Proprietario = SemDocumentos(DadosBci.Texto(c.Contribuinte)).Trim(),
            Cotas = cotas,
            ManterEnquadramento = true,
        });

        var vinculoTexto = a.Vinculo switch
        {
            VinculoMapa.Confirmado => "Lote identificado na base pela inscrição municipal (um único polígono).",
            VinculoMapa.PelaEdificacao => "O polígono da edificação com esta inscrição está contido em um único lote da base. O vínculo é espacial e a identificação cadastral requer conferência.",
            VinculoMapa.Selecionado => "O relatório usa o polígono escolhido no Visualizador QGIS. A correspondência cadastral requer conferência.",
            VinculoMapa.MesmoTerreno => "Não há lote com esta inscrição; o desenho mostra o lote do mesmo terreno (mesmos distrito, setor, quadra e lote; outra unidade).",
            VinculoMapa.Ambiguo => $"Há {a.Lotes.Count} polígonos candidatos para esta inscrição: a identificação do lote não é segura.",
            VinculoMapa.InscricaoAnterior => $"Não há lote com esta inscrição; o desenho mostra o lote da inscrição anterior deste imóvel ({r.Campo("inscricao_municipal_anterior")}). Confira a identificação.",
            _ when TextosConsulta.Baixada(r) => "Inscrição baixada no cadastro (cancelada, unificada ou desmembrada): não tem lote no desenho atual da base.",
            _ => "Nenhum lote desenhado na base com esta inscrição.",
        };
        var zonaTexto = a.Lote is null ? "Sem lote no mapa"
            : a.Zoneamento is { Zona.Length: > 0 } unica ? "Zona " + unica.Zona
            : a.Zoneamento?.Motivo ?? "Zona a conferir";

        // ── capa ──
        s.Append("<div class=\"cover\"><div class=\"ttl-row\"><div class=\"ttl\"><span class=\"vbar\"></span><h1>RELATÓRIO CADASTRAL<br>E TERRITORIAL</h1></div>");
        s.Append($"<div class=\"dates\"><div><span>CONSULTA</span><b>{geradoEm.ToString("dd/MM/yyyy", Br)}</b></div><div><span>BASE LIDA EM</span><b>{b.LidaEm.ToString("dd/MM/yyyy", Br)}</b></div></div></div>");
        s.Append($"<div class=\"band\"><div class=\"proc\">INSCRIÇÃO {Html.E(r.InscricaoMunicipal)}</div><div class=\"name\">{Html.E(SemDocumentos(DadosBci.Texto(c.Contribuinte)).ToUpper(Br))}</div></div>");
        s.Append("<div class=\"info\">");
        Quadro(s, c.Endereco is null ? "y" : "g", "LOCALIZAÇÃO", c.Endereco ?? "Endereço não informado", DadosBci.Texto(c.Bairro));
        Quadro(s, c.Utilizacao is null ? "y" : "g", "CARACTERIZAÇÃO", c.Utilizacao ?? "Utilização não informada",
            Juntar(DadosBci.Texto(c.Ocupacao), projecao > 0 ? "edificação na base: " + M2(projecao) : null));
        Quadro(s, c.Situacao is null ? "y" : "g", "CADASTRO IMOBILIÁRIO", c.Situacao ?? "Situação não informada",
            Juntar(r.Campo("inscricao_reduzida") is { } red ? "inscrição reduzida " + red : null, r.Campo("matricula") is { } mat ? "matrícula " + mat : null));
        Quadro(s, a.Conclusivo && a.Zoneamento is { Zona.Length: > 0 } ? "g" : "y", "SITUAÇÃO TERRITORIAL", zonaTexto, a.PerimetroUrbano);
        s.Append("</div>");
        s.Append($"<div class=\"confirm\"><span class=\"bang\">!</span><b>PONTOS A CONFIRMAR</b><em></em><span>{Html.E(a.Conclusivo
            ? "Identidade do lote nos documentos • Área e matrícula • Data da base"
            : TextosConsulta.Rotulo(a.Vinculo) + ": zona, APP e confrontantes só como informação • Área e matrícula • Data da base")}</span></div></div>");

        // ── localização na base municipal ──
        s.Append("<div class=\"locblk\"><div class=\"sec\"><div><h2>LOCALIZAÇÃO NA BASE MUNICIPAL</h2><p>Conferência do cadastro com a base cartográfica do município.</p></div>");
        s.Append($"<span class=\"pill {(a.Conclusivo ? "g" : a.Lote is null ? "r" : "a")}\"><i></i>{Html.E(TextosConsulta.Rotulo(a.Vinculo).ToUpper(Br))}</span></div>");
        if (mapa is not null)
        {
            InserirMapa(s, "Mapa de localização do lote na base municipal", mapa.SvgUri(), mapa.Legenda);
            s.Append("<div class=\"lside\"><div>");
            s.Append($"<div class=\"lbl\">SITUAÇÃO DO LOTE NA BASE</div><p>{Html.E(vinculoTexto)}{(a.Conclusivo ? "" : " Zona, APP e confrontantes ficam só como informação.")}</p></div>");
            s.Append("<div><div class=\"lbl\">OBSERVAÇÕES DA CONSULTA</div>");
            s.Append("<p>Distâncias medidas até o eixo do curso d'água e da rodovia, não até a margem. A edificação é a projeção desenhada na base, não a área construída.</p></div>");
            s.Append($"<div class=\"src\">FONTE: Base municipal: {Html.E(string.Join(", ", mapa.Camadas))}; cadastro imobiliário vigente; {Html.E(MapaLocalizacao.Crs)}.</div></div>");
        }
        else
        {
            var motivo = b[Camada.Lotes] is null ? "A camada de lotes do QGIS está indisponível." : vinculoTexto;
            s.Append($"<div class=\"note\"><span class=\"bang\">!</span><b>SEM MAPA</b><em></em><span>{Html.E(motivo)} Confirme a inscrição e a localização antes de realizar os cruzamentos geográficos.</span></div>");
        }
        Ficha(s, DadosDaFicha(a, mapa, c));
        if (avisoBci is not null) Fonte(s, "Consulta ao BCI", avisoBci);
        s.Append("</div>");
        var camposUsados = EdificacoesExistentes(s, b, a, bci, c);
        CadastroBci(s, bci, complemento, camposUsados);

        // ── cadastro completo ──
        // 2026-12-07 (usuário): só os campos que a ficha acima ainda não consolidou (contribuinte, endereço, situação, uso, ocupação e
        // área da unidade já saíram com o BCI por cima); documentos pessoais omitidos.
        s.Append("<section class=\"bci-bloco\">");
        Secao(s, "CADASTRO IMOBILIÁRIO - QGIS", "Demais campos preenchidos do registro vigente; os já consolidados na ficha ficam de fora (documentos pessoais omitidos).");
        static string Grupo(string k) => k switch {
            "logradouro" or "tipo_do_logradouro" or "codigo_logradouro" or "bairro" or "codigo_bairro" or "cep" or "complemento" or "complemento_auxiliar" or "municipio" or "n_metrico" or "loteamento" => "Endereço",
            "nome_do_contribuinte" or "vinculos" or "status_cruzamento_pessoas" or "quantidade_correspondencias_pessoas" or "naturezas_juridicas_encontradas" or "tipos_encontrados" or "nomes_razoes_encontrados" => "Contribuinte e vínculos",
            "regime_tributario" or "simples_nacional" => "Tributação",
            "ocupacao" or "ultilizacao_do_imovel" or "situacao_do_terreno" or "estado_de_conservacao" or "area_unidade_m2" or "area_da_unidade" => "Características do imóvel",
            _ => "Identificação cadastral" };
        var campos = r.Campos.Where(p => !string.IsNullOrWhiteSpace(p.Value) && !Cadastro.Ocultas.Contains(p.Key) && !JaNaFicha.Contains(p.Key)).ToLookup(p => Grupo(p.Key));
        if (campos.Count == 0) Fonte(s, "Cadastro", "Sem outros campos preenchidos para exibir.");
        foreach (var grupo in new[] { "Identificação cadastral", "Endereço", "Contribuinte e vínculos", "Características do imóvel", "Tributação" })
        {
            if (!campos.Contains(grupo)) continue;
            s.Append($"<table class=\"lft cadastro-linhas\"><colgroup><col style=\"width:32%\"><col></colgroup><thead><tr><th colspan=\"2\"><i class=\"lchip fonte\">QGIS</i>{RotuloIlustrado(grupo)}</th></tr></thead><tbody>");
            foreach (var (k, v) in campos[grupo])
                s.Append($"<tr><td class='lfl'>{RotuloIlustrado(Cadastro.RotuloDe(k))}</td><td class='lfv'><b>{Html.E(SemDocumentos(v))}</b></td></tr>");
            s.Append("</tbody></table>");
        }
        s.Append("</section>");
        if (r.Campo("status_cruzamento_pessoas") is "AMBIGUA")
            s.Append("<div class=\"note\"><span class=\"bang\">!</span><b>VÍNCULO AMBÍGUO</b><em></em><span>O vínculo com a tabela Pessoas é ambíguo (mais de uma pessoa candidata pelo par código e documento): nenhuma foi escolhida.</span></div>");
        Secao(s, "MOBILIDADE URBANA", $"Inscrição {r.InscricaoMunicipal} · {SemDocumentos(c.EnderecoCompleto)} · SQLink PMU: só o trecho da via (e a calçada) em que o imóvel faz frente.");
        var via = DadosBci.DoBci(c.Endereco)
            ? DadosBci.Texto(c.Endereco).Split(',', 2)[0].Trim()
            : string.Join(" ", new[] { r.Campo("tipo_do_logradouro"), r.Campo("logradouro") }.Where(x => !string.IsNullOrWhiteSpace(x)));
        // 2026-12-07 (usuário): o caminho A (testada) devolve UM trecho de via e UMA calçada; os demais IDs da mesma via achados ao longo da
        // testada saem só listados. O caminho B (nome da via) só roda quando o A não achou nada, e nunca acrescenta um segundo trecho.
        var frente = b.Mobilidade.FrenteNaTestada(b, a, via, aceitarInscricaoAnterior: true);
        var locais = frente.Registros;
        if (frente.Conflitos.Count > 0)
            Fonte(s, "SQLink PMU", "Atributos divergentes para o mesmo trecho. Confira a base antes de usar os dados de " +
                string.Join(", ", frente.Conflitos) + ".");
        if (locais.Count > 0)
        {
            if (a.Vinculo == VinculoMapa.InscricaoAnterior)
            {
                var ids = locais.Where(t => t.Tabela == "Via").Select(t => t.Id).Distinct().Order().ToArray();
                Fonte(s, "Referência SQLink", (ids.Length > 0 ? $"Trecho(s) {string.Join(", ", ids)}. " : "") +
                    "Trecho localizado pela geometria da inscrição anterior. Correspondência com o lote atual pendente de confirmação.");
            }
            QuadrosPmu(s, locais);
            if (frente.OutrosTrechos.Count > 0)
                Fonte(s, "Outros trechos da via", $"{frente.OutrosTrechos.Count} registro(s) da mesma via também encostado(s) na testada, sem quadro (o quadro é o do trecho de maior frente). " +
                    MobilidadePmu.ListarIds(frente.OutrosTrechos) + ".");
        }
        else if (frente.Conflitos.Count == 0)
        {
            var referencia = b.Mobilidade.ReferenciaDoLogradouro(a.Lote, via);
            if (!referencia.Vazia)
            {
                Fonte(s, "Referência por logradouro", via + ". " + MobilidadePmu.GranularidadeLote +
                    (referencia.Distancia is {} d ? $" Trecho de via mais próximo a {M(d)} do lote."
                        : referencia.Proximos.Count == 0 ? " Nenhum trecho desta via no SQLink a até 40 m do lote." : ""));
                if (referencia.Proximos.Count > 0) QuadrosPmu(s, referencia.Proximos);
                if (referencia.Outros.Count > 0)
                    Fonte(s, "Outros trechos da via", $"{referencia.Outros.Count} registro(s) da mesma via no SQLink, sem quadro. " +
                        MobilidadePmu.ListarIds(referencia.Outros) + ".");
            }
            else Fonte(s, "SQLink PMU", b.Mobilidade.TemDadosViarios
                ? "Sem trecho georreferenciado confirmado para esta frente e sem correspondência inequívoca pelo nome da via."
                : "Dados de vias e calçadas indisponíveis na base consultada.");
        }
        MemorialBci(s, complemento);

        // ── confrontantes e frente ──
        if (a.Lote is not null)
        {
            Secao(s, "CONFRONTANTES, FRENTE E DIVISAS", "Lotes a menos de 0,5 m do lote consultado, com a divisa comum; a direção é vista do centro do lote. Logradouros a até 40 m (eixo).");
            s.Append("<div class=\"tabela\"><table class=\"tb\"><colgroup><col style=\"width:8%\"><col style=\"width:14%\"><col><col style=\"width:14%\"></colgroup><thead><tr><th>Nº</th><th>LADO</th><th>CONFRONTANTE (INSCRIÇÃO • ENDEREÇO NO CADASTRO)</th><th class=\"n\">DIVISA</th></tr></thead><tbody>");
            var z = false;
            string Tr() => (z = !z) ? "<tr>" : "<tr class=\"z\">";
            foreach (var f in a.Frentes)
                s.Append($"{Tr()}<td>—</td><td>Frente estimada</td><td>{Html.E(f.Logradouro)} (eixo a {M(f.Distancia)})</td><td class=\"n\">{(f.Testada >= 0.5 ? M(f.Testada) : "—")}</td></tr>");
            foreach (var cf in a.Confrontantes)
                s.Append($"{Tr()}<td>{cf.Numero}</td><td>{Html.E(cf.Direcao)}</td><td>{Html.E(Juntar(cf.Inscricao ?? "sem inscrição no desenho", cf.Endereco, cf.Situacao is { Length: > 0 } st && st != "Ativo" ? st : null))}</td><td class=\"n\">{M(cf.Divisa)}</td></tr>");
            if (a.Frentes.Count == 0 && a.Confrontantes.Count == 0) s.Append("<tr><td colspan=\"4\">Sem divisa ou frente identificada nas feições consultadas.</td></tr>");
            s.Append("</tbody></table></div>");
        }

        // ── geometria ──
        if (a.Lote is { } geo)
        {
            var coords = geo.NumGeometries == 1 && geo.GetGeometryN(0) is NetTopologySuite.Geometries.Polygon p ? p.ExteriorRing.Coordinates[..^1] : null;
            Secao(s, "GEOMETRIA DO LOTE", $"Coordenadas SIRGAS 2000 / UTM 24S. Área calculada {M2(geo.Area)}; perímetro {M(geo.Length)}; {(coords?.Length.ToString(Br) ?? geo.NumPoints.ToString(Br))} vértices.");
            if (coords is { Length: <= 40 })
            {
                s.Append("<div class=\"tabela\"><table class=\"tb\"><thead><tr><th>VÉRTICE</th><th class=\"n\">E (m)</th><th class=\"n\">N (m)</th><th class=\"n\">LADO ATÉ O SEGUINTE</th></tr></thead><tbody>");
                for (var i = 0; i < coords.Length; i++)
                {
                    var prox = coords[(i + 1) % coords.Length];
                    s.Append($"<tr{(i % 2 == 1 ? " class=\"z\"" : "")}><td>V{i + 1}</td><td class=\"n\">{coords[i].X.ToString("N2", Br)}</td><td class=\"n\">{coords[i].Y.ToString("N2", Br)}</td><td class=\"n\">{M(coords[i].Distance(prox))}</td></tr>");
                }
                s.Append("</tbody></table></div>");
            }
        }

        if (a.UnidadesDoTerreno.Count > 0)
        {
            Secao(s, "OUTRAS UNIDADES DO MESMO TERRENO", "Registros vigentes com os mesmos distrito, setor, quadra e lote.");
            s.Append("<div class=\"tabela\"><table class=\"tb\"><colgroup><col style=\"width:22%\"><col><col style=\"width:18%\"></colgroup><thead><tr><th>INSCRIÇÃO</th><th>ENDEREÇO</th><th>SITUAÇÃO</th></tr></thead><tbody>");
            var n = 0;
            foreach (var u in a.UnidadesDoTerreno.OrderBy(u => u.InscricaoMunicipal, StringComparer.Ordinal)) s.Append($"<tr{(n++ % 2 == 1 ? " class=\"z\"" : "")}><td>{Html.E(u.InscricaoMunicipal)}</td><td>{Html.E(u.Endereco)}</td><td>{Html.E(u.Situacao)}</td></tr>");
            s.Append("</tbody></table></div>");
        }

        // ── fontes e ressalvas ──
        s.Append("<div class=\"endblk\">");
        Secao(s, "FONTES E REFERÊNCIAS", "Arquivos da base municipal consultados e o método da ligação.");
        s.Append("<div class=\"refs\">");
        var cadastro = new StringBuilder($"{Path.GetFileName(b.Cadastro.Arquivo)} ({b.Cadastro.Origem}, só registros vigentes), linha de origem {r.LinhaFonte}.");
        foreach (var f in b.Cadastro.Fontes) cadastro.Append($" Fonte {f.Arquivo}{(f.ImportadoEmUtc is { } im ? ", importada em " + im : "")}.");
        Fonte(s, "Cadastro", cadastro.ToString());
        if (bci is { Count: > 0 })
            Fonte(s, "GPI", leituraBciUtc is { } data
                ? $"Ficha do Contribuinte lida em {data.ToLocalTime().ToString("dd/MM/yyyy HH:mm", Br)}. Os dados do BCI prevalecem sobre o cadastro do QGIS."
                : "Ficha do Contribuinte. Os dados do BCI prevalecem sobre o cadastro do QGIS.");
        if (b.Mobilidade.TemDadosViarios)
            Fonte(s, "SQLink PMU", "Levantamento de mobilidade da base QGIS. Na falta de vínculo pela testada, os dados por logradouro são apenas referenciais.");
        foreach (var cam0 in Enum.GetValues<Camada>())
            if (b[cam0] is { } cam) Fonte(s, FontesQgis.Rotulo(cam0), $"{cam.Fonte.Relativo} ({cam.Feicoes.Count.ToString("N0", Br)} feições, arquivo de {cam.Fonte.ModificadoUtc.ToLocalTime().ToString("dd/MM/yyyy", Br)})." +
                (cam.CoberturaIncompleta ? " Cobertura incompleta. Confira na fonte." : ""));
        if (a.NaoConsultadas.Count > 0) Fonte(s, "Não consultadas", $"Camadas indisponíveis: {string.Join(", ", a.NaoConsultadas)}.");
        if (mapa is not null) Fonte(s, "Ligação com o desenho", TextosConsulta.Rotulo(a.Vinculo) + ".");
        if (mapa is not null && b[Camada.HidroApp] is not null)
            Fonte(s, "Cursos d'água", "Geometria municipal (Hidro_app, eixo)." +
                (b[Camada.CursosAgerh] is not null ? " Nome pela camada AGERH/GEOBASES quando um trecho está a até 60 m." : ""));
        if (mapa is not null)
            Fonte(s, "Mapa", "Mesmo desenho do mapa de localização do relatório técnico de análise (kit PMVNI): zonas, lotes, edificações, ruas, APP indicada na base e referência estimada de 40 m a partir do eixo cadastrado da BR-262. Confirmar a faixa de domínio do trecho com o DNIT.");
        s.Append("</div>");
        Secao(s, "RESSALVAS", "Alcance desta consulta.");
        s.Append("<div class=\"concl\">Relatório de consulta à base municipal: não substitui matrícula, BCI, levantamento topográfico nem análise de projeto. " +
            "A ausência de uma feição na camada não prova a ausência da restrição no terreno. " +
            CondicionantesTerritoriais.Ressalva + " Os índices urbanísticos dependem da norma vigente.</div></div>");
        s.Append($"<div class=\"rodape\"><span>INSCRIÇÃO {Html.E(r.InscricaoMunicipal)}  •  {geradoEm.ToString("dd/MM/yyyy HH:mm", Br)}</span><span>EDITOR DE RELATÓRIOS PMVNI  •  CONSULTA DE IMÓVEIS</span></div>");
        s.Append("</div></body></html>");
        return s.ToString();
    }

    public static string GerarVia(string nome, string mapa, IReadOnlyList<MobilidadePmu.Registro> registros, byte[]? brasao, string origemSelecao = "Eixo cadastral QGIS", TrechoLogradouro? trecho = null)
    {
        var s = Iniciar("Relatório do logradouro", brasao);
        s.Append("<div class='cover'><div class='ttl'><h1>RELATÓRIO DO LOGRADOURO</h1></div><div class='band'><div class='name'>")
            .Append(Html.E(nome)).Append("</div></div></div>");
        var temMapa = !string.IsNullOrWhiteSpace(mapa);
        Secao(s, "LOCALIZAÇÃO NA BASE MUNICIPAL", temMapa ? origemSelecao + " · Destaque em vermelho no mapa." : origemSelecao);
        if (temMapa) InserirMapa(s, "Feição selecionada no mapa", mapa);
        else Fonte(s, "Mapa", "Imagem do trecho indisponível.");
        if (trecho is not null)
        {
            Secao(s, "EIXO CADASTRAL QGIS", "Camada de logradouros da base municipal.");
            foreach (var linha in trecho.DadosCadastrais()) Fonte(s, linha.Rotulo, linha.Valor);
        }
        Secao(s, "MOBILIDADE URBANA", "SQLink · Trecho selecionado no mapa.");
        if (trecho is not null)
        {
            Fonte(s, "Logradouro no SQLink", trecho.NomeSQLink);
            if (trecho.IdSQLink.Length > 0) Fonte(s, "ID do trecho SQLink", trecho.IdSQLink);
        }
        if (registros.Count == 0) Fonte(s, "SQLink PMU", "Sem correspondência espacial para o trecho.");
        QuadrosPmu(s, registros);
        return s.Append("</div></body></html>").ToString();
    }

    public static string GerarLoteSemCadastro(BaseQgis b, FichaLote ficha, byte[] brasao, bool cotas) =>
        GerarTerritorial(b, ficha, brasao, cotas, bciIndisponivel: false);

    /// <summary>Opção explícita quando a conferência do BCI falhou. Não usa campos parciais nem a ficha sobreposta pelo GPI.</summary>
    public static string GerarLoteSemBci(BaseQgis b, FichaLote ficha, byte[] brasao, bool cotas) =>
        GerarTerritorial(b, ficha, brasao, cotas, bciIndisponivel: true);

    static string GerarTerritorial(BaseQgis b, FichaLote ficha, byte[] brasao, bool cotas, bool bciIndisponivel)
    {
        var lote = ficha.LoteSelecionado ?? throw new InvalidOperationException("Selecione um lote do mapa.");
        if (!ficha.PodeGerarRelatorio) throw new InvalidOperationException("Confira a correspondência entre o cadastro e o terreno.");
        var mapa = MapaLocalizacao.Gerar(b, lote.Geometria!, [lote], new OpcoesMapa { ComDonos = false, Cotas = cotas, ManterEnquadramento = true });
        var s = Iniciar("Relatório territorial do lote", brasao);
        s.Append("<h1>Relatório territorial do lote</h1>");
        Secao(s, "LOTE SELECIONADO NO MAPA", bciIndisponivel
            ? "Somente dados territoriais da base QGIS. O BCI completo não foi confirmado no GPI. Este documento não substitui o relatório cadastral."
            : "Sem registro cadastral associado à seleção. Os dados territoriais são da base QGIS.");
        if (mapa.Inscricao.Length > 0) Fonte(s, "Inscrição no desenho", Inscricoes.Formatar(mapa.Inscricao));
        if (ficha.Edificacao && ficha.InscricaoFormatada.Length > 0) Fonte(s, "Inscrição da edificação", ficha.InscricaoFormatada);
        InserirMapa(s, "Localização do lote selecionado", mapa.SvgUri(), mapa.Legenda, "Lote selecionado");
        var origem = ficha.Edificacao || bciIndisponivel ? FichaVisor.Montar(b, b.PosicaoDoLote(lote)) : ficha;
        if (origem is null || !ReferenceEquals(origem.LoteSelecionado, lote))
            throw new InvalidOperationException("O lote não está mais na base atual. Selecione-o novamente.");
        var dados = origem.Linhas.Where(l => !bciIndisponivel || l.Rotulo != "Cadastro")
            .Where(l => l.Rotulo is "Quadra e lote" or "Quadra" or "Lote" or "Área do terreno" or "Loteamento" or "Testada" or "Edificações (projeção)" or "Cadastro" || l.Rotulo.StartsWith("SQLink"))
            .Select(l => new DadoLocalizacao(MapaLocalizacao.GrupoId, l.Rotulo, l.Valor)).ToList();
        dados.AddRange(mapa.Dados.Where(d => d.Grupo == MapaLocalizacao.GrupoZona));
        Ficha(s, dados);
        Fonte(s, "Alcance", CondicionantesTerritoriais.Ressalva);
        Fonte(s, "Camadas consultadas", string.Join(", ", mapa.Camadas));
        return s.Append("</div></body></html>").ToString();
    }

    public static string GerarTerreno(BaseQgis b, IndicacaoTerreno terreno, byte[] brasao)
    {
        var mapa = IndicacaoNoMapa.Gerar(b, terreno, new OpcoesMapa { ComDonos = false, Quadro = CamposDoQuadro.Zoneamento }, null);
        var poligono = IndicacaoNoMapa.Poligono(terreno.Vertices, out var motivo)
            ?? throw new InvalidDataException(motivo);
        var s = Iniciar("Relatório de terreno demarcado", brasao);
        s.Append("<section class=\"demarcacao\"><h1>Relatório de terreno demarcado</h1>");
        Secao(s, "DEMARCAÇÃO NO MAPA", "Medidas calculadas a partir dos limites traçados no Visualizador QGIS.");
        Fonte(s, "Área desenhada", M2(poligono.Area));
        Fonte(s, "Perímetro desenhado", M(poligono.Length));
        var ponto = poligono.InteriorPoint;
        Fonte(s, "Ponto interior da demarcação", $"E {ponto.X.ToString("N2", Br)} m · N {ponto.Y.ToString("N2", Br)} m · {MapaLocalizacao.Crs}.");
        InserirMapa(s, "Localização do terreno demarcado", mapa.SvgUri(), mapa.Legenda, "Terreno demarcado");
        var dados = new List<DadoLocalizacao>();
        void Incluir(string rotulo, string valor)
        {
            if (!string.IsNullOrWhiteSpace(valor)) dados.Add(new(MapaLocalizacao.GrupoZona, rotulo, valor));
        }
        if (mapa.Camadas.Count > 0)
            dados.AddRange(mapa.Dados.Where(d => d.Grupo == MapaLocalizacao.GrupoZona));
        Incluir("Quadra", mapa.Quadra);
        Incluir("Loteamento", mapa.Loteamento);
        if (mapa.Edificacoes > 0) Incluir("Edificações no mapa", mapa.Edificacoes.ToString(Br));
        Incluir("Vias no entorno", string.Join(" · ", mapa.Ruas.Select(MapaLocalizacao.NomeRua).Distinct()));
        if (dados.Count > 0)
        {
            Secao(s, "REFERÊNCIAS TERRITORIAIS", "Cruzamentos da demarcação com as camadas disponíveis.");
            Ficha(s, dados);
        }
        Fonte(s, "Camadas consultadas", mapa.Camadas.Count > 0 ? string.Join(", ", mapa.Camadas) : "Nenhuma camada disponível. Somente a demarcação foi medida.");
        Fonte(s, "Alcance", CondicionantesTerritoriais.Ressalva);
        return s.Append("</section></div></body></html>").ToString();
    }

    /// <summary>Brasão, órgão e as três faixas no corpo da primeira página.</summary>
    static string Cabecalho(byte[]? brasao)
    {
        const int wd = 688, hd = 64;
        string F(double v) => v.ToString("0.##", CultureInfo.InvariantCulture);
        var logo = brasao is { Length: > 0 }
            ? $"<image href=\"data:image/png;base64,{Convert.ToBase64String(brasao)}\" x=\"0\" y=\"2\" width=\"160\" height=\"52.2\"/><line x1=\"172\" y1=\"8\" x2=\"172\" y2=\"48\" stroke=\"#DDE4EB\" stroke-width=\"1\"/>"
            : "";
        return $"<svg class=\"cabp\" xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 {wd} {hd}\" role=\"img\" aria-label=\"Prefeitura Municipal de Venda Nova do Imigrante — Secretaria Municipal de Obras\">{logo}" +
            $"<text x=\"{wd}\" y=\"26\" text-anchor=\"end\" font-family=\"Verdana\" font-weight=\"bold\" font-size=\"14\" style=\"fill:#1D3D5E\">SECRETARIA MUNICIPAL DE OBRAS</text>" +
            $"<text x=\"{wd}\" y=\"41\" text-anchor=\"end\" font-family=\"Verdana\" font-size=\"9.8\" style=\"fill:#637083\">CONSULTA CADASTRAL E TERRITORIAL</text>" +
            $"<rect x=\"0\" y=\"{hd - 4}\" width=\"{F(wd * .48)}\" height=\"3.5\" fill=\"#2470B3\"/><rect x=\"{F(wd * .48)}\" y=\"{hd - 4}\" width=\"{F(wd * .28)}\" height=\"3.5\" fill=\"#2F9E62\"/><rect x=\"{F(wd * .76)}\" y=\"{hd - 4}\" width=\"{F(wd * .24)}\" height=\"3.5\" fill=\"#F2C43D\"/></svg>";
    }

    public static IEnumerable<LinhaFicha> MedidasBci(IReadOnlyDictionary<string, Dictionary<string, string>>? dados)
    {
        if (dados is null) yield break;
        foreach (var campo in dados.Values.SelectMany(aba => aba))
        {
            var rotulo = ChaveDoCampoBci(campo.Key) switch
            {
                "AREA DO TERRENO" => "Área do terreno",
                "TESTADA DO IMOVEL" => "Testada",
                "AREA DA UNIDADE" => "Área da unidade",
                "AREA TOTAL DA EDIFICACAO" => "Área construída",
                _ => null
            };
            if (rotulo is not null && decimal.TryParse(campo.Value, NumberStyles.Number, Br, out var valor))
                yield return new(rotulo, "(BCI) " + valor.ToString("N2", Br) + (rotulo == "Testada" ? " m" : " m²"));
        }
    }

    /// <summary>Os quadros do SQLink: um por tema linear (via, redes da via, calçada), com o ID do trecho na primeira linha, e UMA tabela só
    /// para os pontos (placas e pontos de ônibus), uma linha por ponto (2026-12-07, usuário: antes cada ponto ganhava título e tabela).</summary>
    static void QuadrosPmu(StringBuilder s, IReadOnlyList<MobilidadePmu.Registro> registros)
    {
        var grupos = new Dictionary<string,List<(string Campo,string Valor)>>();
        void Adicionar(string grupo,string campo,string valor)
        {
            if (!grupos.TryGetValue(grupo,out var linhas)) grupos[grupo]=linhas=[];
            if (!linhas.Contains((campo,valor))) linhas.Add((campo,valor));
        }
        const string pontos = "Sinalização e pontos de ônibus no trecho";
        foreach(var registro in registros.DistinctBy(r=>r.Id.Length>0 ? (r.Tabela,r.Id) : (r.Tabela,r.GetHashCode().ToString())))
        {
            var atributos=registro.Atributos;
            var id=registro.Id.Length>0 ? $"ID {registro.Id}" : "sem ID";
            if(registro.Tabela=="Sinalização viária" && atributos.TryGetValue("Placa",out var descricao))
            {
                var codigo=atributos.GetValueOrDefault("Código cadastrado","");
                var tipo=codigo=="R-34" ? "Placa cicloviária" : "Placa";
                Adicionar(pontos,$"{tipo} {codigo}".Trim()+$" · {id}",string.Join(" · ",new[]{descricao,atributos.GetValueOrDefault("Tipo de Sinalização"),atributos.GetValueOrDefault("Tipo de Placa")}.Where(x=>!string.IsNullOrWhiteSpace(x))));
                continue;
            }
            if(registro.Tabela is not ("Via" or "Calçada"))
            {
                Adicionar(pontos,$"{registro.Tabela} · {id}",string.Join(" · ",atributos.Where(p=>!string.IsNullOrWhiteSpace(p.Value)).Select(p=>$"{p.Key.TrimEnd('?')}: {p.Value}")));
                continue;
            }
            Adicionar(registro.Tabela=="Via" ? "Características da via" : "Calçada e acessibilidade","ID SQLink",registro.Id.Length>0 ? registro.Id : "sem ID");
            foreach(var (campo,valor) in atributos)
            {
                var grupo=registro.Tabela switch {
                    "Via" when campo.StartsWith("Existência") || campo.Contains("sanitário") || campo.Contains("potável") || campo.Contains("Gás") => "Redes e serviços da via",
                    "Via" => "Características da via",
                    _ => "Calçada e acessibilidade" };
                Adicionar(grupo,campo.TrimEnd('?'),valor);
            }
        }
        foreach(var (titulo,linhas) in grupos)
        {
            s.Append($"<table class='lft bci-pares'><colgroup><col style='width:32%'><col></colgroup><thead><tr><th colspan='2'><i class='lchip fonte'>SQLink</i>{RotuloIlustrado(titulo)}</th></tr></thead><tbody>");
            foreach(var campo in linhas.GroupBy(x=>x.Campo))
            {
                var valor=string.Join(" / ",campo.Select(x=>x.Valor));
                var conteudo=valor switch {
                    "Sim" => "<span class='bci-sinal bci-sim' aria-label='Sim' title='Sim'>✓</span>",
                    "Não" => "<span class='bci-sinal bci-nao' aria-label='Não' title='Não'>✕</span>",
                    _=>"<b>"+Html.E(valor)+"</b>" };
                s.Append($"<tr><td class='lfl'>{RotuloIlustrado(campo.Key)}</td><td class='lfv'>{conteudo}</td></tr>");
            }
            s.Append("</tbody></table>");
        }
    }

    static bool Preenchido(string valor) => !string.IsNullOrWhiteSpace(valor) &&
        valor is not ("Sem preenchimento" or "Opção marcada sem descrição" or "on" or "off");

    // 2026-12-07 (usuário): o GPI grava os rótulos sem acento ("TIPO DE CONSTRUCAO", "ULTILIZACAO DO IMOVEL"); a troca era por trecho
    // e cobria poucas palavras, e saíam "Fator localizacao", "Instalacao sanitaria", "Isento iptu". Agora é palavra a palavra.
    static readonly Dictionary<string, string> PalavrasBci = new(StringComparer.Ordinal)
    {
        ["agua"] = "água", ["area"] = "área", ["areas"] = "áreas", ["atuacao"] = "atuação", ["automatico"] = "automático",
        ["calcamento"] = "calçamento", ["calculo"] = "cálculo", ["certidao"] = "certidão", ["cod"] = "cód", ["conservacao"] = "conservação",
        ["construcao"] = "construção", ["construida"] = "construída", ["construidas"] = "construídas", ["desativacao"] = "desativação",
        ["dimensoes"] = "dimensões", ["edificacao"] = "edificação", ["edificacoes"] = "edificações", ["eletrica"] = "elétrica",
        ["forca"] = "força", ["fracao"] = "fração", ["iluminacao"] = "iluminação", ["imobiliario"] = "imobiliário", ["imoveis"] = "imóveis",
        ["imovel"] = "imóvel", ["informacao"] = "informação", ["informacoes"] = "informações", ["inscricao"] = "inscrição",
        ["instalacao"] = "instalação", ["limitacao"] = "limitação", ["localizacao"] = "localização", ["numero"] = "número",
        ["observacao"] = "observação", ["ocupacao"] = "ocupação", ["patrimonio"] = "patrimônio", ["poco"] = "poço", ["posicao"] = "posição",
        ["proprietario"] = "proprietário", ["publica"] = "pública", ["sanitaria"] = "sanitária", ["hidraulica"] = "hidráulica", ["servicos"] = "serviços", ["situacao"] = "situação",
        ["telefonica"] = "telefônica", ["ultilizacao"] = "utilização", ["utilizacao"] = "utilização", ["vinculo"] = "vínculo",
        ["iptu"] = "IPTU", ["tsu"] = "TSU", ["cib"] = "CIB", ["cep"] = "CEP", ["uf"] = "UF",
    };

    static string LegendaBci(string nome)
    {
        var n = System.Text.RegularExpressions.Regex.Replace(nome.Trim(), @"^\d+(?:\.\d+)?\s*-\s*", "");
        n = n.ToLower(Br);
        foreach (var (de, para) in new[] { ("informacoes gerais do terreno", "terreno"), ("informacoes gerais da edificacao", "edificação"),
            ("gias sarjetas", "guias e sarjetas"), ("guias sarjetas", "guias e sarjetas") })
            n = n.Replace(de, para, StringComparison.Ordinal);
        n = System.Text.RegularExpressions.Regex.Replace(n, @"\p{L}+", m => PalavrasBci.GetValueOrDefault(m.Value, m.Value));
        return n.Length == 0 ? n : char.ToUpper(n[0], Br) + n[1..];
    }

    /// <summary>Um campo das abas numeradas do BCI pelo nome sem acento ("13.67 - AREA TOTAL DA EDIFICACAO" → "AREA TOTAL DA EDIFICACAO");
    /// null quando vazio no GPI.</summary>
    internal static string? CampoBci(IReadOnlyDictionary<string, Dictionary<string, string>>? bci, params string[] nomes)
    {
        if (bci is null) return null;
        var alvos = nomes.Select(ChaveBci).ToHashSet(StringComparer.Ordinal);
        return bci.Where(a => a.Key != DadosBci.AbaCadastro).SelectMany(a => a.Value)
            .Where(p => alvos.Contains(ChaveDoCampoBci(p.Key)) && Preenchido(p.Value))
            .Select(p => p.Value.Trim()).FirstOrDefault();
    }

    // O GPI pode omitir os espaços ao redor do hífen no prefixo aba.campo.
    static string ChaveDoCampoBci(string campo) => ChaveBci(Regex.Replace(campo, @"^\s*[0-9]+\.[0-9]+\s*-\s*", ""));

    /// <summary>Os campos do cadastro QGIS que a ficha consolidada já mostra (com o BCI por cima): não se repetem no quadro do cadastro completo.</summary>
    static readonly HashSet<string> JaNaFicha = new(StringComparer.OrdinalIgnoreCase)
    {
        "inscricao_municipal", "inscricao_reduzida", "nome_do_contribuinte", "tipo_do_logradouro", "logradouro", "n_metrico", "complemento", "bairro",
        "situacao", "ocupacao", "ultilizacao_do_imovel", "area_unidade_m2", "area_da_unidade", "matricula",
    };

    /// <summary>Os campos das abas numeradas do BCI que a ficha consolidada e o quadro das edificações já mostram (nome sem acento, sem o
    /// número): o quadro CADASTRO IMOBILIÁRIO - BCI não os repete.</summary>
    static readonly HashSet<string> CamposBciConsolidados = new(StringComparer.Ordinal)
    {
        "UTILIZACAO DO IMOVEL", "ULTILIZACAO DO IMOVEL", "OCUPACAO", "AREA DO TERRENO", "TESTADA DO IMOVEL", "AREA DA UNIDADE", "AREA TOTAL DA EDIFICACAO",
    };

    static string ChaveBci(string t) => string.Concat(t.Normalize(NormalizationForm.FormD)
        .Where(ch => CharUnicodeInfo.GetUnicodeCategory(ch) != UnicodeCategory.NonSpacingMark)).ToUpperInvariant().Trim();

    /// <summary>2026-12-07 (usuário): as edificações existentes no lote numa tabela só — uma linha por inscrição desenhada (os blocos da mesma
    /// inscrição somados), com a área da unidade, a área construída (BCI, da inscrição consultada) e a projeção (a conta única de
    /// <see cref="AnaliseImovel.ProjecoesNoLote"/>), a linha de totais e a comparação área construída × projeção da MESMA inscrição; embaixo,
    /// as características da edificação no BCI (sem repetir as áreas). Devolve os nomes dos campos do BCI que já saíram aqui.</summary>
    static HashSet<string> EdificacoesExistentes(StringBuilder s, BaseQgis b, AnaliseImovel a, IReadOnlyDictionary<string, Dictionary<string, string>>? bci, CadastroConsolidado c)
    {
        var r = a.Registro;
        var usados = new HashSet<string>(CamposBciConsolidados, StringComparer.Ordinal);
        var doBci = new List<(string Rotulo, string Valor)>();
        void Bci(string rotulo, Func<string, string> formato, params string[] nomes)
        {
            if (CampoBci(bci, nomes) is { } v && !string.IsNullOrWhiteSpace(v)) doBci.Add((rotulo, SemDocumentos(formato(v))));
            usados.UnionWith(nomes.Select(ChaveBci));
        }
        string Contagem(string v) => decimal.TryParse(v, NumberStyles.Number, Br, out var n) ? n.ToString("0.##", Br) : v;   // "1,000000" → "1"
        string Mesmo(string v) => v;
        Bci("Nº de pavimentos", Contagem, "Nº DE PAVIMENTOS", "N DE PAVIMENTOS", "NUMERO DE PAVIMENTOS");
        Bci("Nº de unidades construídas", Contagem, "Nº DE UNIDADES CONSTRUIDAS", "N DE UNIDADES CONSTRUIDAS");
        Bci("Ano de construção", Contagem, "ANO DE CONSTRUCAO");
        Bci("Caracterização", Mesmo, "CARACTERIZACAO");
        Bci("Tipo de construção", Mesmo, "TIPO DE CONSTRUCAO");
        Bci("Estrutura", Mesmo, "ESTRUTURA");
        Bci("Cobertura", Mesmo, "COBERTURA");
        Bci("Posição", Mesmo, "POSICAO");
        Bci("Estado de conservação", Mesmo, "ESTADO DE CONSERVACAO");
        Bci("Situação do imóvel", Mesmo, "SITUACAO DO IMOVEL");
        var semCamada = b[Camada.Edificacoes] is not { CoberturaIncompleta: false };
        var construida = Medida(c.AreaConstruida);
        var areaUnidade = Medida(c.AreaUnidade);
        if (a.Lote is null && doBci.Count == 0 && construida is null && areaUnidade is null) return usados;

        s.Append("<section class=\"bci-bloco\">");
        Secao(s, "EDIFICAÇÕES EXISTENTES", "Uma linha por inscrição com edificação desenhada no lote (base QGIS; blocos da mesma inscrição somados) e a edificação registrada no BCI da inscrição consultada.");
        var quadro = QuadroEdificacoes.Montar(b, a.Edificacoes.Select(e => (e.Inscricao, e.AreaNoLote)), r.InscricaoMunicipal, areaUnidade, construida);
        s.Append("<div class=\"tabela\"><table class=\"tb edificacoes\"><colgroup><col style=\"width:4%\"><col style=\"width:19%\"><col><col style=\"width:9%\"><col span=\"3\" style=\"width:15%\"></colgroup><thead><tr><th>Nº</th><th>INSCRIÇÃO</th><th>CADASTRO DA INSCRIÇÃO</th><th class=\"n\">BLOCOS</th><th class=\"n\">ÁREA DA UNIDADE</th><th class=\"n\">ÁREA CONSTRUÍDA</th><th class=\"n\">PROJEÇÃO NO LOTE</th></tr></thead><tbody>");
        var projecaoDaInscricao = 0.0;
        if (quadro is not null)
        {
            foreach (var l in quadro.Linhas)
            {
                var cadastro = l.Consultada ? "Imóvel consultado (dados na ficha acima)" : SemDocumentos(l.Cadastro);
                s.Append($"<tr{(l.Numero % 2 == 0 ? " class=\"z\"" : "")}><td>{l.Numero}</td><td>{Html.E(l.Inscricao)}{(l.Consultada ? " <i class=\"lchip g\">ESTA</i>" : "")}</td>" +
                    $"<td>{Html.E(cadastro)}</td><td class=\"n\">{l.Blocos}</td><td class=\"n\">{ValorComFonte(l.Consultada && l.AreaUnidade != "—" ? (areaUnidade.HasValue && DadosBci.DoBci(c.AreaUnidade) ? "(BCI) " : "(QGis) ") + l.AreaUnidade : l.AreaUnidade)}</td>" +
                    $"<td class=\"n\">{(l.AreaConstruida == "—" ? "—" : ValorComFonte("(BCI) " + l.AreaConstruida))}</td><td class=\"n\">{l.Projecao}</td></tr>");
            }
            s.Append($"<tr class=\"z\"><td colspan=\"3\"><b>{Html.E(quadro.Total)}</b></td><td class=\"n\"><b>{a.Edificacoes.Count}</b></td><td class=\"n\"><b>{quadro.TotalAreaUnidades}</b></td><td class=\"n\"><b>{quadro.TotalAreaConstruida}</b></td><td class=\"n\"><b>{quadro.TotalProjecao}</b></td></tr>");
            var chave = Inscricoes.Normalizar(r.InscricaoMunicipal);
            projecaoDaInscricao = a.Edificacoes.Where(e => chave is not null && Inscricoes.Normalizar(e.Inscricao) == chave).Sum(e => e.AreaNoLote);
        }
        else if (construida.HasValue || areaUnidade.HasValue)
            s.Append($"<tr><td>1</td><td>{Html.E(r.InscricaoMunicipal)} <i class=\"lchip g\">ESTA</i></td><td>Imóvel consultado (dados na ficha acima)</td><td class=\"n\">0</td>" +
                $"<td class=\"n\">{(areaUnidade.HasValue ? ValorComFonte(c.AreaUnidade!) : "—")}</td><td class=\"n\">{(construida.HasValue ? ValorComFonte(c.AreaConstruida!) : "—")}</td><td class=\"n\">—</td></tr>");
        else
            s.Append($"<tr><td colspan=\"7\">{(a.Lote is null ? "Sem lote desenhado: nenhuma edificação a cruzar." : b[Camada.Edificacoes] is null ? "Camada de edificações indisponível na base consultada." : semCamada ? CondicionantesTerritoriais.Incompleta : "Nenhuma edificação desenhada no lote na base.")}</td></tr>");
        s.Append("</tbody></table></div>");
        if (doBci.Count > 0)
        {
            s.Append($"<table class=\"lft bci-pares\"><colgroup><col style=\"width:32%\"><col></colgroup><thead><tr><th colspan=\"2\"><i class=\"lchip fonte\">BCI</i> {RotuloIlustrado("Edificação no BCI · inscrição " + r.InscricaoMunicipal)}</th></tr></thead><tbody>");
            foreach (var (rotulo, valor) in doBci)
                s.Append($"<tr><td class=\"lfl\">{RotuloIlustrado(rotulo)}</td><td class=\"lfv\"><b>{Html.E(valor)}</b></td></tr>");
            s.Append("</tbody></table>");
        }
        if (construida is > 0 && projecaoDaInscricao > 0)
        {
            var razao = (double)construida.Value / projecaoDaInscricao;
            var pavimentos = doBci.FirstOrDefault(x => x.Rotulo == "Nº de pavimentos").Valor;
            Fonte(s, "Área construída × projeção", $"Para esta inscrição, a área construída do BCI equivale a {razao.ToString("N2", Br)} vez(es) a projeção desenhada no lote" +
                (pavimentos is { Length: > 0 } ? $" ({pavimentos} pavimento(s) no BCI)" : "") +
                ". A área do BCI soma todos os pavimentos; a projeção é só a cobertura desenhada. Diferença grande pede conferência no local ou no projeto.");
        }
        else if (construida is > 0 && a.Lote is not null && !semCamada)
            Fonte(s, "Área construída × projeção", "O BCI registra área construída, mas a base não tem bloco desenhado com esta inscrição no lote: conferir o desenho das edificações.");
        else if (doBci.Count == 0 && construida is null && bci is not null)
            Fonte(s, "Edificação no BCI", "A ficha do BCI desta inscrição não tem área construída nem dados da edificação preenchidos.");
        s.Append("</section>");
        return usados;
    }

    /// <summary>O zero informado pelo BCI é uma medida explícita e prevalece sobre a área do QGIS.</summary>
    static double? Medida(string? valor) =>
        valor is not null && double.TryParse(DadosBci.Texto(valor).Replace(" m²", "").Replace(" m", ""), NumberStyles.Number, Br, out var n)
        && (n > 0 || n == 0 && DadosBci.DoBci(valor)) ? n : null;

    static void CadastroBci(StringBuilder s, IReadOnlyDictionary<string, Dictionary<string, string>>? bci, IReadOnlyDictionary<string, string>? complemento, IReadOnlySet<string> camposUsados)
    {
        var secoes = complemento?.Where(p => !EhMemorialBci(p.Key) && Preenchido(p.Value)).ToArray() ?? [];
        if (bci is not { Count: > 0 } && secoes.Length == 0) return;
        s.Append("<section class=\"bci-bloco\">");
        Secao(s, "CADASTRO IMOBILIÁRIO - BCI", "Ficha do Contribuinte e boletim cadastral do imóvel: o que a ficha e o quadro das edificações acima ainda não mostram.");
        var inicioLegenda = s.Length;
        s.Append("<div class=\"bci-legenda\"><span><i class=\"bci-sinal bci-sim\">✓</i> Sim</span><span><i class=\"bci-sinal bci-nao\">✕</i> Não</span></div>");
        var inicioTabelas = s.Length;
        if (bci is not null)
            foreach (var (aba, campos) in bci)
            {
                // 2026-12-03 (usuário): o cabeçalho do GPI saía com os identificadores internos como rótulo ("Gpi - trbcontribuintecadastro…").
                // Dele entram só os campos reconhecidos, com o rótulo legível da ficha (os mesmos de DadosBci.Linhas); o resto fica fora.
                // 2026-12-07: contribuinte, endereço, bairro, situação e quadra/lote já estão na ficha consolidada; aqui só o loteamento.
                var doCadastro = aba == DadosBci.AbaCadastro;
                var itens = doCadastro
                    ? DadosBci.Linhas(bci).Where(l => l.Rotulo is "Loteamento")
                        .Select(l => KeyValuePair.Create(l.Rotulo, l.Valor.StartsWith("(BCI) ", StringComparison.Ordinal) ? l.Valor[6..] : l.Valor)).ToArray()
                    : campos.Where(p => Preenchido(p.Value) && !CampoDocumento().IsMatch(p.Key)
                        && !camposUsados.Contains(ChaveDoCampoBci(p.Key))).ToArray();
                if (doCadastro)
                {
                    // Os campos lidos pelo rótulo da tela ("GPI - Rótulo - Observação") já têm nome legível: entram com ele, sem repetir
                    // o que as linhas reconhecidas já mostram. Os identificadores internos (tid) ficam fora.
                    const string prefixo = "GPI - Rótulo - ";
                    // O mesmo valor pode responder a campos distintos. Elimine duplicatas pelo rótulo.
                    var mostrados = new HashSet<string>(StringComparer.Ordinal)
                    {
                        "NOME", "CONTRIBUINTE", "NOME DO CONTRIBUINTE", "PROPRIETARIO", "NOME/RAZAO SOCIAL", "RAZAO SOCIAL",
                        "LOGRADOURO", "ENDERECO", "ENDERECO DO IMOVEL", "NUMERO", "Nº", "COMPLEMENTO", "BAIRRO",
                        "SITUACAO", "SITUACAO DO CADASTRO", "ESTADO", "ESTADO DO CADASTRO", "LOTEAMENTO"
                    };
                    itens = [.. itens, .. campos.Where(p => p.Key.StartsWith(prefixo, StringComparison.Ordinal) && p.Key.Length > prefixo.Length
                            && Preenchido(p.Value) && DadosBci.CampoDoCadastro(p.Key)
                            && !CampoDocumento().IsMatch(p.Key)
                            && mostrados.Add(ChaveBci(p.Key[prefixo.Length..])))
                        .Select(p => KeyValuePair.Create(p.Key[prefixo.Length..].Trim(), p.Value))];
                }
                if (itens.Length == 0) continue;
                s.Append($"<table class=\"lft bci-pares\"><colgroup><col style=\"width:32%\"><col></colgroup><thead><tr><th colspan=\"2\"><i class=\"lchip fonte\">BCI</i> {RotuloIlustrado(doCadastro ? "Cadastro no GPI" : LegendaBci(aba))}</th></tr></thead><tbody>");
                foreach (var item in itens)
                {
                    s.Append("<tr>");
                        var rotulo = doCadastro ? item.Key : LegendaBci(item.Key);
                        var valor = item.Value.Trim();
                        if (aba.TrimStart().StartsWith("13 -") && decimal.TryParse(valor, NumberStyles.Number, Br, out var numero))
                        {
                            var unidade = rotulo.StartsWith("Área") ? " m²" : rotulo.StartsWith("Testada") ? " m" : "";
                            valor = numero.ToString(unidade.Length > 0 ? "N2" : "0.######", Br) + unidade;
                        }
                        if (valor.Equals("SIM", StringComparison.OrdinalIgnoreCase)) valor = "Sim";
                        if (valor.Equals("NAO", StringComparison.OrdinalIgnoreCase) || valor.Equals("NÃO", StringComparison.OrdinalIgnoreCase)) valor = "Não";
                        var resposta = valor switch
                        {
                            "Sim" => "<span class=\"bci-sinal bci-sim\" role=\"img\" aria-label=\"Sim\" title=\"Sim\">✓</span>",
                            "Não" => "<span class=\"bci-sinal bci-nao\" role=\"img\" aria-label=\"Não\" title=\"Não\">✕</span>",
                            _ => "<b>" + Html.E(SemDocumentos(valor)) + "</b>"
                        };
                        s.Append($"<td class=\"lfl\">{RotuloIlustrado(rotulo)}</td><td class=\"lfv\">{resposta}</td>");
                    s.Append("</tr>");
                }
                s.Append("</tbody></table>");
            }
        foreach (var (titulo, texto) in secoes)
        {
            var inicioTabela = s.Length;
            var legenda = LegendaBci(titulo);
            var vinculos = legenda is "Vínculo" or "Vínculos";
            s.Append($"<table class=\"lft bci-pares\"><colgroup><col style=\"width:32%\"><col></colgroup><thead><tr><th colspan=\"2\"><i class=\"lchip fonte\">BCI</i> {RotuloIlustrado(legenda)}</th></tr>");
            if (vinculos)
                s.Append($"<tr><th>{RotuloIlustrado("Contribuinte")}</th><th>{RotuloIlustrado("Vínculo")}</th></tr>");
            s.Append("</thead><tbody>");
            var inicioLinhas = s.Length;
            foreach (var linha in texto.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
                ComplementoLinhaBci(s, linha, legenda, vinculos);
            // Cabeçalhos isolados e linhas que só contêm documentos pessoais não geram quadros vazios.
            if (s.Length == inicioLinhas) s.Length = inicioTabela;
            else s.Append("</tbody></table>");
        }
        if (s.Length == inicioTabelas)
        {
            s.Length = inicioLegenda;
            Fonte(s, "BCI", "Sem outros campos preenchidos para exibir.");
        }
        s.Append("</section>");
    }

    static void ComplementoLinhaBci(StringBuilder s, string linha, string legenda, bool vinculos)
    {
        var partes = System.Text.RegularExpressions.Regex.Split(linha, @"\s{2,}");
        void Par(string rotulo, string valor)
        {
            if (CampoDocumento().IsMatch(rotulo)) return;
            s.Append($"<tr><td class=\"lfl\">{RotuloIlustrado(SemDocumentos(rotulo))}</td><td class=\"lfv\"><b>{Html.E(SemDocumentos(valor))}</b></td></tr>");
        }
        if (vinculos)
        {
            if (partes.All(p => LegendaBci(p.TrimEnd(':').Trim()) is "Contribuinte" or "Vínculo")) return;
            for (int i = 0; i < partes.Length; i += 2)
                Par(partes[i], i + 1 < partes.Length ? partes[i + 1] : "");
            return;
        }

        string? rotulo = null;
        var valor = new StringBuilder();
        foreach (var parte in partes)
        {
            var doisPontos = parte.IndexOf(':');
            if (doisPontos > 0 || parte.Equals("UF", StringComparison.OrdinalIgnoreCase))
            {
                if (rotulo is not null || valor.Length > 0) Par(rotulo ?? legenda, valor.ToString());
                rotulo = doisPontos > 0 ? parte[..doisPontos].Trim() : parte;
                valor.Clear();
                if (doisPontos > 0) valor.Append(parte[(doisPontos + 1)..].Trim());
            }
            else
            {
                if (valor.Length > 0) valor.Append(' ');
                valor.Append(parte);
            }
        }
        Par(rotulo ?? legenda, valor.ToString());
    }

    static bool EhMemorialBci(string titulo) => titulo.Trim().Equals("Memorial", StringComparison.OrdinalIgnoreCase);

    static void MemorialBci(StringBuilder s, IReadOnlyDictionary<string, string>? complemento)
    {
        if (complemento is null) return;
        foreach (var (titulo, texto) in complemento)
        {
            if (!EhMemorialBci(titulo) || !Preenchido(texto)) continue;
            var linhas = texto.Trim().Split('\n', StringSplitOptions.TrimEntries);
            s.Append("<section class=\"bci-memorial\">");
            Secao(s, "MEMORIAL", "Boletim cadastral do imóvel.");
            var paragrafo = new StringBuilder();
            var emItem = false;
            void FecharParagrafo()
            {
                if (paragrafo.Length == 0) return;
                s.Append($"<p>{Html.E(SemDocumentos(paragrafo.ToString()))}</p>");
                paragrafo.Clear();
            }
            for (int i = 0; i < linhas.Length; i++)
            {
                var linha = linhas[i];
                if (i == linhas.Length - 1 && i > 0 && int.TryParse(linha, out _)) break; // numeração no rodapé do PDF
                var novoItem = linha.StartsWith("- ", StringComparison.Ordinal);
                if (linha.Length == 0 || novoItem || !emItem) FecharParagrafo();
                if (linha.Length == 0) { emItem = false; continue; }
                if (novoItem) emItem = true;
                if (paragrafo.Length > 0) paragrafo.Append(' ');
                paragrafo.Append(linha);
            }
            FecharParagrafo();
            s.Append("</section>");
        }
    }

    static string ValorComFonte(string texto)
    {
        texto = SemDocumentos(texto);
        var fonte = texto.StartsWith("(BCI) ", StringComparison.Ordinal) ? "BCI"
            : texto.StartsWith("(QGis) ", StringComparison.OrdinalIgnoreCase) ? "QGIS" : null;
        if (fonte is null) return $"<b>{Html.E(texto)}</b>";
        return $"<i class=\"lchip fonte\">{fonte}</i><b>{Html.E(texto[(fonte.Length + 3)..])}</b>";
    }

    // Os desenhos são locais e vetoriais. O rótulo continua sendo o nome acessível.
    static string RotuloIlustrado(string texto)
    {
        var chave = string.Concat(texto.ToLower(Br).Normalize(NormalizationForm.FormD)
            .Where(c => CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark));
        var item = chave.Split('·').Last().Trim();
        var (cor, desenho) = item switch
        {
            _ when item.Contains("largura") || item.Contains("comprimento") || item.Contains("testada") || item.Contains("dimens") || item.Contains("area") || item.Contains("geometria") =>
                ("#276a9b", "M3 15 15 3l6 6L9 21z M12 6l2 2 M9 9l2 2 M6 12l2 2"),
            _ when item.Contains("agua") || item == "rio" || item.EndsWith("/ rio") || item.Contains("pluvial") => ("#167595", "M12 2S5 10 5 15a7 7 0 0 0 14 0c0-5-7-13-7-13z M8 15a4 4 0 0 0 4 4"),
            _ when item.Contains("ilumin") || item.Contains("energia") => ("#946311", "M9 16c0-3-3-3-3-7a6 6 0 1 1 12 0c0 4-3 4-3 7z M9 19h6 M11 22h2"),
            _ when item.Contains("esgot") || item.Contains("boca de lobo") || item.Contains("encanamento") => ("#386c77", "M2 5h8v6h4V7h8 M2 9h4v6h12v-4h4"),
            _ when item.Contains("rampa") => ("#745691", "M3 19 20 6v13z M2 22h20"),
            _ when item.Contains("tatil") || item.Contains("sinaliza") => ("#976218", "M12 3 22 20H2z M12 9v5 M12 16v1"),
            _ when item.Contains("paviment") || item.Contains("calcamento") => ("#62707a", "M3 5h18v14H3z M3 12h18 M9 5v7 M15 12v7"),
            _ when item.Contains("onibus") || chave.StartsWith("pontos de onibus") => ("#73538b", "M5 4h14v14H5z M5 12h14 M8 15h1 M15 15h1 M7 18v3 M17 18v3"),
            _ when item.Contains("propriet") || item.Contains("contribuinte") || item.Contains("vinculo") || item.Contains("confrontante") => ("#78577c", "M15 7a3 3 0 1 1-6 0 3 3 0 0 1 6 0z M4 20v-2a8 6 0 0 1 16 0v2z"),
            _ when item.Contains("endereco") || item.Contains("localiza") || item.Contains("bairro") || item.Contains("zona") || item.Contains("municipio") => ("#38795e", "M12 22S4 14 4 9a8 8 0 1 1 16 0c0 5-8 13-8 13z M15 9a3 3 0 1 1-6 0 3 3 0 0 1 6 0z"),
            _ when item.Contains("via") || item.Contains("mobilidade") || item.Contains("rua") || item.Contains("hierarquia") => ("#356e91", "M8 3 3 21 M16 3l5 18 M12 4v4 M12 11v3 M12 17v4"),
            _ => ("#476b87", "M5 3h10l4 4v14H5z M14 3v5h5 M8 12h8 M8 16h6")
        };
        return $"<span class=\"rotulo-ilustrado\"><svg class=\"glifo-item\" style=\"--cor-glifo:{cor}\" aria-hidden=\"true\" focusable=\"false\" viewBox=\"0 0 24 24\"><path d=\"{desenho}\"/></svg><span>{Html.E(texto)}</span></span>";
    }

    static void Quadro(StringBuilder s, string cor, string titulo, string destaque, string? apoio) =>
        s.Append($"<div class=\"ic {cor}\"><h4>{RotuloIlustrado(titulo)}</h4>{ValorComFonte(destaque)}<span>{Html.E(SemDocumentos(apoio))}</span></div>");

    static void Secao(StringBuilder s, string titulo, string texto) =>
        s.Append($"<div class=\"sec brk\"><div><h2>{RotuloIlustrado(titulo)}</h2><p>{Html.E(texto)}</p></div></div>");

    static void Fonte(StringBuilder s, string rotulo, string texto) =>
        s.Append($"<div class=\"rf\"><b>{RotuloIlustrado(rotulo)}</b><p>{Html.E(texto)}</p></div>");

    /// <summary>A ficha da localização (a tabela-resumo do relatório): os dados do mapa do kit (marcados "(QGis) ") com o cadastro consolidado
    /// por cima (<see cref="DadosBci.Consolidar"/>: o BCI prevalece), mais o que a consulta sabe a mais (inscrição reduzida, área calculada,
    /// zonas por parte do lote) e a etiqueta do vínculo. As áreas da unidade e construída e a projeção ficam só no quadro das edificações.
    /// Rótulos curtos: o modelo não os quebra.</summary>
    internal static List<DadoLocalizacao> DadosDaFicha(AnaliseImovel a, MapaGerado? mapa, CadastroConsolidado c)
    {
        var r = a.Registro;
        var d = mapa?.Dados.Select(x => x with { Valor = "(QGis) " + x.Valor }).ToList() ?? [];
        const string id = MapaLocalizacao.GrupoId, ar = MapaLocalizacao.GrupoAreas, zc = MapaLocalizacao.GrupoZona, ce = MapaLocalizacao.GrupoCadastro;
        int Onde(string grupo, string rotulo) => d.FindIndex(x => x.Grupo == grupo && x.Rotulo == rotulo);
        void Depois(string grupo, string rotulo, DadoLocalizacao novo)
        {
            var i = Onde(grupo, rotulo);
            if (i >= 0) d.Insert(i + 1, novo);
            else if (d.FindLastIndex(x => x.Grupo == grupo) is var u && u >= 0) d.Insert(u + 1, novo);
            else d.Add(novo);
        }
        /// troca a linha de mesmo rótulo no lugar; sem ela, insere depois de <paramref name="apos"/> (ou no fim do grupo)
        void Por(string grupo, string rotulo, string? valor, string? apos = null, string? chip = null, string? alerta = null, string? nota = null)
        {
            if (valor is null) { d.RemoveAll(x => x.Grupo == grupo && x.Rotulo == rotulo); return; }
            var novo = new DadoLocalizacao(grupo, rotulo, valor, chip, alerta, nota);
            var i = Onde(grupo, rotulo);
            if (i >= 0) d[i] = novo;
            else if (apos is not null) Depois(grupo, apos, novo);
            else if (d.FindIndex(x => x.Grupo == grupo) is var ig && ig >= 0) d.Insert(ig, novo);
            else d.Add(novo);
        }

        // Identificação: endereço, bairro e proprietário consolidados (o mapa trazia os do QGIS); a inscrição é a do registro consultado
        // e a etiqueta diz se o desenho é mesmo o dela.
        Por(id, "Endereço", c.Endereco);
        Por(id, "Bairro", c.Bairro, apos: "Endereço");
        Por(id, "Proprietário", c.Contribuinte is null ? null : SemDocumentos(c.Contribuinte), apos: "Bairro");
        if (mapa is null)
            Por(id, "Inscrição", c.Inscricao, apos: "Proprietário", chip: "SEM LOTE NO MAPA", alerta: "r");
        else
            Por(id, "Inscrição", c.Inscricao, apos: "Proprietário", chip: a.Conclusivo ? "CONFERE" : "A CONFIRMAR", alerta: a.Conclusivo ? "g" : "a",
                nota: a.Conclusivo ? null : $"{TextosConsulta.Rotulo(a.Vinculo)}; no desenho: {(mapa.Inscricao.Length > 0 ? mapa.Inscricao : "sem inscrição")}.");
        if (r.Campo("inscricao_reduzida") is { } red) Depois(id, "Inscrição", new(id, "Reduzida", "(QGis) " + red));
        if (c.QuadraLote is not null) Depois(id, "Lote / quadra", new(id, "Quadra e lote (BCI)", c.QuadraLote));

        // Áreas do terreno: a do BCI por cima da gravada na base; a calculada pela geometria fica (é outra medida). Unidade, construída e
        // projeção só no quadro das edificações; aqui, quantos blocos há.
        if (c.AreaTerreno is not null) { d.RemoveAll(x => x.Grupo == ar && x.Rotulo == "Área na base"); Por(ar, "Área do terreno", c.AreaTerreno); }
        if (mapa is not null) Depois(ar, c.AreaTerreno is not null ? "Área do terreno" : "Área na base", new(ar, "Área calculada", "(QGis) " + M2(mapa.AreaGeometria)));
        var testada = c.Testada ?? (a.Frentes.FirstOrDefault() is { Testada: >= 0.5 } f ? $"(QGis) {M(f.Testada)} (estimativa pelo eixo) · {MapaLocalizacao.NomeRua(f.Logradouro)}" : null);
        Por(ar, "Testada", testada, apos: "Área calculada");
        if (Onde(ar, "Edificação") is var ie && ie >= 0)
            d[ie] = a.Edificacoes.Count > 0
                ? new(ar, "Edificações", $"(QGis) {a.Edificacoes.Count} {(a.Edificacoes.Count == 1 ? "bloco desenhado" : "blocos desenhados")} no lote", Nota: "Áreas e projeção no quadro Edificações existentes.")
                : d[ie] with { Rotulo = "Edificações" };

        if (mapa is not null && a.Zoneamento is { Zona.Length: 0, Partes.Count: > 0 } z &&
            d.FindIndex(x => x.Grupo == zc && (x.Rotulo == "Zona" || x.Rotulo.StartsWith("Zona (", StringComparison.Ordinal))) is var iz && iz >= 0)
            d[iz] = d[iz] with { Valor = "(QGis) " + string.Join(" · ", a.Zonas.Select(p => $"{p.Zona} {Pc(p.Percentual)}")), Nota = z.Motivo };

        // Cadastro: utilização, ocupação e situação consolidados (o kit lia a situação do lote desenhado, que pode ser de outra unidade).
        d.RemoveAll(x => x.Grupo == ce && x.Rotulo == "Situação");
        var situacao = c.Situacao is null ? null : r.Campo("matricula") is { } mt ? $"{c.Situacao} · matrícula {mt}" : c.Situacao;
        Por(ce, "Situação", situacao);
        Por(ce, "Ocupação", c.Ocupacao);
        Por(ce, "Utilização", c.Utilizacao);
        if (mapa is null)
            d.Add(new(ce, "Parcelamento", r.Campo("loteamento") is { } lot ? $"(QGis) Loteamento {lot} (cadastro)" : "(QGis) Sem loteamento no cadastro", Nota: "Indício; a regularidade se comprova pela matrícula."));
        if (a.UnidadesDoTerreno.Count > 0) d.Add(new(ce, "Unidades", $"(QGis) {a.UnidadesDoTerreno.Count + 1} no mesmo terreno"));
        var lote = Onde(id, "Lote / quadra");
        if (lote >= 0 && DadosBci.Texto(d[lote].Valor).StartsWith("s/ nº", StringComparison.Ordinal) &&
            r.InscricaoMunicipal is { Length: 14 } inscricaoLote && inscricaoLote.All(char.IsAsciiDigit))
            d[lote] = new(id, "Lote / quadra cadastral", $"(QGis) {inscricaoLote.Substring(7, 4)} / {inscricaoLote.Substring(4, 3)}",
                Nota: "Conforme a inscrição municipal. Número do endereço: " + (r.Campo("n_metrico") ?? "sem informação") + ".");
        return d;
    }

    /// <summary>Cada grupo da ficha tem cabeçalho repetido quando a tabela continua na página seguinte.</summary>
    static void Ficha(StringBuilder s, List<DadoLocalizacao> dados)
    {
        s.Append("<div class=\"lficha\">");
        foreach (var titulo in new[] { MapaLocalizacao.GrupoId, MapaLocalizacao.GrupoCadastro, MapaLocalizacao.GrupoAreas, MapaLocalizacao.GrupoZona })
        {
            var linhas = dados.Where(x => x.Grupo == titulo).ToList();
            if (linhas.Count == 0) continue;
            s.Append("<table class=\"lft\"><colgroup><col style=\"width:32%\"><col></colgroup><thead>");
            s.Append($"<tr class=\"lfh\"><th colspan=\"2\">{RotuloIlustrado(titulo)}</th></tr></thead><tbody>");
            foreach (var x in linhas)
                s.Append($"<tr><td class=\"lfl\">{RotuloIlustrado(x.Rotulo)}</td><td class=\"lfv\">{(x.Chip is null ? "" : $"<i class=\"lchip {x.Alerta}\">{Html.E(x.Chip)}</i>")}{ValorComFonte(x.Valor)}{(x.Nota is null ? "" : $"<small>{Html.E(x.Nota)}</small>")}</td></tr>");
            s.Append("</tbody></table>");
        }
        s.Append("</div>");
    }

    [GeneratedRegex(@"CPF|CNPJ|\bRG\b|Documento|Identidade", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex CampoDocumento();

    [GeneratedRegex(@"\b(?:\d{2}\.\d{3}\.\d{3}/\d{4}-\d{2}|\d{3}\.\d{3}\.\d{3}-\d{2}|(?:CPF|CNPJ|RG)\s*[:\-]?\s*\d[\d.\-/]*\d)\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex DocumentoNoTexto();

    /// <summary>Omitir documento pontuado ou identificado pelo rótulo. Uma sequência de 14 dígitos sem rótulo pode ser a inscrição municipal.</summary>
    public static string SemDocumentos(string? s) => s is null ? "" : DocumentoNoTexto().Replace(s, "[documento omitido]");

    static string Juntar(params string?[] partes) => Juntar(partes, " • ");
    static string Juntar(string?[] partes, string sep) => string.Join(sep, partes.Where(p => !string.IsNullOrWhiteSpace(p)));
}
