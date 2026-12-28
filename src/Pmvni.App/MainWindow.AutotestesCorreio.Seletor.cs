using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Pmvni.Composicao.Web;
using Pmvni.Correio;

namespace Pmvni.App;

public sealed partial class MainWindow
{
    // Escopo local do seletor. A gravação no servidor é exercitada por correio-interacoes.
    async Task ConferirSeletorEmailAsync()
    {
        var lab = LaboratorioEmail.CarregarSeAutoteste() ?? throw new InvalidOperationException("Laboratório ausente.");
        var ct = vidaCorreio.Token;
        var pasta = Directory.CreateDirectory(Path.Combine(Environment.GetEnvironmentVariable(PastaDados.VariavelAmbiente)!, "seletor")).FullName;
        var primeira = new Resumo(new("ana", "INBOX", 1, 10), "Exemplo", "Equipe", DateTimeOffset.Now) { Etiquetas = ["b"] };
        var segunda = primeira with { Chave = primeira.Chave with { Uid = 11 }, Etiquetas = ["a", "b"] };
        var terceira = primeira with { Chave = primeira.Chave with { Uid = 12 } };
        var catalogo = new List<Etiqueta>
        {
            new("ana", "a", "Equipe A", "#1E7A46", TipoEtiqueta.Responsavel),
            new("ana", "b", "Equipe B", "#226CE0", TipoEtiqueta.Responsavel),
            new("ana", "analise", "Em análise", "#7B4FD2", TipoEtiqueta.Categoria),
            new("ana", "fiscal1", "Fiscalização", "#7B4FD2", TipoEtiqueta.Categoria),
            new("ana", "fiscal2", "Fiscalização", "#7B4FD2", TipoEtiqueta.Categoria),
            new("bia", "c", "Outra conta", "#226CE0", TipoEtiqueta.Responsavel)
        };
        catalogo.AddRange(Enumerable.Range(0, 1500).Select(i =>
            new Etiqueta("ana", $"cat{i}", $"Categoria {i}", "#1E7A46", TipoEtiqueta.Categoria, i + 10)));
        var seletor = new SeletorEtiquetasEmail(catalogo, [primeira, segunda, terceira], []);
        var dialogo = new ContentDialog
        {
            XamlRoot = Raiz.XamlRoot, Title = "Etiquetas",
            Content = new StackPanel { Spacing = 10, Children = {
                new TextBlock { Text = lab.Contas[0] + " · 3 mensagens selecionadas", TextWrapping = TextWrapping.Wrap }, seletor } },
            PrimaryButtonText = "Aplicar a 3", SecondaryButtonText = "Gerenciar", CloseButtonText = "Cancelar"
        };
        static void Exigir(bool ok, string mensagem)
        {
            if (!ok) throw new InvalidOperationException(mensagem);
        }
        static void Alternar(CheckBox caixa) => ((IToggleProvider)new CheckBoxAutomationPeer(caixa)).Toggle();
        async Task Aguardar(Func<bool> pronto, string mensagem)
        {
            for (int i = 0; i < 80; i++)
            {
                await Task.Delay(40, ct);
                dialogo.UpdateLayout();
                if (pronto()) return;
            }
            throw new InvalidOperationException(mensagem);
        }
        var tarefa = filaDialogos.MostrarAsync(dialogo, Glifos.Etiqueta);
        try
        {
            Exigir(await EsperarDialogoAsync() == dialogo, "Falha ao abrir o seletor de etiquetas.");
            var lista = NosDe(seletor).OfType<ListView>().Single();
            var busca = NosDe(seletor).OfType<TextBox>().Single();
            CheckBox[] Caixas() => NosDe(lista).OfType<CheckBox>().ToArray();
            CheckBox? Caixa(string nome) => Caixas().FirstOrDefault(c => Rotulo(c).Contains(nome));
            async Task Mover(FocusNavigationDirection sentido, UIElement alvo)
            {
                FocusManager.TryMoveFocus(sentido, new FindNextElementOptions { SearchRoot = busca.XamlRoot.Content });
                await Aguardar(() => ReferenceEquals(FocusManager.GetFocusedElement(busca.XamlRoot), alvo),
                    $"O foco não chegou a {AutomationProperties.GetAutomationId(alvo)} com {sentido}.");
            }
            await Aguardar(() => Caixa("fiscal2") != null, "A lista não distinguiu etiquetas homônimas pela chave.");
            var a = Caixa("Equipe A")!;
            var b = Caixa("Equipe B")!;
            var analise = Caixa("Em análise")!;
            Exigir(NosDe(a).OfType<TextBlock>().Any(t => t.Text == "EQUIPE A") &&
                NosDe(analise).OfType<TextBlock>().Any(t => t.Text == "EM ANÁLISE"),
                "O seletor deve mostrar nomes de responsáveis e categorias em caixa alta, com os acentos.");
            string id = AutomationProperties.GetAutomationId(analise);
            int quantidade = Caixas().Length;
            Exigir(lista.Items.Count == 1505 && quantidade < 100 && Caixa("Outra conta") == null, "Verifique a conta e a virtualização.");
            Exigir(id.Length > 0 && Caixas().Select(AutomationProperties.GetAutomationId).Distinct().Count() == quantidade,
                "Identificadores das caixas de seleção ausentes ou repetidos.");
            Exigir(a.IsChecked == null && a.IsThreeState && b.IsChecked == true && !b.IsThreeState && !analise.IsThreeState,
                "O traço deve ser reservado à etiqueta aplicada a parte do lote.");
            Exigir(!NosDe(b).OfType<FontIcon>().Any(f => f.Glyph == Glifos.Marca), "Visto duplicado na etiqueta.");
            busca.Focus(FocusState.Keyboard);
            await Mover(FocusNavigationDirection.Next, a);
            await Mover(FocusNavigationDirection.Down, b);
            await Mover(FocusNavigationDirection.Down, analise);
            Alternar(analise);
            await Mover(FocusNavigationDirection.Up, b);
            Alternar(b);
            await Mover(FocusNavigationDirection.Up, a);
            Alternar(a);
            Alternar(a);
            Alternar(a);
            await Mover(FocusNavigationDirection.Up, busca);
            bool Proposta() => seletor.Remover.SequenceEqual(["b"]) && seletor.Adicionar.SequenceEqual(["analise"]);
            Exigir(a.IsChecked == null && b.IsChecked == false && Proposta(), "A proposta do lote diverge das caixas.");
            await Task.Delay(320, ct);
            await CapturaXaml.CapturarXamlAsync(dialogo, Path.Combine(pasta, "lote.png"));
            // O WinUI pode conservar a última linha focada fora da janela.
            // Conte os contêineres que efetivamente entraram na fila de reciclagem.
            int reciclados = 0;
            lista.ContainerContentChanging += (_, e) => { if (e.InRecycleQueue) reciclados++; };
            lista.ScrollIntoView(lista.Items[^1]);
            await Aguardar(() => Caixa("1499") != null, "Não foi possível chegar ao fim do catálogo.");
            Exigir(Caixas().Length < 100, "A rolagem materializou o catálogo inteiro.");
            lista.ScrollIntoView(lista.Items[0]);
            await Aguardar(() => reciclados > 0 && Caixa("Equipe B")?.IsChecked == false && Caixa("Em análise")?.IsChecked == true,
                "As caixas recicladas perderam a proposta do lote.");
            var ponto = busca.TransformToVisual(dialogo).TransformPoint(new());
            busca.Text = "ANALISE";
            await Aguardar(() => lista.Items.Count == 1 && Caixa("Em análise")?.IsChecked == true, "Pesquisa sem acentos perdeu a seleção.");
            Exigir(AutomationProperties.GetAutomationId(Caixa("Em análise")!) == id, "O filtro trocou o identificador.");
            var pedidos = new List<Etiqueta?>();
            seletor.Editar += pedidos.Add;
            void Acionar(string codigo)
            {
                var botao = NosDe(seletor).OfType<Button>().Single(b => AutomationProperties.GetAutomationId(b) == codigo);
                ((IInvokeProvider)new ButtonAutomationPeer(botao)).Invoke();
            }
            Acionar(id.Replace("EmailEtiquetaOpcao", "EmailCorEtiqueta"));
            await Aguardar(() => pedidos.Count == 1 && pedidos[0]?.Chave == "analise", "Alterar cor perdeu a chave filtrada.");
            Acionar("EmailNovaEtiqueta");
            await Aguardar(() => pedidos.Count == 2 && pedidos[1] == null, "O seletor não ofereceu nova etiqueta.");
            var retomado = new SeletorEtiquetasEmail(catalogo, [primeira, segunda, terceira], [], seletor.EstadoAtual);
            Exigir(Proposta() && retomado.Adicionar.SequenceEqual(seletor.Adicionar) &&
                retomado.Remover.SequenceEqual(seletor.Remover) && retomado.EstadoAtual.Busca == "ANALISE",
                "A edição local perdeu o filtro ou as alterações pendentes.");
            busca.Text = "nenhum resultado";
            await Aguardar(() => lista.Visibility == Visibility.Collapsed, "O estado vazio não apareceu.");
            Exigir(Math.Abs(busca.TransformToVisual(dialogo).TransformPoint(new()).Y - ponto.Y) <= 1, "A pesquisa deslocou o campo.");
            busca.Text = "";
            await Aguardar(() => lista.Items.Count == 1505 && Caixa("Equipe B")?.IsChecked == false && Caixa("Em análise")?.IsChecked == true,
                "A lista não restaurou os estados após a pesquisa.");
            Exigir(Proposta() && primeira.Etiquetas.SequenceEqual(["b"]) && segunda.Etiquetas.SequenceEqual(["a", "b"]),
                "A proposta mudou em rolagem ou alterou as mensagens de origem.");
            await File.WriteAllTextAsync(Path.Combine(pasta, "ensaio.txt"),
                $"1.505 opções, {quantidade} caixas iniciais, {reciclados} reciclagens. Navegação, estados mistos, pesquisa, homônimos, criação e alteração de cor conferidos.", ct);
        }
        finally
        {
            if (dialogo.IsLoaded) dialogo.Hide();
            await tarefa.WaitAsync(TimeSpan.FromSeconds(5), ct);
        }
    }
}
