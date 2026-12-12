import test from 'node:test';
import assert from 'node:assert/strict';
import { randomUUID, createHash } from 'node:crypto';
import { realpathSync, mkdirSync } from 'node:fs';
import { join } from 'node:path';
import { cli, modulo, provedores, gravar, pastaTeste } from './lacunas-apoio.mjs';
import { KIT, lerJson } from './kit.mjs';

for (const provedor of provedores) {
  const plugin='analise-'+provedor;
  test(plugin+' mantém o trecho do item quando a numeração reaparece com zeros iniciais', async t=>{
    const p=pastaTeste(t), pdf='pdf de referência sintética', arquivo=join(p,'texto.json');
    gravar(join(p,'texto.pdf'),pdf);
    gravar(arquivo,{esquema:'pmvni.norma.v1',arquivo:'texto.pdf',sha256:createHash('sha256').update(pdf).digest('hex'),
      paginas:[{pagina:1,texto:'5.2.1 Fachada\n05.2.01 Complemento na mesma numeração\nContinuação da orientação.\n5.3 Pranchas'}]});
    const {executar}=await modulo(plugin,'consultar-norma');
    const r=await executar([arquivo,'--item','5.2.1']);
    assert.equal(r.situacao,'OK');
    assert.match(r.trechos[0].texto,/Continuação da orientação/);
    assert.doesNotMatch(r.trechos[0].texto,/Pranchas/);
  });
  test(plugin+' não confirma grupo, auditoria ou gráfica com o perfil de outra sessão sem diário',t=>{
    const p=pastaTeste(t), refs=join(KIT,plugin,'skills',plugin,'references');
    const env={CODEX_HOME:join(p,'codex'),CLAUDE_CONFIG_DIR:join(p,'claude')};
    const anterior=provedor==='claude'?'anterior123':randomUUID();
    const atual=provedor==='claude'?'atual456':randomUUID();
    const guardado=({modelo,esforco})=>({modelo,esforco,sessao:anterior,fonte:'diário anterior',situacao:'confirmado'});
    gravar(join(p,'dados.json'),{itens:[]});
    const grupos=lerJson(join(refs,'grupos.json')).slice(0,2).map(g=>({id:g.id,perfil_efetivo:guardado(g)}));
    gravar(join(p,'matriz-evidencias.json'),{grupos});
    const conf=join(p,'conferencia.json');
    gravar(conf,{
      grupos:[{id:1,sessao_agente:atual},{id:2,perfil_efetivo:{sessao:atual}}],
      auditoria:{sessao_agente:atual,perfil_efetivo:guardado(lerJson(join(refs,'perfil-auditoria.json')))},
      grafica:{sessao_agente:atual,perfil_efetivo:guardado(lerJson(join(refs,'perfil-grafica.json')))}
    });
    const r=cli(plugin,'gerar-rpmvni',['dados.json',conf,'r.rpmvni'],p,{env});
    const registro=lerJson(conf);
    for (const bloco of [...registro.grupos,registro.auditoria,registro.grafica]) {
      assert.equal(bloco.perfil_efetivo.situacao,'nao_confirmado');
      assert.equal(bloco.perfil_efetivo.sessao,atual);
      assert.match(bloco.perfil_efetivo.motivo,/não encontrado/);
    }
    assert.ok(r.avisos.some(a=>/^Grupo 1: .*não encontrado/.test(a.mensagem)));
    assert.ok(r.avisos.some(a=>/^Auditoria final: .*não encontrado/.test(a.mensagem)));
  });
  test(plugin+' mantém perfil confirmado com diário ausente e propaga erro de leitura de diretório',t=>{
    const p=pastaTeste(t), sessao=provedor==='claude'?'teste123456':randomUUID();
    const env={CODEX_HOME:join(p,'codex-sem-diario'),CLAUDE_CONFIG_DIR:join(p,'claude-sem-diario')};
    const guardado={modelo:'modelo-ficticio',esforco:'low',sessao,fonte:'registro preservado',situacao:'confirmado'};
    gravar(join(p,'dados.json'),{itens:[]});
    const nome={chatgpt:sessao,claude:'agent-'+sessao+'.jsonl',antigravity:sessao+'.jsonl'}[provedor];
    gravar(join(p,'matriz-evidencias.json'),{grupos:[
      {id:1,perfil_efetivo:guardado},{id:2,sessao_agente:sessao},{id:3,sessao_agente:nome,perfil_efetivo:guardado}
    ]});
    const r=cli(plugin,'gerar-rpmvni',['dados.json','conferencia.json','r.rpmvni'],p,{env});
    assert.equal(r.itens,0);
    const [prim,seg,terc]=lerJson(join(p,'conferencia.json')).grupos;
    assert.deepEqual(prim.perfil_efetivo,guardado);
    assert.deepEqual(terc.perfil_efetivo,guardado);
    assert.equal(seg.perfil_efetivo.situacao,'nao_confirmado');
    assert.match(seg.perfil_efetivo.motivo,/não encontrado/);
    mkdirSync(join(p,'diretorio-no-lugar-da-conferencia'));
    cli(plugin,'gerar-rpmvni',['dados.json','diretorio-no-lugar-da-conferencia','r.rpmvni'],p,{env,erro:/EISDIR|EPERM/});
  });
}

test('Codex preserva o UUID conferido ao retomar com o mesmo caminho de agente em outra sessão',t=>{
  const p=realpathSync.native(pastaTeste(t)), id=randomUUID(), config=join(p,'perfil'), agora=new Date();
  const raiz=join(config,'sessions',String(agora.getFullYear()),String(agora.getMonth()+1).padStart(2,'0'),String(agora.getDate()).padStart(2,'0'));
  const plugin='analise-chatgpt', caminho='/root/grupo_1', env={CODEX_HOME:config,CODEX_THREAD_ID:'pai-ficticio'};
  const plano=lerJson(join(KIT,plugin,'skills',plugin,'references','grupos.json'))[0];
  const diario=(uuid,modelo)=>{
    const meta={type:'session_meta',payload:{id:uuid,cwd:p,parent_thread_id:env.CODEX_THREAD_ID,agent_path:caminho,timestamp:agora.toISOString()}};
    const perfil={type:'turn_context',payload:{model:modelo,effort:plano.esforco}};
    gravar(join(raiz,'rollout-ensaio-'+uuid+'.jsonl'),JSON.stringify(meta)+'\n'+JSON.stringify(perfil)+'\n');
  };
  diario(id,plano.modelo);
  gravar(join(p,'dados.json'),{itens:[]});
  gravar(join(p,'conferencia.json'),{grupos:[{id:1,sessao_agente:caminho}]});
  const gerar=()=>{
    cli(plugin,'gerar-rpmvni',['dados.json','conferencia.json','r.rpmvni'],p,{env});
    return lerJson(join(p,'conferencia.json')).grupos[0];
  };
  const inicial=gerar();
  assert.equal(inicial.perfil_efetivo.situacao,'confirmado',inicial.perfil_efetivo.motivo);
  assert.equal(inicial.sessao_agente,id);
  diario(randomUUID(),'modelo-distinto');
  assert.deepEqual(gerar().perfil_efetivo,inicial.perfil_efetivo);
  env.CODEX_HOME=join(p,'outra-estacao');
  assert.deepEqual(gerar().perfil_efetivo,inicial.perfil_efetivo);
});

test('Codex lê os metadados de sessão que atravessam o limite do primeiro bloco',t=>{
  const p=pastaTeste(t), id=randomUUID(), config=join(p,'perfil'), agora=new Date();
  const raiz=join(config,'sessions',String(agora.getFullYear()),String(agora.getMonth()+1).padStart(2,'0'),String(agora.getDate()).padStart(2,'0'));
  const meta={type:'session_meta',payload:{contexto:'á'.repeat(150000),id,cwd:p,parent_thread_id:'pai-ficticio',timestamp:agora.toISOString()}};
  const perfil={type:'turn_context',payload:{model:'modelo-ensaio',effort:'medium'}};
  gravar(join(raiz,'rollout-ensaio-'+id+'.jsonl'),JSON.stringify(meta)+'\n'+JSON.stringify(perfil)+'\n');
  const r=cli('analise-chatgpt','sessoes',['perfil',id],p,{env:{CODEX_HOME:config}});
  assert.equal(r.sessao,id);
  assert.equal(r.esforco,'medium');
});
