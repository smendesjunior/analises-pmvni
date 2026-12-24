import test from 'node:test';
import assert from 'node:assert/strict';
import { acoes, concluir, notaInterna, revisarIndices, simplificar } from '../../src/Pmvni.Agentes/GeminiWeb/redacao.mjs';

test('Usar o infinitivo e uma ação por linha, sem alterar cotas ou alternativas', () => {
  assert.equal(acoes('Recomenda-se apresentar a A01 e cotar a vaga de 2,50 × 5,00 m.'),
    'Apresentar a A01.\nCotar a vaga de 2,50 × 5,00 m.');
  assert.equal(acoes('É necessário corrigir a área. Indique a taxa de 33,33%'),
    'Corrigir a área.\nIndicar a taxa de 33,33%.');
  assert.equal(acoes('O requerente deverá informar a data e apresentar documento assinado pelo proprietário ou procurador.'),
    'Informar a data.\nApresentar documento assinado pelo proprietário ou procurador.');
  assert.equal(acoes('Solicita-se a correção da taxa.'), 'Corrigir a taxa.');
  assert.equal(acoes('Recomenda-se que o responsável apresente a ART.'), 'Apresentar a ART.');
  assert.equal(acoes('Devem ser apresentados os cortes.'), 'Apresentar os cortes.');
  assert.equal(acoes('Deverá ser corrigida a área.'), 'Corrigir a área.');
  assert.equal(acoes('Representar, nomear e cotar os ambientes.'), 'Representar com nomes e medidas os ambientes.');
  assert.equal(acoes('Corrigir a rampa para 7,50% e cotar a largura.'), 'Corrigir a rampa para 7,50%.\nCotar a largura.');
});

test('Preservar o sentido de negativas, condições e complementos comuns', () => {
  for (const s of [
    'Não remover a porta e manter o acesso.',
    'Apresentar o registro ou justificar a dispensa.',
    'Apresentar a planta para verificar a área e conferir o acesso.',
    'Se houver alteração, corrigir as cotas e apresentar nova planta.',
  ]) assert.equal(acoes(s), s);
  assert.equal(simplificar('Constata-se que a A02 indica 1,50 m; falta a altura.'),
    'A A02 indica 1,50 m. Falta a altura.');
  assert.equal(concluir('O projeto tem pendências.\n- Deve-se indicar a zona.\n- Apresente a ART.'),
    'O projeto tem pendências.\n- Indicar a zona.\n- Apresentar a ART.');
});

test('Resumir a nota interna e transferir a observação longa sem apagar a evidência nem mudar a classificação', () => {
  const texto = 'A ocupação na A01 é de 40%. A projeção de 120,00 m² em um terreno de 360,00 m² resulta em 33,33%. Falta o limite da zona.';
  const itens = [{ secao: 9, verificacao: 'Conferência da ocupação.' }];
  const linhas = [{ icone: 'to', nome: 'Ocupação', texto, situacao: 'DIVERGENCIA' }];
  revisarIndices(linhas, itens);
  assert.ok(linhas[0].texto.length <= 100);
  assert.equal(linhas[0].situacao, 'DIVERGENCIA');
  assert.ok(itens[0].verificacao.includes(texto));
  assert.equal(notaInterna('', texto, 'NAO_COMPROVADO', 'Zona'), 'Falta o limite da zona.');
});
