"""Compatibiliza as máscaras planimétricas antes de gerar as malhas do Editor."""
from shapely import STRtree, union_all, set_precision, prepare
from shapely.geometry import Polygon, Point, LineString
from shapely.ops import nearest_points

def partes(g,tipo):
    if not g.is_empty:
        if g.geom_type==tipo:
            yield g
        else:
            for p in getattr(g,"geoms",[]):
                yield from partes(p,tipo)

def coords(l):
    return [[round(x,3),round(z,3)] for x,z in l.coords]

def poligonos(g):
    return [[coords(p.exterior)[:-1],*[coords(i)[:-1] for i in p.interiors]] for p in partes(set_precision(g,.01),"Polygon") if p.area>.04]

def organizar(espacos,plantas,dados,rodovia):
    vias=espacos["corredores"]
    def todos(k):
        return [a for v in vias.values() for a in v.get(k,[])]
    # Operações no referencial local, com precisão de um centímetro.
    def unir(geoms):
        return union_all(list(geoms),grid_size=.01)
    def fita(l,w):
        return LineString(l).buffer(w/2,cap_style="flat",join_style="mitre",mitre_limit=1.5)
    def massa(k):
        return unir(Polygon(a).buffer(0) for a in todos(k))
    def faixa(k,w):
        return unir(fita(a,w) for a in todos(k))
    ciclovia=unir(fita(a,2.42) for a in [*espacos["ciclovia"],*todos("ciclovia")])
    ciclo=ciclovia.union(faixa("ciclofaixa",2))
    travessias=unir(fita([[x,z],[u,v]],3.65) for x,z,u,v in todos("travessias"))
    caminhos=faixa("caminhos",1.92)
    # Passeio ao lado dos bolsões e continuidade junto às frentes cadastradas.
    # O recorte nas travessias deixa acesso em nível.
    bolsao=massa("estacionamentos")
    ilhas=massa("ilhas")
    jardins=massa("canteiros").union(unir(Polygon(a) for a in espacos["arborizacao"]["canteiros"]))
    via=unir([bolsao,ilhas,jardins,caminhos,ciclo,travessias])
    grade=STRtree(plantas)
    lotes=unir(plantas[i] for i in grade.query(via.buffer(.6),predicate="intersects"))
    # Semipista da cena de 6,40 m, mais 20 cm para meia guia (8,5 cm)
    # e a quantização a decímetros da camada ativa. Preservar travessias.
    eixo=unir(rodovia)
    pista=eixo.buffer(6.60,join_style="mitre",mitre_limit=1.4)
    passeios=caminhos.difference(unir([lotes,ciclo,travessias,pista]))
    bolsao=bolsao.difference(pista)
    if passeios.distance(eixo)<6.58 or bolsao.distance(eixo)<6.58:
        raise ValueError("Interferência de passeio ou estacionamento na BR-262")
    if any(LineString(a).intersects(lotes) for k in ("caminhos","ciclovia") for a in vias["evandi"][k]):
        raise ValueError("O percurso da Evandi atravessa uma edificação do QGIS")
    # A faixa de jardim junto ao percurso mantém as luminárias fora da circulação.
    margem=unir(fita(a,4.2) for a in vias["evandi"]["ciclovia"][:1])
    jardins=jardins.union(margem).difference(unir([passeios,ciclo,travessias,lotes,ilhas]))
    travessias=travessias.difference(lotes)
    interditado=unir([passeios,ciclo,jardins,ilhas,lotes,travessias])
    pintura=bolsao.difference(interditado)
    protegido=unir([passeios,ciclo,lotes,travessias,pista])
    # Só corrigir o lado de um poste observado que cair sobre o caminho pela
    # incerteza da leitura visual. Omissão é preferível a uma mudança de quadra.
    postes=[]
    resguardo=protegido.buffer(.27,quad_segs=3)
    prepare(resguardo)
    for a in todos("postes"):
        p=Point(a)
        if resguardo.covers(p):
            q=nearest_points(p,resguardo.boundary)[1]
            if p.distance(q)>1.65:continue
            p=q
        if protegido.distance(p)<.16:continue
        postes.append(coords(p)[0])
    # Recorta cada separador no bolsão correspondente e interrompe a pintura
    # antes de travessias, ilhas, postes, troncos e acesso de pedestres.
    pontos=[*postes,*espacos["arborizacao"]["copas"],*dados["avenueTrees"],*dados["palms"]]
    arvores=unir(Point(p[:2]).buffer(.53,quad_segs=3) for p in pontos if pintura.envelope.contains(Point(p[:2])))
    livre=pintura.difference(arvores).buffer(-.10,quad_segs=2)
    prepare(livre)
    grades=STRtree(list(partes(livre,"Polygon")))
    linhas=[]
    setores={}
    for x,z,u,v,dx,dz,n in todos("vagas"):
        for i in range(n+1):
            a=x+(u-x)*i/n
            b=z+(v-z)*i/n
            g=LineString([[a,b],[a+dx,b+dz]])
            segmentos=[l for j in grades.query(g) for l in partes(g.intersection(grades.geometries[j]),"LineString")]
            if not segmentos:continue
            s=max(segmentos,key=lambda l:l.length)
            setor=int(a//15),int(b//15)
            proximos=(l for j in range(-1,2) for k in range(-1,2) for l in setores.get((setor[0]+j,setor[1]+k),[]))
            if s.length<max(1.1,g.length*.61) or any(s.distance(k)<.48 for k in proximos):continue
            setores.setdefault(setor,[]).append(s)
            linhas.append(s)
    prepare(interditado)
    assert not any(interditado.intersects(l) for l in linhas)
    assert not any(protegido.contains(Point(p)) for p in postes)
    # Grade rebaixada de passagem nas travessias. A face vertical da guia
    # termina antes das rampas, sem degraus na faixa de pedestres.
    guias=passeios.boundary.difference(unir([travessias.buffer(.45),lotes.buffer(.12),ciclo.buffer(.2)]))
    saida=dict(passeios=poligonos(passeios),estacionamentos=poligonos(bolsao.difference(unir([passeios,ciclo,jardins,ilhas,lotes]))),
               jardins=poligonos(jardins),ilhas=poligonos(ilhas),postes=postes,
               vagas=[coords(l) for l in linhas],guias=[coords(l) for l in partes(guias,"LineString") if l.length>.5])
    print("Acabamentos", {k:len(v) for k,v in saida.items()})
    return saida
