using System.Security.Cryptography;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Pmvni.App;

public sealed partial class MainWindow
{
    byte[]? referenciaPdf;
    string hashReferenciaPdf="";
    string? aberturaReferenciaPdf;
    (string Hash, byte[] Dados)? candidataPdf;
    readonly Dictionary<string,string> documentosPdf=new();
    string? compararModeloPdf;
    bool? compactoPdf;
    static readonly string IdRecolherFaixaPdf = CatalogoPdf.Acoes.Single(par => par.Value.Nome == "Recolher faixa").Key;
    AppWindowPresenter? apresentadorAntesDoPdf;
    bool maximizadaAntesDoPdf;

    void AlternarTelaCheiaPdf()
    {
        if (apresentadorAntesDoPdf != null)
        {
            RestaurarJanelaDoPdf();
            return;
        }
        var anterior = AppWindow.Presenter;
        if (anterior.Kind == AppWindowPresenterKind.FullScreen) return;
        GuardarRetanguloDaJanela();
        maximizadaAntesDoPdf = anterior is OverlappedPresenter { State: OverlappedPresenterState.Maximized };
        AppWindow.SetPresenter(AppWindowPresenterKind.FullScreen);
        apresentadorAntesDoPdf = anterior;
        // O cabeçalho continua acessível mesmo se a categoria Exibir for ocultada.
        SairTelaCheiaPdf.Visibility = Visibility.Visible;
    }

    void RestaurarJanelaDoPdf()
    {
        if (apresentadorAntesDoPdf is not { } anterior) return;
        if (AppWindow.Presenter.Kind == AppWindowPresenterKind.FullScreen)
        {
            AppWindow.SetPresenter(anterior);
            if (maximizadaAntesDoPdf && anterior is OverlappedPresenter p && p.State != OverlappedPresenterState.Maximized)
                p.Maximize();
        }
        apresentadorAntesDoPdf = null;
        SairTelaCheiaPdf.Visibility = Visibility.Collapsed;
    }

    async Task<double[]?> ValoresPdfAsync(string titulo,params string[] campos)
    {
        var bloco=new StackPanel { Spacing=10 };
        var caixas=campos.Select(c=>new TextBox { Header=c }).ToList();
        foreach(var caixa in caixas)bloco.Children.Add(caixa);
        var d=new ContentDialog { XamlRoot=Raiz.XamlRoot,Title=titulo,Content=bloco,PrimaryButtonText="Confirmar",CloseButtonText="Cancelar" };
        var valores=new double[caixas.Count];
        var aviso=TextoDaPrancha("");
        bloco.Children.Add(aviso);
        d.PrimaryButtonClick+=(_,e)=>
        {
            for(int i=0;i<valores.Length;i++)
                if(!CalculadoraPdf.TentarNumero(caixas[i].Text,out valores[i])||((titulo=="Calibrar escala"||titulo.StartsWith("Gabarito"))&&valores[i]<=0))
                {
                    aviso.Text="Confira o valor de "+campos[i]+".";
                    e.Cancel=true;break;
                }
        };
        return await filaDialogos.MostrarAsync(d, Glifos.Cotas)==ContentDialogResult.Primary?valores:null;
    }

    async Task<string?> SegundaOpiniaoPdfAsync(string modelo, IEnumerable<ModeloPrancha> alternativas)
    {
        var lista = new ComboBox { Header = "Segunda opinião nesta consulta, sem histórico", PlaceholderText = "Escolha outro modelo", HorizontalAlignment = HorizontalAlignment.Stretch };
        foreach (var m in alternativas)
            lista.Items.Add(new ComboBoxItem { Content = m.Nome, Tag = m.Chave });
        var d = new ContentDialog { Title = "Comparar com " + modelo, Content = lista,
            PrimaryButtonText = "Comparar ao enviar", CloseButtonText = "Cancelar", IsPrimaryButtonEnabled = false };
        lista.SelectionChanged += (_, _) => d.IsPrimaryButtonEnabled = lista.SelectedItem is ComboBoxItem { Tag: string };
        return await filaDialogos.MostrarAsync(d, Glifos.Comparar) == ContentDialogResult.Primary &&
            lista.SelectedItem is ComboBoxItem { Tag: string outro } ? outro : null;
    }

    async Task<string?> PedirBuscaPdfAsync(string nome, string texto)
    {
        var entrada = new TextBox { Header = "Texto ou cota na prancha", Text = texto };
        var d = new ContentDialog { Title = nome, Content = entrada, PrimaryButtonText = "Buscar", CloseButtonText = "Cancelar" };
        return await filaDialogos.MostrarAsync(d, Glifos.Pesquisar) == ContentDialogResult.Primary ? entrada.Text.Trim() : null;
    }

    async Task<bool> ReferenciaPdfAsync()
    {
        var chave=chavePdf;
        var sessao=historicoPdf;
        var conversa=sessao.Conversa;
        var caminho=await Perguntas.Atual.AbrirArquivoAsync(".pdf");
        if(caminho is null || !PodeAplicarEscolhaPdf(sessao,conversa))return false;
        var dados=await File.ReadAllBytesAsync(caminho);
        var hash=await Task.Run(()=>Convert.ToHexString(SHA256.HashData(dados)));
        if(chave!=chavePdf || !PodeAplicarEscolhaPdf(sessao,conversa))return false;
        if(hash==chave)throw new InvalidOperationException("Escolha um PDF diferente da prancha principal.");
        // O leitor precisa dos bytes para abrir o arquivo. Só a confirmação do PDF.js libera a consulta.
        candidataPdf=(hash,dados);
        aberturaReferenciaPdf=Guid.NewGuid().ToString("N");
        AtualizarModeloPdf();
        StatusPdf.Text="Abrindo referência…";
        try
        {
            var nome=Path.GetFileName(caminho);
            if(string.Equals(nome,Path.GetFileName(caminhoPdf),StringComparison.OrdinalIgnoreCase))nome+=" (referência)";
            PostPdf(new {type="reference",key=chave,request=aberturaReferenciaPdf,url=HostPdf+"ref/"+hash,filename=nome});
        }
        catch
        {
            candidataPdf=null;
            aberturaReferenciaPdf=null;
            AtualizarModeloPdf();
            throw;
        }
        return true;
    }
    void LimparReferenciaPdf()
    {
        aberturaReferenciaPdf=null;
        candidataPdf=null;
        hashReferenciaPdf="";
        referenciaPdf=null;
    }
    void FerramentaPdf(string nome)=>PostPdf(new { type="tool",key=chavePdf,name=nome });
    async Task ComandoPdfAsync(AcaoPdf acao)
    {
        if(moduloAtual!=Modulo.Pdf)return;
        var (aba,grupo,nome)=acao;
        try
        {
            if(grupo=="Arquivo")
            {
                if(nome=="Recentes"||nome=="Abrir do processo")await EscolherPdfAsync(nome=="Abrir do processo");
                else if(nome=="Abrir referência"){if(prontoPdf)await ReferenciaPdfAsync();else StatusPdf.Text="Abra o PDF principal primeiro.";}
                else await AbrirDocumentoPdfAsync();
                return;
            }
            if(grupo=="Guia")
            {
                await MostrarDialogoAsync(nome,TextoDaPrancha(nome switch {
                    "Medição e escala"=>"Selecione a vista e use Medir › Instrumentos › Calibrar escala por desenho. Trace uma cota e informe seu valor em metros. Confirme com uma segunda dimensão antes de medir. Enter conclui polígonos.",
                    "Privacidade"=>"Perguntas prontas, favoritos, Repetir e Enviar consultam o modelo escolhido imediatamente. Confira alcance e fontes antes do clique. A calculadora processa os dados localmente. As consultas de IA enviam os recortes à conta do provedor selecionado. Respostas e perguntas ficam no histórico local. Exclua pela aba Histórico.",
                    "Evidências"=>"Cada resposta guarda as regiões usadas. Clique em Ver A ou B para reencontrar a evidência. Para comparar dois arquivos, use Exibir › Arquivo › Abrir referência.",
                    "Atalhos do módulo"=>"Ctrl+O abre o arquivo. Ctrl+Enter envia. F11 alterna a tela cheia. Espaço permite mover a prancha. Ctrl+arraste adiciona uma região. Esc cancela o gesto. Ctrl+roda amplia.",
                    _=>"Arraste um retângulo. Uma pergunta da faixa já mostra a resposta na lateral e mantém o rascunho. Para um pedido próprio, digite e pressione Ctrl+Enter. No alcance Automático, sem seleção, será enviada a página aberta. Verifique as evidências antes de aceitar uma conclusão." }));
                return;
            }
            if(grupo=="Modelo")
            {
                if(nome=="Cancelar"){CancelarConsultaPdf();return;}
                if(nome=="Repetir")
                {
                    var anterior=historicoPdf.Turnos.LastOrDefault(t=>t.Conversa==historicoPdf.Conversa && t.Consulta);
                    if(anterior is null)StatusPdf.Text="Não há consulta para repetir.";
                    else if(anterior.Comando is {} comando)await PerguntarPelaFaixaPdfAsync(comando,anterior.Pergunta);
                    else IniciarPerguntaPdf(anterior.Pergunta);
                    return;
                }
                if(nome is "Arquivos consultados" or "Tempo e consumo disponível")
                    await MostrarConsultasPdfAsync(nome);
                else await ConfigurarModeloPdfAsync(nome);
                return;
            }
            if(nome=="Mostrar lateral"){MostrarLateralPdf(LateralPdf.Visibility!=Visibility.Visible);return;}
            if(nome=="Recolher faixa"){compactoPdf=!Faixa.Compacta;AplicarLargura(Raiz.ActualWidth);return;}
            if(nome=="Tela cheia"){AlternarTelaCheiaPdf();return;}
            if(grupo=="Calculadora"||grupo=="Instrumentos"&&nome=="Inclinação")
            {
                await CalcularNaSelecaoPdfAsync(nome=="Inclinação"?"Rampa":nome);
                return;
            }
            if(grupo=="Favoritos")
            {
                var texto=PedidoPdf.Text.Trim();
                if(nome=="Compartilhar comandos")
                {
                    MostrarLateralPdf();
                    if(texto=="")
                    {
                        PreencherPdf("");
                        StatusPdf.Text="Digite o pedido que deseja copiar.";
                    }
                    else CopiarDaPrancha(texto,"Pedido copiado.");
                    return;
                }
                if(nome=="Atalhos"){await MostrarAtalhosAsync();return;}
                if(nome=="Ocultar categorias"){await PersonalizarPdfAsync();return;}
                if(nome is "Fixar pergunta" or "Criar pergunta")
                {
                    if(texto==""){StatusPdf.Text="Digite o pedido e escolha Fixar pergunta.";PreencherPdf("");return;}
                    if(!preferenciasPdf.Favoritos.Contains(texto))preferenciasPdf.Favoritos.Add(texto);
                    SalvarPdf();
                }
                MostrarLateralPdf();VistaPdf.SelectedIndex=3;ExibirConversaPdf();return;
            }
            if(!prontoPdf){MostrarLateralPdf();StatusPdf.Text="Abra um PDF para usar esta opção.";return;}
            if(grupo=="Gabaritos")
            {
                string[] campos=nome switch
                {
                    "Giro"=>["Diâmetro (m)"],
                    "Portas"=>["Largura da folha para abertura de 90° (m)"],
                    "Vaga acessível"=>["Largura da vaga sem a faixa (m)","Comprimento (m)","Largura da faixa lateral (m)"],
                    "Manobra de veículo"=>["Raio interno da curva de 90° (m)","Largura da faixa de manobra (m)"],
                    "Afastamentos"=>["Afastamento da divisa (m)","Extensão da divisa (m)"],
                    "Projeção de abertura"=>["Largura do vão (m)","Projeção perpendicular (m)"],
                    _=>["Largura (m)","Comprimento (m)"]
                };
                var chave=chavePdf;
                var v=await ValoresPdfAsync("Gabarito · "+nome,campos);
                if(v!=null && prontoPdf && chave==chavePdf)
                    PostPdf(new {type="tool",key=chave,name="Gabarito",label=nome,width=v[0],
                        height=v.Length>1?v[1]:v[0],aisleM=v.Length>2?v[2]:(double?)null});
                return;
            }
            if(grupo=="Instrumentos"&&nome=="Retângulo"){PostPdf(new {type="tool",key=chavePdf,name=nome,measure=true});return;}
            if(grupo is "Instrumentos" or "Visualização" or "Seleção"||nome is "Ocorrência anterior" or "Próxima ocorrência"){FerramentaPdf(nome);return;}
            MostrarLateralPdf();
            if(grupo=="Apontamentos")
            {
                if(nome=="Marcar seleção")
                {
                    if(regioesPdf.Length==0){StatusPdf.Text="Selecione um trecho da prancha.";return;}
                    historicoPdf.Turnos.Add(new("Apontamento",PedidoPdf.Text,"Manual",regioesPdf,DateTimeOffset.Now,historicoPdf.Conversa){Estado="Revisar"});
                }
                else if(nome=="Histórico por versão")
                {
                    filtroDoHistoricoPdf="";
                    if(VistaPdf.SelectedIndex==2)ExibirConversaPdf();
                    else VistaPdf.SelectedIndex=2;
                    return;
                }
                else if(nome=="Salvar resposta")
                {
                    var resposta=historicoPdf.Turnos.LastOrDefault(t=>t.Conversa==historicoPdf.Conversa &&
                        (t.Consulta || t.ValoresCalculo!=null));
                    if(resposta is null){StatusPdf.Text="Faça uma consulta ou um cálculo antes de salvar uma resposta.";return;}
                    if(resposta.Estado=="")resposta.Estado="Revisar";
                }
                else if(nome!="Filtrar")
                {
                    if(TurnosDaVistaPdf(VistaPdf.SelectedIndex).LastOrDefault() is not {} t)
                    {
                        StatusPdf.Text=VistaPdf.SelectedIndex is 1 or 2 ? "Nenhum item nesta lista. Confira o filtro." : "Faça uma consulta ou marque a seleção primeiro.";
                        return;
                    }
                    t.Estado=nome;
                }
                if(nome!="Filtrar")filtroDoHistoricoPdf="";
                SalvarPdf();VistaPdf.SelectedIndex=1;ExibirConversaPdf();return;
            }
            if(grupo=="Modo")
            {
                if(nome=="Comparar IAs")
                {
                    var sessao=historicoPdf;
                    var conversa=sessao.Conversa;
                    await AtualizarAgyPranchasAsync(await LerPecasAsync());
                    if(!PodeAplicarEscolhaPdf(sessao,conversa))return;
                    var outro = await SegundaOpiniaoPdfAsync(NomeModeloPdf.Text, CatalogoPrancha().Where(x => x.Chave != ajustes.ModeloPdf));
                    if (outro is null || !PodeAplicarEscolhaPdf(sessao, conversa)) return;
                    compararModeloPdf=outro;
                }
                else compararModeloPdf=null;
                modoPdf=nome;AtualizarModeloPdf();return;
            }
            if(grupo=="Contexto")
            {
                if(nome is "Processo completo" or "Projeto completo" && !await SelecionarAnexosPdfAsync(nome))return;
                if(nome is not ("Processo completo" or "Projeto completo"))documentosPdf.Clear();
                if(nome=="Somente seleção")fontesPdf.Clear();
                alcancePdf=nome;AtualizarModeloPdf();return;
            }
            if(grupo=="Fontes")
            {
                if(FontesBloqueadasPdf())return;
                if(nome is "Legislação do kit" or "Normas disponíveis" or "QGIS")
                {
                    if(!fontesPdf.Remove(nome))fontesPdf.Add(nome);
                    if(nome=="QGIS")StatusPdf.Text="Lote ativo em Imóveis · "+(fichaVisorAtual?.InscricaoFormatada??"nenhum");
                }
                else if(nome=="Outras pranchas"){await ReferenciaPdfAsync();return;}
                else if(documentosPdf.ContainsKey(nome))documentosPdf.Remove(nome);
                else if(!await AnexarDocumentoPdfAsync(nome))return;
                AtualizarModeloPdf();return;
            }
            if(grupo=="Varredura"&&nome=="Escolher verificações"){await EscolherVarreduraPdfAsync();return;}
            if(grupo=="Revisões"&&nome is "Alinhar versões" or "Sobrepor"){FerramentaPdf("Sobreposição");return;}
            if(grupo=="Localizar"&&nome is "Texto ou elemento livre" or "Janelas por código" or "Medida específica")
            {
                if (await PedirBuscaPdfAsync(nome, PedidoPdf.Text.Trim()) is { Length: > 0 } busca)
                    PostPdf(new {type="search",key=chavePdf,text=busca,exact=nome!="Texto ou elemento livre"});
                return;
            }
            await PerguntarPelaFaixaPdfAsync(acao,PerguntasPdf.Criar(acao));
        }
        catch(Exception e){MostrarLateralPdf();StatusPdf.Text=e.Message;}
    }

    bool FontesBloqueadasPdf()
    {
        if(alcancePdf!="Somente seleção")return false;
        StatusPdf.Text="O alcance Somente seleção bloqueia fontes adicionais. Altere em IA › Contexto para incluí-las.";
        return true;
    }

    async Task<bool> AnexarDocumentoPdfAsync(string nome)
    {
        var sessao=historicoPdf;
        var conversa=sessao.Conversa;
        if(await Perguntas.Atual.AbrirArquivoAsync(".pdf") is not {} arquivo ||
            !PodeAplicarEscolhaPdf(sessao,conversa) || FontesBloqueadasPdf())return false;
        documentosPdf[nome]=arquivo;
        return true;
    }

    // Repetir preserva o texto do histórico, mas usa o alcance atual e exige novamente os anexos de uso único.
    async Task PerguntarPelaFaixaPdfAsync(AcaoPdf acao,string pergunta)
    {
        if(!PodeConsultarPdf())return;
        var (_,grupo,nome)=acao;
        if((grupo=="Revisões" || nome is "Seleções A e B" or "Comparar seleções") && regioesPdf.Length<2)
        {
            StatusPdf.Text="Marque a região A e use Ctrl + arraste para adicionar B. Para outro arquivo, abra uma referência.";
            return;
        }
        if((grupo=="Documentos" || nome is "Consultar legislação" or "Mostrar fundamento") && FontesBloqueadasPdf())return;
        if(nome is "Consultar legislação" or "Mostrar fundamento"){fontesPdf.Add("Legislação do kit");AtualizarModeloPdf();}
        if(grupo=="Documentos"&&nome=="QGIS"){fontesPdf.Add("QGIS");AtualizarModeloPdf();}
        if(grupo=="Documentos"&&nome!="QGIS"&&!documentosPdf.ContainsKey(nome))
        {
            StatusPdf.Text="Selecione o PDF de "+nome+" para anexar o texto ao pedido.";
            if(!await AnexarDocumentoPdfAsync(nome))return;
            AtualizarModeloPdf();
        }
        IniciarPerguntaPdf(pergunta,acao);
    }

    async Task EscolherVarreduraPdfAsync()
    {
        var sessao=historicoPdf;
        var conversa=sessao.Conversa;
        var itens=CatalogoPdf.Acoes.Values.Where(a=>a.Grupo=="Varredura").Skip(1).SkipLast(2).ToList();
        var lista=new ListView { SelectionMode=ListViewSelectionMode.Multiple,MaxHeight=350,ItemsSource=itens.Select(a=>a.Nome).ToList() };
        var d=new ContentDialog { XamlRoot=Raiz.XamlRoot,Title="Verificações da prancha",Content=lista,PrimaryButtonText="Verificar agora",CloseButtonText="Cancelar",IsPrimaryButtonEnabled=false };
        lista.SelectionChanged += (_, _) => d.IsPrimaryButtonEnabled = lista.SelectedItems.Count > 0;
        if(await filaDialogos.MostrarAsync(d, Glifos.Conferir)!=ContentDialogResult.Primary || !PodeAplicarEscolhaPdf(sessao,conversa) || lista.SelectedItems.Count==0)return;
        IniciarPerguntaPdf("Verifique por tema dentro do alcance escolhido e indique a localização e a evidência de cada ocorrência.\n"+string.Join("\n",itens.Where(a=>lista.SelectedItems.Contains(a.Nome)).Select(PerguntasPdf.Criar)));
    }
    async Task PersonalizarPdfAsync()
    {
        var bloco=new StackPanel();
        foreach(var aba in CatalogoPdf.Faixa.Abas.Skip(1).SkipLast(1))
            bloco.Children.Add(new CheckBox {Content=aba.Nome,IsChecked=!preferenciasPdf.Ocultas.Contains(aba.Nome)});
        var d=new ContentDialog {XamlRoot=Raiz.XamlRoot,Title="Categorias visíveis",Content=bloco,PrimaryButtonText="Aplicar",CloseButtonText="Cancelar"};
        if(await filaDialogos.MostrarAsync(d, Glifos.Filtro)!=ContentDialogResult.Primary)return;
        preferenciasPdf.Ocultas=bloco.Children.OfType<CheckBox>().Where(c=>c.IsChecked!=true).Select(c=>(string)c.Content).ToList();
        SalvarPdf();Faixa.Montar(FaixaPdfVisivel(),0);HabilitarFaixaPdf();
    }
    DefinicaoFaixa FaixaPdfVisivel()=>CatalogoPdf.Faixa with { Abas=CatalogoPdf.Faixa.Abas.Where(a=>!preferenciasPdf.Ocultas.Contains(a.Nome)).ToList() };
}
