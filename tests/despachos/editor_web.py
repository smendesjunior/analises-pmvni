"""Exercita o despacho.html incorporado, com o Chromium do Edge e mensagens locais.
Na raiz do Editor, execute python tests/despachos/editor_web.py (requer playwright).
"""
from base64 import b64encode
from pathlib import Path
import re
import unittest

from playwright.sync_api import sync_playwright


class DespachoWeb(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.pw = sync_playwright().start()
        cls.browser = cls.pw.chromium.launch(channel="msedge", headless=True)
        recursos = Path(__file__).parents[2] / "src/Pmvni.App/Recursos"
        cls.html = (recursos / "despacho.html").read_text("utf-8")
        cls.motor = (recursos / "gramatica-despacho.js").read_text("utf-8")
        cls.dicas = (recursos / "dicas.js").read_text("utf-8")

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
        # Mesma origem e ordem da folha embutida no WebView2. Só o HTML em memória pode ser carregado.
        url = "https://folha.pmvni.invalid/despacho.html"
        self.page.route("**/*", lambda r: r.fulfill(body=self.html, content_type="text/html; charset=utf-8")
                        if r.request.url == url else r.abort())
        self.page.add_init_script(script=self.motor + """
        (() => {
          window.mensagens = [];
          window.chrome.webview = {
            postMessage: d => {
              if (d.tipo === 'pronto') window.motorAoAbrir = typeof window.GramaticaDespacho?.verificar;
              if (d.tipo === 'estadoBarra') window.barra = d;
              else mensagens.push(d);
            },
            addEventListener: (_, f) => window.receber = data => f({data})
          };
        })();""")
        self.page.goto(url)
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

    def test_data_segue_o_corpo_mesmo_quando_a_assinatura_precisa_de_outra_pagina(self):
        paginas, espaco, inteira = self.js("""() => {
          const linha = (texto, estilo = 'Corpo') => ({estilo, trechos:[{texto}],
            formato:{antesPt:estilo === 'Data' ? 18 : 0, depoisPt:6, recuoEsquerdoPt:0,
              entrelinha:1, tamanhoPt:11, mantemComProximo:estilo === 'Data'}});
          receber({tipo:'documento',versao:2,grupos:[],paragrafos:[
            ...Array.from({length:32}, () => linha('Texto do despacho.')), linha(''),
            linha('Data por extenso', 'Data'), ...Array.from({length:7}, () => linha('Assinatura'))]});
          paginar();
          const data = fluxo.querySelector('[data-estilo=Data]'), bloco = fluxo.querySelector('.fecho');
          const ultimo = data.previousElementSibling.getBoundingClientRect(), caixa = data.getBoundingClientRect();
          const pagina = el => paginaDe(el.getBoundingClientRect().top);
          return [[paginaDe(ultimo.top), pagina(data), pagina(bloco)], (caixa.top - ultimo.bottom) / PX / zoom,
            bloco.children.length === 7 && !bloco.contains(data) && pagina(bloco.lastElementChild) === pagina(bloco)];
        }""")
        self.assertEqual(paginas, [1, 1, 2])
        self.assertAlmostEqual(espaco, 18, delta=0.25)
        self.assertTrue(inteira)

    def test_assinatura_acompanha_a_data_e_reserva_o_selo_abaixo_do_cabecalho(self):
        for manual in (False, True):
            with self.subTest(manual=manual):
                medidas = self.js("""manual => {
                  if (manual) {
                    nativo = false;
                    fluxo.classList.remove('nativo');
                    fluxo.removeAttribute('style');
                  }
                  receber({...modelo, tipo:'modelo', topoDoCorpoPt:84.55, margemBaixoPt:105.65,
                    reservaAssinaturaPt:52});
                  const linha = (texto, estilo, antesPt=0, depoisPt=8, tamanhoPt=11) => ({
                    estilo, trechos:[{texto}], formato:{antesPt,depoisPt,tamanhoPt,entrelinha:1.5,recuoEsquerdoPt:0}});
                  receber({tipo:'documento',versao:2,grupos:[],paragrafos:[
                    linha('Texto','Corpo'), linha('Data por extenso','Data',18,26,12),
                    linha('','Vazio',10,16), linha('_'.repeat(35),'Assinatura'),
                    linha('Nome','Assinatura'), linha('Cargo','Assinatura'),
                    linha('Registro','Assinatura',0,8,9), linha('Matrícula','Assinatura',0,8,9),
                    linha('','Vazio',18,1)]});
                  const corpo = fluxo.firstElementChild, data = fluxo.querySelector('[data-estilo=Data]');
                  const bloco = fluxo.querySelector('.fecho'), traco = bloco.children[1];
                  return [390,420,490,390].map(altura => {
                    corpo.style.height = pt(altura);
                    paginar();
                    const y = el => (el.getBoundingClientRect().top - fluxo.getBoundingClientRect().top) / PX / zoom;
                    return [totalPaginas, y(traco), y(data), y(traco) % (modelo.alturaPt + VAO),
                      bloco.getClientRects().length, bloco.lastElementChild.textContent];
                  });
                }""")
                self.assertEqual([m[0] for m in medidas], [1, 1, 2, 1])
                self.assertAlmostEqual(medidas[1][1] - medidas[0][1], 30, delta=0.1)
                self.assertEqual(medidas[0], medidas[-1])
                self.assertGreaterEqual(medidas[2][3], 84.55 + 52 - 0.1)
                self.assertLess(medidas[2][2], 842)
                for m in medidas:
                    self.assertEqual(m[4:], [1, "Matrícula"])

    def test_foco_sem_fundo_ou_sublinhado_e_marcador_obrigatorio_vermelho(self):
        for chave in ("texto", "simples"):
            campo = self.page.locator(f'[data-chave="{chave}"]')
            campo.click()
            self.assertEqual(["rgba(0, 0, 0, 0)", "none"], campo.evaluate(
                "e => [getComputedStyle(e).backgroundColor, getComputedStyle(e).boxShadow]"))
        campo.evaluate("e => { e.replaceChildren(); definirMarcador(e, '[preencher: Protocolo]'); }")
        for acao in ("focus", "blur"):
            campo.evaluate("(e, acao) => e[acao]()", acao)
            self.assertEqual(["rgba(0, 0, 0, 0)", "none", "rgb(179, 56, 40)"], campo.evaluate(
                "e => [getComputedStyle(e).backgroundColor, getComputedStyle(e).boxShadow, getComputedStyle(e, '::before').color]"))

    def test_so_o_aviso_vermelho_tem_realce_e_e_substituido_ao_digitar(self):
        self._campos_vermelhos()
        self.js("""() => {
            const novo = structuredClone(dados);
            Object.assign(novo.paragrafos[1].trechos[1], {texto:'Texto comum',valor:'Texto comum',faltando:null});
            novo.paragrafos[2].trechos[1].direto = true;
            receber(novo);
        }""")
        estilo = """e => {
            const aviso = getComputedStyle(e, '::before');
            return [aviso.content, aviso.backgroundColor, aviso.boxShadow];
        }"""
        protocolo = self.page.locator('[data-chave="cabecalho:protocolo"]')
        comum = self.page.locator('[data-chave="cabecalho:data"]')
        grupo = self.page.locator('[data-chave="grupo:"]')
        repouso = protocolo.evaluate(estilo)
        self.assertNotEqual("rgba(0, 0, 0, 0)", repouso[1])
        protocolo.click()
        foco = protocolo.evaluate(estilo)
        self.assertIn("[preencher: Protocolo]", foco[0])
        self.assertNotEqual(repouso[1], foco[1])
        self.assertNotEqual("none", foco[2])
        self.page.keyboard.press("Tab")
        self.assertEqual("grupo:", self.js("document.activeElement.dataset.chave"))
        self.assertIn("[preencher: Grupo]", grupo.evaluate(estilo)[0])
        self.page.keyboard.press("Shift+Tab")
        self.page.keyboard.press("F8")
        self.assertEqual("grupo:", self.js("document.activeElement.dataset.chave"))
        self.page.keyboard.insert_text("Teste")
        self.assertEqual("Teste", grupo.text_content())
        self.assertEqual(["none", "rgba(0, 0, 0, 0)", "none"], grupo.evaluate(estilo))
        self.assertEqual([], self.js("ativo.getAnimations().map(a => a.animationName)"))
        comum.click()
        self.assertTrue(self.js("getSelection().isCollapsed"))
        self.page.keyboard.insert_text("X")
        self.assertEqual("Texto comum", comum.text_content().replace("X", ""))
        self.assertEqual(["none", "rgba(0, 0, 0, 0)", "none"], comum.evaluate(estilo))
        self.assertEqual(["cabecalho:protocolo"], self.js("pendencias().map(c => c.dataset.chave)"))

    def _menu_na_letra(self, posicao, trecho=None, escala=1):
        x, y = self.js("""pos => {
            const w = document.createTreeWalker(ativo, NodeFilter.SHOW_TEXT);
            while (w.nextNode()) {
                const no = w.currentNode;
                if (pos >= no.length) {pos -= no.length; continue;}
                const r = document.createRange();
                r.setStart(no, pos); r.setEnd(no, pos + 1);
                const b = r.getBoundingClientRect();
                return [Math.round(b.left + b.width / 2), Math.round(b.top + b.height / 2)];
            }
        }""", posicao)
        self.page.mouse.click(x, y, button="right")
        return dict(tipo="sugestoes", versao=self.js("dados.versao"), trecho=trecho,
                    x=round(x * escala), y=round(y * escala), itens=["resultado"])

    def _colar_html(self, html):
        self.js("""html => { const d = new DataTransfer();
            d.setData('text/html', html);
            ativo.dispatchEvent(new ClipboardEvent('paste', {clipboardData:d,bubbles:true,cancelable:true})); }""", html)

    def test_corretor_aceita_a_palavra_selecionada_pelo_webview_e_preserva_o_desfazer(self):
        self.page.keyboard.insert_text("O resutado é final.")
        self.js("Object.defineProperty(window, 'devicePixelRatio', {value: 1.5})")
        pedido = self._menu_na_letra(4, "resutado", escala=1.5)
        self.js("""d => {
            getSelection().setBaseAndExtent(ativo.firstChild, 2, ativo.firstChild, 10);
            receber(d);
            return new Promise(ok => setTimeout(ok, 0));
        }""", pedido)
        self.assertEqual(1, self.page.locator("#contexto .sugestao").count())
        self.assertEqual("resutado", self.js("getSelection().toString()"))
        self.page.locator("#contexto .sugestao").click()
        self.assertEqual("O resultado é final.", self.js("ativo.textContent"))
        self.page.keyboard.insert_text("s")
        self.assertEqual("O resultados é final.", self.js("ativo.textContent"))
        self.assertEqual([False, False, False], self.js("mensagens.filter(m=>m.tipo==='editar').map(m=>!!m.continua)"))
        self.page.keyboard.press("Control+z")
        self.assertEqual("desfazer", self.js("mensagens.at(-1).tipo"))

    def test_corretor_menu_deixa_o_ponto_do_clique_livre_para_o_webview(self):
        self.page.keyboard.insert_text("O resutado é final.")
        pedido = self._menu_na_letra(4)
        self.assertTrue(self.js("({x,y})=>ativo.contains(document.elementFromPoint(x,y))", pedido))
        for largura, altura, x, y in ((1240, 760, pedido["x"], pedido["y"]), (1240, 760, 1190, 720), (340, 320, 170, 160)):
            with self.subTest(largura=largura, x=x):
                self.page.set_viewport_size(dict(width=largura, height=altura))
                self.js("([x,y])=>abrirContexto(x,y)", [x, y])
                caixa = self.page.locator("#popContexto").bounding_box()
                direita, baixo = caixa["x"] + caixa["width"], caixa["y"] + caixa["height"]
                self.assertTrue(caixa["x"] > x + 4 or direita < x - 4 or caixa["y"] > y + 4 or baixo < y - 4, caixa)
                self.assertTrue(0 <= caixa["x"] < direita <= largura and 0 <= caixa["y"] < baixo <= altura, caixa)

    def test_corretor_rejeita_resposta_do_outro_clique_ou_de_outra_versao(self):
        self.page.keyboard.insert_text("O resutado é final.")
        anterior = self._menu_na_letra(4)
        self.page.keyboard.press("Escape")
        agora = self._menu_na_letra(15)
        for pedido in (anterior, {**agora, "versao": 0}, {**agora, "trecho": "resutado"},
                       {**agora, "x": None}, dict(tipo="sugestoes", itens=["resultado"])):
            with self.subTest(pedido=pedido):
                self.js("d => receber(d)", pedido)
                self.assertEqual(0, self.page.locator("#contexto .sugestao").count())
        self.assertEqual("O resutado é final.", self.js("ativo.textContent"))
        self.assertEqual(1, self.js("mensagens.filter(m=>m.tipo==='editar').length"))

    def test_corretor_revalida_texto_e_selecao_ao_receber_e_ao_aplicar(self):
        for depois in (False, True):
            for mudar in ("texto", "selecao", "campo"):
                with self.subTest(depois=depois, mudar=mudar):
                    self.js("abrir()")
                    self.page.keyboard.insert_text("O resutado é final.")
                    pedido = self._menu_na_letra(4)
                    if depois:
                        self.js("d => receber(d)", pedido)
                        self.assertEqual(1, self.page.locator("#contexto .sugestao").count())
                    if mudar == "texto":
                        self.js("ativo.firstChild.replaceData(2, 8, 'aumento')")
                    elif mudar == "selecao":
                        self.js("getSelection().setBaseAndExtent(ativo.firstChild, 13, ativo.firstChild, 18)")
                    else:
                        self.js("escolher('outro')")
                    if depois:
                        self.js("document.querySelector('#contexto .sugestao')?.click()")
                    else:
                        self.js("d => receber(d)", pedido)
                        self.assertEqual(0, self.page.locator("#contexto .sugestao").count())
                    self.assertEqual("O aumento é final." if mudar == "texto" else "O resutado é final.",
                                     self.js("buscar('texto').textContent"))
                    self.assertEqual("Conferir área", self.js("buscar('outro').textContent"))
                    self.assertEqual(1, self.js("mensagens.filter(m=>m.tipo==='editar').length"))

    def test_corretor_reconhece_palavra_inteira_entre_estilos_no_texto_colado(self):
        self._colar_html("O re<b>sutado</b> é final.")
        pedido = self._menu_na_letra(3)
        self.js("d => receber(d)", pedido)
        self.page.locator("#contexto .sugestao").click()
        self.assertEqual("O resultado é final.", self.js("ativo.textContent"))
        self.assertEqual("sultado", self.js("mensagens.at(-1).rico[0].trechos.filter(t=>t.negrito).map(t=>t.texto).join('')"))

    def test_corretor_gramatical_preserva_estilos_e_gera_edicao_independente(self):
        self._colar_html("O prazo é à <b>partir</b> de hoje.")
        self.js("verificarGramatica()")
        self._menu_na_letra(10)
        self.page.locator("#contexto .sugestao").first.click()
        self.assertEqual("O prazo é a partir de hoje.", self.js("ativo.textContent"))
        self.assertEqual("partir", self.js("mensagens.at(-1).rico[0].trechos.filter(t=>t.negrito).map(t=>t.texto).join('')"))
        self.assertFalse(self.js("!!mensagens.at(-1).continua"))
        self.page.keyboard.insert_text("!")
        self.assertEqual("O prazo é a partir! de hoje.", self.js("ativo.textContent"))
        self.assertFalse(self.js("!!mensagens.at(-1).continua"))

    def test_corretor_ignora_so_uma_ocorrencia_e_permite_reativar_a_regra(self):
        texto = "O prazo é à partir de hoje e à partir de sexta."
        self.page.keyboard.insert_text(texto)
        self.js("verificarGramatica()")
        self._menu_na_letra(texto.index("à"))
        self.page.get_by_role("menuitem", name="Ignorar", exact=True).click()
        self.assertEqual([texto.rindex("à")], self.js("gram.achados.map(a=>a.achado.de)"))
        self.assertEqual(["à partir"], self.js("achadosDoTexto().map(a=>a.intervalo.toString())"))
        self.js("abrir()")
        self.page.keyboard.insert_text(texto)
        self.js("verificarGramatica()")
        self.assertEqual(2, self.js("gram.achados.length"))
        self._menu_na_letra(texto.index("à"))
        self.page.get_by_role("menuitem", name="Ignorar esta regra nesta sessão").click()
        self.assertEqual(0, self.js("gram.achados.length"))
        self.assertEqual([], self.js("achadosDoTexto()"))
        self.assertEqual(["crase-partir"], self.js("JSON.parse(sessionStorage.getItem(CHAVE_GRAMATICA))"))
        self._menu_na_letra(4)
        self.page.get_by_role("menuitem", name="Reativar regras de gramática").click()
        self.assertEqual(2, self.js("gram.achados.length"))
        self.assertEqual(2, self.js("achadosDoTexto().length"))
        self.assertEqual(texto, self.js("ativo.textContent"))
        self.assertEqual(1, self.js("mensagens.filter(m=>m.tipo==='editar').length"))

    def test_gramatica_sublinha_sem_marcar_o_texto_gravado(self):
        self.assertEqual("function", self.js("window.motorAoAbrir"))
        self.js("""() => { getSelection().selectAllChildren(ativo);
          document.execCommand('insertText', false, 'O prazo conta à partir de hoje e segue.'); verificarGramatica(); }""")
        self.assertEqual(["à partir"], self.js("gram.achados.map(a => a.faixa.toString())"))
        self.assertEqual(1, self.js("CSS.highlights.get('gramatica').size"))
        gravado = self.js("JSON.stringify(mensagens.filter(m => m.tipo === 'editar')) + ativo.innerHTML")
        self.assertIn("à partir de hoje", gravado)
        for marca in ("gram", "highlight", "<span", "<u"):
            self.assertNotIn(marca, gravado)
        caixa = self.js("(() => { const r = gram.achados[0].faixa.getBoundingClientRect(); return [r.left + 4, r.top + r.height / 2]; })()")
        self.page.mouse.click(caixa[0], caixa[1], button="right")
        self.assertTrue(self.page.locator("#contexto .gramMsg").is_visible())
        self.page.locator("#contexto .sugestao").first.click()
        self.js("verificarGramatica()")
        self.assertEqual("O prazo conta a partir de hoje e segue.", self.js("ativo.textContent"))
        self.assertEqual(0, self.js("gram.achados.length"))
        self.js("""() => { document.execCommand('insertText', false, ' Segue à partir de hoje.'); verificarGramatica(); }""")
        self.assertGreater(self.js("gram.achados.length"), 0)
        self.js("document.querySelector('#btOrtografia').click()")
        self.assertFalse(self.js("CSS.highlights.has('gramatica')"))
        self.assertEqual([], self.erros)

    def test_corretor_menu_reune_ortografia_e_gramatica_sem_misturar_os_alvos(self):
        for opcao, esperado in (("partiu", "O prazo é à partiu de hoje."), ("a partir", "O prazo é a partir de hoje.")):
            with self.subTest(opcao=opcao):
                self.js("abrir()")
                self.page.keyboard.insert_text("O prazo é à partir de hoje.")
                self.js("verificarGramatica()")
                pedido = self._menu_na_letra(14)
                self.js("d=>receber(d)", {**pedido, "itens": ["partiu"]})
                self.assertEqual(["partiu", "a partir"], self.page.locator("#contexto .sugestao").all_text_contents())
                self.page.get_by_role("menuitem", name=opcao, exact=True).click()
                self.assertEqual(esperado, self.js("ativo.textContent"))
                self.assertFalse(self.js("!!mensagens.at(-1).continua"))

    def test_corretor_f7_respeita_urls_e_independe_do_sublinhado_automatico(self):
        self.page.keyboard.insert_text("Consultar https://exemplo.invalid/arquivo?codigo=123 à partir de hoje.")
        self.js("verificarGramatica()")
        self.assertEqual(["à partir"], self.js("gram.achados.map(a=>a.trecho)"))
        pedido = self._menu_na_letra(5)
        self.page.keyboard.press("Escape")
        self.js("document.querySelector('#btOrtografia').click()")
        self._menu_na_letra(5)
        self.js("d=>receber(d)", pedido)
        self.assertEqual(0, self.page.locator("#contexto .sugestao").count())
        self.assertFalse(self.js("CSS.highlights.has('gramatica')"))
        self.page.keyboard.press("Escape")
        self.page.keyboard.press("F7")
        self.assertEqual(["à partir"], self.js("achadosDoTexto().map(a=>a.intervalo?.toString())"))
        self.page.locator("#achadosTexto button").click()
        self.assertEqual("à partir", self.js("getSelection().toString()"))
        self.assertEqual(1, self.js("mensagens.filter(m=>m.tipo==='editar').length"))

    def test_corretor_f7_ajusta_apenas_os_espacos_entre_estilos_e_mantem_os_acentos(self):
        self.js("""() => { ativo.innerHTML = '<b>Jose\\u0301</b>  <i>correto</i> , sim.';
            verificarGramatica(); }""")
        self.page.keyboard.press("F7")
        self.assertEqual(["  ", " "], self.js("achadosDoTexto().filter(a=>a.tipo).map(a=>a.intervalo.toString())"))
        self.page.click("#corrigirEspacos")
        self.assertEqual("Jose\u0301 correto, sim.", self.js("ativo.textContent.replaceAll('\\xa0',' ')"))
        self.assertEqual(["Jose\u0301", "correto"], self.js("['b','i'].map(q=>ativo.querySelector(q)?.textContent)"))

    def test_corretor_nao_une_o_fim_de_bloco_ou_celula_ao_trecho_seguinte(self):
        self.js("""() => {
          ativo.innerHTML='<div>Verificar à </div>partir da data indicada.';
          buscar('outro').innerHTML='<table><tr><td>Revisar à </td></tr></table>partir de hoje.';
          verificarGramatica();
        }""")
        self.assertEqual([], self.js("gram.achados.filter(a=>a.achado.regra==='crase-partir').map(a=>a.trecho)"))
        self.assertFalse(self.js("achadosDoTexto().some(a=>a.intervalo?.toString()==='à partir')"))

    def test_corretor_ignorou_a_ocorrencia_mesmo_depois_de_editar_antes_dela(self):
        texto = "O prazo é à partir de hoje e à partir de sexta."
        self.page.keyboard.insert_text(texto)
        self.js("verificarGramatica()")
        self._menu_na_letra(texto.index("à"))
        self.page.get_by_role("menuitem", name="Ignorar", exact=True).click()
        self.js("ativo.firstChild.insertData(0,'Aviso. ')")
        self.js("verificarGramatica()")
        self.assertEqual([texto.rindex("à") + 7], self.js("gram.achados.map(a=>a.achado.de)"))

    def test_corretor_colar_um_sinal_nao_altera_a_palavra_anterior_nem_mescla_edicoes(self):
        self.page.keyboard.insert_text("area")
        self.js("""() => { const clip = new DataTransfer();
          clip.setData('text/plain', ',');
          ativo.dispatchEvent(new ClipboardEvent('paste', {clipboardData:clip,bubbles:true,cancelable:true})); }""")
        self.assertEqual("area,", self.js("ativo.textContent"))
        self.assertEqual([False, False], self.js("mensagens.filter(m=>m.tipo==='editar').map(m=>!!m.continua)"))

    def test_corretor_sugestao_de_espaco_preserva_vizinho_com_acento_decomposto(self):
        self.js("""() => { ativo.innerHTML = '<b>Jose\\u0301</b>  <i>correto</i>.'; verificarGramatica(); }""")
        self._menu_na_letra(5)
        self.page.locator("#contexto .sugestao").first.click()
        self.assertEqual("Jose\u0301 correto.", self.js("ativo.textContent"))
        self.assertEqual(["Jose\u0301", "correto"], self.js("['b','i'].map(q=>ativo.querySelector(q)?.textContent)"))

    def test_corretor_sugestao_gramatical_com_selecao_alterada_nao_edita(self):
        texto = "O prazo é à partir de hoje."
        self.page.keyboard.insert_text(texto)
        self.js("verificarGramatica()")
        self._menu_na_letra(texto.index("à"))
        self.js("getSelection().setBaseAndExtent(ativo.firstChild, 2, ativo.firstChild, 7)")
        self.page.locator("#contexto .sugestao").first.click()
        self.assertEqual(texto, self.js("ativo.textContent"))
        self.assertEqual("prazo", self.js("getSelection().toString()"))

    def test_corretor_revisao_basica_ainda_funciona_se_o_motor_estiver_indisponivel(self):
        self.js("""() => { delete window.GramaticaDespacho; ativo.textContent = 'Conferir  dados.'; verificarGramatica() }""")
        self.page.keyboard.press("F7")
        self.assertIn("Espaço duplo", self.page.inner_text("#achadosTexto"))
        self.page.click("#corrigirEspacos")
        self.assertEqual("Conferir dados.", self.js("ativo.textContent"))

    def test_rascunhos_pede_a_lista_sem_descartar_a_edicao(self):
        self.page.locator('[data-tab="despacho"]').click()
        self.page.get_by_role("button", name="Rascunhos", exact=True).click()
        self.assertEqual(["rascunhos"], self.js("mensagens.map(m=>m.tipo)"))
        self.assertEqual(1, self.js("mensagens[0].versao"))

    def test_rotacao_do_brasao_fica_no_recorte_ao_editar_e_revisar_o_despacho(self):
        self.js("""() => {
            const imagem = {mime:'image/svg+xml', bytes:btoa('<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 20 14"><rect width="20" height="14"/></svg>'),
                xPt:15,yPt:15,larguraPt:20,alturaPt:14,corteEsquerdo:0,corteDireito:0,corteTopo:0,corteBaixo:0};
            receber({...modelo, imagens:[imagem,{...imagem,xPt:70,rotacaoGraus:270}]});
        }""")
        self._campos_vermelhos()
        self.page.locator('[data-chave="cabecalho:protocolo"]').click()
        self.page.keyboard.type("145")
        self.page.keyboard.press("Enter")
        self.page.keyboard.insert_text("14/05/2099")
        self.page.locator("#revisarComIa").click()
        self.page.locator('[data-revisao="revisar"]').click()
        self.assertEqual("revisarDocumento", self.js("mensagens.at(-1).tipo"))
        self.assertEqual(["145", "14/05/2099"],
                         self.js("['protocolo','data'].map(k=>buscar('cabecalho:'+k).textContent)"))
        self.assertEqual(1, self.js("zoom"))
        self.assertEqual(["none", "rotate(270deg)"],
                         self.js("[...document.querySelectorAll('.folha:first-child .decor img')].map(e=>e.parentElement.style.transform)"))

    def test_inscricao_vertical_do_modelo_mantem_eixo_do_qr_em_todas_as_folhas(self):
        resultados = self.js("""() => {
          const linha = (texto, negrito=false, recuoPt=0) =>
            ({texto, fonte:'Arial', tamanhoPt:7, alturaPt:9, negrito, recuoPt});
          const caixa = {xPt:547, larguraPt:36, alturaPt:126};
          const qr = {mime:'image/svg+xml', bytes:btoa('<svg xmlns="http://www.w3.org/2000/svg" width="40" height="40"/>'),
            xPt:545, yPt:556, larguraPt:40, alturaPt:40, corteEsquerdo:0, corteDireito:0, corteTopo:0, corteBaixo:0};
          receber({...modelo, imagens:[qr], inscricoes:[
            {...caixa, yPt:420, linhas:['Documento','registrado','neste','processo'].map(t => linha(t))},
            {...caixa, yPt:280, linhas:[linha('Prefeitura',true),linha('Projetos',false,3)]}]});
          receber({tipo:'documento',versao:2,grupos:[],paragrafos:Array.from({length:55}, () =>
            ({trechos:[{texto:'Corpo do despacho'}], formato:{antesPt:0,depoisPt:6,recuoEsquerdoPt:0,entrelinha:1,tamanhoPt:11}}))});
          return [1,1.5].map(z => {
            definirZoom(z);
            paginar();
            return [...folhas.children].map(f => {
              const blocos = f.querySelectorAll('.inscricao');
              const r = blocos[0].getBoundingClientRect(), codigo = f.querySelector('img').getBoundingClientRect();
              return [blocos.length, blocos[0].children.length, blocos[1].textContent,
                getComputedStyle(blocos[1].firstChild).fontWeight, getComputedStyle(blocos[1].lastChild).paddingLeft,
                r.height > r.width && r.bottom < codigo.top, (r.left+r.right-codigo.left-codigo.right)/2];
            });
          });
        }""")
        for paginas in resultados:
            self.assertEqual(len(paginas), 2)
            for pagina in paginas:
                self.assertEqual(pagina[:-1], [2, 4, 'PrefeituraProjetos', '700', '4px', True])
                self.assertAlmostEqual(pagina[-1], 0, delta=0.1)

    def test_revisao_usa_o_despacho_inteiro_sem_perder_a_instrucao_livre(self):
        self.js("""() => {
            $('#instrucaoDocumento').value = 'Instrução guardada';
            $('#escopo').value = 'trecho'; $('#escopo').dispatchEvent(new Event('change'));
            $('#instrucao').value = 'Outra instrução';
        }""")
        botao = self.page.locator("#revisarComIa")
        menu = self.page.locator("#popRevisaoIa")
        self.assertEqual(0, self.page.locator("#grupoRevisaoIa .legenda").count())
        self.assertEqual("Despacho inteiro", self.page.inner_text("#escopo option[value=documento]"))
        self.assertIn("despacho inteiro", botao.get_attribute("title"))
        for acao in ("reescrever", "revisar"):
            self.js("mensagens.length = 0")
            botao.click()
            self.assertTrue(menu.is_visible())
            self.assertEqual(2, menu.get_by_role("menuitem").count())
            self.assertEqual("Conferir área", self.js("getSelection().toString()"))
            self.assertEqual([], self.js("mensagens"))
            self.page.locator("[data-revisao=" + acao + "]").click()
            self.assertFalse(menu.is_visible())
            self.assertEqual([["revisarDocumento", acao, 1]], self.js("mensagens.map(m=>[m.tipo, m.acao, m.versao])"))
            self.js("receber({tipo:'estadoInstrucao', ocupado:true})")
            self.assertTrue(botao.is_disabled())
            self.assertEqual("documento", self.page.input_value("#escopo"))
            self.assertTrue(self.page.is_visible("#aplicarDocumento"))
            self.page.click("#aplicarDocumento")
            self.assertEqual("cancelarInstrucao", self.js("mensagens.at(-1).tipo"))
            self.js("receber({tipo:'estadoInstrucao', ocupado:false})")
            self.assertTrue(self.page.is_visible("#pedir"))
            self.assertEqual("trecho", self.page.input_value("#escopo"))
            self.assertEqual("Instrução guardada", self.page.input_value("#instrucaoDocumento"))
            self.assertEqual("Outra instrução", self.page.input_value("#instrucao"))
        self.page.click("#pedir")
        self.assertEqual("ia", self.js("mensagens.at(-1).tipo"))
        self.assertTrue(botao.is_disabled())
        self.js("receber({tipo:'fimIa'})")
        self.assertTrue(botao.is_enabled())

    def test_revisao_centralizada_com_contorno_neutro_e_sem_halo(self):
        self.page.emulate_media(reduced_motion="no-preference",forced_colors="none")
        self.page.mouse.move(0,0)
        for largura,altura,tema in [(900,460,"light"),(1350,720,"dark"),(1800,720,"light")]:
            self.page.emulate_media(color_scheme=tema)
            self.page.set_viewport_size(dict(width=largura,height=altura))
            self.assertTrue(self.js("""() => {
                const r = s => $(s).getBoundingClientRect(), fita = r('.painel.ativa'), grupo = r('#grupoRevisaoIa'),
                    b = r('#revisarComIa'), icone = r('.iconeRevisao'), texto = r('.rotuloRevisao'),
                    x = e => e.left + e.width / 2, y = e => e.top + e.height / 2,
                    estilo = getComputedStyle($('#revisarComIa')),
                    canais = estilo.color.match(/[0-9]+/g).slice(0,3).map(Number);
                return Math.max(...canais) - Math.min(...canais) <= 8
                    && estilo.borderWidth==='1px' && estilo.boxShadow !== 'none'
                    && getComputedStyle($('#revisarComIa > .contorno')).display==='none'
                    && b.top>=fita.top && b.bottom<=fita.bottom
                    && Math.abs(x(grupo)-x(b))<=1 && Math.abs(y(fita)-y(b))<=1
                    && Math.abs(x(b)-x(icone))<=1 && Math.abs(x(b)-x(texto))<=1
                    && Math.abs(y(b)-(icone.top+texto.bottom)/2)<=1 && texto.width<b.width;
            }"""), largura)
        self.assertFalse(self.js("""() => $('#revisarComIa').getAnimations({subtree:true})
            .some(a=>a.animationName==='arcoRevisao')"""))
        self.page.emulate_media(reduced_motion="reduce")
        self.assertEqual("none",self.js("getComputedStyle($('#revisarComIa > .contorno'),'::before').animationName"))
        self.page.emulate_media(reduced_motion="no-preference",forced_colors="active")
        self.assertEqual("none",self.js("getComputedStyle($('#revisarComIa > .contorno')).display"))

    def test_menu_revisao_com_teclado_e_em_janela_estreita(self):
        self.page.set_viewport_size({"width": 530, "height": 390})
        botao = self.page.locator("#revisarComIa")
        botao.focus()
        botao.press("ArrowDown")
        self.assertEqual("reescrever", self.js("document.activeElement.dataset.revisao"))
        self.assertIn("inset", self.js("getComputedStyle($('#revisarComIa')).boxShadow"))
        self.assertTrue(self.js("""() => {
            const r = $('#popRevisaoIa').getBoundingClientRect();
            return r.left >= 0 && r.top >= 0 && r.right <= innerWidth && r.bottom <= innerHeight;
        }"""))
        self.page.keyboard.press("ArrowDown")
        self.assertEqual("revisar", self.js("document.activeElement.dataset.revisao"))
        self.page.keyboard.press("Escape")
        self.assertEqual("false", botao.get_attribute("aria-expanded"))
        self.assertEqual([], self.js("mensagens"))
        self.page.keyboard.press("Enter")
        self.page.keyboard.press("Enter")
        self.assertEqual(["reescrever"], self.js("mensagens.map(m=>m.acao)"))

    def test_menu_revisao_por_clique_recebe_o_teclado_sem_editar_a_selecao(self):
        self.page.click("#revisarComIa")
        self.assertEqual("reescrever", self.js("document.activeElement.dataset.revisao"))
        self.assertEqual("Conferir área", self.js("getSelection().toString()"))
        self.page.keyboard.press("ArrowDown")
        self.page.keyboard.press("Enter")
        self.assertEqual([["revisarDocumento", "revisar"]], self.js("mensagens.map(m=>[m.tipo,m.acao])"))
        self.assertEqual("Conferir área", self.js("buscar('texto').textContent"))

    def test_menu_revisao_com_dicas_reais_mantem_as_duas_acoes_livres(self):
        self.js(self.dicas)
        self.page.set_viewport_size(dict(width=530, height=390))
        botao = self.page.locator("#revisarComIa")
        botao.press("ArrowDown")
        self.assertEqual(0, self.page.get_by_role("tooltip").count())
        self.page.keyboard.press("ArrowDown")
        self.assertEqual(0, self.page.get_by_role("tooltip").count())
        self.page.keyboard.press("Escape")
        self.assertEqual(0, self.page.get_by_role("tooltip").count())
        botao.click()
        self.page.locator("[data-revisao=reescrever]").hover()
        self.page.wait_for_timeout(520)
        self.assertEqual(0, self.page.get_by_role("tooltip").count())
        self.assertTrue(self.js("""() => $$('#popRevisaoIa button').every(b => {
            const r = b.getBoundingClientRect(), d = document.getElementById(b.getAttribute('aria-describedby'));
            return d && d === b.querySelector('small') && r.bottom <= innerHeight &&
                b.contains(document.elementFromPoint(r.left + r.width / 2, r.top + r.height / 2));
        })"""))
        self.page.locator("[data-revisao=revisar]").click()
        self.assertEqual(["revisar"], self.js("mensagens.map(m=>m.acao)"))

    def perfil_motor(self, nome, vidro, raio):
        # Usar os mesmos fragmentos do hospedeiro. Capturar com fundo branco faria
        # este teste passar mesmo se o alfa vazasse no limite do papel.
        app = Path(__file__).parents[2] / "src/Pmvni.App"
        motor = (app / "Interface/MotorInterface.cs").read_text("utf-8")
        material = (app / "Interface/DesfoqueDoFundo.cs").read_text("utf-8")
        ajustes = (app / "Logica/Ajustes.cs").read_text("utf-8")
        # O CSS agora é uma propriedade do perfil. Exercitar o vidro de fábrica
        # com o mesmo arredondamento dos canais de cor do hospedeiro.
        def inteiro(fonte, nome):
            return int(re.search(rf'\b{nome}\s*=\s*(\d+)\b', fonte)[1])
        self.assertEqual((100, 10), (inteiro(ajustes, "VidroPadrao"), inteiro(ajustes, "DesfoquePadrao")))
        def alfa(m):
            tinta = 1 - (1 - float(m[1])) * vidro / 100
            return f'{round(255 * tinta):02x}'
        def trecho(nome):
            bloco = re.search(rf'string {nome}\s*(?:=>|=)\s*\$*"""(.*?)"""', motor, re.S)[1]
            bloco = bloco.replace("{{DesfoqueDoFundo.RaioMenu}}", str(raio))
            bloco = bloco.replace("{{DesfoqueDoFundo.SaturacaoMenu}}", str(inteiro(material, "SaturacaoMenu")))
            for chave in ("TintaMenuClaro", "TintaMenuEscuro"):
                minimo = re.search(rf'\b{chave}\s*=\s*(\d*\.\d+)\b', material)[1]
                bloco = bloco.replace(f"Alfa(DesfoqueDoFundo.{chave})", f"Alfa({minimo})")
            bloco = re.sub(r'{{Alfa\(([.\d]+)\)}}', alfa, bloco)
            self.assertNotIn("{{", bloco)
            return bloco
        return trecho(nome)

    def test_faixa_aberta_obedece_ao_vidro_sem_mover_folha_ou_selecao(self):
        perfil = self.page.add_style_tag(content=":root{}")
        self.js("document.querySelector('#centro>main').scrollTop=140")
        medidas = """() => {
          const s=getComputedStyle(document.querySelector('#faixa'));
          return [s.backdropFilter,s.backgroundColor,document.querySelector('.folha').getBoundingClientRect().top,
                  getSelection().toString(),document.activeElement.dataset.chave];
        }"""
        for tema in ("dark", "light"):
            self.page.emulate_media(color_scheme=tema, forced_colors="none")
            def aplicar(vidro, raio):
                css = self.perfil_motor("VidroWeb", vidro, raio) if vidro else (
                    ":root,.popup,[role=tooltip]{--pmvni-vidro:Canvas;--pmvni-desfoque:none}")
                perfil.evaluate("(e,css)=>e.textContent=css", css)
                return self.js(medidas)
            total = aplicar(100, 20)
            self.assertIn("blur(20px)", total[0])
            self.assertTrue(total[1].startswith("rgba("))
            parcial = aplicar(40, 6)
            self.assertIn("blur(6px)", parcial[0])
            self.assertGreater(float(parcial[1].split(",")[-1][:-1]), float(total[1].split(",")[-1][:-1]))
            desligado = aplicar(0, 20)
            self.assertEqual("none", desligado[0])
            self.assertTrue(desligado[1].startswith("rgb("))
            self.assertEqual(total[2:], parcial[2:])
            self.assertEqual(total[2:], desligado[2:])
            self.assertEqual(total, aplicar(100, 20))
            self.page.emulate_media(forced_colors="active")
            self.assertEqual("none", self.js(medidas)[0])

    def test_menu_ia_desfoca_a_margem_da_folha_na_webview_transparente(self):
        raio = 10
        def trecho(nome):
            return self.perfil_motor(nome, 100, raio)
        self.page.emulate_media(color_scheme="dark", reduced_motion="reduce", forced_colors="none")
        self.js("svg => document.body.insertAdjacentHTML('afterbegin',svg)", trecho("BaseDaAmostra"))
        self.page.add_style_tag(content=trecho("VidroWeb"))
        self.page.locator("#revisarComIa").click()
        filtro = self.page.locator("#popRevisaoIa").evaluate("e => getComputedStyle(e).backdropFilter")
        self.assertIn(f"blur({raio}px)", filtro)
        x = round(self.js("document.querySelector('.folha').getBoundingClientRect().right"))
        y = round(self.js("document.querySelector('#popRevisaoIa button').getBoundingClientRect().bottom"))
        menu = self.page.locator("#popRevisaoIa").bounding_box()
        self.assertTrue(menu["x"] + 32 < x < menu["x"] + menu["width"] - 32)
        faixa = self.page.screenshot(omit_background=True, clip=dict(x=x-32, y=y, width=65, height=1))
        cores = self.js("""async bytes => {
            const img = new Image();
            img.src = 'data:image/png;base64,' + bytes;
            await img.decode();
            const ctx = document.createElement('canvas').getContext('2d');
            ctx.drawImage(img, 0, 0);
            return [...ctx.getImageData(0, 0, 65, 1).data].filter((_, i) => i % 4 === 0);
        }""", b64encode(faixa).decode("ascii"))
        # A diferença precisa sobreviver ao vidro, distribuída por vários pixels.
        self.assertGreater(cores[0] - cores[-1], 50)
        self.assertLess(max(abs(a-b) for a, b in zip(cores, cores[1:])), 9)

    def test_menus_de_despacho_compartilham_material_rolagem_e_alto_contraste(self):
        self.js(self.dicas)
        for tema in ("light", "dark"):
            self.page.emulate_media(color_scheme=tema, reduced_motion="reduce", forced_colors="none")
            self.page.set_viewport_size(dict(width=240, height=280))
            for menu in ("#popRevisaoIa", "#popContexto"):
                with self.subTest(tema=tema, menu=menu):
                    if menu == "#popContexto":
                        self.js("abrirContexto(116,156)")
                        self.page.locator("#contexto button:enabled").first.hover()
                        self.page.wait_for_timeout(520)
                        self.assertEqual(0, self.page.get_by_role("tooltip").count())
                    else:
                        self.page.locator("#revisarComIa").click()
                    self.assertTrue(self.page.locator(menu).evaluate("""el => {
                        const s = getComputedStyle(el), r = el.getBoundingClientRect();
                        return s.backgroundColor.startsWith('rgba(') && s.backdropFilter.includes('blur(') &&
                            s.animationName === 'none' &&
                            el.clientWidth === el.scrollWidth && r.left >= 0 && r.right <= innerWidth &&
                            r.top >= 0 && r.bottom <= innerHeight;
                    }"""))
                    self.page.emulate_media(forced_colors="active")
                    self.assertEqual("none", self.page.locator(menu).evaluate("e=>getComputedStyle(e).backdropFilter"))
                    self.page.keyboard.press("Escape")
                    self.page.emulate_media(forced_colors="none")
        self.page.add_style_tag(content=":root{--pmvni-vidro:rgb(32,39,36);--pmvni-desfoque:none}")
        self.js("abrirContexto(116,156)")
        self.assertEqual(["rgb(32, 39, 36)", "none"], self.page.locator("#popContexto").evaluate(
            "e => [getComputedStyle(e).backgroundColor, getComputedStyle(e).backdropFilter]"))

    def test_menu_contextual_navega_sem_mudar_a_selecao_nem_digitar_na_folha(self):
        self.js("abrirContexto(400,300)")
        self.page.keyboard.press("ArrowDown")
        self.assertEqual("Recortar", self.js("document.activeElement.firstChild.textContent"))
        self.page.keyboard.press("ArrowUp")
        self.assertEqual("Mais comandos…", self.js("document.activeElement.firstChild.textContent"))
        self.page.keyboard.press("Escape")
        self.assertTrue(self.page.is_hidden("#popContexto"))
        self.assertTrue(self.js("document.activeElement === ativo"))
        self.assertEqual("Conferir área", self.js("getSelection().toString()"))
        self.js("abrirContexto(400,300)")
        self.page.keyboard.press("End")
        self.page.keyboard.press("Enter")
        self.assertEqual(["menuDespacho"], self.js("mensagens.map(m=>m.tipo)"))
        self.assertEqual("Conferir área", self.js("ativo.textContent"))

    def test_menu_revisao_fecha_antes_dos_atalhos_de_busca_e_da_faixa(self):
        botao = self.page.locator("#revisarComIa")
        for atalho in ("Control+f", "Control+l", "Control+h"):
            with self.subTest(atalho=atalho):
                botao.press("ArrowUp")
                self.assertEqual("revisar", self.js("document.activeElement.dataset.revisao"))
                self.page.keyboard.press(atalho)
                self.assertTrue(self.page.is_hidden("#popRevisaoIa"))
                self.assertEqual("buscaTexto", self.js("document.activeElement.id"))
                self.page.keyboard.press("Escape")
                self.assertTrue(self.page.is_hidden("#busca"))
        botao.press("ArrowDown")
        self.page.keyboard.press("Control+F1")
        self.assertTrue(self.page.is_hidden("#popRevisaoIa"))
        self.assertEqual("false", botao.get_attribute("aria-expanded"))
        self.assertTrue(botao.is_hidden())
        self.assertEqual("inicio", self.js("document.activeElement.dataset.tab"))
        self.assertEqual([], self.js("mensagens"))

    def tearDown(self):
        self.page.close()
        self.assertEqual([], self.erros)

    def test_colagem_pendente_respeita_campo_selecao_e_documento(self):
        self.js("""() => Object.defineProperty(navigator, 'clipboard', {value:{
            readText: () => new Promise(r => window.liberar = () => r('Novo')),
            read: () => new Promise(r => window.liberar = () => r([{
                types:['text/html'], getType:async () => new Blob(['<b>Novo</b>'])
            }]))
        }})""")
        # A leitura do Blob pode terminar depois do próximo quadro. Aguarde a ação disparada pelo clique.
        self.js("""() => {
            for (const nome of ['colar','colarTexto']) {
                const acao = acoes[nome];
                acoes[nome] = () => window.colagem = acao();
            }
        }""")
        for acao in ("outro", "cursor", "reabrir", "texto", "rico"):
            with self.subTest(acao=acao):
                self.js("abrir()")
                self.page.click("[data-action=colar]" if acao in ("reabrir", "rico") else "[data-action=colarTexto]")
                if acao == "outro":
                    self.page.keyboard.press("Tab")
                    self.page.keyboard.press("Control+a")
                elif acao == "cursor":
                    self.page.keyboard.press("End")
                elif acao == "reabrir":
                    self.js("abrir()")
                self.js("() => { liberar(); return window.colagem }")
                deve_colar = acao in ("texto", "rico")
                self.assertEqual("Novo" if deve_colar else "Conferir área", self.js("buscar('texto').textContent"))
                self.assertEqual("Conferir área", self.js("buscar('outro').textContent"))
                if not deve_colar:
                    self.assertFalse(self.js("mensagens.some(m=>m.tipo==='editar')"))

    def test_substituicao_equivale_acentos_compostos_sem_cortar_grafemas(self):
        self.js("buscar('texto').innerHTML='Área de <b>cafe</b>́, café e 𐐀café.'")
        self.page.keyboard.press("Control+h")
        self.page.set_checked("#buscaInteira", True)
        self.page.fill("#buscaTexto", "cafe")
        self.assertEqual(0, self.js("achados.length"))
        for q in ("café", "cafe\u0301"):
            self.page.fill("#buscaTexto", q)
            self.assertEqual(["cafe\u0301", "café"], self.js("achados.map(r=>r.toString())"))
        self.page.fill("#trocaTexto", "lote")
        self.page.click("[data-b=todos]")
        self.assertEqual("Área de lote, lote e 𐐀café.", self.js("buscar('texto').textContent"))

    def test_f7_corrige_falta_e_excesso_sem_mudar_pontuacao_ou_medida(self):
        self.js("buscar('texto').innerHTML='O projeto<b>;</b>anexa  2,5 m².'")
        self.page.keyboard.press("F7")
        self.assertIn("(2)", self.page.inner_text("#corrigirEspacos"))
        self.page.click("#corrigirEspacos")
        self.assertEqual("O projeto; anexa 2,5 m².", self.js("buscar('texto').textContent"))
        self.assertEqual(";", self.js("buscar('texto').querySelector('b').textContent.trim()"))

    def test_substituicao_avanca_para_o_proximo_trecho_original(self):
        for inteira, novo in ((True, "áreas"), (False, "área área"), (False, "")):
            with self.subTest(novo=novo):
                self.js("abrir()")
                self.page.keyboard.press("Control+h")
                self.page.fill("#buscaTexto", "área")
                self.page.set_checked("#buscaInteira", inteira)
                self.page.fill("#trocaTexto", novo)
                self.page.click("[data-b=um]")
                self.assertEqual("outro", self.js("campoDoAchado(achados[achado]).dataset.chave"))
                self.page.keyboard.press("Enter")
                self.assertEqual("simples", self.js("campoDoAchado(achados[achado]).dataset.chave"))
                self.page.keyboard.press("Escape")

    def test_revisao_separa_celulas_e_blocos_mas_mantem_formatacao_continua(self):
        self.js("""() => {
            buscar('texto').innerHTML='<div>(Notas:</div><div>Arquitetura)</div>';
            buscar('outro').innerHTML='<table><tr><td>Zona:</td><td>Urbana</td></tr></table>Área<b>:</b>Interna';
        }""")
        self.page.keyboard.press("F7")
        self.assertEqual([["Falta espaço depois da pontuação", "outro", ":"]],
                         self.js("achadosDoTexto().map(a => [a.rotulo, a.campo.dataset.chave, a.intervalo?.toString()])"))
        self.assertIn("Área:Interna", self.page.inner_text("#achadosTexto"))

    def test_faixa_inicial_cabe_e_mantem_os_nomes_na_versao_compacta(self):
        self.page.emulate_media(reduced_motion="reduce")
        for largura in [866, 890, 891, 900, 1350, 1800]:
            with self.subTest(largura=largura):
                self.page.set_viewport_size({"width": largura, "height": 700})
                self.assertTrue(self.js("""() => {
                    const abas = $('#abas'), fita = $('.painel.ativa');
                    return [abas, fita].every(e=>e.scrollWidth === e.clientWidth && e.scrollHeight === e.clientHeight)
                        && abas.getBoundingClientRect().bottom <= fita.getBoundingClientRect().top
                        && $('#transferencia [data-action=colar]').offsetHeight > $('#transferencia [data-action=copiar]').offsetHeight
                        && $('#formatoFonte').offsetLeft < $('#formatoParagrafo').offsetLeft
                        && getComputedStyle($('[data-tab=inicio]'),'::after').height === '2px';
                }"""))
        self.page.set_viewport_size({"width": 700, "height": 500})
        self.assertTrue(self.js("""() => $$('#grupoSelecao button').every(b=>
            b.title && b.getAttribute('aria-label')===b.title && b.querySelector('svg').getBoundingClientRect().width > 0)"""))

    def test_arcos_do_motor_seguem_os_recuos_reais_nas_duas_alturas(self):
        # O WebView recebe os raios dos controles pela ponte MotorInterface. Usar também outra
        # combinação nos menus impede que os recuos fixos de um tema passem por coincidência.
        self.page.emulate_media(reduced_motion="reduce")
        self.page.add_style_tag(content="""
            :root { --pmvni-raio-botao:16px; --pmvni-raio:11px; --pmvni-altura:32px; }
            .popup button { --pmvni-forma:var(--pmvni-raio-item-menu) }
            button:not(:where(#mesa *)) { border-radius:var(--pmvni-forma,var(--pmvni-raio-botao)) !important; }
        """)
        for largura, altura, item, recuo in [(1240, 760, 14, 7), (900, 475, 12, 6)]:
            self.page.set_viewport_size(dict(width=largura, height=altura))
            medidas = self.js("""([item, recuo]) => {
                const css = document.documentElement.style, dados = [];
                css.setProperty('--pmvni-raio-item-menu', item+'px');
                css.setProperty('--pmvni-recuo-menu', recuo+'px');
                css.setProperty('--pmvni-raio-menu', (item+recuo+1)+'px');
                function medir(pai, filho, lado='Left', borda='Top') {
                    const r = 'border'+borda+lado+'Radius', x = lado.toLowerCase(), y = borda.toLowerCase(),
                        a = pai.getBoundingClientRect(), b = filho.getBoundingClientRect(),
                        raio = Math.min(parseFloat(getComputedStyle(filho)[r]), b.width/2, b.height/2);
                    dados.push([pai.id || pai.dataset.painel, r, Math.abs(a[x]-b[x]), Math.abs(a[y]-b[y]),
                        parseFloat(getComputedStyle(pai)[r])-raio]);
                }
                // A faixa forma uma peça única. As divisórias sob as abas são retas.
                const faixa = $('#faixa'), r = faixa.getBoundingClientRect();
                dados.push(['faixa', 'bordas externas', r.left, innerWidth - r.right, r.top]);
                for (const p of $$('.painel')) {
                    const estilo = getComputedStyle(p);
                    dados.push([p.dataset.painel, 'junção', parseFloat(estilo.borderTopLeftRadius),
                        parseFloat(estilo.borderTopRightRadius), 0]);
                    dados.push([p.dataset.painel, 'base', parseFloat(estilo.borderBottomLeftRadius),
                        parseFloat(estilo.borderBottomRightRadius), parseFloat(getComputedStyle(faixa).borderBottomLeftRadius)-1]);
                }
                abrirContexto(120,180);
                medir($('#popContexto'), $('#contexto button'));
                $('#popRevisaoIa').hidden = false;
                medir($('#popRevisaoIa'), $('#popRevisaoIa button'));
                $('#busca').hidden = false;
                medir($('#busca'), $('#buscaTexto'));
                medir($('#busca'), $('#busca [data-b=fechar]'), 'Right');
                $('#contagem').showModal();
                medir($('#contagem'), $('#contagem .titulo svg'));
                medir($('#contagem'), $('#contagem button'), 'Right', 'Bottom');
                $('#contagem').close();
                return dados;
            }""", [item, recuo])
            for pai, canto, x, y, diferenca in medidas:
                with self.subTest(largura=largura, pai=pai, canto=canto):
                    self.assertAlmostEqual(x, diferenca, delta=.5)
                    self.assertAlmostEqual(y, diferenca, delta=.5)

    def test_duplo_clique_alterna_faixa_e_clique_simples_expande(self):
        aba = self.page.locator("[data-tab=inicio]")
        recolhida = "document.querySelector('#faixa').classList.contains('recolhida')"
        aba.dblclick()
        self.assertTrue(self.js(recolhida))
        aba.dblclick()
        self.assertFalse(self.js(recolhida))
        self.page.keyboard.press("Control+F1")
        self.page.click("[data-tab=exibir]")
        self.assertFalse(self.js(recolhida))
        self.assertTrue(self.page.is_visible("[data-action=recolher]"))

    def test_paleta_reduzir_janela_nao_deixa_menu_fora_da_tela(self):
        self.page.click("[data-pop=popCor]")
        self.page.wait_for_selector("#popCor")
        self.page.set_viewport_size({"width": 350, "height": 350})
        self.js("() => new Promise(r => requestAnimationFrame(() => requestAnimationFrame(r)))")
        caixa = self.page.locator("#popCor").bounding_box()
        self.assertIsNotNone(caixa)
        self.assertGreaterEqual(min(caixa["x"], caixa["y"]), 0)
        self.assertLessEqual(caixa["x"] + caixa["width"], 350)
        self.assertLessEqual(caixa["y"] + caixa["height"], 350)

    def test_menu_contextual_acompanha_reducao_da_janela(self):
        self.js("abrirContexto(960, 680)")
        self.page.set_viewport_size({"width": 480, "height": 350})
        self.js("() => new Promise(r => requestAnimationFrame(() => requestAnimationFrame(r)))")
        caixa = self.page.locator("#popContexto").bounding_box()
        self.assertIsNotNone(caixa)
        self.assertLessEqual(caixa["x"] + caixa["width"], 480)
        self.assertLessEqual(caixa["y"] + caixa["height"], 350)

    def test_menu_contextual_de_titulo_de_grupo_usa_rotulo_de_grupo(self):
        self.js("""() => {
            const campos = [{chave:'grupo:GERAL', rotulo:'GERAL'}];
            receber({tipo:'documento', versao:2,
                grupos:[{id:'titulo:GERAL', visivel:true, campos}],
                paragrafos:[{grupo:'titulo:GERAL',
                    formato:{antesPt:0, depoisPt:6, recuoEsquerdoPt:0, entrelinha:1, tamanhoPt:11},
                    trechos:[{chave:'grupo:GERAL', rotulo:'GERAL', texto:'GERAL', direto:true, curto:true, formatavel:false}]}]});
            escolher('grupo:GERAL');
            abrirContexto(120, 120);
        }""")
        itens = self.page.locator("#contexto button").all_inner_texts()
        self.assertIn("Ocultar grupo de exigências", itens)
        self.assertNotIn("Ocultar parágrafo", itens)

    def test_paragrafo_da_aprovacao_permite_ocultar_remover_e_reinserir_o_campo(self):
        for campo, nome in (("area", "área total"), ("intervencao", "tipo de obra")):
            with self.subTest(campo=campo):
                self.js("""campo => {
                    const id = 'paragrafo:considerando_' + (campo === 'area' ? 'area' : 'pedido');
                    const base = id.replace('paragrafo:', 'corpo:');
                    const trechos = [
                        {chave:base + ':0', valor:'Considerando', texto:'Considerando ', direto:true, formatavel:true},
                        {chave:'aprovacao:' + campo, valor:'', texto:'[preencher]', faltando:campo, curto:true},
                        {chave:base + ':2', valor:'.', texto:'.', direto:true, formatavel:true}];
                    receber({tipo:'documento', versao:dados.versao+1,
                        grupos:[{id, visivel:true, campos:trechos}],
                        paragrafos:[{grupo:id, formato:dados.paragrafos[0].formato, trechos}]});
                    escolher(base + ':0');
                    abrirContexto(120, 120);
                    mensagens.length = 0;
                }""", campo)
                self.assertFalse(self.js("document.querySelector('#vis').hidden"))
                self.assertIn("Ocultar parágrafo", self.page.locator("#contexto button").all_inner_texts())
                self.page.get_by_role("menuitem", name="Editar parágrafo inteiro").click()
                self.assertEqual(f"Considerando «{nome}».", self.page.text_content("#textoFrase"))
                self.page.keyboard.press("Control+a")
                self.page.keyboard.insert_text("Aprovo ")
                self.assertTrue(self.page.is_enabled("#aplicarFrase"))
                self.page.click("#inserirCampo")
                self.page.keyboard.insert_text(" conforme projeto.")
                self.page.click("#aplicarFrase")
                self.assertEqual(["editarFraseAprovacao"], self.js("mensagens.map(m=>m.tipo)"))
                self.assertTrue(self.js("mensagens[0].incluir"))
                self.assertEqual(["Aprovo", "conforme projeto."],
                                 self.js("['antes','depois'].map(k=>mensagens[0][k][0].trechos.map(t=>t.texto).join('').trim())"))
                self.assertEqual(1, self.js("pendencias().length"))
                self.js("abrirContexto(120,120)")
                self.page.get_by_role("menuitem", name="Editar parágrafo inteiro").click()
                self.page.keyboard.press("Control+a")
                self.page.keyboard.insert_text("Conforme o projeto aprovado.")
                self.page.click("#aplicarFrase")
                self.assertEqual(2, self.js("mensagens.length"))
                self.assertFalse(self.js("mensagens[1].incluir"))

    def test_troca_de_aba_preserva_a_opacidade_e_respeita_movimento_reduzido(self):
        for reduzir in [False, True]:
            self.page.emulate_media(reduced_motion="reduce" if reduzir else "no-preference")
            estado = self.js("""() => {
                document.querySelector('[data-tab="inicio"]').click();
                document.querySelector('[data-tab="exibir"]').click();
                const painel = document.querySelector('.painel.ativa');
                const animacoes = painel.getAnimations();
                for (const efeito of animacoes) {
                    efeito.pause();
                    efeito.currentTime = 0;
                }
                return [getComputedStyle(painel).opacity, animacoes.length];
            }""")
            self.assertEqual(["1", 0 if reduzir else 1], estado)

    def test_abrir_em_100_e_preservar_o_zoom_manual_durante_edicao(self):
        self.assertEqual(1, self.js("zoom"))
        self.page.set_viewport_size({"width": 590, "height": 710})
        self.page.wait_for_function("() => area.scrollWidth > area.clientWidth")
        self.assertEqual(1, self.js("zoom"))
        self.js("definirZoom(1.23); abrir()")
        self.assertEqual(1.23, self.js("zoom"))
        self.js("receber({...modelo})")
        self.assertEqual(1, self.js("zoom"))
        self.assertEqual(0, self.js("area.scrollTop"))

    def test_ajustar_largura_acompanha_a_janela_ate_o_zoom_manual(self):
        self.page.click('[data-tab="exibir"]')
        self.page.click('[data-action="zoomLargura"]')
        for largura in [1076, 742, 567, 915, 320, 1100]:
            with self.subTest(largura=largura):
                self.page.set_viewport_size({"width": largura, "height": 710})
                self.page.wait_for_function("""() => {
                    const css = getComputedStyle(area);
                    const livre = area.clientWidth - parseFloat(css.paddingLeft) - parseFloat(css.paddingRight);
                    return area.scrollWidth === area.clientWidth && Math.abs(livre - escala.getBoundingClientRect().width) < 8;
                }""")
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
                self.assertGreaterEqual(min(limite, margem), 24)

    def test_folha_branca_sobre_mesa_cinza_e_contorno_em_alto_contraste(self):
        for tema in ["light", "dark"]:
            with self.subTest(tema=tema):
                self.page.emulate_media(color_scheme=tema)
                mesa = "rgb(229, 229, 231)" if tema == "light" else "rgb(22, 22, 23)"
                self.assertEqual([mesa, mesa, "rgb(255, 255, 255)"],
                    self.js("[document.documentElement, document.body, $('.folha')].map(n => getComputedStyle(n).backgroundColor)"))
                self.assertNotEqual("none", self.js("getComputedStyle($('.folha')).boxShadow"))
        self.page.emulate_media(forced_colors="active")
        self.assertEqual("solid", self.js("getComputedStyle($('.folha')).outlineStyle"))
        self.page.emulate_media(media="print", forced_colors="none")
        self.assertEqual("none", self.js("getComputedStyle($('.folha')).boxShadow"))

    def test_dialogos_isolam_os_atalhos_do_despacho(self):
        self.page.keyboard.insert_text("Rascunho")
        self.js("mensagens.length=0")
        for tecla, dialogo, outra in [("F1", "atalhos", "F7"), ("F7", "verificacao", "F1")]:
            with self.subTest(tecla=tecla):
                self.page.keyboard.press(tecla)
                self.page.wait_for_selector(f"#{dialogo}[open]")
                self.assertEqual("rgba(0, 0, 0, 0)", self.js("getComputedStyle($('dialog[open]'),'::backdrop').backgroundColor"))
                for atalho in ["Control+z", "Control+y", "Control+Shift+z", "Control+h", outra]:
                    self.page.keyboard.press(atalho)
                self.assertEqual([], self.js("mensagens.map(m=>m.tipo)"))
                self.assertEqual("Rascunho", self.js("ativo.textContent"))
                self.assertTrue(self.page.is_hidden("#busca"))
                self.assertEqual([dialogo], self.js("$$('dialog[open]').map(d=>d.id)"))
                self.page.keyboard.press("Escape")
                self.page.wait_for_selector("dialog[open]", state="hidden")
        self.page.keyboard.press("Control+z")
        self.assertEqual(["desfazer"], self.js("mensagens.map(m=>m.tipo)"))

    def _campos_vermelhos(self):
        self.js("""() => {
            const campos = [
                {chave:'cabecalho:protocolo',rotulo:'Protocolo',curto:true,formatavel:true,negrito:true},
                {chave:'cabecalho:data',rotulo:'Data',curto:true,formatavel:false},
                {chave:'grupo:',rotulo:'Grupo',curto:true,formatavel:true},
            ];
            receber({...dados,versao:2,grupos:[{id:'teste',visivel:true,campos}],
                paragrafos:campos.map(c=>({grupo:'teste',formato:dados.paragrafos[0].formato,
                    trechos:[{texto:c.rotulo+' '},{...c,faltando:c.rotulo,
                        texto:'[preencher: '+c.rotulo+']',valor:'',direto:false},{texto:'.'}]}))});
            mensagens.length=0;
        }""")

    def test_campo_vermelho_escreve_na_folha_e_envia_antes_de_perder_o_foco(self):
        self._campos_vermelhos()
        protocolo = self.page.locator('[data-chave="cabecalho:protocolo"]')
        protocolo.click()
        self.assertFalse(self.js("!!$('dialog[open]')"))
        self.page.keyboard.type("42")
        self.assertEqual("Protocolo 42.", self.js("ativo.parentElement.textContent"))
        self.assertEqual("700", self.js("getComputedStyle(ativo).fontWeight"))
        # É o mesmo ponto de sincronização chamado pelo Editor antes de gerar o PDF.
        self.assertIsNone(self.js("retirarRenomeacao()"))
        ultimo = self.js("mensagens.at(-1)")
        self.assertEqual(("editar", "cabecalho:protocolo", 2, "42"),
                         (ultimo["tipo"], ultimo["chave"], ultimo["versao"], ultimo["rico"][0]["trechos"][0]["texto"]))
        self.assertTrue(ultimo["continua"])
        self.page.keyboard.press("Enter")
        self.assertEqual("cabecalho:data", self.js("document.activeElement.dataset.chave"))
        self.page.keyboard.insert_text("1 de janeiro de 2099")
        self.page.keyboard.press("Tab")
        self.assertEqual("grupo:", self.js("document.activeElement.dataset.chave"))
        self.page.keyboard.insert_text("Vistoria")
        self.assertEqual("Vistoria", self.js("retirarRenomeacao().rico[0].trechos[0].texto"))
        self.assertIsNone(self.js("retirarRenomeacao()"))
        self.page.keyboard.press("Shift+Tab")
        self.assertEqual("cabecalho:data", self.js("document.activeElement.dataset.chave"))
        self.assertEqual([], self.js("pendencias().map(c=>c.dataset.chave)"))

    def test_protocolo_apagado_volta_ao_f8_sem_roubar_o_foco(self):
        self._campos_vermelhos()
        self.js("""() => {
            const novo = structuredClone(dados);
            novo.versao=3;
            novo.paragrafos.pop();
            for (const p of novo.paragrafos)
                Object.assign(p.trechos[1], {texto:'42',valor:'42',faltando:null});
            receber(novo);
        }""")
        chave = "cabecalho:protocolo"
        campo = self.page.locator('[data-chave="cabecalho:protocolo"]')
        campo.click()
        self.page.keyboard.press("Control+a")
        self.page.keyboard.press("Backspace")
        self.assertEqual([], self.js("mensagens.at(-1).rico[0].trechos"))
        self.page.keyboard.press("Tab")
        marcador = dict(tipo="marcador", versao=3, chave=chave, texto="[preencher: Protocolo]")
        self.js("receber", dict(marcador, versao=2))
        self.js("receber", dict(marcador, chave="inexistente"))
        self.assertEqual(0, self.js("pendencias().length"))
        self.js("receber", marcador)
        self.assertEqual("cabecalho:data", self.js("document.activeElement.dataset.chave"))
        self.assertEqual(marcador["texto"], campo.get_attribute("aria-placeholder"))
        self.assertEqual(1, self.js("barra.faltando"))
        self.page.keyboard.press("F8")
        self.assertEqual(chave, self.js("document.activeElement.dataset.chave"))
        self.page.keyboard.insert_text("Novo")
        self.js("receber", dict(marcador, texto="Resposta atrasada"))
        self.assertEqual("Novo", campo.text_content())
        self.assertEqual(marcador["texto"], campo.get_attribute("data-placeholder"))
        self.assertEqual(0, self.js("pendencias().length"))

        # O marcador também pode voltar antes que o usuário deixe o campo.
        self.js("""() => {const novo = structuredClone(dados); novo.versao=4; receber(novo);}""")
        campo.click()
        self.page.keyboard.press("Control+a")
        self.page.keyboard.press("Backspace")
        self.js("receber", dict(marcador, versao=4))
        self.page.keyboard.insert_text("Outro")
        self.page.keyboard.press("Enter")
        self.assertEqual("cabecalho:data", self.js("document.activeElement.dataset.chave"))

    def test_confirmar_titulo_com_enter_preserva_colagem_imediata_na_exigencia(self):
        self.js("""() => {
            const formato = dados.paragrafos[0].formato;
            const campos = [
                {grupo:'titulo:',chave:'grupo:',curto:true,direto:false,faltando:'Grupo',texto:'[preencher: Grupo]'},
                {grupo:'exigencia:1',chave:'exigencia:1:texto',curto:false,direto:true,faltando:'Texto',texto:'[preencher: Texto]'}
            ];
            receber({tipo:'documento',versao:4,
                grupos:campos.map(c=>({id:c.grupo,visivel:true,campos:[{chave:c.chave,rotulo:c.faltando}]})),
                paragrafos:campos.map(c=>({grupo:c.grupo,formato,trechos:[{...c,valor:'',formatavel:true}]}))});
            mensagens.length=0;
        }""")
        self.page.locator('[data-chave="grupo:"]').click()
        self.page.keyboard.insert_text("Teste")
        self.page.keyboard.press("Enter")
        self.js("""() => {
            const d = new DataTransfer();
            d.setData('text/html','<b>Conferir</b> a área.');
            document.activeElement.dispatchEvent(new ClipboardEvent('paste',{clipboardData:d,bubbles:true,cancelable:true}));
        }""")
        self.assertEqual([["editar", "grupo:", 4], ["editar", "exigencia:1:texto", 4]],
                         self.js("mensagens.map(m=>[m.tipo,m.chave,m.versao])"))
        self.assertTrue(self.js("mensagens[0].confirmarTitulo"))
        self.js("""() => {
            const grupos = structuredClone(dados.grupos);
            grupos[0].id='titulo:Teste';
            grupos[0].campos[0].chave='grupo:Teste';
            const m={tipo:'tituloConfirmado',versao:4,chaveAnterior:'grupo:',chaveRenomeada:'grupo:Teste',
                     grupo:'titulo:Teste',grupos};
            receber({...m,versao:3,chaveRenomeada:'grupo:Antigo'});
            receber(m);
        }""")
        self.assertEqual("exigencia:1:texto", self.js("document.activeElement.dataset.chave"))
        self.assertEqual("Conferir a área.", self.js("document.activeElement.textContent"))
        self.assertEqual(self.js("mensagens[1].rico"), self.js("ler(ativo)"))
        self.assertTrue(self.js("ler(ativo)[0].trechos[0].negrito"))
        self.page.keyboard.press("Shift+Tab")
        self.assertEqual("grupo:Teste", self.js("document.activeElement.dataset.chave"))
        self.assertEqual("titulo:Teste", self.js("ativo.closest('[data-grupo]').dataset.grupo"))

    def test_esc_recupera_o_marcador_sem_apagar_um_preenchimento_concluido(self):
        self._campos_vermelhos()
        self.page.keyboard.press("F8")
        self.assertEqual("cabecalho:protocolo", self.js("document.activeElement.dataset.chave"))
        self.page.keyboard.insert_text("123")
        self.page.keyboard.press("Escape")
        self.assertEqual([], self.js("mensagens.at(-1).rico[0].trechos"))
        self.assertEqual(3, self.js("pendencias().length"))
        self.page.keyboard.press("F8")
        self.assertEqual("cabecalho:data", self.js("document.activeElement.dataset.chave"))
        self.page.keyboard.insert_text("Hoje")
        self.page.keyboard.press("Tab")
        self.page.keyboard.insert_text("Cancelar grupo")
        self.page.keyboard.press("Escape")
        self.assertIsNone(self.js("retirarRenomeacao()"))
        self.page.locator('[data-chave="cabecalho:data"]').click()
        self.page.keyboard.press("Escape")
        self.assertEqual("Hoje", self.js("ativo.textContent"))
        self.page.keyboard.press("Control+z")
        self.page.keyboard.press("Control+y")
        self.assertEqual(["desfazer", "refazer"], self.js("mensagens.slice(-2).map(m=>m.tipo)"))

    def test_marcador_com_espacos_nao_apaga_campo_homonimo_ao_trocar_a_folha(self):
        self._campos_vermelhos()
        self.page.locator('[data-chave="cabecalho:protocolo"]').click()
        self.page.keyboard.insert_text("  ")
        self.page.keyboard.press("Tab")
        self.assertEqual(3, self.js("pendencias().length"))
        self.page.keyboard.insert_text("  ")
        self.js("""() => {
            mensagens.length=0;
            const novo = structuredClone(dados);
            novo.versao += 1;
            Object.assign(novo.paragrafos[1].trechos[1], {texto:'Hoje',valor:'Hoje',faltando:null});
            receber(novo);
        }""")
        self.assertEqual([], self.js("mensagens"))
        self.assertEqual("Hoje", self.js("buscar('cabecalho:data').textContent"))

    def test_preenchimento_colado_preserva_formatacao_mas_campo_curto_nao_quebra(self):
        self._campos_vermelhos()
        self.page.locator('[data-chave="cabecalho:protocolo"]').click()
        self.js("""() => { const d = new DataTransfer();
            d.setData('text/html', '<p><b>ABC</b></p><p><i>123</i></p>');
            ativo.dispatchEvent(new ClipboardEvent('paste', {clipboardData:d, bubbles:true, cancelable:true})); }""")
        self.assertEqual("ABC 123", self.js("ativo.textContent"))
        self.assertEqual(1, self.js("mensagens.at(-1).rico.length"))
        trechos = self.js("mensagens.at(-1).rico[0].trechos")
        self.assertTrue(trechos[0]["negrito"])
        self.assertTrue(trechos[-1]["italico"])
        self.page.keyboard.press("Control+a")
        self.page.keyboard.press("Backspace")
        self.assertEqual(3, self.js("pendencias().length"))
        self.assertEqual("", self.js("ativo.innerHTML"))
        self.page.keyboard.insert_text("42")
        self.assertEqual("42", self.js("ativo.textContent"))

    def test_atalhos_de_formatacao_conferem_com_ajuda_e_dicas(self):
        self.page.keyboard.press("F1")
        linha = self.page.locator("#listaAtalhos tr").filter(has_text="Negrito")
        teclas = linha.locator("td").first.inner_text().split(" / ")
        self.page.keyboard.press("Escape")
        self.assertEqual(["Ctrl+B", "Ctrl+I", "Ctrl+U"], teclas)
        for tecla, cmd, estilo in zip(teclas, ["bold", "italic", "underline"], ["negrito", "italico", "sublinhado"]):
            with self.subTest(tecla=tecla):
                self.assertIn(tecla, self.page.get_attribute(f"[data-cmd={cmd}]", "title"))
                self.js("abrir()")
                self.page.keyboard.press("Control+" + tecla[-1].lower())
                self.assertTrue(self._texto_gravado()[0][estilo])

    def _resposta_ia(self, texto, lista="Numerada"):
        self.page.select_option("#escopo", "trecho")
        self.page.fill("#instrucao", "Numerar" if lista == "Numerada" else "Reescrever")
        self.page.click("#pedir")
        pedido = self.js("mensagens.at(-1)")
        self.assertEqual("ia", pedido["tipo"])
        self.assertIsNotNone(pedido["contexto"])
        self.js("receber", dict(tipo="resposta", pedido=pedido["pedido"],
                                rico=[dict(lista=lista, trechos=[dict(texto=texto)])]))
        self.js("receber", dict(tipo="fimIa", pedido=pedido["pedido"]))
        rico = self.js("mensagens.at(-1).rico")
        self._texto_gravado()
        return rico

    def test_ia_resposta_simples_preserva_limites_e_estilo_do_paragrafo(self):
        self.page.keyboard.insert_text("Antes")
        self.js("""() => {
            inserirColado('<p><b>Primeiro</b></p><p>Depois</p>', '', false);
            const n = ativo.querySelector('div span').firstChild;
            getSelection().setBaseAndExtent(n, 0, n, 8);
            refletir();
            mensagens.length = 0;
        }""")
        rico = self._resposta_ia("Alterado", lista="Nenhuma")
        self.assertEqual(["Antes", "Alterado", "Depois"],
                         ["".join(t["texto"] for t in p["trechos"]) for p in rico])
        self.assertTrue(rico[1]["trechos"][0]["negrito"])

    def test_ia_numera_paragrafo_inteiro(self):
        self.page.keyboard.press("Control+t")
        rico = self._resposta_ia("Rever área")
        self.assertEqual(["Numerada"], [p["lista"] for p in rico])
        self.assertEqual("Rever área", self.js("ativo.querySelector(':scope > ol > li').textContent"))

        self.js("ativo.innerHTML='<span><b>Conferir</b> área</span>'")
        self._selecionar(0, 13)
        rico = self._resposta_ia("Rever área")
        self.assertEqual(["Numerada"], [p["lista"] for p in rico])
        self.assertEqual("Rever área", self.js("ativo.querySelector(':scope > ol > li').textContent"))

        self.js("ativo.innerHTML='<div>Antes</div><div><b>Conferir</b> área</div><div>Depois</div>'")
        self.js("getSelection().selectAllChildren(ativo.children[1])")
        # A página registra a seleção no quadro seguinte, antes de o foco ir para a instrução.
        self.page.wait_for_function("() => intervalo?.toString() === 'Conferir área'")
        rico = self._resposta_ia("Rever área")
        self.assertEqual(["Nenhuma", "Numerada", "Nenhuma"], [p["lista"] for p in rico])
        self.assertEqual(["Antes", "Rever área", "Depois"], self.js("[...ativo.children].map(e=>e.textContent)"))

    def test_ia_nao_aninha_listas_nem_numera_troca_parcial(self):
        for html, lista in [("Conferir área", "Nenhuma"), ("<ol><li>Conferir área</li></ol>", "Numerada")]:
            with self.subTest(lista=lista):
                self.js("html => ativo.innerHTML=html", html)
                self._selecionar(9, 13)
                rico = self._resposta_ia("cota")
                self.assertEqual([lista], [p["lista"] for p in rico])
                self.assertEqual("Conferir cota", self.js("ativo.textContent"))
                self.assertFalse(self.js("!!ativo.querySelector('li ol, li ul')"))

        self.js("ativo.innerHTML='<ul><li>Conferir área</li><li>Outro</li></ul>'")
        self._selecionar(0, 13)
        rico = self._resposta_ia("Rever área")
        self.assertEqual(["Marcadores", "Marcadores"], [p["lista"] for p in rico])
        self.assertEqual(["Rever área", "Outro"], self.js("[...ativo.querySelectorAll('li')].map(e=>e.textContent)"))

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

    def test_busca_literal_nao_desloca_o_trecho_apos_maiuscula_unicode(self):
        self.js("ativo.innerHTML = 'İstanbul <b>Área</b> (A+B)'")
        self.page.keyboard.press("Control+h")
        self.page.fill("#buscaTexto", "área (A+B)")
        self.assertEqual("1 de 1", self.page.inner_text("#buscaConta"))
        self.page.fill("#trocaTexto", "Lote 7")
        self.page.click("[data-b=um]")
        self.assertEqual("İstanbul Lote 7", self.js("buscar('texto').textContent"))

    def test_busca_respeita_celulas_paragrafos_e_quebras(self):
        self.js("""() => {
          inserirTabela(1,2);
          const c = fluxo.querySelectorAll('td');
          c[0].textContent = '12';
          c[1].textContent = '34';
          buscar('outro').innerHTML = '<div>12</div><div>34</div><ol><li>12</li><li>34</li></ol>12<br>34';
          mensagens.length = 0;
        }""")
        self.page.keyboard.press("Control+h")
        self.page.fill("#buscaTexto", "1234")
        self.assertEqual("Nenhum", self.page.inner_text("#buscaConta"))
        self.page.check("#buscaInteira")
        self.assertEqual("Nenhum", self.page.inner_text("#buscaConta"))
        self.page.fill("#trocaTexto", "999")
        self.page.click("[data-b=todos]")
        self.assertFalse(self.js("mensagens.some(m => m.tipo === 'editar')"))
        self.assertFalse(self.js("""() => {
          const c = fluxo.querySelectorAll('td'), r = document.createRange();
          r.setStart(c[0].firstChild, 0);
          r.setEnd(c[1].firstChild, 2);
          return trocar(r, '999');
        }"""))
        self.assertEqual(["12", "34"], self.js("Array.from(fluxo.querySelectorAll('td'), c => c.textContent)"))
        self.page.fill("#buscaTexto", "12")
        self.assertEqual("1 de 4", self.page.inner_text("#buscaConta"))

    def test_busca_substitui_texto_continuo_com_formatacao(self):
        self.js("""() => {
          inserirTabela(1,2);
          const c = fluxo.querySelectorAll('td');
          c[0].innerHTML = '<b>12</b><i>34</i>';
          c[1].textContent = '56';
          mensagens.length = 0;
        }""")
        self.page.keyboard.press("Control+h")
        self.page.fill("#buscaTexto", "1234")
        self.page.check("#buscaInteira")
        self.assertEqual("1 de 1", self.page.inner_text("#buscaConta"))
        self.page.fill("#trocaTexto", "999")
        self.page.click("[data-b=todos]")
        tabela = self.js("mensagens.filter(m => m.tipo === 'editar').at(-1).rico.find(t => t.tabela).tabela")
        self.assertEqual(["999", "56"], ["".join(t["texto"] for t in celula) for celula in tabela[0]])

    def test_busca_mostra_cada_ocorrencia_fora_do_painel(self):
        self.js("""() => {
          const ultimo = buscar('simples').closest('.par');
          ultimo.style.marginTop = '600px';
          ultimo.style.textAlign = 'right';
        }""")
        for largura, atalho in [(500, "Control+f"), (440, "Control+h")]:
            with self.subTest(largura=largura):
                self.page.set_viewport_size({"width": largura, "height": 560})
                self.page.click("[data-tab=exibir]")
                self.page.click("[data-action=zoom100]")
                self.page.keyboard.press(atalho)
                self.page.fill("#buscaTexto", "Conferir")
                for i in [1, 2, 3, 1]:
                    self.assertEqual(f"{i} de 3", self.page.inner_text("#buscaConta"))
                    self.assertTrue(self.js("""() => {
                      const r = achados[achado].getBoundingClientRect(), a = area.getBoundingClientRect(),
                        b = document.querySelector('#busca').getBoundingClientRect();
                      return r.left >= a.left && r.right <= a.left + area.clientWidth &&
                        r.top >= a.top && r.bottom <= a.top + area.clientHeight &&
                        (r.right <= b.left || r.left >= b.right || r.bottom <= b.top || r.top >= b.bottom);
                    }"""), i)
                    self.page.keyboard.press("Enter")
                self.page.keyboard.press("Escape")
                self.assertEqual("", self.js("escala.style.marginTop"))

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

    def test_colar_tabela_com_mesclas_mantem_linhas_e_colunas_ao_reabrir(self):
        self._colar_html('<table><tr><td rowspan="2">Projeto</td><td>Área A</td><td>12</td></tr>'
                         '<tr><td>Área B</td><td>18</td></tr><tr><td colspan="2">Total</td><td>30</td></tr></table>')
        self.js("rico(ativo, mensagens.filter(m => m.tipo === 'editar').at(-1).rico)")
        self.assertEqual([["Projeto", "Área A", "12"], ["", "Área B", "18"], ["Total", "", "30"]],
                         self.js("[...ativo.querySelectorAll('tr')].map(l => [...l.cells].map(c => c.textContent))"))

    def test_colar_tabela_aninhada_conserva_texto_e_estilo_ao_reabrir(self):
        self._colar_html('<table><tr><td>Antes<table><tr><td><b>Área</b></td><td>42</td></tr>'
                         '<tr><td>Lote</td><td>7</td></tr></table>Depois</td><td>Fim</td></tr></table>')
        tabela = self.js("""() => {
            rico(ativo, mensagens.filter(m => m.tipo === 'editar').at(-1).rico);
            return ler(ativo).find(p => p.tabela).tabela;
        }""")
        self.assertEqual(1, len(tabela))
        self.assertEqual(["Antes\nÁrea | 42; Lote | 7\nDepois", "Fim"],
                         ["".join(t["texto"] for t in c) for c in tabela[0]])
        self.assertTrue(any(t["texto"] == "Área" and t.get("negrito") for t in tabela[0][0]))

    def test_colar_tabela_com_quebra_em_campo_curto_mantem_uma_linha(self):
        self._campos_vermelhos()
        self.page.locator('[data-chave="cabecalho:protocolo"]').click()
        self._colar_html('<table><tr><td><b>ABC</b><br>123</td><td>ES</td></tr></table>')
        self.assertEqual("ABC 123 ES", self.js("ativo.textContent"))
        self.assertEqual(1, self.js("mensagens.at(-1).rico.length"))
        self.assertTrue(self.js("mensagens.at(-1).rico[0].trechos[0].negrito"))

    def test_colar_tabela_em_celula_mantem_uma_linha(self):
        self.js("inserirTabela(2,2)")
        self._colar_html('<table><tr><td><p>A</p><p>B</p></td><td>C</td></tr></table>')
        self.assertEqual(1, self.js("ativo.querySelectorAll('table').length"))
        self.assertEqual("A B C", self.js("ativo.querySelector('td').textContent"))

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

    def test_alcas_da_busca_e_navegacao(self):
        self.js("acoes.navegacao(); acoes.substituir()")
        for seletor, sentido in [("#lateral", 1), ("#busca", -1)]:
            with self.subTest(seletor=seletor):
                painel = self.page.locator(seletor)
                alca = painel.locator(".alcaPainel")
                self.assertTrue(alca.evaluate("""e=>{
                    const a=e.getBoundingClientRect(), p=e.parentElement.getBoundingClientRect();
                    const c=e.parentElement.querySelector('#navegacao,.conteudoBusca').getBoundingClientRect();
                    const s=getComputedStyle(e,'::after');
                    return a.width===10 && s.width==='3px' &&
                      ((p.right-a.right===1 && c.right<=a.left && s.justifySelf==='end' && s.marginRight==='2px') ||
                       (a.left-p.left===1 && c.left>=a.right && s.justifySelf==='start' && s.marginLeft==='2px'));
                }"""))
                anterior = painel.bounding_box()["width"]
                alca.press("ArrowRight")
                self.assertEqual(anterior + sentido * 16, painel.bounding_box()["width"])
                pos = alca.bounding_box()
                self.page.mouse.move(pos["x"] + 5, pos["y"] + pos["height"]/2)
                self.page.mouse.down()
                self.page.mouse.move(pos["x"] + 5 + sentido * 44, pos["y"] + pos["height"]/2)
                self.page.mouse.up()
                self.assertEqual(anterior + sentido * 16 + 44, painel.bounding_box()["width"])
                alca.dblclick()
                self.assertEqual(anterior, painel.bounding_box()["width"])
                alca.press("End")
                self.assertGreater(painel.bounding_box()["width"], anterior)
                alca.press("Home")
                self.assertEqual(anterior, painel.bounding_box()["width"])
                self.page.emulate_media(forced_colors="active")
                self.assertTrue(alca.evaluate("(e)=>getComputedStyle(e,'::after').backgroundColor!==getComputedStyle(e.parentElement).backgroundColor"))
                self.page.emulate_media(forced_colors="none")
        self.assertEqual([], self.js("mensagens.filter(m=>m.tipo==='editar')"))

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

    def test_caixa_sem_selecao_altera_palavra_inteira_com_dois_estilos(self):
        self.js("""() => {
            ativo.innerHTML = '<b>lo</b>te 33';
            reporSelecao(ativo, [1, 1]);
        }""")
        self.page.click("#caixa")
        self.page.click("[data-caixa=maiusculas]")
        self.assertEqual("LOTE 33", self.js("ativo.textContent"))
        self.assertEqual("LO", self.js("ativo.querySelector('b').textContent"))
        self.assertEqual([1, 1], self.js("medirSelecao(ativo)"))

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

    def test_redesenho_preserva_a_selecao_invertida_na_continuacao(self):
        for z in (1, 1.4, .75):
            with self.subTest(zoom=z):
                self.js("""z => {
                    const p = structuredClone(dados.paragrafos[0]);
                    p.trechos[0].texto = 'Conferir planta e corte. '.repeat(600);
                    receber({...dados, versao:dados.versao+1, paragrafos:[p]});
                    definirZoom(z);
                    area.scrollTop = 1280*z;
                }""", z)
                self.page.mouse.click(520, 410)
                self.page.keyboard.press("Shift+ArrowLeft")
                self.page.keyboard.press("Shift+ArrowLeft")
                ler = """() => {
                    const s=getSelection();
                    return [s.toString(), s.anchorOffset, s.focusOffset, paginaDe(retCursor().top),
                            document.activeElement === buscar('texto'), area.scrollTop];
                }"""
                antes = self.js(ler)
                self.assertEqual([2, True], antes[3:5])
                self.assertGreater(antes[1], antes[2])
                self.js("receber({...dados, versao:dados.versao+1})")
                self.assertEqual(antes, self.js(ler))

    def test_digitacao_na_continuacao_do_paragrafo_mantem_a_pagina_e_o_cursor(self):
        for fator in (1, 1.4, 0.75):
            with self.subTest(zoom=fator):
                self.js("""z => {
                    const p = dados.paragrafos[0];
                    p.trechos[0].texto = 'Conferir planta e corte. '.repeat(600);
                    receber({...dados, versao:dados.versao+1, paragrafos:[p]});
                    definirZoom(z);
                    area.scrollTop = 1280*z;
                }""", fator)
                self.page.mouse.click(520, 410)
                self.assertEqual(2, self.js("paginaDe(retCursor().top)"))
                antes = self.js("area.scrollTop")
                self.page.keyboard.type("abc")
                self.page.keyboard.press("Backspace")
                self.js("new Promise(ok => requestAnimationFrame(() => requestAnimationFrame(() => ok())))")
                self.assertTrue(self.js("""() => {
                    const s = getSelection();
                    return document.activeElement === buscar('texto') && buscar('texto').contains(s.focusNode)
                        && s.focusNode.data.slice(s.focusOffset-2, s.focusOffset) === 'ab';
                }"""))
                self.assertAlmostEqual(antes, self.js("area.scrollTop"), delta=1)
                self.assertEqual(2, self.js("paginaDe(retCursor().top)"))

    def test_enter_separa_paragrafos_sem_repetir_a_margem_do_campo(self):
        self.page.keyboard.insert_text("Primeiro")
        self.page.keyboard.press("Enter")
        self.page.keyboard.insert_text("Segundo")
        self.js("""() => {
            const p = dados.paragrafos[0];
            p.trechos[0].rico = mensagens.at(-1).rico;
            receber({...dados, versao:2});
        }""")
        self.assertEqual(["Primeiro", "Segundo"], self.js("ler(ativo).map(p=>p.trechos.map(t=>t.texto).join(''))"))
        self.assertAlmostEqual(0, self.js("""() => {
            const [a,b] = ativo.querySelectorAll('span');
            return b.getBoundingClientRect().top - a.getBoundingClientRect().top -
                parseFloat(getComputedStyle(ativo).lineHeight);
        }"""), delta=1)

    def test_enter_cria_paragrafo_e_so_o_comando_cria_exigencia(self):
        for marcador in ("01. ", "• "):
            with self.subTest(marcador=marcador):
                self.js("""marcador => {
                    const formato = dados.paragrafos[0].formato;
                    receber({...dados, versao:dados.versao+1, exigenciasComBolinhas:marcador==='• ',
                        paragrafos:[{grupo:'exigencia:1', formato, trechos:[
                            {texto:marcador,negrito:true},
                            {chave:'exigencia:1:texto',texto:'Conferir área',direto:true,formatavel:true},
                            {chave:'exigencia:1:fundamento',texto:' (Lei).',curto:true}]}]});
                    escolher('exigencia:1:texto');
                    reporSelecao(ativo, [8,8]);
                    mensagens.length=0;
                }""", marcador)
                self.page.keyboard.press("Enter")
                self.page.keyboard.press("End")
                self.page.keyboard.press("Enter")
                self.page.keyboard.insert_text("Anexar planta")
                self.assertEqual(["Conferir", "área", "Anexar planta"], self.js(
                    "mensagens.at(-1).rico.map(p=>p.trechos.map(t=>t.texto).join('').trim())"))
                self.assertEqual([marcador], self.js("[...fluxo.children].map(p=>p.firstChild.textContent)"))
                self.assertTrue(self.js("mensagens.every(m=>m.tipo==='editar' && m.chave==='exigencia:1:texto')"))
                self.page.click("[data-tab=inserir]")
                self.page.click("[data-action=exigencia]:visible")
                self.assertEqual("exigenciaSeguinte", self.js("mensagens.at(-1).tipo"))

    def test_barra_nativa_segue_zoom_e_rejeita_acoes_de_outra_versao(self):
        self.js("() => new Promise(resolve => setTimeout(resolve, 320))")
        self.assertTrue(self.js("barra.palavras.endsWith('6 palavras')"))
        self.assertEqual("Página 1 de 1", self.js("barra.pagina"))
        self.js("receber({tipo:'barra', versao:1, acao:'zoom', valor:123})")
        self.assertEqual(123, self.js("barra.zoom"))
        self.js("receber({tipo:'barra', versao:0, acao:'zoom100'})")
        self.assertEqual(123, self.js("barra.zoom"))
        self.js("receber({tipo:'barra', versao:1, acao:'zoomPagina'})")
        self.assertLess(self.js("barra.zoom"), 100)
        self.js("receber({tipo:'barra', versao:1, acao:'zoomLargura'})")
        self.assertGreater(self.js("barra.zoom"), 100)
        self.js("receber({tipo:'barra', versao:1, acao:'zoom100'})")
        self.assertEqual(100, self.js("barra.zoom"))

    def test_itens_da_faixa_separam_exigencias_das_listas_do_texto(self):
        itens = self.page.locator("#itens button:visible")
        self.assertEqual(["", ""], itens.all_inner_texts())
        self.assertEqual(2, self.page.locator("#itens button:visible svg").count())
        itens.first.click()
        self.assertEqual("Numerada", self.js("ler(ativo)[0].lista"))
        itens.last.click()
        self.assertEqual("Marcadores", self.js("ler(ativo)[0].lista"))
        self.js("""() => {
            receber({...dados, versao:2, exigenciasComBolinhas:false,
                paragrafos:[{formato:dados.paragrafos[0].formato,grupo:'exigencia:1',
                    trechos:[{texto:'01. '},{chave:'exigencia:1:texto',texto:'Exemplo',direto:true,formatavel:true}]}]});
            mensagens.length = 0;
        }""")
        self.assertEqual(["numerada", "marcadores"], itens.evaluate_all("bs => bs.map(b=>b.dataset.i)"))
        self.assertEqual(["", ""], itens.all_inner_texts())
        self.assertEqual(0, self.page.locator("[data-painel=inicio] [data-cmd$=List]").count())
        self.assertEqual(2, self.page.locator("[data-painel=inserir] #listasInternas button").count())
        self.assertEqual("true", itens.first.get_attribute("aria-pressed"))
        itens.first.click()
        itens.last.click()
        self.assertEqual([["marcadorExigencias", True, 2]], self.js("mensagens.map(m=>[m.tipo,m.bolinhas,m.versao])"))
        self.js("receber({...dados, versao:3, exigenciasComBolinhas:true})")
        self.assertEqual("true", itens.last.get_attribute("aria-pressed"))
        self.assertEqual("false", itens.first.get_attribute("aria-pressed"))
        self.js("abrir()")
        self.assertEqual(2, self.page.locator("#itens button[data-cmd]:visible").count())

    def test_nova_exigencia_confirma_o_titulo_antes_do_redesenho(self):
        self.js("""() => {
            const formato = dados.paragrafos[0].formato;
            window.correcao = (versao, titulo, nova) => {
                const campos = [
                    ['titulo:' + titulo, 'grupo:' + titulo, titulo],
                    ['exigencia:1', 'exigencia:1:texto', 'Conferir área'],
                ];
                if (nova) campos.push(['exigencia:2', 'exigencia:2:texto', '']);
                receber({tipo:'documento', versao,
                    chaveAnterior:'grupo:Original', chaveRenomeada:'grupo:' + titulo,
                    grupos:campos.map(([id,chave]) => ({id,visivel:true,campos:[{chave,rotulo:chave}]})),
                    paragrafos:campos.map(([grupo,chave,texto], i) => ({grupo, formato,
                        trechos:[{chave,texto,formatavel:true,curto:i===0,direto:i!==0}]}))});
            };
        }""")
        for aba in ("inserir", "despacho"):
            with self.subTest(aba=aba):
                self.js("""() => {
                    correcao(2, 'Original', false);
                    escolher('grupo:Original');
                    getSelection().selectAllChildren(ativo);
                    mensagens.length = 0;
                }""")
                self.page.keyboard.insert_text("Renomeado")
                self.page.click(f"[data-tab={aba}]")
                self.page.click("[data-action=exigencia]:visible")
                # Um "atualizar" entre os dois comandos faria o aplicativo descartar o segundo por versão.
                self.assertEqual([["editar", 2], ["novaExigencia", 2]], self.js("mensagens.map(m=>[m.tipo,m.versao])"))
                edicao = self.js("mensagens[0]")
                self.assertEqual("grupo:Original", edicao["chave"])
                self.assertEqual("Renomeado", edicao["rico"][0]["trechos"][0]["texto"])
                self.assertIsNone(self.js("renomear"))
                self.js("""() => {
                    correcao(3, mensagens[0].rico[0].trechos[0].texto, true);
                    receber({tipo:'focar',grupo:'exigencia:2',chave:'exigencia:2:texto'});
                }""")
                self.assertEqual("Renomeado", self.js("buscar('grupo:Renomeado').textContent"))
                self.assertEqual("exigencia:2:texto", self.js("document.activeElement.dataset.chave"))
                self.assertEqual(2, self.js("mensagens.length"))

    def test_nova_exigencia_so_aparece_na_correcao_nas_duas_abas(self):
        for aba in ("inserir", "despacho"):
            with self.subTest(aba=aba):
                self.js("abrir()")
                self.page.click(f"[data-tab={aba}]")
                botao = self.page.locator(f"[data-painel={aba}] [data-action=exigencia]")
                self.assertTrue(botao.is_hidden())
                self.js("""() => receber({...dados, versao:2, paragrafos:[{formato:dados.paragrafos[0].formato,
                    trechos:[{texto:'[preencher]',faltando:'Ao menos uma exigência marcada'}]}]})""")
                botao.click()
                self.assertEqual(["novaExigencia"], self.js("mensagens.map(m=>m.tipo)"))
                self.js("abrir()")
                self.assertTrue(botao.is_hidden())

    def test_teclado_das_abas_pula_tabela_oculta_e_preserva_campos(self):
        self.page.locator("[data-tab=inicio]").focus()
        for tecla, nome in [("ArrowLeft", "exibir"), ("ArrowRight", "inicio"), ("End", "exibir"),
                            ("Home", "inicio"), ("ArrowRight", "inserir")]:
            self.page.keyboard.press(tecla)
            self.assertEqual(nome, self.js("document.activeElement.dataset.tab"))
            self.assertEqual(nome, self.js("$('.painel.ativa').dataset.painel"))
            self.assertEqual([nome], self.js("$$('[data-tab]').filter(b=>b.tabIndex===0).map(b=>b.dataset.tab)"))
        self.page.keyboard.press("Tab")
        self.assertEqual("escopo", self.js("document.activeElement.id"))
        self.page.locator("#instrucaoDocumento").focus()
        self.page.keyboard.press("Home")
        self.assertEqual("instrucaoDocumento", self.js("document.activeElement.id"))
        self.assertEqual([], self.js("mensagens"))

    def test_grade_da_tabela_pelo_teclado_cancela_e_insere_no_cursor(self):
        self._selecionar(13, 13)
        self.page.click("[data-tab=inserir]")
        botao = self.page.locator("[data-pop=popTabela]")
        botao.press("Enter")
        self.assertTrue(self.js("document.activeElement === $('#grade').firstElementChild"))
        self.page.keyboard.press("End")
        self.assertEqual(8, self.page.locator("#grade .sel").count())
        self.page.keyboard.press("Escape")
        self.assertTrue(self.page.is_hidden("#popTabela"))
        self.assertEqual("false", botao.get_attribute("aria-expanded"))
        self.assertTrue(botao.evaluate("e => document.activeElement === e"))
        self.assertEqual([], self.js("mensagens"))
        self.page.keyboard.press("Space")
        for tecla in ["ArrowUp", "ArrowLeft", "ArrowDown", "ArrowRight", "ArrowRight"]:
            self.page.keyboard.press(tecla)
        self.assertEqual(6, self.page.locator("#grade .sel").count())
        self.assertEqual("true", botao.get_attribute("aria-expanded"))
        self.page.keyboard.press("Enter")
        self.assertTrue(self.page.is_hidden("#popTabela"))
        self.assertTrue(self.js("document.activeElement === ativo && !!celulaAtual()"))
        self.assertIn("Conferir área", self.js("ativo.textContent"))
        self.assertEqual([3, 3], self.js("mensagens.at(-1).rico.find(p=>p.tabela).tabela.map(l=>l.length)"))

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

    def test_refazer_confirma_o_novo_titulo_e_preserva_a_chave_para_continuar(self):
        for tecla in ["Control+y", "Control+Shift+z", "botão"]:
            with self.subTest(tecla=tecla):
                self._campos_vermelhos()
                self.page.locator('[data-chave="grupo:"]').click()
                self.page.keyboard.insert_text("A")
                self.page.keyboard.press("Control+z")
                self.assertEqual(["editar", "desfazer"], self.js("mensagens.map(m=>m.tipo)"))
                self.js("""() => {
                    receber({...dados, versao:3, chaveAnterior:'grupo:', chaveRenomeada:'grupo:A'});
                    mensagens.length=0;
                }""")
                self.page.keyboard.insert_text("B")
                if tecla == "botão":
                    self.page.click("[data-action=redo]")
                else:
                    self.page.keyboard.press(tecla)
                self.assertEqual([["editar", 3], ["refazer", 3]], self.js("mensagens.map(m=>[m.tipo,m.versao])"))
                self.assertEqual("B", self.js("mensagens[0].rico[0].trechos[0].texto"))
                self.assertIsNone(self.js("renomear"))
                # A edição de B invalida o histórico de Refazer. A prévia devolve a chave nova.
                self.js("""() => {
                    const novo=structuredClone(dados);
                    Object.assign(novo.paragrafos[2].trechos[1],{chave:'grupo:B',valor:'B',texto:'B',faltando:null});
                    receber({...novo,versao:4,chaveAnterior:'grupo:',chaveRenomeada:'grupo:B'});
                }""")
                self.page.keyboard.insert_text("C")
                self.assertEqual("grupo:B", self.js("renomear.chave"))
                self.assertEqual("BC", self.js("renomear.rico[0].trechos[0].texto"))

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

    def test_quebra_de_linha_na_lista_nao_cria_marcador_ao_reabrir(self):
        for cmd in ("insertOrderedList", "insertUnorderedList"):
            with self.subTest(cmd=cmd):
                self.js("abrir()")
                self._selecionar(8, 9)
                self.js("cmd => comando(cmd)", cmd)
                self.page.keyboard.press("Shift+Enter")
                self.assertEqual(1, self.js("ativo.querySelectorAll('li').length"))
                self.js("rico(ativo, mensagens.filter(m => m.tipo === 'editar').at(-1).rico)")
                self.assertEqual(1, self.js("ativo.querySelectorAll('li').length"))
                self.assertEqual("Conferir\nárea", self.js("ler(ativo)[0].trechos.map(t => t.texto).join('')"))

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


    # ---- 7.2.13: defeitos achados na auditoria do menu do botão direito, da digitação e da faixa ----
    _DOC = """([versao, trechos]) => receber({tipo:'documento', versao, grupos:[{id:'teste', visivel:true, campos:[]}],
        paragrafos:[{grupo:'teste', formato:{antesPt:0, depoisPt:6, recuoEsquerdoPt:0, entrelinha:1, tamanhoPt:11}, trechos}]})"""

    def _redesenhar(self, versao):
        self.js("""versao => { const campos = ['texto', 'outro', 'simples'].map(chave => ({chave, rotulo:chave}));
            receber({tipo:'documento', versao, grupos:[{id:'teste', visivel:true, campos}],
              paragrafos:campos.map(c => ({grupo:'teste',
                formato:{antesPt:0, depoisPt:6, recuoEsquerdoPt:0, entrelinha:1, tamanhoPt:11},
                trechos:[{...c, texto:'Conferir área', direto:true, curto:c.chave==='simples', formatavel:c.chave!=='simples'}]}))}); }""", versao)

    def test_colar_trecho_copiado_da_propria_folha_fica_na_frase(self):
        # O Chromium copia um trecho num <span> com text-align; o colado não pode virar um parágrafo à parte.
        self._selecionar(9, 9)
        self.js("""() => { const d = new DataTransfer();
            d.setData('text/html', '<span style="font-family: Verdana; text-align: left; white-space: pre-wrap;">a nova </span>');
            d.setData('text/plain', 'a nova ');
            ativo.dispatchEvent(new ClipboardEvent('paste', {clipboardData:d, bubbles:true, cancelable:true})); }""")
        self.assertEqual([["Padrao", "Conferir a nova área"]],
                         self.js("mensagens.at(-1).rico.map(p => [p.alinhamento, p.trechos.map(t => t.texto).join('')])"))

    def test_redesenho_com_texto_menor_mantem_o_cursor(self):
        # Desfazer devolve um texto mais curto: o cursor fica onde estava, e não no começo do campo.
        for posicao, esperado in ((13, "Conferir áreaX"), (9, "Conferir Xárea")):
            with self.subTest(posicao=posicao):
                self.js("abrir()")
                self._selecionar(posicao, posicao)
                self.page.keyboard.type("nova ")
                self._redesenhar(2)
                self.page.keyboard.type("X")
                self.assertEqual(esperado, self.js("buscar('texto').textContent"))

    def test_botao_direito_no_texto_fixo_selecionado_mantem_a_selecao(self):
        self.js(self._DOC, [2, [dict(texto="Requerente: "), dict(chave="texto", rotulo="texto", texto="Maria", direto=False, formatavel=False)]])
        caixa = self.js("""() => { const fixo = fluxo.querySelector('.par span:not([data-chave])');
            getSelection().selectAllChildren(fixo);
            const r = fixo.getBoundingClientRect(); return [r.left + 20, r.top + r.height / 2]; }""")
        self.page.mouse.click(caixa[0], caixa[1], button="right")
        self.assertEqual("Requerente: ", self.js("getSelection().toString()"))
        estado = self.js("Object.fromEntries([...document.querySelectorAll('#contexto button')].map(b => [b.firstChild.textContent, !b.disabled]))")
        self.assertTrue(estado["Copiar"])
        self.assertFalse(estado["Recortar"])

    def test_exigencia_sem_fundamento_mostra_o_ponto_como_texto_fixo(self):
        self.js(self._DOC, [2, [dict(texto="01. ", negrito=True),
                                dict(chave="exigencia:a:texto", rotulo="texto", texto="Corrigir a área", valor="Corrigir a área", direto=True, formatavel=True),
                                dict(chave="exigencia:a:fundamento", rotulo="fundamento", texto=".", valor="")]])
        self.assertIsNone(self.js("buscar('exigencia:a:fundamento')"))
        self.assertEqual("01. Corrigir a área.", self.js("fluxo.querySelector('.par').textContent"))

    def test_autocorrecao_nao_poe_maiuscula_em_alinea(self):
        self.page.keyboard.type("a) apresentar o alvara; ")
        self.assertEqual("a) apresentar o alvará;", self.js("ativo.textContent.trim()"))

    def test_autocorrecao_preserva_identificadores_nomes_siglas_e_verbos(self):
        for campo, texto in (
            ("texto", "Lote 1a, quadra 2o, alvará nº 5a, código: m2, ID 3o e ART 02a"),
            ("texto", "Protocolo 2026-2a, ARQ_1o, pavimento A-m2, lote 1a/2o"),
            ("texto", "Protocolo n.º 7a, lote n. 1a, quadra n° 2o"),
            ("texto", "Eu numero, ela pagina, ele matricula. Analise o documento"),
            ("texto", "ART, RRT, SAO, AREA, m2A e iD"),
            ("simples", "joao da area sao jose 1a m2"),
        ):
            with self.subTest(campo=campo, texto=texto):
                self.js("c=>{abrir(); escolher(c); getSelection().selectAllChildren(ativo)}", campo)
                self.page.keyboard.type(texto + " ")
                self.assertEqual(texto, self.js("ativo.textContent.trim()"))

    def test_autocorrecao_preserva_arquivos_links_enderecos_e_abreviaturas(self):
        for texto in ("area.pdf", "planta_area.pdf", "anexo-area.pdf", "area.licenca@municipio.gov.br",
                      "https://exemplo.gov.br/area?codigo=alvara", "www.exemplo.com.br/area",
                      "Conferir doc. anexo, pav. térreo e rod. estadual. Apresentar a ART"):
            with self.subTest(texto=texto):
                self.js("abrir()")
                self.page.keyboard.type(texto + " ")
                self.assertEqual(texto, self.js("ativo.textContent.trim()"))

    def test_autocorrecao_separa_unidades_ordinais_e_texto_corrido(self):
        for digitado, esperado in (
            ("m2 e cm3", "m² e cm³"),
            ("verificar a area. apresentar o alvara.", "Verificar a área. Apresentar o alvará."),
            ("No 1o e no 2o pavimento a area nao atende", "No 1º e no 2º pavimento a área não atende"),
            ("O lote nao atende ao codigo", "O lote não atende ao código"),
            ("Consultar o art. 1o e o art. 2o", "Consultar o art. 1º e o art. 2º"),
        ):
            with self.subTest(digitado=digitado):
                self.js("abrir()")
                self.page.keyboard.type(digitado + " ")
                self.assertEqual(esperado, self.js("ativo.textContent.trim()"))
        self.js("abrir()")
        self.page.keyboard.type("area. ")
        self.assertEqual("Área.", self.js("ativo.textContent.trim()"))
        self.page.keyboard.press("Backspace")
        self.assertEqual("area.", self.js("ativo.textContent.trim()"))

    def test_lista_e_alinhamento_mantem_o_cursor(self):
        for atalho in ("Control+Shift+l", "Control+e"):
            with self.subTest(atalho=atalho):
                self.js("abrir()")
                self._selecionar(13, 13)
                self.page.keyboard.press(atalho)
                self.page.keyboard.type(" total")
                self.assertEqual("Conferir área total", self.js("buscar('texto').textContent"))

    def test_substituir_nao_aciona_a_autocorrecao(self):
        self.js("""() => { buscar('texto').textContent = 'numero; area'; escolher('texto'); }""")
        self.page.keyboard.press("Control+h")
        self.page.fill("#buscaTexto", ";")
        self.page.fill("#trocaTexto", ",")
        self.page.click("[data-b=todos]")
        self.page.keyboard.press("Escape")
        self.assertEqual("numero, area", self.js("buscar('texto').textContent"))


if __name__ == "__main__":
    unittest.main()
