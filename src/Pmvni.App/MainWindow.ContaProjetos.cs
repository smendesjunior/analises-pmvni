using Pmvni.Correio.Transporte;

namespace Pmvni.App;

public sealed partial class MainWindow
{
    // A Central é dona da sessão, inclusive da renovação da credencial e do encerramento.
    // Chamado sob demanda, sem montar a página de E-mail nem solicitar outra sincronização.
    async Task<CorreioMailKit> AbrirContaProjetosAsync()
    {
        const string endereco = "aprovacao.projetos@vendanova.es.gov.br";
        static bool Institucional(string? email) => email is not null && email.All(char.IsAscii) &&
            email.Equals(endereco, StringComparison.OrdinalIgnoreCase);

        vidaCorreio.Token.ThrowIfCancellationRequested();
        var central = await CentralAsync();
        vidaCorreio.Token.ThrowIfCancellationRequested();

        // Uma identidade alternativa de outra caixa não dá acesso à caixa institucional.
        var contas = central.Opcoes.Contas.Where(c => c.Ativa && Institucional(c.Endereco)).ToArray();
        if (contas.Length == 0)
            throw new InvalidOperationException($"Adicione ou ative a conta {endereco} em Ajustes › E-mail e tente novamente.");
        if (contas.Length > 1)
            throw new InvalidOperationException($"Há mais de uma conta {endereco} ativa. Mantenha apenas uma em Ajustes › E-mail.");

        return central.Ativas.OfType<CorreioMailKit>().FirstOrDefault(s => s.Conta.Id == contas[0].Id &&
            s.Conta.Ativa && Institucional(s.Conta.Endereco))
            ?? throw new InvalidOperationException($"Confira os servidores e o acesso de {endereco} em Ajustes › E-mail e reconecte a conta.");
    }
}
