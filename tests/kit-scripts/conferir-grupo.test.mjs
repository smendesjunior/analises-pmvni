import { test } from 'node:test';
import assert from 'node:assert/strict';
import { cpSync, mkdirSync, mkdtempSync, readFileSync, readdirSync, rmSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import { execFile, spawnSync } from 'node:child_process';
import { promisify } from 'node:util';
import { AG, AC, AA, lerJson } from './kit.mjs';

const grupos = lerJson(join(AG, 'references', 'grupos.json'));
const sha256 = 'a'.repeat(64);
const prova = { significado: 'Nível da entrada', tipo: 'declarado', valor: 0, unidade: 'm',
  fonte: { arquivo: 'planta.pdf', pagina: 1, local: 'planta térrea' } };
const real = { ...prova, fonte: { ...prova.fonte, sha256 }, grupo: 5 };
const cli = (dir, args, nome = 'conferir-grupo', plugin = AG) => {
  const r = spawnSync(process.execPath, [join(plugin, 'scripts', nome + '.mjs'), ...args.map(String)],
    { cwd:dir, encoding:'utf8', windowsHide:true });
  assert.equal(r.status, 0, r.stderr);
  return nome === 'conferir-grupo' ? JSON.parse(r.stdout) : r.stdout;
};
function ensaio(t, id = 13) {
  const dir = mkdtempSync(join(tmpdir(), 'grupo-pmvni-'));
  t.after(() => rmSync(dir, { recursive:true, force:true }));
  const nn = String(id).padStart(2, '0');
  const ler = nome => lerJson(join(dir, nome + '.json'));
  const gravar = (nome, valor) => writeFileSync(join(dir, nome + '.json'), JSON.stringify(valor));
  const g = { id, id_execucao:'teste', auditoria:'conferida',
    secoes:grupos.find(g => g.id === id).secoes.map(numero => ({ numero, estado:'ANALISADO',
      evidencia:'Planta, p. 1, entrada.', lacunas:[] })), achados:[], pecas_usadas:['planta.pdf'], evidencias_usadas:['nivel'] };
  const itens = {grupo:id, id_execucao:'teste', itens:[]};
  const matriz = {id_execucao:'teste', fontes_entrada:{'planta.pdf':sha256}, grupos:[], atribuicoes:{}, evidencias:{nivel:real}};
  writeFileSync(join(dir,'id-execucao.txt'), 'teste\n');
  gravar('entrada-editor',{pecas:[{relativo:'planta.pdf',sha256}]});
  gravar('grupo-'+nn, g);
  gravar('itens-grupo-'+nn,itens);
  gravar('matriz-evidencias',matriz);
  return {dir, g, itens, matriz, nn, ler, gravar, conferir:(...args)=>cli(dir, [id, ...args])};
}
test('diagnóstico somente leitura aceita vínculos reais inclusive de outro grupo e valor zero', t=>{
  const {dir,conferir} = ensaio(t);
  const retrato = () => readdirSync(dir).sort().map(n=>[n,readFileSync(join(dir,n))]);
  const antes = retrato();
  const v = conferir();
  assert.equal(v.grupo,13);
  assert.equal(v.ok,true, JSON.stringify(v));
  assert.deepEqual(v.pendencias,[]);
  assert.equal(v.vinculadas,1);
  assert.deepEqual(retrato(),antes);
});
test('o contrato rejeita blocos de outro responsável antes de juntar os grupos', t=>{
  const {dir,itens,gravar}=ensaio(t);
  gravar('itens-grupo-13',{...itens,blocos:{localizacao:{fonte:'errada'}}});
  for(const familia of [AG,AC,AA]) {
    const r=cli(dir,[13],'conferir-grupo',familia);
    assert.equal(r.ok,false);
    assert.match(r.pendencias.join(' '),/localizacao/);
  }
});
test('ausência e JSON inválido voltam no stdout sem divulgar o conteúdo', t=>{
  const {dir,conferir} = ensaio(t);
  rmSync(join(dir,'grupo-13.json'));
  writeFileSync(join(dir,'itens-grupo-13.json'), '{"privado":"texto confidencial"');
  const r=conferir();
  assert.equal(r.ok,false);
  assert.match(r.pendencias.join(' '), /grupo-13\.json.*ausente/iu);
  assert.match(r.pendencias.join(' '), /itens-grupo-13\.json.*inválido/iu);
  assert.doesNotMatch(JSON.stringify(r), /confidencial/);
});
test('orienta a corrigir identificação, seções duplicadas, situação e vínculo de peça', t=>{
  const {g,itens,conferir,gravar}=ensaio(t);
  gravar('grupo-13',{...g,id:12,auditoria:'parcial',secoes:[g.secoes[0],g.secoes[0]],pecas_usadas:['inexistente.pdf']});
  gravar('itens-grupo-13',{...itens,id_execucao:'antiga',itens:[{id:'x',secao:22,situacao:'inventada'}]});
  const r=conferir();
  assert.equal(r.ok,false);
  for(const re of [/id\b/iu,/id_execucao/u,/22/u,/auditoria/u,/pecas_usadas/u,/situacao/u]) assert.match(r.pendencias.join(' '),re);
});
test('não conta como prova um objeto vazio, SHA divergente, dependência ausente ou ID inexistente', t=>{
  const {g,matriz,gravar,conferir}=ensaio(t);
  gravar('grupo-13',{...g,evidencias_usadas:['nivel','falta','fantasma','trocado','conta']});
  gravar('matriz-evidencias',{...matriz,evidencias:{...matriz.evidencias,fantasma:{},
    trocado:{...real,fonte:{...real.fonte,sha256:'b'.repeat(64)}},
    conta:{tipo:'calculado',significado:'soma',valor:1,operacao:'soma',depende_de:['ausente']}}});
  const r=conferir();
  assert.equal(r.ok,false);
  assert.equal(r.vinculadas,1);
  for(const id of ['falta','fantasma','trocado','conta']) assert.ok(r.pendencias.join(' ').includes(id));
});
test('não confunde limitação fundamentada com falha da ficha nem inventa ocorrência ou prova', t=>{
  const {g,gravar,conferir}=ensaio(t,1);
  gravar('grupo-01',{...g,evidencias_usadas:[]});
  let r=conferir();
  assert.equal(r.ok,false);
  assert.match(r.pendencias.join(' '),/OF-ART/u);
  assert.match(r.pendencias.join(' '),/evidencias_usadas/u);
  gravar('grupo-01',{...g,evidencias_usadas:[],secoes:g.secoes.map(s=>({...s,estado:'NÃO VERIFICÁVEL',evidencia:'Planta 1, entrada ilegível após recorte.'}))});
  r=conferir();
  assert.doesNotMatch(r.pendencias.join(' '),/evidencias_usadas/u);
  assert.match(r.pendencias.join(' '),/OF-CARIMBO/u);
  assert.equal(r.vinculadas,0);
});
test('não conta provas de execução alheia ou PDF inexistente no manifesto',t=>{
  const {matriz,gravar,conferir}=ensaio(t);
  gravar('matriz-evidencias',{...matriz,id_execucao:'anterior'});
  assert.equal(conferir().vinculadas,0);
  gravar('matriz-evidencias',{...matriz,evidencias:{nivel:{...real,fonte:{...real.fonte,arquivo:'outra.pdf'}}}});
  assert.equal(conferir().vinculadas,0);
  gravar('matriz-evidencias',{...matriz,evidencias:{nivel:{...real,tipo:'normativo',fonte:{...real.fonte,
    arquivo:'norma.pdf',caminho_pdf:'D:/kit/norma.pdf'}}}});
  assert.equal(conferir().ok,true);
});
test('distingue o aviso de item sem achado da situação técnica do item',t=>{
  const {itens,gravar,conferir,ler}=ensaio(t);
  const proposta={...itens,itens:[{id:'I13',secao:22,titulo:'Reserva',verificacao:'Indicada em planta.',situacao:'ATENDE'}]};
  gravar('itens-grupo-13',proposta);
  const r=conferir();
  assert.ok(r.ok);
  assert.match(r.avisos.join(' '),/achados/);
  assert.deepEqual(ler('itens-grupo-13'),proposta);
});
test('orienta o responsável pelos arquivos que os demais grupos consomem',t=>{
  for(const [id,nome] of [[1,'inventario-pecas'],[2,'consulta-qgis'],[5,'transcricao-pranchas']]){
    const {gravar,conferir}=ensaio(t,id);
    assert.ok(conferir().pendencias.some(p=>p.includes(nome)));
    gravar(nome,id===1?[{pagina:1}]:{id_execucao:'teste',dados:[1]});
    assert.ok(!conferir().pendencias.some(p=>p.includes(nome)));
  }
});
test('lote curto só usa as fontes da execução e confirma exclusivamente os IDs aceitos', t=>{
  const {dir,g,gravar,ler,conferir}=ensaio(t);
  gravar('provas-13',{nivel:prova,novo:prova,errado:{...prova,fonte:{...prova.fonte,sha256:'c'.repeat(64)}},
    externo:{...prova,fonte:{...real.fonte,arquivo:'fora.pdf'}},vazio:{...prova,valor:' '},'ID!':prova});
  const r=conferir('--registrar');
  assert.equal(r.ok,false);
  assert.deepEqual(r.confirmadas.sort(),['nivel','novo']);
  assert.equal(ler('matriz-evidencias').evidencias.novo.fonte.sha256,sha256);
  assert.deepEqual(Object.keys(ler('matriz-evidencias').evidencias).sort(),['nivel','novo']);
  assert.deepEqual(ler('grupo-13'),g);
  assert.ok(!readdirSync(dir).includes('pedido.json'));
  gravar('provas-13',{nivel:{...prova,valor:2}});
  const diferente=conferir('--registrar');
  assert.deepEqual(diferente.confirmadas,[]);
  assert.match(diferente.pendencias.join(' '),/diverg/i);
  assert.deepEqual(ler('matriz-evidencias').evidencias.nivel,real);
});
test('lote recusa reserva de outro grupo, matriz trocada e manifesto modificado',t=>{
  const {matriz,gravar,ler,conferir}=ensaio(t);
  gravar('provas-13',{novo:prova});
  gravar('matriz-evidencias',{...matriz,atribuicoes:{novo:{grupo:3,chave:'reservada'}}});
  let r=conferir('--registrar');
  assert.deepEqual(r.confirmadas,[]);
  assert.doesNotMatch(JSON.stringify(r),/reservada/);
  gravar('matriz-evidencias',{...matriz,id_execucao:'outra'});
  assert.equal(conferir('--registrar').ok,false);
  assert.equal(conferir().ok,false);
  gravar('matriz-evidencias',matriz);
  gravar('entrada-editor',{pecas:[{relativo:'planta.pdf',sha256:'b'.repeat(64)}]});
  assert.equal(conferir('--registrar').ok,false);
  assert.deepEqual(ler('matriz-evidencias'),matriz);
});
test('o mesmo número em outra página não substitui a prova original',t=>{
  const {gravar,ler,conferir}=ensaio(t);
  gravar('provas-13',{nivel:{...prova,fonte:{...prova.fonte,pagina:2}}});
  const r=conferir('--registrar');
  assert.equal(r.ok,false);
  assert.deepEqual(r.confirmadas,[]);
  assert.deepEqual(ler('matriz-evidencias').evidencias.nivel,real);
});
test('grupos simultâneos leem pedidos próprios e preservam as gravações dos demais',async t=>{
  const {dir,gravar,ler}=ensaio(t);
  const grupos=[3,4,6,7,9];
  const script=join(AG,'scripts','conferir-grupo.mjs');
  for(const id of grupos) gravar('provas-'+String(id).padStart(2,'0'),{['cota_'+id]:{...prova,valor:id}});
  const resultados=await Promise.all(grupos.map(id=>promisify(execFile)(process.execPath,[script,String(id),'--registrar'],
    {cwd:dir,encoding:'utf8',windowsHide:true})));
  const m=ler('matriz-evidencias');
  for(const [i,id] of grupos.entries()){
    const r=JSON.parse(resultados[i].stdout);
    assert.equal(r.ok,true,JSON.stringify(r));
    assert.deepEqual(r.confirmadas,['cota_'+id]);
    assert.equal(m.evidencias['cota_'+id].grupo,id);
    assert.equal(m.evidencias['cota_'+id].valor,id);
  }
  assert.deepEqual(m.evidencias.nivel,real);
});
test('reforço condicionado ao modelo e nomes isolados em todos os contextos',t=>{
  const {dir,gravar}=ensaio(t);
  mkdirSync(join(dir,'scripts'));
  for (const nome of ['contexto-grupo.mjs','roteiro.mjs']) cpSync(join(AG,'scripts',nome),join(dir,'scripts',nome));
  cpSync(join(AG,'references'),join(dir,'references'),{recursive:true});
  for(const modelo of ['gpt-6.1-terra','gpt-6.2-sol','gpt-6.3-astra']){
    gravar('references/grupos',grupos.map(g=>({...g,modelo})));
    for(const {id} of grupos){
      const nn=String(id).padStart(2,'0');
      const texto=cli(dir,[id],'contexto-grupo',dir);
      assert.ok(!texto.includes('pedido.json'));
      assert.ok(texto.includes('pedido-'+nn+'.json'));
      if(modelo.endsWith('astra')) assert.doesNotMatch(texto,/conferir-grupo\.mjs/u);
      else {
        assert.ok(texto.slice(0,1850).includes('conferir-grupo.mjs') && texto.includes('grupo-'+nn+'.json'));
        if(id!==15) for(const s of ['entrada-editor.json','--fontes','--ler','arquivo','provas-'+nn+'.json','--registrar']) assert.ok(texto.slice(0,2200).includes(s),s);
      }
    }
  }
});
test('o verificador é idêntico entre variantes',()=>{
  for(const plugin of [AC,AA]) assert.deepEqual(readFileSync(join(plugin,'scripts','conferir-grupo.mjs')),readFileSync(join(AG,'scripts','conferir-grupo.mjs')));
});

test('roteiro dos 15 grupos usa só a identidade da execução e o plano, sem salvar ou atestar o mérito',t=>{
  const dir=mkdtempSync(join(tmpdir(),'roteiro-pmvni-'));
  t.after(()=>rmSync(dir,{recursive:true,force:true}));
  const execucao='aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee';
  writeFileSync(join(dir,'id-execucao.txt'),'\uFEFF'+execucao+'\r\n');
  const {ocorrencias}=lerJson(join(AG,'references','ocorrencias-frequentes.json'));
  for (const {id,secoes} of grupos) {
    const nn=String(id).padStart(2,'0');
    const r=cli(dir,[id,'--roteiro']);
    assert.equal(r.ok,true,JSON.stringify(r));
    assert.equal(r.id_execucao,execucao);
    assert.ok(Buffer.byteLength(JSON.stringify(r))<4000,'tamanho G'+id);
    const g=r.arquivos['grupo-'+nn+'.json'],it=r.arquivos['itens-grupo-'+nn+'.json'];
    assert.equal(g.id,id);
    assert.equal(it.grupo,id);
    assert.equal(g.id_execucao,execucao);
    assert.equal(it.id_execucao,execucao);
    assert.equal(g.auditoria,'');
    assert.deepEqual(g.secoes.map(s=>s.numero),secoes);
    assert.ok(g.secoes.every(s=>s.estado===''&&s.evidencia===''&&Array.isArray(s.lacunas)));
    assert.deepEqual(g.pecas_usadas,[]);
    assert.deepEqual(g.evidencias_usadas,[]);
    const obrigatorias=ocorrencias.filter(o=>o.grupo_dono===id).map(({id,secoes})=>({id,secoes}));
    assert.deepEqual(r.ocorrencias,obrigatorias);
    assert.deepEqual(it.itens.map(o=>o.id),obrigatorias.map(o=>o.id));
    assert.ok(it.itens.every(i=>!i.situacao&&!i.verificacao&&!i.evidencia));
    assert.equal(r.exemplo_item.situacao,'');
    assert.equal(r.exemplo_item.verificacao,'');
    assert.match(r.orientacao,/UTF-8/);
    assert.ok(r.orientacao.includes('conferir-grupo.mjs '+id));
    assert.doesNotMatch(JSON.stringify(r.arquivos),/"(?:conferida|ANALISADO|ATENDE|NÃO APLICÁVEL|NÃO VERIFICÁVEL|CONTA_CONFERE|CONFIRMADO|VERIFICADO)"/u);
    if(id===1){
      assert.equal(r.arquivos['inventario-pecas.json'][0].sha256,'');
      assert.ok(it.blocos.historico_reanalise);
    }
    if(id===2){
      assert.equal(r.arquivos['consulta-qgis.json'].buscas.geometria,'');
      assert.equal(it.blocos.localizacao.situacao,'');
    }
    if(id===5){
      assert.equal(r.arquivos['transcricao-pranchas.json'].id_execucao,execucao);
      assert.ok(Array.isArray(g.dimension_chains));
    }
    if(id===6){
      assert.deepEqual(it.blocos.indices.linhas.map(l=>l.icone),['plot','to','ca','tp','pav','afa']);
      assert.equal(it.blocos.diagrama.chamadas.length,6);
    }
    if(id===8){
      assert.ok(g.opening_calculations&&g.opening_totals&&g.door_review&&it.blocos.iluminacao);
    }
    if(id===15){
      assert.equal(Object.keys(g.secoes.find(s=>s.numero===28).checks).length,8);
      assert.deepEqual(it.consolidacao.map(c=>c.numero),[1,2,3,4,5,6,7,8]);
      assert.ok(it.consolidacao.every(c=>c.evidencia===''));
      assert.ok(!it.itens.length);
    }
  }
  assert.deepEqual(readdirSync(dir),['id-execucao.txt']);
});

test('roteiro não sobrescreve a ficha e não gera formulário com id vazio, multiline ou ausente',t=>{
  const {dir,g,ler,conferir}=ensaio(t);
  assert.ok(conferir('--roteiro').ok);
  assert.deepEqual(ler('grupo-13'),g);
  for(const valor of ['', 'ensaio\ntexto privado',null]){
    const marca=join(dir,'id-execucao.txt');
    if(valor===null) rmSync(marca);
    else writeFileSync(marca,valor);
    const r=conferir('--roteiro');
    assert.equal(r.ok,false);
    assert.ok(!r.arquivos);
    assert.doesNotMatch(JSON.stringify(r),/texto privado/);
    assert.match(r.pendencias.join(' '),/id-execucao/);
  }
});

test('diagnóstico rejeita números de seção estranhos e oito controles duplicados ou vazios',t=>{
  const e=ensaio(t,13);
  e.gravar('itens-grupo-13',{...e.itens,itens:[{id:'X',secao:27,titulo:'Reserva',verificacao:'Verificação',situacao:'ATENDE'}]});
  assert.match(e.conferir().pendencias.join(' '),/secao/);
  const a=ensaio(t,15);
  for(const c of [Array(8).fill({numero:1,evidencia:'Conferência'}),Array.from({length:8},(_,i)=>({numero:i+1,evidencia:''}))]){
    a.gravar('itens-grupo-15',{...a.itens,consolidacao:c});
    assert.match(a.conferir().pendencias.join(' '),/consolidacao/);
  }
});

test('o formulário vazio de cada grupo detecta a própria incompletude, inclusive nos arquivos auxiliares',t=>{
  for(const id of [1,2,5,6,8,13,15]){
    const {gravar,conferir}=ensaio(t,id);
    const r=conferir('--roteiro');
    for(const [nome,conteudo] of Object.entries(r.arquivos)) gravar(nome.slice(0,-5),conteudo);
    const d=conferir();
    assert.ok(!d.ok);
    assert.match(d.pendencias.join(' '),/secoes/);
    assert.match(d.pendencias.join(' '),/auditoria/);
    const apoio={1:'inventario-pecas.json',2:'consulta-qgis.json',5:'transcricao-pranchas.json'}[id];
    if(apoio) assert.ok(d.pendencias.some(m=>m.includes(apoio)));
  }
});
test('cabeçalhos de achados não contam como preenchimento e dados em branco não viram provas',t=>{
  const {g,gravar,conferir,ler}=ensaio(t);
  gravar('grupo-13',{...g,achados:[{id:'I13',secao:22}]});
  assert.match(conferir().pendencias.join(' '),/achados/);
  gravar('provas-13',{quadro:{...prova,valor:{medidas:['',null]}}});
  assert.equal(conferir('--registrar').ok,false);
  assert.ok(!ler('matriz-evidencias').evidencias.quadro);
});
test('controle da seção 28 exige resultado e prova e aceita mapa ou lista',t=>{
  const {g,itens,gravar,conferir}=ensaio(t,15);
  const checks=conferir('--roteiro').arquivos['grupo-15.json'].secoes.find(s=>s.numero===28).checks;
  gravar('itens-grupo-15',{...itens,consolidacao:Array.from({length:8},(_,i)=>({numero:i+1,evidencia:'Conferido no quadro.'}))});
  const testar=lista=>{
    gravar('grupo-15',{...g,secoes:g.secoes.map(s=>s.numero===28?{...s,checks:lista}:s)});
    return conferir();
  };
  assert.match(testar(checks).pendencias.join(' '),/checks/);
  const completos=Object.entries(checks).map(([id])=>({id,status:'NÃO VERIFICÁVEL',result:'Cota ilegível.',evidence:['Corte A.']}));
  assert.ok(testar(completos).ok);
  assert.ok(testar(Object.fromEntries(completos.map(c=>[c.id,{...c,evidence:'Corte A.'}]))).ok);
  assert.ok(!testar(completos.map(c=>({...c,id:'cotas'}))).ok);
});
