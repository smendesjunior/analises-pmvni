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
    public async Task Correio_compara_programa_e_extensao_dentro_do_pacote_da_fonte()
    {
        using var pasta = Ambiente.PastaDeTeste("versoes-correio");
        var local = Path.Combine(pasta, "local");
        var ini = Path.Combine(Path.GetDirectoryName(InstalacaoCorreio.Executavel(local))!, "application.ini");
        Directory.CreateDirectory(Path.GetDirectoryName(ini)!);
        File.WriteAllText(ini, "[App]\nVersion= 140.0 ");
        var perfil = Directory.CreateDirectory(Path.Combine(local, "Perfil", "extensions"));
        var extensao = Path.Combine(perfil.FullName, "cartoes-fluent@local.invalid.xpi");
        using (var arquivo = File.Create(extensao))
        using (var zip = new ZipArchive(arquivo, ZipArchiveMode.Create))
        using (var gravador = new StreamWriter(zip.CreateEntry("manifest.json").Open()))
            gravador.Write("""{"version":"2.1"}""");

        var fonte = Directory.CreateDirectory(Path.Combine(pasta, "fonte", "Complementos", "Correio"));
        using (var pacote = ZipFile.Open(Path.Combine(fonte.FullName, "Aplicativo.zip"), ZipArchiveMode.Create))
        {
            using (var texto = new StreamWriter(pacote.CreateEntry("Correio/application.ini").Open()))
                texto.Write("[App]\nVersion=141.0");
            pacote.CreateEntryFromFile(extensao, "Tema/cartoes-fluent-2.1.xpi");
        }
        var linha = await ComponentesDoKit.LerCorreioUnicoAsync(local, Path.Combine(pasta, "fonte"));
        Assert.Equal(SituacaoComponente.AtualizacaoDisponivel, linha.Situacao);
        Assert.Equal("Thunderbird 140.0 · Fluent 2.1", linha.Instalada);
        Assert.Equal("Thunderbird 141.0 · Fluent 2.1", linha.Disponivel);
        File.WriteAllText(ini, "[App]\nVersion=141.0");
        File.WriteAllText(Path.Combine(fonte.FullName, "Aplicativo.sha256"), new string('b', 64));
        var corrigido = await ComponentesDoKit.LerCorreioUnicoAsync(local, Path.Combine(pasta, "fonte"));
        Assert.Equal(SituacaoComponente.AtualizacaoDisponivel, corrigido.Situacao);
        File.WriteAllText(extensao, "XPI interrompido");
        var danificada = await ComponentesDoKit.LerCorreioUnicoAsync(local, null);
        Assert.Equal(SituacaoComponente.Ausente, danificada.Situacao);
        Assert.Equal("Thunderbird 141.0 · Fluent —", danificada.Instalada);
        Assert.Null(danificada.Disponivel);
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
        File.Copy(Environment.ProcessPath!, Path.Combine(bin.FullName, "pdftoppm.exe"));
        var instalado = ComponentesDoKit.LerPoppler(pasta);
        Assert.Equal(SituacaoComponente.EmDia, instalado.Situacao);
        Assert.False(string.IsNullOrWhiteSpace(instalado.Instalada));
    }
}
