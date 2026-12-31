using Microsoft.UI.Xaml.Controls;
using Pmvni.Correio;
using Pmvni.Correio.Transporte;
using Pmvni.Revisao;
using System.Security.Cryptography;

namespace Pmvni.App;

public sealed partial class MainWindow
{
    static readonly HttpClient TransporteDrive = new(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false })
        { Timeout = TimeSpan.FromMinutes(10), MaxResponseContentBufferSize = 1024 * 1024 };
    static string PastaDriveLocal => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PMVNI", "ProjetosAutenticacao");
    static string ArquivoChave => Path.Combine(PastaDriveLocal, "publicacao.bin");
    static CofreCorreio CofreDrive() => new(Path.Combine(PastaDriveLocal, "Google"));
    sealed record ConexaoProjetos(Renovacao Renovacao, string Pasta)
    {
        public override string ToString() => "[Conexão privada]";
    }

    void MostrarEstadoDrive()
    {
        PaginaDeAjustes.EstadoDriveProjetos.Text = File.Exists(ArquivoChave)
            ? "QR configurado. As novas vias e os despachos ficam em Processos aprovados. O Drive atende às emissões anteriores."
            : "Configure a chave de publicação do QR. Para arquivar as vias, ative a conta institucional em E-mail.";
    }

    static byte[] ChavePublicacao()
    {
        if (!File.Exists(ArquivoChave)) throw new InvalidOperationException("Configure a chave do QR em Profissional e assinatura.");
        return ProtectedData.Unprotect(File.ReadAllBytes(ArquivoChave), null, DataProtectionScope.CurrentUser);
    }

    static async Task<DriveProjetos?> AbrirDriveAsync()
    {
        var cofre = CofreDrive();
        if (await cofre.LerAsync<ConexaoProjetos>("drive") is not { } dados) return null;
        var auth = await OAuthCorreio.RenovarDriveAsync(dados.Renovacao, default);
        var drive = new DriveProjetos(TransporteDrive, auth.Imap, dados.Pasta);
        await drive.ConferirPastaAsync();
        await cofre.GravarAsync("drive", dados with { Renovacao = auth.Renovar! });
        return drive;
    }

    async Task ConfigurarQrProjetosAsync()
    {
        var chave = new PasswordBox { Header = "Chave de publicação do QR",
            PlaceholderText = File.Exists(ArquivoChave) ? "Configurada neste computador" : "64 caracteres hexadecimais",
            MaxLength = 64 };
        var painel = new StackPanel { Spacing = 12 };
        painel.Children.Add(VisualDialogos.Texto("Os novos PDFs são arquivados em PROCESSOS na conta aprovacao.projetos@vendanova.es.gov.br. Use a conta cadastrada em Ajustes › E-mail."));
        painel.Children.Add(chave);
        painel.Children.Add(VisualDialogos.Texto("A chave é a mesma das emissões anteriores. O Google Drive só é necessário para atualizar as vias antigas."));
        var d = new ContentDialog { XamlRoot = Raiz.XamlRoot, Title = "Projetos aprovados e QR Code", Content = painel,
            PrimaryButtonText = "Salvar", SecondaryButtonText = "Drive anterior…", CloseButtonText = "Cancelar" };
        VisualDialogos.Preparar(d, Glifos.Chave);
        var escolha = await d.ShowAsync();
        if (escolha == ContentDialogResult.Secondary)
        {
            await ConfigurarDriveProjetosAsync();
            return;
        }
        if (escolha != ContentDialogResult.Primary || chave.Password.Length == 0) return;
        if (chave.Password.Length != 64 || !chave.Password.All(char.IsAsciiHexDigit))
            throw new ArgumentException("A chave do QR deve ter 64 caracteres hexadecimais.");
        Directory.CreateDirectory(PastaDriveLocal);
        var nova = Convert.FromHexString(chave.Password);
        try
        {
            await File.WriteAllBytesAsync(ArquivoChave, ProtectedData.Protect(nova, null, DataProtectionScope.CurrentUser));
        }
        finally { CryptographicOperations.ZeroMemory(nova); }
        MostrarEstadoDrive();
        MostrarMensagem(InfoBarSeverity.Success, "Projetos aprovados", "Chave do QR salva neste computador.");
    }

    async Task ConfigurarDriveProjetosAsync()
    {
        var cofre = CofreDrive();
        var configuracao = await cofre.LerAsync<ConexaoProjetos>("drive");
        var pastaLocal = Path.Combine(PastaDriveLocal, "pasta.txt");
        var pasta = new TextBox { Header = "Link ou ID da pasta privada", Text = configuracao?.Pasta ??
            (File.Exists(pastaLocal) ? File.ReadAllText(pastaLocal).Trim() : "") };
        var criar = new CheckBox { Content = "Criar pasta privada em Meu Drive para mover ao destino" };
        criar.Click += (_, _) => pasta.IsEnabled = criar.IsChecked != true;
        var outro = new CheckBox { Content = "Escolher outro cadastro OAuth de computador (.json)" };
        var painel = new StackPanel { Spacing = 12 };
        painel.Children.Add(VisualDialogos.Texto(DriveProjetos.Conta + "\nAutorize o Google no navegador. A senha não passa pelo Editor."));
        painel.Children.Add(pasta);
        painel.Children.Add(criar);
        painel.Children.Add(outro);
        var d = new ContentDialog { XamlRoot = Raiz.XamlRoot, Title = "Projetos aprovados no Drive", Content = painel,
            PrimaryButtonText = configuracao == null ? "Conectar" : "Reconectar",
            SecondaryButtonText = configuracao == null ? "" : "Desconectar", CloseButtonText = "Cancelar" };
        VisualDialogos.Preparar(d, Glifos.Chave);
        var escolha = await d.ShowAsync();
        if (escolha == ContentDialogResult.None) return;
        if (escolha == ContentDialogResult.Secondary)
        {
            cofre.Apagar("drive");
            MostrarEstadoDrive();
            return;
        }
        var id = pasta.Text.Trim();
        if (Uri.TryCreate(id, UriKind.Absolute, out var endereço) && endereço.Host == "drive.google.com")
            id = endereço.AbsolutePath.TrimEnd('/').Split('/').Last();
        if (criar.IsChecked != true && !System.Text.RegularExpressions.Regex.IsMatch(id, @"\A[A-Za-z0-9_-]{10,100}\z"))
            throw new ArgumentException("Informe o link ou o ID da pasta privada da Secretaria.");
        CadastroGoogle? app;
        if (outro.IsChecked == true)
        {
            var arquivo = await Perguntas.Atual.AbrirArquivoAsync(".json");
            if (arquivo == null) return;
            app = CadastroGoogle.Resolver("", "", null, arquivo, arquivo);
        }
        else app = await CadastroGoogle.DaEstacaoAsync("", "", default);
        if (app == null) throw new InvalidDataException("Escolha o JSON OAuth de computador da Secretaria.");
        MostrarMensagem(InfoBarSeverity.Informational, "Google Drive", "Conclua a autorização no navegador.");
        var auth = await OAuthCorreio.DriveAsync(app, async uri => await Windows.System.Launcher.LaunchUriAsync(uri), default);
        var drive = new DriveProjetos(TransporteDrive, auth.Imap, id);
        if (criar.IsChecked == true)
        {
            id = await drive.CriarPastaAsync();
            drive = new DriveProjetos(TransporteDrive, auth.Imap, id);
        }
        await drive.ConferirPastaAsync();
        await cofre.GravarAsync("drive", new ConexaoProjetos(auth.Renovar!, id));
        MostrarEstadoDrive();
        MostrarMensagem(InfoBarSeverity.Success, "Google Drive", criar.IsChecked == true
            ? "Pasta Documentos do Editor PMVNI criada em Meu Drive. Mova-a para a pasta privada de autenticação."
            : "Conta e pasta privada conferidas.");
    }

    async Task MostrarRegistroAsync(ViaConferida via)
    {
        var painel = new StackPanel { Spacing = 10 };
        painel.Children.Add(VisualDialogos.Texto("Registro confirmado. O QR permite consultar o código sem enviar o PDF." +
            "\n\nPara verificar a integridade da cópia digital e a assinatura, use o VALIDAR do ITI."));
        if (via.Dados is { } dados)
        {
            static string Informado(string valor) => valor.Length == 0 ? "Não informado" : valor;
            painel.Children.Add(VisualDialogos.Texto(
                $"Petição: {Informado(dados.Peticao)}\nProfissional: {Informado(dados.Profissional)}" +
                $"\nRequerente ou proprietário: {Informado(dados.Requerente)}" +
                $"\nData da aprovação: {dados.Data[8..]}/{dados.Data[5..7]}/{dados.Data[..4]}\nAprovado por: {Informado(dados.Aprovador)}"));
        }
        painel.Children.Add(new HyperlinkButton { NavigateUri = new Uri(via.Url), Content = "Consultar o registro do QR" });
        painel.Children.Add(new HyperlinkButton { NavigateUri = new Uri("https://validar.iti.gov.br/"), Content = "Abrir o VALIDAR do ITI" });
        var d = new ContentDialog { XamlRoot = Raiz.XamlRoot, Title = "Registro atualizado", Content = painel, CloseButtonText = "Fechar" };
        VisualDialogos.Preparar(d, Glifos.Conferir);
        await d.ShowAsync();
    }

    async Task AcaoDriveAsync(Func<Task> acao)
    {
        try { await acao(); }
        catch (Exception erro) when (erro is not OutOfMemoryException)
        {
            RegistroErros.Gravar("aprovacao.drive", erro);
            FalhaDeAprovacao("Não foi possível concluir a operação de projetos aprovados", Erro(erro));
        }
    }

    async Task AtualizarViaAsync()
    {
        var arquivo = await Perguntas.Atual.AbrirArquivoAsync(".pdf");
        if (arquivo == null) return;
        var chave = ChavePublicacao();
        try
        {
            var bytes = await File.ReadAllBytesAsync(arquivo);
            if (await RetomarRegistroDespachoAsync(bytes, chave)) return;
            if (await Task.Run(() => QrDoDespacho.TemQrDespacho(bytes)))
                throw new InvalidDataException("Este PDF é um despacho com QR sem pendência local nesta estação. Se ele foi emitido em outro computador, conclua o registro por lá ou consulte o código pelo QR.");
            var via = await Task.Run(() => AutenticidadeProjeto.Conferir(bytes, chave));
            if (RegistroProjeto.UsaImap(via.Id) && via.Assinaturas != 1)
                throw new InvalidDataException("Selecione o PDF original emitido pelo Editor.");
            var resumo = "O código de consulta do QR será mantido.";
            if (via.Dados != null)
                resumo += "\n\nQuem tiver o QR poderá consultar os dados da aprovação e os nomes informados. O PDF ficará privado.";
            var imap = RegistroProjeto.UsaImap(via.Id);
            var titulo = imap ? "Arquivar no e-mail institucional e registrar o QR?" : "Atualizar a emissão anterior no Drive privado?";
            if (!await Perguntas.Atual.ConfirmarAsync(titulo,
                $"{Path.GetFileName(arquivo)} · {resumo}", "Arquivar e registrar", "Cancelar")) return;
            if (imap)
            {
                var conta = await AbrirContaProjetosAsync();
                await MostrarRegistroAsync(await RegistroProjeto.ArquivarImapAsync(TransporteDrive, bytes, chave,
                    (conferida, nome, pdf, ct) => GuardarPranchaAsync(conta, conferida, nome, pdf, arquivo, ct),
                    vidaCorreio.Token));
                return;
            }
            var drive = await AbrirDriveAsync() ?? throw new InvalidOperationException("Para esta emissão anterior, conecte o Drive em Configurar QR › Drive anterior.");
            await MostrarRegistroAsync(await drive.PublicarAsync(bytes, chave));
        }
        finally { CryptographicOperations.ZeroMemory(chave); }
    }

    async Task AnexosPrivadosAsync(DriveProjetos drive)
    {
        var itens = await Perguntas.Atual.AbrirArquivosAsync();
        if (itens is not { Count: > 0 }) return;
        if (!await Perguntas.Atual.ConfirmarAsync("Enviar ao Drive da Secretaria?",
            "Apenas cópias privadas, sem registro do QR.\n" + string.Join("\n", itens.Select(Path.GetFileName)), "Enviar", "Cancelar")) return;
        foreach (var item in itens) await drive.AnexarAsync(item);
        MostrarMensagem(InfoBarSeverity.Success, "Google Drive", $"{itens.Count} arquivo(s) privado(s) conferidos.");
    }
}
