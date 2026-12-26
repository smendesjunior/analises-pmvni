using System.Security.Cryptography;

namespace Pmvni.Correio.Migracao;

public sealed partial class MigradorCorreio
{
    static string ChaveAssinatura(AssinaturaPendente item) =>
        BaseMigracao + "assinaturas/" + Conversas.ChaveLocal(item.ContaId, item.Endereco);

    static bool Pendente(Preferencias preferencias, AssinaturaPendente item)
    {
        var identidades = preferencias.Contas.Where(c => c.Id == item.ContaId).SelectMany(c => c.Identidades)
            .Where(i => i.Endereco.Equals(item.Endereco, StringComparison.OrdinalIgnoreCase)).ToArray();
        return identidades.Length == 1 && AssinaturasAnteriores.Estado(identidades[0]) == item.EstadoOriginal;
    }

    /// <summary>Usa exclusivamente o fluxo escolhido pelo usuário. O nome identifica o formato,
    /// nunca abre caminhos externos ou recursos adjacentes especificados dentro do HTML.</summary>
    public async Task RecuperarAssinaturaAsync(CentralCorreio central, AssinaturaPendente item, string nomeArquivo,
        Stream streamSelecionado, CancellationToken ct)
    {
        await Fila.WaitAsync(ct).ConfigureAwait(false);
        try { await AplicarAssinaturaAsync(central, item, nomeArquivo, streamSelecionado, ct).ConfigureAwait(false); }
        finally { Fila.Release(); }
        if (central.Ativa(item.ContaId)) await central.SincronizarContasAsync(ct).ConfigureAwait(false);
    }

    async Task AplicarAssinaturaAsync(CentralCorreio central, AssinaturaPendente item, string nomeArquivo,
        Stream streamSelecionado, CancellationToken ct)
    {
        var relatorio = await UltimoAsync(central, ct).ConfigureAwait(false);
        if (relatorio == null || !relatorio.AssinaturasPendentes.Contains(item))
            throw new InvalidOperationException("A assinatura foi modificada ou não está mais pendente de recuperação.");
        var resultado = await AssinaturasAnteriores.ArquivoAsync(Path.GetFileName(nomeArquivo), streamSelecionado,
            null, ct).ConfigureAwait(false);
        if (resultado.Incompleta || string.IsNullOrWhiteSpace(resultado.Conteudo))
            throw new InvalidDataException("Selecione uma assinatura com texto ou imagens já incorporadas no arquivo.");
        await central.AlterarAsync(p =>
        {
            if (p.ImportacaoCorreio != Path.GetFileName(relatorio.Backup) || !Pendente(p, item))
                throw new InvalidOperationException("A identidade mudou. Confira o relatório antes de substituir a assinatura.");
            return p with
            {
                Contas = p.Contas.Select(c => c.Id != item.ContaId ? c : c with
                {
                    Identidades = c.Identidades.Select(i =>
                        !i.Endereco.Equals(item.Endereco, StringComparison.OrdinalIgnoreCase) ? i : i with
                        {
                            Assinatura = resultado.Conteudo, AssinaturaHtml = resultado.Html
                        }).ToArray()
                }).ToArray()
            };
        }, ct).ConfigureAwait(false);
        // O conteúdo escolhido pode coincidir byte a byte com o texto alternativo do perfil.
        // A confirmação não altera o relatório original nem depende de uma diferença de conteúdo.
        await new CofreCorreio(relatorio.Backup).GravarAsync(ChaveAssinatura(item), item.EstadoOriginal,
            CancellationToken.None).ConfigureAwait(false);
    }

    /// <summary>Exporta somente a ocorrência escolhida da cópia de segurança. Não envia nem move mensagens.</summary>
    public async Task SalvarLocalAsync(ItemLocal item, Stream destino, CancellationToken ct)
    {
        if (!destino.CanWrite) throw new ArgumentException("O destino do EML precisa permitir gravação.");
        var copia = PastaBackup(Path.GetFileName(item.Backup));
        if (!copia.Equals(item.Backup, StringComparison.OrdinalIgnoreCase) || !Directory.Exists(copia))
            throw new InvalidDataException("Cópia de origem inválida.");
        var indice = await new CofreCorreio(copia).LerAsync<MensagemLocal[]>(ChaveLocais, ct).ConfigureAwait(false);
        var registro = indice?.SingleOrDefault(m => m.Item == item)
            ?? throw new InvalidDataException("A mensagem selecionada não consta no inventário protegido.");
        string caminho = Resolver(Resolver(copia, "Perfil"), registro.Arquivo);
        await using var origem = new FileStream(caminho, FileMode.Open, FileAccess.Read, FileShare.Read, Bloco,
            FileOptions.Asynchronous | FileOptions.SequentialScan);
        if (registro.Inicio < 0 || item.Bytes < 1 || item.Bytes > origem.Length - registro.Inicio ||
            Convert.ToHexString(await SHA256.HashDataAsync(origem, ct).ConfigureAwait(false)) != registro.Sha256)
            throw new InvalidDataException("A integridade da mensagem local não foi confirmada. Nada foi extraído.");
        origem.Position = registro.Inicio;
        if (!registro.Mbox)
        {
            if (origem.Length != item.Bytes || registro.Inicio != 0) throw new InvalidDataException();
            await origem.CopyToAsync(destino, Bloco, ct).ConfigureAwait(false);
            return;
        }
        await CopiarMboxAsync(origem, item.Bytes, destino, ct).ConfigureAwait(false);
    }

    internal static async Task CopiarMboxAsync(Stream origem, long restante, Stream destino, CancellationToken ct)
    {
        // No mboxrd uma linha "From " recebe um '>' adicional. Remover só esse caractere,
        // mesmo quando a palavra ou seus sinais de citação atravessam o limite de um bloco.
        var entrada = new byte[Bloco];
        var saida = new byte[Bloco + 8];
        var marcador = "From "u8.ToArray();
        bool inicio = true;
        int pendente = -1;
        while (restante > 0)
        {
            int lidos = await origem.ReadAsync(entrada.AsMemory(0, (int)Math.Min(restante, Bloco)), ct).ConfigureAwait(false);
            if (lidos == 0) throw new EndOfStreamException();
            restante -= lidos;
            int n = 0;
            for (int i = 0; i < lidos; i++)
            {
                byte b = entrada[i];
                if (inicio && b == '>' && pendente <= 0)
                {
                    if (pendente == 0) saida[n++] = b;
                    pendente = 0;
                    continue;
                }
                if (pendente >= 0)
                {
                    if (b == marcador[pendente])
                    {
                        pendente++;
                        if (pendente < marcador.Length) continue;
                        marcador.CopyTo(saida, n);
                        n += marcador.Length;
                        pendente = -1;
                        inicio = false;
                        continue;
                    }
                    saida[n++] = (byte)'>';
                    Array.Copy(marcador, 0, saida, n, pendente);
                    n += pendente;
                    pendente = -1;
                }
                saida[n++] = b;
                inicio = b == '\n';
            }
            if (restante == 0 && pendente >= 0)
            {
                saida[n++] = (byte)'>';
                Array.Copy(marcador, 0, saida, n, pendente);
                n += pendente;
            }
            await destino.WriteAsync(saida.AsMemory(0, n), ct).ConfigureAwait(false);
        }
    }
}
