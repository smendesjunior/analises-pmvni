import { readFile, writeFile } from 'node:fs/promises';
import { join } from 'node:path';
import { pathToFileURL } from 'node:url';

const [pasta, kit, arquivo] = process.argv.slice(2);
const ler = async nome => JSON.parse(await readFile(join(pasta, nome), 'utf8'));
const { verificacoes, grupos, qgis } = await ler('verificado.json');
const { auditoria, modo } = await ler('resposta.json');
const fonte = 'Prancha-ficticia-P01.pdf, página 1';
const data = new Intl.DateTimeFormat('pt-BR').format();
const grupoDe = n => grupos.find(g => g.secoes.includes(n));
const itens = verificacoes.map(v => ({
  id: `DS-${v.secao}`, titulo: `Seção ${v.secao} · ${grupoDe(v.secao).nome}`,
  verificacao: v.evidencia, providencia: 'Conferir a evidência e o fundamento na revisão do ensaio.',
  situacao: v.estado === 'NÃO VERIFICÁVEL' ? 'NAO_COMPROVADO' : 'DECISAO_DO_ANALISTA',
  base_legal: 'Sem conclusão normativa no ensaio fictício.', referencia: v.referencia,
  conferir: v.estado === 'NÃO VERIFICÁVEL' ? v.evidencia : undefined,
}));
const linha = (icone, nome, calculo, projeto, texto) => ({ icone, nome, descricao: nome, calculo, projeto, limite: 'Sem parâmetro no ensaio', situacao: 'PENDENTE', texto });
const dados = {
  config: { orgao: 'PILOTO DE PESQUISA — PROCESSO FICTÍCIO' },
  capa: {
    protocolo: data, rotulo_data: 'ANÁLISE', data, processo: '999999/2026', requerente: 'Ensaio DeepSeek Chat',
    pontos_confirmar: 'Leitura de evidências, cobertura do checklist e consulta QGIS fictícia.',
    quadros: [
      { titulo: 'LOCALIZAÇÃO', cor: 'g', destaque: 'Lote fictício 4', apoio: 'Identificado por inscrição na base de teste.' },
      { titulo: 'CARACTERIZAÇÃO', cor: 'y', destaque: 'Residência unifamiliar', apoio: 'Informação declarada na prancha de ensaio.' },
      { titulo: 'AUTORIA INDICADA', cor: 'y', destaque: 'Material sintético', apoio: 'Sem autoria profissional no ensaio.' },
      { titulo: 'PARÂMETROS URBANÍSTICOS', cor: 'y', destaque: 'Sem conclusão normativa', apoio: 'A base e as peças são fictícias.' },
    ],
  },
  localizacao: {
    origem_grafica: 'mapa_nativo', subtitulo: 'Consulta QGIS da base fictícia', situacao: 'CONFIRMADO', fonte: 'Base QGIS sintética de testes do Editor',
    texto: 'Lote identificado pela inscrição apresentada na prancha. A base de teste encontrou a mesma inscrição.',
    dados: [{ grupo: 'Identificação', rotulo: 'Inscrição', valor: qgis.inscricao }, { grupo: 'Identificação', rotulo: 'Lote', valor: '4' }, { grupo: 'Caracterização', rotulo: 'Área', valor: '1.200 m²' }],
  },
  itens,
  indices: {
    zona: 'Base fictícia', declaracoes: [
      { rotulo: 'Terreno', valor: '1.200 m²', fonte }, { rotulo: 'Projeção', valor: '300 m²', fonte },
      { rotulo: 'Computável', valor: '450 m²', fonte }, { rotulo: 'Permeável', valor: '240 m²', fonte },
    ],
    linhas: [
      linha('plot', 'Área do terreno', '30 × 40 = 1.200 m²', '1.200 m²', 'Quadro da prancha e base fictícia.'),
      linha('to', 'Taxa de ocupação', '300 ÷ 1.200 × 100 = 25%', '25%', 'Recalculada da projeção declarada.'),
      linha('ca', 'Coeficiente de aproveitamento', '450 ÷ 1.200 = 0,375', '0,375', 'Recalculado da área computável.'),
      linha('tp', 'Taxa de permeabilidade', '240 ÷ 1.200 × 100 = 20%', '20%', 'Recalculada da área permeável.'),
      linha('pav', 'Pavimentos e altura', 'Leitura da prancha', '2 pavimentos; 6,20 m desde o piso térreo', 'Falta referência da altura ao terreno.'),
      linha('afa', 'Afastamentos', 'Leitura da prancha', '5 m / 15 m / 6 m / 9 m', 'Frente, fundos e laterais A e B.'),
    ],
  },
  iluminacao: { fonte, ambientes: [], sem_calculo: { motivo: 'Não há área útil de abertura da janela da sala nem cota da janela do banheiro B1.', evidencia: fonte } },
  fontes: [{ rotulo: 'Peça fictícia', texto: fonte }, { rotulo: 'DeepSeek Chat', texto: `Modo confirmado na interface: ${modo}.` }],
  historico_reanalise: { arquivo: 'Análise inicial', pendencias: [], sem_pendencias: 'O processo fictício não contém despacho anterior.' },
  conclusao: 'Os 15 grupos devolveram resultados para as 28 seções. A auditoria devolveu os oito controles. As conclusões normativas exigem revisão e fontes aplicáveis.',
  assinatura: { nome: 'Piloto de desenvolvimento', cargo: 'Relatório de ensaio' }, figuras: [],
};

const gerador = join(kit, '01 - PLUGINS', 'plugins', 'analise-antigravity', 'skills', 'analise-antigravity', 'scripts', 'gerar-rpmvni.mjs');
const { montarRelatorio } = await import(pathToFileURL(gerador).href);
const conferencias = {
  grupos: grupos.map(g => ({ id: g.id, modelo: modo, secoes: verificacoes.filter(v => g.secoes.includes(v.secao)).map(v => ({ numero: v.secao, estado: v.estado, evidencia: `${v.referencia}: ${v.evidencia}` })) })),
  consulta_qgis: { situacao: 'CONSULTADA', resultado: 'CONFIRMADO', fonte: 'Base sintética do Editor', feicao: qgis.feicao, inscricao: qgis.inscricao, buscas: {
    nome_e_identificadores: 'Busca anterior dispensada na amostra.', bci: 'Ausente na prancha.', endereco: 'Endereço indicado na P01.', inscricao: qgis.inscricao, geometria: 'Feição encontrada na camada Lotes.',
  } },
  consolidacao: auditoria.controles.map((c, i) => ({ numero: i + 1, evidencia: `${c.id} · ${c.estado} · ${c.evidencia}` })),
  itens: verificacoes.map(v => ({ id: `DS-${v.secao}`, evidencia: v.evidencia, auditado: false, grupo: grupoDe(v.secao).id, secao: v.secao })),
};
const pacote = await montarRelatorio(Buffer.from(JSON.stringify(dados)), conferencias,
  async () => { throw new Error('Imagem solicitada fora do contrato do piloto.'); }, { entradaEditor: { diagrama_no_relatorio: false } });
await writeFile(arquivo, pacote.bytes, { flag: 'wx' });
await writeFile(join(pasta, 'conferencia.json'), JSON.stringify(conferencias, null, 2), { flag: 'wx' });
