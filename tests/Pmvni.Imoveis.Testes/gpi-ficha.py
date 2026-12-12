"""Ensaio local da ficha do GPI com dados fictícios. Requer Python, Playwright e Edge."""
from pathlib import Path
import re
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
    print('OK - Edge offline, 2 etapas do GPI, sem leitura de outro cadastro')
    browser.close()
