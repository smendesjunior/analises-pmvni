// Revisão da cópia pública. Nunca alterar a evidência, a classificação ou a base legal recebida.
const maiuscula = s => s.replace(/^\p{Ll}/u, letra => letra.toLocaleUpperCase('pt-BR'));
const semMarcador = s => s.trim().replace(/^(?:[-–—•*]|\d+[.)])\s+/u, '').trim();
const iniciar = /^(?:(?:recomenda|solicita|sugere|orienta|deve|exige)-se|(?:o (?:requerente|proprietário|responsável(?: técnico)?) )?dev(?:e|erá)|é (?:necessário|preciso)|faz-se necessário|favor de|favor)\s+/iu;
const verbos = new Map(Object.entries({
  apresente: 'Apresentar', indique: 'Indicar', corrija: 'Corrigir', ajuste: 'Ajustar',
  adeque: 'Adequar', cote: 'Cotar', informe: 'Informar', revise: 'Revisar',
  comprove: 'Comprovar', inclua: 'Incluir', compatibilize: 'Compatibilizar',
  demonstre: 'Demonstrar', detalhe: 'Detalhar', preveja: 'Prever', anexe: 'Anexar',
  confirme: 'Confirmar', verifique: 'Verificar', acrescente: 'Acrescentar',
  represente: 'Representar', complete: 'Completar', esclareça: 'Esclarecer',
  substitua: 'Substituir', faça: 'Fazer', regularize: 'Regularizar', altere: 'Alterar',
}));
const infinitivo = /^\p{L}{2,}(?:ar|er|ir)(?:-se)?\b/iu;
const acao = /^(?:apresentar|indicar|corrigir|ajustar|adequar|cotar|informar|revisar|comprovar|incluir|compatibilizar|demonstrar|detalhar|prever|anexar|confirmar|verificar|acrescentar|representar|completar|esclarecer|substituir|regularizar|alterar|identificar|desenhar|conferir|ampliar|recalcular|posicionar|reposicionar|providenciar|retirar|delimitar|mostrar|atualizar|definir|especificar|marcar|demarcar|numerar|discriminar|apontar|confrontar|dimensionar|rever)\b/iu;

export function simplificar(texto) {
  return texto
    .replace(/\b(?:no que (?:diz respeito|se refere)|no tocante) (?:a(o|os)?|à(s)?) /giu,
      (s, masc, plural) => 'sobre ' + (masc ? masc + ' ' : s.includes('à') ? 'a' + (plural ?? '') + ' ' : ''))
    .replace(/\b(?:com a finalidade de|com o intuito de|a fim de)\b/giu, 'para')
    .replace(/\b(?:em virtude de|em decorrência de)\b/giu, 'por causa de')
    .replace(/\b(?:proceder à apresentação de|realizar a apresentação de)\b/giu, 'apresentar')
    .replace(/\b(?:proceder à correção de|realizar a correção de)\b/giu, 'corrigir')
    .replace(/\bvs\.\s+/giu, 'em comparação com ')
    .replace(/(^|[.!?]\s+)(?:verifica-se|constata-se|observa-se|nota-se) que\s+(\p{L})/giu,
      (_, separador, letra) => separador + letra.toLocaleUpperCase('pt-BR'))
    .replace(/;\s+(faltam?|porém|contudo|não)\s/giu,
      (trecho, palavra, pos, frase) => frase.lastIndexOf('(', pos) > frase.lastIndexOf(')', pos) ? trecho : '. ' + maiuscula(palavra) + ' ')
    .replace(/^\p{Ll}/u, maiuscula);
}

function normalizarAcao(texto) {
  let s = semMarcador(texto);
  s = s.replace(/^(?:devem?|deverão|deverá)\s+ser\s+(apresent|indic|ajust|cot|inform|anex|detalh|adequ|comprov|represent|revis|compatibiliz)ad[oa]s?\s+/iu,
    (_, raiz) => raiz + 'ar ').replace(/^(?:devem?|deverão|deverá)\s+ser\s+corrigid[oa]s?\s+/iu, 'Corrigir ');
  const semIntroducao = s.replace(iniciar, '').replace(/^que (?:o (?:requerente|responsável) )?(?:se )?(?=\p{L}+)/iu, '');
  if (infinitivo.test(semIntroducao) || verbos.has(semIntroducao.split(' ')[0].toLowerCase()) || /^(?:não|somente|também)\s/iu.test(semIntroducao))
    s = semIntroducao;
  s = s.replace(/^\p{L}+/u, v => verbos.get(v.toLocaleLowerCase('pt-BR')) ?? v);
  s = s.replace(/^(representar|desenhar|demarcar|delimitar) e cotar /iu, '$1 com medidas ')
    .replace(/^representar e nomear /iu, 'Identificar no desenho ')
    .replace(/^representar, nomear e cotar /iu, 'Representar com nomes e medidas ');
  s = s.replace(/^(?:solicita-se |é necessária )?(?:a )?(apresentação|correção|indicação|comprovação) (?:de |d([ao]s?) )/iu,
    (_, nome, artigo) => ({ apresentação: 'Apresentar', correção: 'Corrigir', indicação: 'Indicar', comprovação: 'Comprovar' })[nome.toLowerCase()] + (artigo ? ' ' + artigo : '') + ' ');
  return maiuscula(s);
}

// Separar pedidos completos. Não separar uma alternativa, um complemento compartilhado,
// uma condição ou uma frase negativa ("não remover ... e substituir ...").
function separarAcoes(s) {
  if (!acao.test(s)) return [s];
  for (const m of s.matchAll(/(?:, | e |; )/gu)) {
    const antes = s.slice(0, m.index);
    const depois = s.slice(m.index + m[0].length);
    if (!acao.test(depois) || !antes.includes(' ') || antes.lastIndexOf('(') > antes.lastIndexOf(')')) continue;
    if (/\b(?:se|caso|não|quando|ou|para (?!\d))\b/iu.test(antes) || /(?:^|, | e )\p{L}+(?:ar|er|ir)$/iu.test(antes)) continue;
    return [antes, ...separarAcoes(maiuscula(depois))];
  }
  return [s];
}

export function acoes(texto, separador = '\n') {
  return simplificar(texto).split(/\r?\n|(?<=[.!?])\s+(?=[\p{Lu}•-])|;\s+(?=\p{L}+(?:ar|er|ir)\s)/u)
    .map(normalizarAcao).filter(Boolean).flatMap(separarAcoes)
    .map(s => /[.!?]$/u.test(s) ? s : s + '.').join(separador);
}

export function concluir(texto) {
  const linhas = texto.split(/\r?\n/u).map(s => s.trim()).filter(Boolean);
  const abertura = linhas.length && !acao.test(normalizarAcao(linhas[0])) && !/^[-•*]/u.test(linhas[0])
    ? simplificar(linhas.shift()) : '';
  const pedidos = acoes(linhas.join('\n')).split('\n').filter(Boolean);
  return [abertura, ...pedidos.map(p => '- ' + p)].filter(Boolean).join('\n');
}

export function notaInterna(nota, verificacao, situacao, titulo) {
  if (nota && nota !== verificacao && nota.length <= 180) return nota;
  if (!['NAO_COMPROVADO', 'DIVERGENCIA_INTERNA'].includes(situacao)) return undefined;
  const falta = verificacao.split(/(?<=[.!?])\s+(?=\p{Lu})/u)
    .find(f => f.length <= 160 && /^(?:Falta|Não consta|Não há |Há diferença|A diferença)/u.test(f));
  if (falta && falta !== verificacao) return falta;
  return (situacao === 'DIVERGENCIA_INTERNA' ? 'Conferir os dados divergentes nas peças' : 'Confirmar a documentação de apoio') +
    (titulo.length < 100 ? ' (' + titulo + ').' : '.');
}

// Transferir os detalhes para o item correspondente, sem cortar dados no meio da célula.
export function revisarIndices(linhas, itens) {
  const secoes = { plot: 3, to: 9, ca: 9, tp: 9, pav: 11, afa: 10 };
  for (const linha of linhas) {
    const item = itens.find(i => i.secao === secoes[linha.icone]);
    if (!item) continue;
    const texto = simplificar(linha.texto);
    linha.texto = texto;
    if (texto.length <= 100) continue;
    if (!item.verificacao.includes(texto)) item.verificacao += '\n' + linha.nome + ' — ' + texto;
    const primeira = texto.split(/(?<=[.!?])\s+(?=\p{Lu})/u)[0];
    const assunto = {
      DIVERGENCIA: 'Valores divergentes', PENDENTE: 'Falta comprovar o índice',
      NAO_ATENDE: 'O índice não atende ao limite', CONTA_CONFERE: 'A conta confere',
    }[linha.situacao] ?? 'Conferir o índice';
    linha.texto = primeira.length <= 100 && linha.situacao === 'CONTA_CONFERE'
      ? primeira : assunto + '. Ver item ' + String(itens.indexOf(item) + 1).padStart(2, '0') + '.';
  }
}
