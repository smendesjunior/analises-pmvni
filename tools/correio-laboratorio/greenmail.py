"""Ensaio opcional com GreenMail no Windows Sandbox sem rede, separado da coleta."""

import argparse
import base64
import hashlib
import imaplib
import json
import os
from pathlib import Path
import secrets
import shutil
import ssl
import subprocess
import tempfile
import time
import zipfile

import psutil
from cryptography.hazmat.primitives import hashes, serialization
from cryptography.hazmat.primitives.serialization import pkcs12

from mensagens import CONTAS, SENHA, analisar, pdf
from servidor import HOST, certificado, gravar_json


def conferir(ok, motivo):
    if not ok:
        raise RuntimeError(motivo)


def sha(arquivo):
    with arquivo.open("rb") as f:
        return hashlib.file_digest(f, "sha256").hexdigest()


def verificar(contexto):
    # Outra implementação de IMAP e outra conexão, após sair o cliente .NET.
    caixas = []
    for conta in CONTAS:
        with imaplib.IMAP4_SSL(HOST, 3993, ssl_context=contexto, timeout=15) as imap:
            imap.login(conta, SENHA)
            for pasta in ("Sent", "INBOX"):
                _, quantidade = imap.select(pasta, readonly=True)
                conferir(quantidade == [b"1"], "Mensagem ausente ou duplicada em " + pasta)
                _, resultado = imap.uid("search", None, "ALL")
                uid, = resultado[0].split()
                _, conteudos = imap.uid("fetch", uid, "(UID FLAGS BODY.PEEK[])")
                dados, = (r for r in conteudos if isinstance(r, tuple))
                mensagem = analisar(dados[1])
                primeiro = (pasta == "Sent") == (conta == CONTAS[0])
                esperado = "parecer" if primeiro else "retorno"
                conferir(mensagem["Message-ID"] == f"<{esperado}@laboratorio.invalid>", "ID divergente.")
                if primeiro:
                    anexo, = mensagem.iter_attachments()
                    conferir(anexo.get_payload(decode=True) == pdf(), "Anexo divergente na releitura.")
                else:
                    conferir(mensagem["In-Reply-To"] == "<parecer@laboratorio.invalid>", "Resposta sem referência.")
                marcas = sorted(m.decode("ascii") for m in imaplib.ParseFlags(dados[0]))
                if primeiro and pasta == "INBOX":
                    conferir({r"\Seen", r"\Flagged"}.issubset(marcas), "As marcas não persistiram.")
                caixas.append({"conta": conta.split("@")[0], "pasta": pasta, "uid": int(uid),
                               "mensagem": esperado, "quantidade": 1, "marcas": marcas})
            if conta == CONTAS[0]:
                _, quantidade = imap.select("Referencias", readonly=True)
                conferir(quantidade == [b"9"], "A série não persistiu com nove mensagens.")
                _, resultado = imap.uid("search", None, "ALL")
                for i, uid in enumerate(resultado[0].split(), start=1):
                    _, dados = imap.uid("fetch", uid, "(BODY.PEEK[HEADER])")
                    cabecalho = analisar(next(r[1] for r in dados if isinstance(r, tuple)))
                    conferir(cabecalho["Message-ID"] == f"<serie{i}@laboratorio.invalid>", "ID do ramo divergente.")
                    if i in (7, 8):
                        conferir(cabecalho["References"] is None and
                                 cabecalho["In-Reply-To"] == f"<serie{i - 1}@laboratorio.invalid>",
                                 "Referências incompletas não foram preservadas.")
    return caixas


def diagnosticar_anexo(contexto):
    # Restrito ao PDF sintético em Bia. Registra metadados e tamanhos, nunca o corpo.
    with imaplib.IMAP4_SSL(HOST, 3993, ssl_context=contexto, timeout=15) as imap:
        imap.login(CONTAS[1], SENHA)
        _, quantidade = imap.select("INBOX", readonly=True)
        if quantidade != [b"1"]:
            return {}
        _, itens = imap.uid("search", None, "ALL")
        uid, = itens[0].split()
        _, estrutura = imap.uid("fetch", uid, "(UID RFC822.SIZE BODYSTRUCTURE)")
        info = {"estrutura": estrutura[0].decode("ascii", "replace")}
        for parte in ("2", "2.MIME", ""):
            extras = ["<842.1>"] if parte == "2" else ["<0.142>"] if parte == "2.MIME" else []
            for parcial in ("", "<0.262144>", *extras):
                consulta = f"BODY.PEEK[{parte}]{parcial}"
                try:
                    _, conteudos = imap.uid("fetch", uid, "(" + consulta + ")")
                except imaplib.IMAP4.error as erro:
                    info[consulta] = type(erro).__name__
                    continue
                dados = next((r for r in conteudos if isinstance(r, tuple)), None)
                if dados is None:
                    info[consulta] = {"nil": any(r and b"NIL" in r for r in conteudos)}
                    continue
                bruto = dados[1]
                info[consulta] = {"bytes": len(bruto), "crlfFinal": bruto.endswith(b"\r\n"),
                                  "linhas": bruto.count(b"\r\n"), "terminador": bruto.endswith(b"\r\n\r\n")}
                if parte == "2":
                    info[consulta]["pdfIntegro"] = base64.b64decode(bruto) == pdf()
        return info


def aguardar(processo):
    java = psutil.Process(processo.pid)
    for _ in range(150):
        conferir(processo.poll() is None, "O GreenMail encerrou durante a inicialização.")
        portas = {(s.laddr.ip, s.laddr.port) for s in java.net_connections("tcp") if s.status == "LISTEN"}
        if portas == {(HOST, 3993), (HOST, 3465)}:
            return
        time.sleep(.2)
    raise TimeoutError("O GreenMail não escutou apenas as duas portas TLS de loopback.")


def executar(rodada, origem):
    conferir(os.environ.get("USERNAME", "").lower() == "wdagutilityaccount" and
             not any(s.isup and "loopback" not in n.lower() for n, s in psutil.net_if_stats().items()),
             "Exige Windows Sandbox com rede desativada.")
    saida = Path("C:/Saida") / rodada
    saida.mkdir()
    jar = origem / "greenmail.jar"
    jre = origem / "jre.zip"
    cliente = origem / "cliente" / "Pmvni.Correio.Testes.exe"
    conferir(sha(jar) == "8f019f365616fd530a0ca68460a29bd65df646301f89ac4b762981813f0d1387",
             "Versão de GreenMail incorreta.")
    conferir(sha(jre) == "e15ee1e54a5a3b38027a09cedfa87bc3348d7dd3ce50866dd3d9671d7fffc6c1",
             "JRE de teste incorreto.")
    with tempfile.TemporaryDirectory(prefix="GreenMail-") as pasta:
        raiz = Path(pasta)
        (raiz / "marcador-laboratorio").touch()
        (raiz / "parecer.pdf").write_bytes(pdf())
        with zipfile.ZipFile(jre) as pacote:
            pacote.extractall(raiz)
        java, = raiz.glob("*/bin/java.exe")
        chave, cert = certificado()
        pin = cert.fingerprint(hashes.SHA256()).hex()
        contexto = ssl.create_default_context(cadata=cert.public_bytes(serialization.Encoding.PEM).decode("ascii"))
        senha = secrets.token_hex(16)
        p12 = raiz / "lab.p12"
        p12.write_bytes(pkcs12.serialize_key_and_certificates(b"servidor", chave, cert, None,
                        serialization.BestAvailableEncryption(senha.encode("ascii"))))
        usuarios = ",".join(c.replace("@", ":" + SENHA + "@") for c in CONTAS)
        args = [str(java), "-Xmx128m", "-Djava.net.preferIPv4Stack=true",
                f"-Dgreenmail.imaps.hostname={HOST}", "-Dgreenmail.imaps.port=3993",
                f"-Dgreenmail.smtps.hostname={HOST}", "-Dgreenmail.smtps.port=3465",
                "-Dgreenmail.users.login=email", f"-Dgreenmail.users={usuarios}",
                f"-Dgreenmail.tls.keystore.file={p12}", f"-Dgreenmail.tls.keystore.password={senha}",
                "-jar", str(jar)]
        with (raiz / "greenmail.log").open("xb") as log:
            processo = subprocess.Popen(args, cwd=raiz, stdout=log, stderr=subprocess.STDOUT,
                                       creationflags=subprocess.CREATE_NO_WINDOW)
            try:
                aguardar(processo)
                execucao = subprocess.run([str(cliente), pin], cwd=raiz, timeout=200, capture_output=True,
                                          creationflags=subprocess.CREATE_NO_WINDOW)
                if execucao.returncode:
                    erro = execucao.stderr.decode("utf-8", "replace").replace(SENHA, "[omitido]").replace(pin, "[omitido]")
                    gravar_json(saida / "cliente-falha.json", {"codigo": execucao.returncode, "erro": erro[:4500]})
                    try:
                        gravar_json(saida / "diagnostico.json", diagnosticar_anexo(contexto))
                    except Exception as falha:
                        print("Não foi possível reler o anexo.", type(falha).__name__)
                    raise RuntimeError(f"Falha do cliente .NET {execucao.returncode}. {erro[:4500]}")
                releitura = verificar(contexto)
                resumo = json.loads((raiz / "transporte.json").read_text(encoding="utf-8"))
                auditoria = {"servidor": "GreenMail 2.1.18", "java": "Temurin JRE 21.0.13.1+2",
                             "jarSha256": sha(jar), "jreSha256": sha(jre), "clienteSha256": sha(cliente),
                             "bibliotecaSha256": sha(cliente.with_name("Pmvni.Correio.dll")),
                             "transporte": resumo, "releituraImaplib": releitura}
                shutil.copyfile(raiz / "historico.pdf", saida / "historico.pdf")
            except BaseException:
                log.flush()
                ultimas = (raiz / "greenmail.log").read_text(encoding="utf-8", errors="replace").splitlines()[-20:]
                for linha in ultimas:
                    print(linha.replace(senha, "[omitido]").replace(SENHA, "[omitido]"))
                raise
            finally:
                if processo.poll() is None:
                    processo.terminate()
                    processo.wait(timeout=15)
        gravar_json(saida / "greenmail.json", auditoria)


if __name__ == "__main__":
    cli = argparse.ArgumentParser(description=__doc__)
    cli.add_argument("--rodada", default="greenmail")
    cli.add_argument("--pacote", default="greenmail")
    args = cli.parse_args()
    if not all(t.replace("-", "").isalnum() for t in (args.rodada, args.pacote)):
        cli.error("Use somente letras, números e hífens.")
    executar(args.rodada, Path("C:/Lab") / args.pacote)
