import test from 'node:test';
import assert from 'node:assert/strict';
import { modulo, provedores } from './lacunas-apoio.mjs';

for (const provedor of provedores) {
  const { conferirIndices, conferirLinhaIndice } = await modulo('analise-' + provedor, 'indices');

  const padrao=Object.freeze({icone:'to',calculo:'50 ÷ 200 × 100 = 25,00%',projeto:'25,00%',limite:'Até 30%',situacao:'PENDENTE'});
  const linha=parcial=>({...padrao,...parcial});
  const codigos=parcial=>conferirIndices({indices:{linhas:[linha(parcial)]}}).map(a=>a.codigo);

  test(provedor + ' PENDENTE, DIVERGENCIA e DECISAO_DO_ANALISTA não são avaliados como aprovação pelo valor',()=>{
    for(const situacao of ['PENDENTE','DIVERGENCIA','DECISAO_DO_ANALISTA']){
      assert.deepEqual(codigos({situacao}),[]);
      assert.deepEqual(codigos({situacao,limite:'Máximo 1%'}),[]);
    }
  });

  test(provedor + ' isola inconsistência de operação sem transformar observação de arredondamento em desculpa para erro grande',()=>{
    const dados={indices:{linhas:[null,linha({icone:'pav'}),linha({calculo:'50 ÷ 200 × 100 = 35%',projeto:'35%',texto:'Arredondado.'})]}};
    const antes=JSON.stringify(dados);
    const a=conferirIndices(dados);
    assert.equal(a.length,1);
    assert.deepEqual([a[0].linha,a[0].icone,a[0].codigo,a[0].tipo],[3,'to','RESULTADO_DIVERGENTE','aritmetica']);
    assert.equal(JSON.stringify(dados),antes);
  });

  test(provedor + ' projeto distinto da conta é revisão contextual e pode já estar explicado',()=>{
    const p={projeto:'33,00%'};
    assert.deepEqual(codigos(p),['PROJETO_DIVERGENTE']);
    assert.equal(conferirLinhaIndice(linha(p)).avisos[0].tipo,'revisao');
    assert.deepEqual(codigos({...p,situacao:'DIVERGENCIA'}),[]);
    assert.deepEqual(codigos({...p,texto:'Divergência entre o quadro e o cálculo.'}),[]);
    assert.deepEqual(codigos({...p,texto:'Incompatibilidade entre o quadro e a conta.'}),[]);
    for(const texto of ['Não foi constatada divergência.', 'Não foram identificadas divergências.',
      'Não se verificou divergência.', 'Sem divergência.', 'Não há incompatibilidade.', 'Não diverge.',
      'Não apresenta incompatibilidades.', 'Sem divergência de arredondamento.', 'Nenhuma divergência encontrada.'])
      assert.deepEqual(codigos({...p,texto}),['PROJETO_DIVERGENTE'],texto);
    assert.deepEqual(codigos({...p,texto:'Sem divergência de área. O valor do projeto diverge da conta.'}),[]);
    assert.deepEqual(codigos({...p,conferir:'Arredondamento dos valores.'}),['PROJETO_DIVERGENTE']);
  });

  test(provedor + ' uma diferença pequena na última casa só gera aviso sem explicação pertinente',()=>{
    const p={calculo:'1 ÷ 3 × 100 ≈ 33,33%',projeto:'33,34%'};
    assert.deepEqual(codigos(p),['ARREDONDAMENTO']);
    assert.deepEqual(codigos({...p,conferir:'Diferença de arredondamento no projeto.'}),[]);
    for(const texto of ['Sem arredondamento. Valores conferidos.', 'Não há diferença de precisão.', 'Resultado não truncado.', 'Não houve arredondamento nem truncamento.', 'Sem arredondamento. Não há divergência.'])
      assert.deepEqual(codigos({...p,texto}),['ARREDONDAMENTO'],texto);
    assert.deepEqual(codigos({...p,texto:'Sem arredondamento da base. Projeto truncado em duas casas decimais.'}),[]);
    assert.deepEqual(codigos({...p,texto:'Valor truncado na prancha.'}),[]);
    assert.deepEqual(codigos({...p,projeto:'33,33%'}),[]);
    assert.deepEqual(codigos({...p,projeto:'33,34%',calculo:'1 ÷ 3 × 100 ≈ 33,34%'}),['ARREDONDAMENTO']);
    assert.deepEqual(codigos({...p,projeto:'33,34%',calculo:'1 ÷ 3 × 100 ≈ 33,34%',texto:'Valor arredondado.'}),[]);
    assert.deepEqual(codigos({...p,projeto:'33,49%'}),['PROJETO_DIVERGENTE']);
    assert.deepEqual(codigos({...p,projeto:'33,3%'}),[]);
  });

  test(provedor + ' apenas o limite orientado na própria linha permite apontar incoerência com a situação',()=>{
    for(const limite of ['Máx. 20%','até 20%','≤20%','Máximo de 20% (40 m²)','<= 20%'])
      assert.deepEqual(codigos({limite,situacao:'CONTA_CONFERE'}),['ESTADO_LIMITE']);
    for(const limite of ['20%','20% ou 30%','20 m²','até 20% ou 30%','Anexo II','Até 20% ou 50 m²','até 20% se aplicável','< 25%'])
      assert.deepEqual(codigos({limite,situacao:'CONTA_CONFERE'}),[]);
    assert.deepEqual(codigos({icone:'tp',limite:'Mínimo de 30%',situacao:'CONTA_CONFERE'}),['ESTADO_LIMITE']);
    assert.deepEqual(codigos({icone:'tp',limite:'≥25%',situacao:'CONTA_CONFERE'}),[]);
    assert.deepEqual(codigos({icone:'tp',limite:'Min. 25%',situacao:'NAO_ATENDE'}),['ESTADO_LIMITE']);
    assert.deepEqual(codigos({icone:'tp',limite:'≥30%',situacao:'NAO_ATENDE'}),[]);
  });

  test(provedor + ' forma brasileira, divisões, escalas e fronteiras exatas sem arredondar antes da comparação',()=>{
    const ca={icone:'ca',calculo:'2.400,00 m² ÷ 1.200,00 m² = 2,00',projeto:'2',limite:'máx. 2,00 (2.400,00 m²)',situacao:'CONTA_CONFERE'};
    assert.deepEqual(codigos(ca),[]);
    assert.equal(conferirLinhaIndice(linha(ca))?.limite,true);
    assert.deepEqual(codigos({...ca,limite:'≤ 1,99'}),['ESTADO_LIMITE']);
    const decimal={calculo:'0,3 / 1,2 * 100 = 25%',limite:'≤25%',situacao:'CONTA_CONFERE'};
    assert.deepEqual(codigos(decimal),[]);
    assert.deepEqual(codigos({...decimal,calculo:'25,001 ÷ 100 × 100 = 25,00%'}),['ESTADO_LIMITE']);
    assert.deepEqual(codigos({...decimal,calculo:'0,3 ÷ 1,2 x 100',projeto:'0,30 m² ou 25%'}),[]);
    assert.deepEqual(codigos({icone:'ca',calculo:'1 ÷ 8 = 0,12',projeto:'0,13',limite:'0,2'}),[]);
  });

  test(provedor + ' apenas fórmulas suportadas são analisadas, sem executar texto ou aceitar conteúdo ambíguo',()=>{
    for(const calculo of ['15 ÷ 0 × 100','1.5 ÷ 3 × 100','20 a 24 ÷ 50 × 100','3 ÷ 6 × 100 = 50% ou 80%',
      '2 m² ÷ 3 m × 100', '4 ÷ 12 × 50','0.500 ÷ 2 × 100', '1.500 ÷ 2 × 100', '25 ÷ 1 × 100 m²',
      'process.exit(1)','50 ÷ 200 × 100 = 25% + 1%', '50 ÷ 200 × 100 = 25% ; process.exit(99)', '9'.repeat(3000)]) {
      assert.equal(conferirLinhaIndice(linha({calculo})),null);
    }
    for(const projeto of ['25% ou 55%','25 m²','25','não informado','1.50%'])assert.equal(conferirLinhaIndice(linha({projeto})).projeto,false);
    assert.equal(conferirLinhaIndice(linha({icone:'ca'})),null);
    assert.equal(conferirLinhaIndice(linha({icone:'afa'})),null);
    assert.deepEqual(conferirIndices({indices:{linhas:{}}}),[]);
    assert.deepEqual(conferirIndices(null),[]);
  });

  test(provedor + ' uma segunda hipótese do mesmo ícone conserva a posição correta do aviso e não vaza texto do processo',()=>{
    const d=Object.freeze({indices:Object.freeze({linhas:Object.freeze([padrao,Object.freeze(linha({projeto:'39%',texto:'identificador privado'}))])})});
    const a=conferirIndices(d);
    assert.equal(a.length,1);
    assert.equal(a[0].linha,2);
    assert.ok(!JSON.stringify(a).includes('identificador privado'));
    assert.deepEqual(conferirIndices(d),a);
  });

}
