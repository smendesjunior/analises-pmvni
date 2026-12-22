import test from 'node:test';
import assert from 'node:assert/strict';
import { join } from 'node:path';
import { pathToFileURL } from 'node:url';
import { mkdtempSync, writeFileSync, rmSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { execFileSync } from 'node:child_process';
import { AG, lerJson } from './kit.mjs';
const { diagnosticar, fontes, paginaDoTexto, perfilDirigido } = await import(pathToFileURL(join(AG,'scripts','etapas.mjs')));
const plano=lerJson(join(AG,'references','grupos.json'));
const ocorrencias=lerJson(join(AG,'references','ocorrencias-frequentes.json')).ocorrencias;
test('a fila técnica detalha todas as frentes sem liberar reservas ou supor grupos',t=>{
  const cwd=mkdtempSync(join(tmpdir(),'pmvni-etapas-'));
  t.after(()=>rmSync(cwd,{recursive:true,force:true}));
  writeFileSync(join(cwd,'id-execucao.txt'),'id-valido');
  const ver=(...args)=>JSON.parse(execFileSync(process.execPath,[join(AG,'scripts','etapas.mjs'),...args],{cwd,encoding:'utf8'}));
  assert.deepEqual(Object.keys(ver().pendencias),['1','2']);
  const fila=ver('--todas');
  assert.equal(fila.fluxo_editor,1);
  assert.equal(fila.id_execucao,'id-valido');
  assert.equal(Object.keys(fila.pendencias).length,15);
  assert.deepEqual(fila.proximos,[1,2]);
  assert.equal(fila.confirmados,0);
});
function exemplo() {
  const matriz={id_execucao:'x',evidencias:{p:{valor:1}},grupos:plano.map(p=>({
    id:p.id,id_execucao:'x',auditoria:'conferida',secoes:p.secoes.map(numero=>({numero,estado:'ANALISADO',evidencia:'P. 2, quadro de teste'})),
    evidencias_usadas:['p'], perfil_efetivo:{situacao:'confirmado'}
  }))};
  const fichas=Object.fromEntries(plano.map(p=>[p.id,{grupo:p.id,id_execucao:'x',itens:ocorrencias.filter(o=>o.grupo_dono===p.id).map(o=>({id:o.id}))}]));
  return {plano,ocorrencias,matriz,fichas,execucao:'x',inventario:true,consulta:true,transcricao:true};
}
test('separa conferência da visita, perfil e prova, inclusive em retornos parciais',()=>{
  const a=exemplo();assert.equal(diagnosticar(a).pronto_para_montar,true);
  const g=a.matriz.grupos[0];g.auditoria='pendente';g.evidencias_usadas=[];
  a.matriz.grupos.splice(1,1);a.fichas[5].itens=[];
  const d=diagnosticar(a);
  assert.equal(d.pronto_para_montar,false);
  assert.deepEqual(d.proximos,[1,2]);assert.equal(d.confirmados,12);
  assert.match(d.pendencias[1].join(' '),/conferida/);
  assert.match(d.pendencias[1].join(' '),/IDs/);
  assert.match(d.pendencias[5].join(' '),/OF-/);
  assert.equal(a.matriz.grupos[0].auditoria,'pendente');
});
test('respeita as dependências, diagnóstico não escreve nem cria prova',()=>{
  const a=exemplo();a.transcricao=false;a.consulta=false;
  delete a.fichas[15];a.matriz.grupos[7].secoes[0].evidencia=' ';a.matriz.grupos[9].evidencias_usadas=['nao-existe'];
  const antes=JSON.stringify(a);assert.deepEqual(diagnosticar(a).proximos,[2]);assert.equal(JSON.stringify(a),antes);
  a.consulta=true;assert.deepEqual(diagnosticar(a).proximos,[5]);
  a.transcricao=true;assert.deepEqual(diagnosticar(a).proximos,[8,10]);
  a.matriz.grupos[7].secoes[0].evidencia='Pág. 3, quadro';a.matriz.grupos[9].evidencias_usadas=['p'];
  assert.deepEqual(diagnosticar(a).proximos,[15]);
});
test('rejeita matriz, versão e chave de outra execução e duplicação de seções',()=>{
  const a=exemplo();a.matriz.id_execucao='antiga';assert.equal(diagnosticar(a).confirmados,0);
  a.matriz.id_execucao='x';a.fichas[3].id_execucao='antiga';a.matriz.grupos[4].secoes.push(a.matriz.grupos[4].secoes[0]);
  a.matriz.grupos[0].evidencias_usadas=['__proto__'];a.matriz.grupos[3].id_execucao='antiga';
  assert.deepEqual(Object.keys(diagnosticar(a).pendencias),['1','3','4','5']);
});
test('a ausência de um perfil confirmado é explícita e nunca cria outra leitura',()=>{
  const a=exemplo();delete a.matriz.grupos[3].perfil_efetivo;
  const x=diagnosticar(a);assert.deepEqual(x.perfis_a_conferir,[4]);assert.deepEqual(x.proximos,[]);
});
test('números de peças estáveis e páginas sem conteúdo não têm leitura presumida',()=>{
  const entrada={pecas:[{caminho:'privado',relativo:'um.pdf',categoria:'projetos',sha256:'a'.repeat(64)},{relativo:'outro.pdf'}]};
  assert.deepEqual(fontes(entrada).map(f=>f.numero),[1,2]);assert.equal(fontes(entrada)[0].caminho,undefined);
  const x='--- página 1 ---\nTeste\n--- página 2 ---\n\n--- página 3 ---\nOutro';
  assert.equal(paginaDoTexto(x,1),'Teste');assert.equal(paginaDoTexto(x,2),'');assert.equal(paginaDoTexto(x,3),'Outro');
  for (const p of [0,-2,1.5,4])assert.throws(()=>paginaDoTexto(x,p));
});
test('as três famílias puras usam a mesma fila de conferência',()=>{
  for(const m of ['gpt-6.1-terra','gpt-6.2-sol','gpt-6.3-astra'])assert.equal(perfilDirigido(plano.map(x=>({...x,modelo:m}))),true);
  for(const m of ['sonnet','gemini',null])assert.equal(perfilDirigido(plano.map(x=>({...x,modelo:m}))),false);
  assert.equal(perfilDirigido(plano.map((x,i)=>({...x,modelo:i?'gpt-6.3-astra':'gpt-6.2-sol'}))),false);
  assert.equal(perfilDirigido([]),false);
});
