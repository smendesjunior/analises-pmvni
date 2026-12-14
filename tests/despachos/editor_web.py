"""Exercita o despacho.html incorporado, com o Chromium do Edge e mensagens locais.
Na raiz do Editor, execute python tests/despachos/editor_web.py (requer playwright).
"""
from pathlib import Path
import unittest

from playwright.sync_api import sync_playwright


class DespachoWeb(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.pw = sync_playwright().start()
        cls.browser = cls.pw.chromium.launch(channel="msedge", headless=True)
        cls.html = (Path(__file__).parents[2] / "src/Pmvni.App/Recursos/despacho.html").read_text("utf-8")

    @classmethod
    def tearDownClass(cls):
        cls.browser.close()
        cls.pw.stop()

    def setUp(self):
        self.page = self.browser.new_page(viewport={"width": 1240, "height": 760})
        self.page.set_default_timeout(2000)
        self.erros = []
        self.page.on("pageerror", lambda e: self.erros.append(str(e)))
        self.js = self.page.evaluate
        self.js("""() => {
          window.mensagens = [];
          window.chrome.webview = {
            postMessage: d => mensagens.push(d),
            addEventListener: (_, f) => window.receber = data => f({data})
          };
        }""")
        self.page.set_content(self.html)
        self.js("""() => {
          receber({tipo:'modelo', larguraPt:595, alturaPt:842, fonte:'Verdana', tamanhoPt:11,
            margemEsquerdaPt:50, margemDireitaPt:50, topoDoCorpoPt:60, margemBaixoPt:50,
            linhas:[], imagens:[], rodape:[]});
          window.abrir = () => {
            const campos = ['texto', 'outro', 'simples'].map(chave => ({chave, rotulo:chave}));
            receber({tipo:'documento',versao:1,grupos:[{id:'teste',visivel:true,campos}],
              paragrafos:campos.map(c => ({grupo:'teste',
                formato:{antesPt:0,depoisPt:6,recuoEsquerdoPt:0,entrelinha:1,tamanhoPt:11},
                trechos:[{...c, texto:'Conferir área',direto:true,curto:c.chave==='simples',formatavel:c.chave!=='simples'}]}))});
            escolher('texto');
            getSelection().selectAllChildren(ativo);
            refletir();
            mensagens.length = 0;
          };
          abrir();
        }""")

    def tearDown(self):
        self.page.close()
        self.assertEqual([], self.erros)

    def test_folha_acompanha_a_janela_ate_o_zoom_manual(self):
        for largura in [1076, 742, 567, 915, 320, 1100]:
            with self.subTest(largura=largura):
                self.page.set_viewport_size({"width": largura, "height": 710})
                self.page.wait_for_function("""() => area.scrollWidth === area.clientWidth &&
                    Math.abs(area.clientWidth - escala.getBoundingClientRect().width - 20) < 8""")
                self.assertEqual(0, self.js("area.scrollTop"))
                self.assertEqual([2,2,2], self.js("""() => {
                  const r = document.querySelector('header').getBoundingClientRect();
                  return [r.left, r.top, innerWidth - r.right];
                }"""))
        self.page.click('[data-tab="exibir"]')
        self.page.click('[data-action="zoomPagina"]')
        self.page.wait_for_function("() => area.scrollHeight === area.clientHeight")
        self.page.click('[data-action="zoom100"]')
        self.page.set_viewport_size({"width": 905, "height": 645})
        self.js("() => new Promise(resolve => requestAnimationFrame(() => requestAnimationFrame(() => resolve(true))))")
        self.assertEqual(1, self.js("zoom"))
        self.page.click('[data-action="zoomLargura"]')
        self.page.wait_for_function("() => zoom > 1 && area.scrollWidth === area.clientWidth")

    def test_sombra_da_folha_independe_do_zoom(self):
        for fator in [0.4, 1, 1.33, 2.5]:
            with self.subTest(fator=fator):
                pixel, limite, margem = self.js("""z => {
                  definirZoom(z);
                  const css = getComputedStyle(escala);
                  return [parseFloat(css.getPropertyValue('--pixel')) * zoom,
                    parseFloat(css.overflowClipMargin), parseFloat(getComputedStyle(area).paddingTop)];
                }""", fator)
                self.assertAlmostEqual(1, pixel, places=4)
                self.assertGreaterEqual(min(limite, margem), 10)

    def test_formatacao_e_persistencia(self):
        for cmd, chave, valor in [
            ("bold", "negrito", True), ("italic", "italico", True),
            ("underline", "sublinhado", True), ("strikeThrough", "tachado", True),
            ("superscript", "posicao", "superscript"), ("subscript", "posicao", "subscript"),
            ("insertUnorderedList", "lista", "Marcadores"), ("insertOrderedList", "lista", "Numerada"),
            ("justifyCenter", "alinhamento", "Centro"), ("justifyRight", "alinhamento", "Direita"),
            ("justifyFull", "alinhamento", "Justificado"),
        ]:
            with self.subTest(cmd=cmd):
                self.js("abrir()")
                self.page.click(f"[data-cmd={cmd}]")
                p = self.js("mensagens.filter(m=>m.tipo==='editar').at(-1).rico[0]")
                self.assertEqual(valor, p.get(chave, p["trechos"][0].get(chave)), p)
                self.assertEqual("Conferir área", self.js("ativo.textContent"))
                self.assertEqual(1, self.js("mensagens.filter(m=>m.tipo==='editar').length"))
                self.assertEqual(p, self.js("p=>{rico(ativo,[p]);return ler(ativo)[0]}",p))

    def test_selecao_e_ia(self):
        self.js("""() => {
            ativo.innerHTML='<div style="text-align:right"><span style="color:#117733"><b>Conferir área</b></span></div>';
            reporSelecao(ativo,[9,13]); refletir();
        }""")
        self.page.select_option("#escopo","trecho")
        self.page.fill("#instrucao","Corrigir")
        self.page.click("#pedir")
        m = self.js("mensagens.at(-1)")
        self.assertEqual("ia", m["tipo"])
        self.assertEqual("Direita", m["rico"][0]["alinhamento"])
        self.assertEqual([dict(texto="área", negrito=True, cor="117733")], m["rico"][0]["trechos"])
        self.js("""() => {
            receber({tipo:'fimIa',pedido:'antigo'});
            receber({tipo:'resposta',pedido:'1',rico:[{trechos:[{texto:'cota',negrito:true,cor:'117733'}]}]});
            receber({tipo:'fimIa',pedido:'1'});
        }""")
        self.assertEqual("Conferir cota", self.js("ativo.textContent"))
        self.assertEqual(1,self.js("ler(ativo).length"))
        self.assertEqual("Aplicar", self.page.inner_text("#pedir"))

    def test_cancelar_e_resposta_obsoleta(self):
        self.js("""() => {
          $('#instrucao').value='Rever'; pedirIa(); pedirIa();
          receber({tipo:'resposta',pedido:'1',rico:[{trechos:[{texto:'Atrasado'}]}]});
          receber({tipo:'fimIa',pedido:'1'});
        }""")
        self.assertEqual("Conferir área",self.js("ativo.textContent"))
        self.page.fill("#instrucaoDocumento","Rever tudo")
        self.page.click("#aplicarDocumento")
        self.js("receber({tipo:'estadoInstrucao', ocupado:true})")
        self.assertTrue(self.page.is_enabled("#aplicarDocumento"))
        self.page.click("#aplicarDocumento")
        self.assertEqual("cancelarInstrucao",self.js("mensagens.at(-1).tipo"))
        self.js("receber({tipo:'estadoInstrucao', ocupado:false})")
        self.assertTrue(self.page.is_enabled("#instrucaoDocumento"))

    def test_tabela(self):
        self.js("inserirTabela(2,2)")
        for acao, linhas, colunas in [
            ("linhaAcima",3,2), ("linhaAbaixo",4,2), ("colEsq",4,3), ("colDir",4,4),
            ("delLinha",3,4), ("delCol",3,3), ("delTabela",0,0)
        ]:
            self.js("a=>document.querySelector('[data-tab-op='+a+']').click()",acao)
            self.assertEqual([linhas,colunas],self.js("[ativo.querySelectorAll('tr').length, ativo.querySelectorAll('tr:first-child td').length]"),acao)

    def test_colar_limpar_e_campo_curto(self):
        self.js("""inserirColado('<p><b>Um</b> <i>dois</i></p><p>três</p>','',false)""")
        self.assertEqual(2, self.js("ler(ativo).length"))
        self.assertTrue(self.js("ler(ativo)[0].trechos[0].negrito"))
        self.js("acoes.selTudo(); comando('removeFormat')")
        self.assertFalse(self.js("ler(ativo).some(p=>p.trechos.some(t=>t.negrito||t.italico))"))
        self.js(r"""escolher('simples'); acoes.selTudo(); inserirColado('', 'uma\r\nduas',true)""")
        self.assertEqual("uma duas",self.js("ativo.textContent"))
        self.assertTrue(self.page.is_disabled("[data-cmd=bold]"))

    def test_localizar_e_substituir_em_janela_estreita(self):
        self.page.set_viewport_size({"width": 320, "height": 335})
        self.js("acoes.substituir()")
        self.assertTrue(self.js("""() => {
          const b=document.querySelector('#busca'), r=b.getBoundingClientRect();
          return r.left>=0 && r.right<=innerWidth && b.scrollWidth<=b.clientWidth &&
            r.top>=0 && r.bottom<=innerHeight;
        }"""))
        self.page.fill("#buscaTexto","área")
        self.page.check("#buscaInteira")
        self.assertEqual("1 de 3", self.page.inner_text("#buscaConta"))
        self.page.click('[data-b=prox]')
        self.assertEqual("2 de 3", self.page.inner_text("#buscaConta"))
        self.page.click('[data-b=ant]')
        self.page.fill("#trocaTexto","fachada")
        self.page.click('[data-b=um]')
        self.assertEqual("Conferir fachada", self.js("fluxo.querySelector('[data-chave=texto]').textContent"))
        self.page.click('[data-b=todos]')
        self.assertEqual(3, self.js("fluxo.textContent.split('fachada').length-1"))
        self.page.click('[data-b=fechar]')
        self.assertTrue(self.page.is_hidden("#busca"))

    def test_navegacao_e_conferencia_sem_cortar(self):
        self.page.set_viewport_size({"width": 320, "height": 340})
        self.js("""() => {
          ativo.textContent = 'Conferir  ' + 'acessibilidade '.repeat(7) + 'da circulação';
          acoes.navegacao();
        }""")
        self.assertTrue(self.page.inner_text("#navegacao button:first-of-type").endswith("circulação"))
        self.js("acoes.verificar()")
        self.assertTrue(self.js("""() => ['#verificacao','#achadosTexto','#achadosTexto small'].every(q=>{
          const e=document.querySelector(q); return e && e.scrollWidth<=e.clientWidth;
        })"""))
        self.page.click("#corrigirEspacos")
        self.assertNotIn("  ",self.js("fluxo.textContent"))
        self.js("acoes.atalhos()")
        self.assertTrue(self.page.is_visible("#atalhos"))
        self.page.keyboard.press("Escape")
        self.assertTrue(self.page.is_hidden("#atalhos"))

    def test_menus_em_janela_baixa(self):
        self.page.set_viewport_size({"width":560,"height":222})
        for id in ["popMarca","popCor","popTabela","popSimbolos","popCaixa","popData"]:
            with self.subTest(id=id):
                self.js("id=>abrirPopup(id,document.querySelector('[data-pop='+id+']'))",id)
                b=self.page.locator("#"+id).bounding_box()
                self.assertGreaterEqual(min(b["x"],b["y"]),0)
                self.assertLessEqual(b["height"]+b["y"],222)
                self.assertLessEqual(b["width"]+b["x"],560)


    def _selecionar(self, inicio, fim):
        self.js("limites => {reporSelecao(ativo, limites); refletir(); mensagens.length = 0}", [inicio, fim])

    def _texto_gravado(self):
        edicoes = self.js("mensagens.filter(m=>m.tipo==='editar')")
        self.assertEqual(1, len(edicoes), edicoes)
        self.assertEqual("texto", edicoes[0]["chave"])
        self.assertEqual(edicoes[0]["rico"], self.js("ler(ativo)"))
        self.js("mensagens.length=0")
        return edicoes[0]["rico"][0]["trechos"]

    def test_fonte_tamanho_e_passos_na_selecao(self):
        self._selecionar(9, 13)
        self.page.select_option("#fonte", "Times New Roman")
        self.assertEqual("Times New Roman", self._texto_gravado()[-1]["fonte"])
        self.page.select_option("#size", "10.5")
        for acao, esperado in [(None, 10.5), ("crescer", 11), ("encolher", 10.5)]:
            if acao:
                self.page.click(f"[data-action={acao}]")
            self.assertEqual([{"texto": "Conferir "}, {"texto": "área", "fonte": "Times New Roman",
                              "tamanho_pt": esperado}], self._texto_gravado())
            self.assertEqual("área", self.js("getSelection().toString()"))

    def test_cores_realce_e_botoes_de_reaplicacao(self):
        self._selecionar(9, 13)
        for menu, seletor, propriedade, esperado, limpar, botao in [
            ("popCor", '[data-cor="#174c9b"]', "cor", "174C9B", '[data-cor="#101010"]', "#btCor"),
            ("popMarca", '[data-marca="#00ffff"]', "marca", "Ciano", '[data-marca="transparent"]', "#btMarca"),
        ]:
            with self.subTest(menu=menu):
                for entrada, aplicar in [(seletor, True), (limpar, False), (None, True)]:
                    if entrada:
                        self.page.click(f"[data-pop={menu}]")
                    self.page.click(entrada or botao)
                    self.assertTrue(self.page.is_hidden("#" + menu))
                    ts = self._texto_gravado()
                    self.assertEqual({"texto": "Conferir "}, ts[0])
                    self.assertEqual("área", ts[-1]["texto"])
                    if aplicar:
                        self.assertEqual(esperado.casefold(), ts[-1][propriedade].casefold())
                    else:
                        self.assertIn(ts[-1].get(propriedade), (None, "Nenhuma"))

    def test_caixa_respeita_formatos_e_pontuacao(self):
        for modo, esperado in [
            ("maiusculas", "ÁREA ÚTIL. AÇÃO"), ("minusculas", "área útil. ação"),
            ("palavras", "Área Útil. Ação"), ("frase", "Área útil. Ação"), ("alternar", "ÁReA ÚTiL. açÃO"),
        ]:
            with self.subTest(modo=modo):
                self.js("ativo.innerHTML = '<b>ár</b>Ea útIl. AÇão'")
                self._selecionar(0, 15)
                self.page.click("#caixa")
                self.page.click(f"[data-caixa={modo}]")
                ts = self._texto_gravado()
                self.assertEqual(esperado, "".join(t["texto"] for t in ts))
                self.assertEqual({"texto": esperado[:2], "negrito": True}, ts[0])
                self.assertEqual(esperado, self.js("getSelection().toString()"))

    def test_simbolos_data_e_grade_da_tabela(self):
        self.page.click("[data-tab=inserir]")
        self._selecionar(9, 13)
        self.page.click("[data-pop=popSimbolos]")
        self.page.click('#simbolos [data-texto="m²"]')
        self.assertEqual("Conferir m²", "".join(t["texto"] for t in self._texto_gravado()))
        self._selecionar(9, 11)
        self.page.click("[data-pop=popData]")
        datas = self.page.locator("#datas button")
        self.assertEqual(4, datas.count())
        data = datas.nth(1).inner_text()
        self.assertRegex(data, r"^\d{2}/\d{2}/\d{4}$")
        datas.nth(1).click()
        self.assertEqual("Conferir " + data, "".join(t["texto"] for t in self._texto_gravado()))
        self.page.click("[data-pop=popTabela]")
        alvo = self.page.locator("#grade i").nth(10)
        alvo.hover()
        self.assertEqual(6, self.page.locator("#grade .sel").count())
        alvo.click()
        self.assertTrue(self.page.is_hidden("#popTabela"))
        self.assertEqual([3, 3], self.js("mensagens.at(-1).rico.find(p=>p.tabela).tabela.map(l=>l.length)"))

    def test_numero_por_extenso_no_cursor_ou_na_selecao(self):
        self.page.click("[data-tab=inserir]")
        for numero, extenso, selecionado in [("1.200", "mil e duzentos", True), ("30", "trinta", False)]:
            with self.subTest(numero=numero):
                self.js("t=>{ativo.textContent=t}", "Prazo " + numero + " dias")
                fim = 6 + len(numero)
                self._selecionar(6 if selecionado else fim, fim)
                self.page.click("[data-action=extenso]")
                self.assertEqual(f"Prazo {numero} ({extenso}) dias", "".join(t["texto"] for t in self._texto_gravado()))

    def test_numero_por_extenso_nao_converte_so_os_centavos(self):
        self.js("ativo.textContent='Valor 12,50'")
        self._selecionar(11, 11)
        self.page.click("[data-tab=inserir]")
        self.page.click("[data-action=extenso]")
        self.assertEqual("Valor 12,50", self.js("ativo.textContent"))
        self.assertIn("inteiro", self.page.inner_text("#aviso"))
        self.assertFalse(self.js("mensagens.some(m=>m.tipo==='editar')"))

    def test_atalhos_de_alinhamento_e_limpeza(self):
        for tecla, alinhamento in [("e", "Centro"), ("g", "Direita"), ("j", "Justificado"), ("q", "Esquerda")]:
            with self.subTest(tecla=tecla):
                self.page.keyboard.press("Control+" + tecla)
                self.assertEqual(alinhamento, self.js("mensagens.at(-1).rico[0].alinhamento"))
        self._selecionar(9, 13)
        self.page.keyboard.press("Control+b")
        self.assertTrue(self._texto_gravado()[-1]["negrito"])
        self.page.keyboard.press("Control+Space")
        self.assertFalse(any(t.get("negrito") for t in self._texto_gravado()))
        self.assertEqual("área", self.js("getSelection().toString()"))
        self.page.keyboard.press("Control+t")
        self.assertEqual("Conferir área", self.js("getSelection().toString()"))

    def test_desfazer_e_refazer_enviam_um_comando_por_vez(self):
        self.page.click("[data-action=undo]")
        self.page.click("[data-action=redo]")
        for tecla in ["Control+z", "Control+y", "Control+Shift+z"]:
            self.page.keyboard.press(tecla)
        self.assertEqual(["desfazer", "refazer", "desfazer", "refazer", "refazer"],
                         self.js("mensagens.map(m=>m.tipo)"))
        self.page.fill("#instrucaoDocumento", "Rever o texto")
        self.page.keyboard.press("Control+z")
        self.assertEqual(5, self.js("mensagens.length"), "O desfazer da instrução atingiu o despacho")


    def test_pincel_copia_e_cancela_sem_perder_selecao(self):
        self.js("""ativo.innerHTML='<span style="font-size:14pt;color:#174c9b"><b>Conferir</b></span> área'""")
        self._selecionar(3, 3)
        self.page.click("#btPincel")
        self.assertEqual("true", self.page.get_attribute("#btPincel", "aria-pressed"))
        self.page.keyboard.press("Escape")
        self.assertEqual("false", self.page.get_attribute("#btPincel", "aria-pressed"))
        self.assertEqual(0, self.js("mensagens.length"))
        self.page.click("#btPincel")
        self._selecionar(9, 13)
        self.page.dispatch_event("[data-chave=texto]", "mouseup")
        self.page.wait_for_function("mensagens.some(m=>m.tipo==='editar')")
        ultimo = self._texto_gravado()[-1]
        self.assertEqual("área", ultimo["texto"])
        self.assertTrue(ultimo["negrito"])
        self.assertEqual("174c9b", ultimo["cor"].lower())
        self.assertEqual(14, ultimo["tamanho_pt"])
        self.assertEqual("false", self.page.get_attribute("#btPincel", "aria-pressed"))

    def test_autocorrecao_backspace_e_ortografia(self):
        self.page.keyboard.type("Medida 30 m2 ")
        self.assertEqual("Medida 30 m²", self.js("ativo.textContent.trim()"))
        self.page.keyboard.press("Backspace")
        self.assertEqual("Medida 30 m2", self.js("ativo.textContent.trim()"))
        self.page.click("[data-tab=revisao]")
        self.page.click("#btAuto")
        self.page.click("#btOrtografia")
        self.assertTrue(self.js("listaDeCampos().every(c=>!c.spellcheck)"))
        self.assertEqual("false", self.page.get_attribute("#btAuto", "aria-pressed"))
        self.page.keyboard.type("m3 ")
        self.assertTrue(self.js("ativo.textContent.trim().endsWith('m3')"))
        self.page.click("#btOrtografia")
        self.assertTrue(self.js("listaDeCampos().every(c=>c.spellcheck)"))

    def test_quebra_de_linha_e_campo_seguinte(self):
        self._selecionar(8, 9)
        self.page.click("[data-tab=inserir]")
        self.page.click("[data-action=quebra]")
        self.assertEqual(["Conferir", "área"], self.js("mensagens.at(-1).rico.map(p=>p.trechos.map(t=>t.texto).join(''))"))
        self.page.keyboard.press("Tab")
        self.assertEqual("outro", self.js("document.activeElement.dataset.chave"))
        self.page.keyboard.press("Shift+Tab")
        self.assertEqual("texto", self.js("document.activeElement.dataset.chave"))

    def test_marcas_de_paragrafo_e_recolher_faixa(self):
        self.page.click("#btMarcas")
        self.assertEqual("true", self.page.get_attribute("#btMarcas2", "aria-pressed"))
        self.page.click("[data-tab=exibir]")
        self.page.click("#btMarcas2")
        self.assertEqual("false", self.page.get_attribute("#btMarcas", "aria-pressed"))
        self.page.click("[data-action=recolher]")
        self.assertTrue(self.page.is_hidden("[data-action=recolher]"))
        self.page.keyboard.press("Control+F1")
        self.assertTrue(self.page.is_visible("[data-action=recolher]"))
        self.assertFalse(self.js("mensagens.some(m=>m.tipo==='editar')"))


if __name__ == "__main__":
    unittest.main()
