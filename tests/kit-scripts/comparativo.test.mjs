import { test } from 'node:test';
import assert from 'node:assert/strict';
import { mkdtempSync, writeFileSync, rmSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import { spawnSync } from 'node:child_process';
import { KIT } from './kit.mjs';

for (const plugin of ['comparativo-chatgpt', 'comparativo-claude']) {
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
  });
}
