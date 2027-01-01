import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { join } from 'node:path';
import { createHash } from 'node:crypto';
import { cli, modulo, provedores, pastaTeste, gravar } from './lacunas-apoio.mjs';

for (const provedor of provedores) {
  const plugin = 'analise-' + provedor;
  test(plugin+' invalida norma modificada, preserva dependências válidas e reabre auditoria',async t=>{
    const p = pastaTeste(t), norma=join(p,'lei.pdf'), conteudo='versão municipal fictícia';
    const sha=createHash('sha256').update(conteudo).digest('hex');
    const executar = args => cli(plugin,'matriz',args,p);
    const destino=join(p,'matriz-evidencias.json');
    const grupo={id:3,evidencias_usadas:['minimo'],secoes:[{numero:5,evidencia:'a'.repeat(250)}],achados:[
      {id:'achado-1',secao:5,fato:'teste',fonte:{arquivo:'lei.pdf',pagina:2,local:'Artigo 2',recorte:'A'}},
      {id:'achado-2',fonte:['lei e anexo']}, 'simples']};
    const evid={tipo:'normativo',significado:'limite',valor:7,grupo:3,fonte:{arquivo:'lei.pdf',caminho_pdf:norma,pagina:2,local:'Artigo 2',sha256:sha}};
    gravar(norma,conteudo);
    gravar(join(p,'entrada-editor.json'),{pecas:[]});
    gravar(destino,{grupos:[grupo],evidencias:{minimo:evid,derivado:{grupo:4,tipo:'calculado',depende_de:['minimo']}},atribuicoes:{}});
    gravar(join(p,'conferencia.json'),{grupos:[grupo],itens:[{id:'achado-1',grupo:3,auditado:true}],auditoria:{}});
    gravar(join(p,'auditoria-final.json'),{itens:[{id:'achado-1',auditado:true}]});
    const resumo=executar(['--resumo']);
    assert.match(resumo.grupos[0].achados[0].fonte,/lei.pdf, p. 2, Artigo 2, recorte A/);
    assert.ok(resumo.grupos[0].secoes[0][2].endsWith('…'));
    assert.equal(executar(['--resumo','--id','minimo']).evidencia.fonte.sha256,sha);
    assert.equal(executar(['--resumo','--id','achado-1']).achados[0].grupo,3);
    assert.equal(executar(['--resumo','--id','sem-id']).situacao,'nao_encontrado');
    assert.deepEqual(executar(['--verificar-retomada']).grupos,[3]);
    gravar(norma,'nova redação');
    const atualizado=executar(['--verificar-retomada']);
    assert.deepEqual(atualizado.grupos,[]);
    assert.deepEqual(atualizado.reabrir.evidencias,['derivado','minimo']);
    assert.deepEqual(atualizado.reabrir.grupos,[3,4,15]);
    assert.equal(JSON.parse(readFileSync(join(p,'auditoria-final.json'))).itens[0].auditado,false);
    assert.deepEqual(JSON.parse(readFileSync(join(p,'conferencia.json'))).grupos,[]);
  });

  test(plugin+' conserva reserva alheia, verifica cálculo e libera chave após registrar',async ()=>{
    const {aplicar}=await modulo(plugin,'matriz'), m={grupos:[],evidencias:{},atribuicoes:{}};
    const q=(acao,extra={})=>aplicar(m,{acao,id:'area',grupo:2,...extra});
    const {chave}=q('reservar');
    assert.equal(q('reservar',{grupo:3}).acao,'em_leitura');
    q('liberar',{grupo:3,chave}); assert.equal(m.atribuicoes.area.chave,chave);
    q('liberar',{chave}); assert.ok(!m.atribuicoes.area);
    const segunda=q('reservar').chave;
    assert.throws(()=>q('registrar',{chave,evidencia:{}}),/expirada/);
    const evidencia={tipo:'calculado',significado:'área',valor:12,operacao:'3 * 4',depende_de:['medidas']};
    assert.throws(()=>q('registrar',{chave:segunda,evidencia}),/evidências de origem/);
    m.evidencias.medidas={valor:[3,4]};
    assert.equal(q('registrar',{chave:segunda,evidencia}).acao,'registrada');
    assert.equal(q('reservar').acao,'reaproveitada');
    assert.throws(()=>q('desconhecida'),/desconhecida/);
  });

  test(plugin+' consolida duplicidades, referências faltantes e arquivos de outra execução',async t=>{
    const p=pastaTeste(t), {montar}=await modulo(plugin,'montar-dados');
    const grupo=(n,itens,extra={})=>gravar(join(p,'itens-grupo-'+String(n).padStart(2,'0')+'.json'),{grupo:n,id_execucao:'atual',itens,...extra});
    gravar(join(p,'id-execucao.txt'),'atual');
    const {ocorrencias}=JSON.parse(readFileSync(join((await import('./kit.mjs')).KIT,plugin,'skills',plugin,'references','ocorrencias-frequentes.json')));
    const {id,grupo_dono:dono}=ocorrencias.find(o=>o.grupo_dono>1&&o.grupo_dono<15);
    const item={id,titulo:'Afastamento frontal',verificacao:'Medida na planta',situacao:'ATENDE',secao:1};
    grupo(1,[item,{...item,id:'incorp'},{...item,id:'principal'},item],{blocos:{ignorado:{},iluminacao:{tag:'do grupo'}}});
    grupo(dono,[item]);
    grupo(14,[{id:'ignorar'}],{id_execucao:'anterior'});
    grupo(15,[{id:'principal',providencia:'[[itens:incorp,perdido]] e [[desconhecido]]',situacao:'INDEFINIDA'}],
      {consolidar:[{manter:'inexistente'},{manter:'principal',incorporar:['principal','incorp'],motivo:'mesmo assunto'}]});
    gravar(join(p,'conferencia.json'),'{incompleto');
    const candidatos=await montar(p,{soCandidatos:true});
    assert.ok(candidatos.candidatos.length>1);
    const r=await montar(p);
    assert.ok(r.informes.some(i=>i.includes('de outra execução')));
    assert.ok(r.informes.some(i=>i.includes('não é aceito')));
    assert.deepEqual(r.incorporados,['incorp']);
    const dados=JSON.parse(readFileSync(join(p,'dados.json')));
    assert.equal(dados.iluminacao,undefined); // A iluminação de G1 não substitui nem supre G8.
    assert.ok(r.informes.some(i=>i.includes('iluminacao') && i.includes('grupo 8')));
    assert.equal(dados.itens.filter(i=>i.id===id).length,1);
    assert.ok(dados.itens.some(i=>i.id.startsWith(id+'-G01')));
    const principal=dados.itens.find(i=>i.id==='principal');
    assert.equal(principal.situacao,'NAO_COMPROVADO');
    assert.match(principal.providencia,/item \d+ e outro item a confirmar/);
    assert.match(principal.conferir,/referência a outro item/);
    assert.equal(readFileSync(join(p,'conferencia.json'),'utf8'),'{incompleto');
  });
}
