"""Aplica as sondas apenas a uma cópia descartável da árvore, fora do checkout."""

import argparse
import hashlib
from pathlib import Path
import runpy
import tempfile
import zipfile


def trocar(arquivo, original, novo):
    if not arquivo.resolve(strict=True).is_relative_to(Path(tempfile.gettempdir()).resolve()):
        raise ValueError("A sonda só pode instrumentar uma cópia em TEMP.")
    texto = arquivo.read_text(encoding="utf-8")
    if texto.count(original) != 1:
        raise ValueError(f"Origem inesperada em {arquivo.name}. Use uma cópia nova.")
    arquivo.write_text(texto.replace(original, novo), encoding="utf-8")


def instrumentar(raiz, versao, referencia=None):
    raiz = raiz.resolve(strict=True)
    if not raiz.is_relative_to(Path(tempfile.gettempdir()).resolve()) or (raiz / ".git").exists():
        raise ValueError("Use git archive em subpasta descartável de TEMP, sem .git.")
    app = raiz / "src" / "Pmvni.App"
    if not app.resolve(strict=True).is_relative_to(raiz):
        raise ValueError("Pasta do aplicativo não está isolada.")
    for alvo in ("MainWindow.Autotestes.cs", "MainWindow.Correio.cs", "MainWindow.RoteiroMemoria.cs",
                 "Program.cs", "AtivacaoLaboratorio.cs",
                 "MainWindow.MatrizVisual.cs", "Controles/Movimento.cs", "Correio/PaginaCorreio.LeitorWeb.cs",
                 "Correio/PaginaCorreio.xaml.cs", "Correio/PaginaCorreio.Miniaturas.cs",
                 "Correio/Composicao/Compositor.cs", "NotificacoesWindows.cs"):
        if not (app / alvo).resolve().is_relative_to(app):
            raise ValueError("Arquivo fora da cópia de laboratório.")
    aqui = Path(__file__).resolve().parent
    roteiro = (aqui / "roteiro.cs.txt").read_text(encoding="utf-8")
    # O autoteste rotineiro desativa movimentos para acelerar capturas de
    # controles. Aqui as duas versões respeitam as preferências do Windows.
    trocar(app / "Controles/Movimento.cs",
           "!Autoteste.Ativo && Preferencias.AnimationsEnabled",
           '(!Autoteste.Ativo || Environment.GetEnvironmentVariable("PMVNI_CENARIOS") == "correio-memoria") && Preferencias.AnimationsEnabled')
    avisos = app / "NotificacoesWindows.cs"
    trocar(avisos, "    static AppNotificationManager? gerenciador;",
           """    static AppNotificationManager? gerenciador;
    internal static bool SondaPermitida => Autoteste.Ativo &&
        Environment.GetEnvironmentVariable("PMVNI_CENARIOS") == "correio-memoria" &&
        Environment.GetEnvironmentVariable("PMVNI_LAB_CORREIO") is { Length: > 0 } &&
        File.Exists(Path.Combine(Pmvni.Composicao.Web.PastaDados.Raiz, "marcador-laboratorio")) &&
        Environment.UserName.Equals("WDAGUtilityAccount", StringComparison.OrdinalIgnoreCase);""")
    trocar(avisos, "if (Autoteste.Ativo || argumentos.Captura", "if ((Autoteste.Ativo && !SondaPermitida) || argumentos.Captura")
    if versao == "antes":
        # A adaptação da aplicação anterior fica fora dos fontes do novo Editor.
        if not referencia or hashlib.sha256(referencia.read_bytes()).hexdigest() not in {
                "0b0c02ae19194272a68582b901e1f97ed930cc73f091c6864505e6bdc84a6243",
                "77d8237486fc81376b75c51a10794a87a6675c1413a5a22ce52cee9d37b6f5f2"}:
            raise ValueError("Adaptador de referência 8.7.11 ausente ou diferente do validado.")
        pasta = raiz / "adaptador"
        pasta.mkdir()
        with zipfile.ZipFile(referencia) as pacote:
            pacote.extractall(pasta)
        complemento = runpy.run_path(str(pasta / "adaptador.py"))["instrumentar"](app, trocar)
        roteiro = roteiro.replace("            /*VERIFICAR_CHEGADA*/\n", "")
    else:
        complemento = (aqui / "depois.cs.txt").read_text(encoding="utf-8")
        roteiro = roteiro.replace("/*VERIFICAR_CHEGADA*/",
                                  "if (await VerificarAvisoEnsaioAsync()) return;")
        fim_historico = 'if (AmbienteCaptura) await CapturarEnsaioAsync("conversa");'
        roteiro = roteiro.replace(fim_historico, fim_historico + "\n            await ConferirRespostaEnsaioAsync();")
        roteiro = roteiro.replace("i <= (curto ? 2 : 30)", "i <= (curto ? Math.Max(2, CiclosDiagnostico) : 30)")
        roteiro = roteiro.replace('MedirFase("ciclo", i);',
            'MedirFase("ciclo", i);\n                if (CiclosDiagnostico > 0) InformarRetencao(i);')
        roteiro = roteiro.replace("await Task.Delay(curto ? 3000 : 60_000);",
            "await Task.Delay(curto && CiclosDiagnostico == 0 ? 3000 : 60_000);")
        roteiro = roteiro.replace('MedirFase("lista");',
            """MedirFase("lista");
            if (AmbienteCaptura && Environment.GetEnvironmentVariable("PMVNI_LAB_MATRIZ") == "1")
            {
                try { await ConferirInterfaceEnsaioAsync(controle); }
                catch
                {
                    if (!File.Exists(LabPath("capturar.txt")))
                        await CapturarEnsaioAsync("falha-da-matriz@" + AppWindow.Size.Width + "x" + AppWindow.Size.Height);
                    throw;
                }
                return;
            }""")
        with (app / "MainWindow.MatrizVisual.cs").open("x", encoding="utf-8") as f:
            f.write((aqui / "matriz.cs.txt").read_text(encoding="utf-8"))
        with (app / "AtivacaoLaboratorio.cs").open("x", encoding="utf-8") as f:
            f.write((aqui / "ativacao.cs.txt").read_text(encoding="utf-8"))
        inicio = "    static int Main(string[] args)\n    {"
        trocar(app / "Program.cs", inicio, inicio +
               '\n        if (!AtivacaoLaboratorio.Iniciar(args)) return 83;' +
               '\n        if (args is ["--cliente-aviso"]) return AtivacaoLaboratorio.Entregar();')
        for linha, marcador in (
            ("if (!AppNotificationManager.IsSupported()) return false;", '"suporte", AppNotificationManager.IsSupported()'),
            ("var nativo = AppNotificationManager.Default;", '"obter-gerenciador"'),
            ("gerenciador = nativo;", '"registrado"'),
            ("var origem = atual.GetActivatedEventArgs();", '"obter-ativacao"'),
            ('var dona = AppInstance.FindOrRegisterForKey("PMVNI.Editor.Notificacoes");', '"origem", origem.Kind.ToString()'),
            ("if (dona.IsCurrent)", '"principal", dona.IsCurrent'),
            ("var argumentos = args.Arguments;", '"invocado"'),
            ("dona.UnregisterKey();", '"desregistrar-chave"'),
            ("nativo.Unregister();", '"desregistrar"'),
        ):
            trocar(avisos, linha, "AtivacaoLaboratorio.Evento(" + marcador + ");\n            " + linha)
        for operacao in ("registro das notificações do Windows", "encerramento da ativação de avisos",
                         "encerramento das notificações do Windows", "redirecionamento de aviso"):
            original = 'RegistroErros.Gravar("' + operacao + '", e);'
            trocar(avisos, original, 'AtivacaoLaboratorio.Evento("' + operacao + '", e.HResult); ' + original)
        # Contar a prévia pronta na própria cópia de ensaio, sem reter imagem ou cartão.
        miniaturas = app / "Correio/PaginaCorreio.Miniaturas.cs"
        trocar(miniaturas, "    const int LadoMiniatura = 96;",
               "    internal static int PdfsProntos, ImagensProntas;\n    const int LadoMiniatura = 96;")
        trocar(miniaturas, "            cacheMiniaturas[id] = fonte;",
               """            cacheMiniaturas[id] = fonte;
            if (Pdf(anexo)) Interlocked.Increment(ref PdfsProntos);
            else Interlocked.Increment(ref ImagensProntas);""")
        leitor = app / "Correio/PaginaCorreio.LeitorWeb.cs"
        trocar(leitor, "                var url = e.Request.Uri;",
               """                var url = e.Request.Uri;
                if (!pdf && !url.StartsWith(origem, StringComparison.Ordinal))
                    Interlocked.Increment(ref TentativasWebExternas);""")
        trocar(leitor, "                    tipo = await LeituraFormatada.BaixarImagemAsync(imagem.Remota, tmp, ct);",
               """                {
                    Interlocked.Increment(ref TentativasImagemExterna);
                    tipo = await LeituraFormatada.BaixarImagemAsync(imagem.Remota, tmp, ct);
                }""")
        # A aplicação normal mostra a InfoBar. Um autoteste comum converte a mesma
        # exceção em falha do processo. A matriz volta ao comportamento normal
        # somente durante a falha de leitura provocada pelo servidor de ensaio.
        trocar(app / "Correio/PaginaCorreio.xaml.cs",
               'if (Autoteste.Ativo) throw new InvalidOperationException("Falha durante o ensaio do e-mail.", e);',
               'if (Autoteste.Ativo && !FalhaVisualEsperada) throw new InvalidOperationException("Falha durante o ensaio do e-mail.", e);')
        trocar(app / "Correio/Composicao/Compositor.cs", "    Espaco? linha;",
               "    Espaco? linha;\n    internal SessaoDeEscrita EnsaioEmJanela => "
               "abertos.Values.Single(e => e.Janela != null).Sessao;")
        trocar(app / "Correio/Composicao/Compositor.cs", "            janela.Activate();",
               """            if (NotificacoesWindows.SondaPermitida &&
                Environment.GetEnvironmentVariable("PMVNI_LAB_CAPTURAR") == "0") App.MostrarJanela(janela);
            else janela.Activate();""")
        trocar(avisos, "    static AppNotificationManager? gerenciador;",
               """    static AppNotificationManager? gerenciador;
    internal static uint? IdSonda;
    internal static int AcaoSonda;""")
        trocar(avisos, "            return notificacao.Id;",
               """            if (SondaPermitida && mensagem.Assunto == AssuntoAviso.Correio) IdSonda = notificacao.Id;
            return notificacao.Id;""")
        trocar(avisos, "        var argumentos = args.Arguments;",
               """        var argumentos = args.Arguments;
        if (SondaPermitida && argumentos.TryGetValue("assunto", out var sonda) && sonda == "Correio")
            Interlocked.Increment(ref AcaoSonda);""")
    trocar(app / "MainWindow.Autotestes.cs", 'case "abertura": break;',
           'case "abertura": break;\n                    case "correio-memoria": await RoteiroMemoriaAsync(); break;')
    with (app / "MainWindow.RoteiroMemoria.cs").open("x", encoding="utf-8") as f:
        f.write(roteiro.replace("/*VERSAO*/", complemento))


if __name__ == "__main__":
    cli = argparse.ArgumentParser(description=__doc__)
    cli.add_argument("raiz", type=Path)
    cli.add_argument("versao", choices=("antes", "depois"))
    cli.add_argument("--referencia", type=Path)
    args = cli.parse_args()
    instrumentar(args.raiz, args.versao, args.referencia)
