using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.UI.Xaml.Controls;
using Pmvni.Correio.Transporte;
using Pmvni.Revisao;

namespace Pmvni.App;

public sealed partial class MainWindow
{
    async Task GuardarPranchaAsync(CorreioMailKit conta, ViaConferida via, string nome, byte[] pdf,
        string origem, CancellationToken ct)
    {
        var d = via.Dados ?? throw new InvalidDataException("A prancha não tem identificação do processo.");
        var raiz = PastaProcessosEfetiva;
        var destino = await Task.Run(() => DestinoArquivoImap.Projeto(raiz, origem, d.Peticao, d.Requerente,
            DateOnly.ParseExact(d.Data, "yyyy-MM-dd", CultureInfo.InvariantCulture)), ct);
        await conta.ArquivarProjetoAsync(via, nome, pdf, destino, ct);
    }

    // A pendência local não contém o PDF. Somente a via exata gravada pelo Editor pode ser retomada.
    sealed record DespachoPendente(string Url, string Hash, string Nome, DateOnly Data,
        string Emitente, bool Assinado, string? Processo, string Pasta, string? Peticao, string? Requerente);

    static string PendenciaDespachoQr(string hash) => Path.Combine(PastaDriveLocal, "despacho-" + hash + ".bin");

    async Task RegistrarDespachoGravadoAsync(SessaoNovoDespacho s, Entrega entrega, Preparacao preparacao, InfoBar aviso)
    {
        try
        {
            var bytes = preparacao.Pdf!;
            var hash = await Task.Run(() => Convert.ToHexStringLower(SHA256.HashData(bytes)));
            var processo = s.Processo;
            var pasta = processo == null || EhDespachoSemProcesso(processo) ? null : processo.Pasta;
            var data = s.Rascunho?.Data ?? s.Etapa?.Data;
            var peticao = processo?.Protocolo ?? s.Rascunho?.Protocolo;
            var requerente = processo?.Requerente ?? s.Rascunho?.Requerente;
            if (s.SoPdf)
            {
                var recibo = ReciboDespacho.Ler(entrega.Recibo);
                if (DateOnly.TryParseExact(recibo["etapa"]?["data"]?.GetValue<string>(), "yyyy-MM-dd",
                    CultureInfo.InvariantCulture, DateTimeStyles.None, out var dia)) data = dia;
                if (recibo["processo"]?["identificador"]?.GetValue<string>() is { Length: > 0 } identificador &&
                    recibo["processo"]?["ano"]?.GetValue<int>() is >= 1900 and <= 9999)
                    peticao = identificador + "/" + recibo["processo"]!["ano"];
                if (string.IsNullOrWhiteSpace(requerente) && recibo["processo"]?["pasta"]?.GetValue<string>() is { Length: > 0 } nomePasta)
                    requerente = Processos.Interpretar(Path.Combine(PastaProcessosEfetiva, nomePasta)).Requerente;
            }
            var titular = preparacao.Assinatura?.Certificado.Titular;
            var emitente = DadosRegistroPrancha.NomeAprovador(titular);
            if (titular == CertificadoDoSetor.Titular || string.IsNullOrWhiteSpace(emitente))
            {
                var nome = DadosRegistroPrancha.NomeAprovador(ajustes.ProfissionalNome);
                if (nome.Length != 0) emitente = nome;
            }
            var item = new DespachoPendente(s.UrlQr!, hash, Path.GetFileName(entrega.Pdf!),
                data ?? DateOnly.FromDateTime(DateTime.Today), emitente, preparacao.Assinatura != null,
                pasta, entrega.Pasta, peticao, requerente);
            Directory.CreateDirectory(PastaDriveLocal);
            await File.WriteAllBytesAsync(PendenciaDespachoQr(hash), ProtectedData.Protect(
                JsonSerializer.SerializeToUtf8Bytes(item), null, DataProtectionScope.CurrentUser));
            aviso.Message += " Arquivando o PDF e registrando o QR…";
            await EnviarDespachoImapAsync(item, bytes);
            aviso.Message = aviso.Message.Replace(" Arquivando o PDF e registrando o QR…",
                " PDF arquivado em DESPACHOS. Código registrado.");
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            if (fechada) return;
            aviso.Message = aviso.Message.Replace(" Arquivando o PDF e registrando o QR…", "");
            MostrarMensagem(InfoBarSeverity.Warning, "Despacho gravado · registro pendente",
                Erro(ex) + " O PDF foi preservado na pasta do processo. Use Ajustes › Profissional e assinatura › Atualizar QR de PDF para tentar novamente.");
        }
    }

    async Task EnviarDespachoImapAsync(DespachoPendente d, byte[] pdf, byte[]? chave = null)
    {
        // Confere a chave de publicação ANTES de conectar e enviar o PDF ao servidor IMAP.
        var chaveLocal = chave is null ? ChavePublicacao() : null;
        var segredo = chave ?? chaveLocal!;
        try
        {
            var via = RegistroProjeto.ViaDespacho(d.Url, d.Hash, d.Assinado);
            var raiz = PastaProcessosEfetiva;
            var ct = vidaCorreio.Token;
            var destino = await Task.Run(() => DestinoArquivoImap.Despacho(raiz, d.Processo, d.Pasta,
                d.Peticao, d.Requerente, d.Data), ct);
            var conta = await AbrirContaProjetosAsync();
            await conta.ArquivarProjetoAsync(via, d.Nome, pdf, destino, ct);
            await RegistroProjeto.PublicarDespachoAsync(TransporteDrive, via, segredo, d.Data, d.Emitente, ct);
            try { File.Delete(PendenciaDespachoQr(d.Hash)); }
            catch (Exception e) when (e is UnauthorizedAccessException or IOException) { RegistroErros.Gravar("despacho.pendencia", e); }
        }
        finally
        {
            if (chaveLocal is not null) CryptographicOperations.ZeroMemory(chaveLocal);
        }
    }

    async Task<bool> RetomarRegistroDespachoAsync(byte[] pdf, byte[] chave)
    {
        var hash = await Task.Run(() => Convert.ToHexStringLower(SHA256.HashData(pdf)));
        var caminho = PendenciaDespachoQr(hash);
        if (!File.Exists(caminho)) return false;
        var json = ProtectedData.Unprotect(await File.ReadAllBytesAsync(caminho), null, DataProtectionScope.CurrentUser);
        var d = JsonSerializer.Deserialize<DespachoPendente>(json);
        if (d == null || d.Hash != hash) throw new InvalidDataException("O PDF não corresponde à emissão pendente.");
        if (await Perguntas.Atual.ConfirmarAsync("Retomar registro do despacho?",
            $"{d.Nome}\n\nO QR mostrará a data do despacho e o emitente. O PDF ficará na pasta DESPACHOS da conta institucional.",
            "Arquivar e registrar", "Cancelar"))
        {
            await EnviarDespachoImapAsync(d, pdf, chave);
            MostrarMensagem(InfoBarSeverity.Success, "Despacho registrado", "O PDF foi conferido na pasta DESPACHOS e o QR está disponível para consulta.");
        }
        return true;
    }
}
