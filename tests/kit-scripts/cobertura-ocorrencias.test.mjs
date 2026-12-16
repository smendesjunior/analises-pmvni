import test from 'node:test';
import assert from 'node:assert/strict';
import { join } from 'node:path';
import { KIT, lerJson } from './kit.mjs';
import { cli, gravar, modulo, pastaTeste, provedores } from './lacunas-apoio.mjs';

const exemplo = (id, secao) => ({
  id, secao, situacao: 'ATENDE', titulo: id, verificacao: 'Medida na planta.',
  providencia: 'Nenhuma.', base_legal: 'Norma de teste', referencia: 'Prancha 1', evidencia: 'Folha 1'
});

for (const provedor of provedores) {
  const plugin = 'analise-' + provedor;
  const refs = join(KIT, plugin, 'skills', plugin, 'references');
  const plano = lerJson(join(refs, 'grupos.json'));
  const catalogo = lerJson(join(refs, 'ocorrencias-frequentes.json')).ocorrencias;

  async function cenario(t) {
    const pasta = pastaTeste(t);
    const { montar } = await modulo(plugin, 'montar-dados');
    const salvar = (nome, valor) => gravar(join(pasta, nome), valor);
    const ler = nome => lerJson(join(pasta, nome));
    const matriz = { id_execucao: 'ensaio', evidencias: {}, grupos: plano.map(({ id, secoes }) => ({
      id, id_execucao: 'ensaio', auditoria: 'conferida',
      secoes: secoes.map(numero => ({ numero, estado: 'ANALISADO', evidencia: 'Prancha 1', lacunas: [] }))
    })) };
    const grupos = Object.fromEntries(plano.map(({ id }) => [id, {
      grupo: id, id_execucao: 'ensaio', itens: catalogo.filter(o => o.grupo_dono === id).map(o => exemplo(o.id, o.secoes[0]))
    }]));
    salvar('id-execucao.txt', 'ensaio');
    const juntar = async () => {
      salvar('matriz-evidencias.json', matriz);
      for (const [n, g] of Object.entries(grupos)) salvar('itens-grupo-' + n.padStart(2, '0') + '.json', g);
      const resultado = await montar(pasta);
      const conferencia = ler('conferencia.json');
      return { resultado, conferencia, pendencias: conferencia.pendencias_ocorrencias ?? [],
        prioridades: ler('prioridades.json'), itens: ler('dados.json').itens };
    };
    return { juntar, pasta, matriz, grupos };
  }

  test(plugin + ' conserva a prioridade, a seção e a prova do dono mesmo na edição pelo grupo 15', async t => {
    const { grupos, pasta, juntar } = await cenario(t);
    gravar(join(pasta, 'conferencia.json'), {
      itens: [{ id: 'OF-AFAST', grupo: 6, evidencia: 'Prova de outro grupo', auditado: true }]
    });
    grupos[7].itens.find(i => i.id === 'OF-AFAST').prioridade = 2;
    grupos[15].itens.push({ id: 'OF-AFAST', secao: 28, titulo: 'Afastamento reunido', prioridade: 2, evidencia: 'Prova do consolidador' });
    const { conferencia, pendencias, prioridades, itens } = await juntar();
    assert.deepEqual(pendencias, []); // Sem obrigação de gerar os gatilhos condicionais.
    assert.ok(catalogo.every(o => prioridades[o.id] === 1));
    const original = conferencia.itens.find(i => i.id === 'OF-AFAST');
    assert.equal(original.auditado, false);
    assert.deepEqual([original.grupo, original.secao, original.evidencia], [7, 10, 'Folha 1']);
    assert.equal(itens.find(i => i.id === 'OF-AFAST').titulo, 'Afastamento reunido');
    assert.ok(itens.every(i => !('prioridade' in i)));
  });

  test(plugin + ' registra omissão, mantém a prova do outro grupo e encerra o alerta após a fusão explícita', async t => {
    const { grupos, pasta, juntar } = await cenario(t);
    const [ausente] = grupos[7].itens.splice(grupos[7].itens.findIndex(i => i.id === 'OF-AFAST'), 1);
    grupos[6].itens.push({ ...exemplo(ausente.id, 9), evidencia: 'Folha 2' });
    const inicial = await juntar();
    assert.deepEqual(inicial.pendencias, ['Grupo 7 sem registro próprio de OF-AFAST.']);
    assert.ok(!inicial.itens.some(i => i.id === 'OF-AFAST'));
    assert.equal(inicial.conferencia.itens.find(i => i.id === 'OF-AFAST-G06').evidencia, 'Folha 2');
    const { avisos } = cli(plugin, 'gerar-rpmvni', ['dados.json', 'conferencia.json', 'ensaio.rpmvni'], pasta);
    assert.deepEqual(avisos.filter(a => a.mensagem === inicial.pendencias[0]), [{ mensagem: inicial.pendencias[0], itens: [] }]);
    grupos[7].itens.push(ausente);
    const dupla = await juntar();
    assert.match(dupla.pendencias.join(), /repetidos.*OF-AFAST-G06/);
    assert.equal(dupla.conferencia.itens.find(i => i.id === 'OF-AFAST').evidencia, 'Folha 1');
    grupos[15].consolidar = [{ manter: ausente.id, incorporar: ['OF-AFAST-G06'], motivo: 'Mesmo fato' }];
    const final = await juntar();
    assert.deepEqual(final.pendencias, []);
    assert.equal(final.conferencia.correspondencia_ids['OF-AFAST-G06'].principal, ausente.id);
    assert.equal(final.itens.length, catalogo.length);
  });

  test(plugin + ' distingue omissões finais de registros parciais, antigos ou ainda em auditoria', async t => {
    const { grupos, matriz, juntar } = await cenario(t);
    grupos[7].itens = [];
    assert.ok((await juntar()).pendencias.length);
    matriz.grupos.at(-1).auditoria = 'aberta';
    assert.deepEqual((await juntar()).pendencias, []);
    matriz.grupos.at(-1).auditoria = 'conferida';
    grupos[15].id_execucao = 'antiga';
    assert.deepEqual((await juntar()).pendencias, []);
    matriz.grupos[0].secoes[0].evidencia = '';
    grupos[15].id_execucao = 'ensaio';
    assert.deepEqual((await juntar()).pendencias, []);
  });

  test(plugin + ' conserva as lacunas no resumo e protege o item documental contra fusão indevida', async t => {
    const { grupos, matriz, pasta, juntar } = await cenario(t);
    const secao = matriz.grupos[0].secoes[0];
    secao.lacunas.push('Falta a peça de teste.');
    const faltante = await juntar();
    assert.match(faltante.pendencias.join(), /sem OF-LACUNAS/);
    assert.ok(!faltante.itens.some(i => i.id === 'OF-LACUNAS'));
    const resumo = cli(plugin, 'matriz', ['--resumo'], pasta);
    assert.deepEqual(resumo.grupos[0].lacunas, [[secao.numero, secao.lacunas[0]]]);
    grupos[15].itens.push({ ...exemplo('OF-LACUNAS', 28), situacao: 'NAO_COMPROVADO', prioridade: 1 });
    grupos[15].consolidar = [{ manter: 'OF-AFAST', incorporar: ['OF-LACUNAS'] }];
    const resolvida = await juntar();
    assert.deepEqual(resolvida.pendencias, []);
    assert.equal(resolvida.prioridades['OF-LACUNAS'], 2);
    assert.ok(resolvida.resultado.informes.some(m => m.includes('preservados separadamente')));
    secao.lacunas = [];
    assert.match((await juntar()).pendencias.join(), /OF-LACUNAS sem lacunas/);
  });
}
