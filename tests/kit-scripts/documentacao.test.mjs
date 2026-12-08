import { test } from 'node:test';
import assert from 'node:assert/strict';
import { join, dirname } from 'node:path';
import { readdirSync, readFileSync, statSync } from 'node:fs';
import { fileURLToPath } from 'node:url';
import { AC, AG, RAIZ_AC, RAIZ_AG, DIFERENCAS_PERMITIDAS, lerJson, lerTexto } from './kit.mjs';

const repo = join(dirname(fileURLToPath(import.meta.url)), '..', '..');

test('versoes', () => {
  const pc = lerJson(join(RAIZ_AC, '.claude-plugin', 'plugin.json'));
  const pg = lerJson(join(RAIZ_AG, '.codex-plugin', 'plugin.json'));
  assert.equal(pc.version, '1.0.15');
  assert.equal(pg.version, '1.1.18');
  // O analise-chatgpt tem também o manifesto da raiz (agent-plugins); o instalador recusa versões divergentes.
  assert.equal(lerJson(join(RAIZ_AG, 'plugin.json')).version, '1.1.18');
  assert.ok(pc.description.includes('1.1.18'), 'descrição do analise-claude cita o equivalente');
});

test('skill_ordem_nova', () => {
  for (const base of [AC, AG]) {
    const s = lerTexto(join(base, 'SKILL.md'));
    assert.match(s, /\(b\) grupo 5/iu, `${base}: etapa (b)`);
    for (const t of ['transcricao-pranchas.json', 'prioridades.json', '--lacunas', 'OF-LACUNAS']) assert.ok(s.includes(t), `${base}: ${t}`);
  }
});

test('referencias_atualizadas', () => {
  assert.ok(lerTexto(join(AC, 'references', 'fluxo-tecnico.md')).includes('## P11.'));
  assert.ok(lerTexto(join(AC, 'references', 'auditoria-final.md')).includes('prioridades.json'));
  const ev = lerTexto(join(AC, 'references', 'evidencias-compartilhadas.md'));
  assert.ok(ev.includes('registrar_lote') && ev.includes('transcricao-pranchas.json'));
});

test('agentes_claude', () => {
  assert.ok(lerTexto(join(RAIZ_AC, 'agents', 'grupo.md')).includes('Prioridades do grupo'));
  assert.ok(lerTexto(join(RAIZ_AC, 'agents', 'auditor.md')).includes('prioridades.json'));
});

test('contrato_c9', () => {
  const c = lerTexto(join(repo, 'docs', 'contratos-kit-2026-11-29.md'));
  assert.ok(c.includes('## C9.') && c.includes('1.0.13') && c.includes('1.1.16'));
});

test('espelhamento_total', () => {
  const diferentes = [];
  for (const sub of ['scripts', 'references']) {
    const a = join(AC, sub), b = join(AG, sub);
    const nomes = new Set([...readdirSync(a), ...readdirSync(b)]);
    for (const n of nomes) {
      const fa = join(a, n), fb = join(b, n);
      let igual = false;
      try { igual = statSync(fa).isFile() && statSync(fb).isFile() && readFileSync(fa).equals(readFileSync(fb)); } catch { igual = false; }
      if (!igual) diferentes.push(n);
    }
  }
  const foraDaLista = diferentes.filter(n => !DIFERENCAS_PERMITIDAS.has(n));
  assert.deepEqual(foraDaLista, [], `arquivos compartilhados diferentes entre os plugins: ${foraDaLista.join(', ')}`);
});
