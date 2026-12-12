"""Auditoria métrica do JSON do Editor. Python 3.11+, Shapely 2 e PyProj.
Uso na raiz: python tools/urbano/corredores.py [camadas.json] [--osm osm.json]
"""
import argparse
from collections import Counter, defaultdict
from hashlib import sha256
import json
import math
from pathlib import Path
import re
import unicodedata

from shapely import STRtree, union_all, line_merge
from shapely.geometry import LineString, Point, Polygon
from pyproj import Transformer

RAIZ = Path(__file__).resolve().parents[2]
CORREDORES = [
    ('BR-262', 'BR-262'),
    ('Domingos Perim', 'Avenida Domingos Perim'),
    ('Evandi Américo Comarela', 'Avenida Evandi Americo Comarela'),
    ('Ângelo Altoé', 'Avn Angelo Altoé'),
    ('Elizabeth Minete Perim', 'Avenida Elizabeth Minete Perim'),
    ('Lorenzo Zandonadi', 'Rua Lorenzo Zandonadi'),
    ('Antônio Roberto Feitosa', 'Avenida Antonio Roberto Feitosa'),
    ('29 de Julho', 'Avenida 29 De Julho'),
    ('Prefeito Nicolau Falchetto', 'Avenida Prefeito Nicolau Falchetto'),
    ('Nona Vitória', 'Avenida Nona Vitoria'),
    ('24 de Junho', 'Avenida 24 De Junho'),
    ('Nelson Mieis', 'Av. Nelson Mieis'),
    ('Máximo Zandonadi', 'Avenida Maximo Zandonade'),
    ('Elisa Lorenzon Altoé', 'Avenida Elisa Lorenzon Altoe'),
    ('Rua Lourenço Lorenção', 'Rua Lourenco Lorencao'),
    ('Rua Ângelo Perim', 'Rua Angelo Perim'),
    ('Rodovia Pedro Cola', 'Rodovia Pedro Cola'),
    ('Rodovia dos Produtores', 'Rodovia Dos Produtores'),
    ('ES-166', 'Rod ES-166'),
    ('ES-477', 'Rod ES-477')
]


def chave(s):
    return ' '.join(unicodedata.normalize('NFD', s).encode('ascii','ignore').decode().upper().split())


def n(x, dec=0):
    return f'{x:,.{dec}f}'.translate(str.maketrans(',.', '.,'))


def partes(g):
    if g.is_empty:
        return []
    if isinstance(g, LineString):
        return [g]
    return [p for q in getattr(g, 'geoms', []) for p in partes(q)]


def segmentos(linha):
    pontos = list(linha.coords)
    for a,b in zip(pontos, pontos[1:]):
        d = math.dist(a,b)
        if d > 0:
            yield a, b, d, (b[0]-a[0])/d, (b[1]-a[1])/d


def amostrar(linha):
    for (x,y), _, d, u, v in segmentos(linha):
        passos = math.ceil(d)
        for i in range(passos):
            s = (i+.5)*d/passos
            yield x+s*u, y+s*v, u, v, d/passos


def indice(linhas, raio=3):
    # Mesmas direções e tolerâncias da associação perfilPmu da cena.
    grade = defaultdict(list)
    for linha, dados in linhas:
        for (x,y), (a,b), d, u, v in segmentos(linha):
            for j in range(math.floor((min(x,a)-raio)/24), math.floor((max(x,a)+raio)/24)+1):
                for k in range(math.floor((min(y,b)-raio)/24), math.floor((max(y,b)+raio)/24)+1):
                    grade[j,k].append((x,y,d,u,v,dados))

    def medir(x,y,u,v):
        menor, valor = raio**2, None
        for a,b,d,tx,ty,dados in grade.get((math.floor(x/24),math.floor(y/24)), ()):
            if abs(u*tx+v*ty) < .92:
                continue
            h = max(0, min(d, (x-a)*tx+(y-b)*ty))
            dist = (x-a-h*tx)**2+(y-b-h*ty)**2
            if dist < menor:
                menor,valor = dist,dados
        return valor
    return medir


def executar(arquivo, osm):
    bruto = arquivo.read_bytes()
    camadas = json.loads(bruto)
    c = {cam['id']:cam['f'] for cam in camadas['camadas']}
    lugares = json.loads((RAIZ/'src/Pmvni.Imoveis/Visor/lugares.json').read_bytes())
    ox,oy = camadas['origem']

    def xy(g):
        return [(ox+x/10,oy+y/10) for x,y in zip(g[::2],g[1::2])]

    def linhas(id):
        return [(LineString(xy(p)),f) for f in c[id] for p in f['g'] if len(p)>=4]

    def poligonos(id):
        return [Polygon(xy(f['g'][0]), [xy(g) for g in f['g'][1:]]).buffer(0) for f in c[id]]

    rede = linhas('logradouros')
    geometrias = [g for g,_ in rede]
    nomes = [f.get('r') or 'Sem nome' for _,f in rede]
    arvore = STRtree(geometrias)
    urbano = union_all(poligonos('perimetro'))
    bairros = poligonos('bairros')
    grupos = {rotulo:[i for i,nome in enumerate(nomes) if chave(nome)==chave(ref)] for rotulo,ref in CORREDORES}
    br = union_all([geometrias[i] for i in grupos['BR-262']])
    principais = set(i for grupo in list(grupos.values())[:6] for i in grupo)
    via = indice([(g,f) for g,f in linhas('pmuVias') if 0<f.get('larguraM',0)<=50])
    passeio = indice([(g,f) for g,f in linhas('pmuCalcadas') if 0<f.get('larguraM',0)<=20])
    paralelo = indice([(br,True)],35) if isinstance(br,LineString) else indice([(g,True) for g in partes(br)],35)
    placas, paradas = defaultdict(list), defaultdict(list)

    def vizinho(p, limite):
        ids,dist = arvore.query_nearest(p, max_distance=limite, return_distance=True)
        return min(ids) if len(dist) and dist[0]<limite else -1

    for camada, dest in [('pmuPlacas',placas),('pmuOnibus',paradas)]:
        for f in c[camada]:
            if camada=='pmuPlacas' and not f.get('placaVertical'):
                continue
            p = Point(xy(f['g'][0])[0])
            dest[vizinho(p,24)].append((p,f))

    itens = defaultdict(set)
    for f in lugares['pontos']:
        if not f.get('utm'):
            continue
        i = vizinho(Point(f['utm']),40)
        if i>=0:
            itens[i].add(f['categoria'])

    proximas = set()
    for i,g in enumerate(geometrias):
        if i in grupos['BR-262'] or g.distance(br)>=35:
            continue
        if sum(peso for x,y,u,v,peso in amostrar(g) if paralelo(x,y,u,v))>=100:
            proximas.add(i)
    outros = {
        'Paralelas próximas à BR':sorted(proximas),
        'Transversais candidatas': [i for i,g in enumerate(geometrias) if i not in principais
                                    and any(g.distance(geometrias[j])<=.20 for j in principais)],
        'Acessos a equipamentos': [i for i in itens if itens[i] & {'administracao','educacao','saude'}],
        'Frentes comerciais': [i for i in itens if itens[i] & {'comercio','combustivel','servicos'}],
        'Ligações entre bairros': [i for i,g in enumerate(geometrias) if sum(g.intersection(b).length>=50 for b in bairros)>=2],
        'Rede completa': list(range(len(rede)))
    }
    totais,detalhes,topologia = [],[],[]
    def resumir(rotulo,ids,recorte=None,detalhar=False):
        if not ids:
            totais.append(f'| {rotulo} | Sem eixo | — | — | — | — | — | — |')
            return
        linhas_grupo = [g for i in ids for g in (partes(geometrias[i].intersection(recorte)) if recorte is not None else [geometrias[i]])]
        if detalhar:
            linhas_grupo = partes(line_merge(union_all(linhas_grupo)))
        extensao = sum(g.length for g in linhas_grupo)
        pisos,calcadas,referencias = Counter(),Counter(),Counter()
        larguras,larguras_c = set(),set()
        maxgap = 0
        for g in linhas_grupo:
            falha=0
            for x,y,u,v,peso in amostrar(g):
                pista,cal = via(x,y,u,v),passeio(x,y,u,v)
                if pista:
                    pisos[pista['piso']]+=peso
                    referencias[pista['r']]+=peso
                    larguras.add(pista['larguraM'])
                    falha=0
                else:
                    falha+=peso
                    maxgap=max(maxgap,falha)
                if cal:
                    calcadas[cal['piso']]+=peso
                    larguras_c.add(cal['larguraM'])
        def intervalo(valores):
            if not valores:
                return '—'
            if len(valores)==1:
                return n(min(valores),2)
            return n(min(valores),2)+'–'+n(max(valores),2)
        def pc(x):
            return n(100*x/extensao,1)+'%' if extensao else '—'
        def selecionar(grupo):
            return [f for i in ids for p,f in grupo[i] if recorte is None or recorte.covers(p)]
        sinais=selecionar(placas)
        onibus=selecionar(paradas)
        totais.append(f'| {rotulo} | {n(extensao,1)} | {pc(sum(pisos.values()))} | {intervalo(larguras)} | '
                      f'{pc(sum(calcadas.values()))} | {intervalo(larguras_c)} | {len(sinais)} | '
                      f'{len(onibus)} / {sum(bool(f.get("abrigo")) for f in onibus)} |')
        if not detalhar:
            return
        distribuicao=' | '.join(n(val) for val in [pisos[1],pisos[2],pisos[5],*(calcadas[k] for k in range(1,6))])
        detalhes.append(f'| {rotulo} | {distribuicao} | {n(maxgap)} |')
        distancias=[]
        for g in linhas_grupo:
            for p in [Point(g.coords[0]),Point(g.coords[-1])]:
                distancias.append(min((h.distance(p) for j,h in enumerate(geometrias) if j not in ids),default=math.inf))
        nomesp=', '.join(f'{r} ({n(m)} m)' for r,m in referencias.most_common(3)) or '—'
        nomeq=', '.join(sorted({' '.join(nomes[i].split()) for i in ids}))
        topologia.append(f'| {nomeq} | {len(ids)} → {len(linhas_grupo)} | '
                         f'{" / ".join(n(d,1) for d in sorted(distancias))} | {nomesp} |')

    for rotulo,ids in grupos.items():
        resumir(rotulo,ids,detalhar=True)
        if rotulo=='BR-262':
            resumir('↳ recorte urbano',ids,urbano)
    for rotulo,ids in outros.items():
        resumir(rotulo,ids)
    ciclo=[LineString(linha) for linha in next(p['linhas'] for p in lugares['pontos'] if p['id']=='ciclovia-domingos')]
    gaps=[math.dist(a.coords[-1],b.coords[0]) for a,b in zip(ciclo,ciclo[1:])]
    av=geometrias[grupos['Domingos Perim'][0]]
    r34=[p for lista in placas.values() for p,f in lista if f['placaVertical']=='R-34']
    cobertura=union_all(ciclo)
    rota='O rótulo ES-166 não foi encontrado na camada de logradouros. A Rodovia Pedro Cola entra na soma uma única vez.'
    if osm and osm.is_file():
        conteudo=json.loads(osm.read_bytes())
        projetar=Transformer.from_crs(4326,31984,always_xy=True).transform
        referencias=[f for f in conteudo['elements'] if f.get('tags',{}).get('ref')=='ES-166'
                     and f['tags'].get('name')=='Rodovia Pedro Cola' and f.get('geometry')]
        if referencias:
            eixo=union_all([geometrias[i] for i in grupos['Rodovia Pedro Cola']])
            caminhos=union_all([LineString([projetar(p['lon'],p['lat']) for p in f['geometry']]) for f in referencias])
            razao=eixo.intersection(caminhos.buffer(15)).length/eixo.length
            rota+=f' No recorte [© colaboradores do OpenStreetMap](https://www.openstreetmap.org/copyright) de {conteudo["osm3s"]["timestamp_osm_base"][:10]}, '
            rota+=f'{n(razao*100,1)}% do eixo cadastral da Pedro Cola está a até 15 m de traçados com nome Rodovia Pedro Cola e referência ES-166, como o [segmento {referencias[0]["id"]}](https://www.openstreetmap.org/way/{referencias[0]["id"]}). Esse cruzamento sugere equivalência, ainda sem confirmação do DER.'
    md=[
        '# Corredores de Venda Nova do Imigrante','',
        f'Diagnóstico de {lugares["data"]} sobre o JSON do Editor. A camada de logradouros tem {len(c["logradouros"])} feições. '
        f'O SQLink contém {len(c["pmuVias"])} linhas de via e {len(c["pmuCalcadas"])} de calçada. '
        f'Destas, {sum(not f.get("larguraM") for f in c["pmuCalcadas"])} não têm largura positiva e não fornecem seção ao visor.',
        '',
        'O vínculo espacial exige revisão nos trechos de nomes incompatíveis. Na Evandi Américo Comarela, o SQLink associa parte do percurso a 24 de Junho. '
        'A seção da Antônio Roberto Feitosa aparece como Evandi. Na Nelson Mieis, os levantamentos associados usam o código ES-477. '
        'As porcentagens registram proximidade geométrica e não confirmam esses nomes.',
        '',
        '## Alcance por eixo','',
        'Pista e passeio indicam a porcentagem do comprimento associado a uma seção com largura utilizável. '
        'O intervalo de larguras está em metros. O passeio inclui os trechos declarados sem pavimento com largura conhecida. '
        'A última coluna informa paradas e, entre elas, quantas têm abrigo.',
        '',
        '| Corredor ou grupo | Eixo (m) | Pista | Largura (m) | Passeio | Largura (m) | Placas | Paradas / abrigos |',
        '| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: |',
        *totais,'',
        f'O perímetro urbano recorta a BR em {len(partes(br.intersection(urbano)))} intervalos. O restante do eixo cadastral inclui trechos externos. '
        'No desenho, a plataforma especial da BR e suas alças conservam o tratamento próprio. A associação do SQLink na tabela mede a cobertura disponível para conferência.',
        '',
        'Os grupos no fim da tabela se sobrepõem. As vias paralelas candidatas têm pelo menos 100 m a menos de 35 m da BR e direção compatível. '
        'As transversais se aproximam a até 20 cm de um dos seis primeiros eixos e excluem esses próprios eixos. '
        'Acessos e frentes comerciais são vias mais próximas a menos de 40 m de uma referência de administração, educação ou saúde, ou de comércio, postos e serviços, respectivamente. '
        'Ligações atravessam pelo menos 50 m em dois ou mais bairros. Os grupos não atestam função viária, entrada física ou titularidade pública.',
        '',
        '**Paralelas a conferir** — '+(', '.join(sorted({nomes[i] for i in proximas})) or 'nenhuma')+'.',
        '',
        '## Continuidade e nomenclatura','',
        'A segunda coluna compara partes de origem e linhas resultantes da união das extremidades coincidentes. '
        'A terceira informa, para cada ponta dessas linhas, a distância ao eixo mais próximo fora do grupo. '
        'Valores altos podem corresponder a limites da base, finais de via ou interrupções. '
        'Uma distância nula não comprova conexão em nível. A última coluna mostra os três nomes predominantes dos levantamentos de pista, por extensão associada.',
        '',
        '| Nome no QGIS | Partes → linhas | Distâncias nas pontas (m) | Nomes do SQLink |',
        '| --- | ---: | ---: | --- |',
        *topologia,'',
        'O QGIS registra Rua Lorenzo Zandonadi e o SQLink emprega Av. Lourenzo Zandonadi. '
        'Também há divergências entre Avenida Maximo Zandonade e Av. Maximo Zandonadi e entre Avenida 29 De Julho e R. 29 de Julho. '
        'A conferência espacial não substitui a lei de denominação dos logradouros. A Rua Angelo Altoe permanece separada da Avn Angelo Altoé.',
        '',rota,'',
        '## Pavimentos e lacunas','',
        'Extensões em metros, arredondadas de forma independente. As três primeiras colunas de material descrevem a pista. '
        'As cinco seguintes descrevem o passeio. A última mede o maior trecho seguido sem seção de pista compatível em cada linha contínua.',
        '',
        '| Corredor | Asfalto | Sextavado | Intertravado | Concreto | Bloco | Pedra | Revestimento | Sem pavimento | Lacuna (m) |',
        '| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |',
        *detalhes,'',
        '## Ciclovia da Avenida Domingos Perim','',
        f'O arquivo de espaços tem {len(ciclo)} traçados e soma {n(sum(g.length for g in ciclo),1)} m. '
        f'Entre traçados consecutivos existem {sum(x>.1 for x in gaps)} intervalos acima de 10 cm. '
        f'As distâncias em linha reta somam {n(sum(gaps),1)} m. A ausência de pintura contínua pode indicar travessia ou falta de evidência.',
        '',
        '| Trecho | Comprimento (m) | Leste inicial (m) | Norte inicial (m) | Até o próximo (m) |',
        '| --- | ---: | ---: | ---: | ---: |',
        *[f'| {i+1} | {n(g.length,1)} | {n(g.coords[0][0],1)} | {n(g.coords[0][1],1)} | {n(gaps[i],1) if i<len(gaps) else "—"} |' for i,g in enumerate(ciclo)],'',
        f'Dos {len(r34)} sinais R-34 do município, {sum(p.distance(cobertura)<15 for p in r34)} estão a menos de 15 m dos traçados. '
        f'O início do primeiro traçado fica a {n(av.distance(Point(ciclo[0].coords[0])),1)} m do eixo da avenida. '
        'Não foram interpolados trechos ausentes. A continuidade física e as larguras variáveis aguardam conferência local.',
        '',
        '## Como reproduzir','',
        'O cálculo usa SIRGAS 2000 / UTM 24S, EPSG 31984. Os vértices do mapa 2D estão em decímetros relativos à origem do JSON. '
        'Os traçados da ciclovia em `lugares.json` usam metros com Z positivo para sul. '
        'Cada segmento foi amostrado no centro de intervalos de até 1 m e ponderado pelo respectivo comprimento. '
        'Para cada tema, vale a linha compatível mais próxima a menos de 3 m com produto escalar absoluto das direções de pelo menos 0,92. '
        'Os limites de largura são 50 m para a pista e 20 m para a calçada. '
        'A direção e a distância seguem o critério de perfilPmu. A resolução de amostragem é independente da malha do desenho. '
        'Esta é uma estimativa de cobertura do cadastro. A calçada não discrimina lado e a soma não mede as duas margens.',
        '',
        f'Foram considerados apenas os {sum(map(len,placas.values()))} sinais com código vertical do SQLink. ' +
        (f'{len(placas[-1])} ficaram fora do raio de 24 m da rede. ' if placas[-1] else 'Todos ficaram dentro do raio de 24 m da rede ativa. ') +
        'Placas e paradas são associadas ao eixo mais próximo a menos de 24 m, com desempate pela ordem da base. '
        'No recorte urbano a coordenada do próprio ponto também deve cair no perímetro. Em interseções a associação a uma via específica pode divergir da orientação real.',
        '',
        f'Entrada local `{arquivo.name}`, SHA-256 `{sha256(bruto).hexdigest()}`. O script lê `artifacts/urbano/camadas.json` e `src/Pmvni.Imoveis/Visor/lugares.json`. '
        'A verificação complementar da ES-166 usa o extrato local opcional `artifacts/urbano/osm.json`. Para reproduzir com os arquivos de auditoria presentes na estação, use o comando abaixo na raiz do repositório.',
        '','```powershell','python tools/urbano/corredores.py','```',''
    ]
    return '\n'.join(md)


if __name__=='__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('camadas',type=Path,nargs='?',default=RAIZ/'artifacts/urbano/camadas.json')
    parser.add_argument('--osm',type=Path,default=RAIZ/'artifacts/urbano/osm.json')
    args=parser.parse_args()
    (RAIZ/'docs/auditoria/corredores-vni.md').write_text(executar(args.camadas,args.osm),encoding='utf-8')
