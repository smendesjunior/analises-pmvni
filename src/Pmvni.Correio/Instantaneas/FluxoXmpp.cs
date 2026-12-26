using System.Xml;
using System.Xml.Linq;

namespace Pmvni.Correio.Instantaneas;

/// <summary>O fluxo XMPP fica aberto durante a sessão. Limitar a leitura de cada elemento em vez de
/// materializar um documento XML inteiro. Uma nova raiz começa após STARTTLS e após SASL.</summary>
internal sealed class FluxoXmpp : IDisposable
{
    internal static readonly XNamespace Fluxos = "http://etherx.jabber.org/streams";
    readonly Leitura origem;
    readonly XmlReader leitor;
    bool abriu;

    internal FluxoXmpp(Stream rede)
    {
        origem = new Leitura(rede);
        leitor = XmlReader.Create(origem, new XmlReaderSettings
        {
            Async = true, CloseInput = false, XmlResolver = null, DtdProcessing = DtdProcessing.Prohibit,
            IgnoreComments = true, IgnoreProcessingInstructions = true, NameTable = new NomesDaSessao()
        });
    }

    internal async Task<XElement> ReceberAsync(CancellationToken ct)
    {
        origem.Reiniciar(ct);
        while (await leitor.ReadAsync().ConfigureAwait(false))
        {
            ct.ThrowIfCancellationRequested();
            if (leitor.NodeType != XmlNodeType.Element) continue;
            if (!abriu)
            {
                if (leitor.Depth != 0 || leitor.LocalName != "stream" || leitor.NamespaceURI != Fluxos.NamespaceName ||
                    leitor.IsEmptyElement)
                    throw new InvalidDataException("A abertura do fluxo XMPP não foi reconhecida.");
                abriu = true;
                continue;
            }
            if (leitor.Depth != 1) throw new InvalidDataException("O servidor retornou um elemento inesperado.");
            using var unidade = leitor.ReadSubtree();
            var item = await XElement.LoadAsync(unidade, LoadOptions.PreserveWhitespace, ct).ConfigureAwait(false);
            if (item.Name == Fluxos + "error") throw new IOException("O servidor XMPP encerrou o fluxo com erro.");
            return item;
        }
        throw new EndOfStreamException("O servidor XMPP encerrou a conexão.");
    }

    public void Dispose() => leitor.Dispose();

    // O XmlReader mantém os nomes de elementos e espaços de nomes até o fim do fluxo.
    // Limite o dicionário de extensões sem limitar o número de mensagens de uma conexão.
    sealed class NomesDaSessao : NameTable
    {
        int disponivel = 64 * 1024;

        void Reservar(int tamanho)
        {
            if (tamanho > disponivel - 16)
                throw new InvalidDataException("Há nomes de extensões em excesso na sessão XMPP.");
            disponivel -= tamanho + 16;
        }

        public override string Add(string valor)
        {
            if (Get(valor) is { } existente) return existente;
            Reservar(valor.Length);
            return base.Add(valor);
        }

        public override string Add(char[] valor, int inicio, int tamanho)
        {
            if (Get(valor, inicio, tamanho) is { } existente) return existente;
            Reservar(tamanho);
            return base.Add(valor, inicio, tamanho);
        }
    }

    sealed class Leitura(Stream origem) : Stream
    {
        const int Limite = 256 * 1024;
        int restante;
        CancellationToken vida;
        internal void Reiniciar(CancellationToken ct) { vida = ct; restante = Limite; }
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken ct) =>
            ReadAsync(buffer.AsMemory(offset, count), ct).AsTask();
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default)
        {
            ct.ThrowIfCancellationRequested();
            if (restante == 0) throw new InvalidDataException("O servidor XMPP excedeu o limite de leitura por mensagem.");
            int total = await origem.ReadAsync(buffer[..Math.Min(restante, buffer.Length)], vida).ConfigureAwait(false);
            restante -= total;
            return total;
        }
    }
}
