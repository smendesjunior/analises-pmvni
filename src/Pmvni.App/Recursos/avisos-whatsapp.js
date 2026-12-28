// Segunda fonte de avisos para quando o site só atualiza o DOM. Toda a
// comparação fica nesta página. Não há histórico em disco nem busca de fotos.
(() => {
    if (window !== window.top || location.origin !== "https://web.whatsapp.com") return;
    const web = window.chrome?.webview;
    if (!web?.addEventListener) return;

    const limpar = s => (s || "").replace(/[\u200e\u200f]/g, "").replace(/\s+/g, " ").trim();
    const linha = '[role="listitem"],[role="row"],[data-testid="cell-frame-container"]';
    const silenciada = '[data-icon*="muted"],[data-testid="muted"],[aria-label*="silenciad" i],[aria-label*="muted" i]';
    const saida = '[data-icon^="msg-check"],[data-icon^="msg-dblcheck"],[data-icon="msg-time"],[data-testid="draft"]';
    const citacao = '[data-testid*="quoted"],[data-quoted-message]';
    const seloPorId = '[data-testid*="unread-count"],[data-testid*="unread-badge"]';
    const rotuloNaoLidas = /não lid[ao]|no leíd[ao]|unread/i;
    const nomeDe = el => {
        const titulo = el?.querySelector('[data-testid="cell-frame-title"] [title],span[dir][title]')
            || el?.querySelector('[data-testid="cell-frame-title"],span[title],span[dir="auto"]');
        return limpar(titulo?.title || titulo?.textContent);
    };
    function naoLidas(el) {
        let n = 0;
        for (const selo of [el,...el.querySelectorAll('[aria-label],[data-testid*="unread"]')]) {
            const texto = limpar(selo.getAttribute("aria-label"));
            if (!rotuloNaoLidas.test(texto) && !selo.matches(seloPorId)) continue;
            // O rótulo da própria linha também pode conter números de telefone ou horários.
            const numero = texto.match(/(?:^|\D)(\d{1,7}\+?)\s*(?:(?:mensage(?:m|ns)|conversas?|mensajes?|chats?)\s+(?:não lid[ao]s?|no leíd[ao]s?)|unread (?:messages?|chats?)|não lid[ao]s?)/i)?.[1]
                || (selo === el ? "" : limpar(selo.textContent));
            if (/^\d{1,7}\+?$/.test(numero)) n = Math.max(n, parseInt(numero,10) + Number(numero.endsWith("+")));
        }
        return n;
    }
    // A prévia pode dividir o contêiner com o título do SVG e o selo.
    // Um rótulo de não lidas também pode descrever a linha inteira.
    function acessorio(el) {
        return el.matches('svg,[data-icon],[data-testid="cell-frame-meta"],[data-testid="msg-meta"],' + seloPorId) ||
            rotuloNaoLidas.test(limpar(el.getAttribute("aria-label"))) && /^\d{1,7}\+?$/.test(limpar(el.textContent));
    }
    function textoDe(el, linha) {
        if (!el) return "";
        // Um span com direção própria pode estar dentro do selo.
        if (linha) {
            for (let pai = el.parentElement; pai && pai !== linha; pai = pai.parentElement)
                if (acessorio(pai)) return "";
        }
        function lerNo(no) {
            if (no.nodeType === 3) return no.nodeValue;
            if (no.nodeType !== 1 || acessorio(no)) return "";
            if (no === el && no.title) return no.title;
            // Preserve emojis sem criar cópias de imagens ou consultar suas URLs.
            if (no.tagName === "IMG") return no.alt;
            if (no.tagName === "BR") return " ";
            return Array.from(no.childNodes,lerNo).join("");
        }
        return limpar(lerNo(el));
    }
    function trecho(el, nome) {
        const resumo = el.querySelector('[data-testid="last-msg"],[data-testid="msg-preview"]')
            || el.querySelector('[data-testid="cell-frame-secondary"]');
        if (resumo) return textoDe(resumo, el);
        for (const item of el.querySelectorAll('span[title],span[dir]')) {
            if (item.closest("button,[role=button]")) continue;
            const texto = textoDe(item, el);
            if (texto && texto !== nome && !/^\d\d?:\d\d$/.test(texto)) return texto;
        }
        return "";
    }
    // Ao sincronizar ou voltar ao fim do histórico, o site pode acrescentar
    // bolhas depois da última conhecida. Descarte datas e horários antigos.
    function antiga(el) {
        const dados = [...el.querySelectorAll("[data-pre-plain-text]")].find(n => !n.closest(citacao));
        const marca = limpar(dados?.dataset.prePlainText?.split("]")[0] ||
            el.querySelector('[data-testid="cell-frame-meta"],[data-testid="msg-meta"]')?.textContent);
        if (!marca) return false;
        if (/ontem|ayer|yesterday/i.test(marca)) return true;
        const agora = new Date();
        const data = marca.match(/(\d{1,2})[./-](\d{1,2})[./-](\d{2,4})/);
        if (data) {
            const d = agora.getDate(), m = agora.getMonth()+1;
            if (+data[3]%100 !== agora.getFullYear()%100 ||
                !(+data[1] === d && +data[2] === m || +data[1] === m && +data[2] === d)) return true;
        }
        const hora = marca.match(/(\d{1,2}):(\d\d)\s*([ap])?\.?\s*m?/i);
        if (!hora) return false;
        const horas = hora[3] ? +hora[1]%12 + (/p/i.test(hora[3]) ? 12 : 0) : +hora[1];
        const intervalo = Math.abs((agora.getHours()-horas)*60 + agora.getMinutes() - Number(hora[2]));
        return Math.min(intervalo,1440-intervalo)>5;
    }
    function foto(el) {
        // Desenhar só a imagem já carregada não abre URLs. Se a origem vedar a
        // leitura dos pixels, entregue o aviso normalmente sem a miniatura.
        const img = el?.querySelector('img:not([data-plain-text]):not(.emoji)');
        if (!img?.complete || !img.naturalWidth || img.closest('span[dir],[data-testid="last-msg"],[data-testid="msg-preview"]')) return "";
        try {
            const tela = document.createElement("canvas");
            tela.width = tela.height = 64;
            tela.getContext("2d").drawImage(img,0,0,64,64);
            return tela.toDataURL("image/png");
        } catch { return ""; }
    }

    let previa = false, foco = true, pronto = false;
    let listaAnterior, anteriores = new Map(), painelAnterior, ultimoTotal = 0;
    let possivelNova, aumento = -Infinity;
    const vistos = new Set(), recentes = [];
    function avisar(fonte, nome, mensagem, origem, alternativa) {
        if (foco) return;
        // Um aviso da lista pode vir antes ou depois da bolha no painel.
        // Consuma apenas o par, sem descartar repetições vindas da mesma fonte.
        const agora = performance.now();
        while (recentes.length && agora - recentes[0].quando > 2500) recentes.shift();
        const par = recentes.findIndex(r => r.fonte !== fonte && r.nome === nome &&
            (!r.mensagem || !mensagem || r.mensagem === mensagem ||
                r.mensagem.endsWith(": " + mensagem) || mensagem.endsWith(": " + r.mensagem)));
        if (par >= 0) { recentes.splice(par,1); return; }
        if (painelAnterior?.nome === nome) recentes.push({fonte,nome,mensagem,quando:agora});
        web.postMessage({
            tipo:"pmvni-whatsapp-aviso", id:crypto.randomUUID(),
            nome:previa ? nome.slice(0,200) : "",
            mensagem:previa ? mensagem.slice(0,600) : "",
            foto:previa ? foto(origem) || foto(alternativa) : ""
        });
    }

    // A conversa aberta em segundo plano nem sempre ganha selo de não lidas.
    // Só vale o que foi acrescentado após a última bolha já conhecida. Trocar
    // de conversa ou carregar trechos antigos estabelece uma nova referência.
    function lerPainel(atuais, comparar) {
        const painel = document.getElementById("main");
        const cabecalho = painel?.querySelector("header");
        const nome = nomeDe(cabecalho);
        const anterior = painelAnterior;
        painelAnterior = null;
        if (!nome) return;
        const bolhas = new Map();
        for (const el of painel.querySelectorAll('.message-in,.message-out,[data-id^="false_"],[data-id^="true_"]')) {
            if (el.closest(citacao)) continue;
            const bloco = el.closest("[data-id]") || el;
            bolhas.set(bloco.dataset.id || bloco, bloco);
        }
        const ids = [...bolhas.keys()];
        if (!ids.length) return;
        painelAnterior = {painel,nome,ultimo:ids.at(-1)};
        const pos = anterior?.painel === painel && anterior.nome === nome ? ids.indexOf(anterior.ultimo) : -1;
        const contato = atuais.get(nome)?.el;
        if (comparar && pos >= 0 && !cabecalho.querySelector(silenciada) && !contato?.querySelector(silenciada)) {
            for (const id of ids.slice(pos+1)) {
                const el = bolhas.get(id);
                if (vistos.has(id) || el.matches('.message-out,[data-id^="true_"]') || el.querySelector(".message-out")) continue;
                if (antiga(el)) continue;
                const texto = previa && [...el.querySelectorAll('[data-testid="msg-text"],.selectable-text,.copyable-text [dir]')]
                    .find(n => !n.closest(citacao));
                avisar("painel",nome,previa ? textoDe(texto) : "",cabecalho,contato);
            }
        }
        for (const id of ids.slice(-150)) if (typeof id === "string") vistos.add(id);
        while (vistos.size > 400) vistos.delete(vistos.values().next().value);
    }

    function ler(comparar) {
        // Um recado do MessageChannel ainda pode chegar depois de recuperar o foco.
        if (foco && pronto) return;
        const lista = document.querySelector("#pane-side") || document.querySelector('#side [role="grid"],#side [role="list"]');
        const atuais = new Map();
        for (const el of lista?.querySelectorAll(linha) || []) {
            if (el.parentElement.closest(linha)) continue;
            const nome = nomeDe(el);
            if (nome) atuais.set(nome,{el,n:naoLidas(el)});
            if (foco && nome) break;
        }
        if (!pronto && atuais.size) {
            pronto = true;
            web.postMessage({tipo:"pmvni-whatsapp-pronto"});
        }
        if (foco) {
            if (pronto) observador.disconnect();
            return;
        }
        lerPainel(atuais,comparar);
        const total = Number(document.title.match(/^\s*\((\d+)\+?\)/)?.[1] || 0);
        const agora = performance.now();
        if (comparar && lista === listaAnterior && anteriores.size && atuais.size && !foco) {
            if (total > ultimoTotal) aumento = agora;
            // Linha recém-montada pode ser apenas rolagem. Exija também
            // aumento no título, que pode chegar em outra atualização do site.
            const novas = [...atuais].filter(([nome,{n}]) => n && !anteriores.has(nome));
            if (novas.length) possivelNova = novas.length === 1 ? {nome:novas[0][0],quando:agora} : null;
            if ([...atuais].some(([nome,{n}]) => n > anteriores.get(nome)?.n)) possivelNova = null;
            for (const [nome,{el,n}] of atuais) {
                const antes = anteriores.get(nome);
                const nova = possivelNova?.nome === nome && agora - possivelNova.quando < 1500 && agora - aumento < 1500;
                if (!n || (!nova && (!antes || n <= antes.n))) continue;
                possivelNova = null;
                aumento = -Infinity;
                // Se o título também subir, o Editor precisa saber que esta
                // mudança já foi examinada. O sinal não contém dados da conversa.
                const ignorar = el.matches(silenciada) || el.querySelector(silenciada) || el.querySelector(saida) || antiga(el);
                const texto = ignorar ? "" : trecho(el,nome);
                if (ignorar || /^(rascunho|draft|borrador):/i.test(texto)) {
                    web.postMessage({tipo:"pmvni-whatsapp-silenciado"});
                    continue;
                }
                avisar("lista",nome,previa ? texto : "",el);
            }
        } else {
            possivelNova = null;
            aumento = -Infinity;
        }
        anteriores = atuais;
        listaAnterior = lista;
        ultimoTotal = total;
    }

    // Agrupe as mutações da mesma atualização sem depender de animação ou de
    // temporizadores, que o navegador reduz quando o módulo está oculto.
    let iniciado = false, agendado = false;
    const canal = new MessageChannel();
    canal.port1.onmessage = () => { agendado = false; ler(true); };
    const observador = new MutationObserver(mudancas => {
        if (agendado) return;
        if (listaAnterior?.isConnected && !mudancas.some(m => {
            const el = m.target.nodeType === 1 ? m.target : m.target.parentElement;
            return el?.closest("#pane-side,#side,#main,title") && !el.closest("footer");
        }) && painelAnterior?.painel === document.getElementById("main")) return;
        agendado = true;
        canal.port2.postMessage(null);
    });
    web.addEventListener("message", ({data}) => {
        if (data?.tipo !== "pmvni-whatsapp-config") return;
        const novaPrevia = data.previa === true, novoFoco = data.foco !== false;
        if (iniciado && previa === novaPrevia && foco === novoFoco) return;
        previa = novaPrevia;
        foco = novoFoco;
        iniciado = true;
        recentes.length = 0;
        if (foco) {
            // O Editor já lê o contador pelo título e pela conferência periódica.
            // Libere os nós antigos e observe só até a primeira lista ficar pronta.
            anteriores.clear();
            listaAnterior = painelAnterior = possivelNova = null;
            if (pronto) { observador.disconnect(); return; }
        }
        observador.observe(document,{subtree:true,childList:true,characterData:true,
            attributes:true,attributeFilter:["aria-label","title","data-id"]});
        // Ao sair da conversa, tome o conteúdo atual como base sem anunciar o histórico.
        ler(false);
    });
})();
