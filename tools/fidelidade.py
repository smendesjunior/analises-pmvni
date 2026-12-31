r"""Verificações de fidelidade do Editor de Relatórios PMVNI (modelo oficial rev. 18).

Uso:  python -I tools/fidelidade.py {v2|v4|tudo} [--caso NOME ...]

APOSENTADAS (2026-11-28): v1, v3, v5 e v6 comparavam o editor com o gerador Python do kit (gerar_relatorio.py) e com o
validador de despachos do kit (validate_template_fidelity.py). O kit rev. 18 não tem mais nenhum dos dois (o relatório
editável sai do gerar-rpmvni.mjs do plugin; os despachos são emitidos pelo Editor): não há mais contra o que provar.
Os comandos ainda são aceitos e só explicam isso (código 2). Ver docs/fidelidade.md.

v2    Tela × PDF do editor: cada folha da tela (`Pmvni.Verificador capturas --dpi 150`, plano aplicado como na tela) contra
      a página do PDF do editor (`Pmvni.Verificador pdf`) rasterizada pelo PyMuPDF a 150 dpi; o texto de cada folha
      (`Pmvni.Verificador texto`) contra o texto da área útil da página do PDF; mede (informativo) a diferença por
      ladrilho de 32 × 32 px e o que uma pílula/borda apagada daria. Também confere o perfil do WebView2 (nada do
      relatório gravado). Grava tests/saida/v2.json.
v4    V2 sobre todos os casos (corpus + dados_modelo --instrucoes + casos locais). O caso `estouro` não tem PDF:
      verifica só que a exportação é recusada (código 3, nada gravado). Grava v2.json e v4.json.
tudo  o mesmo que v4.
--manter  não apaga %USERPROFILE%\.pmvni-fid\<run> (investigação; recusado com casos locais).

Critérios (docs/fidelidade.md; mudar só com justificativa registrada lá):
- pixel diferente: |Δ| > 48 em tons de cinza (0–255), imagens a 150 dpi;
- V2: texto idêntico (porta principal) e ≤ 2,0 % de pixels diferentes com 1 px de tolerância de posição (um pixel só
  conta se nenhum pixel da vizinhança 3 × 3 da outra imagem estiver a |Δ| ≤ 48; nos dois sentidos, vale o maior); o estrito (sem tolerância, limite
  inicial 0,5 %) fica só informativo: mede a diferença entre os rasterizadores (Chromium na tela × MuPDF no PDF);
  medida local (informativa, sem limite: ver docs/fidelidade.md): maior % de pixels diferentes num ladrilho de 32 × 32 px;
- Texto: só o visível do PDF (há tinta na caixa do caractere), sem espaços em branco, sem o texto gerado por CSS
  (`content: "…"` do relatorio.css). V2: mesmos caracteres e cada trecho do PDF presente na folha (a ordem de pintura do
  PDF não é a do DOM). Detalhes e medidas em docs/fidelidade.md.

Regras:
- Tudo o que o editor escreve (PDFs, capturas, textos e a pasta de dados do editor,
  PMVNI_DADOS_DIR, com o perfil do WebView2) vai para %USERPROFILE%\.pmvni-fid\<run-id>\: fora do OneDrive (D4: nada
  do processo real numa pasta sincronizada) e fora do AppData/%TEMP% (o Python iniciado daqui roda dentro do pacote
  MSIX do app Claude, que virtualiza o AppData). A pasta é apagada no
  fim. Em tests/saida ficam só os JSON de contagens, hashes, páginas e porcentagens.
- No fim de cada rodada, bin/obj do Verificador e dos projetos que ele compila (Release) são apagados, depois de
  `dotnet build-server shutdown` (regra de limpeza a cada build).
- Casos locais (tests/local.json, ignorado pelo git) são dados reais: o nome nas saídas é só o informado, nada do
  conteúdo é impresso nem gravado; numa diferença só saem páginas, contagens e posições. tests/saida/*.json só levam
  contagens, hashes, páginas e porcentagens.
"""
from __future__ import annotations
import argparse, datetime, hashlib, json, os, re, shutil, stat, subprocess, sys, time, uuid
from pathlib import Path

sys.dont_write_bytecode = True
if hasattr(sys.stdout, 'reconfigure'):
    sys.stdout.reconfigure(encoding='utf-8', errors='replace', line_buffering=True)
RAIZ = Path(__file__).resolve().parent.parent
CORPUS = RAIZ / 'tests' / 'corpus'
SAIDA = RAIZ / 'tests' / 'saida'
LOCAL = RAIZ / 'tests' / 'local.json'
MODELO_OFICIAL = RAIZ / 'src' / 'Pmvni.Composicao' / 'ModeloOficial' / 'rev18'
VERIFICADOR_PROJ = RAIZ / 'src' / 'Pmvni.Verificador' / 'Pmvni.Verificador.csproj'
# Projetos que o build Release do Verificador compila: bin/obj deles são apagados no fim da rodada.
PROJETOS_DO_VERIFICADOR = [RAIZ / 'src' / n for n in ('Pmvni.Verificador', 'Pmvni.Composicao.Web', 'Pmvni.Composicao', 'Pmvni.Revisao')]
# Rascunho de cada rodada: fora do OneDrive e do AppData (ver Regras acima).
RASCUNHO = Path.home() / '.pmvni-fid'

DPI = 150
LIMIAR_PIXEL = 48          # |Δ| em tons de cinza acima do qual o pixel conta como diferente
MAX_V2 = 2.0               # % de pixels diferentes por folha (tela × PDF do editor), COM 1 px de tolerância, nos dois
                           # sentidos (decisões do controlador, 14/11/2026; ver docs/fidelidade.md): guarda grosseira
                           # para o que não é texto; a composição é provada pela identidade do texto por folha
LADO_LADRILHO = 32         # medida local da V2: ladrilhos de 32 × 32 px a 150 dpi (5,4 mm)
MAX_LADRILHO = None        # SEM limite (só informativo): na calibração, nenhum limite separa o ruído de texto (até 19,04 %)
                           # de uma pílula apagada (a partir de 8,2 %); decisão pendente do controlador (docs/fidelidade.md)
MM = 72 / 25.4             # pt por mm
# Faixas da página (mm, pelo centro de cada palavra): cabeçalho acima de 24 mm (a imagem termina em ~22 mm; a área útil
# começa em 28 mm), rodapé abaixo de 283,5 mm (a linha do rodapé fica em ~282,3 mm e o texto dele começa em ~284,6 mm).
FIM_CABECALHO_MM, INICIO_RODAPE_MM = 24.0, 283.5
FIM_AREA_X_MM = 196.1      # borda direita da área útil (14 + 182 mm; o recorte do kit termina em 196,0 mm)
TINTA = 230                # pixel com tinta: cinza < 230 (fundo branco 255)
MAX_FONTE_RODAPE_PT = 7.0  # o rodapé usa 6,2 pt; glifo maior na faixa do rodapé é sangria do conteúdo (contado à parte)
CASO_RECUSA = 'estouro'    # bloco maior que a página: o editor recusa a exportação
APOSENTADAS = ('v1', 'v3', 'v5', 'v6')
MOTIVO_APOSENTADAS = ('{v} aposentada (2026-11-28): o kit rev. 18 não tem mais o gerar_relatorio.py nem o '
                      'validate_template_fidelity.py, contra os quais ela provava o editor. Use v2 ou v4; ver docs/fidelidade.md.')
ROTULOS_PILULA = ('ATENDE', 'NÃOATENDE', 'ACONFIRMAR', 'CONFIRMADO', 'CONTACONFERE', 'DIVERGÊNCIA', 'DIVERGÊNCIAINTERNA',
                  'NÃOCOMPROVADO', 'PENDENTE')


def sha(b: bytes) -> str:
    return hashlib.sha256(b).hexdigest()


def compilar_verificador() -> Path:
    r = subprocess.run(['dotnet', 'build', str(VERIFICADOR_PROJ), '-c', 'Release', '--nologo', '-v', 'q'],
                       capture_output=True, text=True, encoding='utf-8', errors='replace')
    if r.returncode != 0:
        raise SystemExit('Falha ao compilar o Pmvni.Verificador:\n' + r.stdout[-2000:] + r.stderr[-2000:])
    exes = sorted((VERIFICADOR_PROJ.parent / 'bin' / 'Release').rglob('Pmvni.Verificador.exe'), key=lambda p: p.stat().st_mtime, reverse=True)
    if not exes:
        raise SystemExit('Pmvni.Verificador.exe não encontrado após a compilação')
    return exes[0]


def casos(filtro: list[str] | None = None) -> list[dict]:
    """Lista de {nome, dados, instrucoes, local}."""
    lista = [{'nome': p.stem, 'dados': p, 'instrucoes': False, 'local': False} for p in sorted(CORPUS.glob('*.json'))]
    lista.append({'nome': 'dados_modelo', 'dados': MODELO_OFICIAL / 'dados_modelo.json', 'instrucoes': True, 'local': False})
    if LOCAL.is_file():
        for c in json.loads(LOCAL.read_text(encoding='utf-8-sig')).get('casos_locais', []):
            lista.append({'nome': str(c['nome']), 'dados': Path(c['dados']), 'instrucoes': False, 'local': True})
    nomes = set()
    for caso in lista:
        nome = caso['nome']
        if (not nome.strip() or nome != nome.rstrip(' .') or Path(nome).name != nome
                or re.search(r'[<>:"/\\|?*\x00-\x1f]', nome)
                or (os.path.isreserved(nome) if hasattr(os.path, 'isreserved') else Path(nome).is_reserved())
                or nome.casefold() in nomes or nome.casefold() == 'dados'):
            raise SystemExit(f'Nome de caso inválido ou repetido: {nome!r}')
        nomes.add(nome.casefold())
    if filtro:
        desconhecidos = set(filtro) - {c['nome'] for c in lista}
        if desconhecidos:
            raise SystemExit('Caso(s) desconhecido(s): ' + ', '.join(sorted(desconhecidos)))
        lista = [c for c in lista if c['nome'] in filtro]
    return lista


def tamanho(pasta: Path) -> int:
    return sum(f.stat().st_size for f in pasta.rglob('*') if f.is_file()) if pasta.exists() else 0


def limpar_build() -> int:
    """bin/obj do Verificador e dos projetos que ele compila; devolve os bytes liberados."""
    subprocess.run(['dotnet', 'build-server', 'shutdown'], capture_output=True, text=True, encoding='utf-8', errors='replace')
    liberado = 0
    for proj in PROJETOS_DO_VERIFICADOR:
        for nome in ('bin', 'obj'):
            alvo = (proj / nome).resolve()
            if not alvo.is_relative_to(RAIZ.resolve()) or not alvo.exists():
                continue
            n = tamanho(alvo)
            apagar(alvo)
            if not alvo.exists():
                liberado += n
    return liberado


def _tirar_somente_leitura(func, caminho, _exc):
    """O OneDrive marca pastas como somente leitura (atributo de pasta fixada): limpa o atributo e tenta de novo."""
    os.chmod(caminho, stat.S_IWRITE | stat.S_IREAD)
    func(caminho)


def apagar(pasta: Path):
    for tentativa in range(20):
        try:
            shutil.rmtree(pasta, onexc=_tirar_somente_leitura)
            return
        except FileNotFoundError:
            return
        except OSError:
            # Reserva: Remove-Item -Force (pastas do OneDrive com ponto de nova análise que o rmtree recusa).
            subprocess.run(['powershell', '-NoProfile', '-Command', 'Remove-Item -LiteralPath $env:PMVNI_APAGAR -Recurse -Force'],
                           capture_output=True, env={**os.environ, 'PMVNI_APAGAR': str(pasta)})
            if not pasta.exists():
                return
            time.sleep(2 if tentativa < 5 else 5)
    print(f'AVISO: não consegui apagar {pasta}; apague manualmente.', file=sys.stderr)


def textos_gerados_por_css() -> list[str]:
    """Textos `content: "…"` não vazios do relatorio.css do modelo (pseudo-elementos): estão no PDF, não no innerText."""
    css = (MODELO_OFICIAL / 'relatorio.css').read_text(encoding='utf-8')
    return [sem_espacos(t) for t in re.findall(r'content:\s*"([^"]+)"', css) if sem_espacos(t)]


def sem_espacos(s: str) -> str:
    return ''.join(s.split())


def primeira_diferenca_texto(a: str, b: str) -> str:
    """Só contagens e a posição (nunca o texto: pode ser de um caso local)."""
    n = min(len(a), len(b))
    pos = next((i for i in range(n) if a[i] != b[i]), n)
    return f'{len(a)} × {len(b)} caracteres, primeira diferença na posição {pos}'


class Execucao:
    """Uma rodada: pasta temporária, Verificador compilado e o que já foi gerado para cada caso (PDF do editor)."""

    def __init__(self):
        self.exe = compilar_verificador()
        self.run = RASCUNHO / ('fid-' + datetime.datetime.now().strftime('%Y%m%d-%H%M%S'))
        self.run.mkdir(parents=True, exist_ok=True)
        # Pasta de dados do editor (perfil do WebView2, sessões) desta rodada, apagada com ela.
        self.dados = self.run / 'dados'
        os.environ['PMVNI_DADOS_DIR'] = str(self.dados)
        self.cache: dict[str, tuple[tuple, tuple[Path | None, int]]] = {}
        self.css_gerado = textos_gerados_por_css()
        self.webview2: str | None = None

    def fechar(self, manter: bool = False):
        if manter:
            print(f'(--manter) temporários mantidos em {self.run}; apague a pasta depois de investigar.')
            return
        apagar(self.run)
        try:
            RASCUNHO.rmdir()
        except OSError:
            pass

    def pasta(self, c: dict) -> Path:
        p = self.run / c['nome']
        p.mkdir(parents=True, exist_ok=True)
        return p

    def _flags(self, c: dict) -> list[str]:
        return ['--rascunho'] + (['--instrucoes'] if c['instrucoes'] else [])

    def verificador(self, c: dict, comando: str, saida: Path, *extra: str) -> subprocess.CompletedProcess:
        return subprocess.run([str(self.exe), comando, str(c['dados']), str(saida), *self._flags(c), *extra],
                              capture_output=True, text=True, encoding='utf-8', errors='replace', timeout=900)

    def falha(self, c: dict, quem: str, r: subprocess.CompletedProcess) -> str:
        return f'{quem} falhou (código {r.returncode})' + ('' if c['local'] else ': ' + (r.stderr or r.stdout)[-600:])

    def pdf_editor(self, c: dict) -> tuple[Path | None, int]:
        """(PDF do editor ou None se recusado, código de saída). Código 3 = exportação recusada (estouro)."""
        chave = c['nome'].casefold()
        origem = c['dados'].resolve()
        identidade = (origem, sha(origem.read_bytes()), c['instrucoes'])
        if chave not in self.cache or self.cache[chave][0] != identidade:
            pdf = self.pasta(c) / 'editor.pdf'
            self.cache.pop(chave, None)
            r = self.verificador(c, 'pdf', pdf)
            if r.returncode == 3:
                self.cache[chave] = (identidade, (None, 3))
            elif r.returncode != 0 or not pdf.is_file():
                raise RuntimeError(self.falha(c, 'Pmvni.Verificador pdf', r))
            else:
                recibo = json.loads(pdf.with_suffix('.recibo-editor.json').read_text(encoding='utf-8'))
                self.webview2 = recibo.get('webview2')
                self.cache[chave] = (identidade, (pdf, 0))
        return self.cache[chave][1]


# ───────────────────────── PDF e imagens (PyMuPDF + numpy) ─────────────────────────
def _fitz():
    import warnings
    with warnings.catch_warnings():
        warnings.simplefilter('ignore')
        import pymupdf
    return pymupdf


def paginas_pdf(pdf: Path) -> int:
    with _fitz().open(pdf) as d:
        return d.page_count


def texto_paginas(pdf: Path, css_gerado: list[str], raster: list) -> list[dict]:
    """Texto VISÍVEL de cada página, sem espaços: {'cabecalho', 'area', 'rodape', 'trechos', 'fora'}.

    Visível = há tinta (pixel < TINTA) dentro da caixa do caractere na página rasterizada (`raster`, a DPI). O PDF do
    kit grava glifos que o próprio Chromium recorta (o recorte da área útil, [14; 196] × [28; 282] mm): o acento de um
    "Á" da página seguinte na margem de baixo, o fim de uma etiqueta "INFORMAÇÕES DIVERGENTES" além da borda direita;
    a extração do PyMuPDF não respeita esse recorte (TEXT_CLIP não o vê), a tinta sim.
    Faixas pelo centro do caractere: cabeçalho (y < FIM_CABECALHO_MM), rodapé (y > INICIO_RODAPE_MM), área (o resto).
    'sangria': caracteres visíveis na faixa do rodapé com fonte maior que MAX_FONTE_RODAPE_PT (conteúdo, não rodapé: o
    Chromium do kit deixa na margem de baixo um fragmento, de ~1 px, do acento do 1º glifo da página seguinte).
    'fora_trechos': [(texto do trecho inteiro, parte além da borda)] dos trechos com caracteres além da borda;
    'fora_txt': essas partes, juntas.
    'fora': caracteres visíveis da faixa da área com o centro à direita de FIM_AREA_X_MM (além da borda direita da área
    útil, onde o kit corta e o editor não; ver docs/fidelidade.md) — ficam fora de 'area' e são contados à parte.
    A área segue a ordem do conteúdo do PDF (ordem de pintura do Chromium); cabeçalho e rodapé, a posição (as caixas
    de margem do kit são pintadas em outra ordem que as do editor). 'trechos': o texto de cada trecho (span) da área.
    Os textos gerados por CSS saem da área e dos trechos."""
    fz = _fitz()
    esc = DPI / 72
    flags = fz.TEXT_PRESERVE_LIGATURES | fz.TEXT_PRESERVE_WHITESPACE | fz.TEXT_MEDIABOX_CLIP
    res = []
    with fz.open(pdf) as d:
        for p, img in zip(d, raster):
            h, w = img.shape

            def visivel(b) -> bool:
                x0, y0 = max(0, int(b[0] * esc)), max(0, int(b[1] * esc))
                x1, y1 = min(w, int(b[2] * esc + 1)), min(h, int(b[3] * esc + 1))
                return x1 > x0 and y1 > y0 and bool((img[y0:y1, x0:x1] < TINTA).any())

            cab, area, rod, todos, sangria, fora_trechos = [], [], [], [], 0, []
            for b in p.get_text('rawdict', flags=flags)['blocks']:
                for l in b.get('lines', []):
                    for sp in l['spans']:
                        t_cab, t_area, t_rod, t_fora = [], [], [], []
                        for ch in sp['chars']:
                            c = ch['c']
                            if not c.strip() or not visivel(ch['bbox']):
                                continue
                            x0, y0, x1, y1 = ch['bbox']
                            xm, ym = (x0 + x1) / 2 / MM, (y0 + y1) / 2 / MM
                            if ym < FIM_CABECALHO_MM:
                                t_cab.append(c)
                            elif ym > INICIO_RODAPE_MM:
                                if sp['size'] > MAX_FONTE_RODAPE_PT:
                                    sangria += 1  # glifo do conteúdo (ex.: título da página seguinte) na margem de baixo
                                else:
                                    t_rod.append(c)
                            elif xm > FIM_AREA_X_MM:
                                t_fora.append(c)
                            else:
                                t_area.append(c)
                        y0, x0 = round(sp['bbox'][1], 1), sp['bbox'][0]
                        if t_cab:
                            cab.append((y0, x0, ''.join(t_cab)))
                        if t_rod:
                            rod.append((y0, x0, ''.join(t_rod)))
                        t = ''.join(t_area)
                        if t:
                            area.append(t)
                        if t or t_fora:
                            todos.append(t + ''.join(t_fora))
                        if t_fora:
                            fora_trechos.append((t + ''.join(t_fora), ''.join(t_fora)))

            def sem_gerado(x: str) -> str:
                for g in css_gerado:
                    x = x.replace(g, '')
                return x

            a, a_toda = sem_gerado(''.join(area)), sem_gerado(''.join(todos))
            res.append({'cabecalho': ''.join(t for *_, t in sorted(cab)), 'area': a, 'area_toda': a_toda,
                        'fora': len(a_toda) - len(a), 'fora_trechos': fora_trechos,
                        'fora_txt': ''.join(f for _, f in fora_trechos), 'rodape': ''.join(t for *_, t in sorted(rod)), 'sangria': sangria,
                        # o gerado por CSS pode vir em trechos separados (o "✎" sai em outra fonte): fora da conferência
                        'trechos': [t for t in todos if not any(t in g for g in css_gerado)]})
    return res


def comparar_texto_tela(tela: str, pagina: dict) -> str | None:
    """V2: texto da folha na tela (innerText, ordem do DOM) × texto da página do PDF (ordem de pintura: o Chromium pinta
    os blocos posicionados, como .card, depois do fluxo normal, logo a ordem difere). Iguais quando (1) os caracteres
    são os mesmos, com as mesmas contagens, e (2) cada trecho do PDF aparece, inteiro, no texto da folha. None = iguais;
    senão o motivo, só com contagens e posições."""
    a, b = sem_espacos(tela), pagina['area_toda']
    if sorted(a) != sorted(b):
        return 'caracteres diferentes: ' + primeira_diferenca_texto(''.join(sorted(a)), ''.join(sorted(b))) + ' (ordenados)'
    fora = [i for i, t in enumerate(pagina['trechos']) if t not in a]
    if fora:
        return f'{len(fora)} de {len(pagina["trechos"])} trechos do PDF não aparecem na folha (1º: trecho {fora[0]}, {len(pagina["trechos"][fora[0]])} caracteres)'
    return None


def raster_pdf(pdf: Path):
    """Páginas do PDF em tons de cinza a DPI (numpy uint8, altura × largura)."""
    import numpy as np
    fz = _fitz()
    out = []
    with fz.open(pdf) as d:
        for p in d:
            pix = p.get_pixmap(dpi=DPI, colorspace=fz.csGRAY, alpha=False)
            out.append(np.frombuffer(pix.samples, dtype=np.uint8).reshape(pix.height, pix.stride)[:, :pix.width].copy())
    return out


def ler_png_cinza(png: Path):
    import numpy as np
    fz = _fitz()
    pix = fz.Pixmap(str(png))
    if pix.alpha:
        pix = fz.Pixmap(pix, 0)
    if pix.n != 1:
        pix = fz.Pixmap(fz.csGRAY, pix)
    return np.frombuffer(pix.samples, dtype=np.uint8).reshape(pix.height, pix.stride)[:, :pix.width].copy()


def diferenca_visual(a, b) -> tuple[float | None, str | None]:
    """% de pixels com |Δ| > LIMIAR_PIXEL. Tamanhos podem diferir em até 1 px (arredondamento de 209,889 mm a 150 dpi):
    compara a parte comum. Mais que isso: None e o motivo."""
    import numpy as np
    (ha, la), (hb, lb) = a.shape, b.shape
    if abs(ha - hb) > 1 or abs(la - lb) > 1:
        return None, f'tamanhos diferentes: {la}×{ha} e {lb}×{hb} px'
    h, l = min(ha, hb), min(la, lb)
    d = np.abs(a[:h, :l].astype(np.int16) - b[:h, :l].astype(np.int16)) > LIMIAR_PIXEL
    return float(d.sum()) * 100.0 / (h * l), None


def _mascara_um_lado(x, y):
    """Pixels de x sem nenhum pixel de y na vizinhança 3 × 3 com |Δ| ≤ LIMIAR_PIXEL (x, y do mesmo tamanho, int16)."""
    import numpy as np
    h, l = x.shape
    yp = np.pad(y, 1, mode='edge')
    melhor = np.full(x.shape, 999, dtype=np.int16)
    for dy in (0, 1, 2):
        for dx in (0, 1, 2):
            melhor = np.minimum(melhor, np.abs(x - yp[dy:dy + h, dx:dx + l]))
    return melhor > LIMIAR_PIXEL


def _tolerante_um_lado(x, y) -> float:
    """% de pixels de x sem nenhum pixel de y na vizinhança 3 × 3 com |Δ| ≤ LIMIAR_PIXEL (x, y do mesmo tamanho)."""
    h, l = x.shape
    return float(_mascara_um_lado(x, y).sum()) * 100.0 / (h * l)


def diferenca_tolerante(a, b) -> float | None:
    """Critério visual da V2, simétrico: o maior entre (% de pixels de `a` sem nenhum pixel de `b` na vizinhança 3 × 3
    com |Δ| ≤ LIMIAR_PIXEL) e o mesmo de `b` contra `a`. Assim pega tanto tinta da tela que falta no PDF quanto tinta do
    PDF que falta na tela. Separa a diferença de rasterização do texto (Chromium na tela × MuPDF no PDF: bordas dos
    glifos, deslocadas em até 1 px) de diferença de composição (algo fora do lugar, a mais ou a menos)."""
    import numpy as np
    (ha, la), (hb, lb) = a.shape, b.shape
    if abs(ha - hb) > 1 or abs(la - lb) > 1:
        return None
    h, l = min(ha, hb), min(la, lb)
    x, y = a[:h, :l].astype(np.int16), b[:h, :l].astype(np.int16)
    return max(_tolerante_um_lado(x, y), _tolerante_um_lado(y, x))


def ladrilho_max(a, b) -> tuple[float, int, int] | None:
    """Guarda local da V2: (maior % de pixels diferentes num ladrilho de LADO_LADRILHO × LADO_LADRILHO px, linha e coluna do
    ladrilho). Diferente = pixel de qualquer das duas máscaras tolerantes (a contra b ou b contra a). O critério de 2 % por
    página dilui uma perda pequena e localizada (uma pílula, um ícone, um trecho de borda); num ladrilho de 5,4 mm ela
    aparece inteira. Ladrilhos da borda direita/de baixo incompletos contam sobre o ladrilho inteiro. None: tamanhos
    incompatíveis (como em diferenca_tolerante)."""
    import numpy as np
    (ha, la), (hb, lb) = a.shape, b.shape
    if abs(ha - hb) > 1 or abs(la - lb) > 1:
        return None
    h, l = min(ha, hb), min(la, lb)
    x, y = a[:h, :l].astype(np.int16), b[:h, :l].astype(np.int16)
    m = _mascara_um_lado(x, y) | _mascara_um_lado(y, x)
    n = LADO_LADRILHO
    H, L = -(-h // n) * n, -(-l // n) * n
    mp = np.zeros((H, L), dtype=np.int32)
    mp[:h, :l] = m
    contas = mp.reshape(H // n, n, L // n, n).sum(axis=(1, 3))
    i = int(contas.argmax())
    return float(contas.flat[i]) * 100.0 / (n * n), i // contas.shape[1], i % contas.shape[1]


# ───────────────────────── V2 ─────────────────────────
def caso_v2(ex: Execucao, c: dict) -> dict:
    nome = c['nome']
    res = {'caso': nome, 'aprovado': False, 'folhas': None, 'paginas_pdf': None, 'recusado': None,
           'texto_divergente': [], 'visual_max_pct': None, 'visual_pct': [], 'visual_reprovadas': [],
           'visual_estrito_max_pct': None, 'visual_estrito_pct': [], 'ladrilho_pct': [], 'ladrilho_max_pct': None,
           'ladrilho_reprovadas': []}
    pdf, codigo = ex.pdf_editor(c)
    if nome == CASO_RECUSA:
        res['recusado'] = codigo == 3 and not (ex.pasta(c) / 'editor.pdf').exists()
        res['aprovado'] = res['recusado']
        print(f'  V2 [{nome}] exportação ' + ('recusada, nada gravado (OK)' if res['aprovado'] else 'NÃO recusada'))
        return res
    if pdf is None:
        print(f'  V2 [{nome}] exportação recusada (estouro) — inesperado')
        res['recusado'] = True
        return res
    tj = ex.pasta(c) / 'texto.json'
    r = ex.verificador(c, 'texto', tj)
    if r.returncode != 0:
        raise RuntimeError(ex.falha(c, 'Pmvni.Verificador texto', r))
    tela = json.loads(tj.read_text(encoding='utf-8'))
    cap = ex.pasta(c) / 'capturas'
    r = ex.verificador(c, 'capturas', cap, '--dpi', str(DPI))
    if r.returncode != 0:
        raise RuntimeError(ex.falha(c, 'Pmvni.Verificador capturas', r))
    pngs = sorted(cap.glob('folha-*.png'))
    rast = raster_pdf(pdf)
    paginas = texto_paginas(pdf, ex.css_gerado, rast)
    res.update(folhas=tela['folhas'], paginas_pdf=len(paginas))
    ok = tela['folhas'] == len(paginas) == len(tela['textos']) == len(pngs)
    if not ok:
        print(f'  V2 [{nome}] contagem: {tela["folhas"]} folhas, {len(tela["textos"])} textos, {len(pngs)} capturas, {len(paginas)} páginas')
    for i, (t, p) in enumerate(zip(tela['textos'], paginas), start=1):
        motivo = comparar_texto_tela(t, p)
        if motivo:
            res['texto_divergente'].append(i)
            print(f'  V2 [{nome}] folha {i}: texto difere (tela × PDF): {motivo}')
    for i, (png, pg) in enumerate(zip(pngs, rast), start=1):
        cap = ler_png_cinza(png)
        estrito, motivo = diferenca_visual(cap, pg)
        tol = diferenca_tolerante(cap, pg)
        if tol is None:
            print(f'  V2 [{nome}] folha {i}: {motivo}')
            res['visual_reprovadas'].append(i)
            res['visual_pct'].append(None)
            res['visual_estrito_pct'].append(None)
            continue
        res['visual_pct'].append(round(tol, 4))
        res['visual_estrito_pct'].append(round(estrito, 4))
        if tol > MAX_V2:
            res['visual_reprovadas'].append(i)
        lad, _, _ = ladrilho_max(cap, pg)
        res['ladrilho_pct'].append(round(lad, 2))
        if MAX_LADRILHO is not None and lad > MAX_LADRILHO:
            res['ladrilho_reprovadas'].append(i)
        if nome == 'curto' and i == 1:
            ex.amostra_ladrilhos = (cap, pg, pdf)
    vals = [v for v in res['visual_pct'] if v is not None]
    res['visual_max_pct'] = max(vals) if vals else None
    estritos = [v for v in res['visual_estrito_pct'] if v is not None]
    res['visual_estrito_max_pct'] = max(estritos) if estritos else None
    res['ladrilho_max_pct'] = max(res['ladrilho_pct']) if res['ladrilho_pct'] else None
    res['aprovado'] = ok and not res['texto_divergente'] and not res['visual_reprovadas'] and not res['ladrilho_reprovadas']
    print(f'  V2 [{nome}] {"OK" if res["aprovado"] else "FALHOU"}: {res["folhas"]} folhas; texto divergente em {res["texto_divergente"] or "nenhuma"};'
          f' visual (1 px de tolerância) máx {res["visual_max_pct"]} % (limite {MAX_V2} %), acima em {res["visual_reprovadas"] or "nenhuma"};'
          f' ladrilho {LADO_LADRILHO} px máx {res["ladrilho_max_pct"]} % (limite {MAX_LADRILHO} %), acima em {res["ladrilho_reprovadas"] or "nenhuma"};'
          f' informativo, estrito: máx {res["visual_estrito_max_pct"]} %')
    return res


def _regioes_de_teste(pdf: Path) -> list[tuple[str, int, int]]:
    """Centros (px a DPI, página 1) de uma pílula de situação e de um trecho de borda/barra colorida (desenho fino)."""
    fz = _fitz()
    esc = DPI / 72
    regioes = []
    with fz.open(pdf) as d:
        p = d[0]
        for b in p.get_text('rawdict')['blocks']:
            for l in b.get('lines', []):
                for sp in l['spans']:
                    t = sem_espacos(''.join(ch['c'] for ch in sp['chars']))
                    if t in ROTULOS_PILULA and not any(r[0] == 'pílula' for r in regioes):
                        x0, y0, x1, y1 = sp['bbox']
                        regioes.append(('pílula', int((x0 + x1) / 2 * esc), int((y0 + y1) / 2 * esc)))
        for dr in p.get_drawings():
            r = dr.get('rect')
            if r is None or dr.get('fill') is None:
                continue
            w, h = (r.x1 - r.x0) / MM, (r.y1 - r.y0) / MM
            fill = dr['fill']
            cinza = 255 * (0.299 * fill[0] + 0.587 * fill[1] + 0.114 * fill[2])
            if cinza < 200 and w <= 2 and h >= 6 and FIM_CABECALHO_MM < r.y0 / MM < INICIO_RODAPE_MM:
                regioes.append(('borda', int((r.x0 + r.x1) / 2 * esc), int((r.y0 + r.y1) / 2 * esc)))
                break
    return regioes


def autoteste_ladrilhos(ex: Execucao) -> dict:
    """Medida (informativa enquanto MAX_LADRILHO for None): na folha 1 do `curto`, apaga (branco) 40 × 20 px do raster do
    PDF sobre uma pílula de situação e sobre um trecho de borda colorida e registra o ladrilho e a página resultantes.
    Com um limite definido, as duas perdas têm de ser pegas e a original tem de passar."""
    res = {'aprovado': False, 'informativo': MAX_LADRILHO is None, 'original_pct': None, 'regioes': []}
    if getattr(ex, 'amostra_ladrilhos', None) is None:
        print('  V2 autoteste dos ladrilhos: sem a folha 1 do curto (rode a V2 com o curto)')
        return res
    cap, pg, pdf = ex.amostra_ladrilhos
    res['original_pct'] = round(ladrilho_max(cap, pg)[0], 2)
    ok = MAX_LADRILHO is None or res['original_pct'] <= MAX_LADRILHO
    regioes = _regioes_de_teste(pdf)
    for tipo, cx, cy in regioes:
        alterado = pg.copy()
        alterado[max(0, cy - 10):cy + 10, max(0, cx - 20):cx + 20] = 255
        lad, ty, tx = ladrilho_max(cap, alterado)
        pagina = diferenca_tolerante(cap, alterado)
        pega = MAX_LADRILHO is not None and lad > MAX_LADRILHO
        ok &= pega
        res['regioes'].append({'tipo': tipo, 'ladrilho_pct': round(lad, 2), 'pagina_pct': round(pagina, 4), 'pega': pega})
        print(f'  V2 autoteste dos ladrilhos: {tipo} apagada (40 × 20 px): ladrilho {lad:.2f} % (limite {MAX_LADRILHO} %),'
              f' página {pagina:.4f} % (limite {MAX_V2} %) → ' + ('PEGA' if pega else 'NÃO PEGA'))
    res['aprovado'] = ok and {r['tipo'] for r in res['regioes']} == {'pílula', 'borda'}
    print(f'  V2 autoteste dos ladrilhos: ' + ('INFORMATIVO (sem limite)' if res['informativo'] else 'OK' if res['aprovado'] else 'FALHOU') + f' (original: ladrilho máx {res["original_pct"]} %)')
    return res


def _marcadores(c: dict) -> list[bytes]:
    """Trechos do caso que não podem aparecer no perfil do WebView2: processo e requerente (UTF-8 e UTF-16)."""
    try:
        capa = json.loads(Path(c['dados']).read_text(encoding='utf-8-sig')).get('capa', {})
    except (OSError, ValueError):
        return []
    out = []
    for k in ('processo', 'requerente'):
        v = capa.get(k)
        if isinstance(v, str) and len(v.strip()) >= 6:
            out += [v.encode('utf-8'), v.encode('utf-16-le')]
    return out


def procurar(pasta: Path, marcas: list[bytes]) -> int:
    """Quantos arquivos de `pasta` contêm alguma das marcas (só a contagem: nada do conteúdo sai daqui)."""
    n = 0
    for f in (pasta.rglob('*') if pasta.exists() else []):
        try:
            if f.is_file() and not f.is_symlink():
                b = f.read_bytes()
                n += any(m in b for m in marcas)
        except OSError:
            pass
    return n


def verificar_perfil(ex: Execucao, lista: list[dict]) -> dict:
    """D4: o perfil do WebView2 do editor não guarda conteúdo do relatório. (1) Uma cópia do `curto` com uma marca única
    no processo e no requerente (o processo vai ao <title>, que um perfil comum grava no histórico) passa por pdf, capturas
    e texto numa pasta de dados própria; com os processos encerrados, a marca não pode estar em nenhum arquivo dela.
    (2) Depois de todos os casos, processo e requerente de cada caso não podem estar na pasta de dados da rodada.
    Controle negativo (registrado em docs/fidelidade.md): sem InPrivate, a marca aparece no History do perfil."""
    res = {'aprovado': False, 'marca_arquivos': None, 'arquivos_no_perfil': None, 'casos_arquivos': None}
    pasta = ex.run / 'perfil'
    pasta.mkdir(parents=True, exist_ok=True)
    marca = 'MARCAPERFIL' + uuid.uuid4().hex.upper()
    d = json.loads((CORPUS / 'curto.json').read_text(encoding='utf-8-sig'))
    d['capa']['processo'] = d['capa']['requerente'] = marca
    dados = pasta / 'dados.json'
    dados.write_text(json.dumps(d, ensure_ascii=False), encoding='utf-8')
    c = {'nome': 'perfil', 'dados': dados, 'instrucoes': False, 'local': False}
    perfil = pasta / 'dados-editor'
    anterior = os.environ['PMVNI_DADOS_DIR']
    os.environ['PMVNI_DADOS_DIR'] = str(perfil)
    try:
        for cmd, saida, extra in (('pdf', pasta / 'p.pdf', ()), ('capturas', pasta / 'cap', ('--dpi', '96')), ('texto', pasta / 't.json', ())):
            r = ex.verificador(c, cmd, saida, *extra)
            if r.returncode != 0:
                raise RuntimeError(ex.falha(c, f'Pmvni.Verificador {cmd}', r))
    finally:
        os.environ['PMVNI_DADOS_DIR'] = anterior
    time.sleep(5)  # os processos do WebView2 terminam de gravar e saem depois do Verificador
    res['arquivos_no_perfil'] = sum(1 for f in perfil.rglob('*') if f.is_file())
    res['marca_arquivos'] = procurar(perfil, [marca.encode('utf-8'), marca.encode('utf-16-le')])
    marcas = [m for c in lista for m in _marcadores(c)]
    res['casos_arquivos'] = procurar(ex.dados, marcas) if marcas else 0
    res['aprovado'] = res['arquivos_no_perfil'] > 0 and res['marca_arquivos'] == 0 and res['casos_arquivos'] == 0
    print(f'  PERFIL do WebView2: marca em {res["marca_arquivos"]} de {res["arquivos_no_perfil"]} arquivos; processo/requerente dos'
          f' casos em {res["casos_arquivos"]} arquivos da pasta de dados da rodada → ' + ('OK' if res['aprovado'] else 'FALHOU'))
    return res


VERIFICACOES = {'v2': caso_v2}
VAZIO = {'v2': lambda n: {'caso': n, 'aprovado': False, 'erro': True}}


def aprovado(v: str, r: dict) -> bool:
    return bool(r.get('aprovado'))


def gravar(nome: str, conteudo) -> None:
    SAIDA.mkdir(parents=True, exist_ok=True)
    (SAIDA / nome).write_text(json.dumps(conteudo, ensure_ascii=False, indent=1) + '\n', encoding='utf-8')


def executar(quais: list[str], filtro: list[str] | None, consolidado: bool, manter: bool = False) -> int:
    lista = casos(filtro)
    ex = Execucao()
    resultados: dict[str, list[dict]] = {v: [] for v in quais}
    extras: dict[str, dict] = {}
    liberado = 0
    try:
        for c in lista:
            for v in quais:
                try:
                    resultados[v].append(VERIFICACOES[v](ex, c))
                except Exception as e:  # um caso com problema não esconde os outros
                    print(f'  {v.upper()} [{c["nome"]}] erro: {type(e).__name__}' + ('' if c['local'] else f': {e}'))
                    resultados[v].append(VAZIO[v](c['nome']))
        if 'v2' in quais:
            for nome, f in (('autoteste_ladrilhos', lambda: autoteste_ladrilhos(ex)), ('perfil_webview2', lambda: verificar_perfil(ex, lista))):
                try:
                    extras[nome] = f()
                except Exception as e:
                    print(f'  {nome} erro: {type(e).__name__}: {e}')
                    extras[nome] = {'aprovado': False, 'erro': True}
    finally:
        ex.fechar(manter)
        liberado = limpar_build()
        print(f'Limpeza: bin/obj do Verificador e dependências apagados ({liberado / 2**20:.1f} MB);'
              f' rascunho {"mantido" if manter else "apagado"} ({ex.run})')
    ok = True
    for v in quais:
        conteudo = resultados[v]
        if v == 'v2' and extras:
            conteudo = {'casos': resultados[v], **extras, 'ladrilho': {'lado_px': LADO_LADRILHO, 'max_pct': MAX_LADRILHO}}
        gravar(f'{v}.json', conteudo)
        n = sum(aprovado(v, r) for r in resultados[v])
        ok &= n == len(resultados[v])
        print(f'{v.upper()} ' + ('OK' if n == len(resultados[v]) else 'FALHOU') + f': {n}/{len(resultados[v])} casos aprovados')
    for nome, r in extras.items():
        if r.get('informativo'):
            print(f'{nome}: informativo (sem limite; não reprova)')
            continue
        ok &= bool(r.get('aprovado'))
        print(f'{nome}: ' + ('OK' if r.get('aprovado') else 'FALHOU'))
    if consolidado:
        gravar('v4.json', {
            'gerado_em': datetime.datetime.now().isoformat(timespec='seconds'),
            'versoes': {'webview2_editor': ex.webview2},
            'criterios': {'dpi': DPI, 'limiar_pixel': LIMIAR_PIXEL, 'v2_max_pct_tolerancia_1px': MAX_V2,
                          'v2_ladrilho_px': LADO_LADRILHO, 'v2_ladrilho_max_pct': MAX_LADRILHO},
            'extras': {k: ('informativo' if v.get('informativo') else bool(v.get('aprovado'))) for k, v in extras.items()},
            'casos': [{'caso': c['nome'], **{v: aprovado(v, next(r for r in resultados[v] if r['caso'] == c['nome'])) for v in quais}}
                      for c in lista],
            'aprovado': ok,
        })
        print(('V4 OK' if ok else 'V4 FALHOU') + f' (WebView2 do editor {ex.webview2})')
    return 0 if ok else 1


def main() -> int:
    ap = argparse.ArgumentParser(description='Verificações de fidelidade do Editor de Relatórios PMVNI')
    ap.add_argument('cmd', choices=['v1', 'v2', 'v3', 'v4', 'v5', 'v6', 'tudo'])
    ap.add_argument('--caso', action='append', help='só este caso (pode repetir)')
    ap.add_argument('--manter', action='store_true', help='não apaga %%USERPROFILE%%\\.pmvni-fid\\<run> (investigação; só casos do corpus)')
    a = ap.parse_args()
    if a.manter and any(c['local'] for c in casos(a.caso)):
        raise SystemExit('--manter não vale com casos locais (dados reais): use --caso com casos do corpus.')
    if a.cmd in APOSENTADAS:
        print(MOTIVO_APOSENTADAS.format(v=a.cmd.upper()), file=sys.stderr)
        return 2
    if a.cmd in ('v4', 'tudo'):
        return executar(['v2'], a.caso, consolidado=True, manter=a.manter)
    return executar([a.cmd], a.caso, consolidado=False, manter=a.manter)


if __name__ == '__main__':
    sys.exit(main())
