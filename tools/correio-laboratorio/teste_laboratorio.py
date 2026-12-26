"""Contraprovas do servidor simulado usando os clientes da biblioteca padrão."""

import base64
import contextlib
import hashlib
import imaplib
import smtplib
import socket
import ssl
import tempfile
import unittest
from pathlib import Path

from mensagens import CONTAS, SENHA, GRANDE
from medir import segunda_sessao
from servidor import Laboratorio, iniciar


class Ensaio(unittest.TestCase):
    @contextlib.contextmanager
    def montar(self, tamanho=64, **opcoes):
        self.lab = Laboratorio(tamanho, **opcoes)
        with tempfile.TemporaryDirectory() as tmp:
            with iniciar(self.lab, Path(tmp)) as self.config:
                self.ssl = ssl.create_default_context(cafile=self.config["certificado"])
                self.host = self.config["host"]
                self.assertEqual(self.host, "127.0.0.1")
                self.assertFalse((Path(tmp) / "chave.pem").exists())
                yield

    def imap(self, conta=0):
        cliente = imaplib.IMAP4_SSL(self.host, self.config["imap"], ssl_context=self.ssl, timeout=15)
        hash256 = hashlib.sha256(cliente.sock.getpeercert(binary_form=True)).hexdigest().upper()
        self.assertEqual(hash256, self.config["sha256"])
        self.assertEqual(cliente.login(CONTAS[conta], SENHA)[0], "OK")
        return cliente

    def smtp(self):
        cliente = smtplib.SMTP_SSL(self.host, self.config["smtp"], context=self.ssl, timeout=15)
        self.assertEqual(cliente.login(CONTAS[0], SENHA)[0], 235)
        return cliente

    def test_caixa_e_escopo(self):
        with self.montar(10000), self.imap() as a, self.imap() as b, self.imap(1) as outra:
            self.assertEqual(a.select(), ("OK", [b"10000"]))
            self.assertEqual(b.select(), ("OK", [b"10000"]))
            self.assertEqual(outra.select(), ("OK", [b"160"]))
            self.assertEqual(a.uid("search", None, "UNSEEN")[1], [b"9999 10000"])
            self.assertEqual(a.uid("search", None, 'HEADER Message-ID "parecer@laboratorio.invalid"')[1],
                             [b"10000"])
            resumos = a.fetch("9926:*", "(ENVELOPE UID BODYSTRUCTURE FLAGS RFC822.SIZE)")[1]
            self.assertEqual(len(resumos), 75)
            self.assertIn(b"parecer.pdf", resumos[-1])
            self.assertEqual(self.lab.estatisticas["corpos"], 0)
            self.assertEqual(a.uid("store", "10000", "+FLAGS", "(urgente)")[0], "OK")
            self.assertIn(b"keyword-legada urgente", b.uid("fetch", "10000", "(FLAGS)")[1][0])
            self.assertNotIn(b"urgente", outra.uid("fetch", "160", "(FLAGS)")[1][0])
            pdf = b.uid("fetch", "10000", "(BODY.PEEK[3])")[1][0][1]
            self.assertTrue(base64.b64decode(pdf).startswith(b"%PDF-"))
            self.assertEqual(len(a.uid("search", None, 'SUBJECT "4321/2026"')[1][0].split()) +
                             len(self.lab.contas[CONTAS[0]]["Sent"].itens), 110)

    def test_previa_parcial_distinta_do_corpo_e_sem_marcar_leitura(self):
        with self.montar(), self.imap() as a:
            a.select()
            antes = a.uid("search", None, "UNSEEN")[1]
            trecho = a.uid("fetch", "64", "(BODY.PEEK[1]<0.1536>)")[1][0][1]
            self.assertLessEqual(len(trecho), 1536)
            self.assertGreater(len(trecho), 0)
            inteiro = a.uid("fetch", "64", "(BODY.PEEK[1])")[1][0][1]
            self.assertEqual(trecho, inteiro[:1536])
            self.assertEqual(a.uid("search", None, "UNSEEN")[1], antes)
            estatisticas = self.lab.estatisticas
            self.assertEqual(estatisticas["corpos"], 2)
            self.assertEqual(estatisticas["previas"], 1)
            self.assertEqual(estatisticas["bytesPrevia"], len(trecho))
            self.assertEqual(estatisticas["maiorPrevia"], len(trecho))
            self.assertEqual(estatisticas["bytesCorpo"], len(trecho) + len(inteiro))

    def test_envelope_unifica_assunto_dobrado_sem_alterar_mime(self):
        inicio = b"Re: Processo 3210/2026"
        final = b"=?utf-8?b?4oCUIGFuw6FsaXNlIGRlIGxhYm9yYXTDs3Jpbw==?="
        assunto = b"Subject: " + inicio + b"\r\n " + final + b"\r\n"
        dados = assunto + b"Message-Id: <controle@laboratorio.invalid>\r\n\r\n"
        with self.montar(), self.imap() as a:
            self.assertEqual(a.append("Drafts", r"(\Draft)", None, dados)[0], "OK")
            a.select("Drafts")
            resposta = a.fetch("1", "(ENVELOPE BODY.PEEK[HEADER.FIELDS (SUBJECT)])")[1][0]
            self.assertIn(b'"' + inicio + b" " + final + b'"', resposta[0])
            self.assertEqual(resposta[1], assunto + b"\r\n")

    def test_preview_do_servidor_separado_do_body_peek_parcial(self):
        with self.montar(previas=True), self.imap() as a:
            a.select()
            resposta = a.uid("fetch", "63:64", "(UID PREVIEW (LAZY))")[1]
            self.assertIn(b"PREVIEW NIL", resposta[0])
            texto = "Prévia do laboratório · UID 64".encode("utf-8")
            self.assertEqual(resposta[1][1], texto)
            estatisticas = self.lab.estatisticas
            self.assertEqual(estatisticas["corpos"], 0)
            self.assertEqual(estatisticas["previas"], 0)
            a.uid("fetch", "63", "(BODY.PEEK[1]<0.1536>)")
            self.assertEqual(estatisticas["corpos"], 1)
            self.assertEqual(estatisticas["previas"], 1)
            self.assertEqual(estatisticas["preview"], 2)
            self.assertEqual(estatisticas["previewNulos"], 1)
            self.assertEqual(estatisticas["previewBytes"], len(texto))

    def test_arquivo_grande_em_blocos(self):
        with self.montar(), self.imap() as a:
            a.select()
            uid = a.uid("search", None, 'SUBJECT "arquivo grande"')[1][0]
            tamanho = 0
            dados = bytearray()
            while True:
                bloco = a.uid("fetch", uid, f"(BODY.PEEK[2]<{tamanho}.262144>)")[1][0][1]
                dados.extend(bloco)
                tamanho += len(bloco)
                if len(bloco) < 262144:
                    break
            self.assertEqual(base64.b64decode(dados), bytes(GRANDE))
            self.assertEqual(self.lab.estatisticas["bytesCorpo"], tamanho)

    def test_sessao_independente_e_imagem_de_ensaio(self):
        with self.montar(10000, visual=True):
            self.lab.controlar({"acao": "receber"})
            self.assertEqual(segunda_sessao(self.config, False)["ana"]["Drafts"], 0)
            with self.imap() as a:
                a.select()
                resposta = a.uid("fetch", "10000", "(BODY.PEEK[2])")[1]
                png = base64.b64decode(resposta[0][1])
                self.assertEqual(png[:8], b"\x89PNG\r\n\x1a\n")
                self.assertEqual((int.from_bytes(png[16:20]), int.from_bytes(png[20:24])), (512, 320))
                estrutura = a.uid("fetch", "10000", "(BODYSTRUCTURE)")[1][0]
                for nome in (b"croqui.png", b"parecer.pdf", b"medicoes.csv", b"Memorial descritivo", b"detalhe.png"):
                    self.assertIn(nome, estrutura)
                anexo1, anexo2 = [a.uid("FETCH", "10000", f"(BODY.PEEK[{n}])")[1][0][1] for n in (4, 5)]
                self.assertNotEqual(anexo1, anexo2)
                self.assertEqual(a.uid("search", None, 'SUBJECT "HTML truncada"')[1], [b"9940"])
                a.uid("STORE", "9999:10001", "+FLAGS.SILENT", "(equipeA)")
                a.uid("STORE", "10000:10001", "+FLAGS.SILENT", "(urgente)")
            verificado = segunda_sessao(self.config, True)
            self.assertTrue(verificado["ana"]["confirmouLote"])
            self.assertEqual(verificado["bia"]["INBOX"], 160)
            with self.imap(1) as outra:
                outra.select()
                outra.uid("STORE", "160", "+FLAGS.SILENT", "(urgente)")
            with self.assertRaisesRegex(RuntimeError, "outra conta"):
                segunda_sessao(self.config, True)

    def test_minimo_falha_de_copia_e_reconexao(self):
        with self.montar(minimo=True):
            with self.imap() as a:
                self.assertEqual(a.capabilities, ("IMAP4REV1",))
                a.select()
                self.assertEqual(a.response("UIDVALIDITY")[1], [b"710"])
                msg = b"Subject: Exemplo\r\nMessage-ID: <exemplo@laboratorio.invalid>\r\n\r\nteste"
                self.assertEqual(a.append("Drafts", r"(\Draft)", None, msg)[0], "OK")
                self.lab.controlar({"acao": "falhar-copia"})
                self.assertEqual(a.append("Sent", r"(\Seen)", None, msg)[0], "NO")
            self.lab.controlar({"acao": "uidvalidity"})
            with self.imap() as b:
                b.select()
                self.assertEqual(b.response("UIDVALIDITY")[1], [b"711"])
                self.assertEqual(b.select("Drafts"), ("OK", [b"1"]))
                b.select("Sent")
                self.assertEqual(b.uid("search", None, "HEADER Message-ID exemplo@laboratorio.invalid")[1], [b""])
                self.assertEqual(b.append("Sent", r"(\Seen)", None, msg)[0], "OK")
                self.assertEqual(len(b.uid("search", None, "HEADER Message-ID exemplo@laboratorio.invalid")[1][0].split()), 1)

    def test_idle_e_queda(self):
        with self.montar():
            a = self.imap()
            self.addCleanup(a.shutdown)
            a.select()
            with a.idle(duration=10) as canal:
                self.lab.controlar({"acao": "receber"})
                self.assertEqual(next(canal), ("EXISTS", [b"65"]))
            self.assertEqual(a.noop()[0], "OK")
            self.lab.controlar({"acao": "cair"})
            with self.assertRaises((imaplib.IMAP4.abort, OSError)):
                a.noop()

    def test_idle_sinaliza_apenas_a_mensagem_alterada(self):
        with self.montar(incremental=True, gmail=True), self.imap() as a, self.imap() as b:
            a.select(readonly=True)
            b.select()
            for atributo, uid, esperado in (("+FLAGS.SILENT", "7", b"urgente"),
                                             ("+X-GM-LABELS.SILENT", "62", b"equipeA")):
                with a.idle(duration=5) as canal:
                    self.assertEqual(b.uid("store", uid, atributo, "(" + esperado.decode() + ")")[0], "OK")
                    resposta, dados = next(canal)
                    self.assertEqual(resposta, "FETCH")
                    self.assertIn(b"(UID " + uid.encode() + b" MODSEQ (", dados[0])
                    self.assertIn(esperado, dados[0])
            with a.idle(duration=5) as canal:
                self.lab.controlar({"acao": "receber"})
                self.assertEqual(next(canal), ("EXISTS", [b"65"]))
            self.assertEqual(self.lab.estatisticas["alteracoesNotificadas"], 2)

    def test_smtp_aceite_parcial_e_indefinido(self):
        with self.montar(gmail=True):
            with self.smtp() as smtp:
                recusas = smtp.sendmail(CONTAS[0], [CONTAS[1], "recusado@laboratorio.invalid"],
                                        "Subject: Aceite parcial\r\n\r\ntexto")
                self.assertEqual(recusas["recusado@laboratorio.invalid"][0], 550)
                with self.assertRaises(smtplib.SMTPRecipientsRefused):
                    smtp.sendmail(CONTAS[0], ["fora@example.org"], "Subject: Teste\r\n\r\ntexto")
                with self.assertRaises(smtplib.SMTPServerDisconnected):
                    smtp.sendmail(CONTAS[0], [CONTAS[1]], "Subject: INDEFINIDO\r\n\r\ntexto")
            with self.imap() as a, self.imap(1) as b:
                a.select("Sent")
                b.select()
                for c in a, b:
                    self.assertEqual(len(c.uid("search", None, "SUBJECT INDEFINIDO")[1][0].split()), 1)
            self.assertEqual(self.lab.estatisticas["submissoes"], 2)
            self.assertEqual(self.lab.estatisticas["ccoVisivel"], 0)

    def test_incremental_sem_sobrescrever_concorrente(self):
        with self.montar(incremental=True), self.imap() as b:
            b.select()
            with socket.create_connection((self.host, self.config["imap"]), timeout=10) as tcp, \
                    self.ssl.wrap_socket(tcp, server_hostname=self.host) as tls, tls.makefile("rb") as resposta:
                def pedir(comando):
                    tls.sendall(("a1 " + comando + "\r\n").encode("ascii"))
                    linhas = []
                    while True:
                        linha = resposta.readline()
                        self.assertTrue(linha)
                        linhas.append(linha)
                        if linha.startswith(b"a1 "):
                            self.assertTrue(linha.startswith(b"a1 OK"), linha)
                            return b"".join(linhas)
                self.assertIn(b"QRESYNC", resposta.readline())
                pedir(f"LOGIN {CONTAS[0]} {SENHA}")
                pedir("ENABLE QRESYNC")
                self.assertIn(b"HIGHESTMODSEQ 65", pedir("SELECT INBOX"))
                self.assertIn(b"COUNT 2", pedir("UID SEARCH RETURN (COUNT) UNSEEN"))
                b.uid("store", "64", "+FLAGS.SILENT", "(urgente)")
                self.assertIn(b"MODIFIED 64", pedir(r"UID STORE 64 (UNCHANGEDSINCE 65) +FLAGS.SILENT (\Flagged)"))
                mudancas = pedir("UID FETCH 1:* (UID MODSEQ FLAGS) (CHANGEDSINCE 65)")
                self.assertEqual(mudancas.count(b"FETCH"), 2)
                self.assertIn(b"MODSEQ (66)", mudancas)
                self.assertNotIn(rb"\Flagged", mudancas)
                self.assertIn(b"VANISHED 63", pedir("UID MOVE 63 Archives"))
                delta = pedir("SELECT INBOX (QRESYNC (710 65 1:64))")
                self.assertIn(b"VANISHED (EARLIER) 63", delta)
                self.assertIn(b"UID 64 MODSEQ (66)", delta)
                pedir("LOGOUT")


if __name__ == "__main__":
    unittest.main()
