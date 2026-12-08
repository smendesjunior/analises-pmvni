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
    bool lendoPedidos;
    DateTime proximaLista;
    string? raizLista;
    IReadOnlyList<Processo> listaCorreio = [];

    async Task LerPedidosProcessoAsync()
    {
        if (lendoPedidos || CorreioEncoberto) return;
        lendoPedidos = true;
        try
        {
            if (!Directory.Exists(ponteProcessos)) return;
            foreach (var pasta in Directory.GetDirectories(ponteProcessos))
            {
                if (fechada || moduloAtual != Modulo.Correio) break;
                if (!Guid.TryParseExact(Path.GetFileName(pasta), "D", out _) || new DirectoryInfo(pasta).LinkTarget != null) continue;
                var pedido = Path.Combine(pasta, "request.json");
                var resposta = Path.Combine(pasta, "reply.json");
                if (!File.Exists(pedido) || File.Exists(resposta) || File.GetLastWriteTimeUtc(pedido) < inicioPonte) continue;
                var emAndamento = Path.Combine(pasta, "processing.json");
                // Um processing.json que sobrou (Editor fechado no meio do atendimento) não trava a ponte para sempre.
                File.Move(pedido, emAndamento, true);
                int count = 0;
                string? error = null;
                try
                {
                    using var doc = JsonDocument.Parse(await File.ReadAllBytesAsync(emAndamento));
                    count = await AtenderPedidoProcessoAsync(doc.RootElement, pasta);
                }
                catch (Exception ex) { error = ex.Message; }
                var temp = resposta + ".tmp";
                await File.WriteAllTextAsync(temp, JsonSerializer.Serialize(new { count, error }));
                File.Move(temp, resposta, true);
            }
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        finally { lendoPedidos = false; }
    }

    async Task<int> AtenderPedidoProcessoAsync(JsonElement pedido, string pasta)
    {
        var acao = pedido.GetProperty("action").GetString();
        if (acao is not ("lookup" or "open" or "save")) throw new IOException("Pedido desconhecido.");
        if (raizLista != ajustes.PastaProcessos || DateTime.UtcNow >= proximaLista || acao != "lookup")
        {
            raizLista = ajustes.PastaProcessos;
            listaCorreio = await PastasDeProcessoAsync();
            proximaLista = DateTime.UtcNow.AddSeconds(30);
        }
        var chave = AnexosDoCorreio.DoAssunto(pedido.GetProperty("subject").GetString());
        var candidatos = chave is { } n ? AnexosDoCorreio.Localizar(listaCorreio, n.Numero, n.Ano) : listaCorreio;
        if (acao == "lookup") return candidatos.Count;
        if (candidatos.Count == 0) throw new IOException("Pasta não encontrada. Confira a pasta de processos configurada no Editor.");
        if (moduloAtual != Modulo.Correio || fechada) return 0;
        SuspenderCorreio();
        try
        {
            var processo = candidatos.Count == 1 && chave != null ? candidatos[0] : await EscolherProcessoCorreioAsync(candidatos);
            if (processo == null) return 0;
            if (acao == "open") { await IrAoProcessoPelaPesquisaAsync(processo); return 1; }
            var nomes = pedido.GetProperty("names").EnumerateArray().Select(x => x.GetString() ?? "anexo").ToList();
            if (nomes.Count == 0) throw new IOException("Nenhum anexo disponível.");
            return await SalvarNoProcessoAsync(processo, pasta, nomes);
        }
        finally { RetomarCorreio(); }
    }

    async Task<Processo?> EscolherProcessoCorreioAsync(IReadOnlyList<Processo> candidatos)
    {
        var busca = new TextBox { PlaceholderText = "Buscar por número, nome ou pasta" };
        var lista = new ListView { Height = 280, DisplayMemberPath = nameof(Processo.Pasta), ItemsSource = candidatos };
        var painel = new StackPanel { Spacing = 8 };
        painel.Children.Add(busca);
        painel.Children.Add(lista);
        var d = new ContentDialog { XamlRoot = Raiz.XamlRoot, Title = "Escolher processo", Content = painel,
            PrimaryButtonText = "Escolher", CloseButtonText = "Cancelar", IsPrimaryButtonEnabled = false };
        busca.TextChanged += (_, _) => lista.ItemsSource = candidatos.Where(p => p.Pasta.Contains(busca.Text.Trim(), StringComparison.CurrentCultureIgnoreCase) ||
            p.Protocolo?.Contains(busca.Text.Trim(), StringComparison.OrdinalIgnoreCase) == true).ToList();
        lista.SelectionChanged += (_, _) => d.IsPrimaryButtonEnabled = lista.SelectedItem is Processo;
        return await d.ShowAsync() == ContentDialogResult.Primary ? lista.SelectedItem as Processo : null;
    }

    async Task<int> SalvarNoProcessoAsync(Processo processo, string origem, List<string> nomes)
    {
        var subpastas = await Task.Run(() => AnexosDoCorreio.Subpastas(processo.Pasta));
        var opcoes = new ComboBox { Header = "Subpasta", ItemsSource = subpastas,
            SelectedIndex = AnexosDoCorreio.Preferida(subpastas, ajustes.CorreioUltimaSubpasta) };
        var nova = new TextBox { Header = "Ou criar uma subpasta", PlaceholderText = "Nome da nova subpasta" };
        var painel = new StackPanel { Spacing = 8 };
        painel.Children.Add(opcoes);
        painel.Children.Add(nova);
        var d = new ContentDialog { XamlRoot = Raiz.XamlRoot, Title = processo.NomePasta, Content = painel,
            PrimaryButtonText = "Salvar", CloseButtonText = "Cancelar" };
        string? Escolhida() => nova.Text.Length > 0 ? nova.Text : opcoes.SelectedItem as string;
        void Validar() => d.IsPrimaryButtonEnabled = AnexosDoCorreio.MotivoSubpastaInvalida(Escolhida()) == null;
        nova.TextChanged += (_, _) => Validar();
        opcoes.SelectionChanged += (_, _) => Validar();
        Validar();
        if (await d.ShowAsync() != ContentDialogResult.Primary) return 0;
        var sub = Escolhida()!;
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
        var copia = await Task.Run(() =>
        {
            if (!Directory.Exists(processo.Pasta)) throw new IOException("A pasta do processo está indisponível.");
            for (var dir = new DirectoryInfo(destino); dir != null && AnexosDoCorreio.Dentro(ajustes.PastaProcessos!, dir.FullName); dir = dir.Parent)
                if (dir.LinkTarget != null) throw new IOException("A subpasta contém um atalho.");
            return AnexosDoCorreio.Copiar(destino, nomes.Select((nome, i) => (Path.Combine(origem, i.ToString()), nome)));
        });
        if (copia.Salvos.Count == 0) throw new IOException(string.Join(Environment.NewLine, copia.Falhas));
        ajustes.CorreioUltimaSubpasta = sub;
        ajustes.Salvar(PastaDados.Itinerante);
        var aviso = new ContentDialog { XamlRoot = Raiz.XamlRoot, Title = $"{copia.Salvos.Count} arquivo(s) salvo(s)",
            Content = string.Join(Environment.NewLine, new[] { destino }.Concat(copia.Falhas)),
            PrimaryButtonText = "Abrir pasta", SecondaryButtonText = "Desfazer", CloseButtonText = "Fechar" };
        var resultado = await aviso.ShowAsync();
        if (resultado == ContentDialogResult.Primary) Process.Start(new ProcessStartInfo(destino) { UseShellExecute = true });
        if (resultado == ContentDialogResult.Secondary)
        {
            var (_, mantidos) = await Task.Run(() => AnexosDoCorreio.Desfazer(copia.Salvos));
            if (mantidos.Count > 0) throw new IOException("Arquivos mantidos: " + string.Join(", ", mantidos));
            return 0;
        }
        return copia.Salvos.Count;
    }
}
