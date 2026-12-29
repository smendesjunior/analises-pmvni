using System.Diagnostics;
using System.Text.Json;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;
using Pmvni.Composicao.Web;
using Pmvni.Correio;

namespace Pmvni.App;

public sealed partial class MainWindow
{
    // O servidor retém apenas SEARCH TEXT, preservando a resposta de cabeçalhos,
    // a leitura dos corpos e o acesso aos anexos em outras conexões.
    async Task ConferirPesquisaEmCursoAsync()
    {
        var lab = LaboratorioEmail.CarregarSeAutoteste() ?? throw new InvalidOperationException("Laboratório ausente.");
        var dados = Environment.GetEnvironmentVariable(PastaDados.VariavelAmbiente)!;
        var servidor = Directory.GetParent(lab.Controle)!;
        if (!string.Equals(servidor.Parent?.FullName, Directory.GetParent(dados)!.FullName, StringComparison.OrdinalIgnoreCase) ||
            !servidor.Name.StartsWith("pmvni-lab-", StringComparison.Ordinal) || Path.GetFileName(lab.Controle) != "controle.json" ||
            (servidor.Attributes & FileAttributes.ReparsePoint) != 0)
            throw new InvalidOperationException("O controle deve estar na pasta do laboratório.");
        var pasta = Directory.CreateDirectory(Path.Combine(dados, "pesquisa")).FullName;
        var ct = vidaCorreio.Token;
        var tempo = Stopwatch.StartNew();
        void Registrar(string texto) => File.AppendAllText(Path.Combine(pasta, "ensaio.txt"),
            $"{tempo.ElapsedMilliseconds} ms · {texto}{Environment.NewLine}");
        async Task Esperar(Func<bool> pronto, string erro, int limite = 6000)
        {
            long inicio = tempo.ElapsedMilliseconds;
            while (!pronto())
            {
                if (tempo.ElapsedMilliseconds - inicio >= limite) throw new InvalidOperationException(erro);
                await Task.Delay(30, ct);
            }
        }
        async Task Controlar(string acao)
        {
            var ordem = Path.Combine(servidor.FullName, Guid.NewGuid().ToString("N") + ".tmp");
            await File.WriteAllBytesAsync(ordem, JsonSerializer.SerializeToUtf8Bytes(new { acao }), ct);
            File.Move(ordem, lab.Controle);
            await Esperar(() => !File.Exists(lab.Controle), "O laboratório não confirmou " + acao);
        }
        int Retidas()
        {
            using var json = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(servidor.FullName, "estatisticas.json")));
            return json.RootElement.TryGetProperty("textoRetido", out var valor) ? valor.GetInt32() : 0;
        }

        await Controlar("conversa-pesquisa");
        await MudarModuloAsync(Modulo.Correio);
        var pagina = await AguardarPaginaAsync();
        var lista = (ListView)pagina.FindName("Lista");
        var historico = (ListView)pagina.FindName("Historico");
        var auxiliar = (Grid)pagina.FindName("Auxiliar");
        var conferindo = (ProgressBar)pagina.FindName("ConferindoHistorico");
        LinhaMensagemEmail? Resultado() => lista.Items.OfType<LinhaMensagemEmail>().FirstOrDefault(l =>
            l.Mensagem.MessageId == "revisao@laboratorio.invalid");
        bool LeituraPronta()
        {
            var cartoes = NosDe(historico).OfType<CartaoEmail>().Where(c => c.IsLoaded).ToArray();
            return cartoes.Length == 2 && cartoes.All(c => c.Visual.Expandido && c.Visual.Mensagem.Anexos.Length == 3 &&
                ((TextBlock)c.FindName("Texto")).Text.Contains("ajustes solicitados") &&
                NosDe(c).OfType<Expander>().Any(e => e.Header as string == "Mensagens citadas"));
        }

        // O registro circular evita E/S a cada medida e conserva as larguras
        // imediatamente anteriores a um eventual LayoutCycleException.
        var tamanhos = new Queue<string>();
        var faixas = new HashSet<EstiloEmailAnexos>();
        void Medir(object sender, SizeChangedEventArgs e)
        {
            if (tamanhos.Count == 64) tamanhos.Dequeue();
            tamanhos.Enqueue($"{tempo.ElapsedMilliseconds} ms · {((EstiloEmailAnexos)sender).Mensagem.Chave.Pasta} · " +
                $"{e.PreviousSize.Width:F2} → {e.NewSize.Width:F2}");
        }
        void Observar(object? sender, object e)
        {
            if (faixas.Count >= 2) return;
            foreach (var faixa in NosDe(historico).OfType<EstiloEmailAnexos>())
                if (faixas.Add(faixa)) faixa.SizeChanged += Medir;
        }
        void GravarMedidas() => File.AppendAllLines(Path.Combine(pasta, "medidas.txt"), tamanhos);
        void Falhou(object sender, Microsoft.UI.Xaml.UnhandledExceptionEventArgs e)
        {
            if (e.Exception is LayoutCycleException) GravarMedidas();
        }
        var timer = Raiz.DispatcherQueue.CreateTimer();
        timer.Interval = TimeSpan.FromMilliseconds(40);
        long anterior = 0, maior = 0;
        void Pulsar()
        {
            var agora = tempo.ElapsedMilliseconds;
            maior = Math.Max(maior, agora - anterior);
            anterior = agora;
        }
        timer.Tick += (_, _) => Pulsar();
        var tamanho = AppWindow.Size;
        var debug = Application.Current.DebugSettings;
        var nivel = debug.LayoutCycleTracingLevel;
        Application.Current.UnhandledException += Falhou;
        try
        {
            debug.LayoutCycleTracingLevel = LayoutCycleTracingLevel.High;
            int rodada = 0;
            foreach (var largura in (Environment.GetEnvironmentVariable("PMVNI_LARGURAS_PESQUISA") ?? "2192,2192").Split(','))
            {
                rodada++;
                AppWindow.Resize(new(int.Parse(largura), (int)(850 * Raiz.XamlRoot.RasterizationScale)));
                await Task.Delay(300, ct);
                Registrar($"Rodada {rodada} · janela {AppWindow.Size.Width} px · escala {Raiz.XamlRoot.RasterizationScale:F2}");
                await Controlar("pausar-texto");
                historico.LayoutUpdated += Observar;
                var bloquearHistorico = rodada % 2 == 0;
                Task abertura = Task.CompletedTask, pesquisa = Task.CompletedTask;
                try
                {
                    var retidas = Retidas();
                    pesquisa = pagina.PesquisarAsync("Romério", AlcancePesquisa.Todas);
                    await Esperar(() => Resultado() != null, "A primeira etapa não trouxe o nome pesquisado.", 15000);
                    await Esperar(() => Retidas() > retidas, "A busca não chegou à etapa TEXT.", 15000);
                    // Repita com a conferência das outras pastas ainda em curso.
                    if (bloquearHistorico) await Controlar("pausar-busca");
                    if (pesquisa.IsCompleted) throw new InvalidOperationException("A pesquisa terminou antes de abrir o resultado.");
                    var linha = Resultado()!;
                    if (linha.Mensagem.Previa.Length < 150)
                        throw new InvalidOperationException("A prévia IMAP longa é indispensável para reproduzir a redução de largura.");
                    Registrar("Cabeçalho recebido com TEXT retido. Abrindo a conversa.");
                    maior = 0;
                    var inicio = anterior = tempo.ElapsedMilliseconds;
                    timer.Start();
                    lista.SelectedItem = linha;
                    abertura = pagina.AbrirAlvoAsync(linha.Mensagem.Chave);
                    await Esperar(() => faixas.Count == 2, "As duas faixas de anexos não foram montadas.");
                    await CapturaXaml.CapturarXamlAsync(historico, Path.Combine(pasta, $"previa-{rodada}.png"));
                    await Esperar(LeituraPronta, "Os dois corpos com citações e três anexos não substituíram as prévias.");
                    var leitura = tempo.ElapsedMilliseconds - inicio;
                    var (_, antesDaFoto) = await ConferirAcoesCartaoAsync(pagina, linha.Mensagem.Chave, ct);
                    if (bloquearHistorico && !conferindo.IsIndeterminate)
                        throw new InvalidOperationException("A conferência deveria continuar ativa ao abrir a imagem.");
                    Pulsar();
                    Registrar($"Dois corpos em {leitura} ms · cliques em {anterior - inicio} ms · " +
                        $"conferindo {conferindo.IsIndeterminate} · histórico {historico.ActualWidth:F2} DIPs.");
                    await CapturaXaml.CapturarXamlAsync(historico, Path.Combine(pasta, $"conversa-{rodada}.png"));
                    // Enquanto a foto é gravada, uma atualização da mensagem
                    // pode ter reciclado a célula. Acione o botão sob o ponteiro agora.
                    var (_, arquivo) = await ConferirAcoesCartaoAsync(pagina, linha.Mensagem.Chave, ct);
                    bool clicou = false;
                    void Clicou(object sender, RoutedEventArgs e) => clicou = true;
                    arquivo.Click += Clicou;
                    try
                    {
                        Registrar($"Botão substituído após captura {arquivo != antesDaFoto} · ativo {arquivo.IsLoaded}.");
                        ((IInvokeProvider)new ButtonAutomationPeer(arquivo)).Invoke();
                        await Esperar(() => clicou && NosDe(auxiliar).OfType<Image>().Any(i => i.Source != null),
                            "O clique não abriu a imagem.");
                    }
                    catch (InvalidOperationException)
                    {
                        var aviso = (InfoBar)pagina.FindName("Aviso");
                        Registrar($"Clique recebido {clicou} · botão montado {arquivo.IsLoaded} · visor {auxiliar.Visibility} · " +
                            $"aviso {aviso.IsOpen} {aviso.Message} · maior intervalo {maior} ms.");
                        await CapturaXaml.CapturarXamlAsync(Raiz, Path.Combine(pasta, $"falha-{rodada}.png"));
                        throw;
                    }
                    finally { arquivo.Click -= Clicou; }
                    Pulsar();
                    Registrar($"Imagem aberta com TEXT retido · maior intervalo da interface {maior} ms.");
                    if (maior > 1000 || leitura > 6000) throw new InvalidOperationException("A leitura bloqueou a interface.");
                }
                finally
                {
                    timer.Stop();
                    historico.LayoutUpdated -= Observar;
                    foreach (var faixa in faixas) faixa.SizeChanged -= Medir;
                    faixas.Clear();
                    GravarMedidas();
                    tamanhos.Clear();
                    if (bloquearHistorico) await Controlar("retomar-busca");
                    await Controlar("retomar-texto");
                }
                await Task.WhenAll(pesquisa, abertura).WaitAsync(TimeSpan.FromSeconds(5), ct);
                await pagina.VoltarAsync().WaitAsync(TimeSpan.FromSeconds(8), ct);
                await Esperar(LeituraPronta, "O retorno da imagem não remontou a conversa.");
                await pagina.VoltarAsync().WaitAsync(TimeSpan.FromSeconds(20), ct);
                await Esperar(() => lista.ActualWidth > 0 && Resultado() != null, "O retorno perdeu o resultado pesquisado.");
                Registrar("Volta à conversa e à pesquisa concluída.");
            }
        }
        finally
        {
            Application.Current.UnhandledException -= Falhou;
            debug.LayoutCycleTracingLevel = nivel;
            AppWindow.Resize(tamanho);
        }
    }
}
