using System.IO.Compression;
using Pmvni.Correio.Composicao;

namespace Pmvni.Correio.Testes.Composicao;

public class ArquivosECartoesTestes
{
    [Fact]
    public async Task AnexoEmFluxoMantemConteudoDaInclusaoComCursoresIndependentes()
    {
        using var lab = new LaboratorioComposicao();
        var original = Path.Combine(lab.Pasta, "relatorio.bin");
        await using (var arquivo = new FileStream(original, FileMode.CreateNew, FileAccess.Write))
        {
            arquivo.SetLength(24 * 1024 * 1024);
            arquivo.WriteByte(37);
            arquivo.Position = arquivo.Length - 1;
            arquivo.WriteByte(73);
        }
        using var anexo = await ArquivoDaMensagem.AbrirAsync(lab.Cofre, original, false, null, null, default);
        await File.WriteAllTextAsync(original, "arquivo substituído");
        using var a = anexo.AbrirLeitura();
        using var b = anexo.AbrirLeitura();
        anexo.Dispose();
        Assert.Throws<ObjectDisposedException>(() => anexo.AbrirLeitura());
        Assert.Equal(37, a.ReadByte());
        Assert.Equal(37, b.ReadByte());
        b.Seek(-1, SeekOrigin.End);
        Assert.Equal(73, b.ReadByte());
        Assert.Equal(0, a.ReadByte());
        Assert.Equal(24 * 1024 * 1024, anexo.Tamanho);
        a.Dispose();
        b.Dispose();
        Assert.Equal(original, Assert.Single(Directory.GetFiles(lab.Pasta)));
    }

    [Fact]
    public async Task LimiteECancelamentoNaoDeixamArquivo()
    {
        using var lab = new LaboratorioComposicao();
        var caminho = Path.Combine(lab.Pasta, "teste.txt");
        await File.WriteAllTextAsync(caminho, "correspondência fictícia");
        await Assert.ThrowsAsync<AvisoComposicao>(() => ArquivoDaMensagem.AbrirAsync(lab.Cofre, caminho, false, 2, null, default));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => ArquivoDaMensagem.AbrirAsync(lab.Cofre, caminho, false, null, null, new(true)));
        Assert.Equal(caminho, Assert.Single(Directory.GetFiles(lab.Pasta)));
        Assert.Equal("teste.pdf", ArquivoDaMensagem.NomeSeguro(@"..\subpasta/teste.pdf"));
        Assert.Equal("fatura.exe", ArquivoDaMensagem.NomeSeguro("fatura\u202e.exe"));
    }

    [Fact]
    public async Task MigraSomenteRecursosPermitidosSemAvaliarScriptsNemDuplicarImagens()
    {
        using var lab = new LaboratorioComposicao();
        using var pacote = new MemoryStream();
        using (var zip = new ZipArchive(pacote, ZipArchiveMode.Create, true))
        {
            using (var js = new StreamWriter(zip.CreateEntry("api.js").Open()))
                await js.WriteAsync("""
                throw new Error("Não executar");
                function installInstitutionalSignatures(w) {
                  const entries = [["Analista de Teste","Revisora","01_Nome.png"]];
                  function linesFor() { return [name, role, "Setor fictício"]; }
                }
                """);
            foreach (var nome in new[] { "assinaturas/01_Nome.png", "assinaturas/../ignorar.png", "outra/foto.png", "assinaturas/falso.jpg" })
            {
                using var png = zip.CreateEntry(nome).Open();
                await png.WriteAsync(LaboratorioComposicao.Pixel);
            }
        }
        for (int i = 0; i < 2; i++)
        {
            pacote.Position = 0;
            Assert.Equal(1, await CartoesInstitucionais.ImportarAsync(lab.Cofre, pacote));
        }
        var cartao = Assert.Single(await CartoesInstitucionais.ListarAsync(lab.Cofre, default));
        Assert.Equal("Analista de Teste", cartao.Nome);
        Assert.Equal("Atenciosamente,\nAnalista de Teste\nRevisora\nSetor fictício", cartao.Texto);
        using var foto = await CartoesInstitucionais.AbrirAsync(lab.Cofre, cartao, default);
        Assert.NotNull(foto);
        Assert.Contains("cid:" + foto.Cid, cartao.CorpoHtml(foto.Cid));
        Assert.Equal(LaboratorioComposicao.Pixel.Length, foto.Tamanho);
    }
}
