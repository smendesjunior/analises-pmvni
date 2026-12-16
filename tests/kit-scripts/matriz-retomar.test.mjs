import test from 'node:test';
import assert from 'node:assert/strict';
import { join } from 'node:path';
import { lerJson } from './kit.mjs';
import { cli, gravar, modulo, pastaTeste, provedores } from './lacunas-apoio.mjs';

for (const provedor of provedores) {
  const plugin = 'analise-' + provedor;

  test(plugin + ' inicia a matriz sem JSON na linha de comando e preserva o contrato da retomada', t => {
    const pasta = pastaTeste(t);
    const arquivo = join(pasta, 'matriz-evidencias.json');
    gravar(join(pasta, 'id-execucao.txt'), 'ensaio');
    const executar = argumento => cli(plugin, 'matriz', [argumento], pasta);
    assert.deepEqual(executar('--retomar'), { grupos: [], disponiveis: [] });
    assert.equal(lerJson(arquivo).id_execucao, 'ensaio');

    const grupos = [{ id: 2, secoes: [] }];
    const evidencias = { area: { grupo: 2, valor: 10 } };
    gravar(arquivo, { id_execucao: 'ensaio', grupos, evidencias, atribuicoes: { largura: { grupo: 2, chave: 'k' } } });
    const resultado = executar('--retomar');
    assert.deepEqual(resultado, { grupos: [2], disponiveis: ['area'] });
    assert.deepEqual(lerJson(arquivo), { id_execucao: 'ensaio', grupos, evidencias, atribuicoes: {} });
    assert.deepEqual(executar(JSON.stringify({ acao: 'retomar' })), resultado);
    assert.deepEqual(executar('--verificar-retomada'), { grupos: [2], reabrir: null });
  });

  test(plugin + ' confirma apenas a liberação da reserva do grupo com a chave atual', async () => {
    const { aplicar } = await modulo(plugin, 'matriz');
    const m = { grupos: [], evidencias: {}, atribuicoes: {} };
    const id = 'norma_exemplo';
    const { chave } = aplicar(m, { acao: 'reservar', grupo: 2, id });
    const liberar = (grupo, token) => aplicar(m, { acao: 'liberar', grupo, id, chave: token });
    for (const resposta of [liberar(3, chave), liberar(2, 'expirada'), liberar(2, undefined)]) {
      assert.equal(resposta.acao, 'nao_liberada');
      assert.ok(!Object.hasOwn(resposta, 'chave'));
    }
    assert.deepEqual(m.atribuicoes[id], { grupo: 2, chave });
    assert.deepEqual(liberar(2, chave), { acao: 'liberada', id });
    assert.equal(liberar(2, chave).acao, 'sem_reserva');
    assert.deepEqual(m.atribuicoes, {});
    assert.deepEqual(m.evidencias, {});
  });
}
