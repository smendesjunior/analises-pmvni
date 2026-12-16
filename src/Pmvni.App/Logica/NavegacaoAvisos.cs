namespace Pmvni.App;

/// <summary>A seleção pertence à área da página. Cada entrada é o aviso original, mesmo se dois tiverem o mesmo texto.</summary>
internal sealed class NavegacaoAvisos<T>(Func<T, int> gravidade) where T : class
{
    List<T> abertos = [];
    int indice;

    public T? Atual => abertos.Count == 0 ? null : abertos[indice];
    public bool TemVarios => abertos.Count > 1;
    public string Contador => TemVarios ? $"{indice + 1} de {abertos.Count}" : "";

    public void Atualizar(IEnumerable<T> ativos, T? novidade = null)
    {
        var anterior = Atual;
        // A ordem da página desempata os avisos da mesma gravidade.
        abertos = ativos.OrderByDescending(gravidade).ToList();
        var mantido = abertos.FindIndex(a => ReferenceEquals(a, anterior));
        // Ao fechar o atual, seleciona o próximo na mesma posição ou o último restante.
        indice = mantido >= 0 ? mantido : Math.Clamp(indice, 0, Math.Max(0, abertos.Count - 1));
        if (novidade is not null && Atual is { } atual && gravidade(novidade) > gravidade(atual))
        {
            var novo = abertos.FindIndex(a => ReferenceEquals(a, novidade));
            if (novo >= 0) indice = novo;
        }
    }

    public void Mover(int sentido)
    {
        if (TemVarios) indice = (indice + Math.Sign(sentido) + abertos.Count) % abertos.Count;
    }
}
