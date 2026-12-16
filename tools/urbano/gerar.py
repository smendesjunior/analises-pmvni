"""Gera o inventário offline a partir de dados públicos e da cena do próprio Editor."""
import argparse
import collections
import json
import subprocess
import re
import unicodedata
from pathlib import Path

import shapefile
from pisos import organizar
from pyproj import Transformer
from shapely.geometry import Point, Polygon, LineString, shape


BASE = Path(__file__).resolve().parent
VISOR = BASE.parents[1] / "src/Pmvni.Imoveis/Visor"
DATA = "2026-12-12"
ler = lambda f: json.loads(f.read_bytes())
d = ler(VISOR / "municipio3d.json")
ox, oy = d["ox"], d["oy"]
utm = Transformer.from_crs(4326, 31984, always_xy=True).transform
graus = Transformer.from_crs(31984, 4326, always_xy=True).transform
def chave(s):
    return re.sub(r"[^a-z0-9]+", " ", unicodedata.normalize("NFD",s.lower()).encode("ascii","ignore").decode()).strip()

def salvar(arq, obj):
    arq.write_text(json.dumps(obj, ensure_ascii=False, allow_nan=False, separators=(",",":")).replace('},{"id":','},\n{"id":') + "\n", encoding="utf8")

def xy(p):
    return [round(v,2) for v in p]

def pontos(geom):
    return [xy(p) for p in geom]

def local(x,z):
    return xy((ox+x, oy-z))

def recortar_osm(arquivo, limite):
    bruto=ler(arquivo)
    recorte=[]
    for e in bruto["elements"]:
        t=e["tags"]
        if e["type"]=="relation" or t.get("access")=="private":
            continue
        if "highway" in t and "bridge" not in t and t["highway"] not in ("cycleway","crossing","traffic_signals","steps"):
            continue
        if t.get("name","").lower() in ["mato","gramado","gramado com arbusto"]:
            continue
        if t.get("place")=="farm":
            continue
        g=[utm(v["lon"],v["lat"]) for v in e.get("geometry",[e])]
        if len(g)==1:
            centro=Point(g[0])
        elif len(g)>3 and g[0]==g[-1]:
            centro=Polygon(g).buffer(0).representative_point()
        else:
            centro=LineString(g).interpolate(.5,normalized=True)
        if centro.is_empty or not limite.covers(centro):
            continue
        campos="name alt_name old_name addr:street addr:housenumber addr:suburb amenity tourism shop leisure office place man_made natural highway bridge surface width building sport".split()
        recorte.append(dict(id=e["id"],tipo=e["type"],atributos={k:t[k] for k in campos if k in t},
                          utm=xy(centro.coords[0]),g=pontos(g) if len(g)>1 else []))
    return {"credito":"© OpenStreetMap contributors · ODbL 1.0 · https://www.openstreetmap.org/copyright",
            "data":bruto["osm3s"]["timestamp_osm_base"],"crs":31984,"feicoes":recorte}

def categoria(t):
    a=t.get("amenity","")
    if "bridge" in t:return "acesso"
    if "place" in t:return "territorio"
    if "highway" in t:return "via"
    if a in ("school","university","college"):return "educacao"
    if a in ("clinic","hospital","pharmacy"):return "saude"
    if a in ("place_of_worship",):return "religiao"
    if a in ("post_office","courthouse","police","townhall","fire_station","social_facility"):return "administracao"
    if a in ("bank","atm"):return "servicos"
    if a in ("parking","bicycle_parking","bus_station"):return "transporte"
    if a=="fuel":return "combustivel"
    if a in ("restaurant","pub","ice_cream","fast_food","cafe","bar") or t.get("tourism") in ("hotel","guest_house","chalet"):return "hospedagem"
    if t.get("leisure") in ("park","garden"):return "praca"
    if "leisure" in t or "sport" in t:return "esporte"
    if "shop" in t:return "comercio"
    if "man_made" in t:return "infraestrutura"
    if "natural" in t:return "natureza"
    return "turismo"

# Estes vínculos são individuais. Uma proximidade espacial nunca cria um modelo.
vinculos={
"evandi-361":[3121,3122],"lateral-sl":[3719],
"cnefe-39932586":[2236],"cnefe-39932787":[2226],"cnefe-39932786":[2228],
"osm-6782790070":[206],"cnefe-39931904":[3097],"cnefe-39931655":[1911],
"cnefe-39931646":[1823,1812,1810,1809],"cnefe-39932075":[2886],
"cnefe-220007377":[2820],"cnefe-94369988":[2412,2413],
"forum":[2883], "sede-municipal":[3295], "cnefe-109275554":[2883], "cnefe-39933264":[2043],
"cnefe-39933304":[5886,5887,5888,5889,5890,5891,7618,7619],
"cnefe-39934560":[1003572,1003578], "cnefe-39931936":list(range(3331,3339)),
"inep-32115032":list(range(7627,7634)), "inep-32030177":[3408,3403,3404,3406,3407],
"cnefe-99324822":[3809,3810],"anp-162034":[1190],"anp-1018822":[6809],
"anp-1018160":[2116],"anp-1010175":[7515],"anp-1261946":[7621],"anp-1269467":[4346],"anp-1271691":[5441],
"cnefe-39934570":[1003574],"cnefe-39933430":[5564,5562,5563],"osm-3919305334":[3356,3355],
"cnefe-39933154":[4455],"ginasio-ifes":[7632],"ginasio-fioravante":[3407],
"osm-1015889664":[7627],"osm-1015889666":[7628],"osm-232913821":list(range(3331,3339)),
"comercial-esmig":[2207,2208,2209,2210,2211,2212,2213,2214,7872,7873],"sl-diesel":[3705,3706,3707]
}
notas={
5564:"Hotel Esmig · apenas a ala cadastrada. Torre e extensão da fachada sem correspondência segura. Vãos estimados.",
3408:"Entrada e ala Salesianos conforme referências fornecidas. Proporções e gradil estimados.",
2116:"Cobertura do posto, sinalização e bombas com detalhes estimados. Pátio confrontado com a ortofoto.",
5886:"Conjunto histórico anterior à reconstrução de 2026. Conferir a nova cobertura e os acessos.",
3295:"Alturas divergentes na base. A sede e seus ocupantes compartilham a mesma malha.",
3331:"Implantação pelo nº 441 e pelo Edifício Perim Center. Marcador externo divergente descartado.",
6809:"Deslocamento sistemático na ortofoto de São João. Prevalece a projeção cadastral.",
7621:"Modelo provisório. A ortofoto anterior mostra gramado. Conferir a numeração e a situação em campo.",
2883:"Base cadastral preservada. A cobertura na ortofoto parece maior.",
4455:"A prefeitura denomina o estádio Olímpio Perim. A variante Pereira fica apenas como termo de busca."}
prioritarios={3295,2883,5886,2043,3809,7627,1003572,4455,4346,5441,7515,6809,1190,7621,2116}
por_fid=collections.defaultdict(list)
ativos=set()
plantas=[]

def vincular(qgis):
    blocos=[]
    for n,r in enumerate(shapefile.Reader(str(qgis/"shapes/edificacao.shp")).iterShapes()):
        if not r.shapeType:continue
        g=shape(r.__geo_interface__)
        for pol in getattr(g,"geoms",[g]):
            aneis=[[[round(x-ox,2),round(oy-y,2)] for x,y in a.coords] for a in [pol.exterior,*pol.interiors]]
            blocos.append(dict(indice=n,aneis=aneis))
            plantas.append(Polygon(aneis[0],aneis[1:]).buffer(0))
    dados=subprocess.run(["node",str(BASE/"vincular.cjs")],input=json.dumps(blocos).encode(),capture_output=True)
    if dados.returncode:raise ValueError(dados.stderr.decode())
    saida=json.loads(dados.stdout)
    ativos.update(saida["ativos"])
    for fid,partes in saida["plantas"].items():
        for aneis in partes:
            por_fid[int(fid)].append(Polygon([local(*p) for p in aneis[0]],[[local(*p) for p in a] for a in aneis[1:]]).buffer(0))
    print("Plantas avaliadas",len(por_fid),"modelos em exibição",len(ativos))

def gerar(qgis,arquivo):
    limite=shape(shapefile.Reader(str(qgis/"shapes/Limite_VNI.shp")).shape(0).__geo_interface__).buffer(0)
    bairros=[(r.record["BAIRRO"],shape(r.shape.__geo_interface__).buffer(0)) for r in shapefile.Reader(str(qgis/"shapes/Bairros.shp")).iterShapeRecords() if r.shape.shapeType]
    osm_arq=BASE/"osm-vni.json"
    if arquivo:salvar(osm_arq,recortar_osm(arquivo,limite))
    osm=ler(osm_arq)
    vincular(qgis)
    oficiais=ler(BASE/"fontes-oficiais.json")
    registros={r["id"]:r.copy() for r in oficiais}
    for r in registros.values():
        if r.get("longitude") is not None:
            r["utm"]=xy(utm(r["longitude"],r["latitude"]))
    def novo(id,nome,cat,pos=None,**extra):
        registros[id]=dict(id=id,nome=nome,categoria=cat,utm=pos,**extra)
        return registros[id]
    novo("ginasio-ifes","Ginásio do IFES","esporte")
    novo("ginasio-fioravante","Ginásio do Fioravante Caliman","esporte")
    novo("sl-diesel","SL Diesel • Texaco","comercio",verificacao="Referência histórica da cena municipal. Operação atual não confirmada.")
    novo("comercial-esmig","Edifício comercial Esmig","comercio",endereco="Avenida Ângelo Altoé, 886")
    novo("evandi-361","Edifício da Evandi, 361","comercio",endereco="Avenida Evandi Américo Comarela, 361")
    novo("lateral-sl","Edifício contíguo à SL Diesel","comercio",verificacao="Identificação relativa na fotografia do conjunto. Ocupação comercial atual a confirmar.")
    for fid,n in [(2132,"128"),(2166,"162"),(2167,"174"),(2168,"200 · ala sul"),(2169,"200 · ala norte"),
                  (2220,"151"),(2221,"161 e 165"),(2223,"175")]:
        id=f"lorenzo-{fid}"
        vinculos[id]=[fid]
        novo(id,f"Edifício da Lorenzo Zandonadi, {n}","comercio",endereco=f"Rua Lorenzo Zandonadi, {n}",
             verificacao="Identificação pelo número predial do QGIS. Uso comercial e composição de fachada estimados.")
    for n,t in enumerate(ler(VISOR/"trevos.json")):
        linha=LineString(t["vias"][0])
        novo("trevo-"+str(n+1),t["nome"],"acesso",local(*linha.interpolate(.5,normalized=True).coords[0]),
             linhas=[[local(*p) for p in via] for via in t["vias"]],prioridade=1,fonte="Trevos • restituição visual da cena municipal",situacao="alças estimadas")
    # A geometria viária se mantém no visor. Os acessos correspondem aos extremos do eixo fornecido.
    for _,nome,g,*_ in d["roads"]:
        if nome=="BR 262":
            rodovia=LineString([local(*p) for p in g]).intersection(limite.buffer(-.5))
            trecho=max(getattr(rodovia,"geoms",[rodovia]),key=lambda x:x.length)
            for k,p in zip(["Vitória","Belo Horizonte"],sorted([trecho.coords[0],trecho.coords[-1]],reverse=True)):
                novo("br-"+chave(k).replace(" ","-"),"BR-262 sentido "+k,"acesso",xy(p),prioridade=1,
                     verificacao="Extremo do eixo municipal. Não identifica portal ou monumento.")
    for n,c in enumerate(json.loads((qgis/"SQLink PMU/dpgis_pontos_onibus_vni.geojson").read_bytes())["features"]):
        props=c["properties"]
        p=xy(c["geometry"]["coordinates"])
        abrigo=props["abrigo"]=="Sim"
        novo("pmu-onibus-"+str(n+1),("Abrigo de ônibus" if abrigo else "Ponto de ônibus")+" • "+props["local"],
             "transporte",p,fonte="SQLink PMU • pontos de ônibus",endereco=props["local"],prioridade=4,
             verificacao="Abrigo identificado no cadastro." if abrigo else "Sem abrigo indicado.",subcategoria="abrigo" if abrigo else "embarque")
    depara={int(i):nome for i,nome in ler(BASE/"equivalencias.json").items()}
    # Não reativar sedes escolares antigas, nem transferir uma instituição pelo nome do edifício.
    descartar={9530546138,361771354,4024905929,3662168832,628816233,3662121855}
    for f in osm["feicoes"]:
        t,i=f["atributos"],f["id"]
        if i in descartar:continue
        url=f"https://www.openstreetmap.org/{f['tipo']}/{i}"
        if i in depara and depara[i] in registros:
            r=registros[depara[i]]
            r.setdefault("referencias",[]).append(url)
            if not r.get("utm"):r["utm"]=f["utm"]
            if i==232908464:
                r["aliases"].append(r["nome"])
                r.update(nome="Praça Dom Bosco",prioridade=1,utm=f["utm"])
            if t.get("name") and t["name"]!=r["nome"] and t["name"] not in r["aliases"]:r["aliases"].append(t["name"])
            if len(f["g"])>=4 and f["g"][0]==f["g"][-1]:r["perimetro"]=f["g"]
            continue
        nome=t.get("name")
        cat=categoria(t)
        if t.get("highway")=="cycleway":continue
        if "bridge" in t:nome="Ponte • "+(nome or str(i))
        if not nome:
            nome={"tower":"Torre de telecomunicações","silo":"Silo","bicycle_parking":"Bicicletário",
                  "parking":"Estacionamento","traffic_signals":"Semáforo","crossing":"Travessia","steps":"Escadaria",
                  "pitch":"Campo esportivo","park":"Parque"}.get(t.get("man_made") or t.get("amenity") or t.get("highway") or t.get("leisure"))
            if not nome:continue
            nome+=" • "+str(i)
        g=f["g"]
        if nome=="Pousada Bela Aurora" and t.get("tourism")=="chalet":nome+=" • chalé "+str(i)
        r=novo(f"osm-{i}",nome,cat,f["utm"],fonte=url,licenca=osm["credito"],data=osm["data"][:10],
             endereco=", ".join(t[k] for k in ("addr:street","addr:housenumber") if k in t),bairro=t.get("addr:suburb",""),
             aliases=[t[k] for k in ("alt_name","old_name") if k in t],prioridade=1 if i in [232908464,361783471] else 4 if cat in ("territorio","via","acesso","infraestrutura") else 3,
             subcategoria=next((t[k] for k in ("amenity","shop","tourism","leisure","man_made","place","highway","natural") if k in t),cat))
        if len(g)>=4 and g[0]==g[-1]:r["perimetro"]=g
        elif g:r["linhas"]=[g]
    for i,apelido in [(3919305334,"Pagotto Centro"),(223975533,"Estádio Olímpio Pereira"),(361783471,"Praça Padre Emílio"),(343506419,"Lago de Alto Bananeiras"),(655973489,"Pedra do Rêgo")]:
        registros[depara.get(i,f"osm-{i}")]["aliases"].append(apelido)
    registros["cnefe-39933154"].setdefault("referencias",[]).append("https://www.vendanova.es.gov.br/noticia.php?id=6277")
    registros["osm-361783471"].setdefault("referencias",[]).append("https://www.vendanova.es.gov.br/noticia.php?id=1658")
    registros["cnefe-39933304"].setdefault("referencias",[]).append("https://www.vendanova.es.gov.br/noticia.php?id=6242")
    # Ortofoto de Venda Nova. Segmentos separados onde a pintura se interrompe.
    espacos=ler(BASE/"espacos.json")
    espacos["arborizacao"]=ler(BASE/"arborizacao.json")
    espacos["corredores"]={}
    for nome in ("evandi-oeste","evandi","angelo-altoe","lorenzo","elizabeth","domingos"):
        arq=BASE/(nome+".json")
        if not arq.exists():continue
        via=ler(arq)
        via.setdefault("via",{"lorenzo":"Rua Lorenzo Zandonadi","domingos":"Avenida Domingos Perim"}.get(nome,nome))
        espacos["corredores"][nome]=via
        if nome!="domingos" and (via.get("ciclofaixa") or via.get("ciclovia")):
            trechos=[[local(*p) for p in seg] for seg in via.get("ciclofaixa") or via["ciclovia"]]
            novo("ciclovia-"+nome,"Percurso ciclável · "+via["via"],"via",trechos[0][0],
                 linhas=trechos,prioridade=2,situacao="trechos restituídos",fonte=via["fonte"],
                 verificacao=via.get("observacao","Contorno estimado. Uso atual e denominação sujeitos a conferência."))
    # Usar o mesmo eixo de Logradouro.shp do visor. A rodovia histórica
    # de municipio3d.json difere do SHP ativo em parte da travessia urbana.
    rodovia=[]
    with shapefile.Reader(str(qgis/"shapes/Logradouro.shp")) as vias:
        for registro in vias.iterShapeRecords():
            if chave(registro.record["NomeLogra"] or "") not in {"br 262","br262"}:continue
            g=registro.shape
            for i,j in zip(g.parts,[*g.parts[1:],len(g.points)]):
                if j-i>=2:rodovia.append(LineString([(x-ox,oy-y) for x,y in g.points[i:j]]))
    if not rodovia:raise ValueError("Sem eixo ativo da BR-262 para conferir os pisos")
    espacos["pisos"]=organizar(espacos,plantas,d,rodovia)
    for praca in espacos["pracas"]:
        r=registros[praca["id"]]
        r.update(modeloEspaco=praca["id"],situacao="parcial",prioridade=1,
                 perimetro=[local(*p) for p in praca["piso"]+[praca["piso"][0]]],
                 observacao="Jardins, mobiliário e percursos estimados na ortofoto municipal. Conferir em campo.")
        r.setdefault("referencias",[]).append(espacos["fonte"])
    faixas=[[local(*p) for p in via] for via in [*espacos["ciclovia"],*espacos["corredores"]["domingos"]["ciclovia"]]]
    novo("ciclovia-domingos","Ciclovia da Avenida Domingos Perim","via",faixas[1][0],linhas=faixas,prioridade=2,
         aliases=["Ciclovia Isaldino Monhol"],situacao="trechos restituídos",fonte="Ortofoto municipal Venda_Nova.tif • SQLink R-34",
         verificacao="Pintura e interrupções aproximadas. Dois fragmentos próximos ao estádio têm baixa confiança. Confirmar extensão, largura e denominação oficial.")
    for r in registros.values():
        previstos=vinculos.get(r["id"],vinculos.get(r.get("grupo"),[]))
        ids=[k for k in previstos if por_fid.get(k)]
        if ids!=previstos:print("Sem correspondência QGIS",r["nome"],set(previstos)-set(ids))
        r["modelos"]=[k for k in ids if k in ativos]
        r.setdefault("endereco","")
        r.setdefault("bairro","")
        r.setdefault("aliases",[])
        r.setdefault("subcategoria",r["categoria"])
        r.setdefault("fonte","QGIS • cena municipal 5.4")
        r.setdefault("licenca","Cartografia municipal de uso institucional")
        r["levantamento"]=DATA
        r["prioridade"]=1 if ids and ids[0] in prioritarios else r.get("prioridade",3)
        if ids:
            if r.get("utm"):r["referenciaUtm"]=r["utm"]
            r.setdefault("referencias",[]).append("QGIS • cena municipal 5.4, ortofoto e projeções")
            polys=[p for k in ids for p in por_fid[k]]
            assert polys and all(not p.is_empty for p in polys),ids
            r["projecoes"]=[[pontos(p.exterior.coords),*[pontos(a.coords) for a in p.interiors]] for p in polys]
            r["utm"]=xy(polys[0].representative_point().coords[0])
            if ids[0]==4455:r["utm"]=local(9230.47,6275.32)
            r["situacao"]="histórico" if ids[0]==5886 else "provisório" if ids[0]==7621 else "parcial"
            r["observacao"]=notas.get(ids[0],"Dimensões verticais e detalhes de fachada sujeitos a conferência.")
            r["panorama"]=next((a[4] for a in d["lotBuildings"] if ids[0] in a[3] and a[4]),None)
            if ids[0]==3295:
                # Testada na Evandi. O ponto antigo da cena ficava na Rua São Lourenço.
                r["panorama"]=[-20.3297506,-41.1314219,255]
            if not r["modelos"]:
                r["situacao"]="fachada pendente"
                r["observacao"]+=" Sem reprodução de fachada até confirmação visual individual."
                if ids[0] in (1003572,1003574,7621):
                    r["utm"]=r.get("referenciaUtm")
                    r.pop("projecoes",None)
                    r.pop("panorama",None)
                    ids=[]
        if r.get("utm") and not limite.covers(Point(r["utm"])):
            r["utm"]=None
            r["observacao"]="Fora do limite municipal. Requer revisão."
        if r.get("utm"):
            p=Point(r["utm"])
            r["longitude"],r["latitude"]=[round(v,7) for v in graus(*r["utm"])]
            bairros_ponto=[nome for nome,contorno in bairros if contorno.covers(p)]
            if len(bairros_ponto)==1:
                r["bairroQgis"]=bairros_ponto[0]
                if not r.get("bairro"):r["bairro"]=bairros_ponto[0].title()
            r.setdefault("situacao","referência")
        else:
            r.update(utm=None,longitude=None,latitude=None,situacao="pendente")
        r["confianca"]={"posicao":"média" if ids or r.get("linhas") or r.get("perimetro") else "baixa" if r.get("utm") else "indefinida",
            "geometria":"estimada" if ids or r.get("linhas") or r.get("perimetro") else "indefinida",
            **{k:"estimada" if r["modelos"] else "indefinida" for k in ["altura","materiais","cobertura"]}}
    return dict(crs=31984,data=DATA,origem=[ox,oy],credito=osm["credito"],pontos=list(registros.values()),espacos=espacos)

if __name__=="__main__":
    parser=argparse.ArgumentParser()
    parser.add_argument("qgis",type=Path)
    parser.add_argument("--osm",type=Path,help="Resposta Overpass opcional para renovar o recorte")
    args=parser.parse_args()
    inventario=gerar(args.qgis,args.osm)
    salvar(VISOR/"lugares.json",inventario)
    print(collections.Counter(r["situacao"] for r in inventario["pontos"]))
