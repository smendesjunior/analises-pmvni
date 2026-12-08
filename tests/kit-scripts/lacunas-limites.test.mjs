import test from 'node:test';
import assert from 'node:assert/strict';
import { randomUUID, createHash } from 'node:crypto';
import { readFileSync, mkdirSync } from 'node:fs';
import { join } from 'node:path';
import { cli, modulo, provedores, gravar, pastaTeste } from './lacunas-apoio.mjs';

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
  test(plugin+' mantém perfil confirmado com diário ausente e propaga erro de leitura de diretório',t=>{
    const p=pastaTeste(t), sessao=provedor==='chatgpt'?randomUUID():'teste123456';
    const env={CODEX_HOME:join(p,'codex-sem-diario'),CLAUDE_CONFIG_DIR:join(p,'claude-sem-diario')};
    const guardado={modelo:'modelo-ficticio',esforco:'low',sessao,fonte:'registro preservado',situacao:'confirmado'};
    gravar(join(p,'dados.json'),{itens:[]});
    gravar(join(p,'matriz-evidencias.json'),{grupos:[{id:1,perfil_efetivo:guardado},{id:2,sessao_agente:sessao}]});
    const r=cli(plugin,'gerar-rpmvni',['dados.json','conferencia.json','r.rpmvni'],p,{env});
    assert.equal(r.itens,0);
    const [prim,seg]=JSON.parse(readFileSync(join(p,'conferencia.json'))).grupos;
    assert.deepEqual(prim.perfil_efetivo,guardado);
    assert.equal(seg.perfil_efetivo.situacao,'nao_confirmado');
    assert.match(seg.perfil_efetivo.motivo,/não encontrado/);
    mkdirSync(join(p,'diretorio-no-lugar-da-conferencia'));
    cli(plugin,'gerar-rpmvni',['dados.json','diretorio-no-lugar-da-conferencia','r.rpmvni'],p,{env,erro:/EISDIR|EPERM/});
  });
}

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
