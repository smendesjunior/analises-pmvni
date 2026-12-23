import assert from 'node:assert/strict';
import test from 'node:test';
import { correspondeAoPlano, problemaNoLote, recuperarLotes } from '../../src/Pmvni.Agentes/DeepSeekChat/lotes.mjs';

const modo = 'Pensamento Profundo';
const item = { secao: 1, estado: 'ANALISADO', referencia: 'P01 p. 1', evidencia: 'Inscrição declarada na folha.' };
const lote = { secoes: [item] };

test('retoma o mesmo plano com Pensamento Profundo', () => {
  const pendentes = { chave: 'a', modo, lotes: [lote], concluido: false };
  assert.deepEqual(recuperarLotes(pendentes, 'a', modo, [[1], [2]]), [lote]);
  assert.deepEqual(recuperarLotes(pendentes, 'b', modo, [[1]]), []);
  assert.deepEqual(recuperarLotes(pendentes, 'a', 'Normal', [[1]]), []);
  assert.deepEqual(recuperarLotes({ ...pendentes, concluido: true }, 'a', modo, [[1]]), []);
});

test('recusa seção repetida, estado desconhecido ou evidência ausente', () => {
  assert.equal(correspondeAoPlano(lote, [1]), true);
  assert.equal(correspondeAoPlano({ secoes: [item, item] }, [1, 2]), false);
  assert.equal(correspondeAoPlano({ secoes: [{ ...item, estado: 'APROVADO' }] }, [1]), false);
  assert.equal(correspondeAoPlano({ secoes: [{ ...item, evidencia: ' ' }] }, [1]), false);
});

test('identifica os campos e as seções a corrigir', () => {
  const incompleto = { secoes: [{ ...item, referencia: 'Folha 1' }, item, { ...item, secao: '2' }] };
  assert.equal(problemaNoLote(incompleto, [1, 2]),
    'referência inválida na seção 1; seção 1 repetida; há seção com número fora do lote ou em formato inválido; seções ausentes 2');
});

test('recusa mínimo normativo ausente sem confundir as dimensões de J1', () => {
  const numeros = { 13: [1, 1.5, 1.2] };
  const secao = { ...item, secao: 13, evidencia: 'P01 p. 1: J1 1,50x1,20 m.' };
  assert.equal(problemaNoLote({ secoes: [secao] }, [13], numeros), '');
  assert.equal(problemaNoLote({ secoes: [{ ...secao, evidencia: `${secao.evidencia} Mínimo de 3,60 m².` }] }, [13], numeros),
    'valores sem fonte na seção 13');
});
