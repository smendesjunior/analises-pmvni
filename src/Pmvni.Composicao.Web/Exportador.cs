using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Pmvni.Composicao;

namespace Pmvni.Composicao.Web;

/// <summary>Exportação do relatório em PDF: compõe num <see cref="HostOculto"/> novo, recusa se houver estouro, imprime o
/// <b>mesmo</b> DOM composto (sem recompor), confere páginas do PDF = folhas e grava o recibo do editor ao lado do PDF.</summary>
public static class Exportador
{
    const int LarguraHostPx = 1024, AlturaHostPx = 1400;
    const int VersaoRecibo = 1;

    /// <summary>Recibo do PDF: <c>relatorio.pdf</c> → <c>relatorio.recibo-editor.json</c> (como o <c>DADOS.recibo.json</c> do kit).</summary>
    public static string CaminhoReciboDe(string caminhoPdf) => Path.ChangeExtension(Path.GetFullPath(caminhoPdf), ".recibo-editor.json");

    public static async Task<ResultadoExportacao> ExportarAnaliseAsync(string caminhoDados, string caminhoPdf, bool impressaoNativa = false)
    {
        DestinosAnalise.Conferir(caminhoDados, caminhoPdf);
        var bytes = await File.ReadAllBytesAsync(caminhoDados);
        var modelo = ModeloOficial.Carregar();
        var cfg = ConfigFolhas.PadraoDeBytes(modelo, bytes);
        var render = RelatorioRenderer.Renderizar(bytes, caminhoDados, new OpcoesRender(false, false,
            ImagensSoNaPasta: true, UsarProfissionalLocal: false), modelo);
        if (!render.Ok) throw new ConferenciaFinalException(render.Erros);
        return await ExportarRenderAsync(render, cfg, caminhoPdf, bytes, modelo, false, null, null, impressaoNativa);
    }

    /// <summary>Exporta o relatório revisado. Diferenças de diagramação em relação à tela geram avisos no Editor e no recibo.</summary>
    public static Task<ResultadoExportacao> ExportarPreparadoAsync(Preparado preparado, string destino,
        ModeloCarregado modelo, string sha256Pacote, PlanoQuebras? planoTela = null) =>
        ExportarRenderAsync(preparado.Render, preparado.Config, destino, preparado.Dados, modelo,
            preparado.ErrosFinais.Count > 0, planoTela, sha256Pacote, conferenciaConsultiva: true);

    public static async Task ConferirPdfAnaliseAsync(string caminhoDados, string caminhoPdf)
    {
        var bytes = await File.ReadAllBytesAsync(caminhoDados);
        var modelo = ModeloOficial.Carregar();
        var render = RelatorioRenderer.Renderizar(bytes, caminhoDados, new OpcoesRender(false, false,
            ImagensSoNaPasta: true, UsarProfissionalLocal: false), modelo);
        if (!render.Ok) throw new ConferenciaFinalException(render.Erros);
        await using var host = await HostOculto.CriarAsync(LarguraHostPx, AlturaHostPx);
        var doc = host.Documento;
        await doc.CarregarAsync(render, ConfigFolhas.PadraoDeBytes(modelo, bytes));
        var composicao = await doc.ComporDetalhadoAsync();
        if (composicao.Plano.Estouros.Count > 0) throw new ExportacaoRecusadaException(composicao.Plano.Estouros);
        var campos = await doc.CamposParaImpressaoAsync();
        var pdf = await File.ReadAllBytesAsync(caminhoPdf);
        var info = InfoPdf.Ler(pdf);
        if (Math.Abs(info.LarguraMm - 210) > 1 || Math.Abs(info.AlturaMm - 297) > 1 || info.Paginas != composicao.Folhas)
            throw new InvalidDataException("O formato ou o número de páginas diverge da composição do Editor.");
        ConferenciaImpressao.Conferir(pdf, campos);
    }

    /// <summary>Exporta <paramref name="r"/> para <paramref name="caminhoPdf"/>. <paramref name="caminhoDados"/> é o dados.json
    /// que gerou o render (o recibo leva o sha256 dos bytes dele); <paramref name="modelo"/>, o modelo oficial verificado
    /// (padrão: <see cref="ModeloOficial.Carregar"/>); <paramref name="rascunho"/> vai para o recibo (o render aceitou campos
    /// [ ] em aberto). Com estouro no plano, lança <see cref="ExportacaoRecusadaException"/> sem gravar nada. PDF e recibo só
    /// são gravados depois de conferidos. O app usa <see cref="ExportarPreparadoAsync"/>.</summary>
    public static async Task<ResultadoExportacao> ExportarAsync(ResultadoRender r, ConfigFolhas cfg, string caminhoPdf, string caminhoDados,
        ModeloCarregado? modelo = null, bool rascunho = true)
    {
        ArgumentException.ThrowIfNullOrEmpty(caminhoDados);
        return await ExportarAsync(r, cfg, caminhoPdf, await File.ReadAllBytesAsync(caminhoDados), modelo ?? ModeloOficial.Carregar(), rascunho);
    }

    /// <summary>O Verificador entrega os bytes que usou para compor o corpo e o cabeçalho. O recibo não relê o disco.</summary>
    internal static Task<ResultadoExportacao> ExportarAsync(ResultadoRender r, ConfigFolhas cfg, string caminhoPdf, byte[] dados,
        ModeloCarregado modelo, bool rascunho) =>
        ExportarRenderAsync(r, cfg, caminhoPdf, dados, modelo, rascunho, null, null);

    /// <summary>Compõe <paramref name="r"/> num host novo e, se <paramref name="planoTela"/> vier, recusa com
    /// <see cref="ExportacaoDivergenteException"/> outro HTML. Diferenças de diagramação só geram avisos quando
    /// <paramref name="conferenciaConsultiva"/> é verdadeira. <paramref name="dados"/>: os bytes exatos que geraram <paramref name="r"/> (sha256 do recibo);
    /// <paramref name="sha256Pacote"/>, quando vem, entra no recibo (o pacote .rpmvni de onde os dados efetivos saíram).</summary>
    static async Task<ResultadoExportacao> ExportarRenderAsync(ResultadoRender r, ConfigFolhas cfg, string caminhoPdf, byte[] dados,
        ModeloCarregado modelo, bool rascunho, PlanoQuebras? planoTela, string? sha256Pacote, bool impressaoNativa = false, bool conferenciaConsultiva = false)
    {
        ArgumentNullException.ThrowIfNull(r);
        ArgumentNullException.ThrowIfNull(cfg);
        ArgumentException.ThrowIfNullOrEmpty(caminhoPdf);
        if (r.SomenteDiagnostico) throw new ConferenciaFinalException([ResultadoRender.AvisoDiagnostico]);
        if (!r.Ok) throw new ArgumentException("Render com erros de conferência não pode ser exportado: " + string.Join("; ", r.Erros), nameof(r));
        var shaHtml = PlanoQuebras.Sha256De(r.Html);
        if (planoTela is not null && !string.Equals(planoTela.Sha256Html, shaHtml, StringComparison.Ordinal))
            throw new ExportacaoDivergenteException(ExportacaoDivergenteException.ArquivoMudou);
        var pdfFinal = Path.GetFullPath(caminhoPdf);
        var reciboFinal = CaminhoReciboDe(pdfFinal);

        var avisos = new List<string>();
        byte[] pdf;
        InfoPdf info;
        PlanoQuebras plano;
        int folhas;
        string webview2;
        await using (var host = await HostOculto.CriarAsync(LarguraHostPx, AlturaHostPx))
        {
            var doc = host.Documento;
            await doc.CarregarAsync(r, cfg);
            var c = await doc.ComporDetalhadoAsync();
            if (planoTela is not null && !MesmasFolhas(planoTela, c.Plano))
            {
                if (!conferenciaConsultiva)
                    throw new ExportacaoDivergenteException(ExportacaoDivergenteException.ComposicaoDiferente);
                avisos.Add("A diagramação do PDF difere da tela. Confira as quebras de página, a escala e o tamanho das figuras.");
            }
            if (c.Plano.Estouros.Count > 0)
            {
                var excesso = new ExportacaoRecusadaException(c.Plano.Estouros);
                if (!conferenciaConsultiva) throw excesso;
                avisos.Add("Há conteúdo que excede os limites da folha.");
            }
            plano = c.Plano;
            folhas = c.Folhas;
            webview2 = await doc.VersaoWebView2Async();
            TrechoImpresso[][]? campos = null;
            try { if (!rascunho) campos = await doc.CamposParaImpressaoAsync(); }
            catch (Exception) when (conferenciaConsultiva) { avisos.Add("Não foi possível medir os campos para conferência."); }
            pdf = impressaoNativa ? await doc.ImprimirPelaApiNativaAsync()
                                  : await doc.ImprimirPdfAsync();
            info = InfoPdf.Ler(pdf);
            if (conferenciaConsultiva && info.Paginas == folhas + 1)
            {
                try
                {
                    if (ConferenciaImpressao.SobraFundoBranco(pdf, folhas))
                    {
                        var semSobra = await doc.ImprimirPdfAsync($"1-{folhas}");
                        var infoSemSobra = InfoPdf.Ler(semSobra);
                        if (infoSemSobra.Paginas == folhas)
                        {
                            pdf = semSobra;
                            info = infoSemSobra;
                        }
                    }
                }
                catch (Exception) { avisos.Add("Confira a última página do PDF."); }
            }
            try { if (campos is not null) await Task.Run(() => ConferenciaImpressao.Conferir(pdf, campos)); }
            catch (Exception) when (conferenciaConsultiva) { avisos.Add("Confira visualmente a posição dos campos no PDF."); }
        }

        if (info.Paginas != folhas && conferenciaConsultiva)
            avisos.Add($"A composição contém {folhas} folhas e o PDF contém {info.Paginas} páginas.");
        else if (info.Paginas != folhas)
            throw new InvalidDataException($"O PDF saiu com {info.Paginas} página(s) para {folhas} folha(s) compostas; nada foi gravado.");
        var sha256Pdf = Hex(SHA256.HashData(pdf));

        // Dictionary preserva a ordem de inserção (só se acrescenta): o recibo sai com as chaves nesta ordem.
        var recibo = new Dictionary<string, object?>
        {
            ["recibo_versao"] = VersaoRecibo,
            ["modelo_revisao"] = int.Parse(modelo.Revisao, CultureInfo.InvariantCulture),
            ["sha256_modelo"] = new SortedDictionary<string, string>(modelo.Sha256.ToDictionary(p => p.Key, p => p.Value), StringComparer.Ordinal),
            ["sha256_dados"] = Hex(SHA256.HashData(dados)),
        };
        if (sha256Pacote is not null) recibo["sha256_pacote"] = sha256Pacote;
        recibo["sha256_html"] = shaHtml;
        recibo["rascunho"] = rascunho;
        recibo["plano_versao"] = plano.Versao;
        recibo["webview2"] = webview2;
        recibo["sha256_pdf"] = sha256Pdf;
        recibo["folhas"] = info.Paginas;
        if (avisos.Count > 0) recibo["avisos_impressao"] = avisos;
        recibo["gerado_em"] = DateTimeOffset.UtcNow.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);
        // Tamanho medido no MediaBox do PDF (não faz parte da lista do brief; registrado para a calibração da página).
        recibo["pagina_mm"] = new { largura = Math.Round(info.LarguraMm, 3), altura = Math.Round(info.AlturaMm, 3) };
        Directory.CreateDirectory(Path.GetDirectoryName(pdfFinal)!);
        await GravarAsync(pdfFinal, pdf, reciboFinal, JsonSerializer.SerializeToUtf8Bytes(recibo, new JsonSerializerOptions { WriteIndented = true }));
        return new ResultadoExportacao(pdfFinal, reciboFinal, info.Paginas, info.LarguraMm, info.AlturaMm, sha256Pdf, plano) { Avisos = avisos };
    }

    /// <summary>Exportação final estrita: lê o dados.json UMA vez, renderiza esses bytes SEM rascunho (a conferência do kit
    /// recusa campos entre colchetes ainda não preenchidos) e só então exporta; o recibo leva o sha256 desses mesmos bytes.
    /// <paramref name="planoTela"/> é o plano das folhas que a tela mostra (D2: o PDF é a impressão delas): se o HTML final
    /// não for o da tela (o arquivo ou uma imagem mudou depois de aberto) ou a composição da exportação não der os mesmos
    /// inícios de folha e a mesma escala, lança <see cref="ExportacaoDivergenteException"/>. Com erros de conferência lança
    /// <see cref="ConferenciaFinalException"/>. Em toda recusa, nada é gravado. A tela pode abrir em rascunho (é só uma
    /// visão), mas o PDF final nunca sai com "[...]".</summary>
    public static async Task<ResultadoExportacao> ExportarFinalAsync(string caminhoDados, ConfigFolhas cfg, string caminhoPdf, PlanoQuebras planoTela,
        ModeloCarregado? modelo = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(caminhoDados);
        var bytes = await Task.Run(() => File.ReadAllBytes(Path.GetFullPath(caminhoDados)));
        return await ExportarFinalAsync(bytes, caminhoDados, cfg, caminhoPdf, planoTela, modelo);
    }

    /// <summary>Como a versão por caminho, com os bytes do dados.json já em mãos (o dados.json efetivo gerado do pacote, que não
    /// é um arquivo): <paramref name="caminhoDados"/> só dá a pasta das imagens (não precisa existir). O recibo leva o sha256 de
    /// <paramref name="bytesDados"/> e, se informado, <c>sha256_pacote</c> (<paramref name="sha256Pacote"/>: o .rpmvni de origem).</summary>
    public static async Task<ResultadoExportacao> ExportarFinalAsync(byte[] bytesDados, string caminhoDados, ConfigFolhas cfg, string caminhoPdf,
        PlanoQuebras planoTela, ModeloCarregado? modelo = null, string? sha256Pacote = null, bool permitirIncompleto = false)
    {
        ArgumentNullException.ThrowIfNull(bytesDados);
        ArgumentException.ThrowIfNullOrEmpty(caminhoDados);
        ArgumentNullException.ThrowIfNull(planoTela);
        modelo ??= ModeloOficial.Carregar();
        var m = modelo;
        // Com o pacote de origem (o app), as imagens só podem vir da pasta de trabalho dele (assets\), nunca de fora.
        var op = new OpcoesRender(false, false, ImagensSoNaPasta: sha256Pacote is not null, EditarTextos: sha256Pacote is not null);
        var final = await Task.Run(() => RelatorioRenderer.Renderizar(bytesDados, caminhoDados, op, m));
        var rascunho = false;
        // 2026-11-29: com permitirIncompleto (o app), o relatório incompleto sai assim mesmo, como a tela o mostra (render em rascunho,
        // com os campos [ ] em aberto); o recibo registra "rascunho": true. Só um erro que nem o rascunho aceita recusa.
        if (!final.Ok && permitirIncompleto)
        {
            var emRascunho = await Task.Run(() => RelatorioRenderer.Renderizar(bytesDados, caminhoDados, op with { Rascunho = true }, m));
            if (emRascunho.Ok) { final = emRascunho; rascunho = true; }
        }
        if (!final.Ok) throw new ConferenciaFinalException(final.Erros);
        return await ExportarRenderAsync(final, cfg, caminhoPdf, bytesDados, m, rascunho, planoTela, sha256Pacote);
    }

    /// <summary>Compara HTML, inícios de folha, escala de impressão e alturas aplicadas a cada figura.</summary>
    internal static bool MesmasFolhas(PlanoQuebras tela, PlanoQuebras exportacao) =>
        string.Equals(tela.Sha256Html, exportacao.Sha256Html, StringComparison.Ordinal)
        && tela.Escala.Equals(exportacao.Escala)
        && tela.InicioDasFolhas.SequenceEqual(exportacao.InicioDasFolhas)
        && (tela.Figuras ?? []).SequenceEqual(exportacao.Figuras ?? []);

    static string Hex(byte[] b) => Convert.ToHexStringLower(b);

    /// <summary>Publica PDF e recibo juntos. Se a troca do recibo falhar, restaura o PDF anterior.</summary>
    static async Task GravarAsync(string pdfFinal, byte[] pdf, string reciboFinal, byte[] recibo)
    {
        pdfFinal = ArquivoGerado.Caminho(pdfFinal);
        reciboFinal = ArquivoGerado.Caminho(reciboFinal);
        var sufixo = "." + Guid.NewGuid().ToString("N");
        var pdfTemporario = pdfFinal + sufixo + ".TMP";
        var reciboTemporario = reciboFinal + sufixo + ".TMP";
        var anterior = pdfFinal + sufixo + ".BAK";
        // Exportações simultâneas para este recibo não podem intercalar as trocas ou desfazer a outra.
        using var trava = new FileStream(reciboFinal + ".LOCK", FileMode.CreateNew, FileAccess.Write,
            FileShare.None, 1, FileOptions.DeleteOnClose);
        try
        {
            await PrepararArquivoAsync(pdfTemporario, pdf);
            await PrepararArquivoAsync(reciboTemporario, recibo);
            var haviaPdf = File.Exists(pdfFinal);
            if (haviaPdf) File.Replace(pdfTemporario, pdfFinal, anterior, ignoreMetadataErrors: true);
            else File.Move(pdfTemporario, pdfFinal);
            try
            {
                File.Move(reciboTemporario, reciboFinal, overwrite: true);
            }
            catch
            {
                if (haviaPdf) File.Move(anterior, pdfFinal, overwrite: true);
                else File.Delete(pdfFinal);
                throw;
            }
            if (haviaPdf) File.Delete(anterior);
        }
        finally
        {
            File.Delete(pdfTemporario);
            File.Delete(reciboTemporario);
        }
    }

    static async Task PrepararArquivoAsync(string temporario, byte[] conteudo)
    {
        await using var fs = new FileStream(temporario, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, useAsync: true);
        await fs.WriteAsync(conteudo);
        fs.Flush(flushToDisk: true);
    }
}

/// <summary>PDF exportado: caminhos, folhas (= páginas), tamanho da página medido no PDF (mm), sha256 do PDF e o plano usado.</summary>
public sealed record ResultadoExportacao(string CaminhoPdf, string CaminhoRecibo, int Folhas, double LarguraPaginaMm, double AlturaPaginaMm,
    string Sha256Pdf, PlanoQuebras Plano)
{
    public IReadOnlyList<string> Avisos { get; init; } = [];
}

/// <summary>Exportação final recusada: a conferência do kit (sem rascunho) achou erros, como campos [ ] não preenchidos.</summary>
public sealed class ConferenciaFinalException(IReadOnlyList<string> erros) : InvalidOperationException("Exportação recusada pela conferência do kit: " + string.Join(" ", erros))
{
    public IReadOnlyList<string> Erros { get; } = erros;
}

/// <summary>Exportação recusada porque o PDF não seria o que a tela mostra: o arquivo (ou uma imagem) mudou desde que foi
/// aberto, ou a composição da exportação deu outras folhas. A mensagem não cita conteúdo.</summary>
public sealed class ExportacaoDivergenteException(string mensagem) : InvalidOperationException(mensagem)
{
    public const string ArquivoMudou = "O arquivo mudou desde que foi aberto; reabra antes de exportar.";
    public const string ComposicaoDiferente = "A exportação compôs folhas diferentes das que estão na tela; reabra antes de exportar.";
}

/// <summary>Exportação recusada porque o plano tem estouros (bloco maior que a página). A mensagem cita só folha, ref e
/// medidas, nunca o texto do conteúdo.</summary>
public sealed class ExportacaoRecusadaException(IReadOnlyList<Estouro> estouros) : InvalidOperationException(Mensagem(estouros))
{
    public IReadOnlyList<Estouro> Estouros { get; } = estouros;

    static readonly CultureInfo Br = CultureInfo.GetCultureInfo("pt-BR");

    static string Mensagem(IReadOnlyList<Estouro> estouros) =>
        "Exportação recusada: " + string.Join(" ", estouros.Select(e =>
        {
            var bloco = e.Ref is null ? "Bloco sem identificação" : $"Bloco '{e.Ref}'";
            return e.LarguraMm is { } l
                ? string.Format(Br, "{0} excede a página {1} em largura ({2:0.#} mm, além da redução máxima de impressão).", bloco, e.Folha, l)
                : string.Format(Br, "{0} excede a página {1} (altura do conteúdo: {2:0.#} mm).", bloco, e.Folha, e.AlturaMm);
        }));
}
