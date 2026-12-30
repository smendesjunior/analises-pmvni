const encoder = new TextEncoder();
const hash = /^[0-9a-f]{64}$/;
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

export default {
  async fetch(request, env) {
    try {
      const url = new URL(request.url);
      const path = /^\/([0-9A-F]{32})$/.exec(url.pathname);
      if (!path) return reply(404);
      if (!/^[0-9a-f]{64}$/.test(env.HMAC_SECRET)) return reply(503);
      const key = await crypto.subtle.importKey('raw', encoder.encode(env.HMAC_SECRET),
        {name:'HMAC',hash:'SHA-256'}, false, ['sign']);
      const tag = path[1];
      if (url.searchParams.has('_format') || url.searchParams.has('_secretCode') ||
          request.headers.get('accept')?.includes('application/validador-iti+json'))
        return reply(403, 'Use o envio manual no VALIDAR. O arquivo é privado.');
      if (url.search) return reply(400);
      if (request.method === 'PUT') {
        const digest = request.headers.get('x-pmvni-hash') || '';
        const count = request.headers.get('x-pmvni-count') || '';
        const proof = request.headers.get('x-pmvni-proof') || '';
        if (Number(request.headers.get('content-length')) > 0) return reply(413);
        if (!hash.test(digest) || !/^[12]$/.test(count) ||
            !equal(proof, await mac(key,'registro:'+tag+':'+count+':'+digest))) return reply(403);
        // Uma chave por etapa. Repetir uma publicação parcial não substitui a coassinatura.
        const name = tag+':'+count;
        const old = await env.PMVNI_HASHES.get(name);
        if (old && old !== digest) return reply(409);
        if (!old) await env.PMVNI_HASHES.put(name, digest);
        return reply(200, digest);
      }
      if (request.method !== 'GET') return reply(405);
      const final = await env.PMVNI_HASHES.get(tag+':2');
      const digest = final || await env.PMVNI_HASHES.get(tag+':1');
      if (!digest) return page(404, '', false);
      if (!hash.test(digest)) return reply(503);
      return page(200, digest, !!final, tag === '15AD1B2DEF768B58A975290BA113D592');
    } catch { return reply(503, 'Consulta indisponível. Tente novamente.'); }
  }
};

function page(status, digest, final, amostra) {
  const nonce = crypto.randomUUID();
  const policy = headers['Content-Security-Policy']+"; style-src 'nonce-"+nonce+"'; script-src 'nonce-"+nonce+"'";
  const info = amostra ? 'Demonstração sem valor oficial · certificado fictício' : final ? 'Duas assinaturas registradas' : 'Uma assinatura registrada · coassinatura pendente';
  return new Response(`<!doctype html><html lang="pt-BR"><meta charset="utf-8">
<meta name="viewport" content="width=device-width,initial-scale=1">
<title>Conferir projeto | Venda Nova do Imigrante</title>
<style nonce="${nonce}">
*{box-sizing:border-box}body{margin:0;background:#f4f7f5;color:#21382e;font:1rem/1.55 system-ui,sans-serif}
header{background:#064728;color:white;border-bottom:4px solid #e9bc41}header div,main{max-width:38rem;margin:auto;padding:1.6rem}
header strong,small{display:block}h1{font-size:1.85rem;letter-spacing:-.04em;line-height:1.18;color:#064728}
section{background:white;border:1px solid #dce3de;padding:1.25rem;border-radius:.7rem;margin:1.6rem 0}
label,output{display:block;font-weight:650}input{max-width:100%;margin:1rem 0;font:inherit}
input::file-selector-button{background:#065427;color:white;border:0;border-radius:.4rem;padding:.8rem 1rem;cursor:pointer}
a{color:#00563c;font-weight:600}code{overflow-wrap:anywhere}output[data-erro]{color:#962f15}
</style><header><div><strong>Prefeitura de Venda Nova do Imigrante</strong><small>Secretaria de Obras e Serviços Públicos</small></div></header>
<main><h1>Conferir projeto aprovado</h1>
${digest ? `<p>${info}</p>
<section><label for="arquivo">Selecione o PDF para comparar</label>
<input type="file" id="arquivo" accept=".pdf,application/pdf"><output id="resultado" aria-live="polite"></output>
<small>A comparação acontece neste dispositivo. Seu arquivo permanece aqui.</small></section>
<details><summary>SHA-256 da via registrada</summary><code>${digest}</code></details>
<script nonce="${nonce}">
const input=document.querySelector('input'), result=document.querySelector('output');
input.onchange=async()=>{
  const file=input.files[0];
  result.removeAttribute('data-erro');
  result.textContent=file?'Comparando…':'';
  if (!file) return;
  try{
    const bytes=await crypto.subtle.digest('SHA-256',await file.arrayBuffer());
    const actual=Array.from(new Uint8Array(bytes), b=>b.toString(16).padStart(2,'0')).join('');
    if(input.files[0]!==file)return;
    const same=actual==='${digest}';
    result.toggleAttribute('data-erro',!same);
    result.textContent=same?'O PDF é idêntico à via registrada.':'O PDF é diferente da via registrada. Confira se recebeu a última versão.';
  }catch{if(input.files[0]===file)result.textContent='Não foi possível comparar. Tente em um computador.'}
};
</script>` : '<p>Registro ainda não disponível. Aguarde a publicação ou consulte a Secretaria.</p>'}
<h2>Assinaturas digitais</h2><p>O QR sozinho não comprova a autenticidade da prancha impressa. Para conferir a validade das assinaturas, envie o PDF manualmente ao ITI.</p>
<a rel="noreferrer" href="https://validar.iti.gov.br/">Abrir o VALIDAR do ITI ↗</a></main></html>`,
    {status, headers:{...headers,'Content-Type':'text/html; charset=utf-8','Content-Security-Policy':policy}});
}
