using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media.Imaging;
using MimeKit;
using Pmvni.Correio;
using Pmvni.Correio.Transporte;

namespace Pmvni.App;

public sealed partial class PaginaCorreio
{
    // O escopo escolhe o teclado. Os três ajustes explícitos preservam o que foi
    // digitado mesmo quando o Windows sugere ou corrige palavras em outros campos.
    static TextBox CampoDeConta(string id, string titulo, string valor = "", bool fixo = false,
        InputScopeNameValue escopo = InputScopeNameValue.EmailSmtpAddress)
    {
        var campo = new TextBox
        {
            Header = titulo, IsReadOnly = fixo, Text = valor,
            InputScope = new InputScope { Names = { new InputScopeName(escopo) } },
            CharacterCasing = CharacterCasing.Normal, IsSpellCheckEnabled = false, IsTextPredictionEnabled = false
        };
        AutomationProperties.SetAutomationId(campo, id);
        return campo;
    }

    async Task ContaAsync(Conta? atual)
    {
        if (!Ativa || XamlRoot == null) return;
        if (operacao != null) { Informar("Aguarde a operação em andamento."); return; }
        var modelo = atual ?? new Conta(Guid.NewGuid().ToString("N"), "", new("", 993, ""), new("", 465, ""));
        var email = CampoDeConta("EmailContaEndereco", "Endereço de e-mail", modelo.Endereco, atual != null);
        email.PlaceholderText = "seu.nome@dominio.gov.br";
        var nome = new TextBox { Header = "Nome exibido", Text = modelo.Nome };
        var imap = CampoDeConta("EmailContaServidorImap", "Servidor IMAP", modelo.Imap.Host, atual != null, InputScopeNameValue.Url);
        var usuario = CampoDeConta("EmailContaUsuarioImap", "Usuário IMAP", modelo.Imap.Usuario, atual != null);
        var smtp = CampoDeConta("EmailContaServidorSmtp", "Servidor SMTP", modelo.Smtp.Host, escopo: InputScopeNameValue.Url);
        var usuarioSmtp = CampoDeConta("EmailContaUsuarioSmtp", "Usuário SMTP", modelo.Smtp.Usuario);
        var pi = new NumberBox { Header = "Porta IMAP", Minimum = 1, Maximum = 65535, Value = modelo.Imap.Porta };
        var ps = new NumberBox { Header = "Porta SMTP", Minimum = 1, Maximum = 65535, Value = modelo.Smtp.Porta };
        var limite = new NumberBox { Header = "Tamanho máximo em MB (vazio usa o servidor)", Minimum = 1, Maximum = 2048,
            Value = modelo.LimiteBytes is { } bytes ? bytes / 1048576d : double.NaN };
        var tlsImap = Escolha("Segurança IMAP", ["TLS direto", "STARTTLS obrigatório"], (int)modelo.Imap.Tls);
        var tlsSmtp = Escolha("Segurança SMTP", ["TLS direto", "STARTTLS obrigatório"], (int)modelo.Smtp.Tls);
        string[] metodos = ["Senha", "Senha de aplicativo", "OAuth 2.0"];
        var metodo = Escolha("Autenticação IMAP", metodos, (int)modelo.Imap.Autenticacao);
        var metodoSmtp = Escolha("Autenticação SMTP", metodos, (int)modelo.Smtp.Autenticacao);
        var copia = Escolha("Quem salva em Enviados?", ["Verificar e pedir confirmação", "O provedor já salva", "O Editor deve salvar"], (int)modelo.Copia);
        var senha = new PasswordBox { Header = "Senha" };
        AutomationProperties.SetAutomationId(senha, "EmailContaSenha");
        var diferente = new CheckBox { Content = "Usar outra credencial no SMTP" };
        var senhaSmtp = new PasswordBox { Header = "Senha SMTP", Visibility = Visibility.Collapsed };
        AutomationProperties.SetAutomationId(senhaSmtp, "EmailContaSenhaSmtp");
        var cliente = CampoDeConta("EmailContaClienteOAuth", "ID do aplicativo OAuth registrado", escopo: InputScopeNameValue.AlphanumericHalfWidth);
        var renovar = new PasswordBox { Header = "Token de renovação autorizado (Google)" };
        var segredo = new PasswordBox { Header = "Segredo do aplicativo Google para desktop, se exigido" };
        var oauth = Campos(Legenda("Para renovar o acesso, use o ID do aplicativo registrado. Na Microsoft, autorize pelo código de dispositivo."),
            cliente, renovar);
        var acessoGmail = Escolha("Acesso ao Gmail", ["Entrar com o Google", "Senha de app do Google", "Configuração manual"]);
        AutomationProperties.SetAutomationId(acessoGmail, "EmailContaAcessoGmail");
        var clienteGoogle = CampoDeConta("EmailContaClienteGoogle", "ID do cliente Google para desktop",
            escopo: InputScopeNameValue.AlphanumericHalfWidth);
        clienteGoogle.PlaceholderText = "Usar o cadastro desta estação";
        var criarSenha = new HyperlinkButton { Content = "Criar senha de app no Google",
            NavigateUri = new Uri("https://myaccount.google.com/apppasswords"), Padding = MotorInterface.SemRecuo };
        var ajudaSenha = Campos(Legenda("Com a verificação em duas etapas ativa, gere uma senha de app de 16 caracteres. Não use a senha normal do Google."), criarSenha);
        var avancado = new Expander
        {
            Header = "Configurações avançadas", HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Content = Campos(acessoGmail, clienteGoogle, nome, metodo, metodoSmtp, diferente, senhaSmtp, oauth, segredo,
                imap, pi, tlsImap, usuario, smtp, ps, tlsSmtp, usuarioSmtp, copia, limite)
        };
        AutomationProperties.SetAutomationId(avancado, "EmailContaAvancado");
        var erro = new InfoBar { Severity = InfoBarSeverity.Error, Visibility = Visibility.Collapsed };
        AutomationProperties.SetAutomationId(erro, "EmailContaErro");
        var envelope = new Image
        {
            Width = 48, Height = 48, VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false,
            Source = new BitmapImage(new Uri("ms-appx:///Recursos/Acoes48/correio-adicionar-conta.png"))
        };
        AutomationProperties.SetAccessibilityView(envelope, AccessibilityView.Raw);
        var estado = Legenda("", true);
        AutomationProperties.SetAutomationId(estado, "EmailContaProvedor");
        AutomationProperties.SetLiveSetting(estado, AutomationLiveSetting.Polite);
        var detalhe = Legenda("");
        var definir = new HyperlinkButton { Content = "Definir servidores", HorizontalAlignment = HorizontalAlignment.Left,
            Padding = MotorInterface.SemRecuo, Visibility = Visibility.Collapsed };
        AutomationProperties.SetAutomationId(definir, "EmailContaDefinirServidores");
        AutomationProperties.SetHelpText(definir, "Abre as configurações avançadas e leva ao servidor IMAP ou SMTP.");
        definir.Click += (_, _) =>
        {
            avancado.IsExpanded = true;
            DispatcherQueue.TryEnqueue(() =>
            {
                if (!Ativa || !avancado.IsLoaded) return;
                var destino = string.IsNullOrWhiteSpace(imap.Text) && !imap.IsReadOnly ? imap : smtp;
                destino.Focus(FocusState.Programmatic);
                destino.StartBringIntoView();
            });
        };
        var descricao = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
        descricao.Children.Add(estado);
        descricao.Children.Add(detalhe);
        descricao.Children.Add(definir);
        var resumo = new Grid { ColumnSpacing = 12 };
        resumo.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        resumo.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        Grid.SetColumn(descricao, 1);
        resumo.Children.Add(envelope);
        resumo.Children.Add(descricao);
        var cartao = new Border { Style = VisualDialogos.Estilo("PmvniResumoFlutuante"), Child = resumo };
        var painel = Campos(cartao, erro, email, ajudaSenha, senha, avancado, Legenda(atual != null && central.Ativa(atual.Id)
            ? "Ao entrar, a nova credencial substituirá a anterior para este usuário do Windows."
            : "Ao entrar, a credencial ficará protegida para este usuário do Windows."));
        ContentDialog? dialogo = null;
        InfoBar? falhaAnterior = null;
        string? avisoAoVoltar = null;
        const string semCadastro = "O cadastro para acesso pelo Google não está disponível. Conecte este computador à rede da Prefeitura e tente novamente. Se o problema continuar, peça à TI para conferir o cadastro do Editor.";
        bool separarPorEscolha = false;
        bool ServidoresGoogle() => imap.Text.Trim().Equals("imap.gmail.com", StringComparison.OrdinalIgnoreCase) &&
            smtp.Text.Trim().Equals("smtp.gmail.com", StringComparison.OrdinalIgnoreCase);
        bool PeloNavegador() => ServidoresGoogle() && acessoGmail.SelectedIndex == 0;
        bool SenhaDeApp() => ServidoresGoogle() && acessoGmail.SelectedIndex == 1;
        void LimparCredenciais()
        {
            senha.Password = senhaSmtp.Password = renovar.Password = segredo.Password = "";
        }
        void MostrarProvedor()
        {
            bool valido = email.Text == modelo.Endereco && modelo.Endereco.Length > 0;
            bool manual = valido && (string.IsNullOrWhiteSpace(imap.Text) || string.IsNullOrWhiteSpace(smtp.Text));
            bool sugerido = atual == null && modelo.Imap.Host.Length > 0 && modelo.Imap.Host == imap.Text && modelo.Smtp.Host == smtp.Text;
            string titulo = !valido ? "Conecte seu e-mail" : manual ? "Configuração manual" :
                PeloNavegador() ? "Gmail" : sugerido ? "Servidores identificados" : "Servidores da conta";
            string explicacao = !valido ? "Digite seu endereço para identificar o provedor." : manual ? "" :
                PeloNavegador() ? "O Editor abrirá o Google no navegador padrão. Entre na sua conta, autorize o acesso ao Gmail e volte ao Editor." :
                imap.Text == smtp.Text ? $"IMAP e SMTP · {imap.Text}" : $"IMAP · {imap.Text}\nSMTP · {smtp.Text}";
            bool mudou = estado.Text != titulo;
            if (!mudou && detalhe.Text == explicacao) return;
            estado.Text = titulo;
            detalhe.Text = explicacao;
            detalhe.Visibility = Ver(!manual);
            definir.Visibility = Ver(manual);
            if (mudou) Movimento.Revelar(descricao, 0, 4, Ritmo.Faixa, .45f);
            if (mudou && estado.IsLoaded && AutomationPeer.ListenerExists(AutomationEvents.LiveRegionChanged))
                FrameworkElementAutomationPeer.CreatePeerForElement(estado)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
        }
        void Metodo()
        {
            bool google = ServidoresGoogle();
            bool guiado = PeloNavegador() || SenhaDeApp();
            if (acessoGmail.Visibility != Ver(google)) LimparCredenciais();
            acessoGmail.Visibility = Ver(google);
            clienteGoogle.Visibility = Ver(PeloNavegador());
            ajudaSenha.Visibility = Ver(SenhaDeApp());
            if (dialogo != null) dialogo.PrimaryButtonText = PeloNavegador() ? "Entrar com o Google" : "Entrar";
            metodo.Visibility = metodoSmtp.Visibility = diferente.Visibility = Ver(!guiado);
            bool distintos = metodo.SelectedIndex != metodoSmtp.SelectedIndex;
            bool separar = !guiado && (distintos || separarPorEscolha);
            diferente.IsEnabled = !distintos;
            diferente.IsChecked = separar;
            diferente.Content = distintos ? "Métodos diferentes exigem credenciais separadas" : "Usar outra credencial no SMTP";
            senhaSmtp.Visibility = Ver(separar);
            senha.Visibility = Ver(!PeloNavegador());
            senha.Header = SenhaDeApp() ? "Senha de app do Google" :
                (metodo.SelectedIndex == 2 ? "Token de acesso" : metodo.SelectedItem) + (separar ? " IMAP" : "");
            senhaSmtp.Header = (metodoSmtp.SelectedIndex == 2 ? "Token de acesso" : metodoSmtp.SelectedItem) + " SMTP";
            oauth.Visibility = Ver(!guiado && metodo.SelectedIndex == 2 && !separar);
            renovar.Visibility = Ver(google);
            segredo.Visibility = Ver(PeloNavegador() || google && oauth.Visibility == Visibility.Visible);
            MostrarProvedor();
        }
        acessoGmail.SelectionChanged += (_, _) =>
        {
            if (falhaAnterior != null) falhaAnterior.IsOpen = false;
            erro.IsOpen = false;
            erro.Visibility = Visibility.Collapsed;
            LimparCredenciais();
            Metodo();
        };
        diferente.Click += (_, _) => { separarPorEscolha = diferente.IsChecked == true; Metodo(); };
        metodo.SelectionChanged += (_, _) => { senha.Password = ""; Metodo(); };
        metodoSmtp.SelectionChanged += (_, _) => { senhaSmtp.Password = ""; Metodo(); };
        imap.TextChanged += (_, _) => Metodo();
        smtp.TextChanged += (_, _) => Metodo();
        Metodo();

        static bool EnderecoValido(string texto) => texto.Contains('@') && !texto.Any(char.IsControl) &&
            MailboxAddress.TryParse(texto, out var caixa) && caixa.Address == texto;
        void Sugerir()
        {
            string entrada = email.Text;
            if (atual != null || entrada == modelo.Endereco || !EnderecoValido(entrada)) return;
            var proxima = ContaProvedor.Sugerir(entrada) ??
                new Conta(modelo.Id, entrada, new("", 993, entrada), new("", 465, entrada));
            // Só acompanham a sugestão os campos ainda iguais à sugestão anterior.
            // O e-mail digitado nunca é reescrito pelo reconhecimento do provedor.
            if (usuario.Text == modelo.Imap.Usuario) usuario.Text = entrada;
            if (usuarioSmtp.Text == modelo.Smtp.Usuario) usuarioSmtp.Text = entrada;
            if (imap.Text == modelo.Imap.Host && smtp.Text == modelo.Smtp.Host)
            {
                if (modelo.Imap.Host.Length > 0 && (proxima.Imap.Host != modelo.Imap.Host || proxima.Smtp.Host != modelo.Smtp.Host))
                {
                    LimparCredenciais();
                    cliente.Text = "";
                }
                imap.Text = proxima.Imap.Host;
                smtp.Text = proxima.Smtp.Host;
                if (pi.Value == modelo.Imap.Porta) pi.Value = proxima.Imap.Porta;
                if (ps.Value == modelo.Smtp.Porta) ps.Value = proxima.Smtp.Porta;
                if (tlsImap.SelectedIndex == (int)modelo.Imap.Tls) tlsImap.SelectedIndex = (int)proxima.Imap.Tls;
                if (tlsSmtp.SelectedIndex == (int)modelo.Smtp.Tls) tlsSmtp.SelectedIndex = (int)proxima.Smtp.Tls;
                if (metodo.SelectedIndex == (int)modelo.Imap.Autenticacao) metodo.SelectedIndex = (int)proxima.Imap.Autenticacao;
                if (metodoSmtp.SelectedIndex == (int)modelo.Smtp.Autenticacao) metodoSmtp.SelectedIndex = (int)proxima.Smtp.Autenticacao;
                if (copia.SelectedIndex == (int)modelo.Copia) copia.SelectedIndex = (int)proxima.Copia;
            }
            modelo = proxima with { Id = modelo.Id, Endereco = entrada };
            Metodo();
        }
        email.TextChanged += (_, _) => { Sugerir(); MostrarProvedor(); };

        Conta? aprovada = null;
        bool RenovacaoAutomatica() => oauth.Visibility == Visibility.Visible && !string.IsNullOrWhiteSpace(cliente.Text);
        void Avisar(string texto, bool expandir = false, Control? campo = null)
        {
            if (expandir) avancado.IsExpanded = true;
            // O estilo geral recolhe as faixas de erro. As instruções para concluir
            // a autorização do Google precisam permanecer legíveis no formulário.
            erro.Severity = PeloNavegador() || SenhaDeApp() ? InfoBarSeverity.Warning : InfoBarSeverity.Error;
            AvisarCampo(erro, painel, campo, texto);
        }
        void Validar(ContentDialog sender, ContentDialogButtonClickEventArgs e)
        {
            e.Cancel = true;
            if (falhaAnterior != null) falhaAnterior.IsOpen = false;
            if (!EnderecoValido(email.Text)) { Avisar("Informe o endereço completo, sem espaços antes ou depois.", campo: email); return; }
            Sugerir();
            Metodo();
            static bool Porta(double n) => n is >= 1 and <= 65535 && Math.Truncate(n) == n;
            if (!Porta(pi.Value) || !Porta(ps.Value))
            { Avisar("Informe as portas IMAP e SMTP de 1 a 65535.", true, !Porta(pi.Value) ? pi : ps); return; }
            Autenticacao Escolhida(ComboBox campo) => PeloNavegador() ? Autenticacao.OAuth2 :
                SenhaDeApp() ? Autenticacao.SenhaDeAplicativo : (Autenticacao)campo.SelectedIndex;
            var conta = modelo with
            {
                Ativa = true, Nome = nome.Text.Trim(),
                Imap = new(imap.Text.Trim(), (int)pi.Value, usuario.Text, (Tls)tlsImap.SelectedIndex, Escolhida(metodo)),
                Smtp = new(smtp.Text.Trim(), (int)ps.Value, usuarioSmtp.Text, (Tls)tlsSmtp.SelectedIndex, Escolhida(metodoSmtp)),
                Copia = (CopiaEnviados)copia.SelectedIndex, LimiteBytes = double.IsFinite(limite.Value) ? (long)(limite.Value * 1048576) : null,
                Identidades = atual?.Identidades is { Length: > 0 } identidades ? identidades : [new(nome.Text.Trim(), modelo.Endereco)]
            };
            try { ContaProvedor.CredencialSmtp(conta); }
            catch (ArgumentException)
            {
                var vazio = new[] { imap, usuario, smtp, usuarioSmtp }.FirstOrDefault(c => !c.IsReadOnly && string.IsNullOrWhiteSpace(c.Text));
                Avisar("Confira os servidores IMAP e SMTP e os usuários nas configurações avançadas.", true, vazio);
                return;
            }
            if ((PeloNavegador() || SenhaDeApp()) && usuario.Text != usuarioSmtp.Text)
            { Avisar("Use o mesmo login do Gmail em IMAP e SMTP ou escolha Configuração manual.", true, usuarioSmtp); return; }
            if (SenhaDeApp())
            {
                if (OAuthCorreio.SenhaDeAppGoogle(senha.Password) is not { } limpa)
                { Avisar("Cole a senha de app de 16 caracteres gerada pelo Google.", campo: senha); return; }
                senha.Password = limpa;
            }
            else if (RenovacaoAutomatica())
            {
                if (!OAuthCorreio.Microsoft(conta) && !OAuthCorreio.Google(conta))
                { Avisar("Para estes servidores, retire o ID do aplicativo e informe um token de acesso.", true, cliente); return; }
                if (OAuthCorreio.Google(conta) && string.IsNullOrWhiteSpace(renovar.Password))
                { Avisar("Informe o token de renovação autorizado pelo Google.", true, renovar); return; }
            }
            else if (!PeloNavegador() && senha.Password.Length == 0)
            {
                if (metodo.SelectedIndex == 2) Avisar("Informe o token de acesso ou configure a autorização OAuth nas opções avançadas.", true, senha);
                else Avisar("Informe a senha da conta.", campo: senha);
                return;
            }
            else if (diferente.IsChecked == true && senhaSmtp.Password.Length == 0)
            { Avisar("Informe a credencial SMTP.", true, senhaSmtp); return; }
            else if (!PeloNavegador() && metodo.SelectedIndex != metodoSmtp.SelectedIndex && senha.Password == senhaSmtp.Password)
            { Avisar("Os métodos de autenticação são diferentes. Informe uma credencial para cada serviço.", true, senhaSmtp); return; }
            if (Autoteste.Ativo && !PeloNavegador()) { Avisar("O autoteste não conecta contas externas."); return; }
            aprovada = conta;
            e.Cancel = false;
        }

        // Cada tentativa recebe uma janela nova. Desligar o painel da árvore anterior
        // conserva os dados não sensíveis sem reabrir um ContentDialog já desmontado.
        async Task<bool> MostrarLoginAsync()
        {
            if (XamlRoot is not { } raiz) return false;
            var corpo = new StackPanel { Spacing = 10, MaxWidth = 540 };
            if (avisoAoVoltar != null)
            {
                falhaAnterior = new InfoBar { Severity = InfoBarSeverity.Warning, Message = avisoAoVoltar, IsOpen = true };
                AutomationProperties.SetLiveSetting(falhaAnterior, AutomationLiveSetting.Assertive);
                AutomationProperties.SetName(falhaAnterior, avisoAoVoltar);
                corpo.Children.Add(falhaAnterior);
                avisoAoVoltar = null;
            }
            corpo.Children.Add(painel);
            var novo = new ContentDialog
            {
                XamlRoot = raiz, Title = atual == null ? "Adicionar conta" : "Conectar conta",
                PrimaryButtonText = PeloNavegador() ? "Entrar com o Google" : "Entrar",
                CloseButtonText = "Cancelar", DefaultButton = ContentDialogButton.Primary,
                PrimaryButtonStyle = VisualDialogos.Estilo("PmvniBotaoPrimarioStyle"),
                Content = new ScrollViewer { Content = corpo, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                    MaxHeight = Math.Clamp(raiz.Size.Height - 255, 145, 540) }
            };
            AutomationProperties.SetAutomationId(novo, "EmailLogin");
            dialogo = novo;
            novo.PrimaryButtonClick += Validar;
            try { return await dialogos.MostrarAsync(novo, "") == ContentDialogResult.Primary; }
            finally
            {
                novo.PrimaryButtonClick -= Validar;
                corpo.Children.Clear();
                falhaAnterior = null;
                dialogo = null;
            }
        }

        try
        {
            // O envelope já identifica a ação no cartão, sem um segundo emblema no título.
            while (Ativa && await MostrarLoginAsync() && Ativa && aprovada is { } conta)
            {
                aprovada = null;
                erro.IsOpen = false;
                erro.Visibility = Visibility.Collapsed;
                bool revisar = false;
                await TrabalharAsync(async ct =>
                {
                    bool salvando = false, autorizando = false, cancelouCodigo = false;
                    string etapa = "confirmacao";
                    async Task<bool> AutorizarAsync(CodigoMicrosoft codigo, CancellationToken token)
                    {
                        cancelouCodigo = !await MostrarCodigoAsync(codigo, token);
                        return !cancelouCodigo;
                    }
                    try
                    {
                        bool separar = diferente.IsChecked == true;
                        bool confirmou = false;
                        if (!separar && ContaProvedor.CredencialSmtp(conta) == UsoCredencial.Confirmar)
                        {
                            confirmou = await ConfirmarAsync("Usar a mesma credencial nos dois serviços?",
                                $"Conta {conta.Endereco}\nIMAP · {conta.Imap.Usuario} em {conta.Imap.Host}, porta {conta.Imap.Porta}\n" +
                                $"SMTP · {conta.Smtp.Usuario} em {conta.Smtp.Host}, porta {conta.Smtp.Porta}\n\n" +
                                "Os usuários ou servidores diferem da configuração sugerida. Confira os destinos antes de continuar.", "Usar nos dois");
                            if (!confirmou) { avancado.IsExpanded = revisar = true; return; }
                        }
                        else if (atual != null && central.Ativa(atual.Id) && (atual.Imap != conta.Imap || atual.Smtp != conta.Smtp) &&
                            !await ConfirmarAsync("Alterar o acesso desta conta?",
                                $"IMAP · {conta.Imap.Host}, porta {conta.Imap.Porta}\nSMTP · {conta.Smtp.Host}, porta {conta.Smtp.Porta}\n\n" +
                                "Após a autenticação, estas configurações substituirão as anteriores.", "Alterar e entrar"))
                        { avancado.IsExpanded = revisar = true; return; }
                        ct.ThrowIfCancellationRequested();
                        autorizando = PeloNavegador() || RenovacaoAutomatica();
                        CadastroGoogle? cadastroGoogle = null;
                        if (PeloNavegador() || Autoteste.Ativo)
                        {
                            etapa = "cadastro";
                            Situacao.Text = "Preparando o acesso pelo Google…";
                            // O ensaio atravessa o fechamento e a reabertura reais do formulário.
                            // Nunca lê o cadastro da estação nem acessa o navegador ou a rede.
                            if (Autoteste.Ativo) await Task.Yield();
                            else cadastroGoogle = await CadastroGoogle.DaEstacaoAsync(clienteGoogle.Text, segredo.Password, ct);
                            ct.ThrowIfCancellationRequested();
                            if (cadastroGoogle == null)
                            {
                                if (!Autoteste.Ativo) RegistroErros.Aviso("correio.login.cadastro");
                                avisoAoVoltar = semCadastro;
                                return;
                            }
                        }
                        etapa = "autorizacao";
                        Situacao.Text = PeloNavegador() ? "Autorize o Gmail no navegador e volte ao Editor…" :
                            autorizando ? "Aguardando autorização do provedor…" : "Entrando na conta…";
                        Autorizacao acesso = cadastroGoogle is { } google
                            ? await OAuthCorreio.GoogleAsync(conta, google.Cliente, google.Segredo,
                                async url => await Windows.System.Launcher.LaunchUriAsync(url), ct)
                            : autorizando
                            ? OAuthCorreio.Microsoft(conta)
                                ? await OAuthCorreio.MicrosoftAsync(conta, cliente.Text.Trim(), AutorizarAsync, ct)
                                : await OAuthCorreio.RenovarAsync(conta, new(cliente.Text.Trim(), renovar.Password, default, segredo.Password), ct)
                            : ContaProvedor.AcessoManual(conta, senha.Password, separar ? senhaSmtp.Password : null, confirmou);
                        LimparCredenciais();
                        autorizando = false;
                        etapa = "imap-smtp";
                        Situacao.Text = "Verificando acesso ao IMAP e ao SMTP…";
                        await using (var testar = new CorreioMailKit(conta, (envio, _) => Task.FromResult(envio ? acesso.Smtp : acesso.Imap)))
                            await testar.TestarAsync(ct);
                        ct.ThrowIfCancellationRequested();
                        salvando = true;
                        etapa = "salvar";
                        Situacao.Text = "Salvando a conta…";
                        await central.SalvarContaAsync(conta, acesso, ct);
                    }
                    catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
                    catch (OperationCanceledException) when (cancelouCodigo) { return; }
                    catch (Exception ex)
                    {
                        RegistroErros.Gravar("correio.login." + etapa, ex);
                        avisoAoVoltar = etapa == "cadastro" ? semCadastro :
                            ErroDeLogin(ex, autorizando, salvando, PeloNavegador(), SenhaDeApp());
                        if (!salvando && !SenhaDeApp() && !PeloNavegador()) avancado.IsExpanded = true;
                        return;
                    }
                    finally { LimparCredenciais(); }
                    if (!Ativa) return;
                    consultadas.Remove(conta.Id);
                    navegacao.ContaId = conta.Id;
                    if (somenteAjustes) await AreaAsync(5);
                    else await EntradaAsync();
                    if (!Aviso.IsOpen) Informar("Conta conectada.", InfoBarSeverity.Success);
                });
                if (avisoAoVoltar == null && !revisar) break;
            }
        }
        catch (Exception ex) when (!Autoteste.Ativo)
        {
            RegistroErros.Gravar("correio.login.formulario", ex);
            if (Ativa) Informar("Não foi possível exibir a janela de acesso. Abra Contas e tente novamente.", InfoBarSeverity.Warning);
        }
        finally { LimparCredenciais(); }
    }

    // Não propagar respostas livres, endereços ou tokens do servidor para a interface.
    static string ErroDeLogin(Exception erro, bool autorizando, bool salvando, bool navegadorGoogle, bool senhaDeApp) => erro switch
    {
        _ when salvando => "O acesso foi aceito, mas não foi possível salvar a conta. Confira o acesso à pasta de dados e tente novamente.",
        UnauthorizedAccessException when navegadorGoogle && autorizando => "A autorização do Gmail não foi concluída. Confira a conta e as permissões no Google.",
        InvalidOperationException when navegadorGoogle && erro.Message == "Não foi possível abrir o navegador padrão." =>
            "Não foi possível abrir o navegador padrão. Confira a configuração do Windows.",
        TimeoutException or OperationCanceledException => "O servidor demorou para responder. Confira a conexão e tente novamente.",
        IOException or System.Net.Http.HttpRequestException or System.Net.Sockets.SocketException =>
            "Não foi possível alcançar o servidor. Confira a conexão, os endereços e as portas.",
        _ when autorizando && navegadorGoogle => "O Google não autorizou o acesso. Confira as permissões da conta ou solicite à TI a revisão do cadastro do Editor.",
        _ when autorizando => "O provedor não autorizou o acesso. Confira o cadastro do aplicativo e solicite uma nova autorização.",
        MailKit.Security.SslHandshakeException or System.Security.Authentication.AuthenticationException =>
            "Não foi possível estabelecer a conexão segura. Confira os servidores, as portas e os certificados.",
        InvalidOperationException when erro.Message is "Não foi possível validar o certificado ou estabelecer TLS com o servidor." or
            "A conexão segura com o servidor não foi estabelecida." =>
            "Não foi possível estabelecer a conexão segura. Confira os servidores, as portas e os certificados.",
        InvalidOperationException when erro.Message == "O servidor não anunciou suporte a OAuth 2.0." =>
            "O servidor não oferece OAuth 2.0. Confira o método de autenticação nas configurações avançadas.",
        _ when senhaDeApp => "Confira o endereço do Gmail e gere outra senha de app. Se a conta não permitir, escolha Entrar com o Google.",
        _ => "Não foi possível entrar. Confira o endereço, a credencial e o método de autenticação de IMAP e SMTP."
    };
}
