import test from 'node:test';
import assert from 'node:assert/strict';
import { createHash } from 'node:crypto';
import { join } from 'node:path';
import { readFileSync, readdirSync, statSync } from 'node:fs';
import { cli, gravar, pastaTeste, provedores, script } from './lacunas-apoio.mjs';
import { AG, lerJson } from './kit.mjs';

const serie = n => Array.from({length:n},(_,i)=>i+1);
const id = 'ensaio-ficticio';
const hash = v => createHash('sha256').update(v).digest('hex');
const nome = 'conferir-lote';
function vincularProva(r,p) {
  return hash(['pmvni.prova.v1',r.referencia_sha256,p.id,p.auditado?'1':'0',p.original_reaberto?'1':'0',
    hash(p.evidencia),hash(p.recorte)].join('\n'));
}
function vincularGrupos(c) {
  for(const g of c.grupos)Object.assign(g,{modelo:'m',esforco:'alto',perfil_efetivo:{
    modelo:'m',esforco:'alto',situacao:'confirmado',sessao:'Sessao-'+g.id,fonte:'registro'}});
}
test('comprovante completo atual não recebe a pendência de um lote parcial residual de outra versão',t=>{
  const {a,dados,ler,gravarTudo}=amostra(t,2);
  const p=a.itens[0];
  p.recorte='Folha 1';
  const anterior=ler(['--id','I1']).referencia_lote;
  p.lote_parcial={...anterior,prova_sha256:vincularProva(anterior,p)};
  dados.itens[0].verificacao='Leitura revista';
  p.evidencia='Outro trecho da fonte';
  gravarTudo();
  const atual=ler(['--id','I1']).referencia_lote;
  a.lotes=[{...atual,provas_sha256:{I1:vincularProva(atual,p)}}];
  gravarTudo();
  assert.deepEqual(ler().pendencias,[]);
  p.evidencia='Registro I1';gravarTudo();
  assert.deepEqual(ler().pendencias,['I1']);
  p.evidencia='Outro trecho da fonte';
  p.lote_parcial={...atual,prova_sha256:hash('incompatível')};gravarTudo();
  assert.deepEqual(ler().pendencias,['I1']);
});
for(const modo of ['reabertura','prioridade'])test('resíduo de parcial com mesmos bytes antes da '+modo,t=>{
  const {a,matriz,ler,gravarTudo,salvar}=amostra(t,2);
  const p=a.itens[0];
  p.recorte='Folha 1';gravarTudo();
  const {marcos,referencia_lote:anterior}=ler(['--id','I1','--marcos']);
  p.lote_parcial={...anterior,prova_sha256:vincularProva(anterior,p)};
  const opcoes=modo==='prioridade'?['--base','base.json']:[];
  if(modo==='prioridade'){
    salvar('base.json',marcos);salvar('prioridades.json',{I1:2});
  }else matriz.auditoria_reaberta={em:'depois',secoes:[],itens:['I1']};
  p.evidencia='Nova leitura';gravarTudo();
  const atual=ler([...opcoes,'--id','I1']).referencia_lote;
  assert.equal(anterior.dados_sha256,atual.dados_sha256);
  assert.notEqual(anterior.referencia_sha256,atual.referencia_sha256);
  a.lotes=[{...atual,provas_sha256:{I1:vincularProva(atual,p)}}];gravarTudo();
  assert.deepEqual(ler(opcoes).pendencias,[]);
  p.lote_parcial.referencia_sha256=hash('outra referência sem origem');
  gravarTudo();assert.deepEqual(ler(opcoes).pendencias,['I1']);
});
for(const comBase of [false,true])test('parcial sem origem comprovada diante de lote atual, base atualizada '+comBase,t=>{
  const {a,ler,gravarTudo,salvar}=amostra(t,2);
  const p=a.itens[0];
  p.recorte='Folha 1';gravarTudo();
  salvar('prioridades.json',{I1:2});
  const anterior=ler(['--id','I1']).referencia_lote;
  p.lote_parcial={...anterior,prova_sha256:vincularProva(anterior,p)};
  salvar('prioridades.json',{I1:1});gravarTudo();
  const {referencia_lote:atual,marcos}=ler(['--id','I1','--marcos']);
  assert.equal(anterior.dados_sha256,atual.dados_sha256);
  assert.notEqual(anterior.referencia_sha256,atual.referencia_sha256);
  if(comBase)salvar('base.json',marcos);
  const opcoes=comBase?['--base','base.json']:[];
  for(const evidencia of [p.evidencia,'Nova prova']){
    p.evidencia=evidencia;
    a.lotes=[{...atual,provas_sha256:{I1:vincularProva(atual,p)}}];gravarTudo();
    const r=ler(opcoes);
    assert.deepEqual(r.provas_divergentes,['I1']);
    assert.deepEqual(r.pendencias,['I1']);
    assert.equal(r.com_prova,1);
    assert.equal(r.pronto_para_gerar,false);
  }
  delete p.lote_parcial;gravarTudo();
  assert.deepEqual(ler(opcoes).pendencias,[]);
});
test('o monitor recebe a referência exata até de seções reconferidas sem itens reabertos',t=>{
  const {a,matriz,ler,gravarTudo}=amostra(t,2);
  matriz.auditoria_reaberta={em:'ficticio',secoes:[2,28],itens:[]};
  gravarTudo();
  const esperado=ler().referencia_reabertura;
  assert.deepEqual(ler(['--marcos']).marcos.secoes_reabertura,esperado);
  a.secoes_reconferidas=esperado;gravarTudo();
  const atual=ler(['--marcos']);
  assert.deepEqual(atual.marcos.secoes_reabertura,esperado);
  assert.equal(atual.referencia_reabertura,undefined);
  a.controles_28[0].evidencia='Outra cota';gravarTudo();
  const mudou=ler(['--marcos']);
  assert.deepEqual(mudou.secoes_reabertas,[28]);
  assert.equal(mudou.marcos.secoes_reabertura[2],esperado[2]);
  assert.notEqual(mudou.marcos.secoes_reabertura[28],esperado[28]);
});
test('parecer 3b · comprovante individual não serve para uma prova alterada depois do lote',t=>{
  const {a,c,ler,gravarTudo}=amostra(t,3);
  const ref=ler(['--id','I1','--id','I2']).referencia_lote;
  for(const p of a.itens)p.recorte='Peça 1 — recorte '+p.id;
  ref.provas_sha256=Object.fromEntries(a.itens.slice(0,2).map(p=>[p.id,vincularProva(ref,p)]));
  a.lotes=[structuredClone(ref)];gravarTudo();assert.equal(ler().ok,true);
  a.itens[0].evidencia=c.itens[0].evidencia='Alteração após o lote';gravarTudo();
  assert.deepEqual(ler().pendencias,['I1']);
  ref.provas_sha256.I1=vincularProva(ref,a.itens[0]);a.lotes.push(ref);
  gravarTudo();assert.equal(ler().ok,true);
  a.itens[1].recorte='Outra área';gravarTudo();assert.deepEqual(ler().pendencias,['I2']);
});
test('fila por seção · só reaproveita prova individual recebida, mesmo quando o lote veio incompleto',t=>{
  const {a,c,ler,gravarTudo,salvar}=amostra(t,2);
  salvar('entrada-editor.json',{leitura_dirigida_ia:true,leitura_por_secao_ia:true});
  const ref=ler(['--id','I1','--id','I2']).referencia_lote;
  assert.equal(Object.keys(ref).length,3);
  a.lotes=[ref];gravarTudo();
  assert.deepEqual(ler().pendencias,['I1','I2']);
  for(const p of a.itens) {
    p.recorte='Planta nº 2 — '+p.id;
    p.original_reaberto=false;
    p.evidencia='Medição '+p.id;
  }
  assert.equal(vincularProva({referencia_sha256:'a'.repeat(64)},a.itens[0]),
    '0c598ddfbbfa7616118c6fd413e326a6e2e1a3dea237c5353c48b68211280497');
  const p=a.itens[0];
  p.lote_parcial={...ref,prova_sha256:vincularProva(ref,p)};
  a.itens[1].auditado=false;gravarTudo();
  assert.deepEqual(ler().pendencias,['I2']);
  assert.deepEqual(ler(['--id','I1','--id','I2']).referencia_lote,ref);
  const outro=ler(['--id','I2']).referencia_lote;
  a.itens[1].auditado=true;
  a.lotes.push({...outro,provas_sha256:{I2:vincularProva(outro,a.itens[1])}});
  c.itens.forEach((i,k)=>i.evidencia=a.itens[k].evidencia);
  vincularGrupos(c);gravarTudo();assert.equal(ler().ok,true);
  p.recorte='Vista diferente';gravarTudo();assert.deepEqual(ler().pendencias,['I1']);
});
test('segunda revisão 1 · a sessão de um grupo não pode sumir quando os perfis são informados',t=>{
  const {c,ler,gravarTudo}=amostra(t,2);
  vincularGrupos(c);
  gravarTudo();assert.equal(ler().ok,true);
  delete c.grupos[3].perfil_efetivo;gravarTudo();
  assert.ok(ler().gerador.includes('perfis_dos_grupos'));
  c.grupos[3]=null;gravarTudo();assert.equal(ler().ok,false);
});
test('segunda revisão 2 · fonte e recorte dos controles integram a prova de reabertura da seção 28',t=>{
  const {a,matriz,gravarTudo,ler}=amostra(t,1);
  matriz.auditoria_reaberta={secoes:[28],itens:[],em:'2026-01-01T12:00:00Z'};
  gravarTudo();a.secoes_reconferidas=ler().referencia_reabertura;gravarTudo();
  for(const k of ['recorte','fonte']){
    a.controles_28[2][k]='Outra folha';gravarTudo();
    assert.deepEqual(ler().secoes,[28]);
    a.secoes_reconferidas=ler().referencia_reabertura;gravarTudo();
    assert.equal(ler().ok,true);
  }
  for(const invalida of [0,29,'1']){
    matriz.auditoria_reaberta.secoes=[28,invalida];gravarTudo();
    assert.ok(ler().impedimentos.includes('reabertura_invalida'));
  }
});
test('segunda revisão 3 · marcos legados distinguem fonte e reabertura sem depender da ordem de chaves',t=>{
  const {a,c,dados,ler,gravarTudo,salvar}=amostra(t,2);
  dados.itens[0].verificacao='A planta indica a altura';
  c.itens[0].recorte={x:2,y:3};a.itens[0].recorte={y:3,x:2};
  a.revisao_integral.dados_sha256=hash(JSON.stringify(dados));gravarTudo();
  const {itens_forma,provas,...base}=ler(['--marcos']).marcos;salvar('base.json',base);
  dados.itens[0].verificacao='A  planta indica a altura';gravarTudo();
  const comparar=()=>ler(['--base','base.json']);
  assert.deepEqual(comparar().versao.somente_forma,['I1']);
  a.itens[0].fonte='Outra';gravarTudo();assert.deepEqual(comparar().pendencias,['I1']);
  delete a.itens[0].fonte;a.itens[0].original_reaberto=false;gravarTudo();
  assert.deepEqual(comparar().pendencias,['I1']);
});
test('segunda revisão 3 · pontuação não descaracteriza palavra protegida',t=>{
  const {dados,salvar,ler,gravarTudo}=amostra(t,1);
  dados.itens[0].verificacao='A planta sem.';gravarTudo();
  salvar('base.json',ler(['--marcos']).marcos);
  dados.itens[0].verificacao='A  planta sem.';gravarTudo();
  assert.deepEqual(ler(['--base','base.json']).pendencias,['I1']);
});
test('segunda revisão 4 · IDs com controle interno não geram referência incompatível com o Editor',t=>{
  const {a,c,dados,p,gravarTudo}=amostra(t,2);
  for(const ruim of ['I\t1','I\n1','I\u20281','I\u00851']){
    dados.itens[0].id=c.itens[0].id=a.itens[0].id=ruim;gravarTudo();
    cli('analise-chatgpt',nome,[],p,{erro:/ID/});
  }
});
test('segunda revisão 5 · uma correção aberta ou sem vínculo não permite fechamento silencioso',t=>{
  const {a,ler,gravarTudo}=amostra(t,2);
  for(const campo of ['correcoes','correcoes_necessarias']){
    a[campo]=[{id:'I1',texto:'Rever a medição'}];gravarTudo();
    assert.equal(ler().ok,false);assert.deepEqual(ler().correcoes_pendentes,['I1']);
    a[campo]=[{id:'fora',texto:'Rever a medição'}];gravarTudo();
    assert.equal(ler().proxima_acao,'corrigir_vinculos');
    a[campo]=[{id:'I1',texto:'  '}];gravarTudo();assert.equal(ler().ok,false);
    a[campo]=[{id:'I1',texto:'Rever a medição',situacao:'resolvida'}];gravarTudo();assert.equal(ler().ok,true);
    a[campo][0].situacao='  Atendida ';gravarTudo();assert.equal(ler().ok,true);
    a[campo][0].situacao=['resolvida'];gravarTudo();assert.equal(ler().ok,false);
    delete a[campo];
  }
});
test('parecer 1 · controle textual não oculta número repetido ou fora da série',t=>{
  const {a,ler,gravarTudo}=amostra(t,2);
  a.controles_28.forEach((v,i)=>{v.id='C'+i;v.numero=1});gravarTudo();
  for(const provedor of provedores) {
    const r=ler([],'analise-'+provedor);
    assert.ok(r.impedimentos.includes('controles'));assert.equal(r.ok,false);
    assert.equal(r.pronto_para_gerar,false);assert.ok(r.controles.includes(8));
  }
  a.controles_28.forEach(v=>delete v.numero);gravarTudo();assert.equal(ler().ok,true);
  a.controles_28[0].numero=3;a.controles_28[2].numero=3;gravarTudo();assert.equal(ler().ok,false);
  a.controles_28[2].numero=9;gravarTudo();assert.equal(ler().ok,false);
  a.controles_28[2].numero=4;gravarTudo();assert.equal(ler().ok,true);
});
test('parecer 2 · lote anterior à rodada ativa não cobre o item depois de passar a pendente',t=>{
  const {a,matriz,ler,gravarTudo}=amostra(t,2);
  a.lotes=[ler(['--id','I1']).referencia_lote];
  a.situacao='pendente';
  matriz.auditoria_reaberta={grupos:[1],secoes:[1],itens:['I1'],em:'2026-01-01T10:00:00.000Z'};gravarTudo();
  const r=ler(['--id','I1']);assert.deepEqual(r.pendencias,['I1']);assert.equal(r.com_prova,1);
  assert.notEqual(r.referencia_lote.referencia_sha256,a.lotes[0].referencia_sha256);
  a.lotes.push(r.referencia_lote);gravarTudo();assert.deepEqual(ler().pendencias,[]);
  // Mesmo texto, duas rodadas recebidas em ordem inversa. A última resposta
  // não pode herdar o comprovante da outra rodada.
  a.itens[0].recorte='cota na planta';
  for(const lote of a.lotes)lote.provas_sha256={I1:vincularProva(lote,a.itens[0])};
  a.lotes.reverse();gravarTudo();assert.deepEqual(ler().pendencias,['I1']);
  a.lotes.reverse();gravarTudo();assert.deepEqual(ler().pendencias,[]);
  matriz.auditoria_reaberta.em='2026-01-01T12:00:00.000Z';gravarTudo();
  assert.deepEqual(ler().pendencias,['I1']);
});
test('parecer 3a · a mesma versão com evidência sincronizada alterada exige nova conferência individual',t=>{
  const {a,c,ler,gravarTudo,salvar}=amostra(t,3);
  salvar('base.json',ler(['--marcos']).marcos);
  a.itens[0].evidencia=c.itens[0].evidencia='Mudança na prova da planta.';gravarTudo();
  const r=ler(['--base','base.json']);
  assert.deepEqual(r.versao.provas_alteradas,['I1']);assert.deepEqual(r.pendencias,['I1']);
  assert.equal(r.ok,false);assert.equal(r.com_prova,2);
});
test('parecer 4 · perda de ID ou vínculo excedente exige reconciliação, incorporação P10 mantém o principal',t=>{
  const {a,c,dados,salvar,ler,gravarTudo}=amostra(t,3);
  salvar('base.json',ler(['--marcos']).marcos);
  dados.itens.pop();a.itens.pop();a.revisao_integral.dados_sha256=hash(JSON.stringify(dados));gravarTudo();
  const base=['--base','base.json'];
  for(const args of [[],base]) {
    const r=ler(args);assert.equal(r.pronto_para_gerar,false);
    assert.equal(r.proxima_acao,'corrigir_vinculos');assert.ok(r.impedimentos.includes('itens_removidos'));
  }
  c.itens.pop();gravarTudo();assert.equal(ler(base).ok,false);
  c.correspondencia_ids={I3:{principal:'I2',motivo:'O fato foi consolidado em I2.'}};gravarTudo();
  assert.equal(ler(base).ok,true);
  c.correspondencia_ids.I3.principal='fora';gravarTudo();assert.equal(ler(base).ok,false);
  c.correspondencia_ids.I3.principal='I3';gravarTudo();assert.equal(ler(base).ok,false);
});
test('parecer 6 · revisão empatada ou ausente não permite prevalência da cópia antiga',t=>{
  const {matriz,c,ler,gravarTudo}=amostra(t,1);
  c.grupos=structuredClone(matriz.grupos);
  const g=matriz.grupos[6],antigo=c.grupos[6];g.auditoria='pendente';gravarTudo();
  assert.deepEqual(ler().grupos,[7]);
  g.revisao_registro=antigo.revisao_registro=2;gravarTudo();assert.deepEqual(ler().grupos,[7]);
  g.auditoria='conferida';g.secoes[0].evidencia='Outra fonte';gravarTudo();assert.deepEqual(ler().grupos,[7]);
  g.revisao_registro=3;gravarTudo();assert.deepEqual(ler().grupos,[]);
  antigo.revisao_registro=3;antigo.secoes=structuredClone(g.secoes).reverse();gravarTudo();assert.equal(ler().ok,true);
});
function amostra(t, n=31) {
  const p=pastaTeste(t), salvar=(k,v)=>gravar(join(p,k),v);
  const itens=serie(n).map(i=>({id:'I'+i,titulo:'Fictício '+i,situacao:'ATENDE',verificacao:'Teor '+i}));
  const dados={itens,conclusao:'Primeira leitura'};
  const dados_sha256=hash(JSON.stringify(dados));
  const prova=numero=>({numero,estado:'VERIFICADA',evidencia:'Seção de teste '+numero});
  const grupos=lerJson(join(AG,'references/grupos.json')).map(({id:numero,secoes})=>({
    id:numero,id_execucao:id,auditoria:'conferida',secoes:secoes.map(s=>({...prova(s),estado:'ANALISADO'})),
    achados:numero===1?itens.map((i,k)=>({id:i.id,secao:1,fonte:{pagina:k+1,recorte:'p'+(k+1)+'.png'}})):[]
  }));
  const matriz={grupos,id_execucao:id};
  const a={id_execucao:id,itens:itens.map(i=>({id:i.id,auditado:true,evidencia:'Registro '+i.id,original_reaberto:true})),
    section_audit:serie(28).map(prova),controles_28:serie(8).map(prova),situacao:'concluida',sessao_agente:'sessao',
    revisao_integral:{id_execucao:id,situacao:'concluida',dados_sha256}};
  const c={id_execucao:id,itens:a.itens.map(i=>({...i,grupo:1,secao:1})),grupos,consolidacao:serie(8).map(prova),
    auditoria:{id_execucao:id,situacao:'concluida',sessao_agente:'sessao',modelo:'ensaio',esforco:'alto',
      perfil_efetivo:{modelo:'ensaio',esforco:'alto',sessao:'sessao',fonte:'diario',situacao:'confirmado'}},
    revisao_integral:a.revisao_integral};
  const gravarTudo=()=>{salvar('id-execucao.txt',id); salvar('dados.json',dados);salvar('conferencia.json',c);
    salvar('matriz-evidencias.json',matriz);salvar('auditoria-final.json',a);};
  gravarTudo();
  const ler=(args=[],plugin='analise-chatgpt')=>cli(plugin,nome,args,p);
  return {p,a,c,matriz,dados,salvar,gravarTudo,ler};
}
test('três variantes somente leem a execução e o resumo não reproduz os textos',t=>{
  const {p,ler}=amostra(t);
  const foto=()=>readdirSync(p).map(n=>[n,statSync(join(p,n)).mtimeMs,hash(readFileSync(join(p,n)))]);
  const antes=foto();
  const scripts=new Set();
  for(const provedor of provedores){
    const plugin='analise-'+provedor;
    scripts.add(hash(readFileSync(script(plugin,nome))));
    const r=ler([],plugin);
    assert.equal(r.ok,true,JSON.stringify(r));assert.deepEqual(r.pendencias,[]);
    assert.doesNotMatch(JSON.stringify(r),/Fictício|Teor 1|Registro I/);
  }
  assert.equal(scripts.size,1);assert.deepEqual(foto(),antes);
});
test('lotes pendentes são compactos, ordenados e sem nomes alheios, inclusive sem auditoria',t=>{
  const {p,salvar,ler}=amostra(t);
  salvar('auditoria-final.json',{id_execucao:id,situacao:'pendente',itens:[]});
  const r=ler(['--lote','2']);
  assert.equal(r.ok,false);assert.deepEqual(r.lotes.map(x=>x.length),[15,15,1]);
  assert.deepEqual(r.itens.map(i=>i.id),r.lotes[1]);
  assert.equal(r.itens[0].titulo,'Fictício 16');assert.equal(r.itens[0].fontes[0].pagina,16);
  assert.deepEqual(ler(['--id','I31','--id','I7']).itens.map(i=>i.id),['I31','I7']);
  for(const args of [['--lote','-1'],['--lote','4'],['--id','fora'],['--id','I1','--lote','1'],
    serie(16).flatMap(k=>['--id','I'+k])]) cli('analise-chatgpt',nome,args,p,{erro:/lote|ID/});
});
test('separa cinco objeções da falta de trabalho e identifica a remontagem sem certificar a versão',t=>{
  const {a,dados,gravarTudo,ler,salvar}=amostra(t);
  const ids=['I3','I22','I25','I28','I31'];
  const marco=ler(['--marcos']);
  salvar('marcos.json',marco);
  a.lotes=[{ids,dados_sha256:a.revisao_integral.dados_sha256}];
  delete a.revisao_integral;
  a.situacao='pendente';a.objecoes_registradas=ids.map(id=>({id,texto:'Conferir no original'}));
  for(const i of a.itens)if(ids.includes(i.id))i.auditado=false;
  for(const i of dados.itens)if(ids.includes(i.id))i.verificacao+=' revisado';
  for(const n of [3,6,18,20,25,26,27,28])a.section_audit[n-1].estado='PENDENTE';
  a.controles_28[7].estado='PENDENTE';
  gravarTudo();
  const r=ler(['--base','marcos.json']);
  assert.deepEqual(r.pendencias,ids);assert.deepEqual(r.objecoes,ids);assert.deepEqual(r.reavaliar,ids);
  assert.deepEqual(r.secoes,[3,6,18,20,25,26,27,28]);assert.deepEqual(r.controles,[8]);
  assert.equal(r.versao.mudou,true);assert.equal(r.pronto_para_gerar,false);
  assert.deepEqual(ler().reavaliar,ids);
});
test('não herda o visto e reabre só texto ou vínculos modificados e provas ausentes',t=>{
  const {a,dados,ler,salvar,gravarTudo,c}=amostra(t);
  salvar('base.json',ler(['--marcos']).marcos);
  dados.itens[2].verificacao+=' outro';dados.conclusao='Nova';
  a.itens[6].evidencia='—';a.itens.push({...a.itens[8]});a.itens[14].auditado=false;
  a.itens[15].auditado=false;a.objecoes_registradas=[{id:'I16',texto:'Dúvida residual'}];
  a.itens[29].original_reaberto=false;salvar('prioridades.json',{I30:1});
  c.itens[9].secao=2;
  gravarTudo();
  const r=ler(['--base','base.json']);
  assert.deepEqual(r.pendencias,['I3','I7','I9','I10','I15','I16','I30']);
  assert.deepEqual(r.objecoes,['I16']);assert.deepEqual(r.reavaliar,[]);
  assert.ok(r.versao.blocos.includes('conclusao'));assert.equal(r.ok,false);
  assert.equal(ler().ok,false);
});
test('recusa prova de outra execução e reabertura mantém as demais confirmações',t=>{
  const {a,ler,gravarTudo}=amostra(t);
  a.id_execucao='antiga';gravarTudo();assert.equal(ler().pendencias.length,31);
  a.id_execucao=id;a.situacao='reaberta';a.reabrir={itens:['I2'],secoes:[2]};gravarTudo();
  const r=ler();assert.deepEqual(r.pendencias,['I2']);assert.deepEqual(r.secoes,[2]);assert.equal(r.ok,false);
});
test('a mudança para pendente ou concluída não reaproveita o visto das seções reabertas',t=>{
  const {a,matriz,ler,gravarTudo}=amostra(t);
  a.situacao='reaberta';a.reabrir={grupos:[3],itens:[],secoes:[4,2]};
  matriz.auditoria_reaberta={...a.reabrir,em:'2026-01-01T10:00:00Z'};
  gravarTudo();
  assert.deepEqual(ler().secoes,[2,4]);
  a.situacao='pendente';delete a.reabrir;gravarTudo();
  let r=ler();
  assert.deepEqual(r.secoes,[2,4]);assert.equal(r.proxima_acao,'conferir_secoes_e_controles');
  assert.deepEqual(Object.keys(r.referencia_reabertura),['2','4']);
  const ref=r.referencia_reabertura;
  assert.match(ref[2],/^[a-f0-9]{64}$/u);assert.notEqual(ref[2],ref[4]);
  a.situacao='concluida';a.secoes_reconferidas={2:ref[2],4:ref[2]};gravarTudo();
  r=ler();assert.deepEqual(r.secoes,[4]);assert.equal(r.pronto_para_gerar,false);
  assert.deepEqual(Object.keys(r.referencia_reabertura),['4']);
  a.section_audit[3].evidencia='Peça fictícia reconferida na folha 3.';
  a.secoes_reconferidas[4]=ref[4];gravarTudo();
  r=ler();assert.deepEqual(r.secoes,[4]);assert.notEqual(r.referencia_reabertura[4],ref[4]);
  Object.assign(a.secoes_reconferidas,r.referencia_reabertura);gravarTudo();
  r=ler();assert.deepEqual(r.secoes,[]);assert.equal(r.ok,true);
  assert.equal(r.referencia_reabertura,undefined);assert.equal(ler().ok,true);
  matriz.auditoria_reaberta.em='2026-01-01T11:00:00Z';gravarTudo();
  r=ler();assert.deepEqual(r.secoes,[2,4]);assert.equal(r.ok,false);
});
test('a referência da seção 28 depende dos oito controles atuais, sem exigir uma nova passagem nas outras',t=>{
  const {a,ler,gravarTudo}=amostra(t);
  a.situacao='pendente';a.reabrir={secoes:[1,28]};
  a.controles_28=a.controles_28.map((x,i)=>({...x,id:'C'+i}));
  gravarTudo();
  let r=ler();assert.deepEqual(r.secoes,[1,28]);
  a.secoes_reconferidas=r.referencia_reabertura;gravarTudo();
  assert.deepEqual(ler().secoes,[]);
  a.controles_28.reverse();gravarTudo();assert.deepEqual(ler().secoes,[]);
  a.controles_28[0].evidencia='Conferido em outra fonte fictícia.';gravarTudo();
  r=ler();assert.deepEqual(r.secoes,[28]);assert.deepEqual(r.controles,[]);
  a.controles_28[0].estado='PENDENTE';gravarTudo();
  r=ler();assert.deepEqual(r.secoes,[28]);assert.deepEqual(r.controles,[8]);
  assert.equal(r.referencia_reabertura?.[28],undefined);
  a.controles_28[0].estado='VERIFICADA';gravarTudo();
  Object.assign(a.secoes_reconferidas,ler().referencia_reabertura);gravarTudo();
  assert.deepEqual(ler().secoes,[]);
});
test('sem prova não há referência válida e outra versão não herda reconferência',t=>{
  const {a,ler,gravarTudo,matriz,dados}=amostra(t);
  a.reabrir={grupos:[1],secoes:[1]};a.situacao='pendente';
  matriz.auditoria_reaberta={...a.reabrir,em:'2026-01-01T10:00:00Z'};
  a.section_audit[0].estado='PENDENTE';gravarTudo();
  let r=ler();assert.deepEqual(r.secoes,[1]);assert.equal(r.referencia_reabertura?.[1],undefined);
  a.section_audit[0].estado='VERIFICADA';gravarTudo();
  a.secoes_reconferidas=ler().referencia_reabertura;gravarTudo();
  assert.deepEqual(ler().secoes,[]);
  dados.conclusao='Outra versão';gravarTudo();
  r=ler();assert.deepEqual(r.secoes,[1]);assert.notEqual(r.referencia_reabertura[1],a.secoes_reconferidas[1]);
  matriz.ultima_reabertura_concluida=matriz.auditoria_reaberta;delete matriz.auditoria_reaberta;gravarTudo();
  assert.deepEqual(ler().secoes,[]);
});
test('uma retomada real da matriz preserva a pendência após a troca de situação e deixa de contá-la ao arquivar',t=>{
  const {a,matriz,p,salvar,ler,gravarTudo}=amostra(t,2);
  const arquivo='anterior-ficticio.pdf';
  matriz.fontes_entrada={[arquivo]:hash('v1')};matriz.categorias_entrada={[arquivo]:'historico'};
  salvar('entrada-editor.json',{ultimo_emitido:arquivo,ultimo_emitido_sha256:hash('v2')});
  gravarTudo();
  const retomar=()=>cli('analise-chatgpt','matriz',['--verificar-retomada'],p);
  const rodada=retomar().reabrir;
  assert.ok(rodada.secoes.includes(1));assert.ok(rodada.secoes.includes(28));
  assert.deepEqual(ler().secoes_reabertas,rodada.secoes);
  const pendente=lerJson(join(p,'auditoria-final.json'));
  pendente.situacao='pendente';
  salvar('auditoria-final.json',pendente);
  assert.deepEqual(ler().secoes_reabertas,rodada.secoes);
  // Simular a entrega corrigida do grupo e a nova análise dos itens mantendo a abertura da matriz.
  matriz.auditoria_reaberta=rodada;matriz.fontes_entrada[arquivo]=hash('v2');
  a.situacao='pendente';a.reabrir=pendente.reabrir;gravarTudo();
  a.secoes_reconferidas=ler().referencia_reabertura;a.situacao='concluida';gravarTudo();
  assert.equal(ler().ok,true);
  assert.equal(retomar().reabrir,null);assert.equal(ler().ok,true);
});
test('a troca de fonte de uma seção reconferida invalida somente sua referência',t=>{
  const {a,matriz,ler,gravarTudo}=amostra(t);
  matriz.auditoria_reaberta={secoes:[1,2],em:'2026-01-01T10:00:00Z'};
  gravarTudo();
  a.secoes_reconferidas=ler().referencia_reabertura;gravarTudo();
  assert.equal(ler().ok,true);
  matriz.grupos[0].achados[1].fonte.recorte='outro-ficticio.png';gravarTudo();
  assert.deepEqual(ler().secoes,[1]);
  Object.assign(a.secoes_reconferidas,ler().referencia_reabertura);gravarTudo();
  assert.equal(ler().ok,true);
  matriz.grupos[0].secoes.find(s=>s.numero===2).evidencia='Outra prova de teste';
  gravarTudo();assert.deepEqual(ler().secoes,[2]);
});
for (const provedor of provedores) {
  const plugin='analise-'+provedor;
  test(plugin+' não arquiva uma retomada direta interrompida antes da reconferência de todas as seções',t=>{
    const {a,matriz,p,ler,salvar,gravarTudo}=amostra(t,2);
    const rodada={grupos:[1],secoes:[1,2],itens:['I1'],em:'2026-01-01T10:00:00Z'};
    matriz.auditoria_reaberta=rodada;
    salvar('conferencia-editor.json',{id_execucao:id,ok:false,dados_sha256:'',motivo:'Em andamento.'});
    gravarTudo();
    const retomar=()=>cli(plugin,'matriz',['--verificar-retomada'],p);
    const ref=ler([],plugin).referencia_reabertura;
    assert.deepEqual(retomar().reabrir,rodada);
    a.secoes_reconferidas={1:ref[1]};gravarTudo();
    assert.deepEqual(retomar().reabrir,rodada);
    assert.deepEqual(ler([],plugin).secoes_reabertas,[2]);
    a.secoes_reconferidas[2]=ref[2];gravarTudo();
    salvar('dados.json','{');
    assert.deepEqual(retomar().reabrir,rodada);
    gravarTudo();
    assert.equal(retomar().reabrir,null);
    assert.deepEqual(lerJson(join(p,'matriz-evidencias.json')).ultima_reabertura_concluida,rodada);
    assert.equal(retomar().reabrir,null);
  });
}
test('a presença do registro de sessões preserva a reabertura mesmo se o visto direto foi perdido',t=>{
  const {matriz,p,salvar,gravarTudo}=amostra(t,1);
  matriz.auditoria_reaberta={grupos:[1],secoes:[1],itens:['I1'],em:'2026-01-01T10:00:00Z'};
  salvar('sessoes-editor.json',{id_execucao:id,sessoes:[]});gravarTudo();
  const r=cli('analise-chatgpt','matriz',['--verificar-retomada'],p);
  assert.deepEqual(r.reabrir,matriz.auditoria_reaberta);
});
test('a fila só arquiva uma matriz recuperada após conferir sua versão em disco e os marcos',t=>{
  const {a,matriz,p,salvar,gravarTudo,ler}=amostra(t,1);
  const rodada={grupos:[1],secoes:[1],itens:['I1'],em:'2026-01-01T10:00:00Z'};
  matriz.auditoria_reaberta=rodada;
  salvar('conferencia-editor.json',{id_execucao:id,ok:false,dados_sha256:'',motivo:'Em andamento.'});
  gravarTudo();
  a.secoes_reconferidas=ler().referencia_reabertura;gravarTudo();
  const retomar=()=>cli('analise-chatgpt','matriz',['--verificar-retomada'],p);
  const {marcos}=ler(['--marcos']);
  salvar('matriz-evidencias.json.anterior',matriz);
  salvar('matriz-evidencias.json','{');
  assert.deepEqual(retomar().reabrir,rodada);
  salvar('marcos.json',{...marcos,id_execucao:'outra'});
  assert.deepEqual(retomar().reabrir,rodada);
  salvar('marcos.json',marcos);
  assert.equal(retomar().reabrir,null);
});
test('uma retomada legada sem arquivos da fila mantém o contrato original de arquivamento',t=>{
  const {matriz,p,gravarTudo}=amostra(t,1);
  matriz.auditoria_reaberta={grupos:[1],secoes:[1],itens:['I1']};gravarTudo();
  assert.equal(cli('analise-chatgpt','matriz',['--verificar-retomada'],p).reabrir,null);
});
test('não conta IDs incorporados, evidência repetida, estados inválidos ou controles duplicados',t=>{
  const {a,c,ler,gravarTudo}=amostra(t);
  a.itens.push({id:'INCORPORADO',auditado:false});c.correspondencia_ids={INCORPORADO:{principal:'I2'}};
  a.controles_28=a.controles_28.map((x,i)=>({...x,id:'C'+i}));
  a.controles_28[1].estado='NÃO_VERIFICÁVEL';a.section_audit[0].estado='CONFERIDA_NO_REGISTRO';
  gravarTudo();assert.equal(ler().ok,true);
  a.section_audit[1].numero=1;a.controles_28[1].id='C0';gravarTudo();
  const r=ler();assert.equal(r.ok,false);assert.deepEqual(r.pendencias,[]);assert.deepEqual(r.secoes,[1,2]);
  assert.ok(r.controles.length>0);
});
test('versão, grupos e vínculo do gerador são verificações independentes',t=>{
  const {a,c,ler,matriz,gravarTudo}=amostra(t);
  delete c.auditoria;delete c.revisao_integral;delete c.grupos;gravarTudo();
  let r=ler();assert.equal(r.ok,false);assert.equal(r.pronto_para_gerar,true);
  matriz.grupos[0].auditoria='pendente';matriz.atribuicoes={E:{grupo:1}};a.revisao_integral.id_execucao='outra';gravarTudo();
  r=ler();assert.deepEqual(r.grupos,[1]);assert.equal(r.pronto_para_gerar,false);assert.equal(r.ok,false);
});
test('lacuna comprovada não reabre o projeto e a etapa restante fica explícita',t=>{
  const {a,dados,gravarTudo,ler}=amostra(t);
  dados.itens[2].situacao='NAO_COMPROVADO';
  a.itens[2].original_reaberto=false;
  a.section_audit[5].estado='NÃO VERIFICÁVEL';
  a.situacao='pendente';delete a.revisao_integral;
  a.controles_28[7].estado='PENDENTE';gravarTudo();
  let r=ler();assert.equal(r.somente_fechamento,true);assert.deepEqual(r.lotes,[]);
  assert.equal(r.proxima_acao,'conferir_secoes_e_controles');
  a.controles_28[7].estado='COM RESSALVA';gravarTudo();
  r=ler();assert.equal(r.proxima_acao,'fechar_versao');assert.equal(r.somente_fechamento,true);
  a.objecoes_registradas=[{id:'I3',texto:'Lacuna a conferir'}];a.itens[2].auditado=false;gravarTudo();
  r=ler();assert.equal(r.proxima_acao,'entregar_com_ressalvas');assert.deepEqual(r.ressalvas,['I3']);
  a.situacao='reaberta';a.reabrir={itens:['I3']};gravarTudo();
  r=ler();assert.deepEqual(r.lotes,[['I3']]);assert.equal(r.proxima_acao,'conferir_lote');
});
test('mudança de recorte, prioridade ou posição é identificada sem consultar outra execução',t=>{
  const {dados,matriz,gravarTudo,ler,salvar,p}=amostra(t);
  const {marcos}=ler(['--marcos']);salvar('base.json',marcos);
  matriz.grupos[0].achados[1].fonte.recorte='nova.png';
  salvar('prioridades.json',{I3:1});
  dados.itens.reverse();gravarTudo();
  const r=ler(['--base','base.json']);
  assert.deepEqual(r.versao.alterados,['I3','I2']);assert.equal(r.versao.ordem_mudou,true);
  assert.deepEqual(r.pendencias,['I3','I2']);assert.deepEqual(r.versao.secoes_relacionadas,[1]);
  salvar('base.json',{...marcos,id_execucao:'outra'});
  cli('analise-chatgpt',nome,['--base','base.json'],p,{erro:/outra execução/});
});
test('sessão por nome exige associação inequívoca com o perfil e a execução',t=>{
  const {a,gravarTudo,ler,salvar}=amostra(t);
  a.sessao_agente='/root/auditor';gravarTudo();
  const linha={id:'sessao',agente:a.sessao_agente,modelo:'ensaio',esforco:'alto'};
  const monitor=(...linhas)=>salvar('monitor-editor/medicao.consumo.json',{SessoesTecnicas:linhas});
  assert.equal(ler().ok,false);monitor(linha);assert.equal(ler().ok,true);
  monitor(linha,{...linha,id:'repetida'});assert.equal(ler().ok,false);
  monitor({...linha,esforco:'outro'});assert.equal(ler().ok,false);
});
test('um perfil efetivo incompatível com a cópia da execução exige conferência pelo gerador',t=>{
  const {salvar,ler}=amostra(t);
  const nomePlano='plugin-da-execucao/skills/analise-chatgpt/references/perfil-auditoria.json';
  salvar(nomePlano,{modelo:'ensaio',esforco:'alto'});assert.equal(ler().ok,true);
  salvar(nomePlano,{modelo:'ensaio',esforco:'baixo'});const r=ler();
  assert.equal(r.ok,false);assert.ok(r.gerador.includes('perfil_ou_sessao_do_auditor'));
});
test('a conferência registra vínculo, evita incorporar perfis antigos e acusa arquivo ilegível',t=>{
  const {salvar,c,gravarTudo,ler}=amostra(t);
  c.grupos[2].perfil_efetivo={situacao:'nao_confirmado'};gravarTudo();
  let r=ler();assert.equal(r.ok,false);assert.ok(r.gerador.includes('perfis_dos_grupos'));
  salvar('auditoria-final.json','{');
  r=ler();assert.equal(r.pendencias.length,31);assert.equal(r.ok,false);
  assert.equal(r.proxima_acao,'corrigir_vinculos');
  assert.deepEqual(r.lotes.map(g=>g.length),[15,15,1]);
});
test('um lote que cobriu o hash anterior exige revisão final mesmo com todos os itens registrados',t=>{
  const {a,dados,ler,gravarTudo}=amostra(t);
  a.lote_03={ids:a.itens.map(i=>i.id),versao_conferida:a.revisao_integral.dados_sha256};
  dados.conclusao='Atualizada';gravarTudo();
  const r=ler();assert.equal(r.ok,false);assert.equal(r.versao.conferir_diferencas,true);
  assert.equal(r.proxima_acao,'rever_diferencas');assert.deepEqual(r.lotes,[]);
});
test('execução direta exige UUID exato e função de auditoria mesmo se o monitor resolver um nome',t=>{
  const {a,c,salvar,gravarTudo,ler}=amostra(t);
  const uuid='123e4567-e89b-12d3-a456-426614174000';
  const perfil=c.auditoria.perfil_efetivo;
  perfil.origem='editor_exec';perfil.funcao='auditoria-final';
  a.sessao_agente='/root/auditor';
  c.auditoria.sessao_agente=perfil.sessao=uuid;
  salvar('monitor-editor/medicao.consumo.json',{SessoesTecnicas:[
    {id:uuid,agente:a.sessao_agente,modelo:'ensaio',esforco:'alto'}]});
  gravarTudo();assert.equal(ler().ok,false);
  a.sessao_agente=uuid;gravarTudo();assert.equal(ler().ok,true);
  perfil.funcao='grupo-01';gravarTudo();assert.equal(ler().ok,false);
  perfil.funcao='auditoria-final';a.sessao_agente=c.auditoria.sessao_agente=perfil.sessao='nome-curto';
  gravarTudo();assert.equal(ler().ok,false);
});
test('prioriza o exame inicial e separa a correção fundamentada do trabalho em aberto',t=>{
  const {a,dados,gravarTudo,ler,salvar}=amostra(t);
  a.situacao='pendente';delete a.revisao_integral;
  for (const i of [0,1,2]) a.itens[i].auditado=false;
  a.correcoes=[{id:'I1',texto:'A medida diverge da peça 1.'},{id:'I3',texto:''}];
  gravarTudo();
  let r=ler();
  assert.deepEqual(r.correcoes_pendentes,['I1']);assert.deepEqual(r.trabalho,['I2','I3']);
  assert.deepEqual(r.lotes,[['I2','I3']]);
  a.itens[1].auditado=true;a.itens[2].auditado=true;gravarTudo();
  r=ler();assert.equal(r.proxima_acao,'corrigir_itens');assert.deepEqual(r.lotes,[]);
  salvar('base.json',ler(['--marcos']).marcos);
  dados.itens[0].verificacao='Correção da medida';gravarTudo();
  r=ler(['--base','base.json','--lote','1']);
  assert.deepEqual(r.reavaliar,['I1']);assert.deepEqual(r.referencia_lote.ids,['I1']);
  a.lotes=[r.referencia_lote];gravarTudo();
  r=ler(['--base','base.json']);
  assert.deepEqual(r.reavaliar,[]);assert.deepEqual(r.correcoes_pendentes,['I1']);
  assert.equal(r.pronto_para_gerar,false);
});
test('retorno exige a prova e a referência de cada lote na ordem, versão e fontes corretas',t=>{
  const {a,dados,matriz,gravarTudo,ler,salvar}=amostra(t);
  salvar('base.json',ler(['--marcos']).marcos);
  a.situacao='pendente';delete a.revisao_integral;
  for (const i of dados.itens.slice(0,17))i.verificacao+=' revisto';
  gravarTudo();
  const base=['--base','base.json'];
  let r=ler([...base,'--lote','1']);assert.deepEqual(r.lotes.map(l=>l.length),[15,2]);
  const ref=r.referencia_lote;
  assert.match(ref.referencia_sha256,/^[a-f0-9]{64}$/);
  a.lotes=[{ids:ref.ids,dados_sha256:ref.dados_sha256}];gravarTudo();
  assert.equal(ler(base).pendencias.length,17);
  a.lotes=[{...ref,ids:[...ref.ids].reverse()}];gravarTudo();
  assert.equal(ler(base).pendencias.length,17);
  a.lotes=[ref];gravarTudo();
  r=ler([...base,'--lote','1']);assert.deepEqual(r.pendencias,['I16','I17']);
  a.lotes.push(r.referencia_lote);a.itens[15].auditado=false;gravarTudo();
  assert.deepEqual(ler(base).pendencias,['I16']);
  a.itens[15].auditado=true;gravarTudo();assert.equal(ler(base).somente_fechamento,true);
  matriz.grupos[0].achados[0].fonte.recorte='modificado.png';gravarTudo();
  assert.ok(ler(base).pendencias.includes('I1'));
});
test('a mesma folha de dados com novo vínculo é reexaminada uma vez por fonte comprovada',t=>{
  const {a,matriz,gravarTudo,ler,salvar}=amostra(t);
  salvar('base.json',ler(['--marcos']).marcos);
  matriz.grupos[0].achados[3].fonte.recorte='diferente.png';
  gravarTudo();
  const base=['--base','base.json'];
  let r=ler([...base,'--id','I4']);
  assert.deepEqual(r.pendencias,['I4']);assert.equal(r.ok,false);
  a.situacao='pendente';delete a.revisao_integral;
  a.lotes=[r.referencia_lote];gravarTudo();
  assert.deepEqual(ler(base).pendencias,[]);
  matriz.grupos[0].achados[3].fonte.recorte='outra.png';gravarTudo();
  assert.deepEqual(ler(base).pendencias,['I4']);
});
