using System.Buffers;
using System.Runtime.InteropServices;

namespace Pmvni.App;

/// <summary>Sombra e contorno do WinStatusBar adaptados ao Editor. Uso na thread da janela.</summary>
internal sealed class SombraDeJanela(nint hwnd) : IDisposable
{
    const int Alcance = 44;
    const uint WS_POPUP = 0x80000000, WS_EX_LAYERED = 0x80000, WS_EX_TRANSPARENT = 0x20,
        WS_EX_TOOLWINDOW = 0x80, WS_EX_NOACTIVATE = 0x08000000, WS_EX_TOPMOST = 0x8;
    const uint SWP_NOSIZE = 1, SWP_NOZORDER = 4, SWP_NOACTIVATE = 0x10, SWP_SHOWWINDOW = 0x40,
        SWP_NOOWNERZORDER = 0x200, ULW_ALPHA = 2;

    nint janela;
    (int Largura, int Altura, int Raio, int RaioInferior, double Escala, bool Escuro) textura;
    int esquerda, topo;
    bool visivel, encerrada;

    // O Windows pode ter destruído o popup junto com o dono antes de recebermos Closed.
    bool PertenceAoEditor => janela != 0 && hwnd != 0 && GetWindow(janela, 4 /* GW_OWNER */) == hwnd;

    static bool CoordenadasValidas(int x, int y, int largura, int altura, int margem) =>
        x >= int.MinValue + margem && y >= int.MinValue + margem &&
        (long)x + largura + margem <= int.MaxValue && (long)y + altura + margem <= int.MaxValue;

    internal bool Posicionar(int x, int y, int largura, int altura, int raio, int raioInferior, double escala, bool escuro)
    {
        if (encerrada) return false;
        try
        {
            if (largura < 1 || altura < 1 || !double.IsFinite(escala) || !IsWindow(hwnd) ||
                !Movimento.TransparenciaPermitida) return Falhou();

            escala = Math.Clamp(escala, 1, 4);
            int margem = (int)Math.Ceiling(Alcance * escala);
            // Até 256 MiB por DIB, inclusive ao arrastar a janela entre monitores.
            if ((largura + 2L * margem) * (altura + 2L * margem) > 64L * 1024 * 1024 ||
                !CoordenadasValidas(x, y, largura, altura, margem))
                return Falhou();

            if (!PertenceAoEditor)
            {
                visivel = false;
                textura = default;
                uint sobreposta = (uint)(GetWindowLongPtrW(hwnd, -20 /* GWL_EXSTYLE */) & WS_EX_TOPMOST);
                janela = CreateWindowExW(WS_EX_LAYERED | WS_EX_TRANSPARENT | WS_EX_TOOLWINDOW |
                    WS_EX_NOACTIVATE | sobreposta, "STATIC", "", WS_POPUP, 0, 0, 0, 0, hwnd, 0, GetModuleHandleW(null), 0);
                if (janela == 0) return false;
                // O DWM não deve emoldurar ou animar a superfície auxiliar.
                int desativar = 1, semCor = -2;
                DwmSetWindowAttribute(janela, 2, ref desativar, sizeof(int)); // DWMNCRP_DISABLED
                DwmSetWindowAttribute(janela, 3, ref desativar, sizeof(int)); // TRANSITIONS_FORCEDISABLED
                DwmSetWindowAttribute(janela, 33, ref desativar, sizeof(int)); // DWMWCP_DONOTROUND
                DwmSetWindowAttribute(janela, 34, ref semCor, sizeof(int)); // DWMWA_COLOR_NONE
            }

            x -= margem;
            y -= margem;
            int limite = Math.Min(largura, altura) / 2;
            raio = Math.Clamp(raio, 0, limite);
            raioInferior = Math.Clamp(raioInferior, 0, limite);
            var nova = (largura, altura, raio, raioInferior, escala, escuro);
            if (textura != nova)
            {
                if (!Desenhar(x, y, largura, altura, raio, raioInferior, margem, escala, escuro)) return Falhou();
                textura = nova;
                (esquerda, topo) = (x, y); // UpdateLayeredWindow já moveu a superfície.
            }
            return Reposicionar(x, y);
        }
        catch (Exception erro) when (erro is ExternalException or OutOfMemoryException or
            DllNotFoundException or EntryPointNotFoundException)
        {
            return Falhou();
        }
    }

    // Só desloca a superfície existente. Não recrie nem reexiba uma sombra oculta durante o arraste.
    internal bool Mover(int x, int y)
    {
        if (encerrada || !visivel || !PertenceAoEditor) return false;
        int margem = (int)Math.Ceiling(Alcance * textura.Escala);
        if (!CoordenadasValidas(x, y, textura.Largura, textura.Altura, margem)) return Falhou();
        return Reposicionar(x - margem, y - margem);
    }

    bool Reposicionar(int x, int y)
    {
        if (visivel && esquerda == x && topo == y) return true;
        uint flags = SWP_NOSIZE | SWP_NOZORDER | SWP_NOOWNERZORDER | SWP_NOACTIVATE;
        if (!visivel) flags |= SWP_SHOWWINDOW;
        if (!SetWindowPos(janela, 0, x, y, 0, 0, flags)) return Falhou();
        (esquerda, topo) = (x, y);
        visivel = true;
        return true;
    }

    bool Falhou()
    {
        Ocultar();
        return false;
    }

    internal void Ocultar()
    {
        if (visivel && PertenceAoEditor) ShowWindow(janela, 0 /* SW_HIDE */);
        visivel = false;
    }

    public void Dispose()
    {
        if (encerrada) return;
        encerrada = true;
        Ocultar();
        if (PertenceAoEditor) DestroyWindow(janela);
        janela = 0;
    }

    bool Desenhar(int x, int y, int largura, int altura, int raio, int raioInferior, int margem, double escala, bool escuro)
    {
        var tamanho = new Par { X = largura + 2 * margem, Y = altura + 2 * margem };
        var info = new CabecalhoBitmap
        {
            Tamanho = (uint)Marshal.SizeOf<CabecalhoBitmap>(), Largura = tamanho.X, Altura = -tamanho.Y,
            Planos = 1, Bits = 32 // BI_RGB, linhas de cima para baixo
        };
        nint dc = CreateCompatibleDC(0);
        if (dc == 0) return false;
        nint bitmap = 0, anterior = 0;
        try
        {
            bitmap = CreateDIBSection(dc, ref info, 0, out var pixels, 0, 0);
            if (bitmap == 0 || pixels == 0) return false;
            Preencher(pixels, largura, altura, raio, raioInferior, margem, escala, escuro);
            anterior = SelectObject(dc, bitmap);
            if (anterior == 0 || anterior == -1) return false;
            var destino = new Par { X = x, Y = y };
            var origem = new Par();
            var mistura = new Mistura { Opacidade = 255, Formato = 1 }; // AC_SRC_ALPHA
            return UpdateLayeredWindow(janela, 0, ref destino, ref tamanho, dc, ref origem, 0, ref mistura, ULW_ALPHA);
        }
        finally
        {
            if (anterior != 0 && anterior != -1) SelectObject(dc, anterior);
            DeleteDC(dc);
            if (bitmap != 0) DeleteObject(bitmap);
        }
    }

    // Uma única linha gerenciada. Calcular só o contorno esquerdo e espelhá-lo.
    // Nas laterais retas a mesma linha, com o interior transparente, serve para toda a faixa.
    static void Preencher(nint pixels, int largura, int altura, int raioSuperior, int raioInferior,
        int margem, double escala, bool escuro)
    {
        int passo = largura + 2 * margem;
        double centro = altura / 2d, deslocamento = 9 * escala;
        var linha = ArrayPool<int>.Shared.Rent(passo);
        try
        {
            bool repetida = false;
            for (int i = 0; i < altura + 2 * margem; i++)
            {
                double y = i + .5 - margem - centro;
                // Cada arco ocupa no máximo meia altura. O trecho reto é comum aos dois.
                int raio = y < 0 ? raioSuperior : raioInferior;
                int borda = margem + raio;
                double reta = centro - raio;
                double dy = Math.Max(0, Math.Abs(y) - reta);
                double sombraY = Math.Max(0, Math.Abs(y - deslocamento) - reta);
                bool lateral = dy == 0 && sombraY == 0 && raio > 0;
                if (!lateral || !repetida)
                {
                    linha.AsSpan(0, passo).Clear();
                    for (int j = 0; j < borda; j++)
                    {
                        double dx = borda - j - .5;
                        double distancia = Math.Sqrt(dx * dx + dy * dy) - raio;
                        if (distancia <= -1.5) break;
                        double sombra = Math.Sqrt(dx * dx + sombraY * sombraY) - raio;
                        linha[j] = linha[passo - 1 - j] = Pixel(distancia, sombra, escala, escuro);
                    }
                    if (Math.Abs(y) > centro - 1.5)
                        linha.AsSpan(borda, largura - 2 * raio).Fill(Pixel(Math.Abs(y) - centro,
                            Math.Abs(y - deslocamento) - centro, escala, escuro));
                }
                repetida = lateral;
                Marshal.Copy(linha, 0, pixels + i * passo * sizeof(int), passo);
            }
        }
        finally { ArrayPool<int>.Shared.Return(linha); }
    }

    // BGRA pré-multiplicado. O filete interno é discreto sobre o acrílico e a parte externa
    // compõe a transição do arco com a penumbra, como na conversa do WinStatusBar.
    static int Pixel(double distancia, double sombra, double escala, bool escuro)
    {
        double cobertura = Math.Max(0, 1 - Math.Abs(distancia + .5)) * (distancia <= -.5 ? .14 : .72);
        double alfa = 255 * cobertura;
        if (distancia > -.5)
        {
            double d = Math.Max(0, distancia / escala), k = Math.Max(0, sombra / escala);
            double intensidade = 18 * Math.Exp(-d * d / 520) + 29 * Math.Exp(-k * k / 240);
            alfa += (1 - cobertura) * intensidade * Math.Clamp((Alcance - d) / 5, 0, 1);
        }
        int a = (int)Math.Round(alfa) << 24;
        if (cobertura == 0) return a;
        int r = (int)Math.Round(cobertura * (escuro ? 69 : 250));
        int g = (int)Math.Round(cobertura * (escuro ? 70 : 251));
        int b = (int)Math.Round(cobertura * (escuro ? 77 : 253));
        return a | r << 16 | g << 8 | b;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct Par { public int X, Y; }

    [StructLayout(LayoutKind.Sequential)]
    struct Mistura { public byte Operacao, Opcoes, Opacidade, Formato; }

    [StructLayout(LayoutKind.Sequential)]
    struct CabecalhoBitmap
    {
        public uint Tamanho;
        public int Largura, Altura;
        public ushort Planos, Bits;
        public uint Compressao, TamanhoImagem;
        public int ResolucaoX, ResolucaoY;
        public uint CoresUsadas, CoresImportantes;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    static extern nint GetModuleHandleW(string? nome);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    static extern nint CreateWindowExW(uint estilos, string classe, string nome, uint estilo, int x, int y,
        int largura, int altura, nint dono, nint menu, nint instancia, nint dados);
    [DllImport("user32.dll")] static extern nint GetWindowLongPtrW(nint janela, int indice);
    [DllImport("user32.dll")] static extern nint GetWindow(nint janela, uint comando);
    [DllImport("user32.dll")] static extern bool IsWindow(nint janela);
    [DllImport("user32.dll")] static extern bool DestroyWindow(nint janela);
    [DllImport("user32.dll")] static extern bool ShowWindow(nint janela, int comando);
    [DllImport("user32.dll")] static extern bool SetWindowPos(nint janela, nint apos, int x, int y, int largura, int altura, uint opcoes);
    [DllImport("user32.dll")] static extern bool UpdateLayeredWindow(nint janela, nint dcDestino, ref Par destino,
        ref Par tamanho, nint dc, ref Par origem, uint cor, ref Mistura mistura, uint opcoes);
    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(nint janela, int atributo, ref int valor, int tamanho);
    [DllImport("gdi32.dll")] static extern nint CreateCompatibleDC(nint dc);
    [DllImport("gdi32.dll")] static extern bool DeleteDC(nint dc);
    [DllImport("gdi32.dll")] static extern nint CreateDIBSection(nint dc, ref CabecalhoBitmap info, uint uso,
        out nint pixels, nint secao, uint deslocamento);
    [DllImport("gdi32.dll")] static extern nint SelectObject(nint dc, nint objeto);
    [DllImport("gdi32.dll")] static extern bool DeleteObject(nint objeto);
}
