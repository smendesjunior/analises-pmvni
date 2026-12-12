import test from 'node:test';
import assert from 'node:assert/strict';
import { randomUUID } from 'node:crypto';
import { join } from 'node:path';
import { appendFileSync, readFileSync, renameSync } from 'node:fs';
import { spawnSync } from 'node:child_process';
import { pathToFileURL } from 'node:url';
import { cli, pastaTeste, gravar, script } from './lacunas-apoio.mjs';

const linhas = (...registros) => registros.map(r => JSON.stringify(r)).join('\n') + '\n';
test('Codex recupera perfil e lê tokens incrementais apenas da execução e da janela corretas', t => {
  const cwd = pastaTeste(t), codex = join(cwd,'perfil');
  const dia = new Date(), hoje = dia.toISOString(), desde = new Date(dia.getTime() - 3600000).toISOString();
  const root = join(codex,'sessions',String(dia.getFullYear()),String(dia.getMonth()+1).padStart(2,'0'),String(dia.getDate()).padStart(2,'0'));
  const env = { CODEX_HOME:codex, CODEX_THREAD_ID:'pai-ficticio' };
  const agente = randomUUID(), outro = randomUUID(), destino = join(cwd,'diario.json');
  const caminho = id => join(root,'rollout-ficticio-' + id + '.jsonl');
  const meta = (id,pasta) => ({type:'session_meta',payload:{id,cwd:pasta, agent_path:'/root/ensaio',parent_thread_id:env.CODEX_THREAD_ID,timestamp:hoje}});
  const perfil = effort => ({type:'turn_context',payload:{model:'modelo-ficticio',effort}});
  const contagem = (total, percent) => ({type:'event_msg',timestamp:hoje,payload:{type:'token_count',info:{total_token_usage:{total_tokens:total}},rate_limits:{limit_id:'codex',primary:{window_minutes:300,used_percent:percent}}}});
  const chamar = (...args) => cli('analise-chatgpt','sessoes',args,cwd,{env});
  gravar(caminho(outro),linhas(meta(outro,join(cwd,'outra-pasta'))));
  gravar(caminho(agente),linhas(meta(agente,cwd),perfil('high'),contagem(100,40)));
  gravar(caminho(randomUUID()),'');
  gravar(caminho(randomUUID()),linhas({type:'outro'}));
  assert.equal(chamar('perfil','/root/ensaio').sessao,agente);
  const primeiro = chamar('diario',destino,desde);
  assert.equal(primeiro.sessoes.length,1);
  assert.equal(primeiro.sessoes[0].tokens.total_tokens,100);
  assert.equal(primeiro.primeira.usada,40);
  appendFileSync(caminho(agente),JSON.stringify(contagem(150,20)));
  assert.equal(chamar('diario',destino,desde).sessoes[0].tokens.total_tokens,100);
  appendFileSync(caminho(agente),'\n'+linhas(perfil('medium')));
  const segundo = chamar('diario',destino,desde);
  assert.equal(segundo.pico.usada,40);
  assert.equal(segundo.ultima.usada,20);
  assert.equal(segundo.sessoes[0].tokens.total_tokens,150);
  assert.equal(JSON.parse(readFileSync(destino)).ignorados.length,1);
  cli('analise-chatgpt','sessoes',['perfil',agente],cwd,{env,erro:/mudou de modelo ou esforço/});
  cli('analise-chatgpt','sessoes',['perfil',randomUUID()],cwd,{env,erro:/não encontrado/});
});

test('Claude valida o perfil e deduplica blocos de uma mensagem entre leituras incrementais', t => {
  const cwd = pastaTeste(t), config = join(cwd,'perfil');
  const root = join(config,'projects','projeto'), agente = 'abc1234';
  const arquivo = join(root,'sessao','subagents','agent-'+agente+'.jsonl'), destino = join(cwd,'diario.json');
  const env = {CLAUDE_CONFIG_DIR:config}, inicio = new Date(Date.now()-3600000).toISOString();
  const linha = (id,effort='high') => ({type:'assistant',cwd,timestamp:new Date().toISOString(),effort,message:{model:'modelo-ficticio',id,usage:{input_tokens:2,output_tokens:3}}});
  const chamar = (...args) => cli('analise-claude','sessoes',args,cwd,{env});
  gravar(arquivo,linhas(linha('resposta1'),linha('resposta1')));
  gravar(join(root,'coordenador.jsonl'),linhas({...linha('externa'),cwd:join(cwd,'outra-pasta')}));
  assert.equal(chamar('perfil','agent-'+agente+'.jsonl').sessao,agente);
  const r1 = chamar('diario',destino,inicio);
  assert.equal(r1.sessoes.length,1);
  assert.equal(r1.sessoes[0].tokens.input_tokens,2);
  appendFileSync(arquivo,JSON.stringify(linha('resposta2','low')));
  assert.equal(chamar('diario',destino,inicio).sessoes[0].tokens.input_tokens,2);
  appendFileSync(arquivo,'\n');
  assert.equal(chamar('diario',destino,inicio).sessoes[0].tokens.output_tokens,6);
  cli('analise-claude','sessoes',['perfil',agente],cwd,{env,erro:/mudou de modelo ou esforço/});
  cli('analise-claude','sessoes',['perfil','outro123'],cwd,{env,erro:/não encontrado/});
  gravar(arquivo,linhas(linha('semperfil',null)));
  cli('analise-claude','sessoes',['perfil',agente],cwd,{env,erro:/não possui perfil/});
});

test('Antigravity contabiliza uma única vez a sessão que passou de parcial a definitiva', t => {
  const cwd = pastaTeste(t), id = randomUUID(), destino = join(cwd,'diario.json');
  const dir = join(cwd,'sessoes-agy'), parcial = join(dir,'.'+randomUUID()+'.parcial.jsonl'), final = join(dir,id+'.jsonl');
  const desde = new Date(Date.now()-3600000).toISOString();
  const chamar = (...args) => cli('analise-antigravity','sessoes',args,cwd);
  const diario = () => chamar('diario',destino,desde).sessoes;
  const inicio = {event:'init',conversation_id:id,init:{cwd,model:'gemini-4-carbon-medium'}};
  const usage = {input_tokens:4,output_tokens:7,thinking_tokens:1,cache_read_tokens:3};
  const passo = {event:'step_update',step_update:{state:'DONE',usage}};
  gravar(parcial,linhas({event:'pmvni',agente:'grupo',alvo:'grupo-01'},inicio,passo));
  const aoVivo = diario();
  assert.equal(aoVivo.length,1);
  assert.equal(aoVivo[0].tokens.input_tokens,4);
  appendFileSync(parcial,JSON.stringify(passo));
  assert.deepEqual(diario(),aoVivo);
  appendFileSync(parcial,'\n'+linhas({event:'result',result:{status:'SUCCESS',usage}}));
  renameSync(parcial,final);
  const completo = diario();
  assert.equal(completo.length,1);
  assert.equal(completo[0].id,id);
  assert.deepEqual(completo[0].tokens,{input_tokens:8,output_tokens:16,cache_read_input_tokens:6,cache_creation_input_tokens:0});
  assert.deepEqual(diario(),completo);
  assert.equal(chamar('perfil',id).modelo,'gemini-4-carbon');
  assert.equal(chamar('perfil',id).esforco,'medium');
  gravar(final,linhas({...inicio,conversation_id:randomUUID()}));
  cli('analise-antigravity','sessoes',['perfil',id],cwd,{erro:/outra conversa/});
  gravar(final,linhas({...inicio,init:{...inicio.init,cwd:join(cwd,'outra')}}));
  cli('analise-antigravity','sessoes',['perfil',id],cwd,{erro:/não trabalhou na pasta/});
});

test('Antigravity interrompe a fila ao esgotar a cota e não delega duas vezes o mesmo grupo', t => {
  const cwd = pastaTeste(t), falso = join(cwd,'simular-agy.mjs');
  // A simulação é carregada antes do script. Nenhuma sessão externa é aberta.
  gravar(falso, [
    "import cp from 'node:child_process';",
    "import {syncBuiltinESMExports} from 'node:module';",
    "import {randomUUID} from 'node:crypto';",
    "const executar = cp.spawn;",
    "cp.spawn = (_,args,opcoes) => {",
    "  const id = randomUUID();",
    "  const init = {event:'init',conversation_id:id,init:{cwd:process.cwd(),model:args[1]}};",
    "  const fim = {event:'result',result:{status:'ERROR',error:'quota exhausted'}};",
    "  const saida = JSON.stringify(init)+'\\n'+JSON.stringify(fim);",
    "  return executar(process.execPath,['-e','process.stdin.resume();console.log('+ JSON.stringify(saida) +')'],opcoes);",
    "}; syncBuiltinESMExports();",
  ].join('\n'));
  const executar = grupos => spawnSync(process.execPath, ['--import',pathToFileURL(falso).href,
    script('analise-antigravity','delegar'),'grupo',grupos,'--paralelo','1'],
    {cwd, windowsHide:true, encoding:'utf8', timeout:10000, env:{...process.env, PMVNI_AGY:process.execPath}});
  const r = executar('1,2,5');
  assert.equal(r.status,2,r.stderr);
  const linhas = r.stdout.trim().split('\n').map(l=>JSON.parse(l));
  assert.equal(linhas.length,1);
  assert.equal(linhas[0].situacao,'cota_esgotada');
  assert.equal(linhas[0].alvo,'grupo-01');
  const repetido = executar('1,01');
  assert.equal(repetido.status,3,repetido.stderr);
  assert.match(repetido.stderr,/repetido/);
  assert.equal(repetido.stdout,'');
});
