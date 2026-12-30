using Microsoft.UI.Xaml.Controls;
using Pmvni.Revisao;

namespace Pmvni.App;

public sealed partial class MainWindow
{
    async Task EmitirProcessoAprovadoAsync()
    {
        var acao = await Perguntas.Atual.EscolherNaListaAsync("Projetos aprovados",
            "O QR compara o arquivo local. Os documentos no Drive permanecem privados.",
            ["Emitir com QR e enviar a primeira via", "Publicar ou atualizar PDF assinado",
             "Enviar outros arquivos privados", "Conectar ou configurar o Google Drive", "Emitir somente no computador, sem QR"], -1, "");
        if (acao is null) return;
        if (acao == 3) { await ConfigurarDriveProjetosAsync(); return; }
        DriveProjetos? drive = null;
        byte[]? chave = null;
        if (acao != 4)
        {
            drive = await AbrirDriveAsync();
            if (drive == null)
            {
                await ConfigurarDriveProjetosAsync();
                drive = await AbrirDriveAsync();
                if (drive == null) return;
            }
            if (acao == 2) { await AnexosPrivadosAsync(drive); return; }
            chave = ChavePublicacao();
            if (acao == 1) { await AtualizarViaAsync(drive, chave); return; }
        }
        var arquivos = await Perguntas.Atual.AbrirArquivosAsync(".pdf");
        if (arquivos.Count == 0) return;
        var pessoal = ajustes.AssinaturaConfigurada;
        var (certificado, desistir) = await PrepararAssinaturaAsync();
        using var signatario = certificado;
        if (desistir) return;
        if (signatario is null)
        {
            MostrarMensagem(InfoBarSeverity.Warning, "Assinatura digital", CertificadoDoSetor.Indisponivel);
            return;
        }
        if (pessoal && signatario.Certificado.SubjectName.RawData.AsSpan().SequenceEqual(signatario.Certificado.IssuerName.RawData))
        {
            MostrarMensagem(InfoBarSeverity.Warning, "Certificado ICP-Brasil",
                "O certificado configurado é autoemitido. Selecione um certificado pessoal ICP-Brasil nos Ajustes.");
            return;
        }
        var agora = AgoraDaAssinatura();
        var entradas = new List<PranchaAprovacao>();
        foreach (var caminho in arquivos)
        {
            var entrada = await Task.Run(() => PranchaAprovacao.Abrir(caminho, agora));
            if (drive != null)
            {
                entrada.IdDrive = await drive.ReservarAsync();
                entrada.Url = AutenticidadeProjeto.Url(chave!, entrada.IdDrive);
            }
            entradas.Add(entrada);
        }
        var mostrarCertificado = ajustes.MostrarCertificadoCarimbo;
        var matricula = pessoal ? ajustes.ProfissionalMatricula : null;
        var emissao = await JanelaAprovacao.SelecionarAsync(new LoteAprovacao(entradas), TemaAtual, signatario.Info.Titular,
            (arquivo, marcas) => CarimboAprovado.DesenharLote(arquivo.Original, marcas, arquivo.Peticao.Trim(),
                signatario, agora, mostrarCertificado, matricula, arquivo.Alvara, arquivo.Url, arquivo.IdDrive));
        if (emissao is null) return;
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
        if (drive != null)
        {
            if (!await Perguntas.Atual.ConfirmarAsync("Enviar a primeira via ao Drive?",
                "Há uma assinatura por PDF. O registro ficará parcial até a coassinatura. Se preferir aguardar, publique depois pelo mesmo comando.",
                "Enviar e registrar", "Aguardar"))
            {
                MostrarMensagem(InfoBarSeverity.Informational, "Emissão local", $"PDFs em {emissao.Pasta}. Registro do QR pendente.");
                return;
            }
            int enviados = 0;
            try
            {
                drive = await AbrirDriveAsync() ?? throw new InvalidOperationException("Reconecte a conta.");
                foreach (var item in emissao.Itens)
                {
                    var pdf = await File.ReadAllBytesAsync(item.Destino);
                    var via = await drive.PublicarAsync(pdf, chave!, item.Peticao);
                    enviados++;
                    if (total == 1) await MostrarRegistroAsync(via);
                }
            }
            catch (Exception erro)
            {
                MostrarMensagem(InfoBarSeverity.Warning, "Publicação incompleta",
                    $"PDFs salvos em {emissao.Pasta}. {enviados} de {total} registros confirmados. {erro.Message} Use Publicar ou atualizar PDF assinado.");
                return;
            }
        }
        MostrarMensagem(InfoBarSeverity.Success, "Processo aprovado", $"{total} PDF(s) para coassinatura em {emissao.Pasta}.");
        NotificacoesWindows.Mostrar(AssuntoAviso.Pranchas, "Pranchas prontas para coassinatura", total == 1
            ? "A prancha aprovada foi gravada em PDF."
            : $"{total} pranchas aprovadas foram gravadas em PDF.");
    }
}
