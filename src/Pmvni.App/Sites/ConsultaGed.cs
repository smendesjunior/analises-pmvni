using System.Globalization;
using System.Text.Json;
using Microsoft.Web.WebView2.Core;

namespace Pmvni.App;

sealed class SessaoGedNecessariaException() : InvalidOperationException("Entre no Essencial e consulte o GED novamente.") { }

static class ConsultaGed
{
    public static async Task<IReadOnlyList<string>> ListarAsync(CoreWebView2 core, string numero, int ano, CancellationToken ct)
    {
        var resposta = await ExecutarAsync(core, numero, ano, -1, ct);
        return resposta.GetProperty("titulos").Deserialize<string[]>() ?? [];
    }

    public static async Task AbrirAsync(CoreWebView2 core, string numero, int ano, int indice, CancellationToken ct)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(indice);
        await ExecutarAsync(core, numero, ano, indice, ct);
    }

    static async Task<JsonElement> ExecutarAsync(CoreWebView2 core, string numero, int ano, int indice, CancellationToken ct)
    {
        if (!int.TryParse(numero, NumberStyles.None, CultureInfo.InvariantCulture, out var n) || n < 1 || ano is < 2014 or > 9999)
            throw new ArgumentException("Confira o número e o ano do protocolo.");
        string tentativa = Guid.NewGuid().ToString("N");
        var script = ScriptsSites.Chamar(Operar, new { numero = n, ano, indice, tentativa });
        for (var i = 0; i < 200; i++)
        {
            ct.ThrowIfCancellationRequested();
            var raw = await core.ExecuteScriptAsync(script);
            using var json = JsonDocument.Parse(raw);
            var r = json.RootElement;
            if (r.ValueKind != JsonValueKind.Object)
                throw new InvalidOperationException("Não foi possível ler a tela de consulta do Essencial.");
            if (r.TryGetProperty("login", out _)) throw new SessaoGedNecessariaException();
            if (r.TryGetProperty("erro", out var erro)) throw new InvalidOperationException(erro.GetString());
            if (r.TryGetProperty("ok", out _)) return r.Clone();
            await Task.Delay(250, ct);
        }
        throw new TimeoutException("O Essencial não apresentou a tela esperada para este protocolo.");
    }

    const string Operar = """
    a => {
      const origem = 'https://vendanova.essencialbpms.com.br';
      const chave = a.numero + '/' + a.ano;
      const erro = erro => ({erro});
      const atualizar = () => erro('A lista do GED mudou. Consulte os documentos novamente.');
      if (location.origin !== origem || document.querySelector('input[type=password]')?.getClientRects().length) return {login:true};
      const s = window.__pmvniConsultaGed ??= {listas:new Map()};
      if (s.tentativa !== a.tentativa) {
        Object.assign(s,{tentativa:a.tentativa,passo:'menu',feitos:new Set(),docs:[],grupo:0});
      }
      const d=document;
      const vis = e => e?.getClientRects().length && d.defaultView.getComputedStyle(e).visibility !== 'hidden';
      const all = (sel,r=d) => [...r.querySelectorAll(sel)].filter(vis);
      const txt = e => (e?.innerText || e?.textContent || '').replace(/\s+/g,' ').trim();
      const norm = t => t.normalize('NFD').replace(/[\u0300-\u036f]/g,'').trim().toLowerCase();
      const label = e => [txt(e),e.title,e.getAttribute('aria-label'),e.getAttribute('data-original-title'),e.getAttribute('uib-tooltip'),e.getAttribute('md-tooltip')].filter(Boolean).join(' ');
      const ctl = 'a,button,[role=button],[ng-click],[data-ng-click],md-menu-item';
      const clickable = (r=d) => all(ctl,r);
      const click = e => { e.click(); return {}; };
      const once = (key,e) => { if (e && !s.feitos.has(key)) {s.feitos.add(key);return click(e);} return {}; };
      const hasProto = t => new RegExp('(?:^|\\b)protocolo\\s*[-:#]?\\s*0*'+a.numero+'\\s*/\\s*'+a.ano+'(?!\\d)','i').test(t);
      const stale = () => { s.listas.delete(chave); return atualizar(); };
      if (all('input[type=password]').length) return {login:true};
      const tab = all('a,button,li,[role=tab],md-tab-item,span').find(e=>/^documentos\s*[-(]?\s*\d+\)?$/i.test(txt(e)));
      const protocoloNoDetalhe = all('span,label,b,strong,div,dt,p,td,th,h1,h2,h3,h4,h5,small').some(e=>{
        const valor=txt(e);
        if(/^protocolo\s*:?$/i.test(valor)) return hasProto(valor+' '+txt(e.nextElementSibling)) || hasProto(txt(e.parentElement).slice(0,64));
        return /^protocolo\b/i.test(valor) && valor.length<64 && hasProto(valor);
      });
      if(s.passo==='menu' && tab && protocoloNoDetalhe)s.passo='detalhe';
      const inp = all('input').find(e=>/buscar protocolos?|insira a busca/i.test(e.placeholder || ''));
      if(s.passo === 'menu' && !inp){
        if(d.location.hash!=='#!/protocolo')d.location.hash='!/protocolo';
        return {};
      }
      if(s.passo === 'menu' && inp){
        const form = inp.closest('form') || inp.closest('.panel') || d.body;
        const set = (e,v) => { e.value=v; for(const type of ['input','change']) e.dispatchEvent(new d.defaultView.Event(type,{bubbles:true})); };
        const ano = all('select',form).find(e=>[...e.options].some(o=>txt(o)===String(a.ano)));
        const tipo = all('select',form).find(e=>[...e.options].some(o=>norm(txt(o))==='numero do protocolo'));
        if(!ano || !tipo) return {};
        set(tipo,[...tipo.options].find(o=>norm(txt(o))==='numero do protocolo').value);
        set(ano,[...ano.options].find(o=>txt(o)===String(a.ano)).value);
        set(inp,String(a.numero));
        s.passo='buscaPreenchida'; return {};
      }
      if(s.passo==='buscaPreenchida' && inp){
        const modelo=d.defaultView.angular?.element(inp).controller('ngModel');
        if(modelo && String(modelo.$viewValue)!==String(a.numero)){modelo.$setViewValue(inp.value);modelo.$commitViewValue();}
        if(inp.value!==String(a.numero))return erro('O GED não aceitou o número de protocolo.');
        const buscar = all('button[ng-click^=searchProtocolsByNumberOrName]')[0];
        if(!buscar) return {};
        s.passo='resultado'; return click(buscar);
      }
      if(s.passo==='resultado'){
        const buttons = clickable().filter(e=>norm(txt(e))==='abrir');
        for(const b of buttons){
          for(let p=b.parentElement;p && p!==d.body;p=p.parentElement){
            if(clickable(p).filter(e=>norm(txt(e))==='abrir').length>1) break;
            if(hasProto(txt(p))){s.passo='detalhe'; return click(b);}
          }
        }
        if(/nenhum protocolo encontrado|nenhum registro encontrado/i.test(txt(d.body))) return erro('O GED não encontrou o protocolo '+chave+'.');
        return {};
      }
      if (!tab || !protocoloNoDetalhe) return {};
      const count = Number(txt(tab).match(/\d+/)[0]);
      const eyes = e => /visualizar|abrir documento/.test(norm(label(e))) || e.matches('.fa-eye,.glyphicon-eye-open') || !!e.querySelector('.fa-eye,.glyphicon-eye-open');
      const bars = e => e.matches('.fa-bars,.glyphicon-menu-hamburger,.fa-list') || !!e.querySelector('.fa-bars,.glyphicon-menu-hamburger,.fa-list');
      const controlesDocumento = all('.opcoesMenuDosDocumentosListados');
      const candidatos = controlesDocumento.length ? controlesDocumento.flatMap(e=>clickable(e)) : clickable();
      const actions = candidatos.filter(e=>(eyes(e)||bars(e)) && !e.closest('.dropdown-menu,md-menu-content,[role=menu]'));
      const leaves = actions.filter(e=>!actions.some(x=>x!==e && e.contains(x)));
      if(leaves.length!==count) return once('tab',tab.closest('a,button,[role=tab]')||tab);
      const row = e => {for(let p=e.parentElement;p && p!==d.body;p=p.parentElement){
        if(leaves.filter(x=>p.contains(x)).length>1) break;
        const t=txt(p).replace(/visualizar documento/ig,'').trim();
        if(t && !/^(abrir|visualizar|opções)$/i.test(t))return p;
      }return null;};
      const identity = e => {
        const link=e.getAttribute('href')||'';
        const repeat=e.closest('[ng-repeat],[data-ng-repeat]');
        const variavel=(repeat?.getAttribute('ng-repeat') || repeat?.getAttribute('data-ng-repeat') || '').match(/(?:^\s*|,\s*)(\w+)\s*\)?\s+in\s+/)?.[1];
        const modelo=variavel && d.defaultView.angular?.element(repeat).scope()?.[variavel];
        const idModelo=modelo && (modelo.idDocumento || modelo.idArquivo || modelo.idAnexo || modelo.id);
        return [e.getAttribute('data-id'),e.getAttribute('data-document-id'),typeof idModelo==='string'||typeof idModelo==='number'?idModelo:'',link.startsWith('#')||/^javascript:/i.test(link)?'':link].filter(Boolean).join('|');
      };
      const add = (titulo,id,el,parent,restrito=false) => s.docs.push({titulo,id,el,parent,restrito});
      while(s.grupo<leaves.length){
        const b=leaves[s.grupo], linha=b.closest('.turnArea'), p=linha?.querySelector('.col-md-8') || row(b);
        if(!p) return erro('O GED não identificou o título de um documento.');
        const rotulo=p.cloneNode(true); rotulo.querySelectorAll('button,a,[role=menu],.dropdown-menu,md-menu-content,.popover-content').forEach(e=>e.remove());
        const nome=txt(rotulo).replace(/visualizar documento/ig,'').replace(/\s*-\s*$/,'').trim();
        if(!bars(b)){add(nome,identity(b),b,null);s.grupo++;continue;}
        if(!s.feitos.has('grupo'+s.grupo) && !all('.dropdown-menu,md-menu-content,[role=menu],.popover-content',p).length)return once('grupo'+s.grupo,b);
        const menu=all('.dropdown-menu,md-menu-content,[role=menu],.popover-content').filter(e=>!e.parentElement.closest('.dropdown-menu,md-menu-content,[role=menu]'));
        if(menu.length!==1)return {};
        const itens=clickable(menu[0]).filter(e=>!clickable(e).length && !/solicitar|historico|permissao/i.test(norm(label(e)+' '+e.getAttribute('ng-click'))) && (eyes(e) || /^(abrir|ver|exibir)\b/.test(norm(label(e))) || /\.(pdf|png|jpe?g|docx?)(\b|$)/i.test(label(e))) && !/excluir|editar|assinar|baixar|desentranhar|cancelar|imprimir/i.test(label(e)));
        const restrito=clickable(menu[0]).some(e=>(e.getAttribute('ng-click')||'').includes('solicitarVisualizacaoDoDocumento'));
        if(restrito && !itens.length)add(nome+' (acesso restrito)',identity(b),null,null,true);
        else if(!itens.length)return erro('O GED não apresentou ações de visualização reconhecidas para '+nome+'.');
        for(const item of itens){const nomeItem=txt(item)||item.title;if(!nomeItem)return erro('Há um anexo sem identificação em '+nome+'.');add(nome+' — '+nomeItem,identity(item),item,b);}
        const fundo=all('md-backdrop.md-menu-backdrop,md-backdrop').at(-1);
        if(fundo)fundo.click();else b.click();
        s.grupo++;return {};
      }
      const ids=s.docs.map(x=>JSON.stringify([x.titulo,x.id]));
      if(a.indice<0){s.listas.set(chave,ids);return {ok:true,titulos:s.docs.map(x=>x.titulo)};}
      const anteriores=s.listas.get(chave) || [];
      const esperado=anteriores[a.indice];
      if(!esperado || anteriores.filter(id=>id===esperado).length!==1 || ids.filter(id=>id===esperado).length!==1)return stale();
      const alvo=s.docs[ids.indexOf(esperado)];
      if(alvo.restrito)return erro('O GED exige autorização para visualizar este documento.');
      if(alvo.parent&&!vis(alvo.el))return once('abrirgrupo',alvo.parent);
      if(!alvo.el.isConnected || !vis(alvo.el))return stale();
      alvo.el.click();return {ok:true};
    }
    """;
}
