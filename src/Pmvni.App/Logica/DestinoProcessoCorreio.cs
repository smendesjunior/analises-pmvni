using Pmvni.Revisao;

namespace Pmvni.App;

/// <summary>O editor de mensagens pode continuar aberto sobre outro módulo.
/// A ação de um cartão ou de seus anexos só vale enquanto o E-mail estiver ativo.</summary>
internal sealed class DestinoProcessoCorreio(
    Func<(string Raiz, Modulo? Modulo)> contexto,
    Func<Task<IReadOnlyList<Processo>>> listar,
    Func<IReadOnlyList<Processo>, bool, Task<Processo?>> escolher)
{
    internal async Task<Processo?> ResolverAsync(string assunto, bool salvarAnexos, Modulo? moduloDaEscrita, CancellationToken ct)
    {
        var origem = moduloDaEscrita ?? Modulo.Correio;
        var chave = AnexosDoCorreio.DoAssunto(assunto);
        if (moduloDaEscrita != null && chave == null) return null;
        ct.ThrowIfCancellationRequested();
        var inicial = contexto();
        if (inicial.Modulo != origem) return null;

        bool AindaNaOrigem()
        {
            ct.ThrowIfCancellationRequested();
            var atual = contexto();
            if (atual.Modulo != origem) return false;
            if (atual.Raiz != inicial.Raiz) throw new IOException("A pasta de processos mudou. Selecione novamente.");
            return true;
        }

        var todos = await listar();
        if (!AindaNaOrigem()) return null;
        var candidatos = chave is { } n ? AnexosDoCorreio.Localizar(todos, n.Numero, n.Ano) : todos;
        if (!salvarAnexos)
        {
            if (candidatos.Count == 0)
                throw new InvalidOperationException("Pasta do processo não encontrada. Confira a raiz em Ajustes.");
            if (candidatos.Count == 1 && chave != null) return candidatos[0];
        }

        // Para salvar, a sugestão vem primeiro. É permitido escolher outra pasta ou criar uma.
        var opcoes = salvarAnexos ? candidatos.Concat(todos).DistinctBy(p => p.Pasta).ToArray() : candidatos;
        var escolhido = await escolher(opcoes, salvarAnexos);
        if (escolhido == null || !AindaNaOrigem()) return null;
        return salvarAnexos || candidatos.Contains(escolhido) ? escolhido : null;
    }
}
