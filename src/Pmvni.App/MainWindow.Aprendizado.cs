using System.Globalization;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Pmvni.Agentes;
using Pmvni.Composicao.Web;
using Pmvni.Revisao;

namespace Pmvni.App;

/// <summary>Ciclo de aprendizado do analista (2026-12-21). O Editor registra o que o analista fez com cada item que a IA gerou
/// (<see cref="VereditoDoAnalista"/>): sempre que um despacho é emitido a partir de um relatório e quando um relatório editado é exportado
/// em PDF. Os vereditos ficam em <c>&lt;dados&gt;\aprendizado\vereditos</c> (<see cref="ArmazemDeVereditos"/>), um por relatório; as
/// próximas análises recebem o resumo na cópia do plugin da execução (<see cref="AprendizadoDaExecucao"/>). Ajustes › Inteligência
/// artificial › Aprendizado do analista mostra os números, liga ou desliga o uso, exporta para revisão e apaga.</summary>
public sealed partial class MainWindow
{
    bool atualizandoAprendizado;
    int versaoDoAprendizado;

    void IniciarAprendizado()
    {
        var p = PaginaDeAjustes;
        p.BotaoNovaOrientacao.Click += async (_, _) => await NaFilaAsync(() => TentarAsync(() => ProporOrientacaoAsync(null)));
        p.BotaoConhecimento.Click += async (_, _) => await NaFilaAsync(() => TentarAsync(RevisarOrientacoesAsync));
        p.BotaoIndicadoresRevisoes.Click += async (_, _) => await NaFilaAsync(() => TentarAsync(IndicadoresDasRevisoesAsync));
        p.BotaoImportarRevisoes.Click += async (_, _) =>
        {
            if (leituraDoHistorico is { } leitura) { leitura.Cancel(); return; }
            await NaFilaAsync(() => TentarAsync(ImportarRevisoesAsync));
        };
        p.AlternarUsarLicoes.Toggled += (_, _) =>
        {
            if (atualizandoAprendizado) return;
            try
            {
                ArmazemDeVereditos.DefinirUsarLicoes(PastaDados.Raiz, p.AlternarUsarLicoes.IsOn);
                _ = MostrarAprendizadoAsync();
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                MostrarMensagem(InfoBarSeverity.Error, "A escolha não foi guardada", Erro(e));
                _ = MostrarAprendizadoAsync();
            }
        };
        p.BotaoExportarAprendizado.Click += async (_, _) => await NaFilaAsync(() => TentarAsync(ExportarAprendizadoAsync));
        p.BotaoApagarAprendizado.Click += async (_, _) => await NaFilaAsync(() => TentarAsync(ApagarAprendizadoAsync));
        p.CategoriaMostrada += tag => { if (tag == CategoriasAjustes.Ia && PaginaAjustesVisivel) _ = MostrarAprendizadoAsync(); };
    }

    // ---------- captura ----------

    /// <summary>Depois de um despacho gravado (não o só-PDF): o veredito do relatório de origem, com os itens que viraram exigência. Nunca
    /// atrapalha a emissão: roda fora da thread da interface e uma falha só vai para o registro de erros.</summary>
    void RegistrarVereditoDoDespacho(SessaoNovoDespacho s)
    {
        try
        {
            if (s.Pacote is not { } pacote || s.Rascunho is not { } rascunho) return;   // despacho sem relatório: nada a aprender
            _ = GravarVereditoAsync(pacote.Conteudo, s.CaminhoPacote, VereditoDoAnalista.DoRascunho(rascunho), soComEdicao: false);
        }
        catch (Exception e) { RegistroErros.Gravar("aprendizado", e); }
    }

    /// <summary>Depois de exportar o PDF do relatório: registra só quando o analista mudou alguma coisa (relatório exportado como veio não
    /// ensina nada, e pode ser só uma conferência).</summary>
    void RegistrarVereditoDoRelatorio(SessaoEdicao s)
    {
        try
        {
            if (s.Revisao.Projeto is not { } projeto) return;
            // Cópia do projeto e do histórico: o cálculo roda fora da thread da interface.
            var conteudo = s.Conteudo with { Projeto = projeto.Clonar(), Historico = s.Revisao.HistoricoCompleto.ToList() };
            _ = GravarVereditoAsync(conteudo, s.Caminho, null, soComEdicao: true);
        }
        catch (Exception e) { RegistroErros.Gravar("aprendizado", e); }
    }

    static long ultimoInstanteDoVeredito;

    Task GravarVereditoAsync(ConteudoPacote conteudo, string? caminhoDoRelatorio, ExigenciasDoDespacho? despacho, bool soComEdicao)
    {
        var raiz = PastaDados.Raiz;
        var editor = VersaoDoApp();
        var geracao = ArmazemDeVereditos.Geracao(raiz);
        long anterior, instante;
        do
        {
            anterior = Volatile.Read(ref ultimoInstanteDoVeredito);
            instante = Math.Max(DateTimeOffset.UtcNow.UtcTicks, anterior + 1);
        } while (Interlocked.CompareExchange(ref ultimoInstanteDoVeredito, instante, anterior) != anterior);
        return Task.Run(() =>
        {
            try
            {
                var v = VereditoDoAnalista.Calcular(conteudo, new DateTimeOffset(instante, TimeSpan.Zero),
                    AprendizadoDaExecucao.Contexto(caminhoDoRelatorio, ExecucaoDoRelatorio.Identidade(conteudo)), despacho, editor);
                if (soComEdicao && !v.TemEdicao) return;
                if (!ArmazemDeVereditos.GravarSeAtual(raiz, v, geracao)) return;
                DispatcherQueue.TryEnqueue(() => { if (PaginaAjustesVisivel) _ = MostrarAprendizadoAsync(); });
            }
            catch (Exception e) { RegistroErros.Gravar("aprendizado", e); }
        });
    }

    // ---------- Ajustes › Inteligência artificial › Aprendizado do analista ----------

    async Task MostrarAprendizadoAsync()
    {
        if (ajustesCriados is not { } p || !p.CategoriaPronta(CategoriasAjustes.Ia)) return;
        var versao = ++versaoDoAprendizado;
        var raiz = PastaDados.Raiz;
        var recebido = sessao?.Conteudo.Recebido;
        bool usar;
        ResumoDoAprendizado resumo;
        PainelDoConhecimento painel;
        string? gabarito;
        try
        {
            (usar, resumo, gabarito, painel) = await Task.Run(() =>
            {
                var vereditos = ArmazemDeVereditos.Ler(raiz);
                string? texto = null;
                if (recebido is not null && GabaritoDoAnalista.AnteriorDoProcesso(vereditos, VereditoDoAnalista.ChaveDoProcesso(recebido),
                        VereditoDoAnalista.ChaveDoRelatorio(recebido)) is { } anterior)
                    texto = TextosDoAprendizado.Gabarito(GabaritoDoAnalista.Comparar(anterior, GabaritoDoAnalista.IdsDosDados(recebido)));
                return (ArmazemDeVereditos.UsarLicoes(raiz), LicoesDoAnalista.Resumir(vereditos), texto,
                    PainelDoConhecimento.Ler(raiz, vereditos));
            });
        }
        catch (Exception e)
        {
            RegistroErros.Gravar("aprendizado", e);
            return;
        }
        if (versao != versaoDoAprendizado) return;
        atualizandoAprendizado = true;
        try { p.AlternarUsarLicoes.IsOn = usar; }
        finally { atualizandoAprendizado = false; }
        p.BotaoExportarAprendizado.IsEnabled = painel.PodeExportar;
        p.BotaoApagarAprendizado.IsEnabled = painel.TemDados;
        p.BotaoIndicadoresRevisoes.IsEnabled = painel.Revisoes.Relatorios > 0 ||
            Provedores.DaAnalise.Any(provedor => Directory.Exists(Path.Combine(raiz, OrquestradorAnalise.NomeDoPlugin(provedor))));
        p.BotaoNovaOrientacao.IsEnabled = !painel.FalhaNasOrientacoes;
        p.BotaoConhecimento.IsEnabled = painel.Orientacoes.Count > 0;
        p.TextoConhecimento.Text = painel.Estado + (!usar ? "  Envio desligado." : "");
        p.TextoHistoricoDasRevisoes.Text = painel.Historico;
        Mostrar(p.TextoEstadoDasRevisoes, painel.Revisoes.Relatorios > 0 ? painel.Mudancas : null);
        p.TextoResumoAprendizado.Text = TextosDoAprendizado.Resumo(resumo);
        Mostrar(p.TextoRetiradosAprendizado, TextosDoAprendizado.Retirados(resumo));
        Mostrar(p.TextoAcrescentadosAprendizado, TextosDoAprendizado.Acrescentados(resumo));
        Mostrar(p.TextoGabaritoAprendizado, gabarito);

        static void Mostrar(TextBlock bloco, string? texto)
        {
            bloco.Text = texto ?? "";
            bloco.Visibility = string.IsNullOrEmpty(texto) ? Visibility.Collapsed : Visibility.Visible;
        }
    }

    async Task ExportarAprendizadoAsync()
    {
        var raiz = PastaDados.Raiz;
        var (resumo, painel, versoes) = await Task.Run(() =>
        {
            var atuais = ArmazemDeVereditos.Ler(raiz);
            return (LicoesDoAnalista.Resumir(atuais), PainelDoConhecimento.Ler(raiz, atuais), IndicadoresPorVersao.Ler(raiz, atuais));
        });
        if (!painel.PodeExportar)
        {
            MostrarMensagem(InfoBarSeverity.Informational, "Nada para exportar", "Ainda não há aprendizado registrado neste computador.");
            return;
        }
        if (await Perguntas.Atual.SalvarArquivoAsync("APRENDIZADO DO ANALISTA " + DateTime.Now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), ".md")
            is not { } destino) return;
        try
        {
            var texto = (resumo.Relatorios == 0 ? "# Aprendizado do analista\n" :
                RevisaoDoAprendizado.Markdown(resumo, DateTimeOffset.Now)) + "\n" + painel.Markdown();
            if (versoes.Count > 0) texto += "\n## Consumo e revisões por versão\n\n" + NotaDasVersoes + "\n\n" +
                string.Join("\n\n", versoes.Select(v => v.Texto.ReplaceLineEndings("  \n"))) + "\n";
            await Task.Run(() => File.WriteAllText(destino, texto, new System.Text.UTF8Encoding(false)));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            MostrarMensagem(InfoBarSeverity.Error, "O arquivo de revisão não foi gravado", Erro(e));
            return;
        }
        MostrarMensagem(InfoBarSeverity.Success, "Aprendizado exportado para revisão",
            $"Arquivo de texto em {destino}. Ele não traz número de processo nem nome de requerente; confira as redações antes de compartilhar.");
        AberturaExterna.MostrarNoExplorador(destino);
    }

    async Task ApagarAprendizadoAsync()
    {
        if (!await Perguntas.Atual.ConfirmarAsync("Apagar o aprendizado deste computador?",
                "Isso apaga as revisões registradas, o histórico importado, as propostas e todas as versões das orientações, inclusive as aprovadas. " +
                "Os relatórios e despachos permanecem intactos. Não dá para desfazer.",
                "Apagar", "Cancelar"))
            return;
        var raiz = PastaDados.Raiz;
        try { await Task.Run(() => ArmazemDeVereditos.Apagar(raiz)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            MostrarMensagem(InfoBarSeverity.Error, "O aprendizado não foi apagado por inteiro", Erro(e));
            await MostrarAprendizadoAsync();
            return;
        }
        MostrarMensagem(InfoBarSeverity.Success, "Aprendizado apagado", "O registro recomeça no próximo despacho emitido a partir de um relatório.");
        await MostrarAprendizadoAsync();
    }
}
