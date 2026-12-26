using MailKit.Security;

namespace Pmvni.Correio.Instantaneas;

// RFC 2812 e 7194. Não há modo sem TLS. As credenciais só trafegam em SASL.
internal sealed class SessaoIrc(PerfilConversa perfil, CancellationToken vida, byte[]? certificado) :
    SessaoInstantanea(perfil, vida, certificado)
{
    readonly byte[] entrada = new byte[8192];
    int inicio, fim;
    string apelido = perfil.Servidor.Usuario;
    sealed record Comando(string Autor, string Nome, string[] Args, string Texto);

    Task LinhaAsync(string linha, CancellationToken ct)
    {
        if (linha.Any(c => c is '\0' or '\r' or '\n') || Utf8.GetByteCount(linha) > 510)
            throw new ArgumentException("A linha IRC excede 512 bytes com o destinatário. Divida o texto e tente novamente.");
        return EscreverAsync(linha + "\r\n", ct);
    }

    async Task<string> ProximaAsync(CancellationToken ct)
    {
        while (true)
        {
            ct.ThrowIfCancellationRequested();
            int quebra = Array.IndexOf(entrada, (byte)'\n', inicio, fim - inicio);
            if (quebra >= 0)
            {
                string linha = Utf8.GetString(entrada, inicio, quebra - inicio).TrimEnd('\r');
                inicio = quebra + 1;
                if (linha.Length > 0) return linha;
                continue;
            }
            if (inicio > 0)
            {
                Buffer.BlockCopy(entrada, inicio, entrada, 0, fim - inicio);
                fim -= inicio;
                inicio = 0;
            }
            if (fim == entrada.Length) throw new InvalidDataException("Linha IRC muito extensa.");
            int lidos = await Rede.ReadAsync(entrada.AsMemory(fim), ct).ConfigureAwait(false);
            if (lidos == 0) throw new EndOfStreamException("O servidor IRC encerrou a conexão.");
            fim += lidos;
        }
    }

    async Task<Comando> ComandoAsync(CancellationToken ct)
    {
        while (true)
        {
            string linha = await ProximaAsync(ct).ConfigureAwait(false);
            if (linha.StartsWith('@')) linha = linha[(linha.IndexOf(' ') + 1)..].TrimStart();
            string autor = "";
            if (linha.StartsWith(':'))
            {
                int fimAutor = linha.IndexOf(' ');
                if (fimAutor < 2) continue;
                autor = linha[1..fimAutor].Split('!')[0];
                linha = linha[(fimAutor + 1)..].TrimStart();
            }
            int separador = linha.IndexOf(" :", StringComparison.Ordinal);
            string texto = separador >= 0 ? linha[(separador + 2)..] : "";
            var partes = (separador >= 0 ? linha[..separador] : linha).Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (partes.Length == 0) continue;
            switch (partes[0])
            {
                case "ERROR": throw new IOException("O servidor IRC encerrou a conexão.");
                case "PING":
                    await LinhaAsync("PONG :" + (texto.Length > 0 ? texto : partes.Last()), ct).ConfigureAwait(false);
                    continue;
                default: return new(autor, partes[0], partes[1..], texto);
            }
        }
    }

    protected override async Task AutenticarAsync(string senha, CancellationToken ct)
    {
        var sasl = senha.Length > 0;
        bool aceito = !sasl, anunciado = false, aguardando = false;
        if (sasl) await LinhaAsync("CAP LS 302", ct).ConfigureAwait(false);
        await LinhaAsync("NICK " + apelido, ct).ConfigureAwait(false);
        await LinhaAsync($"USER {apelido} 0 * :{apelido}", ct).ConfigureAwait(false);
        while (true)
        {
            var cmd = await ComandoAsync(ct).ConfigureAwait(false);
            switch (cmd.Nome)
            {
                case "001" when aceito:
                    apelido = cmd.Args.FirstOrDefault() ?? apelido;
                    return;
                case "CAP" when sasl && cmd.Args.ElementAtOrDefault(1) == "LS":
                    anunciado |= cmd.Texto.Split(' ').Any(c => c == "sasl" ||
                        c.StartsWith("sasl=", StringComparison.Ordinal) && c[5..].Split(',').Contains("PLAIN"));
                    if (cmd.Args.Last() == "*") break;
                    if (!anunciado) throw new InvalidOperationException("O servidor não oferece SASL PLAIN por TLS.");
                    await LinhaAsync("CAP REQ :sasl", ct).ConfigureAwait(false);
                    break;
                case "CAP" when sasl && anunciado && cmd.Args.ElementAtOrDefault(1) == "ACK" &&
                    cmd.Texto.Split(' ').Contains("sasl"):
                    await LinhaAsync("AUTHENTICATE PLAIN", ct).ConfigureAwait(false);
                    aguardando = true;
                    break;
                case "AUTHENTICATE" when aguardando && cmd.Args.FirstOrDefault() == "+":
                    aguardando = false;
                    var mecanismo = new SaslMechanismPlain(apelido, senha);
                    string valor = await mecanismo.ChallengeAsync(null, ct).ConfigureAwait(false);
                    for (int i = 0; i < valor.Length; i += 400)
                        await LinhaAsync("AUTHENTICATE " + valor[i..Math.Min(i + 400, valor.Length)], ct)
                            .ConfigureAwait(false);
                    if (valor.Length % 400 == 0) await LinhaAsync("AUTHENTICATE +", ct).ConfigureAwait(false);
                    break;
                case "903" when sasl:
                    aceito = true;
                    await LinhaAsync("CAP END", ct).ConfigureAwait(false);
                    break;
                case "432" or "433" or "436":
                    throw new InvalidOperationException("O apelido IRC é inválido ou já está em uso.");
                case "001" or "421" or "451" or "462" or "464" or "465" or "904" or "905" or "906" or "907":
                case "CAP" when cmd.Args.Contains("NAK"):
                    throw new InvalidOperationException("O servidor IRC não aceitou a autenticação.");
            }
        }
    }

    protected override async Task<LinhaConversa?> LerAsync(CancellationToken ct)
    {
        var cmd = await ComandoAsync(ct).ConfigureAwait(false);
        var alvo = cmd.Args.FirstOrDefault() ?? cmd.Texto;
        bool sala = alvo.Length > 0 && alvo[0] is '#' or '&';
        var texto = new string(cmd.Texto.Where(c => !char.IsControl(c)).ToArray());
        switch (cmd.Nome)
        {
            case "PRIVMSG" or "NOTICE" when texto.Length > 0:
                return new(cmd.Nome == "PRIVMSG" ? TipoLinha.Recebida : TipoLinha.Aviso,
                    sala ? alvo : cmd.Autor, cmd.Autor, texto, sala);
            case "JOIN" or "PART":
                return new(TipoLinha.Presenca, alvo, cmd.Autor, cmd.Nome == "JOIN" ? "Entrou no canal." : "Saiu do canal.", true);
            case "NICK":
                if (cmd.Autor.Equals(apelido, StringComparison.OrdinalIgnoreCase)) apelido = alvo;
                return new(TipoLinha.Presenca, alvo, cmd.Autor, "Novo apelido · " + alvo);
            case "332" or "353":
                return new(TipoLinha.Aviso, cmd.Args.LastOrDefault() ?? "", cmd.Nome == "332" ? "Tópico" : "No canal",
                    texto, true);
            case "KICK":
                return new(TipoLinha.Aviso, alvo, cmd.Autor, $"Removeu {cmd.Args.ElementAtOrDefault(1)} do canal.", true);
            default:
                if (int.TryParse(cmd.Nome, out int erro) && erro is >= 400 and <= 599)
                    return new(TipoLinha.Erro, cmd.Args.ElementAtOrDefault(1) ?? "", "IRC", $"Erro {erro} · {texto}");
                return null;
        }
    }

    protected override Task MensagemAsync(string destino, string texto, bool sala, CancellationToken ct) =>
        LinhaAsync("PRIVMSG " + destino + " :" + texto, ct);

    protected override Task ParticiparAsync(string sala, bool entrar, CancellationToken ct) =>
        LinhaAsync((entrar ? "JOIN " : "PART ") + sala, ct);
}
