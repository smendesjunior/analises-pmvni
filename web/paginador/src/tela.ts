// Tela (Tarefa 10): visualização contínua das folhas no WebView2 visível: fundo Mica, sombra, vão entre folhas, zoom,
// rolagem e indicador de folha. TODA a aparência fica fora das folhas e só vale na mídia de tela (@media screen): as folhas
// compostas (section.folha) não ganham nenhuma regra de impressão, então o PDF sai igual com ou sem a tela. O zoom é um
// transform: scale() no <body> com o tamanho da rolagem ajustado por --pmvni-tela-altura; nada é medido nem recomposto.
// Ativação: a primeira mensagem `definirZoom` injeta o <style> da tela (os testes de composição, que não pedem zoom, ficam
// como estavam).

import { posicionarEtiquetas } from './marcas';
import { ErroComposicao } from './plano';
import type { Manipulador } from './index';
import type { TipoHost, TipoWeb } from './mensagens';

const ID_CSS = 'pmvni-tela-css';
const ATR_TRANSBORDA = 'data-pmvni-transborda';
const PX_POR_MM = 96 / 25.4;
const LARGURA_FOLHA_PX = 210 * PX_POR_MM;
const ALTURA_FOLHA_PX = 297 * PX_POR_MM;
const MARGEM_AJUSTE_PX = 24;
const ZOOM_MIN = 0.5; // zoom manual (botões)
const ZOOM_MIN_AJUSTE = 0.25; // Ajustar largura / Página inteira podem ir mais abaixo
const ZOOM_MAX = 3;
const ESPERA_FOLHA_VISIVEL_MS = 120;
/** Espaço para a sombra e a faixa vermelha das folhas que transbordam. */
export const GOLA_ESQUERDA_PX = MARGEM_AJUSTE_PX;
/** Com as marcas de revisão visíveis (marcas.ts), o traço azul mora na margem: vão maior. Havendo item excluído,
 * o vão cresce até caber a etiqueta "ITEM EXCLUÍDO NN" (golaDosExcluidos, em marcas.ts). */
export const GOLA_COM_MARCAS_PX = 72;

/** CSS só de tela. Tudo dentro de @media screen: a impressão (PDF) nunca vê estas regras. As variáveis --pmvni-zoom,
 * --pmvni-tela-x e --pmvni-tela-altura são definidas no <html> e só são usadas aqui. */
const CSS_TELA = `
@media screen {
  :root {
    --pmvni-zoom: 1;
    --pmvni-tela-x: 0px;
    --pmvni-pixel: calc(1px / var(--pmvni-zoom));
    --pmvni-sombra-ampla: rgba(0, 0, 0, .16);
    --pmvni-sombra-curta: rgba(0, 0, 0, .08);
    --pmvni-tela-sombra:
      0 0 0 var(--pmvni-pixel) rgba(0, 0, 0, .09),
      0 calc(2 * var(--pmvni-pixel)) calc(6 * var(--pmvni-pixel)) var(--pmvni-sombra-curta),
      0 calc(8 * var(--pmvni-pixel)) calc(22 * var(--pmvni-pixel)) calc(-4 * var(--pmvni-pixel)) var(--pmvni-sombra-ampla);
  }
  /* O fundo da janela aparece ao redor do papel. A sombra mantém o mesmo alcance ao mudar o zoom. */
  html { background: #e5e5e7 !important; height: var(--pmvni-tela-altura, auto); overflow-y: scroll; }
  body {
    background: transparent !important; margin: 0 !important; padding: 8mm 0 !important; width: 210mm !important;
    box-sizing: content-box !important; transform-origin: 0 0; transform: translateX(var(--pmvni-tela-x)) scale(var(--pmvni-zoom));
  }
  section.folha { margin: 0 0 8mm 0 !important; box-shadow: var(--pmvni-tela-sombra); }
  section.folha:last-of-type { margin-bottom: 0 !important; }
  section.folha[${ATR_TRANSBORDA}] { box-shadow: -5px 0 0 0 #c42b1c, var(--pmvni-tela-sombra); }
}
@media screen and (prefers-color-scheme: dark) {
  html { background: #161617 !important; }
  :root { --pmvni-sombra-ampla: rgba(0, 0, 0, .36); --pmvni-sombra-curta: rgba(0, 0, 0, .18); }
}
@media screen and (forced-colors: active) {
  html { background: Canvas !important; }
  section.folha { outline: 1px solid CanvasText; }
  section.folha[${ATR_TRANSBORDA}] { outline: 3px solid Highlight; }
}
`;

let zoom = 1;
let ativa = false;
let golaEsquerda = GOLA_ESQUERDA_PX;
let observador: IntersectionObserver | null = null;
let temporizador: number | undefined;
let ultimaFolha = 0;
let ultimoZoomInformado = 0;
/** O ajuste em vigor (2026-11-17): "largura"/"pagina" acompanham a janela e a gola; null = zoom manual. */
let ajusteVigente: { modo: 'largura' | 'pagina'; maximo?: number } | null = null;

type Enviar = (tipo: TipoWeb, id: string, dados?: Record<string, unknown>) => void;
type Registrar = (tipo: TipoHost, manipulador: Manipulador) => void;

const folhas = (): HTMLElement[] => Array.from(document.querySelectorAll<HTMLElement>('section.folha'));
const raiz = document.documentElement;

function ativar(enviar: Enviar): void {
  if (ativa) return;
  ativa = true;
  const css = document.createElement('style');
  css.id = ID_CSS;
  css.textContent = CSS_TELA;
  document.head.appendChild(css);
  window.addEventListener('resize', () => { if (!reajustar()) centralizar(); agendarFolhaVisivel(enviar); });
}

/** Folha (1 = primeira) que cruza a linha do meio da janela; no vão entre folhas, a mais próxima; 0 se não há folhas. */
function folhaAtual(): number {
  const lista = folhas();
  if (lista.length === 0) return 0;
  const meio = raiz.clientHeight / 2;
  let melhor = 0;
  let distancia = Infinity;
  lista.forEach((f, i) => {
    const r = f.getBoundingClientRect();
    const d = meio < r.top ? r.top - meio : meio > r.bottom ? meio - r.bottom : 0;
    if (d < distancia) { distancia = d; melhor = i; }
  });
  return melhor + 1;
}

/** Centraliza as folhas na janela (translate antes da escala) e fixa o tamanho de rolagem. */
function centralizar(): void {
  const larguraNaTela = LARGURA_FOLHA_PX * zoom;
  const x = Math.max(golaEsquerda, (raiz.clientWidth - larguraNaTela) / 2);
  raiz.style.setProperty('--pmvni-tela-x', `${x}px`);
}

/** Zoom atual da tela (1 antes de qualquer `definirZoom`). */
export const zoomAtual = (): number => zoom;

/** Vão mínimo à esquerda das folhas (px de tela); recentraliza se a tela já está ativa. */
export function definirGola(px: number, enviar: Enviar): void {
  golaEsquerda = px;
  if (!ativa) return;
  const anterior = zoom;
  if (!reajustar()) centralizar();
  // A mudança da margem pode reajustar a largura sem cruzar um limiar do IntersectionObserver.
  if (zoom !== anterior) agendarFolhaVisivel(enviar);
}

/** Largura útil para a folha: a gola da esquerda (marcas e etiquetas de excluído) e a margem da direita ficam de fora,
 * senão o "Ajustar largura" empurrava a borda direita da folha para fora da janela (2026-11-17). */
function larguraUtil(): number {
  return raiz.clientWidth - Math.max(golaEsquerda, MARGEM_AJUSTE_PX) - MARGEM_AJUSTE_PX;
}

function zoomDoAjuste(modo: 'largura' | 'pagina', maximo?: number): number {
  let alvo = larguraUtil() / LARGURA_FOLHA_PX;
  if (modo === 'pagina') alvo = Math.min(alvo, (raiz.clientHeight - 2 * MARGEM_AJUSTE_PX) / ALTURA_FOLHA_PX);
  else if (maximo !== undefined) alvo = Math.min(alvo, maximo); // ex.: abrir em 100 %, ou menos se a janela for estreita
  return limitar(alvo, ZOOM_MIN_AJUSTE);
}

/** Com um ajuste em vigor, refaz o zoom para a janela/gola atuais. true = refez. */
function reajustar(): boolean {
  if (!ajusteVigente) return false;
  aplicarZoom(zoomDoAjuste(ajusteVigente.modo, ajusteVigente.maximo));
  return true;
}

function aplicarZoom(novo: number): void {
  const antes = zoom;
  const centroDoc = (window.scrollY + raiz.clientHeight / 2) / antes;
  zoom = novo;
  raiz.style.setProperty('--pmvni-zoom', String(zoom));
  centralizar();
  // offsetHeight é o layout sem transform; a rolagem acompanha o tamanho escalado.
  raiz.style.setProperty('--pmvni-tela-altura', `${document.body.offsetHeight * zoom}px`);
  if (antes !== zoom) {
    posicionarEtiquetas(zoom);
    window.scrollTo({ top: Math.max(0, centroDoc * zoom - raiz.clientHeight / 2), behavior: 'instant' });
  }
}

function limitar(z: number, minimo = ZOOM_MIN): number {
  return Math.min(ZOOM_MAX, Math.max(minimo, z));
}

function observar(enviar: Enviar): void {
  observador?.disconnect();
  observador = new IntersectionObserver(() => agendarFolhaVisivel(enviar), { threshold: [0, 0.05, 0.1, 0.2, 0.3, 0.4, 0.5, 0.6, 0.7, 0.8, 0.9, 1] });
  for (const f of folhas()) observador.observe(f);
  ultimaFolha = 0;
  agendarFolhaVisivel(enviar);
}

/** Avisa o host depois que a rolagem assenta, quando a folha ou o zoom mudou. */
function agendarFolhaVisivel(enviar: Enviar): void {
  window.clearTimeout(temporizador);
  temporizador = window.setTimeout(() => {
    const folha = folhaAtual();
    if (folha === 0 || (folha === ultimaFolha && zoom === ultimoZoomInformado)) return;
    ultimaFolha = folha;
    ultimoZoomInformado = zoom;
    enviar('folhaVisivel', 'folhaVisivel', estado());
  }, ESPERA_FOLHA_VISIVEL_MS);
}

function estado(): Record<string, unknown> {
  return { zoom, folha: folhaAtual(), total: folhas().length, rolagemY: Math.round(window.scrollY) };
}

function numeroOpcional(valor: unknown, nome: string): number | undefined {
  if (valor === undefined || valor === null) return undefined;
  if (typeof valor !== 'number' || !Number.isFinite(valor)) throw new ErroComposicao('zoom_invalido', `"${nome}" não é um número finito.`);
  return valor;
}

export function registrarTela(registrar: Registrar, enviar: Enviar): void {
  registrar('definirZoom', (dados) => {
    const pedido = numeroOpcional(dados.zoom, 'zoom');
    const ajustar = dados.ajustar;
    if (ajustar !== undefined && ajustar !== 'largura' && ajustar !== 'pagina') {
      throw new ErroComposicao('zoom_invalido', 'ajustar deve ser "largura" ou "pagina".');
    }
    const transbordam = dados.transbordam;
    if (transbordam !== undefined && (!Array.isArray(transbordam) || transbordam.some((n) => !Number.isInteger(n)))) {
      throw new ErroComposicao('zoom_invalido', 'transbordam deve ser uma lista de números de folha.');
    }
    ativar(enviar);
    const lista = folhas();
    if (transbordam) {
      lista.forEach((f, i) => f.toggleAttribute(ATR_TRANSBORDA, transbordam.includes(i + 1)));
    }
    const maximo = numeroOpcional(dados.maximo, 'maximo');
    if (ajustar === 'largura' || ajustar === 'pagina') {
      ajusteVigente = { modo: ajustar, maximo };
      aplicarZoom(zoomDoAjuste(ajustar, maximo));
    } else {
      if (pedido !== undefined) ajusteVigente = null;
      // Atualizar só a faixa de transbordamento preserva ajustes abaixo do mínimo manual.
      aplicarZoom(pedido === undefined ? zoom : limitar(pedido));
    }
    observar(enviar);
    return { tipo: 'folhaVisivel', dados: estado() };
  });

  registrar('rolarPara', (dados) => {
    if (typeof dados.ref === 'string') {
      rolarAteRef(dados.ref);
    } else if (typeof dados.folha === 'number' && Number.isInteger(dados.folha)) {
      const f = folhas()[dados.folha - 1];
      if (!f) throw new ErroComposicao('folha_inexistente', `O documento não tem a folha ${dados.folha}.`);
      irPara(f, 8 * PX_POR_MM * zoom);
    } else {
      throw new ErroComposicao('rolagem_invalida', 'rolarPara pede "folha" (inteiro) ou "ref" (texto).');
    }
    return { tipo: 'folhaVisivel', dados: estado() };
  });
}

function irPara(destino: HTMLElement, ajuste: number): void {
  window.scrollTo({ top: Math.max(0, window.scrollY + destino.getBoundingClientRect().top - ajuste), behavior: 'instant' });
}

/** Rola até o bloco `[data-ref]` (o primeiro pedaço dele nas folhas). Blocos no alto da folha: mostra a folha inteira
 * (cabeçalho incluído); os demais ficam um pouco abaixo do topo. Sem folha com o bloco: 'ref_inexistente'. */
export function rolarAteRef(ref: string): void {
  const alvo = folhas().map((f) => f.querySelector<HTMLElement>(`.area [data-ref="${CSS.escape(ref)}"]`)).find((e) => e !== null && e !== undefined);
  if (!alvo) throw new ErroComposicao('ref_inexistente', `Nenhuma folha mostra o bloco "${ref}".`);
  const folha = alvo.closest<HTMLElement>('section.folha')!;
  const naFolha = alvo.getBoundingClientRect().top - folha.getBoundingClientRect().top;
  const naFolhaTopo = naFolha < 40 * PX_POR_MM * zoom;
  irPara(naFolhaTopo ? folha : alvo, naFolhaTopo ? 8 * PX_POR_MM * zoom : 16);
}
