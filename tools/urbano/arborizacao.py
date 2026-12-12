"""Candidatos de arborização municipal. A seleção final é manual pela ortofoto.
python tools/urbano/arborizacao.py Venda_Nova.tif [--previa DIRETORIO]
"""
from PIL import Image
from pathlib import Path
import argparse, io, json, math
import cv2 as cv
import numpy as np
from scipy.spatial import cKDTree
from shapely.geometry import LineString, Point, Polygon
from shapely import STRtree

base = Path(__file__).resolve().parents[2]
p=argparse.ArgumentParser(description=__doc__)
p.add_argument('imagem',type=Path)
p.add_argument('--previa',type=Path)
args=p.parse_args()
Image.MAX_IMAGE_PIXELS=None
im=Image.open(args.imagem)
offs=im.tag_v2[324];lens=im.tag_v2[325];jpeg=im.tag_v2[347]
esc=im.tag_v2[33550][0];x0,y0=im.tag_v2[33922][3:5]
assert im.tag_v2[322]==im.tag_v2[323]==256 and 31984 in im.tag_v2[34735]
d=json.loads((base/'src/Pmvni.Imoveis/Visor/municipio3d.json').read_bytes())
X=x0-d['ox']; Z=d['oy']-y0
f=args.imagem.open("rb")
def celula(i,j):
    idx=i+j*((im.width+255)//256)
    f.seek(offs[idx])
    arq=jpeg[:-2]+f.read(lens[idx])[2:]
    # O JPEG interno de quatro canais chega ao PIL como CMYK invertido.
    # Os canais originais do TIFF são RGBA.
    bruto=np.asarray(Image.open(io.BytesIO(arq)))
    return 255-bruto[:,:,2::-1]

q=json.loads((base/'artifacts/urbano/camadas.json').read_bytes())
escopo=['Avn Angelo Alto','Rua Lorenzo Zandonadi','Avenida Evandi Americo','Avenida  Elizabeth']
vias=[]
for reg in next(k for k in q['camadas'] if k['id']=='logradouros')['f']:
    if reg.get('r','').startswith(tuple(escopo)):
        for g in reg['g']:
            vias.append(LineString([(q['origem'][0]+x/10-d['ox'],d['oy']-q['origem'][1]-y/10) for x,y in zip(g[::2],g[1::2])]))
assert len(vias)==4
u=256*esc
ia,ja=int((7700-X)/u),int((4150-Z)/u)
ib,jb=int((9740-X)/u),int((5970-Z)/u)
xini,zini=X+ia*u,Z+ja*u
px=u/96
img=np.zeros(((jb-ja+1)*96,(ib-ia+1)*96,3),np.uint8)
for j in range(ja,jb+1):
    for i in range(ia,ib+1):
        if not any(v.distance(Point(X+(i+.5)*u,Z+(j+.5)*u))<48 for v in vias):continue
        a,b=(i-ia)*96,(j-ja)*96
        img[b:b+96,a:a+96]=cv.resize(celula(i,j),(96,96),interpolation=cv.INTER_AREA)
f.close()
def local(c,r):return xini+(c+.5)*px,zini+(r+.5)*px
def pixel(x,z):return int((x-xini)/px),int((z-zini)/px)
antigos=[(x,z,max(1.6,h*.23)) for x,z,h,*_ in d['trees']]
antigos.extend((x,z,max(r,1.7)) for x,z,h,r,*_ in d['avenueTrees'])
antigos.extend((x,z,2.2) for x,z,*_ in d['palms'])
for p in json.loads((base/'tools/urbano/espacos.json').read_bytes())['pracas']:
    antigos.extend(p['copas'])
arvore=cKDTree([v[:2] for v in antigos])
predios=STRtree([Polygon(r[0]) for _,_,_,r,*_ in d['buildings'] if r and len(r[0])>=3])
jardins=STRtree([Polygon(p[0]).buffer(0) for p in d['plantiosVias']['jardins']])
copas=[];canteiros=[]
for i,v in enumerate(vias):
    x,z,a,b=v.bounds
    x1,z1=pixel(x-26,z-26);x2,z2=pixel(a+26,b+26)
    trecho=img[z1:z2,x1:x2]
    canal=cv.cvtColor(trecho,cv.COLOR_BGR2GRAY)
    bl,gr,rd=cv.split(trecho.astype(np.int16))
    verde=np.uint8((gr>rd+7)&(gr>bl+12)&(gr>38)&(gr<199))*255
    faixa=np.zeros(verde.shape,np.uint8)
    cv.polylines(faixa,[np.array([np.subtract(pixel(x,z),[x1,z1]) for x,z in v.coords],dtype='int32')],False,255,round(36/px))
    verde&=faixa
    elem=lambda n:cv.getStructuringElement(cv.MORPH_ELLIPSE,(n,n))
    blocos=cv.morphologyEx(cv.morphologyEx(verde,cv.MORPH_CLOSE,elem(5)),cv.MORPH_OPEN,elem(5))
    dist=cv.distanceTransform(blocos,cv.DIST_L2,5)
    linhas,colunas=np.where((dist>=1.15/px)&(dist==cv.dilate(dist,elem(17))))
    for k in np.argsort(-dist[linhas,colunas]):
        r,c=int(linhas[k]),int(colunas[k])
        x,z=local(c+x1,r+z1)
        raio=float(min(dist[r,c]*px*1.08,5.2))
        p=Point(x,z)
        if v.distance(p)<3.2 or v.distance(p)>16.5:continue
        if len(predios.query(p,predicate='intersects')):continue
        if any(math.hypot(x-antigos[j][0],z-antigos[j][1])<max(2.9,.83*(raio+antigos[j][2])) for j in arvore.query_ball_point([x,z],14)):continue
        if any(math.hypot(x-u,z-w)<max(3.4,.94*(raio+s)) for u,w,s,_ in copas):continue
        l=int(.78*raio/px)
        area=canal[r-l:r+l+1,c-l:c+l+1]
        if area.size==0 or area.std()<10 or area.mean()>158:continue
        copas.append((x,z,raio,i))
    for contour in cv.findContours(cv.morphologyEx(verde,cv.MORPH_OPEN,elem(3)),cv.RETR_EXTERNAL,cv.CHAIN_APPROX_SIMPLE)[0]:
        area=cv.contourArea(contour)*px**2
        if not 4<area<170:continue
        (c,r),(l,h),ang=cv.minAreaRect(contour)
        if l*h==0 or min(l,h)*px>6 or min(l,h)*px<.67 or max(l,h)*px<3.2 or area/(l*h*px**2)<.56:continue
        x,z=local(c+x1,r+z1)
        if v.distance(Point(x,z))>12:continue
        coords=[local(int(a)+x1,int(b)+z1) for [[a,b]] in cv.approxPolyDP(contour,1.5,True)]
        if len(coords)<3:continue
        g=Polygon(coords)
        if not g.is_valid or g.area<4:continue
        if len(predios.query(g,predicate='intersects')):continue
        if len(jardins.query(g,predicate='intersects')):continue
        if any(abs(u-x)<.5 and abs(w-z)<.5 for u,w,_,_ in canteiros):continue
        canteiros.append((x,z,coords,i))
    print(i,'Total',len(copas),len(canteiros),flush=True)
def previa(nome,dados):
    dim=138
    for k0 in range(0,len(dados),80):
        quadro=np.zeros((dim*8,dim*10,3),np.uint8)
        for k,(x,z,item,i) in enumerate(dados[k0:k0+80]):
            a,b=pixel(x,z)
            a-=dim//2;b-=dim//2
            m=img[b:b+dim,a:a+dim].copy()
            if nome=='copas':
                cv.circle(m,(dim//2,dim//2),round(item/px),(30,230,255),1,cv.LINE_AA)
            else:
                cv.polylines(m,[np.array([np.subtract(pixel(u,v),[a,b]) for u,v in item],np.int32)],True,(30,230,255),1)
            for j in arvore.query_ball_point([x,z],16):
                q,w=pixel(*antigos[j][:2]);cv.circle(m,(q-a,w-b),3,(250,130,20),-1)
            cv.rectangle(m,(0,0),(44,16),(0,0,0),-1)
            cv.putText(m,str(k+k0),(3,13),cv.FONT_HERSHEY_SIMPLEX,.45,(255,255,255),1,cv.LINE_AA)
            w,v=(k%10)*dim,(k//10)*dim
            quadro[v:v+dim,w:w+dim]=m
        cv.imwrite(str(args.previa/f'{nome}{k0}.jpg'),quadro)
if args.previa:
    args.previa.mkdir(exist_ok=True,parents=True)
    previa('copas',copas)
    previa('canteiros',canteiros)
# Os números referem-se às fichas de conferência da execução de 12/12/2026.
# Canteiros delineados manualmente na imagem ampliada de 370 × 370 px.
verdes={
 163:[(125,197),(144,179),(177,156),(207,147),(196,222),(122,214),(123,208),(173,214),(173,204)],
 166:[(178+24*math.cos(k*math.pi/12),185+24*math.sin(k*math.pi/12)) for k in range(24)],
 204:[(141,139),(159,140),(307,234),(274,277),(236,250),(238,238),(146,187),(120,213),(91,204)],
 226:[(76,135),(107,122),(205,173),(194,206),(103,158)],
 389:[(148,134),(310,304),(281,317),(138,170)],
 111:[(161,156),(365,269),(364,306),(290,294),(152,178)],
}
def converter(idx,vertices):
    x,z,_,_=copas[idx]
    a,b=pixel(x,z)
    if args.previa:
        recorte=cv.resize(img[b-92:b+93,a-92:a+93],(370,370),interpolation=cv.INTER_CUBIC)
        cv.polylines(recorte,[np.rint(vertices).astype(np.int32)],True,(30,230,255),1)
        cv.imwrite(str(args.previa/f'canteiro-{idx}.jpg'),recorte)
    return Polygon([local(a+(u-185)/2,b+(v-185)/2) for u,v in vertices]).buffer(0)

selecionados = [0,1,2,3,4,6,9,11,12,14,15,17,18,19,21,22,26,28,29,31,34,38,44,45,47,50,52,59,61,63,67,68,72,79,80,81,82,84,88,92,93,98,104,106,107,109,113,114,117,121,128,130,132,134,145,146,147,150,151,152,153,154,155,156,159,161,168,169,177,179,181,182,184,185,187,192,194,195,196,197,199,202,206,208,210,214,216,218,223,227,229,232,237,238,240,243,247,248,251,253,254,255,260,262,264,272,276,278,282,286,288,293,296,298,299,301,304,305,308,310,312,316,319,325,327,329,332,333,334,336,343,344,345,347,348,349,351,352,353,354,356,361,362,364,365,367,368,372,377,379,381,382,384,385,387,388,402,403,405,410,425,426,428,440]
def assinar():
    from hashlib import sha256
    s=json.dumps([[round(x,2),round(z,2),round(r,2)] for x,z,r,i in copas])
    return sha256(s.encode()).hexdigest()
if assinar()!='6add85a0b88087cd2a6fc67599f9c7ffd1bde498c3c81705f17d8448d85df747':
    raise ValueError('Mudou a ordem ou a localização das copas. Rever as prévias antes de aplicar a seleção.')
eixos=STRtree([LineString([(q['origem'][0]+x/10-d['ox'],d['oy']-q['origem'][1]-y/10) for x,y in zip(g[::2],g[1::2])])
               for reg in next(k for k in q['camadas'] if k['id']=='logradouros')['f'] for g in reg['g'] if len(g)>3])
saida={"fonte":"Ortofoto municipal Venda_Nova.tif • QGIS PMVNI • EPSG 31984 • leitura em 12/12/2026",
       "metodo":"Excesso de verde e textura local, inspeção visual das copas e delimitação manual das áreas ajardinadas. Centro e raio aproximados. Sem confirmação de espécie, altura ou uso público. Coordenadas locais em metros da cena.",
       "copas":[],"canteiros":[]}
from collections import Counter
quantidades=Counter()
for idx in selecionados:
    x,z,r,i=copas[idx]
    p=Point(x,z)
    if eixos.geometries[eixos.nearest(p)].distance(p)<4.4:continue
    saida['copas'].append([round(x,2),round(z,2),round(r,2)])
    quantidades[i]+=1
for idx,pol in verdes.items():
    g=converter(idx,pol)
    for j in predios.query(g):
        g=g.difference(predios.geometries[j].buffer(.1))
    if g.geom_type!='Polygon' or g.area<5: continue
    out=[[round(x,2),round(z,2)] for x,z in list(g.exterior.coords)[:-1]]
    assert Polygon(out).is_valid
    assert not any(Polygon(out).intersection(jardins.geometries[j]).area>.1 for j in jardins.query(g))
    saida['canteiros'].append(out)
    print('canteiro',idx,round(g.area,1), 'eixo',round(eixos.geometries[eixos.nearest(g)].distance(g),1))
print(quantidades,len(saida['copas']),len(saida['canteiros']))

if not args.previa:
    destino=base/'tools/urbano/arborizacao.json'
    destino.write_text(json.dumps(saida,ensure_ascii=False,allow_nan=False,separators=(',',':')).replace('],[','],\n[')+'\n',encoding='utf8')
