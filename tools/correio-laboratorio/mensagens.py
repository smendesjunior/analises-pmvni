"""Acervo determinístico do ensaio. Não há leitura de caixas, EML ou perfis."""

import base64
import datetime as dt
import email.message
import email.policy
import email.utils
import functools
import struct
import zlib
from dataclasses import dataclass, field
from email.parser import BytesParser


CONTAS = ("ana@laboratorio.invalid", "bia@laboratorio.invalid")
SENHA = "teste-pmvni"
ESPECIAIS = {
    "INBOX": "", "Sent": r"\Sent", "Drafts": r"\Drafts", "Templates": "",
    "Archives": r"\Archive", "Junk": r"\Junk", "Trash": r"\Trash",
}
MOMENTO = dt.datetime(2026, 12, 15, 14, 30, tzinfo=dt.timezone.utc)
CONVERSA = 110
GRANDE = 12 * 1024 * 1024
PNG = base64.b64decode(
    "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNk+A8AAQUBAScY42YAAAAASUVORK5CYII="
)


def padrao_png():
    """Padrão RGB de teste para reconhecer escala, orientação e recorte no visor."""
    def bloco(nome, dados):
        return struct.pack(">I", len(dados)) + nome + dados + struct.pack(">I", zlib.crc32(nome + dados))

    largura, altura = 512, 320
    cabecalho = struct.pack(">IIBBBBB", largura, altura, 8, 2, 0, 0, 0)
    cores = [bytes.fromhex(c) for c in ("143647", "00685D", "4A9B78", "F2C55F", "D57E48", "9C4555")]
    linhas = bytearray()
    for y in range(altura):
        linhas.append(0)
        for x in range(largura):
            cor = b"\xf4\xf6\xef"
            if x in (8, 503) or y in (8, 311):
                cor = cores[0]
            elif 28 <= x < 484 and 26 <= y < 185:
                cor = cores[(x - 28) // 76]
            elif 28 <= x < 484 and 199 <= y < 255:
                cor = bytes([28 + (x - 28) // 2] * 3)
            elif 28 <= x < 484 and 271 <= y < 296:
                cor = (cores[0], cor)[(x // 12 + y // 12) % 2]
            linhas += cor
    return (b"\x89PNG\r\n\x1a\n" + bloco(b"IHDR", cabecalho) +
            bloco(b"IDAT", zlib.compress(linhas)) + bloco(b"IEND", b""))


def pdf():
    conteudo = b"BT /F1 18 Tf 60 760 Td (Processo 3210/2026 - documento ficticio) Tj ET"
    objetos = [
        b"<< /Type /Catalog /Pages 2 0 R >>",
        b"<< /Type /Pages /Count 1 /Kids [3 0 R] >>",
        b"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] "
        b"/Resources << /Font << /F1 4 0 R >> >> /Contents 5 0 R >>",
        b"<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>",
        b"<< /Length %d >>\nstream\n"%len(conteudo) + conteudo + b"\nendstream",
    ]
    saida = bytearray(b"%PDF-1.4\n")
    offsets = []
    for indice, objeto in enumerate(objetos, 1):
        offsets.append(len(saida))
        saida += b"%d 0 obj\n"%indice + objeto + b"\nendobj\n"
    xref = len(saida)
    saida += b"xref\n0 6\n0000000000 65535 f \n"
    for posicao in offsets:
        saida += b"%010d 00000 n \n"%posicao
    saida += b"trailer\n<< /Root 1 0 R /Size 6 >>\nstartxref\n%d\n%%%%EOF\n"%xref
    return bytes(saida)


def carta(conta, chave, assunto, texto, *, quando=MOMENTO, resposta="", raiz="",
          enviada=False, anexo=None, miniatura=PNG, nome=None):
    outro = CONTAS[1 - CONTAS.index(conta)]
    origem, destino = (conta, outro) if enviada else (outro, conta)
    msg = email.message.EmailMessage(policy=email.policy.SMTP)
    msg["Date"] = email.utils.format_datetime(quando)
    msg["From"] = f"{nome or origem[:3].title() + ' Laboratorio'} <{origem}>"
    msg["To"] = destino
    msg["Subject"] = assunto
    msg["Message-ID"] = f"<{chave}@laboratorio.invalid>"
    if resposta:
        msg["In-Reply-To"] = f"<{resposta}@laboratorio.invalid>"
        msg["References"] = " ".join(f"<{r}@laboratorio.invalid>"
                                     for r in dict.fromkeys((raiz or resposta, resposta)))
    msg.set_content(texto, charset="utf-8")
    if anexo in ("html", "html-visual"):
        # A versão visual deixa a última frase fora do formulário removido,
        # para comprovar que o parser recuperou o parágrafo interrompido.
        fechar = "</form>" if anexo == "html-visual" else ""
        msg.add_alternative(
            '<p>Exemplo <b>permitido</b><img src="https://imagem.invalid/pixel">'
            '<script>throw "bloqueado"</script><form><input>' + fechar + '<p>sem fechar',
            subtype="html")
    if anexo in ("pdf", "pdf-visual", "imagem"):
        msg.add_attachment(miniatura, maintype="image", subtype="png", filename="croqui.png")
    if anexo in ("pdf", "pdf-visual"):
        msg.add_attachment(pdf(), maintype="application", subtype="pdf", filename="parecer.pdf")
    if anexo == "pdf-visual":
        msg.add_attachment("Item;Quantidade\nA;2\n", subtype="csv", filename="medicoes.csv")
        msg.add_attachment("Item;Quantidade\nB;3\n", subtype="csv", filename="medicoes.csv")
        msg.add_attachment("Notas da equipe de laboratorio. Arquivo ficticio sem dados de producao.",
                           subtype="plain", filename="Memorial descritivo do processo 3210-2026 - "
                           "conferencia de documentos e revisao dos itens pendentes - versao 03.txt")
        msg.add_attachment(miniatura, maintype="image", subtype="png", filename="detalhe.png")
    if anexo == "grande":
        msg.add_attachment(bytes(GRANDE), maintype="application", subtype="octet-stream",
                           filename="amostra-12MiB.bin")
    if msg.is_multipart():
        msg.set_boundary(f"=parte-{chave}")
    return msg.as_bytes()


@functools.lru_cache(maxsize=180)
def analisar(dados):
    return BytesParser(policy=email.policy.default).parsebytes(dados)


@dataclass(slots=True)
class Item:
    uid: int
    dados: bytes
    flags: set = field(default_factory=set)
    data: dt.datetime = MOMENTO
    labels: set = field(default_factory=set)
    modseq: int = 1
    secoes: dict = field(default_factory=dict)

    @property
    def mime(self):
        return analisar(self.dados)


@dataclass
class Pasta:
    validade: int
    itens: list = field(default_factory=list)
    proximo: int = 1
    assinada: bool = True
    versao: int = 1
    removidos: dict = field(default_factory=dict)

    def alterar(self, item):
        self.versao += 1
        item.modseq = self.versao

    def receber(self, dados, flags=(), data=MOMENTO, labels=()):
        item = Item(self.proximo, dados, set(flags), data, set(labels))
        self.alterar(item)
        self.proximo += 1
        self.itens.append(item)
        return item

    @property
    def pendentes(self):
        return sum(r"\Seen" not in m.flags for m in self.itens)


def acervo(conta, tamanho, grande=True, visual=False):
    """As contas compartilham IDs de propósito. A conversa cruza INBOX e Sent."""
    pastas = {n: Pasta(i + 710) for i, n in enumerate(ESPECIAIS)}
    entrada = pastas["INBOX"]
    recentes = []
    # Distribui 110 respostas por cinco dias e inclui assunto corrigido.
    for i in range(CONVERSA):
        enviada = i % 2 == 0 and i != 0
        instante = MOMENTO - dt.timedelta(hours=CONVERSA - i)
        assunto = "Processo 4321/2026 - " + ("Revisao" if i < 40 else "Projeto revisado")
        msg = carta(conta, f"conversa-{i}", assunto,
                    f"Revisão da planta nº {i + 1}. Mensagem de laboratório.\n\n"
                    "-- \nEquipe fictícia\n\n> Histórico citado\n> Texto anterior",
                    quando=instante, enviada=enviada, raiz="conversa-0",
                    resposta=f"conversa-{i-1}" if i else "",
                    anexo="imagem" if i % 9 == 0 else None)
        if enviada:
            pastas["Sent"].receber(msg, [r"\Seen"], instante)
        else:
            recentes.append((msg, [r"\Seen"] if i < CONVERSA - 1 else [], instante))
    especiais = [
        ("html", "Mensagem HTML truncada", "html-visual" if visual else "html"),
        ("homonimo", "Processo 3210/2026 - Parecer", None),
        ("outro", "Processo 3211/2026 - Parecer", None),
    ]
    if grande:
        especiais.append(("anexo", "Teste de arquivo grande", "grande"))
    # Formato direto para que gerar 10 mil mensagens não domine o ensaio.
    antigas = max(0, tamanho - len(recentes) - len(especiais) - 1)
    for i in range(antigas):
        instante = MOMENTO - dt.timedelta(minutes=60 * 144 + antigas - i)
        msg = (f"From: Caixa Ficticia <{CONTAS[1 - CONTAS.index(conta)]}>\r\n"
               f"To: {conta}\r\nDate: {email.utils.format_datetime(instante)}\r\n"
               f"Message-ID: <informe-{i}@laboratorio.invalid>\r\n"
               f"Subject: Informe {i:05d} - lote de teste\r\n"
               "MIME-Version: 1.0\r\nContent-Type: text/plain; charset=us-ascii\r\n"
               f"Content-Transfer-Encoding: 7bit\r\n\r\nDocumento de laboratorio {i}.\r\n")
        entrada.receber(msg.encode("ascii"), [r"\Seen"], instante)
    for chave, assunto, anexo in especiais:
        instante = MOMENTO - dt.timedelta(hours=120)
        entrada.receber(carta(conta, chave, assunto, "Correspondência fictícia.",
                              anexo=anexo, quando=instante), [r"\Seen"], instante)
    for msg, flags, instante in recentes:
        entrada.receber(msg, flags, instante)
    entrada.receber(carta(conta, "parecer", "Processo 3210/2026 - Parecer",
                          "Segue o parecer de laboratório para análise do processo 3210/2026.",
                          anexo="pdf-visual" if visual else "pdf", miniatura=padrao_png() if visual else PNG),
                     ["keyword-legada"])
    return pastas
