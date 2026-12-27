"""PDF.js real no Edge. Usa PyMuPDF e Playwright, sem conta de IA ou arquivos de usuários."""
from base64 import b64decode
from math import dist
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
    erros = []
    page.on("pageerror", lambda e: erros.append(str(e)))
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
        window.botoesPdf=new Set();
        document.addEventListener('click',e=>{
            const b=e.target.closest('button');
            if(b) botoesPdf.add(b.id||b.value);
        },true);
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
    page.keyboard.press("Escape")
    page.locator("#find").press("Enter")
    assert not erros, erros
    comando("open", "opened", filename="Fictício.pdf")
    assert page.locator("#fit").inner_text() == "100%"
    assert abs(page.locator("#page").bounding_box()["width"] - 500) < 1
    # Mesmo com a alça e a barra vertical, a prancha ajustada fica no centro da área livre.
    tamanho_inicial = page.viewport_size
    def centro():
        page.wait_for_function("""()=>{
            const s = document.querySelector('#scroll').getBoundingClientRect();
            const p = document.querySelector('#page').getBoundingClientRect();
            return p.width > 0 && Math.abs(p.x+p.width/2-s.x-s.width/2)<1
                && Math.abs(p.y+p.height/2-s.y-s.height/2)<1;
        }""", timeout=4000)
    page.set_viewport_size({"width":430, "height":860})
    centro()
    assert page.locator("#fit").inner_text()=="100%"
    # Com zoom fixo e a folha maior que a área livre, preserve uma posição manual.
    page.evaluate("document.querySelector('#scroll').scrollLeft=12")
    page.set_viewport_size({"width":390, "height":860})
    page.wait_for_function("document.querySelector('#scroll').clientWidth < 400")
    assert page.evaluate("document.querySelector('#scroll').scrollLeft")==12
    # Fechar o painel reduz a faixa de rolagem. O navegador já limitou scrollLeft
    # antes do ResizeObserver, tanto para o centro como para a ponta direita.
    page.set_viewport_size({"width":430,"height":860})
    visor=page.locator("#scroll")
    def aguardar_quadro():
        page.evaluate("()=>new Promise(ok=>requestAnimationFrame(()=>requestAnimationFrame(ok)))")
    aguardar_quadro()
    for barra in ("none","thin"):
        visor.evaluate("(s,barra)=>s.style.scrollbarWidth=barra",barra)
        aguardar_quadro()
        limite=visor.evaluate("s=>{s.scrollLeft=s.scrollWidth;return s.scrollLeft}")
        assert limite>0
        for direita in (True,False):
            page.locator("#thumb").click()
            aguardar_quadro()
            assert visor.evaluate("s=>s.scrollWidth-s.clientWidth")>2*limite
            visor.evaluate("(s,direita)=>s.scrollLeft=(s.scrollWidth-s.clientWidth)/(direita?1:2)",direita)
            aguardar_quadro()
            page.locator("#thumb").click()
            aguardar_quadro()
            if direita:
                assert abs(visor.evaluate("s=>s.scrollLeft")-limite)<=1, "A ponta direita saiu do lugar"
            else:
                centro()
    visor.evaluate("s=>s.style.removeProperty('scrollbar-width')")
    page.set_viewport_size(tamanho_inicial)
    page.evaluate("enviar({type:'tool',name:'Ajustar página'})")
    centro()
    page.locator("#thumb").click()
    alca = page.locator("#thumbGrip")
    assert alca.evaluate("""e=>{
        const a=e.getBoundingClientRect(), p=e.parentElement.getBoundingClientRect();
        const s=getComputedStyle(e,'::after');
        return a.width===10 && p.right-a.right===1 && document.querySelector('#thumbs').getBoundingClientRect().right<=a.left
            && s.justifySelf==='end' && s.marginRight==='2px' && s.width==='3px';
    }""")
    largura = page.locator("#thumbPane").bounding_box()["width"]
    alca.press("ArrowRight")
    assert page.locator("#thumbPane").bounding_box()["width"] == largura + 16
    alca.dblclick()
    assert page.locator("#thumbPane").bounding_box()["width"] == largura
    alca.press("End")
    assert page.locator("#thumbPane").bounding_box()["width"] > largura
    page.wait_for_function("()=>{const list=document.querySelector('#thumbs');return list.scrollHeight>list.clientHeight}",timeout=3000)
    assert page.locator("#thumbPane").evaluate("""pane=>{
        const list=pane.querySelector('#thumbs'), thumb=list.lastElementChild;
        const raio=e=>parseFloat(getComputedStyle(e).borderBottomLeftRadius);
        const a=pane.getBoundingClientRect(), b=list.getBoundingClientRect();
        return Math.abs(b.left-a.left-(raio(pane)-raio(thumb)))<1 &&
            Math.abs(a.bottom-b.bottom-(raio(pane)-raio(thumb)))<1;
    }"""), "A última miniatura deve acompanhar o canto inferior da moldura"
    assert page.locator("#thumbPane").evaluate("""pane=>{
        const frame=pane.getBoundingClientRect(), title=pane.querySelector('h2').getBoundingClientRect();
        const list=pane.querySelector('#thumbs'), scroll=list.scrollTop;
        list.scrollTop=list.scrollHeight;
        const number=document.createRange();
        number.selectNodeContents(list.lastElementChild.lastChild);
        const bottom=number.getBoundingClientRect().bottom;
        list.scrollTop=scroll;
        return title.left-frame.left>=16 && title.top-frame.top>=16 && frame.bottom-bottom>=16;
    }"""), "Título ou última legenda das miniaturas encostou na borda"
    alca.press("Home")
    assert page.locator("#thumbPane").bounding_box()["width"] == largura
    page.emulate_media(forced_colors="active")
    assert alca.evaluate("(e)=>getComputedStyle(e,'::after').backgroundColor!==getComputedStyle(e.parentElement).backgroundColor")
    page.emulate_media(forced_colors="none")
    centro()
    page.set_viewport_size({"width":480, "height":860})
    centro()
    page.locator("#thumb").click()
    page.set_viewport_size(tamanho_inicial)
    page.locator("#fit").click()
    page.wait_for_function("""()=>{
        const s=document.querySelector('#scroll'), p=document.querySelector('#page');
        return Math.abs(s.clientWidth-p.offsetWidth-2*parseFloat(getComputedStyle(p).marginTop))<1;
    }""")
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
    for termo in ("constructor", "__proto__"):
        assert comando("search","matches",text=termo)["items"] == []
    achados = comando("search","matches",text="projecao horizontal")["items"]
    assert len(achados)==1 and achados[0]["page"]==1 and achados[0]["kind"]=="Busca"
    page.wait_for_function("()=>out.some(m=>m.type==='items'&&m.items.length===1)")
    busca = captura(scope="Somente seleção")["refs"][0]
    assert busca["measure"]=="" and "reduced" not in busca
    page.locator("#find").fill("folha")
    assert page.locator("#hits").inner_text()=="" and not page.locator("#forward").is_visible()
    assert receber("matchesRestored")["items"]==[]
    comando("tool","items",name="Limpar seleção")
    page.evaluate("""()=>{out.length=0;enviar({type:"search",text:"folha"});
        enviar({type:"tool",name:"Limpar seleção"});enviar({type:"capture",local:true,request:"apagar"});}""")
    receber("capture")
    assert not page.evaluate("()=>out.some(m=>m.type==='matches' || (m.type==='items' && m.items.length))")
    # Um clique sobre a cota cria a região e a amplia até conter o texto inteiro.
    comando("tool","note",name="Retângulo")
    marcas = page.evaluate("()=>{const r=document.getElementById('marks').getBoundingClientRect();return [r.left,r.top,r.width/500]}")
    page.evaluate("()=>out.length=0")
    page.mouse.click(marcas[0]+60*marcas[2],marcas[1]+72*marcas[2])
    assert len(receber("items")["items"])==1
    apontada = captura(local=True)["refs"][0]
    assert "Desnível 60 cm" in apontada["text"] and "99 m" not in apontada["text"], apontada
    # Com a alça pressionada, Backspace não pode apagar vértices de uma região já salva.
    comando("tool","note",name="Área poligonal")
    alca = page.locator("#marks rect[data-move]").bounding_box()
    page.mouse.move(alca["x"]+alca["width"]/2,alca["y"]+alca["height"]/2)
    page.mouse.down()
    page.keyboard.press("Backspace")
    page.keyboard.press("Escape")
    page.mouse.up()
    assert captura(local=True)["refs"][0]["pts"]==apontada["pts"], "Cancelar a movimentação mudou a região original"
    comando("tool","items",name="Limpar seleção")
    # Obtenha o protótipo pela prancha sintética. Atrase só a próxima leitura, sem depender de temporizadores.
    page.evaluate("""async()=>{
        const tarefa=pdfjsLib.getDocument({url:location.origin+'/doc/teste'});
        const doc=await tarefa.promise;
        const proto=Object.getPrototypeOf(await doc.getPage(1));
        await tarefa.destroy();
        const ler=proto.getTextContent;
        proto.getTextContent=function(){
            proto.getTextContent=ler;
            return new Promise(resolve=>{window.liberarClique=()=>resolve({items:[]})});
        };
    }""")
    page.mouse.click(marcas[0]+60*marcas[2],marcas[1]+72*marcas[2])
    page.wait_for_function("()=>typeof window.liberarClique==='function'",timeout=5000)
    comando("tool","items",name="Limpar seleção")
    page.evaluate("()=>{liberarClique();delete window.liberarClique}")
    assert page.evaluate("()=>out.findLast(m=>m.type==='items').items")==[], "Uma leitura atrasada desfez Limpar seleção"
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
    for escolha,comprimento in [("cancel",20),("replace",20),("replace",10)]:
        instrumento("Calibrar escala por desenho")
        arrastar(200,200,200,0)
        base=receber("calibrate")
        page.evaluate("scale=>enviar({type:'calibrated',scale})",
                      {"page":1,"k":comprimento/base["length"],"area":base["area"]})
        page.wait_for_selector("#warning[open]")
        assert page.locator("#warningDelta").inner_text().endswith("%")
        assert page.evaluate("getComputedStyle(document.querySelector('#warning'),'::backdrop').backgroundColor")=="rgba(0, 0, 0, 0)"
        page.locator(f"#warning button[value='{escolha}']").click()
        if escolha=="replace":
            assert str(comprimento) in receber("note")["text"]
        else:
            assert "10 m" in page.locator("#scale").text_content()
    instrumento("Distância")
    arrastar(240,250,60,80)
    assert abs(proximo_item()["lengthM"]-5)<1e-5
    # A substituição da escala deve chegar tanto à lateral quanto ao cálculo local.
    for comprimento in (20,10):
        instrumento("Calibrar escala por desenho")
        arrastar(200,200,200,0)
        base=receber("calibrate")
        page.evaluate("scale=>enviar({type:'calibrated',scale})",
                      {"page":1,"k":comprimento/base["length"],"area":base["area"]})
        page.locator("#warning button[value='replace']").click()
        receber("note")
        assert abs(proximo_item()["lengthM"]-comprimento/2)<1e-5
        assert abs(captura(local=True)["refs"][0]["lengthM"]-comprimento/2)<1e-5
    page.locator("#unit").select_option("cm")
    assert items_atuais()["measure"]=="500 cm"
    page.locator("#unit").select_option("m")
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
    for nome,pontos,motivo in [
        ("Área poligonal",[(460,270),(540,350),(460,350),(500,270)],"cruza"),
        ("Perímetro",[(460,270),(500,270),(540,270)],"nula"),
    ]:
        instrumento(nome)
        for x,y in pontos:
            page.mouse.click(x,y)
        page.keyboard.press("Enter")
        assert motivo in receber("note")["text"]
        assert not page.evaluate("()=>out.some(m=>m.type==='items')")
    instrumento("Ângulo")
    for x,y in [(600,300),(600,370),(700,370)]:
        page.mouse.click(x,y)
    assert abs(proximo_item()["degrees"]-90)<1e-5
    instrumento("Círculo")
    arrastar(370,330,40,0)
    assert abs(proximo_item()["diameterM"]-4)<1e-5
    # Na interseção de duas regiões de mesma área, a primeira escala tem precedência.
    def linha_pdf(x,y,dx,dy):
        r=page.locator("#marks").bounding_box()
        k=r["width"]/500
        arrastar(r["x"]+x*k,r["y"]+(500-y)*k,dx*k,-dy*k)
    for (x,y,w,h),k in [((174,335,20,80),.1),((144,395,80,20),.2)]:
        comando("tool","items",name="Limpar seleção")
        selecionar([[x,y],[x+w,y],[x+w,y+h],[x,y+h]])
        instrumento("Calibrar escala por desenho")
        linha_pdf(x+2,y+10,10,0)
        base = receber("calibrate")
        comando("calibrated","note",scale={"page":1,"k":k,"area":base["area"]})
    instrumento("Distância")
    linha_pdf(145,405,78,0)
    assert "mesma região" in receber("note")["text"]
    comando("tool","items",name="Limpar seleção")
    selecionar([[12,380],[190,380],[190,488],[12,488]])
    ref = "b"*64
    comando("reference","referenceResult",request="ref",url=ORIGIN+"/ref/"+ref,filename="Revisão.pdf")
    selecionar([[10,230],[180,230],[180,270],[10,270]],reference=ref,filename="Revisão.pdf")
    ambas = captura(scope="Somente seleção")
    assert len(ambas["data"])==2 and "reference" not in ambas["refs"][0]
    assert ambas["refs"][1]["reference"]==ref and "text" not in ambas["refs"][1]
    # A sobreposição deve continuar visível e preservar o ajuste manual ao reduzir a janela.
    tamanho=page.viewport_size
    page.locator("#overlay").click()
    page.wait_for_function("()=>document.querySelectorAll('#stage canvas').length===2")
    assert page.locator("#compare").evaluate("""dialog=>{
        const frame=dialog.getBoundingClientRect(), hint=dialog.querySelector('#quality').getBoundingClientRect();
        return hint.left-frame.left>=16 && frame.bottom-hint.bottom>=16 && !!dialog.querySelector('#quality strong');
    }"""), "Orientação da sobreposição sem recuo ou sem destaque"
    assert page.evaluate("getComputedStyle(document.querySelector('#compare'),'::backdrop').backgroundColor")=="rgba(0, 0, 0, 0)"
    page.locator("#stage").press("Shift+ArrowRight")
    def proporcao():
        return page.evaluate("""()=>{
            const [a,b]=[...document.querySelectorAll('#stage canvas')].map(c=>c.getBoundingClientRect());
            return (b.x+b.width/2-a.x-a.width/2)/a.width;
        }""")
    deslocamento=proporcao()
    assert deslocamento>0
    page.set_viewport_size({"width":420,"height":500})
    page.wait_for_function("""()=>{
        const s=document.getElementById("stage").getBoundingClientRect();
        return s.height>0 && [...document.querySelectorAll('#stage canvas')].every(c=>{
            const r=c.getBoundingClientRect();
            return r.width>0 && r.width<=s.width && r.height<=s.height;
        });
    }""",timeout=5000)
    assert abs(proporcao()-deslocamento)<1e-5
    page.set_viewport_size({"width":340,"height":300})
    assert page.locator("#scroll").bounding_box()["height"]>=96
    assert page.locator("#stage").bounding_box()["height"]>=96
    assert page.evaluate("""()=>[...document.querySelectorAll('header button,header input,footer button,footer select')]
        .every(b=>b.closest('[hidden]') || b.getBoundingClientRect().height===32)""")
    page.locator("#reset").click()
    def area_sobreposta():
        return page.locator("#stage").bounding_box()
    area_inicial=area_sobreposta()
    page.locator("#align").click()
    assert page.locator("#factor").is_disabled() and page.locator("#angle").is_disabled()
    for _ in range(2):
        for x in (100,160):
            assert area_sobreposta()==area_inicial, "Uma instrução deslocou os recortes antes de marcar o ponto"
            page.locator("#stage").click(position={"x":x,"y":40})
    assert "Alinhamento por dois pontos" in page.locator("#quality").text_content()
    assert area_sobreposta()==area_inicial, "O aviso de conclusão alterou o tamanho dos recortes"
    assert page.locator("#factor").is_enabled()
    transformacao=page.locator("#stage canvas").last.evaluate("c=>c.style.transform")
    page.locator("#factor").fill("-100")
    assert page.locator("#stage canvas").last.evaluate("c=>c.style.transform")==transformacao
    page.locator("#angle").fill("370")
    assert page.locator("#stage canvas").last.evaluate("c=>c.style.transform")==transformacao
    assert page.locator("#factor").input_value()=="100"
    page.evaluate("()=>{window.recortes=[...document.querySelectorAll('#stage canvas')]}")
    page.locator("#close").click()
    page.wait_for_function("()=>recortes.length===2 && recortes.every(c=>!c.width && !c.height)",timeout=3000)
    page.set_viewport_size(tamanho)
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
    # Gabaritos. Pontos coloridos dentro e fora dos setores distinguem o contorno
    # de sua caixa envolvente e evidenciam qualquer desenho auxiliar no PNG.
    with pymupdf.open() as modelos:
        p=modelos.new_page(width=600,height=500)
        for x,y,cor in [(250,200,(1,0,0)),(350,300,(0,0,1)),(300,250,(0,1,0))]:
            p.draw_rect((x-5,500-y-5,x+5,500-y+5),color=None,fill=cor)
        arquivos["doc/modelos"]=modelos.tobytes()
    comando("open","opened",key="modelos",filename="Modelos fictícios.pdf")
    def posicao(x,y):
        r=page.locator("#marks").bounding_box()
        return r["x"]+x,r["y"]+y
    def contorno():
        # Meça no SVG sem somar a espessura do traço em pixels.
        return page.locator("#marks polygon[data-move]").evaluate("p=>{const b=p.getBBox();return [b.width,b.height]}")
    def calibrar(k):
        instrumento("Calibrar escala por desenho")
        arrastar(*posicao(30,40),200,0)
        base=receber("calibrate")
        assert base["length"]==200
        page.evaluate("scale=>enviar({type:'calibrated',scale})",{"page":1,"k":k,"area":base["area"]})
    assert "Calibre" in comando("tool","error",name="Gabarito",label="Giro",width=3)["text"]
    calibrar(.025)
    receber("note")
    for nome in ["Vaga acessível","Desconhecido"]:
        comando("tool","error",name="Gabarito",label=nome,width=3,height=4)
    catalogo=(ROOT/"Pmvni.App/Logica/CatalogoPdf.cs").read_text(encoding="utf-8")
    nomes=next(linha.split("|")[1].split(";") for linha in catalogo.splitlines() if linha.startswith("Gabaritos|"))
    icones=set()
    branco=(255,255,255)
    for nome in nomes:
        limpar()
        medidas={"width":3,"height":4}
        if nome=="Vaga acessível": medidas["aisleM"]=1.5
        if nome=="Manobra de veículo": medidas={"width":2.5,"height":1.5}
        instrumento("Gabarito",label=nome,**medidas)
        page.mouse.move(*posicao(300,250))
        paths=page.locator("#marks path[data-template]")
        desenho=paths.evaluate_all("nodes=>nodes.map(p=>p.getAttribute('d')).join('|')")
        assert desenho and desenho not in icones and "NaN" not in desenho, nome
        icones.add(desenho)
        page.mouse.click(*posicao(300,250))
        i=proximo_item()
        assert i["measure"].startswith("Simulação · "+nome) and i["template"]["label"]==nome
        assert paths.evaluate_all("nodes=>nodes.map(p=>p.getAttribute('d')).join('|')")==desenho
        w,h={"Giro":(3,3),"Portas":(3,3),"Manobra de veículo":(4,4),"Vaga acessível":(4.5,4)}.get(nome,(3,4))
        quadro=contorno()
        assert dist(quadro,[w*40,h*40])<.01, (nome,quadro)
        local=captura(local=True)["refs"][0]
        assert local==i and not any(k in local for k in ("text","sidesM","areaM2","lengthM","diameterM"))
        if nome in ("Portas","Manobra de veículo"):
            c=captura(scope="Somente seleção")
            conferir_pixel(c,0,(250,200),vermelho if nome=="Portas" else branco)
            conferir_pixel(c,0,(350,300),branco)
            conferir_pixel(c,0,(300,250),verde)
            assert c["refs"][0]["template"]==i["template"]
            if nome=="Portas":
                assert all(abs(dist(i["pts"][0],p)*.025-3)<1e-6 for p in i["pts"][1:])
            else:
                assert {round(dist([220,170],p)*.025,5) for p in i["pts"]}=={2.5,4}
                tamanho=page.viewport_size
                page.set_viewport_size({"width":340,"height":300})
                aguardar_quadro()
                assert page.evaluate("""()=>document.getElementById('scroll').clientHeight>=96 &&
                    [...document.querySelectorAll('footer button')].every(b=>b.getBoundingClientRect().bottom<=innerHeight)""")
                page.set_viewport_size(tamanho)
                aguardar_quadro()
        if nome=="Vaga acessível":
            botao("templateMirror")
            botao("templateRotate")
            page.locator("#unit").select_option("cm")
            orientada=items_atuais()
            assert orientada["template"]["mirrored"] and "faixa 150 cm" in orientada["measure"]
            assert dist(contorno(),[160,180])<.01
            botao("templateDone")
            assert page.locator("#templateTools").is_hidden()
            arrastar(*posicao(300,250),30,20)
            movida=captura(scope="Somente seleção")["refs"][0]
            assert movida["template"]==orientada["template"]
            assert all(abs(a+30-x)<.01 and abs(b-20-y)<.01 for (a,b),(x,y) in zip(orientada["pts"],movida["pts"]))
            limpar()
            divergente=dict(movida,template=dict(movida["template"],aisleM=2))
            assert "contorno" in comando("goto","error",item=divergente)["text"]
            comando("goto","items",item=movida)
            assert items_atuais()=={k:v for k,v in movida.items() if k not in ("rotation","crop")}
            assert paths.count()>0
            botao("plus")
            assert abs(contorno()[0]-200)<.01
            botao("out")
            page.locator("#unit").select_option("m")
    # Históricos anteriores guardavam só o retângulo. Não atribuir um arco retroativamente.
    limpar()
    antiga=selecionar([[240,170],[360,170],[360,330],[240,330]],kind="Gabarito",scale={"k":.025},
                      template={"label":"Portas","width":3,"height":4})["items"][0]
    assert paths.count()==0 and "3 m × 4 m" in antiga["measure"]
    assert captura(local=True)["refs"][0]["pts"]==antiga["pts"]
    limpar()
    # A orientação da folha e a rotação individual não podem inverter largura e comprimento.
    botao("rotate")
    instrumento("Gabarito",label="Faixa livre",width=1.5,height=4)
    page.mouse.click(*posicao(35,200))
    perto_da_borda=proximo_item()
    assert dist(contorno(),[60,160])<.01
    botao("templateRotate")
    assert "mesma escala" in receber("note")["text"]
    assert captura(local=True)["refs"][0]==perto_da_borda
    calibrar(.05)
    page.locator("#warning button[value='replace']").click()
    assert proximo_item()["scaleConflict"]
    rejeitar("Somente seleção")
    print(f"PDF.js OK · {len(icones)} gabaritos, parâmetros, orientação, máscara, movimento, histórico e conflito de escala")

    comando("open", "opened", key="principal", filename="Principal.pdf")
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
    # Uma substituição malsucedida não deve apagar o anexo anterior nem as suas marcações.
    arquivos["ref/"+"d"*64] = b"%PDF-1.7\nINCOMPLETO"
    erro = comando("reference","referenceResult",request="ruim",url=ORIGIN+"/ref/"+"d"*64,filename="Incompleto.pdf")
    assert erro.get("error")
    preservadas = captura(scope="Somente seleção")
    assert len(preservadas["refs"]) == 3 and preservadas["refs"][2]["reference"] == ref
    assert page.locator("#ref").is_visible()
    ref_completa=captura(scope="PDF completo")
    assert len(ref_completa["texts"])==2 and all("ANEXO" in p["text"] for p in ref_completa["texts"])
    assert all(i["reference"]==ref for i in ref_completa["refs"])
    # Cada documento restaura os próprios resultados na barra e no painel nativo.
    assert comando("search","matches",text="ANEXO")["items"][0]["reference"]==ref
    botao("primary")
    assert receber("matchesRestored")["items"]==[]
    assert "reference" not in comando("search","matches",text="PRINCIPAL")["items"][0]
    botao("ref")
    assert page.locator("#find").input_value()=="ANEXO"
    assert receber("matchesRestored")["items"][0]["reference"]==ref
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
    botao("clear")
    botao("add")
    assert page.locator("#add").get_attribute("aria-pressed")=="true"
    botao("snap")
    assert page.locator("#snap").get_attribute("aria-pressed")=="true"
    botao("thumb")
    page.locator("#thumbs button").last.click()
    page.wait_for_function("()=>document.getElementById('num').value==='2'")
    botao("prev")
    assert page.locator("#num").input_value()=="1"
    botao("next")
    assert page.locator("#num").input_value()=="2"
    page.locator("#num").fill("1")
    # O ajuste de largura adiado pela abertura das miniaturas pode ocorrer entre digitar e confirmar.
    page.evaluate("()=>{window.anterior=document.getElementById('sheet');enviar({type:'tool',name:'Ajustar largura'})}")
    page.wait_for_function("()=>document.getElementById('sheet')!==anterior")
    assert page.locator("#num").input_value()=="1", "O redesenho apagou o número digitado"
    page.locator("#num").press("Enter")
    page.wait_for_function("()=>document.getElementById('next').disabled===false")
    botao("thumb")
    botao("fit")
    page.locator("#find").fill("NOVO")
    botao("search")
    page.wait_for_function("()=>document.getElementById('hits').textContent==='1 / 2'")
    botao("forward")
    assert page.locator("#num").input_value()=="2"
    botao("back")
    assert page.locator("#num").input_value()=="1"
    # Clicar no segundo resultado no painel do Editor precisa posicionar também as setas.
    achados=comando("search","matches",text="NOVO")["items"]
    comando("goto","items",item=achados[1])
    assert page.locator("#hits").inner_text()=="2 / 2"
    botao("forward")
    assert page.locator("#num").input_value()=="1"
    sem_clique=page.evaluate("""()=>[...document.querySelectorAll('button')].map(b=>b.id||b.value)
        .filter(id=>id && !botoesPdf.has(id))""")
    assert not sem_clique, sem_clique
    print("PDF.js OK · todos os botões HTML, painel compacto, teclas, busca, comparação e troca de calibração")
    # O host só abre a lateral depois de receber os resultados da barra HTML.
    with pymupdf.open() as larga:
        larga.new_page(width=1200,height=560).insert_text((1090,285),"SUL")
        arquivos["doc/larga"]=larga.tobytes()
    page.set_viewport_size({"width":900,"height":860})
    comando("open","opened",key="larga",filename="Larga.pdf")
    page.locator("#find").fill("SUL")
    page.locator("#search").click()
    page.wait_for_function("()=>out.some(m=>m.type==='matches') && document.querySelector('#marks polygon')")
    aguardar_quadro()
    def termo_visivel():
        return visor.evaluate("""s=>{
            const r=s.getBoundingClientRect(), item=s.querySelector('polygon').getBoundingClientRect();
            return item.left>=r.left && item.right<=r.right && item.top>=r.top && item.bottom<=r.bottom;
        }""")
    assert termo_visivel()
    page.set_viewport_size({"width":498,"height":860})
    aguardar_quadro()
    assert termo_visivel(), "A abertura assíncrona da lateral ocultou o resultado da busca"
    visor.evaluate("s=>s.scrollLeft=82")
    aguardar_quadro()
    page.set_viewport_size({"width":450,"height":860})
    aguardar_quadro()
    assert visor.evaluate("s=>s.scrollLeft")==82, "A busca desfez uma rolagem manual"
    print("PDF.js OK · centro, borda direita e resultado visível ao abrir e fechar painéis")
    # A largura pode mudar enquanto a prancha principal está oculta pela referência.
    page.set_viewport_size({"width":1150,"height":430})
    comando("open","opened",key="larga",filename="Larga.pdf")
    visor.evaluate("s=>s.scrollTop=47")
    antes=visor.evaluate("s=>s.scrollLeft")
    comando("reference","referenceResult",request="ref",url=ORIGIN+"/ref/"+ref,filename="Anexo.pdf")
    for centralizada in (True,False):
        page.locator("#thumb").click()
        aguardar_quadro()
        page.locator("#primary").click()
        page.wait_for_function("()=>document.querySelector('#page').offsetWidth===1200")
        aguardar_quadro()
        x,y,meio=visor.evaluate("s=>[s.scrollLeft,s.scrollTop,(s.scrollWidth-s.clientWidth)/2]")
        if centralizada:
            assert meio>antes and abs(x-meio)<=1 and y==47, (x,y,meio)
            visor.evaluate("s=>s.scrollTo(12,63)")
            page.locator("#ref").click()
            page.wait_for_function("()=>document.querySelector('#page').offsetWidth===300")
        else:
            assert (x,y)==(12,63), "A troca de PDF desfez o deslocamento manual"
    print("PDF.js OK · centro e rolagem manual ao alternar a referência com miniaturas")
    with pymupdf.open() as cotas:
        folha=cotas.new_page(width=500,height=500)
        folha.insert_text((20,45),"J04 Rampa 0,75 m")
        folha.insert_text((20,85),"J040 Planta 10,75 m")
        arquivos["doc/cotas"]=cotas.tobytes()
    comando("open","opened",key="cotas",filename="Cotas.pdf")
    for termo in ("J04","0,75 m"):
        assert len(comando("search","matches",text=termo)["items"])==2
        achados=comando("search","matches",text=termo,exact=True)["items"]
        assert len(achados)==1 and "Rampa" in achados[0]["measure"]
    print("PDF.js OK · código e medida específica sem coincidências parciais")
    # A folha A0 ampliada gera uma camada extra de detalhe. Ao trocar de módulo,
    # só a folha base fica pronta para a volta. A seleção ainda pode ser capturada.
    comando("open","opened",key="memoria",filename="Memória.pdf")
    selecionar([[50,2200],[230,2200],[230,2350],[50,2350]],page=3)
    botao("thumb")
    botao("plus")
    def aguardar_detalhes():
        page.wait_for_function("""()=>document.querySelector('#thumbs canvas')?.width &&
            document.querySelector('#detail:not([hidden])')?.width""",timeout=5000)
    aguardar_detalhes()
    antes = captura(scope="Somente seleção")
    assert page.evaluate("""()=>{
        const extras=[...document.querySelectorAll('#detail,#thumbs canvas')];
        Object.defineProperty(document,'hidden',{value:true,configurable:true});
        document.dispatchEvent(new Event('visibilitychange'));
        return extras.length>=2 && extras.every(c=>!c.width && !c.height) &&
            document.querySelector('#sheet').width>0;
    }"""), "A página oculta reteve os buffers auxiliares ou perdeu a folha"
    assert captura(scope="Somente seleção")==antes
    page.evaluate("""()=>{
        delete document.hidden;
        document.dispatchEvent(new Event('visibilitychange'));
    }""")
    aguardar_detalhes()
    assert page.locator("#num").input_value()=="3" and page.locator("#fit").inner_text()=="125%"
    assert captura(scope="Somente seleção")==antes
    botao("out")
    page.wait_for_function("()=>document.querySelector('#detail').width===0",timeout=3000)
    botao("thumb")
    # Interrompa uma renderização antes de ela substituir a folha. O canvas
    # cancelado deve ser liberado mesmo sem nunca ter entrado no DOM.
    page.evaluate("""async()=>{
        const tarefa=pdfjsLib.getDocument({url:location.origin+'/doc/memoria'});
        const proto=Object.getPrototypeOf(await (await tarefa.promise).getPage(1));
        await tarefa.destroy();
        const render=proto.render;
        proto.render=function(opcoes){
            proto.render=render;
            window.cancelado=opcoes.canvas;
            let cancelar;
            const promise=new Promise((_,recusar)=>{cancelar=recusar});
            return {promise,cancel:()=>cancelar(new DOMException('','RenderingCancelledException'))};
        };
        window.folhaAnterior=document.querySelector('#sheet');
        enviar({type:'tool',name:'Zoom'});
        enviar({type:'tool',name:'Ajustar página'});
    }""")
    page.wait_for_function("""()=>window.cancelado && !cancelado.width && !cancelado.height &&
        document.querySelector('#sheet')!==folhaAnterior && document.querySelector('#sheet').width>0""",timeout=5000)
    assert captura(scope="Somente seleção")==antes
    print("PDF.js OK · descarte de desenhos cancelados, detalhes, miniaturas e recortes da comparação")
    assert not erros, erros

if __name__ == "__main__":
    with sync_playwright() as pw:
        browser = pw.chromium.launch(channel="msedge", headless=True)
        try:
            conferir(browser.new_page())
        finally:
            browser.close()
