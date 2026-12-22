using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Xunit;

namespace Pmvni.Agentes.Testes;

public sealed class ConferenciaEditorTestes
{
    const string Id = "execucao-ficticia";
    const string Controle = "conferencia-editor.json";
    static string Arquivo(string pasta,string nome) => Path.Combine(pasta,nome);
    static void Json(string pasta,string nome,object valor) =>
        File.WriteAllText(Arquivo(pasta,nome),JsonSerializer.Serialize(valor));

    static string Preparar(string pasta)
    {
        File.WriteAllText(Arquivo(pasta,"id-execucao.txt"),Id);
        var plano = Enumerable.Range(1,15).Select(id=>new
        {
            id,modelo="teste",esforco="medium",nome="Grupo "+id,
            secoes=Enumerable.Range(1,28).Where(n=>(n-1)%15+1==id).ToArray()
        }).ToArray();
        Json(pasta,"grupos.json",plano);
        static object Prova(int numero)=>new{numero,estado="ANALISADO",evidencia="Folha fictícia"};
        var grupos=plano.Select(g=>new
        {
            g.id,g.modelo,g.esforco,id_execucao=Id,auditoria="conferida",secoes=g.secoes.Select(Prova),
            evidencias_usadas=new[]{"origem"},perfil_efetivo=new {situacao="confirmado",g.modelo,g.esforco,sessao="teste",fonte="ensaio"}
        }).ToArray();
        Json(pasta,"matriz-evidencias.json",new{id_execucao=Id,grupos,evidencias=new{origem=new{tipo="leitura",valor="exemplo",grupo=1}}});
        var dados=Arquivo(pasta,"dados.json");
        File.WriteAllText(dados,"""{"itens":[{"id":"x","situacao":"NAO_ATENDE"}]}""",new UTF8Encoding(true));
        var hash=Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(dados)));
        var selo=new{id_execucao=Id,situacao="concluida",dados_sha256=hash};
        var itens=new[]{new{id="x",auditado=true,evidencia="Página de ensaio"}};
        Json(pasta,"auditoria-final.json",new{id_execucao=Id,situacao="concluida",revisao_integral=selo,itens,
            section_audit=Enumerable.Range(1,28).Select(Prova),controles_28=Enumerable.Range(1,8).Select(Prova)});
        Json(pasta,"conferencia.json",new{id_execucao=Id,grupos,revisao_integral=selo,itens,
            auditoria=new{id_execucao=Id,situacao="concluida"}});
        return hash;
    }

    [Theory]
    [InlineData("em_andamento")]
    [InlineData("recusada")]
    [InlineData("outra_execucao")]
    [InlineData("outra_versao")]
    [InlineData("texto_em_ok")]
    [InlineData("incompleta")]
    [InlineData("duplicada")]
    [InlineData("pasta")]
    [InlineData("apagada")]
    public void Pendencia_impede_fechamento_e_media_mas_preserva_contagens(string estado)
    {
        using var pasta=Ambiente.PastaDeTeste("pendencia-editor");
        var hash=Preparar(pasta);
        var caminho=Arquivo(pasta,Controle);
        switch(estado)
        {
            case "em_andamento": Json(pasta,Controle,new{id_execucao=Id,dados_sha256="",ok=false,motivo="Iniciando"});break;
            case "recusada": Json(pasta,Controle,new{id_execucao=Id,dados_sha256=hash,ok=false,motivo="Dado privado de teste"});break;
            case "outra_execucao": Json(pasta,Controle,new{id_execucao="outra",dados_sha256=hash,ok=true,motivo=""});break;
            case "outra_versao": Json(pasta,Controle,new{id_execucao=Id,dados_sha256=new string('0',64),ok=true,motivo=""});break;
            case "texto_em_ok": Json(pasta,Controle,new{id_execucao=Id,dados_sha256=hash,ok="true",motivo=""});break;
            case "incompleta": File.WriteAllText(caminho,"{");break;
            case "duplicada": File.WriteAllText(caminho,$$"""{"id_execucao":"{{Id}}","dados_sha256":"{{hash}}","ok":false,"ok":true,"motivo":""}""");break;
            case "pasta": Directory.CreateDirectory(caminho);break;
            case "apagada": Json(pasta,"sessoes-editor.json",new{id_execucao=Id});break;
        }
        var monitor=OrquestradorAnalise.LerMonitorChatGpt(pasta);
        Assert.False(monitor.CoberturaConfirmada);
        Assert.False(monitor.Revisao.Integral);
        Assert.Equal((15,28,1,28,8),(monitor.GruposConcluidos,monitor.VerificacoesConcluidas,
            monitor.Auditoria.Feitos,monitor.Revisao.Secoes,monitor.Revisao.Controles));
        Assert.NotNull(monitor.Resultados);
        Assert.False(IndicadoresPorVersao.CoberturaComparavel(pasta));
        var aviso=OrquestradorAnalise.AvisoDeCobertura(monitor);
        Assert.Contains("Editor",aviso);
        Assert.DoesNotContain("Dado privado",aviso);
        Assert.False(OrquestradorAnalise.LerMonitorChatGpt(pasta,[]).CoberturaConfirmada);
        Assert.True(OrquestradorAnalise.LerMonitorChatGpt(pasta,["x"]).CoberturaConfirmada);
    }

    [Fact]
    public void Ausencia_legada_e_fechamento_confirmado_preservam_a_cobertura()
    {
        using var pasta=Ambiente.PastaDeTeste("vinculo-editor");
        var hash=Preparar(pasta);
        Assert.True(OrquestradorAnalise.LerMonitorChatGpt(pasta).CoberturaConfirmada);
        Assert.True(IndicadoresPorVersao.CoberturaComparavel(pasta));
        Json(pasta,Controle,new{id_execucao=Id,dados_sha256=hash,ok=false,motivo="pendência"});
        Assert.False(OrquestradorAnalise.LerMonitorChatGpt(pasta).CoberturaConfirmada);
        Json(pasta,Controle,new{id_execucao=Id,dados_sha256=hash,ok=true,motivo=""});
        var monitor=OrquestradorAnalise.LerMonitorChatGpt(pasta);
        Assert.True(monitor.CoberturaConfirmada);
        Assert.Null(OrquestradorAnalise.AvisoDeCobertura(monitor));
        Assert.True(OrquestradorAnalise.LerMonitorChatGpt(pasta,[]).CoberturaConfirmada);
        Assert.True(IndicadoresPorVersao.CoberturaComparavel(pasta));
        File.AppendAllText(Arquivo(pasta,"dados.json")," ");
        Assert.False(OrquestradorAnalise.LerMonitorChatGpt(pasta).CoberturaConfirmada);
        Assert.False(IndicadoresPorVersao.CoberturaComparavel(pasta));
    }

    static (JsonObject Fim, JsonObject Etapas) Fechamento(string hash)
    {
        var fim = JsonSerializer.SerializeToNode(new
        {
            id_execucao = Id, versao = new { dados_sha256 = hash }, total = 1, com_prova = 1,
            ok = true, pronto_para_gerar = true, proxima_acao = "concluida",
            revisao = new { vinculada = true, selo_atual = true, situacao = "concluida" }
        })!.AsObject();
        foreach (var nome in new[] { "gerador", "original_nao_reaberto", "grupos", "consolidacao", "reservas", "sem_vinculo",
            "pendencias", "trabalho", "reavaliar", "objecoes", "correcoes_pendentes", "secoes", "controles", "impedimentos" })
            fim[nome] = new JsonArray();
        var etapas = JsonSerializer.SerializeToNode(new
        {
            id_execucao = Id, fluxo_editor = 1, confirmados = 15, pendencias = new { },
            pronto_para_montar = true, perfis_a_conferir = Array.Empty<int>()
        })!.AsObject();
        return (fim, etapas);
    }

    [Theory]
    [InlineData("ok")]
    [InlineData("id_execucao")]
    [InlineData("hash")]
    [InlineData("proxima_acao")]
    [InlineData("gerador")]
    [InlineData("original_nao_reaberto")]
    [InlineData("impedimentos")]
    [InlineData("objecoes")]
    [InlineData("perfis_a_conferir")]
    [InlineData("grupo")]
    [InlineData("etapas")]
    [InlineData("incompleta")]
    [InlineData("confirmados_malformado")]
    public void Pronto_para_gerar_nao_basta_para_o_fechamento(string problema)
    {
        var hash = new string('a', 64);
        var (fim, etapas) = Fechamento(hash);
        Assert.Equal((true, hash, ""), OrquestradorAnalise.AvaliarConferenciaEditor(fim, etapas, Id, hash));
        switch (problema)
        {
            case "ok": fim["ok"] = false; break;
            case "id_execucao": fim["id_execucao"] = "anterior"; break;
            case "hash": hash = new string('b', 64); break;
            case "proxima_acao": fim["proxima_acao"] = "sincronizar_gerador"; break;
            case "perfis_a_conferir": etapas[problema]!.AsArray().Add(4); break;
            case "grupo": etapas["pendencias"]!["2"] = new JsonArray("falta"); etapas["confirmados"] = 14; break;
            case "etapas": etapas["id_execucao"] = "anterior"; break;
            case "incompleta": etapas.Remove("confirmados"); break;
            case "confirmados_malformado": etapas["confirmados"] = JsonNode.Parse("1.5"); break;
            default: fim[problema]!.AsArray().Add("x"); break;
        }
        var resultado = OrquestradorAnalise.AvaliarConferenciaEditor(fim, etapas, Id, hash);
        Assert.False(resultado.Ok);
        Assert.NotEmpty(resultado.Motivo);
    }

    [Fact]
    public void Pacote_parcial_atual_pode_abrir_pacote_antigo_precisa_ser_remontado()
    {
        using var pasta = Ambiente.PastaDeTeste("pacote-editor");
        var hash = Preparar(pasta);
        var dados = File.ReadAllBytes(Arquivo(pasta, "dados.json"));
        var outro = dados.Append((byte)' ').ToArray();
        Assert.False(OrquestradorAnalise.VerificarVersaoDaEntrega(pasta, Id, outro, default).Fechamento.Exigida);
        OrquestradorAnalise.GravarConferenciaEditor(pasta, Id, false, "", "em andamento");
        var parcial = OrquestradorAnalise.VerificarVersaoDaEntrega(pasta, Id, dados, default);
        Assert.Equal(hash, parcial.Hash);
        Assert.NotNull(parcial.Fechamento.Pendencia);
        OrquestradorAnalise.GravarConferenciaEditor(pasta, Id, true, hash, "");
        Assert.Null(OrquestradorAnalise.VerificarVersaoDaEntrega(pasta, Id, dados, default).Fechamento.Pendencia);
        Assert.Throws<InvalidDataException>(() => OrquestradorAnalise.VerificarVersaoDaEntrega(pasta, Id, outro, default));
        File.WriteAllBytes(Arquivo(pasta, "dados.json"), outro);
        Assert.Throws<InvalidDataException>(() => OrquestradorAnalise.VerificarVersaoDaEntrega(pasta, Id, dados, default));
        Assert.NotNull(OrquestradorAnalise.VerificarVersaoDaEntrega(pasta, Id, outro, default).Fechamento.Pendencia);
    }

    [Theory]
    [InlineData("sem_vinculo")]
    [InlineData("sem_sessao")]
    [InlineData("sem_fonte")]
    public void O_visto_da_fila_nao_substitui_as_provas_da_matriz(string problema)
    {
        using var pasta = Ambiente.PastaDeTeste("matriz-editor");
        var hash = Preparar(pasta);
        var matriz = JsonNode.Parse(File.ReadAllText(Arquivo(pasta, "matriz-evidencias.json")))!.AsObject();
        if (problema == "sem_vinculo") matriz["evidencias"] = new JsonObject();
        else matriz["grupos"]![7]!["perfil_efetivo"]!.AsObject().Remove(problema == "sem_sessao" ? "sessao" : "fonte");
        Json(pasta, "matriz-evidencias.json", matriz);
        Assert.True(IndicadoresPorVersao.CoberturaComparavel(pasta));
        OrquestradorAnalise.GravarConferenciaEditor(pasta, Id, true, hash, "");
        var m = OrquestradorAnalise.LerMonitorChatGpt(pasta);
        Assert.False(m.CoberturaConfirmada);
        Assert.Equal(15, m.GruposConcluidos);
        Assert.Equal(28, m.VerificacoesConcluidas);
        Assert.NotNull(OrquestradorAnalise.AvisoDeCobertura(m));
        Assert.False(IndicadoresPorVersao.CoberturaComparavel(pasta));
    }

    [Theory]
    [InlineData("id_execucao")]
    [InlineData("auditoria")]
    [InlineData("grupos")]
    [InlineData("versao")]
    public void O_visto_nao_cobre_uma_conferencia_modificada(string problema)
    {
        using var pasta = Ambiente.PastaDeTeste("selo-editor");
        var hash = Preparar(pasta);
        OrquestradorAnalise.GravarConferenciaEditor(pasta, Id, true, hash, "");
        var c = JsonNode.Parse(File.ReadAllText(Arquivo(pasta, "conferencia.json")))!.AsObject();
        Assert.Equal(hash, OrquestradorAnalise.VersaoDaConferenciaIntegral(c, Id));
        switch (problema)
        {
            case "id_execucao": c["id_execucao"] = "anterior"; break;
            case "auditoria": c["auditoria"]!["situacao"] = "reaberta"; break;
            case "grupos": c["grupos"]![8]!["id"] = 15; break;
            case "versao": c["revisao_integral"]!["dados_sha256"] = new string('d', 64); break;
        }
        Json(pasta, "conferencia.json", c);
        Assert.NotEqual(hash, OrquestradorAnalise.VersaoDaConferenciaIntegral(c, Id));
        Assert.False(OrquestradorAnalise.LerMonitorChatGpt(pasta).CoberturaConfirmada);
        Assert.False(OrquestradorAnalise.LerMonitorChatGpt(pasta, []).CoberturaConfirmada);
        Assert.False(IndicadoresPorVersao.CoberturaComparavel(pasta));
    }

    [Theory]
    [InlineData("confirmada")]
    [InlineData("auditoria_anterior")]
    [InlineData("falha_do_script")]
    [InlineData("lote_com_pendencia")]
    [InlineData("grupo_com_pendencia")]
    [InlineData("mudou_durante_conferencia")]
    public async Task Reauditoria_exige_nova_prova_e_conferencia_antes_de_aceitar(string caso)
    {
        using var pasta = Ambiente.PastaDeTeste("reauditoria-editor");
        var inicio = DateTime.UtcNow.AddSeconds(-10);
        var hash = Preparar(pasta);
        OrquestradorAnalise.GravarConferenciaEditor(pasta, Id, false, "", "em andamento");
        var (fim, etapas) = Fechamento(hash);
        if (caso == "auditoria_anterior") File.SetLastWriteTimeUtc(Arquivo(pasta, "auditoria-final.json"), inicio.AddMinutes(-1));
        if (caso == "lote_com_pendencia") fim["original_nao_reaberto"]!.AsArray().Add("x");
        Json(pasta, "marcos.json", new { });
        var chamadas = new List<string>();
        Task<JsonObject> Script(string nome, string[] args)
        {
            chamadas.Add(nome);
            switch (nome)
            {
                case "conferir-lote.mjs":
                    Assert.Equal(new[] { "--base", "marcos.json", "--marcos" }, args);
                    if (caso == "falha_do_script") throw new InvalidDataException("diagnóstico indisponível");
                    return Task.FromResult(fim);
                case "etapas.mjs":
                    Assert.Equal(new[] { "--todas" }, args);
                    if (caso == "grupo_com_pendencia")
                    {
                        etapas["pendencias"]!["12"] = new JsonArray("faltam provas");
                        etapas["confirmados"] = 14;
                    }
                    if (caso == "mudou_durante_conferencia") File.AppendAllText(Arquivo(pasta, "dados.json"), " ");
                    return Task.FromResult(etapas);
                default: throw new InvalidOperationException("Script inesperado.");
            }
        }
        var prova = await OrquestradorAnalise.RevalidarConferenciaEditorAsync(pasta, Id, inicio, Script, default);
        Assert.False(OrquestradorAnalise.LerMonitorChatGpt(pasta, []).CoberturaConfirmada);
        if (caso == "confirmada")
        {
            Assert.Equal((true, hash, ""), prova);
            Assert.Equal(new[] { "conferir-lote.mjs", "etapas.mjs" }, chamadas);
        }
        else
        {
            Assert.False(prova.Ok);
            Assert.NotEmpty(prova.Motivo);
            if (caso == "auditoria_anterior") Assert.Empty(chamadas);
            if (caso == "falha_do_script") Assert.Single(chamadas);
        }
    }
}
