using System.Collections.Concurrent;
using System.Threading.Channels;
using MimeKit;

namespace Pmvni.Correio;

internal sealed class CorreioEmUsoException() : InvalidOperationException(
    "O E-mail já está ativo em outra janela do Editor. Use essa janela ou feche-a para continuar aqui.");

/// <summary>Uma sessão por conta ativa. Não retém corpos, abas nem objetos WinUI. Pode continuar
/// contando mensagens quando o painel está descarregado.</summary>
public sealed partial class CentralCorreio : IAsyncDisposable
{
    readonly Func<Conta, Func<bool, CancellationToken, Task<string>>, ICorreioRemoto> fabrica;
    readonly ConcurrentDictionary<string, ICorreioRemoto> sessoes = new();
    sealed record CicloConta(ICorreioRemoto Remoto, CancellationTokenSource Fim, SemaphoreSlim Credencial)
    {
        internal Task Trabalho { get; set; } = Task.CompletedTask;
        internal SemaphoreSlim Catalogo { get; } = new(1, 1);
        internal long UltimaConsultaEtiquetas;
        internal Channel<bool> AtualizarEtiquetas { get; } = Channel.CreateBounded<bool>(1);
        internal Channel<bool> ReverProcessos { get; } = Channel.CreateBounded<bool>(1);
    }
    readonly ConcurrentDictionary<string, CicloConta> ciclos = new();
    readonly ConcurrentDictionary<string, AvisoCaixa> estados = new();
    readonly SemaphoreSlim gravacao = new(1, 1), atualizar = new(1, 1), notificacoes = new(1, 1);
    readonly CancellationTokenSource vida = new();
    readonly Lock encerrando = new();
    readonly Microsoft.Win32.SafeHandles.SafeFileHandle uso;
    Task? encerramento;
    volatile bool carregada;
    const string Configuracao = "preferencias/1", Avisos = "avisos/1";
    volatile Preferencias preferencias = new();
    public Preferencias Opcoes => preferencias;
    public CofreCorreio Cofre { get; }
    internal Func<Conta, Transporte.Renovacao, CancellationToken, Task<Autorizacao>> Renovar { get; init; }
        = Transporte.OAuthCorreio.RenovarAsync;
    public Entrega Entrega { get; }
    public event Action<EstadoCaixa>? EstadoAlterado;
    public event Action<Chegada>? Chegou;
    public event Action<string>? Aviso;
    public IEnumerable<ICorreioRemoto> Ativas => sessoes.Values;
    public int? NaoLidas
    {
        get
        {
            var ativas = sessoes.Keys;
            if (ativas.Count == 0) return null;
            long total = 0;
            foreach (var id in ativas)
            {
                if (!estados.TryGetValue(id, out var a) || !a.Online || a.NaoLidas is not int n) return null;
                total += Math.Max(n, 0);
            }
            return (int)Math.Min(total, int.MaxValue);
        }
    }

    internal AvisoCaixa? AvisoAtual(string contaId) =>
        Ativa(contaId) && estados.TryGetValue(contaId, out var aviso) ? aviso : null;
    public EstadoCaixa? EstadoAtual(string contaId) => AvisoAtual(contaId) is { } aviso
        ? new(contaId, aviso, NaoLidas) : null;
    public ICorreioRemoto Sessao(string id) => sessoes.TryGetValue(id, out var sessao)
        ? sessao : throw new InvalidOperationException("Autentique a conta nos ajustes de E-mail.");
    public bool Ativa(string contaId) => sessoes.ContainsKey(contaId);

    /// <summary>Uma associação anterior nunca autoriza usar a credencial atual em outro SMTP
    /// ou selecionar automaticamente outra pasta da caixa.</summary>
    public void ConferirIdentidade(Conta conta, string remetente, FuncaoPasta pasta)
    {
        if (!conta.Minha(remetente))
            throw new InvalidOperationException("Selecione uma identidade da conta atual.");
        var vinculos = Opcoes.VinculosIdentidades.Where(v => v.ContaId == conta.Id &&
            v.Endereco.Equals(remetente, StringComparison.OrdinalIgnoreCase));
        foreach (var vinculo in vinculos)
        {
            if (pasta == FuncaoPasta.Enviados && vinculo.RevisarSmtp)
                throw new InvalidOperationException("O SMTP anterior não foi identificado. Confirme o servidor em Identidades.");
            if (vinculo.RevisarPastas.Contains(pasta))
                throw new InvalidOperationException($"A pasta anterior de {pasta} não foi identificada. Confira o destino em Identidades.");
            if (pasta == FuncaoPasta.Enviados && vinculo.Smtp is { } smtp &&
                (!smtp.Host.Equals(conta.Smtp.Host, StringComparison.OrdinalIgnoreCase) || smtp.Porta != conta.Smtp.Porta ||
                 smtp.Usuario != conta.Smtp.Usuario || smtp.Tls != conta.Smtp.Tls || smtp.Autenticacao != conta.Smtp.Autenticacao))
                throw new InvalidOperationException("Esta identidade usava outro SMTP. Revise o vínculo em Identidades antes de enviar.");
            if (vinculo.Pastas.TryGetValue(pasta, out var anterior) && conta.Pastas.GetValueOrDefault(pasta) != anterior)
                throw new InvalidOperationException($"Esta identidade usava outra pasta de {pasta}. Revise o vínculo em Identidades.");
        }
    }

    public CentralCorreio(CofreCorreio cofre, Func<Conta, Func<bool, CancellationToken, Task<string>>, ICorreioRemoto> fabrica)
    {
        // O Editor admite janelas independentes. A sessão de entrega, o cofre e os
        // avisos pertencem a um só processo por perfil. A mera presença do arquivo
        // vazio não bloqueia o próximo arranque após uma queda.
        try
        {
            uso = File.OpenHandle(Path.Combine(cofre.DiretorioPrivado, "sessao.lock"),
                FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        }
        catch (IOException e) when ((e.HResult & 0xffff) is 32 or 33)
        {
            throw new CorreioEmUsoException();
        }
        Cofre = cofre;
        this.fabrica = fabrica;
        Entrega = new(cofre, Sessao, ConferirIdentidade);
        Entrega.Aviso += Informar;
        Entrega.Arquivada += m =>
        {
            if (ciclos.TryGetValue(m.Chave.ContaId, out var ciclo)) ciclo.ReverProcessos.Writer.TryWrite(false);
        };
    }

    void Informar(string mensagem) => Aviso?.Invoke(mensagem);
    void ExigirAberta() => ObjectDisposedException.ThrowIf(vida.IsCancellationRequested, this);

    // Ler o estado inicial uma única vez, inclusive se a primeira operação for salvar uma conta.
    // O bloqueio de gravação também protege o primeiro carregamento contra edições concorrentes.
    async Task LerConfiguracaoAsync(CancellationToken ct)
    {
        if (carregada) return;
        var dados = await Cofre.LerAsync<Preferencias>(Configuracao, ct).ConfigureAwait(false) ?? preferencias;
        if (dados.Versao != 1) throw new InvalidDataException("Esta configuração exige uma versão mais recente.");
        preferencias = dados;
        carregada = true;
    }

    internal async Task CarregarAsync(CancellationToken ct)
    {
        ExigirAberta();
        if (carregada) return;
        await gravacao.WaitAsync(ct).ConfigureAwait(false);
        try { await LerConfiguracaoAsync(ct).ConfigureAwait(false); }
        finally { gravacao.Release(); }
    }

    public async Task IniciarAsync(CancellationToken ct)
    {
        await atualizar.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            await CarregarAsync(ct).ConfigureAwait(false);
            IniciarLembretes();
            foreach (var conta in Opcoes.Contas.Where(c => c.Ativa && !Ativa(c.Id)))
            {
                ct.ThrowIfCancellationRequested();
                ExigirAberta();
                try { Iniciar(Preparar(conta)); }
                catch (Exception) { Informar($"Confira a configuração de {conta.Endereco}."); }
            }
        }
        finally { atualizar.Release(); }
    }

    public async Task AlterarAsync(Func<Preferencias, Preferencias> alterar, CancellationToken ct = default)
    {
        bool mudouFiltro;
        await gravacao.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            ExigirAberta();
            await LerConfiguracaoAsync(ct).ConfigureAwait(false);
            var nova = alterar(preferencias);
            if (ReferenceEquals(nova, preferencias)) return;
            mudouFiltro = nova.AcompanhamentoAutomatico != preferencias.AcompanhamentoAutomatico ||
                !nova.AnalistasDosProcessos.SequenceEqual(preferencias.AnalistasDosProcessos);
            if (mudouFiltro) nova = AtualizarFiltros(preferencias, nova);
            await Cofre.GravarAsync(Configuracao, nova, ct).ConfigureAwait(false);
            var reverPrazos = preferencias.Conversas != nova.Conversas || preferencias.Contas != nova.Contas;
            var publicar = preferencias.EdicoesEtiquetas != nova.EdicoesEtiquetas;
            preferencias = nova;
            if (publicar)
                foreach (var id in nova.EdicoesEtiquetas.Select(e => e.ContaId).Distinct()) SolicitarCatalogo(id);
            if (reverPrazos) reagendar.Writer.TryWrite(true);
        }
        finally { gravacao.Release(); }
        if (mudouFiltro)
        {
            foreach (var ciclo in ciclos.Values) ciclo.ReverProcessos.Writer.TryWrite(true);
            AcompanhamentoAlterado?.Invoke([]);
        }
    }

    static string Segredo(Conta c) => "auth/" + Conversas.ChaveLocal(c.Id,
        $"{c.Imap.Host}/{c.Imap.Porta}/{c.Imap.Usuario}/{c.Smtp.Host}/{c.Smtp.Porta}/{c.Smtp.Usuario}");

    public Task SalvarContaAsync(Conta conta, Autorizacao? autenticacao, CancellationToken ct) =>
        AtualizarContaAsync(conta, autenticacao, false, ct);

    public Task EsquecerCredencialAsync(Conta conta, CancellationToken ct) =>
        AtualizarContaAsync(conta, null, true, ct);

    async Task AtualizarContaAsync(Conta conta, Autorizacao? autenticacao, bool esquecer, CancellationToken ct)
    {
        await atualizar.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            await CarregarAsync(ct).ConfigureAwait(false);
            var antiga = Opcoes.Contas.SingleOrDefault(c => c.Id == conta.Id);
            if (antiga != null && (!antiga.Endereco.Equals(conta.Endereco, StringComparison.OrdinalIgnoreCase) ||
                !antiga.Imap.Host.Equals(conta.Imap.Host, StringComparison.OrdinalIgnoreCase) ||
                antiga.Imap.Usuario != conta.Imap.Usuario))
                throw new InvalidOperationException("Use Adicionar conta para trocar a caixa de correio e preservar os vínculos.");
            if (esquecer)
            {
                if (antiga == null) return;
                conta = antiga with { Ativa = false };
            }
            bool mudouServidor = antiga == null || antiga.Imap != conta.Imap || antiga.Smtp != conta.Smtp;
            var chave = Segredo(conta);
            if (autenticacao != null && (string.IsNullOrEmpty(autenticacao.Imap) || string.IsNullOrEmpty(autenticacao.Smtp)) ||
                conta.Ativa && autenticacao == null && (mudouServidor || !Cofre.Existe(chave)))
                throw new InvalidOperationException("Autentique a conta.");

            // Validar a nova configuração antes de parar a sessão anterior. A fábrica não abre rede.
            var candidata = conta.Ativa ? Preparar(conta) : null;
            bool reiniciar = Ativa(conta.Id);
            Autorizacao? anterior = null;
            bool gravou = false;
            try
            {
                // A barreira inclui renovações iniciadas pelo SMTP, mesmo fora do monitor da Entrada.
                await DesconectarAsync(conta.Id).ConfigureAwait(false);
                ct.ThrowIfCancellationRequested();
                if (autenticacao != null)
                {
                    anterior = await Cofre.LerAsync<Autorizacao>(chave, ct).ConfigureAwait(false);
                    await Cofre.GravarAsync(chave, autenticacao, ct).ConfigureAwait(false);
                    gravou = true;
                }
                await AlterarAsync(p =>
                {
                    if (!ReferenceEquals(p.Contas.SingleOrDefault(c => c.Id == conta.Id), antiga))
                        throw new InvalidOperationException("A configuração da conta mudou. Confira os dados e tente novamente.");
                    // O titular pode escolher senha de app ao reconectar uma conta importada do Gmail.
                    // Só acompanhar o método confirmado para o mesmo servidor e o mesmo usuário.
                    var vinculos = p.VinculosIdentidades;
                    if (antiga != null && autenticacao != null && Transporte.OAuthCorreio.Google(conta) &&
                        antiga.Smtp.Autenticacao != conta.Smtp.Autenticacao &&
                        antiga.Smtp with { Autenticacao = conta.Smtp.Autenticacao } == conta.Smtp &&
                        antiga.Imap with { Autenticacao = conta.Imap.Autenticacao } == conta.Imap)
                        vinculos = vinculos.Select(v => v.ContaId == conta.Id && !v.RevisarSmtp && v.Smtp == antiga.Smtp
                            ? v with { Smtp = conta.Smtp } : v).ToArray();
                    return p with
                    {
                        Contas = antiga == null ? [.. p.Contas, conta] :
                            p.Contas.Select(c => c.Id == conta.Id ? conta : c).ToArray(),
                        VinculosIdentidades = vinculos
                    };
                }, ct).ConfigureAwait(false);
            }
            catch
            {
                if (candidata != null) await EncerrarCicloAsync(candidata).ConfigureAwait(false);
                if (gravou)
                {
                    if (anterior == null) Cofre.Apagar(chave);
                    else await Cofre.GravarAsync(chave, anterior, CancellationToken.None).ConfigureAwait(false);
                }
                if (reiniciar && !vida.IsCancellationRequested && !Ativa(conta.Id) &&
                    Opcoes.Contas.SingleOrDefault(c => c.Id == conta.Id) is { Ativa: true } restaurada)
                    Iniciar(Preparar(restaurada));
                throw;
            }
            if (candidata != null) Iniciar(candidata);
            if (antiga != null && (esquecer || Segredo(antiga) != chave || mudouServidor && autenticacao == null))
                Cofre.Apagar(Segredo(antiga));
        }
        finally { atualizar.Release(); }
    }

    CicloConta Preparar(Conta conta)
    {
        ExigirAberta();
        var fim = CancellationTokenSource.CreateLinkedTokenSource(vida.Token);
        var vigente = fim.Token;
        var renovar = new SemaphoreSlim(1, 1);
        async Task<string> PedirAsync(bool smtp, CancellationToken ct)
        {
            vigente.ThrowIfCancellationRequested();
            using var operacao = CancellationTokenSource.CreateLinkedTokenSource(vigente, ct);
            var token = operacao.Token;
            await renovar.WaitAsync(token).ConfigureAwait(false);
            try
            {
                var autorizacao = await Cofre.LerAsync<Autorizacao>(Segredo(conta), token).ConfigureAwait(false);
                if (autorizacao?.Renovar is { } dados && dados.Vence <= DateTimeOffset.UtcNow.AddMinutes(2))
                {
                    autorizacao = await Renovar(conta, dados, token).ConfigureAwait(false);
                    // Se o provedor já rotacionou o refresh token, persistir a resposta integralmente
                    // antes de liberar a troca de credencial. Nunca devolver o token a uma sessão expirada.
                    await Cofre.GravarAsync(Segredo(conta), autorizacao, CancellationToken.None).ConfigureAwait(false);
                }
                token.ThrowIfCancellationRequested();
                return (smtp ? autorizacao?.Smtp : autorizacao?.Imap) ?? "";
            }
            finally { renovar.Release(); }
        }
        try
        {
            var remoto = fabrica(conta, PedirAsync);
            if (remoto is Transporte.CorreioMailKit correio) correio.ConferirIdentidade = ConferirIdentidade;
            return new(remoto, fim, renovar);
        }
        catch { fim.Cancel(); fim.Dispose(); renovar.Dispose(); throw; }
    }

    void Iniciar(CicloConta ciclo)
    {
        var remoto = ciclo.Remoto;
        var id = remoto.Conta.Id;
        var token = ciclo.Fim.Token;
        ciclos[id] = ciclo;
        sessoes[id] = remoto;
        ciclo.Trabalho = Task.Run(() => Task.WhenAll(MonitorarAsync(remoto, token), RetomarAsync(remoto, token),
            AcompanharEtiquetasAsync(ciclo, token), MonitorarProcessosAsync(ciclo, token)));
    }

    async Task RetomarAsync(ICorreioRemoto remoto, CancellationToken ct)
    {
        var id = remoto.Conta.Id;
        try
        {
            while (!ct.IsCancellationRequested)
            {
                var pendencias = await Entrega.PendentesAsync(id, ct).ConfigureAwait(false);
                foreach (var p in pendencias.Where(p => !p.CopiaConfirmada))
                {
                    try
                    {
                        var resultado = await Entrega.ReconciliarAsync(id, p.Id, false, ct).ConfigureAwait(false);
                        if (resultado.Estado == EstadoEnvio.Concluido) Informar("Cópia em Enviados confirmada.");
                    }
                    catch (Exception) when (!ct.IsCancellationRequested) { Informar("Há envios pendentes de conferência."); }
                }
                await Task.Delay(TimeSpan.FromMinutes(2), ct).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        catch (Exception) { Informar("Confira as pendências da conta antes de reenviar."); }
    }

    async Task MonitorarAsync(ICorreioRemoto remoto, CancellationToken ct)
    {
        string id = remoto.Conta.Id;
        // O monitor serializa os eventos da conta. O selo e a conectividade não
        // podem ficar presos atrás de um FETCH em repetição. Para as chegadas basta
        // uma faixa cumulativa, com a origem da geração e o último UIDNEXT.
        var avisos = Channel.CreateBounded<(uint Validade, uint Inicio, uint Fim)>(new BoundedChannelOptions(1) {
            FullMode = BoundedChannelFullMode.DropOldest, SingleReader = true, SingleWriter = true });
        var controle = new ControleChegadas();
        void Publicar(AvisoCaixa aviso)
        {
            if (ct.IsCancellationRequested) return;
            bool conectou = aviso.Online && estados.GetValueOrDefault(id)?.Online != true;
            estados[id] = aviso;
            if (conectou && ciclos.TryGetValue(id, out var ciclo) && ReferenceEquals(ciclo.Remoto, remoto))
            {
                ciclo.AtualizarEtiquetas.Writer.TryWrite(true);
                ciclo.ReverProcessos.Writer.TryWrite(true);
            }
            if (controle.Registrar(aviso) != null && aviso.ProximoUid is { } fim)
                avisos.Writer.TryWrite((aviso.UidValidity, controle.PrimeiroUid, fim));
            EstadoAlterado?.Invoke(new(id, aviso, NaoLidas));
        }
        async Task ReceberAsync()
        {
            try { await remoto.MonitorarAsync(Publicar, ct).ConfigureAwait(false); }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
            catch (Exception) { Publicar(new(null, 0, null, false)); }
            finally { avisos.Writer.TryComplete(); }
        }
        var receber = ReceberAsync();
        try
        {
            uint validade = 0, primeiro = 0;
            bool Mudou() => estados.TryGetValue(id, out var a) && a.UidValidity != 0 && a.UidValidity != validade;
            await foreach (var (geracao, inicio, fim) in avisos.Reader.ReadAllAsync(ct).ConfigureAwait(false))
            {
                if (geracao != validade) (validade, primeiro) = (geracao, inicio);
                // Só avançar depois de confirmar a faixa. Uma falha de FETCH entre
                // dois avisos IDLE não pode consumir os UIDs recém-chegados.
                int tentativas = 0;
                while (primeiro < fim && !Mudou())
                {
                    FaixaChegadas pagina;
                    try { pagina = await remoto.ChegadasAsync(primeiro, fim, ct).ConfigureAwait(false); }
                    catch (Exception) when (!ct.IsCancellationRequested)
                    {
                        if (tentativas == 0) Informar("Conexão interrompida. Conferindo novas mensagens novamente…");
                        await Task.Delay(TimeSpan.FromSeconds(1 << Math.Min(tentativas++, 5)), ct).ConfigureAwait(false);
                        continue;
                    }
                    tentativas = 0;
                    if (pagina.UidValidity != validade || pagina.ProximoUid <= primeiro || pagina.ProximoUid > fim) break;
                    foreach (var item in pagina.Itens.Where(i => i.Chave.Uid >= primeiro && i.Chave.Uid < pagina.ProximoUid &&
                        i.Chave.ContaId == id && i.Chave.Pasta == "INBOX" && i.Chave.UidValidity == validade).OrderBy(i => i.Chave.Uid))
                    {
                        if (Mudou()) break;
                        try { await ProcessarChegadaAsync(remoto, item, ct).ConfigureAwait(false); }
                        catch (Exception) when (!ct.IsCancellationRequested)
                        {
                            Informar("Uma mensagem nova requer conferência na Entrada. Confira as regras e os avisos.");
                        }
                    }
                    primeiro = pagina.ProximoUid;
                    if (!Mudou()) await LiberarRetornosAsync(remoto, validade, primeiro, ct).ConfigureAwait(false);
                }
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        finally { await receber.ConfigureAwait(false); }
    }

    async Task ProcessarChegadaAsync(ICorreioRemoto remoto, Resumo mensagem, CancellationToken ct)
    {
        if (await RetornoDaOrganizacaoAsync(remoto, mensagem, ct).ConfigureAwait(false)) return;
        var atual = mensagem;
        foreach (var regra in Opcoes.Regras.Where(r => r.Aplicavel(atual)))
        {
            try
            {
                if (Opcoes.ChaveAnteriorSemMarcador(atual.Chave.ContaId, regra.Etiqueta, atual.GmailMessageId.HasValue))
                {
                    Informar("Escolha um marcador do Gmail para a regra " + regra.Nome + ". Nenhuma ação foi aplicada por essa regra.");
                    continue;
                }
                if (regra.Etiqueta != null || regra.MarcarLida)
                    atual = await remoto.AlterarAsync(atual.Chave, new(Lida: regra.MarcarLida ? true : null,
                        Adicionar: regra.Etiqueta != null ? [regra.Etiqueta] : null), ct).ConfigureAwait(false);
                if (!string.IsNullOrWhiteSpace(regra.Pasta) && regra.Pasta != atual.Chave.Pasta)
                {
                    var movida = await remoto.MoverAsync(atual.Chave, regra.Pasta, false, ct).ConfigureAwait(false);
                    try
                    {
                        atual = await Operacoes.ConferirDestinoAsync(remoto, atual, regra.Pasta, movida, ct).ConfigureAwait(false);
                    }
                    catch (Exception) when (!ct.IsCancellationRequested)
                    {
                        Informar("Movimentação sem confirmação. Confira a pasta de destino da regra " + regra.Nome + ".");
                        return;
                    }
                    break;
                }
            }
            catch (Exception) when (!ct.IsCancellationRequested) { Informar("Não foi possível concluir a regra " + regra.Nome + "."); }
        }
        var opcoes = Opcoes;
        PreferenciaConversa? pref = null;
        if (opcoes.Conversas.Length != 0)
        {
            var conversa = Conversas.Agrupar([atual], []).Single();
            pref = opcoes.Configurada(conversa);
            if (pref != null && (pref.EmEspera || pref.Referencia != atual.Chave))
            {
                // Guarde o elo recém-confirmado para In-Reply-To sem References.
                // Não recrie uma preferência removida enquanto a gravação aguardava.
                bool encerrou = false;
                await AlterarAsync(p => p.Configurada(conversa) == null ? p :
                    p.Alterar(conversa, x =>
                    {
                        encerrou = x.EmEspera && !(x.EnvioAutomatico > atual.Data) &&
                            EsperaDeProcesso.Resposta(remoto.Conta, atual);
                        return encerrou ? x with { Aguardando = false, PrazoAutomatico = null } : x;
                    }), ct).ConfigureAwait(false);
                if (encerrou) AcompanhamentoAlterado?.Invoke([]);
                opcoes = Opcoes;
                pref = opcoes.Configurada(conversa);
            }
        }
        var notificar = !atual.Lida && opcoes.Notificar && pref?.Silenciada != true && !(pref?.Adiada > DateTimeOffset.Now);
        var token = notificar ? await RegistrarDestinoAsync(atual.Chave, ct).ConfigureAwait(false) : "";
        Chegou?.Invoke(new(atual, token, opcoes.MostrarPrevia, opcoes.Silenciosa));
    }

    async Task<string> RegistrarDestinoAsync(Chave chave, CancellationToken ct)
    {
        await notificacoes.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            string token = Guid.NewGuid().ToString("N");
            var avisos = await Cofre.LerAsync<DestinoAviso[]>(Avisos, ct).ConfigureAwait(false) ?? [];
            await Cofre.GravarAsync(Avisos, avisos.Where(a => a.Quando > DateTimeOffset.UtcNow.AddDays(-7))
                .TakeLast(127).Append(new(token, chave, DateTimeOffset.UtcNow)).ToArray(), ct).ConfigureAwait(false);
            return token;
        }
        finally { notificacoes.Release(); }
    }

    public async Task<Chave?> ResolverAvisoAsync(string? token, CancellationToken ct)
    {
        if (!Guid.TryParseExact(token, "N", out _)) return null;
        var avisos = await Cofre.LerAsync<DestinoAviso[]>(Avisos, ct).ConfigureAwait(false);
        return avisos?.FirstOrDefault(a => a.Token == token && a.Quando > DateTimeOffset.UtcNow.AddDays(-7))?.Chave;
    }

    public async Task<IReadOnlyList<PastaRemota>> PastasAsync(string contaId, CancellationToken ct)
    {
        var sessao = Sessao(contaId);
        var pastas = await sessao.PastasAsync(ct).ConfigureAwait(false);
        if (!ReferenceEquals(sessao, Sessao(contaId))) throw new OperationCanceledException("A conta mudou.");
        await Cofre.GravarAsync("pastas/" + contaId, pastas, ct).ConfigureAwait(false);
        var atual = Opcoes;
        var novas = atual.ComMarcadores(contaId, pastas);
        if (!ReferenceEquals(atual, novas))
            await AlterarAsync(p => ReferenceEquals(sessao, Sessao(contaId)) ?
                (ReferenceEquals(p, atual) ? novas : p.ComMarcadores(contaId, pastas)) :
                throw new OperationCanceledException("A conta mudou."), ct).ConfigureAwait(false);
        return pastas;
    }

    public async Task<IReadOnlyList<PastaRemota>> PastasConhecidasAsync(string contaId, CancellationToken ct) =>
        await Cofre.LerAsync<PastaRemota[]>("pastas/" + contaId, ct).ConfigureAwait(false) ?? [];

    public async Task<MimeMessage> AbrirOriginalAsync(Chave chave, CancellationToken ct)
    {
        await using var fluxo = Cofre.Temporario();
        await Sessao(chave.ContaId).OriginalAsync(chave, fluxo, ct).ConfigureAwait(false);
        fluxo.Position = 0;
        return await MimeMessage.LoadAsync(fluxo, ct).ConfigureAwait(false);
    }

    public async Task SincronizarContasAsync(CancellationToken ct)
    {
        await atualizar.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            await CarregarAsync(ct).ConfigureAwait(false);
            foreach (var (id, sessao) in sessoes)
                if (!Opcoes.Contas.Any(c => c.Id == id && c.Ativa && c == sessao.Conta))
                    await DesconectarAsync(id).ConfigureAwait(false);
            foreach (var c in Opcoes.Contas.Where(c => c.Ativa && !Ativa(c.Id))) Iniciar(Preparar(c));
        }
        finally { atualizar.Release(); }
    }

    async Task DesconectarAsync(string id)
    {
        sessoes.TryRemove(id, out _);
        try
        {
            if (ciclos.TryRemove(id, out var ciclo)) await EncerrarCicloAsync(ciclo).ConfigureAwait(false);
        }
        finally
        {
            if (estados.TryRemove(id, out _) && !vida.IsCancellationRequested)
                EstadoAlterado?.Invoke(new(id, new(null, 0, null, false), NaoLidas));
        }
    }

    static async Task EncerrarCicloAsync(CicloConta ciclo)
    {
        try
        {
            await ciclo.Fim.CancelAsync().ConfigureAwait(false);
            await ciclo.Remoto.DisposeAsync().ConfigureAwait(false);
            try { await ciclo.Trabalho.ConfigureAwait(false); }
            catch (OperationCanceledException) { }
        }
        finally
        {
            await ciclo.Credencial.WaitAsync().ConfigureAwait(false);
            ciclo.Credencial.Release();
            ciclo.Fim.Dispose();
        }
    }

    public ValueTask DisposeAsync()
    {
        lock (encerrando) return new ValueTask(encerramento ??= EncerrarAsync());
    }

    async Task EncerrarAsync()
    {
        using (uso) await FinalizarSessoesAsync().ConfigureAwait(false);
    }

    async Task FinalizarSessoesAsync()
    {
        await vida.CancelAsync().ConfigureAwait(false);
        if (lembretes != null) await lembretes.ConfigureAwait(false);
        await atualizar.WaitAsync().ConfigureAwait(false);
        try
        {
            await Task.WhenAll(ciclos.Keys.Select(DesconectarAsync)).ConfigureAwait(false);
            await gravacao.WaitAsync().ConfigureAwait(false);
            gravacao.Release();
        }
        finally { vida.Dispose(); atualizar.Release(); }
    }
}
