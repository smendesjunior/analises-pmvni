import { createHash } from 'node:crypto';
import { readdirSync, readFileSync } from 'node:fs';
import { join, posix } from 'node:path';

const plugins = '01 - PLUGINS';
const modelos = '02 - MODELOS DE DOCUMENTOS';
const relatorio = modelos + '/RELATORIO/MODELO HTML (USADO PELOS PLUGINS)';
const testes = 'tests/kit-scripts';

// O kit é externo ao Git. Só os insumos consumidos pela entrega entram no comprovante.
export function inventarioKit(raizKit) {
  const hashes = {};
  function visitar(pasta, incluir) {
    let itens;
    try {
      itens = readdirSync(join(raizKit, pasta), { withFileTypes: true });
    } catch (erro) {
      if (erro.code === 'ENOENT') return; // A comparação também enxerga remoções.
      throw erro;
    }
    for (const item of itens) {
      if (/^(desktop\.ini|node_modules|__pycache__|\.cache|\.git|cache)$|^~\$|\.(tmp|pyc)$/i.test(item.name)) continue;
      const relativo = pasta + '/' + item.name;
      if (!incluir(relativo, item)) continue;
      if (item.isDirectory()) visitar(relativo, incluir);
      if (item.isFile()) hashes[relativo] = createHash('sha256').update(readFileSync(join(raizKit, relativo))).digest('hex');
    }
  }
  visitar(plugins + '/plugins', p => /\/plugins\/(?:analise|comparativo)-[^/]+(?:\/|$)/.test(p));
  for (const catalogo of ['.agents/plugins', '.claude-plugin']) {
    visitar(plugins + '/' + catalogo, (_, item) => item.name === 'marketplace.json');
  }
  visitar(modelos, (_, item) => item.name === 'TEMPLATES_OFICIAIS.json');
  visitar(modelos + '/DESPACHO', (_, item) => item.name === 'REFERENCIAS' || /\.(docx|md)$/i.test(item.name));
  visitar(relatorio, (_, item) => /\.(html|css|png|json)$/i.test(item.name));
  if (!Object.keys(hashes).length) throw new Error('Kit ausente ou sem insumos de liberação em ' + raizKit);
  return hashes;
}

// Arestas inversas dos imports dos scripts e das leituras dinâmicas de referências.
// Os testes invocam scripts tanto pelo arquivo quanto por cli(plugin, 'nome', ...).
const consumidores = {
  'indices.mjs': ['montar-dados.mjs', 'gerar-rpmvni.mjs'],
  'roteiro.mjs': ['contexto-grupo.mjs', 'matriz.mjs'],
  'matriz.mjs': ['conferir-grupo.mjs', 'gerar-rpmvni.mjs'],
  'preparar-peca.mjs': ['etapas.mjs'],
  'etapas.mjs': ['montar-dados.mjs', 'gerar-rpmvni.mjs'],
  // O lote também verifica a origem, o UUID e a função do perfil retornado pelo gerador.
  'sessoes.mjs': ['gerar-rpmvni.mjs', 'delegar.mjs', 'conferir-lote.mjs'],
  'conferir-publicacao.mjs': ['gerar-rpmvni.mjs'],
  'resolver-kit.mjs': ['consultar-norma.mjs'],
  'comum.mjs': ['comparar.mjs', 'conferir-comparacao.mjs', 'parear.mjs', 'preparar-pecas.mjs'],
  'grupos.json': ['contexto-grupo.mjs', 'montar-dados.mjs', 'matriz.mjs', 'delegar.mjs', 'gerar-rpmvni.mjs',
    'conferir-grupo.mjs', 'conferir-lote.mjs', 'etapas.mjs'],
  'ocorrencias-frequentes.json': ['contexto-grupo.mjs', 'montar-dados.mjs', 'matriz.mjs', 'conferir-grupo.mjs', 'etapas.mjs'],
  'perfil-auditoria.json': ['gerar-rpmvni.mjs', 'delegar.mjs'],
  'perfil-grafica.json': ['gerar-rpmvni.mjs', 'delegar.mjs'],
  'dados_modelo.json': ['gerar-rpmvni.mjs', 'indices.mjs'],
  'comparacao-contrato.md': ['conferir-comparacao.mjs'],
};
for (const nome of ['checklist-mestre', 'fluxo-tecnico', 'relatorio-editavel', 'conferencias-complementares',
  'territorio-pdf', 'fontes-do-kit', 'leitura-arquitetonica', 'manifesto-resultado', 'redacao-institucional']) {
  consumidores[nome + '.md'] = ['contexto-grupo.mjs'];
}
for (const nome of ['grupo.md', 'grafico.md', 'auditor.md']) consumidores[nome] = ['delegar.mjs'];

export function impactoKit(raizRepo, anterior, atual) {
  const caminhos = new Set([...Object.keys(anterior ?? {}), ...Object.keys(atual)]);
  const alterados = [...caminhos].filter(p => anterior?.[p] !== atual[p]).sort();
  const doPlugin = alterados.filter(p => p.startsWith(plugins + '/'));
  const resultado = {
    alterados, node: [],
    modelos: !anterior || alterados.some(p => p.startsWith(modelos + '/')),
    plugins: !anterior || doPlugin.length > 0,
    comparativo: !anterior || doPlugin.some(p => p.includes('/comparativo-') || p.endsWith('/marketplace.json')),
  };
  if (!resultado.plugins) return resultado;

  const arquivos = readdirSync(join(raizRepo, testes)).filter(n => n.endsWith('.test.mjs')).sort();
  if (!arquivos.length) throw new Error('Nenhum teste disponível em ' + testes);
  const selecionar = new Set();
  if (!anterior) {
    resultado.node = arquivos.map(n => testes + '/' + n);
    return resultado;
  }

  // documentacao confere manifestos, catálogos e a paridade entre provedores.
  selecionar.add('documentacao.test.mjs');
  const literais = new Map(arquivos.map(n => {
    const fonte = readFileSync(join(raizRepo, testes, n), 'utf8');
    return [n, new Set([...fonte.matchAll(/['"]([\w.-]+)['"]/g)].map(m => m[1]))];
  }));
  for (const caminho of doPlugin) {
    const nome = posix.basename(caminho);
    const atingidos = new Set([nome]);
    for (const item of atingidos) {
      for (const consumidor of consumidores[item] ?? []) atingidos.add(consumidor);
    }
    let coberto = false;
    for (const [teste, nomes] of literais) {
      for (const item of atingidos) {
        if (nomes.has(item) || (item.endsWith('.mjs') && nomes.has(item.slice(0, -4)))) {
          selecionar.add(teste);
          if (teste !== 'documentacao.test.mjs') coberto = true;
          break;
        }
      }
    }
    // Um script novo ou removido sem chamada conhecida não pode passar sem verificação.
    if (!coberto && caminho.includes('/scripts/')) {
      for (const teste of arquivos) {
        if (caminho.includes('/comparativo-') ? /comparativo|medidas|lacunas-validacao/.test(teste) : teste !== 'comparativo.test.mjs') {
          selecionar.add(teste);
        }
      }
    }
  }
  resultado.node = arquivos.filter(n => selecionar.has(n)).map(n => testes + '/' + n);
  return resultado;
}
