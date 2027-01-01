using System.IO.Compression;
using System.Text;
using Pmvni.App;
using Xunit;

namespace Pmvni.Revisao.Testes;

public sealed class CartoesDoKitTestes
{
    [Fact]
    public void Andamento_preserva_acentos_quando_a_leitura_cai_no_meio_de_um_caractere()
    {
        using var pasta = Ambiente.PastaDeTeste("andamento-kit");
        var arquivo = Path.Combine(pasta, "eventos.jsonl");
        var andamento = new AndamentoDoKit(arquivo);
        Assert.False(andamento.Ler());
        var linha = Encoding.UTF8.GetBytes("{\"t\":\"passo\",\"n\":2,\"total\":1,\"titulo\":\"Instalação\"}\n");
        var corte = Array.IndexOf(linha, (byte)0xc3) + 1;
        using var gravacao = new FileStream(arquivo, FileMode.CreateNew, FileAccess.Write, FileShare.ReadWrite);
        gravacao.Write(linha[..corte]);
        gravacao.Flush();
        Assert.False(andamento.Ler());
        gravacao.Write(linha[corte..]);
        gravacao.Flush();
        Assert.True(andamento.Ler());
        Assert.Equal("Etapa 2 de 2 · Instalação", andamento.Texto);
        gravacao.Write("incompleto\n{\"t\":\"etapa\",\"nome\":\"Correio\",\"situacao\":\"OK\"}\n"u8);
        gravacao.Flush();
        Assert.True(andamento.Ler());
        Assert.Equal("Etapa 2 de 2 · Instalação · Correio: concluído", andamento.Texto);
        Assert.False(andamento.Ler());
    }

    [Fact]
    public void Campos_inesperados_nao_impedem_a_leitura_da_tarefa_e_do_evento_final()
    {
        Assert.Contains("concluída sem pendências",
            ComponentesDoKit.TextoDaTarefa("""{"tarefa":"PMVNI","situacao":"CONCLUIDO"}""", true));
        using var pasta = Ambiente.PastaDeTeste("andamento-kit-tipos");
        var arquivo = Path.Combine(pasta, "eventos.jsonl");
        File.WriteAllLines(arquivo, new[]
        {
            """{"t":"passo","n":"2","total":{},"titulo":"Instalação"}""",
            """{"t":"passo","n":[],"total":3,"titulo":"Incompleto"}""",
            """{"t":"fim","codigo":10}"""
        });
        var andamento = new AndamentoDoKit(arquivo);
        Assert.True(andamento.Ler());
        Assert.Equal("Etapa 2 de 2 · Instalação", andamento.Texto);
        Assert.Equal(10, andamento.CodigoFinal);
    }

    [Fact]
    public void Correio_nativo_nao_cria_cartao_ou_dependencia_de_pacote_do_kit()
    {
        var propriedades = typeof(ComponentesDoKit).GetProperties(
            System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic);
        var componentes = propriedades.Where(p => p.PropertyType == typeof(ComponenteDoKit))
            .Select(p => (ComponenteDoKit)p.GetValue(null)!).ToList();
        Assert.DoesNotContain(componentes, c => c.Id is "correio" or "thunderbird" or "cartoes-fluent");
        foreach (var parte in new[] { "modelos", "pdf", "poppler" })
            Assert.Contains(componentes, c => c.Id == parte && c.Origem == OrigemComponente.Correio);
    }

    [Fact]
    public void Modelos_e_poppler_sinalizam_instalacao_e_fonte_desatualizadas()
    {
        using var pasta = Ambiente.PastaDeTeste("cartoes-kit");
        string Indice(string nome, string data)
        {
            var dir = Directory.CreateDirectory(Path.Combine(pasta, nome, "00 - INDICE DO KIT"));
            File.WriteAllText(Path.Combine(dir.FullName, "indice_do_kit.json"), $$"""{"gerado_em":"{{data}}"}""");
            return dir.Parent!.FullName;
        }
        var local = Indice("local", "2026-12-01T12:00:00");
        var fonte = Indice("fonte", "2026-12-02T12:00:00");
        Assert.Equal(SituacaoComponente.AtualizacaoDisponivel, ComponentesDoKit.LerModelos(local, fonte, true).Situacao);
        Assert.Equal(SituacaoComponente.EmDia, ComponentesDoKit.LerModelos(fonte, local, true).Situacao);
        var segundosDepois = Indice("nova", "2026-12-01T12:00:35");
        var nova = ComponentesDoKit.LerModelos(local, segundosDepois, true);
        Assert.Equal(SituacaoComponente.AtualizacaoDisponivel, nova.Situacao);
        Assert.NotEqual(nova.Instalada, nova.Disponivel);
        Assert.Equal(SituacaoComponente.EmDia, ComponentesDoKit.LerModelos(
            Indice("brasil", "2026-12-01T12:00:35-03:00"), Indice("utc", "2026-12-01T15:00:35Z"), true).Situacao);
        Assert.Equal(SituacaoComponente.EmDia, ComponentesDoKit.LerModelos(local, local, true).Situacao);
        Assert.Equal(SituacaoComponente.NaoVerificado, ComponentesDoKit.LerModelos(local, fonte, false).Situacao);
        Assert.Equal(SituacaoComponente.Ausente, ComponentesDoKit.LerModelos(pasta, fonte, true).Situacao);
        Assert.Equal(SituacaoComponente.Ausente, ComponentesDoKit.LerPoppler(pasta).Situacao);
        var bin = Directory.CreateDirectory(Path.Combine(pasta, "PMVNI", "ferramentas", "poppler", "Library", "bin"));
        File.WriteAllText(Path.Combine(bin.FullName, "pdftoppm.exe"), "arquivo incompleto");
        var instalado = ComponentesDoKit.LerPoppler(pasta);
        Assert.Equal(SituacaoComponente.ComErro, instalado.Situacao);
        Assert.Null(instalado.Disponivel);
        var fontePoppler = Directory.CreateDirectory(Path.Combine(pasta, "00 - INDICE DO KIT")).FullName;
        var script = Path.Combine(fontePoppler, "instalador.ps1");
        File.WriteAllText(script, """
            $URL_POPPLER = 'https://github.com/oschwartz10612/poppler-windows/releases/download/v26.09.0-0/Release-26.09.0-0.zip'
            $PASTA_POPPLER = 'poppler-26.09.0'
            """);
        Assert.Equal("26.09.0", ComponentesDoKit.VersaoPopplerDaFonte(pasta));
        File.AppendAllText(script, "\n$PASTA_POPPLER = 'poppler-26.11.0'");
        Assert.Null(ComponentesDoKit.VersaoPopplerDaFonte(pasta));
    }
}
