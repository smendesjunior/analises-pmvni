using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace Pmvni.App;

public sealed partial class MainWindow
{
    // Os campos são uma cópia de trabalho. Só Salvar devolve uma configuração nova.
    async Task<ConfiguracaoAtendimento?> EditarAtendimentoAsync(ConfiguracaoAtendimento atual, bool abrirAtalhos)
    {
        static TextBlock Ajuda(string texto) => VisualDialogos.Texto(texto, "PmvniSecondaryTextStyle");
        static Button Acao(string nome, string glifo, string descricao)
        {
            var botao = new Button { Content = nome };
            IconeDeAcao.SetGlifo(botao, glifo);
            Dicas.Aplicar(botao, nome, descricao);
            return botao;
        }
        static Button Icone(string glifo, string nome, string descricao)
        {
            var botao = new Button { Content = new FontIcon { Glyph = glifo, Style = VisualDialogos.Estilo("PmvniIconeAcao") } };
            AutomationProperties.SetName(botao, nome);
            Dicas.Aplicar(botao, nome, descricao);
            return botao;
        }
        static NumberBox Numero(string rotulo) => new()
        {
            Header = rotulo, Minimum = 0, Maximum = int.MaxValue,
            SpinButtonPlacementMode = NumberBoxSpinButtonPlacementMode.Inline
        };
        static void Focar(Control controle) => controle.DispatcherQueue.TryEnqueue(() =>
        {
            if (!controle.IsLoaded) return;
            controle.Focus(FocusState.Programmatic);
            controle.StartBringIntoView();
        });
        static Grid Linha(params FrameworkElement[] elementos)
        {
            var linha = new Grid { ColumnSpacing = 6 };
            foreach (var item in elementos)
            {
                Grid.SetColumn(item, linha.ColumnDefinitions.Count);
                linha.ColumnDefinitions.Add(new ColumnDefinition
                {
                    Width = item is TextBox ? new GridLength(1, GridUnitType.Star) : GridLength.Auto
                });
                item.VerticalAlignment = VerticalAlignment.Center;
                linha.Children.Add(item);
            }
            return linha;
        }

        var ativo = new ToggleSwitch { Header = "Atendimento no WhatsApp" };
        var equipe = new SelectorBarItem { Text = "Equipe" };
        var assinatura = new SelectorBarItem { Text = "Assinatura" };
        var atalhos = new SelectorBarItem { Text = "Atalhos" };
        var backup = new SelectorBarItem { Text = "Backup" };
        var abas = new SelectorBar { Items = { equipe, assinatura, atalhos, backup }, SelectedItem = equipe };
        AutomationProperties.SetAutomationId(ativo, "AtendimentoAtivo");
        AutomationProperties.SetAutomationId(equipe, "AtendimentoEquipe");
        AutomationProperties.SetAutomationId(assinatura, "AtendimentoAssinatura");
        AutomationProperties.SetAutomationId(atalhos, "AtendimentoAtalhos");
        AutomationProperties.SetAutomationId(backup, "AtendimentoBackup");

        var setor = new TextBox { Header = "Setor" };
        var pessoas = new StackPanel { Spacing = 6 };
        var grupo = Guid.NewGuid().ToString("N");
        var adicionar = Acao("Adicionar atendente", Glifos.Adicionar, "Insere um nome na equipe.");
        var restaurar = Acao("Restaurar equipe do kit", Glifos.Restaurar, "Substitui a lista pelos analistas do kit ao salvar.");
        var painelEquipe = new StackPanel
        {
            Spacing = 10, Children =
            {
                ativo, setor,
                Ajuda("Marque quem atende neste computador. Trocar de atendente reinicia a contagem de assinaturas de cada conversa."),
                pessoas, adicionar, restaurar
            }
        };

        void IncluirPessoa(AtendenteWhatsApp pessoa, bool selecionado, bool focar = false)
        {
            var nome = new TextBox { Text = pessoa.Nome, PlaceholderText = "Nome do atendente" };
            AutomationProperties.SetName(nome, "Nome do atendente");
            var escolher = new RadioButton { GroupName = grupo, IsChecked = selecionado, MinWidth = 0 };
            var remover = Icone(Glifos.Excluir, "Remover atendente", "Exclui o nome da equipe ao salvar.");
            void Identificar()
            {
                AutomationProperties.SetName(escolher, $"Atender como {nome.Text.Trim()}");
                AutomationProperties.SetName(remover, $"Remover atendente {nome.Text.Trim()}");
            }
            nome.TextChanged += (_, _) => Identificar();
            Identificar();
            var linha = Linha(escolher, nome, remover);
            linha.Tag = pessoa.Id;
            remover.Click += (_, _) => pessoas.Children.Remove(linha);
            pessoas.Children.Add(linha);
            if (focar) Focar(nome);
        }
        void PreencherEquipe(IReadOnlyList<AtendenteWhatsApp> atendentes, string idAtivo)
        {
            pessoas.Children.Clear();
            foreach (var pessoa in atendentes) IncluirPessoa(pessoa, pessoa.Id == idAtivo);
        }
        adicionar.Click += (_, _) => IncluirPessoa(new AtendenteWhatsApp(Guid.NewGuid().ToString("N"), ""), false, true);

        var assinar = new ToggleSwitch { Header = "Assinatura automática" };
        var modelo = new TextBox
        {
            Header = "Modelo de assinatura", AcceptsReturn = true,
            TextWrapping = TextWrapping.Wrap, MinHeight = 76, MaxHeight = 160
        };
        var frequencia = Numero("Mensagens sem assinatura antes de repetir");
        var intervalo = Numero("Intervalo entre assinaturas (minutos)");
        var reinicio = Numero("Reiniciar após quantos minutos sem enviar");
        var painelAssinatura = new StackPanel
        {
            Spacing = 10, Children =
            {
                assinar, modelo,
                Ajuda("Use {atendente} para o nome e {empresa} para o setor. Um atalho enviado sem alterações mantém o texto original."),
                frequencia, intervalo, reinicio,
                Ajuda("A primeira mensagem de cada conversa leva assinatura. Depois, vale o primeiro limite atingido. Use zero para desativar uma regra.")
            }
        };

        var respostas = new StackPanel { Spacing = 14 };
        var novoAtalho = Acao("Adicionar atalho", Glifos.Adicionar, "Cria uma resposta para inserir na conversa.");
        var painelAtalhos = new StackPanel
        {
            Spacing = 12, Children =
            {
                Ajuda("O atalho preenche o rascunho. Revise a mensagem antes de enviar. Use as setas para mudar a ordem do menu."),
                respostas, novoAtalho
            }
        };
        void IncluirAtalho(AtalhoWhatsApp atalho, bool focar = false)
        {
            var nome = new TextBox { Text = atalho.Nome, PlaceholderText = "Nome do atalho" };
            var texto = new TextBox { Text = atalho.Texto, PlaceholderText = "Mensagem ou link", AcceptsReturn = true,
                MinHeight = 72, MaxHeight = 180, TextWrapping = TextWrapping.Wrap };
            AutomationProperties.SetName(nome, "Nome do atalho");
            AutomationProperties.SetName(texto, "Texto do atalho");
            var subir = Icone(Glifos.Anterior, "Subir atalho", "Move uma posição para cima.");
            var descer = Icone(Glifos.Proximo, "Descer atalho", "Move uma posição para baixo.");
            var remover = Icone(Glifos.Excluir, "Remover atalho", "Exclui o atalho ao salvar.");
            var bloco = new StackPanel { Spacing = 4, Children = { Linha(nome, subir, descer, remover), texto } };
            void Mover(int delta)
            {
                var itens = respostas.Children;
                int destino = itens.IndexOf(bloco) + delta;
                if (destino < 0 || destino >= itens.Count) return;
                itens.Remove(bloco);
                itens.Insert(destino, bloco);
                Focar(delta < 0 ? subir : descer);
            }
            subir.Click += (_, _) => Mover(-1);
            descer.Click += (_, _) => Mover(1);
            remover.Click += (_, _) => respostas.Children.Remove(bloco);
            respostas.Children.Add(bloco);
            if (focar) Focar(nome);
        }
        novoAtalho.Click += (_, _) => IncluirAtalho(new AtalhoWhatsApp("", ""), true);

        void Preencher(ConfiguracaoAtendimento dados)
        {
            ativo.IsOn = dados.Ativo;
            setor.Text = dados.Setor;
            PreencherEquipe(dados.Atendentes, dados.IdAtivo);
            assinar.IsOn = dados.Assinar;
            modelo.Text = dados.Modelo;
            frequencia.Value = dados.Frequencia;
            intervalo.Value = dados.IntervaloMinutos;
            reinicio.Value = dados.ReinicioMinutos;
            respostas.Children.Clear();
            foreach (var atalho in dados.Atalhos) IncluirAtalho(atalho);
        }
        Preencher(atual);
        var exportar = Acao("Exportar backup", Glifos.Exportar, "Grava as opções exibidas em um arquivo JSON.");
        var importar = Acao("Restaurar backup", Glifos.Importar, "Carrega um arquivo JSON para revisão antes de salvar.");
        var painelBackup = new StackPanel
        {
            Spacing = 12, Children =
            {
                Ajuda("O arquivo JSON inclui a equipe, o atendente selecionado, a assinatura e os atalhos. Conversas e dados de acesso ficam de fora."),
                exportar, Ajuda("Escolha uma pasta no computador ou no OneDrive. O arquivo inclui as alterações em edição."),
                importar, Ajuda("A restauração substitui os campos em edição. Confira o atendente e clique em Salvar para aplicar ou em Cancelar para manter as configurações anteriores.")
            }
        };
        var aviso = Ajuda("");
        aviso.Visibility = Visibility.Collapsed;
        var rolagem = new ScrollViewer
        {
            Content = painelEquipe, Style = VisualDialogos.Estilo("PmvniRolagemFlutuante"),
            Padding = MotorInterface.RecuoRolagemPainel
        };
        abas.SelectionChanged += (_, _) =>
        {
            aviso.Visibility = Visibility.Collapsed;
            rolagem.Content = abas.SelectedItem == assinatura ? painelAssinatura : abas.SelectedItem == atalhos ? painelAtalhos
                : abas.SelectedItem == backup ? painelBackup : painelEquipe;
            rolagem.ChangeView(null, 0, null, true);
        };
        if (abrirAtalhos) abas.SelectedItem = atalhos;
        var corpo = new StackPanel { Spacing = 10, Children = { abas, aviso, rolagem } };
        var dialogo = new ContentDialog
        {
            XamlRoot = Raiz.XamlRoot, Title = "Atendimento do WhatsApp", Content = corpo,
            PrimaryButtonText = "Salvar", CloseButtonText = "Cancelar"
        };
        AutomationProperties.SetAutomationId(dialogo, "AtendimentoWhatsApp");
        dialogo.Resources["ContentDialogMaxWidth"] = 650d;
        void Dimensionar(object? sender, SizeChangedEventArgs? args)
        {
            corpo.Width = Math.Clamp(Raiz.ActualWidth - 110, 240, 570);
            rolagem.Height = Math.Clamp(Raiz.ActualHeight - 300, 125, 490);
        }
        Dimensionar(null, null);
        void Avisar(string mensagem, bool erro = true)
        {
            aviso.Style = VisualDialogos.Estilo(erro ? "PmvniTextoErroStyle" : "PmvniSecondaryTextStyle");
            aviso.Text = mensagem;
            aviso.Visibility = Visibility.Visible;
        }
        void HabilitarEdicao(bool habilitar)
        {
            abas.IsEnabled = rolagem.IsEnabled = dialogo.IsPrimaryButtonEnabled = habilitar;
        }
        restaurar.Click += async (_, _) =>
        {
            HabilitarEdicao(false);
            try
            {
                var kit = await AtendentesWhatsAppAsync(somenteKit: true);
                if (!dialogo.IsLoaded) return;
                if (kit.Atendentes.Count == 0) { Avisar("O kit não contém uma lista de analistas disponível."); return; }
                PreencherEquipe(kit.Atendentes, kit.IdAtivo);
                aviso.Visibility = Visibility.Collapsed;
            }
            catch (Exception e)
            {
                RegistroErros.Gravar("whatsapp.atendimento.equipe", e);
                Avisar("Não foi possível ler a equipe do kit. A lista atual foi mantida.");
            }
            finally { HabilitarEdicao(true); }
        };

        ConfiguracaoAtendimento? Ler()
        {
            ConfiguracaoAtendimento? Corrigir(SelectorBarItem aba, Control campo, string mensagem)
            {
                abas.SelectedItem = aba;
                Avisar(mensagem);
                Focar(campo);
                return null;
            }
            var atendentes = new List<AtendenteWhatsApp>();
            string idAtivo = "";
            foreach (Grid linha in pessoas.Children)
            {
                var nome = (TextBox)linha.Children[1];
                var valor = nome.Text.Trim();
                if (valor.Length == 0 || atendentes.Any(a => string.Equals(a.Nome, valor, StringComparison.OrdinalIgnoreCase)))
                {
                    return Corrigir(equipe, nome, valor.Length == 0 ? "Informe o nome do atendente." : "Este atendente já está na equipe.");
                }
                var id = (string)linha.Tag;
                atendentes.Add(new AtendenteWhatsApp(id, valor));
                if (((RadioButton)linha.Children[0]).IsChecked == true) idAtivo = id;
            }
            if (ativo.IsOn && idAtivo.Length == 0)
            {
                return Corrigir(equipe, pessoas.Children.Count == 0 ? adicionar : (RadioButton)((Grid)pessoas.Children[0]).Children[0],
                    "Selecione quem atende neste computador.");
            }
            if (assinar.IsOn && string.IsNullOrWhiteSpace(modelo.Text))
            {
                return Corrigir(assinatura, modelo, "Informe o modelo da assinatura.");
            }
            foreach (var caixa in new[] { frequencia, intervalo, reinicio })
                if (!double.IsInteger(caixa.Value) || caixa.Value < 0 || caixa.Value > int.MaxValue)
                {
                    return Corrigir(assinatura, caixa, "Use um número inteiro igual ou maior que zero.");
                }
            var lista = new List<AtalhoWhatsApp>();
            foreach (StackPanel bloco in respostas.Children)
            {
                var nome = (TextBox)((Grid)bloco.Children[0]).Children[0];
                var valor = nome.Text.Trim();
                if (valor.Length == 0 || lista.Any(a => string.Equals(a.Nome, valor, StringComparison.OrdinalIgnoreCase)))
                {
                    return Corrigir(atalhos, nome, valor.Length == 0 ? "Informe o nome do atalho." : "Já existe um atalho com este nome.");
                }
                var texto = (TextBox)bloco.Children[1];
                lista.Add(new AtalhoWhatsApp(valor, texto.Text));
            }
            var dados = new ConfiguracaoAtendimento(ativo.IsOn, idAtivo, atendentes, setor.Text.Trim(), assinar.IsOn, modelo.Text,
                (int)intervalo.Value, (int)frequencia.Value, (int)reinicio.Value, lista);
            if (AtendimentoValido(dados)) return dados;
            Avisar("Confira o tamanho dos textos e a quantidade de atendentes e atalhos.");
            return null;
        }

        async Task TransferirBackupAsync(bool exportando)
        {
            var dados = exportando ? Ler() : null;
            if (exportando && dados is null) return;
            HabilitarEdicao(false);
            aviso.Visibility = Visibility.Collapsed;
            try
            {
                if (dados is not null)
                {
                    var destino = await Perguntas.Atual.SalvarArquivoAsync("Atendimento do WhatsApp PMVNI.json", ".json");
                    if (string.IsNullOrWhiteSpace(destino) || !dialogo.IsLoaded) return;
                    await Task.Run(() => GravarBackupAtendimento(destino, dados));
                    Avisar($"Backup salvo em {Path.GetFileName(destino)}.", false);
                }
                else
                {
                    var caminho = await Perguntas.Atual.AbrirArquivoAsync(".json");
                    if (string.IsNullOrWhiteSpace(caminho) || !dialogo.IsLoaded) return;
                    var copia = await Task.Run(() => LerBackupAtendimento(caminho));
                    if (!dialogo.IsLoaded) return;
                    Preencher(copia);
                    abas.SelectedItem = equipe;
                    Avisar("Backup carregado. Confira quem atende neste computador antes de salvar.", false);
                }
            }
            catch (InvalidDataException e) { Avisar(e.Message); }
            catch (System.Text.Json.JsonException) { Avisar("Escolha um backup de atendimento válido do Editor."); }
            catch (Exception e)
            {
                RegistroErros.Gravar("whatsapp.atendimento.backup", e);
                Avisar(exportando ? "Não foi possível gravar o backup." : "Não foi possível ler o backup.");
            }
            finally { HabilitarEdicao(true); }
        }
        exportar.Click += async (_, _) => await TransferirBackupAsync(true);
        importar.Click += async (_, _) => await TransferirBackupAsync(false);
        ConfiguracaoAtendimento? resultado = null;
        dialogo.PrimaryButtonClick += (_, e) =>
        {
            resultado = Ler();
            e.Cancel = resultado is null;
        };
        Raiz.SizeChanged += Dimensionar;
        try { return await filaDialogos.MostrarAsync(dialogo, Glifos.Engrenagem) == ContentDialogResult.Primary ? resultado : null; }
        finally { Raiz.SizeChanged -= Dimensionar; }
    }
}
