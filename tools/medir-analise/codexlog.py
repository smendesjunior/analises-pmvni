# Mede as sessões do Codex de uma análise PMVNI (chamadas, tokens de entrada novos e em cache, saída, imagens,
# recortes do preparar-peca, consultas de norma e gravações na matriz), por sessão e no total, para comparar uma
# execução com a linha de base (docs/superpowers/specs/2026-12-07-ocorrencias-frequentes-design.md, seções 2 e 9).
# Uso: python -I tools/medir-analise/codexlog.py <pasta de sessões do dia> [prefixo dos arquivos]
#   pasta: ~/.codex/sessions/AAAA/MM/DD ; prefixo (opcional): "rollout-AAAA-MM-DDT" para filtrar um dia.
# Não grava nada; imprime a tabela e, no fim, o primeiro pedido de cada sessão (para identificar grupo, auditor e gráfico).
import json, os, re, sys, glob, collections

if len(sys.argv) < 2:
    print('Uso: python -I codexlog.py <pasta de sessões do dia> [prefixo dos arquivos]')
    sys.exit(2)
d = sys.argv[1]
prefixo = sys.argv[2] if len(sys.argv) > 2 else 'rollout-'
rows = []
for f in sorted(glob.glob(os.path.join(d, prefixo + '*.jsonl'))):
    model = effort = cwd = None; grupo = None; papel = None
    inp = out = cached = 0; last_tot = None; imgs = 0; calls = 0; prep = 0; prep_png = 0; norma = 0; matriz = 0
    first_prompt = ''
    with open(f, encoding='utf-8', errors='replace') as fh:
        for line in fh:
            try: j = json.loads(line)
            except Exception: continue
            t = j.get('type'); p = j.get('payload', {}) or {}
            pt = p.get('type')
            if t == 'turn_context':
                model = p.get('model') or model; effort = p.get('effort') or effort; cwd = p.get('cwd') or cwd
            if t == 'event_msg' and pt == 'token_count':
                info = p.get('info') or {}
                tu = info.get('total_token_usage') or {}
                if tu: last_tot = tu
                lu = info.get('last_token_usage') or {}
                if lu: calls += 1
            if t == 'response_item':
                if pt == 'message' and p.get('role') == 'user' and not first_prompt:
                    c = p.get('content') or []
                    txt = ' '.join(x.get('text', '') for x in c if isinstance(x, dict))
                    first_prompt = txt[:4000]
                if pt == 'function_call':
                    args = p.get('arguments') or ''
                    if 'preparar-peca' in args: prep += 1
                    if 'preparar-peca' in args and re.search(r'pagina\s+\d+\s+\d+', args): prep_png += 1
                    if 'consultar-norma' in args: norma += 1
                    if 'matriz.mjs' in args: matriz += 1
                if pt == 'function_call_output':
                    o = p.get('output')
                    s = o if isinstance(o, str) else json.dumps(o)
                    imgs += s.count('image/png') + s.count('"input_image"')
                if pt == 'custom_tool_call_output' or pt == 'tool_output':
                    s = json.dumps(p); imgs += s.count('image/png')
    m = re.search(r'[Gg]rupo\s+(\d{1,2})\b', first_prompt)
    if 'auditor' in first_prompt.lower() or 'auditoria-final' in first_prompt.lower(): papel = 'auditor'
    if 'grafica' in first_prompt.lower() or 'gráfic' in first_prompt.lower(): papel = (papel or '') + 'grafico'
    if m: grupo = int(m.group(1))
    lote = re.search(r'[Ll]ote\s+(\d+)', first_prompt)
    tu = last_tot or {}
    rows.append(dict(f=os.path.basename(f)[8:27], size=os.path.getsize(f), model=model, effort=effort, grupo=grupo, papel=papel,
                     lote=lote.group(1) if lote else None, calls=calls, inp=tu.get('input_tokens', 0), cached=tu.get('cached_input_tokens', 0),
                     out=tu.get('output_tokens', 0), reasoning=tu.get('reasoning_output_tokens', 0), imgs=imgs, prep=prep, prep_png=prep_png, norma=norma, matriz=matriz,
                     prompt=first_prompt[:160].replace('\n', ' ')))
print(f"{'sessao':20} {'MB':>5} {'modelo':14} {'esf':6} {'grp':>3} {'papel':8} {'lote':>4} {'calls':>5} {'input':>10} {'cached':>10} {'novo':>9} {'out':>7} {'reason':>7} {'imgs':>4} {'prep':>4} {'png':>4} {'norma':>5} {'matriz':>6}")
tot = collections.Counter()
for r in rows:
    novo = r['inp'] - r['cached']
    print(f"{r['f']:20} {r['size']/1e6:5.1f} {str(r['model']):14} {str(r['effort']):6} {str(r['grupo'] or ''):>3} {str(r['papel'] or ''):8} {str(r['lote'] or ''):>4} {r['calls']:5} {r['inp']:10} {r['cached']:10} {novo:9} {r['out']:7} {r['reasoning']:7} {r['imgs']:4} {r['prep']:4} {r['prep_png']:4} {r['norma']:5} {r['matriz']:6}")
    for k in ('calls', 'inp', 'cached', 'out', 'reasoning', 'imgs', 'prep', 'prep_png', 'norma', 'matriz'): tot[k] += r[k]
    tot['novo'] += novo
print('TOTAL', dict(tot))
print()
for r in rows: print(r['f'], '|', r['prompt'])
