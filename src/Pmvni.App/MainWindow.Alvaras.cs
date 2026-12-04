using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Pmvni.Acompanhamento;
using Pmvni.Imoveis;
using System.Text.RegularExpressions;

namespace Pmvni.App;

/// <summary>Consulta de alvarás (2026-12-02): a "LISTA DE ALVARÁ" mais recente da pasta do cadastro do kit (ListaAlvaras), lida fora da
/// thread da janela e relida quando o arquivo muda. A pesquisa (texto e ano) filtra a tabela; Enter ou o botão Pesquisar aplicam. Só consulta.</summary>
public sealed partial class MainWindow
{
    PaginaAlvaras Al => PaginaDeAlvaras;
    IReadOnlyList<Alvara> alvaras = [];
    string? arquivoAlvaras;
    DateTime marcaAlvaras;
    bool lendoAlvaras;
    IndiceAlfresco? indiceAlfresco;
    string? raizDoIndiceAlfresco;
    CancellationTokenSource? leituraDoIndice;
    bool escolhendoFiltrosAlvaras;
    readonly Dictionary<(int Numero, int Ano), IReadOnlyList<string>> titulosGedAlvaras = [];

    void IniciarAlvaras()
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
        p.PdfEscolhido += caminho => Soltar(() => AbrirPdfAlvaraAsync(caminho));
        Closed += (_, _) => leituraDoIndice?.Cancel();
        p.Vazio.ComandoEscolhido += async id => await ExecutarComandoAsync(id);
        manipuladores[ComandosApp.AlvarasRecarregar] = () => AtualizarConsultaAlvarasAsync(forcar: true);
        manipuladores[ComandosApp.AlvarasAbrirExcel] = () =>
        {
            if (arquivoAlvaras is { } f && !AberturaExterna.Abrir(f, out var motivo))
                AvisarAlvaras(InfoBarSeverity.Error, "A lista não abriu", motivo ?? f);
            return Task.CompletedTask;
        };
    }

    async Task EntrarEmAlvarasAsync()
    {
        PrepararGedEmSegundoPlano();   // a lista do GED sai mais rápido com o Essencial já aberto na tela de protocolos
        await AtualizarConsultaAlvarasAsync(forcar: false);
        if (fechada || Al.Visibility != Visibility.Visible || Pmvni.Revisao.TravaDeProgramas.Permitidos is not null) return;
        if (await PastaQgisEmUsoAsync() is { } pasta && !fechada && Al.Visibility == Visibility.Visible &&
            await CarregarBaseAsync(pasta) is { } b && !fechada && Al.Visibility == Visibility.Visible)
            PrepararDadosVisor(b);
    }

    Task AtualizarConsultaAlvarasAsync(bool forcar)
    {
        if (forcar) titulosGedAlvaras.Clear();
        return Task.WhenAll(LerAlvarasAsync(forcar), AtualizarIndiceAlfrescoAsync(forcar));
    }

    async Task AtualizarIndiceAlfrescoAsync(bool forcar)
    {
        // Entrar de novo no módulo não recomeça uma indexação em curso (em rede lenta ela nunca terminava).
        if (!forcar && leituraDoIndice is not null) return;
        leituraDoIndice?.Cancel();
        using var leitura = new CancellationTokenSource();
        leituraDoIndice = leitura;
        var token = leitura.Token;
        try
        {
            var pastas = ajustes.PastasAlfresco;
            var raiz = await pastas.ResolverAsync();
            token.ThrowIfCancellationRequested();
            if (!forcar && indiceAlfresco is not null && string.Equals(raiz, raizDoIndiceAlfresco, StringComparison.OrdinalIgnoreCase)) return;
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
            Al.EstadoAlfresco.Text = "";
            FiltrarAlvaras();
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
            if (leituraDoIndice == leitura) leituraDoIndice = null;
        }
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
        string? arquivo;
        DateTime marca;
        try
        {
            (arquivo, marca) = await Task.Run(() =>
            {
                var achado = ListaAlvaras.Localizar(pastaKit);
                return (achado, achado is null ? default : File.GetLastWriteTimeUtc(achado));
            });
        }
        finally { lendoAlvaras = false; }
        if (fechada) return;
        if (arquivo is null)
        {
            alvaras = [];
            arquivoAlvaras = null;
            MostrarAlvaras([]);
            p.Vazio.Definir(Modulo.Alvaras, "A lista de alvarás não foi encontrada",
                $"Coloque a planilha \"LISTA DE ALVARÁ…\" em {ListaAlvaras.PastaNoKit}, dentro do kit, e leia a lista de novo.", null, null);
            p.Vazio.Visibility = Visibility.Visible;
            p.Lista.Visibility = Visibility.Collapsed;
            return;
        }
        if (!forcar && arquivo == arquivoAlvaras && marca == marcaAlvaras && alvaras.Count > 0) return;
        lendoAlvaras = true;
        p.Anel.IsActive = true;
        p.TextoContagem.Text = "Lendo a lista…";
        try
        {
            var lidos = await Task.Run(() => ListaAlvaras.Ler(arquivo));
            if (fechada) return;
            alvaras = lidos;
            arquivoAlvaras = arquivo;
            marcaAlvaras = marca;
            MontarAnosDosAlvaras();
            p.Aviso.IsOpen = false;
            FiltrarAlvaras();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or System.Xml.XmlException)
        {
            RegistroErros.Gravar("alvaras.ler", e);
            AvisarAlvaras(InfoBarSeverity.Error, "A lista de alvarás não pôde ser lida", e.Message);
        }
        finally
        {
            lendoAlvaras = false;
            p.Anel.IsActive = false;
        }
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

    void FiltrarAlvaras()
    {
        if (escolhendoFiltrosAlvaras || lendoAlvaras && alvaras.Count == 0) return;
        var p = Al;
        var ano = (p.CaixaAno.SelectedItem as ComboBoxItem)?.Tag as int?;
        MostrarAlvaras(ListaAlvaras.Filtrar(alvaras, p.CaixaPesquisa.Text, ano));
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
            var linha = new LinhaAlvara(alvara, arquivos);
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
            if (filtroPdf is 1 or 2 && indiceAlfresco is null)
                p.Vazio.Definir(Modulo.Alvaras, "Nenhum resultado confirmado", "Consulte os documentos do GED ou releia o índice do Alfresco.", null, null);
            else
                p.Vazio.Definir(Modulo.Alvaras, "Nenhum processo encontrado", "Confira o número do processo, o requerente ou os filtros da consulta.", null, null);
        }
        p.Vazio.Visibility = linhas.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        p.Lista.Visibility = linhas.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    bool localizandoAlvara;
    async Task LocalizarAlvaraNoMapaAsync(LinhaAlvara linha)
    {
        if (localizandoAlvara) return;
        localizandoAlvara = true;
        AvisarAlvaras(InfoBarSeverity.Informational, "Localizando o imóvel", $"Consultando a base QGIS para {linha.Numero}{linha.SufixoAno}…");
        try
        {
            var pasta = await PastaQgisEmUsoAsync();
            if (pasta is null || await CarregarBaseAsync(pasta) is not { } baseMapa)
            {
                AvisarAlvaras(InfoBarSeverity.Warning, "Base QGIS indisponível", "Confira a pasta da base em Ajustes.");
                return;
            }
            var extratos = new List<string>();
            var incompletos = false;
            if (linha.Arquivos.Count > 0)
            {
                AvisarAlvaras(InfoBarSeverity.Informational, "Localizando o imóvel", "Lendo os PDFs do protocolo…");
                foreach (var relativo in linha.Arquivos)
                {
                    if (fechada || Al.Visibility != Visibility.Visible) return;
                    try
                    {
                        var arquivo = await ajustes.ResolverArquivoAlfrescoAsync(relativo);
                        if (arquivo is null) { incompletos = true; continue; }
                        var leitura = await Task.Run(() => TextoPdfAlvara.LerAsync(arquivo, relativo));
                        extratos.Add(leitura.Texto);
                        incompletos |= leitura.Incompleto;
                    }
                    catch (Exception ex) when (ex is not OutOfMemoryException)
                    {
                        incompletos = true;
                        RegistroErros.Gravar("alvaras.mapa.pdf", ex);
                    }
                }
            }
            var encontrados = await Task.Run(() => ImoveisDoAlvara(baseMapa, linha, string.Join("\n", extratos)));
            if (fechada || Al.Visibility != Visibility.Visible) return;
            if (encontrados.Count == 0)
            {
                AvisarAlvaras(InfoBarSeverity.Informational, "Imóvel não localizado", "A inscrição e o endereço disponíveis neste protocolo não identificaram um imóvel na base QGIS." + (incompletos ? " Parte do acervo PDF não pôde ser lida." : ""));
                return;
            }
            Al.Aviso.IsOpen = false;
            var lista = new ListView { MaxHeight = 350, SelectionMode = ListViewSelectionMode.Single,
                ItemsSource = encontrados.Select(r => $"{Inscricoes.Formatar(r.InscricaoMunicipal)} · {r.Endereco}").ToList(), SelectedIndex = 0 };
            var dialogo = new ContentDialog { XamlRoot = Raiz.XamlRoot, Title = $"Localizar imóvel · {linha.Numero}{linha.SufixoAno}",
                Content = lista, PrimaryButtonText = "Mostrar no mapa", CloseButtonText = "Cancelar" };
            if (await dialogo.ShowAsync() != ContentDialogResult.Primary || lista.SelectedIndex < 0) return;
            var registro = encontrados[lista.SelectedIndex];
            await MudarModuloAsync(Modulo.Imoveis);
            if (relatorioAberto is not null) VoltarAPesquisaDeImoveis();
            await MostrarNoVisorAsync(registro);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            RegistroErros.Gravar("alvaras.mapa", ex);
            if (!fechada) AvisarAlvaras(InfoBarSeverity.Error, "O mapa não abriu", ex.Message);
        }
        finally { localizandoAlvara = false; }
    }

    static List<RegistroCadastro> ImoveisDoAlvara(BaseQgis b, LinhaAlvara linha, string textoPdf)
    {
        var texto = $"{linha.Alvara.Tipo} {linha.Alvara.Obs} {linha.Alvara.Endereco}\n{textoPdf}";
        var chaves = Regex.Matches(texto, @"\binscri[çc][ãa]o\s*(?:municipal|imobili[áa]ria|reduzida)?\s*[:#-]?\s*(\d[\d.\-]*\d)", RegexOptions.IgnoreCase)
            .Select(m => string.Concat(m.Groups[1].Value.Where(char.IsAsciiDigit))).ToHashSet();
        var registros = b.Cadastro.Registros;
        if (chaves.Count > 0)
        {
            var porInscricao = registros.Where(r => chaves.Contains(r.InscricaoMunicipal) ||
                chaves.Contains(Inscricoes.Terreno(r.InscricaoMunicipal) ?? "") || chaves.Contains(r.Campo("inscricao_reduzida") ?? "")).ToList();
            if (porInscricao.Count > 0) return porInscricao;
        }
        var enderecos = Regex.Matches(textoPdf, @"\b(?:rua|avenida|av\.|estrada|rodovia|travessa|alameda|praça)\s+[^\r\n,;:]{2,100},\s*(?:n[º°o.]?\s*)?(?:\d+[A-Z]?|S\s*/\s*N)\b(?:,[^\r\n,;:]{2,50})?", RegexOptions.IgnoreCase)
            .Select(m => Regex.Replace(m.Value, @",\s*n[º°o.]?\s*(?=\d)", ", ", RegexOptions.IgnoreCase))
            .Prepend(linha.Endereco).Distinct(StringComparer.OrdinalIgnoreCase);
        return enderecos.SelectMany(endereco => BuscarEnderecoAlvara(b, endereco)).DistinctBy(r => r.LinhaFonte).ToList();
    }

    static List<RegistroCadastro> BuscarEnderecoAlvara(BaseQgis b, string endereco)
    {
        var registros = b.Cadastro.Registros;
        var partes = endereco.Split(',', StringSplitOptions.TrimEntries);
        static string Rua(string valor) => Regex.Replace(valor, @"^(?:rua|r\.|avenida|av\.?|estrada|rodovia|travessa|alameda|praça)\s+", "", RegexOptions.IgnoreCase).Trim();
        var rua = Rua(partes[0]);
        if (rua.Length == 0 || rua == "—") return [];
        var candidatos = registros.Where(r => Pesquisa.Corresponde(Rua(r.Campo("logradouro") ?? ""), Condicao.Igual, rua)).ToList();
        if (candidatos.Count == 0)
        {
            // O cadastro registra, por exemplo, PAGOTTO onde a planilha usa PAGOTO.
            static string SemLetrasDobradas(string nome) => Regex.Replace(nome, @"([a-z])\1+", "$1", RegexOptions.IgnoreCase);
            var variante = SemLetrasDobradas(rua);
            candidatos = registros.Where(r => Pesquisa.Corresponde(SemLetrasDobradas(Rua(r.Campo("logradouro") ?? "")), Condicao.Igual, variante)).ToList();
        }
        if (partes.Length > 1 && partes[1].Length > 0)
        {
            var numerados = candidatos.Where(r => Pesquisa.Corresponde(r.Campo("n_metrico"), Condicao.Igual, partes[1])).ToList();
            if (numerados.Count > 0) candidatos = numerados;
        }
        if (partes.Length > 2 && partes[2].Length > 0)
        {
            var bairro = candidatos.Where(r => Pesquisa.Corresponde(r.Campo("bairro"), Condicao.Igual, partes[2])).ToList();
            if (bairro.Count > 0) candidatos = bairro;
        }
        return candidatos;
    }

    void AvisarAlvaras(InfoBarSeverity severidade, string titulo, string mensagem)
    {
        var aviso = Al.Aviso;
        aviso.Severity = severidade;
        aviso.Title = titulo;
        aviso.Message = mensagem;
        aviso.IsOpen = true;
    }
}
