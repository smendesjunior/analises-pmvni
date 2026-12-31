using System.Text.Json.Nodes;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Pmvni.Composicao.Web;
using Pmvni.Revisao;

namespace Pmvni.App;

/// <summary>Gravação sem perder trabalho (Tarefa 10; desenho §5.1 e §8.6): salvamento automático depois de
/// <see cref="Ajustes.IntervaloAutosaveS"/> sem comando, ao trocar de módulo ou de arquivo e ao fechar; batimento da trava a cada
/// <see cref="Trava.Batimento"/> (perdida ⇒ somente leitura); recuperação do diário na abertura; Conflito com "Salvar como cópia" e
/// "Recarregar". Toda gravação passa pela fila de comandos (<see cref="NaFilaAsync(Func{Task})"/>) e pelo <see cref="GravadorPacote"/>.</summary>
public sealed partial class MainWindow
{
    DispatcherQueueTimer autosave = null!, batimento = null!;

    /// <summary>Muda o intervalo do salvamento automático (15, 30, 60 ou 120 s) e o guarda nos ajustes.</summary>
    internal void DefinirIntervaloAutosave(int segundos)
    {
        if (!Ajustes.Intervalos.Contains(segundos)) throw new ArgumentOutOfRangeException(nameof(segundos), segundos, "Intervalo não permitido.");
        ajustes.IntervaloAutosaveS = segundos;
        SalvarAjustes();
    }

    void IniciarGravacao()
    {
        var fila = DispatcherQueue.GetForCurrentThread();
        autosave = fila.CreateTimer();
        autosave.IsRepeating = false;
        autosave.Tick += async (_, _) => await AutosalvarAsync();
        batimento = fila.CreateTimer();
        batimento.IsRepeating = true;
        batimento.Interval = Trava.Batimento;
        batimento.Tick += async (_, _) => await BaterAsync();
        R.TentarEdicao.Click += async (_, _) => await NaFilaAsync(async () =>
        {
            if (sessao is { SomenteLeitura: true } leitura)
                await AbrirPacoteAsync(leitura.Caminho);
        });
        R.BotaoSalvarCopia.Click += async (_, _) => await SalvarCopiaDeConflitoAsync();
        R.BotaoRecarregar.Click += async (_, _) => await RecarregarAsync();
        // T10-C1: órfãos do diário com mais de 30 dias saem na abertura do app (fora da thread da interface; falha só não limpa).
        _ = Task.Run(() =>
        {
            try { DiarioDaSessao.LimparOrfaosAntigos(Pmvni.Composicao.Web.PastaDados.Raiz, DateTime.UtcNow, TimeSpan.FromDays(ajustes.RecuperacaoDias)); }
            catch (Exception e) { System.Diagnostics.Debug.WriteLine("[órfãos] " + e.Message); }
        });
    }

    void PararTemporizadores()
    {
        autosave.Stop();
        batimento.Stop();
    }

    // ---------- sessão aberta ----------

    void LigarSessao(SessaoEdicao s)
    {
        s.Mudou += AtualizarBarra;
        s.Revisao.Registrado += AoRegistrar;
        s.FalhaNoDiario += MostrarFalhaNoDiario;
        s.DiarioVoltou += AoVoltarODiario;
        s.TravaMudou += AoMudarATrava;
        batimento.Start(); // com ou sem trava: o batimento também mantém viva a pasta de trabalho
    }

    void DesligarSessao(SessaoEdicao s)
    {
        s.Mudou -= AtualizarBarra;
        s.Revisao.Registrado -= AoRegistrar;
        s.FalhaNoDiario -= MostrarFalhaNoDiario;
        s.DiarioVoltou -= AoVoltarODiario;
        s.TravaMudou -= AoMudarATrava;
        PararTemporizadores();
    }

    /// <summary>Fecha o relatório sem gravar nada (quem chamou já decidiu): solta a trava; o diário fica se houver alterações não gravadas.</summary>
    async Task DescartarSessaoAsync(SessaoEdicao s)
    {
        var eraAtual = ReferenceEquals(sessao, s);
        if (eraAtual)
        {
            sessao = null;
            if (!novoRelatorioAberto) SelecionarAbaInicialDe(Modulo.Relatorios);
        }
        if (ReferenceEquals(falhaSalvamentoNotificada, s)) falhaSalvamentoNotificada = null;
        try
        {
            DesligarSessao(s);
            if (eraAtual) await ReiniciarRelatorioAsync();
        }
        finally { await s.DisposeAsync(); }
    }

    async Task ReiniciarRelatorioAsync()
    {
        Reiniciar();
        // A composição pode ter ocorrido mesmo que a abertura tenha falhado antes de assumir a sessão.
        var descarteHost = DescartarHostComposicaoAsync();
        try
        {
            // A instalação da ponte pode ter falhado depois de o controlador já ter sido criado.
            if (!fechada && (documento is not null || R.Navegador.CoreWebView2 is not null))
            {
                var anterior = documento;
                documento = null;
                if (anterior is not null) anterior.Recebida -= AoReceberDaWeb;
                try { R.FecharFolhas(); }
                finally { anterior?.Dispose(); }
            }
        }
        catch (Exception e) when (e is not OutOfMemoryException) { RegistroErros.Gravar("relatorio.liberar", e); }
        await descarteHost;
    }

    /// <summary>"Descartar rascunho" (faixa › Arquivo): depois de confirmar, fecha o relatório sem gravar o que mudou desde a última
    /// gravação e sem guardar a recuperação. O salvamento automático espera a resposta, para não gravar o que está sendo descartado.</summary>
    async Task DescartarRascunhoDoRelatorioAsync()
    {
        if (sessao is not { TemAlteracoesNaoGravadas: true } s) return;
        autosave.Stop();
        var descartar = await Perguntas.Atual.ConfirmarAsync("Descartar o rascunho?",
            "O relatório será fechado sem gravar as alterações feitas desde a última gravação. Esta ação não pode ser desfeita.",
            "Descartar", "Continuar editando", destrutiva: true);
        if (!ReferenceEquals(sessao, s)) return;
        if (!descartar) { ReiniciarAutosave(); return; }
        if (!DescartarDiario(s)) return;
        await DescartarSessaoAsync(s);
    }

    bool DescartarDiario(SessaoEdicao s)
    {
        if (s.DescartarAlteracoes(out var erro)) return true;
        MostrarMensagem(InfoBarSeverity.Warning, "Descarte não confirmado",
            $"{erro?.TrimEnd('.')}. O relatório continua aberto. A recuperação ainda pode ser oferecida na próxima abertura.");
        return false;
    }

    /// <summary>Fecha o relatório aberto. Alterações não gravadas: grava sozinho; só pergunta se a gravação falhar (ou não puder ser
    /// feita: conflito, somente leitura): "Salvar como…", "Fechar sem salvar (a recuperação fica guardada)" ou "Cancelar". Devolve false
    /// se o relatório continua aberto.</summary>
    internal async Task<bool> FecharSessaoAsync()
    {
        if (sessao is not { } s) return true;
        bool descartarDiarioAoFechar = false;
        if (HaEdicoesDeFiguraPendentes(s)) return false;
        // O texto digitado no A4 entra antes de gravar e fechar; se a conferência o recusa, ele não se perde em silêncio.
        var recusada = await ConcluirEdicaoAntesAsync(s);
        if (VoltouNasPendencias || !ReferenceEquals(sessao, s)) return false;
        // Guarde só as pendências que já existiam antes de pedir a confirmação.
        var descartadas = pendentes.Todas();
        var ilegiveis = pendentes.Ilegiveis();
        if (recusada is not null)
        {
            if (!await Perguntas.Atual.FecharSemOTextoAsync(recusada.Motivo))
            {
                await DevolverEdicaoAsync(recusada);
                return false;
            }
        }
        else if (pendentes.Quantidade > 0)
        {
            if (!s.SomenteLeitura)
            {
                MostrarMensagem(InfoBarSeverity.Warning, "Edições pendentes", "Confira as alterações na janela do grupo antes de fechar.");
                return false;
            }
            if (!await Perguntas.Atual.ConfirmarAsync("Fechar sem validar as edições?",
                    "O relatório está somente para leitura. As edições ainda não validadas na janela do grupo serão descartadas.",
                    "Fechar sem validar", "Voltar")) return false;
        }
        if (s.TemAlteracoesNaoGravadas)
        {
            string motivo;
            if (s.Estado == EstadoGravacao.Conflito) motivo = "o arquivo mudou ou saiu da pasta após a abertura";
            else if (s.SomenteLeitura) motivo = s.MotivoSomenteLeitura ?? "o relatório está aberto somente para leitura";
            else
            {
                motivo = "";
                try { await s.GravarAsync(); }
                catch (ConflitoNoDiscoException e) { motivo = e.Message; MostrarConflito(); }
                catch (Exception e) { motivo = Erro(e); }
            }
            if (s.TemAlteracoesNaoGravadas)
            {
                // Em conflito o diário não será oferecido de novo (o arquivo é outra versão): a pergunta diz isso e oferece a cópia.
                var conflito = s.Estado == EstadoGravacao.Conflito;
                var diarioAtivo = s.DiarioAtivo;
                switch (await Perguntas.Atual.FecharSemGravarAsync(motivo.Length > 0 ? motivo : "erro desconhecido", conflito, diarioAtivo))
                {
                    case RespostaFechar.Cancelar:
                        return false;
                    case RespostaFechar.SalvarComo:
                        await SalvarComoAsync();
                        if (!ReferenceEquals(sessao, s) || s.TemAlteracoesNaoGravadas) return false;
                        break;
                    case RespostaFechar.SalvarCopia:
                        if (!await SalvarCopiaDeConflitoAsync() || !ReferenceEquals(sessao, s) || s.TemAlteracoesNaoGravadas) return false;
                        break;
                    case RespostaFechar.FecharSemSalvar:
                        if (diarioAtivo && !s.DiarioAtivo) return false;
                        descartarDiarioAoFechar = !diarioAtivo;
                        break;
                }
            }
        }
        if (!await ConfirmarDescarteDosGruposGuardadosAsync()) return false;
        // Os editores continuam recebendo entradas durante a gravação e os diálogos.
        if (!ReferenceEquals(sessao, s) || HaEdicoesDeFiguraPendentes(s)) return false;
        if (pendentes.Ilegiveis().Except(ilegiveis).Any() || pendentes.Todas().Except(descartadas).Any())
        {
            MostrarMensagem(InfoBarSeverity.Warning, "Edições pendentes", "O relatório continua aberto. Confira as alterações na janela do grupo antes de fechar.");
            return false;
        }
        if (descartarDiarioAoFechar && !DescartarDiario(s)) return false;
        await DescartarSessaoAsync(s);
        return true;
    }

    // Desfazer pode tirar um grupo da tela sem passar pela pergunta de validação.
    // As edições guardadas dele não fazem parte do arquivo nem do diário de recuperação.
    async Task<bool> ConfirmarDescarteDosGruposGuardadosAsync()
    {
        var grupos = pendentes.GruposGuardados;
        if (grupos.Count == 0) return true;
        var nomes = string.Join(", ", grupos.Select(NomeDoGrupo));
        return await Perguntas.Atual.ConfirmarAsync("Descartar edições de outros grupos?",
            $"Há edições não validadas em {nomes}. Elas serão perdidas ao sair deste relatório. Para revê-las, volte e selecione o grupo.",
            "Descartar edições", "Voltar") && grupos.SequenceEqual(pendentes.GruposGuardados);
    }

    // ---------- salvamento automático ----------

    void AoRegistrar(RegistroHistorico _) => ReiniciarAutosave();

    // O Enter confirma uma caixa ou, nos quadros da capa, um lote de caixas do mesmo quadro.
    List<TextBox> CaixasDoRegistro(RegistroHistorico registro)
    {
        if (registro.Item != grupoNaJanela) return [];
        if (registro.Tipo == nameof(DefinirCampo) && registro.Campo is { } campo && CaixaDaJanela(campo) is { } caixa)
            return [caixa];
        if (registro.Tipo != nameof(Lote) || registro.Item != Capa ||
            registro.Depois is not JsonObject depois || depois["passos"] is not JsonArray passos) return [];
        var caixas = new List<TextBox>();
        foreach (var passo in passos)
        {
            if (passo is not JsonObject p || p["tipo"]?.ToString() != nameof(DefinirCampo) ||
                p["item"]?.ToString() != Capa || p["campo"]?.ToString() is not { } chave ||
                !caixasDosQuadros.TryGetValue(chave, out var entrada)) return [];
            caixas.Add(entrada);
        }
        return caixas;
    }

    // O WinUI pode notificar uma falha nativa depois do Enter. O evento continua registrado.
    // Só é recuperável quando a caixa em foco, a revisão e os dados da prévia estão de acordo.
    bool RecuperarCampoValidado(SessaoEdicao aberta, int codigo)
    {
        if (aberta.SomenteLeitura || ReferenceEquals(falhaSalvamentoNotificada, aberta) ||
            aberta.Revisao.HistoricoCompleto.LastOrDefault() is not { } registro) return false;
        var caixas = CaixasDoRegistro(registro);
        if (caixas.Count == 0) return false;

        if (aberta.Estado == EstadoGravacao.NaoSalvo && aberta.TemAlteracoesNaoGravadas)
        {
            // Fora do evento e da vez atual da fila. A gravação normal preserva avisos de falha ou conflito
            // e nunca confirma o que o usuário começou a digitar em seguida.
            using (ExecutionContext.SuppressFlow())
                if (!DispatcherQueue.TryEnqueue(() => _ = NaFilaAsync(async () =>
                {
                    if (fechada || !ReferenceEquals(sessao, aberta) || aberta.SomenteLeitura || aberta.Desatualizada ||
                        aberta.Estado != EstadoGravacao.NaoSalvo || !aberta.TemAlteracoesNaoGravadas || ReferenceEquals(falhaSalvamentoNotificada, aberta) ||
                        !ReferenceEquals(aberta.Revisao.HistoricoCompleto.LastOrDefault(), registro)) return;
                    await GravarNaVezAsync(concluirEdicao: false);
                }))) return false;
        }
        else if (aberta.Estado != EstadoGravacao.Salvando && (aberta.Estado != EstadoGravacao.Salvo || aberta.TemAlteracoesNaoGravadas))
            return false;

        // A captura das cores do acrílico pode terminar após a validação. Ela só atualiza a imagem
        // de fundo e trata os próprios erros. Confira o campo e os dados da prévia mesmo durante a captura.
        if (unchecked((uint)codigo) is not (0x80040154 or 0x8000FFFF) || ocupado ||
            ultimosErros.Count != 0 || aberta.Atual is not { } previa) return false;
        try
        {
            return caixas.Any(TemFoco) && Raiz.XamlRoot is { } raiz && VisualTreeHelper.GetOpenPopupsForXamlRoot(raiz).Count == 0 &&
                caixas.All(c => c.Tag is string gravado && TextoEditado.Normalizar(c.Text) == TextoEditado.Normalizar(gravado)) &&
                previa.Preparado.Dados.AsSpan().SequenceEqual(Recompositor.DadosDaTela(aberta.Revisao.Projeto).Json);
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            RegistroErros.Gravar("Conferir campo após evento nativo", e);
            return false;
        }
    }

    /// <summary>Conta de novo o intervalo sem comando (cada comando recomeça a contagem).</summary>
    void ReiniciarAutosave()
    {
        autosave.Stop();
        if (sessao is not { SomenteLeitura: false }) return;
        autosave.Interval = TimeSpan.FromSeconds(ajustes.IntervaloAutosaveS);
        autosave.Start();
    }

    async Task AutosalvarAsync()
    {
        if (sessao is not { Estado: EstadoGravacao.NaoSalvo, SomenteLeitura: false }) return;
        // Sozinho: um campo que o usuário está digitando no A4 continua aberto (só o Salvar e os outros comandos o concluem).
        var ok = await GravarAgoraAsync(concluirEdicao: false);
        // Falhou (arquivo preso pelo OneDrive, disco cheio…): tenta de novo no próximo intervalo; em conflito, espera o usuário decidir.
        if (!ok && sessao is { Estado: EstadoGravacao.NaoSalvo }) ReiniciarAutosave();
    }

    /// <summary>Grava agora, na fila de comandos. Devolve true se o arquivo ficou com tudo; falha ⇒ InfoBar de erro (o arquivo antigo fica
    /// intacto e o diário com as alterações); conflito ⇒ InfoBar "Conflito" com Salvar como cópia e Recarregar.
    /// <paramref name="concluirEdicao"/>: um campo em edição no A4 entra antes (como o Enter); o salvamento automático não o fecha.</summary>
    internal Task<bool> GravarAgoraAsync(bool concluirEdicao = true) => NaFilaAsync(() => GravarNaVezAsync(concluirEdicao));

    SessaoEdicao? falhaSalvamentoNotificada;

    // Uma edição recusada permanece na caixa. Salvar ou exportar o valor antigo daria a impressão de que foi aceita.
    async Task<bool> ConcluirParaGravarAsync(SessaoEdicao s, bool salvarComo = false)
    {
        if (HaEdicoesDeFiguraPendentes(s)) return false;
        if (await ConcluirEdicaoAntesAsync(s) is not null || VoltouNasPendencias || !ReferenceEquals(sessao, s))
            return false;
        if (pendentes.Quantidade != 0 && !(salvarComo && s.SomenteLeitura))
        {
            MostrarMensagem(InfoBarSeverity.Warning, "Edições pendentes", "Confira as alterações na janela do grupo antes de continuar.");
            return false;
        }
        if (pendentes.AvisoDeGravacao(NomeDoGrupo) is { } aviso)
        {
            if (!await Perguntas.Atual.ConfirmarAsync("Continuar com as edições validadas?", aviso,
                "Continuar", "Voltar", destrutiva: false)) return false;
            if (!ReferenceEquals(sessao, s) || pendentes.Quantidade != 0 || pendentes.AvisoDeGravacao(NomeDoGrupo) != aviso) return false;
        }
        return !HaEdicoesDeFiguraPendentes(s);
    }

    async Task<bool> GravarNaVezAsync(bool concluirEdicao = true)
    {
        if (sessao is not { } s) return false;
        if (concluirEdicao && !await ConcluirParaGravarAsync(s)) return false;
        if (s.SomenteLeitura)
        {
            MostrarMensagem(InfoBarSeverity.Warning, "Não foi possível salvar", (s.MotivoSomenteLeitura ?? "O relatório está aberto somente para leitura.") + " Use Salvar como.");
            return false;
        }
        try
        {
            await s.GravarAsync();
            if (ReferenceEquals(sessao, s)) R.AvisoConflito.IsOpen = false;
            if (s.Estado == EstadoGravacao.Salvo) falhaSalvamentoNotificada = null;
            return s.Estado == EstadoGravacao.Salvo;
        }
        catch (ConflitoNoDiscoException)
        {
            MostrarConflito();
            falhaSalvamentoNotificada = s;
            return false;
        }
        catch (Exception e)
        {
            MostrarMensagem(InfoBarSeverity.Error, "Não foi possível salvar", Erro(e) + ". O arquivo no disco não foi alterado"
                + (s.DiarioAtivo ? "; as alterações continuam guardadas no diário de recuperação e o salvamento será tentado de novo." : "."));
            falhaSalvamentoNotificada = s;
            return false;
        }
    }

    // ---------- trava ----------

    async Task BaterAsync()
    {
        if (sessao is not { } s) { batimento.Stop(); return; }
        await s.BaterAsync(); // toca a pasta de trabalho; trava perdida ⇒ TravaMudou
    }

    void AoMudarATrava()
    {
        if (sessao is not { } s || fechada) return;
        if (s.SomenteLeitura)
        {
            autosave.Stop();
            MostrarSomenteLeitura(s);
        }
        else R.AvisoSomenteLeitura.IsOpen = false;
        AtualizarPropriedades();
        AtualizarComandos();
        // A página deixa de aceitar edição no A4 (ou volta a aceitar). Seguro sem await: EnviarEstadoAsync registra e engole o próprio erro.
        _ = NaFilaAsync(() => sessao?.EnviarEstadoAsync() ?? Task.CompletedTask);
    }

    void MostrarSomenteLeitura(SessaoEdicao s)
    {
        if (fechada) return;
        R.AvisoSomenteLeitura.Message = s.MotivoSomenteLeitura ?? "O relatório não pode ser alterado.";
        R.AvisoSomenteLeitura.IsOpen = true;
    }

    // ---------- diário ----------

    void MostrarFalhaNoDiario(string motivo)
    {
        if (fechada) return;
        R.AvisoDiario.Message = motivo.TrimEnd('.') + ". O app tenta gravar o relatório agora e recomeçar o diário no próximo comando; até lá, uma queda do app pode perder as alterações não gravadas.";
        R.AvisoDiario.AbrirAviso();
        // T10-C2: o que só está na memória vai já para o arquivo. Só com alterações pendentes (uma falha logo depois de gravar não grava de
        // novo, então não há laço). Fora da vez atual da fila: a falha chega no meio de um comando (Registrado) ou de uma gravação, e a
        // gravação tem de esperar a vez deles; o fluxo do contexto (a vez da fila, AsyncLocal) não segue para o callback.
        if (sessao is { Estado: EstadoGravacao.NaoSalvo, SomenteLeitura: false, TemAlteracoesNaoGravadas: true })
        {
            using (ExecutionContext.SuppressFlow())
                // Seguro sem await: GravarNaVezAsync trata toda exceção (InfoBar) e devolve false.
                DispatcherQueue.TryEnqueue(() => _ = GravarAgoraAsync(concluirEdicao: false));
        }
    }

    void AoVoltarODiario() { if (!fechada) R.AvisoDiario.IsOpen = false; }

    /// <summary>Diário deixado para o arquivo (queda do app): da mesma versão ⇒ pergunta (Recuperar reaplica, "Não salvo"; Descartar guarda o
    /// diário como órfão); de outra versão ou divergente ⇒ guarda como órfão sem aplicar. Devolve o aviso a mostrar depois da abertura.</summary>
    async Task<string?> RecuperarSeHouverAsync(SessaoEdicao s)
    {
        var rec = s.LerRecuperacao(out var aviso);
        var d = RecuperacaoAbertura.Decidir(rec, s.Revisao.HistoricoCompleto, aviso);
        string Guardado(string? orfao) => orfao is null ? " Não foi possível confirmar o arquivamento do diário original."
            : $" O diário original ficou em {Path.GetFileName(orfao)} (pasta recuperacao dos dados do app).";
        switch (d.Acao)
        {
            case AcaoRecuperacao.Arquivar:
                var orfao = s.ArquivarDiario();
                return d.Motivo is null ? null : d.Motivo + Guardado(orfao); // sem motivo: tudo já estava no arquivo, nada a avisar
            case AcaoRecuperacao.Perguntar:
                if (d.Motivo != null) await Perguntas.Atual.InformarAsync("Recuperação parcial", d.Motivo);
                if (await Perguntas.Atual.RecuperarAsync(rec!.UltimoUtc, d.Comandos) == RespostaRecuperacao.Recuperar)
                {
                    try
                    {
                        s.Recuperar(rec);
                        var mensagem = d.Comandos == 1 ? "1 alteração recuperada (ainda não gravada no arquivo)." : $"{d.Comandos} alterações recuperadas (ainda não gravadas no arquivo).";
                        return d.Motivo == null ? mensagem : mensagem + " " + d.Motivo + Guardado(s.ArquivarDiario());
                    }
                    catch (InvalidOperationException e) { return $"Não foi possível recuperar as alterações ({e.Message.TrimEnd('.')})." + Guardado(s.ArquivarDiario()); }
                }
                return "As alterações não gravadas foram descartadas." + Guardado(s.ArquivarDiario());
            default:
                return null;
        }
    }

    // ---------- conflito ----------

    void MostrarConflito()
    {
        if (fechada) return;
        R.AvisoConflito.Message = "O relatório foi alterado, movido ou removido após a abertura. Nada foi sobrescrito. "
            + "Salve as suas alterações numa cópia." + (sessao?.DiarioAtivo == true
                ? " Se o original ainda estiver na pasta, você também pode recarregá-lo."
                : " O diário de recuperação está indisponível.");
        R.AvisoConflito.AbrirAviso();
    }

    // Um segundo clique que aguardou a fila não deve atingir a cópia nem outro relatório.
    Task<bool> ResolverConflitoAsync(Func<SessaoEdicao, Task<bool>> acao)
    {
        var origem = sessao;
        return NaFilaAsync(() => origem is { Estado: EstadoGravacao.Conflito } && ReferenceEquals(sessao, origem)
            ? acao(origem) : Task.FromResult(false));
    }

    /// <summary>"Salvar como cópia": grava as alterações em "&lt;nome&gt; (cópia AAAA-MM-DD HH-MM).rpmvni" ao lado (sem seletor, sem
    /// sobrescrever) e passa a editar a cópia; o original fica como o outro programa o deixou.</summary>
    internal Task<bool> SalvarCopiaDeConflitoAsync() => ResolverConflitoAsync(async s =>
    {
        if (!await ConcluirParaGravarAsync(s)) return false;
        var destino = NomesArquivo.CopiaDeConflito(s.Caminho, DateTime.Now);
        try
        {
            await s.GravarComoAsync(destino);
            if (!ReferenceEquals(sessao, s)) return false;
            RegistrarRecente(s.Caminho);
            R.AvisoConflito.IsOpen = false;
            falhaSalvamentoNotificada = null;
            AtualizarBarra();
            MostrarMensagem(InfoBarSeverity.Success, "Cópia salva",
                $"As suas alterações foram gravadas em {Path.GetFileName(s.Caminho)}, ao lado do original (que não foi alterado). O relatório aberto agora é a cópia.");
            return true;
        }
        catch (Exception e) { MostrarMensagem(InfoBarSeverity.Error, "Não foi possível salvar a cópia", Erro(e)); return false; }
    });

    /// <summary>"Recarregar" (confirma): descarta a sessão e abre o arquivo como está no disco; o diário com as alterações desta sessão é
    /// guardado como órfão, nunca apagado.</summary>
    internal Task<bool> RecarregarAsync() => ResolverConflitoAsync(async s =>
    {
        if (!await ConcluirParaGravarAsync(s)) return false;
        if (s.TemAlteracoesNaoGravadas && !s.DiarioAtivo)
        {
            MostrarMensagem(InfoBarSeverity.Warning, "Recarregar não foi feito",
                "As alterações desta sessão não estão no diário de recuperação e se perderiam. Use Salvar como cópia antes de recarregar.");
            return false;
        }
        if (!await Perguntas.Atual.ConfirmarAsync("Recarregar do disco?",
                "O relatório volta a ser o que está gravado no arquivo agora. As alterações desta sessão que não chegaram ao arquivo saem da tela, "
                + "mas ficam guardadas na pasta de recuperação.", "Recarregar", "Cancelar"))
            return false;
        // A sincronização pode ter removido o pacote ou deixado um ZIP incompleto.
        // Só libere a trava e o diário depois de obter uma versão que realmente abra.
        var caminho = s.Caminho;
        PacoteAberto lido;
        try
        {
            var mapa = Pmvni.Agentes.OrquestradorAnalise.MapaNativoAoAbrir(await ajustes.ResolverPastaQgisAsync());
            lido = await Task.Run(() => Pacote.Ler(caminho, gerarMapa: mapa));
        }
        catch (Exception e)
        {
            MostrarMensagem(InfoBarSeverity.Warning, "O relatório continua aberto",
                "Não foi possível ler o arquivo do disco. Confira a sincronização ou use Salvar como cópia. " + Erro(e));
            return false;
        }
        if (!ReferenceEquals(sessao, s) || s.Estado != EstadoGravacao.Conflito || pendentes.Quantidade != 0 || HaEdicoesDeFiguraPendentes(s))
            return false;
        if (!await ConfirmarDescarteDosGruposGuardadosAsync()) return false;
        if (!ReferenceEquals(sessao, s) || s.Estado != EstadoGravacao.Conflito || pendentes.Quantidade != 0 || HaEdicoesDeFiguraPendentes(s))
            return false;
        var orfao = s.ArquivarDiario();
        if (orfao is null && s.TemAlteracoesNaoGravadas)
        {
            s.IniciarDiario();
            MostrarMensagem(InfoBarSeverity.Warning, "Recarregamento cancelado",
                "Não foi possível arquivar as alterações na recuperação. Salve uma cópia do relatório antes de recarregar.");
            return false;
        }
        await DescartarSessaoAsync(s);
        if (!await AbrirPacoteAsync(caminho, lido)) return false;
        MostrarMensagem(InfoBarSeverity.Informational, "Recarregado do disco", orfao is null
            ? "O relatório é o que está gravado no arquivo."
            : $"O relatório é o que está gravado no arquivo. As alterações desta sessão ficaram guardadas em {Path.GetFileName(orfao)} (pasta recuperacao dos dados do app).");
        return true;
    });
}
