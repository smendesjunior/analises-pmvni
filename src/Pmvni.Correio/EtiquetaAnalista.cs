namespace Pmvni.Correio;

/// <summary>Preferência local de Meus processos. Uma chave só identifica um analista dentro da conta.</summary>
public sealed record EtiquetaAnalista(string ContaId, string Chave)
{
    public bool Corresponde(Cartao cartao) => cartao.Mensagem.Chave.ContaId == ContaId &&
        cartao.Marcas.Any(m => m.Etiqueta.ContaId == ContaId &&
            cartao.Mensagem.ComparadorEtiquetas.Equals(m.Etiqueta.Chave, Chave));

    internal EtiquetaAnalista DoCatalogo(Preferencias opcoes, IEnumerable<Etiqueta> catalogo)
    {
        var comparador = opcoes.ComparadorEtiquetas(ContaId);
        var atual = catalogo.FirstOrDefault(e => e.ContaId == ContaId && comparador.Equals(e.Chave, Chave));
        return atual == null || atual.Chave == Chave ? this : this with { Chave = atual.Chave };
    }

    public static Preferencias Configurar(Preferencias atuais, IEnumerable<EtiquetaAnalista> escolhidas,
        IReadOnlyCollection<Etiqueta> catalogo)
    {
        var filtros = escolhidas.Select(f => f.DoCatalogo(atuais, catalogo)).Distinct().ToArray();
        if (filtros.Any(f => !atuais.Contas.Any(c => c.Id == f.ContaId) || string.IsNullOrWhiteSpace(f.Chave) ||
            !catalogo.Any(e => e.ContaId == f.ContaId && e.Chave == f.Chave)))
            throw new ArgumentException("Uma etiqueta já não está disponível na conta. Revise a seleção.");
        if (filtros.GroupBy(f => f.ContaId).Any(g => g.Count() > ConsultaRemota.MaximoChavesEtiquetas))
            throw new ArgumentException($"Escolha no máximo {ConsultaRemota.MaximoChavesEtiquetas} etiquetas por conta.");
        return atuais with
        {
            AnalistasDosProcessos = filtros,
            Vistas = atuais.Vistas.Any(v => v.PorAnalista) ? atuais.Vistas : [.. atuais.Vistas, VistaSalva.MeusProcessos]
        };
    }
}
