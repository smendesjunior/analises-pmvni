import { test } from 'node:test';
import assert from 'node:assert/strict';
import { join } from 'node:path';
import { spawnSync } from 'node:child_process';
import { AC, AG } from './kit.mjs';

// Tamanho da saída de `contexto-grupo.mjs N` no analise-claude antes do bloco de prioridades (medido em 07/12/2026).
const BYTES_ANTES = { 1: 13250, 2: 25131, 3: 13196, 4: 12046, 5: 18864, 6: 20950, 7: 19485, 8: 23681, 9: 16912, 10: 10379, 11: 12110, 12: 10435, 13: 9675, 14: 11581, 15: 19370 };

const cache = new Map();
function contexto(n, plugin = AC) {
  const chave = `${plugin}|${n}`;
  if (!cache.has(chave)) {
    const r = spawnSync(process.execPath, [join(plugin, 'scripts', 'contexto-grupo.mjs'), String(n)], { encoding: 'utf8', maxBuffer: 1 << 24 });
    cache.set(chave, { status: r.status, saida: r.stdout, erro: r.stderr });
  }
  return cache.get(chave);
}
// Seção `## titulo` até o próximo `## `.
function secao(saida, titulo) {
  const m = saida.match(new RegExp(`^## ${titulo}\\n[\\s\\S]*?(?=\\n## |(?![\\s\\S]))`, 'mu'));
  return m ? m[0] : '';
}
function subsecao(texto, titulo) {
  const m = texto.match(new RegExp(`^### ${titulo}\\n[\\s\\S]*?(?=\\n### |(?![\\s\\S]))`, 'mu'));
  return m ? m[0] : '';
}

test('todos_os_grupos_tem_prioridades', () => {
  for (let n = 1; n <= 15; n++) {
    const r = contexto(n);
    assert.equal(r.status, 0, `grupo ${n}: ${r.erro}`);
    assert.ok(r.saida.includes('## Prioridades do grupo'), `grupo ${n} sem bloco`);
    const p = secao(r.saida, 'Prioridades do grupo');
    for (const t of ['Resolver primeiro', 'Citar, não repetir', 'Gatilhos', 'Conferência leve', 'Teto de recortes e ordem de leitura']) {
      assert.ok(p.includes(`### ${t}`), `grupo ${n} sem ### ${t}`);
    }
  }
});

test('dono_recebe_roteiro', () => {
  const p7 = secao(contexto(7).saida, 'Prioridades do grupo');
  const resolver7 = subsecao(p7, 'Resolver primeiro');
  assert.ok(resolver7.includes('OF-AFAST'), 'grupo 7 é dono de OF-AFAST');
  assert.ok(resolver7.includes('afast_lat_esq'), 'evidências do dono listadas');
  assert.ok(resolver7.includes('prioridade: 1'), 'instrução de prioridade');
  const p6 = secao(contexto(6).saida, 'Prioridades do grupo');
  const semCitar = p6.replace(subsecao(p6, 'Citar, não repetir'), '');
  assert.ok(subsecao(p6, 'Citar, não repetir').includes('OF-AFAST'), 'grupo 6 cita OF-AFAST');
  assert.ok(!semCitar.includes('OF-AFAST'), 'OF-AFAST só sob Citar no grupo 6');
});

test('gatilho_no_dono', () => {
  assert.ok(subsecao(secao(contexto(13).saida, 'Prioridades do grupo'), 'Gatilhos').includes('GT-CBMES'));
  assert.ok(!contexto(9).saida.includes('GT-'), 'grupo 9 não tem gatilho');
});

test('modo_leve', () => {
  for (const n of [12, 13, 14]) assert.ok(contexto(n).saida.includes('Modo leve'), `grupo ${n}`);
  assert.ok(!contexto(7).saida.includes('Modo leve'));
  assert.ok(contexto(13).saida.includes('GT-CBMES e a reserva declarada'));
});

test('grupo5_transcricao', () => {
  const s = contexto(5).saida;
  const t = secao(s, 'Transcrição das pranchas');
  assert.ok(t.length > 0, 'seção de transcrição');
  assert.ok(t.includes('registrar_lote') && t.includes('afast_frente') && t.includes('transcricao-pranchas.json'));
  assert.ok(!t.includes('zona_to_max'), 'zona_* fica com o grupo 2');
  assert.ok(!contexto(7).saida.includes('## Transcrição'));
});

test('grupo2_normas', () => {
  const t = secao(contexto(2).saida, 'Normas a registrar');
  assert.ok(t.includes('registrar_lote') && t.includes('norma_pdm_anexo-vi') && t.includes('norma_codigo-obras_art-97'));
  for (const c of ['fonte.arquivo', 'fonte.sha256', 'fonte.pagina', 'fonte.local', 'fonte.caminho_pdf']) assert.ok(t.includes(c), `campo ${c}`);
  assert.ok(!contexto(7).saida.includes('## Normas a registrar'));
});

test('contexto_fallback_sem_transcricao', () => {
  const frase = 'Se `transcricao-pranchas.json` não existir';
  for (const n of [3, 4, 6, 7, 8, 9, 10, 11, 12, 13, 14]) {
    const t = subsecao(secao(contexto(n).saida, 'Prioridades do grupo'), 'Teto de recortes e ordem de leitura');
    assert.ok(t.includes(frase) && t.includes('`transcricao-pranchas.json` →'), `grupo ${n}`);
  }
  // Os grupos 1, 2 e 5 rodam antes da transcrição (o 5 a grava) e o 15 só lê a matriz: nada de limitação falsa.
  for (const n of [1, 2, 5, 15]) {
    const t = subsecao(secao(contexto(n).saida, 'Prioridades do grupo'), 'Teto de recortes e ordem de leitura');
    assert.ok(!t.includes(frase) && !t.includes('`transcricao-pranchas.json` →'), `grupo ${n} recebeu ordem com transcrição`);
    assert.ok(t.includes('Limitação do processo de análise não é lacuna do requerente'), `grupo ${n}`);
  }
});

test('grupo15_emite_of_lacunas', () => {
  const t = secao(contexto(15).saida, 'Regras do assunto');
  assert.ok(t.includes('montar-dados.mjs --lacunas') && t.includes('OF-LACUNAS') && t.includes('NAO_COMPROVADO') &&
    t.includes('prioridade') && t.includes('Documentos e informações não apresentados') && t.includes('28'), 'grupo 15 sem instrução do OF-LACUNAS');
  assert.ok(!contexto(7).saida.includes('OF-LACUNAS'));
});

test('retorno_coerente_com_conferencia_leve', () => {
  for (const n of [1, 7, 15]) {
    const r = secao(contexto(n).saida, 'Retorno do grupo');
    assert.ok(r.includes('`lacunas`'), `grupo ${n}: retorno não descreve secoes[].lacunas`);
    assert.ok(!r.includes('no item, o texto curto do que o analista deve conferir'), `grupo ${n}: retorno ainda manda criar item para lacuna`);
    assert.ok(r.includes('não vira item'), `grupo ${n}: retorno não repete a regra`);
  }
});

test('ocorrencia_sem_objeto_no_projeto', () => {
  for (let n = 1; n <= 15; n++) {
    const resolver = subsecao(secao(contexto(n).saida, 'Prioridades do grupo'), 'Resolver primeiro');
    if (!resolver.includes('OF-')) continue;
    assert.ok(resolver.includes('Sem o elemento no projeto'), `grupo ${n}: falta a regra da ocorrência sem objeto`);
  }
});

test('tamanho_do_bloco', () => {
  for (let n = 1; n <= 15; n++) {
    const delta = Buffer.byteLength(contexto(n).saida, 'utf8') - BYTES_ANTES[n];
    // Grupos com 3 a 4 ocorrências e 3 gatilhos (3 e 7) chegam a ~7,6 KB com a regra da ocorrência sem objeto; 2 e 5 levam ainda a lista de normas ou a transcrição.
    const teto = [2, 5].includes(n) ? 8192 : 7936;
    assert.ok(delta <= teto, `grupo ${n}: bloco de ${delta} bytes, teto ${teto}`);
  }
});

test('mesma_saida_nos_dois_plugins', () => {
  for (let n = 1; n <= 15; n++) {
    const a = contexto(n, AC).saida, b = contexto(n, AG).saida;
    for (const t of ['Prioridades do grupo', 'Transcrição das pranchas', 'Normas a registrar']) {
      assert.equal(secao(a, t), secao(b, t), `grupo ${n}: seção ${t} difere entre os plugins`);
    }
  }
});
