"use strict";
const { test } = require("node:test");
const assert = require("node:assert/strict");
const path = require("node:path");
const { pathToFileURL } = require("node:url");
require("../../src/Pmvni.App/Recursos/cad-checks.js");
const IA = require("../../src/Pmvni.App/Recursos/cad-ia-conferencia.js");
const assistente = require("../../src/Pmvni.App/Recursos/cad-ia-assistente.js");

const ret = (id, camada, x, y, w, h) => ({
  id, camada, layout: "Model", tipo: "polilinha", fechada: true,
  pontos: [[x,y],[x+w,y],[x+w,y+h],[x,y+h]], area: w*h,
});
const texto = (id, texto, x, y) => ({id, camada: "Texto", layout: "Model", tipo: "texto", texto, pontos: [[x,y]]});
const lote = ret("A", "LOTE", 0, 0, 20, 30);
const casa = ret("B", "CONSTRUÇÃO", 3, 5, 10, 12);
const doc = (...entidades) => ({nome: "A.dwg", layouts: ["Model"], entidades, metrosPorUnidade: 1});
const muitos = () => doc(ret("L","LOTE",0,0,40,40),texto("T","Área permeável 249 m²",45,45),
  ...Array.from({length:251}, (_,i) => ret("P"+i, "PERMEÁVEL",1+2*(i%19),1+2*Math.floor(i/19),1,1)));

test("Reconhecimento identifica cada omissão por limite de contornos, tamanho ou geometria inválida", () => {
  const resultado=IA.reconhecerPorRegras(muitos());
  assert.deepEqual(resultado.omitidos.map(o=>o.id),["P249","P250"]);
  assert.ok(resultado.omitidos.every(o=>/250/.test(o.motivo)));
  const invalido={ ...casa, pontos:[[0,0],[1,1]] };
  const pequenos=IA.reconhecerPorRegras(doc(lote,invalido,ret("P","JARDIM",1,1,.1,.1)));
  assert.deepEqual(pequenos.omitidos.map(o=>o.id),["B","P"]);
});

for (const nome of ["PISO IMPERMEÁVEL", "NÃO PERMEÁVEL", "PAVIMENTO NÃO COMPUTÁVEL", "ÁREA NÃO COMPUTÁVEL"]) {
  test("Exclui do índice o contorno " + nome, () => {
    const parte = ret("D", nome, 5, 3, 3, 3);
    const it = IA.reconhecerPorRegras(doc(lote, parte, texto("T", nome, 6, 5))).itens.find(x => x.c.id === "D");
    assert.ok(!it.classe && !it.palpite);
  });
}
test("Reconhece projeção e permeável em ordem arbitrária", () => {
  const jardim = ret("C", "ÁREA PERMEÁVEL", 14, 3, 3, 3);
  const modelo = IA.reconhecerPorRegras(doc(jardim, casa, lote));
  assert.deepEqual(modelo.itens.map(it => it.classe), ["lote", "construcao", "permeavel"]);
});
test("Área negativa ou com mais de uma dimensão não fornece um valor de comparação", () => {
  assert.equal(IA.areaDeclaradaNoTexto("Área do lote -12,50 m²"), null);
  assert.equal(IA.areaDeclaradaNoTexto("Área do lote 12,50 m² / 9 m²"), null);
});
for (const valor of ["Área de projeção máxima permitida 100 m²", "Área do terreno 400 / 2 m²",
  "Área mínima 20 m²", "Área de projeção 20 m² × 3", "Área do lote 25 a 30 m²", "Área: - 12 m²",
  "Área total 100 m² + 40 cm²", "Área permeável ≥ 25 m²", "Área do lote 2 × 350 m²"]) {
  test("Prancha pede conferência de " + valor, () => assert.equal(IA.areaDeclaradaNoTexto(valor), null));
}
test("Projeção no lote se refere à construção, mesmo quando o valor difere da geometria", () => {
  const prancha = doc(lote, casa, texto("T", "Área de projeção no lote 99 m²", 6, 10));
  const {claras} = IA.areasDaPrancha(prancha, IA.contornos(prancha));
  assert.equal(claras[0]?.contorno.id, "B");
});
test("O rótulo da área prevalece sobre coincidência numérica dentro de contornos aninhados", () => {
  const prancha = doc(lote,casa,texto("T","Área do terreno 120 m²", 6, 10));
  const {claras} = IA.areasDaPrancha(prancha, IA.contornos(prancha));
  assert.equal(claras[0]?.contorno.id, "A");
});
test("Uma medida ainda não confirmada pede comprovação na redação local", () => {
  const ap = assistente.dadosDoApontamento({conferencia:"Recuos", title:"Lateral", status:"review",
    detail:"Mínimo 3 m se houver abertura.", actual:2, expected:3, unit:"m"}, "Outra");
  const redacao = assistente.textoModelo(ap,"A.dwg","Model");
  assert.match(redacao.exigencia,/comprovar|esclarecer/i);
  assert.match(redacao.verificacao,/Recuos/);
});

test("Lote com vértice repetido continua reconhecido", () => {
  const terreno = {...lote, pontos: [[0,0],[0,0],[20,0],[20,30],[0,30],[0,0]]};
  assert.deepEqual(IA.reconhecerPorRegras(doc(casa, terreno)).itens.map(it => it.classe), ["lote", "construcao"]);
});
test("Pedaço de um número em outra notação não vira área declarada", () => {
  assert.equal(IA.areaDeclaradaNoTexto("Área 1,234.5 m²"), null);
  assert.equal(IA.areaDeclaradaNoTexto("Área 1.234 m²"), 1234);
  assert.equal(IA.areaDeclaradaNoTexto("QUARTO 2\\P12,50 m²"), 12.5);
});
test("Milhar separado por espaço vale após rótulo de área, e o número do pavimento continua fora", () => {
  assert.equal(IA.areaDeclaradaNoTexto("Área do terreno: 1 234,56 m²"), 1234.56);
  assert.equal(IA.areaDeclaradaNoTexto("ÁREA CONSTRUÍDA 2 120,00 m²"), 2120);
  assert.equal(IA.areaDeclaradaNoTexto("1 234 m²"), 1234);
  assert.equal(IA.areaDeclaradaNoTexto("PAVIMENTO 2 120,00 m²"), 120);
  assert.equal(IA.areaDeclaradaNoTexto("QUARTO 1 234,56 m²"), 234.56);
});
// Página real e WebView simulada. Use PLAYWRIGHT_PATH para o módulo Node do Playwright da instalação local.
let chromium;
try { ({ chromium } = require(process.env.PLAYWRIGHT_PATH || "playwright")); }
catch (error) { if (error.code !== "MODULE_NOT_FOUND" || process.env.PLAYWRIGHT_PATH) throw error; }
test("DWG · comandos da faixa na lateral", {skip: !chromium && "Requer Playwright para Node e Microsoft Edge"}, async t => {
  const browser = await chromium.launch({channel: "msedge", headless: true});
  t.after(() => browser.close());
  const pagina = await browser.newPage();
  const erros = [];
  pagina.on("pageerror", e => erros.push(e.message));
  await pagina.addInitScript(() => {
    const bridge = new EventTarget();
    window.saidas = [];
    bridge.postMessage = m => window.saidas.push(m);
    window.chrome.webview = bridge;
  });
  await pagina.goto(pathToFileURL(path.resolve(__dirname, "../../src/Pmvni.App/Recursos/cad.html")).href);
  // Compare as divisas na mesma escala, depois do primeiro ajuste do canvas.
  await pagina.waitForFunction(() => {
    const canvas = document.querySelector("#canvas");
    const r = canvas.getBoundingClientRect();
    return r.width > 0 && r.height > 0 && canvas.width === Math.round(r.width * devicePixelRatio)
      && canvas.height === Math.round(r.height * devicePixelRatio);
  });
  const receber = m => pagina.evaluate(d => window.chrome.webview.dispatchEvent(new MessageEvent("message", {data:d})), m);
  const comando = id => receber({tipo:"comando",id});
  const abrir = (dados=doc(lote,casa), atualizacao=false) => receber({tipo:"documento",dados,atualizacao});
  const enviado = tipo => pagina.evaluate(t => window.saidas.findLast(m=>m.tipo===t),tipo);
  const painel = pagina.locator("#iaConf");
  const pergunta = pagina.locator('#iaAssist textarea[aria-label="Pergunta ao desenho"]');
  async function perguntar() {
    await comando("ia.perguntar");
    await pergunta.fill("Qual a área?");
    await pergunta.press("Enter");
    return enviado("assistente.perguntar");
  }
  async function responder(pedido, valor = "120 m²") {
    await receber({tipo:"assistente.resposta", pedido, texto:valor, entidades:[], modelo:"modelo"});
  }

  await t.test("Reconhecimento alimenta os índices de um clique sem abrir a aba IA", async () => {
    await abrir();
    const ids = await pagina.evaluate(() => CadIaConferencia.selecao("indices", {indice:"ocupacao"})?.map(e=>e.id));
    assert.deepEqual(ids, ["A","B"]);
  });
  await t.test("O limite de 250 contornos bloqueia a conformidade automática na seleção, no quadro e na zona", async () => {
    await abrir(muitos());
    assert.equal(await pagina.evaluate(() => CadIaConferencia.selecao("indices", {indice:"permeavel"})),null);
    await comando("ia.reconhecer");
    await painel.getByText("Contorno #P250",{exact:true}).waitFor({timeout:5000});
    assert.match(await painel.innerText(),/Contorno #P249/);
    await comando("ia.carimbo");
    const carimbo=await enviado("iaConf");
    await receber({tipo:"iaConfResposta",pedido:carimbo.pedido,dados:{areas:[{chave:"permeavel",rotulo:"Permeável",valor:249,unidade:"m²"}]}});
    assert.match(await painel.innerText(),/Cobertura parcial/);
    assert.doesNotMatch(await painel.innerText(),/Conforme/);
    await comando("ia.zona");
    const {pedido}=await enviado("iaConf");
    const parametros={zona:"Z1",origem:"confirmado",itens:[{chave:"tp_min",rotulo:"Permeabilidade",valor:1,unidade:"%"}]};
    await receber({tipo:"iaConfResposta",pedido,dados:{zonas:[{zona:"Z1",parametros}]}});
    assert.match(await painel.innerText(),/Cobertura parcial/);
    assert.doesNotMatch(await painel.innerText(),/Conforme/);
  });
  await t.test("Quadro soma a parcela não computável só na construída e impede confirmação se a parcela faltar", async () => {
    const computavel=ret("C","ÁREA COMPUTÁVEL",1,2,10,12), livre=ret("N","PAVIMENTO NÃO COMPUTÁVEL",14,1,4,5);
    const areas=[
      {chave:"construida",rotulo:"Construída",valor:140,unidade:"m²"},
      {chave:"computavel",rotulo:"Computável",valor:120,unidade:"m²"},
      {chave:"outra",rotulo:"Área não computável",texto:"Área não computável 20 m²",valor:20,unidade:"m²"},
      {chave:"ca",rotulo:"Coeficiente",valor:.2}
    ];
    for (const parcelas of [[computavel,livre],[computavel],[computavel,ret("N","NÃO COMPUTÁVEL",2,3,4,5)]]) {
      await abrir(doc(lote,...parcelas,texto("T","Área construída 140 m²",25,25)));
      await comando("ia.carimbo");
      const {pedido}=await enviado("iaConf");
      // A leitura assistida também pode trazer o rótulo genérico, mantendo a linha original do quadro.
      const declaradas=areas.map(a=>parcelas.length===1&&a.chave==="outra"?{...a,rotulo:"Área"}:a);
      await receber({tipo:"iaConfResposta",pedido,dados:{areas:declaradas}});
      const medidos=await painel.locator("tr td:nth-child(3)").allTextContents();
      if (parcelas.includes(livre)) {
        assert.deepEqual(medidos,["140,00 m²","120,00 m²","20,00 m²","0,20"]);
        assert.equal(await painel.getByText("Conforme",{exact:true}).count(),4);
      } else {
        assert.equal(medidos[0],"—");
        assert.equal(medidos[3],"—");
      }
    }
  });
  await t.test("Num desenho com mais de um lote usa o selecionado e a construção interna", async () => {
    const outro = ret("C", "TERRENO", 40, 0, 10, 10), anexo = ret("D", "PROJEÇÃO", 42, 1, 5, 8);
    const dados = doc(lote,casa,outro,anexo);
    await abrir(dados);
    await receber({tipo:"documento", dados, atualizacao:true, selecionado:"C"});
    await comando("ia.reconhecer");
    await painel.locator("h3").first().waitFor({timeout:3000});
    assert.match(await painel.innerText(), /40(?:,00)?\s*%/);
    assert.deepEqual(await pagina.evaluate(() => CadIaConferencia.classes()?.lote),["C"]);
  });
  await t.test("Reconhecimento já mostra a taxa calculada e recalcula ao corrigir o contorno", async () => {
    await abrir();
    await comando("ia.reconhecer");
    await painel.locator("select[aria-label='Classe do contorno B']").waitFor({timeout:3000});
    assert.match(await painel.innerText(), /20(?:,00)?\s*%/);
    await painel.locator("select[aria-label='Classe do contorno B']").selectOption("");
    assert.doesNotMatch(await painel.innerText(), /20(?:,00)?\s*%/);
  });
  await t.test("Reconhecimento já mede os recuos em relação à testada", async () => {
    await abrir(doc(lote,casa,texto("T","RUA PRINCIPAL",10,-2)));
    await comando("ia.reconhecer");
    await painel.locator("select[aria-label='Classe do contorno B']").waitFor({timeout:3000});
    const frontal = painel.locator("article").filter({hasText:"Afastamento frontal"});
    assert.match((await frontal.allTextContents()).join(), /5 m/);
  });
  await t.test("Desligar a camada do lote também oculta a classificação e as divisas reconhecidas", async () => {
    await abrir(doc(lote,casa,texto("T","RUA PRINCIPAL",10,-2)));
    await comando("ia.reconhecer");
    await painel.locator("select[aria-label='Classe do contorno B']").waitFor({timeout:3000});
    const pintura = () => pagina.evaluate(() => {
      const ctx = document.createElement("canvas").getContext("2d");
      let preenchimentos = 0, linhas = 0, rotulos = 0;
      ctx.fill = () => preenchimentos++;
      ctx.stroke = () => linhas++;
      ctx.fillText = () => rotulos++;
      CadIaConferencia.pintar(ctx);
      return {preenchimentos, linhas, rotulos};
    });
    const antes = await pintura();
    assert.equal(antes.preenchimentos, 2);
    assert.ok(antes.linhas > 2);
    assert.equal(antes.rotulos, 4);
    await comando("exibir.camadas");
    const camada = pagina.getByRole("checkbox", {name:"Exibir a camada LOTE", exact:true});
    await camada.uncheck({timeout:3000});
    assert.deepEqual(await pintura(), {preenchimentos:1, linhas:1, rotulos:0});
    await camada.check({timeout:3000});
    assert.deepEqual(await pintura(), antes);
    await comando("exibir.camadas");
  });
  await t.test("Palpite do app não vira índice confirmado, e a correção manual prevalece sobre IA tardia", async () => {
    await abrir(doc(lote,{...casa,camada:"Área"}));
    await comando("ia.reconhecer");
    await painel.locator("select[aria-label='Classe do contorno B']").waitFor({timeout:3000});
    const {pedido} = await enviado("iaConf");
    assert.doesNotMatch(await painel.innerText(), /20(?:,00)?\s*%/);
    await painel.locator("select[aria-label='Classe do contorno B']").selectOption("permeavel");
    await receber({tipo:"iaConfResposta",pedido,dados:{classes:[{id:"B",classe:"construcao"}]}});
    assert.match(await painel.innerText(), /Taxa de permeabilidade/);
  });
  await t.test("Conferir zona mostra o comparativo prévio sem gravar parâmetros", async () => {
    await abrir();
    await comando("ia.zona");
    const {pedido} = await enviado("iaConf");
    const parametros = {zona:"Z1",origem:"confirmado",itens:[{chave:"to_max",rotulo:"Ocupação",valor:15,unidade:"%"}]};
    await receber({tipo:"iaConfResposta",pedido,dados:{zonas:[{zona:"Z1",parametros}]}});
    const conteudo = await painel.innerText();
    assert.match(conteudo, /20(?:,00)?\s*%/);
    assert.match(conteudo, /15(?:,00)?\s*%/);
    assert.equal((await enviado("iaConf")).acao, "zona");
  });
  await t.test("Comparação respeita o máximo da caixa antes de confirmar um valor", async () => {
    await abrir();
    await comando("ia.zona");
    const {pedido} = await enviado("iaConf");
    const parametros = {zona:"Z1",origem:"confirmado",itens:[{chave:"to_max",rotulo:"Ocupação",valor:15,unidade:"%",maximo:100}]};
    await receber({tipo:"iaConfResposta",pedido,dados:{zonas:[{zona:"Z1",parametros}]}});
    const campo = painel.getByLabel("Ocupação", {exact:true});
    await campo.fill("110");
    assert.equal(await campo.evaluate(input => input.validity.rangeOverflow), true);
    assert.equal((await enviado("iaConf")).acao, "zona");
  });
  await t.test("Nova confirmação na mesma tela leva a revisão devolvida pelo Editor", async () => {
    await abrir();
    await comando("ia.zona");
    const {pedido} = await enviado("iaConf");
    const parametros = (valor,revisao) => ({zona:"Z1",origem:"confirmado",revisao,itens:[{chave:"to_max",rotulo:"Ocupação",valor,unidade:"%",maximo:100}]});
    await receber({tipo:"iaConfResposta",pedido,dados:{zonas:[{zona:"Z1",parametros:parametros(15,"inicial")}]}});
    for (const [valor,revisao] of [[42,"inicial"],[53,"após 42"]]) {
      await painel.getByLabel("Ocupação", {exact:true}).fill(String(valor));
      await painel.getByRole("button", {name:"Confirmar e conferir"}).click({timeout:3000});
      const gravacao = await enviado("iaConf");
      assert.equal(gravacao.revisao, revisao);
      await receber({tipo:"iaConfResposta",pedido:gravacao.pedido,dados:{parametros:parametros(valor,"após " + valor)}});
    }
  });
  await t.test("Voltar à zona recupera o valor confirmado, mesmo se a gravação terminou em outra zona", async () => {
    await abrir();
    await comando("ia.zona");
    const {pedido} = await enviado("iaConf");
    const parametros = (zona,valor) => ({zona,origem:"confirmado",itens:[{chave:"to_max",rotulo:"Ocupação",valor,unidade:"%",maximo:100}]});
    const zonas = ["Z1","Z2"].map((zona,i) => ({zona,parte:0.5,parametros:parametros(zona,15+i)}));
    await receber({tipo:"iaConfResposta",pedido,dados:{zonas}});
    const campo = painel.getByLabel("Ocupação", {exact:true});
    await campo.fill("42");
    await painel.getByRole("button", {name:"Confirmar e conferir"}).click({timeout:3000});
    const gravacao = await enviado("iaConf");
    assert.equal(gravacao.acao, "zonaConfirmar");
    await painel.locator("select").selectOption("lote:1");
    await receber({tipo:"iaConfResposta",pedido:gravacao.pedido,dados:{parametros:parametros("Z1",42)}});
    assert.equal(await campo.inputValue(), "16");
    await painel.locator("select").selectOption("lote:0");
    assert.equal(await campo.inputValue(), "42");
  });
  await t.test("Trocar a zona do lote ou editar um parâmetro descarta a extração em andamento", async () => {
    await abrir();
    await comando("ia.zona");
    const {pedido} = await enviado("iaConf");
    const parametros = (zona, valor) => ({zona,origem:"nenhuma",itens:[{chave:"to_max",rotulo:"Ocupação",valor,unidade:"%"}]});
    const zonas = ["Z1","Z2"].map((zona,i) => ({zona,parte:0.5,parametros:parametros(zona,15+i)}));
    await receber({tipo:"iaConfResposta",pedido,dados:{zonas}});
    const extrair = painel.getByRole("button", {name:"Extrair da legislação com a IA"});
    const campo = painel.getByLabel("Ocupação", {exact:true});
    for (const [indice,valor] of [[0,"16"],[1,"45"]]) {
      await extrair.click({timeout:3000});
      const consulta = await enviado("iaConf");
      assert.equal(consulta.acao,"zonaExtrair");
      if (indice === 0) await painel.locator("select").selectOption("lote:1");
      else await campo.fill(valor);
      assert.equal((await enviado("iaConf")).acao,"cancelar");
      await receber({tipo:"iaConfResposta",pedido:consulta.pedido,dados:{parametros:parametros(consulta.zona,95)}});
      assert.equal(await campo.inputValue(),valor);
      assert.match(await painel.innerText(), /Parâmetros da zona Z2/);
    }
  });
  await t.test("Prancha mostra medida antes da IA e preserva seu resultado se a consulta falhar", async () => {
    await abrir(doc(lote,texto("T","Área do lote 590,00 m²",4,15)));
    await comando("ia.conferirPrancha");
    await pagina.waitForFunction(()=>window.saidas.some(m=>m.tipo==="iaConf"&&m.acao==="prancha"),null,{timeout:3000});
    const {pedido} = await enviado("iaConf");
    assert.match(await painel.innerText(), /600 m²/);
    await receber({tipo:"iaConfFalha",pedido,mensagem:"Serviço indisponível"});
    assert.match(await painel.innerText(), /590 m²/);
    assert.match(await painel.innerText(), /Serviço indisponível/);
  });
  await t.test("Prancha aceita o denominador com separador de milhar no título da janela", async () => {
    const janela = {id:"V", tipo:"viewport", layout:"Folha", camada:"0", fechada:true, pontos:[[0,0],[100,0],[100,80],[0,80]], escalaViewport:1000};
    await abrir({...doc(lote, janela, {...texto("E","IMPLANTAÇÃO ESC. 1:1.000",10,-5), layout:"Folha"}), layouts:["Model","Folha"]});
    const consultas = () => pagina.evaluate(() => window.saidas.filter(m => m.tipo==="iaConf" && m.acao==="prancha").length);
    const antes = await consultas();
    await comando("ia.conferirPrancha");
    await painel.getByText("Denominador da escala impressa").waitFor({timeout:3000});
    const escala = painel.locator("article").filter({hasText:"Denominador da escala impressa"});
    assert.match(await escala.innerText(), /Conforme/);
    assert.equal(await consultas(), antes, "prancha sem pendência não consulta a IA");
  });
  await t.test("Leitura parcial do carimbo já mede a área e ignora resposta antiga após edição", async () => {
    const original = doc(lote,casa,texto("T","Área do terreno 600 m²", 22, 10));
    await abrir(original);
    await comando("ia.carimbo");
    const {pedido} = await enviado("iaConf");
    const dados = {campos: [], areas:[{chave:"terreno",rotulo:"Terreno",valor:600,unidade:"m²",ids:["T"]}]};
    await receber({tipo:"iaConfParcial",pedido,dados});
    const leitura = await painel.innerText();
    await abrir(original, true);
    await receber({tipo:"iaConfResposta",pedido,dados:{campos:[{rotulo:"NOME",valor:"Obsoleto"}]}});
    assert.doesNotMatch(await painel.textContent(), /Obsoleto/);
    assert.match(leitura, /Conforme/);
  });
  await t.test("O carimbo vincula o preenchimento à linha exibida e permite tentar de novo se a seleção mudou", async () => {
    await abrir(doc(lote,texto("T","Autor: Teste", 22, 10)));
    await comando("ia.carimbo");
    const {pedido} = await enviado("iaConf");
    const processo = {numero:"123/2026", destino:"chave-da-linha", vazios:{autor:true}};
    const campos = [{chave:"autor",rotulo:"Autor",valor:"Teste",ids:["T"]}];
    await receber({tipo:"iaConfResposta",pedido,dados:{campos,areas:[],processo}});
    const botao = painel.getByRole("button", {name:"Preencher o processo 123/2026"});
    await botao.click({timeout:3000});
    const pedidoDeGravacao = await enviado("iaConf");
    assert.equal(pedidoDeGravacao.acao, "preencherProcesso");
    assert.equal(pedidoDeGravacao.destino, processo.destino);
    assert.deepEqual(pedidoDeGravacao.dados, {autor:"Teste"});
    await receber({tipo:"iaConfFalha",pedido:pedidoDeGravacao.pedido,mensagem:"O processo selecionado mudou."});
    assert.match(await painel.innerText(), /O processo selecionado mudou/);
    assert.equal(await botao.isEnabled(), true);
  });
  await t.test("O novo documento ignora a resposta da pergunta feita ao anterior", async () => {
    await abrir();
    const {pedido} = await perguntar();
    await abrir(doc(casa));
    await responder(pedido, "Dado antigo");
    assert.doesNotMatch(await pagina.locator("#iaAssist").textContent(), /Dado antigo/);
  });
  await t.test("Uma edição invalida a consulta e a resposta ainda a caminho", async () => {
    await abrir();
    const {pedido} = await perguntar();
    await abrir(doc(lote), true);
    await responder(pedido, "Dado anterior à edição");
    assert.doesNotMatch(await pagina.locator("#iaAssist").textContent(), /Dado anterior/);
  });
  await t.test("Não reenvia a conversa de outra seleção", async () => {
    await abrir();
    const a = await perguntar();
    await responder(a.pedido);
    const b = await perguntar();
    await responder(b.pedido);
    assert.equal(b.historico.length, 1);
    await abrir(doc(lote, casa), true);
    await receber({tipo:"documento", dados:doc(lote,casa), atualizacao:true, selecionado:"B"});
    const c = await perguntar();
    await responder(c.pedido);
    assert.deepEqual(c.ids, ["B"]);
    assert.equal(c.historico.length, 0);
  });
  await t.test("Apagar conversa também descarta a resposta em trânsito", async () => {
    await abrir();
    const {pedido} = await perguntar();
    await pagina.locator("#iaAssist").getByText("Limpar conversa").click();
    await responder(pedido, "Antiga resposta");
    assert.doesNotMatch(await pagina.locator("#iaAssist").textContent(), /Antiga resposta/);
  });
  await t.test("Trocar de seleção enquanto a IA prepara uma resposta não destaca entidades antigas", async () => {
    await abrir();
    await receber({tipo:"documento", dados:doc(lote,casa), atualizacao:true, selecionado:"B"});
    const {pedido} = await perguntar();
    await comando("limparSelecao");
    await responder(pedido, "Dado obsoleto");
    assert.doesNotMatch(await pagina.locator("#iaAssist").textContent(), /Dado obsoleto/);
    assert.equal((await enviado("assistente.cancelar")).pedido,pedido);
  });
  await t.test("Resumo das revisões apresenta a comparação local antes da IA", async () => {
    await abrir();
    await receber({tipo:"revisao",dados:doc(lote)});
    await comando("ia.resumoRevisoes");
    const saida = await enviado("assistente.resumir");
    assert.equal(saida.alteracoes.total, 1);
    assert.match(await pagina.locator("#iaAssist").innerText(), /1 alteração/);
    await receber({tipo:"assistente.falha",pedido:saida.pedido,mensagem:"Sem conexão"});
    assert.match(await pagina.locator("#iaAssist").innerText(), /1 alteração/);
  });
  await t.test("Comando por frase já mostra prévia e aguarda autorização para editar", async () => {
    await abrir();
    await comando("ia.comando");
    const frase = pagina.locator('#iaAssist textarea[aria-label="Diga o que fazer"]');
    await frase.fill("Desenhe uma linha");
    await frase.press("Enter");
    const {pedido} = await enviado("assistente.planejar");
    await receber({tipo:"assistente.plano",pedido,operacoes:[{op:"linha",descricao:"Inserir linha",pontos:[[0,0],[1,1]]}]});
    assert.match(await pagina.locator("#iaAssist").innerText(), /Inserir linha/);
    assert.equal(await enviado("assistente.aplicarPlano"), undefined);
  });
  assert.deepEqual(erros, []);
});
