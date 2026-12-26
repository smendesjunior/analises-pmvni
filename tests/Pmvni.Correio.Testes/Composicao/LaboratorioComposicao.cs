namespace Pmvni.Correio.Testes.Composicao;

internal sealed class LaboratorioComposicao : IDisposable
{
    public static Conta Conta => new("interno", "editor@editor.invalid",
        new("imap.editor.invalid", 993, "editor@editor.invalid"), new("smtp.editor.invalid", 465, "editor@editor.invalid"))
    {
        Identidades = [new("Titular", "editor@editor.invalid"), new("Alternativa", "alias@editor.invalid", "Cumprimentos,\nEquipe")]
    };
    public static byte[] Pixel => Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNk+A8AAQUBAScY42YAAAAASUVORK5CYII=");
    public string Pasta { get; } = Path.Combine(Path.GetTempPath(), "PMVNI-Composicao-" + Guid.NewGuid().ToString("N"));
    public CofreCorreio Cofre { get; }
    public LaboratorioComposicao() => Cofre = new(Pasta);
    public void Dispose()
    {
        if (Directory.Exists(Pasta)) Directory.Delete(Pasta, true);
    }
}
