using MimeKit;

namespace Pmvni.Correio.Composicao;

internal enum LocalDoRascunho { SemAlteracao, Alterado, Salvando, Servidor, Pendente, Falha }
internal enum EtapaEnvio { Preparando, Aguardando, Transmitindo, Finalizando }
internal sealed record ProgressoDeEnvio(EtapaEnvio Etapa, double Fracao = 0, int Segundos = 0);

/// <summary>
/// Uma fila de gravação por editor lógico. O RichEditBox só é lido na thread da janela.
/// A espera por uma versão remota nunca substitui a edição que o usuário continuou fazendo.
/// </summary>
internal sealed class SessaoDeEscrita : IDisposable
{
    readonly ServicosDeComposicao servicos;
    readonly IndiceDeEdicao indice;
    readonly SemaphoreSlim fila = new(1, 1);
    readonly TimeProvider relogio;
    readonly CancellationTokenSource vida = new();
    CancellationTokenSource? espera;
    long revisao, confirmada, protegida;
    int emEnvio;
    bool encerrada;

    internal MensagemEmEdicao Edicao { get; }
    internal bool Enviando => Volatile.Read(ref emEnvio) != 0;
    internal bool Encerrada => encerrada;
    internal bool Bloqueada { get; private set; }
    internal bool Alterada => revisao != confirmada;
    internal bool Protegida => revisao > 0 && revisao == protegida;
    internal LocalDoRascunho Estado { get; private set; }
    internal DateTimeOffset? Agendado { get; private set; }
    internal event Action? Mudou;
    internal event Action? Capturar;
    internal string Situacao => Bloqueada ? string.Empty : Estado switch
    {
        LocalDoRascunho.Alterado => "Alterações por salvar",
        LocalDoRascunho.Salvando => "Salvando rascunho…",
        LocalDoRascunho.Servidor => "Rascunho salvo no servidor",
        LocalDoRascunho.Pendente when Edicao.RevisarIdentidade => "Rascunho pendente neste computador. Escolha o remetente para salvar no servidor.",
        LocalDoRascunho.Pendente => "Rascunho pendente neste computador. Tente salvar novamente.",
        LocalDoRascunho.Falha => "Não foi possível proteger o rascunho. Mantenha a janela aberta e tente novamente.",
        _ => ""
    };

    internal SessaoDeEscrita(ServicosDeComposicao servicos, MensagemEmEdicao edicao,
        bool pendente = false, TimeProvider? relogio = null)
    {
        this.servicos = servicos;
        this.relogio = relogio ?? TimeProvider.System;
        indice = new(servicos.Cofre);
        Edicao = edicao;
        if (pendente)
        {
            revisao = protegida = 1;
            Estado = LocalDoRascunho.Pendente;
        }
        else if (edicao.Rascunho != null)
            Estado = LocalDoRascunho.Servidor;
    }

    internal void Alterar(bool automatico = true)
    {
        if (Encerrada || Bloqueada || Enviando) return;
        revisao++;
        Atualizar(LocalDoRascunho.Alterado);
        CancelarEspera();
        if (automatico)
        {
            espera = CancellationTokenSource.CreateLinkedTokenSource(vida.Token);
            _ = AguardarInatividadeAsync(espera.Token);
        }
    }

    void CancelarEspera()
    {
        espera?.Cancel();
        espera?.Dispose();
        espera = null;
    }

    async Task AguardarInatividadeAsync(CancellationToken ct)
    {
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(3), relogio, ct);
            if (!Encerrada && !Enviando && !Bloqueada) await SalvarAsync(vida.Token);
        }
        catch (OperationCanceledException) { }
        catch (Exception) { if (!Encerrada) Atualizar(Protegida ? LocalDoRascunho.Pendente : LocalDoRascunho.Falha); }
    }

    void Atualizar(LocalDoRascunho estado)
    {
        Estado = estado;
        if (!encerrada) Mudou?.Invoke();
    }

    // A origem continua disponível para a janela que abriu a resposta. O
    // índice de recuperação de outra conta não pode carregar uma chave dela.
    VinculoDeEdicao Vinculo(bool pendente) => new(Edicao.Conta.Id, Edicao.Id,
        Edicao.Origem?.ContaId == Edicao.Conta.Id ? Edicao.Origem : null,
        Edicao.Modo, Edicao.Rascunho, relogio.GetUtcNow(), pendente, Agendado);

    internal async Task<bool> MudarRemetenteAsync(RemetenteDeEscrita escolha, CancellationToken ct)
    {
        // Espere a gravação em andamento confirmar o UID na conta que iniciou
        // a operação. Nada muda enquanto ela estiver usando os fluxos de anexo.
        await fila.WaitAsync(ct);
        try
        {
            if (Encerrada || Bloqueada || Enviando)
                throw new AvisoComposicao("Aguarde o fim da operação antes de trocar o remetente.");
            var conta = servicos.Contas().SingleOrDefault(c => c.Id == escolha.ContaId &&
                c.Endereco == escolha.EnderecoConta && c.Ativa);
            if (conta == null)
                throw new AvisoComposicao($"Conecte {escolha.EnderecoConta} em Ajustes › E-mail para usar esta conta.");
            var identidade = escolha.Identidade;
            if (!Enderecamento.Identidades(conta).Contains(identidade))
                throw new AvisoComposicao("Esta identidade mudou. Confira o remetente da mensagem.");
            Capturar?.Invoke();
            var vinculo = servicos.Vinculo?.Invoke(conta.Id, identidade.Endereco);
            var seguranca = servicos.SegurancaIdentidade?.Invoke(conta.Id, identidade.Endereco);
            bool outraConta = conta.Id != Edicao.Conta.Id;
            bool manteveOriginal = outraConta && (Edicao.Rascunho != null || protegida > 0);
            if (outraConta)
            {
                await Edicao.TrocarContaAsync(servicos.Cofre, conta, identidade, vinculo, ct);
                revisao = confirmada = protegida = 0;
            }
            else
                await Edicao.SelecionarRemetenteAsync(servicos.Cofre, identidade, vinculo, ct);
            // A troca de alias pode mudar o certificado, mas não deve desligar
            // a criptografia escolhida para a mensagem antes de salvá-la.
            bool cifrar = Edicao.Criptografar;
            Edicao.AplicarSeguranca(seguranca);
            if (cifrar) Edicao.Criptografar = true;
            Alterar();
            return manteveOriginal;
        }
        finally { fila.Release(); }
    }

    internal async Task<bool> SalvarAsync(CancellationToken ct = default)
    {
        CancelarEspera();
        await fila.WaitAsync(ct);
        try
        {
            if (encerrada || Bloqueada) return false;
            if (revisao == 0 && Edicao.Rascunho == null) revisao++;
            while (Alterada)
            {
                ct.ThrowIfCancellationRequested();
                long iniciada = revisao;
                Atualizar(LocalDoRascunho.Salvando);
                try
                {
                    Capturar?.Invoke();
                    using var mensagem = Edicao.Montar(rascunho: true);
                    bool cifrar = Edicao.Criptografar;
                    // Proteção provisória antes da operação de rede. Se ela falhar, ainda
                    // tentamos o IMAP. O estado Pendente exige arquivo e índice confirmados.
                    if (protegida != iniciada)
                    {
                        try
                        {
                            await indice.ProtegerAsync(Vinculo(true),
                                token => servicos.ProtegerAsync(Edicao.Conta.Id, Edicao.Id, mensagem, token), ct);
                            protegida = iniciada;
                        }
                        catch (OperationCanceledException) { throw; }
                        catch (Exception) { protegida = 0; }
                    }
                    if (encerrada) return false;
                    if (iniciada != revisao) continue;
                    if (Edicao.RevisarIdentidade)
                    {
                        Atualizar(Protegida ? LocalDoRascunho.Pendente : LocalDoRascunho.Falha);
                        return false;
                    }
                    await PrepararAsync(mensagem, false, cifrar, true, null, ct);
                    if (encerrada) return false;
                    if (iniciada != revisao) continue;
                    var chave = await servicos.SalvarRascunhoAsync(Edicao.Conta.Id, mensagem, Edicao.Rascunho, iniciada, ct);
                    if (chave.ContaId != Edicao.Conta.Id || chave.Uid == 0 || chave.UidValidity == 0 ||
                        string.IsNullOrEmpty(chave.Pasta) || chave == Edicao.Rascunho)
                        throw new InvalidDataException("O servidor não confirmou a identidade do rascunho.");
                    Edicao.Rascunho = chave;
                    confirmada = iniciada;
                    await LimparProtecaoAsync(removerVinculo: false);
                    if (encerrada) return true;
                }
                catch (Exception)
                {
                    Atualizar(Protegida ? LocalDoRascunho.Pendente : LocalDoRascunho.Falha);
                    if (ct.IsCancellationRequested) throw;
                    if (iniciada != revisao && !encerrada) continue;
                    return false;
                }
            }
            Atualizar(LocalDoRascunho.Servidor);
            return true;
        }
        finally { fila.Release(); }
    }

    async Task LimparProtecaoAsync(bool removerVinculo)
    {
        try
        {
            if (removerVinculo) await indice.RemoverAsync(Edicao.Conta.Id, Edicao.Id);
            else await indice.GuardarAsync(Vinculo(false));
            await servicos.ApagarAsync(Edicao.Conta.Id, Edicao.Id, CancellationToken.None);
            protegida = 0;
        }
        catch (Exception)
        {
            servicos.Avisar("A mensagem remota foi confirmada. Não foi possível limpar toda a recuperação temporária.");
        }
    }

    internal async Task SalvarModeloAsync(CancellationToken ct)
    {
        if (servicos.SalvarModeloAsync == null) throw new AvisoComposicao("A pasta Modelos não está configurada.");
        if (Enviando || Bloqueada || Encerrada) throw new AvisoComposicao("Não é possível guardar o modelo durante o envio.");
        if (Edicao.RevisarIdentidade) throw new AvisoComposicao("Escolha o remetente antes de salvar o modelo.");
        Capturar?.Invoke();
        using var modelo = Edicao.Montar(rascunho: true);
        modelo.MessageId = ArquivoDaMensagem.NovoCid();
        await PrepararAsync(modelo, false, Edicao.Criptografar, true, null, ct);
        var chave = await servicos.SalvarModeloAsync(Edicao.Conta.Id, modelo, ct);
        if (chave.ContaId != Edicao.Conta.Id || chave.Uid == 0 || chave.UidValidity == 0 || string.IsNullOrWhiteSpace(chave.Pasta))
            throw new AvisoComposicao("O servidor não confirmou o modelo. Confira a pasta antes de repetir.");
    }

    internal async Task DescartarAsync(CancellationToken ct)
    {
        if (Enviando || Bloqueada || Encerrada) throw new AvisoComposicao("Não é possível descartar uma mensagem em envio.");
        CancelarEspera();
        await fila.WaitAsync(ct);
        bool excluiuNoServidor = false;
        try
        {
            if (Enviando || Bloqueada || Encerrada) throw new AvisoComposicao("Não é possível descartar uma mensagem em envio.");
            if (Edicao.Rascunho is { } chave)
            {
                await servicos.DescartarAsync(chave, ct);
                Edicao.Rascunho = null;
                excluiuNoServidor = true;
                if (Protegida) await indice.GuardarAsync(Vinculo(true));
            }
            await servicos.ApagarAsync(Edicao.Conta.Id, Edicao.Id, CancellationToken.None);
            await indice.RemoverAsync(Edicao.Conta.Id, Edicao.Id);
            confirmada = revisao;
            protegida = 0;
            Bloqueada = true;
        }
        catch (Exception) when (excluiuNoServidor)
        {
            // Nunca repetir DELETE nem anunciar uma cópia remota já excluída.
            // Se o usuário quiser manter a edição após a falha local, ela precisa
            // ser salva em uma nova ocorrência.
            if (!Alterada) revisao++;
            Atualizar(Protegida ? LocalDoRascunho.Pendente : LocalDoRascunho.Falha);
            throw new AvisoComposicao("Rascunho excluído do servidor. A limpeza local falhou. Tente descartar novamente ou salve uma nova versão.");
        }
        finally { fila.Release(); }
    }

    internal static DateTimeOffset ConverterHorario(DateTime local, TimeZoneInfo zona)
    {
        local = DateTime.SpecifyKind(local, DateTimeKind.Unspecified);
        if (zona.IsInvalidTime(local) || zona.IsAmbiguousTime(local))
            throw new AvisoComposicao("Esta hora não é válida ou é ambígua no fuso. Escolha outro horário.");
        return new(local, zona.GetUtcOffset(local));
    }

    Task PrepararAsync(MimeMessage mensagem, bool assinar, bool cifrar, bool rascunho, AutorizarOpenPgp? autorizar, CancellationToken ct)
    {
        if (Edicao.ManterCriptografia && !cifrar)
            throw new AvisoComposicao("Mantenha a criptografia da mensagem original.");
        if (Edicao.ExigeOpenPgp)
            throw new AvisoComposicao("Revise a chave da identidade e mantenha a proteção OpenPGP.");
        if (!Edicao.UsaOpenPgp)
            return SegurancaMime.PrepararAsync(mensagem, assinar, cifrar, rascunho, ct, Edicao.Seguranca);
        var escolhida = Edicao.Seguranca!;
        if (servicos.SegurancaIdentidade != null &&
            servicos.SegurancaIdentidade(Edicao.Conta.Id, Edicao.Identidade.Endereco)?.ImpressaoOpenPgp != escolhida.ImpressaoOpenPgp)
            throw new AvisoComposicao("A chave OpenPGP da identidade mudou. Reabra a mensagem e confira o remetente.");
        return OpenPgpMime.PrepararAsync(servicos.Cofre, escolhida, mensagem, assinar, cifrar, rascunho, autorizar, ct);
    }

    internal async Task<ResultadoEnvio> EnviarAsync(int atraso, DateTimeOffset? prazo,
        IProgress<ProgressoDeEnvio>? progresso, CancellationToken ct, AutorizarOpenPgp? autorizar = null, bool solicitarCopia = false)
    {
        if (Interlocked.CompareExchange(ref emEnvio, 1, 0) != 0)
            throw new AvisoComposicao("O envio já está em andamento.");
        bool entregueAoTransporte = false;
        try
        {
            if (Bloqueada || encerrada) throw new AvisoComposicao("Confira a situação desta mensagem antes de enviar novamente.");
            Edicao.Conferir();
            progresso?.Report(new(EtapaEnvio.Preparando));
            if (!await SalvarAsync(ct))
                throw new AvisoComposicao(Situacao + " A mensagem não foi enviada.");
            if (prazo != null)
            {
                if (prazo <= relogio.GetUtcNow())
                    throw new AvisoComposicao("O horário já passou. Revise a mensagem antes de enviar.");
                await indice.GuardarAsync(Vinculo(false) with { Agendado = prazo }, ct);
                Agendado = prazo;
                try
                {
                    await EsperarAsync(prazo.Value, agendar: true, progresso, ct);
                    if (servicos.AbrirRascunhoAsync == null || Edicao.Rascunho == null)
                        throw new AvisoComposicao("Não foi possível confirmar o rascunho agendado.");
                    using var original = await servicos.AbrirRascunhoAsync(Edicao.Rascunho.Value, ct);
                    if (original.MessageId != Edicao.Id || servicos.RascunhoUnicoAsync == null ||
                        !await servicos.RascunhoUnicoAsync(Edicao.Rascunho.Value, Edicao.Id, ct))
                        throw new AvisoComposicao("Não foi possível confirmar uma única revisão do rascunho. Revise antes de enviar.");
                }
                finally
                {
                    Agendado = null;
                    await indice.GuardarAsync(Vinculo(false));
                }
            }

            if (servicos.BloquearReenvioAsync != null && await servicos.BloquearReenvioAsync(Edicao.Conta.Id, Edicao.Id, ct))
            {
                Bloqueada = true;
                throw new AvisoComposicao("Há um envio anterior para esta mensagem. Confira Enviados e as pendências antes de reenviar.");
            }
            using var mensagem = Edicao.Montar(rascunho: false);
            await PrepararAsync(mensagem, Edicao.Assinar, Edicao.Criptografar, false, autorizar, ct);
            if (prazo == null && atraso > 0)
                await EsperarAsync(relogio.GetUtcNow().AddSeconds(Math.Min(atraso, 120)), false, progresso, ct);
            ct.ThrowIfCancellationRequested();
            if (prazo.HasValue && relogio.GetUtcNow() - prazo > TimeSpan.FromSeconds(30))
                throw new AvisoComposicao("O horário passou. Revise a mensagem antes de enviar.");
            mensagem.Date = relogio.GetLocalNow();
            progresso?.Report(new(EtapaEnvio.Transmitindo));
            var enviar = solicitarCopia
                ? servicos.EnviarComCopiaAsync ?? throw new AvisoComposicao("A gravação da cópia não está disponível.")
                : servicos.EnviarAsync;
            entregueAoTransporte = true;
            var resultado = await enviar(Edicao.Conta.Id, mensagem, Edicao.Rascunho,
                new ProgressoSmtp(progresso), ct);
            entregueAoTransporte = false;
            Bloqueada = resultado.Estado != EstadoEnvio.Recusado;
            if (resultado.Estado == EstadoEnvio.Concluido)
            {
                await LimparProtecaoAsync(removerVinculo: true);
                Edicao.Rascunho = null;
            }
            return resultado;
        }
        catch (Exception erro) when (entregueAoTransporte)
        {
            // A camada de entrega registra o início antes de delegar ao transporte. Somente
            // a confirmação de que não existe registro autoriza voltar ao estado editável.
            bool incerto = true;
            if (servicos.BloquearReenvioAsync != null)
            {
                try { incerto = await servicos.BloquearReenvioAsync(Edicao.Conta.Id, Edicao.Id, CancellationToken.None); }
                catch (Exception) { /* Falha ao consultar o diário também exige revisão. */ }
            }
            if (!incerto)
            {
                if (erro is OperationCanceledException) throw;
                return new(EstadoEnvio.Recusado, "Não foi possível iniciar a entrega. Confira a conexão e a pasta Enviados.", []);
            }
            Bloqueada = true;
            return new(EstadoEnvio.AConfirmar, "Envio a confirmar", []);
        }
        finally { Interlocked.Exchange(ref emEnvio, 0); }
    }

    async Task EsperarAsync(DateTimeOffset fim, bool agendar, IProgress<ProgressoDeEnvio>? progresso, CancellationToken ct)
    {
        var inicio = relogio.GetUtcNow();
        while (true)
        {
            var agora = relogio.GetUtcNow();
            if (agora >= fim)
            {
                if (agora - fim > TimeSpan.FromSeconds(30))
                    throw new AvisoComposicao("O horário passou enquanto o computador estava suspenso. Revise antes de enviar.");
                return;
            }
            var restante = fim - agora;
            progresso?.Report(new(EtapaEnvio.Aguardando, Math.Clamp((agora - inicio) / (fim - inicio), 0, 1),
                (int)Math.Ceiling(Math.Min(int.MaxValue, restante.TotalSeconds))));
            await Task.Delay(TimeSpan.FromSeconds(Math.Min(agendar ? 60 : 1, restante.TotalSeconds)), relogio, ct);
        }
    }

    sealed class ProgressoSmtp(IProgress<ProgressoDeEnvio>? progresso) : IProgress<double>
    {
        public void Report(double value) => progresso?.Report(new(value >= 1 ? EtapaEnvio.Finalizando :
            EtapaEnvio.Transmitindo, Math.Clamp(value, 0, 1)));
    }

    public void Dispose()
    {
        if (encerrada) return;
        encerrada = true;
        CancelarEspera();
        vida.Cancel();
        vida.Dispose();
        Mudou = null;
        Capturar = null;
        Edicao.Dispose();
    }
}
