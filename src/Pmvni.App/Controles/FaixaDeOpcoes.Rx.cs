using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace Pmvni.App;

public sealed partial class FaixaDeOpcoes
{
    internal event Action<string, Button?>? AcaoRx;
    bool temRx;
    bool ativoRx;
    string nomeRx = "";

    void PrepararRx()
    {
        // O clique na faixa não deve tirar o foco do compositor. Tab continua alcançando os botões.
        AtendimentoRx.AllowFocusOnInteraction = AtalhosRx.AllowFocusOnInteraction = false;
        AtendimentoRx.Click += (_, _) => AcaoRx?.Invoke("atendente", AtendimentoRx);
        AtalhosRx.Click += (_, _) => AcaoRx?.Invoke("atalhos", AtalhosRx);
        AjustesRx.Click += (_, _) => AcaoRx?.Invoke("opcoes", AjustesRx);
        Dicas.Aplicar(AtalhosRx, "Atalhos", "Abre os atalhos de atendimento cadastrados no RX Assistente.");
        Dicas.Aplicar(AjustesRx, "Configurações do RX Assistente", "Configura o atendimento sem sair da conversa.");
        ToolTipService.SetToolTip(RxAtivo, "RX Assistente ativo");
        ToolTipService.SetToolTip(RxInativo, "RX Assistente desligado");
    }

    internal void EstadoRx(bool presente, bool ativo = false, string nome = "")
    {
        if (temRx == presente && ativoRx == ativo && nomeRx == nome) return;
        temRx = presente;
        ativoRx = ativo;
        nomeRx = nome;
        AtendimentoRx.IsEnabled = AtalhosRx.IsEnabled = ativo;
        RxAtivo.Visibility = ativo ? Visibility.Visible : Visibility.Collapsed;
        RxInativo.Visibility = ativo ? Visibility.Collapsed : Visibility.Visible;
        AtendenteRx.Text = nome.Length == 0 ? "Atendente" : nome;
        var rotulo = nome.Length == 0 ? "Selecionar atendente" : "Atendente " + nome;
        AutomationProperties.SetName(AtendimentoRx, rotulo);
        Dicas.Aplicar(AtendimentoRx, rotulo, "Seleciona quem vai atender no WhatsApp.");
        ExibirRx();
    }

    void ExibirRx()
    {
        var exibir = temRx && definicao?.Modulo == Modulo.WhatsApp && indiceAba == 0;
        if (!exibir && GrupoRx.Visibility == Visibility.Visible)
            AcaoRx?.Invoke("fechar", null);
        GrupoRx.Visibility = exibir ? Visibility.Visible : Visibility.Collapsed;
        if (exibir) DimensionarRx(ActualWidth);
    }

    void DimensionarRx(double largura)
    {
        if (!temRx) return;
        AtendenteRx.MaxWidth = Math.Clamp(largura * .18, 72, 210);
        AtendenteRx.Visibility = largura >= 510 ? Visibility.Visible : Visibility.Collapsed;
        TextoAtalhosRx.Visibility = largura >= 700 ? Visibility.Visible : Visibility.Collapsed;
    }

    internal bool RxVisivel => GrupoRx.Visibility == Visibility.Visible;
    internal StackPanel ControlesRx => GrupoRx;
}
