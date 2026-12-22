import { test } from 'node:test';
import assert from 'node:assert/strict';
import { join } from 'node:path';
import { mkdtempSync, writeFileSync, readFileSync, existsSync, readdirSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { pathToFileURL } from 'node:url';
import { AC } from './kit.mjs';
import { modulo, pastaTeste, provedores } from './lacunas-apoio.mjs';

const { montar } = await import(pathToFileURL(join(AC, 'scripts', 'montar-dados.mjs')).href);

const item = (id, secao, situacao, extra = {}) => ({
  id, secao, situacao, titulo: `Título ${id}`, verificacao: `Verificação ${id}`, providencia: 'Providência.', base_legal: 'LC 70', referencia: 'Prancha 1', ...extra,
});
const gravar = (dir, nome, obj) => writeFileSync(join(dir, nome), JSON.stringify(obj));
const lerJson = f => JSON.parse(readFileSync(f, 'utf8'));

for (const provedor of provedores) {
  const plugin = 'analise-' + provedor;
  test(plugin + ' a capa não substitui o quadro e o alcance da leitura por seção de G8',async t=>{
    const { montar }=await modulo(plugin,'montar-dados');
    const dir=pastaTeste(t);
    writeFileSync(join(dir,'id-execucao.txt'),'atual\n');
    gravar(dir,'entrada-editor.json',{id_execucao:'atual',leitura_por_secao_ia:true});
    const iluminacao={fonte:'Planta de teste 2',ambientes:[],abrangencia:['Sem definição do uso de outro andar.'],
      sem_calculo:{motivo:'Quadro sem a largura das aberturas.',evidencia:'Vista da folha 2.'}};
    gravar(dir,'itens-grupo-08.json',{grupo:8,id_execucao:'atual',itens:[],blocos:{iluminacao}});
    gravar(dir,'itens-grupo-12.json',{grupo:12,id_execucao:'atual',itens:[],blocos:{iluminacao:{fonte:'outra'}}});
    for(const duplicado of [{fonte:{pagina:2}},{ambientes:[{nome:'andar'}]},{abrangencia:[]},{sem_calculo:null},null]){
      gravar(dir,'dados-base.json',{iluminacao:duplicado,capa:{processo:'Teste'}});
      const resultado=await montar(dir);
      const dados=lerJson(join(dir,'dados.json'));
      assert.deepEqual(dados.iluminacao,iluminacao);
      assert.equal(dados.capa.processo,'Teste');
      assert.ok(resultado.informes.some(s=>s.includes('G8')));
    }
  });
  test(plugin + ' anomalias do quadro de G8 impedem a montagem por seção antes da troca dos dados',async t=>{
    const { montar }=await modulo(plugin,'montar-dados');
    const dir=pastaTeste(t);
    writeFileSync(join(dir,'id-execucao.txt'),'atual\n');
    gravar(dir,'entrada-editor.json',{id_execucao:'atual',leitura_por_secao_ia:true});
    gravar(dir,'dados.json',{anterior:true});
    const lacuna={motivo:'Sem largura',evidencia:'Folha 2'};
    for(const iluminacao of [{ambientes:[],fonte:{pagina:1},sem_calculo:lacuna},
      {ambientes:[],fonte:'Folha 2',sem_calculo:{}},{ambientes:[],fonte:'Folha 2',sem_calculo:{motivo:' ',evidencia:'Folha 2'}},
      {ambientes:[],fonte:'Folha 2',sem_calculo:lacuna,abrangencia:[{}]}]){
      gravar(dir,'itens-grupo-08.json',{grupo:8,id_execucao:'atual',itens:[],blocos:{iluminacao}});
      await assert.rejects(()=>montar(dir),/G8/);
      assert.deepEqual(lerJson(join(dir,'dados.json')),{anterior:true});
    }
  });
  test(plugin + ' confere a tabela reconstituída sem deixar avisos de linhas antigas nem apagar uma lacuna real',async()=>{
    const { completarIndices }=await modulo(plugin,'indices');
    const { montarRelatorio }=await modulo(plugin,'gerar-rpmvni');
    const dados={indices:{zona:'Zona de teste',linhas:[]},itens:[item('i1',1,'PENDENTE')]};
    completarIndices(dados);
    const linhas=['Área do terreno','TO','CA','TP','Pavimentos e altura','Afastamentos'].map(parametro=>
      ({parametro,situacao:'PENDENTE',conferir:'Consultar o quadro.'}));
    dados.indices.linhas.push(...linhas);
    const conferir=async()=>{
      const recebido=Buffer.from(JSON.stringify(dados));
      const pacote=await montarRelatorio(recebido,{},async()=>null);
      assert.equal(recebido.toString(),JSON.stringify(dados));
      return pacote.avisos.map(a=>a.mensagem);
    };
    const mensagens=await conferir();
    assert.deepEqual(mensagens.filter(m=>/indices\.linhas\[|falta justificar o resultado/iu.test(m)),[]);
    assert.equal(mensagens.filter(m=>m.includes('veio em formato abreviado')).length,6);
    dados.indices.linhas.push({nome:'Cenário extra',icone:'tp',situacao:'PENDENTE'});
    assert.ok((await conferir()).some(m=>/indices\.linhas\[/iu.test(m)));
    dados.indices={linhas:[],sem_calculo:{motivo:'Sem desenho'}};
    assert.ok((await conferir()).some(m=>m.includes('Índices sem cálculo')));
  });
  test(plugin + ' o reempacotamento não duplica linhas provisórias com uma única leitura abreviada',async()=>{
    const { completarIndices }=await modulo(plugin,'indices');
    const gerado={indices:{declaracoes:[{rotulo:'Área do terreno',valor:'250 m²'}],linhas:[]}};
    completarIndices(gerado);
    const antigos=structuredClone(gerado.indices.linhas);
    const alternativas=['Área do terreno','TO','CA','TP','Pavimentos e altura','Afastamentos'].map(parametro=>
      ({parametro,situacao:'PENDENTE',conferir:'Consultar o quadro.'}));
    alternativas[1].declarado='46,00%';
    const ensaio=antes=>{
      const quadro=structuredClone(gerado);
      quadro.indices.linhas.push(...structuredClone(alternativas));
      antes?.(quadro.indices.linhas);
      completarIndices(quadro);
      const umaVez=structuredClone(quadro);
      completarIndices(quadro);
      assert.deepEqual(quadro,umaVez);
      return quadro.indices.linhas;
    };
    const simples=ensaio();
    assert.equal(simples.length,6);
    assert.equal(simples[0].projeto,'250 m²');
    assert.equal(simples[1].projeto,'46,00%');
    const comNota=ensaio(linhas=>{linhas[1].conferir='Registro preservado.';});
    assert.equal(comNota.length,7);
    assert.equal(comNota[1].conferir,'Registro preservado.');
    const dois=ensaio(linhas=>{linhas.push({...antigos[3],calculo:'Outra hipótese'});});
    assert.equal(dois.filter(l=>l.icone==='tp').length,3);
  });
  test(plugin + ' só aproveita a data inicial do Editor na mesma análise e sob o rótulo correto',async t=>{
    const { montar }=await modulo(plugin,'montar-dados');
    const dir=pastaTeste(t);
    writeFileSync(join(dir,'id-execucao.txt'),'atual\n');
    for(const [id_execucao,data_inicio,rotulo_data,data,esperado] of [
      ['atual','2024-02-29','ANÁLISE',undefined,'29/02/2024'],
      ['atual','2024-03-01','Reanálise',' ','01/03/2024'],
      ['anterior','2024-02-29','ANÁLISE',undefined,undefined],
      ['atual','2025-02-29','ANÁLISE',undefined,undefined],
      ['atual','2026-02-29x','ANÁLISE',undefined,undefined],
      ['atual','2024-02-29','DISTRIBUIÇÃO',undefined,undefined],
      ['atual','2024-02-29','PROTOCOLO',undefined,undefined],
      ['atual','2024-02-29','ANÁLISE','04/12/2023','04/12/2023']]) {
      gravar(dir,'data-analise.json',{id_execucao,data_inicio});
      gravar(dir,'dados-base.json',{capa:{processo:'999/2099',rotulo_data,data}});
      await montar(dir);
      const capa=lerJson(join(dir,'dados.json')).capa;
      assert.equal(capa.data,esperado);
      assert.equal(capa.protocolo,'Data do protocolo a confirmar');
    }
  });
  test(plugin + ' só indica falta da consulta de zoneamento se a seção 5 da execução explicitar a lacuna',async t=>{
    const { montar }=await modulo(plugin,'montar-dados');
    const dir=pastaTeste(t);
    writeFileSync(join(dir,'id-execucao.txt'),'atual\n');
    const secao={numero:5,estado:'NÃO VERIFICÁVEL',evidencia:'Prancha de exemplo',lacunas:['Consulta de zoneamento do lote','Observação interna.']};
    const grupo={id:4,id_execucao:'atual',auditoria:'conferida',secoes:[secao]};
    for(const [grupos,zona,anterior,recuperou] of [
      [[grupo],'A confirmar',undefined,true],
      [[grupo],'Zona 3',undefined,false],
      [[grupo],'A confirmar','Estudo anterior.',false],
      [[{...grupo,id_execucao:'outra'}],'A confirmar',undefined,false],
      [[grupo,grupo],'A confirmar',undefined,false],
      [[{...grupo,secoes:[secao,secao]}],'A confirmar',undefined,false],
      [[{...grupo,secoes:[{...secao,estado:'ANALISADO'}]}],'A confirmar',undefined,false],
      [[{...grupo,secoes:[{...secao,lacunas:['Faltou o corte.']}]}],'A confirmar',undefined,false],
      [[{...grupo,auditoria:'reaberta'}],'A confirmar',undefined,false]]) {
      gravar(dir,'matriz-evidencias.json',{id_execucao:'atual',grupos});
      gravar(dir,'dados-base.json',{indices:{zona,observacao:anterior,linhas:[{icone:'to',situacao:'PENDENTE'}]}});
      await montar(dir);
      const q=lerJson(join(dir,'dados.json')).indices;
      assert.equal(q.zona,zona);
      if(recuperou){assert.match(q.observacao,/zoneamento do lote/i);assert.doesNotMatch(q.observacao,/interna/iu);}
      else assert.equal(q.observacao,anterior);
    }
  });
  test(plugin + ' um quadro de parâmetros alternativo preserva seis pendências sem duplicar cartões nem divulgar notas internas', async t => {
    const { montar } = await modulo(plugin, 'montar-dados');
    const { completarIndices, iconeDaLinha } = await modulo(plugin, 'indices');
    const dir = pastaTeste(t);
    writeFileSync(join(dir, 'id-execucao.txt'), 'atual\n');
    const linhas = ['Área do terreno','TO','CA','TP','Pavimentos e altura','Afastamentos'].map(parametro=>
      ({ parametro, situacao:'PENDENTE', conferir:'Instrução interna apenas para a revisão.' }));
    linhas[0].declarado='250 m²';
    Object.assign(linhas[1],{declarado:'46,8%',recalculado:'46,9%'});
    const g6={ grupo:6, id_execucao:'atual', itens:[item('I',8,'NAO_COMPROVADO')], blocos:{ indices:{ linhas } } };
    gravar(dir,'itens-grupo-06.json',g6);
    const fonte='Prancha de teste 01, quadro de áreas e cortes.', motivo='Não foi possível associar os vãos aos ambientes.';
    gravar(dir,'itens-grupo-08.json',{grupo:8,id_execucao:'atual',itens:[],blocos:{iluminacao:{ambientes:[],fonte,sem_calculo:motivo}}});
    gravar(dir,'dados-base.json',{capa:{processo:'999/2099',rotulo_data:'ANÁLISE'}});
    const r = await montar(dir);
    const dados=lerJson(join(dir,'dados.json')), quadro=dados.indices;
    assert.deepEqual(quadro.linhas.map(l=>l.icone),['plot','to','ca','tp','pav','afa']);
    assert.equal(quadro.zona,'A confirmar');
    assert.equal(quadro.linhas[0].projeto,'250 m²');
    assert.equal(quadro.linhas[1].projeto,'46,8%');
    assert.match(quadro.linhas[1].calculo,/46,9%/u);
    for(const l of quadro.linhas){
      assert.equal(l.situacao,'PENDENTE');
      for (const c of ['nome','descricao','projeto','limite','calculo','texto']) {
        assert.ok(l[c]?.trim(),c);
        assert.ok(!l[c].includes('Instrução interna'),c);
      }
    }
    assert.ok(r.informes.some(x=>x.includes('parâmetro')));
    assert.equal(dados.capa.data,undefined);
    assert.deepEqual(dados.iluminacao.sem_calculo,{motivo,evidencia:fonte});
    assert.deepEqual(lerJson(join(dir,'itens-grupo-06.json')),g6);
    const antes=structuredClone(dados);
    completarIndices(dados);
    assert.deepEqual(dados,antes);
    assert.equal(iconeDaLinha({parametro:'CA ou TO'}),null);
    assert.equal(iconeDaLinha({parametro:'ATENDE AO PROJETO'}),null);
    const registro={indices:{linhas:[{parametro:'TO',declarado:'2%',situacao:'CONTA_CONFERE'}]}};
    completarIndices(registro);
    assert.equal(registro.indices.linhas[1].situacao,'PENDENTE');
    assert.equal(registro.indices.linhas[1].projeto,'2%');
  });
  test(plugin + ' preserva a fonte e a prova de iluminação, sem justificar uma lacuna com fonte ausente', async t => {
    const { montar } = await modulo(plugin, 'montar-dados');
    const dir=pastaTeste(t);
    writeFileSync(join(dir,'id-execucao.txt'),'atual\n');
    for (const iluminacao of [{ambientes:[],fonte:'—',sem_calculo:'Falta a cota.'},
      {ambientes:[],fonte:'Não informado',sem_calculo:'Incompleto.'},
      {ambientes:[],fonte:'Prancha 2',sem_calculo:{motivo:'Falta a cota.',evidencia:'Planta baixa, folha 1.'}},
      {ambientes:[{nome:'Teste'}],fonte:'Folha 2',sem_calculo:'Erro do modelo.'}]) {
      gravar(dir,'dados-base.json',{iluminacao});
      await montar(dir);
      assert.deepEqual(lerJson(join(dir,'dados.json')).iluminacao,iluminacao);
    }
  });
  test(plugin + ' aponta incoerência para revisão sem trocar o estado ou a conta do índice', async t => {
    const { montar } = await modulo(plugin, 'montar-dados');
    const dir = pastaTeste(t);
    writeFileSync(join(dir, 'id-execucao.txt'), 'atual\n');
    const to = { icone: 'to', situacao: 'CONTA_CONFERE', calculo: '55 ÷ 100 × 100 = 60%', projeto: '60%', limite: 'Até 70%' };
    gravar(dir, 'itens-grupo-06.json', { grupo: 6, id_execucao: 'atual', itens: [item('A', 10, 'ATENDE')], blocos: { indices: { linhas: [to] } } });
    const r = await montar(dir);
    assert.ok(r.informes.some(i => i.includes('linha 2 (to)') && i.includes('não reproduz a operação')));
    const salvo = lerJson(join(dir,'dados.json'));
    assert.equal(salvo.indices.linhas[1].situacao, to.situacao);
    assert.equal(salvo.indices.linhas[1].calculo, to.calculo);
    assert.ok(!JSON.stringify(salvo).includes('não reproduz a operação'));
  });
  test(plugin + ' distingue número do processo, data do protocolo e data da análise sem inventar a data ausente', async t => {
    const { montar } = await modulo(plugin, 'montar-dados');
    const dir = pastaTeste(t);
    writeFileSync(join(dir, 'id-execucao.txt'), 'atual\n');
    const capa = { processo: '000/2000', data: '02/06/2000', requerente:'Exemplo', rotulo_data:'ANÁLISE' };
    for (const protocolo of [undefined, null, '   ', '05/05/2000', 'A confirmar', { invalido: true }]) {
      gravar(dir, 'dados-base.json', { capa: { ...capa, protocolo } });
      const r = await montar(dir);
      const c = lerJson(join(dir,'dados.json')).capa;
      const faltou = protocolo == null || protocolo === '   ';
      assert.deepEqual(c, { ...capa, protocolo: faltou ? 'Data do protocolo a confirmar' : protocolo });
      assert.deepEqual(lerJson(join(dir, 'dados-base.json')).capa.protocolo, protocolo);
      assert.equal(r.informes.some(i => i.includes('data do protocolo')), faltou);
    }
    gravar(dir, 'dados-base.json', {});
    await montar(dir);
    assert.equal(lerJson(join(dir, 'dados.json')).capa, undefined);
  });
  test(plugin + ' preserva a tabela do grupo 6 em revisão parcial e não inventa correspondência entre cenários', async t => {
    const { montar } = await modulo(plugin, 'montar-dados');
    const dir = pastaTeste(t);
    writeFileSync(join(dir, 'id-execucao.txt'), 'atual\n');
    const tabela = ['plot','to','ca','tp','pav','afa'].map(icone => ({ icone, situacao:'CONTA_CONFERE', calculo:'Operação ' + icone, texto:'Valor conferido' }));
    async function revisar(linhas, revisao) {
      const grupo = { grupo:6, id_execucao:'atual', itens:[], blocos:{ indices:{ linhas, fonte:'Quadro' } } };
      gravar(dir, 'itens-grupo-06.json', grupo);
      gravar(dir, 'dados-base.json', { indices:{ linhas:revisao, observacao:'Atualização' } });
      const r = await montar(dir);
      const v = lerJson(join(dir,'dados.json')).indices;
      assert.deepEqual(lerJson(join(dir,'itens-grupo-06.json')), grupo);
      assert.equal(v.fonte, 'Quadro');
      assert.equal(v.observacao, 'Atualização');
      return { linhas:v.linhas, informes:r.informes.filter(x => x.includes('dados-base.json') && x.includes('índices')) };
    }
    const r = await revisar(tabela, [{icone:'to',situacao:'PENDENTE'}]);
    assert.deepEqual(r.linhas.map(i=>i.situacao), tabela.map(i=>i.icone==='to'?'PENDENTE':i.situacao));
    assert.equal(r.linhas[1].calculo, 'Operação to');
    assert.ok(r.informes.some(i=>i.includes('parcial')));
    assert.deepEqual((await revisar(tabela.slice(1),[tabela[0]])).linhas.map(i=>i.calculo),tabela.map(i=>i.calculo));
    assert.equal((await revisar(tabela.slice(1),[])).linhas.filter(i=>i.situacao==='CONTA_CONFERE').length,5);
    const vazia = await revisar(tabela, tabela.map(i=>i.icone==='to'?{icone:'to'}:i));
    assert.equal(vazia.linhas[1].calculo, 'Operação to');
    assert.ok(vazia.informes.length);
    const dois = [...tabela, {...tabela[3],calculo:'Outro cenário'}];
    for(const incompleta of [[{icone:'tp',situacao:'PENDENTE'}],tabela,
      dois.map(({icone})=>({icone,situacao:'PENDENTE'}))]) {
      const x = await revisar(dois, incompleta);
      assert.deepEqual(x.linhas.filter(i=>i.icone==='tp').map(i=>i.calculo),['Operação tp','Outro cenário']);
      assert.ok(x.informes.some(i=>i.includes('cenários')));
    }
    const completa = await revisar(dois, dois.map(l=>({...l,situacao:'PENDENTE'})));
    assert.equal(completa.linhas.length,7);
    assert.ok(completa.linhas.every(l=>l.situacao==='PENDENTE'));
    assert.deepEqual(completa.informes, []);
  });
  test(plugin + ' uma sobreposição vazia da capa não apaga as seis linhas do grupo 6 e mantém uma revisão explícita', async t => {
    const { montar } = await modulo(plugin, 'montar-dados');
    const dir = pastaTeste(t);
    writeFileSync(join(dir, 'id-execucao.txt'), 'atual\n');
    const linhas = ['plot', 'to', 'ca', 'tp', 'pav', 'afa'].map(icone => ({ icone, situacao: 'CONTA_CONFERE', texto: 'Valor verificado' }));
    const original = { grupo: 6, id_execucao: 'atual', itens: [item('A', 10, 'ATENDE')], blocos: { indices: { linhas, fonte: 'Prancha' } } };
    gravar(dir, 'itens-grupo-06.json', original);
    for (const indices of [null, [], {linhas: []}, {linhas: null}, {linhas: {}}, {linhas: [null, {}], observacao: 'Conferir'}]) {
      gravar(dir, 'dados-base.json', { indices });
      const r = await montar(dir);
      const volta = lerJson(join(dir, 'dados.json')).indices;
      assert.deepEqual(volta.linhas.map(l => [l.icone, l.situacao]), linhas.map(l => [l.icone, l.situacao]));
      assert.equal(volta.observacao, indices?.observacao);
      assert.ok(r.informes.some(i => i.includes('dados-base.json') && i.includes('índices')));
    }
    for (const revisao of [{observacao:'Revisada'}, {linhas:linhas.map(l=>({...l,situacao:'PENDENTE'}))}]) {
      gravar(dir, 'dados-base.json', { indices: revisao });
      const r = await montar(dir);
      assert.deepEqual(lerJson(join(dir,'dados.json')).indices.linhas.map(l=>l.situacao), (revisao.linhas??linhas).map(l=>l.situacao));
      assert.ok(!r.informes.some(i => i.includes('dados-base.json') && i.includes('índices')));
    }
    assert.deepEqual(lerJson(join(dir, 'itens-grupo-06.json')), original);
  });
  test(plugin + ' preserva o quadro do grupo 8 que veio fora de blocos na mesma execução', async t => {
    const { montar } = await modulo(plugin, 'montar-dados');
    const dir = pastaTeste(t);
    writeFileSync(join(dir, 'id-execucao.txt'), 'atual\n');
    const iluminacao = { fonte: 'Folhas de teste', ambientes: Array.from({ length: 13 }, (_, i) => ({ nome: 'Ambiente ' + (i + 1) })) };
    const original = { grupo: 8, id_execucao: 'atual', itens: [item('A', 12, 'ATENDE')], iluminacao };
    gravar(dir, 'itens-grupo-08.json', original);
    const r = await montar(dir);
    assert.deepEqual(lerJson(join(dir, 'dados.json')).iluminacao, iluminacao);
    assert.deepEqual(lerJson(join(dir, 'itens-grupo-08.json')), original);
    assert.ok(r.informes.some(i => i.includes('blocos.iluminacao')));
    gravar(dir, 'dados-base.json', { iluminacao: { fonte: 'Conferida pelo coordenador' } });
    await montar(dir);
    assert.deepEqual(lerJson(join(dir, 'dados.json')).iluminacao, { ...iluminacao, fonte: 'Conferida pelo coordenador' });
  });
  test(plugin + ' não inventa quadros nem reaproveita blocos de outra origem ou substitui a tabela já entregue', async t => {
    const { montar } = await modulo(plugin, 'montar-dados');
    const dir = pastaTeste(t);
    writeFileSync(join(dir, 'id-execucao.txt'), 'atual\n');
    const iluminacao = { fonte: 'Prancha', ambientes: [{ nome: 'Sala' }] };
    const base = { grupo: 8, id_execucao: 'atual', itens: [], iluminacao };
    for (const parcial of [{ id_execucao: 'antiga' }, { id_execucao: null }, { grupo: 6 }, { iluminacao: { ambientes: [] } },
      { iluminacao: {} }, { iluminacao: { fonte: 'Prancha', ambientes: [] } }]) {
      gravar(dir, 'itens-grupo-08.json', { ...base, ...parcial });
      await montar(dir);
      assert.equal(lerJson(join(dir, 'dados.json')).iluminacao, undefined);
    }
    const canonica = { fonte: 'Revisão', ambientes: [{ nome: 'Sala 2' }] };
    gravar(dir, 'itens-grupo-08.json', { ...base, blocos: { iluminacao: canonica, constructor: {} } });
    const r = await montar(dir);
    assert.deepEqual(lerJson(join(dir, 'dados.json')).iluminacao, canonica);
    assert.ok(r.informes.some(i => i.includes('blocos.iluminacao')));
  });
  test(plugin + ' identifica a conferência sem atestar a auditoria e preserva a retomada da mesma execução', async t => {
    const { montar } = await modulo(plugin, 'montar-dados');
    const dir = pastaTeste(t);
    writeFileSync(join(dir, 'id-execucao.txt'), 'atual\n');
    gravar(dir, 'itens-grupo-06.json', { grupo: 6, id_execucao: 'atual', itens: [item('A', 9, 'ATENDE')] });
    const caminho = join(dir, 'conferencia.json');
    await montar(dir);
    const conf = lerJson(caminho);
    assert.equal(conf.id_execucao, 'atual');
    assert.equal(conf.itens[0].auditado, false);
    assert.equal(conf.auditoria, undefined);
    assert.equal(conf.revisao_integral, undefined);
    delete conf.id_execucao;
    conf.auditoria = { id_execucao: 'atual', situacao: 'reaberta' };
    conf.itens[0].auditado = true;
    gravar(dir, 'conferencia.json', conf);
    await montar(dir);
    assert.deepEqual(lerJson(caminho), { ...conf, id_execucao: 'atual' });
  });

  test(plugin + ' isola conferências de outra execução, inclusive sem identificador na raiz', async t => {
    const { montar } = await modulo(plugin, 'montar-dados');
    const dir = pastaTeste(t);
    writeFileSync(join(dir, 'id-execucao.txt'), 'atual');
    gravar(dir, 'itens-grupo-06.json', { grupo: 6, id_execucao: 'atual', itens: [item('A', 9, 'ATENDE')] });
    const caminho = join(dir, 'conferencia.json');
    const anteriores = [];
    for (const controle of [{ id_execucao: 'outra' }, { auditoria: { id_execucao: 'outra' } },
      { id_execucao: 'atual', grupos: [{ id_execucao: 'outra' }] }]) {
      const antigo = JSON.stringify({ ...controle, itens: [{ id: 'A', auditado: true, evidencia: 'Antiga' }] }, null, 2);
      writeFileSync(caminho, antigo);
      anteriores.push(antigo);
      const r = await montar(dir);
      const conf = lerJson(caminho);
      assert.ok(r.informes.some(m => m.includes('outra execução')));
      assert.equal(conf.id_execucao, 'atual');
      assert.equal(conf.auditoria, undefined);
      assert.equal(conf.grupos, undefined);
      assert.equal(conf.itens[0].auditado, false);
      assert.equal(conf.itens[0].evidencia, 'Prancha 1');
    }
    await montar(dir);
    const preservadas = readdirSync(dir).filter(n => n.startsWith('conferencia.json.outra-execucao-'));
    assert.deepEqual(preservadas.map(n => readFileSync(join(dir, n), 'utf8')).sort(), anteriores.sort());
  });
}

test('montagem manual não inventa identificador de execução', async t => {
  const dir = pastaTeste(t);
  await montar(dir);
  assert.equal(lerJson(join(dir, 'conferencia.json')).id_execucao, undefined);
});

// Pasta de execução de ensaio: grupos 6, 7 e 15 com itens; grupo-06/07.json com lacunas; sem dados-base.json.
function pasta({ consolidar = false, intruso = false } = {}) {
  const dir = mkdtempSync(join(tmpdir(), 'montar-dados-'));
  writeFileSync(join(dir, 'id-execucao.txt'), 'exec-1');
  gravar(dir, 'itens-grupo-06.json', { grupo: 6, id_execucao: 'exec-1', itens: [
    item('A', 9, 'ATENDE', { prioridade: 2 }),
    item('C', 9, 'NAO_ATENDE', { prioridade: 2, verificacao: 'Ver também [[OF-AFAST]].' }),
    ...(intruso ? [item('OF-AFAST', 9, 'NAO_COMPROVADO')] : []),
  ] });
  gravar(dir, 'itens-grupo-07.json', { grupo: 7, id_execucao: 'exec-1', itens: [
    item('B', 10, 'NAO_ATENDE', { prioridade: 1 }),
    item('D', 10, 'ATENDE', { prioridade: 1 }),
    item('OF-AFAST', 10, 'NAO_ATENDE', { prioridade: 1 }),
    item('E', 11, 'NAO_COMPROVADO'),
  ] });
  gravar(dir, 'itens-grupo-15.json', { grupo: 15, id_execucao: 'exec-1', itens: consolidar ? [item('B', 10, 'NAO_ATENDE', { prioridade: 2, titulo: 'B reunido' })] : [],
    ...(consolidar ? { consolidar: [{ manter: 'B', incorporar: ['C'], motivo: 'mesmo assunto' }] } : {}) });
  gravar(dir, 'grupo-06.json', { id: 6, id_execucao: 'exec-1', auditoria: 'conferida', secoes: [
    { numero: 8, estado: 'ANALISADO', evidencia: 'x', lacunas: ['Escala gráfica ausente'] },
    { numero: 9, estado: 'ANALISADO', evidencia: 'x', lacunas: ['Padrão de energia'] }] });
  gravar(dir, 'grupo-07.json', { id: 7, id_execucao: 'exec-1', auditoria: 'conferida', secoes: [
    { numero: 10, estado: 'ANALISADO', evidencia: 'x', lacunas: ['escala grafica  ausente'] },
    { numero: 11, estado: 'ANALISADO', evidencia: 'x' }] });
  gravar(dir, 'grupo-03.json', { id: 3, id_execucao: 'outra', secoes: [{ numero: 4, estado: 'ANALISADO', evidencia: 'x', lacunas: ['De outra execução'] }] });
  return dir;
}

test('ordem_por_prioridade', async () => {
  const dir = pasta();
  await montar(dir);
  const ids = lerJson(join(dir, 'dados.json')).itens.map(i => i.id);
  // ATENDE primeiro (D p1 antes de A p2); depois pendências: prioridade 1 (B, OF-AFAST por seção/ordem), depois p2 (C, E).
  assert.deepEqual(ids, ['D', 'A', 'B', 'OF-AFAST', 'C', 'E']);
});

test('campo_nao_publicado', async () => {
  const dir = pasta();
  await montar(dir);
  for (const i of lerJson(join(dir, 'dados.json')).itens) assert.ok(!('prioridade' in i), i.id);
});

test('prioridades_json', async () => {
  const dir = pasta();
  const r = await montar(dir);
  const p = lerJson(join(dir, 'prioridades.json'));
  assert.deepEqual(p, { D: 1, A: 2, B: 1, 'OF-AFAST': 1, C: 2, E: 2 });
  assert.deepEqual(r.prioridades, { 1: 3, 2: 3 });
});

test('nao_dono_renomeado', async () => {
  const dir = pasta({ intruso: true });
  const r = await montar(dir);
  const itens = lerJson(join(dir, 'dados.json')).itens;
  const dono = itens.find(i => i.id === 'OF-AFAST');
  assert.ok(dono && dono.titulo === 'Título OF-AFAST' && dono.situacao === 'NAO_ATENDE', 'o item do dono (grupo 7) fica com o id');
  assert.ok(itens.some(i => i.id === 'OF-AFAST-G06'), 'intruso renomeado');
  assert.ok(r.informes.some(m => /repetido/u.test(m)));
});

test('referencia_resolve_para_dono', async () => {
  const dir = pasta();
  await montar(dir);
  const itens = lerJson(join(dir, 'dados.json')).itens;
  const n = String(itens.findIndex(i => i.id === 'OF-AFAST') + 1).padStart(2, '0');
  assert.equal(itens.find(i => i.id === 'C').verificacao, `Ver também item ${n}.`);
});

test('mais de uma repetição conserva um ID distinto para cada achado e prioridade', async () => {
  const dir = pasta({ intruso: true });
  const caminho = join(dir, 'itens-grupo-06.json');
  const grupo = lerJson(caminho);
  grupo.itens.push(item('OF-AFAST', 9, 'ATENDE'), item('OF-AFAST', 9, 'NAO_COMPROVADO', { prioridade: 1 }));
  gravar(dir, 'itens-grupo-06.json', grupo);
  await montar(dir);
  const itens = lerJson(join(dir, 'dados.json')).itens;
  assert.equal(new Set(itens.map(i => i.id)).size, itens.length);
  assert.equal(Object.keys(lerJson(join(dir, 'prioridades.json'))).length, itens.length);
  assert.equal(itens.find(i => i.id === 'OF-AFAST').situacao, 'NAO_ATENDE');
});

test('prioridades_apos_consolidacao', async () => {
  const dir = pasta({ consolidar: true });
  await montar(dir);
  const p = lerJson(join(dir, 'prioridades.json'));
  assert.ok(!('C' in p), 'incorporado não aparece');
  assert.equal(p.B, 2, 'prioridade do registro mesclado pelo grupo 15');
  assert.equal(lerJson(join(dir, 'dados.json')).itens.find(i => i.id === 'B').titulo, 'B reunido');
});

test('lacunas_agrega_sem_duplicatas', async () => {
  const dir = pasta();
  const r = await montar(dir, { soLacunas: true });
  assert.deepEqual(r.grupos_lidos, [6, 7]);
  assert.equal(r.lacunas.length, 2);
  const escala = r.lacunas.find(l => /escala/iu.test(l.texto));
  assert.equal(escala.texto, 'Escala gráfica ausente');
  assert.deepEqual(escala.grupos, [6, 7]);
  assert.deepEqual(escala.secoes, [8, 10]);
  assert.deepEqual(r.lacunas.find(l => /energia/iu.test(l.texto)).grupos, [6]);
});

test('lacunas_nao_grava', async () => {
  const dir = pasta();
  await montar(dir, { soLacunas: true });
  assert.ok(!existsSync(join(dir, 'dados.json')));
  assert.ok(!existsSync(join(dir, 'prioridades.json')));
});
