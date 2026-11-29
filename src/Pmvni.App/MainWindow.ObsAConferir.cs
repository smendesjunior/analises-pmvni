using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Pmvni.Revisao;

namespace Pmvni.App;

/// <summary>A "Obs. a conferir" dos itens (contrato C1, 29/11/2026): o campo <c>conferir</c> que a montagem automática deixou num item sai no
/// relatório como "Obs.: resultado a conferir pelo analista — …" (<see cref="ObsAConferir"/>). Ao abrir, o aviso do módulo diz quantos itens
/// ainda têm a Obs. visível e se atualiza a cada alteração; na janela do grupo, o item mostra no topo um aviso amarelo com o motivo e
/// "Marcar como conferido" (esconde o campo, com histórico e Desfazer). Nada disso marca o relatório como incompleto nem impede a exportação.</summary>
public sealed partial class MainWindow
{
    internal const string TituloObsAConferir = "Obs. a conferir";
    internal const string RotuloCampoConferir = "Obs. a conferir";

    /// <summary>O aviso amarelo do topo da janela do grupo (um só, reaproveitado entre os itens).</summary>
    InfoBar? avisoConferirNaJanela;

    /// <summary>O aviso do módulo com a contagem: na abertura (<paramref name="abrindo"/>) ele aparece; depois só se atualiza (ou fecha, quando não
    /// sobra Obs. visível) se for ele que está à vista — outra mensagem do módulo não é trocada.</summary>
    void AtualizarAvisoConferir(bool abrindo = false)
    {
        if (fechada || sessao?.Revisao.Projeto is not { } p) return;
        var texto = ObsAConferir.Aviso(p);
        var aviso = AvisoDoModulo;
        var doAviso = aviso.IsOpen && aviso.Title == TituloObsAConferir;
        if (texto is null) { if (doAviso) aviso.IsOpen = false; return; }
        if (abrindo || doAviso && aviso.Message != texto) MostrarMensagem(InfoBarSeverity.Warning, TituloObsAConferir, texto);
    }

    /// <summary>O aviso amarelo do item e a caixa "Obs. a conferir" (só leitura, com a marca "aparece" para voltar a mostrar).</summary>
    void MostrarObsAConferirNaJanela(Projeto p, ItemRevisao it, bool editavel)
    {
        if (avisoConferirNaJanela is not null) R.PropCampos.Children.Remove(avisoConferirNaJanela);
        if (camposNoPainel.TryGetValue(ObsAConferir.Campo, out var campo))
        {
            // O texto vem da montagem automática: não se edita aqui; a marca da esquerda esconde ou mostra a Obs.
            campo.Linha.Caixa.IsReadOnly = true;
            campo.Linha.Validar.Visibility = campo.Linha.Ia.Visibility = Visibility.Collapsed;
            if (campo.Linha.Visivel is { } marca) marca.IsEnabled = editavel;
        }
        if (!ObsAConferir.Visivel(p, it)) return;
        if (avisoConferirNaJanela is null)
        {
            avisoConferirNaJanela = new InfoBar { Severity = InfoBarSeverity.Warning, IsClosable = false, Title = "Resultado a conferir pelo analista" };
            AutomationProperties.SetAutomationId(avisoConferirNaJanela, "AvisoObsAConferir");
            var botao = new Button { Content = "Marcar como conferido" };
            IconeDeAcao.SetGlifo(botao, Glifos.Marca);
            Dicas.Aplicar(botao, "Marcar como conferido",
                "Tira a Obs. deste item do relatório (tela e PDF). Desfazer, ou a marca \"aparece\" da caixa " + RotuloCampoConferir + ", a traz de volta.");
            botao.Click += async (_, _) =>
            {
                if (itemNasPropriedades is { } id) await TentarAsync(() => AplicarAsync(new DefinirVisibilidadeDoCampo(id, ObsAConferir.Campo, false)));
            };
            avisoConferirNaJanela.ActionButton = botao;
        }
        avisoConferirNaJanela.Message = ObsAConferir.Texto(it);
        avisoConferirNaJanela.ActionButton.IsEnabled = editavel;
        avisoConferirNaJanela.IsOpen = true;
        R.PropCampos.Children.Insert(0, avisoConferirNaJanela);
    }

    /// <summary>O aviso amarelo do item na janela (o roteiro confere), ou null se não está à vista.</summary>
    internal InfoBar? AvisoConferirDaJanela => avisoConferirNaJanela is { IsOpen: true } a && R.PropCampos.Children.Contains(a) ? a : null;
}
