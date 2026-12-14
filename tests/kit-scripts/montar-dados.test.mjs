import { test } from 'node:test';
import assert from 'node:assert/strict';
import { join } from 'node:path';
import { mkdtempSync, writeFileSync, readFileSync, existsSync, readdirSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { pathToFileURL } from 'node:url';
import { AC } from './kit.mjs';
import { modulo, pastaTeste, provedores } from './lacunas-apoio.mjs';

const { montar } = await import(pathToFileURL(join(AC, 'scripts', 'montar-dados.mjs')).href);

const item = (id, secao, situacao, extra = {}) => ({
  id, secao, situacao, titulo: `Título ${id}`, verificacao: `Verificação ${id}`, providencia: 'Providência.', base_legal: 'LC 70', referencia: 'Prancha 1', ...extra,
});
const gravar = (dir, nome, obj) => writeFileSync(join(dir, nome), JSON.stringify(obj));
const lerJson = f => JSON.parse(readFileSync(f, 'utf8'));

for (const provedor of provedores) {
  const plugin = 'analise-' + provedor;
  test(plugin + ' identifica a conferência sem atestar a auditoria e preserva a retomada da mesma execução', async t => {
    const { montar } = await modulo(plugin, 'montar-dados');
    const dir = pastaTeste(t);
    writeFileSync(join(dir, 'id-execucao.txt'), 'atual\n');
    gravar(dir, 'itens-grupo-06.json', { grupo: 6, id_execucao: 'atual', itens: [item('A', 9, 'ATENDE')] });
    const caminho = join(dir, 'conferencia.json');
    await montar(dir);
    const conf = lerJson(caminho);
    assert.equal(conf.id_execucao, 'atual');
    assert.equal(conf.itens[0].auditado, false);
    assert.equal(conf.auditoria, undefined);
    assert.equal(conf.revisao_integral, undefined);
    delete conf.id_execucao;
    conf.auditoria = { id_execucao: 'atual', situacao: 'reaberta' };
    conf.itens[0].auditado = true;
    gravar(dir, 'conferencia.json', conf);
    await montar(dir);
    assert.deepEqual(lerJson(caminho), { ...conf, id_execucao: 'atual' });
  });

  test(plugin + ' isola conferências de outra execução, inclusive sem identificador na raiz', async t => {
    const { montar } = await modulo(plugin, 'montar-dados');
    const dir = pastaTeste(t);
    writeFileSync(join(dir, 'id-execucao.txt'), 'atual');
    gravar(dir, 'itens-grupo-06.json', { grupo: 6, id_execucao: 'atual', itens: [item('A', 9, 'ATENDE')] });
    const caminho = join(dir, 'conferencia.json');
    const anteriores = [];
    for (const controle of [{ id_execucao: 'outra' }, { auditoria: { id_execucao: 'outra' } },
      { id_execucao: 'atual', grupos: [{ id_execucao: 'outra' }] }]) {
      const antigo = JSON.stringify({ ...controle, itens: [{ id: 'A', auditado: true, evidencia: 'Antiga' }] }, null, 2);
      writeFileSync(caminho, antigo);
      anteriores.push(antigo);
      const r = await montar(dir);
      const conf = lerJson(caminho);
      assert.ok(r.informes.some(m => m.includes('outra execução')));
      assert.equal(conf.id_execucao, 'atual');
      assert.equal(conf.auditoria, undefined);
      assert.equal(conf.grupos, undefined);
      assert.equal(conf.itens[0].auditado, false);
      assert.equal(conf.itens[0].evidencia, 'Prancha 1');
    }
    await montar(dir);
    const preservadas = readdirSync(dir).filter(n => n.startsWith('conferencia.json.outra-execucao-'));
    assert.deepEqual(preservadas.map(n => readFileSync(join(dir, n), 'utf8')).sort(), anteriores.sort());
  });
}

test('montagem manual não inventa identificador de execução', async t => {
  const dir = pastaTeste(t);
  await montar(dir);
  assert.equal(lerJson(join(dir, 'conferencia.json')).id_execucao, undefined);
});

// Pasta de execução de ensaio: grupos 6, 7 e 15 com itens; grupo-06/07.json com lacunas; sem dados-base.json.
function pasta({ consolidar = false, intruso = false } = {}) {
  const dir = mkdtempSync(join(tmpdir(), 'montar-dados-'));
  writeFileSync(join(dir, 'id-execucao.txt'), 'exec-1');
  gravar(dir, 'itens-grupo-06.json', { grupo: 6, id_execucao: 'exec-1', itens: [
    item('A', 9, 'ATENDE', { prioridade: 2 }),
    item('C', 9, 'NAO_ATENDE', { prioridade: 2, verificacao: 'Ver também [[OF-AFAST]].' }),
    ...(intruso ? [item('OF-AFAST', 9, 'NAO_COMPROVADO')] : []),
  ] });
  gravar(dir, 'itens-grupo-07.json', { grupo: 7, id_execucao: 'exec-1', itens: [
    item('B', 10, 'NAO_ATENDE', { prioridade: 1 }),
    item('D', 10, 'ATENDE', { prioridade: 1 }),
    item('OF-AFAST', 10, 'NAO_ATENDE', { prioridade: 1 }),
    item('E', 11, 'NAO_COMPROVADO'),
  ] });
  gravar(dir, 'itens-grupo-15.json', { grupo: 15, id_execucao: 'exec-1', itens: consolidar ? [item('B', 10, 'NAO_ATENDE', { prioridade: 2, titulo: 'B reunido' })] : [],
    ...(consolidar ? { consolidar: [{ manter: 'B', incorporar: ['C'], motivo: 'mesmo assunto' }] } : {}) });
  gravar(dir, 'grupo-06.json', { id: 6, id_execucao: 'exec-1', auditoria: 'conferida', secoes: [
    { numero: 8, estado: 'ANALISADO', evidencia: 'x', lacunas: ['Escala gráfica ausente'] },
    { numero: 9, estado: 'ANALISADO', evidencia: 'x', lacunas: ['Padrão de energia'] }] });
  gravar(dir, 'grupo-07.json', { id: 7, id_execucao: 'exec-1', auditoria: 'conferida', secoes: [
    { numero: 10, estado: 'ANALISADO', evidencia: 'x', lacunas: ['escala grafica  ausente'] },
    { numero: 11, estado: 'ANALISADO', evidencia: 'x' }] });
  gravar(dir, 'grupo-03.json', { id: 3, id_execucao: 'outra', secoes: [{ numero: 4, estado: 'ANALISADO', evidencia: 'x', lacunas: ['De outra execução'] }] });
  return dir;
}

test('ordem_por_prioridade', async () => {
  const dir = pasta();
  await montar(dir);
  const ids = lerJson(join(dir, 'dados.json')).itens.map(i => i.id);
  // ATENDE primeiro (D p1 antes de A p2); depois pendências: prioridade 1 (B, OF-AFAST por seção/ordem), depois p2 (C, E).
  assert.deepEqual(ids, ['D', 'A', 'B', 'OF-AFAST', 'C', 'E']);
});

test('campo_nao_publicado', async () => {
  const dir = pasta();
  await montar(dir);
  for (const i of lerJson(join(dir, 'dados.json')).itens) assert.ok(!('prioridade' in i), i.id);
});

test('prioridades_json', async () => {
  const dir = pasta();
  const r = await montar(dir);
  const p = lerJson(join(dir, 'prioridades.json'));
  assert.deepEqual(p, { D: 1, A: 2, B: 1, 'OF-AFAST': 1, C: 2, E: 2 });
  assert.deepEqual(r.prioridades, { 1: 3, 2: 3 });
});

test('nao_dono_renomeado', async () => {
  const dir = pasta({ intruso: true });
  const r = await montar(dir);
  const itens = lerJson(join(dir, 'dados.json')).itens;
  const dono = itens.find(i => i.id === 'OF-AFAST');
  assert.ok(dono && dono.titulo === 'Título OF-AFAST' && dono.situacao === 'NAO_ATENDE', 'o item do dono (grupo 7) fica com o id');
  assert.ok(itens.some(i => i.id === 'OF-AFAST-G06'), 'intruso renomeado');
  assert.ok(r.informes.some(m => /repetido/u.test(m)));
});

test('referencia_resolve_para_dono', async () => {
  const dir = pasta();
  await montar(dir);
  const itens = lerJson(join(dir, 'dados.json')).itens;
  const n = String(itens.findIndex(i => i.id === 'OF-AFAST') + 1).padStart(2, '0');
  assert.equal(itens.find(i => i.id === 'C').verificacao, `Ver também item ${n}.`);
});

test('mais de uma repetição conserva um ID distinto para cada achado e prioridade', async () => {
  const dir = pasta({ intruso: true });
  const caminho = join(dir, 'itens-grupo-06.json');
  const grupo = lerJson(caminho);
  grupo.itens.push(item('OF-AFAST', 9, 'ATENDE'), item('OF-AFAST', 9, 'NAO_COMPROVADO', { prioridade: 1 }));
  gravar(dir, 'itens-grupo-06.json', grupo);
  await montar(dir);
  const itens = lerJson(join(dir, 'dados.json')).itens;
  assert.equal(new Set(itens.map(i => i.id)).size, itens.length);
  assert.equal(Object.keys(lerJson(join(dir, 'prioridades.json'))).length, itens.length);
  assert.equal(itens.find(i => i.id === 'OF-AFAST').situacao, 'NAO_ATENDE');
});

test('prioridades_apos_consolidacao', async () => {
  const dir = pasta({ consolidar: true });
  await montar(dir);
  const p = lerJson(join(dir, 'prioridades.json'));
  assert.ok(!('C' in p), 'incorporado não aparece');
  assert.equal(p.B, 2, 'prioridade do registro mesclado pelo grupo 15');
  assert.equal(lerJson(join(dir, 'dados.json')).itens.find(i => i.id === 'B').titulo, 'B reunido');
});

test('lacunas_agrega_sem_duplicatas', async () => {
  const dir = pasta();
  const r = await montar(dir, { soLacunas: true });
  assert.deepEqual(r.grupos_lidos, [6, 7]);
  assert.equal(r.lacunas.length, 2);
  const escala = r.lacunas.find(l => /escala/iu.test(l.texto));
  assert.equal(escala.texto, 'Escala gráfica ausente');
  assert.deepEqual(escala.grupos, [6, 7]);
  assert.deepEqual(escala.secoes, [8, 10]);
  assert.deepEqual(r.lacunas.find(l => /energia/iu.test(l.texto)).grupos, [6]);
});

test('lacunas_nao_grava', async () => {
  const dir = pasta();
  await montar(dir, { soLacunas: true });
  assert.ok(!existsSync(join(dir, 'dados.json')));
  assert.ok(!existsSync(join(dir, 'prioridades.json')));
});
