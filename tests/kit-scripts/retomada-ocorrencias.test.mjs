import { test } from 'node:test';
import assert from 'node:assert/strict';
import { mkdtempSync, readdirSync, readFileSync, rmSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import { pathToFileURL } from 'node:url';
import { AC, AG, AA } from './kit.mjs';

for (const base of [AC, AG, AA]) {
  test(base.split(/[\\/]/).at(-1) + ' retira a transcrição e os itens antigos depois da troca da prancha', async t => {
    const dir = mkdtempSync(join(tmpdir(), 'pmvni-retomada-c9-'));
    t.after(() => rmSync(dir, { recursive: true, force: true }));
    const gravar = (p, json) => writeFileSync(join(dir, p), JSON.stringify(json));
    const id = 'retomada-ficticia';
    const grupo = n => ({ id: n, id_execucao: id, secoes: [], evidencias_usadas: n === 5 ? ['afast_frente'] : [] });
    const entrada = sha256 => ({ pecas: [{ relativo: 'prancha.pdf', categoria: 'projeto', sha256 }] });
    writeFileSync(join(dir, 'id-execucao.txt'), id);
    gravar('entrada-editor.json', entrada('b'.repeat(64)));
    gravar('entrada-anterior.json', entrada('a'.repeat(64)));
    gravar('matriz-evidencias.json', { id_execucao: id, grupos: [grupo(5), grupo(15)], atribuicoes: {},
      evidencias: { afast_frente: { grupo: 5, tipo: 'medido', valor: 4, fonte: { arquivo: 'prancha.pdf', sha256: 'a'.repeat(64) } } } });
    for (const n of [5, 15]) {
      const nn = String(n).padStart(2, '0');
      gravar('grupo-' + nn + '.json', grupo(n));
      gravar('itens-grupo-' + nn + '.json', { grupo: n, id_execucao: id, itens: [{ id: 'ANTIGO-' + n }] });
    }
    gravar('transcricao-pranchas.json', { id_execucao: id, pranchas: [{ peca: 'prancha.pdf', cotas: ['4,00 m'] }] });
    const { atualizar } = await import(pathToFileURL(join(base, 'scripts', 'matriz.mjs')));
    const { montar } = await import(pathToFileURL(join(base, 'scripts', 'montar-dados.mjs')));
    await atualizar(join(dir, 'matriz-evidencias.json'), () => {}, true);
    await montar(dir);
    assert.deepEqual(JSON.parse(readFileSync(join(dir, 'dados.json'), 'utf8')).itens, []);
    const arquivos = readdirSync(dir);
    for (const obsoleto of ['transcricao-pranchas.json', 'itens-grupo-05.json', 'itens-grupo-15.json']) {
      assert.ok(!arquivos.includes(obsoleto), obsoleto);
      assert.ok(arquivos.some(p => p.startsWith(obsoleto + '.anterior-')), obsoleto);
    }
  });
}
