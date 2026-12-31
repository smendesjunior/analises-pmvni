import { test } from 'node:test';
import assert from 'node:assert/strict';
import { join, dirname } from 'node:path';
import { readdirSync, readFileSync } from 'node:fs';
import { fileURLToPath } from 'node:url';
import { AC, AG, AA, KIT, RAIZ_AC, DIFERENCAS_PERMITIDAS, lerJson, lerTexto } from './kit.mjs';

const repo = join(dirname(fileURLToPath(import.meta.url)), '..', '..');

const versoes = {
  'analise-claude': '1.0.28', 'analise-chatgpt': '1.1.31', 'analise-antigravity': '1.0.10',
  'comparativo-claude': '1.0.4', 'comparativo-chatgpt': '1.0.4', 'comparativo-antigravity': '1.0.1',
};

test('versoes', () => {
  for (const [nome, versao] of Object.entries(versoes)) {
    const [tipo, provedor] = nome.split('-');
    const raiz = join(KIT, nome);
    const pasta = { claude: '.claude-plugin', chatgpt: '.codex-plugin', antigravity: '' }[provedor];
    const m = lerJson(join(raiz, pasta, 'plugin.json'));
    assert.equal(m.name, nome);
    assert.equal(m.version, versao, nome);
    assert.match(lerTexto(join(raiz, 'skills', nome, 'SKILL.md')), new RegExp('^name: ' + nome + '$', 'm'));
    if (provedor === 'chatgpt') {
      const aberto = lerJson(join(raiz, 'plugin.json'));
      for (const campo of ['name', 'version', 'description', 'author']) assert.deepEqual(aberto[campo], m[campo]);
      assert.deepEqual(aberto.extensions['com.openai'].interface, m.interface);
    } else {
      const equivalente = tipo + (provedor === 'claude' ? '-chatgpt' : '-claude');
      assert.ok(m.description.includes(equivalente + ' ' + versoes[equivalente]), nome + ' cita o equivalente');
    }
  }
});

// Os plugins do Antigravity (analise-antigravity e comparativo-antigravity) não entram nos catálogos: o Editor os lê direto do kit.
test('catálogos de instalação apontam aos dois plugins de cada provedor', () => {
  for (const [provedor, arq, nome] of [['chatgpt', '.agents/plugins/marketplace.json', 'pmvni-kit'],
    ['claude', '.claude-plugin/marketplace.json', 'pmvni-local']]) {
    const mercado = lerJson(join(KIT, '..', arq));
    assert.equal(mercado.name, nome);
    assert.deepEqual(mercado.plugins.map(p => p.name).sort(), ['analise-' + provedor, 'comparativo-' + provedor]);
    for (const p of mercado.plugins) assert.equal(p.source.path ?? p.source, './plugins/' + p.name);
  }
});

test('mesmos 15 grupos e 28 seções em todas as rotas', () => {
  const sequencia = n => Array.from({ length: n }, (_, i) => i + 1);
  const plano = base => lerJson(join(base, 'references', 'grupos.json')).map(({ modelo, esforco, ...grupo }) => {
    assert.ok(modelo && esforco);
    return grupo;
  });
  const grupos = plano(AC);
  assert.deepEqual(grupos.map(g => g.id), sequencia(15));
  assert.deepEqual(grupos.flatMap(g => g.secoes).sort((a, b) => a - b), sequencia(28));
  assert.deepEqual(plano(AG), grupos);
  assert.deepEqual(plano(AA), grupos);
});

test('skill_ordem_nova', () => {
  for (const base of [AC, AG, AA]) {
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

// O documento de contratos acompanha o kit: as seções das ocorrências (C9), das lições (C10) e do comparativo (C11) e a versão atual de cada plugin.
test('contratos_em_dia', () => {
  const c = lerTexto(join(repo, 'docs', 'contratos-kit-2026-11-29.md'));
  for (const secao of ['## C9.', '## C10.', '## C11.']) assert.ok(c.includes(secao), secao);
  for (const [nome, versao] of Object.entries(versoes)) assert.ok(c.includes(versao), `${nome} ${versao} no documento de contratos`);
  for (const termo of ['pmvni.licoes.v1', 'licoes-do-analista.json', 'comparativo-antigravity', 'licenca']) assert.ok(c.includes(termo), termo);
});

function comparar(a, b, permitidas) {
  for (const sub of ['scripts', 'references']) {
    const arquivos = base => readdirSync(join(base, sub), { recursive: true, withFileTypes: true })
      .filter(f => f.isFile()).map(f => join(f.parentPath, f.name).slice(join(base, sub).length + 1).replaceAll('\\', '/')).sort();
    const nomes = arquivos(a);
    const exclusivos = b !== AA ? [] : sub === 'scripts' ? ['delegar.mjs'] : ['agentes/grupo.md', 'agentes/auditor.md', 'agentes/grafico.md'];
    assert.deepEqual(arquivos(b), [...nomes, ...exclusivos].sort(), b + '/' + sub);
    for (const nome of nomes) {
      if (!permitidas.has(nome)) assert.ok(readFileSync(join(a, sub, nome)).equals(readFileSync(join(b, sub, nome))),
        'arquivo compartilhado diferente: ' + join(b, sub, nome));
    }
  }
}

test('espelhamento_total', () => {
  comparar(AC, AG, DIFERENCAS_PERMITIDAS);
  comparar(AC, AA, DIFERENCAS_PERMITIDAS);
  const comparativo = nome => join(KIT, nome, 'skills', nome);
  comparar(comparativo('comparativo-claude'), comparativo('comparativo-chatgpt'), new Set(['perfil-comparativo.json']));
  comparar(comparativo('comparativo-claude'), comparativo('comparativo-antigravity'), new Set(['perfil-comparativo.json']));
});

test('comparativo: perfil padrão e roteiro de cada provedor', () => {
  const perfis = {
    'comparativo-chatgpt': { modelo: 'gpt-6.1-terra', esforco: 'medium' },
    'comparativo-claude': { modelo: 'claude-sonnet-5-5', esforco: 'medium' },
    'comparativo-antigravity': { modelo: 'gemini-4-carbon', esforco: 'medium' },
  };
  for (const [nome, perfil] of Object.entries(perfis)) {
    const skill = join(KIT, nome, 'skills', nome);
    assert.deepEqual(lerJson(join(skill, 'references', 'perfil-comparativo.json')), perfil, nome);
    const roteiro = lerTexto(join(skill, 'SKILL.md'));
    // O mesmo fluxo nos três: os quatro scripts, a entrada, o contrato da entrega, o andamento e a regra de nunca parar.
    for (const trecho of ['scripts/preparar-pecas.mjs', 'scripts/parear.mjs', 'scripts/comparar.mjs', 'scripts/conferir-comparacao.mjs',
      'references/comparacao-contrato.md', 'entrada-comparativo.json', 'andamento.txt', 'NAO_VERIFICADO', 'nunca para'])
      assert.ok(roteiro.includes(trecho), nome + ': ' + trecho);
  }
  // O Antigravity roda numa sessão só do agy, com a conta Google, sem navegador nem subagentes.
  const agy = lerTexto(join(KIT, 'comparativo-antigravity', 'skills', 'comparativo-antigravity', 'SKILL.md'));
  for (const trecho of ['Antigravity CLI (agy)', 'conta Google', 'navegador, busca na web', 'invoke_subagent', 'versão Antigravity do comparativo-claude'])
    assert.ok(agy.includes(trecho), 'comparativo-antigravity: ' + trecho);
  assert.ok(!/Claude Code|Codex|ferramenta Read/.test(agy), 'comparativo-antigravity não cita os outros programas');
});

test('instruções e LEIA-ME do kit citam os três plugins do comparativo', () => {
  for (const arquivo of [join(KIT, '..', 'INSTRUCOES DAS IAS', 'AGENTS.md'), join(KIT, '..', 'INSTRUCOES DAS IAS', 'LEIA-ME.md'), join(KIT, '..', '..', 'LEIA-ME.md')]) {
    const texto = lerTexto(arquivo);
    for (const nome of ['comparativo-chatgpt', 'comparativo-claude', 'comparativo-antigravity']) assert.ok(texto.includes(nome), arquivo + ': ' + nome);
  }
});
