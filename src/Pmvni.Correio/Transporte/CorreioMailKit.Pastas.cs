using MailKit;
using MailKit.Net.Imap;

namespace Pmvni.Correio.Transporte;

public sealed partial class CorreioMailKit
{
    static bool Entrada(string nome) => nome.Equals("INBOX", StringComparison.OrdinalIgnoreCase);

    internal static FuncaoPasta NomeConhecido(string nome) => nome.Trim().ToLowerInvariant() switch
    {
        "inbox" => FuncaoPasta.Entrada,
        "enviados" or "itens enviados" or "e-mails enviados" or "sent" or "sent items" or "sent messages" or "sent mail" =>
            FuncaoPasta.Enviados,
        "drafts" or "rascunhos" or "draft" or "rascunho" => FuncaoPasta.Rascunhos,
        "templates" or "modelos" => FuncaoPasta.Modelos,
        "archives" or "archive" or "arquivo" or "arquivos" or "arquivados" => FuncaoPasta.Arquivo,
        "junk" or "junk e-mail" or "spam" or "lixo eletrônico" => FuncaoPasta.Spam,
        "trash" or "lixeira" or "itens excluídos" or "deleted items" or "deleted messages" => FuncaoPasta.Lixeira,
        _ => FuncaoPasta.Comum
    };

    static FuncaoPasta FuncaoEspecial(FolderAttributes atributos) => atributos switch
    {
        var f when f.HasFlag(FolderAttributes.Inbox) => FuncaoPasta.Entrada,
        var f when f.HasFlag(FolderAttributes.Sent) => FuncaoPasta.Enviados,
        var f when f.HasFlag(FolderAttributes.Drafts) => FuncaoPasta.Rascunhos,
        var f when f.HasFlag(FolderAttributes.Archive) => FuncaoPasta.Arquivo,
        var f when f.HasFlag(FolderAttributes.Junk) => FuncaoPasta.Spam,
        var f when f.HasFlag(FolderAttributes.Trash) => FuncaoPasta.Lixeira,
        var f when f.HasFlag(FolderAttributes.All) => FuncaoPasta.Todas,
        _ => FuncaoPasta.Comum
    };

    static bool Selecionavel(IMailFolder pasta) =>
        (pasta.Attributes & (FolderAttributes.NonExistent | FolderAttributes.NoSelect)) == 0;

    // No Gmail, a pasta selecionada já representa uma etiqueta e pode ser
    // omitida em X-GM-LABELS. Só vale a chave completa de uma pasta pessoal.
    string? MarcadorDaPasta(IMailFolder pasta)
    {
        if (_cliente is not { } cliente || !Gmail(cliente) || pasta.IsNamespace || !Selecionavel(pasta) ||
            (pasta.Attributes & (FolderAttributes.Important | FolderAttributes.Flagged | FolderAttributes.Remote)) != 0 ||
            !ChaveValida(pasta.FullName, true) || Compartilhada(cliente, pasta.FullName) ||
            Classificar(pasta).Funcao != FuncaoPasta.Comum || pasta.Name == NomeCatalogo)
            return null;
        return pasta.FullName;
    }

    static string Prefixo(FolderNamespace espaco) =>
        espaco.Path.Length == 0 || espaco.DirectorySeparator == '\0' || espaco.Path.EndsWith(espaco.DirectorySeparator)
            ? espaco.Path : espaco.Path + espaco.DirectorySeparator;

    static bool Compartilhada(ImapClient cliente, string nome)
    {
        if (Entrada(nome)) return false;
        // Alguns servidores anunciam uma raiz pessoal vazia e devolvem a árvore
        // compartilhada também nesse LIST. O prefixo mais específico é o dono.
        static int Alcance(IEnumerable<FolderNamespace> espacos, string nome)
        {
            int maior = -1;
            foreach (var espaco in espacos)
            {
                string inicio = Prefixo(espaco);
                if (nome.StartsWith(inicio, StringComparison.Ordinal) ||
                    nome == espaco.Path.TrimEnd(espaco.DirectorySeparator))
                    maior = Math.Max(maior, inicio.Length);
            }
            return maior;
        }
        int externos = Math.Max(Alcance(cliente.SharedNamespaces, nome), Alcance(cliente.OtherNamespaces, nome));
        return externos >= 0 && externos >= Alcance(cliente.PersonalNamespaces, nome);
    }

    (FuncaoPasta Funcao, int Prioridade) Classificar(IMailFolder pasta, bool compartilhada = false)
    {
        if (!Selecionavel(pasta)) return default;
        if (Entrada(pasta.FullName)) return (FuncaoPasta.Entrada, 4);
        foreach (var (funcao, nome) in Conta.Pastas)
            if (funcao is not (FuncaoPasta.Comum or FuncaoPasta.Entrada) && nome == pasta.FullName)
                return (funcao, 3);
        // Uma pasta \Sent delegada não recebe cópias da conta só por ser especial
        // para seu proprietário. Exige vínculo explícito, conferido acima.
        if (compartilhada) return default;
        var especial = FuncaoEspecial(pasta.Attributes);
        if (especial != FuncaoPasta.Comum) return (especial, 2);
        // Não confundir, por exemplo, Clientes/Arquivo com o Arquivo da conta.
        if (pasta.ParentFolder is { IsNamespace: false } pai && !Entrada(pai.FullName))
            return default;
        var candidata = NomeConhecido(pasta.Name);
        return candidata == FuncaoPasta.Entrada ? default : (candidata, 1);
    }

    internal static Dictionary<string, (FuncaoPasta Funcao, bool OutrosEnvios)> DistribuirPapeis(
        IEnumerable<(string Nome, (FuncaoPasta Funcao, int Prioridade) Papel)> candidatas)
    {
        var resultado = new Dictionary<string, (FuncaoPasta, bool)>(StringComparer.Ordinal);
        foreach (var grupo in candidatas.Where(p => p.Papel.Funcao != FuncaoPasta.Comum).GroupBy(p => p.Papel.Funcao))
        {
            var principal = grupo.OrderByDescending(p => p.Papel.Prioridade).ThenBy(p => p.Nome.Length).First();
            resultado[principal.Nome] = (grupo.Key, false);
            if (grupo.Key == FuncaoPasta.Enviados)
                foreach (var pasta in grupo)
                    if (pasta.Nome != principal.Nome) resultado[pasta.Nome] = (FuncaoPasta.Comum, true);
        }
        return resultado;
    }

    public Task<IReadOnlyList<PastaRemota>> PastasAsync(CancellationToken ct) =>
        NaFilaAsync<IReadOnlyList<PastaRemota>>(async (cliente, token) =>
        {
            var pastas = new Dictionary<string, IMailFolder>(StringComparer.Ordinal);
            var assinadas = new HashSet<string>(StringComparer.Ordinal);
            bool listaAssinaturas = cliente.Capabilities.Contains(ImapCapability.ListExtended);
            var status = cliente.Capabilities.Contains(ImapCapability.ListStatus)
                ? StatusItems.Unread | StatusItems.Count | StatusItems.UidValidity : StatusItems.None;
            var raiz = cliente.PersonalNamespaces.Count > 0 ? Prefixo(cliente.PersonalNamespaces[0]) : "";
            var espacos = cliente.PersonalNamespaces.Concat(cliente.SharedNamespaces).Concat(cliente.OtherNamespaces)
                .DistinctBy(e => (e.Path, e.DirectorySeparator));
            foreach (var espaco in espacos)
            {
                var lista = await cliente.GetFoldersAsync(espaco, status, false, token).ConfigureAwait(false);
                foreach (var pasta in lista)
                {
                    if (!pasta.Exists || string.IsNullOrWhiteSpace(pasta.FullName)) continue;
                    // Sem LIST-EXTENDED a pasta em cache pode conservar uma inscrição
                    // cancelada em outra sessão. Use apenas o LSUB desta atualização.
                    if (listaAssinaturas && pasta.IsSubscribed) assinadas.Add(pasta.FullName);
                    pastas[pasta.FullName] = pasta;
                }
                if (!listaAssinaturas)
                {
                    var inscritas = await cliente.GetFoldersAsync(espaco, true, token).ConfigureAwait(false);
                    foreach (var pasta in inscritas) assinadas.Add(pasta.FullName);
                }
            }
            pastas.TryAdd(cliente.Inbox.FullName, cliente.Inbox);
            var catalogo = raiz + NomeCatalogo;
            if (pastas.TryGetValue(catalogo, out var candidata) &&
                !pastas.Keys.Any(n => n.StartsWith(catalogo + candidata.DirectorySeparator, StringComparison.Ordinal)) &&
                await OcultarCatalogoAsync(cliente, candidata, token).ConfigureAwait(false))
                pastas.Remove(catalogo);
            var externas = pastas.Keys.Where(n => Compartilhada(cliente, n)).ToHashSet(StringComparer.Ordinal);
            var escolhidas = DistribuirPapeis(pastas.Values.Select(p =>
                (p.FullName, Classificar(p, externas.Contains(p.FullName)))));
            return pastas.Values.Select(p =>
            {
                bool temStatus = status != StatusItems.None && Selecionavel(p) && p.UidValidity != 0;
                var papel = escolhidas.GetValueOrDefault(p.FullName);
                return new PastaRemota(p.FullName, papel.Funcao, p.DirectorySeparator,
                    assinadas.Contains(p.FullName) || Entrada(p.FullName), Selecionavel(p),
                    temStatus || p.IsOpen ? p.Count : null, temStatus ? p.Unread : null,
                    p.UidValidity == 0 ? null : p.UidValidity)
                {
                    Gmail = Gmail(cliente), PrefixoRaiz = raiz, Compartilhada = externas.Contains(p.FullName),
                    OutrosEnvios = papel.OutrosEnvios && !externas.Contains(p.FullName)
                };
            }).OrderByDescending(p => p.Funcao == FuncaoPasta.Entrada)
              .ThenBy(p => p.Nome, StringComparer.OrdinalIgnoreCase).ToArray();
        }, ct, leitura: true);

    static async Task<IMailFolder> PastaAsync(ImapClient cliente, string nome, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(nome) || nome.Any(char.IsControl))
            throw new ArgumentException("Escolha uma pasta remota válida.");
        var pasta = Entrada(nome) ? cliente.Inbox : await cliente.GetFolderAsync(nome, ct).ConfigureAwait(false);
        if (!pasta.Exists || (pasta.FullName != nome && !(Entrada(nome) && Entrada(pasta.FullName))))
            throw new InvalidOperationException("A pasta remota mudou ou foi removida. Atualize as pastas.");
        return pasta;
    }

    // O NAMESPACE pessoal pode ser INBOX. em vez da raiz vazia. O MailKit preserva o delimitador do servidor.
    static async Task<IMailFolder> PaiAsync(ImapClient cliente, string? pai, CancellationToken ct)
    {
        if (!string.IsNullOrEmpty(pai)) return await PastaAsync(cliente, pai, ct).ConfigureAwait(false);
        if (cliente.PersonalNamespaces.Count == 0)
            throw new InvalidOperationException("Escolha uma pasta principal. O servidor não informou o espaço de nomes.");
        return cliente.GetFolder(cliente.PersonalNamespaces[0]);
    }

    internal static void ValidarNome(string nome, char delimitador)
    {
        if (string.IsNullOrWhiteSpace(nome) || nome != nome.Trim() || nome.Any(char.IsControl) ||
            nome.Contains(delimitador) || Entrada(nome) || nome is "." or "..")
            throw new ArgumentException("Informe apenas o novo nome da pasta, sem o delimitador da hierarquia.");
    }

    void Proteger(IMailFolder pasta)
    {
        if (pasta.IsNamespace || Classificar(pasta).Funcao != FuncaoPasta.Comum ||
            (pasta.Attributes & (FolderAttributes.Important | FolderAttributes.Flagged)) != 0 ||
            Conta.Pastas.Values.Any(n => n == pasta.FullName ||
                n.StartsWith(pasta.FullName + pasta.DirectorySeparator, StringComparison.Ordinal)))
            throw new InvalidOperationException("Esta pasta é especial ou contém uma pasta configurada da conta.");
    }

    static async Task ConferirPermissoesAsync(IMailFolder pasta, CancellationToken ct, params AccessRight[] exigidas)
    {
        if (!pasta.Supports(FolderFeature.AccessRights) || pasta.IsNamespace) return;
        var direitos = await pasta.GetMyAccessRightsAsync(ct).ConfigureAwait(false);
        if (exigidas.Any(d => !direitos.Contains(d)))
            throw new InvalidOperationException("A conta não tem permissão para esta operação na pasta.");
    }

    public Task CriarPastaAsync(string? pai, string nome, CancellationToken ct) =>
        NaFilaAsync(async (cliente, token) =>
        {
            var raiz = await PaiAsync(cliente, pai, token).ConfigureAwait(false);
            ValidarNome(nome, raiz.DirectorySeparator);
            await ConferirPermissoesAsync(raiz, token, AccessRight.CreateFolder).ConfigureAwait(false);
            var nova = await raiz.CreateAsync(nome, true, token).ConfigureAwait(false);
            if (nova is null) throw new InvalidOperationException("Não foi possível confirmar a criação. Atualize as pastas.");
            return true;
        }, ct);

    public Task RenomearPastaAsync(string pasta, string? pai, string novoNome, CancellationToken ct) =>
        NaFilaAsync(async (cliente, token) =>
        {
            var atual = await PastaAsync(cliente, pasta, token).ConfigureAwait(false);
            Proteger(atual);
            var novoPai = await PaiAsync(cliente, pai, token).ConfigureAwait(false);
            ValidarNome(novoNome, novoPai.DirectorySeparator);
            if (novoPai.FullName == atual.FullName ||
                novoPai.FullName.StartsWith(atual.FullName + atual.DirectorySeparator, StringComparison.Ordinal))
                throw new ArgumentException("A pasta não pode ficar dentro de si mesma.");
            await ConferirPermissoesAsync(atual, token, AccessRight.DeleteFolder).ConfigureAwait(false);
            await ConferirPermissoesAsync(novoPai, token, AccessRight.CreateFolder).ConfigureAwait(false);
            await atual.RenameAsync(novoPai, novoNome, token).ConfigureAwait(false);
            _marcos.Remove(pasta);
            return true;
        }, ct);

    public Task AssinarAsync(string pasta, bool assinar, CancellationToken ct) =>
        NaFilaAsync(async (cliente, token) =>
        {
            var atual = await PastaAsync(cliente, pasta, token).ConfigureAwait(false);
            if (assinar) await atual.SubscribeAsync(token).ConfigureAwait(false);
            else
            {
                Proteger(atual);
                await atual.UnsubscribeAsync(token).ConfigureAwait(false);
            }
            return true;
        }, ct);

    public Task RemoverPastaAsync(string pasta, CancellationToken ct) =>
        NaFilaAsync(async (cliente, token) =>
        {
            var atual = await PastaAsync(cliente, pasta, token).ConfigureAwait(false);
            Proteger(atual);
            await ConferirPermissoesAsync(atual, token, AccessRight.DeleteFolder).ConfigureAwait(false);
            if ((await atual.GetSubfoldersAsync(false, token).ConfigureAwait(false)).Any(p => p.Exists))
                throw new InvalidOperationException("Mova primeiro as subpastas para preservar o conteúdo.");
            if (atual.IsOpen) await atual.CloseAsync(false, token).ConfigureAwait(false);
            await atual.StatusAsync(StatusItems.Count, token).ConfigureAwait(false);
            if (atual.Count != 0)
                throw new InvalidOperationException("A pasta contém mensagens. Esvazie ou mova o conteúdo primeiro.");
            await atual.DeleteAsync(token).ConfigureAwait(false);
            _marcos.Remove(pasta);
            return true;
        }, ct);
}
