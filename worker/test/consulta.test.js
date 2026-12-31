import test from 'node:test';
import assert from 'node:assert/strict';
import {createHmac} from 'node:crypto';
import worker, {RegistroPorCodigo} from '../src/index.js';

const key = '34'.repeat(32);
const id = 'AB'.repeat(16), segundo = 'CD'.repeat(16);
const base = 'https://example.test/';
const a = 'a'.repeat(64), b = 'b'.repeat(64);
const dados = {peticao:'12345/2026',profissional:'Luís Santos',requerente:'Rios & Costa Ltda',
  data:'2026-12-30',aprovador:'Ana Marques'};
const codificar = d => Buffer.from(JSON.stringify(d)).toString('base64');
function ambiente() {
  const kv = new Map();
  kv.put = kv.set;
  const env = {HMAC_SECRET:key,PMVNI_HASHES:kv};
  const registros = new Map(), objetos = new Map();
  env.PMVNI_REGISTROS = {
    idFromName: tag => tag,
    get(tag) {
      if (!objetos.has(tag)) {
        let fila = Promise.resolve();
        const ctx = {
          storage:{
            get: async () => structuredClone(registros.get(tag)),
            put: async (_,v) => { registros.set(tag, structuredClone(v)); }
          },
          blockConcurrencyWhile(acao) {
            const atual = fila.then(acao);
            fila = atual.catch(() => {});
            return atual;
          }
        };
        objetos.set(tag,new RegistroPorCodigo(ctx,env));
      }
      return objetos.get(tag);
    }
  };
  const consulta = (tag=id, init={}) => worker.fetch(new Request(base+tag,init),env);
  function publicar(n, digest, campos=null, tag=id, segredo=key, alterar={}) {
    const payload = campos && codificar(campos);
    const msg = 'registro:'+tag+':'+n+':'+digest+(payload ? ':'+payload : '');
    const proof = createHmac('sha256',segredo).update(msg).digest('hex');
    const headers = {'x-pmvni-count':String(n),'x-pmvni-hash':digest,'x-pmvni-proof':proof};
    if (payload) headers['x-pmvni-dados'] = payload;
    return consulta(tag,{method:'PUT',headers:{...headers,...alterar}});
  }
  return {kv,env,consulta,publicar,registros};
}
const titulo = async r => (await r.text()).match(/<h1[^>]*>([^<]*)<\/h1>/)?.[1];

test('A leitura entrega o resultado do código legado sem solicitar arquivo nem expor o hash',async () => {
  const {consulta,publicar,kv,registros} = ambiente();
  const ausente = await consulta();
  assert.equal(ausente.status,404);
  assert.equal(await titulo(ausente),'Código não verificado');
  assert.equal((await publicar(1,a,null,id,'invalido')).status,403);
  assert.equal(kv.size,0);
  assert.equal((await publicar(1,a)).status,200);
  const primeira = await (await consulta()).text();
  assert.match(primeira,/Código verificado/);
  assert.doesNotMatch(primeira,/coassinatura|Código registrado|duas assinaturas/i);
  assert.match(primeira,/prefers-color-scheme: dark.*data:image\/svg\+xml;base64/);
  assert.equal((await publicar(2,b)).status,200);
  assert.equal((await publicar(2,a)).status,409);
  assert.equal((await publicar(1,a)).status,200);
  const r = await consulta();
  const body = await r.text();
  assert.equal(registros.get(id).final.digest,b);
  assert.equal(kv.size,0);
  assert.match(body,/Código verificado/);
  assert.match(body,/antes da inclusão/);
  assert.ok(!body.includes(a) && !body.includes(b) && !body.includes(key));
  assert.doesNotMatch(body,/drive\.google|googleapis|fetch\(|\/pdf\/|<input|<form|<script/i);
  assert.equal(r.headers.get('cache-control'),'no-store');
  assert.match(r.headers.get('content-security-policy'),/default-src 'none'/);
  assert.match(r.headers.get('x-robots-tag'),/noindex/);
  for (const p of ['pdf/'+id, 'v/'+id, id+'0', 'x'.repeat(32)])
    assert.equal((await consulta(p)).status,404);
  assert.equal((await consulta(id+'?_format=application/validador-iti+json&_secretCode=x')).status,403);
  assert.equal((await consulta(id,{headers:{accept:'application/validador-iti+json'}})).status,403);
  assert.equal((await consulta(id+'?teste=x')).status,400);
  assert.equal((await consulta(id,{method:'DELETE'})).status,405);
  assert.equal((await consulta(id,{method:'PUT',body:'%PDF'})).status,413);
});

test('Cada código serializa os registros concorrentes de pranchas e despachos',async () => {
  for (const [tag,campos] of [[id,dados],['D-'+id,{data:'2026-12-30',emitente:'Ana Marques'}]]) {
    const {publicar,registros} = ambiente();
    const respostas = await Promise.all([publicar(1,a,campos,tag),publicar(1,b,campos,tag)]);
    assert.deepEqual(respostas.map(r => r.status).sort(),[200,409]);
    const digest = await respostas.find(r => r.ok).text();
    const salvo = registros.get(tag);
    assert.equal((salvo.despacho ?? salvo.primeira).digest,digest);
    assert.equal((await publicar(1,digest,campos,tag)).status,200);
  }
  const {publicar} = ambiente();
  const etapas = await Promise.all([publicar(1,a,dados),publicar(2,b,{...dados,peticao:'outra'})]);
  assert.deepEqual(etapas.map(r => r.status).sort(),[200,409]);
});

test('Importa as duas etapas legadas uma vez e impede escrita sem o binding transacional',async () => {
  const {consulta,publicar,kv,env,registros} = ambiente();
  kv.set(id+':1',JSON.stringify({digest:a,dados}));
  kv.set(id+':2',b);
  assert.match(await (await consulta()).text(),/Luís Santos/);
  assert.equal((await publicar(2,a,dados)).status,409);
  assert.equal((await publicar(2,b,dados)).status,200);
  assert.equal(registros.get(id).primeira.digest,a);
  assert.equal(registros.get(id).final.digest,b);
  const tag = 'D-'+id, emissao = {data:'2026-12-28',emitente:'Ana Marques'};
  kv.set(tag+':despacho',JSON.stringify({digest:a,count:'1',dados:emissao}));
  assert.equal((await publicar(1,b,emissao,tag)).status,409);
  assert.equal((await publicar(1,a,emissao,tag)).status,200);
  assert.equal(registros.get(tag).despacho.digest,a);
  assert.match(await (await consulta(tag)).text(),/Ana Marques/);
  delete env.PMVNI_REGISTROS;
  assert.equal((await publicar(2,b,dados)).status,503);
  assert.match(await (await consulta()).text(),/Luís Santos/);
});

test('Cada PDF mantém os cinco dados e o estado do próprio código ao receber coassinatura',async () => {
  const {consulta,publicar} = ambiente();
  assert.equal(await (await publicar(1,a,dados)).text(),a);
  assert.equal(await titulo(await consulta()),'Código verificado');
  assert.equal((await publicar(1,b,{...dados,peticao:'999/2026'},segundo)).status,200);
  assert.equal((await publicar(2,b,dados)).status,200);
  assert.equal((await publicar(1,a,dados)).status,200);
  const body = await (await consulta()).text();
  for (const texto of ['Código verificado','12345/2026','Rios &amp; Costa Ltda','30/12/2026','Luís Santos','Ana Marques'])
    assert.ok(body.includes(texto),texto);
  assert.ok(!body.includes('999/2026'));
  assert.equal(await titulo(await consulta(segundo)),'Código verificado');
  assert.ok(!(await (await consulta(segundo)).text()).includes('12345/2026'));
  assert.equal((await publicar(2,b,{...dados,profissional:'Rui Nunes'})).status,409);
});

test('Dados públicos não podem ser substituídos ou ampliados fora do conjunto autorizado',async () => {
  const {publicar,kv} = ambiente();
  assert.equal((await publicar(1,a,dados,id,key,{'x-pmvni-dados':codificar({...dados,peticao:'88/2026'})})).status,403);
  for (const invalido of [{aprovador:'<img>'},{cpf:'00000000000'},{data:'2026-02-30'},{requerente:'Ana:00000000000'},
    {profissional:'Ana\nSilva'},{peticao:'A'.repeat(81)},{requerente:'X'.repeat(161)}])
    assert.equal((await publicar(1,a,{...dados,...invalido})).status,400);
  assert.equal(kv.size,0);
  assert.equal((await publicar(1,a,dados)).status,200);
  assert.equal((await publicar(2,b,{...dados,aprovador:'Nova Pessoa'})).status,409);
});

test('Erro no serviço nunca vira código inválido e uma amostra jamais passa por emissão',async () => {
  const {consulta,kv,env} = ambiente();
  const demo = '15AD1B2DEF768B58A975290BA113D592';
  kv.set(demo+':2',a);
  assert.equal(await titulo(await consulta(demo)),'Demonstração');
  kv.set(id+':2','ilegível');
  kv.set(id+':1',a);
  assert.equal((await consulta()).status,503);
  kv.get = () => {throw Error('interno');};
  assert.equal(await titulo(await consulta()),'Consulta indisponível');
  delete env.HMAC_SECRET;
  assert.equal((await consulta()).status,503);
  const putSemSegredo = await consulta(id,{method:'PUT'});
  assert.equal(putSemSegredo.status,503);
  assert.match(putSemSegredo.headers.get('content-type') || '', /text\/plain/);
});

test('Despachos têm código, registro e campos próprios, sem fluxo de coassinatura de pranchas',async () => {
  const {consulta,publicar} = ambiente();
  const tag = 'D-'+id, emissao = {data:'2026-12-28',emitente:'João da Silva'};
  assert.equal((await publicar(1,a,dados)).status,200);
  assert.equal((await consulta(tag)).status,404);
  assert.equal((await publicar(2,b,emissao,tag)).status,403);
  assert.equal((await publicar(1,b,dados,tag)).status,400);
  assert.equal((await publicar(1,b,emissao,tag)).status,200);
  assert.equal((await publicar(1,b,emissao,tag)).status,200);
  assert.equal((await publicar(1,a,emissao,tag)).status,409);
  assert.equal((await publicar(1,b,{...emissao,emitente:'Outro Nome'},tag)).status,409);
  const html = await (await consulta(tag)).text();
  for (const trecho of ['<title>Secretaria de Obras e Serviços Públicos | Verificador de autenticidade</title>',
    'Código verificado','Dados do despacho','Data do despacho','28/12/2026','Emitido por','João da Silva','D-ABABABAB'])
      assert.ok(html.includes(trecho),trecho);
  assert.doesNotMatch(html,/coassinatura|Dados da aprovação|Profissional responsável|petição|requerente|<input|<form|<script/i);
  assert.equal(await titulo(await consulta()),'Código verificado');
  assert.equal((await publicar(0,b,emissao,'D-'+segundo)).status,200);
  assert.equal(await titulo(await consulta('D-'+segundo)),'Código verificado');
});

test('Página inicial aceita somente códigos e direciona para o mesmo resultado do QR',async () => {
  const {consulta} = ambiente();
  const home = await consulta('');
  assert.equal(home.status,200);
  assert.match(home.headers.get('content-security-policy'),/form-action 'self'/);
  const html = await home.text();
  assert.ok(html.includes('Verificar código') && !html.includes('type="file"'));
  for (const prefixo of ['', 'D-']) {
    const resposta = await consulta('consultar?codigo='+prefixo+id.toLowerCase().match(/.{8}/g).join('+'));
    assert.equal(resposta.status,303);
    assert.equal(resposta.headers.get('location'),'/'+prefixo+id);
  }
  assert.equal((await consulta('consultar?codigo=teste')).status,400);
});
