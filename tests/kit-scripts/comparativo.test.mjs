import { test } from 'node:test';
import assert from 'node:assert/strict';
import { mkdtempSync, readFileSync, writeFileSync, rmSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import { spawnSync } from 'node:child_process';
import { KIT } from './kit.mjs';

for (const plugin of ['comparativo-chatgpt', 'comparativo-claude', 'comparativo-antigravity']) {
  test(plugin + ' confere conclusão, páginas e folhas omitidas', t => {
    const cwd = mkdtempSync(join(tmpdir(), 'pmvni-comparativo-'));
    t.after(() => rmSync(cwd, { recursive: true, force: true }));
    const gravar = (nome, dados) => writeFileSync(join(cwd, nome), JSON.stringify(dados));
    const folha = { arquivo: 'planta.pdf', pagina: 1 };
    const par = { id: 'P01', a: folha, b: folha, situacao: 'IGUAL', visual: 'Igual', texto: 'Igual', cotas: 'Iguais' };
    const base = { versao: 1, id_execucao: 'teste', resultado: 'IGUAIS', resumo: 'Conferência', projeto_a: { descricao: 'A' },
      projeto_b: { descricao: 'B' }, pares: [par], diferencas: [], ferramentas: [], limitacoes: [] };
    gravar('entrada-comparativo.json', { id_execucao: 'teste' });
    gravar('pares.json', { pares: [par] });
    const conferir = (alteracoes, esperado) => {
      gravar('comparacao.json', { ...base, ...alteracoes });
      const r = spawnSync(process.execPath, [join(KIT, plugin, 'skills', plugin, 'scripts', 'conferir-comparacao.mjs')], { cwd, encoding: 'utf8' });
      assert.equal(r.status, esperado, r.stderr);
      assert.doesNotMatch(r.stderr, /TypeError/);
    };
    conferir({}, 0);
    const incompleto = { ...par, situacao: 'NAO_VERIFICADO', resumo: 'Folha ilegível' };
    conferir({ pares: [incompleto] }, 1);
    conferir({ pares: [incompleto], resultado: 'INCONCLUSIVO', limitacoes: ['Folha ilegível'] }, 0);
    conferir({ pares: [{ ...par, b: null }] }, 1);
    conferir({ pares: [{ ...par, b: { ...folha, pagina: 2 } }] }, 1);
    conferir({ diferencas: [null] }, 1);
    conferir({ pares: {} }, 1);
    const diferenca = { id: 'D01', par: 'P01', categoria: 'cota', titulo: 'Largura',
      descricao: 'A largura mudou.', no_projeto_a: '2,50 mm', no_projeto_b: '2,50 m' };
    conferir({ resultado: 'DIFERENTES', diferencas: [diferenca] }, 1);
    conferir({ resultado: 'DIFERENTES', pares: [{ ...par, situacao: 'DIFERENTE', resumo: 'Mudou a largura.' }], diferencas: [diferenca] }, 0);
  });

  test(plugin + ' exige verificação do desenho para sugerir igualdade entre folhas', t => {
    const cwd = mkdtempSync(join(tmpdir(), 'pmvni-folhas-'));
    t.after(() => rmSync(cwd, { recursive: true, force: true }));
    const gravar = (nome, dados) => writeFileSync(join(cwd, nome), JSON.stringify(dados));
    const peca = id => ({ id, tipo: 'pdf', caminho: join(cwd, id + '.pdf'), paginas: [{ n: 1, texto: id + '.txt' }] });
    const folha = id => ({ peca: id, pagina: 1 });
    gravar('inventario.json', { projeto_a: { pecas: [peca('a1')] }, projeto_b: { pecas: [peca('b1')] } });
    gravar('pares.json', { pares: [{ id: 'P01', a: folha('a1'), b: folha('b1') }] });
    for (const lado of ['a1', 'b1']) writeFileSync(join(cwd, lado + '.txt'), 'Parede de 2,50 mm');
    const resultado = () => {
      const r = spawnSync(process.execPath, [join(KIT, plugin, 'skills', plugin, 'scripts', 'comparar.mjs')], { cwd, encoding: 'utf8' });
      assert.equal(r.status, 0, r.stderr);
      return JSON.parse(readFileSync(join(cwd, 'comparacoes', 'P01.json'), 'utf8')).situacao_sugerida;
    };
    assert.equal(resultado(), 'NAO_VERIFICADO');
    writeFileSync(join(cwd, 'b1.txt'), 'Parede de 2,50 m');
    assert.equal(resultado(), 'DIFERENTE');
  });
}
