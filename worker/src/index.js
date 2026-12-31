import {pagina} from './pagina.js';

const encoder = new TextEncoder();
const hash = /^[0-9a-f]{64}$/;
const amostra = '15AD1B2DEF768B58A975290BA113D592';
const headers = {
  'Cache-Control':'no-store', 'Referrer-Policy':'no-referrer',
  'X-Content-Type-Options':'nosniff', 'X-Robots-Tag':'noindex, nofollow',
  'Content-Security-Policy':"default-src 'none'; frame-ancestors 'none'; base-uri 'none'; form-action 'none'"
};
function reply(status, text = '') { return new Response(text, {status, headers}); }
async function mac(key, message) {
  const bytes = await crypto.subtle.sign('HMAC', key, encoder.encode(message));
  return Array.from(new Uint8Array(bytes), b => b.toString(16).padStart(2, '0')).join('');
}
function equal(a,b) {
  if (a.length !== b.length) return false;
  let diff = 0;
  for (let i=0; i<a.length; i++) diff |= a.charCodeAt(i) ^ b.charCodeAt(i);
  return diff === 0;
}

function campos(d) {
  if (!d || typeof d !== 'object' || Array.isArray(d) || Object.keys(d).length !== 5) return null;
  const {peticao, profissional, requerente, data, aprovador} = d;
  if (typeof peticao !== 'string' || !/^[\p{L}\p{N} ./_-]{0,80}$/u.test(peticao) ||
      typeof data !== 'string' || !/^\d{4}-\d{2}-\d{2}$/.test(data) ||
      !Number.isFinite(Date.parse(data)) || new Date(data).toISOString().slice(0,10) !== data) return null;
  for (const nome of [profissional, requerente, aprovador])
    if (typeof nome !== 'string' || !/^[\p{L}\p{M} .&'’-]{0,160}$/u.test(nome)) return null;
  return {peticao, profissional, requerente, data, aprovador};
}

function camposDespacho(d) {
  if (!d || typeof d !== 'object' || Array.isArray(d) || Object.keys(d).length !== 2) return null;
  const {data, emitente} = d;
  if (typeof data !== 'string' || !/^\d{4}-\d{2}-\d{2}$/.test(data) ||
      !Number.isFinite(Date.parse(data)) || new Date(data).toISOString().slice(0,10) !== data ||
      typeof emitente !== 'string' || !/^[\p{L}\p{M} .&'’-]{0,160}$/u.test(emitente)) return null;
  return {data,emitente};
}

function lerDespacho(valor) {
  if (valor == null) return null;
  const registro = JSON.parse(valor);
  const dados = camposDespacho(registro.dados);
  if (!hash.test(registro.digest) || !dados || !/^[01]$/.test(registro.count)) throw new Error('Registro de despacho incompleto');
  return {digest:registro.digest, count:registro.count, dados};
}

function ler(valor) {
  if (valor == null) return null;
  // O KV pré-existente guarda apenas o hash de cada revisão.
  if (hash.test(valor)) return {digest:valor, dados:null};
  const registro = JSON.parse(valor);
  const dados = campos(registro.dados);
  if (!hash.test(registro.digest) || !dados) throw new Error('Registro incompleto');
  return {digest:registro.digest, dados};
}

async function registrar(request, env, tag) {
  const despacho = tag.startsWith('D-');
  const digest = request.headers.get('x-pmvni-hash') || '';
  const count = request.headers.get('x-pmvni-count') || '';
  const proof = request.headers.get('x-pmvni-proof') || '';
  const payload = request.headers.get('x-pmvni-dados');
  const tamanho = request.headers.get('content-length');
  if ((request.body !== null && tamanho !== '0') || Number(tamanho) > 0) return reply(413);
  if (payload !== null && (!payload || payload.length > 8192)) return reply(400);
  const key = await crypto.subtle.importKey('raw', encoder.encode(env.HMAC_SECRET),
    {name:'HMAC',hash:'SHA-256'}, false, ['sign']);
  const mensagem = 'registro:'+tag+':'+count+':'+digest+(payload === null ? '' : ':'+payload);
  if (!hash.test(digest) || !(despacho ? /^[01]$/ : /^[12]$/).test(count) || !equal(proof, await mac(key, mensagem))) return reply(403);

  let dados = null;
  if (payload !== null) {
    try {
      const bytes = Uint8Array.from(atob(payload), c => c.charCodeAt(0));
      dados = (despacho ? camposDespacho : campos)(JSON.parse(new TextDecoder('utf-8',{fatal:true}).decode(bytes)));
    } catch { return reply(400); }
    if (!dados) return reply(400);
  }
  if (despacho && !dados) return reply(400);
  // Só encaminhe os dados já autorizados. O KV legado permanece disponível para leitura.
  if (!env.PMVNI_REGISTROS) return reply(503);
  return objeto(env, tag).fetch(new Request(request.url, {
    method:'PUT', body:JSON.stringify({digest,count,dados})
  }));
}

function objeto(env, tag) {
  const registros = env.PMVNI_REGISTROS;
  return registros.get(registros.idFromName(tag));
}

async function legado(env, tag) {
  if (tag.startsWith('D-')) return {despacho:lerDespacho(await env.PMVNI_HASHES.get(tag+':despacho'))};
  const [primeira, final] = await Promise.all([':1',':2'].map(s => env.PMVNI_HASHES.get(tag+s)));
  return {primeira:ler(primeira), final:ler(final)};
}

// O binding é privado. Existe um único objeto por código e as duas etapas são persistidas
// juntas. A primeira gravação importa o acervo anterior sem sobrescrevê-lo.
export class RegistroPorCodigo {
  constructor(ctx,env) { this.ctx = ctx; this.env = env; }

  async fetch(request) {
    const tag = new URL(request.url).pathname.slice(1);
    const entrada = request.method === 'PUT' ? await request.json() : null;
    return this.ctx.blockConcurrencyWhile(async () => {
      const registro = await this.ctx.storage.get('registro') ?? await legado(this.env,tag);
      if (!entrada) return Response.json(registro);
      const {digest,count,dados} = entrada;
      if (tag.startsWith('D-')) {
        const novo = {digest,count,dados};
        if (registro.despacho && JSON.stringify(registro.despacho) !== JSON.stringify(novo)) return reply(409);
        registro.despacho = novo;
      } else {
        const etapa = count === '1' ? 'primeira' : 'final';
        const anterior = registro[etapa];
        if (anterior && anterior.digest !== digest) return reply(409);
        if (dados && [registro.primeira,registro.final].some(r =>
          r?.dados && JSON.stringify(r.dados) !== JSON.stringify(dados))) return reply(409);
        registro[etapa] = {digest,dados:anterior?.dados ?? dados};
      }
      await this.ctx.storage.put('registro',registro);
      return reply(200,digest);
    });
  }
}

async function consultar(request,env,tag) {
  if (!env.PMVNI_REGISTROS) return legado(env,tag);
  const resposta = await objeto(env,tag).fetch(new Request(request.url));
  if (!resposta.ok) throw new Error('Registro indisponível');
  return resposta.json();
}

export default {
  async fetch(request, env) {
    let tag = '';
    const exibir = (status, estado, dados) => pagina(headers, status, estado, tag, dados);
    try {
      const url = new URL(request.url);
      if (request.method === 'GET' && url.pathname === '/' && !url.search) return exibir(200, 'inicio');
      if (request.method === 'GET' && url.pathname === '/consultar') {
        const codigo = (url.searchParams.get('codigo') || '').replace(/\s+/g,'').toUpperCase();
        if (url.searchParams.size !== 1 || !/^(?:D-)?[0-9A-F]{32}$/.test(codigo)) return exibir(400,'invalido');
        return new Response(null,{status:303,headers:{...headers,Location:'/'+codigo}});
      }
      const path = /^\/((?:D-)?[0-9A-F]{32})$/.exec(url.pathname);
      if (!path) return request.method === 'GET' ? exibir(404, 'invalido') : reply(404);
      tag = path[1];
      if (url.searchParams.has('_format') || url.searchParams.has('_secretCode') ||
          request.headers.get('accept')?.includes('application/validador-iti+json'))
        return reply(403, 'Arquivo privado. Consulte o registro pelo QR.');
      if (url.search) return reply(400);
      if (!hash.test(env.HMAC_SECRET)) return request.method === 'GET' ? exibir(503, 'indisponivel') : reply(503);
      if (request.method === 'PUT') return await registrar(request, env, tag);
      if (request.method !== 'GET') return reply(405);
      const {despacho,primeira,final} = await consultar(request,env,tag);
      if (tag.startsWith('D-')) {
        return despacho ? exibir(200, 'despacho', despacho.dados) : exibir(404, 'ausente');
      }
      const atual = final || primeira;
      if (!atual) return exibir(404, 'ausente');
      if (tag === amostra) return exibir(200, 'demonstracao');
      const dados = atual.dados ?? primeira?.dados ?? null;
      return exibir(200, 'verificado', dados);
    } catch {
      return request.method === 'GET' ? exibir(503, 'indisponivel') : reply(503);
    }
  }
};
