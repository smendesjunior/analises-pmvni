namespace Pmvni.Agentes;

public sealed partial class OrquestradorAnalise
{
    static int TamanhoDoLoteVisual(int total,int proximo,int teto,int usados,int reserva,int enviados=0)
    {
        if (proximo<0 || proximo>=total || proximo>=2L*teto+5 || usados<0 || reserva<0 || teto<=0) return 0;
        var saldo=(long)teto-usados-reserva-enviados;
        return (int)Math.Clamp(saldo,0L,Math.Min(5,total-proximo));
    }

    // O cursor avança pelas tentativas, o teto só pelas imagens lidas ou
    // parciais. Cada imagem enviada pode produzir no máximo uma região útil.
    // Desconte todas as enviadas e preserve a reserva mesmo antes da resposta.
    internal static AlvoDaLeitura[] ProximasVistas(int grupo,AlvoDaLeitura[] originais,
        int proximo,int teto,int usados,int enviados,int reserva)
    {
        if (grupo!=5 || proximo<=0 || enviados is <1 or >5) return [];
        var quantidade=TamanhoDoLoteVisual(originais.Length,proximo,teto,usados,reserva,enviados);
        return quantidade>0 ? originais.Skip(proximo).Take(quantidade).ToArray() : [];
    }

    internal sealed partial class CacheDeVistas
    {
        int antecipando;

        // Uma fila de preparo por execução. Nenhuma sessão, resposta ou prova é
        // compartilhada. A entrega continua a passar por AnexarVistasAsync.
        internal async Task DuranteLeituraAsync(AlvoDaLeitura[] proximas,Func<Task> ler,CancellationToken ct,
            Func<bool>? continuar=null,Action? aguardando=null)
        {
            ct.ThrowIfCancellationRequested();
            var leitura=ler();
            if (proximas.Length is 0 or >5 || renderizar==null || leitura.IsCompleted ||
                Interlocked.CompareExchange(ref antecipando,1,0)!=0)
            {
                await leitura.ConfigureAwait(false);
                return;
            }
            try
            {
                using var ateFalha=CancellationTokenSource.CreateLinkedTokenSource(ct);
                var preparo=PrepararProximasAsync(proximas,ateFalha.Token);
                try
                {
                    await leitura.ConfigureAwait(false);
                    ct.ThrowIfCancellationRequested();
                    if (!preparo.IsCompleted)
                    {
                        if (continuar?.Invoke()==false) return;
                        aguardando?.Invoke();
                    }
                    await preparo.ConfigureAwait(false);
                    ct.ThrowIfCancellationRequested();
                }
                finally
                {
                    // O executor limita cada comando, cancela a árvore e drena
                    // os canais. Não abandone um processo escrevendo no cache.
                    if (!preparo.IsCompleted) await ateFalha.CancelAsync().ConfigureAwait(false);
                    await preparo.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
                }
            }
            finally { Volatile.Write(ref antecipando,0); }
        }

        async Task PrepararProximasAsync(AlvoDaLeitura[] proximas,CancellationToken ct)
        {
            (int Peca,string Sha,string Caminho)? conferida=null;
            foreach (var alvo in proximas)
            {
                ct.ThrowIfCancellationRequested();
                try
                {
                    var args=Argumentos(alvo.Pagina,alvo.Dpi,alvo.Pixels);
                    var chave=string.Join(' ',args);
                    if (vistas.ContainsKey(chave)) continue;
                    if (CaminhoDaFonte(alvo.Pagina) is not { } caminho) return;
                    var fonte=(alvo.Pagina.Peca,alvo.Pagina.Sha,caminho);
                    // Para recortes consecutivos do mesmo PDF, a última conferência
                    // integral serve de partida. O próprio preparador verifica o
                    // SHA antes da extração e após gerar os pixels, sem usar datas.
                    if (conferida!=fonte&&!MesmoPdf(alvo.Pagina,caminho,ct)) return;
                    var preparado=await renderizar!(args,ct).ConfigureAwait(false);
                    ct.ThrowIfCancellationRequested();
                    var arquivo=preparado["arquivo"]?.ToString()??"";
                    var hash=ConferirVista(arquivo,pasta,alvo.Dpi==55,ct);
                    if (CaminhoDaFonte(alvo.Pagina)!=caminho || !MesmoPdf(alvo.Pagina,caminho,ct)) return;
                    conferida=fonte;
                    ct.ThrowIfCancellationRequested();
                    // Publique somente o resultado concluído. A leitura regular
                    // confere a fonte, o PNG e o hash de novo antes de anexá-lo.
                    vistas.TryAdd(chave,new(()=>Task.FromResult((arquivo,hash))));
                }
                catch (Exception erro) when (!ct.IsCancellationRequested &&
                    (FalhaTratavelDaFila(erro) || erro is OperationCanceledException or TimeoutException))
                {
                    // Sem gravar falha no cache. A chamada normal ainda verifica
                    // a vista e registra a limitação se o problema persistir.
                    return;
                }
            }
        }
    }
}
