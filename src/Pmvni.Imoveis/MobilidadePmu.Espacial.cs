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
    internal IEnumerable<(string Tema,string Via,Geometry Forma,int Indice)> FeicoesDoVisor() =>
        feicoes.Select((f,i)=>(f.Tema,f.Via,f.Forma,i));

    public IReadOnlyList<Registro> FeicaoSelecionada(int indice, Point ponto)
    {
        if ((uint)indice >= (uint)feicoes.Count) return [];
        var f = feicoes[indice];
        if (f.Forma is Point || Chave(f.Via).Length == 0) return [f.Registro];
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
            try
            {
                var pesquisa = tabela.Length == 0;
                var campos = chaves.Split(' ',StringSplitOptions.RemoveEmptyEntries);
                var rotulos = campos.ToArray();
                var dominios = campos.Select(_=>new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase)).ToArray();
                var csv = Path.Combine(pasta,tabela+".csv");
                if (!pesquisa && File.Exists(csv))
                {
                    using var leitor = new TextFieldParser(csv, System.Text.Encoding.UTF8);
                    leitor.SetDelimiters(";");
                    var titulos = leitor.ReadFields() ?? [];
                    for(int i=0;i<campos.Length && inicio+i<titulos.Length;i++) rotulos[i]=titulos[inicio+i];
                    while(!leitor.EndOfData)
                    {
                        var linha=leitor.ReadFields() ?? [];
                        for(int i=0;i<campos.Length && inicio+i<linha.Length;i++)
                        {
                            var par=linha[inicio+i].Split(':',2);
                            if(par.Length==2) dominios[i].TryAdd(par[0].Trim(),par[1].Trim());
                        }
                    }
                }
                using var stream=File.OpenRead(caminho);
                using var doc=JsonDocument.Parse(stream);
                if(!pesquisa && !doc.RootElement.GetProperty("crs").ToString().Contains("31984",StringComparison.Ordinal))
                    throw new InvalidDataException("Sistema de coordenadas diferente de EPSG:31984.");
                var pontosPesquisa=new HashSet<Coordinate>();
                foreach(var f in doc.RootElement.GetProperty("features").EnumerateArray())
                {
                    ct.ThrowIfCancellationRequested();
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
                    feicoes.Add((tema,via,forma,registro));
                    espacial.Insert(forma.EnvelopeInternal,new(Chave(via),forma,registro));
                }
            }
            catch(Exception e) when(e is IOException or JsonException or InvalidDataException or KeyNotFoundException)
            { avisos.Add($"Falha na camada SQLink {arquivo}: {e.Message}"); }
        }
    }

    public IReadOnlyList<Registro> NoPonto(string via,Point ponto) => ConsultarPonto(via,ponto,null);

    IReadOnlyList<Registro> ConsultarPonto(string via,Point ponto,Elemento? selecionado)
    {
        var env=ponto.EnvelopeInternal.Copy();
        env.ExpandBy(AlcanceVia);
        var candidatos=espacial.Query(env);
        var linhas=candidatos.Where(e=>e.Forma is LineString && e.Via==Chave(via) && e.Forma.IsWithinDistance(ponto,AlcanceVia))
            .GroupBy(e=>e.Dados.Tabela).Select(g=>g.MinBy(e=>e.Forma.Distance(ponto))!).ToList();
        if(selecionado!=null)
        {
            linhas.RemoveAll(e=>e.Dados.Tabela==selecionado.Dados.Tabela);
            linhas.Insert(0,selecionado);
        }
        var eixo=linhas.FirstOrDefault(e=>e.Dados.Tabela=="Via");
        if(eixo!=null)
        {
            var entorno=eixo.Forma.EnvelopeInternal.Copy();
            entorno.ExpandBy(12);
            var proximos=espacial.Query(entorno);
            foreach(var p in proximos.Where(e=>e.Forma is Point && (e.Via.Length==0 || e.Via==eixo.Via) && e.Forma.IsWithinDistance(eixo.Forma,12)))
            {
                var maisPerto=proximos.Where(e=>e.Dados.Tabela=="Via").Min(e=>e.Forma.Distance(p.Forma));
                if(eixo.Forma.Distance(p.Forma)<=maisPerto+0.05) linhas.Add(p);
            }
        }
        return linhas.Select(e=>e.Dados).ToArray();
    }

    public IReadOnlyList<Registro> NaTestada(BaseQgis b,AnaliseImovel a,string via)
    {
        if(!a.Conclusivo || a.Lote is not {} lote || b[Camada.Logradouros] is not {} ruas) return [];
        var area=lote.EnvelopeInternal.Copy();
        area.ExpandBy(AlcanceVia);
        var eixo=ruas.Perto(area).Where(f=>Chave(f.Atributo("NomeLogra")??"")==Chave(via)).Select(f=>f.Geometria!)
            .OrderBy(g=>g.Distance(lote)).FirstOrDefault();
        if(eixo==null || eixo.Distance(lote)>AlcanceVia) return [];
        var resultado=new HashSet<Registro>();
        var limite=eixo.Distance(lote)+3;
        for(int j=0;j<lote.Boundary.NumGeometries;j++)
        {
            var c=lote.Boundary.GetGeometryN(j).Coordinates;
            for(int i=1;i<c.Length;i++)
            {
                if(c[i].Distance(c[i-1])<1 || eixo.Distance(new Point(c[i]))>limite || eixo.Distance(new Point(c[i-1]))>limite) continue;
                var lado=new LineSegment(c[i-1],c[i]);
                var partes=(int)Math.Ceiling(lado.Length/2);
                for(int n=0;n<partes;n++)
                    foreach(var reg in NoPonto(via,new Point(lado.PointAlong((n+0.5)/partes)))) resultado.Add(reg);
            }
        }
        return resultado.ToList();
    }
}
