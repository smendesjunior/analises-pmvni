# Gera os esboços da janela flutuante a partir de componentes padronizados.
G = dict(ok="&#xE8FB;", ia="&#xE99A;", chev="&#xE70D;", undo="&#xE7A7;", redo="&#xE7A6;", hist="&#xE81C;", close="&#xE8BB;",
         check="&#xE73E;", info="&#xE946;", warn="&#xE7BA;", calc="&#xE8EF;", text="&#xE8D2;", grid="&#xE80A;", tag="&#xE8EC;",
         add="&#xE710;", delete="&#xE74D;", restore="&#xE777;", send="&#xE724;", open="&#xE8A7;", edit="&#xE70F;", link="&#xE71B;", cal="&#xE787;", img="&#xEB9F;", down="&#xE70D;", up="&#xE70E;", refresh="&#xE72C;")

CSS = """
:root{--accent:#1E7A46;--text:#1a1a1a;--text2:#5d5d5d;--text3:#8a8a8a;--stroke:#e5e5e5}
*{box-sizing:border-box;margin:0;padding:0}
body{width:900px;font-family:"Segoe UI Variable Text","Segoe UI",sans-serif;font-size:14px;color:var(--text);background:linear-gradient(135deg,#e6ece8,#e3e7ec 60%,#e8ece6)}
.v{display:none;padding:22px 40px 40px}.v:target{display:block}
.cap{display:flex;align-items:baseline;gap:12px;margin:0 4px 14px}
.cap b{font-family:"Segoe UI Variable Display","Segoe UI";font-size:22px;font-weight:600}.cap span{font-size:13px;color:var(--text2)}
.i{font-family:"Segoe Fluent Icons","Segoe MDL2 Assets";font-style:normal;font-weight:400;line-height:1;font-size:16px}
.fw{position:relative;width:820px;border-radius:8px;background:#fcfcfc;border:1px solid rgba(0,0,0,.09);box-shadow:0 32px 64px rgba(0,0,0,.17),0 2px 21px rgba(0,0,0,.13)}
.grip{position:absolute;left:50%;top:5px;width:36px;height:4px;border-radius:2px;background:#d1d1d1;transform:translateX(-50%)}
/* cabeçalho */
.fh{display:flex;align-items:flex-start;gap:4px;padding:16px 12px 12px 20px}
.kick{font-size:12px;color:var(--text2);letter-spacing:.04em}
.ttl{font-family:"Segoe UI Variable Display","Segoe UI";font-size:20px;font-weight:600;line-height:28px}
.ib{width:32px;height:32px;border-radius:4px;display:grid;place-items:center;flex:none}
.ib .i{font-size:16px}.ib.dis{color:#bdbdbd}
/* faixa de estado */
.top{display:flex;align-items:flex-end;gap:16px;padding:0 20px 16px}
.fld .lab{font-size:12px;color:var(--text2);margin-bottom:6px}
.hintl{font-size:12px;color:var(--text2);display:flex;align-items:center;gap:6px;height:32px}
.hintl .i{font-size:12px;color:var(--accent)}
.tg{margin-left:auto;display:flex;align-items:center;gap:12px;height:32px;font-size:14px}
.sw{width:40px;height:20px;border-radius:10px;background:var(--accent);position:relative;flex:none}
.sw::after{content:"";position:absolute;right:4px;top:4px;width:12px;height:12px;border-radius:50%;background:#fff}
/* menus: um formato só */
.dd{position:relative;display:inline-flex;align-items:center;gap:8px;height:32px;padding:0 10px 0 12px;border-radius:4px;background:#fdfdfd;border:1px solid #e5e5e5;border-bottom-color:#c4c4c4;font-size:14px;white-space:nowrap}
.dd>.i{font-size:10px;color:var(--text2);margin-left:auto}
.dd.sym{min-width:58px;font-size:16px;font-weight:600;justify-content:space-between}
.dd.w{min-width:120px}
.dd.open{background:#f3f3f3}
.pill{display:inline-flex;align-items:center;gap:8px;height:32px;padding:0 10px 0 14px;border-radius:16px;font-family:"Segoe UI",sans-serif;font-size:12px;font-weight:700;letter-spacing:.07em;border:1px solid;white-space:nowrap}
.pill .d{width:8px;height:8px;border-radius:50%}.pill .i{font-size:10px;margin-left:2px}
.pill.sm{height:22px;font-size:10.5px;padding:0 10px;gap:6px}.pill.sm .d{width:7px;height:7px}
.ok{background:#e3f4e6;color:#2f7d43;border-color:#a9d8b3}.ok .d{background:#3d9a55}
.fc{background:#fdf3d4;color:#8a6500;border-color:#efd27a}.fc .d{background:#d4a017}
.dv{background:#fde9dc;color:#a4441a;border-color:#f2b894}.dv .d{background:#e07a3f}
.na{background:#fbe3e3;color:#a12626;border-color:#eeaaaa}.na .d{background:#d13a3a}
.menu{position:absolute;left:-1px;top:38px;min-width:260px;background:#fcfcfc;border:1px solid rgba(0,0,0,.1);border-radius:8px;box-shadow:0 8px 16px rgba(0,0,0,.14);padding:4px;z-index:9;font-size:14px;font-weight:400;letter-spacing:0;color:var(--text)}
.menu .o{height:36px;border-radius:4px;display:flex;align-items:center;gap:12px;padding:0 12px;position:relative;white-space:nowrap}
.menu .o b{width:20px;text-align:center;font-size:16px}
.menu .o.on{background:rgba(0,0,0,.05)}
.menu .o.on::before{content:"";position:absolute;left:0;top:10px;width:3px;height:16px;border-radius:2px;background:var(--accent)}
.menu .o small{margin-left:auto;color:var(--text3);font-size:12px}
/* corpo */
.list{border-top:1px solid var(--stroke);background:#f3f3f3;padding:14px 20px 16px;display:flex;flex-direction:column;gap:8px}
.sec{display:flex;align-items:center;gap:8px;font-size:12px;font-weight:600;color:var(--text2);margin:8px 0 0}
.sec:first-child{margin-top:0}.sec .i{font-size:14px}
.row{display:grid;grid-template-columns:20px 1fr 32px 32px;column-gap:12px;background:#fff;border:1px solid #ebebeb;border-radius:6px;padding:12px}
.cb{width:20px;height:20px;border-radius:4px;background:var(--accent);color:#fff;display:grid;place-items:center;margin-top:26px}
.cb .i{font-size:12px}.cb.off{background:#fff;border:1px solid #8a8a8a}
.lb{display:flex;align-items:center;gap:8px;height:20px;margin-bottom:6px;font-size:12px;font-weight:600}
.badge{font-size:11px;font-weight:600;height:18px;padding:0 6px;border-radius:4px;display:inline-flex;align-items:center}
.b-ed{background:#fff4ce;color:#7a5a00}.b-oc{background:#ebebeb;color:#616161}.b-au{background:#e5f1ea;color:var(--accent)}
.tx{background:#fff;border:1px solid #e5e5e5;border-bottom-color:#8a8a8a;border-radius:4px;padding:5px 11px 6px;min-height:32px;font-size:14px;line-height:20px}
.tx.foc{border-bottom:2px solid var(--accent);padding-bottom:5px}
.help{display:flex;gap:6px;margin-top:6px;font-size:12px;line-height:16px;color:var(--text2)}
.help .i{font-size:12px;margin-top:2px;color:var(--text3)}
.row.off .tx{color:#a0a0a0;background:#fafafa;border-bottom-color:#dcdcdc}.row.off .lb{color:#a0a0a0}
.bt{width:32px;height:32px;border-radius:4px;display:grid;place-items:center;background:#fdfdfd;border:1px solid #e5e5e5;border-bottom-color:#c4c4c4;margin-top:26px}
.bt .i{font-size:16px}.bt.acc{background:var(--accent);border-color:#1a6b3d;color:#fff}.bt.sel{background:#e9f3ed;border-color:#9fc9b0;color:var(--accent)}
.slot{width:32px}
.ask{display:flex;gap:8px;margin-top:8px}
.ask .tx{flex:1;display:flex;align-items:center;gap:8px;border-bottom:2px solid var(--accent);padding-bottom:5px}
.ask .tx .i{font-size:14px;color:var(--accent)}
.btn{display:inline-flex;align-items:center;gap:8px;height:32px;padding:0 12px;border-radius:4px;background:#fdfdfd;border:1px solid #e5e5e5;border-bottom-color:#c4c4c4;font-size:14px;white-space:nowrap}
.btn .i{font-size:14px}.btn.acc{background:var(--accent);border-color:#1a6b3d;color:#fff}
/* números */
.calc{display:flex;align-items:center;flex-wrap:wrap;gap:8px}
.num{display:inline-flex;align-items:center;justify-content:flex-end;gap:6px;height:32px;width:116px;background:#fff;border:1px solid #e5e5e5;border-bottom-color:#8a8a8a;border-radius:4px;padding:0 10px;font-variant-numeric:tabular-nums}
.num small{font-size:12px;color:var(--text3)}.num.s{width:64px}.num.foc{border-bottom:2px solid var(--accent)}
.eq{width:16px;text-align:center;color:var(--text2)}
.res{display:inline-flex;align-items:center;gap:8px;height:32px;padding:0 12px;border-radius:4px;background:#eef6f1;border:1px solid #cfe5d7;color:#173f28;font-weight:600;font-variant-numeric:tabular-nums;white-space:nowrap}
.res .i{font-size:14px;color:var(--accent)}
.res.warn{background:#fdf0e7;border-color:#f2c9ac;color:#7a3511}.res.warn .i{color:#c4561c}
.res.v{position:relative;padding-right:10px}.res.v>.i:last-of-type{font-size:10px;margin-left:4px}.res .mb{font-size:10.5px;font-weight:600;height:18px;padding:0 6px;border-radius:4px;background:#fff;border:1px solid #9fc9b0;color:var(--accent);display:inline-flex;align-items:center}
.res.v .menu{color:var(--text);font-weight:400}.res .menu .i{color:var(--text2);font-size:16px}
.sw.dis{background:#c8c8c8}
.cor{width:10px;height:10px;border-radius:50%;display:inline-block}.cor.g{background:#3d9a55}.cor.y{background:#d4a017}.cor.r{background:#d13a3a}
.exp{display:flex;align-items:center;gap:12px;background:#fff;border:1px solid #ebebeb;border-radius:6px;padding:0 12px;height:48px}
.exp .t{font-weight:600;font-size:13px}.exp .s{color:var(--text2);font-size:12px;flex:1;overflow:hidden;white-space:nowrap;text-overflow:ellipsis}
.prev{background:#fff;border:1px solid #ebebeb;border-radius:6px;padding:10px;display:flex;flex-direction:column;gap:8px}
.prev img{width:100%;border-radius:4px;border:1px solid #f0f0f0}
.prev .cap2{display:flex;align-items:center;gap:8px;font-size:12px;color:var(--text2)}
.code{display:inline-flex;align-items:center;justify-content:center;height:32px;width:48px;border-radius:4px;background:#f3f3f3;font-weight:700;font-size:13px}
.nn{display:inline-grid;place-items:center;width:20px;height:20px;border-radius:50%;background:#c42b1c;color:#fff;font-size:11px;font-weight:700}
/* rodapé */
.ft{display:flex;align-items:center;gap:8px;padding:12px 20px;border-top:1px solid var(--stroke);background:#fcfcfc;border-radius:0 0 8px 8px}
.st{display:flex;align-items:center;gap:6px;font-size:12px;color:var(--text2);margin-right:auto}
.st .i{font-size:14px}.st.w .i{color:#9d5d00}.st.g .i{color:var(--accent)}
.pc{background:#fff;border:1px solid #ebebeb;border-radius:6px;padding:14px}.pt{font-size:12px;font-weight:600;color:var(--text2);margin-bottom:10px}.pn{font-size:12px;color:var(--text2);margin-top:10px;line-height:16px}
.gl{display:grid;grid-template-columns:1fr 1fr;gap:8px 12px}.gi{display:flex;align-items:center;gap:10px;font-size:13px}
"""

def i(g, extra=""): return f'<span class="i"{extra}>{G[g]}</span>'

def help_(t): return f'<div class="help">{i("info")}<span>{t}</span></div>'

def pill(cls, txt, sm=False, chev=True):
    return f'<span class="pill {cls}{" sm" if sm else ""}"><span class="d"></span>{txt}{i("chev") if chev else ""}</span>'

STATUS = [("ok", "ATENDE"), ("fc", "FALTA COMPROVAR"), ("dv", "INFORMAÇÕES DIVERGENTES"), ("na", "NÃO ATENDE")]

def menu(opts, on=0):
    return '<div class="menu">' + "".join(f'<div class="o{" on" if k == on else ""}">{o}</div>' for k, o in enumerate(opts)) + "</div>"

def dd(txt, cls="", opened=None):
    return f'<span class="dd {cls}{" open" if opened else ""}">{txt}{i("chev")}{opened or ""}</span>'

CMP = [("≥", "no mínimo (maior ou igual)"), ("≤", "no máximo (menor ou igual)"), (">", "maior que"), ("<", "menor que"), ("=", "igual a"), ("—", "sem limite (só informativo)")]
def cmp_menu(on=0): return menu([f"<b>{s}</b>{t}" for s, t in CMP], on)

def header(kick, title):
    return (f'<div class="grip"></div><div class="fh"><div style="flex:1"><div class="kick">{kick}</div><div class="ttl">{title}</div></div>'
            f'<span class="ib">{i("undo")}</span><span class="ib dis">{i("redo")}</span><span class="ib">{i("hist")}</span><span class="ib">{i("close")}</span></div>')

def top(left, toggle="No relatório"):
    return f'<div class="top">{left}<div class="tg">{toggle}<span class="sw"></span></div></div>'

def situacao(cls, txt, dica, label="Situação", opened=False):
    p = f'<span class="pill {cls}" style="position:relative"><span class="d"></span>{txt}{i("chev")}' + (
        menu([pill(c, t, sm=True, chev=False) + ("<small>atual</small>" if c == cls else "") for c, t in STATUS], [c for c, _ in STATUS].index(cls)) if opened else "") + "</span>"
    return f'<div class="fld"><div class="lab">{label}</div><div style="display:flex;gap:12px;align-items:center">{p}<span class="hintl">{dica}</span></div></div>'

def row_text(label, text, ajuda, state="", badge="", ia=None, visible=True):
    lab = label + (f' <span class="badge {badge[0]}">{badge[1]}</span>' if badge else "")
    tx_cls = "tx foc" if state == "edit" else "tx"
    ok_cls = "bt acc" if state == "edit" else "bt"
    ia_cls = "bt sel" if ia else "bt"
    ask = (f'<div class="ask"><div class="tx">{i("ia")}{ia}</div><span class="btn acc">{i("send")}Melhorar</span></div>') if ia else ""
    return (f'<div class="row{"" if visible else " off"}"><div class="cb{"" if visible else " off"}">{i("check") if visible else ""}</div>'
            f'<div><div class="lb">{lab}</div><div class="{tx_cls}">{text}</div>{ask}{help_(ajuda)}</div>'
            f'<div class="{ok_cls}">{i("ok")}</div><div class="{ia_cls}">{i("ia")}</div></div>')

def row_num(label, corpo, ajuda, state="", badge="", last='<div class="slot"></div>', visible=True):
    lab = label + (f' <span class="badge {badge[0]}">{badge[1]}</span>' if badge else "")
    ok_cls = "bt acc" if state == "edit" else "bt"
    return (f'<div class="row"><div class="cb">{i("check")}</div><div><div class="lb">{lab}</div><div class="calc">{corpo}</div>{help_(ajuda)}</div>'
            f'<div class="{ok_cls}">{i("ok")}</div>{last}</div>')

def num(v, u="", cls=""):
    return f'<span class="num {cls}">{v}{f" <small>{u}</small>" if u else ""}</span>'

def res(t, kind="calc"):
    g = {"calc": "calc", "ok": "check", "warn": "warn"}[kind]
    return f'<span class="res{" warn" if kind == "warn" else ""}">{i(g)}{t}</span>'

VER = [("Automático (pelo cálculo)", ""), ("Aceitar mesmo assim", "atende"), ("Marcar como divergente", "diverge"), ("Marcar como não atende", "não atende")]
def ver_menu(on=0):
    gl = ["calc", "check", "warn", "close"]
    return menu([f'{i(gl[k])}{t}' for k, (t, _) in enumerate(VER)], on)
def ver(t, kind="ok", manual=False, opened=None):
    g = {"ok": "check", "warn": "warn"}[kind]
    return (f'<span class="res v{" warn" if kind == "warn" else ""}">{i(g)}{t}' + ('<span class="mb">Manual</span>' if manual else '')
            + i("chev") + (opened or "") + '</span>')

def sec(g, t): return f'<div class="sec">{i(g)}{t}</div>'

def footer(status, kind="w"):
    g = "warn" if kind == "w" else "check"
    return (f'<div class="ft"><span class="st {kind}">{i(g)}{status}</span>'
            f'<span class="btn">{i("restore")}Restaurar original</span><span class="btn acc">Concluir</span></div>')

def section(id_, cap, sub, body):
    return f'<section class="v" id="{id_}"><div class="cap"><b>{cap}</b><span>{sub}</span></div><div class="fw">{body}</div></section>'

V = []

# 1. ITEM
V.append(section("item", "1 · Item da análise", "Itens 01 a 29 da seção Análise", header("ITEM 01 · ANÁLISE", "Dormitórios e banheiros: medidas")
 + top(situacao("ok", "ATENDE", "original: Atende"))
 + '<div class="list">' + sec("text", "Textos do item")
 + row_text("Título", "Dormitórios e banheiros: medidas", "Assunto do item em poucas palavras, sem ponto final. Ex.: “Escada: largura e degraus”.")
 + row_text("Verificação técnica", "Os oito dormitórios têm 4,00 × 3,00 m (12,00 m²) e os quatro banheiros, 2,80 × 1,40 m (3,92 m²). O mínimo é 9,00 m² com 2,50 m de largura para dormitório.",
            "O que foi conferido no projeto: medidas encontradas, mínimo exigido e a conta. Cite os números como estão nas pranchas.", state="edit", badge=("b-ed", "Não validado"))
 + row_text("Providência", "Nenhuma correção nessas medidas. Janelas e acessibilidade são tratadas nos itens 12 e 14.",
            "O que o requerente deve corrigir ou apresentar. Se não houver nada, comece com “Nenhuma correção”.", ia="Deixe mais direto e cite a tabela do art. 127")
 + row_text("Base legal", "Código de Obras (LC nº 70/1990), art. 127, tabela e § 3º.", "Lei, artigo e parágrafo que fundamentam a exigência. Ex.: “Código de Obras (LC nº 70/1990), art. 95”.")
 + row_text("Referência no projeto", "ARQ 01/03, plantas dos dois pavimentos e quadro de esquadrias. Figura 1.",
            "Prancha e vista onde está a informação, e a figura do relatório. Ex.: “ARQ 02/03, corte BB. Figura 4”.", badge=("b-oc", "Oculto"), visible=False)
 + "</div>" + footer("1 edição não validada")))

# 2. ÍNDICE
V.append(section("indice", "2 · Índice urbanístico", "Uma linha da tabela de índices · o cálculo refaz sozinho", header("ÍNDICE 04 · ZONA ZCN-2", "Taxa de permeabilidade (TP)")
 + top(situacao("dv", "INFORMAÇÕES DIVERGENTES", i("calc") + "pelo cálculo: atende o limite"))
 + '<div class="list">' + sec("calc", "Valores")
 + row_num("Cálculo", num("44.474,88", "m²", "foc") + dd("÷", "sym") + num("44.998,00", "m²") + dd("×", "sym") + num("100", "", "s") + '<span class="eq">=</span>' + res("98,84 %"),
           "Digite os números como estão no quadro de áreas e escolha o operador no menu. O resultado e a linha do relatório se refazem sozinhos.", state="edit", badge=("b-ed", "Não validado"))
 + row_num("No projeto", num("98,74", "%") + ver("aceito: difere 0,10 pp", "ok", manual=True)
           + '<span class="tx" style="flex:1 1 100%">Diferença de arredondamento no quadro de áreas; não altera o atendimento.</span>',
           "Valor declarado pelo projeto. Pelo cálculo ele difere; no menu do resultado dá para aceitar mesmo assim, escrevendo o motivo na caixa.")
 + row_num("Limite da zona", dd("≥", "sym") + num("10", "%") + ver("98,84 ≥ 10 · atende"),
           "Escolha a comparação no menu e digite o limite da zona (PDM, Anexo VI). O menu do resultado permite mudar o veredito.")
 + sec("text", "Textos")
 + row_text("Descrição", "Parte do lote que deixa a água infiltrar", "O que o índice mede, em uma linha curta.")
 + row_text("Texto da situação", "Corrigir a taxa e demarcar a área permeável (item 10).", "O que falta ou deve ser corrigido, com o número do item da análise entre parênteses.")
 + "</div>" + footer("Divergência aceita manualmente")))

# 3. AMBIENTE
def esq(code, l, a, area, tipo, desc, foc=False):
    return row_num(f'<span class="code" style="height:20px;width:auto;padding:0 8px;font-size:12px">{code}</span>',
                   num(l, "m", "foc" if foc else "") + '<span class="eq">×</span>' + num(a, "m") + '<span class="eq">=</span>' + res(area) + dd(tipo, "w") + f'<span class="tx" style="flex:1;min-width:160px">{desc}</span>',
                   "Largura × altura do quadro de esquadrias, em metros. Escolha janela ou porta no menu e descreva a abertura.",
                   state="edit" if foc else "", last=f'<div class="bt">{i("delete")}</div>')
V.append(section("ambiente", "3 · Ambiente", "Iluminação e ventilação · a conta refaz a cada número", header("AMBIENTE 01 · ILUMINAÇÃO E VENTILAÇÃO", "Quartos 01 e 02")
 + top(situacao("ok", "ATENDE", i("calc") + "pelo cálculo: atende (sobra 2,68 m²)"))
 + '<div class="list">' + sec("text", "Ambiente")
 + row_text("Nome do ambiente", "Quartos 01 e 02", "Nome dos ambientes como no projeto. Ambientes iguais ficam numa linha só.")
 + row_num("Ambientes iguais e piso", num("8", "", "s") + '<span style="color:var(--text2)">ambientes de</span>' + num("12,00", "m²"), "Quantos ambientes iguais há e a área do piso de um deles, em m².")
 + sec("grid", "Esquadrias (vãos)")
 + esq("J3", "2,00", "1,70", "3,40 m²", "Janela", "correr, quatro folhas + fixo", foc=True)
 + esq("P3", "0,80", "2,10", "1,68 m²", "Porta", "abrir, para a circulação")
 + f'<div><span class="btn">{i("add")}Adicionar esquadria</span></div>'
 + sec("calc", "Mínimo exigido")
 + row_num("Mínimo", num("12,00", "m²") + dd("÷", "sym") + num("5", "", "s") + '<span class="eq">=</span>' + res("2,40 m²"),
           "Área do piso dividida pela fração da tabela (5 para quartos e salas, 8 para banheiros).")
 + row_num("Resultado", res("vão total 5,08 m²") + dd("≥", "sym") + ver("2,40 m² · sobra 2,68"),
           "Soma automática das esquadrias marcadas. Escolha a comparação no menu; o menu do resultado permite aceitar mesmo que não atenda.")
 + row_text("Base do mínimo", "LC 70/1990, art. 127, tabela", "Lei e artigo da fração usada no mínimo.")
 + "</div>" + footer("1 edição não validada")))

# 4. CHAMADA
V.append(section("chamada", "4 · Chamada do diagrama", "Cartões numerados ao lado da planta e da volumetria", header("CHAMADA 5 · DIAGRAMA DOS ÍNDICES", "Coeficiente de aproveitamento")
 + top(situacao("fc", "FALTA COMPROVAR", i("link") + f'segue o Índice 03 <span class="btn" style="margin-left:6px">{i("open")}Abrir índice</span>'))
 + '<div class="list">' + sec("text", "Textos da chamada")
 + row_text("Título", "Coeficiente de aproveitamento", "Nome do índice como na tabela de índices.")
 + row_text("Texto", "0,015 com a área bruta; separar a área computável antes da comparação (item 09).",
            "Resumo do índice em uma linha: o valor encontrado e o que falta, com o item entre parênteses.", badge=("b-au", "Ligado ao Índice 03"))
 + "</div>" + footer("Sem edições pendentes", "g")))

# 5. FIGURA
def nota(n, t, x):
    return (f'<div class="row"><div class="cb">{i("check")}</div><div><div class="lb"><span class="nn">{n}</span>Nota {n}</div>'
            f'<div class="tx">{t}</div>{help_("Título da nota: o elemento e o problema, em uma linha.")}'
            f'<div class="tx" style="margin-top:8px">{x}</div>{help_("Texto da nota: o que corrigir ou apresentar, com o item da análise entre parênteses.")}</div>'
            f'<div class="bt">{i("ok")}</div><div class="bt">{i("ia")}</div></div>')
V.append(section("figura", "5 · Figura do projeto", "Imagens do projeto · título, prancha e notas numeradas", header("FIGURA 1 · IMAGENS DO PROJETO", "Planta do térreo: dormitórios e banheiro")
 + top(f'<div class="fld"><div class="lab">Marcações</div><span class="btn">{i("edit")}Editar marcações na imagem</span></div>')
 + '<div class="list">' + sec("text", "Identificação")
 + row_text("Título", "Planta do térreo: dormitórios e banheiro", "O que a figura mostra, em uma linha.")
 + row_num("Prancha", dd("ARQ 01/03", "w"), "Escolha no menu a prancha de onde a figura foi recortada.")
 + sec("tag", "Notas numeradas")
 + nota(1, "Janela J3: área de vidro, abertura e proteção não informadas.", "Informar no quadro de esquadrias a parte que abre e indicar a proteção da janela (item 12).")
 + nota(2, "Quarto e banheiro: dimensões conferidas.", "(item 01)")
 + "</div>" + footer("Sem edições pendentes", "g")))

# 6. BLOCO
V.append(section("bloco", "6 · Bloco de texto", "Observações, atenção, capa, conclusão, assinatura · sem situação", header("BLOCO · ILUMINAÇÃO E VENTILAÇÃO", "Observações de conferência")
 + top('<div class="fld"><div class="lab">Situação</div><span class="hintl" style="color:var(--text3)">Blocos de texto não têm situação.</span></div>')
 + '<div class="list">' + sec("text", "Textos do bloco")
 + row_text("Abrangência e critério", "Uma linha por tipo de ambiente (unidades iguais agrupadas). Vão de cada esquadria = largura × altura do quadro de esquadrias.",
            "Como a tabela foi montada: o que cada linha representa e como o vão foi calculado.")
 + row_text("Aberturas não computadas", "Nenhuma: todas as janelas e portas dos ambientes entraram na soma.", "Esquadrias que ficaram fora da soma e o motivo. Se nenhuma, escreva “Nenhuma”.")
 + row_text("Atenção", "Teste do plugin: a tabela usa o critério novo (janela + porta). Em reanálise real, o texto do item de iluminação deve ser revisto junto com a tabela.",
            "Alerta que o leitor precisa ver antes de usar a tabela. Deixe desmarcado quando não houver.", badge=("b-oc", "Oculto"), visible=False)
 + row_text("Fonte", "ARQ 01/03 — plantas e quadros; ARQ 02/03 — cortes e fachada.", "Pranchas usadas, no formato “ARQ 01/03 — conteúdo”, separadas por ponto e vírgula.")
 + "</div>" + footer("Sem edições pendentes", "g")))


# 0. PADRÕES
def cel(t, corpo, nota=""):
    return f'<div class="pc"><div class="pt">{t}</div><div class="pb">{corpo}</div>{f"<div class=pn>{nota}</div>" if nota else ""}</div>'
glifos = [("ok","Validar edição"),("ia","Editar com a IA"),("send","Enviar pedido"),("restore","Restaurar original"),("undo","Desfazer"),("redo","Refazer"),
          ("hist","Histórico"),("close","Fechar"),("chev","Abrir menu"),("calc","Valor calculado"),("check","Confere / marcado"),("warn","Alerta"),
          ("info","Como preencher"),("text","Seção de textos"),("grid","Esquadrias"),("tag","Notas da figura"),("add","Adicionar"),("delete","Excluir"),("open","Abrir grupo ligado"),("edit","Editar marcações"),("cal","Escolher data"),("img","Prévia do desenho"),("refresh","Gerar de novo"),("up","Recolher grupo")]
gl = "".join(f'<div class="gi"><span class="bt" style="margin:0">{i(g)}</span><span>{t}</span></div>' for g,t in glifos)
menus_st = '<span class="pill ok" style="position:relative">' + '<span class="d"></span>ATENDE' + i("chev") + menu([pill(c,t,sm=True,chev=False)+("<small>atual</small>" if c=="ok" else "") for c,t in STATUS],0) + '</span>'
V.insert(0, section("padroes", "0 · Padrões da janela", "Valem para todos os grupos", f"""<div style="padding:20px;display:grid;grid-template-columns:1fr 1fr;gap:16px">
{cel("Glifos (Segoe Fluent Icons, 16 px)", f'<div class="gl">{gl}</div>', "Mesmo glifo, mesma função, em todos os grupos.")}
<div style="display:flex;flex-direction:column;gap:16px">
{cel("Botões", f'<div class="calc"><span class="bt" style="margin:0">{i("ok")}</span><span class="bt acc" style="margin:0">{i("ok")}</span><span class="bt sel" style="margin:0">{i("ia")}</span><span class="btn">{i("restore")}Restaurar original</span><span class="btn acc">Concluir</span></div>', "Ícone: 32 × 32 px. Com texto: altura 32 px, glifo 14 px. Verde preenchido = ação pendente ou principal.")}
{cel("Caixas", f'<div class="calc">{num("44.998,00","m²")}{num("100","","s")}<span class="tx" style="flex:1">Texto livre</span></div><div class="calc" style="margin-top:8px">{res("98,84 %")}{ver("atende")}{ver("difere","warn")}</div>', "Altura 32 px. Número à direita, unidade em cinza dentro. Valor calculado: só leitura. Veredito (atende/difere): sempre com menu.")}
{cel("Etiquetas e legendas", f'<div class="calc"><span class="badge b-ed">Não validado</span><span class="badge b-oc">Oculto</span><span class="badge b-au">Ligado ao Índice 03</span></div>{help_("Como preencher: uma frase sob cada caixa, começando pelo que escrever.")}', "Rótulo 12 px semibold acima da caixa; orientação 12 px abaixo.")}
</div>
<div style="grid-column:1/3;display:grid;grid-template-columns:1fr 1fr 1fr;gap:16px;padding-bottom:190px">
{cel("Menu de situação (formato da etiqueta)", menus_st)}
{cel("Menu de comparação", dd("≥","sym",cmp_menu(0)))}
{cel("Menus de operador e de escolha", '<div class="calc">' + dd("÷","sym",menu(["<b>÷</b>dividido por","<b>×</b>vezes","<b>+</b>mais","<b>−</b>menos"],0)) + '<span style="width:70px"></span>' + dd("Janela","w") + '</div>')}
</div>
<div style="grid-column:1/3;display:grid;grid-template-columns:1fr 1fr;gap:16px;padding-bottom:110px">
{cel("Menu do veredito (resultado comparado)", ver("difere 0,10 pp","warn",opened=ver_menu(0)))}
{cel("Veredito mudado à mão", '<div class="calc">' + ver("aceito: difere 0,10 pp","ok",manual=True) + '</div><div class="tx" style="margin-top:8px">Diferença de arredondamento; não altera o atendimento.</div>' + help_("Motivo: obrigatório quando o veredito é mudado à mão. Sai no histórico."), "A etiqueta “Manual” fica até voltar para Automático.")}
</div></div>"""))

# 7. CAPA
def quadro(tit, cor, corn, dest, apoio, edit=False):
    corsel = dd(f'<span class="cor {cor}"></span>{corn}', "w")
    return (f'<div class="row"><div class="cb">{i("check")}</div><div>'
            f'<div class="lb">Quadro · {tit}</div><div class="calc">{corsel}<span class="tx" style="flex:1">{tit}</span></div>'
            + help_("Escolha a cor no menu: verde quando confere, amarelo quando há algo a conferir, vermelho quando há problema. O título fica em maiúsculas.")
            + f'<div class="lb" style="margin-top:10px">Destaque</div><div class="tx{" foc" if edit else ""}">{dest}</div>' + help_("A informação principal do quadro, em uma linha.")
            + f'<div class="lb" style="margin-top:10px">Apoio</div><div class="tx">{apoio}</div>' + help_("Complemento curto: de onde veio a informação e o que falta conferir.")
            + f'</div><div class="bt{" acc" if edit else ""}">{i("ok")}</div><div class="bt">{i("ia")}</div></div>')

def recolhido(tit, cor, txt):
    return f'<div class="exp"><span class="cb" style="margin:0">{i("check")}</span><span class="cor {cor}"></span><span class="t">{tit}</span><span class="s">{txt}</span>{i("down")}</div>'

SEMPRE = '<span style="color:var(--text3)">Sempre no relatório</span><span class="sw dis" style="margin-left:12px"></span>'

def top_fixo(left):
    return f'<div class="top">{left}<div class="tg">{SEMPRE}</div></div>'

V.append(section("capa", "7 · Capa", "Identificação do processo e quadros da capa · sem situação", header("CAPA · PÁGINA 1", "Processo 21536/2026")
 + top_fixo('<div class="fld"><div class="lab">Situação</div><span class="hintl" style="color:var(--text3)">A capa não tem situação.</span></div>')
 + '<div class="list">' + sec("text", "Identificação")
 + row_num("Tipo e data", dd("REANÁLISE", "w") + dd(f'{i("cal")}&nbsp;27/11/2026', "w"), "Escolha no menu se é análise, reanálise ou revisão gráfica, e a data do relatório no calendário.")
 + row_text("Processo", "21536/2026", "Número e ano do processo, no formato 00000/0000.")
 + row_text("Requerente", "ADALTO LUIS MARETO", "Nome completo como no requerimento, em maiúsculas.")
 + row_text("Protocolo", "Data de protocolo a confirmar nos autos", "Data do protocolo do processo. Se não estiver nos autos, deixe o aviso.")
 + sec("grid", "Quadros da capa")
 + quadro("LOCALIZAÇÃO", "g", "Verde", "Rua Antenor Lorenção, lote 18-A, quadra 07", "Bairro Tapera. Matrícula 6.222 e feição 5966.")
 + quadro("AUTORIA INDICADA", "y", "Amarelo", "Autoria indicada pelo registro CAU A154466-7/ES", "O nome aparece repetido no carimbo. Conferir a grafia do autor e o responsável pela execução no registro de responsabilidade.", edit=True)
 + recolhido("CARACTERIZAÇÃO", "g", "Residência unifamiliar · Dois pavimentos desenhados, três suítes e garagem.")
 + recolhido("PARÂMETROS URBANÍSTICOS", "y", "Zona Residencial Especial (ZRE) · Conferir afastamentos, projeções e áreas permeáveis.")
 + sec("warn", "Pontos a confirmar")
 + row_text("Pontos a confirmar", "Contenções, esgotamento sanitário e afastamentos.", "Assuntos que dependem de documento ou visita, separados por vírgula. Deixe desmarcado se não houver.")
 + "</div>" + footer("1 edição não validada")))

# 8. SITUAÇÃO (PLANTA DO TERRENO) — versão simples
def prev(arq, legenda):
    return (f'<div class="prev"><img src="{arq}"><div class="cap2">{i("img")}<span style="flex:1">{legenda}</span>'
            f'<span class="btn">{i("open")}Ampliar</span></div></div>')

def cinza(t):
    return f'<span style="color:var(--text2)">{t}</span>'

def chip(t):
    return f'<span class="btn" style="height:28px;border-radius:14px;font-size:13px">{t}</span>'

def versoes(lista):
    out = ""
    for k, (t, atual) in enumerate(lista):
        out += (f'<span class="btn" style="height:28px;font-size:13px;{"border-color:#9fc9b0;background:#e9f3ed;color:var(--accent)" if atual else ""}">'
                f'{i("check") if atual else i("hist")}{t}</span>')
    return out

def remodelar(pedido, sugestoes, lista, pendente=False):
    return (f'<div class="row"><div class="cb" style="visibility:hidden"></div><div>'
            f'<div class="lb">{i("ia")}&nbsp;Pedido para a IA</div>'
            f'<div class="ask" style="margin-top:0"><div class="tx" style="min-height:56px;align-items:flex-start;padding-top:6px">{pedido}</div>'
            f'<span class="btn acc">{i("ia")}Remodelar</span></div>'
            + help_("Descreva em palavras o desenho que você quer. A IA refaz o formato usando os dados do relatório (índices, cotas e áreas) e mostra a prévia; nada vai para o relatório até você validar.")
            + f'<div class="calc" style="margin-top:10px">{cinza("Sugestões:")}{"".join(chip(s) for s in sugestoes)}</div>'
            + f'<div class="calc" style="margin-top:10px">{cinza("Versões:")}{versoes(lista)}</div>'
            + help_("Cada remodelação vira uma versão. Clique numa versão para ver a prévia; o ✓ valida a versão escolhida.")
            + f'</div><div class="bt{" acc" if pendente else ""}">{i("ok")}</div><div class="slot"></div></div>')

V.append(section("situacao", "8 · Situação do lote", "Diagrama · vista superior · versão simples, remodelada pela IA", header("DIAGRAMA DOS ÍNDICES · VISTA SUPERIOR", "Situação do lote")
 + top('<div class="fld"><div class="lab">Situação</div><span class="hintl" style="color:var(--text3)">O desenho não tem situação; os índices são julgados nas chamadas 1 a 6.</span></div>')
 + '<div class="list">' + prev("planta.png", "Prévia da versão 2 · sem escala · medidas e áreas vêm sozinhas da tabela de índices")
 + sec("ia", "Remodelar com a IA")
 + remodelar("Mostre a área pavimentada frontal separada do acesso de veículos e destaque a faixa de fundos sem cota.",
             ["Destacar afastamentos", "Separar pavimentados", "Simplificar rótulos"],
             [("Versão 1 · original", False), ("Versão 2 · fundos em destaque", True)], pendente=True)
 + sec("text", "Textos do desenho")
 + row_text("Via de acesso", "Rua Antenor Lorenção", "Nome da via, como na matrícula ou no BCI.")
 + row_text("Rótulo da edificação", "Projeção declarada: 244,25 m² · Perímetro da projeção a confirmar", "O que escrever sobre a edificação no desenho, em uma ou duas linhas.")
 + row_text("Afastamentos", "Frente 3,00 m; fundos e laterais a comprovar", "Resumo das distâncias que o desenho mostra. Os valores vêm dos índices.")
 + "</div>" + footer("Versão 2 ainda não validada")))

# 9. VOLUMETRIA — versão simples
V.append(section("volumetria", "9 · Volumetria", "Diagrama · reconstrução da edificação · versão simples, remodelada pela IA", header("DIAGRAMA DOS ÍNDICES · VOLUMETRIA", "Volumetria da edificação")
 + top('<div class="fld"><div class="lab">Situação</div><span class="hintl" style="color:var(--text3)">A altura é julgada na chamada 5 (Pavimentos e altura).</span></div>')
 + '<div class="list">' + prev("volumetria.png", "Prévia · sem escala · níveis e alturas vêm sozinhos da tabela de índices")
 + sec("ia", "Remodelar com a IA")
 + remodelar("Vire o desenho para mostrar a fachada dos fundos e marque a altura total de 10,83 m acima do acesso.",
             ["Mostrar a altura total", "Vista dos fundos", "Destacar o volume técnico"],
             [("Versão 1 · original", True)])
 + sec("text", "Textos do desenho")
 + row_text("Rótulo da esquerda", "Corte A-A · Calçada 0,00 m", "Corte e referência de nível mostrados à esquerda.")
 + row_text("Rótulo da direita", "Corte B-B · 8,62 m desde a garagem", "Corte e altura mostrados à direita.")
 + row_text("Nota do diagrama", "As cotas partem de referências distintas. O corte B-B mede a altura a partir da garagem. Na frente do lote, a calçada está 2,36 m abaixo desse piso.",
            "De onde partem as cotas e o que o desenho não mostra.", badge=("b-au", "Comum às duas vistas"))
 + "</div>" + footer("Sem edições pendentes", "g")))

# 10. LOCALIZAÇÃO (MAPA)
def grupo_fechado(tit, resumo, n):
    return (f'<div class="exp"><span class="cb" style="margin:0">{i("check")}</span><span class="t">{tit}</span>'
            f'<span class="badge b-oc">{n} dados</span><span class="s">{resumo}</span>{i("down")}</div>')

def amostra(tipo):
    est = {"lote": "border:2px solid #c42b1c;background:transparent", "app": "background:repeating-linear-gradient(45deg,#7fb3d5 0 3px,transparent 3px 6px);border:1px solid #7fb3d5",
           "rio": "height:3px;background:#2f6fb5;border-radius:2px;margin-top:6px", "texto": "background:#c9b3e6"}[tipo]
    return f'<span style="display:inline-block;width:22px;height:14px;border-radius:3px;{est}"></span>'

def leg(tipo, texto, visivel=True):
    return (f'<div class="row{"" if visivel else " off"}" style="grid-template-columns:20px 1fr 32px 32px;align-items:center;padding:8px 12px">'
            f'<div class="cb{"" if visivel else " off"}" style="margin:0">{i("check") if visivel else ""}</div>'
            f'<div class="calc">{amostra(tipo)}<span class="tx" style="flex:1">{texto}</span></div>'
            f'<div class="bt" style="margin:0">{i("ok")}</div><div class="bt" style="margin:0">{i("ia")}</div></div>')

STATUS_LOC = '<span class="pill ok"><span class="d"></span>CONFIRMADO' + i("chev") + '</span>'
# 10. LOCALIZAÇÃO (MAPA) — versão simples, tudo vinculado ao QGIS
def marca(t, on=True):
    return (f'<span class="btn" style="height:28px;border-radius:14px;font-size:13px;gap:6px;{"border-color:#9fc9b0;background:#e9f3ed;color:var(--accent)" if on else "color:var(--text3)"}">'
            f'<span class="cb{"" if on else " off"}" style="margin:0;width:16px;height:16px">{i("check") if on else ""}</span>{t}</span>')

QUADRO_MAPA = (
    '<div style="position:relative;border-radius:4px;overflow:hidden;border:1px solid #eee"><img src="mapa.png" style="width:100%;display:block">'
    '<div style="position:absolute;left:10px;top:10px;background:#fff;border:1px solid #AAB7AF;border-radius:7px;padding:7px 10px 8px;font-family:Segoe UI,sans-serif;font-size:11px;line-height:14px;min-width:230px">'
    '<div style="font-weight:700;font-size:12px;color:#344C40;padding-bottom:5px;border-bottom:1px solid #DFE5E0;margin-bottom:5px">LOTE 18A · QUADRA 07</div>'
    '<div style="display:grid;grid-template-columns:auto 1fr;column-gap:10px">'
    '<span style="color:#505F56">Inscrição</span><b style="color:#28382F">01050280146001</b>'
    '<span style="color:#505F56">Endereço</span><b style="color:#28382F">Rua Antenor Lorenção, Chácaras Tapera</b>'
    '<span style="color:#505F56">Área na base</span><b style="color:#28382F">470,57 m²</b>'
    '<span style="color:#505F56">Área declarada</span><b style="color:#28382F">471,00 m²</b>'
    '<span style="color:#505F56">Zoneamento</span><b style="color:#28382F">ZRE</b></div></div></div>')

V.append(section("mapa", "10 · Localização (mapa)", "Versão simples · mapa, quadro e dados vêm do QGIS", header("LOCALIZAÇÃO · BASE MUNICIPAL (QGIS)", "Lote 18-A na base municipal")
 + top(f'<div class="fld"><div class="lab">Situação da identificação</div><div style="display:flex;gap:12px;align-items:center">{STATUS_LOC}<span class="hintl">Confirmado · A confirmar · Divergente</span></div></div>')
 + '<div class="list">'
 + f'<div class="row" style="grid-template-columns:20px 1fr"><div class="cb">{i("check")}</div><div>'
   f'<div class="lb">Mapa no relatório</div>{QUADRO_MAPA}'
   f'<div class="calc" style="margin-top:10px">{dd("Base vetorial (terra)", "w")}<span class="btn">{i("refresh")}Atualizar do QGIS</span><span class="btn">{i("open")}Ampliar</span></div>'
   + help_("Mapa, legenda e quadro do terreno são gerados pelo QGIS. Desmarque para tirar só o mapa. “Atualizar do QGIS” refaz tudo com a base atual.")
   + f'<div class="lb" style="margin-top:12px">Mostrar no quadro do terreno</div><div class="calc">{marca("Inscrição")}{marca("Proprietário", False)}{marca("Endereço")}{marca("Área na base")}{marca("Área declarada")}{marca("Zoneamento")}</div>'
   + help_("Os valores vêm do cadastro; aqui você só escolhe o que aparece no quadro do canto do mapa.")
   + '</div></div>'
 + sec("ia", "Ajustar o mapa com a IA")
 + f'<div class="row" style="grid-template-columns:20px 1fr 32px 32px"><div class="cb" style="visibility:hidden"></div><div>'
   f'<div class="ask" style="margin-top:0"><div class="tx" style="min-height:32px">{i("ia")}Aproxime o lote e mostre os nomes dos vizinhos</div><span class="btn acc">{i("ia")}Ajustar</span></div>'
   + help_("Peça mudanças de enquadramento ou do que aparece (vizinhos, APP, cotas). A IA refaz o mapa pelo QGIS; os dados continuam os da base.")
   + f'</div><div class="bt">{i("ok")}</div><div class="slot"></div></div>'
 + sec("grid", "Dados da base municipal")
 + f'<div class="exp"><span class="cb" style="margin:0">{i("check")}</span><span class="t">13 dados do QGIS</span><span class="badge b-au">Do QGIS</span>'
   f'<span class="s">Inscrição · Lote / quadra · Área · Zona ZRE · AUC Sede · Curso d’água a 41,1 m · BR-262 a 343,2 m…</span>{i("down")}</div>'
 + f'<div class="help" style="margin:0 2px">{i("info")}<span>Somente leitura: abra para conferir ou desmarcar dados que não devem sair na tabela da seção.</span></div>'
 + sec("text", "Texto da seção")
 + row_text("Conclusão da localização", "A matrícula 6.222, o BCI e o projeto identificam o mesmo lote. A testada mede 14,40 m na matrícula e 14,00 m no BCI. A identificação está confirmada.",
            "Se matrícula, BCI e projeto apontam o mesmo lote, e as diferenças de medida encontradas. Subtítulo e fonte saem sozinhos do QGIS.")
 + "</div>" + footer("Sem edições pendentes", "g")))

html = f'<!doctype html><html lang="pt-BR"><head><meta charset="utf-8"><style>{CSS}</style></head><body>{"".join(V)}</body></html>'
open("var2.html", "w", encoding="utf-8").write(html)
print("ok")
