import test from 'node:test';
import assert from 'node:assert/strict';
import { createHash } from 'node:crypto';
import { join } from 'node:path';
import { readFileSync } from 'node:fs';
import { modulo, provedores, gravar, pastaTeste, cli } from './lacunas-apoio.mjs';
import { AG, lerJson } from './kit.mjs';

const id_execucao = 'ensaio-de-apresentacao';
const sha = dados => createHash('sha256').update(dados).digest('hex');
const lista = n => Array.from({length:n},(_,i)=>i+1);
const base = 'marcos.json';
const nome = 'conferir-lote';
const { conferirLote } = await modulo('analise-chatgpt',nome);

function cenario(t, frase='O quadro da prancha indica altura de 2,80 m e topo da laje.') {
  const pasta = pastaTeste(t);
  const salvar = (k,v) => gravar(join(pasta,k),v);
  const prova = numero => ({numero,estado:'ANALISADO',evidencia:'Conferida a seção '+numero});
  const dados = {itens:lista(33).map(i=>({id:'ITEM-'+i,titulo:'Altura da edificação',
    verificacao:frase,providencia:'Apresentar o desenho completo.',situacao:'ATENDE',
    referencia:'Folha de projeto 03',base_legal:'Lei de uso do solo',conferir:'Planta de referência'}))};
  const grupos = lerJson(join(AG,'references/grupos.json')).map(({id,secoes})=>({
    id,id_execucao,secoes:secoes.map(prova),auditoria:'conferida',
    achados:id===1?dados.itens.map(({id})=>({id,secao:1,fonte:{arquivo:'Peça de projeto.pdf',pagina:1,recorte:'Imagem base.png'},
      fato:'Fato do projeto',criterio:'Critério de altura',evidencia:'Cota do desenho'})):[]
  }));
  const perfil = {modelo:'modelo',esforco:'alto',sessao:'ensaio',fonte:'diario',situacao:'confirmado'};
  const situacao='concluida';
  const selo = {id_execucao,situacao,dados_sha256:sha(JSON.stringify(dados))};
  const a = {id_execucao,situacao,sessao_agente:'ensaio',itens:dados.itens.map(({id})=>({
    id,auditado:true,original_reaberto:true,evidencia:'Leitura da folha '+id,recorte:'Cota da laje'})),
    revisao_integral:{...selo},section_audit:lista(28).map(prova),controles_28:lista(8).map(prova)};
  const c = {id_execucao,grupos,consolidacao:lista(8).map(prova),revisao_integral:{...selo},
    itens:a.itens.map(i=>({...i,grupo:1,secao:1})),auditoria:{id_execucao,situacao,modelo:perfil.modelo,
      esforco:perfil.esforco,sessao_agente:perfil.sessao,perfil_efetivo:perfil}};
  const m = {id_execucao,grupos};
  const gravarTudo = () => {
    salvar('id-execucao.txt',id_execucao); salvar('dados.json',dados); salvar('conferencia.json',c);
    salvar('matriz-evidencias.json',m); salvar('auditoria-final.json',a);
  };
  const conferir = (extras={})=>conferirLote(pasta,{base,marcos:true,...extras});
  gravarTudo();
  const antes=conferir({base:undefined,ids:['ITEM-1']});
  assert.equal(antes.ok,true);
  salvar(base,antes.marcos);
  return {pasta,dados,a,c,m,antes,conferir,gravarTudo,salvar,item:dados.itens[0]};
}

test('a ordem de chaves de um objeto de prova não altera o mérito nem a proteção dos demais campos',t=>{
  const {a,conferir,item,gravarTudo,salvar}=cenario(t);
  a.itens[0].fonte={pagina:3,arquivo:'A',regioes:['1','2']};
  gravarTudo();salvar(base,conferir({base:undefined}).marcos);
  item.verificacao=item.verificacao.replace(' ','  ');
  a.itens[0].fonte={regioes:['1','2'],arquivo:'A',pagina:3};
  a.itens[0]=Object.fromEntries(Object.entries(a.itens[0]).reverse());gravarTudo();
  assert.deepEqual(conferir().versao.somente_forma,['ITEM-1']);
  a.itens[0].fonte.regioes.reverse();gravarTudo();
  assert.deepEqual(conferir().pendencias,['ITEM-1']);
  a.itens[0].fonte.regioes.reverse();a.itens[0].fonte.pagina=2;gravarTudo();
  assert.deepEqual(conferir().pendencias,['ITEM-1']);
});
test('base anterior com provas sem indicador preserva o modo de ordem original',t=>{
  const {a,conferir,gravarTudo,salvar,antes}=cenario(t);
  assert.equal(antes.marcos.provas_ordenadas,true);
  const baseLegada={...antes.marcos};
  delete baseLegada.provas_ordenadas;
  salvar(base,baseLegada);
  const legado=conferir().marcos;
  assert.equal(legado.provas_ordenadas,undefined);
  salvar(base,legado);
  assert.deepEqual(conferir().pendencias,[]);
  a.itens[0]=Object.fromEntries(Object.entries(a.itens[0]).reverse());gravarTudo();
  const r=conferir();
  assert.deepEqual(r.versao.provas_alteradas,['ITEM-1']);
  assert.deepEqual(r.pendencias,['ITEM-1']);
});
test('o espaço de redação preserva 33 provas e os três provedores exigem o fechamento dos novos bytes',t=>{
  const {pasta,item,gravarTudo,antes,conferir,a,c} = cenario(t);
  item.verificacao=item.verificacao.replace('O quadro','O  quadro');
  gravarTudo();
  const novoHash=sha(readFileSync(join(pasta,'dados.json')));
  for(const p of provedores){
    const r=cli('analise-'+p,nome,['--base',base,'--marcos','--id','ITEM-1'],pasta);
    assert.equal(r.com_prova,33);
    assert.deepEqual(r.versao.alterados,[]);
    assert.deepEqual(r.versao.somente_forma,['ITEM-1']);
    assert.equal(r.versao.mudou,true);
    assert.deepEqual(r.lotes,[]);
    assert.equal(r.ok,false);assert.equal(r.pronto_para_gerar,false);
    assert.equal(r.proxima_acao,'fechar_versao');
    assert.equal(r.somente_fechamento,true);
    assert.equal(r.revisao.selo_atual,false);
    assert.equal(r.versao.dados_sha256,novoHash);
    assert.equal(r.marcos.dados_sha256,novoHash);
    assert.notEqual(novoHash,antes.marcos.dados_sha256);
    assert.notEqual(r.marcos.itens['ITEM-1'],antes.marcos.itens['ITEM-1']);
    assert.equal(r.marcos.itens_forma['ITEM-1'],antes.marcos.itens_forma['ITEM-1']);
    assert.notEqual(r.referencia_lote.referencia_sha256,antes.referencia_lote.referencia_sha256);
    assert.equal(r.itens[0].verificacao,item.verificacao);
    assert.deepEqual(r.referencia_lote,conferir({base:undefined,ids:['ITEM-1']}).referencia_lote);
    assert.doesNotMatch(JSON.stringify(r.marcos),/quadro|altura|Leitura|folha/iu);
  }
  a.revisao_integral.dados_sha256=novoHash;gravarTudo();
  assert.equal(conferir().ok,false);
  c.revisao_integral.dados_sha256=novoHash;gravarTudo();
  assert.equal(conferir().ok,true);
});

test('apenas prosa, mesma palavra e acentos canonicamente equivalentes em três campos',t=>{
  const {item,gravarTudo,conferir}=cenario(t,'A  edificação possui cobertura.');
  item.verificacao='A edificação possui cobertura.'.normalize('NFD');
  item.titulo='Altura  da edificação';
  item.providencia='Apresentar o   desenho completo.';
  gravarTudo();
  const r=conferir();
  assert.deepEqual(r.versao.somente_forma,['ITEM-1']);
  assert.equal(r.com_prova,33);
  assert.equal(r.ok,false);
});

test('proteção da negação, número, unidade e referência com acentos decompostos',t=>{
  const {dados,gravarTudo,conferir,salvar}=cenario(t);
  const casos=['Verificar  não','A parede  não','A  parede não','A  medida três.',
    'Texto  medido milímetros', 'Nota  de ausência','Referência planta  baixa','Evidência planta  baixa'];
  for(const [i,frase] of casos.entries())dados.itens[i].verificacao=frase.normalize('NFD');
  gravarTudo();salvar(base,conferir({base:undefined}).marcos);
  for(const [i,frase] of casos.entries())dados.itens[i].verificacao=frase.normalize('NFD').replace('  ',' ');
  gravarTudo();
  const r=conferir();
  assert.deepEqual(r.versao.somente_forma,[]);
  assert.deepEqual(r.pendencias,dados.itens.slice(0,casos.length).map(i=>i.id));
});
test('espaço em medida, referência, unidade, identificação, negação e estrutura não é apresentação',t=>{
  const casos=[
    ['2,80 m','2,80  m'],['1 200','1  200'],['dois metros','dois  metros'],['metros quadrados','metros  quadrados'],
    ['OF ALTURA','OF  ALTURA'],['ABNT NBR 1','ABNT  NBR 1'],['art. 12','art.  12'],['§ 2','§  2'],
    ['folha A','folha  A'],['prancha baixa.pdf','prancha  baixa.pdf'],['Lei municipal','Lei  municipal'],
    ['Fonte: planta baixa','Fonte: planta  baixa'],['[[item de referência]]','[[item  de referência]]'],
    ['“Texto do desenho”','“Texto  do desenho”'],['sem recuo','sem  recuo'],['não atende','não  atende'],
    ['A parede','A\tparede'],['A parede','A\nparede'],['A parede','A\u00A0parede'],['A parede','A \u200Bparede'],
    ['A parede',' A parede'],['A parede','A parede '],['A parede','Aparede'],['A parede','A PAREDE'],
    ['2,80 m','2,90 m'],['2,80 m','2,80 cm'],['cota +3','cota -3'],['do topo','da base'],['A planta','Não. A planta'],
    ['verificação','verificacao'],['KB','KB'],['m²','m2'],['o vão','o vão.'],['vão de 2','vão de ２']
  ];
  const {dados,gravarTudo,conferir,salvar}=cenario(t);
  dados.itens.forEach((v,i)=>v.verificacao=casos[i][0]);
  gravarTudo();salvar(base,conferir({base:undefined}).marcos);
  dados.itens.forEach((v,i)=>v.verificacao=casos[i][1]);
  gravarTudo();
  const r=conferir();
  assert.deepEqual(r.versao.somente_forma,[]);
  assert.deepEqual(r.versao.alterados,dados.itens.map(i=>i.id));
  assert.equal(r.com_prova,0);
  assert.deepEqual(r.lotes.map(l=>l.length),[15,15,3]);
});

test('não encobre mudanças simultâneas em fundamento, prova, fonte, recorte, prioridade, situação ou vínculo',t=>{
  const {dados,a,c,m,gravarTudo,conferir,salvar}=cenario(t);
  const alteracoes=[
    i=>dados.itens[i].base_legal='Lei  de uso do solo',
    i=>dados.itens[i].referencia='Folha  de projeto 03',
    i=>dados.itens[i].conferir='Planta  de referência',
    i=>dados.itens[i].situacao='NAO_ATENDE',
    i=>dados.itens[i].extra={texto:'Correção formal'},
    i=>c.itens[i].recorte='Cota  da laje',
    i=>m.grupos[0].achados[i].fonte.arquivo='Peça  de projeto.pdf',
    i=>m.grupos[0].achados[i].evidencia='Cota  do desenho',
    i=>a.itens[i].evidencia='Outro desenho',
    i=>a.itens[i].recorte='Cota  da laje',
    i=>salvar('prioridades.json',{[dados.itens[i].id]:1}),
    i=>c.itens[i].grupo=2,
    i=>dados.itens[i].verificacao=dados.itens[i].verificacao.replace('topo','base'),
  ];
  for(const item of dados.itens.slice(0,alteracoes.length+1))item.verificacao=item.verificacao.replace(' ','  ');
  alteracoes.forEach((fn,i)=>fn(i));gravarTudo();
  const r=conferir();
  assert.deepEqual(r.pendencias,dados.itens.slice(0,alteracoes.length).map(v=>v.id));
  assert.deepEqual(r.versao.provas_alteradas,['ITEM-9','ITEM-10']);
  assert.deepEqual(r.versao.somente_forma,['ITEM-'+(alteracoes.length+1)]);
  assert.equal(r.com_prova,33-alteracoes.length);
  assert.equal(r.ok,false);
});

test('uma mudança visual não suprime objeção, prova ausente, seção reaberta ou bloqueio de origem',t=>{
  const {a,m,item,conferir,gravarTudo}=cenario(t);
  item.verificacao=item.verificacao.replace(' ','  ');
  a.situacao='reaberta';a.reabrir={itens:['ITEM-1'],secoes:[1]};
  m.auditoria_reaberta={...a.reabrir,grupos:[1],em:'2026-01-01T00:00:00Z'};
  a.itens[1].auditado=false;
  a.objecoes_registradas=[{id:'ITEM-1',texto:'Rever a cota.'}];
  gravarTudo();
  const r=conferir();
  assert.equal(r.ok,false);assert.deepEqual(r.reavaliar,['ITEM-1']);
  assert.deepEqual(r.trabalho,['ITEM-2']);assert.deepEqual(r.secoes_reabertas,[1]);
  a.id_execucao='outra';gravarTudo();assert.equal(conferir().com_prova,0);
});

test('marcos anteriores sem campos adicionais continuam legíveis, inclusive no invólucro antigo',t=>{
  const {antes,conferir,salvar,item,gravarTudo}=cenario(t);
  const {id_execucao,dados_sha256,itens,blocos,ordem}=antes.marcos;
  salvar(base,{marcos:{id_execucao,dados_sha256,itens,blocos,ordem}});
  assert.equal(conferir().ok,true);
  item.verificacao=item.verificacao.replace(' ','  ');gravarTudo();
  assert.equal(conferir().com_prova,33);
  assert.equal(conferir().ok,false);
  item.verificacao+=' Nova redação.';gravarTudo();
  assert.deepEqual(conferir().pendencias,['ITEM-1']);
});

test('tabelas, transcrições, endereços de arquivo e termos de unidade mantêm sua estrutura',t=>{
  const {dados,conferir,gravarTudo,salvar}=cenario(t);
  const casos=['O quadro | Situação','A planta\tMedida','A planta\n|--|','A parede\n   Próxima coluna',
    'quilogramas por metro','metros cúbicos','área de vinte metros', 'ver Anexo: planta baixa',
    'ID: terreno urbano','Documento: projeto aprovado','Planta de referência.pdf',
    'conforme artigo quinto da norma','memorial descritivo.pdf','artigo sobre as dimensões'];
  dados.itens.forEach((v,i)=>v.verificacao=casos[i]??'Texto de teste');
  gravarTudo();salvar(base,conferir({base:undefined}).marcos);
  for(const [i,s] of casos.entries()){
    const pos=s.indexOf(' ');
    dados.itens[i].verificacao=s.slice(0,pos)+'  '+s.slice(pos+1);
  }
  gravarTudo();
  assert.deepEqual(conferir().pendencias,dados.itens.slice(0,casos.length).map(v=>v.id));
});

test('não basta copiar o selo antigo ou apagar uma das assinaturas de apresentação',t=>{
  const {a,antes,item,conferir,gravarTudo,salvar}=cenario(t);
  const {itens_forma,provas,...legado}=antes.marcos;
  salvar(base,{...legado,itens_forma});assert.throws(()=>conferir(),/incompletos/);
  salvar(base,{...legado,provas});assert.throws(()=>conferir(),/incompletos/);
  salvar(base,{...legado,itens_forma:{...itens_forma,'ITEM-1':'falso'},provas});
  assert.throws(()=>conferir(),/incompletos/);
  salvar(base,legado);
  item.verificacao=item.verificacao.replace(' ','  ');
  a.itens[0].recorte='Outra imagem';gravarTudo();
  assert.deepEqual(conferir().pendencias,['ITEM-1']);
  a.itens[0].recorte='Cota da laje';a.revisao_integral.id_execucao='outra';gravarTudo();
  assert.deepEqual(conferir().pendencias,['ITEM-1']);
});

test('o marco antigo com espaços duplicados não reabre item intacto nem infere a versão anterior',t=>{
  const {antes,item,conferir,gravarTudo,salvar}=cenario(t,'O  quadro demonstra o limite.');
  const {itens_forma,provas,...legado}=antes.marcos;
  salvar(base,legado);assert.equal(conferir().ok,true);
  item.verificacao='O quadro demonstra o limite.';gravarTudo();
  assert.deepEqual(conferir().pendencias,['ITEM-1']);
  salvar(base,antes.marcos);
  assert.deepEqual(conferir().versao.somente_forma,['ITEM-1']);
});
