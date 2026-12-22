import { test } from 'node:test';
import assert from 'node:assert/strict';
import { basename, join } from 'node:path';
import { execFileSync } from 'node:child_process';
import { AA, AC, AG, lerJson, lerTexto } from './kit.mjs';

// Exercita o texto entregue ao agente, não só a referência completa. Cada
// marcador identifica uma instrução de trabalho, nunca um valor de projeto.
const metodos = new Map([
  [1, /pedido anterior.*resposta.*prova atual/iu],
  [2, /candidato.*não confirma.*titularidade/iu],
  [3, /sentido do percurso.*desnível/iu],
  [4, /limite entre zonas/iu],
  [5, /mesma cota.*duas vistas/iu],
  [6, /parcela.*dupla contagem/iu],
  [7, /origem da altura/iu],
  [8, /^## P05\. Código, ocorrência física e relação com ambiente/mu],
  [9, /soma dos espelhos/iu],
  [10, /primeira interrupção/iu],
  [11, /trajetória.*portão.*vaga/iu],
  [12, /caminho da água/iu],
  [13, /reserva declarada.*dimensionamento/iu],
  [14, /antes e depois.*intervenção/iu],
  [15, /pedido anterior.*resultado atual/iu],
]);
const controles = ['cotas', 'areas_indices', 'esquadrias_ambientes', 'qgis_identidade',
  'topografia_condicionantes', 'operacao_fisica', 'compatibilizacao', 'conclusoes_pendencias'];
const normalizar = texto => texto.replace(/^\uFEFF/u, '').replace(/\r\n/gu, '\n').trim();

for (const plugin of [AG, AC, AA]) {
  const ref = nome => join(plugin, 'references', nome);
  const grupos = lerJson(ref('grupos.json'));
  const { tetos, ocorrencias, gatilhos } = lerJson(ref('ocorrencias-frequentes.json'));
  const cache = new Map();
  function contexto(n) {
    if (!cache.has(n)) {
      const script = join(plugin, 'scripts', 'contexto-grupo.mjs');
      const texto = execFileSync(process.execPath, [script, String(n)], { encoding: 'utf8', windowsHide: true });
      cache.set(n, normalizar(texto));
    }
    return cache.get(n);
  }
  test(basename(plugin) + ' registra a cadeia de cotas com unidade e conserva o identificador de cada gatilho ativado', () => {
    const contrato = normalizar(lerTexto(ref('manifesto-resultado.md'))).split('\n').find(l => l.startsWith('\u0060dimension_chains\u0060'));
    assert.ok(contrato && contexto(5).includes(contrato));
    assert.match(contexto(5), /unidade.*metros/iu);
    assert.match(contexto(8), /confira.*blocos\.iluminacao.*opening_calculations.*door_review/iu);
    for (const {id} of grupos) {
      const tem = gatilhos.some(g => g.grupo_dono === id);
      assert.equal(/item próprio.*id.*gatilho/iu.test(contexto(id)), tem, 'identificador de gatilho G' + id);
    }
  });
  test(basename(plugin) + ' distribui métodos e preserva seções, tetos e oito controles', () => {
    assert.deepEqual(grupos.map(g => g.id), [...metodos.keys()]);
    assert.deepEqual(grupos.flatMap(g => g.secoes).sort((a, b) => a - b), Array.from({length: 28}, (_, i) => i + 1));
    for (const {id, secoes} of grupos) {
      const texto = contexto(id);
      const trecho = texto.split('## Seções do grupo\n')[1].split('## Prioridades do grupo\n')[0];
      assert.deepEqual([...trecho.matchAll(/^## (\d+)\. /gmu)].map(m => Number(m[1])), secoes);
      assert.ok(texto.includes('Abra no máximo ' + tetos.recortes[id] + ' recortes.'), 'teto G' + id);
      for (const [dono, padrao] of metodos) {
        assert.equal(padrao.test(texto), id === dono, 'método G' + dono + ' em G' + id);
      }
    }
    for (const nome of controles) assert.ok(contexto(15).includes('`' + nome + '`'), nome);
  });
  test(basename(plugin) + ' mantém leitura completa do G8 e filtra capítulos fora do escopo', () => {
    const leitura = normalizar(lerTexto(ref('leitura-arquitetonica.md')));
    assert.ok(contexto(8).includes(leitura), 'leitura integral de esquadrias');
    const p05 = normalizar(lerTexto(ref('fluxo-tecnico.md'))).match(/^## P05\.[\s\S]*?(?=^## P06\.)/mu)?.[0]?.trim();
    assert.ok(p05 && contexto(8).includes(p05), 'P05 integral');
    for (const regra of ['opening_calculations', 'door_review', 'blocos.iluminacao']) {
      assert.ok(contexto(8).includes(regra), regra);
    }
    for (const id of [5, 6, 7, 9]) {
      const texto = contexto(id);
      assert.ok(texto.includes('## 6. Cruzar as peças'), 'compatibilização G' + id);
      assert.ok(!texto.includes('## 3. Janelas'), 'sem capítulo de janelas em G' + id);
      assert.equal(texto.includes('## 5. Afastamentos'), id === 7, 'afastamentos G' + id);
    }
    for (const id of [5, 7]) {
      assert.ok(contexto(id).includes('## 4. Amarrar cotas'));
      assert.ok(contexto(id).includes('dimension_chains'));
    }
  });
  test(basename(plugin) + ' conserva todas as ocorrências, roteiros e gatilhos nos grupos donos', () => {
    for (const {id} of grupos) {
      const prioridades = contexto(id).split('## Prioridades do grupo\n')[1].split('\n## ')[0];
      const resolver = prioridades.split('### Resolver primeiro')[1].split('### Citar, não repetir')[0];
      const esperadas = ocorrencias.filter(o => o.grupo_dono === id);
      assert.equal((resolver.match(/^- \*\*OF-/gmu) ?? []).length, esperadas.length);
      for (const o of esperadas) {
        for (const parte of [o.id, o.roteiro, o.redacao_exigencia, ...o.onde_olhar, ...o.evidencias, ...o.normas]) {
          assert.ok(resolver.includes(parte), o.id + ' sem ' + parte);
        }
      }
      for (const g of gatilhos.filter(g => g.grupo_dono === id)) {
        for (const parte of [g.id, g.condicao, g.acao, ...g.fatos, ...(g.normas ?? [])]) {
          assert.ok(prioridades.includes(parte), g.id + ' sem ' + parte);
        }
      }
    }
  });
  test(basename(plugin) + ' separa o estado de cada índice das outras pendências e do estado dos itens', () => {
    const contrato = normalizar(lerTexto(ref('relatorio-editavel.md'))).match(/As tabelas usam [^\n]+/u)?.[0];
    assert.ok(contrato && contexto(6).includes(contrato));
    assert.match(contexto(6), /linha.*independentemente.*outras pendências/iu);
    assert.match(contexto(6), /CONTA_CONFERE.*prova.*regime.*limite/iu);
    assert.ok(contexto(6).includes('Se só a aritmética conferir e faltar prova de atendimento'));
    const auditoria = normalizar(lerTexto(ref('auditoria-final.md')));
    assert.match(auditoria, /índice.*situação.*linha.*PENDENTE.*CONTA_CONFERE/iu);
  });
  test(basename(plugin) + ' distingue limitação, prova e contraprova com redação e reanálise no mesmo contexto', () => {
    for (const {id} of grupos) {
      const texto = contexto(id);
      assert.match(texto, /secoes.*numero.*estado.*evidencia.*lacunas/u);
      assert.ok(!texto.includes('estado, evidencia localizada'));
      assert.ok(texto.includes('registrar_lote'));
      assert.match(texto, /evidencias_usadas.*IDs.*matriz/u);
      assert.match(texto, /pecas_usadas.*fontes_entrada/u);
      if ([1, 2, 5].includes(id)) {
        assert.match(texto.slice(0, 850), /registrar_lote.*evidencias_usadas/u);
        assert.match(texto.slice(0, 850), /página.*imagem/u);
      }
      for (const regra of [
        /falha de leitura.*evidência.*conferir/iu, /prova positiva/iu,
        /contraprova.*alternativa/iu, /ausência.*uma página/iu, /mesmo elemento.*revisão/iu,
        /vigência na data do protocolo/iu, /mudanças não solicitadas/iu,
        /título.*verificação.*providência/iu, /infinitivo/iu, /medidas.*unidades/iu,
        /antes de manter.*NÃO COMPROVADO.*reclassifique/iu,
        /DECISAO_DO_ANALISTA.*juízo/iu, /mesma unidade.*antes de comparar/iu,
      ]) assert.ok(regra.test(texto), 'G' + id + ' sem ' + regra);
    }
  });
  test(basename(plugin) + ' inclui a revisão de prova e redação na auditoria existente', () => {
    const auditoria = normalizar(lerTexto(ref('auditoria-final.md')));
    const porId = auditoria.split('## Auditoria de cada achado')[1].split('## Auditoria sistêmica')[0];
    assert.match(porId, /limitação de leitura.*omissão/iu);
    assert.match(porId, /título.*medidas.*situação.*providência/iu);
    assert.match(auditoria, /reanálise.*pendência anterior.*prova atual/iu);
    assert.ok(auditoria.includes('sem repetir a varredura'));
  });
  test(basename(plugin) + ' reduz o contexto fixo dos quinze grupos', () => {
    // Antes: ≥ 300.408 bytes / 41.979 palavras por plugin. Caminho da máquina
    // e lições opcionais não fazem parte do custo fixo.
    const fixo = grupos.map(({id}) => contexto(id)
      .replace(/^S = .*? \(cwd =/mu, 'S = S (cwd =')
      .replace(/^## Lições do analista\n[\s\S]*?(?=^## )/mu, '')).join('\n');
    const bytes = Buffer.byteLength(fixo), palavras = fixo.trim().split(/\s+/u).length;
    assert.ok(bytes < 277000 && palavras < 39000, bytes + ' bytes, ' + palavras + ' palavras');
  });
}
