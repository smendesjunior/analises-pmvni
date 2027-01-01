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
        using var reserva = new ReservaDePranchas();
        using var interromper = CancellationTokenSource.CreateLinkedTokenSource(vidaCorreio.Token);
        var cancelar = new Button { Content = "Cancelar" };
        cancelar.Click += (_, _) => { cancelar.IsEnabled = false; interromper.Cancel(); };
        var entradas = new List<PranchaAprovacao>();
        try
        {
            foreach (var arquivo in arquivos)
            {
                MostrarMensagem(InfoBarSeverity.Informational, titulo, $"Lendo PDF {entradas.Count + 1} de {arquivos.Count}…");
                aviso.ActionButton = cancelar;
                var prancha = await Task.Run(() => PranchaAprovacao.Abrir(arquivo, agora, interromper.Token, reserva), interromper.Token);
                interromper.Token.ThrowIfCancellationRequested();
                if (fechada) return;
                entradas.Add(prancha);
            }
        }
        catch (OperationCanceledException) when (interromper.IsCancellationRequested) { return; }
        catch (Exception erro) when (erro is not OutOfMemoryException)
        {
            RegistroErros.Gravar("aprovacao.preparar", erro);
            FalhaDeAprovacao("Não foi possível abrir a prancha",
                $"{Path.GetFileName(arquivos[entradas.Count])} · {Erro(erro)} Confira se o PDF está disponível, sem senha e sem assinatura anterior. O original foi preservado.");
            return;
        }
        finally
        {
            if (ReferenceEquals(aviso.ActionButton, cancelar)) aviso.ActionButton = null;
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
        byte[]? chave = null;
        CertificadoAberto? signatario = null;
        var agora = AgoraDaAssinatura();
        bool pessoal = ajustes.AssinaturaConfigurada;
        var mostrarCertificado = ajustes.MostrarCertificadoCarimbo;
        var matricula = pessoal ? ajustes.ProfissionalMatricula : null;
        async Task<string> PrepararQrAsync()
        {
            chave ??= ChavePublicacao();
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
                entrada.IdDrive ??= RegistroProjeto.ReservarImap();
                entrada.Url = AutenticidadeProjeto.Url(chave, entrada.IdDrive);
            }
            agora = AgoraDaAssinatura();
            return signatario.Info.Titular;
        }
        try
        {
            var emissao = await JanelaAprovacao.SelecionarAsync(new LoteAprovacao(entradas), TemaAtual, "",
                (arquivo, marcas) => CarimboAprovado.DesenharLote(arquivo.Original, marcas, arquivo.Peticao.Trim(),
                    signatario!, agora, mostrarCertificado, matricula, arquivo.Alvara, arquivo.Url, arquivo.IdDrive,
                    profissional: arquivo.ProfissionalPublico, requerente: arquivo.RequerentePublico),
                prepararQr: PrepararQrAsync, origem: this);
            if (emissao is null) return;
            if (signatario == null || chave == null || emissao.Itens.Any(i => string.IsNullOrWhiteSpace(i.Url)))
                throw new InvalidOperationException("A emissão exige um QR para cada prancha.");
            var relogio = AgoraDaAssinatura;
            using var vias = new ReservaDePranchas();
            IReadOnlyList<ReciboPrancha> recibos;
            try
            {
                recibos = await Task.Run(() => emissao.Gravar(
                    item => item.Assinar(signatario, relogio(), mostrarCertificado, matricula),
                    e => RegistroErros.Gravar("aprovacao.temporario", e), vias));
            }
            catch (Exception e)
            {
                RegistroErros.Gravar("aprovacao.emissao", e);
                throw;
            }
            var total = emissao.Itens.Count;
            if (!await Perguntas.Atual.ConfirmarAsync("Arquivar o projeto aprovado e registrar o QR?",
                "Quem tiver o QR poderá ver a petição, o profissional, o requerente, a data e quem aprovou. O PDF será arquivado em PROJETO APROVADO na pasta do processo no e-mail institucional.",
                "Arquivar e registrar", "Aguardar"))
            {
                MostrarMensagem(InfoBarSeverity.Warning, "QR ainda sem registro", $"PDFs salvos em {emissao.Pasta}. Para registrar, use Ajustes › Profissional e assinatura › Atualizar QR de PDF.");
                return;
            }
            int enviados = 0;
            var falhas = new List<string>();
            try
            {
                var conta = await AbrirContaProjetosAsync();
                for (int i = 0; i < emissao.Itens.Count; i++)
                {
                    var item = emissao.Itens[i];
                    if (total > 1)
                        MostrarMensagem(InfoBarSeverity.Informational, "Registrando projetos aprovados",
                            $"Arquivando e registrando prancha {i + 1} de {total} ({Path.GetFileName(item.Destino)})…");
                    try
                    {
                        var pdf = await recibos[i].LerConferidaAsync();
                        var via = await RegistroProjeto.ArquivarImapAsync(TransporteDrive, pdf, chave,
                            (via, nome, arquivo, ct) => GuardarPranchaAsync(conta, via, nome, arquivo, item.Origem, ct),
                            vidaCorreio.Token);
                        enviados++;
                        if (total == 1) await MostrarRegistroAsync(via);
                    }
                    catch (Exception erroItem) when (erroItem is not OutOfMemoryException)
                    {
                        RegistroErros.Gravar("aprovacao.publicar", erroItem);
                        falhas.Add($"{Path.GetFileName(item.Destino)}: {Erro(erroItem)}");
                    }
                }
            }
            catch (Exception erro) when (erro is not OutOfMemoryException)
            {
                RegistroErros.Gravar("aprovacao.publicar", erro);
                falhas.Add(Erro(erro));
            }
            if (falhas.Count > 0)
            {
                MostrarMensagem(InfoBarSeverity.Warning, "Publicação incompleta",
                    $"PDFs salvos em {emissao.Pasta}. {enviados} de {total} códigos registrados. {falhas[0]} Para tentar novamente, use Atualizar QR de PDF nos Ajustes.");
                return;
            }
            MostrarMensagem(InfoBarSeverity.Success, "Registro concluído", $"{total} PDF(s) em {emissao.Pasta}. O QR já pode ser consultado.");
            NotificacoesWindows.Mostrar(AssuntoAviso.Pranchas, "Projetos aprovados", total == 1
                ? "A prancha aprovada foi gravada em PDF."
                : $"{total} pranchas aprovadas foram gravadas em PDF.");
        }
        finally
        {
            if (chave is not null) System.Security.Cryptography.CryptographicOperations.ZeroMemory(chave);
            signatario?.Dispose();
        }
    }
}
