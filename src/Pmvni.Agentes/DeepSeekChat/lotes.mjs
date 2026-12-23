const estados = new Set(['ANALISADO', 'NÃO APLICÁVEL', 'NÃO VERIFICÁVEL']);
const referencias = new Set(['P01 p. 1', 'QGIS fictício', 'Ausência de peça']);

export function problemaNoLote(lote, secoes, numerosPorSecao = {}) {
  if (!Array.isArray(lote?.secoes)) return 'falta a lista secoes';
  const ids = new Set();
  const problemas = new Set();
  for (const item of lote.secoes) {
    if (!secoes.includes(item?.secao)) {
      problemas.add('há seção com número fora do lote ou em formato inválido');
      continue;
    }
    if (ids.has(item.secao)) problemas.add(`seção ${item.secao} repetida`);
    ids.add(item.secao);
    if (!estados.has(item.estado)) problemas.add(`estado inválido na seção ${item.secao}`);
    if (!referencias.has(item.referencia) || item.estado === 'ANALISADO' && item.referencia === 'Ausência de peça')
      problemas.add(`referência inválida na seção ${item.secao}`);
    if (typeof item.evidencia !== 'string' || !item.evidencia.trim() || item.evidencia.length > 440 || /\p{Cc}/u.test(item.evidencia))
      problemas.add(`evidência inválida na seção ${item.secao}`);
    else if (Array.isArray(numerosPorSecao[item.secao])) {
      const numeros = item.evidencia.match(/(?:(?<![\p{L}\p{N}.,])|(?<=\d[xX]))\d+(?:[,.]\d+)?/gu) ?? [];
      if (numeros.some(texto => !numerosPorSecao[item.secao].includes(Number(texto.replace(',', '.')))))
        problemas.add(`valores sem fonte na seção ${item.secao}`);
    }
  }
  const faltantes = secoes.filter(secao => !ids.has(secao));
  if (faltantes.length) problemas.add(`seções ausentes ${faltantes.join(', ')}`);
  return [...problemas].join('; ');
}

export const correspondeAoPlano = (lote, secoes, numerosPorSecao) => !problemaNoLote(lote, secoes, numerosPorSecao);

export function recuperarLotes(pendentes, chave, modo, plano, numerosPorSecao) {
  return pendentes?.chave === chave && pendentes.modo === modo && pendentes.concluido === false &&
    Array.isArray(pendentes.lotes) && pendentes.lotes.length <= plano.length &&
    pendentes.lotes.every((lote, i) => correspondeAoPlano(lote, plano[i], numerosPorSecao)) ? pendentes.lotes : [];
}
