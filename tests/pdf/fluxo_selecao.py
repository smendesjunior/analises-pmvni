"""PDF.js real no Edge. Usa PyMuPDF e Playwright, sem conta de IA ou arquivos de usuários."""
from pathlib import Path
from urllib.parse import urlsplit
import pymupdf
from playwright.sync_api import sync_playwright

ROOT = Path(__file__).resolve().parents[2] / "src"
ORIGIN = "https://pdf.pmvni.invalid"

def prancha():
    with pymupdf.open() as doc:
        pag = doc.new_page(width=500, height=500)
        pag.insert_text((25, 45), "Rampa")
        pag.insert_text((25, 75), "Desnível 60 cm")
        pag.insert_text((25, 105), "Projeção horizontal 12,00 m")
        pag.insert_text((192, 75), "Desnível 99 m", fontsize=5)
        pag.insert_text((25, 250), "Área do terreno 200 m²")
        doc.new_page(width=500, height=500).insert_text((25, 45), "Outra prancha")
        return doc.tobytes()

def conferir(page):
    pdf = prancha()
    def recurso(route):
        uri = urlsplit(route.request.url)
        assert uri.netloc == 'pdf.pmvni.invalid'
        path = uri.path.lstrip("/")
        if path.startswith(("doc/", "ref/")):
            return route.fulfill(body=pdf, content_type="application/pdf")
        raiz = ROOT / ("Pmvni.Legislacao/web" if path.startswith("pdfjs/") else "Pmvni.App/Recursos")
        tipo = "text/javascript" if path.endswith((".js", ".mjs")) else None
        route.fulfill(path=raiz / path, content_type=tipo)
    page.route("**/*", recurso)
    page.add_init_script("""
        window.out=[];
        const channel=new EventTarget();
        channel.postMessage=m=>out.push(structuredClone(m));
        window.chrome.webview=channel;
        window.enviar=m=>channel.dispatchEvent(new MessageEvent('message',{data:{key:'teste',...m}}));
    """)
    page.goto(ORIGIN + "/pdf.html")
    def receber(tipo):
        m = page.wait_for_function("t=>out.find(m=>[t,'error','bootError'].includes(m.type))", arg=tipo, timeout=5000).json_value()
        assert m["type"] == tipo, m
        return m
    def comando(tipo, resposta, **campos):
        page.evaluate("m=>{out.length=0;enviar(m)}", dict(type=tipo, **campos))
        return receber(resposta)
    receber("ready")
    comando("open", "opened", filename="Fictício.pdf")
    def selecionar(pts, **dados):
        return comando("goto","items",item=dict(page=1,pts=pts,closed=True,kind="Retângulo",measure="",**dados))
    def captura(**campos):
        return comando("capture","capture",request="1",**campos)
    selecionar([[12,380],[190,380],[190,488],[12,488]])
    local = captura(local=True, scope="Automático")
    assert local["data"] == [], "A leitura local não deve renderizar imagens para o provedor"
    texto = local["refs"][0]["text"]
    assert "60 cm" in texto and "12,00 m" in texto and "99 m" not in texto, texto
    estrito = captura(scope="Somente seleção")
    assert len(estrito["data"]) == 1 and "text" not in estrito["refs"][0] and not estrito["texts"]
    automatico = captura(scope="Automático")
    assert "60 cm" in automatico["refs"][0]["text"]
    assert "99 m" not in automatico["refs"][0]["text"], "O entorno não pode virar dado da seleção"
    assert "99 m" in automatico["refs"][0]["surroundingText"]
    comando("tool","items",name="Limpar seleção")
    selecionar([[12,380],[300,380],[300,400],[160,400],[160,488],[12,488]])
    texto = captura(local=True)["refs"][0]["text"]
    assert "99 m" not in texto and "60 cm" in texto, texto
    selecionar([[10,230],[180,230],[180,270],[10,270]])
    refs = captura(local=True)["refs"]
    assert len(refs)==2 and "200 m²" in refs[1]["text"] and "200 m²" not in refs[0]["text"]
    comando("tool","items",name="Limpar seleção")
    page.evaluate("()=>enviar({type:'capture',scope:'Somente seleção',request:'2'})")
    assert receber("error")["request"]=="2"
    inteira = captura(scope="Automático")
    assert inteira["refs"][0]["kind"]=="Página" and "200 m²" in inteira["refs"][0]["text"]
    completo = captura(scope="PDF completo")
    assert len(completo["texts"])==2 and "Outra prancha" in completo["texts"][1]["text"]
    # Interações reais no SVG. A cota de referência de 200 pixels representa 10 m.
    def instrumento(nome, **args):
        comando("tool","note",name=nome,**args)
        page.evaluate("()=>out.length=0")
    def arrastar(x,y,dx,dy):
        page.mouse.move(x,y)
        page.mouse.down()
        page.mouse.move(x+dx,y+dy,steps=5)
        page.mouse.up()
    def proximo_item():
        selecao = receber("items")["items"]
        assert len(selecao)==1
        return selecao[0]
    instrumento("Calibrar escala por desenho")
    arrastar(200,200,200,0)
    base = receber("calibrate")
    comando("calibrated","note",scale={"page":1,"k":10/base["length"],"area":base["area"]})
    instrumento("Distância")
    arrastar(240,250,60,80)
    assert abs(proximo_item()["lengthM"]-5)<1e-5
    assert abs(captura(local=True)["refs"][0]["lengthM"]-5)<1e-5
    instrumento("Retângulo",measure=True)
    arrastar(240,310,60,80)
    medidas = proximo_item()["sidesM"]
    assert abs(medidas[0]*medidas[1]-12)<1e-5
    for nome,campo,esperado in [("Área poligonal","areaM2",12),("Perímetro","lengthM",14)]:
        instrumento(nome)
        for x,y in [(460,270),(520,270),(520,350),(460,350)]:
            page.mouse.click(x,y)
        page.keyboard.press("Enter")
        assert abs(proximo_item()[campo]-esperado)<1e-5
    instrumento("Ângulo")
    for x,y in [(600,300),(600,370),(700,370)]:
        page.mouse.click(x,y)
    assert abs(proximo_item()["degrees"]-90)<1e-5
    instrumento("Círculo")
    arrastar(370,330,40,0)
    assert abs(proximo_item()["diameterM"]-4)<1e-5
    comando("tool","items",name="Limpar seleção")
    selecionar([[12,380],[190,380],[190,488],[12,488]])
    ref = "b"*64
    comando("reference","referenceResult",request="ref",url=ORIGIN+"/ref/"+ref,filename="Revisão.pdf")
    selecionar([[10,230],[180,230],[180,270],[10,270]],reference=ref,filename="Revisão.pdf")
    ambas = captura(scope="Somente seleção")
    assert len(ambas["data"])==2 and "reference" not in ambas["refs"][0]
    assert ambas["refs"][1]["reference"]==ref and "text" not in ambas["refs"][1]
    atual = captura(scope="Prancha atual")
    assert len(atual["refs"])==2 and all(i["reference"]==ref for i in atual["refs"])
    assert atual["refs"][1]["kind"]=="Página"
    local = captura(scope="Prancha atual",local=True)
    assert len(local["refs"])==1 and "200 m²" in local["refs"][0]["text"]
    assert "60 cm" not in local["refs"][0]["text"]
    print("PDF.js OK · referência, comparação A/B, filtro por arquivo ativo")
    print("PDF.js OK · calibração, distância, retângulo, área, perímetro, ângulo e círculo")
    print("PDF.js OK · cálculo local, seleção estrita, entorno, contorno côncavo, duas regiões, página e PDF completo")

if __name__ == "__main__":
    with sync_playwright() as pw:
        browser = pw.chromium.launch(channel="msedge", headless=True)
        try:
            conferir(browser.new_page())
        finally:
            browser.close()
