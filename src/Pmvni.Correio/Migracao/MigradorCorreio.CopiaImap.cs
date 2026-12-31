using System.Globalization;
using MimeKit;
using Pmvni.Correio.Transporte;

namespace Pmvni.Correio.Migracao;

public sealed record ResultadoCopiaLocal(Chave? Chave, string Mensagem, bool Conferir);

public sealed partial class MigradorCorreio
{
    internal sealed record TentativaLocal(string ContaId, string Pasta, uint? Validade, Chave? Chave = null,
        bool Confirmada = false, bool ConferirMarcas = true);

    static string ChaveTentativa(ItemLocal item) => BaseMigracao + "copias/" + item.Id;

    internal Task<TentativaLocal?> DestinoAnteriorAsync(CentralCorreio central, ItemLocal item, CancellationToken ct)
    {
        if (central.Opcoes.ImportacaoCorreio is not { } nome || PastaBackup(nome) != item.Backup)
            throw new InvalidOperationException("O relatório mudou. Abra novamente a migração.");
        return central.Cofre.LerAsync<TentativaLocal>(ChaveTentativa(item), ct);
    }

    static bool DestinoPermitido(PastaRemota pasta) => pasta.Selecionavel &&
        pasta.Funcao is not (FuncaoPasta.Lixeira or FuncaoPasta.Spam or FuncaoPasta.Todas);

    /// <summary>Uma única ocorrência escolhida no relatório. Não submete SMTP, apaga a origem,
    /// repete um APPEND incerto nem reaplica etiquetas em mensagens já existentes.</summary>
    public async Task<ResultadoCopiaLocal> RecuperarLocalAsync(CentralCorreio central, ItemLocal item,
        Conta conta, PastaRemota destino, CancellationToken ct)
    {
        await Fila.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var nome = central.Opcoes.ImportacaoCorreio;
            if (nome == null || PastaBackup(nome) != item.Backup || !item.Permite(conta) ||
                !central.Opcoes.Contas.Contains(conta) || !DestinoPermitido(destino))
                throw new InvalidOperationException("Confira a origem, a conta ativa e a pasta antes de recuperar a mensagem.");
            var sessao = central.Sessao(conta.Id);
            if (sessao.Conta.Id != conta.Id || sessao.Conta.Imap != conta.Imap)
                throw new InvalidOperationException("A sessão mudou. Selecione novamente a conta.");
            await using var fluxo = central.Cofre.Temporario();
            await SalvarLocalAsync(item, fluxo, ct).ConfigureAwait(false);
            fluxo.Position = 0;
            using var mensagem = await MimeMessage.LoadAsync(fluxo, MimeContentStorage.Source, ct).ConfigureAwait(false);
            return await CopiarAsync(central, sessao, conta, destino, mensagem, ChaveTentativa(item), true, ct)
                .ConfigureAwait(false);
        }
        finally { Fila.Release(); }
    }

    internal static async Task<ResultadoCopiaLocal> ImportarEmlAsync(CentralCorreio central, Conta conta,
        PastaRemota destino, MimeMessage mensagem, CancellationToken ct)
    {
        await Fila.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var sessao = central.Sessao(conta.Id);
            if (!central.Opcoes.Contas.Contains(conta) || sessao.Conta.Imap != conta.Imap || !DestinoPermitido(destino))
                throw new InvalidOperationException("Confira a conta e a pasta antes de importar a mensagem.");
            // A mesma mensagem sem Message-ID continua reconhecível em outra sessão.
            // Preserve inclusive Cco na identificação e mantenha o MIME original intacto.
            await using var dados = central.Cofre.Temporario();
            var formato = FormatOptions.Default.Clone();
            formato.HiddenHeaders.Clear();
            await mensagem.WriteToAsync(formato, dados, ct).ConfigureAwait(false);
            dados.Position = 0;
            var hash = await System.Security.Cryptography.SHA256.HashDataAsync(dados, ct).ConfigureAwait(false);
            var registro = "eml/1/" + Conversas.ChaveLocal(conta.Id, destino.Nome + "/" + Convert.ToHexString(hash));
            return await CopiarAsync(central, sessao, conta, destino, mensagem, registro, false, ct).ConfigureAwait(false);
        }
        finally { Fila.Release(); }
    }

    static async Task<ResultadoCopiaLocal> CopiarAsync(CentralCorreio central, ICorreioRemoto sessao, Conta conta,
        PastaRemota destino, MimeMessage mensagem, string registro, bool restaurarMarcas, CancellationToken ct)
    {
        var id = Conversas.Id(mensagem.MessageId);
        var tentativa = await central.Cofre.LerAsync<TentativaLocal>(registro, ct).ConfigureAwait(false);
        if (tentativa != null && (tentativa.ContaId != conta.Id || tentativa.Pasta != destino.Nome))
            throw new InvalidOperationException("Já houve uma tentativa em outra conta ou pasta. Confira a cópia antes de prosseguir.");
        var pastas = await sessao.PastasAsync(ct).ConfigureAwait(false);
        var atual = pastas.SingleOrDefault(p => p.Nome == destino.Nome);
        if (atual == null || !DestinoPermitido(atual) || atual.Funcao != destino.Funcao ||
            destino.UidValidity != null && atual.UidValidity != destino.UidValidity ||
            tentativa?.Validade != null && tentativa.Validade != atual.UidValidity)
            throw new InvalidOperationException("A pasta mudou. Confira a mensagem no servidor.");
        Chave? chave = tentativa?.Chave;
        if (chave == null && id.Length > 0)
            chave = await sessao.ProcurarMessageIdAsync(atual.Nome, id, ct).ConfigureAwait(false);
        bool primeira = tentativa == null;
        bool uidIncluido = false;
        if (primeira && chave != null)
            throw new InvalidOperationException("Já existe uma mensagem com este identificador na pasta. Nenhuma cópia foi realizada.");
        if (tentativa == null)
        {
            if (!ReferenceEquals(sessao, central.Sessao(conta.Id)))
                throw new InvalidOperationException("A conta mudou. Confira a pasta de destino.");
            tentativa = new(conta.Id, atual.Nome, atual.UidValidity);
            await central.Cofre.GravarAsync(registro, tentativa, ct).ConfigureAwait(false);
            try
            {
                bool paraRascunhos = atual.Funcao == FuncaoPasta.Rascunhos;
                if (sessao is CorreioMailKit cliente)
                    (chave, uidIncluido) = await cliente.AnexarComOrigemAsync(atual.Nome, mensagem, paraRascunhos, ct)
                        .ConfigureAwait(false);
                else
                {
                    chave = await sessao.AnexarAsync(atual.Nome, mensagem, paraRascunhos, ct).ConfigureAwait(false);
                    uidIncluido = chave != null;
                }
            }
            catch (CopiaRecusadaException recusada)
            {
                central.Cofre.Apagar(registro);
                return new(null, recusada.Message, true);
            }
            catch (Exception ex) when (ex is IOException or TimeoutException)
            {
                return new(null, "A confirmação foi interrompida. Confira a pasta de destino. A cópia não será repetida.", true);
            }
            if (chave == null && id.Length > 0)
                chave = await sessao.ProcurarMessageIdAsync(atual.Nome, id, ct).ConfigureAwait(false);
        }
        // Sem Message-ID, procure uma única candidata entre as cópias recentes.
        // Uma ausência ou ambiguidade mantém o recibo e nunca autoriza outro APPEND.
        if (!restaurarMarcas && chave == null && id.Length == 0)
        {
            var pagina = await sessao.PaginaAsync(atual.Nome, null, Buscador.PorPagina, ct).ConfigureAwait(false);
            var candidatas = pagina.Itens.Where(m => m.Chave.UidValidity == pagina.UidValidity &&
                Conversas.Id(m.MessageId).Length == 0 && m.Assunto == (mensagem.Subject ?? "") &&
                (mensagem.Date == DateTimeOffset.MinValue || (m.Data - mensagem.Date).Duration() <= TimeSpan.FromSeconds(1)))
                .Take(2).ToArray();
            if (candidatas is [var unica]) chave = unica.Chave;
        }
        if (chave is not { } c || c.ContaId != conta.Id || c.Pasta != atual.Nome || c.Uid == 0 ||
            c.UidValidity == 0 || atual.UidValidity != null && c.UidValidity != atual.UidValidity)
            return new(null, "A tentativa ficou registrada. Confira a pasta no servidor. O Editor não repetirá a cópia.", true);
        if (tentativa.Chave == null && (uidIncluido || restaurarMarcas))
        {
            tentativa = tentativa with { Chave = c };
            await central.Cofre.GravarAsync(registro, tentativa, CancellationToken.None).ConfigureAwait(false);
        }
        var resumo = await sessao.ResumoAsync(c, ct).ConfigureAwait(false);
        if (resumo.Chave != c || id.Length > 0 && Conversas.Id(resumo.MessageId) != id ||
            resumo.Assunto != (mensagem.Subject ?? "") || mensagem.Date != DateTimeOffset.MinValue &&
            (mensagem.Date - resumo.Data).Duration() > TimeSpan.FromSeconds(1) ||
            mensagem.From.Mailboxes.Any() && (!InternetAddressList.TryParse(resumo.De, out var autores) ||
                !mensagem.From.Mailboxes.Select(m => m.Address)
                    .SequenceEqual(autores.Mailboxes.Select(m => m.Address), StringComparer.OrdinalIgnoreCase)) ||
            (!restaurarMarcas || !tentativa.Confirmada && !uidIncluido) &&
                !await central.Entrega.ConferirConteudoAsync(sessao, c, mensagem, ct, conferirDestinatarios: !restaurarMarcas)
                    .ConfigureAwait(false))
            return new(null, "Os dados da cópia diferem da origem. Confira a mensagem no servidor. Nada foi reenviado.", true);
        // Uma revisão posterior pode ter sido feita em outro dispositivo. Não sobrescrevê-la na retomada.
        bool conferir = restaurarMarcas && tentativa.ConferirMarcas;
        // A pesquisa por Message-ID pode reencontrar a cópia de outro dispositivo.
        // Somente APPENDUID do comando atual autoriza aplicar as marcas importadas.
        if (primeira && uidIncluido && restaurarMarcas)
        {
            var (alteracao, incompleta) = MarcasOriginais(central.Opcoes, conta, atual, pastas, mensagem, resumo);
            conferir = incompleta;
            if (alteracao != null)
            {
                try { _ = await sessao.AlterarAsync(c, alteracao, ct).ConfigureAwait(false); }
                catch (Exception ex) when (ex is InvalidOperationException or IOException or TimeoutException)
                { conferir = true; }
            }
        }
        if (!tentativa.Confirmada)
            await central.Cofre.GravarAsync(registro, tentativa with { Chave = c, Confirmada = true, ConferirMarcas = conferir },
                CancellationToken.None).ConfigureAwait(false);
        return new(c, (primeira ? "Cópia confirmada em " : "Cópia anterior conferida em ") + atual.Nome + "." +
            (conferir ? " Confira a leitura, a estrela e as etiquetas no servidor." : ""), conferir);
    }

    static (Alteracao? Alteracao, bool Incompleta) MarcasOriginais(Preferencias opcoes, Conta conta, PastaRemota pasta,
        IReadOnlyList<PastaRemota> pastas, MimeMessage mensagem, Resumo resumo)
    {
        bool? lida = null, estrela = null, respondida = null;
        if (int.TryParse(mensagem.Headers["X-Mozilla-Status"], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int estado))
        {
            if ((estado & 1) == 0 && resumo.Lida) lida = false;
            if ((estado & 2) != 0 && !resumo.Respondida) respondida = true;
            if ((estado & 4) != 0 && !resumo.Estrela) estrela = true;
        }
        var chaves = mensagem.Headers["X-Mozilla-Keys"] ?? "";
        bool incompleta = chaves.Length > 8192;
        var incluir = new List<string>();
        foreach (var chave in incompleta ? [] : chaves.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
        {
            if (incluir.Count == 128) { incompleta = true; break; }
            if (!CorreioMailKit.ChaveValida(chave, false) ||
                chave.Equals("Junk", StringComparison.OrdinalIgnoreCase) || chave.Equals("NonJunk", StringComparison.OrdinalIgnoreCase))
            {
                incompleta = true;
                continue;
            }
            if (!pasta.Gmail) incluir.Add(chave);
            else
            {
                // Uma palavra-chave do perfil não autoriza criar um marcador com o mesmo código no Gmail.
                var nome = opcoes.Etiquetas.FirstOrDefault(e => e.ContaId == conta.Id && e.Chave == chave)?.Nome ?? chave;
                if (CorreioMailKit.ChaveValida(nome, true) && pastas.Any(p => p.Gmail &&
                    p.Selecionavel && p.Funcao == FuncaoPasta.Comum && p.Nome == nome)) incluir.Add(nome);
                else incompleta = true;
            }
        }
        return (lida == null && estrela == null && respondida == null && incluir.Count == 0 ? null :
            new Alteracao(lida, estrela, [.. incluir], Respondida: respondida, SeModSeq: resumo.ModSeq), incompleta);
    }
}
