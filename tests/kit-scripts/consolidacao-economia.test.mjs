import test from 'node:test';
import assert from 'node:assert/strict';
import { join } from 'node:path';
import { gravar, modulo, pastaTeste, provedores } from './lacunas-apoio.mjs';
import { lerJson } from './kit.mjs';

async function montarCaso(t, provedor, consolidar) {
  const pasta = pastaTeste(t);
  const { montar } = await modulo('analise-' + provedor, 'montar-dados');
  const itens = ['A', 'B', 'C', 'D'].map(id => ({
    id, secao: 9, titulo: 'Verificação ' + id, situacao: 'NAO_ATENDE', prioridade: id === 'A' ? 1 : 2,
    verificacao: id === 'C' ? 'Ver [[A]], [[item:B]] e [[itens:A,B,D]].' : 'Medida na planta.',
    providencia: 'Adequar.', referencia: 'Prancha 1', base_legal: 'Norma de teste'
  }));
  gravar(join(pasta, 'itens-grupo-06.json'), { grupo: 6, itens });
  gravar(join(pasta, 'itens-grupo-15.json'), { grupo: 15, consolidar, itens: [{ id: 'D', titulo: 'Texto do grupo 15' }] });
  const resultado = await montar(pasta);
  return {
    resultado,
    itens: lerJson(join(pasta, 'dados.json')).itens,
    prioridades: lerJson(join(pasta, 'prioridades.json')),
    correspondencia: lerJson(join(pasta, 'conferencia.json')).correspondencia_ids
  };
}

for (const provedor of provedores) {
  const primeira = { manter: 'B', incorporar: ['A'], motivo: 'Fato comum' };
  const segunda = { manter: 'D', incorporar: ['B'], motivo: 'Mesma comprovação' };

  test(provedor + ' mantém a prioridade de auditoria do item incorporado sem publicá-la', async t => {
    const { prioridades, itens } = await montarCaso(t, provedor, [{ manter: 'D', incorporar: ['A'] }]);
    assert.deepEqual(prioridades, { B: 2, C: 2, D: 1 });
    assert.equal(itens[0].id, 'D');
    assert.equal(itens[0].titulo, 'Texto do grupo 15');
    assert.ok(!('prioridade' in itens[0]));
  });

  for (const ordem of ['direta', 'inversa']) {
    test(provedor + ' resolve as decisões A → B → D na ordem ' + ordem + ' sem perder as referências', async t => {
      const decisoes = ordem === 'direta' ? [primeira, segunda] : [segunda, primeira];
      const { itens, prioridades, correspondencia } = await montarCaso(t, provedor, decisoes);
      assert.deepEqual(correspondencia, {
        A: { principal: 'D', motivo: primeira.motivo },
        B: { principal: 'D', motivo: segunda.motivo }
      });
      assert.deepEqual(prioridades, { C: 2, D: 1 });
      assert.deepEqual(itens.map(i => i.id), ['D', 'C']);
      assert.equal(itens[1].verificacao, 'Ver item 01, item 01 e item 01.');
    });
  }

  test(provedor + ' mantém todos os itens quando a IA não indica principal final por causa de um ciclo', async t => {
    const { itens, resultado } = await montarCaso(t, provedor, [primeira, { manter: 'A', incorporar: ['B'] }]);
    assert.deepEqual(itens.map(i => i.id), ['A', 'B', 'C', 'D']);
    assert.deepEqual(resultado.incorporados, []);
    assert.ok(resultado.informes.some(i => /ciclo/iu.test(i)));
  });

  test(provedor + ' não escolhe entre dois principais conflitantes para o mesmo ID', async t => {
    const { itens, resultado } = await montarCaso(t, provedor, [primeira, { manter: 'D', incorporar: ['A'] }]);
    assert.deepEqual(itens.map(i => i.id), ['A', 'B', 'C', 'D']);
    assert.deepEqual(resultado.incorporados, []);
    assert.ok(resultado.informes.some(i => i.includes('A') && i.includes('principais')));
  });
}
