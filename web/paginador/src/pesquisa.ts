// Pesquisa no relatório (Tarefa 11, Etapa 2): realce das ocorrências pela CSS Custom Highlight API (CSS.highlights). Os
// realces moram FORA do DOM: nenhum elemento, atributo ou nó de texto é criado ou alterado nas folhas, então a
// paginação, o texto por folha e o PDF/HTML exportados não mudam (as regras ::highlight valem só em @media screen).
//
// Protocolo: o host manda `pesquisar {termo, passo}` e a web responde `pesquisado {total, atual, ref}`.
//   - termo vazio ou só com espaços limpa os realces e responde total 0;
//   - a busca acompanha o texto contínuo de cada bloco da área útil, inclusive entre estilos. Os intervalos de
//     realce usam as posições originais, inclusive com acentos decompostos e espaços colapsados;
//   - passo 0: busca de novo e mantém a ocorrência atual se o termo é o mesmo (a primeira se o termo mudou, e então rola até ela);
//     passo 1 / -1: próxima / anterior (com volta ao fim e ao começo) e rola até ela;
//   - passo 0 com `atual` (1-based): o host refaz a pesquisa depois de recompor (o documento é outro, o estado da página
//     recomeçou): realça de novo, com essa ocorrência como a atual, e NÃO rola (a tela já foi reancorada pelo host);
//   - `atual` é 1-based (0 sem ocorrências); `ref` é o data-ref do bloco que contém a ocorrência (ou null).

import { ATR_OCULTO } from './fragmentar';
import type { Manipulador } from './index';
import { estilo } from './medida';
import type { TipoHost } from './mensagens';
import { ErroComposicao } from './plano';

type Registrar = (tipo: TipoHost, manipulador: Manipulador) => void;

const ID_CSS = 'pmvni-pesquisa-css';
const NOME_BUSCA = 'pmvni-busca';
const NOME_ATUAL = 'pmvni-busca-atual';

const CSS_PESQUISA = `
@media screen {
  ::highlight(${NOME_BUSCA}) { background-color: #ffe27a; color: #000; }
  ::highlight(${NOME_ATUAL}) { background-color: #ff9a3c; color: #000; }
}
`;

let termoAtual = '';
let indice = 0;
let ocorrencias: Range[] = [];

/** Aceita acentos compostos e decompostos e trata sequências de espaços como um só. */
export function normalizarBusca(s: string): string {
  return s.normalize('NFD').replace(/\p{M}/gu, '').toLowerCase().replace(/\s+/g, ' ');
}

/** O Range usa unidades UTF-16. A posição da próxima letra inclui no realce os acentos da anterior. */
function posicoesOriginais(s: string): number[] {
  const posicoes: number[] = [];
  let inicio = 0;
  let espaco = false;
  for (const c of s) {
    const texto = normalizarBusca(c);
    if (texto && !(espaco && texto === ' ')) {
      for (let j = 0; j < texto.length; j++) posicoes.push(inicio);
      espaco = texto === ' ';
    }
    inicio += c.length;
  }
  posicoes.push(inicio);
  return posicoes;
}

function garantirCss(): void {
  if (document.getElementById(ID_CSS)) return;
  const css = document.createElement('style');
  css.id = ID_CSS;
  css.textContent = CSS_PESQUISA;
  document.head.appendChild(css);
}

/** O registro CSS.highlights (a lib.dom do TypeScript ainda não declara set/delete nele). */
interface Registro { set(nome: string, h: Highlight): void; delete(nome: string): boolean }
const api = (): Registro | undefined =>
  typeof CSS !== 'undefined' ? ((CSS as unknown as { highlights?: Registro }).highlights) : undefined;

function ocultarRealces(): void {
  const h = api();
  h?.delete(NOME_BUSCA);
  h?.delete(NOME_ATUAL);
}

function limparRealces(): void {
  ocultarRealces();
  ocorrencias = [];
  indice = 0;
}

/** Um único Range por ocorrência, mesmo quando a frase ou a própria palavra muda de estilo. */
function buscarNoTrecho(nos: Text[], alvo: string, achadas: Range[]): void {
  const original = nos.map(no => no.data).join('');
  const texto = normalizarBusca(original);
  const primeira = texto.indexOf(alvo);
  if (primeira < 0) return;
  const posicoes = texto.length !== original.length || /\p{M}/u.test(original) ? posicoesOriginais(original) : undefined;

  // As ocorrências não se sobrepõem. Percorre os nós uma só vez, na ordem das extremidades.
  let k = 0, base = 0;
  function localizar(posicao: number): [Text, number] {
    while (k + 1 < nos.length && base + nos[k]!.length <= posicao) base += nos[k++]!.length;
    return [nos[k]!, posicao - base];
  }
  for (let i = primeira; i >= 0; i = texto.indexOf(alvo, i + alvo.length)) {
    const inicio = posicoes?.[i] ?? i;
    const fim = posicoes?.[i + alvo.length] ?? i + alvo.length;
    const r = document.createRange();
    r.setStart(...localizar(inicio));
    const [ultimo, local] = localizar(fim - 1);
    r.setEnd(ultimo, local + 1);
    achadas.push(r);
  }
}

/** Mantém juntos os textos inline. Blocos, conteúdo oculto e folhas delimitam os trechos. */
function buscar(alvo: string): Range[] {
  const achadas: Range[] = [];
  const nos: Text[] = [];
  function concluir(): void {
    if (nos.length) buscarNoTrecho(nos, alvo, achadas);
    nos.length = 0;
  }
  function visitar(el: Element): void {
    for (let no = el.firstChild; no; no = no.nextSibling) {
      if (no instanceof Text && no.length) nos.push(no);
      if (!(no instanceof Element)) continue;
      const cs = estilo(no);
      if (no.hasAttribute(ATR_OCULTO) || no.matches('script, style, br, img, svg') ||
          cs.display === 'none' || cs.visibility !== 'visible') {
        concluir();
        continue;
      }
      const bloco = no.hasAttribute('data-ref') || (cs.display !== 'inline' && cs.display !== 'contents');
      if (bloco) concluir();
      visitar(no);
      if (bloco) concluir();
    }
  }
  for (const area of Array.from(document.querySelectorAll('section.folha > .area'))) {
    visitar(area);
    concluir();
  }
  return achadas;
}

function pintar(): void {
  const h = api();
  if (!h) throw new ErroComposicao('pesquisa_indisponivel', 'O navegador não tem a CSS Custom Highlight API.');
  // Uma letra pode ocorrer mais vezes que o limite de argumentos de uma chamada JS.
  const todas = new Highlight() as Highlight & { add(r: AbstractRange): Highlight };
  for (const ocorrencia of ocorrencias) todas.add(ocorrencia);
  todas.priority = 0;
  h.set(NOME_BUSCA, todas);
  const marcada = ocorrencias[indice];
  const atual = new Highlight(...(marcada ? [marcada] : []));
  atual.priority = 1;
  h.set(NOME_ATUAL, atual);
}

function rolarAteAtual(): void {
  const r = ocorrencias[indice];
  if (!r) return;
  const caixa = r.getBoundingClientRect(); // já com o zoom (transform) do <body>
  const { clientHeight, clientWidth } = document.documentElement;
  const fora = caixa.left < 0 || caixa.right > clientWidth;
  window.scrollTo({
    top: Math.max(0, window.scrollY + caixa.top + (caixa.height - clientHeight) / 2),
    left: fora ? Math.max(0, window.scrollX + caixa.left - Math.max(0, (clientWidth - caixa.width) / 2)) : window.scrollX,
    behavior: 'instant',
  });
}

function referencia(pos: number): string | null {
  const no = ocorrencias[pos]?.startContainer;
  const el = no instanceof Element ? no : no?.parentElement;
  return el?.closest('[data-ref]')?.getAttribute('data-ref') ?? null;
}

function resposta(): Record<string, unknown> {
  const ref = referencia(indice);
  let ordemNoBloco = 1;
  if (ref) for (let j = 0; j < indice; j++) if (referencia(j) === ref) ordemNoBloco++;
  return { total: ocorrencias.length, atual: ocorrencias.length === 0 ? 0 : indice + 1, ref, ordemNoBloco };
}

export function registrarPesquisa(registrar: Registrar): void {
  // Mesmo com CSS limitado à tela, o Chromium recorta o texto do PDF nos limites dos realces.
  // Suspenda só o registro visual. Os intervalos e a ocorrência atual continuam válidos.
  window.addEventListener('beforeprint', ocultarRealces);
  window.addEventListener('afterprint', () => {
    if (termoAtual && api()) pintar();
  });

  registrar('pesquisar', (dados) => {
    const termo = dados.termo;
    const passo = dados.passo;
    if (typeof termo !== 'string') throw new ErroComposicao('pesquisa_invalida', '"termo" deve ser um texto.');
    const manter = dados.atual;
    if (passo !== -1 && passo !== 0 && passo !== 1) throw new ErroComposicao('pesquisa_invalida', '"passo" deve ser -1, 0 ou 1.');
    if (manter !== undefined && (typeof manter !== 'number' || !Number.isInteger(manter) || manter < 1 || passo !== 0)) {
      throw new ErroComposicao('pesquisa_invalida', '"atual" deve ser um inteiro a partir de 1 e só vale com passo 0.');
    }
    const alvo = normalizarBusca(termo);
    if (alvo.trim() === '') {
      termoAtual = '';
      limparRealces();
      return { tipo: 'pesquisado', dados: resposta() };
    }
    garantirCss();
    const mudou = termo !== termoAtual;
    const anterior = indice;
    termoAtual = termo;
    ocorrencias = buscar(alvo);
    const n = ocorrencias.length;
    if (n === 0) indice = 0;
    else if (manter !== undefined) {
      indice = Math.min(manter - 1, n - 1);
      // Uma mudança nos blocos anteriores não desloca o resultado escolhido.
      if (typeof dados.referencia === 'string' && dados.referencia) {
        let ordem = typeof dados.ordemNoBloco === 'number' ? dados.ordemNoBloco : 1;
        for (let j = 0; j < n; j++) {
          if (referencia(j) !== dados.referencia) continue;
          indice = j;
          if (--ordem <= 0) break;
        }
      }
    }
    else if (passo === 0) indice = mudou ? 0 : Math.min(anterior, n - 1);
    else indice = mudou ? (passo === 1 ? 0 : n - 1) : (((anterior + passo) % n) + n) % n;
    pintar();
    if (manter === undefined && (passo !== 0 || mudou)) rolarAteAtual();
    return { tipo: 'pesquisado', dados: resposta() };
  });
}
