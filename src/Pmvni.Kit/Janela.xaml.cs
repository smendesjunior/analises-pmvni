using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;
using Windows.Graphics;
using Windows.Storage.Pickers;

namespace Pmvni.Kit;

public sealed partial class Janela : Window
{
    readonly Pedido pedido;
    readonly Dictionary<string, (string Estado, string Detalhe, string Acao)> etapas = new();
    bool instalado, configurar, ocupado, terminou;
    string pastaAtual = "", ultima = "", modo = "", registro = "";
    [DllImport("user32.dll")] static extern uint GetDpiForWindow(IntPtr janela);

    internal Janela(Pedido entrada)
    {
        pedido = entrada;
        InitializeComponent();
        var area = DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Primary).WorkArea;
        var escala = GetDpiForWindow(WinRT.Interop.WindowNative.GetWindowHandle(this)) / 96d;
        var largura = Math.Min(area.Width, (int)(686 * escala));
        var altura = Math.Min(area.Height, (int)(620 * escala));
        if (AppWindow.Presenter is OverlappedPresenter apresentador)
        {
            apresentador.PreferredMinimumWidth = Math.Min(largura, (int)(380 * escala));
            apresentador.PreferredMinimumHeight = Math.Min(altura, (int)(390 * escala));
        }
        AppWindow.MoveAndResize(new RectInt32(area.X + (area.Width-largura)/2, area.Y + (area.Height-altura)/2, largura, altura));
        AppWindow.Closing += (_, e) => {
            if (ocupado) { e.Cancel = true; Alertar("Aguarde a conclusão para fechar a janela."); }
        };
        Raiz.SizeChanged += (_, _) => {
            var compacto = Raiz.ActualWidth < 530 || Alternativa.DesiredSize.Width + Acoes.DesiredSize.Width + 60 > Raiz.ActualWidth;
            Grid.SetRow(Acoes, compacto ? 1 : 0);
            Grid.SetColumn(Acoes, compacto ? 0 : 1);
            Grid.SetColumnSpan(Acoes, compacto ? 2 : 1);
            Rodape.RowSpacing = compacto && Alternativa.Visibility == Visibility.Visible ? 8 : 0;
        };
        try
        {
            var cfg = JsonSerializer.Deserialize<JsonElement>(File.ReadAllText(pedido.Configuracao));
            pastaAtual = Campo(cfg, "processos_root");
            instalado = pastaAtual != "" && Campo(cfg,"kit_root") != "";
            if (DateTime.TryParse(Campo(cfg, "atualizado_em"), out var data)) ultima = $"Última atualização em {data:dd/MM/yyyy} às {data:HH:mm}.";
            Codex.IsChecked = Campo(cfg, "codex_por_winget") == "sim";
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { }
        Pasta.Text = pedido.Valor("processos") ?? pastaAtual;
        Limpeza.IsChecked = pedido.Tem("sim");
        MostrarInicio(!instalado || pedido.Modo == "instalar" || pedido.Valor("processos") != null);
        if (pedido.Modo is not ("" or "instalar"))
            Raiz.Loaded += async (_, _) => { if (!ocupado && !terminou) await Executar(pedido.Modo); };
    }

    static string Campo(JsonElement obj, string campo) =>
        obj.ValueKind == JsonValueKind.Object && obj.TryGetProperty(campo, out var valor) ? valor.ToString() : "";
    static Visibility Mostrar(bool sim) => sim ? Visibility.Visible : Visibility.Collapsed;

    void MostrarInicio(bool editar)
    {
        Simbolo.Glyph = "\uE7B8";
        Environment.ExitCode = 3;
        configurar = editar;
        terminou = false;
        Aviso.IsOpen = false;
        Inicio.Visibility = Visibility.Visible;
        Execucao.Visibility = Visibility.Collapsed;
        Titulo.Text = editar ? (instalado ? "Configurar o kit" : "Instalar o kit PMVNI") : "Kit PMVNI";
        Subtitulo.Text = editar ? "Escolha onde ficam as análises, os despachos e os documentos." : ultima == "" ? "Kit instalado neste computador." : ultima;
        Escolha.Visibility = Opcoes.Visibility = Mostrar(editar);
        Caminho.Text = pastaAtual;
        Caminho.Visibility = Mostrar(!editar);
        Alternativa.Content = "Verificar instalação";
        Alternativa.Visibility = Mostrar(!editar);
        Secundario.Content = editar ? (instalado && pedido.Modo == "" ? "Voltar" : "Cancelar") : "Configurar";
        Principal.Content = editar ? (instalado ? "Reinstalar" : "Instalar") : "Atualizar kit";
        Principal.IsEnabled = true;
        Rolagem.ChangeView(null, 0, null);
    }

    void Alertar(string mensagem) { Aviso.Message = mensagem; Aviso.IsOpen = true; Aviso.StartBringIntoView(); }
    void Editar(object sender, TextChangedEventArgs e) { if (Aviso != null) Aviso.IsOpen = false; }
    async void Procurar(object sender, RoutedEventArgs e)
    {
        try
        {
            var seletor = new FolderPicker();
            seletor.FileTypeFilter.Add("*");
            WinRT.Interop.InitializeWithWindow.Initialize(seletor, WinRT.Interop.WindowNative.GetWindowHandle(this));
            if (await seletor.PickSingleFolderAsync() is { } pasta) Pasta.Text = pasta.Path;
        }
        catch { Alertar("Cole o caminho da pasta no campo acima."); }
    }
    async void Alternar(object sender, RoutedEventArgs e)
    {
        if (!terminou) { await Executar("auditar"); return; }
        try { Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "notepad.exe")) { UseShellExecute = false, ArgumentList = { registro } }); }
        catch { Alertar("Registro disponível em " + registro); }
    }
    void Voltar(object sender, RoutedEventArgs e)
    {
        if (terminou) Close();
        else if (!configurar) MostrarInicio(true);
        else if (instalado && pedido.Modo == "") MostrarInicio(false);
        else Close();
    }
    async void Avancar(object sender, RoutedEventArgs e)
    {
        if (!terminou) await Executar(configurar ? "instalar" : "atualizar");
        else if (Environment.ExitCode == 0 || modo is "ajuda" or "--help" or "detectar") Close();
        else if (modo == "instalar") MostrarInicio(true);
        else await Executar(modo);
    }

    async Task Executar(string tarefa)
    {
        if (ocupado) return;
        ocupado = true;
        Principal.IsEnabled = Secundario.IsEnabled = false;
        Aviso.IsOpen = false;
        modo = tarefa;
        var eventos = pedido.Valor("eventos") ?? Path.Combine(Path.GetTempPath(), $"pmvni-{Guid.NewGuid():N}.jsonl");
        try
        {
            var args = pedido.Args.ToList();
            if (pedido.Modo == "") args.Add(tarefa);
            if (tarefa == "instalar")
            {
                Pasta.IsEnabled = false;
                Buscar.IsEnabled = false;
                var caminho = Pasta.Text.Trim().Trim('"');
                if (!Path.IsPathFullyQualified(caminho) || !await Task.Run(() => Directory.Exists(caminho)).WaitAsync(TimeSpan.FromSeconds(12)))
                {
                    MostrarInicio(true);
                    Alertar("Escolha uma pasta existente e acessível neste computador ou na rede.");
                    return;
                }
                args.AddRange(["--processos", caminho]);
                args.RemoveAll(x => x.Equals("--sim", StringComparison.OrdinalIgnoreCase));
                if (Limpeza.IsChecked == true) args.Add("--sim");
                if (Codex.IsChecked != true) args.Add("--sem-codex");
            }
            terminou = false;
            Simbolo.Glyph = "\uE895";
            registro = Historico.Text = "";
            etapas.Clear();
            Linhas.Children.Clear();
            Inicio.Visibility = Alternativa.Visibility = Secundario.Visibility = Visibility.Collapsed;
            Execucao.Visibility = Progresso.Visibility = Visibility.Visible;
            Detalhes.IsExpanded = Resultado.IsOpen = false;
            Titulo.Text = modo switch { "instalar" => "Instalando o kit", "auditar" => "Verificando a instalação", "espelhar" => "Publicando o kit",
                "detectar" => "Verificando este computador", "ajuda" or "--help" => "Ajuda do instalador", _ => "Atualizando o kit" };
            Subtitulo.Text = "Você pode minimizar esta janela enquanto o trabalho continua.";
            Contador.Text = "Aguarde…";
            Passo.Text = "Preparando os componentes";
            Barra.IsIndeterminate = true;
            Principal.Content = "Em andamento";
            Rolagem.ChangeView(null, 0, null);
            var (codigo, texto) = await Motor.Rodar(args, eventos, Receber);
            Historico.Text = texto;
            Finalizar(codigo);
        }
        catch (TimeoutException) { MostrarInicio(true); Alertar("A pasta não respondeu. Confira a conexão com a rede e tente novamente."); }
        catch (Exception e) { Historico.Text = e.Message; Finalizar(1); }
        finally
        {
            Pasta.IsEnabled = true;
            Buscar.IsEnabled = true;
            Secundario.IsEnabled = true;
            ocupado = false;
            Principal.IsEnabled = true;
            if (pedido.Valor("eventos") == null) try { File.Delete(eventos); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
    }

    void Receber(JsonElement dado)
    {
        string Ler(string chave) => Campo(dado, chave);
        switch (Ler("t"))
        {
            case "inicio": registro = Ler("log"); break;
            case "passo":
                Passo.Text = Ler("titulo");
                if (int.TryParse(Ler("n"), out var n) && int.TryParse(Ler("total"), out var total) && total > 0)
                {
                    Barra.IsIndeterminate = false;
                    Barra.Value = 100d * (n - 1) / total;
                    Contador.Text = $"Etapa {n} de {total}";
                }
                break;
            case "etapa":
                etapas[Ler("nome")] = (Ler("situacao"), Ler("detalhe"), Ler("acao"));
                ExibirEtapas();
                break;
            case "log":
                Historico.Text += Ler("texto") + "\n";
                break;
        }
    }
    void ExibirEtapas()
    {
        Linhas.Children.Clear();
        foreach (var (nome, item) in etapas.Reverse().OrderByDescending(x => x.Value.Estado is "FALHOU" or "PENDENTE"))
        {
            var (glifo, situacao) = item.Estado switch {
                "OK" => ("\uE73E", "Concluído"), "PENDENTE" => ("\uE7BA", "Pendente"), "FALHOU" => ("\uEA39", "Falha"),
                "PULADO" => ("\uE738", "Ignorado"), "SIMULADO" => ("\uE930", "Simulado"), _ => ("\uE823", "Em andamento") };
            var faixa = new Grid { ColumnSpacing = 12 };
            faixa.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            faixa.ColumnDefinitions.Add(new ColumnDefinition());
            faixa.Children.Add(new FontIcon { Glyph = glifo, FontSize = 16 });
            var texto = new StackPanel { Spacing = 3 };
            texto.Children.Add(new TextBlock { Text = nome + "  ·  " + situacao, TextWrapping = TextWrapping.Wrap });
            if (item.Estado is "FALHOU" or "PENDENTE" or "PULADO")
                texto.Children.Add(new TextBlock { Text = (item.Detalhe + "\n" + item.Acao).Trim(), Style = (Style)Raiz.Resources["Nota"], IsTextSelectionEnabled = true });
            Grid.SetColumn(texto, 1);
            faixa.Children.Add(texto);
            Linhas.Children.Add(new Border { Style = (Style)Raiz.Resources["Cartao"], Padding = new Thickness(16,10,16,10), Child = faixa });
        }
    }
    void Finalizar(int codigo)
    {
        terminou = true;
        Environment.ExitCode = codigo;
        Inicio.Visibility = Progresso.Visibility = Visibility.Collapsed;
        Execucao.Visibility = Visibility.Visible;
        var sucesso = codigo == 0;
        Simbolo.Glyph = sucesso ? "\uE73E" : "\uE7BA";
        Titulo.Text = codigo switch {
            0 => modo switch { "instalar" => "Instalação concluída", "auditar" or "detectar" => "Verificação concluída",
                "espelhar" => "Publicação concluída", "ajuda" or "--help" => "Ajuda do instalador", _ => "Atualização concluída" },
            3 => "Instalação cancelada", 4 => "Operação adiada", 10 => "Concluído com pendências", 41 => "Fonte indisponível",
            42 => "Pacote inválido", _ => "Não foi possível concluir" };
        Subtitulo.Text = sucesso && etapas.Count > 0
            ? $"{etapas.Count} itens verificados. Consulte o registro para mais detalhes."
            : $"Código de saída {codigo}";
        Resultado.Severity = codigo is 3 or 4 or 10 or 41 ? InfoBarSeverity.Warning : InfoBarSeverity.Error;
        Resultado.Message = codigo switch {
            2 => "Confira a pasta e as opções informadas.", 3 => "Revise a autorização para limpar versões antigas antes de reinstalar.",
            4 => "Aguarde o fim da análise ou da outra execução do kit.", 10 => "Confira os itens marcados como pendentes.",
            41 => "Confira a conexão com a rede da Prefeitura.", 42 => "Peça ao responsável pelo kit que confira o pacote.",
            _ => "Consulte os detalhes técnicos ou abra o registro para identificar o problema." };
        Resultado.IsOpen = !sucesso;
        Detalhes.IsExpanded = etapas.Count == 0;
        Alternativa.Content = "Abrir registro";
        Alternativa.Visibility = Mostrar(registro != "");
        Secundario.Content = "Fechar";
        Secundario.Visibility = Mostrar(!sucesso && modo is not ("ajuda" or "--help" or "detectar"));
        Principal.Content = Secundario.Visibility == Visibility.Visible ? (modo == "instalar" ? "Revisar opções" : "Tentar novamente") : "Fechar";
        Rolagem.ChangeView(null, 0, null);
    }
}
