using System.Text.Json;

namespace Pmvni.App;

/// <summary>Os scripts que o app roda dentro das páginas dos sistemas (2026-11-17). Cada chamada é <c>(função)(argumento JSON)</c>; o argumento é
/// sempre serializado (nunca concatenado em aspas) e a resposta volta como objeto JSON. Nada aqui lê cookies, tokens ou faz requisições
/// próprias; só lê o que está na tela e clica/preenche como o usuário faria.</summary>
static class ScriptsSites
{
    public static string Chamar(string funcao, object? argumento) => "(" + funcao + ")(" + JsonSerializer.Serialize(argumento) + ")";

    /// <summary>Utilidades comuns: visível, texto, escrever num campo como se fosse digitado.</summary>
    const string Base = """
        const vis = e => !!e && e.getClientRects().length > 0 && getComputedStyle(e).visibility !== 'hidden' && getComputedStyle(e).display !== 'none';
        const todos = (s, r = document) => [...r.querySelectorAll(s)].filter(vis);
        const txt = e => (e && (e.innerText || e.textContent) || '').replace(/\s+/g, ' ').trim();
        const escrever = (el, v) => {
          const d = Object.getOwnPropertyDescriptor(Object.getPrototypeOf(el), 'value');
          el.focus(); d && d.set ? d.set.call(el, v) : (el.value = v);
          for (const t of ['input', 'change', 'keyup']) el.dispatchEvent(new Event(t, { bubbles: true }));
          // AngularJS (Essencial): grava também no modelo do formulário, que é o que o site envia no login.
          try { const m = window.angular && window.angular.element(el).controller('ngModel'); if (m) { m.$setViewValue(v); m.$render(); const s = window.angular.element(el).scope(); s && s.$applyAsync && s.$applyAsync(); } } catch (e) { }
        };
        const clicar = el => { el.scrollIntoView({ block: 'center' }); for (const t of ['pointerdown', 'mousedown', 'pointerup', 'mouseup']) el.dispatchEvent(new MouseEvent(t, { bubbles: true })); el.click(); };
        """;

    /// <summary>Login genérico: há um campo de senha à vista? Com usuário e senha: preenche e envia. Volta {senha, enviado}.</summary>
    public const string Login = "a => {" + Base + """
          if (a && location.origin !== a.origem) return { senha: false, enviado: false };
          const senhas = todos('input[type=password]');
          if (senhas.length === 0) return { senha: false, enviado: false };
          const s = senhas[0];
          // A resposta fica no formulário do próprio site. Só se informa ao Editor se ainda é preciso aguardar.
          const area = s.form || document;
          const turnstile = area.querySelector('.cf-turnstile, [data-sitekey][data-response-field-name], iframe[src*="challenges.cloudflare.com"]');
          const resposta = area.querySelector('input[name="cf-turnstile-response"]') ||
            (turnstile?.dataset.responseFieldName && area.querySelector('input[name="' + CSS.escape(turnstile.dataset.responseFieldName) + '"]'));
          const verificacao = !!(resposta || turnstile || document.querySelector('script[src*="challenges.cloudflare.com/turnstile/"]'));
          const aguardar = { senha: true, enviado: false, aguardando: true };
          if (verificacao && (!resposta || !resposta.value)) return aguardar;
          if (verificacao && !a?.confirmada) return { senha: true, enviado: false, pronta: true };
          if (!a || !a.senha) return { senha: true, enviado: false };
          const campos = todos('input:not([type=hidden]):not([type=password]):not([type=checkbox]):not([type=radio]):not([type=submit]):not([type=button])');
          const antes = campos.filter(c => c.compareDocumentPosition(s) & Node.DOCUMENT_POSITION_FOLLOWING);
          const u = antes[antes.length - 1];
          // Usuário guardado: escreve; sem ele, só segue se o campo já tem usuário (o site ou o navegador preencheram).
          if (a.usuario) { if (!u) return { senha: true, enviado: false }; if (u.value !== a.usuario) escrever(u, a.usuario); }
          else if (u && !u.value) return { senha: true, enviado: false };
          if (s.value !== a.senha) escrever(s, a.senha);
          for (const c of todos('input[type=checkbox]')) { const l = txt(c.closest('label') || c.parentElement).toLowerCase(); if (/lembr|manter|remember|conectado/.test(l) && !c.checked) clicar(c); }
          const f = s.form;
          const botao = (f ? todos('button, input[type=submit]', f) : []).find(b => b.type === 'submit' || /entrar|acessar|login|logar|ok/i.test(txt(b) || b.value))
            || todos('button, input[type=submit], a').find(b => /^(entrar|acessar|login|logar)$/i.test(txt(b) || b.value || ''));
          // A validação do site também pode mudar quando o usuário e a senha são preenchidos.
          if (verificacao && (!resposta.isConnected || !resposta.value || !botao)) return aguardar;
          if (botao?.matches(':disabled, [aria-disabled="true"]')) return aguardar;
          if (botao) clicar(botao); else if (f) f.requestSubmit();
          else s.dispatchEvent(new KeyboardEvent('keydown', { key: 'Enter', keyCode: 13, bubbles: true }));
          return { senha: true, enviado: true };
        }
        """;

    /// <summary>Mantém a sessão viva: uma leitura simples da própria página, com os cookies do site (o servidor renova a sessão).</summary>
    public const string ManterViva = "() => { fetch(location.href, { credentials: 'include', cache: 'no-store' }).catch(() => {}); return true; }";

    /// <summary>GPI: o estado da tela e as ações da consulta/BCI. a = { op, insc?, texto? }. Só age em https://gpi12.cloud.el.com.br.</summary>
    public const string Gpi = "a => {" + Base + """
          if (location.origin !== 'https://gpi12.cloud.el.com.br') return { ok: false, erro: 'origem' };
          const chave = v => { if (!/^[0-9.\s-]+$/.test(v || '')) return null; const d = v.replace(/[^0-9]/g, ''); return d.length === 14 ? d : null; };
          // A lupa da pesquisa da tela (não a busca de funcionalidades do topo, que é um typeahead .tt-input).
          const lupa = () => todos('.input-group').find(g => g.querySelector('.fa-search') && !g.querySelector('.tt-input') && [...g.querySelectorAll('input.form-control')].some(vis));
          const filtros = () => {
            const g = lupa(); if (!g) return null;
            let c = g; let selA = null, selB = null;
            for (let i = 0; i < 6 && c && !(selA && selB); i++) {
              c = c.parentElement; if (!c) break;
              const ss = todos('select', c);
              selA = ss.find(s => [...s.options].some(o => o.text.trim() === 'Inscrição Municipal'));
              selB = ss.find(s => [...s.options].some(o => o.text.trim() === 'Igual') && [...s.options].some(o => o.text.trim() === 'Contém'));
            }
            const icone = g.querySelector('.fa-search');
            return selA && selB ? { g, selA, selB, campo: [...g.querySelectorAll('input.form-control')].find(vis),
              botao: icone.closest('button, a') || icone.closest('span') } : null;
          };
          const fichaInsc = () => todos('input[tid="TrbContribuinteCadastro.inscricaoMunicipal"]');
          // Uma ficha aberta nas abas numeradas mantém o campo da inscrição na aba de cadastro oculta.
          const fichaAberta = () => fichaInsc().length > 0 ||
            (document.querySelectorAll('input[tid="TrbContribuinteCadastro.inscricaoMunicipal"]').length === 1 &&
              todos('a, [role=tab]').some(e => /^\d+\s*-\s*\S/.test(txt(e))));
          const botaoBci = () => todos('button, [role=button], input[type=button], input[type=submit]').filter(b => {
            const texto = b.tagName === 'INPUT' ? b.value.trim() : txt(b);
            return (/^Imprimir Ficha$/i.test(b.title.trim()) && /Boletim Cadastral/i.test(texto)) ||
              [texto, b.title, b.getAttribute('aria-label')].some(v => /^(?:Imprimir\s+)?Boletim Cadastral(?: Imobiliário)?(?: \(BCI\))?$/i.test(v?.trim()));
          });
          const carregando = () => todos('.dx-loadpanel-content, .dx-loadindicator, .gwt-PopupPanelGlass, .loading, .blockUI').length > 0;
          const emConsulta = campo => campo.disabled || campo.readOnly ||
            todos('span, a, div, label', campo.closest('main, [role=dialog], .modal-content') || document)
              .some(e => e.children.length <= 1 && txt(e) === 'Consulta');
          const conferirFicha = () => {
            const entradas = document.querySelectorAll('input[tid="TrbContribuinteCadastro.inscricaoMunicipal"]');
            if (entradas.length !== 1) return { erro: 'ficha' };
            const campo = entradas[0];
            if (!a.insc || chave(campo.value) !== a.insc) return { erro: 'inscricao' };
            // Uma aba numerada avulsa não basta para comprovar a ficha. O campo e as abas
            // devem ser os mesmos da leitura já conferida, ainda presentes neste documento.
            const anterior = window.__pmvniAbasBci;
            if (!vis(campo) && !(anterior?.campo === campo && anterior.abas.some(el => el.isConnected && vis(el))))
              return { erro: 'ficha' };
            return emConsulta(campo) ? { campo } : { erro: 'consulta' };
          };
          const locaisDaFicha = (campo, candidatos) => {
            for (let bloco = campo.parentElement; bloco; bloco = bloco.parentElement) {
              const locais = candidatos.filter(el => bloco.contains(el));
              if (locais.length || (bloco.matches('main, [role=dialog], .modal-content') && vis(bloco))) return locais;
            }
            return [];
          };
          const habilitado = b => !b.matches(':disabled, .disabled') && !b.closest('[aria-disabled="true"], [inert]');
          const abasCadastro = campo => locaisDaFicha(campo, todos('a, [role=tab]').filter(b =>
            /^(Cadastro|Dados Cadastrais|Cadastro do Contribuinte)$/i.test(txt(b)) && habilitado(b) &&
            (b.matches('[role=tab]') || !b.hasAttribute('href') || b.getAttribute('href').startsWith('#'))));
          const mesmoPedido = p => p && p.pedido === a.pedido && p.insc === a.insc;
          const lerAno = campo => {
            // Quando o cadastro se oculta, confira o valor atual do mesmo input da ficha.
            const raiz = campo.closest('main, [role=dialog], .modal-content') || document;
            const anterior = window.__pmvniAnoBci;
            const valor = inp => inp && /^\d{4}$/.test(inp.value.trim()) ? inp.value.trim() : '';
            if (!vis(campo) && anterior?.campo === campo && raiz.contains(anterior.inp)) return valor(anterior.inp);
            const rot = todos('label, span, div, td, b, strong', raiz).find(e => e.children.length === 0 && /^Ano:?$/.test(txt(e)));
            if (!rot) return '';
            // O primeiro campo depois do rótulo "Ano:" (no cabeçalho da ficha: Nome, Inscrição Municipal, CPF/CNPJ, Ano).
            const inp = todos('input', raiz).find(i => rot.compareDocumentPosition(i) & Node.DOCUMENT_POSITION_FOLLOWING);
            if (inp && vis(campo)) window.__pmvniAnoBci = { campo, inp };
            return valor(inp);
          };
          const grades = () => todos('.dx-datagrid').map(g => {
            const cab = [...g.querySelectorAll('.dx-header-row td')].map(txt);
            const ci = cab.findIndex(t => t === 'Inscrição Municipal'), ct = cab.findIndex(t => t === 'Tipo de Cadastro');
            return { g, ci, ct };
          }).filter(x => x.ci >= 0);
          const linhasExatas = insc => grades().flatMap(({ g, ci, ct }) => todos('tr.dx-data-row', g).filter(r => !r.hasAttribute('data-pmvni-velha')).map(r => {
            const cells = [...r.children].filter(e => e.tagName === 'TD');
            return { r, inscricao: txt(cells[ci]), tipo: ct >= 0 ? txt(cells[ct]) : '' };
          })).filter(x => chave(x.inscricao) === insc);

          switch (a.op) {
            case 'estado': {
              return { ok: true, senha: todos('input[type=password]').length > 0, logado: !!document.querySelector('input.tt-input'),
                       manutencao: !!filtros(), ficha: fichaAberta(), carregando: carregando() };
            }
            case 'abrirTela': {
              // Conferido no GPI em 17/11/2026: as telas abertas são abas ("Página Principal", "Contribuintes Manutenção ×"). Se a aba da
              // manutenção já existe, vai para ela; senão, na Página Principal, a busca de funcionalidades ("Pesquisar… Ctrl+Alt+P", um
              // typeahead) recebe o nome e a sugestão exata é clicada.
              const aba = nome => [...document.querySelectorAll('a')].filter(vis).find(e => txt(e).replace(/\s*×$/, '') === nome);
              const manut = aba('Contribuintes Manutenção');
              if (manut) { clicar(manut); return { ok: true, passo: 'aba' }; }
              const sugestoes = todos('.tt-suggestion').filter(habilitado);
              const sug = sugestoes.find(e => txt(e) === 'Contribuintes Manutenção') ||
                sugestoes.find(e => txt(e).endsWith('Contribuintes Manutenção'));
              if (sug) { clicar(sug); return { ok: true, passo: 'sugestao' }; }
              const busca = document.querySelector('input.tt-input');
              if (!busca) return { ok: false, erro: 'busca' };
              if (!vis(busca)) { const p = aba('Página Principal'); if (p) clicar(p); return { ok: true, passo: 'principal' }; }
              escrever(busca, 'Contribuintes Manutenção');
              return { ok: true, passo: 'digitou' };
            }
            case 'pdf': {
              const p = window.__pmvniPdf;
              if (!mesmoPedido(p)) return { ok: false, pronto: false, enviado: false, erro: 'pedido' };
              return { ok: true, pronto: !!p.resultado, enviado: p.enviado, ...p.resultado };
            }
            case 'cancelarBoletim': {
              const p = window.__pmvniPdf;
              if (mesmoPedido(p)) { p.cancelar(); delete window.__pmvniPdf; }
              return { ok: true };
            }
            case 'clicarTexto': {
              const alvo = todos('a, span, div, li, td, button').filter(e => txt(e) === a.texto).sort((x, y) => x.querySelectorAll('*').length - y.querySelectorAll('*').length)[0];
              if (!alvo) return { ok: false, erro: 'sem ' + a.texto };
              clicar(alvo); return { ok: true };
            }
            case 'fecharFicha': {
              // A página pode ter outros "Fechar". Use o comando do menor bloco da ficha,
              // inclusive quando a inscrição está na aba de cadastro que ficou oculta.
              const entradas = document.querySelectorAll('input[tid="TrbContribuinteCadastro.inscricaoMunicipal"]');
              if (entradas.length !== 1 || !fichaAberta() || carregando()) return { ok: false };
              const fechar = todos('button, a, [role=button]').filter(b =>
                [txt(b), b.title, b.getAttribute('aria-label')].some(v => /^Fechar(?:\s+(?:a\s+)?ficha)?(?:\s*\(Esc\))?$/i.test(v?.trim())));
              for (let bloco = entradas[0].parentElement; bloco; bloco = bloco.parentElement) {
                const locais = fechar.filter(b => bloco.contains(b));
                if (!locais.length) {
                  if (bloco.matches('main, [role=dialog], .modal-content') && vis(bloco)) break;
                  continue;
                }
                if (locais.length !== 1 || locais[0].disabled || locais[0].getAttribute('aria-disabled') === 'true') break;
                clicar(locais[0]);
                return { ok: true };
              }
              return { ok: false };
            }
            case 'pesquisar': {
              const f = filtros(); if (!f || !f.campo || !f.botao) return { ok: false, erro: 'filtros' };
              // Trocar um filtro faz o GPI redesenhar a barra (o campo escrito antes se perde, conferido em 17/11/2026): troca só o que
              // precisa e volta sem pesquisar; quem chama espera e pede de novo.
              let mudou = false;
              for (const [s, t] of [[f.selA, 'Inscrição Municipal'], [f.selB, a.cond || 'Igual']]) {
                const o = [...s.options].find(o => o.text.trim() === t);
                if (s.value === o.value) continue;
                s.value = o.value; o.selected = true; mudou = true;
                s.dispatchEvent(new Event('change', { bubbles: true }));
              }
              if (mudou) return { ok: true, mudou: true };
              escrever(f.campo, a.insc);
              if (f.campo.value !== a.insc) return { ok: false, erro: 'campo' };
              // O preenchimento pode redesenhar a barra ou deixar a lupa inativa por um instante.
              if (!f.botao.isConnected || !vis(f.botao) || !habilitado(f.botao))
                return { ok: false, mudou: true, erro: 'lupa indisponível' };
              for (const r of document.querySelectorAll('tr.dx-data-row')) r.setAttribute('data-pmvni-velha', '');
              window.__pmvniBusca = { inicio: Date.now(), viuCarga: false };
              clicar(f.botao);
              return { ok: true };
            }
            case 'linhas': {
              const novas = grades().some(({ g }) => todos('tr.dx-data-row', g).some(r => !r.hasAttribute('data-pmvni-velha')));
              // A lista vazia de uma tela recém-aberta já mostra "sem dados", e o GPI só mostra a carga ~1,7 s depois do clique (conferido em
              // 17/11/2026): "nenhum resultado" só vale depois de ver a carga passar (ou 6 s sem carga nenhuma).
              const busca = window.__pmvniBusca || { inicio: 0, viuCarga: true };
              if (carregando()) { busca.viuCarga = true; return { ok: true, pronto: false }; }
              const semDados = todos('.dx-datagrid-nodata').length > 0 && (busca.viuCarga || Date.now() - busca.inicio > 6000);
              if (!novas && !semDados) return { ok: true, pronto: false };
              // Fechar a ficha (ou abrir a tela) faz o GPI recarregar a lista anterior ~1,8 s depois (conferido em 17/11/2026); essa recarga
              // pode chegar depois do clique na lupa. Com "Igual", toda linha do resultado tem a inscrição pedida: linhas novas de outra
              // inscrição são dessa recarga atrasada, e a espera continua (até 20 s; depois vale o que houver).
              if (novas) {
                const todasNovas = grades().flatMap(({ g, ci }) => todos('tr.dx-data-row', g).filter(r => !r.hasAttribute('data-pmvni-velha'))
                  .map(r => chave(txt([...r.children].filter(e => e.tagName === 'TD')[ci]))));
                const alheias = (a.cond || 'Igual') === 'Igual' && todasNovas.some(v => v !== a.insc);
                if (alheias && Date.now() - busca.inicio < 20000) {
                  // A grade pode remover apenas as linhas alheias. Não invalide uma linha
                  // exata que já chegou após a pesquisa e continuará presente no resultado.
                  return { ok: true, pronto: false, alheias: true };
                }
              }
              return { ok: true, pronto: true, linhas: linhasExatas(a.insc).map(x => ({ inscricao: x.inscricao, tipo: x.tipo })) };
            }
            case 'consultar': {
              const ls = linhasExatas(a.insc);
              if (ls.length !== 1) return { ok: false, erro: 'linhas ' + ls.length };
              const bs = todos('a[title="Consultar"]', ls[0].r);
              if (bs.length !== 1 || !habilitado(bs[0])) return { ok: false, erro: 'botao' };
              clicar(bs[0]); return { ok: true };
            }
            case 'ficha': {
              const f = fichaInsc();
              if (f.length !== 1) return { ok: true, pronto: false, quantas: f.length };
              const consulta = emConsulta(f[0]);
              return { ok: true, pronto: !carregando(), inscricao: f[0].value, ano: lerAno(f[0]), consulta, bci: botaoBci().length };
            }
            case 'fichaAberta': {
              const { campo, erro } = conferirFicha();
              if (!campo || carregando()) return { ok: false, erro: erro || 'carregando' };
              const ativos = locaisDaFicha(campo, botaoBci()).filter(habilitado);
              if (ativos.length > 1 || (!ativos.length && (vis(campo) || abasCadastro(campo).length !== 1)))
                return { ok: false, erro: 'botao' };
              return { ok: true, inscricao: campo.value, ano: lerAno(campo), consulta: true };
            }
            case 'dadosFicha': {
              const inscricoes = [...document.querySelectorAll('input[tid="TrbContribuinteCadastro.inscricaoMunicipal"]')];
              if (inscricoes.length !== 1 || chave(inscricoes[0].value) !== a.insc || carregando()) return {};
              const links = todos('a, [role=tab]');
              const abas = locaisDaFicha(inscricoes[0], links.filter(e => /^\d+\s*-\s*\S/.test(txt(e))));
              if (abas.length) window.__pmvniAbasBci = { campo: inscricoes[0], abas };
              // O clique na ficha pode ocultar o cadastro. Devolva os rótulos enquanto ainda estão visíveis.
              const fichas = locaisDaFicha(inscricoes[0], links.filter(e => txt(e) === 'Ficha do Contribuinte'));
              if (!abas.length && (fichas.length !== 1 || a.aba)) return {};
              // A página pode conter outros cadastros e painéis com os mesmos rótulos.
              // Delimite tanto o cabeçalho quanto as abas pela inscrição conferida.
              let raiz = inscricoes[0].parentElement;
              while (raiz.parentElement && !raiz.contains(abas[0] ?? fichas[0])) raiz = raiz.parentElement;
              if (!a.aba) {
                // 2026-12-02: os campos do cadastro fora das abas numeradas (contribuinte, endereço, bairro, distrito/setor/quadra/lote,
                // loteamento, estado do cadastro) têm o atributo tid do GPI ("TrbContribuinteCadastro.…"): vão juntos, tid → valor.
                const cabecalho = { 'TrbContribuinteCadastro.inscricaoMunicipal': inscricoes[0].value };
                const navegacao = el => el.closest('nav, [role="navigation"], [role="menu"], [role="menubar"], [tid^="acesso_navegacao_" i]');
                const controle = el => el.matches('input, select, textarea');
                const valorDe = el => {
                  if (controle(el)) {
                    if (/^(radio|checkbox|hidden|password|button|submit)$/.test(el.type)) return '';
                    return el.tagName === 'SELECT' ? [...el.selectedOptions].map(txt).join(', ') : String(el.value ?? '').trim();
                  }
                  // 2026-12-02: no GPI real, nome, logradouro, bairro e situação não vinham dos input[tid] (ficavam na base QGIS na ficha):
                  // campos de busca e caixas mostram o texto fora do input. Vale o input visível de dentro ou o texto curto do próprio elemento.
                  const dentro = [...el.querySelectorAll('input, select, textarea')].filter(vis).map(valorDe).find(Boolean);
                  if (dentro) return dentro;
                  const t = txt(el);
                  return t.length <= 160 && !el.querySelector('[tid]') ? t : '';
                };
                for (const el of raiz.querySelectorAll('[tid]')) {
                  const t = el.getAttribute('tid');
                  if (!t || t in cabecalho || navegacao(el)) continue;
                  const v = valorDe(el);
                  if (v) cabecalho[t] = v;
                }
                // Os campos pelo rótulo da tela ("Nome", "Logradouro", "Bairro", "Situação"...): o primeiro campo depois do rótulo, dentro do
                // mesmo bloco. Os rótulos numerados das abas ("9.1 - ...") ficam de fora (as abas são lidas uma a uma).
                for (const rot of todos('label, span, div, td, th, b, strong', raiz)) {
                  if ((rot.children.length && rot.tagName !== 'LABEL') || navegacao(rot)) continue;
                  const r = txt(rot).replace(/\s*[:*]+\s*$/, '');
                  if (!/^[A-Za-zÀ-ú][A-Za-zÀ-ú /.ºª()-]{1,40}$/.test(r) || ('Rótulo - ' + r) in cabecalho) continue;
                  // Restrinja a leitura do cadastro aos rótulos consumidos pela ficha. Um texto vizinho de
                  // somente leitura tem precedência sobre o input de outro campo na mesma linha.
                  if (!/^(nome|contribuinte|nome do contribuinte|proprietário|nome\/razão social|razão social|logradouro|endereço( do imóvel)?|número|nº|numero|complemento|bairro|situação( do cadastro)?|estado( do cadastro)?|loteamento|observação)$/i.test(r)) continue;
                  let v = rot.control && raiz.contains(rot.control) && vis(rot.control) ? valorDe(rot.control) : '';
                  let bloco = rot;
                  for (let i = 0; i < 3 && bloco && bloco !== raiz && !v; i++, bloco = bloco.parentElement) {
                    let vizinho = bloco.nextElementSibling;
                    while (vizinho && !vis(vizinho)) vizinho = vizinho.nextElementSibling;
                    if (!vizinho || navegacao(vizinho)) continue;
                    if (vizinho.matches('label, a, [role=tab]') || vizinho.querySelector('label')) break;
                    const tid = vizinho.getAttribute('tid') ?? vizinho.querySelector('[tid]')?.getAttribute('tid');
                    if (tid && /(?:inscricaoMunicipal|cpf|cnpj|documento)$/i.test(tid)) break;
                    v = valorDe(vizinho);
                    if (v.replace(/\s*[:*]+\s*$/, '') === r) v = '';
                    if (controle(vizinho) || vizinho.querySelector('input, select, textarea')) break;
                  }
                  if (v) cabecalho['Rótulo - ' + r] = v;
                }
                if (!abas.length) {
                  clicar(fichas[0]);
                  return { cabecalho };
                }
                return { abas: [...new Set(abas.map(txt))], cabecalho };
              }
              const alvo = abas.find(e => txt(e) === a.aba);
              if (!alvo) return {};
              const prefixo = a.aba.match(/^\d+/)[0] + '.';
              // A barra de abas e a inscrição podem estar juntas no cabeçalho,
              // com o painel de campos logo abaixo, dentro da mesma janela.
              const ficha = raiz.closest('main, [role=dialog], .modal-content') || raiz;
              // Filtre o prefixo antes de pedir layout e innerText de cada elemento da página.
              const lerRotulos = () => [...ficha.querySelectorAll('label, strong, b, span, div')].filter(e =>
                e.textContent.includes(prefixo) && vis(e) && txt(e).startsWith(prefixo) && /^\d+\.\d+\s*-/.test(txt(e)) &&
                ![...e.children].some(c => txt(c).startsWith(prefixo)) && !e.querySelector('input, select, textarea'));
              let rotulos = lerRotulos();
              if (!rotulos.length) {
                // LerAba consulta a cada 150 ms. Repetir o clique reinicia a carga
                // em abas lentas. Uma nova tentativa do adaptador permite outro clique.
                const anterior = window.__pmvniCliqueAbaBci;
                if (anterior?.campo === inscricoes[0] && anterior.insc === a.insc &&
                    anterior.alvo === alvo && anterior.aba === a.aba && anterior.tentativa === a.tentativa) return {};
                window.__pmvniCliqueAbaBci = { campo: inscricoes[0], insc: a.insc, alvo, aba: a.aba, tentativa: a.tentativa };
                clicar(alvo);
                // Abas já carregadas podem trocar na própria chamada. Se o GPI redesenhou
                // a ficha, volte à conferência de identidade antes de retirar qualquer campo.
                if (!inscricoes[0].isConnected || chave(inscricoes[0].value) !== a.insc || carregando() ||
                    document.querySelectorAll('input[tid="TrbContribuinteCadastro.inscricaoMunicipal"]').length !== 1) return {};
                rotulos = lerRotulos();
                if (!rotulos.length) return {};
              }
              delete window.__pmvniCliqueAbaBci;
              const campos = {};
              for (const rotulo of rotulos) {
                let bloco = rotulo;
                while (bloco && bloco !== ficha && !bloco.querySelector('input:not([type=hidden]), select, textarea')) bloco = bloco.parentElement;
                if (!bloco || bloco === ficha || rotulos.some(r => r !== rotulo && bloco.contains(r))) return {};
                const valores = [];
                for (const el of todos('input:not([type=hidden]), select, textarea', bloco)) {
                  if (/^(radio|checkbox)$/.test(el.type)) {
                    if (el.checked) {
                      // O GPI também monta o rádio dentro de um span e coloca o texto em outro.
                      let container = el, descricao = txt(el.labels?.[0]) || el.getAttribute('aria-label');
                      while (!descricao && container.parentElement && container.parentElement !== bloco.parentElement) {
                        container = container.parentElement;
                        if (container.querySelectorAll('input[type=radio],input[type=checkbox]').length !== 1) break;
                        const texto = txt(container);
                        if (texto && !/^\d+\.\d+\s*-/.test(texto)) descricao = texto;
                      }
                      if (!descricao) {
                        const range = document.createRange();
                        range.selectNodeContents(bloco);
                        range.setStartAfter(el);
                        const opcoes = [...bloco.querySelectorAll('input[type=radio],input[type=checkbox]')];
                        const proxima = opcoes[opcoes.indexOf(el) + 1];
                        if (proxima) range.setEndBefore(proxima);
                        descricao = range.toString().trim();
                      }
                      descricao = (descricao || '').replace(/^\d+\s*-\s*/, '').trim();
                      valores.push(descricao && !/^(on|off|\d+)$/i.test(descricao) ? descricao : 'Opção marcada sem descrição');
                    }
                  } else if (el.tagName === 'SELECT') valores.push(...[...el.selectedOptions].map(txt));
                  else valores.push(el.value.trim());
                }
                campos[txt(rotulo)] = valores.filter(Boolean).join(', ') || 'Sem preenchimento';
              }
              return { campos };
            }
            case 'prepararBoletim':
            case 'emitir': {
              // Um POST tardio pode começar entre a última consulta e a tentativa de repetir
              // o clique. Nesse caso, mesmo que o GPI tenha bloqueado a tela, só aguarde o PDF.
              const anterior = window.__pmvniPdf;
              if (mesmoPedido(anterior) && (anterior.enviado || anterior.resultado))
                return { ok: true, pronto: true, enviado: anterior.enviado };
              const aguardar = erro => ({ ok: a.op === 'prepararBoletim', pronto: false, erro });
              if (carregando()) return aguardar('carregando');
              const { campo, erro } = conferirFicha();
              if (!campo) return { ok: false, pronto: false, erro };
              const botoes = locaisDaFicha(campo, botaoBci());
              const ativos = botoes.filter(habilitado);
              if (ativos.length > 1) return { ok: false, pronto: false, erro: 'ambiguo' };
              if (!ativos.length) {
                // Em algumas telas o comando fica na aba de cadastro. Só volte por um
                // seletor inequívoco e aguarde a nova tela antes de conferir a inscrição.
                if (a.op === 'prepararBoletim' && !vis(campo)) {
                  const cadastro = abasCadastro(campo);
                  if (cadastro.length === 1) {
                    const ultima = window.__pmvniVoltaCadastro;
                    if (ultima?.aba !== cadastro[0] || ultima.pedido !== a.pedido) {
                      window.__pmvniVoltaCadastro = { aba: cadastro[0], pedido: a.pedido };
                      clicar(cadastro[0]);
                    }
                    return aguardar('cadastro');
                  }
                }
                return aguardar(botoes.length ? 'desabilitado' : 'botao');
              }
              if (a.op === 'prepararBoletim') return { ok: true, pronto: true };
              // O GPI emite em outra aba via formulário, inclusive a partir de um quadro.
              // Intercepte somente o relatório local desta emissão. Uma resposta atrasada
              // nunca é publicada no lugar de um pedido novo, nem causa um segundo POST.
              anterior?.cancelar();
              const abortar = new AbortController(), desfazer = [];
              const p = window.__pmvniPdf = {
                pedido: a.pedido, insc: a.insc, enviado: false,
                cancelar() {
                  abortar.abort();
                  while (desfazer.length) desfazer.pop()();
                }
              };
              const concluir = resultado => {
                if (window.__pmvniPdf !== p || abortar.signal.aborted) return;
                p.resultado = resultado;
                p.cancelar();
              };
              const limite = setTimeout(() => concluir({ erro: 'tempo de emissão esgotado' }), 90000);
              desfazer.push(() => clearTimeout(limite));
              function capturar(w, form, submitter) {
                const acao = submitter?.hasAttribute('formaction') ? submitter.formAction : form.action;
                const metodo = submitter?.hasAttribute('formmethod') ? submitter.formMethod : form.method;
                const url = new URL(acao, form.ownerDocument.baseURI);
                if (url.origin !== location.origin || !/\/acessoclientbase\/report\/?$/.test(url.pathname) ||
                    metodo.toUpperCase() !== 'POST') return false;
                if (p.enviado || p.resultado) return true;
                if (conferirFicha().campo !== campo) { concluir({ erro: 'ficha alterada' }); return true; }
                p.enviado = true;
                const campos = new w.FormData(form, submitter || undefined);
                const formato = submitter?.hasAttribute('formenctype') ? submitter.formEnctype : form.enctype;
                const body = formato === 'multipart/form-data' ? campos : new URLSearchParams(campos);
                fetch(url.href, { method: 'POST', body, signal: abortar.signal }).then(async r => {
                  const status = r.status;
                  if (!r.ok) return concluir({ status, erro: 'HTTP ' + status });
                  const bytes = new Uint8Array(await r.arrayBuffer());
                  if (String.fromCharCode(...bytes.subarray(0, 5)) !== '%PDF-') {
                    const tipo = (r.headers.get('content-type') || '').split(';')[0];
                    return concluir({ status, tipo: /pdf/i.test(tipo) ? '' : tipo, erro: 'resposta sem assinatura PDF' });
                  }
                  let s = '';
                  for (let i = 0; i < bytes.length; i += 0x8000) s += String.fromCharCode(...bytes.subarray(i, i + 0x8000));
                  concluir({ status, tipo: 'application/pdf', base64: btoa(s) });
                }).catch(() => concluir({ erro: 'falha ao receber o boletim' }));
                return true;
              }
              function observar(w) {
                // submit() não dispara o evento submit. requestSubmit() e o botão nativo disparam.
                const proto = w.HTMLFormElement.prototype, original = proto.submit;
                function submit() { if (!capturar(w, this)) return original.call(this); }
                function evento(e) {
                  if (!e.defaultPrevented && e.target instanceof w.HTMLFormElement && capturar(w, e.target, e.submitter))
                    e.preventDefault();
                }
                proto.submit = submit;
                w.addEventListener('submit', evento);
                desfazer.push(() => {
                  if (proto.submit === submit) proto.submit = original;
                  try { w.removeEventListener('submit', evento); } catch {}
                });
                for (let i = 0; i < w.frames.length; i++) {
                  try { observar(w.frames[i]); } catch { /* quadro de outra origem */ }
                }
              }
              try {
                observar(window);
                ativos[0].click();  // o GPI ignora a sequência completa de eventos neste botão
                return { ok: true, enviado: p.enviado };
              } catch {
                p.cancelar();
                return { ok: false, erro: 'impressão' };
              }
            }
          }
          return { ok: false, erro: 'op' };
        }
        """;
}
