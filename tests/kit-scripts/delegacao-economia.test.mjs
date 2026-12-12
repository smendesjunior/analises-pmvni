import test from 'node:test';
import assert from 'node:assert/strict';
import { spawnSync } from 'node:child_process';
import { join } from 'node:path';
import { pathToFileURL } from 'node:url';
import { AA, lerJson, lerTexto } from './kit.mjs';
import { gravar, pastaTeste, script } from './lacunas-apoio.mjs';

// O interceptador troca o agy pelo Node do teste. Nem o executável instalado nem a conta são acessados.
function simular(t, { grupos = '1', sucesso = false, diagnostico = '', pedido } = {}) {
  const cwd = pastaTeste(t), falso = join(cwd, 'simular-agy.mjs');
  gravar(falso, [
    "import cp from 'node:child_process';",
    "import { syncBuiltinESMExports } from 'node:module';",
    "const iniciar = cp.spawn;",
    "cp.spawn = (_, args, opcoes) => iniciar(process.execPath, ['agy-falso.cjs', ...args], opcoes);",
    "syncBuiltinESMExports();",
    "const esperar = globalThis.setTimeout;",
    "globalThis.setTimeout = (fn, ms, ...args) => esperar(fn, ms === 20000 ? 0 : ms, ...args);",
  ].join('\n'));
  gravar(join(cwd, 'agy-falso.cjs'), [
    "const fs = require('node:fs');",
    "const pedido = JSON.parse(fs.readFileSync(0, 'utf8')).message.content;",
    "fs.appendFileSync('chamadas.jsonl', JSON.stringify(pedido) + '\\n');",
    "const model = process.argv[process.argv.indexOf('--model') + 1];",
    "console.log(JSON.stringify({event:'init',conversation_id:require('node:crypto').randomUUID(),init:{model,cwd:process.cwd()}}));",
    "console.error(process.env.DIAGNOSTICO);",
    "const result = process.env.SUCESSO === '1' ? {status:'SUCCESS',response:'ok'} : {status:'ERROR',error:'falha geral'};",
    "console.log(JSON.stringify({event:'result',result}));",
  ].join('\n'));
  const args = ['--import', pathToFileURL(falso).href, script('analise-antigravity', 'delegar'), 'grupo', grupos, '--paralelo', '1'];
  if (pedido) {
    gravar(join(cwd, 'pedido.md'), pedido);
    args.push('--pedido', 'pedido.md');
  }
  const r = spawnSync(process.execPath, args, {
    cwd, windowsHide: true, encoding: 'utf8', timeout: 10000,
    env: { ...process.env, PMVNI_AGY: process.execPath, DIAGNOSTICO: diagnostico, SUCESSO: sucesso ? '1' : '0' },
  });
  assert.ifError(r.error);
  const linhas = s => s.trim().split('\n').map(l => JSON.parse(l));
  return { codigo: r.status, resultados: linhas(r.stdout), chamadas: linhas(lerTexto(join(cwd, 'chamadas.jsonl'))) };
}

test('Antigravity devolve uma falha ao coordenador sem repetir o pedido nem bloquear os outros grupos', t => {
  const r = simular(t, { grupos: '1,2' });
  assert.equal(r.codigo, 1);
  assert.equal(r.chamadas.length, 2);
  assert.deepEqual(r.resultados.map(x => [x.alvo, x.situacao]), [['grupo-01', 'falhou'], ['grupo-02', 'falhou']]);
});

test('Antigravity reconhece 429 no stderr mesmo com erro genérico no resultado e interrompe a fila', t => {
  const r = simular(t, { grupos: '1,2', diagnostico: 'HTTP 429 Too Many Requests' });
  assert.equal(r.codigo, 2);
  assert.equal(r.chamadas.length, 1);
  assert.equal(r.resultados[0].situacao, 'cota_esgotada');
});

test('Antigravity preserva o pedido dirigido e o perfil do plano em uma sessão bem-sucedida', t => {
  const pedido = 'Completar somente o item indicado pelo coordenador.';
  const r = simular(t, { pedido, sucesso: true, diagnostico: 'HTTP 429 recuperado' });
  assert.equal(r.codigo, 0);
  assert.equal(r.chamadas.length, 1);
  assert.ok(r.chamadas[0].includes(pedido));
  const plano = lerJson(join(AA, 'references', 'grupos.json')).find(g => g.id === 1);
  const [res] = r.resultados;
  assert.equal(res.situacao, 'concluido');
  assert.equal(res.modelo, plano.modelo);
  assert.equal(res.esforco, plano.esforco);
});
