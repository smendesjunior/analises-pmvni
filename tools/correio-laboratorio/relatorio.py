"""Converte a comparação já validada em tabelas Markdown e um painel local sem rede."""

import argparse
from html import escape
from pathlib import Path
import re
from statistics import median

from resumir import exigir, ler


VERSOES = ("antes", "depois")
ETAPAS = {
    "sem": "Relatórios", "fundo": "Em segundo plano", "caixa": "Entrada",
    "conversa": "Conversa", "composicao": "Composição", "retorno": "Retorno",
}
TEMPOS = {"iniciarMs": "Primeiro selo", "seloMs": "Atualização do selo",
          "listaMs": "Lista utilizável", "conversaMs": "Abertura da conversa"}
RETENCAO = "Diagnóstico adicional de retenção no Editor nativo"


def numero(n, casas=2, sinal=False):
    if n is None:
        return "—"
    casas = (0 if float(n).is_integer() else 1) if casas is None else casas
    valor = round(n, casas) or 0
    return (("+" if sinal and valor > 0 else "") + f"{valor:.{casas}f}").replace(".", ",")


def variacao(n):
    return numero(n, 1, True) + "%" if n is not None else "—"


def versao(r, v):
    return r[v]["rodadas"][0]["ambiente"]["editor"]


def tabelas(r, retencao=None):
    """Produz textos e células compartilhados pelas saídas HTML e Markdown."""
    def comparacao(cenario, metrica, precisao):
        a, b = (r[v]["cenarios"][cenario][metrica] for v in VERSOES)
        dif = r["diferencas"][cenario][metrica]
        return [numero(a, precisao), numero(b, precisao), numero(dif["delta"], precisao, True), variacao(dif["pct"])]

    cabecalho = ["Etapa", "Antes", "Depois", "Diferença", "Variação", "Pico antes", "Pico depois", "Δ pico", "Δ pico (%)"]
    for titulo, metrica, pico, casas in [
        ("RAM privada residente, em MiB", "residenteMiB", "picoMiB", 2),
        ("Memória privada comprometida, em MiB", "comprometidaMiB", "picoComprometidaMiB", 2),
        ("Processos na árvore do Editor", "processos", "picoProcessos", None),
    ]:
        yield titulo, cabecalho, [
            [nome] + comparacao(k, metrica, casas) + comparacao(k, pico, casas) for k, nome in ETAPAS.items()
        ]
    yield "Custo adicional sobre Relatórios e CPU em repouso", [
        "Etapa", "Antes (MiB)", "Depois (MiB)", "Δ MiB", "Variação", "CPU antes (%)",
        "CPU depois (%)", "Δ p.p.", "Variação da CPU"
    ], [[nome] + comparacao(k, "adicionalMiB", 2) + comparacao(k, "cpuPct", 4) for k, nome in ETAPAS.items()]

    yield "Variação entre rodadas, em MiB", ["Etapa", "Intervalo anterior", "Intervalo nativo"], [
        [nome] + [" a ".join(numero(x) for x in r[v]["cenarios"][k]["faixaMiB"]) for v in VERSOES]
        for k, nome in ETAPAS.items()
    ]
    linhas = []
    for v in VERSOES:
        rodadas = r[v]["rodadas"]
        for tipo in ("editor", "thunderbird", "webview2", "auxiliar"):
            origens = [median(x["cenarios"][k]["origensMiB"][tipo] for x in rodadas) for k in ETAPAS]
            if any(origens):
                rotulo = {"editor": "Editor", "thunderbird": "Thunderbird", "webview2": "WebView2", "auxiliar": "Auxiliar"}
                linhas.append([f"{versao(r, v)} · {rotulo[tipo]}"] + [numero(x) for x in origens])
    yield "RAM por origem, em MiB", ["Versão e grupo", *ETAPAS.values()], linhas

    linhas = []
    for chave, nome in TEMPOS.items():
        a, b = (r[v]["maioresTempos"][chave] for v in VERSOES)
        dif = r["diferencasTempo"][chave]
        linhas.append([nome, *(numero(r[v]["tempos"][chave], None) for v in VERSOES),
                       numero(dif["delta"], None, True), variacao(dif["pct"]),
                       str(a), str(b), numero(b - a, None, True), variacao((b - a) * 100 / a if a else None)])
    yield "Tempos no servidor local, em milissegundos", [
        "Etapa", "Antes", "Depois", "Δ ms", "Variação", "Maior antes", "Maior depois", "Δ máximos", "Δ máximos (%)"
    ], linhas
    yield "Tempos individuais e controle da coleta", [
        "Versão", "Rodada", "Extração", "Primeiro selo", "Atualização", "Lista", "Conversa", "Amostras", "Descartadas"
    ], [[versao(r, v), str(i), x["ambiente"]["extracao"], *(str(x["tempos"][k]) for k in TEMPOS),
         str(x["amostras"]), str(x["descartadas"])]
        for v in VERSOES for i, x in enumerate(r[v]["rodadas"], 1)]

    linhas = []
    for v in VERSOES:
        for i, x in enumerate(r[v]["rodadas"], 1):
            s = x["servidorAntesDe"]["abrir-conversa"]
            linhas.append([versao(r, v), str(i), *(str(s.get(chave, 0)) if s is not None else "—" for chave in (
                "envelopes", "corpos", "bytesCorpo", "previas", "bytesPrevia", "maiorPrevia"))])
    yield "Leituras IMAP acumuladas antes da primeira conversa", [
        "Versão", "Rodada", "Envelopes", "Seções", "Bytes", "Prévias", "Bytes de prévia", "Maior prévia (B)"
    ], linhas
    yield "RAM privada após os ciclos de abertura e fechamento, em MiB", [
        "Versão", "Ciclos 1–5", "6–10", "11–15", "16–20", "21–25", "26–30", "Após 60 s"
    ], [[versao(r, v), *(numero(x) for x in r[v]["ciclosEmBlocosDeCincoMiB"]),
         numero(r[v]["cenarios"]["retorno"]["residenteMiB"])] for v in VERSOES]
    if retencao:
        linhas = [(f"{b['ate'] - 29}–{b['ate']}", b["mediana"]) for b in retencao["blocos"]]
        linhas.extend([("Após 60 s", retencao["apos60Segundos"]), ("Após coleta", retencao["aposColeta"])])
        yield RETENCAO, [
            "Ciclos", "RAM total (MiB)", "RAM do Editor (MiB)", "Comprometida do Editor (MiB)",
            "Gerenciada (MiB)", "Identificadores", "GDI", "USER", "Páginas vivas", "Históricos vivos"
        ], [[nome, *(numero(x[k]) for k in ("totalMiB", "editorMiB", "comprometidaEditorMiB", "gerenciadaMiB")),
             *(numero(x[k], None) for k in ("identificadores", "gdi", "user", "paginas", "historicos"))]
            for nome, x in linhas]

    yield "Identificação das coletas", ["Versão", "Rodada", "SHA-256 de amostras.jsonl"], [
        [versao(r, v), str(i), x["sha256Coleta"]] for v in VERSOES for i, x in enumerate(r[v]["rodadas"], 1)
    ]
    yield "Executáveis da medição", ["Versão", "SHA-256 do executável instrumentado"], [
        [versao(r, v), r[v]["rodadas"][0]["ambiente"]["sha256"]] for v in VERSOES
    ]


def markdown(conteudo):
    def linha(celulas):
        return "| " + " | ".join(celulas) + " |"

    for titulo, cabecalho, linhas in conteudo:
        yield f"### {titulo}\n"
        yield linha(cabecalho)
        yield "|---|" + "---:|" * (len(cabecalho) - 1)
        for valores in linhas:
            yield linha(valores)
        yield ""


def tabela_html(titulo, cabecalho, linhas):
    colunas = "".join(f'<th scope="col">{escape(x)}</th>' for x in cabecalho)
    corpo = []
    for rotulo, *valores in linhas:
        dados = "".join(f"<td>{escape(x)}</td>" for x in valores)
        corpo.append(f'<tr><th scope="row">{escape(rotulo)}</th>{dados}</tr>')
    tabela = (f'<div class="tabela" tabindex="0"><table aria-label="{escape(titulo)}">'
              f'<thead><tr>{colunas}</tr></thead><tbody>{"".join(corpo)}</tbody></table></div>')
    if titulo == RETENCAO:
        ciclos = (len(linhas) - 2) * 30
        return (f'<section class="retencao"><h2>Ensaio de {ciclos} ciclos no Editor nativo</h2>'
                '<p>Esta rodada independente acompanha o consumo ao alternar os módulos. '
                'Cada linha reúne as medianas de 30 ciclos. A RAM total inclui os auxiliares. '
                'As demais colunas medem apenas o processo do Editor.</p>'
                f'{tabela}<p class="nota">As duas últimas leituras ocorrem após um minuto de repouso '
                'e depois da coleta de lixo forçada para o diagnóstico.</p></section>')
    return f'<details><summary>{escape(titulo)}</summary>{tabela}</details>'


def barras(r, titulo, chave, casas=2):
    limite = max(r[v]["cenarios"][k][chave] for v in VERSOES for k in ETAPAS) or 1
    yield f'<div class="barras" id="{chave}"><h3>{escape(titulo)}</h3>'
    for k, nome in ETAPAS.items():
        df = r["diferencas"][k][chave]
        delta = numero(df["delta"], casas, True)
        yield f'<div class="linha"><span>{nome}</span><div class="par">'
        for v in VERSOES:
            valor = r[v]["cenarios"][k][chave]
            yield (f'<div class="barra {v}"><i style="width:{valor * 100 / limite:.3f}%"></i>'
                   f'<span class="leitor">{v} </span><b>{numero(valor, casas)}</b></div>')
        yield f'</div><span class="delta">{delta}<small>{variacao(df["pct"])}</small></span></div>'
    yield "</div>"


def curva(r):
    """Mesmo eixo para os dois clientes. Cada ponto usa a mediana daquele ciclo."""
    pontos = {v: [median(p) for p in zip(*(x["ciclosMiB"] for x in r[v]["rodadas"]))] for v in VERSOES}
    teto = 100 * (int(max(max(valores) for valores in pontos.values()) / 100) + 1)
    yield ('<svg viewBox="0 0 900 285" role="img" aria-label="RAM privada em MiB ao fim de cada ciclo. '
           'Os valores em blocos de cinco ciclos estão na tabela de RAM privada.">')
    for i in range(5):
        y = 244 - 55 * i
        yield f'<path d="M58 {y}H880"/><text x="46" y="{y + 5}" text-anchor="end">{teto*i//4}</text>'
    for v in VERSOES:
        linha = []
        for i, n in enumerate(pontos[v]):
            x, y = 58 + i * 822 / 29, 244 - n * 220 / teto
            linha.append(f"{x:.1f},{y:.1f}")
            if v == "antes" and (not i or (i+1) % 5 == 0):
                yield f'<text x="{x:.1f}" y="270" text-anchor="middle">{i+1}</text>'
        yield f'<polyline class="{v}" points="{" ".join(linha)}"/>'
        for i, par in enumerate(linha):
            x, y = par.split(",")
            dica = f"{versao(r, v)} · Ciclo {i+1} · {numero(pontos[v][i])} MiB"
            yield f'<circle class="{v}" cx="{x}" cy="{y}" r="4"><title>{escape(dica)}</title></circle>'
    yield "</svg>"


def painel(r, conteudo):
    marcador = Path(__file__).with_name("painel.html").read_text(encoding="utf-8")
    fundo = r["diferencas"]["fundo"]["residenteMiB"]
    n = len(r["depois"]["rodadas"])
    confirmados = r["depois"]["avisosConfirmadosWindows"]
    indicadores = [("RAM", "residenteMiB", 2), ("Pico", "picoMiB", 2),
                   ("Memória comprometida", "comprometidaMiB", 2), ("CPU", "cpuPct", 4),
                   ("Processos", "processos", None)]
    campos = {
        "versaoAnterior": escape(versao(r, "antes")), "versaoNativa": escape(versao(r, "depois")),
        "rodadas": str(n), "avisos": f"{confirmados}/{n}",
        "anterior": numero(r["antes"]["cenarios"]["fundo"]["residenteMiB"]),
        "atual": numero(r["depois"]["cenarios"]["fundo"]["residenteMiB"]),
        "diferenca": numero(fundo["delta"], 2, True), "variacao": variacao(fundo["pct"]),
        "controle": ("" if confirmados == n else
                     '<p class="ressalva">Série diagnóstica. Há rodadas sem confirmação do alerta do Windows.</p>'),
        "barras": "".join("".join(barras(r, *indicador)) for indicador in indicadores),
        "curva": "".join(curva(r)),
        "retencao": "".join(tabela_html(*t) for t in conteudo if t[0] == RETENCAO),
        "tabelas": "".join(tabela_html(*t) for t in conteudo if t[0] != RETENCAO),
    }
    return re.sub(r"\{\{(\w+)\}\}", lambda m: campos[m[1]], marcador)


def gerar(resumo, destino, retencao=None):
    n = len(resumo["antes"]["rodadas"])
    exigir(3 <= n == len(resumo["depois"]["rodadas"]), "São necessárias três ou mais rodadas pareadas.")
    for v in VERSOES:
        exigir(re.fullmatch(r"[0-9]+(?:\.[0-9]+){1,3}", versao(resumo, v)), "Versão do Editor inválida.")
        for x in resumo[v]["rodadas"]:
            exigir(x["ambiente"]["extracao"] in ("fria", "quente"), "Extração desconhecida.")
            exigir(len(x["ciclosMiB"]) == 30, "Faltam ciclos na comparação.")
            for chave in (x["ambiente"]["sha256"], x["sha256Coleta"]):
                exigir(re.fullmatch("[0-9a-f]{64}", chave), "Identificador da medição inválido.")
    if retencao:
        exigir(retencao["ambiente"]["sha256"] == resumo["depois"]["rodadas"][0]["ambiente"]["sha256"],
               "A prova de retenção usou outro executável.")
    conteudo = list(tabelas(resumo, retencao))
    arquivos = {"tabelas.md": "\n".join(markdown(conteudo)), "painel.html": painel(resumo, conteudo)}
    destino.mkdir(parents=True, exist_ok=True)
    exigir(not any((destino / nome).exists() for nome in arquivos), "O destino já contém um relatório.")
    for nome, texto in arquivos.items():
        with (destino / nome).open("x", encoding="utf-8", newline="\n") as arquivo:
            arquivo.write(texto)


if __name__ == "__main__":
    cli = argparse.ArgumentParser(description=__doc__)
    cli.add_argument("resumo", type=Path)
    cli.add_argument("--retencao", type=Path)
    cli.add_argument("--destino", type=Path, required=True)
    args = cli.parse_args()
    gerar(ler(args.resumo), args.destino, ler(args.retencao) if args.retencao else None)
