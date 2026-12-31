using Pmvni.Revisao;

namespace Pmvni.Correio.Testes;

public sealed class AnexosMunicipaisTestes
{
    [Fact]
    public void LimpezaSoRemoveAnexosDeSessoesInterrompidas()
    {
        if (!OperatingSystem.IsWindows()) return;
        var diretorio = Directory.CreateTempSubdirectory("pmvni-sessoes-");
        try
        {
            string Baixado()
            {
                var pasta = diretorio.CreateSubdirectory(Guid.NewGuid().ToString("N"));
                var arquivo = Path.Combine(pasta.FullName, Guid.NewGuid().ToString("N") + ".anexo");
                File.WriteAllText(arquivo, "ensaio");
                return arquivo;
            }
            var anterior = Baixado();
            var ativo = Baixado();
            var externo = Path.Combine(Path.GetDirectoryName(anterior)!, "outro.tmp");
            File.WriteAllText(externo, "manter");
            using (AnexosMunicipais.Reservar(Path.GetDirectoryName(ativo)!))
            {
                AnexosMunicipais.LimparOrfas(diretorio.FullName);
                Assert.True(File.Exists(ativo));
                Assert.False(File.Exists(anterior));
            }
            AnexosMunicipais.LimparOrfas(diretorio.FullName);
            Assert.False(File.Exists(ativo));
            Assert.True(File.Exists(externo));
        }
        finally { diretorio.Delete(true); }
    }

    [Fact]
    public async Task TemporarioEmUsoNaoEscondeComprovanteNemImpedeDesfazer()
    {
        if (!OperatingSystem.IsWindows()) return;
        using var pasta = new Destino();
        string? primeiro = null, segundo = null;
        FileStream? retido = null;
        try
        {
            var copia = await AnexosMunicipais.SalvarAsync(pasta.Raiz, () =>
            {
                retido ??= File.Open(primeiro!, FileMode.Open, FileAccess.Read, FileShare.Read);
                return pasta.Raiz;
            }, pasta.Processo, pasta.Documentos, [
                Baixar("parecer.pdf", p => primeiro = p),
                Baixar("croqui.png", p => segundo = p)
            ], default);
            Assert.Equal(2, copia.Salvos.Count);
            Assert.All(copia.Salvos, s => Assert.Equal("Conteúdo de ensaio", File.ReadAllText(s.Caminho)));
            Assert.Contains("temporária", Assert.Single(copia.Falhas));
            Assert.True(File.Exists(primeiro));
            Assert.False(File.Exists(segundo));
            var volta = AnexosDoCorreio.Desfazer(copia.Salvos);
            Assert.Equal(2, volta.Apagados);
            Assert.Empty(volta.Mantidos);
        }
        finally
        {
            retido?.Dispose();
            if (primeiro != null)
            {
                File.Delete(primeiro);
                if (segundo != null) File.Delete(segundo);
                if (Directory.Exists(Path.GetDirectoryName(primeiro))) Directory.Delete(Path.GetDirectoryName(primeiro)!);
            }
        }
    }

    [Fact]
    public async Task CancelamentoPreservaARazaoOriginalESoRemoveOQueBaixou()
    {
        if (!OperatingSystem.IsWindows()) return;
        using var pasta = new Destino();
        using var cts = new CancellationTokenSource();
        string? baixado = null, outro = null;
        try
        {
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                AnexosMunicipais.SalvarAsync(pasta.Raiz, () => pasta.Raiz, pasta.Processo, pasta.Documentos, [
                    Baixar("cancelar.pdf", caminho =>
                    {
                        baixado = caminho;
                        outro = Path.Combine(Path.GetDirectoryName(caminho)!, "outro.tmp");
                        File.WriteAllText(outro, "Preservar");
                        cts.Cancel();
                    })
                ], cts.Token));
            Assert.False(Directory.Exists(pasta.Documentos));
            Assert.False(File.Exists(baixado));
            Assert.Equal("Preservar", File.ReadAllText(outro!));
        }
        finally
        {
            if (outro != null)
            {
                File.Delete(outro);
                if (Directory.Exists(Path.GetDirectoryName(outro))) Directory.Delete(Path.GetDirectoryName(outro)!);
            }
        }
    }

    [Fact]
    public async Task FalhaParcialDeDownloadMantemAsDemaisCopiasELimpaTemporarios()
    {
        if (!OperatingSystem.IsWindows()) return;
        using var pasta = new Destino();
        string? temporario = null;
        var copia = await AnexosMunicipais.SalvarAsync(pasta.Raiz, () => pasta.Raiz, pasta.Processo, pasta.Documentos, [
            new("faltou.pdf", (_, _) => throw new IOException("Simulação")),
            Baixar("parecer.pdf", p => temporario = p)
        ], default);
        Assert.Contains("faltou.pdf", Assert.Single(copia.Falhas));
        Assert.Equal("Conteúdo de ensaio", File.ReadAllText(Assert.Single(copia.Salvos).Caminho));
        Assert.False(Directory.Exists(Path.GetDirectoryName(temporario)));
    }

    [Fact]
    public async Task TrocaDaRaizEntreDownloadECopiaAbortaSemCriarDestino()
    {
        if (!OperatingSystem.IsWindows()) return;
        using var pasta = new Destino();
        using var outra = new Destino();
        string? temporario = null;
        await Assert.ThrowsAsync<IOException>(() => AnexosMunicipais.SalvarAsync(pasta.Raiz,
            () => outra.Raiz, pasta.Processo, pasta.Documentos,
            [Baixar("parecer.pdf", p => temporario = p)], default));
        Assert.False(Directory.Exists(pasta.Documentos));
        Assert.False(Directory.Exists(outra.Documentos));
        Assert.False(Directory.Exists(Path.GetDirectoryName(temporario)));
    }

    static ArquivoRecebido Baixar(string nome, Action<string> caminho) => new(nome, async (fluxo, ct) =>
    {
        caminho(((FileStream)fluxo).Name);
        await fluxo.WriteAsync("Conteúdo de ensaio"u8.ToArray(), ct);
    });

    sealed class Destino : IDisposable
    {
        public string Raiz { get; } = Directory.CreateTempSubdirectory("PMVNI-Anexos-Teste-").FullName;
        public string Processo { get; }
        public string Documentos => Path.Combine(Processo, "DOCUMENTOS");

        public Destino() => Processo = Directory.CreateDirectory(Path.Combine(Raiz, "3210-2026")).FullName;

        public void Dispose()
        {
            if (Directory.Exists(Documentos))
            {
                File.Delete(Path.Combine(Documentos, "parecer.pdf"));
                File.Delete(Path.Combine(Documentos, "croqui.png"));
                Directory.Delete(Documentos);
            }
            Directory.Delete(Processo);
            Directory.Delete(Raiz);
        }
    }
}
