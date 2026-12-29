using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Pmvni.App.Correio.Composicao;
using Pmvni.Composicao.Web;
using Pmvni.Correio;
using Pmvni.Correio.Composicao;
using Pmvni.Correio.Migracao;
using Pmvni.Correio.Transporte;
using Windows.System;

namespace Pmvni.App;

public sealed partial class MainWindow
{
    static string RaizCorreio => Path.Combine(
        Environment.GetEnvironmentVariable(PastaDados.VariavelAmbiente) is { Length: > 0 } isolada
            ? Path.GetFullPath(isolada) : Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "PMVNI", "Correio");
    bool PreferenciasCorreio => moduloAtual == Modulo.Ajustes && PaginaDeAjustes.CategoriaAtual == CategoriasAjustes.Correio;
    bool UsandoCorreio => moduloAtual == Modulo.Correio || PreferenciasCorreio;
    readonly CancellationTokenSource vidaCorreio = new();
    readonly NavegacaoEmail navegacaoEmail = new();
    readonly RetornoAoCorreio retornoCorreio = new();
    Task<CentralCorreio>? inicioCorreio;
    Task<CentralCorreio>? sessaoDoPerfil;
    Task preparacaoPerfil = Task.CompletedTask;
    string? etapaPerfil;
    Task? arquivamentoAnterior;
    bool reavaliarArquivamento, avisouArquivamento;
    RelatorioMigracao? perfilParaArquivar;
    Task? aberturaEmail;
    PaginaCorreio? paginaEmail;
    Compositor? compositor;
    int geracaoEmail;
    bool correioEncerrado, encerrandoCorreio;
    string? falhaCorreio;

    internal Task<Microsoft.Web.WebView2.Core.CoreWebView2Environment> AmbienteCorreioAsync(CancellationToken ct) =>
        AmbienteDaTelaAsync(ct, segundos: 40);

    async Task IniciarCorreioAsync()
    {
        try { await CentralAsync(); }
        catch (CorreioEmUsoException) { } // A outra janela já recebe os avisos.
        catch (Exception) { InformarCorreio("Não foi possível iniciar a sincronização. Confira os ajustes do E-mail."); }
    }

    Task<CentralCorreio> CentralAsync() => inicioCorreio is { IsFaulted: false } t ? t : inicioCorreio = CriarCentralAsync();

    async Task PrepararPerfilAnteriorAsync(CancellationToken ct)
    {
        CentralCorreio? central = null;
        try
        {
            var migrador = new MigradorCorreio(RaizCorreio);
            if (!migrador.TemPerfilAnterior) return;
            // A primeira abertura da caixa assume esta mesma sessão, inclusive
            // durante a cópia. Só ela inicia a rede e o monitor de mensagens.
            sessaoDoPerfil = AbrirSessaoLocalAsync(null, ct);
            central = await sessaoDoPerfil;
            await central.CarregarAsync(ct);
            var nova = central.Opcoes.ImportacaoCorreio == null;
            var progresso = new Progress<string>(texto =>
            {
                if (ct.IsCancellationRequested || preparacaoPerfil.IsCompleted) return;
                etapaPerfil = texto;
                paginaEmail?.ExibirProgressoPerfil(texto);
            });
            var resultado = await migrador.PrepararAtualizacaoAsync(central, progresso, ct);
            if (resultado == null || ct.IsCancellationRequested) return;
            if (migrador.AplicativoAnteriorPresente)
            {
                // Não reter assuntos nem o inventário de recuperação durante toda a sessão.
                perfilParaArquivar = new(true, resultado.Backup, [], resultado.Contas.Select(c =>
                    new ResumoContaMigrada(c.Id, "", c.Endereco, 0, 0, 0, [])).ToArray(), [])
                    { TodasAsContasReconhecidas = resultado.TodasAsContasReconhecidas };
                TentarArquivarAnterior(central, ct);
            }
            if (nova)
            {
                central.SincronizarEtiquetasImportadas();
                paginaEmail?.PerfilImportado();
            }
            if (resultado.TodasAsContasReconhecidas == false)
                InformarCorreio("Confira as contas do perfil anterior em Ajustes › E-mail › Ver relatório e recuperar itens locais.");
        }
        catch (CorreioEmUsoException) { } // A janela que já detém a sessão é responsável pela migração.
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        catch (Exception e)
        {
            RegistroErros.Gravar("correio.importar", new InvalidOperationException(e.GetType().Name));
            InformarCorreio("Importação adiada. Feche o correio anterior, confira o espaço em disco e tente em Ajustes › E-mail.");
        }
        finally
        {
            etapaPerfil = null;
            if (!ct.IsCancellationRequested) paginaEmail?.ExibirProgressoPerfil(null);
            if (sessaoDoPerfil != null)
            {
                sessaoDoPerfil = null;
                if (central != null) await central.DisposeAsync();
            }
        }
    }

    void TentarArquivarAnterior(CentralCorreio central, CancellationToken ct)
    {
        if (ct.IsCancellationRequested || !MigradorCorreio.PodeArquivarAplicativoAnterior(central, perfilParaArquivar)) return;
        if (arquivamentoAnterior is { IsCompleted: false })
        {
            reavaliarArquivamento = true;
            return;
        }
        arquivamentoAnterior = ArquivarCorreioAnteriorAsync(central, ct);
    }

    async Task ArquivarCorreioAnteriorAsync(CentralCorreio central, CancellationToken ct)
    {
        do
        {
            reavaliarArquivamento = false;
            try
            {
                if (await new MigradorCorreio(RaizCorreio).ArquivarAplicativoAnteriorAsync(central, ct))
                {
                    perfilParaArquivar = null;
                    return;
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { return; }
            catch (Exception e)
            {
                RegistroErros.Gravar("correio.arquivar", new InvalidOperationException(e.GetType().Name));
                if (!avisouArquivamento)
                {
                    avisouArquivamento = true;
                    InformarCorreio("O aplicativo de e-mail anterior foi preservado. Feche-o e confira a migração em Ajustes › E-mail.");
                }
            }
            // Agrupar reconexões durante a conferência e no minuto seguinte.
            // O prazo sozinho nunca dispara outra leitura do inventário.
            try { await Task.Delay(TimeSpan.FromMinutes(1), ct); }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { return; }
        }
        while (reavaliarArquivamento && !ct.IsCancellationRequested &&
            MigradorCorreio.PodeArquivarAplicativoAnterior(central, perfilParaArquivar));
    }

    static Task<CentralCorreio> AbrirSessaoLocalAsync(LaboratorioEmail? lab, CancellationToken ct) =>
        Task.Run(() => new CentralCorreio(new CofreCorreio(Path.Combine(RaizCorreio, "Nativo")), (conta, obter) =>
            lab == null ? new CorreioMailKit(conta, obter) : lab.Criar(conta)), ct);

    async Task<CentralCorreio> CriarCentralAsync()
    {
        var ct = vidaCorreio.Token;
        if (Autoteste.Ativo && string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(PastaDados.VariavelAmbiente)))
            throw new InvalidOperationException("O ensaio de e-mail exige dados isolados.");
        var lab = LaboratorioEmail.CarregarSeAutoteste();
        var local = sessaoDoPerfil;
        sessaoDoPerfil = null;
        var central = await (local ?? AbrirSessaoLocalAsync(lab, ct));
        var fila = DispatcherQueue;
        // Basta uma atualização visual pendente por conta. A fila de chegadas
        // e a execução das regras continuam independentes da velocidade da janela.
        var selos = new System.Collections.Concurrent.ConcurrentDictionary<string, byte>(1, 4, StringComparer.Ordinal);
        var quedas = new System.Collections.Concurrent.ConcurrentDictionary<string, byte>(1, 4, StringComparer.Ordinal);
        central.EstadoAlterado += estado =>
        {
            string id = estado.ContaId;
            // Uma queda e o retorno podem chegar antes de a janela atualizar o selo.
            if (!estado.Aviso.Online) quedas.TryAdd(id, 0);
            if (!selos.TryAdd(id, 0)) return;
            if (!fila.TryEnqueue(() =>
            {
                // Liberar antes da leitura permite nova atualização se o monitor
                // mudar de estado durante a apresentação do selo.
                selos.TryRemove(id, out _);
                if (fechada || encerrandoCorreio) return;
                var atual = central.EstadoAtual(id);
                if (atual?.Aviso.Online == true)
                {
                    bool reconectou = quedas.TryRemove(id, out _);
                    if (arquivamentoAnterior == null || reconectou && perfilParaArquivar?.Contas.Any(c => c.Id == id) == true)
                        TentarArquivarAnterior(central, ct);
                }
                var n = atual?.TotalNaoLidas ?? central.NaoLidas;
                TrilhoModulos.DefinirSelo(Modulo.Correio, n, n is { } valor ? SeloDePendentes.NaoLidas(valor) : null);
                if (atual != null) paginaEmail?.EstadoDaCaixa(atual);
            })) selos.TryRemove(id, out _);
        };
        central.Aviso += texto => fila.TryEnqueue(() => InformarCorreio(texto));
        central.Entrega.Arquivada += mensagem => fila.TryEnqueue(() =>
        {
            if (!fechada && !encerrandoCorreio) paginaEmail?.Receber(mensagem);
        });
        central.AcompanhamentoAlterado += envios => fila.TryEnqueue(() =>
        {
            if (!fechada && !encerrandoCorreio) paginaEmail?.AtualizarAcompanhamento(envios);
        });
        central.Lembrete += lembrete => fila.TryEnqueue(() =>
        {
            if (fechada) return;
            paginaEmail?.AtualizarPrazos();
            if (lembrete.Token.Length == 0) return;
            var titulo = lembrete.Prazo ? "Prazo de acompanhamento" : "Conversa adiada";
            var corpo = lembrete.Automatico ? "Um envio de Meus processos está há 5 dias úteis sem resposta." :
                lembrete.Prazo ? "Chegou a hora de acompanhar uma conversa." : "Uma conversa voltou à sua lista de mensagens.";
            var aviso = AvisoDoSistema.Criar(AssuntoAviso.Correio, titulo, corpo);
            if (NotificacoesWindows.Enviar(aviso, lembrete.Silenciosa, lembrete.Token, lembrete.Token) == null && !Autoteste.Ativo)
                InformarCorreio(corpo);
        });
        central.Chegou += chegada => fila.TryEnqueue(() =>
        {
            if (fechada) return;
            paginaEmail?.Receber(chegada.Mensagem);
            if (chegada.Token.Length == 0) return;
            var mensagem = chegada.Mensagem;
            var (titulo, texto) = chegada.TextoDoAviso();
            var aviso = AvisoDoSistema.Criar(AssuntoAviso.Correio, titulo, texto);
            var evento = Conversas.ChaveLocal(mensagem.Chave.ContaId, mensagem.Chave.ToString());
            var id = NotificacoesWindows.Enviar(aviso, chegada.Silenciosa, chegada.Token, evento);
            if (id == null && !Autoteste.Ativo)
                InformarCorreio("Nova mensagem. Confira se os avisos do Editor estão habilitados no Windows.");
        });
        try
        {
            await central.IniciarAsync(ct);
            if (lab != null)
            {
                var cenarios = Environment.GetEnvironmentVariable("PMVNI_CENARIOS")?.Split(',') ?? [];
                bool reinicio = cenarios.Any(s => s is "correio-reinicio" or "correio-interacoes-reinicio" or "correio-pendencias-reinicio");
                if (reinicio && (!central.Ativa("ana") || !central.Ativa("bia") ||
                    !lab.CatalogoRestaurado(central.Opcoes, cenarios.Contains("correio-interacoes-reinicio"))))
                    throw new InvalidOperationException("O reinício não recuperou as contas e as etiquetas do ensaio.");
                if (!reinicio) await lab.PrepararAsync(central, ct);
            }
            return central;
        }
        catch
        {
            if (local != null && !preparacaoPerfil.IsCompleted) sessaoDoPerfil = local;
            else await central.DisposeAsync();
            throw;
        }
    }

    Compositor ComposicaoEmail(CentralCorreio central)
    {
        if (compositor != null) return compositor;
        var e = central.Entrega;
        var fila = DispatcherQueue;
        var servicos = new ServicosDeComposicao(central.Cofre, () => central.Opcoes.Contas
            .Select(c => central.Ativa(c.Id) ? c : c with { Ativa = false }).ToList(),
            id => central.Opcoes.Pessoas.Where(p => p.Remoto?.Ausente != true && (p.ContaId == id || p.ContaId.Length == 0))
                .Select(p => new SugestaoDeContato(p.Nome, p.Enderecos)).ToArray(),
            e.SalvarRascunhoAsync, e.EnviarAsync, e.ProtegerAsync, e.RecuperarAsync, e.ApagarAsync,
            e.DescartarAsync, texto => fila.TryEnqueue(() => InformarCorreio(texto)), e.SalvarModeloAsync,
            e.BloquearReenvioAsync, central.AbrirOriginalAsync,
            (id, endereco) => central.Opcoes.SegurancaIdentidades.FirstOrDefault(s => s.ContaId == id &&
                s.Endereco.Equals(endereco, StringComparison.OrdinalIgnoreCase)),
            (id, endereco) => central.Opcoes.VinculosIdentidades.FirstOrDefault(s => s.ContaId == id &&
                s.Endereco.Equals(endereco, StringComparison.OrdinalIgnoreCase)))
        { EnviarComCopiaAsync = e.EnviarComCopiaAsync };
        compositor = new Compositor(this, servicos)
        {
            PastaKit = () => ajustes.PastaKitEfetiva,
            AbrirProcesso = (assunto, ct) => TratarProcessoDoCorreioAsync(assunto, null, ct, moduloAtual)
        };
        Soltar(() => compositor.AvisarPendenciasAsync(vidaCorreio.Token));
        return compositor;
    }

    void InformarCorreio(string texto)
    {
        if (fechada || encerrandoCorreio) return;
        if (paginaEmail != null) paginaEmail.Informar(texto);
        else falhaCorreio = texto;
    }

    void AlternarCorreio(bool ativo)
    {
        int atual = ++geracaoEmail;
        FecharBuscaDoCorreio();
        if (paginaEmail is { } anterior)
        {
            anterior.Descarregar();
            paginaEmail = null;
            retornoCorreio.RegistrarSaida(new WeakReference(anterior), Environment.TickCount64);
        }
        AreaDeLeituraCorreio.Children.Clear();
        ajustesCriados?.AreaPreferenciasCorreio.Children.Clear();
        PainelDoCorreio.Visibility = ativo && moduloAtual == Modulo.Correio ? Visibility.Visible : Visibility.Collapsed;
        AtualizarVisibilidadeDaFaixa();
        aberturaEmail = ativo ? MontarPainelCorreioAsync(atual, PreferenciasCorreio) : null;
    }

    async Task MontarPainelCorreioAsync(int geracao, bool preferencias)
    {
        var area = preferencias ? PaginaDeAjustes.AreaPreferenciasCorreio : AreaDeLeituraCorreio;
        try
        {
            var inicio = CentralAsync();
            // Não instanciar uma animação se a sessão já estiver pronta.
            if (!inicio.IsCompleted)
                area.Children.Add(new ProgressRing { IsActive = true, Width = 32, Height = 32 });
            var central = await inicio;
            // Uma nova troca pode ocorrer no mesmo ciclo de entrada. Conclua a
            // mudança da faixa antes de materializar a página e suas abas.
            await Task.Yield();
            if (geracao != geracaoEmail || fechada) return;
            if (retornoCorreio.HaAcumulo(Environment.TickCount64))
            {
                await retornoCorreio.AguardarAsync(() =>
                {
                    if (geracao == geracaoEmail && !fechada && area.Children.Count == 0)
                        area.Children.Add(new ProgressRing { IsActive = true, Width = 32, Height = 32 });
                }, vidaCorreio.Token);
                if (geracao != geracaoEmail || fechada) return;
            }
            var pagina = new PaginaCorreio();
            paginaEmail = pagina;
            pagina.CampoPesquisa = TermoDeBuscaCorreio;
            pagina.Configurar(this, central, ComposicaoEmail(central), navegacaoEmail, filaDialogos, RaizCorreio,
                AcaoProcessoDoCorreioAsync, SincronizarFaixaContextual, MostrarCampoDeBuscaDoCorreio);
            area.Children.Clear();
            area.Children.Add(pagina);
            pagina.ExibirProgressoPerfil(etapaPerfil);
            await pagina.EntrarAsync(preferencias);
            if (geracao != geracaoEmail) return;
            if (falhaCorreio != null) { pagina.Informar(falhaCorreio); falhaCorreio = null; }
            SincronizarFaixaContextual();
        }
        catch (Exception e)
        {
            if (geracao != geracaoEmail || fechada) return;
            if (Autoteste.Ativo) throw;
            if (e is not CorreioEmUsoException)
                RegistroErros.Gravar("correio.iniciar", new InvalidOperationException(e.GetType().Name));
            var falha = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, MaxWidth = 370, Spacing = 12,
                Margin = new Thickness(16), VerticalAlignment = VerticalAlignment.Center };
            falha.Children.Add(new TextBlock { Text = e is CorreioEmUsoException ? e.Message :
                "Não foi possível iniciar o E-mail. Confira a conexão e tente novamente.",
                TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center });
            var tentar = new Button { Content = "Tentar abrir e-mail novamente", HorizontalAlignment = HorizontalAlignment.Center };
            tentar.Click += (_, _) => AlternarCorreio(true);
            falha.Children.Add(tentar);
            area.Children.Clear();
            area.Children.Add(falha);
        }
    }

    async Task AbrirAvisoCorreioAsync(string? token)
    {
        int geracao = geracaoEmail;
        if (aberturaEmail != null) await aberturaEmail;
        if (geracao != geracaoEmail || paginaEmail is not { } pagina || moduloAtual != Modulo.Correio) return;
        var central = await CentralAsync();
        if (geracao == geracaoEmail) await pagina.AbrirAvisoAsync(central.ResolverAvisoAsync(token, vidaCorreio.Token));
    }

    async Task EncerrarCorreioEFecharAsync()
    {
        if (encerrandoCorreio) return;
        encerrandoCorreio = true;
        try
        {
            if (compositor != null && !await compositor.PrepararSaidaAsync()) return;
            paginaEmail?.Descarregar();
            ++geracaoEmail;
            vidaCorreio.Cancel();
            await preparacaoPerfil;
            if (arquivamentoAnterior != null) await arquivamentoAnterior;
            if (inicioCorreio is { } tarefa)
            {
                try { await (await tarefa).DisposeAsync(); }
                catch (OperationCanceledException) when (vidaCorreio.IsCancellationRequested) { }
                catch (Exception e) { RegistroErros.Gravar("correio.encerrar", new InvalidOperationException(e.GetType().Name)); }
            }
            correioEncerrado = true;
            if (!fechada) DispatcherQueue.TryEnqueue(Close);
        }
        catch (Exception) { MostrarMensagem(InfoBarSeverity.Error, "Confira o e-mail", "Verifique se a mensagem em edição foi salva antes de sair."); }
        finally { encerrandoCorreio = false; }
    }

    void LiberarCorreio()
    {
        if (correioEncerrado) return;
        vidaCorreio.Cancel();
        if (inicioCorreio is { IsCompletedSuccessfully: true }) _ = inicioCorreio.Result.DisposeAsync();
        correioEncerrado = true;
    }

    static bool PodeAbrirPainelDoCorreio(string id) => id is ComandosApp.CorreioPesquisar or ComandosApp.CorreioNovo or ComandosApp.CorreioAtualizar;

    void RegistrarAcoesDoCorreio()
    {
        manipuladores[ComandosApp.ArquivoEnviarEmail] = () => PrepararDocumentosAsync(moduloAtual);
        foreach (var comando in Faixas.Comandos(PaginaCorreio.FaixaEmail()).Where(c => c.Id.StartsWith("correio.", StringComparison.Ordinal)))
            manipuladores[comando.Id] = async () =>
            {
                if (moduloAtual != Modulo.Correio) return;
                int geracao = geracaoEmail;
                if (aberturaEmail != null) await aberturaEmail;
                if (geracao != geracaoEmail || paginaEmail == null || moduloAtual != Modulo.Correio) return;
                if (comando.Id == ComandosApp.CorreioPesquisar) MostrarCampoDeBuscaDoCorreio();
                else await paginaEmail.ExecutarAsync(comando.Id);
            };
    }

    void SincronizarFaixaContextual()
    {
        if (moduloAtual != Modulo.Correio || fechada) return;
        var pagina = paginaEmail;
        PaginaCorreio.SincronizarComandos(Faixa, pagina);
        TituloPastaCorreio.Text = "E-mail";
        var contexto = pagina?.ContextoDaConta ?? "";
        if (ResumoPastaCorreio.Text != contexto)
        {
            ResumoPastaCorreio.Text = contexto;
            ToolTipService.SetToolTip(ResumoPastaCorreio, contexto);
        }
        AjustarBuscaDoCorreio(Faixa.ActualWidth);
    }

    void MostrarCampoDeBuscaDoCorreio()
    {
        PesquisaCorreio.Visibility = Visibility.Visible;
        AjustarBuscaDoCorreio(Faixa.ActualWidth);
        Movimento.Faixa(PesquisaCorreio);
        TermoDeBuscaCorreio.Focus(FocusState.Programmatic);
    }

    void FecharBuscaDoCorreio()
    {
        TermoDeBuscaCorreio.Text = "";
        PesquisaCorreio.Visibility = Visibility.Visible;
    }

    void AoTeclarBuscaDoCorreio(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key is not (VirtualKey.Escape or VirtualKey.Enter)) return;
        e.Handled = true;
        var termo = TermoDeBuscaCorreio.Text.Trim();
        if (e.Key == VirtualKey.Escape)
        {
            FecharBuscaDoCorreio();
            return;
        }
        if (termo.Length > 0 && paginaEmail is { } pagina)
        {
            if (!pagina.Habilitado(ComandosApp.CorreioPesquisar))
            {
                pagina.Informar("Conecte uma conta para pesquisar no e-mail.");
                return;
            }
            pagina.PesquisarPeloCampo(termo);
        }
    }

    void AoRedimensionarCabecalhoCorreio(object sender, SizeChangedEventArgs e)
    {
        if (PesquisaCorreio?.Visibility == Visibility.Visible) AjustarBuscaDoCorreio(e.NewSize.Width);
    }

    void AjustarBuscaDoCorreio(double largura) =>
        PesquisaCorreio.Width = Math.Max(0, Math.Min(largura - 28, largura < 740 ? 460 : Math.Clamp(largura * .42, 280, 400)));
}
