import test from 'node:test';
import assert from 'node:assert/strict';
import { randomUUID } from 'node:crypto';
import { setTimeout as esperar } from 'node:timers/promises';
import { join } from 'node:path';
import { linkSync, renameSync, statSync, unlinkSync } from 'node:fs';
import { AG, lerJson } from './kit.mjs';
import { cli, gravar, modulo, pastaTeste } from './lacunas-apoio.mjs';

const plugin = 'analise-chatgpt';
const { perfilDaSessao } = await modulo(plugin, 'sessoes');
const gerador = await modulo(plugin, 'gerar-rpmvni');
const referencia = nome => lerJson(join(AG, 'references', nome + '.json'));
const plano = referencia('grupos');
const serie = n => Array.from({length:n}, (_, i) => i + 1);

function exemplo(t, funcao = 'grupo-01') {
  const p = pastaTeste(t), codex = join(p, 'perfil');
  const antes = process.env.CODEX_HOME;
  process.env.CODEX_HOME = codex;
  t.after(() => {
    if (antes === undefined) delete process.env.CODEX_HOME;
    else process.env.CODEX_HOME = antes;
  });
  const id_execucao = randomUUID(), id = randomUUID();
  const salvar = (nome, valor) => gravar(join(p, nome), valor);
  salvar('id-execucao.txt', id_execucao);
  salvar('entrada-editor.json', { versao:1 });
  const inicio = statSync(join(p, 'id-execucao.txt')).birthtime;
  const {modelo, esforco} = funcao.startsWith('grupo-') ? plano[Number(funcao.slice(6))-1]
    : referencia(funcao === 'grafica' ? 'perfil-grafica' : 'perfil-auditoria');
  const sessao = { id, funcao, modelo, esforco };
  const atestado = { id_execucao, sessoes:[sessao] };
  const vinculo = { id_execucao, funcao, modelo, esforco, sessao_agente:id };
  const meta = { id, cwd:p, timestamp:inicio.toISOString(), source:'exec', originator:'codex_exec', cli_version:'0.1.0' };
  const turno = { model:modelo, effort:esforco, cwd:p };
  const log = join(codex, 'sessions', String(inicio.getFullYear()), String(inicio.getMonth()+1).padStart(2,'0'),
    String(inicio.getDate()).padStart(2,'0'), 'rollout-teste-' + id + '.jsonl');
  const diario = (cabecalho = meta, turnos = [turno], arquivo = log) => gravar(arquivo,
    [{type:'session_meta',payload:cabecalho}, ...turnos.map(payload => ({type:'turn_context',payload}))]
      .map(l => JSON.stringify(l)).join('\n') + '\n');
  diario();
  salvar('sessoes-editor.json', atestado);
  const perfil = async (opcoes = vinculo) => {
    // No Windows, a data de criação do arquivo pode chegar antes do relógio
    // de JS. Aguarde só o marco real da execução, nunca a data do diário.
    const limite = performance.now() + 500;
    while (Date.now() < inicio.getTime() && performance.now() < limite) await esperar(2);
    assert.ok(Date.now() >= inicio.getTime(), 'Relógio do teste ainda anterior à criação do arquivo');
    return perfilDaSessao(id,p,undefined,opcoes);
  };
  return {p,id,id_execucao,meta,turno,log,diario,sessao,atestado,vinculo,salvar,perfil,inicio};
}

for (const funcao of ['grupo-01','grupo-15','grafica','auditoria-final']) {
  test('exec direto confirma só o UUID da função atestada ' + funcao, async t => {
    const f = exemplo(t,funcao);
    f.salvar('sessoes-editor.json', {...f.atestado,sessoes:[{...f.sessao,id:randomUUID()}, f.sessao]});
    f.diario(f.meta,[f.turno,f.turno]);
    const r = await f.perfil();
    assert.equal(r.origem,'editor_exec');
    assert.equal(r.funcao,funcao);
    assert.equal(r.sessao,f.id);
    assert.equal(r.modelo,f.sessao.modelo);
    assert.equal(r.esforco,f.sessao.esforco);
    assert.match(r.fonte,/sessoes-editor\.json/);
    await assert.rejects(perfilDaSessao(f.id,f.p));
    for (const sobrescrever of [{funcao:'grupo-00'},{funcao:'grupo-16'},{funcao:'capa'},
      {funcao:funcao === 'grupo-01' ? 'grupo-02' : 'grupo-01'}, {sessao_agente:undefined},
      {sessao_agente:'/root/grupo'}, {id_execucao:randomUUID()}, {modelo:'outro'}, {esforco:'outro'}])
      await assert.rejects(f.perfil({...f.vinculo,...sobrescrever}));
  });
}

test('recusa ficha de outra execução, versão, papel, perfil ou UUID duplicado e atestado ausente', async t => {
  const f = exemplo(t);
  for (const valor of ['{', {}, {...f.atestado,id_execucao:randomUUID()}, { ...f.atestado, sessoes:[] },
    ...[{id:randomUUID()}, {funcao:'grafica'}, {modelo:'outro'}, {esforco:'outro'}]
      .map(x=>({...f.atestado,sessoes:[{...f.sessao,...x}]})),
    ...[f.sessao, {...f.sessao,funcao:'grafica'}, {...f.sessao,id:randomUUID(),funcao:'capa'}]
      .map(x=>({...f.atestado,sessoes:[f.sessao,x]}))]) {
    f.salvar('sessoes-editor.json',valor);
    await assert.rejects(f.perfil());
  }
  const arquivo = join(f.p,'sessoes-editor.json');
  unlinkSync(arquivo);
  await assert.rejects(f.perfil());
  f.salvar('sessoes-editor.json',f.atestado);
  for (const entrada of [{versao:0}, {versao:1,id_execucao:randomUUID()}]) {
    f.salvar('entrada-editor.json',entrada);
    await assert.rejects(f.perfil());
  }
  f.salvar('entrada-editor.json',{versao:1});
  assert.equal((await f.perfil()).sessao,f.id);
  f.salvar('id-execucao.txt',randomUUID());
  await assert.rejects(f.perfil());
  unlinkSync(join(f.p,'id-execucao.txt'));
  await assert.rejects(f.perfil());
});

test('recusa sessão anterior, futura, ambígua, sem perfil, com perfil variável ou de outro contexto', async t => {
  const f = exemplo(t);
  for (const parcial of [{source:'vscode'}, {originator:'codex_desktop'}, {source:undefined}, {originator:undefined},
    {id:randomUUID()}, {thread_id:randomUUID()}, {parent_thread_id:randomUUID()}, {agent_path:'/root/falso'},
    {cwd:join(f.p,'outra')}, {timestamp:'inválida'}, {timestamp:new Date(f.inicio.getTime()-1000).toISOString()},
    {timestamp:new Date(Date.now()+60000).toISOString()}]) {
    f.diario({...f.meta,...parcial});
    await assert.rejects(f.perfil(), undefined, JSON.stringify(Object.keys(parcial)));
  }
  for (const turnos of [[], [{...f.turno,model:'outro'}], [{...f.turno,effort:'outro'}],
    [f.turno,{...f.turno,cwd:join(f.p,'outra')}], [f.turno,{model:f.turno.model}],
    [{...f.turno,effort:'outro'},f.turno]]) {
    f.diario(f.meta,turnos);
    await assert.rejects(f.perfil());
  }
  f.diario();
  f.diario(f.meta,[f.turno],f.log.replace('rollout-teste-','rollout-duplicado-'));
  await assert.rejects(f.perfil());
});

test('vínculo do Editor não lê atestado nem diário por outro nome', async t => {
  const f = exemplo(t);
  for (const arquivo of [join(f.p,'sessoes-editor.json'), f.log]) {
    const outro = arquivo + '.original';
    renameSync(arquivo,outro);
    linkSync(outro,arquivo);
    await assert.rejects(f.perfil());
    unlinkSync(arquivo);
    renameSync(outro,arquivo);
  }
});

test('registrar-grupo vincula a ficha ao grupo exato e não converte outro papel em confirmação', async t => {
  const f = exemplo(t);
  const registro = {id:1,id_execucao:f.id_execucao,auditoria:'conferida',evidencias_usadas:[],
    secoes:plano[0].secoes.map(numero=>({numero,estado:'NÃO APLICÁVEL',evidencia:'Caso de teste.'}))};
  for (const funcao of ['grupo-01','grupo-02','grafica','auditoria-final']) {
    f.salvar('grupo-01.json',registro);
    f.salvar('matriz-evidencias.json',{id_execucao:f.id_execucao,grupos:[],evidencias:{}});
    f.salvar('sessoes-editor.json',{...f.atestado,sessoes:[{...f.sessao,funcao}]});
    const r = cli(plugin,'gerar-rpmvni',['--registrar-grupo','grupo-01.json','matriz-evidencias.json',f.id],f.p);
    const perfil = lerJson(join(f.p,'matriz-evidencias.json')).grupos[0].perfil_efetivo;
    assert.equal(perfil.sessao,f.id);
    assert.equal(perfil.situacao,funcao === 'grupo-01' ? 'confirmado' : 'nao_confirmado');
    assert.equal(r.perfil_efetivo,perfil.situacao);
  }
});

test('o gerador confirma a sessão gráfica e a recusa se o UUID for reatribuído a outra função', async t => {
  const f = exemplo(t,'grafica');
  const {p,id_execucao,salvar} = f;
  salvar('dados.json',{itens:[{id:'A'}]});
  salvar('matriz-evidencias.json',{id_execucao,grupos:[]});
  salvar('conferencia.json',{id_execucao});
  salvar('grafica.json',{id_execucao,limitacoes:['Volumetria não verificada.']});
  cli(plugin,'gerar-rpmvni',['--anotar-sessao','grafica.json',f.id],p);
  for (const funcao of ['grafica','grupo-01','auditoria-final']) {
    salvar('sessoes-editor.json',{...f.atestado,sessoes:[{...f.sessao,funcao}]});
    await gerador.gerar(join(p,'dados.json'),join(p,'conferencia.json'),join(p,'entrega.rpmvni'));
    const {grafica} = lerJson(join(p,'conferencia.json'));
    assert.equal(grafica.perfil_efetivo.sessao,f.id);
    assert.equal(grafica.perfil_efetivo.situacao,funcao === 'grafica' ? 'confirmado' : 'nao_confirmado');
    assert.deepEqual(grafica.limitacoes,['Volumetria não verificada.']);
  }
});

test('anotar-sessao vincula o auditor ao selo e ao lote, sem herdar uma confirmação quando a prova some', async t => {
  const f = exemplo(t,'auditoria-final');
  const {id_execucao,p,salvar} = f;
  const rodar = (...args) => cli(plugin,'gerar-rpmvni',args,p);
  const gerar = async () => {
    await gerador.gerar(join(p,'dados.json'),join(p,'conferencia.json'),join(p,'entrega.rpmvni'));
    const c = lerJson(join(p,'conferencia.json'));
    const lote = cli(plugin,'conferir-lote',[],p);
    return {perfil:c.auditoria.perfil_efetivo,selo:c.revisao_integral,lote};
  };
  salvar('dados.json',{itens:[{id:'A',situacao:'ATENDE',titulo:'Exemplo'}]});
  salvar('matriz-evidencias.json',{id_execucao,grupos:[]});
  const itens = [{id:'A',auditado:true,evidencia:'Exemplo conferido',original_reaberto:true}];
  salvar('conferencia.json',{id_execucao,itens});
  const prova = numero => ({numero,estado:'ANALISADO',evidencia:'Página de teste'});
  const revisao_integral = {...rodar('--referencia-revisao'),situacao:'concluida'};
  const auditoria = {id_execucao,itens,section_audit:serie(28).map(prova),controles_28:serie(8).map(prova),
    revisao_integral,situacao:'concluida'};
  salvar('auditoria-final.json',auditoria);
  assert.equal((await gerar()).selo,undefined);
  rodar('--anotar-sessao','auditoria-final.json',f.id);
  const r = await gerar();
  assert.equal(r.perfil.sessao,f.id);
  assert.equal(r.perfil.funcao,'auditoria-final');
  assert.equal(r.perfil.situacao,'confirmado');
  assert.deepEqual(r.selo,revisao_integral);
  salvar('conferencia-editor.json',{id_execucao,ok:false,dados_sha256:'',motivo:'em análise'});
  assert.equal((await gerar()).selo,undefined,'ainda faltam registros dos grupos');
  unlinkSync(join(p,'conferencia-editor.json'));
  assert.ok(!r.lote.gerador.includes('perfil_ou_sessao_do_auditor'));
  assert.ok(!r.lote.gerador.includes('revisao_na_conferencia'));
  salvar('auditoria-final.json',{...auditoria,perfil_efetivo:r.perfil});
  assert.equal((await gerar()).selo,undefined);
  // Uma confirmação declarada pela ficha com a aparência do fluxo antigo não é prova de um UUID.
  const terceiro = randomUUID();
  const declarado = {sessao:terceiro,modelo:f.sessao.modelo,esforco:f.sessao.esforco,
    situacao:'confirmado',fonte:'diário autodeclarado'};
  salvar('auditoria-final.json',{...auditoria,sessao_agente:terceiro,perfil_efetivo:declarado});
  assert.equal((await gerar()).selo,undefined);
  salvar('sessoes-editor.json',{...f.atestado,sessoes:[{...f.sessao,funcao:'grupo-15'}]});
  salvar('auditoria-final.json',auditoria);
  assert.equal((await gerar()).selo,undefined);
  rodar('--anotar-sessao','auditoria-final.json',f.id);
  for (const funcao of ['grupo-01','grafica']) {
    salvar('sessoes-editor.json',{...f.atestado,sessoes:[{...f.sessao,funcao}]});
    const recusado = await gerar();
    assert.equal(recusado.perfil.situacao,'nao_confirmado');
    assert.equal(recusado.selo,undefined);
    assert.ok(recusado.lote.gerador.includes('perfil_ou_sessao_do_auditor'));
  }
  salvar('sessoes-editor.json',f.atestado);
  assert.deepEqual((await gerar()).selo,revisao_integral);
  unlinkSync(f.log);
  assert.equal((await gerar()).selo,undefined);
  unlinkSync(join(p,'sessoes-editor.json'));
  assert.equal((await gerar()).selo,undefined);
});

test('reauditoria por sessão filha continua válida mesmo após tentativas diretas do Editor', async t => {
  const f = exemplo(t,'auditoria-final');
  const filho = randomUUID();
  f.diario({id:filho,parent_thread_id:randomUUID(),agent_path:'/root/auditor',cwd:f.p,
    timestamp:f.inicio.toISOString()},[f.turno],f.log.replace(f.id,filho));
  const normal = await perfilDaSessao(filho,f.p,undefined,{...f.vinculo,sessao_agente:filho});
  assert.equal(normal.sessao,filho);
  assert.equal(normal.origem,undefined);
  f.salvar('sessoes-editor.json',{...f.atestado,sessoes:[{...f.sessao,id:filho}]});
  await assert.rejects(perfilDaSessao(filho,f.p,undefined,{...f.vinculo,sessao_agente:filho}));
});
