using System.Diagnostics;
using System.Text.Json.Nodes;
using Pmvni.Revisao;
using Xunit;
using Xunit.Abstractions;
using static Pmvni.Agentes.OrquestradorAnalise;

namespace Pmvni.Agentes.Testes;

public sealed class PreparoDaLeituraTestes : IDisposable
{
    readonly PastaTeste raiz=Ambiente.PastaDeTeste("preparo-g5");
    readonly string pasta,fonte,sha;
    readonly ITestOutputHelper saida;
    static readonly TimeSpan Limite=TimeSpan.FromSeconds(12);

    public PreparoDaLeituraTestes(ITestOutputHelper saida)
    {
        this.saida=saida;
        pasta=Directory.CreateDirectory(Path.Combine(raiz,"execucao")).FullName;
        fonte=Path.Combine(raiz,"sintetica.pdf");
        File.WriteAllText(fonte,"PDF de teste");
        sha=EstadoDisco.Ler(fonte).Sha256;
        var entrada=new JsonObject { ["pecas"]=new JsonArray(new JsonObject { ["sha256"]=sha,["caminho"]=fonte }) };
        File.WriteAllText(Path.Combine(pasta,"entrada-editor.json"),entrada.ToJsonString());
    }
    public void Dispose()=>raiz.Dispose();

    AlvoDaLeitura Alvo(int pagina)=>new(new(1,sha,pagina,"corte"),"corte",170,[10,20,30,40],[12,31,40,50]);
    static TaskCompletionSource Sinal()=>new(TaskCreationOptions.RunContinuationsAsynchronously);
    string Arquivo(int pagina)=>Path.Combine(raiz,"cache-pecas",pagina.ToString("x64"),"pagina.png");
    JsonObject Png(string[] args)
    {
        Assert.Equal(sha,args[0]);
        Assert.Equal("pagina",args[1]);
        Assert.Equal(["170","10","20","30","40"],args[3..]);
        var png=Arquivo(int.Parse(args[2]));
        var dir=Directory.CreateDirectory(Path.GetDirectoryName(png)!).FullName;
        File.WriteAllBytes(png,Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+aVnUAAAAASUVORK5CYII="));
        File.WriteAllText(Path.Combine(dir,"sha256"),EstadoDisco.Ler(png).Sha256);
        return new(){ ["arquivo"]=png };
    }
    Task<string> Obter(CacheDeVistas cache,int pagina)
    {
        var a=Alvo(pagina);
        return cache.ObterAsync(a.Pagina,a.Dpi,a.Pixels);
    }
    static Task<JsonObject> Inesperado(string nome,string[] args)=>throw new Exception("Repetiu o preparo.");

    static async Task SimularLeitura(CacheDeVistas cache,params AlvoDaLeitura[] alvos)
    {
        var sinal=Sinal();
        var tarefa=cache.DuranteLeituraAsync(alvos,()=>sinal.Task,default);
        sinal.SetResult();
        await tarefa.WaitAsync(Limite);
    }

    [Theory]
    [InlineData(5,5,20,0,5,3,5)]
    [InlineData(5,5,10,0,5,3,2)]
    [InlineData(5,5,8,0,5,3,0)]
    [InlineData(5,10,12,6,4,2,0)]
    [InlineData(5,10,12,6,3,2,1)]
    [InlineData(5,14,20,4,2,3,1)]
    [InlineData(5,15,20,4,2,3,0)]
    [InlineData(5,11,3,0,1,1,0)]
    [InlineData(5,0,20,0,5,3,0)]
    [InlineData(5,5,20,0,0,3,0)]
    [InlineData(4,5,20,0,5,3,0)]
    [InlineData(15,5,20,0,5,3,0)]
    public void so_o_prefixo_garantido_pelo_teto_reserva_e_numero_de_tentativas(
        int grupo,int proximo,int teto,int usados,int enviados,int reserva,int quantidade)
    {
        var originais=Enumerable.Range(1,15).Select(Alvo).ToArray();
        var lote=ProximasVistas(grupo,originais,proximo,teto,usados,enviados,reserva);
        Assert.Equal(originais.Skip(proximo).Take(quantidade),lote);
    }

    [Fact]
    public void cursor_avanca_pelo_planejado_mas_apenas_a_imagem_enviada_pode_gastar_teto()
    {
        var originais=Enumerable.Range(1,20).Select(Alvo).ToArray();
        // Em dez tentativas (as últimas cinco com quatro recusas), cinco vistas
        // anteriores já foram lidas e uma nova imagem pode ser aproveitada.
        Assert.Equal(11,Assert.Single(ProximasVistas(5,originais,10,9,5,1,2)).Pagina.Pagina);
        foreach (int enviadas in Enumerable.Range(1,5))
        foreach (int aceitas in Enumerable.Range(0,enviadas+1))
        foreach (int usadas in Enumerable.Range(0,6))
        foreach (bool pediuAmpliação in new[]{false,true})
        {
            var previstas=ProximasVistas(5,originais,10,9,usadas,enviadas,2);
            var restantes=9-usadas-aceitas-(pediuAmpliação?2:0);
            Assert.InRange(previstas.Length,0,Math.Clamp(restantes,0,5));
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task avisa_so_se_a_leitura_ja_confirmada_precisa_do_preparo_restante(bool continua)
    {
        var pronto=Sinal();
        var liberar=Sinal();
        bool recolhido=false,avisou=false,confirmou=false;
        var cache=new CacheDeVistas(pasta,Inesperado,async (args,ct)=>
        {
            pronto.SetResult();
            try { await liberar.Task.WaitAsync(Limite,ct); }
            finally { recolhido=true; }
            return Png(args);
        });
        await cache.DuranteLeituraAsync([Alvo(1)],async ()=>
        {
            await pronto.Task.WaitAsync(Limite);
            confirmou=true;
        },default,()=>continua,()=>
        {
            Assert.True(confirmou);
            Assert.False(recolhido);
            avisou=true;
            liberar.SetResult();
        }).WaitAsync(Limite);
        Assert.True(recolhido);
        Assert.Equal(continua,avisou);
        Assert.Equal(continua,File.Exists(Arquivo(1)));
    }

    [Fact]
    public async Task custo_da_leitura_e_do_preparo_se_sobrepoem_sem_mudar_os_anexos_ou_repetir_consultas()
    {
        async Task<long> Medir(bool antecipar)
        {
            int simultaneos=0,emPreparo=0,consultas=0,feitos=0;
            bool lendo=false;
            var inicio=Stopwatch.StartNew();
            async Task<JsonObject> Renderizar(string[] args,CancellationToken ct)
            {
                Assert.Equal(1,Interlocked.Increment(ref emPreparo));
                if (lendo) simultaneos++;
                await Task.Delay(100,ct);
                Interlocked.Decrement(ref emPreparo);
                feitos++;
                return Png(args);
            }
            var cache=new CacheDeVistas(pasta,(_,args)=>Renderizar(args,default),antecipar?Renderizar:null);
            AlvoDaLeitura[] imagens=[Alvo(1),Alvo(2),Alvo(3)];
            await cache.DuranteLeituraAsync(imagens,async ()=>
            {
                consultas++;
                lendo=true;
                await Task.Delay(360);
                lendo=false;
            },default);
            var arquivos=new List<string>();
            var ordem=await AnexarVistasAsync(imagens,arquivos,cache,_=>Assert.Fail("Imagem válida recusada."),default);
            var decorrido=inicio.ElapsedMilliseconds;
            Assert.Equal(1,consultas);
            Assert.Equal(3,feitos);
            Assert.Equal(antecipar,simultaneos>0);
            Assert.Equal(imagens.Select(a=>Arquivo(a.Pagina.Pagina)),arquivos);
            Assert.Equal([1,2,3],ordem.Select(a=>a!["imagem"]!.GetValue<int>()));
            return decorrido;
        }
        var serial=await Medir(false);
        var antecipado=await Medir(true);
        // A verificação acima observa a sobreposição efetiva, sem impor uma duração ao computador de teste.
        saida.WriteLine($"Latências sintéticas de 360 ms e 3 × 100 ms. Serial {serial} ms. Antecipado {antecipado} ms.");
    }

    [Fact]
    public async Task apenas_um_preparo_por_perfil_e_o_cache_nao_atravessa_execucoes()
    {
        var liberar=Sinal();
        int chamadas=0;
        var a=new CacheDeVistas(pasta,Inesperado,async (args,ct)=>
        {
            Interlocked.Increment(ref chamadas);
            await liberar.Task.WaitAsync(ct);
            return Png(args);
        });
        var primeira=a.DuranteLeituraAsync([Alvo(1)],()=>liberar.Task,default);
        var segunda=a.DuranteLeituraAsync([Alvo(2)],()=>liberar.Task,default);
        liberar.SetResult();
        await Task.WhenAll(primeira,segunda).WaitAsync(Limite);
        Assert.Equal(1,chamadas);
        Assert.Equal(Arquivo(1),await Obter(a,1));
        var b=new CacheDeVistas(pasta,(_,args)=>{chamadas++;return Task.FromResult(Png(args));});
        Assert.Equal(Arquivo(1),await Obter(b,1));
        Assert.Equal(2,chamadas);
    }

    [Fact]
    public async Task falha_na_consulta_recolhe_o_preparo_e_preserva_o_recorte_confirmado()
    {
        var falhar=Sinal();
        int normais=0;
        bool recolhido=false;
        var cache=new CacheDeVistas(pasta,(_,args)=>{normais++;return Task.FromResult(Png(args));},async (args,ct)=>
        {
            if (args[2]=="1")return Png(args);
            falhar.SetResult();
            try { await Task.Delay(Limite,ct); }
            finally { recolhido=true; }
            throw new Exception("O preparo não foi cancelado.");
        });
        await Assert.ThrowsAsync<InvalidDataException>(()=>cache.DuranteLeituraAsync([Alvo(1),Alvo(2)],async ()=>
        {
            await falhar.Task.WaitAsync(Limite);
            throw new InvalidDataException("Leitura interrompida.");
        },default).WaitAsync(Limite));
        Assert.True(recolhido);
        Assert.Equal(Arquivo(1),await Obter(cache,1));
        Assert.Equal(0,normais);
        Assert.Equal(Arquivo(2),await Obter(cache,2));
        Assert.Equal(1,normais);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task mudanca_da_origem_antes_ou_durante_o_preparo_impede_a_proxima_renderizacao(bool antes)
    {
        int chamadas=0,normais=0;
        void Mudar()=>File.AppendAllText(fonte," mudou");
        if (antes)Mudar();
        var cache=new CacheDeVistas(pasta,(_,args)=>{normais++;return Task.FromResult(Png(args));},(args,_)=>
        {
            chamadas++;
            Mudar();
            return Task.FromResult(Png(args));
        });
        await SimularLeitura(cache,Alvo(1),Alvo(2));
        Assert.Equal(antes?0:1,chamadas);
        File.WriteAllText(fonte,"PDF de teste");
        Assert.Equal(Arquivo(1),await Obter(cache,1));
        Assert.Equal(1,normais);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task uso_efetivo_confere_origem_e_png_mesmo_com_comprovante_trocado(bool pdf)
    {
        var cache=new CacheDeVistas(pasta,Inesperado,(args,_)=>Task.FromResult(Png(args)));
        await SimularLeitura(cache,Alvo(1));
        var arquivo=pdf?fonte:Arquivo(1);
        var original=File.ReadAllBytes(arquivo);
        var adulterado=original.ToArray();
        adulterado[^1]^=1;
        var hora=File.GetLastWriteTimeUtc(arquivo);
        void Trocar(byte[] bytes)
        {
            File.WriteAllBytes(arquivo,bytes);
            File.SetLastWriteTimeUtc(arquivo,hora);
            if (!pdf)File.WriteAllText(Path.Combine(Path.GetDirectoryName(arquivo)!,"sha256"),EstadoDisco.Ler(arquivo).Sha256);
        }
        Trocar(adulterado);
        for(int i=0;i<2;i++)await Assert.ThrowsAsync<InvalidDataException>(()=>Obter(cache,1));
        var arquivos=new List<string>();
        int avisos=0;
        Assert.Empty(await AnexarVistasAsync([Alvo(1)],arquivos,cache,_=>avisos++,default));
        Assert.Empty(arquivos);
        Assert.Equal(1,avisos);
        Trocar(original);
        Assert.Equal(Arquivo(1),await Obter(cache,1));
    }

    [Theory]
    [InlineData("cancelamento")]
    [InlineData("tempo")]
    [InlineData("io")]
    public async Task falha_do_preparo_nao_perde_a_leitura_nem_envenena_o_cache(string falha)
    {
        int leituras=0;
        Exception motivo=falha switch
        {
            "cancelamento"=>new OperationCanceledException(),
            "tempo"=>new TimeoutException(),
            _=>new IOException()
        };
        var cache=new CacheDeVistas(pasta,(_,args)=>Task.FromResult(Png(args)),(_,_)=>throw motivo);
        await cache.DuranteLeituraAsync([Alvo(1)],async ()=>{await Task.Delay(20);leituras++;},default);
        Assert.Equal(1,leituras);
        Assert.Equal(Arquivo(1),await Obter(cache,1));
    }

    [Fact]
    public async Task cancelamento_antes_da_consulta_nao_inicia_processos_e_chega_ate_os_acessos_em_cache()
    {
        using var ct=new CancellationTokenSource();
        var cache=new CacheDeVistas(pasta,Inesperado,(args,_)=>Task.FromResult(Png(args)),ct.Token);
        await SimularLeitura(cache,Alvo(1));
        await ct.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>cache.DuranteLeituraAsync(
            [Alvo(2)],()=>throw new Exception("Iniciou leitura após cancelar."),ct.Token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>Obter(cache,1));
        Assert.False(File.Exists(Arquivo(2)));
    }

    [Fact]
    public async Task cancelamento_durante_o_diagnostico_interrompe_o_extrator()
    {
        using var ct=new CancellationTokenSource(Limite);
        var cenario=Path.Combine(pasta,"cenario.json");
        var arquivo=Path.Combine(pasta,"pid.txt");
        File.WriteAllText(cenario,new JsonObject{ ["trava"]="versao",["pid_arquivo"]=arquivo }.ToJsonString());
        var cache=new CacheDeVistas(pasta,Inesperado,(_,token)=>RodarDiagnosticoEditorAsync(
            Ambiente.AgenteFalso,pasta,pasta,env=>env["AGENTE_FALSO_CENARIO"]=cenario,
            "preparar-peca.mjs",["--version"],token),ct.Token);
        var tarefa=cache.DuranteLeituraAsync([Alvo(1)],()=>Task.Delay(Timeout.InfiniteTimeSpan,ct.Token),ct.Token);
        int id=0;
        while (id<=0)
        {
            await Task.Delay(25,ct.Token);
            if (!File.Exists(arquivo)) continue;
            try { int.TryParse(await File.ReadAllTextAsync(arquivo,ct.Token),out id); }
            catch (IOException) { }
        }
        using var extrator=Process.GetProcessById(id);
        Assert.False(extrator.HasExited);
        await ct.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>tarefa.WaitAsync(Limite));
        await extrator.WaitForExitAsync().WaitAsync(Limite);
        Assert.True(extrator.HasExited);
    }

    [Fact]
    public async Task cancelar_a_coleta_interrompe_o_processo_sintetico_e_seu_filho()
    {
        using var ct=new CancellationTokenSource(Limite);
        var cenario=Path.Combine(pasta,"cenario.json");
        File.WriteAllText(cenario,"""{"filho":true,"eventos":["aguardando"],"intervalo_ms":30000,"delivery":"ausente"}""");
        var arquivo=Path.Combine(pasta,".pmvni-ai","agente-falso","pids.json");
        var cache=new CacheDeVistas(pasta,Inesperado,async (_,token)=>
        {
            await ExecucaoProcesso.RodarSeparadoAsync(Ambiente.AgenteFalso,["exec"],pasta,
                env=>env["AGENTE_FALSO_CENARIO"]=cenario,Limite,token);
            throw new Exception("O processo de preparo deveria ser cancelado.");
        });
        var tarefa=cache.DuranteLeituraAsync([Alvo(1)],()=>Task.Delay(Timeout.InfiniteTimeSpan,ct.Token),ct.Token);
        while (!File.Exists(arquivo))await Task.Delay(25,ct.Token);
        var ids=JsonNode.Parse(await File.ReadAllTextAsync(arquivo,ct.Token))!;
        using var pai=Process.GetProcessById(ids["pai"]!.GetValue<int>());
        using var filho=Process.GetProcessById(ids["filho"]!.GetValue<int>());
        Assert.False(pai.HasExited);
        Assert.False(filho.HasExited);
        await ct.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>tarefa.WaitAsync(Limite));
        await Task.WhenAll(pai.WaitForExitAsync(),filho.WaitForExitAsync()).WaitAsync(Limite);
        Assert.True(pai.HasExited);
        Assert.True(filho.HasExited);
    }
}
