using System.Text.Json;

namespace Pmvni.Correio.Migracao;

public sealed partial class MigradorCorreio
{
    const string AplicativoAnterior = "Editor-5.7.8-Correio-1/Correio";
    internal bool AplicativoAnteriorPresente => Directory.Exists(Path.Combine(raiz, AplicativoAnterior));

    internal static bool PodeArquivarAplicativoAnterior(CentralCorreio central, RelatorioMigracao? relatorio) =>
        relatorio is { Encontrado: true, Contas.Length: > 0, TodasAsContasReconhecidas: not false } &&
        central.Opcoes.ImportacaoCorreio is { } nome && nome == Path.GetFileName(relatorio.Backup) &&
        relatorio.Contas.All(item => item.Id.Length > 0 &&
            central.Opcoes.Contas.Any(c => c.Ativa && c.Id == item.Id &&
                c.Endereco.Equals(item.Endereco, StringComparison.OrdinalIgnoreCase)) &&
            central.EstadoAtual(item.Id)?.Aviso.Online == true);

    /// <summary>Retira apenas o programa do complemento PMVNI após a confirmação de todas as caixas.
    /// O perfil original, o tema e o marcador permanecem no lugar. A mudança de pasta é reversível.</summary>
    internal Task<bool> ArquivarAplicativoAnteriorAsync(CentralCorreio central, CancellationToken ct) =>
        Task.Run(async () =>
        {
            await Fila.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                if (central.Opcoes.ImportacaoCorreio is not { } nome) return false;
                for (var pasta = Directory.GetParent(raiz); pasta != null; pasta = pasta.Parent)
                    Verificar(pasta.FullName);
                var origem = Resolver(raiz, AplicativoAnterior);
                if (!Directory.Exists(origem)) return false;
                if (!string.Equals(Directory.GetParent(raiz)?.Name, "PMVNI", StringComparison.OrdinalIgnoreCase) ||
                    !central.Cofre.DiretorioPrivado.Equals(Resolver(raiz, "Nativo"), StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("A instalação anterior não corresponde a esta central de e-mail.");

                var backup = PastaBackup(nome);
                var relatorio = await UltimoAsync(central, ct).ConfigureAwait(false);
                if (relatorio == null || relatorio.Backup != backup || !PodeArquivarAplicativoAnterior(central, relatorio))
                    return false;

                var inventario = await new CofreCorreio(backup).LerAsync<EntradaPerfil[]>(ChaveInventario, ct)
                    .ConfigureAwait(false);
                // Os hashes foram conferidos na importação. Detectar mudanças posteriores sem reler os corpos.
                var copia = Resolver(backup, "Perfil");
                bool Confere(EntradaPerfil[] itens, string pasta) =>
                    itens.Select(i => i with { Sha256 = null }).SequenceEqual(Inventariar(pasta, ct));
                if (inventario is not { Length: > 0 } || inventario.Any(i => !i.Pasta && i.Sha256?.Length != 64) ||
                    !Confere(inventario, copia) || !Confere(inventario, perfil))
                    throw new InvalidDataException("O perfil ou a cópia de segurança mudou. O programa anterior foi preservado.");
                if (relatorio.TodasAsContasReconhecidas == null)
                {
                    var leitor = new LeitorDePerfil(copia, perfil);
                    await leitor.LerContasAsync(somenteInventario: true, ct).ConfigureAwait(false);
                    var revisao = leitor.Relatorio(backup, inventario);
                    if (revisao.Contas.Length != relatorio.Contas.Length ||
                        !PodeArquivarAplicativoAnterior(central, revisao)) return false;
                }

                using var marcador = File.OpenRead(Resolver(raiz, "correio-pmvni-v1.json"));
                ConferirPacoteAnterior(marcador, origem, ct);
                if (!PodeArquivarAplicativoAnterior(central, relatorio)) return false;
                var destino = Resolver(PastaBackup(nome), "Thunderbird-PMVNI");
                // No Windows a abertura exclusiva para escrita falha se o executável estiver em uso.
                // Fechar o arquivo antes da mudança de pasta, sem escrever ou encerrar nenhum processo.
                using (File.Open(Resolver(origem, "thunderbird.exe"), FileMode.Open, FileAccess.ReadWrite, FileShare.None)) { }
                ct.ThrowIfCancellationRequested();
                Directory.Move(Resolver(raiz, AplicativoAnterior), destino);
                return true;
            }
            finally { Fila.Release(); }
        }, ct);

    static void ConferirPacoteAnterior(FileStream marcador, string origem, CancellationToken ct)
    {
        const string erro = "Não foi possível identificar o aplicativo do pacote de e-mail anterior. Os arquivos foram preservados.";
        if (marcador.Length > 64 * 1024) throw new InvalidDataException(erro);
        try
        {
            using var leitor = new StreamReader(marcador, leaveOpen: true);
            using var doc = JsonDocument.Parse(leitor.ReadToEnd());
            if (doc.RootElement.ValueKind != JsonValueKind.Object ||
                !doc.RootElement.TryGetProperty("pacoteSha256", out var hash) || hash.ValueKind != JsonValueKind.String ||
                hash.GetString() is not { Length: 64 } texto || !texto.All(Uri.IsHexDigit))
                throw new InvalidDataException(erro);
        }
        catch (JsonException) { throw new InvalidDataException(erro); }
        var ini = new FileInfo(Resolver(origem, "application.ini"));
        if (!ini.Exists || ini.Length > 64 * 1024 ||
            !File.ReadLines(ini.FullName).Any(l => l.Trim().Equals("Name=Thunderbird", StringComparison.OrdinalIgnoreCase)))
            throw new InvalidDataException(erro);
        // O pacote não pode conter junções nem outro perfil de usuário.
        foreach (var entrada in Inventariar(origem, ct))
            if (Path.GetFileName(entrada.Relativo).ToLowerInvariant() is "prefs.js" or "logins.json" or "key4.db")
                throw new InvalidDataException(erro);
    }
}
