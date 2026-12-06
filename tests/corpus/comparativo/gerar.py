"""Gera o par fictício de projetos do comparativo (tests/corpus/comparativo): arquitetura.pdf e bombeiros.pdf, 2 pranchas cada.

Diferenças de propósito (o resto é igual): na planta do térreo, a escada tem 1,20 m na arquitetura e 1,10 m nos bombeiros, a porta
da cozinha muda de lugar e o projeto de bombeiros acrescenta dois extintores e a rota de fuga; o corte AA é igual nos dois.
Uso: python -I tests/corpus/comparativo/gerar.py   (precisa do Microsoft Edge para imprimir o PDF)
"""
import pathlib
import subprocess
import tempfile

PASTA = pathlib.Path(__file__).resolve().parent
EDGE = pathlib.Path(r"C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe")

CSS = """
@page { size: 420mm 297mm; margin: 0; }
body { margin: 0; font-family: Arial, sans-serif; }
.folha { width: 420mm; height: 297mm; position: relative; page-break-after: always; overflow: hidden; }
svg { position: absolute; left: 10mm; top: 10mm; width: 400mm; height: 277mm; }
"""


def carimbo(titulo: str, prancha: str, disciplina: str) -> str:
    return f"""
    <rect x="2900" y="2350" width="1080" height="400" fill="none" stroke="#000" stroke-width="4"/>
    <text x="2920" y="2410" font-size="34">PROJETO {disciplina}</text>
    <text x="2920" y="2470" font-size="30">RESIDÊNCIA UNIFAMILIAR EXEMPLO (FICTÍCIA)</text>
    <text x="2920" y="2530" font-size="30">RUA DAS PALMEIRAS IMAGINÁRIAS, 100</text>
    <text x="2920" y="2600" font-size="40" font-weight="bold">{titulo}</text>
    <text x="2920" y="2680" font-size="34">PRANCHA {prancha}</text>
    <text x="3600" y="2680" font-size="30">ESCALA 1:50</text>
    """


def planta(escada: str, porta_x: int, bombeiros: bool) -> str:
    extra = ""
    if bombeiros:
        extra = """
        <circle cx="900" cy="700" r="40" fill="#d00"/><text x="960" y="712" font-size="30">EXTINTOR PQS 4 kg</text>
        <circle cx="2100" cy="1500" r="40" fill="#d00"/><text x="2160" y="1512" font-size="30">EXTINTOR CO2 6 kg</text>
        <path d="M 1500 1900 L 1500 2150 L 1300 2150" fill="none" stroke="#0a0" stroke-width="10" stroke-dasharray="40 20"/>
        <text x="1050" y="2210" font-size="30">ROTA DE FUGA</text>
        """
    return f"""
    <rect x="300" y="300" width="2400" height="1800" fill="none" stroke="#000" stroke-width="16"/>
    <line x1="1500" y1="300" x2="1500" y2="2100" stroke="#000" stroke-width="10"/>
    <line x1="300" y1="1200" x2="1500" y2="1200" stroke="#000" stroke-width="10"/>
    <text x="700" y="800" font-size="44">SALA</text><text x="700" y="850" font-size="30">A = 18,40 m²</text>
    <text x="700" y="1650" font-size="44">COZINHA</text><text x="700" y="1700" font-size="30">A = 12,60 m²</text>
    <text x="2000" y="1100" font-size="44">QUARTO</text><text x="2000" y="1150" font-size="30">A = 14,25 m²</text>
    <rect x="{porta_x}" y="1190" width="160" height="20" fill="#fff" stroke="#000" stroke-width="4"/>
    <path d="M {porta_x} 1210 A 160 160 0 0 0 {porta_x + 160} 1370" fill="none" stroke="#000" stroke-width="3"/>
    <rect x="2300" y="1500" width="300" height="500" fill="none" stroke="#000" stroke-width="6"/>
    {''.join(f'<line x1="2300" y1="{1500 + i * 50}" x2="2600" y2="{1500 + i * 50}" stroke="#000" stroke-width="3"/>' for i in range(1, 10))}
    <text x="2310" y="2060" font-size="30">ESCADA</text>
    <line x1="2300" y1="1450" x2="2600" y2="1450" stroke="#000" stroke-width="3"/>
    <text x="2400" y="1435" font-size="32">{escada}</text>
    <line x1="300" y1="2200" x2="2700" y2="2200" stroke="#000" stroke-width="3"/>
    <text x="1400" y="2260" font-size="32">12,00</text>
    <line x1="2800" y1="300" x2="2800" y2="2100" stroke="#000" stroke-width="3"/>
    <text x="2820" y="1200" font-size="32">9,00</text>
    {extra}
    """


def corte() -> str:
    return """
    <rect x="400" y="900" width="2600" height="1000" fill="none" stroke="#000" stroke-width="14"/>
    <polygon points="300,900 1700,400 3100,900" fill="none" stroke="#000" stroke-width="12"/>
    <line x1="400" y1="1400" x2="3000" y2="1400" stroke="#000" stroke-width="8"/>
    <line x1="3150" y1="900" x2="3150" y2="1900" stroke="#000" stroke-width="3"/><text x="3170" y="1400" font-size="32">3,00</text>
    <line x1="3250" y1="400" x2="3250" y2="900" stroke="#000" stroke-width="3"/><text x="3270" y="650" font-size="32">1,80</text>
    <text x="1500" y="2100" font-size="44">CORTE AA</text>
    """


def documento(disciplina: str, escada: str, porta_x: int, bombeiros: bool) -> str:
    def folha(conteudo: str, titulo: str, prancha: str) -> str:
        return (f'<div class="folha"><svg viewBox="0 0 4000 2770" xmlns="http://www.w3.org/2000/svg">{conteudo}'
                f'{carimbo(titulo, prancha, disciplina)}</svg></div>')
    return (f"<!DOCTYPE html><html><head><meta charset='utf-8'><style>{CSS}</style></head><body>"
            + folha(planta(escada, porta_x, bombeiros), "PLANTA BAIXA TÉRREO", "01/02")
            + folha(corte(), "CORTE AA", "02/02") + "</body></html>")


def imprimir(html: str, destino: pathlib.Path) -> None:
    with tempfile.TemporaryDirectory() as tmp:
        fonte = pathlib.Path(tmp) / "folha.html"
        fonte.write_text(html, encoding="utf-8")
        subprocess.run([str(EDGE), "--headless", "--disable-gpu", "--no-pdf-header-footer", f"--print-to-pdf={destino}",
                        f"--user-data-dir={pathlib.Path(tmp) / 'perfil'}", fonte.as_uri()], check=True, timeout=120)


if __name__ == "__main__":
    imprimir(documento("ARQUITETÔNICO", "1,20", 700, False), PASTA / "arquitetura.pdf")
    imprimir(documento("DE PREVENÇÃO E COMBATE A INCÊNDIO", "1,10", 1000, True), PASTA / "bombeiros.pdf")
    print("ok")
