using System.Globalization;
using System.Text;

namespace Pmvni.Imoveis;

static class Html
{
    /// <summary>Escapa só o que o HTML e o XML exigem (os acentos ficam como estão: o documento é UTF-8).</summary>
    public static string E(string? s) => string.IsNullOrEmpty(s) ? "" : s.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;").Replace("\"", "&quot;").Replace("'", "&#39;");
}

/// <summary>O relatório cadastral e territorial de um imóvel em HTML A4, com o aspecto do relatório técnico de análise do kit: usa o CSS
/// oficial do modelo (o da revisão ativa de <see cref="Pmvni.Composicao.ModeloOficial"/>, sem alteração) e as mesmas peças — capa com a faixa de identificação e os quatro quadros, o bloco
/// LOCALIZAÇÃO NA BASE MUNICIPAL (o mapa do kit, aqui 4:3 na largura toda, com a legenda numa linha abaixo; situação, observações e
/// fonte embaixo) e a ficha em duas colunas com os
/// grupos Identificação, Cadastro e entorno, Áreas e edificação e Zona e condicionantes, com as etiquetas. Depois vêm os quadros próprios
/// da consulta (confrontantes, geometria, cadastro completo, fontes e ressalvas), nas tabelas do mesmo modelo. Só o que a base mostra: sem
/// índices urbanísticos, sem documentos pessoais, com as ressalvas de método.</summary>
public static class RelatorioHtml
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

    /// <summary>Só a moldura que o modelo deixa para o gerador de PDF do kit: a folha na tela, a margem da página (o cabeçalho aqui vai
    /// no corpo, não na margem) e o alinhamento dos números nas tabelas da consulta.</summary>
    static readonly string CssDaFolha = $$"""
        @page { size: A4; margin: 12mm 14mm 14mm; }
        html { background: #E9EDF2; }
        .folha { width: 210mm; margin: 16px auto; background: #fff; padding: 12mm 14mm 12mm; box-shadow: 0 2px 10px rgba(20,45,71,.15); }
        @media print { html { background: #fff; } .folha { margin: 0; width: auto; padding: 0; box-shadow: none; } }
        .cabp { display: block; width: 100%; height: auto; margin-bottom: 5mm; }
        .tb td.n, .tb th.n { text-align: right; white-space: nowrap; }
        .rotulo-ilustrado {display:inline-grid;grid-template-columns:1.05em minmax(0,1fr);align-items:baseline;column-gap:.45em;max-width:100%;vertical-align:baseline}
        .folha .rotulo-ilustrado > span {font:inherit;color:inherit;letter-spacing:inherit}
        .rotulo-ilustrado .glifo-item {align-self:start;margin:.15em 0 0;}
        .glifo-item {width:1.05em;height:1.05em;display:inline-block;vertical-align:-.16em;margin-right:.45em;fill:none;stroke:var(--cor-glifo);stroke-width:1.8;stroke-linecap:round;stroke-linejoin:round;print-color-adjust:exact;}
        .lft th .glifo-item,.tb th .glifo-item {stroke:currentColor}
        .pmu {margin:6px 0 12px;table-layout:auto;font-size:8pt}
        .pmu thead {display:table-header-group}.pmu tr{break-inside:avoid}
        .pmu .pmu-campos th {background:#e8eff5;color:#25435b;font-size:7pt;padding:5px;letter-spacing:0}
        .pmu td {padding:4px 5px;line-height:1.3;overflow-wrap:anywhere}
        .pmu tbody td:first-child {font-weight:bold;color:#354c60;white-space:nowrap}
        .bci-bloco { color:#142d47; }
        .bci-legenda { display:flex; align-items:center; gap:12px; margin:2px 0 8px; font-size:8pt; }
        .bci-legenda span { display:inline-flex; align-items:center; gap:4px; }
        .bci-sinal { display:inline-flex; justify-content:center; align-items:center; width:16px; height:16px; border-radius:50%; font: bold 12px/1 "Segoe UI Symbol",sans-serif; print-color-adjust:exact; }
        .bci-sim { color:#14633b; background:#dff2e6; } .bci-nao { color:#a82b30; background:#fbe4e4; }
        .bci-bloco .lft th { font-size:8pt; padding:4px 8px; }
        .bci-bloco .lfl { text-transform:none; font-size:8pt; color:#28425a; }
        .bci-bloco .lfv,.bci-notas td { font-size:8pt; }
        .bci-pares, .bci-notas { margin: 6px 0 9px; width: 100%; }
        .bci-pares td, .bci-notas td { overflow-wrap: anywhere; padding: 4px 8px; }
        .bci-pares td:nth-child(3) { border-left: 1px solid var(--line); }
        .bci-notas td { white-space: pre-wrap; line-height: 1.45; }
        .bci-pares thead, .bci-notas thead { display: table-header-group; }
        .bci-pares tr, .bci-notas tr { break-inside: avoid; }
        .rf b { overflow-wrap: anywhere; }
        .locblk { break-inside: auto; } .locblk > .sec { break-after: avoid; }
        .lmapa { break-inside: avoid; margin-top: 2px; }
        @media print { .lmapa .lmap { width: fit-content; max-width: 100%; margin: 0 auto; } .lmapa .lmap img { width: auto; max-width: 100%; max-height: 128mm; } }
        .lmapa .lmap { border-radius: 8px; }
        .lmapa .lleg { display: flex; flex-wrap: wrap; justify-content: center; gap: 2px 9px; margin: 4px 0 0; font-size: 6.1pt; line-height: 1.2; }
        .lmapa .lleg span { gap: 4px; white-space: nowrap; }
        .lmapa .lk { width: 12px; height: 8px; border-radius: 2px; }
        .lmapa .lk.zona { background: {{MapaSvg.FundoZona}}; border: 1px dashed {{MapaSvg.LimiteZona}}; }
        .lmapa .lk.dnit { background: rgba(242,150,40,.09); border: 1px dashed {{MapaSvg.BordaFaixa}}; }
        .lmapa .lk.lote { background: rgba(226,45,40,.10); }
        .lmapa .lk.app { background: rgba(120,186,240,.28); }
        .lmapa .lk.rio { height: 3px; }
        .locblk > .lside { display: grid; grid-template-columns: 1fr 1fr; gap: 1px 12px; margin-top: 6px; break-inside: avoid; }
        .locblk > .lside .src { grid-column: 1 / -1; margin-top: 2px; padding-top: 0; }
        .rodape { margin-top: 12px; border-top: .6pt solid var(--line); padding-top: 5px; display: flex; justify-content: space-between; color: #637083; font-size: 6.2pt; }
        """;

    public static string Gerar(BaseQgis b, AnaliseImovel a, byte[]? brasao, DateTimeOffset geradoEm, bool cotas = true, IReadOnlyDictionary<string, Dictionary<string, string>>? bci = null, string? avisoBci = null, IReadOnlyDictionary<string, string>? complemento = null)
    {
        var r = a.Registro;
        var s = new StringBuilder();
        s.Append("<!DOCTYPE html><html lang=\"pt-BR\"><head><meta charset=\"utf-8\"><title>Relatório cadastral e territorial ")
         .Append(Html.E(r.InscricaoMunicipal)).Append("</title><style>").Append(CssOficial).Append('\n').Append(CssDaFolha).Append("</style></head><body><div class=\"folha\">");
        s.Append(Cabecalho(brasao));

        var mapa = MapaLocalizacao.DaAnalise(b, a, new OpcoesMapa
        {
            Endereco = Juntar([r.Endereco, r.Bairro], ", "),
            Proprietario = r.Contribuinte.Trim(),
            Cotas = cotas,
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
        var zonaTexto = a.Zonas.Count == 0 ? (a.Lote is null ? "Sem lote no mapa" : "Sem zona na camada")
            : string.Join(" + ", a.Zonas.Select(z => a.Zonas.Count > 1 ? $"{z.Zona} ({Pc(z.Percentual)})" : z.Zona));

        // ── capa ──
        s.Append("<div class=\"cover\"><div class=\"ttl-row\"><div class=\"ttl\"><span class=\"vbar\"></span><h1>RELATÓRIO CADASTRAL<br>E TERRITORIAL</h1></div>");
        s.Append($"<div class=\"dates\"><div><span>CONSULTA</span><b>{geradoEm.ToString("dd/MM/yyyy", Br)}</b></div><div><span>BASE LIDA EM</span><b>{b.LidaEm.ToString("dd/MM/yyyy", Br)}</b></div></div></div>");
        s.Append($"<div class=\"band\"><div class=\"proc\">INSCRIÇÃO {Html.E(r.InscricaoMunicipal)}</div><div class=\"name\">{Html.E(r.Contribuinte.ToUpper(Br))}</div></div>");
        s.Append("<div class=\"info\">");
        Quadro(s, r.Endereco.Length > 0 ? "g" : "y", "LOCALIZAÇÃO", r.Endereco.Length > 0 ? r.Endereco : "Endereço não informado", r.Bairro);
        string? Cadastral(string nome)
        {
            var valor = bci?.Values.SelectMany(camposBci => camposBci)
                .FirstOrDefault(c => c.Key.EndsWith(" - " + nome, StringComparison.OrdinalIgnoreCase)).Value;
            return valor is null or "" or "Sem preenchimento" or "Opção marcada sem descrição" ? null : "(BCI) " + valor;
        }
        var uso = Cadastral("UTILIZACAO DO IMOVEL") ?? Cadastral("ULTILIZACAO DO IMOVEL") ?? r.Campo("ultilizacao_do_imovel");
        var ocupacao = Cadastral("OCUPACAO");
        Quadro(s, uso is null ? "y" : "g", "CARACTERIZAÇÃO", uso ?? "Utilização não informada",
            Juntar(ocupacao ?? r.Campo("ocupacao"), mapa is { Edificacoes: > 0 } ? "edificação na base: " + M2(mapa.AreaEdificada) : null));
        Quadro(s, r.Situacao.Length > 0 ? "g" : "y", "CADASTRO IMOBILIÁRIO", r.Situacao.Length > 0 ? "Situação: " + r.Situacao : "Situação não informada",
            Juntar(r.Campo("inscricao_reduzida") is { } red ? "inscrição reduzida " + red : null, r.Campo("matricula") is { } mat ? "matrícula " + mat : null));
        Quadro(s, a.Conclusivo ? "g" : "y", "SITUAÇÃO TERRITORIAL", a.Lote is null || a.Zonas.Count == 0 ? zonaTexto : "Zona " + zonaTexto, a.PerimetroUrbano);
        s.Append("</div>");
        s.Append($"<div class=\"confirm\"><span class=\"bang\">!</span><b>PONTOS A CONFIRMAR</b><em></em><span>{Html.E(a.Conclusivo
            ? "Identidade do lote nos documentos • Área e matrícula • Data da base"
            : TextosConsulta.Rotulo(a.Vinculo) + ": zona, APP e confrontantes só como informação • Área e matrícula • Data da base")}</span></div></div>");

        // ── localização na base municipal ──
        s.Append("<div class=\"locblk\"><div class=\"sec\"><div><h2>LOCALIZAÇÃO NA BASE MUNICIPAL</h2><p>Conferência do cadastro com a base cartográfica do município.</p></div>");
        s.Append($"<span class=\"pill {(a.Conclusivo ? "g" : a.Lote is null ? "r" : "a")}\"><i></i>{Html.E(TextosConsulta.Rotulo(a.Vinculo).ToUpper(Br))}</span></div>");
        if (mapa is not null)
        {
            // o mapa 4:3 na largura toda (2026-11-17), a legenda numa linha logo abaixo dele e, embaixo, a situação, as observações e a fonte
            s.Append($"<div class=\"lmapa\"><div class=\"lmap\"><img alt=\"Mapa de localização do lote na base municipal\" src=\"{mapa.SvgUri()}\"></div><div class=\"lleg\">");
            foreach (var i in mapa.Legenda) s.Append($"<span><i class=\"lk {i.Tipo}\"></i>{Html.E(i.Texto)}</span>");
            s.Append("</div></div><div class=\"lside\"><div>");
            s.Append($"<div class=\"lbl\">SITUAÇÃO DO LOTE NA BASE</div><p>{Html.E(vinculoTexto)}{(a.Conclusivo ? "" : " Zona, APP e confrontantes ficam só como informação.")}</p></div>");
            s.Append("<div><div class=\"lbl\">OBSERVAÇÕES DA CONSULTA</div>");
            s.Append("<p>Distâncias medidas até o eixo do curso d'água e da rodovia, não até a margem. A edificação é a projeção desenhada na base, não a área construída.</p></div>");
            s.Append($"<div class=\"src\">FONTE: Base municipal: {Html.E(string.Join(", ", mapa.Camadas))}; cadastro imobiliário vigente; {Html.E(MapaLocalizacao.Crs)}.</div></div>");
        }
        else s.Append("<div class=\"note\"><span class=\"bang\">!</span><b>SEM MAPA</b><em></em><span>Sem lote desenhado para esta inscrição: o mapa e os cruzamentos geográficos não podem ser feitos. Confirme a inscrição ou a localização com os documentos do processo.</span></div>");
        var ficha = DadosDaFicha(a, mapa).Select(x => x with { Valor = "(QGis) " + x.Valor }).ToList();
        foreach (var medida in MedidasBci(bci))
        {
            if (medida.Rotulo == "Área do terreno") ficha.RemoveAll(x => x.Rotulo == "Área na base");
            if (medida.Rotulo == "Área da unidade") ficha.RemoveAll(x => x.Rotulo == "Área unidade");
            ficha.Insert(0, new(MapaLocalizacao.GrupoAreas, medida.Rotulo, medida.Valor));
        }
        Ficha(s, ficha);
        if (avisoBci is not null) Fonte(s, "Consulta ao BCI", avisoBci);
        s.Append("</div>");
        EdificacoesExistentes(s, b, a, bci);
        CadastroBci(s, bci, complemento);

        // ── cadastro completo ──
        s.Append("<section class=\"bci-bloco\">");
        Secao(s, "CADASTRO IMOBILIÁRIO - QGIS", "Todos os campos preenchidos do registro vigente (documentos pessoais omitidos).");
        static string Grupo(string k) => k switch {
            "logradouro" or "tipo_do_logradouro" or "codigo_logradouro" or "bairro" or "codigo_bairro" or "cep" or "complemento" or "complemento_auxiliar" or "municipio" or "n_metrico" or "loteamento" => "Endereço",
            "nome_do_contribuinte" or "vinculos" or "status_cruzamento_pessoas" or "quantidade_correspondencias_pessoas" or "naturezas_juridicas_encontradas" or "tipos_encontrados" or "nomes_razoes_encontrados" => "Contribuinte e vínculos",
            "regime_tributario" or "simples_nacional" => "Tributação",
            "ocupacao" or "ultilizacao_do_imovel" or "situacao_do_terreno" or "estado_de_conservacao" or "area_unidade_m2" or "area_da_unidade" => "Características do imóvel",
            _ => "Identificação cadastral" };
        var campos = r.Campos.Where(p => !string.IsNullOrWhiteSpace(p.Value) && !Cadastro.Ocultas.Contains(p.Key)).ToLookup(p => Grupo(p.Key));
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
        Secao(s, "MOBILIDADE URBANA", $"Inscrição {r.InscricaoMunicipal} · {r.Endereco}");
        var via = string.Join(" ", new[]{r.Campo("tipo_do_logradouro"),r.Campo("logradouro")}.Where(x=>!string.IsNullOrWhiteSpace(x)));
        var locais = b.Mobilidade.NaTestada(b, a, via, aceitarInscricaoAnterior: true);
        if (locais.Count > 0)
        {
            if (a.Vinculo == VinculoMapa.InscricaoAnterior)
            {
                var ids = locais.Where(t => t.Tabela == "Via").Select(t => t.Id).Distinct().Order().ToArray();
                Fonte(s, "Referência SQLink", (ids.Length > 0 ? $"Trecho(s) {string.Join(", ", ids)}. " : "") +
                    "Trecho localizado pela geometria da inscrição anterior. Correspondência com o lote atual pendente de confirmação.");
            }
            QuadrosPmu(s, locais);
        }
        if (!locais.Any(t => t.Tabela == "Via"))
        {
            var referencia = b.Mobilidade.ReferenciaDoLogradouro(a.Lote, via);
            if (!referencia.Vazia)
            {
                Fonte(s, "Referência por logradouro", via + ". " + MobilidadePmu.GranularidadeLote +
                    (referencia.Distancia is {} d ? $" Trecho de via mais próximo a {M(d)} do lote."
                        : referencia.Proximos.Count == 0 ? " Nenhum trecho desta via no SQLink a até 40 m do lote." : ""));
                foreach (var registro in referencia.Proximos)
                {
                    if (locais.Contains(registro)) continue;
                    Fonte(s, registro.Tabela, registro.Id.Length > 0 ? $"ID {registro.Id}" : "Registro sem ID");
                    QuadrosPmu(s, [registro]);
                }
                if (referencia.Outros.Count > 0)
                    Fonte(s, "Outros trechos da via", $"{referencia.Outros.Count} registro(s) da mesma via no SQLink, sem quadro. " +
                        MobilidadePmu.ListarIds(referencia.Outros) + ".");
            }
            else if (locais.Count == 0) Fonte(s, "SQLink PMU", "Sem trecho georreferenciado confirmado para esta frente e sem correspondência inequívoca pelo nome da via.");
        }
        MemorialBci(s, complemento);

        // ── confrontantes e frente ──
        if (a.Lote is not null)
        {
            Secao(s, "CONFRONTANTES, FRENTE E DIVISAS", "Lotes a menos de 0,5 m do lote consultado, com a divisa comum; a direção é vista do centro do lote. Logradouros a até 40 m (eixo).");
            s.Append("<table class=\"tb\"><colgroup><col style=\"width:8%\"><col style=\"width:14%\"><col><col style=\"width:14%\"></colgroup><thead><tr><th>Nº</th><th>LADO</th><th>CONFRONTANTE (INSCRIÇÃO • ENDEREÇO NO CADASTRO)</th><th class=\"n\">DIVISA</th></tr></thead><tbody>");
            var z = false;
            string Tr() => (z = !z) ? "<tr>" : "<tr class=\"z\">";
            foreach (var f in a.Frentes)
                s.Append($"{Tr()}<td>—</td><td>Frente</td><td>{Html.E(f.Logradouro)} (eixo a {M(f.Distancia)})</td><td class=\"n\">{(f.Testada >= 0.5 ? M(f.Testada) : "—")}</td></tr>");
            foreach (var c in a.Confrontantes)
                s.Append($"{Tr()}<td>{c.Numero}</td><td>{Html.E(c.Direcao)}</td><td>{Html.E(Juntar(c.Inscricao ?? "sem inscrição no desenho", c.Endereco, c.Situacao is { Length: > 0 } st && st != "Ativo" ? st : null))}</td><td class=\"n\">{M(c.Divisa)}</td></tr>");
            if (a.Frentes.Count == 0 && a.Confrontantes.Count == 0) s.Append("<tr><td colspan=\"4\">Nenhum lote nem logradouro encostado ao lote na base.</td></tr>");
            s.Append("</tbody></table>");
        }

        // ── geometria ──
        if (a.Lote is { } geo)
        {
            var coords = geo.NumGeometries == 1 && geo.GetGeometryN(0) is NetTopologySuite.Geometries.Polygon p ? p.ExteriorRing.Coordinates[..^1] : null;
            Secao(s, "GEOMETRIA DO LOTE", $"Coordenadas SIRGAS 2000 / UTM 24S. Área calculada {M2(geo.Area)}; perímetro {M(geo.Length)}; {(coords?.Length.ToString(Br) ?? geo.NumPoints.ToString(Br))} vértices.");
            if (coords is { Length: <= 40 })
            {
                s.Append("<table class=\"tb\"><thead><tr><th>VÉRTICE</th><th class=\"n\">E (m)</th><th class=\"n\">N (m)</th><th class=\"n\">LADO ATÉ O SEGUINTE</th></tr></thead><tbody>");
                for (var i = 0; i < coords.Length; i++)
                {
                    var prox = coords[(i + 1) % coords.Length];
                    s.Append($"<tr{(i % 2 == 1 ? " class=\"z\"" : "")}><td>V{i + 1}</td><td class=\"n\">{coords[i].X.ToString("N2", Br)}</td><td class=\"n\">{coords[i].Y.ToString("N2", Br)}</td><td class=\"n\">{M(coords[i].Distance(prox))}</td></tr>");
                }
                s.Append("</tbody></table>");
            }
        }

        if (a.UnidadesDoTerreno.Count > 0)
        {
            Secao(s, "OUTRAS UNIDADES DO MESMO TERRENO", "Registros vigentes com os mesmos distrito, setor, quadra e lote.");
            s.Append("<table class=\"tb\"><colgroup><col style=\"width:22%\"><col><col style=\"width:18%\"></colgroup><thead><tr><th>INSCRIÇÃO</th><th>ENDEREÇO</th><th>SITUAÇÃO</th></tr></thead><tbody>");
            var n = 0;
            foreach (var u in a.UnidadesDoTerreno.OrderBy(u => u.InscricaoMunicipal, StringComparer.Ordinal)) s.Append($"<tr{(n++ % 2 == 1 ? " class=\"z\"" : "")}><td>{Html.E(u.InscricaoMunicipal)}</td><td>{Html.E(u.Endereco)}</td><td>{Html.E(u.Situacao)}</td></tr>");
            s.Append("</tbody></table>");
        }

        // ── fontes e ressalvas ──
        s.Append("<div class=\"endblk\">");
        Secao(s, "FONTES E REFERÊNCIAS", "Arquivos da base municipal consultados e o método da ligação.");
        s.Append("<div class=\"refs\">");
        var cadastro = new StringBuilder($"{Path.GetFileName(b.Cadastro.Arquivo)} ({b.Cadastro.Origem}, só registros vigentes), linha de origem {r.LinhaFonte}.");
        foreach (var f in b.Cadastro.Fontes) cadastro.Append($" Fonte {f.Arquivo}{(f.ImportadoEmUtc is { } im ? ", importada em " + im : "")}.");
        Fonte(s, "Cadastro", cadastro.ToString());
        foreach (var c in Enum.GetValues<Camada>())
            if (b[c] is { } cam) Fonte(s, FontesQgis.Rotulo(c), $"{cam.Fonte.Relativo} ({cam.Feicoes.Count.ToString("N0", Br)} feições, arquivo de {cam.Fonte.ModificadoUtc.ToLocalTime().ToString("dd/MM/yyyy", Br)}).");
        if (a.NaoConsultadas.Count > 0) Fonte(s, "Não consultadas", $"Ausentes na pasta: {string.Join(", ", a.NaoConsultadas)}.");
        Fonte(s, "Ligação com o desenho", "Inscrição municipal (texto, com os zeros) igual ao campo InscImob dos lotes; sem ela, o lote do mesmo terreno (11 primeiros dígitos).");
        Fonte(s, "Cursos d'água", "Geometria municipal (Hidro_app, eixo); nome pela camada AGERH/GEOBASES só quando um trecho está a até 60 m.");
        Fonte(s, "Mapa", "Mesmo desenho do mapa de localização do relatório técnico de análise (kit PMVNI): zonas, lotes, edificações, ruas, APP indicada na base e referência estimada de 40 m a partir do eixo cadastrado da BR-262. Confirmar a faixa de domínio do trecho com o DNIT.");
        s.Append("</div>");
        Secao(s, "RESSALVAS", "Alcance desta consulta.");
        s.Append("<div class=\"concl\">Relatório de consulta à base municipal: não substitui matrícula, BCI, levantamento topográfico nem análise de projeto. " +
            "A ausência de uma feição na camada não prova a ausência da restrição no terreno. Zona e APP só têm valor de conclusão com o lote identificado com segurança; " +
            "índices urbanísticos dependem da norma vigente e não são calculados aqui.</div></div>");
        s.Append($"<div class=\"rodape\"><span>INSCRIÇÃO {Html.E(r.InscricaoMunicipal)}  •  {geradoEm.ToString("dd/MM/yyyy HH:mm", Br)}</span><span>EDITOR DE RELATÓRIOS PMVNI  •  CONSULTA DE IMÓVEIS</span></div>");
        s.Append("</div></body></html>");
        return s.ToString();
    }

    /// <summary>O cabeçalho do relatório do kit (brasão, órgão e as três faixas), aqui no corpo da primeira página.</summary>
    public static string GerarVia(string nome, string mapa, IReadOnlyList<MobilidadePmu.Registro> registros, byte[]? brasao, string origemSelecao = "Eixo cadastral QGIS", TrechoLogradouro? trecho = null)
    {
        var s = new StringBuilder("<!doctype html><html lang='pt-BR'><meta charset='utf-8'><style>");
        s.Append(CssOficial).Append(CssDaFolha).Append("</style><body><div class='folha'>").Append(Cabecalho(brasao));
        s.Append("<div class='cover'><div class='ttl'><h1>RELATÓRIO DO LOGRADOURO</h1></div><div class='band'><div class='name'>")
            .Append(Html.E(nome)).Append("</div></div></div>");
        Secao(s, "LOCALIZAÇÃO NA BASE MUNICIPAL", origemSelecao + " · Destaque em vermelho no mapa.");
        s.Append($"<img style='width:100%' alt='Feição selecionada no mapa' src='{Html.E(mapa)}'>");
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

    public static string GerarLoteSemCadastro(BaseQgis b, FichaLote ficha, byte[] brasao, bool cotas)
    {
        var lote = ficha.LoteSelecionado ?? throw new InvalidOperationException("Selecione um lote do mapa.");
        var mapa = MapaLocalizacao.Gerar(b, lote.Geometria!, [lote], new OpcoesMapa { ComDonos = false, Cotas = cotas });
        var s = new StringBuilder("<!doctype html><html lang='pt-BR'><meta charset='utf-8'><style>");
        s.Append(CssOficial).Append(CssDaFolha).Append("</style><body><div class='folha'>").Append(Cabecalho(brasao));
        s.Append("<h1>Relatório territorial do lote</h1>");
        Secao(s, "LOTE SELECIONADO NO MAPA", "Sem registro cadastral associado à seleção. Os dados territoriais são da base QGIS.");
        if (ficha.InscricaoFormatada.Length > 0) Fonte(s, "Inscrição no desenho", ficha.InscricaoFormatada);
        s.Append($"<img style='width:100%' alt='Localização do lote selecionado' src='{mapa.SvgUri()}'>");
        Ficha(s, ficha.Linhas.Select(l => new DadoLocalizacao(MapaLocalizacao.GrupoId, l.Rotulo, l.Valor)).ToList());
        return s.Append("</div></body></html>").ToString();
    }

    public static string GerarTerreno(BaseQgis b, IndicacaoTerreno terreno, byte[] brasao)
    {
        var mapa = IndicacaoNoMapa.Gerar(b, terreno, new OpcoesMapa { ComDonos = false, Quadro = CamposDoQuadro.Zoneamento }, null);
        var poligono = IndicacaoNoMapa.Poligono(terreno.Vertices, out var motivo)
            ?? throw new InvalidDataException(motivo);
        var s = new StringBuilder("<!doctype html><html lang='pt-BR'><meta charset='utf-8'><style>");
        s.Append(CssOficial).Append(CssDaFolha).Append("</style><body><div class='folha'>").Append(Cabecalho(brasao));
        s.Append("<h1>Relatório de terreno demarcado</h1>");
        Secao(s, "DEMARCAÇÃO NO MAPA", "Medidas calculadas a partir dos limites traçados no Visualizador QGIS.");
        Fonte(s, "Área desenhada", M2(poligono.Area));
        Fonte(s, "Perímetro desenhado", M(poligono.Length));
        var ponto = poligono.InteriorPoint;
        Fonte(s, "Ponto interior da demarcação", $"E {ponto.X.ToString("N2", Br)} m · N {ponto.Y.ToString("N2", Br)} m · {MapaLocalizacao.Crs}.");
        s.Append($"<img style='width:100%' alt='Localização do terreno demarcado' src='{mapa.SvgUri()}'>");
        var dados = new List<DadoLocalizacao>();
        void Incluir(string rotulo, string valor)
        {
            if (!string.IsNullOrWhiteSpace(valor)) dados.Add(new(MapaLocalizacao.GrupoZona, rotulo, valor));
        }
        Incluir("Zoneamento", mapa.Zona);
        Incluir("Quadra", mapa.Quadra);
        Incluir("Loteamento", mapa.Loteamento);
        Incluir("Perímetro urbano", mapa.PerimetroUrbano);
        Incluir("Área urbana consolidada", mapa.Auc);
        if (mapa.Edificacoes > 0) Incluir("Edificações no mapa", mapa.Edificacoes.ToString(Br));
        Incluir("Vias no entorno", string.Join(" · ", mapa.Ruas.Select(MapaLocalizacao.NomeRua).Distinct()));
        if (dados.Count > 0)
        {
            Secao(s, "REFERÊNCIAS TERRITORIAIS", "Cruzamentos da demarcação com as camadas disponíveis.");
            Ficha(s, dados);
        }
        if (mapa.Camadas.Count > 0) Fonte(s, "Camadas consultadas", string.Join(", ", mapa.Camadas));
        return s.Append("</div></body></html>").ToString();
    }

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
            var nome = campo.Key.Split(" - ", 2).Last().Trim().ToUpper(Br);
            var rotulo = nome switch
            {
                "AREA DO TERRENO" or "ÁREA DO TERRENO" => "Área do terreno",
                "TESTADA DO IMOVEL" or "TESTADA DO IMÓVEL" => "Testada",
                "AREA DA UNIDADE" or "ÁREA DA UNIDADE" => "Área da unidade",
                "AREA TOTAL DA EDIFICACAO" or "ÁREA TOTAL DA EDIFICAÇÃO" => "Área construída",
                _ => null
            };
            if (rotulo is not null && decimal.TryParse(campo.Value, NumberStyles.Number, Br, out var valor))
                yield return new(rotulo, "(BCI) " + valor.ToString("N2", Br) + (rotulo == "Testada" ? " m" : " m²"));
        }
    }

    static void QuadrosPmu(StringBuilder s, IReadOnlyList<MobilidadePmu.Registro> registros)
    {
        var grupos = new Dictionary<string,List<(string Campo,string Valor)>>();
        void Adicionar(string grupo,string campo,string valor)
        {
            if (!grupos.TryGetValue(grupo,out var linhas)) grupos[grupo]=linhas=[];
            if (!linhas.Contains((campo,valor))) linhas.Add((campo,valor));
        }
        foreach(var registro in registros)
        {
            var atributos=registro.Atributos;
            if(registro.Tabela=="Sinalização viária" && atributos.TryGetValue("Placa",out var descricao))
            {
                var codigo=atributos.GetValueOrDefault("Código cadastrado","");
                var grupo=codigo=="R-34" ? "Sinalização cicloviária" : "Sinalização de trânsito";
                Adicionar(grupo,descricao,string.Join(" · ",new[]{codigo,atributos.GetValueOrDefault("Tipo de Sinalização"),atributos.GetValueOrDefault("Tipo de Placa")}.Where(x=>!string.IsNullOrWhiteSpace(x))));
                continue;
            }
            foreach(var (campo,valor) in atributos)
            {
                var grupo=registro.Tabela switch {
                    "Via" when campo.StartsWith("Existência") || campo.Contains("sanitário") || campo.Contains("potável") || campo.Contains("Gás") => "Redes e serviços da via",
                    "Via" => "Características da via",
                    "Calçada" => "Calçada e acessibilidade",
                    _ => registro.Tabela };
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
    static string? CampoBci(IReadOnlyDictionary<string, Dictionary<string, string>>? bci, params string[] nomes)
    {
        if (bci is null) return null;
        static string Chave(string t) => string.Concat(t.Normalize(NormalizationForm.FormD)
            .Where(c => CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)).ToUpperInvariant().Trim();
        var alvos = nomes.Select(Chave).ToHashSet(StringComparer.Ordinal);
        return bci.Where(a => a.Key != DadosBci.AbaCadastro).SelectMany(a => a.Value)
            .Where(p => alvos.Contains(Chave(p.Key.Split(" - ", 2).Last())) && Preenchido(p.Value))
            .Select(p => p.Value.Trim()).FirstOrDefault();
    }

    /// <summary>2026-12-07 (usuário): as edificações existentes reunidas — cada bloco desenhado na base dentro do lote (com a inscrição
    /// do bloco e o cadastro dela) e a edificação do BCI da inscrição consultada, com a comparação da área construída com a projeção.</summary>
    static void EdificacoesExistentes(StringBuilder s, BaseQgis b, AnaliseImovel a, IReadOnlyDictionary<string, Dictionary<string, string>>? bci)
    {
        var r = a.Registro;
        string? Numero(params string[] nomes) => CampoBci(bci, nomes) is { } v && decimal.TryParse(v, NumberStyles.Number, Br, out var n) && n > 0 ? M2((double)n) : null;
        var doBci = new List<(string Rotulo, string Valor)>();
        void Bci(string rotulo, string? valor) { if (!string.IsNullOrWhiteSpace(valor)) doBci.Add((rotulo, valor)); }
        Bci("Área total da edificação", Numero("AREA TOTAL DA EDIFICACAO"));
        Bci("Área da unidade", Numero("AREA DA UNIDADE"));
        string? Contagem(params string[] nomes) => CampoBci(bci, nomes) is { } v
            ? decimal.TryParse(v, NumberStyles.Number, Br, out var n) ? n.ToString("0.##", Br) : v : null;   // "1,000000" → "1"
        Bci("Nº de pavimentos", Contagem("Nº DE PAVIMENTOS", "N DE PAVIMENTOS", "NUMERO DE PAVIMENTOS"));
        Bci("Nº de unidades construídas", Contagem("Nº DE UNIDADES CONSTRUIDAS", "N DE UNIDADES CONSTRUIDAS"));
        Bci("Ano de construção", Contagem("ANO DE CONSTRUCAO"));
        Bci("Caracterização", CampoBci(bci, "CARACTERIZACAO"));
        Bci("Tipo de construção", CampoBci(bci, "TIPO DE CONSTRUCAO"));
        Bci("Estrutura", CampoBci(bci, "ESTRUTURA"));
        Bci("Cobertura", CampoBci(bci, "COBERTURA"));
        Bci("Posição", CampoBci(bci, "POSICAO"));
        Bci("Estado de conservação", CampoBci(bci, "ESTADO DE CONSERVACAO"));
        Bci("Situação do imóvel", CampoBci(bci, "SITUACAO DO IMOVEL"));
        var semCamada = b[Camada.Edificacoes] is null;
        if (a.Lote is null && doBci.Count == 0) return;

        s.Append("<section class=\"bci-bloco\">");
        Secao(s, "EDIFICAÇÕES EXISTENTES", "Projeção das edificações desenhadas no lote na base municipal (QGIS) e a edificação registrada no BCI da inscrição consultada.");
        var projecao = a.Edificacoes.Sum(e => e.AreaNoLote);
        if (a.Lote is not null)
        {
            s.Append("<table class=\"tb\"><colgroup><col style=\"width:6%\"><col style=\"width:21%\"><col><col style=\"width:15%\"><col style=\"width:15%\"></colgroup><thead><tr><th>Nº</th><th>INSCRIÇÃO DO BLOCO</th><th>CADASTRO DA INSCRIÇÃO (QGIS)</th><th style=\"text-align:right\">ÁREA DA UNIDADE</th><th style=\"text-align:right\">PROJEÇÃO NO LOTE</th></tr></thead><tbody>");
            if (QuadroEdificacoes.Montar(b, a.Edificacoes.Select(e => (e.Inscricao, e.AreaNoLote)), r.InscricaoMunicipal) is { } quadro)
            {
                foreach (var l in quadro.Linhas)
                    s.Append($"<tr{(l.Numero % 2 == 0 ? " class=\"z\"" : "")}><td>{l.Numero}</td><td>{Html.E(l.Inscricao)}{(l.Consultada ? " <i class=\"lchip g\">ESTA</i>" : "")}</td>" +
                        $"<td>{Html.E(l.Cadastro)}</td><td class=\"n\">{l.AreaUnidade}</td><td class=\"n\">{l.Projecao}</td></tr>");
                s.Append($"<tr class=\"z\"><td colspan=\"3\"><b>{Html.E(quadro.Total)}</b></td><td class=\"n\"><b>{quadro.TotalAreaUnidades}</b></td><td class=\"n\"><b>{quadro.TotalProjecao}</b></td></tr>");
            }
            else
                s.Append($"<tr><td colspan=\"5\">{(semCamada ? "Camada de edificações indisponível na base consultada." : "Nenhuma edificação desenhada no lote na base.")}</td></tr>");
            s.Append("</tbody></table>");
        }
        if (doBci.Count > 0)
        {
            s.Append($"<table class=\"lft bci-pares\"><colgroup><col style=\"width:32%\"><col></colgroup><thead><tr><th colspan=\"2\"><i class=\"lchip fonte\">BCI</i> {RotuloIlustrado("Edificação no BCI · inscrição " + r.InscricaoMunicipal)}</th></tr></thead><tbody>");
            foreach (var (rotulo, valor) in doBci)
                s.Append($"<tr><td class=\"lfl\">{RotuloIlustrado(rotulo)}</td><td class=\"lfv\"><b>{Html.E(valor)}</b></td></tr>");
            s.Append("</tbody></table>");
        }
        if (CampoBci(bci, "AREA TOTAL DA EDIFICACAO") is { } total && decimal.TryParse(total, NumberStyles.Number, Br, out var construida) && construida > 0 && projecao > 0)
            Fonte(s, "Área construída × projeção", $"BCI: {M2((double)construida)} de área construída; base: {M2(projecao)} de projeção no lote. " +
                "A área do BCI soma todos os pavimentos da inscrição; a projeção é só a cobertura desenhada. Diferença grande pede conferência no local ou no projeto.");
        else if (doBci.Count == 0 && bci is not null)
            Fonte(s, "Edificação no BCI", "A ficha do BCI desta inscrição não tem área construída nem dados da edificação preenchidos.");
        s.Append("</section>");
    }

    static void CadastroBci(StringBuilder s, IReadOnlyDictionary<string, Dictionary<string, string>>? bci, IReadOnlyDictionary<string, string>? complemento)
    {
        var secoes = complemento?.Where(p => !EhMemorialBci(p.Key) && Preenchido(p.Value)).ToArray() ?? [];
        if (bci is not { Count: > 0 } && secoes.Length == 0) return;
        s.Append("<section class=\"bci-bloco\">");
        Secao(s, "CADASTRO IMOBILIÁRIO - BCI", "Ficha do Contribuinte e boletim cadastral do imóvel.");
        s.Append("<div class=\"bci-legenda\"><span><i class=\"bci-sinal bci-sim\">✓</i> Sim</span><span><i class=\"bci-sinal bci-nao\">✕</i> Não</span></div>");
        if (bci is not null)
            foreach (var (aba, campos) in bci)
            {
                // 2026-12-03 (usuário): o cabeçalho do GPI saía com os identificadores internos como rótulo ("Gpi - trbcontribuintecadastro…").
                // Dele entram só os campos reconhecidos, com o rótulo legível da ficha (os mesmos de DadosBci.Linhas); o resto fica fora.
                var doCadastro = aba == DadosBci.AbaCadastro;
                var itens = doCadastro
                    ? DadosBci.Linhas(bci).Where(l => l.Rotulo is "Contribuinte" or "Endereço" or "Bairro" or "Situação" or "Quadra e lote" or "Loteamento")
                        .Select(l => KeyValuePair.Create(l.Rotulo, l.Valor.StartsWith("(BCI) ", StringComparison.Ordinal) ? l.Valor[6..] : l.Valor)).ToArray()
                    : campos.Where(p => Preenchido(p.Value)).ToArray();
                if (doCadastro)
                {
                    // Os campos lidos pelo rótulo da tela ("GPI - Rótulo - Observação") já têm nome legível: entram com ele, sem repetir
                    // o que as linhas reconhecidas já mostram. Os identificadores internos (tid) ficam fora.
                    const string prefixo = "GPI - Rótulo - ";
                    var mostrados = itens.Select(i => i.Value.Trim()).ToHashSet(StringComparer.OrdinalIgnoreCase);
                    itens = [.. itens, .. campos.Where(p => p.Key.StartsWith(prefixo, StringComparison.Ordinal) && p.Key.Length > prefixo.Length
                            && Preenchido(p.Value) && DadosBci.CampoDoCadastro(p.Key)
                            && !System.Text.RegularExpressions.Regex.IsMatch(p.Key, @"CPF|CNPJ|RG|Documento|Identidade", System.Text.RegularExpressions.RegexOptions.IgnoreCase)   // documentos pessoais não vão ao relatório
                            && !itens.Any(i => i.Value.Contains(p.Value.Trim(), StringComparison.OrdinalIgnoreCase))
                            && mostrados.Add(p.Value.Trim()))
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
            var legenda = LegendaBci(titulo);
            var vinculos = legenda is "Vínculo" or "Vínculos";
            s.Append($"<table class=\"lft bci-pares\"><colgroup><col style=\"width:32%\"><col></colgroup><thead><tr><th colspan=\"2\"><i class=\"lchip fonte\">BCI</i> {RotuloIlustrado(legenda)}</th></tr>");
            if (vinculos)
                s.Append($"<tr><th>{RotuloIlustrado("Contribuinte")}</th><th>{RotuloIlustrado("Vínculo")}</th></tr>");
            s.Append("</thead><tbody>");
            foreach (var linha in texto.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
                ComplementoLinhaBci(s, linha, legenda, vinculos);
            s.Append("</tbody></table>");
        }
        s.Append("</section>");
    }

    static void ComplementoLinhaBci(StringBuilder s, string linha, string legenda, bool vinculos)
    {
        var partes = System.Text.RegularExpressions.Regex.Split(linha, @"\s{2,}");
        void Par(string rotulo, string valor) =>
            s.Append($"<tr><td class=\"lfl\">{RotuloIlustrado(SemDocumentos(rotulo))}</td><td class=\"lfv\"><b>{Html.E(SemDocumentos(valor))}</b></td></tr>");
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
        s.Append($"<div class=\"ic {cor}\"><h4>{RotuloIlustrado(titulo)}</h4>{ValorComFonte(destaque)}<span>{Html.E(apoio)}</span></div>");

    static void Secao(StringBuilder s, string titulo, string texto) =>
        s.Append($"<div class=\"sec brk\"><div><h2>{RotuloIlustrado(titulo)}</h2><p>{Html.E(texto)}</p></div></div>");

    static void Fonte(StringBuilder s, string rotulo, string texto) =>
        s.Append($"<div class=\"rf\"><b>{RotuloIlustrado(rotulo)}</b><p>{Html.E(texto)}</p></div>");

    /// <summary>A ficha da localização: os dados do mapa do kit, com o que a consulta sabe a mais (inscrição reduzida, áreas calculada e
    /// da unidade, zonas por parte do lote, situação do registro consultado) e a etiqueta do vínculo. Rótulos curtos: o modelo não os quebra.</summary>
    internal static List<DadoLocalizacao> DadosDaFicha(AnaliseImovel a, MapaGerado? mapa)
    {
        var r = a.Registro;
        var d = mapa?.Dados.ToList() ?? [];
        const string id = MapaLocalizacao.GrupoId, ar = MapaLocalizacao.GrupoAreas, zc = MapaLocalizacao.GrupoZona, ce = MapaLocalizacao.GrupoCadastro;
        int Onde(string grupo, string rotulo) => d.FindIndex(x => x.Grupo == grupo && x.Rotulo == rotulo);
        void Depois(string grupo, string rotulo, DadoLocalizacao novo)
        {
            var i = Onde(grupo, rotulo);
            if (i >= 0) d.Insert(i + 1, novo);
            else if (d.FindLastIndex(x => x.Grupo == grupo) is var u && u >= 0) d.Insert(u + 1, novo);
            else d.Add(novo);
        }

        if (mapa is null)
        {
            if (r.Endereco.Length > 0) d.Add(new(id, "Endereço", Juntar([r.Endereco, r.Bairro], ", ")));
            if (r.Contribuinte.Trim().Length > 0) d.Add(new(id, "Proprietário", r.Contribuinte.Trim()));
            d.Add(new(id, "Inscrição", r.InscricaoMunicipal, "SEM LOTE NO MAPA", "r"));
            d.Add(new(ce, "Parcelamento", r.Campo("loteamento") is { } lot ? $"Loteamento {lot} (cadastro)" : "Sem loteamento no cadastro", Nota: "Indício; a regularidade se comprova pela matrícula."));
        }
        else
        {
            // A inscrição é a do registro consultado; a etiqueta diz se o desenho é mesmo o dela.
            var i = Onde(id, "Inscrição");
            var inscricao = new DadoLocalizacao(id, "Inscrição", r.InscricaoMunicipal, a.Conclusivo ? "CONFERE" : "A CONFIRMAR", a.Conclusivo ? "g" : "a",
                a.Conclusivo ? null : $"{TextosConsulta.Rotulo(a.Vinculo)}; no desenho: {(mapa.Inscricao.Length > 0 ? mapa.Inscricao : "sem inscrição")}.");
            if (i >= 0) d[i] = inscricao; else d.Add(inscricao);
            Depois(ar, "Área na base", new(ar, "Área calculada", M2(mapa.AreaGeometria)));
            if (a.Zonas.Count > 1 && Onde(zc, "Zona (2025)") is var iz && iz >= 0)
                d[iz] = d[iz] with { Valor = string.Join(" · ", a.Zonas.Select(z => $"{z.Zona} {Pc(z.Percentual)}")), Nota = "Lote em mais de uma zona da base." };
        }
        if (r.Campo("inscricao_reduzida") is { } red) Depois(id, "Inscrição", new(id, "Reduzida", red));
        var areaUnidade = AnaliseImovel.Numero(r.Campo("area_unidade_m2")) is { } au ? M2(au) : r.Campo("area_da_unidade");
        if (areaUnidade is not null) Depois(ar, "Área calculada", new(ar, "Área unidade", areaUnidade, Nota: "Área da unidade no cadastro, não a do terreno."));
        // A situação é a do registro consultado (o kit lê a do lote desenhado, que pode ser de outra unidade).
        var situacao = Juntar([r.Situacao, r.Campo("ocupacao"), r.Campo("matricula") is { } mt ? "matrícula " + mt : null], " · ");
        if (situacao.Length > 0)
        {
            var novo = new DadoLocalizacao(ce, "Situação", situacao);
            if (Onde(ce, "Situação") is var isit && isit >= 0) d[isit] = novo;
            else if (d.FindIndex(x => x.Grupo == ce) is var ic && ic >= 0) d.Insert(ic, novo);
            else d.Add(novo);
        }
        if (a.UnidadesDoTerreno.Count > 0) d.Add(new(ce, "Unidades", $"{a.UnidadesDoTerreno.Count + 1} no mesmo terreno"));
        var lote = Onde(id, "Lote / quadra");
        if (lote >= 0 && d[lote].Valor.StartsWith("s/ nº", StringComparison.Ordinal) &&
            r.InscricaoMunicipal is { Length: 14 } inscricaoLote && inscricaoLote.All(char.IsAsciiDigit))
            d[lote] = new(id, "Lote / quadra cadastral", $"{inscricaoLote.Substring(7, 4)} / {inscricaoLote.Substring(4, 3)}",
                Nota: "Conforme a inscrição municipal. Número do endereço: " + (r.Campo("n_metrico") ?? "sem informação") + ".");
        return d;
    }

    /// <summary>A ficha em duas tabelas (Identificação + Cadastro e entorno | Áreas e edificação + Zona e condicionantes), como o molde.</summary>
    static void Ficha(StringBuilder s, List<DadoLocalizacao> dados)
    {
        s.Append("<div class=\"lficha\">");
        foreach (var titulo in new[] { MapaLocalizacao.GrupoId, MapaLocalizacao.GrupoCadastro, MapaLocalizacao.GrupoAreas, MapaLocalizacao.GrupoZona })
        {
            var linhas = dados.Where(x => x.Grupo == titulo).ToList();
            if (linhas.Count == 0) continue;
            s.Append("<table class=\"lft\"><colgroup><col style=\"width:32%\"><col></colgroup><tbody>");
            s.Append($"<tr class=\"lfh\"><th colspan=\"2\">{RotuloIlustrado(titulo)}</th></tr>");
            foreach (var x in linhas)
                s.Append($"<tr><td class=\"lfl\">{RotuloIlustrado(x.Rotulo)}</td><td class=\"lfv\">{(x.Chip is null ? "" : $"<i class=\"lchip {x.Alerta}\">{Html.E(x.Chip)}</i>")}{ValorComFonte(x.Valor)}{(x.Nota is null ? "" : $"<small>{Html.E(x.Nota)}</small>")}</td></tr>");
            s.Append("</tbody></table>");
        }
        s.Append("</div>");
    }

    /// <summary>CPF e CNPJ escritos com pontuação (em campos como "Vínculos") saem do relatório: minimização de dados pessoais.</summary>
    public static string SemDocumentos(string? s) => s is null ? "" : System.Text.RegularExpressions.Regex.Replace(s,
        @"\b\d{2}\.\d{3}\.\d{3}/\d{4}-\d{2}\b|\b\d{3}\.\d{3}\.\d{3}-\d{2}\b", "[documento omitido]");

    static string Juntar(params string?[] partes) => Juntar(partes, " • ");
    static string Juntar(string?[] partes, string sep) => string.Join(sep, partes.Where(p => !string.IsNullOrWhiteSpace(p)));
}
