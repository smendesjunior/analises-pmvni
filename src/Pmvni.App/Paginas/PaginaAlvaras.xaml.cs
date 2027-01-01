using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Pmvni.Acompanhamento;
using Pmvni.Imoveis;

namespace Pmvni.App;

/// <summary>Consulta de alvarás (2026-12-02). Quem preenche e reage é a janela (MainWindow.Alvaras.cs).</summary>
public sealed partial class PaginaAlvaras : UserControl
{
    internal event Action<LinhaAlvara>? MapaEscolhido;
    void AoMostrarNoMapa(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: LinhaAlvara linha }) MapaEscolhido?.Invoke(linha);
    }
    internal event Action<string>? PdfEscolhido;
    internal event Action<LinhaAlvara, string?>? ExplorerEscolhido;

    void AoAbrirNoExplorer(object sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: LinhaAlvara { PodeExplorer: true } linha })
            ExplorerEscolhido?.Invoke(linha, null);
    }

    internal static ContentDialog DialogoArquivosAlvara(LinhaAlvara linha)
    {
        var lista = new ListView { ItemsSource = linha.Arquivos, SelectionMode = ListViewSelectionMode.Single, MaxHeight = 350 };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(lista, "Arquivos do Alfresco");
        var dialogo = new ContentDialog
        {
            Title = $"Escolha o arquivo · {linha.Numero}{linha.SufixoAno}",
            Content = lista, PrimaryButtonText = "Abrir no Explorer", CloseButtonText = "Cancelar", IsPrimaryButtonEnabled = false
        };
        lista.SelectionChanged += (_, _) => dialogo.IsPrimaryButtonEnabled = lista.SelectedItem is string;
        return dialogo;
    }

    internal Func<ContentDialog, Task<ContentDialogResult>>? MostrarDialogo { get; set; }

    internal async Task<string?> EscolherArquivoNoExplorerAsync(LinhaAlvara linha)
    {
        var dialogo = DialogoArquivosAlvara(linha);
        dialogo.XamlRoot = XamlRoot;
        dialogo.RequestedTheme = ActualTheme;
        VisualDialogos.Preparar(dialogo, Glifos.Documento);
        var res = MostrarDialogo is { } mostrar ? await mostrar(dialogo) : await VisualDialogos.ExibirAsync(dialogo);
        return res == ContentDialogResult.Primary ? ((ListView)dialogo.Content).SelectedItem as string : null;
    }


    internal Func<LinhaAlvara, Task<IReadOnlyList<string>>>? ListarGed { get; set; }
    internal Func<LinhaAlvara, int, Task>? AbrirGed { get; set; }
    internal event Action<string, string>? FalhaGed;
    internal event Action<LinhaAlvara>? ConsultaGedConcluida;
    internal event Action? DocumentosFechados;
    /// <summary>A consulta ao GED de uma linha acabou (com ou sem resultado): a janela refaz a lista se a linha já foi trocada.</summary>
    internal event Action<LinhaAlvara>? ConsultaGedEncerrada;
    /// <summary>Protocolos com consulta ao GED em curso: a lista refeita no meio da consulta mantém o "Consultando…".</summary>
    internal HashSet<(int Numero, int Ano)> EmConsultaGed { get; } = [];

    public PaginaAlvaras()
    {
        InitializeComponent();
        EstadoAlfresco.RegisterPropertyChangedCallback(TextBlock.TextProperty,(_,_) =>
            EstadoAlfresco.Visibility=string.IsNullOrWhiteSpace(EstadoAlfresco.Text)?Visibility.Collapsed:Visibility.Visible);
    }

    async void AoClicarNoPdf(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { DataContext: LinhaAlvara linha } botao || !linha.TemPdf) return;
        if (linha.PodeGed && linha.Ged is null)
        {
            await ConsultarGedAsync(linha, botao);
            return;
        }
        if (linha.Arquivos.Count == 1)
        {
            PdfEscolhido?.Invoke(linha.Arquivos[0]);
            return;
        }
        MostrarDocumentos(linha, botao);
    }

    void MostrarDocumentos(LinhaAlvara linha, Button botao)
    {
        var menu = PartesDoMotor.CriarMenu();
        foreach (var relativo in linha.Arquivos)
        {
            var item = new MenuFlyoutItem { Text = "Alfresco · " + relativo };
            Dicas.Aplicar(item, item.Text, "Abre o PDF deste processo no acervo do Alfresco.");
            item.Click += (_, _) => PdfEscolhido?.Invoke(relativo);
            menu.Items.Add(item);
        }
        if (linha.Ged is { } documentos)
        {
            for (int i = 0; i < documentos.Count; i++)
            {
                var indice = i;
                var item = new MenuFlyoutItem { Text = "GED · " + documentos[i], Icon = new FontIcon { Glyph = Glifos.Visualizar, Style = (Style)Application.Current.Resources["PmvniIconeAcao"] } };
                Dicas.Aplicar(item, item.Text, "Abre o documento selecionado no GED.");
                item.Click += async (_, _) =>
                {
                    try { if (AbrirGed is { } abrir) await abrir(linha, indice); }
                    catch (Exception ex) { FalhaGed?.Invoke("O documento do GED não abriu", ex.Message); }
                };
                menu.Items.Add(item);
            }
            if (documentos.Count == 0)
            {
                var indisponivel = new MenuFlyoutItem { Text = "Sem documentos disponíveis para visualização no GED", IsEnabled = false };
                Dicas.Aplicar(indisponivel, indisponivel.Text, "A consulta ao GED não retornou documentos que possam ser abertos.");
                menu.Items.Add(indisponivel);
            }
        }
        if (linha.PodeGed)
        {
            var consultar = new MenuFlyoutItem { Text = linha.Ged is null ? "Consultar GED" : "Consultar GED novamente" };
            Dicas.Aplicar(consultar, consultar.Text, "Busca no GED os documentos vinculados a este processo.");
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
        if (linha.Identificacao is { } chave) EmConsultaGed.Add(chave);
        linha.Atualizar();
        try
        {
            linha.Ged = await ListarGed(linha);
            linha.Consultando = false;
            if (linha.Identificacao is { } feita) EmConsultaGed.Remove(feita);
            linha.Atualizar();
            ConsultaGedConcluida?.Invoke(linha);
            if (ReferenceEquals(botao.DataContext, linha) && botao.IsLoaded)
                MostrarDocumentos(linha, botao);
        }
        catch (OperationCanceledException) { }   // login guardado ou saída do Essencial no meio da consulta: nada a avisar
        catch (Exception ex) { FalhaGed?.Invoke("A consulta ao GED falhou", ex.Message); }
        finally
        {
            linha.Consultando = false;
            if (linha.Identificacao is { } fim) EmConsultaGed.Remove(fim);
            linha.Atualizar();
            ConsultaGedEncerrada?.Invoke(linha);
        }
    }
}

public sealed class LinhaAlvara(Alvara a, IReadOnlyList<string>? arquivos, bool alfrescoParcial = false) : System.ComponentModel.INotifyPropertyChanged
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
    bool AlfrescoIndexado { get; } = arquivos is not null && !alfrescoParcial;
    public int TotalDocumentos => Arquivos.Count + (Ged?.Count ?? 0);
    /// <summary>Anos sem acervo digital: depois do Alfresco (até 2018) e antes do GED.</summary>
    public bool SemAcervo => !PodeGed && AnoProcesso > 2018;
    /// <summary>A fonte do ano foi consultada e não tem nada: GED consultado, ou Alfresco indexado. Ano sem acervo não confirma nada.</summary>
    public bool AusenciaConfirmada => Identificacao is not null && TotalDocumentos == 0 && (PodeGed ? Ged is not null : !SemAcervo && AlfrescoIndexado);
    public bool TemPdf => !Consultando && (PodeGed || Arquivos.Count > 0);
    public string TextoPdf => Consultando ? "Consultando…" : (PodeGed && Ged is null, TotalDocumentos) switch
    {
        (true, _) => "Consultar GED",
        (false, 0) => AusenciaConfirmada ? (PodeGed ? "Sem documentos" : "Sem PDF") : alfrescoParcial && !PodeGed && !SemAcervo ? "A conferir" : "—",
        (false, 1) => PodeGed ? "Ver documento" : "Abrir PDF", _ => PodeGed ? $"Ver {TotalDocumentos} documentos" : $"Ver {TotalDocumentos} PDFs"
    };
    public string DicaPdf => PodeGed ? "Consultar os documentos deste processo no GED." :
        SemAcervo ? "Sem acervo digital para este ano: o Alfresco vai até 2018 e o GED começa em " + ConsultaGed.AnoInicial + "." :
        alfrescoParcial ? "Parte do acervo não pôde ser consultada. Confira o acesso e releia o índice." :
        Arquivos.Count == 1 ? Arquivos[0] : AusenciaConfirmada ? "Sem PDF no Alfresco." : "Documentos do Alfresco.";
    bool localizandoMapa;
    public bool LocalizandoMapa
    {
        get => localizandoMapa;
        internal set
        {
            if (localizandoMapa == value) return;
            localizandoMapa = value;
            PropertyChanged?.Invoke(this, new(nameof(TextoMapa)));
            PropertyChanged?.Invoke(this, new(nameof(AcaoMapaAcessivel)));
            PropertyChanged?.Invoke(this, new(nameof(PodeLocalizarMapa)));
        }
    }
    public string TextoMapa => LocalizandoMapa ? "Localizando…" : "Mostrar no mapa";
    public string AcaoMapaAcessivel => $"{TextoMapa} · {Numero}{SufixoAno} · {Nome}";
    public bool PodeLocalizarMapa => !LocalizandoMapa;
    public bool PodeExplorer => Identificacao.HasValue || Arquivos.Count > 0;
    public string AcaoExplorerAcessivel => $"Abrir no Explorer · {Numero}{SufixoAno} · {Nome}";
    public string DicaExplorer => Arquivos.Count > 0 ? "Mostra o PDF do Alfresco no Explorador." :
        PodeExplorer ? "Localizar a pasta do processo." : "Protocolo sem identificação ou arquivo local.";
    public string AcaoPdfAcessivel => $"{TextoPdf} · {Numero}{SufixoAno} · {Nome}";
    public string Ano => AnoProcesso.ToString(System.Globalization.CultureInfo.InvariantCulture);
    public string Protocolo => a.Protocolo;
    public string Numero => Identificacao?.Numero.ToString(System.Globalization.CultureInfo.InvariantCulture)
        ?? (string.IsNullOrWhiteSpace(Protocolo) || Protocolo.Trim() == Ano ? "—" : Protocolo);
    public string SufixoAno => Identificacao is null && Numero.Contains('/') ? "" : "/" + Ano;
    public string Nome => a.Nome;
    public string GlifoAcaoPdf => Arquivos.Count == 1 ? Glifos.AbrirEmOutraJanela : Glifos.Proximo;
    public Visibility MostraGlifoAcao => TemPdf ? Visibility.Visible : Visibility.Collapsed;
    public string Tipo => exibicao.Assunto.Length > 0 ? exibicao.Assunto : "—";
    public string Area => exibicao.Area.Length > 0 ? exibicao.Area : "—";
    string enderecoPdf = "";
    public string Endereco => exibicao.Endereco.Any(char.IsLetterOrDigit) ? exibicao.Endereco :
        enderecoPdf.Length > 0 ? enderecoPdf : "—";
    public string InscricaoPdf { get; private set; } = "";
    public Visibility TemInscricaoPdf => InscricaoPdf.Length > 0 ? Visibility.Visible : Visibility.Collapsed;

    internal void AplicarDadosPdf(IReadOnlyDictionary<string, DadosImovelAlfresco> indice, Cadastro? cadastro)
    {
        if (Arquivos.Count == 0) return;
        var dados = Arquivos.Where(indice.ContainsKey).Select(c => indice[c]).ToList();
        var enderecosPdf = dados.SelectMany(d => d.Enderecos).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        enderecoPdf = enderecosPdf.Count switch
        {
            0 => "",
            1 => enderecosPdf[0],
            _ => "Endereços divergentes nos PDFs"
        };
        var inscricoes = dados.SelectMany(d => d.Inscricoes).Distinct().ToList();
        if (enderecoPdf.Length == 0 && !exibicao.Endereco.Any(char.IsLetterOrDigit) && cadastro is not null && inscricoes.Count > 0)
        {
            var enderecos = inscricoes.Select(cadastro.EnderecoDaInscricao).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            if (enderecos is [{ Length: > 0 } comum]) enderecoPdf = comum + " (cadastro)";
        }
        var candidatos = dados.SelectMany(d => d.TerrenosCandidatos).Distinct().ToList();
        var referencias = new List<string>();
        if (inscricoes.Count > 0) referencias.Add("Inscrição: " + string.Join(", ", inscricoes));
        if (cadastro is not null)
            foreach (var inscricao in inscricoes)
                if (cadastro.SituacaoHistorica(inscricao) is { } situacao)
                    referencias.Add($"{inscricao} · cadastro {situacao}. Confira a vigência.");
        if (candidatos.Count > 0) referencias.Add("Terreno candidato: " + string.Join(", ", candidatos));
        InscricaoPdf = string.Join("\n", referencias);
        PropertyChanged?.Invoke(this, new(nameof(Endereco)));
        PropertyChanged?.Invoke(this, new(nameof(InscricaoPdf)));
        PropertyChanged?.Invoke(this, new(nameof(TemInscricaoPdf)));
        PropertyChanged?.Invoke(this, new(nameof(NomeAcessivel)));
    }
    public string Situacao => exibicao.Situacao;
    public string Observacao => exibicao.Observacao;
    public Visibility Aprovado => Situacao.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
    public Visibility TemSituacao => Situacao.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    public Visibility TemObservacao => Observacao.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    public string NomeAcessivel => string.Join(", ", new[]
    {
        $"Processo {Numero}{SufixoAno}", Nome, exibicao.Assunto, Observacao,
        Situacao.Length == 0 ? "Aprovado" : Situacao, exibicao.Area, Endereco, InscricaoPdf
    }.Where(t => t.Length > 0 && t != "—"));
    public override string ToString() => NomeAcessivel;
}
