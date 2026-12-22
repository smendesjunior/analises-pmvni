import assert from 'node:assert/strict';
import { createHash } from 'node:crypto';
import { copyFileSync, existsSync, readFileSync, readdirSync, renameSync, rmSync, symlinkSync } from 'node:fs';
import { basename, dirname, join, relative } from 'node:path';
import test from 'node:test';
import { cli, gravar, modulo, pastaTeste, provedores, script } from './lacunas-apoio.mjs';
import { lerJson } from './kit.mjs';

const hash = b => createHash('sha256').update(b).digest('hex');
const outroPng = Buffer.from('iVBORw0KGgoAAAANSUhEUgAAAAIAAAACCAIAAAD91JpzAAAAEklEQVR4nGP4z8DAwPCfAUIBABvyA/3MQfc+AAAAAElFTkSuQmCC','base64');
const plugins = provedores.map(p=>'analise-'+p);

// Duas páginas com desenhos distintos, sem anexos reais nem sessões de IA.
function prancha(largura,dimensoes='120 100') {
  const desenho = n => {
    const s = '0 0 1 rg '+n+' 5 '+largura+' 10 re f\n';
    return '<< /Length '+s.length+' >>\nstream\n'+s+'endstream';
  };
  const pagina = k => '<< /Type /Page /Parent 2 0 R /MediaBox [0 0 '+dimensoes+'] /Resources <<>> /Contents '+k+' 0 R >>';
  const objetos = ['<< /Type /Catalog /Pages 2 0 R >>','<< /Type /Pages /Kids [3 0 R 4 0 R] /Count 2 >>',
    pagina(5),pagina(6),desenho(5),desenho(25)];
  let pdf='%PDF-1.4\n';
  const posicoes=['0000000000 65535 f '];
  for (const [i,objeto] of objetos.entries()) {
    posicoes.push(String(pdf.length).padStart(10,'0')+' 00000 n ');
    pdf+=(i+1)+' 0 obj\n'+objeto+'\nendobj\n';
  }
  return Buffer.from(pdf+'xref\n0 7\n'+posicoes.join('\n')+'\ntrailer\n<< /Size 7 /Root 1 0 R >>\nstartxref\n'+pdf.length+'\n%%EOF\n');
}

function cenario(t,plugin,dimensoes) {
  const base=pastaTeste(t), pasta=join(base,'execucao');
  const refs=join(dirname(script(plugin,'conferir-grupo')),'..','references');
  const plano=lerJson(join(refs,'grupos.json')).find(g=>g.id===10);
  const {ocorrencias}=lerJson(join(refs,'ocorrencias-frequentes.json'));
  const pecas=['térreo.pdf','corte.pdf'].map((relativo,i)=>{
    const caminho=join(base,'anexos',relativo), dados=prancha(20+i,dimensoes);
    gravar(caminho,dados);
    return {caminho,relativo,sha256:hash(dados)};
  });
  const entrada={leitura_dirigida_ia:true,pecas};
  const id_execucao='ensaio';
  const fontes=Object.fromEntries(pecas.map(p=>[p.relativo,p.sha256]));
  const fonte={arquivo:pecas[0].relativo,pagina:1,local:'Soleira da entrada',recorte:''};
  const evidencia='Planta do térreo, p. 1, soleira.';
  const origem={...fonte,sha256:pecas[0].sha256};
  const matriz={id_execucao,grupos:[],fontes_entrada:{...fontes},evidencias:{
    nivel:{grupo:1,tipo:'medido',significado:'Nível da soleira',valor:0,unidade:'m',fonte:origem}}};
  const secao={numero:17,exame:'concluido',estado:'ANALISADO',evidencia,lacunas:[],provas:['nivel']};
  const comum={id:'OF-ROTA-ACESSIVEL',secao:17,situacao:'ATENDE',evidencia};
  const achado={...comum,fato:'Soleira cotada.',criterio:'Confronto de níveis.',fonte:{...fonte}};
  const item={...comum,titulo:'Entrada',verificacao:'Soleira de nível.',referencia:evidencia,
    providencia:'Sem ajuste.',base_legal:'Referência fictícia.',fonte:{...fonte}};
  const g={id:10,id_execucao,auditoria:'conferida',secoes:[secao],achados:[achado],
    evidencias_usadas:['nivel'],pecas_usadas:[pecas[0].relativo]};
  const listaItens={grupo:10,id_execucao,itens:[item]};
  const salvar=()=>{
    for (const [nome,dados] of Object.entries({'entrada-editor':entrada,'matriz-evidencias':matriz,
      'grupo-10':g,'itens-grupo-10':listaItens})) gravar(join(pasta,nome+'.json'),dados);
  };
  gravar(join(pasta,'id-execucao.txt'),id_execucao);
  const preparar=(args,erro)=>{
    salvar();
    return cli(plugin,'preparar-peca',args,pasta,{erro});
  };
  const usar=(caminho)=>{
    for (const f of [item.fonte,achado.fonte,origem]) f.recorte=caminho;
  };
  const verificar=()=>{salvar();return cli(plugin,'conferir-grupo',['10'],pasta);};
  const ler=async()=>{
    const {conferirLeitura}=await modulo(plugin,'leitura-dirigida');
    return conferirLeitura({plano,g,listaItens,ocorrencias,existe:id=>Object.hasOwn(matriz.evidencias,id),fontes,matriz,pasta});
  };
  return {pasta,base,entrada,pecas,fontes,g,listaItens,matriz,secao,origem,item,achado,preparar,usar,verificar,ler,salvar};
}

test('as três variantes usam a mesma leitura, preparação e integração',()=>{
  for (const arquivo of ['leitura-dirigida','preparar-peca','conferir-grupo','etapas']) {
    const versoes=plugins.map(p=>hash(readFileSync(script(p,arquivo))));
    assert.equal(new Set(versoes).size,1,arquivo);
  }
});

function porSecao(t,plugin,dimensoes) {
  const f=cenario(t,plugin,dimensoes);
  f.entrada.leitura_por_secao_ia=true;
  f.achado.provas=['nivel'];
  f.matriz.atribuicoes={};
  f.prova=f.matriz.evidencias.nivel;
  Object.assign(f.prova,{ocorrencia:f.achado.id,grupo:10});
  f.inventario={id_execucao:f.g.id_execucao,paginacao_incerta:[],versao_leitura:2,
    paginas:f.pecas.flatMap((p,i)=>[1,2].map(pagina=>({peca:i+1,sha256:p.sha256,pagina,leitura:'ia',
      legibilidade:'legivel',id_sessao:'ab43554d-4444-1111-a012-ef0123456789',
      leitura_documental:'A soleira está no nível do hall.',evidencia:'Entrada principal.'})))};
  f.inventariar=()=>gravar(join(f.pasta,'inventario-vistas-ia.json'),f.inventario);
  f.inventariar();
  f.registrar=pedido=>{
    f.salvar();
    gravar(join(f.pasta,'provas-10.json'),pedido);
    return cli(plugin,'conferir-grupo',['10','--registrar'],f.pasta);
  };
  return f;
}

function sessao(t,plugin) {
  const f=porSecao(t,plugin);
  const pg=f.inventario.paginas[0];
  Object.assign(pg,{tipo:'prancha',versao:'proposta'});
  f.inventariar();
  const codigo='1ab6360f-315c-44e0-addb-ed50429d8d9f';
  f.registro={grupo:10,id_execucao:f.g.id_execucao,sessao:codigo,regioes:[]};
  f.anotar=()=>gravar(join(f.pasta,'leitura-ia-10.json'),f.registro);
  f.anotar();
  f.ia=f.prova.origem_ia={pagina:'P1_1',sessao:codigo,sessao_pagina:pg.id_sessao,versao:pg.versao,
    classe:pg.tipo,sha256_pdf:pg.sha256,sha256_png:null,caixa:null,natureza:'constatacao',paginas_examinadas:[]};
  f.imagem=(inteira=false)=>{
    const arquivo=f.preparar([pg.sha256,'pagina','1','72',...(inteira?[]:['0','0','30','30'])]).arquivo;
    f.usar(arquivo);
    const hash_png=hash(readFileSync(arquivo));
    const caixa=inteira?[]:[0,0,250,300];
    f.registro.regioes=[{arquivo,estado:'lida',hash_png,peca:1,pagina:1,alvo:'entrada',sessao:codigo,caixa}];
    Object.assign(f.ia,{classe:'entrada',caixa,sha256_png:hash_png});
    f.anotar();
  };
  return f;
}

for (const plugin of plugins) {
  test(plugin+' liga prova ao registro de entrega da sessão, ao PDF, à página e ao recorte lido',t=>{
    const f=sessao(t,plugin);
    assert.equal(f.verificar().ok,true);
    for(const mudanca of [{sessao:f.ia.sessao_pagina},{sessao_pagina:f.ia.sessao},{versao:'anterior'},
      {classe:'outra'},{pagina:'P1_2'},{sha256_pdf:f.pecas[1].sha256}]) {
      const anterior={...f.ia};
      Object.assign(f.ia,mudanca);
      assert.equal(f.verificar().ok,false,JSON.stringify(mudanca));
      Object.assign(f.ia,anterior);
    }
    f.imagem();
    assert.equal(f.verificar().ok,true);
    assert.deepEqual(f.registrar({nivel:structuredClone(f.prova)}).confirmadas,['nivel']);
    const corrigida=structuredClone(f.prova);
    corrigida.origem_ia.natureza='contraprova';
    assert.deepEqual(f.registrar({nivel:corrigida}).confirmadas,[]);
    const vista=f.registro.regioes[0];
    for(const mudanca of [{estado:'regiao_errada'},{estado:'ilegivel'},{sessao:f.ia.sessao_pagina},
      {caixa:[10,10,3,3]},{hash_png:'d'.repeat(64)},{arquivo:''},{pagina:2},{peca:2},{alvo:'outra'}]) {
      f.registro.regioes=[{...vista,...mudanca}];
      f.anotar();
      assert.equal(f.verificar().ok,false,JSON.stringify(mudanca));
    }
    f.registro.regioes=[];
    f.anotar();
    const r=f.registrar({outra:f.prova});
    assert.deepEqual(r.confirmadas,[]);
    assert.match(r.pendencias.join(' '),/outra.+sessão/iu);
    f.registro.regioes=[vista];
    f.registro.id_execucao='antiga';
    f.anotar();
    assert.equal(f.verificar().ok,false);
    f.entrada.leitura_por_secao_ia=false;
    assert.equal(f.verificar().ok,true);
  });

  test(plugin+' verifica as páginas declaradas na busca e exige a folha inteira só quando a cobertura falhou',t=>{
    const f=sessao(t,plugin);
    f.item.situacao=f.achado.situacao='NAO_COMPROVADO';
    Object.assign(f.secao,{exame:'sem_vista',estado:'NÃO VERIFICÁVEL',lacunas:['Falta o corte de entrada.']});
    Object.assign(f.ia,{natureza:'busca',paginas_examinadas:['P1_1','P1_2']});
    assert.equal(f.verificar().ok,true);
    for(const codigos of [[],['P1_2'],['P1_1','P1_8'],['P1_1','P2_0'],['P1_1','P1_1']]) {
      f.ia.paginas_examinadas=codigos;
      assert.equal(f.verificar().ok,false,JSON.stringify(codigos));
    }
    f.ia.paginas_examinadas=['P1_1','P1_2'];
    f.ia.natureza='constatacao';
    assert.equal(f.verificar().ok,false);
    f.ia.natureza='busca';
    f.inventario.paginas[1].leitura='pendente';
    f.inventariar();
    assert.match(f.verificar().pendencias.join(' '),/P1_2|página 2/iu);
    f.ia.paginas_examinadas=['P1_1'];
    assert.equal(f.verificar().ok,true);
    f.imagem();
    f.inventario.paginacao_incerta=[1];
    f.inventariar();
    assert.match(f.verificar().pendencias.join(' '),/inteira/iu);
    f.imagem(true);
    assert.equal(f.verificar().ok,true);
  });
  test(plugin+' vincula as provas à ocorrência na própria seção só com a opção explícita',t=>{
    const f=porSecao(t,plugin);
    assert.equal(f.verificar().ok,true);
    f.achado.provas=[];
    for (const modo of [undefined,false,'true',1]) {
      f.entrada.leitura_por_secao_ia=modo;
      assert.equal(f.verificar().ok,true);
    }
    f.entrada.leitura_por_secao_ia=true;
    f.salvar();
    const guia=cli(plugin,'conferir-grupo',['10','--roteiro'],f.pasta);
    assert.deepEqual(guia.exemplo_achado.provas,[]);
    assert.match(guia.orientacao,/ocorrencia/u);
    for (const mudar of [
      x=>delete x.achado.provas, x=>x.achado.provas=[],x=>x.achado.provas=['nivel','nivel'],
      x=>x.achado.provas=['inexistente'],x=>x.secao.provas=[],x=>x.g.evidencias_usadas=[],
      x=>delete x.prova.ocorrencia,x=>x.prova.ocorrencia='OF-ART',x=>x.origem.pagina=2,
      x=>Object.assign(x.origem,{arquivo:x.pecas[1].relativo,sha256:x.pecas[1].sha256}),
      x=>x.item.fonte.pagina=x.achado.fonte.pagina=x.origem.pagina=3,
      x=>x.item.titulo='—',x=>x.prova.tipo='normativo'
    ]) {
      const caso=porSecao(t,plugin);
      mudar(caso);
      const r=caso.verificar();
      assert.equal(r.ok,false,String(mudar));
      assert.equal(r.leitura.ocorrencias_conferidas,0,String(mudar));
      assert.match(r.pendencias.join(' '),/OF-ROTA-ACESSIVEL/u,String(mudar));
    }
  });

  test(plugin+' permite vistas complementares, exige coincidência da principal e detecta troca de PNG na mesma folha',t=>{
    const f=porSecao(t,plugin);
    const png=x=>f.preparar([f.pecas[0].sha256,'pagina','1','72',x,'0','30','30']).arquivo;
    f.usar(png('5'));
    const outro=png('20');
    f.item.fonte.recorte=f.achado.fonte.recorte=outro;
    const troca=f.verificar();
    assert.equal(troca.ok,false);
    assert.match(troca.pendencias.join(' '),/OF-ROTA-ACESSIVEL.+recorte/iu);
    f.matriz.evidencias.segunda={...f.prova,fonte:{...f.origem,recorte:outro}};
    for (const lista of [f.achado.provas,f.g.evidencias_usadas,f.secao.provas]) lista.push('segunda');
    assert.equal(f.verificar().ok,true);
    f.prova.ocorrencia='OF-ART';
    assert.equal(f.verificar().ok,false);
    f.achado.provas=['segunda'];
    assert.equal(f.verificar().ok,true);
  });

  test(plugin+' distingue falha de leitura da ausência documental e aceita contraprova localizada',t=>{
    const f=porSecao(t,plugin);
    f.inventario.paginas[0].leitura='pendente';
    f.inventariar();
    f.item.situacao=f.achado.situacao='NAO_COMPROVADO';
    for(const exame of ['concluido','com_lacunas','sem_vista']) {
      Object.assign(f.secao,{exame,estado:exame==='sem_vista'?'NÃO VERIFICÁVEL':'ANALISADO',
        lacunas:exame==='concluido'?[]:['Faltou a cota do patamar na página consultada.']});
      const r=f.verificar();
      assert.equal(r.ok,false,exame);
      assert.match(r.pendencias.join(' '),/página 1.+leitura|leitura.+página 1/iu);
    }
    f.usar(f.preparar([f.pecas[0].sha256,'pagina','1','72']).arquivo);
    const lida=f.verificar();
    assert.equal(lida.ok,true,JSON.stringify(lida));
    assert.equal(lida.leitura.cobertura_inventario.sem_leitura,1);
    f.usar('');
    f.inventario.paginas[0].leitura='ia';
    f.inventario.paginas[3].leitura='pendente';
    f.inventario.paginacao_incerta=[2];
    f.inventariar();
    const outra=f.verificar();
    assert.equal(outra.ok,true);
    assert.deepEqual(outra.leitura.cobertura_inventario,{paginas:4,sem_leitura:1,parciais:0,paginacao_incerta:1});
    assert.match(outra.avisos.join(' '),/cobertura/iu);
    f.matriz.grupos=[f.g]; f.salvar();
    const fila=cli(plugin,'etapas',['--todas'],f.pasta);
    assert.deepEqual(fila.cobertura_inventario,outra.leitura.cobertura_inventario);
    assert.ok(fila.avisos_cobertura.length);
    assert.equal(fila.pronto_para_montar,false);
    f.inventario.paginacao_incerta=[1];
    f.inventariar();
    assert.match(f.verificar().pendencias.join(' '),/página 1 com paginação incerta/iu);
    f.inventario.paginacao_incerta=[];
    f.inventario.paginas[0].legibilidade='ilegivel';
    f.inventariar();
    assert.equal(f.verificar().ok,false);
  });

  test(plugin+' recusa inventário ausente, antigo, contraditório ou de PDF diferente',t=>{
    for (const mudar of [i=>delete i.versao_leitura,i=>i.versao_leitura='2',i=>i.versao_leitura=1,
      i=>i.id_execucao='anterior',i=>i.paginas[0].sha256='f'.repeat(64),
      i=>i.paginas.push(i.paginas[0]),i=>i.paginas[0].peca=4,i=>i.paginas=[],i=>i.paginas[0].pagina=0]) {
      const f=porSecao(t,plugin);
      mudar(f.inventario);f.inventariar();
      const r=f.verificar();
      assert.equal(r.ok,false,String(mudar));
      assert.match(r.pendencias.join(' '),/invent[aá]rio/iu);
    }
    const f=porSecao(t,plugin);
    rmSync(join(f.pasta,'inventario-vistas-ia.json'));
    assert.equal(f.verificar().ok,false);
    f.entrada.leitura_por_secao_ia=false;
    assert.equal(f.verificar().ok,true);
  });

  test(plugin+' distingue duas ocorrências da mesma seção e duas leituras da mesma vista',t=>{
    const f=porSecao(t,plugin);
    const temas=['OF-VAGAS','OF-ACESSO-RAMPA-VEICULOS'];
    const provas=['vaga','rampa'];
    f.secao.numero=18;
    f.secao.provas=f.g.evidencias_usadas=provas;
    f.g.id=f.listaItens.grupo=11;
    f.g.achados=temas.map((id,k)=>({...f.achado,secao:18,id,provas:[provas[k]]}));
    f.listaItens.itens=temas.map((id,k)=>({...f.item,secao:18,id,titulo:'Entrada · '+provas[k]}));
    f.matriz.evidencias=Object.fromEntries(provas.map((k,i)=>[k,{...f.prova,grupo:11,ocorrencia:temas[i]}]));
    const conferir=()=>{
      f.salvar();
      gravar(join(f.pasta,'grupo-11.json'),f.g);
      gravar(join(f.pasta,'itens-grupo-11.json'),f.listaItens);
      return cli(plugin,'conferir-grupo',['11'],f.pasta);
    };
    assert.equal(conferir().ok,true);
    f.g.achados[1].provas=['vaga'];
    const r=conferir();
    assert.equal(r.ok,false);
    assert.equal(r.leitura.ocorrencias_conferidas,1);
    assert.match(r.pendencias.join(' '),/OF-ACESSO-RAMPA-VEICULOS/u);
    f.g.achados[0].provas=['rampa'];
    assert.equal(conferir().leitura.ocorrencias_conferidas,0);
  });

  test(plugin+' exige leitura atribuída à IA no inventário 2 e confere a página das provas indiretas',t=>{
    for(const alteracao of [{leitura_documental:''},{evidencia:'—'},{id_sessao:'falso'},
      {id_sessao:'00000000-0000-0000-0000-000000000000'}]) {
      const f=porSecao(t,plugin);
      Object.assign(f.inventario.paginas[0],alteracao);
      f.inventariar();
      assert.equal(f.verificar().ok,false,JSON.stringify(alteracao));
    }
    const f=porSecao(t,plugin);
    f.matriz.evidencias.medida={...f.prova,fonte:{...f.origem,pagina:9}};
    f.matriz.evidencias.conta={tipo:'calculado',grupo:10,significado:'Diferença de cotas',
      operacao:'subtrair',depende_de:['medida'],valor:0};
    f.secao.provas.push('conta');
    f.g.evidencias_usadas.push('conta');
    assert.match(f.verificar().pendencias.join(' '),/medida.+página 9/u);
    f.matriz.evidencias.medida.fonte.pagina=2;
    assert.equal(f.verificar().ok,true);
  });

  test(plugin+' não aceita lacuna em seção sem ocorrência nem localização da busca',t=>{
    const f=porSecao(t,plugin);
    f.g.id=f.listaItens.grupo=13;
    f.g.achados=[]; f.listaItens.itens=[];
    Object.assign(f.secao,{numero:22,estado:'NÃO VERIFICÁVEL',exame:'sem_vista',provas:[],lacunas:['Falta detalhe de ligação.']});
    const conferir=()=>{
      f.salvar();
      gravar(join(f.pasta,'grupo-13.json'),f.g);
      gravar(join(f.pasta,'itens-grupo-13.json'),f.listaItens);
      return cli(plugin,'conferir-grupo',['13'],f.pasta);
    };
    assert.match(conferir().pendencias.join(' '),/Seção 22.+busca/iu);
    f.secao.provas=['nivel'];
    delete f.prova.ocorrencia;
    assert.equal(conferir().ok,true);
    Object.assign(f.secao,{estado:'ANALISADO',exame:'concluido',lacunas:[]});
    f.matriz.evidencias.norma={tipo:'normativo',significado:'Norma de ensaio',valor:3,
      fonte:{arquivo:'regra externa',local:'item 3',sha256:'c'.repeat(64)}};
    f.g.evidencias_usadas.push('norma');
    f.secao.provas=['norma'];
    assert.match(conferir().pendencias.join(' '),/Seção 22.+anexo/iu);
    f.secao.provas.push('nivel');
    assert.equal(conferir().ok,true);
  });

  test(plugin+' mantém leitura localizada de página parcial e explicita a cobertura mesmo havendo recorte',t=>{
    const f=porSecao(t,plugin);
    Object.assign(f.inventario.paginas[0],{legibilidade:'parcial',limitacao:'Carimbo incompleto.'});
    f.inventariar();
    const sem=f.verificar();
    assert.equal(sem.ok,true);
    assert.equal(sem.leitura.cobertura_inventario.parciais,1);
    assert.match(sem.avisos.join(' '),/parci/iu);
    f.usar(f.preparar([f.pecas[0].sha256,'pagina','1','72','0','0','30','30']).arquivo);
    f.inventario.paginacao_incerta=[1];
    f.inventariar();
    const com=f.verificar();
    assert.equal(com.ok,true,JSON.stringify(com));
    assert.deepEqual(com.leitura.cobertura_inventario,{paginas:4,sem_leitura:0,parciais:1,paginacao_incerta:1});
    assert.match(com.avisos.join(' '),/parci.+incerta/iu);
    f.inventario.paginas=f.inventario.paginas.filter(p=>p.peca!==1);
    f.inventariar();
    assert.match(f.verificar().pendencias.join(' '),/peça 1.+sem páginas/iu);
  });

  test(plugin+' normaliza apenas grafias equivalentes de recortes e mantém o histórico como apoio',t=>{
    const f=porSecao(t,plugin);
    f.achado.fonte.recorte='  ';
    assert.equal(f.verificar().ok,true);
    f.item.fonte.recorte='  ';
    assert.equal(f.verificar().ok,true);
    const png=f.preparar([f.pecas[0].sha256,'pagina','1','72']).arquivo;
    f.usar(png);
    f.item.fonte.recorte=' '+(process.platform==='win32'?png.replaceAll('\\','/').toLowerCase():png)+'  ';
    assert.equal(f.verificar().ok,true);
    const r=f.registrar({nivel:{...f.prova,fonte:f.item.fonte}});
    assert.deepEqual(r.confirmadas,['nivel']);
    f.entrada.ultimo_emitido='historico.pdf';
    f.entrada.ultimo_emitido_sha256=f.matriz.fontes_entrada['historico.pdf']='d'.repeat(64);
    const passado={tipo:'documental',valor:1,significado:'Despacho de ensaio',
      fonte:{arquivo:'historico.pdf',pagina:2,local:'Segundo item',recorte:''}};
    const hist=f.registrar({historico:passado,decisiva:{...passado,ocorrencia:f.item.id}});
    assert.deepEqual(hist.confirmadas,['historico']);
    assert.match(hist.pendencias.join(' '),/decisiva.+histórico/iu);
    f.achado.fonte=f.item.fonte=passado.fonte;
    assert.match(f.verificar().pendencias.join(' '),/OF-ROTA-ACESSIVEL.+histórico/iu);
  });

  test(plugin+' examina cada achado extra com a respectiva fonte e bloqueia mérito sem vista',t=>{
    const f=porSecao(t,plugin);
    const id='extra-patamar';
    const a={...structuredClone(f.achado),id},i={...structuredClone(f.item),id};
    delete a.provas;
    f.g.achados.push(a);f.listaItens.itens.push(i);
    const valido=f.verificar();
    assert.equal(valido.ok,true,JSON.stringify(valido));
    assert.equal(valido.leitura.ocorrencias_conferidas,1);
    for (const alterar of [
      ()=>a.fato='',()=>a.criterio='—',()=>i.evidencia='',()=>a.fonte.local='',
      ()=>i.fonte.pagina=a.fonte.pagina=2,()=>i.fonte.arquivo=a.fonte.arquivo=f.pecas[1].relativo,
      ()=>i.fonte.pagina=a.fonte.pagina=3,()=>i.situacao='NAO_ATENDE',
      ()=>i.fonte.recorte=a.fonte.recorte=f.preparar([f.pecas[0].sha256,'pagina','1','72']).arquivo
    ]) {
      const antes=structuredClone([a,i]);
      alterar();
      const r=f.verificar();
      assert.equal(r.ok,false,String(alterar));
      assert.match(r.pendencias.join(' '),/extra-patamar/iu);
      Object.assign(a,antes[0]);Object.assign(i,antes[1]);
    }
    f.achado.situacao=f.item.situacao='NAO_COMPROVADO';
    Object.assign(f.secao,{estado:'NÃO VERIFICÁVEL',exame:'sem_vista',lacunas:['Falta o detalhe da soleira.']});
    assert.match(f.verificar().pendencias.join(' '),/extra-patamar.+ausência de vista/iu);
    Object.assign(f.secao,{estado:'NÃO APLICÁVEL',exame:'inaplicavel',lacunas:[]});
    assert.match(f.verificar().pendencias.join(' '),/extra-patamar.+inaplic/iu);
    f.g.achados.pop();
    assert.equal(f.verificar().ok,false);
    delete f.entrada.leitura_por_secao_ia;
    assert.equal(f.verificar().ok,true);
  });

  test(plugin+' G15 conserva a prova do dono e exige anexo nas próprias seções analisadas',t=>{
    const f=porSecao(t,plugin);
    const origem=structuredClone(f.g);
    f.matriz.grupos=[origem];
    f.g.id=f.listaItens.grupo=15;
    f.g.secoes=[26,27,28].map(numero=>({...structuredClone(f.secao),numero}));
    delete f.achado.provas;
    f.item.titulo='Interligação acessível da entrada ao hall';
    f.g.secoes[2].checks=Array.from({length:8},(_,i)=>({id:['cotas','areas_indices','esquadrias_ambientes',
      'qgis_identidade','topografia_condicionantes','operacao_fisica','compatibilizacao','conclusoes_pendencias'][i],
      status:'VERIFICADO',result:'Leitura sintética',evidence:['nivel']}));
    f.listaItens.consolidacao=Array.from({length:8},(_,i)=>({numero:i+1,evidencia:'Leitura sintética'}));
    const conferir=()=>{
      f.salvar();
      gravar(join(f.pasta,'grupo-15.json'),f.g);
      gravar(join(f.pasta,'itens-grupo-15.json'),f.listaItens);
      return cli(plugin,'conferir-grupo',['15'],f.pasta);
    };
    const correto=conferir();
    assert.equal(correto.ok,true,JSON.stringify(correto));
    origem.secoes[0].provas=[];
    assert.match(conferir().pendencias.join(' '),/OF-ROTA-ACESSIVEL.+origem/iu);
    origem.secoes[0].provas=['nivel'];
    f.achado.fonte.pagina=f.item.fonte.pagina=2;
    assert.equal(conferir().ok,false);
    f.achado.fonte.pagina=f.item.fonte.pagina=1;
    f.matriz.evidencias.total={tipo:'calculado',valor:0,operacao:'soma',significado:'Soma das cotas',depende_de:['nivel']};
    f.g.evidencias_usadas.push('total');
    f.g.secoes[2].provas=['total'];
    assert.match(conferir().pendencias.join(' '),/Seção 28.+anexo/iu);
    f.g.secoes[2].provas.push('nivel');
    assert.equal(conferir().ok,true);
  });

  test(plugin+' recusa na hora recorte grande, página incorreta e troca de ocorrência sem gravar a prova',t=>{
    const f=porSecao(t,plugin,'3000 2300');
    const folha=f.preparar([f.pecas[0].sha256,'pagina','1','72']).arquivo;
    const png=f.preparar([f.pecas[0].sha256,'pagina','1','72','1','2','80','40']).arquivo;
    const com=campos=>({...f.prova,fonte:{...f.origem,...campos}});
    const pedido={inteira:com({recorte:folha}),correta:com({recorte:png}),outra:com({recorte:png,pagina:2}),
      ausente:com({pagina:9}),nivel:com({recorte:png}),troca:{...com({}),ocorrencia:'OF-ART'}};
    const r=f.registrar(pedido);
    assert.deepEqual(r.confirmadas,['correta']);
    const erros=r.pendencias.join(' ');
    assert.match(erros,/inteira.+6[ .]?000[ .]?000.+DPI/iu);
    assert.match(erros,/width55.+55 ?000.+height55/iu);
    assert.match(erros,/outra.+página/iu);
    assert.match(erros,/ausente.+página/iu);
    assert.match(erros,/troca.+ocorr[eê]ncia/iu);
    assert.match(erros,/nivel.+diverg/iu);
    const gravadas=lerJson(join(f.pasta,'matriz-evidencias.json')).evidencias;
    assert.deepEqual(Object.keys(gravadas).sort(),['correta','nivel']);
    assert.equal(gravadas.correta.ocorrencia,f.item.id);
    assert.equal(gravadas.nivel.fonte.recorte,'');
  });
  test(plugin+' só ativa a leitura com o booleano true e mantém o fluxo antigo',t=>{
    const f=cenario(t,plugin);
    delete f.secao.exame;
    delete f.secao.provas;
    for (const modo of [undefined,false,'true',1,null]) {
      f.entrada.leitura_dirigida_ia=modo;
      const r=f.verificar();
      assert.equal(r.ok,true,JSON.stringify(r));
      assert.equal(r.leitura,undefined);
    }
    f.entrada.leitura_dirigida_ia=true;
    const r=f.verificar();
    assert.equal(r.ok,false);
    assert.match(r.leitura.pendencias.join(' '),/Seção 17/u);
  });

  test(plugin+' mantém prova textual, valor zero de outro grupo e ausência documentada de vista',async t=>{
    const f=cenario(t,plugin);
    delete f.origem.recorte;
    delete f.item.fonte.recorte;
    delete f.achado.fonte.recorte;
    const r=f.verificar();
    assert.equal(r.ok,true,JSON.stringify(r));
    assert.equal(r.vinculadas,1);
    assert.deepEqual(r.leitura,await f.ler());
    assert.equal(r.leitura.ocorrencias_conferidas,1);
    assert.deepEqual(r.leitura.secoes_com_lacunas,[]);
    f.secao.exame='com_lacunas';
    f.secao.lacunas=['No corte p. 2 falta a cota do patamar.'];
    f.achado.situacao=f.item.situacao='NAO_COMPROVADO';
    const parcial=f.verificar();
    assert.equal(parcial.ok,true,JSON.stringify(parcial));
    assert.deepEqual(parcial.leitura.secoes_com_lacunas,[17]);
    Object.assign(f.secao,{exame:'sem_vista',estado:'NÃO VERIFICÁVEL',provas:[],evidencia:'Corte p. 2 sem vista da soleira.'});
    f.g.evidencias_usadas=[];
    const sem=f.verificar();
    assert.equal(sem.ok,true,JSON.stringify(sem));
    assert.equal(sem.vinculadas,0);
    for (const s of ['ATENDE','NAO_ATENDE','DIVERGENCIA_INTERNA']) {
      f.achado.situacao=f.item.situacao=s;
      const v=await f.ler();
      assert.equal(v.ocorrencias_conferidas,0);
      assert.match(v.pendencias.join(' '),/ausência de vista/iu);
    }
  });

  test(plugin+' bloqueia impedimento técnico, lacuna vazia e vínculos incorretos por seção',async t=>{
    for (const mudanca of [
      {exame:'impedimento_tecnico'}, {exame:'sem_vista',estado:'NÃO VERIFICÁVEL',lacunas:[]},
      {exame:'com_lacunas',lacunas:[]}, {exame:'com_lacunas',lacunas:['—','Falta o corte p. 2.']},
      {exame:'concluido',lacunas:['Sem cota na p. 2.']}, {evidencia:''},
      {estado:'NÃO APLICÁVEL'}, {provas:[]}, {provas:['nivel','nivel']}, {provas:['ausente']}, {provas:null}
    ]) {
      const f=cenario(t,plugin);
      Object.assign(f.secao,mudanca);
      const r=await f.ler();
      assert.match(r.pendencias.join(' '),/Seção 17/u,JSON.stringify(mudanca));
    }
    const f=cenario(t,plugin);
    f.g.evidencias_usadas=[];
    assert.match((await f.ler()).pendencias.join(' '),/provas/u);
    Object.assign(f.secao,{exame:'inaplicavel',estado:'NÃO APLICÁVEL',provas:[],evidencia:'P. 2 identifica a área como externa ao objeto.'});
    assert.deepEqual((await f.ler()).pendencias,[]);
  });

  test(plugin+' exige par único com fato, critério, situação e localização coincidentes',async t=>{
    for (const alterar of [
      f=>f.g.achados.pop(),f=>f.g.achados.push(f.achado),f=>f.listaItens.itens.pop(),f=>f.listaItens.itens.push(f.item),
      f=>f.achado.fato='',f=>f.achado.criterio='—',f=>f.achado.evidencia='',f=>f.item.evidencia='',
      f=>f.achado.situacao='NAO_ATENDE',f=>f.item.secao=16,f=>f.item.fonte.pagina=2,
      f=>f.achado.fonte.arquivo=f.pecas[1].relativo,f=>f.item.fonte.local='Outra vista',
      f=>f.achado.fonte.pagina=f.item.fonte.pagina='1',f=>f.achado.fonte.pagina=f.item.fonte.pagina=0,
      f=>f.achado.fonte.arquivo=f.item.fonte.arquivo='ausente.pdf',f=>f.achado.fonte.local=f.item.fonte.local='',
      f=>f.usar(17),f=>f.usar({}),f=>f.usar('—')
    ]) {
      const f=cenario(t,plugin); alterar(f);
      const r=await f.ler();
      assert.equal(r.ocorrencias_conferidas,0,String(alterar));
      assert.match(r.pendencias.join(' '),/OF-ROTA-ACESSIVEL/u,String(alterar));
    }
  });

  test(plugin+' recusa versão antiga da prova e dependências ausentes ou cíclicas',t=>{
    for (const alterar of [
      f=>f.origem.sha256='a'.repeat(64), f=>f.matriz.fontes_entrada[f.origem.arquivo]='0'.repeat(64),
      f=>f.pecas[0].sha256='inválida', f=>f.matriz.evidencias.nivel.depende_de=['sumiu'],
      f=>f.matriz.evidencias.nivel.depende_de=['nivel'], f=>f.g.pecas_usadas=['ausente.pdf']
    ]) {
      const f=cenario(t,plugin);alterar(f);
      const r=f.verificar();
      assert.equal(r.ok,false,String(alterar));
      assert.match(r.pendencias.join(' '),/prova|pecas_usadas/iu);
    }
  });

  test(plugin+' comprova PDF, página, DPI, recorte e PNG sem identificar agente ou processo',async t=>{
    const f=cenario(t,plugin);
    const sha=f.pecas[0].sha256, args=[sha,'pagina','1','72','1','2','70','60'];
    const r=f.preparar(args),pasta=dirname(r.arquivo);
    assert.deepEqual(Object.keys(r).sort(),['arquivo','reutilizado']);
    assert.equal(r.reutilizado,false);
    assert.equal(basename(r.arquivo),'pagina.png');
    assert.equal(f.preparar(args).reutilizado,true);
    const comprovante=lerJson(join(pasta,'origem.json'));
    assert.equal(comprovante.sha256_pdf,sha);
    assert.equal(comprovante.pagina,1);
    assert.equal(comprovante.dpi,72);
    assert.deepEqual(comprovante.regiao,[1,2,70,60]);
    assert.equal(comprovante.sha256_png,hash(readFileSync(r.arquivo)));
    assert.ok(!JSON.stringify(comprovante).includes(f.base));
    assert.doesNotMatch(JSON.stringify(comprovante),/térreo|grupo|sessao|id_execucao/iu);
    f.usar(relative(f.pasta,r.arquivo));
    assert.equal((await f.ler()).ocorrencias_conferidas,0);
    f.usar(r.arquivo);
    const antes=()=>readdirSync(pasta).sort().map(n=>[n,hash(readFileSync(join(pasta,n)))]);
    const snapshot=antes();
    const correto=f.verificar();
    assert.equal(correto.ok,true,JSON.stringify(correto));
    assert.equal(correto.leitura.ocorrencias_conferidas,1);
    assert.deepEqual(antes(),snapshot);
    assert.deepEqual((await f.ler()).pendencias,[]);
    for (const chave of ['pagina','arquivo']) {
      const anterior=f.item.fonte[chave];
      f.item.fonte[chave]=f.achado.fonte[chave]=chave==='pagina'?2:f.pecas[1].relativo;
      const v=await f.ler();
      assert.equal(v.ocorrencias_conferidas,0,'A matriz usou o mesmo PNG antes do par.');
      assert.match(v.pendencias.join(' '),/OF-ROTA-ACESSIVEL/u);
      f.item.fonte[chave]=f.achado.fonte[chave]=anterior;
    }
    f.origem.pagina=2;
    assert.match((await f.ler()).pendencias.join(' '),/Seção 17/u);
    f.origem.pagina=1;
    const segunda=f.preparar([sha,'pagina','2','72']);
    assert.notEqual(segunda.arquivo,r.arquivo);
    f.usar(segunda.arquivo);
    assert.equal(f.verificar().ok,false);
    for(const fonte of [f.origem,f.item.fonte,f.achado.fonte]) fonte.pagina=2;
    assert.equal(f.verificar().ok,true);
  });

  test(plugin+' separa o cache legado de imagens e preserva o texto e o reúso entre grupos',async t=>{
    const f=cenario(t,plugin);
    const sha=f.pecas[0].sha256, args=[sha,'pagina','1'];
    delete f.entrada.leitura_dirigida_ia;
    const antigo=f.preparar(args).arquivo, texto=f.preparar([sha,'texto']).arquivo;
    f.entrada.leitura_dirigida_ia='true';
    assert.deepEqual(f.preparar(args),{arquivo:antigo,reutilizado:true});
    assert.equal(existsSync(join(dirname(antigo),'origem.json')),false);
    f.entrada.leitura_dirigida_ia=true;
    assert.deepEqual(f.preparar([sha,'texto']),{arquivo:texto,reutilizado:true});
    f.usar(antigo);
    assert.equal(f.verificar().ok,false);
    const novo=f.preparar(args).arquivo;
    assert.notEqual(novo,antigo);
    const doc=lerJson(join(dirname(novo),'origem.json'));
    assert.deepEqual(doc.regiao,[]);
    assert.equal(doc.dpi,120);
    const pasta2=join(f.base,'outra-execucao');
    gravar(join(pasta2,'entrada-editor.json'),f.entrada);
    assert.deepEqual(cli(plugin,'preparar-peca',[sha,'pagina','1','120'],pasta2),{arquivo:novo,reutilizado:true});
    f.usar(novo);
    assert.deepEqual((await f.ler()).pendencias,[]);
    gravar(f.pecas[0].caminho,'Peça revisada');
    f.preparar(args,/conteúdo alterado/u);
  });

  test(plugin+' detecta adulteração do comprovante, do PNG, do diretório e das assinaturas',async t=>{
    const f=cenario(t,plugin), args=[f.pecas[0].sha256,'pagina','1'];
    const png=f.preparar(args).arquivo, pasta=dirname(png);
    const origem=join(pasta,'origem.json'),sha=join(pasta,'sha256');
    const original=lerJson(origem),bytes=readFileSync(png);
    f.usar(png);
    const invalido=async()=>{
      const r=await f.ler();
      assert.equal(r.ocorrencias_conferidas,0);
      assert.match(r.pendencias.join(' '),/Seção 17/u);
      assert.match(r.pendencias.join(' '),/OF-ROTA-ACESSIVEL/u);
    };
    for (const mudanca of [{pagina:2},{sha256_pdf:f.pecas[1].sha256},{dpi:100},{dpi:0},{regiao:[1,1,10,10]},
      {regiao:null},{sha256_png:'0'.repeat(64)},{versao:0},{extrator_sha256:'0'.repeat(64)}]) {
      gravar(origem,{...original,...mudanca});
      await invalido();
    }
    gravar(origem,'{');
    await invalido();
    rmSync(origem);
    await invalido();
    f.preparar(args,/cache inconsistente/iu);
    gravar(origem,original);
    gravar(sha,'0'.repeat(64));
    await invalido();
    rmSync(sha);
    await invalido();
    gravar(png,outroPng);gravar(sha,hash(outroPng));
    await invalido();
    for(const valor of [bytes.subarray(0,8),bytes.subarray(0,-12),Buffer.alloc(60)]) {
      gravar(png,valor);gravar(sha,hash(valor));gravar(origem,{...original,sha256_png:hash(valor)});
      await invalido();
    }
    gravar(png,bytes);gravar(sha,original.sha256_png);gravar(origem,original);
    assert.deepEqual((await f.ler()).pendencias,[]);
    const copia=join(pasta,'outra.png');
    copyFileSync(png,copia);
    for(const caminho of [copia,f.pecas[0].caminho,'https://exemplo.invalid/pagina.png','//servidor/pagina.png']) {
      f.usar(caminho);
      await invalido();
    }
    const outra=join(dirname(pasta),'0'.repeat(64));
    renameSync(pasta,outra);
    f.usar(join(outra,'pagina.png'));
    await invalido();
    try {symlinkSync(outra,pasta,'junction');}
    catch(e){if (!['EPERM','EACCES'].includes(e.code)) throw e;return;}
    f.usar(png);
    await invalido();
  });
}
