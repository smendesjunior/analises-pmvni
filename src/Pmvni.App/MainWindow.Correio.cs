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
    bool exibindoCorreio;

    void AlternarCorreio(bool ativo)
    {
        PainelDoCorreio.Visibility = ativo ? Visibility.Visible : Visibility.Collapsed;
        Faixa.Visibility = ativo ? Visibility.Collapsed : Visibility.Visible;
        limitesCorreio = null;
        if (!ativo)
        {
            if (janelaCorreio != 0) CorreioWin.ShowWindow(janelaCorreio, 0);
            exibindoCorreio = false;
            if (janelaCorreio != 0) relogioCorreio?.Stop();
            return;
        }
        if (TravaDeProgramas.Permitidos != null) return;
        if (processoCorreio == null || processoCorreio.HasExited) IniciarCorreio();
        else relogioCorreio?.Start();
    }

    void ReabrirCorreio(object sender, RoutedEventArgs e) => AlternarCorreio(true);

    void IniciarCorreio()
    {
        try
        {
            var pasta = Path.GetDirectoryName(Environment.ProcessPath)!;
            var exe = Path.Combine(pasta, "Correio", "thunderbird.exe");
            var perfil = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "PMVNI", "Correio", "Perfil");
            if (!File.Exists(exe) || !Directory.Exists(perfil))
                throw new IOException("Execute Instalar correio.cmd do complemento para preparar o perfil e o aplicativo.");
            processoCorreio?.Dispose();
            var info = new ProcessStartInfo(exe) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(exe)! };
            info.ArgumentList.Add("-no-remote");
            info.ArgumentList.Add("-profile");
            info.ArgumentList.Add(perfil);
            processoCorreio = Process.Start(info) ?? throw new IOException("O Windows não conseguiu iniciar o correio.");
            inicioCorreio = DateTime.UtcNow;
            EstadoDoCorreio.Text = "Abrindo e-mail…";
            AbrirCorreio.Visibility = Visibility.Collapsed;
            if (relogioCorreio == null)
            {
                relogioCorreio = DispatcherQueue.CreateTimer();
                relogioCorreio.Interval = TimeSpan.FromMilliseconds(200);
                relogioCorreio.Tick += (_, _) => AtualizarJanelaCorreio();
            }
            relogioCorreio.Start();
        }
        catch (Exception ex) { MostrarFalhaCorreio(ex.Message); }
    }

    void MostrarFalhaCorreio(string mensagem)
    {
        relogioCorreio?.Stop();
        EstadoDoCorreio.Text = mensagem;
        AbrirCorreio.Visibility = Visibility.Visible;
    }

    void AtualizarJanelaCorreio()
    {
        try
        {
            if (processoCorreio == null || processoCorreio.HasExited)
            {
                janelaCorreio = 0;
                exibindoCorreio = false;
                MostrarFalhaCorreio("O correio foi fechado. Se o perfil estiver em uso, feche a outra janela para reabrir aqui.");
                return;
            }
            if (janelaCorreio != 0 && !CorreioWin.IsWindow(janelaCorreio)) janelaCorreio = 0;
            if (janelaCorreio == 0)
            {
                nint h = CorreioWin.Principal(processoCorreio.Id);
                if (h == 0)
                {
                    if (DateTime.UtcNow - inicioCorreio > TimeSpan.FromSeconds(60))
                        EstadoDoCorreio.Text = "Aguardando a janela principal. Confira se o correio está solicitando uma confirmação.";
                    return;
                }
                var pai = WinRT.Interop.WindowNative.GetWindowHandle(this);
                estiloCorreio = CorreioWin.GetWindowLong(h,-16);
                CorreioWin.SetWindowLong(h,-16,(estiloCorreio & ~unchecked((int)0x80CF0000)) | 0x40000000);
                CorreioWin.SetParent(h,pai);
                if (CorreioWin.GetParent(h) != pai)
                {
                    CorreioWin.SetWindowLong(h,-16,estiloCorreio);
                    throw new Win32Exception("O Windows não permitiu encaixar a janela do correio.");
                }
                janelaCorreio = h;
                limitesCorreio = null;
                if (moduloAtual != Modulo.Correio) { AlternarCorreio(false); return; }
            }
            if (PainelDoCorreio.XamlRoot is not { } raiz || PainelDoCorreio.ActualWidth < 1 || PainelDoCorreio.ActualHeight < 1) return;
            var canto = PainelDoCorreio.TransformToVisual(Raiz).TransformPoint(default);
            int Px(double n) => (int)Math.Round(n * raiz.RasterizationScale);
            var caixa = (Px(canto.X), Px(canto.Y), Px(PainelDoCorreio.ActualWidth), Px(PainelDoCorreio.ActualHeight));
            if (limitesCorreio != caixa || !exibindoCorreio)
            {
                CorreioWin.SetWindowPos(janelaCorreio,0,caixa.Item1,caixa.Item2,caixa.Item3,caixa.Item4,0x70);
                limitesCorreio = caixa;
                exibindoCorreio = true;
            }
        }
        catch (Exception ex) { MostrarFalhaCorreio(ex.Message); }
    }

    void LiberarCorreio()
    {
        relogioCorreio?.Stop();
        if (janelaCorreio != 0 && CorreioWin.IsWindow(janelaCorreio))
        {
            CorreioWin.SetParent(janelaCorreio,0);
            CorreioWin.SetWindowLong(janelaCorreio,-16,estiloCorreio);
            CorreioWin.SetWindowPos(janelaCorreio,0,80,80,1000,700,0x70);
            CorreioWin.PostMessage(janelaCorreio,0x10,0,0);
        }
        janelaCorreio = 0;
        processoCorreio?.Dispose();
        processoCorreio = null;
    }

    static class CorreioWin
    {
        delegate bool Enumerador(nint h,nint estado);
        [DllImport("user32")] static extern bool EnumWindows(Enumerador callback,nint estado);
        [DllImport("user32")] static extern uint GetWindowThreadProcessId(nint h,out int pid);
        [DllImport("user32",CharSet=CharSet.Unicode)] static extern int GetClassName(nint h,StringBuilder classe,int tamanho);
        [DllImport("user32")] static extern nint GetWindow(nint h,uint cmd);
        [DllImport("user32")] static extern bool IsWindowVisible(nint h);
        [DllImport("user32")] internal static extern bool IsWindow(nint h);
        [DllImport("user32")] internal static extern nint GetParent(nint h);
        [DllImport("user32")] internal static extern nint SetParent(nint h,nint pai);
        [DllImport("user32")] internal static extern int GetWindowLong(nint h,int n);
        [DllImport("user32")] internal static extern int SetWindowLong(nint h,int n,int v);
        [DllImport("user32")] internal static extern bool SetWindowPos(nint h,nint depois,int x,int y,int w,int altura,uint flags);
        [DllImport("user32")] internal static extern bool ShowWindow(nint h,int cmd);
        [DllImport("user32")] internal static extern bool PostMessage(nint h,uint msg,nint w,nint l);
        internal static nint Principal(int pid)
        {
            nint found=0;
            EnumWindows((h,_) => {
                GetWindowThreadProcessId(h,out int owner);
                if (pid!=owner || !IsWindowVisible(h) || GetWindow(h,4)!=0) return true;
                var classe=new StringBuilder(80);
                GetClassName(h,classe,classe.Capacity);
                if (classe.ToString()!="MozillaWindowClass") return true;
                found=h;return false;
            },0);
            return found;
        }
    }
}

