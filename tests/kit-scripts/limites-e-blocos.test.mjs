import test from 'node:test';
import assert from 'node:assert/strict';
import { spawnSync } from 'node:child_process';
import { join } from 'node:path';
import { gravar, modulo, pastaTeste, provedores } from './lacunas-apoio.mjs';
import { KIT, lerJson } from './kit.mjs';

for (const provedor of provedores) {
  const plugin = 'analise-' + provedor;
  test(plugin + ' preserva na entrada JSON as casas além da precisão binária', () => {
    const cli = join(KIT, plugin, 'skills', plugin, 'scripts', 'conferir-calculos.mjs');
    const resultado = spawnSync(process.execPath, [cli], {
      input: '[{"id":"precisao","termos":[[0.30000000000000001]],"limite":{"maximo":0.3}}]',
      encoding: 'utf8'
    });
    assert.equal(resultado.status, 0, resultado.stderr);
    assert.equal(JSON.parse(resultado.stdout)[0].comparaLimite.maximo, 1);
  });

  test(plugin + ' conserva os blocos do responsável e as revisões do coordenador', async t => {
    const pasta = pastaTeste(t);
    const { montar } = await modulo(plugin, 'montar-dados');
    for (const [grupo, blocos] of [[1, {historico_reanalise:{arquivo:'original'}}],
      [2, {localizacao:{fonte:'base'}}], [8, {iluminacao:{fonte:'planta'}}],
      [13, {localizacao:{fonte:'errada'}, historico_reanalise:{arquivo:'outro'}, iluminacao:{fonte:'outra'}}]]) {
      gravar(join(pasta, 'itens-grupo-' + String(grupo).padStart(2,'0') + '.json'), {grupo, itens:[], blocos});
    }
    gravar(join(pasta,'dados-base.json'),{localizacao:{texto:'revisão do coordenador'}});
    await montar(pasta);
    const dados = lerJson(join(pasta,'dados.json'));
    assert.equal(dados.historico_reanalise.arquivo,'original');
    assert.equal(dados.localizacao.fonte,'base');
    assert.equal(dados.localizacao.texto,'revisão do coordenador');
    assert.equal(dados.iluminacao.fonte,'planta');
  });

  test(plugin + ' compara exatamente somas, produtos e razões decimais', async () => {
    const { conferir } = await modulo(plugin, 'conferir-calculos');
    const calcular = (termos, limite, divisor = 1, multiplicador = 1) =>
      conferir({id:'teste', termos, declarado:limite, limite:{minimo:limite,maximo:limite}, divisor, multiplicador});
    for (const r of [calcular([[0.1],[0.2]],0.3), calcular([[0.1,0.2]],0.02),
      calcular([[0.29]],29,1,100), calcular([[-1.2],[0.3]],-0.3,3), calcular([[1e-7,3]],3e-7)]) {
      assert.deepEqual(r.comparaLimite,{minimo:0,maximo:0});
      assert.equal(r.diferenca,0);
    }
    assert.equal(calcular([[0.30000000000000004]],0.3).comparaLimite.maximo,1);
    assert.equal(calcular([[1]],0.3333333333333333,3).comparaLimite.maximo,1);
    assert.equal(calcular([[1]],-0.3333333333333333,-3).comparaLimite.minimo,-1);
    assert.equal(calcular([[null]],0).comparaLimite,null);
    assert.throws(()=>calcular([[1]],0,0), RangeError);
    for (let i=1; i<=480; i++) {
      const limite=i/100;
      assert.equal(calcular([[i]],limite,100).comparaLimite.maximo,0);
      assert.equal(calcular([[i],[0.00000001]],limite,100).comparaLimite.maximo,1);
      assert.equal(calcular([[i],[-0.00000001]],limite,100).comparaLimite.maximo,-1);
    }
  });
}
