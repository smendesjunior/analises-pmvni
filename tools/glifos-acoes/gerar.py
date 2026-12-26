"""Glifos das ações das telas iniciais (Despachos, Relatórios e E-mail), na linguagem dos ícones do trilho (Recursos/Modulos26): vidro lustroso e
saturado, borda interna clara, reflexo diagonal na metade de cima, sombra colorida suave, frentes de vidro transparente (vê-se o que está
atrás, sem desfoque) e linhas em pílulas de vidro em relevo. A pasta segue a de Processos do trilho.

Gera os SVG (viewBox 64) em tools/glifos-acoes/svg e os PNG em src/Pmvni.App/Recursos/Acoes48/<nome>.scale-<n>.png, cada escala
rasterizada direto do vetor (48 DIP: 48, 60, 72, 84, 96, 108, 120, 144 e 192 px), pelo Edge sem janela, com fundo transparente.

Uso:  python -I tools/glifos-acoes/gerar.py   (precisa do Pillow e do Microsoft Edge)
Para gerar apenas alguns glifos, acrescente os nomes sem a extensão, separados por espaço.
"""
from __future__ import annotations

import pathlib
import shutil
import subprocess
import sys
import tempfile

RAIZ = pathlib.Path(__file__).resolve().parents[2]
SVG_DIR = RAIZ / "tools" / "glifos-acoes" / "svg"
PNG_DIR = RAIZ / "src" / "Pmvni.App" / "Recursos" / "Acoes48"
ESCALAS = {100: 48, 125: 60, 150: 72, 175: 84, 200: 96, 225: 108, 250: 120, 300: 144, 400: 192}
EDGE = pathlib.Path(r"C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe")

# (claro, médio, escuro) saturados, como os do trilho.
CORES = {
    "azul":     ("#3FC0FF", "#1F7FF2", "#1440D0"),
    "roxo":     ("#C98BFF", "#9446F2", "#5E1FCB"),
    "laranja":  ("#FFB739", "#FF8A1E", "#E8501A"),
    "dourado":  ("#FFF08A", "#FFC62E", "#F08A10"),
    "verde":    ("#45E0A6", "#12B377", "#087A57"),
    "ciano":    ("#5BDDFF", "#18A9F0", "#1166D6"),
    "turquesa": ("#52EAD3", "#0FB6A4", "#077A80"),
    "magenta":  ("#EE8CFF", "#BC45F0", "#7A1ED6"),
    "lavanda":  ("#F4E8FF", "#DABDFF", "#B386F4"),
}


def defs_cor(p: str, cor: str, opacidade: float = 1.0) -> str:
    claro, medio, escuro = CORES[cor]
    o = opacidade
    return f"""
    <linearGradient id="{p}-face" x1="0" y1="0" x2="0.8" y2="1">
      <stop offset="0" stop-color="{claro}" stop-opacity="{o}"/><stop offset=".48" stop-color="{medio}" stop-opacity="{o}"/>
      <stop offset="1" stop-color="{escuro}" stop-opacity="{o}"/></linearGradient>
    <linearGradient id="{p}-pilula" x1="0" y1="0" x2="0" y2="1">
      <stop offset="0" stop-color="#FFFFFF" stop-opacity=".97"/><stop offset="1" stop-color="{claro}" stop-opacity=".9"/></linearGradient>
    <filter id="{p}-sombra" x="-35%" y="-30%" width="170%" height="175%" color-interpolation-filters="sRGB">
      <feDropShadow dx="0" dy="2" stdDeviation="1.8" flood-color="{escuro}" flood-opacity=".38"/></filter>
    <filter id="{p}-relevo" x="-30%" y="-40%" width="160%" height="200%" color-interpolation-filters="sRGB">
      <feDropShadow dx="0" dy=".7" stdDeviation=".45" flood-color="{escuro}" flood-opacity=".5"/></filter>"""


DEFS_GERAIS = """
    <linearGradient id="reflexo" x1="0" y1="0" x2="0" y2="1">
      <stop offset="0" stop-color="#FFFFFF" stop-opacity=".4"/><stop offset="1" stop-color="#FFFFFF" stop-opacity=".05"/></linearGradient>
    <linearGradient id="aro" x1="0" y1="0" x2="0.25" y2="1">
      <stop offset="0" stop-color="#FFFFFF" stop-opacity=".9"/><stop offset=".55" stop-color="#FFFFFF" stop-opacity=".22"/>
      <stop offset="1" stop-color="#FFFFFF" stop-opacity=".6"/></linearGradient>"""


def vidro(p: str, forma: str, id_: str, reflexo: str, preenchimento: str | None = None, aro: float = 1.9, sombra: bool = True) -> str:
    """Uma peça de vidro lustroso: sombra colorida, degradê, reflexo diagonal, borda interna clara e contorno fino."""
    escuro = "#000000"
    return f"""<g>
      <path d="{forma}" fill="{preenchimento or f'url(#{p}-face)'}" {'filter="url(#' + p + '-sombra)"' if sombra else ''}/>
      <clipPath id="{id_}"><path d="{forma}"/></clipPath>
      <g clip-path="url(#{id_})">
        <path d="{reflexo}" fill="url(#reflexo)"/>
        <path d="{forma}" fill="none" stroke="url(#aro)" stroke-width="{aro}"/>
      </g>
      <path d="{forma}" fill="none" stroke="{escuro}" stroke-opacity=".08" stroke-width=".6"/>
    </g>"""


def pilulas(p: str, linhas: list[tuple[float, float, float]], altura: float = 3.8) -> str:
    """Linhas de texto em pílulas de vidro em relevo (x, y, largura)."""
    return f'<g filter="url(#{p}-relevo)">' + "".join(
        f'<rect x="{x}" y="{y}" width="{w}" height="{altura}" rx="{altura / 2}" fill="url(#{p}-pilula)" stroke="#FFFFFF" stroke-opacity=".9" stroke-width=".6"/>'
        for x, y, w in linhas) + "</g>"


DOC = "M18 5H35L48 18V51Q48 57 42 57H18Q12 57 12 51V11Q12 5 18 5Z"
DOC_DOBRA = "M35 5L48 18H40Q35 18 35 13Z"
DOC_REFLEXO = "M8 1H54V24Q32 27 8 47Z"
LINHAS_DOC = [(18.5, 26, 22), (18.5, 33.5, 22), (18.5, 41, 14)]


def documento(p: str, id_: str, linhas: bool = True) -> str:
    dobra = f"""<path d="{DOC_DOBRA}" fill="#FFFFFF" fill-opacity=".55"/>
      <path d="{DOC_DOBRA}" fill="none" stroke="#FFFFFF" stroke-opacity=".9" stroke-width=".9" stroke-linejoin="round"/>"""
    return vidro(p, DOC, id_, DOC_REFLEXO) + dobra + (pilulas(p, LINHAS_DOC) if linhas else "")


def placa(p: str, cx: float, cy: float, r: float, simbolo: str) -> str:
    """Placa redonda de vidro lustroso (levemente transparente) com o símbolo em branco, em relevo."""
    forma = f"M{cx - r} {cy}A{r} {r} 0 1 0 {cx + r} {cy}A{r} {r} 0 1 0 {cx - r} {cy}Z"
    reflexo = f"M{cx - r - 2} {cy - r - 2}H{cx + r + 2}V{cy - r * .15}Q{cx} {cy + r * .05} {cx - r - 2} {cy + r * .3}Z"
    return (vidro(p, forma, f"{p}-placa", reflexo, aro=2.2)
            + f'<g filter="url(#{p}-relevo)" transform="translate({cx - 47} {cy - 46})">{simbolo}</g>')


def svg(nome: str, corpo: str, defs: str) -> str:
    return (f'<svg xmlns="http://www.w3.org/2000/svg" width="64" height="64" viewBox="0 0 64 64">'
            f'<title>{nome}</title><defs>{DEFS_GERAIS}{defs}</defs>{corpo}</svg>')


TRACO = 'fill="none" stroke="#FFFFFF" stroke-width="2.9" stroke-linecap="round" stroke-linejoin="round"'
MAIS = f'<path d="M47 40V52M41 46H53" {TRACO}/>'
CHECK = f'<path d="M41.3 46.2L45.3 50.1L52.7 42.2" {TRACO}/>'
SETA_SAI = f'<path d="M42.6 50.4L51.4 41.6M44.6 41.4H51.6V48.4" {TRACO}/>'
SETA_VOLTA = f'<path d="M51.8 40.4V43.6Q51.8 47.2 48.2 47.2H41.8M45.2 43.8L41.8 47.2L45.2 50.6" {TRACO}/>'
SETA_IMPORTAR = f'<path d="M47 39.6V48.5M42.8 44.5L47 48.7L51.2 44.5M41.6 52.5H52.4" {TRACO}/>'
# 2026-12-06: Comparar projetos: duas setas opostas (um projeto ao lado do outro).
COMPARAR = f'<path d="M41.4 42.6H52.2M49 39.4L52.2 42.6L49 45.8M52.6 49.4H41.8M45 46.2L41.8 49.4L45 52.6" {TRACO}/>'
BRILHO_IA = ('<path d="M47 39.4Q48.1 44.9 53.6 46Q48.1 47.1 47 52.6Q45.9 47.1 40.4 46Q45.9 44.9 47 39.4Z" fill="#FFFFFF"/>'
             '<path d="M52.7 37Q53.1 38.9 55 39.3Q53.1 39.7 52.7 41.6Q52.3 39.7 50.4 39.3Q52.3 38.9 52.7 37Z" fill="#FFFFFF"/>')


def doc_com_placa(nome: str, cor_doc: str, cor_placa: str, simbolo: str) -> str:
    defs = defs_cor("d", cor_doc) + defs_cor("v", cor_placa, .94)
    corpo = f'<g transform="translate(-3 -1)">{documento("d", "doc")}{placa("v", 47, 46, 12.5, simbolo)}</g>'
    return svg(nome, corpo, defs)


# Pasta de Processos do trilho: fundo laranja com aba, duas folhas claras e a frente de vidro transparente (amarelo à esquerda, rosado e
# mais transparente à direita), com reflexo em curva e bordas brilhantes; a frente pende um pouco para a frente.
PASTA_FUNDO = "M7 16Q7 10 13 10H23Q25.8 10 27.6 12.2L30.4 15.4H50Q56 15.4 56 21.4V47Q56 53 50 53H13Q7 53 7 47Z"
PASTA_FRENTE = "M5.2 29Q5 24 10 24H53.4Q58.4 24 57.8 29L55.4 47.6Q54.6 53 49 53H13.6Q8 53 7.4 47.6Z"
PASTA_REFLEXO = "M2 20H62V31Q46 28 33 37Q20 46 2 44Z"


def defs_pasta() -> str:
    return """
    <linearGradient id="pasta-fundo" x1="0" y1="0" x2="1" y2="0.7">
      <stop offset="0" stop-color="#FFA000"/><stop offset=".6" stop-color="#F57A12"/><stop offset="1" stop-color="#DC4330"/></linearGradient>
    <linearGradient id="pasta-frente" x1="0" y1="0.2" x2="1" y2="0.8">
      <stop offset="0" stop-color="#FFB800" stop-opacity=".97"/><stop offset=".5" stop-color="#FF961F" stop-opacity=".9"/>
      <stop offset="1" stop-color="#F2604E" stop-opacity=".74"/></linearGradient>
    <linearGradient id="folha" x1="0" y1="0" x2="0.6" y2="1">
      <stop offset="0" stop-color="#FFFFFF"/><stop offset="1" stop-color="#FAD3C8"/></linearGradient>
    <filter id="pasta-sombra" x="-30%" y="-30%" width="160%" height="175%" color-interpolation-filters="sRGB">
      <feDropShadow dx="0" dy="2" stdDeviation="1.8" flood-color="#C2410C" flood-opacity=".36"/></filter>"""


def pasta(dentro: str = "") -> str:
    fundo = vidro("pasta", PASTA_FUNDO, "pasta-fundo-clip", "M2 6H60V14Q30 18 2 30Z", preenchimento="url(#pasta-fundo)", aro=2.2)
    fundo = fundo.replace('filter="url(#pasta-sombra)"', 'filter="url(#pasta-sombra)"')
    folhas = ('<rect x="13.5" y="15" width="35" height="24" rx="3" fill="url(#folha)" stroke="#FFFFFF" stroke-width=".8"/>'
              '<rect x="11" y="19" width="35" height="22" rx="3" fill="url(#folha)" stroke="#FFFFFF" stroke-width=".8"/>')
    frente = vidro("pasta", PASTA_FRENTE, "pasta-frente-clip", PASTA_REFLEXO, preenchimento="url(#pasta-frente)", aro=2.4, sombra=False)
    return fundo + folhas + dentro + frente


def correcao() -> str:
    defs = defs_cor("d", "laranja") + defs_cor("l", "dourado", .95) + """
    <linearGradient id="ponta" x1="0" y1="0" x2="1" y2="0"><stop offset="0" stop-color="#FFF7E6"/><stop offset="1" stop-color="#FFD9A3"/></linearGradient>"""
    corpo_lapis = "M-5 -16H5V12H-5Z"
    lapis = f"""<g transform="translate(44 36) rotate(40)">
        {vidro("l", corpo_lapis, "lapis", "M-6 -20H0V14H-6Z", aro=2)}
        <path d="M-5 -16H5V-19Q5 -23 1 -23H-1Q-5 -23 -5 -19Z" fill="url(#d-face)" stroke="#FFFFFF" stroke-opacity=".8" stroke-width=".8"/>
        <path d="M-5 12H5L0 21.5Z" fill="url(#ponta)" stroke="#FFFFFF" stroke-opacity=".8" stroke-width=".6" stroke-linejoin="round"/>
        <path d="M-1.7 18.3H1.7L0 21.5Z" fill="#7A4A1E"/>
      </g>"""
    linhas = [(18.5, 26, 22), (18.5, 33.5, 15), (18.5, 41, 10)]
    corpo = (f'<g transform="translate(-4 0)">{vidro("d", DOC, "doc", DOC_REFLEXO)}'
             f'<path d="{DOC_DOBRA}" fill="#FFFFFF" fill-opacity=".55" stroke="#FFFFFF" stroke-opacity=".9" stroke-width=".9"/>'
             f'{pilulas("d", linhas)}{lapis}</g>')
    return svg("Correção", corpo, defs)


def uso_geral() -> str:
    """Duas camadas: a capa roxa e, na frente, uma folha de vidro lavanda translúcida com as linhas (como o ícone de Despachos)."""
    defs = defs_cor("d", "roxo") + defs_cor("f", "lavanda", .78)
    capa = "M16 5H42Q48 5 48 11V49Q48 55 42 55H16Q10 55 10 49V11Q10 5 16 5Z"
    folha = "M21 11H39L50 22V53Q50 58 45 58H21Q16 58 16 53V16Q16 11 21 11Z"
    corpo = (vidro("d", capa, "capa", "M6 1H52V18Q30 22 6 40Z")
             + vidro("f", folha, "folha", "M12 7H54V26Q32 29 12 47Z", aro=2.2)
             + '<path d="M39 11L50 22H43Q39 22 39 18Z" fill="#FFFFFF" fill-opacity=".7" stroke="#FFFFFF" stroke-width=".8"/>'
             + pilulas("d", [(21.5, 30, 20), (21.5, 37.5, 20), (21.5, 45, 13)], altura=3.6))
    return svg("Uso geral", corpo, defs)


def pasta_com_placa(nome: str, cor_placa: str, simbolo: str) -> str:
    defs = defs_pasta() + defs_cor("v", cor_placa, .94)
    corpo = f'<g transform="translate(-3 -3)">{pasta()}{placa("v", 48.5, 48.5, 12, simbolo)}</g>'
    return svg(nome, corpo, defs)


def abrir() -> str:
    """A pasta de Processos com um relatório azul saindo de dentro (o .rpmvni que se abre)."""
    defs = defs_pasta() + defs_cor("d", "azul")
    doc = "M27 8H39L46 15V38H27Z"
    dentro = (vidro("d", doc, "doc-dentro", "M24 5H50V16Q38 18 24 28Z", aro=1.8, sombra=False)
              + '<path d="M39 8L46 15H41Q39 15 39 13Z" fill="#FFFFFF" fill-opacity=".7"/>'
              + pilulas("d", [(30, 18, 12), (30, 23.5, 9)], altura=3))
    return svg("Abrir relatório", pasta(dentro), defs)


def adicionar_conta() -> str:
    """Envelope azul com abas sobrepostas, reflexo e placa verde de adição."""
    defs = defs_cor("e", "azul") + defs_cor("a", "ciano", .84) + defs_cor("v", "verde", .96)
    fundo = "M12 10H49Q56 10 56 17V42Q56 49 49 49H12Q5 49 5 42V17Q5 10 12 10Z"
    aba = "M5.6 14.2Q7 10 12 10H49Q54 10 55.4 14.2L34.2 30.7Q30.5 33.6 26.8 30.7Z"
    corpo = (vidro("e", fundo, "envelope", "M3 7H59V26Q34 23 3 42Z", aro=2.3)
             + '<path d="M7 45.5L24.7 29.1M54 45.5L36.3 29.1" fill="none" stroke="url(#aro)" stroke-width="1.7"/>'
             + vidro("a", aba, "aba", "M3 8H58V12Q31 14 16 29Z", aro=1.6, sombra=False)
             + f'<path d="M6.7 15L26.8 30.7Q30.5 33.6 34.2 30.7L54.3 15" {TRACO} filter="url(#e-relevo)"/>'
             + placa("v", 47, 45.5, 12.5, MAIS))
    return svg("Adicionar conta", corpo, defs)


ICONES = {
    "correio-adicionar-conta": adicionar_conta,
    "correio-importar-perfil": lambda: pasta_com_placa("Importar perfil", "roxo", SETA_IMPORTAR),
    "despacho-correcao": correcao,
    "despacho-aprovacao": lambda: doc_com_placa("Aprovação", "verde", "verde", CHECK),
    "despacho-retirada": lambda: pasta_com_placa("Retirada de processos/projetos", "azul", SETA_SAI),
    "despacho-devolucao": lambda: pasta_com_placa("Devolução de processos/projetos", "turquesa", SETA_VOLTA),
    "despacho-uso-geral": uso_geral,
    "relatorio-novo": lambda: doc_com_placa("Novo relatório", "azul", "ciano", MAIS),
    "relatorio-abrir": abrir,
    "relatorio-importar-ia": lambda: doc_com_placa("Importar análise da IA", "roxo", "magenta", BRILHO_IA),
    "relatorio-comparar": lambda: doc_com_placa("Comparar projetos", "turquesa", "verde", COMPARAR),
    # 2026-12-06: Emitir projeto aprovado (antes na aba Arquivo da faixa): folha dourada com o visto verde.
    "relatorio-emitir-aprovado": lambda: doc_com_placa("Emitir projeto aprovado", "dourado", "verde", CHECK),
}


def rasterizar(svg_path: pathlib.Path, px: int, destino: pathlib.Path, perfil: pathlib.Path) -> None:
    html = svg_path.with_suffix(f".{px}.html")
    html.write_text(f'<!doctype html><html><body style="margin:0;background:transparent;overflow:hidden">'
                    f'<img src="{svg_path.name}" width="{px}" height="{px}" style="display:block"></body></html>', encoding="utf-8")
    try:
        subprocess.run([str(EDGE), "--headless=new", "--disable-gpu", "--hide-scrollbars", "--force-device-scale-factor=1",
                        "--default-background-color=00000000", f"--user-data-dir={perfil}", f"--window-size={px},{px}",
                        f"--screenshot={destino}", html.as_uri()], check=True, capture_output=True, timeout=60)
    finally:
        html.unlink(missing_ok=True)


def main() -> int:
    from PIL import Image
    nomes = list(dict.fromkeys(sys.argv[1:] or ICONES))
    for nome in nomes:
        if nome not in ICONES:
            print(f"Glifo desconhecido: {nome}", file=sys.stderr)
            return 1
    SVG_DIR.mkdir(parents=True, exist_ok=True)
    PNG_DIR.mkdir(parents=True, exist_ok=True)
    perfil = pathlib.Path(tempfile.mkdtemp(prefix="glifos-edge-"))
    try:
        for nome in nomes:
            caminho = SVG_DIR / f"{nome}.svg"
            caminho.write_text(ICONES[nome](), encoding="utf-8")
            for escala, px in ESCALAS.items():
                destino = PNG_DIR / f"{nome}.scale-{escala}.png"
                rasterizar(caminho, px, destino, perfil)
                with Image.open(destino) as im:
                    if im.size != (px, px) or im.mode != "RGBA" or im.getextrema()[3][0] != 0:
                        print(f"ERRO {destino.name}: {im.size} {im.mode} {im.getextrema()}")
                        return 1
            print(nome, "ok")
    finally:
        shutil.rmtree(perfil, ignore_errors=True)
    return 0


if __name__ == "__main__":
    sys.exit(main())
