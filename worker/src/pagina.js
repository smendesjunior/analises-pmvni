import {marca,marcaEscura} from './marca.js';

const estados = {
  inicio:['verde','Consultar documento','Leia o QR Code da prancha ou do despacho para abrir o resultado. Se já tem o código, cole-o abaixo.','qr'],
  despacho:['verde','Código verificado','O código corresponde a um despacho registrado pela Secretaria.','check'],
  verificado:['verde','Código verificado','O código corresponde a uma aprovação registrada pela Secretaria.','check'],
  ausente:['vermelho','Código não verificado','O código não foi encontrado. Se a emissão é recente, aguarde um minuto e atualize a consulta.','x'],
  invalido:['vermelho','Código não verificado','O endereço está incompleto ou incorreto. Leia o QR Code impresso na prancha.','x'],
  indisponivel:['cinza','Consulta indisponível','Não foi possível consultar o registro agora. Tente novamente em instantes.','clock'],
  demonstracao:['azul','Demonstração','Estes dados são fictícios. Esta consulta de exemplo não tem valor oficial.','info']
};
const icones = {
  check:'<path d="m5 12 5 5L20 7"/>', x:'<path d="M6 6l12 12M18 6 6 18"/>',
  clock:'<circle cx="12" cy="12" r="9"/><path d="M12 7v5l3 2"/>',
  info:'<circle cx="12" cy="12" r="9"/><path d="M12 11v5M12 8v.3"/>',
  projeto:'<path d="M6 3h9l4 4v14H5V3h1Zm8 0v5h5M9 12h6M9 16h4"/>',
  pessoa:'<circle cx="12" cy="8" r="4"/><path d="M4 21v-2a5 5 0 0 1 5-5h6a5 5 0 0 1 5 5v2"/>',
  tecnico:'<path d="m3 21 9-18 9 18M6 13a9 9 0 0 0 12 0"/><circle cx="12" cy="5" r="2"/>',
  calendario:'<rect x="3" y="5" width="18" height="16" rx="3"/><path d="M3 10h18M8 3v4M16 3v4m-8 8h3"/>',
  assinatura:'<path d="M4 18 6 13 16 3a2 2 0 0 1 3 3L9 16l-5 2Zm10-13 3 3M3 21h18"/>',
  qr:'<path d="M3 3h6v6H3zM15 3h6v6h-6zM3 15h6v6H3zM14 14h3v3h4v4M14 19v2M21 14v.3"/>',
  refresh:'<path d="M4 5v5h5M20 19v-5h-5M4 10a8 8 0 0 1 15-2M20 14a8 8 0 0 1-15 2"/>'
};
function icone(id) {
  return '<svg aria-hidden="true" width="19" height="19" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-linecap="round" stroke-linejoin="round" stroke-width="1.65">'+icones[id]+'</svg>';
}
const escapar = s => s.replaceAll('&','&amp;').replaceAll('<','&lt;').replaceAll('>','&gt;');

function detalhes(dados) {
  if (!dados) return '<p class="anterior">Este código foi registrado antes da inclusão dos dados da prancha.</p>';
  const {peticao, profissional, requerente, data, aprovador} = dados;
  const campo = (id, rotulo, valor) => `<div class="campo"><dt>${icone(id)}${rotulo}</dt>
    <dd>${valor ? escapar(valor) : '<span>Não informado</span>'}</dd></div>`;
  if ('emitente' in dados) return `<section class="detalhes" aria-labelledby="titulo-dados">
    <h2 id="titulo-dados">Dados do despacho</h2><dl class="despacho">
    ${campo('calendario','Data do despacho',data.split('-').reverse().join('/'))}
    ${campo('assinatura','Emitido por',dados.emitente)}</dl></section>`;
  return `<section class="detalhes" aria-labelledby="titulo-dados"><h2 id="titulo-dados">Dados da aprovação</h2>
    <dl>${campo('projeto','Nº da petição',peticao)}${campo('calendario','Data da aprovação',data.split('-').reverse().join('/'))}
    ${campo('pessoa','Requerente ou proprietário',requerente)}${campo('tecnico','Profissional responsável',profissional)}
    ${campo('assinatura','Aprovado por',aprovador)}</dl></section>`;
}

export function pagina(headers, status, estado, tag, dados) {
  const [cor,titulo,descricao,simbolo] = estados[estado];
  const nonce = crypto.randomUUID().replaceAll('-','');
  const politica = headers['Content-Security-Policy']+"; img-src data:; style-src 'nonce-"+nonce+"'";
  const inicio = estado === 'inicio';
  const exemplo = estado === 'demonstracao';
  if (exemplo) dados = {peticao:'0000/2026',profissional:'Ana Exemplo',requerente:'João Exemplo',data:'2026-12-30',aprovador:'Equipe de demonstração'};
  const consultar = tag && status !== 200;
  const codigo = (tag.startsWith('D-') ? 'D-' : '') + tag.slice(-32).match(/.{8}/g)?.join('<wbr> ');
  const html = `<!doctype html>
<html lang="pt-BR"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1">
<meta name="theme-color" content="#e9e9ec"><title>Secretaria de Obras e Serviços Públicos | Verificador de autenticidade</title>
<style nonce="${nonce}">
*{box-sizing:border-box}
:root{color-scheme:light;--texto:#202126;--apoio:#545861;--linha:#161c2b22;--verde:#1f6347}
body{margin:0;color:var(--texto);background:radial-gradient(ellipse at top left,#f5f6f7,transparent 65%),#e6e6e9;
  font:15px/1.45 "Segoe UI Variable Text","Segoe UI",system-ui,sans-serif;min-height:100vh}
main{max-width:794px;margin:auto;padding:clamp(14px,4.8vh,56px) 18px 24px}
header,.documento{border-radius:24px;box-shadow:0 1px 2px #1e283212,0 6px 18px #1e283209,inset 0 1px #fff;
  border:1px solid #252d391c}
header{display:flex;align-items:center;gap:24px;padding:19px 28px;background:linear-gradient(115deg,#fff 41%,#f9fafb)}
header picture{width:218px;max-width:50%;flex:none}header img{display:block;width:100%;height:auto;mix-blend-mode:multiply}
.marca{position:relative;display:grid;gap:2px;padding:3px 0 3px 21px;line-height:1.28}
.marca:before{content:"";position:absolute;left:0;top:0;bottom:0;width:3px;border-radius:3px;
 background:linear-gradient(#14a5d5 32%,transparent 32% 34%,#1e9661 34% 66%,transparent 66% 68%,#efbf39 68%)}
.marca strong{color:#1b593e;font-size:21px;letter-spacing:-.55px;font-weight:650}
.marca span{font-size:13px;color:var(--apoio)}
.documento{margin-top:10px;background:#f0f0f2;padding:7px;display:grid;gap:7px}
section,.codigo,.anterior{border:1px solid var(--linha);border-radius:17px;background:linear-gradient(115deg,#fdfdfe,#f8f8fa);
 box-shadow:0 1px 3px #16192509,inset 0 1px #fff;min-width:0}
.verde{--tinta:var(--verde);--fundo:#e4f2eb}
.vermelho{--tinta:#a92b38;--fundo:#fbe8e9}
.cinza{--tinta:#464e5b;--fundo:#edeff3}
.azul{--tinta:#2e5b83;--fundo:#e4edf7}
.situacao{display:flex;align-items:center;gap:21px;padding:25px;background:linear-gradient(110deg,var(--fundo),#fdfdfef5 88%)}
.selo{width:60px;height:60px;flex:none;border-radius:50%;background:linear-gradient(150deg,#ffffff18,transparent 72%),var(--tinta);
 color:white;box-shadow:inset 0 1px 1px #ffffff90,0 3px 6px #11271715,0 0 0 5px #ffffff87;display:grid;place-items:center}
.selo svg{width:34px;height:34px;stroke-width:2}
h1,h2,p,dl,dd{margin:0}
h1{font-size:clamp(23px,4vw,31px);font-weight:660;letter-spacing:-.85px;line-height:1.2;color:var(--tinta)}
.situacao p{margin-top:5px;color:#3e444d;font-size:15px}
.detalhes,.anterior{padding:20px 24px}
h2{font-size:20px;line-height:1.3;letter-spacing:-.5px;font-weight:630;margin-bottom:5px}
dl{display:grid;grid-template-columns:1fr 1fr;column-gap:26px}
.campo{min-width:0;padding:15px 0;border-bottom:1px solid #262b3719}
.despacho .campo{grid-column:1/-1}.campo:last-child{grid-column:1/-1;border:0;padding-bottom:2px}
dt,.codigo>span,footer,a{display:flex;align-items:center;gap:8px}
dt,.codigo>span{font-size:13px;color:var(--apoio)}
dd{margin:4px 0 0 27px;font-size:17px;font-weight:560;letter-spacing:-.25px;overflow-wrap:anywhere;line-height:1.32}
dd span{font-weight:400;color:var(--apoio)}
svg{flex:none}
.codigo{padding:15px 24px;display:flex;flex-wrap:wrap;align-items:center;justify-content:space-between;gap:6px 16px}
code{color:#343841;font:500 14px/1.6 Consolas,"Courier New",monospace;letter-spacing:.45px;user-select:all}
a{display:inline-flex;margin-top:13px;background:#ffffffc9;color:#282932;border:1px solid var(--linha);
 border-radius:30px;text-decoration:none;padding:7px 14px;font-size:14px;font-weight:550}
form{padding:19px 24px}
label{display:block;font-size:14px;font-weight:600;margin-bottom:8px}
.entrada{display:flex;gap:8px;flex-wrap:wrap}
.entrada input,.entrada button{font:inherit;min-width:0;border:1px solid var(--linha);border-radius:24px;padding:10px 16px}
.entrada input{flex:1 1 275px;width:100%;background:#fff;color:var(--texto)}
.entrada button{flex:1 0 auto;background:linear-gradient(140deg,#ffffff1a,transparent 55%),var(--verde);
 color:#fff;font-weight:600;box-shadow:0 2px 5px #132c221f,inset 0 1px #ffffff40;cursor:pointer}
.entrada button:hover{background:#164e37}
.entrada :focus-visible{outline:2px solid var(--verde);outline-offset:2px}
a:hover{background:#e4e5e7}a:focus-visible{outline:2px solid var(--tinta);outline-offset:2px}
footer{padding:15px 17px 0;gap:9px;color:var(--apoio);font-size:13px;align-items:flex-start}
@media(max-width:625px){
 main{padding:12px 10px 18px}header{padding:15px;gap:13px;border-radius:21px}
 header picture{width:42%}.marca{padding:1px 0 1px 12px}.marca strong{font-size:16px;letter-spacing:-.3px}
 .marca span{font-size:11px;line-height:1.3}
 .documento{margin-top:7px;padding:5px;gap:5px;border-radius:22px}
 .situacao{padding:20px 16px;gap:14px}.selo{width:41px;height:41px}.selo svg{width:25px;height:25px}
 .situacao p{font-size:14px}.detalhes,.anterior,.codigo{padding:15px 16px}
 dl{column-gap:10px}h2{font-size:18px}.campo{padding:11px 0}.campo:nth-child(n+3){grid-column:1/-1}
 dt{gap:6px;font-size:12px}dt svg{width:16px;height:16px}dd{font-size:16px;margin:4px 0 0 22px}
 code{font-size:clamp(11.5px,3.3vw,14px);letter-spacing:.1px}
 footer{font-size:12px;padding:12px 8px 0}
}
@media(max-width:360px){.marca span{display:none}.campo:nth-child(-n+2) dd{margin-left:0}dt{font-size:11px}.situacao{align-items:flex-start}h1{font-size:21px}}
@media screen and (prefers-color-scheme:dark){
 :root{color-scheme:dark;--texto:#f4f4f6;--apoio:#c6c8ce;--linha:#ffffff22}
 body{background:#19191b}
 header,.documento,section,.codigo,.anterior{background:#2b2c30;border-color:var(--linha);box-shadow:0 2px 5px #0003}
 header,.documento{background:#222326}
 header img{mix-blend-mode:normal}
 .marca strong{color:#a1dfc0}
 .verde{--tinta:#a1dfc0;--fundo:#21382e}
 .vermelho{--tinta:#ffb2b4;--fundo:#43272d}
 .azul{--tinta:#a9d5ff;--fundo:#213348}
 .cinza{--tinta:#e0e1e6;--fundo:#33353b}
 .situacao{background:var(--fundo)}
 .situacao p,code{color:var(--texto)}
 .selo{background:var(--tinta);color:#181a1c;box-shadow:0 0 0 5px #ffffff0f}
 .verde .selo{background:var(--verde);color:white}
 .campo{border-color:var(--linha)}
 a,.entrada input{background:#1c1d20;color:var(--texto)}
 .entrada :focus-visible{outline-color:#a1dfc0}
}
@media print{body{background:white}main{padding:0}a{display:none}.selo{color:var(--tinta)}}
</style></head>
<body><main class="${cor}">
<header><picture><source media="screen and (prefers-color-scheme: dark)" srcset="${marcaEscura}"><img src="${marca}" width="1771" height="578" alt="Prefeitura Municipal de Venda Nova do Imigrante, Espírito Santo"></picture>
<div class="marca"><span>Secretaria de Obras e Serviços Públicos</span><strong>Verificador de autenticidade</strong></div></header>
<article class="documento">
<section class="situacao" aria-labelledby="resultado"><div class="selo">${icone(simbolo)}</div><div>
<h1 id="resultado">${titulo}</h1><p>${descricao}</p>
${consultar ? `<a href="/${tag}">${icone('refresh')}Atualizar consulta</a>` : ''}</div></section>
${inicio ? `<form action="/consultar" method="get">
<label for="codigo">Código de verificação</label><div class="entrada">
<input id="codigo" name="codigo" placeholder="Informe o código do documento" required maxlength="48" autocapitalize="characters" spellcheck="false" autocomplete="off">
<button type="submit">Verificar código</button></div></form>` : status === 200 ? detalhes(dados) : ''}
${tag ? `<div class="codigo"><span>${icone('qr')}Código de verificação</span><code>${codigo}</code></div>` : ''}
</article>
<footer>${icone('info')}<p>${inicio ? 'O PDF permanece privado. A consulta exibe somente os dados registrados na emissão.' : exemplo ? 'Exemplo de verificação. Nenhum documento oficial está vinculado a este código.' : status === 200 ? 'Esta consulta confirma o registro do código. Compare os dados com o documento. A integridade do PDF e a validade das assinaturas exigem conferência do arquivo original.' : 'A consulta é feita pelo código do QR. Nenhum arquivo ou dado pessoal é solicitado.'}</p></footer>
</main></body></html>`;
  return new Response(html, {status, headers:{...headers,'Content-Type':'text/html; charset=utf-8','Content-Security-Policy':inicio ? politica.replace("form-action 'none'", "form-action 'self'") : politica}});
}
