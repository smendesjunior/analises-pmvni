using Microsoft.UI.Xaml.Controls;
using Pmvni.Acompanhamento;

namespace Pmvni.App;

/// <summary>Consulta de alvarás (2026-12-02). Quem preenche e reage é a janela (MainWindow.Alvaras.cs).</summary>
public sealed partial class PaginaAlvaras : UserControl
{
    public PaginaAlvaras() => InitializeComponent();
}

/// <summary>Uma linha da tabela de alvarás (para o x:Bind).</summary>
public sealed class LinhaAlvara(Alvara a, bool comEndereco = true, bool comObs = true)
{
    public Alvara Alvara { get; } = a;
    public string Ano => a.Ano.ToString(System.Globalization.CultureInfo.InvariantCulture);
    public string Protocolo => a.Protocolo;
    public string Nome => a.Nome;
    public string Tipo => a.Tipo;
    public string Area => a.Area;
    public string Endereco => a.Endereco;
    public string Obs => a.Obs;
    /// <summary>As colunas Endereço e Observação somem quando nenhuma linha do resultado tem o dado.</summary>
    public Microsoft.UI.Xaml.GridLength LarguraEndereco => comEndereco ? new(1.4, Microsoft.UI.Xaml.GridUnitType.Star) : new(0);
    public Microsoft.UI.Xaml.GridLength LarguraObs => comObs ? new(1.2, Microsoft.UI.Xaml.GridUnitType.Star) : new(0);
    public string NomeAcessivel => string.Join(", ", new[] { "Alvará " + a.Protocolo, a.Nome, a.Tipo, a.Area, a.Endereco, a.Obs }.Where(t => t.Length > 0));
}
