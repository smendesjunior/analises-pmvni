import test from 'node:test';
import assert from 'node:assert/strict';
import { join } from 'node:path';
import { existsSync, readFileSync } from 'node:fs';
import { createHash } from 'node:crypto';
import { cli, gravar, modulo, pastaTeste, provedoresComparativo } from './lacunas-apoio.mjs';

const ler = (p, nome) => JSON.parse(readFileSync(join(p, nome), 'utf8'));
const rodar = (plugin, p, nome, erro) => cli(plugin, nome, [], p, { texto: true, erro });
const id = i => 'P' + String(i + 1).padStart(2, '0');
const lerPar = (p, i) => ler(p, 'comparacoes/' + id(i) + '.json');

// O mesmo material já extraído por preparar-pecas. Nenhuma IA participa dos testes.
function comparar(plugin, p, exemplos) {
  const lado = (peca, j) => ({ pecas: [{ id: peca, tipo: 'imagem', nome: peca + '.pdf',
    paginas: exemplos.map((e, i) => {
      const texto = peca + '-' + i + '.txt';
      if (e[j] !== null) gravar(join(p, texto), e[j]);
      return { n: i + 1, texto };
    }) }] });
  const folha = (peca, i) => ({ peca, pagina: i + 1, arquivo: peca + '.pdf' });
  const pares = exemplos.map((_, i) => ({ id: id(i), a: folha('a1', i), b: folha('b1', i) }));
  gravar(join(p, 'entrada-comparativo.json'), { id_execucao: 'teste', tipo_comparacao: 'revisoes' });
  gravar(join(p, 'inventario.json'), { id_execucao: 'teste', projeto_a: lado('a1', 0), projeto_b: lado('b1', 1) });
  gravar(join(p, 'pares.json'), { pares });
  rodar(plugin, p, 'comparar');
  return exemplos.map((_, i) => lerPar(p, i));
}

// Uma planta ficcional com duas medidas pequenas que o desenho a 40 dpi pode ocultar.
function planta(a, b) {
  const conteudo = [
    '2 w 24 20 550 350 re S 24 200 m 574 200 l S 322 20 m 322 370 l S',
    'BT /F1 14 Tf 60 280 Td (COZINHA) Tj 290 0 Td (SALA) Tj ET',
    'BT /F1 12 Tf 60 120 Td (P01) Tj 42 0 Td (' + a + ' m) Tj 248 0 Td (P02) Tj 42 0 Td (' + b + ' m) Tj ET',
  ].join('\n') + '\n';
  const objetos = [
    '<< /Type /Catalog /Pages 2 0 R >>', '<< /Type /Pages /Count 1 /Kids [3 0 R] >>',
    '<< /Type /Page /Parent 2 0 R /MediaBox [0 0 600 400] /Resources << /Font << /F1 4 0 R >> >> /Contents 5 0 R >>',
    '<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>',
    '<< /Length ' + conteudo.length + ' >>\nstream\n' + conteudo + 'endstream',
  ];
  let s = '%PDF-1.4\n', x = 'xref\n0 6\n0000000000 65535 f \n';
  objetos.forEach((o, i) => {
    x += String(s.length).padStart(10, '0') + ' 00000 n \n';
    s += (i + 1) + ' 0 obj\n' + o + '\nendobj\n';
  });
  return Buffer.from(s + x + 'trailer\n<< /Size 6 /Root 1 0 R >>\nstartxref\n' + s.length + '\n%%EOF\n');
}

for (const provedor of provedoresComparativo) {
  const plugin = 'comparativo-' + provedor;
  test(plugin + ' lê e compara PDF em caminho longo com espaços e acentos', async t => {
    const { ferramenta } = await modulo(plugin, 'comum');
    if (!ferramenta('pdftotext') || !ferramenta('pdftoppm')) return t.skip('Poppler indisponível');
    const p = pastaTeste(t);
    const execucao = join(p, 'b'.repeat(Math.max(1, 222 - p.length)));
    const lado = nome => {
      const caminho = join(p, 'peças '.repeat(20) + 'A', 'edificação '.repeat(12) + 'B', nome);
      gravar(caminho, planta('0,80', '0,90'));
      return { pecas: [{ nome, caminho }] };
    };
    gravar(join(execucao, 'entrada-comparativo.json'), { id_execucao: 'teste', projeto_a: lado('a.pdf'), projeto_b: lado('b.pdf') });
    for (const nome of ['preparar-pecas', 'parear', 'comparar']) rodar(plugin, execucao, nome);
    const r = lerPar(execucao, 0);
    assert.notEqual(r.visual.situacao, 'nao_comparado');
    assert.equal(r.situacao_sugerida, 'IGUAL');
  });
  test(plugin + ' confere P01 e P02 mesmo quando o desenho parece igual e nenhuma cota sobra', async t => {
    const { ferramenta } = await modulo(plugin, 'comum');
    if (!ferramenta('pdftotext') || !ferramenta('pdftoppm')) return t.skip('Poppler indisponível');
    const p = pastaTeste(t);
    const lado = (nome, pdf) => {
      const caminho = join(p, nome);
      gravar(caminho, pdf);
      return { pecas: [{ nome, caminho }] };
    };
    gravar(join(p, 'entrada-comparativo.json'), { id_execucao: 'teste',
      projeto_a: lado('a.pdf', planta('0,80', '0,90')), projeto_b: lado('b.pdf', planta('0,90', '0,80')) });
    for (const nome of ['preparar-pecas', 'parear', 'comparar']) rodar(plugin, p, nome);
    const r = lerPar(p, 0);
    assert.notEqual(r.visual.situacao, 'nao_comparado');
    assert.equal(r.situacao_sugerida, 'NAO_VERIFICADO');
    assert.deepEqual(r.cotas.so_no_a, []);
    assert.deepEqual(r.cotas.so_no_b, []);
    assert.equal(r.cotas.igual, null);
    assert.equal(r.texto.igual, null);
    assert.match(r.texto.linhas_a.join(' '), /L\d+ C\d+.*P01 0,80 m P02 0,90 m/);
    assert.match(r.texto.linhas_b.join(' '), /L\d+ C\d+.*P01 0,90 m P02 0,80 m/);
    // O mesmo PDF de ambos os lados continua econômico. Sem um dos textos, a igualdade volta a ficar aberta.
    gravar(join(p, 'b.pdf'), planta('0,80', '0,90'));
    for (const nome of ['preparar-pecas', 'parear', 'comparar']) rodar(plugin, p, nome);
    assert.equal(lerPar(p, 0).situacao_sugerida, 'IGUAL');
    gravar(join(p, 'pecas', 'a1', 'p001.txt'), '');
    rodar(plugin, p, 'comparar');
    assert.equal(lerPar(p, 0).situacao_sugerida, 'NAO_VERIFICADO');
    gravar(join(p, 'pecas', 'b1', 'p001.txt'), '');
    rodar(plugin, p, 'comparar');
    assert.equal(lerPar(p, 0).situacao_sugerida, 'NAO_VERIFICADO');
  });

  test(plugin + ' preserva vínculos sem confundir ordem, quebra, repetição e ausência com divergência', t => {
    const p = pastaTeste(t);
    const [troca, ordem, espaco, misto, vazio, ausente] = comparar(plugin, p, [
      ['Níveis\r\n  A  +1,00 m\r\n  B  -1,00 m', 'Níveis\n  B  +1,00 m\n  A  -1,00 m'],
      ['Sala piso A\nPátio piso B', 'Pátio piso B\nSala piso A'],
      ['Área      12,50 m²', ' Área\n12,50 m²'],
      ['Rev 1\nL1 5 %\nL1 5 %\nL2 8 %', 'Rev 2\nL1 5 %\nL1 8 %\nL2 5 %'],
      [' ', '1,25 m'], [null, 'A'],
    ]);
    assert.equal(troca.texto.igual, null);
    assert.equal(troca.cotas.igual, null);
    assert.match(troca.texto.linhas_a[0], /L2 C3.*A \+1,00 m/);
    assert.match(troca.texto.linhas_b[0], /L2 C3.*B \+1,00 m/);
    assert.equal(ordem.situacao_sugerida, 'NAO_VERIFICADO');
    assert.match(ordem.texto.linhas_a[0], /L1 C1.*Sala piso A/);
    assert.equal(espaco.texto.igual, true);
    assert.deepEqual(espaco.texto.linhas_a, []);
    assert.equal(misto.situacao_sugerida, 'DIFERENTE');
    assert.match(misto.texto.linhas_b.join(' '), /L3 C4.*L1 8 %/);
    for (const r of [vazio, ausente]) {
      assert.equal(r.situacao_sugerida, 'NAO_VERIFICADO');
      assert.equal(r.texto.igual, null);
      assert.match(r.texto.motivo, /A\b/);
    }
  });

  test(plugin + ' localiza alteração no meio de linha longa, limita o contexto e sinaliza o resto', t => {
    const p = pastaTeste(t);
    const linha = valor => 'inalterado '.repeat(900) + 'T1 ' + valor + ' m² ' + 'inalterado '.repeat(900);
    const quadro = v => Array.from({ length: 30 }, (_, i) => 'Faixa ' + i + ' ' + v).join('\n');
    const [r, q] = comparar(plugin, p, [[linha('0,50'), linha('0,60')], [quadro('A'), quadro('B')]]);
    assert.match(r.texto.linhas_a[0], /L1 C9904.*T1 0,50 m²/);
    assert.match(r.texto.linhas_b[0], /T1 0,60 m²/);
    assert.ok(JSON.stringify(r).length < 1600);
    for (const lado of ['a', 'b']) {
      const trechos = q.texto['linhas_' + lado];
      assert.ok(trechos.length <= 6);
      assert.equal(trechos.length + q.texto['mais_linhas_' + lado], 30);
      assert.match(trechos.at(-1), /L30 /);
    }
  });

  test(plugin + ' uma revisão de carimbo não oculta trocas entre linhas inteiras nem comprova nova medida', t => {
    const p = pastaTeste(t);
    const [r, soEspacos, gigante] = comparar(plugin, p, [
      ['Revisão A\nNorte\nSul', 'Revisão B\nSul\nNorte'],
      ['Corte 1,25 m', 'Corte 1,25m'],
      ['X'.repeat(9000) + 'ALFA', 'X'.repeat(9000) + 'BETA'],
    ]);
    assert.match(r.texto.linhas_b.join(' '), /L2 C1.*Sul/);
    assert.equal(soEspacos.situacao_sugerida, 'NAO_VERIFICADO');
    assert.ok(JSON.stringify(gigante).length < 1600);
    assert.match(gigante.texto.so_no_a[0], /….*ALFA$/);
    assert.match(gigante.texto.so_no_b[0], /….*BETA$/);
  });

  test(plugin + ' pede contraprova para igualdade e impede validar a folha de outro par', t => {
    const p = pastaTeste(t);
    comparar(plugin, p, [['Setor L\nSetor R', 'Setor R\nSetor L'], ['A', 'A']]);
    const pares = ler(p, 'pares.json').pares.map(par => ({
      ...par, situacao: 'IGUAL', visual: 'Igual', texto: 'Igual', cotas: 'Iguais',
      resumo: 'Nos dois desenhos, o setor L permanece ao norte e o R ao sul. Só mudou a ordem de leitura.',
    }));
    const conferir = erro => {
      gravar(join(p, 'comparacao.json'), { versao: 1, id_execucao: 'teste', resultado: 'IGUAIS', resumo: 'Conferido.',
        projeto_a: { descricao: 'A' }, projeto_b: { descricao: 'B' }, pares, diferencas: [], ferramentas: [], limitacoes: [] });
      rodar(plugin, p, 'conferir-comparacao', erro);
    };
    conferir();
    const resumo = pares[0].resumo;
    delete pares[0].resumo;
    conferir(/P01.*contraprova/i);
    pares[0].resumo = resumo;
    [pares[0].b, pares[1].b] = [pares[1].b, pares[0].b];
    conferir(/P01.*pares\.json/);
    [pares[0].b, pares[1].b] = [pares[1].b, pares[0].b];
    gravar(join(p, 'comparacoes', 'P01.json'), { ...lerPar(p, 0), id_execucao: 'outra' });
    conferir(/P01.*outra execução/);
  });

  test(plugin + ' mantém separadas as diferenças provadas e as pendências de verificação', t => {
    const p = pastaTeste(t);
    comparar(plugin, p, [['Lote 1,20 m', 'Lote 1,40 m'], [null, null]]);
    const pares = ler(p, 'pares.json').pares.map(par => ({ ...par, situacao: 'NAO_VERIFICADO',
      visual: 'Ilegível', texto: 'Sem extração', cotas: 'Pendentes', resumo: 'Imagens ilegíveis.' }));
    const diferenca = { id: 'D01', par: 'P01', categoria: 'cota', titulo: 'Lote', descricao: 'Medida alterada.',
      no_projeto_a: 'Lote 1,20 m', no_projeto_b: 'Lote 1,40 m' };
    const conferir = erro => {
      gravar(join(p, 'comparacao.json'), { versao: 1, id_execucao: 'teste', resultado: 'DIFERENTES', resumo: 'Uma mudança.',
        projeto_a: { descricao: 'A' }, projeto_b: { descricao: 'B' }, pares, diferencas: [diferenca],
        ferramentas: [], limitacoes: ['P02 sem texto ou imagem legível.'] });
      rodar(plugin, p, 'conferir-comparacao', erro);
    };
    conferir(/P01.*NAO_VERIFICADO/);
    Object.assign(pares[0], { situacao: 'DIFERENTE', resumo: 'Medida alterada.', texto: 'Alterado', cotas: '1,20 m para 1,40 m' });
    conferir();
    const inventario = ler(p, 'inventario.json');
    inventario.projeto_a.pecas[0].versao_divergente = true;
    gravar(join(p, 'inventario.json'), inventario);
    pares[1].situacao = 'IGUAL';
    conferir(/P02.*versão divergente/);
  });

  test(plugin + ' o Editor só recebe a entrega do rascunho após validação completa', t => {
    const p = pastaTeste(t);
    comparar(plugin, p, [['X', 'X']]);
    const [par] = ler(p, 'pares.json').pares;
    const entrega = { versao: 1, id_execucao: 'teste', resultado: 'INCONCLUSIVO', resumo: 'Sem desenho legível.',
      pares: [{ ...par, situacao: 'NAO_VERIFICADO', visual: 'Ilegível', texto: 'Igual', cotas: 'Sem medidas', resumo: 'Ilegível.' }],
      projeto_a: { descricao: 'A' }, projeto_b: { descricao: 'B' }, diferencas: [], ferramentas: [], limitacoes: [] };
    const conferir = erro => {
      gravar(join(p, 'comparacao.rascunho.json'), entrega);
      cli(plugin, 'conferir-comparacao', ['--finalizar'], p, { texto: true, erro });
    };
    conferir(/limitacoes/);
    assert.ok(!existsSync(join(p, 'comparacao.json')));
    assert.ok(!existsSync(join(p, 'comparacao.validada.json')));
    entrega.limitacoes.push('Sem desenho legível.');
    conferir();
    assert.deepEqual(ler(p, 'comparacao.json'), entrega);
    const recibo = ler(p, 'comparacao.validada.json');
    assert.equal(recibo.versao, 1);
    assert.equal(recibo.id_execucao, 'teste');
    for (const nome of ['entrada-comparativo.json', 'inventario.json', 'pares.json', 'comparacao.rascunho.json', 'comparacao.json']) {
      const atual = createHash('sha256').update(readFileSync(join(p, nome))).digest('hex');
      assert.equal(recibo.arquivos[nome], atual, nome);
    }
  });

  test(plugin + ' não compara A contra si mesmo se o par editado aponta para a peça errada', t => {
    const p = pastaTeste(t);
    comparar(plugin, p, [['A', 'B']]);
    const base = ler(p, 'pares.json');
    base.pares[0].b.peca = 'a1';
    gravar(join(p, 'pares.json'), base);
    rodar(plugin, p, 'comparar', /P01.*[Bb].*inventario\.json/);
  });

  test(plugin + ' não usa renderização em cache com pixels faltando como prova de igualdade', async t => {
    const p = pastaTeste(t), { lerPgm } = await modulo(plugin, 'comum');
    const arq = join(p, 'folha.pgm');
    gravar(arq, Buffer.from('P5\n4 3\n255\nabc'));
    assert.throws(() => lerPgm(arq), /PGM/);
    gravar(arq, Buffer.from('P5\r\n2 2\r\n255\r\n\nabc'));
    assert.deepEqual([...lerPgm(arq).px], [10, 97, 98, 99]);
  });

  test(plugin + ' listas extensas continuam legíveis por linha e preservam todas as medidas dos dois lados', t => {
    const p = pastaTeste(t);
    const valores = n => Array.from({ length: 161 }, (_, i) => (n + i) + ',25 m²');
    const [r] = comparar(plugin, p, [[valores(1000).join(' '), valores(2000).join(' ')]]);
    const blocos = ['comparacoes/P01.json', ...r.continuacoes].map(arq => {
      const texto = readFileSync(join(p, arq), 'utf8');
      assert.ok(texto.split('\n').every(l => l.length < 2000));
      return JSON.parse(texto);
    });
    assert.deepEqual(blocos.flatMap(b => b.cotas.so_no_a), valores(1000));
    assert.deepEqual(blocos.flatMap(b => b.cotas.so_no_b), valores(2000));
  });
}
