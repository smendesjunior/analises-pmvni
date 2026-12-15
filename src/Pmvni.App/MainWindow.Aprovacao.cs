using Microsoft.UI.Xaml.Controls;
using Pmvni.Revisao;

namespace Pmvni.App;

public sealed partial class MainWindow
{
    async Task EmitirProcessoAprovadoAsync()
    {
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
            var original = await File.ReadAllBytesAsync(caminho);
            entradas.Add(await Task.Run(() =>
            {
                var baseComRodape = CertificacaoPrancha.AplicarRodapeInstitucional(original, agora);
                return new PranchaAprovacao(caminho, baseComRodape, PeticaoDaPrancha.Identificar(caminho) ?? "",
                    CarimboAprovado.DimensoesVisiveis(baseComRodape));
            }));
        }
        var mostrarCertificado = ajustes.MostrarCertificadoCarimbo;
        var matricula = pessoal ? ajustes.ProfissionalMatricula : null;
        var emissao = await JanelaAprovacao.SelecionarAsync(new LoteAprovacao(entradas), TemaAtual, signatario.Info.Titular,
            (arquivo, marcas) => CarimboAprovado.DesenharLote(arquivo.Original, marcas, arquivo.Peticao.Trim(),
                signatario, agora, mostrarCertificado, matricula));
        if (emissao is null) return;
        var (pasta, marcacoes) = emissao;
        int emitidas = 0;
        var preparadas = new List<(string Temporario, string Destino, bool Substituir)>();
        try
        {
            foreach (var item in marcacoes)
            {
                // A revisão pode levar tempo. Confira a validade e date cada assinatura no momento de assinar.
                var quando = AgoraDaAssinatura();
                var bytes = await Task.Run(() =>
                    CarimboAprovado.Assinar(item.Desenhada, item.Pagina, signatario, quando).Pdf);
                var temporario = Path.Combine(pasta, $".PMVNI-{Guid.NewGuid():N}.TMP");
                preparadas.Add((temporario, item.Destino, item.Substituir));
                await File.WriteAllBytesAsync(temporario, bytes);
            }
            foreach (var item in preparadas)
            {
                File.Move(item.Temporario, ArquivoGerado.Caminho(item.Destino), item.Substituir);
                emitidas++;
            }
        }
        catch
        {
            NotificacoesWindows.Mostrar(AssuntoAviso.Pranchas, "Emissão de pranchas interrompida",
                $"{emitidas} de {marcacoes.Count} PDF(s) gravados. Confira a pasta de destino antes de repetir a emissão.");
            throw;
        }
        finally
        {
            // A limpeza não pode trocar o resultado: em pasta de rede o Delete falha depois de tudo emitido.
            foreach (var item in preparadas)
                try { File.Delete(item.Temporario); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { RegistroErros.Gravar("aprovacao.temporario", e); }
        }
        MostrarMensagem(InfoBarSeverity.Success, "Processo aprovado", $"{preparadas.Count} PDF(s) para coassinatura em {pasta}.");
        NotificacoesWindows.Mostrar(AssuntoAviso.Pranchas, "Pranchas prontas para coassinatura", preparadas.Count == 1
            ? "A prancha aprovada foi gravada em PDF."
            : $"{preparadas.Count} pranchas aprovadas foram gravadas em PDF.");
    }
}
