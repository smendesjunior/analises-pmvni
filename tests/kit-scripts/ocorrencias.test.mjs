import { test } from 'node:test';
import assert from 'node:assert/strict';
import { join } from 'node:path';
import { readFileSync } from 'node:fs';
import { AC, AG, lerJson } from './kit.mjs';

const ARQ = join(AC, 'references', 'ocorrencias-frequentes.json');
const carregar = () => lerJson(ARQ);
const grupos = () => lerJson(join(AC, 'references', 'grupos.json'));

const OCORRENCIAS = [
  'OF-TITULARIDADE', 'OF-ART', 'OF-CARIMBO', 'OF-COTAS', 'OF-SITUACAO', 'OF-COMPATIBILIZACAO', 'OF-NIVEIS',
  'OF-TOPOGRAFIA-CONTENCAO', 'OF-CALCADA', 'OF-ZONA-QUADRO', 'OF-QUADRO-AREAS', 'OF-PERMEABILIDADE', 'OF-TO-CA',
  'OF-AFAST', 'OF-AFAST-FRONTAL-OCUPADO', 'OF-ABERTURA-DIVISA', 'OF-ALTURA-PAVIMENTOS', 'OF-PE-DIREITO-AMBIENTES',
  'OF-ILUMINACAO-VENTILACAO', 'OF-CIRCULACOES', 'OF-ESCADAS', 'OF-GUARDA-CORPO', 'OF-ROTA-ACESSIVEL', 'OF-VAGAS',
  'OF-ACESSO-RAMPA-VEICULOS', 'OF-COBERTURA', 'OF-INSTALACOES', 'OF-EXISTENTE',
];
const GATILHOS = [
  'GT-CBMES', 'GT-COMPLEMENTARES', 'GT-EIV', 'GT-CONSELHO-PDM', 'GT-APP', 'GT-FAIXA-DOMINIO', 'GT-ALTA-TENSAO',
  'GT-PERIMETRO', 'GT-PARCELAMENTO', 'GT-SUBSOLO', 'GT-MEZANINO', 'GT-AMPLIACAO-SEM-LICENCA', 'GT-GABARITO-ZRC1',
];
const ID_MATRIZ = /^[a-z][a-z0-9_.-]{0,99}$/;

test('ids_unicos_e_formato', () => {
  const oc = carregar();
  const ids = [...oc.ocorrencias.map(o => o.id), ...oc.gatilhos.map(g => g.id)];
  assert.equal(new Set(ids).size, ids.length, 'ids repetidos');
  for (const o of oc.ocorrencias) assert.match(o.id, /^OF-[A-Z0-9-]+$/);
  for (const g of oc.gatilhos) assert.match(g.id, /^GT-[A-Z0-9-]+$/);
  assert.equal(typeof oc.versao, 'string');
});

test('secao_pertence_ao_dono', () => {
  const oc = carregar();
  const g = grupos();
  const secoesDe = n => {
    const e = Array.isArray(g) ? g[n - 1] : g[String(n - 1)];
    return e.secoes;
  };
  for (const o of [...oc.ocorrencias, ...oc.gatilhos]) {
    assert.ok(Number.isInteger(o.grupo_dono) && o.grupo_dono >= 1 && o.grupo_dono <= 15, `${o.id}: grupo_dono`);
    assert.ok(Array.isArray(o.secoes) && o.secoes.length > 0, `${o.id}: secoes`);
    for (const s of o.secoes) assert.ok(secoesDe(o.grupo_dono).includes(s), `${o.id}: seção ${s} não é do grupo ${o.grupo_dono}`);
  }
  for (const o of oc.ocorrencias) {
    assert.ok(Array.isArray(o.grupos_que_citam), `${o.id}: grupos_que_citam`);
    assert.ok(!o.grupos_que_citam.includes(o.grupo_dono), `${o.id}: dono não se cita`);
  }
});

test('evidencias_e_normas_validas', () => {
  const oc = carregar();
  for (const o of oc.ocorrencias) {
    assert.ok(o.evidencias.length > 0, `${o.id}: evidencias`);
    for (const e of o.evidencias) assert.match(e, ID_MATRIZ, `${o.id}: evidência ${e}`);
    for (const n of o.normas) assert.match(n, ID_MATRIZ, `${o.id}: norma ${n}`);
    for (const n of o.normas) assert.ok(n.startsWith('norma_'), `${o.id}: norma ${n} sem prefixo`);
    assert.ok(o.onde_olhar.length >= 1 && o.onde_olhar.length <= 4, `${o.id}: onde_olhar`);
    assert.ok(o.roteiro.length > 0 && o.roteiro.length <= 600, `${o.id}: roteiro`);
    assert.ok(o.redacao_exigencia.length > 0 && o.redacao_exigencia.length <= 300, `${o.id}: redacao_exigencia`);
    assert.equal(o.prioridade, 1, `${o.id}: prioridade`);
    assert.equal(typeof o.titulo, 'string');
  }
  for (const g of oc.gatilhos) {
    assert.ok(g.fatos.length > 0, `${g.id}: fatos`);
    for (const f of g.fatos) assert.match(f, ID_MATRIZ, `${g.id}: fato ${f}`);
    for (const n of g.normas ?? []) assert.match(n, ID_MATRIZ, `${g.id}: norma ${n}`);
    assert.ok(g.condicao.length > 0 && g.acao.length > 0, `${g.id}: condicao/acao`);
    assert.equal(g.prioridade, 1, `${g.id}: prioridade`);
  }
  assert.ok(Array.isArray(oc.lacunas_agrupadas) && oc.lacunas_agrupadas.length >= 10);
});

test('tetos_para_15_grupos', () => {
  const t = carregar().tetos.recortes;
  for (let n = 1; n <= 15; n++) {
    assert.ok(Number.isInteger(t[String(n)]) && t[String(n)] >= 0, `teto do grupo ${n}`);
  }
  assert.equal(Object.keys(t).length, 15);
  assert.ok(t['5'] >= 20, 'grupo 5 transcreve: teto ≥ 20');
});

test('contem_as_28_ocorrencias_e_13_gatilhos', () => {
  const oc = carregar();
  assert.deepEqual(oc.ocorrencias.map(o => o.id).sort(), [...OCORRENCIAS].sort());
  assert.deepEqual(oc.gatilhos.map(g => g.id).sort(), [...GATILHOS].sort());
});

// Os nomes a barrar não ficam no repositório (público): vêm de PMVNI_NOMES_PRIVADOS (separados por ';'),
// definida só na estação de quem mantém o kit. Sem a variável, a parte dos nomes é pulada com diagnóstico.
test('sem_dados_pessoais', t => {
  const s = readFileSync(ARQ, 'utf8').toLowerCase();
  assert.doesNotMatch(s, /\b\d{4,5}\/20\d\d\b/, 'número de processo');
  const nomes = (process.env.PMVNI_NOMES_PRIVADOS ?? '').split(';').map(n => n.trim().toLowerCase()).filter(Boolean);
  if (nomes.length === 0) { t.diagnostic('PMVNI_NOMES_PRIVADOS ausente: nomes não conferidos'); return; }
  for (const n of nomes) assert.ok(!s.includes(n), 'nome de pessoa no JSON');
});

test('espelhado_no_chatgpt', () => {
  const a = readFileSync(ARQ);
  const b = readFileSync(join(AG, 'references', 'ocorrencias-frequentes.json'));
  assert.ok(a.equals(b), 'cópia do analise-chatgpt difere');
});
