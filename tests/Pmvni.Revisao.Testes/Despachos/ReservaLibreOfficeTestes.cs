using Xunit;

namespace Pmvni.Revisao.Testes.DespachosTestes;

[Collection("Ambiente")]
public sealed class ReservaLibreOfficeTestes
{
    [Fact]
    public void Perfil_profundo_tem_reserva_reutilizavel_e_limpa_apenas_as_orfas()
    {
        using var pasta = Ambiente.PastaDeTeste("reserva-lo");
        var temporaria = Directory.CreateTempSubdirectory("lo-");
        var antes = Environment.GetEnvironmentVariable("TMP");
        try
        {
            Environment.SetEnvironmentVariable("TMP", temporaria.FullName);
            var reservas = Directory.CreateDirectory(Path.Combine(temporaria.FullName, "pmvni-lo"));
            string Reserva(string nome, string origem)
            {
                var dir = Directory.CreateDirectory(Path.Combine(reservas.FullName, nome)).FullName;
                File.WriteAllText(dir + ".origem", origem);
                return dir;
            }
            var preservada = Reserva("outra-janela", pasta);
            var orfa = Reserva("removida", Path.Combine(pasta, "antiga"));
            var raizPerfil = Path.Combine(pasta, string.Join(Path.DirectorySeparatorChar, Enumerable.Repeat("1234567", 22)));
            var simulado = Path.Combine(pasta, "soffice.cmd");
            File.WriteAllText(simulado, "@echo off\r\necho Error: documento ficticio invalido 1>&2\r\nexit /b 7\r\n");
            var docx = Path.Combine(pasta, "arquivo.docx");
            File.WriteAllBytes(docx, [1, 2, 3]);
            var conv = new ConversorLibreOffice(simulado, raizPerfil: raizPerfil);
            var falha = conv.Converter(docx, Path.Combine(pasta, "edicao"), CancellationToken.None);
            Assert.Equal("CONVERSAO_FALHOU", falha.Motivo);
            Assert.Contains("documento ficticio invalido", falha.Detalhe);
            Assert.Null(falha.Pdf);
            Assert.True(Directory.Exists(preservada));
            Assert.False(Directory.Exists(orfa));
            Assert.False(File.Exists(orfa + ".origem"));
            var origem = Assert.Single(Directory.EnumerateFiles(reservas.FullName, "*.origem"), p => File.ReadAllText(p) == raizPerfil);
            Assert.True(Directory.Exists(origem[..^".origem".Length]));
            Assert.False(File.Exists(ConversorLibreOffice.ArquivoPid(raizPerfil)));
        }
        finally
        {
            Environment.SetEnvironmentVariable("TMP", antes);
            temporaria.Delete(true);
        }
    }
}
