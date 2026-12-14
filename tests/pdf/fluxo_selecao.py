"""PDF.js real no Edge. Usa PyMuPDF e Playwright, sem conta de IA ou arquivos de usuários."""
from base64 import b64decode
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
        doc.new_page(width=3370, height=2384).insert_text((100, 100), "Folha A0")
        return doc.tobytes()

def colorido(rotulo, cor):
    """Marcadores em posições fixas para conferir os pixels, inclusive em páginas giradas."""
    with pymupdf.open() as doc:
        for n, tinta in enumerate([cor, (0, 1, 0)], 1):
            p = doc.new_page(width=300, height=240)
            p.draw_rect((12, 12, 28, 28), fill=tinta, color=tinta)
            p.insert_text((25, 45), f"{rotulo} {n}", fontsize=8)
            p.draw_rect((114, 44, 126, 56), fill=(1, 1, 0), color=None)
            p.insert_text((110, 70), "FORA", fontsize=6)
            p.draw_rect((150, 50, 158, 60), fill=(0, 1, 1), color=None)
            p.insert_text((147, 80), "PERTO", fontsize=6)
            p.draw_rect((286, 226, 300, 240), fill=(1, 0, 1), color=None)
            p.insert_text((225, 210), "DISTANTE")
            if n == 2:
                p.set_rotation(90)
        return doc.tobytes()

def conferir_pixel(m, indice, ponto, esperado):
    """Confronta o PNG com a transformação inversa declarada à IA em crop."""
    imagem = pymupdf.Pixmap(b64decode(m["data"][indice]))
    a, b, _, d = m["refs"][indice]["crop"]
    def projecao(fim):
        u, v = fim[0]-a[0], fim[1]-a[1]
        return ((ponto[0]-a[0])*u + (ponto[1]-a[1])*v)/(u*u+v*v)
    x, y = int(projecao(b)*imagem.width), int(projecao(d)*imagem.height)
    rgb = imagem.pixel(x, y)[:3]
    assert all(abs(v-w)<5 for v,w in zip(rgb, esperado)), (ponto, esperado, rgb)

def conferir(page):
    pdf = prancha()
    arquivos = {"doc/principal": colorido("PRINCIPAL", (1, 0, 0)), "ref/"+"c"*64: colorido("ANEXO", (0, 0, 1)),
                "doc/novo": colorido("NOVO", (0, 0, 1))}
    def recurso(route):
        uri = urlsplit(route.request.url)
        assert uri.netloc == 'pdf.pmvni.invalid'
        path = uri.path.lstrip("/")
        if path.startswith(("doc/", "ref/")):
            return route.fulfill(body=arquivos.get(path, pdf), content_type="application/pdf")
        raiz = ROOT / ("Pmvni.Legislacao/web" if path.startswith("pdfjs/") else "Pmvni.App/Recursos")
        tipo = "text/javascript" if path.endswith((".js", ".mjs")) else None
        route.fulfill(path=raiz / path, content_type=tipo)
    page.route("**/*", recurso)
    page.add_init_script("""
        window.out=[];
        const channel=new EventTarget();
        channel.postMessage=m=>out.push(structuredClone(m));
        window.chrome.webview=channel;
        window.chave='teste';
        window.enviar=m=>{
            if(m.type==='open' && m.key) window.chave=m.key;
            channel.dispatchEvent(new MessageEvent('message',{data:{key:chave,...m}}));
        };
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
        return comando("goto","items",item={"page":1,"pts":pts,"closed":True,"kind":"Retângulo","measure":"",**dados})
    def items_atuais():
        return page.evaluate("()=>out.findLast(m=>m.type==='items').items[0]")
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
    assert len(completo["texts"])==3 and "Outra prancha" in completo["texts"][1]["text"]
    # Seleção justa às letras, texto cortado pela borda, região antiga sem "closed", busca e folha grande.
    selecionar([[22,421],[110,421],[110,434],[22,434]])
    justa = captura(local=True)["refs"][0]
    assert "60 cm" in justa["text"] and "textCut" not in justa, "Uma seleção justa às letras deve ser lida"
    comando("tool","items",name="Limpar seleção")
    selecionar([[22,415],[70,415],[70,440],[22,440]])
    cortada = captura(local=True)["refs"][0]
    assert cortada["text"]=="" and cortada["textCut"], "Texto cortado não vira dado e fica sinalizado"
    comando("tool","items",name="Limpar seleção")
    comando("goto","items",item=dict(page=1,pts=[[12,380],[190,380],[190,488],[12,488]],kind="Retângulo",measure=""))
    assert "60 cm" in captura(local=True)["refs"][0]["text"], "Região sem o campo closed deve ser lida como área"
    comando("tool","items",name="Limpar seleção")
    achados = comando("search","matches",text="projecao horizontal")["items"]
    assert len(achados)==1 and achados[0]["page"]==1 and achados[0]["kind"]=="Busca"
    page.wait_for_function("()=>out.some(m=>m.type==='items'&&m.items.length===1)")
    busca = captura(scope="Somente seleção")["refs"][0]
    assert busca["measure"]=="" and "reduced" not in busca
    comando("tool","items",name="Limpar seleção")
    # Um clique sobre a cota cria a região e a amplia até conter o texto inteiro.
    comando("tool","note",name="Retângulo")
    marcas = page.evaluate("()=>{const r=document.getElementById('marks').getBoundingClientRect();return [r.left,r.top,r.width/500]}")
    page.evaluate("()=>out.length=0")
    page.mouse.click(marcas[0]+60*marcas[2],marcas[1]+72*marcas[2])
    assert len(receber("items")["items"])==1
    apontada = captura(local=True)["refs"][0]
    assert "Desnível 60 cm" in apontada["text"] and "99 m" not in apontada["text"], apontada
    comando("tool","items",name="Limpar seleção")
    selecionar([[50,50],[3300,50],[3300,2300],[50,2300]],page=3)
    assert captura(scope="Somente seleção")["refs"][0]["reduced"], "Recorte abaixo de 108 ppp deve ser sinalizado"
    comando("tool","items",name="Limpar seleção")
    selecionar([[12,380],[190,380],[190,488],[12,488]])
    assert "textCut" not in items_atuais(), "Avisos de uma captura não acompanham a seleção"
    comando("tool","items",name="Limpar seleção")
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
    print("PDF.js OK · seleção justa, texto cortado, região antiga, busca, clique de apontar e recorte reduzido")

    comando("open", "opened", key="principal", filename="Principal.pdf")
    def limpar():
        comando("tool","items",name="Limpar seleção")
    def rejeitar(alcance, local=False):
        page.evaluate("m=>{out.length=0;enviar(m)}", dict(type="capture",scope=alcance,request="invalido",local=local))
        resultado = page.wait_for_function("()=>out.find(m=>m.request==='invalido')?.type",timeout=5000).json_value()
        assert resultado=="error", (alcance, local, resultado)
    def botao(id):
        page.locator("#"+id).click()
        page.wait_for_function("()=>document.getElementById('notice').hidden")
    vermelho, verde, azul = (255,0,0), (0,255,0), (0,0,255)
    regiao = [[0,120],[100,120],[100,240],[0,240]]
    poligono = [[0,120],[140,120],[140,150],[100,150],[100,240],[0,240]]
    selecionar(poligono, kind="Contorno livre")
    for rotacao, canto in [(0,[0,240]),(90,[0,120]),(180,[140,120]),(270,[140,240])]:
        if rotacao:
            botao("rotate")
        estrita = captura(scope="Somente seleção")
        item = estrita["refs"][0]
        assert item["rotation"]==rotacao and item["crop"][0]==canto
        assert not estrita["texts"] and "surroundingText" not in item and "text" not in item
        conferir_pixel(estrita,0,(20,220),vermelho)
        conferir_pixel(estrita,0,(120,190),(255,255,255))  # Fora do contorno, dentro da caixa.
        botao("plus")
        assert captura(scope="Somente seleção")["data"]==estrita["data"], "Zoom alterou o recorte"
        botao("out")
        entorno = captura(scope="Seleção e entorno")
        item = entorno["refs"][0]
        assert item["text"]=="PRINCIPAL 1", item
        assert "PERTO" in item["surroundingText"] and "FORA" in item["surroundingText"]
        assert "DISTANTE" not in item["surroundingText"]
        assert len(entorno["data"])==1 and max(p[0] for p in item["crop"])<180 and min(p[1] for p in item["crop"])>85
        conferir_pixel(entorno,0,(20,220),vermelho)
        conferir_pixel(entorno,0,(120,190),(255,255,0))
        conferir_pixel(entorno,0,(154,185),(0,255,255))
    botao("rotate")
    print("PDF.js OK · pixels mascarados, zoom, quatro rotações, limite da folha e entorno local")
    limpar()
    # Arraste de verdade em uma folha girada 90° e reduzida. Na tela, X segue Y do PDF e Y segue X.
    botao("rotate")
    page.evaluate("()=>{window.anterior=document.getElementById('sheet');enviar({type:'tool',name:'Ajustar página'})}")
    page.wait_for_function("()=>document.getElementById('sheet')!==anterior")
    botao("out")
    marcas=page.locator("#marks").bounding_box()
    kx,ky=marcas["width"]/240,marcas["height"]/300
    page.evaluate("()=>out.length=0")
    arrastar(marcas["x"]+175*kx,marcas["y"]+5*ky,58*kx,92*ky)
    pontos=proximo_item()["pts"]
    for medido,esperado in zip(pontos,[[5,175],[97,175],[97,233],[5,233]]):
        assert all(abs(a-b)<1 for a,b in zip(medido,esperado)), pontos
    assert captura(scope="Automático")["refs"][0]["text"]=="PRINCIPAL 1"
    conferir_pixel(captura(scope="Somente seleção"),0,(20,220),vermelho)
    limpar()
    for _ in range(3):
        botao("rotate")
    selecionar([[150,15],[180,15],[180,40],[150,40]])
    vazia=captura(scope="Seleção e entorno")
    assert vazia["refs"][0]["text"]=="" and not vazia["texts"]
    conferir_pixel(vazia,0,(160,25),(255,255,255))
    limpar()
    selecionar([[15,220],[50,220]],closed=False,kind="Distância")
    conferir_pixel(captura(scope="Somente seleção"),0,(20,220),vermelho)
    limpar()
    selecionar([[285,0],[300,0],[300,15],[285,15]])
    conferir_pixel(captura(scope="Somente seleção"),0,(295,5),(255,0,255))
    limpar()
    selecionar(regiao)
    selecionar(regiao,page=2)
    duas = captura(scope="Automático")
    assert [i["text"] for i in duas["refs"]]==["PRINCIPAL 1","PRINCIPAL 2"]
    assert [i["rotation"] for i in duas["refs"]]==[0,90]
    conferir_pixel(duas,0,(20,220),vermelho)
    conferir_pixel(duas,1,(20,220),verde)
    folha = captura(scope="Prancha atual")
    assert [i["page"] for i in folha["refs"]]==[2,2]
    ref = "c"*64
    comando("reference","referenceResult",request="ref",url=ORIGIN+"/ref/"+ref,filename="Anexo.pdf")
    selecionar(regiao,reference=ref,filename="Nome antigo.pdf",text="ANTIGO",surroundingText="ANTIGO")
    tres = captura(scope="Seleção e entorno")
    assert [i["text"] for i in tres["refs"]]==["PRINCIPAL 1","PRINCIPAL 2","ANEXO 1"]
    assert tres["refs"][2]["filename"]=="Anexo.pdf" and tres["refs"][2]["reference"]==ref
    assert "ANTIGO" not in str(tres["refs"])
    for j,cor in enumerate((vermelho,verde,azul)):
        conferir_pixel(tres,j,(20,220),cor)
    ref_completa=captura(scope="PDF completo")
    assert len(ref_completa["texts"])==2 and all("ANEXO" in p["text"] for p in ref_completa["texts"])
    assert all(i["reference"]==ref for i in ref_completa["refs"])
    print("PDF.js OK · ordem das imagens, duas páginas, orientação nativa e referência distinta")

    # Trocar de PDF cancela uma captura em andamento e descarta referências e seleções anteriores.
    page.evaluate("""()=>{out.length=0; enviar({type:'capture',scope:'PDF completo',request:'antigo'});
        enviar({type:'open',key:'novo',filename:'Novo.pdf'})}""")
    receber("opened")
    assert not page.evaluate("()=>out.some(m=>m.request==='antigo')")
    nova=captura(scope="Automático")
    assert len(nova["refs"])==1 and nova["refs"][0]["kind"]=="Página" and "NOVO 1" in nova["refs"][0]["text"]
    conferir_pixel(nova,0,(20,220),azul)
    rejeitar("Seleção e entorno")
    rejeitar("Seleção e entorno",local=True)
    comando("goto","items",item=nova["refs"][0])
    for alcance in ("Somente seleção","Seleção e entorno"):
        rejeitar(alcance)
        rejeitar(alcance,local=True)
    for alcance in ("Prancha atual","PDF completo"):
        pagina=captura(scope=alcance)
        assert len(pagina["refs"])==len(pagina["data"])==1, "A página restaurada foi enviada em dobro"
    for pontos in ([[10,10],[20,20],[30,30]], [[-8,30],[-2,30],[-2,50],[-8,50]],
                   [[0,0],[0.001,0],[0.001,0.001],[0,0.001]]):
        limpar()
        selecionar(pontos)
        for alcance in ("Somente seleção","Seleção e entorno","Automático"):
            rejeitar(alcance)
        rejeitar("Automático",local=True)
    print("PDF.js OK · troca de arquivo, sem duplicar página, sem ampliar região inválida ou seleção ausente")

if __name__ == "__main__":
    with sync_playwright() as pw:
        browser = pw.chromium.launch(channel="msedge", headless=True)
        try:
            conferir(browser.new_page())
        finally:
            browser.close()
