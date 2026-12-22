using System.Text.Json.Nodes;
using Xunit;

namespace Pmvni.Agentes.Testes;

public class RetomadaDoGrupoTestes
{
    const string Execucao = "ensaio";
    const string Sessao = "016b83a4-3147-4c25-93c2-04130d0c1699";
    static readonly PerfilDoPlugin Perfil = new("modelo-de-teste", "baixo");

    sealed class Caso
    {
        internal JsonObject Matriz { get; }
        internal JsonObject Ficha { get; }
        internal JsonObject Recibo { get; }
        internal JsonObject Grupo => Matriz["grupos"]![0]!.AsObject();
        internal JsonObject Efetivo => Grupo["perfil_efetivo"]!.AsObject();
        internal JsonArray Sessoes => Recibo["sessoes"]!.AsArray();
        internal JsonObject Oficial => Sessoes[1]!.AsObject();
        internal Caso()
        {
            Ficha = JsonNode.Parse("""
                {"id_execucao":"ensaio","id":2,"auditoria":"pendente",
                 "secoes":[{"numero":3,"estado":"ANALISADO","evidencia":"Exemplo."}],
                 "achados":[{"id":"OF-TESTE","secao":3,"fonte":{"pagina":4}}],
                 "evidencias_usadas":["fato"],"pecas_usadas":["ficticia.pdf"]}
                """)!.AsObject();
            Ficha["sessao_agente"] = Sessao;
            var grupo = Ficha.DeepClone().AsObject();
            grupo["modelo"] = Perfil.Modelo;
            grupo["esforco"] = Perfil.Esforco;
            grupo["revisao_registro"] = 3;
            grupo["perfil_efetivo"] = new JsonObject
            {
                ["modelo"] = Perfil.Modelo, ["esforco"] = Perfil.Esforco, ["situacao"] = "confirmado",
                ["sessao"] = Sessao, ["origem"] = "editor_exec", ["funcao"] = "grupo-02", ["fonte"] = "registro de teste"
            };
            grupo["evidencias_usadas"]!.AsArray().Insert(0,"anterior");
            grupo["pecas_usadas"]!.AsArray().Add("outra.pdf");
            Matriz = new JsonObject { ["id_execucao"] = Execucao, ["grupos"] = new JsonArray(grupo) };
            static JsonObject Sess(string id, string funcao) => new()
            {
                ["id"] = id, ["funcao"] = funcao, ["modelo"] = Perfil.Modelo, ["esforco"] = Perfil.Esforco
            };
            Recibo = new JsonObject
            {
                ["id_execucao"] = Execucao,
                ["sessoes"] = new JsonArray(Sess(Guid.NewGuid().ToString(),"grupo-02"),
                    Sess(Sessao,"grupo-02"), Sess(Guid.NewGuid().ToString(),"grupo-01"))
            };
        }
        internal string? Conferir(int numero = 2, string execucao = Execucao, PerfilDoPlugin? perfil = null) =>
            OrquestradorAnalise.SessaoParaConcluirGrupo(Matriz,Ficha,Recibo,execucao,numero,perfil ?? Perfil);
    }

    [Fact]
    public void aceita_so_a_ultima_sessao_da_funcao_e_as_fontes_acumuladas_sem_mudar_os_registros()
    {
        var c = new Caso();
        var antes = new[] { c.Matriz, c.Ficha, c.Recibo }.Select(n=>n.ToJsonString()).ToArray();
        Assert.Equal(Sessao,c.Conferir());
        Assert.Equal(antes,new[] { c.Matriz, c.Ficha, c.Recibo }.Select(n=>n.ToJsonString()).ToArray());
        c.Ficha["achados"] = new JsonArray();
        c.Grupo["achados"] = new JsonArray();
        Assert.Equal(Sessao,c.Conferir());
    }

    [Fact]
    public void matriz_ficha_e_recibo_sao_obrigatorios_e_identificados()
    {
        var c = new Caso();
        Assert.Null(OrquestradorAnalise.SessaoParaConcluirGrupo(null,c.Ficha,c.Recibo,Execucao,2,Perfil));
        Assert.Null(OrquestradorAnalise.SessaoParaConcluirGrupo(c.Matriz,null,c.Recibo,Execucao,2,Perfil));
        Assert.Null(OrquestradorAnalise.SessaoParaConcluirGrupo(c.Matriz,c.Ficha,null,Execucao,2,Perfil));
        Assert.Null(c.Conferir(1));
        Assert.Null(c.Conferir(16));
        Assert.Null(c.Conferir(execucao:"outra"));
        Assert.Null(c.Conferir(perfil:new("outro",Perfil.Esforco)));
        Assert.Null(c.Conferir(perfil:new(Perfil.Modelo,"alto")));
        foreach (var alvo in new Func<Caso,JsonObject>[] { x=>x.Matriz,x=>x.Ficha,x=>x.Grupo,x=>x.Recibo })
        {
            var teste = new Caso();
            alvo(teste)["id_execucao"]="outra";
            Assert.Null(teste.Conferir());
        }
    }

    [Fact]
    public void recuperacao_de_mensagem_sem_ficha_exige_recibo_integro_e_a_ultima_tentativa_da_funcao()
    {
        var c = new Caso();
        string? Ultima() => OrquestradorAnalise.UltimaSessaoDoGrupo(c.Recibo,Execucao,2,Perfil);
        Assert.Equal(Sessao,Ultima());
        Assert.Null(OrquestradorAnalise.UltimaSessaoDoGrupo(null,Execucao,2,Perfil));
        Assert.Null(OrquestradorAnalise.UltimaSessaoDoGrupo(c.Recibo,"anterior",2,Perfil));
        Assert.Null(OrquestradorAnalise.UltimaSessaoDoGrupo(c.Recibo,Execucao,3,Perfil));
        Assert.Null(OrquestradorAnalise.UltimaSessaoDoGrupo(c.Recibo,Execucao,0,Perfil));
        var nova = c.Oficial.DeepClone().AsObject();
        nova["id"] = Guid.NewGuid().ToString();
        c.Sessoes.Add(nova);
        Assert.Equal(nova["id"]!.ToString(),Ultima());
        Assert.Null(c.Conferir());
        nova["modelo"]="diferente";
        Assert.Null(Ultima());
        nova["modelo"]=Perfil.Modelo;
        nova["id"]=Guid.Empty.ToString();
        Assert.Null(Ultima());
        nova["id"]=Sessao.ToUpperInvariant();
        Assert.Null(Ultima());
    }

    [Fact]
    public void recusa_mudanca_no_perfil_ou_ausencia_de_confirmacao_efetiva()
    {
        foreach (var mudar in new Action<Caso>[]
        {
            c=>c.Ficha["auditoria"]="conferida", c=>c.Grupo["auditoria"]="conferida",
            c=>c.Grupo["modelo"]="outro", c=>c.Grupo["esforco"]="alto", c=>c.Ficha["modelo"]="outro",
            c=>c.Grupo["perfil_efetivo"]=null, c=>c.Efetivo["origem"]="outra", c=>c.Efetivo["fonte"]=" ",
            c=>c.Efetivo["fonte"]="—",
            c=>c.Efetivo["situacao"]="nao_confirmado", c=>c.Efetivo["funcao"]="grupo-03",
            c=>c.Efetivo["modelo"]="outro", c=>c.Efetivo["esforco"]="alto",
            c=>c.Efetivo["sessao"]=Guid.NewGuid().ToString(), c=>c.Oficial["modelo"]="outro",
            c=>c.Oficial["esforco"]="alto", c=>c.Oficial["funcao"]="grupo-01",
            c=>c.Ficha["sessao_agente"]=Guid.NewGuid().ToString(), c=>c.Grupo["sessao_agente"]=null,
            c=>c.Ficha["perfil_efetivo"]=new JsonObject { ["origem"]="outra" }
        })
        {
            var c = new Caso();
            mudar(c);
            Assert.Null(c.Conferir());
        }
    }

    [Fact]
    public void recusa_duplicidade_ambiguidade_de_outra_funcao_e_sessao_posterior_mesmo_se_de_outro_perfil()
    {
        foreach (var mudar in new Action<Caso>[]
        {
            c=>c.Sessoes.Add(c.Oficial.DeepClone()), c=>c.Sessoes[2]!["id"]=Sessao.ToUpperInvariant(),
            c=>c.Sessoes[0]!["id"]=c.Sessoes[2]!["id"]!.ToString(),
            c=>c.Sessoes.Add(new JsonObject { ["id"]=Guid.NewGuid().ToString(),["funcao"]="grupo-02",
                ["modelo"]="outro",["esforco"]=Perfil.Esforco }),
            c=>c.Sessoes.Add("registro incorreto"), c=>c.Sessoes.Add(new JsonObject()),
            c=>c.Matriz["grupos"]!.AsArray().Add(c.Grupo.DeepClone()),
            c=>c.Matriz["grupos"]!.AsArray().Add(new JsonObject { ["id"]=8, ["sessao_agente"]=Sessao }),
            c=>c.Matriz["grupos"]!.AsArray().Add(new JsonObject { ["id"]="2" }),
            c=>c.Grupo["id"]="2", c=>c.Ficha["id"]=3
        })
        {
            var c = new Caso();
            mudar(c);
            Assert.Null(c.Conferir());
        }
    }

    [Theory]
    [InlineData("/root/grupo-02")]
    [InlineData("00000000-0000-0000-0000-000000000000")]
    [InlineData("016b83a431474c2593c204130d0c1699")]
    [InlineData(" 016b83a4-3147-4c25-93c2-04130d0c1699")]
    public void rejeita_identificador_invalido_ainda_que_repetido_em_todos_os_registros(string id)
    {
        var c = new Caso();
        c.Grupo["sessao_agente"]=id;
        c.Ficha["sessao_agente"]=id;
        c.Efetivo["sessao"]=id;
        c.Oficial["id"]=id;
        Assert.Null(c.Conferir());
    }

    [Fact]
    public void rejeita_corpo_divergente_ou_duplicado_e_fontes_nao_preservadas()
    {
        foreach (var mudar in new Action<Caso>[]
        {
            c=>c.Ficha["secoes"]![0]!["evidencia"]="outra", c=>c.Ficha["secoes"]=null,
            c=>c.Ficha["achados"]![0]!["fonte"]!["pagina"]=7, c=>c.Grupo["achados"]=new JsonArray(),
            c=>c.Ficha["pecas_usadas"]!.AsArray().Add("ausente.pdf"),
            c=>c.Ficha["evidencias_usadas"]!.AsArray().Add("fora"),
            c=>{ c.Grupo["secoes"]=new JsonArray(); c.Ficha["secoes"]=new JsonArray(); },
            c=>{ c.Ficha["achados"]!.AsArray().Add(c.Ficha["achados"]![0]!.DeepClone());
                c.Grupo["achados"]=c.Ficha["achados"]!.DeepClone(); },
            c=>{ c.Ficha["secoes"]!.AsArray().Add(c.Ficha["secoes"]![0]!.DeepClone());
                c.Grupo["secoes"]=c.Ficha["secoes"]!.DeepClone(); }
        })
        {
            var c = new Caso();
            mudar(c);
            Assert.Null(c.Conferir());
        }
    }
}
