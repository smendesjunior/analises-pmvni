import test from 'node:test';
import assert from 'node:assert/strict';
import { createHash } from 'node:crypto';
import { join } from 'node:path';
import { cli, gravar, modulo, pastaTeste, provedores } from './lacunas-apoio.mjs';
import { lerJson } from './kit.mjs';

for (const provedor of provedores) {
  const plugin = 'analise-' + provedor;
  test(plugin + ' preserva outra norma e reabre G6 e G15 quando muda a extração ou a vigência', async t => {
    const dir = pastaTeste(t), arquivo = join(dir,'leg','exemplo.json');
    const pdf = join(dir,'leg','exemplo.pdf'), texto = 'PDF fictício';
    const sha256 = createHash('sha256').update(texto).digest('hex');
    const catalogo = join(dir,'00 - INDICE DO KIT','catalogo_legislacao.json');
    const matriz = join(dir,'matriz-evidencias.json');
    const indice = { esquema:'pmvni.norma.v1', arquivo:'exemplo.pdf', sha256, paginas:[{pagina:1,texto:'Art. 1 Limite 5'}] };
    const entrada = { id:'exemplo', json:'leg/exemplo.json', vigencia:{situacao:'vigente'}, modo:'texto' };
    const outra = { ...entrada,id:'outra',json:'outra/exemplo.json' };
    gravar(pdf,texto);
    gravar(arquivo,indice);
    gravar(catalogo,{normas:[outra,entrada]});
    gravar(join(dir,'entrada-editor.json'),{pecas:[]});
    const { executar } = await modulo(plugin,'consultar-norma');
    const consultar = () => executar(['--kit',dir,'--cache',dir,'exemplo','art. 1']);
    const retomar = () => cli(plugin,'matriz',['--verificar-retomada'],dir);
    const primeira = await consultar();
    assert.equal(primeira.situacao,'OK');
    assert.match(primeira.sha256_norma,/^[a-f\d]{64}$/u);
    const recibo = { id:'exemplo', secao:9, caminho_pdf:pdf, arquivo:'exemplo.pdf', sha256,
      sha256_norma:primeira.sha256_norma, vigencia:primeira.vigencia, dispositivos:[{tipo:'artigo',consulta:'1',paginas:[1]}] };
    const grupos = [{id:6,normas_consultadas:[recibo]},{id:7},{id:15}];
    gravar(matriz,{grupos,evidencias:{}});
    gravar(catalogo,{normas:[{...outra,vigencia:{situacao:'substituida'}},entrada]});
    gravar(arquivo,JSON.stringify({paginas:indice.paginas,sha256,arquivo:indice.arquivo,esquema:indice.esquema},null,2));
    assert.equal((await consultar()).sha256_norma,primeira.sha256_norma);
    assert.equal(retomar().reabrir,null);
    gravar(arquivo,{...indice,paginas:[{pagina:1,texto:'Art. 1 Limite 7'}]});
    const segunda = await consultar();
    assert.equal(segunda.sha256,sha256);
    assert.notEqual(segunda.sha256_norma,primeira.sha256_norma);
    const { verificarNormas } = await modulo(plugin,'matriz');
    const divergente = {grupos:[...grupos,{id:3,normas_consultadas:[{...recibo,sha256_norma:segunda.sha256_norma}]}]};
    assert.deepEqual([...(await verificarNormas(divergente)).afetados],[6]);
    gravar(join(dir,'dados.json'),{});
    const { gerar } = await modulo(plugin,'gerar-rpmvni');
    await assert.rejects(gerar(join(dir,'dados.json'),join(dir,'conferencia.json'),join(dir,'saida.rpmvni')),/versão das normas/);
    assert.deepEqual(retomar().reabrir.grupos,[6,15]);
    assert.deepEqual(lerJson(matriz).grupos.map(g=>g.id),[7]);
    gravar(matriz,{grupos:[{id:6,evidencias_usadas:['limite']},{id:7},{id:15}],evidencias:{}});
    const resposta = cli(plugin,'matriz',[JSON.stringify({acao:'registrar_lote',grupo:6,evidencias:{
      limite:{tipo:'normativo',significado:'Teste',valor:7,fonte:{arquivo:'exemplo.pdf',caminho_pdf:pdf,sha256,local:'Art. 1'}}
    }})],dir);
    assert.equal(resposta.resultados.limite.acao,'registrada');
    assert.equal(lerJson(matriz).evidencias.limite.fonte.sha256_norma,segunda.sha256_norma);
    assert.equal(retomar().reabrir,null);
    gravar(catalogo,{normas:[outra,{...entrada,vigencia:{situacao:'substituida'}}]});
    const historica = await consultar();
    assert.equal(historica.situacao,'OK');
    assert.notEqual(historica.sha256_norma,segunda.sha256_norma);
    const reaberta = retomar().reabrir;
    assert.deepEqual(reaberta.grupos,[6,15]);
    assert.deepEqual(reaberta.evidencias,['limite']);
    gravar(arquivo,{...indice,modo:'referencia_licenciada',paginas:[],pdf_no_kit:false});
    const referencia = await consultar();
    assert.equal(referencia.situacao,'LACUNA');
    assert.equal(referencia.caminho_pdf,undefined);
    gravar(matriz,{grupos:[{id:6,normas_consultadas:[referencia]},{id:7},{id:15}],evidencias:{}});
    assert.equal(retomar().reabrir,null);
    gravar(arquivo,{...indice,licenca:'Uso restrito.'});
    assert.deepEqual(retomar().reabrir.grupos,[6,15]);
  });
}
