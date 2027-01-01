namespace Pmvni.App;

internal enum DecisaoDespacho { Continuar, Salvar, Descartar }

internal static class SaidaDespacho
{
    public static async Task<bool> ResolverAsync(bool gravando, bool preparando, bool avulso,
        Func<Task<DecisaoDespacho>> escolher, Func<Task<bool>> salvar, Func<Task<bool>> confirmarDescarte)
    {
        if (gravando) return false;
        var decisao = preparando || avulso ? await escolher() : DecisaoDespacho.Salvar;
        return decisao switch
        {
            DecisaoDespacho.Salvar => await salvar(),
            DecisaoDespacho.Descartar => await confirmarDescarte(),
            _ => false
        };
    }
}
