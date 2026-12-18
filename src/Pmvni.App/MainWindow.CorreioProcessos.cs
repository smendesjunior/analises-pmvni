using Microsoft.UI.Xaml;
using System.Diagnostics;
using System.Text.Json;
using Microsoft.UI.Xaml.Controls;
using Pmvni.Composicao.Web;
using Pmvni.Revisao;

namespace Pmvni.App;

public sealed partial class MainWindow
{
    readonly string ponteProcessos = Path.Combine(RaizCorreio, "Perfil", "ponte-processos");
    readonly DateTime inicioPonte = DateTime.UtcNow;
    bool lendoPedidos, lendoHistorico;
    DateTime proximaLista;
    string? raizLista;
    IReadOnlyList<Processo> listaCorreio = [];

    Task LerPedidosProcessoAsync() => Task.WhenAll(LerFilaCorreioAsync(historico: false), LerFilaCorreioAsync(historico: true));

    async Task LerFilaCorreioAsync(bool historico)
    {
        if (fechada || (historico ? lendoHistorico : lendoPedidos || moduloAtual != Modulo.Correio || CorreioEncoberto)) return;
        if (historico) lendoHistorico = true; else lendoPedidos = true;
        try
        {
            if (!Directory.Exists(ponteProcessos)) return;
            foreach (var pasta in Directory.GetDirectories(ponteProcessos))
            {
                if (fechada || !historico && (moduloAtual != Modulo.Correio || CorreioEncoberto)) break;
                if (!Guid.TryParseExact(Path.GetFileName(pasta), "D", out _) || new DirectoryInfo(pasta).LinkTarget != null) continue;
                var pedido = Path.Combine(pasta, "request.json");
                var resposta = Path.Combine(pasta, "reply.json");
                if (!File.Exists(pedido) || File.Exists(resposta) || File.GetLastWriteTimeUtc(pedido) < inicioPonte) continue;
                if (historico != File.Exists(Path.Combine(pasta, "history"))) continue;
                var emAndamento = Path.Combine(pasta, "processing.json");
                // Um processing.json que sobrou (Editor fechado no meio do atendimento) não trava a ponte para sempre.
                File.Move(pedido, emAndamento, true);
                int count = 0;
                string? error = null;
                try
                {
                    using var doc = JsonDocument.Parse(await File.ReadAllBytesAsync(emAndamento));
                    count = await AtenderPedidoProcessoAsync(doc.RootElement, pasta, historico);
                }
                catch (Exception ex) { error = ex.Message; }
                var temp = resposta + ".tmp";
                await File.WriteAllTextAsync(temp, JsonSerializer.Serialize(new { count, error }));
                File.Move(temp, resposta, true);
            }
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        finally { if (historico) lendoHistorico = false; else lendoPedidos = false; }
    }

    async Task<int> AtenderPedidoProcessoAsync(JsonElement pedido, string pasta, bool historico)
    {
        var acao = pedido.GetProperty("action").GetString();
        if (historico && acao == "merge-mail-history")
            return await Task.Run(() => HistoricoDoCorreio.Mesclar(pasta, pedido.GetProperty("folders"),
                () => File.Exists(Path.Combine(pasta, "cancel")) || !Directory.Exists(pasta)));
        if (historico || acao is not ("lookup" or "open" or "save")) throw new IOException("Pedido desconhecido.");
        var raizEscolhida = ajustes.PastaProcessosEfetiva;
        if (raizLista != raizEscolhida || DateTime.UtcNow >= proximaLista || acao != "lookup")
        {
            var lista = await PastasDeProcessoAsync();
            if (fechada) return 0;
            if (raizEscolhida != ajustes.PastaProcessosEfetiva)
                throw new IOException("A pasta de processos mudou durante a pesquisa. Faça uma nova seleção.");
            raizLista = raizEscolhida;
            listaCorreio = lista;
            proximaLista = DateTime.UtcNow.AddSeconds(30);
        }
        var chave = AnexosDoCorreio.DoAssunto(pedido.GetProperty("subject").GetString());
        var candidatos = chave is { } n ? AnexosDoCorreio.Localizar(listaCorreio, n.Numero, n.Ano) : listaCorreio;
        if (acao == "lookup") return candidatos.Count;
        if (candidatos.Count == 0 && acao == "open") throw new IOException("Pasta não encontrada. Confira a pasta de processos configurada no Editor.");
        if (moduloAtual != Modulo.Correio || fechada) return 0;
        SuspenderCorreio();
        try
        {
            var processo = candidatos.Count == 1 && chave != null ? candidatos[0] : await EscolherProcessoCorreioAsync(candidatos, acao == "save");
            if (processo == null) return 0;
            if (acao == "open") { await IrAoProcessoPelaPesquisaAsync(processo); return 1; }
            var nomes = pedido.GetProperty("names").EnumerateArray().Select(x => x.GetString() ?? "anexo").ToList();
            if (nomes.Count == 0) throw new IOException("Nenhum anexo disponível.");
            return await SalvarNoProcessoAsync(processo, pasta, nomes, raizEscolhida);
        }
        finally { RetomarCorreio(); }
    }

    async Task<Processo?> EscolherProcessoCorreioAsync(IReadOnlyList<Processo> candidatos, bool permiteCriar)
    {
        var busca = new TextBox { Header = "Buscar processo", PlaceholderText = "Número ou nome" };
        var lista = new ListView { MaxHeight = 280, DisplayMemberPath = nameof(Processo.NomePasta), ItemsSource = candidatos };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(lista, "Processos encontrados");
        var painel = new StackPanel { Spacing = 8 };
        if (candidatos.Count == 0)
            painel.Children.Add(new TextBlock { Text = "Nenhuma pasta de processo foi encontrada para este e-mail.", TextWrapping = TextWrapping.Wrap });
        else
        {
            painel.Children.Add(busca);
            painel.Children.Add(lista);
        }
        var d = new ContentDialog { XamlRoot = Raiz.XamlRoot, RequestedTheme = Raiz.ActualTheme, Title = "Escolher processo", Content = painel,
            PrimaryButtonText = candidatos.Count > 0 ? "Escolher" : "", SecondaryButtonText = permiteCriar ? "Criar processo…" : "",
            CloseButtonText = "Cancelar", IsPrimaryButtonEnabled = false };
        busca.TextChanged += (_, _) => lista.ItemsSource = candidatos.Where(p => p.NomePasta.Contains(busca.Text.Trim(), StringComparison.CurrentCultureIgnoreCase) ||
            p.Protocolo?.Contains(busca.Text.Trim(), StringComparison.OrdinalIgnoreCase) == true).ToList();
        lista.SelectionChanged += (_, _) => d.IsPrimaryButtonEnabled = lista.SelectedItem is Processo;
        var escolha = await filaDialogos.MostrarAsync(d, Glifos.Pasta);
        if (escolha == ContentDialogResult.Secondary && permiteCriar)
        {
            var criado = await CriarPastaProcessoAsync();
            if (criado != null) proximaLista = DateTime.MinValue;
            return criado;
        }
        return escolha == ContentDialogResult.Primary ? lista.SelectedItem as Processo : null;
    }

    static ContentDialog DialogoAnexosSalvos(int quantidade, string destino, IEnumerable<string> falhas) => new()
    {
        Title = quantidade == 1 ? "1 arquivo salvo" : $"{quantidade} arquivos salvos",
        Content = string.Join(Environment.NewLine, new[] { destino }.Concat(falhas)),
        PrimaryButtonText = "Abrir pasta", SecondaryButtonText = "Desfazer", CloseButtonText = "Fechar"
    };

    async Task<string?> EscolherSubpastaDoCorreioAsync(Processo processo, IReadOnlyList<string> subpastas)
    {
        var opcoes = new ComboBox { Header = "Subpasta", ItemsSource = subpastas, HorizontalAlignment = HorizontalAlignment.Stretch,
            SelectedIndex = AnexosDoCorreio.Preferida(subpastas, ajustes.CorreioUltimaSubpasta) };
        var criar = new CheckBox { Content = "Criar nova subpasta", IsChecked = subpastas.Count == 0 };
        var nova = new TextBox { Header = "Nova subpasta no processo", PlaceholderText = @"Ex.: DOCUMENTOS\REVISÃO 02" };
        var motivo = new TextBlock { Style = (Style)Application.Current.Resources["PmvniTextoErroStyle"], TextAlignment = TextAlignment.Left };
        var painel = new StackPanel { Spacing = 8 };
        painel.Children.Add(opcoes);
        painel.Children.Add(criar);
        painel.Children.Add(nova);
        painel.Children.Add(motivo);
        var d = new ContentDialog { XamlRoot = Raiz.XamlRoot, RequestedTheme = Raiz.ActualTheme, Title = processo.NomePasta, Content = painel,
            PrimaryButtonText = "Salvar", CloseButtonText = "Cancelar" };
        string? Escolhida() => criar.IsChecked == true ? nova.Text.Trim() : opcoes.SelectedItem as string;
        void Validar()
        {
            var criando = criar.IsChecked == true;
            opcoes.Visibility = criando ? Visibility.Collapsed : Visibility.Visible;
            nova.Visibility = criando ? Visibility.Visible : Visibility.Collapsed;
            var erro = AnexosDoCorreio.MotivoSubpastaInvalida(Escolhida());
            motivo.Text = criando && nova.Text.Length > 0 ? erro ?? "" : "";
            motivo.Visibility = motivo.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            d.IsPrimaryButtonEnabled = erro == null;
        }
        criar.Checked += (_, _) => { Validar(); nova.Focus(FocusState.Programmatic); };
        criar.Unchecked += (_, _) => Validar();
        nova.TextChanged += (_, _) => Validar();
        opcoes.SelectionChanged += (_, _) => Validar();
        Validar();
        return await filaDialogos.MostrarAsync(d, Glifos.Anexar) == ContentDialogResult.Primary ? Escolhida() : null;
    }

    async Task<int> SalvarNoProcessoAsync(Processo processo, string origem, List<string> nomes, string raizEscolhida)
    {
        var subpastas = await Task.Run(() => AnexosDoCorreio.Subpastas(processo.Pasta));
        if (await EscolherSubpastaDoCorreioAsync(processo, subpastas) is not { } sub) return 0;
        var destino = AnexosDoCorreio.CaminhoDaSubpasta(processo.Pasta, sub);
        await File.WriteAllTextAsync(Path.Combine(origem, "download"), "");
        var pronto = Path.Combine(origem, "ready.json");
        var limite = DateTime.UtcNow.AddMinutes(30);
        while (!File.Exists(pronto))
        {
            if (fechada || !Directory.Exists(origem) || processoCorreio is not { HasExited: false } || DateTime.UtcNow > limite)
                throw new IOException("O download do anexo foi interrompido.");
            await Task.Delay(350);
        }
        using var estado = JsonDocument.Parse(await File.ReadAllBytesAsync(pronto));
        if (estado.RootElement.GetProperty("error").GetString() is string falha) throw new IOException(falha);
        if (fechada) return 0;
        var raizAtual = ajustes.PastaProcessosEfetiva;
        var copia = await Task.Run(() =>
        {
            AnexosDoCorreio.ValidarDestino(raizEscolhida, raizAtual, processo.Pasta, destino);
            return AnexosDoCorreio.Copiar(destino, nomes.Select((nome, i) => (Path.Combine(origem, i.ToString()), nome)));
        });
        if (copia.Salvos.Count == 0) throw new IOException(string.Join(Environment.NewLine, copia.Falhas));
        if (fechada) return copia.Salvos.Count;
        ajustes.CorreioUltimaSubpasta = sub;
        SalvarAjustes();
        var aviso = DialogoAnexosSalvos(copia.Salvos.Count, Path.Combine(processo.NomePasta, sub), copia.Falhas);
        var resultado = await filaDialogos.MostrarAsync(aviso, Glifos.Concluido);
        if (resultado == ContentDialogResult.Primary)
        {
            try
            {
                using var _ = TravaDeProgramas.Iniciar(new ProcessStartInfo(destino) { UseShellExecute = true });
            }
            catch (Exception erro) { RegistroErros.Gravar("correio.abrir-pasta", erro); }
        }
        if (resultado == ContentDialogResult.Secondary)
        {
            var (_, mantidos) = await Task.Run(() => AnexosDoCorreio.Desfazer(copia.Salvos));
            if (mantidos.Count > 0) throw new IOException("Arquivos mantidos: " + string.Join(", ", mantidos));
            return 0;
        }
        return copia.Salvos.Count;
    }
}
