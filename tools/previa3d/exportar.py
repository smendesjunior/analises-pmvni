"""Exporta a cena e o painel cadastral como prévia local do Editor."""
from pathlib import Path
import argparse
import json


def literal(text):
    return json.dumps(text, ensure_ascii=False).replace("<", r"\u003c")


def exportar(cena, lotes, cadastro, destino):
    html = (cena / "cena3d.html").read_text(encoding="utf-8-sig")
    for nome in ("three.min.js", "OrbitControls.js"):
        arquivo = (cena / nome).read_text(encoding="utf-8-sig")
        html = html.replace(f'<script src="{nome}"></script>', f"<script>{arquivo}</script>")
    html = html.replace("<body>", "<body><script>window.dadosOffline=parent.dadosOffline;</script>", 1)
    painel = Path(__file__).with_name("painel.html").read_text(encoding="utf-8-sig")
    dados = (cena / "municipio3d.json").read_text(encoding="utf-8-sig").replace("<", r"\u003c")
    parcelas = lotes.read_text(encoding="utf-8-sig").replace("<", r"\u003c")
    pagina = f"""<!doctype html><html lang="pt-BR"><head><meta charset="utf-8">
<meta name="viewport" content="width=device-width,initial-scale=1"><title>Venda Nova do Imigrante em 3D</title>
<style>html,body{{margin:0;height:100%;overflow:hidden}}#previa{{position:relative;width:100%;height:100%;overflow:hidden}}#cena{{display:block;width:100%;height:100%;border:0}}</style>
</head><body><main id="previa"><iframe id="cena" title="Mapa municipal em 3D"></iframe>
<script>
window.dadosOffline={dados};window.lotesOffline={parcelas};
window.pastaCadastro={literal(cadastro.resolve().as_uri().rstrip("/") + "/")};
const cena3d=document.getElementById("cena");
let selecionados=[];
window.visorTerreno={{
 lotes:()=>window.lotesOffline,
 selecao:()=>selecionados.slice(),
 escolher(indice){{
  const lote=Number.isInteger(indice)?window.lotesOffline[indice]:null;
  selecionados=lote?[indice]:[];
  cena3d.contentWindow.selecionar3d?.(selecionados,false);
  window.exibirFichaPrevia(lote?indice:-1,lote);
 }}
}};
</script>{painel}</main><script>cena3d.srcdoc={literal(html)};</script></body></html>"""
    temporario = destino.with_suffix(".html.tmp")
    temporario.write_text(pagina, encoding="utf-8")
    temporario.replace(destino)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    for argumento in ("cena", "lotes", "cadastro", "destino"):
        parser.add_argument(argumento, type=Path)
    exportar(**vars(parser.parse_args()))
