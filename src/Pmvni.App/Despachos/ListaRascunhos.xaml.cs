using System.Globalization;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Pmvni.Revisao;

namespace Pmvni.App;

public sealed record LinhaRascunho(FichaRascunho Ficha, bool Atual, bool SemProcesso)
{
    public string Titulo => string.Join(" · ", new[] { RegistroModelos.Rotulo(Ficha.Tipo), Ficha.Protocolo,
        SemProcesso ? "Sem processo" : "", Atual ? "Em edição" : "" }.Where(s => !string.IsNullOrWhiteSpace(s)));
    public string Nome => !string.IsNullOrWhiteSpace(Ficha.Requerente) ? Ficha.Requerente
        : Path.GetFileName(Path.TrimEndingDirectorySeparator(Ficha.PastaProcesso));
    public string Data => Ficha.GravadoEm.ToLocalTime().ToString("dd/MM/yyyy 'às' HH:mm", Formatos.Cultura)
        + " · " + (Ficha.Relatorio is null ? "Sem relatório" : Path.GetFileName(Ficha.Relatorio));
    public string Detalhe => $"{Titulo}\n{Nome}\n{Data}\n{Ficha.PastaProcesso}";
    public string Acao => Atual ? "Continuar" : "Retomar";
    public string NomeRetomar => $"{Acao} {Titulo} · {Nome}";
    public string NomeDescartar => $"Descartar {Titulo} · {Nome}";
}

public sealed partial class ListaRascunhos : UserControl
{
    IReadOnlyList<LinhaRascunho> linhas = [];
    internal event Action<LinhaRascunho, bool>? Escolheu;

    public ListaRascunhos() => InitializeComponent();

    internal void Carregar(IReadOnlyList<LinhaRascunho> itens, bool falha, string busca)
    {
        linhas = itens;
        Aviso.Title = "Não foi possível ler todos os rascunhos. Os arquivos foram mantidos.";
        Aviso.IsOpen = falha;
        Busca.Visibility = itens.Count > 4 || busca.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        Busca.Text = busca;
        Atualizar();
    }

    internal string Pesquisa => Busca.Text;
    void Filtrar(object sender, TextChangedEventArgs e) => Atualizar();
    void Atualizar()
    {
        var termo = Busca.Text.Trim();
        var visiveis = linhas.Where(l => Formatos.Cultura.CompareInfo.IndexOf(l.Detalhe, termo,
            CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace) >= 0).ToList();
        Lista.ItemsSource = visiveis;
        Lista.Visibility = visiveis.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        Vazio.Visibility = visiveis.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        Vazio.Text = linhas.Count > 0 ? "Nenhum rascunho corresponde à pesquisa."
            : Aviso.IsOpen ? "Nenhum rascunho disponível para exibição."
            : "Ainda não há rascunhos. Ao editar um despacho, ele aparecerá aqui.";
    }

    void Retomar(object sender, RoutedEventArgs e) => Escolheu?.Invoke((LinhaRascunho)((Button)sender).Tag, false);
    void Descartar(object sender, RoutedEventArgs e) => Escolheu?.Invoke((LinhaRascunho)((Button)sender).Tag, true);
}
