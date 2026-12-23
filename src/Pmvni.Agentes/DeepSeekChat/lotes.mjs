const estados = new Set(['ANALISADO', 'NÃO APLICÁVEL', 'NÃO VERIFICÁVEL']);
const referencias = new Set(['P01 p. 1', 'QGIS fictício', 'Ausência de peça']);

export function correspondeAoPlano(lote, secoes) {
  if (!Array.isArray(lote?.secoes) || lote.secoes.length !== secoes.length) return false;
  const ids = new Set();
  for (const item of lote.secoes) {
    if (!secoes.includes(item?.secao) || ids.has(item.secao) || !estados.has(item.estado) ||
        !referencias.has(item.referencia) || item.estado === 'ANALISADO' && item.referencia === 'Ausência de peça' ||
        typeof item.evidencia !== 'string' || !item.evidencia.trim() || item.evidencia.length > 440 || /\p{Cc}/u.test(item.evidencia)) return false;
    ids.add(item.secao);
  }
  return true;
}

export function recuperarLotes(pendentes, chave, modo, plano) {
  return pendentes?.chave === chave && pendentes.modo === modo && pendentes.concluido === false &&
    Array.isArray(pendentes.lotes) && pendentes.lotes.length <= plano.length &&
    pendentes.lotes.every((lote, i) => correspondeAoPlano(lote, plano[i])) ? pendentes.lotes : [];
}
