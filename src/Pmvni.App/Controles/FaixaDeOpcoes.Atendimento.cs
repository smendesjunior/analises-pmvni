using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace Pmvni.App;

public sealed partial class FaixaDeOpcoes
{
    internal event Action<string, Button?>? AcaoAtendimento;
    bool temAtendimento;
    bool ativoAtendimento;
    string nomeAtendimento = "";

    void PrepararAtendimento()
    {
        // O clique na faixa não deve tirar o foco do compositor. Tab continua alcançando os botões.
        EscolherAtendente.AllowFocusOnInteraction = AtalhosAtendimento.AllowFocusOnInteraction = false;
        EscolherAtendente.Click += (_, _) => AcaoAtendimento?.Invoke("atendente", EscolherAtendente);
        AtalhosAtendimento.Click += (_, _) => AcaoAtendimento?.Invoke("atalhos", AtalhosAtendimento);
        AjustesAtendimento.Click += (_, _) => AcaoAtendimento?.Invoke("opcoes", AjustesAtendimento);
        Dicas.Aplicar(AtalhosAtendimento, "Atalhos", "Abre os atalhos de atendimento cadastrados no Editor.");
        Dicas.Aplicar(AjustesAtendimento, "Configurações do atendimento", "Configura o atendimento sem sair da conversa.");
        ToolTipService.SetToolTip(AtendimentoAtivo, "Atendimento ativo");
        ToolTipService.SetToolTip(AtendimentoInativo, "Atendimento desligado");
    }

    internal void EstadoAtendimento(bool presente, bool ativo = false, string nome = "")
    {
        if (temAtendimento == presente && ativoAtendimento == ativo && nomeAtendimento == nome) return;
        temAtendimento = presente;
        ativoAtendimento = ativo;
        nomeAtendimento = nome;
        EscolherAtendente.IsEnabled = AtalhosAtendimento.IsEnabled = ativo;
        AtendimentoAtivo.Visibility = ativo ? Visibility.Visible : Visibility.Collapsed;
        AtendimentoInativo.Visibility = ativo ? Visibility.Collapsed : Visibility.Visible;
        NomeAtendente.Text = nome.Length == 0 ? "Atendente" : nome;
        var rotulo = nome.Length == 0 ? "Selecionar atendente" : "Atendente " + nome;
        AutomationProperties.SetName(EscolherAtendente, rotulo);
        Dicas.Aplicar(EscolherAtendente, rotulo, "Seleciona quem vai atender no WhatsApp.");
        ExibirAtendimento();
    }

    void ExibirAtendimento()
    {
        var exibir = temAtendimento && definicao?.Modulo == Modulo.WhatsApp && indiceAba == 0;
        if (!exibir && GrupoAtendimento.Visibility == Visibility.Visible)
            AcaoAtendimento?.Invoke("fechar", null);
        GrupoAtendimento.Visibility = exibir ? Visibility.Visible : Visibility.Collapsed;
        if (exibir) DimensionarAtendimento(ActualWidth);
    }

    void DimensionarAtendimento(double largura)
    {
        if (!temAtendimento) return;
        NomeAtendente.MaxWidth = Math.Clamp(largura * .18, 72, 210);
        NomeAtendente.Visibility = largura >= 510 ? Visibility.Visible : Visibility.Collapsed;
        TextoAtalhosAtendimento.Visibility = largura >= 700 ? Visibility.Visible : Visibility.Collapsed;
    }

    internal bool AtendimentoVisivel => GrupoAtendimento.Visibility == Visibility.Visible;
    internal StackPanel ControlesAtendimento => GrupoAtendimento;
}
