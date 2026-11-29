using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;
using Pmvni.Revisao;
using Xunit;

namespace Pmvni.Agentes.Testes;

/// <summary>O cenário comum dos testes do orquestrador (os plugins atuais em <see cref="OrquestradorTestes"/>), sempre contra o agente falso (a trava
/// <c>SomenteExecutaveisEm</c> impede qualquer programa real).</summary>
[Collection("Ambiente")]
public partial class OrquestradorTestes
{
    static readonly TimeSpan Limite = TimeSpan.FromSeconds(90);

    sealed class Cena : IDisposable
    {
        public PastaTeste Pasta { get; }
        public Processo Processo { get; }
        public string RaizDados { get; }
        public Pecas Pecas { get; set; }
        public string Cenario { get; }
        public RegistroExecucao Registro { get; }
        public Coletor Progresso { get; } = new();

        public Cena(string nome, string cenario, Provedor p, Action<JsonObject>? ajustar = null)
        {
            Pasta = Ambiente.PastaDeTeste(nome);
            Processo = Ambiente.NovoProcesso(Pasta);
            // Uma peça original no processo: entra na entrada que o Editor entrega ao plugin.
            Directory.CreateDirectory(Path.Combine(Processo.Pasta, "PROJETO", "INICIAL"));
            File.WriteAllText(Path.Combine(Processo.Pasta, "PROJETO", "INICIAL", "planta-ficticia.pdf"), "%PDF-1.4 planta fictícia");
            RaizDados = Path.Combine(Pasta, "dados");
            Pecas = Ambiente.PecasFalsas(Pasta);
            Cenario = ajustar is null ? Ambiente.Cenario(cenario) : Ambiente.CenarioAjustado(Pasta, cenario, ajustar);
            Registro = RegistroExecucao.Criar(Processo.Pasta, p, new DateTime(2026, 11, 15, 10, 30, 0));
            // O registro de uma execução atual sempre diz o plugin (é o que a página grava ao criar o registro).
            Registro.Atualizar(o => o["plugin"] = OrquestradorAnalise.NomeDoPlugin(p));
        }

        public OrquestradorAnalise Orq() => new()
        {
            AmbienteExtra = new Dictionary<string, string> { ["AGENTE_FALSO_CENARIO"] = Cenario },
            CaminhoTravaDoKit = TravaDoKit,
        };

        /// <summary>A trava "análise em curso" do kit desta cena (nunca a da pasta do usuário).</summary>
        public string TravaDoKit => Path.Combine(Pasta, "trava-do-kit.lock");

        public PedidoExecucao Pedido(Provedor p, ModoAcesso modo = ModoAcesso.Conta, string? texto = null, IReadOnlyList<ArquivoArquivado>? anexos = null) =>
            new(p, Processo, Pecas, modo, RaizDados, texto, anexos ?? Array.Empty<ArquivoArquivado>(), Registro);

        public string Controle(string sub) => Path.Combine(Processo.Pasta, ".pmvni-ai", sub);

        public string Falso(string arquivo) => Path.Combine(Processo.Pasta, ".pmvni-ai", "agente-falso", arquivo);

        public string DoRegistro(string arquivo) => Path.Combine(Registro.Pasta, arquivo);

        public JsonObject Execucao() => JsonNode.Parse(File.ReadAllText(DoRegistro("execucao.json")))!.AsObject();

        public void Dispose()
        {
            Registro.Dispose();
            Matar();
            Pasta.Dispose();
        }

        /// <summary>Se um teste falhou no meio, não deixa processo do agente falso vivo.</summary>
        void Matar()
        {
            try
            {
                var json = JsonNode.Parse(File.ReadAllText(Falso("pids.json")))!.AsObject();
                foreach (var chave in new[] { "pai", "filho", "pid" })
                    if (json[chave] is JsonValue v && v.TryGetValue<int>(out var pid) && Ambiente.Vivo(pid))
                    {
                        // Só o agente falso (um pid velho pode ter sido reaproveitado por outro programa).
                        using var processo = Process.GetProcessById(pid);
                        if (processo.ProcessName == "AgenteFalso") processo.Kill(true);
                    }
            }
            catch (Exception e) when (e is IOException or JsonException or ArgumentException or InvalidOperationException or NullReferenceException) { }
        }
    }
}
