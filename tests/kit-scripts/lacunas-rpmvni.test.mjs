import test from 'node:test';
import assert from 'node:assert/strict';
import { promises as fs, readFileSync } from 'node:fs';
import { syncBuiltinESMExports } from 'node:module';
import { join } from 'node:path';
import { createHash, randomUUID } from 'node:crypto';
import { cli, gravar, modulo, pastaTeste, provedores } from './lacunas-apoio.mjs';
import { KIT, lerJson } from './kit.mjs';

const sha = b => createHash('sha256').update(b).digest('hex');
const png = Buffer.from('iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+jRZkAAAAASUVORK5CYII=', 'base64');
const gif = Buffer.from('R0lGODlhAQABAIAAAP///wAAACH5BAEAAAAALAAAAAABAAEAAAICRAEAOw==','base64');
const jpg = Buffer.from('/9j/4AAQSkZJRgABAQEASABIAAD/2Q==','base64');

function partesPacote(arquivo) {
  const bytes=readFileSync(arquivo), partes=new Map();
  for(let p=0;bytes.readUInt32LE(p)===0x04034b50;) {
    const tamanho=bytes.readUInt32LE(p+18), nomeFim=p+30+bytes.readUInt16LE(p+26);
    const nome=bytes.toString('utf8',p+30,nomeFim), inicio=nomeFim+bytes.readUInt16LE(p+28);
    partes.set(nome,bytes.subarray(inicio,inicio+tamanho));
    p=inicio+tamanho;
  }
  return partes;
}
const figura=(id,imagem)=>({id,imagem,prancha:'Folha A',titulo:'Detalhe',fonte:'Prancha fictícia',
  notas:[{elemento:'janela',itens:'01',texto:'Verificar altura.'}],marcacoes:[
    {tipo:'regiao',caixa:[0.1,0.1,0.8,0.8],alvo:[0.2,0.2],lado:'direita',altura:0.5,numero:1},
    {tipo:'texto',texto:'Peitoril',posicao:[0.2,0.4]}]});

for (const provedor of provedores) {
 const plugin='analise-'+provedor;
 test(plugin+' confere a conta e o limite da última versão sem alterar a prova nem o item vizinho',async t=>{
   const {montarRelatorio}=await modulo(plugin,'gerar-rpmvni');
   const {completarIndices}=await modulo(plugin,'indices');
   const p=pastaTeste(t),saida=join(p,'proposta.rpmvni');
   const dados={indices:{linhas:[],zona:'Zona de teste'},itens:[{id:'I1',titulo:'Calçada',situacao:'ATENDE'}]};
   completarIndices(dados);
   const to=dados.indices.linhas.find(l=>l.icone==='to');
   Object.assign(to,{calculo:'50 ÷ 200 × 100 = 25,00%',projeto:'25,00%',limite:'Máximo 30%',situacao:'CONTA_CONFERE'});
   const gerar=async()=>{
     const original=Buffer.from(JSON.stringify(dados));
     const x=await montarRelatorio(original,{},async()=>null);
     gravar(saida,x.bytes);
     const partes=partesPacote(saida);
     assert.deepEqual(partes.get('original/recebido.json'),Buffer.from(JSON.stringify(dados)));
     const doc=JSON.parse(partes.get('projeto.json')).documento;
     assert.equal(doc.indices.linhas[1].calculo,to.calculo);
     assert.equal(doc.indices.linhas[1].situacao,to.situacao);
     assert.ok(!JSON.stringify(doc).includes('Índices, linha 2 (TO).'));
     const alertas=JSON.parse(partes.get('manifesto.json')).avisos.filter(a=>a.tipo==='conferencia_indice');
     assert.ok(alertas.every(a=>a.itens.length===0&&a.mensagem.startsWith('Índices, linha 2 (TO). ')));
     return alertas.map(a=>a.mensagem);
   };
   assert.deepEqual(await gerar(),[]);
   to.calculo='50 ÷ 200 × 100 = 35,00%';
   const conta=await gerar();
   assert.equal(conta.length,1);
   assert.match(conta[0],/não reproduz a operação/iu);
   assert.deepEqual(await gerar(),conta);
   to.calculo='50 ÷ 200 × 100 = 25,00%';
   to.limite='Máximo 24%';
   const limite=await gerar();
   assert.equal(limite.length,1);
   assert.match(limite[0],/fora do limite/iu);
   to.limite='Máximo 30%';
   assert.deepEqual(await gerar(),[]);
 });
 test(plugin+' conserva o modelo, as decisões técnicas e o original com ícones externos e referências da conferência',t=>{
   const p=pastaTeste(t), saida=join(p,'entrega.rpmvni');
   const dados={itens:[{id:'OF-ART',titulo:'Responsabilidade técnica',situacao:'ATENDE'}],
     iluminacao:{ambientes:['janela','wc','bed','wash','pot','sun',null].map(icone=>({icone,situacao:'DIVERGENCIA'}))},
     indices:{linhas:[{nome:'Faixa livre',icone:'linha-externa',situacao:'PENDENTE'}]}};
   const prova='Ver [[OF-ART]] e [[OF-ACESSO-RAMPA-VEICULOS]].';
   gravar(join(p,'dados.json'),dados);
   gravar(join(p,'conferencia.json'),{itens:[{id:'OF-ART',evidencia:prova}]});
   cli(plugin,'gerar-rpmvni',['dados.json','conferencia.json','entrega.rpmvni'],p);
   const partes=partesPacote(saida), projeto=JSON.parse(partes.get('projeto.json')), doc=projeto.documento;
   assert.deepEqual(partes.get('original/recebido.json'),Buffer.from(JSON.stringify(dados)));
   assert.equal(lerJson(join(p,'conferencia.json')).itens[0].evidencia,prova);
   assert.equal(doc._conferencia_chatgpt.itens[0].evidencia,'Ver OF-ART e OF-ACESSO-RAMPA-VEICULOS.');
   assert.deepEqual(doc.iluminacao.ambientes.map(a=>a.icone),['sun','wc','bed','wash','pot','sun','sun']);
   assert.ok(doc.iluminacao.ambientes.every(a=>a.situacao==='DIVERGENCIA'));
   assert.equal(projeto.itens[0].situacao.original,'ATENDE');
   assert.equal(doc.indices.linhas.at(-1).icone,'plot');
   assert.equal(doc.indices.linhas.at(-1).situacao,'PENDENTE');
 });

 test(plugin+' mantém a seção do mapa mesmo quando faltou o bloco localizacao',t=>{
   const p=pastaTeste(t), saida=join(p,'entrega.rpmvni');
   gravar(join(p,'dados.json'),{itens:[{id:'T1'}]});
   const montar=consulta_qgis=>{
     gravar(join(p,'conferencia.json'),{consulta_qgis});
     const r=cli(plugin,'gerar-rpmvni',['dados.json','conferencia.json','entrega.rpmvni'],p);
     const partes=partesPacote(saida);
     const doc=JSON.parse(partes.get('projeto.json')).documento;
     assert.ok(doc.localizacao);
     assert.equal(JSON.parse(partes.get('original/recebido.json')).localizacao,undefined);
     return {loc:doc.localizacao,avisos:r.avisos,partes};
   };
   for(const [chave,resultado,situacao] of [[{feicao:0},'CONFIRMADO','CONFIRMADO'],
     [{feicao_cartografica:{inscricao:'010203'}},'CANDIDATO','A_CONFIRMAR']]) {
     const {loc}=montar({situacao:'CONSULTADA',resultado,...chave});
     assert.equal(loc.origem_grafica,'mapa_nativo');
     assert.equal(loc.situacao,situacao);
     assert.ok(loc.texto && loc.fonte);
     assert.ok(!loc.sem_mapa && !loc.imagem);
   }
   for (const consulta of [undefined,{situacao:'CONSULTADA',resultado:'CONFIRMADO'},
     {situacao:'CONSULTADA',resultado:'CANDIDATO',feicao:5,modalidade:'RELATORIO_PDF'}]) {
     const {loc,avisos,partes}=montar(consulta);
     assert.equal(loc.situacao,'A_CONFIRMAR');
     assert.ok(loc.sem_mapa.motivo && loc.sem_mapa.evidencia && partes.has(loc.imagem));
     assert.ok(avisos.some(a=>a.itens.length===0 && a.mensagem.includes('Mapa de localização indisponível')));
   }
 });

 test(plugin+' preserva conferência ilegível, cita o PDF, exige mapa nativo e confere figuras do projeto editável',t=>{
   const p=pastaTeste(t), id='A1', hash=sha(png), nome='mapa-pdf-'+hash+'.png';
   const dados={itens:[{id,titulo:'[NOME DO REQUERENTE]'},{id},{id:'item-revisao-2'}],
     localizacao:{imagem:nome,situacao:'CONFIRMADO',obs_mapa:{x_pct:1,y_pct:1,largura_pct:40,linhas:[{texto:'Divisa',fonte:'Territorial'}]}},
     diagrama:{nota:'[DD/MM/AAAA]'},iluminacao:{sem_calculo:{motivo:'Sem medidas.',evidencia:'Folha A.'}},
     figuras:[figura('F1','foto.jpg'),figura('F2','icone.gif'),figura('F3','danificada.bin')]};
   const consulta={feicao:42,situacao:'CONSULTADA',fonte:'Relatório fictício',resultado:'CONFIRMADO',
     relatorio:{arquivo:'mapa.pdf',sha256:'a'.repeat(64),paginas:[1]}};
   const origem=join(p,'dados.json'), conf=join(p,'conferencia.json'), saida=join(p,'entrega.rpmvni');
   gravar(origem,dados); gravar(join(p,nome),png);
   gravar(join(p,'foto.jpg'),jpg); gravar(join(p,'icone.gif'),gif); gravar(join(p,'danificada.bin'),'sem imagem');
   gravar(join(p,'consulta-qgis.json'),consulta); gravar(join(p,'grafica.json'),{});
   gravar(join(p,'matriz-evidencias.json'),{atribuicoes:{largura:{grupo:1}}});
   gravar(join(p,'auditoria-final.json'),{objecoes_registradas:[{}, {id,texto:'Verificar largura.'}]});
   gravar(conf,'{corrompido');
   const gerar=()=>cli(plugin,'gerar-rpmvni',[origem,conf,saida],p);
   const r=gerar(), avisos=r.avisos.map(a=>a.mensagem).join('\n');
   assert.match(avisos,/identificador repetido/);
   assert.match(avisos,/danificada.bin/);
   assert.match(avisos,/Verificar largura/);
   assert.match(avisos,/ainda não registrada: largura/);
   assert.match(avisos,/marcador de exemplo/);
   assert.match(r.informes.join('\n'),/análise manual/);
   assert.equal(readFileSync(conf,'utf8'),'{corrompido');
   const partes=partesPacote(saida), projeto=JSON.parse(partes.get('projeto.json'));
   const pastaManifesto = {chatgpt:'.codex-plugin',claude:'.claude-plugin',antigravity:''}[provedor];
   const manifesto = lerJson(join(KIT,plugin,pastaManifesto,'plugin.json'));
   assert.equal(JSON.parse(partes.get('manifesto.json')).app_versao,plugin+' '+manifesto.version);
   assert.equal(projeto.documento.iluminacao.atencao,'Sem medidas. Folha A.');
   for(const [ext,conteudo] of [['jpg',jpg],['gif',gif]]) assert.deepEqual(partes.get('assets/'+sha(conteudo)+'.'+ext),conteudo);
   assert.equal(projeto.documento.localizacao.origem_grafica,'mapa_nativo');
   assert.ok(!projeto.documento.localizacao.imagem);
   assert.ok(!partes.has('assets/'+hash+'.png'));
   assert.ok(!projeto.documento.figuras[2].imagem);
   const referencia=consulta.relatorio;
   const avisosDaCitacao=(relatorio, hashManifesto=relatorio.sha256)=>{
     gravar(join(p,'consulta-qgis.json'),{...consulta,relatorio});
     gravar(join(p,'entrada-editor.json'),{pecas:[{relativo:relatorio.arquivo,sha256:hashManifesto}]});
     return gerar().avisos.map(a=>a.mensagem).join('\n');
   };
   assert.doesNotMatch(avisosDaCitacao(referencia),/conferir a referência e as páginas|deve estar no manifesto/);
   assert.match(avisosDaCitacao(referencia,'b'.repeat(64)),/deve estar no manifesto/);
   for(const invalida of [{arquivo:'anexo.txt'},{sha256:'abc'},{paginas:[]},{paginas:[0]}])
     assert.match(avisosDaCitacao({...referencia,...invalida}),/conferir a referência e as páginas/);
   gravar(join(p,'consulta-qgis.json'),{...consulta,modalidade:'RELATORIO_PDF',feicao:undefined});
   gerar();
   const semMapa=JSON.parse(partesPacote(saida).get('projeto.json')).documento.localizacao;
   assert.ok(semMapa.sem_mapa.motivo);
   assert.notEqual(semMapa.imagem,'assets/'+hash+'.png');
 });

 test(plugin+' substitui mapa e painéis com comprovantes divergentes e completa a feição da ficha',t=>{
   const p=pastaTeste(t), conf=join(p,'conferencia.json'), saida=join(p,'ensaiado.rpmvni');
   gravar(join(p,'dados.json'),{itens:[{id:'A1'}],localizacao:{imagem:'vista.png'},
     diagrama:{planta:{imagem:'vista.png'},volumetria:{imagem:'vista.png'}}});
   gravar(join(p,'vista.png'),png); gravar(join(p,'geometria.geojson'),'{}');
   const comprovante={origem:'terra_vetorial',sha256_png:sha(png),arquivo_png:'vista.png',
       geometria:{arquivo:'geometria.geojson',sha256:sha('{}')},fontes:[{arquivo:'outra.geojson',sha256:'0'.repeat(64)}]};
   gravar(join(p,'grafica.json'),{mapa:comprovante,planta:comprovante,volumetria:comprovante});
   gravar(join(p,'auditoria-final.json'),'{ilegivel');
   gravar(join(p,'consulta-qgis.json'),{situacao:'CONSULTADA'});
   gravar(join(p,'mapa-nativo','FICHA.JSON'),{feicao:42,resultado:'CANDIDATO'});
   const r=cli(plugin,'gerar-rpmvni',['dados.json','conferencia.json','ensaiado.rpmvni'],p);
   const avisos=r.avisos.map(a=>a.mensagem).join('\n');
   assert.match(avisos,/fonte ou geometria divergente/);
   assert.match(avisos,/conferência visual incompleta/);
   assert.match(avisos,/Registro de conferência ilegível/);
   assert.match(r.informes.join('\n'),/Feição da consulta completada/);
   assert.equal(JSON.parse(readFileSync(conf)).consulta_qgis.feicao,42);
   const proj=JSON.parse(partesPacote(saida).get('projeto.json'));
   assert.equal(proj.documento.localizacao.origem_grafica,'mapa_nativo');
   assert.ok(!proj.documento.diagrama.planta.imagem);
   assert.ok(!proj.documento.diagrama.volumetria.imagem);
 });

 test(plugin+' registra novamente grupo parcial, associa sessão e isola identificadores de execução',t=>{
   const p=pastaTeste(t), sessao=provedor==='claude'?'teste123456':randomUUID();
   const env={CODEX_HOME:join(p,'codex'),CLAUDE_CONFIG_DIR:join(p,'claude')};
   const gerar=(args,op={})=>cli(plugin,'gerar-rpmvni',args,p,{env,...op});
   const grupo=join(p,'grupo-01.json'), matriz=join(p,'matriz-evidencias.json');
   const parcial={id:1,id_execucao:'exec1',secoes:[{numero:1,estado:'ANALISADO',evidencia:'Norma municipal'}],auditoria:'conferida'};
   gravar(join(p,'id-execucao.txt'),'exec1');
   gravar(grupo,{...parcial,motivo:'matr?cula'});
   assert.equal(gerar(['--registrar-grupo',grupo,matriz]).registrado,false);
   const stamp=new Date(),data=stamp.toISOString();
   const rollout=join(env.CODEX_HOME,'sessions',String(stamp.getFullYear()),String(stamp.getMonth()+1).padStart(2,'0'),String(stamp.getDate()).padStart(2,'0'),'rollout-ficticio-'+sessao+'.jsonl');
   const registroClaude=join(env.CLAUDE_CONFIG_DIR,'projects','teste','sessao','subagents','agent-'+sessao+'.jsonl');
   if(provedor==='claude') gravar(registroClaude,JSON.stringify({type:'assistant',cwd:p,timestamp:data,effort:'low',message:{id:'1',model:'modelo-divergente'}})+'\n');
   else if(provedor==='antigravity') gravar(join(p,'sessoes-agy',sessao+'.jsonl'),JSON.stringify({event:'init',conversation_id:sessao,init:{cwd:p,model:'modelo-divergente-low'}})+'\n');
   else gravar(rollout,[{type:'session_meta',payload:{id:sessao,cwd:p,parent_thread_id:'pai',timestamp:data}},{type:'turn_context',payload:{model:'modelo-divergente',effort:'low'}}].map(r=>JSON.stringify(r)).join('\n')+'\n');
   gravar(grupo,parcial);
   const r=gerar(['--registrar-grupo',grupo,matriz,sessao]);
   assert.match(r.avisos.join('\n'),/registro da sessão indica modelo-divergente/);
   assert.match(r.avisos.join('\n'),/seções pendentes/);
   assert.equal(JSON.parse(readFileSync(grupo)).sessao_agente,sessao);
   gravar(grupo,{...parcial,secoes:[{numero:2,estado:'ANALISADO',evidencia:'Segunda seção'}]});
   assert.equal(gerar(['--registrar-grupo',grupo,matriz]).secoes,2);
   gravar(grupo,{...parcial,id_execucao:'exec2'});
   assert.equal(gerar(['--registrar-grupo',grupo,matriz]).registrado,false);
   gravar(join(p,'grafica.json'),{});
   assert.equal(gerar(['--anotar-sessao','grafica.json',sessao]).sessao_agente,sessao);
   gerar(['--anotar-sessao'],{erro:/Uso:/});
 });

 test(plugin+' sinaliza instalação com manifestos de identidade ausentes',async t=>{
   const {montarRelatorio}=await modulo(plugin,'gerar-rpmvni'), ler=fs.readFile;
   const desviar=t.mock.method(fs,'readFile',async function(arquivo,...opcoes){
     if(/[\\/]plugin\.json$/u.test(String(arquivo))) throw Object.assign(new Error('manifesto ausente'),{code:'ENOENT'});
     return ler.call(fs,arquivo,...opcoes);
   });
   syncBuiltinESMExports();
   try { await assert.rejects(montarRelatorio(Buffer.from('{}'),{},async()=>png),/plugin.json.*não encontrado/); }
   finally {desviar.mock.restore();syncBuiltinESMExports();}
 });
}
