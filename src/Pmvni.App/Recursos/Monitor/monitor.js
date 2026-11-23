"use strict";
const host = window.chrome.webview;
const article = document.querySelector("article");
const header = document.querySelector("header");
const dialog = document.querySelector("dialog");
const ns = "http://www.w3.org/2000/svg";
let state, page, signature, filter, expanded, showAll = false;
let headerKey = "", processKey = "", board;
const names = ["Resumo","Etapas","Detalhes","Consumo","Log"];
const dash = "—";
const format = n => n == null ? dash : n.toLocaleString("pt-BR",{maximumFractionDigits:1});
const pct = n => n == null ? dash : format(n) + "%";
function el(tag,cls,value) {
    const node = document.createElement(tag);
    if (cls) node.className = cls;
    if (value != null) node.textContent = value;
    return node;
}
function svgElement(tag,attrs) {
    const node = document.createElementNS(ns,tag);
    for (const [k,v] of Object.entries(attrs)) node.setAttribute(k,v);
    return node;
}
function part(node,key) { return node.querySelector('[data-part="'+key+'"]'); }
function block(id,values = {}) {
    const svg = document.getElementById(id).content.firstElementChild.cloneNode(true);
    for (const node of svg.querySelectorAll("[data-field]")) {
        const value = String(values[node.dataset.field] ?? "");
        node.querySelector("tspan").textContent = value;
        const title = svgElement("title",{}); title.textContent = value; node.append(title);
    }
    return svg;
}
function add(node,gap = 0,target = board) {
    if (gap) node.style.marginTop = gap+"px";
    target.append(node);
    return node;
}
function action(node,label,act) {
    node.setAttribute("role","button"); node.setAttribute("tabindex","0");
    node.setAttribute("aria-label",label); node.classList.add("action");
    node.addEventListener("click",act);
    node.addEventListener("keydown",e => {
        if (e.key === "Enter" || e.key === " ") {e.preventDefault(); act();}
    });
}
function openText(title,text) {
    dialog.querySelector("h2").textContent=title;
    dialog.querySelector("p").textContent=text;
    dialog.showModal();
}
document.getElementById("close").onclick=()=>dialog.close();
function button(label,act) {
    const b=el("button","link",label); b.onclick=act; return b;
}
function card() { return add(el("div","card")); }
function ring(parent,value,size,color,thickness,delta) {
    if (!parent) return;
    const r=(size-thickness)/2, c=size/2;
    const group=svgElement("g",{transform:"rotate(-90 "+c+" "+c+")"});
    const circle=(stroke,v) => {
        const attrs={cx:c,cy:c,r,fill:"none",stroke,"stroke-width":thickness,pathLength:100};
        if (v!=null && v<100) attrs["stroke-dasharray"]=Math.min(100,Math.max(0,v))+" 100";
        group.append(svgElement("circle",attrs));
    };
    circle("#e6e3de"); if(value>0) circle(color,value);
    if(delta!=null && value>0) circle("#65748e",Math.max(0,value-Math.min(delta,value)));
    parent.prepend(group);
}
function unitRing(svg,key,value,color) {
    const p=part(svg,key);
    p.replaceChildren();
    // Draw at device-independent pixel scale before fitting the unit SVG group.
    const normalized = svgElement("g",{transform:"scale(.01)"});
    p.append(normalized);
    ring(normalized,value,100,color,8);
}
// Indicador do menu (pílula verde 3 × 16) que desliza até o item atual, como no NavigationView do WinUI 3.
const navEl=document.querySelector("nav"),pill=el("span","nav-pill");pill.setAttribute("aria-hidden","true");navEl.append(pill);
function movePill(){
    const b=navEl.querySelector('button[aria-current="true"]');if(!b)return;
    const top=b.offsetTop+(b.offsetHeight-16)/2,prev=parseFloat(pill.style.top);
    if(!isNaN(prev)&&prev!==top){pill.classList.remove("stretch");void pill.offsetWidth;pill.classList.add("stretch");}
    pill.style.top=top+"px";pill.style.opacity="1";
}
addEventListener("resize",movePill);
function nav(name) {
    if (!names.includes(name)) return;
    host.postMessage(name);
}
document.querySelector("nav").onclick=e=>nav(e.target.closest("button")?.dataset.name);
function nativeTop() {
    const mobile=window.innerWidth<880;
    const top=mobile ? header.getBoundingClientRect().bottom-41 : header.getBoundingClientRect().top+window.innerWidth*.021;
    host.postMessage("topo:"+top);
}
function size() {
    const pad=getComputedStyle(article);
    const zoomHero=(article.clientWidth-parseFloat(pad.paddingLeft)-parseFloat(pad.paddingRight))/1536;
    heroSlot.style.zoom=zoomHero;
    if (board) board.style.zoom=(article.clientWidth-parseFloat(pad.paddingLeft)-parseFloat(pad.paddingRight)) / Number(board.dataset.width);
    nativeTop();
}
new ResizeObserver(size).observe(article);
addEventListener("resize",size); addEventListener("scroll",nativeTop,{passive:true});
function head() {
    const wide=["Resumo","Consumo"].includes(page);
    const key=JSON.stringify([wide,state.process,state.applicant]);
    if(key===headerKey) return;
    headerKey=key;
    header.replaceChildren(block(wide?"header-wide":"header-normal",{process:state.process,applicant:state.applicant}));
    // Processo e requerente ficam no topo do menu lateral; o cabeçalho mostra só o título.
    const proc=state.process||"—", pessoa=state.applicant||"Não informado";
    const navProcess=document.querySelector('[data-nav="process"]');
    const protocolo=/^(.+\/)(\d{4})$/.exec(proc);
    if(protocolo)navProcess.replaceChildren(protocolo[1],el("wbr"),el("span","protocol-year",protocolo[2]));
    else navProcess.textContent=proc;
    const quem=document.querySelector('[data-nav="applicant"]');quem.textContent=pessoa;quem.title=pessoa;
    quem.textContent=pessoa==="Não informado"?pessoa:pessoa.toLocaleLowerCase("pt-BR").replace(/(^|[\s-])(\p{L})/gu,(m,a,l)=>a+l.toLocaleUpperCase("pt-BR")).replace(/\b(De|Da|Do|Das|Dos|E)\b/g,w=>w.toLowerCase());
    const grupo=header.querySelector('[data-field="process"]')?.closest('g[transform^="matrix(425"]');
    if(grupo){grupo.remove();const svg=header.querySelector("svg"),v=svg.getAttribute("viewBox").split(" ").map(Number);v[3]-=34;svg.setAttribute("viewBox",v.join(" "));}
    // O nome do processo pode ocupar mais espaço que a amostra da prancheta.
    const field=header.querySelector('[data-field="process"]');
    const applicant=header.querySelector('[data-field="applicant"]');
    if(field && applicant) {
        const shift=Math.max(0,field.getBBox().width-85);
        if(shift) {
            const processGroup=field.parentNode.parentNode;
            const elements=[...processGroup.parentNode.children];
            for(const node of elements.slice(elements.indexOf(processGroup)+1))
                node.setAttribute("transform","translate("+shift+" 0) "+(node.getAttribute("transform")||""));
        }
    }
}
function stageTrail(stages, live) {
    const list = el("ol","stage-trail");
    list.setAttribute("aria-label","Progresso das etapas");
    stages.forEach((stage,i) => {
        const item = el("li");
        item.dataset.state = stage.state;
        if (stage.state === "Agora") item.setAttribute("aria-current","step");
        if (live && stages[i + 1]?.state === "Agora") item.classList.add("approaching");
        const marker = el("span","trail-marker",stage.state === "Feita" ? "✓" : "");
        marker.setAttribute("aria-hidden","true");
        item.append(marker,el("span","trail-label",String(i + 1).padStart(2,"0")+" "+stage.name+(stage.state==="Agora" && stage.percent!=null ? " · "+(stage.estimated?"≈ ":"")+pct(stage.percent) : "")));
        item.setAttribute("aria-label",stage.name+" · "+stage.status);
        list.append(item);
    });
    return list;
}
// Cartão de situação no padrão Fluent: anel de progresso, título com selo ao vivo e ladrilhos de tempo.
// Tempo com os segundos em tamanho menor ("12 min 05 s").
function setTime(node,value) {
    const m=/^(.*?)\s(\d{2} s)$/.exec(value||"");
    if(!m){node.textContent=value||"—";return;}
    node.replaceChildren(m[1],el("span","hero-sec",m[2]));
}
function statusHero(d) {
    const hero=el("div","hero");
    const ringBox=el("div","hero-ring");
    const size=132,stroke=11,r=(size-stroke)/2,v=Math.max(0,Math.min(100,Number(d.value)||0));
    const svg=svgElement("svg",{viewBox:"0 0 "+size+" "+size,width:size,height:size,"aria-hidden":"true"});
    const defs=svgElement("defs",{}),grad=svgElement("linearGradient",{id:"heroGrad",x1:"0",y1:"0",x2:"1",y2:"1"});
    grad.append(svgElement("stop",{offset:"0","stop-color":"#2fa05f"}),svgElement("stop",{offset:"1","stop-color":"#155b39"}));
    defs.append(grad);svg.append(defs);
    svg.append(svgElement("circle",{cx:size/2,cy:size/2,r,fill:"none",stroke:"#e8ece9","stroke-width":stroke}));
    if(v>0)svg.append(svgElement("circle",{cx:size/2,cy:size/2,r,fill:"none",stroke:"url(#heroGrad)","stroke-width":stroke,
        "stroke-linecap":"round",pathLength:100,"stroke-dasharray":(v>=100?100:v)+" 100",transform:"rotate(-90 "+size/2+" "+size/2+")"}));
    const center=el("div","hero-ring-center");
    center.append(el("span","hero-pct",d.percent||"—"));
    if(d.estimated)center.append(el("span","hero-est","estimado"));
    ringBox.append(svg,center);
    const info=el("div","hero-info"),top=el("div","hero-top");
    top.append(el("span","hero-status",d.status||"Aguardando execução"));
    if(d.live){const live=el("span","hero-live");live.append(el("span","hero-dot"),el("span",null,"Ao vivo"));top.append(live);}
    const current=el("div","hero-current");current.append(el("span","hero-glyph",""),el("span",null,d.current||"—"));
    info.append(top,current);
    if(d.progress)info.append(el("span","hero-progress",d.progress));
    const metrics=el("div","hero-metrics");
    for(const [name,label,glyph,value,help] of [["elapsed","Tempo decorrido","",d.elapsed,d.elapsed],["eta","Previsão de término","",d.eta,d.etaHelp||d.eta]]) {
        const tile=el("div","hero-tile"),icon=el("span","hero-tile-icon",glyph),body=el("div","hero-tile-body");
        const val=el("span","hero-tile-value");val.dataset.field=name;val.title=help||"";setTime(val,value);
        body.append(el("span","hero-tile-label",label),val);tile.append(icon,body);metrics.append(tile);
    }
    hero.append(ringBox,info,metrics);
    return hero;
}
function summary() {
    const d=state;
    if (d.meter) add(measurement(d.meter, true), 12);
    add(pageTitle("\uE8A0","Principais descobertas","Constatações preliminares até a auditoria cruzada."),18);
    // Contagens em HTML (ladrilhos separados, cada um com elevação ao passar o mouse).
    const counts=add(el("div","count-tiles"),10);
    [["ok","\uE73E","Atende","conformidades"],["fail","\uE711","Não atende","não conformidades"],
     ["unknown","\uE7BA","Falta comprovar","sem evidência"],["conflicts","\uE8AB","Divergências","inconsistências"]].forEach(([kind,glyph,label,caption],i)=>{
        const tile=el("div","count-tile "+kind),top=el("div","count-top"),bottom=el("div","count-bottom");
        top.append(el("span","count-icon",glyph),el("span",null,label));
        bottom.append(el("span","count-value",d.totals[i]??"0"),el("span","count-caption",caption));
        tile.append(top,bottom);counts.append(tile);
    });
    const rows=(d.findings||[]).filter(r=>!filter||r.classification===filter);
    const menu=el("div","filters"); menu.hidden=true;
    const filtro=fluentButton("\uE71C",filter??"Filtrar",()=>{menu.hidden=!menu.hidden;});filtro.setAttribute("aria-label","Filtrar descobertas");
    add(sectionHead("Evidências identificadas",rows.length+" registros",filtro),22);
    for(const value of [null,...new Set((d.findings||[]).map(r=>r.classification))])
        menu.append(button(value??"Todas as classificações",()=>{filter=value;showAll=false;render(true);}));
    add(menu);const list=card();
    for(const row of rows.slice(0,showAll?Infinity:4)) {
        const classification=({g:"Atende",r:"Não atende",a:"Falta comprovar"})[row.color] || "Informações divergentes";
        // Uma linha por evidência: classificação | selo de verificação | código e título | seta.
        const item=el("div","finding-row");item.dataset.color=row.color;
        const meta=el("div","finding-meta");
        meta.append(el("span","finding-class",classification),el("span","finding-check"+(row.verified?" ok":""),row.verified?"Verificada":"Preliminar"));
        const text=el("div","finding-text");text.append(el("strong",null,row.id),el("span",null,row.title));
        item.append(meta,text,el("span","stage-chevron","\uE76C"));
        action(item,row.title,()=>openText(row.id+" · "+row.title,row.classification+" · "+(row.verified?"Verificada":"Preliminar")));
        list.append(item);
    }
    if(!rows.length)list.append(el("p","empty",filter?"Nenhuma descoberta nesta classificação.":"Aguardando primeiras descobertas."));
    if(rows.length>4)add(fluentButton(showAll?"\uE70E":"\uE70D",showAll?"Recolher para a prévia":"Ver todos os "+rows.length+" registros",()=>{showAll=!showAll;render(true);}),12);
    evidenceButton();
}
function evidenceButton() {if(state.evidence)add(fluentButton("\uE8A5","Ver evidências por PDF e página",()=>host.postMessage("evidencias")),12);}
// Título de página comum: ícone Fluent alinhado à linha do título, título, subtítulo e tag opcional à direita.
function pageTitle(glyph,title,sub,tag) {
    // Linha 1: ícone + título, centralizados entre si; linha 2: subtítulo alinhado ao texto do título; tag à direita.
    const wrap=el("div","page-title"),main=el("div","pt-main"),row=el("div","pt-row");
    const icon=el("span","page-title-icon",glyph);icon.setAttribute("aria-hidden","true");
    row.append(icon,el("h2","page-title-h",title));
    main.append(row,el("p","page-title-sub",sub));wrap.append(main);
    if(tag)wrap.append(tag);
    return wrap;
}
function statusTag(text,live) {
    const tag=el("span","hero-live page-tag"+(live?"":" idle"));
    if(live)tag.append(el("span","hero-dot"));
    tag.append(el("span",null,text));
    return tag;
}
// Subtítulo de seção comum: título à esquerda, legenda e ações à direita.
function sectionHead(title,caption,...extra) {
    const head=el("div","section-head");
    head.append(el("h3",null,title));
    const right=el("div","section-right");
    if(caption)right.append(el("span","section-caption",caption));
    right.append(...extra);head.append(right);
    return head;
}
function fluentButton(glyph,label,act,primary) {
    const b=el("button","fl-btn"+(primary?" accent":""));
    if(glyph)b.append(el("span","fl-glyph",glyph));
    b.append(el("span",null,label));b.onclick=act;
    return b;
}
function stageBadge(s){return el("span","stage-badge",s.status);}
function stageId(name){return ({"Preparação":"prepare","Preparo":"prepare","Análise":"analyze"})[name];}
function openStrip(s,valor,result) {
    const strip=el("div","open-strip");
    const ringBox=el("div","open-ring"),svg=svgElement("svg",{viewBox:"0 0 60 60",width:60,height:60,"aria-hidden":"true"});
    ring(svg,s.percent,60,"#176b43",6);ringBox.append(svg,el("span","open-pct",valor));
    const state=el("div","open-state");state.append(el("strong",null,result),el("span",null,"Resultados recebidos nesta etapa"));
    const lead=el("div","open-lead");lead.append(ringBox,state);strip.append(lead);
    if(s.fronts?.length){
        const fronts=el("div","open-fronts");
        for(const f of s.fronts){
            const item=el("div","open-front"+(f.concluida?" done":""));
            const top=el("div","open-front-top");top.append(el("span","open-front-name","Seções "+f.inicio+"–"+f.fim),el("span","open-front-count",(f.concluida?"✓ ":"")+f.prontas+" de "+f.total));
            const bar=el("div","open-bar"),fill=el("i");fill.style.width=(f.total?100*f.prontas/f.total:0)+"%";bar.append(fill);
            item.append(top,bar);if(f.atividade)item.title=f.atividade;fronts.append(item);
        }
        strip.append(fronts);
    }
    if(s.executor){const ex=el("div","open-exec");ex.append(el("span","open-exec-label","Modelo"),el("span","open-exec-value",s.executor));strip.append(ex);}
    return strip;
}
function stages() {
    const d=state;
    add(pageTitle("\uE8FD","Atividades da análise","Acompanhe as etapas e os registros de execução.",statusTag(d.live?"Em andamento":d.status,d.live)),18);
    const list=card();list.classList.add("stage-list");list.style.marginTop="24px";
    const current=expanded===undefined?d.stages.findIndex(s=>s.state==="Agora"):expanded;
    d.stages.forEach((s,i)=>{
        const isOpen=current===i;
        const valor=s.percent == null ? dash : (s.estimated?"≈ ":"")+pct(s.percent);
        const values={...s,percent:valor,status:s.status,result:s.result||s.status};
        (s.fronts||[]).forEach((f,j)=>{values["front"+j]="Seções "+f.inicio+"–"+f.fim;values["count"+j]=f.prontas+" de "+f.total;});
        // Cada etapa numa linha só: ícone | nome · descrição | percentual | situação | seta; aberta, ganha a faixa de detalhes.
        const row=el("div","stage-row"+(isOpen?" stage-open":""));
        const head=el("div","stage-head");
        const glyph=s.state==="Feita"?"":({prepare:"",analyze:""})[stageId(s.name)]||(s.name==="Revisão final"?"":"");
        const text=el("div","stage-text");text.append(el("span","stage-name",s.name),el("span","stage-desc",s.description||""));
        head.append(el("span","stage-icon",glyph),text);
        if(!isOpen && s.percent!=null)head.append(el("span","stage-pct",valor));
        head.append(stageBadge(s),el("span","stage-chevron",isOpen?"":""));
        row.append(head);
        if(isOpen)row.append(openStrip(s,valor,values.result));
        row.dataset.state=s.state;
        row.setAttribute("aria-expanded",isOpen);
        action(row,s.name+" · "+s.status,()=>{expanded=isOpen?-1:i;render(true);
            if(!isOpen)article.querySelector('[aria-expanded="true"]')?.classList.add("unfolding");});
        list.append(row);
    });
    add(fluentButton("\uE81C","Ver registros",()=>nav("Log")),16);
}
// Detalhes: uma linha por etapa (como em Etapas) e, embaixo, os grupos lado a lado com ✓ (concluído) ou ○ (pendente) em cada item.
function checkList(container,label,items,done) {
    const entries=items.flatMap(item=>{
        if(item && typeof item==="object")return [[item.text,item.done]];
        return String(item??"").split(/\r?\n/).map(t=>[t.trim(),done]);
    }).filter(([t])=>t);
    if(!entries.length)return;
    const panel=el("section","dt-panel");
    const ok=entries.filter(([,d])=>d===true).length;
    const top=el("div","dt-panel-top");top.append(el("span","dt-panel-title",label),el("span","dt-panel-count",ok+"/"+entries.length));
    const list=el("ul","dt-items");
    for(const [t,d] of entries){
        const li=el("li",d===true?"ok":d==="warn"?"warn":"wait");
        const mark=el("span","dt-mark",d===true?"":d==="warn"?"":"");mark.setAttribute("aria-label",d===true?"Concluído":d==="warn"?"Atenção":"Pendente");
        li.append(mark,el("span","dt-text",t));list.append(li);
    }
    panel.append(top,list);container.append(panel);
}
function details() {
    const d = state;
    add(pageTitle("\uE7C3","Detalhes da análise","Plano, registros e resultados de cada etapa do processo.",el("span","dt-chip",d.stages.length+" etapas mapeadas")),18);
    const list=card();list.classList.add("stage-list","detail-list");list.style.marginTop="20px";
    for (const [i, s] of d.stages.entries()) {
        const done=s.state==="Feita";
        const row=el("div","stage-row dt-stage");row.dataset.state=s.state;
        const head=el("div","stage-head");
        const text=el("div","stage-text");
        text.append(el("span","stage-name",String(i+1).padStart(2,"0")+"  "+s.name),el("span","stage-desc",s.scope||s.description||""));
        head.append(el("span","stage-icon",done?"":s.state==="Agora"?"":""),text);
        for(const fact of [s.executor,...s.measures].filter(Boolean))head.append(el("span","dt-chip",fact));
        head.append(stageBadge(s));
        row.append(head);
        const grid=el("div","dt-grid");
        if (s.plannedWork?.startsWith("Saídas previstas: "))
            checkList(grid,"Entregas previstas",s.plannedWork.slice("Saídas previstas: ".length).split(/, (?![^()]*\))/),done);
        else if (s.plannedWork) checkList(grid,"Plano do preparo",[s.plannedWork],done);
        checkList(grid,"Passos da IA",s.plans,done);
        checkList(grid,"Frentes de análise",s.fronts.map(f=>({text:"Seções "+f.inicio+"–"+f.fim+" · "+f.prontas+" de "+f.total+(f.atividade?" · "+f.atividade:""),done:done||!!f.concluida})),done);
        checkList(grid,"Registros da execução",(s.record||"").split(/\r?\n/).map(t=>t==="nova"?"Sessão iniciada":t),true);
        checkList(grid,"Objeções",s.objections.map(t=>({text:t,done:"warn"})),"warn");
        if(grid.children.length)row.append(grid);
        list.append(row);
    }
    for (const [title, items, mode] of [["Avisos e consertos registrados", d.warnings,"warn"],
        ["Falha da execução", [d.error],"warn"], ["Última mensagem", [d.lastMessage],true]]) {
        if (!items.some(Boolean)) continue;
        const panel = el("div", "dt-extra");
        checkList(panel, title, items.filter(Boolean).map(t=>({text:t,done:mode})));
        add(panel, 16);
    }
}
function log() {
    const d=state;
    add(pageTitle("\uE81C","Log de execução","Registros cronológicos por hora do evento e ações realizadas durante a análise.",statusTag(d.live?"Em execução":d.status,d.live)),18);
    add(sectionHead(d.events.length+" eventos registrados",d.last),20);
    // Uma linha por evento: hora | tipo | mensagem (clique abre o texto completo).
    const list=card();list.classList.add("log-list");list.style.marginTop="10px";
    const cols=el("div","log-row log-cols");cols.append(el("span",null,"Hora"),el("span",null,"Tipo"),el("span",null,"Evento"));list.append(cols);
    for(const e of d.events){
        const kind=e.type==="IA"?"ia":e.type==="CONCLUÍDO"?"ok":e.type==="ERRO"?"err":e.type==="ATENÇÃO"?"warn":"info";
        const row=el("div","log-row");row.dataset.kind=kind;
        row.append(el("span","log-time",e.time||dash),el("span","log-tag",e.type),el("span","log-msg",e.message));
        action(row,e.message,()=>openText((e.time||dash)+" · "+e.type,e.message));list.append(row);
    }
    if(!d.events.length)list.append(el("p","empty","Aguardando registros de execução."));
    evidenceButton();
}
function measurement(m, compact) {
    const panel = el("section", compact ? "usage-reading compact" : "usage-reading");
    panel.setAttribute("aria-label", "Medições de consumo");
    function metric(title, amount, detail) {
        const group = el("div");
        group.append(el("span", "", title), el("strong", "", amount), el("small", "", detail));
        panel.append(group);
    }
    const tokenTime = m.tokenTime ? "Medição às " + m.tokenTime :
        m.total != null ? "Leitura registrada" : state.live ? "Aguardando dados do provedor" : "Sem leitura registrada";
    metric("Tokens desta análise", format(m.total), (m.partial && m.total != null ? "Cobertura parcial · " : "") + tokenTime);
    if (!compact && m.input != null) metric("Entrada nova", format(m.fresh), "Tokens de entrada fora do cache");
    const quotaDetail = (source, time, value) => {
        if (m.quotaApplicable === false) return "Rota sem cota de assinatura";
        const label = [source, time && "Leitura às " + time].filter(Boolean).join(" · ");
        return label || (value != null ? "Última leitura registrada" : state.live ? "Aguardando leitura da conta" : "Sem leitura registrada");
    };
    metric("Cota usada da conta · 5 h", pct(m.short), quotaDetail(m.quotaSource, m.quotaTime, m.short));
    metric("Cota usada da conta · semana", pct(m.week), quotaDetail(m.weekSource, m.weekTime, m.week));
    return panel;
}
function usage() {
    const u=state.usage,rows=u.rows,ias=rows.filter(r=>!r.local);
    const short=ias.findLast(r=>r.usada5h!=null),week=ias.findLast(r=>r.usadaSemana!=null);
    // A mesma conta pode executar outros trabalhos e o mesmo modelo pode usar contas diferentes.
    const shortUsed=short?.curta, weeklyUsed=week?.semanal;
    const meter=state.meter;
    const shortPercent=meter ? meter.short : short?.usada5h, weekPercent=meter ? meter.week : week?.usadaSemana;
    const points=n=>n==null?dash:format(n)+" p.p.";
    const values={...u,cache:u.cached,elapsed:state.elapsed,eta:"Previsão de término "+state.eta,inputHelp:ias.at(-1)?.executor??"Aguardando medição",
        outputHelp:u.outputPercent==null?"Saída informada pela IA":pct(u.outputPercent)+" do volume de entrada",
        cacheHelp:u.cachePercent==null?"Cache informado pela IA":pct(u.cachePercent)+" da entrada reaproveitada",
        cachePercent:pct(u.cachePercent),shortPercent:pct(shortPercent),weeklyPercent:pct(weekPercent),
        shortDelta:points(shortUsed)+" no intervalo",weeklyDelta:points(weeklyUsed)+" no intervalo",durationCaption:"Onde os "+state.elapsed+" foram gastos"};
    const chips=el("div","title-chips");
    chips.append(el("span","dt-chip","Entrada total · "+(state.usage.input??dash)),el("span","dt-chip",state.usage.rows.filter(r=>!r.local).at(-1)?.executor??"Aguardando medição"));
    add(pageTitle("\uEB05","Consumo e desempenho","Tokens, cotas e tempo gastos pela análise até agora.",chips),18);
    if (meter) add(measurement(meter, false), 16);
    if (u.budget) {
        const budget = el("section", "budget-note");
        budget.append(el("strong", "", "Cota de 5 h desta análise"));
        budget.append(el("span", "", points(u.budget.medido) + " observados em contas sem compartilhamento detectado"));
        if (u.budget.semAtribuicao > 0)
            budget.append(el("span", "", points(u.budget.semAtribuicao) + " sem atribuição individual"));
        budget.append(el("span", "", "Meta por análise completa · 50 p.p."));
        add(budget, 16);
    }
    // Sem ladrilhos repetidos: tempo e previsão estão no cabeçalho fixo e cache, entrada nova e saída no gráfico de composição.
    const charts=add(block("charts",values),18);
    ring(part(charts,"cacheRing"),u.cachePercent,148,"#176b43",20);
    ring(part(charts,"shortRing"),shortPercent,112,shortUsed==null?"#65748e":"#b67b17",14,shortUsed);
    ring(part(charts,"weeklyRing"),weekPercent,112,weeklyUsed==null?"#65748e":"#647bb4",14,weeklyUsed);
    const times=part(charts,"times");
    const groups=Map.groupBy(rows.filter(r=>r.seconds!=null),r=>r.stage);
    const durations=[...groups].map(([name,rs])=>({name,seconds:rs.reduce((a,r)=>a+r.seconds,0),time:rs.length===1?rs[0].time:format(rs.reduce((a,r)=>a+r.seconds,0)/60)+" min"}));
    const max=Math.max(1,...durations.map(r=>r.seconds));
    durations.forEach((r,i)=>{
        const y=17+i*Math.min(46,196/durations.length);
        for(const [x,anchor,label] of [[0,"start",r.name],[450,"end",r.time]]) {
            const txt=svgElement("text",{x,y,fill:"#424242","font-size":13,"text-anchor":anchor});txt.textContent=label;times.append(txt);
        }
        for(const [width,fill] of [[450,"#e5e3df"],[450*r.seconds/max,"#176b43"]])
            times.append(svgElement("rect",{x:0,y:y+7,width,height:5,rx:2,fill}));
    });
    const executors=card();executors.style.marginTop="20px";executors.append(sectionHead("Consumo por executor","Cota gasta por modelo de IA e recursos da máquina no processamento local"));
    // Um executor por linha: selo | nome e etapas | duas medidas com minibarra.
    for(const [name,group] of Map.groupBy(rows,r=>r.executor)){
        const r=group.at(-1);
        const row=el("div","exec-row"+(r.local?" local":""));
        const who=el("div","exec-who");who.append(el("span","exec-name",name),el("span","exec-stages",[...new Set(group.map(v=>v.stage))].join(", ")));
        row.append(el("span","exec-badge"+(r.local?" pc":""),r.local?"PC":"IA"),who);
        for(const [label,value,bar,color] of r.local?[["CPU",r.cpu,null],["RAM",r.ram,null]]:[["Variação · 5 h",points(r.curta),r.curta,"#b67b17"],["Variação · semana",points(r.semanal),r.semanal,"#687ab2"]]){
            const m=el("div","exec-metric"),top=el("div","exec-metric-top");top.append(el("span",null,label),el("strong",null,value??dash));m.append(top);
            if(bar!==null){const b=el("div","open-bar"),f=el("i");f.style.width=Math.min(100,Math.max(0,bar||0))+"%";f.style.background=color;b.append(f);m.append(b);}
            row.append(m);
        }
        executors.append(row);
    }
    const table=card();table.style.marginTop="20px";table.append(sectionHead("Consumo por etapa",new Set(rows.map(r=>r.stage)).size+" de "+state.stages.length+" etapas com registro"));
    const head=el("div","use-row use-cols");for(const t of ["Etapa","Executor","Entrada","Saída","Cache lido","Cota 5 h","Cota semanal","Tempo"])head.append(el("span",null,t));table.append(head);
    rows.forEach(r=>{
        const row=el("div","use-row");
        const ex=el("span","use-exec");ex.append(el("span","exec-badge"+(r.local?" pc":""),r.local?"PC":"IA"),el("span",null,r.executor));
        row.append(el("span","use-stage",r.stage),ex);
        for(const v of [r.input,r.output,r.cache,points(r.curta),points(r.semanal),r.time])row.append(el("span","use-num",v??dash));
        action(row,r.stage+" · "+r.executor,()=>openText(r.stage+" · "+r.executor,r.details.join("\n")||"Sem medição."));
        table.append(row);
    });
    if(!rows.length)for(const box of [executors,table])box.append(el("p","empty","Aguardando medição."));
}
// Cabeçalho comum e fixo a todas as páginas: situação, tempos e trilha das etapas.
const heroSlot=el("div","hero-fixed");
let heroKey="";
function renderHero() {
    const key=JSON.stringify([state.status,state.live,state.percent,state.value,state.current,state.progress,state.estimated,state.stages.map(s=>[s.name,s.state,s.percent,s.estimated])]);
    if(key===heroKey){updateClocks(state);return;}
    heroKey=key;
    const overview=el("section","overview");
    overview.append(statusHero(state),stageTrail(state.stages,state.live));
    heroSlot.replaceChildren(overview);
}
function render(force=false) {
    if(!state)return;
    const scrollTop=window.scrollY;
    const changed=page!==state.aba;
    page=state.aba;head();renderHero();
    if(!article.contains(heroSlot)){article.prepend(heroSlot);size();}
    // Atualizar o relógio não deve recriar tabelas, interromper a seleção ou deslocar o foco.
    const key=JSON.stringify(page==="Log"?[page,state.events,state.last,state.status,state.evidence]:page==="Etapas"?
        [page,state.stages,state.status,state.count,state.percent,state.live]:page==="Detalhes"?
        [page,state.stages,state.plan,state.warnings,state.error,state.lastMessage]:state);
    if(!force && signature===key)return;
    signature=key;
    const buttons=[...document.querySelectorAll("nav button")];
    for(const b of buttons)b.setAttribute("aria-current",String(b.dataset.name===page));
    movePill();
    const followLog=page==="Log" && !changed && window.scrollY+window.innerHeight>=document.documentElement.scrollHeight-4;
    const active=document.activeElement,focusKey=article.contains(active)?active.getAttribute("aria-label"):null;
    board=el("div","board");
    if(changed)board.classList.add("entering");
    board.dataset.width=["Resumo","Consumo"].includes(page)?1536:1376;
    board.style.width=board.dataset.width+"px";
    ({Resumo:summary,Etapas:stages,Detalhes:details,Consumo:usage,Log:log})[page]();
    article.setAttribute("aria-label",page);article.replaceChildren(heroSlot,board);size();
    if(changed)window.scrollTo(0,0);
    else if(followLog)window.scrollTo(0,document.documentElement.scrollHeight);
    else {
        if(focusKey)[...article.querySelectorAll("[aria-label]")].find(n=>n.getAttribute("aria-label")===focusKey)?.focus({preventScroll:true});
        window.scrollTo({top:scrollTop,behavior:"instant"});
    }
}
function updateClocks(data) {
    for(const [name,value] of [["elapsed",data.elapsed],["eta",data.eta],["durationCaption","Onde os "+data.elapsed+" foram gastos"]]) {
        const field=article.querySelector('[data-field="'+name+'"]');
        const help=name==="eta"?(data.etaHelp||value):value;
        if(field?.querySelector("tspan")){field.querySelector("tspan").textContent=value;field.querySelector("title").textContent=help;}
        else if(field){setTime(field,value);field.title=help;}
    }
}
host.addEventListener("message",({data})=>{
    if(data?.clock && state) {
        state.elapsed=data.elapsed;state.eta=data.eta;state.etaHelp=data.etaHelp;
        updateClocks(data);
        return;
    }
    if(!data || !names.includes(data.aba))return;
    if(processKey!==data.run){filter=null;expanded=undefined;showAll=false;processKey=data.run;}
    state=data;render();
});
host.postMessage("pronto");
