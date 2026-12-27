using System.Diagnostics;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Pmvni.Legislacao;
using Pmvni.Agentes;
using Pmvni.App.Cad;
using Windows.ApplicationModel.DataTransfer;

namespace Pmvni.App;

public sealed partial class MainWindow
{
    readonly HashSet<string> fontesPdf = [];
    static TextBlock TextoDaPrancha(string valor) => CartoesDePainel.Valor(valor);

    static Border CabecalhoDaConversaPdf(TurnoPdf turno, bool mostrarArquivos)
    {
        var cabecalho = new StackPanel { Spacing = 5 };
        var pergunta = CartoesDePainel.Valor(turno.Pergunta, forte: true);
        AutomationProperties.SetHeadingLevel(pergunta, AutomationHeadingLevel.Level2);
        cabecalho.Children.Add(pergunta);

        void Detalhe(string valor)
        {
            var texto = CartoesDePainel.Apoio(valor);
            texto.IsTextSelectionEnabled = true;
            cabecalho.Children.Add(texto);
        }
        // Normaliza também os resumos das conversas já salvas.
        var resumo = turno.Modelo.Replace(" · 1 imagem(ns)", " · 1 imagem").Replace(" imagem(ns)", " imagens");
        Detalhe($"{turno.Data:dd/MM HH:mm} · {resumo}");
        if (mostrarArquivos && turno.Consulta)
        {
            var nomes = turno.Arquivos.Length > 0 ? turno.Arquivos : ArquivosDasRegioesPdf(turno.Regioes, "PDF principal");
            if (nomes.Length > 0) Detalhe("Arquivos · " + string.Join(", ", nomes));
        }
        return new Border
        {
            Style = (Style)Application.Current.Resources["PmvniPainelCartaoCabecalho"],
            Padding = new Thickness(12, 10, 12, 10), Child = cabecalho
        };
    }

    static RichTextBlock RespostaDaConversaPdf(PdfConversaFormatada resposta)
    {
        // Um controle por resposta permite selecionar um trecho que atravessa vários parágrafos.
        var leitura = new RichTextBlock();
        foreach (var linha in resposta.Linhas)
        {
            bool lista = linha.Marcador.Length > 0;
            var espaco = leitura.Blocks.Count == 0 ? 0 : linha.Titulo ? 14 : linha.Separada ? 10 : lista ? 4 : 6;
            var paragrafo = new Paragraph { Margin = new Thickness(lista ? 6 : 0, espaco, 0, 0) };
            if (linha.Titulo)
            {
                paragrafo.FontWeight = Tipografia.PesoForte;
                paragrafo.FontSize = Tipografia.Leitura;
            }
            if (lista) paragrafo.Inlines.Add(new Run { Text = linha.Marcador, FontWeight = Tipografia.PesoForte });
            foreach (var trecho in linha.Trechos)
            {
                var parte = new Run { Text = trecho.Texto };
                if (trecho.Negrito) parte.FontWeight = Tipografia.PesoForte;
                if (trecho.Italico) parte.FontStyle = Windows.UI.Text.FontStyle.Italic;
                paragrafo.Inlines.Add(parte);
            }
            leitura.Blocks.Add(paragrafo);
        }
        return leitura;
    }

    static Button BotaoDaPrancha(Panel painel,string texto,Action executar)
    {
        var b=CriarBotaoDaPrancha(painel,texto);
        b.Click+=(_,_)=>executar();
        return b;
    }
    Button BotaoDaPranchaAsync(Panel painel,string texto,Func<Task> executar)
    {
        var b=CriarBotaoDaPrancha(painel,texto);
        b.Click+=async (_,_)=>await TentarAsync(executar);
        return b;
    }
    static Button CriarBotaoDaPrancha(Panel painel,string texto)
    {
        var b=new Button { Content=texto,Padding=MotorInterface.RecuoBotaoLeitor };
        // Estes rótulos também aparecem com outras funções no restante do Editor.
        var descricao = texto switch
        {
            "Fechar" => "Fecha a calculadora e volta à conversa sobre a prancha.",
            "Editar" => "Altera o texto desta pergunta na lista de favoritos.",
            "Subir" => "Move a pergunta uma posição para cima nos favoritos.",
            "Excluir" => "Retira esta pergunta dos favoritos.",
            "Filtrar" => "Procura o texto nas perguntas, respostas, modelos e estados desta lista.",
            "Limpar" => "Remove o filtro de pesquisa e mostra de novo a lista completa.",
            "Copiar" => "Copia o texto da resposta para a área de transferência.",
            "Marcar" => "Adiciona a resposta aos itens marcados para revisão.",
            "Desmarcar" => "Retira a resposta da lista de marcados e limpa o estado de acompanhamento.",
            _ => null,
        };
        if (descricao is not null) Dicas.Aplicar(b, texto, descricao);
        painel.Children.Add(b);
        return b;
    }
    void CopiarDaPrancha(string texto,string sucesso="Resposta copiada.")
    {
        try
        {
            var pacote=new DataPackage();
            pacote.SetText(texto);
            Clipboard.SetContent(pacote);
            StatusPdf.Text = sucesso;
        }
        catch (System.Runtime.InteropServices.COMException erro)
        {
            RegistroErros.Gravar("pdf.copiar", erro);
            StatusPdf.Text = "A área de transferência está ocupada. Tente copiar novamente.";
        }
    }
    void EvidenciaPdf(Panel painel,JsonElement item,string nome)
    {
        var titulo = $"{nome} · pág. {item.GetProperty("page")}";
        var b=BotaoDaPrancha(painel,titulo,()=>PostPdf(new { type="goto",key=chavePdf,item }));
        b.MaxWidth=265;
        var arquivo = item.TryGetProperty("filename",out var arq) ? arq.GetString() : null;
        Dicas.Aplicar(b, titulo, string.IsNullOrWhiteSpace(arquivo)
            ? "Localiza a região indicada na página da prancha."
            : $"Localiza a região indicada na página de {arquivo}.");
    }
    void MostrarRegioesPdf()
    {
        SelecoesPdf.Children.Clear();
        for(int i=0;i<regioesPdf.Length;i++)
        {
            int index=i;
            var item=regioesPdf[i];
            var linha=new PainelQuebra { CentrarNaLinha=true };
            var remover = BotaoDaPrancha(linha,"×",()=>PostPdf(new { type="remove",key=chavePdf,index }));
            var dica = $"Remover seleção {(char)('A'+i)}";
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(remover, dica);
            Dicas.Aplicar(remover, dica, "Retira esta região das seleções que acompanham a próxima pergunta.");
            EvidenciaPdf(linha,item,$"{(char)('A'+i)} {item.GetProperty("measure")}");
            SelecoesPdf.Children.Add(linha);
        }
    }
    string filtroDoHistoricoPdf="";
    IEnumerable<TurnoPdf> TurnosDaVistaPdf(int vista)
    {
        var lista=historicoPdf.Turnos.Where(t=>vista switch { 1=>t.Estado!="",2=>true,_=>t.Conversa==historicoPdf.Conversa });
        return vista is 1 or 2 && filtroDoHistoricoPdf.Length!=0
            ? lista.Where(t=>new[]{t.Pergunta,t.Resposta,t.Modelo,t.Estado}.Any(v=>v.Contains(filtroDoHistoricoPdf,StringComparison.OrdinalIgnoreCase)))
            : lista;
    }
    JsonElement[] resultadosBuscaPdf = [];
    void TrocarConversaPdf(int conversa, bool nova=false)
    {
        if (historicoPdf.Conversa != conversa)
        {
            if (consultaPdf != null)
            {
                StatusPdf.Text="Aguarde a consulta ou use Cancelar antes de trocar de conversa.";
                return;
            }
            historicoPdf.Conversa=conversa;
            documentosPdf.Clear();
            fontesPdf.Clear();
            compararModeloPdf=null;
            modoPdf="Técnico";
            // Ao retomar, preserve o rascunho e o recorte, inclusive a restrição Somente seleção.
            if (nova || alcancePdf is "Projeto completo" or "Processo completo") alcancePdf="Automático";
            if (nova)
            {
                PedidoPdf.Text="";
                FerramentaPdf("Limpar seleção");
            }
            StatusPdf.Text="";
            AtualizarModeloPdf();
            SalvarPdf();
        }
        if (VistaPdf.SelectedIndex==0) ExibirConversaPdf();
        else VistaPdf.SelectedIndex=0;
    }

    async Task<string?> EditarFavoritaPdfAsync(string texto)
    {
        var entrada = new TextBox { Text = texto, TextWrapping = TextWrapping.Wrap, AcceptsReturn = true, MaxHeight = 260 };
        var d = new ContentDialog { Title = "Editar pergunta", Content = entrada, PrimaryButtonText = "Salvar", CloseButtonText = "Cancelar" };
        entrada.TextChanged += (_, _) =>
        {
            var nova = entrada.Text.Trim();
            bool repetida = nova != texto && preferenciasPdf.Favoritos.Contains(nova);
            entrada.Description = repetida ? "Esta pergunta já está nos favoritos." : null;
            d.IsPrimaryButtonEnabled = nova.Length > 0 && !repetida;
        };
        return await filaDialogos.MostrarAsync(d, Glifos.Editar) == ContentDialogResult.Primary ? entrada.Text.Trim() : null;
    }

    Task MostrarFontePdfAsync(FontePrancha fonte) =>
        MostrarDialogoAsync("Fonte " + fonte.Numero, new ScrollViewer { MaxHeight = 420,
            Content = TextoDaPrancha(fonte.Titulo + " · pág. " + fonte.Pagina + "\n\n" + fonte.Trecho) }, Glifos.Livro);

    void ExibirConversaPdf()
    {
        calculoAguardandoSelecaoPdf=null;
        var painel=MensagensPdf;
        painel.Children.Clear();
        int vista=VistaPdf.SelectedIndex;
        if (vista == 4)
        {
            BotaoDaPrancha(painel, "Voltar à conversa", () => VistaPdf.SelectedIndex = 0);
            if (resultadosBuscaPdf.Length == 0)
                painel.Children.Add(TextoDaPrancha("Nenhuma ocorrência. Use a busca na faixa para localizar texto no PDF."));
            foreach (var item in resultadosBuscaPdf)
                EvidenciaPdf(painel, item, item.GetProperty("measure").GetString()!);
            RolagemPdf.ChangeView(null, 0, null, true);
            return;
        }
        if(vista==3)
        {
            foreach(var texto in preferenciasPdf.Favoritos)
            {
                painel.Children.Add(TextoDaPrancha(texto));
                var linha=new PainelQuebra { CentrarNaLinha=true };
                BotaoDaPrancha(linha,"Perguntar",()=>IniciarPerguntaPdf(texto));
                BotaoDaPranchaAsync(linha,"Editar",async ()=>
                {
                    if (await EditarFavoritaPdfAsync(texto) is not { Length: > 0 } nova) return;
                    int i=preferenciasPdf.Favoritos.IndexOf(texto);
                    if(i>=0)preferenciasPdf.Favoritos[i]=nova;
                    SalvarPdf();ExibirConversaPdf();
                });
                BotaoDaPrancha(linha,"Subir",()=>
                {
                    var i=preferenciasPdf.Favoritos.IndexOf(texto);
                    if(i<1)return;
                    preferenciasPdf.Favoritos.RemoveAt(i);preferenciasPdf.Favoritos.Insert(i-1,texto);SalvarPdf();ExibirConversaPdf();
                });
                BotaoDaPrancha(linha,"Excluir",()=>{preferenciasPdf.Favoritos.Remove(texto);SalvarPdf();ExibirConversaPdf();});
                painel.Children.Add(linha);
            }
        }
        else
        {
            var lista=TurnosDaVistaPdf(vista);
            if(vista is 1 or 2)
            {
                var busca=new TextBox {PlaceholderText="Buscar no histórico e nos estados",Text=filtroDoHistoricoPdf};
                busca.KeyDown+=(_,e)=>
                {
                    if(e.Key!=Windows.System.VirtualKey.Enter)return;
                    e.Handled=true;
                    filtroDoHistoricoPdf=busca.Text.Trim();
                    ExibirConversaPdf();
                };
                painel.Children.Add(busca);
                var botoes=new PainelQuebra { CentrarNaLinha=true };
                BotaoDaPrancha(botoes,"Filtrar",()=>{filtroDoHistoricoPdf=busca.Text.Trim();ExibirConversaPdf();});
                BotaoDaPrancha(botoes,"Limpar",()=>{filtroDoHistoricoPdf="";ExibirConversaPdf();});
                painel.Children.Add(botoes);
                if(!lista.Any())painel.Children.Add(TextoDaPrancha("Nenhum item encontrado."));
            }
            foreach(var t in vista==0?lista:lista.Reverse())
            {
                var bloco = new StackPanel { Style = (Style)Application.Current.Resources["PmvniPainelCartaoCorpo"] };
                var resposta = PdfConversaFormatada.Ler(t.Resposta);
                bloco.Children.Add(RespostaDaConversaPdf(resposta));
                bloco.Children.Add(CartoesDePainel.Separador());
                var referencias = new PainelQuebra { CentrarNaLinha=true };
                int n=0;
                foreach(var item in t.Regioes) EvidenciaPdf(referencias,item,"Ver "+(char)('A'+n++));
                foreach(var fonte in t.Fontes)
                    BotaoDaPranchaAsync(referencias,$"Fonte {fonte.Numero} · pág. {fonte.Pagina}",async ()=>
                    {
                        if(fonte.Id.StartsWith("kit/",StringComparison.Ordinal))
                        {
                            await MostrarFontePdfAsync(fonte);
                            return;
                        }
                        await MudarModuloAsync(Modulo.Legislacao);
                        await AbrirLeiAsync(fonte.Id,fonte.Pagina);
                    });
                if(referencias.Children.Count>0)bloco.Children.Add(referencias);
                var linha=new PainelQuebra { CentrarNaLinha=true };
                BotaoDaPrancha(linha,"Copiar",()=>CopiarDaPrancha(resposta.Texto));
                if(t.Consulta)BotaoDaPrancha(linha,"Editar pergunta",()=>PreencherPdf(t.Pergunta));
                if(t.ValoresCalculo is { } valores && CatalogoPdf.Acoes.Values.Any(a=>a.Grupo=="Calculadora" && a.Nome==t.Pergunta)
                    && valores.Length==CalculadoraPdf.Campos(t.Pergunta).Length)
                    BotaoDaPrancha(linha,"Ajustar valores",()=>FormularioCalculoPdf(t.Pergunta,
                        valores.Select(v=>(double?)v).ToArray(),t.Regioes,"Revise os dados deste cálculo."));
                BotaoDaPrancha(linha,t.Estado==""?"Marcar":"Desmarcar",()=>{t.Estado=t.Estado==""?"Revisar":"";SalvarPdf();ExibirConversaPdf();});
                bloco.Children.Add(linha);
                if(t.Estado!="")
                {
                    var estado=new ComboBox {Header="Acompanhamento",ItemsSource=new[]{"Revisar","Confirmar","Descartar","Aguardar correção","Correção parcial","Corrigido"},SelectedItem=t.Estado};
                    estado.SelectionChanged+=(_,_)=>{if(estado.SelectedItem is string novo){t.Estado=novo;SalvarPdf();}};
                    bloco.Children.Add(estado);
                }
                if(vista!=0)
                {
                    BotaoDaPrancha(bloco,"Retomar conversa",()=>TrocarConversaPdf(t.Conversa));
                    BotaoDaPrancha(bloco,"Excluir do histórico",()=>{historicoPdf.Turnos.Remove(t);SalvarPdf();ExibirConversaPdf();HabilitarFaixaPdf();});
                }
                painel.Children.Add(new Border
                {
                    Style = (Style)Application.Current.Resources["PmvniPainelCartao"],
                    Child = new StackPanel { Children = { CabecalhoDaConversaPdf(t, vista == 2), bloco } }
                });
            }
        }
        if(painel.Children.Count==0) painel.Children.Add(TextoDaPrancha(vista switch {
            1=>"Marque uma resposta para consultá-la aqui.",2=>"Nenhuma consulta neste documento.",3=>"Use Favoritos para fixar um pedido.",
            _=>"Os comandos de análise da faixa consultam a IA ao clicar. Selecione uma região ou use a página atual. A calculadora usa os dados locais." }));
        // Em respostas longas, começar pela pergunta e pela conclusão, não pela última linha.
        if (vista == 0 && painel.Children.LastOrDefault() is Border ultimo)
            DispatcherQueue.TryEnqueue(() =>
            {
                if (ultimo.Parent == painel && VistaPdf.SelectedIndex == 0)
                    ultimo.StartBringIntoView(new BringIntoViewOptions { VerticalAlignmentRatio = 0, AnimationDesired = false });
            });
    }
    void PreencherPdf(string texto)
    {
        MostrarLateralPdf();
        VistaPdf.SelectedIndex=0;
        if(texto.Length>0)PedidoPdf.Text=texto;
        PedidoPdf.SelectionStart=PedidoPdf.Text.Length;
        PedidoPdf.Focus(FocusState.Programmatic);
    }

    sealed record FontePrancha(int Numero,string Id,string Titulo,int Pagina,string Trecho);
    async Task<List<FontePrancha>> FontesDaPranchaAsync(string pedido,CancellationToken ct)
    {
        var indice=await legislacao.IndiceAsync();
        var termos=Regex.Matches(pedido.ToLowerInvariant(),@"[\p{L}\d]{4,}").Select(m=>m.Value)
            .Where(t=>!"para esta esse essa como qual sobre analise verifique confira indique seleção trecho dados projeto prancha mostre medida apresente evidências".Split(' ').Contains(t))
            .Distinct().Take(8).ToArray();
        return await Task.Run(()=>
        {
            var anexos=legislacao.Acervo.Listar().ToDictionary(a=>a.Id);
            var encontrados=new List<ResultadoPesquisa>();
            foreach(var termo in termos)
            {
                ct.ThrowIfCancellationRequested();
                // OCR serve para localizar a página para conferência, não como fonte de citação.
                encontrados.AddRange(indice.Pesquisar(termo).Resultados.Where(r => !r.Ocr).Take(15));
            }
            return encontrados.Where(r=>anexos.ContainsKey(r.AnexoId)).GroupBy(r=>(r.AnexoId,r.Pagina))
                .OrderByDescending(g=>g.Count()).Take(8).Select((g,i)=>new FontePrancha(i+1,g.Key.AnexoId,anexos[g.Key.AnexoId].Titulo,
                    g.Key.Pagina,string.Join(" … ",g.Select(r=>r.Trecho).Distinct()))).ToList();
        },ct);
    }
    static string[] ArquivosDasRegioesPdf(JsonElement[] regioes,string principal) =>
        regioes.Select(r=>r.TryGetProperty("filename",out var nome) ? nome.GetString() ?? "Referência" : principal)
            .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();

    Func<Pecas,ModeloPrancha,string,List<string>,CancellationToken,Task<RespostaIaCad>> consultarModeloPdf = null!;

    // A fila da faixa precisa continuar atendendo ao comando Cancelar enquanto o provedor responde.
    void IniciarPerguntaPdf(string pedido, AcaoPdf? acao=null) => _ = EnviarPedidoPdfAsync(pedido,acao);

    async Task EnviarPedidoPdfAsync(string? pronto=null,AcaoPdf? acao=null)
    {
        if(!PodeConsultarPdf())return;
        var texto=(pronto??PedidoPdf.Text).Trim();
        if(texto.Length==0){PedidoPdf.Focus(FocusState.Programmatic);return;}
        var sessao=historicoPdf;
        var principal=Path.GetFileName(caminhoPdf);
        var conversa=sessao.Conversa;
        var modelo=ModeloPrancha.TentarLer(ajustes.ModeloPdf);
        if(modelo is null){StatusPdf.Text="Selecione o modelo do PDF em IA › Modelo.";return;}
        var scope=alcancePdf;
        var modo=modoPdf;
        var fontes=scope=="Somente seleção"?Array.Empty<string>():fontesPdf.ToArray();
        var arquivos=scope=="Somente seleção"?Array.Empty<string>():documentosPdf.Values.ToArray();
        var segundo=compararModeloPdf;
        var ficha=fichaVisorAtual;
        var visor=baseDoVisor;
        var cadastro=baseImoveis??visor;
        var inicio=DateTimeOffset.Now;
        var tempoTotal=Stopwatch.StartNew();
        using var consulta=CancellationTokenSource.CreateLinkedTokenSource(vidaCad.Token);
        IniciarConsultaPdf(consulta);
        var ct=consulta.Token;
        try
        {
            StatusPdf.Text="Preparando evidências…";
            var m=await CapturarPdfAsync(scope,ct);
            ct.ThrowIfCancellationRequested();
            var imagens=m.GetProperty("data").EnumerateArray().Select(v=>v.GetString()!).ToList();
            var refs=EvidenciasPdf.RegioesDaCaptura(m);
            var comparar=acao?.Grupo=="Revisões" || acao?.Nome is "Seleções A e B" or "Comparar seleções";
            var selecionadas=EvidenciasPdf.Conferir(scope,refs,imagens,comparar);
            TurnoPdf? conta=null;
            string? memoria=null;
            if(CalculoDaSelecaoPdf.Operacao(acao) is { } operacao)
            {
                var baseCalculo=selecionadas.Length==0 ? refs : selecionadas;
                var dados=await Task.Run(()=>CalculoDaSelecaoPdf.Ler(operacao,baseCalculo),ct);
                ct.ThrowIfCancellationRequested();
                if(dados.Valores.All(v=>v.HasValue))
                {
                    var valores=dados.Valores.Select(v=>v!.Value).ToArray();
                    // Uma conta local inviável não impede a consulta. A IA recebe as evidências sem esse apoio.
                    try
                    {
                        memoria=CalculadoraPdf.Calcular(operacao,valores);
                        conta=CriarCalculoPdf(operacao,valores,baseCalculo,dados.Origens,conversa);
                    }
                    catch(ArgumentException){ memoria=null; }
                }
            }
            var pecas=await LerPecasAsync();
            ct.ThrowIfCancellationRequested();
            var zona=fontes.Contains("QGIS")?await Task.Run(()=>DadosDaZonaCad(pecas,null,null,ficha,visor,cadastro),ct):null;
            var pranchas=ArquivosDasRegioesPdf(refs,principal);
            var rotulados=EvidenciasPdf.RotularAnexos(arquivos,pranchas.Append(principal));
            var documentos=await ExtrairAnexosPdfAsync(rotulados,ct);
            var assunto=string.Join(" ",(selecionadas.Length>0?selecionadas:refs).Select(r=>r.TryGetProperty("text",out var t)?t.GetString():""));
            var busca=assunto.Length>0?assunto[..Math.Min(assunto.Length,500)]+" "+texto:texto;
            ct.ThrowIfCancellationRequested();
            var anexos=fontes.Contains("Legislação do kit") ? await ConsultarKitPdfAsync(busca,pecas,ct) : new List<FontePrancha>();
            if(fontes.Contains("Normas disponíveis"))
                foreach(var fonte in await FontesDaPranchaAsync(busca,ct))anexos.Add(fonte with {Numero=anexos.Count+1});
            // Evita reintroduzir por meio do histórico um documento ou uma fonte já retirados.
            var alcanceSimples=arquivos.Length==0 && fontes.Length==0 && segundo==null && modo!="Segunda opinião" ? scope : null;
            var contexto=new {
                paginas=m.GetProperty("pages"),textoDoPdf=m.GetProperty("texts"),
                acervo=anexos, documentos, zona, calculoLocal=memoria,
                anteriores=alcanceSimples is null or "Somente seleção" or "Prancha atual" ? null :
                    sessao.Turnos.Where(t=>t.Conversa==conversa && t.AlcanceSemFontes==alcanceSimples && t.Consulta && !t.Comparacao && t.ChaveModelo == modelo.Chave && CalculoDaSelecaoPdf.MesmasRegioes(t.Regioes,refs))
                        .TakeLast(3).Select(t=>new {t.Pergunta,t.Resposta})
            };
            var prompt=PerguntasPdf.MontarPedido(texto,acao,modo,scope,refs,contexto);
            ct.ThrowIfCancellationRequested();
            var nomeModelo = ModeloDaPerguntaPdf.Nome(modelo);
            StatusPdf.Text="Consultando "+nomeModelo+"…";
            var cronometro=Stopwatch.StartNew();
            var resposta=await consultarModeloPdf(pecas,modelo,prompt,imagens,ct);
            var primeira = new UsoModeloPdf(nomeModelo,cronometro.Elapsed,resposta.Tokens);
            UsoModeloPdf? segunda = null;
            var resultado=resposta.Texto;
            if(segundo!=null)
            {
                ct.ThrowIfCancellationRequested();
                var outroModelo=ModeloPrancha.Ler(segundo);
                var nomeOutro=ModeloDaPerguntaPdf.Nome(outroModelo);
                StatusPdf.Text="Segunda consulta · "+nomeOutro;
                cronometro.Restart();
                try
                {
                    var outra=await consultarModeloPdf(pecas,outroModelo,prompt,imagens,ct);
                    segunda=new(nomeOutro,cronometro.Elapsed,outra.Tokens);
                    resultado=nomeModelo+"\n"+resultado+"\n\n"+nomeOutro+"\n"+outra.Texto;
                }
                catch(Exception erro) when(erro is not OperationCanceledException)
                {
                    segunda=new(nomeOutro,cronometro.Elapsed,null,Falhou:true);
                    resultado+="\n\nSegunda consulta indisponível · "+erro.Message;
                }
            }
            ct.ThrowIfCancellationRequested();
            if(sessao!=historicoPdf||fechada)return;
            var uso=new UsoConsultaPdf(tempoTotal.Elapsed,imagens.Count,primeira,segunda);
            var resumo=$"{nomeModelo} · {uso.Resumo()} · {scope}";
            if(scope.Contains("completo"))resumo+=$" · texto de {m.GetProperty("texts").GetArrayLength()}/{m.GetProperty("pages")} páginas (limite de 52 mil caracteres)";
            if(refs.Any(r=>r.TryGetProperty("reduced",out _)))resumo+=" · recorte reduzido, selecione uma área menor para ler letras pequenas";
            if(rotulados.Length>0)resumo+=" · "+string.Join(", ",rotulados.Select(a=>a.Nome));
            var usados=pranchas.Concat(rotulados.Select(a=>a.Nome)).ToArray();
            // Só consuma a escolha deste envio depois que houver resposta. Falhas permitem tentar de novo.
            if(arquivos.Length>0 && alcancePdf==scope && documentosPdf.Values.SequenceEqual(arquivos))
            {
                documentosPdf.Clear();
                if(alcancePdf is "Projeto completo" or "Processo completo")alcancePdf="Automático";
            }
            if(segundo!=null && compararModeloPdf==segundo){compararModeloPdf=null;modoPdf="Técnico";}
            if(conta!=null)sessao.Turnos.Add(conta);
            sessao.Turnos.Add(new(texto,resultado,resumo,refs,inicio,conversa)
                {Fontes=anexos,Consulta=true,Uso=uso,Comando=acao,ChaveModelo=modelo.Chave,Arquivos=usados,Comparacao=segundo!=null,AlcanceSemFontes=alcanceSimples});
            if(pronto==null && PedidoPdf.Text.Trim()==texto)PedidoPdf.Text="";
            if(sessao.Conversa==conversa && moduloAtual==Modulo.Pdf)
            {
                MostrarLateralPdf();
                VistaPdf.SelectedIndex=0;
            }
            StatusPdf.Text=fontes.Any(f=>f!="QGIS")&&anexos.Count==0?"Nenhum trecho encontrado no acervo.":"";
            SalvarPdf();ExibirConversaPdf();
        }
        catch(Exception e) when(ct.IsCancellationRequested || e is OperationCanceledException){if(sessao==historicoPdf&&!fechada)StatusPdf.Text="Consulta cancelada.";}
        catch(Exception e){if(sessao==historicoPdf&&!fechada)StatusPdf.Text=modelo.Nome+" · "+e.Message;}
        finally { TerminarConsultaPdf(); }
    }
}
