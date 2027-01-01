namespace Pmvni.App;

internal enum ResultadoRestauracao { Completa, Parcial, Falha }

internal readonly record struct ChaveCookieSite(string Dominio, string Caminho, string Nome)
{
    public string Dominio { get; } = Dominio.ToLowerInvariant();
}

// Uma tentativa por entrada, compartilhada pelas páginas que usam o mesmo perfil.
// A repetição não substitui os cookies atuais nem repõe os já tratados e depois excluídos.
internal sealed class RestauracaoSites
{
    readonly HashSet<ChaveCookieSite> tratados = [];
    Task<ResultadoRestauracao>? tentativa;
    internal bool Completa => tentativa is { IsCompletedSuccessfully: true, Result: ResultadoRestauracao.Completa };

    internal Task<ResultadoRestauracao> TentarAsync(Func<Task<IEnumerable<ChaveCookieSite>>> lerPerfil,
        Func<IEnumerable<CookieSite>> lerCofre, Action<CookieSite> repor, Action<Exception> falha)
    {
        if (tentativa is { IsCompleted: false } || Completa) return tentativa!;
        return tentativa = Tentar();

        async Task<ResultadoRestauracao> Tentar()
        {
            var erros = 0;
            try
            {
                tratados.UnionWith(await lerPerfil());
                // O usuário pode ter saído enquanto o navegador respondia.
                foreach (var c in lerCofre())
                {
                    var chave = new ChaveCookieSite(c.Dominio, c.Caminho, c.Nome);
                    if (tratados.Contains(chave)) continue;
                    try { repor(c); tratados.Add(chave); }
                    catch (Exception e) { erros++; falha(e); }
                }
            }
            catch (Exception e) { falha(e); return ResultadoRestauracao.Falha; }
            return erros == 0 ? ResultadoRestauracao.Completa : ResultadoRestauracao.Parcial;
        }
    }
}
