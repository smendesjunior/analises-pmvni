using Xunit;

namespace Pmvni.Agentes.Testes;

public sealed class TemporariosGeminiTestes : IDisposable
{
    readonly DirectoryInfo raiz = Directory.CreateTempSubdirectory("pmvni-retencao-");

    [Fact]
    public void AtivaNaoExpiraEFalhaFicaPor48Horas()
    {
        string arquivo;
        using (var execucao = new TemporariosGemini(raiz.FullName, false))
        {
            arquivo = Path.Combine(execucao.Pasta, "qgis-local.json");
            File.WriteAllText(arquivo, "{}");
            TemporariosGemini.LimparExpirados(raiz.FullName, DateTime.UtcNow.AddDays(5));
            Assert.True(File.Exists(arquivo));
        }
        var agora = DateTime.UtcNow;
        TemporariosGemini.LimparExpirados(raiz.FullName, agora.AddHours(47));
        Assert.True(File.Exists(arquivo));
        TemporariosGemini.LimparExpirados(raiz.FullName, agora.AddHours(49));
        Assert.False(Directory.Exists(Path.GetDirectoryName(arquivo)));
    }

    [Fact]
    public void SucessoComArquivoEmUsoTentaNovamenteSemEsperar48Horas()
    {
        var execucao = new TemporariosGemini(raiz.FullName, false);
        using (File.Create(Path.Combine(execucao.Pasta, "Pacote-Analise-PMVNI.zip")))
        using (execucao)
            execucao.EntregaCompleta = true;
        Assert.True(Directory.Exists(execucao.Pasta));
        TemporariosGemini.LimparExpirados(raiz.FullName, DateTime.UtcNow);
        Assert.False(Directory.Exists(execucao.Pasta));
    }

    [Fact]
    public void PreservaDiagnosticoPerfilEPastasDesconhecidas()
    {
        var execucao = new TemporariosGemini(raiz.FullName, true);
        using (execucao) execucao.EntregaCompleta = true;
        var perfil = raiz.CreateSubdirectory("perfil-webview2");
        var outra = raiz.CreateSubdirectory("execucoes/" + Guid.NewGuid().ToString("N"));
        File.WriteAllText(Path.Combine(outra.FullName, "arquivo.txt"), "original");
        var antiga = raiz.CreateSubdirectory("execucoes/" + Guid.NewGuid().ToString("N"));
        File.WriteAllText(Path.Combine(antiga.FullName, "busca-qgis.json"), "{}");
        TemporariosGemini.LimparExpirados(raiz.FullName, DateTime.UtcNow.AddYears(1));
        Assert.True(Directory.Exists(execucao.Pasta));
        Assert.True(Directory.Exists(perfil.FullName));
        Assert.True(File.Exists(Path.Combine(outra.FullName, "arquivo.txt")));
        Assert.False(Directory.Exists(antiga.FullName));
    }

    [Fact]
    public void LimpaSomenteDownloadsDoWebViewMesmoSemPastaDeExecucoes()
    {
        var download = Path.Combine(raiz.FullName, $"download-{Guid.NewGuid():N}-resposta.json");
        var diagnostico = Path.Combine(raiz.FullName, "diagnostico-dom.json");
        var alheio = Path.Combine(raiz.FullName, "download-manual.json");
        foreach (var arquivo in new[] { download, diagnostico, alheio }) File.WriteAllText(arquivo, "{}");
        TemporariosGemini.LimparExpirados(raiz.FullName, DateTime.UtcNow.AddHours(47));
        Assert.True(File.Exists(download));
        TemporariosGemini.LimparExpirados(raiz.FullName, DateTime.UtcNow.AddHours(49));
        Assert.False(File.Exists(download));
        Assert.False(File.Exists(diagnostico));
        Assert.True(File.Exists(alheio));
    }

    public void Dispose() => raiz.Delete(true);
}
