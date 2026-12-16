using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Xunit;

namespace Pmvni.Agentes.Testes;

public sealed class PerfilERegistroTestes
{
    [Fact]
    public void Perfil_ao_vivo_alterna_entre_grupo_e_coordenador_apos_eventos_completos()
    {
        using var pasta = Ambiente.PastaDeTeste("perfil-sqlite");
        var processo = Path.Combine(pasta, "processo");
        var pai = Path.Combine(pasta, "pai.jsonl");
        var filho = Path.Combine(pasta, "grupo.jsonl");
        var perfil = new PerfilAoVivoCodex();
        Assert.Null(perfil.Ler(processo, pasta));
        using (var db = new SqliteConnection(new SqliteConnectionStringBuilder
            { DataSource = Path.Combine(pasta, "state_1.sqlite"), Pooling = false }.ToString()))
        {
            db.Open();
            using var cmd = db.CreateCommand();
            cmd.CommandText = """
                CREATE TABLE threads(id TEXT, cwd TEXT, archived INTEGER, source TEXT, created_at_ms INTEGER,
                                     rollout_path TEXT, model TEXT, reasoning_effort TEXT);
                INSERT INTO threads VALUES('pai',$pasta,0,'exec',1,$pai,'coordenador','high'),
                    ('grupo',$pasta,0,'{"subagent":{"thread_spawn":{"parent_thread_id":"pai"}}}',2,$filho,'pesquisador','medium');
                """;
            cmd.Parameters.AddWithValue("$pasta", processo);
            cmd.Parameters.AddWithValue("$pai", pai);
            cmd.Parameters.AddWithValue("$filho", filho);
            cmd.ExecuteNonQuery();
        }
        static string Evento(string tipo) => JsonSerializer.Serialize(new { type = "event_msg", payload = new { type = tipo } });
        File.WriteAllText(pai, Evento("task_started") + "\n");
        Assert.Equal("Coordenador", perfil.Ler(processo, pasta)?.Papel);
        File.WriteAllText(filho, Evento("task_started"));
        Assert.Equal("Coordenador", perfil.Ler(processo, pasta)?.Papel);
        File.AppendAllText(filho, "\n");
        Assert.Equal(new PerfilRodadaChatGpt(0, "pesquisador", "medium") { Papel = "Grupos" }, perfil.Ler(processo, pasta));
        File.AppendAllText(filho, Evento("turn_aborted") + "\n");
        Assert.Equal("Coordenador", perfil.Ler(processo, pasta)?.Papel);
        File.WriteAllText(filho, "");
        Assert.Equal("Coordenador", perfil.Ler(processo, pasta)?.Papel);
        File.AppendAllText(pai, Evento("task_complete") + "\n");
        Assert.Null(perfil.Ler(processo, pasta));
        Assert.Null(perfil.Ler(processo + "-outro", pasta));
    }

    [Fact]
    public void Saida_presa_tem_fila_limitada_e_aviso_quando_o_arquivo_volta_a_gravar()
    {
        using var pasta = Ambiente.PastaDeTeste("registro-preso");
        using var registro = RegistroExecucao.Criar(pasta, Provedor.ChatGpt, DateTime.Today);
        var saida = Path.Combine(registro.Pasta, "saida.jsonl");
        registro.LimitePendenteBytes = 8;
        Assert.True(RegistroExecucao.PastaDisponivel(registro.Pasta));
        Assert.False(RegistroExecucao.PastaDisponivel(saida));
        using (File.Open(saida, FileMode.Create, FileAccess.ReadWrite, FileShare.None))
        {
            registro.AcrescentarSaida("inicial");
            registro.AcrescentarSaida("segunda");
            Assert.Contains("1 linha(s) descartadas", registro.Aviso);
        }
        registro.Descarregar();
        var linhas = File.ReadAllLines(saida);
        Assert.Equal(2, linhas.Length);
        Assert.Equal("inicial", linhas[0]);
        Assert.Contains("1 linha(s) não puderam ser gravadas", linhas[1]);
        registro.LimiteArquivoBytes = 10;
        registro.AcrescentarSaida("nova");
        registro.AcrescentarSaida("outra");
        registro.Descarregar();
        Assert.Equal(3, File.ReadAllLines(saida).Length);
        Assert.StartsWith("saída truncada", File.ReadAllLines(saida)[^1]);
    }

    [Fact]
    public void Recusa_identifica_rota_execucao_e_conteudo_que_foi_analisado()
    {
        using var pasta = Ambiente.PastaDeTeste("recusa-identidade");
        var processo = Ambiente.NovoProcesso(pasta);
        using var registro = RegistroExecucao.Criar(processo.Pasta, Provedor.ChatGpt, DateTime.Today);
        registro.Atualizar(o => o["inicio"] = DateTimeOffset.UtcNow.AddMinutes(-2).ToString("O"));
        var controle = Directory.CreateDirectory(Path.Combine(processo.Pasta, ResultadoAnalise.PastaControle(Provedor.ChatGpt))).FullName;
        var documento = Path.Combine(controle, "relatorio_dados.json");
        File.WriteAllText(documento, "{}");
        File.WriteAllText(Path.Combine(controle, "delivery.json"), JsonSerializer.Serialize(new { document = documento }));
        var hash = Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(documento)));
        registro.RecusarEntrega(Provedor.ChatGpt, documento, hash, ["conferir a área", "rever a cota"]);
        Assert.Equal("conferir a área" + Environment.NewLine + "rever a cota",
            RegistroExecucao.MotivoDaRecusaAtual(processo.Pasta, Provedor.ChatGpt, registro.Pasta));
        Assert.Null(RegistroExecucao.MotivoDaRecusaAtual(processo.Pasta, Provedor.Claude, registro.Pasta));
        File.WriteAllText(documento, """{"revisado":true}""");
        Assert.Null(RegistroExecucao.MotivoDaRecusaAtual(processo.Pasta, Provedor.ChatGpt, registro.Pasta));
    }
}
