using System.Globalization;
using System.Text.Json;
using Microsoft.VisualBasic.FileIO;
using NetTopologySuite.Geometries;
using NetTopologySuite.Index.Strtree;

namespace Pmvni.Imoveis;

public sealed partial class MobilidadePmu
{
    sealed record Elemento(string Via, Geometry Forma, Registro Dados);
    readonly STRtree<Elemento> espacial = new();
    readonly List<(string Tema,string Via,Geometry Forma,Registro Registro)> feicoes = [];
    readonly Dictionary<int,(double Metros,bool SemPavimento)> largurasDoVisor = [];
    // Códigos de domínio do GeoJSON. A tradução ou ausência do CSV não altera o desenho.
    readonly Dictionary<int,(int Piso,string? Placa,bool Abrigo)> detalhesDoVisor = [];
    internal (int Piso,string? Placa,bool Abrigo) DetalhesDoVisor(int indice) =>
        detalhesDoVisor.GetValueOrDefault(indice);
    internal (double Metros,bool SemPavimento)? LarguraDoVisor(int indice) =>
        largurasDoVisor.TryGetValue(indice,out var largura) ? largura : null;
    internal IEnumerable<(string Tema,string Via,Geometry Forma,int Indice)> FeicoesDoVisor() =>
        feicoes.Select((f,i)=>(f.Tema,f.Via,f.Forma,i));

    public IReadOnlyList<Registro> FeicaoSelecionada(int indice, Point ponto)
    {
        if ((uint)indice >= (uint)feicoes.Count) return [];
        var f = feicoes[indice];
        if (f.Forma is Point) return [f.Registro];
        var selecionado = new Elemento(Chave(f.Via),f.Forma,f.Registro);
        return ConsultarPonto(f.Via,ponto,selecionado);
    }

    const double AlcanceVia = 20;
    internal void CarregarGeometrias(string pasta, List<string> avisos, CancellationToken ct)
    {
        Ler("dpgis_infr_viaria_vni", "Infraestrutura viaria", "Via", "hierarquia dist larg_via tipo_pav cond_pav boca_lobo ilum_publica esg_sanitario agua_pot gas", 2);
        Ler("dpgis_calcadas_vni", "Calcadas", "Calçada", "larg_calca pav_calcad sin_tatil cond_pav rampa servicos", 2);
        Ler("dpgis_placas_vni", "Sinalizacao", "Sinalização viária", "tipo_sinal tipo_placa placa icone", 1);
        Ler("dpgis_pontos_onibus_vni", "Pontos de onibus", "Ponto de ônibus", "sinaliz abrigo condicao linhas", 2);
        Ler("Pesquisa ciclistas", "", "Pesquisa de ciclistas", "", 0);
        Ler("Pesquisa logistica urbana", "", "Pesquisa de logística urbana", "", 0);
        espacial.Build();

        void Ler(string arquivo,string tabela,string tema,string chaves,int inicio)
        {
            var caminho = Path.Combine(pasta,arquivo+".geojson");
            if (!File.Exists(caminho)) return;
            var pesquisa = tabela.Length == 0;
            try
            {
                var campos = chaves.Split(' ',StringSplitOptions.RemoveEmptyEntries);
                // O GeoJSON pode estar disponível sem o CSV de apoio. Evite mostrar as chaves internas na ficha.
                var rotulos = campos.Select(c => c switch
                {
                    "hierarquia" => "Hierarquia", "dist" => "Comprimento", "larg_via" => "Largura da via",
                    "tipo_pav" => "Tipo de pavimentação", "cond_pav" => "Condições da pavimentação",
                    "boca_lobo" => "Existência de boca de lobo", "ilum_publica" => "Existência de iluminação pública",
                    "esg_sanitario" => "Esgotamento sanitário", "agua_pot" => "Água potável", "gas" => "Encanamento de gás",
                    "pav_calcad" => "Pavimentação da calçada", "sin_tatil" => "Sinalização tátil", "rampa" => "Rampa",
                    "servicos" => "Serviços", "tipo_sinal" => "Tipo de Sinalização", "tipo_placa" => "Tipo de Placa",
                    "placa" => "Placa", "sinaliz" => "Sinalização", "abrigo" => "Abrigo", "condicao" => "Condição",
                    "linhas" => "Linhas", _ => c
                }).ToArray();
                var dominios = campos.Select(_=>new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase)).ToArray();
                var csv = Path.Combine(pasta,tabela+".csv");
                // Se o inventário já detectou erro no CSV, mantenha os rótulos padrão do GeoJSON.
                if (!pesquisa && Totais.ContainsKey(tabela) && File.Exists(csv))
                {
                    try
                    {
                        using var leitor = new TextFieldParser(csv, System.Text.Encoding.UTF8);
                        leitor.SetDelimiters(";");
                        var titulos = leitor.ReadFields() ?? [];
                        while (!leitor.EndOfData)
                        {
                            ct.ThrowIfCancellationRequested();
                            string[] linha;
                            try { linha = leitor.ReadFields() ?? []; }
                            catch (MalformedLineException) { avisos.Add($"Linha SQLink inválida: {leitor.ErrorLineNumber}."); continue; }
                            for (int i = 0; i < campos.Length && inicio + i < linha.Length; i++)
                            {
                                var par = linha[inicio + i].Split(':', 2);
                                if (par.Length == 2) dominios[i].TryAdd(par[0].Trim(), par[1].Trim());
                            }
                        }
                        for (int i = 0; i < campos.Length && inicio + i < titulos.Length; i++) rotulos[i] = titulos[inicio + i];
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or MalformedLineException)
                    {
                        foreach (var dominio in dominios) dominio.Clear();
                        avisos.Add($"Leitura incompleta de SQLink PMU/{tabela}.csv.");
                    }
                }
                using var stream=File.OpenRead(caminho);
                using var doc=JsonDocument.Parse(stream);
                if(!pesquisa && !doc.RootElement.GetProperty("crs").ToString().Contains("31984",StringComparison.Ordinal))
                    throw new InvalidDataException("Sistema de coordenadas diferente de EPSG:31984.");
                var pontosPesquisa=new HashSet<Coordinate>();
                // O inventário conta os registros originais, antes de descartar pontos repetidos.
                var itens = doc.RootElement.GetProperty("features");
                if (pesquisa) Totais[arquivo + " (pontos no GeoJSON)"] = itens.GetArrayLength();
                foreach(var f in itens.EnumerateArray())
                {
                    ct.ThrowIfCancellationRequested();
                    try
                    {
                        var g=f.GetProperty("geometry");
                        if(g.ValueKind!=JsonValueKind.Object) continue;
                        var coords=g.GetProperty("coordinates");
                        Coordinate P(JsonElement v)=> pesquisa ? Utm.DeGraus(v[1].GetDouble(),v[0].GetDouble()) : new(v[0].GetDouble(),v[1].GetDouble());
                        Geometry? forma=g.GetProperty("type").GetString() switch
                        {
                            "Point"=>new Point(P(coords)),
                            "LineString"=>new LineString(coords.EnumerateArray().Select(P).ToArray()),
                            _=>null
                        };
                        if(forma is null || forma.IsEmpty || (pesquisa && !pontosPesquisa.Add(forma.Coordinate))) continue;
                        var p=f.GetProperty("properties");
                        string Campo(string k)=>p.TryGetProperty(k,out var v)?v.ToString():"";
                        var valores=new Dictionary<string,string>();
                        for(int i=0;i<campos.Length;i++)
                        {
                            var valor=Campo(campos[i]);
                            if(valor.Length==0) continue;
                            if(campos[i] is "larg_calca" or "larg_via" or "dist" && double.TryParse(valor,NumberStyles.Float,CultureInfo.InvariantCulture,out var n))
                                valor=n.ToString("N2",CultureInfo.GetCultureInfo("pt-BR"))+" m";
                            else valor=dominios[i].GetValueOrDefault(valor,valor);
                            var rotulo = campos[i] == "larg_calca" ? "Largura levantada no trecho" : rotulos[i];
                            if(tema=="Sinalização viária" && campos[i]=="placa")
                                valor=Campo("icone")!=Campo("placa") && Campo("icone").Length>0 ? Campo("icone") : valor;
                            if(tema=="Sinalização viária" && campos[i]=="icone")
                            {
                                rotulo="Código cadastrado";
                                valor=Campo("placa");
                            }
                            valores[rotulo]=valor;
                        }
                        if(tema=="Sinalização viária" && Campo("placa")=="R-34") valores["Sinalização cicloviária"]="R-34 · Circulação exclusiva de bicicletas";
                        if(pesquisa) valores["Local da pesquisa"]="Ponto de coleta";
                        var via=Campo("nm_via");
                        if(via.Length==0) via=Campo("local");
                        var id=Campo("id2");
                        if(pesquisa) { via = ""; id = ""; }
                        var registro = new Registro(tema,id,valores);
                        if (tema is "Via" or "Calçada")
                        {
                            if (int.TryParse(Campo(tema == "Via" ? "tipo_pav" : "pav_calcad"), out var piso) && piso is >= 1 and <= 5)
                                detalhesDoVisor[feicoes.Count] = (piso, null, false);
                        }
                        else if (tema == "Sinalização viária" && Campo("tipo_sinal") == "2")
                            detalhesDoVisor[feicoes.Count] = (0, Campo("placa"), false);
                        else if (tema == "Ponto de ônibus")
                            detalhesDoVisor[feicoes.Count] = (0, null, Campo("abrigo").Equals("Sim", StringComparison.OrdinalIgnoreCase));
                        if (tema is "Via" or "Calçada" &&
                            double.TryParse(Campo(tema == "Via" ? "larg_via" : "larg_calca"), NumberStyles.Float,
                                CultureInfo.InvariantCulture, out var largura) && double.IsFinite(largura) && largura > 0)
                            largurasDoVisor[feicoes.Count] = (largura, tema == "Calçada" && Campo("pav_calcad") == "5");
                        feicoes.Add((tema,via,forma,registro));
                        espacial.Insert(forma.EnvelopeInternal,new(Chave(via),forma,registro));
                    }
                    catch (Exception ex) when (ex is KeyNotFoundException or InvalidOperationException or IndexOutOfRangeException or FormatException or ArgumentException)
                    { avisos.Add($"Feição inválida na camada SQLink {arquivo}."); }
                }
            }
            catch(Exception e) when(e is IOException or JsonException or InvalidDataException or KeyNotFoundException or UnauthorizedAccessException or InvalidOperationException)
            {
                if (pesquisa) avisos.Add($"Inventário indisponível para {arquivo}.geojson.");
                avisos.Add($"Falha na camada SQLink {arquivo}: {e.Message}");
            }
        }
    }

    public IReadOnlyList<Registro> NoPonto(string via,Point ponto) => ConsultarPonto(via,ponto,null);

    IReadOnlyList<Registro> ConsultarPonto(string via,Point ponto,Elemento? selecionado)
    {
        var env=ponto.EnvelopeInternal.Copy();
        env.ExpandBy(AlcanceVia);
        var candidatos=espacial.Query(env);
        var chave=Chave(via);
        var linhas=new List<Elemento>();
        foreach(var grupo in candidatos.Where(e=>e.Forma is LineString).GroupBy(e=>e.Dados.Tabela))
        {
            var perto=grupo.Select(e=>(Elemento:e,Dist:e.Forma.Distance(ponto))).Where(x=>x.Dist<=6)
                .OrderBy(x=>x.Dist).ToList();
            if(perto.Count==0) continue;
            var equivalentes=perto.TakeWhile(x=>x.Dist-perto[0].Dist<1).ToList();
            var nome=ResolverNome(chave,equivalentes.Select(x=>x.Elemento.Via));
            var nomes=equivalentes.Where(x=>x.Elemento.Via==nome).ToList();
            if(equivalentes.Count==1) linhas.Add(perto[0].Elemento);
            else if(nomes.Count==1) linhas.Add(nomes[0].Elemento);
        }
        if(selecionado!=null)
        {
            linhas.RemoveAll(e=>e.Dados.Tabela==selecionado.Dados.Tabela);
            linhas.Insert(0,selecionado);
        }
        var eixo=linhas.FirstOrDefault(e=>e.Dados.Tabela=="Via");
        if(eixo!=null) linhas.AddRange(PontosDoTrecho(eixo));
        return linhas.Select(e=>e.Dados).ToArray();
    }

    IEnumerable<Elemento> PontosDoTrecho(Elemento eixo)
    {
        var entorno=eixo.Forma.EnvelopeInternal.Copy();
        entorno.ExpandBy(12);
        foreach(var p in espacial.Query(entorno).Where(e=>e.Forma is Point && e.Forma.IsWithinDistance(eixo.Forma,12)))
        {
            var busca=p.Forma.EnvelopeInternal.Copy();
            busca.ExpandBy(12);
            var eixos=espacial.Query(busca).Where(e=>e.Dados.Tabela=="Via")
                .Select(e=>(Elemento:e, Dist:e.Forma.Distance(p.Forma))).OrderBy(x=>x.Dist).Take(2).ToArray();
            if(eixos.Length>0 && eixos[0].Elemento.Dados==eixo.Dados &&
                (eixos.Length==1 || eixos[1].Dist-eixos[0].Dist>0.5)) yield return p;
        }
    }

    // Projeção ortogonal no interior do segmento, com diferença angular de até 30°.
    // Uma rua transversal ou o prolongamento imaginário de uma rua não caracteriza uma frente.
    static (Coordinate Ponto,double Distancia)? Projetar(Geometry linha,Coordinate origem,LineSegment frente,double limite)
    {
        Coordinate? melhor=null;
        var distancia=limite;
        for(int j=0;j<linha.NumGeometries;j++)
        {
            var c=linha.GetGeometryN(j).Coordinates;
            for(int i=1;i<c.Length;i++)
            {
                var s=new LineSegment(c[i-1],c[i]);
                var produto=(s.P1.X-s.P0.X)*(frente.P1.X-frente.P0.X)+(s.P1.Y-s.P0.Y)*(frente.P1.Y-frente.P0.Y);
                if(s.Length<0.01 || Math.Abs(produto)<0.8660254*s.Length*frente.Length) continue;
                var t=s.ProjectionFactor(origem);
                if(t<0 || t>1) continue;
                var proj=s.PointAlong(t);
                var d=proj.Distance(origem);
                if(d<distancia) { distancia=d; melhor=proj; }
            }
        }
        return melhor is null ? null : (melhor,distancia);
    }

    // Geometria inválida na base: sem o corte, a travessia conta como bloqueada (nenhuma frente atribuída por engano).
    internal static bool Atravessa(Geometry vizinho,Geometry travessia)
    {
        if(!vizinho.Intersects(travessia)) return false;
        try { return vizinho.Intersection(travessia).Length>0.5; }
        catch(TopologyException) { return true; }
    }

    /// <summary>Registros do SQLink ligados ao lote só pelo nome da via: o trecho de via e a calçada
    /// mais próximos do lote (até 40 m) ganham quadro; os demais IDs da rua ficam só listados.</summary>
    public sealed record ReferenciaLogradouro(IReadOnlyList<Registro> Proximos, IReadOnlyList<Registro> Outros, double? Distancia)
    {
        public bool Vazia => Proximos.Count == 0 && Outros.Count == 0;
    }

    const double AlcanceReferencia = 40;

    public ReferenciaLogradouro ReferenciaDoLogradouro(Geometry? lote, string nome)
    {
        var chave = ResolverChave(Chave(nome), chavesDasVias);
        if (chave is null) return new([], [], null);
        var todos = RegistrosDaChave(chave);
        var proximos = new List<Registro>();
        double? distancia = null;
        if (lote is { IsEmpty: false })
        {
            var area = lote.EnvelopeInternal.Copy();
            area.ExpandBy(AlcanceReferencia);
            var perto = espacial.Query(area).Where(e => e.Via == chave && e.Forma is LineString)
                .Select(e => (Elemento: e, Dist: e.Forma.Distance(lote))).Where(x => x.Dist <= AlcanceReferencia);
            foreach (var grupo in perto.GroupBy(x => x.Elemento.Dados.Tabela).OrderBy(g => g.Key == "Via" ? 0 : 1))
            {
                var (maisPerto, dist) = grupo.MinBy(x => x.Dist);
                proximos.Add(maisPerto.Dados);
                if (grupo.Key == "Via")
                {
                    distancia = dist;
                    proximos.AddRange(PontosDoTrecho(maisPerto).Select(p => p.Dados));
                }
            }
        }
        // Rua com um único ID no tema e SEM geometria (ex.: calçada só na tabela): não há o que escolher. 2026-12-07 (usuário): com
        // geometria, o trecho único só entra se estiver a até 40 m do lote (já veio em "proximos"); longe, fica em "outros".
        // Algumas calçadas do mapa não têm ID. O ID da tabela não prova que seja
        // a mesma calçada e não pode acrescentar outra medida nem contornar os 40 m.
        var geometrias = geometriasPorVia[chave];
        foreach (var grupo in todos.Where(r => r.Tabela is "Via" or "Calçada" && r.Id.Length > 0).GroupBy(r => r.Tabela))
            if (grupo.DistinctBy(r => r.Id).Take(2).Count() == 1 && !proximos.Any(p => p.Tabela == grupo.Key)
                && (lote is not { IsEmpty: false } || !geometrias.Any(r => r.Tabela == grupo.Key)))
                proximos.Add(grupo.First());
        proximos = proximos.DistinctBy(r => r.Id.Length > 0 ? (r.Tabela, r.Id) : (r.Tabela, r.GetHashCode().ToString())).ToList();
        var outros = todos.Where(r => r.Tabela is "Via" or "Calçada" && r.Id.Length > 0 && !proximos.Any(p => p.Tabela == r.Tabela && p.Id == r.Id))
            .DistinctBy(r => (r.Tabela, r.Id)).OrderBy(r => r.Tabela).ThenBy(r => r.Id, StringComparer.Ordinal).ToList();
        return new(proximos, outros, distancia);
    }

    /// <summary>2026-12-07 (usuário): o resultado do caminho pela testada — os registros do trecho da frente (uma via, uma calçada e os
    /// pontos do trecho) e os demais trechos da mesma via achados ao longo da testada, só para listar os IDs.</summary>
    public sealed record TrechoDaTestada(IReadOnlyList<Registro> Registros, IReadOnlyList<Registro> OutrosTrechos)
    {
        public IReadOnlyList<string> Conflitos { get; init; } = [];
    }

    // Os vértices internos de um mesmo alinhamento não alteram o espaçamento das amostras.
    static IEnumerable<LineSegment> Alinhamentos(Coordinate[] anel)
    {
        var v = new List<Coordinate>();
        foreach (var p in anel)
            if (v.Count == 0 || !v[^1].Equals2D(p)) v.Add(p);
        if (v.Count > 1 && v[0].Equals2D(v[^1])) v.RemoveAt(v.Count - 1);
        if (v.Count < 3) yield break;
        var cantos = new List<Coordinate>();
        for (int i = 0; i < v.Count; i++)
        {
            var vizinhos = new LineSegment(v[(i + v.Count - 1) % v.Count], v[(i + 1) % v.Count]);
            if (vizinhos.Distance(v[i]) > 1e-7) cantos.Add(v[i]);
        }
        for (int i = 0; i < cantos.Count; i++)
            yield return new LineSegment(cantos[i], cantos[(i + 1) % cantos.Count]);
    }

    // Sem id2 não há evidência de que duas feições representem a mesma via ou calçada.
    static (string Id, Elemento? SemId) Identidade(Elemento e) => (e.Dados.Id, e.Dados.Id.Length == 0 ? e : null);
    static bool MesmosDados(Elemento a, Elemento b) => a.Via == b.Via &&
        a.Dados.Atributos.Count == b.Dados.Atributos.Count &&
        a.Dados.Atributos.All(p => b.Dados.Atributos.TryGetValue(p.Key, out var valor) && valor == p.Value);

    public IReadOnlyList<Registro> NaTestada(BaseQgis b,AnaliseImovel a,string via, bool aceitarInscricaoAnterior = false) =>
        FrenteNaTestada(b,a,via,aceitarInscricaoAnterior).Registros;

    /// <summary>O trecho do SQLink em que o imóvel faz frente: a via e a calçada com a MAIOR extensão de testada projetada (um lote longo ou
    /// uma esquina com a mesma via dava 2+ IDs, todos com quadro); os demais IDs da mesma via ficam em <see cref="TrechoDaTestada.OutrosTrechos"/>.
    /// Feições com o mesmo id2 contam como um trecho só.</summary>
    public TrechoDaTestada FrenteNaTestada(BaseQgis b,AnaliseImovel a,string via, bool aceitarInscricaoAnterior = false)
    {
        var referenciaAnterior = aceitarInscricaoAnterior && a.Vinculo == VinculoMapa.InscricaoAnterior;
        if((!a.Conclusivo && !referenciaAnterior) || a.Lote is not {} lote || b[Camada.Logradouros] is not {} ruas) return new([],[]);
        var area=lote.EnvelopeInternal.Copy();
        area.ExpandBy(AlcanceVia);
        var candidatos=ruas.Perto(area).Where(f=>f.Geometria!.IsWithinDistance(lote,AlcanceVia)).ToList();
        var chave=Chave(via);

        var frentesPossiveis=new HashSet<Feicao>();
        var encontrados=new List<(string Rua,Dictionary<Elemento,double> Linhas)>();
        var conflitos = new HashSet<(string Tabela,string Id)>();
        var vizinhos=b[Camada.Lotes]?.Perto(area).Where(f=>!a.Lotes.Contains(f)).ToArray() ?? [];
        foreach(var f in candidatos)
        {
            var eixo=f.Geometria!;
            var linhas=new Dictionary<Elemento,double>();
            var limite=Math.Min(AlcanceVia,eixo.Distance(lote)+3);
            var borda=lote.Boundary;
            for(int j=0;j<borda.NumGeometries;j++)
            {
                foreach (var lado in Alinhamentos(borda.GetGeometryN(j).Coordinates))
                {
                    if(lado.Length<=0) continue;
                    var partes=(int)Math.Ceiling(lado.Length/2);
                    for(int n=0;n<partes;n++)
                    {
                        var meio=lado.PointAlong((n+0.5)/partes);
                        var proj=Projetar(eixo,meio,lado,limite);
                        if(proj is null) continue;
                        var (pe,dist)=proj.Value;
                        if(dist>0.5)
                        {
                            var travessia=new LineString([meio,pe]);
                            if(lote.Contains(travessia.InteriorPoint) ||
                                vizinhos.Any(v=>Atravessa(v.Geometria!,travessia))) continue;
                        }
                        frentesPossiveis.Add(f);
                        var busca=new Envelope(pe);
                        const double toleranciaEntreBases=6;
                        busca.ExpandBy(toleranciaEntreBases);
                        foreach(var grupo in espacial.Query(busca).Where(e=>e.Forma is LineString).GroupBy(e=>e.Dados.Tabela))
                        {
                            var correspondencias=grupo.Select(e=>(Elemento:e,Projecao:Projetar(e.Forma,pe,lado,toleranciaEntreBases)))
                                .Where(x=>x.Projecao.HasValue).OrderBy(x=>x.Projecao!.Value.Distancia)
                                .GroupBy(x=>Identidade(x.Elemento)).Take(2).ToArray();
                            if(correspondencias.Length==0 || (correspondencias.Length==2 &&
                                correspondencias[1].First().Projecao!.Value.Distancia-correspondencias[0].First().Projecao!.Value.Distancia<1)) continue;
                            var achado=correspondencias[0].First().Elemento;
                            if (correspondencias[0].Any(x => !MesmosDados(x.Elemento, achado)))
                                conflitos.Add((achado.Dados.Tabela,achado.Dados.Id));
                            linhas[achado]=linhas.GetValueOrDefault(achado)+lado.Length/partes;
                        }
                    }
                }
            }
            if(linhas.Count>0) encontrados.Add((Chave(f.Atributo("NomeLogra")??""),linhas));
        }
        // Na esquina, a geometria pode confirmar duas frentes. O endereço escolhe entre elas.
        // Se os nomes divergem em ambas as bases, só há vínculo com uma única frente possível.
        var cadastro=ResolverNome(chave,candidatos.Select(f=>f.Atributo("NomeLogra")??""));
        if(cadastro!=null) encontrados.RemoveAll(g=>g.Rua!=cadastro);
        else if(ResolverNome(chave,encontrados.SelectMany(g=>g.Linhas.Keys).Select(e=>e.Via)) is {} nomePmu)
            encontrados.RemoveAll(g=>!g.Linhas.Keys.Any(e=>e.Via==nomePmu));
        else if(referenciaAnterior || frentesPossiveis.Count!=1) return new([],[]);
        if(encontrados.Select(g=>g.Rua).Distinct().Count()!=1) return new([],[]);
        // Cada amostra pesa pelo comprimento que representa, em metros. No empate, prefira o trecho mais próximo do lote.
        var metros=new Dictionary<Elemento,double>();
        foreach(var (elemento,n) in encontrados.SelectMany(g=>g.Linhas)) metros[elemento]=metros.GetValueOrDefault(elemento)+n;
        var escolhidos=new List<Elemento>();
        var outros=new List<Registro>();
        var avisos = new List<string>();
        foreach(var tabela in metros.Keys.GroupBy(e=>e.Dados.Tabela))
        {
            var trechos=tabela.GroupBy(Identidade)
                .Select(g=>(Elemento:g.MinBy(e=>e.Forma.Distance(lote))!,Metros:g.Sum(e=>metros[e]),Dist:g.Min(e=>e.Forma.Distance(lote)),
                    Conflito:conflitos.Contains((tabela.Key,g.Key.Id)) || g.Any(e=>!MesmosDados(e,g.First()))))
                .OrderByDescending(t=>t.Metros).ThenBy(t=>t.Dist).ToList();
            foreach (var trecho in trechos.Where(t=>t.Conflito)) avisos.Add($"{tabela.Key} · ID {trecho.Elemento.Dados.Id}");
            if (!trechos[0].Conflito) escolhidos.Add(trechos[0].Elemento);
            outros.AddRange(trechos.Skip(1).Where(t=>!t.Conflito).Select(t=>t.Elemento.Dados));
        }
        var resultado=escolhidos.ToList();
        foreach(var v in escolhidos.Where(e=>e.Dados.Tabela=="Via")) resultado.AddRange(PontosDoTrecho(v));
        return new(resultado.Select(e=>e.Dados).DistinctBy(r=>r.Id.Length>0 ? (r.Tabela,r.Id) : (r.Tabela,r.GetHashCode().ToString())).ToArray(),
            outros.OrderBy(r=>r.Tabela).ThenBy(r=>r.Id,StringComparer.Ordinal).ToArray()) { Conflitos = avisos };
    }
}
