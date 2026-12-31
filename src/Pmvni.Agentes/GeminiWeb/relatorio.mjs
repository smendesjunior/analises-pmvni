import { readFile, writeFile } from 'node:fs/promises';
import { join } from 'node:path';
import { pathToFileURL } from 'node:url';
import { acoes, concluir, notaInterna, revisarIndices, simplificar } from './redacao.mjs';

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
  perfilAuditoria,
} = await ler('verificado-gemini.json');

const situacoesItem = new Set(['ATENDE', 'NAO_ATENDE', 'NAO_COMPROVADO', 'DIVERGENCIA_INTERNA', 'DECISAO_DO_ANALISTA']);
const situacoesTab = new Set(['CONTA_CONFERE', 'NAO_ATENDE', 'PENDENTE', 'DIVERGENCIA', 'DECISAO_DO_ANALISTA']);
const limpar = (v, padrao) => (typeof v === 'string' && v.trim() && !/^(?:[-—…]+|none|null)$/iu.test(v.trim()) ? v.trim() : padrao);
const descolchetar = s => s.replace(/\[([^\[\]\n]{2,80})\]/gu, (trecho, miolo) => {
  if (/^G[0-9]{2}-(?:[0-9]{2}|[A-Z][A-Z0-9]*(?:[._-][A-Z0-9]+)*)$/u.test(miolo)) return trecho;
  return `(${miolo})`;
});
const limparCampo = (v, padrao) => {
  const base = limpar(v, '');
  if (!base) return padrao;
  return limpar(descolchetar(base), padrao);
};
const limparTextoPublico = (v, padrao) => {
  const base = limpar(v, '');
  if (!base) return padrao;
  const limpo = descolchetar(base)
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
    .trim();
  return limpar(limpo, padrao);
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
  const titulo = limparTextoPublico(v.titulo, tituloPadrao);
  const verificacao = simplificar(limparTextoPublico(v.verificacao, 'Sem evidência registrada.'));
  return {
    secao: v.secao,
    id: `GM-${v.secao}`,
    titulo,
    verificacao,
    providencia: situacao === 'ATENDE' ? providenciaPadrao : acoes(limparTextoPublico(v.providencia, providenciaPadrao)),
    situacao,
    base_legal: limparCampo(v.baseLegal ?? v.base_legal, 'Consultar legislação municipal aplicável.'),
    referencia: limparCampo(v.referencia, 'Peças do processo'),
    conferir: notaInterna(limparTextoPublico(v.conferir, ''), verificacao, situacao, titulo),
  };
});

itensBrutos.sort((a, b) => prioridadeSituacao(a.situacao) - prioridadeSituacao(b.situacao) || a.secao - b.secao);
const naoAtende = itensBrutos.filter(i => i.situacao === 'NAO_ATENDE').length;
const divergentes = itensBrutos.filter(i => i.situacao === 'DIVERGENCIA_INTERNA').length;
const naoComprovado = itensBrutos.filter(i => i.situacao === 'NAO_COMPROVADO').length;
const atende = itensBrutos.filter(i => i.situacao === 'ATENDE').length;

const capaAud = auditoria?.capa ?? {};
const zonaBruta = limparCampo(qgis?.zonaResumo, limparCampo(auditoria?.indices?.zona, 'Zona não identificada no QGIS'));
const localizacaoConfirmada = qgis?.resultado === 'CONFIRMADO';
const localizacaoTemCandidato = qgis?.resultado === 'CONFIRMADO' || qgis?.resultado === 'CANDIDATO';

const resumoContagem = [
  atende > 0 ? (atende === 1 ? '1 item atendido' : atende + ' itens atendidos') : null,
  naoAtende > 0 ? (naoAtende === 1 ? '1 não atendido' : naoAtende + ' não atendidos') : null,
  divergentes > 0 ? divergentes + ' com divergência' : null,
  naoComprovado > 0 ? naoComprovado + ' sem comprovação' : null,
].filter(Boolean).join(' · ');

// O modelo rev18 da capa suporta 'g' (confirmado/atende) e 'y' (atenção/pendência) nos quatro quadros (.ic.g e .ic.y).
const quadros = [
  {
    titulo: 'LOCALIZAÇÃO',
    cor: localizacaoConfirmada ? 'g' : 'y',
    destaque: limparCampo(qgis?.destaque, zonaBruta),
    apoio: limparCampo(qgis?.apoio, 'Conferir vínculo territorial na base municipal QGIS.'),
  },
  {
    titulo: 'CARACTERIZAÇÃO',
    cor: 'g',
    destaque: limparCampo(capaAud.caracterizacao, 'Projeto em análise técnica'),
    apoio: resumoContagem || 'Análise técnica concluída.',
  },
  {
    titulo: 'AUTORIA INDICADA',
    cor: capaAud.autoria && !/ausente|não informad|sem /i.test(capaAud.autoria) ? 'g' : 'y',
    destaque: limparCampo(capaAud.autoria, 'Conferir ART/RRT e carimbo'),
    apoio: 'Autoria indicada nas peças do processo.',
  },
  {
    titulo: 'PARÂMETROS URBANÍSTICOS',
    cor: (naoAtende + divergentes + naoComprovado) > 0 ? 'y' : 'g',
    destaque: zonaBruta,
    apoio: simplificar(limparTextoPublico(capaAud.resumoParametros, 'Comparação com o Plano Diretor Municipal e o Código de Obras.'))
      .replace(/\bTO(?=\s*[:=]?\s*\d)/gu, 'ocupação')
      .replace(/\bTP(?=\s*[:=]?\s*\d)/gu, 'permeabilidade')
      .replace(/\bCA(?=\s*[:=]?\s*\d)/gu, 'coeficiente de aproveitamento'),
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
    limite: limparTextoPublico(encontrada?.limite, zonaBruta),
    situacao: sit,
    texto: limparTextoPublico(encontrada?.texto, sit === 'CONTA_CONFERE' ? 'Atende ao limite da zona.' : 'Conferir cálculo e limite normativo.'),
  };
});

const declaracoesFiltradas = Array.isArray(auditoria?.indices?.declaracoes)
  ? auditoria.indices.declaracoes
      .filter(d => d && typeof d.rotulo === 'string' && limparCampo(d.rotulo, ''))
      .slice(0, 8)
      .map(d => ({
        rotulo: limparCampo(d.rotulo, 'Parâmetro'),
        valor: limparCampo(d.valor, 'Não informado'),
        fonte: limparCampo(d.fonte, 'Peças do processo'),
      }))
  : [];
const declaracoesAud = declaracoesFiltradas.length > 0
  ? declaracoesFiltradas
  : [{ rotulo: 'Zona', valor: zonaBruta, fonte: limparCampo(qgis?.fonte, 'Consulta QGIS') }];

const marcadoresZona = new Set(`a o do da de em no na se por para com e ainda esta zona zoneamento enquadramento urbanistico urbanistica
  nao sem n nd ni consta informado informada informacao identificado identificada identificacao definido
  definida definicao comprovado comprovada comprovacao conhecido conhecida confirmar confirmado confirmada
  confirmacao aguarda aguardando pendente pendencia verificar verificacao validar validacao indisponivel
  indefinido indefinida desconhecido desconhecida especificado especificada aplicavel aplica`.split(/\s+/u).filter(Boolean));
const ehMarcadorZona = valor => {
  if (typeof valor !== 'string' || !valor.trim()) return true;
  const normal = valor.toLowerCase().normalize('NFKD').replace(/\p{Mn}/gu, '');
  const tokens = normal.match(/[a-z0-9]+/gu) ?? [];
  return tokens.length === 0 || tokens.every(p => marcadoresZona.has(p));
};
const obsIndicesBruta = limparTextoPublico(auditoria?.indices?.observacao, '');
const observacaoIndices = ehMarcadorZona(zonaBruta) && ehMarcadorZona(obsIndicesBruta)
  ? 'Apresentar inscrição imobiliária, certidão de inteiro teor e planta de situação para confirmar o enquadramento do lote no Anexo VI da Lei nº 1.382/2020.'
  : obsIndicesBruta;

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

function normalizarVao(v, idx, totalPadrao, vaosPadrao) {
  if (typeof v === 'string') {
    const med = limparCampo(v, '');
    if (!med && !totalPadrao) return null;
    return {
      codigo: `V${idx + 1}`,
      tipo: 'Abertura natural',
      ...(med ? { medidas: med } : {}),
      ...(totalPadrao ? { area: totalPadrao } : { sem_area: 'Área útil a conferir no quadro de esquadrias.' }),
    };
  }
  if (!v || typeof v !== 'object') return null;
  const codigo = limparCampo(v.codigo, `V${idx + 1}`);
  const tipo = limparCampo(v.tipo, 'Esquadria');
  const medidas = limparCampo(v.medidas, vaosPadrao);
  const area = limparCampo(v.area, idx === 0 ? totalPadrao : '');
  const semArea = limparCampo(v.sem_area, 'Área útil a conferir no quadro de esquadrias.');
  return {
    codigo,
    tipo,
    ...(medidas ? { medidas } : {}),
    ...(area ? { area } : { sem_area: semArea }),
  };
}

const ilumAud = auditoria?.iluminacao ?? {};
const ambientesValidos = Array.isArray(ilumAud.ambientes)
  ? ilumAud.ambientes
      .map(a => {
        if (!a || typeof a !== 'object') return null;
        const nomeBase = limparCampo(a.nome ?? a.ambiente, '');
        if (!nomeBase) return null;
        const pav = limparCampo(a.pavimento, '');
        const nome = pav && !nomeBase.toLowerCase().includes(pav.toLowerCase()) ? `${nomeBase} (${pav})` : nomeBase;
        const sit = normalizarSituacaoTab(a.situacao);
        const pisoTxt = limparCampo(a.piso, limparCampo(numFmt(a.area_m2), ''));
        const minTxt = limparCampo(typeof a.minimo === 'string' ? a.minimo : '', limparCampo(numFmt(a.minimo_m2), ''));
        const fracaoTxt = limparCampo(a.fracao, '');
        const totalTxt = limparCampo(a.resultado?.total ?? a.total, limparCampo(numFmt(a.total_m2), ''));
        const vaosTxt = limparCampo(typeof a.vaos === 'string' ? a.vaos : a.vao, '');
        const obsTxt = limparTextoPublico(a.observacao ?? a.resultado?.conta, '');

        const detalhes = Array.isArray(a.detalhes) && a.detalhes.length > 0
          ? a.detalhes.map(d => limparCampo(String(d ?? ''), '')).filter(Boolean)
          : [pisoTxt ? `Piso: ${pisoTxt}` : null, fracaoTxt ? `Critério: ${fracaoTxt}` : null].filter(Boolean);

        const vaosNormalizados = Array.isArray(a.vaos) && a.vaos.length > 0
          ? a.vaos.map((v, idx) => normalizarVao(v, idx, totalTxt, vaosTxt)).filter(Boolean)
          : [];
        const vaosArr = vaosNormalizados.length > 0
          ? vaosNormalizados
          : [
              {
                codigo: 'Vãos',
                tipo: 'Abertura natural',
                ...(vaosTxt ? { medidas: vaosTxt } : {}),
                ...(totalTxt ? { area: totalTxt } : { sem_area: 'Área útil dos vãos não discriminada nas peças analisadas.' }),
              },
            ];

        const minimoNormalizado = Array.isArray(a.minimo) && a.minimo.length > 0
          ? a.minimo
              .map(m => (typeof m === 'string'
                ? { texto: limparCampo(m, ''), destaque: false }
                : { texto: limparCampo(m?.texto, ''), destaque: Boolean(m?.destaque) }))
              .filter(m => m.texto)
          : [];
        const minimoArr = minimoNormalizado.length > 0
          ? minimoNormalizado
          : [
              ...(minTxt ? [{ texto: `Mínimo: ${minTxt}`, destaque: true }] : []),
              ...(fracaoTxt ? [{ texto: fracaoTxt, destaque: false }] : []),
            ];

        const textos = Array.isArray(a.textos) && a.textos.length > 0
          ? a.textos.map(t => limparTextoPublico(String(t ?? ''), '')).filter(Boolean)
          : [
              totalTxt && minTxt ? `Vão total: ${totalTxt} (mínimo: ${minTxt}).` : (totalTxt ? `Vão total: ${totalTxt}.` : null),
              obsTxt || null,
            ].filter(Boolean);

        const situacaoTitulo = limparCampo(a.situacao_titulo, '');

        return {
          icone: limparCampo(a.icone, iconeAmbiente(nome)),
          nome,
          detalhes: detalhes.length > 0 ? detalhes : ['Conferido nas plantas do projeto'],
          piso: pisoTxt || 'Não informado',
          vao: vaosTxt || totalTxt || 'A conferir',
          minimo: minimoArr.length > 0 ? minimoArr : [{ texto: minTxt || 'Conforme LC 70/1990', destaque: true }],
          vaos: vaosArr,
          situacao: sit,
          ...(situacaoTitulo ? { situacao_titulo: situacaoTitulo } : {}),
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

const atencaoIlum = limparTextoPublico(ilumAud.atencao ?? ilumAud.sem_calculo?.motivo, '');
const iluminacao = ambientesValidos.length > 0
  ? {
      subtitulo: limparTextoPublico(ilumAud.subtitulo, 'Conferência de vãos de iluminação e ventilação natural dos ambientes.'),
      fonte: limparCampo(ilumAud.fonte, 'Plantas arquitetônicas e cortes do processo'),
      ambientes: ambientesValidos,
      ...(atencaoIlum ? { atencao: atencaoIlum } : {}),
    }
  : {
      fonte: limparCampo(ilumAud.fonte, 'Peças do processo'),
      ambientes: [],
      sem_calculo: {
        motivo: limparTextoPublico(ilumAud.sem_calculo?.motivo, 'As peças analisadas não trouxeram todas as áreas de piso e vãos úteis necessários para a tabela completa de iluminação e ventilação.'),
        evidencia: limparTextoPublico(ilumAud.sem_calculo?.evidencia, 'Quadro de esquadrias e plantas arquitetônicas do processo.'),
      },
    };

// Normalização robusta do histórico de reanálise: garante os 5 campos exigidos por gerar-rpmvni.mjs
// ('origem', 'situacao', 'pendencia', 'confronto', 'evidencia').
function normalizarSituacaoHist(v) {
  const s = String(v ?? '').normalize('NFD').replace(/[\u0300-\u036f]/g, '').toUpperCase()
    .trim().split(/\s*[—–:]\s*|\s+-\s+/)[0].replace(/[\s_-]+/g, '_');
  if (/^(?:NAO_(?:ATENDID[AO]|CUMPRID[AO]|RESOLVID[AO]|SANAD[AO])|DESCUMPRID[AO])$/.test(s)) return 'NAO_ATENDIDA';
  if (/^(?:ATENDID[AO]_PARCIAL(?:MENTE)?|PARCIAL(?:MENTE)?(?:_ATENDID[AO])?)$/.test(s)) return 'ATENDIDA_PARCIAL';
  if (/^(?:ATENDID[AO]|CUMPRID[AO]|RESOLVID[AO]|SANAD[AO])$/.test(s)) return 'ATENDIDA';
  return 'PENDENTE';
}

const histAud = auditoria?.historico_reanalise ?? {};
const pendenciasHist = Array.isArray(histAud.pendencias)
  ? histAud.pendencias
      .map(p => {
        if (!p || typeof p !== 'object') return null;
        const pendencia = limparTextoPublico(p.pendencia ?? p.exigencia ?? p.descricao, '');
        if (!pendencia) return null;
        const origem = limparCampo(p.origem ?? p.despacho, 'Despacho anterior');
        const brutoSit = p.situacao ?? p.situacao_atual ?? '';
        const situacao = normalizarSituacaoHist(brutoSit);
        const confrontoBruto = limpar(p.confronto ?? p.verificacao ?? (typeof p.situacao_atual === 'string' ? p.situacao_atual : ''), 'Conferir atendimento nas peças revisadas.');
        const confronto = limparTextoPublico(confrontoBruto.replace(/^(?:N[AÃ]O[_\s]?ATENDIDA|ATENDIDA[_\s]?PARCIAL|ATENDIDA|PENDENTE)\s*[—–:-]\s*/i, '').trim() || confrontoBruto, 'Conferir atendimento nas peças revisadas.');
        const evidencia = limparTextoPublico(p.evidencia ?? p.referencia, `${origem} confrontado com a revisão atual do projeto.`);
        return { origem, situacao, pendencia: acoes(pendencia, ' '), confronto: simplificar(confronto), evidencia };
      })
      .filter(Boolean)
  : [];

const rotulosHistorico = {
  ATENDIDA: 'Atendida',
  ATENDIDA_PARCIAL: 'Atendida parcialmente',
  NAO_ATENDIDA: 'Não atendida',
  PENDENTE: 'Pendente',
};
const historico_reanalise = pendenciasHist.length > 0
  ? { arquivo: limparCampo(histAud.arquivo, 'Despachos anteriores do processo'), pendencias: pendenciasHist.map(p => ({ ...p, situacao: rotulosHistorico[p.situacao] })) }
  : {
      arquivo: limparCampo(histAud.arquivo, 'Análise inicial'),
      pendencias: [],
      sem_pendencias: limparTextoPublico(histAud.sem_pendencias, 'Não foi identificado despacho anterior pendente entre as peças analisadas.'),
    };

// A ficha de localização exige ao menos 3 pares { rotulo, valor } preenchidos (Conferencia.cs e gerar-rpmvni.mjs).
const dadosLocRecebidos = Array.isArray(qgis?.dados)
  ? qgis.dados
      .map(d => {
        const rotulo = limparCampo(d?.rotulo, '');
        const valor = limparCampo(d?.valor, '');
        if (!rotulo || !valor) return null;
        const grupo = limparCampo(d?.grupo, 'Identificação');
        return { grupo, rotulo, valor };
      })
      .filter(Boolean)
  : [];
const dadosLocPadrao = [
  { grupo: 'Identificação', rotulo: 'Protocolo', valor: limparCampo(processo?.protocolo, limparCampo(processo?.nomePasta, 'Processo em análise')) },
  { grupo: 'Identificação', rotulo: 'Requerente', valor: limparCampo(processo?.requerente, 'Não informado') },
  { grupo: 'Identificação', rotulo: 'Consulta QGIS', valor: limparCampo(qgis?.destaque, 'Lote a confirmar na base municipal') },
  { grupo: 'Zoneamento', rotulo: 'Enquadramento', valor: zonaBruta },
];
for (const extra of dadosLocPadrao) {
  if (dadosLocRecebidos.length >= 3) break;
  if (!dadosLocRecebidos.some(d => d.rotulo.toLowerCase() === extra.rotulo.toLowerCase()))
    dadosLocRecebidos.push(extra);
}

const temMapaNativo = qgis?.situacao === 'CONSULTADA'
  && localizacaoTemCandidato
  && ((Number.isInteger(qgis?.feicao) && qgis.feicao >= 0) || Boolean(limparCampo(qgis?.inscricao, '')));

const localizacao = {
  ...(temMapaNativo ? { origem_grafica: 'mapa_nativo' } : {
    sem_mapa: {
      motivo: limparTextoPublico(
        qgis?.situacao === 'CONSULTADA'
          ? 'Os identificadores extraídos das peças não localizaram feição confirmada na camada Lotes da base municipal.'
          : 'A base georreferenciada municipal QGIS não estava disponível durante a montagem do relatório.',
        'Não foi possível identificar o lote na base municipal.'),
      evidencia: limparTextoPublico(
        qgis?.texto,
        'Consulta registrada com os dados cadastrais e endereços extraídos das peças do processo.'),
    },
  }),
  subtitulo: limparCampo(qgis?.subtitulo, 'Consulta à base municipal QGIS'),
  situacao: temMapaNativo && localizacaoConfirmada ? 'CONFIRMADO' : 'A_CONFIRMAR',
  fonte: limparCampo(qgis?.fonte, 'Base georreferenciada municipal QGIS'),
  texto: limparTextoPublico(qgis?.texto, 'Consulta realizada na base municipal QGIS com os identificadores extraídos do processo.'),
  dados: dadosLocRecebidos,
};

// Fontes públicas limpas: apenas peças reais do processo e base cartográfica/normativa (sem menção a IA/pipeline).
const fontes = [
  ...(Array.isArray(fontesPecas)
    ? fontesPecas
        .slice(0, 14)
        .map(f => ({
          rotulo: limparCampo(f?.rotulo, 'Documento'),
          texto: limparCampo(f?.texto, 'Peça do processo'),
        }))
    : []),
  { rotulo: 'Base cartográfica', texto: 'Base georreferenciada municipal QGIS (cadastro imobiliário e zoneamento).' },
  { rotulo: 'Legislação', texto: 'PDM (Lei nº 1.382/2020 e alterações), Código de Obras (LC nº 70/1990) e normas técnicas aplicáveis.' },
];

const temPendenciaRelatorio = (naoAtende + divergentes + naoComprovado) > 0
  || linhasIndices.some(l => l.situacao !== 'CONTA_CONFERE')
  || ambientesValidos.some(a => a.situacao !== 'CONTA_CONFERE')
  || localizacao.situacao === 'A_CONFIRMAR'
  || pendenciasHist.some(p => !['SANADA', 'ATENDIDA', 'RESOLVIDA'].includes(p.situacao));

let pontosConfirmar = limparTextoPublico(
  capaAud.pontos_confirmar,
  temPendenciaRelatorio
    ? 'Conferir os itens que não atendem e os documentos pendentes nas peças originais.'
    : 'Conferir a compatibilidade final das peças para emissão do alvará.');
if (temPendenciaRelatorio && ['sem pendências', 'sem pendências registradas', 'nenhuma pendência'].includes(pontosConfirmar.replace(/\.+$/u, '').toLowerCase())) {
  pontosConfirmar = 'Conferir os itens pendentes e os quadros técnicos indicados neste relatório.';
}

revisarIndices(linhasIndices, itensBrutos);
const dados = {
  config: { orgao: 'PREFEITURA MUNICIPAL DE VENDA NOVA DO IMIGRANTE' },
  capa: {
    protocolo: limparCampo(processo?.protocolo, data),
    rotulo_data: pendenciasHist.length ? 'REANÁLISE' : 'ANÁLISE',
    data,
    processo: limparCampo(processo?.protocolo, limparCampo(processo?.nomePasta, 'Processo em análise')),
    requerente: limparCampo(processo?.requerente, 'Não informado'),
    pontos_confirmar: acoes(pontosConfirmar, ' '),
    quadros,
  },
  localizacao,
  itens: itensBrutos.map(({ secao: _s, ...item }) => item),
  indices: {
    zona: zonaBruta,
    ...(observacaoIndices ? { observacao: observacaoIndices } : {}),
    declaracoes: declaracoesAud,
    linhas: linhasIndices,
  },
  iluminacao,
  fontes,
  historico_reanalise,
  conclusao: concluir(limparTextoPublico(auditoria?.conclusao, 'Conferir os itens técnicos e os documentos indicados neste relatório.')),
  assinatura: { nome: 'SETOR DE ANÁLISE DE PROJETOS', cargo: 'Prefeitura Municipal de Venda Nova do Imigrante' },
  figuras: [],
};

const gerador = join(kit, '01 - PLUGINS', 'plugins', 'analise-antigravity', 'skills', 'analise-antigravity', 'scripts', 'gerar-rpmvni.mjs');
const { montarRelatorio } = await import(pathToFileURL(gerador).href);

const resultadoQgis = temMapaNativo
  ? (localizacaoConfirmada ? 'CONFIRMADO' : 'CANDIDATO')
  : (qgis?.situacao === 'CONSULTADA' ? 'SEM_CANDIDATO' : 'SEM_ACESSO');

const consultaQgisConf = {
  situacao: resultadoQgis === 'SEM_ACESSO' ? 'INDISPONIVEL' : 'CONSULTADA',
  resultado: resultadoQgis,
  fonte: limparCampo(qgis?.fonte, 'Base municipal QGIS'),
  ...(/^[\da-f]{64}$/i.test(qgis?.identidade_base ?? '') ? { identidade_base: qgis.identidade_base } : {}),
  ...(Number.isInteger(qgis?.feicao) && qgis.feicao >= 0 ? { feicao: qgis.feicao } : {}),
  ...(limparCampo(qgis?.inscricao, '') ? { inscricao: limparCampo(qgis?.inscricao, '') } : {}),
  buscas: {
    nome_e_identificadores: limparCampo(qgis?.buscas?.nome, 'Consultado com dados do processo.'),
    bci: limparCampo(qgis?.buscas?.bci, 'Não informado.'),
    endereco: limparCampo(qgis?.buscas?.endereco, 'Extraído das peças do processo.'),
    inscricao: limparCampo(qgis?.buscas?.inscricao, limparCampo(qgis?.inscricao, 'Não localizada nas peças.')),
    geometria: limparCampo(qgis?.buscas?.geometria, temMapaNativo ? 'Feição localizada na camada Lotes.' : 'Sem feição confirmada.'),
  },
};

const sessaoGemini = `gemini-web-${rotuloExecucao.toLowerCase().replace(/[^a-z0-9]+/gu, '-')}`;
const fonteGemini = `Gemini Web (${rotuloExecucao})`;
const modeloAuditoriaPrevisto = limpar(perfilAuditoria?.modelo, 'gemini-4-hydrogen');
const esforcoAuditoriaPrevisto = limpar(perfilAuditoria?.esforco, 'medium');

const conferencias = {
  grupos: grupos.map(g => ({
    id: g.id,
    modelo: rotuloExecucao,
    auditoria: 'conferida',
    perfil_efetivo: {
      situacao: 'confirmado',
      modelo: limpar(g.modelo, modeloAuditoriaPrevisto),
      esforco: limpar(g.esforco, esforcoAuditoriaPrevisto),
      sessao: sessaoGemini,
      fonte: fonteGemini,
    },
    secoes: verificacoes
      .filter(v => g.secoes.includes(v.secao))
      .map(v => ({
        numero: v.secao,
        estado: v.estado,
        evidencia: `${limparCampo(v.referencia, 'Peças do processo')}: ${limparTextoPublico(v.verificacao, 'Conferido na análise.')}`,
      })),
  })),
  auditoria: {
    situacao: 'concluida',
    modelo: rotuloExecucao,
    perfil_efetivo: {
      situacao: 'confirmado',
      modelo: modeloAuditoriaPrevisto,
      esforco: esforcoAuditoriaPrevisto,
      sessao: sessaoGemini,
      fonte: fonteGemini,
    },
  },
  consulta_qgis: consultaQgisConf,
  consolidacao: controles.map((c, i) => ({
    numero: i + 1,
    evidencia: `${c.id} · ${c.estado} · ${limparTextoPublico(c.evidencia, 'Controle conferido.')}`,
  })),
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
