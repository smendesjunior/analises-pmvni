using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Pmvni.Correio;
using Pmvni.Correio.Transporte;
using Pmvni.App.Correio.Agenda;
using Pmvni.App.Correio.Instantaneas;

namespace Pmvni.App;

public sealed partial class PaginaCorreio
{
    bool somenteAjustes;
    void AbrirOpcoes(object sender, RoutedEventArgs e) => Fazer(() => AreaAsync(5));
    void AdicionarConta(object sender, RoutedEventArgs e) => Fazer(() => ContaAsync(null));

    Task AreaAsync(int numero) => NavegarAsync(async ct =>
    {
        paginaAuxiliar = numero;
        situacao = "";
        aba = null;
        pesquisa = null;
        LimparLista();
        AtualizarConta();
        Categoria = numero switch { 1 => "addressbook", 2 => "calendar", 3 => "tasks", 4 => "chat", _ => "settings" };
        Titulo = numero switch { 1 => "Pessoas", 2 => "Agenda", 3 => "Tarefas", 4 => "Conversa", _ => "Ajustes do e-mail" };
        ResumoTopo = numero == 5 ? "Contas, preferências e migração" : ContaAtual?.Endereco ?? "";
        MontarAbas();
        Paineis.Visibility = Visibility.Collapsed;
        Auxiliar.Visibility = Visibility.Visible;
        MenuConta.Visibility = Ver(numero != 5);
        faixa();
        FrameworkElement conteudo = numero switch
        {
            1 or 2 or 3 => await new PainelAgenda(janela, central, compositor, s => Informar(s)).AbrirAsync(ContaId, numero, ct),
            4 => await new PainelInstantaneas(janela, central, s => Informar(s)).AbrirAsync(ContaId, ct),
            _ => PainelDeAjustes()
        };
        ct.ThrowIfCancellationRequested();
        Auxiliar.Children.Add(conteudo);
    });

    FrameworkElement PainelDeAjustes()
    {
        var adicionar = Botao("Adicionar conta", Glifos.Adicionar, () => ContaAsync(null));
        adicionar.Style = (Style)Application.Current.Resources["PmvniBaseDestaque"];
        AutomationProperties.SetAutomationId(adicionar, "EmailConfigurarConta");
        Button? organizar = null;
        if (Opcoes.Contas.Length > 0)
        {
            organizar = Botao("Organizar por etiquetas", Glifos.Etiqueta, () => OrganizarPorEtiquetasAsync(ContaId));
            AutomationProperties.SetAutomationId(organizar, "EmailOrganizarEtiquetas");
            AutomationProperties.SetHelpText(organizar, "Revisar as pastas pessoais de analistas de todas as contas antes de mover mensagens.");
        }
        var painel = new EstiloEmailAjustes((Style)Resources["Painel"], adicionar, organizar);
        foreach (var c in Opcoes.Contas)
        {
            var configurar = Botao(central.Ativa(c.Id) ? "Servidores e acesso" : "Conectar conta", Glifos.Conta, () => ContaAsync(c));
            var acoes = PartesDoMotor.CriarMenu();
            acoes.Items.Add(Item("Identidades, assinaturas e certificados", Glifos.Certificado, () => IdentidadesAsync(c)));
            acoes.Items.Add(Item("Chaves OpenPGP", Glifos.Certificado, () => ChavesOpenPgpAsync(c)));
            acoes.Items.Add(Item("Pastas especiais", Glifos.Pasta, () => MapearPastasAsync(c)));
            acoes.Items.Add(Item("Regras locais", Glifos.Filtro, () => RegrasAsync(c.Id)));
            acoes.Items.Add(Item("Etiquetas", Glifos.Etiqueta, () => CatalogoAsync(c.Id)));
            acoes.Items.Add(Item("Ações rápidas", Glifos.Executar, () => RapidasAsync(c.Id)));
            acoes.Items.Add(Item("Rascunhos e envios pendentes", Glifos.Pendente, () => PendenciasAsync(c.Id)));
            if (central.Ativa(c.Id))
                acoes.Items.Add(Item("Pausar e esquecer credencial", Glifos.Pausado, async () =>
                {
                    if (!await ConfirmarAsync("Pausar a conta?", c.Endereco +
                        "\nOs dados e vínculos serão preservados. Você precisará entrar novamente.", "Pausar")) return;
                    if (!await compositor.PrepararSaidaAsync()) return;
                    await central.EsquecerCredencialAsync(c, vida.Token);
                    await AreaAsync(5);
                }));
            var mais = new DropDownButton { Content = "Gerenciar", Flyout = acoes };
            painel.Conta(c, central.Ativa(c.Id), configurar, mais);
        }
        var recuperar = Botao(Opcoes.ImportacaoCorreio == null ? "Revisar e importar perfil anterior" : "Ver relatório e recuperar itens locais",
            Glifos.Importar, MigracaoAsync);
        AutomationProperties.SetAutomationId(recuperar, "EmailMigracao");
        painel.Migracao(recuperar);
        var avisar = new ToggleSwitch { Header = "Notificar novas mensagens", IsOn = Opcoes.Notificar };
        var previa = new CheckBox { Content = "Incluir remetente e assunto", IsChecked = Opcoes.MostrarPrevia, IsEnabled = avisar.IsOn };
        var semSom = new CheckBox { Content = "Receber sem som", IsChecked = Opcoes.Silenciosa, IsEnabled = avisar.IsOn };
        void Aplicar()
        {
            previa.IsEnabled = semSom.IsEnabled = avisar.IsOn;
            bool ativado = avisar.IsOn, resumo = previa.IsChecked == true, silenciosa = semSom.IsChecked == true;
            Fazer(() => central.AlterarAsync(p => p with { Notificar = ativado, MostrarPrevia = resumo, Silenciosa = silenciosa }, vida.Token));
        }
        avisar.Toggled += (_, _) => Aplicar();
        previa.Click += (_, _) => Aplicar();
        semSom.Click += (_, _) => Aplicar();
        painel.Avisos(avisar, previa, semSom);
        var processos = Botao("Escolher analista", Glifos.Pessoas, ConfigurarAnalistaAsync, true);
        AutomationProperties.SetAutomationId(processos, "EmailAjustesAnalista");
        var acompanhar = new ToggleSwitch { IsOn = Opcoes.AcompanhamentoAutomatico };
        AutomationProperties.SetAutomationId(acompanhar, "EmailAcompanhamentoAutomatico");
        acompanhar.Toggled += (_, _) =>
        {
            var ativar = acompanhar.IsOn;
            if (!acompanhar.IsEnabled || ativar == Opcoes.AcompanhamentoAutomatico) return;
            Fazer(async () =>
            {
                acompanhar.IsEnabled = false;
                try { await central.AlterarAsync(p => p with { AcompanhamentoAutomatico = ativar }, vida.Token); }
                finally
                {
                    acompanhar.IsOn = Opcoes.AcompanhamentoAutomatico;
                    acompanhar.IsEnabled = true;
                }
            });
        };
        painel.Processos(processos, acompanhar);
        painel.Computador(Botao("Pesquisas salvas", Glifos.Favoritar, VistasAsync, true),
            Botao("Imagens de remetentes autorizados", Glifos.Figuras, RevisarImagensAsync, true));
        return painel.Painel;
    }

    async Task<bool> MostrarCodigoAsync(CodigoMicrosoft codigo, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var link = new HyperlinkButton { Content = codigo.Endereco.Host, NavigateUri = codigo.Endereco };
        var texto = new TextBlock { Text = codigo.Codigo, IsTextSelectionEnabled = true, FontSize = Tipografia.Resumo };
        return await PerguntarAsync("Autorizar na Microsoft", Campos(Legenda("Abra o endereço e digite este código. Confirme a conta e as permissões no navegador."), link, texto,
            Legenda($"Válido até {codigo.Expira.LocalDateTime:HH:mm}.")), "Já autorizei", glifo: Glifos.Chave);
    }
}
