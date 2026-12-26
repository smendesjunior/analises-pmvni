"""Regressões do cálculo. As séries artificiais nunca entram no relatório de RAM."""

import copy
from html.parser import HTMLParser
import json
from pathlib import Path
import tempfile
import unittest

from resumir import comparar, medir, retencao
from relatorio import gerar


def registro(pid, tipo, mib):
    return {"pid": pid, "inicio": 1, "pai": pid - 1, "tipo": tipo, "executavel": tipo + ".exe",
            "residente": mib * 1048576, "privada": 2 * mib * 1048576, "deltaCpu": .01}


def serie(raiz, versao="depois", n=1):
    legado = versao == "antes"
    base = n * 100
    etapas = [
        (0, "referencia", {"escala": 1.5}), (300000, "iniciar", None), (301000, "fundo", "4"),
        (361000, "receber", None), (361250, "selo", "5"), (601000, "abrir-caixa", None),
        (601250, "lista", None), (622000, "abrir-conversa", None), (622500, "conversa", None),
        (643000, "abrir-compositor", None), (644000, "compositor", None), (665000, "ciclos", None),
        *((665000 + 1000 * i, "ciclo", i) for i in range(1, 31)),
        (695000, "retorno", None), (755000, "fim", None),
    ]
    if legado:
        etapas.append((300500, "thunderbird", base + 3))
    else:
        etapas.extend([(361500, "chegada", {"tokenResolvido": True, "previa": False}),
                       (362000, "central-de-notificacoes", {"noHistorico": False, "gerouId": False, "privado": False}),
                       (623000, "historico", 110), (642800, "resposta-rapida", True), (643500, "pdf-desenhado", True),
                       (757000, "apos-coleta", {"paginas": 0, "historicos": 0, "chegadas": 1})])
    eventos = [{"utc": t, "fase": fase, "valor": valor} for t, fase, valor in sorted(etapas)]
    ambiente = {"versao": versao, "rapido": False, "captura": False, "nucleos": 2, "ram": 8192,
                "amostragemMs": 250, "tema": "claro", "plataforma": "teste", "energia": "teste",
                "extracao": "fria" if n == 1 else "quente", "sha256": versao}
    for nome, dados in {
        "ambiente": ambiente, "estado": {"eventos": eventos},
        "autoteste": {"ok": True, "cenarios": ["correio-memoria"], "webview2": "teste", "versao": "teste",
                      "elevado": True},
        "saida": {"orfaos": [], "servidor": {}},
    }.items():
        (raiz / (nome + ".json")).write_text(json.dumps(dados), encoding="utf-8")
    with (raiz / "amostras.jsonl").open("w", encoding="utf-8") as f:
        for t in range(0, 755000, 250):
            ativo = t >= 300000
            editor = 75 if legado or not ativo else 100
            processos = [registro(base + 1, "editor", editor), registro(base + 2, "webview2", 25)]
            if ativo and legado:
                processos.append(registro(base + 3, "thunderbird", 150 if t != 301000 else 300))
            f.write(json.dumps({"utc": t, "processos": processos, "incompletos": [],
                                "servidor": {"corpos": 0} if ativo else {}}) + "\n")


class TesteMedicao(unittest.TestCase):
    def setUp(self):
        temp = tempfile.TemporaryDirectory()
        self.addCleanup(temp.cleanup)
        self.raiz = Path(temp.name)

    def comparacao(self):
        series = []
        for versao in ("antes", "depois"):
            for n in range(1, 4):
                serie(self.raiz, versao, n)
                series.append(medir(self.raiz))
        return comparar(series)

    def test_medianas_picos_cpu_e_sinal_das_diferencas(self):
        r = self.comparacao()
        fundo = r["antes"]["cenarios"]["fundo"]
        self.assertEqual(fundo["residenteMiB"], 250)
        self.assertEqual(fundo["comprometidaMiB"], 500)
        self.assertEqual(fundo["picoMiB"], 400)
        self.assertEqual(fundo["adicionalMiB"], 150)
        self.assertEqual(fundo["cpuPct"], 6)
        self.assertEqual(fundo["processos"], 3)
        self.assertEqual(r["diferencas"]["fundo"]["residenteMiB"], {"delta": -125.0, "pct": -50.0})
        self.assertEqual(r["depois"]["tempos"]["conversaMs"], 500)
        self.assertEqual(r["depois"]["avisosConfirmadosWindows"], 0)
        self.assertIsNone(r["diferencas"]["sem"]["adicionalMiB"]["pct"])

    def comparacao_para_relatorio(self):
        resultado = self.comparacao()
        for digito, versao in enumerate(("antes", "depois"), 1):
            for rodada in resultado[versao]["rodadas"]:
                rodada["ambiente"].update(editor=f"{digito}.0.0", sha256=str(digito) * 64)
        return resultado

    def test_painel_local_sem_recursos_externos_e_com_tabelas(self):
        resultado = self.comparacao_para_relatorio()
        pasta = self.raiz / "relatorio"
        with self.assertRaisesRegex(ValueError, "outro executável"):
            gerar(resultado, pasta, {"ambiente": {"sha256": "0" * 64}})
        gerar(resultado, pasta)
        with self.assertRaisesRegex(ValueError, "já contém"):
            gerar(resultado, pasta)
        texto = (pasta / "tabelas.md").read_text(encoding="utf-8")
        self.assertIn("| Em segundo plano | 250,00 | 125,00 | -125,00 | -50,0%", texto)
        pagina = (pasta / "painel.html").read_text(encoding="utf-8")
        self.assertIn("Série diagnóstica", pagina)
        self.assertNotIn("{{", pagina)
        self.assertNotIn(str(self.raiz), pagina)
        tags = []

        class Leitor(HTMLParser):
            def handle_starttag(self, nome, atributos):
                tags.append((nome, dict(atributos)))

        leitor = Leitor()
        leitor.feed(pagina)
        leitor.close()
        self.assertFalse(any(t in ("script", "iframe", "link", "img") or "src" in a for t, a in tags))
        ids = [a["id"] for _, a in tags if "id" in a]
        self.assertEqual(len(ids), len(set(ids)))
        radios = {a["id"] for t, a in tags if t == "input" and a["type"] == "radio"}
        self.assertEqual(len(radios), 5)
        self.assertEqual(radios, {a["for"] for t, a in tags if t == "label"})
        self.assertEqual(sum(t == "circle" for t, _ in tags), 60)
        self.assertEqual(sum(t == "table" for t, _ in tags), texto.count("### "))

    def test_rejeita_duplicata_e_troca_de_ambiente(self):
        serie(self.raiz)
        dado = medir(self.raiz)
        with self.assertRaisesRegex(ValueError, "duplicada"):
            comparar([dado, dado, dado])
        alterado = copy.deepcopy(dado)
        alterado["ambiente"]["energia"] = "diferente"
        with self.assertRaisesRegex(ValueError, "energia"):
            comparar([dado, alterado, dado])

    def test_retencao_usa_blocos_e_rejeita_interface_viva(self):
        comparacao = self.comparacao_para_relatorio()
        serie(self.raiz)
        ambiente = self.raiz / "ambiente.json"
        dados = json.loads(ambiente.read_text(encoding="utf-8"))
        dados["rapido"] = True
        ambiente.write_text(json.dumps(dados), encoding="utf-8")
        estado = self.raiz / "estado.json"
        eventos = []
        for n in range(1, 63):
            utc = 625000 + n * 1000 + (59000 if n > 60 else 0)
            if n <= 60:
                eventos.append({"utc": utc, "fase": "ciclo", "valor": n})
            contador = {k: 1048576 * n for k in ("gerenciada", "alocada", "totalDoHeap", "comprometidaDoGC", "fragmentos")}
            contador.update({"paginas": 0, "historicos": 0, "identificadores": 300, "gdi": 51, "user": 52})
            eventos.append({"utc": utc, "fase": f"memoria-{n}", "valor": contador})
        estado.write_text(json.dumps({"eventos": eventos}), encoding="utf-8")
        resumo = retencao(self.raiz)
        self.assertEqual(resumo["blocos"][0]["mediana"]["totalMiB"], 125)
        self.assertEqual(resumo["blocos"][1]["mediana"]["gerenciadaMiB"], 45.5)
        self.assertEqual(resumo["aposColeta"]["comprometidaEditorMiB"], 200)
        resumo["ambiente"]["sha256"] = "2" * 64
        pasta = self.raiz / "relatorio"
        gerar(comparacao, pasta, resumo)
        tabela = (pasta / "tabelas.md").read_text(encoding="utf-8")
        self.assertIn("| RAM do Editor (MiB) | Comprometida do Editor (MiB) | Gerenciada (MiB) |", tabela)
        self.assertIn("| 31–60 | 125,00 | 100,00 | 200,00 | 45,50 | 300 | 51 | 52 | 0 | 0 |", tabela)
        pagina = (pasta / "painel.html").read_text(encoding="utf-8")
        self.assertIn("Ensaio de 60 ciclos no Editor nativo", pagina)
        self.assertEqual(pagina.count("Comprometida do Editor (MiB)"), 1)
        self.assertNotIn("{{retencao}}", pagina)
        eventos[-1]["valor"]["paginas"] = 1
        estado.write_text(json.dumps({"eventos": eventos}), encoding="utf-8")
        with self.assertRaisesRegex(ValueError, "referências"):
            retencao(self.raiz)

    def test_exige_aviso_quando_foi_solicitado(self):
        serie(self.raiz)
        ambiente = self.raiz / "ambiente.json"
        valores = json.loads(ambiente.read_text(encoding="utf-8"))
        valores["exigeAvisos"] = True
        ambiente.write_text(json.dumps(valores), encoding="utf-8")
        autoteste = self.raiz / "autoteste.json"
        app = json.loads(autoteste.read_text(encoding="utf-8"))
        app["elevado"] = True
        autoteste.write_text(json.dumps(app), encoding="utf-8")
        with self.assertRaisesRegex(ValueError, "elevação"):
            medir(self.raiz)
        app["elevado"] = False
        autoteste.write_text(json.dumps(app), encoding="utf-8")
        with self.assertRaisesRegex(ValueError, "Integridade média"):
            medir(self.raiz)
        valores["integridade"] = {"inicial": 12288, "efetivo": 8192}
        ambiente.write_text(json.dumps(valores), encoding="utf-8")
        with self.assertRaisesRegex(ValueError, "fora da área interativa"):
            medir(self.raiz)
        janela = self.raiz / "janela.jsonl"
        janela.write_text(json.dumps({"utc": 1000, "foraDaTela": True}), encoding="utf-8")
        with self.assertRaisesRegex(ValueError, "confirmou o aviso"):
            medir(self.raiz)

    def test_ambiente_recusa_privilegios_fora_do_convidado(self):
        from usuario_comum import integridade_media
        with self.assertRaisesRegex(RuntimeError, "privilégios administrativos"):
            integridade_media()

    def test_estado_de_visibilidade_nao_se_confunde_com_duracao(self):
        serie(self.raiz)
        (self.raiz / "janela.jsonl").write_text(json.dumps(
            {"utc": 1000, "foraDaTela": True, "centroExposto": True}), encoding="utf-8")
        estado = medir(self.raiz)["estadoJanela"]
        self.assertEqual(estado["foraDaTela"], 1)
        self.assertEqual(estado["expostaNoCentro"], 0)

    def test_rejeita_referencia_contaminada_e_pid_repetido(self):
        serie(self.raiz)
        caminho = self.raiz / "amostras.jsonl"
        linhas = caminho.read_text(encoding="utf-8").splitlines()
        anterior = json.loads(linhas[1199])
        anterior["servidor"] = {"FETCH": 1}
        linhas[1199] = json.dumps(anterior)
        caminho.write_text("\n".join(linhas), encoding="utf-8")
        with self.assertRaisesRegex(ValueError, "sincronização"):
            medir(self.raiz)
        anterior["processos"].append(anterior["processos"][0])
        linhas[1199] = json.dumps(anterior)
        caminho.write_text("\n".join(linhas), encoding="utf-8")
        with self.assertRaisesRegex(ValueError, "PID"):
            medir(self.raiz)

    def test_rejeita_contagens_incoerentes_de_previa(self):
        serie(self.raiz)
        caminho = self.raiz / "amostras.jsonl"
        linhas = caminho.read_text(encoding="utf-8").splitlines()
        trecho = json.loads(linhas[-1])
        correto = {"previas": 2, "corpos": 3, "bytesPrevia": 3072, "bytesCorpo": 4096, "maiorPrevia": 1536}
        trecho["servidor"] = correto
        linhas[-1] = json.dumps(trecho)
        caminho.write_text("\n".join(linhas), encoding="utf-8")
        medir(self.raiz)
        for campo, invalido in (("previas", 4), ("bytesPrevia", 3073), ("maiorPrevia", 1537), ("bytesCorpo", 1024)):
            trecho["servidor"] = {**correto, campo: invalido}
            linhas[-1] = json.dumps(trecho)
            caminho.write_text("\n".join(linhas), encoding="utf-8")
            with self.assertRaisesRegex(ValueError, "leituras parciais"):
                medir(self.raiz)

    def test_rejeita_retencao_e_entrega_duplicada(self):
        serie(self.raiz)
        arquivo = self.raiz / "estado.json"
        estado = json.loads(arquivo.read_text(encoding="utf-8"))
        for campo, valor, erro in (("paginas", 1, "reteve"), ("historicos", 1, "reteve"), ("chegadas", 2, "aviso")):
            fim = estado["eventos"][-1]["valor"]
            anterior, fim[campo] = fim[campo], valor
            arquivo.write_text(json.dumps(estado), encoding="utf-8")
            with self.assertRaisesRegex(ValueError, erro):
                medir(self.raiz)
            fim[campo] = anterior


if __name__ == "__main__":
    unittest.main()
