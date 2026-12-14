"""Ensaio local da ficha do GPI com dados fictícios. Requer Python, Playwright e Edge."""
from pathlib import Path
from base64 import b64decode, b64encode
import re
from time import perf_counter
from playwright.sync_api import sync_playwright

raiz = Path(__file__).resolve().parents[2]
fonte = (raiz / "src/Pmvni.App/Sites/ScriptsSites.cs").read_text(encoding="utf-8-sig")
base = re.search(r'const string Base\s*=\s*"""([\s\S]*?)""";', fonte)[1]
gpi = re.search(r'const string Gpi\s*=\s*"([^"]+)"\s*\+\s*Base\s*\+\s*"""([\s\S]*?)""";', fonte)
script = gpi[1] + base + gpi[2]
html = """
<div><input tid="Pessoa.nome" value="OUTRO CADASTRO"></div>
<main>
    <section id="cadastro">
        <div><label>Nome:</label><span>SOMENTE LEITURA</span><input tid="TrbContribuinteCadastro.inscricaoMunicipal" value="01.01.111.1111.001" readonly></div>
        <div><label for="via">Logradouro:</label><input id="via" value="Rua Teste" readonly></div>
        <div><label>Bairro:</label><span><input value="Centro" readonly></span></div>
        <div><label>Situação:</label><select><option selected>Ativo</option></select></div>
        <div><label>Complemento:</label><input value=""></div>
        <div><label>Código:</label><input value="123"></div>
        <div><input tid="TrbContribuinteCadastro.numeroLogradouro" value="12"></div>
    </section>
    <a role="tab" onclick="cadastro.hidden=true; detalhes.hidden=false">Ficha do Contribuinte</a>
    <section id="detalhes" hidden>
        <a role="tab">9 - TERRENO</a>
        <div><label>9.25 - OCUPAÇÃO</label><input value="CONSTRUÍDO"></div>
    </section>
    <button onclick="this.closest('main').remove()">Fechar</button>
</main>"""
with sync_playwright() as p:
    browser = p.chromium.launch(channel="msedge", headless=True)
    page = browser.new_page(offline=True)
    page.set_content(html)
    def op(acao="dadosFicha", insc="01011111111001", **args):
        return page.evaluate("pedido => { const location={origin:'https://gpi12.cloud.el.com.br'}; return ("+script+")(pedido); }", dict(op=acao, insc=insc, **args))
    assert not op(insc="01011111111002")
    assert op("ficha")["consulta"]
    inicio = op()
    assert "abas" not in inicio
    cab = inicio["cabecalho"]
    assert cab["Rótulo - Nome"] == "SOMENTE LEITURA", cab
    assert cab["Rótulo - Logradouro"] == "Rua Teste", cab
    assert cab["Rótulo - Bairro"] == "Centro", cab
    assert cab["Rótulo - Situação"] == "Ativo", cab
    assert "OUTRO CADASTRO" not in cab.values() and "Rótulo - Complemento" not in cab
    assert op("estado")["ficha"]
    assert op()["abas"] == ["9 - TERRENO"]
    assert op(aba="9 - TERRENO")["campos"] == {"9.25 - OCUPAÇÃO": "CONSTRUÍDO"}
    assert not op(insc="01011111111002", aba="9 - TERRENO")
    assert op("fecharFicha")["ok"] and not op("estado")["ficha"]
    page.set_content(html + html)
    assert not op()
    assert not op("fecharFicha")["ok"], "Duas fichas não autorizam escolher uma delas"

    vizinho = """<aside>
        <input tid="Pessoa.nome" value="OUTRO CONTRIBUINTE">
        <a role="tab" onclick="this.remove()">Ficha do Contribuinte</a>
        <div><label>9.1 - VIZINHO</label><input value="OUTRO IMÓVEL"></div>
    </aside>"""
    page.set_content(vizinho + html)
    assert "Pessoa.nome" not in op()["cabecalho"]
    assert page.locator("aside a").count() == 1, "O link fora da ficha não deve ser clicado"
    assert op(aba="9 - TERRENO")["campos"] == {"9.25 - OCUPAÇÃO": "CONSTRUÍDO"}
    page.set_content(vizinho + html.replace("9.25 - OCUPAÇÃO", "8.25 - OCUPAÇÃO"))
    op()
    assert not op(aba="9 - TERRENO"), "Rótulo externo não indica que a aba carregou"
    page.set_content(html.replace("</main>", '<a role="tab">Ficha do Contribuinte</a></main>'))
    assert not op(), "Não escolha entre dois links da ficha"
    page.set_content(vizinho + """<main>
        <header>
            <input tid="TrbContribuinteCadastro.inscricaoMunicipal" value="01.01.111.1111.001" readonly>
            <a role="tab">9 - TERRENO</a>
        </header>
        <section><label>9.25 - OCUPAÇÃO</label><input value="CONSTRUÍDO"></section>
    </main>""")
    assert op(aba="9 - TERRENO")["campos"] == {"9.25 - OCUPAÇÃO": "CONSTRUÍDO"}
    print("OK - links e campos restritos à ficha consultada")

    # A atualização da aba só termina quando o teste libera a resposta.
    for pedido in ({}, {"tentativa": "primeira"}):
        page.set_content(html.replace("9.25 - OCUPAÇÃO", "8.25 - OCUPAÇÃO"))
        op()
        page.evaluate("""() => {
            window.cliques = 0;
            document.querySelector('#detalhes a').onclick = () => {
                window.cliques++;
                new Promise(resolve => window.liberar = resolve).then(() => {
                    document.querySelector('#detalhes label').textContent = '9.25 - OCUPAÇÃO';
                });
            };
        }""")
        for _ in range(5):
            assert not op(aba="9 - TERRENO", **pedido)
        assert page.evaluate("() => cliques") == 1, "A consulta de andamento não deve reiniciar a carga"
        assert not op(aba="9 - TERRENO", tentativa="segunda")
        assert page.evaluate("() => cliques") == 2, "A segunda tentativa deve poder abrir a aba"
        page.evaluate("() => liberar()")
        assert op(aba="9 - TERRENO", tentativa="segunda")["campos"] == {"9.25 - OCUPAÇÃO": "CONSTRUÍDO"}
    print("OK - aba lenta abre uma vez por tentativa")

    # O fechamento precisa funcionar ao sair da aba numerada, ainda que haja outro "Fechar"
    # na janela. A folha simulada contém também uma grade de pesquisa pronta na volta.
    fora = '<button id="outro" onclick="this.remove()">Fechar</button>'
    grade = """<section>
        <select><option>Inscrição Municipal</option></select>
        <select><option>Igual</option><option>Contém</option></select>
        <div class="input-group"><input class="form-control"><button class="fa-search">Pesquisar</button></div>
    </section>"""
    page.set_content(fora + grade + html)
    op()
    assert op("estado")["ficha"]
    inicio = perf_counter()
    assert op("fecharFicha")["ok"], "Fechar da ficha deve ser independente do Fechar da janela"
    estado = op("estado")
    assert estado["manutencao"] and not estado["ficha"] and page.locator("#outro").count()==1
    print(f"OK - retorno à manutenção com dois Fechar, {(perf_counter()-inicio)*1000:.0f} ms")
    page.set_content(html.replace("</main>", "<button>Fechar</button></main>"))
    assert not op("fecharFicha")["ok"] and op("estado")["ficha"], "Fechar ambíguo deve ser recusado"
    page.set_content(fora+html.replace(">Fechar</button>",">Outro comando</button>"))
    assert not op("fecharFicha")["ok"] and page.locator("#outro").count()==1, "Não feche a janela externa"
    page.set_content(html.replace(">Fechar</button>", ' aria-label="Fechar">×</button>'))
    assert op("fecharFicha")["ok"] and not op("estado")["ficha"]
    page.set_content(html + '<div class="dx-loadindicator">Aguarde</div>')
    assert not op("fecharFicha")["ok"] and op("estado")["ficha"]

    abas = [f"{n} - TESTE" for n in range(9,16)]
    links = ''.join(f'<a role="tab" onclick="painel.innerHTML=\'&lt;label&gt;{n}.1 - VALOR&lt;/label&gt;&lt;input value={n}&gt;\'">{n} - TESTE</a>' for n in range(9,16))
    page.set_content(html.replace('<a role="tab">9 - TERRENO</a>',links + '<div id="painel"></div>').replace('9.25 - OCUPAÇÃO','8.25 - OCUPAÇÃO'))
    op()
    assert op()["abas"] == abas
    inicio = perf_counter()
    for n, aba in enumerate(abas,9):
        assert op(aba=aba).get("campos")=={f"{n}.1 - VALOR":str(n)}, "Aba síncrona não deve esperar um segundo ciclo"
    print(f"OK - 7 abas já prontas em 7 chamadas, {(perf_counter()-inicio)*1000:.0f} ms")
    page.locator('[role=tab]').nth(1).evaluate("""e=>{
        e.onclick=()=>{document.querySelector('input[tid$="inscricaoMunicipal"]').value="01011111111002";
        painel.innerHTML='<label>9.1 - VALOR</label><input value=9>'}
    }""")
    assert not op(aba=abas[0]), "Troca de inscrição durante o clique invalida a aba"
    print('OK - Edge offline, 2 etapas do GPI, sem leitura de outro cadastro')

    # A resposta é controlada pelo teste. Não há acesso ao GPI, armazenamento nem impressão real.
    botao = '<button id="imprimir" title="Imprimir Ficha">Boletim Cadastral</button>'
    cadastro = '<a role="tab" onclick="cadastro.hidden=false;detalhes.hidden=true">Cadastro</a>'
    ano = '<label>Ano:</label><input id="ano" value="2026">'
    ficha = html.replace('</section>', ano + botao + '</section>',1).replace('<main>', '<main>' + cadastro)
    page.set_content(ficha)
    assert op("ficha")["ano"]=="2026"
    assert op('fichaAberta')['ok'] and not op('fichaAberta', insc='01011111111002')['ok']
    op()
    op(aba='9 - TERRENO')
    assert op('fichaAberta')['ok'], 'A própria ficha deve ser reconhecida nas abas numeradas'
    assert op('fichaAberta')['ano']=="2026"
    page.locator("#ano").evaluate("e=>e.value='2027'")
    assert op("fichaAberta")["ano"]=="2027", "A conferência deve ler o ano atual, mesmo na aba oculta"
    assert op('prepararBoletim',pedido='a')['erro']=='cadastro'
    assert op('prepararBoletim',pedido='a')['pronto']
    page.locator('#imprimir').evaluate('b=>b.disabled=true')
    assert op('prepararBoletim',pedido='a')['erro']=='desabilitado'
    assert not op('emitir',pedido='a')['ok']
    page.set_content(ficha+'<div class="loading">Aguarde</div>')
    assert not op('fichaAberta')['ok']
    assert op('prepararBoletim',pedido='a')['erro']=='carregando'
    page.set_content(ficha.replace(' readonly',''))
    assert not op('fichaAberta')['ok'] and not op('emitir',pedido='a')['ok']
    page.set_content(ficha + ficha)
    assert not op('fichaAberta')['ok'] and not op('emitir',pedido='a')['ok']
    page.set_content(ficha.replace(botao,botao+botao))
    assert op('emitir',pedido='a')['erro']=='ambiguo'
    page.locator('#imprimir').last.evaluate('b=>b.disabled=true')
    assert op('prepararBoletim',pedido='a')['pronto']
    page.set_content(ficha)
    op()
    op(aba="9 - TERRENO")
    page.evaluate("()=>{document.getElementById('detalhes').hidden=true}")
    assert not op('fichaAberta')['ok'], 'Uma ficha oculta não é contexto válido para emitir'
    page.set_content(ficha.replace(cadastro,""))
    op()
    op(aba="9 - TERRENO")
    assert not op('fichaAberta')['ok'], 'Sem acesso à impressão, a emissão deve consultar a ficha novamente'
    print('OK - aba Cadastro, carregamento, botão desabilitado, duplicidade e modo Consulta')

    form = """<form target="_blank" action="https://gpi12.cloud.el.com.br/acessoclientbase/report/?formato=pdf" method="post">
      <input type="hidden" name="exemplo" value="teste de emissão">
      <button type="submit" name="formato" value="pdf">Criar</button>
    </form>"""
    page.set_content(botao.replace('id="imprimir"','id="outro" onclick="throw Error()"') + ficha + '<iframe></iframe>')
    page.evaluate("""html=>{
        window.envios=[];
        window.original=HTMLFormElement.prototype.submit;
        window.originalQuadro=frames[0].HTMLFormElement.prototype.submit;
        frames[0].document.body.innerHTML=html;
        window.formulario=frames[0].document.forms[0];
        window.fetch=(url,opcoes)=>new Promise(resolve=>{
            envios.push({url,method:opcoes.method,campos:Object.fromEntries(opcoes.body),
                responder:(texto,tipo,status)=>resolve(new Response(texto,{headers:{'Content-Type':tipo},status}))});
        });
        imprimir.onclick=()=>formulario.requestSubmit(formulario.querySelector('button'));
    }""",form)
    boletim = page.pdf(format="A4")
    def responder(n,texto,tipo="application/octet-stream",status=200):
        conteudo = texto if isinstance(texto, bytes) else texto.encode()
        page.evaluate("""([n,dados,...resposta])=>
            envios[n].responder(Uint8Array.from(atob(dados),c=>c.charCodeAt(0)),...resposta)""",
            [n,b64encode(conteudo).decode(),tipo,status])
    assert op("emitir",pedido="a")["enviado"]
    page.evaluate("()=>document.body.insertAdjacentHTML('beforeend','<div class=loading>Aguarde</div>')")
    assert op("prepararBoletim",pedido="a")["pronto"]
    assert op("emitir",pedido="a")["enviado"] and page.evaluate("()=>envios.length")==1
    page.locator(".loading").evaluate("e=>e.remove()")
    assert page.evaluate("()=>envios[0].campos")=={"exemplo":"teste de emissão","formato":"pdf"}
    assert page.evaluate("()=>envios[0].method")=="POST"
    assert not op("pdf",pedido="a")["pronto"] and op("pdf",pedido="a")["enviado"]
    assert not op("pdf",pedido="b")["ok"]
    op("cancelarBoletim",pedido="a")
    page.evaluate("()=>{imprimir.onclick=()=>formulario.submit()}")
    assert op("emitir",pedido="b")["enviado"]
    op("cancelarBoletim",pedido="a")
    responder(0,"%PDF-1.4 anterior")
    assert not op("pdf",pedido="b")["pronto"], "Uma resposta atrasada não pode trocar o boletim"
    responder(1,boletim)
    page.wait_for_function("()=>window.__pmvniPdf.resultado", timeout=2000)
    pdf=op("pdf",pedido="b")
    assert pdf["tipo"]=="application/pdf" and b64decode(pdf["base64"])==boletim
    assert page.evaluate("()=>original===HTMLFormElement.prototype.submit && originalQuadro===frames[0].HTMLFormElement.prototype.submit")
    op("cancelarBoletim",pedido="b")
    for n, (texto,tipo,status) in enumerate([("HTML fictício","application/pdf",200),("%PDF-1.7 ficticio","application/pdf",500)],2):
        assert op("emitir",pedido=str(n))["enviado"]
        responder(n,texto,tipo,status)
        page.wait_for_function("()=>window.__pmvniPdf.resultado",timeout=2000)
        resposta=op("pdf",pedido=str(n))
        assert resposta["erro"] and "base64" not in resposta and "HTML fictício" not in str(resposta)
        op("cancelarBoletim",pedido=str(n))
    assert len(page.context.pages)==1
    page.evaluate("""()=>{
        imprimir.onclick=()=>{};
        window.tentar=()=>formulario.submit();
    }""")
    assert not op("emitir",pedido="tardio")["enviado"]
    page.evaluate("""()=>{
        document.querySelector('input[tid$="inscricaoMunicipal"]').value="01011111111002";
        tentar();
    }""")
    tardio=op("pdf",pedido="tardio")
    assert tardio["pronto"] and not tardio["enviado"] and tardio["erro"]=="ficha alterada"
    assert page.evaluate("()=>envios.length")==4
    op("cancelarBoletim",pedido="tardio")
    print("OK - formulário em quadro, requestSubmit e submit, sem janela externa, duplicação ou resposta cruzada")
    browser.close()
