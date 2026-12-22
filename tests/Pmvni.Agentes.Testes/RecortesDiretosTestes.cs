using System.Text.Json.Nodes;
using Pmvni.Imoveis.Testes;
using Pmvni.Revisao;
using Xunit;
using static Pmvni.Agentes.OrquestradorAnalise;

namespace Pmvni.Agentes.Testes;

public class RecortesDiretosTestes
{
    static readonly string Sha = new('a',64);
    const string Planta = "PLANTA BAIXA | ESCALA 1:75\nQUARTO 9,80 m² | COZINHA 12,65 m²\nFACHADA PRINCIPAL";
    static string Pagina(int n,string texto) => $"--- página {n} ---\r\n{texto}\r\n";

    [Fact]
    public void projeto_e_historico_sao_localizados_pelo_conteudo_sem_assumir_peca_ou_pagina()
    {
        var textos = Pagina(1,"Requerimento de licença") +
            Pagina(6,"Apresentar planta baixa, cortes e fachada, em escala 1:75.") +
            Pagina(19,Planta) + Pagina(20,"Certidão de aprovação de uma planta de situação");
        foreach (int g in Enumerable.Range(3,12))
        {
            var anterior = Assert.Single(SelecionarRecortes(g,12,Sha,"outros_documentos",textos));
            Assert.Equal(12,anterior.Peca);
            Assert.Equal(19,anterior.Pagina);
            Assert.Equal("prancha_historica",anterior.Tipo);
            Assert.Empty(AreaDoRecorte(anterior.Tipo,1420,980));
            var nova = Assert.Single(SelecionarRecortes(g,3,new string('b',64),"projetos",Pagina(4,Planta)));
            Assert.Equal("prancha",nova.Tipo);
            Assert.Empty(SelecionarRecortes(g,3,Sha,"bci",textos));
        }
        Assert.Empty(SelecionarRecortes(15,2,Sha,"outros_documentos",textos));
    }

    [Fact]
    public void titulos_separados_por_barras_e_escalas_de_planta_historica_sao_indicios_visuais()
    {
        foreach (var texto in new[] { "Planta de Situação | ESC. 1/500", "CORTE A-A\nPLANTA BAIXA\nFACHADA",
            "FOLHA 03. PLANTA DE SITUAÇÃO ESCALA 1:500",
            "PAVIMENTO TÉRREO\nSALA 18,00 m² | COZINHA 14,00 m²\nEscala 1:100" })
            Assert.Equal(27,Assert.Single(SelecionarRecortes(7,1,Sha,"outros_documentos",Pagina(27,texto))).Pagina);
        foreach (var texto in new[] { "planta", "fachada", "Apresentar planta de situação, cortes e fachada", "Escala 1:100" })
            Assert.Empty(SelecionarRecortes(4,3,Sha,"outros_documentos",Pagina(1,texto)));
    }

    [Fact]
    public void mesma_folha_em_duas_categorias_mantem_o_vinculo_com_a_proposta_atual()
    {
        var anexo = SelecionarRecortes(8,1,Sha,"outros_documentos",Pagina(3,Planta));
        var projeto = SelecionarRecortes(8,6,Sha.ToUpperInvariant(),"projetos",Pagina(3,Planta));
        foreach (var candidatos in new[] { anexo.Concat(projeto), projeto.Concat(anexo) })
        {
            var r = Assert.Single(OrdenarRecortes(8,candidatos,12));
            Assert.Equal(6,r.Peca);
            Assert.Equal("prancha",r.Tipo);
        }
    }

    [Fact]
    public async Task falha_transitoria_na_imagem_nao_fica_memorizada_e_hash_invalido_nao_e_anexado()
    {
        using var p = Ambiente.PastaDeTeste("vista-invalida");
        var pasta = Directory.CreateDirectory(Path.Combine(p,"execucao")).FullName;
        var dir = Directory.CreateDirectory(Path.Combine(p,"cache-pecas",Sha)).FullName;
        var png = Path.Combine(dir,"pagina.png");
        File.WriteAllBytes(png,Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+aVnUAAAAASUVORK5CYII="));
        var alvo = new RecorteDireto(1,Sha,4,"prancha");
        var chamadas = 0;
        var cache = new CacheDeVistas(pasta, (_,_) =>
        {
            if (++chamadas == 1) throw new IOException("Falha fictícia.");
            return Task.FromResult(new JsonObject { ["arquivo"]=png });
        });
        await Assert.ThrowsAsync<IOException>(()=>cache.ObterAsync(alvo,55));
        File.WriteAllText(Path.Combine(dir,"sha256"),new string('0',64));
        await Assert.ThrowsAsync<InvalidDataException>(()=>cache.ObterAsync(alvo,55));
        File.WriteAllText(Path.Combine(dir,"sha256"),EstadoDisco.Ler(png).Sha256);
        Assert.Equal(png,await cache.ObterAsync(alvo,55));
        Assert.Equal(3,chamadas);
    }

    [Fact]
    public void titularidade_alterna_requerimento_registro_e_carimbo_em_vez_de_esgotar_a_primeira_peca()
    {
        var registros = string.Concat(Enumerable.Range(1,8).Select(i=>Pagina(i,"assinatura digital")));
        var anexos = SelecionarRecortes(2,1,Sha,"escritura_certidao",registros)
            .Concat(SelecionarRecortes(2,2,new string('b',64),"outros_documentos",Pagina(2,"REQUERIMENTO DE APROVAÇÃO")))
            .Concat(SelecionarRecortes(2,3,new string('c',64),"projetos",Pagina(1,Planta)))
            .Concat(SelecionarRecortes(2,4,new string('d',64),"outros_documentos",Pagina(3,"")));
        var r = OrdenarRecortes(2,anexos,6);
        Assert.Equal(5,r.Length);
        Assert.Equal(4,r.Take(4).Select(a=>a.Peca).Distinct().Count());
        Assert.Contains(r,a=>a.Tipo=="registro");
        Assert.Contains(r,a=>a.Tipo=="carimbo");
        Assert.Contains(r,a=>a.Tipo=="requerimento");
        Assert.Equal(4,AreaDoRecorte("requerimento",465,615).Length);
    }

    [Fact]
    public void respeita_reserva_e_prioriza_o_assunto_comparando_vistas_de_mais_de_uma_peca()
    {
        var atuais = string.Concat(Enumerable.Range(1,7).Select(i=>Pagina(i,Planta))) +
            Pagina(11,"PLANTA DE GARAGEM | VAGAS E MANOBRA\nESC. 1:100");
        var r = SelecionarRecortes(11,4,Sha,"projetos",atuais)
            .Concat(SelecionarRecortes(11,5,Sha.ToUpperInvariant(),"projetos",atuais))
            .Concat(SelecionarRecortes(11,9,new string('b',64),"outros_documentos",Pagina(24,Planta))).ToArray();
        Assert.Empty(OrdenarRecortes(11,r,1));
        Assert.Empty(OrdenarRecortes(11,r,-1));
        Assert.Empty(OrdenarRecortes(15,r,8));
        var tres = OrdenarRecortes(11,r,4);
        Assert.Equal(3,tres.Length);
        Assert.Equal(11,tres[0].Pagina);
        Assert.Contains(tres.Take(2),x=>x.Peca==9);
        var varios = OrdenarRecortes(11,r,8);
        Assert.InRange(varios.Length,3,6);
        Assert.Equal(varios.Length,varios.Select(x=>(x.Sha.ToLowerInvariant(),x.Pagina)).Distinct().Count());
        Assert.True(OrdenarRecortes(5,r,30).Length<=6);
    }

    [Fact]
    public async Task reutiliza_somente_o_mesmo_hash_pagina_e_parametros_na_mesma_execucao()
    {
        using var p = Ambiente.PastaDeTeste("vista-cache");
        var pasta = Directory.CreateDirectory(Path.Combine(p,"execucao")).FullName;
        var fonte = Path.Combine(pasta,"peca.pdf");
        File.WriteAllText(fonte,"%PDF-ficticio");
        var sha = EstadoDisco.Ler(fonte).Sha256;
        var alvo = new RecorteDireto(1,sha,4,"prancha");
        var manifesto = new JsonObject { ["pecas"] = new JsonArray(new JsonObject { ["sha256"]=sha, ["caminho"]=fonte }) };
        File.WriteAllText(Path.Combine(pasta,"entrada-editor.json"),manifesto.ToJsonString());
        var chamadas = 0;
        var cache = new CacheDeVistas(pasta, async (nome,args) =>
        {
            Assert.Equal("preparar-peca.mjs",nome);
            Assert.Equal(sha.ToLowerInvariant(),args[0]);
            Assert.Equal("pagina",args[1]);
            var n=Interlocked.Increment(ref chamadas);
            await Task.Yield();
            var dir=Directory.CreateDirectory(Path.Combine(p,"cache-pecas",new string((char)('a'+n),64))).FullName;
            var png=Path.Combine(dir,"pagina.png");
            File.WriteAllBytes(png,Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+aVnUAAAAASUVORK5CYII="));
            File.WriteAllText(Path.Combine(dir,"sha256"),EstadoDisco.Ler(png).Sha256);
            return new JsonObject { ["arquivo"]=png };
        });
        var vistas = await Task.WhenAll(Enumerable.Range(1,6).Select(_=>cache.ObterAsync(alvo,55)));
        Assert.Equal(1,chamadas);
        Assert.Single(vistas.Distinct());
        Assert.Equal(vistas[0],await cache.ObterAsync(alvo with {Tipo="carimbo",Sha=sha.ToLowerInvariant()},55));
        Assert.NotEqual(vistas[0],await cache.ObterAsync(alvo with {Pagina=5},55));
        var perto=await cache.ObterAsync(alvo,165,[10,10,240,180]);
        Assert.NotEqual(perto,await cache.ObterAsync(alvo,165,[11,10,240,180]));
        Assert.Equal(4,chamadas);
        File.AppendAllText(vistas[0],"alterada");
        File.WriteAllText(Path.Combine(Path.GetDirectoryName(vistas[0])!,"sha256"),EstadoDisco.Ler(vistas[0]).Sha256);
        await Assert.ThrowsAsync<InvalidDataException>(()=>cache.ObterAsync(alvo,55));
        File.AppendAllText(fonte,"alterada");
        await Assert.ThrowsAsync<InvalidDataException>(()=>cache.ObterAsync(alvo,165,[10,10,240,180]));
    }
}
