import test from 'node:test';
import assert from 'node:assert/strict';
import { join } from 'node:path';
import { provedores, cli, modulo, pastaTeste, gravar } from './lacunas-apoio.mjs';
import { lerJson } from './kit.mjs';

function preparar(t,plugin) {
  const p = pastaTeste(t);
  const salvar = (nome,valor) => gravar(join(p,nome),valor);
  const ler = nome => lerJson(join(p,nome));
  salvar('id-execucao.txt','ensaio');
  salvar('matriz-evidencias.json',{id_execucao:'ensaio',grupos:[]});
  salvar('dados.json',{itens:[{id:'B'}]});
  salvar('conferencia.json',{id_execucao:'ensaio', itens:[{id:'B',auditado:false,evidencia:'Origem atual'}],
    auditoria:{situacao:'reaberta',reabrir:{itens:['B']}}, correspondencia_ids:{A:{principal:'B'}}});
  function gerar(auditoria) {
    salvar('auditoria-final.json',auditoria);
    cli(plugin,'gerar-rpmvni',['dados.json','conferencia.json','teste.rpmvni'],p,
      {env:{CODEX_HOME:join(p,'codex'),CLAUDE_CONFIG_DIR:join(p,'claude')}});
    return ler('conferencia.json');
  }
  return {p, gerar, salvar, ler};
}

for (const provedor of provedores) {
  const plugin = 'analise-' + provedor;
  test(plugin+' ignora a prova da auditoria antiga durante a reabertura', t => {
    const {gerar} = preparar(t,plugin);
    const conf = gerar({id_execucao:'ensaio',situacao:'reaberta',reabrir:{itens:['B']},
      itens:[{id:'B',auditado:true,evidencia:'Superada'}]});
    assert.equal(conf.itens[0].auditado,false);
    assert.equal(conf.itens[0].evidencia,'Origem atual');
  });
  test(plugin+' impede que outra execução valide o mesmo ID', t => {
    const {gerar} = preparar(t,plugin);
    const conf = gerar({id_execucao:'anterior',situacao:'concluida',
      itens:[{id:'B',auditado:true,evidencia:'Outra execução'}]});
    assert.equal(conf.itens[0].auditado,false);
    assert.equal(conf.itens[0].evidencia,'Origem atual');
    assert.notEqual(conf.auditoria.situacao,'concluida');
  });
  test(plugin+' o ID incorporado não reaparece para nova auditoria nem mantém pendente o principal', t => {
    const {gerar} = preparar(t,plugin);
    const conf = gerar({id_execucao:'ensaio',situacao:'concluida', itens:[
      {id:'A',auditado:false,evidencia:'Item antigo'}, {id:'B',auditado:true,evidencia:'Conferida'}]});
    assert.deepEqual(conf.itens,[{id:'B',auditado:true,evidencia:'Conferida'}]);
    assert.equal(conf.auditoria.situacao,'concluida');
    assert.equal(conf.auditoria.reabrir,undefined);
  });
  test(plugin+' a nova decisão do grupo 15 substitui a lista antiga de fusões', async t => {
    const {p,salvar,ler} = preparar(t,plugin);
    salvar('itens-grupo-06.json',{grupo:6,itens:[{id:'A'},{id:'B'}]});
    salvar('itens-grupo-15.json',{grupo:15,itens:[],consolidar:[]});
    await (await modulo(plugin,'montar-dados')).montar(p);
    const conf = ler('conferencia.json');
    assert.deepEqual(conf.itens.map(i=>i.id),['A','B']);
    assert.equal(conf.correspondencia_ids?.A,undefined);
  });

  test(plugin+' a auditoria do principal encerra a reabertura mesmo com um ID incorporado no histórico', t => {
    const {p,salvar,gerar} = preparar(t,plugin);
    salvar('matriz-evidencias.json',{id_execucao:'ensaio',grupos:[{id:15,auditoria:'conferida'}],
      auditoria_reaberta:{grupos:[15],itens:['A','B']}});
    gerar({id_execucao:'ensaio',situacao:'concluida',itens:[
      {id:'A',auditado:false},{id:'B',auditado:true,evidencia:'Conferida'}]});
    const r = cli(plugin,'matriz',['--verificar-retomada'],p);
    assert.equal(r.reabrir,null);
  });

  test(plugin+' exige prova para cada ID final mesmo se a lista de auditoria vier vazia', t => {
    const {p,salvar} = preparar(t,plugin);
    salvar('matriz-evidencias.json',{id_execucao:'ensaio',grupos:[{id:15,auditoria:'conferida'}],
      auditoria_reaberta:{grupos:[15],itens:['B']}});
    salvar('auditoria-final.json',{id_execucao:'ensaio',situacao:'concluida',itens:[]});
    const r = cli(plugin,'matriz',['--verificar-retomada'],p);
    assert.deepEqual(r.reabrir.itens,['B']);
  });
}
