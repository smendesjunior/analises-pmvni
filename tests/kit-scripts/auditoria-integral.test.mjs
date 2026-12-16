import test from 'node:test';
import assert from 'node:assert/strict';
import { createHash } from 'node:crypto';
import { join } from 'node:path';
import { readFileSync, existsSync } from 'node:fs';
import { provedores, cli, modulo, pastaTeste, gravar } from './lacunas-apoio.mjs';
import { lerJson } from './kit.mjs';

async function preparar(t, plugin) {
  const p = pastaTeste(t);
  const salvar = (nome, valor) => gravar(join(p, nome), valor);
  const id_execucao = 'ensaio';
  salvar('id-execucao.txt', id_execucao);
  salvar('matriz-evidencias.json', { id_execucao, grupos: [] });
  salvar('dados.json', '\uFEFF{"itens":[{"id":"A"},{"id":"B"}]}\r\n');
  const itens = ['A', 'B'].map(id => ({ id, auditado: true, evidencia: 'Conferida ' + id }));
  const dados_sha256 = createHash('sha256').update(readFileSync(join(p, 'dados.json'))).digest('hex');
  const revisao_integral = { id_execucao, dados_sha256, situacao: 'concluida' };
  const provas = n => Array.from({ length: n }, (_, i) =>
    ({ numero: i + 1, estado: 'ANALISADO', evidencia: 'Prova ' + (i + 1) }));
  const auditoria = { id_execucao, situacao: 'concluida', itens, section_audit: provas(28),
    controles_28: provas(8), revisao_integral };
  salvar('conferencia.json', { id_execucao, itens, revisao_integral,
    auditoria: { id_execucao, situacao: 'reaberta', reabrir: { itens: ['A'] }, section_audit: ['Superada'] } });
  const gerador = await modulo(plugin, 'gerar-rpmvni');
  async function gerar(a) {
    salvar('auditoria-final.json', a);
    const r = await gerador.gerar(join(p,'dados.json'), join(p,'conferencia.json'), join(p,'entrega.rpmvni'));
    assert.ok(existsSync(join(p,'entrega.rpmvni')));
    return { conf: lerJson(join(p, 'conferencia.json')), r };
  }
  return { p, gerar, salvar, auditoria };
}

for (const provedor of provedores) {
  const plugin = 'analise-' + provedor;
  test(plugin + ' confirma a revisão declarada sobre os bytes exatos e atualiza as provas após retomada', async t => {
    const { p, gerar, auditoria } = await preparar(t, plugin);
    const antes = readFileSync(join(p, 'conferencia.json'));
    const ref = cli(plugin, 'gerar-rpmvni', ['--referencia-revisao'], p);
    assert.deepEqual(ref, { id_execucao: 'ensaio', dados_sha256: auditoria.revisao_integral.dados_sha256 });
    assert.deepEqual(readFileSync(join(p, 'conferencia.json')), antes);
    assert.equal(existsSync(join(p, 'auditoria-final.json')), false);
    const { conf } = await gerar(auditoria);
    assert.deepEqual(conf.revisao_integral, auditoria.revisao_integral);
    assert.deepEqual(conf.auditoria.section_audit, auditoria.section_audit);
    assert.deepEqual(conf.auditoria.controles_28, auditoria.controles_28);
    assert.equal(conf.auditoria.reabrir, undefined);
  });
  test(plugin + ' não certifica uma revisão ausente, alheia, incompleta ou reaberta e entrega com ressalva', async t => {
    const { gerar, auditoria: a } = await preparar(t, plugin);
    for (const invalida of [
      { ...a, revisao_integral: undefined },
      { ...a, id_execucao: 'outro' },
      { ...a, revisao_integral: { ...a.revisao_integral, id_execucao: 'outro' } },
      { ...a, situacao: 'reaberta' },
      { ...a, itens: [a.itens[0]] },
      { ...a, itens: [a.itens[0], a.itens[0]] },
      { ...a, itens: [a.itens[0], { ...a.itens[1], evidencia: '' }] },
      { ...a, section_audit: a.section_audit.slice(1) },
      { ...a, controles_28: a.controles_28.slice(1) },
    ]) {
      const { conf, r } = await gerar(invalida);
      assert.notEqual(conf.revisao_integral?.situacao, 'concluida');
      assert.match([...r.informes, ...r.avisos.map(x => x.mensagem)].join(' '), /revisão integral/i);
    }
  });
  test(plugin + ' não recalcula o visto do auditor depois de uma edição, mesmo que os IDs sejam iguais', async t => {
    const { gerar, salvar, auditoria } = await preparar(t, plugin);
    await gerar(auditoria);
    salvar('dados.json', { itens: [{ id:'A' }, { id:'B', verificacao: 'Nova redação' }] });
    const { conf, r } = await gerar(auditoria);
    assert.notEqual(conf.revisao_integral?.situacao, 'concluida');
    assert.match(r.avisos.map(x => x.mensagem).join(' '), /dados.json|versão/i);
  });
  test(plugin + ' a matriz divergente não substitui uma reabertura por uma auditoria de outro lote', async t => {
    const { gerar, salvar, auditoria } = await preparar(t, plugin);
    salvar('matriz-evidencias.json', { id_execucao:'outra', grupos:[] });
    const { conf } = await gerar(auditoria);
    assert.equal(conf.auditoria.situacao, 'reaberta');
    assert.equal(conf.revisao_integral, undefined);
  });
}
