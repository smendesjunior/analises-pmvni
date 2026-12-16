import test from 'node:test';
import assert from 'node:assert/strict';
import { createHash } from 'node:crypto';
import { join } from 'node:path';
import { gravar, modulo, pastaTeste, provedores } from './lacunas-apoio.mjs';

async function norma(t, provedor, paginas) {
  const raiz = pastaTeste(t);
  const pdf = join(raiz, 'leg', 'exemplo.pdf');
  const conteudo = 'PDF de teste';
  const sha256 = createHash('sha256').update(conteudo).digest('hex');
  gravar(pdf, conteudo);
  gravar(join(raiz, 'leg', 'exemplo.json'), { esquema: 'pmvni.norma.v1', arquivo: 'exemplo.pdf', sha256, paginas });
  gravar(join(raiz, '00 - INDICE DO KIT', 'catalogo_legislacao.json'), {
    normas: [{ id: 'exemplo', modo: 'texto', json: 'leg/exemplo.json', vigencia: { situacao: 'a_confirmar' } }]
  });
  const { executar } = await modulo('analise-' + provedor, 'consultar-norma');
  const consultar = (...args) => executar(['--kit', raiz, '--cache', raiz, 'exemplo', ...args]);
  return { consultar, pdf, sha256 };
}

for (const provedor of provedores) {
  test(provedor + ' consulta até quatro artigos com os mesmos trechos e lacunas das chamadas individuais', async t => {
    const { consultar, pdf, sha256 } = await norma(t, provedor, [
      { pagina: 1, texto: 'Art. 1 Versão inicial\nArt. 1 Redação dada pela revisão\nArt. 6 Regra extensa\n' + 'a'.repeat(4500) },
      { pagina: 2, texto: 'Última condição.\nArt. 7 Requisito seguinte' },
      { pagina: 3, texto: '', sem_texto_pesquisavel: true }
    ]);
    const lote = await consultar('--artigos', '1,6,7,99');
    assert.equal(lote.situacao, 'OK', lote.motivo);
    assert.equal(lote.caminho_pdf, pdf);
    assert.equal(lote.sha256, sha256);
    assert.equal(lote.integridade, 'conferida');
    assert.deepEqual(lote.vigencia, { situacao: 'a_confirmar' });
    assert.deepEqual(lote.paginas_sem_texto, [3]);
    assert.deepEqual(lote.artigos.map(a => a.consulta), ['art. 1', 'art. 6', 'art. 7', 'art. 99']);
    for (const artigo of lote.artigos) {
      const unico = await consultar(artigo.consulta);
      assert.equal(artigo.situacao, unico.situacao);
      assert.equal(artigo.caminho_pdf, undefined);
      for (const campo of ['trechos', 'proximo', 'total_trechos', 'motivo', 'registrar', 'dica'])
        assert.deepEqual(artigo[campo], unico[campo]);
    }
    const [primeiro, longo, curto, ausente] = lote.artigos;
    assert.equal(primeiro.trechos[0].redacao, 'possivel_anterior');
    assert.equal(ausente.situacao, 'LACUNA');
    assert.equal(curto.proximo, null);
    assert.equal(longo.proximo, 3);
    const fim = await consultar(longo.consulta, String(longo.proximo));
    assert.equal(fim.trechos.at(-1).texto, 'Última condição.');
    assert.equal(fim.trechos.at(-1).pagina, 2);
    assert.equal(fim.proximo, null);
    gravar(pdf, 'O PDF foi substituído');
    const alterado = await consultar('--artigos', '1,6,7');
    assert.equal(alterado.situacao, 'LACUNA');
    assert.match(alterado.motivo, /SHA-256/);
    assert.equal(alterado.artigos, undefined);
  });

  test(provedor + ' elimina artigos repetidos preservando a ordem, os milhares e os sufixos', async t => {
    const { consultar } = await norma(t, provedor, [{ pagina: 1, texto: 'Art. 6-A Regra especial\nArt. 1.301 Texto' }]);
    const r = await consultar('--artigos', '1.301, 6-A, 1301, 6-a, 6-A');
    assert.equal(r.situacao, 'OK', r.motivo);
    assert.deepEqual(r.artigos.map(a => [a.consulta, a.trechos[0].texto]),
      [['art. 1.301', 'Art. 1.301 Texto'], ['art. 6-A', 'Art. 6-A Regra especial']]);
  });

  test(provedor + ' recusa lista inválida ou mais de quatro artigos distintos sem devolver um lote parcial', async t => {
    const { consultar } = await norma(t, provedor, [{ pagina: 1, texto: 'Art. 1 Primeiro' }]);
    for (const args of [[], [''], ['1,,7'], ['a'], ['1,2,3,4,5'], ['1,6', '3']]) {
      const r = await consultar('--artigos', ...args);
      assert.equal(r.situacao, 'LACUNA');
      assert.match(r.motivo, /--artigos/);
      assert.equal(r.artigos, undefined);
    }
  });

  test(provedor + ' atribui a continuação de um item à página certa e exclui o item seguinte', async t => {
    const { consultar } = await norma(t, provedor, [
      { pagina: 3, texto: '5.2.1 Início' },
      { pagina: 4, texto: 'Continuação\n5.2.1.1 Subitem\n5.2.10 Outro item' }
    ]);
    const r = await consultar('--item', '5.2.1');
    assert.equal(r.situacao, 'OK', r.motivo);
    assert.deepEqual(r.trechos.map(x => [x.pagina, x.texto]), [[3, '5.2.1 Início'], [4, 'Continuação\n5.2.1.1 Subitem']]);
  });

  test(provedor + ' permite obter o fim de um item longo sem truncar nem repetir trechos', async t => {
    const corpo = '5.2.1 Início\n' + 'Linha de teste.\n'.repeat(600) + 'Última ressalva.';
    const { consultar } = await norma(t, provedor, [{ pagina: 8, texto: corpo + '\n5.2.2 Outra regra' }]);
    let inicio = 0, texto = '';
    do {
      const r = await consultar('--item', '5.2.1', String(inicio));
      assert.equal(r.situacao, 'OK', r.motivo);
      assert.ok(r.trechos.length > 0 && r.trechos.length <= 3);
      texto += r.trechos.map(x => x.texto).join('');
      if (r.proximo !== null) assert.equal(r.proximo, inicio + r.trechos.length);
      inicio = r.proximo;
    } while (inicio !== null);
    assert.equal(texto.length, corpo.length);
    assert.equal(texto, corpo);
  });

  test(provedor + ' devolve o caminho do PDF conferido para a matriz e rejeita a versão alterada', async t => {
    const { consultar, pdf, sha256 } = await norma(t, provedor, [{ pagina: 1, texto: 'Art. 1 Regra de exemplo' }]);
    for (const args of [['art. 1'], ['--pagina', '1']]) {
      const r = await consultar(...args);
      assert.equal(r.situacao, 'OK', r.motivo);
      assert.equal(r.caminho_pdf, pdf);
      assert.equal(r.sha256, sha256);
    }
    gravar(pdf, 'Novo documento');
    const alterada = await consultar('art. 1');
    assert.equal(alterada.situacao, 'LACUNA');
    assert.equal(alterada.caminho_pdf, undefined);
  });
}
