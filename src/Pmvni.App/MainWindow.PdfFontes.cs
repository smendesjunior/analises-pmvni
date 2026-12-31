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
        var processo = nome == "Processo completo";
        var pasta = processo ? processoEscolhido?.Pasta : pdfDoDisco ? Path.GetDirectoryName(principal) : null;
        if (!processo && !pdfDoDisco) { StatusPdf.Text = "Abra uma prancha salva em disco para incluir outros PDFs da pasta."; return false; }
        if(string.IsNullOrEmpty(pasta)){StatusPdf.Text="Selecione o processo na página Processos.";return false;}
        if (processo && (!pdfDoDisco || !await Task.Run(() => ArquivosDaPrancha.ArquivoDaPasta(pasta, principal))))
        {
            if (!PodeAplicarEscolhaPdf(sessao, conversa) || !await Perguntas.Atual.ConfirmarAsync("Conferir a pasta do processo",
                $"O PDF aberto não pertence à pasta selecionada ou veio de um anexo.\n\nPDF aberto · {principal}\nPasta selecionada · {pasta}\n\nDeseja escolher fontes dessa pasta?",
                "Escolher fontes", "Cancelar") || !PodeAplicarEscolhaPdf(sessao, conversa)) return false;
        }
        var leitura = await Task.Run(() => ArquivosDaPrancha.Listar(pasta, principal));
        var caminhos = leitura.Caminhos;
        if (!PodeAplicarEscolhaPdf(sessao,conversa)) return false;
        if(caminhos.Count==0){StatusPdf.Text="Nenhum PDF adicional nesta pasta. Para incluir as outras páginas, use PDF completo." + leitura.Aviso;return false;}
        var selecionados = await PerguntarAnexosPdfAsync(nome, caminhos.Select(f=>Path.GetRelativePath(pasta,f)).ToArray(), pasta + leitura.Aviso);
        if (selecionados.Count == 0 || !PodeAplicarEscolhaPdf(sessao, conversa)) return false;
        documentosPdf.Clear();
        foreach (var relativo in selecionados) documentosPdf[relativo] = Path.Combine(pasta, relativo);
        return true;
    }

    async Task<IReadOnlyList<string>> PerguntarAnexosPdfAsync(string nome, string[] caminhosRelativos, string? origem = null, bool abrir = false)
    {
        var lista=new ListView {ItemsSource=caminhosRelativos,SelectionMode=abrir ? ListViewSelectionMode.Single : ListViewSelectionMode.Multiple,MaxHeight=340};
        var bloco=new StackPanel { Spacing=8 };
        if (origem != null) bloco.Children.Add(TextoDaPrancha($"{caminhosRelativos.Length} PDFs em {origem}"));
        if (!abrir) bloco.Children.Add(TextoDaPrancha("Selecione os PDFs para a próxima pergunta. A leitura divide 40 mil caracteres e 400 páginas entre arquivos de até 512 MB no total. Confira os nomes antes de enviar."));
        bloco.Children.Add(lista);
        var d=new ContentDialog {XamlRoot=Raiz.XamlRoot,Title=nome,Content=bloco,PrimaryButtonText=abrir ? "Abrir" : "Incluir",CloseButtonText="Cancelar",IsPrimaryButtonEnabled=false};
        lista.SelectionChanged += (_, _) => d.IsPrimaryButtonEnabled = abrir ? lista.SelectedItem is string : lista.SelectedItems.Count > 0;
        if (await filaDialogos.MostrarAsync(d, Glifos.Anexar) != ContentDialogResult.Primary) return [];
        if (abrir) return lista.SelectedItem is string arquivo ? [arquivo] : [];
        return lista.SelectedItems.Cast<string>().ToArray();
    }

    async Task<List<object>> ExtrairAnexosPdfAsync((string Caminho, string Nome)[] arquivos,CancellationToken ct)
    {
        List<object> dados=[];
        if(arquivos.Length==0)return dados;
        const int paginasMaximas = 400;
        if (arquivos.Length > paginasMaximas) throw new InvalidDataException("Escolha até 400 PDFs por pergunta.");
        await Task.Run(() =>
        {
            long restante = 512L * 1024 * 1024;
            foreach (var (caminho, _) in arquivos)
            {
                ct.ThrowIfCancellationRequested();
                restante -= new FileInfo(caminho).Length;
                if (restante < 0) throw new InvalidDataException("Os anexos ultrapassam 512 MB. Selecione menos PDFs por pergunta.");
            }
        }, ct);
        var extrator=await CriarExtratorLegislacaoAsync();
        try
        {
            if (extrator is not Pmvni.Composicao.Web.Legislacao.ExtratorPdfJs leitor)
                throw new InvalidOperationException("O leitor de trechos dos PDFs não está disponível.");
            foreach(var (caminho,arquivo) in arquivos)
            {
                ct.ThrowIfCancellationRequested();
                StatusPdf.Text="Lendo "+arquivo+"…";
                var (resultado, total, parcial) = await leitor.ExtrairTrechoAsync(caminho,
                    40000 / arquivos.Length, paginasMaximas / arquivos.Length, ct);
                ct.ThrowIfCancellationRequested();
                var paginas = resultado.TextoPorPagina.Select((trecho, i) => new { pagina = i + 1, trecho }).ToArray();
                dados.Add(new {arquivo,paginas,total,parcial,semTexto=resultado.PaginasSemTexto.Count});
            }
        }
        finally { if(extrator is IAsyncDisposable d)await d.DisposeAsync(); }
        return dados;
    }
}
