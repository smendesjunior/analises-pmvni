using Microsoft.UI.Xaml.Controls;

namespace Pmvni.App;

public sealed partial class MainWindow
{
    // Um seletor pode devolver o resultado depois de o analista mudar de PDF ou de conversa.
    bool PodeAplicarEscolhaPdf(HistoricoPdf sessao, int conversa) =>
        !fechada && moduloAtual==Modulo.Pdf && prontoPdf && !abrindoPdf &&
        sessao==historicoPdf && sessao.Conversa==conversa && consultaPdf==null && aberturaReferenciaPdf==null;

    async Task<bool> SelecionarAnexosPdfAsync(string nome)
    {
        var sessao = historicoPdf;
        var conversa = sessao.Conversa;
        var principal = caminhoPdf;
        var pasta=nome=="Processo completo"?processoEscolhido?.Pasta:Path.GetDirectoryName(caminhoPdf);
        if(string.IsNullOrEmpty(pasta)){StatusPdf.Text="Selecione o processo na página Processos.";return false;}
        var caminhos=await Task.Run(()=>Directory.EnumerateFiles(pasta,"*.pdf",new EnumerationOptions {
            IgnoreInaccessible=true,RecurseSubdirectories=true,AttributesToSkip=FileAttributes.ReparsePoint })
            .Where(f=>!string.Equals(f,principal,StringComparison.OrdinalIgnoreCase)).Take(300).ToList());
        if (!PodeAplicarEscolhaPdf(sessao,conversa)) return false;
        if(caminhos.Count==0){StatusPdf.Text="Nenhum PDF adicional nesta pasta. Para incluir as outras páginas, use PDF completo.";return false;}
        var selecionados = await PerguntarAnexosPdfAsync(nome, caminhos.Select(f=>Path.GetRelativePath(pasta,f)).ToArray());
        if (selecionados.Count == 0 || !PodeAplicarEscolhaPdf(sessao, conversa)) return false;
        documentosPdf.Clear();
        foreach (var relativo in selecionados) documentosPdf[relativo] = Path.Combine(pasta, relativo);
        return true;
    }

    async Task<IReadOnlyList<string>> PerguntarAnexosPdfAsync(string nome, string[] caminhosRelativos)
    {
        var lista=new ListView {ItemsSource=caminhosRelativos,SelectionMode=ListViewSelectionMode.Multiple,MaxHeight=340};
        var bloco=new StackPanel { Spacing=8 };
        bloco.Children.Add(TextoDaPrancha("Selecione os PDFs cujo texto pode acompanhar a próxima pergunta. O limite conjunto é de 40 mil caracteres. Confira os nomes antes de enviar."));
        bloco.Children.Add(lista);
        var d=new ContentDialog {XamlRoot=Raiz.XamlRoot,Title=nome,Content=bloco,PrimaryButtonText="Incluir",CloseButtonText="Cancelar",IsPrimaryButtonEnabled=false};
        lista.SelectionChanged += (_, _) => d.IsPrimaryButtonEnabled = lista.SelectedItems.Count > 0;
        return await filaDialogos.MostrarAsync(d, Glifos.Anexar) == ContentDialogResult.Primary
            ? lista.SelectedItems.Cast<string>().ToArray() : [];
    }

    async Task<List<object>> ExtrairAnexosPdfAsync((string Caminho, string Nome)[] arquivos,CancellationToken ct)
    {
        List<object> dados=[];
        if(arquivos.Length==0)return dados;
        var extrator=await CriarExtratorLegislacaoAsync();
        try
        {
            foreach(var (caminho,arquivo) in arquivos)
            {
                ct.ThrowIfCancellationRequested();
                StatusPdf.Text="Lendo "+arquivo+"…";
                var resultado=await extrator.ExtrairAsync(caminho,null,ct);
                int restante=40000/arquivos.Length;
                var paginas=new List<object>();
                int pag=0;
                foreach(var texto in resultado.TextoPorPagina)
                {
                    if(restante<=0)break;
                    paginas.Add(new {pagina=++pag, trecho=texto[..Math.Min(restante,texto.Length)]});
                    restante-=texto.Length+10;
                }
                dados.Add(new {arquivo,paginas,total=resultado.Paginas,parcial=restante<=0,semTexto=resultado.PaginasSemTexto.Count});
            }
        }
        finally { if(extrator is IAsyncDisposable d)await d.DisposeAsync(); }
        return dados;
    }
}
