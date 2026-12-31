"""Processa o acervo local: python pdfs_pesquisaveis.py PASTA EXE_OCR [--lote 50]."""
import argparse
import concurrent.futures
import hashlib
import json
import os
import subprocess
import tempfile
from pathlib import Path

import pymupdf as pdf


def chave(relativo):
    return hashlib.sha256(relativo.upper().encode()).hexdigest().upper()


def identidade(path):
    st = path.stat()
    return st.st_size, 621355968000000000 + st.st_mtime_ns // 100


def conteudo(path):
    with path.open("rb") as f:
        return hashlib.file_digest(f, "sha256").hexdigest().upper()


def processar(tarefa):
    origem, raiz, indice, motor = map(Path, tarefa)
    relativo = origem.relative_to(raiz).as_posix()
    destino = indice / (chave(relativo) + ".json")
    temporario = None
    try:
        antes = identidade(origem)
        sha = conteudo(origem)
        if destino.exists():
            anterior = json.loads(destino.read_text(encoding="utf8"))
            if anterior.get("CamadaVerificada") and anterior.get("Sha256") == sha and (anterior["Tamanho"], anterior["ModificadoUtc"]) == antes:
                return "indexado"
        paginas = {}
        pendentes = []
        textos = []
        with pdf.open(origem) as doc, tempfile.TemporaryDirectory() as work:
            if doc.needs_pass:
                raise ValueError("PDF protegido por senha")
            assinado = doc.get_sigflags() > 0
            for i, pg in enumerate(doc):
                texto = pg.get_text().strip()
                textos.append(texto)
                if texto:
                    continue
                if assinado:
                    pendentes.append(i + 1)
                    continue
                escala = min(2.6, 3000 / max(pg.rect.width, pg.rect.height))
                pix = pg.get_pixmap(matrix=pdf.Matrix(escala, escala), alpha=False)
                png = Path(work) / "pagina.png"
                pix.save(png)
                resposta = subprocess.run([str(motor), "--ocr"], input=str(png) + "\n", capture_output=True,
                                          encoding="utf8", timeout=120, check=True)
                palavras = json.loads(resposta.stdout)
                if not isinstance(palavras, list):
                    raise ValueError("Falha no OCR do Windows")
                if not palavras:
                    pendentes.append(i + 1)
                    continue
                shape = pg.new_shape()
                for palavra in palavras:
                    t = palavra["texto"]
                    largura = pdf.get_text_length(t, fontname="helv", fontsize=1)
                    if largura <= 0:
                        continue
                    tamanho = min(palavra["altura"] / escala, palavra["largura"] / (escala * largura))
                    if tamanho <= 0:
                        continue
                    ponto = pdf.Point(palavra["x"] / escala, (palavra["y"] + palavra["altura"]) / escala)
                    shape.insert_text(ponto * pg.derotation_matrix, t, fontsize=tamanho, render_mode=3, rotate=pg.rotation)
                shape.commit()
                paginas[i] = (pix.digest, escala, palavras)
            total = len(doc)
            if paginas:
                fd, nome = tempfile.mkstemp(dir=origem.parent, prefix=".pmvni-ocr-", suffix=".tmp")
                os.close(fd)
                temporario = Path(nome)
                doc.save(temporario, encryption=pdf.PDF_ENCRYPT_KEEP)
        if temporario:
            with pdf.open(temporario) as novo:
                if len(novo) != total:
                    raise ValueError("Quantidade de páginas divergente")
                for i, (digest, escala, palavras) in paginas.items():
                    pg = novo[i]
                    if pg.get_pixmap(matrix=pdf.Matrix(escala, escala), alpha=False).digest != digest:
                        raise ValueError("A aparência da página mudou")
                    textos[i] = pg.get_text().strip()
                    if not textos[i] or not any(p["texto"].casefold() in textos[i].casefold() for p in palavras):
                        raise ValueError("Camada de texto não confirmada")
            if identidade(origem) != antes or conteudo(origem) != sha:
                raise ValueError("Arquivo alterado durante a leitura")
            sha = conteudo(temporario)
            os.replace(temporario, origem)
        tamanho, data = identidade(origem)
        if conteudo(origem) != sha:
            raise ValueError("Arquivo alterado durante a leitura")
        entrada = dict(Relativo=relativo, Tamanho=tamanho, ModificadoUtc=data, Sha256=sha, Texto="\n".join(textos),
                       Incompleto=bool(pendentes), PaginasOcr=len(paginas), TotalPaginas=total,
                       PaginasSemTexto=pendentes, CamadaVerificada=True)
        temp = destino.with_suffix(f".{os.getpid()}.tmp")
        temp.write_text(json.dumps(entrada, ensure_ascii=False), encoding="utf8")
        os.replace(temp, destino)
        return "convertido" if paginas else ("sem_texto" if pendentes else "texto_existente")
    except Exception as exc:
        return {"arquivo": relativo, "erro": str(exc)}
    finally:
        if temporario:
            temporario.unlink(missing_ok=True)


def main():
    cli = argparse.ArgumentParser(description=__doc__)
    cli.add_argument("pasta", type=Path)
    cli.add_argument("motor", type=Path)
    cli.add_argument("--lote", type=int, default=50)
    args = cli.parse_args()
    pasta = args.pasta.resolve(strict=True)
    motor = args.motor.resolve(strict=True)
    indice = Path(os.environ["LOCALAPPDATA"]) / "PMVNI/IndiceAlfresco/v2" / chave(pasta.as_posix())
    indice.mkdir(parents=True, exist_ok=True)
    arquivos = sorted(pasta.rglob("*.pdf"))
    estado = {"total": len(arquivos), "processados": 0, "erros": []}
    resumo = indice.parent / "resumo.json"
    with concurrent.futures.ProcessPoolExecutor(max_workers=4) as pool:
        for inicio in range(0, len(arquivos), args.lote):
            lote = arquivos[inicio:inicio + args.lote]
            for retorno in pool.map(processar, ((p, pasta, indice, motor) for p in lote)):
                if isinstance(retorno, dict):
                    estado["erros"].append(retorno)
                else:
                    estado[retorno] = estado.get(retorno, 0) + 1
                estado["processados"] += 1
            tmp = resumo.with_suffix(".tmp")
            tmp.write_text(json.dumps(estado, ensure_ascii=False, indent=2), encoding="utf8")
            os.replace(tmp, resumo)
            print(f'{estado["processados"]}/{len(arquivos)}', flush=True)


if __name__ == "__main__":
    main()
