import { test } from 'node:test';
import assert from 'node:assert/strict';
import { join } from 'node:path';
import { mkdtempSync, writeFileSync, readFileSync, existsSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { spawnSync } from 'node:child_process';
import { pathToFileURL } from 'node:url';
import { AC } from './kit.mjs';

const script = join(AC, 'scripts', 'matriz.mjs');
const { aplicar, atualizar } = await import(pathToFileURL(script).href);

const SHA = 'a'.repeat(64);
const fonte = { arquivo: 'p.pdf', sha256: SHA, pagina: 1, local: 'quadro' };
const ev = (valor, extra = {}) => ({ significado: 'teste', tipo: 'medido', valor, unidade: 'm', fonte, ...extra });
const nova = () => ({ grupos: [], evidencias: {}, atribuicoes: {} });
const lote = (grupo, evidencias) => ({ acao: 'registrar_lote', grupo, evidencias });

test('lote_grava_varios', () => {
  const m = nova();
  const r = aplicar(m, lote(5, { afast_frente: ev(3), afast_fundos: ev(2), afast_lat_dir: ev(1.5) }));
  assert.equal(r.acao, 'lote');
  assert.equal(r.grupo, 5);
  assert.deepEqual(Object.values(r.resultados).map(x => x.acao), ['registrada', 'registrada', 'registrada']);
  assert.equal(Object.keys(m.evidencias).length, 3);
  assert.equal(m.evidencias.afast_frente.grupo, 5);
  assert.equal(m.evidencias.afast_frente.valor, 3);
});

test('lote_nao_sobrescreve', () => {
  const m = nova();
  m.evidencias.afast_frente = { ...ev(9), grupo: 1 };
  const r = aplicar(m, lote(5, { afast_frente: ev(3) }));
  assert.equal(r.resultados.afast_frente.acao, 'reaproveitada');
  assert.equal(m.evidencias.afast_frente.valor, 9);
  assert.equal(m.evidencias.afast_frente.grupo, 1);
});

test('lote_respeita_reserva_alheia', () => {
  const m = nova();
  m.atribuicoes.x = { grupo: 7, chave: 'k' };
  const r = aplicar(m, lote(5, { x: ev(1), y: ev(2) }));
  assert.equal(r.resultados.x.acao, 'em_leitura');
  assert.equal(r.resultados.y.acao, 'registrada');
  assert.ok(!('x' in m.evidencias));
  assert.deepEqual(m.atribuicoes.x, { grupo: 7, chave: 'k' });
});

test('lote_recusa_sem_parar', () => {
  const m = nova();
  const r = aplicar(m, lote(5, { 'Inválido': ev(1), sem_fonte: { significado: 's', tipo: 'medido', valor: 1 }, ok: ev(2) }));
  assert.equal(r.resultados['Inválido'].acao, 'recusada');
  assert.match(r.resultados['Inválido'].erro, /inválido/i);
  assert.equal(r.resultados.sem_fonte.acao, 'recusada');
  assert.match(r.resultados.sem_fonte.erro, /fonte/i);
  assert.equal(r.resultados.ok.acao, 'registrada');
  assert.deepEqual(Object.keys(m.evidencias), ['ok']);
});

test('lote_consome_reserva_propria', () => {
  const m = nova();
  m.atribuicoes.y = { grupo: 5, chave: 'k' };
  const r = aplicar(m, lote(5, { y: ev(1) }));
  assert.equal(r.resultados.y.acao, 'registrada');
  assert.ok(!('y' in m.atribuicoes));
});

test('lote_ponta_a_ponta', async () => {
  const dir = mkdtempSync(join(tmpdir(), 'matriz-lote-'));
  writeFileSync(join(dir, 'id-execucao.txt'), 'exec-teste');
  const f = join(dir, 'matriz-evidencias.json');
  const r = await atualizar(f, m => aplicar(m, lote(5, { a: ev(1), b: ev(2) })));
  assert.equal(r.resultados.a.acao, 'registrada');
  assert.ok(existsSync(f));
  const gravado = JSON.parse(readFileSync(f, 'utf8'));
  assert.equal(gravado.id_execucao, 'exec-teste');
  assert.deepEqual(Object.keys(gravado.evidencias).sort(), ['a', 'b']);
  const res = spawnSync(process.execPath, [script, '--resumo'], { cwd: dir, encoding: 'utf8' });
  assert.equal(res.status, 0, res.stderr);
  assert.deepEqual(Object.keys(JSON.parse(res.stdout).evidencias).sort(), ['a', 'b']);
});

test('acoes_antigas_intactas', () => {
  const m = nova();
  const r1 = aplicar(m, { acao: 'reservar', id: 'z', grupo: 3 });
  assert.equal(r1.acao, 'extrair');
  const r2 = aplicar(m, { acao: 'registrar', id: 'z', grupo: 3, chave: r1.chave, evidencia: ev(4) });
  assert.equal(r2.acao, 'registrada');
  assert.equal(aplicar(m, { acao: 'reservar', id: 'z', grupo: 6 }).acao, 'reaproveitada');
  assert.throws(() => aplicar(m, { acao: 'registrar', id: 'z', grupo: 3, chave: 'x', evidencia: ev(1) }), /Reserva expirada/);
  assert.throws(() => aplicar(m, { acao: 'inexistente', id: 'z', grupo: 3 }), /Ação desconhecida/);
});
