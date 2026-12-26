"""Agrega coletas de medir.py em MiB por árvore e mantém as origens dos PIDs."""

import argparse
import collections
import hashlib
import json
import statistics
from bisect import bisect_right
from pathlib import Path


CENARIOS = {
    # Primeiro e último marco, início do trecho de repouso e duração da janela.
    "sem": ("referencia", "iniciar", None, 30),
    "fundo": ("iniciar", "abrir-caixa", None, 30),
    "caixa": ("abrir-caixa", "abrir-conversa", "lista", 15),
    "conversa": ("abrir-conversa", "abrir-compositor", "conversa", 15),
    "composicao": ("abrir-compositor", "ciclos", "compositor", 15),
    "retorno": ("ciclos", "fim", None, 30),
}
METRICAS = ("residenteMiB", "picoMiB", "comprometidaMiB", "picoComprometidaMiB",
            "cpuPct", "processos", "picoProcessos", "adicionalMiB")


def exigir(condicao, descricao):
    if not condicao:
        raise ValueError(descricao)


def ler(arquivo):
    return json.loads(arquivo.read_text(encoding="utf-8-sig"))


def visibilidade(raiz, inicio, fim):
    caminho = raiz / "janela.jsonl"
    if not caminho.exists():
        return None
    itens = [json.loads(linha) for linha in caminho.read_text(encoding="utf-8").splitlines()]
    itens = [i for i in itens if inicio <= i["utc"] <= fim]
    exigir(itens, "Nenhuma leitura da janela.")
    return {
        "observacoes": len(itens),
        "minimizada": sum(bool(i.get("minimizada")) for i in itens),
        "ativa": sum(bool(i.get("ativa")) for i in itens),
        "expostaNoCentro": sum(bool(i.get("centroExposto") and not i.get("foraDaTela")) for i in itens),
        "foraDaTela": sum(bool(i.get("foraDaTela")) for i in itens),
        "mudancasEntradaNaSessao": sum(a.get("ultimoEventoMs") != b.get("ultimoEventoMs")
                                         for a, b in zip(itens, itens[1:]))
    }


def medir(raiz):
    ambiente, estado, autoteste, saida = (ler(raiz / (nome + ".json"))
                                         for nome in ("ambiente", "estado", "autoteste", "saida"))
    exigir(autoteste["ok"] and "correio-memoria" in autoteste["cenarios"], "Falha no roteiro.")
    exigir(not ambiente["rapido"] and not ambiente["captura"], "Não misture capturas ou ensaios rápidos.")
    exigir(not saida["orfaos"], "Processos órfãos ao fechar a janela.")
    if ambiente.get("exigeAvisos"):
        exigir(not autoteste["elevado"], "A rodada com aviso do Windows iniciou com elevação.")
        exigir((ambiente.get("integridade") or {}).get("efetivo") == 8192, "Integridade média não confirmada.")
    eventos = estado["eventos"]
    marcas = {r["fase"]: r["utc"] for r in eventos}
    valores = {r["fase"]: r["valor"] for r in eventos}
    ciclos = [r for r in eventos if r["fase"] == "ciclo"]
    exigir(all(a["utc"] <= b["utc"] for a, b in zip(eventos, eventos[1:])),
           "Horário de eventos não monotônico.")
    exigir(len(marcas) + len(ciclos) - 1 == len(eventos), "Há marcos repetidos.")
    exigir([r["valor"] for r in ciclos] == list(range(1, 31)), "O ensaio não completou 30 ciclos.")
    exigir(valores["fundo"] == "4" and valores["selo"] == "5", "A entrega não atualizou o selo.")
    tempos = {"listaMs": marcas["lista"] - marcas["abrir-caixa"],
              "conversaMs": marcas["conversa"] - marcas["abrir-conversa"],
              "seloMs": marcas["selo"] - marcas["receber"],
              "iniciarMs": marcas["fundo"] - marcas["iniciar"],
              "fundoMs": marcas["abrir-caixa"] - marcas["fundo"],
              "semMs": marcas["iniciar"] - marcas["referencia"]}
    exigir(min(tempos["fundoMs"], tempos["semMs"]) >= 299900, "Repouso menor que 5 minutos.")
    exigir(marcas["selo"] < marcas["abrir-caixa"], "Aviso posterior à abertura da caixa.")
    exigir(marcas["fim"] - marcas["retorno"] >= 59900, "Retorno curto a Relatórios.")
    janela = visibilidade(raiz, marcas["referencia"], marcas["fim"])
    exigir(janela is None or janela["minimizada"] == 0, "A janela foi minimizada durante a medição.")
    if ambiente.get("exigeAvisos"):
        exigir(janela is not None and janela["foraDaTela"] == janela["observacoes"],
               "A janela não permaneceu fora da área interativa.")

    amostras, pids, descartadas = [], {}, 0
    arquivo = raiz / "amostras.jsonl"
    anterior = None
    with arquivo.open(encoding="utf-8-sig") as dados:
        for linha in dados:
            m = json.loads(linha)
            duracao = (m["utc"] - anterior) / 1000 if anterior is not None else 0
            exigir(anterior is None or duracao > 0, "Horário de amostras não monotônico.")
            anterior = m["utc"]
            if m["incompletos"] or not m["processos"]:
                descartadas += 1
                continue
            processos = m["processos"]
            identificadores = {p["pid"] for p in processos}
            exigir(len(identificadores) == len(processos), "PID contado mais de uma vez.")
            exigir(sum(p["tipo"] == "editor" for p in processos) == 1, "A árvore perdeu a raiz.")
            grupos = collections.Counter()
            for p in processos:
                chave = (p["pid"], p["inicio"])
                pids[chave] = {k: p[k] for k in ("pid", "pai", "inicio", "tipo", "executavel")}
                grupos[p["tipo"]] += p["residente"] / 1048576
            amostras.append({"utc": m["utc"], "residente": sum(grupos.values()),
                             "privada": sum(p["privada"] for p in processos) / 1048576,
                             "processos": len(processos), "duracao": duracao, "grupos": grupos,
                             "cpu": sum(p["deltaCpu"] for p in processos), "servidor": m.get("servidor")})
    exigir(descartadas < max(3, .02 * len(amostras)), "Muitas lacunas na amostragem.")
    exigir(any(p["tipo"] == "webview2" for p in pids.values()), "WebView2 ausente na medição.")
    legado = ambiente["versao"] == "antes"
    exigir(any(p["tipo"] == "thunderbird" for p in pids.values()) == legado, "Árvore de correio divergente.")
    if legado:
        exigir(any(p["pid"] == valores["thunderbird"] and p["tipo"] == "thunderbird"
                   for p in pids.values()), "O PID registrado pelo Editor não foi medido.")
    else:
        exigir(valores["historico"] == 110 and valores["resposta-rapida"], "Falha no histórico ou na resposta rápida.")
        exigir(valores["pdf-desenhado"], "A página do PDF não foi desenhada.")
        exigir(valores["chegada"] == {"tokenResolvido": True, "previa": False} and
               valores["apos-coleta"]["chegadas"] == 1, "O aviso não tem um destino exclusivo e privado.")
        exigir("central-de-notificacoes" in valores, "O estado dos avisos do Windows não foi registrado.")
        aviso = valores["central-de-notificacoes"]
        exigir(not aviso["noHistorico"] or aviso["gerouId"] and aviso["privado"],
               "Aviso publicado no Windows sem privacidade ou sem identificador.")
        if ambiente.get("exigeAvisos"):
            exigir(aviso.get("suportado") and aviso["noHistorico"], "O Windows não confirmou o aviso.")
        exigir(valores["apos-coleta"]["paginas"] == valores["apos-coleta"]["historicos"] == 0,
               "A interface reteve objetos após o descarregamento.")
    servidor_por_etapa = {}
    for nome in ("iniciar", "abrir-caixa", "abrir-conversa", "abrir-compositor", "ciclos", "fim"):
        servidor_por_etapa[nome] = next(s["servidor"] for s in reversed(amostras) if s["utc"] < marcas[nome])
    if not legado:
        exigir(servidor_por_etapa["iniciar"] == {}, "Houve sincronização durante a referência.")
        exigir(servidor_por_etapa["abrir-conversa"].get("corpos", 0) < 10000,
               "A lista trouxe a caixa inteira antes da leitura.")
        for momento, dados in servidor_por_etapa.items():
            previas = dados.get("previas", 0)
            exigir(0 <= previas <= dados.get("corpos", 0) and
                   0 <= dados.get("bytesPrevia", 0) <= min(1536 * previas, dados.get("bytesCorpo", 0)) and
                   0 <= dados.get("maiorPrevia", 0) <= 1536,
                   f"Contagem de bytes divergente das leituras parciais na etapa {momento}.")
    intervalo = lambda inicio, fim: [a for a in amostras if inicio <= a["utc"] < fim]

    cenarios = {}
    for nome, (a, b, inicio, segundos) in CENARIOS.items():
        fase = intervalo(marcas[a], marcas[b])
        fim = marcas[inicio] + 20_000 if inicio else marcas[b]
        exigir(marcas[a] < fim <= marcas[b] + 100, f"Repouso fora da fase {nome}.")
        estavel = intervalo(fim - segundos * 1000, fim)
        exigir(len(estavel) >= segundos * 2, f"Poucas amostras em {nome}.")
        exigir(max(s["duracao"] for s in estavel) <= 2, f"Lacuna prolongada em {nome}.")
        if nome == "sem":
            exigir(not any(m["grupos"]["thunderbird"] for m in fase), "Correio ativo na referência.")
        if nome == "fundo" and legado:
            exigir(all(s["grupos"]["thunderbird"] > 0 for s in estavel), "Legado interrompido.")
        ram = statistics.median(s["residente"] for s in estavel)
        cpu = sum(s["cpu"] for s in estavel) / sum(s["duracao"] for s in estavel)
        cenarios[nome] = {
            "residenteMiB": round(ram, 3),
            "picoMiB": round(max(s["residente"] for s in fase), 3),
            "comprometidaMiB": round(statistics.median(s["privada"] for s in estavel), 3),
            "picoComprometidaMiB": round(max(s["privada"] for s in fase), 3),
            "cpuPct": round(100 * cpu / ambiente["nucleos"], 4),
            "processos": statistics.median(s["processos"] for s in estavel),
            "picoProcessos": max(s["processos"] for s in fase),
            "adicionalMiB": round(ram - cenarios["sem"]["residenteMiB"], 3) if nome != "sem" else 0,
            "origensMiB": {grupo: round(statistics.median(s["grupos"][grupo] for s in estavel), 3)
                           for grupo in ("editor", "webview2", "thunderbird", "auxiliar")},
            "amostras": len(estavel),
        }
    def ponto(t):
        # A última leitura do ciclo cai em Relatórios, após o retorno da janela.
        return round(next(s["residente"] for s in reversed(amostras) if s["utc"] <= t), 3)
    with arquivo.open("rb") as buffer:
        hash256 = hashlib.file_digest(buffer, "sha256").hexdigest()
    return {"ambiente": {**ambiente, "webview2": autoteste["webview2"], "editor": autoteste["versao"],
                         "elevado": autoteste["elevado"],
                         "janela": valores["referencia"]},
            "tempos": tempos, "cenarios": cenarios, "servidor": saida["servidor"],
            "servidorAntesDe": servidor_por_etapa,
            "estadoJanela": janela, "material": valores.get("superficie"),
            "avisosWindows": valores.get("central-de-notificacoes"),
            "uiAntesDaColeta": valores.get("antes-da-coleta"), "uiAposColeta": valores.get("apos-coleta"),
            "ciclosMiB": [ponto(c["utc"]) for c in ciclos], "processos": list(pids.values()),
            "amostras": len(amostras), "descartadas": descartadas, "sha256Coleta": hash256}


def comparar(amostras):
    grupos = collections.defaultdict(list)
    for item in amostras:
        grupos[item["ambiente"]["versao"]].append(item)
    exigir(len({i["ambiente"].get("exigeAvisos", False) for i in amostras}) == 1,
           "Não misture as modalidades de entrega de avisos.")
    for k in ("plataforma", "energia", "nucleos", "ram", "tema", "webview2", "amostragemMs", "janela", "elevado"):
        exigir(len({json.dumps(a["ambiente"][k], sort_keys=True) for a in amostras}) == 1,
               f"Ambiente divergente em {k}.")
    resultado = {}
    for versao, lista in grupos.items():
        exigir(len(lista) >= 3, "Mínimo de três rodadas completas por versão.")
        exigir(len({i["sha256Coleta"] for i in lista}) == len(lista), "Repetição duplicada.")
        exigir(len({i["ambiente"]["sha256"] for i in lista}) == 1, "Binário mudou durante o ensaio.")
        resumo = {}
        for nome in CENARIOS:
            fase = [i["cenarios"][nome] for i in lista]
            resumo[nome] = {k: (max if k.startswith("pico") else statistics.median)(i[k] for i in fase)
                             for k in METRICAS}
            resumo[nome]["faixaMiB"] = [f(i["residenteMiB"] for i in fase) for f in (min, max)]
            resumo[nome]["origensMiB"] = {k: statistics.median(i["origensMiB"][k] for i in fase)
                                           for k in fase[0]["origensMiB"]}
        resultado[versao] = {
            "cenarios": resumo, "rodadas": lista,
            "tempos": {k: statistics.median(i["tempos"][k] for i in lista) for k in lista[0]["tempos"]},
            "maioresTempos": {k: max(i["tempos"][k] for i in lista) for k in lista[0]["tempos"]},
            "ciclosEmBlocosDeCincoMiB": [
                statistics.median(statistics.median(i["ciclosMiB"][p:p+5]) for i in lista)
                for p in range(0, 30, 5)
            ],
        }
        if versao == "depois":
            resultado[versao]["avisosConfirmadosWindows"] = sum(i["avisosWindows"]["noHistorico"] for i in lista)
    if "antes" in grupos and "depois" in grupos:
        exigir(sorted(i["ambiente"]["extracao"] for i in grupos["antes"]) ==
               sorted(i["ambiente"]["extracao"] for i in grupos["depois"]), "Aquecimento divergente.")
        def diferencas(antes, depois, chaves):
            return {k: {"delta": round(depois[k] - antes[k], 4),
                        "pct": round((depois[k] - antes[k]) * 100 / antes[k], 3) if antes[k] else None}
                    for k in chaves}
        antes, depois = resultado["antes"], resultado["depois"]
        resultado["diferencas"] = {
            nome: diferencas(antes["cenarios"][nome], depois["cenarios"][nome], METRICAS) for nome in CENARIOS
        }
        resultado["diferencasTempo"] = diferencas(antes["tempos"], depois["tempos"], antes["tempos"])
    return resultado


def retencao(raiz):
    """Diagnóstico adicional. Nunca agrega uma execução curta às medições comparativas."""
    info = ler(raiz / "ambiente.json")
    auto = ler(raiz / "autoteste.json")
    saida = ler(raiz / "saida.json")
    exigir(info["versao"] == "depois" and info["rapido"] and not info["captura"],
           "O diagnóstico exige execução curta independente do cliente nativo.")
    exigir(auto["ok"] and not saida["orfaos"], "Término incorreto na análise de retenção.")
    eventos = ler(raiz / "estado.json")["eventos"]
    ciclos = [e["valor"] for e in eventos if e["fase"] == "ciclo"]
    exigir(len(ciclos) in (60, 120, 180, 240) and ciclos == list(range(1, len(ciclos) + 1)),
           "A sequência de ciclos ficou incompleta.")
    memoria = [e for e in eventos if e["fase"].startswith("memoria-")]
    exigir([m["fase"] for m in memoria] == [f"memoria-{n}" for n in range(1, len(ciclos) + 3)],
           "Ausência de contadores do CLR.")
    exigir(memoria[-2]["utc"] - memoria[-3]["utc"] >= 59900,
           "O retorno a Relatórios não completou 60 segundos.")
    exigir(not memoria[-1]["valor"]["paginas"] and not memoria[-1]["valor"]["historicos"],
           "Persistem referências à interface após a coleta.")
    arquivo = raiz / "amostras.jsonl"
    amostras = []
    with arquivo.open(encoding="utf-8") as linhas:
        for linha in linhas:
            dado = json.loads(linha)
            if dado["incompletos"] or not dado["processos"]:
                continue
            exigir(not any(p["tipo"] == "thunderbird" for p in dado["processos"]), "Legado iniciado.")
            principal = [p for p in dado["processos"] if p["tipo"] == "editor"]
            exigir(len(principal) == 1, "Processo do Editor ausente ou repetido.")
            amostras.append((dado["utc"], {
                "totalMiB": sum(p["residente"] for p in dado["processos"]) / 1048576,
                "editorMiB": principal[0]["residente"] / 1048576,
                "comprometidaEditorMiB": principal[0]["privada"] / 1048576,
                "processos": len(dado["processos"]),
            }))
    horarios = [a[0] for a in amostras]
    exigir(horarios == sorted(horarios), "Horário das amostras fora de ordem.")
    def observacao(evento, depois=False):
        indice = bisect_right(horarios, evento["utc"]) - (0 if depois else 1)
        exigir(0 <= indice < len(amostras) and abs(evento["utc"] - horarios[indice]) <= 2000,
               "Ausência de leitura próxima ao ciclo.")
        valores = evento["valor"]
        mibs = {"gerenciada", "alocada", "totalDoHeap", "comprometidaDoGC", "fragmentos"}
        return {**amostras[indice][1], **{k: v for k, v in valores.items() if k not in mibs},
                **{k + "MiB": valores[k] / 1048576 for k in sorted(mibs)}}
    def arredondar(dados):
        return {k: round(v, 3) for k, v in dados.items()}
    pontos = [observacao(e) for e in memoria[:-2]]
    blocos = []
    for indice in range(0, len(ciclos), 30):
        trecho = pontos[indice:indice+30]
        mediana = {chave: statistics.median(p[chave] for p in trecho) for chave in pontos[0]}
        pico = {chave: max(p[chave] for p in trecho) for chave in pontos[0]}
        blocos.append({"ate": indice + 30, "mediana": arredondar(mediana), "pico": arredondar(pico)})
    return {
        "ambiente": info, "blocos": blocos,
        "apos60Segundos": arredondar(observacao(memoria[-2])),
        "aposColeta": arredondar(observacao(memoria[-1], True)),
        "segundaSessao": saida.get("segundaSessao")
    }


if __name__ == "__main__":
    cli = argparse.ArgumentParser(description=__doc__)
    cli.add_argument("pastas", nargs="+", type=Path)
    cli.add_argument("--saida", type=Path)
    cli.add_argument("--retencao", action="store_true")
    args = cli.parse_args()
    if args.retencao and len(args.pastas) != 1:
        cli.error("Use uma única pasta do ensaio de retenção.")
    resumo = retencao(args.pastas[0]) if args.retencao else comparar([medir(d) for d in args.pastas])
    if args.saida:
        with args.saida.open("x", encoding="utf-8") as destino:
            json.dump(resumo, destino, ensure_ascii=False, indent=2)
    if args.retencao:
        for bloco in resumo["blocos"]:
            print(bloco["ate"], "ciclos", bloco["mediana"])
        print("Após 60s", resumo["apos60Segundos"])
        print("Após coleta", resumo["aposColeta"])
    for versao in ("antes", "depois"):
        if versao in resumo:
            print(versao, json.dumps(resumo[versao]["cenarios"], indent=2))
            print("tempos", resumo[versao]["tempos"])
            if versao == "depois":
                total = len(resumo[versao]["rodadas"])
                confirmados = resumo[versao]["avisosConfirmadosWindows"]
                print(f"Avisos confirmados na Central de Notificações do Windows em {confirmados}/{total} rodadas.")
                if confirmados != total:
                    print("A medição só comprova IMAP, selo e destino nas rodadas sem confirmação do Windows.")
