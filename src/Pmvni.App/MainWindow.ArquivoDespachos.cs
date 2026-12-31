using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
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

    static string PendenciaDespachoQr(string hash) => Path.Combine(PastaDriveLocal, "despacho-" + hash + ".bin");

    static void GuardarPendencia(DespachoPendente item) =>
        item.Gravar(PendenciaDespachoQr(item.Hash), bytes => ProtectedData.Protect(bytes, null, DataProtectionScope.CurrentUser));

    // Captura os dados da janela na thread de interface. A função retornada roda na gravação,
    // depois da escolha do nome livre e antes de o PDF aparecer na pasta do processo.
    Func<Entrega, JsonObject, DespachoPendente> PrepararRegistroDespacho(SessaoNovoDespacho s, Preparacao preparacao)
    {
        var raiz = PastaProcessosEfetiva;
        var processo = s.Processo;
        var pasta = processo == null || EhDespachoSemProcesso(processo) ? null : processo.Pasta;
        var protocolo = processo?.Protocolo ?? s.Rascunho?.Protocolo;
        var nomeRequerente = processo?.Requerente ?? s.Rascunho?.Requerente;
        var titular = preparacao.Assinatura?.Certificado.Titular;
        var emitente = DadosRegistroPrancha.NomeAprovador(titular);
        if (titular == CertificadoDoSetor.Titular || string.IsNullOrWhiteSpace(emitente))
        {
            var nome = DadosRegistroPrancha.NomeAprovador(ajustes.ProfissionalNome);
            if (nome.Length != 0) emitente = nome;
        }
        var url = s.UrlQr!;
        var soPdf = s.SoPdf;
        return (entrega, recibo) =>
        {
            var data = DespachoPendente.DataEmissao(recibo);
            var hash = recibo["pdf"]!["sha256"]!.GetValue<string>();
            var peticao = protocolo;
            var requerente = nomeRequerente;
            if (soPdf)
            {
                if (recibo["processo"]?["identificador"]?.GetValue<string>() is { Length: > 0 } identificador &&
                    recibo["processo"]?["ano"]?.GetValue<int>() is >= 1900 and <= 9999)
                    peticao = identificador + "/" + recibo["processo"]!["ano"];
                if (string.IsNullOrWhiteSpace(requerente) && recibo["processo"]?["pasta"]?.GetValue<string>() is { Length: > 0 } nomePasta)
                    requerente = Processos.Interpretar(Path.Combine(raiz, Path.GetFileName(nomePasta))).Requerente;
            }
            var destino = DestinoArquivoImap.Despacho(raiz, pasta, entrega.Pasta, peticao, requerente, data);
            var item = new DespachoPendente(url, hash, Path.GetFileName(entrega.Pdf!), data,
                emitente, preparacao.Assinatura != null, pasta, entrega.Pasta, peticao, requerente, destino);
            // Sem chave configurada ainda é possível emitir e retomar com a pendência deste usuário.
            if (File.Exists(ArquivoChave))
            {
                var chave = ChavePublicacao();
                try { item.CompletarRecibo(recibo, chave); }
                finally { CryptographicOperations.ZeroMemory(chave); }
            }
            GuardarPendencia(item);
            return item;
        };
    }

    async Task RegistrarDespachoGravadoAsync(DespachoPendente item, byte[] bytes, InfoBar aviso)
    {
        try
        {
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
                Erro(ex) + " O PDF foi preservado. Neste computador, use Ajustes › Profissional e assinatura › Atualizar QR de PDF com o arquivo original.");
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
            var destino = d.Destino ?? await Task.Run(() => DestinoArquivoImap.Despacho(raiz, d.Processo, d.Pasta,
                d.Peticao, d.Requerente, d.Data), ct);
            var conta = await AbrirContaProjetosAsync();
            await conta.ArquivarProjetoAsync(via, d.Nome, pdf, destino, ct, somenteConferir: d.Arquivado);
            GuardarPendencia(d with { Destino = destino, Arquivado = true });
            await RegistroProjeto.PublicarDespachoAsync(TransporteDrive, via, segredo, d.Data, d.Emitente, ct);
            try { File.Delete(PendenciaDespachoQr(d.Hash)); }
            catch (Exception e) when (e is UnauthorizedAccessException or IOException) { RegistroErros.Gravar("despacho.pendencia", e); }
        }
        finally
        {
            if (chaveLocal is not null) CryptographicOperations.ZeroMemory(chaveLocal);
        }
    }

    async Task<bool> RetomarRegistroDespachoAsync(string arquivo, byte[] pdf, byte[] chave)
    {
        var url = await Task.Run(() => QrDoDespacho.LerUrlDoPdf(pdf));
        if (url is null) return false;
        var hash = await Task.Run(() => Convert.ToHexStringLower(SHA256.HashData(pdf)));
        var caminho = PendenciaDespachoQr(hash);
        DespachoPendente? d = null;
        if (File.Exists(caminho))
        {
            try
            {
                var json = ProtectedData.Unprotect(await File.ReadAllBytesAsync(caminho), null, DataProtectionScope.CurrentUser);
                d = JsonSerializer.Deserialize<DespachoPendente>(json);
            }
            catch (Exception e) when (e is JsonException or CryptographicException or IOException or UnauthorizedAccessException)
            {
                RegistroErros.Gravar("despacho.pendencia", e);
            }
        }
        if (d == null || d.Hash != hash || d.Url != url)
        {
            var recibo = ReciboDespacho.CaminhoDe(arquivo);
            if (!File.Exists(recibo))
                throw new InvalidDataException("A pendência local não está disponível. Selecione o PDF original ao lado do recibo da emissão ou tente no computador de origem.");
            d = await Task.Run(() => DespachoPendente.DoRecibo(ReciboDespacho.Ler(recibo), url, hash, chave));
        }
        if (await Perguntas.Atual.ConfirmarAsync("Retomar registro do despacho?",
            $"{d.Nome}\n\nData do despacho {d.Data:dd/MM/yyyy}\nEmitente {d.Emitente}\nO PDF ficará na pasta DESPACHOS da conta institucional.",
            "Arquivar e registrar", "Cancelar"))
        {
            await EnviarDespachoImapAsync(d, pdf, chave);
            MostrarMensagem(InfoBarSeverity.Success, "Despacho registrado", "O PDF foi conferido na pasta DESPACHOS e o QR está disponível para consulta.");
        }
        return true;
    }
}
