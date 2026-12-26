"""Subconjunto de IMAP4rev1 usado no laboratório, sem acesso ao sistema de arquivos."""

import datetime as dt
import email.header
import email.policy
import email.utils
import hashlib
import re


def aspas(texto):
    if texto is None:
        return "NIL"
    return '"' + str(texto).replace("\\", "\\\\").replace('"', '\\"').replace(
        "\r", "").replace("\n", " ") + '"'


def tokens(texto):
    """Preserva barras dos flags e expressões BODY[HEADER.FIELDS (...)]."""
    for m in re.finditer(r'"((?:\\.|[^"\\])*)"|(BODY(?:\.PEEK)?\[[^\]]*\](?:<[\d.]+>)?|[()]|[^\s()]+)',
                         texto, re.I):
        yield re.sub(r'\\(.)', r'\1', m[1]) if m[1] is not None else m[2]


def selecionados(itens, conjunto, uid):
    if not itens:
        return
    maximo = itens[-1].uid if uid else len(itens)
    intervalos = []
    for trecho in conjunto.split(","):
        indices = [maximo if n == "*" else int(n) for n in trecho.split(":")]
        intervalos.append((min(indices), max(indices)))
    for posicao, msg in enumerate(itens, 1):
        n = msg.uid if uid else posicao
        if any(a <= n <= b for a, b in intervalos):
            yield posicao, msg


def cabecalhos(dados):
    topo = dados[:max(0, dados.find(b"\r\n\r\n"))]
    return re.split(rb"\r\n(?![ \t])", topo)


def valor_desdobrado(bruto):
    # cabecalhos já separou os campos independentes. Na continuação resta
    # retirar só CRLF e manter o espaço ou a tabulação existente (RFC 5322 §2.2.3).
    return bruto.replace(b"\r\n", b"").strip().decode("utf-8", "replace")


def campo(dados, nome):
    nome = nome.lower().encode("ascii") + b":"
    for linha in cabecalhos(dados):
        if linha[:len(nome)].lower() == nome:
            return valor_desdobrado(linha[len(nome):])
    return None


def enderecos(texto):
    saida = []
    if texto:
        for nome, endereco in email.utils.getaddresses([texto]):
            local, _, dominio = endereco.rpartition("@")
            if local and dominio:
                saida.append(f"({aspas(nome or None)} NIL {aspas(local)} {aspas(dominio)})")
    return "(" + "".join(saida) + ")" if saida else "NIL"


def envelope(dados):
    campos = {}
    for linha in cabecalhos(dados):
        nome, _, valor = linha.partition(b":")
        campos[nome.lower()] = valor_desdobrado(valor)
    origem = enderecos(campos.get(b"from"))
    valores = [aspas(campos.get(b"date")), aspas(campos.get(b"subject")), origem,
               enderecos(campos[b"sender"]) if b"sender" in campos else origem,
               enderecos(campos[b"reply-to"]) if b"reply-to" in campos else origem,
               *(enderecos(campos.get(k)) for k in [b"to", b"cc", b"bcc"]),
               aspas(campos.get(b"in-reply-to")), aspas(campos.get(b"message-id"))]
    return "(" + " ".join(valores) + ")"


def parametros(pares):
    if not pares:
        return "NIL"
    return "(" + " ".join(f"{aspas(chave.upper())} {aspas(valor)}" for chave, valor in pares) + ")"


def estrutura(parte, estendida):
    tipo = parte.get_content_maintype().upper()
    subtipo = parte.get_content_subtype().upper()
    params = parametros((parte.get_params() or [])[1:])
    if parte.is_multipart():
        filhos = "".join(estrutura(s, estendida) for s in parte.iter_parts())
        extra = f" {params} NIL NIL NIL" if estendida else ""
        return f'({filhos} "{subtipo}"{extra})'
    corpo = parte.get_payload(decode=False)
    if isinstance(corpo, str) and corpo.isascii():
        corpo = corpo.encode("ascii")
    else:
        corpo = parte.as_bytes(policy=email.policy.SMTP).partition(b"\r\n\r\n")[2]
    codificacao = parte.get("Content-Transfer-Encoding", "7bit").upper()
    descricao = aspas(parte.get("Content-Description"))
    cid = aspas(parte.get("Content-ID"))
    basico = f'"{tipo}" "{subtipo}" {params} {cid} {descricao} "{codificacao}" {len(corpo)}'
    if tipo == "TEXT":
        basico += " " + str(corpo.count(b"\n"))
    extra = ""
    if estendida:
        disposicao = parte.get_content_disposition()
        disp = "NIL"
        if disposicao:
            pares = parte.get_params(header="content-disposition")[1:]
            disp = f'("{disposicao.upper()}" {parametros(pares)})'
        extra = f" NIL {disp} NIL NIL"
    return f"({basico}{extra})"


def secao(msg, parte):
    if not parte:
        return msg.dados
    if parte in msg.secoes:
        return msg.secoes[parte]
    bruto = msg.dados
    trecho = re.match(r"^(\d+(?:\.\d+)*)(?:\.(.*))?$", parte)
    if trecho:
        p = msg.mime
        for n in trecho[1].split("."):
            if not p.is_multipart():
                if n != "1":
                    raise ValueError("parte inexistente")
            else:
                p = p.get_payload(int(n) - 1)
        if p is not msg.mime and not trecho[2] and not p.is_multipart():
            codificado = p.get_payload(decode=False)
            if isinstance(codificado, str) and codificado.isascii():
                dados = codificado.encode("ascii")
                if len(dados) >= 1024 * 1024 and len(msg.secoes) < 2:
                    msg.secoes[parte] = dados
                return dados
        if p is not msg.mime:
            bruto = p.as_bytes(policy=email.policy.SMTP)
        parte = trecho[2] or "TEXT"
    if parte == "TEXT":
        return bruto.partition(b"\r\n\r\n")[2]
    if parte in ("HEADER", "MIME"):
        return bruto.partition(b"\r\n\r\n")[0] + b"\r\n\r\n"
    if parte.startswith("HEADER.FIELDS"):
        nomes = {x.encode("ascii") for x in parte.split("(", 1)[1].split(")")[0].split()}
        excluir = parte.startswith("HEADER.FIELDS.NOT")
        return b"".join(linha + b"\r\n" for linha in cabecalhos(bruto)
                        if (linha.partition(b":")[0].upper() in nomes) != excluir) + b"\r\n"
    raise ValueError("secao BODY sem suporte")


def inteiro_estavel(texto):
    return int.from_bytes(hashlib.sha256(texto.encode()).digest()[:7], "big")


def gm_id(msg):
    chave = campo(msg.dados, "message-id")
    return inteiro_estavel(chave or str(msg.uid))


def gm_thread(msg):
    refs = campo(msg.dados, "references") or campo(msg.dados, "message-id")
    return inteiro_estavel(refs.split()[0] if refs else str(msg.uid))


def fetch(msg, atributo, estatisticas, leitura):
    chave = atributo.upper()
    if chave == "UID":
        valor = str(msg.uid)
    elif chave == "MODSEQ":
        valor = f"({msg.modseq})"
    elif chave == "FLAGS":
        valor = "(" + " ".join(sorted(msg.flags)) + ")"
    elif chave == "X-GM-LABELS":
        valor = "(" + " ".join(aspas(l) for l in sorted(msg.labels)) + ")"
    elif chave == "X-GM-MSGID":
        valor = str(gm_id(msg))
    elif chave == "X-GM-THRID":
        valor = str(gm_thread(msg))
    elif chave == "RFC822.SIZE":
        valor = str(len(msg.dados))
    elif chave == "INTERNALDATE":
        valor = aspas(msg.data.strftime("%d-%b-%Y %H:%M:%S +0000"))
    elif chave == "ENVELOPE":
        valor = envelope(msg.dados)
        estatisticas["envelopes"] += 1
    elif chave in ("BODYSTRUCTURE", "BODY"):
        if msg.dados.startswith(b"From: Caixa Ficticia <"):
            texto = msg.dados.partition(b"\r\n\r\n")[2]
            extra = " NIL NIL NIL NIL" if chave == "BODYSTRUCTURE" else ""
            valor = f'("TEXT" "PLAIN" ("CHARSET" "us-ascii") NIL NIL "7BIT" {len(texto)} 1{extra})'
        else:
            valor = estrutura(msg.mime, chave == "BODYSTRUCTURE")
    else:
        busca = re.fullmatch(r"BODY(\.PEEK)?\[([^\]]*)\](?:<(\d+)\.(\d+)>)?", chave)
        if busca:
            parte = busca[2]
            chave = "BODY[" + parte + "]"
        elif chave in ("RFC822", "RFC822.TEXT", "RFC822.HEADER"):
            parte = chave.partition(".")[2]
        else:
            raise ValueError("atributo FETCH sem suporte")
        dados = secao(msg, parte)
        if busca and busca[3]:
            inicio, quantidade = int(busca[3]), int(busca[4])
            dados = dados[inicio:inicio + quantidade]
            chave += f"<{inicio}>"
        if "HEADER" not in parte and "MIME" not in parte:
            estatisticas["corpos"] += 1
            estatisticas["bytesCorpo"] += len(dados)
            # Classifique pelo pedido IMAP exato, inclusive em mensagens muito
            # curtas que caberiam em uma única leitura parcial ou integral.
            if busca and busca[1] and busca[3] == "0" and busca[4] == "1536" and parte:
                estatisticas["previas"] += 1
                estatisticas["bytesPrevia"] += len(dados)
                estatisticas["maiorPrevia"] = max(estatisticas["maiorPrevia"], len(dados))
            if not leitura and not (busca and busca[1]):
                msg.flags.add(r"\Seen")
        return (chave + " {" + str(len(dados)) + "}\r\n").encode("ascii") + dados
    return f"{chave} {valor}".encode("utf-8")


def pesquisar(pasta, termos):
    """Interpreta prefixos OR/NOT e AND implícito, incluindo pesquisa por cabeçalho."""
    fila = list(reversed(termos))
    if fila and fila[-1].upper() == "CHARSET":
        fila.pop()
        fila.pop()

    def criterio():
        op = fila.pop().upper()
        if op == "(":
            sub = []
            while fila[-1] != ")":
                sub.append(criterio())
            fila.pop()
            return lambda n, msg: all(f(n, msg) for f in sub)
        if op == "NOT":
            termo = criterio()
            return lambda n, msg: not termo(n, msg)
        if op == "OR":
            esquerda, direita = criterio(), criterio()
            return lambda n, msg: esquerda(n, msg) or direita(n, msg)
        if op in ("ALL", "OLD"):
            return lambda n, msg: True
        if op in ("RECENT", "NEW"):
            return lambda n, msg: False
        if op.removeprefix("UN") in ("SEEN", "FLAGGED", "ANSWERED", "DELETED", "DRAFT", "KEYWORD"):
            flag = fila.pop() if op.endswith("KEYWORD") else "\\" + op.removeprefix("UN")
            return lambda n, msg: (flag.lower() in (f.lower() for f in msg.flags)) != op.startswith("UN")
        if op in ("FROM", "TO", "SUBJECT", "CC", "BCC", "HEADER"):
            nome = fila.pop() if op == "HEADER" else op
            texto = fila.pop().casefold()
            def contem(n, msg):
                c = campo(msg.dados, nome)
                if c is None:
                    return False
                return texto in c.casefold() or ("=?" in c and texto in str(msg.mime[nome]).casefold())
            return contem
        if op in ("BODY", "TEXT"):
            texto = fila.pop().casefold()
            return lambda n, msg: texto in secao(msg, "TEXT" if op == "BODY" else "").decode(
                "utf-8", "replace").casefold()
        if op.removeprefix("SENT") in ("BEFORE", "SINCE", "ON"):
            data = dt.datetime.strptime(fila.pop(), "%d-%b-%Y").date()
            return lambda n, msg: (msg.data.date() < data if op.endswith("BEFORE")
                                   else msg.data.date() >= data if op.endswith("SINCE")
                                   else msg.data.date() == data)
        if op == "UID" or re.match(r"^\d", op):
            numeros = {i for i, _ in selecionados(pasta.itens, fila.pop() if op == "UID" else op,
                                                  op == "UID")}
            return lambda n, msg: n in numeros
        if op in ("LARGER", "SMALLER"):
            tamanho = int(fila.pop())
            return lambda n, msg: len(msg.dados) > tamanho if op == "LARGER" else len(msg.dados) < tamanho
        if op in ("X-GM-LABELS", "X-GM-THRID", "X-GM-MSGID"):
            valor = fila.pop()
            return lambda n, msg: (valor in msg.labels if op.endswith("LABELS") else
                                   str(gm_id(msg) if op.endswith("MSGID") else gm_thread(msg)) == valor)
        raise ValueError("termo de pesquisa sem suporte")

    filtros = []
    while fila:
        filtros.append(criterio())
    return [(n, msg) for n, msg in enumerate(pasta.itens, 1) if all(f(n, msg) for f in filtros)]
