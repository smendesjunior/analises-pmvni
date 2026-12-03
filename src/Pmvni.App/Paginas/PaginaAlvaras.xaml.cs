using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Pmvni.Acompanhamento;

namespace Pmvni.App;

/// <summary>Consulta de alvarás (2026-12-02). Quem preenche e reage é a janela (MainWindow.Alvaras.cs).</summary>
public sealed partial class PaginaAlvaras : UserControl
{
    internal event Action<string>? PdfEscolhido;

    public PaginaAlvaras() => InitializeComponent();

    void AoClicarNoPdf(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { DataContext: LinhaAlvara linha } botao || !linha.TemPdf) return;
        if (linha.Arquivos.Count == 1)
        {
            PdfEscolhido?.Invoke(linha.Arquivos[0]);
            return;
        }

        var menu = new MenuFlyout();
        foreach (var relativo in linha.Arquivos)
        {
            var item = new MenuFlyoutItem { Text = relativo };
            item.Click += (_, _) => PdfEscolhido?.Invoke(relativo);
            menu.Items.Add(item);
        }
        menu.ShowAt(botao);
    }
}

/// <summary>Uma linha da tabela de alvarás (para o x:Bind).</summary>
public sealed class LinhaAlvara(Alvara a, IReadOnlyList<string>? arquivos)
{
    readonly ExibicaoAlvara exibicao = ExibicaoAlvara.De(a);
    private bool PdfIndexado { get; } = arquivos is not null;
    public IReadOnlyList<string> Arquivos { get; } = arquivos ?? [];
    public bool TemPdf => Arquivos.Count > 0;
    public string TextoPdf => Arquivos.Count switch { 0 => PdfIndexado ? "Sem PDF" : "—", 1 => "Abrir PDF", _ => $"Ver {Arquivos.Count} PDFs" };
    public string DicaPdf => Arquivos.Count switch
    {
        0 => PdfIndexado ? "Nenhum PDF corresponde a este processo no índice do Alfresco." : "Índice do Alfresco indisponível.",
        1 => Arquivos[0],
        _ => "Escolher entre os PDFs deste processo."
    };
    public string AcaoPdfAcessivel => $"{TextoPdf} · {Protocolo} · {Nome}";
    public string Ano => a.Ano.ToString(System.Globalization.CultureInfo.InvariantCulture);
    public string Protocolo => a.Protocolo;
    public string Nome => a.Nome;
    public string GlifoAcaoPdf => Arquivos.Count == 1 ? Glifos.AbrirEmOutraJanela : Glifos.Proximo;
    public Visibility MostraGlifoAcao => TemPdf ? Visibility.Visible : Visibility.Collapsed;
    public string Tipo => exibicao.Assunto.Length > 0 ? exibicao.Assunto : "—";
    public string Area => exibicao.Area.Length > 0 ? exibicao.Area : "—";
    public string Endereco => a.Endereco.Length > 0 ? a.Endereco : "—";
    public string Situacao => exibicao.Situacao;
    public string Observacao => exibicao.Observacao;
    public Visibility TemSituacao => Situacao.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    public Visibility TemObservacao => Observacao.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    public string NomeAcessivel => string.Join(", ", new[] { "Processo " + a.Protocolo, a.Nome, a.Tipo, a.Area, a.Endereco, a.Obs }.Where(t => t.Length > 0));
}
