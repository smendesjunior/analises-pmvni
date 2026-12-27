"""Mede somente a árvore iniciada pela sonda em uma sessão offline do Windows Sandbox."""

import argparse
import contextlib
import ctypes as ct
import hashlib
import imaplib
import json
import os
import platform
import re
import shutil
import ssl
import subprocess
import sys
import tempfile
import time
from pathlib import Path

import psutil

from mensagens import CONTAS, GRANDE, SENHA
from servidor import Laboratorio, iniciar, gravar_json


class Contadores(ct.Structure):
    # PROCESS_MEMORY_COUNTERS_EX2, psapi.h. Usar o layout x64 do processo de coleta.
    _fields_ = [("cb", ct.c_uint32), ("PageFaultCount", ct.c_uint32)] + [
        (nome, ct.c_size_t) for nome in (
            "PeakWorkingSetSize", "WorkingSetSize", "QuotaPeakPagedPoolUsage",
            "QuotaPagedPoolUsage", "QuotaPeakNonPagedPoolUsage", "QuotaNonPagedPoolUsage",
            "PagefileUsage", "PeakPagefileUsage", "PrivateUsage", "PrivateWorkingSetSize",
        )] + [("SharedCommitUsage", ct.c_uint64)]


def ler_memoria(pid):
    kernel = ct.WinDLL("kernel32", use_last_error=True)
    abrir, ler, fechar = kernel.OpenProcess, kernel.K32GetProcessMemoryInfo, kernel.CloseHandle
    abrir.argtypes, abrir.restype = [ct.c_uint32, ct.c_int, ct.c_uint32], ct.c_void_p
    ler.argtypes, ler.restype = [ct.c_void_p, ct.POINTER(Contadores), ct.c_uint32], ct.c_int
    fechar.argtypes, fechar.restype = [ct.c_void_p], ct.c_int
    handle = abrir(0x1000, False, pid)
    if not handle:
        raise ct.WinError(ct.get_last_error())
    try:
        info = Contadores()
        info.cb = ct.sizeof(info)
        if not ler(handle, ct.byref(info), info.cb):
            raise ct.WinError(ct.get_last_error())
        if info.PrivateWorkingSetSize > info.WorkingSetSize or not info.PrivateUsage:
            raise OSError("Contadores inválidos")
        return info.PrivateWorkingSetSize, info.PrivateUsage
    finally:
        fechar(handle)


def caminho_relativo(executavel, pasta):
    if executavel.is_relative_to(pasta):
        return str(executavel.relative_to(pasta))
    return "externo/" + executavel.name


def estado_janela(arvore, isolar):
    """Avalia a janela da cópia de teste na Sandbox, sem capturar texto, teclas ou pixels."""
    from ctypes.wintypes import POINT, RECT

    class Entrada(ct.Structure):
        _fields_ = [("tamanho", ct.c_uint32), ("instante", ct.c_uint32)]

    ui = ct.WinDLL("user32")
    ui.GetForegroundWindow.restype = ui.WindowFromPoint.restype = ct.c_void_p
    direita = ui.GetSystemMetrics(76) + ui.GetSystemMetrics(78)
    ultima = Entrada(8)
    estado = {"utc": time.time_ns() // 1_000_000}
    if ui.GetLastInputInfo(ct.byref(ultima)):
        estado["ultimoEventoMs"] = ultima.instante
    janelas = []
    proprios = {p.pid for p, _ in arvore.conhecidos.values() if p.is_running()}
    proprios.add(arvore.raiz.pid)

    def dono(hwnd):
        pid = ct.c_uint32()
        ui.GetWindowThreadProcessId(ct.c_void_p(hwnd), ct.byref(pid))
        return pid.value

    @ct.WINFUNCTYPE(ct.c_int, ct.c_void_p, ct.c_ssize_t)
    def listar(hwnd, _):
        rect = RECT()
        pid = dono(hwnd)
        if (pid in proprios and ui.IsWindowVisible(ct.c_void_p(hwnd)) and
                ui.GetWindowRect(ct.c_void_p(hwnd), ct.byref(rect))):
            area = (rect.right - rect.left) * (rect.bottom - rect.top)
            if isolar and rect.left < direita and area > 100000:
                # Usar a mesma posição do autoteste para o compositor e o leitor.
                # Não minimizar, redimensionar, conceder foco ou alterar outras janelas.
                titulo = ct.create_unicode_buffer(256)
                ui.GetWindowTextW(ct.c_void_p(hwnd), titulo, len(titulo))
                if pid == arvore.raiz.pid or any(t in titulo.value.casefold() for t in
                                               ("escrever", "nova mensagem", "composição", "write:")):
                    ui.SetWindowPos(ct.c_void_p(hwnd), None, direita + 128, 0, 0, 0, 0x15)
                    ui.GetWindowRect(ct.c_void_p(hwnd), ct.byref(rect))
            if pid == arvore.raiz.pid:
                janelas.append((area, hwnd, rect))
        return 1

    ui.EnumWindows(listar, 0)
    estado["visivel"] = bool(janelas)
    if janelas:
        _, handle, r = max(janelas)
        centro = POINT((r.left + r.right) // 2, (r.top + r.bottom) // 2)
        estado.update({"ativa": dono(ui.GetForegroundWindow()) in proprios,
                       "minimizada": bool(ui.IsIconic(ct.c_void_p(handle))),
                       "foraDaTela": r.left >= direita,
                       "centroExposto": (ui.GetSystemMetrics(76) <= centro.x < direita and
                                         ui.GetSystemMetrics(77) <= centro.y < ui.GetSystemMetrics(77) + ui.GetSystemMetrics(79)
                                         and dono(ui.WindowFromPoint(centro)) in proprios)})
    return estado


class Arvore:
    def __init__(self, pid, pasta):
        self.raiz = psutil.Process(pid)
        self.inicio = self.raiz.create_time()
        self.pasta = pasta
        self.conhecidos = {}
        self.anterior = {}

    def amostra(self):
        agora = time.time_ns() // 1_000_000
        dados = {"utc": agora, "processos": [], "incompletos": []}
        fila = [self.raiz, *self.raiz.children(recursive=True)]
        for p in fila:
            try:
                chave = p.pid, p.create_time()
                if chave[1] < self.inicio or not p.is_running():
                    continue
                if chave not in self.conhecidos:
                    exe = Path(p.exe())
                    nome = exe.name.lower()
                    tipo = ("editor" if p == self.raiz else
                            "webview2" if nome == "msedgewebview2.exe" else
                            "thunderbird" if nome == "thunderbird.exe" else "auxiliar")
                    origem = {"pid": p.pid, "pai": p.ppid(), "inicio": chave[1],
                              "executavel": caminho_relativo(exe, self.pasta), "tipo": tipo}
                    self.conhecidos[chave] = p, origem
            except psutil.NoSuchProcess:
                pass
            except psutil.AccessDenied:
                dados["incompletos"].append(p.pid)
        # Mantém o vínculo mesmo depois da saída de um lançador intermediário.
        for chave, (p, origem) in list(self.conhecidos.items()):
            try:
                if not p.is_running():
                    del self.conhecidos[chave]
                    continue
                ram, privada = ler_memoria(p.pid)
                c = p.cpu_times()
                cpu = c.user + c.system
                if p.is_running():
                    dados["processos"].append({**origem, "residente": ram, "privada": privada,
                                                "cpu": cpu, "deltaCpu": max(0, cpu - self.anterior.get(chave, cpu))})
                    self.anterior[chave] = cpu
            except psutil.NoSuchProcess:
                del self.conhecidos[chave]
            except (psutil.AccessDenied, OSError):
                if p.is_running():
                    dados["incompletos"].append(p.pid)
        return dados


def registrar_estado(dados, destino, estatisticas):
    arquivo = dados / "eventos.jsonl"
    # A gravação de um evento pode estar em curso. Ler só linhas terminadas.
    eventos = arquivo.read_bytes().split(b"\n")[:-1] if arquivo.exists() else []
    estado = {"eventos": [json.loads(l) for l in eventos], "servidor": dict(estatisticas)}
    anterior = dados / "PMVNI" / "Correio" / "Perfil" / "pmvni-ui-status.json"
    if anterior.exists():
        with contextlib.suppress(OSError, ValueError):
            info = json.loads(anterior.read_text(encoding="utf-8-sig"))
            estado["anterior"] = {k: info.get(k) for k in ("unread", "count")}
            estado["anterior"]["tela"] = info.get("context", {}).get("kind")
    gravar_json(destino / "estado.json", estado)


def segunda_sessao(config, matriz):
    """Depois de encerrar o aplicativo e as métricas, reler no servidor em modo somente leitura."""
    if config["host"] != "127.0.0.1" or tuple(config["contas"]) != CONTAS:
        raise RuntimeError("A confirmação IMAP exige as contas do laboratório local.")
    tls = ssl.create_default_context(cafile=config["certificado"])
    dados = {}
    for n, endereco in enumerate(CONTAS):
        with imaplib.IMAP4_SSL(config["host"], config["imap"], ssl_context=tls, timeout=12) as c:
            if hashlib.sha256(c.sock.getpeercert(binary_form=True)).hexdigest().upper() != config["sha256"]:
                raise RuntimeError("A impressão digital da sessão de confirmação mudou.")
            c.login(endereco, SENHA)
            conta = dados[endereco.split("@")[0]] = {}
            for pasta, esperado in (("Drafts", 0), ("Sent", 54), ("INBOX", 10001 if not n else 160)):
                tipo, quantidade = c.select(pasta, readonly=True)
                if tipo != "OK" or int(quantidade[0]) != esperado:
                    raise RuntimeError(f"Quantidade inesperada em {pasta} da conta {n + 1}.")
                conta[pasta] = esperado
            uid = 160 if n else 10000
            marca = c.uid("FETCH", str(uid), "(FLAGS)")[1][0]
            if b"keyword-legada" not in marca:
                raise RuntimeError("A palavra-chave desconhecida foi removida.")
            conta["preservouDesconhecida"] = True
            if matriz and not n:
                for alvo in (9999, 10000, 10001):
                    marca = c.uid("FETCH", str(alvo), "(FLAGS)")[1][0]
                    if b"equipeA" not in marca or (b"urgente" in marca) != (alvo != 9999):
                        raise RuntimeError("As etiquetas em lote divergem na segunda sessão IMAP.")
                conta["confirmouLote"] = True
            elif b"equipeA" in marca or b"urgente" in marca:
                raise RuntimeError("Etiqueta inesperada em outra conta ou fora da rodada visual.")
    return dados


def retangulo_compositor(arvore):
    # O compositor é uma janela secundária. O DWM retorna coordenadas físicas
    # mesmo quando o PowerShell está sujeito à virtualização de DPI.
    user32 = ct.WinDLL("user32")
    user32.GetForegroundWindow.restype = ct.c_void_p
    janela = ct.c_void_p(user32.GetForegroundWindow())
    pid = ct.c_uint32()
    user32.GetWindowThreadProcessId(janela, ct.byref(pid))
    proprios = {p.pid for p, _ in arvore.conhecidos.values() if p.is_running()}
    editores = []

    @ct.WINFUNCTYPE(ct.c_int, ct.c_void_p, ct.c_ssize_t)
    def listar(hwnd, _):
        identificador = ct.c_uint32()
        handle = ct.c_void_p(hwnd)
        user32.GetWindowThreadProcessId(handle, ct.byref(identificador))
        if identificador.value in proprios and user32.IsWindowVisible(handle):
            titulo = ct.create_unicode_buffer(256)
            user32.GetWindowTextW(handle, titulo, len(titulo))
            if any(t in titulo.value.casefold() for t in ("escrever", "nova mensagem", "composição", "write:")):
                editores.append(handle)
        return 1

    user32.EnumWindows(listar, 0)
    if len(editores) == 1:
        janela = editores[0]
    elif pid.value not in proprios:
        # O Windows pode não fornecer o HWND ativo no instante de transferência
        # de foco. Na Sandbox exclusiva é seguro incluir as duas janelas.
        return 0, 0, 1920, 1110
    rect = (ct.c_int32 * 4)()
    hr = ct.WinDLL("dwmapi").DwmGetWindowAttribute(janela, 9, ct.byref(rect), ct.sizeof(rect))
    x, y, direita, inferior = rect
    if hr or not (200 < direita - x <= 4096 and 200 < inferior - y <= 4096):
        raise RuntimeError("O DWM não retornou o retângulo do compositor.")
    return x, y, direita - x, inferior - y


def teclar(arvore, pedido):
    """Atalhos fixos, somente na janela da cópia de teste em primeiro plano."""
    if os.environ.get("USERNAME", "").lower() != "wdagutilityaccount" or Path(__file__).parent != Path("C:/Lab"):
        raise RuntimeError("Teclado permitido só no ambiente descartável.")
    user32 = ct.WinDLL("user32", use_last_error=True)
    user32.GetForegroundWindow.restype = ct.c_void_p
    pid = ct.c_uint32()
    comando = pedido.read_text(encoding="utf-8")
    user32.GetWindowThreadProcessId(ct.c_void_p(user32.GetForegroundWindow()), ct.byref(pid))
    if pid.value != arvore.raiz.pid and arvore.raiz.is_running():
        # A captura pode terminar devolvendo o foco ao Explorer do convidado.
        # Somente a janela principal desta execução pode recebê-lo de volta.
        janelas = []

        @ct.WINFUNCTYPE(ct.c_int, ct.c_void_p, ct.c_ssize_t)
        def listar(hwnd, _):
            handle = ct.c_void_p(hwnd)
            dono = ct.c_uint32()
            user32.GetWindowThreadProcessId(handle, ct.byref(dono))
            if dono.value == arvore.raiz.pid and user32.IsWindowVisible(handle):
                rect = (ct.c_int32 * 4)()
                user32.GetWindowRect(handle, ct.byref(rect))
                area = (rect[2] - rect[0]) * (rect[3] - rect[1])
                if area > 100000:
                    janelas.append((area, hwnd))
            return 1

        user32.EnumWindows(listar, 0)
        if janelas:
            principal = ct.c_void_p(max(janelas)[1])
            user32.SetForegroundWindow(principal)
            time.sleep(.25)
            user32.GetWindowThreadProcessId(ct.c_void_p(user32.GetForegroundWindow()), ct.byref(pid))
            if comando == "ativar" and pid.value != arvore.raiz.pid:
                # O foco pode ficar no shell ao conectar sem interação à sessão
                # descartável. Clicar na área neutra da marca do Editor somente
                # depois de confirmar que o ponto está na janela deste PID.
                from ctypes.wintypes import POINT, RECT
                rect = RECT()
                if not user32.GetWindowRect(principal, ct.byref(rect)):
                    raise ct.WinError(ct.get_last_error())
                user32.SetCursorPos(rect.left + 98, rect.top + 20)
                ponto, alvo = POINT(), ct.c_uint32()
                user32.WindowFromPoint.restype = ct.c_void_p
                user32.GetCursorPos(ct.byref(ponto))
                janela = ct.c_void_p(user32.WindowFromPoint(ponto))
                user32.GetWindowThreadProcessId(janela, ct.byref(alvo))
                if alvo.value == arvore.raiz.pid and arvore.raiz.is_running():
                    class Clique(ct.Structure):
                        _fields_ = [("tipo", ct.c_uint64), ("x", ct.c_int32), ("y", ct.c_int32),
                                    ("dados", ct.c_uint32), ("flags", ct.c_uint32), ("tempo", ct.c_uint32),
                                    ("extra", ct.c_uint64)]

                    cliques = (Clique * 2)(Clique(flags=2), Clique(flags=4))
                    if user32.SendInput(2, cliques, ct.sizeof(Clique)) != 2:
                        raise ct.WinError(ct.get_last_error())
                    time.sleep(.3)
                user32.SetCursorPos(2, 2)
                user32.GetWindowThreadProcessId(ct.c_void_p(user32.GetForegroundWindow()), ct.byref(pid))
    if pid.value != arvore.raiz.pid or not arvore.raiz.is_running():
        raise RuntimeError(f"O Editor isolado não está em primeiro plano ({pid.value}, esperado {arvore.raiz.pid}).")
    if comando == "ativar":
        pedido.unlink()
        return
    alvo = re.fullmatch(r"apontar-(\d{1,5})-(\d{1,5})", comando)
    if alvo:
        from ctypes.wintypes import POINT, RECT

        # As coordenadas do roteiro já estão multiplicadas pela escala do XAML.
        # Conservar a origem da área cliente e a escala física no convidado.
        ponto = POINT(*map(int, alvo.groups()))
        user32.SetThreadDpiAwarenessContext.restype = ct.c_void_p
        contexto = user32.SetThreadDpiAwarenessContext(ct.c_void_p(-4))
        if not contexto:
            raise ct.WinError(ct.get_last_error())
        try:
            janela = ct.c_void_p(user32.GetForegroundWindow())
            retangulo = RECT()
            if (not user32.GetClientRect(janela, ct.byref(retangulo)) or
                    not 0 < ponto.x < retangulo.right or not 0 < ponto.y < retangulo.bottom or
                    not user32.ClientToScreen(janela, ct.byref(ponto))):
                raise RuntimeError("Ponto fora do Editor de teste.")
            user32.WindowFromPhysicalPoint.restype = ct.c_void_p
            dono = ct.c_uint32()
            user32.GetWindowThreadProcessId(ct.c_void_p(user32.WindowFromPhysicalPoint(ponto)), ct.byref(dono))
            if dono.value != arvore.raiz.pid or not arvore.raiz.is_running():
                raise RuntimeError("Ponto encoberto por outra janela.")
            class Movimento(ct.Structure):
                _fields_ = [("tipo", ct.c_uint64), ("x", ct.c_int32), ("y", ct.c_int32),
                            ("dados", ct.c_uint32), ("flags", ct.c_uint32), ("tempo", ct.c_uint32),
                            ("extra", ct.c_uint64)]

            largura, altura = user32.GetSystemMetrics(0), user32.GetSystemMetrics(1)
            movimento = Movimento(x=round((ponto.x + .5) * 65536 / largura),
                                  y=round((ponto.y + .5) * 65536 / altura), flags=0x8001)
            if user32.SendInput(1, ct.byref(movimento), ct.sizeof(Movimento)) != 1:
                raise ct.WinError(ct.get_last_error())
            time.sleep(.2)
            real = POINT()
            if not user32.GetPhysicalCursorPos(ct.byref(real)):
                raise ct.WinError(ct.get_last_error())
            with (pedido.parent / "ponteiro.jsonl").open("a", encoding="utf-8") as arquivo:
                arquivo.write(json.dumps({"x": ponto.x, "y": ponto.y, "realX": real.x, "realY": real.y}) + "\n")
            if abs(real.x - ponto.x) > 2 or abs(real.y - ponto.y) > 2:
                raise RuntimeError("Não foi possível posicionar o ponteiro da Sandbox.")
        finally:
            user32.SetThreadDpiAwarenessContext(ct.c_void_p(contexto))
        pedido.unlink()
        return

    class Tecla(ct.Structure):
        # INPUT x64. O membro MOUSEINPUT da união ocupa 32 bytes.
        _fields_ = [("tipo", ct.c_uint32), ("alinhamento", ct.c_uint32),
                    ("virtual", ct.c_uint16), ("scan", ct.c_uint16),
                    ("flags", ct.c_uint32), ("tempo", ct.c_uint32), ("reservado", ct.c_uint32),
                    ("extra", ct.c_uint64), ("restante", ct.c_uint64)]

    atalhos = {"buscar": (0x11, 0x46), "esc": (0x1B,), "fechar": (0x11, 0x57),
               "buscar-k": (0x11, 0x4B), "enter": (0x0D,)}
    teclas = atalhos[comando]
    eventos = [Tecla(tipo=1, virtual=t) for t in teclas] + [
        Tecla(tipo=1, virtual=t, flags=2) for t in reversed(teclas)]
    conjunto = (Tecla * len(eventos))(*eventos)
    if user32.SendInput(len(eventos), conjunto, ct.sizeof(Tecla)) != len(eventos):
        raise ct.WinError(ct.get_last_error())
    pedido.unlink()


@contextlib.contextmanager
def contraste_temporario(ativo):
    if not ativo:
        yield
        return
    if os.environ.get("USERNAME", "").lower() != "wdagutilityaccount" or Path(__file__).parent != Path("C:/Lab"):
        raise RuntimeError("Alto contraste permitido só na Sandbox.")

    class Contraste(ct.Structure):
        _fields_ = [("tamanho", ct.c_uint32), ("flags", ct.c_uint32), ("esquema", ct.c_void_p)]

    spi = ct.WinDLL("user32", use_last_error=True).SystemParametersInfoW
    tamanho = ct.sizeof(Contraste)
    anterior = Contraste(tamanho)
    if not spi(0x42, tamanho, ct.byref(anterior), 0):
        raise ct.WinError(ct.get_last_error())
    novo = Contraste(tamanho, anterior.flags | 1, anterior.esquema)
    try:
        if not spi(0x43, tamanho, ct.byref(novo), 2):
            raise ct.WinError(ct.get_last_error())
        try:
            yield
        finally:
            if not spi(0x43, tamanho, ct.byref(anterior), 2):
                raise ct.WinError(ct.get_last_error())
    finally:
        # HIGHCONTRASTW devolve um nome alocado pelo sistema.
        if anterior.esquema:
            ct.WinDLL("kernel32").LocalFree(ct.c_void_p(anterior.esquema))


def iniciar_capturas(dados):
    # Uma única sessão no desktop descartável evita iniciar o PowerShell de
    # novo a cada foto e não recebe foco entre os atalhos de teclado.
    comando = r"""
        $ErrorActionPreference = 'Stop'
        $pasta = [IO.Path]::GetFullPath($env:PMVNI_LAB_FOTOS)
        $raiz = [IO.Path]::GetFullPath((Join-Path $env:TEMP 'PMVNI-Lab')) + '\'
        if ($env:USERNAME -ne 'WDAGUtilityAccount' -or
            -not $pasta.StartsWith($raiz, [StringComparison]::OrdinalIgnoreCase) -or
            -not (Test-Path -LiteralPath "$pasta\marcador-laboratorio")) { throw 'Exige Windows Sandbox' }
        Add-Type -AssemblyName System.Drawing
        while ($linha = [Console]::ReadLine()) {
            if ($linha -notmatch '^([a-z0-9-]{1,48}),(\d{1,5}),(\d{1,5}),(\d{1,4}),(\d{1,4})$') {throw 'Pedido invalido'}
            $nome = $Matches[1]
            $x, $y, $w, $h = [int[]]($Matches[2],$Matches[3],$Matches[4],$Matches[5])
            $alvo = Join-Path $pasta "captura-$nome.png"
            $imagem = New-Object System.Drawing.Bitmap($w, $h)
            $g = [System.Drawing.Graphics]::FromImage($imagem)
            try {
                $g.CopyFromScreen($x, $y, 0, 0, $imagem.Size)
                $imagem.Save($alvo + '.tmp', [System.Drawing.Imaging.ImageFormat]::Png)
                [IO.File]::Move($alvo + '.tmp', $alvo)
            } finally { $g.Dispose(); $imagem.Dispose() }
        }
    """
    return subprocess.Popen(["powershell.exe", "-WindowStyle", "Hidden", "-NoProfile", "-NonInteractive",
                             "-Command", comando], env={**os.environ, "PMVNI_LAB_FOTOS": str(dados)},
                            stdin=subprocess.PIPE, creationflags=subprocess.CREATE_NO_WINDOW)


def capturar(dados, pedido, arvore, processo):
    tela = re.fullmatch(r"([a-z0-9-]{1,48})(?:@(\d{3,4})x(\d{3,4}))?", pedido.read_text(encoding="utf-8"))
    if not tela:
        raise ValueError("Tela desconhecida")
    nome = tela[1]
    # O HWND do Editor anterior não contém os pixels do Gecko. Registrar a
    # composição real exclusivamente no desktop descartável, fora da coleta.
    largura, altura = int(tela[2] or 1600), int(tela[3] or 940)
    if not (200 <= largura <= 4096 and 200 <= altura <= 4096):
        raise ValueError("Dimensões de captura inesperadas.")
    limites = retangulo_compositor(arvore) if nome == "compositor" else (0, 0, largura, altura)
    arquivo = dados / f"captura-{nome}.png"
    if arquivo.exists():
        raise RuntimeError("Nome de captura repetido.")
    processo.stdin.write((nome + "," + ",".join(map(str, limites)) + "\n").encode("ascii"))
    processo.stdin.flush()
    limite = time.monotonic() + 35
    while not arquivo.is_file():
        if processo.poll() is not None or time.monotonic() > limite:
            raise RuntimeError("A captura do convidado não foi concluída.")
        time.sleep(.05)
    pedido.unlink()
    return dados / f"captura-{nome}.png"


def executar(args):
    if (os.environ.get("USERNAME", "").lower() != "wdagutilityaccount" or ct.sizeof(ct.c_void_p) != 8
            or Path(__file__).parent != Path("C:/Lab")):
        raise RuntimeError("Exige Windows Sandbox x64 em conta descartável.")
    if any(s.isup and "loopback" not in nome.lower() for nome, s in psutil.net_if_stats().items()):
        raise RuntimeError("Desative a rede da Sandbox antes do ensaio.")
    if args.capturar:
        ct.WinDLL("user32").SetCursorPos(2, 2)
    raiz = Path(tempfile.gettempdir()).resolve() / "PMVNI-Lab"
    raiz.mkdir(exist_ok=True)
    dados = Path(tempfile.mkdtemp(prefix="rodada-", dir=raiz))
    (dados / "marcador-laboratorio").touch()
    ativador = None
    if args.acionar_aviso:
        # O observador do shell descartável usa a própria sessão do shell. Ele
        # não controla a janela do Editor e somente reconhece o aviso do ensaio.
        ativador = subprocess.Popen(
            ["powershell.exe", "-NoProfile", "-WindowStyle", "Hidden", "-NonInteractive", "-ExecutionPolicy",
             "Bypass", "-File", "C:/Lab/acionar-aviso.ps1", "-Dados", str(dados)],
            creationflags=subprocess.CREATE_NO_WINDOW)
    integridade = None
    if os.environ.get("PMVNI_LAB_EXIGIR_AVISOS") == "1":
        from usuario_comum import integridade_media
        integridade = integridade_media()
    exe = raiz / (args.versao + ".exe")
    shutil.copyfile(Path("C:/Lab") / exe.name, exe)
    destino = Path("C:/Saida") / args.rodada
    destino.mkdir(exist_ok=False)
    (dados / "amostra-12MiB.bin").write_bytes(bytes(GRANDE))
    gravar_json(dados / "ajustes.json", {
        "iniciar_whatsapp": False, "iniciar_correio": False, "modulo": "Relatorios",
        "abrir_em": "Relatorios", "antecipar_sites": False, "tema": args.tema,
    })
    ambiente = {**os.environ, "PMVNI_DADOS_DIR": str(dados), "PMVNI_KIT_RAIZ": str(raiz / "kit"),
                "PMVNI_LAB_CORREIO": str(dados / "laboratorio.json"), "PMVNI_CENARIOS": "correio-memoria",
                "LOCALAPPDATA": str(dados), "APPDATA": str(dados / "roaming"),
                "OneDrive": str(dados / "OneDrive"), "OneDriveConsumer": str(dados / "OneDrive"),
                "PMVNI_LAB_RAPIDO": "1" if args.rapido else "0",
                "PMVNI_LAB_CAPTURAR": "1" if args.capturar else "0",
                "PMVNI_LAB_AVISOS": "1" if args.avisos else "0",
                "PMVNI_LAB_PREVIA": "1" if args.avisos and args.rodada == "previa" else "0",
                "PMVNI_LAB_ACIONAR_AVISO": "1" if args.acionar_aviso else "0",
                "PMVNI_LAB_CALLBACK": "1" if args.callback else "0",
                "PMVNI_LAB_DIAGNOSTICO": str(args.diagnostico or 0),
                "PMVNI_LAB_MATRIZ": "1" if args.matriz else "0",
                "PMVNI_LAB_CONTRASTE": "1" if args.alto_contraste else "0",
                "WEBVIEW2_BROWSER_EXECUTABLE_FOLDER": str(raiz / "WebView2"),
                "DOTNET_BUNDLE_EXTRACT_BASE_DIR": str(raiz / "extracao" / args.serie)}
    for k in ("APPDATA", "OneDrive", "DOTNET_BUNDLE_EXTRACT_BASE_DIR"):
        Path(ambiente[k]).mkdir(exist_ok=True, parents=True)
    perfil = subprocess.run(["powercfg.exe", "/getactivescheme"], capture_output=True,
                            creationflags=subprocess.CREATE_NO_WINDOW).stdout.decode("cp850", "replace").strip()
    with exe.open("rb") as arquivo:
        hash_exe = hashlib.file_digest(arquivo, "sha256").hexdigest()
    dados_host = {
        "versao": args.versao, "tema": args.tema, "rodada": args.rodada, "rapido": args.rapido,
        "captura": args.capturar, "plataforma": platform.platform(), "nucleos": psutil.cpu_count(),
        "ram": psutil.virtual_memory().total, "energia": perfil, "amostragemMs": 250,
        "exigeAvisos": ambiente.get("PMVNI_LAB_EXIGIR_AVISOS") == "1",
        "integridade": integridade,
        "extracao": "quente" if (Path(ambiente["DOTNET_BUNDLE_EXTRACT_BASE_DIR"]) / args.versao).exists() else "fria",
        "sha256": hash_exe,
    }
    gravar_json(destino / "ambiente.json", dados_host)
    lab = Laboratorio(10000, legado=args.versao == "antes", visual=args.matriz)
    with iniciar(lab, dados) as config, contraste_temporario(args.alto_contraste):
        gravar_json(dados / "laboratorio.json", config)
        controle = Path(config["controle"])
        pedido = dados / "capturar.txt"
        teclas = dados / "teclar.txt"
        if args.versao == "antes":
            from adaptador import preparar_legado
            preparar_legado(ambiente, config)
        resultado = dados / "autoteste.json"
        fim = time.monotonic() + (440 + 5 * args.diagnostico if args.rapido else 1800)
        sinal = raiz / "ativacao.txt"
        if args.acionar_aviso or args.callback:
            with sinal.open("x", encoding="utf-8") as arquivo:
                arquivo.write(str(dados))
        app = subprocess.Popen([str(exe), "--autoteste", str(resultado)], env=ambiente, cwd=raiz,
                               creationflags=subprocess.CREATE_NO_WINDOW)
        fotos = None
        try:
            if args.capturar:
                fotos = iniciar_capturas(dados)
            arvore = Arvore(app.pid, raiz)
            relatar = 0
            with (destino / "amostras.jsonl").open("x", encoding="utf-8") as arq:
                while app.poll() is None and time.monotonic() < fim:
                    proxima = time.monotonic() + .25
                    if controle.is_file():
                        lab.controlar(json.loads(controle.read_text(encoding="utf-8-sig")))
                        controle.unlink()
                    if args.capturar and pedido.is_file():
                        tela = capturar(dados, pedido, arvore, fotos)
                        shutil.copyfile(tela, destino / tela.name)
                    if args.matriz and teclas.is_file():
                        try:
                            teclar(arvore, teclas)
                        finally:
                            posicoes = dados / "ponteiro.jsonl"
                            if posicoes.is_file():
                                shutil.copyfile(posicoes, destino / posicoes.name)
                    try:
                        amostra = arvore.amostra()
                    except psutil.NoSuchProcess:
                        break
                    amostra["servidor"] = dict(lab.estatisticas)
                    arq.write(json.dumps(amostra, separators=(",", ":")) + "\n")
                    if relatar <= time.monotonic():
                        registrar_estado(dados, destino, lab.estatisticas)
                        with (destino / "janela.jsonl").open("a", encoding="utf-8") as janelas:
                            janelas.write(json.dumps(estado_janela(arvore, not args.capturar and not args.avisos)) + "\n")
                        arq.flush()
                        relatar = time.monotonic() + 2
                    time.sleep(max(0, proxima - time.monotonic()))
            if app.poll() is None:
                app.wait(timeout=10)
            registrar_estado(dados, destino, lab.estatisticas)
            if resultado.exists():
                shutil.copyfile(resultado, destino / resultado.name)
            if ativador is not None:
                ativador.wait(timeout=25)
                acao = dados / "acao-windows.json"
                if acao.exists():
                    shutil.copyfile(acao, destino / acao.name)
                if ativador.returncode != 0 or not acao.exists():
                    raise RuntimeError("A ação não foi confirmada pelo shell do convidado.")
            if app.returncode != 0 or not resultado.exists():
                raise RuntimeError(f"Autoteste interrompido, código {app.returncode}.")
            encerramento = time.monotonic() + 15
            while time.monotonic() < encerramento and any(p.is_running() for p, _ in arvore.conhecidos.values()):
                time.sleep(.2)
            estatisticas = dict(lab.estatisticas)
            verificacao = segunda_sessao(config, args.matriz)
            gravar_json(destino / "saida.json", {
                "orfaos": [o for p, o in arvore.conhecidos.values() if p.is_running()],
                "servidor": estatisticas, "segundaSessao": verificacao,
            })
        finally:
            # Em falha/timeout, encerrar só o processo iniciado acima. O
            # coordenador descarta a Sandbox toda e invalida a rodada.
            if app.poll() is None:
                app.kill()
                app.wait(timeout=10)
            if ativador is not None and ativador.poll() is None:
                ativador.kill()
                ativador.wait(timeout=10)
            if args.acionar_aviso or args.callback:
                sinal.unlink(missing_ok=True)
                for registro in dados.glob("ativacao-*.jsonl"):
                    try:
                        shutil.copyfile(registro, destino / registro.name)
                    except PermissionError:
                        # A instância iniciada pelo shell WDAG pode ser elevada.
                        # Preservar a causa da falha sem elevar o próprio coletor.
                        if app.returncode == 0:
                            raise
                        print("Registro da instância elevada indisponível para o coletor.", file=sys.stderr)
            if fotos is not None:
                fotos.stdin.close()
                try:
                    fotos.wait(timeout=5)
                except subprocess.TimeoutExpired:
                    fotos.kill()
                    fotos.wait(timeout=5)


if __name__ == "__main__":
    cli = argparse.ArgumentParser(description=__doc__)
    cli.add_argument("versao", choices=("antes", "depois"))
    cli.add_argument("rodada", type=str)
    cli.add_argument("--serie", default="serie")
    cli.add_argument("--tema", choices=("claro", "escuro"), default="claro")
    cli.add_argument("--rapido", action="store_true")
    cli.add_argument("--capturar", action="store_true")
    cli.add_argument("--avisos", action="store_true")
    cli.add_argument("--acionar-aviso", action="store_true")
    cli.add_argument("--callback", action="store_true")
    cli.add_argument("--diagnostico", type=int, default=0, choices=(0, 60, 120, 180, 240))
    cli.add_argument("--matriz", action="store_true")
    cli.add_argument("--alto-contraste", action="store_true")
    parametros = cli.parse_args()
    if parametros.avisos and (not parametros.rapido or parametros.capturar or parametros.versao != "depois"):
        cli.error("Use --avisos em ensaio rápido separado do novo Editor.")
    if parametros.acionar_aviso and not parametros.avisos:
        cli.error("O acionamento pelo shell exige --avisos em execução separada.")
    if parametros.callback and (parametros.acionar_aviso or not parametros.avisos or
                                os.environ.get("PMVNI_LAB_EXIGIR_AVISOS") != "1"):
        cli.error("O callback COM exige --avisos sem elevação, em execução própria.")
    if parametros.diagnostico and (not parametros.rapido or parametros.capturar or parametros.avisos or
                                  parametros.versao != "depois"):
        cli.error("O teste de retenção usa uma rodada rápida isolada do novo Editor.")
    if parametros.capturar and not parametros.rapido:
        cli.error("Use --capturar em uma rodada rápida, fora das medições de memória.")
    if parametros.matriz and (not parametros.capturar or parametros.versao != "depois"):
        cli.error("A matriz visual exige uma rodada de captura do novo Editor.")
    if parametros.alto_contraste and not parametros.matriz:
        cli.error("O alto contraste só é alterado no ensaio visual isolado.")
    if not all(t.replace("-", "").isalnum() for t in (parametros.rodada, parametros.serie)):
        cli.error("Use apenas letras, números e hífens nos identificadores.")
    executar(parametros)
