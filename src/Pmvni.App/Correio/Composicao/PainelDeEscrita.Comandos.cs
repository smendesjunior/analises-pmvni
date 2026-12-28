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
        // A faixa de escrita mantém o mesmo destino dos comandos em janela e em linha.
        // Quando um botão recolhe, sua ação continua disponível no menu.
        void Comando(string titulo, string glifo, Func<Task> executar, Button? direto = null, Func<bool>? habilitado = null)
        {
            var item = new MenuFlyoutItem { Text = titulo, Icon = Icone(glifo) };
            item.Click += async (_, _) => await ExecutarAsync(executar);
            MenuDaMensagem.Items.Add(item);
            if (habilitado != null) MenuDaMensagem.Opening += (_, _) => item.IsEnabled = habilitado();
            if (direto == null) return;
            direto.Click += async (_, _) => await ExecutarAsync(executar);
            MenuDaMensagem.Opening += (_, _) => item.Visibility = Visivel(direto.Visibility == Visibility.Collapsed ||
                (emLinha && (direto == SalvarEdicao || direto == AjustarEnvio || direto == DescartarEdicao)));
        }

        BotaoFormato.Click += async (_, _) =>
        {
            formatacaoVisivel = BotaoFormato.IsChecked == true;
            if (emLinha && alturaEmLinha < 194)
            {
                await ExecutarAsync(() => dono.ExpandirAsync(sessao));
                return;
            }
            if (emLinha && alturaEmLinha < 280) Campos.Visibility = Visibility.Collapsed;
            Dimensionar();
            Corpo.Focus(FocusState.Programmatic);
        };
        Comando("Anexar", Glifos.Anexar, () => EscolherArquivosAsync(false), AnexarArquivos);
        Comando("Assinatura", Glifos.Editar, EscolherCartaoAsync, SelecionarAssinatura);
        Comando("Respostas prontas", Glifos.Comentario, RespostasAsync, InserirResposta);
        Comando("Salvar", Glifos.Salvar, SalvarAsync, SalvarEdicao);
        Comando("Inserir imagem", Glifos.Figuras, () => EscolherArquivosAsync(true), habilitado: () => !Edicao.Simples);
        Comando("Colar arquivos", Glifos.Copiar, ColarArquivosAsync);
        Comando("Histórico citado", Glifos.Comentario, ExibirCitacaoAsync, habilitado: () => Edicao.Citacao != null);
        Comando("Conferir anexos", Glifos.Anexar, ConferirAnexosAsync, habilitado: () => Edicao.TemAnexo);
        if (Servicos.SalvarModeloAsync != null)
            Comando("Salvar em Modelos", Glifos.SalvarComo, () => GravarAsync(modelo: true));
        Comando("Rascunhos pendentes", Glifos.Pendente, () => dono.ExibirPendenciasAsync(Edicao.Conta.Id, vida.Token));
        Comando("Opções", Glifos.Engrenagem, OpcoesAsync, AjustarEnvio);
        Comando("Descartar", Glifos.Excluir, DescartarAsync, DescartarEdicao);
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
        bool mudouFormato = Edicao.Simples != (simples.IsChecked == true);
        Edicao.Simples = simples.IsChecked == true;
        if (mudouFormato && Edicao.Assinatura != null)
        {
            IniciarOperacao("Preparando assinatura…");
            try { Capturar(); await AtualizarAssinaturaAsync(); }
            finally { FinalizarOperacao(); }
        }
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
            var lista = new ListView { MaxHeight = 186, SelectionMode = ListViewSelectionMode.Single,
                ItemTemplate = (DataTemplate)Resources["TextoDaLista"] };
            AutomationProperties.SetName(lista, "Respostas prontas");
            var previa = Texto("");
            previa.IsTextSelectionEnabled = true;
            var leitura = new ScrollViewer { Content = previa, MaxHeight = 104, IsTabStop = true,
                Style = VisualDialogos.Estilo("PmvniRolagemFlutuante"), Margin = default };
            AutomationProperties.SetName(leitura, "Prévia da resposta");
            // Títulos podem se repetir. Mantenha a ordem do filtro para inserir a resposta exibida.
            RespostaPronta[] filtradas = [];
            RespostaPronta? Selecionada() => lista.SelectedIndex >= 0 && lista.SelectedIndex < filtradas.Length
                ? filtradas[lista.SelectedIndex] : null;
            void AtualizarPrevia()
            {
                previa.Text = Selecionada()?.Texto ?? (filtradas.Length == 0
                    ? "Nenhuma resposta encontrada." : "Nenhuma resposta selecionada.");
                if (leitura.VerticalOffset > 0) leitura.ChangeView(null, 0, null, true);
            }
            void Filtrar()
            {
                filtradas = respostas.Where(i => Enderecamento.Contem(i.Titulo, busca.Text) ||
                    Enderecamento.Contem(i.Texto, busca.Text)).ToArray();
                lista.ItemsSource = filtradas.Select(i => i.Titulo).ToArray();
                lista.SelectedIndex = filtradas.Length > 0 ? 0 : -1;
                AtualizarPrevia();
            }
            lista.SelectionChanged += (_, _) => AtualizarPrevia();
            busca.TextChanged += (_, _) => Filtrar();
            Filtrar();
            bool vazia = respostas.Count == 0;
            var painel = new StackPanel { Spacing = 8 };
            if (vazia) painel.Children.Add(Texto("Crie uma resposta para inserir um texto que você usa com frequência."));
            else
            {
                painel.Children.Add(busca);
                painel.Children.Add(lista);
                painel.Children.Add(leitura);
            }
            painel.Children.Add(Texto("As respostas ficam protegidas neste computador. Para guardar uma mensagem completa no servidor, use Salvar em Modelos."));
            var pedido = await PerguntarAsync("Respostas prontas", painel, vazia ? "Criar resposta" : "Inserir",
                "Voltar", vazia ? null : "Gerenciar", d =>
                {
                    if (vazia) return;
                    d.IsPrimaryButtonEnabled = Selecionada() != null;
                    lista.SelectionChanged += (_, _) => d.IsPrimaryButtonEnabled = Selecionada() != null;
                });
            if (pedido == ContentDialogResult.None) return;
            var selecionada = Selecionada();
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
