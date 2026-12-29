"""Executa o e-mail no binário único já aprovado por build-release.ps1, com dados de ensaio."""
import argparse
import hashlib
import json
import os
from pathlib import Path
import shutil
import subprocess
import sys
import tempfile
import time

from servidor import gravar_json

# Cada grupo tem um servidor novo. A segunda abertura no mesmo grupo compartilha
# apenas os dados da primeira. A conta só existe enquanto esse servidor estiver ativo.
GRUPOS = {
    "fluxo": (88, ["correio,correio-fluxo", "correio-reinicio"]),
    "interacoes": (10000, ["correio-interacoes", "correio-interacoes-reinicio"]),
    "historico": (10000, ["correio-historico"]),
    "pesquisa": (88, ["correio-pesquisa-em-curso"]),
    "assinatura-lida": (88, ["correio-assinatura-lida"]),
    "unificada": (10000, ["correio-unificada"]),
    "seletor": (10000, ["correio-seletor"]),
    "retomada": (88, ["correio-retomada"]),
    "pendencias": (88, ["correio-pendencias", "correio-pendencias-reinicio"]),
    "documentos": (88, ["correio-documentos"]),
    "visual": (10000, ["correio-visual"]),
}


def resumo(arquivo):
    with arquivo.open("rb") as dados:
        return hashlib.file_digest(dados, "sha256").hexdigest().upper()


def ler(arquivo):
    return json.loads(arquivo.read_text(encoding="utf-8-sig"))


def testar_retomada(processo, exe, dados, controle, contas):
    import psutil

    pronto = dados / "retomada-pronta"
    limite = time.monotonic() + 45
    while not pronto.is_file() or pronto.read_text(encoding="utf-8-sig").strip() != str(processo.pid):
        if processo.poll() is not None or time.monotonic() >= limite:
            raise RuntimeError("O aplicativo não se identificou para o ensaio de retomada.")
        time.sleep(.1)
    filho = psutil.Process(processo.pid)
    if processo.poll() is not None or not exe.samefile(filho.exe()) or filho.ppid() != os.getpid():
        raise RuntimeError("Apenas o processo recém-criado pelo ensaio pode ser pausado.")

    def enviar(ordem):
        if controle.exists():
            raise RuntimeError("Há uma solicitação anterior no servidor.")
        gravar_json(controle, ordem)
        limite = time.monotonic() + 5
        while controle.exists():
            if time.monotonic() >= limite:
                raise RuntimeError("O servidor de laboratório não confirmou a solicitação.")
            time.sleep(.05)

    filho.suspend()
    try:
        enviar({"acao": "cair", "segundos": 2})
        for conta in contas:
            enviar({"acao": "receber", "conta": conta})
        time.sleep(3)
    finally:
        filho.resume()


def executar_grupo(exe, build, raiz, grupo, janela):
    pasta = raiz / grupo
    dados, kit, config = pasta / "dados", pasta / "kit", pasta / "lab.json"
    dados.mkdir(parents=True)
    (dados / "marcador-laboratorio").touch()
    for nome in ("modelos", "plugins", "OneDrive"):
        (kit / nome).mkdir(parents=True)
    ambiente = {k: v for k, v in os.environ.items()
                if not k.upper().startswith(("PMVNI_", "ONEDRIVE")) and not k.upper().endswith("_API_KEY")}
    ambiente.update(PMVNI_DADOS_DIR=str(dados), PMVNI_KIT_RAIZ=str(kit),
                    PMVNI_KIT_PLUGINS=str(kit / "plugins"), PMVNI_KIT_DIR=str(kit / "modelos"),
                    PMVNI_SEM_ATUALIZACAO="1", PMVNI_LAB_CORREIO=str(config),
                    OneDrive=str(kit / "OneDrive"), OneDriveConsumer=str(kit / "OneDrive"),
                    DOTNET_BUNDLE_EXTRACT_BASE_DIR=str(raiz / "extracao"))
    tamanho, testes = GRUPOS[grupo]
    args = [sys.executable, "-B", "-X", "utf8", str(Path(__file__).with_name("servidor.py").absolute()),
            "--arquivo", str(config), "--mensagens", str(tamanho), "--duracao", "960", "--incremental"]
    if grupo in ("visual", "documentos"):
        args.append("--visual")
    if grupo == "pesquisa":
        args.append("--previas")
        if larguras := os.environ.get("PMVNI_LARGURAS_PESQUISA"):
            campos = larguras.split(",")
            if len(campos) > 24 or any(not v.isdecimal() or not 600 <= int(v) <= 7680 for v in campos):
                raise ValueError("Indique até 24 larguras de janela em pixels, separadas por vírgula.")
            ambiente["PMVNI_LARGURAS_PESQUISA"] = larguras
    controle = None
    resultados = []
    servidor = subprocess.Popen(args, env=ambiente, cwd=pasta, startupinfo=janela, stdout=subprocess.DEVNULL)
    try:
        limite = time.monotonic() + 45
        while not config.exists():
            if servidor.poll() is not None or time.monotonic() >= limite:
                raise RuntimeError(f"Falha ao iniciar o servidor local de {grupo}.")
            time.sleep(.1)
        sessao = ler(config)
        caminho = Path(sessao["controle"])
        if (sessao["host"] != "127.0.0.1" or caminho.name != "controle.json"
                or caminho.parent.parent != pasta or not caminho.parent.name.startswith("pmvni-lab-")
                or caminho.parent.is_symlink() or caminho.parent.is_junction()):
            raise RuntimeError("Sessão fora do laboratório.")
        controle = caminho
        if grupo == "visual":
            gravar_json(controle, {"acao": "receber"})
            limite = time.monotonic() + 8
            while controle.exists() and time.monotonic() < limite:
                time.sleep(.1)
            if controle.exists():
                raise RuntimeError("A mensagem de ensaio não foi aceita.")
        for i, cenarios in enumerate(testes):
            registro = pasta / f"autoteste-{i + 1}.json"
            ambiente["PMVNI_CENARIOS"] = cenarios
            print(f"Iniciando {cenarios}", flush=True)
            inicio = time.monotonic()
            with subprocess.Popen([str(exe), "--autoteste", str(registro)], env=ambiente,
                                  cwd=exe.parent, startupinfo=janela) as processo:
                try:
                    if grupo == "retomada":
                        testar_retomada(processo, exe, dados, controle, sessao["contas"])
                    processo.wait(timeout=360)
                finally:
                    if processo.poll() is None:
                        processo.terminate()
            resultado = ler(registro) if registro.is_file() else {}
            if (processo.returncode != 0 or resultado.get("ok") is not True
                    or resultado.get("elevado") is not False or resultado.get("compilacao") != build
                    or resultado.get("cenarios") != cenarios.split(",")):
                raise RuntimeError(f"Confira o resultado de {cenarios} em {pasta}.")
            resultados.append({"cenarios": resultado["cenarios"], "versao": resultado["versao"],
                               "duracao_s": round(time.monotonic() - inicio, 2)})
    finally:
        if servidor.poll() is None:
            try:
                if controle is not None and not controle.exists():
                    gravar_json(controle, {"acao": "parar"})
                servidor.wait(timeout=8)
            except (subprocess.TimeoutExpired, OSError):
                servidor.terminate()
                servidor.wait(timeout=8)
        config.unlink(missing_ok=True)
    if servidor.returncode != 0:
        raise RuntimeError(f"O servidor de {grupo} não encerrou normalmente.")
    if grupo == "pendencias":
        estatisticas = ler(controle.parent / "estatisticas.json")
        if estatisticas.get("submissoes") != 1:
            raise RuntimeError("A recuperação de entrega parcial deve ter uma única submissão SMTP.")
    return resultados


def executar():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("pasta", type=Path, help="Pasta com build-validada.json e o executável de ensaio")
    parser.add_argument("--apenas", choices=GRUPOS)
    opcoes = parser.parse_args()
    if os.name != "nt":
        parser.error("O ensaio exige uma sessão normal do Windows.")
    origem = opcoes.pasta / "Editor de Relatorios PMVNI.exe"
    recibo = ler(opcoes.pasta / "build-validada.json")
    if (recibo.get("Autoteste") is not True or resumo(origem) != recibo["Sha256"].upper()
            or not recibo.get("Compilacao")):
        parser.error("A candidata não corresponde ao recibo da validação.")
    raiz = Path(tempfile.mkdtemp(prefix="pmvni-ensaios-"))
    print(f"Resultados em {raiz}", flush=True)
    exe = raiz / origem.name
    shutil.copyfile(origem, exe)
    if resumo(exe) != recibo["Sha256"].upper():
        raise RuntimeError("A cópia da candidata não confere.")
    janela = subprocess.STARTUPINFO()
    janela.dwFlags |= subprocess.STARTF_USESHOWWINDOW
    janela.wShowWindow = subprocess.SW_HIDE
    relatorio = {"sha256": recibo["Sha256"], "compilacao": recibo["Compilacao"], "grupos": {}}
    for grupo in [opcoes.apenas] if opcoes.apenas else GRUPOS:
        relatorio["grupos"][grupo] = executar_grupo(exe, recibo["Compilacao"], raiz, grupo, janela)
        gravar_json(raiz / "parcial.json", relatorio)
    if resumo(exe) != recibo["Sha256"].upper():
        raise RuntimeError("O executável mudou durante os ensaios.")
    (raiz / "parcial.json").rename(raiz / "aprovado.json")
    print("Ensaios aprovados.", flush=True)


if __name__ == "__main__":
    executar()
