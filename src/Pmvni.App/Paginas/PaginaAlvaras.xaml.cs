using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Pmvni.Acompanhamento;

namespace Pmvni.App;

/// <summary>Consulta de alvarás (2026-12-02). Quem preenche e reage é a janela (MainWindow.Alvaras.cs).</summary>
public sealed partial class PaginaAlvaras : UserControl
{
    internal event Action<string>? PdfEscolhido;

    internal Func<LinhaAlvara, Task<IReadOnlyList<string>>>? ListarGed { get; set; }
    internal Func<LinhaAlvara, int, Task>? AbrirGed { get; set; }
    internal event Action<string, string>? FalhaGed;
    internal event Action<LinhaAlvara>? ConsultaGedConcluida;
    internal event Action? DocumentosFechados;

    public PaginaAlvaras() => InitializeComponent();

    async void AoClicarNoPdf(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { DataContext: LinhaAlvara linha } botao || !linha.TemPdf) return;
        if (linha.PodeGed && linha.Arquivos.Count == 0 && linha.Ged is null)
        {
            await ConsultarGedAsync(linha, botao);
            return;
        }
        if (linha.Arquivos.Count == 1 && !linha.PodeGed)
        {
            PdfEscolhido?.Invoke(linha.Arquivos[0]);
            return;
        }
        MostrarDocumentos(linha, botao);
    }

    void MostrarDocumentos(LinhaAlvara linha, Button botao)
    {
        var menu = new MenuFlyout();
        foreach (var relativo in linha.Arquivos)
        {
            var item = new MenuFlyoutItem { Text = "Alfresco · " + relativo };
            item.Click += (_, _) => PdfEscolhido?.Invoke(relativo);
            menu.Items.Add(item);
        }
        if (linha.Ged is { } documentos)
        {
            for (int i = 0; i < documentos.Count; i++)
            {
                var indice = i;
                var item = new MenuFlyoutItem { Text = "GED · " + documentos[i], Icon = new SymbolIcon(Symbol.View) };
                item.Click += async (_, _) =>
                {
                    try { if (AbrirGed is { } abrir) await abrir(linha, indice); }
                    catch (Exception ex) { FalhaGed?.Invoke("O documento do GED não abriu", ex.Message); }
                };
                menu.Items.Add(item);
            }
            if (documentos.Count == 0) menu.Items.Add(new MenuFlyoutItem { Text = "Sem documentos disponíveis para visualização no GED", IsEnabled = false });
        }
        if (linha.PodeGed)
        {
            var consultar = new MenuFlyoutItem { Text = linha.Ged is null ? "Consultar GED" : "Consultar GED novamente" };
            consultar.Click += async (_, _) => await ConsultarGedAsync(linha, botao);
            menu.Items.Add(consultar);
        }
        if (linha.Ged is not null) menu.Closed += (_, _) => DocumentosFechados?.Invoke();
        menu.ShowAt(botao);
    }

    async Task ConsultarGedAsync(LinhaAlvara linha, Button botao)
    {
        if (ListarGed is null || linha.Consultando) return;
        linha.Consultando = true;
        linha.Atualizar();
        try
        {
            linha.Ged = await ListarGed(linha);
            linha.Consultando = false;
            linha.Atualizar();
            ConsultaGedConcluida?.Invoke(linha);
            if (ReferenceEquals(botao.DataContext, linha) && botao.IsLoaded)
                MostrarDocumentos(linha, botao);
        }
        catch (Exception ex) { FalhaGed?.Invoke("A consulta ao GED falhou", ex.Message); }
        finally
        {
            linha.Consultando = false;
            linha.Atualizar();
        }
    }
}

public sealed class LinhaAlvara(Alvara a, IReadOnlyList<string>? arquivos) : System.ComponentModel.INotifyPropertyChanged
{
    public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged;
    internal void Atualizar() => PropertyChanged?.Invoke(this, new(string.Empty));
    readonly ExibicaoAlvara exibicao = ExibicaoAlvara.De(a);
    public Alvara Alvara => a;
    public (int Numero, int Ano)? Identificacao { get; } = IndiceAlfresco.IdentificarProtocolo(a);
    public int AnoProcesso => Identificacao?.Ano ?? a.Ano;
    public bool PodeGed => Identificacao?.Ano >= ConsultaGed.AnoInicial;
    public IReadOnlyList<string>? Ged { get; internal set; }
    internal bool Consultando { get; set; }
    public IReadOnlyList<string> Arquivos { get; } = arquivos ?? [];
    bool AlfrescoIndexado { get; } = arquivos is not null;
    public int TotalDocumentos => Arquivos.Count + (Ged?.Count ?? 0);
    public bool AusenciaConfirmada => Identificacao is not null && TotalDocumentos == 0 && (!PodeGed || Ged is not null) && (AnoProcesso > 2018 || AlfrescoIndexado);
    public bool TemPdf => !Consultando && (PodeGed || Arquivos.Count > 0);
    public string TextoPdf => Consultando ? "Consultando…" : (PodeGed && Ged is null, TotalDocumentos) switch
    {
        (true, 0) => "Consultar GED", (true, _) => "Documentos",
        (false, 0) => AusenciaConfirmada ? (PodeGed ? "Sem documentos" : "Sem PDF") : "—",
        (false, 1) => PodeGed ? "Ver documento" : "Abrir PDF", _ => PodeGed ? $"Ver {TotalDocumentos} documentos" : $"Ver {TotalDocumentos} PDFs"
    };
    public string DicaPdf => PodeGed ? "Consultar os documentos deste processo no GED" +
        (AnoProcesso <= 2018 ? " e os PDFs indexados no Alfresco." : ".") :
        Arquivos.Count == 1 ? Arquivos[0] : AusenciaConfirmada ? "Sem PDF no Alfresco." : "Documentos do Alfresco.";
    public string AcaoPdfAcessivel => $"{TextoPdf} · {Protocolo} · {Nome}";
    public string Ano => AnoProcesso.ToString(System.Globalization.CultureInfo.InvariantCulture);
    public string Protocolo => a.Protocolo;
    public string Numero => Identificacao?.Numero.ToString(System.Globalization.CultureInfo.InvariantCulture)
        ?? (string.IsNullOrWhiteSpace(Protocolo) || Protocolo.Trim() == Ano ? "—" : Protocolo);
    public string Nome => a.Nome;
    public string GlifoAcaoPdf => !PodeGed && Arquivos.Count == 1 ? Glifos.AbrirEmOutraJanela : Glifos.Proximo;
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
