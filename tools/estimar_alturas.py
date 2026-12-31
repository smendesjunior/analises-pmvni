"""Cruza a geometria cadastral com o recorte LoD1 sem exportar o cadastro.
Executar sobre o CSV descrito em Visor/ALTURAS.md. Dependências: shapely 2, pyproj e pyshp.
"""
from collections import Counter
import csv
import json
import math
from pathlib import Path
import sys

from pyproj import Transformer
import shapefile
from shapely import STRtree, from_wkb, transform
from shapely.geometry import shape

def poligonos(caminho):
    with shapefile.Reader(caminho) as leitor:
        for registro in leitor.iterShapes():
            if not registro.points:
                continue
            g = shape(registro.__geo_interface__)
            for bloco in getattr(g, "geoms", [g]):
                if bloco.is_valid and bloco.area > 1:
                    yield bloco

def chave(g):
    return ",".join(str(math.floor(x * 10 + .5)) for x in g.bounds)

def assinatura_contorno(g):
    """Identidade geométrica usada por assinaturaContorno, em cena3d.html."""
    def anel(r):
        pontos = []
        for x, y, *_ in r.coords:
            p = f"{math.floor(x * 10 + .5)},{math.floor(y * 10 + .5)}"
            if not pontos or pontos[-1] != p:
                pontos.append(p)
        if len(pontos) > 1 and pontos[-1] == pontos[0]:
            pontos.pop()
        inicio = pontos.index(min(pontos))
        ordem = pontos[inicio:] + pontos[:inicio]
        return min(";".join(ordem), ";".join(ordem[:1] + ordem[:0:-1]))

    texto = "|".join([anel(g.exterior), *sorted(map(anel, g.interiors))])
    valor = 14695981039346656037
    for byte in texto.encode("ascii"):
        valor = ((valor ^ byte) * 1099511628211) & ((1 << 64) - 1)
    return f"{valor:016x}"

def estimar(cadastro, recorte):
    projetar = Transformer.from_crs(4326, 31984, always_xy=True).transform
    geometrias, alturas = [], []
    with open(recorte, encoding="utf-8") as dados:
        for item in csv.DictReader(dados):
            h = float(item["height"])
            if not 2.5 <= h <= 100 or not item["var"] or not 0 <= float(item["var"]) <= 9:
                continue
            bloco = transform(from_wkb(item["shape"]), projetar, interleaved=False)
            if bloco.is_valid and bloco.area > 1:
                geometrias.append(bloco)
                alturas.append(h)
    arvore = STRtree(geometrias)
    blocos = list(poligonos(cadastro))
    caixas = Counter(map(chave, blocos))
    candidatos = {}
    for bloco in blocos:
        k = chave(bloco)
        if caixas[k] != 1:
            continue
        itens = []
        for j in arvore.query(bloco):
            sat = geometrias[j]
            area = bloco.intersection(sat).area
            if area < .2 * bloco.area:
                continue
            iou = area / (bloco.area + sat.area - area)
            itens.append((iou, area / max(bloco.area, sat.area), j))
        itens.sort(reverse=True)
        if itens and itens[0][0] >= .50 and itens[0][1] >= .60 and (len(itens) == 1 or itens[1][0] < .25):
            candidatos[k] = itens[0][2]
    usos = Counter(candidatos.values())
    por_caixa = {chave(g): g for g in blocos if caixas[chave(g)] == 1}
    return {k: {"altura": round(alturas[j], 1), "contorno": assinatura_contorno(por_caixa[k])}
            for k, j in sorted(candidatos.items()) if usos[j] == 1}

if __name__ == "__main__":
    resultado = estimar(sys.argv[1], sys.argv[2])
    if not resultado:
        raise SystemExit("Não foram encontrados pares confiáveis.")
    Path(sys.argv[3]).write_text(json.dumps(resultado, indent=2) + "\n", encoding="utf-8")
    valores = [item["altura"] for item in resultado.values()]
    print(len(resultado), min(valores), max(valores))
