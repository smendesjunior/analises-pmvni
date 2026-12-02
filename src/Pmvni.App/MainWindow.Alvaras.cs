using System.Globalization;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Pmvni.Acompanhamento;

namespace Pmvni.App;

/// <summary>Consulta de alvarás (2026-12-02): a "LISTA DE ALVARÁ" mais recente da pasta do cadastro do kit (ListaAlvaras), lida fora da
/// thread da janela e relida quando o arquivo muda. A pesquisa (texto e ano) filtra a tabela; Enter ou o botão Pesquisar aplicam. Só consulta.</summary>
public sealed partial class MainWindow
{
    PaginaAlvaras Al => PaginaDeAlvaras;
    IReadOnlyList<Alvara> alvaras = [];
    string? arquivoAlvaras;
    DateTime marcaAlvaras;
    bool lendoAlvaras;
    const string TodosOsAnos = "Todos os anos";

    void IniciarAlvaras()
    {
        var p = Al;
        p.BotaoPesquisar.Click += (_, _) => FiltrarAlvaras();
        p.CaixaPesquisa.KeyDown += (_, e) =>
        {
            if (e.Key != Windows.System.VirtualKey.Enter) return;
            e.Handled = true;
            FiltrarAlvaras();
        };
        // Apagar tudo mostra a lista inteira de novo, sem precisar do botão.
        p.CaixaPesquisa.TextChanged += (_, _) => { if (p.CaixaPesquisa.Text.Length == 0) FiltrarAlvaras(); };
        p.CaixaAno.SelectionChanged += (_, _) => FiltrarAlvaras();
        p.Vazio.ComandoEscolhido += async id => await ExecutarComandoAsync(id);
        manipuladores[ComandosApp.AlvarasRecarregar] = () => LerAlvarasAsync(forcar: true);
        manipuladores[ComandosApp.AlvarasAbrirExcel] = () =>
        {
            if (arquivoAlvaras is { } f && !AberturaExterna.Abrir(f, out var motivo))
                AvisarAlvaras(InfoBarSeverity.Error, "A lista não abriu", motivo ?? f);
            return Task.CompletedTask;
        };
    }

    Task EntrarEmAlvarasAsync() => LerAlvarasAsync(forcar: false);

    /// <summary>Lê a lista (só quando mudou, ou quando <paramref name="forcar"/>) e mostra.</summary>
    async Task LerAlvarasAsync(bool forcar)
    {
        if (lendoAlvaras) return;
        var p = Al;
        var arquivo = ListaAlvaras.Localizar(ajustes.PastaKitEfetiva);
        if (arquivo is null)
        {
            alvaras = [];
            arquivoAlvaras = null;
            MostrarAlvaras([]);
            p.Vazio.Definir(Modulo.Alvaras, "A lista de alvarás não foi encontrada",
                $"Coloque a planilha \"LISTA DE ALVARÁ…\" em {ListaAlvaras.PastaNoKit}, dentro do kit, e leia a lista de novo.", null, null);
            p.Vazio.Visibility = Visibility.Visible;
            p.Lista.Visibility = Visibility.Collapsed;
            return;
        }
        var marca = File.GetLastWriteTimeUtc(arquivo);
        if (!forcar && arquivo == arquivoAlvaras && marca == marcaAlvaras && alvaras.Count > 0) return;
        lendoAlvaras = true;
        p.Anel.IsActive = true;
        p.TextoContagem.Text = "Lendo a lista…";
        try
        {
            var lidos = await Task.Run(() => ListaAlvaras.Ler(arquivo));
            if (fechada) return;
            alvaras = lidos;
            arquivoAlvaras = arquivo;
            marcaAlvaras = marca;
            MontarAnosDosAlvaras();
            p.Aviso.IsOpen = false;
            FiltrarAlvaras();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or System.Xml.XmlException)
        {
            RegistroErros.Gravar("alvaras.ler", e);
            AvisarAlvaras(InfoBarSeverity.Error, "A lista de alvarás não pôde ser lida", e.Message);
        }
        finally
        {
            lendoAlvaras = false;
            p.Anel.IsActive = false;
        }
    }

    void MontarAnosDosAlvaras()
    {
        var p = Al;
        var escolhido = p.CaixaAno.SelectedItem as string;
        p.CaixaAno.Items.Clear();
        p.CaixaAno.Items.Add(TodosOsAnos);
        foreach (var ano in ListaAlvaras.Anos(alvaras)) p.CaixaAno.Items.Add(ano.ToString(CultureInfo.InvariantCulture));
        p.CaixaAno.SelectedItem = escolhido is not null && p.CaixaAno.Items.Contains(escolhido) ? escolhido : TodosOsAnos;
    }

    void FiltrarAlvaras()
    {
        if (lendoAlvaras && alvaras.Count == 0) return;
        var p = Al;
        int? ano = p.CaixaAno.SelectedItem is string s && int.TryParse(s, NumberStyles.None, CultureInfo.InvariantCulture, out var a) ? a : null;
        MostrarAlvaras(ListaAlvaras.Filtrar(alvaras, p.CaixaPesquisa.Text, ano));
    }

    void MostrarAlvaras(IReadOnlyList<Alvara> achados)
    {
        var p = Al;
        // As colunas sem dado em nenhuma linha do resultado (Endereço só existe em alguns anos) somem e o espaço vai para as outras.
        var comEndereco = achados.Any(a => a.Endereco.Length > 0);
        var comObs = achados.Any(a => a.Obs.Length > 0);
        p.ColunaEndereco.Width = comEndereco ? new GridLength(1.4, GridUnitType.Star) : new GridLength(0);
        p.ColunaObs.Width = comObs ? new GridLength(1.2, GridUnitType.Star) : new GridLength(0);
        p.TituloEndereco.Visibility = comEndereco ? Visibility.Visible : Visibility.Collapsed;
        p.TituloObs.Visibility = comObs ? Visibility.Visible : Visibility.Collapsed;
        p.Lista.ItemsSource = achados.Select(a => new LinhaAlvara(a, comEndereco, comObs)).ToList();
        var total = alvaras.Count;
        p.TextoContagem.Text = total == 0 ? "" : total.ToString("N0", Formatos.Cultura) + " alvarás";
        var anos = ListaAlvaras.Anos(alvaras);
        p.TextoSubtitulo.Text = anos.Count == 0 ? "Alvarás expedidos, da lista do cadastro municipal."
            : $"Alvarás expedidos de {anos[^1]} a {anos[0]}, da lista do cadastro municipal.";
        var filtrando = p.CaixaPesquisa.Text.Trim().Length > 0 || p.CaixaAno.SelectedItem is string s && s != TodosOsAnos;
        if (total > 0 && achados.Count == 0)
        {
            p.Vazio.Definir(Modulo.Alvaras, "Nenhum alvará encontrado", "Confira o nome, o protocolo ou o ano, ou limpe a pesquisa.", null, null);
            p.Vazio.Visibility = Visibility.Visible;
            p.Lista.Visibility = Visibility.Collapsed;
        }
        else if (total > 0)
        {
            p.Vazio.Visibility = Visibility.Collapsed;
            p.Lista.Visibility = Visibility.Visible;
        }
        p.Rodape.Text = arquivoAlvaras is null ? ""
            : (filtrando ? $"{achados.Count.ToString("N0", Formatos.Cultura)} de {total.ToString("N0", Formatos.Cultura)} alvarás" : $"{total.ToString("N0", Formatos.Cultura)} alvarás")
              + $" · {Path.GetFileName(arquivoAlvaras)} (gravada em {File.GetLastWriteTime(arquivoAlvaras):dd/MM/yyyy})";
    }

    void AvisarAlvaras(InfoBarSeverity severidade, string titulo, string mensagem)
    {
        var aviso = Al.Aviso;
        aviso.Severity = severidade;
        aviso.Title = titulo;
        aviso.Message = mensagem;
        aviso.IsOpen = true;
    }
}
