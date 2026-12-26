using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using MimeKit;
using Pmvni.Correio;
using Pmvni.Correio.Agenda;
using Pmvni.Correio.Composicao;
using Windows.Graphics;

namespace Pmvni.App.Correio.Composicao;

/// <summary>
/// As janelas pertencem ao Editor. A resposta em linha e a janela compartilham a mesma sessão,
/// a mesma fila de gravação e os mesmos fluxos de anexo. O painel do módulo pode ser recriado.
/// </summary>
internal sealed class Compositor(Window principal, ServicosDeComposicao servicos)
{
    readonly IndiceDeEdicao indice = new(servicos.Cofre);
    readonly Dictionary<(string Conta, string Id), Espaco> abertos = [];
    readonly SemaphoreSlim navegacao = new(1, 1);
    Espaco? linha;
    double alturaResposta = 184;
    internal Func<string, CancellationToken, Task<bool>>? AbrirProcesso { get; init; }

    internal void RetomarJanela(SessaoDeEscrita sessao)
    {
        if (abertos.TryGetValue(ChaveDaSessao(sessao), out var espaco) && !espaco.Fechando)
            espaco.Janela?.Activate();
    }

    internal Func<string>? PastaKit { get; init; }
    internal event Action<Chave>? RespostaLiberada;

    internal Task<string> EnsaiarRespostaAsync(Chave origem, string texto, CancellationToken ct)
    {
        if (!Autoteste.Ativo || linha?.Painel is not { } painel || linha.Sessao.Edicao.Origem != origem)
            throw new InvalidOperationException("O ensaio exige uma resposta em linha aberta pela página do laboratório.");
        return painel.EnsaiarRespostaAsync(origem, texto, ct);
    }

    internal void LimitarResposta(double altura)
    {
        if (!double.IsFinite(altura) || altura <= 0) return;
        alturaResposta = altura;
        linha?.Painel?.LimitarAltura(altura);
    }
    internal ServicosDeComposicao Servicos => servicos;

    sealed class Espaco(SessaoDeEscrita sessao)
    {
        internal SessaoDeEscrita Sessao { get; } = sessao;
        internal PainelDeEscrita? Painel;
        internal Window? Janela;
        internal Border? Suporte;
        internal bool Fechando;
        internal bool RetomarRodape;
        internal bool AplicarAssinatura;
    }

    Conta Encontrar(string contaId) => servicos.Contas().SingleOrDefault(c => c.Id == contaId && c.Ativa)
        ?? throw new AvisoComposicao("Selecione uma conta ativa para escrever.");

    static (string Conta, string Id) ChaveDaSessao(SessaoDeEscrita s) => (s.Edicao.Conta.Id, s.Edicao.Id);

    internal async Task NovaAsync(string contaId, string assunto = "", IEnumerable<string>? arquivos = null,
        string para = "", CancellationToken ct = default, string cco = "")
    {
        ct.ThrowIfCancellationRequested();
        var mensagem = new MensagemEmEdicao(Encontrar(contaId)) { Assunto = assunto, Para = para, Cco = cco };
        var espaco = Registrar(mensagem);
        await AbrirJanelaAsync(espaco, ct);
        if (espaco.Painel == null) return;
        if (assunto.Length > 0 || para.Length > 0 || cco.Length > 0) espaco.Sessao.Alterar();
        if (arquivos != null) await espaco.Painel.AnexarAsync(arquivos.ToList(), false);
    }

    internal async Task ResponderAsync(string contaId, Chave origem, MimeMessage mensagem, bool todos = false,
        bool encaminhar = false, CancellationToken ct = default)
    {
        using (mensagem)
        {
            if (origem.ContaId != contaId) throw new AvisoComposicao("A mensagem pertence a outra conta.");
            var modo = encaminhar ? ModoEscrita.Encaminhar : todos ? ModoEscrita.Todos : ModoEscrita.Resposta;
            await navegacao.WaitAsync(ct);
            try
            {
                var espaco = await ProcurarAsync(origem, modo, ct) ??
                    await CarregarAsync(contaId, origem, mensagem, modo, null, ct);
                await AbrirJanelaAsync(espaco, ct);
            }
            finally { navegacao.Release(); }
        }
    }

    internal async Task RevisarConviteAsync(RespostaConvite resposta, CancellationToken ct)
    {
        var mensagem = new MensagemEmEdicao(Encontrar(resposta.ContaId))
        {
            Assunto = resposta.Assunto, Para = resposta.Para, Corpo = new(resposta.Texto)
        };
        try
        {
            mensagem.EscolherIdentidade(resposta.De);
            using var arquivo = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(resposta.Ics), false);
            mensagem.Arquivos.Add(await ArquivoDaMensagem.CopiarAsync(servicos.Cofre, arquivo, "resposta.ics",
                "text/calendar; charset=UTF-8; method=REPLY", null, null, ct));
        }
        catch { mensagem.Dispose(); throw; }
        var espaco = Registrar(mensagem);
        await AbrirJanelaAsync(espaco, ct);
        espaco.Sessao.Alterar();
    }

    internal async Task<FrameworkElement> EmLinhaAsync(string contaId, Chave origem, MimeMessage mensagem,
        bool todos = false, CancellationToken ct = default)
    {
        using (mensagem)
        {
            if (origem.ContaId != contaId) throw new AvisoComposicao("A mensagem pertence a outra conta.");
            await navegacao.WaitAsync(ct);
            try
            {
                var modo = todos ? ModoEscrita.Todos : ModoEscrita.Resposta;
                var espaco = await ProcurarAsync(origem, modo, ct) ??
                    await CarregarAsync(contaId, origem, mensagem, modo, null, ct);
                return await MostrarEmLinhaAsync(espaco, ct);
            }
            finally { navegacao.Release(); }
        }
    }

    internal async Task<FrameworkElement?> RetomarEmLinhaAsync(Chave origem, bool todos = false, CancellationToken ct = default)
    {
        await navegacao.WaitAsync(ct);
        try
        {
            var espaco = await ProcurarAsync(origem, todos ? ModoEscrita.Todos : ModoEscrita.Resposta, ct);
            return espaco != null ? await MostrarEmLinhaAsync(espaco, ct) : null;
        }
        finally { navegacao.Release(); }
    }

    internal async Task EditarAsync(string contaId, Chave origem, MimeMessage mensagem, CancellationToken ct = default)
    {
        using (mensagem)
        {
            await navegacao.WaitAsync(ct);
            try
            {
                if (origem.ContaId != contaId) throw new AvisoComposicao("O rascunho pertence a outra conta.");
                var aberto = abertos.Values.FirstOrDefault(e => e.Sessao.Edicao.Rascunho == origem);
                if (aberto != null || mensagem.MessageId != null && abertos.TryGetValue((contaId, mensagem.MessageId), out aberto))
                {
                    if (aberto.Sessao.Edicao.Rascunho != origem || !string.IsNullOrEmpty(mensagem.MessageId) &&
                        aberto.Sessao.Edicao.Id != mensagem.MessageId)
                        throw new AvisoComposicao("Há outra revisão aberta. Confira a pasta Rascunhos.");
                    await AbrirJanelaAsync(aberto, ct);
                    return;
                }
                var vinculo = await indice.RevisaoAsync(origem, mensagem.MessageId, ct);
                var espaco = vinculo is { Pendente: true } ? await RestaurarAsync(vinculo, ct) :
                    await CarregarAsync(contaId, origem, mensagem, ModoEscrita.Rascunho, vinculo, ct);
                await AbrirJanelaAsync(espaco, ct);
            }
            finally { navegacao.Release(); }
        }
    }

    internal async Task UsarModeloAsync(string contaId, MimeMessage mensagem, CancellationToken ct = default)
    {
        using (mensagem)
        {
            var espaco = await CarregarAsync(contaId, null, mensagem, ModoEscrita.Modelo, null, ct);
            await AbrirJanelaAsync(espaco, ct);
            espaco.Sessao.Alterar();
        }
    }

    Espaco Registrar(MensagemEmEdicao edicao, bool pendente = false)
    {
        bool nova = edicao.Modo != ModoEscrita.Rascunho && !pendente && edicao.Rascunho == null;
        edicao.AplicarSeguranca(servicos.SegurancaIdentidade?.Invoke(edicao.Conta.Id, edicao.Identidade.Endereco), nova);
        if (nova && edicao.Modo != ModoEscrita.Modelo)
            edicao.AplicarVinculo(servicos.Vinculo?.Invoke(edicao.Conta.Id, edicao.Identidade.Endereco));
        var espaco = new Espaco(new(servicos, edicao, pendente)) { AplicarAssinatura = nova && edicao.Modo != ModoEscrita.Modelo };
        if (!abertos.TryAdd((edicao.Conta.Id, edicao.Id), espaco))
        {
            espaco.Sessao.Dispose();
            throw new AvisoComposicao("Esta mensagem já está aberta.");
        }
        return espaco;
    }

    async Task<Espaco> CarregarAsync(string contaId, Chave? origem, MimeMessage mensagem, ModoEscrita modo,
        VinculoDeEdicao? vinculo, CancellationToken ct)
    {
        var conta = Encontrar(contaId);
        if (origem != null && origem.Value.ContaId != contaId) throw new AvisoComposicao("A mensagem pertence a outra conta.");
        if (modo == ModoEscrita.Rascunho && mensagem.MessageId != null && servicos.BloquearReenvioAsync != null &&
            await servicos.BloquearReenvioAsync(contaId, mensagem.MessageId, ct))
            throw new AvisoComposicao("O envio deste rascunho já foi iniciado. Consulte Enviados e as pendências.");
        bool cifradaPgp = mensagem.Body?.ContentType.IsMimeType("multipart", "encrypted") == true;
        bool cifradaSmime = false;
        if (SegurancaMime.OpenPgp(mensagem))
            await OpenPgpMime.AbrirAsync(servicos.Cofre, contaId, mensagem,
                (pedido, token) => AutorizacaoOpenPgp.PedirAsync(principal.Content.XamlRoot, pedido, token), ct);
        else if (cifradaPgp) throw new AvisoComposicao("Este formato de criptografia não é compatível com a edição.");
        else if (SegurancaMime.Protegida(mensagem)) cifradaSmime = await SegurancaMime.AbrirParaEdicaoAsync(mensagem, ct);
        var edicao = await Task.Run(() => MensagemEmEdicao.CarregarAsync(servicos.Cofre, conta, origem, mensagem, modo, ct, cifradaSmime), ct);
        try
        {
            if (cifradaPgp) edicao.PreservarSigiloOpenPgp();
            if (vinculo != null) edicao.RetomarVinculo(vinculo.Origem, vinculo.Modo);
            if (vinculo?.Agendado != null)
            {
                // Um reinício invalida a autorização de agendamento, inclusive se o horário ainda não chegou.
                await indice.GuardarAsync(vinculo with { Agendado = null }, ct);
                servicos.Avisar("Revise o rascunho agendado. O Editor foi reiniciado e não fará o envio automaticamente.");
            }
            ct.ThrowIfCancellationRequested();
            return Registrar(edicao, vinculo?.Pendente == true);
        }
        catch { edicao.Dispose(); throw; }
    }

    async Task<Espaco?> ProcurarAsync(Chave origem, ModoEscrita modo, CancellationToken ct)
    {
        _ = Encontrar(origem.ContaId);
        var aberto = abertos.Values.FirstOrDefault(e => e.Sessao.Edicao.Origem == origem && e.Sessao.Edicao.Modo == modo);
        if (aberto != null) return aberto;
        var vinculo = (await indice.ListarAsync(origem.ContaId, ct)).FirstOrDefault(v => v.Origem == origem && v.Modo == modo);
        if (vinculo == null) return null;
        if (servicos.BloquearReenvioAsync != null && await servicos.BloquearReenvioAsync(vinculo.ContaId, vinculo.Id, ct))
        {
            if (!vinculo.Pendente) await indice.RemoverAsync(vinculo.ContaId, vinculo.Id, ct);
            return null;
        }
        return await RestaurarAsync(vinculo, ct);
    }

    async Task<Espaco> RestaurarAsync(VinculoDeEdicao vinculo, CancellationToken ct)
    {
        if (abertos.TryGetValue((vinculo.ContaId, vinculo.Id), out var existente)) return existente;
        using var mensagem = vinculo.Pendente ? await servicos.RecuperarAsync(vinculo.ContaId, vinculo.Id, ct) :
            servicos.AbrirRascunhoAsync != null && vinculo.Rascunho is { } chave ? await servicos.AbrirRascunhoAsync(chave, ct) : null;
        if (mensagem == null || mensagem.MessageId != vinculo.Id)
            throw new AvisoComposicao("O rascunho vinculado não está disponível. Confira a pasta Rascunhos antes de continuar.");
        return await CarregarAsync(vinculo.ContaId, vinculo.Rascunho, mensagem, ModoEscrita.Rascunho, vinculo, ct);
    }

    async Task<PainelDeEscrita> CriarPainelAsync(Espaco espaco, bool emLinha, CancellationToken ct)
    {
        if (espaco.AplicarAssinatura)
        {
            var edicao = espaco.Sessao.Edicao;
            var vinculo = servicos.Vinculo?.Invoke(edicao.Conta.Id, edicao.Identidade.Endereco);
            await edicao.SelecionarRemetenteAsync(servicos.Cofre, edicao.Identidade, vinculo, ct);
            espaco.AplicarAssinatura = false;
        }
        var preferencias = await PreferenciasDeEscrita.LerAsync(servicos.Cofre, espaco.Sessao.Edicao.Conta.Id, ct);
        ct.ThrowIfCancellationRequested();
        var painel = new PainelDeEscrita(this, espaco.Sessao, emLinha, preferencias);
        try
        {
            await painel.PreencherAsync(ct, (principal.Content as FrameworkElement)?.ActualTheme ?? ElementTheme.Default);
            return painel;
        }
        catch { painel.Desconectar(); throw; }
    }

    async Task<FrameworkElement> MostrarEmLinhaAsync(Espaco espaco, CancellationToken ct)
    {
        if (linha == espaco && espaco.Suporte != null) return espaco.Suporte;
        await RecolherAtualAsync();
        if (espaco.Janela != null)
        {
            espaco.RetomarRodape = true;
            var continuar = new Button { Content = "Continuar na janela de escrita" };
            IconeDeAcao.SetGlifo(continuar, Glifos.AbrirEmOutraJanela);
            continuar.Click += (_, _) => espaco.Janela?.Activate();
            return continuar;
        }
        try
        {
            var painel = await CriarPainelAsync(espaco, true, ct);
            painel.LimitarAltura(alturaResposta);
            espaco.Painel = painel;
            espaco.Suporte = new Border { Child = painel, HorizontalAlignment = HorizontalAlignment.Stretch };
            linha = espaco;
            return espaco.Suporte;
        }
        catch
        {
            if (!espaco.Sessao.Alterada || espaco.Sessao.Protegida) Encerrar(espaco);
            throw;
        }
    }

    internal async Task RecolherEmLinhaAsync()
    {
        await navegacao.WaitAsync();
        try { await RecolherAtualAsync(); }
        finally { navegacao.Release(); }
    }

    async Task RecolherAtualAsync()
    {
        if (linha is not { } espaco) return;
        linha = null;
        if (espaco.Suporte != null) espaco.Suporte.Child = null;
        if (espaco.Painel?.Ocupado == true)
        {
            // O progresso, o cancelamento e a resposta ficam acessíveis após sair do módulo.
            await AbrirJanelaAsync(espaco, CancellationToken.None);
            return;
        }
        var sessao = espaco.Sessao;
        if (sessao.Alterada && !sessao.Bloqueada && !await sessao.SalvarAsync())
        {
            servicos.Avisar(sessao.Situacao);
            if (!sessao.Protegida)
            {
                // Não liberar a única versão existente quando disco e rede falharam.
                await AbrirJanelaAsync(espaco, CancellationToken.None);
                return;
            }
        }
        Encerrar(espaco);
    }

    internal async Task ExpandirAsync(SessaoDeEscrita sessao)
    {
        await navegacao.WaitAsync();
        try
        {
            if (abertos.TryGetValue(ChaveDaSessao(sessao), out var espaco))
                await AbrirJanelaAsync(espaco, CancellationToken.None);
        }
        finally { navegacao.Release(); }
    }

    // O seletor da conta e os comandos do rascunho fazem parte do título da janela.
    static void AcompanharBarraDeEscrita(Window janela, PainelDeEscrita painel)
    {
        painel.IntegrarTitulo(janela);
        var barra = AppWindowTitleBar.IsCustomizationSupported() ? janela.AppWindow.TitleBar : null;
        var acesso = new Windows.UI.ViewManagement.AccessibilitySettings();
        var cores = new Windows.UI.ViewManagement.UISettings();
        var fila = painel.DispatcherQueue;
        bool encerrada = false;
        void Atualizar()
        {
            if (encerrada) return;
            // O material pertence à janela. Alto contraste e efeitos desativados
            // usam os pincéis sólidos do tema, inclusive se mudarem durante a escrita.
            bool usar = Movimento.TransparenciaPermitida && Microsoft.UI.Composition.SystemBackdrops.DesktopAcrylicController.IsSupported();
            try
            {
                if (usar && janela.SystemBackdrop == null)
                    janela.SystemBackdrop = new Microsoft.UI.Xaml.Media.DesktopAcrylicBackdrop();
                if (!usar && janela.SystemBackdrop != null) janela.SystemBackdrop = null;
            }
            catch (System.Runtime.InteropServices.COMException) { usar = false; }
            painel.MaterialDeEscrita(usar && janela.SystemBackdrop != null, acesso.HighContrast);
            if (barra == null) return;
            var tema = acesso.HighContrast ? TitleBarTheme.Legacy :
                painel.ActualTheme == ElementTheme.Dark ? TitleBarTheme.Dark : TitleBarTheme.Light;
            if (barra.PreferredTheme != tema) barra.PreferredTheme = tema;
            barra.ButtonBackgroundColor = barra.ButtonInactiveBackgroundColor =
                acesso.HighContrast ? null : Microsoft.UI.Colors.Transparent;
        }
        void Tema(FrameworkElement _, object evento) => Atualizar();
        void Contraste(Windows.UI.ViewManagement.UISettings _, object evento) => fila.TryEnqueue(Atualizar);
        Atualizar();
        painel.ActualThemeChanged += Tema;
        try { cores.ColorValuesChanged += Contraste; cores.AdvancedEffectsEnabledChanged += Contraste; }
        catch (System.Runtime.InteropServices.COMException) { }
        janela.Closed += (_, _) =>
        {
            encerrada = true;
            painel.ActualThemeChanged -= Tema;
            try { cores.ColorValuesChanged -= Contraste; cores.AdvancedEffectsEnabledChanged -= Contraste; }
            catch (System.Runtime.InteropServices.COMException) { }
        };
    }

    async Task AbrirJanelaAsync(Espaco espaco, CancellationToken ct)
    {
        if (espaco.Janela is { } atual) { atual.Activate(); return; }
        try
        {
            var painel = espaco.Painel ?? await CriarPainelAsync(espaco, false, ct);
            var janela = new Window { Title = "Escrever e-mail — Editor de Relatórios PMVNI" };
            espaco.Janela = janela;
            MainWindow.AplicarIconeDaJanela(janela);
            espaco.Painel = painel;
            if (espaco.Suporte != null) espaco.Suporte.Child = null;
            espaco.Suporte = null;
            bool expandiu = linha == espaco;
            if (expandiu) linha = null;
            painel.ModoJanela();
            if (principal.Content is FrameworkElement dono)
            {
                painel.RequestedTheme = dono.ActualTheme;
                void Tema(FrameworkElement origem, object _) => painel.RequestedTheme = origem.ActualTheme;
                dono.ActualThemeChanged += Tema;
                janela.Closed += (_, _) => dono.ActualThemeChanged -= Tema;
            }
            janela.Content = painel;
            AcompanharBarraDeEscrita(janela, painel);
            Baloes.Instalar(janela);
            var tela = DisplayArea.GetFromWindowId(principal.AppWindow.Id, DisplayAreaFallback.Primary).WorkArea;
            var escala = (principal.Content as FrameworkElement)?.XamlRoot?.RasterizationScale ?? 1;
            int w = Math.Min(tela.Width, (int)Math.Round(850 * escala));
            int h = Math.Min(tela.Height, (int)Math.Round(720 * escala));
            janela.AppWindow.MoveAndResize(new RectInt32(tela.X + (tela.Width - w) / 2, tela.Y + (tela.Height - h) / 2, w, h));
            janela.AppWindow.Closing += (origem, args) =>
            {
                if (espaco.Sessao.Encerrada) return;
                args.Cancel = true;
                _ = FecharAsync(espaco.Sessao);
            };
            janela.Activate();
            painel.Focar();
            if (expandiu && espaco.Sessao.Edicao.Origem is { } origem) RespostaLiberada?.Invoke(origem);
        }
        catch
        {
            if (!espaco.Sessao.Alterada || espaco.Sessao.Protegida) Encerrar(espaco);
            throw;
        }
    }

    internal async Task<bool> FecharAsync(SessaoDeEscrita sessao, bool concluida = false)
    {
        if (!abertos.TryGetValue(ChaveDaSessao(sessao), out var espaco)) return true;
        if (espaco.Fechando) return false;
        espaco.Fechando = true;
        try
        {
            if (!concluida && espaco.Painel != null && !await espaco.Painel.PodeFecharAsync()) return false;
            Encerrar(espaco);
            return true;
        }
        catch (Exception)
        {
            servicos.Avisar("Não foi possível encerrar a edição. Confira o rascunho antes de fechar.");
            return false;
        }
        finally { espaco.Fechando = false; }
    }

    void Encerrar(Espaco espaco)
    {
        var restaurar = linha == espaco || espaco.RetomarRodape ? espaco.Sessao.Edicao.Origem : null;
        if (linha == espaco) linha = null;
        abertos.Remove(ChaveDaSessao(espaco.Sessao));
        if (espaco.Suporte != null) espaco.Suporte.Child = null;
        espaco.Painel?.Desconectar();
        espaco.Painel = null;
        espaco.Sessao.Dispose();
        espaco.Janela?.Close();
        espaco.Janela = null;
        if (restaurar is { } origem) RespostaLiberada?.Invoke(origem);
    }

    internal async Task<bool> PrepararSaidaAsync()
    {
        await navegacao.WaitAsync();
        try
        {
            foreach (var espaco in abertos.Values.ToList())
            {
                espaco.Janela?.Activate();
                if (!await FecharAsync(espaco.Sessao)) return false;
            }
            return true;
        }
        finally { navegacao.Release(); }
    }

    internal async Task AvisarPendenciasAsync(CancellationToken ct = default)
    {
        int pendentes = 0;
        foreach (var conta in servicos.Contas())
            pendentes += (await indice.ListarAsync(conta.Id, ct)).Count(v => v.Pendente || v.Agendado != null);
        if (pendentes > 0)
            servicos.Avisar("Há rascunhos pendentes ou agendados para revisar em E-mail. Nenhum será enviado automaticamente.");
    }

    internal async Task ExibirPendenciasAsync(string contaId, CancellationToken ct = default)
    {
        var dados = (await indice.ListarAsync(contaId, ct)).Where(v => v.Pendente || v.Agendado != null).ToArray();
        if (dados.Length == 0) { servicos.Avisar("Esta conta não tem rascunhos pendentes."); return; }
        var lista = new ListView { SelectionMode = ListViewSelectionMode.Single, MaxHeight = 360 };
        foreach (var vinculo in dados)
            lista.Items.Add(vinculo.Agendado is { } data ? $"Agendado para {data.LocalDateTime:g} · revisar" :
                $"Pendente desde {vinculo.Data.LocalDateTime:g} · {vinculo.Modo}");
        lista.SelectedIndex = 0;
        var dialogo = new ContentDialog
        {
            XamlRoot = principal.Content.XamlRoot,
            RequestedTheme = ((FrameworkElement)principal.Content).ActualTheme,
            Title = "Rascunhos para revisar",
            Content = lista, PrimaryButtonText = "Abrir", CloseButtonText = "Voltar"
        };
        VisualDialogos.Preparar(dialogo, Glifos.Pendente);
        if (await dialogo.ShowAsync() != ContentDialogResult.Primary || lista.SelectedIndex < 0) return;
        await navegacao.WaitAsync(ct);
        try
        {
            var escolhido = dados[lista.SelectedIndex];
            var atual = (await indice.ListarAsync(contaId, ct)).FirstOrDefault(v => v.Id == escolhido.Id);
            if (atual == null || !atual.Pendente && atual.Agendado == null)
                throw new AvisoComposicao("Esta pendência já foi atualizada. Confira a pasta Rascunhos.");
            await AbrirJanelaAsync(await RestaurarAsync(atual, ct), ct);
        }
        finally { navegacao.Release(); }
    }
}
