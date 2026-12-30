import test from 'node:test';
import assert from 'node:assert/strict';
import {createHmac} from 'node:crypto';
import worker from '../src/index.js';

const key = '34'.repeat(32);
const id = 'AB'.repeat(16);
const url = 'https://example.test/'+id;
const dados = new Map();
const env = {HMAC_SECRET:key, PMVNI_HASHES:dados};
dados.put = dados.set;
const consulta = (endereco=url, init={}) => worker.fetch(new Request(endereco,init),env);
function publicar(n, digest, segredo=key) {
  const proof = createHmac('sha256',segredo).update('registro:'+id+':'+n+':'+digest).digest('hex');
  return consulta(url,{method:'PUT',headers:{'x-pmvni-count':String(n),'x-pmvni-hash':digest,'x-pmvni-proof':proof}});
}
test('Apenas a via vigente, sem entrega de arquivo ou rebaixamento por repetição', async () => {
  const a = 'a'.repeat(64), b = 'b'.repeat(64);
  assert.equal((await consulta()).status,404);
  assert.equal((await publicar(1,a,'invalido')).status,403);
  assert.equal(dados.size,0);
  assert.equal((await publicar(1,a)).status,200);
  assert.match(await (await consulta()).text(),/coassinatura pendente/);
  assert.equal((await publicar(2,b)).status,200);
  assert.equal((await publicar(2,a)).status,409);
  assert.equal((await publicar(1,a)).status,200);
  const r = await consulta();
  const body=await r.text();
  assert.ok(body.includes(b) && !body.includes(a));
  assert.doesNotMatch(body,/drive\.google|googleapis|fetch\(|\/pdf\//);
  assert.equal(r.headers.get('cache-control'),'no-store');
  assert.match(r.headers.get('content-security-policy'),/default-src 'none'/);
  for (const p of ['/', '/pdf/'+id, '/v/'+id, '/'+id+'0'])
    assert.equal((await consulta('https://example.test'+p)).status,404);
  assert.equal((await consulta(url+'?_format=application/validador-iti+json&_secretCode=x')).status,403);
  assert.equal((await consulta(url,{headers:{accept:'application/validador-iti+json'}})).status,403);
  assert.equal((await consulta(url,{method:'DELETE'})).status,405);
});
import {runInNewContext} from 'node:vm';
import {createHash} from 'node:crypto';

test('A comparação local identifica a troca de um byte e limpa a resposta ao cancelar', async () => {
  const pdf = new TextEncoder().encode('%PDF-1.7\nTeste\n%%EOF');
  const hash = createHash('sha256').update(pdf).digest('hex');
  const local = new Map([[id+':1',hash]]);
  const html = await (await worker.fetch(new Request(url), {...env,PMVNI_HASHES:local})).text();
  const script = html.match(/<script nonce="[^"]+">([\s\S]*?)<\/script>/)[1];
  const input={files:[new Blob([pdf])]}, output={removeAttribute(){},toggleAttribute(){}};
  runInNewContext(script,{crypto,document:{querySelector:s=>s==='input'?input:output}});
  await input.onchange();
  assert.match(output.textContent,/idêntico/);
  pdf[11]^=1;
  input.files=[new Blob([pdf])];
  await input.onchange();
  assert.match(output.textContent,/diferente/);
  input.files=[];
  await input.onchange();
  assert.equal(output.textContent,'');
});
