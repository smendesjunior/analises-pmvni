using System.Globalization;
using System.Text.Json;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Pmvni.App;

public sealed partial class MainWindow
{
    string? calculoAguardandoSelecaoPdf;

    // A consulta à IA e a calculadora compartilham a captura identificada e o cancelamento.
    async Task<JsonElement> CapturarPdfAsync(string scope, CancellationToken ct, bool local=false)
    {
        var request=requisicaoPdf=Guid.NewGuid().ToString("N");
        var captura=capturaPdf=new(TaskCreationOptions.RunContinuationsAsynchronously);
        try
        {
            PostPdf(new { type="capture",key=chavePdf,request,scope,local });
            return await captura.Task.WaitAsync(TimeSpan.FromMinutes(2),ct);
        }
        catch (TimeoutException)
        {
            PostPdf(new { type="cancel",key=chavePdf,request });
            throw new TimeoutException("A captura demorou demais. Reduza a região e tente de novo.");
        }
        finally { if (capturaPdf==captura) capturaPdf=null; }
    }

    bool PodeConsultarPdf(bool local=false)
    {
        MostrarLateralPdf();
        if(consultaPdf!=null) StatusPdf.Text="Há uma consulta em andamento. Aguarde ou use Cancelar.";
        else if(aberturaReferenciaPdf!=null || abrindoPdf) StatusPdf.Text="Aguarde a abertura do arquivo.";
        else if(!local && !prontoPdf) StatusPdf.Text="Abra um PDF para usar esta opção.";
        else return true;
        return false;
    }

    void IniciarConsultaPdf(CancellationTokenSource consulta)
    {
        if(calculoAguardandoSelecaoPdf!=null)ExibirConversaPdf();
        consultaPdf=consulta;
        VistaPdf.SelectedIndex=0;
        EnviarPdf.IsEnabled=NovaPdf.IsEnabled=false;
        CancelarPdf.Visibility=Visibility.Visible;
        HabilitarFaixaPdf();
    }

    void TerminarConsultaPdf()
    {
        consultaPdf=null;
        if(fechada)return;
        NovaPdf.IsEnabled=true;
        CancelarPdf.Visibility=Visibility.Collapsed;
        AtualizarModeloPdf();
    }

    async Task CalcularNaSelecaoPdfAsync(string nome)
    {
        if(!PodeConsultarPdf(local:true))return;
        var sessao=historicoPdf;
        var selecao=regioesPdf;
        using var consulta=CancellationTokenSource.CreateLinkedTokenSource(vidaCad.Token);
        IniciarConsultaPdf(consulta);
        try
        {
            var ct=consulta.Token;
            StatusPdf.Text="Identificando medidas de "+nome+"…";
            JsonElement[] refs=[];
            if(prontoPdf && (selecao.Length>0 || !EvidenciasPdf.ExigeSelecao(alcancePdf)))
            {
                var m=await CapturarPdfAsync(alcancePdf,ct,local:true);
                refs=m.GetProperty("refs").EnumerateArray().Select(r=>r.Clone()).ToArray();
            }
            var dados=await Task.Run(()=>CalculoDaSelecaoPdf.Ler(nome,refs),ct);
            ct.ThrowIfCancellationRequested();
            if(fechada || sessao!=historicoPdf)return;
            if(!CalculoDaSelecaoPdf.MesmasRegioes(selecao,regioesPdf))
            {
                StatusPdf.Text="A seleção mudou durante a leitura. Execute o cálculo na nova seleção.";
                return;
            }
            if(dados.Valores.All(v=>v.HasValue))
            {
                try
                {
                    GravarCalculoPdf(nome,dados.Valores.Select(v=>v!.Value).ToArray(),refs,dados.Origens);
                    return;
                }
                catch(ArgumentException e){ FormularioCalculoPdf(nome,dados.Valores,refs,e.Message);return; }
            }
            FormularioCalculoPdf(nome,dados.Valores,refs,refs.Length==0?"Selecione um trecho ou informe as medidas.":
                refs.Any(r=>r.TryGetProperty("textCut",out _))?"A borda da seleção corta um texto, que ficou fora da leitura. Amplie a região até incluir a cota inteira ou informe as medidas.":
                "Complete os dados ausentes ou ambíguos. Confira as unidades antes de calcular.",aguardarSelecao:true);
        }
        catch(OperationCanceledException){if(sessao==historicoPdf&&!fechada)StatusPdf.Text="Cálculo cancelado.";}
        catch(Exception e)
        {
            if(sessao==historicoPdf&&!fechada)
                FormularioCalculoPdf(nome,new double?[CalculadoraPdf.Campos(nome).Length],selecao,"Leitura indisponível. "+e.Message);
        }
        finally { TerminarConsultaPdf(); }
    }

    void GravarCalculoPdf(string nome,double[] valores,JsonElement[] refs,string[]? origens=null)
    {
        historicoPdf.Turnos.Add(CriarCalculoPdf(nome,valores,refs,origens,historicoPdf.Conversa));
        StatusPdf.Text="";
        MostrarLateralPdf();
        VistaPdf.SelectedIndex=0;
        ExibirConversaPdf();
        SalvarPdf();
    }

    static TurnoPdf CriarCalculoPdf(string nome,double[] valores,JsonElement[] refs,string[]? origens,int conversa)
    {
        var resposta=CalculadoraPdf.Calcular(nome,valores);
        if(origens!=null)resposta+="\nOrigem · "+string.Join(" · ",origens);
        var origem=origens==null?"valores informados":refs is [var r] && r.GetProperty("kind").GetString()=="Página"?"prancha atual":"seleção";
        return new(nome,resposta,"Calculadora · "+origem,refs,DateTimeOffset.Now,conversa)
            { ValoresCalculo=valores };
    }

    void FormularioCalculoPdf(string nome,double?[] valores,JsonElement[] refs,string aviso,bool aguardarSelecao=false)
    {
        MostrarLateralPdf();
        VistaPdf.SelectedIndex=0;
        ExibirConversaPdf();
        StatusPdf.Text="";
        var painel=new StackPanel { Spacing=8,Padding=new Thickness(12) };
        var titulo=TextoDaPrancha("Calculadora · "+nome);
        titulo.FontWeight=Microsoft.UI.Text.FontWeights.SemiBold;
        painel.Children.Add(titulo);
        var dica=TextoDaPrancha(aviso);
        painel.Children.Add(dica);
        var campos=CalculadoraPdf.Campos(nome);
        var caixas=campos.Select((campo,i)=>new TextBox { Header=campo,
            Text=valores[i]?.ToString("G",CultureInfo.GetCultureInfo("pt-BR"))??"" }).ToList();
        if(aguardarSelecao && prontoPdf)calculoAguardandoSelecaoPdf=nome;
        foreach(var caixa in caixas)
        {
            // Uma edição deliberada fica associada à evidência inicial, mesmo se a prancha se mover.
            caixa.TextChanging+=(_,_)=>calculoAguardandoSelecaoPdf=null;
            painel.Children.Add(caixa);
        }
        var linha=new PainelQuebra { CentrarNaLinha=true };
        BotaoDaPrancha(linha,"Calcular",()=>
        {
            var entradas=new double[campos.Length];
            for(int i=0;i<campos.Length;i++)
                if(!CalculadoraPdf.TentarNumero(caixas[i].Text,out entradas[i]))
                {
                    dica.Text="Confira o valor de "+campos[i]+".";
                    caixas[i].Focus(FocusState.Programmatic);
                    return;
                }
            try { GravarCalculoPdf(nome,entradas,refs); }
            catch(ArgumentException e){ dica.Text=e.Message; }
        });
        if(prontoPdf && aguardarSelecao)
            BotaoDaPrancha(linha,"Ler com IA",()=>IniciarPerguntaPdf(
                $"Leia as cotas da seleção atual para a operação {nome}. Identifique {string.Join(" e ",campos)}. "+
                "Calcule somente com dados legíveis e compatíveis. Mostre fórmula, unidades e localização. Sinalize ambiguidades."));
        BotaoDaPrancha(linha,"Fechar",ExibirConversaPdf);
        painel.Children.Add(linha);
        MensagensPdf.Children.Add(painel);
        DispatcherQueue.TryEnqueue(()=>RolagemPdf.ChangeView(null,RolagemPdf.ScrollableHeight,null,true));
    }
}
