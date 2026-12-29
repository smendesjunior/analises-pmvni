using System.Security.Cryptography;
using Pmvni.Correio.Migracao;

namespace Pmvni.Correio.Testes.Migracao;

// Reproduz registros que já existem no cofre do Editor, sem importar outro perfil.
internal sealed class PerfilSintetico : IDisposable
{
    readonly Temporarios temporarios = new();
    readonly string nome = "Migracao-" + Guid.NewGuid().ToString("N");
    string arquivo = "";
    bool vinculada;
    internal string Raiz => Path.Combine(temporarios.Pasta, "PMVNI", "Correio");
    internal MigradorCorreio Migrador => new(Raiz);
    internal CentralCorreio Abrir() => new(new CofreCorreio(Path.Combine(Raiz, "Nativo")), (_, _) =>
        throw new InvalidOperationException("A leitura do cofre não deve abrir uma conexão."));

    internal void Gravar(string relativo, string texto, bool vincular = false)
    {
        vinculada = vincular;
        arquivo = Path.Combine(Raiz, nome, "Perfil", relativo);
        Directory.CreateDirectory(Path.GetDirectoryName(arquivo)!);
        File.WriteAllText(arquivo, texto);
    }

    internal async Task<RelatorioMigracao> RegistrarAsync(CentralCorreio central)
    {
        const string prefixo = "migracao/perfil-editor/1/";
        var pasta = Path.Combine(Raiz, nome);
        var cofre = new CofreCorreio(pasta);
        var antes = central.Opcoes;
        var conta = new ServidorEmMemoria().Conta with { Ativa = false };
        var depois = antes with { ImportacaoCorreio = nome, Contas = vinculada ? [conta] : [] };
        var dados = File.ReadAllBytes(arquivo);
        var item = new ItemLocal("1", "Sent", "Copia de teste", vinculada ? conta.Id : null, FuncaoPasta.Enviados,
            "Revisar", dados.Length, pasta)
            { Remetente = conta.Endereco, Data = DateTimeOffset.UtcNow, Etiquetas = "Prioridade" };
        var registro = new MensagemLocal(item, Path.GetFileName(arquivo), 0, false, Convert.ToHexString(SHA256.HashData(dados)));
        await cofre.GravarAsync(prefixo + "locais", new[] { registro }, default);
        await cofre.GravarAsync(prefixo + "relatorio", new RelatorioMigracao(true, pasta, [], [], [item]), default);
        await cofre.GravarAsync(prefixo + "revisao", new { Antes = antes, Depois = depois }, default);
        await central.AlterarAsync(_ => depois);
        return (await Migrador.UltimoAsync(central, default))!;
    }

    public void Dispose() => temporarios.Dispose();
}
