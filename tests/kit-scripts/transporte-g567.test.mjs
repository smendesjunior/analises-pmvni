import { test } from 'node:test';
import assert from 'node:assert/strict';
import { createHash } from 'node:crypto';
import { mkdirSync, mkdtempSync, readFileSync, rmSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import { cli, modulo, provedores } from './lacunas-apoio.mjs';

const PNG_1X1 = Buffer.from(
  'iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAAAAAA6fptVAAAACklEQVR42mNgAAAAAgAB4iG8MwAAAABJRU5ErkJggg==',
  'base64',
);
const SESSAO_INV = '11111111-2222-4333-8444-555555555555';
const SESSAO_G5 = '55555555-2222-4333-8444-555555555555';
const SESSAO_G6 = '66666666-2222-4333-8444-555555555555';
const SESSAO_G7 = '77777777-2222-4333-8444-555555555555';
const SHA_PROP = 'a'.repeat(64);
const SHA_ANT = 'b'.repeat(64);
const SHA_EXTRATOR = 'f'.repeat(64);
const SHA_PNG = createHash('sha256').update(PNG_1X1).digest('hex');

const gravarJson = (dir, nome, obj) => writeFileSync(join(dir, nome), JSON.stringify(obj, null, 2));
const lerJson = (dir, nome) => JSON.parse(readFileSync(join(dir, nome), 'utf8'));

function criarRecorteCache(raizTemp, chaveDaVista, shaPdf, pagina, regiao) {
  const origem = {
    versao: 'pmvni.recorte.v1',
    sha256_pdf: shaPdf,
    pagina,
    dpi: 150,
    regiao,
    extrator_sha256: SHA_EXTRATOR,
    sha256_png: SHA_PNG,
  };
  const chave = chaveDaVista(origem);
  assert.ok(chave, 'chaveDaVista válida');
  const dirPng = join(raizTemp, 'cache-pecas', chave);
  mkdirSync(dirPng, { recursive: true });
  const arquivo = join(dirPng, 'pagina.png');
  writeFileSync(arquivo, PNG_1X1);
  writeFileSync(join(dirPng, 'sha256'), SHA_PNG);
  writeFileSync(join(dirPng, 'origem.json'), JSON.stringify(origem));
  return { arquivo, caixa: regiao };
}

for (const provedor of provedores) {
  const plugin = 'analise-' + provedor;

  test(plugin + ' preserva dados e ressalvas de G5, G6 e G7 das provas até matriz, dados.json, conferencia.json e pacote', async t => {
    const raiz = mkdtempSync(join(tmpdir(), 'pmvni-g567-'));
    t.after(() => rmSync(raiz, { recursive: true, force: true }));
    const dir = join(raiz, 'execucao');
    mkdirSync(dir, { recursive: true });

    const { chaveDaVista } = await modulo(plugin, 'leitura-dirigida');
    const { montar } = await modulo(plugin, 'montar-dados');
    const { montarRelatorio } = await modulo(plugin, 'gerar-rpmvni');

    const execucao = 'exec-g567-transporte';
    const pecaProp = '01-projeto-proposta-comercial.pdf';
    const pecaAnt = '05-prancha-anterior-2012.pdf';

    const recImp = criarRecorteCache(raiz, chaveDaVista, SHA_PROP, 1, [20, 30, 400, 300]);
    const recCortes = criarRecorteCache(raiz, chaveDaVista, SHA_PROP, 2, [40, 50, 450, 350]);
    const recAnt = criarRecorteCache(raiz, chaveDaVista, SHA_ANT, 8, [10, 15, 500, 380]);

    writeFileSync(join(dir, 'id-execucao.txt'), execucao + '\n');
    gravarJson(dir, 'entrada-editor.json', {
      id_execucao: execucao,
      leitura_por_secao_ia: true,
      diagrama_no_relatorio: false,
      pecas: [
        { relativo: pecaProp, categoria: 'projetos', sha256: SHA_PROP },
        { relativo: pecaAnt, categoria: 'projetos', sha256: SHA_ANT },
      ],
    });

    const paginasInv = [
      { peca: 1, pagina: 1, sha256: SHA_PROP, versao: 'proposta', tipo: 'implantacao', leitura: 'ia', legibilidade: 'legivel', leitura_documental: 'Implantação 1:200, Térreo 1:100 e Quadros', evidencia: 'Carimbo folha 1/2', id_sessao: SESSAO_INV },
      { peca: 1, pagina: 2, sha256: SHA_PROP, versao: 'proposta', tipo: 'corte', leitura: 'ia', legibilidade: 'legivel', leitura_documental: 'Corte AA, Corte BB e Fachada em 1:100', evidencia: 'Carimbo folha 2/2', id_sessao: SESSAO_INV },
    ];
    for (let p = 1; p <= 8; p++) {
      paginasInv.push({
        peca: 2, pagina: p, sha256: SHA_ANT, versao: 'anterior', tipo: p === 8 ? 'prancha_anterior' : 'documento',
        leitura: 'ia', legibilidade: 'legivel', leitura_documental: p === 8 ? 'Prancha residencial aprovada em 30/03/2012 (2º pav., cobertura e Cortes AA/BB)' : 'Folha ' + p,
        evidencia: 'Processo 2012 folha ' + p, id_sessao: SESSAO_INV,
      });
    }
    gravarJson(dir, 'inventario-vistas-ia.json', {
      id_execucao: execucao,
      versao_leitura: 2,
      paginacao_incerta: [],
      paginas: paginasInv,
    });

    gravarJson(dir, 'matriz-evidencias.json', {
      id_execucao: execucao,
      fontes_entrada: { [pecaProp]: SHA_PROP, [pecaAnt]: SHA_ANT },
      grupos: [],
      atribuicoes: {},
      evidencias: {},
    });

    const regiaoLida = (sessao, peca, pagina, alvo, rec) => ({
      estado: 'lida', sessao, peca, pagina, alvo, arquivo: rec.arquivo, hash_png: SHA_PNG, caixa: rec.caixa,
    });
    gravarJson(dir, 'leitura-ia-05.json', {
      id_execucao: execucao, grupo: 5, sessao: SESSAO_G5,
      regioes: [
        regiaoLida(SESSAO_G5, 1, 1, 'implantacao', recImp),
        regiaoLida(SESSAO_G5, 1, 2, 'corte', recCortes),
        regiaoLida(SESSAO_G5, 2, 8, 'prancha_anterior', recAnt),
      ],
    });
    gravarJson(dir, 'leitura-ia-06.json', {
      id_execucao: execucao, grupo: 6, sessao: SESSAO_G6,
      regioes: [
        regiaoLida(SESSAO_G6, 1, 1, 'quadro', recImp),
        regiaoLida(SESSAO_G6, 2, 8, 'prancha_anterior', recAnt),
      ],
    });
    gravarJson(dir, 'leitura-ia-07.json', {
      id_execucao: execucao, grupo: 7, sessao: SESSAO_G7,
      regioes: [
        regiaoLida(SESSAO_G7, 1, 1, 'implantacao', recImp),
        regiaoLida(SESSAO_G7, 1, 2, 'corte', recCortes),
        regiaoLida(SESSAO_G7, 2, 8, 'prancha_anterior', recAnt),
      ],
    });

    const provaRecorte = (ocorrencia, sessao, peca, arquivo, shaPdf, pagina, versao, classe, local, rec, valor) => ({
      significado: 'Leitura dirigida · ' + ocorrencia,
      tipo: 'documental',
      ocorrencia,
      valor,
      fonte: { arquivo, pagina, local, recorte: rec.arquivo },
      origem_ia: {
        pagina: `P${peca}_${pagina}`,
        sessao_pagina: SESSAO_INV,
        sha256_pdf: shaPdf,
        versao,
        classe,
        natureza: 'constatacao',
        sessao,
        sha256_png: SHA_PNG,
        caixa: rec.caixa,
        paginas_examinadas: [],
      },
    });

    gravarJson(dir, 'provas-05.json', {
      g05_sit_prop: provaRecorte('OF-SITUACAO', SESSAO_G5, 1, pecaProp, SHA_PROP, 1, 'proposta', 'implantacao', 'Implantação 1:200', recImp,
        'Lote 13, vizinhos lotes 12 e 14, testada 12,00 m na Rua 1, divisas laterais 7,45 + 14,55 + 3,00 = 25,00 m, escala 1:200 sem escala gráfica.'),
      g05_cotas_prop: provaRecorte('OF-COTAS', SESSAO_G5, 1, pecaProp, SHA_PROP, 2, 'proposta', 'corte', 'Térreo e Cortes AA/BB 1:100', recCortes,
        'Extremos 0,25 + 11,50 + 0,25 = 12,00 m; Corte AA 1,00 + 1,10 + 0,70 = 2,80 m; Corte BB 2,65 + 2,95 = 5,60 m.'),
      g05_comp_prop: provaRecorte('OF-COMPATIBILIZACAO', SESSAO_G5, 1, pecaProp, SHA_PROP, 2, 'proposta', 'corte', 'Cortes AA e BB proposta', recCortes,
        'Cortes AA e BB da proposta comercial interrompem a representação em +4,05 m.'),
      g05_comp_ant: provaRecorte('OF-COMPATIBILIZACAO', SESSAO_G5, 2, pecaAnt, SHA_ANT, 8, 'anterior', 'prancha_anterior', 'Prancha residencial 03/2012', recAnt,
        'Prancha anterior de 03/2012 representa cobertura e cota +6,85 m (+2,80 m acima do 2º pavimento).'),
    });

    gravarJson(dir, 'provas-06.json', {
      g06_areas_prop: provaRecorte('OF-QUADRO-AREAS', SESSAO_G6, 1, pecaProp, SHA_PROP, 1, 'proposta', 'quadro', 'Quadro de áreas e térreo', recImp,
        'Subsolo 179,02 + Térreo 140,23 + 2º pavimento 168,20 = 487,45 m²; parciais térreo: loja 96,17 + hall 18,30 + copa 7,72 = 122,19 m² (copa medida 7,32 m²) e rampa 22,80 m².'),
      g06_areas_ant: provaRecorte('OF-QUADRO-AREAS', SESSAO_G6, 2, pecaAnt, SHA_ANT, 8, 'anterior', 'prancha_anterior', 'Quadro residencial 03/2012', recAnt,
        'Total residencial aprovado em 30/03/2012 de 487,45 m² sem discriminação da reforma comercial na proposta atual.'),
      g06_perm_prop: provaRecorte('OF-PERMEABILIDADE', SESSAO_G6, 1, pecaProp, SHA_PROP, 1, 'proposta', 'quadro', 'Mancha permeável nos fundos', recImp,
        'Mancha permeável 11,50 x 7,45 = 85,67 m², TP declarada 28,55% e recalculada 28,56% em lote de 300,00 m².'),
      g06_toca_prop: provaRecorte('OF-TO-CA', SESSAO_G6, 1, pecaProp, SHA_PROP, 1, 'proposta', 'quadro', 'Quadro de índices', recImp,
        'Projeção 168,20 m² / 300,00 m² = TO 56,07% (declarado 56,06%) e CA 487,45 / 300,00 = 1,62.'),
    });

    gravarJson(dir, 'provas-07.json', {
      g07_afast_prop: provaRecorte('OF-AFAST', SESSAO_G7, 1, pecaProp, SHA_PROP, 1, 'proposta', 'implantacao', 'Implantação · divisas', recImp,
        'Frente 1,50 m (avanço) e 3,00 m (corpo), laterais 0,25 m, fundos 7,45 m.'),
      g07_frontal_prop: provaRecorte('OF-AFAST-FRONTAL-OCUPADO', SESSAO_G7, 1, pecaProp, SHA_PROP, 2, 'proposta', 'corte', 'Corte BB · faixa frontal', recCortes,
        'Avanço de 1,50 m (50% de 3,00 m) e rampa pedestre 8,33% (+1,00 a +1,25 m) no Corte BB.'),
      g07_divisa_prop: provaRecorte('OF-ABERTURA-DIVISA', SESSAO_G7, 1, pecaProp, SHA_PROP, 2, 'proposta', 'corte', 'Corte AA · vãos posteriores', recCortes,
        'Janelas posteriores 1,50x1,10 m e 2,00x0,60 m; Corte AA 1,00 + 1,10 + 0,70 = 2,80 m.'),
      g07_divisa_ant: provaRecorte('OF-ABERTURA-DIVISA', SESSAO_G7, 2, pecaAnt, SHA_ANT, 8, 'anterior', 'prancha_anterior', '2º pavimento anterior 03/2012', recAnt,
        'Vãos de quarto e banheiro na reentrância esquerda na peça residencial de 03/2012 sem cota legível à divisa.'),
      g07_altura_prop: provaRecorte('OF-ALTURA-PAVIMENTOS', SESSAO_G7, 1, pecaProp, SHA_PROP, 2, 'proposta', 'corte', 'Cortes AA e BB · níveis', recCortes,
        'Extremos da testada 0,00 e +1,00 m (média +0,50 m; térreo +1,25 m = +0,75 m); Corte AA e Corte BB somam 5,60 m até +4,05 m.'),
      g07_altura_ant: provaRecorte('OF-ALTURA-PAVIMENTOS', SESSAO_G7, 2, pecaAnt, SHA_ANT, 8, 'anterior', 'prancha_anterior', 'Cortes anteriores 03/2012', recAnt,
        'Cortes AA e BB de 03/2012 somam mais 2,80 m até a cobertura (+6,85 m).'),
    });

    for (const [g, qtd] of [[5, 4], [6, 4], [7, 6]]) {
      const reg = cli(plugin, 'conferir-grupo', [String(g), '--registrar'], dir);
      assert.equal(reg.ok, true, JSON.stringify(reg));
      assert.equal(reg.confirmadas.length, qtd);
    }

    const matrizAposProvas = lerJson(dir, 'matriz-evidencias.json');
    assert.equal(matrizAposProvas.evidencias.g05_comp_prop.origem_ia.versao, 'proposta');
    assert.equal(matrizAposProvas.evidencias.g05_comp_ant.origem_ia.versao, 'anterior');

    const par = (id, secao, situacao, fonte, provas, titulo, fato, criterio, evidencia, verificacao, providencia, base_legal, referencia, conferir = '') => ({
      achado: { id, secao, situacao, fato, criterio, providencia, evidencia, fonte, provas },
      item: { id, secao, situacao, prioridade: 1, titulo, verificacao, providencia, base_legal, referencia, conferir, evidencia, fonte },
    });

    const fImp = { arquivo: pecaProp, pagina: 1, local: 'Implantação 1:200', recorte: recImp.arquivo };
    const fQuadro = { arquivo: pecaProp, pagina: 1, local: 'Quadro de áreas e térreo', recorte: recImp.arquivo };
    const fPerm = { arquivo: pecaProp, pagina: 1, local: 'Mancha permeável nos fundos', recorte: recImp.arquivo };
    const fInd = { arquivo: pecaProp, pagina: 1, local: 'Quadro de índices', recorte: recImp.arquivo };
    const fDiv = { arquivo: pecaProp, pagina: 1, local: 'Implantação · divisas', recorte: recImp.arquivo };
    const fCortes = { arquivo: pecaProp, pagina: 2, local: 'Térreo e Cortes AA/BB 1:100', recorte: recCortes.arquivo };
    const fComp = { arquivo: pecaProp, pagina: 2, local: 'Cortes AA e BB proposta', recorte: recCortes.arquivo };
    const fFrontal = { arquivo: pecaProp, pagina: 2, local: 'Corte BB · faixa frontal', recorte: recCortes.arquivo };
    const fVaos = { arquivo: pecaProp, pagina: 2, local: 'Corte AA · vãos posteriores', recorte: recCortes.arquivo };
    const fAlt = { arquivo: pecaProp, pagina: 2, local: 'Cortes AA e BB · níveis', recorte: recCortes.arquivo };

    // Fichas de G5
    const p5 = [
      par('OF-SITUACAO', 6, 'NAO_COMPROVADO', fImp, ['g05_sit_prop'],
        'Planta de situação, escala e divisas do lote 13',
        'Lote 13, vizinhos lotes 12 e 14, testada 12,00 m e laterais 7,45 + 14,55 + 3,00 = 25,00 m em escala 1:200 sem escala gráfica.',
        'LC 70/1990, art. 10, I e § 1º.',
        'Peça 1, p. 1 (implantação proposta em 1:200).',
        'Implantação cota lote 13 entre lotes 12 e 14 (12,00 x 25,00 m; 7,45 + 14,55 + 3,00 m) em escala numérica 1:200, mas sem escala gráfica e sem confirmação do norte magnético.',
        'Inserir escala gráfica, norte magnético e cotas das divisas conforme matrícula.',
        'LC 70/1990, art. 10, I e § 1º', 'Peça 1, p. 1', 'Ressalva mantida até confrontar matrícula.'),
      par('OF-COTAS', 7, 'DIVERGENCIA_INTERNA', fCortes, ['g05_cotas_prop'],
        'Cotas encadeadas, extremos e Cortes AA e BB',
        'Extremos 0,25 + 11,50 + 0,25 = 12,00 m; Corte AA 1,00 + 1,10 + 0,70 = 2,80 m; Corte BB 2,65 + 2,95 = 5,60 m.',
        'LC 70/1990, art. 10, II, III e V.',
        'Peça 1, p. 1–2 (Planta do Térreo em 1:100, Corte AA e Corte BB).',
        'Na Planta do Térreo (escala 1:100) as cadeias horizontais fecham 12,00 m e 25,00 m nos extremos, mas no Corte AA e no Corte BB (2,65 + 2,95 = 5,60 m) as cotas verticais param em +4,05 m.',
        'Completar o fechamento vertical até a cobertura nos Cortes AA e BB.',
        'LC 70/1990, art. 10, II e III', 'Peça 1, p. 1–2', 'Conferir cobertura.'),
      par('OF-COMPATIBILIZACAO', 25, 'NAO_ATENDE', fComp, ['g05_comp_prop', 'g05_comp_ant'],
        'Compatibilização entre proposta comercial e prancha anterior de 03/2012',
        'Proposta comercial para em +4,05 m sem planta de cobertura; peça residencial anterior de 03/2012 vai a +6,85 m.',
        'LC 70/1990, art. 10.',
        'Peça 1, p. 2 (proposta) e Peça 2, p. 8 (anterior 03/2012).',
        'A proposta comercial (Peça 1) não traz cobertura própria e trunca os Cortes AA e BB em +4,05 m, distinta da peça residencial anterior aprovada em 03/2012 (Peça 2, p. 8, +6,85 m).',
        'Compatibilizar plantas, Corte AA, Corte BB e cobertura na proposta atual.',
        'LC 70/1990, art. 10', 'Peça 1, p. 2 e Peça 2, p. 8'),
    ];
    gravarJson(dir, 'transcricao-pranchas.json', {
      id_execucao: execucao,
      pranchas: [{
        peca: pecaProp, pagina: 1,
        vistas: [{ nome: 'Implantação 1:200 e Térreo 1:100', recorte: recImp.arquivo, cotas: ['12,00', '25,00', '7,45', '14,55', '3,00'], niveis: ['-1,55', '0,00', '+1,00', '+1,25', '+4,05'], areas: ['122,19 m²', '22,80 m²', '85,67 m²'], rotulos: ['Subsolo', 'Térreo', '2º pavimento'] }],
        quadros: {
          areas: ['Subsolo 179,02 m²', 'Térreo 140,23 m²', '2º pavimento 168,20 m²', 'Total 487,45 m²'],
          esquadrias: ['J1: 1,50 x 1,10 m (3 un., loja)', 'J2: 2,00 x 0,60 m (banheiro)', 'P1: 0,90 x 2,10 m (acesso)'],
        },
        lacunas: ['Ausência de escala gráfica na implantação 1:200.'],
      }],
    });
    gravarJson(dir, 'grupo-05.json', {
      id: 5, id_execucao: execucao, auditoria: 'conferida',
      secoes: [
        { numero: 6, exame: 'com_lacunas', estado: 'ANALISADO', evidencia: 'Peça 1, p. 1.', lacunas: ['Falta escala gráfica na implantação 1:200.'], provas: ['g05_sit_prop'] },
        { numero: 7, exame: 'com_lacunas', estado: 'ANALISADO', evidencia: 'Peça 1, p. 2.', lacunas: ['Cortes AA e BB interrompidos acima de +4,05 m.'], provas: ['g05_cotas_prop'] },
        { numero: 25, exame: 'com_lacunas', estado: 'ANALISADO', evidencia: 'Peça 1, p. 2 e Peça 2, p. 8.', lacunas: ['Sem planta de cobertura na proposta comercial.'], provas: ['g05_comp_prop', 'g05_comp_ant'] },
      ],
      achados: p5.map(x => x.achado),
      dimension_chains: [
        { location: 'Peça 1, p. 1, testada', alignment: 'Extremos frontais 0,25 + 11,50 + 0,25', unit: 'm', status: 'VERIFICADO', result: 'Fecha 12,00 m.', evidence: ['Peça 1, p. 1'], partials: [0.25, 11.5, 0.25], overall: 12, difference: 0 },
        { location: 'Peça 1, p. 1, lateral', alignment: 'Extremos frente-fundos 3,00 + 14,55 + 7,45', unit: 'm', status: 'VERIFICADO', result: 'Fecha 25,00 m.', evidence: ['Peça 1, p. 1'], partials: [3, 14.55, 7.45], overall: 25, difference: 0 },
      ],
      pecas_usadas: [pecaProp, pecaAnt],
      evidencias_usadas: ['g05_sit_prop', 'g05_cotas_prop', 'g05_comp_prop', 'g05_comp_ant'],
    });
    gravarJson(dir, 'itens-grupo-05.json', { grupo: 5, id_execucao: execucao, itens: p5.map(x => x.item) });

    // Fichas de G6
    const p6 = [
      par('OF-QUADRO-AREAS', 8, 'DIVERGENCIA_INTERNA', fQuadro, ['g06_areas_prop', 'g06_areas_ant'],
        'Quadro de áreas por pavimento e parciais do térreo',
        '179,02 + 140,23 + 168,20 = 487,45 m²; loja 96,17 + hall 18,30 + copa 7,72 = 122,19 m² (copa cotada 7,32 m²) e rampa 22,80 m².',
        'LC 70/1990, art. 10, § 2º; PDM, arts. 67 e 68.',
        'Peça 1, p. 1 e Peça 2, p. 8 (03/2012).',
        'Quadro repete 487,45 m² do residencial aprovado em 03/2012 (subsolo 179,02 m², térreo 140,23 m², 2º pavimento 168,20 m²) sem separar existente e reforma comercial; parciais do térreo somam 122,19 m² (loja 96,17 + hall 18,30 + copa 7,72 m², mas 2,40x3,05 = 7,32 m²) e rampa 22,80 m².',
        'Separar áreas existentes de 2012 e intervenção comercial, corrigindo a copa.',
        'LC 70/1990, art. 10, § 2º', 'Peça 1, p. 1 e Peça 2, p. 8', 'Conferir rampa de 22,80 m² no subsolo.'),
      par('OF-PERMEABILIDADE', 9, 'NAO_COMPROVADO', fPerm, ['g06_perm_prop'],
        'Taxa de permeabilidade nos fundos',
        'Mancha de 85,67 m² (11,50 x 7,45 = 85,675 m²), TP 28,55% declarada e 28,56% recalculada.',
        'PDM, art. 67, II, e, e Anexo VI.',
        'Peça 1, p. 1.',
        'Mancha permeável de 85,67 m² (28,56% sobre 300,00 m²) pendente de confirmação da cobertura e do solo natural.',
        'Comprovar área livre de beiral e pavimentação.',
        'PDM, art. 67', 'Peça 1, p. 1', 'Ressalva de cobertura mantida.'),
      par('OF-TO-CA', 9, 'NAO_COMPROVADO', fInd, ['g06_toca_prop'],
        'Taxa de ocupação e coeficiente de aproveitamento',
        'TO 168,20 / 300,00 = 56,07% (declarado 56,06%) e CA 487,45 / 300,00 = 1,62.',
        'PDM, arts. 67 e 68.',
        'Peça 1, p. 1.',
        'TO recalculada de 56,07% (declarada 56,06% por truncamento) e CA bruto de 1,62 dependem da projeção real da cobertura.',
        'Demonstrar projeção da cobertura proposta e deduções do CA.',
        'PDM, arts. 67 e 68', 'Peça 1, p. 1'),
    ];
    const blocoIndices = {
      zona: 'ZCC-2 (a confirmar)',
      observacao: 'Parâmetros preliminares de ZCC-2 sujeitos à confirmação territorial.',
      declaracoes: [{ rotulo: 'Área do lote', valor: '300,00 m²', fonte: 'Peça 1, p. 1' }],
      linhas: [
        { icone: 'plot', nome: 'Área do terreno', descricao: 'Lote 13', calculo: '12,00 × 25,00 = 300,00 m²', projeto: '300,00 m²', limite: 'Mín. 300,00 m²', situacao: 'PENDENTE', texto: 'Confrontar com matrícula atualizada.' },
        { icone: 'to', nome: 'Taxa de ocupação (TO)', descricao: 'Projeção sobre o lote', calculo: '168,20 m² ÷ 300,00 m² × 100 = 56,07%', projeto: '56,06%', limite: 'Até 75%', situacao: 'PENDENTE', texto: 'Truncamento 56,06% vs 56,07%; falta cobertura proposta.' },
        { icone: 'ca', nome: 'Coeficiente de aproveitamento (CA)', descricao: 'Área construída / lote', calculo: '487,45 m² ÷ 300,00 m² = 1,62', projeto: '1,62', limite: 'Até 4,00', situacao: 'PENDENTE', texto: 'Separar existente de 03/2012 e intervenção.' },
        { icone: 'tp', nome: 'Taxa de permeabilidade (TP)', descricao: 'Mancha nos fundos', calculo: '85,67 m² ÷ 300,00 m² × 100 = 28,56%', projeto: '28,55%', limite: 'Mín. 10%', situacao: 'PENDENTE', texto: 'Arredondamento 28,55% vs 28,56%; confirmar cobertura.' },
        { icone: 'pav', nome: 'Pavimentos e altura', descricao: 'Subsolo + térreo + 2º pav.', calculo: 'Média +0,50 m; piso +1,25 m (+0,75 m); Cortes AA/BB 5,60 m', projeto: 'Subsolo + 2 pav.', limite: 'Até 7 pav. / 23,50 m', situacao: 'PENDENTE', texto: 'Cortes AA e BB param em +4,05 m (2012: +6,85 m).' },
        { icone: 'afa', nome: 'Afastamentos', descricao: 'Frente, laterais e fundos', calculo: 'Frente 1,50 m / 3,00 m; laterais 0,25 m; fundos 7,45 m', projeto: '1,50 m frontal', limite: 'Frente 3,00 m; vão 1,50 m', situacao: 'NAO_ATENDE', texto: 'Avanço frontal e reentrância esquerda a comprovar.' },
      ],
    };
    gravarJson(dir, 'grupo-06.json', {
      id: 6, id_execucao: execucao, auditoria: 'conferida',
      secoes: [
        { numero: 8, exame: 'com_lacunas', estado: 'ANALISADO', evidencia: 'Peça 1, p. 1 e Peça 2, p. 8.', lacunas: ['Sem separação entre área existente de 2012 e reforma comercial.'], provas: ['g06_areas_prop', 'g06_areas_ant'] },
        { numero: 9, exame: 'com_lacunas', estado: 'ANALISADO', evidencia: 'Peça 1, p. 1.', lacunas: ['Enquadramento territorial ZCC-2 a confirmar.'], provas: ['g06_perm_prop', 'g06_toca_prop'] },
      ],
      achados: p6.map(x => x.achado),
      pecas_usadas: [pecaProp, pecaAnt],
      evidencias_usadas: ['g06_areas_prop', 'g06_areas_ant', 'g06_perm_prop', 'g06_toca_prop'],
    });
    gravarJson(dir, 'itens-grupo-06.json', { grupo: 6, id_execucao: execucao, itens: p6.map(x => x.item), blocos: { indices: blocoIndices } });

    // Fichas de G7
    const p7 = [
      par('OF-AFAST', 10, 'NAO_ATENDE', fDiv, ['g07_afast_prop'],
        'Afastamentos às divisas por pavimento',
        'Frente 1,50 m (avanço) e 3,00 m (corpo), laterais 0,25 m e fundos 7,45 m.',
        'PDM, Anexo VI; LC 70/1990, art. 77.',
        'Peça 1, p. 1.',
        'Laterais de 0,25 m aos lotes 12 e 14 (0,25 + 11,50 + 0,25 = 12,00 m), fundos de 7,45 m e frente reduzida a 1,50 m sob projeção superior.',
        'Cotar afastamentos em todos os pavimentos e atender 3,00 m frontais.',
        'PDM, Anexo VI', 'Peça 1, p. 1'),
      par('OF-AFAST-FRONTAL-OCUPADO', 10, 'NAO_COMPROVADO', fFrontal, ['g07_frontal_prop'],
        'Projeções e rampas no afastamento frontal (Corte BB)',
        'Avanço de 1,50 m (50% de 3,00 m) e rampa pedestre 8,33% no Corte BB.',
        'PDM, art. 68, II e III.',
        'Peça 1, p. 1–2 (Corte BB).',
        'No Corte BB a laje superior avança 1,50 m sobre a faixa frontal diante da rampa de 8,33%, sem cota explícita do balanço livre.',
        'Cotar o balanço no Corte BB e comprovar rampa descoberta.',
        'PDM, art. 68', 'Peça 1, p. 2 (Corte BB)'),
      par('OF-ABERTURA-DIVISA', 10, 'NAO_COMPROVADO', fVaos, ['g07_divisa_prop', 'g07_divisa_ant'],
        'Aberturas próximas às divisas e reentrância esquerda (Corte AA)',
        'Janelas posteriores 1,50x1,10 e 2,00x0,60 m (Corte AA: 1,00 + 1,10 + 0,70 = 2,80 m); vãos na reentrância esquerda na peça anterior de 03/2012.',
        'LC 70/1990, arts. 77 e 88; Código Civil, art. 1.301.',
        'Peça 1, p. 2 (Corte AA) e Peça 2, p. 8 (03/2012).',
        'Corte AA confirma 1,00 + 1,10 + 0,70 = 2,80 m nos fundos, mas a planta e o Corte AA anteriores de 03/2012 mostram vãos na reentrância esquerda sem cota conclusiva de 1,50 m até a divisa.',
        'Cotar a reentrância esquerda no 2º pavimento proposto comprovando 1,50 m.',
        'LC 70/1990, art. 77', 'Peça 1, p. 2 e Peça 2, p. 8', 'Ressalva mantida sobre os vãos superiores.'),
      par('OF-ALTURA-PAVIMENTOS', 11, 'NAO_COMPROVADO', fAlt, ['g07_altura_prop', 'g07_altura_ant'],
        'Altura, níveis da testada e pavimentos nos Cortes AA e BB',
        'Testada 0,00 e +1,00 m (média +0,50 m; térreo +1,25 m = +0,75 m); Corte AA e Corte BB somam 5,60 m até +4,05 m (peça 2012: +6,85 m).',
        'PDM, arts. 67 e 73.',
        'Peça 1, p. 2 (Cortes AA e BB) e Peça 2, p. 8 (03/2012).',
        'Subsolo (-1,55 m) com laje em +1,25 m fica 0,75 m acima da média +0,50 m da testada; Cortes AA e BB param em +4,05 m (5,60 m), enquanto a peça anterior de 03/2012 atinge +6,85 m na cobertura.',
        'Completar cotas verticais nos Cortes AA e BB até a cobertura e confirmar extremos da testada.',
        'PDM, art. 73', 'Peça 1, p. 2 e Peça 2, p. 8'),
    ];
    gravarJson(dir, 'grupo-07.json', {
      id: 7, id_execucao: execucao, auditoria: 'conferida',
      secoes: [
        { numero: 10, exame: 'com_lacunas', estado: 'ANALISADO', evidencia: 'Peça 1, p. 1–2 e Peça 2, p. 8.', lacunas: ['Reentrância esquerda sem cota legível até a divisa no 2º pavimento.'], provas: ['g07_afast_prop', 'g07_frontal_prop', 'g07_divisa_prop', 'g07_divisa_ant'] },
        { numero: 11, exame: 'com_lacunas', estado: 'ANALISADO', evidencia: 'Peça 1, p. 2 e Peça 2, p. 8.', lacunas: ['Altura até a cobertura ausente nos Cortes AA e BB da proposta.'], provas: ['g07_altura_prop', 'g07_altura_ant'] },
      ],
      achados: p7.map(x => x.achado),
      pecas_usadas: [pecaProp, pecaAnt],
      evidencias_usadas: ['g07_afast_prop', 'g07_frontal_prop', 'g07_divisa_prop', 'g07_divisa_ant', 'g07_altura_prop', 'g07_altura_ant'],
    });
    gravarJson(dir, 'itens-grupo-07.json', { grupo: 7, id_execucao: execucao, itens: p7.map(x => x.item) });

    // Conferência dirigida de cada grupo e registro na matriz
    for (const [g, esperadas] of [[5, 3], [6, 3], [7, 4]]) {
      const diag = cli(plugin, 'conferir-grupo', [String(g)], dir);
      assert.equal(diag.ok, true, JSON.stringify(diag));
      assert.equal(diag.leitura.ocorrencias_conferidas, esperadas);
      cli(plugin, 'gerar-rpmvni', ['--registrar-grupo', `grupo-0${g}.json`, 'matriz-evidencias.json'], dir);
    }

    // Agregação de lacunas documentais preserva todas as 7 seções de G5, G6 e G7
    const lacunasAgregadas = await montar(dir, { soLacunas: true });
    assert.deepEqual(lacunasAgregadas.grupos_lidos, [5, 6, 7]);
    assert.equal(lacunasAgregadas.lacunas.length, 7);

    // Montagem final com dados-base parcial não apaga linhas, ressalvas nem notas de conferir
    gravarJson(dir, 'dados-base.json', {
      capa: { processo: '1234/2026', requerente: 'Comércio Ensaio Ltda.', rotulo_data: 'ANÁLISE', data: '22/12/2026' },
      indices: { linhas: [] },
    });
    const resultadoMontagem = await montar(dir);
    assert.equal(resultadoMontagem.itens, 10);
    assert.ok(resultadoMontagem.a_conferir >= 4);

    const dados = lerJson(dir, 'dados.json');
    const conf = lerJson(dir, 'conferencia.json');
    assert.equal(dados.itens.length, 10);
    assert.equal(conf.itens.length, 10);
    assert.ok(conf.itens.every(i => i.auditado === false));
    assert.deepEqual(dados.indices.linhas.map(l => l.icone), ['plot', 'to', 'ca', 'tp', 'pav', 'afa']);
    assert.equal(dados.indices.zona, 'ZCC-2 (a confirmar)');

    // Esquadrias no básico preservadas em transcricao-pranchas.json
    const transcricaoSalva = lerJson(dir, 'transcricao-pranchas.json');
    assert.equal(transcricaoSalva.pranchas[0].quadros.esquadrias.length, 3);

    const pacote = await montarRelatorio(Buffer.from(JSON.stringify(dados)), conf, async () => null);
    assert.ok(pacote.bytes.length > 1000);
    assert.match(pacote.sha256, /^[a-f0-9]{64}$/u);

    const serializado = JSON.stringify(dados);
    for (const termo of [
      'Corte AA', 'Corte BB', '0,25 + 11,50 + 0,25 = 12,00 m', '7,45 + 14,55 + 3,00',
      '1,00 + 1,10 + 0,70 = 2,80 m', '2,65 + 2,95 = 5,60 m',
      'subsolo', 'térreo', '2º pavimento', 'cobertura',
      '179,02', '140,23', '168,20', '487,45 m²', '122,19 m²', '22,80 m²', '85,67 m²',
      '56,06%', '56,07%', '1,62', '28,55%', '28,56%', '+0,50 m', '+1,25 m', '0,75 m',
      '1:200', '1:100', 'escala gráfica', 'lote 13', 'lotes 12 e 14', 'reentrância esquerda',
      '03/2012', 'proposta comercial', 'ZCC-2 (a confirmar)', 'Ressalva mantida',
    ]) {
      assert.ok(serializado.includes(termo), `Termo ausente em dados.json (${plugin}): ${termo}`);
    }
  });
}
