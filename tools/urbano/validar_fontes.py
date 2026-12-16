"""Confere o recorte municipal sem alterar o inventário ou acessar a rede."""

import argparse
import csv
import io
import json
import re
from collections import Counter
from pathlib import Path
from zipfile import ZipFile


BASE = Path(__file__).resolve().parent
MUNICIPIO = "3205069"
PUBLICAVEIS = {
    "id", "nome", "categoria", "bairro", "endereco", "longitude", "latitude",
    "fonte", "data", "licenca", "precisao", "aliases", "referencias", "levantamento",
    "verificacao", "grupo", "codigoCnefe", "codigoCnes", "dataCnes", "codigoInep",
    "situacaoInep2025", "codigoSimp", "compararCnefe",
}
CONTATO_OU_DOCUMENTO = re.compile(
    r"@|\b\d{3}\.\d{3}\.\d{3}-\d{2}\b|\(\d{2}\)\s*9?\d{4}[- ]?\d{4}\b|\b\d{11,14}\b"
)


def objeto_unico(pares):
    objeto = {}
    for chave, valor in pares:
        if chave in objeto:
            raise ValueError(f"Chave repetida no JSON: {chave}")
        objeto[chave] = valor
    return objeto


def ler(arquivo):
    return json.loads(arquivo.read_bytes(), object_pairs_hook=objeto_unico)


def exigir(condicao, detalhe):
    if not condicao:
        raise ValueError(detalhe)


def posicao(registro):
    return registro["longitude"], registro["latitude"]


def conferir_recorte(pois, equivalencias, osm):
    ids = {p["id"] for p in pois}
    exigir(len(ids) == len(pois), "Identificador repetido no inventário")
    contagem = Counter(str(f["id"]) for f in osm["feicoes"])
    for origem, destino in equivalencias.items():
        exigir(contagem[origem] == 1, f"OSM {origem} ausente ou ambíguo")
        exigir(destino in ids, f"Destino inexistente: {destino}")
    grupos = {}
    for p in pois:
        codigo = p["id"]
        exigir(set(p).issubset(PUBLICAVEIS), f"Revisar campos adicionais: {codigo}")
        exigir(not CONTATO_OU_DOCUMENTO.search(json.dumps(p)), f"Revisar dados pessoais: {codigo}")
        campos = ("nome", "categoria", "fonte", "data", "licenca", "precisao", "levantamento")
        exigir(all(p.get(c) for c in campos), f"Metadados incompletos: {codigo}")
        exigir("endereco" in p and "bairro" in p, f"Campos de endereço ausentes: {codigo}")
        x, y = posicao(p)
        if x is None or y is None:
            exigir(x is None and y is None and p.get("verificacao"), f"Pendência sem motivo: {codigo}")
        else:
            # Faixa de sanidade para detectar inversão de eixos ou CRS. O polígono
            # municipal é conferido na geração, com a base QGIS da estação.
            exigir(-41.3 < x < -41 and -20.5 < y < -20.2, f"Posição fora da região: {codigo}")
        if "grupo" in p:
            anterior = grupos.setdefault(p["grupo"], (x, y))
            exigir(anterior == (x, y), f"Grupo com pontos divergentes: {p['grupo']}")
    total = sum(p["longitude"] is not None for p in pois)
    print(f"{len(ids)} registros, {total} com ponto de referência, {len(ids)-total} sem posição.")
    print(f"{len(equivalencias)} equivalências de OSM para {len(set(equivalencias.values()))} registros.")


def conferir_cnefe(pois, arquivo):
    marcados = [p for p in pois if "codigoCnefe" in p]
    codigos = {p["codigoCnefe"] for p in marcados}
    encontrados = set()
    with ZipFile(arquivo) as z:
        with z.open(f"{MUNICIPIO}_VENDA_NOVA_DO_IMIGRANTE.csv") as origem:
            linhas = csv.DictReader(io.TextIOWrapper(origem, encoding="utf-8-sig"), delimiter=";")
            for a in linhas:
                chave = a["COD_UNICO_ENDERECO"]
                if (chave in codigos and a["COD_MUNICIPIO"] == MUNICIPIO
                        and a["COD_ESPECIE"] in {"2", "3", "4", "5", "6", "8"}
                        and a["NV_GEO_COORD"] == "1" and a["DSC_ESTABELECIMENTO"]):
                    encontrados.add((chave, float(a["LONGITUDE"]), float(a["LATITUDE"])))
    for p in marcados:
        exigir((p["codigoCnefe"], *posicao(p)) in encontrados, f"Rever CNEFE: {p['id']}")
    print(f"CNEFE confirmado para {len(marcados)} registros e {len(codigos)} endereços.")


def conferir_anp(pois, arquivo):
    locais = {p["codigoSimp"]: p for p in pois if "codigoSimp" in p}
    revendas = ler(arquivo)["data"]
    exigir({a["codigoSIMP"] for a in revendas} == set(locais), "Cadastro de revendas mudou")
    for a in revendas:
        p = locais[a["codigoSIMP"]]
        exigir(a["uf"] == "ES" and a["municipio"] == "VENDA NOVA DO IMIGRANTE", p["id"])
        xy = tuple(float(a[k]) if a[k] else None for k in ("longitude", "latitude"))
        exigir(xy == posicao(p), f"Rever a posição ANP: {p['id']}")
        if xy[0] is not None:
            exigir(a["srid"] == "4674", f"Rever SRC da ANP: {p['id']}")
    print(f"ANP confirmada para {len(locais)} revendas.")


def conferir_inep(pois, arquivo):
    registrados = {p["codigoInep"]: p["situacaoInep2025"] for p in pois if "codigoInep" in p}
    with arquivo.open("rb") as origem:
        # A tabela nacional de 2025 usa Windows-1252. Os campos lidos são numéricos.
        cabecalho = origem.readline().decode("latin1").strip().split(";")
        indices = [cabecalho.index(c) for c in ("CO_MUNICIPIO", "CO_ENTIDADE", "TP_SITUACAO_FUNCIONAMENTO")]
        escolas = {}
        for linha in origem:
            if b";3205069;" not in linha:
                continue
            colunas = next(csv.reader([linha.decode("latin1")], delimiter=";"))
            municipio, escola, situacao = (colunas[n] for n in indices)
            if municipio == MUNICIPIO:
                escolas[escola] = situacao
    exigir(escolas == registrados, "Revisar códigos e situação do Censo Escolar 2025")
    print(f"INEP confirmado para {len(escolas)} escolas.")


if __name__ == "__main__":
    argumentos = argparse.ArgumentParser(description=__doc__)
    argumentos.add_argument("--cnefe", type=Path, help="ZIP municipal do IBGE, CNEFE 2022")
    argumentos.add_argument("--anp", type=Path, help="Resposta JSON da API de combustíveis filtrada para VNI")
    argumentos.add_argument("--inep", type=Path, help="Tabela_Escola_2025_V2.csv do Censo Escolar")
    opcoes = argumentos.parse_args()
    registros = ler(BASE / "fontes-oficiais.json")
    conferir_recorte(registros, ler(BASE / "equivalencias.json"), ler(BASE / "osm-vni.json"))
    if opcoes.cnefe:
        conferir_cnefe(registros, opcoes.cnefe)
    if opcoes.anp:
        conferir_anp(registros, opcoes.anp)
    if opcoes.inep:
        conferir_inep(registros, opcoes.inep)
