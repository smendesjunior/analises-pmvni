import { mkdtempSync, mkdirSync, writeFileSync, rmSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join, dirname } from 'node:path';
import { pathToFileURL } from 'node:url';
import { spawnSync } from 'node:child_process';
import assert from 'node:assert/strict';
import { KIT } from './kit.mjs';

// 2026-12-21: os três provedores têm o plugin da análise e o do comparativo de projetos.
export const provedores = ['chatgpt', 'claude', 'antigravity'];
export const provedoresComparativo = provedores;
export const script = (plugin, nome) => join(KIT, plugin, 'skills', plugin, 'scripts', nome + '.mjs');
export const modulo = (plugin, nome) => import(pathToFileURL(script(plugin, nome)).href);

export function pastaTeste(t) {
  const pasta = mkdtempSync(join(tmpdir(), 'pmvni-delta-'));
  t.after(() => rmSync(pasta, { recursive: true, force: true }));
  return pasta;
}

export function gravar(arquivo, valor) {
  mkdirSync(dirname(arquivo), { recursive: true });
  writeFileSync(arquivo, typeof valor === 'string' || Buffer.isBuffer(valor) ? valor : JSON.stringify(valor));
}

export function cli(plugin, nome, args, cwd, { env = {}, erro, texto = false } = {}) {
  const res = spawnSync(process.execPath, [script(plugin, nome), ...args], {
    cwd, env: { ...process.env, ...env }, windowsHide: true, encoding: 'utf8', timeout: 30000
  });
  assert.ifError(res.error);
  if (erro) {
    assert.notEqual(res.status, 0);
    assert.match(res.stderr + res.stdout, erro);
    return;
  }
  assert.equal(res.status, 0, res.stderr + res.stdout);
  return texto ? res.stdout : JSON.parse(res.stdout);
}
