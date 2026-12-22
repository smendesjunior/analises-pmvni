import assert from 'node:assert/strict';
import { spawnSync } from 'node:child_process';
import { cpSync, mkdirSync, readFileSync, existsSync } from 'node:fs';
import { dirname, join } from 'node:path';
import { pathToFileURL } from 'node:url';
import test from 'node:test';
import { cli, gravar, modulo, pastaTeste, provedores, script } from './lacunas-apoio.mjs';
import { lerJson } from './kit.mjs';

const entrada = {diagrama_no_relatorio:false};
const png = Buffer.from('iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+jRZkAAAAASUVORK5CYII=', 'base64');
const antigo = {nota:'[DD/MM/AAAA]',planta:{imagem:'desenho-antigo.png'},volumetria:{imagem:'volume-antigo.png'},
  chamadas:[{ancora:'altura',texto:'Altura de 99 m'}]};
const grafica = {id_execucao:'execucao-anterior',modelo:'anterior',limitacoes:['Apenas um teste.']};
const zona = 'Zona simulada';
const consulta = {situacao:'CONSULTADA',resultado:'CANDIDATO',fonte:'Camada de testes',feicao:0,
  buscas:Object.fromEntries(['nome_e_identificadores','bci','endereco','inscricao','geometria'].map(k=>[k,'Sem confirmação.']))};
const localizacao = {subtitulo:'Lote',texto:'Falta confirmar o vínculo.',situacao:'A_CONFIRMAR',
  fonte:'Prancha de teste.',origem_grafica:'mapa_nativo',dados:['a','b','c'].map(rotulo=>({rotulo,valor:'Em exame.'}))};
const alertaGrafico = /diagrama|esquema (?:padrão|nativo)|vista (?:planta|volumetria)|gráfica pendente|grafica\.json|agente gráfico/iu;

function pacote(arquivo) {
  const partes = new Map(), b = Buffer.from(arquivo);
  for(let p=0;b.readUInt32LE(p)===0x04034b50;) {
    const n=b.readUInt32LE(p+18), fim=p+30+b.readUInt16LE(p+26), inicio=fim+b.readUInt16LE(p+28);
    partes.set(b.toString('utf8',p+30,fim),b.subarray(inicio,inicio+n));
    p=inicio+n;
  }
  return {doc:JSON.parse(partes.get('projeto.json')).documento,partes};
}

for(const provedor of provedores) {
  const plugin = 'analise-'+provedor;

  test(plugin+' omite só a composição na montagem e conserva a auditoria da mesma execução',async t=>{
    const {montar} = await modulo(plugin,'montar-dados');
    const p = pastaTeste(t), salvar = (f,v)=>gravar(join(p,f),v);
    salvar('entrada-editor.json','\uFEFF'+JSON.stringify(entrada));
    salvar('id-execucao.txt','ensaio');
    salvar('itens-grupo-06.json',{grupo:6,id_execucao:'ensaio',itens:[{id:'I6',secao:8,titulo:'Índices',situacao:'ATENDE'}],
      blocos:{indices:{zona,linhas:[]},diagrama:antigo}});
    salvar('dados-base.json',{localizacao,diagrama:{nota:'Versão da capa'},grafica});
    const auditoria = {id_execucao:'ensaio',situacao:'pendente',objecoes_registradas:[{id:'I6',texto:'Conferir fonte da área.'}]};
    salvar('conferencia.json',{auditoria,grafica,diagrama:antigo,consulta_qgis:consulta});
    salvar('grafica.json',grafica);
    const resultado = await montar(p);
    const dados=lerJson(join(p,'dados.json')), conf=lerJson(join(p,'conferencia.json'));
    assert.ok(!Object.hasOwn(dados,'diagrama'));
    assert.ok(!Object.hasOwn(dados,'grafica'));
    assert.equal(dados.indices.linhas.length,6);
    assert.equal(dados.indices.zona,zona);
    assert.ok(!JSON.stringify(dados.indices).includes('99 m'));
    assert.deepEqual(dados.localizacao,localizacao);
    assert.ok(!Object.hasOwn(conf,'grafica'));
    assert.deepEqual(conf.auditoria,auditoria);
    assert.ok(!Object.hasOwn(conf,'diagrama'));
    assert.deepEqual(conf.consulta_qgis,consulta);
    assert.deepEqual(lerJson(join(p,'grafica.json')),grafica);
    assert.doesNotMatch(resultado.informes.join(' '),alertaGrafico);
    assert.deepEqual(lerJson(join(p,'itens-grupo-06.json')).blocos.diagrama,antigo);
  });

  test(plugin+' emite sem ler ficha ou PNG gráfico antigos e mantém o mapa e a revisão',async t=>{
    const {gerar} = await modulo(plugin,'gerar-rpmvni');
    const p=pastaTeste(t), arq=f=>join(p,f);
    gravar(arq('entrada-editor.json'),entrada);
    gravar(arq('grafica.json'),'{ilegível');
    const dados = {itens:[{id:'I6',titulo:'Altura',situacao:'ATENDE'}],diagrama:antigo,grafica,indices:{zona,linhas:[]},localizacao};
    gravar(arq('dados.json'),dados);
    gravar(arq('conferencia.json'),{grafica,diagrama:antigo,consulta_qgis:consulta});
    gravar(arq('auditoria-final.json'),{situacao:'pendente',objecoes_registradas:[{id:'I6',texto:'Rever o afastamento.'}]});
    const r=await gerar(arq('dados.json'),arq('conferencia.json'),arq('teste.rpmvni'));
    const {doc,partes}=pacote(readFileSync(arq('teste.rpmvni')));
    const conf=lerJson(arq('conferencia.json'));
    assert.ok(!Object.hasOwn(doc,'diagrama'));
    assert.ok(!Object.hasOwn(doc,'grafica'));
    assert.ok(!Object.hasOwn(conf,'grafica'));
    assert.ok(!Object.hasOwn(doc._conferencia_chatgpt,'grafica'));
    assert.ok(!Object.hasOwn(doc._conferencia_chatgpt,'diagrama'));
    assert.deepEqual(conf.consulta_qgis,consulta);
    assert.equal(doc.localizacao.origem_grafica,'mapa_nativo');
    assert.equal(conf.auditoria.situacao,'pendente');
    assert.match(JSON.stringify(doc.itens)+JSON.stringify(r.avisos),/Rever o afastamento/iu);
    assert.doesNotMatch(JSON.stringify([r.informes,r.avisos,doc.itens]),alertaGrafico);
    assert.equal(r.imagens,0);
    assert.equal(readFileSync(arq('grafica.json'),'utf8'),'{ilegível');
    assert.deepEqual(partes.get('original/recebido.json'),readFileSync(arq('dados.json')));
  });

  test(plugin+' o modo sem vistas não encobre uma figura, lacunas da zona ou problemas de auditoria',async()=>{
    const {montarRelatorio}=await modulo(plugin,'gerar-rpmvni');
    const {conferirPublicacao}=await modulo(plugin,'conferir-publicacao');
    const registro={grafica,consulta_qgis:consulta};
    const dados={itens:[{id:'I1'}],localizacao,diagrama:antigo,indices:{linhas:[{nome:'Área',situacao:'PENDENTE'}]},
      figuras:[{id:'F1',imagem:'figura.png',prancha:'01',titulo:'Detalhe',fonte:'Teste',
        notas:[{elemento:'Recuo',itens:'01',texto:'Recuo'}],
        marcacoes:[{tipo:'seta',alvo:[0.5,0.5],lado:'direita',altura:0.5,numero:1}]}]};
    const avisos=[],lidas=[];
    const r=await montarRelatorio(Buffer.from(JSON.stringify(dados)),registro,async nome=>{
      lidas.push(nome); return png;
    },{entradaEditor:entrada,avisos});
    const {doc}=pacote(r.bytes);
    assert.deepEqual(lidas,['figura.png']);
    assert.match(doc.figuras[0].imagem,/^assets\/[0-9a-f]{64}\.png$/u);
    assert.equal(r.imagens,1);
    const texto=avisos.map(a=>a.mensagem).join('\n');
    assert.match(texto,/zona/iu);
    assert.match(texto,/Figura 1/iu);
    assert.match(texto,/auditoria/iu);
    assert.doesNotMatch(texto,alertaGrafico);
    assert.deepEqual(registro.grafica,grafica);
    const sem = {indices:dados.indices};
    assert.ok(conferirPublicacao(sem).some(s=>alertaGrafico.test(s)));
    assert.ok(!conferirPublicacao(sem,entrada).some(s=>alertaGrafico.test(s)));
  });

  test(plugin+' só o false booleano do manifesto desliga as vistas e o arquivo gráfico continua opcional',async t=>{
    const {montar}=await modulo(plugin,'montar-dados');
    const {gerar}=await modulo(plugin,'gerar-rpmvni');
    const p=pastaTeste(t), arq=f=>join(p,f);
    gravar(arq('dados-base.json'),{diagrama:{nota:'Rótulos de teste'},diagrama_no_relatorio:false});
    gravar(arq('itens-grupo-06.json'),{grupo:6,itens:[{id:'I6',titulo:'Índices',situacao:'ATENDE'}]});
    for(const op of [undefined,{}, {diagrama_no_relatorio:true},{diagrama_no_relatorio:'false'},
      {diagrama_no_relatorio:null},{diagrama_no_relatorio:0},{config:entrada},'{inválido',entrada]) {
      if(op!==undefined) gravar(arq('entrada-editor.json'),op);
      await montar(p);
      const com=op!==entrada;
      const dados=lerJson(arq('dados.json'));
      assert.equal(Object.hasOwn(dados,'diagrama'),com);
      const r=await gerar(arq('dados.json'),arq('conferencia.json'),arq('teste.rpmvni'));
      const {doc}=pacote(readFileSync(arq('teste.rpmvni')));
      assert.equal(Object.hasOwn(doc,'diagrama'),com);
      assert.equal(existsSync(arq('grafica.json')),false);
      if(!com)assert.doesNotMatch(JSON.stringify([doc.itens,r.avisos]),alertaGrafico);
    }
  });

  test(plugin+' G6 conserva as seis linhas e G7 não recebe tarefa gráfica',t=>{
    const p=pastaTeste(t);
    gravar(join(p,'id-execucao.txt'),'ensaio');
    const g6=()=>cli(plugin,'conferir-grupo',['6','--roteiro'],p).arquivos['itens-grupo-06.json'].blocos;
    const contexto=n=>cli(plugin,'contexto-grupo',[String(n)],p,{texto:true});
    assert.equal(g6().diagrama.chamadas.length,6);
    assert.match(contexto(6),/blocos\.diagrama/u);
    gravar(join(p,'entrada-editor.json'),entrada);
    const ficha=g6();
    assert.ok(!Object.hasOwn(ficha,'diagrama'));
    assert.equal(ficha.indices.linhas.length,6);
    assert.doesNotMatch(contexto(6),/blocos\.diagrama|seis chamadas do diagrama|zona e chamadas/iu);
    assert.match(contexto(6),/blocos\.indices/u);
    assert.doesNotMatch(contexto(7),/blocos\.diagrama|seis chamadas do diagrama/iu);
  });

  test(plugin+' aguarda as 15 fichas e só pede gráfica no fluxo com diagrama',t=>{
    const p=pastaTeste(t);
    const refs=join(dirname(script(plugin,'etapas')),'..','references');
    const plano=lerJson(join(refs,'grupos.json'));
    const {ocorrencias}=lerJson(join(refs,'ocorrencias-frequentes.json'));
    const id_execucao='simulacao';
    const grupos=plano.map(({id,secoes})=>({id,id_execucao,auditoria:'conferida',evidencias_usadas:['fonte'],
      secoes:secoes.map(numero=>({numero,estado:'ANALISADO',evidencia:'Prancha fictícia p. 1'}))}));
    gravar(join(p,'id-execucao.txt'),id_execucao);
    gravar(join(p,'matriz-evidencias.json'),{id_execucao,grupos,evidencias:{fonte:{pagina:1}}});
    for(const nome of ['inventario-pecas','consulta-qgis','transcricao-pranchas'])
      gravar(join(p,nome+'.json'),{id_execucao,fonte:'Simulação'});
    for(const {id} of plano) gravar(join(p,'itens-grupo-'+String(id).padStart(2,'0')+'.json'),
      {grupo:id,id_execucao,itens:ocorrencias.filter(o=>o.grupo_dono===id).map(o=>({id:o.id}))});
    const antigo=cli(plugin,'etapas',[],p);
    assert.equal(antigo.confirmados,15);
    assert.match(antigo.acao,/gráfica/iu);
    gravar(join(p,'entrada-editor.json'),entrada);
    const atual=cli(plugin,'etapas',[],p);
    assert.equal(atual.confirmados,15);
    assert.doesNotMatch(atual.acao,/gráfica/iu);
    assert.match(atual.acao,/auditor/iu);
  });
}

test('Terra, Sol e Astra recebem a mesma tarefa de mérito do G6 em cópias mínimas',t=>{
  const p=pastaTeste(t), plugin='analise-chatgpt';
  const pasta=dirname(script(plugin,'contexto-grupo'));
  mkdirSync(join(p,plugin,'skills',plugin,'scripts'),{recursive:true});
  const destino=join(p,plugin,'skills',plugin);
  cpSync(join(pasta,'..','references'),join(destino,'references'),{recursive:true});
  for(const nome of ['contexto-grupo','roteiro']) cpSync(script(plugin,nome),join(destino,'scripts',nome+'.mjs'));
  const grupos=join(destino,'references','grupos.json'), plano=lerJson(grupos);
  gravar(join(p,'entrada-editor.json'),entrada);
  for(const modelo of ['gpt-6.1-terra','gpt-6.2-sol','gpt-6.3-astra']){
    gravar(grupos,plano.map(g=>({...g,modelo})));
    const r=spawnSync(process.execPath,[join(destino,'scripts','contexto-grupo.mjs'),'6'],{cwd:p,encoding:'utf8',windowsHide:true});
    assert.equal(r.status,0,r.stderr);
    assert.match(r.stdout,/blocos\.indices/u);
    assert.match(r.stdout,/seis linhas/u);
    assert.match(r.stdout,/área computável e CA/u);
    assert.doesNotMatch(r.stdout,/blocos\.diagrama|seis chamadas do diagrama/iu);
  }
});

test('Antigravity dispensa apenas o pedido gráfico explícito e não cria sessão ou prova',t=>{
  const p=pastaTeste(t),simulador=join(p,'interceptar.mjs');
  gravar(simulador,"import cp from 'node:child_process';import {syncBuiltinESMExports} from 'node:module';cp.spawn=cp.spawnSync=()=>{throw Error('Sessão simulada bloqueada')};syncBuiltinESMExports();");
  const env={PMVNI_AGY:process.execPath,NODE_OPTIONS:'--import='+pathToFileURL(simulador).href};
  const executar=(args,opcoes)=>cli('analise-antigravity','delegar',args,p,{env,...opcoes});
  gravar(join(p,'entrada-editor.json'),entrada);
  const resposta=executar(['grafico','vistas']);
  assert.equal(resposta.situacao,'dispensado');
  assert.ok(!resposta.sessao);
  assert.ok(!existsSync(join(p,'grafica.json')) && !existsSync(join(p,'sessoes-agy')));
  executar(['auditor','lote-1'],{erro:/Sessão simulada bloqueada/u});
  gravar(join(p,'entrada-editor.json'),{diagrama_no_relatorio:'false'});
  executar(['grafico','vistas'],{erro:/Sessão simulada bloqueada/u});
});
