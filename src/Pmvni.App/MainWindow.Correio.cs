using Pmvni.Revisao;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace Pmvni.App;

public sealed partial class MainWindow
{
    Process? processoCorreio;
    DispatcherQueueTimer? relogioCorreio;
    nint janelaCorreio;
    int estiloCorreio;
    DateTime inicioCorreio;
    (int X,int Y,int W,int H)? limitesCorreio;
    bool exibindoCorreio, preparandoCorreio;

    bool PreferenciasCorreio => moduloAtual == Modulo.Ajustes && PaginaDeAjustes.CategoriaAtual == CategoriasAjustes.Correio;
    bool UsandoCorreio => moduloAtual == Modulo.Correio || PreferenciasCorreio;
    bool mostrandoPreferencias, aguardandoPreferencias;
    DateTime tentativaPreferencias, inicioEsperaPreferencias, inicioSessaoCorreio;

    void AlternarCorreio(bool ativo)
    {
        if (PreferenciasCorreio)
        {
            OcultarPainelCorreio();
            destinoCorreioPendente = null;
            inicioEsperaPreferencias = DateTime.UtcNow;
            tentativaPreferencias = default;
            mostrandoPreferencias = aguardandoPreferencias = true;
            PaginaDeAjustes.ReabrirPreferencias.Visibility = Visibility.Collapsed;
            PaginaDeAjustes.EstadoPreferencias.Text = "Abrindo as preferências do Thunderbird…";
        }
        else if (ativo && mostrandoPreferencias) { destinoCorreioPendente = 0; mostrandoPreferencias = false; }
        PainelDoCorreio.Visibility = moduloAtual == Modulo.Correio && ativo ? Visibility.Visible : Visibility.Collapsed;
        Faixa.Visibility = Visibility.Visible;
        limitesCorreio = null;
        if (!ativo)
        {
            if (contextoDaBuscaAberta != null) FecharBuscaDoCorreio();
            if (janelaCorreio != 0) CorreioWin.ShowWindow(janelaCorreio, 0);
            exibindoCorreio = false;
            // 2026-12-04 (usuário: a tela do e-mail apareceu por cima de Relatórios): o Thunderbird pode se mostrar de novo sozinho
            // (fim do arranque, aviso de mensagem). Fora do módulo o relógio continua, devagar, só para escondê-lo outra vez.
            if (janelaCorreio != 0 && relogioCorreio is { } vigia) { vigia.Interval = TimeSpan.FromMilliseconds(400); vigia.Start(); }
            return;
        }
        if (TravaDeProgramas.Permitidos != null) return;
        if (processoCorreio == null || processoCorreio.HasExited) _ = IniciarCorreioAsync();
        else if (relogioCorreio is { } relogio) { relogio.Interval = TimeSpan.FromMilliseconds(janelaCorreio == 0 ? 50 : 200); relogio.Start(); }
    }

    int? destinoCorreioPendente;

    void SelecionarDestinoCorreio(int indice)
    {
        if (!UsandoCorreio) return;
        if (janelaCorreio == 0 || !exibindoCorreio)
        {
            destinoCorreioPendente = indice;
            return;
        }
        // F13–F18 são tratados pela extensão do kit apenas na janela principal.
        CorreioWin.SetForegroundWindow(janelaCorreio);
        EnviarTeclaDestinoCorreio(indice);
    }

    void EnviarTeclaDestinoCorreio(int indice)
    {
        int tecla = 0x7c + indice;
        CorreioWin.PostMessage(janelaCorreio, 0x100, tecla, 1);
        CorreioWin.PostMessage(janelaCorreio, 0x101, tecla, unchecked((int)0xc0000001));
    }

    void ReabrirCorreio(object sender, RoutedEventArgs e) => AlternarCorreio(true);

    async Task IniciarCorreioAsync()
    {
        if (preparandoCorreio || encerrandoCorreio || fechada) return;
        preparandoCorreio = true;
        try
        {
            EstadoDoCorreio.Text = "Preparando o e-mail…";
            AbrirCorreio.Visibility = Visibility.Collapsed;
            // Uma saída inesperada pode deixar a janela incorporada invisível e o perfil travado.
            // Reassociar essa sessão antes de preparar o pacote evita atualizar arquivos em uso.
            if (RecuperarCorreioOculto())
            {
                IniciarRelogioCorreio();
                return;
            }
            var perfil = Path.Combine(RaizCorreio, "Perfil");
            var exe = await Task.Run(async () =>
            {
                var preparado = await InstalacaoCorreio.PrepararAsync(ajustes.PastaKitEfetiva, DadosLocaisCorreio);
                // Abertura fria sempre na caixa de entrada, nunca numa aba de configurações restaurada da sessão anterior.
                InstalacaoCorreio.NormalizarSessao(perfil);
                return preparado;
            });
            if (fechada || encerrandoCorreio) return;
            processoCorreio?.Dispose();
            var info = new ProcessStartInfo(exe) { UseShellExecute = false, WindowStyle = ProcessWindowStyle.Hidden, WorkingDirectory = Path.GetDirectoryName(exe)! };
            info.Environment["LOCALAPPDATA"] = DadosLocaisCorreio;
            Directory.CreateDirectory(ponteProcessos);
            info.Environment["PMVNI_PROCESS_BRIDGE"] = ponteProcessos;
            info.Environment["PMVNI_MAIL_HISTORY"] = "1";
            info.Environment["PMVNI_EDITOR_NAV"] = "1";
            info.ArgumentList.Add("-no-remote");
            info.ArgumentList.Add("-profile");
            info.ArgumentList.Add(perfil);
            ReiniciarEstadoDoCorreio();
            inicioSessaoCorreio = DateTime.UtcNow;
            processoCorreio = Process.Start(info) ?? throw new IOException("O Windows não conseguiu iniciar o e-mail.");
            inicioCorreio = DateTime.UtcNow;
            EstadoDoCorreio.Text = "Abrindo e-mail…";
            AbrirCorreio.Visibility = Visibility.Collapsed;
            IniciarRelogioCorreio();
        }
        catch (Exception ex) { if (!fechada) MostrarFalhaCorreio(ex.Message); }
        finally { preparandoCorreio = false; }
    }

    bool encerrandoCorreio;

    void IniciarRelogioCorreio()
    {
        if (relogioCorreio == null)
        {
            relogioCorreio = DispatcherQueue.CreateTimer();
            relogioCorreio.Tick += (_, _) => AtualizarJanelaCorreio();
        }
        // Procurando a janela do correio: olha a cada 50 ms; com ela incorporada, volta a 200 ms (AtualizarJanelaCorreio).
        relogioCorreio.Interval = TimeSpan.FromMilliseconds(janelaCorreio == 0 ? 50 : 200);
        relogioCorreio.Start();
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
                    var h = CorreioWin.Principal(candidato.Id, ocultaDoEditor: true);
                    if (h == 0) h = CorreioWin.Principal(candidato.Id);
                    if (h == 0) continue;
                    InstalacaoCorreio.ConfigurarServidorMunicipal(exe);
                    processoCorreio?.Dispose();
                    processoCorreio = Process.GetProcessById(candidato.Id);
                    inicioSessaoCorreio = candidato.StartTime.ToUniversalTime();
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
        LimparEstadoDoCorreio();
        PaginaDeAjustes.EstadoPreferencias.Text = mensagem;
        PaginaDeAjustes.ReabrirPreferencias.Visibility = Visibility.Visible;
        EstadoDoCorreio.Text = mensagem;
        AbrirCorreio.Visibility = Visibility.Visible;
    }

    void RaizCorreioMudou(XamlRoot sender, XamlRootChangedEventArgs args) => AjustarGeometriaCorreio();

    void AtualizarJanelaCorreio(nint recuperada = 0)
    {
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
            if (janelaCorreio != 0 && !CorreioWin.IsWindow(janelaCorreio)) janelaCorreio = 0;
            if (janelaCorreio == 0)
            {
                nint h = recuperada != 0 ? recuperada : CorreioWin.Principal(processoCorreio.Id);
                if (h == 0)
                {
                    if (DateTime.UtcNow - inicioCorreio > TimeSpan.FromSeconds(60))
                        EstadoDoCorreio.Text = "Aguardando a janela principal. Confira se o e-mail está solicitando uma confirmação.";
                    return;
                }
                relogioCorreio!.Interval = TimeSpan.FromMilliseconds(200);
                var pai = WinRT.Interop.WindowNative.GetWindowHandle(this);
                if (CorreioWin.IsZoomed(h)) CorreioWin.ShowWindow(h, 9);
                estiloCorreio = CorreioWin.GetWindowLong(h,-16);
                // Gecko precisa de uma janela de nível superior para receber cliques físicos.
                // A janela proprietária mantém o painel junto do Editor na ordem das janelas.
                CorreioWin.SetWindowLongPtr(h, -8, pai);
                if (CorreioWin.GetWindow(h, 4) != pai)
                    throw new Win32Exception("O Windows não permitiu associar a janela do e-mail.");
                CorreioWin.SetWindowLong(h, -16, (estiloCorreio & ~0x40CF0000) | unchecked((int)0x80000000));
                int semBorda = -2; // DWMWA_COLOR_NONE
                CorreioWin.DwmSetWindowAttribute(h, 34, ref semBorda, sizeof(int));
                janelaCorreio = h;
                limitesCorreio = null;
                if (!UsandoCorreio) { AlternarCorreio(false); return; }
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
            LerEstadoDoCorreio();
            AjustarGeometriaCorreio();
            if (PreferenciasCorreio && aguardandoPreferencias)
            {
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
        if (fechada || ajustandoGeometriaCorreio || !UsandoCorreio ||
            janelaCorreio == 0 || !CorreioWin.IsWindow(janelaCorreio)) return;
        ajustandoGeometriaCorreio = true;
        try
        {
            // A janela embutida é uma janela do Windows por cima do Editor: com a lista da pesquisa geral ou um diálogo aberto, ela fica
            // escondida (o relógio volta aqui a cada tique e só a reexibe quando nada mais a encobre).
            if (CorreioEncoberto || (PreferenciasCorreio && aguardandoPreferencias))
            {
                OcultarPainelCorreio();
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
            int x = Math.Clamp(Px(canto.X), 0, areaEditor.Right);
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
            var caixa = (origem.X, origem.Y, largura, altura);
            if (limitesCorreio != caixa || !exibindoCorreio || !CorreioWin.IsWindowVisible(janelaCorreio) ||
                inicioCliente.X != origem.X || inicioCliente.Y != origem.Y ||
                cliente.Right != largura || cliente.Bottom != altura)
            {
                int larguraExterna = largura + externa.Right - externa.Left - cliente.Right;
                int alturaExterna = altura + externa.Bottom - externa.Top - cliente.Bottom;
                if (!CorreioWin.SetWindowPos(janelaCorreio, 0, origem.X - margemX, origem.Y - margemY,
                    larguraExterna, alturaExterna, 0x474)) return;
                // O contorno não cliente do Gecko não participa do layout do WinUI.
                // Recorte só esse contorno, preservando o tamanho e os cliques na área cliente.
                // 2026-12-04: cantos de raio 8 (na escala da tela), como os cartões do Editor; o recorte tira só os poucos pixels dos
                // quatro cantos, fora de qualquer controle do e-mail. A região arredondada exclui a última linha e a última coluna: +1.
                int diametro = 2 * Px(8);
                nint regiao = CorreioWin.CreateRoundRectRgn(margemX, margemY, margemX + largura + 1, margemY + altura + 1, diametro, diametro);
                if (regiao != 0 && CorreioWin.SetWindowRgn(janelaCorreio, regiao, true) == 0)
                    CorreioWin.DeleteObject(regiao);
                limitesCorreio = caixa;
                exibindoCorreio = true;
                if (destinoCorreioPendente is int indice)
                {
                    destinoCorreioPendente = null;
                    SelecionarDestinoCorreio(indice);
                }
            }
        }
        finally { ajustandoGeometriaCorreio = false; }
    }

    void OcultarPainelCorreio()
    {
        // Também quando o Thunderbird se mostrou sozinho (fim do arranque, aviso de mensagem) com o Editor achando-o escondido.
        if (janelaCorreio != 0 && (exibindoCorreio || CorreioWin.IsWindowVisible(janelaCorreio))) CorreioWin.ShowWindow(janelaCorreio, 0);
        exibindoCorreio = false;
        limitesCorreio = null;
    }

    // 2026-12-04: pop-ups do Editor que a janela embutida do e-mail cobriria (ela é uma janela do Windows acima do conteúdo XAML).
    int popupsSobreCorreio;

    /// <summary>Há algo do Editor que precisa ficar por cima do e-mail: um pedido explícito (<see cref="SuspenderCorreio"/>), a lista da
    /// pesquisa geral ou qualquer ContentDialog aberto na janela (os que não passam pelas Perguntas também contam).</summary>
    bool CorreioEncoberto =>
        popupsSobreCorreio > 0 || ListaGeralAberta ||
        (Raiz.XamlRoot is { } raiz && Microsoft.UI.Xaml.Media.VisualTreeHelper.GetOpenPopupsForXamlRoot(raiz)
            .Any(p => p.Child is Microsoft.UI.Xaml.Controls.ContentDialog));

    /// <summary>Esconde a janela embutida do e-mail antes de abrir um pop-up do Editor; cada chamada pede um <see cref="RetomarCorreio"/>.</summary>
    internal void SuspenderCorreio()
    {
        popupsSobreCorreio++;
        if (UsandoCorreio) OcultarPainelCorreio();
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
        [DllImport("user32")] internal static extern bool IsZoomed(nint h);
        [DllImport("user32")] internal static extern bool IsIconic(nint h);
        [DllImport("user32", EntryPoint="SetWindowLongPtrW")] internal static extern nint SetWindowLongPtr(nint h,int indice,nint valor);
        [DllImport("user32")] internal static extern int GetWindowLong(nint h,int n);
        [DllImport("user32")] internal static extern int SetWindowLong(nint h,int n,int v);
        [DllImport("user32")] internal static extern bool SetWindowPos(nint h,nint depois,int x,int y,int w,int altura,uint flags);
        [DllImport("user32")] internal static extern bool ShowWindow(nint h,int cmd);
        [DllImport("user32")] internal static extern bool PostMessage(nint h,uint msg,nint w,nint l);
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

