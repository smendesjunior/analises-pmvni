using Pmvni.Revisao;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Text;

namespace Pmvni.App;

public sealed partial class MainWindow
{
    Process? processoCorreio;
    DispatcherQueueTimer? relogioCorreio;
    nint janelaCorreio;
    (nint Janela, bool Escuro) molduraCorreio;
    DateTime inicioCorreio;
    (int MargemX, int MargemY, int Largura, int Altura, int Diametro)? recorteCorreio;
    // A trava do instalador termina antes de Process.Start. A da sessão cobre também o arranque,
    // a saída normal do Thunderbird e a reabertura depois de uma troca do pacote.
    readonly SemaphoreSlim transicaoDoCorreio = new(1, 1);
    bool preparandoCorreio => transicaoDoCorreio.CurrentCount == 0;
    bool exibindoCorreio, trocandoPacoteDoCorreio;

    bool PreferenciasCorreio => moduloAtual == Modulo.Ajustes && PaginaDeAjustes.CategoriaAtual == CategoriasAjustes.Correio;
    bool UsandoCorreio => moduloAtual == Modulo.Correio || PreferenciasCorreio;
    bool aguardandoEntrada, aguardandoPreferencias;
    DateTime inicioEsperaEntrada, tentativaEntrada;
    DateTime tentativaPreferencias, inicioEsperaPreferencias, inicioSessaoCorreio;

    void AlternarCorreio(bool ativo)
    {
        destinoCorreioPendente = null;
        aguardandoEntrada = ativo && moduloAtual == Modulo.Correio;
        if (aguardandoEntrada)
        {
            // Uma sessão pré-carregada pode continuar na pesquisa, nas preferências ou
            // na raiz da conta. Não revelar o HWND anterior pelo evento SizeChanged.
            OcultarPainelCorreio();
            interfaceCorreioPronta = false;
            ultimaGravacaoEstadoCorreio = default;
            tentativaEntrada = default;
        }
        if (PreferenciasCorreio)
        {
            OcultarPainelCorreio();
            tentativaPreferencias = default;
            aguardandoPreferencias = true;
            PaginaDeAjustes.ReabrirPreferencias.Visibility = Visibility.Collapsed;
            PaginaDeAjustes.EstadoPreferencias.Text = "Abrindo as preferências do Thunderbird…";
        }
        PainelDoCorreio.Visibility = moduloAtual == Modulo.Correio && ativo ? Visibility.Visible : Visibility.Collapsed;
        AtualizarVisibilidadeDaFaixa();
        if (trocandoPacoteDoCorreio) return;
        if (!ativo)
        {
            if (contextoDaBuscaAberta != null) FecharBuscaDoCorreio();
            LimparPreviaCorreio();
            if (janelaCorreio != 0) CorreioWin.ShowWindow(janelaCorreio, 0);
            exibindoCorreio = false;
            // 2026-12-04 (usuário: a tela do e-mail apareceu por cima de Relatórios): o Thunderbird pode se mostrar de novo sozinho
            // (fim do arranque, aviso de mensagem). Fora do módulo o relógio continua, devagar, só para escondê-lo outra vez.
            if (janelaCorreio != 0 && relogioCorreio is { } vigia) { vigia.Interval = TimeSpan.FromMilliseconds(400); vigia.Start(); }
            return;
        }
        if (TravaDeProgramas.Permitidos != null || Argumentos.Atual is not { Captura: null, AnexarLeis: null }) return;
        if (processoCorreio == null || processoCorreio.HasExited) _ = IniciarCorreioAsync();
        else
        {
            AbrirCorreio.Visibility = Visibility.Collapsed;
            // Quando a Entrada já estiver pronta, reposicione após o layout do módulo
            // sem uma espera adicional de 200 ms pelo relógio.
            if (aguardandoEntrada && janelaCorreio != 0 && LerEstadoDoCorreio())
                DispatcherQueue.TryEnqueue(AjustarGeometriaCorreio);
            if (!interfaceCorreioPronta)
            {
                tempoDoCorreioEsgotado = false;
                inicioCorreio = DateTime.UtcNow;
                EstadoDoCorreio.Text = aguardandoEntrada ? "Abrindo a caixa de entrada…" : "Aguardando a interface do e-mail…";
            }
            IniciarRelogioCorreio();
        }
    }

    int? destinoCorreioPendente;

    void SelecionarDestinoCorreio(int indice)
    {
        if (!UsandoCorreio) return;
        aguardandoEntrada = false;
        if (janelaCorreio == 0 || !exibindoCorreio)
        {
            destinoCorreioPendente = indice;
            return;
        }
        // A janela principal recebe F13 para Entrada e F14–F18 para os demais destinos.
        CorreioWin.SetForegroundWindow(janelaCorreio);
        EnviarTeclaDestinoCorreio(indice);
    }

    void EnviarTeclaDestinoCorreio(int indice)
    {
        int tecla = 0x7c + indice;
        CorreioWin.PostMessage(janelaCorreio, 0x100, tecla, 1);
        CorreioWin.PostMessage(janelaCorreio, 0x101, tecla, unchecked((int)0xc0000001));
    }

    bool EsperarEntrada(string tipo, string pasta)
    {
        if (!aguardandoEntrada) return false;
        if (tipo == "mail-list" && pasta == "Caixa de entrada")
        {
            aguardandoEntrada = false;
            return false;
        }
        // O complemento pode publicar "account" antes de montar a árvore IMAP.
        // Tentar novamente após uma atualização da lista (500 ms). Uma conta
        // ainda não configurada precisa ter acesso à tela de configuração.
        if (janelaCorreio == 0) return true;
        var agora = DateTime.UtcNow;
        if (tentativaEntrada == default) inicioEsperaEntrada = agora;
        if (agora - inicioEsperaEntrada >= TimeSpan.FromSeconds(2))
        {
            aguardandoEntrada = false;
            return false;
        }
        if (agora - tentativaEntrada >= TimeSpan.FromMilliseconds(600))
        {
            tentativaEntrada = agora;
            EnviarTeclaDestinoCorreio(0);
        }
        return true;
    }

    bool tempoDoCorreioEsgotado;
    bool sessaoDoCorreioJaExibida;

    async void ReabrirCorreio(object sender, RoutedEventArgs e)
    {
        if (preparandoCorreio || fechada || encerrandoCorreio) return;
        // Antes o botão apenas recomeçava a contagem da mesma sessão travada. Só reinicie, a
        // pedido do usuário, a sessão que nunca abriu e ainda não publicou um estado válido.
        if (tempoDoCorreioEsgotado && !sessaoDoCorreioJaExibida && processoCorreio is { HasExited: false } processo &&
            janelaCorreio != 0 && CorreioWin.IsWindow(janelaCorreio))
        {
            LerEstadoDoCorreio();
            if (!interfaceCorreioPronta)
            {
                var auxiliar = CorreioWin.Auxiliar(processo.Id, janelaCorreio);
                if (auxiliar != 0 || !CorreioWin.IsWindowEnabled(janelaCorreio))
                {
                    MostrarFalhaCorreio("Há outra janela do e-mail aberta. Conclua a operação nela e tente novamente.");
                    if (auxiliar != 0) CorreioWin.SetForegroundWindow(auxiliar);
                    return;
                }
                if (!transicaoDoCorreio.Wait(0)) return;
                try
                {
                    relogioCorreio?.Stop();
                    AbrirCorreio.Visibility = Visibility.Collapsed;
                    EstadoDoCorreio.Text = "Reiniciando o e-mail…";
                    if (!CorreioWin.PostMessage(janelaCorreio, 0x10, 0, 0)) throw new Win32Exception();
                    await processo.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(20));
                    janelaCorreio = 0;
                    tempoDoCorreioEsgotado = false;
                }
                catch (Exception ex) when (ex is InvalidOperationException or TimeoutException or Win32Exception)
                {
                    if (!fechada && !encerrandoCorreio)
                        MostrarFalhaCorreio("O e-mail não terminou de fechar. Confira se há uma confirmação pendente e tente novamente.");
                    return;
                }
                finally { transicaoDoCorreio.Release(); }
            }
        }
        if (!fechada && !encerrandoCorreio) AlternarCorreio(UsandoCorreio);
    }

    async Task IniciarCorreioAsync()
    {
        if (encerrandoCorreio || fechada || processoCorreio is { HasExited: false }) return;
        await transicaoDoCorreio.WaitAsync();
        try { await AbrirSessaoDoCorreioAsync(); }
        finally { transicaoDoCorreio.Release(); }
    }

    async Task AbrirSessaoDoCorreioAsync(string? executavelPreparado = null)
    {
        if (encerrandoCorreio || fechada || processoCorreio is { HasExited: false }) return;
        try
        {
            // Desvincule a sessão encerrada antes da primeira espera. Uma falha no arranque
            // não pode deixar o botão de tentar de novo consultando um Process já descartado.
            relogioCorreio?.Stop();
            janelaCorreio = 0;
            exibindoCorreio = tempoDoCorreioEsgotado = sessaoDoCorreioJaExibida = false;
            inicioSessaoCorreio = default;
            var anterior = processoCorreio;
            processoCorreio = null;
            anterior?.Dispose();
            EstadoDoCorreio.Text = "Preparando o e-mail…";
            AbrirCorreio.Visibility = Visibility.Collapsed;
            var perfil = Path.Combine(RaizCorreio, "Perfil");
            if (executavelPreparado is null)
            {
                // O instalador do tema usa o mesmo perfil. Uma sessão do Editor que sobrou
                // de uma saída inesperada deve ser reassociada antes de atualizar os arquivos.
                await InstalacaoCorreio.AguardarPreparoAsync();
                if (fechada || encerrandoCorreio || RecuperarCorreioOculto()) return;
                await FecharCorreioAvulsoAsync(perfil);
                if (fechada || encerrandoCorreio) return;
            }
            var exe = await Task.Run(async () =>
            {
                var preparado = executavelPreparado ?? await InstalacaoCorreio.PrepararAsync(ajustes.PastaKitEfetiva, DadosLocaisCorreio);
                // Só a extensão publica o estado da faixa. Uma instalação incompleta precisa de um erro específico antes do arranque.
                try
                {
                    var consertos = await InstalacaoCorreio.ConferirPersonalizacaoAsync(RaizCorreio, DadosLocaisCorreio);
                    if (consertos.Count > 0) InstalacaoCorreio.Anotar(RaizCorreio, "refeito: " + string.Join("; ", consertos));
                }
                catch (Exception erro) when (erro is IOException or UnauthorizedAccessException or InvalidDataException or Win32Exception or System.Text.Json.JsonException)
                {
                    InstalacaoCorreio.Anotar(RaizCorreio, "falha: " + erro.Message);
                    RegistroErros.Gravar("correio.personalizacao", erro);
                    throw;
                }
                // Abertura fria sempre na caixa de entrada, nunca numa aba de configurações restaurada da sessão anterior.
                InstalacaoCorreio.NormalizarSessao(perfil);
                return preparado;
            });
            if (fechada || encerrandoCorreio) return;
            var info = new ProcessStartInfo(exe) { UseShellExecute = false, WindowStyle = ProcessWindowStyle.Hidden, WorkingDirectory = Path.GetDirectoryName(exe)! };
            info.Environment["LOCALAPPDATA"] = DadosLocaisCorreio;
            Directory.CreateDirectory(ponteProcessos);
            info.Environment["PMVNI_PROCESS_BRIDGE"] = ponteProcessos;
            info.Environment["PMVNI_MAIL_HISTORY"] = "1";
            info.Environment["PMVNI_EDITOR_NAV"] = "1";
            info.Environment["PMVNI_EDITOR_THEME"] = TemaAtualCorreio;
            PublicarTemaCorreio();
            info.ArgumentList.Add("-no-remote");
            info.ArgumentList.Add("-profile");
            info.ArgumentList.Add(perfil);
            ReiniciarEstadoDoCorreio();
            processoCorreio = Process.Start(info) ?? throw new IOException("O Windows não conseguiu iniciar o e-mail.");
            inicioSessaoCorreio = processoCorreio.StartTime.ToUniversalTime();
            GravarSessaoDoCorreio(processoCorreio);
            inicioCorreio = DateTime.UtcNow;
            EstadoDoCorreio.Text = "Abrindo e-mail…";
            AbrirCorreio.Visibility = Visibility.Collapsed;
            IniciarRelogioCorreio();
        }
        catch (Exception ex) when (executavelPreparado is null) { if (!fechada) MostrarFalhaCorreio(ex.Message); }
    }

    // Executado na fila da janela, inclusive quando a verificação automática pediu a troca.
    async Task<bool> AplicarPacoteDoCorreioAsync(string kit)
    {
        void ConferirJanelaAberta()
        {
            if (fechada || encerrandoCorreio) throw new IOException("O Editor está fechando. A atualização do e-mail ficou pendente.");
        }

        await transicaoDoCorreio.WaitAsync();
        try
        {
            var precisaPreparar = await Task.Run(() => InstalacaoCorreio.PrecisaPreparar(kit, DadosLocaisCorreio));
            ConferirJanelaAberta();
            if (!precisaPreparar)
            {
                // Confirme também a compatibilidade de um perfil cujo arranque falhou, mesmo com o SHA em dia.
                if (processoCorreio is not { HasExited: false })
                    await Task.Run(() => InstalacaoCorreio.PrepararAsync(kit, DadosLocaisCorreio));
                return false;
            }
            bool reabrir = false;
            if (processoCorreio is { HasExited: false } processo)
            {
                reabrir = true;
                // Process.Start pode ter acabado de voltar. Só a janela já incorporada é nossa.
                var espera = Stopwatch.StartNew();
                while (janelaCorreio == 0 && !fechada && !encerrandoCorreio && !processo.HasExited && espera.Elapsed < TimeSpan.FromSeconds(20))
                    await Task.Delay(100);
                ConferirJanelaAberta();
                if (!processo.HasExited)
                {
                    var janela = janelaCorreio;
                    if (!CorreioWin.JanelaDoEditor(janela, processo.Id, WinRT.Interop.WindowNative.GetWindowHandle(this)))
                        throw new IOException("A janela do e-mail ainda não está pronta. Aguarde a abertura e tente atualizar novamente.");
                    var popup = CorreioWin.GetLastActivePopup(janela);
                    if (!CorreioWin.IsWindowEnabled(janela) || (popup != 0 && popup != janela && CorreioWin.IsWindowVisible(popup)) ||
                        CorreioWin.Janelas(processo.Id).Any(h => h != janela && CorreioWin.IsWindowVisible(h)))
                        throw new IOException("Conclua ou salve a mensagem em edição e feche as outras janelas do e-mail antes de atualizar.");
                    trocandoPacoteDoCorreio = true;
                    relogioCorreio?.Stop();
                    if (!CorreioWin.PostMessage(janela, 0x10, 0, 0))
                        throw new IOException("O Windows não conseguiu solicitar o fechamento do e-mail.");
                    try { await processo.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(20)); }
                    catch (TimeoutException e)
                    {
                        throw new IOException("O e-mail ainda não fechou. Confira se há uma confirmação pendente e tente atualizar novamente.", e);
                    }
                }
                ConferirJanelaAberta();
                relogioCorreio?.Stop();
                janelaCorreio = 0;
                processoCorreio = null;
                processo.Dispose();
                exibindoCorreio = false;
                LimparEstadoDoCorreio();
            }
            trocandoPacoteDoCorreio = true;
            EstadoDoCorreio.Text = "Atualizando o e-mail…";
            var exe = await Task.Run(() => InstalacaoCorreio.PrepararAsync(kit, DadosLocaisCorreio));
            if (!fechada && !encerrandoCorreio && (reabrir || UsandoCorreio))
            {
                if (PreferenciasCorreio)
                {
                    tentativaPreferencias = default;
                    aguardandoPreferencias = true;
                }
                await AbrirSessaoDoCorreioAsync(exe);
            }
            return true;
        }
        catch (Exception e)
        {
            if (trocandoPacoteDoCorreio && !fechada && !encerrandoCorreio)
            {
                if (processoCorreio is { HasExited: false }) IniciarRelogioCorreio();
                else MostrarFalhaCorreio(e.Message);
            }
            throw;
        }
        finally
        {
            trocandoPacoteDoCorreio = false;
            transicaoDoCorreio.Release();
        }
    }

    bool encerrandoCorreio;

    string TemaAtualCorreio => Raiz.ActualTheme == ElementTheme.Dark ? "dark" : "light";

    // A janela e as composições abertas compartilham o tema sem recriar o processo do correio.
    void PublicarTemaCorreio()
    {
        if (encerrandoCorreio || !Directory.Exists(ponteProcessos)) return;
        try
        {
            var destino = Path.Combine(ponteProcessos, "tema-editor.txt");
            var temporario = destino + ".tmp";
            File.WriteAllText(temporario, TemaAtualCorreio);
            File.Move(temporario, destino, true);
        }
        catch (Exception erro) when (erro is IOException or UnauthorizedAccessException)
        {
            RegistroErros.Gravar("correio.tema", erro);
        }
    }

    void IniciarRelogioCorreio()
    {
        if (relogioCorreio == null)
        {
            relogioCorreio = DispatcherQueue.CreateTimer();
            relogioCorreio.Tick += (_, _) => AtualizarJanelaCorreio();
        }
        // Procurando a janela do correio: olha a cada 50 ms; com ela incorporada, volta a 200 ms (AtualizarJanelaCorreio).
        relogioCorreio.Interval = TimeSpan.FromMilliseconds(janelaCorreio == 0 || !interfaceCorreioPronta ? 50 : 200);
        relogioCorreio.Start();
    }

    // ---------- sessão do Editor (2026-12-11) ----------
    // A interface do Editor dentro do Thunderbird (sem a barra, as abas e o trilho dele; comandos publicados para a faixa; abertura na
    // caixa de entrada) só existe no processo que o Editor iniciou, porque depende das variáveis de ambiente passadas no arranque
    // (PMVNI_EDITOR_NAV e as demais). Um Thunderbird do módulo aberto de outro jeito (o instalador do tema, um duplo clique no
    // executável, um reinício feito por ele mesmo) aparece como o Thunderbird comum: com a barra dele além da faixa do Editor.
    // Por isso o Editor anota o processo que iniciou e só reassocia esse.

    static string CaminhoSessaoDoCorreio => Path.Combine(RaizCorreio, "sessao-do-editor.txt");

    static void GravarSessaoDoCorreio(Process processo)
    {
        try
        {
            File.WriteAllText(CaminhoSessaoDoCorreio,
                processo.Id.ToString(System.Globalization.CultureInfo.InvariantCulture) + ";" +
                processo.StartTime.ToUniversalTime().Ticks.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }
        catch (Exception erro) when (erro is IOException or UnauthorizedAccessException or InvalidOperationException or Win32Exception)
        {
            // Sem a anotação, a próxima abertura fecha este processo e inicia outro, em vez de reassociá-lo.
        }
    }

    /// <summary>O processo é o que o Editor iniciou por último (mesmo número e mesma hora de início; o número sozinho pode ser reutilizado).</summary>
    static bool SessaoDoEditor(Process candidato)
    {
        try
        {
            var partes = File.ReadAllText(CaminhoSessaoDoCorreio).Trim().Split(';');
            return partes.Length == 2 &&
                int.TryParse(partes[0], System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out int pid) &&
                long.TryParse(partes[1], System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out long inicio) &&
                pid == candidato.Id &&
                Math.Abs(candidato.StartTime.ToUniversalTime().Ticks - inicio) < TimeSpan.TicksPerSecond * 2;
        }
        catch (Exception erro) when (erro is IOException or UnauthorizedAccessException or InvalidOperationException or Win32Exception) { return false; }
    }

    /// <summary>Antes de iniciar o Thunderbird: nenhum outro processo do módulo pode estar com o perfil. Pede o fechamento normal das
    /// janelas dos que sobraram (o Thunderbird grava o perfil e o IMAP ao sair) e espera até 20 s; nada é encerrado à força.</summary>
    async Task FecharCorreioAvulsoAsync(string perfil)
    {
        // O instalador do tema (Instalar correio.cmd, fora do Editor) mantém esta trava enquanto usa o perfil.
        var travaDoInstalador = Path.Combine(perfil, ".pmvni-install.lock");
        if (File.Exists(travaDoInstalador))
        {
            try { using var aberta = new FileStream(travaDoInstalador, FileMode.Open, FileAccess.ReadWrite, FileShare.None); }
            catch (IOException) { throw new IOException("O e-mail está sendo instalado neste computador. Aguarde terminar e abra o E-mail de novo."); }
            catch (UnauthorizedAccessException) { }
        }
        var exe = InstalacaoCorreio.Executavel(RaizCorreio);
        var avulsos = new List<Process>();
        try
        {
            foreach (var candidato in Process.GetProcessesByName("thunderbird"))
            {
                try
                {
                    if (string.Equals(candidato.MainModule?.FileName, exe, StringComparison.OrdinalIgnoreCase)) { avulsos.Add(candidato); continue; }
                }
                catch (Exception erro) when (erro is Win32Exception or InvalidOperationException or ArgumentException) { }
                candidato.Dispose();
            }
            if (avulsos.Count == 0) return;
            EstadoDoCorreio.Text = "Fechando o e-mail que ficou aberto fora do Editor…";
            InstalacaoCorreio.Anotar(RaizCorreio, $"fechando {avulsos.Count} processo(s) do e-mail que o Editor não iniciou");
            foreach (var avulso in avulsos)
            {
                try { foreach (var janela in CorreioWin.Janelas(avulso.Id)) CorreioWin.PostMessage(janela, 0x10, 0, 0); }
                catch (InvalidOperationException) { }
            }
            var limite = DateTime.UtcNow.AddSeconds(20);
            while (DateTime.UtcNow < limite && !fechada && avulsos.Any(Vivo)) await Task.Delay(250);
            if (avulsos.Any(Vivo))
                throw new IOException("O e-mail está aberto fora do Editor. Feche a janela do Thunderbird e abra o E-mail de novo.");
            EstadoDoCorreio.Text = "Preparando o e-mail…";
        }
        finally { foreach (var avulso in avulsos) avulso.Dispose(); }

        static bool Vivo(Process p)
        {
            try { return !p.HasExited; }
            catch (Exception erro) when (erro is Win32Exception or InvalidOperationException) { return false; }
        }
    }

    bool RecuperarCorreioOculto()
    {
        var exe = InstalacaoCorreio.Executavel(RaizCorreio);
        foreach (var candidato in Process.GetProcessesByName("thunderbird"))
        {
            using (candidato)
            {
                try
                {
                    if (!string.Equals(candidato.MainModule?.FileName, exe, StringComparison.OrdinalIgnoreCase)) continue;
                    // Só a sessão que o Editor iniciou está no modo do Editor (ver acima); as outras são fechadas em FecharCorreioAvulsoAsync.
                    if (!SessaoDoEditor(candidato)) continue;
                    var h = CorreioWin.Principal(candidato.Id, ocultaDoEditor: true);
                    if (h == 0) h = CorreioWin.Principal(candidato.Id);
                    if (h == 0) continue;
                    InstalacaoCorreio.ConfigurarServidorMunicipal(exe);
                    var inicio = candidato.StartTime.ToUniversalTime();
                    processoCorreio = Process.GetProcessById(candidato.Id);
                    // O complemento só regrava quando o conteúdo muda. O estado deste processo continua válido.
                    LimparEstadoDoCorreio();
                    inicioSessaoCorreio = inicio;
                    PublicarTemaCorreio();
                    inicioCorreio = DateTime.UtcNow;
                    IniciarRelogioCorreio();
                    AtualizarJanelaCorreio(h);
                    return true;
                }
                catch (Exception erro) when (erro is Win32Exception or InvalidOperationException or ArgumentException)
                {
                    // O processo pode terminar durante a enumeração.
                }
            }
        }
        return false;
    }

    void MostrarFalhaCorreio(string mensagem)
    {
        relogioCorreio?.Stop();
        OcultarPainelCorreio();
        LimparEstadoDoCorreio();
        OferecerReaberturaDoCorreio(mensagem);
    }

    void OferecerReaberturaDoCorreio(string mensagem)
    {
        PaginaDeAjustes.EstadoPreferencias.Text = mensagem;
        PaginaDeAjustes.ReabrirPreferencias.Visibility = Visibility.Visible;
        EstadoDoCorreio.Text = mensagem;
        AbrirCorreio.Visibility = Visibility.Visible;
    }

    void RaizCorreioMudou(XamlRoot sender, XamlRootChangedEventArgs args) => AjustarGeometriaCorreio();

    void AtualizarJanelaCorreio(nint recuperada = 0)
    {
        if (trocandoPacoteDoCorreio) return;
        try
        {
            if (processoCorreio == null || processoCorreio.HasExited)
            {
                janelaCorreio = 0;
                exibindoCorreio = false;
                DefinirSeloDoCorreio(null);   // sem correio rodando nesta sessão, sem selo
                MostrarFalhaCorreio("O e-mail foi fechado. Se o perfil estiver em uso, feche a outra janela para reabrir aqui.");
                return;
            }
            if (janelaCorreio != 0 && !CorreioWin.IsWindow(janelaCorreio))
            {
                janelaCorreio = 0;
                exibindoCorreio = false;
                inicioCorreio = DateTime.UtcNow;
                LimparEstadoDoCorreio();
            }
            if (janelaCorreio == 0)
            {
                nint h = recuperada != 0 ? recuperada : CorreioWin.Principal(processoCorreio.Id);
                if (h == 0)
                {
                    if (!tempoDoCorreioEsgotado && DateTime.UtcNow - inicioCorreio > TimeSpan.FromSeconds(60))
                    {
                        // Sem uma janela principal identificada não há o que fechar com segurança.
                        // Continue procurando devagar para incorporar a janela se ela aparecer tarde.
                        tempoDoCorreioEsgotado = true;
                        relogioCorreio!.Interval = TimeSpan.FromSeconds(1);
                        OferecerReaberturaDoCorreio("A janela do e-mail ainda não abriu. Confira se há uma confirmação pendente e tente novamente.");
                    }
                    return;
                }
                // Não restaurar com SW_RESTORE: exibiria a moldura original antes de recortar a janela.
                CorreioWin.ShowWindow(h, 0);
                var pai = WinRT.Interop.WindowNative.GetWindowHandle(this);
                var estiloCorreio = CorreioWin.GetWindowLong(h,-16);
                // Gecko precisa de uma janela de nível superior para receber cliques físicos.
                // A janela proprietária mantém o painel junto do Editor na ordem das janelas.
                CorreioWin.SetWindowLongPtr(h, -8, pai);
                if (CorreioWin.GetWindow(h, 4) != pai)
                    throw new Win32Exception("O Windows não permitiu associar a janela do e-mail.");
                // Retira também WS_VISIBLE e WS_MAXIMIZE, sem mostrar a janela para restaurá-la.
                CorreioWin.SetWindowLong(h, -16, (estiloCorreio & ~0x51CF0000) | unchecked((int)0x80000000));
                int semBorda = -2; // DWMWA_COLOR_NONE
                CorreioWin.DwmSetWindowAttribute(h, 34, ref semBorda, sizeof(int));
                janelaCorreio = h;
                inicioCorreio = DateTime.UtcNow;
                recorteCorreio = null;
                if (moduloAtual == Modulo.Correio && destinoCorreioPendente is null)
                {
                    aguardandoEntrada = true;
                    tentativaEntrada = default;
                }
                tempoDoCorreioEsgotado = false;
                AbrirCorreio.Visibility = Visibility.Collapsed;
                PaginaDeAjustes.ReabrirPreferencias.Visibility = Visibility.Collapsed;
                EstadoDoCorreio.Text = "Aguardando a interface do e-mail…";
                PaginaDeAjustes.EstadoPreferencias.Text = "Abrindo as preferências do Thunderbird…";
                if (!UsandoCorreio) { AlternarCorreio(false); return; }
                IniciarRelogioCorreio();
            }
            // O compositor e o progresso podem continuar ativos enquanto o usuário consulta outro módulo.
            // Consulte apenas a janela em primeiro plano e só reaplique o material ao mudar o foco ou tema.
            if (OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000))
            {
                var ativa = CorreioWin.GetForegroundWindow();
                var escuro = Raiz.ActualTheme == ElementTheme.Dark;
                if (molduraCorreio != (ativa, escuro))
                {
                    molduraCorreio = (ativa, escuro);
                    if (ativa != 0 && ativa != janelaCorreio)
                        CorreioWin.AplicarMolduraFlutuante(ativa, processoCorreio.Id, escuro);
                }
            }
            if (!UsandoCorreio)
            {
                // Vigia fora do módulo: a janela do correio nunca fica à vista sobre outra página.
                if (CorreioWin.IsWindowVisible(janelaCorreio)) CorreioWin.ShowWindow(janelaCorreio, 0);
                exibindoCorreio = false;
                // O selo de não lidas continua em dia com o e-mail em segundo plano (no máximo uma leitura a cada 5 s).
                _ = LerNaoLidasDoCorreioAsync();
                _ = LerPedidosProcessoAsync();
                return;
            }
            bool estavaPronta = interfaceCorreioPronta;
            LerEstadoDoCorreio();
            if (!interfaceCorreioPronta)
            {
                OcultarPainelCorreio();
                if (estavaPronta) inicioCorreio = DateTime.UtcNow;
                if (DateTime.UtcNow - inicioCorreio > TimeSpan.FromSeconds(60))
                {
                    tempoDoCorreioEsgotado = true;
                    InstalacaoCorreio.Anotar(RaizCorreio, "espera da interface esgotada: " + motivoEsperaCorreio);
                    MostrarFalhaCorreio(motivoEsperaCorreio + " Confira se há uma confirmação pendente e tente abrir novamente.");
                }
                return;
            }
            if (relogioCorreio!.Interval != TimeSpan.FromMilliseconds(200)) relogioCorreio.Interval = TimeSpan.FromMilliseconds(200);
            AjustarGeometriaCorreio();
            if (PreferenciasCorreio && aguardandoPreferencias)
            {
                // O tempo da instalação e da espera pela janela não consome o prazo do pedido.
                if (tentativaPreferencias == default) inicioEsperaPreferencias = DateTime.UtcNow;
                if (DateTime.UtcNow - inicioEsperaPreferencias > TimeSpan.FromSeconds(60))
                {
                    MostrarFalhaCorreio("O Thunderbird ainda não confirmou a abertura das preferências.");
                    return;
                }
                if (DateTime.UtcNow - tentativaPreferencias > TimeSpan.FromSeconds(1))
                {
                    tentativaPreferencias = DateTime.UtcNow;
                    EnviarTeclaDestinoCorreio(5);
                }
            }
            _ = LerPedidosProcessoAsync();
        }
        catch (Exception ex) { MostrarFalhaCorreio(ex.Message); }
    }

    bool ajustandoGeometriaCorreio;

    void AjustarGeometriaCorreio()
    {
        if (fechada || trocandoPacoteDoCorreio || ajustandoGeometriaCorreio || !UsandoCorreio ||
            janelaCorreio == 0 || !CorreioWin.IsWindow(janelaCorreio)) return;
        ajustandoGeometriaCorreio = true;
        try
        {
            // A janela embutida é uma janela do Windows por cima do Editor: com a lista da pesquisa geral,
            // um diálogo ou um popup interno aberto sobre ela, fica escondida atrás da prévia estática.
            if (!interfaceCorreioPronta || (PreferenciasCorreio && aguardandoPreferencias))
            {
                OcultarPainelCorreio();
                return;
            }
            if (CorreioEncoberto)
            {
                OcultarPainelCorreio(preservarPrevia: true);
                return;
            }
            var editor = WinRT.Interop.WindowNative.GetWindowHandle(this);
            if (CorreioWin.IsIconic(editor))
            {
                OcultarPainelCorreio();
                return;
            }
            FrameworkElement area = PreferenciasCorreio ? PaginaDeAjustes.AreaPreferenciasCorreio : AreaDeLeituraCorreio;
            if (area.XamlRoot is not { } raiz) return;
            var canto = area.TransformToVisual(Raiz).TransformPoint(default);
            int Px(double n) => (int)Math.Round(n * raiz.RasterizationScale);
            if (!CorreioWin.GetClientRect(editor, out var areaEditor)) return;
            // Gecko compõe uma janela nativa acima do XAML. Só recortar a região deixava um retângulo
            // opaco sobre os módulos. Mantenha a janela inteira depois do trilho, com a direita fixa.
            double fimTrilho = TrilhoModulos.Visibility == Visibility.Visible
                ? TrilhoModulos.TransformToVisual(Raiz).TransformPoint(new Windows.Foundation.Point(TrilhoModulos.ActualWidth, 0)).X : 0;
            recuoEsquerdoPreviaCorreio = Math.Max(0, fimTrilho - canto.X);
            int x = Math.Clamp(Px(Math.Max(canto.X, fimTrilho)), 0, areaEditor.Right);
            int y = Math.Clamp(Px(canto.Y), 0, areaEditor.Bottom);
            int largura = Math.Min(Px(canto.X + area.ActualWidth), areaEditor.Right) - x;
            int altura = Math.Min(Px(canto.Y + area.ActualHeight), areaEditor.Bottom) - y;
            if (largura <= 0 || altura <= 0)
            {
                OcultarPainelCorreio();
                return;
            }
            var origem = new CorreioWin.Ponto { X = x, Y = y };
            if (!CorreioWin.ClientToScreen(editor, ref origem)) return;
            if (!CorreioWin.GetWindowRect(janelaCorreio, out var externa) ||
                !CorreioWin.GetClientRect(janelaCorreio, out var cliente)) return;
            var inicioCliente = new CorreioWin.Ponto();
            if (!CorreioWin.ClientToScreen(janelaCorreio, ref inicioCliente)) return;
            int margemX = inicioCliente.X - externa.Left;
            int margemY = inicioCliente.Y - externa.Top;
            bool mover = inicioCliente.X != origem.X || inicioCliente.Y != origem.Y;
            bool dimensionar = cliente.Right != largura || cliente.Bottom != altura;
            bool visivel = CorreioWin.IsWindowVisible(janelaCorreio);
            if (recorteCorreio == null || mover || dimensionar)
            {
                int larguraExterna = largura + externa.Right - externa.Left - cliente.Right;
                int alturaExterna = altura + externa.Bottom - externa.Top - cliente.Bottom;
                // Recalcular a moldura só ao retirar as bordas. Mover a janela não
                // deve redimensionar nem forçar uma nova pintura do conteúdo do Gecko.
                uint flags = 0x414; // NOZORDER | NOACTIVATE | NOSENDCHANGING
                if (recorteCorreio == null) flags |= 0x20; // FRAMECHANGED
                else if (!dimensionar) flags |= 0x01; // NOSIZE
                if (!CorreioWin.SetWindowPos(janelaCorreio, 0, origem.X - margemX, origem.Y - margemY,
                    larguraExterna, alturaExterna, flags)) return;
            }
            int diametro = 2 * Px(8);
            var recorte = (margemX, margemY, largura, altura, diametro);
            if (recorteCorreio != recorte)
            {
                // A região arredondada exclui a última linha e a última coluna: +1.
                nint regiao = CorreioWin.CreateRoundRectRgn(margemX, margemY, margemX + largura + 1, margemY + altura + 1, diametro, diametro);
                if (regiao == 0 || CorreioWin.SetWindowRgn(janelaCorreio, regiao, visivel) == 0)
                {
                    if (regiao != 0) CorreioWin.DeleteObject(regiao);
                    MostrarFalhaCorreio("O Windows não conseguiu recortar o painel do e-mail. Tente abrir novamente.");
                    return;
                }
                recorteCorreio = recorte;
            }
            if (!exibindoCorreio || !visivel)
            {
                // SWP_SHOWWINDOW, sem mover, redimensionar ou ativar. Se já há um popup flutuante
                // do Editor aberto, nasce abaixo dele para nunca cobrir menus ou balões.
                if (!visivel)
                {
                    var popupAbaixo = CorreioWin.PopupMaisBaixoAcimaDoCorreio(editor, janelaCorreio, Environment.ProcessId, out _);
                    uint flagsExibir = popupAbaixo != 0 ? 0x453u : 0x457u;
                    if (!CorreioWin.SetWindowPos(janelaCorreio, popupAbaixo, 0, 0, 0, 0, flagsExibir)) return;
                }
                exibindoCorreio = sessaoDoCorreioJaExibida = true;
                tempoDoCorreioEsgotado = false;
                LimparPreviaCorreio();
                // Ao abrir a pesquisa geral o painel nativo se oculta e revela a prévia nesta camada.
                EstadoDoCorreio.Text = "";
                if (destinoCorreioPendente is int indice)
                {
                    destinoCorreioPendente = null;
                    SelecionarDestinoCorreio(indice);
                }
            }
            GarantirOrdemDoCorreio();
        }
        finally { ajustandoGeometriaCorreio = false; }
    }

    double recuoEsquerdoPreviaCorreio;

    void OcultarPainelCorreio(bool preservarPrevia = false)
    {
        if (preservarPrevia && UsandoCorreio && janelaCorreio != 0 && CorreioWin.IsWindowVisible(janelaCorreio))
            CapturarPreviaCorreio();
        else if (!preservarPrevia)
            LimparPreviaCorreio();
        // Também quando o Thunderbird se mostrou sozinho (fim do arranque, aviso de mensagem) com o Editor achando-o escondido.
        if (janelaCorreio != 0 && (exibindoCorreio || CorreioWin.IsWindowVisible(janelaCorreio))) CorreioWin.ShowWindow(janelaCorreio, 0);
        exibindoCorreio = false;
    }

    void CapturarPreviaCorreio()
    {
        var alvo = PreferenciasCorreio ? PaginaDeAjustes.PreviaPreferenciasCorreio : PreviaCorreio;
        if (alvo.Visibility == Visibility.Visible) return;
        if (!CorreioWin.CapturarCliente(janelaCorreio, out int largura, out int altura, out var pixels) || pixels is null)
            return;
        try
        {
            var imagem = new WriteableBitmap(largura, altura);
            using (var fluxo = imagem.PixelBuffer.AsStream()) fluxo.Write(pixels, 0, pixels.Length);
            alvo.Margin = new Thickness(recuoEsquerdoPreviaCorreio, 0, 0, 0);
            alvo.Background = new ImageBrush { ImageSource = imagem, Stretch = Stretch.Fill };
            alvo.Visibility = Visibility.Visible;
        }
        catch (Exception erro) { RegistroErros.Gravar("correio.previa", erro); }
    }

    void LimparPreviaCorreio()
    {
        if (PreviaCorreio.Visibility != Visibility.Collapsed || PreviaCorreio.Background is not null)
        {
            PreviaCorreio.Visibility = Visibility.Collapsed;
            PreviaCorreio.Background = null;
            PreviaCorreio.Margin = default;
        }
        if (PaginaDeAjustes.PreviaPreferenciasCorreio.Visibility != Visibility.Collapsed ||
            PaginaDeAjustes.PreviaPreferenciasCorreio.Background is not null)
        {
            PaginaDeAjustes.PreviaPreferenciasCorreio.Visibility = Visibility.Collapsed;
            PaginaDeAjustes.PreviaPreferenciasCorreio.Background = null;
            PaginaDeAjustes.PreviaPreferenciasCorreio.Margin = default;
        }
    }

    /// <summary>Mantém o HWND do Thunderbird abaixo de qualquer popup flutuante visível pertencente ao Editor
    /// (balões de dica, menus suspensos, overflow da faixa e caixas de seleção), sem ativar nem roubar foco.</summary>
    internal void GarantirOrdemDoCorreio(bool recalcularSeEncoberto = false)
    {
        if (fechada || trocandoPacoteDoCorreio || !UsandoCorreio || janelaCorreio == 0 || !CorreioWin.IsWindow(janelaCorreio))
            return;
        if (recalcularSeEncoberto && CorreioEncoberto)
        {
            AjustarGeometriaCorreio();
            return;
        }
        if (!exibindoCorreio || !CorreioWin.IsWindowVisible(janelaCorreio)) return;
        var editor = WinRT.Interop.WindowNative.GetWindowHandle(this);
        var popups = CorreioWin.PopupsDoEditor(editor, janelaCorreio, Environment.ProcessId, out bool correioAcima);
        if (popups.Count == 0 || !correioAcima) return;
        var popupMaisBaixo = popups[^1];
        // Coloca o HWND do Thunderbird imediatamente abaixo do popup nativo mais baixo do Editor
        // (balões, menus, overflow da faixa e caixas de seleção), sem ativar nem mover.
        CorreioWin.SetWindowPos(janelaCorreio, popupMaisBaixo, 0, 0, 0, 0, 0x413); // NOSIZE | NOMOVE | NOACTIVATE | NOSENDCHANGING
        // Se o Thunderbird estiver em primeiro plano em outro processo e o Windows resistir a rebaixá-lo,
        // promove os popups do Editor logo acima dele preservando a ordem entre eles.
        if (!CorreioWin.EstaAcimaNaOrdem(popupMaisBaixo, janelaCorreio))
        {
            var acimaDoCorreio = CorreioWin.GetWindow(janelaCorreio, 3); // GW_HWNDPREV
            for (int i = popups.Count - 1; i >= 0; i--)
                CorreioWin.SetWindowPos(popups[i], acimaDoCorreio, 0, 0, 0, 0, 0x413);
        }
    }

    // 2026-12-04: pop-ups do Editor que a janela embutida do e-mail cobriria (ela é uma janela do Windows acima do conteúdo XAML).
    int popupsSobreCorreio;

    /// <summary>Há algo renderizado dentro do HWND do Editor que precisa ficar por cima do e-mail: um pedido explícito
    /// (<see cref="SuspenderCorreio"/>), a lista da pesquisa geral, qualquer ContentDialog aberto ou qualquer popup
    /// restrito à janela (ex.: ToolTip nativo) cujo retângulo intercepte a área do e-mail.</summary>
    bool CorreioEncoberto => popupsSobreCorreio > 0 || ListaGeralAberta || PopupInternoSobreCorreio();

    bool PopupInternoSobreCorreio()
    {
        if (Raiz.XamlRoot is not { } raiz) return false;
        FrameworkElement area = PreferenciasCorreio ? PaginaDeAjustes.AreaPreferenciasCorreio : AreaDeLeituraCorreio;
        Windows.Foundation.Rect? caixaArea = null;
        foreach (var p in VisualTreeHelper.GetOpenPopupsForXamlRoot(raiz))
        {
            if (p.Child is ContentDialog) return true;
            if (!p.IsOpen || !p.ShouldConstrainToRootBounds) continue;
            if (p.Child is not FrameworkElement { Visibility: Visibility.Visible } filho ||
                filho.ActualWidth <= 0 || filho.ActualHeight <= 0) continue;
            if (caixaArea is null)
            {
                if (!area.IsLoaded || area.ActualWidth <= 0 || area.ActualHeight <= 0) continue;
                caixaArea = area.TransformToVisual(Raiz).TransformBounds(
                    new Windows.Foundation.Rect(0, 0, area.ActualWidth, area.ActualHeight));
            }
            try
            {
                var caixaPopup = filho.TransformToVisual(Raiz).TransformBounds(
                    new Windows.Foundation.Rect(0, 0, filho.ActualWidth, filho.ActualHeight));
                if (Intercepta(caixaPopup, caixaArea.Value)) return true;
            }
            catch (Exception) { return true; }
        }
        return false;
    }

    static bool Intercepta(Windows.Foundation.Rect a, Windows.Foundation.Rect b) =>
        a.Left < b.Right && a.Right > b.Left && a.Top < b.Bottom && a.Bottom > b.Top;

    /// <summary>Esconde a janela embutida do e-mail antes de abrir um pop-up do Editor; cada chamada pede um <see cref="RetomarCorreio"/>.</summary>
    internal void SuspenderCorreio()
    {
        popupsSobreCorreio++;
        if (UsandoCorreio) OcultarPainelCorreio(preservarPrevia: true);
    }

    /// <summary>O pop-up fechou: sem outro aberto, o e-mail volta ao lugar (o relógio do e-mail também o reexibe no tique seguinte).</summary>
    internal void RetomarCorreio()
    {
        if (popupsSobreCorreio > 0) popupsSobreCorreio--;
        AjustarGeometriaCorreio();
    }

    bool fechandoAuxiliarCorreio;

    bool AguardarJanelasDoCorreioAoFechar()
    {
        if (fechandoAuxiliarCorreio) return true;
        if (processoCorreio is not { HasExited: false } correio || janelaCorreio == 0) return false;
        var auxiliar = CorreioWin.Auxiliar(correio.Id, janelaCorreio);
        if (auxiliar == 0) return false;
        fechandoAuxiliarCorreio = true;
        _ = FecharAuxiliarCorreioAsync(auxiliar);
        return true;
    }

    async Task FecharAuxiliarCorreioAsync(nint janela)
    {
        try
        {
            // WM_CLOSE deixa a composição decidir se deve gravar, descartar ou continuar editando.
            // Um diálogo que já estava aberto também pertence ao Thunderbird.
            var ativa = CorreioWin.GetLastActivePopup(janela);
            CorreioWin.SetForegroundWindow(ativa != 0 ? ativa : janela);
            if (CorreioWin.IsWindowEnabled(janela) && !CorreioWin.PostMessage(janela, 0x10, 0, 0)) return;
            var livre = Stopwatch.StartNew();
            while (!fechada && CorreioWin.IsWindow(janela) && CorreioWin.IsWindowVisible(janela))
            {
                if (!CorreioWin.IsWindowEnabled(janela)) livre.Restart();
                // Cancelar a confirmação deixa a janela habilitada para continuar escrevendo.
                else if (livre.Elapsed >= TimeSpan.FromSeconds(2)) return;
                await Task.Delay(100);
            }
            if (!fechada) DispatcherQueue.TryEnqueue(Close);
        }
        finally { fechandoAuxiliarCorreio = false; }
    }

    void LiberarCorreio()
    {
        encerrandoCorreio = true;
        relogioCorreio?.Stop();
        if (processoCorreio is { } processo && !processo.HasExited)
        {
            try
            {
                var janela = janelaCorreio != 0 ? janelaCorreio : CorreioWin.Principal(processo.Id);
                if (janela != 0)
                {
                    CorreioWin.ShowWindow(janela, 0);
                    CorreioWin.PostMessage(janela, 0x10, 0, 0);
                }
                // O Thunderbird termina as gravações do perfil e do IMAP no próprio processo.
            }
            catch (InvalidOperationException) when (processo.HasExited) { }
        }
        janelaCorreio = 0;
        processoCorreio?.Dispose();
        processoCorreio = null;
    }

    static class CorreioWin
    {
        [StructLayout(LayoutKind.Sequential)] internal struct Retangulo { internal int Left, Top, Right, Bottom; }
        [DllImport("user32")] internal static extern bool GetWindowRect(nint h, out Retangulo retangulo);
        [DllImport("user32")] internal static extern bool GetClientRect(nint h, out Retangulo retangulo);
        [DllImport("user32")] internal static extern int SetWindowRgn(nint h, nint regiao, bool redesenhar);
        [DllImport("gdi32")] internal static extern nint CreateRoundRectRgn(int x, int y, int direita, int inferior, int larguraElipse, int alturaElipse);
        [DllImport("gdi32")] internal static extern bool DeleteObject(nint objeto);
        [DllImport("dwmapi")] internal static extern int DwmSetWindowAttribute(nint h, int atributo, ref int valor, int tamanho);
        [DllImport("user32")] internal static extern bool SetForegroundWindow(nint h);
        [DllImport("user32")] internal static extern nint GetForegroundWindow();
        delegate bool Enumerador(nint h,nint estado);
        [DllImport("user32")] static extern bool EnumWindows(Enumerador callback,nint estado);
        [DllImport("user32")] static extern uint GetWindowThreadProcessId(nint h,out int pid);
        [DllImport("user32",CharSet=CharSet.Unicode)] static extern int GetClassName(nint h,StringBuilder classe,int tamanho);
        [DllImport("user32")] internal static extern nint GetWindow(nint h,uint cmd);
        [DllImport("user32")] internal static extern bool IsWindowVisible(nint h);
        [DllImport("user32")] internal static extern bool IsWindowEnabled(nint h);
        [DllImport("user32")] internal static extern nint GetLastActivePopup(nint h);
        [DllImport("user32")] internal static extern bool IsWindow(nint h);
        [StructLayout(LayoutKind.Sequential)] internal struct Ponto { internal int X, Y; }
        [DllImport("user32")] internal static extern bool ClientToScreen(nint h, ref Ponto ponto);
        [DllImport("user32")] internal static extern bool IsIconic(nint h);
        [DllImport("user32", EntryPoint="SetWindowLongPtrW")] internal static extern nint SetWindowLongPtr(nint h,int indice,nint valor);
        [DllImport("user32")] internal static extern int GetWindowLong(nint h,int n);
        [DllImport("user32")] internal static extern int SetWindowLong(nint h,int n,int v);
        [DllImport("user32")] internal static extern bool SetWindowPos(nint h,nint depois,int x,int y,int w,int altura,uint flags);
        [DllImport("user32")] internal static extern bool ShowWindow(nint h,int cmd);
        [DllImport("user32")] internal static extern bool PostMessage(nint h,uint msg,nint w,nint l);
        [DllImport("user32")] static extern bool PrintWindow(nint h, nint hdc, uint flags);
        [DllImport("gdi32")] static extern nint CreateCompatibleDC(nint hdc);
        [DllImport("gdi32")] static extern bool DeleteDC(nint hdc);
        [DllImport("gdi32")] static extern nint SelectObject(nint hdc, nint objeto);
        [DllImport("gdi32")] static extern nint CreateDIBSection(nint hdc, ref BitmapInfo pbmi, uint uso, out nint bits, nint secao, uint deslocamento);

        [StructLayout(LayoutKind.Sequential)]
        struct BitmapInfoHeader
        {
            public uint biSize;
            public int biWidth, biHeight;
            public ushort biPlanes, biBitCount;
            public uint biCompression, biSizeImage;
            public int biXPelsPerMeter, biYPelsPerMeter;
            public uint biClrUsed, biClrImportant;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct BitmapInfo { public BitmapInfoHeader bmiHeader; }

        static bool PertenceAoEditor(nint h, nint editor)
        {
            var atual = h;
            for (var i = 0; i < 4; i++)
            {
                atual = GetWindow(atual, 4); // GW_OWNER
                if (atual == 0) return false;
                if (atual == editor) return true;
            }
            return false;
        }

        /// <summary>Lista os popups nativos visíveis pertencentes ao Editor (em ordem Z, do topo para a base),
        /// indicando se o HWND do correio está atualmente acima do mais baixo deles.</summary>
        internal static List<nint> PopupsDoEditor(nint editor, nint correio, int pidEditor, out bool correioAcima)
        {
            int ordem = 0, ordemCorreio = -1, ordemUltimo = -1;
            var lista = new List<nint>();
            EnumWindows((h, _) =>
            {
                ordem++;
                if (h == correio) { ordemCorreio = ordem; return true; }
                if (h == editor || !IsWindowVisible(h)) return true;
                GetWindowThreadProcessId(h, out int dono);
                if (dono != pidEditor || !PertenceAoEditor(h, editor)) return true;
                lista.Add(h);
                ordemUltimo = ordem;
                return true;
            }, 0);
            correioAcima = lista.Count > 0 && ordemCorreio >= 0 && ordemCorreio < ordemUltimo;
            return lista;
        }

        internal static nint PopupMaisBaixoAcimaDoCorreio(nint editor, nint correio, int pidEditor, out bool correioAcima)
        {
            var lista = PopupsDoEditor(editor, correio, pidEditor, out correioAcima);
            return lista.Count > 0 ? lista[^1] : 0;
        }

        /// <summary>Verdadeiro quando <paramref name="superior"/> aparece antes de <paramref name="inferior"/> na ordem Z.</summary>
        internal static bool EstaAcimaNaOrdem(nint superior, nint inferior)
        {
            int ordem = 0, posSuperior = -1, posInferior = -1;
            EnumWindows((h, _) =>
            {
                ordem++;
                if (h == superior) posSuperior = ordem;
                else if (h == inferior) posInferior = ordem;
                return posSuperior < 0 || posInferior < 0;
            }, 0);
            return posSuperior >= 0 && posInferior >= 0 && posSuperior < posInferior;
        }

        internal static bool CapturarCliente(nint janela, out int largura, out int altura, out byte[]? pixels)
        {
            largura = altura = 0;
            pixels = null;
            if (!GetWindowRect(janela, out var externa) || !GetClientRect(janela, out var cliente)) return false;
            var inicioCliente = new Ponto();
            if (!ClientToScreen(janela, ref inicioCliente)) return false;
            int wExt = externa.Right - externa.Left, hExt = externa.Bottom - externa.Top;
            int mx = inicioCliente.X - externa.Left, my = inicioCliente.Y - externa.Top;
            int w = cliente.Right, h = cliente.Bottom;
            if (w <= 0 || h <= 0 || wExt <= 0 || hExt <= 0 || mx < 0 || my < 0 || mx + w > wExt || my + h > hExt)
                return false;
            nint dc = CreateCompatibleDC(0);
            if (dc == 0) return false;
            nint bmp = 0, antigo = 0;
            try
            {
                var info = new BitmapInfo
                {
                    bmiHeader = new BitmapInfoHeader
                    {
                        biSize = (uint)Marshal.SizeOf<BitmapInfoHeader>(),
                        biWidth = wExt,
                        biHeight = -hExt, // top-down BGRA32
                        biPlanes = 1,
                        biBitCount = 32,
                    }
                };
                bmp = CreateDIBSection(dc, ref info, 0, out nint bits, 0, 0);
                if (bmp == 0 || bits == 0) return false;
                antigo = SelectObject(dc, bmp);
                if (!PrintWindow(janela, dc, 2)) return false; // PW_RENDERFULLCONTENT
                var saida = new byte[w * h * 4];
                int strideExt = wExt * 4;
                int strideCli = w * 4;
                for (int y = 0; y < h; y++)
                {
                    Marshal.Copy(bits + (nint)((my + y) * strideExt + mx * 4), saida, y * strideCli, strideCli);
                    int baseLinha = y * strideCli;
                    for (int x = 3; x < strideCli; x += 4) saida[baseLinha + x] = 0xFF;
                }
                largura = w;
                altura = h;
                pixels = saida;
                return true;
            }
            finally
            {
                if (antigo != 0) SelectObject(dc, antigo);
                if (bmp != 0) DeleteObject(bmp);
                DeleteDC(dc);
            }
        }
        internal static bool JanelaDoEditor(nint janela, int pid, nint editor)
        {
            if (janela == 0 || !IsWindow(janela) || GetWindow(janela, 4) != editor) return false;
            GetWindowThreadProcessId(janela, out int dono);
            return dono == pid;
        }

        // A moldura e a sombra externa pertencem ao Windows. Preserve o redimensionamento,
        // os botões nativos e a cor de reserva do sistema quando o acrílico não está disponível.
        internal static void AplicarMolduraFlutuante(nint h, int pid, bool escuro)
        {
            if (GetWindowThreadProcessId(h, out int dono) == 0 || dono != pid || !IsWindowVisible(h)) return;
            const int wsCaption = 0x00C00000;
            if ((GetWindowLong(h, -16) & wsCaption) != wsCaption) return;
            var classe = new StringBuilder(80);
            GetClassName(h, classe, classe.Capacity);
            var tipo = classe.ToString();
            if (tipo is not ("MozillaWindowClass" or "MozillaDialogClass")) return;
            // DWM devolve um HRESULT se o efeito não se aplicar à janela. A moldura padrão continua válida.
            int cor = escuro ? 1 : 0, redondo = 2, acrilico = 3;
            DwmSetWindowAttribute(h, 20, ref cor, sizeof(int)); // DWMWA_USE_IMMERSIVE_DARK_MODE
            DwmSetWindowAttribute(h, 33, ref redondo, sizeof(int)); // DWMWCP_ROUND
            // As janelas de composição são opacas. Somente os diálogos recebem o acrílico.
            if (tipo == "MozillaDialogClass" && OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22621))
                DwmSetWindowAttribute(h, 38, ref acrilico, sizeof(int)); // DWMSBT_TRANSIENTWINDOW
        }

        internal static nint Auxiliar(int pid, nint principal)
        {
            nint encontrada = 0;
            EnumWindows((h, _) =>
            {
                if (h == principal || !IsWindowVisible(h)) return true;
                GetWindowThreadProcessId(h, out int dono);
                if (dono != pid) return true;
                var proprietaria = GetWindow(h, 4);
                if (proprietaria != 0 && proprietaria != principal) return true;
                var classe = new StringBuilder(80);
                GetClassName(h, classe, classe.Capacity);
                if (classe.ToString() != "MozillaWindowClass") return true;
                encontrada = h;
                return false;
            }, 0);
            return encontrada;
        }

        /// <summary>As janelas de nível superior do Thunderbird no processo (principal, composição, diálogos), visíveis ou não.</summary>
        internal static List<nint> Janelas(int pid)
        {
            var achadas = new List<nint>();
            EnumWindows((h, _) =>
            {
                GetWindowThreadProcessId(h, out int dono);
                if (dono != pid) return true;
                var classe = new StringBuilder(80);
                GetClassName(h, classe, classe.Capacity);
                if (classe.ToString() is "MozillaWindowClass" or "MozillaDialogClass") achadas.Add(h);
                return true;
            }, 0);
            return achadas;
        }

        internal static nint Principal(int pid, bool ocultaDoEditor = false)
        {
            nint found=0;
            EnumWindows((h,_) => {
                GetWindowThreadProcessId(h,out int owner);
                if (pid != owner || GetWindow(h, 4) != 0) return true;
                // A janela principal pode nascer oculta com a moldura normal do Thunderbird.
                if (ocultaDoEditor && IsWindowVisible(h)) return true;
                if (!ocultaDoEditor && !IsWindowVisible(h) && (GetWindowLong(h, -16) & 0x00CF0000) != 0x00CF0000) return true;
                if (ocultaDoEditor)
                {
                    // O Editor retira a moldura WS_OVERLAPPEDWINDOW e aplica WS_POPUP ao incorporar.
                    var estilo = GetWindowLong(h, -16);
                    if ((estilo & unchecked((int)0x80CF0000)) != unchecked((int)0x80000000)) return true;
                }
                var classe=new StringBuilder(80);
                GetClassName(h,classe,classe.Capacity);
                if (classe.ToString()!="MozillaWindowClass") return true;
                found=h;return false;
            },0);
            return found;
        }
    }
}

