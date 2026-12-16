import test from 'node:test';
import assert from 'node:assert/strict';
import { existsSync, readFileSync } from 'node:fs';
import { join } from 'node:path';
import { cli, gravar, modulo, pastaTeste, provedores, provedoresComparativo } from './lacunas-apoio.mjs';

const ler=(p,n)=>JSON.parse(readFileSync(join(p,n),'utf8'));
const fonte={arquivo:'quadro.pdf',pagina:2,local:'áreas',sha256:'a'.repeat(64)};
const medido=valor=>({significado:'área',tipo:'medido',valor,unidade:'m²',fonte});
const calculado=(valor,...depende_de)=>({significado:'índice',tipo:'calculado',valor,operacao:'soma',depende_de});

for (const provedor of provedores) {
  const plugin='analise-'+provedor;
  test(plugin+' encaminha provas somente aos grupos pertinentes e adia normas condicionais', t=>{
    const p=pastaTeste(t);
    const m={grupos:[],id_execucao:'teste',evidencias:{
      area_lote_quadro:medido(400),quadro_areas:medido('quadro'.repeat(420)),rt_projeto:medido('DADO EXTERNO'),
      norma_pdm_anexo_vi:medido(2)},atribuicoes:{zona_tp_min:{grupo:2,chave:'SEGREDO'}}};
    gravar(join(p,'matriz-evidencias.json'),m);
    const grupo=n=>cli(plugin,'matriz',['--grupo',String(n)],p);
    const seis=grupo(6);
    assert.deepEqual(seis.provas.area_lote_quadro,medido(400));
    assert.deepEqual(seis.por_id,['quadro_areas']);
    assert.deepEqual(seis.em_leitura,{zona_tp_min:2});
    assert.doesNotMatch(JSON.stringify(seis),/DADO EXTERNO|SEGREDO|quadroquadro/);
    assert.ok(seis.faltam.includes('area_construida_quadro'));
    const cinco=grupo(5);
    for (const id of ['matricula_individual','rt_projeto','area_lote_matricula','titular_matricula','area_existente_licenciada'])
      assert.ok(!JSON.stringify(cinco).includes(id));
    assert.ok(cinco.faltam.includes('afast_frente'));
    const dois=grupo(2);
    assert.ok(dois.faltam.includes('norma_codigo-obras_art-97'));
    assert.ok(!dois.faltam.includes('norma_pdm_art-49'));
    assert.ok(grupo(4).condicionais.includes('norma_pdm_art-49'));
    gravar(join(p,'id-execucao.txt'),'outra');
    cli(plugin,'matriz',['--grupo','6'],p,{erro:/outra execução/});
  });

  test(plugin+' registra dependências fora de ordem, recusa ciclos e isola a contraprova divergente',async()=>{
    const {aplicar}=await modulo(plugin,'matriz');
    const m={grupos:[],atribuicoes:{},evidencias:{area:medido(4)}};
    const lote=evidencias=>aplicar(m,{acao:'registrar_lote',grupo:5,evidencias}).resultados;
    const r=lote({fim:calculado(8,'meio','base'),meio:calculado(4,'base'),base:medido(4),
      parcial:calculado(3,'area'),area:medido(3),x:calculado(1,'y'),y:calculado(1,'x'),outra:medido(10)});
    assert.equal(r.fim.acao,'registrada');
    assert.equal(r.outra.acao,'registrada');
    assert.equal(r.area.divergencia,true);
    assert.match(r.parcial.erro,/Divergência/);
    assert.equal(m.evidencias.area.valor,4);
    assert.equal(m.evidencias.parcial,undefined);
    for (const id of ['x','y']) assert.match(r[id].erro,/circular/);
    assert.deepEqual(lote({area:medido(4)}).area,{acao:'reaproveitada'});
  });

  test(plugin+' reabre a vista usada mesmo sem ID e retira inventário e transcrição superados uma vez', t=>{
    const p=pastaTeste(t);
    const salvar=(nome,dados)=>gravar(join(p,nome),dados);
    const g=id=>({id,secoes:[],achados:[],evidencias_usadas:['valida']});
    salvar('matriz-evidencias.json',{grupos:[g(1),g(5),{...g(7),pecas_usadas:['p.pdf']},
      {...g(8),achados:[{id:'G8',fonte:{arquivo:'p.pdf'}}]},g(11),g(15)],evidencias:{valida:medido(14)}});
    const entrada=h=>({pecas:[{relativo:'p.pdf',categoria:'projetos',sha256:h.repeat(64)}]});
    salvar('entrada-editor.json',entrada('b'));salvar('entrada-anterior.json',entrada('a'));
    for(const a of ['inventario-pecas.json','transcricao-pranchas.json']) salvar(a,{});
    const verificar=()=>cli(plugin,'matriz',['--verificar-retomada'],p);
    const r=verificar();
    assert.deepEqual(r.grupos,[11]);
    assert.deepEqual(r.reabrir.grupos,[1,5,7,8,15]);
    for(const a of ['inventario-pecas.json','transcricao-pranchas.json']) assert.ok(!existsSync(join(p,a)));
    salvar('inventario-pecas.json',{novo:true});
    assert.deepEqual(verificar(),r);
    assert.deepEqual(ler(p,'inventario-pecas.json'),{novo:true});
  });

  test(plugin+' conserva achados e dependências na correção parcial e atualiza a conferência já gerada',t=>{
    const p=pastaTeste(t);
    const salvar=(nome,dados)=>gravar(join(p,nome),dados);
    const parcial=(numero,id)=>({id:1,id_execucao:'ensaio',auditoria:'pendente',
      secoes:[{numero,estado:'ANALISADO',evidencia:'Vista '+numero}],achados:[{id,secao:numero}],
      pecas_usadas:[id+'.pdf'],evidencias_usadas:['base_'+id]});
    salvar('id-execucao.txt','ensaio');salvar('dados.json',{itens:[]});
    const reg=(n,id)=>{
      salvar('grupo-01.json',parcial(n,id));
      cli(plugin,'gerar-rpmvni',['--registrar-grupo','grupo-01.json','matriz-evidencias.json'],p);
    };
    reg(1,'a');
    salvar('conferencia.json',{id_execucao:'ensaio',grupos:ler(p,'matriz-evidencias.json').grupos});
    reg(2,'b');
    const grupo=ler(p,'matriz-evidencias.json').grupos[0];
    assert.deepEqual(grupo.evidencias_usadas,['base_a','base_b']);
    assert.deepEqual(grupo.pecas_usadas,['a.pdf','b.pdf']);
    assert.deepEqual(grupo.achados.map(a=>a.id),['a','b']);
    cli(plugin,'gerar-rpmvni',['dados.json','conferencia.json','teste.rpmvni'],p);
    assert.equal(ler(p,'conferencia.json').grupos[0].secoes.length,2);
  });
}

for (const provedor of provedoresComparativo) {
  const plugin='comparativo-'+provedor;
  test(plugin+' detecta folha omitida em ambos os JSON e inventário de outra execução', t=>{
    const p=pastaTeste(t);
    const folha={arquivo:'p.pdf',pagina:1};
    const par={id:'P01',a:folha,b:folha,situacao:'IGUAL',visual:'Sim',texto:'Sim',cotas:'Sim'};
    const lado={descricao:'Projeto',pecas:[{nome:'p.pdf',paginas:[{n:1}]}]};
    gravar(join(p,'entrada-comparativo.json'),{id_execucao:'teste'});
    gravar(join(p,'pares.json'),{pares:[par]});
    gravar(join(p,'comparacao.json'),{versao:1,id_execucao:'teste',resultado:'IGUAIS',resumo:'Igual',
      projeto_a:lado,projeto_b:lado,pares:[par],diferencas:[],limitacoes:[],ferramentas:[]});
    const conferir=(id_execucao,projeto_a,erro)=>{
      gravar(join(p,'inventario.json'),{id_execucao,projeto_a,projeto_b:lado});
      cli(plugin,'conferir-comparacao',[],p,{texto:true,erro});
    };
    conferir('teste',lado);
    conferir('outra',lado,/outra execução/);
    conferir('teste',{pecas:[{nome:'p.pdf',paginas:[{n:1},{n:2}]}]},/Folhas de projeto_a/);
    conferir('teste',{pecas:[{...lado.pecas[0],versao_divergente:true}]},/versão divergente/);
  });
  test(plugin+' entrega todas as cotas sem reler a página e recusa ID de par ausente', t=>{
    const p=pastaTeste(t);
    const lado=id=>({pecas:[{id,tipo:'imagem',paginas:[{n:1,texto:id+'.txt'}]}]});
    gravar(join(p,'inventario.json'),{projeto_a:lado('a1'),projeto_b:lado('b1')});
    gravar(join(p,'pares.json'),{pares:[{id:'P01',a:{peca:'a1',pagina:1},b:{peca:'b1',pagina:1}}]});
    gravar(join(p,'a1.txt'),Array.from({length:161},(_,i)=>i+',25m').join(' '));
    gravar(join(p,'b1.txt'),'Outra peça');
    cli(plugin,'comparar',['P01'],p,{texto:true});
    const r=ler(p,'comparacoes/P01.json');
    assert.equal(r.cotas.mais_no_a,81);
    assert.equal(r.continuacoes.length,2);
    const cotas=[...r.cotas.so_no_a,...r.continuacoes.flatMap(a=>ler(p,a).cotas.so_no_a)];
    assert.equal(cotas.length,161);
    assert.equal(cotas[160],'160,25 m');
    cli(plugin,'comparar',['P02'],p,{erro:/ID ausente/});
  });
}
