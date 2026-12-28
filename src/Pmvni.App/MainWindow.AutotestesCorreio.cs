using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Pmvni.Correio;
using Pmvni.Composicao.Web;

namespace Pmvni.App;

public sealed partial class MainWindow
{
    async Task<PaginaCorreio> AguardarPaginaAsync()
    {
        if (!Autoteste.Ativo || aberturaEmail == null) throw new InvalidOperationException("O e-mail não iniciou no autoteste.");
        await aberturaEmail.WaitAsync(TimeSpan.FromSeconds(40));
        Raiz.UpdateLayout();
        return paginaEmail ?? throw new InvalidOperationException("O e-mail não montou a página nativa.");
    }

    async Task ConferirComandosDoCorreioAsync()
    {
        await MudarModuloAsync(Modulo.Correio);
        var pagina = await AguardarPaginaAsync();
        if (pagina.FindName("Lista") is not ListView || pagina.FindName("Historico") is not ListView ||
            pagina.FindName("Abas") is not TabView { TabItems.Count: >= 1 } ||
            pagina.FindName("Entrada") is not TabViewItem { IsClosable: false } ||
            AreaDeLeituraCorreio.Children.Single() != pagina)
            throw new InvalidOperationException("Lista, conversa, aba fixa ou contêiner do e-mail não disponível.");
        var comandos = Faixas.Comandos(PaginaCorreio.FaixaEmail()).Where(c => c.Id.StartsWith("correio.", StringComparison.Ordinal)).ToArray();
        if (comandos.Length < 36 || comandos.Any(c => !manipuladores.ContainsKey(c.Id)) ||
            pagina.Habilitado(ComandosApp.CorreioExcluir) || pagina.Habilitado(ComandosApp.CorreioResponder))
            throw new InvalidOperationException("A faixa não corresponde aos comandos e à seleção inicial.");
        var central = await CentralAsync();
        if (central.Opcoes.Contas.Length == 0)
        {
            if (pagina.Categoria != "inicio" || pagina.Habilitado(ComandosApp.CorreioNovo) ||
                pagina.Habilitado(ComandosApp.CorreioAtualizar) || !pagina.Habilitado("correio.contas") ||
                !NosDe(pagina).OfType<TelaInicial>().Any(t => t.RotulosDasAcoes.Contains("Adicionar conta")))
                throw new InvalidOperationException("Instalação limpa sem acesso aos ajustes de conta.");
            await ConferirLoginCorreioAsync(pagina);
            await pagina.ExecutarAsync("correio.contas");
            if (pagina.FindName("Auxiliar") is not Grid { Children.Count: 1, Visibility: Visibility.Visible })
                throw new InvalidOperationException("A abertura de Contas sobrepôs painéis.");
        }
    }

    async Task<ContentDialog> AguardarLoginCorreioAsync()
    {
        // O popup pode aparecer antes de o WinUI montar os campos do formulário.
        ContentDialog? login = null;
        for (var i = 0; i < 80; i++)
        {
            await Task.Delay(50);
            login = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetOpenPopupsForXamlRoot(Raiz.XamlRoot)
                .Select(p => p.Child).OfType<ContentDialog>()
                .FirstOrDefault(d => AutomationProperties.GetAutomationId(d) == "EmailLogin");
            if (login is not { IsLoaded: true }) continue;
            if (NosDe(login).OfType<TextBox>().Any(t => t.IsLoaded && AutomationProperties.GetAutomationId(t) == "EmailContaEndereco") &&
                NosDe(login).OfType<TextBlock>().Any(t => t.IsLoaded && AutomationProperties.GetAutomationId(t) == "EmailContaProvedor") &&
                NosDe(login).OfType<Button>().Any(b => b.IsLoaded && b.Name == "PrimaryButton")) return login;
        }
        login?.Hide();
        throw new InvalidOperationException(login == null ? "O login do e-mail não abriu." : "Os campos de login do e-mail não carregaram.");
    }

    async Task ConferirLoginCorreioAsync(PaginaCorreio pagina)
    {
        var raiz = Environment.GetEnvironmentVariable(PastaDados.VariavelAmbiente)!;
        var fotos = Path.Combine(raiz, "acesso-visual");
        var capturar = Autoteste.Ativo && File.Exists(Path.Combine(raiz, "capturar-janela"));
        if (capturar)
        {
            Directory.CreateDirectory(fotos);
            await Task.Delay(430);
            await CapturaXaml.CapturarXamlAsync(Raiz, Path.Combine(fotos, "inicio.png"));
        }
        var abertura = pagina.ExecutarAsync("correio.adicionarConta");
        var dialogo = await AguardarLoginCorreioAsync();
        try
        {
            var estado = NosDe(dialogo).OfType<TextBlock>()
                .Single(t => AutomationProperties.GetAutomationId(t) == "EmailContaProvedor");
            if (estado.Text != "Conecte seu e-mail") throw new InvalidOperationException("Login sem orientação inicial.");
            if (capturar)
            {
                await Task.Delay(350);
                var caixa = NosDe(dialogo).OfType<Border>().First(b => b.Name == "BackgroundElement");
                await CapturaXaml.CapturarXamlAsync(caixa, Path.Combine(fotos, "login-inicial.png"));
            }
            var endereco = NosDe(dialogo).OfType<TextBox>()
                .Single(t => AutomationProperties.GetAutomationId(t) == "EmailContaEndereco");
            const string entrada = "MiXeD.Nome+PMVNI@laboratorio.invalid";
            foreach (var c in entrada) endereco.Text += c;
            if (dialogo.PrimaryButtonText != "Entrar" || endereco.IsTextPredictionEnabled ||
                endereco.IsSpellCheckEnabled || endereco.CharacterCasing != CharacterCasing.Normal)
                throw new InvalidOperationException("A entrada de endereço pode alterar o texto digitado.");
            if (capturar)
            {
                await Task.Delay(430);
                var fundo = NosDe(dialogo).OfType<Border>().First(b => b.Name == "BackgroundElement");
                await CapturaXaml.CapturarXamlAsync(fundo, Path.Combine(fotos, "login.png"));
            }
            var definir = NosDe(dialogo).OfType<HyperlinkButton>()
                .Single(b => AutomationProperties.GetAutomationId(b) == "EmailContaDefinirServidores");
            // TextChanged é despachado após a digitação. Não dependa da pausa
            // para fotografia, que só existe nos ensaios visuais opcionais.
            for (int i = 0; i < 60 && definir.Visibility != Visibility.Visible; i++)
                await Task.Delay(25);
            if (estado.Text != "Configuração manual" || definir.Visibility != Visibility.Visible)
                throw new InvalidOperationException("O login não orientou a configuração do provedor desconhecido.");
            ((IInvokeProvider)new HyperlinkButtonAutomationPeer(definir)).Invoke();
            await Task.Delay(200);
            if (!NosDe(dialogo).OfType<Expander>().Any(e => e.IsExpanded))
                throw new InvalidOperationException("O atalho de servidores não abriu as configurações avançadas.");
            var entrar = NosDe(dialogo).OfType<Button>().First(b => b.Name == "PrimaryButton");
            ((IInvokeProvider)new ButtonAutomationPeer(entrar)).Invoke();
            await Task.Delay(180);
            if (abertura.IsCompleted || endereco.Text != entrada ||
                !NosDe(dialogo).OfType<InfoBar>().Any(b => b.IsOpen && b.Severity == InfoBarSeverity.Error && b.Visibility == Visibility.Collapsed))
                throw new InvalidOperationException("A validação do login modificou o endereço ou fechou o diálogo.");
            // O ensaio simula uma estação sem cadastro e nunca abre o navegador.
            endereco.Text = "teste-ficticio@gmail.com";
            var gmail = NosDe(dialogo).OfType<ComboBox>().Single(c => AutomationProperties.GetAutomationId(c) == "EmailContaAcessoGmail");
            for (int i = 0; i < 60 && gmail.Visibility != Visibility.Visible; i++) await Task.Delay(25);
            var senha = NosDe(dialogo).OfType<PasswordBox>().Single(c => AutomationProperties.GetAutomationId(c) == "EmailContaSenha");
            if (gmail.Visibility != Visibility.Visible || gmail.SelectedIndex != 0 || estado.Text != "Gmail" ||
                dialogo.PrimaryButtonText != "Entrar com o Google" || senha.Visibility != Visibility.Collapsed)
                throw new InvalidOperationException("O Gmail não inicia pelo navegador.");
            var avancado = NosDe(dialogo).OfType<Expander>().Single(c => AutomationProperties.GetAutomationId(c) == "EmailContaAvancado");
            if (!NosDe(avancado).OfType<TextBox>().Any(c => AutomationProperties.GetAutomationId(c) == "EmailContaClienteGoogle"))
                throw new InvalidOperationException("O cadastro do aplicativo Google deve ficar nas opções avançadas.");
            dialogo = await ConferirRetornoDoGmailAsync(dialogo, endereco, abertura);
            gmail.SelectedIndex = 1;
            if (senha.Visibility != Visibility.Visible || !Equals(senha.Header, "Senha de app do Google"))
                throw new InvalidOperationException("O Gmail não ofereceu a senha de app no formulário.");
            senha.Password = "ficticia";
            gmail.SelectedIndex = 0;
            if (dialogo.PrimaryButtonText != "Entrar com o Google" || senha.Visibility != Visibility.Collapsed || senha.Password.Length != 0)
                throw new InvalidOperationException("A autorização no navegador não isolou a senha de app.");
        }
        finally
        {
            dialogo.Hide();
            await abertura.WaitAsync(TimeSpan.FromSeconds(5));
        }
    }

    async Task<ContentDialog> ConferirRetornoDoGmailAsync(ContentDialog dialogo, TextBox endereco, Task? abertura = null)
    {
        try
        {
            // A autorização falha depois de fechar a janela, como ocorre em uma estação
            // sem o cadastro local e sem acesso ao servidor. Conferir também a nova tentativa.
            for (int tentativa = 0; tentativa < 2; tentativa++)
            {
                var anterior = dialogo;
                var conectar = NosDe(anterior).OfType<Button>().First(b => b.Name == "PrimaryButton");
                ((IInvokeProvider)new ButtonAutomationPeer(conectar)).Invoke();
                for (int i = 0; i < 100 && abertura?.IsCompleted != true; i++)
                {
                    await Task.Delay(50);
                    var aberto = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetOpenPopupsForXamlRoot(Raiz.XamlRoot)
                        .Select(p => p.Child).OfType<ContentDialog>().FirstOrDefault(d => d != anterior &&
                            AutomationProperties.GetAutomationId(d) == "EmailLogin");
                    if (aberto == null) continue;
                    dialogo = aberto;
                    if (NosDe(aberto).OfType<Button>().Any(b => b.Name == "PrimaryButton" && b.IsLoaded && b.IsEnabled) &&
                        NosDe(aberto).OfType<InfoBar>().Any(b => b.IsOpen && b.Visibility == Visibility.Visible &&
                            b.Message?.Contains("acesso pelo Google") == true)) break;
                }
                if (abertura?.IsCompleted == true || dialogo == anterior || !NosDe(dialogo).Contains(endereco) ||
                    endereco.Text != "teste-ficticio@gmail.com" || dialogo.PrimaryButtonText != "Entrar com o Google" ||
                    !NosDe(dialogo).OfType<InfoBar>().Any(b => b.IsOpen && b.Visibility == Visibility.Visible &&
                        b.Message?.Contains("acesso pelo Google") == true))
                    throw new InvalidOperationException("O Gmail não reabriu o formulário com a conta e o aviso de cadastro.");
            }
            return dialogo;
        }
        catch
        {
            dialogo.Hide();
            throw;
        }
    }

    async Task ConferirReconexaoImportadaAsync(PaginaCorreio pagina, CentralCorreio central)
    {
        if (!Autoteste.Ativo || string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(PastaDados.VariavelAmbiente)) ||
            central.Opcoes.Contas.Length > 0) return;
        const string email = "teste-ficticio@gmail.com";
        var importada = new Conta("perfil-ensaio-gmail", email,
            new("imap.gmail.com", 993, email, Tls.Direto, Autenticacao.OAuth2),
            new("smtp.gmail.com", 465, email, Tls.Direto, Autenticacao.OAuth2))
            { Ativa = false, Identidades = [new("Ensaio", email)] };
        await central.AlterarAsync(p => p with { Contas = [importada] });
        try
        {
            await pagina.ExecutarAsync("correio.contas");
            pagina.UpdateLayout();
            var conectar = NosDe(pagina).OfType<Button>().Single(b =>
                AutomationProperties.GetName(b) == "Conectar conta · " + email);
            ((IInvokeProvider)new ButtonAutomationPeer(conectar)).Invoke();
            var dialogo = await AguardarLoginCorreioAsync();
            try
            {
                var endereco = NosDe(dialogo).OfType<TextBox>().Single(t => AutomationProperties.GetAutomationId(t) == "EmailContaEndereco");
                if (!endereco.IsReadOnly || endereco.Text != email || dialogo.PrimaryButtonText != "Entrar com o Google")
                    throw new InvalidOperationException("A reconexão da conta importada não iniciou pelo Google.");
                dialogo = await ConferirRetornoDoGmailAsync(dialogo, endereco);
                if (!endereco.IsReadOnly || central.Ativa(importada.Id) || central.Opcoes.Contas.Single() != importada)
                    throw new InvalidOperationException("A tentativa sem cadastro alterou a conta importada.");
            }
            finally { dialogo.Hide(); }
        }
        finally
        {
            await central.AlterarAsync(p => p with { Contas = p.Contas.Where(c => c.Id != importada.Id).ToArray() });
        }
    }

    async Task ConferirBuscaCorreioAsync()
    {
        if (paginaEmail?.FindName("Lista") is ListView lista) lista.Focus(FocusState.Keyboard);
        var comando = Atalhos.Comando("Ctrl+K", Modulo.Correio) ?? throw new InvalidOperationException("Ctrl+K ausente.");
        await ExecutarComandoAsync(comando);
        if (PesquisaCorreio.Visibility != Visibility.Visible)
            throw new InvalidOperationException("Ctrl+K não abriu a busca do e-mail.");
        TermoDeBuscaCorreio.Text = "de:ana tem:anexo etiqueta:Urgente";
        AjustarBuscaDoCorreio(204);
        if (PesquisaCorreio.Visibility != Visibility.Visible || PesquisaCorreio.Width > 204 ||
            Pesquisa.Interpretar(TermoDeBuscaCorreio.Text) is not { Remota.De: "ana", Anexos: true, Etiqueta: "Urgente" })
            throw new InvalidOperationException("Filtro composto ou dimensão de busca incorreta.");
        FecharBuscaDoCorreio();
        AjustarBuscaDoCorreio(Faixa.ActualWidth);
        if (TermoDeBuscaCorreio.Text.Length > 0 || PesquisaCorreio.Visibility != Visibility.Visible)
            throw new InvalidOperationException("Ao limpar a pesquisa o campo permanente sumiu.");
    }

    async Task ConferirArranqueDoCorreioAsync()
    {
        var voltar = moduloAtual == Modulo.Correio ? Modulo.Relatorios : moduloAtual;
        await IrParaCategoriaAsync(CategoriasAjustes.Correio);
        var ajustesEmail = await AguardarPaginaAsync();
        if (PaginaDeAjustes.AreaPreferenciasCorreio.Children.Single() != ajustesEmail ||
            ajustesEmail.Categoria != "settings" || AreaDeLeituraCorreio.Children.Count != 0)
            throw new InvalidOperationException("Os ajustes do e-mail precisam funcionar mesmo antes de entrar no módulo.");
        var servico = await CentralAsync();
        await ConferirReconexaoImportadaAsync(ajustesEmail, servico);
        await MudarModuloAsync(Modulo.Correio);
        var painel = await AguardarPaginaAsync();
        if (ReferenceEquals(painel, ajustesEmail) || !ReferenceEquals(servico, await CentralAsync()) ||
            PainelDoCorreio.Visibility != Visibility.Visible || PaginaDeAjustes.AreaPreferenciasCorreio.Children.Count > 0)
            throw new InvalidOperationException("A troca de área não preservou a sessão única do e-mail.");
        if (servico.Opcoes.Contas.Length > 0 && painel.FindName("Lista") is not ListView { Items.Count: > 0 })
            throw new InvalidOperationException("A caixa de laboratório não apresentou mensagens.");
        var material = SystemBackdrop;
        await MudarModuloAsync(voltar);
        if (!ReferenceEquals(SystemBackdrop, material) || material is not Microsoft.UI.Xaml.Media.MicaBackdrop)
            throw new InvalidOperationException("O fundo da janela foi recriado ou não voltou ao material do módulo anterior.");
        if (paginaEmail != null || AreaDeLeituraCorreio.Children.Count != 0 || PainelDoCorreio.Visibility != Visibility.Collapsed)
            throw new InvalidOperationException("Controles de leitura retidos depois de sair do módulo.");
    }
}
