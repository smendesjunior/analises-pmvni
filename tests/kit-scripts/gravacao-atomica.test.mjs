import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync, readdirSync } from 'node:fs';
import fs from 'node:fs/promises';
import { spawnSync } from 'node:child_process';
import { syncBuiltinESMExports } from 'node:module';
import { join } from 'node:path';
import { pathToFileURL } from 'node:url';
import { cli, gravar, modulo, pastaTeste, provedores, script } from './lacunas-apoio.mjs';

const ler = nome => JSON.parse(readFileSync(nome, 'utf8'));
const temporarios = pasta => readdirSync(pasta).filter(f => f.endsWith('.tmp'));
const erro = code => Object.assign(new Error(code), { code });
const transitorio = process.platform === 'win32' ? 'EPERM' : 'EINTR';

// O processo de teste injeta a falha no rename real. Nunca se altera o plugin.
function simular(t, acao) {
  const original = fs.rename;
  fs.rename = (...args) => acao(original, ...args);
  syncBuiltinESMExports();
  t.after(() => { fs.rename = original; syncBuiltinESMExports(); });
}

for (const provedor of provedores) {
  const plugin = 'analise-' + provedor;
  test(plugin + ' repete somente a troca dos mesmos temporários e mantém a trava da matriz', t => {
    const p = pastaTeste(t);
    const sessao = 'sessao-ficticia';
    gravar(join(p, 'id-execucao.txt'), 'ensaio');
    gravar(join(p, 'grupo-04.json'), { id: 4, id_execucao: 'ensaio', secoes: [], auditoria: 'pendente' });
    gravar(join(p, 'matriz-evidencias.json'), { id_execucao: 'ensaio', grupos: [], evidencias: {}, atribuicoes: {} });
    const auxiliar = join(p, 'falha-ficticia.mjs');
    gravar(auxiliar, [
      "import fs from 'node:fs/promises';",
      "import { appendFileSync, readFileSync } from 'node:fs';",
      "import { basename } from 'node:path';",
      "import { syncBuiltinESMExports } from 'node:module';",
      "import { DatabaseSync } from 'node:sqlite';",
      "import assert from 'node:assert/strict';",
      "const original=fs.rename, tentativas=new Map();",
      "fs.rename=async (origem,destino)=>{",
      " const nome=basename(destino), n=tentativas.get(nome)??0;",
      " tentativas.set(nome,n+1);",
      " const dados=JSON.parse(readFileSync(origem,'utf8'));",
      " assert.equal(dados.id_execucao,'ensaio');",
      " if(nome.startsWith('matriz-')) {",
      "  const db=new DatabaseSync('.matriz-lock.sqlite');",
      "  try { db.exec('PRAGMA busy_timeout=0'); assert.throws(()=>db.exec('BEGIN IMMEDIATE'),/locked/); }",
      "  finally { db.close(); }",
      " }",
      " appendFileSync('tentativas.jsonl',JSON.stringify({origem,nome})+'\\n');",
      " if(!n) {",
      "  const code=process.platform!=='win32'?'EINTR':nome.startsWith('grupo-')?'EPERM':nome.endsWith('.anterior')?'EACCES':'EBUSY';",
      "  throw Object.assign(new Error(code),{code});",
      " }",
      " return original(origem,destino);",
      "}; syncBuiltinESMExports();"
    ].join('\n'));
    const env = { CODEX_HOME:join(p,'codex'), CLAUDE_CONFIG_DIR:join(p,'claude'),
      NODE_OPTIONS:'--import=' + pathToFileURL(auxiliar).href };
    const r = cli(plugin, 'gerar-rpmvni', ['--registrar-grupo','grupo-04.json','matriz-evidencias.json',sessao],p,{env});
    assert.equal(r.grupo,4);
    const trocas = readFileSync(join(p,'tentativas.jsonl'),'utf8').trim().split('\n').map(s=>JSON.parse(s));
    for (const nome of ['grupo-04.json','matriz-evidencias.json','matriz-evidencias.json.anterior']) {
      const correspondentes = trocas.filter(troca=>troca.nome===nome);
      assert.equal(correspondentes.length,2);
      assert.equal(correspondentes[0].origem,correspondentes[1].origem);
      const dados = ler(join(p,nome));
      assert.equal(dados.id_execucao,'ensaio');
      const grupo = dados.grupos ? dados.grupos[0] : dados;
      assert.equal(grupo.sessao_agente,sessao);
      if (dados.grupos) assert.equal(grupo.revisao_registro,1);
    }
    assert.deepEqual(temporarios(p),[]);
  });
}

test('falha final preserva erro e destino, limpa só o temporário e libera a trava SQLite', async t => {
  const p = pastaTeste(t), f = join(p,'matriz-evidencias.json');
  const antes = '{"grupos":[],"id_execucao":"ensaio"}';
  gravar(f,antes);
  const { atualizar } = await modulo('analise-chatgpt','matriz');
  const falha = erro(transitorio);
  let tentativas=0, mutacoes=0, bloqueado=true;
  simular(t, async (renomear,de,para) => {
    if (!bloqueado) return renomear(de,para);
    assert.equal(para,f);
    assert.equal(readFileSync(f,'utf8'),antes);
    tentativas++;
    throw falha;
  });
  await assert.rejects(atualizar(f, m=>{mutacoes++;m.grupos.push({id:4});}), e=>e===falha);
  assert.equal(mutacoes,1);assert.equal(tentativas,6);
  assert.equal(readFileSync(f,'utf8'),antes);
  assert.deepEqual(temporarios(p),[]);
  bloqueado=false;
  await atualizar(f,m=>m.grupos.push({id:5}));
  assert.deepEqual(ler(f).grupos,[{id:5}]);
});

test('erro permanente não é repetido nem contornado com exclusão do arquivo', async t => {
  const p=pastaTeste(t), f=join(p,'auditoria-final.json');
  gravar(f,{id_execucao:'ensaio'});
  const { anotarSessao } = await modulo('analise-chatgpt','gerar-rpmvni');
  let n=0;
  const falha=erro('EXDEV');
  simular(t,async ()=>{n++;throw falha;});
  await assert.rejects(anotarSessao(f,'sessao'),e=>e===falha);
  assert.equal(n,1);
  assert.deepEqual(ler(f),{id_execucao:'ensaio'});
  assert.deepEqual(temporarios(p),[]);
});

test('EINTR admite nova tentativa, mas o cancelamento interrompe a espera sem alterar o destino', async t => {
  const p=pastaTeste(t), f=join(p,'saida.rpmvni');
  gravar(f,'anterior');
  const { gravarAtomico } = await modulo('analise-chatgpt','matriz');
  const cancelar = new AbortController();
  let n=0;
  simular(t,async (renomear,de,para)=>{
    if (++n===2) return renomear(de,para);
    if (n===3) setImmediate(()=>cancelar.abort());
    throw erro('EINTR');
  });
  await gravarAtomico(f,Buffer.from('completa'));
  assert.equal(n,2);
  await assert.rejects(gravarAtomico(f,Buffer.from('interrompida'),cancelar.signal),{name:'AbortError'});
  assert.equal(n,3);
  await assert.rejects(gravarAtomico(f,Buffer.from('cancelada'),cancelar.signal),{name:'AbortError'});
  assert.equal(n,3);
  assert.equal(readFileSync(f,'utf8'),'completa');
  assert.deepEqual(temporarios(p),[]);
});

test('uma substituição concorrente durante a espera preserva o registro mais recente', async t => {
  const p=pastaTeste(t), f=join(p,'grupo-04.json');
  gravar(f,{id_execucao:'primeira'});
  const { anotarSessao } = await modulo('analise-chatgpt','gerar-rpmvni');
  const falha=erro(transitorio);
  let n=0;
  simular(t,async (renomear,de,para)=>{
    if (++n===1) {
      const novo=join(p,'outro.json');
      gravar(novo,{id_execucao:'segunda',sessao_agente:'outra'});
      await renomear(novo,f);
      throw falha;
    }
    return renomear(de,para);
  });
  await assert.rejects(anotarSessao(f,'antiga'),e=>e===falha);
  assert.equal(n,1);
  assert.deepEqual(ler(f),{id_execucao:'segunda',sessao_agente:'outra'});
  assert.deepEqual(temporarios(p),[]);
});

test('interrupção abrupta antes da troca não publica o temporário nem impede a próxima gravação', t => {
  const p=pastaTeste(t), f=join(p,'matriz-evidencias.json'), auxiliar=join(p,'interrupcao.mjs');
  const antes={grupos:[],id_execucao:'ensaio',evidencias:{},atribuicoes:{}};
  gravar(f,antes);
  gravar(join(p,'id-execucao.txt'),'ensaio');
  gravar(auxiliar,[
    "import fs from 'node:fs/promises';",
    "import { syncBuiltinESMExports } from 'node:module';",
    "fs.rename=async ()=>process.exit(73);",
    "syncBuiltinESMExports();"
  ].join('\n'));
  const reservar=id=>JSON.stringify({acao:'reservar',id,grupo:4});
  const r=spawnSync(process.execPath,['--import',pathToFileURL(auxiliar).href,
    script('analise-chatgpt','matriz'),reservar('primeira')],{cwd:p,windowsHide:true,encoding:'utf8',timeout:10000});
  assert.ifError(r.error);assert.equal(r.status,73,r.stderr);
  assert.deepEqual(ler(f),antes);
  // Uma interrupção do processo pode deixar um temporário. Ele nunca entra na recuperação.
  const tmp=temporarios(p);
  assert.equal(tmp.length,1);
  assert.ok(ler(join(p,tmp[0])).atribuicoes.primeira);
  cli('analise-chatgpt','matriz',[reservar('segunda')],p);
  assert.deepEqual(Object.keys(ler(f).atribuicoes),['segunda']);
  assert.equal(ler(f).id_execucao,'ensaio');
  assert.deepEqual(temporarios(p),tmp);
});

test('montar-dados repete EPERM transitório e preserva conferencia.json íntegro em falha persistente', async t => {
  const p = pastaTeste(t);
  gravar(join(p, 'id-execucao.txt'), 'ensaio');
  gravar(join(p, 'itens-grupo-01.json'), {
    grupo: 1,
    id_execucao: 'ensaio',
    itens: [{ id: 'G01-01', secao: 1, titulo: 'Item fictício', verificacao: 'Verificação', providencia: 'Providência',
      base_legal: 'Norma', referencia: 'Peça 1', situacao: 'ATENDE' }],
  });
  const conf = join(p, 'conferencia.json');
  const originalConf = { id_execucao: 'ensaio', itens: [{ id: 'ANTIGO', grupo: 1, secao: 1, auditado: true }] };
  gravar(conf, originalConf);
  const { montar } = await modulo('analise-chatgpt', 'montar-dados');
  const falha = erro(transitorio);
  let tentativas = 0;
  simular(t, async (renomear, de, para) => {
    if (para === conf && ++tentativas === 1) throw falha;
    return renomear(de, para);
  });
  const r = await montar(p);
  assert.equal(r.itens, 1);
  assert.equal(tentativas, 2);
  assert.equal(ler(conf).itens[0].id, 'G01-01');
  assert.deepEqual(temporarios(p), []);

  const salvoAntes = readFileSync(conf, 'utf8');
  tentativas = 0;
  simular(t, async (renomear, de, para) => {
    if (para === conf) { tentativas++; throw falha; }
    return renomear(de, para);
  });
  await assert.rejects(montar(p), e => e === falha);
  assert.equal(tentativas, 6);
  assert.equal(readFileSync(conf, 'utf8'), salvoAntes);
  assert.deepEqual(temporarios(p), []);
});
