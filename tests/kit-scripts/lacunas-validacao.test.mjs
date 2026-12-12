import test from 'node:test';
import assert from 'node:assert/strict';
import { join } from 'node:path';
import { mkdirSync, symlinkSync, copyFileSync } from 'node:fs';
import { randomUUID } from 'node:crypto';
import { cli, modulo, provedores, provedoresComparativo, pastaTeste, gravar } from './lacunas-apoio.mjs';

for (const provedor of provedores) {
  const plugin = 'analise-' + provedor;
  test(plugin + ' identifica erros de cálculo, de publicação e de seleção de grupo', async t => {
    const pasta = pastaTeste(t);
    cli(plugin,'contexto-grupo',['0'],pasta,{erro:/N de 1 a 15/});
    const { conferir } = await modulo(plugin,'conferir-calculos');
    assert.throws(()=>conferir({id:'to',termos:[[]]}), /parcelas e fatores/);
    assert.throws(()=>conferir({id:'to',termos:[[1]],limite:{minimo:3,maximo:2}}), /mínimo acima/);
    cli(plugin,'conferir-calculos',[],pasta,{erro:/JSON/});
    const { conferirPublicacao } = await modulo(plugin,'conferir-publicacao');
    const d = { capa:{pontos_confirmar:'Sem pendências'}, itens: [{apresentacao:{situacao:'PENDENTE'}}],
      figuras:[null,{}, {notas:Array.from({length:7},()=>({elemento:'Janela',texto:'janela.'}))}], conclusao:'[completar conclusão]' };
    const erros = conferirPublicacao(d).join('\n');
    for (const regex of [/Figura 2: falta a legenda/, /Figura 3, nota 7/, /mais de 6 indicações/, /contradiz os itens/, /\[completar conclusão\]/]) assert.match(erros,regex);
    const { completarIndices } = await modulo(plugin,'indices');
    const semIcone = {nome:'Outro parâmetro local'}, dados = { indices:{linhas:[semIcone]}, diagrama:{chamadas:[{ancora:'altura',texto:'Fachada mede 12 m'}]}};
    completarIndices(dados);
    assert.equal(dados.indices.linhas.at(-1),semIcone);
    const altura=dados.indices.linhas.find(l=>l.icone==='pav');
    assert.equal(altura.projeto,'Conforme o cálculo');
    assert.equal(altura.calculo,'Fachada mede 12 m');
  });

  test(plugin+' seleciona compilação por data e informa componentes opcionais ou recusados', async t => {
    const pasta = pastaTeste(t), raiz = join(pasta,'kit'), mun = join(raiz,'03 - LEGISLACAO','MUNICIPAL');
    const titulo='PDM - LEI 1.382-2020 TEXTO COMPILADO ATUALIZADO EM ';
    for (const data of ['31-12-2024','01-01-2025']) gravar(join(mun,titulo+data+'.pdf'),'%PDF-fixture'+data);
    gravar(join(mun,'CÓDIGO DE OBRAS - LC 70-1990 TEXTO COMPILADO.pdf'),'%PDF-obras');
    const examinar = () => cli(plugin,'resolver-kit',['--examinar',raiz,'--origem','local'],pasta);
    const r = examinar().fonte;
    assert.ok(r.legislacao.pdm.arquivo.endsWith('01-01-2025.pdf'));
    assert.equal(r.geoprocessamento.disponivel,false);
    assert.match(r.avisos.join(' '),/2 compilações/);
    const geo = join(raiz,'05 - GEOPROCESSAMENTO (QGIS, LOTEAMENTOS, ZONEAMENTO)','2 - QGIS');
    mkdirSync(geo,{recursive:true});
    assert.equal(examinar().fonte.geoprocessamento.disponivel,true);
    const fora=join(pasta,'indice-externo');
    mkdirSync(fora);
    gravar(join(fora,'INDICE_RAPIDO_PARA_IAS.md'),'outro acervo');
    symlinkSync(fora,join(raiz,'00 - INDICE DO KIT'),process.platform==='win32'?'junction':'dir');
    assert.match(examinar().motivo,/fora da origem/);
    cli(plugin,'resolver-kit',['--invalido'],pasta,{erro:/Uso:/});
    const { resolverKit } = await modulo(plugin,'resolver-kit');
    const resposta=await resolverKit({configurado:raiz,rede:null,oneDrive:raiz,limiteMs:3000});
    assert.ok(resposta.avisos.some(a=>a.raiz===raiz && /fora da origem/.test(a.motivo)));
  });

}

for (const provedor of provedoresComparativo) {
  test('comparativo-'+provedor+' recusa lista na raiz e localiza ferramentas em instalações WinGet', async t => {
    const pasta=pastaTeste(t), comparativo='comparativo-'+provedor;
    gravar(join(pasta,'comparacao.json'),[]);
    cli(comparativo,'conferir-comparacao',[],pasta,{erro:/deve conter um objeto/});
    const {ferramenta}=await modulo(comparativo,'comum');
    const nome='pdfensaio'+randomUUID().replaceAll('-','');
    assert.equal(ferramenta(nome+'ausente'),null);
    if (process.platform==='win32') {
      const antes=process.env.LOCALAPPDATA;
      t.after(()=>{ if(antes===undefined) delete process.env.LOCALAPPDATA; else process.env.LOCALAPPDATA=antes; });
      process.env.LOCALAPPDATA=pasta;
      const base=join(pasta,'Microsoft','WinGet','Packages','oschwartz10612.Poppler.fixture');
      mkdirSync(join(base,'a-vazio'),{recursive:true});
      gravar(join(base,'a-vazio','readme.txt'),'fixture');
      mkdirSync(join(base,'b-ferramentas'));
      const exe=join(base,'b-ferramentas',nome+'.exe');
      copyFileSync(process.execPath,exe);
      assert.equal(ferramenta(nome),exe);
    }
  });
}
