using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Pmvni.Correio;
using Windows.System;

namespace Pmvni.App;

public sealed partial class PaginaCorreio
{
    void IrEntrada(object sender, RoutedEventArgs e) => Fazer(EntradaAsync);
    void EscolherAnalistaDoPrazo(object sender, RoutedEventArgs e) => Fazer(async () =>
    {
        await ConfigurarAnalistaAsync();
        if (pesquisa?.Estado is "prazo" or "aguardando") Reagrupar();
    });

    Task EntradaAsync()
    {
        AtualizarConta();
        if (Opcoes.Contas.Length == 0 && !somenteAjustes) return MostrarInicioEmailAsync();
        return ContaAtual == null || !central.Ativa(ContaId) ? AreaAsync(5)
            : AbrirPastaAsync(ContaId, "INBOX", Opcoes.Unificada, reiniciar: true);
    }

    internal Task AbrirPastaAsync(string conta, string pasta, bool unificada = false, bool reiniciar = false,
        Chave? selecionada = null, EstadoListaEmail? retomada = null) =>
        NavegarAsync(async ct =>
        {
            if (reiniciar || conta != ContaId || pasta != navegacao.Pasta || unificada != navegacao.ListaUnificada)
            {
                navegacao.Filtro = new();
                navegacao.Selecionada = null;
                // Uma nova Entrada começa em Todas. A retomada explícita de uma aba
                // restaura a categoria dela em AplicarEstadoLista.
                if (pasta == "INBOX") Prioridades.SelectedItem = Prioridades.Items[0];
            }
            navegacao.ContaId = conta;
            navegacao.Pasta = pasta;
            navegacao.ListaUnificada = unificada;
            aba = null;
            pesquisa = null;
            MontarAbas();
            LimparLista();
            if (retomada != null) AplicarEstadoLista(retomada);
            // Encerrar a seleção múltipla limpa a chave anterior. Só depois
            // selecione o destino e garanta que a categoria não o esconda.
            if (selecionada != null)
            {
                navegacao.Selecionada = selecionada;
                if (UsarPrioridade) Prioridades.SelectedItem = Prioridades.Items[0];
            }
            CampoPesquisa.Text = "";
            Titulo = PastaAtual.Text = unificada ? "Entrada unificada" : NomePasta(PastasDe(conta).FirstOrDefault(p => p.Nome == pasta), pasta);
            ResumoTopo = unificada ? "Todas as contas ativas" : ContaAtual?.Endereco ?? "";
            faixa();
            // INBOX tem nome estável no IMAP. Reserve a fila para a página visível
            // antes de atualizar as árvores, inclusive a das outras contas.
            bool entrada = pasta == "INBOX";
            foreach (var id in (unificada ? Opcoes.Contas.Where(c => central.Ativa(c.Id)).Select(c => c.Id) : [conta]))
                if (central.Ativa(id)) cursores[(id, pasta)] = default;
            if (entrada && cursores.Count > 0)
            {
                await Task.WhenAll(ProximaAsync(ct), CarregarPastasAsync(ct, false, aguardarRede: false));
            }
            else await CarregarPastasAsync(ct, false, somente: conta);
            ct.ThrowIfCancellationRequested();
            if (!unificada)
            {
                Titulo = PastaAtual.Text = NomePasta(PastasDe(conta).FirstOrDefault(p => p.Nome == pasta), pasta);
                if (!central.Ativa(conta))
                {
                    ListaVazia.Text = "Esta conta está pausada. Abra Contas para autenticar.";
                    Informar("Os nomes das pastas foram preservados. Reconecte a conta para ler as mensagens.");
                    return;
                }
            }
            if (!entrada)
            {
                if (!unificada)
                {
                    origensDeEnvios = PaginaDaLista.OrigensDeEnvios(PastasDe(conta), pasta);
                    foreach (var origem in origensDeEnvios) cursores[(conta, origem)] = default;
                }
                await ProximaAsync(ct);
            }
            ct.ThrowIfCancellationRequested();
            if (selecionada is { } chave && resumos.All(r => r.Chave != chave))
            {
                var localizada = await Sessao(chave).ResumoAsync(chave, ct);
                ct.ThrowIfCancellationRequested();
                // O complemento de não lidas pode ter chegado durante a consulta.
                PaginaDaLista.IncluirAusentes(resumos, [localizada]);
                Reagrupar();
            }
            if (retomada != null) await ConcluirRetomadaAsync(null, retomada, ct);
            else RestaurarLista(selecionada);
        });

    void LimparLista()
    {
        if (ordemMensagens == OrdemMensagens.Espera) ordemMensagens = OrdemMensagens.Data;
        if (Lista.SelectionMode == ListViewSelectionMode.Multiple) ModoMultiplo(false);
        atualizandoLista = true;
        Lista.SelectedItem = null;
        linhas.Clear();
        gruposMensagens.Clear();
        TotalPesquisa.Text = "0";
        SituacaoEspera.Text = "";
        situacao = "";
        AtualizarMarcacao();
        Mais.Content = "Carregar mais";
        atualizandoLista = false;
        resumos.Clear();
        enviosConferidos.Clear();
        cursores.Clear();
        origensDeEnvios = [];
        proximasPesquisas = [];
        retomarPesquisa = false;
        situacaoEtiqueta = null;
        chegadasNaConsulta = null;
        herancaLimitada = false;
        validades.Clear();
        Mais.Visibility = Visibility.Collapsed;
        ListaVazia.Text = "";
        EntradaDoPrazo.Visibility = Visibility.Collapsed;
        AnalistaDoPrazo.Visibility = Visibility.Collapsed;
        AtualizarFiltrosVisiveis(Opcoes);
    }

    void RestaurarLista(Chave? selecionada = null, bool focar = false)
    {
        string endereco = EnderecoLista;
        var atual = transicao;
        var origem = aba;
        DispatcherQueue.TryEnqueue(() =>
        {
            if (!Ativa || PainelLista.Visibility != Visibility.Visible || EnderecoLista != endereco || linhas.Count == 0 ||
                atual != transicao || !ReferenceEquals(aba, origem) || Lista.XamlRoot == null) return;
            Lista.UpdateLayout();
            if (focar && Lista.IsLoaded && Ativa && atual == transicao) Lista.Focus(FocusState.Programmatic);
            if (selecionada is { } c && LinhaSelecionada(c) is { } linha)
                Lista.ScrollIntoView(linha);
            else if (navegacao.Posicoes.TryGetValue(endereco, out var posicao))
                Rolagem(Lista)?.ChangeView(null, posicao, null, true);
        });
    }

    LinhaMensagemEmail? LinhaSelecionada(Chave chave) =>
        linhas.FirstOrDefault(l => l.Mensagem.Chave == chave) ??
        linhas.FirstOrDefault(l => l.PorMensagem ? l.Alvo.Ocorrencias.Any(m => m.Chave == chave) : l.Conversa.Contem(chave));

    void ProximaPagina(object sender, RoutedEventArgs e) => CarregarMais();

    void CarregarMais()
    {
        if (carregando || Mais.Visibility != Visibility.Visible) return;
        if (pesquisa == null) Fazer(() => NavegarAsync(ProximaAsync, manterLeitura: true));
        else if (proximasPesquisas.Count > 0 && (aba?.Tipo == TipoAbaEmail.Pesquisa ? aba : aba?.Origem) is { } origem)
            Fazer(() => NavegarAsync(ct => PesquisarPaginaAsync(origem, pesquisa, proximasPesquisas, ct), manterLeitura: true));
    }

    async Task ProximaAsync(CancellationToken ct)
    {
        var conhecidas = resumos.Select(m => m.Chave).ToHashSet();
        var trabalhos = cursores.ToArray().Select(async par =>
        {
            try { return (par.Key, Pagina: await PaginaDaLista.CarregarAsync(central.Sessao(par.Key.Conta), par.Key.Pasta, par.Value, ct, conhecidas)); }
            catch (Exception) when (!ct.IsCancellationRequested && !Autoteste.Ativo) { return (par.Key, Pagina: (PaginaDaLista?)null); }
        }).ToArray();
        List<string> problemas = [];
        bool pendente = true;
        // A primeira conta disponível já permite abrir a mensagem enquanto a
        // caixa unificada aguarda as demais. Não reconstruir para cada conta.
        await foreach (var tarefa in Task.WhenEach(trabalhos))
        {
            var ((conta, pasta), pagina) = await tarefa;
            ct.ThrowIfCancellationRequested();
            if (pagina == null)
            {
                problemas.Add((Opcoes.Contas.FirstOrDefault(c => c.Id == conta)?.Endereco ?? "Conta") + " · " + pasta);
                continue;
            }
            if (validades.TryGetValue((conta, pasta), out uint v) && v != pagina.UidValidity)
            {
                Invalidar(conta, pasta);
                problemas.Add("A pasta mudou no servidor");
                continue;
            }
            validades[(conta, pasta)] = pagina.UidValidity;
            IncorporarLote(pagina.Itens);
            if (pagina.Proxima is { } proxima)
            {
                cursores[(conta, pasta)] = proxima;
                if (proxima.AntesNaoLidas > 1)
                    _ = CompletarNaoLidasAsync(conta, pasta, proxima, pagina.UidValidity, ct);
            }
            else cursores.Remove((conta, pasta));
            if (pendente && pagina.Itens.Count > 0 && trabalhos.Any(t => !t.IsCompleted))
            {
                pendente = false;
                Reagrupar();
            }
        }
        ct.ThrowIfCancellationRequested();
        Mais.Visibility = Ver(cursores.Count != 0);
        Reagrupar();
        if (problemas.Count > 0)
        {
            Informar("Sincronização parcial. Use Atualizar para tentar novamente. " + string.Join(" · ", problemas),
                InfoBarSeverity.Warning);
            if (linhas.Count == 0) ListaVazia.Text = "Não foi possível abrir a pasta. Confira a conexão ou autentique a conta em Ajustes.";
        }
    }

    async Task CompletarNaoLidasAsync(string conta, string pasta, CursorDaLista cursor, uint validade, CancellationToken ct)
    {
        bool Vigente() => Ativa && !ct.IsCancellationRequested && pesquisa == null &&
            cursores.TryGetValue((conta, pasta), out var atual) && atual == cursor && validades.GetValueOrDefault((conta, pasta)) == validade;
        try
        {
            // A primeira página já pode ser lida. A pesquisa não prende a abertura nem
            // descarta a página se o servidor estiver lento ou recusar a consulta.
            await Task.Yield();
            if (!Vigente()) return;
            var sessao = central.Sessao(conta);
            using var prazo = CancellationTokenSource.CreateLinkedTokenSource(ct);
            prazo.CancelAfter(TimeSpan.FromSeconds(12));
            var (itens, proxima) = await PaginaDaLista.NaoLidasAnterioresAsync(sessao, pasta, cursor, validade, prazo.Token);
            if (!Vigente() || !central.Ativa(conta) || !ReferenceEquals(central.Sessao(conta), sessao)) return;
            cursores[(conta, pasta)] = proxima;
            if (itens.Count == 0) return;
            // Não sobrescrever uma leitura ou marca atualizada enquanto o lote estava em trânsito.
            PaginaDaLista.IncluirAusentes(resumos, itens);
            Reagrupar();
        }
        catch (Exception)
        {
            if (Vigente()) Informar("Não foi possível conferir os não lidos mais antigos. Use Atualizar ou Carregar mais.",
                InfoBarSeverity.Warning);
        }
    }

    void IncorporarLote(IEnumerable<Resumo> lote)
    {
        var indices = resumos.Select((m, i) => (m.Chave, i)).ToDictionary(p => p.Chave, p => p.i);
        foreach (var item in lote)
        {
            if (indices.TryGetValue(item.Chave, out int i))
            {
                // A mesma ocorrência pode voltar na etapa de herança após uma atualização.
                if (item.ModSeq < resumos[i].ModSeq) continue;
                resumos[i] = item;
            }
            else { indices[item.Chave] = resumos.Count; resumos.Add(item); }
        }
    }

    void Incorporar(Resumo resumo)
    {
        var indice = resumos.FindIndex(m => m.Chave == resumo.Chave);
        if (indice < 0) resumos.Add(resumo);
        else resumos[indice] = resumo;
    }

    internal void AtualizarPrazos()
    {
        if (Ativa && !carregando && Paineis.Visibility == Visibility.Visible)
            Reagrupar();
    }

    string[] origensDeEnvios = [];
    bool ListaDeEnviados => pesquisa == null && origensDeEnvios.Length > 0;

    bool ListaDeEspera => pesquisa?.Estado is "prazo" or "aguardando";

    internal void AtualizarDiasSemResposta(DateTimeOffset agora)
    {
        if (!Ativa || carregando || operacao != null || paginaAuxiliar != 0) return;
        // Use o relógio já ativo na página. Somente uma virada de dia, hora útil
        // ou vencimento muda as linhas. Esta verificação não exige acesso IMAP.
        if (linhas.Any(l => l.Espera is { } e && TempoSemResposta.Calcular(e.Desde, agora) != e ||
                l.PrazoVencido != (l.Opcoes.PrazoEfetivo <= agora)))
            Reagrupar(agora);
    }

    internal void AtualizarAcompanhamento(IReadOnlyList<Resumo> envios) => Fazer(async () =>
    {
        // Uma navegação ou alteração em curso ainda pode substituir os resumos.
        // Ao terminar, use a consulta então visível e o estado atual da central.
        while (carregando || operacao != null) await Task.Delay(200, vida.Token);
        if (!Ativa || paginaAuxiliar != 0) return;
        // O visor de anexos oculta a lista sem desfazer a consulta de origem.
        var leitura = aba?.Tipo == TipoAbaEmail.Anexo ? aba.Origem : aba;
        var origem = leitura?.Tipo == TipoAbaEmail.Pesquisa ? leitura : leitura?.Origem;
        if (envios.Count > 0 && origem is { Tipo: TipoAbaEmail.Pesquisa } &&
            pesquisa is { Estado: "prazo" or "aguardando" } consulta &&
            // Texto, endereços e períodos exigem confirmação no servidor.
            consulta.Remota with { NaoLidas = false, Estrela = false } == new ConsultaRemota())
        {
            var vigentes = Opcoes.Conversas.Where(p => p.PrazoAutomatico != null)
                .Select(p => p.Referencia).ToHashSet();
            PaginaDaLista.IncluirAusentes(resumos, envios.Where(m => vigentes.Contains(m.Chave) &&
                central.Ativa(m.Chave.ContaId) &&
                (origem.Alcance == AlcancePesquisa.Todas || origem.ContaId == m.Chave.ContaId) &&
                (origem.Alcance != AlcancePesquisa.Pasta || origem.Pasta == m.Chave.Pasta)));
        }
        // Os filtros locais e a seleção continuam com a lista, inclusive durante a leitura.
        if (Paineis.Visibility != Visibility.Visible) return;
        Reagrupar();
        AgendarRevisao();
    });

    void Reagrupar() => Reagrupar(DateTimeOffset.Now);

    void Reagrupar(DateTimeOffset agora)
    {
        if (!Ativa) return;
        Chave[] selecionadas = Lista.SelectionMode == ListViewSelectionMode.Multiple
            ? Lista.SelectedItems.OfType<LinhaMensagemEmail>().Select(l => l.Mensagem.Chave).ToArray() : [];
        var opcoes = Opcoes;
        bool atualizarEtiquetas = AtualizarCatalogoLateral(opcoes);
        var novas = new List<LinhaMensagemEmail>();
        var funcoes = new Dictionary<(string Conta, string Pasta), FuncaoPasta>();
        var enviados = opcoes.Contas.ToDictionary(c => c.Id, c => PastaEnviados(c.Id));
        bool emEnviados = ListaDeEnviados;
        var exibidas = resumos.Select(m => m.Chave).ToHashSet();
        // A etiqueta confere a conversa no servidor. Um resumo de uma aba antiga
        // não pode reintroduzir uma marca que já foi removida em outro aparelho.
        var todas = pesquisa?.EtiquetaExata != null ? resumos :
            resumos.Concat(contextoMensagens.Values.Where(r => !exibidas.Contains(r.Chave)));
        foreach (var c in Conversas.Agrupar(todas, opcoes.Etiquetas, navegacao.Selecionada, exibidas,
                     referencias: opcoes.ReferenciasEtiquetas, preferirEntrada: pesquisa?.EtiquetaExata != null))
        {
            if (etiquetasLaterais.TryGetValue(c.Ultima.Mensagem.Chave.ContaId, out var catalogo))
                atualizarEtiquetas |= catalogo.Registrar(c);
            if (pesquisa?.EtiquetaExata == null && !opcoes.Exibir(c, pesquisa?.Estado, agora)) continue;
            var conta = opcoes.Contas.FirstOrDefault(t => t.Id == c.Ultima.Mensagem.Chave.ContaId);
            if (conta == null) continue;
            var aceitaveis = c.Linhas(exibidas, navegacao.Filtro, pesquisa, emEnviados);
            var acao = opcoes.Acoes.FirstOrDefault(a => a.ContaId == conta.Id);
            var preferencia = opcoes.DaConversa(c);
            // Um novo envio substitui o prazo da mesma conversa. Preserve os demais
            // cartões como contexto de leitura, sem repetir a pendência na lista.
            if (ListaDeEspera)
            {
                if (preferencia.Referencia is { } envio && exibidas.Contains(envio))
                    aceitaveis = aceitaveis.Where(m => m.Ocorrencias.Any(o => o.Chave == envio));
                else aceitaveis = aceitaveis.TakeLast(1);
            }
            foreach (var item in aceitaveis)
            {
                var origem = item.Mensagem.Chave;
                var pasta = (origem.ContaId, origem.Pasta);
                if (!funcoes.TryGetValue(pasta, out var funcao)) funcoes[pasta] = funcao = Funcao(origem);
                novas.Add(new(c, item, conta, opcoes.Compacta, navegacao.ListaUnificada ||
                    pesquisa != null && navegacao.Alcance == AlcancePesquisa.Todas, preferencia, acao,
                    pesquisa?.Analistas != null, previas, porMensagem: pesquisa != null || emEnviados,
                    funcaoPasta: emEnviados ? FuncaoPasta.Enviados : funcao,
                    pastaEnviados: enviados[conta.Id], instanteDaLista: agora, listaDeEspera: ListaDeEspera));
            }
        }
        var ordenadas = OrdenarLista(novas);
        atualizandoLista = true;
        try
        {
            // O índice plano permite localizar as mensagens visíveis e preservar a
            // seleção. O ListView observa os grupos, sem títulos nesse índice.
            var existentes = linhas.ToDictionary(l => l.Mensagem.Chave);
            linhas.Clear();
            foreach (var nova in ordenadas)
            {
                if (!existentes.TryGetValue(nova.Mensagem.Chave, out var atual) ||
                    atual.Mensagem != nova.Mensagem || atual.Compacta != nova.Compacta || atual.MeusProcessos != nova.MeusProcessos ||
                    atual.PorMensagem != nova.PorMensagem || atual.Edicao != nova.Edicao ||
                    atual.PrazoVencido != nova.PrazoVencido || atual.Espera != nova.Espera ||
                    atual.Opcoes with { Vinculos = null } != nova.Opcoes with { Vinculos = null } ||
                    atual.Unificada != nova.Unificada || atual.Acao != nova.Acao || atual.Conta != nova.Conta ||
                    atual.PastaEnviados != nova.PastaEnviados || atual.Alvo.Ocorrencias.Count != nova.Alvo.Ocorrencias.Count ||
                    atual.Alvo.Ocorrencias.Count > 1 && !atual.Alvo.Ocorrencias.Select(o => o.Chave)
                        .SequenceEqual(nova.Alvo.Ocorrencias.Select(o => o.Chave)) ||
                    !atual.Alvo.Marcas.SequenceEqual(nova.Alvo.Marcas) ||
                    !atual.Conversa.Cartoes.Select(a => a.Mensagem).SequenceEqual(nova.Conversa.Cartoes.Select(a => a.Mensagem)))
                    linhas.Add(nova);
                else
                {
                    atual.Periodo = nova.Periodo;
                    linhas.Add(atual);
                }
            }
            AtualizarGruposMensagens();
            if (Lista.SelectionMode == ListViewSelectionMode.Multiple)
            {
                Lista.SelectedItems.Clear();
                foreach (var l in linhas.Where(l => selecionadas.Contains(l.Mensagem.Chave))) Lista.SelectedItems.Add(l);
            }
            else Lista.SelectedItem = navegacao.Selecionada is { } chave ? LinhaSelecionada(chave) : null;
        }
        finally { atualizandoLista = false; }
        AtualizarMarcacao();
        AtualizarTotaisDeEspera();
        bool vazia = linhas.Count == 0 && proximasPesquisas.Count == 0 && situacaoEtiqueta == null;
        bool semPrazo = vazia && pesquisa?.Estado == "prazo" && !opcoes.Conversas.Any(p => p.PrazoEfetivo != null);
        bool semEspera = vazia && pesquisa?.Estado == "aguardando" && !opcoes.Conversas.Any(p => p.EmEspera);
        bool faltaAnalista = opcoes.AcompanhamentoAutomatico && opcoes.AnalistasDosProcessos.Length == 0;
        var orientacao = !opcoes.AcompanhamentoAutomatico
            ? "Ative o acompanhamento automático em Ajustes do e-mail → Meus processos."
            : faltaAnalista
                ? "Escolha o analista de Meus processos para receber um aviso após 5 dias úteis sem resposta."
                : "O Editor acompanha Meus processos e avisa após 5 dias úteis sem resposta.";
        var conferindo = ListaDeEspera && central.ConferindoHistorico;
        EntradaDoPrazo.Visibility = Ver(semPrazo);
        AnalistaDoPrazo.Visibility = Ver((semPrazo || semEspera) && faltaAnalista);
        ListaVazia.Text = linhas.Count != 0 ? "" :
            situacaoEtiqueta is { } aviso ? aviso :
            pesquisa?.EtiquetaExata != null && navegacao.Filtro == new FiltroRapido() ? "Nenhum e-mail com esta etiqueta." :
            pesquisa != null && proximasPesquisas.Count > 0 ? "Ainda não há resultados. Continue a pesquisa nas próximas pastas." :
            conferindo && (semEspera || semPrazo) ?
                $"Conferindo envios anteriores de Meus processos…\nAs conversas sem resposta aparecerão aqui automaticamente.\n{orientacao}" :
            semEspera
                ? $"Nenhuma conversa aguardando resposta.\n{orientacao}\nPara marcar manualmente, clique com o botão direito em uma mensagem\ne escolha Conversa neste computador → Aguardando resposta." :
            semPrazo
                ? $"Nenhum envio pendente ou prazo manual.\n{orientacao}\nPara definir um prazo, clique com o botão direito em uma mensagem e escolha Acompanhar com prazo." :
            UsarPrioridade && Prioridades.SelectedItem != Prioridades.Items[0] ? "Nenhuma mensagem nesta categoria. Veja Todas ou carregue mais." :
            pesquisa != null ? "Nenhum resultado neste conjunto. Revise os termos e o alcance." :
            navegacao.Filtro != new FiltroRapido() ? "Nenhuma mensagem com estes filtros. Limpe os filtros ou carregue mais." : "Esta pasta está vazia.";
        AtualizarTotais();
        if (atualizarEtiquetas) MontarPastas();
        AtualizarFiltrosVisiveis(opcoes);
        AgendarPrevias();
        faixa();
    }

    internal void AplicarFiltro(FiltroRapido novo)
    {
        navegacao.Filtro = novo;
        Reagrupar();
    }

    void AtualizarFiltrosVisiveis(Preferencias opcoes) =>
        CoresEmail.Filtros(FiltrosAtivos, navegacao.Filtro, navegacao.Filtro.Responsavel.Length == 0 ? null :
            opcoes.Catalogo(ContaId, resumos, ChavesDaEntrada(ContaId)).FirstOrDefault(t =>
                opcoes.ComparadorEtiquetas(ContaId).Equals(t.Chave, navegacao.Filtro.Responsavel)),
            AplicarFiltro, DescreverAnalista(opcoes),
            () => Fazer(ConfigurarAnalistaAsync));

    void AtualizarTotais()
    {
        if (!Ativa || paginaAuxiliar != 0 || Paineis.Visibility != Visibility.Visible) return;
        var avisos = central.NaoLidas switch { 1 => "  ·  1 não lida nas entradas",
            { } total => $"  ·  {total} não lidas nas entradas", null => "" };
        TotalPesquisa.Text = linhas.Count.ToString("N0");
        var rotulo = pesquisa != null ? linhas.Count == 1 ? "resultado" : "resultados" :
            ListaDeEnviados ? linhas.Count == 1 ? "envio" : "envios" : linhas.Count == 1 ? "conversa" : "conversas";
        situacao = $"{linhas.Count} {rotulo}  ·  " + (resumos.Count == 1 ? "1 mensagem carregada" : $"{resumos.Count} mensagens carregadas") + avisos;
        if (ListaDeEspera)
        {
            int esperando = linhas.Count(l => l.Espera != null);
            int vencidas = linhas.Count(l => l.PrazoVencido);
            situacao = esperando == 1 ? "1 conversa sem resposta" : $"{esperando:N0} conversas sem resposta";
            if (pesquisa?.Estado == "prazo" && linhas.Count != esperando)
                situacao += $"  ·  {linhas.Count - esperando:N0} só com prazo manual";
            var atrasos = vencidas switch { 0 => "", 1 => "1 prazo vencido", _ => $"{vencidas:N0} prazos vencidos" };
            bool conferindo = central.ConferindoHistorico;
            SituacaoEspera.Text = conferindo ? "Conferindo envios anteriores…" : atrasos;
            if (vencidas > 0) situacao += "  ·  " + atrasos;
            if (conferindo) situacao += "  ·  Conferindo envios anteriores…";
        }
        else if (pesquisa?.EtiquetaExata != null)
        {
            var naoLidas = linhas.Count(l => !l.Mensagem.Lida);
            situacao = (linhas.Count == 1 ? "1 e-mail" : $"{linhas.Count:N0} e-mails") + "  ·  " +
                (naoLidas == 1 ? "1 não lido" : $"{naoLidas:N0} não lidos");
        }
        if (proximasPesquisas.Count > 0 || situacaoEtiqueta != null) situacao += "  ·  pesquisa parcial";
        if (herancaLimitada) situacao += "  ·  herança das etiquetas limitada às mensagens carregadas";
        if (!carregando && operacao == null && preparandoResposta == null) Situacao.Text = situacao;
    }

    void MudouSelecao(object sender, SelectionChangedEventArgs e)
    {
        if (atualizandoLista || !Ativa || alvo != null || PainelLista.Visibility != Visibility.Visible) return;
        AtualizarMarcacao();
        if (Lista.SelectedItem is LinhaMensagemEmail linha && Lista.SelectionMode == ListViewSelectionMode.Single)
            navegacao.Selecionada = linha.Mensagem.Chave;
        faixa();
    }

    // A seleção simples, inclusive por setas, só muda o alvo dos comandos.
    // Os botões internos conservam seus próprios gestos de mouse e teclado.
    LinhaMensagemEmail? MensagemParaAbrir(object origem)
    {
        static bool Pressionada(VirtualKey tecla) =>
            InputKeyboardSource.GetKeyStateForCurrentThread(tecla).HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down);
        if (!Ativa || atualizandoLista || Lista.SelectionMode != ListViewSelectionMode.Single ||
            Pressionada(VirtualKey.Control) || Pressionada(VirtualKey.Shift) || Pressionada(VirtualKey.Menu))
            return null;
        if (LinhaDoEvento(Lista, origem) is not { Content: LinhaMensagemEmail linha } item) return null;
        for (var pai = origem as DependencyObject; pai != null && pai != item; pai = VisualTreeHelper.GetParent(pai))
            if (pai is ButtonBase) return null;
        return linha;
    }

    void TeclarNaLista(object sender, KeyRoutedEventArgs e)
    {
        if (e.Handled || e.Key != VirtualKey.Enter || MensagemParaAbrir(e.OriginalSource) is not { } linha) return;
        e.Handled = true;
        if (!e.KeyStatus.WasKeyDown) AbrirLinha(linha);
    }

    void DuploClique(object sender, DoubleTappedRoutedEventArgs e)
    {
        if (e.Handled || MensagemParaAbrir(e.OriginalSource) is not { } linha) return;
        e.Handled = true;
        AbrirLinha(linha);
    }

    void AbrirLinha(LinhaMensagemEmail linha)
    {
        Lista.SelectedItem = linha;
        if (linha.Edicao is { } edicao)
            Fazer(() => EditarAsync(linha.Mensagem, edicao));
        else if (alvo != linha.Mensagem.Chave) Fazer(() => AbrirResumoAsync(linha.Mensagem));
    }

    void SelecionarVarios(object sender, RoutedEventArgs e) => ModoMultiplo(Lista.SelectionMode != ListViewSelectionMode.Multiple);

    void ModoMultiplo(bool ativo)
    {
        Lista.SelectionMode = ativo ? ListViewSelectionMode.Multiple : ListViewSelectionMode.Single;
        if (ativo) Lista.SelectedItems.Clear(); else Lista.SelectedItem = null;
        if (!ativo) navegacao.Selecionada = null;
        AtualizarMarcacao();
        if (Ativa) { Dispor(); faixa(); }
    }

    // Uma inscrição por lista. O contêiner recebe os dados atuais inclusive
    // quando volta da fila de reciclagem com o mesmo modelo visual.
    void PrepararLinhaMensagem(ListViewBase sender, ContainerContentChangingEventArgs e)
    {
        if (e.ItemContainer.ContentTemplateRoot is not Grid raizLinha) return;
        var linha = e.InRecycleQueue ? null : e.Item as LinhaMensagemEmail;
        if (raizLinha.FindName("DadosDaLinha") is Grid dados)
        {
            if (linha != null) DistribuirResultado(dados, linha);
            else
            {
                dados.Tag = null;
                ((Grid)dados.FindName("ProtocoloNaLista")).Children.Clear();
            }
        }
        if (raizLinha.FindName("MarcasNaLista") is StackPanel marcas)
        {
            if (linha == null) marcas.Children.Clear();
            else CoresEmail.MarcasDaLista(marcas, linha);
        }

        // Só observar textos para pesquisas com trechos a realçar. O corpo
        // usado como prévia pode chegar depois que a linha ficou visível.
        bool realcar = linha != null && pesquisa != null && pesquisa.Realce.Any(t => t != "*");
        if (!realcar && raizLinha.Tag is not true) return;
        ObservarRealce(raizLinha, "AutorNaLista", realcar);
        ObservarRealce(raizLinha, "AssuntoNaLista", realcar);
        ObservarRealce(raizLinha, "PreviaNaLista", realcar);
        raizLinha.Tag = realcar;
    }

    void PreencherProtocolo(Grid destino, (int Numero, int Ano)? protocolo)
    {
        destino.Children.Clear();
        if (protocolo is not { } p) return;
        // A ação abre apenas a pasta indicada no selo, inclusive quando o número
        // veio da prévia. Não busca a mensagem nem seleciona anexos para copiar.
        var abrir = Botao("Abrir processo", "", () => TrabalharAsync(ct =>
            processo($"{p.Numero}/{p.Ano}", null, ct)), true);
        CoresEmail.Processo(abrir, p.Numero, p.Ano);
        AutomationProperties.SetAutomationId(abrir, "EmailProcessoLista");
        destino.Children.Add(abrir);
    }

    void ObservarRealce(Grid raizLinha, string nome, bool realcar)
    {
        if (raizLinha.FindName(nome) is not TextBlock texto) return;
        if (realcar)
        {
            if (texto.Tag is not long)
                texto.Tag = texto.RegisterPropertyChangedCallback(TextBlock.TextProperty, AoMudarTextoDaLista);
            Realcar(texto);
        }
        else if (texto.Tag is long registro)
        {
            texto.UnregisterPropertyChangedCallback(TextBlock.TextProperty, registro);
            texto.Tag = null;
            texto.TextHighlighters.Clear();
        }
    }

    void AoMudarTextoDaLista(DependencyObject sender, DependencyProperty _) => Realcar((TextBlock)sender);

    void Realcar(TextBlock texto)
    {
        texto.TextHighlighters.Clear();
        if (pesquisa == null || string.IsNullOrEmpty(texto.Text)) return;
        var recursos = Application.Current.Resources;
        var realce = new Microsoft.UI.Xaml.Documents.TextHighlighter
        {
            Background = (Brush)recursos["PmvniRealceBusca"],
            Foreground = (Brush)recursos["PmvniTextoBusca"]
        };
        foreach (var termo in pesquisa.Realce.Where(t => t != "*"))
        {
            int i = 0;
            while ((i = texto.Text.IndexOf(termo, i, StringComparison.CurrentCultureIgnoreCase)) >= 0 && i + termo.Length <= texto.Text.Length)
            {
                realce.Ranges.Add(new Microsoft.UI.Xaml.Documents.TextRange { StartIndex = i, Length = termo.Length });
                i += termo.Length;
            }
        }
        if (realce.Ranges.Count != 0) texto.TextHighlighters.Add(realce);
    }
}
