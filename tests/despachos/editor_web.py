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
            postMessage: d => d.tipo === 'estadoBarra' ? window.barra = d : mensagens.push(d),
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

    def test_rascunhos_pede_a_lista_sem_descartar_a_edicao(self):
        self.page.locator('[data-tab="despacho"]').click()
        self.page.get_by_role("button", name="Rascunhos", exact=True).click()
        self.assertEqual(["rascunhos"], self.js("mensagens.map(m=>m.tipo)"))
        self.assertEqual(1, self.js("mensagens[0].versao"))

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

    def test_folha_acompanha_a_janela_ate_o_zoom_manual(self):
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

    def test_folha_sobre_o_mica_e_contorno_em_alto_contraste(self):
        for tema in ["light", "dark"]:
            with self.subTest(tema=tema):
                self.page.emulate_media(color_scheme=tema)
                self.assertEqual(["rgba(0, 0, 0, 0)", "rgba(0, 0, 0, 0)", "rgb(255, 255, 255)"],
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

    def test_preenchimento_usa_o_historico_do_proprio_campo(self):
        self.js("caixaValor.showModal()")
        self.page.keyboard.insert_text("Vistoria")
        self.page.keyboard.press("Control+z")
        self.assertEqual("", self.page.input_value("#valor"))
        self.page.keyboard.press("Control+y")
        self.assertEqual("Vistoria", self.page.input_value("#valor"))
        self.assertEqual([], self.js("mensagens.map(m=>m.tipo)"))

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
