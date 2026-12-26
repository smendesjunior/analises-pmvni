using System.Globalization;
using MimeKit;
using Pmvni.Correio.Transporte;

namespace Pmvni.Correio.Migracao;

internal sealed partial class LeitorDePerfil
{
    internal sealed record Associacao(string? Conta, FuncaoPasta Funcao, string Motivo);
    static readonly FuncaoPasta[] Recuperaveis =
        [FuncaoPasta.Enviados, FuncaoPasta.Rascunhos, FuncaoPasta.Modelos, FuncaoPasta.Arquivo];

    // A regra histórica agora só apresenta uma sugestão. Não há cópia para o IMAP,
    // exclusão de itens locais ou retomada da caixa de saída durante uma importação.
    internal static Associacao Sugerir(IEnumerable<Conta> contas, string pasta, bool raiz,
        FuncaoPasta[] marcas, string remetente)
    {
        static Associacao Revisar(string motivo) => new(null, FuncaoPasta.Comum, motivo);
        if (marcas.Length > 1 || marcas.Any(f => !Recuperaveis.Contains(f)))
            return Revisar("Pasta especial ou ambígua. Revise a origem.");
        if (!MailboxAddress.TryParse(remetente, out var autor) || string.IsNullOrEmpty(autor.Domain))
            return Revisar("Revise o remetente.");
        var todas = contas.ToArray();
        var possiveis = todas.Where(c => c.Minha(autor.Address)).ToArray();
        if (possiveis.Length != 1) return Revisar("Não há uma única conta de origem.");
        var conta = possiveis[0];
        var candidatos = new List<(string Conta, FuncaoPasta Funcao)>();
        foreach (var c in todas)
        {
            if (c.Nome.Length == 0 || !pasta.EndsWith("-" + c.Nome, StringComparison.OrdinalIgnoreCase)) continue;
            var prefixo = pasta[..^(c.Nome.Length + 1)];
            foreach (var funcao in Recuperaveis)
            {
                var remoto = c.Pastas.GetValueOrDefault(funcao);
                if (CorreioMailKit.NomeConhecido(prefixo) == funcao ||
                    remoto != null && Igual.Equals(remoto.Split('/', '.')[^1], prefixo))
                    candidatos.Add((c.Id, funcao));
            }
        }
        if (candidatos.Count > 0)
        {
            if (candidatos.Count != 1 || !raiz || candidatos[0].Conta != conta.Id ||
                marcas.Length == 1 && candidatos[0].Funcao != marcas[0])
                return Revisar("Nome de recuperação ambíguo. Confira a conta.");
            var funcao = candidatos[0].Funcao;
            return new(conta.Id, funcao, $"Confira {conta.Nome} e a pasta de {funcao}.");
        }
        if (marcas.Length != 1) return Revisar("Selecione a conta e a pasta após revisar.");
        return new(conta.Id, marcas[0], $"Confira {conta.Nome} e a pasta de {marcas[0]}.");

    }

    sealed class LeitorMbox(Stream entrada) : MimeParser(entrada, MimeFormat.Mbox, MimeContentStorage.Source)
    {
        public long Inicio { get; private set; } = -1;
        protected override void OnMboxMarkerEnd(long beginOffset, int lineNumber, long endOffset, CancellationToken ct) =>
            Inicio = endOffset;
    }

    internal async Task LerLocaisAsync(string backup, IReadOnlyList<EntradaPerfil> arquivos, CancellationToken ct)
    {
        var pastasLocais = new HashSet<string>(Igual) { "Mail" };
        foreach (var servidor in Identificadores(PrefixoServidor))
        {
            var prefixo = PrefixoServidor + servidor + ".";
            if (Valor(prefixo + "type") is not ("none" or "pop3")) continue;
            var relativo = Relativo(Valor(prefixo + "directory-rel", Valor(prefixo + "directory")));
            if (relativo != null) pastasLocais.Add(Path.GetRelativePath(Raiz, relativo).Replace('\\', '/'));
        }
        foreach (var entrada in arquivos)
        {
            ct.ThrowIfCancellationRequested();
            var nome = entrada.Relativo.Replace('\\', '/');
            if (entrada.Tamanho == 0 || nome.StartsWith("ImapMail/", StringComparison.OrdinalIgnoreCase)) continue;
            var eml = nome.EndsWith(".eml", StringComparison.OrdinalIgnoreCase);
            if (!eml && !pastasLocais.Any(p => nome.StartsWith(p + "/", StringComparison.OrdinalIgnoreCase))) continue;
            if (nome.EndsWith(".msf", StringComparison.OrdinalIgnoreCase) ||
                nome.EndsWith(".dat", StringComparison.OrdinalIgnoreCase) ||
                nome.EndsWith(".json", StringComparison.OrdinalIgnoreCase)) continue;
            var partes = nome.Split('/');
            var maildir = partes.Length > 2 && partes[^2] is "cur" or "new";
            var pasta = maildir ? partes[^3] : partes[^1];
            var raiz = !nome.Contains(".sbd/", StringComparison.OrdinalIgnoreCase);
            try
            {
                await using var arquivo = File.OpenRead(MigradorCorreio.Resolver(Raiz, entrada.Relativo));
                var prefixo = new byte[(int)Math.Min(5, arquivo.Length)];
                await arquivo.ReadExactlyAsync(prefixo, ct).ConfigureAwait(false);
                arquivo.Position = 0;
                bool mbox = prefixo.AsSpan().SequenceEqual("From "u8);
                if (!mbox && !maildir && !eml) continue;
                if (!mbox)
                {
                    using var mensagem = await MimeMessage.LoadAsync(arquivo, MimeContentStorage.Source, ct)
                        .ConfigureAwait(false);
                    Registrar(mensagem, 0, arquivo.Length);
                }
                else
                {
                    var leitor = new LeitorMbox(arquivo);
                    while (!leitor.IsEndOfStream)
                    {
                        var anterior = leitor.Position;
                        using var mensagem = await leitor.ParseMessageAsync(ct).ConfigureAwait(false);
                        if (leitor.Inicio < anterior || leitor.Position <= leitor.Inicio || leitor.Position > arquivo.Length)
                            throw new InvalidDataException("Não foi possível delimitar a mensagem local.");
                        Registrar(mensagem, leitor.Inicio, leitor.Position - leitor.Inicio);
                    }
                }

                void Registrar(MimeMessage mensagem, long inicio, long bytes)
                {
                    var tipo = CorreioMailKit.NomeConhecido(pasta);
                    var marcas = tipo == FuncaoPasta.Comum ? Array.Empty<FuncaoPasta>() : [tipo];
                    var sugestao = Sugerir(contas, pasta, raiz, marcas, mensagem.From.ToString());
                    if (int.TryParse(mensagem.Headers["X-Mozilla-Status"], NumberStyles.HexNumber, CultureInfo.InvariantCulture,
                        out var estado) && (estado & 8) != 0)
                        sugestao = new(null, FuncaoPasta.Comum, "Marcada para exclusão no perfil anterior. Revise.");
                    var id = Conversas.ChaveLocal(nome, $"{entrada.Sha256}/{inicio}/{bytes}");
                    var assunto = (mensagem.Subject ?? "Sem assunto").ReplaceLineEndings(" ");
                    if (assunto.Length > 512) assunto = assunto[..512] + "…";
                    var item = new ItemLocal(id, pasta, assunto, sugestao.Conta, sugestao.Funcao, sugestao.Motivo, bytes, backup)
                    {
                        Remetente = TextoRelatorio(mensagem.From.ToString()),
                        Data = mensagem.Date != DateTimeOffset.MinValue ? mensagem.Date : null,
                        Etiquetas = TextoRelatorio(mensagem.Headers["X-Mozilla-Keys"]?.Trim() ?? "")
                    };
                    locais.Add(new MensagemLocal(item, entrada.Relativo, inicio, mbox, entrada.Sha256!));
                }
            }
            catch (Exception ex) when (ex is FormatException or InvalidDataException or ArgumentException)
            {
                Avisar("Não foi possível delimitar todas as mensagens locais. A caixa original foi preservada para revisão.");
            }
        }
        if (locais.Count > 0)
            Avisar("Há mensagens ou modelos exclusivamente locais. Exporte cada EML para revisão. Nada foi enviado ou transferido.");
    }
}
