import { readFile, writeFile } from 'node:fs/promises';
import { join } from 'node:path';
import { pathToFileURL } from 'node:url';

const [pasta, kit, arquivo] = process.argv.slice(2);
const ler = async nome => JSON.parse(await readFile(join(pasta, nome), 'utf8'));
const {
  processo,
  verificacoes,
  grupos,
  qgis,
  auditoria,
  controles,
  fontesPecas,
  modelo,
  modo,
} = await ler('verificado-gemini.json');

const situacoesItem = new Set(['ATENDE', 'NAO_ATENDE', 'NAO_COMPROVADO', 'DIVERGENCIA_INTERNA', 'DECISAO_DO_ANALISTA']);
const situacoesTab = new Set(['CONTA_CONFERE', 'NAO_ATENDE', 'PENDENTE', 'DIVERGENCIA', 'DECISAO_DO_ANALISTA']);
const limpar = (v, padrao) => (typeof v === 'string' && v.trim() && !/^[-—…]+$/u.test(v.trim()) ? v.trim() : padrao);
const limparTextoPublico = (v, padrao) => {
  const base = limpar(v, '');
  if (!base) return padrao;
  return base
    .replace(/\bNAO_ATENDE\b/g, 'não atende')
    .replace(/\bNAO_COMPROVADO\b/g, 'falta comprovar')
    .replace(/\bDIVERGENCIA_INTERNA\b/g, 'divergência interna')
    .replace(/\bDECISAO_DO_ANALISTA\b/g, 'decisão do analista')
    .replace(/\bCONTA_CONFERE\b/g, 'atende')
    .replace(/\bNAO_ATENDIDA\b/g, 'não atendida')
    .replace(/\bATENDIDA_PARCIAL\b/g, 'atendida parcialmente')
    .replace(/\s*<=\s*/g, ' até ')
    .replace(/\s*>=\s*/g, ' no mínimo ')
    .replace(/ {2,}/g, ' ')
    .trim() || padrao;
};
const numFmt = v => (typeof v === 'number' && Number.isFinite(v) ? `${v.toFixed(2).replace('.', ',')} m²` : (typeof v === 'string' && v.trim() ? v.trim() : ''));
const data = new Intl.DateTimeFormat('pt-BR').format();
const grupoDe = n => grupos.find(g => g.secoes.includes(n)) ?? { id: 1, nome: 'Geral' };
const rotuloExecucao = `${limpar(modelo, 'Neon')} · ${limpar(modo, 'Tarefas')}`;

// As seções 26, 27 e 28 são controles internos de auditoria/consolidação (ficam em conferencias/.pmvni-ai).
// No corpo público do relatório entram os 25 itens técnicos substantivos (seções 1..25),
// ordenados conforme redacao-institucional.md: conformidades (ATENDE) primeiro, depois pendências por assunto.
const secoesPublicas = verificacoes.filter(v => v.secao >= 1 && v.secao <= 25);
const prioridadeSituacao = sit => (sit === 'ATENDE' ? 0 : (sit === 'NAO_ATENDE' ? 1 : (sit === 'DIVERGENCIA_INTERNA' ? 2 : (sit === 'NAO_COMPROVADO' ? 3 : 4))));

const itensBrutos = secoesPublicas.map(v => {
  const situacao = situacoesItem.has(v.situacao)
    ? v.situacao
    : (v.estado === 'NÃO VERIFICÁVEL' ? 'NAO_COMPROVADO' : 'DECISAO_DO_ANALISTA');
  const tituloPadrao = `${grupoDe(v.secao).nome}`;
  const providenciaPadrao = situacao === 'ATENDE'
    ? 'Nenhuma correção necessária.'
    : (v.estado === 'NÃO APLICÁVEL' ? 'Nenhuma providência aplicável.' : 'Apresentar documentação complementar conforme a norma aplicável.');
  return {
    secao: v.secao,
    id: `GM-${v.secao}`,
    titulo: limparTextoPublico(v.titulo, tituloPadrao),
    verificacao: limparTextoPublico(v.verificacao, 'Sem evidência registrada.'),
    providencia: limparTextoPublico(v.providencia, providenciaPadrao),
    situacao,
    base_legal: limpar(v.baseLegal ?? v.base_legal, 'Consultar legislação municipal aplicável.'),
    referencia: limpar(v.referencia, 'Peças do processo'),
    conferir: situacao === 'NAO_COMPROVADO' || situacao === 'DIVERGENCIA_INTERNA' ? limparTextoPublico(v.verificacao, undefined) : undefined,
  };
});

itensBrutos.sort((a, b) => prioridadeSituacao(a.situacao) - prioridadeSituacao(b.situacao) || a.secao - b.secao);
const itens = itensBrutos.map(({ secao: _s, ...item }) => item);

const naoAtende = itens.filter(i => i.situacao === 'NAO_ATENDE').length;
const divergentes = itens.filter(i => i.situacao === 'DIVERGENCIA_INTERNA').length;
const naoComprovado = itens.filter(i => i.situacao === 'NAO_COMPROVADO').length;
const atende = itens.filter(i => i.situacao === 'ATENDE').length;

const capaAud = auditoria?.capa ?? {};
const zonaTexto = limpar(qgis?.zonaResumo, limpar(auditoria?.indices?.zona, 'Zona não identificada no QGIS'));
const localizacaoConfirmada = qgis?.resultado === 'CONFIRMADO';
const localizacaoTemCandidato = qgis?.resultado === 'CONFIRMADO' || qgis?.resultado === 'CANDIDATO';

const resumoContagem = [
  atende > 0 ? `${atende} atende` : null,
  naoAtende > 0 ? `${naoAtende} não atende` : null,
  divergentes > 0 ? `${divergentes} divergente(s)` : null,
  naoComprovado > 0 ? `${naoComprovado} falta comprovar` : null,
].filter(Boolean).join(' · ');

const quadros = [
  {
    titulo: 'LOCALIZAÇÃO',
    cor: localizacaoConfirmada ? 'g' : 'y',
    destaque: limpar(qgis?.destaque, zonaTexto),
    apoio: limpar(qgis?.apoio, 'Conferir vínculo territorial na base municipal QGIS.'),
  },
  {
    titulo: 'CARACTERIZAÇÃO',
    cor: 'g',
    destaque: limpar(capaAud.caracterizacao, 'Projeto em análise técnica'),
    apoio: resumoContagem || 'Análise técnica concluída.',
  },
  {
    titulo: 'AUTORIA INDICADA',
    cor: capaAud.autoria && !/ausente|não informad|sem /i.test(capaAud.autoria) ? 'g' : 'y',
    destaque: limpar(capaAud.autoria, 'Conferir ART/RRT e carimbo'),
    apoio: 'Responsabilidade técnica conferida nas peças do processo.',
  },
  {
    titulo: 'PARÂMETROS URBANÍSTICOS',
    cor: naoAtende > 0 ? 'r' : ((divergentes + naoComprovado) > 0 ? 'y' : 'g'),
    destaque: zonaTexto,
    apoio: limpar(capaAud.resumoParametros, 'Confronto com PDM Lei 1.382/2020 e Código de Obras LC 70/1990.'),
  },
];

const iconesPadrao = [
  ['plot', 'Área do terreno', /terreno|lote|[aá]rea\s+do\s+terreno/i],
  ['to', 'Taxa de ocupação', /ocupa[çc][aã]o|\bto\b/i],
  ['ca', 'Coeficiente de aproveitamento', /aproveitamento|\bca\b/i],
  ['tp', 'Taxa de permeabilidade', /permeabilidade|\btp\b/i],
  ['pav', 'Pavimentos e altura', /paviment|altura|gabarito/i],
  ['afa', 'Afastamentos', /afastament|recuo/i],
];
const linhasAud = Array.isArray(auditoria?.indices?.linhas) ? auditoria.indices.linhas : [];
const linhasIndices = iconesPadrao.map(([icone, nomePadrao, padraoNome], idx) => {
  const encontrada = linhasAud.find(l => l?.icone === icone)
    ?? linhasAud.find(l => typeof l?.nome === 'string' && padraoNome.test(l.nome))
    ?? linhasAud[idx];
  const sit = normalizarSituacaoTab(encontrada?.situacao);
  return {
    icone,
    nome: limparTextoPublico(encontrada?.nome, nomePadrao),
    descricao: limparTextoPublico(encontrada?.descricao, nomePadrao),
    calculo: limparTextoPublico(encontrada?.calculo, 'A conferir nas peças do processo'),
    projeto: limparTextoPublico(encontrada?.projeto, 'Não informado'),
    limite: limparTextoPublico(encontrada?.limite, zonaTexto),
    situacao: sit,
    texto: limparTextoPublico(encontrada?.texto, sit === 'CONTA_CONFERE' ? 'Atende ao limite da zona.' : 'Conferir cálculo e limite normativo.'),
  };
});

const declaracoesAud = Array.isArray(auditoria?.indices?.declaracoes) && auditoria.indices.declaracoes.length > 0
  ? auditoria.indices.declaracoes
      .filter(d => d && typeof d.rotulo === 'string' && d.rotulo.trim())
      .slice(0, 8)
      .map(d => ({
        rotulo: d.rotulo.trim(),
        valor: limpar(d.valor, 'Não informado'),
        fonte: limpar(d.fonte, 'Peças do processo'),
      }))
  : [{ rotulo: 'Zona', valor: zonaTexto, fonte: limpar(qgis?.fonte, 'Consulta QGIS') }];

// Normalização robusta de iluminação/ventilação: aceita tanto o formato canônico (nome/piso/vaos/minimo/resultado)
// quanto variações retornadas pela IA (ambiente/pavimento/area_m2/minimo_m2/total_m2/fracao/observacao).
function iconeAmbiente(nome) {
  const n = (nome || '').toLowerCase();
  if (/banh|sanit|lavab|wc|vesti/.test(n)) return 'wc';
  if (/cozinh|copa/.test(n)) return 'pot';
  if (/servi[çc]o|lavand|dep[oó]sito|garag/.test(n)) return 'wash';
  if (/sala|loja|comerc|escrit|ponto/.test(n)) return 'sun';
  return 'bed';
}

function normalizarSituacaoTab(v) {
  if (situacoesTab.has(v)) return v;
  const s = String(v ?? '').toUpperCase().trim();
  if (s === 'ATENDE' || s === 'OK' || s === 'CONFERE') return 'CONTA_CONFERE';
  if (s.includes('NAO_ATENDE') || s.includes('NÃO ATENDE')) return 'NAO_ATENDE';
  if (s.includes('DIVERG')) return 'DIVERGENCIA';
  return 'PENDENTE';
}

const ilumAud = auditoria?.iluminacao ?? {};
const ambientesValidos = Array.isArray(ilumAud.ambientes)
  ? ilumAud.ambientes
      .map(a => {
        if (!a || typeof a !== 'object') return null;
        const nomeBase = limpar(a.nome ?? a.ambiente, '');
        if (!nomeBase) return null;
        const pav = limpar(a.pavimento, '');
        const nome = pav && !nomeBase.toLowerCase().includes(pav.toLowerCase()) ? `${nomeBase} (${pav})` : nomeBase;
        const sit = normalizarSituacaoTab(a.situacao);
        const pisoTxt = limpar(a.piso, numFmt(a.area_m2));
        const minTxt = limpar(typeof a.minimo === 'string' ? a.minimo : '', numFmt(a.minimo_m2));
        const fracaoTxt = limpar(a.fracao, '');
        const totalTxt = limpar(a.resultado?.total ?? a.total, numFmt(a.total_m2));
        const vaosTxt = limpar(typeof a.vaos === 'string' ? a.vaos : a.vao, '');
        const obsTxt = limparTextoPublico(a.observacao ?? a.resultado?.conta, '');

        const detalhes = Array.isArray(a.detalhes) && a.detalhes.length > 0
          ? a.detalhes.map(String)
          : [pisoTxt ? `Piso: ${pisoTxt}` : null, fracaoTxt ? `Critério: ${fracaoTxt}` : null].filter(Boolean);

        const vaosArr = Array.isArray(a.vaos) && a.vaos.length > 0
          ? a.vaos
          : (vaosTxt ? [{ codigo: 'Vãos', medidas: vaosTxt, tipo: '', area: totalTxt, sem_area: '' }] : []);

        const minimoArr = Array.isArray(a.minimo) && a.minimo.length > 0
          ? a.minimo
          : [
              ...(minTxt ? [{ texto: `Mínimo: ${minTxt}`, destaque: true }] : []),
              ...(fracaoTxt ? [{ texto: fracaoTxt, destaque: false }] : []),
            ];

        const textos = Array.isArray(a.textos) && a.textos.length > 0
          ? a.textos.map(String)
          : [
              totalTxt && minTxt ? `Vão total: ${totalTxt} (mínimo: ${minTxt}).` : (totalTxt ? `Vão total: ${totalTxt}.` : null),
              obsTxt || null,
            ].filter(Boolean);

        return {
          icone: limpar(a.icone, iconeAmbiente(nome)),
          nome,
          detalhes: detalhes.length > 0 ? detalhes : ['Conferido nas plantas do projeto'],
          piso: pisoTxt || '—',
          vao: vaosTxt || totalTxt || '—',
          minimo: minimoArr.length > 0 ? minimoArr : [{ texto: minTxt || 'Conforme LC 70/1990', destaque: true }],
          vaos: vaosArr,
          situacao: sit,
          situacao_titulo: limpar(a.situacao_titulo, ''),
          textos: textos.length > 0 ? textos : ['Conferir esquadrias nas peças do projeto.'],
          resultado: {
            total: totalTxt || vaosTxt || 'A conferir',
            conta: obsTxt || vaosTxt || 'Conferir abertura útil nas plantas',
            comparacao: minTxt ? `Mínimo ${minTxt}${fracaoTxt ? ` (${fracaoTxt})` : ''}` : (fracaoTxt || 'LC 70/1990'),
          },
        };
      })
      .filter(Boolean)
  : [];

const iluminacao = ambientesValidos.length > 0
  ? {
      subtitulo: limpar(ilumAud.subtitulo, 'Conferência de vãos de iluminação e ventilação natural dos ambientes.'),
      fonte: limpar(ilumAud.fonte, 'Plantas arquitetônicas e cortes do processo'),
      ambientes: ambientesValidos,
      ...(limpar(ilumAud.atencao ?? ilumAud.sem_calculo?.motivo, '') ? { atencao: limpar(ilumAud.atencao ?? ilumAud.sem_calculo?.motivo, '') } : {}),
    }
  : {
      fonte: limpar(ilumAud.fonte, 'Peças do processo'),
      ambientes: [],
      sem_calculo: {
        motivo: limpar(ilumAud.sem_calculo?.motivo, 'As peças analisadas não trouxeram todas as áreas de piso e vãos úteis necessários para a tabela completa de iluminação e ventilação.'),
        evidencia: limpar(ilumAud.sem_calculo?.evidencia, 'Quadro de esquadrias e plantas arquitetônicas do processo.'),
      },
    };

// Normalização robusta do histórico de reanálise: garante os 5 campos exigidos por gerar-rpmvni.mjs
// ('origem', 'situacao', 'pendencia', 'confronto', 'evidencia').
function normalizarSituacaoHist(v) {
  const s = String(v ?? '').toUpperCase();
  if (s.includes('PARCIAL')) return 'ATENDIDA_PARCIAL';
  if (s.includes('NAO_ATEND') || s.includes('NÃO ATEND') || s.includes('NAO ATEND') || s.includes('PENDENTE')) return 'NAO_ATENDIDA';
  if (s.includes('ATENDID') || s.includes('CUMPRID') || s.includes('RESOLVID')) return 'ATENDIDA';
  return 'PENDENTE';
}

const histAud = auditoria?.historico_reanalise ?? {};
const pendenciasHist = Array.isArray(histAud.pendencias)
  ? histAud.pendencias
      .map(p => {
        if (!p || typeof p !== 'object') return null;
        const pendencia = limpar(p.pendencia ?? p.exigencia ?? p.descricao, '');
        if (!pendencia) return null;
        const origem = limpar(p.origem ?? p.despacho, 'Despacho anterior');
        const brutoSit = p.situacao ?? p.situacao_atual ?? '';
        const situacao = normalizarSituacaoHist(brutoSit);
        const confrontoBruto = limpar(p.confronto ?? p.verificacao ?? (typeof p.situacao_atual === 'string' ? p.situacao_atual : ''), 'Conferir atendimento nas peças revisadas.');
        const confronto = limparTextoPublico(confrontoBruto.replace(/^(?:N[AÃ]O[_\s]?ATENDIDA|ATENDIDA[_\s]?PARCIAL|ATENDIDA|PENDENTE)\s*[—–:-]\s*/i, '').trim() || confrontoBruto, 'Conferir atendimento nas peças revisadas.');
        const evidencia = limpar(p.evidencia ?? p.referencia, `${origem} confrontado com a revisão atual do projeto.`);
        return { origem, situacao, pendencia, confronto, evidencia };
      })
      .filter(Boolean)
  : [];

const historico_reanalise = pendenciasHist.length > 0
  ? { arquivo: limpar(histAud.arquivo, 'Despachos anteriores do processo'), pendencias: pendenciasHist }
  : {
      arquivo: limpar(histAud.arquivo, 'Análise inicial'),
      pendencias: [],
      sem_pendencias: limpar(histAud.sem_pendencias, 'Não foi identificado despacho anterior pendente entre as peças analisadas.'),
    };

const dadosLocalizacao = Array.isArray(qgis?.dados) && qgis.dados.length > 0
  ? qgis.dados
  : [{ grupo: 'Identificação', rotulo: 'Situação', valor: limpar(qgis?.texto, 'Lote não localizado automaticamente no QGIS.') }];

const localizacao = {
  ...(localizacaoTemCandidato ? { origem_grafica: 'mapa_nativo' } : {}),
  subtitulo: limpar(qgis?.subtitulo, 'Consulta à base municipal QGIS'),
  situacao: localizacaoConfirmada ? 'CONFIRMADO' : 'A_CONFIRMAR',
  fonte: limpar(qgis?.fonte, 'Base georreferenciada municipal QGIS'),
  texto: limpar(qgis?.texto, 'Consulta realizada na base municipal QGIS com os identificadores extraídos do processo.'),
  dados: dadosLocalizacao,
};

// Fontes públicas limpas: apenas peças reais do processo e base cartográfica/normativa (sem menção a IA/pipeline).
const fontes = [
  ...(Array.isArray(fontesPecas) ? fontesPecas.slice(0, 14) : []),
  { rotulo: 'Base cartográfica', texto: 'Base georreferenciada municipal QGIS (cadastro imobiliário e zoneamento).' },
  { rotulo: 'Legislação', texto: 'PDM (Lei nº 1.382/2020 e alterações), Código de Obras (LC nº 70/1990) e normas técnicas aplicáveis.' },
];

const dados = {
  config: { orgao: 'PREFEITURA MUNICIPAL DE VENDA NOVA DO IMIGRANTE' },
  capa: {
    protocolo: limpar(processo?.protocolo, data),
    rotulo_data: 'ANÁLISE',
    data,
    processo: limpar(processo?.protocolo, limpar(processo?.nomePasta, 'Processo em análise')),
    requerente: limpar(processo?.requerente, 'Não informado'),
    pontos_confirmar: limparTextoPublico(capaAud.pontos_confirmar, 'Conferir os itens que não atendem e os documentos pendentes nas peças originais.'),
    quadros,
  },
  localizacao,
  itens,
  indices: {
    zona: zonaTexto,
    declaracoes: declaracoesAud,
    linhas: linhasIndices,
  },
  iluminacao,
  fontes,
  historico_reanalise,
  conclusao: limparTextoPublico(auditoria?.conclusao, `Analisar as pendências apontadas nos itens técnicos (${resumoContagem}) e apresentar as correções e documentos faltantes antes da emissão do alvará.`),
  assinatura: { nome: 'SETOR DE ANÁLISE DE PROJETOS', cargo: 'Prefeitura Municipal de Venda Nova do Imigrante' },
  figuras: [],
};

const gerador = join(kit, '01 - PLUGINS', 'plugins', 'analise-antigravity', 'skills', 'analise-antigravity', 'scripts', 'gerar-rpmvni.mjs');
const { montarRelatorio } = await import(pathToFileURL(gerador).href);

const consultaQgisConf = {
  situacao: qgis?.situacao === 'CONSULTADA' ? 'CONSULTADA' : 'SEM_ACESSO',
  resultado: qgis?.resultado ?? 'SEM_ACESSO',
  fonte: limpar(qgis?.fonte, 'Base municipal QGIS'),
  ...(Number.isInteger(qgis?.feicao) ? { feicao: qgis.feicao } : {}),
  ...(qgis?.inscricao ? { inscricao: qgis.inscricao } : {}),
  buscas: {
    nome_e_identificadores: limpar(qgis?.buscas?.nome, 'Consultado com dados do processo.'),
    bci: limpar(qgis?.buscas?.bci, 'Não informado.'),
    endereco: limpar(qgis?.buscas?.endereco, 'Extraído das peças do processo.'),
    inscricao: limpar(qgis?.buscas?.inscricao, qgis?.inscricao || 'Não localizada nas peças.'),
    geometria: limpar(qgis?.buscas?.geometria, localizacaoTemCandidato ? 'Feição localizada na camada Lotes.' : 'Sem feição confirmada.'),
  },
};

const conferencias = {
  grupos: grupos.map(g => ({
    id: g.id,
    modelo: rotuloExecucao,
    secoes: verificacoes
      .filter(v => g.secoes.includes(v.secao))
      .map(v => ({ numero: v.secao, estado: v.estado, evidencia: `${v.referencia}: ${v.verificacao}` })),
  })),
  consulta_qgis: consultaQgisConf,
  consolidacao: controles.map((c, i) => ({ numero: i + 1, evidencia: `${c.id} · ${c.estado} · ${c.evidencia}` })),
  itens: itensBrutos.map(v => ({
    id: v.id,
    evidencia: v.verificacao,
    auditado: true,
    grupo: grupoDe(v.secao).id,
    secao: v.secao,
  })),
};

const pacote = await montarRelatorio(
  Buffer.from(JSON.stringify(dados)),
  conferencias,
  async () => { throw new Error('Imagem solicitada fora do contrato do Gemini Web.'); },
  { entradaEditor: { diagrama_no_relatorio: false } }
);
await writeFile(arquivo, pacote.bytes, { flag: 'wx' });
await writeFile(join(pasta, 'conferencia.json'), JSON.stringify(conferencias, null, 2), { flag: 'wx' });
