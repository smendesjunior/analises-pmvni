using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Pmvni.Correio.Composicao;
using Pmvni.Revisao;

namespace Pmvni.App.Correio.Composicao;

public sealed partial class PainelDeEscrita
{
    (int Numero, int Ano)? chaveAssunto;
    CancellationTokenSource? consultandoProcesso;

    void AssuntoMudou(object sender, TextChangedEventArgs e)
    {
        consultandoProcesso?.Cancel();
        AtualizarDestinoAssunto();
    }

    void DimensionarAssunto(object sender, SizeChangedEventArgs e) => AtualizarDestinoAssunto();

    void AtualizarDestinoAssunto()
    {
        if (encerrado || DestinoAssunto == null) return;
        var chave = !emLinha && dono.AbrirProcesso != null && LinhaAssunto.ActualWidth >= 420
            ? AnexosDoCorreio.DoAssunto(Assunto.Text) : null;
        if (chaveAssunto == chave) return;
        chaveAssunto = chave;
        if (DestinoAssunto.Children.FirstOrDefault() is Button { FocusState: not FocusState.Unfocused })
            Assunto.Focus(FocusState.Keyboard);
        DestinoAssunto.Children.Clear();
        DestinoAssunto.Visibility = Visivel(chave != null);
        if (chave is not { } p) return;
        var abrir = new Button { AllowFocusOnInteraction = false, VerticalAlignment = VerticalAlignment.Center };
        CoresEmail.Processo(abrir, p.Numero, p.Ano, compacto: true);
        // O selo da lista é compacto. No envelope, acompanhe os 32 DIPs de Cc e Cco.
        abrir.Height = MostrarCc.Height;
        if (abrir.Content is Border selo)
        {
            selo.MinHeight = MostrarCc.Height;
            selo.Padding = new Thickness(12, 0, 12, 0);
        }
        AutomationProperties.SetAutomationId(abrir, "Correio.ProcessoAssunto");
        abrir.Click += async (_, _) => await ExecutarAsync(AbrirDestinoAssuntoAsync);
        abrir.Loaded += (_, _) => EstiloEmailMovimento.Revelar(abrir, 6, 0, 170, .6f);
        DestinoAssunto.Children.Add(abrir);
    }

    async Task AbrirDestinoAssuntoAsync()
    {
        if (encerrado || Ocupado || sessao.Bloqueada || consultandoProcesso != null || dono.AbrirProcesso is not { } abrir ||
            chaveAssunto is not { } p || AnexosDoCorreio.DoAssunto(Assunto.Text) != p) return;
        using var consulta = CancellationTokenSource.CreateLinkedTokenSource(vida.Token);
        consultandoProcesso = consulta;
        bool aberto = false;
        try { aberto = await abrir(Assunto.Text, consulta.Token); }
        catch (OperationCanceledException) when (consulta.IsCancellationRequested) { }
        catch (AvisoComposicao) { throw; }
        catch (Exception) { Avisar($"Não foi possível abrir o processo {p.Numero}/{p.Ano}. Confira o número e a pasta de processos em Ajustes."); }
        finally
        {
            consultandoProcesso = null;
            if (!aberto && !encerrado && !consulta.IsCancellationRequested) dono.RetomarJanela(sessao);
        }
    }
}
