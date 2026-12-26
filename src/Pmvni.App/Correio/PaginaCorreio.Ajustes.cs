using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Pmvni.Correio;
using MimeKit;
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
        adicionar.Style = (Style)Application.Current.Resources["AccentButtonStyle"];
        AutomationProperties.SetAutomationId(adicionar, "EmailConfigurarConta");
        var painel = new EstiloEmailAjustes((Style)Resources["Painel"], Opcoes.Contas.Length == 0, adicionar);
        foreach (var c in Opcoes.Contas)
        {
            var configurar = Botao(central.Ativa(c.Id) ? "Servidores e acesso" : "Conectar conta", Glifos.Conta, () => ContaAsync(c));
            var acoes = new MenuFlyout();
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
        var processos = Botao("Meus processos · escolher analista", Glifos.Pessoas, ConfigurarAnalistaAsync, true);
        AutomationProperties.SetAutomationId(processos, "EmailAjustesAnalista");
        painel.Computador(Botao("Pesquisas salvas", Glifos.Favoritar, VistasAsync, true),
            Botao("Imagens de remetentes autorizados", Glifos.Figuras, RevisarImagensAsync, true), processos);
        return painel.Painel;
    }

    async Task ContaAsync(Conta? atual)
    {
        var email = new TextBox { Header = "Endereço de e-mail", Text = atual?.Endereco ?? "", IsReadOnly = atual != null,
            PlaceholderText = "seu.nome@dominio.gov.br", InputScope = new Microsoft.UI.Xaml.Input.InputScope() };
        email.InputScope.Names.Add(new InputScopeName(InputScopeNameValue.EmailSmtpAddress));
        var nome = new TextBox { Header = "Nome exibido", Text = atual?.Nome ?? "" };
        Conta? modelo = atual;
        if (atual == null)
        {
            if (!await PerguntarAsync("Adicionar conta", Campos(email, nome,
                Legenda("O Editor sugere os servidores conhecidos. Confira os endereços antes de se conectar.")), "Continuar", glifo: Glifos.Conta)) return;
            string endereco = email.Text.Trim();
            if (!MailboxAddress.TryParse(endereco, out var caixa) || caixa.Address != endereco || !endereco.Contains('@'))
                throw new ArgumentException("Confira o endereço de e-mail.");
            modelo = ContaProvedor.Sugerir(endereco) ?? new Conta(Guid.NewGuid().ToString("N"), endereco,
                new("", 993, endereco), new("", 465, endereco));
        }
        var baseConta = modelo!;
        var imap = new TextBox { Header = "Servidor IMAP", Text = baseConta.Imap.Host, IsReadOnly = atual != null };
        var usuario = new TextBox { Header = "Usuário IMAP", Text = baseConta.Imap.Usuario, IsReadOnly = atual != null };
        var smtp = new TextBox { Header = "Servidor SMTP", Text = baseConta.Smtp.Host };
        var usuarioSmtp = new TextBox { Header = "Usuário SMTP", Text = baseConta.Smtp.Usuario };
        var pi = new NumberBox { Header = "Porta IMAP", Minimum = 1, Maximum = 65535, Value = baseConta.Imap.Porta };
        var ps = new NumberBox { Header = "Porta SMTP", Minimum = 1, Maximum = 65535, Value = baseConta.Smtp.Porta };
        var limite = new NumberBox { Header = "Tamanho máximo em MB (vazio usa o servidor)", Minimum = 1, Maximum = 2048,
            Value = baseConta.LimiteBytes is { } bytes ? bytes / 1048576d : double.NaN };
        var tlsImap = Escolha("Segurança IMAP", ["TLS direto", "STARTTLS obrigatório"], (int)baseConta.Imap.Tls);
        var tlsSmtp = Escolha("Segurança SMTP", ["TLS direto", "STARTTLS obrigatório"], (int)baseConta.Smtp.Tls);
        string[] metodos = ["Senha", "Senha de aplicativo", "OAuth 2.0"];
        var metodo = Escolha("Autenticação IMAP", metodos, (int)baseConta.Imap.Autenticacao);
        var metodoSmtp = Escolha("Autenticação SMTP", metodos, (int)baseConta.Smtp.Autenticacao);
        var copia = Escolha("Quem salva em Enviados?", ["Verificar e pedir confirmação", "O provedor já salva", "O Editor deve salvar"], (int)baseConta.Copia);
        var senha = new PasswordBox { Header = "Senha ou token de acesso IMAP" };
        var diferente = new CheckBox { Content = "Usar outra credencial no SMTP" };
        var senhaSmtp = new PasswordBox { Header = "Senha ou token de acesso SMTP", Visibility = Visibility.Collapsed };
        bool separarPorEscolha = false;
        var cliente = new TextBox { Header = "ID do aplicativo OAuth registrado" };
        var renovar = new PasswordBox { Header = "Token de renovação autorizado (Google)" };
        var segredo = new PasswordBox { Header = "Segredo do aplicativo para desktop (Google)" };
        var oauth = new Expander { Header = "Renovar acesso OAuth", HorizontalContentAlignment = HorizontalAlignment.Stretch,
            HorizontalAlignment = HorizontalAlignment.Stretch, Content = Campos(Legenda("Use um ID registrado pela sua organização. Para Microsoft, entre com o código de dispositivo. Para Gmail, informe os dados autorizados do aplicativo. Sem ID, o token de acesso precisa ser renovado manualmente."),
                cliente, renovar, segredo) };
        var servidor = new Expander { Header = "Servidores e portas", IsExpanded = atual == null && baseConta.Imap.Host.Length == 0,
            HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Content = Campos(imap, pi, tlsImap, usuario, smtp, ps, tlsSmtp, usuarioSmtp, limite) };
        var opcoes = Campos(Legenda(baseConta.Endereco, true), Legenda($"{baseConta.Imap.Host} · {baseConta.Smtp.Host}"),
            servidor, metodo, metodoSmtp, senha, diferente, senhaSmtp, oauth, copia);
        if (atual != null) opcoes.Children.Insert(1, nome);
        void Metodo()
        {
            bool distintos = metodo.SelectedIndex != metodoSmtp.SelectedIndex;
            diferente.IsEnabled = !distintos;
            diferente.IsChecked = distintos || separarPorEscolha;
            diferente.Content = distintos ? "Métodos diferentes exigem credenciais separadas" : "Usar outra credencial no SMTP";
            senhaSmtp.Visibility = Ver(diferente.IsChecked == true);
            senha.Header = (metodo.SelectedIndex == 2 ? "Token de acesso" : metodo.SelectedItem) + " IMAP";
            senhaSmtp.Header = (metodoSmtp.SelectedIndex == 2 ? "Token de acesso" : metodoSmtp.SelectedItem) + " SMTP";
            oauth.Visibility = Ver(metodo.SelectedIndex == 2 && diferente.IsChecked != true);
            bool google = imap.Text.Equals("imap.gmail.com", StringComparison.OrdinalIgnoreCase);
            renovar.Visibility = segredo.Visibility = Ver(google);
        }
        diferente.Click += (_, _) => { separarPorEscolha = diferente.IsChecked == true; Metodo(); };
        metodo.SelectionChanged += (_, _) => { senha.Password = ""; Metodo(); };
        metodoSmtp.SelectionChanged += (_, _) => { senhaSmtp.Password = ""; Metodo(); };
        imap.TextChanged += (_, _) => Metodo();
        Metodo();
        void LimparCredenciais() => senha.Password = senhaSmtp.Password = renovar.Password = segredo.Password = "";
        if (!await PerguntarAsync("Conectar conta", opcoes, "Testar IMAP e SMTP", glifo: Glifos.Conta))
        {
            LimparCredenciais();
            return;
        }
        var conta = baseConta with
        {
            Ativa = true, Nome = nome.Text.Trim(),
            Imap = new(imap.Text.Trim(), (int)pi.Value, usuario.Text.Trim(), (Tls)tlsImap.SelectedIndex, (Autenticacao)metodo.SelectedIndex),
            Smtp = new(smtp.Text.Trim(), (int)ps.Value, usuarioSmtp.Text.Trim(), (Tls)tlsSmtp.SelectedIndex, (Autenticacao)metodoSmtp.SelectedIndex),
            Copia = (CopiaEnviados)copia.SelectedIndex, LimiteBytes = double.IsFinite(limite.Value) ? (long)(limite.Value * 1048576) : null,
            Identidades = atual?.Identidades is { Length: > 0 } identidades ? identidades : [new(nome.Text.Trim(), baseConta.Endereco)]
        };
        await TrabalharAsync(async ct =>
        {
            Autorizacao acesso;
            try
            {
                if (Autoteste.Ativo) throw new InvalidOperationException("Não conecte contas externas no autoteste.");
                bool separar = diferente.IsChecked == true;
                bool confirmou = false;
                var uso = ContaProvedor.CredencialSmtp(conta);
                if (!separar && uso == UsoCredencial.Confirmar)
                {
                    confirmou = await ConfirmarAsync("Usar a mesma credencial nos dois serviços?",
                        $"Conta {conta.Endereco}\nIMAP · {conta.Imap.Usuario} em {conta.Imap.Host}, porta {conta.Imap.Porta}\n" +
                        $"SMTP · {conta.Smtp.Usuario} em {conta.Smtp.Host}, porta {conta.Smtp.Porta}\n\n" +
                        "Os usuários ou servidores diferem da configuração sugerida. Confira os dois destinos antes de enviar a credencial.",
                        "Usar nos dois");
                    if (!confirmou) return;
                }
                if (!separar && uso != UsoCredencial.Separar &&
                    cliente.Text.Trim() is { Length: > 0 } id && oauth.Visibility == Visibility.Visible)
                {
                    acesso = OAuthCorreio.Microsoft(conta) ? await OAuthCorreio.MicrosoftAsync(conta, id, MostrarCodigoAsync, ct) :
                        await OAuthCorreio.RenovarAsync(conta, new(id, renovar.Password, default, segredo.Password), ct);
                }
                else acesso = ContaProvedor.AcessoManual(conta, senha.Password, separar ? senhaSmtp.Password : null, confirmou);
            }
            finally { LimparCredenciais(); }
            if (acesso.Imap.Length == 0 || acesso.Smtp.Length == 0)
                throw new ArgumentException("Informe as credenciais ou autorize o aplicativo.");
            await using (var testar = new CorreioMailKit(conta, (envio, _) => Task.FromResult(envio ? acesso.Smtp : acesso.Imap)))
                await testar.TestarAsync(ct);
            if (!await ConfirmarAsync("Conexões verificadas", $"{conta.Endereco}\nIMAP {conta.Imap.Host} e SMTP {conta.Smtp.Host} aceitaram a autenticação.\nSalvar a credencial protegida para este usuário do Windows?", "Conectar")) return;
            await central.SalvarContaAsync(conta, acesso, ct);
            consultadas.Remove(conta.Id);
            navegacao.ContaId = conta.Id;
            if (somenteAjustes) await AreaAsync(5);
            else await EntradaAsync();
            Informar("Conta conectada.", InfoBarSeverity.Success);
        });
    }

    async Task<bool> MostrarCodigoAsync(CodigoMicrosoft codigo, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var link = new HyperlinkButton { Content = codigo.Endereco.Host, NavigateUri = codigo.Endereco };
        var texto = new TextBlock { Text = codigo.Codigo, IsTextSelectionEnabled = true, FontSize = 22 };
        return await PerguntarAsync("Autorizar na Microsoft", Campos(Legenda("Abra o endereço e digite este código. Confirme a conta e as permissões no navegador."), link, texto,
            Legenda($"Válido até {codigo.Expira.LocalDateTime:HH:mm}.")), "Já autorizei", glifo: Glifos.Chave);
    }
}
