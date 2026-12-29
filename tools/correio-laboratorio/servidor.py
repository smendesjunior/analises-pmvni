"""Servidor descartável IMAP/SMTP, exclusivamente em 127.0.0.1.

Fala o subconjunto do protocolo exercitado pelos clientes de laboratório. Não é
uma implementação de referência. Sem encaminhamento, serviço, HTTP ou acesso a
caixas externas. As mensagens desaparecem ao encerrar o processo.
"""

import argparse
import base64
import collections
import contextlib
import datetime as dt
import email.policy
from email.parser import BytesParser
import errno
import ipaddress
import json
import os
import re
import select
import socket
import socketserver
import ssl
import tempfile
import threading
import time
from pathlib import Path

from cryptography import x509
from cryptography.hazmat.primitives import hashes, serialization
from cryptography.hazmat.primitives.asymmetric import ec
from cryptography.x509.oid import NameOID

from mensagens import CONTAS, ESPECIAIS, SENHA, MOMENTO, Pasta, acervo, carta, analisar, padrao_png, pdf
from protocolo import aspas, fetch, pesquisar, selecionados, tokens

HOST = "127.0.0.1"
MAXIMO = 32 * 1024 * 1024
BANDEIRAS = r"\Answered \Flagged \Deleted \Seen \Draft keyword-legada"


def certificado():
    chave = ec.generate_private_key(ec.SECP256R1())
    agora = dt.datetime.now(dt.timezone.utc)
    nome = x509.Name([x509.NameAttribute(NameOID.COMMON_NAME, "laboratorio.invalid")])
    cert = (x509.CertificateBuilder().subject_name(nome).issuer_name(nome)
            .public_key(chave.public_key()).serial_number(x509.random_serial_number())
            .not_valid_before(agora - dt.timedelta(minutes=5))
            .not_valid_after(agora + dt.timedelta(days=2))
            .add_extension(x509.SubjectAlternativeName(
                [x509.IPAddress(ipaddress.ip_address(HOST))]), critical=False)
            .add_extension(x509.BasicConstraints(ca=False, path_length=None), critical=True)
            .sign(chave, hashes.SHA256()))
    return chave, cert


def _arquivo(operacao):
    # Windows pode devolver ACCESS_DENIED durante replace e SHARING_VIOLATION ou
    # LOCK_VIOLATION durante leitura/exclusão. Repetir apenas a primitiva de I/O.
    for tentativa in range(41):
        try:
            return operacao()
        except OSError as erro:
            codigo = getattr(erro, "winerror", None)
            # open/read do runtime C podem traduzir o bloqueio em EACCES sem winerror.
            acesso = os.name == "nt" and codigo is None and erro.errno == errno.EACCES
            if tentativa == 40 or (not acesso and codigo not in (5, 32, 33)):
                raise
            time.sleep(.025)


def tls(diretorio):
    chave, cert = certificado()
    privado, publico = diretorio / "chave.pem", diretorio / "cert.pem"
    contexto = ssl.SSLContext(ssl.PROTOCOL_TLS_SERVER)
    contexto.minimum_version = ssl.TLSVersion.TLSv1_2
    try:
        privado.write_bytes(chave.private_bytes(serialization.Encoding.PEM,
                                                serialization.PrivateFormat.PKCS8,
                                                serialization.NoEncryption()))
        publico.write_bytes(cert.public_bytes(serialization.Encoding.PEM))
        contexto.load_cert_chain(publico, privado)
    finally:
        _arquivo(lambda: privado.unlink(missing_ok=True))
    return contexto, cert.fingerprint(hashes.SHA256()).hex().upper(), str(publico)


def gravar_json(caminho, dados):
    tmp = caminho.with_suffix(".parcial")
    texto = json.dumps(dados, ensure_ascii=False, indent=2)
    _arquivo(lambda: tmp.write_text(texto, encoding="utf-8"))
    _arquivo(lambda: tmp.replace(caminho))


def processar_controle(lab, controle, estatisticas):
    try:
        ordem = json.loads(_arquivo(lambda: controle.read_text(encoding="utf-8-sig")))
        lab.controlar(ordem)
    except (ValueError, KeyError, TypeError):
        lab.estatisticas["ordensInvalidas"] += 1
    # O desaparecimento do pedido confirma a publicação. Não repetir a ação
    # se a gravação ou a remoção sofrer um bloqueio depois de aplicá-la.
    gravar_json(estatisticas, dict(lab.estatisticas))
    _arquivo(controle.unlink)


class Laboratorio:
    def __init__(self, tamanho, minimo=False, gmail=False, legado=False, incremental=False, visual=False, espacos=False,
                 previas=False):
        self.contas = {c: acervo(c, min(tamanho, 160) if i else tamanho, grande=(i == 0), visual=visual)
                       for i, c in enumerate(CONTAS)}
        self.visual = visual
        self.espacos = espacos
        self.previas = previas
        self.previas_pesquisa = {}
        self.delimitador = "." if espacos else "/"
        self.prefixo = "INBOX." if espacos else ""
        if espacos:
            for pastas in self.contas.values():
                for nome in list(pastas):
                    if nome != "INBOX":
                        pastas[self.prefixo + nome] = pastas.pop(nome)
                # Atribuir SPECIAL-USE também nas árvores alheias para testar
                # que nunca assumem a função de Enviados, Rascunhos ou Lixeira.
                for i, nome in enumerate(("Equipes.Projetos", "Equipes.Sent", "Equipes.Drafts", "Equipes.Trash",
                                          "Coletivos.Decisoes", "Coletivos.Sent", "Coletivos.Drafts", "Coletivos.Trash")):
                    pastas[nome] = Pasta(810 + i)
        self.minimo, self.gmail, self.legado = minimo, gmail, legado
        self.incremental = incremental
        self.estatisticas = collections.Counter()
        self.lock = threading.RLock()
        self.sessoes = set()
        self.falhar_copia = set()
        self.falhar_rascunho = set()
        self.omitir_envelope = set()
        self.falhas_reorganizacao = {}
        self.alterar_responsavel = set()
        self.colisao_enviados = {}
        self.sem_prefixo = set()
        self.busca_limitada = {}
        self.restritas = set()
        self.parar = threading.Event()
        self.geracao = 0
        self.medir_busca = False
        self.busca_livre = threading.Event()
        self.busca_livre.set()
        self.texto_livre = threading.Event()
        self.texto_livre.set()
        self.offline = 0

    def conversa_pesquisa(self, conta):
        # A prévia inclui a citação longa. Ao carregar o corpo, o texto curto
        # deixa a largura de cada balão por conta dos três anexos.
        self.previas = True
        imagem = padrao_png()
        for enviada in (True, False):
            data = MOMENTO + dt.timedelta(days=1 if enviada else 2)
            titulo = "Processo 99001/2026 - Parecer Romério"
            texto = ("Bom dia! Seguem os ajustes solicitados.\nAtenciosamente,\n\n"
                     "Em qui., 3 de dez. de 2026, Equipe escreveu:\n> " + "Projeto em análise. " * 25)
            dados = carta(conta, "projeto" if enviada else "revisao", titulo if enviada else "Re: " + titulo,
                          texto, quando=data, resposta="" if enviada else "projeto", enviada=enviada,
                          nome="Ana Ribeiro" if enviada else "Romério Lima", anexo="imagem", miniatura=imagem)
            msg = BytesParser(policy=email.policy.SMTP).parsebytes(dados)
            for nome, kb in (("parecer.pdf", 331), ("relatorio.pdf", 562)):
                # Um comentário antes do trailer mantém as referências do PDF válidas.
                arquivo = pdf().replace(b"trailer", b"%" + b" " * (kb * 1024) + b"\ntrailer")
                msg.add_attachment(arquivo, maintype="application", subtype="pdf", filename=nome)
            item = self.contas[conta]["Sent" if enviada else "INBOX"].receber(
                msg.as_bytes(), data=data, labels=["equipeA"])
            self.previas_pesquisa[id(item)] = texto[:180].encode("utf-8")

    def controlar(self, ordem):
        acao = ordem["acao"]
        if acao == "estatisticas":
            # Somente uma barreira para publicar os contadores, sem mudar a caixa.
            return
        conta = ordem.get("conta", CONTAS[0])
        pasta = self.contas[conta][ordem.get("pasta", "INBOX")]
        with self.lock:
            if acao == "receber":
                num = pasta.proximo
                data = MOMENTO + dt.timedelta(minutes=num)
                pasta.receber(carta(conta, f"retorno-{num}", "Re: Processo 3210/2026 - Parecer",
                                    "Recebido no laboratório.", resposta="parecer", quando=data),
                              data=data)
            elif acao == "receber-aviso":
                # Cabeçalhos MIME com acentos, marcação e entidade HTML. O corpo
                # de teste não deve ser incluído na notificação.
                pasta.receber(carta(conta, f"aviso-{pasta.proximo}",
                                    "<b>Revisão</b> &amp; análise<script>erro()</script>",
                                    "Corpo reservado.", nome="Bia São José", anexo="html"))
            elif acao == "alterar-responsavel":
                self.alterar_responsavel.add(id(pasta))
            elif acao == "colisao-em-enviados":
                self.colisao_enviados[conta] = 2
            elif acao == "uidvalidity":
                pasta.validade += 1
                self.desconectar()
            elif acao == "cair":
                self.offline = time.monotonic() + max(0, min(120, int(ordem.get("segundos", 0))))
                self.desconectar()
            elif acao == "falhar-copia":
                self.falhar_copia.add(conta)
            elif acao == "falhar-rascunho":
                self.falhar_rascunho.add(conta)
            elif acao == "omitir-envelope":
                self.omitir_envelope.add(id(pasta))
            elif acao in ("omitir-copyuid", "perder-etiquetas", "cair-apos-move", "receber-no-status",
                          "trocar-no-status", "ignorar-delete", "copiar-sem-mover",
                          "receber-no-rename", "recriar-no-rename", "cair-apos-rename", "trocar-no-rename"):
                self.falhas_reorganizacao[id(pasta)] = acao
            elif acao == "sem-prefixo":
                self.sem_prefixo.add(conta)
            elif acao in ("sem-ou", "sem-grupo", "sem-acesso-busca"):
                self.busca_limitada[conta] = acao
            elif acao == "restringir":
                self.restritas.add(id(pasta))
            elif acao == "liberar":
                self.restritas.discard(id(pasta))
            elif acao == "medir-busca":
                self.medir_busca = True
            elif acao == "pausar-busca":
                self.busca_livre.clear()
            elif acao == "retomar-busca":
                self.busca_livre.set()
            elif acao == "conversa-pesquisa":
                self.conversa_pesquisa(conta)
            elif acao == "pausar-texto":
                self.texto_livre.clear()
            elif acao == "retomar-texto":
                self.texto_livre.set()
            elif acao == "parar":
                self.busca_livre.set()
                self.texto_livre.set()
                self.parar.set()
            else:
                raise ValueError("acao desconhecida")
            self.estatisticas["controlado"] += 1

    def desconectar(self):
        for sessao in tuple(self.sessoes):
            with contextlib.suppress(OSError):
                sessao.shutdown(socket.SHUT_RDWR)


class Servidor(socketserver.ThreadingTCPServer):
    daemon_threads = True

    def __init__(self, classe, lab, contexto, preauth=None):
        self.lab, self.contexto, self.preauth = lab, contexto, preauth
        super().__init__((HOST, 0), classe)

    def finish_request(self, request, client_address):
        if time.monotonic() < self.lab.offline:
            return
        request.settimeout(30)
        try:
            with self.contexto.wrap_socket(request, server_side=True) as sessao:
                with self.lab.lock:
                    self.lab.sessoes.add(sessao)
                try:
                    sessao.settimeout(1800)
                    super().finish_request(sessao, client_address)
                finally:
                    with self.lab.lock:
                        self.lab.sessoes.discard(sessao)
        except (OSError, EOFError):
            pass

    def handle_error(self, request, client_address):
        self.lab.estatisticas["erros"] += 1
        super().handle_error(request, client_address)


class Sessao(socketserver.StreamRequestHandler):
    def linha(self):
        dados = self.rfile.readline(65538)
        if not dados or len(dados) > 65536:
            raise EOFError()
        return dados.rstrip(b"\r\n")

    def enviar(self, texto):
        self.wfile.write((texto.encode("utf-8") if isinstance(texto, str) else texto) + b"\r\n")

    def autenticar(self, partes, inicio):
        if len(partes) < 2:
            self.enviar(inicio)
        valor = partes[1].encode() if len(partes) > 1 else self.linha()
        try:
            _, conta, senha = base64.b64decode(valor, validate=True).decode().split("\0")
            return conta if conta in CONTAS and senha == SENHA else None
        except (ValueError, UnicodeError):
            return None


class Smtp(Sessao):
    def handle(self):
        lab = self.server.lab
        self.enviar("220 laboratorio.invalid ESMTP")
        conta = None
        origem = False
        destinos = set()
        while True:
            linha = self.linha().decode("utf-8", "replace")
            comando, _, args = linha.partition(" ")
            op = comando.upper()
            if op in ("HELO", "EHLO"):
                self.enviar(f"250-laboratorio.invalid\r\n250-SIZE {MAXIMO}\r\n250-AUTH PLAIN\r\n250 8BITMIME")
            elif op == "AUTH" and args.upper().startswith("PLAIN"):
                conta = self.autenticar(args.split(), "334 ")
                self.enviar("235 2.7.0 OK" if conta else "535 5.7.8 Recusado")
            elif op == "QUIT":
                self.enviar("221 2.0.0 Fim")
                return
            elif op in ("RSET", "NOOP"):
                if op == "RSET":
                    origem, destinos = False, set()
                self.enviar("250 2.0.0 OK")
            elif not conta:
                self.enviar("530 5.7.0 Autenticacao necessaria")
            elif op in ("MAIL", "RCPT"):
                endereco = re.search(r"<([^<>]+)>", args)
                email = endereco[1].lower() if endereco else ""
                if not email.endswith(".invalid") or email == "recusado@laboratorio.invalid":
                    self.enviar("550 5.1.1 Destino de teste recusado")
                elif op == "MAIL":
                    origem, destinos = True, set()
                    self.enviar("250 2.1.0 OK")
                elif origem:
                    destinos.add(email)
                    self.enviar("250 2.1.5 OK")
                else:
                    self.enviar("503 5.5.1 MAIL necessario")
            elif op == "DATA" and destinos:
                self.enviar("354 Encerre com ponto")
                conteudo = bytearray()
                while True:
                    parte = self.linha()
                    if parte == b".":
                        break
                    conteudo += parte.removeprefix(b".") + b"\r\n"
                    if len(conteudo) > MAXIMO:
                        self.enviar("552 5.3.4 Limite excedido")
                        return
                dados = bytes(conteudo)
                mensagem = analisar(dados)
                with lab.lock:
                    lab.estatisticas["submissoes"] += 1
                    if "Bcc" in mensagem:
                        lab.estatisticas["ccoVisivel"] += 1
                    for destino in destinos & set(CONTAS):
                        lab.contas[destino]["INBOX"].receber(dados)
                    if lab.gmail:
                        lab.contas[conta]["Sent"].receber(dados, [r"\Seen"])
                if "INDEFINIDO" in str(mensagem["Subject"]).upper():
                    return
                self.enviar("250 2.0.0 Aceito no laboratorio")
                origem, destinos = False, set()
            else:
                self.enviar("503 5.5.1 Sequencia invalida")


class Imap(Sessao):
    def previa(self, item):
        # RFC 8970. O servidor pode não dispor da prévia de certas mensagens.
        # Uma resposta curta com UTF-8 testa o literal sem buscar partes MIME.
        self.lab.estatisticas["preview"] += 1
        if id(item) in self.lab.previas_pesquisa:
            texto = self.lab.previas_pesquisa[id(item)]
        elif item.uid % 7 == 0:
            self.lab.estatisticas["previewNulos"] += 1
            return b"PREVIEW NIL"
        else:
            texto = f"Prévia do laboratório · UID {item.uid}".encode("utf-8")
        self.lab.estatisticas["previewBytes"] += len(texto)
        return b"PREVIEW {" + str(len(texto)).encode("ascii") + b"}\r\n" + texto

    def handle(self):
        self.lab = self.server.lab
        self.conta = self.server.preauth
        self.pasta, self.contagem = None, 0
        self.leitura = True
        self.qresync = False
        self.caps = "IMAP4rev1"
        if not self.lab.minimo:
            self.caps += " AUTH=PLAIN SASL-IR IDLE NAMESPACE UIDPLUS MOVE SPECIAL-USE UNSELECT"
            if self.lab.espacos:
                self.caps = self.caps.replace(" MOVE ", " ")
            if self.lab.gmail:
                self.caps += " X-GM-EXT-1"
            if self.lab.previas:
                self.caps += " PREVIEW"
            if self.lab.incremental:
                self.caps += f" ENABLE CONDSTORE QRESYNC ESEARCH APPENDLIMIT={MAXIMO}"
        self.enviar(f"* {'PREAUTH' if self.conta else 'OK'} [CAPABILITY {self.caps}] laboratorio")
        while True:
            literal = None
            bruto = self.linha()
            bytes_busca = len(bruto) + 2
            linha = bruto.decode("utf-8", "replace")
            while tamanho := re.search(r"\{(\d+)(\+)?\}$", linha):
                quantidade = int(tamanho[1])
                if quantidade > MAXIMO:
                    self.enviar("* BYE limite de bytes")
                    return
                if not tamanho[2]:
                    self.enviar("+ pronto")
                literal = self.rfile.read(quantidade)
                bruto = self.linha()
                bytes_busca += len(literal) + len(bruto) + 2
                extra = bruto.decode("utf-8", "replace")
                if " APPEND " in linha.upper():
                    linha = linha[:tamanho.start()]
                    break
                linha = linha[:tamanho.start()] + aspas(literal.decode("utf-8", "replace")) + extra
            partes = list(tokens(linha))
            if self.lab.medir_busca and "SEARCH" in partes[:3]:
                self.lab.estatisticas["maiorBusca"] = max(
                    self.lab.estatisticas["maiorBusca"], bytes_busca)
            if len(partes) < 2:
                self.enviar("* BAD comando incompleto")
                continue
            tag, op, *args = partes
            self.tag = tag
            uid = op.upper() == "UID"
            if uid and args:
                op = args.pop(0)
            op = op.upper()
            self.lab.estatisticas[op if op in (
                "LOGIN", "AUTHENTICATE", "LIST", "LSUB", "SELECT", "EXAMINE", "FETCH", "STORE", "COPY",
                "MOVE", "SEARCH", "IDLE", "APPEND", "NOOP", "STATUS", "EXPUNGE", "DELETE", "RENAME",
                "SUBSCRIBE", "UNSUBSCRIBE", "LOGOUT") else "outros"] += 1
            try:
                if op == "LOGOUT":
                    self.enviar("* BYE Fim")
                    self.enviar(tag + " OK LOGOUT")
                    return
                if op == "IDLE" and self.conta and not self.lab.minimo:
                    self.ocioso()
                    resultado = "OK IDLE"
                elif op == "AUTHENTICATE" and args[0].upper() == "PLAIN":
                    self.conta = self.autenticar(args, "+ ")
                    resultado = self.logado()
                else:
                    # Na conversa com prévias, só prenda a conferência por
                    # referências. O monitor de não lidas usa SEARCH COUNT
                    # na conexão dos anexos e precisa continuar respondendo.
                    if op == "SEARCH" and not self.lab.busca_livre.is_set() and (
                            not self.lab.previas_pesquisa or "HEADER" in args):
                        if self.lab.previas_pesquisa:
                            self.lab.estatisticas["historicoRetido"] += 1
                        if not self.lab.busca_livre.wait(30):
                            self.enviar(tag + " NO Tempo de teste esgotado")
                            continue
                    if op == "SEARCH" and "TEXT" in args and not self.lab.texto_livre.is_set():
                        self.lab.estatisticas["textoRetido"] += 1
                        if not self.lab.texto_livre.wait(30):
                            self.enviar(tag + " NO Tempo de teste esgotado")
                            continue
                    if op == "FETCH" and self.lab.previas_pesquisa and any(
                            k.startswith(("BODY.PEEK[1]", "BODY[1]")) for k in args):
                        # Dê tempo para o primeiro layout da prévia antes do corpo.
                        time.sleep(.25)
                    with self.lab.lock:
                        resultado = self.comando(op, args, literal, uid)
                self.enviar(f"{tag} {resultado}")
            except (KeyError, ValueError, IndexError, TypeError) as erro:
                self.lab.estatisticas["incompativeis"] += 1
                self.enviar(f"{tag} BAD comando invalido {type(erro).__name__}")

    def logado(self):
        return f"OK [CAPABILITY {self.caps}] Login" if self.conta else "NO [AUTHENTICATIONFAILED] Login"

    def notificar(self):
        if self.pasta is None:
            return
        if self.contagem != len(self.pasta.itens):
            self.contagem = len(self.pasta.itens)
            self.enviar(f"* {self.contagem} EXISTS")
        if self.lab.incremental and self.versao_vista != self.pasta.versao:
            # O segundo cliente só precisa receber as mudanças em mensagens
            # já existentes. As novas continuam seguindo o fluxo de EXISTS.
            for n, m in enumerate(self.pasta.itens, 1):
                if m.modseq <= self.versao_vista or m.uid >= self.proximo_antes:
                    continue
                partes = [fetch(m, "FLAGS", self.lab.estatisticas, self.leitura)]
                if self.lab.gmail:
                    partes.append(fetch(m, "X-GM-LABELS", self.lab.estatisticas, self.leitura))
                self.enviar(f"* {n} FETCH (UID {m.uid} MODSEQ ({m.modseq}) ".encode() +
                            b" ".join(partes) + b")")
                self.lab.estatisticas["alteracoesNotificadas"] += 1
            self.versao_vista = self.pasta.versao
            self.proximo_antes = self.pasta.proximo

    def ocioso(self):
        self.enviar("+ aguardando")
        while True:
            with self.lab.lock:
                self.notificar()
            if self.request.pending() or select.select([self.request], [], [], .15)[0]:
                if self.linha().upper() != b"DONE":
                    raise ValueError("esperado DONE")
                return

    def desaparecidos(self, desde, conjunto):
        uids = []
        for uid, versao in self.pasta.removidos.items():
            if versao <= desde:
                continue
            for trecho in conjunto.split(","):
                extremos = [self.pasta.proximo - 1 if x == "*" else int(x) for x in trecho.split(":")]
                if min(extremos) <= uid <= max(extremos):
                    uids.append(str(uid))
                    break
        if uids:
            self.enviar("* VANISHED (EARLIER) " + ",".join(uids))

    def sincronizar(self, dados):
        inicio = dados.index("QRESYNC") + 2
        validade, desde = int(dados[inicio]), int(dados[inicio+1])
        if validade != self.pasta.validade or desde >= self.pasta.versao:
            return
        conhecidos = dados[inicio+2]
        if conhecidos in ("(", ")"):
            conhecidos = "1:*"
        self.desaparecidos(desde, conhecidos)
        for n, m in selecionados(self.pasta.itens, conhecidos, True):
            if m.modseq > desde:
                flags = fetch(m, "FLAGS", self.lab.estatisticas, self.leitura)
                self.enviar(f"* {n} FETCH (UID {m.uid} MODSEQ ({m.modseq}) ".encode() + flags + b")")

    def pesquisar_mensagens(self, args, uid):
        retorno = None
        if args[0].upper() == "RETURN" and self.lab.incremental:
            fim = args.index(")")
            retorno = [x.upper() for x in args[2:fim]] or ["ALL"]
            args = args[fim+1:]
        if self.conta in self.lab.sem_prefixo and any(a.startswith("<") and not a.endswith(">") for a in args):
            self.lab.estatisticas["prefixosRecusados"] += 1
            lista = []
        else:
            lista = pesquisar(self.pasta, args)
        valores = [m.uid if uid else n for n, m in lista]
        if retorno is None:
            self.enviar("* SEARCH" + "".join(" " + str(n) for n in valores))
            return
        resposta = [f"* ESEARCH (TAG {aspas(self.tag)})"]
        if uid:
            resposta.append("UID")
        for item in retorno:
            if item == "COUNT":
                resposta.append(f"COUNT {len(valores)}")
            elif valores and item in ("MIN", "MAX"):
                resposta.append(f"{item} {min(valores) if item == 'MIN' else max(valores)}")
            elif valores and item == "ALL":
                resposta.append("ALL " + ",".join(map(str, valores)))
        self.enviar(" ".join(resposta))

    def comando(self, op, args, literal, uid):
        if op == "CAPABILITY":
            self.enviar("* CAPABILITY " + self.caps)
            return "OK CAPABILITY"
        if op == "NOOP":
            self.notificar()
            return "OK NOOP"
        if op == "LOGIN":
            self.conta = args[0] if args[0] in CONTAS and args[1] == SENHA else None
            return self.logado()
        if not self.conta:
            return "NO Autentique"
        pastas = self.lab.contas[self.conta]
        delim = self.lab.delimitador
        if args and args[0].upper() == "INBOX":
            args[0] = "INBOX"
        if op == "ENABLE" and self.lab.incremental:
            habilitadas = [x.upper() for x in args if x.upper() in ("QRESYNC", "CONDSTORE")]
            self.qresync |= "QRESYNC" in habilitadas
            self.enviar("* ENABLED " + " ".join(habilitadas))
        elif op == "NAMESPACE":
            self.enviar('* NAMESPACE (("INBOX." ".")) (("Coletivos." ".")) (("Equipes." "."))'
                        if self.lab.espacos else '* NAMESPACE (("" "/")) NIL NIL')
        elif op in ("LIST", "LSUB", "XLIST"):
            indice = args.index(")") + 1 if args[0] == "(" else 0
            padrao = args[indice] + args[indice + 1]
            if not padrao:
                self.enviar(f'* {op} (\\Noselect) "{delim}" ""')
            for nome, pasta in pastas.items():
                regex = re.escape(padrao).replace(r"\*", ".*").replace("%", f"[^{delim}]*")
                if not re.fullmatch(regex, nome, re.I) or (op == "LSUB" and not pasta.assinada):
                    continue
                flags = []
                if not self.lab.minimo:
                    flags.append(r"\HasChildren" if any(p.startswith(nome + delim) for p in pastas)
                                 else r"\HasNoChildren")
                    if pasta.assinada:
                        flags.append(r"\Subscribed")
                    chave = nome.split(".", 1)[-1] if self.lab.espacos else nome
                    if ESPECIAIS.get(chave):
                        flags.append(ESPECIAIS[chave])
                self.enviar(f'* {op} ({" ".join(flags)}) "{delim}" {aspas(nome)}')
        elif op == "STATUS":
            pasta = pastas.get(args[0])
            if not pasta:
                return "NO Pasta inexistente"
            falha = self.lab.falhas_reorganizacao.get(id(pasta))
            if falha in ("receber-no-status", "trocar-no-status"):
                del self.lab.falhas_reorganizacao[id(pasta)]
                if falha == "trocar-no-status":
                    pasta.validade += 1
                else:
                    pasta.receber(carta(self.conta, "chegada", "Nova mensagem", "Exemplo fictício."))
            valores = {"MESSAGES": len(pasta.itens), "UNSEEN": pasta.pendentes, "RECENT": 0,
                       "UIDNEXT": pasta.proximo, "UIDVALIDITY": pasta.validade}
            if self.lab.incremental:
                valores.update({"HIGHESTMODSEQ": pasta.versao, "APPENDLIMIT": MAXIMO})
            resposta = " ".join(f"{k.upper()} {valores[k.upper()]}" for k in args[1:] if k.upper() in valores)
            self.enviar(f"* STATUS {aspas(args[0])} ({resposta})")
        elif op in ("SELECT", "EXAMINE"):
            self.pasta = pastas.get(args[0])
            if not self.pasta:
                return "NO Pasta inexistente"
            self.contagem = len(self.pasta.itens)
            self.leitura = op == "EXAMINE"
            self.versao_vista = self.pasta.versao
            self.proximo_antes = self.pasta.proximo
            self.enviar(f"* {self.contagem} EXISTS")
            self.enviar("* 0 RECENT")
            self.enviar(f"* OK [UIDVALIDITY {self.pasta.validade}] valida")
            self.enviar(f"* OK [UIDNEXT {self.pasta.proximo}] proxima")
            # Etiquetas anunciadas pela Entrada, ausentes de todas as mensagens do ensaio.
            extra = ""
            if self.lab.visual and self.lab.incremental and not self.lab.gmail and args[0] == "INBOX":
                extra = " Processos=20=C3=81rea=20TI" if self.conta == CONTAS[0] else " Equipe=20Norte"
            self.enviar(f"* FLAGS ({BANDEIRAS}{extra})")
            extras = "" if id(self.pasta) in self.lab.restritas else r" \*"
            permanentes = "" if self.leitura else BANDEIRAS + extras
            self.enviar(f"* OK [PERMANENTFLAGS ({permanentes})] permitido")
            if self.lab.incremental:
                self.enviar(f"* OK [HIGHESTMODSEQ {self.pasta.versao}] versao")
                if self.qresync and "QRESYNC" in args:
                    self.sincronizar(args)
            return f"OK [{'READ-ONLY' if self.leitura else 'READ-WRITE'}] {op}"
        elif op == "CREATE":
            nome = args[0].rstrip(delim)
            if nome in pastas:
                return "NO Pasta existente"
            self.lab.geracao += 1
            pastas[nome] = Pasta(1000 + self.lab.geracao, assinada=False)
        elif op in ("SUBSCRIBE", "UNSUBSCRIBE"):
            if args[0] not in pastas:
                return "NO Pasta inexistente"
            pastas[args[0]].assinada = op == "SUBSCRIBE"
        elif op in ("DELETE", "RENAME"):
            if args[0].removeprefix(self.lab.prefixo) in ESPECIAIS or args[0] not in pastas:
                return "NO Nome invalido"
            if op == "DELETE":
                if "PMVNI-recuperar-" in args[0]:
                    self.lab.estatisticas["deleteTemporaria"] += 1
                    if pastas[args[0]].assinada or pastas[args[0]].itens:
                        self.lab.estatisticas["deleteInseguro"] += 1
                if self.lab.falhas_reorganizacao.pop(id(pastas[args[0]]), None) == "ignorar-delete":
                    return "OK DELETE"
                del pastas[args[0]]
            else:
                if args[1] in pastas:
                    return "NO Nome existente"
                pasta = pastas[args[0]]
                falha = self.lab.falhas_reorganizacao.get(id(pasta))
                if falha in ("receber-no-rename", "recriar-no-rename", "cair-apos-rename", "trocar-no-rename"):
                    del self.lab.falhas_reorganizacao[id(pasta)]
                    if falha == "trocar-no-rename":
                        pasta.validade += 1
                    else:
                        # Entrega externa depois do STATUS e imediatamente antes do RENAME.
                        pasta.receber(carta(self.conta, "entrega", "Entrega simultânea", "Exemplo fictício."))
                        pasta.assinada = False
                for nome in list(pastas):
                    if nome == args[0] or nome.startswith(args[0] + delim):
                        pastas[args[1] + nome[len(args[0]):]] = pastas.pop(nome)
                if falha == "recriar-no-rename":
                    self.lab.geracao += 1
                    pastas[args[0]] = Pasta(1000 + self.lab.geracao)
                if falha == "cair-apos-rename":
                    self.request.shutdown(socket.SHUT_RDWR)
                    raise ConnectionAbortedError()
        elif op == "APPEND":
            if args[0] not in pastas or not literal:
                return "NO [TRYCREATE] Pasta ou mensagem ausente"
            for nome, falha in (("Sent", self.lab.falhar_copia), ("Drafts", self.lab.falhar_rascunho)):
                if args[0] == self.lab.prefixo + nome and self.conta in falha:
                    falha.discard(self.conta)
                    return "NO [OVERQUOTA] Falha injetada"
            flags = args[args.index("(") + 1:args.index(")")] if "(" in args else []
            destino = pastas[args[0]]
            item = destino.receber(literal, flags)
            if args[0] == self.lab.prefixo + "Drafts":
                self.lab.estatisticas["bytesRascunhos"] += len(literal)
            self.notificar()
            if not self.lab.minimo:
                return f"OK [APPENDUID {destino.validade} {item.uid}] APPEND"
        elif self.pasta is None:
            return "NO Selecione uma pasta"
        elif op in ("UNSELECT", "CLOSE"):
            if op == "CLOSE" and not self.leitura:
                self.pasta.itens[:] = [m for m in self.pasta.itens if r"\Deleted" not in m.flags]
            self.pasta = None
        elif op == "CHECK":
            self.notificar()
        elif op == "SEARCH":
            if self.conta in self.lab.colisao_enviados and self.pasta is self.lab.contas[self.conta]["Sent"]:
                self.lab.colisao_enviados[self.conta] -= 1
                if not self.lab.colisao_enviados[self.conta]:
                    del self.lab.colisao_enviados[self.conta]
                    self.lab.estatisticas["colisaoEnviados"] += 1
                    self.pasta.receber(
                        b"From: ana@laboratorio.invalid\r\nTo: bia@laboratorio.invalid\r\nSubject: Analise\r\n"
                        b"Date: Sun, 20 Dec 2026 11:10:00 -0300\r\nMessage-ID: <colisao@laboratorio.invalid>\r\n"
                        b"\r\nversao de outro dispositivo\r\n")
            modo = self.lab.busca_limitada.get(self.conta)
            if modo == "sem-acesso-busca":
                self.lab.estatisticas["recusasBusca"] += 1
                return "NO [NOPERM] Sem acesso a pesquisa"
            if "OR" in args and "HEADER" in args and (modo == "sem-ou" or
                    (modo == "sem-grupo" and any(a.startswith("<") and not a.endswith(">") for a in args))):
                self.lab.estatisticas["recusasBusca"] += 1
                return "BAD Missing operand in search criteria"
            self.pesquisar_mensagens(args, uid)
        elif op == "FETCH":
            desde = 0
            if self.lab.incremental and "CHANGEDSINCE" in args:
                posicao = args.index("CHANGEDSINCE")
                desde = int(args[posicao + 1])
                if uid and self.qresync and "VANISHED" in args:
                    self.desaparecidos(desde, args[0])
                args = args[:posicao-1]
                if "MODSEQ" not in args:
                    args.append("MODSEQ")
            atributos = [x for x in args[1:] if x not in ("(", ")")]
            if self.lab.previas and "PREVIEW" in atributos and "LAZY" in atributos:
                atributos.remove("LAZY")
            if uid and "UID" not in map(str.upper, atributos):
                atributos.insert(0, "UID")
            for n, m in selecionados(self.pasta.itens, args[0], uid):
                if m.modseq <= desde:
                    continue
                vistas = r"\Seen" in m.flags
                campos = atributos
                if id(self.pasta) in self.lab.omitir_envelope and "ENVELOPE" in campos:
                    self.lab.omitir_envelope.remove(id(self.pasta))
                    campos = [k for k in atributos if k != "ENVELOPE"]
                saida = [self.previa(m) if self.lab.previas and k.upper() == "PREVIEW"
                         else fetch(m, k, self.lab.estatisticas, self.leitura) for k in campos]
                if self.lab.incremental and not vistas and r"\Seen" in m.flags:
                    self.pasta.alterar(m)
                self.enviar(f"* {n} FETCH (".encode() + b" ".join(saida) + b")")
        elif op == "COPY" or (op == "MOVE" and not self.leitura and not self.lab.espacos):
            destino = pastas.get(args[1])
            if destino is None:
                return "NO [TRYCREATE] Pasta inexistente"
            escolhidos = list(selecionados(self.pasta.itens, args[0], uid))
            novos = [destino.receber(m.dados, m.flags, m.data, m.labels) for n, m in escolhidos]
            if op == "MOVE":
                falha = self.lab.falhas_reorganizacao.pop(id(self.pasta), None)
                if falha != "copiar-sem-mover":
                    self.remover(escolhidos)
                if falha == "omitir-copyuid":
                    return "OK MOVE"
                if falha == "perder-etiquetas":
                    for m in novos:
                        m.flags = {f for f in m.flags if f.startswith("\\")}
                if falha == "cair-apos-move":
                    self.request.shutdown(socket.SHUT_RDWR)
                    raise ConnectionAbortedError()
            if not self.lab.minimo and novos:
                antes = ",".join(str(m.uid) for n, m in escolhidos)
                depois = ",".join(str(m.uid) for m in novos)
                return f"OK [COPYUID {destino.validade} {antes} {depois}] {op}"
        elif self.leitura:
            return "NO [READ-ONLY] Pasta somente leitura"
        elif op == "STORE":
            if self.lab.incremental:
                self.notificar()
            limite = None
            modificadas = []
            if self.lab.incremental and "UNCHANGEDSINCE" in args:
                limite = int(args[args.index("UNCHANGEDSINCE") + 1])
                args = args[:1] + args[args.index(")") + 1:]
            modo = args[1].upper()
            labels = "X-GM-LABELS" in modo
            mudanca = {x for x in args[2:] if x not in ("(", ")")}
            if id(self.pasta) in self.lab.restritas and not mudanca.issubset(set(BANDEIRAS.split())):
                return "NO Restrito"
            for n, m in selecionados(self.pasta.itens, args[0], uid):
                if limite is not None and m.modseq > limite:
                    modificadas.append(str(m.uid if uid else n))
                    continue
                conjunto = m.labels if labels else m.flags
                anterior = conjunto.copy()
                if self.lab.espacos and not labels:
                    # Simula um servidor que informa as palavras-chave em maiúsculas.
                    mapa = {x.upper(): x for x in anterior}
                    mudanca = {mapa.get(x.upper(), x if x.startswith("\\") else x.upper()) for x in mudanca}
                if modo.startswith("-"):
                    conjunto.difference_update(mudanca)
                    if id(self.pasta) in self.lab.alterar_responsavel and "anterior-lab" in mudanca:
                        # Outra sessão removeu a marca nova logo após o segundo STORE.
                        self.lab.alterar_responsavel.remove(id(self.pasta))
                        self.lab.estatisticas["interferencias"] += 1
                        conjunto.discard("novo-lab")
                elif modo.startswith("+"):
                    conjunto.update(mudanca)
                else:
                    conjunto.clear()
                    conjunto.update(mudanca)
                if anterior != conjunto:
                    self.pasta.alterar(m)
                silencioso = modo.endswith(".SILENT")
                if not silencioso or self.lab.incremental:
                    flags = fetch(m, "X-GM-LABELS" if labels else "FLAGS", self.lab.estatisticas, False)
                    trecho = f" MODSEQ ({m.modseq})" if self.lab.incremental else ""
                    self.enviar(f"* {n} FETCH (UID {m.uid}{trecho}".encode() +
                                (b"" if silencioso else b" " + flags) + b")")
            self.versao_vista = self.pasta.versao
            if modificadas:
                return f'OK [MODIFIED {",".join(modificadas)}] STORE'
        elif op == "EXPUNGE":
            if self.lab.espacos and not uid:
                self.lab.estatisticas["expurgoGeral"] += 1
            itens = selecionados(self.pasta.itens, args[0] if uid else "1:*", uid)
            self.remover([(n, m) for n, m in itens if r"\Deleted" in m.flags])
        else:
            self.lab.estatisticas["desconhecidos"] += 1
            return "BAD Operacao sem suporte"
        return "OK " + op

    def remover(self, itens):
        if self.qresync and itens:
            self.enviar("* VANISHED " + ",".join(str(m.uid) for _, m in itens))
        for n, m in reversed(itens):
            if self.lab.incremental:
                self.pasta.versao += 1
                self.pasta.removidos[m.uid] = self.pasta.versao
            del self.pasta.itens[n-1]
            if not self.qresync:
                self.enviar(f"* {n} EXPUNGE")
        self.contagem = len(self.pasta.itens)


@contextlib.contextmanager
def iniciar(lab, diretorio):
    contexto, hash256, publico = tls(diretorio)
    servidores = []

    def abrir(classe, conta=None):
        servidor = Servidor(classe, lab, contexto, conta)
        servidores.append(servidor)
        threading.Thread(target=servidor.serve_forever, args=(.1,), daemon=True).start()
        return servidor.server_address[1]

    try:
        yield {"host": HOST, "imap": abrir(Imap), "smtp": abrir(Smtp),
               "sha256": hash256, "contas": list(CONTAS), "senha": SENHA,
               "controle": str(diretorio / "controle.json"), "certificado": publico,
               "estatisticas": str(diretorio / "estatisticas.json"),
               "legado": [abrir(Imap, conta) for conta in CONTAS] if lab.legado else [],
               "minimo": lab.minimo, "gmail": lab.gmail, "incremental": lab.incremental}
    finally:
        for servidor in servidores:
            servidor.shutdown()
            servidor.server_close()
        with lab.lock:
            lab.desconectar()


def executar():
    p = argparse.ArgumentParser(description=__doc__)
    p.add_argument("--arquivo", type=Path, required=True, help="novo arquivo JSON com parâmetros da sessão")
    p.add_argument("--mensagens", type=int, default=10000, help="mensagens na INBOX principal (64 a 100000)")
    p.add_argument("--legado", action="store_true", help="portas PREAUTH por conta para a linha de base")
    p.add_argument("--visual", action="store_true", help="seis anexos no parecer e padrão PNG para o visor")
    p.add_argument("--duracao", type=int, default=3600, help="tempo máximo em segundos")
    modos = p.add_mutually_exclusive_group()
    modos.add_argument("--minimo", action="store_true", help="somente IMAP4rev1")
    modos.add_argument("--gmail", action="store_true", help="simula marcadores e cópia automática em Sent")
    modos.add_argument("--espacos", action="store_true", help="NAMESPACE pessoal INBOX., delegadas e compartilhadas, UIDPLUS sem MOVE")
    p.add_argument("--incremental", action="store_true", help="simula CONDSTORE, QRESYNC e ESEARCH")
    p.add_argument("--previas", action="store_true", help="PREVIEW nativo, com NIL nos UIDs múltiplos de sete")
    args = p.parse_args()
    if args.minimo and args.incremental:
        p.error("O modo sem extensões não permite --incremental.")
    if args.minimo and args.previas:
        p.error("O modo sem extensões não permite --previas.")
    if args.arquivo.exists() or not 64 <= args.mensagens <= 100000 or not 1 <= args.duracao <= 86400:
        p.error("Informe arquivo novo, 64 a 100000 mensagens e duração de 1 a 86400 s")
    saida = args.arquivo.absolute()
    saida.parent.mkdir(parents=True, exist_ok=True)
    diretorio = Path(tempfile.mkdtemp(prefix="pmvni-lab-", dir=saida.parent))
    lab = Laboratorio(args.mensagens, args.minimo, args.gmail, args.legado, args.incremental, args.visual,
                      args.espacos, args.previas)
    with iniciar(lab, diretorio) as config:
        controle = Path(config["controle"])
        estatisticas = Path(config["estatisticas"])
        gravar_json(estatisticas, {})
        sessao = diretorio / "config.json"
        gravar_json(sessao, config)
        # Publica só depois de o servidor estar escutando. Não sobrescreve arquivos.
        if os.name == "nt":
            _arquivo(lambda: sessao.rename(saida))
        else:
            os.link(sessao, saida)
            sessao.unlink()
        print("Servidor de laboratório disponível em 127.0.0.1", flush=True)
        limite = time.monotonic() + args.duracao
        proxima = 0
        while not lab.parar.wait(.05) and time.monotonic() < limite:
            if controle.is_file():
                processar_controle(lab, controle, estatisticas)
                proxima = time.monotonic() + 1
            if time.monotonic() >= proxima:
                gravar_json(estatisticas, dict(lab.estatisticas))
                proxima = time.monotonic() + 1
    gravar_json(estatisticas, dict(lab.estatisticas))


if __name__ == "__main__":
    executar()
