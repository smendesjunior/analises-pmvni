using Microsoft.Web.WebView2.Core;
using Microsoft.UI.Xaml;
using Pmvni.Acompanhamento;

namespace Pmvni.App;

public sealed partial class MainWindow
{
    CancellationTokenSource? consultaGedAtiva;

    Window? janelaConsultaGed;
    PaginaSites? paginaConsultaGed;

    async Task<CoreWebView2> NavegadorConsultaGedAsync(CancellationToken ct)
    {
        if (paginaConsultaGed is null)
        {
            var pagina = new PaginaSites();
            var janela = new Window { Title = "Documentos do GED", Content = pagina };
            AplicarIconeDaJanela(janela);
            janela.AppWindow.Resize(new Windows.Graphics.SizeInt32(1060, 780));
            janelaConsultaGed = janela;
            paginaConsultaGed = pagina;
            janela.Closed += (_, _) =>
            {
                consultaGedAtiva?.Cancel();
                pagina.FecharNavegadores();
                paginaConsultaGed = null;
                janelaConsultaGed = null;
                titulosGedAlvaras.Clear();
                if (!fechada) FiltrarAlvaras();
            };
            // Cria a superfície de navegação sem tirar o foco da linha escolhida.
            janela.AppWindow.Show(false);
            await pagina.MostrarAsync(Modulo.Essencial).WaitAsync(ct);
        }
        return await paginaConsultaGed!.ObterAsync(Modulo.Essencial).WaitAsync(ct);
    }

    /// <summary>O login guardado do Essencial (Ajustes), o mesmo que o módulo Essencial e o BCI usam para entrar sozinhos.</summary>
    Task<bool> EntrarNoGedAsync(CoreWebView2 core) =>
        paginaConsultaGed?.EntrarSozinhoAsync(Modulo.Essencial, core) ?? Task.FromResult(false);

    void LimparConsultaGed()
    {
        consultaGedAtiva?.Cancel();
        janelaConsultaGed?.Close();
        titulosGedAlvaras.Clear();
        FiltrarAlvaras();
    }

    async Task<IReadOnlyList<string>> ListarDocumentosGedAsync(LinhaAlvara linha)
    {
        var titulos = await ExecutarNoGedAsync(linha, (core, numero, ano, ct) => ConsultaGed.ListarAsync(core, numero, ano, () => EntrarNoGedAsync(core), ct));
        janelaConsultaGed?.AppWindow.Hide();
        return titulos;
    }

    async Task AbrirDocumentoGedAsync(LinhaAlvara linha, int indice)
    {
        await ExecutarNoGedAsync(linha, async (core, numero, ano, ct) =>
        {
            await ConsultaGed.AbrirAsync(core, numero, ano, indice, () => EntrarNoGedAsync(core), ct);
            return true;
        });
    }

    async Task<T> ExecutarNoGedAsync<T>(LinhaAlvara linha, Func<CoreWebView2, string, int, CancellationToken, Task<T>> acao)
    {
        if (IndiceAlfresco.IdentificarProtocolo(linha.Alvara) is not { } protocolo || protocolo.Ano < ConsultaGed.AnoInicial)
            throw new InvalidOperationException("O GED precisa de um protocolo válido, com número e ano a partir de " + ConsultaGed.AnoInicial + ".");
        if (consultaGedAtiva is not null)
            throw new InvalidOperationException("Aguarde a consulta ao GED em andamento e tente novamente.");

        using var tempo = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        using var prazo = CancellationTokenSource.CreateLinkedTokenSource(tempo.Token);
        consultaGedAtiva = prazo;
        try
        {
            var core = await NavegadorConsultaGedAsync(prazo.Token);
            var resultado = await acao(core, protocolo.Numero.ToString(System.Globalization.CultureInfo.InvariantCulture), protocolo.Ano, prazo.Token);
            prazo.Token.ThrowIfCancellationRequested();
            return resultado;
        }
        catch (SessaoGedNecessariaException) when (!fechada)
        {
            janelaConsultaGed?.Activate();
            throw;
        }
        catch (OperationCanceledException) when (!fechada && tempo.IsCancellationRequested)
        {
            throw new TimeoutException("O GED demorou a responder. Confira a conexão e tente novamente.");
        }
        finally
        {
            consultaGedAtiva = null;
        }
    }
}
