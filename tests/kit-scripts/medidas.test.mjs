import { test } from 'node:test';
import assert from 'node:assert/strict';
import { join } from 'node:path';
import { pathToFileURL } from 'node:url';
import { KIT } from './kit.mjs';

for (const provedor of ['chatgpt', 'claude', 'antigravity']) {
  const script = (tipo, nome) => {
    const plugin = tipo + '-' + provedor;
    return pathToFileURL(join(KIT, plugin, 'skills', plugin, 'scripts', nome)).href;
  };

  test(provedor + ' conserva unidades, sinais e milhares nas cotas', async () => {
    const { cotas } = await import(script('comparativo', 'comum.mjs'));
    assert.deepEqual(cotas('2,50 mm / 2,50 m / -1,25 m / 1.234,50 m² / 3.45 cm'),
      ['2,50 mm', '2,50 m', '-1,25 m', '1.234,50 m²', '3,45 cm']);
  });

  test(provedor + ' preenche terreno só com evidência de área do lote', async () => {
    const { completarIndices } = await import(script('analise', 'indices.mjs'));
    const area = (linhas, ficha = []) => {
      const dados = { indices: { linhas }, localizacao: { dados: ficha } };
      completarIndices(dados);
      return dados.indices.linhas.find(l => l.icone === 'plot').projeto;
    };
    const afastamento = { nome: 'Afastamento', calculo: '6,00 ÷ 2,00 = 3,00 m' };
    const edificacao = { rotulo: 'Área construída', valor: '90,00 m²' };
    assert.equal(area([afastamento], [edificacao]), 'Não informado');
    assert.equal(area([afastamento], [edificacao, { rotulo: 'Área na base', valor: '700,00 m²' }]), '700,00 m²');
    for (const valor of ['1234,50', '1.234,50', '700']) {
      assert.equal(area([{ nome: 'Taxa de ocupação', calculo: '90,00 ÷ ' + valor + ' × 100' }]), valor + ' m²');
    }
  });
}
