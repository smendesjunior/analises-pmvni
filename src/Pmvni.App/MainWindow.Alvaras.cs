using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Pmvni.Acompanhamento;
using Pmvni.Imoveis;
using Pmvni.Revisao;
using System.Text.RegularExpressions;

namespace Pmvni.App;

/// <summary>Consulta de alvarás (2026-12-02): a "LISTA DE ALVARÁ" mais recente da pasta do cadastro do kit (ListaAlvaras), lida fora da
/// thread da janela e relida quando o arquivo muda. A pesquisa (texto e ano) filtra a tabela; Enter ou o botão Pesquisar aplicam. Só consulta.</summary>
public sealed partial class MainWindow
{
    PaginaAlvaras Al => PaginaDeAlvaras;

    async Task<int> EscolherImovelDoAlvaraAsync(LinhaAlvara linha, IReadOnlyList<string> imoveis)
    {
        var lista = new ListView { MaxHeight = 350, SelectionMode = ListViewSelectionMode.Single,
            ItemsSource = imoveis, SelectedIndex = imoveis.Count == 1 ? 0 : -1 };
        var dialogo = new ContentDialog { Title = $"Localizar imóvel · {linha.Numero}{linha.SufixoAno}",
            Content = lista, PrimaryButtonText = "Mostrar no mapa", CloseButtonText = "Cancelar", IsPrimaryButtonEnabled = lista.SelectedIndex >= 0 };
        lista.SelectionChanged += (_, _) => dialogo.IsPrimaryButtonEnabled = lista.SelectedIndex >= 0;
        return await filaDialogos.MostrarAsync(dialogo, Glifos.Mapa) == ContentDialogResult.Primary ? lista.SelectedIndex : -1;
    }

    IReadOnlyList<Alvara> alvaras = [];
    string? arquivoAlvaras;
    DateTime marcaAlvaras;
    bool lendoAlvaras;
    IndiceAlfresco? indiceAlfresco;
    Dictionary<string, DadosImovelAlfresco> dadosPdfAlvaras = new(StringComparer.OrdinalIgnoreCase);
    string? raizDoIndiceAlfresco;
    (string Raiz, DateTime LidoUtc, Task<Leitura<Processo>> Leitura)? pastasExplorerAlvaras;
    bool abrindoExplorerAlvara;
    CancellationTokenSource? leituraDoIndice;
    PastasDaBase? pastasDoIndice;
    TaskCompletionSource? nomesAlfrescoPendentes;
    bool escolhendoFiltrosAlvaras;
    readonly Dictionary<(int Numero, int Ano), IReadOnlyList<string>> titulosGedAlvaras = [];

    void IniciarPaginaAlvaras()
    {
        var p = Al;
        p.BotaoPesquisar.Click += (_, _) => FiltrarAlvaras();
        p.CaixaPesquisa.KeyDown += (_, e) =>
        {
            if (e.Key != Windows.System.VirtualKey.Enter) return;
            e.Handled = true;
            FiltrarAlvaras();
        };
        // Apagar tudo mostra a lista inteira de novo, sem precisar do botão.
        p.CaixaPesquisa.TextChanged += (_, _) => { if (p.CaixaPesquisa.Text.Length == 0) FiltrarAlvaras(); };
        p.CaixaAno.SelectionChanged += (_, _) => FiltrarAlvaras();
        p.CaixaDocumentos.SelectionChanged += (_, _) => FiltrarAlvaras();
        p.LimparFiltros.Click += (_, _) =>
        {
            escolhendoFiltrosAlvaras = true;
            p.CaixaPesquisa.Text = "";
            p.CaixaAno.SelectedIndex = 0;
            p.CaixaDocumentos.SelectedIndex = 0;
            escolhendoFiltrosAlvaras = false;
            FiltrarAlvaras();
        };
        p.MapaEscolhido += linha => Soltar(() => LocalizarAlvaraNoMapaAsync(linha));
        p.MostrarDialogo = d => filaDialogos.MostrarAsync(d, Glifos.Documento);
        p.ListarGed = ListarDocumentosGedAsync;
        p.AbrirGed = AbrirDocumentoGedAsync;
        p.FalhaGed += (titulo, motivo) => AvisarAlvaras(InfoBarSeverity.Warning, titulo, motivo);
        p.ConsultaGedConcluida += linha =>
        {
            if (linha.Identificacao is { } id && linha.Ged is { } titulos) titulosGedAlvaras[id] = titulos;
            p.Aviso.IsOpen = false;
        };
        // A lista foi refeita no meio da consulta (índice do Alfresco pronto, filtro): a linha nova recebe o resultado.
        p.ConsultaGedEncerrada += linha =>
        {
            if (!fechada && p.Lista.ItemsSource is List<LinhaAlvara> atuais && !atuais.Contains(linha)) FiltrarAlvaras();
        };
        p.DocumentosFechados += () => { if (p.CaixaDocumentos.SelectedIndex > 0) FiltrarAlvaras(); };
        p.ExplorerEscolhido += (linha, relativo) => Soltar(() => AbrirExplorerAlvaraAsync(linha, relativo));
        p.PdfEscolhido += caminho => Soltar(() => AbrirPdfAlvaraAsync(caminho));
        Closed += (_, _) => leituraDoIndice?.Cancel();
        p.Vazio.ComandoEscolhido += async id => await ExecutarComandoAsync(id);
    }

    void IniciarAlvaras()
    {
        manipuladores[ComandosApp.AlvarasRecarregar] = () => AtualizarConsultaAlvarasAsync(forcar: true);
        manipuladores[ComandosApp.AlvarasAbrirExcel] = () =>
        {
            if (arquivoAlvaras is null && lendoAlvaras)
                AvisarAlvaras(InfoBarSeverity.Informational, "Lendo a lista de alvarás", "Aguarde o fim da leitura antes de abrir a planilha no Excel.");
            else if (arquivoAlvaras is not { } f)
                AvisarAlvaras(InfoBarSeverity.Warning, "Nenhuma planilha carregada", "Confira a pasta do kit em Ajustes e use “Ler a lista de novo”.");
            else if (!AberturaExterna.Abrir(f, out var motivo))
                AvisarAlvaras(InfoBarSeverity.Error, "A lista não abriu", motivo ?? f);
            return Task.CompletedTask;
        };
    }

    async Task EntrarEmAlvarasAsync()
    {
        if (ajustes.AnteciparSites) PrepararGedEmSegundoPlano();
        await Task.WhenAll(AtualizarConsultaAlvarasAsync(forcar: false), PrepararMapaDosAlvarasAsync());
    }

    async Task PrepararMapaDosAlvarasAsync()
    {
        if (fechada || Al.Visibility != Visibility.Visible || Pmvni.Revisao.TravaDeProgramas.Permitidos is not null) return;
        if (await PastaQgisEmUsoAsync() is { } pasta && !fechada && Al.Visibility == Visibility.Visible &&
            await CarregarBaseAsync(pasta) is { } b && !fechada && Al.Visibility == Visibility.Visible)
        {
            AtualizarEnderecosDosAlvaras();
            _ = camadasVisor.Obter(b);
        }
    }

    Task AtualizarConsultaAlvarasAsync(bool forcar)
    {
        if (forcar)
        {
            titulosGedAlvaras.Clear();
            pastasExplorerAlvaras = null;
        }
        return Task.WhenAll(LerAlvarasAsync(forcar), AtualizarIndiceAlfrescoAsync(forcar));
    }

    async Task AtualizarIndiceAlfrescoAsync(bool forcar)
    {
        // Reaproveite a leitura em curso apenas se as pastas de origem continuam as mesmas.
        var pastas = ajustes.PastasAlfresco;
        if (!forcar && leituraDoIndice is not null && pastasDoIndice == pastas) return;
        leituraDoIndice?.Cancel();
        if (pastasDoIndice != pastas)
        {
            pastasDoIndice = pastas;
            dadosPdfAlvaras = new(StringComparer.OrdinalIgnoreCase);
            indiceAlfresco = null;
            raizDoIndiceAlfresco = null;
            if (alvaras.Count > 0) FiltrarAlvaras();
        }
        using var leitura = new CancellationTokenSource();
        leituraDoIndice = leitura;
        var nomes = nomesAlfrescoPendentes = new(TaskCreationOptions.RunContinuationsAsynchronously);
        var token = leitura.Token;
        try
        {
            var raiz = await pastas.ResolverAsync();
            token.ThrowIfCancellationRequested();
            if (!forcar && indiceAlfresco is { CoberturaCompleta: true } && string.Equals(raiz, raizDoIndiceAlfresco, StringComparison.OrdinalIgnoreCase)) return;
            dadosPdfAlvaras = new(StringComparer.OrdinalIgnoreCase);
            indiceAlfresco = null;
            raizDoIndiceAlfresco = null;
            Al.EstadoAlfresco.Text = raiz is null
                ? "Alfresco indisponível. Confira as pastas em Ajustes."
                : "Indexando os PDFs do Alfresco…";
            FiltrarAlvaras();
            if (raiz is null) return;

            IndiceAlfresco indice;
            try
            {
                indice = await Task.Run(() => IndiceAlfresco.Criar(raiz, token), token);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException &&
                !string.Equals(raiz, pastas.Alternativa, StringComparison.OrdinalIgnoreCase))
            {
                // A rede pode cair depois da sondagem inicial ou negar acesso a uma subpasta.
                token.ThrowIfCancellationRequested();
                raiz = pastas.Alternativa;
                indice = await Task.Run(() => IndiceAlfresco.Criar(raiz, token), token);
            }
            token.ThrowIfCancellationRequested();
            indiceAlfresco = indice;
            raizDoIndiceAlfresco = raiz;
            nomes.TrySetResult();
            Al.EstadoAlfresco.Text = "Lendo os endereços e inscrições do índice…";
            FiltrarAlvaras();
            var dados = await Task.Run(() => IndiceImoveisAlfresco.Ler(raiz, indice, token), token);
            token.ThrowIfCancellationRequested();
            // Uma consulta ao mapa pode ter extraído dados enquanto o índice era lido.
            foreach (var (caminho, imovel) in dados) dadosPdfAlvaras.TryAdd(caminho, imovel);
            var avisos = new List<string>();
            if (!indice.CoberturaCompleta)
                avisos.Add($"Acervo parcial. {indice.Lacunas.Count} pasta(s) sem acesso. Confira as permissões e releia a lista.");
            var pendentes = indice.Arquivos.Count - dadosPdfAlvaras.Count;
            if (pendentes > 0)
                avisos.Add($"Endereços e inscrições pendentes em {pendentes:N0} PDF(s). Use Mostrar no mapa para conferir o documento.");
            Al.EstadoAlfresco.Text = string.Join(" ", avisos);
            AtualizarEnderecosDosAlvaras();
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            if (fechada || token.IsCancellationRequested) return;
            RegistroErros.Gravar("alvaras.indiceAlfresco", e);
            indiceAlfresco = null;
            raizDoIndiceAlfresco = null;
            Al.EstadoAlfresco.Text = "Falha ao ler o Alfresco. Confira as pastas em Ajustes e releia a lista.";
            FiltrarAlvaras();
        }
        finally
        {
            nomes.TrySetResult();
            if (nomesAlfrescoPendentes == nomes) nomesAlfrescoPendentes = null;
            if (leituraDoIndice == leitura) leituraDoIndice = null;
        }
    }

    async Task AbrirExplorerAlvaraAsync(LinhaAlvara linha, string? relativo)
    {
        if (abrindoExplorerAlvara) return;
        abrindoExplorerAlvara = true;
        try
        {
            if (relativo is null && linha.Arquivos.Count == 0 && linha.Identificacao is { } id)
            {
                var raiz = ajustes.PastaProcessosEfetiva;
                var cache = pastasExplorerAlvaras;
                if (cache is null || !string.Equals(cache.Value.Raiz, raiz, StringComparison.OrdinalIgnoreCase) ||
                    DateTime.UtcNow - cache.Value.LidoUtc > TimeSpan.FromMinutes(1))
                    cache = pastasExplorerAlvaras = (raiz, DateTime.UtcNow, Task.Run(() => Processos.Listar(raiz, CancellationToken.None)));
                IReadOnlyList<Processo> pastas = [];
                try
                {
                    var lidas = await cache.Value.Leitura.WaitAsync(TimeSpan.FromSeconds(3));
                    pastas = CriacaoProcesso.Localizar(lidas.Itens, id.Numero.ToString(System.Globalization.CultureInfo.InvariantCulture), id.Ano);
                }
                catch (TimeoutException) { } // Uma pasta SMB sem resposta não impede consultar a cópia do PDF.
                if (fechada || Al.Visibility != Visibility.Visible) return;
                if (pastas.Count > 0)
                {
                    var escolha = pastas.Count == 1 ? 0 : await Perguntas.Atual.EscolherNaListaAsync(
                        "Abrir pasta do processo", $"Escolha a pasta de {linha.Protocolo}.", pastas.Select(p => p.Pasta).ToList(), -1, "Abrir pasta");
                    if (fechada || Al.Visibility != Visibility.Visible || escolha is not int i || i < 0 || i >= pastas.Count) return;
                    var pasta = pastas[i].Pasta;
                    if (await new PastasDaBase(pasta, pasta).ResolverAsync(Directory.Exists) is not null)
                    {
                        if (fechada || Al.Visibility != Visibility.Visible) return;
                        Al.Aviso.IsOpen = false;
                        AberturaExterna.AbrirPasta(pasta);
                        return;
                    }
                    pastasExplorerAlvaras = null;
                }
            }
            if (fechada || Al.Visibility != Visibility.Visible) return;
            if (linha.Arquivos.Count == 0)
            {
                AvisarAlvaras(InfoBarSeverity.Informational, "Pasta não localizada", $"Não foi possível localizar a pasta do protocolo {linha.Protocolo} ou um PDF do Alfresco para mostrar no Explorador.");
                return;
            }
            relativo ??= linha.Arquivos.Count == 1 ? linha.Arquivos[0] : await Al.EscolherArquivoNoExplorerAsync(linha);
            if (relativo is null || !linha.Arquivos.Contains(relativo, StringComparer.OrdinalIgnoreCase)) return;
            var arquivo = await ajustes.ResolverArquivoAlfrescoAsync(relativo);
            if (fechada || Al.Visibility != Visibility.Visible) return;
            if (arquivo is null)
                AvisarAlvaras(InfoBarSeverity.Warning, "PDF indisponível", $"Confira as pastas do Alfresco em Ajustes. Arquivo: {relativo}");
            else
            {
                Al.Aviso.IsOpen = false;
                AberturaExterna.MostrarNoExplorador(arquivo);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or TimeoutException)
        {
            if (!fechada) AvisarAlvaras(InfoBarSeverity.Warning, "O Explorador não abriu", e.Message);
        }
        finally { abrindoExplorerAlvara = false; }
    }

    async Task AbrirPdfAlvaraAsync(string relativo)
    {
        try
        {
            var arquivo = await ajustes.ResolverArquivoAlfrescoAsync(relativo);
            if (fechada) return;
            if (arquivo is null)
                AvisarAlvaras(InfoBarSeverity.Warning, "PDF indisponível", $"Confira as pastas do Alfresco ou leia a lista de novo para atualizar o índice. Arquivo: {relativo}");
            else if (!AberturaExterna.Abrir(arquivo, out var motivo))
                AvisarAlvaras(InfoBarSeverity.Error, "O PDF não abriu", motivo ?? relativo);
            else
                Al.Aviso.IsOpen = false;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            if (!fechada) AvisarAlvaras(InfoBarSeverity.Error, "O PDF não abriu", e.Message);
        }
    }

    /// <summary>Lê a lista (só quando mudou, ou quando <paramref name="forcar"/>) e mostra.</summary>
    async Task LerAlvarasAsync(bool forcar)
    {
        if (lendoAlvaras) return;
        var p = Al;
        // A pasta do kit pode estar na rede: procurar a planilha e ler a data dela fora da thread da janela.
        var pastaKit = ajustes.PastaKitEfetiva;
        lendoAlvaras = true;
        string? arquivo = null;
        try
        {
            DateTime marca;
            (arquivo, marca) = await Task.Run(() =>
            {
                var achado = ListaAlvaras.Localizar(pastaKit);
                return (achado, achado is null ? default : File.GetLastWriteTimeUtc(achado));
            });
            if (fechada) return;
            if (arquivo is null)
            {
                alvaras = [];
                arquivoAlvaras = null;
                MontarAnosDosAlvaras();
                MostrarAlvaras([]);
                p.Aviso.IsOpen = false;
                p.Vazio.Definir(Modulo.Alvaras, "A lista de alvarás não foi encontrada",
                    $"Coloque a planilha \"LISTA DE ALVARÁ…\" em {ListaAlvaras.PastaNoKit}, dentro do kit, e leia a lista de novo.", null, null);
                p.Vazio.Visibility = Visibility.Visible;
                p.Lista.Visibility = Visibility.Collapsed;
                return;
            }
            if (!forcar && arquivo == arquivoAlvaras && marca == marcaAlvaras && alvaras.Count > 0) return;
            p.Anel.IsActive = true;
            p.TextoContagem.Text = "Lendo a lista…";
            var lidos = await Task.Run(() => ListaAlvaras.Ler(arquivo));
            if (fechada) return;
            alvaras = lidos;
            arquivoAlvaras = arquivo;
            marcaAlvaras = marca;
            MontarAnosDosAlvaras();
            p.Aviso.IsOpen = false;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or System.Xml.XmlException or FormatException or OverflowException)
        {
            if (fechada) return;
            RegistroErros.Gravar(arquivo is null ? "alvaras.localizar" : "alvaras.ler", e);
            var mensagem = Erro(e);
            if (arquivoAlvaras is null)
            {
                MontarAnosDosAlvaras();
                p.Vazio.Definir(Modulo.Alvaras, "Lista indisponível", "Confira a planilha no kit e use “Ler a lista de novo”.", null, null);
                p.Vazio.Visibility = Visibility.Visible;
                p.Lista.Visibility = Visibility.Collapsed;
            }
            else mensagem += " A consulta mantém a última lista carregada.";
            AvisarAlvaras(InfoBarSeverity.Error, "A lista de alvarás não pôde ser lida", mensagem);
        }
        finally
        {
            lendoAlvaras = false;
            if (!fechada) p.Anel.IsActive = false;
        }
        // O filtro ignora a lista vazia enquanto a leitura está em curso.
        FiltrarAlvaras();
    }

    void MontarAnosDosAlvaras()
    {
        var p = Al;
        var escolhido = (p.CaixaAno.SelectedItem as ComboBoxItem)?.Tag as int?;
        escolhendoFiltrosAlvaras = true;
        p.CaixaAno.Items.Clear();
        p.CaixaAno.Items.Add(new ComboBoxItem { Content = "Ano: todos" });
        p.CaixaAno.SelectedIndex = 0;
        foreach (var ano in ListaAlvaras.Anos(alvaras))
        {
            var item = new ComboBoxItem { Content = $"Ano: {ano}", Tag = ano };
            p.CaixaAno.Items.Add(item);
            if (ano == escolhido) p.CaixaAno.SelectedItem = item;
        }
        escolhendoFiltrosAlvaras = false;
    }

    void AtualizarEnderecosDosAlvaras()
    {
        // O índice ou o cadastro pode trazer um endereço de uma linha que a pesquisa havia excluído.
        if (!string.IsNullOrWhiteSpace(Al.CaixaPesquisa.Text)) FiltrarAlvaras();
        else if (Al.Lista.ItemsSource is List<LinhaAlvara> linhas)
            foreach (var linha in linhas) linha.AplicarDadosPdf(dadosPdfAlvaras, baseImoveis?.Cadastro);
    }

    void FiltrarAlvaras()
    {
        if (escolhendoFiltrosAlvaras || lendoAlvaras && alvaras.Count == 0) return;
        var p = Al;
        var ano = (p.CaixaAno.SelectedItem as ComboBoxItem)?.Tag as int?;
        string? Complemento(Alvara a)
        {
            if (IndiceAlfresco.IdentificarProtocolo(a) is not { Ano: <= 2018 } ||
                indiceAlfresco?.Localizar(a) is not { Count: > 0 } arquivos) return null;
            var linha = new LinhaAlvara(a, arquivos);
            linha.AplicarDadosPdf(dadosPdfAlvaras, baseImoveis?.Cadastro);
            return linha.Endereco + " " + linha.InscricaoPdf;
        }
        MostrarAlvaras(ListaAlvaras.Filtrar(alvaras, p.CaixaPesquisa.Text, ano,
            dadosPdfAlvaras.Count == 0 ? null : Complemento));
    }

    void MostrarAlvaras(IReadOnlyList<Alvara> achados)
    {
        var p = Al;
        var filtroPdf = p.CaixaDocumentos.SelectedIndex;
        var linhas = new List<LinhaAlvara>(achados.Count);
        foreach (var alvara in achados)
        {
            var id = IndiceAlfresco.IdentificarProtocolo(alvara);
            var arquivos = (id?.Ano ?? alvara.Ano) <= 2018 ? indiceAlfresco?.Localizar(alvara) : null;
            var linha = new LinhaAlvara(alvara, arquivos, indiceAlfresco is { CoberturaCompleta: false }) { LocalizandoMapa = alvara == alvaraNoMapa };
            linha.AplicarDadosPdf(dadosPdfAlvaras, baseImoveis?.Cadastro);
            if (id is { } chave)
            {
                linha.Ged = titulosGedAlvaras.GetValueOrDefault(chave);
                linha.Consultando = p.EmConsultaGed.Contains(chave);
            }
            if (filtroPdf == 1 && linha.TotalDocumentos == 0 ||
                filtroPdf == 2 && !linha.AusenciaConfirmada ||
                filtroPdf == 3 && (!linha.PodeGed || linha.Ged is not null)) continue;
            linhas.Add(linha);
        }
        p.Lista.ItemsSource = linhas;
        var quantidade = linhas.Count.ToString("N0", Formatos.Cultura);
        var registros = linhas.Count == 1 ? "registro" : "registros";
        p.TextoContagem.Text = $"{quantidade} {registros} " + (linhas.Count == 1 ? "exibido" : "exibidos");
        p.Rodape.Text = $"Exibindo {quantidade} {registros} da consulta";
        ToolTipService.SetToolTip(p.Rodape, arquivoAlvaras is null ? null : $"{Path.GetFileName(arquivoAlvaras)} · {marcaAlvaras.ToLocalTime():dd/MM/yyyy}");
        if (arquivoAlvaras is null) return;
        if (linhas.Count == 0)
        {
            if (alvaras.Count == 0)
                p.Vazio.Definir(Modulo.Alvaras, "Lista sem registros", "Confira as abas de ano e os cabeçalhos da planilha de alvarás.", null, null);
            else if (filtroPdf is 1 or 2 && indiceAlfresco is not { CoberturaCompleta: true })
                p.Vazio.Definir(Modulo.Alvaras, "Nenhum resultado confirmado", "Consulte os documentos do GED ou releia o índice do Alfresco.", null, null);
            else
                p.Vazio.Definir(Modulo.Alvaras, "Nenhum processo encontrado", "Confira o número do processo, o requerente ou os filtros da consulta.", null, null);
        }
        p.Vazio.Visibility = linhas.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        p.Lista.Visibility = linhas.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    Alvara? alvaraNoMapa;
    async Task LocalizarAlvaraNoMapaAsync(LinhaAlvara linha)
    {
        if (alvaraNoMapa is { } emCurso)
        {
            AvisarAlvaras(InfoBarSeverity.Informational, "Consulta ao mapa em andamento", $"Localizando o imóvel do protocolo {emCurso.Protocolo}…");
            return;
        }
        alvaraNoMapa = linha.Alvara;
        linha.LocalizandoMapa = true;
        AvisarAlvaras(InfoBarSeverity.Informational, "Localizando o imóvel", $"Consultando a base QGIS para {linha.Numero}{linha.SufixoAno}…");
        try
        {
            var pasta = await PastaQgisEmUsoAsync();
            if (pasta is null || await CarregarBaseAsync(pasta) is not { } baseMapa)
            {
                AvisarAlvaras(InfoBarSeverity.Warning, "Base QGIS indisponível", "Confira a pasta da base em Ajustes.");
                return;
            }
            var pistas = new List<DadosImovelAlfresco>();
            var incompletos = false;
            if (linha.AnoProcesso <= 2018 && indiceAlfresco is null)
            {
                while (nomesAlfrescoPendentes is { Task.IsCompleted: false } pendente)
                {
                    AvisarAlvaras(InfoBarSeverity.Informational, "Localizando o imóvel", "Aguardando a lista dos documentos do Alfresco…");
                    await pendente.Task;
                    if (fechada || Al.Visibility != Visibility.Visible) return;
                }
            }
            var arquivos = indiceAlfresco?.Localizar(linha.Alvara) ?? linha.Arquivos;
            incompletos = linha.AnoProcesso <= 2018 && indiceAlfresco is not { CoberturaCompleta: true };
            if (arquivos.Count > 0 && linha.AnoProcesso <= 2018)
            {
                AvisarAlvaras(InfoBarSeverity.Informational, "Localizando o imóvel", "Conferindo os documentos do protocolo…");
                var cache = dadosPdfAlvaras;
                ComplementoImovelAlfresco? complemento = null;
                foreach (var relativo in arquivos)
                {
                    if (fechada || Al.Visibility != Visibility.Visible) return;
                    try
                    {
                        var arquivo = await ajustes.ResolverArquivoAlfrescoAsync(relativo);
                        if (arquivo is null) { incompletos = true; continue; }
                        if (!ReferenceEquals(cache, dadosPdfAlvaras) || raizDoIndiceAlfresco is not { } raiz ||
                            !string.Equals(Path.GetFullPath(arquivo), Path.GetFullPath(Path.Combine(raiz, relativo)), StringComparison.OrdinalIgnoreCase))
                        {
                            AvisarAlvaras(InfoBarSeverity.Warning, "Acervo alterado", "Releia a lista antes de consultar o mapa.");
                            return;
                        }
                        if (complemento is null)
                            complemento = await Task.Run(() => ComplementoImovelAlfresco.Carregar(raiz));
                        var leitura = await Task.Run(() => TextoPdfAlvara.LerAsync(arquivo, relativo));
                        var dados = await Task.Run(() => complemento?.Extrair(relativo, leitura.Texto) ?? DadosImovelAlfresco.Extrair(leitura.Texto));
                        if (!ReferenceEquals(cache, dadosPdfAlvaras)) return;
                        if (!leitura.Incompleto) cache[relativo] = dados;
                        else cache.Remove(relativo);
                        pistas.Add(dados);
                        incompletos |= leitura.Incompleto;
                    }
                    catch (Exception ex) when (ex is not OutOfMemoryException)
                    {
                        incompletos = true;
                        RegistroErros.Gravar("alvaras.mapa.pdf", ex);
                    }
                }
            }
            if (!fechada && Al.Lista.ItemsSource is List<LinhaAlvara> atuais)
                foreach (var atual in atuais.Where(a => a.Identificacao == linha.Identificacao)) atual.AplicarDadosPdf(dadosPdfAlvaras, baseImoveis?.Cadastro);
            if (fechada || Al.Visibility != Visibility.Visible) return;
            var loteamentos = pistas.SelectMany(p => p.Loteamentos).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            if (loteamentos.Count > 0)
            {
                var indice = loteamentos.Count == 1 && baseMapa[Camada.Loteamentos] is { } camada
                    ? DadosVisor.LocalizarLoteamento(camada.Feicoes, loteamentos[0]) : null;
                if (indice is null)
                {
                    AvisarAlvaras(InfoBarSeverity.Warning, "Perímetro não identificado",
                        $"Confira na camada Loteamentos da base QGIS: {string.Join(", ", loteamentos)}. A consulta não identificou um perímetro único.");
                    return;
                }
                Al.Aviso.IsOpen = false;
                await MudarModuloAsync(Modulo.Imoveis);
                if (relatorioAberto is not null) VoltarAPesquisaDeImoveis();
                if (ReferenceEquals(baseImoveis, baseMapa)) await MostrarSelecaoNoVisorAsync("mostrarLoteamento", [indice.Value]);
                return;
            }
            var (encontrados, poligono) = await Task.Run(() =>
            {
                var registros = ImoveisDoAlvara(baseMapa, linha, pistas, out var exatos);
                int? unico = null;
                if (exatos && !incompletos && registros.All(Cadastro.Ativo))
                {
                    foreach (var registro in registros)
                    {
                        if (FichaVisor.IndicesDosLotes(baseMapa, registro) is not [var posicao] || (unico.HasValue && unico != posicao))
                            return (registros, (int?)null);
                        unico = posicao;
                    }
                }
                return (registros, unico);
            });
            if (fechada || Al.Visibility != Visibility.Visible) return;
            if (encontrados.Count == 0)
            {
                AvisarAlvaras(InfoBarSeverity.Informational, "Imóvel não localizado", "A inscrição e o endereço disponíveis neste protocolo não identificaram um imóvel na base QGIS." + (incompletos ? " Parte do acervo PDF não pôde ser lida." : ""));
                return;
            }
            Al.Aviso.IsOpen = false;
            if (poligono is int posicao)
            {
                await MudarModuloAsync(Modulo.Imoveis);
                if (relatorioAberto is not null) VoltarAPesquisaDeImoveis();
                if (ReferenceEquals(baseImoveis, baseMapa)) await MostrarSelecaoNoVisorAsync("mostrar", [posicao]);
                return;
            }
            var indiceImovel = await EscolherImovelDoAlvaraAsync(linha,
                encontrados.Select(r => $"{Inscricoes.Formatar(r.InscricaoMunicipal)} · {r.Endereco}" +
                    (Cadastro.Ativo(r) ? "" : $" · {r.Situacao} (histórico, conferir vigência)")).ToList());
            if (indiceImovel < 0) return;
            var registro = encontrados[indiceImovel];
            await MudarModuloAsync(Modulo.Imoveis);
            if (relatorioAberto is not null) VoltarAPesquisaDeImoveis();
            await MostrarNoVisorAsync(registro);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            RegistroErros.Gravar("alvaras.mapa", ex);
            if (!fechada) AvisarAlvaras(InfoBarSeverity.Error, "O mapa não abriu", ex.Message);
        }
        finally
        {
            alvaraNoMapa = null;
            linha.LocalizandoMapa = false;
            if (!fechada && Al.Lista.ItemsSource is List<LinhaAlvara> atuais)
                foreach (var atual in atuais.Where(a => a.LocalizandoMapa)) atual.LocalizandoMapa = false;
        }
    }

    static List<RegistroCadastro> ImoveisDoAlvara(BaseQgis b, LinhaAlvara linha, List<DadosImovelAlfresco> pistas, out bool exatos)
    {
        exatos = false;
        pistas.Add(DadosImovelAlfresco.Extrair($"{linha.Alvara.Tipo} {linha.Alvara.Obs} {linha.Alvara.Endereco}"));
        var chaves = pistas.SelectMany(d => d.Inscricoes).Select(i => string.Concat(i.Where(char.IsAsciiDigit))).ToHashSet();
        var registros = b.Cadastro.Registros;
        if (chaves.Count > 0)
        {
            var porInscricao = registros.Where(r => chaves.Contains(r.InscricaoMunicipal) ||
                chaves.Contains(Inscricoes.Terreno(r.InscricaoMunicipal) ?? "") || chaves.Contains(r.Campo("inscricao_reduzida") ?? "")).ToList();
            if (porInscricao.Count > 0)
            {
                exatos = chaves.Count == 1 && !pistas.Any(d => d.TerrenosCandidatos.Count > 0);
                return porInscricao;
            }
        }
        var terrenos = pistas.SelectMany(d => d.TerrenosCandidatos).Select(i => string.Concat(i.Where(char.IsAsciiDigit))).ToHashSet();
        if (terrenos.Count > 0)
        {
            var confrontados = registros.Where(r => terrenos.Contains(Inscricoes.Terreno(r.InscricaoMunicipal) ?? "")).ToList();
            if (confrontados.Count > 0) return confrontados;
        }
        var enderecos = pistas.SelectMany(d => d.Enderecos).Prepend(ExibicaoAlvara.De(linha.Alvara).Endereco).Distinct(StringComparer.OrdinalIgnoreCase);
        var resultados = new List<RegistroCadastro>();
        exatos = true;
        foreach (var endereco in enderecos.Where(e => !string.IsNullOrWhiteSpace(e)))
        {
            var encontrados = BuscarEnderecoAlvara(b, endereco, out var exato);
            exatos &= exato && encontrados.Count > 0;
            resultados.AddRange(encontrados);
        }
        return resultados.DistinctBy(r => r.LinhaFonte).ToList();
    }

    static List<RegistroCadastro> BuscarEnderecoAlvara(BaseQgis b, string endereco, out bool exato)
    {
        exato = false;
        var registros = b.Cadastro.Registros;
        var partes = endereco.Split(',', StringSplitOptions.TrimEntries);
        if (partes[0].StartsWith("Loteamento ", StringComparison.OrdinalIgnoreCase))
            return registros.Where(r => Pesquisa.Corresponde(r.Campo("loteamento"), Condicao.Igual, partes[0][11..].Trim()) ||
                Pesquisa.Corresponde(r.Campo("loteamento"), Condicao.Igual, partes[0])).ToList();
        static string Rua(string valor) => Regex.Replace(Regex.Replace(valor, @"^(?:rua|r\.|avenida|av[.\-]?|estrada|rodovia|travessa|alameda|praça)\s+", "", RegexOptions.IgnoreCase),
            @"^pe\.?\s+", "Padre ", RegexOptions.IgnoreCase).Trim();
        var rua = Rua(partes[0]);
        if (rua.Length == 0 || rua == "—") return [];
        var candidatos = registros.Where(r => Pesquisa.Corresponde(Rua(r.Campo("logradouro") ?? ""), Condicao.Igual, rua)).ToList();
        var ruaExata = candidatos.Count > 0;
        if (!ruaExata)
        {
            // O cadastro registra, por exemplo, PAGOTTO onde a planilha usa PAGOTO.
            static string SemLetrasDobradas(string nome) => Regex.Replace(nome, @"([a-z])\1+", "$1", RegexOptions.IgnoreCase);
            var variante = SemLetrasDobradas(rua);
            candidatos = registros.Where(r => Pesquisa.Corresponde(SemLetrasDobradas(Rua(r.Campo("logradouro") ?? "")), Condicao.Igual, variante)).ToList();
        }
        var segundo = partes.ElementAtOrDefault(1) ?? "";
        // A planilha também traz “Rua, Bairro” e “Rua, S/N, Bairro”. Sem número
        // confirmado, a escolha do imóvel permanece com quem consulta o mapa.
        var numero = Regex.Match(segundo, @"^(?:n\.?[º°o.]?\s*)?(?<numero>\d+[a-z]?)$", RegexOptions.IgnoreCase);
        var semNumero = Regex.IsMatch(segundo, @"^(?:s\.?\s*/?\s*n\.?|sem\s+n[úu]mero)$", RegexOptions.IgnoreCase);
        if (numero.Success)
        {
            exato = ruaExata;
            candidatos = candidatos.Where(r => Pesquisa.Corresponde(r.Campo("n_metrico"), Condicao.Igual, numero.Groups["numero"].Value)).ToList();
        }
        var bairro = numero.Success || semNumero || segundo.Length == 0 ? partes.ElementAtOrDefault(2) : segundo;
        if (!string.IsNullOrWhiteSpace(bairro))
        {
            bairro = Regex.Replace(bairro, @"^bairro\s+", "", RegexOptions.IgnoreCase);
            candidatos = candidatos.Where(r => Pesquisa.Corresponde(r.Campo("bairro"), Condicao.Igual, bairro)).ToList();
        }
        return candidatos;
    }

    void AvisarAlvaras(InfoBarSeverity severidade, string titulo, string mensagem)
    {
        var aviso = Al.Aviso;
        aviso.ActionButton = null;
        aviso.Severity = severidade;
        aviso.Title = titulo;
        aviso.Message = mensagem;
        aviso.AbrirAviso();
    }
}
