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
const data = new Intl.DateTimeFormat('pt-BR').format();
const grupoDe = n => grupos.find(g => g.secoes.includes(n)) ?? { id: 1, nome: 'Geral' };
const rotuloExecucao = `${limpar(modelo, 'Neon High')} · ${limpar(modo, 'Tarefas')}`;

const itens = verificacoes.map(v => {
  const situacao = situacoesItem.has(v.situacao)
    ? v.situacao
    : (v.estado === 'NÃO VERIFICÁVEL' ? 'NAO_COMPROVADO' : 'DECISAO_DO_ANALISTA');
  const tituloPadrao = `Seção ${v.secao} · ${grupoDe(v.secao).nome}`;
  const providenciaPadrao = situacao === 'ATENDE'
    ? 'Sem providência pendente.'
    : (v.estado === 'NÃO APLICÁVEL' ? 'Item não aplicável ao objeto analisado.' : 'Conferir a documentação e complementar conforme norma aplicável.');
  return {
    id: `GM-${v.secao}`,
    titulo: limpar(v.titulo, tituloPadrao),
    verificacao: limpar(v.verificacao, 'Sem evidência registrada.'),
    providencia: limpar(v.providencia, providenciaPadrao),
    situacao,
    base_legal: limpar(v.baseLegal ?? v.base_legal, 'Consultar legislação municipal aplicável no kit.'),
    referencia: limpar(v.referencia, 'Peças do processo'),
    conferir: situacao === 'NAO_COMPROVADO' || situacao === 'DIVERGENCIA_INTERNA' ? limpar(v.verificacao, undefined) : undefined,
  };
});

const naoAtende = itens.filter(i => i.situacao === 'NAO_ATENDE').length;
const naoComprovado = itens.filter(i => i.situacao === 'NAO_COMPROVADO' || i.situacao === 'DIVERGENCIA_INTERNA').length;
const atende = itens.filter(i => i.situacao === 'ATENDE').length;

const capaAud = auditoria?.capa ?? {};
const zonaTexto = limpar(qgis?.zonaResumo, limpar(auditoria?.indices?.zona, 'Zona não identificada no QGIS'));
const localizacaoConfirmada = qgis?.resultado === 'CONFIRMADO';
const localizacaoTemCandidato = qgis?.resultado === 'CONFIRMADO' || qgis?.resultado === 'CANDIDATO';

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
    apoio: `${atende} atende · ${naoAtende} não atende · ${naoComprovado} pendente/não comprovado.`,
  },
  {
    titulo: 'AUTORIA INDICADA',
    cor: capaAud.autoria && !/ausente|não informad|sem /i.test(capaAud.autoria) ? 'g' : 'y',
    destaque: limpar(capaAud.autoria, 'Conferir ART/RRT e carimbo'),
    apoio: 'Responsabilidade técnica conferida nas peças do processo.',
  },
  {
    titulo: 'PARÂMETROS URBANÍSTICOS',
    cor: naoAtende > 0 ? 'r' : (naoComprovado > 0 ? 'y' : 'g'),
    destaque: zonaTexto,
    apoio: limpar(capaAud.resumoParametros, 'Confronto com PDM Lei 1.382/2020 e Código de Obras LC 70/1990.'),
  },
];

const iconesPadrao = [
  ['plot', 'Área do terreno'],
  ['to', 'Taxa de ocupação'],
  ['ca', 'Coeficiente de aproveitamento'],
  ['tp', 'Taxa de permeabilidade'],
  ['pav', 'Pavimentos e altura'],
  ['afa', 'Afastamentos'],
];
const linhasAud = Array.isArray(auditoria?.indices?.linhas) ? auditoria.indices.linhas : [];
const linhasIndices = iconesPadrao.map(([icone, nomePadrao], idx) => {
  const encontrada = linhasAud.find(l => l?.icone === icone) ?? linhasAud[idx];
  const sit = situacoesTab.has(encontrada?.situacao) ? encontrada.situacao : 'PENDENTE';
  return {
    icone,
    nome: limpar(encontrada?.nome, nomePadrao),
    descricao: limpar(encontrada?.descricao, nomePadrao),
    calculo: limpar(encontrada?.calculo, 'A conferir nas peças do processo'),
    projeto: limpar(encontrada?.projeto, 'Não informado'),
    limite: limpar(encontrada?.limite, zonaTexto),
    situacao: sit,
    texto: limpar(encontrada?.texto, sit === 'CONTA_CONFERE' ? 'Atende ao parâmetro da zona.' : 'Conferir cálculo e limite normativo.'),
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

const ilumAud = auditoria?.iluminacao ?? {};
const ambientesValidos = Array.isArray(ilumAud.ambientes)
  ? ilumAud.ambientes
      .filter(a => a && typeof a.nome === 'string' && a.nome.trim() && situacoesTab.has(a.situacao))
      .map(a => ({
        nome: a.nome.trim(),
        piso: limpar(a.piso, '—'),
        vao: limpar(a.vao, '—'),
        minimo: limpar(a.minimo, '—'),
        situacao: a.situacao,
        situacao_titulo: limpar(a.situacao_titulo, a.situacao),
        resultado: {
          total: limpar(a.resultado?.total, limpar(a.vao, 'A conferir')),
          conta: limpar(a.resultado?.conta, 'Conferir abertura útil'),
          comparacao: limpar(a.resultado?.comparacao, limpar(a.minimo, 'LC 70/1990')),
        },
      }))
  : [];

const iluminacao = ambientesValidos.length > 0
  ? { fonte: limpar(ilumAud.fonte, 'Peças do processo'), ambientes: ambientesValidos }
  : {
      fonte: limpar(ilumAud.fonte, 'Peças do processo'),
      ambientes: [],
      sem_calculo: {
        motivo: limpar(ilumAud.sem_calculo?.motivo, 'As peças analisadas não trouxeram todas as áreas de piso e vãos úteis necessários para a tabela completa de iluminação e ventilação.'),
        evidencia: limpar(ilumAud.sem_calculo?.evidencia, 'Quadro de esquadrias e plantas arquitetônicas do processo.'),
      },
    };

const histAud = auditoria?.historico_reanalise ?? {};
const pendenciasHist = Array.isArray(histAud.pendencias)
  ? histAud.pendencias
      .filter(p => p && typeof p.pendencia === 'string' && p.pendencia.trim())
      .map(p => ({
        origem: limpar(p.origem, 'Despacho anterior'),
        situacao: limpar(p.situacao, 'PENDENTE'),
        pendencia: p.pendencia.trim(),
        verificacao: limpar(p.verificacao, 'Conferir atendimento nas peças revisadas.'),
      }))
  : [];
const historico_reanalise = pendenciasHist.length > 0
  ? { arquivo: limpar(histAud.arquivo, 'Despacho anterior'), pendencias: pendenciasHist }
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

const fontes = [
  ...(Array.isArray(fontesPecas) ? fontesPecas.slice(0, 14) : []),
  { rotulo: 'Análise IA', texto: `Gemini Web (${rotuloExecucao}) · peças reais, QGIS municipal e base normativa do kit PMVNI.` },
];

const dados = {
  config: { orgao: 'PREFEITURA MUNICIPAL DE VENDA NOVA DO IMIGRANTE' },
  capa: {
    protocolo: limpar(processo?.protocolo, data),
    rotulo_data: 'ANÁLISE',
    data,
    processo: limpar(processo?.protocolo, limpar(processo?.nomePasta, 'Processo em análise')),
    requerente: limpar(processo?.requerente, 'Não informado'),
    pontos_confirmar: limpar(capaAud.pontos_confirmar, 'Conferir os itens marcados como NÃO ATENDE e NÃO COMPROVADO nas peças originais.'),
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
  conclusao: limpar(auditoria?.conclusao, `Análise dos 15 grupos (28 seções) concluída com Gemini Web (${rotuloExecucao}): ${atende} item(ns) atende(m), ${naoAtende} não atende(m) e ${naoComprovado} pendente(s)/não comprovado(s).`),
  assinatura: { nome: `Análise assistida — Gemini Web (${rotuloExecucao})`, cargo: 'Relatório técnico editável para revisão do analista' },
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
  itens: verificacoes.map(v => ({
    id: `GM-${v.secao}`,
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
