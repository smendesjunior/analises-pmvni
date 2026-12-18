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
            entradas.Add(await Task.Run(() => PranchaAprovacao.Abrir(caminho, agora)));
        var mostrarCertificado = ajustes.MostrarCertificadoCarimbo;
        var matricula = pessoal ? ajustes.ProfissionalMatricula : null;
        var emissao = await JanelaAprovacao.SelecionarAsync(new LoteAprovacao(entradas), TemaAtual, signatario.Info.Titular,
            (arquivo, marcas) => CarimboAprovado.DesenharLote(arquivo.Original, marcas, arquivo.Peticao.Trim(),
                signatario, agora, mostrarCertificado, matricula));
        if (emissao is null) return;
        var relogio = AgoraDaAssinatura;
        try
        {
            await Task.Run(() => emissao.Gravar(
                item => item.Assinar(signatario, relogio(), mostrarCertificado, matricula),
                e => RegistroErros.Gravar("aprovacao.temporario", e)));
        }
        catch
        {
            NotificacoesWindows.Mostrar(AssuntoAviso.Pranchas, "Emissão de pranchas interrompida",
                "Confira o aviso no Editor e a pasta de destino antes de repetir a emissão.");
            throw;
        }
        var total = emissao.Itens.Count;
        MostrarMensagem(InfoBarSeverity.Success, "Processo aprovado", $"{total} PDF(s) para coassinatura em {emissao.Pasta}.");
        NotificacoesWindows.Mostrar(AssuntoAviso.Pranchas, "Pranchas prontas para coassinatura", total == 1
            ? "A prancha aprovada foi gravada em PDF."
            : $"{total} pranchas aprovadas foram gravadas em PDF.");
    }
}
