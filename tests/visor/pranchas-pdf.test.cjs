const test = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const vm = require('node:vm');

const pdf = fs.readFileSync(path.join(__dirname, '../../src/Pmvni.App/Recursos/pdf.js'), 'utf8');
const localizar = vm.runInNewContext(
  pdf.slice(pdf.indexOf('const dist ='), pdf.indexOf('const inside =')) +
  pdf.slice(pdf.indexOf('function positioned('), pdf.indexOf('async function step(')) +
  '(words,term,exact) => words.flatMap((_,i)=>[...occurrences(words,i,[normalize(term).replaceAll(" ","")],exact)])');
const texto = (str,x=10) => ({str,width:str.length*10,height:10,transform:[1,0,0,1,x,50]});

test('duas ocorrências na mesma linha têm caixas próprias', () => {
  const hits = localizar([texto('P1 P1 P10')], 'P1', true);
  assert.equal(hits.length, 2);
  assert.ok(hits[0].area[1][0] < hits[1].area[0][0]);
  assert.equal(localizar([texto('P1 P1 P10')], 'P1', false).length, 3);
});

test('busca mantém limites de decimais, espaços, acentos e trechos consecutivos', () => {
  assert.equal(localizar([texto('10,75 m 0,75 m')], '0,75 m', true).length, 1);
  assert.equal(localizar([texto('área A área B')], 'AREA', true).length, 2);
  const hits = localizar([texto('P'), texto('1 P1',20)], 'P1', true);
  assert.equal(hits.length, 2);
  assert.equal(hits[0].area.length, 8);
});

const paginador = path.join(__dirname, '../../web/paginador');
const extrator = require(path.join(paginador,'node_modules/esbuild')).buildSync({
  entryPoints:[path.join(paginador,'src/legislacao/extrator.ts')], bundle:true, write:false, format:'iife'
}).outputFiles[0].text;

async function extrair(caracteres, maxPaginas) {
  const lidas=[], textos=[];
  const fim=Promise.withResolvers();
  const doc = {numPages:3, async getPage(pagina) {
    lidas.push(pagina);
    return {
      cleanup(){}, streamTextContent() {
        return new ReadableStream({start(c){c.enqueue({items:[{str:'Abcdefg'}]});c.close();}});
      },
      async getTextContent(){return {items:[{str:'Abcdefg',transform:[1,0,0,1,0,0],width:50,height:10}]};}
    };
  }};
  let receber;
  const webview={
    postMessage(m){
      if(m.tipo==='textoPagina') textos.push(m.dados.texto);
      if(m.tipo==='extraido') fim.resolve(m.dados);
      if(m.tipo==='erro') fim.reject(new Error(m.dados.mensagem));
    },
    addEventListener(_, fn){ receber=fn; }
  };
  vm.runInNewContext(extrator, {
    document:{addEventListener(){}},window:{chrome:{webview}},setTimeout,clearTimeout,console,
    pdfjsLib:{GlobalWorkerOptions:{},version:'teste',getDocument(){return {promise:Promise.resolve(doc),destroy(){}};}}
  });
  receber({data:{v:1,tipo:'extrair',id:'teste',dados:{url:'documento-sintetico',caracteres,maxPaginas}}});
  return {lidas,textos,resposta:await fim.promise};
}

test('a cota acaba na primeira página e as demais não são lidas', async () => {
  const { lidas, textos, resposta } = await extrair(3, 3);
  assert.deepEqual(lidas,[1]);
  assert.deepEqual(textos,['Abc']);
  assert.equal(resposta.total,3);
  assert.equal(resposta.parcial,true);
});

test('o limite de páginas também interrompe o PDF e a leitura integral continua disponível', async () => {
  assert.deepEqual((await extrair(100, 2)).lidas,[1,2]);
  assert.deepEqual((await extrair()).lidas,[1,2,3]);
});
