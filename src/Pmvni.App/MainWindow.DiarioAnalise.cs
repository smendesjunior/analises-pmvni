using System.Text.Json;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Pmvni.Agentes;
using Pmvni.Composicao.Web;

namespace Pmvni.App;

public sealed partial class MainWindow
{
    async Task ConsultarMonitorSalvoAsync(string? trabalho)
    {
        var registros = await Task.Run(() =>
        {
            // Cada provedor mantém as execuções na pasta do próprio plugin.
            IEnumerable<string> pastas = trabalho is not null ? [trabalho] : Provedores.DaAnalise
                .Select(p => Path.Combine(PastaDados.Raiz, OrquestradorAnalise.NomeDoPlugin(p))).Where(Directory.Exists)
                .SelectMany(raiz => Directory.GetDirectories(raiz)).SelectMany(p => Directory.GetDirectories(p));
            return pastas.SelectMany(p => DiarioAnaliseChatGpt.Listar(Path.Combine(p, DiarioAnaliseChatGpt.Pasta)))
                .OrderByDescending(x => x.Consumo.Inicio).ToArray();
        });
        if (registros.Length == 0)
        {
            await MostrarDialogoAsync("Consumo e logs", new TextBlock { Text = "Ainda não há registros de monitoramento para esta seleção." });
            return;
        }
        var i = registros.Length == 1 ? 0 : await Perguntas.Atual.EscolherNaListaAsync("Consumo e logs", "Selecione uma execução.",
            registros.Select(x => $"{x.Consumo.Inicio.LocalDateTime:g} · {x.Consumo.Processo} · {x.Consumo.NomeExecutor} · {x.Consumo.Estado}").ToArray(), 0, "Consultar");
        if (i is not int indice || indice < 0 || indice >= registros.Length) return;
        var (arquivo, consumo) = registros[indice];
        await MostrarDialogoAsync($"Consumo e log · {consumo.NomeExecutor}", new ScrollViewer { MaxHeight = 540, Content = LeitorDoDiario(arquivo, consumo.Texto()) });
    }

    internal static ListView TerminalDoMonitor()
    {
        var terminal = new ListView
        {
            Padding = MotorInterface.RecuoDiario, CornerRadius = MotorInterface.RaioCartao,
            Header = new TextBlock { Text = "Início do log", FontFamily = Tipografia.RegistroMono,
                Foreground = new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.LightGray), Margin = new Thickness(8, 0, 0, 10) },
            Footer = new TextBlock { Text = "▌", FontSize = Tipografia.Subtitulo, Foreground = new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.LightGreen),
                Margin = new Thickness(8, 6, 0, 6) },
            Height = 410, SelectionMode = ListViewSelectionMode.None, IsItemClickEnabled = false,
            Background = new Microsoft.UI.Xaml.Media.SolidColorBrush(Windows.UI.Color.FromArgb(255, 25, 27, 31)),
            Foreground = new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.WhiteSmoke),
            FontFamily = Tipografia.RegistroMono, FontSize = Tipografia.Detalhe,
            ItemContainerStyle = (Style)Application.Current.Resources["PmvniVarLinhaDiario"],
            ItemTemplate = (DataTemplate)Application.Current.Resources["PmvniModeloLinhaDiario"]
        };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(terminal, "Terminal da análise");
        return terminal;
    }

    internal static FrameworkElement LeitorDoDiario(string arquivo, string resumoInicial)
    {
        // 2026-11-30: o log é um texto só (selecionável por inteiro, Ctrl+A e copiar), com um respiro entre os registros, o detalhe recuado
        // e o JSON bruto dos eventos reduzido ao que interessa (comando e saída, mensagem do agente). Antes cada linha era um item de lista.
        var painel = new StackPanel { Spacing = 8 };
        if (!string.IsNullOrEmpty(resumoInicial))
            painel.Children.Add(new TextBlock { Text = resumoInicial, TextWrapping = TextWrapping.Wrap });
        var seguir = new CheckBox { Content = "Acompanhar o fim do log", IsChecked = true };
        painel.Children.Add(seguir);
        var avisoCorte = new TextBlock { Text = "Exibindo os últimos 250 mil caracteres do log.", TextWrapping = TextWrapping.Wrap, Visibility = Visibility.Collapsed };
        painel.Children.Add(avisoCorte);
        var fundo = new Microsoft.UI.Xaml.Media.SolidColorBrush(Windows.UI.Color.FromArgb(255, 25, 27, 31));
        var texto = new TextBox
        {
            IsReadOnly = true, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, IsSpellCheckEnabled = false,
            Height = 460, Padding = MotorInterface.RecuoEditor, CornerRadius = MotorInterface.RaioCartao,
            FontFamily = Tipografia.CodigoMono, FontSize = Tipografia.Registro,
            Background = fundo, Foreground = new Microsoft.UI.Xaml.Media.SolidColorBrush(Windows.UI.Color.FromArgb(255, 222, 226, 232)),
            BorderThickness = MotorInterface.SemBorda,
        };
        // O TextBox troca o fundo ao passar o mouse e ao focar: os mesmos tons escuros nos dois estados.
        foreach (var chave in new[] { "TextControlBackgroundPointerOver", "TextControlBackgroundFocused" }) texto.Resources[chave] = fundo;
        foreach (var chave in new[] { "TextControlForegroundPointerOver", "TextControlForegroundFocused" }) texto.Resources[chave] = texto.Foreground;
        ScrollViewer.SetVerticalScrollBarVisibility(texto, ScrollBarVisibility.Auto);
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(texto, "Log da análise");
        painel.Children.Add(texto);
        var conteudo = new System.Text.StringBuilder();
        const int Limite = 250_000;   // o fim do log (os primeiros caracteres saem quando passa disso; menos texto, troca mais leve)
        void IrAoFim()
        {
            if (seguir.IsChecked != true) return;
            texto.SelectionStart = texto.Text.Length;
            LocalizarRolagem(texto)?.ChangeView(null, double.MaxValue, null, true);
        }
        long posicao = 0;
        bool lendo = false, pendente = false;
        int cortados = 0;
        seguir.Checked += (_, _) => { if (pendente) ExibirPendente(); else IrAoFim(); };
        texto.SelectionChanged += (_, _) => { if (texto.SelectionLength == 0) ExibirPendente(); };
        void ExibirPendente()
        {
            // A última linha pode ter chegado durante a seleção. Mostra o que já foi lido mesmo sem outro evento no arquivo.
            if (!pendente || !painel.IsLoaded || (texto.SelectionLength > 0 && seguir.IsChecked != true)) return;
            var deslocamento = LocalizarRolagem(texto)?.VerticalOffset ?? 0;
            var inicioSel = Math.Max(0, texto.SelectionStart - cortados);
            pendente = false; // Alterar Text ou Select pode disparar SelectionChanged de forma síncrona.
            cortados = 0;
            texto.Text = conteudo.ToString();
            if (seguir.IsChecked == true)
            {
                IrAoFim();
                // A altura do texto novo só sai na próxima medição: rola de novo depois dela.
                texto.DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, IrAoFim);
            }
            else
            {
                texto.Select(Math.Min(inicioSel, texto.Text.Length), 0);
                texto.DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
                {
                    if (seguir.IsChecked != true) LocalizarRolagem(texto)?.ChangeView(null, deslocamento, null, true);
                });
            }
        }
        async Task Atualizar()
        {
            if (lendo) return;
            lendo = true;
            try
            {
                while (painel.IsLoaded)
                {
                    var lote = await Task.Run(() => LerTrechoDoLog(DiarioAnaliseChatGpt.LogDe(arquivo), posicao));
                    if (!painel.IsLoaded) return;
                    if (lote.Reiniciar) { conteudo.Clear(); cortados = Limite; avisoCorte.Visibility = Visibility.Collapsed; }
                    foreach (var linha in lote.Linhas) conteudo.Append(linha).Append(Environment.NewLine);
                    pendente |= lote.Reiniciar || lote.Linhas.Count > 0;
                    if (conteudo.Length > Limite)
                    {
                        int excesso = conteudo.Length - Limite;
                        avisoCorte.Visibility = Visibility.Visible;
                        conteudo.Remove(0, excesso);
                        cortados = Math.Min(Limite, cortados + excesso);
                    }
                    posicao = lote.Proxima;
                    if (lote.Linhas.Count < 64) break;
                    await Task.Yield();
                }
                ExibirPendente();
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                var aviso = "Leitura do log: " + e.Message;
                if (!texto.Text.EndsWith(aviso, StringComparison.Ordinal)) texto.Text += Environment.NewLine + aviso;
            }
            finally { lendo = false; }
        }
        var pulso = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(700) };
        pulso.Tick += async (_, _) => await Atualizar();
        painel.Loaded += async (_, _) => { pulso.Start(); await Atualizar(); };
        painel.Unloaded += (_, _) => pulso.Stop();
        return painel;
    }

    static string DetalheParaTerminal(string? detalhe)
    {
        if (string.IsNullOrEmpty(detalhe)) return "";
        if (!detalhe.StartsWith('{')) return detalhe;
        try
        {
            using var json = JsonDocument.Parse(detalhe);
            if (json.RootElement.TryGetProperty("item", out var item) && item.ValueKind == JsonValueKind.Object &&
                item.TryGetProperty("command", out var cmd) && cmd.ValueKind == JsonValueKind.String)
            {
                var texto = "> " + cmd.GetString();
                if (item.TryGetProperty("aggregated_output", out var saida) && saida.ValueKind == JsonValueKind.String)
                    texto += Environment.NewLine + saida.GetString();
                if (item.TryGetProperty("exit_code", out var codigo) && codigo.ValueKind == JsonValueKind.Number)
                    texto += Environment.NewLine + "Código de saída: " + codigo;
                return texto;
            }
            // 2026-11-30: os demais eventos em JSON ficam só com o que interessa; o título da linha já diz o tipo.
            if (json.RootElement.TryGetProperty("item", out var it) && it.ValueKind == JsonValueKind.Object)
            {
                if (it.TryGetProperty("text", out var t) && t.ValueKind == JsonValueKind.String) return t.GetString() ?? "";
                if (it.TryGetProperty("message", out var m) && m.ValueKind == JsonValueKind.String) return m.GetString() ?? "";
                return "";
            }
            if (json.RootElement.TryGetProperty("type", out var tipo) && tipo.ValueKind == JsonValueKind.String
                && tipo.GetString() is "thread.started" or "turn.started" or "turn.completed" or "turn.failed") return "";
        }
        catch (JsonException) { }
        return detalhe;
    }

    static ScrollViewer? LocalizarRolagem(DependencyObject raiz)
    {
        if (raiz is ScrollViewer rolagem) return rolagem;
        for (var i = 0; i < Microsoft.UI.Xaml.Media.VisualTreeHelper.GetChildrenCount(raiz); i++)
            if (LocalizarRolagem(Microsoft.UI.Xaml.Media.VisualTreeHelper.GetChild(raiz, i)) is { } encontrada) return encontrada;
        return null;
    }

    static (long Proxima, bool Reiniciar, List<string> Linhas) LerTrechoDoLog(string caminho, long posicao)
    {
        using var arquivo = new FileStream(caminho, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        var reiniciar = arquivo.Length < posicao;
        arquivo.Position = reiniciar ? 0 : posicao;
        var proxima = arquivo.Position;
        var linhas = new List<string>();
        using var evento = new MemoryStream();
        var buffer = new byte[65536];
        int lidos;
        while ((lidos = arquivo.Read(buffer)) > 0)
        {
            var inicio = 0;
            for (int i = 0; i < lidos; i++)
            {
                if (buffer[i] != 10) continue;
                evento.Write(buffer, inicio, i - inicio);
                var texto = System.Text.Encoding.UTF8.GetString(evento.GetBuffer(), 0, (int)evento.Length);
                try
                {
                    if (JsonSerializer.Deserialize<EventoDoPlugin>(texto) is { } e)
                    {
                        // Reinterprete também recibos antigos, cujo título podia
                        // afirmar sucesso sem considerar o status da ferramenta.
                        if (e.Detalhe?.StartsWith('{') == true)
                        {
                            try
                            {
                                using var antigo = JsonDocument.Parse(e.Detalhe);
                                if (EventosCodex.Recibo(antigo.RootElement) is { } recibo)
                                    e = e with { Titulo = recibo.Titulo, Detalhe = recibo.Detalhe };
                            }
                            catch (JsonException) { }
                        }
                        texto = $"[{e.Hora.LocalDateTime:T}]  {e.Titulo}" + (DetalheParaTerminal(e.Detalhe) is { Length: > 0 } d
                            ? Environment.NewLine + string.Join(Environment.NewLine, d.ReplaceLineEndings("\n").Split('\n').Select(l => "      " + l)) : "") + Environment.NewLine;
                    }
                }
                catch (JsonException) { }
                using var leitor = new StringReader(texto);
                while (leitor.ReadLine() is { } linha)
                {
                    if (linha.Length == 0) linhas.Add("");
                    for (int j = 0; j < linha.Length; j += 1024)
                        linhas.Add(linha.Substring(j, Math.Min(1024, linha.Length - j)));
                }
                proxima = arquivo.Position - lidos + i + 1;
                if (linhas.Count >= 64) return (proxima, reiniciar, linhas);
                evento.SetLength(0);
                inicio = i + 1;
            }
            evento.Write(buffer, inicio, lidos - inicio);
        }
        return (proxima, reiniciar, linhas);
    }
}
