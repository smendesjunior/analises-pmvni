using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Windows.ApplicationModel.DataTransfer;

namespace Pmvni.App;

public sealed partial class LinhaCategoriaAnexos : UserControl
{
    public LinhaCategoriaAnexos() => InitializeComponent();

    internal event Action<AnexoNovo>? Remover;
    internal event DragEventHandler? ArquivosSoltos;
    internal void Configurar(string nome, string glifo, string? descricao, RoutedEventHandler anexar)
    {
        TituloCategoria.Text = nome;
        Icone.Glyph = glifo;
        Descricao.Text = descricao ?? "";
        Descricao.Visibility = descricao is null ? Visibility.Collapsed : Visibility.Visible;
        AutomationProperties.SetName(Zona, "Área de soltura de " + nome);
        AutomationProperties.SetName(Botao, "Anexar arquivos em " + nome);
        ToolTipService.SetToolTip(Botao, "Selecionar arquivos para " + nome);
        Botao.Click += anexar;
    }

    internal void MostrarArquivos(AnexoNovo[] anexos)
    {
        if (Arquivos.ItemsSource is AnexoNovo[] anteriores && anteriores.AsSpan().SequenceEqual(anexos)) return;
        Arquivos.ItemsSource = anexos;
        RealcarDestino(false);
        Quantidade.Text = anexos.Length == 1 ? "1 arquivo" : $"{anexos.Length} arquivos";
        Quantidade.Visibility = anexos.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    void AoRemover(object sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: AnexoNovo anexo }) Remover?.Invoke(anexo);
    }

    internal void RealcarDestino(bool aceita)
    {
        Movimento.Destino(Realce, aceita);
        var texto = aceita ? "Solte aqui para anexar" :
            Arquivos.ItemsSource is AnexoNovo[] { Length: > 0 } ? "Arraste mais arquivos aqui" : "Arraste e solte arquivos aqui";
        if (Dica.Text != texto) Dica.Text = texto;
    }

    void Arrastar(object sender, DragEventArgs e)
    {
        var aceita = IsEnabled && e.DataView.Contains(StandardDataFormats.StorageItems);
        RealcarDestino(aceita);
        e.AcceptedOperation = aceita ? DataPackageOperation.Copy : DataPackageOperation.None;
        if (aceita) e.DragUIOverride.Caption = "Anexar em " + TituloCategoria.Text;
        e.Handled = true;
    }

    void Sair(object sender, DragEventArgs e) => RealcarDestino(false);

    void Soltar(object sender, DragEventArgs e)
    {
        RealcarDestino(false);
        if (IsEnabled) ArquivosSoltos?.Invoke(this, e);
    }
}
