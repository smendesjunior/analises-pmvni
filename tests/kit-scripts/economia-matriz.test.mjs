import test from 'node:test';
import assert from 'node:assert/strict';
import { join } from 'node:path';
import { readFileSync } from 'node:fs';
import { provedores, cli, modulo, pastaTeste, gravar } from './lacunas-apoio.mjs';

const grupo = (id, evidencia, item) => ({
  id, id_execucao: 'ensaio', auditoria: 'conferida', evidencias_usadas: [evidencia],
  secoes: [], achados: [{ id: item, fato: 'Texto para contraprova', fonte: { recorte: item + '.png' } }]
});
const ler = (p,nome) => JSON.parse(readFileSync(join(p,nome), 'utf8'));
const pecas = (a, b) => ({ pecas: [
  { relativo: 'a.pdf', categoria: 'projetos', sha256: a.repeat(64) },
  { relativo: 'b.pdf', categoria: 'projetos', sha256: b.repeat(64) }
] });
function cenario(t, plugin) {
  const p = pastaTeste(t);
  const salvar = (nome,valor) => gravar(join(p,nome),valor);
  const a = grupo(6,'area','A'), b = grupo(7,'recuo','B'), fim = grupo(15,'area','F');
  const itens = [{ id:'A', grupo:6, secao:8 },{ id:'B', grupo:7, secao:10 }]
    .map(i => ({...i, auditado:true, evidencia:'Antiga ' + i.id, recorte:i.id + '.png'}));
  salvar('id-execucao.txt','ensaio');
  salvar('entrada-anterior.json',pecas('a','b'));
  salvar('entrada-editor.json',pecas('c','b'));
  salvar('matriz-evidencias.json',{ id_execucao:'ensaio', grupos:[a,b,fim], evidencias:{
    area:{ grupo:6, fonte:{arquivo:'a.pdf',sha256:'a'.repeat(64)} },
    recuo:{ grupo:7, fonte:{arquivo:'b.pdf',sha256:'b'.repeat(64)} }
  } });
  salvar('conferencia.json',{ id_execucao:'ensaio', grupos:[a,b,fim], itens, auditoria:{situacao:'concluida'},
    consolidacao:[{numero:1,evidencia:'Controle antigo'}], correspondencia_ids:{X:{principal:'A'}} });
  salvar('auditoria-final.json',{ id_execucao:'ensaio', situacao:'concluida', itens });
  const verificar = () => cli(plugin,'matriz',['--verificar-retomada'],p);
  return { p, salvar, verificar, a, fim };
}

for (const provedor of provedores) {
  const plugin = 'analise-' + provedor;
  test(plugin+' libera reserva interrompida somente na retomada e recusa a chave antiga', t => {
    const p = pastaTeste(t);
    const executar = (...args) => cli(plugin,'matriz',args,p);
    const reservar = grupo => executar(JSON.stringify({acao:'reservar',id:'medida',grupo}));
    const r = reservar(3);
    executar('--resumo');
    assert.equal(reservar(6).acao,'em_leitura');
    executar('--verificar-retomada');
    const nova = reservar(3);
    assert.equal(nova.acao,'extrair');
    assert.notEqual(nova.chave,r.chave);
    cli(plugin,'matriz',[JSON.stringify({acao:'registrar',id:'medida',grupo:3,chave:r.chave})],p,{erro:/expirada/});
  });

  test(plugin+' índice leve e consulta em lote preservam a prova completa e os IDs ausentes', t => {
    const p = pastaTeste(t);
    const quadro = {grupo:5,tipo:'medido',significado:'Quadro de áreas',valor:{linhas:['Dado extenso'.repeat(1500)]}};
    gravar(join(p,'matriz-evidencias.json'),{grupos:[grupo(6,'quadro','A')],evidencias:{quadro,limite:{valor:3}}});
    const consultar = (...args) => cli(plugin,'matriz',['--resumo',...args],p);
    const indice = consultar('--indice');
    assert.ok(JSON.stringify(indice).length < 600);
    assert.deepEqual(Object.keys(indice.evidencias),['quadro','limite']);
    assert.deepEqual(indice.grupos[0].achados,['A']);
    const lote = consultar('--id','quadro','--id','A','--id','ausente','--id','quadro');
    assert.deepEqual(lote.registros.map(r=>r.id),['quadro','A','ausente']);
    assert.deepEqual(lote.registros[0].evidencia,quadro);
    assert.deepEqual(lote.registros[1],consultar('--id','A'));
    assert.equal(lote.registros[2].situacao,'nao_encontrado');
    assert.deepEqual(consultar().evidencias.quadro[0],quadro.valor);
  });

  test(plugin+' a troca de prancha descarta a prova antiga e mantém o item independente', async t => {
    const {p,salvar,verificar} = cenario(t,plugin);
    assert.deepEqual(verificar().reabrir.grupos,[6,15]);
    const auditoria = ler(p,'auditoria-final.json');
    assert.equal(auditoria.itens[0].auditado,false);
    assert.equal(auditoria.itens[0].evidencia,undefined);
    assert.equal(auditoria.itens[0].recorte,undefined);
    for (const [grupo,id] of [[6,'A'],[7,'B']])
      salvar('itens-grupo-0'+grupo+'.json',{grupo,id_execucao:'ensaio',itens:[{id,evidencia:'Leitura '+id}]});
    await (await modulo(plugin,'montar-dados')).montar(p);
    const conf = ler(p,'conferencia.json');
    assert.equal(conf.itens[0].evidencia,'Leitura A');
    assert.equal(conf.itens[0].recorte,undefined);
    assert.equal(conf.itens[0].auditado,false);
    assert.equal(conf.itens[1].evidencia,'Antiga B');
    assert.equal(conf.itens[1].auditado,true);
    assert.equal(conf.consolidacao,undefined);
    assert.equal(conf.correspondencia_ids,undefined);
  });

  test(plugin+' uma segunda alteração só reabre a auditoria pendente ou afetada', t => {
    const {p,salvar,verificar,a,fim} = cenario(t,plugin);
    verificar();
    const m = ler(p,'matriz-evidencias.json');
    m.grupos.push(a,fim);
    m.evidencias.area = {grupo:6,fonte:{arquivo:'a.pdf',sha256:'c'.repeat(64)}};
    salvar('matriz-evidencias.json',m);
    const aud = ler(p,'auditoria-final.json');
    aud.situacao = 'concluida';
    salvar('auditoria-final.json',aud);
    assert.ok(verificar().reabrir.itens.includes('A'), 'item sem prova continua pendente');
    aud.itens[0] = {id:'A',auditado:true,evidencia:'Nova A'};
    salvar('auditoria-final.json',{...aud,id_execucao:'outra'});
    assert.ok(verificar().reabrir.itens.includes('A'), 'não aceita auditoria de outra execução');
    salvar('auditoria-final.json',aud);
    assert.equal(verificar().reabrir,null);
    salvar('entrada-editor.json',pecas('c','d'));
    const r = verificar().reabrir;
    assert.deepEqual(r.grupos,[7,15]);
    assert.ok(!r.itens.includes('A'));
    assert.deepEqual(ler(p,'auditoria-final.json').itens[0],aud.itens[0]);
  });

  test(plugin+' marca a prova superada mesmo sem a conferência intermediária', t => {
    const {p,salvar,verificar} = cenario(t,plugin);
    salvar('conferencia.json',{});
    assert.ok(verificar().reabrir.itens.includes('A'));
    assert.equal(ler(p,'auditoria-final.json').itens[0].auditado,false);
  });

  test(plugin+' uma prova incorporada reabre o principal já auditado', t => {
    const {p,salvar,verificar} = cenario(t,plugin);
    const conf = ler(p,'conferencia.json');
    conf.correspondencia_ids = {A:{principal:'B'}};
    conf.itens = conf.itens.slice(1);
    salvar('conferencia.json',conf);
    assert.ok(verificar().reabrir.itens.includes('B'));
    assert.equal(ler(p,'auditoria-final.json').itens[1].auditado,false);
  });
}
