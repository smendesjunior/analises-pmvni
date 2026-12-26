using Microsoft.UI.Xaml;
using System.Diagnostics;
using Pmvni.Correio;
using Microsoft.UI.Xaml.Controls;
using Pmvni.Composicao.Web;
using Pmvni.Revisao;

namespace Pmvni.App;

public sealed partial class MainWindow
{
    Task AcaoProcessoDoCorreioAsync(string assunto, IReadOnlyList<ArquivoRecebido>? arquivos, CancellationToken ct) =>
        TratarProcessoDoCorreioAsync(assunto, arquivos, ct, null);

    // A janela de escrita permanece aberta inclusive quando o usuário já saiu de E-mail.
    async Task<bool> TratarProcessoDoCorreioAsync(string assunto, IReadOnlyList<ArquivoRecebido>? arquivos,
        CancellationToken ct, Modulo? moduloDaEscrita)
    {
        var raiz = ajustes.PastaProcessosEfetiva;
        var destino = new DestinoProcessoCorreio(
            () => (ajustes.PastaProcessosEfetiva, fechada ? null : moduloAtual),
            PastasDeProcessoAsync,
            (opcoes, criar) =>
            {
                if (moduloDaEscrita != null) Activate();
                return EscolherProcessoCorreioAsync(opcoes, criar);
            });
        var processo = await destino.ResolverAsync(assunto, arquivos != null, moduloDaEscrita, ct);
        ct.ThrowIfCancellationRequested();
        if (processo == null || fechada || moduloAtual != (moduloDaEscrita ?? Modulo.Correio)) return false;
        if (raiz != ajustes.PastaProcessosEfetiva) throw new IOException("A pasta de processos mudou. Selecione novamente.");
        if (arquivos == null)
        {
            if (moduloDaEscrita != null && !janelaAtiva) Activate();
            // A pasta pode ter sido criada ou renomeada desde a última visita a Processos.
            if (processosLidos && !linhasProcessos.Any(l =>
                string.Equals(l.Processo.Pasta, processo.Pasta, StringComparison.OrdinalIgnoreCase)))
                processosLidos = false;
            await IrAoProcessoPelaPesquisaAsync(processo);
            return moduloAtual == Modulo.Processos;
        }
        await SalvarNoProcessoAsync(processo, arquivos, raiz, ct);
        return true;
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
        if (processo is { Numero: int numero, Ano: int ano })
        {
            var selo = CoresEmail.Protocolo(numero, ano);
            selo.HorizontalAlignment = HorizontalAlignment.Left;
            painel.Children.Add(selo);
        }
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

    async Task<int> SalvarNoProcessoAsync(Processo processo, IReadOnlyList<ArquivoRecebido> arquivos, string raizEscolhida, CancellationToken ct)
    {
        var subpastas = await Task.Run(() => AnexosDoCorreio.Subpastas(processo.Pasta));
        if (await EscolherSubpastaDoCorreioAsync(processo, subpastas) is not { } sub) return 0;
        var destino = AnexosDoCorreio.CaminhoDaSubpasta(processo.Pasta, sub);
        var copia = await AnexosMunicipais.SalvarAsync(raizEscolhida, () => ajustes.PastaProcessosEfetiva,
            processo.Pasta, destino, arquivos, ct);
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
                // Enquanto a confirmação esteve aberta a rede, a raiz ou o destino podem ter mudado.
                var raiz = ajustes.PastaProcessosEfetiva;
                await Task.Run(() =>
                {
                    AnexosDoCorreio.ValidarDestino(raizEscolhida, raiz, processo.Pasta, destino);
                    if (!Directory.Exists(destino)) throw new DirectoryNotFoundException();
                }, ct);
                if (fechada || ct.IsCancellationRequested) return copia.Salvos.Count;
                if (raiz != ajustes.PastaProcessosEfetiva) throw new IOException();
                using var _ = TravaDeProgramas.Iniciar(new ProcessStartInfo(destino) { UseShellExecute = true });
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
            catch (Exception)
            {
                if (!fechada) MostrarMensagem(InfoBarSeverity.Warning, "Anexos salvos",
                    "Não foi possível abrir a pasta. Confira a raiz do processo e a conexão antes de tentar novamente.");
            }
        }
        if (resultado == ContentDialogResult.Secondary)
        {
            var (_, mantidos) = await Task.Run(() =>
            {
                AnexosDoCorreio.ValidarDestino(raizEscolhida, ajustes.PastaProcessosEfetiva, processo.Pasta, destino);
                return AnexosDoCorreio.Desfazer(copia.Salvos);
            });
            if (mantidos.Count > 0) throw new IOException("Arquivos mantidos: " + string.Join(", ", mantidos));
            return 0;
        }
        return copia.Salvos.Count;
    }
}
