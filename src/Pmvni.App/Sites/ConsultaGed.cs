using System.Globalization;
using System.Text.Json;
using Microsoft.Web.WebView2.Core;

namespace Pmvni.App;

sealed class SessaoGedNecessariaException() : InvalidOperationException(
    "O Essencial pediu login. Entre pelo Essencial na barra lateral (ou guarde o login do Essencial em Ajustes › Pastas e fontes de dados) e clique de novo.") { }

static class ConsultaGed
{
    /// <summary>2026-12-03 (usuário): o GED tem os processos a partir de 2024; antes disso, o acervo é o Alfresco.</summary>
    public const int AnoInicial = 2024;

    /// <summary>Quanto tempo o login automático (login guardado em Ajustes) tem para levar o Essencial à tela logada.</summary>
    static readonly TimeSpan EsperaLogin = TimeSpan.FromSeconds(15);

    public static Task PrepararAsync(CoreWebView2 core, Func<Task<bool>>? entrar, CancellationToken ct) =>
        AguardarTelaAsync(core, Preparar, entrar, ct);

    // O navegador dedicado pode estar na página inicial, no formulário pronto ou numa ficha.
    // A preparação não submete o formulário e só navega a partir da mesa autenticada.
    const string Preparar = """
        (() => {
          if(location.origin!=='https://vendanova.essencialbpms.com.br' || document.readyState==='loading')return {};
          if([...document.querySelectorAll('input[type=password]')].some(e=>e.getClientRects().length))return {login:true};
          if(location.hash==='#!/protocolo'){
            const form=document.querySelector('button[ng-click^="searchProtocolsByNumberOrName"]');
            const ficha=document.querySelector('button[ng-click^="voltar("]');
            return form?.getClientRects().length || ficha?.getClientRects().length ? {ok:true} : {};
          }
          if(window.angular && location.hash!=='#!/protocolo')location.hash='!/protocolo';
          return {};
        })()
        """;
    public static async Task<IReadOnlyList<string>> ListarAsync(CoreWebView2 core, string numero, int ano, Func<Task<bool>>? entrar, CancellationToken ct)
    {
        var resposta = await ExecutarAsync(core, numero, ano, -1, null, entrar, ct);
        return resposta.GetProperty("titulos").Deserialize<string[]>() ?? [];
    }

    /// <summary>Abre o documento da posição <paramref name="indice"/> da lista. O título confere o documento quando a página do GED
    /// foi refeita depois da listagem (fechada por ociosidade, login novo): a lista guardada pelo app continua valendo.</summary>
    public static async Task AbrirAsync(CoreWebView2 core, string numero, int ano, int indice, string titulo, Func<Task<bool>>? entrar, CancellationToken ct)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(indice);
        await ExecutarAsync(core, numero, ano, indice, titulo, entrar, ct);
    }

    /// <summary>2026-12-03 (correção): a página nova ainda está em branco ou carregando nas primeiras leituras; antes isso contava como
    /// "sem sessão" e a consulta desistia na hora, mostrando só a página inicial do GED. Agora espera a página, e, se o Essencial pedir
    /// senha, entra sozinho com o login guardado (como o BCI no GPI) antes de desistir.</summary>
    static async Task<JsonElement> ExecutarAsync(CoreWebView2 core, string numero, int ano, int indice, string? titulo, Func<Task<bool>>? entrar, CancellationToken ct)
    {
        if (!int.TryParse(numero, NumberStyles.None, CultureInfo.InvariantCulture, out var n) || n < 1 || ano < AnoInicial || ano > 9999)
            throw new ArgumentException("Confira o número e o ano do protocolo.");
        string tentativa = Guid.NewGuid().ToString("N");
        var script = ScriptsSites.Chamar(Operar, new { numero = n, ano, indice, titulo, tentativa });
        return await AguardarTelaAsync(core, script, entrar, ct);
    }

    static async Task<JsonElement> AguardarTelaAsync(CoreWebView2 core, string script, Func<Task<bool>>? entrar, CancellationToken ct)
    {
        DateTime? pediuLogin = null;
        // 2026-12-03 (usuário: "veja se tem como acelerar"): lê a tela a cada 60 ms nos primeiros segundos e a cada 150 ms depois
        // (antes 65 ms só nas 8 primeiras leituras e 225 ms no resto); o limite passou a ser de tempo, 45 s.
        var inicio = DateTime.UtcNow;
        while (DateTime.UtcNow - inicio < TimeSpan.FromSeconds(45))
        {
            ct.ThrowIfCancellationRequested();
            var raw = await core.ExecuteScriptAsync(script);
            ct.ThrowIfCancellationRequested();
            using var json = JsonDocument.Parse(raw);
            var r = json.RootElement;
            if (r.ValueKind == JsonValueKind.Null) { await Task.Delay(150, ct); continue; }   // página trocando: o script não rodou
            if (r.ValueKind != JsonValueKind.Object)
                throw new InvalidOperationException("Não foi possível ler a tela de consulta do Essencial.");
            if (r.TryGetProperty("login", out _))
            {
                pediuLogin ??= DateTime.UtcNow;
                if (DateTime.UtcNow - pediuLogin > EsperaLogin) throw new SessaoGedNecessariaException();
                if (entrar is not null) await entrar();
                await Task.Delay(400, ct);
                continue;
            }
            pediuLogin = null;
            if (r.TryGetProperty("erro", out var erro)) throw new InvalidOperationException(erro.GetString());
            if (r.TryGetProperty("ok", out _)) return r.Clone();
            await Task.Delay(DateTime.UtcNow - inicio < TimeSpan.FromSeconds(5) ? 60 : 150, ct);
        }
        throw new TimeoutException("O Essencial não apresentou a tela esperada para este protocolo.");
    }

    const string Operar = """
    a => {
      const origem = 'https://vendanova.essencialbpms.com.br';
      const chave = a.numero + '/' + a.ano;
      const erro = erro => ({erro});
      const atualizar = () => erro('A lista do GED mudou. Consulte os documentos novamente.');
      // Página em branco ou ainda carregando: espera (antes isso virava "sem sessão" e a consulta desistia na primeira leitura).
      if (location.origin !== origem || document.readyState === 'loading') return {};
      if (document.querySelector('input[type=password]')?.getClientRects().length) return {login:true};
      const s = window.__pmvniConsultaGed ??= {listas:new Map()};
      if (s.tentativa !== a.tentativa) {
        Object.assign(s,{tentativa:a.tentativa,passo:'menu',abaAcionada:false,zeroDesde:undefined,buscouEm:0});
      }
      const d=document;
      const vis = e => e?.getClientRects().length && d.defaultView.getComputedStyle(e).visibility !== 'hidden';
      const all = (sel,r=d) => [...r.querySelectorAll(sel)].filter(vis);
      const txt = e => (e?.innerText || e?.textContent || '').replace(/\s+/g,' ').trim();
      const norm = t => t.normalize('NFD').replace(/[\u0300-\u036f]/g,'').trim().toLowerCase();
      const ctl = 'a,button,[role=button],[ng-click],[data-ng-click],md-menu-item';
      const clickable = (r=d) => all(ctl,r);
      const click = e => { e.click(); return {}; };
      const hasProto = t => new RegExp('(?:^|\\b)protocolo\\s*[-:#]?\\s*0*'+a.numero+'\\s*/\\s*'+a.ano+'(?!\\d)','i').test(t);
      if (all('input[type=password]').length) return {login:true};
      const tab = all('a,button,li,[role=tab],md-tab-item,span').find(e=>/^documentos\s*[-(]?\s*\d+\)?$/i.test(txt(e)));
      const protocoloNoDetalhe = tab && all('span,label,b,strong,div,dt,p,td,th,h1,h2,h3,h4,h5,small').some(e=>{
        const valor=txt(e);
        if(/^protocolo\s*:?$/i.test(valor)) return hasProto(valor+' '+txt(e.nextElementSibling)) || hasProto(txt(e.parentElement).slice(0,64));
        return /^protocolo\b/i.test(valor) && valor.length<64 && hasProto(valor);
      });
      if(s.passo==='menu' && tab && protocoloNoDetalhe)s.passo='detalhe';
      const inp = all('input').find(e=>/buscar protocolos?|insira a busca/i.test(e.placeholder || ''));
      if(s.passo==='retorno'){
        if(!inp || tab)return {};
        s.passo='menu';
      }
      if(s.passo==='menu' && !inp && tab && !protocoloNoDetalhe && d.location.hash==='#!/protocolo'){
        const voltar=all('button[ng-click^="voltar("]')[0];
        if(!voltar)return {};
        s.passo='retorno';
        return click(voltar);
      }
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
        s.passo='resultado'; s.buscouEm=Date.now(); return click(buscar);
      }
      if(s.passo==='resultado'){
        const buttons = clickable().filter(e=>norm(txt(e))==='abrir');
        for(const b of buttons){
          for(let p=b.parentElement;p && p!==d.body;p=p.parentElement){
            if(clickable(p).filter(e=>norm(txt(e))==='abrir').length>1) break;
            if(hasProto(txt(p))){s.passo='detalhe'; return click(b);}
          }
        }
        // O aviso de "nenhum" da busca anterior pode ainda estar na tela logo depois do clique: só vale depois de 1 s.
        if(Date.now()-s.buscouEm>1000 && /nenhum protocolo encontrado|nenhum registro encontrado/i.test(txt(d.body))) return erro('O GED não encontrou o protocolo '+chave+'.');
        return {};
      }
      if (!tab || !protocoloNoDetalhe) return {};
      const count = Number(txt(tab).match(/\d+/)[0]);
      const linhas = all('.turnArea[ng-repeat],.turnArea[data-ng-repeat]').filter(e=>e.querySelector('.opcoesMenuDosDocumentosListados'));
      if(linhas.length!==count){
        if(!s.abaAcionada){s.abaAcionada=true; return click(tab.closest('md-tab-item,[role=tab],button,a') || tab);}
        return {};
      }
      // Ficha recém-aberta pode mostrar "Documentos (0)" por um instante: o zero só vale depois de 0,8 s.
      if(count===0){ s.zeroDesde ??= Date.now(); if(Date.now()-s.zeroDesde<800) return {}; } else s.zeroDesde=undefined;
      const docs=[];
      const vistos=new Map();
      for(const linha of linhas){
        const botao=all('.opcoesMenuDosDocumentosListados button[ng-click]',linha).find(b=>
          !b.disabled && b.getAttribute('aria-disabled')!=='true' &&
          /^\s*visualizarDocumento\s*\(/.test(b.getAttribute('ng-click')) && all('.fa-eye',b).length);
        if(!botao)continue;
        const titulo=txt(linha.querySelector('.col-md-8')).replace(/\s*-\s*$/,'').trim();
        if(!titulo)return erro('O GED não identificou o título de um documento.');
        const arquivo=d.defaultView.angular?.element(linha).scope()?.file;
        const id=arquivo?.idDocumento ?? arquivo?.idArquivo ?? arquivo?.idAnexo ?? arquivo?.id ?? botao.getAttribute('data-id') ?? '';
        const base=JSON.stringify([titulo,id]);
        const vez=vistos.get(base) || 0;   // anexos de mesmo título e sem id: a ordem de aparição os distingue
        vistos.set(base,vez+1);
        docs.push({titulo,id:JSON.stringify([titulo,id,vez]),botao,arquivo});
      }
      const ids=docs.map(x=>x.id);
      // Só uma nova consulta troca a lista do menu. Perder os IDs após um erro
      // permitiria abrir outro arquivo de mesmo título ao repetir o clique.
      if(a.indice<0){
        s.listas.set(chave,ids);
        return {ok:true,titulos:docs.map(x=>x.titulo)};
      }
      const anteriores=s.listas.get(chave);
      let alvo;
      if(anteriores){
        const esperado=anteriores[a.indice];
        if(!esperado || ids.filter(id=>id===esperado).length!==1)return atualizar();
        alvo=docs[ids.indexOf(esperado)];
      } else {
        // A página foi refeita. Um título único na mesma posição só confirma esse item.
        if(docs.filter(x=>x.titulo===a.titulo).length!==1)return atualizar();
        alvo=docs[a.indice];
      }
      if(!alvo || alvo.titulo!==a.titulo || !alvo.botao.isConnected || !vis(alvo.botao))return atualizar();
      alvo.botao.click();return {ok:true};
    }
    """;
}
