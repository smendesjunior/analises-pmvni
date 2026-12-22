import test from 'node:test';
import assert from 'node:assert/strict';
import { createHash } from 'node:crypto';
import { join } from 'node:path';
import { provedores, pastaTeste, gravar, modulo, cli } from './lacunas-apoio.mjs';

for (const provedor of provedores) test(provedor + ' consulta norma, índice, paginação e integridade em acervo fictício', async t => {
  const plugin = 'analise-' + provedor, raiz = pastaTeste(t);
  const local = join(raiz, 'leg'), pdf = Buffer.from('%PDF-fictício');
  const sha256 = createHash('sha256').update(pdf).digest('hex');
  const paginas = [
    { pagina: 1, texto: 'ANEXO VI\nCAPÍTULO I\nArt. 1.301 Texto anterior\nArt. 1.301 Outra versão\nArt. 1.301 Redação dada pela revisão\n5.2.1 Pé - direito\n5.2.1.1 Subitem\n5.2.2 Item seguinte\na\u0301rea permeabi\nlidade  20\n' },
    { pagina: 2, texto: 'Continua\n5.2.1 Item repetido\n' + 'área '.repeat(1600) },
    { pagina: 3, texto: '', sem_texto_pesquisavel: true }
  ];
  const norma = { esquema: 'pmvni.norma.v1', arquivo: 'obra.pdf', sha256, paginas,
    dispositivos: [...Array(3)].map(() => ({ tipo: 'Artigo', pagina: 1 })).concat({ tipo: 'Inciso', rotulo: 'Inciso I', pagina: 1 }) };
  const entrada = { id: 'demo', titulo: 'Código de Obras', aliases: ['obra'], json: 'leg/obra.json', modo: 'texto', assuntos: ['urbanismo'], vigencia: { situacao: 'vigente' } };
  const catalogo = join(raiz, '00 - INDICE DO KIT', 'catalogo_legislacao.json');
  gravar(join(local, 'obra.pdf'), pdf);
  gravar(join(local, 'obra.json'), norma);
  gravar(catalogo, { normas: [entrada, { ...entrada, id: 'lic', modo: 'licenciada' }, { ...entrada, id: 'falto', json: 'ausente.json', integridade: 'ausente' }] });
  const { executar, consultar } = await modulo(plugin, 'consultar-norma');
  const consulta = (...args) => executar(['--kit', raiz, '--cache', join(raiz, 'cache'), ...args]);
  const lacuna = async (consulta, motivo) => {
    const resultado = await consulta;
    assert.equal(resultado.situacao, 'LACUNA', JSON.stringify(resultado));
    assert.match(resultado.motivo, motivo);
    assert.ok(resultado.registrar.includes(resultado.motivo));
  };
  const art = await consulta('obra', 'art. 1.301');
  assert.equal(art.integridade, 'conferida');
  assert.equal(art.trechos[0].redacao, 'possivel_anterior');
  assert.match(art.trechos.at(-1).texto, /Redação dada/);
  const pag = await consulta('leg/obra.pdf', '--pagina', '1');
  assert.equal(pag.integridade, 'cache');
  assert.match(pag.texto, /≤ 20/);
  assert.ok((await consulta(join(local, 'obra.json'), 'pé direito')).trechos[0].texto.includes('Pé - direito'));
  assert.equal((await consulta('demo', 'área')).proximo, 3);
  assert.ok((await consulta('demo', 'área', '3')).trechos.length);
  const sum = await consulta('demo', '--sumario');
  assert.ok(sum.sumario.includes('ANEXO VI · p.1'));
  assert.ok(sum.sumario.some(s => s.includes('possível redação anterior')));
  assert.ok(!(sum.sumario.some(s => s.includes('Inciso I'))));
  assert.ok((await consulta('demo', '--sumario', '--completo')).sumario.includes('Inciso I · p.1'));
  const item = await consulta('demo', '--item', '5.2.1');
  assert.match(item.trechos[0].texto, /Subitem/);
  assert.doesNotMatch(item.trechos[0].texto, /Item seguinte/);
  assert.equal((await consulta('--catalogo', 'urbanismo código')).normas.length, 3);
  const todas = await consulta('--todas', 'área');
  assert.equal(todas.normas[0].achados.length, 3);
  assert.equal(todas.nao_pesquisadas.length, 2);
  for (const [args, motivo] of [
    [[], /uso:/], [['demo'], /informe o termo/], [['demo','zona'], /não encontrado/],
    [['demo','--pagina','3'], /sem texto/], [['demo','--pagina','4'], /não existe/],
    [['demo','--pagina','-1'], /inteiro/], [['demo','--item','x'], /inválido/],
    [['demo','--item','4'], /não encontrado/], [['demo','--item','1','-1'], /deslocamento/],
    [['demo','--sumario','-1'], /deslocamento/], [['demo','obra','-1'], /deslocamento/],
    [['--catalogo','inexistente'], /nenhuma norma/], [['--todas','xpto'], /nenhuma norma/],
    [['--todas'], /informe/], [['licx','área'], /catálogo/], [['falto','área'], /não encontrado/],
    [['https://norma.invalid','área'], /internet/], [['leg/ausente','área'], /não encontrado/]
  ]) await lacuna(consulta(...args), motivo);
  await lacuna(consultar(null, 'índice', 0, {kit: raiz}), /nenhuma norma/);
  assert.equal(cli(plugin, 'consultar-norma', ['--kit', raiz, 'leg/obra.json', '--pagina','2'], raiz).pagina, 2);
  gravar(join(local, 'obra.json'), {...norma, modo: 'referencia_licenciada'});
  await lacuna(consulta('demo', 'obra'), /licenciada/);
  // Norma licenciada com texto no kit: a consulta responde e repassa o aviso de uso (uma linha, sem quebras).
  assert.equal(art.licenca, undefined);
  gravar(join(local, 'obra.json'), {...norma, licenca: 'Norma licenciada:\n  cite o item e parafraseie.'});
  const licenciada = await consulta('demo', '--item', '5.2.1');
  assert.equal(licenciada.situacao, 'OK', licenciada.motivo);
  assert.equal(licenciada.licenca, 'Norma licenciada: cite o item e parafraseie.');
  assert.equal((await consulta('demo', '--artigos', '1301')).licenca, 'Norma licenciada: cite o item e parafraseie.');
  gravar(join(local, 'obra.json'), {...norma, licenca: 7});
  assert.equal((await consulta('demo', '--pagina', '1')).licenca, undefined);
  gravar(join(local, 'obra.json'), {...norma, arquivo: 'outro.pdf'});
  await lacuna(consulta('demo', 'obra'), /não corresponde/);
  gravar(join(local, 'obra.json'), '{');
  await lacuna(consulta('demo', 'obra'), /corrompido/);
  gravar(join(local, 'obra.json'), {});
  await lacuna(consulta('demo', 'obra'), /fora do formato/);
  gravar(join(local, 'obra.json'), norma);
  gravar(join(local, 'obra.pdf'), 'novo');
  await lacuna(consulta('demo', 'obra'), /SHA-256/);
  gravar(catalogo, 'x');
  await lacuna(consulta('--catalogo'), /ilegível/);
});

for (const provedor of provedores) test(provedor + ' localiza palavra inteira fragmentada na extração do PDF', async t => {
  const raiz = pastaTeste(t), pdf = 'pdf de ensaio';
  gravar(join(raiz, 'norma.pdf'), pdf);
  gravar(join(raiz, 'norma.json'), { esquema: 'pmvni.norma.v1', arquivo: 'norma.pdf',
    sha256: createHash('sha256').update(pdf).digest('hex'), paginas: [{ pagina: 2, texto: 'Zona A\nPermeabi\nlidade mínima.' }] });
  const { consultar } = await modulo('analise-' + provedor, 'consultar-norma');
  const r = await consultar(join(raiz, 'norma.json'), 'permeabilidade');
  assert.equal(r.situacao, 'OK', r.motivo);
  assert.equal(r.trechos[0].pagina, 2);
  assert.match(r.trechos[0].texto, /Permeabi\nlidade/);
});
