using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Pmvni.Correio.Migracao;

namespace Pmvni.App.Correio.Instantaneas;

public sealed partial class PainelInstantaneas
{
    void ConsultarHistorico(object sender, RoutedEventArgs e) => Executar(async () =>
    {
        var leitor = new MigradorCorreio(System.IO.Path.GetDirectoryName(central.Cofre.DiretorioPrivado)!);
        var busca = new AutoSuggestBox { Header = "Buscar na cópia preservada",
            QueryIcon = new FontIcon { Glyph = Glifos.Pesquisar, FontSize = Tipografia.Glifo16 } };
        var mensagens = new ListView { MaxHeight = 320, SelectionMode = ListViewSelectionMode.None,
            ItemTemplate = Mensagens.ItemTemplate, ItemContainerStyle = Mensagens.ItemContainerStyle };
        AutomationProperties.SetName(mensagens, "Mensagens anteriores");
        var estado = Aviso();
        var dialogo = Dialogo("Histórico de conversas", "", new StackPanel
        {
            Spacing = 8, Children = { busca, estado, mensagens }
        });
        dialogo.CloseButtonText = "Fechar";
        using var consulta = CancellationTokenSource.CreateLinkedTokenSource(Vida);
        async Task ConsultarAsync()
        {
            busca.IsEnabled = false;
            estado.Text = "Lendo as conversas anteriores…";
            try
            {
                string termo = busca.Text.Trim();
                var dados = await Task.Run(() => leitor.ConversasAnterioresAsync(central, termo, consulta.Token), consulta.Token);
                estado.Text = dados.Length == 0 ? "Nenhuma mensagem encontrada nos registros compatíveis." :
                    $"{dados.Length} resultado(s). A consulta exibe até 200 mensagens de todas as contas anteriores.";
                mensagens.ItemsSource = dados.Select(d => new LinhaInstantanea($"{d.Conversa} · {d.Autor}",
                    d.Quando.ToLocalTime().ToString("g"), d.Texto)).ToArray();
            }
            catch (OperationCanceledException) when (consulta.IsCancellationRequested) { }
            finally { busca.IsEnabled = true; }
        }
        busca.QuerySubmitted += (_, _) => Executar(ConsultarAsync);
        dialogo.Opened += (_, _) => Executar(ConsultarAsync);
        try { await MostrarAsync(dialogo); }
        finally { consulta.Cancel(); }
    });
}
