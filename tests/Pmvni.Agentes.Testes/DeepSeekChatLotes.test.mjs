import assert from 'node:assert/strict';
import test from 'node:test';
import { correspondeAoPlano, recuperarLotes } from '../../src/Pmvni.Agentes/DeepSeekChat/lotes.mjs';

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
