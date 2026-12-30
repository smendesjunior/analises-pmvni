using Microsoft.UI.Xaml.Controls;
using Pmvni.Revisao;

namespace Pmvni.App;

public sealed partial class MainWindow
{
    void FalhaDeAprovacao(string titulo, string mensagem)
    {
        if (fechada) return;
        var aviso = AvisoDoModulo;
        aviso.ActionButton = null;
        aviso.Title = titulo;
        aviso.Message = mensagem;
        aviso.Severity = InfoBarSeverity.Error;
        aviso.AbrirAviso(exibirErro: true);
    }

    async Task EmitirProcessoAprovadoAsync()
    {
        var arquivos = await filaDialogos.AbrirArquivosAsync(".pdf");
        if (arquivos.Count == 0) return;
        var agora = AgoraDaAssinatura();
        var aviso = AvisoDoModulo;
        const string titulo = "Preparando pranchas";
        MostrarMensagem(InfoBarSeverity.Informational, titulo, "Lendo os PDFs e preparando a edição…");
        var entradas = new List<PranchaAprovacao>();
        try
        {
            foreach (var arquivo in arquivos)
            {
                var prancha = await Task.Run(() => PranchaAprovacao.Abrir(arquivo, agora));
                if (fechada) return;
                entradas.Add(prancha);
            }
        }
        catch (Exception erro) when (erro is not OutOfMemoryException)
        {
            RegistroErros.Gravar("aprovacao.preparar", erro);
            FalhaDeAprovacao("Não foi possível abrir a prancha",
                $"{Path.GetFileName(arquivos[entradas.Count])} · {Erro(erro)} Confira se o PDF está disponível, sem senha e sem assinatura anterior. O original foi preservado.");
            return;
        }
        finally
        {
            if (!fechada && aviso.Title == titulo) aviso.IsOpen = false;
        }
        try { await EditarPranchasComQrAsync(entradas); }
        catch (Exception erro) when (erro is not OutOfMemoryException)
        {
            RegistroErros.Gravar("aprovacao.editar", erro);
            FalhaDeAprovacao("Não foi possível concluir a aprovação", Erro(erro));
        }
    }

    async Task EditarPranchasComQrAsync(List<PranchaAprovacao> entradas)
    {
        DriveProjetos? drive = null;
        byte[]? chave = null;
        CertificadoAberto? signatario = null;
        var agora = AgoraDaAssinatura();
        bool pessoal = ajustes.AssinaturaConfigurada;
        var mostrarCertificado = ajustes.MostrarCertificadoCarimbo;
        var matricula = pessoal ? ajustes.ProfissionalMatricula : null;
        async Task<string> PrepararQrAsync()
        {
            const string orientar = "Configure a conta, a pasta privada e a chave do QR em Ajustes › Profissional e assinatura › Google Drive.";
            if (!File.Exists(ArquivoChave) || !CofreDrive().Existe("drive"))
                throw new InvalidOperationException(orientar);
            chave ??= ChavePublicacao();
            drive ??= await AbrirDriveAsync() ?? throw new InvalidOperationException(orientar);
            if (signatario == null)
            {
                var (certificado, desistir) = await PrepararAssinaturaAsync();
                if (desistir || certificado == null)
                {
                    certificado?.Dispose();
                    throw new InvalidOperationException("Confira o certificado em Profissional e assinatura para continuar.");
                }
                if (pessoal && certificado.Certificado.SubjectName.RawData.AsSpan().SequenceEqual(certificado.Certificado.IssuerName.RawData))
                {
                    certificado.Dispose();
                    throw new InvalidOperationException("Selecione um certificado pessoal ICP-Brasil nos Ajustes.");
                }
                signatario = certificado;
            }
            foreach (var entrada in entradas)
            {
                entrada.IdDrive ??= await drive.ReservarAsync();
                entrada.Url = AutenticidadeProjeto.Url(chave, entrada.IdDrive);
            }
            agora = AgoraDaAssinatura();
            return signatario.Info.Titular;
        }
        try
        {
            var emissao = await JanelaAprovacao.SelecionarAsync(new LoteAprovacao(entradas), TemaAtual, "",
                (arquivo, marcas) => CarimboAprovado.DesenharLote(arquivo.Original, marcas, arquivo.Peticao.Trim(),
                    signatario!, agora, mostrarCertificado, matricula, arquivo.Alvara, arquivo.Url, arquivo.IdDrive),
                prepararQr: PrepararQrAsync, origem: this);
            if (emissao is null) return;
            if (signatario == null || drive == null || chave == null || emissao.Itens.Any(i => string.IsNullOrWhiteSpace(i.Url)))
                throw new InvalidOperationException("A emissão exige um QR para cada prancha.");
            var relogio = AgoraDaAssinatura;
            try
            {
                await Task.Run(() => emissao.Gravar(
                    item => item.Assinar(signatario, relogio(), mostrarCertificado, matricula),
                    e => RegistroErros.Gravar("aprovacao.temporario", e)));
            }
            catch (Exception e)
            {
                RegistroErros.Gravar("aprovacao.emissao", e);
                throw;
            }
            var total = emissao.Itens.Count;
            if (!await Perguntas.Atual.ConfirmarAsync("Enviar a primeira via ao Drive?",
                "Há uma assinatura por PDF. O registro ficará parcial até a coassinatura. Para enviar depois, use Ajustes › Profissional e assinatura › Atualizar QR de PDF assinado.",
                "Enviar e registrar", "Aguardar"))
            {
                MostrarMensagem(InfoBarSeverity.Warning, "Registro do QR pendente", $"PDFs salvos em {emissao.Pasta}. Para concluir, use Ajustes › Profissional e assinatura › Atualizar QR de PDF assinado.");
                return;
            }
            int enviados = 0;
            try
            {
                drive = await AbrirDriveAsync() ?? throw new InvalidOperationException("Reconecte a conta.");
                foreach (var item in emissao.Itens)
                {
                    var pdf = await File.ReadAllBytesAsync(item.Destino);
                    var via = await drive.PublicarAsync(pdf, chave, item.Peticao);
                    enviados++;
                    if (total == 1) await MostrarRegistroAsync(via);
                }
            }
            catch (Exception erro)
            {
                MostrarMensagem(InfoBarSeverity.Warning, "Publicação incompleta",
                    $"PDFs salvos em {emissao.Pasta}. {enviados} de {total} registros confirmados. {erro.Message} Confira a conexão do Drive em Ajustes.");
                return;
            }
            MostrarMensagem(InfoBarSeverity.Success, "Processo aprovado", $"{total} PDF(s) para coassinatura em {emissao.Pasta}.");
            NotificacoesWindows.Mostrar(AssuntoAviso.Pranchas, "Pranchas prontas para coassinatura", total == 1
                ? "A prancha aprovada foi gravada em PDF."
                : $"{total} pranchas aprovadas foram gravadas em PDF.");
        }
        finally { signatario?.Dispose(); }
    }
}
