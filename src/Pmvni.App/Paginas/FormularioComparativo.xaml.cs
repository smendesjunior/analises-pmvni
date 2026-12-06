using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Pmvni.Agentes;
using Pmvni.Revisao;

namespace Pmvni.App;

/// <summary>2026-12-06: o formulário de Relatórios › Comparar projetos (o diálogo é montado em MainWindow.Comparativo.cs).</summary>
public sealed partial class FormularioComparativo : UserControl
{
    readonly List<string> arquivosA = [], arquivosB = [];
    /// <summary>Os rótulos que o usuário não mudou acompanham o tipo de comparação.</summary>
    string rotuloPadraoA = "", rotuloPadraoB = "";

    public FormularioComparativo()
    {
        InitializeComponent();
        foreach (var (id, nome) in TiposDeComparacao.Todos) CaixaTipo.Items.Add(new ComboBoxItem { Content = nome, Tag = id });
        CaixaTipo.SelectionChanged += (_, _) => AplicarRotulosDoTipo();
        CaixaTipo.SelectedIndex = 0;
        BotaoLimparA.Click += (_, _) => { arquivosA.Clear(); Atualizar(); };
        BotaoLimparB.Click += (_, _) => { arquivosB.Clear(); Atualizar(); };
        Atualizar();
    }

    /// <summary>Chamado quando a lista de arquivos muda (o diálogo habilita "Comparar").</summary>
    internal event Action? Mudou;

    internal IReadOnlyList<string> ArquivosA => arquivosA;
    internal IReadOnlyList<string> ArquivosB => arquivosB;
    internal string Tipo => (CaixaTipo.SelectedItem as ComboBoxItem)?.Tag as string ?? TiposDeComparacao.Livre;
    internal Processo? Processo => (CaixaProcesso.SelectedItem as ComboBoxItem)?.Tag as Processo;
    internal string Rotulo(bool a) => (a ? RotuloA : RotuloB).Text.Trim() is { Length: > 0 } t ? t : a ? "Projeto A" : "Projeto B";
    internal string? Pedido => string.IsNullOrWhiteSpace(CaixaPedido.Text) ? null : CaixaPedido.Text.Trim();
    internal bool Completo => arquivosA.Count > 0 && arquivosB.Count > 0;

    internal void DefinirProcessos(IReadOnlyList<Processo> processos, Processo? sugerido)
    {
        CaixaProcesso.Items.Clear();
        CaixaProcesso.Items.Add(new ComboBoxItem { Content = "Sem processo" });
        var escolhido = 0;
        foreach (var p in processos)
        {
            CaixaProcesso.Items.Add(new ComboBoxItem { Content = p.NomePasta, Tag = p });
            if (sugerido is not null && string.Equals(p.Pasta, sugerido.Pasta, StringComparison.OrdinalIgnoreCase)) escolhido = CaixaProcesso.Items.Count - 1;
        }
        CaixaProcesso.SelectedIndex = escolhido;
    }

    internal void Acrescentar(bool a, IEnumerable<string> caminhos)
    {
        var lista = a ? arquivosA : arquivosB;
        foreach (var c in caminhos)
            if (!lista.Contains(c, StringComparer.OrdinalIgnoreCase)) lista.Add(c);
        Atualizar();
    }

    void AplicarRotulosDoTipo()
    {
        var (ra, rb) = Tipo switch
        {
            TiposDeComparacao.Revisoes => ("Revisão anterior", "Nova revisão"),
            TiposDeComparacao.Disciplinas => ("Arquitetura", "Bombeiros"),
            _ => ("Projeto A", "Projeto B"),
        };
        if (RotuloA.Text.Trim().Length == 0 || RotuloA.Text == rotuloPadraoA) RotuloA.Text = ra;
        if (RotuloB.Text.Trim().Length == 0 || RotuloB.Text == rotuloPadraoB) RotuloB.Text = rb;
        (rotuloPadraoA, rotuloPadraoB) = (ra, rb);
    }

    void Atualizar()
    {
        ListaA.ItemsSource = arquivosA.Select(Path.GetFileName).ToList();
        ListaB.ItemsSource = arquivosB.Select(Path.GetFileName).ToList();
        ListaA.Visibility = arquivosA.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        ListaB.Visibility = arquivosB.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        VazioA.Visibility = arquivosA.Count > 0 ? Visibility.Collapsed : Visibility.Visible;
        VazioB.Visibility = arquivosB.Count > 0 ? Visibility.Collapsed : Visibility.Visible;
        BotaoLimparA.IsEnabled = arquivosA.Count > 0;
        BotaoLimparB.IsEnabled = arquivosB.Count > 0;
        Mudou?.Invoke();
    }
}
