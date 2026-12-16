// Ensaio ponta a ponta sobre uma cópia da execução de referência (pasta privada, fora do repositório). Pulado quando a pasta não existe.
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { join } from 'node:path';
import { cpSync, existsSync, mkdtempSync, mkdirSync, readFileSync, rmSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { spawnSync } from 'node:child_process';
import { pathToFileURL } from 'node:url';
import { AC, AG, AA, RAIZ_AC } from './kit.mjs';

const REFERENCIA = process.env.PMVNI_EXECUCAO_REFERENCIA
  ?? 'C:\\Users\\smend\\AppData\\Local\\EditorRelatoriosPMVNI\\analise-chatgpt\\2C53E09FEC92C4EABF954215\\2026-12-07_153130-chatgpt';
const existe = existsSync(join(REFERENCIA, 'matriz-evidencias.json'));
const lerJson = f => JSON.parse(readFileSync(f, 'utf8').replace(/^\uFEFF/u, ''));
const IGNORAR = new Set(['plugin-da-execucao', 'runtime-plugin', 'monitor-editor']);

// Cópia da execução: só os registros (sem o plugin copiado, sem os .rpmvni já gerados).
function copia(t) {
  const dir = mkdtempSync(join(tmpdir(), 'ensaio-referencia-'));
  t.after(() => rmSync(dir, { recursive: true, force: true }));
  cpSync(REFERENCIA, dir, { recursive: true, filter: src => {
    const nome = src.slice(REFERENCIA.length).replace(/^[\\/]/u, '').split(/[\\/]/u)[0];
    return !IGNORAR.has(nome) && !/\.rpmvni$/iu.test(src);
  } });
  return dir;
}

for (const base of [AC, AG, AA]) test('contexto dos 15 grupos de ' + base.split(/[\\/]/).at(-1), () => {
  for (let n = 1; n <= 15; n++) {
    const r = spawnSync(process.execPath, [join(base, 'scripts', 'contexto-grupo.mjs'), String(n)], { encoding: 'utf8', windowsHide: true, maxBuffer: 1 << 24 });
    assert.equal(r.status, 0, `grupo ${n}: ${r.stderr}`);
    assert.ok(r.stdout.includes('## Prioridades do grupo'), `grupo ${n}`);
  }
});

test('montar_dados_na_copia', { skip: !existe && 'pasta de referência ausente' }, async t => {
  const { montar } = await import(pathToFileURL(join(AC, 'scripts', 'montar-dados.mjs')).href);
  const dir = copia(t);
  const g7 = lerJson(join(dir, 'itens-grupo-07.json'));
  const alvo = g7.itens.find(i => i.situacao !== 'ATENDE');
  alvo.prioridade = 1;
  writeFileSync(join(dir, 'itens-grupo-07.json'), JSON.stringify(g7));
  const r = await montar(dir);
  const dados = lerJson(join(dir, 'dados.json'));
  assert.equal(dados.itens.length, 103);
  assert.equal(r.itens, 103);
  const p = lerJson(join(dir, 'prioridades.json'));
  assert.equal(Object.keys(p).length, 103);
  assert.deepEqual(Object.entries(p).filter(([, v]) => v === 1).map(([k]) => k), [alvo.id]);
  const primeiroPendente = dados.itens.find(i => i.situacao !== 'ATENDE');
  assert.equal(primeiroPendente.id, alvo.id, 'o prioritário abre as pendências');
  for (const i of dados.itens) assert.ok(!('prioridade' in i));
});

test('gerar_rpmvni_na_copia', { skip: !existe && 'pasta de referência ausente' }, async contexto => {
  const { montar } = await import(pathToFileURL(join(AC, 'scripts', 'montar-dados.mjs')).href);
  const dir = copia(contexto);
  await montar(dir);
  const r = spawnSync(process.execPath, [join(AC, 'scripts', 'gerar-rpmvni.mjs'), 'dados.json', 'conferencia.json', 'ensaio.rpmvni'],
    { cwd: dir, encoding: 'utf8', maxBuffer: 1 << 24 });
  assert.equal(r.status, 0, r.stderr || r.stdout);
  assert.ok(existsSync(join(dir, 'ensaio.rpmvni')));
  const extraido = join(dir, 'extraido');
  mkdirSync(extraido);
  // O .rpmvni é um zip; o tar GNU do Git Bash não o abre, o zipfile do Python sim.
  const t = spawnSync('python', ['-I', '-c', 'import zipfile,sys; zipfile.ZipFile(sys.argv[1]).extractall(sys.argv[2])', 'ensaio.rpmvni', 'extraido'],
    { cwd: dir, encoding: 'utf8' });
  assert.equal(t.status, 0, t.stderr);
  const manifesto = lerJson(join(extraido, 'manifesto.json'));
  assert.equal(manifesto.app_versao, 'analise-claude ' + lerJson(join(RAIZ_AC, '.claude-plugin', 'plugin.json')).version);
  const projeto = readFileSync(join(extraido, 'projeto.json'), 'utf8');
  assert.ok(!/prioridade/iu.test(projeto), 'prioridade não entra no .rpmvni');
});

test('lacunas_na_copia', { skip: !existe && 'pasta de referência ausente' }, async t => {
  const { montar } = await import(pathToFileURL(join(AC, 'scripts', 'montar-dados.mjs')).href);
  const r = await montar(copia(t), { soLacunas: true });
  assert.ok(Array.isArray(r.lacunas));
  assert.ok(r.grupos_lidos.length >= 14);
});
