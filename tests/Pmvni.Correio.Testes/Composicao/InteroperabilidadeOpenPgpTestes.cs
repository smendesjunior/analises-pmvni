using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using MimeKit;
using Pmvni.Correio.Composicao;

namespace Pmvni.Correio.Testes.Composicao;

/// <summary>GnuPG independente só no teste, com diretório e senhas efêmeros. Sem perfil nem servidores de chaves.</summary>
public sealed class GnuPgSintetico : IAsyncLifetime
{
    internal const string Autor = "editor@editor.invalid";
    internal const string Destino = "equipe@laboratorio.invalid";
    internal static readonly string Bin = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Git", "usr", "bin");
    internal static bool Disponivel => OperatingSystem.IsWindows() && Path.IsPathFullyQualified(Bin)
        && File.Exists(Path.Combine(Bin, "gpg.exe")) && File.Exists(Path.Combine(Bin, "gpgconf.exe"));
    readonly string pasta = Path.Combine(Path.GetTempPath(), "PGP-" + Guid.NewGuid().ToString("N")[..16]);
    readonly string senha = "Cópia sintética · " + Convert.ToHexString(RandomNumberGenerator.GetBytes(24));
    internal string Impressao { get; private set; } = "";
    internal byte[] Privada { get; private set; } = [];
    internal byte[] AnteriorSemSubchave { get; private set; } = [];
    internal byte[] Publica { get; private set; } = [];
    internal byte[] Outra { get; private set; } = [];
    internal byte[] OutraPrivada { get; private set; } = [];
    internal string OutraImpressao { get; private set; } = "";
    internal string Senha => senha;
    internal string Arquivo(string nome) => Path.Combine(pasta, nome);

    public async Task InitializeAsync()
    {
        if (!OperatingSystem.IsWindows() || !Disponivel) return;
        CofreCorreio.PastaPrivada(pasta);
        var home = await ExecutarAsync(["--list-dirs", "homedir"], configuracao: true);
        Assert.Equal(Path.GetFileName(pasta), Encoding.UTF8.GetString(home).Trim().Split('/').Last());
        Impressao = await CriarAsync(Autor);
        Privada = await ExecutarAsync(["--armor", "--export-secret-keys", Impressao], comSenha: true);
        Publica = await ExecutarAsync(["--armor", "--export", Impressao]);
        OutraImpressao = await CriarAsync(Destino, curva: true);
        Outra = await ExecutarAsync(["--armor", "--export", OutraImpressao]);
        OutraPrivada = await ExecutarAsync(["--armor", "--export-secret-keys", OutraImpressao], comSenha: true);
    }

    async Task<string> CriarAsync(string endereco, bool curva = false)
    {
        await ExecutarAsync(["--quick-generate-key", $"Ensaio <{endereco}>", curva ? "ed25519" : "rsa3072", "sign", "2d"], comSenha: true);
        var lista = await ExecutarAsync(["--with-colons", "--list-keys", endereco]);
        string id = Encoding.UTF8.GetString(lista).Split('\n').First(l => l.StartsWith("fpr:")).Split(':')[9];
        if (!curva) AnteriorSemSubchave = await ExecutarAsync(["--armor", "--export-secret-keys", id], comSenha: true);
        await ExecutarAsync(["--quick-add-key", id, curva ? "cv25519" : "rsa3072", "encr", "2d"], comSenha: true);
        return id;
    }

    internal async Task<byte[]> ExecutarAsync(string[] args, bool comSenha = false, bool configuracao = false)
    {
        string home = "/" + char.ToLowerInvariant(pasta[0]) + pasta[2..].Replace('\\', '/');
        var inicio = new ProcessStartInfo(Path.Combine(Bin, configuracao ? "gpgconf.exe" : "gpg.exe"))
        {
            UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = pasta,
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
            StandardInputEncoding = new UTF8Encoding(false)
        };
        inicio.Environment["GNUPGHOME"] = home;
        inicio.Environment["HOME"] = home;
        if (!configuracao) inicio.ArgumentList.Add("--no-options");
        inicio.ArgumentList.Add("--homedir");
        inicio.ArgumentList.Add(home);
        if (!configuracao)
        {
            foreach (string a in new[] { "--batch", "--no-tty", "--no-auto-key-retrieve", "--auto-key-locate", "local", "--disable-dirmngr" })
                inicio.ArgumentList.Add(a);
            if (comSenha)
                foreach (string a in new[] { "--pinentry-mode", "loopback", "--passphrase-fd", "0" }) inicio.ArgumentList.Add(a);
        }
        foreach (string a in args) inicio.ArgumentList.Add(a);
        using var processo = Process.Start(inicio)!;
        var erro = processo.StandardError.ReadToEndAsync();
        using var dados = new MemoryStream();
        var leitura = processo.StandardOutput.BaseStream.CopyToAsync(dados);
        if (comSenha) await processo.StandardInput.WriteAsync(senha + "\n");
        processo.StandardInput.Close();
        using var limite = new CancellationTokenSource(TimeSpan.FromSeconds(80));
        try { await processo.WaitForExitAsync(limite.Token); }
        catch (OperationCanceledException) { if (!processo.HasExited) processo.Kill(entireProcessTree: true); throw; }
        await leitura.WaitAsync(limite.Token);
        Assert.True(processo.ExitCode == 0, await erro.WaitAsync(limite.Token));
        return dados.ToArray();
    }

    public async Task DisposeAsync()
    {
        if (!Directory.Exists(pasta)) return;
        CryptographicOperations.ZeroMemory(Privada);
        CryptographicOperations.ZeroMemory(AnteriorSemSubchave);
        CryptographicOperations.ZeroMemory(OutraPrivada);
        await ExecutarAsync(["--kill", "gpg-agent"], configuracao: true);
        for (int i = 0; ; i++)
        {
            try { Directory.Delete(pasta, true); break; }
            catch (IOException) when (i < 10) { await Task.Delay(120); }
        }
    }
}

public sealed class InteroperabilidadeOpenPgpTestes(GnuPgSintetico gpg) : IClassFixture<GnuPgSintetico>
{
    sealed class ComGnuPgAttribute : FactAttribute
    {
        public ComGnuPgAttribute()
        {
            if (!GnuPgSintetico.Disponivel) Skip = "O teste independente requer o GnuPG do Git para Windows.";
        }
    }

    static async Task<ChaveOpenPgp> ImportarAsync(ChavesOpenPgp chaves, byte[] dados, string endereco, bool privada)
    {
        using var entrada = new MemoryStream(dados, false);
        var chave = await chaves.ExaminarAsync(entrada, endereco, privada, default);
        await chaves.ImportarAsync(entrada, chave, default);
        return chave;
    }

    static MimeMessage Mensagem()
    {
        var mime = new MimeMessage { Subject = "Prova protegida" };
        mime.From.Add(new MailboxAddress("Editor", GnuPgSintetico.Autor));
        mime.To.Add(new MailboxAddress("Equipe", GnuPgSintetico.Destino));
        var corpo = new BodyBuilder { TextBody = "Resumo sigiloso à equipe.\nCópia sintética." };
        corpo.Attachments.Add("exemplo.png", LaboratorioComposicao.Pixel, new ContentType("image", "png"));
        mime.Body = corpo.ToMessageBody();
        return mime;
    }

    async Task<SegurancaIdentidade> ConfigurarAsync(CofreCorreio cofre, bool comContato = true)
    {
        var chaves = new ChavesOpenPgp(cofre, "interno");
        var chave = await ImportarAsync(chaves, gpg.Privada, GnuPgSintetico.Autor, true);
        if (comContato) await ImportarAsync(chaves, gpg.Outra, GnuPgSintetico.Destino, false);
        return new("interno", GnuPgSintetico.Autor, true, true, "", "", "", false, false)
            { ImpressaoOpenPgp = chave.Impressao };
    }

    static void ConferirCorpo(MimeMessage mensagem)
    {
        Assert.Contains("Resumo sigiloso à equipe.", mensagem.TextBody);
        using var dados = new MemoryStream();
        var parte = Assert.Single(mensagem.Attachments.OfType<MimePart>());
        Assert.Equal("exemplo.png", parte.FileName);
        parte.Content!.DecodeTo(dados);
        Assert.Equal(LaboratorioComposicao.Pixel, dados.ToArray());
    }

    static MimeMessage Reabrir(MimeMessage mensagem)
    {
        using var arquivo = new MemoryStream();
        var opcoes = FormatOptions.Default.Clone();
        opcoes.NewLineFormat = NewLineFormat.Dos;
        mensagem.WriteTo(opcoes, arquivo);
        arquivo.Position = 0;
        return MimeMessage.Load(arquivo);
    }

    Task<string?> Autorizar(RevisaoOpenPgp r, CancellationToken ct)
    {
        Assert.Equal(gpg.Impressao, r.Minha.Impressao);
        if (r.Cifrar) Assert.Equal(GnuPgSintetico.Destino, Assert.Single(r.Destinatarios).Endereco);
        return Task.FromResult<string?>(r.Assinar || r.Abrir ? gpg.Senha : "");
    }

    [ComGnuPg]
    public async Task AssinarCriptografarEAbrirPreservaAnexoEExigeAutorizacao()
    {
        using var lab = new LaboratorioComposicao();
        var seg = await ConfigurarAsync(lab.Cofre);
        foreach (var (assinar, criptografar) in new[] { (true, false), (false, true), (true, true) })
        {
            using var original = Mensagem();
            await OpenPgpMime.PrepararAsync(lab.Cofre, seg, original, assinar, criptografar, false, Autorizar, default);
            using var recebido = Reabrir(original);
            Assert.True(recebido.Body!.ContentType.IsMimeType("multipart", criptografar ? "encrypted" : "signed"));
            var estado = await OpenPgpMime.AbrirAsync(lab.Cofre, "interno", recebido, Autorizar, default);
            Assert.Equal(assinar, estado.Contains("Assinatura OpenPGP confirmada"));
            Assert.Equal(criptografar, estado.Contains("descriptografado"));
            ConferirCorpo(recebido);
        }
    }

    [ComGnuPg]
    public async Task GnuPgConfereAssinaturaDoEditorEAbrimosOConteudoAssinadoECifradoPorEle()
    {
        using var lab = new LaboratorioComposicao();
        var seg = await ConfigurarAsync(lab.Cofre);
        var formato = FormatOptions.Default.Clone();
        formato.NewLineFormat = NewLineFormat.Dos;
        using var original = Mensagem();
        await OpenPgpMime.PrepararAsync(lab.Cofre, seg, original, true, false, false, Autorizar, default);
        using var enviado = Reabrir(original);
        var partes = Assert.IsAssignableFrom<Multipart>(enviado.Body);
        await partes[0].WriteToAsync(formato, gpg.Arquivo("conteudo.mime"));
        await using (var destino = File.Create(gpg.Arquivo("assinatura.asc")))
            await Assert.IsAssignableFrom<MimePart>(partes[1]).Content!.DecodeToAsync(destino);
        var status = await gpg.ExecutarAsync(["--status-fd", "1", "--verify", "assinatura.asc", "conteudo.mime"]);
        Assert.Contains("[GNUPG:] VALIDSIG " + gpg.Impressao, Encoding.ASCII.GetString(status));
        var cifra = await gpg.ExecutarAsync(["--local-user", gpg.Impressao, "--recipient", gpg.Impressao, "--armor",
            "--output", "-", "--encrypt", "--sign", "conteudo.mime"], comSenha: true);
        using var recebido = new MimeMessage();
        recebido.From.AddRange(original.From);
        recebido.To.AddRange(original.From);
        var grupo = new Multipart("encrypted")
        {
            new MimePart("application", "pgp-encrypted") { Content = new MimeContent(new MemoryStream("Version: 1\r\n"u8.ToArray())) },
            new MimePart("application", "octet-stream") { Content = new MimeContent(new MemoryStream(cifra)) }
        };
        grupo.ContentType.Parameters["protocol"] = "application/pgp-encrypted";
        recebido.Body = grupo;
        using var novo = Reabrir(recebido);
        var estado = await OpenPgpMime.AbrirAsync(lab.Cofre, "interno", novo, Autorizar, default);
        Assert.Contains("Assinatura OpenPGP confirmada", estado);
        ConferirCorpo(novo);
    }

    [ComGnuPg]
    public async Task GnuPgAbreMensagemAssinadaECifradaPeloEditorEConfereOAnexo()
    {
        using var lab = new LaboratorioComposicao();
        var seg = await ConfigurarAsync(lab.Cofre);
        using var original = Mensagem();
        await OpenPgpMime.PrepararAsync(lab.Cofre, seg, original, true, true, false, Autorizar, default);
        using var enviado = Reabrir(original);
        var partes = Assert.IsAssignableFrom<Multipart>(enviado.Body);
        await using (var destino = File.Create(gpg.Arquivo("cifrado.asc")))
            await Assert.IsAssignableFrom<MimePart>(partes[1]).Content!.DecodeToAsync(destino);
        var status = await gpg.ExecutarAsync(["--status-fd", "1", "--output", "aberto.mime", "--decrypt", "cifrado.asc"], comSenha: true);
        Assert.Contains("[GNUPG:] VALIDSIG " + gpg.Impressao, Encoding.ASCII.GetString(status));
        using var novo = new MimeMessage { Body = await MimeEntity.LoadAsync(gpg.Arquivo("aberto.mime")) };
        ConferirCorpo(novo);
    }

    [ComGnuPg]
    public async Task AssinaturaInvalidaOuRemetenteDiferenteNaoLiberaAnexo()
    {
        using var lab = new LaboratorioComposicao();
        var seg = await ConfigurarAsync(lab.Cofre);
        using var original = Mensagem();
        await OpenPgpMime.PrepararAsync(lab.Cofre, seg, original, true, false, false, Autorizar, default);
        using var errado = Reabrir(original);
        errado.From.Clear();
        errado.From.Add(new MailboxAddress("Outra pessoa", GnuPgSintetico.Destino));
        var protegido = errado.Body;
        await Assert.ThrowsAsync<AvisoComposicao>(() => OpenPgpMime.AbrirAsync(lab.Cofre, "interno", errado, Autorizar, default));
        Assert.Same(protegido, errado.Body);
        using var alterado = Reabrir(original);
        var parte = Assert.Single(alterado.Attachments.OfType<MimePart>(), p => p.FileName == "exemplo.png");
        parte.Content = new MimeContent(new MemoryStream("outro arquivo"u8.ToArray()));
        var intacto = alterado.Body;
        await Assert.ThrowsAsync<AvisoComposicao>(() => OpenPgpMime.AbrirAsync(lab.Cofre, "interno", alterado, Autorizar, default));
        Assert.Same(intacto, alterado.Body);
    }

    [ComGnuPg]
    public async Task RascunhoCifradoSoParaAutorSemPromptESemLiberarConteudoNaRecusa()
    {
        using var lab = new LaboratorioComposicao();
        var seg = await ConfigurarAsync(lab.Cofre);
        using var original = Mensagem();
        await OpenPgpMime.PrepararAsync(lab.Cofre, seg, original, true, true, true, null, default);
        using var enviado = Reabrir(original);
        var partes = Assert.IsAssignableFrom<Multipart>(enviado.Body);
        await using (var destino = File.Create(gpg.Arquivo("rascunho.asc")))
            await Assert.IsAssignableFrom<MimePart>(partes[1]).Content!.DecodeToAsync(destino);
        var status = await gpg.ExecutarAsync(["--status-fd", "1", "--list-only", "--decrypt", "rascunho.asc"]);
        var destinatario = Assert.Single(Encoding.ASCII.GetString(status).Split('\n'), x => x.StartsWith("[GNUPG:] ENC_TO "));
        var chave = (await new ChavesOpenPgp(lab.Cofre, "interno").ListarAsync(default)).Single(c => c.Privada);
        Assert.Contains(chave.Cifradores[0].ToString("X16"), destinatario);
        await Assert.ThrowsAsync<AvisoComposicao>(() => OpenPgpMime.AbrirAsync(lab.Cofre, "interno", enviado,
            (_, _) => Task.FromResult<string?>(null), default));
        Assert.Same(partes, enviado.Body);
        var estado = await OpenPgpMime.AbrirAsync(lab.Cofre, "interno", enviado, Autorizar, default);
        Assert.Contains("Sem assinatura", estado);
        ConferirCorpo(enviado);
    }

    [ComGnuPg]
    public async Task SessaoDoEditorProtegeImapReabreExigeAprovacaoEEntregaAoSmtp()
    {
        using var lab = new LaboratorioComposicao();
        var seg = await ConfigurarAsync(lab.Cofre);
        var conta = LaboratorioComposicao.Conta;
        int envios = 0;
        var servicos = new ServicosDeComposicao(lab.Cofre, () => [conta], _ => [],
            async (id, m, _, revisao, ct) =>
            {
                await lab.Cofre.GravarMimeAsync("imap", m, ct);
                return new Chave(id, "Rascunhos", 73, (uint)revisao);
            },
            async (_, m, _, _, ct) =>
            {
                envios++;
                await lab.Cofre.GravarMimeAsync("smtp", m, ct);
                return new ResultadoEnvio(EstadoEnvio.Concluido, "Aceito", []);
            },
            (_, _, m, ct) => lab.Cofre.GravarMimeAsync("local", m, ct),
            (_, _, ct) => lab.Cofre.LerMimeAsync("local", ct),
            (_, _, _) => { lab.Cofre.Apagar("local"); return Task.CompletedTask; },
            (_, _) => Task.CompletedTask, _ => { }, SegurancaIdentidade: (_, _) => seg);
        var edicao = new MensagemEmEdicao(conta)
        {
            Para = GnuPgSintetico.Destino, Assunto = "Teste da sessão", Corpo = new("Somente o conteúdo protegido.")
        };
        edicao.AplicarSeguranca(seg);
        Chave? id;
        using (var primeira = new SessaoDeEscrita(servicos, edicao))
        {
            primeira.Alterar(false);
            Assert.True(await primeira.SalvarAsync());
            id = edicao.Rascunho;
            Assert.False(lab.Cofre.Existe("local"));
        }
        using var servidor = await lab.Cofre.LerMimeAsync("imap", default);
        Assert.NotNull(servidor);
        Assert.True(SegurancaMime.OpenPgp(servidor));
        Assert.Null(servidor.TextBody);
        await OpenPgpMime.AbrirAsync(lab.Cofre, conta.Id, servidor, Autorizar, default);
        var reaberta = await MensagemEmEdicao.CarregarAsync(lab.Cofre, conta, id, servidor, ModoEscrita.Rascunho, default);
        reaberta.AplicarSeguranca(seg, false);
        Assert.True(reaberta.Assinar && reaberta.Criptografar && reaberta.ManterCriptografia && reaberta.UsaOpenPgp);
        Assert.Equal(edicao.Corpo.Texto, reaberta.Corpo.Texto);
        using var segunda = new SessaoDeEscrita(servicos, reaberta);
        await Assert.ThrowsAsync<AvisoComposicao>(() => segunda.EnviarAsync(0, null, null, default,
            (_, _) => Task.FromResult<string?>(null)));
        Assert.Equal(0, envios);
        Assert.False(segunda.Bloqueada);
        Assert.Equal(EstadoEnvio.Concluido, (await segunda.EnviarAsync(0, null, null, default, Autorizar)).Estado);
        Assert.Equal(1, envios);
        using var envio = await lab.Cofre.LerMimeAsync("smtp", default);
        Assert.NotNull(envio);
        Assert.True(SegurancaMime.OpenPgp(envio));
        Assert.Null(envio.TextBody);
        Assert.DoesNotContain(envio.Headers, h => h.Field.StartsWith("X-PMVNI-Rascunho", StringComparison.OrdinalIgnoreCase));
        var resultado = await OpenPgpMime.AbrirAsync(lab.Cofre, conta.Id, envio, Autorizar, default);
        Assert.Contains("Assinatura OpenPGP confirmada", resultado);
        Assert.Contains("Somente o conteúdo protegido.", envio.TextBody);
    }

    [ComGnuPg]
    public async Task DestinatarioComChaveDeCurvaAbreAnexoEAssinaAResposta()
    {
        using var lab = new LaboratorioComposicao();
        var seg = await ConfigurarAsync(lab.Cofre);
        var chaves = new ChavesOpenPgp(lab.Cofre, "destino");
        var pessoal = await ImportarAsync(chaves, gpg.OutraPrivada, GnuPgSintetico.Destino, true);
        await ImportarAsync(chaves, gpg.Publica, GnuPgSintetico.Autor, false);
        Assert.Equal(gpg.OutraImpressao, pessoal.Impressao);
        Assert.True(pessoal.Cifra && pessoal.Assina);
        Task<string?> Permitir(RevisaoOpenPgp pedido, CancellationToken ct)
        {
            Assert.Equal(pessoal.Impressao, pedido.Minha.Impressao);
            return Task.FromResult<string?>(gpg.Senha);
        }
        using var original = Mensagem();
        await OpenPgpMime.PrepararAsync(lab.Cofre, seg, original, true, true, false, Autorizar, default);
        using var recebido = Reabrir(original);
        Assert.Contains("Assinatura OpenPGP confirmada", await OpenPgpMime.AbrirAsync(lab.Cofre, "destino", recebido, Permitir, default));
        ConferirCorpo(recebido);
        using var resposta = Mensagem();
        resposta.From.Clear();
        resposta.To.Clear();
        resposta.From.AddRange(original.To);
        resposta.To.AddRange(original.From);
        var opcoes = seg with { ContaId = "destino", Endereco = pessoal.Endereco, ImpressaoOpenPgp = pessoal.Impressao };
        await OpenPgpMime.PrepararAsync(lab.Cofre, opcoes, resposta, true, true, false, Permitir, default);
        using var retorno = Reabrir(resposta);
        Assert.Contains("Assinatura OpenPGP confirmada", await OpenPgpMime.AbrirAsync(lab.Cofre, "interno", retorno, Autorizar, default));
        ConferirCorpo(retorno);
    }

    [ComGnuPg]
    public async Task SemChaveCcoOuRecusaNaoHaProtecaoNemTrocaDoCorpo()
    {
        using var lab = new LaboratorioComposicao();
        var seg = await ConfigurarAsync(lab.Cofre, false);
        using var original = Mensagem();
        var corpo = original.Body;
        Task Proteger() => OpenPgpMime.PrepararAsync(lab.Cofre, seg, original, true, true, false, Autorizar, default);
        await Assert.ThrowsAsync<AvisoComposicao>(Proteger);
        await ImportarAsync(new(lab.Cofre, "interno"), gpg.Outra, GnuPgSintetico.Destino, false);
        original.Bcc.Add(new MailboxAddress("Oculto", "oculto@editor.invalid"));
        await Assert.ThrowsAsync<AvisoComposicao>(Proteger);
        original.Bcc.Clear();
        await Assert.ThrowsAsync<AvisoComposicao>(() => OpenPgpMime.PrepararAsync(lab.Cofre, seg, original, true, true,
            false, (_, _) => Task.FromResult<string?>(null), default));
        Assert.Same(corpo, original.Body);
        ConferirCorpo(original);
    }

    [ComGnuPg]
    public async Task AtualizacaoProtegeChavesAnterioresERecusaPerdaDeSubchave()
    {
        using var lab = new LaboratorioComposicao();
        var chaves = new ChavesOpenPgp(lab.Cofre, "conta");
        // Formato anterior do índice, com cópia protegida endereçada pela impressão.
        using var arquivo = new MemoryStream(gpg.Privada, false);
        var previa = await chaves.ExaminarAsync(arquivo, GnuPgSintetico.Autor, true, default);
        const string indice = "openpgp/1/conta";
        var nome = $"{indice}/{previa.Impressao}/pessoal";
        var antiga = new { previa.Endereco, previa.Impressao, previa.Privada, previa.Assina, previa.Cifra, previa.Cifradores };
        var material = MaterialOpenPgp.Ler(gpg.Privada, previa.Endereco, true);
        await lab.Cofre.GravarAsync(nome, material.Exportar(true, false));
        await lab.Cofre.GravarAsync(indice, new[] { antiga });
        var legada = Assert.Single(await chaves.ListarAsync(default));
        Assert.Empty(legada.Geracao);
        Assert.Equal(gpg.Impressao, (await chaves.ObterAsync(legada, default)).Dados.Impressao);
        await Assert.ThrowsAsync<AvisoComposicao>(() => ImportarAsync(chaves, gpg.AnteriorSemSubchave, antiga.Endereco, true));
        Assert.True(lab.Cofre.Existe(nome));
        var nova = await ImportarAsync(chaves, gpg.Privada, antiga.Endereco, true);
        Assert.NotEmpty(nova.Geracao);
        Assert.False(lab.Cofre.Existe(nome));
        Assert.True((await chaves.ObterAsync(nova, default)).Dados.Cifra);
        await Assert.ThrowsAsync<AvisoComposicao>(() => chaves.RemoverAsync(legada, default));
        await Assert.ThrowsAsync<AvisoComposicao>(() => chaves.ImportarAsync(arquivo, previa, default));
        Assert.Equal(nova.Geracao, Assert.Single(await chaves.ListarAsync(default)).Geracao);
    }

    [ComGnuPg]
    public async Task CifraAssinadaNaoLiberaAnexoSeChaveDoRemetenteNaoFoiConfirmada()
    {
        using var lab = new LaboratorioComposicao();
        var seg = await ConfigurarAsync(lab.Cofre);
        await ImportarAsync(new(lab.Cofre, "destino"), gpg.OutraPrivada, GnuPgSintetico.Destino, true);
        using var original = Mensagem();
        await OpenPgpMime.PrepararAsync(lab.Cofre, seg, original, true, true, false, Autorizar, default);
        using var recebido = Reabrir(original);
        var protegido = recebido.Body;
        await Assert.ThrowsAsync<AvisoComposicao>(() => OpenPgpMime.AbrirAsync(lab.Cofre, "destino", recebido,
            (_, _) => Task.FromResult<string?>(gpg.Senha), default));
        Assert.Same(protegido, recebido.Body);
        Assert.Null(recebido.TextBody);
    }

    [ComGnuPg]
    public async Task FalhaNaTrocaDoIndiceNaoAlteraGeracaoNemDeixaNovaCopia()
    {
        using var lab = new LaboratorioComposicao();
        var chaves = new ChavesOpenPgp(lab.Cofre, "conta");
        var atual = await ImportarAsync(chaves, gpg.Privada, GnuPgSintetico.Autor, true);
        using var arquivo = new MemoryStream(gpg.Privada, false);
        var nova = await chaves.ExaminarAsync(arquivo, GnuPgSintetico.Autor, true, default);
        string[] Arquivos() => Directory.GetFiles(lab.Pasta, "*.dpapi").Order().ToArray();
        var originais = Arquivos();
        Assert.Equal(2, originais.Length);
        var bloqueios = originais.Select(a => new FileStream(a, FileMode.Open, FileAccess.Read, FileShare.Read)).ToArray();
        try
        {
            var erro = await Record.ExceptionAsync(() => chaves.ImportarAsync(arquivo, nova, default));
            Assert.True(erro is UnauthorizedAccessException or IOException);
        }
        finally { foreach (var bloqueio in bloqueios) bloqueio.Dispose(); }
        Assert.Equal(originais, Arquivos());
        Assert.Equal(atual.Geracao, Assert.Single(await chaves.ListarAsync(default)).Geracao);
        Assert.True((await chaves.ObterAsync(atual, default)).Dados.Cifra);
        await chaves.ImportarAsync(arquivo, nova, default);
        Assert.Equal(nova.Geracao, Assert.Single(await chaves.ListarAsync(default)).Geracao);
        Assert.Equal(2, Arquivos().Length);
    }

    [ComGnuPg]
    public async Task ImpressaoCompletaVinculadaAoEmailEContaSemExportarSegredoPorPadrao()
    {
        using var lab = new LaboratorioComposicao();
        var chaves = new ChavesOpenPgp(lab.Cofre, "conta1");
        var chave = await ImportarAsync(chaves, gpg.Privada, GnuPgSintetico.Autor, true);
        Assert.Equal(gpg.Impressao, chave.Impressao);
        Assert.True(chave.Assina && chave.Cifra && chave.Privada);
        Assert.Empty(await new ChavesOpenPgp(lab.Cofre, "conta2").ListarAsync(default));
        await Assert.ThrowsAsync<AvisoComposicao>(() => ImportarAsync(chaves, gpg.Outra, GnuPgSintetico.Autor, false));
        await Assert.ThrowsAsync<AvisoComposicao>(() => ImportarAsync(chaves, gpg.Publica, GnuPgSintetico.Autor, true));
        await Assert.ThrowsAsync<AvisoComposicao>(() => ImportarAsync(chaves, gpg.Privada, GnuPgSintetico.Autor, false));
        var publica = await chaves.ExportarAsync(chave, false, default);
        Assert.Contains("PUBLIC KEY BLOCK", Encoding.ASCII.GetString(publica));
        var contato = await ImportarAsync(new(lab.Cofre, "conta2"), publica, GnuPgSintetico.Autor, false);
        Assert.Equal(chave.Impressao, contato.Impressao);
        Assert.False(contato.Privada);
        var copia = await chaves.ExportarAsync(chave, true, default);
        Assert.Contains("PRIVATE KEY BLOCK", Encoding.ASCII.GetString(copia));
        var pessoal = await ImportarAsync(new(lab.Cofre, "conta3"), copia, GnuPgSintetico.Autor, true);
        Assert.Equal(chave.Impressao, pessoal.Impressao);
        await chaves.RemoverAsync(chave, default);
        Assert.Empty(await chaves.ListarAsync(default));
    }
}
