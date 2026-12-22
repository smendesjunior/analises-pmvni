import test from 'node:test';
import assert from 'node:assert/strict';
import { createHash, randomUUID } from 'node:crypto';
import { existsSync, readFileSync, realpathSync, renameSync, symlinkSync, linkSync, mkdirSync } from 'node:fs';
import { join } from 'node:path';
import { cli, gravar, pastaTeste, provedores } from './lacunas-apoio.mjs';
import { KIT, lerJson } from './kit.mjs';

const sha = b => createHash('sha256').update(b).digest('hex');
const png = Buffer.from('iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+jRZkAAAAASUVORK5CYII=','base64');
const linhas = (...rs) => rs.map(r => JSON.stringify(r)).join('\n') + '\n';
function projeto(arquivo) {
  const b = readFileSync(arquivo);
  for (let p = 0; b.readUInt32LE(p) === 0x04034b50;) {
    const n = b.readUInt32LE(p+18), fim = p+30+b.readUInt16LE(p+26), inicio = fim+b.readUInt16LE(p+28);
    if (b.toString('utf8',p+30,fim) === 'projeto.json') return JSON.parse(b.toString('utf8',inicio,inicio+n));
    p = inicio+n;
  }
  assert.fail('Projeto ausente do pacote');
}

function preparar(t, provedor) {
  const plugin = 'analise-'+provedor, pai = pastaTeste(t), p = join(pai,'analise');
  const plano = lerJson(join(KIT,plugin,'skills',plugin,'references','perfil-grafica.json'));
  const env = { CODEX_HOME:join(pai,'codex'), CODEX_THREAD_ID:'pai-ficticio', CLAUDE_CONFIG_DIR:join(pai,'claude') };
  const sessao = provedor==='claude' ? 'abc1234' : randomUUID();
  const salvar = (nome,dados) => gravar(join(p,nome),dados);
  const ler = nome => lerJson(join(p,nome));
  const texto = 'Página fictícia', nome = 'fonte local.pdf', resumo = sha(texto);
  salvar('id-execucao.txt','ensaio');
  salvar('vista.png',png); salvar('forma.svg','<svg/>'); salvar(nome,texto);
  gravar(join(pai,'fora','fonte.pdf'),texto);
  salvar('matriz-evidencias.json',{id_execucao:'ensaio',grupos:[],fontes_entrada:{'original.pdf':resumo}});
  salvar('dados.json',{itens:[{id:'A'}],diagrama:{planta:{imagem:'vista.png'}}});
  salvar('auditoria-final.json',{id_execucao:'ensaio',situacao:'pendente',pendencia_grafica:'Conferir manualmente a volumetria.'});
  const grafica = {id_execucao:'ensaio',...plano,sessao_agente:sessao,limitacoes:['Volumetria não verificada.'],
    planta:{origem:'terra_vetorial',situacao:'conferida',arquivo_png:'vista.png',sha256_png:sha(png),
      geometria:{arquivo:'forma.svg',sha256:sha('<svg/>')},fontes:[{arquivo:nome,sha256:resumo,pagina:1,vista:'planta'}],
      conferencia_visual:{comparacao_fontes:'Página 1',legibilidade:'Verificada',largura_mm:110}}};
  const anterior = structuredClone(grafica);
  anterior.perfil_efetivo = {...plano,sessao,fonte:'registro de teste',situacao:'confirmado'};
  anterior.planta.fontes[0].arquivo = '../fora/fonte.pdf';
  const conf = {id_execucao:'ensaio',grafica:anterior};
  const dia = new Date();
  function perfil(id=sessao, pastaDaSessao=p) {
    if (provedor==='chatgpt') {
      const pasta = join(env.CODEX_HOME,'sessions',String(dia.getFullYear()),String(dia.getMonth()+1).padStart(2,'0'),String(dia.getDate()).padStart(2,'0'));
      gravar(join(pasta,'rollout-teste-'+id+'.jsonl'),linhas(
        {type:'session_meta',payload:{id,cwd:pastaDaSessao,agent_path:'/root/grafica',parent_thread_id:env.CODEX_THREAD_ID,timestamp:dia.toISOString()}},
        {type:'turn_context',payload:{model:plano.modelo,effort:plano.esforco}}));
      return '/root/grafica';
    }
    if (provedor==='claude') {
      gravar(join(env.CLAUDE_CONFIG_DIR,'projects','teste','sessao','subagents','agent-'+id+'.jsonl'),
        linhas({type:'assistant',cwd:pastaDaSessao,timestamp:dia.toISOString(),effort:plano.esforco,message:{model:plano.modelo,id:'m',usage:{}}}));
      return 'agent-'+id+'.jsonl';
    }
    salvar('sessoes-agy/'+id+'.jsonl',linhas({event:'init',conversation_id:id,init:{cwd:pastaDaSessao,model:plano.modelo+'-'+plano.esforco}}));
    return id+'.jsonl';
  }
  grafica.sessao_agente = perfil();
  function gerar() {
    salvar('grafica.json',grafica);salvar('conferencia.json',conf);
    const r = cli(plugin,'gerar-rpmvni',['dados.json','conferencia.json','teste.rpmvni'],p,{env});
    const c = ler('conferencia.json');
    assert.deepEqual(ler('grafica.json'),grafica);
    assert.deepEqual(c.grafica.limitacoes,anterior.limitacoes);
    assert.equal(c.auditoria.pendencia_grafica,'Conferir manualmente a volumetria.');
    assert.equal(c.auditoria.situacao,'pendente');
    assert.equal(c.revisao_integral,undefined);
    const imagem = projeto(join(p,'teste.rpmvni')).documento.diagrama.planta.imagem;
    return {c,r,imagem};
  }
  function recusar(motivo) {
    const velho = conf.grafica.planta.fontes[0].arquivo;
    const {c,r,imagem} = gerar();
    assert.equal(c.grafica.planta.fontes[0].arquivo,velho);
    assert.equal(imagem,undefined);
    assert.match(r.informes.find(m=>m.startsWith('Gráfica pendente')) ?? '',motivo);
  }
  return {p,pai,nome,env,perfil,salvar,ler,grafica,conf,gerar,recusar,sessao};
}

for (const provedor of provedores) {
  test(provedor+' reconcilia somente a fonte local da sessão gráfica comprovada e mantém a ressalva',t=>{
    const f = preparar(t,provedor);
    const {c,r,imagem} = f.gerar();
    assert.equal(c.grafica.planta.fontes[0].arquivo,f.nome);
    assert.equal(c.grafica.sessao_agente,f.conf.grafica.sessao_agente);
    assert.equal(c.grafica.perfil_efetivo.sessao,c.grafica.sessao_agente);
    assert.equal(imagem,'assets/'+sha(png)+'.png');
    assert.match(r.informes.join(' '),/fonte.*reconciliada/iu);
    f.conf.grafica = c.grafica;
    const outra = f.gerar();
    assert.equal(outra.imagem,imagem);
    assert.doesNotMatch(outra.r.informes.join(' '),/fonte.*reconciliada/iu);
  });
  test(provedor+' recusa outra sessão gráfica mesmo com os mesmos bytes e perfil',t=>{
    const f = preparar(t,provedor);
    f.grafica.sessao_agente = provedor==='claude' ? 'def3456' : randomUUID();
    f.perfil(f.grafica.sessao_agente);
    f.recusar(/sessão gráfica/iu);
  });
  test(provedor+' recusa sessão gráfica em outra pasta ou numa ligação que imita nome curto',t=>{
    const f=preparar(t,provedor);
    f.perfil(f.sessao,join(f.pai,'fora'));
    f.recusar(/sessão gráfica/iu);
    const link=join(f.pai,'VISTA~1');
    symlinkSync(f.p,link,process.platform==='win32'?'junction':'dir');
    f.perfil(f.sessao,link);
    f.recusar(/sessão gráfica/iu);
  });
  test(provedor+' sem diário do agente atual não restaura uma confirmação gráfica de outra sessão',t=>{
    const f=preparar(t,provedor);
    const alheia=provedor==='claude'?'outra456':randomUUID();
    f.conf.grafica.sessao_agente=alheia;
    for (let tentativa=0; tentativa<2; tentativa++) {
      const {c,imagem}=f.gerar();
      assert.equal(imagem,undefined);
      assert.equal(c.grafica.sessao_agente,alheia);
      assert.equal(c.grafica.perfil_efetivo.sessao,alheia);
      assert.equal(c.grafica.perfil_efetivo.situacao,'nao_confirmado');
      assert.match(c.grafica.perfil_efetivo.motivo,/não encontrado/iu);
      Object.assign(f.conf,c);
    }
  });
  test(provedor+' a primeira falta de diário só se resolve após confirmação da mesma sessão',t=>{
    const f=preparar(t,provedor);
    delete f.conf.grafica.perfil_efetivo;
    const origem={chatgpt:f.env.CODEX_HOME,claude:f.env.CLAUDE_CONFIG_DIR,antigravity:join(f.p,'sessoes-agy')}[provedor];
    const reserva=join(f.pai,'diario-ainda-indisponivel');
    renameSync(origem,reserva);
    const primeiro=f.gerar();
    assert.equal(primeiro.imagem,undefined);
    assert.equal(primeiro.c.grafica.perfil_efetivo.situacao,'nao_confirmado');
    assert.equal(primeiro.c.grafica.perfil_efetivo.sessao,f.sessao);
    Object.assign(f.conf,primeiro.c);
    f.recusar(/sessão gráfica/iu);
    renameSync(reserva,origem);
    const {c,imagem}=f.gerar();
    assert.equal(c.grafica.perfil_efetivo.situacao,'confirmado');
    assert.equal(c.grafica.perfil_efetivo.sessao,f.sessao);
    assert.equal(imagem,'assets/'+sha(png)+'.png');
  });
  test(provedor+' recusa gráfico de outra execução',t=>{
    const f = preparar(t,provedor);f.grafica.id_execucao='outra';
    f.recusar(/execução/iu);
  });
  test(provedor+' uma segunda página não reaproveita a prova anterior nem conserva a imagem antiga',t=>{
    const f = preparar(t,provedor);f.conf.grafica.planta.fontes[0].arquivo=f.nome;
    f.grafica.planta.fontes[0].pagina=2;
    f.recusar(/prova gráfica/iu);
  });
  test(provedor+' recusa uma cópia local de conteúdo divergente',t=>{
    const f = preparar(t,provedor);f.salvar(f.nome,'Outra edição');
    f.recusar(/fonte|conteúdo/iu);
  });
  test(provedor+' recusa o SHA da peça que não está no inventário atual',t=>{
    const f = preparar(t,provedor);
    f.salvar('matriz-evidencias.json',{id_execucao:'ensaio',grupos:[],fontes_entrada:{'peca.pdf':sha('outra')}});
    f.recusar(/inventário/iu);
  });
}

test('não usa um caminho de agente ambíguo para atualizar a prova gráfica',t=>{
  const f=preparar(t,'chatgpt');f.perfil(randomUUID(),realpathSync.native(f.p));f.recusar(/sessão gráfica/iu);
});
test('uma sessão gráfica sem registro atual não atesta a troca de nome',t=>{
  const f=preparar(t,'chatgpt');f.env.CODEX_HOME=join(f.pai,'vazio');f.recusar(/sessão gráfica/iu);
});
test('a recusa de um alias reutilizado não grava a identidade errada para a próxima retomada',t=>{
  const f=preparar(t,'chatgpt');
  f.conf.grafica.sessao_agente=f.grafica.sessao_agente;
  f.conf.grafica.perfil_efetivo.sessao=randomUUID();
  const antiga=structuredClone(f.conf.grafica);
  const {c,imagem}=f.gerar();
  assert.equal(imagem,undefined);
  assert.deepEqual(c.grafica,antiga);
  Object.assign(f.conf,c);
  f.recusar(/sessão gráfica/iu);
});
test('a reconciliação aceita o mesmo UTF-8 com marca de ordem de bytes do gerador',t=>{
  const f=preparar(t,'chatgpt');f.salvar('dados.json','\uFEFF'+JSON.stringify(f.ler('dados.json')));
  const {c,imagem}=f.gerar();
  assert.equal(c.grafica.planta.fontes[0].arquivo,f.nome);
  assert.equal(imagem,'assets/'+sha(png)+'.png');
});
test('um modelo declarado incompatível não autoriza a troca da fonte',t=>{
  const f=preparar(t,'chatgpt');f.conf.grafica.modelo=f.grafica.modelo='outro';
  f.recusar(/sessão gráfica/iu);
});
test('a divergência restrita à planta não apaga a vista comprovada de volumetria',t=>{
  const f=preparar(t,'chatgpt'), d=f.ler('dados.json');
  d.diagrama.volumetria={imagem:'vista.png'};f.salvar('dados.json',d);
  f.conf.grafica.volumetria=structuredClone(f.grafica.planta);
  f.grafica.volumetria=structuredClone(f.grafica.planta);
  f.grafica.planta.fontes[0].pagina=3;
  f.recusar(/prova gráfica/iu);
  assert.equal(projeto(join(f.p,'teste.rpmvni')).documento.diagrama.volumetria.imagem,'assets/'+sha(png)+'.png');
});
test('a correção não muda geometria ou imagem sem comprovação dos bytes locais',t=>{
  const f=preparar(t,'chatgpt');f.salvar('forma.svg','<g/>');f.recusar(/geometria/iu);
  const g=preparar(t,'chatgpt');g.salvar('vista.png',Buffer.concat([png,Buffer.from('x')]));g.recusar(/PNG/iu);
});
test('não consulta a fonte fora da pasta nem ao avaliar a prova obsoleta',t=>{
  const f=preparar(t,'chatgpt');
  const sentinela=join(f.pai,'acesso'),outside=join(f.pai,'fora'),preload=join(f.pai,'vigia.cjs');
  gravar(preload,'const fs = require("node:fs"), path = require("node:path");\n'+
    'for(const k of ["open","readFile","stat","lstat","realpath"]){const fn=fs.promises[k];fs.promises[k]=function(a,...b){'+
    'if(typeof a==="string" && path.resolve(a).startsWith('+JSON.stringify(outside)+'))fs.writeFileSync('+JSON.stringify(sentinela)+',k);'+
    'return fn.call(this,a,...b)}};require("node:module").syncBuiltinESMExports();');
  f.env.NODE_OPTIONS='--require '+JSON.stringify(preload);
  f.grafica.planta.fontes[0].arquivo='../fora/../fora/fonte.pdf';
  f.gerar();
  assert.equal(existsSync(sentinela),false);
});
test('uma fonte idêntica em ligação externa não reconcilia a prova',t=>{
  const f=preparar(t,'chatgpt');
  symlinkSync(join(f.pai,'fora'),join(f.p,'atalho'),process.platform==='win32'?'junction':'dir');
  f.grafica.planta.fontes[0].arquivo='atalho/fonte.pdf';f.recusar(/fonte/iu);
  mkdirSync(join(f.p,'copias'));
  linkSync(join(f.pai,'fora','fonte.pdf'),join(f.p,'copias','duplicada.pdf'));
  f.grafica.planta.fontes[0].arquivo='copias/duplicada.pdf';f.recusar(/fonte/iu);
});
