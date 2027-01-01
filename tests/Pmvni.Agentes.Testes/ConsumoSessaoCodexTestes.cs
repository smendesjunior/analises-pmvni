using System.Text.Json;
using Xunit;

namespace Pmvni.Agentes.Testes;

public class ConsumoSessaoCodexTestes
{
    [Fact]
    public void Cursor_so_reaproveita_linhas_completas_da_mesma_versao_do_rollout()
    {
        using var pasta = Ambiente.PastaDeTeste("cursor-rollout");
        var id = Guid.NewGuid();
        var inicio = DateTimeOffset.Now;
        var sessao = JsonSerializer.SerializeToElement(new { id, inicio = inicio.ToUnixTimeSeconds() });
        var diretorio = Directory.CreateDirectory(Path.Combine(pasta, "sessions", inicio.ToString("yyyy/MM/dd", System.Globalization.CultureInfo.InvariantCulture)));
        var arquivo = Path.Combine(diretorio.FullName, $"rollout-ensaio-{id:D}.jsonl");
        string Linha(long total_tokens) => JsonSerializer.Serialize(new { type = "event_msg",
            payload = new { type = "token_count", info = new { total_token_usage = new { total_tokens } } } });
        var leitor = new ConsumoSessaoCodex(pasta);
        File.WriteAllText(arquivo, Linha(232) + "\n");
        var data = File.GetLastWriteTimeUtc(arquivo);
        Assert.Equal(232, leitor.Ler(sessao)?.Total);
        File.WriteAllText(arquivo + ".novo", Linha(898) + "\n");
        File.SetLastWriteTimeUtc(arquivo + ".novo", data);
        File.Move(arquivo + ".novo", arquivo, true);
        Assert.Equal(898, leitor.Ler(sessao)?.Total);
        File.AppendAllText(arquivo, Linha(999));
        Assert.Equal(898, leitor.Ler(sessao)?.Total);
        File.AppendAllText(arquivo, "\n");
        Assert.Equal(999, leitor.Ler(sessao)?.Total);
        File.WriteAllText(arquivo, Linha(42));
        Assert.Null(leitor.Ler(sessao));
        File.AppendAllText(arquivo, "\n");
        Assert.Equal(42, leitor.Ler(sessao)?.Total);
    }
}
