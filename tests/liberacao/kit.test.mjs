import { test } from 'node:test';
import assert from 'node:assert/strict';
import { mkdtempSync, mkdirSync, writeFileSync, rmSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join, dirname } from 'node:path';
import { inventarioKit, impactoKit } from '../../tools/impacto-kit.mjs';

const plugin = '01 - PLUGINS/plugins/analise-chatgpt/skills/analise-chatgpt';
const comparativo = '01 - PLUGINS/plugins/comparativo-claude/skills/comparativo-claude';
const modelo = '02 - MODELOS DE DOCUMENTOS/RELATORIO/MODELO HTML (USADO PELOS PLUGINS)/relatorio.css';
const suite = (...nomes) => nomes.map(n => 'tests/kit-scripts/' + n + '.test.mjs').sort();

function cenario(t) {
  const raiz = mkdtempSync(join(tmpdir(), 'pmvni-impacto-kit-'));
  t.after(() => rmSync(raiz, { recursive: true, force: true }));
  const gravar = (p, texto) => {
    const arquivo = join(raiz, p);
    mkdirSync(dirname(arquivo), { recursive: true });
    writeFileSync(arquivo, texto);
  };
  for (const [n, codigo] of Object.entries({
    documentacao: "ler('plugin.json')",
    auditoria: "cli(plugin, 'gerar-rpmvni')",
    calculos: "join(base, 'indices.mjs')",
    grupos: "modulo(plugin, 'contexto-grupo')",
    matriz: "cli(plugin, 'matriz')",
    comparativo: "join(base, 'comparar.mjs')",
  })) gravar(suite(n)[0], codigo);
  return { raiz, gravar, plano: (anterior, atual) => impactoKit(raiz, anterior, atual) };
}

test('inventário direto limita-se aos insumos de liberação e detecta mudanças de mesmo tamanho', t => {
  const { raiz, gravar, plano } = cenario(t);
  const script = plugin + '/scripts/matriz.mjs';
  const catalogo = '01 - PLUGINS/.agents/plugins/marketplace.json';
  for (const p of [script, catalogo, modelo, '03 - LEGISLACAO/lei.pdf', 'PROCESSOS/particular.pdf',
    plugin + '/.cache/x', plugin + '/node_modules/dep/a.js', plugin + '/desktop.ini']) gravar(p, 'abc');
  const antes = inventarioKit(raiz);
  assert.deepEqual(Object.keys(antes).sort(), [script, catalogo, modelo].sort());
  assert.equal(antes[modelo], 'ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad');
  gravar(modelo, 'def');
  assert.deepEqual(plano(antes, inventarioKit(raiz)), {
    alterados: [modelo], modelos: true, plugins: false, comparativo: false, node: [],
  });
});

test('primeira entrega valida as famílias do kit e comprovante idêntico não repete testes', t => {
  const { plano } = cenario(t);
  const atual = { [plugin + '/plugin.json']: 'a' };
  const primeira = plano(null, atual);
  assert.deepEqual(primeira.node, suite('auditoria', 'calculos', 'comparativo', 'documentacao', 'grupos', 'matriz'));
  assert.ok(primeira.modelos && primeira.plugins && primeira.comparativo);
  assert.deepEqual(plano(atual, { ...atual }), { alterados: [], modelos: false, plugins: false, comparativo: false, node: [] });
});

test('mudanças e remoções de scripts incluem imports e referências transitivas sem duplicação', t => {
  const { plano } = cenario(t);
  const script = plugin + '/scripts/matriz.mjs';
  assert.deepEqual(plano({ [script]: 'a' }, {}).node, suite('matriz', 'auditoria', 'documentacao'));
  const referencia = plugin + '/references/grupos.json';
  assert.deepEqual(plano({}, { [referencia]: 'b', [script]: 'b' }).node, suite('grupos', 'matriz', 'auditoria', 'documentacao'));
  assert.deepEqual(plano({}, { [referencia]: 'b' }).node, suite('grupos', 'matriz', 'auditoria', 'documentacao'));
});

test('a fila, a conferência e a montagem acompanham as dependências do plugin de análise', t => {
  const { gravar, plano } = cenario(t);
  for (const [teste, comando] of Object.entries({
    roteiro: 'roteiro', preparo: 'preparar-peca', etapas: 'etapas', montagem: 'montar-dados',
    ficha: 'conferir-grupo', lote: 'conferir-lote', delegacao: 'delegar', sessoes: 'sessoes',
  })) gravar(suite(teste)[0], `cli(plugin, '${comando}')`);

  function conferir(nome, ...esperados) {
    const caminho = plugin + (nome.endsWith('.mjs') ? '/scripts/' : '/references/') + nome;
    const testes = suite('documentacao', ...esperados);
    assert.deepEqual(plano({}, { [caminho]: 'novo' }).node, testes, nome);
    assert.deepEqual(plano({ [caminho]: 'anterior' }, {}).node, testes, 'remoção de ' + nome);
  }
  conferir('preparar-peca.mjs', 'preparo', 'etapas', 'montagem', 'auditoria');
  conferir('etapas.mjs', 'etapas', 'montagem', 'auditoria');
  conferir('matriz.mjs', 'matriz', 'ficha', 'auditoria');
  conferir('sessoes.mjs', 'sessoes', 'lote', 'delegacao', 'auditoria');
  conferir('roteiro.mjs', 'roteiro', 'grupos', 'matriz', 'ficha', 'auditoria');
  conferir('grupos.json', 'grupos', 'matriz', 'ficha', 'etapas', 'montagem', 'auditoria', 'lote', 'delegacao');
  conferir('ocorrencias-frequentes.json', 'grupos', 'matriz', 'ficha', 'etapas', 'montagem', 'auditoria');
});

test('comparativo e catálogos mantêm a seleção restrita, script desconhecido amplia dentro da família', t => {
  const { plano } = cenario(t);
  const selecao = plano({}, { [comparativo + '/scripts/comum.mjs']: 'a' });
  assert.ok(selecao.comparativo && selecao.plugins && !selecao.modelos);
  assert.deepEqual(selecao.node, suite('comparativo', 'documentacao'));
  assert.deepEqual(plano({}, { '01 - PLUGINS/.claude-plugin/marketplace.json': 'b' }).node, suite('documentacao'));
  assert.deepEqual(plano({}, { [plugin + '/scripts/novo.mjs']: 'x' }).node,
    suite('auditoria', 'calculos', 'documentacao', 'grupos', 'matriz'));
});
