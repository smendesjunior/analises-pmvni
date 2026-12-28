using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using System.Security.Cryptography;

namespace Pmvni.App;

public sealed partial class MainWindow
{
    async Task ConferirModeloPdfAsync()
    {
        var original = ajustes.ModeloPdf;
        var cad = ajustes.ModeloCad;
        var consultar = consultarModeloPdf;
        var rascunho = PedidoPdf.Text;
        var total = historicoPdf.Turnos.Count;
        ModeloPrancha[] catalogo = [ModeloPrancha.Ler("chatgpt:gpt-teste"), ModeloPrancha.Ler("chatgpt:gpt-teste#low"),
            ModeloPrancha.Ler("claude:claude-teste"), ModeloPrancha.Ler("claude:claude-teste#high")];
        try
        {
            ajustes.ModeloPdf = catalogo[0].Chave;
            foreach (var (nome, destino) in new[] { ("Claude", 2), ("Esforço", 3), ("ChatGPT", 1) })
            {
                var atual = ModeloPrancha.Ler(ajustes.ModeloPdf);
                var opcoes = ModeloDaPerguntaPdf.Opcoes(nome, atual, catalogo);
                var (dialogo, escolha) = SeletorModeloPdf(nome, atual, catalogo, opcoes, instalado: true);
                var caixas = ((StackPanel)dialogo.Content).Children.OfType<ComboBox>().ToArray();
                if (caixas.Length != (nome == "Esforço" ? 1 : 2) || caixas[^1].Items.Count != 2)
                    throw new InvalidOperationException("Seletores do PDF incorretos em " + nome);
                caixas[^1].SelectedIndex = destino == 2 ? 0 : 1;
                if (escolha() != catalogo[destino] || !dialogo.IsPrimaryButtonEnabled || ajustes.ModeloPdf != atual.Chave)
                    throw new InvalidOperationException("A seleção do PDF não aguardou a confirmação ou perdeu o nível.");
                AplicarModeloPdf(escolha()!, instalado: true);
                if (ajustes.ModeloPdf != catalogo[destino].Chave || ajustes.ModeloCad != cad || PedidoPdf.Text != rascunho ||
                    NomeModeloPdf.Text != ModeloDaPerguntaPdf.Nome(catalogo[destino]))
                    throw new InvalidOperationException("Falha ao aplicar somente a escolha de IA da página PDF.");
            }
            var chamadas = new List<string>();
            consultarModeloPdf = (_, modelo, _, _, _) =>
            {
                chamadas.Add(modelo.Chave);
                return Task.FromResult(new Cad.RespostaIaCad("Resposta local", modelo.Nome)
                {
                    Tokens = chamadas.Count == 1 ? new(12, 7, 3, null, null, true) : null
                });
            };
            compararModeloPdf = catalogo[3].Chave;
            modoPdf = "Comparar IAs";
            await EnviarPedidoPdfAsync("Compare os modelos.");
            if (!chamadas.SequenceEqual([catalogo[1].Chave, catalogo[3].Chave]) ||
                historicoPdf.Turnos.Last().Uso is not { Imagens: 1, Principal.Tokens.Entrada: 12, Segunda: { Tokens: null } } uso ||
                uso.Duracao < uso.Principal.Duracao + uso.Segunda.Duracao || PedidoPdf.Text != rascunho)
                throw new InvalidOperationException("A comparação PDF perdeu o modelo, a medição ou o rascunho.");
            var consultas = historicoPdf.Turnos.Count(t => t.Conversa == historicoPdf.Conversa && t.Consulta);
            foreach (var arquivos in new[] { true, false })
                if (PainelDeConsultasPdf(arquivos).Children.OfType<Border>().Count() != consultas)
                    throw new InvalidOperationException("A lista de consultas do PDF incluiu cálculos locais.");
        }
        finally
        {
            consultarModeloPdf = consultar;
            ajustes.ModeloPdf = original;
            compararModeloPdf = null;
            modoPdf = "Técnico";
            historicoPdf.Turnos.RemoveRange(total, historicoPdf.Turnos.Count - total);
            AtualizarModeloPdf();
            ExibirConversaPdf();
        }
    }

    void ConferirLeituraDoHistoricoPdf()
    {
        var pasta = Directory.CreateTempSubdirectory("pmvni-teste-historico-pdf-");
        var arquivo = Path.Combine(pasta.FullName, "teste.json");
        var aviso = StatusPdf.Text;
        try
        {
            const string valido = """{"turnos":[{"pergunta":"A","resposta":"B","modelo":"C","data":"2026-01-01T12:00:00Z","conversa":0,"regioes":[{"page":1}],"fontes":[]}]}""";
            File.WriteAllText(arquivo, valido);
            if (LerDadosPdf<HistoricoPdf>(arquivo).Turnos.Count != 1)
                throw new InvalidOperationException("O histórico PDF válido sem nome de referência foi recusado.");
            HistoricoPdf bloqueado;
            using (File.Open(arquivo, FileMode.Open, FileAccess.Read, FileShare.None))
                bloqueado = LerDadosPdf<HistoricoPdf>(arquivo);
            GravarDadosPdf(arquivo, bloqueado);
            if (File.ReadAllText(arquivo) != valido)
                throw new InvalidOperationException("A falha de leitura apagou o histórico PDF válido.");
            var relido = LerDadosPdf<HistoricoPdf>(arquivo);
            relido.Rascunho = "Edição após a releitura";
            GravarDadosPdf(arquivo, relido);
            if (LerDadosPdf<HistoricoPdf>(arquivo).Rascunho != relido.Rascunho)
                throw new InvalidOperationException("O histórico PDF ficou bloqueado após a releitura.");
            foreach (var invalido in new[] {
                valido.Replace("""{"page":1}""", "{}"),
                valido.Replace("""{"page":1}""", """{"page":1,"filename":12}"""),
                valido.Replace("\"fontes\":[]", "\"fontes\":[null]") })
            {
                File.WriteAllText(arquivo, invalido);
                var recuperado = LerDadosPdf<HistoricoPdf>(arquivo);
                var copia = pasta.GetFiles("teste.json.*.bak").SingleOrDefault();
                if (recuperado.Turnos.Count != 0 || copia is null || File.ReadAllText(copia.FullName) != invalido)
                    throw new InvalidOperationException("O histórico PDF incompleto não foi isolado com cópia de segurança.");
                copia.Delete();
            }
        }
        finally
        {
            StatusPdf.Text = aviso;
            pasta.Delete(recursive: true);
        }
    }

    // Exercita a ponte, o PDF.js, o recorte e todas as abas no executável empacotado.
    // Só usa o recurso institucional já embutido. Nunca consulta o provedor nem grava histórico.
    async Task ConferirPaginaPdfAsync()
    {
        if (!Autoteste.Ativo) return;
        ConferirLeituraDoHistoricoPdf();
        foreach (var largura in new[] { 280, 320, 480, 699, 700, 1024, 1366, 1920, 3840 })
        foreach (var preferencia in new[] { 0, 300, 390, 820, 4096 })
        {
            var (compacto, painel) = DimensoesPainelPdf(largura, preferencia);
            if (painel <= 0 || painel > largura || painel > 820 || compacto != (largura < 700) ||
                !compacto && largura - painel - DivisorPdf.Width < 340)
                throw new InvalidOperationException("Largura do painel PDF inválida em " + largura);
        }
        PainelPdf.Visibility = Visibility.Visible;
        VazioPdf.Visibility = Visibility.Collapsed;
        Faixa.Montar(CatalogoPdf.Faixa, 0);
        foreach (var aba in CatalogoPdf.Faixa.Abas)
        {
            Faixa.EscolherAba(aba.Nome);
            foreach (var comando in aba.Comandos.SelectMany(c => c.Itens ?? [c]))
                if (!manipuladores.ContainsKey(comando.Id))
                    throw new InvalidOperationException("Comando PDF sem vínculo: " + comando.Id);
        }
        await PrepararPdfAsync();
        using var entrada = typeof(Pmvni.Revisao.CarimboAprovado).Assembly.GetManifestResourceStream("Pmvni.CarimboAprovado.pdf")
            ?? throw new InvalidOperationException("PDF de teste não encontrado.");
        using var memoria = new MemoryStream();
        await entrada.CopyToAsync(memoria);
        bytesPdf = memoria.ToArray();
        chavePdf = Convert.ToHexString(SHA256.HashData(bytesPdf));
        PostPdf(new { type = "open", key = chavePdf, filename = "Teste.pdf" });
        for (int i = 0; i < 160 && !prontoPdf; i++) await Task.Delay(100);
        if (!prontoPdf) throw new InvalidOperationException("Abrir PDF no autoteste. " + StatusPdf.Text);
        requisicaoPdf = Guid.NewGuid().ToString("N");
        capturaPdf = new(TaskCreationOptions.RunContinuationsAsynchronously);
        PostPdf(new { type = "capture", key = chavePdf, request = requisicaoPdf, scope = "Prancha atual" });
        var m = await capturaPdf.Task.WaitAsync(TimeSpan.FromSeconds(25));
        if (m.GetProperty("refs").GetArrayLength()!=1 || m.GetProperty("data")[0].GetString() is not { } png ||
            !png.StartsWith("iVBOR",StringComparison.Ordinal))
            throw new InvalidDataException("O leitor não gerou uma imagem PNG.");
        var regiao = new { page=1, pts=new[]{new[]{10,10},new[]{80,10},new[]{80,80},new[]{10,80}}, measure="", kind="Retângulo", closed=true };
        PostPdf(new { type="goto", key=chavePdf, item=regiao });
        for(int i=0; i<50 && regioesPdf.Length==0; i++) await Task.Delay(100);
        if (regioesPdf.Length!=1) throw new InvalidOperationException("O leitor não recuperou a região selecionada. "+StatusPdf.Text);
        requisicaoPdf=Guid.NewGuid().ToString("N");
        capturaPdf = new(TaskCreationOptions.RunContinuationsAsynchronously);
        PostPdf(new { type="capture", key=chavePdf, request=requisicaoPdf, scope="Somente seleção" });
        var recorte = await capturaPdf.Task.WaitAsync(TimeSpan.FromSeconds(15));
        if (recorte.GetProperty("data")[0].GetString() == png) throw new InvalidOperationException("O recorte contém a prancha inteira.");
        VistaPdf.SelectedIndex = 2;
        PostPdf(new { type = "search", key = chavePdf, text = "PMVNI-AUTOTESTE-SEM-OCORRENCIA" });
        for (int i = 0; i < 120 && VistaPdf.SelectedIndex != 4; i++) await Task.Delay(100);
        if (VistaPdf.SelectedIndex != 4 || resultadosBuscaPdf.Length != 0 || ComplementosPdf.Children.Count < 2)
            throw new InvalidOperationException("Vista de busca vazia não foi exibida. " + StatusPdf.Text);
        PreencherPdf("Teste de retorno à conversa");
        if (VistaPdf.SelectedIndex != 0 || !PedidoPdf.Text.Contains("Teste de retorno à conversa"))
            throw new InvalidOperationException("Retorno da busca à conversa não funcionou.");
        // Um comando pronto deve executar a captura e preservar o que está em edição.
        moduloAtual=Modulo.Pdf;
        var chamadas=0;
        string prompt="";
        consultarModeloPdf=(_,modelo,pedido,imagens,_)=>
        {
            chamadas++;
            prompt=pedido;
            if(imagens.Count!=1 || !imagens[0].StartsWith("iVBOR",StringComparison.Ordinal))
                throw new InvalidOperationException("Consulta sem o recorte PNG.");
            return Task.FromResult(new Cad.RespostaIaCad("Resposta de teste "+chamadas,modelo.Nome));
        };
        alcancePdf="Somente seleção";
        FerramentaPdf("Limpar seleção");
        for (int i=0; i<60 && regioesPdf.Length!=0; i++) await Task.Delay(50);
        if(regioesPdf.Length!=0) throw new InvalidOperationException("O leitor não limpou a seleção.");
        var rascunho=PedidoPdf.Text;
        var idAnterior=requisicaoPdf;
        await ComandoPdfAsync(new("Página Inicial","Está correto?","Está correto?"));
        for(int i=0;i<120 && consultaPdf!=null;i++) await Task.Delay(50);
        if(PedidoPdf.Text!=rascunho || requisicaoPdf==idAnterior || !StatusPdf.Text.Contains("seleção"))
            throw new InvalidOperationException("A pergunta pronta não executou a consulta ou alterou o rascunho.");
        if(chamadas!=0)throw new InvalidOperationException("O escopo estrito aceitou uma consulta sem seleção.");
        alcancePdf="Seleção e entorno";
        await EnviarPedidoPdfAsync("Leia somente o entorno da seleção.");
        if(chamadas!=0 || PedidoPdf.Text!=rascunho || !StatusPdf.Text.Contains("seleção"))
            throw new InvalidOperationException("Uma consulta de entorno sem seleção foi ampliada para a página.");
        // Calcular antes de selecionar deve pedir dados na lateral e usar a próxima seleção.
        await ComandoPdfAsync(new("Medir","Calculadora","Áreas"));
        if(RodapeCalculoPdf.Child is not StackPanel formulario ||
            formulario.Children.OfType<Microsoft.UI.Xaml.Controls.TextBox>().Count()!=2)
            throw new InvalidOperationException("A calculadora não ofereceu os campos ausentes na lateral.");
        var medida=new {page=1,pts=regiao.pts,kind="Medir retângulo",closed=true,measure="2,5 m × 4 m",
            sidesM=new[]{2.5,4.0},scale=new{k=.1}};
        PostPdf(new { type="goto",key=chavePdf,item=medida });
        for(int i=0; i<60 && regioesPdf.Length==0; i++)await Task.Delay(50);
        if(regioesPdf.Length==0)throw new InvalidOperationException("A medição não foi restaurada.");
        for(int i=0;i<200 && consultaPdf!=null;i++) await Task.Delay(50);
        if(historicoPdf.Turnos.LastOrDefault() is not { ValoresCalculo:[2.5,4] } conta ||
            !conta.Resposta.Contains("10,00 m²") || chamadas!=0 || PedidoPdf.Text!=rascunho)
            throw new InvalidOperationException("A calculadora não usou as medidas locais. "+StatusPdf.Text);
        async Task EsperarResposta()
        {
            for(int i=0;i<200 && consultaPdf!=null;i++)await Task.Delay(50);
            if(consultaPdf!=null)throw new InvalidOperationException("A resposta não chegou à conversa.");
        }
        alcancePdf="Somente seleção";
        await EnviarPedidoPdfAsync();
        if(chamadas!=1 || !prompt.EndsWith("Pedido do analista: "+rascunho+"\n",StringComparison.Ordinal) ||
            historicoPdf.Turnos.Last().Pergunta!=rascunho || PedidoPdf.Text!="")
            throw new InvalidOperationException("A pergunta digitada não chegou ao modelo com o recorte. "+StatusPdf.Text);
        PreencherPdf(rascunho);
        await ConferirModeloPdfAsync();
        foreach(AcaoPdf acao in new AcaoPdf[] {
            new("Página Inicial","Está correto?","Está correto?"),
            new("Acessibilidade","Rampas","Calcular inclinação"),
            new("Acessibilidade","Escadas","Conferir escada"),
            new("Edificação","Ambientes","Cozinha"),
            new("Urbanismo","Estacionamento","Contar vagas"),
            new("Medir","Índices","Taxa de ocupação"),
            new("IA","Varredura","Cálculos"),
            new("IA","Modelo","Repetir") })
        {
            var antes=chamadas;
            var pergunta=acao.Nome=="Repetir"?historicoPdf.Turnos.Last().Pergunta:PerguntasPdf.Criar(acao);
            MostrarLateralPdf(false);
            var id=CatalogoPdf.Acoes.Single(kv=>kv.Value==acao).Key;
            await manipuladores[id]();
            await EsperarResposta();
            var turno=historicoPdf.Turnos.Last();
            if(chamadas!=antes+1 || !prompt.EndsWith("Pedido do analista: "+pergunta+"\n",StringComparison.Ordinal) || prompt.Contains(rascunho) ||
                (acao.Nome=="Conferir escada" && !prompt.Contains("número de espelhos × altura")) ||
                turno.Pergunta!=pergunta || turno.Resposta!="Resposta de teste "+chamadas || turno.Regioes.Length!=1 ||
                PedidoPdf.Text!=rascunho || VistaPdf.SelectedIndex!=0 || LateralPdf.Visibility!=Visibility.Visible ||
                CartoesConversaPdf.ItemsSourceView.Count!=historicoPdf.Turnos.Count)
                throw new InvalidOperationException("Falha na execução pela faixa de "+acao.Nome+". "+StatusPdf.Text);
        }
        // Mesmo após mudar o catálogo, Repetir deve enviar exatamente o pedido registrado.
        var repetir=new AcaoPdf("IA","Modelo","Repetir");
        var ultimo=historicoPdf.Turnos.Last();
        const string pedidoAnterior="Texto registrado na versão anterior do Editor";
        historicoPdf.Turnos.Add(ultimo with { Pergunta=pedidoAnterior });
        var chamadasAntes=chamadas;
        await ComandoPdfAsync(repetir);
        await EsperarResposta();
        if(chamadas!=chamadasAntes+1 || !prompt.Contains("Pedido do analista: "+pedidoAnterior+"\n") ||
            historicoPdf.Turnos.Last().Pergunta!=pedidoAnterior || historicoPdf.Turnos.Last().Comando!=ultimo.Comando ||
            PedidoPdf.Text!=rascunho)
            throw new InvalidOperationException("Repetir perdeu o comando, trocou a pergunta ou alterou o rascunho.");

        // A primeira consulta consome o anexo. Ao repetir, o alcance estrito impede a escolha,
        // e o cancelamento do seletor no modo automático impede tanto a captura quanto o envio.
        var memorial=new AcaoPdf("Comparar","Documentos","Memorial");
        historicoPdf.Turnos.Add(ultimo with { Pergunta=PerguntasPdf.Criar(memorial), Comando=memorial });
        var perguntas=Perguntas.Atual;
        var seletor=new PerguntasDaFaixaDeTeste();
        var capturaAntes=requisicaoPdf;
        chamadasAntes=chamadas;
        try
        {
            Perguntas.Atual=seletor;
            await ComandoPdfAsync(repetir);
            if(!StatusPdf.Text.Contains("Somente seleção") || seletor.Ultimo!=null || requisicaoPdf!=capturaAntes)
                throw new InvalidOperationException("Repetir ignorou a restrição de fontes da seleção.");
            await ComandoPdfAsync(new("IA","Contexto","Automático"));
            await ComandoPdfAsync(repetir);
            if(seletor.Ultimo!=".pdf" || requisicaoPdf!=capturaAntes || chamadas!=chamadasAntes ||
                consultaPdf!=null || documentosPdf.Count!=0 || PedidoPdf.Text!=rascunho)
                throw new InvalidOperationException("Repetir não exigiu o memorial ou prosseguiu após cancelar o anexo.");
        }
        finally
        {
            Perguntas.Atual=perguntas;
            historicoPdf.Turnos.RemoveAt(historicoPdf.Turnos.Count-1);
            await ComandoPdfAsync(new("IA","Contexto","Somente seleção"));
        }
        var total=historicoPdf.Turnos.Count;
        consultarModeloPdf=async (_,_,_,_,ct)=>{await Task.Delay(Timeout.Infinite,ct);throw new InvalidOperationException();};
        await ComandoPdfAsync(new("IA","Modelo","Repetir"));
        if(consultaPdf==null)throw new InvalidOperationException("Repetir não iniciou a captura.");
        var conversaInicial=historicoPdf.Conversa;
        TrocarConversaPdf(conversaInicial+1);
        if(historicoPdf.Conversa!=conversaInicial)
            throw new InvalidOperationException("Foi possível trocar a conversa com uma consulta pendente.");
        await ComandoPdfAsync(new("IA","Modelo","Cancelar"));
        await EsperarResposta();
        if(!StatusPdf.Text.Contains("cancelada") || historicoPdf.Turnos.Count!=total || !EnviarPdf.IsEnabled)
            throw new InvalidOperationException("Falha no cancelamento da pergunta. "+StatusPdf.Text);
        if (!manipuladores.ContainsKey(ComandosApp.PdfAbrir))
            throw new InvalidOperationException("Comando de abertura de PDF indisponível.");

        // O provedor pode devolver uma resposta mesmo depois de receber o cancelamento.
        var anexo=Path.Combine(Path.GetTempPath(),$"pmvni-teste-anexo-{Guid.NewGuid():N}.pdf");
        try
        {
            await File.WriteAllBytesAsync(anexo,memoria.ToArray());
            alcancePdf="Automático";
            documentosPdf["Memorial"]=anexo;
            var atendido=false;
            consultarModeloPdf=(_,modelo,pedido,_,_)=>
            {
                atendido=pedido.Contains(Path.GetFileName(anexo));
                consultaPdf!.Cancel();
                return Task.FromResult(new Cad.RespostaIaCad("Resposta atrasada",modelo.Nome));
            };
            await EnviarPedidoPdfAsync("Confira o memorial.",memorial);
            if(!atendido || !StatusPdf.Text.Contains("cancelada") || historicoPdf.Turnos.Count!=total ||
                documentosPdf.GetValueOrDefault("Memorial")!=anexo || PedidoPdf.Text!=rascunho)
                throw new InvalidOperationException("Consulta cancelada perdeu o anexo ou aceitou resposta tardia. "+StatusPdf.Text);
            consultarModeloPdf=(_,modelo,pedido,_,_)=>Task.FromResult(new Cad.RespostaIaCad("Memorial conferido",modelo.Nome));
            await EnviarPedidoPdfAsync("Confira o memorial.",memorial);
            if(documentosPdf.Count!=0 || historicoPdf.Turnos.Count!=total+1 || historicoPdf.Turnos.Last().AlcanceSemFontes!=null)
                throw new InvalidOperationException("Falha ao consumir o anexo após nova tentativa. "+StatusPdf.Text);
            consultarModeloPdf=(_,modelo,pedido,_,_)=>
            {
                prompt=pedido;
                return Task.FromResult(new Cad.RespostaIaCad("Consulta sem anexo",modelo.Nome));
            };
            await EnviarPedidoPdfAsync("Confira somente a região.");
            if(historicoPdf.Turnos.Count!=total+2 || prompt.Contains("Memorial conferido") || prompt.Contains(Path.GetFileName(anexo)))
                throw new InvalidOperationException("A nova consulta reutilizou o anexo removido. "+StatusPdf.Text);
        }
        finally { File.Delete(anexo); }

        // Uma resposta antiga deve reabrir diagramada, sem reescrever a conversa.
        var exemplo = ultimo with { Pergunta = "Confira a escada.", Resposta = "**Evidência:** planta A.\n\n- 18 degraus" };
        historicoPdf.Turnos.Add(exemplo);
        ExibirConversaPdf();
        var cartao = await AguardarCartaoPdfAsync(CartoesConversaPdf.ItemsSourceView.Count - 1);
        if (cartao is not Border { Child: StackPanel grupos } ||
            grupos.Children.FirstOrDefault() is not Border { Child: StackPanel cabecalho } ||
            cabecalho.Children.FirstOrDefault() is not TextBlock { TextAlignment: TextAlignment.Left, IsTextSelectionEnabled: true } perguntaExibida ||
            perguntaExibida.Text != exemplo.Pergunta ||
            grupos.Children.OfType<StackPanel>().SelectMany(g => g.Children).OfType<RichTextBlock>().FirstOrDefault()
                is not { TextAlignment: TextAlignment.Left, IsTextSelectionEnabled: true } leitura ||
            leitura.Blocks.Count != 2 || leitura.Blocks[0] is not Paragraph primeiro ||
            primeiro.Inlines[0] is not Run { Text: "Evidência:" } rotulo || rotulo.FontWeight.Weight < 600 ||
            !historicoPdf.Turnos.Last().Resposta.StartsWith("**", StringComparison.Ordinal))
            throw new InvalidOperationException("A conversa PDF perdeu alinhamento, seleção, negrito ou o texto original.");
        historicoPdf.Turnos.RemoveAt(historicoPdf.Turnos.Count - 1);
        ExibirConversaPdf();

        // Salvar resposta deve recuperar a consulta mesmo após uma anotação manual.
        var respostaParaSalvar=historicoPdf.Turnos.Last(t=>t.Consulta && t.Conversa==historicoPdf.Conversa);
        var manual=new TurnoPdf("Apontamento","Anotação","Manual",respostaParaSalvar.Regioes,
            DateTimeOffset.Now,historicoPdf.Conversa){Estado="Corrigido"};
        historicoPdf.Turnos.Add(manual);
        filtroDoHistoricoPdf="termo sem ocorrência";
        await ComandoPdfAsync(new("Exibir","Apontamentos","Salvar resposta"));
        if(respostaParaSalvar.Estado!="Revisar" || manual.Estado!="Corrigido" ||
            VistaPdf.SelectedIndex!=1 || filtroDoHistoricoPdf!="")
            throw new InvalidOperationException("Salvar resposta alterou o apontamento manual ou ocultou a resposta salva.");
        respostaParaSalvar.Estado="Confirmar";
        await ComandoPdfAsync(new("Exibir","Apontamentos","Salvar resposta"));
        if(respostaParaSalvar.Estado!="Confirmar")
            throw new InvalidOperationException("Salvar novamente uma resposta apagou o estado da revisão.");
        filtroDoHistoricoPdf=respostaParaSalvar.Pergunta;
        ExibirConversaPdf();
        await ComandoPdfAsync(new("Exibir","Apontamentos","Descartar"));
        if(respostaParaSalvar.Estado!="Descartar" || manual.Estado!="Corrigido")
            throw new InvalidOperationException("Descartar alterou uma marca oculta pelo filtro.");
        historicoPdf.Turnos.Remove(manual);
        respostaParaSalvar.Estado="";
        VistaPdf.SelectedIndex=0;
        PedidoPdf.Text="";
        await ComandoPdfAsync(new("Página Inicial","Favoritos","Compartilhar comandos"));
        if(!StatusPdf.Text.Contains("Digite o pedido") || VistaPdf.SelectedIndex!=0)
            throw new InvalidOperationException("Compartilhar sem pedido deve orientar a escrever antes de copiar.");
        PedidoPdf.Text=rascunho;

        // Uma escolha pendente só pode ser aplicada ao documento e à conversa em que começou.
        var outraConversa=conversaInicial+1;
        TrocarConversaPdf(outraConversa,nova:true);
        if(!PodeAplicarEscolhaPdf(historicoPdf,outraConversa) || PodeAplicarEscolhaPdf(new HistoricoPdf {Conversa=outraConversa},outraConversa))
            throw new InvalidOperationException("O seletor de anexos confundiu documentos distintos.");
        PedidoPdf.Text=rascunho;
        documentosPdf["Cadastro"]="teste.pdf";
        fontesPdf.Add("QGIS");
        compararModeloPdf="teste";
        modoPdf="Comparar IAs";
        alcancePdf="Processo completo";
        VistaPdf.SelectedIndex=2;
        TrocarConversaPdf(conversaInicial);
        if(PodeAplicarEscolhaPdf(historicoPdf,outraConversa) || historicoPdf.Conversa!=conversaInicial ||
            documentosPdf.Count!=0 || fontesPdf.Count!=0 || compararModeloPdf!=null || modoPdf!="Técnico" ||
            alcancePdf!="Automático" || VistaPdf.SelectedIndex!=0 || PedidoPdf.Text!=rascunho)
            throw new InvalidOperationException("Retomar a conversa reutilizou fontes, anexos ou modelo secundário, ou perdeu o rascunho.");
        alcancePdf="Somente seleção";
        TrocarConversaPdf(outraConversa);
        TrocarConversaPdf(conversaInicial);
        if(alcancePdf!="Somente seleção")throw new InvalidOperationException("Retomar a conversa ampliou a seleção estrita.");
        await ConferirVirtualizacaoConversaPdfAsync();

        // A ponte só deve substituir os bytes da referência ao confirmar a abertura.
        async Task TestarReferencia(byte[] dados)
        {
            var hash = Convert.ToHexString(SHA256.HashData(dados));
            candidataPdf = (hash, dados);
            aberturaReferenciaPdf = Guid.NewGuid().ToString("N");
            PostPdf(new { type = "reference", key = chavePdf, request = aberturaReferenciaPdf, url = HostPdf + "ref/" + hash, filename = "Anexo.pdf" });
            for (var i = 0; i < 200 && aberturaReferenciaPdf != null; i++) await Task.Delay(50);
            if (aberturaReferenciaPdf != null || candidataPdf != null)
                throw new InvalidOperationException("A troca de referência não terminou.");
        }
        byte[] anexoValido = [.. memoria.ToArray(), 10];
        await TestarReferencia(anexoValido);
        if (referenciaPdf != anexoValido) throw new InvalidOperationException("Não abriu a referência válida.");
        await TestarReferencia("%PDF-1.7\nINCOMPLETO"u8.ToArray());
        if (referenciaPdf != anexoValido) throw new InvalidOperationException("O PDF inválido descartou a referência anterior.");
    }
}
