import * as pdfjs from './pdfjs/build/pdf.min.mjs';
pdfjs.GlobalWorkerOptions.workerSrc = './pdfjs/build/pdf.worker.min.mjs';
const $ = id => document.getElementById(id);
const painel = document.querySelector('main'), canvas = document.querySelector('canvas');
const base = new URL('pdfjs/', location.href).href;
let pdf, pagina, numero = 1, zoom = 1, pedido, geracao = 0, ajustar, encerrado = false;
function erro(e, agora) {
    if (encerrado || geracao !== agora || e?.name === 'RenderingCancelledException') return;
    pedido = null;
    $('estado').textContent = 'Não foi possível exibir a página. Salve o documento para verificar o arquivo.';
    canvas.hidden = true;
}
async function pintar(n, fator, inicio, agora) {
    pedido?.cancel();
    if (pedido) await pedido.promise.catch(() => {});
    if (geracao !== agora) return;
    const alvo = Math.min(pdf.numPages, Math.max(1, Math.floor(n || 1)));
    if (numero !== alvo) { pagina?.cleanup(); pagina = null; }
    numero = alvo;
    zoom = Math.min(6, Math.max(0.4, fator));
    document.documentElement.style.setProperty('--barra', document.querySelector('header').offsetHeight + 'px');
    const folha = pagina ?? await pdf.getPage(numero);
    if (geracao !== agora) return;
    pagina = folha;
    const original = pagina.getViewport({scale: 1});
    const largura = Math.max(1, painel.clientWidth - 14);
    const visual = pagina.getViewport({scale: zoom * largura / original.width});
    // Uma única página e no máximo seis milhões de pixels no plano de desenho.
    const escala = Math.min(devicePixelRatio, Math.sqrt(6000000 / (visual.width * visual.height)),
        8192 / visual.width, 8192 / visual.height);
    canvas.width = Math.max(1, Math.floor(visual.width * escala));
    canvas.height = Math.max(1, Math.floor(visual.height * escala));
    canvas.style.width = visual.width + 'px';
    canvas.style.height = visual.height + 'px';
    canvas.setAttribute('aria-label', 'Página ' + numero + ' de ' + pdf.numPages);
    $('ant').disabled = numero === 1;
    $('prox').disabled = numero === pdf.numPages;
    $('p').value = numero;
    $('zoom').textContent = Math.round(100 * zoom) + '%';
    const tarefa = pagina.render({canvasContext:canvas.getContext('2d',{alpha:false}), viewport:visual,
        transform:[escala,0,0,escala,0,0],annotationMode:pdfjs.AnnotationMode.ENABLE});
    pedido = tarefa;
    await tarefa.promise;
    if (geracao !== agora) return;
    pedido = null;
    $('estado').textContent = '';
    canvas.hidden = false;
    if (inicio) painel.scrollTo(0,0);
}
function ir(n = numero, z = zoom, inicio = true) {
    if (encerrado || !pdf) return;
    const agora = ++geracao;
    pintar(n,z,inicio,agora).catch(e => erro(e, agora));
}
$('ant').onclick = () => ir(numero-1);
$('prox').onclick = () => ir(numero+1);
$('ajuste').onclick = () => ir(numero, 1);
$('menos').onclick = () => ir(numero, zoom / 1.2, false);
$('mais').onclick = () => ir(numero, zoom * 1.2, false);
$('p').onchange = () => ir(Number($('p').value));
document.addEventListener('keydown', e => {
    if (e.target.tagName === 'INPUT') return;
    if (e.key === 'PageDown') { e.preventDefault(); ir(numero+1); }
    if (e.key === 'PageUp') { e.preventDefault(); ir(numero-1); }
});
addEventListener('resize', () => { clearTimeout(ajustar); ajustar = setTimeout(() => ir(numero,zoom,false),120); });
addEventListener('pagehide', () => { encerrado = true; ++geracao; clearTimeout(ajustar); pedido?.cancel(); pdf?.destroy(); });
try {
    pdf = await pdfjs.getDocument({url:new URL('documento.pdf', location.href).href, standardFontDataUrl:base+'standard_fonts/',
        cMapUrl:base+'cmaps/', cMapPacked:true, wasmUrl:base+'wasm/', isEvalSupported:false, enableXfa:false,
        maxImageSize:24000000, disableRange:true, disableStream:false, disableAutoFetch:true}).promise;
    if (encerrado) await pdf.destroy();
    else {
        $('total').textContent = 'de ' + pdf.numPages;
        $('p').max = pdf.numPages;
        ir();
    }
} catch (e) { erro(e, 0); }
