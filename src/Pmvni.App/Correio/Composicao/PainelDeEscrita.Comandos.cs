using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Pmvni.Correio.Composicao;

namespace Pmvni.App.Correio.Composicao;

public sealed partial class PainelDeEscrita
{
    void MontarComandos()
    {
        void Acao(CommandBar barra, string titulo, string glifo, Func<Task> executar, bool menu = false)
        {
            var botao = new AppBarButton { Label = titulo, Icon = Icone(glifo) };
            Movimento.SetPressao(botao, true);
            ToolTipService.SetToolTip(botao, titulo);
            AutomationProperties.SetName(botao, titulo);
            botao.Click += async (_, _) => await ExecutarAsync(executar);
            if (menu) barra.SecondaryCommands.Add(botao);
            else barra.PrimaryCommands.Add(botao);
        }
        void Comando(string titulo, string glifo, Func<Task> executar, bool menu = false) =>
            Acao(Comandos, titulo, glifo, executar, menu);

        botaoFormato.Label = "Formatação";
        Movimento.SetPressao(botaoFormato, true);
        botaoFormato.Icon = Icone(Glifos.Texto);
        ToolTipService.SetToolTip(botaoFormato, "Mostrar ou ocultar formatação");
        AutomationProperties.SetName(botaoFormato, "Mostrar ou ocultar formatação");
        botaoFormato.Click += async (_, _) =>
        {
            formatacaoVisivel = botaoFormato.IsChecked == true;
            if (emLinha && alturaEmLinha < 194)
            {
                await ExecutarAsync(() => dono.ExpandirAsync(sessao));
                return;
            }
            if (emLinha && alturaEmLinha < 280) Campos.Visibility = Visibility.Collapsed;
            Dimensionar();
            Corpo.Focus(FocusState.Programmatic);
        };
        Comandos.PrimaryCommands.Add(botaoFormato);
        Comando("Anexar", Glifos.Anexar, () => EscolherArquivosAsync(false));
        Comando("Assinatura", Glifos.Editar, EscolherCartaoAsync);
        Comando("Respostas prontas", Glifos.Comentario, RespostasAsync);
        Comando("Salvar", Glifos.Salvar, SalvarAsync);
        Comando("Inserir imagem", Glifos.Figuras, () => EscolherArquivosAsync(true), true);
        Comando("Colar arquivos", Glifos.Copiar, ColarArquivosAsync, true);
        Comando("Histórico citado", Glifos.Comentario, ExibirCitacaoAsync, true);
        Comando("Conferir anexos", Glifos.Anexar, ConferirAnexosAsync, true);
        if (Servicos.SalvarModeloAsync != null)
            Comando("Salvar em Modelos", Glifos.SalvarComo, async () =>
            {
                if (Ocupado || sessao.Bloqueada) return;
                var ct = IniciarOperacao("Salvando o modelo no servidor…");
                try { await sessao.SalvarModeloAsync(ct); }
                finally { FinalizarOperacao(); }
                Avisar("Modelo salvo no servidor.", InfoBarSeverity.Success);
            });
        Comando("Rascunhos pendentes", Glifos.Pendente, () => dono.ExibirPendenciasAsync(Edicao.Conta.Id, vida.Token), true);
        Comando("Opções", Glifos.Engrenagem, OpcoesAsync);
        Comando("Descartar", Glifos.Excluir, DescartarAsync);
        PainelPrancha.EstilarComandos(Comandos);
    }

    Task Formatar(Action aplicar)
    {
        if (Ocupado || preenchendo || encerrado || sessao.Bloqueada || Edicao.Simples) return Task.CompletedTask;
        aplicar();
        corpoAlterado = true;
        Alterar();
        EstadoDaFormatacao();
        Corpo.Focus(FocusState.Programmatic);
        return Task.CompletedTask;
    }

    async Task TabelaAsync()
    {
        var linhas = new NumberBox { Header = "Linhas", Value = 3, Minimum = 1, Maximum = 50,
            SpinButtonPlacementMode = NumberBoxSpinButtonPlacementMode.Inline };
        var colunas = new NumberBox { Header = "Colunas", Value = 3, Minimum = 1, Maximum = 20,
            SpinButtonPlacementMode = NumberBoxSpinButtonPlacementMode.Inline };
        if (await PerguntarAsync("Inserir tabela", new StackPanel { Spacing = 10, Children = { linhas, colunas } }, "Inserir") == ContentDialogResult.Primary)
            await Formatar(() => editor.InserirTabela((int)linhas.Value, (int)colunas.Value));
    }

    async Task LinkAsync()
    {
        if (Edicao.Simples) throw new AvisoComposicao("Desative o modo de texto simples nas opções para inserir um link com título.");
        Corpo.Document.Selection.GetText(TextGetOptions.NoHidden, out string selecionado);
        var titulo = new TextBox { Header = "Texto do link", Text = selecionado, MaxLength = 4096 };
        var url = new TextBox { Header = "Endereço", PlaceholderText = "https://", MaxLength = 4096,
            Text = Corpo.Document.Selection.Link?.Trim('"') ?? "" };
        if (await PerguntarAsync("Inserir link", new StackPanel { Spacing = 10, Children = { titulo, url } }, "Inserir") == ContentDialogResult.Primary)
            await Formatar(() => editor.InserirLink(titulo.Text, url.Text));
    }

    async Task OpcoesAsync()
    {
        static CheckBox Opcao(string rotulo, bool valor) => new() { Content = Texto(rotulo), IsChecked = valor };
        var simples = Opcao("Enviar como texto simples", Edicao.Simples);
        var importante = Opcao("Marcar como importante", Edicao.Importante);
        var leitura = Opcao("Solicitar confirmação de leitura", Edicao.SolicitarLeitura);
        var entrega = Opcao("Solicitar confirmação de entrega", Edicao.SolicitarEntrega);
        var assinar = Opcao("Assinar digitalmente por " + Edicao.Protocolo, Edicao.Assinar);
        var cifrar = Opcao("Criptografar por " + Edicao.Protocolo, Edicao.Criptografar);
        cifrar.IsEnabled = !Edicao.ManterCriptografia;
        var ortografia = Opcao("Verificar ortografia ao digitar", preferencias.Ortografia);
        var anexo = Opcao("Avisar sobre anexo esquecido", preferencias.AvisarAnexo);
        var externos = Opcao("Revisar destinatários externos", preferencias.RevisarExternos);
        var atraso = new NumberBox { Header = "Tempo para desfazer antes de enviar (segundos)", Value = preferencias.Atraso,
            Minimum = 0, Maximum = 120, SpinButtonPlacementMode = NumberBoxSpinButtonPlacementMode.Inline };
        var painel = new StackPanel
        {
            Spacing = 5,
            Children =
            {
                new TextBlock { Text = "Somente esta mensagem", Style = VisualDialogos.Estilo("PmvniAjusteTitulo") },
                simples, importante, leitura, entrega, assinar, cifrar,
                Texto(Edicao.ManterCriptografia ? "A mensagem original está protegida. A resposta e os rascunhos manterão a criptografia." :
                    Edicao.UsaOpenPgp || Edicao.ExigeOpenPgp ? "Confira as chaves OpenPGP em Identidades. O assunto fica visível." :
                    "O cartão institucional é visual. O S/MIME exige certificados de e-mail válidos no Windows. O assunto fica visível."),
                new TextBlock { Text = "Preferências desta conta neste computador", Style = VisualDialogos.Estilo("PmvniAjusteGrupoTitulo") },
                ortografia, anexo, externos, atraso
            }
        };
        if (await PerguntarAsync("Opções de escrita", new ScrollViewer { Content = painel, MaxHeight = 480 }, "Aplicar") != ContentDialogResult.Primary) return;
        Capturar();
        var novas = new PreferenciasDeEscrita(anexo.IsChecked == true, externos.IsChecked == true,
            (int)Math.Clamp(double.IsFinite(atraso.Value) ? atraso.Value : 0, 0, 120), ortografia.IsChecked == true);
        await novas.SalvarAsync(Servicos.Cofre, Edicao.Conta.Id, vida.Token);
        preferencias = novas;
        Corpo.IsSpellCheckEnabled = preferencias.Ortografia;
        Edicao.Simples = simples.IsChecked == true;
        Edicao.Importante = importante.IsChecked == true;
        Edicao.SolicitarLeitura = leitura.IsChecked == true;
        Edicao.SolicitarEntrega = entrega.IsChecked == true;
        Edicao.Assinar = assinar.IsChecked == true;
        Edicao.Criptografar = cifrar.IsChecked == true;
        formatacaoVisivel = !Edicao.Simples;
        Alterar();
        AtualizarAnexos();
        AtualizarRodape();
    }

    async Task RespostasAsync()
    {
        var respostas = (await RespostaPronta.LerAsync(Servicos.Cofre, Edicao.Conta.Id, vida.Token)).ToList();
        while (!encerrado)
        {
            var busca = new TextBox { Header = "Buscar por nome ou texto" };
            var lista = new ListView { MaxHeight = 186, SelectionMode = ListViewSelectionMode.Single };
            var previa = Texto("");
            previa.MaxLines = 4;
            void Filtrar()
            {
                lista.Items.Clear();
                foreach (var item in respostas.Where(i => Enderecamento.Contem(i.Titulo, busca.Text) || Enderecamento.Contem(i.Texto, busca.Text)))
                    lista.Items.Add(new ListViewItem { Content = item.Titulo, Tag = item });
                lista.SelectedIndex = lista.Items.Count > 0 ? 0 : -1;
                previa.Text = lista.Items.Count > 0 ? ((RespostaPronta)((ListViewItem)lista.Items[0]).Tag).Texto : "Nenhuma resposta encontrada.";
            }
            lista.SelectionChanged += (_, _) =>
            {
                if (lista.SelectedItem is ListViewItem { Tag: RespostaPronta resposta }) previa.Text = resposta.Texto;
            };
            busca.TextChanged += (_, _) => Filtrar();
            Filtrar();
            bool vazia = respostas.Count == 0;
            var painel = new StackPanel { Spacing = 8 };
            if (vazia) painel.Children.Add(Texto("Crie uma resposta para inserir um texto que você usa com frequência."));
            else
            {
                painel.Children.Add(busca);
                painel.Children.Add(lista);
                painel.Children.Add(previa);
            }
            painel.Children.Add(Texto("As respostas ficam protegidas neste computador. Para guardar uma mensagem completa no servidor, use Salvar em Modelos."));
            var pedido = await PerguntarAsync("Respostas prontas", painel, vazia ? "Criar resposta" : "Inserir",
                "Voltar", vazia ? null : "Gerenciar", d =>
                {
                    if (!vazia) lista.SelectionChanged += (_, _) => d.IsPrimaryButtonEnabled = lista.SelectedItem != null;
                });
            if (pedido == ContentDialogResult.None) return;
            var selecionada = (lista.SelectedItem as ListViewItem)?.Tag as RespostaPronta;
            if (!vazia && pedido == ContentDialogResult.Primary)
            {
                if (selecionada != null) { editor.InserirTexto(selecionada.Texto); return; }
                continue;
            }
            var nome = new TextBox { Header = "Nome da resposta", Text = selecionada?.Titulo ?? "", MaxLength = 120 };
            var texto = new TextBox { Header = "Mensagem", Text = selecionada?.Texto ?? "", MaxLength = 16000,
                AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MinHeight = 130, MaxHeight = 270, IsSpellCheckEnabled = true };
            var nova = new Button { Content = "Nova resposta", Visibility = Visivel(selecionada != null) };
            var acao = await PerguntarAsync("Gerenciar respostas", new StackPanel { Spacing = 8, Children = { nova, nome, texto } },
                "Salvar", "Voltar", selecionada == null ? null : "Excluir", d =>
                {
                    nova.Click += (_, _) =>
                    {
                        selecionada = null;
                        nome.Text = texto.Text = "";
                        d.SecondaryButtonText = "";
                        nova.Visibility = Visibility.Collapsed;
                        nome.Focus(FocusState.Programmatic);
                    };
                    void Validar() => d.IsPrimaryButtonEnabled = !string.IsNullOrWhiteSpace(nome.Text) && !string.IsNullOrWhiteSpace(texto.Text);
                    nome.TextChanged += (_, _) => Validar();
                    texto.TextChanged += (_, _) => Validar();
                    Validar();
                });
            if (acao == ContentDialogResult.None) continue;
            if (acao == ContentDialogResult.Secondary && selecionada != null)
            {
                if (await PerguntarAsync("Excluir esta resposta?", selecionada.Titulo, "Excluir") != ContentDialogResult.Primary) continue;
                respostas.Remove(selecionada);
            }
            else if (acao == ContentDialogResult.Primary && nome.Text.Trim().Length > 0 && texto.Text.Trim().Length > 0)
            {
                if (selecionada != null) respostas.Remove(selecionada);
                respostas.Add(new(nome.Text.Trim(), texto.Text));
            }
            else continue;
            await RespostaPronta.SalvarAsync(Servicos.Cofre, Edicao.Conta.Id, respostas, vida.Token);
        }
    }
}
