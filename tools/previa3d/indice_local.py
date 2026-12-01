"""Índice de pesquisa opcional da prévia local, gerado junto às fichas do computador."""
import argparse
import hashlib
import json
import re
import sqlite3
from collections import defaultdict
from pathlib import Path


def gerar(cadastro, lotes, destino):
    por_inscricao = defaultdict(list)
    for i, lote in enumerate(json.loads(lotes.read_bytes())):
        if lote and lote.get("r"):
            por_inscricao[re.sub(r"\D", "", lote["r"])].append(i)
    linhas = []
    documentos = defaultdict(list)
    with sqlite3.connect(cadastro.resolve().as_uri() + "?mode=ro", uri=True) as conexao:
        registros = conexao.execute("""
            select inscricao_municipal, inscricao_municipal_anterior, n_documento,
                   tipo_do_logradouro, logradouro, n_metrico, nome_do_contribuinte,
                   bairro, inscricao_reduzida, matricula, loteamento, complemento, cep
            from vw_cadastro_cruzamento where registro_vigente = 1
        """)
        for atual, anterior, doc, tipo, rua, numero, *campos in registros:
            indices = por_inscricao.get(re.sub(r"\D", "", str(atual))) or por_inscricao.get(re.sub(r"\D", "", str(anterior)))
            if not indices:
                continue
            endereco = " ".join(str(v) for v in (tipo, rua, numero) if v)
            linhas.append([indices, str(atual), endereco, " | ".join(str(v) for v in campos if v)])
            digitos = re.sub(r"\D", "", str(doc))
            if len(digitos) in (11, 14):
                chave = hashlib.sha256(digitos.encode()).hexdigest()
                documentos[chave].extend(indices)
    destino.write_text("window.indiceLocal=" + json.dumps([linhas, documentos], ensure_ascii=True, separators=(",", ":")) + ";", encoding="utf8")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    for arg in ("cadastro", "lotes", "destino"):
        parser.add_argument(arg, type=Path)
    gerar(**vars(parser.parse_args()))
