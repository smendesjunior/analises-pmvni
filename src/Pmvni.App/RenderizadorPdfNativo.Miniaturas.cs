using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using Microsoft.Graphics.Canvas;
using Windows.Data.Pdf;
using Windows.Graphics.Imaging;

namespace Pmvni.App;

// Interação do Windows.Data.Pdf com o dispositivo Direct2D do Win2D.
// As estruturas e interfaces vêm de windows.data.pdf.interop.h,
// windows.graphics.directx.direct3d11.interop.h e Microsoft.Graphics.Canvas.native.h.
internal static partial class RenderizadorPdfNativo
{
    static readonly Guid AcessoDxgi = new("A9B3D012-3DF2-4EE3-B8D1-8695F457D3C1");
    static readonly Guid DispositivoDxgi = new("54EC77FA-1377-44E6-8C32-88FD5F44C84C");
    static readonly Guid RecursoWin2D = new("5F10688D-EA55-4D55-A3B0-4DDB55C0C20A");
    static readonly Guid ContextoD2D = new("E8F7FE7A-191C-466D-AD95-975678BDA998");

    [StructLayout(LayoutKind.Sequential)]
    struct Parametros
    {
        public float Esquerda, Topo, Direita, Base;
        public uint Largura, Altura;
        public float R, G, B, A;
        public byte IgnorarAltoContraste;
    }

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("Windows.Data.Pdf.dll", ExactSpelling = true)]
    static extern int PdfCreateRenderer(nint dispositivo, out nint renderizador);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    delegate int GetInterface(nint acesso, in Guid iid, out nint dispositivo);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    delegate int GetNativeResource(nint recurso, nint dispositivo, float dpi, in Guid iid, out nint contexto);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    delegate int RenderPageToDeviceContext(nint renderizador, nint pagina, nint contexto, in Parametros parametros);

    // Interfaces IUnknown. As entradas 0 a 2 são QueryInterface, AddRef e Release.
    static T Metodo<T>(nint objeto, int indice) where T : Delegate =>
        Marshal.GetDelegateForFunctionPointer<T>(Marshal.ReadIntPtr(Marshal.ReadIntPtr(objeto), indice * IntPtr.Size));

    static nint Ponteiro(object objeto) => ((WinRT.IWinRTObject)objeto).NativeObject.ThisPtr;

    // GetSharedDevice conserva uma referência fraca. Manter o mesmo dispositivo enquanto o
    // Editor está aberto evita recriar o Direct3D e os seus eventos para cada prévia. O
    // Win2D substitui o dispositivo compartilhado se o driver o invalidar.
    static CanvasDevice? dispositivoAtual;

    internal static SoftwareBitmap Miniatura(this PdfPage pagina, int largura, int altura)
    {
        utilizado = true;
        // Para uma superfície de até 96 px o renderizador por software evita reservar
        // outro dispositivo na GPU e independe do driver instalado.
        dispositivoAtual = CanvasDevice.GetSharedDevice(true);
        using var superficie = new CanvasRenderTarget(dispositivoAtual, largura, altura, 96);
        using (var sessao = superficie.CreateDrawingSession())
        {
            sessao.Clear(Windows.UI.Color.FromArgb(255, 255, 255, 255));
            Desenhar(dispositivoAtual, sessao, pagina, largura, altura);
        }
        var pixels = superficie.GetPixelBytes();
        return SoftwareBitmap.CreateCopyFromBuffer(pixels.AsBuffer(), BitmapPixelFormat.Bgra8,
            largura, altura, BitmapAlphaMode.Premultiplied);
    }

    static void Desenhar(CanvasDevice dispositivo, CanvasDrawingSession sessao, PdfPage pagina, int largura, int altura)
    {
        var parametros = new Parametros
        {
            Largura = (uint)largura, Altura = (uint)altura,
            R = 1, G = 1, B = 1, A = 1, IgnorarAltoContraste = 1
        };
        nint acesso = 0, dxgi = 0, recurso = 0, contexto = 0, renderizador = 0;
        try
        {
            Marshal.ThrowExceptionForHR(Marshal.QueryInterface(Ponteiro(dispositivo), in AcessoDxgi, out acesso));
            Marshal.ThrowExceptionForHR(Metodo<GetInterface>(acesso, 3)(acesso, in DispositivoDxgi, out dxgi));
            Marshal.ThrowExceptionForHR(Marshal.QueryInterface(Ponteiro(sessao), in RecursoWin2D, out recurso));
            Marshal.ThrowExceptionForHR(Metodo<GetNativeResource>(recurso, 3)(recurso, 0, 0, in ContextoD2D, out contexto));
            Marshal.ThrowExceptionForHR(PdfCreateRenderer(dxgi, out renderizador));
            // IPdfRendererNative define RenderPageToSurface (3) antes de RenderPageToDeviceContext.
            Marshal.ThrowExceptionForHR(Metodo<RenderPageToDeviceContext>(renderizador, 4)(
                renderizador, Ponteiro(pagina), contexto, in parametros));
        }
        finally
        {
            if (renderizador != 0) Marshal.Release(renderizador);
            if (contexto != 0) Marshal.Release(contexto);
            if (recurso != 0) Marshal.Release(recurso);
            if (dxgi != 0) Marshal.Release(dxgi);
            if (acesso != 0) Marshal.Release(acesso);
            GC.KeepAlive(pagina);
            GC.KeepAlive(sessao);
            GC.KeepAlive(dispositivo);
        }
    }
}
