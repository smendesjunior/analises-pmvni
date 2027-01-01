using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Pmvni.Composicao.Web;
using Pmvni.Revisao;

namespace Pmvni.App;

/// <summary>Assinatura digital dos despachos (2026-11-16): a seção de Ajustes › Profissional e assinatura (escolher o arquivo .pfx/.p12 ou um
/// certificado do Windows, "Conferir", "Remover" e "Lembrar a senha neste computador") e a abertura do certificado na hora de gerar o
/// PDF. A senha é pedida numa caixa de senha a cada assinatura, ou lida do <see cref="CofreSenhaCertificado"/> (DPAPI, por usuário)
/// quando o usuário pede para lembrar; nunca vai para o <c>ajustes.json</c>, para mensagem, registro ou arquivo do projeto.</summary>
public sealed partial class MainWindow
{
    /// <summary>O que o "Conferir" (ou a lista do Windows) leu do certificado escolhido, para mostrar na página; some ao trocar de certificado.</summary>
    InfoCertificado? certificadoConferido;

    // ---------- acessores ----------
    /// <summary>A hora da assinatura (o roteiro fixa).</summary>
    internal Func<DateTimeOffset> AgoraDaAssinatura { get; set; } = () => DateTimeOffset.Now;

    void IniciarAssinatura()
    {
        var p = PaginaDeAjustes;
        p.BotaoDriveProjetos.Click += async (_, _) => await NaFilaAsync(() => AcaoDriveAsync(ConfigurarQrProjetosAsync));
        p.BotaoAtualizarQr.Click += async (_, _) => await NaFilaAsync(() => AcaoDriveAsync(AtualizarViaAsync));
        MostrarEstadoDrive();
        p.BotaoCriarCertificado.Click += async (_, _) => await NaFilaAsync(() => TentarAsync(CriarCertificadoAsync));
        p.ExibirNoDespacho.Click += (_, _) => { ajustes.MostrarCertificadoDespacho = p.ExibirNoDespacho.IsChecked == true; SalvarAjustes(); };
        p.ExibirNoCarimbo.Click += (_, _) => { ajustes.MostrarCertificadoCarimbo = p.ExibirNoCarimbo.IsChecked == true; SalvarAjustes(); };
        p.BotaoEscolherCertificado.Click += async (_, _) => await NaFilaAsync(() => TentarAsync(EscolherArquivoDoCertificadoAsync));
        p.BotaoCertificadoWindows.Click += async (_, _) => await NaFilaAsync(() => TentarAsync(EscolherCertificadoDoWindowsAsync));
        p.BotaoConferirCertificado.Click += async (_, _) => await NaFilaAsync(() => TentarAsync(ConferirCertificadoAsync));
        p.BotaoRemoverCertificado.Click += async (_, _) => await NaFilaAsync(() => TentarAsync(() => { DefinirCertificado("nenhuma", null); return Task.CompletedTask; }));
        p.AlternarLembrarSenha.Toggled += (_, _) =>
        {
            if (atualizandoAssinatura || p.AlternarLembrarSenha.IsOn == ajustes.AssinaturaLembrarSenha) return;
            if (p.AlternarLembrarSenha.IsOn && ajustes.AssinaturaArquivo is { } caminho)
            {
                try
                {
                    opcaoPendente = CofreSenhaCertificado.Observar(PastaDados.Raiz, caminho);
                    ajustes.AssinaturaLembrarSenha = true;
                    if (!SalvarAjustes()) AvisarRetencao("Não foi possível salvar a preferência no perfil.");
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
                {
                    AvisarRetencao("Não foi possível conferir o arquivo ou o cofre. Verifique o acesso antes de ativar a opção.");
                }
            }
            else DesativarRetencao();
            MostrarAssinaturaNosAjustes();
        };
        MostrarAssinaturaNosAjustes();
    }

    bool atualizandoAssinatura;
    ObservacaoCertificado? opcaoPendente;

    void AvisarRetencao(string mensagem) =>
        MostrarMensagem(InfoBarSeverity.Warning, "Lembrar a senha do certificado", mensagem);

    void DesativarRetencao()
    {
        opcaoPendente = null;
        ajustes.AssinaturaLembrarSenha = false;
        var estado = CofreSenhaCertificado.Remover(PastaDados.Raiz);
        var salvo = SalvarAjustes();
        if (estado == ResultadoRevogacao.NaoConfirmada)
            AvisarRetencao("Não foi possível confirmar a revogação no cofre. Verifique o acesso à pasta de dados e tente novamente.");
        else if (estado == ResultadoRevogacao.LimpezaPendente)
            AvisarRetencao("A senha foi desativada. Feche o programa que está usando a cópia cifrada e repita a remoção.");
        else if (!salvo) AvisarRetencao("A senha foi removida. Não foi possível salvar a preferência no perfil.");
    }

    /// <summary>A seção Assinatura digital como os ajustes dizem (também depois de "Restaurar os ajustes").</summary>
    internal void MostrarAssinaturaNosAjustes()
    {
        if (fechada || ajustesCriados is not { } p) return;
        atualizandoAssinatura = true;
        try
        {
            p.ExibirNoDespacho.IsChecked = ajustes.MostrarCertificadoDespacho;
            p.ExibirNoCarimbo.IsChecked = ajustes.MostrarCertificadoCarimbo;
            p.TextoAssinatura.Text = TextosAssinatura.Estado(ajustes, certificadoConferido);
            p.BotaoConferirCertificado.IsEnabled = p.BotaoRemoverCertificado.IsEnabled = ajustes.AssinaturaConfigurada;
            // A senha só existe para o arquivo: o token ou cartão pede a dele por conta própria.
            p.AlternarLembrarSenha.IsEnabled = ajustes.AssinaturaOrigem == "arquivo";
            p.AlternarLembrarSenha.IsOn = ajustes.AssinaturaLembrarSenha;
        }
        finally { atualizandoAssinatura = false; }
    }

    /// <summary>Troca o certificado (ou tira): a senha lembrada do anterior sai, e a conferência antiga some da página.</summary>
    internal void DefinirCertificado(string origem, string? valor, InfoCertificado? info = null)
    {
        ajustes.DefinirAssinatura(origem, valor);
        DesativarRetencao();
        certificadoConferido = info;
        if (ajustesCriados is { } p) p.TextoConferenciaCertificado.Visibility = Visibility.Collapsed;
        MostrarAssinaturaNosAjustes();
    }

    async Task CriarCertificadoAsync()
    {
        var nome = await Perguntas.Atual.PedirTextoAsync("Criar certificado pessoal autoassinado",
            "Nome do titular. O certificado ficará no seu usuário do Windows e terá validade de um ano. A emissão é local, fora da ICP-Brasil.",
            ajustes.ProfissionalNome ?? "");
        if (nome is null) return;
        if (string.IsNullOrWhiteSpace(nome) || nome.Trim().Length > 64)
        {
            MostrarConferencia("Informe um nome de titular com até 64 caracteres.");
            return;
        }
        var info = await Task.Run(() => CertificadoDigital.CriarNoWindows(nome.Trim()));
        DefinirCertificado("windows", info.ImpressaoDigital, info);
        MostrarConferencia("Certificado pessoal criado e selecionado. " + info.Resumo);
    }

    async Task EscolherArquivoDoCertificadoAsync()
    {
        var arquivo = await Perguntas.Atual.AbrirArquivoAsync(".pfx;.p12");
        if (arquivo is null) return;
        if (Path.GetExtension(arquivo).ToLowerInvariant() is not (".pfx" or ".p12"))
        {
            MostrarMensagem(InfoBarSeverity.Warning, "Arquivo não aceito", "Escolha o arquivo do certificado digital (.pfx ou .p12).");
            return;
        }
        DefinirCertificado("arquivo", arquivo);
        MostrarConferencia("Certificado escolhido. Clique em \"Conferir\" para ver o titular e a validade (a senha é pedida).");
    }

    async Task EscolherCertificadoDoWindowsAsync()
    {
        var lista = await Task.Run(() => CertificadoDigital.ListarDoWindows(DateTimeOffset.Now));
        if (lista.Count == 0)
        {
            MostrarConferencia("Nenhum certificado de assinatura válido foi encontrado no Windows. Conecte o token ou o cartão (ou instale o certificado) e tente de novo.");
            return;
        }
        var i = await Perguntas.Atual.EscolherNaListaAsync("Certificado do Windows",
            "Escolha o certificado que assina os despachos. A senha (PIN) do token ou do cartão é pedida pelo próprio dispositivo na hora de assinar.",
            lista.Select(TextosAssinatura.ItemDaLista).ToList());
        if (i is not { } escolhido) return;
        DefinirCertificado("windows", lista[escolhido].ImpressaoDigital, lista[escolhido]);
        MostrarConferencia(TextosAssinatura.Conferido(lista[escolhido], null));
    }

    /// <summary>"Conferir": abre o certificado (pedindo a senha do arquivo) e mostra o titular e a validade. Nada é assinado.</summary>
    async Task ConferirCertificadoAsync()
    {
        if (!ajustes.AssinaturaConfigurada) return;
        try
        {
            using var c = await AbrirCertificadoDaAssinaturaAsync(paraConferir: true);
            if (c is null) return; // cancelou a senha
            certificadoConferido = c.Info;
            MostrarAssinaturaNosAjustes();
            MostrarConferencia(TextosAssinatura.Conferido(c.Info, CertificadoDigital.Problema(c.Certificado, DateTimeOffset.Now)));
        }
        catch (AssinaturaDigitalException e) { MostrarConferencia(e.Message); }
    }

    void MostrarConferencia(string texto)
    {
        if (fechada || ajustesCriados is not { } p) return;
        var t = p.TextoConferenciaCertificado;
        t.Text = texto;
        t.Visibility = Visibility.Visible;
    }

    /// <summary>O certificado configurado, aberto e pronto para assinar. Sem certificado configurado: null (o despacho sai sem assinatura).
    /// Arquivo: usa a senha lembrada (se houver e ainda servir) ou pede numa caixa de senha; cancelar a caixa devolve null
    /// (quem chama não gera o despacho). Senha errada, arquivo ausente, certificado vencido:
    /// <see cref="AssinaturaDigitalException"/> com a mensagem (a senha lembrada que não serve mais é apagada antes).</summary>
    async Task<CertificadoAberto?> AbrirCertificadoDaAssinaturaAsync(bool paraConferir = false)
    {
        if (!ajustes.AssinaturaConfigurada) return null;
        if (ajustes.AssinaturaOrigem == "windows")
        {
            var digital = ajustes.AssinaturaImpressaoDigital!;
            return await Task.Run(() => CertificadoDigital.AbrirDoWindows(digital));
        }

        var arquivo = ajustes.AssinaturaArquivo!;
        ObservacaoCertificado observado;
        try { observado = await Task.Run(() => CofreSenhaCertificado.Observar(PastaDados.Raiz, arquivo)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
        {
            throw new AssinaturaDigitalException("Não foi possível verificar a identidade do certificado. Confira o arquivo e o acesso ao cofre.");
        }
        if (ajustes.AssinaturaArquivo != arquivo) return null;
        if (ajustes.AssinaturaLembrarSenha && !observado.Ativo && opcaoPendente != observado)
        {
            // Perfil legado, arquivo trocado ou revogação por outra janela. A decisão antiga não marca a caixa.
            ajustes.AssinaturaLembrarSenha = false;
            opcaoPendente = null;
            certificadoConferido = null;
            SalvarAjustes();
            MostrarAssinaturaNosAjustes();
        }
        if (ajustes.AssinaturaLembrarSenha && opcaoPendente is null &&
            CofreSenhaCertificado.Ler(PastaDados.Raiz, arquivo, observado) is { } lembrada)
        {
            try { return await Task.Run(() => CertificadoDigital.AbrirArquivo(arquivo, lembrada, observado.Identidade)); }
            catch (AssinaturaDigitalException e) when (e.Message == CertificadoDigital.SenhaIncorreta)
            {
                // A senha guardada não abre mais este arquivo (o certificado foi trocado ou renovado): sai do cofre e a caixa pede a nova.
                DesativarRetencao();
                observado = CofreSenhaCertificado.Observar(PastaDados.Raiz, arquivo);
            }
        }
        var resposta = await Perguntas.Atual.PedirSenhaAsync(TextosAssinatura.PedirSenhaTitulo,
            paraConferir ? "Digite a senha do certificado " + Path.GetFileName(arquivo) + " para conferir o titular e a validade. Nada é assinado."
                : TextosAssinatura.PedirSenhaTexto(arquivo),
            ajustes.AssinaturaLembrarSenha);
        if (resposta is null || ajustes.AssinaturaArquivo != arquivo) return null;
        if (!resposta.Lembrar)
        {
            DesativarRetencao();
            MostrarAssinaturaNosAjustes();
        }
        var aberto = await Task.Run(() => CertificadoDigital.AbrirArquivo(arquivo, resposta.Senha, observado.Identidade));
        if (ajustes.AssinaturaArquivo != arquivo) { aberto.Dispose(); return null; }
        if (!resposta.Lembrar) return aberto;
        opcaoPendente = null;
        try
        {
            CofreSenhaCertificado.Guardar(PastaDados.Raiz, arquivo, resposta.Senha, observado);
            ajustes.AssinaturaLembrarSenha = true;
            if (!SalvarAjustes()) DesativarRetencao();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.Cryptography.CryptographicException)
        {
            // Não guardou: a senha será pedida de novo na próxima vez; a assinatura de agora segue.
            ajustes.AssinaturaLembrarSenha = false;
            RegistroErros.Gravar("assinatura", e);
            AvisarRetencao("A senha não foi guardada. Confira o certificado e a preferência antes de tentar novamente.");
        }
        MostrarAssinaturaNosAjustes();
        return aberto;
    }

    /// <summary>Quem assina o PDF do despacho (ou o visto do carimbo) que vai ser gerado agora: o certificado pessoal dos Ajustes ou, sem ele,
    /// o do Setor de Análise e Aprovação de Projetos (<see cref="CertificadoDoSetor"/>). (null, true) = não dá para assinar (senha cancelada ou errada, arquivo ausente, certificado vencido): o motivo já está na
    /// página e o despacho NÃO é gerado. O certificado devolvido é descartado por quem chama, depois do preparo.</summary>
    async Task<(CertificadoAberto? Certificado, bool Desistir)> PrepararAssinaturaAsync()
    {
        // Roteiro e autoteste sem certificado pessoal e sem a senha no kit de teste: o PDF sai sem assinatura, como antes.
        if (!ajustes.AssinaturaConfigurada && CertificadoDoSetorSoNoKit
            && CertificadoDoSetor.SenhaAutomatica(CertificadoDoSetor.Kits(ajustes.PastaKitEfetiva, true).Leitura) is null) return (null, false);
        try
        {
            // 2026-12-07, a pedido: sem certificado pessoal, assina o certificado genérico do Setor de Análise e Aprovação de Projetos
            // (do kit; criado na rede na primeira vez). Sem ele, o motivo fica à vista e nada é gerado.
            var c = ajustes.AssinaturaConfigurada ? await AbrirCertificadoDaAssinaturaAsync() : await AbrirCertificadoDoSetorAsync();
            if (c is null)
            {
                MostrarMensagem(InfoBarSeverity.Warning, "Assinatura digital", TextosAssinatura.SenhaNaoInformada);
                return (null, true);
            }
            if (CertificadoDigital.Problema(c.Certificado, AgoraDaAssinatura()) is { } problema)
            {
                c.Dispose();
                MostrarMensagem(InfoBarSeverity.Error, "Assinatura digital", problema + " O documento não foi assinado.");
                return (null, true);
            }
            return (c, false);
        }
        catch (AssinaturaDigitalException e)
        {
            MostrarMensagem(InfoBarSeverity.Error, "Assinatura digital", e.Message);
            return (null, true);
        }
    }

    /// <summary>Roteiro e autoteste (pasta de dados ou kit próprios): o certificado do setor só no kit de teste, nunca na rede nem no Windows.</summary>
    static bool CertificadoDoSetorSoNoKit => Environment.GetEnvironmentVariable("PMVNI_DADOS_DIR") is not null
                                             || !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("PMVNI_KIT_RAIZ"));

    /// <summary>O certificado do Setor de Análise e Aprovação de Projetos (2026-12-07): o já instalado neste Windows; senão, instala agora
    /// a partir do kit (criando-o na rede na primeira vez), com a senha do certificado de aprovação lida de <c>PMVNI-Emissao.senha</c> ou
    /// pedida uma vez. null = a senha foi cancelada.</summary>
    async Task<CertificadoAberto?> AbrirCertificadoDoSetorAsync()
    {
        var agora = AgoraDaAssinatura();
        var (leitura, criacao) = CertificadoDoSetor.Kits(ajustes.PastaKitEfetiva, CertificadoDoSetorSoNoKit);
        if (leitura.Count == 0) throw new AssinaturaDigitalException(CertificadoDoSetor.Indisponivel);
        if (!CertificadoDoSetorSoNoKit && await Task.Run(() => CertificadoDoSetor.AbrirInstalado(leitura, agora)) is { } instalado) return instalado;
        var senha = await Task.Run(() => CertificadoDoSetor.SenhaAutomatica(leitura));
        if (senha is null)
        {
            var pedido = await Perguntas.Atual.PedirSenhaAsync("Certificado do setor",
                "Você não tem certificado pessoal configurado: o Editor assina com o certificado do Setor de Análise e Aprovação de Projetos. "
                + "Informe a senha do certificado de aprovação (a mesma do certificado de emissão das pranchas) para instalá-lo neste Windows. "
                + "Ela é pedida só desta vez.", false);
            if (pedido is null) return null;
            senha = pedido.Senha;
        }
        return CertificadoDoSetorSoNoKit
            ? await Task.Run(() => CertificadoDoSetor.AbrirDoKit(leitura, criacao, senha, agora))
            : await Task.Run(() => CertificadoDoSetor.Instalar(leitura, criacao, senha, agora));
    }

    /// <summary>Na abertura do Editor (2026-12-07): instala sem perguntar nada o certificado do setor e o de emissão das pranchas quando a
    /// Engenharia deixou <c>PMVNI-Emissao.senha</c> no kit. Sem a senha no kit, ficam para a primeira assinatura (a senha é pedida uma vez).</summary>
    void InstalarCertificadosDoKitEmSegundoPlano()
    {
        if (CertificadoDoSetorSoNoKit) return;
        var kit = ajustes.PastaKitEfetiva;
        _ = Task.Run(() =>
        {
            try
            {
                if (!CertificacaoPrancha.DisponivelNesteWindows()) CertificacaoPrancha.InstalarAutomatico(kit);
                var (leitura, criacao) = CertificadoDoSetor.Kits(kit, false);
                var agora = DateTimeOffset.Now;
                using var instalado = CertificadoDoSetor.AbrirInstalado(leitura, agora);
                if (instalado is null && CertificadoDoSetor.SenhaAutomatica(leitura) is { } senha)
                    CertificadoDoSetor.Instalar(leitura, criacao, senha, agora).Dispose();
            }
            catch (Exception e) when (e is AssinaturaDigitalException or IOException or UnauthorizedAccessException
                                          or System.Security.Cryptography.CryptographicException or InvalidOperationException)
            {
                RegistroErros.Gravar("assinatura.certificado-do-setor", e);
            }
        });
    }
}
