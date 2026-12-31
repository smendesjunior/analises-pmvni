import test from 'node:test';
import assert from 'node:assert/strict';
import { randomUUID } from 'node:crypto';
import { appendFileSync } from 'node:fs';
import { join } from 'node:path';
import { cli, gravar, pastaTeste } from './lacunas-apoio.mjs';

for (const dias of [0,3]) test('diário soma o saldo por UUID e calcula o acréscimo de retomada após ' + dias + ' dias', t => {
  const pasta = pastaTeste(t), home = join(pasta,'codex');
  const agora = Date.now(), desde = new Date(agora - 60000).toISOString();
  const antes = new Date(agora - dias*86400000 - 120000), hoje = new Date(agora);
  const antiga = randomUUID(), nova = randomUUID(), ausente = randomUUID();
  const ids = [antiga,nova], destino = join(pasta,'diario.json');
  function ler() {
    return cli('analise-chatgpt','sessoes',['diario',destino,desde],pasta,{env:{
      CODEX_HOME:home, PMVNI_SESSOES_DA_TENTATIVA:JSON.stringify({direta:true,ids})
    }});
  }
  const linha = obj => JSON.stringify(obj)+'\n';
  const evento = (timestamp,entrada,saida,percentual) => linha({type:'event_msg',timestamp,payload:{type:'token_count',
    info:{total_token_usage:{input_tokens:entrada,output_tokens:saida,total_tokens:entrada+saida}},
    rate_limits:{primary:{window_minutes:300,used_percent:percentual}}}});
  function criar(id,dia,corpo,cwd=pasta) {
    const arquivo = join(home,'sessions',String(dia.getFullYear()),String(dia.getMonth()+1).padStart(2,'0'),
      String(dia.getDate()).padStart(2,'0'),'rollout-teste-'+id+'.jsonl');
    gravar(arquivo,linha({type:'session_meta',payload:{id,cwd,timestamp:dia}})+corpo);
    return arquivo;
  }
  const repetida = evento(hoje,1000,200,15);
  const arquivo = criar(antiga,antes,evento(antes,500,100,90)+repetida+repetida);
  criar(nova,hoje,evento(hoje,900,100,20));
  criar(randomUUID(),hoje,evento(hoje,8000,2000,99));
  const primeiro = ler();
  assert.equal(primeiro.parcial,false);
  assert.equal(primeiro.sessoes.length,2);
  assert.equal(primeiro.sessoes.reduce((s,v)=>s+v.tokens.total_tokens,0),2200);
  assert.equal(primeiro.sessoes.reduce((s,v)=>s+v.tokens_tentativa.total_tokens,0),1600);
  assert.equal(primeiro.pico.usada,20);
  appendFileSync(arquivo,repetida);
  assert.deepEqual(ler(),primeiro);
  criar(ausente,hoje,evento(hoje,300,10,25),join(pasta,'outra'));
  ids.push(ausente);
  assert.equal(ler().parcial,true);
  assert.equal(ler().sessoes.length,2);
  ids.pop();
  const semUso = randomUUID();
  ids.push(semUso);
  const log = criar(semUso,antes,evento(antes,50,10,3));
  assert.equal(ler().parcial,true);
  appendFileSync(log,evento(hoje,50,10,100));
  const fim = ler();
  assert.equal(fim.sessoes.find(s=>s.id===semUso).tokens_tentativa.total_tokens,0);
  assert.equal(fim.pico.usada,100);
});
