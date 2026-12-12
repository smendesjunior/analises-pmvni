"""Regressão visual local do WebGL. A câmera de ensaio existe somente na resposta de teste."""
import json
from pathlib import Path
from playwright.sync_api import sync_playwright
from time import perf_counter
import sys
raiz=Path(__file__).resolve().parents[2]
visor=raiz/"src/Pmvni.Imoveis/Visor"
saida=raiz/"Capturas/Reconstrucao urbana"
saida.mkdir(exist_ok=True,parents=True)
vistas={
    "Prefeitura":[9142,5350,8,45,27,-32],
    "Sede":[9146,5346,14,39,10,-7],
    "EvandiPanorama":[8794,5120,2,230,1640,50],
    "PrefeituraAcesso":[9152,5344,3,17,15,7],
    "PrefeituraBolsao":[9155,5344,1,20,53,-14],
    "Rotatoria":[8698,4360,1,28,45,24],
    "Angelo":[8643,4903,1,29,38,79],
    "Elizabeth":[9490,4965,2,33,60,90],
    "Estadio":[9230,6275,4,115,88,42],
    "MatrizAdro":[9254,5342,5,-16,18,52],
    "Polentao":[9346,5060,6,-106,102,123],
    "Matriz":[9265,5340,8,-32,49,77],
    "Venturim":[3003,6306,3,-20,17,-36],
    "Forum":[8699,5041,6,27,26,-43],
    "Hospital":[8900,4422,6,-66,52,-74],
    "Rota262":[6684,5421,3,-17,23,39],
    "IFES":[9583,4910,6,-105,91,92],
    "DomBosco":[8573,4748,1,14,44,40],
    "Ciclovia":[9341,5731,1,36,68,84],
    "Domingos":[9339,5745,1,-12,15,43],
    "VilaBetania":[8575,4880,1,86,56,61],
    "Lorenzo":[8666,4705,4,-5,14,52],
    "Teresinha":[8422,4486,4,44,25,-10],
    "Canteiro":[9243,5482,1,13,14,34],
    "EvandiOeste":[8483,4880,1,95,59,55],
    "EvandiFinal":[9400,5799,1,58,54,86],
    "EvandiInicio":[8100,4881,1,77,46,-23],
    "Evandi":[9160,5331,2,23,32,63],
    "BR262":[9386,5725,2,35,28,71],
    "PadreEmilio":[9244,5245,1,-38,64,-63],
    "Rodoviaria":[9401,5822,4,-70,52,-45],
    "Caliman":[9339,7454,3,38,22,-10],
    "Imigrante":[7225,5295,3,-34,17,-28],
    "Mieis":[14412,14928,3,-41,20,15],
    "VNI":[9312,6032,3,-22,17,-32],
    "HotelEsmig":[8931,5019,12,18,6,30],
    "PostoEsmig":[8950,5050,5,31,5,18],
    "FioravanteEntrada":[8971,5213,2.9,16,4,-13],
    "GinasioCaliman":[8888,5185,5,50,38,42],
    "EscolaCaliman":[8943,5188,4,87,97,-71],
    "Palmeiras":[9236,5435,7,49,49,93],
    "GaleriaCaliman":[8929,5218,6,-25,12,-31],
    "Salesianos":[8939,5164,4,24,8,-21],
    "PerimCenter":[9109,5301,13,54,16,-28],
    "Esmig":[8948,5044,7,-42,40,64]
}
def responder(route):
    caminho=route.request.url.removeprefix("https://visor.test/")
    arq=visor/caminho
    if caminho=="camadas.json":
        route.fulfill(content_type="application/json",path=raiz/"artifacts/urbano/camadas.json")
    elif arq.parent!=visor or not arq.is_file():
        route.fulfill(status=404,body="")
    elif caminho=="cena3d.html":
        html=arq.read_text(encoding="utf8").replace("window.selecionar3d=selecionar3d;", """
        window.resultadoEnsaio=()=>({marcos:Object.keys(marcos).length,mobiliario:atualizarMobiliario?.resumo,
            dpr:renderer.getPixelRatio(),msaa:renderer.getContext().getContextAttributes().antialias,
            partes:[...previousFids].flatMap(fid=>(buildingRanges.get(fid)||[]).map(p=>p[0])),
            selecionados:[...previousFids],indice:edificacaoAtual,ids:[...previousFids].map(fid=>marcos[fid]?.fidOriginal??fid)});
        window.enquadrarEnsaio=async ([x,z,h,dx,dy,dz])=>{
          camadas.lotes=camadas.bairros=camadas.rotulos=false;
          const y=alturaDaSecao(x,z)+h;
          orbit.target.set(x,y,z);cam.position.set(x+dx,y+dy,z+dz);orbit.update();
          await new Promise(requestAnimationFrame);draw();
          return {...renderer.info.render,...renderer.info.memory};
        }; window.selecionar3d=selecionar3d;""")
        route.fulfill(content_type="text/html; charset=utf-8",body=html)
    else:route.fulfill(path=arq)
with sync_playwright() as pw:
    navegador=pw.chromium.launch(channel="msedge",headless=True)
    pagina=navegador.new_page(viewport={"width":1440,"height":900})
    erros=[]
    pagina.on("pageerror",lambda e:erros.append(str(e)))
    pagina.on("console",lambda m:print(m.text[:420],flush=True) if m.type=="error" else None)
    pagina.route("**/*",responder)
    inicio=perf_counter()
    pagina.add_init_script("""window.chrome??={};window.mensagens=[];
      window.chrome.webview={addEventListener(){},postMessage(m){if(m.tipo==='edificacao')mensagens.push(m)}}""")
    pagina.goto("https://visor.test/visor.html")
    pagina.wait_for_function("!!window.visorTerreno?.lugares?.()",timeout=15000)
    pagina.locator("#abrirLugares").click()
    pagina.locator("#buscarLugar").fill("prefeitura municipal de venda nova")
    pagina.locator("#listaLugares button").first.click()
    pagina.wait_for_function("window.visorTerreno.lugares().atual()?.id==='cnefe-220007053'")
    pagina.screenshot(path=saida/"Mapa2D.png")
    print("Seleção 2D",pagina.evaluate("mensagens.at(-1)"),flush=True)
    pagina.locator("#modo3d").click()
    pagina.wait_for_function("!!document.querySelector('iframe')?.contentWindow?.enquadrarEnsaio",timeout=120000)
    cena=pagina.frames[-1]
    dados=cena.evaluate("resultadoEnsaio()")
    print("Seleção inicial",dados,flush=True)
    indice=pagina.evaluate("mensagens.at(-1).i")
    assert dados["indice"]==indice and dados["ids"]==[3295] and dados["dpr"]>1
    assert set(dados["partes"])=={4} and dados["marcos"]==41
    pagina.add_style_tag(content="#mapa>*:not(iframe){display:none!important}")
    cena.add_style_tag(content="#paineis,body>canvas:not([tabindex]),#info{display:none!important}")
    cena.evaluate("selecionar3d([],false)")
    print("Tempo de carga",round(perf_counter()-inicio,2),flush=True)
    for nome in sys.argv[1:] or vistas:
        print(nome,cena.evaluate("v=>window.enquadrarEnsaio(v)",vistas[nome]),flush=True)
        pagina.screenshot(path=saida/(nome+".png"))
        if nome=="Prefeitura":
            pagina.evaluate("visorTerreno.lugares().limpar()")
            for altura in [450,105]:
                antes=pagina.evaluate("mensagens.length")
                pagina.mouse.click(720,altura)
                cena.evaluate("new Promise(requestAnimationFrame)")
                resultado=cena.evaluate("resultadoEnsaio()")
                print("Após clique",resultado,pagina.evaluate("mensagens.at(-1)"),flush=True)
                assert resultado["ids"]==[3295] and resultado["indice"]==indice
                assert pagina.evaluate("mensagens.length")>antes and pagina.evaluate("mensagens.at(-1).i")==indice
                if altura==450:pagina.screenshot(path=saida/"Prefeitura-selecionada.png")
                cena.evaluate("selecionar3d([],false)")
                pagina.evaluate("visorTerreno.lugares().limpar()")
    assert not erros,erros
    print("Memória no fim da navegação",cena.evaluate("performance.memory?.usedJSHeapSize"),flush=True)
    cena.evaluate("window.liberarCena()")
    navegador.close()
