using System.Text.Json;
using System.Text.Json.Nodes;
using Pmvni.Revisao;

namespace Pmvni.Agentes;

public sealed partial class OrquestradorAnalise
{
    /// <summary>Controle da última montagem desta execução. O recibo guarda hashes,
    /// nunca outra cópia do relatório. Só o modelo e os grupos redigem blocos.</summary>
    internal sealed class CacheDaCapa
    {
        sealed record Entradas(string Contexto, string? Processo, bool PorSecao,
            Dictionary<string,string> Blocos, HashSet<(string Campo,string Hash)> Pedidos);
        sealed record Saida(string Hash, JsonObject Dados, byte[] Bytes);
        readonly string pasta, execucao, modelo, esforco;
        readonly Entradas entradas;
        readonly Saida? anterior;
        Saida? aplicada;

        internal IReadOnlyList<string> Gerar { get; }
        internal IReadOnlyList<string> Preservar { get; }
        internal bool PrecisaGerar => Gerar.Count > 0;
        internal string Orientacao => !PrecisaGerar ? "" :
            "\nEscopo desta montagem. Confira e grave em dados-base.json somente os campos " +
            string.Join(", ",Gerar) + ". O Editor conserva os demais campos da mesma execução." +
            (Preservar.Count > 0 ? " Não transcreva nem revise " + string.Join(", ",Preservar) + "." :
                " Refaça a leitura das fontes atuais. Não use dados-base.json anterior como prova.") +
            (entradas.PorSecao
                ? " Confira G8, sem gravar iluminacao na capa. O quadro e suas limitações pertencem exclusivamente a G8. Os demais blocos dos grupos são herdados se omitidos."
                : " Os blocos de G1, G2, G6 e G8 são herdados se omitidos. Só grave uma substituição quando necessária e comprovada.") +
            (entradas.Blocos.ContainsKey("diagrama") ? "" : " O modelo de relatório dispensa o diagrama. Não o gere e não consulte a gráfica.") +
            " Se uma divergência também exigir rever outro campo, informe a necessidade. Não altere os arquivos de controle.";

        internal static CacheDaCapa Avaliar(string pasta, string idExecucao, string modelo, string esforco, bool forcar = false) =>
            new(pasta,idExecucao,modelo,esforco,forcar);

        CacheDaCapa(string pasta, string execucao, string modelo, string esforco, bool forcar)
        {
            if (!IdentificadorDoLote(execucao) || !IdentificadorDoLote(modelo) || !IdentificadorDoLote(esforco))
                throw new InvalidDataException("Informe a execução e o perfil da capa.");
            this.pasta = Path.GetFullPath(pasta);
            this.execucao = execucao;
            this.modelo = modelo;
            this.esforco = esforco;
            entradas = Insumos();
            var manter = new List<string>();
            var recibo = forcar ? null : LerRegistroParcial(Recibo());
            if (entradas.Processo is not null && recibo is not null &&
                TextoProva(recibo["id_execucao"]) == execucao && TextoProva(recibo["modelo"]) == modelo &&
                TextoProva(recibo["esforco"]) == esforco && TextoProva(recibo["contexto_sha256"]) == entradas.Contexto &&
                recibo["blocos"] is JsonObject blocos && blocos.Count == entradas.Blocos.Count &&
                ConferirHashes(recibo,blocos,out var pedidos) &&
                entradas.Blocos.Keys.All(k=>HashDoMonitorValido(TextoProva(blocos[k]))) &&
                LerSaida() is { } salva && TextoProva(recibo["saida_sha256"]) == salva.Hash && Valida(salva.Dados,paraReparo:true))
            {
                anterior = salva;
                foreach (var (campo,hash) in entradas.Blocos)
                    if (TextoProva(blocos[campo]) == hash &&
                        (campo != "capa" || !entradas.PorSecao || PendenciasDaCapa(salva.Dados["capa"]!.AsObject()) is null) &&
                        !entradas.Pedidos.Any(p=>p.Campo==campo && !pedidos.Contains(p.Hash)))
                        manter.Add(campo);
            }
            Preservar = manter;
            Gerar = entradas.Blocos.Keys.Except(manter).ToArray();
        }

        string Arquivo(string nome)
        {
            var caminho = Path.Combine(pasta,nome);
            if (new FileInfo(caminho).LinkTarget is not null)
                throw new InvalidDataException("A montagem requer arquivos da própria execução.");
            return caminho;
        }

        string Recibo()
        {
            if (new DirectoryInfo(Path.Combine(pasta,"monitor-editor")).LinkTarget is not null)
                throw new InvalidDataException("A pasta do recibo da capa não pertence à execução.");
            return Arquivo(Path.Combine("monitor-editor","cache-capa.json"));
        }

        Saida? LerSaida()
        {
            var arquivo = Arquivo("dados-base.json");
            if (!File.Exists(arquivo)) return null;
            var bytes = File.ReadAllBytes(arquivo);
            try
            {
                var inicio = bytes.AsSpan().StartsWith("\uFEFF"u8) ? 3 : 0;
                return JsonNode.Parse(bytes.AsSpan(inicio),documentOptions:LeituraSemRepeticao) is JsonObject dados
                    ? new(HashDoMonitor(bytes),dados,bytes) : null;
            }
            catch (JsonException) { return null; }
        }

        bool Valida(JsonObject dados, bool paraReparo=false)
        {
            if (dados["config"] is not JsonObject { Count: > 0 } || dados["assinatura"] is not JsonObject { Count: > 0 } ||
                dados["fontes"] is not JsonArray { Count: > 0 } fontes ||
                fontes.Any(f=>f is not JsonObject linha || TextoProva(linha["texto"]) is null) ||
                TextoProva(dados["conclusao"]) is null || dados["capa"] is not JsonObject capa ||
                TextoProva(capa["processo"]) is not string identificacao ||
                !paraReparo && entradas.PorSecao && PendenciasDaCapa(capa) is not null ||
                dados.Any(p=>!entradas.Blocos.ContainsKey(p.Key) ||
                    p.Key is not ("conclusao" or "fontes") && p.Value is not JsonObject { Count: > 0 })) return false;

            if (entradas.Processo is null || string.Equals(identificacao.Trim(),entradas.Processo,StringComparison.OrdinalIgnoreCase))
                return true;
            var numero = NomesArquivo.DoProcessoDaCapa(entradas.Processo);
            return numero.Numero.HasValue && numero == NomesArquivo.DoProcessoDaCapa(identificacao);
        }

        void ConferirInsumos()
        {
            var atuais = Insumos();
            if (atuais.Contexto != entradas.Contexto || atuais.Blocos.Count != entradas.Blocos.Count ||
                !atuais.Pedidos.SetEquals(entradas.Pedidos) ||
                entradas.Blocos.Any(b=>atuais.Blocos.GetValueOrDefault(b.Key) != b.Value))
                throw new InvalidDataException("Os insumos da capa mudaram durante a montagem. Confira a versão atual.");
        }

        // Reconstitui a saída parcial antes de montar-dados. Ausência de uma
        // sobreposição é significativa: o montador usa o bloco do grupo dono.
        internal void Aplicar()
        {
            aplicada = null;
            ConferirInsumos();
            var nova = LerSaida() ?? throw new InvalidDataException("O arquivo dados-base.json não contém um objeto válido.");
            if (!PrecisaGerar)
            {
                if (nova.Hash != anterior?.Hash) throw new InvalidDataException("A capa mudou durante o reaproveitamento.");
                aplicada = nova;
                return;
            }
            if (nova.Dados.ContainsKey("id_execucao") && TextoProva(nova.Dados["id_execucao"]) != execucao ||
                nova.Dados.ContainsKey("modelo") && TextoProva(nova.Dados["modelo"]) != modelo ||
                nova.Dados.ContainsKey("esforco") && TextoProva(nova.Dados["esforco"]) != esforco)
                throw new InvalidDataException("A saída da capa não pertence à execução e ao perfil solicitados.");
            var saida = anterior?.Dados.DeepClone().AsObject() ?? new JsonObject();
            foreach (var k in Gerar)
            {
                if (nova.Dados.TryGetPropertyValue(k,out var valor)) saida[k] = valor?.DeepClone();
                else saida.Remove(k);
            }
            if (!Valida(saida))
                throw new InvalidDataException("Confira dados-base.json. Preserve a identificação do processo, config, capa, fontes, conclusao, assinatura e os blocos revisados no formato do relatório.");
            // A reavaliação pode confirmar exatamente o texto anterior. Nesse
            // caso preserve inclusive a ordem, os espaços e a codificação UTF-8.
            var identica = anterior is not null && JsonNode.DeepEquals(anterior.Dados,saida);
            if (identica ? nova.Hash != anterior!.Hash : !JsonNode.DeepEquals(nova.Dados,saida))
            {
                if (LerSaida()?.Hash != nova.Hash) throw new InvalidDataException("A capa mudou durante a recomposição.");
                var texto = identica ? System.Text.Encoding.UTF8.GetString(anterior!.Bytes) : saida.ToJsonString(JsonChatGpt);
                GravarJsonChatGpt(Arquivo("dados-base.json"),texto);
                nova = LerSaida();
                if (nova is null || !JsonNode.DeepEquals(nova.Dados,saida) || identica && nova.Hash != anterior!.Hash)
                    throw new InvalidDataException("Não foi possível confirmar a capa recomposta.");
            }
            aplicada = nova;
        }

        // Só após a montagem bem-sucedida. A etapa de G6 pode ter devolvido
        // ajustes explícitos da tabela, sem permissão para mudar outro bloco.
        internal void Registrar(bool indicesRevisados = false)
        {
            if (aplicada is null || LerSaida() is not { } atual || !Valida(atual.Dados))
                throw new InvalidDataException("A montagem não confirmou uma capa válida.");
            if (atual.Hash != aplicada.Hash)
            {
                var permitida = aplicada.Dados.DeepClone().AsObject();
                if (indicesRevisados && atual.Dados["indices"] is JsonObject tabela &&
                    !JsonNode.DeepEquals(aplicada.Dados["indices"],tabela)) permitida["indices"] = tabela.DeepClone();
                if (JsonNode.DeepEquals(aplicada.Dados,permitida) || !JsonNode.DeepEquals(atual.Dados,permitida))
                    throw new InvalidDataException("A saída da capa mudou durante a montagem.");
            }
            ConferirInsumos();
            if (entradas.Processo is null) return;
            var recibo = new JsonObject
            {
                ["versao"] = 2, ["id_execucao"] = execucao, ["modelo"] = modelo, ["esforco"] = esforco,
                ["contexto_sha256"] = entradas.Contexto, ["saida_sha256"] = atual.Hash,
                ["pedidos"] = JsonSerializer.SerializeToNode(entradas.Pedidos.Select(p=>p.Hash).Order(StringComparer.Ordinal)),
                ["blocos"] = JsonSerializer.SerializeToNode(entradas.Blocos)
            };
            recibo["blocos_sha256"] = Soma(Resumo(recibo["blocos"]),Resumo(recibo["pedidos"]));
            var arquivo = Recibo();
            if (JsonNode.DeepEquals(recibo,LerRegistroParcial(arquivo))) return;
            Directory.CreateDirectory(Path.GetDirectoryName(arquivo)!);
            GravarJsonChatGpt(arquivo,recibo.ToJsonString());
        }

        // Na versão 1 as ressalvas faziam parte do hash do bloco. A versão 2
        // guarda só as impressões dos pedidos ainda ativos por campo. Dar baixa
        // não gera texto. Uma nova ressalva ou uma reabertura exige outra revisão.
        static bool ConferirHashes(JsonObject recibo,JsonObject blocos,out HashSet<string> pedidos)
        {
            pedidos=new(StringComparer.Ordinal);
            if (recibo["versao"] is not JsonValue v || !v.TryGetValue<int>(out var versao)) return false;
            var hash=TextoProva(recibo["blocos_sha256"]);
            if (versao==1) return !recibo.ContainsKey("pedidos") && hash==Resumo(blocos);
            if (versao!=2 || recibo["pedidos"] is not JsonArray lista || hash!=Soma(Resumo(blocos),Resumo(lista)))
                return false;
            foreach(var pedido in lista)
                if (TextoProva(pedido) is not string valor || !HashDoMonitorValido(valor) || !pedidos.Add(valor)) return false;
            return true;
        }

        // Ordenação ordinal apenas nas chaves. Ordem dos itens, linhas,
        // prioridades, texto e valores do documento continuam significativos.
        static string Resumo(JsonNode? no)
        {
            using var memoria = new MemoryStream();
            using (var json = new Utf8JsonWriter(memoria))
            {
                void Escrever(JsonNode? valor)
                {
                    if (valor is JsonObject objeto)
                    {
                        json.WriteStartObject();
                        foreach (var (k,v) in objeto.OrderBy(p=>p.Key,StringComparer.Ordinal))
                        {
                            json.WritePropertyName(k);
                            Escrever(v);
                        }
                        json.WriteEndObject();
                    }
                    else if (valor is JsonArray lista)
                    {
                        json.WriteStartArray();
                        foreach (var item in lista) Escrever(item);
                        json.WriteEndArray();
                    }
                    else if (valor is null) json.WriteNullValue();
                    else valor.WriteTo(json);
                }
                Escrever(no);
            }
            return HashDoMonitor(memoria.ToArray());
        }

        static string Soma(params string?[] valores) => HashDoMonitor(JsonSerializer.SerializeToUtf8Bytes(valores));

        Entradas Insumos()
        {
            JsonObject? Ler(string nome, int grupo = 0)
            {
                var arquivo = Arquivo(nome);
                if (!File.Exists(arquivo)) return null;
                var o = LerRegistroParcial(arquivo);
                if (o is null || (grupo > 0 || o.ContainsKey("id_execucao")) && TextoProva(o["id_execucao"]) != execucao ||
                    grupo > 0 && (o[nome.StartsWith("itens-",StringComparison.Ordinal) ? "grupo" : "id"] is not JsonValue id ||
                        !id.TryGetValue<int>(out var n) || n != grupo))
                    throw new InvalidDataException($"Confira o formato e a identidade de {nome} antes da montagem.");
                return o;
            }
            var idExecucao = Arquivo("id-execucao.txt");
            if (!File.Exists(idExecucao) || File.ReadAllText(idExecucao).Trim() != execucao ||
                Ler("entrada-editor.json") is not JsonObject entrada || entrada["processo"] is not JsonObject processo)
                throw new InvalidDataException("A capa não pôde ser vinculada à execução e ao processo.");
            var identificacao = TextoProva(processo["identificacao"])?.Trim();
            if (identificacao is null && processo["numero"] is not null && processo["ano"] is not null)
                identificacao = processo["numero"] + "/" + processo["ano"];
            var diagrama = !JsonNode.DeepEquals(entrada["diagrama_no_relatorio"],JsonValue.Create(false));
            // Caminho da cópia temporária não identifica uma peça. Mantêm-se
            // caminho relativo, categoria, tamanho e SHA do manifesto do Editor.
            if (entrada["pecas"] is JsonArray pecas)
                foreach (var p in pecas.OfType<JsonObject>())
                    if (TextoProva(p["sha256"]) is { Length:64 }) p.Remove("caminho");
            entrada.Remove("fontes_kit");
            var contexto = Soma(execucao,modelo,esforco,Resumo(entrada));
            // Vistos, lotes e baixas do auditor não mudam a redação. Preserve a
            // ressalva original na auditoria, sem inferir o assunto pelo texto.
            var auditoria = Ler("auditoria-final.json");
            var ressalvas = new List<(string? Alvo,string? Id,string Hash)>();
            foreach (var chave in new[] { "correcoes","correcoes_necessarias","objecoes_registradas" })
            {
                if (auditoria?[chave] is null) continue;
                if (auditoria[chave] is not JsonArray ajustes)
                    throw new InvalidDataException($"Confira {chave} na auditoria da capa.");
                foreach (var ajuste in ajustes)
                {
                    var pedido=ajuste as JsonObject;
                    if (pedido!=null && RespostaDoLote.Resolvida(pedido))
                        continue;
                    var alvo = TextoProva(pedido?["bloco"]);
                    if (alvo == "diagrama" && !diagrama) continue;
                    ressalvas.Add((alvo,TextoProva(pedido?["id"]??pedido?["item"]),Soma(chave,Resumo(ajuste))));
                }
            }
            var porItem=ressalvas.Any(r=>r.Alvo is null && r.Id is not null);
            var donos=new Dictionary<string,int>(StringComparer.Ordinal);
            var conferidos=new Dictionary<string,int>(StringComparer.Ordinal);
            JsonObject? incorporados=null;
            var conferencia=porItem ? Ler("conferencia.json") : null;
            if (TextoProva(conferencia?["id_execucao"])==execucao && conferencia!["itens"] is JsonArray vinculados)
            {
                incorporados=conferencia["correspondencia_ids"] as JsonObject;
                foreach (var item in vinculados.OfType<JsonObject>())
                {
                    if (TextoProva(item["id"]) is not string id) continue;
                    if (item.ContainsKey("id_execucao") && TextoProva(item["id_execucao"])!=execucao ||
                        item["grupo"] is not JsonValue g || !g.TryGetValue<int>(out var n) || n is <1 or >15 ||
                        !conferidos.TryAdd(id,n)) conferidos[id]=0;
                }
            }
            var consulta = Resumo(Ler("consulta-qgis.json"));
            var data = Resumo(Ler("data-analise.json"));
            var matriz = Ler("matriz-evidencias.json");
            var provas = matriz?["evidencias"] as JsonObject;
            var fichas = new Dictionary<int,JsonObject>();
            if (matriz is not null)
            {
                if (TextoProva(matriz["id_execucao"]) != execucao || matriz["grupos"] is not JsonArray registros)
                    throw new InvalidDataException("A matriz não identifica esta execução.");
                foreach (var registro in registros)
                    if (registro is not JsonObject g || g["id"] is not JsonValue valor ||
                        !valor.TryGetValue<int>(out var numero) || numero is < 1 or > 15 ||
                        TextoProva(g["id_execucao"]) != execucao || !fichas.TryAdd(numero,g))
                        throw new InvalidDataException("A matriz tem grupo de outra execução ou identificação ambígua.");
            }
            var grupos = new string[16];
            var resultados = new string[16];
            var blocos = new Dictionary<string,string>();
            for (int n = 1; n <= 15; n++)
            {
                var lista = Ler($"itens-grupo-{n:00}.json",n);
                var ficha = Ler($"grupo-{n:00}.json",n);
                var grupo = fichas.GetValueOrDefault(n);
                foreach (var o in new[] { ficha,grupo })
                {
                    if (o is null) continue;
                    foreach (var meta in new[] { "id_execucao","sessao_agente","modelo","esforco","perfil_efetivo",
                        "revisao_registro","gerado_em","atualizado_em","auditoria" }) o.Remove(meta);
                }
                var referencias = new SortedSet<string>(StringComparer.Ordinal);
                foreach (var o in new[] { ficha,grupo })
                    if (o?["evidencias_usadas"] is JsonArray usadas)
                        foreach (var item in usadas) if (TextoProva(item) is string id) referencias.Add(id);
                var fila = new Queue<string>(referencias);
                while (fila.TryDequeue(out var id))
                    if ((provas?[id] as JsonObject)?["depende_de"] is JsonArray dependencias)
                        foreach (var d in dependencias)
                            if (TextoProva(d) is string outro && referencias.Add(outro)) fila.Enqueue(outro);
                var evidencia = Soma(referencias.Select(id=>Soma(id,Resumo(provas?[id]))).ToArray());
                grupos[n] = Soma(Resumo(ficha),Resumo(grupo),evidencia,Resumo(lista?["itens"]),
                    Resumo(lista?["consolidar"]),Resumo(lista?["consolidacao"]));
                if (lista?["itens"] is JsonArray itens)
                {
                    if (porItem)
                        foreach (var i in itens.OfType<JsonObject>())
                            if (TextoProva(i["id"]) is string id && !donos.TryAdd(id,n)) donos[id]=0;
                    resultados[n] = Soma(itens.OfType<JsonObject>()
                        .Select(i=>Soma(Resumo(i["id"]),Resumo(i["situacao"]),Resumo(i["conferir"]))).ToArray());
                }
                if (lista?["blocos"] is JsonObject campos)
                    foreach (var (k,v) in campos)
                        if (diagrama || k != "diagrama") blocos[k] = Resumo(v);
                if (n == 8 && lista?["iluminacao"] is JsonObject luz && !blocos.ContainsKey("iluminacao"))
                    blocos["iluminacao"] = Resumo(luz);
            }
            var local = Soma(grupos[1],grupos[2],consulta,blocos.GetValueOrDefault("localizacao"));
            var historico = Soma(grupos[1],blocos.GetValueOrDefault("historico_reanalise"));
            var indices = Soma(grupos[2],grupos[5],grupos[6],grupos[7],consulta,blocos.GetValueOrDefault("indices"));
            var luzGrupo = Soma(grupos[5],grupos[8],blocos.GetValueOrDefault("iluminacao"));
            var todos = Soma(Soma(grupos),local,historico,indices,luzGrupo);
            var hashes = new Dictionary<string,string>();
            void Incluir(string chave, params string?[] partes) => hashes[chave] = Soma(contexto,chave,Soma(partes));
            Incluir("config");
            var porSecao=JsonNode.DeepEquals(entrada["leitura_por_secao_ia"],JsonValue.Create(true));
            Incluir("capa",data,local,historico,indices,grupos[3],grupos[4],grupos[15],
                porSecao ? Soma(Soma(resultados),luzGrupo) : Soma(resultados));
            Incluir("historico_reanalise",historico);
            Incluir("localizacao",local);
            Incluir("indices",indices);
            if (!porSecao) Incluir("iluminacao",luzGrupo);
            Incluir("fontes",todos,Resumo(Ler("fontes-kit.json")));
            Incluir("conclusao",todos);
            Incluir("assinatura");
            if (diagrama) Incluir("diagrama",indices,blocos.GetValueOrDefault("diagrama"),Resumo(Ler("grafica.json")));
            // Espelha as dependências dos hashes acima. A conclusão, as fontes
            // e os pontos a confirmar da capa podem depender de qualquer item.
            // Sem proprietário inequívoco, a revisão continua abrangente.
            static bool Afeta(int grupo,string campo) => campo switch
            {
                "config" or "assinatura" => false,
                "historico_reanalise" => grupo is 0 or 1,
                "localizacao" => grupo is 0 or 1 or 2,
                "indices" or "diagrama" => grupo is 0 or 2 or 5 or 6 or 7,
                "iluminacao" => grupo is 0 or 5 or 8,
                _ => true
            };
            // montar-dados registra a correspondência até o principal final.
            // Uma ressalva da fusão pode alcançar também os grupos incorporados.
            HashSet<int> GruposDoItem(string? id)
            {
                if (id is null) return [0];
                var principal=TextoProva((incorporados?[id] as JsonObject)?["principal"])??id;
                var inicial=donos.GetValueOrDefault(principal);
                var final=conferidos.GetValueOrDefault(principal,inicial);
                if (inicial!=0 && inicial!=final ||
                    principal!=id && (!conferidos.ContainsKey(principal) || conferidos.ContainsKey(id))) return [0];
                var conjunto=new HashSet<int> { final };
                if (incorporados!=null)
                    foreach (var (outro,ligacao) in incorporados)
                        if (TextoProva((ligacao as JsonObject)?["principal"])==principal)
                            conjunto.Add(donos.GetValueOrDefault(outro));
                return conjunto;
            }
            var pedidos=new HashSet<(string Campo,string Hash)>();
            foreach(var (alvo,id,hash) in ressalvas)
            {
                var relacionados=GruposDoItem(alvo is null ? id : null);
                foreach (var campo in hashes.Keys)
                    if (alvo is not null && hashes.ContainsKey(alvo) ? alvo==campo : relacionados.Any(n=>Afeta(n,campo)))
                        pedidos.Add((campo,Soma(campo,hash)));
            }
            return new(contexto,identificacao,porSecao,hashes,pedidos);
        }
    }
}
