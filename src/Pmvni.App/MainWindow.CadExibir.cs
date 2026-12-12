using System.Text.Json;
using Microsoft.Web.WebView2.Core;
using Pmvni.App.Cad;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage.Streams;

namespace Pmvni.App;

// CAD › Exibir (2026-12-11): camadas, medição de distância e de área, propriedades da seleção e exportação da vista. Tudo é feito
// na página (Recursos\cad-exibir.js) e nada altera o desenho; o app só responde ao que a página não alcança: as cores das camadas
// (lidas do arquivo), o estado dos botões da faixa e a gravação da imagem (PNG, PDF e área de transferência).
public sealed partial class MainWindow
{
    /// <summary>O maior PNG aceito da página (64 MiB): uma vista de 5000 px de lado fica muito abaixo disso.</summary>
    const int MaxImagemDaVistaCad = 64 * 1024 * 1024;

    /// <summary>As mensagens <c>exibir*</c> da página do CAD (<see cref="AoReceberCad"/> as encaminha para cá, fora da trava de operação;
    /// a exportação pega a trava aqui, porque abre o seletor de arquivo).</summary>
    async Task ReceberCadExibirAsync(string tipo, JsonElement msg)
    {
        switch (tipo)
        {
            case "exibirEstado":
                AplicarEstadoCadExibir(msg);
                return;
            case "exibirCamadas":
                if (documentoCad is { } doc)
                    EnviarCad(new { tipo = "exibirCamadas", camadas = await Task.Run(() => doc.Camadas()) });
                return;
            case "exibirExportar":
                await ExportarVistaCadAsync(msg);
                return;
        }
    }

    /// <summary>Liga os botões que alternam (painel de camadas, propriedades e as duas medições) pelo que a página informou e avisa, no
    /// rótulo de Camadas, quantas estão desligadas.</summary>
    void AplicarEstadoCadExibir(JsonElement m)
    {
        static bool Sim(JsonElement j, string nome) => j.TryGetProperty(nome, out var v) && v.ValueKind == JsonValueKind.True;
        var medir = m.TryGetProperty("medir", out var t) && t.ValueKind == JsonValueKind.String ? t.GetString() : null;
        var ocultas = m.TryGetProperty("ocultas", out var n) && n.ValueKind == JsonValueKind.Number && n.TryGetInt32(out var q) ? Math.Max(0, q) : 0;
        Faixa.Ligar(ComandosApp.CadExibirCamadas, Sim(m, "camadas"));
        Faixa.Ligar(ComandosApp.CadPropriedades, Sim(m, "propriedades"));
        Faixa.Ligar(ComandosApp.CadExibirMedirDistancia, medir == "distancia");
        Faixa.Ligar(ComandosApp.CadExibirMedirArea, medir == "area");
        Faixa.DefinirRotulo(ComandosApp.CadExibirCamadas, ocultas switch
        {
            0 => "Camadas",
            1 => "Camadas (1 desligada)",
            _ => $"Camadas ({ocultas} desligadas)",
        });
    }

    /// <summary>Grava a imagem que a página montou (a vista atual ou o layout inteiro, com fundo branco e traços escuros): PNG em arquivo,
    /// PDF pela impressão do WebView2 (a página deixa a folha pronta antes de pedir) ou PNG na área de transferência. Toda saída
    /// responde à página (<c>aviso</c>, <c>erro</c> ou <c>cancelado</c>): ela fica "ocupada" até a resposta.</summary>
    async Task ExportarVistaCadAsync(JsonElement msg)
    {
        if (fechando || !await operacaoCad.WaitAsync(0))
        {
            EnviarCad(new { tipo = "cancelado", mensagem = "Aguarde a operação em andamento terminar e tente de novo." });
            return;
        }
        cadEmOperacao = true;
        HabilitarFaixaCad();
        try
        {
            if (documentoCad is not { } doc)
            {
                EnviarCad(new { tipo = "cancelado", mensagem = "Abra um desenho antes." });
                return;
            }
            static string? Texto(JsonElement j, string nome) => j.TryGetProperty(nome, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
            static double Numero(JsonElement j, string nome) => j.TryGetProperty(nome, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : double.NaN;
            var formato = Texto(msg, "formato");
            var inteiro = Texto(msg, "escopo") == "layout";
            var nome = NomeDaVistaCad(doc, inteiro);
            switch (formato)
            {
                case "png":
                {
                    var imagem = ImagemDaVistaCad(Texto(msg, "dados"));
                    // O nome sugerido leva a extensão: o seletor tira a última "extensão" do nome (como em Salvar cópia…).
                    var destino = await Perguntas.Atual.SalvarArquivoAsync(nome + ".png", ".png");
                    if (destino == null) { EnviarCad(new { tipo = "cancelado" }); break; }
                    await File.WriteAllBytesAsync(destino, imagem);
                    EnviarCad(new { tipo = "aviso", mensagem = "Imagem gravada em " + destino });
                    break;
                }
                case "copiar":
                    CopiarImagemDaVistaCad(ImagemDaVistaCad(Texto(msg, "dados")));
                    EnviarCad(new { tipo = "aviso", mensagem = "Imagem da vista copiada. Cole no relatório com Ctrl+V." });
                    break;
                case "pdf":
                {
                    double largura = Numero(msg, "larguraMm"), altura = Numero(msg, "alturaMm");
                    if (!(largura is >= 50 and <= 1500) || !(altura is >= 50 and <= 1500))
                        throw new InvalidOperationException("Tamanho de folha inválido para o PDF.");
                    if (webCad?.CoreWebView2 is not { } core) throw new InvalidOperationException("O CAD ainda não terminou de carregar.");
                    var destino = await Perguntas.Atual.SalvarArquivoAsync(nome + ".pdf", ".pdf");
                    if (destino == null) { EnviarCad(new { tipo = "cancelado" }); break; }
                    await ImprimirVistaCadAsync(core, destino, largura, altura);
                    EnviarCad(new { tipo = "aviso", mensagem = "PDF gravado em " + destino });
                    break;
                }
                default:
                    EnviarCad(new { tipo = "cancelado", mensagem = "Formato de exportação desconhecido." });
                    break;
            }
        }
        catch (Exception ex) when (!fechada)
        {
            RegistroErros.Gravar("cad.exibir", ex);
            EnviarCad(new { tipo = "erro", mensagem = "Não foi possível exportar a vista. " + ex.Message });
        }
        catch (Exception) when (fechada) { }
        finally { cadEmOperacao = false; operacaoCad.Release(); AtualizarTelaCad(); }
    }

    /// <summary>O nome sugerido para o arquivo da vista: o do desenho, o layout à vista e se é a vista ou o layout inteiro.</summary>
    string NomeDaVistaCad(DocumentoCad doc, bool inteiro)
    {
        var partes = new List<string> { Path.GetFileNameWithoutExtension(doc.Nome) };
        if (estadoCad.Layout.Length > 0) partes.Add(estadoCad.Layout);
        partes.Add(inteiro ? "layout" : "vista");
        var nome = string.Join(" - ", partes);
        foreach (var c in Path.GetInvalidFileNameChars()) nome = nome.Replace(c, '_');
        // Sem ponto no nome: o seletor trataria o que vem depois dele como extensão.
        return nome.Replace('.', '_').Trim();
    }

    /// <summary>Os bytes do PNG que a página mandou como <c>data:image/png;base64,…</c>; recusa o que não é um PNG.</summary>
    static byte[] ImagemDaVistaCad(string? dados)
    {
        const string prefixo = "data:image/png;base64,";
        if (dados is null || !dados.StartsWith(prefixo, StringComparison.Ordinal) || dados.Length > MaxImagemDaVistaCad / 3 * 4 + prefixo.Length)
            throw new InvalidDataException("A página não enviou uma imagem PNG válida.");
        byte[] imagem;
        try { imagem = Convert.FromBase64String(dados[prefixo.Length..]); }
        catch (FormatException) { throw new InvalidDataException("A página não enviou uma imagem PNG válida."); }
        ReadOnlySpan<byte> assinatura = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];
        if (!imagem.AsSpan().StartsWith(assinatura)) throw new InvalidDataException("A página não enviou uma imagem PNG válida.");
        return imagem;
    }

    /// <summary>Põe o PNG na área de transferência como imagem (o que o Word, o editor do relatório e o Paint colam) e também no
    /// formato "PNG", que os programas que o entendem preferem. Com <see cref="AreaTransferencia.Simular"/> só registra a cópia.</summary>
    static void CopiarImagemDaVistaCad(byte[] imagem)
    {
        AreaTransferencia.Copiados.Add($"[imagem da vista do CAD: {imagem.Length} bytes]");
        if (AreaTransferencia.Simular) return;
        var pacote = new DataPackage { RequestedOperation = DataPackageOperation.Copy };
        pacote.SetBitmap(RandomAccessStreamReference.CreateFromStream(new MemoryStream(imagem, writable: false).AsRandomAccessStream()));
        pacote.SetData("PNG", new MemoryStream(imagem, writable: false).AsRandomAccessStream());
        try { Clipboard.SetContent(pacote); }
        catch (Exception e) when (e is System.Runtime.InteropServices.COMException or UnauthorizedAccessException)
        {
            RegistroErros.Gravar("area-transferencia", e);
            throw new InvalidOperationException("A área de transferência está em uso por outro programa. Tente de novo.", e);
        }
        // A imagem continua na área de transferência depois de o app fechar; se o Windows recusar isso, ela vale enquanto o app estiver aberto.
        try { Clipboard.Flush(); }
        catch (Exception e) when (e is System.Runtime.InteropServices.COMException or UnauthorizedAccessException) { RegistroErros.Gravar("area-transferencia", e); }
    }

    /// <summary>O PDF da folha que a página preparou (só ela aparece na impressão), no tamanho pedido e sem margens nem cabeçalho.
    /// O WebView2 recusa caminhos longos (como em <c>DocumentoWeb</c>): imprime numa pasta temporária e move para o destino.</summary>
    static async Task ImprimirVistaCadAsync(CoreWebView2 core, string destino, double larguraMm, double alturaMm)
    {
        var opcoes = core.Environment.CreatePrintSettings();
        opcoes.ShouldPrintHeaderAndFooter = false;
        opcoes.ShouldPrintBackgrounds = true;
        opcoes.MarginTop = opcoes.MarginBottom = opcoes.MarginLeft = opcoes.MarginRight = 0;
        opcoes.PageWidth = larguraMm / 25.4;
        opcoes.PageHeight = alturaMm / 25.4;
        var pasta = Directory.CreateTempSubdirectory("pmvni-cad-");
        try
        {
            var arquivo = Path.Combine(pasta.FullName, "vista.pdf");
            if (!await core.PrintToPdfAsync(arquivo, opcoes))
                throw new IOException("A impressão do WebView2 recusou o PDF.");
            File.Move(arquivo, destino, overwrite: true);
        }
        finally
        {
            try { pasta.Delete(recursive: true); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { RegistroErros.Gravar("cad.exibir", e); }
        }
    }
}
