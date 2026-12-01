using System.Globalization;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media.Imaging;
using Microsoft.Web.WebView2.Core;
using Pmvni.Agentes;
using Pmvni.Composicao;
using Pmvni.Composicao.Web;
using Pmvni.Composicao.Web.Legislacao;
using Pmvni.Legislacao;
using Pmvni.Revisao;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;

namespace Pmvni.App;

#if !PMVNI_DISTRIBUICAO
/// <summary>Respostas fixas do roteiro: nenhum seletor nem diálogo abre (ninguém está olhando a janela). Confirmar responde
/// <see cref="Confirmar"/>; cada pergunta fica registrada.</summary>
internal sealed class PerguntasFixas : IPerguntas
{
    public Task<string?> PedirTextoAsync(string titulo, string rotulo, string sugestao, string botao = "Criar") => Task.FromResult<string?>(sugestao);

    public bool Confirmar { get; set; } = true;
    public RespostaRecuperacao Recuperacao { get; set; } = RespostaRecuperacao.Descartar;
    public List<string> Feitas { get; } = [];

    /// <summary>O arquivo que o seletor de abrir "escolhe" (null = cancelado); vale uma vez e volta a null.</summary>
    public string? ArquivoParaAbrir { get; set; }
    public Task<string?> AbrirArquivoAsync(string extensao)
    {
        Feitas.Add("abrir " + extensao);
        var escolhido = ArquivoParaAbrir;
        ArquivoParaAbrir = null;
        return Task.FromResult(escolhido);
    }
    /// <summary>As listas que o seletor múltiplo com filtro ("Anexar PDFs…") "escolhe", uma por chamada, na ordem; sem lista = cancelado.</summary>
    public Queue<IReadOnlyList<string>> ListasParaAbrir { get; } = new();
    public Task<IReadOnlyList<string>> AbrirArquivosAsync(string extensao)
    {
        Feitas.Add("abrir vários " + extensao);
        return Task.FromResult(ListasParaAbrir.TryDequeue(out var l) ? l : (IReadOnlyList<string>)[]);
    }
    /// <summary>O caminho que o seletor de salvar "escolhe" (null = cancelado).</summary>
    public string? ArquivoParaSalvar { get; set; }
    public Task<string?> SalvarArquivoAsync(string nomeSugerido, string extensao) { Feitas.Add("salvar " + nomeSugerido); return Task.FromResult(ArquivoParaSalvar); }
    /// <summary>A pasta que o seletor de pastas "escolhe" (null = cancelado).</summary>
    public string? PastaEscolhida { get; set; }
    public Task<string?> EscolherPastaAsync() { Feitas.Add("escolher pasta"); return Task.FromResult(PastaEscolhida); }
    public Task<bool> ConfirmarAsync(string titulo, string texto, string sim, string nao, bool destrutiva = true)
    {
        Feitas.Add("confirmar " + titulo);
        Destrutivas[titulo] = destrutiva;
        Confirmacoes.Add((titulo, texto, sim, nao));
        return Task.FromResult(RespostaPorTitulo.TryGetValue(titulo, out var r) ? r : Confirmar);
    }
    /// <summary>Se a última confirmação de cada título era destrutiva (Enter = "não") ou não (Enter = botão principal).</summary>
    public Dictionary<string, bool> Destrutivas { get; } = new(StringComparer.Ordinal);
    /// <summary>Respostas por título da confirmação (as outras seguem <see cref="Confirmar"/>).</summary>
    public Dictionary<string, bool> RespostaPorTitulo { get; } = new(StringComparer.Ordinal);
    public List<(string Titulo, string Texto, string Sim, string Nao)> Confirmacoes { get; } = [];
    /// <summary>Os arquivos que "Anexar arquivos…" escolhe (null = cancelado).</summary>
    public IReadOnlyList<string>? ArquivosParaAnexar { get; set; }
    public Task<IReadOnlyList<string>?> AbrirArquivosAsync() { Feitas.Add("anexar arquivos"); return Task.FromResult(ArquivosParaAnexar); }
    /// <summary>O que o diálogo "Criar processo" responde (null = cancelado).</summary>
    public DadosNovoProcesso? NovoProcesso { get; set; }
    public Task<DadosNovoProcesso?> PedirNovoProcessoAsync() { Feitas.Add("criar processo"); return Task.FromResult(NovoProcesso); }
    public Task InformarAsync(string titulo, string texto) { Feitas.Add("informar " + titulo); Informados.Add((titulo, texto)); return Task.CompletedTask; }
    public List<(string Titulo, string Texto)> Informados { get; } = [];
    public Task<RespostaRecuperacao> RecuperarAsync(DateTimeOffset ultimo, int comandos) { Feitas.Add($"recuperar {comandos}"); return Task.FromResult(Recuperacao); }
    public RespostaFechar Fechar { get; set; } = RespostaFechar.FecharSemSalvar;
    public Task<RespostaFechar> FecharSemGravarAsync(string motivo, bool conflito)
    {
        Feitas.Add("fechar sem gravar" + (conflito ? " (conflito)" : "") + ": " + motivo);
        Fechamentos.Add(TextosGravacao.FecharSemGravar(motivo, conflito));
        return Task.FromResult(Fechar);
    }
    public List<string> Fechamentos { get; } = [];
    /// <summary>A resposta a "O texto em edição não pôde ser aplicado… Fechar mesmo assim?": true = fechar sem o texto.</summary>
    public bool FecharSemOTexto { get; set; }
    public Task<bool> FecharSemOTextoAsync(string motivo)
    {
        Feitas.Add("fechar com texto recusado: " + motivo);
        Fechamentos.Add(TextosGravacao.FecharSemOTexto(motivo));
        return Task.FromResult(FecharSemOTexto);
    }
    /// <summary>A resposta a "Há edições não validadas" da janela do grupo (padrão: validar tudo).</summary>
    public RespostaFechamento Fechamento { get; set; } = RespostaFechamento.Validar;
    public Task<RespostaFechamento> PerguntarFechamentoAsync(int pendentes)
    {
        Feitas.Add("fechamento " + pendentes);
        return Task.FromResult(Fechamento);
    }
}

/// <summary>Computador sem LibreOffice (passo 38 do roteiro): o despacho sai só em DOCX, com o motivo no recibo.</summary>
internal sealed class ConversorSemLibreOffice : IConversorPdf
{
    public bool Disponivel => false;

    public string? Versao => null;

    public ResultadoConversao Converter(string docx, string pastaTrabalho, CancellationToken ct) => new(null, "SEM_LIBREOFFICE", null);
}

/// <summary>O conversor real, medido (onda 1, item 11): quanto levou cada conversão, na ordem.</summary>
internal sealed class ConversorMedido(IConversorPdf real) : IConversorPdf
{
    public List<long> Milissegundos { get; } = [];

    public bool Disponivel => real.Disponivel;

    public string? Versao => real.Versao;

    public ResultadoConversao Converter(string docx, string pastaTrabalho, CancellationToken ct)
    {
        var relogio = System.Diagnostics.Stopwatch.StartNew();
        try { return real.Converter(docx, pastaTrabalho, ct); }
        finally { lock (Milissegundos) Milissegundos.Add(relogio.ElapsedMilliseconds); }
    }
}

/// <summary>Modo de diagnóstico <c>--roteiro &lt;saida.json&gt;</c>: exercita o shell e o módulo Relatórios pelos mesmos caminhos dos
/// comandos da faixa (importar, rolagem, zoom, navegação, exportação, corpus com estouro, tema escuro, campos em aberto, pacote mudado no
/// disco, faixa por módulo, reabrir o pacote; Tarefa 9: seleção e edição no A4, situação e justificativa, exclusão e marca, desfazer e
/// refazer, salvar/reabrir/exportar, menu de contexto e atalhos, latência; Tarefa 10: salvamento automático, gravação que falha sem
/// perder nada, recuperação depois de uma queda, trava e somente leitura, conflito sem sobrescrever; Tarefa 11: pesquisa no relatório,
/// tema do app, Recentes e Comparar com o original; Tarefa 13: módulos Processos e Despachos sobre uma cópia da árvore fictícia, pasta de processos
/// nos Ajustes, faixa e pesquisa por módulo, pastas intactas; Tarefa 16: Novo despacho de correção e de aprovação, sem LibreOffice e Gerar PDF,
/// nomes sem sobrescrever e bloqueios, sobre outra cópia da árvore fictícia, com o kit real só lido e o LibreOffice real) e grava o resultado em JSON. Tudo o que o roteiro cria (pacotes, PDFs, capturas PNG) fica
/// na pasta do &lt;saida.json&gt; (tests\saida\roteiro). As perguntas têm respostas fixas (<see cref="PerguntasFixas"/>). Cada passo é
/// independente: falha num não impede os seguintes.</summary>
#endif
internal static class Roteiro
{
#if !PMVNI_DISTRIBUICAO
    internal static IReadOnlyList<string> EtapasDaAnaliseDeTeste { get; } =
        ["prepare", "analyze", "technical_audit", "audit", "produce", "final_review"];

    public static int CodigoSaida { get; private set; } = 1;

    static readonly List<string> programasIniciados = [];
    static string pastaDoAgenteFalso = null!;
    static string? sofficeDoRoteiro;
    static IReadOnlyList<string> programasPermitidos = [];

    internal static void TravarProgramas(string resultado)
    {
        var saida = Path.GetDirectoryName(Path.GetDirectoryName(resultado)!)!;
        pastaDoAgenteFalso = Path.Combine(saida, "agente-falso");
        Environment.SetEnvironmentVariable(PastaDados.VariavelAmbiente, Path.Combine(saida, "dados-app"));
        var soffice = ConversorLibreOffice.Localizar();
        sofficeDoRoteiro = soffice is not null && Path.GetFileName(soffice).Equals("soffice.com", StringComparison.OrdinalIgnoreCase)
            ? Path.GetFullPath(soffice) : null;
        programasPermitidos = sofficeDoRoteiro is null ? [pastaDoAgenteFalso] : [pastaDoAgenteFalso, sofficeDoRoteiro];
        TravaDeProgramas.Permitidos = programasPermitidos;
        TravaDeProgramas.AoIniciar = c => { lock (programasIniciados) programasIniciados.Add(c); };
    }

    internal static OpcoesLocalizacao OpcoesDosAgentes(string resultado, string kit, string? codex)
    {
        var pasta = Path.GetDirectoryName(resultado)!;
        var agenteFalso = Path.Combine(pastaDoAgenteFalso, "AgenteFalso.exe");
        return new OpcoesLocalizacao(Path.Combine(pasta, "local-app-data"), Path.Combine(pasta, "codex-home"), [pastaDoAgenteFalso],
            kit, codex ?? agenteFalso);
    }

    public static async Task ExecutarAsync(MainWindow j, Argumentos args)
    {
        var dadosLongo = args.Dados ?? throw new InvalidOperationException("--roteiro pede também o caminho do dados.json (tests\\corpus\\longo.json).");
        var corpus = Path.GetDirectoryName(dadosLongo)!;
        var pasta = Path.GetDirectoryName(args.Roteiro!)!;
        Directory.CreateDirectory(pasta);
        // Progresso em <pasta>\progresso.log (uma linha por etapa que começa e que termina): um roteiro que trava mostra onde.
        var progresso = Path.Combine(pasta, "progresso.log");
        File.WriteAllText(progresso, "");
        void Registrar(string linha) { try { File.AppendAllText(progresso, DateTime.Now.ToString("HH:mm:ss", CultureInfo.InvariantCulture) + " " + linha + Environment.NewLine); } catch (IOException) { } }
        Registrar("início da limpeza das rodadas anteriores");
        var documentosDoRoteiro = Path.Combine(Path.GetTempPath(), "PMVNI-Roteiro-" + Guid.NewGuid().ToString("N"));
        ControlesDoProcesso.BaseDeTeste = _ => Path.Combine(documentosDoRoteiro, "dados-locais");
        var perguntas = new PerguntasFixas();
        Perguntas.Atual = perguntas;
        // Tarefa 13: Processos e Despachos leem uma CÓPIA da árvore fictícia (nunca a pasta real de processos) e nenhum arquivo é aberto fora
        // do app (as aberturas só são registradas). A cópia e a "fotografia" dela (caminho → sha256) são feitas antes de qualquer módulo.
        AberturaExterna.Simular = true;
        // Tarefa 14: a trava de programas vale no roteiro inteiro (desde o passo 1) e para todo programa que o editor inicia: só o agente falso
        // (a pasta tests\saida\agente-falso) e o soffice do LibreOffice dos despachos (o programa exato que o editor acha) podem partir; cada
        // programa que partiu fica listado no resultado (programas_iniciados), o LibreOffice inclusive.
        var inicioDoRoteiro = DateTime.UtcNow;
        // As chaves falsas que os passos 50 e 53 sorteiam (e o valor herdado do 53): o passo 64 confere que nenhuma ficou em tests\saida.
        var chaveHerdada = "herdada-" + Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(16));
        var chavesDoRoteiro = new List<string> { chaveHerdada };
        var copiaProcessos = Path.Combine(pasta, "processos");
        if (Directory.Exists(copiaProcessos)) ApagarArvore(copiaProcessos);
        CopiarArvore(Path.Combine(corpus, "processos"), copiaProcessos);
        var antesDasPastas = FotografarArvore(copiaProcessos);
        j.DefinirPastaProcessos(copiaProcessos);
        var pacoteLongo = Path.Combine(pasta, "longo.rpmvni");
        // Pacotes de rodadas anteriores (só os do roteiro, só nesta pasta), com travas, cópias de conflito e diários de recuperação
        // (na pasta de dados do roteiro, tests\saida\dados-app): a importação nunca sobrescreve e nada de antes vira "recuperação".
        var recuperacao = Path.Combine(PastaDados.Raiz, "recuperacao");
        foreach (var nome in new[] { "longo", "estouro", "curto-colchetes", "curto-muda", "curto-auto", "recentes-a", "recentes-b", "curto-citacoes", "onda1", "rever-sem-ia" })
        {
            var arquivos = Directory.GetFiles(pasta, nome + ".rpmvni*").Concat(Directory.GetFiles(pasta, ".~" + nome + ".rpmvni*"))
                .Concat(Directory.GetFiles(pasta, nome + " (cópia *")).Concat(Directory.GetFiles(pasta, ".~" + nome + " (cópia *")).ToList();
            // ToList: o laço abaixo acrescenta a "arquivos" (uma consulta preguiçosa sobre ela falharia numa rodada com restos da anterior).
            var pacotes = arquivos.Where(a => a.EndsWith(".rpmvni", StringComparison.OrdinalIgnoreCase)).Append(Path.Combine(pasta, nome + ".rpmvni")).ToList();
            if (Directory.Exists(recuperacao))
                foreach (var pc in pacotes)
                    arquivos.AddRange(Directory.GetFiles(recuperacao, Path.GetFileNameWithoutExtension(Diario.CaminhoDe(PastaDados.Raiz, pc)) + "*"));
            foreach (var a in arquivos.Distinct()) { File.SetAttributes(a, FileAttributes.Normal); File.Delete(a); }
        }
        // Tarefa 10: salvamento automático com 15 s nos ajustes do roteiro (o menor intervalo permitido).
        Registrar("limpeza concluída");
        j.AjustesAtuais.ProfissionalNome = "Profissional do ensaio fictício";
        j.AjustesAtuais.ProfissionalProfissao = "Analista do ensaio";
        Pmvni.Composicao.Profissional.Atual = j.AjustesAtuais.Profissional;
        j.DefinirIntervaloAutosave(15);
        var saida = new JsonObject
        {
            ["gerado_em"] = DateTimeOffset.UtcNow.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture),
            ["webview2"] = j.NucleoWeb.Environment.BrowserVersionString,
            ["escala_do_monitor"] = j.ElementoRaiz.XamlRoot?.RasterizationScale,
            ["janela_px"] = new JsonObject { ["largura"] = j.ElementoRaiz.ActualWidth, ["altura"] = j.ElementoRaiz.ActualHeight },
        };
        var passos = new JsonObject();
        saida["passos"] = passos;
        var falhas = new JsonArray();
        string? planoDaImportacao = null;

        var somenteLeituraLei = Environment.GetEnvironmentVariable("PMVNI_ROTEIRO_LEITURA_LEI") == "1";
        var somenteMonitor = Environment.GetEnvironmentVariable("PMVNI_ROTEIRO_MONITOR") == "1";
        var somenteAjustes = Environment.GetEnvironmentVariable("PMVNI_ROTEIRO_AJUSTES") == "1";   // só plugins_e_ferramentas
        var somenteRevisao = Environment.GetEnvironmentVariable("PMVNI_ROTEIRO_REVISAO") == "1";
        var somenteAnexos = Environment.GetEnvironmentVariable("PMVNI_ROTEIRO_ANEXOS") == "1";
        var somenteProtocolo = Environment.GetEnvironmentVariable("PMVNI_ROTEIRO_PROTOCOLO") == "1";
        if (new[] { somenteMonitor, somenteAjustes, somenteRevisao, somenteAnexos, somenteProtocolo }.Count(ativo => ativo) > 1)
            throw new ArgumentException("Escolha apenas um modo de roteiro focal.");
        // tests\saida\roteiro-passos.txt (um nome de passo por linha; lido uma vez e apagado): roda só esses passos, para depurar sem a volta inteira.
        var arquivoPassos = Path.Combine(Path.GetDirectoryName(pasta)!, "roteiro-passos.txt");
        HashSet<string>? soOsPassos = null;
        if (File.Exists(arquivoPassos))
        {
            soOsPassos = File.ReadAllLines(arquivoPassos).Select(l => l.Trim()).Where(l => l.Length > 0).ToHashSet(StringComparer.Ordinal);
            File.Delete(arquivoPassos);
        }
        // 5.2.1: a janela do grupo na largura mínima (320 px): nenhuma peça visível passa da borda da janela (o que não cabe quebra linha).
        // Só a largura conta (a altura rola). O interior de uma caixa de texto (o texto longo rola dentro dela) não é medido.
        async Task<bool> CabeNaJanelaEstreitaAsync(JsonObject p)
        {
            j.ForcarLarguraDaJanelaGrupo(MainWindow.LarguraMinimaJanelaGrupo);
            // A linha da consulta à IA (recolhida fora de uma consulta) também entra na medida (revisão 5.2.1, M7).
            using var progresso = j.MostrarProgressoDaIaParaMedir();
            try
            {
                var janela = j.JanelaGrupoElemento;
                await EsperarAteAsync(() => Task.FromResult(Math.Abs(janela.ActualWidth - MainWindow.LarguraMinimaJanelaGrupo) < 0.5), 3000);
                await Esperar(400);
                janela.UpdateLayout();
                var fora = new List<string>();
                var fila = new Queue<DependencyObject>([janela]);
                while (fila.TryDequeue(out var o))
                {
                    if (o is UIElement { Visibility: Visibility.Collapsed }) continue;
                    if (o is FrameworkElement e && !ReferenceEquals(e, janela) && e.ActualWidth > 0)
                    {
                        var x = e.TransformToVisual(janela).TransformPoint(default).X;
                        if (x < -0.5 || x + e.ActualWidth > janela.ActualWidth + 0.5)
                        {
                            var nome = AutomationProperties.GetName(e) is { Length: > 0 } n ? n : e is TextBlock t ? t.Text : e.Name;
                            fora.Add($"{e.GetType().Name} \"{nome}\" x={x:0} largura={e.ActualWidth:0}");
                        }
                    }
                    if (o is TextBox or RichEditBox or PasswordBox) continue;
                    for (var i = 0; i < Microsoft.UI.Xaml.Media.VisualTreeHelper.GetChildrenCount(o); i++) fila.Enqueue(Microsoft.UI.Xaml.Media.VisualTreeHelper.GetChild(o, i));
                }
                p["estreita_largura"] = janela.ActualWidth;
                p["estreita_fora_da_janela"] = new JsonArray(fora.Take(12).Select(f => (JsonNode)f).ToArray());
                var ok = fora.Count == 0 && Math.Abs(janela.ActualWidth - MainWindow.LarguraMinimaJanelaGrupo) < 0.5;
                p["estreita_nada_cortado"] = ok;
                return ok;
            }
            finally { j.ForcarLarguraDaJanelaGrupo(null); }
        }

        IEnumerable<FrameworkElement> Arvore(DependencyObject raiz)
        {
            var fila = new Queue<DependencyObject>([raiz]);
            while (fila.TryDequeue(out var o))
            {
                if (o is FrameworkElement fe) yield return fe;
                for (var i = 0; i < Microsoft.UI.Xaml.Media.VisualTreeHelper.GetChildrenCount(o); i++) fila.Enqueue(Microsoft.UI.Xaml.Media.VisualTreeHelper.GetChild(o, i));
            }
        }

        async Task Passo(string nome, Func<JsonObject, Task> corpoPasso)
        {
            if (soOsPassos is not null && !soOsPassos.Contains(nome)) return;
            if (somenteLeituraLei && nome != "leitura_lei_realce") return;
            if (somenteAjustes && nome != "plugins_e_ferramentas") return;
            if (somenteRevisao && nome is not ("1_importar_longo" or "13_selecionar_e_editar_no_a4" or
                "14_situacao_e_justificativa" or "15_excluir_e_marca" or "16_desfazer_refazer" or "17_salvar_reabrir_exportar")) return;
            if (somenteMonitor && nome != "monitor_controles") return;
            if (somenteAnexos && nome != "anexos_por_categoria") return;
            if (somenteProtocolo && nome != "protocolo_da_capa") return;
            var p = new JsonObject();
            Registrar("início " + nome);
            try { await corpoPasso(p); p["ok"] ??= true; }
            catch (Exception e) { p["ok"] = false; p["excecao"] = e.GetType().Name + ": " + e.Message; }
            passos[nome] = p;
            if (p["ok"]?.GetValue<bool>() != true) falhas.Add(nome);
            Registrar("fim " + nome + (p["ok"]?.GetValue<bool>() == true ? " ok" : " FALHOU"));
        }

        await Passo("rotulo_de_composicao", async p =>
        {
            await j.MudarModuloAsync(Modulo.Relatorios);
            j.Ocupar("Compondo as folhas…");
            try
            {
                var pagina = j.ElementoRaiz.FindName("Relatorios") as Microsoft.UI.Xaml.FrameworkElement;
                var espera = (Microsoft.UI.Xaml.Controls.Grid)pagina!.FindName("Espera");
                var borda = (Microsoft.UI.Xaml.Controls.Border)espera.Children[0];
                var texto = (Microsoft.UI.Xaml.Controls.TextBlock)pagina.FindName("TextoEspera");
                var anel = (Microsoft.UI.Xaml.Controls.ProgressRing)pagina.FindName("Anel");
                await EsperarAteAsync(() => Task.FromResult(borda.ActualWidth > 0 && borda.ActualHeight > 0 && texto.ActualWidth > 0), 5000);
                var pos = texto.TransformToVisual(borda).TransformPoint(default);
                var anelPos = anel.TransformToVisual(borda).TransformPoint(default);
                p["indicador_e_texto_inteiros"] = anelPos.X >= 0 && anelPos.Y >= 0
                    && anelPos.Y + anel.ActualHeight <= borda.ActualHeight && anelPos.X + anel.ActualWidth <= pos.X
                    && pos.Y >= 0 && pos.Y + texto.ActualHeight <= borda.ActualHeight && pos.X + texto.ActualWidth <= borda.ActualWidth;
                p["ok"] = p["indicador_e_texto_inteiros"]!.GetValue<bool>() && borda.ActualHeight > 0;
            }
            finally { j.Liberar(); }
        });

        await Passo("busca_ao_digitar_sem_relatorio", async p =>
        {
            var raiz = j.ElementoRaiz;
            var caixa = (Microsoft.UI.Xaml.Controls.TextBox)raiz.FindName("CaixaPesquisa");
            var atalho = (TextBlock)raiz.FindName("AtalhoPesquisa");
            var inicioAtalho = atalho.TransformToVisual(caixa).TransformPoint(new Windows.Foundation.Point()).X;
            p["campo_separado_do_atalho"] = atalho.Visibility == Visibility.Collapsed || caixa.ActualWidth <= inicioAtalho;
            caixa.Focus(Microsoft.UI.Xaml.FocusState.Keyboard);
            foreach (var termo in new[] { "l", "le", "lei" })
            {
                caixa.Text = termo;
                bool visivel = await EsperarAteAsync(() => Task.FromResult(j.ResultadosVisiveisPara(termo)), 5000);
                p[termo] = visivel;
            }
            caixa.Text = "";
            p["fechou"] = await EsperarAteAsync(() => Task.FromResult(!j.ListaGeralAberta), 2000);
            p["ok"] = p.All(item => item.Value?.GetValue<bool>() == true);
        });

        await Passo("1_importar_longo", async p =>
        {
            if (!await j.ImportarParaAsync(dadosLongo, pacoteLongo)) throw new InvalidOperationException("não importou: " + j.InfoMensagem.Message);
            var a = j.Aberto!;
            var plano = a.Composicao.Plano;
            planoDaImportacao = plano.ParaJson();
            var capa = JsonNode.Parse(await File.ReadAllTextAsync(dadosLongo))!["capa"]!;
            var tituloEsperado = TituloJanela.De(capa["processo"]?.GetValue<string>(), capa["requerente"]?.GetValue<string>(), "longo");
            p["pacote_criado"] = File.Exists(pacoteLongo);
            p["folhas"] = a.Composicao.Folhas;
            p["escala_de_impressao"] = plano.Escala;
            p["avisos_de_largura"] = plano.AvisosLargura.Count;
            p["estouros"] = plano.Estouros.Count;
            p["folhas_que_transbordam_na_tela"] = new JsonArray(a.Aplicacao.FolhasQueTransbordam.Select(n => (JsonNode)n).ToArray());
            p["titulo_da_barra"] = j.TextoTituloAtual;
            p["titulo_confere"] = j.TextoTituloAtual == tituloEsperado && tituloEsperado.StartsWith("Proc. ", StringComparison.Ordinal);
            p["estado_de_gravacao"] = j.TextoEstadoAtual;
            // Correções 2026-11-15: cabeçalho com o processo em duas linhas (número em cima, maior e em negrito; requerente embaixo), o selo
            // "Salvo HH:MM" e os rótulos sempre à vista de Desfazer, Refazer, Anterior e Próximo.
            var linhasCabecalho = TituloJanela.Linhas(capa["processo"]?.GetValue<string>(), capa["requerente"]?.GetValue<string>(), "longo");
            p["cabecalho"] = new JsonArray(j.TextoProcessoCabecalho, j.TextoRequerenteCabecalho, j.TextoSeloGravacao);
            p["cabecalho_rotulos"] = new JsonArray(j.RotulosDoCabecalho.Select(x => (JsonNode)x).ToArray());
            var cabecalhoOk = j.TextoProcessoCabecalho == linhasCabecalho.Principal && j.TextoRequerenteCabecalho == linhasCabecalho.Secundaria
                && j.ProcessoEmNegrito && j.TextoSeloGravacao == j.TextoEstadoAtual
                && j.RotulosDoCabecalho.SequenceEqual(["Desfazer", "Refazer", "Anterior", "Próxima"]) && j.PilulasDoCabecalhoConferem;
            p["cabecalho_confere"] = cabecalhoOk;
            p["composicao"] = j.TextoComposicaoAtual;
            p["itens_na_lista"] = j.Itens.Count;
            p["primeiros_itens"] = new JsonArray(j.Itens.Take(6).Select(i => (JsonNode)$"{i.Rotulo} (f. {i.Folha})").ToArray());
            // Auditoria A2: os avisos de layout vão para o indicador do rodapé; nenhuma InfoBar de layout abre sobre as folhas.
            var indicador = j.IndicadorLayout;
            var reducaoNoIndicador = indicador.Avisos.FirstOrDefault(x => x.Tipo == TipoAvisoLayout.Reducao);
            p["indicador_de_layout"] = indicador.Resumo;
            p["indicador_avisos"] = new JsonArray(indicador.Avisos.Select(x => (JsonNode)$"{x.Tipo}: {x.Texto}").ToArray());
            p["aviso_largura_aberto"] = j.InfoLargura.IsOpen;
            p["aviso_largura_texto"] = reducaoNoIndicador?.Texto;
            var reducao = AvisosLayout.ReducaoPercentual(plano.Escala);
            p["aviso_largura_confere"] = !j.InfoLargura.IsOpen && (reducaoNoIndicador is not null) == (plano.AvisosLargura.Count > 0)
                && (plano.AvisosLargura.Count == 0 || reducaoNoIndicador!.Texto == $"Conteúdo mais largo que a página: o documento foi reduzido {reducao}% para caber (como na impressão do kit).");
            p["nenhuma_infobar_de_layout"] = !j.InfoLargura.IsOpen && !j.InfoForaDaArea.IsOpen && !j.InfoEstouro.IsOpen;
            p["exportar_habilitado"] = j.ExportarHabilitado;
            p["rodape_folha"] = j.TextoFolhaAtual;
            p["latencia_recomposicao_ms"] = a.Milissegundos;
            p["convivencia_webview2"] = "tela visível + host oculto de composição abertos no mesmo processo, mesma pasta de dados";
            p["folhas_com_conteudo_alem_da_borda"] = new JsonArray(a.Aplicacao.FolhasQueTransbordamNaLargura.Select(n => (JsonNode)n).ToArray());
            p["aviso_fora_da_area_aberto"] = j.InfoForaDaArea.IsOpen;
            var faixas = (await Js(j, "document.querySelectorAll('section.folha[data-pmvni-transborda]').length")).GetInt32();
            p["folhas_com_faixa_vermelha"] = faixas;
            // O estado do editor chegou à página (o CSS da edição só entra com o primeiro estadoEditor).
            p["estado_do_editor_aplicado"] = (await Js(j, "!!document.getElementById('pmvni-edicao-css')")).GetBoolean();
            // D4: tela e host oculto InPrivate (nada do relatório no perfil); atalhos do navegador desligados nos dois.
            var host = await j.HostComposicao!.ExecutarAsync(core => Task.FromResult((core.Profile.IsInPrivateModeEnabled, core.Settings.AreBrowserAcceleratorKeysEnabled)));
            p["inprivate_tela"] = j.NucleoWeb.Profile.IsInPrivateModeEnabled;
            p["inprivate_host_oculto"] = host.Item1;
            p["atalhos_do_navegador_tela"] = j.NucleoWeb.Settings.AreBrowserAcceleratorKeysEnabled;
            p["atalhos_do_navegador_host_oculto"] = host.Item2;
            var protegido = j.NucleoWeb.Profile.IsInPrivateModeEnabled && host.Item1 && !j.NucleoWeb.Settings.AreBrowserAcceleratorKeysEnabled && !host.Item2;
            p["ok"] = File.Exists(pacoteLongo) && a.Composicao.Folhas > 3 && plano.Estouros.Count == 0 && j.ExportarHabilitado
                && p["aviso_largura_confere"]!.GetValue<bool>() && p["titulo_confere"]!.GetValue<bool>() && cabecalhoOk
                && j.TextoEstadoAtual.StartsWith("Salvo", StringComparison.Ordinal) && p["estado_do_editor_aplicado"]!.GetValue<bool>()
                && protegido && faixas == a.Aplicacao.FolhasMarcadas.Count && p["nenhuma_infobar_de_layout"]!.GetValue<bool>()
                && indicador.Avisos.Count(x => x.Tipo == TipoAvisoLayout.AlemDaBorda) == a.Aplicacao.FolhasQueTransbordamNaLargura.Count
                && indicador.Visivel == (indicador.Avisos.Count > 0) && !indicador.Critico;
            await Esperar(600);
            await CapturarWebAsync(j, Path.Combine(pasta, "01-tela-100.png"));
            var desalinhamento = j.FaixaAtual.DesalinhamentoOriginal();
            p["desalinhamento_original_dip"] = desalinhamento;
            if (desalinhamento > .5) throw new InvalidOperationException("O botão Original difere dos vizinhos na barra.");
            await CapturarXamlAsync(j.ElementoRaiz, Path.Combine(pasta, "01-janela-xaml.png"));
        });

        await Passo("2_rolagem_continua", async p =>
        {
            var g = await Js(j, """
                (() => { const f = [...document.querySelectorAll('section.folha')];
                  const tops = f.map(x => x.getBoundingClientRect().top + scrollY);
                  const passos = tops.slice(1).map((t, i) => t - tops[i]);
                  return { zoom: Number(getComputedStyle(document.documentElement).getPropertyValue('--pmvni-zoom')) || 1, folhas: f.length, passoMin: Math.min(...passos), passoMax: Math.max(...passos), passoEsperado: (297 + 8) * 96 / 25.4,
                           rolagemTotal: document.documentElement.scrollHeight, janela: document.documentElement.clientHeight,
                           fundoDaPagina: getComputedStyle(document.documentElement).backgroundColor, fundoDaFolha: getComputedStyle(f[0]).backgroundColor,
                           sombraDaFolha: getComputedStyle(f[0]).boxShadow, devicePixelRatio, topos: tops.slice(0, 3) }; })()
                """);
            p["geometria"] = JsonNode.Parse(g.GetRawText());
            var n = g.GetProperty("folhas").GetInt32();
            // Correções 2026-11-15: com o painel de seções mais largo, a folha abre ajustada à largura (zoom < 100 %); o passo na tela é
            // (297 + 8) mm vezes o zoom (o zoom é um scale() nas folhas).
            var zoomMedido = g.GetProperty("zoom").GetDouble();
            var passo = g.GetProperty("passoEsperado").GetDouble() * zoomMedido;
            p["zoom"] = zoomMedido;
            var continuo = Math.Abs(g.GetProperty("passoMin").GetDouble() - passo) < 1 && Math.Abs(g.GetProperty("passoMax").GetDouble() - passo) < 1;
            var visitas = new JsonArray();
            var coerente = true;
            foreach (var alvo in new[] { 1, 4, 9, n / 2, n - 1, n })
            {
                await Js(j, $"window.scrollTo({{ top: document.querySelectorAll('section.folha')[{alvo - 1}].getBoundingClientRect().top + scrollY - 40, behavior: 'instant' }}); 1");
                await Esperar(450);
                visitas.Add(new JsonObject { ["rolou_para_folha"] = alvo, ["indicador"] = j.TextoFolhaAtual, ["folha_no_indicador"] = j.FolhaAtual });
                coerente &= j.FolhaAtual == alvo;
            }
            p["visitas_por_rolagem"] = visitas;
            p["folhas_contiguas_com_8mm"] = continuo;
            p["indicador_acompanha_a_rolagem"] = coerente;
            p["ok"] = continuo && coerente;
            await Js(j, "window.scrollTo({ top: 0, behavior: 'instant' }); 1");
            await Esperar(300);
        });

        await Passo("3_zoom_nao_recompoe", async p =>
        {
            var a = j.Aberto!;
            var antes = await j.Documento!.TextoPorFolhaAsync();
            var planoAntes = a.Composicao.Plano.ParaJson();
            await Js(j, "window.__marcaFolhas = [...document.querySelectorAll('section.folha')]; 1");
            var amostras = new JsonArray();
            var igual = true;
            async Task Confere(string como)
            {
                await Esperar(400);
                var depois = await j.Documento!.TextoPorFolhaAsync();
                var mesmas = (await Js(j, "(() => { const f = [...document.querySelectorAll('section.folha')]; return f.length === window.__marcaFolhas.length && f.every((x, i) => x === window.__marcaFolhas[i]); })()")).GetBoolean();
                var larguraFolha = (await Js(j, "document.querySelector('section.folha').getBoundingClientRect().width")).GetDouble();
                igual &= depois.SequenceEqual(antes) && mesmas;
                amostras.Add(new JsonObject { ["como"] = como, ["zoom"] = j.Zoom, ["texto_igual"] = depois.SequenceEqual(antes), ["mesmas_folhas_no_dom"] = mesmas, ["largura_da_folha_px"] = Math.Round(larguraFolha, 1) });
            }
            foreach (var z in new[] { 0.5, 2.0, 3.0, 1.0 }) { await j.ZoomAsync(new { zoom = z }, "manual"); await Confere("definirZoom " + z); }
            await j.ZoomAsync(new { zoom = 1.0 }, "manual");
            var controleZoom = ((PaginaRelatorios)j.ElementoRaiz.FindName("Relatorios")).ControleZoom;
            foreach (var percentual in new[] { 50, 300, 135 })
            {
                controleZoom.Value = percentual;
                await Confere($"controle deslizante {percentual}%");
                igual &= Math.Abs(j.Zoom * 100 - percentual) < 0.01;
            }
            // Rodapé (botões) e faixa (aba Exibir): os mesmos comandos.
            foreach (var botao in new[] { j.BotoesZoom[1], j.BotoesZoom[1], j.BotoesZoom[0], j.BotoesZoom[2], j.BotoesZoom[3] })
            {
                var nomeBotao = botao.Content is string s ? s : Microsoft.UI.Xaml.Automation.AutomationProperties.GetName(botao);
                ((IInvokeProvider)new ButtonAutomationPeer(botao).GetPattern(PatternInterface.Invoke)).Invoke();
                await Confere("botão " + nomeBotao);
            }
            foreach (var id in new[] { ComandosApp.ExibirMais, ComandosApp.ExibirMenos, ComandosApp.ExibirPagina, ComandosApp.ExibirLargura })
            {
                await j.ExecutarComandoAsync(id);
                await Confere("comando " + id);
            }
            await j.ZoomAsync(new { zoom = 1.0 }, "manual");
            var recomposto = (await j.HostComposicao!.Documento.ComporAsync()).ParaJson();
            p["amostras"] = amostras;
            p["plano_igual_depois_do_zoom"] = recomposto == planoAntes && a.Composicao.Plano.ParaJson() == planoAntes;
            p["texto_por_folha_igual"] = igual;
            p["ok"] = igual && recomposto == planoAntes;
            await j.ZoomAsync(new { zoom = 0.5 }, "manual");
            await Esperar(700);
            await CapturarWebAsync(j, Path.Combine(pasta, "03-tela-50.png"));
            await j.ZoomAsync(new { zoom = 1.0 }, "manual");
            await Esperar(300);
        });

        await Passo("4_navegacao", async p =>
        {
            var lista = j.Itens;
            var escolhidos = new List<ItemNavegacao> { lista[0] };
            escolhidos.AddRange(lista.Where(i => i.Secao).Skip(1).Take(3));
            escolhidos.AddRange(lista.Where(i => !i.Secao).Where((_, k) => k % 11 == 5).Take(4));
            escolhidos.Add(lista[^1]);
            var amostras = new JsonArray();
            var todos = true;
            foreach (var item in escolhidos)
            {
                await j.RolarParaAsync(item);
                await Esperar(450);
                var v = await Js(j, $"(() => {{ const f = document.querySelectorAll('section.folha')[{item.Folha - 1}].getBoundingClientRect(); return {{ topo: f.top, base: f.bottom, janela: document.documentElement.clientHeight }}; }})()");
                var visivel = v.GetProperty("topo").GetDouble() < v.GetProperty("janela").GetDouble() && v.GetProperty("base").GetDouble() > 0;
                var certa = j.FolhaAtual == item.Folha || j.FolhaAtual == item.Folha + 1;
                todos &= visivel && certa;
                amostras.Add(new JsonObject { ["item"] = item.Rotulo, ["folha_do_item"] = item.Folha, ["folha_na_tela"] = j.FolhaAtual, ["folha_visivel"] = visivel,
                    ["indicador_da_lista_marcado"] = j.Itens.Any(i => i.Atual), ["rodape"] = j.TextoFolhaAtual });
            }
            p["amostras"] = amostras;
            p["ok"] = todos;
            await CapturarXamlAsync(j.ElementoRaiz, Path.Combine(pasta, "04-janela-xaml-navegacao.png"));
            await CapturarWebAsync(j, Path.Combine(pasta, "04-tela-depois-de-navegar.png"));
        });

        await Passo("5_exportar_pdf", async p =>
        {
            var pdf = Path.Combine(pasta, "longo.pdf");
            File.Delete(pdf);
            p["desatualizada_antes"] = j.Sessao?.Desatualizada;
            p["falha_de_recomposicao"] = j.Sessao?.UltimaFalhaDeRecomposicao?.ToString();
            var (ok, x, erro, _) = await j.ExportarParaAsync(pdf);
            if (!ok || x is null) throw new InvalidOperationException("exportação falhou: " + erro);
            var bytes = await File.ReadAllBytesAsync(pdf);
            var info = InfoPdf.Ler(bytes);
            using var recibo = JsonDocument.Parse(await File.ReadAllBytesAsync(x.CaminhoRecibo));
            var a = j.Aberto!;
            var shaPacote = Convert.ToHexStringLower(SHA256.HashData(await File.ReadAllBytesAsync(pacoteLongo)));
            p["paginas_do_pdf"] = info.Paginas;
            p["folhas_na_tela"] = a.Composicao.Folhas;
            p["pagina_mm"] = $"{info.LarguraMm:0.##} x {info.AlturaMm:0.##}";
            p["recibo_sha256_html_confere"] = recibo.RootElement.GetProperty("sha256_html").GetString() == PlanoQuebras.Sha256De(a.Preparado.Render.Html);
            p["recibo_sha256_pdf_confere"] = recibo.RootElement.GetProperty("sha256_pdf").GetString() == Convert.ToHexStringLower(SHA256.HashData(bytes));
            p["recibo_sha256_pacote_confere"] = recibo.RootElement.TryGetProperty("sha256_pacote", out var sp) && sp.GetString() == shaPacote;
            p["plano_do_pdf_igual_ao_da_tela"] = x.Plano.ParaJson() == a.Composicao.Plano.ParaJson();
            p["aviso_de_sucesso"] = j.InfoMensagem.IsOpen && j.InfoMensagem.Severity == Microsoft.UI.Xaml.Controls.InfoBarSeverity.Success;
            p["ok"] = info.Paginas == a.Composicao.Folhas && p["recibo_sha256_html_confere"]!.GetValue<bool>() && p["recibo_sha256_pdf_confere"]!.GetValue<bool>()
                && p["recibo_sha256_pacote_confere"]!.GetValue<bool>() && p["plano_do_pdf_igual_ao_da_tela"]!.GetValue<bool>() && p["aviso_de_sucesso"]!.GetValue<bool>();
        });

        await Passo("6_estouro_recusado", async p =>
        {
            var pacote = Path.Combine(pasta, "estouro.rpmvni");
            if (!await j.ImportarParaAsync(Path.Combine(corpus, "estouro.json"), pacote)) throw new InvalidOperationException("não importou o estouro: " + j.InfoMensagem.Message);
            var a = j.Aberto!;
            p["estouros"] = new JsonArray(a.Composicao.Plano.Estouros.Select(e => (JsonNode)$"folha {e.Folha}, ref {e.Ref}").ToArray());
            p["composicao"] = j.TextoComposicaoAtual;
            // Auditoria A2: o estouro aparece como bloqueio no indicador do rodapé (cor crítica, uma linha por bloco com "Ir à folha N").
            var bloqueios = j.IndicadorLayout.Avisos.Where(x => x.Bloqueia).ToList();
            p["indicador_de_layout"] = j.IndicadorLayout.Resumo;
            p["aviso_de_erro_aberto"] = j.IndicadorLayout.Critico && j.IndicadorLayout.Visivel && bloqueios.Count == a.Composicao.Plano.Estouros.Count
                && bloqueios.Select(x => x.Folha).SequenceEqual(a.Composicao.Plano.Estouros.Select(e => (int?)e.Folha)) && !j.InfoEstouro.IsOpen;
            p["aviso_de_erro_texto"] = string.Join(" ", bloqueios.Select(x => x.Texto));
            p["exportar_habilitado"] = j.ExportarHabilitado;
            p["dica_do_botao"] = j.DicaExportar;
            var pdf = Path.Combine(pasta, "estouro.pdf");
            File.Delete(pdf);
            var (ok, _, erro, excecao) = await j.ExportarParaAsync(pdf);
            p["exportacao_recusada"] = !ok && excecao is ExportacaoRecusadaException;
            p["mensagem_da_recusa"] = erro;
            p["nenhum_pdf_gravado"] = !File.Exists(pdf);
            var faixas = (await Js(j, "document.querySelectorAll('section.folha[data-pmvni-transborda]').length")).GetInt32();
            p["folhas_com_faixa_vermelha"] = faixas;
            p["folhas_que_transbordam_na_tela"] = new JsonArray(a.Aplicacao.FolhasQueTransbordam.Select(n => (JsonNode)n).ToArray());
            p["ok"] = a.Composicao.Plano.Estouros.Count > 0 && !j.ExportarHabilitado && j.DicaExportar.StartsWith("A exportação está bloqueada", StringComparison.Ordinal) && p["aviso_de_erro_aberto"]!.GetValue<bool>()
                && p["exportacao_recusada"]!.GetValue<bool>() && !File.Exists(pdf) && faixas == a.Aplicacao.FolhasMarcadas.Count;
            await CapturarXamlAsync(j.ElementoRaiz, Path.Combine(pasta, "06-janela-xaml-estouro.png"));
            await j.RolarParaAsync(new ItemNavegacao("folha do estouro", a.Composicao.Plano.Estouros[0].Folha, null, false));
            await Esperar(500);
            var vista = await Js(j, "(() => { const f = [...document.querySelectorAll('section.folha')]; const i = f.findIndex(x => { const r = x.getBoundingClientRect(); return r.top <= innerHeight / 2 && r.bottom >= innerHeight / 2; }); const e = f[i]; return { folhaNaTela: i + 1, comFaixa: e.hasAttribute('data-pmvni-transborda'), sombra: getComputedStyle(e).boxShadow, esquerda: e.getBoundingClientRect().left, zoom: getComputedStyle(document.documentElement).getPropertyValue('--pmvni-zoom') }; })()");
            p["folha_vista_apos_rolar_ate_o_estouro"] = JsonNode.Parse(vista.GetRawText());
            p["faixa_vermelha_na_folha_vista"] = vista.GetProperty("comFaixa").GetBoolean() && vista.GetProperty("folhaNaTela").GetInt32() == a.Composicao.Plano.Estouros[0].Folha;
            if (!p["faixa_vermelha_na_folha_vista"]!.GetValue<bool>()) p["ok"] = false;
            await CapturarWebAsync(j, Path.Combine(pasta, "06-tela-estouro.png"));
        });

        await Passo("7_tema_escuro", async p =>
        {
            if (!await j.AbrirPacoteAsync(pacoteLongo)) throw new InvalidOperationException("não reabriu o longo: " + j.InfoMensagem.Message);
            var a = j.Aberto!;
            var antes = await j.Documento!.TextoPorFolhaAsync();
            const string Cores = "({ escuro: matchMedia('(prefers-color-scheme: dark)').matches, fundoDaPagina: getComputedStyle(document.documentElement).backgroundColor, " +
                "corpo: getComputedStyle(document.body).backgroundColor, fundoDaFolha: getComputedStyle(document.querySelector('section.folha')).backgroundColor })";
            j.DefinirTema(ElementTheme.Light);
            await Esperar(700);
            var claro = await Js(j, Cores);
            await CapturarWebAsync(j, Path.Combine(pasta, "07-tema-claro.png"));
            await CapturarXamlAsync(j.ElementoRaiz, Path.Combine(pasta, "07-janela-xaml-claro.png"));
            j.DefinirTema(ElementTheme.Dark);
            await Esperar(900);
            var escuro = await Js(j, Cores);
            var depois = await j.Documento!.TextoPorFolhaAsync();
            await CapturarWebAsync(j, Path.Combine(pasta, "07-tema-escuro.png"));
            await CapturarXamlAsync(j.ElementoRaiz, Path.Combine(pasta, "07-janela-xaml-escuro.png"));
            p["claro"] = JsonNode.Parse(claro.GetRawText());
            p["escuro"] = JsonNode.Parse(escuro.GetRawText());
            var fundoMuda = claro.GetProperty("fundoDaPagina").GetString() != escuro.GetProperty("fundoDaPagina").GetString();
            var folhaBranca = claro.GetProperty("fundoDaFolha").GetString() == "rgb(255, 255, 255)" && escuro.GetProperty("fundoDaFolha").GetString() == "rgb(255, 255, 255)";
            p["so_o_fundo_fora_das_folhas_muda"] = fundoMuda && folhaBranca;
            p["texto_por_folha_igual"] = depois.SequenceEqual(antes);
            p["ok"] = escuro.GetProperty("escuro").GetBoolean() && !claro.GetProperty("escuro").GetBoolean() && fundoMuda && folhaBranca && depois.SequenceEqual(antes) && a.Composicao.Folhas > 0;
            j.DefinirTema(ElementTheme.Default);
        });

        // Cópia do curto (sem imagens) na pasta do roteiro: tudo o que este passo grava e apaga fica nela.
        await Passo("8_campos_em_aberto_avisam_e_exportam", async p =>
        {
            var copia = Path.Combine(pasta, "curto-colchetes.json");
            var no = JsonNode.Parse(await File.ReadAllTextAsync(Path.Combine(corpus, "curto.json")))!;
            no["capa"]!["requerente"] = "[Nome do requerente]";
            await File.WriteAllTextAsync(copia, no.ToJsonString());
            var pdf = Path.Combine(pasta, "curto-colchetes.pdf");
            File.Delete(pdf);
            try
            {
                if (!await j.ImportarParaAsync(copia, Path.Combine(pasta, "curto-colchetes.rpmvni"))) throw new InvalidOperationException("não importou: " + j.InfoMensagem.Message);
                var a = j.Aberto!;
                p["erros_finais"] = a.Preparado.ErrosFinais.Count;
                p["exportar_habilitado"] = j.ExportarHabilitado;
                p["dica_do_botao"] = j.DicaExportar;
                p["composicao"] = j.TextoComposicaoAtual;
                var (ok, _, erro, excecao) = await j.ExportarParaAsync(pdf);
                // 2026-11-29: campos em aberto só avisam; o PDF sai assim mesmo (o recibo marca rascunho).
                p["exportou"] = ok;
                p["mensagem"] = erro;
                p["aviso_aberto"] = j.InfoBloqueio.IsOpen;
                p["aviso_texto"] = j.InfoBloqueio.Message;
                p["ok"] = j.InfoBloqueio.IsOpen && a.Preparado.ErrosFinais.Count > 0 && j.ExportarHabilitado && j.DicaExportar.StartsWith("Relatório incompleto", StringComparison.Ordinal)
                    && ok && File.Exists(pdf);
            }
            finally { File.Delete(copia); }
        });

        await Passo("9_pacote_mudou_recusa_exportar", async p =>
        {
            var pacote = Path.Combine(pasta, "curto-muda.rpmvni");
            var pdf = Path.Combine(pasta, "curto-muda.pdf");
            File.Delete(pdf);
            if (!await j.ImportarParaAsync(Path.Combine(corpus, "curto.json"), pacote)) throw new InvalidOperationException("não importou: " + j.InfoMensagem.Message);
            // Outro programa grava o mesmo pacote, com o requerente trocado, depois de aberto.
            var lido = Pacote.Ler(pacote);
            lido.Conteudo.Projeto.Documento["capa"]!["requerente"] = "OUTRO REQUERENTE DEPOIS DE ABRIR";
            Pacote.Gravar(pacote, lido.Conteudo, lido.Disco);
            var (ok, _, erro, excecao) = await j.ExportarParaAsync(pdf);
            p["recusada"] = !ok && excecao is ExportacaoDivergenteException;
            p["mensagem"] = erro;
            p["nenhum_pdf_gravado"] = !File.Exists(pdf) && !File.Exists(Exportador.CaminhoReciboDe(pdf));
            p["ok"] = p["recusada"]!.GetValue<bool>() && erro == ExportacaoDivergenteException.ArquivoMudou && p["nenhum_pdf_gravado"]!.GetValue<bool>();
        });

        await Passo("10_faixa_por_modulo", async p =>
        {
            if (!await j.AbrirPacoteAsync(pacoteLongo)) throw new InvalidOperationException("não reabriu o longo: " + j.InfoMensagem.Message);
            await j.MudarModuloAsync(Modulo.Relatorios);
            var sem = j.ComandosSemManipulador();
            var def = Faixas.Para(Modulo.Relatorios);
            var faixa = j.FaixaAtual;
            p["modulo_atual"] = j.ModuloAtual.ToString();
            p["comandos_sem_manipulador"] = new JsonArray(sem.Select(s => (JsonNode)s).ToArray());
            p["modulos_no_trilho"] = new JsonArray(j.TrilhoAtual.Modulos.Select(m => (JsonNode)m.ToString()).ToArray());
            p["abas"] = new JsonArray(faixa.Definicao!.Abas.Select(a => (JsonNode)a.Nome).ToArray());
            p["aba_aberta"] = faixa.AbaAtual;
            var abasConferem = faixa.Definicao.Modulo == Modulo.Relatorios && faixa.Definicao.Abas.Select(a => a.Nome).SequenceEqual(def.Abas.Select(a => a.Nome));
            var trilhoConfere = j.TrilhoAtual.Modulos.SequenceEqual(Faixas.Disponiveis);
            var ajustesJson = Path.Combine(PastaDados.Raiz, Ajustes.NomeArquivo);
            string? AbaLembrada() => JsonNode.Parse(File.ReadAllText(ajustesJson))?["aba_por_modulo"]?["Relatorios"]?.GetValue<string>();
            faixa.EscolherAba("Ajuda");
            await Esperar(200);
            var botoesAjuda = faixa.IdsVisiveis;
            var primarioNaAjuda = faixa.IdPrimario;
            var lembradaAjuda = AbaLembrada();
            faixa.EscolherAba("Arquivo");
            await Esperar(200);
            var botoesArquivo = faixa.IdsVisiveis;
            await CapturarXamlAsync(j.ElementoRaiz, Path.Combine(pasta, "10-janela-xaml-arquivo.png"));
            faixa.EscolherAba("Exibir");
            await Esperar(200);
            var lembradaExibir = AbaLembrada();
            var painelAntes = j.PainelVisivel;
            await j.ExecutarComandoAsync(ComandosApp.ExibirPainel);
            var painelDepois = j.PainelVisivel;
            await j.ExecutarComandoAsync(ComandosApp.ExibirPainel);
            // 2026-11-29: na aba Exibir, com o Painel lateral ligado, os alternadores têm a forma dos botões comuns (altura, cantos, fundo
            // interno, texto), e Janela do grupo só fica habilitada com um grupo para mostrar (ou com a janela aberta).
            await Esperar(200);
            var desviosAlternadores = faixa.DesviosDosAlternadores();
            p["alternadores_desvios"] = new JsonArray(desviosAlternadores.Select(s => (JsonNode)s).ToArray());
            p["janela_do_grupo_coerente"] = faixa.Habilitado(ComandosApp.ExibirPropriedades) == (j.HaGrupoParaJanela || j.PropriedadesVisivel)
                && (faixa.Habilitado(ComandosApp.ExibirPropriedades) || faixa.Dica(ComandosApp.ExibirPropriedades).Length > 0);
            await CapturarXamlAsync(j.ElementoRaiz, Path.Combine(pasta, "10-janela-xaml-exibir.png"));
            p["botoes_aba_ajuda"] = new JsonArray(botoesAjuda.Select(s => (JsonNode)s).ToArray());
            p["botoes_aba_arquivo"] = new JsonArray(botoesArquivo.Select(s => (JsonNode)s).ToArray());
            p["aba_lembrada_em_ajustes"] = new JsonArray(lembradaAjuda, lembradaExibir);
            p["painel_alterna"] = painelAntes && !painelDepois && j.PainelVisivel;
            // Auditoria §1.5: o primário (Novo relatório) fica à esquerda em todas as abas; a Página Inicial não o repete.
            faixa.EscolherAba("Página Inicial");
            await Esperar(200);
            var botoesInicio = faixa.IdsVisiveis;
            p["botao_primario"] = faixa.IdPrimario;
            p["primario_em_todas_as_abas"] = primarioNaAjuda == ComandosApp.RelatoriosNovo && faixa.IdPrimario == ComandosApp.RelatoriosNovo;
            p["pagina_inicial_sem_novo_relatorio"] = !botoesInicio.Contains(ComandosApp.RelatoriosNovo);
            p["ok"] = p["primario_em_todas_as_abas"]!.GetValue<bool>() && p["pagina_inicial_sem_novo_relatorio"]!.GetValue<bool>() && sem.Count == 0 && abasConferem && trilhoConfere && lembradaAjuda == "Ajuda" && lembradaExibir == "Exibir"
                && botoesAjuda.SequenceEqual(def.Abas[^1].Comandos.Select(c => c.Id)) && botoesArquivo.SequenceEqual(def.Abas[0].Comandos.Select(c => c.Id))
                && p["painel_alterna"]!.GetValue<bool>()
                && desviosAlternadores.Count == 0 && p["janela_do_grupo_coerente"]!.GetValue<bool>();
        });

        await Passo("faixas_e_rotulos_do_monitor", async p =>
        {
            var faixa = j.FaixaAtual;
            string[] comandos = [ComandosApp.ExibirLargura, ComandosApp.ExibirPagina, ComandosApp.ExibirPainel,
                ComandosApp.ExibirPropriedades, ComandosApp.RevisaoMarcas, ComandosApp.RevisaoSomenteAlterados];
            // 2026-11-29: Janela do grupo depende de um grupo selecionado (ou da janela aberta), não só de estar nas folhas.
            var habilitadosNasFolhas = comandos.Where(id => id != ComandosApp.ExibirPropriedades || j.HaGrupoParaJanela || j.PropriedadesVisivel).All(faixa.Habilitado);
            await j.NovoRelatorioAsync();
            var monitor = (PaginaNovoRelatorio)j.ElementoRaiz.FindName("PaginaDeNovoRelatorio");
            try
            {
                faixa.EscolherAba("Revisão");
                var indisponiveisNoMonitor = comandos.All(id => !faixa.Habilitado(id) && faixa.Dica(id).Contains("Volte às folhas"));
                monitor.MostrarExecucao(true);
                monitor.MostrarResumo(true, null, [("Preparo", EstadoEtapa.Agora), ("Análise", EstadoEtapa.Pendente)]);
                var agora = DateTimeOffset.Now;
                monitor.MostrarEstimativa(new EstimativaAnalise("prepare", 47.5, 12.8, agora.AddMinutes(18)));
                monitor.MostrarRelogios(TimeSpan.FromMinutes(7), agora);
                await Esperar(250);
                await CapturarXamlAsync(j.ElementoRaiz, Path.Combine(pasta, "monitor-rotulos-revisao.png"));
                faixa.EscolherAba("Exibir");
                await Esperar(250);
                await CapturarXamlAsync(j.ElementoRaiz, Path.Combine(pasta, "monitor-rotulos-exibir.png"));
                p["ok"] = habilitadosNasFolhas && indisponiveisNoMonitor;
            }
            finally
            {
                monitor.MostrarResumo(false, null, []);
                monitor.MostrarEstimativa(null);
                monitor.MostrarExecucao(false);
                Invocar(monitor.BotaoVoltarRelatorio);
                await EsperarAteAsync(() => Task.FromResult(j.FolhasVisiveis), 3000);
                faixa.EscolherAba("Página Inicial");
            }
        });

        await Passo("11_reabrir_pacote", async p =>
        {
            if (!await j.FecharSessaoAsync()) throw new InvalidOperationException("não fechou");
            p["fechado_sem_relatorio"] = j.Sessao is null && j.TextoTituloAtual == "Análise de Projetos – PMVNI" && !j.ExportarHabilitado;
            if (!await j.AbrirPacoteAsync(pacoteLongo)) throw new InvalidOperationException("não reabriu o longo: " + j.InfoMensagem.Message);
            var a = j.Aberto!;
            p["plano_igual_ao_da_importacao"] = planoDaImportacao is not null && a.Composicao.Plano.ParaJson() == planoDaImportacao;
            p["historico"] = j.Sessao!.Revisao.HistoricoCompleto.Count;
            p["estado_de_gravacao"] = j.TextoEstadoAtual;
            p["titulo_da_barra"] = j.TextoTituloAtual;
            p["ok"] = p["plano_igual_ao_da_importacao"]!.GetValue<bool>() && p["fechado_sem_relatorio"]!.GetValue<bool>()
                && j.TextoEstadoAtual.StartsWith("Salvo", StringComparison.Ordinal) && j.TextoTituloAtual.StartsWith("Proc. ", StringComparison.Ordinal);
        });

        await Passo("12_salvar_duas_vezes_sem_conflito", async p =>
        {
            // Ctrl+S duas vezes (e mais um Salvar direto) ao mesmo tempo: as gravações vão em fila, nunca em conflito consigo mesmas.
            var s = j.Sessao ?? throw new InvalidOperationException("nenhum relatório aberto");
            await Task.WhenAll(j.ExecutarComandoAsync(ComandosApp.ArquivoSalvar), j.ExecutarComandoAsync(ComandosApp.ArquivoSalvar), s.GravarAsync());
            var lido = Pacote.Ler(pacoteLongo);
            p["estado_de_gravacao"] = j.TextoEstadoAtual;
            p["disco_confere"] = lido.Disco.Sha256 == s.Disco.Sha256;
            p["aviso_de_erro"] = j.InfoMensagem.IsOpen && j.InfoMensagem.Severity == Microsoft.UI.Xaml.Controls.InfoBarSeverity.Error;
            var pdf = Path.Combine(pasta, "longo-depois-de-salvar.pdf");
            File.Delete(pdf);
            var (ok, _, erro, _) = await j.ExportarParaAsync(pdf);
            p["exporta_depois"] = ok;
            p["erro_ao_exportar"] = erro;
            p["ok"] = s.Estado == EstadoGravacao.Salvo && j.TextoEstadoAtual.StartsWith("Salvo", StringComparison.Ordinal)
                && p["disco_confere"]!.GetValue<bool>() && !p["aviso_de_erro"]!.GetValue<bool>() && ok;
        });

        // ---------- Tarefa 9: revisão dos itens no app (o longo continua aberto, salvo) ----------
        string? id3 = null, id5 = null;
        const string NovaVerificacao = "Verificação refeita pelo roteiro: cota & recuo <conferidos> \"na planta\".";
        const string Justificativa = "Conferido na planta de implantação pelo roteiro.";

        await Passo("13_selecionar_e_editar_no_a4", async p =>
        {
            var s = j.Sessao ?? throw new InvalidOperationException("nenhum relatório aberto");
            var proj = s.Revisao.Projeto;
            var item = proj.Incluidos[2];
            id3 = item.Id;
            // Clique (CDP) no título do ITEM 03: a página manda "selecionado" e a janela do grupo abre com o item (28/11/2026).
            var ponto = await PontoDoCampoAsync(j, item.Id, "titulo");
            await CliqueAsync(j, ponto);
            await EsperarAteAsync(() => Task.FromResult(j.Selecionado == item.Id && j.JanelaGrupoAberta), 3000);
            p["selecionado_pelo_clique"] = j.Selecionado == item.Id;
            p["janela_abre_no_clique"] = j.JanelaGrupoAberta;
            p["propriedades_titulo"] = j.TextoPropriedadesTitulo;
            var camposNaTela = (await Js(j, "document.querySelectorAll('section.folha [data-campo]').length")).GetInt32();
            p["campos_marcados_na_tela"] = camposNaTela;
            // Duplo clique não edita mais na folha: abre a janela com o foco no campo.
            await GarantirTecladoAsync(j);
            await CliqueAsync(j, ponto, cliques: 2);
            await Esperar(500);
            var naoEditaNaFolha = !(await Js(j, "!!document.querySelector('[data-pmvni-editando]')")).GetBoolean();
            var abriu = naoEditaNaFolha && j.JanelaGrupoAberta;
            p["duplo_clique_nao_edita_na_folha"] = naoEditaNaFolha;
            // Digitar na caixa não aplica: fica pendente até o ✓.
            var caixa = j.CaixaDaJanela("verificacao") ?? throw new InvalidOperationException("a janela não tem a caixa da verificação");
            caixa.Text = NovaVerificacao;   // o TextChanged do WinUI chega depois: espera a pendência
            var pendenteAntes = await EsperarAteAsync(() => Task.FromResult(j.PendenciasDaJanela == 1), 3000)
                && DadosEfetivos.TextoEfetivo(proj, item, "verificacao") != NovaVerificacao;
            p["digitar_fica_pendente"] = pendenteAntes;
            await j.ValidarNaJanelaAsync("verificacao");
            var efetivo = DadosEfetivos.TextoEfetivo(proj, item, "verificacao");
            p["validar_aplica"] = efetivo == NovaVerificacao && j.PendenciasDaJanela == 0;
            var folhas = await j.Documento!.TextoPorFolhaAsync();
            var html = j.Aberto!.Preparado.Render.Html;
            p["erros_da_edicao"] = new JsonArray(j.UltimosErros.Select(e => (JsonNode)e).ToArray());
            p["modelo_tem_o_texto_novo"] = efetivo == NovaVerificacao;
            p["folhas_tem_o_texto_novo"] = folhas.Any(f => f.Contains(NovaVerificacao, StringComparison.Ordinal));
            // Só o atributo data-campo (a tela o põe); o data-campo-diagrama dos campos do diagrama vem do kit no HTML preparado (desde 2026-11-26).
            p["data_campo_fora_do_html_preparado"] = !System.Text.RegularExpressions.Regex.IsMatch(html, @"\sdata-campo=");
            p["estado_de_gravacao"] = j.TextoEstadoAtual;
            p["lista_marca_alterado"] = j.Itens.FirstOrDefault(i => i.Ref == item.Id)?.Alterado == true;
            // F2: abre a janela (não edita na folha).
            await j.FecharJanelaGrupoAsync();
            await j.ExecutarComandoAsync(ComandosApp.InicioEditarTexto);
            var f2Abre = j.JanelaGrupoAberta && !(await Js(j, "!!document.querySelector('[data-pmvni-editando]')")).GetBoolean();
            p["f2_abre_a_janela"] = f2Abre;
            // Fechar com edição pendente pergunta; "Descartar" fecha sem aplicar.
            var tituloAntes = DadosEfetivos.TextoEfetivo(proj, item, "titulo");
            j.CaixaDaJanela("titulo")!.Text = "Título descartado pelo roteiro";
            await EsperarAteAsync(() => Task.FromResult(j.PendenciasDaJanela == 1), 3000);
            var feitasAntes = perguntas.Feitas.Count;
            perguntas.Fechamento = RespostaFechamento.Descartar;
            var fechou = await j.FecharJanelaGrupoAsync();
            perguntas.Fechamento = RespostaFechamento.Validar;
            var descartou = fechou && !j.JanelaGrupoAberta && perguntas.Feitas.Skip(feitasAntes).Contains("fechamento 1")
                && DadosEfetivos.TextoEfetivo(proj, item, "titulo") == tituloAntes && j.PendenciasDaJanela == 0;
            p["fechar_com_pendencia_pergunta_e_descarta"] = descartou;
            await j.SelecionarAsync(item.Id);
            j.AbrirJanelaGrupo();

            // Auditoria final (28/11/2026): com edição não validada, "Voltar" impede fechar o relatório, criar item e ir ao próximo; o ✓
            // recusado e o Original ⇄ não apagam o texto digitado.
            async Task<bool> Pendente(string campo, string texto)
            {
                j.CaixaDaJanela(campo)!.Text = texto;
                return await EsperarAteAsync(() => Task.FromResult(j.PendenciasDaJanela == 1), 3000);
            }
            await Pendente("verificacao", "Verificação pendente do roteiro (auditoria).");
            perguntas.Fechamento = RespostaFechamento.Voltar;
            var totalItens = proj.Incluidos.Count;
            var fechouComVoltar = await j.FecharSessaoAsync();
            await j.ExecutarComandoAsync(ComandosApp.InicioNovoItem);
            await j.ExecutarComandoAsync(ComandosApp.InicioItemProximo);
            var voltarSegura = !fechouComVoltar && j.Sessao is not null && proj.Incluidos.Count == totalItens && j.Selecionado == item.Id
                && j.PendenciasDaJanela == 1 && j.CaixaDaJanela("verificacao")?.Text == "Verificação pendente do roteiro (auditoria).";
            p["voltar_segura_fechar_novo_item_e_proximo"] = voltarSegura;
            await j.ExecutarComandoAsync(ComandosApp.InicioOriginal);
            var originalMantem = j.CaixaDaJanela("verificacao")?.Text == "Verificação pendente do roteiro (auditoria).";
            await j.ExecutarComandoAsync(ComandosApp.InicioOriginal);
            p["original_mantem_o_texto_pendente"] = originalMantem;
            perguntas.Fechamento = RespostaFechamento.Descartar;
            await j.FecharJanelaGrupoAsync();
            j.AbrirJanelaGrupo();
            await Pendente("verificacao", "   ");
            await j.ValidarNaJanelaAsync("verificacao");
            var recusadoMantem = j.UltimosErros.Count > 0 && j.PendenciasDaJanela == 1 && j.CaixaDaJanela("verificacao")?.Text == "   "
                && DadosEfetivos.TextoEfetivo(proj, item, "verificacao") == NovaVerificacao;
            p["validar_recusado_mantem_o_texto"] = recusadoMantem;
            await j.FecharJanelaGrupoAsync();
            perguntas.Fechamento = RespostaFechamento.Validar;
            j.AbrirJanelaGrupo();
            var auditoriaOk = voltarSegura && originalMantem && recusadoMantem;
            p["ok"] = j.Selecionado == item.Id && j.TextoPropriedadesTitulo == "ITEM 03 · ANÁLISE" && camposNaTela > 0 && abriu && pendenteAntes
                && efetivo == NovaVerificacao && p["folhas_tem_o_texto_novo"]!.GetValue<bool>() && p["data_campo_fora_do_html_preparado"]!.GetValue<bool>()
                && j.TextoEstadoAtual == "Não salvo" && p["lista_marca_alterado"]!.GetValue<bool>() && f2Abre && descartou && auditoriaOk;
            await CapturarXamlAsync(j.ElementoRaiz, Path.Combine(pasta, "13-janela-xaml-propriedades.png"));
            await CapturarWebAsync(j, Path.Combine(pasta, "13-tela-editado.png"));
        });

        await Passo("14_situacao_e_justificativa", async p =>
        {
            var s = j.Sessao ?? throw new InvalidOperationException("nenhum relatório aberto");
            var item = s.Revisao.Projeto.Item(id3 ?? throw new InvalidOperationException("passo 13 não rodou"))!;
            var original = item.Situacao.Original!.GetValue<string>();
            // 28/11/2026: mudar a situação não exige justificativa; a exportação continua liberada e a Conferência não acusa.
            await j.AplicarAsync(new DefinirSituacao(item.Id, "ATENDE"));
            var semJustificativa = $"ITEM 03: a situação mudou de {Pmvni.Composicao.Kit.Situacoes.Sit[original].Texto} para ATENDE sem justificativa";
            var erros = j.Aberto!.Preparado.ErrosFinais;
            p["erros_finais"] = new JsonArray(erros.Select(e => (JsonNode)e).ToArray());
            var habilitadoSem = j.ExportarHabilitado;
            p["exportar_habilitado_sem_justificativa"] = habilitadoSem;
            var conferencia = j.TextoConferencia();
            p["conferencia_sem_erro_de_justificativa"] = !conferencia.Contains(semJustificativa, StringComparison.Ordinal);
            p["janela_mostra_a_situacao"] = j.JanelaGrupoAberta && j.Selecionado == item.Id;
            // A justificativa continua opcional (é a instrução da IA do grupo inteiro).
            await j.AplicarAsync(new DefinirJustificativa(item.Id, Justificativa));
            p["erros_finais_com_justificativa"] = j.Aberto!.Preparado.ErrosFinais.Count;
            p["ok"] = erros.Count == 0 && habilitadoSem && p["conferencia_sem_erro_de_justificativa"]!.GetValue<bool>()
                && j.Aberto!.Preparado.ErrosFinais.Count == 0 && j.ExportarHabilitado && item.Situacao.Justificativa == Justificativa;
        });

        await Passo("15_excluir_e_marca", async p =>
        {
            var s = j.Sessao ?? throw new InvalidOperationException("nenhum relatório aberto");
            var proj = s.Revisao.Projeto;
            var antes = proj.Incluidos.Count;
            var quinto = proj.Incluidos[4];
            var sexto = proj.Incluidos[5];
            id5 = quinto.Id;
            await j.SelecionarAsync(quinto.Id);
            p["rotulo_antes"] = j.RotuloExcluirRestaurar;
            await j.ExecutarComandoAsync(ComandosApp.InicioExcluirRestaurar);
            p["itens_incluidos"] = proj.Incluidos.Count;
            var rotuloDoSexto = await Js(j, $"(() => {{ const e = document.querySelector('section.folha .card[data-ref=\"{sexto.Id}\"] .ct span.id'); return e ? e.textContent : null; }})()");
            p["rotulo_do_antigo_06"] = rotuloDoSexto.ValueKind == JsonValueKind.String ? rotuloDoSexto.GetString() : null;
            p["aba_excluidos"] = j.TextoAbaExcluidos;
            p["linhas_excluidos"] = j.LinhasExcluidos;
            p["rotulo_depois"] = j.RotuloExcluirRestaurar;
            var marcas = await Js(j, "(() => { const b = [...document.querySelectorAll('#pmvni-camada .pmvni-marca-excl')]; return { n: b.length, textos: b.map(x => x.textContent), dentroDeFolha: b.some(x => !!x.closest('section.folha')) }; })()");
            p["marcas_de_excluido"] = JsonNode.Parse(marcas.GetRawText());
            var textos = marcas.GetProperty("textos").EnumerateArray().Select(x => x.GetString()).ToList();
            p["ok"] = proj.Incluidos.Count == antes - 1 && p["rotulo_do_antigo_06"]?.GetValue<string>() == "ITEM 05"
                && j.TextoAbaExcluidos == "Excluídos (1)" && j.LinhasExcluidos == 1 && textos.Contains("ITEM EXCLUÍDO 05")
                && !marcas.GetProperty("dentroDeFolha").GetBoolean() && j.RotuloExcluirRestaurar == "Restaurar item";
            await CapturarWebAsync(j, Path.Combine(pasta, "15-tela-excluido.png"));
        });

        await Passo("16_desfazer_refazer", async p =>
        {
            // Quatro comandos desde a importação (edição, situação, justificativa, exclusão): desfazer 4× volta ao plano da importação.
            var s = j.Sessao ?? throw new InvalidOperationException("nenhum relatório aberto");
            var depoisDosComandos = j.Aberto!.Composicao.Plano.ParaJson();
            for (var k = 0; k < 4; k++) await j.ExecutarComandoAsync(ComandosApp.EditarDesfazer);
            var voltou = j.Aberto!.Composicao.Plano.ParaJson() == planoDaImportacao;
            p["plano_igual_ao_da_importacao"] = voltou;
            p["itens_incluidos_desfeito"] = s.Revisao.Projeto.Incluidos.Count;
            var podeDesfazerMais = s.Revisao.PodeDesfazer;
            p["pode_desfazer_mais"] = podeDesfazerMais;
            var item3 = s.Revisao.Projeto.Item(id3!)!;
            var semRevisao = item3.Situacao.Revisada is null && item3.Campos.Values.All(c => c.Revisado is null) && item3.Situacao.Justificativa is null;
            p["item_03_sem_revisao_depois_de_desfazer"] = semRevisao;
            p["item_03_depois_de_desfazer"] = $"revisada={item3.Situacao.Revisada ?? "null"}; justificativa={item3.Situacao.Justificativa ?? "null"}; campos revisados={item3.Campos.Count(c => c.Value.Revisado is not null)}";
            for (var k = 0; k < 4; k++) await j.ExecutarComandoAsync(ComandosApp.EditarRefazer);
            var refeito = j.Aberto!.Composicao.Plano.ParaJson() == depoisDosComandos;
            p["plano_refeito_igual"] = refeito;
            var registros = s.Revisao.HistoricoCompleto;
            p["registros_desfeito"] = registros.Count(r => r.Tipo == "desfeito");
            p["registros_refeito"] = registros.Count(r => r.Tipo == "refeito");
            p["historico_na_tela"] = new JsonArray(j.LinhasHistorico.Take(3).Select(l => (JsonNode)l).ToArray());
            p["linhas_do_historico"] = $"{j.LinhasHistorico.Count} na tela, {registros.Count} no histórico";
            p["item_05_excluido_de_novo"] = s.Revisao.Projeto.Item(id5!)!.Incluido == false;
            p["ok"] = voltou && !podeDesfazerMais && semRevisao && refeito && s.Revisao.Projeto.Item(id5!)!.Incluido == false
                && registros.Count(r => r.Tipo == "desfeito") == 4 && registros.Count(r => r.Tipo == "refeito") == 4
                && j.LinhasHistorico.Count == registros.Count && j.LinhasHistorico[0].Contains("Refeito: ", StringComparison.Ordinal);
        });

        await Passo("17_salvar_reabrir_exportar", async p =>
        {
            var s = j.Sessao ?? throw new InvalidOperationException("nenhum relatório aberto");
            // Ctrl+S com o foco nas folhas: a página repassa o atalho (mensagem "atalho") e a janela salva.
            await GarantirTecladoAsync(j);
            await TeclaAsync(j, "s", "KeyS", 83, 2);
            var salvou = await EsperarAteAsync(() => Task.FromResult(s.Estado == EstadoGravacao.Salvo), 10000);
            p["ctrl_s_salvou"] = salvou;
            var registrosAntes = s.Revisao.HistoricoCompleto.Count;
            if (!await j.FecharSessaoAsync()) throw new InvalidOperationException("não fechou");
            if (!await j.AbrirPacoteAsync(pacoteLongo)) throw new InvalidOperationException("não reabriu o longo: " + j.InfoMensagem.Message);
            var proj = j.Sessao!.Revisao.Projeto;
            var item3 = proj.Item(id3!)!;
            var reaberto = proj.Item(id5!)!.Incluido == false && item3.Situacao.Revisada == "ATENDE" && item3.Situacao.Justificativa == Justificativa
                && DadosEfetivos.TextoEfetivo(proj, item3, "verificacao") == NovaVerificacao;
            p["alteracoes_reabertas"] = reaberto;
            var historico = j.Sessao.Revisao.HistoricoCompleto;
            var porN = historico.ToDictionary(r => r.N);
            var desfeitosRefeitos = historico.Where(r => r.Tipo is "desfeito" or "refeito").ToList();
            var refsValidas = desfeitosRefeitos.All(r => r.Ref is { } n && porN.TryGetValue(n, out var o) && o.Tipo is not ("desfeito" or "refeito")
                && r.Depois is JsonObject d && d["tipo"]?.GetValue<string>() == o.Tipo);
            p["registros_no_pacote"] = historico.Count;
            p["desfeitos_e_refeitos_com_ref"] = refsValidas && desfeitosRefeitos.Count == 8;
            var historicoReaberto = historico.Count == registrosAntes;
            var pdf = Path.Combine(pasta, "longo-revisado.pdf");
            File.Delete(pdf);
            // A conferência do kit exige corrigir as indicações que ainda citam o antigo ITEM 05.
            var (exportouComCitacao, _, recusa, _) = await j.ExportarParaAsync(pdf);
            var recusouCitacoes = !exportouComCitacao && !File.Exists(pdf) && recusa is not null
                && Enumerable.Range(3, 3).All(n => recusa.Contains($"Figura {n} (indicação ", StringComparison.Ordinal))
                && recusa.Split("cita o item excluído que era o item 05", StringSplitOptions.None).Length == 4;
            p["recusou_citacoes_ao_item_excluido"] = recusouCitacoes;
            var citacoes = CamadaFiguras.Inicial(proj)
                .SelectMany(f => f.Marcacoes.Select(m => (Figura: f.Id, Marcacao: m.Id, Itens: CamadaFiguras.ItensCitados(m.Itens))))
                .Where(m => m.Itens.Contains(id5!)).ToArray();
            // Neste cenário fictício o revisor atribui as três indicações ao ITEM 03 revisado.
            // As marcações gravadas no raster mantêm o número e recebem o vínculo pela legenda.
            foreach (var (figura, marcacao, itens) in citacoes)
                await j.AplicarAsync(new VincularItens(figura, marcacao, itens.Select(id => id == id5 ? id3! : id).Distinct().ToArray()));
            p["indicacoes_corrigidas"] = citacoes.Length;
            await j.ExecutarComandoAsync(ComandosApp.ArquivoSalvar);
            if (!await j.FecharSessaoAsync() || !await j.AbrirPacoteAsync(pacoteLongo))
                throw new InvalidOperationException("Não reabriu o pacote depois de corrigir as indicações.");
            var (ok, x, erro, _) = await j.ExportarParaAsync(pdf);
            if (!ok || x is null) throw new InvalidOperationException("exportação falhou: " + erro);
            var info = InfoPdf.Ler(await File.ReadAllBytesAsync(pdf));
            p["paginas_do_pdf"] = info.Paginas;
            p["folhas_na_tela"] = j.Aberto!.Composicao.Folhas;
            p["ok"] = salvou && reaberto && historicoReaberto && refsValidas && desfeitosRefeitos.Count == 8 && recusouCitacoes && citacoes.Length == 3
                && info.Paginas == j.Aberto.Composicao.Folhas && x.Plano.ParaJson() == j.Aberto.Composicao.Plano.ParaJson();
        });

        await Passo("18_menu_de_contexto_e_atalhos", async p =>
        {
            var s = j.Sessao ?? throw new InvalidOperationException("nenhum relatório aberto");
            var proj = s.Revisao.Projeto;
            var alvo = proj.Incluidos[9];
            // Botão direito (CDP) sobre o ITEM 10: menuContexto → MenuFlyout com as ações do item.
            await CliqueAsync(j, await PontoDoCampoAsync(j, alvo.Id, "titulo"), botao: "right");
            var abriu = await EsperarAteAsync(() => Task.FromResult(j.UltimoMenuContexto is { IsOpen: true }), 3000);
            var menu = j.UltimoMenuContexto;
            p["menu_aberto"] = abriu;
            p["menu_entradas"] = new JsonArray((menu?.Items ?? []).Select(i => (JsonNode)(i switch
            {
                Microsoft.UI.Xaml.Controls.MenuFlyoutSubItem sub => sub.Text + " ▸",
                Microsoft.UI.Xaml.Controls.MenuFlyoutItem mi => mi.Text,
                _ => i.GetType().Name,
            })).ToArray());
            var acoesEsperadas = new[] { "Situação ▸", "Editar…", "Excluir item", "Novo item abaixo", "Original" };
            var acoesDoItem = ((JsonArray)p["menu_entradas"]!).Select(item => item!.GetValue<string>()).ToHashSet();
            var entradasConferem = acoesEsperadas.All(acoesDoItem.Contains);
            menu?.Hide();
            p["selecionado_pelo_menu"] = j.Selecionado == alvo.Id;
            await Esperar(300);

            // Delete nas folhas (mensagem "atalho"): exclui o selecionado.
            var antes = proj.Incluidos.Count;
            await GarantirTecladoAsync(j);
            await TeclaAsync(j, "Delete", "Delete", 46);
            var excluiu = await EsperarAteAsync(() => Task.FromResult(proj.Incluidos.Count == antes - 1 && !j.Ocupado && !j.Aplicando), 6000);
            p["delete_excluiu"] = excluiu;
            p["selecionado_depois_do_delete"] = j.Selecionado == alvo.Id;
            // Alt+↓: o próximo incluído depois do excluído.
            var proximo = proj.Incluidos.First(i => i.Ordem > alvo.Ordem).Id;
            await TeclaAsync(j, "ArrowDown", "ArrowDown", 40, 1);
            var foi = await EsperarAteAsync(() => Task.FromResult(j.Selecionado == proximo), 3000);
            p["alt_seta_seleciona_o_proximo"] = foi;
            p["selecionado_depois_de_alt_seta"] = j.Selecionado == alvo.Id ? "o excluído" : j.Selecionado == proximo ? "o próximo" : j.Selecionado ?? "nenhum";
            await j.ExecutarComandoAsync(ComandosApp.EditarDesfazer);
            p["desfeito_o_delete"] = proj.Item(alvo.Id)!.Incluido;

            // Marca "ITEM EXCLUÍDO 05": clique abre o flyout com o título e Restaurar.
            var botao = await Js(j, "(() => { const b = document.querySelector('#pmvni-camada .pmvni-marca-excl'); if (!b) return null; b.scrollIntoView({ block: 'center', behavior: 'instant' }); const r = b.getBoundingClientRect(); return { x: r.left + r.width / 2, y: r.top + r.height / 2 }; })()");
            var flyout = false;
            if (botao.ValueKind == JsonValueKind.Object)
            {
                await Esperar(200);
                botao = await Js(j, "(() => { const r = document.querySelector('#pmvni-camada .pmvni-marca-excl').getBoundingClientRect(); return { x: r.left + r.width / 2, y: r.top + r.height / 2 }; })()");
                await CliqueAsync(j, (botao.GetProperty("x").GetDouble(), botao.GetProperty("y").GetDouble()));
                flyout = await EsperarAteAsync(() => Task.FromResult(j.UltimoFlyoutExcluido is { IsOpen: true }), 3000);
                j.UltimoFlyoutExcluido?.Hide();
            }
            p["flyout_do_excluido"] = flyout;

            // Revisão e Exibir: Somente alterados filtra a lista; Marcas tira e põe a camada; Propriedades recolhe.
            await j.ExecutarComandoAsync(ComandosApp.RevisaoSomenteAlterados);
            var itensFiltrados = j.Itens.Where(i => !i.Secao).ToList();
            var filtra = itensFiltrados.Count > 0 && itensFiltrados.All(i => i.Alterado);
            await j.ExecutarComandoAsync(ComandosApp.RevisaoSomenteAlterados);
            await j.ExecutarComandoAsync(ComandosApp.RevisaoMarcas);
            await Esperar(300);
            var semMarcas = !(await Js(j, "!!document.getElementById('pmvni-camada')")).GetBoolean();
            var chaveDosAjustesAcompanha = !j.AjustesPagina.AlternarMarcas.IsOn;   // revisão I2: a chave dos Ajustes segue a faixa
            await j.ExecutarComandoAsync(ComandosApp.RevisaoMarcas);
            await Esperar(300);
            var comMarcas = (await Js(j, "!!document.getElementById('pmvni-camada')")).GetBoolean();
            if (!j.PropriedadesVisivel) j.AbrirJanelaGrupo();   // 28/11/2026: o comando abre e fecha a janela do grupo selecionado
            await j.ExecutarComandoAsync(ComandosApp.ExibirPropriedades);
            var recolheu = !j.PropriedadesVisivel;
            await j.ExecutarComandoAsync(ComandosApp.ExibirPropriedades);
            p["somente_alterados_filtra"] = filtra;
            chaveDosAjustesAcompanha &= j.AjustesPagina.AlternarMarcas.IsOn;
            p["marcas_alternam"] = semMarcas && comMarcas;
            p["marcas_na_chave_dos_ajustes"] = chaveDosAjustesAcompanha;
            p["propriedades_recolhe"] = recolheu && j.PropriedadesVisivel;
            p["aceleradores_de_teclado"] = j.AceleradoresDeTeclado;
            var sem = j.AtalhosSemManipulador();
            p["atalhos_sem_manipulador"] = new JsonArray(sem.Select(x => (JsonNode)x).ToArray());
            p["comandos_sem_manipulador"] = new JsonArray(j.ComandosSemManipulador().Select(x => (JsonNode)x).ToArray());
            // Auditoria M2: Ctrl+3 com o foco nas folhas (a página repassa a tecla) leva a Processos; Ctrl+1 (atalho da janela) volta.
            await GarantirTecladoAsync(j);
            await TeclaAsync(j, "3", "Digit3", 51, 2);
            var foiAProcessos = await EsperarAteAsync(() => Task.FromResult(j.ModuloAtual == Modulo.Processos), 5000);
            await j.ExecutarComandoAsync(ComandosApp.ModuloRelatorios);
            var voltou = await EsperarAteAsync(() => Task.FromResult(j.ModuloAtual == Modulo.Relatorios && j.TrilhoAtual.Ativo == Modulo.Relatorios), 5000);
            p["ctrl_3_da_pagina_leva_a_processos"] = foiAProcessos;
            p["ctrl_1_volta_a_relatorios"] = voltou;
            p["ok"] = abriu && entradasConferem && j.Selecionado is not null && excluiu && foi && proj.Item(alvo.Id)!.Incluido && flyout
                && filtra && semMarcas && comMarcas && chaveDosAjustesAcompanha && recolheu && j.PropriedadesVisivel && sem.Count == 0 && j.ComandosSemManipulador().Count == 0
                && foiAProcessos && voltou;
        });

        await Passo("19_latencia", async p =>
        {
            // Mediana de 5 comandos no longo (situação de um item, cada vez outra); só registra (meta 1,5 s, desenho §8.4).
            var s = j.Sessao ?? throw new InvalidOperationException("nenhum relatório aberto");
            var item = s.Revisao.Projeto.Incluidos[19];
            var medidas = new List<long>();
            var registros = s.Revisao.HistoricoCompleto.Count;
            for (var k = 0; k < 5; k++)
            {
                var atual = item.Situacao.Revisada ?? item.Situacao.Original!.GetValue<string>();
                var ordem = Faixas.OrdemSituacoes.ToList();
                await j.AplicarAsync(new DefinirSituacao(item.Id, ordem[(ordem.IndexOf(atual) + 1) % ordem.Count]));
                medidas.Add(j.UltimaLatenciaMs);
            }
            var aplicados = s.Revisao.HistoricoCompleto.Count - registros;
            for (var k = 0; k < aplicados; k++) await j.ExecutarComandoAsync(ComandosApp.EditarDesfazer);
            var ordenadas = medidas.Order().ToList();
            p["medidas_ms"] = new JsonArray(medidas.Select(m => (JsonNode)m).ToArray());
            p["latencia_ms"] = ordenadas[ordenadas.Count / 2];
            p["meta_ms"] = 1500;
            p["dentro_da_meta"] = ordenadas[ordenadas.Count / 2] <= 1500;
            p["ok"] = aplicados == 5;
        });

        await Passo("20_comandos_em_sequencia", async p =>
        {
            // Justificativa (como ao sair da caixa) e, sem esperar, Situação e Excluir pela faixa; depois uma situação e, sem esperar, um
            // "editar" da página. Nada é descartado: tudo entra na fila e é aplicado na ordem, cada um testado contra o projeto de então.
            var s = j.Sessao ?? throw new InvalidOperationException("nenhum relatório aberto");
            var proj = s.Revisao.Projeto;
            var item = proj.Incluidos[10];
            var outro = proj.Incluidos[11];
            await j.SelecionarAsync(item.Id);
            var registros = s.Revisao.HistoricoCompleto.Count;
            var atual = item.Situacao.Revisada ?? item.Situacao.Original!.GetValue<string>();
            var nova = Faixas.OrdemSituacoes.First(c => c != atual);
            var t1 = j.AplicarAsync(new DefinirJustificativa(item.Id, "Justificativa digitada antes de mudar a situação."));
            var t2 = j.ExecutarComandoAsync(ComandosApp.ComandoDaSituacao(nova));
            var t3 = j.ExecutarComandoAsync(ComandosApp.InicioExcluirRestaurar);
            p["na_fila_ao_mesmo_tempo"] = j.ComandosNaFila;
            await Task.WhenAll(t1, t2, t3);
            var tipos = s.Revisao.HistoricoCompleto.Skip(registros).Select(r => r.Tipo).ToList();
            p["registros_em_ordem"] = new JsonArray(tipos.Select(t => (JsonNode)t).ToArray());
            var primeiros = tipos.SequenceEqual(["DefinirJustificativa", "DefinirSituacao", "Excluir"])
                && item.Situacao.Revisada == nova && item.Situacao.Justificativa is not null && !item.Incluido;

            var atualOutro = outro.Situacao.Revisada ?? outro.Situacao.Original!.GetValue<string>();
            var novaOutro = Faixas.OrdemSituacoes.First(c => c != atualOutro);
            const string TextoNaFila = "Texto digitado no A4 enquanto outra alteração era aplicada.";
            var t4 = j.AplicarAsync(new DefinirSituacao(outro.Id, novaOutro));
            var t5 = j.EditarTextoAsync(outro.Id, "providencia", TextoNaFila);
            await Task.WhenAll(t4, t5);
            var depois = s.Revisao.HistoricoCompleto.Skip(registros).Select(r => r.Tipo).ToList();
            var edicaoEntrou = outro.Situacao.Revisada == novaOutro && DadosEfetivos.TextoEfetivo(proj, outro, "providencia") == TextoNaFila
                && depois.Skip(3).SequenceEqual(["DefinirSituacao", "DefinirCampo"]);
            var folhas = await j.Documento!.TextoPorFolhaAsync();
            p["edicao_durante_outra_entrou"] = edicaoEntrou;
            p["tela_tem_o_texto"] = folhas.Any(f => f.Contains(TextoNaFila, StringComparison.Ordinal));
            var aplicados = s.Revisao.HistoricoCompleto.Count - registros;
            for (var k = 0; k < aplicados; k++) await j.ExecutarComandoAsync(ComandosApp.EditarDesfazer);
            p["desfeito_tudo"] = item.Incluido && item.Situacao.Revisada is null && outro.Situacao.Revisada is null
                && outro.Campos["providencia"].Revisado is null;
            p["ok"] = primeiros && edicaoEntrou && p["tela_tem_o_texto"]!.GetValue<bool>() && aplicados == 5 && p["desfeito_tudo"]!.GetValue<bool>();
        });

        // ---------- Tarefa 10: salvamento automático, gravação que falha, recuperação, trava e conflito (no curto) ----------
        var pacoteAuto = Path.Combine(pasta, "curto-auto.rpmvni");
        var raizDados = PastaDados.Raiz;
        string SituacaoEfetiva(ItemRevisao it) => it.Situacao.Revisada ?? it.Situacao.Original!.GetValue<string>();

        await Passo("21_autosave", async p =>
        {
            if (!await j.ImportarParaAsync(Path.Combine(corpus, "curto.json"), pacoteAuto)) throw new InvalidOperationException("não importou: " + j.InfoMensagem.Message);
            var s = j.Sessao!;
            var item = s.Revisao.Projeto.Incluidos[0];
            var nova = Faixas.OrdemSituacoes.First(c => c != SituacaoEfetiva(item));
            var relogio = System.Diagnostics.Stopwatch.StartNew();
            await j.AplicarAsync(new DefinirSituacao(item.Id, nova));
            var reg = s.Revisao.HistoricoCompleto[^1];
            p["estado_depois_do_comando"] = j.TextoEstadoAtual;
            var naoSalvo = s.Estado == EstadoGravacao.NaoSalvo;
            p["diario_tem_o_registro"] = Diario.Ler(raizDados, pacoteAuto, s.Disco.Sha256)?.Registros.Any(r => r.N == reg.N) == true;
            var salvou = await EsperarAteAsync(() => Task.FromResult(s.Estado == EstadoGravacao.Salvo), 25000);
            var segundos = relogio.Elapsed.TotalSeconds;
            p["salvo_sozinho_em_s"] = Math.Round(segundos, 1);
            p["estado_de_gravacao"] = j.TextoEstadoAtual;
            var lido = Pacote.Ler(pacoteAuto);
            p["pacote_tem_o_registro"] = lido.Conteudo.Historico.Any(r => r.N == reg.N && r.Tipo == reg.Tipo);
            var linhas = LinhasDoDiario(Diario.CaminhoDe(raizDados, pacoteAuto));
            p["linhas_do_diario"] = linhas.Length;
            var soCabecalho = linhas.Length == 1 && linhas[0].Contains("\"cabecalho\"", StringComparison.Ordinal) && linhas[0].Contains(lido.Disco.Sha256, StringComparison.Ordinal);
            p["diario_so_com_o_cabecalho_do_sha_novo"] = soCabecalho;
            p["ok"] = naoSalvo && p["diario_tem_o_registro"]!.GetValue<bool>() && salvou && segundos >= 14 && j.TextoEstadoAtual.StartsWith("Salvo ", StringComparison.Ordinal)
                && p["pacote_tem_o_registro"]!.GetValue<bool>() && soCabecalho;
        });

        await Passo("22_gravacao_falha_sem_perder", async p =>
        {
            var s = j.Sessao ?? throw new InvalidOperationException("nenhum relatório aberto");
            var item = s.Revisao.Projeto.Incluidos[0];
            var antes = await File.ReadAllBytesAsync(pacoteAuto);
            await j.AplicarAsync(new DefinirJustificativa(item.Id, "Justificativa gravada depois de soltar o arquivo."));
            var reg = s.Revisao.HistoricoCompleto[^1];
            bool gravouPreso, igual, erroVisivel, naoSalvo, diarioTem, semTmp;
            // O roteiro segura o arquivo (como o OneDrive ou o antivírus): a gravação falha antes da troca.
            using (var preso = new FileStream(pacoteAuto, FileMode.Open, FileAccess.Read, FileShare.None))
            {
                gravouPreso = await j.GravarAgoraAsync();
                naoSalvo = j.TextoEstadoAtual == "Não salvo";
                erroVisivel = j.InfoMensagem.IsOpen && j.InfoMensagem.Severity == Microsoft.UI.Xaml.Controls.InfoBarSeverity.Error;
                p["mensagem_de_erro"] = j.InfoMensagem.Title + ": " + j.InfoMensagem.Message;
                // Onda 1, item 7: o texto do .NET em inglês (com o caminho inteiro) nunca chega ao aviso.
                p["mensagem_em_portugues"] = j.InfoMensagem.Message.Contains("está em uso por outro programa", StringComparison.Ordinal)
                    && !j.InfoMensagem.Message.Contains("process", StringComparison.OrdinalIgnoreCase) && !j.InfoMensagem.Message.Contains(pasta, StringComparison.OrdinalIgnoreCase);
                using var ms = new MemoryStream();
                preso.CopyTo(ms);
                igual = ms.ToArray().AsSpan().SequenceEqual(antes);
                semTmp = !File.Exists(pacoteAuto + ".tmp");
                diarioTem = Diario.Ler(raizDados, pacoteAuto, s.Disco.Sha256)?.Registros.Any(r => r.N == reg.N) == true;
            }
            p["gravou_com_o_arquivo_preso"] = gravouPreso;
            p["estado_nao_salvo"] = naoSalvo;
            p["infobar_de_erro"] = erroVisivel;
            p["pacote_em_disco_igual_ao_de_antes"] = igual;
            p["sem_tmp_deixado"] = semTmp;
            p["diario_tem_o_registro"] = diarioTem;
            var gravouSolto = await j.GravarAgoraAsync();
            var lido = Pacote.Ler(pacoteAuto);
            p["solto_grava"] = gravouSolto;
            p["estado_de_gravacao"] = j.TextoEstadoAtual;
            p["pacote_tem_o_registro"] = lido.Conteudo.Historico.Any(r => r.N == reg.N);
            p["ok"] = !gravouPreso && naoSalvo && erroVisivel && igual && semTmp && diarioTem && gravouSolto && s.Estado == EstadoGravacao.Salvo
                && p["pacote_tem_o_registro"]!.GetValue<bool>() && p["mensagem_em_portugues"]!.GetValue<bool>();
        });

        await Passo("23_recuperacao_apos_queda", async p =>
        {
            var s = j.Sessao ?? throw new InvalidOperationException("nenhum relatório aberto");
            var proj = s.Revisao.Projeto;
            await j.AplicarAsync(new DefinirCampo(proj.Incluidos[1].Id, "titulo", "Título alterado antes da queda"));
            await j.AplicarAsync(new DefinirCampo(proj.Incluidos[2].Id, "verificacao", "Verificação alterada antes da queda."));
            var projetoAntes = Convert.ToHexString(ProjetoJson.Escrever(proj));
            var registros = s.Revisao.HistoricoCompleto.Count;
            j.SimularQuedaParaRoteiro();
            p["trava_solta"] = !File.Exists(Trava.CaminhoDe(pacoteAuto));
            p["diario_ficou_com"] = Diario.Ler(raizDados, pacoteAuto, EstadoDisco.Ler(pacoteAuto).Sha256)?.Registros.Count ?? 0;
            perguntas.Recuperacao = RespostaRecuperacao.Recuperar;
            var feitas = perguntas.Feitas.Count;
            try
            {
                if (!await j.AbrirPacoteAsync(pacoteAuto)) throw new InvalidOperationException("não reabriu: " + j.InfoMensagem.Message);
            }
            finally { perguntas.Recuperacao = RespostaRecuperacao.Descartar; }
            var pergunta = perguntas.Feitas.Skip(feitas).FirstOrDefault(f => f.StartsWith("recuperar", StringComparison.Ordinal));
            var r = j.Sessao!;
            var mesmo = Convert.ToHexString(ProjetoJson.Escrever(r.Revisao.Projeto)) == projetoAntes;
            p["pergunta"] = pergunta;
            p["mesmo_projeto_json"] = mesmo;
            p["historico_igual"] = r.Revisao.HistoricoCompleto.Count == registros;
            p["estado_de_gravacao"] = j.TextoEstadoAtual;
            p["aviso"] = j.InfoMensagem.Message;
            var diarioNovo = Diario.Ler(raizDados, pacoteAuto, r.Disco.Sha256);
            p["diario_novo_com_os_pendentes"] = diarioNovo?.Registros.Count ?? 0;
            var naoSalvo = r.Estado == EstadoGravacao.NaoSalvo;
            var gravou = await j.GravarAgoraAsync();
            p["gravado_depois"] = gravou;
            p["ok"] = pergunta == "recuperar 2" && mesmo && naoSalvo && p["diario_ficou_com"]!.GetValue<int>() == 2 && p["trava_solta"]!.GetValue<bool>()
                && diarioNovo?.Registros.Count == 2 && p["historico_igual"]!.GetValue<bool>() && gravou;
        });

        await Passo("24_trava_e_somente_leitura", async p =>
        {
            if (!await j.FecharSessaoAsync()) throw new InvalidOperationException("não fechou");
            var trava = Trava.CaminhoDe(pacoteAuto);
            p["trava_solta_ao_fechar"] = !File.Exists(trava);
            var inicio = DateTimeOffset.UtcNow.AddMinutes(-10);
            // Outra instância viva, em outra máquina, com batimento agora.
            EscreverTrava(trava, "OUTRA-MAQUINA", "outro.usuario", 4242, inicio, DateTimeOffset.UtcNow);
            if (!await j.AbrirPacoteAsync(pacoteAuto)) throw new InvalidOperationException("não abriu: " + j.InfoMensagem.Message);
            var s = j.Sessao!;
            var esperado = $"Aberto por outro.usuario em OUTRA-MAQUINA desde {inicio.ToLocalTime():HH:mm}: somente leitura.";
            p["estado_de_gravacao"] = j.TextoEstadoAtual;
            p["aviso"] = j.InfoSomenteLeitura.Message;
            var aviso = j.InfoSomenteLeitura.IsOpen && j.InfoSomenteLeitura.Message == esperado;
            await j.SelecionarAsync(s.Revisao.Projeto.Incluidos[0].Id);
            var excluirSomente = j.FaixaAtual.Habilitado(ComandosApp.InicioExcluirRestaurar);
            var salvarSomente = j.FaixaAtual.Habilitado(ComandosApp.ArquivoSalvar);
            var registros = s.Revisao.HistoricoCompleto.Count;
            await j.ExecutarComandoAsync(ComandosApp.InicioExcluirRestaurar);
            var nadaMudou = s.Revisao.HistoricoCompleto.Count == registros && s.Revisao.Projeto.Incluidos.Count == 3;
            var somenteLeitura = j.TextoEstadoAtual == "Somente leitura";
            p["excluir_habilitado"] = excluirSomente;
            p["salvar_habilitado"] = salvarSomente;
            p["nada_mudou"] = nadaMudou;
            if (!await j.FecharSessaoAsync()) throw new InvalidOperationException("não fechou o somente leitura");
            var doOutro = LerPidDaTrava(trava) == 4242;
            p["trava_do_outro_intacta"] = doOutro;

            // Batimento de 3 min atrás: abandonada, retomada; abre editável.
            EscreverTrava(trava, "OUTRA-MAQUINA", "outro.usuario", 4242, inicio, DateTimeOffset.UtcNow.AddMinutes(-3));
            if (!await j.AbrirPacoteAsync(pacoteAuto)) throw new InvalidOperationException("não abriu: " + j.InfoMensagem.Message);
            var e = j.Sessao!;
            p["estado_com_trava_abandonada"] = j.TextoEstadoAtual;
            await j.SelecionarAsync(e.Revisao.Projeto.Incluidos[0].Id);
            var excluirEditavel = j.FaixaAtual.Habilitado(ComandosApp.InicioExcluirRestaurar);
            var nossa = LerPidDaTrava(trava) == Environment.ProcessId;
            p["excluir_habilitado_editavel"] = excluirEditavel;
            p["trava_retomada_por_este_app"] = nossa;
            var editavel = !e.SomenteLeitura && j.TextoEstadoAtual.StartsWith("Salvo", StringComparison.Ordinal) && excluirEditavel && nossa && !j.InfoSomenteLeitura.IsOpen;

            // Trava perdida com o arquivo aberto (outro programa a apagou): o batimento vira somente leitura; fechar sem salvar guarda a
            // recuperação, e reabrir a oferece.
            const string TituloAntesDePerder = "Título feito antes de perder a trava";
            var alvo = e.Revisao.Projeto.Incluidos[1];
            await j.AplicarAsync(new DefinirCampo(alvo.Id, "titulo", TituloAntesDePerder));
            File.SetAttributes(trava, FileAttributes.Normal);
            File.Delete(trava);
            var bateu = await e.BaterAsync();
            var perdida = !bateu && e.SomenteLeitura && j.TextoEstadoAtual == "Somente leitura" && j.InfoSomenteLeitura.IsOpen
                && j.InfoSomenteLeitura.Message == TextosGravacao.TravaPerdida && !j.FaixaAtual.Habilitado(ComandosApp.InicioExcluirRestaurar);
            p["trava_perdida_vira_somente_leitura"] = perdida;
            // Exportar com alterações que o arquivo não tem (e não pode receber): recusado, apontando Salvar como.
            var pdfSemTrava = Path.Combine(pasta, "curto-auto-sem-trava.pdf");
            File.Delete(pdfSemTrava);
            var (exportouSemTrava, _, erroSemTrava, excSemTrava) = await j.ExportarParaAsync(pdfSemTrava);
            var exportarRecusado = !exportouSemTrava && excSemTrava is ExportacaoDivergenteException && erroSemTrava == TextosGravacao.ExportarSemGravar(false)
                && !File.Exists(pdfSemTrava) && !File.Exists(Exportador.CaminhoReciboDe(pdfSemTrava));
            p["exportar_sem_trava_recusado"] = exportarRecusado;
            p["mensagem_exportar_sem_trava"] = erroSemTrava;
            var feitas = perguntas.Feitas.Count;
            if (!await j.FecharSessaoAsync()) throw new InvalidOperationException("não fechou depois de perder a trava");
            var perguntouAoFechar = perguntas.Feitas.Skip(feitas).Any(f => f.StartsWith("fechar sem gravar", StringComparison.Ordinal));
            p["perguntou_ao_fechar"] = perguntouAoFechar;
            perguntas.Recuperacao = RespostaRecuperacao.Recuperar;
            try { if (!await j.AbrirPacoteAsync(pacoteAuto)) throw new InvalidOperationException("não reabriu: " + j.InfoMensagem.Message); }
            finally { perguntas.Recuperacao = RespostaRecuperacao.Descartar; }
            var pergunta = perguntas.Feitas.Skip(feitas).FirstOrDefault(f => f.StartsWith("recuperar", StringComparison.Ordinal));
            var rec = j.Sessao!;
            var recuperou = pergunta == "recuperar 1" && rec.Estado == EstadoGravacao.NaoSalvo
                && DadosEfetivos.TextoEfetivo(rec.Revisao.Projeto, rec.Revisao.Projeto.Item(alvo.Id)!, "titulo") == TituloAntesDePerder;
            p["recuperou_depois_de_fechar_sem_salvar"] = recuperou;
            var gravou = await j.GravarAgoraAsync();
            p["ok"] = p["trava_solta_ao_fechar"]!.GetValue<bool>() && somenteLeitura && aviso && !excluirSomente && !salvarSomente && nadaMudou && doOutro
                && editavel && perdida && exportarRecusado && perguntouAoFechar && recuperou && gravou;
        });

        await Passo("25_conflito_nao_sobrescreve", async p =>
        {
            var s = j.Sessao ?? throw new InvalidOperationException("nenhum relatório aberto");
            if (s.SomenteLeitura) throw new InvalidOperationException("aberto somente para leitura");
            // Outro programa grava o mesmo pacote depois de aberto.
            var outro = Pacote.Ler(pacoteAuto);
            outro.Conteudo.Projeto.Documento["capa"]!["requerente"] = "OUTRO PROGRAMA GRAVOU DEPOIS DE ABRIR";
            Pacote.Gravar(pacoteAuto, outro.Conteudo, outro.Disco);
            var bytesDoOutro = await File.ReadAllBytesAsync(pacoteAuto);
            const string Titulo = "Título alterado antes do conflito";
            var item = s.Revisao.Projeto.Incluidos[0];
            await j.AplicarAsync(new DefinirCampo(item.Id, "titulo", Titulo));
            var reg = s.Revisao.HistoricoCompleto[^1];
            var gravou = await j.GravarAgoraAsync();
            p["gravou"] = gravou;
            p["estado_de_gravacao"] = j.TextoEstadoAtual;
            var conflito = j.TextoEstadoAtual == "Conflito" && j.InfoConflito.IsOpen;
            p["infobar_conflito"] = j.InfoConflito.IsOpen;
            var intacto = (await File.ReadAllBytesAsync(pacoteAuto)).AsSpan().SequenceEqual(bytesDoOutro);
            p["disco_com_os_bytes_do_outro"] = intacto;
            var pdf = Path.Combine(pasta, "curto-auto-conflito.pdf");
            File.Delete(pdf);
            var (exportou, _, erroExportar, excecao) = await j.ExportarParaAsync(pdf);
            var exportarRecusa = !exportou && excecao is ExportacaoDivergenteException && !File.Exists(pdf) && erroExportar == TextosGravacao.ExportarSemGravar(true);
            p["exportar_recusa"] = exportarRecusa;
            p["erro_ao_exportar"] = erroExportar;

            var copiou = await j.SalvarCopiaDeConflitoAsync();
            var copia = s.Caminho;
            var lidaCopia = Pacote.Ler(copia);
            var copiaConfere = copiou && !string.Equals(copia, pacoteAuto, StringComparison.OrdinalIgnoreCase)
                && Path.GetFileName(copia).StartsWith("curto-auto (cópia ", StringComparison.OrdinalIgnoreCase)
                && lidaCopia.Conteudo.Historico.Any(r => r.N == reg.N)
                && DadosEfetivos.TextoEfetivo(lidaCopia.Conteudo.Projeto, lidaCopia.Conteudo.Projeto.Item(item.Id)!, "titulo") == Titulo;
            p["copia"] = Path.GetFileName(copia);
            p["copia_tem_as_alteracoes"] = copiaConfere;
            var originalIntacto = (await File.ReadAllBytesAsync(pacoteAuto)).AsSpan().SequenceEqual(bytesDoOutro);
            p["original_continua_o_do_outro"] = originalIntacto;
            p["estado_depois_da_copia"] = j.TextoEstadoAtual;
            var travas = !File.Exists(Trava.CaminhoDe(pacoteAuto)) && LerPidDaTrava(Trava.CaminhoDe(copia)) == Environment.ProcessId;
            p["trava_passou_para_a_copia"] = travas;
            var copiaOk = copiaConfere && originalIntacto && s.Estado == EstadoGravacao.Salvo && !j.InfoConflito.IsOpen && travas;

            // Recarregar: outro programa muda a cópia; a alteração desta sessão vai para um órfão do diário, nunca é apagada.
            var outra = Pacote.Ler(copia);
            outra.Conteudo.Projeto.Documento["capa"]!["requerente"] = "OUTRO PROGRAMA DE NOVO";
            Pacote.Gravar(copia, outra.Conteudo, outra.Disco);
            await j.AplicarAsync(new DefinirCampo(s.Revisao.Projeto.Incluidos[1].Id, "titulo", "Título que o Recarregar guarda no órfão"));
            var conflitoDeNovo = !await j.GravarAgoraAsync() && s.Estado == EstadoGravacao.Conflito;
            var prefixo = Path.GetFileNameWithoutExtension(Diario.CaminhoDe(raizDados, copia));
            int Orfaos() => Directory.GetFiles(Path.Combine(raizDados, "recuperacao"), prefixo + ".orfao-*").Length;
            var orfaosAntes = Orfaos();
            var recarregou = await j.RecarregarAsync();
            var r = j.Sessao;
            var requerente = r?.Revisao.Projeto.Documento["capa"]?["requerente"]?.GetValue<string>();
            p["recarregou"] = recarregou;
            p["requerente_depois_de_recarregar"] = requerente;
            p["orfao_guardado"] = Orfaos() == orfaosAntes + 1;
            var recarregarOk = conflitoDeNovo && recarregou && requerente == "OUTRO PROGRAMA DE NOVO" && r!.Estado == EstadoGravacao.Salvo
                && Orfaos() == orfaosAntes + 1 && !j.InfoConflito.IsOpen;
            // Fechar em conflito: a pergunta não promete a recuperação (o arquivo é outra versão) e a saída principal é Salvar como cópia.
            var aberto = r!.Caminho;
            var terceiro = Pacote.Ler(aberto);
            terceiro.Conteudo.Projeto.Documento["capa"]!["requerente"] = "OUTRO PROGRAMA PELA TERCEIRA VEZ";
            Pacote.Gravar(aberto, terceiro.Conteudo, terceiro.Disco);
            const string TituloAoFechar = "Título salvo na cópia ao fechar em conflito";
            await j.AplicarAsync(new DefinirCampo(r.Revisao.Projeto.Incluidos[2].Id, "titulo", TituloAoFechar));
            var regFechar = r.Revisao.HistoricoCompleto[^1];
            var conflitoAoFechar = !await j.GravarAgoraAsync() && r.Estado == EstadoGravacao.Conflito;
            var feitas = perguntas.Feitas.Count;
            var copiasAntes = Directory.GetFiles(pasta, Path.GetFileNameWithoutExtension(aberto) + " (cópia *.rpmvni").ToHashSet();
            perguntas.Fechar = RespostaFechar.SalvarCopia;
            bool fechou;
            try { fechou = await j.FecharSessaoAsync(); }
            finally { perguntas.Fechar = RespostaFechar.FecharSemSalvar; }
            var perguntaConflito = perguntas.Feitas.Skip(feitas).FirstOrDefault(f => f.StartsWith("fechar sem gravar", StringComparison.Ordinal));
            var textoConflito = perguntas.Fechamentos.LastOrDefault() ?? "";
            var novaCopia = Directory.GetFiles(pasta, Path.GetFileNameWithoutExtension(aberto) + " (cópia *.rpmvni").Where(c => !copiasAntes.Contains(c)).ToList();
            var copiaAoFechar = novaCopia.Count == 1 && Pacote.Ler(novaCopia[0]).Conteudo.Historico.Any(x => x.N == regFechar.N);
            p["pergunta_ao_fechar_em_conflito"] = perguntaConflito;
            p["texto_ao_fechar_em_conflito"] = textoConflito;
            p["copia_ao_fechar"] = novaCopia.Count == 1 ? Path.GetFileName(novaCopia[0]) : null;
            var fecharOk = conflitoAoFechar && fechou && j.Sessao is null && perguntaConflito?.StartsWith("fechar sem gravar (conflito)", StringComparison.Ordinal) == true
                && !textoConflito.Contains("oferece recuperá-las", StringComparison.Ordinal) && textoConflito.Contains("não serão oferecidas de novo", StringComparison.Ordinal)
                && copiaAoFechar;
            p["fechar_em_conflito_salva_copia"] = fecharOk;
            p["ok"] = !gravou && conflito && intacto && exportarRecusa && copiaOk && recarregarOk && fecharOk;
        });

        // ---------- Tarefa 11: pesquisa, tema, recentes e comparar com o original (no longo e em cópias do curto) ----------
        // O contador de ocorrências é independente da pesquisa da página: texto de cada nó da área útil sem acento nem caixa.
        const string ContadorJs = "((termo) => { const sem = (s) => s.normalize('NFD').replace(/[\\u0300-\\u036f]/g, '').toLowerCase(); const alvo = sem(termo); let total = 0; " +
            "for (const area of document.querySelectorAll('section.folha > .area')) { const w = document.createTreeWalker(area, NodeFilter.SHOW_TEXT); " +
            "for (let n = w.nextNode(); n; n = w.nextNode()) { if (n.parentElement.closest('[data-pmvni-oculto], style, script')) continue; total += sem(n.data).split(alvo).length - 1; } } return total; })";
        const string OcorrenciaAtualJs = "(() => { const h = CSS.highlights.get('pmvni-busca-atual'); return (h && h.size === 1) ? [...h][0] : null; })()";

        await Passo("26_pesquisa", async p =>
        {
            if (!await j.AbrirPacoteAsync(pacoteLongo)) throw new InvalidOperationException("não reabriu o longo: " + j.InfoMensagem.Message);
            var s = j.Sessao!;
            var proj = s.Revisao.Projeto;
            var item10 = proj.Incluidos[9];
            var titulo = DadosEfetivos.TextoEfetivo(proj, item10, "titulo")!;
            var elementosAntes = (await Js(j, "document.body.querySelectorAll('*').length")).GetInt32();
            var textoAntes = await j.Documento!.TextoPorFolhaAsync();

            // Ctrl+F foca a caixa da barra de título.
            await j.ExecutarComandoAsync(ComandosApp.PesquisaFocar);
            p["caixa_habilitada"] = j.CaixaPesquisaHabilitada;
            p["ctrl_f_foca_a_caixa"] = j.CaixaPesquisaComFoco;

            // O título do ITEM 10: ao menos uma ocorrência, "1 de N", a página mostra a primeira e ela está dentro do card do item 10.
            await j.DigitarPesquisaAsync(titulo);
            p["titulo_pesquisado"] = titulo;
            p["total_do_titulo"] = j.PesquisaTotal;
            p["resultado_do_titulo"] = j.TextoResultadoPesquisa;
            p["ref_do_titulo"] = j.PesquisaRef;
            var dentroDoCard = (await Js(j, $"((r) => !r ? false : [...document.querySelectorAll('section.folha .card[data-ref=\"{item10.Id}\"]')].some((c) => {{ const a = r.getBoundingClientRect(), b = c.getBoundingClientRect(); return a.top >= b.top - 1 && a.bottom <= b.bottom + 1 && a.height > 0; }}))({OcorrenciaAtualJs})")).GetBoolean();
            var naJanela = (await Js(j, $"((r) => !r ? false : (() => {{ const a = r.getBoundingClientRect(); return a.top >= 0 && a.bottom <= window.innerHeight; }})())({OcorrenciaAtualJs})")).GetBoolean();
            p["rolou_para_o_item_10"] = dentroDoCard && naJanela;
            var tituloOk = j.PesquisaTotal >= 1 && j.TextoResultadoPesquisa == $"1 de {j.PesquisaTotal}" && j.PesquisaRef == item10.Id && dentroDoCard && naJanela;
            await CapturarWebAsync(j, Path.Combine(pasta, "26-pesquisa-titulo.png"));
            await CapturarXamlAsync(j.ElementoRaiz, Path.Combine(pasta, "26-janela-xaml-pesquisa.png"));

            // Sem acento e sem caixa; Enter avança, Shift+Enter volta, com volta ao fim e ao começo (os mesmos caminhos das teclas).
            await j.DigitarPesquisaAsync("VERIFICAÇÃO");
            var totalMaiusculo = j.PesquisaTotal;
            await j.DigitarPesquisaAsync("verificacao");
            var total = j.PesquisaTotal;
            var contados = (await Js(j, ContadorJs + "('verificacao')")).GetInt32();
            p["total_verificacao"] = total;
            p["contador_independente"] = contados;
            var semAcento = total >= 60 && total == totalMaiusculo && total == contados && j.TextoResultadoPesquisa == $"1 de {total}";
            await j.IrNaPesquisaAsync(+1);
            var enter = j.PesquisaAtual == 2 && j.TextoResultadoPesquisa == $"2 de {total}";
            await j.IrNaPesquisaAsync(-1);
            var shiftEnter = j.PesquisaAtual == 1;
            await j.IrNaPesquisaAsync(-1);
            var voltaAoFim = j.PesquisaAtual == total && j.TextoResultadoPesquisa == $"{total} de {total}";
            await j.IrNaPesquisaAsync(+1);
            var voltaAoComeco = j.PesquisaAtual == 1;
            p["enter_avanca"] = enter;
            p["shift_enter_volta"] = shiftEnter;
            p["volta_ao_fim_e_ao_comeco"] = voltaAoFim && voltaAoComeco;

            // O realce não toca o DOM das folhas.
            var elementosDepois = (await Js(j, "document.body.querySelectorAll('*').length")).GetInt32();
            var textoDepois = await j.Documento!.TextoPorFolhaAsync();
            var realcesNaPagina = (await Js(j, "CSS.highlights.get('pmvni-busca').size")).GetInt32();
            p["elementos_do_body_antes_e_depois"] = new JsonArray(elementosAntes, elementosDepois);
            p["ocorrencias_realcadas"] = realcesNaPagina;
            var domIgual = elementosAntes == elementosDepois && textoAntes.SequenceEqual(textoDepois) && realcesNaPagina == total;

            // Depois de recompor (um comando), a pesquisa é refeita sobre as folhas novas, na mesma ocorrência, sem rolar.
            await j.IrNaPesquisaAsync(+1);
            await j.IrNaPesquisaAsync(+1);
            var atualAntes = j.PesquisaAtual;
            var item = proj.Incluidos[19];
            var atual = item.Situacao.Revisada ?? item.Situacao.Original!.GetValue<string>();
            await j.AplicarAsync(new DefinirSituacao(item.Id, Faixas.OrdemSituacoes.First(c => c != atual)));
            var refeita = await EsperarAteAsync(async () => (await Js(j, "(CSS.highlights.get('pmvni-busca') || { size: 0 }).size")).GetInt32() == total, 8000);
            p["pesquisa_refeita_depois_de_recompor"] = refeita;
            p["ocorrencia_atual_mantida"] = j.PesquisaAtual == atualAntes && atualAntes == 3;
            await j.ExecutarComandoAsync(ComandosApp.EditarDesfazer);
            await EsperarAteAsync(async () => (await Js(j, "(CSS.highlights.get('pmvni-busca') || { size: 0 }).size")).GetInt32() == total, 8000);

            // Exportar com o realce na tela: o PDF sai das folhas do host de composição, sem realce nem marcas.
            var pdf = Path.Combine(pasta, "longo-com-pesquisa.pdf");
            File.Delete(pdf);
            var (ok, x, erro, _) = await j.ExportarParaAsync(pdf);
            if (!ok || x is null) throw new InvalidOperationException("exportação falhou: " + erro);
            var info = InfoPdf.Ler(await File.ReadAllBytesAsync(pdf));
            var html = j.Aberto!.Preparado.Render.Html;
            var paginasIguais = info.Paginas == j.Aberto.Composicao.Folhas;
            var planoIgual = x.Plano.ParaJson() == j.Aberto.Composicao.Plano.ParaJson();
            // "<mark>" como elemento (o SVG do kit tem <marker>, que não conta).
            var htmlLimpo = !html.Contains("pmvni-busca", StringComparison.Ordinal) && !html.Contains("data-pmvni", StringComparison.Ordinal)
                && !System.Text.RegularExpressions.Regex.IsMatch(html, @"<mark[\s>/]", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            var pdfOk = paginasIguais && planoIgual && htmlLimpo;
            p["pdf_com_pesquisa_ativa"] = $"{info.Paginas} páginas, plano igual, HTML sem realce";

            // Termo vazio limpa tudo.
            await j.DigitarPesquisaAsync("");
            var limpou = j.TextoResultadoPesquisa == "" && j.PesquisaTotal == 0 && (await Js(j, "CSS.highlights.size")).GetInt32() == 0;
            p["termo_vazio_limpa"] = limpou;
            p["conferencias"] = new JsonObject
            {
                ["caixa_habilitada"] = j.CaixaPesquisaHabilitada, ["titulo"] = tituloOk, ["sem_acento_e_sem_caixa"] = semAcento, ["dom_igual"] = domIgual,
                ["pdf"] = pdfOk, ["pdf_paginas_iguais"] = paginasIguais, ["pdf_plano_igual"] = planoIgual, ["html_sem_realce"] = htmlLimpo, ["limpa"] = limpou, ["total_maiusculo"] = totalMaiusculo,
            };
            p["ok"] = j.CaixaPesquisaHabilitada && p["ctrl_f_foca_a_caixa"]!.GetValue<bool>() && tituloOk && semAcento && enter && shiftEnter && voltaAoFim && voltaAoComeco
                && domIgual && refeita && p["ocorrencia_atual_mantida"]!.GetValue<bool>() && pdfOk && limpou;
        });

        await Passo("27_tema_chrome", async p =>
        {
            // O tema do app (janela, faixa, painéis) pelos comandos Exibir › Tema; as folhas continuam brancas nos dois. Guardado em ajustes.json.
            if (j.Sessao is null) throw new InvalidOperationException("nenhum relatório aberto");
            const string Cores = "({ escuro: matchMedia('(prefers-color-scheme: dark)').matches, fundoDaPagina: getComputedStyle(document.documentElement).backgroundColor, " +
                "fundoDaFolha: getComputedStyle(document.querySelector('section.folha')).backgroundColor })";
            var ajustesJson = Path.Combine(PastaDados.Raiz, Ajustes.NomeArquivo);
            string? Guardado() => JsonNode.Parse(File.ReadAllText(ajustesJson))?["tema"]?.GetValue<string>();
            var textoAntes = await j.Documento!.TextoPorFolhaAsync();
            var faixa = j.FaixaAtual;

            await j.ExecutarComandoAsync(ComandosApp.ExibirTemaEscuro);
            await Esperar(900);
            var escuro = await Js(j, Cores);
            var escuroOk = j.TemaAtual == ElementTheme.Dark && j.TemaDosAjustes == "escuro" && Guardado() == "escuro"
                && faixa.Marcado(ComandosApp.ExibirTemaEscuro) && !faixa.Marcado(ComandosApp.ExibirTemaClaro) && !faixa.Marcado(ComandosApp.ExibirTemaSistema)
                && j.TemaMarcadoNaPagina == "escuro" && escuro.GetProperty("escuro").GetBoolean();
            await CapturarXamlAsync(j.ElementoRaiz, Path.Combine(pasta, "27-janela-xaml-escuro.png"));
            await CapturarXamlAsync(j.TrilhoAtual, Path.Combine(pasta, "27-trilho-escuro.png"));
            await CapturarWebAsync(j, Path.Combine(pasta, "27-tela-escuro.png"));

            await j.ExecutarComandoAsync(ComandosApp.ExibirTemaClaro);
            await Esperar(900);
            var claro = await Js(j, Cores);
            var claroOk = j.TemaAtual == ElementTheme.Light && j.TemaDosAjustes == "claro" && Guardado() == "claro"
                && faixa.Marcado(ComandosApp.ExibirTemaClaro) && !faixa.Marcado(ComandosApp.ExibirTemaEscuro)
                && j.TemaMarcadoNaPagina == "claro" && !claro.GetProperty("escuro").GetBoolean();
            await CapturarXamlAsync(j.ElementoRaiz, Path.Combine(pasta, "27-janela-xaml-claro.png"));
            await CapturarXamlAsync(j.TrilhoAtual, Path.Combine(pasta, "27-trilho-claro.png"));

            // Pela página Ajustes › Geral › Aparência › Tema (a caixa de escolha, como o usuário) e de volta ao sistema.
            j.AjustesPagina.CaixaTema.SelectedIndex = Ajustes.Temas.ToList().IndexOf("escuro");
            var pelaPagina = j.TemaAtual == ElementTheme.Dark && Guardado() == "escuro";
            await j.ExecutarComandoAsync(ComandosApp.ExibirTemaSistema);
            await Esperar(400);
            var sistemaOk = j.TemaDosAjustes == "sistema" && Guardado() == "sistema" && faixa.Marcado(ComandosApp.ExibirTemaSistema) && j.TemaMarcadoNaPagina == "sistema";

            // Página Ajustes (módulo do trilho, embaixo): tema, intervalo do salvamento, pasta de recuperação e versões.
            await j.MudarModuloAsync(Modulo.Ajustes);
            var pag = j.AjustesPagina;
            var noTrilho = j.TrilhoAtual.Modulos.Contains(Modulo.Ajustes);
            var visivel = j.PaginaAjustesVisivel && j.ModuloAtual == Modulo.Ajustes && j.FaixaAtual.Definicao!.Modulo == Modulo.Ajustes && !j.CaixaPesquisaHabilitada;
            var recuperacao = pag.TextoPastaRecuperacao.Text;
            // A página abre em Geral; intervalo e recuperação ficam em "Relatórios e revisão" (auditoria §3.3).
            var abriuEmGeral = pag.CategoriaAtual == CategoriasAjustes.Geral;
            pag.MostrarCategoria(CategoriasAjustes.Sobre);
            var versoes = pag.TextoVersoes.Text;
            pag.MostrarCategoria(CategoriasAjustes.Relatorios);
            await Esperar(200);
            var textosOk = versoes.Contains("Versão do app: ", StringComparison.Ordinal) && versoes.Contains($"Modelo do relatório: rev{ModeloOficial.Revisao}", StringComparison.Ordinal)
                && versoes.Contains("WebView2: " + j.NucleoWeb.Environment.BrowserVersionString, StringComparison.Ordinal)
                && recuperacao == Path.Combine(PastaDados.Raiz, "recuperacao");
            var intervaloAntes = pag.CaixaIntervalo.SelectedItem is Microsoft.UI.Xaml.Controls.ComboBoxItem { Tag: int i0 } ? i0 : -1;
            pag.CaixaIntervalo.SelectedIndex = Ajustes.Intervalos.ToList().IndexOf(60); // como a escolha do usuário na caixa
            string? Intervalo() => JsonNode.Parse(File.ReadAllText(ajustesJson))?["intervalo_autosave_s"]?.GetValue<int>().ToString();
            var intervaloOk = intervaloAntes == 15 && j.IntervaloAutosaveAtual == 60 && Intervalo() == "60";
            pag.CaixaIntervalo.SelectedIndex = Ajustes.Intervalos.ToList().IndexOf(15);
            intervaloOk = intervaloOk && j.IntervaloAutosaveAtual == 15 && Intervalo() == "15";
            await Esperar(300);
            await CapturarXamlAsync(j.ElementoRaiz, Path.Combine(pasta, "27-janela-xaml-ajustes.png"));
            p["pagina_ajustes"] = new JsonObject { ["abriu_em_geral"] = abriuEmGeral, ["categoria"] = pag.CategoriaAtual, ["no_trilho"] = noTrilho, ["visivel_com_a_faixa_dos_ajustes"] = visivel, ["versoes"] = versoes, ["pasta_de_recuperacao"] = recuperacao, ["intervalo_guardado"] = intervaloOk };
            await j.MudarModuloAsync(Modulo.Relatorios);
            var voltou = !j.PaginaAjustesVisivel && j.ModuloAtual == Modulo.Relatorios && j.CaixaPesquisaHabilitada;
            var ajustesOk = noTrilho && visivel && textosOk && intervaloOk && voltou && pag.CategoriaAtual == CategoriasAjustes.Relatorios;
            p["escuro"] = JsonNode.Parse(escuro.GetRawText());
            p["claro"] = JsonNode.Parse(claro.GetRawText());
            p["tema_guardado_em_ajustes"] = Guardado();
            var fundoMuda = escuro.GetProperty("fundoDaPagina").GetString() != claro.GetProperty("fundoDaPagina").GetString();
            var folhasBrancas = escuro.GetProperty("fundoDaFolha").GetString() == "rgb(255, 255, 255)" && claro.GetProperty("fundoDaFolha").GetString() == "rgb(255, 255, 255)";
            p["folhas_brancas_nos_dois"] = folhasBrancas;
            p["texto_por_folha_igual"] = (await j.Documento!.TextoPorFolhaAsync()).SequenceEqual(textoAntes);
            p["conferencias"] = new JsonObject
            {
                ["escuro"] = escuroOk, ["claro"] = claroOk, ["pela_pagina_ajustes"] = pelaPagina, ["sistema"] = sistemaOk, ["fundo_muda"] = fundoMuda, ["pagina_ajustes"] = ajustesOk,
                ["tema_depois_de_escuro"] = j.TemaDosAjustes,
            };
            p["ok"] = escuroOk && claroOk && pelaPagina && sistemaOk && fundoMuda && folhasBrancas && p["texto_por_folha_igual"]!.GetValue<bool>() && ajustesOk;
        });

        var recenteA = Path.Combine(pasta, "recentes-a.rpmvni");
        var recenteB = Path.Combine(pasta, "recentes-b.rpmvni");
        await Passo("28_recentes", async p =>
        {
            // Dois pacotes abertos (o mais recente primeiro no menu), abrir pelo menu, arquivo apagado some do menu, no máximo 10.
            if (!await j.ImportarParaAsync(Path.Combine(corpus, "curto.json"), recenteA)) throw new InvalidOperationException("não importou A: " + j.InfoMensagem.Message);
            if (!await j.ImportarParaAsync(Path.Combine(corpus, "curto.json"), recenteB)) throw new InvalidOperationException("não importou B: " + j.InfoMensagem.Message);
            var faixa = j.FaixaAtual;
            faixa.EscolherAba("Arquivo");
            await Esperar(250);
            var valores = faixa.AtualizarMenuDinamico(ComandosApp.ArquivoRecentes);
            p["menu_recentes"] = new JsonArray(faixa.TextosDoMenuDinamico(ComandosApp.ArquivoRecentes).Take(4).Select(t => (JsonNode)t).ToArray());
            var doisNoTopo = valores.Count >= 2 && valores[0] == Path.GetFullPath(recenteB) && valores[1] == Path.GetFullPath(recenteA);
            p["os_dois_no_topo_mais_recente_primeiro"] = doisNoTopo;
            p["menu_habilitado"] = faixa.Habilitado(ComandosApp.ArquivoRecentes);
            string? GuardadoNoTopo() => JsonNode.Parse(File.ReadAllText(Path.Combine(PastaDados.Raiz, Ajustes.NomeArquivo)))?["recentes"]?[0]?.GetValue<string>();
            var guardado = GuardadoNoTopo() == Path.GetFullPath(recenteB);

            // Escolher o A no menu abre o A e ele sobe ao topo (o B fecha).
            await j.AbrirRecenteAsync(valores[1]);
            var abriuA = string.Equals(j.Sessao?.Caminho, Path.GetFullPath(recenteA), StringComparison.OrdinalIgnoreCase);
            var topoAgora = faixa.AtualizarMenuDinamico(ComandosApp.ArquivoRecentes);
            var aNoTopo = topoAgora.Count >= 2 && topoAgora[0] == Path.GetFullPath(recenteA) && topoAgora[1] == Path.GetFullPath(recenteB);

            // Apagar o B (fechado) por fora: some do menu (nada desabilitado); a tentativa de abrir um item velho avisa.
            foreach (var f in Directory.GetFiles(pasta, "recentes-b.rpmvni*").Concat(Directory.GetFiles(pasta, ".~recentes-b.rpmvni*"))) { File.SetAttributes(f, FileAttributes.Normal); File.Delete(f); }
            var depois = faixa.AtualizarMenuDinamico(ComandosApp.ArquivoRecentes);
            var sumiu = !depois.Contains(Path.GetFullPath(recenteB), StringComparer.OrdinalIgnoreCase) && depois.Count > 0 && depois[0] == Path.GetFullPath(recenteA);
            var abertoAntes = j.Sessao?.Caminho;
            await j.AbrirRecenteAsync(Path.GetFullPath(recenteB));
            var avisou = j.InfoMensagem.IsOpen && j.InfoMensagem.Title == "O arquivo não existe mais" && j.Sessao?.Caminho == abertoAntes;
            var max = j.RecentesNosAjustes.Count <= Ajustes.MaxRecentes && j.RecentesNosAjustes.Count == j.RecentesNosAjustes.Distinct(StringComparer.OrdinalIgnoreCase).Count();
            p["depois_de_abrir_o_a"] = new JsonArray(topoAgora.Take(2).Select(t => (JsonNode)Path.GetFileName(t)).ToArray());
            p["depois_de_apagar_o_b"] = new JsonArray(depois.Take(3).Select(t => (JsonNode)Path.GetFileName(t)).ToArray());
            p["aviso_de_arquivo_ausente"] = avisou;
            p["recentes_guardados"] = j.RecentesNosAjustes.Count;
            await CapturarXamlAsync(j.ElementoRaiz, Path.Combine(pasta, "28-janela-xaml-arquivo.png"));
            p["ok"] = doisNoTopo && guardado && abriuA && aNoTopo && sumiu && avisou && max && faixa.Habilitado(ComandosApp.ArquivoRecentes);
        });

        var pacoteCitacoes = Path.Combine(pasta, "curto-citacoes.rpmvni");
        await Passo("29_comparar_com_o_original", async p =>
        {
            // O longo, com as alterações dos passos 13–17 (ITEM 03: verificação, situação e justificativa; ITEM 05 excluído).
            if (!await j.AbrirPacoteAsync(pacoteLongo)) throw new InvalidOperationException("não reabriu o longo: " + j.InfoMensagem.Message);
            var s = j.Sessao!;
            var proj = s.Revisao.Projeto;
            var dados = JsonNode.Parse(await File.ReadAllTextAsync(dadosLongo))!["itens"]!.AsArray();
            var item3 = dados[2]!.AsObject();
            var codigoOriginal = item3["situacao"]!.GetValue<string>();
            var verificacaoOriginal = item3["verificacao"]!.GetValue<string>();
            await j.ExecutarComandoAsync(ComandosApp.RevisaoComparar);
            var mostrada = perguntas.Informados.LastOrDefault();
            var esperado = string.Join("\n",
                "2 itens alterados em relação ao original recebido:",
                "",
                "ITEM 03",
                "  Situação: " + Pmvni.Composicao.Kit.Situacoes.Sit[codigoOriginal].Texto + " → " + Pmvni.Composicao.Kit.Situacoes.Sit["ATENDE"].Texto,
                "  Justificativa: " + Justificativa,
                "  Verificação técnica:",
                "    Original: " + verificacaoOriginal,
                "    Revisado: " + NovaVerificacao,
                "",
                "Item excluído (era o 05)",
                "  Excluído do relatório (não sai no PDF).",
                "",
                "Citações convertidas na importação (0):",
                "  Nenhuma.");
            p["texto_mostrado"] = mostrada.Texto;
            p["titulo_do_dialogo"] = mostrada.Titulo;
            var diferencas = Comparacao.Diferencas(proj, s.Revisao.HistoricoCompleto);
            p["itens_alterados"] = new JsonArray(diferencas.Select(d => (JsonNode)Comparacao.Rotulo(d)).ToArray());
            var prefixo = esperado + "\n\nFiguras alteradas:\n";
            var blocoFiguras = mostrada.Texto?.StartsWith(prefixo, StringComparison.Ordinal) == true ? mostrada.Texto[prefixo.Length..] : "";
            var figurasCorrigidas = Enumerable.Range(3, 3).All(n => blocoFiguras.Contains($"Figura {n} — ", StringComparison.Ordinal))
                && blocoFiguras.Split('\n').Count(l => l.EndsWith(": itens «item 05» → «item 03»", StringComparison.OrdinalIgnoreCase)) == 3;
            p["figuras_com_citacoes_corrigidas"] = figurasCorrigidas;
            var longoOk = mostrada.Titulo == "Comparar com o original" && figurasCorrigidas && j.TextoComparacao() == mostrada.Texto
                && diferencas.Count == 2 && diferencas[1].Excluido && diferencas[1].NumeroOriginal == 5;
            p["longo_confere_os_textos_exatos"] = longoOk;

            // Citações convertidas na importação aparecem em seção própria, mesmo no item sem alteração (PF13).
            var copia = Path.Combine(pasta, "curto-citacoes.json");
            var no = JsonNode.Parse(await File.ReadAllTextAsync(Path.Combine(corpus, "curto.json")))!;
            var v3 = no["itens"]![2]!["verificacao"]!.GetValue<string>();
            no["itens"]![2]!["verificacao"] = v3 + " Ver item 02 e ITEM 01.";
            await File.WriteAllTextAsync(copia, no.ToJsonString());
            try
            {
                if (!await j.ImportarParaAsync(copia, pacoteCitacoes)) throw new InvalidOperationException("não importou: " + j.InfoMensagem.Message);
            }
            finally { File.Delete(copia); }
            await j.ExecutarComandoAsync(ComandosApp.RevisaoComparar);
            var citacoes = perguntas.Informados.LastOrDefault().Texto;
            var esperadoCitacoes = string.Join("\n",
                "Nenhum item foi alterado em relação ao original recebido.",
                "",
                "Citações convertidas na importação (2):",
                "  ITEM 03 · Verificação técnica: «item 02» → ITEM 02",
                "  ITEM 03 · Verificação técnica: «ITEM 01» → ITEM 01");
            p["texto_com_citacoes"] = citacoes;
            var citacoesOk = citacoes == esperadoCitacoes;
            p["citacoes_em_secao_propria"] = citacoesOk;
            p["ok"] = longoOk && citacoesOk && j.FaixaAtual.Habilitado(ComandosApp.RevisaoComparar);
        });

        // ---------- Etapa 4: editor de figura (marcações editáveis sobre a imagem) ----------
        await Passo("29b_figuras_marcacoes", async p =>
        {
            if (!await j.AbrirPacoteAsync(pacoteLongo)) throw new InvalidOperationException("não reabriu o longo: " + j.InfoMensagem.Message);
            var s = j.Sessao!;
            var dadosAntes = DadosEfetivos.Gerar(s.Revisao.Projeto).Json;
            var svgAntes = Ocorrencias(s.Atual!.Preparado.Render.Html, "data:image/svg+xml;base64,");
            var fig = CamadaFiguras.Inicial(s.Revisao.Projeto)[0].Id;
            j.AbrirEditorFigura(fig);
            p["editor_abriu"] = j.EditorFiguraAberto;
            var item2 = s.Revisao.Projeto.Incluidos[1].Id;
            await j.AplicarAsync(new IncluirMarcacao(fig, "mk_roteiro", Pmvni.Composicao.Figuras.TiposMarcacao.Regiao, Caixa: [.2, .2, .45, .45], Elemento: "Região do roteiro"));
            await j.AplicarAsync(new VincularItens(fig, "mk_roteiro", [item2]));
            var html = s.Atual!.Preparado.Render.Html;
            var folhas = await j.Documento!.TextoPorFolhaAsync();
            var f = s.Revisao.Projeto.Figuras!.Single(x => x.Id == fig);
            var numero = CamadaFiguras.Numero(f, "mk_roteiro");
            p["numero_visivel"] = numero;
            p["figura_virou_svg"] = Ocorrencias(html, "data:image/svg+xml;base64,") == svgAntes + 1;
            p["legenda_nas_folhas"] = folhas.Any(t => t.Contains("Região do roteiro.", StringComparison.Ordinal) && t.Contains("(item 02)", StringComparison.Ordinal));
            await j.ExecutarComandoAsync(ComandosApp.RevisaoComparar);
            p["comparar_lista_a_figura"] = j.TextoComparacao().Contains("Marcação 3 (Região do roteiro) incluída.", StringComparison.Ordinal);
            await j.ExecutarComandoAsync(ComandosApp.EditarDesfazer);
            await j.ExecutarComandoAsync(ComandosApp.EditarDesfazer);
            var voltou = DadosEfetivos.Gerar(s.Revisao.Projeto).Json.AsSpan().SequenceEqual(dadosAntes);
            p["desfazer_volta_ao_kit"] = voltou;
            p["erros"] = new JsonArray(j.UltimosErros.Select(e => (JsonNode)e).ToArray());
            p["ok"] = j.EditorFiguraAberto && numero == 3 && (bool)p["figura_virou_svg"]! && (bool)p["legenda_nas_folhas"]! && (bool)p["comparar_lista_a_figura"]! && voltou;
            if (j.ConteudoEditorFigura is { } editor)
                await CapturarXamlAsync(editor, Path.Combine(pasta, "29b-editor-figura.png"));
            j.FecharEditorFigura();
            // Inserir região da prancha: a janela tem de abrir (correção 2026-11-16: o zoom mínimo 0,05 derrubava a janela na montagem).
            await j.ExecutarComandoAsync(ComandosApp.FigurasInserirRegiao);
            p["recorte_abriu"] = j.RecortePranchaAberto;
            p["ok"] = (bool)p["ok"]! && j.RecortePranchaAberto;
            if (j.JanelaDeRecorte is { Content: FrameworkElement recorte } janela)
            {
                await EsperarAteAsync(() => Task.FromResult(recorte.ActualWidth > 0 && janela.ProntaParaEscolher), 5000);
                await CapturarXamlAsync(recorte, Path.Combine(pasta, "29b-recorte-prancha.png"));
                var pdfPrancha = Environment.GetEnvironmentVariable("PMVNI_ROTEIRO_PRANCHA") ?? Path.Combine(pasta, "longo.pdf");
                perguntas.ArquivoParaAbrir = pdfPrancha;
                Invocar(janela.EscolherPdf);
                if (!await EsperarAteAsync(() => Task.FromResult(janela.PaginaPronta && perguntas.ArquivoParaAbrir is null), 15000))
                    throw new InvalidOperationException("O PDF de teste não abriu para recorte.");
                ((IInvokeProvider)new AppBarButtonAutomationPeer(janela.SelecionarPagina).GetPattern(PatternInterface.Invoke)).Invoke();
                if (!await EsperarAteAsync(() => Task.FromResult(janela.InserirRecorte.IsEnabled), 5000))
                    throw new InvalidOperationException("Selecionar a página não habilitou a inserção.");
                janela.SelecionarRegiao(.12, .18, .46, .54);
                Invocar(janela.InserirRecorte);
                var inserida = await EsperarAteAsync(() => Task.FromResult(j.EditorFiguraAberto && !j.RecortePranchaAberto), 30000);
                p["recorte_inserido"] = inserida;
                p["ok"] = (bool)p["ok"]! && inserida;
                if (inserida)
                {
                    p["figuras_depois_do_recorte"] = new JsonArray((s.Revisao.Projeto.Figuras ?? []).Select(f =>
                        (JsonNode)$"{f.Id} incluida={f.Incluida} pdf={f.Recorte?["pdf"]}").ToArray());
                    var nova = s.Revisao.Projeto.Figuras!.Single(f => f.Incluida && f.Id.StartsWith("fig_", StringComparison.Ordinal) && string.Equals(f.Recorte?["pdf"]?.ToString(), Path.GetFileName(pdfPrancha), StringComparison.OrdinalIgnoreCase)).Id;
                    var editorReal = j.EditorDeFigura!;
                    var idRegiao = await editorReal.ConferirMarcacoesAsync();
                    await CapturarXamlAsync((FrameworkElement)editorReal.Content, Path.Combine(pasta, "29b-prancha-marcada.png"));
                    j.FecharEditorFigura();
                    double[] caixaMovida = [.35, .25, .55, .45];
                    var copia = Path.Combine(pasta, "figura-conferida.rpmvni");
                    File.Delete(copia);
                    perguntas.ArquivoParaSalvar = copia;
                    await j.ExecutarComandoAsync(ComandosApp.ArquivoSalvarComo);
                    if (!await j.AbrirPacoteAsync(copia)) throw new InvalidOperationException("Falha ao reabrir o relatório com o recorte.");
                    var salva = j.Sessao!.Revisao.Projeto.Figuras!.Single(f => f.Id == nova);
                    using var pacoteConferido = System.IO.Compression.ZipFile.OpenRead(copia);
                    using var recurso = pacoteConferido.GetEntry(salva.Imagem)!.Open();
                    var cabecalhoPng = new byte[24];
                    recurso.ReadExactly(cabecalhoPng);
                    var larguraPng = System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(cabecalhoPng.AsSpan(16, 4));
                    var alturaPng = System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(cabecalhoPng.AsSpan(20, 4));
                    p["resolucao_real_200_dpi"] = larguraPng == (int)salva.Recorte!["largura_px"]! && alturaPng == (int)salva.Recorte["altura_px"]!;
                    var regiao = salva.Buscar(idRegiao);
                    var exportacao = await j.ExportarParaAsync(Path.Combine(pasta, "figura-conferida.pdf"));
                    p["erro_ao_exportar_recorte"] = exportacao.Item3;
                    var folhasComRecorte = await j.Documento!.TextoPorFolhaAsync();
                    var persistiu = regiao?.Caixa is { Length: 4 } caixa && caixa.Zip(caixaMovida).All(par => Math.Abs(par.First - par.Second) < .0001)
                        && salva.Buscar("seta_recorte")?.Elemento == "Segundo ponto" && regiao.Texto == "Legenda de conferência"
                        && salva.Buscar("texto_recorte")?.Texto == "Texto de conferência"
                        && folhasComRecorte.Any(t => t.Contains("Legenda de conferência", StringComparison.Ordinal))
                        && !j.Sessao.Atual!.Preparado.Render.Html.Contains("<span class=\"ids\">()</span>", StringComparison.Ordinal);
                    p["recorte_reaberto_com_texto_legenda_e_regiao_movida"] = persistiu;
                    p["ok"] = (bool)p["ok"]! && persistiu && exportacao.Item1 && (bool)p["resolucao_real_200_dpi"]!;
                    await j.AbrirPacoteAsync(pacoteLongo);
                    var marca = await JanelaAprovacao.ConferirNoRoteiroAsync(await File.ReadAllBytesAsync(pdfPrancha), pasta);
                    p["aprovacao_navegacao_zoom_carimbo_confirmado"] = marca;
                    p["ok"] = (bool)p["ok"]! && marca;
                }
            }
            j.FecharRecortePrancha();
            static int Ocorrencias(string texto, string trecho) => (texto.Length - texto.Replace(trecho, "", StringComparison.Ordinal).Length) / trecho.Length;
        });

        // ---------- Tarefa 13: módulos Processos e Despachos, pasta de processos nos Ajustes ----------
        // Numeração: o plano previa 28 (processos), 29 (despachos), 31, 32 e 33; 28 e 29 já são Recentes e Comparar (Tarefa 11) e o 30 fica
        // reservado à Legislação (Tarefa 18). Aqui: 31 processos, 32 despachos, 33 pasta nos Ajustes, 34 faixa e pesquisa por módulo, 35 pastas intactas.
        // Tudo sobre a CÓPIA da árvore fictícia (<pasta>\processos, feita no início); nenhuma abertura externa acontece (só é registrada).
        var processo0001 = Path.Combine(copiaProcessos, "2099", "0001 - 2099 - FULANO DE EXEMPLO (FICTICIO)");
        // Correção 2026-11-16: a importação grava na pasta DESPACHO NN - AAAA-MM-DD sugerida pela regra do kit (a mesma conta aqui).
        var etapaImportacao = Pmvni.Revisao.Etapas.SugerirPastaRelatorio(processo0001, j.Hoje());
        var pmvrel1 = Path.Combine(etapaImportacao, "RELATORIO_0001_2099.RPMVNI");
        var pmvrel2 = Path.Combine(etapaImportacao, "RELATORIO_0001_2099_2.RPMVNI");
        var nomesDosProcessos = new[]
        {
            "0012-2099 - BELTRANO DE EXEMPLO (FICTICIO)", "0001 - 2099 - FULANO DE EXEMPLO (FICTICIO)", "pasta fora do padrao", "0007 - 2098 - CICLANO DE EXEMPLO (FICTICIO)",
        };

        await Passo("31_processos", async p =>
        {
            await j.MudarModuloAsync(Modulo.Processos);
            await j.AguardarLeiturasAsync();
            var faixa = j.FaixaAtual;
            string[] Nomes() => j.ProcessosMostrados.Select(l => l.Processo.NomePasta).ToArray();
            string[] Detalhe() => j.DetalheMostrado.Select(l => l.Texto).ToArray();
            async Task<bool> EscolherProcessoAsync(string inicio)
            {
                await j.EscolherProcessoNaListaAsync(inicio);
                return await EsperarAteAsync(() => Task.FromResult(j.ProcessoEscolhido?.NomePasta.StartsWith(inicio, StringComparison.Ordinal) == true && j.DetalheMostrado.Count > 0), 5000);
            }

            // A lista: os 4 processos da árvore fictícia, na ordem da Tarefa 12; a pasta e a dica certas; a página de Processos à vista.
            var ordemOk = Nomes().SequenceEqual(nomesDosProcessos);
            p["processos_na_ordem"] = new JsonArray(Nomes().Select(n => (JsonNode)n).ToArray());
            p["contagem"] = j.TextoContagemProcessos;
            var listaOk = ordemOk && j.TextoContagemProcessos == "4 processos" && j.PaginaProcessosVisivel && !j.PaginaDespachosVisivel
                && j.ModuloAtual == Modulo.Processos && !j.AvisoPastaProcessos.IsOpen && j.PastaProcessosEfetiva == copiaProcessos;
            await CapturarXamlAsync(j.ElementoRaiz, Path.Combine(pasta, "31-janela-xaml-processos.png"));

            // A pesquisa da barra de título filtra por número ou requerente (sem caixa nem acento): "fulano" → 1; vazio → 4.
            await j.DigitarPesquisaAsync("fulano");
            var fulano = Nomes();
            var textoFulano = j.TextoResultadoPesquisa;
            await j.DigitarPesquisaAsync("FÚLANO");
            var acento = Nomes().Length == 1;
            await j.DigitarPesquisaAsync("12");
            var numero = Nomes().SequenceEqual([nomesDosProcessos[0]]);
            await j.DigitarPesquisaAsync("");
            p["filtro_fulano"] = new JsonArray(fulano.Select(n => (JsonNode)n).ToArray());
            p["texto_do_filtro"] = textoFulano;
            var filtroOk = fulano.Length == 1 && fulano[0].StartsWith("0001", StringComparison.Ordinal) && textoFulano == "1 de 4" && acento && numero
                && Nomes().Length == 4 && j.TextoResultadoPesquisa == "";

            // Filtro por ano (menu dinâmico, anos da pasta) e ordenar por requerente (✓ no menu); de volta ao padrão.
            faixa.EscolherAba("Página Inicial");
            await Esperar(250);
            var anos = faixa.AtualizarMenuDinamico(ComandosApp.ProcessosAno);
            var textosAno = faixa.TextosDoMenuDinamico(ComandosApp.ProcessosAno);
            await j.DefinirAnoAsync("2098");
            var so2098 = Nomes().SequenceEqual([nomesDosProcessos[3]]) && j.TextoContagemProcessos == "1 de 4 processos · 2098";
            faixa.AtualizarMenuDinamico(ComandosApp.ProcessosAno);
            var textosAno2 = faixa.TextosDoMenuDinamico(ComandosApp.ProcessosAno);
            await j.DefinirAnoAsync("");
            p["menu_ano"] = new JsonArray(textosAno.Select(t => (JsonNode)t).ToArray());
            var anoOk = anos.SequenceEqual(["", "2099", "2098"]) && textosAno[0].StartsWith('✓') && so2098 && textosAno2[2].StartsWith('✓') && Nomes().Length == 4;
            faixa.EscolherAba("Exibir");
            await Esperar(250);
            await j.ExecutarComandoAsync(ComandosApp.ProcessosOrdenarRequerente);
            var porRequerente = Nomes();
            var marcaRequerente = faixa.Marcado(ComandosApp.ProcessosOrdenarRequerente) && !faixa.Marcado(ComandosApp.ProcessosOrdenarNumero);
            await j.ExecutarComandoAsync(ComandosApp.ProcessosOrdenarNumero);
            p["por_requerente"] = new JsonArray(porRequerente.Select(n => (JsonNode)n).ToArray());
            var ordenarOk = porRequerente.SequenceEqual([nomesDosProcessos[0], nomesDosProcessos[3], nomesDosProcessos[1], nomesDosProcessos[2]])
                && marcaRequerente && Nomes().SequenceEqual(nomesDosProcessos) && j.OrdemDeProcessos == OrdemProcessos.Numero;
            faixa.EscolherAba("Página Inicial");
            await Esperar(250);

            // O detalhe do 0001: relatório (a análise da IA), despachos e, se pedido, PROJETO e DOCUMENTOS.
            var escolheu = await EscolherProcessoAsync("0001");
            var detalhe = Detalhe();
            p["detalhe_do_0001"] = new JsonArray(detalhe.Select(t => (JsonNode)t).ToArray());
            var detalheOk = escolheu && detalhe.Take(3).SequenceEqual(["Relatórios (1)", "dados_0001.json", "Despachos (2)"])
                && detalhe.Contains("PROJETO (2)")
                && j.DetalheMostrado.Count(l => l.Tipo == TipoLinhaDetalhe.ArquivoDeDespacho) == 3;
            // PROJETO e DOCUMENTOS aparecem sempre (2026-11-16: o botão "PROJETO e DOCS" saiu).
            var comPastas = Detalhe();
            var pastasOk = comPastas.Contains("PROJETO (2)") && comPastas.Contains("DOCUMENTOS (1)");

            // Abrir arquivo: um PDF do PROJETO é só registrado (modo roteiro); um script (.cmd) é recusado com a mensagem exata e nada é registrado.
            AberturaExterna.Registradas.Clear();
            var escolheuPdf = j.EscolherEntradaNaLista(l => l.Texto == "ARQ 01-03.pdf");
            await j.ExecutarComandoAsync(ComandosApp.ProcessosAbrirArquivo);
            var pdfRegistrado = AberturaExterna.Registradas.SequenceEqual([Path.Combine(processo0001, "PROJETO", "ARQ 01-03.pdf")]);
            var escolheuScript = j.EscolherEntradaNaLista(l => l.Texto == "script.cmd");
            await j.ExecutarComandoAsync(ComandosApp.ProcessosAbrirArquivo);
            var scriptRecusado = AberturaExterna.Registradas.Count == 1 && j.MensagemDeProcessos.IsOpen && j.MensagemDeProcessos.Title == "O arquivo não foi aberto"
                && j.MensagemDeProcessos.Message == "Este tipo de arquivo não é aberto pelo editor (.cmd). Use Mostrar no Explorador.";
            p["mensagem_do_script"] = j.MensagemDeProcessos.Message;
            // Abrir pasta no Explorador: só registra (modo roteiro).
            await j.ExecutarComandoAsync(ComandosApp.ProcessosAbrirPasta);
            var pastaRegistrada = AberturaExterna.Registradas.Count == 2 && AberturaExterna.Registradas[1] == "explorador: " + processo0001;
            p["registradas"] = new JsonArray(AberturaExterna.Registradas.Select(t => (JsonNode)t).ToArray());
            var abrirOk = escolheuPdf && pdfRegistrado && escolheuScript && scriptRecusado && pastaRegistrada;

            // Importar análise da IA do 0001: cria RELATORIO_0001_2099.RPMVNI na pasta do processo e abre no módulo Relatórios com 3 itens.
            var escolheuAnalise = j.EscolherEntradaNaLista(l => l.Tipo == TipoLinhaDetalhe.Analise);
            await j.ExecutarComandoAsync(ComandosApp.ProcessosImportarAnalise);
            var primeira = File.Exists(pmvrel1) && j.ModuloAtual == Modulo.Relatorios && j.Sessao is not null
                && string.Equals(j.Sessao.Caminho, pmvrel1, StringComparison.OrdinalIgnoreCase) && j.Sessao.Revisao.Projeto.Incluidos.Count == 3;
            p["primeira_importacao_itens"] = j.Sessao?.Revisao.Projeto.Incluidos.Count;
            var titulo1 = j.TextoTituloAtual;
            var sha1 = File.Exists(pmvrel1) ? Convert.ToHexString(SHA256.HashData(await File.ReadAllBytesAsync(pmvrel1))) : "";

            // Repetir: nunca sobrescreve (o nome livre seguinte, _2) e o primeiro fica como estava.
            await j.MudarModuloAsync(Modulo.Processos);
            await j.AguardarLeiturasAsync();
            var escolheuDeNovo = j.EscolherEntradaNaLista(l => l.Tipo == TipoLinhaDetalhe.Analise);
            var apareceu = Detalhe().Contains("RELATORIO_0001_2099.RPMVNI");
            await j.ExecutarComandoAsync(ComandosApp.ProcessosImportarAnalise);
            var segunda = File.Exists(pmvrel2) && string.Equals(j.Sessao?.Caminho, pmvrel2, StringComparison.OrdinalIgnoreCase) && j.ModuloAtual == Modulo.Relatorios
                && j.Sessao!.Revisao.Projeto.Incluidos.Count == 3;
            var primeiraIntacta = Convert.ToHexString(SHA256.HashData(await File.ReadAllBytesAsync(pmvrel1))) == sha1;
            var criados = Pmvrels(processo0001).Select(f => Path.GetFileName(f)).Order(StringComparer.Ordinal).ToArray();
            p["arquivos_criados"] = new JsonArray(criados.Select(n => (JsonNode)n).ToArray());

            // Abrir relatório: o .rpmvni listado abre no módulo Relatórios.
            await j.MudarModuloAsync(Modulo.Processos);
            await j.AguardarLeiturasAsync();
            var escolheuPacote = j.EscolherEntradaNaLista(l => l.Tipo == TipoLinhaDetalhe.Relatorio && l.Texto == "RELATORIO_0001_2099.RPMVNI");
            await j.ExecutarComandoAsync(ComandosApp.ProcessosAbrirRelatorio);
            var abriu = escolheuPacote && string.Equals(j.Sessao?.Caminho, pmvrel1, StringComparison.OrdinalIgnoreCase) && j.ModuloAtual == Modulo.Relatorios;
            p["titulo_da_janela"] = titulo1;
            var importarOk = escolheuAnalise && primeira && titulo1.Length > 0 && escolheuDeNovo && apareceu && segunda && primeiraIntacta && abriu;
            p["conferencias"] = new JsonObject
            {
                ["lista"] = listaOk, ["filtro"] = filtroOk, ["ano"] = anoOk, ["ordenar"] = ordenarOk, ["detalhe"] = detalheOk && pastasOk, ["abrir_arquivo_e_pasta"] = abrirOk,
                ["primeira_importacao"] = primeira, ["segunda_importacao_nome_livre"] = segunda, ["primeira_intacta"] = primeiraIntacta, ["abrir_relatorio"] = abriu,
            };
            p["ok"] = listaOk && filtroOk && anoOk && ordenarOk && detalheOk && pastasOk && abrirOk && importarOk;
        });

        await Passo("32_despachos", async p =>
        {
            await j.MudarModuloAsync(Modulo.Despachos);
            await j.AguardarLeiturasAsync();
            var faixa = j.FaixaAtual;
            List<LinhaDespacho> Despachos() => j.DespachosMostrados.Where(i => i.EhDespacho).Select(i => i.Linha!).ToList();
            string[] Datas() => Despachos().Select(d => d.Despacho.Data.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)).ToArray();
            var esperadas = new[] { "2099-03-05", "2099-02-20", "2099-01-15", "2098-03-02" };
            p["datas_de_todos"] = new JsonArray(Datas().Select(d => (JsonNode)d).ToArray());
            p["contagem"] = j.TextoContagemDespachos;
            var todosOk = Datas().SequenceEqual(esperadas) && j.TextoContagemDespachos == "4 despachos" && j.PaginaDespachosVisivel && !j.PaginaProcessosVisivel
                && j.DicaDaPesquisa == "Pesquisar despachos" && j.CaixaPesquisaHabilitada && !j.AvisoPastaDespachos.IsOpen;
            await CapturarXamlAsync(j.ElementoRaiz, Path.Combine(pasta, "32-janela-xaml-despachos.png"));

            // Filtro por tipo: Aprovação → 2 (os dois de aprovação); Correção → 1; Todos → 4.
            await j.ExecutarComandoAsync(ComandosApp.DespachosFiltroAprovacao);
            var aprovacao = Datas();
            var marcaAprovacao = faixa.Marcado(ComandosApp.DespachosFiltroAprovacao) && !faixa.Marcado(ComandosApp.DespachosFiltroTodos);
            await j.ExecutarComandoAsync(ComandosApp.DespachosFiltroCorrecao);
            var correcao = Datas();
            await j.ExecutarComandoAsync(ComandosApp.DespachosFiltroTodos);
            p["aprovacao"] = new JsonArray(aprovacao.Select(d => (JsonNode)d).ToArray());
            var filtroOk = aprovacao.SequenceEqual(["2099-02-20", "2098-03-02"]) && marcaAprovacao && correcao.SequenceEqual(["2099-01-15"]) && Datas().Length == 4;

            // A pesquisa da barra de título é pelo nome do arquivo, sem caixa nem acento.
            await j.DigitarPesquisaAsync("CORREÇÃO");
            var porNome = Datas();
            var textoNome = j.TextoResultadoPesquisa;
            await j.DigitarPesquisaAsync("");
            var pesquisaOk = porNome.SequenceEqual(["2099-01-15"]) && textoNome == "1 de 4" && Datas().Length == 4;

            // Abrir PDF do despacho de aprovação do 0001: só registra (modo roteiro). Abrir prefere o DOCX; o do 0012 só tem DOCX (sem Abrir PDF).
            AberturaExterna.Registradas.Clear();
            var aprovacao0001 = Path.Combine(processo0001, "DESPACHO 02 - 2099-02-20", "DESPACHO_APROVACAO_0001_2099.pdf");
            var escolheuAprovacao = j.EscolherDespachoNaLista(l => l.Despacho.Tipo == TipoDespacho.Aprovacao && l.Despacho.Processo?.Numero == 1);
            var pdfHabilitado = faixa.Habilitado(ComandosApp.DespachosAbrirPdf);
            await j.ExecutarComandoAsync(ComandosApp.DespachosAbrirPdf);
            var pdfRegistrado = AberturaExterna.Registradas.SequenceEqual([aprovacao0001]);
            var escolheuCorrecao = j.EscolherDespachoNaLista(l => l.Despacho.Tipo == TipoDespacho.Correcao);
            await j.ExecutarComandoAsync(ComandosApp.DespachosAbrir);
            var docxRegistrado = AberturaExterna.Registradas.Count == 2
                && AberturaExterna.Registradas[1] == Path.Combine(processo0001, "DESPACHO 01 - 2099-01-15", "DESPACHO_CORRECAO_0001_2099.docx");
            var escolheuSoDocx = j.EscolherDespachoNaLista(l => l.Despacho.Processo?.Numero == 12);
            var semPdf = !faixa.Habilitado(ComandosApp.DespachosAbrirPdf) && faixa.Habilitado(ComandosApp.DespachosAbrir);
            await j.ExecutarComandoAsync(ComandosApp.DespachosAbrirPdf);
            var recusouSemPdf = AberturaExterna.Registradas.Count == 2 && j.MensagemDeDespachos.IsOpen
                && j.MensagemDeDespachos.Message == "«Abrir PDF» não está disponível agora: o despacho escolhido não tem PDF.";
            p["registradas"] = new JsonArray(AberturaExterna.Registradas.Select(t => (JsonNode)t).ToArray());

            // A abertura pela AberturaExterna recusa o atalho .lnk com a mensagem exata e nada é registrado.
            var atalho = Path.Combine(copiaProcessos, "MODELOS", "atalho.lnk");
            var abriuAtalho = AberturaExterna.Abrir(atalho, out var motivoAtalho);
            p["motivo_do_atalho"] = motivoAtalho;
            var atalhoOk = !abriuAtalho && motivoAtalho == "Este tipo de arquivo não é aberto pelo editor (.lnk). Use Mostrar no Explorador." && AberturaExterna.Registradas.Count == 2;
            await j.ExecutarComandoAsync(ComandosApp.DespachosMostrar);
            var mostrarOk = AberturaExterna.Registradas.Count == 3 && AberturaExterna.Registradas[2].StartsWith("explorador: ", StringComparison.Ordinal);
            var abrirOk = escolheuAprovacao && pdfHabilitado && pdfRegistrado && escolheuCorrecao && docxRegistrado && escolheuSoDocx && semPdf && recusouSemPdf && atalhoOk && mostrarOk;

            // Agrupar por processo (um título por processo) e ordenar pelos mais antigos; de volta a "por data" e "mais recentes".
            await j.ExecutarComandoAsync(ComandosApp.DespachosAgruparProcesso);
            var titulosGrupo = j.DespachosMostrados.Where(i => i.EhGrupo).Select(i => i.Titulo).ToArray();
            await j.ExecutarComandoAsync(ComandosApp.DespachosOrdenarAntigos);
            var antigos = Datas();
            var marcaOrdem = faixa.Marcado(ComandosApp.DespachosOrdenarAntigos) && !faixa.Marcado(ComandosApp.DespachosOrdenarRecentes) && faixa.Marcado(ComandosApp.DespachosAgruparProcesso);
            await j.ExecutarComandoAsync(ComandosApp.DespachosAgruparData);
            await j.ExecutarComandoAsync(ComandosApp.DespachosOrdenarRecentes);
            p["grupos_por_processo"] = new JsonArray(titulosGrupo.Select(t => (JsonNode)t).ToArray());
            var agruparOk = titulosGrupo.Length == 3 && titulosGrupo[0].StartsWith("0012/2099", StringComparison.Ordinal) && marcaOrdem
                && antigos.Length == 4 && Datas().SequenceEqual(esperadas);

            // Ir ao processo do despacho escolhido (módulo Processos, processo escolhido, detalhe lido) e "só do processo escolhido" de volta aqui.
            var escolheuDoUm = j.EscolherDespachoNaLista(l => l.Despacho.Processo?.Numero == 1 && l.Despacho.Tipo == TipoDespacho.Correcao);
            await j.ExecutarComandoAsync(ComandosApp.DespachosIrAoProcesso);
            await j.AguardarLeiturasAsync();
            var foiAoProcesso = escolheuDoUm && j.ModuloAtual == Modulo.Processos && j.ProcessoEscolhido?.NomePasta.StartsWith("0001", StringComparison.Ordinal) == true
                && j.DetalheMostrado.Any(l => l.Texto == "dados_0001.json");
            await j.MudarModuloAsync(Modulo.Despachos);
            await j.AguardarLeiturasAsync();
            await j.ExecutarComandoAsync(ComandosApp.DespachosDoProcesso);
            var soDoUm = Datas();
            var ligado = faixa.Ligado(ComandosApp.DespachosDoProcesso);
            var textoDoUm = j.TextoContagemDespachos;
            await j.ExecutarComandoAsync(ComandosApp.DespachosDoProcesso);
            p["so_do_processo"] = new JsonArray(soDoUm.Select(d => (JsonNode)d).ToArray());
            p["contagem_do_processo"] = textoDoUm;
            var escopoOk = foiAoProcesso && soDoUm.SequenceEqual(["2099-02-20", "2099-01-15"]) && ligado && textoDoUm == "2 despachos · só do processo 0001/2099" && Datas().Length == 4;

            p["conferencias"] = new JsonObject
            {
                ["todos_por_data"] = todosOk, ["filtro_por_tipo"] = filtroOk, ["pesquisa_por_nome"] = pesquisaOk, ["abrir"] = abrirOk, ["agrupar_e_ordenar"] = agruparOk,
                ["ir_ao_processo_e_so_do_processo"] = escopoOk,
            };
            p["ok"] = todosOk && filtroOk && pesquisaOk && abrirOk && agruparOk && escopoOk;
        });

        await Passo("33_ajustes_pastas", async p =>
        {
            // Pasta inexistente: a mensagem exata com o botão "Abrir Ajustes", nos dois módulos (nada da pasta real é lido).
            var inexistente = Path.Combine(pasta, "nao-existe-processos");
            if (Directory.Exists(inexistente)) ApagarArvore(inexistente);
            j.DefinirPastaProcessos(inexistente);
            await j.MudarModuloAsync(Modulo.Processos);
            await j.AguardarLeiturasAsync();
            var mensagem = $"A pasta de processos não foi encontrada: {inexistente}. Escolha a pasta em Ajustes.";
            p["mensagem"] = j.AvisoPastaProcessos.Message;
            var botao = j.BotaoAbrirAjustesProcessos;
            var processosOk = j.AvisoPastaProcessos.IsOpen && j.AvisoPastaProcessos.Message == mensagem && botao.Content as string == "Abrir Ajustes"
                && j.ProcessosMostrados.Count == 0 && j.TextoContagemProcessos == "";
            await j.MudarModuloAsync(Modulo.Despachos);
            await j.AguardarLeiturasAsync();
            var despachosOk = j.AvisoPastaDespachos.IsOpen && j.AvisoPastaDespachos.Message == mensagem && j.DespachosMostrados.Count == 0;
            await CapturarXamlAsync(j.ElementoRaiz, Path.Combine(pasta, "33-janela-xaml-pasta-ausente.png"));

            // O botão leva à página Ajustes, que mostra a pasta em uso e avisa que ela não existe.
            await j.MudarModuloAsync(Modulo.Processos);
            await j.AguardarLeiturasAsync();
            ((IInvokeProvider)new ButtonAutomationPeer(j.BotaoAbrirAjustesProcessos).GetPattern(PatternInterface.Invoke)).Invoke();
            var foiAosAjustes = await EsperarAteAsync(() => Task.FromResult(j.ModuloAtual == Modulo.Ajustes && j.PaginaAjustesVisivel), 5000);
            await j.AguardarLeiturasAsync();
            var textoPasta = j.TextoPastaNosAjustes.Text;
            var avisoPasta = j.TextoAvisoPastaNosAjustes.Text;
            p["pagina_ajustes"] = new JsonObject { ["pasta"] = textoPasta, ["aviso"] = avisoPasta };
            // O botão abre direto Ajustes › Pastas e fontes de dados (auditoria §3.2).
            p["categoria_aberta"] = j.AjustesPagina.CategoriaAtual;
            var ajustesOk = foiAosAjustes && textoPasta == inexistente && avisoPasta.StartsWith("A pasta não foi encontrada", StringComparison.Ordinal)
                && j.AjustesPagina.CategoriaAtual == CategoriasAjustes.Pastas;
            await CapturarXamlAsync(j.ElementoRaiz, Path.Combine(pasta, "33-janela-xaml-ajustes-pasta.png"));

            // Escolher a pasta (seletor com resposta fixa) pelo botão: vale na hora, fica em ajustes.json e o aviso some.
            perguntas.PastaEscolhida = copiaProcessos;
            ((IInvokeProvider)new ButtonAutomationPeer(j.AjustesPagina.BotaoEscolherPasta).GetPattern(PatternInterface.Invoke)).Invoke();
            var escolheu = await EsperarAteAsync(() => Task.FromResult(j.PastaProcessosEscolhida == copiaProcessos), 5000);
            await j.AguardarLeiturasAsync();
            var guardada = JsonNode.Parse(File.ReadAllText(Path.Combine(PastaDados.Raiz, Ajustes.NomeArquivo)))?["pasta_processos"]?.GetValue<string>();
            var escolhaOk = escolheu && guardada == copiaProcessos && j.TextoPastaNosAjustes.Text == copiaProcessos
                && j.TextoAvisoPastaNosAjustes.Visibility == Microsoft.UI.Xaml.Visibility.Collapsed && perguntas.Feitas.Contains("escolher pasta");
            await j.MudarModuloAsync(Modulo.Processos);
            await j.AguardarLeiturasAsync();
            var voltou = j.ProcessosMostrados.Count == 4 && !j.AvisoPastaProcessos.IsOpen;
            p["conferencias"] = new JsonObject
            {
                ["mensagem_em_processos"] = processosOk, ["mensagem_em_despachos"] = despachosOk, ["botao_leva_aos_ajustes"] = ajustesOk,
                ["escolher_pasta"] = escolhaOk, ["lista_volta"] = voltou,
            };
            p["ok"] = processosOk && despachosOk && ajustesOk && escolhaOk && voltou;
        });

        await Passo("34_faixa_e_pesquisa_por_modulo", async p =>
        {
            // O relatório fica aberto atrás (com um item selecionado) enquanto se visita cada módulo.
            await j.MudarModuloAsync(Modulo.Relatorios);
            if (j.Sessao is null && !await j.AbrirPacoteAsync(pacoteLongo)) throw new InvalidOperationException("não abriu o longo: " + j.InfoMensagem.Message);
            var s = j.Sessao!;
            await j.SelecionarAsync(s.Revisao.Projeto.Incluidos[0].Id);
            string? Guardado(string chave) => JsonNode.Parse(File.ReadAllText(Path.Combine(PastaDados.Raiz, Ajustes.NomeArquivo)))?[chave]?.GetValue<string>();
            string? AbaGuardada(Modulo m) => JsonNode.Parse(File.ReadAllText(Path.Combine(PastaDados.Raiz, Ajustes.NomeArquivo)))?["aba_por_modulo"]?[m.ToString()]?.GetValue<string>();
            var dicas = new Dictionary<Modulo, string>
            {
                [Modulo.Relatorios] = "Pesquisar no relatório", [Modulo.Despachos] = "Pesquisar despachos", [Modulo.Processos] = "Pesquisar processos",
                [Modulo.Acompanhamento] = "Pesquisar na planilha",
                [Modulo.Legislacao] = "Pesquisar em todas as leis", // nenhuma lei aberta (Tarefa 18)
            };
            var linhas = new JsonArray();
            var tudoOk = true;
            foreach (var m in Faixas.Disponiveis)
            {
                await j.MudarModuloAsync(m);
                await j.AguardarLeiturasAsync();
                var def = Faixas.Para(m);
                var abas = j.FaixaAtual.Definicao!.Abas.Select(a => a.Nome).ToArray();
                var abasOk = j.FaixaAtual.Definicao.Modulo == m && abas.SequenceEqual(def.Abas.Select(a => a.Nome));
                var dicaOk = !dicas.TryGetValue(m, out var dicaEsperada) ? !j.CaixaPesquisaHabilitada : j.DicaDaPesquisa == dicaEsperada && j.CaixaPesquisaHabilitada;
                var semManipulador = j.ComandosSemManipulador();
                var abaAberta = j.FaixaAtual.AbaAtual;
                var padraoOk = abaAberta == (AbaGuardada(m) ?? def.Abas[def.AbaPadrao].Nome); // a lembrada, ou a padrão (a segunda; em Ajustes, a primeira)
                // Auditoria §1.5: o primário de cada módulo (Ajustes sem primário) e o trilho marcando o módulo.
                var primarioOk = j.FaixaAtual.IdPrimario == def.Primario?.Id && j.TrilhoAtual.Ativo == m && j.TrilhoAtual.EstadoAcessivel(m) == "Selecionado";
                var ok = abasOk && dicaOk && semManipulador.Count == 0 && padraoOk && j.ModuloAtual == m && primarioOk;
                tudoOk &= ok;
                linhas.Add(new JsonObject
                {
                    ["modulo"] = m.ToString(), ["primario"] = j.FaixaAtual.IdPrimario, ["rotulo_do_primario"] = j.FaixaAtual.RotuloPrimario, ["abas"] = new JsonArray(abas.Select(a => (JsonNode)a).ToArray()), ["aba_aberta"] = abaAberta, ["dica_da_pesquisa"] = j.DicaDaPesquisa,
                    ["caixa_habilitada"] = j.CaixaPesquisaHabilitada, ["comandos_sem_manipulador"] = new JsonArray(semManipulador.Select(c => (JsonNode)c).ToArray()), ["ok"] = ok,
                });
                await CapturarXamlAsync(j.ElementoRaiz, Path.Combine(pasta, $"34-janela-xaml-{m.ToString().ToLowerInvariant()}.png"));
            }
            p["modulos"] = linhas;


            // Módulo e aba lembrados: Exibir em Processos; sair e voltar mantém a aba; ajustes.json guarda a aba e o módulo.
            await j.MudarModuloAsync(Modulo.Processos);
            await j.AguardarLeiturasAsync();
            j.FaixaAtual.EscolherAba("Exibir");
            await Esperar(250);
            await j.MudarModuloAsync(Modulo.Despachos);
            await j.MudarModuloAsync(Modulo.Processos);
            var abaLembrada = j.FaixaAtual.AbaAtual == "Exibir" && AbaGuardada(Modulo.Processos) == "Exibir" && Guardado("modulo") == "Processos";
            j.FaixaAtual.EscolherAba("Página Inicial");
            await Esperar(250);

            // Cada módulo guarda o seu termo de pesquisa: "fulano" em Processos some em Despachos e volta ao voltar.
            await j.DigitarPesquisaAsync("fulano");
            await j.MudarModuloAsync(Modulo.Despachos);
            var vazioEmDespachos = j.TermoPesquisa == "" && j.DicaDaPesquisa == "Pesquisar despachos";
            await j.MudarModuloAsync(Modulo.Processos);
            var voltouTermo = j.TermoPesquisa == "fulano" && j.ProcessosMostrados.Count == 1;
            await j.DigitarPesquisaAsync("");
            var termosOk = vazioEmDespachos && voltouTermo;

            // Com Processos à vista, os comandos do relatório (Excluir, Desfazer) não mexem no relatório escondido.
            var historicoAntes = s.Revisao.HistoricoCompleto.Count;
            var incluidosAntes = s.Revisao.Projeto.Incluidos.Count;
            await j.ExecutarComandoAsync(ComandosApp.InicioExcluirRestaurar);
            await j.ExecutarComandoAsync(ComandosApp.EditarDesfazer);
            var escondidoIntacto = s.Revisao.HistoricoCompleto.Count == historicoAntes && s.Revisao.Projeto.Incluidos.Count == incluidosAntes
                && !j.InfoMensagemAtual.IsOpen && j.ModuloAtual == Modulo.Processos;

            // A pesquisa de Relatórios volta como estava: o termo digitado nas folhas é lembrado ao sair e voltar.
            await j.MudarModuloAsync(Modulo.Relatorios);
            await j.DigitarPesquisaAsync("verificacao");
            var total = j.PesquisaTotal;
            await j.MudarModuloAsync(Modulo.Processos);
            await j.MudarModuloAsync(Modulo.Relatorios);
            var pesquisaVolta = total > 0 && j.TermoPesquisa == "verificacao" && j.TextoResultadoPesquisa == $"1 de {total}";
            await j.DigitarPesquisaAsync("");
            p["conferencias"] = new JsonObject
            {
                ["faixas_e_dicas"] = tudoOk, ["aba_lembrada"] = abaLembrada, ["termo_por_modulo"] = termosOk, ["relatorio_escondido_intacto"] = escondidoIntacto,
                ["pesquisa_do_relatorio_volta"] = pesquisaVolta,
            };
            p["ok"] = tudoOk && abaLembrada && termosOk && escondidoIntacto && pesquisaVolta;

        });

        await Passo("35_pastas_intactas", async p =>
        {
            // Fecha o relatório (solta a trava) e compara a árvore com a de antes de tudo: só os .rpmvni das importações são novos.
            if (!await j.FecharSessaoAsync()) throw new InvalidOperationException("não fechou");
            var depois = FotografarArvore(copiaProcessos);
            var novos = depois.Keys.Except(antesDasPastas.Keys, StringComparer.OrdinalIgnoreCase).Order(StringComparer.Ordinal).ToList();
            var sumiram = antesDasPastas.Keys.Except(depois.Keys, StringComparer.OrdinalIgnoreCase).ToList();
            var mudaram = antesDasPastas.Where(kv => depois.TryGetValue(kv.Key, out var sha) && sha != kv.Value).Select(kv => kv.Key).ToList();
            p["arquivos_antes"] = antesDasPastas.Count;
            p["arquivos_depois"] = depois.Count;
            p["novos"] = new JsonArray(novos.Select(n => (JsonNode)n).ToArray());
            p["sumiram"] = new JsonArray(sumiram.Select(n => (JsonNode)n).ToArray());
            p["mudaram"] = new JsonArray(mudaram.Select(n => (JsonNode)n).ToArray());
            var esperadosNovos = new[]
            {
                Path.GetRelativePath(copiaProcessos, pmvrel1),
                Path.GetRelativePath(copiaProcessos, pmvrel2),
            };
            // Nenhum .lock, .bak ou .tmp ficou ao lado dos pacotes depois de fechar.
            var restos = depois.Keys.Where(k => k.EndsWith(".lock", StringComparison.OrdinalIgnoreCase) || k.EndsWith(".bak", StringComparison.OrdinalIgnoreCase)
                || k.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase)).ToList();
            p["restos"] = new JsonArray(restos.Select(n => (JsonNode)n).ToArray());
            p["ok"] = novos.SequenceEqual(esperadosNovos.Order(StringComparer.Ordinal), StringComparer.OrdinalIgnoreCase) && sumiram.Count == 0 && mudaram.Count == 0 && restos.Count == 0;
        });

        // ---------- Tarefa 16: Novo despacho (tipo, prévia editável, conferência das páginas, gravar e abrir) ----------
        // Numeração: o plano previa 34 a 38, mas 34 e 35 já são da Tarefa 13. Aqui: 36 correção (pela faixa de Relatórios), 37 aprovação
        // (pela faixa de Processos), 38 sem LibreOffice e depois Gerar PDF (pela faixa de Despachos), 39 não sobrescreve, 40 bloqueios.
        // Tudo numa CÓPIA separada da árvore fictícia (<pasta>\processos-despacho); o kit real é só lido no lugar (pasta do kit nos Ajustes);
        // o PDF sai do LibreOffice real (este roteiro roda fora do pacote do Claude, aberto pelo explorer.exe), com perfil e TEMP na pasta de
        // trabalho do app (tests\saida\dados-app\despachos). A data de hoje é fixa (2099-03-10). Nenhum arquivo é aberto fora (só registrado).
        var copiaDespacho = Path.Combine(pasta, "processos-despacho");
        var p0001 = Path.Combine(copiaDespacho, "2099", "0001 - 2099 - FULANO DE EXEMPLO (FICTICIO)");
        var pmvrelD = Path.Combine(p0001, "RELATORIO_0001_2099.RPMVNI");
        var pmvrelD2 = Path.Combine(p0001, "RELATORIO_0001_2099_2.RPMVNI");
        var etapa03 = Path.Combine(p0001, "DESPACHO 03 - 2099-03-10");
        var baseCorrecao = "DESPACHO_CORRECAO_1_2099_FULANO_DE_EXEMPLO_FICTICIO";
        var baseAprovacao = "DESPACHO_APROVACAO_1_2099_FULANO_DE_EXEMPLO_FICTICIO";
        var kitEnv = Environment.GetEnvironmentVariable("PMVNI_KIT_RAIZ");
        var kitReal = string.IsNullOrWhiteSpace(kitEnv) ? Ajustes.PastaKitPadrao : kitEnv;
        var antesDoDespacho = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        string[] kitAntes = [];
        var gravadosNaCopia = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        // Onda 1, item 11: o conversor real medido (cada conversão do LibreOffice, em ms), para a 1ª e a 2ª com o perfil persistente.
        var conversorReal = new ConversorMedido(j.Conversor);
        var preparadoDespacho = false;
        bool Mesmo(string? a, string? b) => a is not null && b is not null && string.Equals(Path.GetFullPath(a), Path.GetFullPath(b), StringComparison.OrdinalIgnoreCase);
        string Sha(string arquivo) => Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(arquivo)));
        void Anotar(Entrega e) { foreach (var a in new[] { e.Docx, e.Pdf, e.Recibo }) if (a is not null) gravadosNaCopia.Add(Path.GetRelativePath(copiaDespacho, a)); }
        void Invocar(Microsoft.UI.Xaml.Controls.Button b) => ((IInvokeProvider)new ButtonAutomationPeer(b).GetPattern(PatternInterface.Invoke)).Invoke();
        void Exigir() { if (!preparadoDespacho) throw new InvalidOperationException("a preparação do passo 36 não terminou"); }
        // Marca todas as páginas (botão "Marcar todas") e espera "Gravar" habilitar.
        async Task<bool> MarcarTodasAsync()
        {
            Invocar(j.NovoDespacho.BotaoMarcarTodas);
            return await EsperarAteAsync(() => Task.FromResult(j.NovoDespacho.BotaoGravar.IsEnabled), 5000);
        }

        await Passo("36_novo_despacho_correcao", async p =>
        {
            // Preparação comum (vale para 36–40): a cópia da árvore, o kit real nos Ajustes, hoje fixo e o curto do 0001 importado.
            Environment.SetEnvironmentVariable("PMVNI_KIT_RAIZ", null); // o kit vem só dos Ajustes (o passo 40 troca a pasta)
            // O perfil do LibreOffice (<dados>\lo) começa do zero nesta rodada: a 1ª conversão mede a inicialização dele (passo 43).
            var perfilLo = Path.Combine(PastaDados.Raiz, "lo");
            if (Directory.Exists(perfilLo)) ApagarArvore(perfilLo);
            if (Directory.Exists(copiaDespacho)) ApagarArvore(copiaDespacho);
            CopiarArvore(Path.Combine(corpus, "processos"), copiaDespacho);
            foreach (var (k, v) in FotografarArvore(copiaDespacho)) antesDoDespacho[k] = v;
            kitAntes = RetratoDoKit(kitReal);
            j.DefinirPastaKit(kitReal);
            j.DefinirPastaProcessos(copiaDespacho);
            j.Hoje = () => new DateOnly(2099, 3, 10);
            j.Conversor = conversorReal;
            var json = Path.Combine(pasta, "curto-0001.json");
            var no = JsonNode.Parse(await File.ReadAllTextAsync(Path.Combine(corpus, "curto.json")))!;
            no["capa"]!["processo"] = "0001/2099";
            no["capa"]!["requerente"] = "FULANO DE EXEMPLO (FICTICIO)";
            await File.WriteAllTextAsync(json, no.ToJsonString());
            if (!await j.ImportarParaAsync(json, pmvrelD)) throw new InvalidOperationException("não importou o curto-0001: " + j.InfoMensagem.Message);
            await j.AguardarNovoDespachoAsync();
            preparadoDespacho = true;
            p["libreoffice"] = conversorReal.Versao;
            p["kit"] = kitReal;

            // Pela faixa de Relatórios, com o pacote aberto: a página abre em Despachos com tudo sugerido.
            await j.MudarModuloAsync(Modulo.Relatorios);
            j.FaixaAtual.EscolherAba("Página Inicial");
            await Esperar(250);
            var habilitado = j.FaixaAtual.Habilitado(ComandosApp.DespachosNovoCorrecao) && j.FaixaAtual.Habilitado(ComandosApp.DespachosNovoAprovacao);
            await j.ExecutarComandoAsync(ComandosApp.DespachosNovoCorrecao);
            await j.AguardarNovoDespachoAsync();
            var s = j.DespachoEmEdicao ?? throw new InvalidOperationException("a página Novo despacho não abriu: " + j.InfoMensagemAtual.Message);
            var origemOk = j.ModuloAtual == Modulo.Despachos && j.PaginaNovoDespachoVisivel && !j.PaginaDespachosVisivel && s.Passo == PassoNovoDespacho.Conteudo
                && s.Processo?.Numero == 1 && Mesmo(s.CaminhoPacote, pmvrelD) && s.Etapa is { Nome: "DESPACHO 03 - 2099-03-10", Nova: true }
                && j.FaixaAtual.Habilitado(ComandosApp.DespachosNovoAprovacao);
            var exigencias = s.Rascunho!.Pendencias.Select(x => "ITEM " + x.Numero.ToString("D2", CultureInfo.InvariantCulture)).ToArray();
            p["exigencias"] = new JsonArray(exigencias.Select(x => (JsonNode)x).ToArray());
            var previa = j.NovoDespacho.TextoDaPrevia;
            var previaOk = previa.Contains("Protocolo nº: 0001/2099", StringComparison.Ordinal) && j.NovoDespacho.BotaoGerar.IsEnabled;
            var exigenciasOk = exigencias.SequenceEqual(["ITEM 02", "ITEM 03"]);
            await CapturarXamlAsync(j.ElementoRaiz, Path.Combine(pasta, "36-janela-xaml-novo-despacho.png"));

            // Gerar e conferir com o LibreOffice real: as páginas aparecem; nada ainda na pasta do processo.
            await j.GerarEConferirAsync();
            var prep = s.Preparacao;
            string? leitor = null;
            try { if (prep?.Pdf is { } pdf) leitor = InfoPdf.Ler(pdf).Paginas.ToString(CultureInfo.InvariantCulture); }
            catch (Exception ex) { leitor = "ERRO: " + ex.Message; }
            p["preparacao"] = new JsonObject
            {
                ["paginas"] = prep?.Paginas, ["fontes"] = new JsonArray((prep?.Fontes ?? []).Select(f => (JsonNode)f).ToArray()), ["infopdf"] = leitor,
                ["sem_pdf_motivo"] = prep?.SemPdfMotivo, ["mensagem"] = prep?.MensagemSemPdf, ["erros"] = new JsonArray((prep?.Erros ?? []).Select(f => (JsonNode)f).ToArray()),
                ["texto_fontes"] = j.NovoDespacho.TextoFontes.Text,
            };
            var pdfOk = prep is { Pdf: not null, Erros.Count: 0 } && prep.Paginas >= 1 && prep.Fontes.Any(f => f.StartsWith("Verdana", StringComparison.Ordinal))
                && leitor == prep.Paginas?.ToString(CultureInfo.InvariantCulture) && j.NovoDespacho.CaixasDasPaginas.Count == prep.Paginas
                && j.NovoDespacho.TextoFontes.Text.StartsWith("Fontes do PDF: Verdana", StringComparison.Ordinal);
            var nadaAntes = !Directory.Exists(etapa03) && !j.NovoDespacho.BotaoGravar.IsEnabled;
            var marcou = await MarcarTodasAsync();
            await CapturarXamlAsync(j.ElementoRaiz, Path.Combine(pasta, "36-janela-xaml-conferencia.png"));

            // Gravar: os 3 arquivos na pasta nova, validados como o kit; o recibo confere; a lista volta com o novo escolhido.
            var e = await j.GravarDespachoAsync() ?? throw new InvalidOperationException("não gravou: " + j.InfoMensagemAtual.Message);
            Anotar(e);
            var modelo = j.ModelosDoKit!.Modelos.Single(m => m.Tipo == TipoDespacho.Correcao);
            var comparar = ValidacaoDespacho.Comparar(await File.ReadAllBytesAsync(modelo.Caminho), await File.ReadAllBytesAsync(e.Docx));
            var recibo = ReciboDespacho.Ler(e.Recibo);
            var arquivosOk = Mesmo(e.Pasta, etapa03) && Mesmo(e.Docx, Path.Combine(etapa03, baseCorrecao + ".docx"))
                && Mesmo(e.Pdf, Path.Combine(etapa03, baseCorrecao + ".pdf")) && Mesmo(e.Recibo, Path.Combine(etapa03, baseCorrecao + ".recibo-editor.json"))
                && Directory.GetFiles(etapa03).Length == 3 && comparar.Count == 0
                && string.Equals(recibo["docx"]?["sha256"]?.GetValue<string>(), Sha(e.Docx), StringComparison.OrdinalIgnoreCase)
                && string.Equals(recibo["pdf"]?["sha256"]?.GetValue<string>(), Sha(e.Pdf!), StringComparison.OrdinalIgnoreCase)
                && recibo["sem_pdf_motivo"] is null && recibo["paginas_conferidas"]?["paginas"]?.AsArray().Count == prep!.Paginas;
            p["arquivos"] = new JsonArray(Directory.GetFiles(etapa03).Select(f => (JsonNode)Path.GetFileName(f)).ToArray());
            p["validacao"] = new JsonArray(comparar.Select(c => (JsonNode)c).ToArray());
            var aviso = j.AvisoDespachoGravado;
            p["aviso"] = aviso.Message;
            var escolhido = j.DespachoEscolhido?.Despacho;
            var listaOk = j.PaginaDespachosVisivel && !j.PaginaNovoDespachoVisivel && aviso.IsOpen && aviso.Title == "Despacho gravado"
                && aviso.Message == $"3 arquivos em {etapa03}. Recibo: {baseCorrecao}.RECIBO-EDITOR.JSON."
                && escolhido is { Tipo: TipoDespacho.Correcao, Numero: 3 } && escolhido.Data == new DateOnly(2099, 3, 10) && Mesmo(escolhido.Pasta, etapa03);
            await CapturarXamlAsync(j.ElementoRaiz, Path.Combine(pasta, "36-janela-xaml-despacho-gravado.png"));
            AberturaExterna.Registradas.Clear();
            Invocar(j.BotaoAbrirPdfGravado);
            var abriuPdf = await EsperarAteAsync(() => Task.FromResult(AberturaExterna.Registradas.Contains(e.Pdf!)), 5000);
            p["conferencias"] = new JsonObject
            {
                ["menu_habilitado"] = habilitado, ["origem_sugerida"] = origemOk, ["duas_exigencias"] = exigenciasOk, ["previa"] = previaOk, ["pdf_do_libreoffice"] = pdfOk,
                ["nada_antes_de_gravar"] = nadaAntes, ["marcar_todas"] = marcou, ["tres_arquivos_validados"] = arquivosOk, ["lista_com_o_novo"] = listaOk, ["abrir_pdf"] = abriuPdf,
            };
            p["ok"] = habilitado && origemOk && exigenciasOk && previaOk && pdfOk && nadaAntes && marcou && arquivosOk && listaOk && abriuPdf;
        });

        await Passo("36b_correcao_sem_ia", async p =>
        {
            // Tarefa 15: o Novo despacho de correção com relatório monta as exigências em código (ResumoExigencias), sem IA, e diz isso;
            // a caixa de instrução ("Pedir à IA") continua à mão, mas nada é pedido sozinho.
            Exigir();
            await j.MudarModuloAsync(Modulo.Despachos);
            await j.AguardarLeiturasAsync();
            j.FaixaAtual.EscolherAba("Página Inicial");
            await Esperar(250);
            int iniciadosAntes;
            lock (programasIniciados) iniciadosAntes = programasIniciados.Count;
            await j.ExecutarComandoAsync(ComandosApp.DespachosNovoCorrecao);
            await j.AguardarNovoDespachoAsync();
            var s = j.DespachoEmEdicao ?? throw new InvalidOperationException("a página não abriu: " + j.InfoMensagemAtual.Message);
            var r = s.Rascunho ?? throw new InvalidOperationException("o rascunho não foi montado");
            var esperadas = s.Pacote is { } pac ? ResumoExigencias.Pendentes(ResumoExigencias.DoProjeto(pac.Conteudo.Projeto)) : [];
            p["exigencias"] = new JsonArray(r.Pendencias.Select(x => (JsonNode)("ITEM " + x.Numero.ToString("D2", CultureInfo.InvariantCulture) + ": " + x.Texto)).ToArray());
            var exigenciasOk = esperadas.Count > 0 && r.Pendencias.Select(x => (x.ItemId, x.Texto, x.Fundamento)).SequenceEqual(esperadas.Select(x => (x.Id, x.Texto, x.Fundamento)))
                && r.Pendencias.All(x => !x.Editada);
            var aviso = j.InfoMensagemAtual;
            p["aviso"] = aviso.Title + " · " + aviso.Message;
            var avisoOk = aviso.IsOpen && aviso.Title == FluxoNovoDespacho.TituloExigenciasSemIa && aviso.Message == FluxoNovoDespacho.ExigenciasSemIa(r);
            await Esperar(500);
            int iniciadosDepois;
            lock (programasIniciados) iniciadosDepois = programasIniciados.Count;
            var n = j.NovoDespacho;
            var semIa = iniciadosDepois == iniciadosAntes && !n.AnelInstrucao.IsActive && n.BotaoAplicarInstrucao.Visibility == Visibility.Visible;
            await CapturarXamlAsync(j.ElementoRaiz, Path.Combine(pasta, "36b-janela-xaml-correcao-sem-ia.png"));
            p["conferencias"] = new JsonObject { ["exigencias_do_relatorio"] = exigenciasOk, ["aviso_sem_ia"] = avisoOk, ["nenhuma_ia_chamada"] = semIa };
            p["ok"] = exigenciasOk && avisoOk && semIa;
        });

        await Passo("37_novo_despacho_aprovacao", async p =>
        {
            Exigir();
            await j.MudarModuloAsync(Modulo.Processos);
            await j.AguardarLeiturasAsync();
            await j.EscolherProcessoNaListaAsync("0001");
            j.FaixaAtual.EscolherAba("Página Inicial");
            await Esperar(250);
            var shasCorrecao = Directory.GetFiles(etapa03).ToDictionary(f => f, Sha);
            perguntas.Confirmar = true; // "Emitir mesmo assim"
            var feitasAntes = perguntas.Feitas.Count;
            await j.ExecutarComandoAsync(ComandosApp.DespachosNovoAprovacao);
            await j.AguardarNovoDespachoAsync();
            var s = j.DespachoEmEdicao ?? throw new InvalidOperationException("a página não abriu: " + j.InfoMensagemAtual.Message);
            var esperado = ConteudoDespacho.Avisos(TipoDespacho.Aprovacao, s.Pacote!.Conteudo.Projeto);
            p["aviso"] = esperado.FirstOrDefault();
            var avisoOk = esperado.Count == 1 && esperado[0].StartsWith("O relatório tem 2 itens com situação diferente de ATENDE", StringComparison.Ordinal)
                && s.AvisosConfirmados.SequenceEqual(esperado) && perguntas.Feitas.Skip(feitasAntes).Contains("confirmar Emitir a aprovação?");
            var faltando = s.Rascunho!.Faltando();
            p["faltando"] = new JsonArray(faltando.Select(f => (JsonNode)f).ToArray());
            var faltandoOk = faltando.SequenceEqual(["Tipo de obra (obra nova, alteração de obra ou ampliação de obra)", "Área total a construir (m², ex.: 210,52)"])
                && j.NovoDespacho.LinhasFaltando.SequenceEqual(faltando) && !j.NovoDespacho.BotaoGerar.IsEnabled
                && j.NovoDespacho.TextoDaPrevia.Contains("[preencher: ", StringComparison.Ordinal);
            await CapturarXamlAsync(j.ElementoRaiz, Path.Combine(pasta, "37-janela-xaml-aprovacao-faltando.png"));
            j.NovoDespacho.CaixaObraNova.IsChecked = true;
            j.NovoDespacho.CaixaArea.Text = "210,52";
            var habilitou = await EsperarAteAsync(() => Task.FromResult(j.NovoDespacho.BotaoGerar.IsEnabled), 5000) && s.Rascunho.AreaTotal == "210,52";
            // A etapa existente (a da correção): o que já foi preenchido continua.
            await j.EscolherEtapaAsync("DESPACHO 03 - 2099-03-10");
            var etapaOk = s.Etapa is { Nome: "DESPACHO 03 - 2099-03-10", Nova: false } && s.Rascunho!.Faltando().Count == 0 && j.NovoDespacho.BotaoGerar.IsEnabled
                && j.NovoDespacho.TextoDaPrevia.Contains("obra nova", StringComparison.Ordinal) && j.NovoDespacho.TextoDaPrevia.Contains("210,52", StringComparison.Ordinal);
            await CapturarXamlAsync(j.ElementoRaiz, Path.Combine(pasta, "37-janela-xaml-aprovacao-preenchida.png"));
            await j.GerarEConferirAsync();
            var pdfOk = s.Preparacao is { Pdf: not null, Erros.Count: 0 } && j.NovoDespacho.CaixasDasPaginas.Count == s.Preparacao.Paginas;
            var marcou = await MarcarTodasAsync();
            var e = await j.GravarDespachoAsync() ?? throw new InvalidOperationException("não gravou: " + j.InfoMensagemAtual.Message);
            Anotar(e);
            var recibo = ReciboDespacho.Ler(e.Recibo);
            var arquivosOk = Mesmo(e.Docx, Path.Combine(etapa03, baseAprovacao + ".docx")) && Mesmo(e.Pdf, Path.Combine(etapa03, baseAprovacao + ".pdf"))
                && Mesmo(e.Recibo, Path.Combine(etapa03, baseAprovacao + ".recibo-editor.json")) && Directory.GetFiles(etapa03).Length == 6
                && shasCorrecao.All(kv => File.Exists(kv.Key) && Sha(kv.Key) == kv.Value)
                && recibo["avisos_confirmados"]!.AsArray().Select(a => a!.GetValue<string>()).SequenceEqual(esperado)
                && recibo["etapa"]?["nova"]?.GetValue<bool>() == false;
            p["arquivos"] = new JsonArray(Directory.GetFiles(etapa03).Select(f => Path.GetFileName(f)).Order(StringComparer.Ordinal).Select(f => (JsonNode)f).ToArray());
            p["conferencias"] = new JsonObject
            {
                ["aviso_confirmado"] = avisoOk, ["faltando_bloqueia_gerar"] = faltandoOk, ["preencher_habilita"] = habilitou, ["etapa_existente"] = etapaOk,
                ["pdf"] = pdfOk, ["marcar_todas"] = marcou, ["arquivos_e_recibo"] = arquivosOk,
            };
            p["ok"] = avisoOk && faltandoOk && habilitou && etapaOk && pdfOk && marcou && arquivosOk;
        });

        await Passo("38_despacho_sem_libreoffice", async p =>
        {
            Exigir();
            await j.MudarModuloAsync(Modulo.Despachos);
            await j.AguardarLeiturasAsync();
            j.FaixaAtual.EscolherAba("Página Inicial");
            await Esperar(250);
            j.Conversor = new ConversorSemLibreOffice();
            await j.ExecutarComandoAsync(ComandosApp.DespachosNovoCorrecao);
            await j.AguardarNovoDespachoAsync();
            var s = j.DespachoEmEdicao ?? throw new InvalidOperationException("a página não abriu: " + j.InfoMensagemAtual.Message);
            var etapa04 = Path.Combine(p0001, "DESPACHO 04 - 2099-03-10");
            var origemOk = s.Processo?.Numero == 1 && s.Etapa is { Nome: "DESPACHO 04 - 2099-03-10", Nova: true };
            await j.GerarEConferirAsync();
            var semPdf = "O LibreOffice não está instalado neste computador. O despacho será gravado só em Word (DOCX). Para o PDF, rode o instalador do kit "
                + "(INSTALAR_KIT_PMVNI.cmd) e use Despachos › Gerar PDF.";
            var n = j.NovoDespacho;
            p["mensagem"] = n.AvisoSemPdf.Message;
            var avisoOk = s.Passo == PassoNovoDespacho.Conferencia && n.AvisoSemPdf.IsOpen && n.AvisoSemPdf.Message == semPdf
                && n.BotaoGravar.Content as string == "Gravar só o Word (.docx)" && n.BotaoGravar.IsEnabled && n.CaixasDasPaginas.Count == 0;
            await CapturarXamlAsync(j.ElementoRaiz, Path.Combine(pasta, "38-janela-xaml-sem-libreoffice.png"));
            var e = await j.GravarDespachoAsync() ?? throw new InvalidOperationException("não gravou: " + j.InfoMensagemAtual.Message);
            Anotar(e);
            var recibo = ReciboDespacho.Ler(e.Recibo);
            var soDocx = e.Pdf is null && Mesmo(e.Pasta, etapa04) && Directory.GetFiles(etapa04).Length == 2 && !File.Exists(Path.ChangeExtension(e.Docx, ".pdf"))
                && recibo["sem_pdf_motivo"]?.GetValue<string>() == "SEM_LIBREOFFICE" && recibo["pdf"] is null
                && j.AvisoDespachoGravado.Message == $"2 arquivos em {etapa04}. Recibo: {baseCorrecao}.RECIBO-EDITOR.JSON.";
            var shaDocx = Sha(e.Docx);

            // O conversor real volta: Despachos › Gerar PDF nesse despacho (o escolhido na lista) → páginas → marcar → gravar só o PDF.
            j.Conversor = conversorReal;
            await j.AguardarLeiturasAsync();
            var gerarHabilitado = Mesmo(j.DocxSemPdf, e.Docx) && j.FaixaAtual.Habilitado(ComandosApp.DespachosGerarPdf) && Mesmo(j.DespachoEscolhido?.Despacho.Pasta, etapa04);
            await j.ExecutarComandoAsync(ComandosApp.DespachosGerarPdf);
            var s2 = j.DespachoEmEdicao;
            var paginasOk = s2 is { SoPdf: true, Passo: PassoNovoDespacho.Conferencia, Preparacao: { Pdf: not null, Erros.Count: 0 } }
                && n.CaixasDasPaginas.Count == s2.Preparacao.Paginas && !n.BotaoGravar.IsEnabled;
            await CapturarXamlAsync(j.ElementoRaiz, Path.Combine(pasta, "38-janela-xaml-gerar-pdf.png"));
            var marcou = await MarcarTodasAsync();
            var e2 = await j.GravarDespachoAsync() ?? throw new InvalidOperationException("não gravou o PDF: " + j.InfoMensagemAtual.Message);
            Anotar(e2);
            var recibo2 = ReciboDespacho.Ler(e2.Recibo);
            var pdfOk = Mesmo(e2.Pdf, Path.ChangeExtension(e.Docx, ".pdf")) && File.Exists(e2.Pdf!) && Sha(e.Docx) == shaDocx && Mesmo(e2.Recibo, e.Recibo)
                && recibo2["sem_pdf_motivo"] is null && string.Equals(recibo2["pdf"]?["sha256"]?.GetValue<string>(), Sha(e2.Pdf!), StringComparison.OrdinalIgnoreCase)
                && Directory.GetFiles(etapa04).Length == 3 && j.DocxSemPdf is null && !j.FaixaAtual.Habilitado(ComandosApp.DespachosGerarPdf);
            p["arquivos"] = new JsonArray(Directory.GetFiles(etapa04).Select(f => Path.GetFileName(f)).Order(StringComparer.Ordinal).Select(f => (JsonNode)f).ToArray());
            p["conferencias"] = new JsonObject
            {
                ["etapa_nova"] = origemOk, ["aviso_sem_pdf"] = avisoOk, ["so_docx"] = soDocx, ["gerar_pdf_habilitado"] = gerarHabilitado, ["paginas"] = paginasOk,
                ["marcar_todas"] = marcou, ["pdf_gravado"] = pdfOk,
            };
            p["ok"] = origemOk && avisoOk && soDocx && gerarHabilitado && paginasOk && marcou && pdfOk;
        });

        await Passo("39_despacho_nao_sobrescreve", async p =>
        {
            Exigir();
            j.Conversor = conversorReal;
            await j.MudarModuloAsync(Modulo.Despachos);
            await j.AguardarLeiturasAsync();
            var antes = Directory.GetFiles(etapa03).ToDictionary(f => f, Sha);
            await j.ExecutarComandoAsync(ComandosApp.DespachosNovoCorrecao);
            await j.AguardarNovoDespachoAsync();
            _ = j.DespachoEmEdicao ?? throw new InvalidOperationException("a página não abriu: " + j.InfoMensagemAtual.Message);
            await j.EscolherEtapaAsync("DESPACHO 03 - 2099-03-10");
            await j.GerarEConferirAsync();
            var marcou = await MarcarTodasAsync();
            var e = await j.GravarDespachoAsync() ?? throw new InvalidOperationException("não gravou: " + j.InfoMensagemAtual.Message);
            Anotar(e);
            var b2 = baseCorrecao + " (2)";
            var nomesOk = Mesmo(e.Docx, Path.Combine(etapa03, b2 + ".docx")) && Mesmo(e.Pdf, Path.Combine(etapa03, b2 + ".pdf"))
                && Mesmo(e.Recibo, Path.Combine(etapa03, b2 + ".recibo-editor.json"));
            var intactos = antes.All(kv => File.Exists(kv.Key) && Sha(kv.Key) == kv.Value) && Directory.GetFiles(etapa03).Length == antes.Count + 3;
            var temporarios = Directory.GetFiles(copiaDespacho, "*.tmp", SearchOption.AllDirectories);
            p["arquivos"] = new JsonArray(Directory.GetFiles(etapa03).Select(f => Path.GetFileName(f)).Order(StringComparer.Ordinal).Select(f => (JsonNode)f).ToArray());
            p["temporarios"] = new JsonArray(temporarios.Select(f => (JsonNode)Path.GetRelativePath(copiaDespacho, f)).ToArray());
            p["conferencias"] = new JsonObject { ["marcar_todas"] = marcou, ["nomes_com_2"] = nomesOk, ["anteriores_intactos"] = intactos, ["sem_tmp"] = temporarios.Length == 0 };
            p["ok"] = marcou && nomesOk && intactos && temporarios.Length == 0;
        });

        await Passo("40_despacho_bloqueios", async p =>
        {
            Exigir();
            var n = j.NovoDespacho;
            // (a) Erro da conferência no pacote aberto (um item novo por preencher): desde 30/11/2026 os erros da conferência do
            // relatório NÃO bloqueiam o despacho; ele segue para o passo 2 sem aviso de bloqueio.
            if (!Mesmo(j.Sessao?.Caminho, pmvrelD) && !await j.AbrirPacoteAsync(pmvrelD)) throw new InvalidOperationException("não abriu: " + j.InfoMensagem.Message);
            await j.MudarModuloAsync(Modulo.Relatorios);
            var sessaoA = j.Sessao!;
            await j.AplicarAsync(new CriarItem(IdItem.Novo(DateTimeOffset.UtcNow, RandomNumberGenerator.Create())));
            var erros = ConferenciaRevisao.Erros(sessaoA.Revisao.Projeto);
            await j.ExecutarComandoAsync(ComandosApp.DespachosNovoCorrecao);
            await j.AguardarNovoDespachoAsync();
            var sa = j.DespachoEmEdicao;
            p["erros_da_revisao"] = new JsonArray(erros.Select(x => (JsonNode)x).ToArray());
            p["bloqueio_a"] = n.AvisoBloqueio.Message;
            var aOk = erros.Count == 1 && sa is { Passo: PassoNovoDespacho.Conteudo } && sa.Rascunho is not null && sa.Bloqueios.Count == 0
                && !n.AvisoBloqueio.IsOpen && n.PainelConteudo.Visibility == Visibility.Visible;
            await CapturarXamlAsync(j.ElementoRaiz, Path.Combine(pasta, "40-janela-xaml-erro-nao-bloqueia.png"));
            var confirmarAntes = perguntas.Confirmar;
            perguntas.Confirmar = true; // passo 2: "Descartar o despacho em edição?" → Descartar
            await j.MudarModuloAsync(Modulo.Relatorios);
            perguntas.Confirmar = confirmarAntes;
            await j.ExecutarComandoAsync(ComandosApp.EditarDesfazer);
            var desfez = ConferenciaRevisao.Erros(sessaoA.Revisao.Projeto).Count == 0 && await j.GravarAgoraAsync() && j.DespachoEmEdicao is null;

            // (b) A análise da IA da cópia (capa 9001/2026) importada como _2 e escolhida como relatório base: o processo não confere.
            var dados = Directory.GetFiles(Path.Combine(p0001, ".pmvni-ai"), "dados_0001.json", SearchOption.AllDirectories).Single();
            if (!await j.ImportarParaAsync(dados, pmvrelD2)) throw new InvalidOperationException("não importou o dados_0001: " + j.InfoMensagem.Message);
            await j.MudarModuloAsync(Modulo.Processos);
            await j.AguardarLeiturasAsync();
            await j.EscolherProcessoNaListaAsync("0001");
            await j.ExecutarComandoAsync(ComandosApp.DespachosNovoCorrecao);
            await j.AguardarNovoDespachoAsync();
            var sb = j.DespachoEmEdicao ?? throw new InvalidOperationException("a página não abriu: " + j.InfoMensagemAtual.Message);
            await j.EscolherRelatorioAsync(pmvrelD); // o outro relatório abre o passo 2…
            var outroAbre = sb.Passo == PassoNovoDespacho.Conteudo;
            await j.EscolherRelatorioAsync(pmvrelD2); // …e o da análise errada para no passo 1
            var msgB = "O processo da capa (9001/2026) não é o da pasta (0001/2099). Confira se o relatório é deste processo.";
            p["bloqueio_b"] = n.AvisoBloqueio.Message;
            var bOk = outroAbre && Mesmo(sb.CaminhoPacote, pmvrelD2) && sb.Passo == PassoNovoDespacho.Origem && sb.Rascunho is null && sb.Bloqueios.Contains(msgB)
                && n.AvisoBloqueio.IsOpen && n.AvisoBloqueio.Message.Split(Environment.NewLine).Contains(msgB);
            await CapturarXamlAsync(j.ElementoRaiz, Path.Combine(pasta, "40-janela-xaml-bloqueio-processo.png"));

            // (c) Kit vazio nos Ajustes e nada instalado:
            // os dois tipos desabilitados com o motivo; o kit volta.
            await j.MudarModuloAsync(Modulo.Processos);
            var kitVazio = Path.Combine(pasta, "kit-vazio");
            if (Directory.Exists(kitVazio)) ApagarArvore(kitVazio);
            Directory.CreateDirectory(kitVazio);
            // Um computador sem kit: com a pasta escolhida vazia, o app ainda procuraria no kit instalado e no padrão do OneDrive (reserva);
            // o PMVNI_KIT_RAIZ faz valer só a pasta indicada.
            var kitRaizAntes = Environment.GetEnvironmentVariable("PMVNI_KIT_RAIZ");
            Environment.SetEnvironmentVariable("PMVNI_KIT_RAIZ", kitVazio);
            j.DefinirPastaKit(kitVazio);
            await j.AguardarNovoDespachoAsync();
            var msgC = FontesModelos.NaoEncontrados(kitVazio);
            var faixa = j.FaixaAtual;
            p["dica_c"] = faixa.Dica(ComandosApp.DespachosNovoCorrecao);
            var desabilitados = !faixa.Habilitado(ComandosApp.DespachosNovoCorrecao) && !faixa.Habilitado(ComandosApp.DespachosNovoAprovacao)
                && faixa.Dica(ComandosApp.DespachosNovoCorrecao) == msgC && faixa.Dica(ComandosApp.DespachosNovoAprovacao) == msgC
                && j.TextoModelosNosAjustes.Text.StartsWith("Correção: " + msgC + Environment.NewLine + "Aprovação: " + msgC, StringComparison.Ordinal); // depois vêm Retirada, Devolução e Uso geral
            var cDurante = new JsonObject { ["hab_correcao"] = faixa.Habilitado(ComandosApp.DespachosNovoCorrecao), ["hab_aprovacao"] = faixa.Habilitado(ComandosApp.DespachosNovoAprovacao), ["dica_aprovacao"] = faixa.Dica(ComandosApp.DespachosNovoAprovacao), ["ajustes_durante"] = j.TextoModelosNosAjustes.Text, ["msg_c"] = msgC };
            await j.ExecutarComandoAsync(ComandosApp.DespachosNovoCorrecao);
            var naoAbriu = j.DespachoEmEdicao is null && j.InfoMensagemAtual.IsOpen && j.InfoMensagemAtual.Message.Contains(msgC.TrimEnd('.'), StringComparison.Ordinal);
            await j.MudarModuloAsync(Modulo.Ajustes);
            await CapturarXamlAsync(j.ElementoRaiz, Path.Combine(pasta, "40-janela-xaml-kit-vazio.png"));
            Environment.SetEnvironmentVariable("PMVNI_KIT_RAIZ", kitRaizAntes);
            j.DefinirPastaKit(kitReal);
            await j.AguardarNovoDespachoAsync();
            await j.MudarModuloAsync(Modulo.Processos); // os botões do despacho ficam na faixa de Processos, não na de Ajustes
            var voltou = j.FaixaAtual.Habilitado(ComandosApp.DespachosNovoCorrecao) && j.FaixaAtual.Habilitado(ComandosApp.DespachosNovoAprovacao)
                && j.TextoModelosNosAjustes.Text.Split(Environment.NewLine) is var linhasAjustes
                && linhasAjustes.Take(2).SequenceEqual(["Correção: disponível", "Aprovação: disponível"])
                && linhasAjustes.Count(l => l.StartsWith("Modelos lidos de: ", StringComparison.Ordinal)) == 1; // Retirada, Devolução e Uso geral vêm antes da origem
            var cOk = desabilitados && naoAbriu && voltou;
            p["c_detalhes"] = new JsonObject
            {
                ["desabilitados"] = desabilitados, ["nao_abriu"] = naoAbriu, ["voltou"] = voltou,
                ["ajustes_depois"] = j.TextoModelosNosAjustes.Text, ["mensagem"] = j.InfoMensagemAtual.Message, ["durante"] = cDurante,
            };

            // (e) Com o despacho no passo 2, trocar de módulo pergunta: "Continuar editando" fica na página; "Descartar" fecha sem gravar nada.
            await j.MudarModuloAsync(Modulo.Processos);
            await j.AguardarLeiturasAsync();
            await j.EscolherProcessoNaListaAsync("0001");
            await j.ExecutarComandoAsync(ComandosApp.DespachosNovoCorrecao);
            await j.AguardarNovoDespachoAsync();
            var se = j.DespachoEmEdicao ?? throw new InvalidOperationException("a página não abriu: " + j.InfoMensagemAtual.Message);
            await j.EscolherRelatorioAsync(pmvrelD);
            var noPasso2 = se.Passo == PassoNovoDespacho.Conteudo;
            var feitasE = perguntas.Feitas.Count;
            perguntas.Confirmar = false; // "Continuar editando"
            await j.MudarModuloAsync(Modulo.Relatorios);
            var ficou = j.ModuloAtual == Modulo.Despachos && ReferenceEquals(j.DespachoEmEdicao, se) && j.PaginaNovoDespachoVisivel
                && perguntas.Feitas.Skip(feitasE).Contains("confirmar Descartar o despacho em edição?");
            perguntas.Confirmar = true; // "Descartar"
            await j.MudarModuloAsync(Modulo.Relatorios);
            var descartou = j.ModuloAtual == Modulo.Relatorios && j.DespachoEmEdicao is null;
            var eOk = noPasso2 && ficou && descartou;

            // (d) A cópia: o que havia + só os arquivos gravados em 36–39 e os .rpmvni importados; nada mudou no kit.
            if (!await j.FecharSessaoAsync()) throw new InvalidOperationException("não fechou");
            var depois = FotografarArvore(copiaDespacho);
            var novos = depois.Keys.Except(antesDoDespacho.Keys, StringComparer.OrdinalIgnoreCase).Order(StringComparer.Ordinal).ToList();
            // O .bak do RELATORIO_0001_2099.RPMVNI é o da gravação pedida no (a) (o relatório aberto é gravado antes do despacho): o app pode
            // criá-lo ao lado de um pacote que ele abriu (restrições globais). Nenhum outro arquivo é aceito.
            var bak = Path.GetRelativePath(copiaDespacho, pmvrelD) + ".bak";
            var esperados = gravadosNaCopia.Append(Path.GetRelativePath(copiaDespacho, pmvrelD)).Append(Path.GetRelativePath(copiaDespacho, pmvrelD2))
                .Concat(File.Exists(Path.Combine(copiaDespacho, bak)) ? [bak] : Array.Empty<string>())
                .Order(StringComparer.Ordinal).ToList();
            var sumiram = antesDoDespacho.Keys.Except(depois.Keys, StringComparer.OrdinalIgnoreCase).ToList();
            var mudaram = antesDoDespacho.Where(kv => depois.TryGetValue(kv.Key, out var sha) && sha != kv.Value).Select(kv => kv.Key).ToList();
            p["novos"] = new JsonArray(novos.Select(x => (JsonNode)x).ToArray());
            p["sumiram"] = new JsonArray(sumiram.Select(x => (JsonNode)x).ToArray());
            p["mudaram"] = new JsonArray(mudaram.Select(x => (JsonNode)x).ToArray());
            var kitDepois = RetratoDoKit(kitReal);
            p["kit_entradas"] = kitDepois.Length;
            var dOk = novos.SequenceEqual(esperados, StringComparer.OrdinalIgnoreCase) && sumiram.Count == 0 && mudaram.Count == 0 && kitAntes.Length > 0
                && kitDepois.SequenceEqual(kitAntes, StringComparer.Ordinal);
            p["conferencias"] = new JsonObject
            {
                ["a_sem_justificativa"] = aOk, ["a_desfeito"] = desfez, ["b_processo_errado"] = bOk, ["c_kit_vazio"] = cOk,
                ["e_descartar_pergunta"] = eOk, ["d_copia_e_kit"] = dOk,
            };
            p["ok"] = aOk && desfez && bOk && cOk && eOk && dOk;
        });

        // ---------- Onda de correções 1 (revisão geral antecipada e pendências da Tarefa 16): passos 41 a 45 ----------
        // 41 a edição aberta no A4 entra em Exportar, Salvar e Fechar; 42 recomposição que falha bloqueia exportar até Recompor; 43 o
        // batimento toca a pasta de trabalho; 44 tempos do LibreOffice com o perfil persistente (<dados>\lo); 45 gravando o despacho não
        // troca de módulo e a troca da pasta de processos fecha (ou mantém) o despacho aberto.
        var pacoteOnda = Path.Combine(pasta, "onda1.rpmvni");
        // 28/11/2026: "editando" = a janela do grupo aberta com edição não validada (a folha não edita mais).
        Task<bool> EditandoAsync() => Task.FromResult(j.JanelaGrupoAberta && j.PendenciasDaJanela > 0);
        // Abre a janela do item (Editar texto) e "digita" a verificação (sem ✓: a edição continua pendente).
        async Task<bool> DigitarAsync(string itemId, string texto)
        {
            await j.SelecionarAsync(itemId);
            await j.ExecutarComandoAsync(ComandosApp.InicioEditarTexto);
            if (j.CaixaDaJanela("verificacao") is not { } caixa) return false;
            caixa.Text = texto;   // o TextChanged do WinUI chega depois: espera a pendência
            return await EsperarAteAsync(EditandoAsync, 3000);
        }
        string ShaHex(byte[] b) => Convert.ToHexStringLower(SHA256.HashData(b));

        await Passo("41_edicao_aberta_concluida", async p =>
        {
            await j.MudarModuloAsync(Modulo.Relatorios);
            if (!await j.ImportarParaAsync(Path.Combine(corpus, "curto.json"), pacoteOnda)) throw new InvalidOperationException("não importou: " + j.InfoMensagem.Message);
            var s = j.Sessao!;
            var ids = s.Revisao.Projeto.Incluidos.Select(i => i.Id).ToList();
            string? Verificacao(Projeto pr, string id) => DadosEfetivos.TextoEfetivo(pr, pr.Item(id)!, "verificacao");

            // Exportar com o campo aberto: o texto entra no relatório, a tela é recomposta e o PDF sai dos dados com ele.
            const string TextoExportar = "Texto digitado no A4 e exportado sem Enter pelo roteiro.";
            var abriu1 = await DigitarAsync(ids[0], TextoExportar);
            var pdf = Path.Combine(pasta, "onda1-edicao-aberta.pdf");
            File.Delete(pdf);
            var (ok, x, erro, _) = await j.ExportarParaAsync(pdf);
            var efetivo = DadosEfetivos.Gerar(s.Revisao.Projeto, apresentarContaNominal: true).Json;
            var recibo = x is null ? null : JsonNode.Parse(await File.ReadAllTextAsync(x.CaminhoRecibo));
            var folhas = await j.Documento!.TextoPorFolhaAsync();
            var exportou = abriu1 && ok && Verificacao(s.Revisao.Projeto, ids[0]) == TextoExportar
                && recibo?["sha256_dados"]?.GetValue<string>() == ShaHex(efetivo) && System.Text.Encoding.UTF8.GetString(efetivo).Contains(TextoExportar, StringComparison.Ordinal)
                && folhas.Any(f => f.Contains(TextoExportar, StringComparison.Ordinal)) && !await EditandoAsync();
            p["exportar"] = new JsonObject { ["abriu_a_edicao"] = abriu1, ["exportou"] = ok, ["erro"] = erro, ["pdf_com_o_texto"] = exportou };

            // Salvar (Ctrl+S pela faixa) com o campo aberto: o arquivo tem o texto.
            const string TextoSalvar = "Texto digitado no A4 e salvo sem Enter pelo roteiro.";
            var abriu2 = await DigitarAsync(ids[1], TextoSalvar);
            await j.ExecutarComandoAsync(ComandosApp.ArquivoSalvar);
            var noArquivo = Pacote.Ler(pacoteOnda).Conteudo.Projeto;
            var salvou = abriu2 && s.Estado == EstadoGravacao.Salvo && Verificacao(noArquivo, ids[1]) == TextoSalvar && !await EditandoAsync();
            p["salvar"] = salvou;

            // Fechar com o campo aberto: gravado e fechado com o texto.
            const string TextoFechar = "Texto digitado no A4 e gravado ao fechar pelo roteiro.";
            var abriu3 = await DigitarAsync(ids[2], TextoFechar);
            var fechou = await j.FecharSessaoAsync() && j.Sessao is null;
            var aoFechar = Pacote.Ler(pacoteOnda).Conteudo.Projeto;
            var fechouComTexto = abriu3 && fechou && Verificacao(aoFechar, ids[2]) == TextoFechar;
            p["fechar"] = fechouComTexto;
            p["ok"] = exportou && salvou && fechouComTexto;
        });

        await Passo("42_recomposicao_que_falha_bloqueia_exportar", async p =>
        {
            if (!await j.AbrirPacoteAsync(pacoteOnda)) throw new InvalidOperationException("não abriu: " + j.InfoMensagem.Message);
            var s = j.Sessao!;
            var item = s.Revisao.Projeto.Incluidos[^1]; // o título do último item (o curto tem 3)
            const string Titulo = "Título mudado com a recomposição falhando (roteiro)";
            // A composição cai depois de o comando ser aplicado: o relatório tem a alteração, a tela não.
            s.FalhaDeRoteiroNaRecomposicao = () => Task.FromException(new InvalidOperationException("falha simulada da composição (roteiro)"));
            await j.AplicarAsync(new DefinirCampo(item.Id, "titulo", Titulo));
            s.FalhaDeRoteiroNaRecomposicao = null;
            var aplicada = DadosEfetivos.TextoEfetivo(s.Revisao.Projeto, s.Revisao.Projeto.Item(item.Id)!, "titulo") == Titulo;
            var bloqueou = s.Desatualizada && j.InfoDesatualizado.IsOpen && !j.ExportarHabilitado
                && j.DicaExportar == "A exportação está bloqueada: " + SessaoEdicao.TextoDesatualizada;
            p["mensagem"] = j.InfoMensagem.Title + ": " + j.InfoMensagem.Message;
            await CapturarXamlAsync(j.ElementoRaiz, Path.Combine(pasta, "42-janela-xaml-desatualizada.png"));
            var pdf = Path.Combine(pasta, "onda1-desatualizada.pdf");
            File.Delete(pdf);
            var (ok1, _, erro1, _) = await j.ExportarParaAsync(pdf);
            var recusou = !ok1 && erro1 == SessaoEdicao.TextoDesatualizada && !File.Exists(pdf);
            p["exportar_recusado"] = erro1;
            // Recompor (o botão do aviso): a tela volta a ser a do relatório e a exportação vale de novo, com o PDF do relatório novo.
            var recompos = await j.RecomporDesatualizadaAsync();
            var voltou = recompos && !s.Desatualizada && !j.InfoDesatualizado.IsOpen && j.ExportarHabilitado;
            var (ok2, x2, erro2, _) = await j.ExportarParaAsync(pdf);
            var efetivo = DadosEfetivos.Gerar(s.Revisao.Projeto, apresentarContaNominal: true).Json;
            var recibo = x2 is null ? null : JsonNode.Parse(await File.ReadAllTextAsync(x2.CaminhoRecibo));
            var folhas = await j.Documento!.TextoPorFolhaAsync();
            var exportou = ok2 && recibo?["sha256_dados"]?.GetValue<string>() == ShaHex(efetivo)
                && recibo?["sha256_pacote"]?.GetValue<string>() == s.Disco.Sha256 && folhas.Any(f => f.Contains(Titulo, StringComparison.OrdinalIgnoreCase)); // o título do card sai em caixa alta (CSS)
            p["exporta_depois_detalhe"] = new JsonObject { ["dados"] = recibo?["sha256_dados"]?.GetValue<string>() == ShaHex(efetivo), ["pacote"] = recibo?["sha256_pacote"]?.GetValue<string>() == s.Disco.Sha256, ["folhas"] = folhas.Any(f => f.Contains(Titulo, StringComparison.OrdinalIgnoreCase)) };
            p["conferencias"] = new JsonObject
            {
                ["alteracao_aplicada"] = aplicada, ["exportar_bloqueado"] = bloqueou, ["exportar_recusado"] = recusou, ["recompor"] = voltou,
                ["exporta_depois"] = exportou, ["erro_depois"] = erro2,
            };
            p["ok"] = aplicada && bloqueou && recusou && voltou && exportou;
        });

        await Passo("43_batimento_toca_a_pasta_de_trabalho", async p =>
        {
            var s = j.Sessao ?? throw new InvalidOperationException("nenhum relatório aberto");
            var trabalho = s.Recompositor.PastaTrabalho;
            Directory.SetLastWriteTimeUtc(trabalho, DateTime.UtcNow.AddDays(-2));
            await s.BaterAsync();
            var idade = DateTime.UtcNow - Directory.GetLastWriteTimeUtc(trabalho);
            p["idade_depois_do_batimento_s"] = Math.Round(idade.TotalSeconds, 1);
            p["ok"] = idade < TimeSpan.FromMinutes(1);
            if (!await j.FecharSessaoAsync()) throw new InvalidOperationException("não fechou");
        });

        await Passo("44_libreoffice_perfil_persistente", p =>
        {
            Exigir();
            var tempos = conversorReal.Milissegundos.ToList();
            var perfil = Path.Combine(PastaDados.Raiz, "lo");
            p["tempos_das_conversoes_ms"] = new JsonArray(tempos.Select(t => (JsonNode)t).ToArray());
            p["perfil_existe"] = Directory.Exists(perfil);
            p["perfil_inicializado"] = Directory.Exists(Path.Combine(perfil, "user"));
            p["sem_pid_deixado"] = !File.Exists(ConversorLibreOffice.ArquivoPid(perfil));
            p["ok"] = tempos.Count >= 2 && Directory.Exists(Path.Combine(perfil, "user")) && !File.Exists(ConversorLibreOffice.ArquivoPid(perfil));
            return Task.CompletedTask;
        });

        await Passo("45_despacho_gravando_e_pasta_de_processos", async p =>
        {
            Exigir();
            perguntas.Confirmar = true;
            async Task<SessaoNovoDespacho> AbrirNoPasso2Async()
            {
                await j.MudarModuloAsync(Modulo.Processos);
                await j.AguardarLeiturasAsync();
                await j.EscolherProcessoNaListaAsync("0001");
                await j.ExecutarComandoAsync(ComandosApp.DespachosNovoCorrecao);
                await j.AguardarNovoDespachoAsync();
                var s = j.DespachoEmEdicao ?? throw new InvalidOperationException("a página não abriu: " + j.InfoMensagemAtual.Message);
                await j.EscolherRelatorioAsync(pmvrelD);
                if (s.Passo != PassoNovoDespacho.Conteudo) throw new InvalidOperationException("não chegou ao passo 2: " + j.NovoDespacho.AvisoBloqueio.Message);
                return s;
            }

            // (a) Trocar a pasta de processos com o despacho no passo 2: pergunta; "Continuar editando" mantém a pasta e o despacho.
            var outra = Path.Combine(pasta, "processos");
            var s1 = await AbrirNoPasso2Async();
            var feitas = perguntas.Feitas.Count;
            perguntas.Confirmar = false;
            var trocouComContinuar = await j.TrocarPastaProcessosAsync(outra);
            var manteve = !trocouComContinuar && ReferenceEquals(j.DespachoEmEdicao, s1) && Mesmo(j.PastaProcessosEfetiva, copiaDespacho)
                && perguntas.Feitas.Skip(feitas).Contains("confirmar Descartar o despacho em edição?");
            perguntas.Confirmar = true;
            var trocou = await j.TrocarPastaProcessosAsync(outra) && j.DespachoEmEdicao is null && Mesmo(j.PastaProcessosEfetiva, outra);
            var voltou = await j.TrocarPastaProcessosAsync(copiaDespacho) && Mesmo(j.PastaProcessosEfetiva, copiaDespacho);
            p["pasta"] = new JsonObject { ["continuar_mantem"] = manteve, ["descartar_troca"] = trocou, ["voltou"] = voltou };

            // (b) Gravando na pasta do processo (só DOCX, sem LibreOffice): trocar de módulo não descarta nem diz "Nada foi gravado".
            j.Conversor = new ConversorSemLibreOffice();
            var s2 = await AbrirNoPasso2Async();
            await j.GerarEConferirAsync();
            var prontoParaGravar = s2.Passo == PassoNovoDespacho.Conferencia && j.NovoDespacho.BotaoGravar.IsEnabled;
            var feitas2 = perguntas.Feitas.Count;
            var gravando = j.GravarDespachoAsync();
            var viuGravando = s2.Gravando;
            await j.MudarModuloAsync(Modulo.Relatorios);
            var ficou = j.ModuloAtual == Modulo.Despachos && !perguntas.Feitas.Skip(feitas2).Any(f => f.Contains("Descartar", StringComparison.Ordinal))
                && j.InfoMensagemAtual.Message == FluxoNovoDespacho.GravandoAguarde;
            var entrega = await gravando;
            j.Conversor = conversorReal;
            if (entrega is not null) Anotar(entrega);
            var gravou = entrega is { Pdf: null } && File.Exists(entrega.Docx) && File.Exists(entrega.Recibo) && j.DespachoEmEdicao is null;
            p["gravando"] = new JsonObject { ["pronto"] = prontoParaGravar, ["viu_gravando"] = viuGravando, ["nao_trocou"] = ficou, ["gravou"] = gravou };
            p["ok"] = manteve && trocou && voltou && prontoParaGravar && viuGravando && ficou && gravou;
        });
        Environment.SetEnvironmentVariable("PMVNI_KIT_RAIZ", kitEnv);

        // ---------- Onda de correções 2: passos 46 e 47 ----------
        // 46 Salvar como e Salvar como cópia (conflito) concluem a edição aberta no A4: a cópia tem o texto; 47 fechar com a edição
        // recusada pela conferência pergunta (Voltar à edição / Fechar sem ele) em vez de perder o texto em silêncio.
        string Completo(string c) => Path.GetFullPath(c);
        void ApagarSe(string c) { if (File.Exists(c)) File.Delete(c); }

        await Passo("46_salvar_como_com_edicao_aberta", async p =>
        {
            await j.MudarModuloAsync(Modulo.Relatorios);
            var original = Path.Combine(pasta, "onda2-a.rpmvni");
            var copia = Path.Combine(pasta, "onda2-a-copia.rpmvni");
            ApagarSe(original); ApagarSe(copia);
            if (!await j.ImportarParaAsync(Path.Combine(corpus, "curto.json"), original)) throw new InvalidOperationException("não importou: " + j.InfoMensagem.Message);
            var s = j.Sessao!;
            var ids = s.Revisao.Projeto.Incluidos.Select(i => i.Id).ToList();
            string? Verificacao(Projeto pr, string id) => DadosEfetivos.TextoEfetivo(pr, pr.Item(id)!, "verificacao");

            // Salvar como com o campo aberto: a cópia tem o texto e passa a ser o relatório aberto.
            const string TextoCopia = "Texto digitado no A4 e gravado pelo Salvar como (roteiro).";
            var abriu1 = await DigitarAsync(ids[0], TextoCopia);
            perguntas.ArquivoParaSalvar = copia;
            try { await j.ExecutarComandoAsync(ComandosApp.ArquivoSalvarComo); }
            finally { perguntas.ArquivoParaSalvar = null; }
            var naCopia = File.Exists(copia) ? Pacote.Ler(copia).Conteudo.Projeto : null;
            var salvouComo = abriu1 && naCopia is not null && Verificacao(naCopia, ids[0]) == TextoCopia && j.Sessao is { } sc
                && Completo(sc.Caminho) == Completo(copia) && sc.Estado == EstadoGravacao.Salvo && !await EditandoAsync();
            p["salvar_como"] = salvouComo;

            // Salvar como cópia (conflito) com o campo aberto: a cópia ao lado tem o texto.
            var outro = Pacote.Ler(copia);
            outro.Conteudo.Projeto.Documento["capa"]!["requerente"] = "OUTRO PROGRAMA GRAVOU (roteiro 46)";
            Pacote.Gravar(copia, outro.Conteudo, outro.Disco);
            const string TextoConflito = "Texto digitado no A4 e gravado na cópia do conflito (roteiro).";
            var abriu2 = await DigitarAsync(ids[1], TextoConflito);
            var copiou = await j.SalvarCopiaDeConflitoAsync();
            var caminhoCopia = j.Sessao!.Caminho;
            var naCopiaDoConflito = copiou && Completo(caminhoCopia) != Completo(copia) ? Pacote.Ler(caminhoCopia).Conteudo.Projeto : null;
            var copiaConflito = abriu2 && naCopiaDoConflito is not null && Verificacao(naCopiaDoConflito, ids[1]) == TextoConflito && !await EditandoAsync();
            p["copia_de_conflito"] = copiaConflito;
            p["ok"] = salvouComo && copiaConflito;
            if (!await j.FecharSessaoAsync()) throw new InvalidOperationException("não fechou");
        });

        await Passo("47_fechar_com_edicao_recusada", async p =>
        {
            await j.MudarModuloAsync(Modulo.Relatorios);
            var arquivo = Path.Combine(pasta, "onda2-b.rpmvni");
            ApagarSe(arquivo);
            if (!await j.ImportarParaAsync(Path.Combine(corpus, "curto.json"), arquivo)) throw new InvalidOperationException("não importou: " + j.InfoMensagem.Message);
            var s = j.Sessao!;
            var id = s.Revisao.Projeto.Incluidos[0].Id;
            var antes = DadosEfetivos.TextoEfetivo(s.Revisao.Projeto, s.Revisao.Projeto.Item(id)!, "verificacao");
            const string Branco = "   "; // só espaços: o kit exige a verificação preenchida, então a conferência recusa

            // (a) "Voltar à edição": o relatório continua aberto, a pergunta traz o motivo e o campo volta a ser editado no A4.
            var abriu = await DigitarAsync(id, Branco);
            var feitas = perguntas.Feitas.Count;
            perguntas.FecharSemOTexto = false;
            var fechou1 = await j.FecharSessaoAsync();
            var pergunta = perguntas.Feitas.Skip(feitas).FirstOrDefault(f => f.StartsWith("fechar com texto recusado: ", StringComparison.Ordinal));
            var textoPergunta = perguntas.Fechamentos.LastOrDefault() ?? "";
            var voltou = !fechou1 && j.Sessao is not null && await EsperarAteAsync(EditandoAsync, 3000);
            var textoNoCampo = j.CaixaDaJanela("verificacao")?.Text;
            p["pergunta"] = textoPergunta;
            p["voltou_a_edicao"] = voltou;
            p["texto_devolvido_ao_campo"] = textoNoCampo == Branco;

            // (b) "Fechar sem ele": fecha; o arquivo continua com o texto de antes.
            perguntas.FecharSemOTexto = true;
            var fechou2 = await j.FecharSessaoAsync();
            perguntas.FecharSemOTexto = false;
            var noArquivo = Pacote.Ler(arquivo).Conteudo.Projeto;
            var fechouSemEle = fechou2 && j.Sessao is null && DadosEfetivos.TextoEfetivo(noArquivo, noArquivo.Item(id)!, "verificacao") == antes;
            p["fechou_sem_o_texto"] = fechouSemEle;
            p["ok"] = abriu && pergunta is not null && textoPergunta.StartsWith("O texto em edição não pôde ser aplicado: ", StringComparison.Ordinal)
                && textoPergunta.EndsWith(". Fechar mesmo assim?", StringComparison.Ordinal) && voltou && textoNoCampo == Branco && fechouSemEle;
        });

        // ---------- Tarefa 19: passos 49 e 50 (Ajustes › Inteligência artificial), só com o agente falso ----------
        // O passo 48 fica reservado. Os passos seguintes compartilham a preparação abaixo: o AgenteFalso.exe (publicado por tools\roteiro.ps1 em
        // tests\saida\agente-falso) faz o papel do codex.exe e do claude.exe; o CODEX_HOME é uma pasta do roteiro; e
        // ExecucaoProcesso.SomenteExecutaveisEm recusa qualquer programa fora da pasta do agente falso (o roteiro nunca toca o codex nem o claude
        // de verdade, nem guarda uma chave real). A análise pelos plugins atuais fica nos testes de Pmvni.Agentes (OrquestradorAnaliseChatGptTestes).
        var agenteFalsoPasta = Path.GetFullPath(Path.Combine(pasta, "..", "agente-falso"));
        var agenteFalso = Path.Combine(agenteFalsoPasta, "AgenteFalso.exe");
        var codexHome = Path.Combine(pasta, "codex-home");
        var agentesPreparados = false;

        async Task PrepararAgentesAsync()
        {
            if (agentesPreparados) return;
            // Nunca mexe no cofre nem nos ajustes de verdade do usuário: a pasta de dados do roteiro tem de estar em tests\saida.
            var saidaDeTestes = Path.GetFullPath(Path.Combine(pasta, ".."));
            if (!Path.GetFullPath(PastaDados.Raiz).StartsWith(saidaDeTestes + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("A pasta de dados (" + PastaDados.Raiz + ") não está em " + saidaDeTestes + ": o roteiro não toca o cofre nem os ajustes de verdade.");
            if (!File.Exists(agenteFalso)) throw new InvalidOperationException("O agente falso não foi publicado em " + agenteFalsoPasta + " (tools\\roteiro.ps1 o publica).");
            // A trava do roteiro inteiro (agente falso + soffice) já vale desde o passo 1: confere em vez de trocar a lista.
            if (ExecucaoProcesso.SomenteExecutaveisEm != agenteFalsoPasta) throw new InvalidOperationException("A trava de programas do roteiro não está ligada.");
            File.Copy(agenteFalso, Path.Combine(agenteFalsoPasta, "claude.exe"), overwrite: true);   // o mesmo programa faz o papel do claude.exe
            if (Directory.Exists(codexHome)) ApagarArvore(codexHome);
            Directory.CreateDirectory(codexHome);
            // Estado de partida: conta, programa padrão, sem chave (um roteiro anterior que caiu no meio não deixa nada).
            foreach (var pv in Enum.GetValues<Provedor>())
            {
                CofreChaves.Remover(PastaDados.Raiz, pv);
                await j.DefinirModoAsync(pv, ModoAcesso.Conta);
                await j.EscolherProgramaAsync(pv, null);
            }
            agentesPreparados = true;
        }

        await Passo("49_ajustes_ia", async p =>
        {
            await PrepararAgentesAsync();
            await j.MudarModuloAsync(Modulo.Ajustes);
            await j.AguardarAgentesAsync();
            var pag = j.AjustesPagina;
            var chatgpt = j.CartaoDoAgente(Provedor.ChatGpt);
            var claude = j.CartaoDoAgente(Provedor.Claude);

            // (a) Ajustes › Inteligência artificial: um cartão por plugin da análise (analise-chatgpt no Codex, analise-claude no Claude Code).
            pag.MostrarCategoria(CategoriasAjustes.Ia);
            await j.AguardarAgentesAsync();
            await Esperar(300);
            pag.CartaoChatGpt.StartBringIntoView();
            await Esperar(300);
            var secao = j.PaginaAjustesVisivel && pag.CategoriaAtual == CategoriasAjustes.Ia && pag.TituloAgentes.Text == "Inteligência artificial";
            var cartoes = chatgpt.Titulo.Text == TextosAgentes.Titulo(Provedor.ChatGpt) && claude.Titulo.Text == TextosAgentes.Titulo(Provedor.Claude)
                && chatgpt.TextoServico.Text == "Codex (ChatGPT)" && claude.TextoServico.Text == "Claude"
                && new[] { chatgpt, claude }.All(c => c.ActualHeight > 0 && c.LinhaPluginAnalise.Visibility == Visibility.Visible)
                && chatgpt.TituloPluginAnalise.Text == "analise-chatgpt" && claude.TituloPluginAnalise.Text == "analise-claude"
                && chatgpt.PainelBotoesPrograma.Visibility == Visibility.Visible && claude.PainelBotoesPrograma.Visibility == Visibility.Collapsed;
            var contas = chatgpt.TextoNomeConta.Text == TextosAgentes.NaoConectado && claude.TextoNomeConta.Text == "Conta gerenciada no Claude"
                && (string)claude.BotaoConta.Content == "Abrir Claude" && chatgpt.BotaoConta.Content as string == "Entrar"
                && new[] { chatgpt, claude }.All(c => c.SeloChave.Texto == TextosAgentes.NaoConfigurada);
            p["secao_e_texto"] = secao;
            p["dois_cartoes"] = cartoes;
            p["contas_locais"] = contas;

            // (b) As peças achadas são só as do agente falso (o codex e o claude de verdade nunca são procurados nem iniciados).
            var pecas = j.PecasAgentes;
            bool Dentro(string? c) => c is not null && Path.GetFullPath(c).StartsWith(agenteFalsoPasta + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
            var soFalso = Dentro(pecas.Codex) && Dentro(pecas.Claude);
            var foraDaLista = Path.Combine(pasta, "programas-bloqueados", "fora-da-lista.exe");
            string? bloqueio = null;
            try { await ExecucaoProcesso.RodarAsync(foraDaLista, [], pasta, _ => { }, TimeSpan.FromSeconds(5), CancellationToken.None); }
            catch (InvalidOperationException e) { bloqueio = e.Message; }
            var travado = ExecucaoProcesso.SomenteExecutaveisEm == agenteFalsoPasta && bloqueio == "Programa fora da pasta permitida: " + foraDaLista;
            var claudeExterno = Path.Combine(pasta, "programas-bloqueados", "claude.exe");
            var catalogo = new CatalogoModelosIa(Path.Combine(pasta, "catalogo-bloqueado"), () => codexHome);
            var falhasCatalogo = await catalogo.AtualizarAsync(pecas with { Claude = claudeExterno }, [FonteIa.ClaudeCode], CancellationToken.None);
            var catalogoTravado = falhasCatalogo.GetValueOrDefault(FonteIa.ClaudeCode) == "Programa fora da pasta permitida: " + claudeExterno;
            p["so_o_agente_falso"] = soFalso;
            p["trava_de_programas"] = travado;
            p["trava_do_catalogo_claude"] = catalogoTravado;

            // (c) Testar confere o plugin, o Node.js e a conta pelo mesmo critério da análise: a linha do teste vira a situação do cartão.
            var rChatGpt = await j.TestarAgenteAsync(Provedor.ChatGpt);
            var rClaude = await j.TestarAgenteAsync(Provedor.Claude);
            var testou = rChatGpt.Linha.Length > 0 && rChatGpt.Linha != TextosAgentes.Testando && chatgpt.TextoSituacao.Text == rChatGpt.Linha
                && j.LinhaSituacaoAgente(Provedor.ChatGpt) == rChatGpt.Linha && chatgpt.BotaoTestar.IsEnabled
                && rClaude.Linha.Length > 0 && rClaude.Linha != TextosAgentes.Testando && claude.TextoSituacao.Text == rClaude.Linha && claude.BotaoTestar.IsEnabled;
            p["linha_chatgpt"] = rChatGpt.Linha;
            p["linha_claude"] = rClaude.Linha;
            p["testar"] = testou;

            // (d) Programa que não existe (ou que não é .exe): mensagem exata e o programa não muda.
            const string Invalido = "Escolha um programa .exe que exista.";
            await j.EscolherProgramaAsync(Provedor.ChatGpt, Path.Combine(pasta, "nao-existe.exe"));
            var recusouInexistente = j.MensagemDoAgente(Provedor.ChatGpt) == Invalido && chatgpt.TextoMensagem.Text == Invalido && j.ProgramaEscolhidoDoAgente(Provedor.ChatGpt) is null;
            var naoExe = Path.Combine(pasta, "nao-e-programa.txt");
            File.WriteAllText(naoExe, "texto");
            await j.EscolherProgramaAsync(Provedor.ChatGpt, naoExe);
            var recusouNaoExe = j.MensagemDoAgente(Provedor.ChatGpt) == Invalido && j.ProgramaEscolhidoDoAgente(Provedor.ChatGpt) is null;
            await j.EscolherProgramaAsync(Provedor.ChatGpt, agenteFalso);   // um programa que existe vale e "Usar o padrão" volta
            var escolheu = j.MensagemDoAgente(Provedor.ChatGpt) is null && j.ProgramaEscolhidoDoAgente(Provedor.ChatGpt) == agenteFalso && chatgpt.BotaoProgramaPadrao.IsEnabled
                && chatgpt.TextoPrograma.Text.EndsWith("(escolhido)", StringComparison.Ordinal);
            await j.EscolherProgramaAsync(Provedor.ChatGpt, null);
            var padrao = j.ProgramaEscolhidoDoAgente(Provedor.ChatGpt) is null && !chatgpt.BotaoProgramaPadrao.IsEnabled && chatgpt.TextoPrograma.Text.EndsWith("(padrão)", StringComparison.Ordinal);
            p["programa_invalido_recusado"] = recusouInexistente && recusouNaoExe;
            p["programa_escolhido_e_padrao"] = escolheu && padrao;

            await Esperar(300);
            await CapturarXamlAsync(j.ElementoRaiz, Path.Combine(pasta, "49-ajustes-ia-xaml.png"));
            p["ok"] = secao && cartoes && contas && soFalso && travado && catalogoTravado && testou && recusouInexistente && recusouNaoExe && escolheu && padrao;
        });

        await Passo("50_chave_api_protegida", async p =>
        {
            await PrepararAgentesAsync();
            await j.MudarModuloAsync(Modulo.Ajustes);
            await j.AguardarAgentesAsync();
            var chatgpt = j.CartaoDoAgente(Provedor.ChatGpt);
            perguntas.Confirmar = true;
            var chave = "chave-falsa-" + Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(16));   // aleatória, só deste roteiro; nunca vai para o resultado
            chavesDoRoteiro.Add(chave);
            var trechos = TrechosDaChave(chave);
            var dpapi = Path.Combine(PastaDados.Raiz, "segredos", "chatgpt.dpapi");
            var ajustesJson = Path.Combine(PastaDados.Raiz, Ajustes.NomeArquivo);
            string ModoNoArquivo() => JsonNode.Parse(File.ReadAllText(ajustesJson))!["agentes"]!["chatgpt"]!["modo"]!.GetValue<string>();

            // (a) ChatGPT › Usar chave de API › Guardar chave.
            await j.DefinirModoAsync(Provedor.ChatGpt, ModoAcesso.Chave);
            var painel = chatgpt.PainelChave.Visibility == Visibility.Visible && chatgpt.OpcaoChave.IsChecked == true && chatgpt.TextoChave.Text == TextosAgentes.SemChave && !chatgpt.BotaoRemoverChave.IsEnabled;
            chatgpt.CaixaChave.Password = chave;
            await j.GuardarChaveAsync(Provedor.ChatGpt, chatgpt.CaixaChave.Password);
            const string Guardada = "Chave guardada, protegida pelo Windows para este usuário.";
            var guardou = chatgpt.TextoChave.Text == Guardada && chatgpt.CaixaChave.Password.Length == 0 && File.Exists(dpapi) && chatgpt.BotaoRemoverChave.IsEnabled;
            var protegida = File.Exists(dpapi) && !ArquivoContem(dpapi, trechos);
            var ajustesTexto = File.ReadAllText(ajustesJson);
            var soModo = ModoNoArquivo() == "chave" && !ajustesTexto.Contains(chave, StringComparison.Ordinal) && !ajustesTexto.Contains("\"chave\":", StringComparison.Ordinal);
            p["painel_da_chave"] = painel;
            p["guardou_e_limpou_a_caixa"] = guardou;
            p["arquivo_protegido"] = protegida;
            p["ajustes_so_com_o_modo"] = soModo;

            // (c) Remover: "Cancelar" mantém a chave; a confirmação "Remover" apaga o arquivo.
            var feitas = perguntas.Feitas.Count;
            perguntas.Confirmar = false;
            await j.RemoverChaveAsync(Provedor.ChatGpt);
            var manteve = File.Exists(dpapi) && chatgpt.TextoChave.Text == Guardada;
            perguntas.Confirmar = true;
            await j.RemoverChaveAsync(Provedor.ChatGpt);
            var perguntou = perguntas.Feitas.Skip(feitas).Count(f => f == "confirmar Remover a chave de API do ChatGPT?") == 2;
            var removeu = !File.Exists(dpapi) && chatgpt.TextoChave.Text == TextosAgentes.SemChave && !chatgpt.BotaoRemoverChave.IsEnabled;
            p["cancelar_mantem"] = manteve;
            p["remover_apaga"] = perguntou && removeu;

            // (d) Nenhuma ocorrência da chave (UTF-8, UTF-16, base64) nos arquivos do roteiro nem nos dados do app.
            var varredura = VarrerChave([pasta, PastaDados.Raiz], trechos);
            p["arquivos_varridos"] = varredura.Lidos;
            p["arquivos_trancados_pulados"] = varredura.Ilegiveis;
            p["chave_em_arquivos"] = varredura.Achados.Count;

            // (e) Volta para "Usar minha conta".
            await j.DefinirModoAsync(Provedor.ChatGpt, ModoAcesso.Conta);
            var voltou = j.ModoDoAgente(Provedor.ChatGpt) == ModoAcesso.Conta && chatgpt.OpcaoConta.IsChecked == true && ModoNoArquivo() == "conta";
            p["voltou_para_a_conta"] = voltou;
            p["ok"] = painel && guardou && protegida && soModo && manteve && perguntou && removeu && varredura.Achados.Count == 0 && varredura.Lidos > 0 && voltou;
        });

        // ---------- Tarefa 20: passo 51 e anexos por categoria (Novo relatório), só com o agente falso ----------
        // Sobre uma cópia da árvore fictícia em <pasta>\processos-agentes (Ajustes › Pasta de processos aponta para ela) e anexos fictícios gerados em <pasta>\anexos.
        var processosAgentes = Path.Combine(pasta, "processos-agentes");
        var anexosPasta = Path.Combine(pasta, "anexos");
        var planta = Path.Combine(anexosPasta, "planta-ficticia.pdf");
        var requerimento = Path.Combine(anexosPasta, "requerimento-ficticio.pdf");
        var memorial = Path.Combine(anexosPasta, "memorial.docx");
        var foto = Path.Combine(anexosPasta, "foto.heic");
        var fotosPasta = Path.Combine(anexosPasta, "fotos");
        var atalho = Path.Combine(anexosPasta, "atalho.lnk");
        string P0001() => Directory.GetDirectories(Path.Combine(processosAgentes, "2099"), "0001 - 2099 - *").Single();
        var novoRelatorioPreparado = false;

        static string ShaDe(string arquivo) => Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(arquivo)));

        async Task PrepararNovoRelatorioAsync()
        {
            await PrepararAgentesAsync();
            if (novoRelatorioPreparado) return;
            if (Directory.Exists(processosAgentes)) ApagarArvore(processosAgentes);
            CopiarArvore(Path.Combine(corpus, "processos"), processosAgentes);
            j.DefinirPastaProcessos(processosAgentes);
            if (Directory.Exists(anexosPasta)) ApagarArvore(anexosPasta);
            Directory.CreateDirectory(fotosPasta);
            File.WriteAllBytes(planta, PdfFicticio("Planta baixa fictícia do roteiro"));
            File.WriteAllBytes(requerimento, PdfFicticio("Requerimento fictício do roteiro"));
            using (var zip = new System.IO.Compression.ZipArchive(File.Create(memorial), System.IO.Compression.ZipArchiveMode.Create))
            using (var w = new StreamWriter(zip.CreateEntry("word/document.xml").Open()))
                w.Write("<w:document xmlns:w=\"http://schemas.openxmlformats.org/wordprocessingml/2006/main\"><w:body><w:p><w:r><w:t>Memorial fictício</w:t></w:r></w:p></w:body></w:document>");
            File.WriteAllBytes(foto, [0, 0, 0, 0x18, (byte)'f', (byte)'t', (byte)'y', (byte)'p', (byte)'h', (byte)'e', (byte)'i', (byte)'c', 0, 0, 0, 0, (byte)'m', (byte)'i', (byte)'f', (byte)'1', 1, 2, 3, 4, 5, 6, 7, 8]);
            File.WriteAllText(Path.Combine(fotosPasta, "f1.jpg"), "foto fictícia");
            File.WriteAllBytes(atalho, [0x4C, 0, 0, 0, 1, 0x14, 2, 0]);
            foreach (var pv in Enum.GetValues<Provedor>()) j.EsquecerAviso(pv);
            novoRelatorioPreparado = true;
        }

        // Ruling FD-I3: o relatório da análise só abre sozinho sem relatório aberto (e com a vista da execução à frente); os passos que conferem a
        // abertura direta começam sem relatório aberto, para não dependerem do que o passo anterior deixou.
        async Task SemRelatorioAbertoAsync()
        {
            if (j.Sessao is not null && !await j.FecharSessaoAsync()) throw new InvalidOperationException("o relatório aberto não fechou: " + j.InfoMensagemAtual.Message);
        }

        // Correção 2026-11-16: o relatório importado fica numa pasta DESPACHO NN - AAAA-MM-DD do processo (regra do kit).
        static bool NaEtapa(string pmvrel, string processo) =>
            string.Equals(Path.GetFullPath(Path.GetDirectoryName(Path.GetDirectoryName(pmvrel)!)!), Path.GetFullPath(processo), StringComparison.OrdinalIgnoreCase)
            && Path.GetFileName(Path.GetDirectoryName(pmvrel)!).StartsWith("DESPACHO ", StringComparison.Ordinal);
        static string[] Pmvrels(string processo) =>
            Directory.GetFiles(processo, "*.rpmvni").Concat(Directory.GetDirectories(processo).Where(Pmvni.Revisao.Etapas.PastaDeRelatorio).SelectMany(d => Directory.GetFiles(d, "*.rpmvni"))).ToArray();

        void Concluir()
        {
            saida["falhas"] = falhas;
            saida["ok"] = falhas.Count == 0;
            Gravar(args.Roteiro!, saida);
            CodigoSaida = falhas.Count == 0 ? 0 : 1;
            Application.Current.Exit();
        }

        if (somenteMonitor)
        {
            await Passo("monitor_controles", async p =>
            {
                await PrepararNovoRelatorioAsync();
                await j.MudarModuloAsync(Modulo.Relatorios);
                var n = j.NovoRelatorio;
                // 3.5.1: monitor nativo (XAML); as páginas são escolhidas no NavigationView e os botões achados pelo nome acessível.
                void Verificar(string nome, bool ok)
                {
                    p[nome] = ok;
                    if (!ok) throw new InvalidOperationException(nome);
                }
                async Task EsperarMonitor(string nome, Func<bool> condicao) =>
                    Verificar(nome, await EsperarAteAsync(() => Task.FromResult(condicao()), 15000));
                string PaginaDoMonitor() => Microsoft.UI.Xaml.Automation.AutomationProperties.GetName(n.ConteudoMonitor);
                async Task AbrirPagina(string aba)
                {
                    n.MenuMonitor.SelectedItem = n.MenuMonitor.MenuItems.OfType<Microsoft.UI.Xaml.Controls.NavigationViewItem>().First(i => Equals(i.Content, aba));
                    await EsperarMonitor("Página " + aba, () => PaginaDoMonitor() == aba);
                }
                // Valores de teste no mesmo modelo que recebe o progresso da execução.
                await j.NovoRelatorioAsync();
                n.MostrarExecucao(true);
                var ordem = EtapasDaAnaliseDeTeste.ToArray();
                n.MostrarResumo(true,null,FluxoNovoRelatorio.Etapas("analyze","",ordem),"ChatGPT");
                n.MostrarProgresso(new ProgressoEtapa("analyze",1,7,28,Secoes:true));
                var detalhesFicticios = new DetalhesDasEtapas(
                    new Dictionary<string,DetalheEtapa>{["analyze"]=new("analyze",false,"modelo-teste","medium")},
                    [new(1,9,7,true,false)],[]){Plano=ordem,DescricoesDoPlano=new Dictionary<string,string>{["analyze"]="Saídas previstas: manifesto.json, figuras (imagens, hashes)"},Registros=new Dictionary<string,string>{["analyze"]="Registro de teste"}};
                n.MostrarDetalhesDasEtapas(detalhesFicticios);
                var agora = DateTimeOffset.Now;
                n.MostrarEstimativa(new EstimativaAnalise("analyze",25,40,agora.AddMinutes(30),PeloEditor:true,Inicial:true));
                n.MostrarRelogios(TimeSpan.FromMinutes(20),agora);
                n.MostrarAchados(Enumerable.Range(1,6).Select(i=>new AchadoExecucao("ID"+i,i,"Achado "+i,i==1?"NAO_ATENDE":"ATENDE",i==1)).ToArray());
                n.MostrarConsumo([new UsoEtapa("analyze","GPT","modelo-teste",1000,120,250,TimeSpan.FromMinutes(20),2,1)
                    { Usada5h=40,UsadaSemana=12,Plano="Plano específico da execução" }]);
                var linhasMonitor = new System.Collections.ObjectModel.ObservableCollection<string>{ "Mensagem: registro sem hora", $"[{agora:O}] Ação: atividade com hora" };
                n.LigarLinhas(linhasMonitor);
                // 3.5.1: o monitor é nativo; cada campo tem o AutomationId do antigo data-field do HTML.

                string TextoDe(FrameworkElement e) =>
                    Microsoft.UI.Xaml.Automation.AutomationProperties.GetName(e) is { Length: > 0 } nome ? nome
                    : e is Microsoft.UI.Xaml.Controls.TextBlock t ? t.Text
                    : string.Join(" ", Arvore(e).OfType<Microsoft.UI.Xaml.Controls.TextBlock>().Select(x => x.Text));
                string[] Campos(string id) => [.. Arvore(n.MonitorNativo).Where(e => Microsoft.UI.Xaml.Automation.AutomationProperties.GetAutomationId(e) == id).Select(TextoDe)];
                string Campo(string id) => Campos(id).FirstOrDefault() ?? "";
                bool PaginaContem(string texto) => Arvore(n.ConteudoMonitor).OfType<Microsoft.UI.Xaml.Controls.TextBlock>().Any(t => t.Text.Contains(texto, StringComparison.Ordinal));
                Microsoft.UI.Xaml.Controls.Button? Linha(Func<Microsoft.UI.Xaml.Controls.Button, bool> filtro) =>
                    Arvore(n.ConteudoMonitor).OfType<Microsoft.UI.Xaml.Controls.Button>().FirstOrDefault(filtro);
                async Task Conferir(string rotulo, Func<bool> teste) =>
                    Verificar(rotulo, await EsperarAteAsync(() => Task.FromResult(teste()), 5000));
                async Task FecharDialogo()
                {
                    n.FecharDialogo();
                    await EsperarAteAsync(() => Task.FromResult(n.TituloDoDialogo is null), 3000);
                }
                await AbrirPagina("Resumo");
                await Conferir("Trilha com as seis etapas e ambas as auditorias", () =>
                {
                    var trilha = Arvore(n.MonitorNativo).OfType<Grid>().FirstOrDefault(g =>
                        Microsoft.UI.Xaml.Automation.AutomationProperties.GetName(g) == "Progresso das etapas");
                    if (trilha is null) return false;
                    var nomes = trilha.Children.OfType<Grid>()
                        .Select(g => Microsoft.UI.Xaml.Automation.AutomationProperties.GetName(g).Split(" · ")[0]);
                    return nomes.SequenceEqual(ordem.Select(FluxoNovoRelatorio.NomeDaEtapa))
                        && trilha.Children.OfType<Microsoft.UI.Xaml.Shapes.Rectangle>().Count() == 1;
                });
                await Conferir("Progresso geral 40%, tempo ativo 20 min e restante 30 min",
                    () => Campo("percent").Contains("40%") && Campo("elapsed").Contains("20 min") && Campo("eta").Contains("30 min"));
                n.MostrarRelogios(TimeSpan.FromMinutes(21),agora.AddMinutes(1));
                await Conferir("Relógio e tempo restante avançam juntos", () => Campo("elapsed").Contains("21 min") && Campo("eta").Contains("29 min"));
                await Conferir("Classificações e prévia de quatro achados", () => Campo("ok") == "5" && Campo("fail") == "1" && Campos("verification").Length == 4);
                n.FiltrarAchados("Atende");
                await Conferir("Filtro de classificação", () => Campos("verification").Length == 4 && Campo("count") == "5 registros");
                Invocar(Linha(b => Microsoft.UI.Xaml.Automation.AutomationProperties.GetName(b).StartsWith("Ver todos", StringComparison.Ordinal)) ?? throw new InvalidOperationException("Ver todos"));
                await Conferir("Ver todos os registros", () => Campos("verification").Length == 5);
                Invocar(Linha(b => Microsoft.UI.Xaml.Automation.AutomationProperties.GetName(b).StartsWith("Achado", StringComparison.Ordinal)) ?? throw new InvalidOperationException("Achado"));
                await Conferir("Abertura do achado", () => n.TituloDoDialogo?.Contains("Achado") == true);
                await FecharDialogo();
                await AbrirPagina("Etapas");
                await Conferir("Etapa 25%, sete de 28 e frente sete de nove", () => Campo("stagePercent") == "25%" && Campo("result").Contains("7 de 28") && Campo("count0") == "7 de 9");
                var leituraModelo = new ConsumoAoVivo("codex", null, false, null, null, null, null, null, null, null)
                    { EtapaEmExecucao = "analyze", ModelosEmExecucao = "gpt-6.2-sol · Médio" };
                var usoMonitor = new UsoEtapa("analyze", "GPT", "modelo-teste", 1000, 120, 250, TimeSpan.FromMinutes(20), 2, 1)
                    { Usada5h = 40, UsadaSemana = 12, Plano = "Plano específico da execução" };
                void MostrarModelo(ConsumoAoVivo? amostra) => n.MostrarConsumo([usoMonitor], amostra);
                var cartoesDeModelo = new JsonObject();
                foreach (var (marca, tema, leitura) in new[]
                {
                    ("openai", ElementTheme.Light, leituraModelo),
                    ("claude", ElementTheme.Dark, leituraModelo with { Rota = "claude", ModelosEmExecucao = "claude-opus-5-5 · Alto (solicitado)" })
                })
                {
                    j.DefinirTema(tema);
                    MostrarModelo(leitura);
                    await Conferir($"Cartão do modelo em atividade: {marca}", () => Campos("modelCard").SequenceEqual([leitura.ModelosEmExecucao]));
                    var cartaoModelo = Arvore(n.ConteudoMonitor).OfType<Border>().Single(b =>
                        Microsoft.UI.Xaml.Automation.AutomationProperties.GetAutomationId(b) == "modelCard");
                    cartaoModelo.StartBringIntoView();
                    await Esperar(400);
                    var colunaModelo = (StackPanel)cartaoModelo.Parent;
                    var seloModelo = (FrameworkElement)colunaModelo.Children[0];
                    var posicao = cartaoModelo.TransformToVisual(seloModelo).TransformPoint(default);
                    var iconeModelo = Arvore(cartaoModelo).OfType<Image>().Single();
                    var uri = (iconeModelo.Source as Microsoft.UI.Xaml.Media.Imaging.SvgImageSource)?.UriSource?.AbsolutePath;
                    var nomeDoModelo = leitura.ModelosEmExecucao!.Split(" · ")[0];
                    var textos = Arvore(n.MonitorNativo).OfType<TextBlock>().Where(t => t.Text.Contains(nomeDoModelo, StringComparison.Ordinal)).ToList();
                    var alinhado = posicao.X == 0 && posicao.Y >= seloModelo.ActualHeight
                        && Math.Abs(cartaoModelo.ActualWidth - seloModelo.ActualWidth) < 0.5 && cartaoModelo.Padding.Top == 8 && cartaoModelo.Padding.Bottom == 8 && cartaoModelo.ActualHeight >= 48;
                    Verificar($"Marca, posição e modelo único: {marca}", alinhado && textos.Count == 1 && uri?.Contains(marca) == true);
                    cartoesDeModelo[marca] = new JsonObject { ["texto"] = leitura.ModelosEmExecucao, ["icone"] = uri,
                        ["largura_selo"] = seloModelo.ActualWidth, ["largura_modelo"] = cartaoModelo.ActualWidth,
                        ["altura_modelo"] = cartaoModelo.ActualHeight, ["distancia_vertical"] = posicao.Y - seloModelo.ActualHeight };
                    await CapturarXamlAsync(j.ElementoRaiz, Path.Combine(pasta, $"cartao-modelo-{marca}.png"));
                }
                j.DefinirTema(ElementTheme.Default);
                MostrarModelo(leituraModelo with { ModelosEmExecucao = "gpt-6.2-sol / gpt-6.1-terra · Alto" });
                await Conferir("Sessões simultâneas no mesmo cartão", () => Campos("modelCard").SequenceEqual(["gpt-6.2-sol / gpt-6.1-terra · Alto"]));
                MostrarModelo(null);
                await Conferir("Aguardando identificação sem marca de provedor", () =>
                    Campo("modelCard") == "Aguardando identificação do modelo" && !Arvore(n.ConteudoMonitor).OfType<Image>()
                        .Any(i => i.Parent is Border b && b.Parent is Grid g && g.Parent is Border c
                            && Microsoft.UI.Xaml.Automation.AutomationProperties.GetAutomationId(c) == "modelCard" && b.Visibility == Visibility.Visible));
                var aguardando = Arvore(n.ConteudoMonitor).OfType<Border>().Single(b =>
                    Microsoft.UI.Xaml.Automation.AutomationProperties.GetAutomationId(b) == "modelCard");
                aguardando.StartBringIntoView();
                await Esperar(400);
                var aviso = Arvore(aguardando).OfType<TextBlock>().Single();
                var posicaoAviso = aviso.TransformToVisual(aguardando).TransformPoint(default);
                Verificar("Aguardando em duas linhas centralizadas com margem vertical",
                    aviso.ActualHeight >= 27 && aviso.ActualHeight <= 40 && posicaoAviso.Y >= 8
                    && aguardando.ActualHeight - posicaoAviso.Y - aviso.ActualHeight >= 7
                    && aviso.TextAlignment == TextAlignment.Center && aguardando.ActualWidth == 156);
                cartoesDeModelo["aguardando"] = new JsonObject { ["texto"] = aviso.Text, ["altura_texto"] = aviso.ActualHeight,
                    ["altura_modelo"] = aguardando.ActualHeight, ["largura_modelo"] = aguardando.ActualWidth, ["topo_texto"] = posicaoAviso.Y };
                await CapturarXamlAsync(j.ElementoRaiz, Path.Combine(pasta, "cartao-modelo-aguardando.png"));
                p["cartoes_de_modelo"] = cartoesDeModelo;
                var grupos = Enumerable.Range(1, 15).Select(i => new GrupoAnalise("Grupo de teste " + i, i <= 4 ? 1 : 0, i == 5 ? 2 : 1)).ToArray();
                n.MostrarDetalhesDasEtapas(detalhesFicticios with { Grupos = grupos });
                await Conferir("Plano mostra quinze grupos e progresso por grupo",
                    () => Campo("result").Contains("4 de 15 grupos concluídos") && PaginaContem("Grupo de teste 15") && Campo("count0") == "");
                var titulosGrupos = Arvore(n.ConteudoMonitor).OfType<Microsoft.UI.Xaml.Controls.TextBlock>()
                    .Where(t => t.Text.StartsWith("Grupo de teste ")).ToArray();
                var grupoCinco = (Microsoft.UI.Xaml.Controls.StackPanel)titulosGrupos.Single(t => t.Text == "Grupo de teste 5").Parent;
                var contagemGrupo = (Microsoft.UI.Xaml.Controls.TextBlock)grupoCinco.Children[1];
                var barraGrupo = (Microsoft.UI.Xaml.Controls.Grid)grupoCinco.Children[2];
                var cabecalho = Arvore(n.MonitorNativo).OfType<Microsoft.UI.Xaml.Controls.Border>().Single(b => b.Name == "CabecalhoFixo");
                var cabecalhoInicial = cabecalho.Child;
                linhasMonitor.Add($"[{agora.AddSeconds(1):O}] Ação: atualização durante a análise");
                await Conferir("Registro atualiza contagem no cabeçalho", () => Arvore(cabecalho)
                    .OfType<Microsoft.UI.Xaml.Controls.TextBlock>().Any(t => t.Text.Contains("3 atividades registradas")));
                Verificar("Registro preserva cabeçalho e os quinze cartões", ReferenceEquals(cabecalhoInicial, cabecalho.Child)
                    && titulosGrupos.Length == 15 && titulosGrupos.All(t => Arvore(n.ConteudoMonitor).Contains(t)));
                n.MostrarDetalhesDasEtapas(detalhesFicticios with
                {
                    Grupos = grupos.Select((g, i) => i == 4 ? g with { Prontas = 1 } : g).ToArray()
                });
                await Conferir("Avanço parcial do quinto grupo atualiza o mesmo cartão e a mesma barra",
                    () => contagemGrupo.Text == "1 de 2 verificações" && barraGrupo.ColumnDefinitions[0].Width.Value == 50
                        && titulosGrupos.All(t => Arvore(n.ConteudoMonitor).Contains(t)) && Campo("result").Contains("4 de 15"));
                Invocar(Linha(b => Microsoft.UI.Xaml.Automation.AutomationProperties.GetHelpText(b) == "Aberta") ?? throw new InvalidOperationException("Etapa aberta"));
                await Conferir("Recolher etapa", () => Linha(b => Microsoft.UI.Xaml.Automation.AutomationProperties.GetHelpText(b) == "Aberta") is null);
                await AbrirPagina("Consumo");
                await Conferir("Cache 25%, saída 12%, cotas 40% e 12%",
                    () => Campo("cachePercent") == "25%" && Campo("outputHelp").Contains("12%") && Campo("shortPercent") == "40%" && Campo("weeklyPercent") == "12%");
                Invocar(Linha(b => Microsoft.UI.Xaml.Automation.AutomationProperties.GetName(b).Contains("modelo-teste")) ?? throw new InvalidOperationException("Linha de consumo"));
                await Conferir("Detalhes da medição por etapa", () => n.TituloDoDialogo?.Contains("modelo-teste") == true);
                await FecharDialogo();
                n.MostrarConsumo([]);
                await Conferir("Sem telemetria não inventa percentuais", () => Campo("cachePercent") == "—" && Campo("shortPercent") == "—" && Campo("weeklyPercent") == "—");
                await AbrirPagina("Log");
                await Conferir("Log contínuo com os eventos da execução", () =>
                    Arvore(n.ConteudoMonitor).OfType<Microsoft.UI.Xaml.Controls.ListView>().Any(lista =>
                        lista.Items.OfType<string>().Any(texto => texto.Contains("sem hora"))));
                n.ReiniciarEstimativa();
                n.MostrarRelogios(TimeSpan.Zero,agora);
                await AbrirPagina("Resumo");
                await Conferir("Sem previsão informa que aguarda a primeira etapa", () => Campo("eta") == "Aguardando medições");
                n.MostrarEstimativa(new EstimativaAnalise("analyze",25,40,null,PeloEditor:true));
                n.MostrarRelogios(TimeSpan.FromMinutes(20),agora);
                await Conferir("Sem histórico suficiente, o percentual do roteiro não extrapola um horário", () => Campo("eta") == "Histórico insuficiente");
                n.ReiniciarEstimativa();
                n.MostrarResumo(false,null,FluxoNovoRelatorio.Etapas(null,"CONCLUIDO",ordem));
                n.MostrarRelogios(TimeSpan.FromMinutes(22),agora.AddMinutes(2));
                await AbrirPagina("Resumo");
                await Conferir("Todas as etapas concluídas e 100%", () => Campo("percent") == "100%" && Campo("status") == "Análise concluída" && Campo("eta") == "Concluída");
            });
            RegistrarProgramasIniciados();
            Concluir();
            return;
        }

        await Passo("51_novo_relatorio_anexos", async p =>
        {
            await PrepararNovoRelatorioAsync();
            await j.MudarModuloAsync(Modulo.Relatorios);
            await j.ExecutarComandoAsync(ComandosApp.RelatoriosNovo);   // pela faixa de Relatórios
            await j.AguardarNovoRelatorioAsync();
            var abriu = j.ModuloAtual == Modulo.Relatorios && j.PaginaNovoRelatorioVisivel && !j.FolhasVisiveis
                // 2026-11-16: Novo relatório é o primário, com Abrir ao lado; não se repete na aba Arquivo. 5.1.4: com a página aberta o
                // primário perde o verde (o verde é "Analisar com o ChatGPT").
                && j.FaixaAtual.Definicao!.Primario?.Id == ComandosApp.RelatoriosNovo && j.FaixaAtual.Definicao.Secundario?.Id == ComandosApp.ArquivoAbrir
                && !j.FaixaAtual.PrimarioEmDestaque;
            p["pagina_aberta_pela_faixa"] = abriu;

            // Criar processo… (9998/2099 "Fulána de Tál") e, de novo, o mesmo número: nenhuma pasta nova e o aviso exato.
            perguntas.NovoProcesso = new DadosNovoProcesso(9998, 2099, "Fulána de Tál");
            var criado = await j.CriarProcessoAsync();
            var pastaNova = Path.Combine(processosAgentes, "2099", "9998 - 2099 - FULANA DE TAL");
            var criou = criado?.Pasta == pastaNova && Directory.Exists(Path.Combine(pastaNova, "DOCUMENTOS")) && Directory.Exists(Path.Combine(pastaNova, "PROJETO", "INICIAL"))
                && j.ProcessoDoNovoRelatorio?.Pasta == pastaNova;
            var pastasAntes = Directory.GetDirectories(processosAgentes, "*", SearchOption.AllDirectories).Length;
            var repetido = await j.CriarProcessoAsync();
            var avisoRepetido = j.InfoMensagemAtual.Message;
            var naoDuplicou = repetido?.Pasta == pastaNova && Directory.GetDirectories(processosAgentes, "*", SearchOption.AllDirectories).Length == pastasAntes
                && avisoRepetido == $"O processo 9998/2099 já existe: {pastaNova}.";
            perguntas.NovoProcesso = null;
            p["criar_processo"] = criou;
            p["criar_de_novo_nao_duplica"] = naoDuplicou;
            p["aviso_ja_existe"] = avisoRepetido;

            // O 0001 (sem PROJETO\INICIAL): anexos pelo botão e arrastados (uma pasta e um atalho recusados).
            await j.EscolherProcessoNovoRelatorioAsync(j.ProcessosDoNovoRelatorio.First(x => x.Pasta == P0001()));
            var antesDosAnexos = FotografarArvore(processosAgentes);
            perguntas.ArquivosParaAnexar = [planta, requerimento, memorial];
            await j.AnexarAsync();
            await j.SoltarArquivosAsync([foto, fotosPasta, atalho]);
            await j.SoltarArquivosAsync([foto]);    // o mesmo caminho duas vezes entra uma vez
            await j.AguardarNovoRelatorioAsync();
            var linhas = j.AnexosDoNovoRelatorio;
            var recusas = j.RecusasDoNovoRelatorio.ToList();
            await j.SoltarArquivosAsync([fotosPasta, atalho]);
            await j.AguardarNovoRelatorioAsync();
            recusas = j.RecusasDoNovoRelatorio.ToList();
            const string RecusaPasta = "Arraste arquivos, não pastas: fotos.";
            const string RecusaAtalho = "atalho.lnk é um atalho; anexe o arquivo de destino.";
            var quatro = linhas.Count == 4 && j.AnexosDoNovoRelatorio.Count == 4 && recusas.SequenceEqual([RecusaPasta, RecusaAtalho]);
            const string Previa = "Anexado para leitura pela IA";
            var padrao = j.AnexosDoNovoRelatorio.All(a => a.Destino == DestinoAnexo.ProjetoInicial && a.Previa == Previa);
            p["linhas"] = new JsonArray(j.AnexosDoNovoRelatorio.Select(a => (JsonNode)(Path.GetFileName(a.Origem) + " → " + a.Previa)).ToArray());
            p["recusas"] = new JsonArray(recusas.Select(r => (JsonNode)r).ToArray());
            p["quatro_linhas_e_duas_recusas"] = quatro;
            p["destino_padrao_primeira_apresentacao"] = padrao;

            j.DefinirDestino(1, DestinoAnexo.Documento);
            await j.AguardarNovoRelatorioAsync();
            var a2 = j.AnexosDoNovoRelatorio;
            var previas = a2[1].Destino == DestinoAnexo.Documento && a2.All(a => a.Previa == Previa);
            p["previas"] = new JsonArray(a2.Select(a => (JsonNode)a.Previa).ToArray());
            p["previas_por_destino"] = previas;

            // Nada é gravado antes do clique: a lista de arquivos e o sha de cada um são os mesmos.
            var depois = FotografarArvore(processosAgentes);
            var nadaGravado = depois.Count == antesDosAnexos.Count && depois.All(kv => antesDosAnexos.TryGetValue(kv.Key, out var s) && s == kv.Value);
            p["nada_gravado_antes_de_analisar"] = nadaGravado;
            await Esperar(300);
            await CapturarXamlAsync(j.ElementoRaiz, Path.Combine(pasta, "51-novo-relatorio-xaml.png"));
            p["ok"] = abriu && criou && naoDuplicou && quatro && padrao && previas && nadaGravado;
        });

        await Passo("anexos_por_categoria", async p =>
        {
            await PrepararNovoRelatorioAsync();
            await SemRelatorioAbertoAsync();
            await j.MudarModuloAsync(Modulo.Relatorios);
            await j.NovoRelatorioAsync();
            await j.EscolherProcessoNovoRelatorioAsync(j.ProcessosDoNovoRelatorio.First(x => x.Pasta == P0001()));
            var categorias = new[] { DestinoAnexo.ProjetoInicial, DestinoAnexo.Bci, DestinoAnexo.ArtRrt,
                DestinoAnexo.EscrituraCertidao, DestinoAnexo.OutrosDocumentos };
            var zonas = j.NovoRelatorio.CategoriasAnexos.Children.OfType<LinhaCategoriaAnexos>().ToList();
            if (!zonas.Select(z => z.Tag).SequenceEqual(categorias.Cast<object>()) || zonas.Any(z => !Arvore(z).Any(f => f.AllowDrop)))
                throw new InvalidOperationException("As cinco zonas não aceitaram soltura com sua categoria própria.");
            // Os passos anteriores podem deixar anexos do 0001 na tela (o fluxo atual não consome os anexos): o passo começa sem nenhum.
            bool EhRemover(Microsoft.UI.Xaml.Controls.Button b) => AutomationProperties.GetName(b).StartsWith("Remover ", StringComparison.Ordinal);
            p["anexos_herdados"] = j.AnexosDoNovoRelatorio.Count;
            for (var tentativa = 0; tentativa < 50 && j.AnexosDoNovoRelatorio.Count > 0; tentativa++)
            {
                var remover = zonas.SelectMany(z => Arvore(z).OfType<Microsoft.UI.Xaml.Controls.Button>()).FirstOrDefault(EhRemover);
                if (remover is null) break;
                var antesDeRemover = j.AnexosDoNovoRelatorio.Count;
                Invocar(remover);
                await EsperarAteAsync(() => Task.FromResult(j.AnexosDoNovoRelatorio.Count < antesDeRemover), 5000);
            }
            if (j.AnexosDoNovoRelatorio.Count != 0) throw new InvalidOperationException("Os anexos deixados pelos passos anteriores não saíram.");
            foreach (var zona in zonas)
            {
                var botao = Arvore(zona).OfType<Microsoft.UI.Xaml.Controls.Button>().Single(b => !EhRemover(b));
                var antes = j.AnexosDoNovoRelatorio.Count;
                perguntas.ArquivosParaAnexar = [requerimento];
                Invocar(botao);
                if (!await EsperarAteAsync(() => Task.FromResult(j.AnexosDoNovoRelatorio.Count == antes + 1), 5000))
                    throw new InvalidOperationException("Seletor sem anexo na categoria " + zona.Tag);
            }
            var destinosEsperados = categorias.Select(c => c == DestinoAnexo.ProjetoInicial ? Arquivamento.Padrao(P0001()) : c);
            if (!j.AnexosDoNovoRelatorio.Select(a => a.Destino).SequenceEqual(destinosEsperados))
                throw new InvalidOperationException("As escolhas do mesmo arquivo em categorias distintas se perderam.");
            var primeira = j.ProcessoDoNovoRelatorio!;
            var segunda = j.ProcessosDoNovoRelatorio.First(x => x.Pasta != primeira.Pasta);
            await j.EscolherProcessoNovoRelatorioAsync(segunda);
            if (j.AnexosDoNovoRelatorio.Count != 0) throw new InvalidOperationException("Anexos de outro processo na tela.");
            var vazio = Path.Combine(anexosPasta, "vazio.pdf");
            File.WriteAllBytes(vazio, []);
            await j.SoltarArquivosAsync([vazio, fotosPasta, planta], DestinoAnexo.ProjetoInicial);
            if (j.AnexosDoNovoRelatorio.Count != 1 || j.RecusasDoNovoRelatorio.Count != 2)
                throw new InvalidOperationException("A seleção parcial não distinguiu arquivo, pasta e arquivo vazio.");
            await j.EscolherProcessoNovoRelatorioAsync(primeira);
            if (j.AnexosDoNovoRelatorio.Count != 5) throw new InvalidOperationException("A troca de processo perdeu os anexos.");
            await j.SoltarArquivosAsync([planta, memorial], DestinoAnexo.Bci);
            await j.SoltarArquivosAsync([planta], DestinoAnexo.Bci);
            await j.AguardarNovoRelatorioAsync();
            if (j.AnexosDoNovoRelatorio.Count(a => a.Destino == DestinoAnexo.Bci) != 3)
                throw new InvalidOperationException("Soltura, deduplicação ou seleção múltipla incorreta.");
            var removerArt = Arvore(zonas[2]).OfType<Microsoft.UI.Xaml.Controls.Button>()
                .Single(b => AutomationProperties.GetName(b).StartsWith("Remover ", StringComparison.Ordinal));
            Invocar(removerArt);
            if (!await EsperarAteAsync(() => Task.FromResult(j.AnexosDoNovoRelatorio.All(a => a.Destino != DestinoAnexo.ArtRrt)), 5000))
                throw new InvalidOperationException("A remoção do ART/RRT não atualizou sua lista.");
            for (var i = j.AnexosDoNovoRelatorio.Count - 1; i >= 0; i--)
                if (j.AnexosDoNovoRelatorio[i].Destino != DestinoAnexo.Bci) j.RemoverAnexo(i);
            await j.AguardarNovoRelatorioAsync();
            p["categorias"] = new JsonArray(zonas.Select(z => (JsonNode)AutomationProperties.GetName(z)).ToArray());
            p["mesmo_arquivo_nas_cinco_categorias"] = true;
            p["soltura_multipla_sem_duplicata"] = true;
            p["remocao_pela_janela"] = true;
        });
        if (somenteAnexos) { RegistrarProgramasIniciados(); Concluir(); return; }

        await Passo("protocolo_da_capa", async p =>
        {
            const string novo = "PROTO-2707/2026";
            const string campo = "section.folha .cover .dates > div:first-child > b";
            var pacote = Path.Combine(pasta, "protocolo-da-capa.rpmvni");
            ApagarSe(pacote);
            var pdf = Path.Combine(pasta, "protocolo-da-capa.pdf");
            if (!await j.ImportarParaAsync(Path.Combine(corpus, "curto.json"), pacote))
                throw new InvalidOperationException("A importação da capa falhou: " + j.InfoMensagem.Message);
            string Texto() => TabelasRevisao.TextoEfetivo(j.Sessao!.Revisao.Projeto, TabelasRevisao.ProtocoloCapa, "protocolo") ?? "";
            var anterior = Texto();
            async Task ClicarNoProtocolo()
            {
                var pos = await Js(j, $"(() => {{ const e = document.querySelector('{campo}'); e.scrollIntoView({{block:'center',behavior:'instant'}}); const r=e.getBoundingClientRect(); return {{x:r.left+r.width/2,y:r.top+r.height/2}}; }})()");
                await CliqueAsync(j, (pos.GetProperty("x").GetDouble(), pos.GetProperty("y").GetDouble()));
            }
            await GarantirTecladoAsync(j);
            await ClicarNoProtocolo();
            // 28/11/2026: o clique abre a janela da capa (a folha não edita); digita na caixa do protocolo e valida no ✓.
            if (!await EsperarAteAsync(() => Task.FromResult(j.JanelaGrupoAberta && j.CaixaDaJanela("protocolo") is not null), 4000))
                throw new InvalidOperationException("O primeiro clique no valor do protocolo não abriu a janela.");
            j.CaixaDaJanela("protocolo")!.Text = novo;
            await EsperarAteAsync(() => Task.FromResult(j.PendenciasDaJanela == 1), 3000);
            await j.ValidarNaJanelaAsync("protocolo");
            if (!await EsperarAteAsync(() => Task.FromResult(Texto() == novo), 4000))
                throw new InvalidOperationException("A alteração digitada não foi aplicada ao protocolo: " + Texto());
            await j.ExecutarComandoAsync(ComandosApp.EditarDesfazer);
            if (Texto() != anterior) throw new InvalidOperationException("O desfazer não recuperou o protocolo recebido.");
            await j.ExecutarComandoAsync(ComandosApp.EditarRefazer);
            // 28/11/2026 (7-capa.png): o tipo é um menu (ANÁLISE, REANÁLISE); escolher fica pendente, o ✓ aplica e o Desfazer volta.
            // A cor de cada quadro também é menu, só com as cores que o modelo pinta (verde e amarelo).
            string Tipo() => TabelasRevisao.TextoEfetivo(j.Sessao!.Revisao.Projeto, TabelasRevisao.ProtocoloCapa, "rotulo_data") ?? "";
            var menuTipo = j.MenuDaJanela("rotulo_data") ?? throw new InvalidOperationException("A janela da capa não tem o menu do tipo.");
            var tipos = menuTipo.Items.OfType<string>().ToList();
            if (!tipos.Contains("ANÁLISE") || !tipos.Contains("REANÁLISE")) throw new InvalidOperationException("O menu do tipo não oferece ANÁLISE e REANÁLISE: " + string.Join(", ", tipos));
            var tipoAntes = Tipo();
            var outroTipo = tipoAntes == "REANÁLISE" ? "ANÁLISE" : "REANÁLISE";
            menuTipo.SelectedItem = outroTipo;
            if (!await EsperarAteAsync(() => Task.FromResult(j.PendenciasDaJanela == 1), 3000) || Tipo() != tipoAntes)
                throw new InvalidOperationException("Escolher o tipo no menu não ficou pendente (ou já aplicou).");
            await j.ValidarNaJanelaAsync("rotulo_data");
            if (!await EsperarAteAsync(() => Task.FromResult(Tipo() == outroTipo), 4000)) throw new InvalidOperationException("O ✓ não aplicou o tipo escolhido: " + Tipo());
            await j.ExecutarComandoAsync(ComandosApp.EditarDesfazer);
            if (Tipo() != tipoAntes) throw new InvalidOperationException("O desfazer não voltou o tipo da capa.");
            var cores = j.MenuDaJanela("quadros/0/cor")?.Items.Count ?? 0;
            if (cores != 2) throw new InvalidOperationException("O menu da cor do quadro deveria ter verde e amarelo; tem " + cores + ".");
            p["tipo_no_menu"] = true;
            p["cor_no_menu"] = true;
            // Revisão 5.2.1 (M7): a janela da capa na largura mínima: tipo e data, cabeçalhos dos quadros (ponto, título e resumo) e o quadro
            // aberto quebram linha; nada passa da borda da janela.
            if (!await CabeNaJanelaEstreitaAsync(p))
                throw new InvalidOperationException("Na largura mínima, peças da janela da capa passam da borda: " + p["estreita_fora_da_janela"]?.ToJsonString());
            await j.ExecutarComandoAsync(ComandosApp.ArquivoSalvar);
            if (!await j.FecharSessaoAsync() || !await j.AbrirPacoteAsync(pacote) || Texto() != novo)
                throw new InvalidOperationException("O pacote salvo não reabriu com o protocolo esperado.");
            var impresso = await j.ExportarParaAsync(pdf);
            if (!impresso.Ok || !File.Exists(pdf)) throw new InvalidOperationException("A exportação da capa falhou: " + impresso.Erro);
            var atual = j.Sessao!;
            var trava = Trava.CaminhoDe(pacote);
            File.SetAttributes(trava, FileAttributes.Normal);
            File.Delete(trava);
            if (await atual.BaterAsync() || !atual.SomenteLeitura) throw new InvalidOperationException("O relatório continuou gravável sem a trava de ensaio.");
            await ClicarNoProtocolo();
            await Esperar(300);
            if (j.CaixaDaJanela("protocolo") is { IsReadOnly: false } || Texto() != novo) throw new InvalidOperationException("A capa permitiu edição em somente leitura.");
            p["original"] = anterior;
            p["texto_digitado"] = novo;
            p["desfazer_refazer_reabrir"] = true;
            p["somente_leitura_recusou_edicao"] = true;
            p["pdf_sha256"] = ShaDe(pdf);
            await j.FecharSessaoAsync();
        });
        if (somenteProtocolo) { RegistrarProgramasIniciados(); Concluir(); return; }

        // ---------- Legislação: Ajustes › Módulos › Legislação (Tarefa 17; passos 57 a 60) ----------
        // Só os PDFs fictícios de tests\corpus\legislacao, copiados para <pasta>\legislacao-originais (a pasta real LEGISLAÇÃO nunca
        // é lida). Sha, tamanho, data e atributos de cada original são registrados antes e conferidos no fim de cada passo.
        var legOriginais = Path.Combine(pasta, "legislacao-originais");
        if (Directory.Exists(legOriginais)) ApagarArvore(legOriginais);
        CopiarArvore(Path.Combine(corpus, "legislacao"), legOriginais);
        string Leg(string relativo) => Path.Combine(legOriginais, relativo);
        var legLei = Leg(@"MUNICIPAL\LEI 9.999-2099 - FICTICIA.pdf");
        var legLei2 = Leg(@"MUNICIPAL\LEI 9.999-2099 - FICTICIA (VERSAO 2).pdf");
        var legNt = Leg(@"ESTADUAL - CBMES\NT 99-2099 - FICTICIA.pdf");
        var legFederal = Leg(@"FEDERAL\LEI 99.999-2099 - FICTICIA.pdf");
        var legDigital = Leg(@"OUTRAS\DIGITALIZADA - FICTICIA.pdf");
        var legSenha = Leg(@"OUTRAS\SENHA - FICTICIA.pdf");
        var legCorrompido = Leg(@"OUTRAS\CORROMPIDO - FICTICIA.pdf");
        var legNaoPdf = Leg(@"OUTRAS\NAO-E-PDF - FICTICIA.pdf");
        File.SetAttributes(legNt, File.GetAttributes(legNt) | FileAttributes.ReadOnly); // um original só leitura continua só leitura
        static string ShaLeg(string arquivo) => Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(arquivo)));
        static Dictionary<string, (string Sha, long Tamanho, DateTime Escrita, FileAttributes Atributos)> FotoLeg(string raiz) =>
            // Correções 2026-11-15: o cache das imagens extraídas do PDF (<sha>.figuras.json.gz) é dado derivado, gravado quando a extração
            // termina em segundo plano (às vezes durante este passo); não conta como gravação. Qualquer outro arquivo continua conferido.
            Directory.GetFiles(raiz, "*", SearchOption.AllDirectories).Where(f => !f.EndsWith(".figuras.json.gz", StringComparison.OrdinalIgnoreCase)).ToDictionary(f => f, f =>
            {
                var i = new FileInfo(f);
                return (ShaLeg(f), i.Length, i.LastWriteTimeUtc, SemNuvem(i.Attributes));
            }, StringComparer.OrdinalIgnoreCase);
        var fotoLegOriginais = FotoLeg(legOriginais);
        bool OriginaisLegIntactos(JsonObject p)
        {
            var agora = FotoLeg(legOriginais);
            var ok = agora.Count == fotoLegOriginais.Count && fotoLegOriginais.All(kv => agora.TryGetValue(kv.Key, out var v) && v == kv.Value);
            p["originais_intactos"] = ok;
            return ok;
        }
        var dadosLeg = Path.Combine(PastaDados.Raiz, "legislacao");
        string CopiaLeg(string original) => Path.Combine(dadosLeg, ShaLeg(original) + ".pdf");
        string IndiceLeg(string original) => Path.Combine(dadosLeg, ShaLeg(original) + ".texto.json.gz");
        IReadOnlyList<string> CopiasLeg() => Directory.Exists(dadosLeg)
            ? Directory.GetFiles(dadosLeg, "*.pdf").Select(f => Path.GetFileName(f)).Where(n => System.Text.RegularExpressions.Regex.IsMatch(n, "(?i)^[0-9a-f]{64}\\.pdf$")).Order(StringComparer.Ordinal).ToList()
            : [];
        int EntradasLeg() => Directory.Exists(Path.Combine(dadosLeg, ".entrada")) ? Directory.GetFileSystemEntries(Path.Combine(dadosLeg, ".entrada")).Length : 0;
        JsonArray LinhasEmJson(IReadOnlyList<LinhaAnexo> l) => new(l.Select(x => (JsonNode)$"{x.Titulo} | {Esferas.Rotulo(x.Esfera)} | {x.Detalhe} | {x.Selo}").ToArray());
        LinhaAnexo? LinhaDe(string titulo) => j.LinhasLegislacaoAjustes.FirstOrDefault(l => l.Titulo == titulo);
        var anexadoEm = new System.Text.RegularExpressions.Regex(@"^anexado em \d{2}/\d{2}/\d{4} \d{2}:\d{2}$");
        const string TituloLei = "Lei nº 9.999/2099 (fictícia)";

        // Tarefa 14: os passos 58–63, 30 e 48 partem do estado que o anterior deixa. Se ele falhou e deixou outro, o estado é refeito aqui pelo
        // app (excluir tudo e anexar de novo), para uma falha não derrubar os seguintes; o passo registra "estado_refeito".
        async Task GarantirLegislacaoAsync(int depoisDo, JsonObject p)
        {
            string[] esperado = depoisDo switch
            {
                57 => ["LEI 9.999-2099 - FICTICIA", "NT 99-2099 - FICTICIA"],
                58 => ["DIGITALIZADA - FICTICIA", "LEI 9.999-2099 - FICTICIA", "NT 99-2099 - FICTICIA"],
                59 => ["DIGITALIZADA - FICTICIA", "LEI 9.999-2099 - FICTICIA", "LEI 99.999-2099 - FICTICIA", "NT 99-2099 - FICTICIA"],
                _ => ["DIGITALIZADA - FICTICIA", "LEI 99.999-2099 - FICTICIA", "NT 99-2099 - FICTICIA", TituloLei],
            };
            var atuais = j.LinhasLegislacaoAjustes.Select(l => l.Titulo).Order(StringComparer.Ordinal).ToList();
            if (atuais.SequenceEqual(esperado.Order(StringComparer.Ordinal)) && (depoisDo < 60 || LinhaDe(TituloLei)?.Paginas == "4 páginas")) return;
            var confirmar = perguntas.Confirmar;
            perguntas.Confirmar = true;
            try
            {
                foreach (var l in j.LinhasLegislacaoAjustes.ToList()) await j.ExcluirAnexoAsync(l.Id);
                string[] lista = depoisDo switch
                {
                    57 => [legLei, legNt],
                    58 => [legLei, legNt, legDigital],
                    59 => [legFederal, legNt, legLei, legDigital],
                    _ => [legFederal, legNt, legLei2, legDigital],
                };
                perguntas.ListasParaAbrir.Enqueue(lista);
                await j.AnexarLegislacaoAsync();
                if (depoisDo >= 60)
                {
                    var v2 = LinhaDe("LEI 9.999-2099 - FICTICIA (VERSAO 2)") ?? throw new InvalidOperationException("a versão 2 da lei não foi anexada ao refazer o estado");
                    await j.RenomearAnexoAsync(v2.Id, TituloLei);
                }
            }
            finally { perguntas.Confirmar = confirmar; }
            p["estado_refeito"] = "depois do passo " + depoisDo;
        }

        await Passo("57_legislacao_anexar_dois", async p =>
        {
            await j.ReindexacaoLegislacao; // nada em segundo plano mexendo na pasta enquanto ela é apagada
            if (Directory.Exists(dadosLeg)) ApagarArvore(dadosLeg);
            await j.MudarModuloAsync(Modulo.Ajustes);
            perguntas.ListasParaAbrir.Enqueue([legLei, legNt]);
            var resumo = await j.AnexarLegislacaoAsync();
            var linhas = j.LinhasLegislacaoAjustes;
            p["resumo"] = resumo;
            p["linhas"] = LinhasEmJson(linhas);
            p["total"] = j.TotalLegislacaoAjustes;
            var linhasOk = linhas.Count == 2
                && linhas[0] is { Titulo: "NT 99-2099 - FICTICIA", Esfera: Esfera.Estadual, Arquivo: "NT 99-2099 - FICTICIA.pdf", Paginas: "2 páginas", Selo: null }
                && linhas[1] is { Titulo: "LEI 9.999-2099 - FICTICIA", Esfera: Esfera.Municipal, Arquivo: "LEI 9.999-2099 - FICTICIA.pdf", Paginas: "3 páginas", Selo: null }
                && linhas[0].Tamanho == ListaLegislacao.Tamanho(new FileInfo(legNt).Length) && linhas[1].Tamanho == ListaLegislacao.Tamanho(new FileInfo(legLei).Length)
                && linhas.All(l => anexadoEm.IsMatch(l.AnexadoEm));
            var copias = CopiasLeg();
            var pastaOk = copias.SequenceEqual(new[] { ShaLeg(legLei).ToUpperInvariant() + ".PDF", ShaLeg(legNt).ToUpperInvariant() + ".PDF" }.Order(StringComparer.Ordinal))
                && File.ReadAllBytes(CopiaLeg(legLei)).AsSpan().SequenceEqual(File.ReadAllBytes(legLei))
                && File.ReadAllBytes(CopiaLeg(legNt)).AsSpan().SequenceEqual(File.ReadAllBytes(legNt))
                && File.Exists(IndiceLeg(legLei)) && File.Exists(IndiceLeg(legNt)) && File.Exists(Path.Combine(dadosLeg, "catalogo.json")) && EntradasLeg() == 0;
            p["pasta_de_dados"] = new JsonArray(copias.Select(c => (JsonNode)c).ToArray());
            p["ok"] = resumo == "2 PDFs anexados." && j.AvisoLegislacaoAjustes.IsOpen && j.AvisoLegislacaoAjustes.Message == resumo
                && linhasOk && pastaOk && j.TotalLegislacaoAjustes.StartsWith("2 leis anexadas · ", StringComparison.Ordinal) && OriginaisLegIntactos(p);
        });

        await Passo("58_legislacao_recusas", async p =>
        {
            await GarantirLegislacaoAsync(57, p);
            // Anexar a partir do módulo Legislação: o andamento, o Cancelar e o resumo (com as recusas) aparecem nele; um segundo clique avisa.
            var moduloAntes = j.ModuloAtual;
            await j.MudarModuloAsync(Modulo.Legislacao);
            perguntas.ListasParaAbrir.Enqueue([legLei, legNaoPdf, legSenha, legCorrompido, legDigital]);
            var anexando = j.AnexarLegislacaoAsync();
            var segundo = await j.AnexarLegislacaoAsync();
            var andamentoNaLegislacao = j.ProgressoNaLegislacao;
            var progressoVisivel = j.LeitorLegislacao.ProgressoAnexo.Visibility == Visibility.Visible;
            var resumo = await anexando;
            var avisoLeg = j.LeitorLegislacao.AvisoMensagem;
            var naLegislacao = segundo == MainWindow.AnexacaoEmAndamento && andamentoNaLegislacao.Length > 0
                && progressoVisivel
                && avisoLeg.IsOpen && avisoLeg.Message == resumo && avisoLeg.Severity == Microsoft.UI.Xaml.Controls.InfoBarSeverity.Warning
                && j.LeitorLegislacao.ProgressoAnexo.Visibility == Visibility.Collapsed;
            p["no_modulo_legislacao"] = new JsonObject { ["segundo_clique"] = segundo, ["andamento"] = andamentoNaLegislacao, ["ok"] = naLegislacao };
            // Passos independentes: a InfoBar do resumo sai (aberta, ela muda a altura do leitor quando outro passo a fechar, e o PDF.js refaz a página).
            avisoLeg.IsOpen = false;
            if (moduloAntes != Modulo.Legislacao) await j.MudarModuloAsync(moduloAntes);
            p["resumo"] = resumo;
            var linhas = j.LinhasLegislacaoAjustes;
            p["linhas"] = LinhasEmJson(linhas);
            const string Esperado = "1 PDF anexado (1 já estava anexado e foi ignorado); 3 recusados:\n“NAO-E-PDF - FICTICIA.pdf” não é um arquivo PDF.\n“SENHA - FICTICIA.pdf” está protegido por senha e não pode ser aberto pelo editor. Anexe uma cópia sem senha.\n“CORROMPIDO - FICTICIA.pdf” não pôde ser lido como PDF (arquivo danificado ou incompleto).";
            var digital = LinhaDe("DIGITALIZADA - FICTICIA");
            p["ok"] = resumo == Esperado && naLegislacao && linhas.Count == 3 && digital is { Esfera: Esfera.Outras, Paginas: "1 página", Selo: "Sem texto pesquisável" }
                && CopiasLeg().Count == 3 && EntradasLeg() == 0 && j.AvisoLegislacaoAjustes.Severity == Microsoft.UI.Xaml.Controls.InfoBarSeverity.Warning
                && OriginaisLegIntactos(p);
        });

        await Passo("59_legislacao_excluir_e_anexar_novos", async p =>
        {
            await GarantirLegislacaoAsync(58, p);
            var nt = LinhaDe("NT 99-2099 - FICTICIA") ?? throw new InvalidOperationException("a NT não está na lista");
            var lei = LinhaDe("LEI 9.999-2099 - FICTICIA") ?? throw new InvalidOperationException("a lei não está na lista");
            var outros = new[] { CopiaLeg(legLei), IndiceLeg(legLei), CopiaLeg(legDigital), IndiceLeg(legDigital) }
                .ToDictionary(f => f, f => (ShaLeg(f), File.GetLastWriteTimeUtc(f)));
            const string Titulo = "Excluir “NT 99-2099 - FICTICIA”?";
            const string Texto = "A cópia do PDF guardada pelo editor e o seu índice de pesquisa serão apagados. O arquivo original (NT 99-2099 - FICTICIA.pdf) não é alterado.";
            perguntas.RespostaPorTitulo[Titulo] = true;
            var antes = perguntas.Confirmacoes.Count;
            var excluiu = await j.ExcluirAnexoAsync(nt.Id);
            perguntas.RespostaPorTitulo.Remove(Titulo);
            var pergunta = perguntas.Confirmacoes.Skip(antes).ToList();
            var perguntaOk = pergunta.Count == 1 && pergunta[0] == (Titulo, Texto, "Excluir", "Cancelar");
            var depoisDeExcluir = j.LinhasLegislacaoAjustes.Select(l => l.Titulo).ToList();
            var apagou = !File.Exists(CopiaLeg(legNt)) && !File.Exists(IndiceLeg(legNt));
            var outrosIguais = outros.All(kv => File.Exists(kv.Key) && (ShaLeg(kv.Key), File.GetLastWriteTimeUtc(kv.Key)) == kv.Value);
            var pesquisa = (await j.Legislacao.IndiceAsync()).Pesquisar("afastamento");
            p["excluir"] = new JsonObject
            {
                ["pergunta"] = pergunta.Count == 1 ? pergunta[0].Titulo + " / " + pergunta[0].Texto : "(" + pergunta.Count + " perguntas)",
                ["linhas"] = new JsonArray(depoisDeExcluir.Select(t => (JsonNode)t).ToArray()), ["pesquisa"] = pesquisa.Total,
            };
            var excluirOk = excluiu && perguntaOk && apagou && outrosIguais
                && depoisDeExcluir.SequenceEqual(["LEI 9.999-2099 - FICTICIA", "DIGITALIZADA - FICTICIA"])
                && pesquisa.Total == 3 && pesquisa.Resultados.All(r => r.AnexoId == lei.Id) && pesquisa.Resultados.Select(r => r.Pagina).SequenceEqual([1, 2, 3]);

            perguntas.ListasParaAbrir.Enqueue([legFederal, legNt]);
            var resumo = await j.AnexarLegislacaoAsync();
            var linhas = j.LinhasLegislacaoAjustes;
            var pesquisa4 = (await j.Legislacao.IndiceAsync()).Pesquisar("afastamento");
            var ntNova = LinhaDe("NT 99-2099 - FICTICIA");
            p["anexar_de_novo"] = new JsonObject { ["resumo"] = resumo, ["linhas"] = LinhasEmJson(linhas), ["pesquisa"] = pesquisa4.Total };
            var anexarOk = resumo == "2 PDFs anexados."
                && linhas.Select(l => l.Titulo).SequenceEqual(["LEI 99.999-2099 - FICTICIA", "NT 99-2099 - FICTICIA", "LEI 9.999-2099 - FICTICIA", "DIGITALIZADA - FICTICIA"])
                && linhas.Select(l => l.Esfera).SequenceEqual([Esfera.Federal, Esfera.Estadual, Esfera.Municipal, Esfera.Outras])
                && ntNova is not null && ntNova.Id != nt.Id && pesquisa4.Total == 4;

            // "Cancelar" na pergunta: nada muda (linhas e arquivos).
            var federal = LinhaDe("LEI 99.999-2099 - FICTICIA")!;
            var tituloFederal = "Excluir “LEI 99.999-2099 - FICTICIA”?";
            var linhasAntes = j.LinhasLegislacaoAjustes.ToList();
            var arquivosAntes = FotoLeg(dadosLeg);
            perguntas.RespostaPorTitulo[tituloFederal] = false;
            var cancelou = !await j.ExcluirAnexoAsync(federal.Id);
            perguntas.RespostaPorTitulo.Remove(tituloFederal);
            var nadaMudou = cancelou && j.LinhasLegislacaoAjustes.SequenceEqual(linhasAntes)
                && FotoLeg(dadosLeg) is var arquivosDepois && arquivosDepois.Count == arquivosAntes.Count
                && arquivosAntes.All(kv => arquivosDepois.TryGetValue(kv.Key, out var v) && v == kv.Value);
            p["cancelar_nao_muda"] = nadaMudou;
            p["ok"] = excluirOk && anexarOk && nadaMudou && OriginaisLegIntactos(p);
        });

        await Passo("60_legislacao_editar_e_substituir", async p =>
        {
            await GarantirLegislacaoAsync(59, p);
            // As linhas ficam em Ajustes › Módulos › Legislação (auditoria §3.3).
            j.AjustesPagina.MostrarCategoria(CategoriasAjustes.Modulos);
            var lei = LinhaDe("LEI 9.999-2099 - FICTICIA") ?? throw new InvalidOperationException("a lei não está na lista");
            const string Novo = "Lei nº 9.999/2099 (fictícia)";
            var renomeou = await j.RenomearAnexoAsync(lei.Id, Novo) is null && j.LinhasLegislacaoAjustes.Any(l => l.Id == lei.Id && l.Titulo == Novo);
            var vazio = await j.RenomearAnexoAsync(lei.Id, "");
            var vazioOk = vazio == "O título não pode ficar vazio." && j.AvisoLegislacaoAjustes.Message == vazio
                && j.LinhasLegislacaoAjustes.Single(l => l.Id == lei.Id).Titulo == Novo;
            // Esfera: muda e volta (o estado que o leitor usa fica o mesmo).
            var digital = LinhaDe("DIGITALIZADA - FICTICIA")!;
            await j.DefinirEsferaAnexoAsync(digital.Id, Esfera.Municipal);
            var mudouEsfera = j.LinhasLegislacaoAjustes.Single(l => l.Id == digital.Id).Esfera == Esfera.Municipal
                && new AcervoLegislacao(dadosLeg).Listar().Single(a => a.Id == digital.Id).Esfera == Esfera.Municipal;
            await j.DefinirEsferaAnexoAsync(digital.Id, Esfera.Outras);
            var voltouEsfera = j.LinhasLegislacaoAjustes.Single(l => l.Id == digital.Id).Esfera == Esfera.Outras;

            var copiaAntiga = CopiaLeg(legLei);
            var indiceAntigo = IndiceLeg(legLei);
            perguntas.ArquivoParaAbrir = legLei2;
            var recusa = await j.SubstituirAnexoAsync(lei.Id);
            var depois = j.LinhasLegislacaoAjustes.SingleOrDefault(l => l.Id == lei.Id);
            var versao2 = (await j.Legislacao.IndiceAsync()).Pesquisar("versao 2");
            p["substituir"] = new JsonObject
            {
                ["recusa"] = recusa, ["linha"] = depois is null ? null : $"{depois.Titulo} | {depois.Detalhe}", ["versao_2"] = versao2.Total,
            };
            var substituiu = recusa is null && depois is { Titulo: Novo, Esfera: Esfera.Municipal, Paginas: "4 páginas", Arquivo: "LEI 9.999-2099 - FICTICIA (VERSAO 2).pdf" }
                && versao2.Total == 1 && versao2.Resultados[0] is { Pagina: 4 } r && r.AnexoId == lei.Id
                && !File.Exists(copiaAntiga) && !File.Exists(indiceAntigo) && File.Exists(CopiaLeg(legLei2)) && EntradasLeg() == 0;

            // Gravado de verdade: um acervo novo sobre a mesma pasta lista as mesmas 4 linhas com os mesmos campos.
            var novo = new AcervoLegislacao(dadosLeg);
            var relidas = novo.Listar().Select(a => ListaLegislacao.Linha(a, novo.Estado(a.Id), false, TimeZoneInfo.Local)).ToList();
            var gravado = relidas.SequenceEqual(j.LinhasLegislacaoAjustes);
            p["linhas"] = LinhasEmJson(j.LinhasLegislacaoAjustes);
            try { await CapturarXamlAsync(j.ElementoRaiz, Path.Combine(pasta, "60-ajustes-legislacao.png")); } catch (Exception e) { p["captura"] = e.Message; }
            p["ok"] = renomeou && vazioOk && mudouEsfera && voltouEsfera && substituiu && gravado && relidas.Count == 4 && OriginaisLegIntactos(p);
        });


        // ---------- Legislação: o módulo e o leitor (Tarefa 18; passos 30, 61, 62, 63 e 48, nessa ordem, sobre o estado do 60) ----------
        // O estado que os passos 57–60 deixam: Federal, NT, lei ("Lei nº 9.999/2099 (fictícia)", versão 2, 4 páginas, 5 marcadores) e
        // digitalizada. A área de transferência e as aberturas externas só são registradas.
        AreaTransferencia.Simular = true;
        string IdDe(string titulo) => j.LinhasLegislacaoAjustes.Single(l => l.Titulo == titulo).Id;
        async Task<JsonElement> JsLeitor(string expressao)
        {
            var r = await j.LeitorPdf!.AvaliarAsync(expressao);
            return r.TryGetProperty("value", out var v) ? v : r;
        }
        async Task<bool> EsperarPagina(int pagina) => await EsperarAteAsync(() => Task.FromResult(j.RodapeLegislacao.StartsWith($"Página {pagina} de ", StringComparison.Ordinal)), 5000);
        async Task TeclaLeitor(string key, string code, int vk, int modificadores)
        {
            // O foco no contêiner do PDF (só sem seleção: a tecla de citar precisa da seleção feita antes).
            await JsLeitor("(document.getSelection().isCollapsed && document.getElementById('container').focus(), true)");
            await j.LeitorPdf!.CdpAsync("Input.dispatchKeyEvent", new { type = "rawKeyDown", key, code, windowsVirtualKeyCode = vk, nativeVirtualKeyCode = vk, modifiers = modificadores });
            await j.LeitorPdf!.CdpAsync("Input.dispatchKeyEvent", new { type = "keyUp", key, code, windowsVirtualKeyCode = vk, nativeVirtualKeyCode = vk, modifiers = modificadores });
        }
        async Task<bool> EsperarTextoDaPagina(int pagina)
        {
            await j.IrPaginaLegislacaoAsync(pagina);
            return await EsperarAteAsync(async () => (await JsLeitor($"document.querySelectorAll('.page[data-page-number=\"{pagina}\"] .textLayer span').length")).GetInt32() > 0, 10000);
        }
        Task<JsonElement> SelecionarNoLeitor(int pi, string inicio, int pf, string fim) => JsLeitor($$"""
            (() => {
              const achar = (p, t) => {
                const spans = [...document.querySelectorAll('.page[data-page-number="' + p + '"] .textLayer span')];
                for (const s of spans) { const n = s.firstChild; if (n && n.nodeType === 3 && n.data.includes(t)) return [n, n.data.indexOf(t)]; }
                return null;
              };
              const a = achar({{pi}}, {{JsonSerializer.Serialize(inicio)}}), b = achar({{pf}}, {{JsonSerializer.Serialize(fim)}});
              if (!a || !b) return false;
              const r = document.createRange();
              r.setStart(a[0], a[1]);
              r.setEnd(b[0], b[1] + {{JsonSerializer.Serialize(fim)}}.length);
              const s = document.getSelection(); s.removeAllRanges(); s.addRange(r);
              return true;
            })()
            """);

        await Passo("30_legislacao_leitor", async p =>
        {
            await GarantirLegislacaoAsync(60, p);
            var fotoAntes = FotoLeg(dadosLeg);
            var trilho = j.TrilhoAtual.Modulos.Select(Modulos.Rotulo).ToList();
            p["trilho"] = new JsonArray(trilho.Select(t => (JsonNode)t).ToArray());
            // Os rótulos e, auditoria §1.2, o ícone colorido de cada módulo (o template de IconesModulos.xaml, não o glifo de reserva).
            var trilhoOk = trilho.SequenceEqual(Faixas.Disponiveis.Select(Modulos.Rotulo))
                && j.TrilhoAtual.Modulos.All(j.TrilhoAtual.IconeCarregado);
            await j.MudarModuloAsync(Modulo.Legislacao);
            await EsperarAteAsync(() => Task.FromResult(j.LeitorPdf is not null), 30000);
            var grupos = j.LeisMostradas;
            p["grupos"] = new JsonArray(grupos.Select(g => (JsonNode)(g.Grupo + ": " + string.Join(" | ", g.Linhas.Select(l => l.Titulo)))).ToArray());
            var listaOk = j.AbaDoPainelLegislacao == "Leis" && grupos.Select(g => g.Grupo).SequenceEqual(["Federal", "Estadual", "Municipal", "Outras"])
                && grupos.All(g => g.Linhas.Count == 1) && grupos.Sum(g => g.Linhas.Count) == 4;
            j.FiltrarLeis("nt 99-2099");
            var filtroOk = j.LeisMostradas is [{ Grupo: "Estadual", Linhas: [{ Titulo: "NT 99-2099 - FICTICIA" }] }];
            j.FiltrarLeis("");
            var lei = IdDe(TituloLei);
            var abriu = await j.AbrirLeiAsync(lei);
            var url = j.LeitorPdf!.Core.Source;
            p["url"] = url;
            p["rodape_ao_abrir"] = j.RodapeLegislacao;
            var abrirOk = abriu && url == "https://leg.pmvni.invalid/leitor.html" && j.RodapeLegislacao.StartsWith("Página 1 de 4", StringComparison.Ordinal);
            await j.ExecutarComandoAsync(ComandosApp.LegislacaoPaginaProxima);
            var proximaOk = await EsperarPagina(2);
            await TeclaLeitor("ArrowDown", "ArrowDown", 40, 1); // Alt+↓ dentro do PDF: a página repassa o atalho
            var atalhoOk = await EsperarPagina(3);
            p["rodape_depois_do_atalho"] = j.RodapeLegislacao;
            var marcadores = j.MarcadoresDaLei;
            p["marcadores"] = new JsonArray(marcadores.Select(m => (JsonNode)m.Titulo).ToArray());
            var marcadoresOk = j.LeitorLegislacao.AbaMarcadores.IsEnabled && marcadores.Count == 5;
            await j.IrPaginaLegislacaoAsync(1);
            var anexo = marcadores.Select((m, i) => (m, i)).Single(x => x.m.Titulo == "Anexo I").i;
            await j.IrMarcadorLegislacaoAsync([anexo]);
            var anexoOk = await EsperarPagina(3);
            var escalas = new JsonObject();
            var escalaOk = true;
            foreach (var (id, nome) in new[] { (ComandosApp.LegislacaoZoomMais, "mais"), (ComandosApp.LegislacaoZoomMenos, "menos"), (ComandosApp.LegislacaoPaginaInteira, "pagina"), (ComandosApp.LegislacaoAjustarLargura, "largura") })
            {
                var antes = j.RodapeLegislacao;
                await j.ExecutarComandoAsync(id);
                escalas[nome] = j.RodapeLegislacao;
                escalaOk &= j.RodapeLegislacao != antes;
            }
            p["escalas"] = escalas;
            var digital = IdDe("DIGITALIZADA - FICTICIA");
            await j.AbrirLeiAsync(digital);
            var aviso = j.LeitorLegislacao.AvisoSemTexto;
            var semTextoOk = aviso.IsOpen && aviso.Message == "Este PDF não tem texto pesquisável: a pesquisa e a cópia de texto não funcionam nele."
                && !j.LeitorLegislacao.AbaMarcadores.IsEnabled && !j.FaixaAtual.Habilitado(ComandosApp.LegislacaoMarcadores)
                && !j.FaixaAtual.Habilitado(ComandosApp.LegislacaoCopiar) && j.RodapeLegislacao.StartsWith("Página 1 de 1", StringComparison.Ordinal);
            var fotoDepois = FotoLeg(dadosLeg);
            var nadaGravado = fotoDepois.Count == fotoAntes.Count && fotoAntes.All(kv => fotoDepois.TryGetValue(kv.Key, out var v) && v == kv.Value);
            p["bloqueadas"] = j.RequisicoesBloqueadasLegislacao;
            p["csp"] = j.ViolacoesCspLegislacao;
            p["conferencias"] = new JsonObject
            {
                ["trilho"] = trilhoOk, ["lista"] = listaOk, ["filtro"] = filtroOk, ["abrir"] = abrirOk, ["proxima"] = proximaOk, ["atalho"] = atalhoOk,
                ["marcadores"] = marcadoresOk, ["anexo_i"] = anexoOk, ["escala"] = escalaOk, ["sem_texto"] = semTextoOk, ["nada_gravado"] = nadaGravado,
            };
            try { await CapturarXamlAsync(j.ElementoRaiz, Path.Combine(pasta, "30-legislacao.png")); } catch (Exception e) { p["captura"] = e.Message; }
            p["ok"] = trilhoOk && listaOk && filtroOk && abrirOk && proximaOk && atalhoOk && marcadoresOk && anexoOk && escalaOk && semTextoOk && nadaGravado
                && j.RequisicoesBloqueadasLegislacao == 0 && j.ViolacoesCspLegislacao == 0;
        });

        await Passo("61_legislacao_pesquisa_na_lei", async p =>
        {
            await GarantirLegislacaoAsync(60, p);
            await j.MudarModuloAsync(Modulo.Legislacao);
            await j.AbrirLeiAsync(IdDe(TituloLei));
            var dica = j.DicaDaPesquisa;
            var r = new JsonObject();
            await j.DigitarPesquisaAsync("AFASTAMENTO");
            r["afastamento"] = j.TextoResultadoPesquisa;
            await j.IrNaPesquisaAsync(1);
            r["enter"] = j.TextoResultadoPesquisa;
            await j.IrNaPesquisaAsync(-1);
            await j.IrNaPesquisaAsync(-1);
            r["shift_enter_2x"] = j.TextoResultadoPesquisa;
            await j.DigitarPesquisaAsync("ocupacao");
            r["ocupacao"] = j.TextoResultadoPesquisa;
            await j.DigitarPesquisaAsync("inexistentexyz");
            r["inexistente"] = j.TextoResultadoPesquisa;
            await j.DigitarPesquisaAsync("");
            var realces = await EsperarAteAsync(async () => (await JsLeitor("document.querySelectorAll('.highlight').length")).GetInt32() == 0, 3000);
            await j.AbrirLeiAsync(IdDe("DIGITALIZADA - FICTICIA"));
            await j.DigitarPesquisaAsync("x");
            r["digitalizada"] = j.TextoResultadoPesquisa;
            await j.DigitarPesquisaAsync("");
            p["contadores"] = r;
            p["dica"] = dica;
            p["ok"] = dica == "Pesquisar nesta lei" && (string?)r["afastamento"] == "1 de 3" && (string?)r["enter"] == "2 de 3" && (string?)r["shift_enter_2x"] == "3 de 3"
                && (string?)r["ocupacao"] == "1 de 2" && (string?)r["inexistente"] == "Nenhuma ocorrência" && realces
                && (string?)r["digitalizada"] == "Este PDF não tem texto pesquisável.";
        });

        await Passo("leitura_lei_realce", async p =>
        {
            await GarantirLegislacaoAsync(60, p);
            await j.MudarModuloAsync(Modulo.Legislacao);
            await j.AbrirLeiAsync(IdDe(TituloLei), 2, "afastamento");
            bool TermoVisivel() => Arvore(j.ElementoRaiz).OfType<TextBlock>().Any(t => t.TextHighlighters.Count > 0 && t.ActualWidth > 0);
            p["termo_destacado"] = await EsperarAteAsync(() => Task.FromResult(TermoVisivel()), 5000);
            var indice = j.BotoesDoIndice.First(b =>
                Microsoft.UI.Xaml.Automation.AutomationProperties.GetName(b).StartsWith("Art", StringComparison.OrdinalIgnoreCase));
            ((IInvokeProvider)new ButtonAutomationPeer(indice).GetPattern(PatternInterface.Invoke)).Invoke();
            p["topico_destacado"] = await EsperarAteAsync(() => Task.FromResult(!TermoVisivel() &&
                Arvore(j.ElementoRaiz).OfType<Border>().Any(b => b.BorderThickness.Left == 3 &&
                b.Padding.Left == 6 && b.BorderBrush != null && b.ActualWidth > 0)), 5000);
            p["ok"] = p["termo_destacado"]!.GetValue<bool>() && p["topico_destacado"]!.GetValue<bool>();
        });
        if (somenteLeituraLei) { RegistrarProgramasIniciados(); Concluir(); return; }

        await Passo("62_legislacao_pesquisa_em_todas", async p =>
        {
            await GarantirLegislacaoAsync(60, p);
            await j.MudarModuloAsync(Modulo.Legislacao);
            await j.ExecutarComandoAsync(ComandosApp.LegislacaoEscopoTodas);
            var dica = j.DicaDaPesquisa;
            await j.DigitarPesquisaAsync("afastamento");
            var grupos = j.ResultadosMostrados;
            p["cabecalho"] = j.CabecalhoResultados;
            p["resultados"] = new JsonArray(grupos.Select(g => (JsonNode)(g.Lei + ": " + string.Join(" | ", g.Linhas))).ToArray());
            var listaOk = j.AbaDoPainelLegislacao == "Resultados" && j.CabecalhoResultados == "4 resultados em 2 leis" && grupos.Count == 2
                && grupos[0].Lei == "NT 99-2099 - FICTICIA" && grupos[0].Linhas.SequenceEqual(["p. 2 — 5.1 O afastamento entre edificações fictícias é de 4,00 m."])
                && grupos[1].Lei == TituloLei && grupos[1].Linhas.Select(l => l[..5]).SequenceEqual(["p. 1 ", "p. 2 ", "p. 3 "]);
            var p3 = j.ResultadosDaPesquisa.Single(x => x.AnexoId == IdDe(TituloLei) && x.Pagina == 3);
            var abriu = await j.AbrirResultadoAsync(p3, "afastamento");
            await EsperarPagina(3);
            p["depois_de_clicar"] = new JsonObject { ["rodape"] = j.RodapeLegislacao, ["contador"] = j.TextoResultadoPesquisa, ["dica"] = j.DicaDaPesquisa };
            var clicarOk = abriu && j.LeiAbertaNoLeitor?.Titulo == TituloLei && j.RodapeLegislacao.StartsWith("Página 3 de 4", StringComparison.Ordinal)
                && !j.EscopoTodasAsLeis && j.DicaDaPesquisa == "Pesquisar nesta lei" && j.TextoResultadoPesquisa == "3 de 3";
            await j.DigitarPesquisaAsync(""); // Esc / caixa vazia: volta à aba Leis
            var voltouOk = j.AbaDoPainelLegislacao == "Leis";
            await j.ExecutarComandoAsync(ComandosApp.LegislacaoEscopoTodas);
            await j.DigitarPesquisaAsync("a");
            p["termo_curto"] = j.CabecalhoResultados;
            var curtoOk = j.CabecalhoResultados == "Digite ao menos 2 caracteres." && j.ResultadosMostrados.Count == 0;
            await j.DigitarPesquisaAsync("");
            await j.ExecutarComandoAsync(ComandosApp.LegislacaoEscopoLei);
            p["ok"] = dica == "Pesquisar em todas as leis" && listaOk && clicarOk && voltouOk && curtoOk;
        });

        await Passo("63_legislacao_copiar_e_citar", async p =>
        {
            await GarantirLegislacaoAsync(60, p);
            await j.MudarModuloAsync(Modulo.Legislacao);
            await j.AbrirLeiAsync(IdDe(TituloLei), 2);
            await JsLeitor("document.getSelection().removeAllRanges(), true");
            await EsperarAteAsync(() => Task.FromResult(!j.FaixaAtual.Habilitado(ComandosApp.LegislacaoCopiar)), 3000);
            var f = j.FaixaAtual;
            var semSelecaoOk = !f.Habilitado(ComandosApp.LegislacaoCopiar) && !f.Habilitado(ComandosApp.LegislacaoCopiarCitacao)
                && f.Dica(ComandosApp.LegislacaoCopiar) == "Selecione um trecho do texto." && f.Dica(ComandosApp.LegislacaoCopiarCitacao) == "Selecione um trecho do texto.";
            const string Trecho = "O afastamento frontal mínimo é de 3,00 m.";
            await j.ExecutarComandoAsync(ComandosApp.LegislacaoPaginaInteira);
            var texto2 = await EsperarTextoDaPagina(2);
            var selecionou = texto2 && (await SelecionarNoLeitor(2, "O afastamento frontal", 2, "3,00 m.")).GetBoolean();
            var habilitou = await EsperarAteAsync(() => Task.FromResult(f.Habilitado(ComandosApp.LegislacaoCopiar) && f.Habilitado(ComandosApp.LegislacaoCopiarCitacao)), 3000);
            await j.ExecutarComandoAsync(ComandosApp.LegislacaoCopiar);
            var copiou = AreaTransferencia.Copiados.LastOrDefault();
            await j.ExecutarComandoAsync(ComandosApp.LegislacaoCopiarCitacao);
            var citou = AreaTransferencia.Copiados.LastOrDefault();
            var antes = AreaTransferencia.Copiados.Count;
            await TeclaLeitor("C", "KeyC", 67, 2 | 8); // Ctrl+Shift+C dentro do PDF
            await EsperarAteAsync(() => Task.FromResult(AreaTransferencia.Copiados.Count > antes), 3000);
            var atalho = AreaTransferencia.Copiados.Count > antes ? AreaTransferencia.Copiados[^1] : null;
            // A seleção mudou com a tecla? Não: Ctrl+Shift+C não mexe na seleção. Agora, da página 2 à 3.
            var texto3 = await EsperarTextoDaPagina(3);
            var duas = texto3 && (await SelecionarNoLeitor(2, "Art. 3º", 3, "ANEXO I")).GetBoolean();
            // A troca de seleção passa por "sem seleção" (removeAllRanges): espera a faixa voltar a habilitar antes de citar.
            await Esperar(300);
            await EsperarAteAsync(() => Task.FromResult(f.Habilitado(ComandosApp.LegislacaoCopiarCitacao)), 3000);
            p["selecao_duas_paginas"] = duas;
            await j.ExecutarComandoAsync(ComandosApp.LegislacaoCopiarCitacao);
            var citouDuas = AreaTransferencia.Copiados.LastOrDefault();
            await JsLeitor("document.getSelection().removeAllRanges(), true");
            p["copiados"] = new JsonArray(new[] { copiou, citou, atalho, citouDuas }.Select(c => (JsonNode?)c).ToArray());
            const string Citacao = "“O afastamento frontal mínimo é de 3,00 m.” (Lei nº 9.999/2099 (fictícia), página 2)";
            p["ok"] = semSelecaoOk && selecionou && habilitou && copiou == Trecho && citou == Citacao && atalho == Citacao
                && duas && citouDuas is not null && citouDuas.EndsWith("páginas 2–3)", StringComparison.Ordinal) && citouDuas.StartsWith("“Art. 3º", StringComparison.Ordinal);
        });

        await Passo("48_legislacao_seguranca", async p =>
        {
            await GarantirLegislacaoAsync(60, p);
            var script = Leg(@"OUTRAS\COM-SCRIPT - FICTICIA.pdf");
            perguntas.ListasParaAbrir.Enqueue([script]);
            var resumo = await j.AnexarLegislacaoAsync();
            p["resumo"] = resumo;
            await j.MudarModuloAsync(Modulo.Legislacao);
            var id = IdDe("COM-SCRIPT - FICTICIA");
            var bloqueadasAntes = j.RequisicoesBloqueadasLegislacao;
            var cspAntes = j.ViolacoesCspLegislacao;
            var abriu = await j.AbrirLeiAsync(id);
            await Esperar(1000); // o OpenAction do PDF teria rodado aqui
            var semNada = j.RequisicoesBloqueadasLegislacao == bloqueadasAntes && j.ViolacoesCspLegislacao == cspAntes;
            // Clique por CDP no link /URI: nada navega, nenhuma janela nova, nada é aberto fora do app.
            var aberturas = AberturaExterna.Registradas.Count;
            var desenhou = await EsperarAteAsync(async () => (await JsLeitor("document.querySelectorAll('.annotationLayer a').length")).GetInt32() > 0, 10000);
            var ponto = await JsLeitor("(() => { const a = document.querySelector('.annotationLayer a'); a.scrollIntoView({block:'center'}); const r = a.getBoundingClientRect(); return { x: r.left + r.width / 2, y: r.top + r.height / 2 }; })()");
            double x = ponto.GetProperty("x").GetDouble(), y = ponto.GetProperty("y").GetDouble();
            await j.LeitorPdf!.CdpAsync("Input.dispatchMouseEvent", new { type = "mousePressed", x, y, button = "left", buttons = 1, clickCount = 1 });
            await j.LeitorPdf!.CdpAsync("Input.dispatchMouseEvent", new { type = "mouseReleased", x, y, button = "left", buttons = 0, clickCount = 1 });
            await Esperar(1000);
            var linkOk = desenhou && j.LeitorPdf.Core.Source == LeitorPdfJs.Pagina && AberturaExterna.Registradas.Count == aberturas
                && j.RequisicoesBloqueadasLegislacao == bloqueadasAntes;
            // Navegação de nível superior para outra URL do host: cancelada (1 bloqueio), o leitor continua.
            await JsLeitor("location.href = 'https://leg.pmvni.invalid/pdfjs/build/pdf.min.mjs', true");
            await EsperarAteAsync(() => Task.FromResult(j.RequisicoesBloqueadasLegislacao > bloqueadasAntes), 3000);
            var navegacaoOk = j.RequisicoesBloqueadasLegislacao == bloqueadasAntes + 1 && (await JsLeitor("location.href")).GetString() == LeitorPdfJs.Pagina
                && j.LeitorPdf.Core.Source == LeitorPdfJs.Pagina && (await j.ProcurarNaLeiAsync("script", 0)) == "1 de 1";
            await j.ProcurarNaLeiAsync("", 0);
            var catalogo = (await JsLeitor("fetch('https://leg.pmvni.invalid/catalogo.json').then(r => r.status)")).GetInt32();
            // Excluir o anexo com o leitor aberto: o leitor fecha (aba Leis, nada aberto) e a URL do PDF dele passa a 403.
            var urlPdf = j.LeitorPdf.UrlAberta;
            perguntas.RespostaPorTitulo["Excluir “COM-SCRIPT - FICTICIA”?"] = true;
            var excluiu = await j.ExcluirAnexoAsync(id);
            perguntas.RespostaPorTitulo.Remove("Excluir “COM-SCRIPT - FICTICIA”?");
            var fechou = await EsperarAteAsync(() => Task.FromResult(j.LeiAbertaNoLeitor is null && j.LeitorPdf.UrlAberta is null), 5000);
            var pdf = urlPdf is null ? 0 : (await JsLeitor($"fetch({JsonSerializer.Serialize(urlPdf)}).then(r => r.status)")).GetInt32();
            p["seguranca"] = new JsonObject
            {
                ["abriu"] = abriu, ["script_nao_rodou"] = semNada, ["link"] = linkOk, ["navegacao"] = navegacaoOk, ["catalogo"] = catalogo,
                ["excluiu"] = excluiu, ["fechou"] = fechou, ["aba"] = j.AbaDoPainelLegislacao, ["pdf_depois"] = pdf,
                ["bloqueadas"] = j.RequisicoesBloqueadasLegislacao, ["csp"] = j.ViolacoesCspLegislacao,
            };
            p["ok"] = resumo == "1 PDF anexado." && abriu && semNada && linkOk && navegacaoOk && catalogo == 403 && excluiu && fechou
                && j.AbaDoPainelLegislacao == "Leis" && pdf == 403 && j.ViolacoesCspLegislacao == 0 && j.LinhasLegislacaoAjustes.Count == 4
                && OriginaisLegIntactos(p);
        });

        // ---------- Tarefa 14: passo 64, o fluxo completo em sequência única ----------
        // Relatório do processo (importado na pasta da etapa) → editar, situação, excluir e desfazer → salvar, fechar, reabrir → exportar → pesquisar →
        // tema → Recentes → Comparar → Novo despacho › Correção → Ajustes › Módulos › Legislação → leitor (pesquisa em todas, citação) → excluir a lei; por
        // fim nenhuma chave em tests\saida, nada gravado fora de tests\saida e só os programas permitidos iniciados.
        await Passo("64_fluxo_completo", async p =>
        {
            var conf = new JsonObject();
            bool Conf(string nome, bool valor) { conf[nome] = valor; return valor; }
            await j.FecharSessaoAsync();
            var fluxoPasta = Path.Combine(pasta, "fluxo");
            if (Directory.Exists(fluxoPasta)) ApagarArvore(fluxoPasta);
            var fluxoProcessos = Path.Combine(fluxoPasta, "processos");
            CopiarArvore(Path.Combine(corpus, "processos"), fluxoProcessos);
            var fluxoLeg = Path.Combine(fluxoPasta, "legislacao");
            CopiarArvore(Path.Combine(corpus, "legislacao"), fluxoLeg);
            await PrepararAgentesAsync();
            j.DefinirPastaProcessos(fluxoProcessos);
            Environment.SetEnvironmentVariable("PMVNI_KIT_RAIZ", null);
            j.DefinirPastaKit(kitReal);
            j.Hoje = () => new DateOnly(2099, 3, 10);
            j.Conversor = conversorReal;
            perguntas.Confirmar = true;
            var proc = Directory.GetDirectories(Path.Combine(fluxoProcessos, "2099"), "0001 - 2099 - *").Single();

            // (1) O relatório do processo, na pasta da etapa (DESPACHO NN - AAAA-MM-DD, regra do kit): importado de um dados.json fictício e aberto.
            await SemRelatorioAbertoAsync();
            await j.MudarModuloAsync(Modulo.Relatorios);
            var etapaDoFluxo = Directory.CreateDirectory(Path.Combine(proc, "DESPACHO 01 - 2099-03-10")).FullName;
            var importadoFluxo = Path.Combine(etapaDoFluxo, "RELATORIO_0001_2099_fluxo.rpmvni");
            if (!await j.ImportarParaAsync(Path.Combine(corpus, "agentes", "relatorio_dados_0001.json"), importadoFluxo))
                throw new InvalidOperationException("o relatório do fluxo não foi importado: " + j.InfoMensagem.Message);
            var sessao = j.Sessao ?? throw new InvalidOperationException("o relatório importado não abriu: " + j.InfoMensagemAtual.Message);
            var pmvrelFluxo = sessao.Caminho;
            p["pmvrel"] = Path.GetFileName(pmvrelFluxo);
            Conf("importado_e_aberto", NaEtapa(pmvrelFluxo, proc) && j.FolhasVisiveis && sessao.Revisao.Projeto.Itens.Count == 3);
            var idsFluxo = sessao.Revisao.Projeto.Incluidos.Select(i => i.Id).ToList();

            // (2) Editar o texto no A4 (Enter), mudar a situação com justificativa, excluir um item e desfazer.
            const string TextoFluxo = "Verificação refeita no fluxo completo do roteiro.";
            const string JustificativaFluxo = "Conferido na planta pelo fluxo completo do roteiro.";
            string? VerificacaoFluxo() => DadosEfetivos.TextoEfetivo(sessao.Revisao.Projeto, sessao.Revisao.Projeto.Item(idsFluxo[0])!, "verificacao");
            var abriuA4 = await DigitarAsync(idsFluxo[0], TextoFluxo);
            await j.ValidarNaJanelaAsync("verificacao");
            var gravouTexto = abriuA4 && await EsperarAteAsync(() => Task.FromResult(VerificacaoFluxo() == TextoFluxo), 5000);
            var fechouEdicao = gravouTexto && await EsperarAteAsync(async () => !await EditandoAsync(), 3000);
            p["edicao_a4"] = new JsonObject { ["abriu"] = abriuA4, ["texto"] = VerificacaoFluxo(), ["fechou"] = fechouEdicao };
            var editou = fechouEdicao;
            Conf("editou_no_a4", editou);
            await j.AplicarAsync(new DefinirSituacao(idsFluxo[1], "ATENDE"));
            await j.AplicarAsync(new DefinirJustificativa(idsFluxo[1], JustificativaFluxo));
            var item2 = sessao.Revisao.Projeto.Item(idsFluxo[1])!;
            Conf("situacao_com_justificativa", item2.Situacao.Revisada == "ATENDE" && item2.Situacao.Justificativa == JustificativaFluxo && j.Aberto!.Preparado.ErrosFinais.Count == 0);
            await j.SelecionarAsync(idsFluxo[2]);
            await j.ExecutarComandoAsync(ComandosApp.InicioExcluirRestaurar);
            var excluiuItem = sessao.Revisao.Projeto.Item(idsFluxo[2])!.Incluido == false;
            await j.ExecutarComandoAsync(ComandosApp.EditarDesfazer);
            Conf("excluir_e_desfazer", excluiuItem && sessao.Revisao.Projeto.Item(idsFluxo[2])!.Incluido);

            // (3) Salvar, fechar e reabrir: o mesmo estado e o mesmo histórico.
            await j.ExecutarComandoAsync(ComandosApp.ArquivoSalvar);
            var salvou = await EsperarAteAsync(() => Task.FromResult(sessao.Estado == EstadoGravacao.Salvo), 10000);
            var historicoAntes = sessao.Revisao.HistoricoCompleto.Count;
            var reabriu = await j.FecharSessaoAsync() && await j.AbrirPacoteAsync(pmvrelFluxo);
            sessao = j.Sessao ?? throw new InvalidOperationException("não reabriu: " + j.InfoMensagem.Message);
            var pj = sessao.Revisao.Projeto;
            var mesmoEstado = reabriu && VerificacaoFluxo() == TextoFluxo && pj.Item(idsFluxo[1])!.Situacao.Revisada == "ATENDE"
                && pj.Item(idsFluxo[1])!.Situacao.Justificativa == JustificativaFluxo && pj.Item(idsFluxo[2])!.Incluido && sessao.Revisao.HistoricoCompleto.Count == historicoAntes;
            p["registros_no_historico"] = historicoAntes;
            Conf("salvar_fechar_reabrir", salvou && mesmoEstado);

            // (4) Exportar o PDF: páginas = folhas; o recibo leva o sha do pacote gravado.
            var pdfFluxo = Path.Combine(fluxoPasta, "fluxo-completo.pdf");
            var (okPdf, xPdf, erroPdf, _) = await j.ExportarParaAsync(pdfFluxo);
            var paginasPdf = okPdf ? InfoPdf.Ler(await File.ReadAllBytesAsync(pdfFluxo)).Paginas : 0;
            var shaRecibo = xPdf is null ? null : JsonNode.Parse(await File.ReadAllTextAsync(xPdf.CaminhoRecibo))?["sha256_pacote"]?.GetValue<string>();
            p["exportar"] = new JsonObject { ["paginas"] = paginasPdf, ["folhas"] = j.Aberto?.Composicao.Folhas, ["erro"] = erroPdf };
            Conf("exportou_pdf", okPdf && paginasPdf == j.Aberto!.Composicao.Folhas && string.Equals(shaRecibo, ShaDe(pmvrelFluxo), StringComparison.OrdinalIgnoreCase));

            // (5) Pesquisar no relatório, (6) trocar o tema e voltar, (7) Recentes com o pacote no topo, (8) Comparar com as 2 alterações restantes.
            await j.DigitarPesquisaAsync("fluxo completo");
            p["pesquisa"] = j.TextoResultadoPesquisa;
            Conf("pesquisa", j.PesquisaTotal >= 1 && j.TextoResultadoPesquisa == $"1 de {j.PesquisaTotal}" && j.PesquisaRef == idsFluxo[0]);
            await j.DigitarPesquisaAsync("");
            await j.ExecutarComandoAsync(ComandosApp.ExibirTemaEscuro);
            await Esperar(600);
            var ficouEscuro = j.TemaAtual == ElementTheme.Dark;
            await j.ExecutarComandoAsync(ComandosApp.ExibirTemaSistema);
            await Esperar(400);
            Conf("tema", ficouEscuro && j.TemaDosAjustes == "sistema");
            var faixaArquivo = j.FaixaAtual;
            faixaArquivo.EscolherAba("Arquivo");
            await Esperar(250);
            p["itens_dos_recentes"] = faixaArquivo.AtualizarMenuDinamico(ComandosApp.ArquivoRecentes).Count;
            Conf("relatorio_recente_no_topo", Mesmo(j.RecentesNosAjustes.FirstOrDefault(), pmvrelFluxo));
            await j.ExecutarComandoAsync(ComandosApp.RevisaoComparar);
            var comparado = perguntas.Informados.LastOrDefault();
            var diferencas = Comparacao.Diferencas(sessao.Revisao.Projeto, sessao.Revisao.HistoricoCompleto);
            p["comparar"] = comparado.Texto?.Split('\n')[0];
            Conf("comparar_duas_alteracoes", comparado.Titulo == "Comparar com o original" && diferencas.Count == 2
                && comparado.Texto?.StartsWith("2 itens alterados", StringComparison.Ordinal) == true);

            // (9) Novo despacho › Correção pela faixa de Relatórios: processo e relatório pré-escolhidos, etapa nova, exigências = itens ≠ ATENDE agora.
            var esperadas = sessao.Revisao.Projeto.Incluidos.Select((it, k) => (it, n: k + 1))
                .Where(t => (t.it.Situacao.Revisada ?? t.it.Situacao.Original!.GetValue<string>()) != "ATENDE")
                .Select(t => "ITEM " + t.n.ToString("D2", CultureInfo.InvariantCulture)).ToArray();
            await j.MudarModuloAsync(Modulo.Relatorios);
            j.FaixaAtual.EscolherAba("Página Inicial");
            await Esperar(250);
            await j.ExecutarComandoAsync(ComandosApp.DespachosNovoCorrecao);
            await j.AguardarNovoDespachoAsync();
            var desp = j.DespachoEmEdicao ?? throw new InvalidOperationException("a página Novo despacho não abriu: " + j.InfoMensagemAtual.Message);
            var exigencias = desp.Rascunho?.Pendencias.Select(x => "ITEM " + x.Numero.ToString("D2", CultureInfo.InvariantCulture)).ToArray() ?? [];
            p["exigencias"] = new JsonArray(exigencias.Select(x => (JsonNode)x).ToArray());
            p["etapa"] = desp.Etapa?.Nome;
            // O relatório já está na pasta DESPACHO NN da etapa (regra do kit, 2026-11-16): o despacho reaproveita essa pasta.
            Conf("origem_pre_escolhida", desp.Processo?.Numero == 1 && Mesmo(desp.CaminhoPacote, pmvrelFluxo) && desp.Etapa is { } etapaFluxo
                && Mesmo(etapaFluxo.Pasta, Path.GetDirectoryName(pmvrelFluxo)!));
            Conf("exigencias_do_estado_atual", exigencias.SequenceEqual(esperadas) && esperadas.SequenceEqual(["ITEM 03"]));
            await j.GerarEConferirAsync();
            Conf("paginas_para_conferir", desp.Preparacao is { Pdf: not null, Erros.Count: 0 } && j.NovoDespacho.CaixasDasPaginas.Count == desp.Preparacao.Paginas);
            var marcouTodas = await MarcarTodasAsync();
            var entrega = await j.GravarDespachoAsync() ?? throw new InvalidOperationException("não gravou o despacho: " + j.InfoMensagemAtual.Message);
            var reciboDesp = ReciboDespacho.Ler(entrega.Recibo);
            p["despacho"] = new JsonArray(Directory.GetFiles(entrega.Pasta).Select(f => (JsonNode)Path.GetFileName(f)).ToArray());
            Conf("despacho_gravado", marcouTodas && File.Exists(entrega.Docx) && entrega.Pdf is not null && File.Exists(entrega.Pdf) && File.Exists(entrega.Recibo)
                && Directory.GetFiles(entrega.Pasta, "Despacho_*").Length == 3 && Mesmo(Path.GetDirectoryName(entrega.Pasta), proc)
                && string.Equals(reciboDesp["relatorio"]?["sha256_pacote"]?.GetValue<string>(), ShaDe(pmvrelFluxo), StringComparison.OrdinalIgnoreCase));
            var escolhidoFluxo = j.DespachoEscolhido?.Despacho;
            Conf("despachos_lista_correcao", j.PaginaDespachosVisivel && escolhidoFluxo is { Tipo: TipoDespacho.Correcao } && Mesmo(escolhidoFluxo.Pasta, entrega.Pasta));

            // (10) Ajustes › Módulos › Legislação com a pasta vazia: anexar a lei fictícia, uma linha, o título.
            await j.ReindexacaoLegislacao;
            await j.MudarModuloAsync(Modulo.Ajustes);
            foreach (var l in j.LinhasLegislacaoAjustes.ToList()) await j.ExcluirAnexoAsync(l.Id);
            Conf("legislacao_vazia", j.LinhasLegislacaoAjustes.Count == 0 && CopiasLeg().Count == 0);
            var leiFluxo = Path.Combine(fluxoLeg, "MUNICIPAL", "LEI 9.999-2099 - FICTICIA.pdf");
            var fotoLeiFluxo = FotoLeg(fluxoLeg);
            perguntas.ListasParaAbrir.Enqueue([leiFluxo]);
            var resumoLeg = await j.AnexarLegislacaoAsync();
            p["anexar"] = resumoLeg;
            Conf("uma_linha", resumoLeg == "1 PDF anexado." && j.LinhasLegislacaoAjustes.Count == 1);
            var idLeiFluxo = j.LinhasLegislacaoAjustes.Single().Id;
            Conf("titulo", await j.RenomearAnexoAsync(idLeiFluxo, TituloLei) is null && j.LinhasLegislacaoAjustes.Single().Titulo == TituloLei);

            // (11) Legislação: pesquisar em todas as leis, abrir o resultado da p. 2, selecionar e Copiar citação.
            await j.MudarModuloAsync(Modulo.Legislacao);
            await EsperarAteAsync(() => Task.FromResult(j.LeitorPdf is not null), 30000);
            await j.ExecutarComandoAsync(ComandosApp.LegislacaoEscopoTodas);
            await j.DigitarPesquisaAsync("afastamento frontal");
            var paginasAchadas = j.ResultadosDaPesquisa.Select(r => r.Pagina).ToList();
            p["pesquisa_em_todas"] = j.CabecalhoResultados + " (p. " + string.Join(", ", paginasAchadas) + ")";
            Conf("pesquisa_em_todas", j.CabecalhoResultados == "2 resultados em 1 lei" && paginasAchadas.SequenceEqual([1, 2]));
            var resultado2 = j.ResultadosDaPesquisa.Single(r => r.Pagina == 2);
            var abriuResultado = await j.AbrirResultadoAsync(resultado2, "afastamento frontal");
            await EsperarPagina(2);
            p["contador"] = j.TextoResultadoPesquisa;
            Conf("abriu_o_da_pagina_2", abriuResultado && j.TextoResultadoPesquisa == "2 de 2" && j.RodapeLegislacao.StartsWith("Página 2 de ", StringComparison.Ordinal));
            await j.DigitarPesquisaAsync("");
            // Desde 2026-11-26 o resultado abre na leitura padronizada; a citação sai da seleção no PDF original.
            j.MostrarPdfOriginalDaLei();
            await Esperar(300);
            await j.ExecutarComandoAsync(ComandosApp.LegislacaoPaginaInteira);
            var temTexto = await EsperarTextoDaPagina(2);
            // O PDF.js pode refazer a camada de texto da página depois de "Página inteira" (a escala nova chega depois do texto antigo): a seleção
            // feita nesse meio some. Seleciona de novo (até 3 vezes) até a faixa habilitar Copiar citação.
            var selecionou = false;
            var habilitouCitar = false;
            var tentativasSelecao = 0;
            while (temTexto && !habilitouCitar && tentativasSelecao < 3)
            {
                tentativasSelecao++;
                selecionou = (await SelecionarNoLeitor(2, "O afastamento frontal", 2, "3,00 m.")).GetBoolean();
                habilitouCitar = selecionou && await EsperarAteAsync(() => Task.FromResult(j.FaixaAtual.Habilitado(ComandosApp.LegislacaoCopiarCitacao)), 3000);
            }
            p["tentativas_de_selecao"] = tentativasSelecao;
            await j.ExecutarComandoAsync(ComandosApp.LegislacaoCopiarCitacao);
            var citacao = AreaTransferencia.Copiados.LastOrDefault();
            p["citacao"] = citacao;
            p["citacao_diagnostico"] = new JsonObject { ["tem_texto"] = temTexto, ["selecionou"] = selecionou, ["copiar_citacao_habilitado"] = habilitouCitar, ["estado"] = j.EstadoDosComandosLegislacao };
            Conf("copiar_citacao", selecionou && citacao == "“O afastamento frontal mínimo é de 3,00 m.” (Lei nº 9.999/2099 (fictícia), página 2)");
            await JsLeitor("document.getSelection().removeAllRanges(), true");

            // (12) Ajustes › Módulos › Legislação › Excluir (confirmado): nenhuma linha, a cópia e o índice apagados, o original igual (sha, tamanho, data, atributos).
            var copiaLei = CopiaLeg(leiFluxo);
            var indiceLei = IndiceLeg(leiFluxo);
            var existiam = File.Exists(copiaLei) && File.Exists(indiceLei);
            await j.MudarModuloAsync(Modulo.Ajustes);
            var excluiuLei = await j.ExcluirAnexoAsync(idLeiFluxo);
            var fotoLeiDepois = FotoLeg(fluxoLeg);
            Conf("excluir_lei", existiam && excluiuLei && j.LinhasLegislacaoAjustes.Count == 0 && !File.Exists(copiaLei) && !File.Exists(indiceLei)
                && fotoLeiDepois.Count == fotoLeiFluxo.Count && fotoLeiFluxo.All(kv => fotoLeiDepois.TryGetValue(kv.Key, out var v) && v == kv.Value));

            // (13) Por fim: nenhuma chave, nada gravado fora de tests\saida, só os programas permitidos iniciados.
            var saidaTestes = Path.GetFullPath(Path.Combine(pasta, ".."));
            var trechosChaves = chavesDoRoteiro.SelectMany(TrechosDaChave).ToList();
            var varreduraFluxo = VarrerChave([saidaTestes], trechosChaves, ignorar: a => a.EndsWith(".dpapi", StringComparison.OrdinalIgnoreCase));
            p["chaves_procuradas"] = chavesDoRoteiro.Count;
            p["arquivos_varridos"] = varreduraFluxo.Lidos;
            p["arquivos_trancados_pulados"] = varreduraFluxo.Ilegiveis;
            p["chave_em_arquivos"] = varreduraFluxo.Achados.Count;
            // Passos independentes: basta haver uma chave para procurar (a herdada existe sempre; os passos 50 e 53 somam as deles).
            Conf("nenhuma_chave_em_tests_saida", varreduraFluxo.Achados.Count == 0 && varreduraFluxo.Lidos > 0 && chavesDoRoteiro.Count >= 1);
            var raizRepo = Path.GetFullPath(Path.Combine(saidaTestes, "..", ".."));
            var fora = EscritasFora(raizRepo, inicioDoRoteiro,
                [Path.Combine(saidaTestes, "roteiro"), Path.Combine(saidaTestes, "dados-app"), Path.Combine(saidaTestes, "agente-falso")]);
            p["gravados_fora_de_tests_saida"] = new JsonArray(fora.Take(10).Select(f => (JsonNode)f).ToArray());
            Conf("nada_gravado_fora_de_tests_saida", fora.Count == 0);
            string[] iniciadosAgora;
            lock (programasIniciados) iniciadosAgora = programasIniciados.ToArray();
            // Só o agente falso e o soffice permitido partiram (o despacho deste passo converte com o LibreOffice: ele aparece na lista).
            Conf("so_programas_permitidos_iniciados", ExecucaoProcesso.SomenteExecutaveisEm == pastaDoAgenteFalso
                && iniciadosAgora.All(c => TravaDeProgramas.Permitido(c, programasPermitidos))
                && (sofficeDoRoteiro is null || iniciadosAgora.Any(c => string.Equals(c, sofficeDoRoteiro, StringComparison.OrdinalIgnoreCase))));
            p["conferencias"] = conf;
            try { await CapturarXamlAsync(j.ElementoRaiz, Path.Combine(pasta, "64-fluxo-completo.png")); } catch (Exception e) { p["captura"] = e.Message; }
            p["ok"] = conf.All(kv => kv.Value!.GetValue<bool>());
        });

        // ---------- Rodada "Interface e configurações" (auditoria da interface): passos 65 a 69 ----------

        await Passo("65_trilho_icones_e_selecao", async p =>
        {
            var trilho = j.TrilhoAtual;
            var linhas = new JsonArray();
            var tudoOk = true;
            foreach (var m in Faixas.Disponiveis)
            {
                // Ctrl+1 … Ctrl+5 (o mesmo comando dos aceleradores da janela e da tecla repassada pela página).
                await j.ExecutarComandoAsync(Modulos.Comando(m));
                await EsperarAteAsync(() => Task.FromResult(j.ModuloAtual == m), 5000);
                await j.AguardarLeiturasAsync();
                var iconeOk = trilho.IconeCarregado(m);
                var soOAtivo = Faixas.Disponiveis.All(o => trilho.FundoVisivel(o) == (o == m) && (trilho.EstadoAcessivel(o) == "Selecionado") == (o == m));
                var ok = j.ModuloAtual == m && trilho.Ativo == m && iconeOk && soOAtivo;
                tudoOk &= ok;
                linhas.Add(new JsonObject { ["modulo"] = m.ToString(), ["atalho"] = "Ctrl+" + Modulos.Numero(m), ["icone_colorido"] = iconeOk, ["so_o_ativo_tem_fundo"] = soOAtivo, ["ok"] = ok });
            }
            p["modulos"] = linhas;
            // Setas entre os módulos (uma parada de Tab para o trilho, XYFocusKeyboardNavigation).
            await j.MudarModuloAsync(Modulo.Relatorios);
            trilho.Botao(Modulo.Relatorios)!.Focus(FocusState.Keyboard);
            await Esperar(150);
            var moveu = FocusManager.TryMoveFocus(FocusNavigationDirection.Down, new FindNextElementOptions { SearchRoot = j.ElementoRaiz.XamlRoot!.Content });
            await Esperar(150);
            var focado = FocusManager.GetFocusedElement(j.ElementoRaiz.XamlRoot);
            p["seta_para_baixo_vai_a_despachos"] = moveu && ReferenceEquals(focado, trilho.Botao(Modulo.Despachos));
            // Revisão I3: Processos e Despachos têm a tela vazia completa (título, botões) e a frase segue o texto da lista vazia.
            var textoVazio = j.TextoListaVaziaProcessos.Text;
            j.TextoListaVaziaProcessos.Text = "Frase de teste do roteiro";
            var fraseSegue = j.EstadoVazioProcessos.TextoFrase == "Frase de teste do roteiro";
            j.TextoListaVaziaProcessos.Text = textoVazio;
            var telasVazias = j.EstadoVazioProcessos.TextoTitulo == "Nenhum processo" && j.EstadoVazioProcessos.TextoPrimario == "Atualizar lista"
                && j.EstadoVazioDespachos.TextoTitulo == "Criar um despacho" && j.EstadoVazioDespachos.RotulosDasAcoes.SequenceEqual(["Correção", "Aprovação", "Retirada de processos/projetos", "Devolução de processos/projetos", "Uso geral"]) && fraseSegue; // Despachos só cria (correções 2026-11-15)
            p["telas_vazias_de_processos_e_despachos"] = telasVazias;
            tudoOk &= telasVazias;
            // Captura do trilho nos dois temas (o roteiro não muda o tema guardado).
            j.DefinirTema(ElementTheme.Light);
            await Esperar(600);
            await CapturarXamlAsync(trilho, Path.Combine(pasta, "65-trilho-claro.png"));
            j.DefinirTema(ElementTheme.Dark);
            await Esperar(600);
            await CapturarXamlAsync(trilho, Path.Combine(pasta, "65-trilho-escuro.png"));
            j.DefinirTema(ElementTheme.Default);
            await Esperar(300);
            p["ok"] = tudoOk && p["seta_para_baixo_vai_a_despachos"]!.GetValue<bool>();
        });

        await Passo("66_avisos_de_layout_no_indicador", async p =>
        {
            await j.MudarModuloAsync(Modulo.Relatorios);
            var pacoteEstouro = Path.Combine(pasta, "estouro.rpmvni");
            if (!await j.AbrirPacoteAsync(pacoteEstouro)) throw new InvalidOperationException("não abriu o estouro: " + j.InfoMensagem.Message);
            await Esperar(500);
            var a = j.Aberto!;
            var plano = a.Composicao.Plano;
            var indicador = j.IndicadorLayout;
            var esperados = plano.Estouros.Count + (plano.AvisosLargura.Count > 0 ? 1 : 0) + a.Aplicacao.FolhasQueTransbordamNaLargura.Count;
            p["resumo"] = indicador.Resumo;
            p["avisos"] = new JsonArray(indicador.Avisos.Select(x => (JsonNode)$"{x.Tipo} f.{x.Folha}: {x.Texto}").ToArray());
            var contagemOk = indicador.Avisos.Count == esperados && indicador.Resumo == AvisosLayout.Resumo(indicador.Avisos) && indicador.Critico == (plano.Estouros.Count > 0);
            // "Ir à folha N" leva as folhas até lá.
            var linha = indicador.Avisos.ToList().FindIndex(x => x.Folha is not null);
            var folhaAlvo = linha >= 0 ? indicador.Avisos[linha].Folha!.Value : 0;
            if (linha >= 0) indicador.EscolherLinha(linha);
            var foi = linha >= 0 && await EsperarAteAsync(() => Task.FromResult(j.FolhaAtual == folhaAlvo), 5000);
            p["ir_a_folha"] = new JsonObject { ["folha"] = folhaAlvo, ["chegou"] = foi };
            // A área das folhas não muda de altura com os avisos no indicador; em "Faixas no topo" (Ajustes › Geral › Aparência) as InfoBars voltam.
            var alturaIndicador = j.AlturaDasFolhas;
            var pag = j.AjustesPagina;
            pag.CaixaAvisosLayout.SelectedIndex = AvisosLayout.Modos.ToList().IndexOf("faixas");
            await Esperar(500);
            var faixasAbertas = j.InfoEstouro.IsOpen == (plano.Estouros.Count > 0) && !indicador.Visivel;
            var alturaFaixas = j.AlturaDasFolhas;
            var guardadoFaixas = JsonNode.Parse(File.ReadAllText(Path.Combine(PastaDados.Raiz, Ajustes.NomeArquivo)))?["avisos_layout"]?.GetValue<string>();
            pag.CaixaAvisosLayout.SelectedIndex = AvisosLayout.Modos.ToList().IndexOf("indicador");
            await Esperar(500);
            var alturaDeVolta = j.AlturaDasFolhas;
            p["alturas"] = new JsonObject { ["indicador"] = alturaIndicador, ["faixas"] = alturaFaixas, ["de_volta"] = alturaDeVolta };
            var alturaOk = Math.Abs(alturaDeVolta - alturaIndicador) < 0.5 && (esperados == 0 || alturaFaixas < alturaIndicador);
            // Área de avisos (M7): no máximo 2 à vista, o resto em "+n"; informativos fecham sozinhos (encurtado aqui para 1 s).
            var area = j.AreaAvisosRelatorios;
            j.InfoMensagem.Severity = Microsoft.UI.Xaml.Controls.InfoBarSeverity.Warning;
            j.InfoMensagem.Title = "Roteiro";
            j.InfoMensagem.Message = "aviso 1";
            j.InfoMensagem.IsOpen = true;
            j.InfoBloqueio.IsOpen = true;
            j.InfoSomenteLeitura.IsOpen = true;
            await Esperar(300);
            var recolhidas = area.Recolhidas.Count;
            var mais = area.TextoMais;
            var maisOk = area.Abertas.Count >= 3 && recolhidas == area.Abertas.Count - AreaDeAvisos.MaxVisiveis && mais.StartsWith('+');
            j.InfoBloqueio.IsOpen = false;
            j.InfoSomenteLeitura.IsOpen = false;
            AreaDeAvisos.FecharSozinho = true;
            AreaDeAvisos.TempoParaFechar = TimeSpan.FromSeconds(1);
            try
            {
                j.InfoMensagem.IsOpen = false;
                j.InfoMensagem.Severity = Microsoft.UI.Xaml.Controls.InfoBarSeverity.Informational;
                j.InfoMensagem.Message = "informativo do roteiro";
                j.InfoMensagem.IsOpen = true;
                var fechouSozinho = await EsperarAteAsync(() => Task.FromResult(!j.InfoMensagem.IsOpen), 4000);
                p["informativo_fecha_sozinho"] = fechouSozinho;
            }
            finally
            {
                AreaDeAvisos.FecharSozinho = false;
                AreaDeAvisos.TempoParaFechar = TimeSpan.FromSeconds(8);
            }
            p["area_de_avisos"] = new JsonObject { ["recolhidas"] = recolhidas, ["texto_mais"] = mais };
            await CapturarXamlAsync(j.ElementoRaiz, Path.Combine(pasta, "66-indicador-de-layout.png"));
            p["ok"] = contagemOk && foi && faixasAbertas && guardadoFaixas == "faixas" && alturaOk && maisOk && p["informativo_fecha_sozinho"]!.GetValue<bool>()
                && !j.ExportarHabilitado && j.DicaExportar.StartsWith("A exportação está bloqueada", StringComparison.Ordinal);
            await j.FecharSessaoAsync();
        });

        await Passo("67_ajustes_categorias", async p =>
        {
            await j.MudarModuloAsync(Modulo.Ajustes);
            var pag = j.AjustesPagina;
            var ajustesJson = Path.Combine(PastaDados.Raiz, Ajustes.NomeArquivo);
            JsonNode? Guardado(string chave) => JsonNode.Parse(File.ReadAllText(ajustesJson))?[chave];
            var menuOk = pag.TitulosDoMenu.SequenceEqual(CategoriasAjustes.Menu.Select(c => c.Titulo));
            p["menu"] = new JsonArray(pag.TitulosDoMenu.Select(t => (JsonNode)t).ToArray());
            var categoriasOk = true;
            foreach (var c in CategoriasAjustes.Menu)
            {
                pag.MostrarCategoria(c.Tag);
                await Esperar(250);
                categoriasOk &= pag.CategoriaAtual == c.Tag;
                await CapturarXamlAsync(j.ElementoRaiz, Path.Combine(pasta, $"67-ajustes-{c.Tag}.png"));
            }
            // Cada opção nova, escolhida na tela como o usuário, vai para ajustes.json e vale ao reabrir (Ajustes.Carregar).
            var recentesAntes = j.RecentesNosAjustes;
            var leisAntes = j.LinhasLegislacaoAjustes.Count;
            var modoAgente = j.AjustesAtuais.Agentes[Provedor.ChatGpt].Modo;
            static void Escolher(Microsoft.UI.Xaml.Controls.ComboBox c, object valor) =>
                c.SelectedItem = c.Items.OfType<Microsoft.UI.Xaml.Controls.ComboBoxItem>().First(i => Equals(i.Tag, valor));
            // Revisão m9: se o passo falhar no meio, os ajustes voltam ao padrão mesmo assim (confirmações ligadas para os passos seguintes).
            var restaurado = false;
            try
            {
            Escolher(pag.CaixaAbrirEm, "Processos");
            Escolher(pag.CaixaRecentes, 20);
            Escolher(pag.CaixaRotulosFaixa, "icones");
            var soIcones = j.FaixaAtual.Compacta;
            Escolher(pag.CaixaRotulosFaixa, "sempre");
            var sempreRotulos = !j.FaixaAtual.Compacta;
            Escolher(pag.CaixaZoomInicial, "pagina");
            Escolher(pag.CaixaRecuperacao, 90);
            Escolher(pag.CaixaOrdemProcessos, "requerente");
            Escolher(pag.CaixaAgruparDespachos, "processo");
            Escolher(pag.CaixaOrdemDespachos, "antigos");
            Escolher(pag.CaixaEscopo, "todas");
            pag.AlternarJanela.IsOn = true;
            pag.AlternarPaineis.IsOn = true;
            pag.AlternarAbrirPdf.IsOn = true;
            pag.AlternarConfirmarCancelar.IsOn = false;
            pag.AlternarConfirmarFechar.IsOn = false;
            pag.MostrarCategoria(CategoriasAjustes.Ia);
            await Esperar(200);
            pag.CaixaPedidoPadrao.Focus(FocusState.Keyboard);
            pag.CaixaPedidoPadrao.Text = "Pedido padrão do roteiro";
            p["pedido_logo_apos"] = j.AjustesAtuais.PedidoPadrao;
            pag.BotaoVerAtalhos.Focus(FocusState.Keyboard);
            pag.CartaoChatGpt.BotaoTestar.Focus(FocusState.Keyboard);
            await Esperar(300);
            p["pedido_na_caixa"] = pag.CaixaPedidoPadrao.Text;
            p["pedido_nos_ajustes"] = j.AjustesAtuais.PedidoPadrao;
            p["caixa_carregada"] = pag.CaixaPedidoPadrao.IsLoaded;
            var esperado = new Dictionary<string, string>
            {
                ["abrir_em"] = "Processos", ["recentes_max"] = "20", ["faixa_rotulos"] = "sempre", ["zoom_inicial"] = "pagina", ["recuperacao_dias"] = "90",
                ["processos_ordem"] = "requerente", ["despachos_agrupar"] = "processo", ["despachos_ordem"] = "antigos", ["legislacao_escopo"] = "todas",
                ["lembrar_janela"] = "true", ["lembrar_paineis"] = "true", ["despacho_abrir_pdf"] = "true",
                ["confirmar_cancelar"] = "false", ["confirmar_fechar"] = "false", ["pedido_padrao"] = "Pedido padrão do roteiro",
            };
            var gravadas = new JsonObject();
            var gravadasOk = true;
            foreach (var (chave, valor) in esperado)
            {
                var g = Guardado(chave);
                var texto = g is JsonValue v && v.TryGetValue<bool>(out var b) ? (b ? "true" : "false") : g?.ToString();
                gravadas[chave] = texto;
                gravadasOk &= texto == valor;
            }
            p["gravadas_em_ajustes_json"] = gravadas;
            var reaberto = Ajustes.Carregar(PastaDados.Raiz);
            var reabertoOk = reaberto.AbrirEm == "Processos" && reaberto.ModuloAoAbrir() == Modulo.Processos && reaberto.RecentesMax == 20 && reaberto.ZoomInicial == "pagina"
                && reaberto.RecuperacaoDias == 90 && reaberto.ProcessosOrdem == "requerente" && reaberto.LegislacaoEscopo == "todas" && reaberto.LembrarPaineis
                && !reaberto.ConfirmarCancelar && reaberto.PedidoPadrao == "Pedido padrão do roteiro";
            // Restaurar os ajustes (com a confirmação respondida "Restaurar"): tudo ao padrão; chaves, leis e recentes ficam.
            perguntas.Confirmar = true;
            var restaurou = await j.RestaurarAjustesAsync();
            restaurado = restaurou;
            var padrao = new Ajustes();
            var a = j.AjustesAtuais;
            var restaurouOk = restaurou && a.AbrirEm == padrao.AbrirEm && a.RecentesMax == padrao.RecentesMax && a.FaixaRotulos == padrao.FaixaRotulos
                && a.ZoomInicial == padrao.ZoomInicial && a.RecuperacaoDias == padrao.RecuperacaoDias && a.LembrarJanela == padrao.LembrarJanela
                && a.ConfirmarCancelar && a.PedidoPadrao == "" && Guardado("abrir_em")?.GetValue<string>() == "ultimo";
            var preservou = j.RecentesNosAjustes.SequenceEqual(recentesAntes) && j.LinhasLegislacaoAjustes.Count == leisAntes && a.Agentes[Provedor.ChatGpt].Modo == modoAgente;
            p["restaurar"] = new JsonObject { ["restaurou"] = restaurouOk, ["preservou_recentes_leis_e_agentes"] = preservou };
            p["conferencias"] = new JsonObject
            {
                ["menu_com_8_categorias"] = menuOk, ["cada_categoria_abre"] = categoriasOk, ["so_icones"] = soIcones, ["sempre_rotulos"] = sempreRotulos,
                ["gravadas"] = gravadasOk, ["valem_ao_reabrir"] = reabertoOk,
            };
            p["ok"] = menuOk && categoriasOk && soIcones && sempreRotulos && gravadasOk && reabertoOk && restaurouOk && preservou;
            }
            finally
            {
                if (!restaurado) { perguntas.Confirmar = true; await j.RestaurarAjustesAsync(); }
                // O roteiro volta ao que os passos seguintes esperam (pasta de processos da cópia fictícia e salvamento automático em 15 s).
                j.DefinirPastaProcessos(copiaProcessos);
                j.DefinirIntervaloAutosave(15);
            }
            await j.MudarModuloAsync(Modulo.Relatorios);
        });

        await Passo("68_nomes_acessiveis_das_listas", async p =>
        {
            // Nenhum item de lista com nome igual ao do tipo ("Pmvni.App.ItemNavegacao"): o Narrador lê o que a linha mostra.
            static List<string> Nomes(Microsoft.UI.Xaml.Controls.ListViewBase lista)
            {
                var nomes = new List<string>();
                for (var i = 0; i < lista.Items.Count; i++)
                    if (lista.ContainerFromIndex(i) is Microsoft.UI.Xaml.UIElement c && FrameworkElementAutomationPeer.CreatePeerForElement(c) is { } peer)
                        nomes.Add(peer.GetName());
                return nomes;
            }
            static bool Bons(List<string> nomes) => nomes.Count > 0 && nomes.All(n => !string.IsNullOrWhiteSpace(n) && !n.StartsWith("Pmvni.", StringComparison.Ordinal));
            await j.MudarModuloAsync(Modulo.Relatorios);
            if (!await j.AbrirPacoteAsync(pacoteLongo)) throw new InvalidOperationException("não abriu o longo: " + j.InfoMensagem.Message);
            await Esperar(500);
            var secoes = Nomes(j.ListaDeSecoes);
            var itemComSituacao = j.Itens.FirstOrDefault(i => i.Situacao is not null);
            var situacaoPorExtenso = itemComSituacao is not null && itemComSituacao.NomeAcessivel.Contains(itemComSituacao.TextoSituacao, StringComparison.Ordinal);
            // Correções 2026-11-15: a situação na lista é a etiqueta do relatório (texto do kit) e é modificável: escolher outra no menu dela
            // usa o comando da faixa (DefinirSituacao, no histórico); Desfazer volta. (A justificativa não é exigida desde 28/11/2026.)
            var etiquetas = j.EtiquetasNaListaDeSecoes();
            p["etiquetas"] = new JsonArray(etiquetas.Take(4).Select(n => (JsonNode)n).ToArray());
            var etiquetasOk = etiquetas.Count > 0 && etiquetas.All(n => n.StartsWith("Situação: ", StringComparison.Ordinal))
                && itemComSituacao is not null && etiquetas.Contains(EtiquetasSituacao.NomeAcessivel(itemComSituacao.Situacao));
            var sessaoLonga = j.Sessao!;
            var alvo = sessaoLonga.Revisao.Projeto.Incluidos.First(i => i.Situacao.Revisada is null);
            var antesDaEtiqueta = alvo.Situacao.Original!.GetValue<string>();
            var novaPelaEtiqueta = Faixas.OrdemSituacoes.First(c => c != antesDaEtiqueta);
            var registrosAntes = sessaoLonga.Revisao.HistoricoCompleto.Count;
            var propriedadesAntes = j.PropriedadesVisivel;
            await j.MudarSituacaoPelaEtiquetaAsync(alvo.Id, novaPelaEtiqueta);
            var tiposEtiqueta = sessaoLonga.Revisao.HistoricoCompleto.Skip(registrosAntes).Select(r => r.Tipo).ToList();
            var mudouPelaEtiqueta = alvo.Situacao.Revisada == novaPelaEtiqueta && tiposEtiqueta.SequenceEqual(["DefinirSituacao"])
                && j.Itens.Any(i => i.Ref == alvo.Id && i.Situacao == novaPelaEtiqueta);
            await j.ExecutarComandoAsync(ComandosApp.EditarDesfazer);
            var desfeitoPelaEtiqueta = alvo.Situacao.Revisada is null;
            if (!propriedadesAntes && j.PropriedadesVisivel) await j.ExecutarComandoAsync(ComandosApp.ExibirPropriedades);
            p["etiqueta_muda_a_situacao"] = mudouPelaEtiqueta;
            p["etiqueta_desfaz"] = desfeitoPelaEtiqueta;
            etiquetasOk &= mudouPelaEtiqueta && desfeitoPelaEtiqueta;
            p["etiquetas_ok"] = etiquetasOk;
            // A lista só tem contêineres depois de ter itens e de um layout com a página à vista.
            async Task<List<string>> NomesDepoisDeLer(Microsoft.UI.Xaml.Controls.ListViewBase lista)
            {
                await j.AguardarLeiturasAsync();
                await EsperarAteAsync(() => Task.FromResult(lista.Items.Count > 0), 5000);
                lista.UpdateLayout();
                await Esperar(200);
                return Nomes(lista);
            }
            await j.MudarModuloAsync(Modulo.Processos);
            var processos = await NomesDepoisDeLer(j.ListaDeProcessos);
            p["itens_processos"] = j.ListaDeProcessos.Items.Count;
            await j.MudarModuloAsync(Modulo.Despachos);
            var despachos = await NomesDepoisDeLer(j.ListaDeDespachos);
            p["itens_despachos"] = j.ListaDeDespachos.Items.Count;
            var trilho = Faixas.Disponiveis.Select(m => AutomationProperties.GetName(j.TrilhoAtual.Botao(m)!)).ToList();
            p["secoes"] = new JsonArray(secoes.Take(6).Select(n => (JsonNode)n).ToArray());
            p["processos"] = new JsonArray(processos.Take(4).Select(n => (JsonNode)n).ToArray());
            p["despachos"] = new JsonArray(despachos.Take(4).Select(n => (JsonNode)n).ToArray());
            p["trilho"] = new JsonArray(trilho.Select(n => (JsonNode)n).ToArray());
            p["situacao_por_extenso"] = situacaoPorExtenso;
            p["ok"] = Bons(secoes) && Bons(processos) && situacaoPorExtenso && etiquetasOk /* a lista de despachos saiu da tela (correções 2026-11-15) */ && trilho.SequenceEqual(Faixas.Disponiveis.Select(Modulos.Rotulo));
            await j.MudarModuloAsync(Modulo.Relatorios);
        });

        // Correções 2026-11-15 (dicas dos botões): todo botão da faixa (primário, os das abas e os itens dos menus) e do trilho tem a dica
        // no formato do app, com título (nome e atalho) e uma descrição do que faz; "Abrir" mostra "Abrir (Ctrl+O)" e não só o atalho.
        await Passo("68b_dicas_dos_botoes", async p =>
        {
            var semDica = new JsonArray();
            var conferidos = 0;
            var abrirOk = false;
            foreach (var m in Faixas.Disponiveis)
            {
                await j.MudarModuloAsync(m);
                await j.AguardarLeiturasAsync();
                var def = Faixas.Para(m);
                var faixa = j.FaixaAtual;
                foreach (var aba in def.Abas)
                {
                    faixa.EscolherAba(aba.Nome);
                    await Esperar(80);
                    foreach (var (id, dica) in faixa.DicasVisiveis)
                    {
                        conferidos++;
                        if (m == Modulo.Relatorios && id == ComandosApp.ArquivoAbrir) abrirOk = dica?.Titulo == "Abrir (Ctrl+O)";
                        if (dica is { Titulo.Length: > 0, Descricao.Length: > 0 }) continue;
                        semDica.Add(new JsonObject { ["modulo"] = m.ToString(), ["aba"] = aba.Nome, ["id"] = id, ["dica"] = dica?.ToString() });
                    }
                }
                faixa.EscolherAba(def.Abas[def.AbaPadrao].Nome);
                var noTrilho = Dicas.De(j.TrilhoAtual.Botao(m)!);
                conferidos++;
                if (noTrilho is not { Titulo.Length: > 0, Descricao.Length: > 0 })
                    semDica.Add(new JsonObject { ["modulo"] = m.ToString(), ["aba"] = "trilho", ["id"] = Modulos.Comando(m), ["dica"] = noTrilho?.ToString() });
            }
            p["botoes_conferidos"] = conferidos;
            p["sem_dica"] = semDica;
            p["abrir_com_titulo_e_atalho"] = abrirOk;
            p["ok"] = conferidos > 0 && semDica.Count == 0 && abrirOk;
            await j.MudarModuloAsync(Modulo.Relatorios);
        });

        await Passo("69_botao_primario", async p =>
        {
            var linhas = new JsonArray();
            var tudoOk = true;
            foreach (var m in Faixas.Disponiveis)
            {
                await j.MudarModuloAsync(m);
                await j.AguardarLeiturasAsync();
                var def = Faixas.Para(m);
                var faixa = j.FaixaAtual;
                var linha = new JsonObject { ["modulo"] = m.ToString(), ["primario"] = faixa.IdPrimario, ["rotulo"] = faixa.RotuloPrimario };
                bool ok;
                if (def.Primario is not { } primario) ok = faixa.IdPrimario is null && faixa.BotaoPrimario is null;
                else
                {
                    var botao = faixa.BotaoPrimario!;
                    var tipoOk = (primario.Tipo == TipoComando.Menu) == (botao is Microsoft.UI.Xaml.Controls.DropDownButton);
                    // Desabilitado mostra o motivo na dica (Habilitar/DefinirDica guardam por id e valem para o primário).
                    var habilitadoAntes = faixa.Habilitado(primario.Id);
                    var dicaAntes = faixa.Dica(primario.Id);
                    faixa.Habilitar(primario.Id, false);
                    faixa.DefinirDica(primario.Id, "Motivo de teste do roteiro");
                    var desabilitadoOk = !botao.IsEnabled && Dicas.De(botao)?.Motivo == "Motivo de teste do roteiro";
                    faixa.Habilitar(primario.Id, habilitadoAntes);
                    faixa.DefinirDica(primario.Id, dicaAntes.Length > 0 ? dicaAntes : primario.TextoCompleto);
                    // O primário fica em todas as abas do módulo.
                    var emTodas = true;
                    foreach (var aba in def.Abas)
                    {
                        faixa.EscolherAba(aba.Nome);
                        await Esperar(80);
                        emTodas &= faixa.IdPrimario == primario.Id;
                    }
                    faixa.EscolherAba(def.Abas[def.AbaPadrao].Nome);
                    await CapturarXamlAsync(faixa, Path.Combine(pasta, $"69-primario-{m.ToString().ToLowerInvariant()}.png"));
                    linha["tipo_ok"] = tipoOk;
                    linha["desabilitado_com_motivo"] = desabilitadoOk;
                    linha["em_todas_as_abas"] = emTodas;
                    ok = faixa.IdPrimario == primario.Id && faixa.RotuloPrimario == primario.TextoCompleto && tipoOk && desabilitadoOk && emTodas
                        && botao.IsEnabled == habilitadoAntes;
                }
                linha["ok"] = ok;
                tudoOk &= ok;
                linhas.Add(linha);
            }
            p["modulos"] = linhas;
            // Revisão I1: depois de passar por Despachos (primário Novo despacho ▾), os itens Correção/Aprovação do menu da Página Inicial de
            // Processos e de Relatórios continuam recebendo Habilitar e a dica.
            var itensDaAba = new JsonArray();
            foreach (var m in new[] { Modulo.Processos, Modulo.Relatorios })
            {
                await j.MudarModuloAsync(Modulo.Despachos);
                await j.MudarModuloAsync(m);
                await j.AguardarLeiturasAsync();
                var faixa = j.FaixaAtual;
                var abaInicial = faixa.Definicao!.Abas.First(a => a.Comandos.Any(c => c.Id == ComandosApp.DespachosNovo)).Nome;
                faixa.EscolherAba(abaInicial);
                await Esperar(80);
                var item = faixa.ItemDoMenuDaAba(ComandosApp.DespachosNovoCorrecao);
                var antes = faixa.Habilitado(ComandosApp.DespachosNovoCorrecao);
                var dicaAntes = faixa.Dica(ComandosApp.DespachosNovoCorrecao);
                faixa.Habilitar(ComandosApp.DespachosNovoCorrecao, false);
                faixa.DefinirDica(ComandosApp.DespachosNovoCorrecao, "Motivo de teste do roteiro");
                var desligou = item is { IsEnabled: false } && Dicas.De(item)?.Motivo == "Motivo de teste do roteiro";
                faixa.Habilitar(ComandosApp.DespachosNovoCorrecao, antes);
                faixa.DefinirDica(ComandosApp.DespachosNovoCorrecao, dicaAntes);
                var voltou = item is not null && item.IsEnabled == antes;
                itensDaAba.Add(new JsonObject { ["modulo"] = m.ToString(), ["aba"] = abaInicial, ["achou_item"] = item is not null, ["atualiza"] = desligou && voltou });
                tudoOk &= desligou && voltou;
            }
            p["novo_despacho_na_aba_depois_de_despachos"] = itensDaAba;
            // Capturas da janela para mostrar ao usuário (tests\saida\capturas, ignorada pelo git): trilho com o módulo ativo, faixa e página,
            // nos temas claro e escuro (o tema guardado não muda). Último passo: nada mais confere escritas depois daqui.
            var capturas = Path.Combine(Path.GetDirectoryName(pasta)!, "capturas");
            Directory.CreateDirectory(capturas);
            var arquivosCaptura = new JsonArray();
            async Task Capturar(FrameworkElement alvo, string nome)
            {
                await CapturarXamlAsync(alvo, Path.Combine(capturas, nome));
                arquivosCaptura.Add(nome);
            }
            foreach (var (tema, nome) in new[] { (ElementTheme.Light, "claro"), (ElementTheme.Dark, "escuro") })
            {
                j.DefinirTema(tema);
                await j.MudarModuloAsync(Modulo.Ajustes);
                j.AjustesPagina.MostrarCategoria(CategoriasAjustes.Geral);
                await Esperar(800);
                await Capturar(j.ElementoRaiz, $"janela-ajustes-{nome}.png");
                await j.MudarModuloAsync(Modulo.Processos);
                await j.AguardarLeiturasAsync();
                await Esperar(800);
                await Capturar(j.ElementoRaiz, $"janela-processos-{nome}.png");
                await Capturar(j.TrilhoAtual, $"trilho-{nome}.png");
            }
            j.DefinirTema(ElementTheme.Default);
            await Esperar(300);
            p["capturas"] = arquivosCaptura;
            p["comandos_sem_manipulador"] = new JsonArray(j.ComandosSemManipulador().Select(c => (JsonNode)c).ToArray());
            p["ok"] = tudoOk && j.ComandosSemManipulador().Count == 0;
            await j.MudarModuloAsync(Modulo.Relatorios);
        });

        await Passo("historico_das_paginas", async p =>
        {
            await j.MudarModuloAsync(Modulo.Processos);
            await j.MudarModuloAsync(Modulo.Legislacao);
            await j.MudarModuloAsync(Modulo.Ajustes);
            var voltar = (Button)j.ElementoRaiz.FindName("BotaoPesquisaAnterior");
            var avancar = (Button)j.ElementoRaiz.FindName("BotaoPesquisaProxima");
            Invocar(voltar);
            var voltou = await EsperarAteAsync(() => Task.FromResult(j.ModuloAtual == Modulo.Legislacao && avancar.IsEnabled), 5000);
            Invocar(avancar);
            var avancou = await EsperarAteAsync(() => Task.FromResult(j.ModuloAtual == Modulo.Ajustes && voltar.IsEnabled), 5000);
            Invocar(voltar);
            await EsperarAteAsync(() => Task.FromResult(j.ModuloAtual == Modulo.Legislacao && avancar.IsEnabled), 5000);
            await j.MudarModuloAsync(Modulo.Relatorios);
            p["ok"] = voltou && avancou && !avancar.IsEnabled;
        });

        await Passo("70_estabilidade_do_cabecalho", async p =>
        {
            await j.MudarModuloAsync(Modulo.Relatorios);
            var raiz = j.ElementoRaiz;
            var campo = (FrameworkElement)raiz.FindName("MolduraPesquisa");
            var busca = (TextBlock)raiz.FindName("TextoPesquisa");
            var analise = (FrameworkElement)raiz.FindName("MolduraAnalise");
            var botao = (FrameworkElement)raiz.FindName("BotaoAnalise");
            var antes = j.AppWindow.Size;
            var escala = raiz.XamlRoot?.RasterizationScale ?? throw new InvalidOperationException("A janela não está montada.");
            var amostras = new JsonArray();
            var recuos = new List<double>();
            var desviosLaterais = new List<double>();
            var alinhamentos = new JsonArray();
            var folgas = new List<double>();
            var moldura = (FrameworkElement)raiz.FindName("MolduraBarras");
            var paginas = (FrameworkElement)raiz.FindName("AreaPaginas");
            var relatorios = (PaginaRelatorios)raiz.FindName("Relatorios");
            var barras = new[] { paginas, (FrameworkElement)relatorios.FindName("CorpoRelatorio"),
                (FrameworkElement)relatorios.FindName("BarraRodape"), relatorios.AreaAvisos };
            var alturas = new List<double>();
            try
            {
                foreach (var largura in new[] { 1000, 1280, 1550 })
                {
                    j.AppWindow.Resize(new Windows.Graphics.SizeInt32((int)(largura * escala), antes.Height));
                    foreach (var ativo in new[] { false, true })
                    {
                        busca.Text = ativo ? "1 de 10" : "";
                        analise.Visibility = botao.Visibility = ativo ? Visibility.Visible : Visibility.Collapsed;
                        await Esperar(250);
                        var centros = new[] { campo, (FrameworkElement)raiz.FindName("GrupoHistorico"), (FrameworkElement)raiz.FindName("GrupoOcorrencias") }
                            .Select(e => e.TransformToVisual(raiz).TransformPoint(new Windows.Foundation.Point()).Y + e.ActualHeight / 2).ToArray();
                        alturas.AddRange(centros);
                        var extremidade = j.FaixaAtual.TransformToVisual(raiz).TransformPoint(new Windows.Foundation.Point(j.FaixaAtual.ActualWidth, 0)).X;
                        recuos.Add(raiz.ActualWidth - extremidade);
                        var origem = moldura.TransformToVisual(raiz).TransformPoint(new Windows.Foundation.Point()).X;
                        folgas.Add(extremidade - j.FaixaAtual.ActualWidth - origem);
                        folgas.Add(origem + moldura.ActualWidth - extremidade);
                        foreach (var barra in barras.Where(b => b.Visibility == Visibility.Visible && b.ActualWidth > 0))
                        {
                            var cantoPagina = barra.TransformToVisual(raiz).TransformPoint(new Windows.Foundation.Point());
                            alinhamentos.Add(new JsonObject { ["largura"] = raiz.ActualWidth, ["elemento"] = barra.Name,
                                ["inicio"] = cantoPagina.X, ["fim"] = cantoPagina.X + barra.ActualWidth,
                                ["inicio_faixa"] = extremidade - j.FaixaAtual.ActualWidth, ["fim_faixa"] = extremidade });
                            desviosLaterais.Add(Math.Abs(cantoPagina.X + barra.ActualWidth - extremidade));
                            desviosLaterais.Add(Math.Abs(cantoPagina.X - (extremidade - j.FaixaAtual.ActualWidth)));
                        }
                        amostras.Add(new JsonObject { ["largura"] = raiz.ActualWidth, ["indicador"] = ativo, ["centro_y"] = centros[0], ["largura_pesquisa"] = campo.ActualWidth });
                    }
                }
                p["amostras"] = amostras;
                p["alinhamentos"] = alinhamentos;
                p["deslocamento_vertical_dip"] = alturas.Max() - alturas.Min();
                p["recuo_direito_barra_dip"] = recuos.Min();
                p["desalinhamento_lateral_dip"] = desviosLaterais.Max();
                p["folga_entre_camadas_dip"] = folgas.Min();
                p["ok"] = folgas.All(v => Math.Abs(v - 8) < 1) && desviosLaterais.Max() < 1 && alturas.Max() - alturas.Min() < 1 && recuos.All(valor => Math.Abs(valor - 13) < 1);
            }
            finally { j.AppWindow.Resize(antes); }
        });

        await Passo("rever_tabela_com_ia", async p =>
        {
            const string To = "indices/02";
            var amostra = Path.Combine(pasta, "amostra-rever-sem-ia");
            if (Directory.Exists(amostra)) ApagarArvore(amostra);
            CopiarArvore(Path.Combine(corpus, "img"), Path.Combine(amostra, "img"));
            var json = Path.Combine(amostra, "rever-sem-ia.json");
            var no = JsonNode.Parse(await File.ReadAllTextAsync(dadosLongo))!;
            var to = no["indices"]!["linhas"]![1]!.AsObject();
            to["icone"] = "to";
            to["nome"] = "Taxa de ocupação";
            to["calculo"] = "240,01 ÷ 300,00 × 100 = 80,0%";
            to["projeto"] = "80,0%";
            to["limite"] = "≤ 80%";
            to["situacao"] = "CONTA_CONFERE";
            to["texto"] = "Dentro do limite.";
            await File.WriteAllTextAsync(json, no.ToJsonString());
            try
            {
                if (!await j.ImportarParaAsync(json, Path.Combine(pasta, "rever-sem-ia.rpmvni"))) throw new InvalidOperationException("não importou: " + j.InfoMensagem.Message);
                var s = j.Sessao ?? throw new InvalidOperationException("nenhum relatório aberto");
                await j.SelecionarAsync(To);
                var rotulo = j.RotuloDoBotaoDaIa;
                await j.AplicarAsync(new DefinirJustificativa(To, "Considerar a projeção da prancha 02."));
                await j.SelecionarAsync(To);
                p["ok"] = rotulo == "Rever com a IA" && j.BotaoDaIaVisivel && j.RotuloDoBotaoDaIa == rotulo;
            }
            finally { File.Delete(json); }
        });

        await Passo("janela_indice_valores", async p =>
        {
            // Janela do índice (docs/esbocos-janela/2-indice.png): o divisor editado pela caixa de número fica pendente até o ✓; validado,
            // o resultado, o "No projeto" e a situação se refazem. Aceitar mesmo assim, com motivo, deixa o veredito "Manual"; Automático volta.
            const string To = "indices/02";
            const string Motivo = "Projeção conferida na prancha 02 pelo roteiro.";
            var amostra = Path.Combine(pasta, "amostra-janela-indice");
            if (Directory.Exists(amostra)) ApagarArvore(amostra);
            CopiarArvore(Path.Combine(corpus, "img"), Path.Combine(amostra, "img"));
            var json = Path.Combine(amostra, "janela-indice.json");
            var no = JsonNode.Parse(await File.ReadAllTextAsync(dadosLongo))!;
            var to = no["indices"]!["linhas"]![1]!.AsObject();
            to["icone"] = "to";
            to["nome"] = "Taxa de ocupação";
            to["calculo"] = "126,40 ÷ 250,00 × 100 = 50,6%";
            to["projeto"] = "50,6%";
            to["limite"] = "≤ 60%";
            to["situacao"] = "CONTA_CONFERE";
            to["texto"] = "Dentro do limite.";
            await File.WriteAllTextAsync(json, no.ToJsonString());
            try
            {
                if (File.Exists(Path.Combine(pasta, "janela-indice.rpmvni"))) File.Delete(Path.Combine(pasta, "janela-indice.rpmvni")); // sobra de uma rodada anterior
                if (!await j.ImportarParaAsync(json, Path.Combine(pasta, "janela-indice.rpmvni"))) throw new InvalidOperationException("não importou: " + j.InfoMensagem.Message);
                var s = j.Sessao ?? throw new InvalidOperationException("nenhum relatório aberto");
                var proj = s.Revisao.Projeto;
                await j.SelecionarAsync(To);
                j.AbrirJanelaGrupo();
                var calculo = j.ContaDaJanela("calculo") ?? throw new InvalidOperationException("a janela do índice não tem a conta do cálculo");
                p["valores_com_contas"] = j.ContaDaJanela("projeto") is not null && j.ContaDaJanela("limite") is not null && calculo.CaixaB is not null;
                p["chip_antes"] = j.ContaDaJanela("limite")?.TextoDoChip;

                calculo.CaixaB!.Caixa.Text = "200,00";   // o TextChanged do WinUI chega depois: espera a pendência
                var pendente = await EsperarAteAsync(() => Task.FromResult(j.PendenciasDaJanela == 1), 3000)
                    && TabelasRevisao.TextoEfetivo(proj, To, "calculo") == "126,40 ÷ 250,00 × 100 = 50,6%";
                p["digitar_fica_pendente"] = pendente;
                p["resultado_ao_vivo"] = calculo.TextoDoChip;
                await calculo.ValidarAsync();
                p["calculo"] = TabelasRevisao.TextoEfetivo(proj, To, "calculo");
                p["projeto"] = TabelasRevisao.TextoEfetivo(proj, To, "projeto");
                p["situacao"] = TabelasRevisao.SituacaoEfetiva(proj, To);
                p["erros"] = new JsonArray(j.UltimosErros.Select(e => (JsonNode)e).ToArray());
                var chipLimite = j.ContaDaJanela("limite")?.TextoDoChip;
                p["chip_limite"] = chipLimite;
                var recalculou = TabelasRevisao.TextoEfetivo(proj, To, "calculo") == "126,40 ÷ 200,00 × 100 = 63,2%"
                    && TabelasRevisao.TextoEfetivo(proj, To, "projeto") == "63,2%" && TabelasRevisao.SituacaoEfetiva(proj, To) == "NAO_ATENDE"
                    && chipLimite == "63,2 ≤ 60 · não atende" && j.PendenciasDaJanela == 0;
                p["validar_refaz_resultado_e_situacao"] = recalculou;

                var limite = j.ContaDaJanela("limite")!;
                await limite.EscolherVereditoAsync(Veredito.Aceitar);
                var pedeMotivo = limite.Motivo?.Visibility == Visibility.Visible && j.PendenciasDaJanela == 1 && !TabelasRevisao.VereditoEhManual(proj, To);
                p["aceitar_pede_motivo"] = pedeMotivo;
                limite.Motivo!.Text = Motivo;
                await Esperar(300);
                await limite.ValidarAsync();
                limite = j.ContaDaJanela("limite")!;
                p["chip_manual"] = limite.TextoDoChip;
                var manual = TabelasRevisao.VereditoEhManual(proj, To) && proj.Linhas[To].MotivoManual == Motivo
                    && TabelasRevisao.SituacaoEfetiva(proj, To) == "CONTA_CONFERE" && limite.ChipManual
                    && limite.TextoDoChip.StartsWith("aceito: ", StringComparison.Ordinal) && j.PendenciasDaJanela == 0;
                p["aceitar_com_motivo_fica_manual"] = manual;
                await CapturarXamlAsync(j.ElementoRaiz, Path.Combine(pasta, "janela-indice-manual.png"));

                await limite.EscolherVereditoAsync(Veredito.Automatico);
                var automatico = !TabelasRevisao.VereditoEhManual(proj, To) && TabelasRevisao.SituacaoEfetiva(proj, To) == "NAO_ATENDE"
                    && j.ContaDaJanela("limite")?.ChipManual == false;
                p["automatico_volta_ao_calculo"] = automatico;
                // 5.2.1: na largura mínima, as contas, os menus e os chips quebram linha; nada passa da borda da janela.
                var estreita = await CabeNaJanelaEstreitaAsync(p);
                await CapturarXamlAsync(j.ElementoRaiz, Path.Combine(pasta, "janela-indice-estreita.png"));
                p["ok"] = p["valores_com_contas"]!.GetValue<bool>() && pendente && recalculou && pedeMotivo && manual && automatico && estreita;
            }
            finally { File.Delete(json); }
        });

        await Passo("janela_ambiente_esquadrias", async p =>
        {
            // Janela do ambiente (docs/esbocos-janela/3-ambiente.png): a largura de um vão editada na caixa de número fica pendente (o rodapé
            // conta, a área e o resultado se refazem ao vivo, nada é gravado) até o ✓ do vão, que aplica e refaz o vão total e a situação.
            // Aceitar mesmo assim no chip do resultado, com motivo, deixa o veredito "Manual".
            const string Amb = "ambientes/01";
            const string Motivo = "Vão conferido na prancha 03 pelo roteiro.";
            var amostra = Path.Combine(pasta, "amostra-janela-ambiente");
            if (Directory.Exists(amostra)) ApagarArvore(amostra);
            CopiarArvore(Path.Combine(corpus, "img"), Path.Combine(amostra, "img"));
            var json = Path.Combine(amostra, "janela-ambiente.json");
            var no = JsonNode.Parse(await File.ReadAllTextAsync(dadosLongo))!;
            no["iluminacao"]!["ambientes"]![0] = new JsonObject
            {
                ["icone"] = "bed", ["nome"] = "Quartos 01 e 02", ["detalhes"] = new JsonArray("2 ambientes · piso 12,00 m²", "Pavimento tipo"),
                ["situacao"] = "CONTA_CONFERE",
                ["vaos"] = new JsonArray(
                    new JsonObject { ["codigo"] = "J3", ["medidas"] = "2,00 × 1,70 m", ["tipo"] = "Janela de correr", ["area"] = "3,40 m²", ["sem_area"] = "" },
                    new JsonObject { ["codigo"] = "P3", ["medidas"] = "0,80 × 2,10 m", ["tipo"] = "Porta de abrir", ["area"] = "1,68 m²", ["sem_area"] = "" }),
                ["minimo"] = new JsonArray(new JsonObject { ["texto"] = "12,00 ÷ 5 = 2,40 m²", ["destaque"] = true },
                    new JsonObject { ["texto"] = "LC 70/1990, art. 127, tabela", ["destaque"] = false }),
                ["situacao_titulo"] = "Conferência por ambiente",
                ["textos"] = new JsonArray("O vão atende a iluminação."),
                ["resultado"] = new JsonObject { ["total"] = "5,08 m²", ["conta"] = "J3 3,40 + P3 1,68 = 5,08 m²", ["comparacao"] = "Mínimo 2,40 m²; atende." },
            };
            await File.WriteAllTextAsync(json, no.ToJsonString());
            try
            {
                if (File.Exists(Path.Combine(pasta, "janela-ambiente.rpmvni"))) File.Delete(Path.Combine(pasta, "janela-ambiente.rpmvni")); // sobra de uma rodada anterior
                if (!await j.ImportarParaAsync(json, Path.Combine(pasta, "janela-ambiente.rpmvni"))) throw new InvalidOperationException("não importou: " + j.InfoMensagem.Message);
                var s = j.Sessao ?? throw new InvalidOperationException("nenhum relatório aberto");
                var proj = s.Revisao.Projeto;
                await j.SelecionarAsync(Amb);
                j.AbrirJanelaGrupo();
                var vao = j.VaoDaJanela(0) ?? throw new InvalidOperationException("a janela do ambiente não tem a linha do vão J3");
                var resultado = j.ResultadoDaJanela ?? throw new InvalidOperationException("a janela do ambiente não tem a linha do resultado");
                p["linhas_do_desenho"] = vao.Largura is not null && j.VaoDaJanela(1) is not null && j.MinimoDaJanela is not null && j.IguaisDaJanela is not null;
                p["chip_antes"] = resultado.TextoDoChip;

                vao.Largura!.Caixa.Text = "0,40";   // o TextChanged do WinUI chega depois: espera a pendência
                var pendente = await EsperarAteAsync(() => Task.FromResult(j.PendenciasDaJanela == 1), 3000)
                    && TabelasRevisao.TextoEfetivo(proj, Amb, "vaos/0/medidas") == "2,00 × 1,70 m"
                    && TabelasRevisao.TextoEfetivo(proj, Amb, "resultado/total") == "5,08 m²";
                p["digitar_fica_pendente"] = pendente;
                p["area_ao_vivo"] = vao.TextoDaArea;
                p["resultado_ao_vivo"] = resultado.TextoDoChip;
                var aoVivo = vao.TextoDaArea == "0,68 m²" && resultado.TextoDoChip == "2,40 m² · falta 0,04";
                p["conta_ao_vivo"] = aoVivo;

                await vao.ValidarAsync();
                p["medidas"] = TabelasRevisao.TextoEfetivo(proj, Amb, "vaos/0/medidas");
                p["total"] = TabelasRevisao.TextoEfetivo(proj, Amb, "resultado/total");
                p["situacao"] = TabelasRevisao.SituacaoEfetiva(proj, Amb);
                p["erros"] = new JsonArray(j.UltimosErros.Select(e => (JsonNode)e).ToArray());
                var aplicou = TabelasRevisao.TextoEfetivo(proj, Amb, "vaos/0/medidas") == "0,40 × 1,70 m"
                    && TabelasRevisao.TextoEfetivo(proj, Amb, "vaos/0/area") == "0,68 m²"
                    && TabelasRevisao.TextoEfetivo(proj, Amb, "resultado/total") == "2,36 m²"
                    && TabelasRevisao.SituacaoEfetiva(proj, Amb) == "NAO_ATENDE" && j.PendenciasDaJanela == 0;
                p["validar_aplica_e_refaz_o_total"] = aplicou;

                resultado = j.ResultadoDaJanela!;
                await resultado.EscolherVereditoAsync(Veredito.Aceitar);
                var pedeMotivo = resultado.Motivo?.Visibility == Visibility.Visible && j.PendenciasDaJanela == 1 && !TabelasRevisao.VereditoEhManual(proj, Amb);
                p["aceitar_pede_motivo"] = pedeMotivo;
                resultado.Motivo!.Text = Motivo;
                await Esperar(300);
                await resultado.ValidarAsync();
                resultado = j.ResultadoDaJanela!;
                p["chip_manual"] = resultado.TextoDoChip;
                var manual = TabelasRevisao.VereditoEhManual(proj, Amb) && TabelasRevisao.SituacaoEfetiva(proj, Amb) == "CONTA_CONFERE"
                    && resultado.ChipManual && resultado.TextoDoChip.StartsWith("aceito: ", StringComparison.Ordinal) && j.PendenciasDaJanela == 0;
                p["aceitar_com_motivo_fica_manual"] = manual;
                await CapturarXamlAsync(j.ElementoRaiz, Path.Combine(pasta, "janela-ambiente-manual.png"));
                // 5.2.1: na largura mínima, as linhas dos vãos, o mínimo e o resultado quebram linha; nada passa da borda da janela.
                // O aviso do vão (recolhido quando o vão tem área) aparece durante a medida (revisão 5.2.1, M7).
                var vaoComAviso = j.VaoDaJanela(0);
                var avisoAntes = vaoComAviso?.AvisoAtual;
                vaoComAviso?.MostrarArea(vaoComAviso.TextoDaArea, "O relatório não tem o campo de área desta esquadria; a área sai das medidas.");
                bool estreita;
                try { estreita = await CabeNaJanelaEstreitaAsync(p); }
                finally { vaoComAviso?.MostrarArea(vaoComAviso.TextoDaArea, avisoAntes); }
                await CapturarXamlAsync(j.ElementoRaiz, Path.Combine(pasta, "janela-ambiente-estreita.png"));
                p["ok"] = p["linhas_do_desenho"]!.GetValue<bool>() && pendente && aoVivo && aplicou && pedeMotivo && manual && estreita;
            }
            finally { File.Delete(json); }
        });

        await Passo("janela_chamada_ligada", async p =>
        {
            // Janela da chamada do diagrama (docs/esbocos-janela/4-chamada.png): a faixa diz "segue o Índice 02" e a etiqueta "Ligado ao Índice 02"
            // aparece no Texto; mudar a situação do índice leva a da chamada junto (um Desfazer volta as duas); "Abrir índice" troca a janela
            // para o índice. Uma chamada cujo título não casa com índice nenhum abre sem faixa nem etiqueta.
            const string Indice = "indices/02", Chamada = "chamadas/03", Solta = "chamadas/06";
            var amostra = Path.Combine(pasta, "amostra-janela-chamada");
            if (Directory.Exists(amostra)) ApagarArvore(amostra);
            CopiarArvore(Path.Combine(corpus, "img"), Path.Combine(amostra, "img"));
            var json = Path.Combine(amostra, "janela-chamada.json");
            var no = JsonNode.Parse(await File.ReadAllTextAsync(dadosLongo))!;
            var linha = no["indices"]!["linhas"]![1]!.AsObject();
            linha["icone"] = "to"; linha["nome"] = "Taxa de ocupação"; linha["calculo"] = "126,40 ÷ 360,00 × 100 = 35,1%.";
            linha["projeto"] = "35,1%"; linha["limite"] = "≤ 60%"; linha["situacao"] = "CONTA_CONFERE"; linha["texto"] = "Dentro do limite.";
            var chamadas = no["diagrama"]!["chamadas"]!.AsArray();
            chamadas[2]!["titulo"] = "Taxa de ocupação"; chamadas[2]!["situacao"] = "CONTA_CONFERE";
            chamadas[5]!["titulo"] = "Afastamento do muro";
            await File.WriteAllTextAsync(json, no.ToJsonString());
            try
            {
                if (File.Exists(Path.Combine(pasta, "janela-chamada.rpmvni"))) File.Delete(Path.Combine(pasta, "janela-chamada.rpmvni")); // sobra de uma rodada anterior
                if (!await j.ImportarParaAsync(json, Path.Combine(pasta, "janela-chamada.rpmvni"))) throw new InvalidOperationException("não importou: " + j.InfoMensagem.Message);
                var s = j.Sessao ?? throw new InvalidOperationException("nenhum relatório aberto");
                var proj = s.Revisao.Projeto;
                await j.SelecionarAsync(Chamada);
                j.AbrirJanelaGrupo();
                p["faixa"] = j.LigacaoDaJanela;
                p["etiqueta"] = j.EtiquetaDoTextoDaJanela;
                // 5.2.1 (desenho 4): "CHAMADA 3 · DIAGRAMA DOS ÍNDICES" em cima e o nome do índice como título.
                p["cabecalho"] = j.TextoPropriedadesTitulo + " | " + j.TextoJanelaGrupoTitulo;
                var mostra = j.LigacaoDaJanela == "segue o Índice 02" && j.EtiquetaDoTextoDaJanela == "Ligado ao Índice 02"
                    && j.TextoPropriedadesTitulo == "CHAMADA 3 · DIAGRAMA DOS ÍNDICES" && j.TextoJanelaGrupoTitulo == "Taxa de ocupação";
                p["mostra_a_ligacao"] = mostra;
                await CapturarXamlAsync(j.ElementoRaiz, Path.Combine(pasta, "janela-chamada.png"));

                await j.AplicarAsync(new DefinirSituacao(Indice, "NAO_ATENDE"));
                var acompanhou = TabelasRevisao.SituacaoEfetiva(proj, Chamada) == "NAO_ATENDE";
                p["chamada_acompanha_o_indice"] = acompanhou;
                await j.ExecutarComandoAsync(ComandosApp.EditarDesfazer);
                var voltou = TabelasRevisao.SituacaoEfetiva(proj, Indice) == "CONTA_CONFERE" && TabelasRevisao.SituacaoEfetiva(proj, Chamada) == "CONTA_CONFERE";
                p["um_desfazer_volta_as_duas"] = voltou;

                await j.AbrirIndiceLigadoAsync();
                var abriu = j.GrupoSelecionado == Indice && j.LigacaoDaJanela is null;
                p["abrir_indice_troca_a_janela"] = abriu;

                await j.SelecionarAsync(Solta);
                var semLigacao = j.LigacaoDaJanela is null && j.EtiquetaDoTextoDaJanela is null;
                p["titulo_sem_indice_abre_sem_ligacao"] = semLigacao;
                p["ok"] = mostra && acompanhou && voltou && abriu && semLigacao;
            }
            finally { File.Delete(json); }
        });

        await Passo("janela_figura_prancha", async p =>
        {
            // Janela da figura (docs/esbocos-janela/5-figura.png): a prancha é um menu editável com as pranchas do processo e das figuras;
            // digitar uma prancha fora da lista fica pendente, o ✓ aplica e o Desfazer volta.
            if (!await j.AbrirPacoteAsync(pacoteLongo)) throw new InvalidOperationException("não reabriu o longo: " + j.InfoMensagem.Message);
            var s = j.Sessao!;
            var fig = CamadaFiguras.Inicial(s.Revisao.Projeto)[0].Id;
            string Prancha() => (s.Revisao.Projeto.Figuras ?? CamadaFiguras.Inicial(s.Revisao.Projeto)).Single(f => f.Id == fig).TextoBase("prancha");
            j.AbrirJanelaDaFigura(fig);
            var menu = j.MenuDaJanela("prancha") ?? throw new InvalidOperationException("A janela da figura não tem o menu da prancha.");
            var opcoes = menu.Items.OfType<string>().ToList();
            var antes = Prancha();
            p["opcoes"] = string.Join(" | ", opcoes);
            var listaTemAAtual = antes.Trim().Length == 0 || opcoes.Contains(antes.Trim());
            var semRepeticao = opcoes.Distinct(StringComparer.Ordinal).Count() == opcoes.Count;
            const string Nova = "ARQ 09/09";
            j.DigitarNoMenuDaJanela("prancha", Nova);   // como o usuário: digita no menu editável e sai dele
            var pendente = await EsperarAteAsync(() => Task.FromResult(j.PendenciasDaJanela == 1), 3000) && Prancha() == antes;
            var menuMostra = menu.Text == Nova;
            await j.ValidarNaJanelaAsync("prancha");
            var aplicou = await EsperarAteAsync(() => Task.FromResult(Prancha() == Nova), 4000);
            await j.ExecutarComandoAsync(ComandosApp.EditarDesfazer);
            var voltou = Prancha() == antes;
            p["lista_tem_a_prancha_atual"] = listaTemAAtual;
            p["lista_sem_repeticao"] = semRepeticao;
            p["digitar_fica_pendente"] = pendente;
            p["menu_mostra_o_texto"] = menuMostra;
            p["valida_no_check"] = aplicou;
            p["desfazer_volta"] = voltou;
            p["ok"] = listaTemAAtual && semRepeticao && pendente && menuMostra && aplicou && voltou;
        });

        await Passo("janela_situacao_volumetria", async p =>
        {
            // Situação do lote e volumetria (docs/esbocos-janela/8-situacao.png e 9-volumetria.png): a janela da volumetria tem a prévia do
            // desenho, o pedido, "Remodelar" e só a versão 1 (original). A IA não roda no roteiro: respostas fixas entram pela mesma leitura
            // da resposta real (CriarVersaoDaResposta). Resposta inválida não cria versão; a válida vira a versão 2, não validada (rodapé),
            // com a prévia mudada e o relatório igual; o ✓ aplica (um Desfazer volta); fechar com versão não validada pergunta.
            const string Linha = "volumetria/01", Campo = "altura_direita/1", Nova = "10,83 m";
            if (!await j.AbrirPacoteAsync(pacoteLongo)) throw new InvalidOperationException("não reabriu o longo: " + j.InfoMensagem.Message);
            var s = j.Sessao!;
            string? Texto() => TabelasRevisao.TextoEfetivo(s.Revisao.Projeto, Linha, Campo);
            var antes = Texto();
            await j.SelecionarAsync(Linha);
            j.AbrirJanelaGrupo();
            await j.PreviaDoDiagramaPronta;   // revisão 5.2.1 (N3): "Remodelar" fica desligado até a prévia desta vista chegar
            var estrutura = j.JanelaGrupoAberta && j.DiagramaNaJanela && j.PedidoDoDiagrama is not null && j.VersoesDaJanela is { Todas.Count: 1 }
                && j.VersoesDaJanela.Escolhida.Original && j.RemodelarHabilitado && j.PendenciasDaJanela == 0;
            var previa = await EsperarAteAsync(() => Task.FromResult(j.PaginaDaPrevia?.Contains("<svg", StringComparison.Ordinal) == true), 4000);
            var linhas = j.LinhasDoDiagramaNaJanela ?? throw new InvalidOperationException("A janela não está no diagrama.");
            var invalida = !j.CriarVersaoDaResposta("não é JSON", linhas, "x") && !j.CriarVersaoDaResposta("", linhas, "x")
                && j.VersoesDaJanela!.Todas.Count == 1 && j.PendenciasDaJanela == 0;
            var resposta = "{\"" + Linha + "\": {\"" + Campo + "\": \"" + Nova + "\"}}";
            var criou = j.CriarVersaoDaResposta(resposta, linhas, "Marque a altura total acima do acesso");
            await j.PreviaDoDiagramaPronta;   // 5.2.1: a prévia é desenhada fora da thread da interface
            var pendente = criou && j.PendenciasDaJanela == 1 && j.RodapeDaJanela == "Versão 2 ainda não validada" && Texto() == antes
                && j.PaginaDaPrevia?.Contains(Nova, StringComparison.Ordinal) == true;
            await CapturarXamlAsync(j.ElementoRaiz, Path.Combine(pasta, "janela-volumetria.png"));
            j.EscolherVersaoDoDiagrama(1);
            await j.PreviaDoDiagramaPronta;
            var original = j.PendenciasDaJanela == 0 && j.PaginaDaPrevia?.Contains(Nova, StringComparison.Ordinal) == false;
            j.EscolherVersaoDoDiagrama(2);
            var validou = await j.ValidarVersaoDoDiagramaAsync() && Texto() == Nova && j.PendenciasDaJanela == 0 && j.VersoesDaJanela!.Todas.Count == 1;
            await j.ExecutarComandoAsync(ComandosApp.EditarDesfazer);
            var desfez = Texto() == antes;
            j.CriarVersaoDaResposta(resposta, j.LinhasDoDiagramaNaJanela!, "de novo");
            var feitasAntes = perguntas.Feitas.Count;
            perguntas.Fechamento = RespostaFechamento.Descartar;
            bool perguntou;
            try { perguntou = await j.FecharJanelaGrupoAsync() && perguntas.Feitas.Skip(feitasAntes).Contains("fechamento 1") && Texto() == antes; }
            finally { perguntas.Fechamento = RespostaFechamento.Validar; }

            // 5.2.1: a "Nota do diagrama" (comum às duas vistas) é uma caixa da volumetria: o ✓ a aplica no diagrama.nota, um Desfazer volta.
            const string NotaNova = "As cotas partem da garagem; a calçada está 2,36 m abaixo desse piso.";
            string? Nota() => TabelasRevisao.TextoEfetivo(s.Revisao.Projeto, Linha, TabelasRevisao.CampoNota);
            var notaAntes = Nota();
            j.AbrirJanelaGrupo();
            var caixaNota = j.CaixaDaJanela(TabelasRevisao.CampoNota);
            p["etiqueta_da_nota"] = j.EtiquetaDaCaixaDaJanela(TabelasRevisao.CampoNota);
            var notaNaJanela = caixaNota is not null && notaAntes is not null && caixaNota.Text == notaAntes
                && j.EtiquetaDaCaixaDaJanela(TabelasRevisao.CampoNota) == "Comum às duas vistas";
            var notaAplica = false;
            var notaDesfaz = false;
            if (caixaNota is not null)
            {
                caixaNota.Text = NotaNova;   // o TextChanged do WinUI chega depois: espera a pendência
                var notaPendente = await EsperarAteAsync(() => Task.FromResult(j.PendenciasDaJanela == 1), 3000) && Nota() == notaAntes;
                await j.ValidarNaJanelaAsync(TabelasRevisao.CampoNota);
                var gerado = JsonNode.Parse(DadosEfetivos.Gerar(s.Revisao.Projeto).Json)!["diagrama"]!;
                notaAplica = notaPendente && Nota() == NotaNova && gerado["nota"]?.GetValue<string>() == NotaNova && gerado["volumetria"]?["nota"] is null
                    && j.PendenciasDaJanela == 0;
                await j.ExecutarComandoAsync(ComandosApp.EditarDesfazer);
                notaDesfaz = Nota() == notaAntes;
            }
            p["estrutura"] = estrutura;
            p["previa_svg"] = previa;
            p["resposta_invalida_sem_versao"] = invalida;
            p["versao_nao_validada"] = pendente;
            p["original_volta_a_previa"] = original;
            p["valida_no_check"] = validou;
            p["um_desfazer_volta"] = desfez;
            p["fechar_pergunta"] = perguntou;
            p["nota_na_janela"] = notaNaJanela;
            p["nota_valida_no_check"] = notaAplica;
            p["nota_um_desfazer_volta"] = notaDesfaz;
            p["ok"] = estrutura && previa && invalida && pendente && original && validou && desfez && perguntou && notaNaJanela && notaAplica && notaDesfaz;
        });

        await Passo("janela_mapa_localizacao", async p =>
        {
            // Localização (docs/esbocos-janela/10-mapa.png), sem base QGIS: a janela tem o menu da situação, a prévia do mapa do relatório,
            // as seis marcas do quadro do terreno (Proprietário desmarcado), os dados da base (16 no longo) e a caixa do texto da seção;
            // Sem feição ou inscrição, "Atualizar do QGIS" fica desligado e a IA pode preparar as preferências. A IA e o QGIS não
            // rodam no roteiro: a resposta inválida passa pela mesma leitura (nada muda) e um mapa fixo entra como versão 2 (CriarVersaoDoMapa).
            const string Loc = MapaDoRelatorio.Linha;
            if (!await j.AbrirPacoteAsync(pacoteLongo)) throw new InvalidOperationException("não reabriu o longo: " + j.InfoMensagem.Message);
            var s = j.Sessao!;
            var imagemAntes = MapaDoRelatorio.Imagem(s.Revisao.Projeto);
            await j.SelecionarAsync(Loc);
            j.AbrirJanelaGrupo();
            var estrutura = j.JanelaGrupoAberta && j.MapaNaJanela && j.MarcasDoQuadro.Count == 6
                && j.MarcasDoQuadro[Pmvni.Imoveis.CamposDoQuadro.Proprietario].IsChecked == false
                && j.MarcasDoQuadro[Pmvni.Imoveis.CamposDoQuadro.Inscricao].IsChecked == true
                && j.SituacaoDoMapaNaJanela == "A_CONFIRMAR" && j.LinhasDosDadosNaJanela == 16 && j.CaixaDaJanela("texto") is not null
                && j.ImagemDaPreviaDoMapa is { } previa && File.Exists(previa) && j.VersoesDoMapaNaJanela is { Todas.Count: 1 } && j.PendenciasDaJanela == 0;
            var semQgis = !j.AtualizarDoQgisHabilitado && j.AjustarMapaHabilitado && j.MotivoSemQgisDoMapa is { Length: > 0 };
            var invalida = !await j.AplicarRespostaDoMapaAsync("não é JSON", "x") && !await j.AplicarRespostaDoMapaAsync("{\"dados\": []}", "x")
                && j.VersoesDoMapaNaJanela!.Todas.Count == 1 && j.PendenciasDaJanela == 0;
            var iaSemQgis = await j.AplicarRespostaDoMapaAsync("{\"cotas\":false}", "Tire as cotas")
                && !j.EscolhasDoMapa.Cotas && j.VersoesDoMapaNaJanela!.Todas.Count == 1 && j.PendenciasDaJanela == 0;
            p["ia_prepara_preferencias_sem_qgis"] = iaSemQgis;
            await CapturarXamlAsync(j.ElementoRaiz, Path.Combine(pasta, "janela-mapa.png"));

            // Um mapa "refeito" fixo: outra imagem (PNG 1 × 1) e a primeira linha da ficha com outro valor.
            var png = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNkYAAAAAYAAjCB0C8AAAAASUVORK5CYII=");
            var pj = s.Revisao.Projeto;
            var dados = MapaDoRelatorio.Dados(pj);
            dados[0]!["valor"] = "Valor refeito pela base";
            var chave = s.AdicionarImagem(png);
            var valor = MapaDoRelatorio.Novo(chave, MapaDoRelatorio.Legenda(pj), dados, MapaDaJanela.Gravar(j.EscolhasDoMapa), MapaDoRelatorio.Fonte(pj));
            var criou = j.CriarVersaoDoMapa("atualizado do QGIS", valor, png);
            var pendente = criou && j.PendenciasDaJanela == 1 && j.RodapeDaJanela == "Versão 2 do mapa ainda não validada"
                && MapaDoRelatorio.Imagem(s.Revisao.Projeto) == imagemAntes && j.ImagemDaPreviaDoMapa?.EndsWith(Path.GetFileName(chave), StringComparison.Ordinal) == true
                && !s.ImagensParaGravar.Contains(chave);
            j.EscolherVersaoDoMapa(1);
            var original = j.PendenciasDaJanela == 0 && j.ImagemDaPreviaDoMapa?.EndsWith(Path.GetFileName(chave), StringComparison.Ordinal) == false;
            j.EscolherVersaoDoMapa(2);
            var validou = await j.ValidarVersaoDoMapaAsync() && MapaDoRelatorio.Imagem(s.Revisao.Projeto) == chave && j.PendenciasDaJanela == 0
                && j.VersoesDoMapaNaJanela!.Todas.Count == 1 && s.ImagensParaGravar.Contains(chave);
            await j.ExecutarComandoAsync(ComandosApp.EditarDesfazer);
            var desfez = MapaDoRelatorio.Imagem(s.Revisao.Projeto) == imagemAntes && !s.ImagensParaGravar.Contains(chave);   // sem vazar a imagem
            var rotulo = dados[1]!["rotulo"]!.GetValue<string>();
            await j.DefinirDadoNoRelatorioAsync(rotulo, false);
            var tirou = MapaDoRelatorio.Ocultos(s.Revisao.Projeto).Contains(rotulo);
            await j.ExecutarComandoAsync(ComandosApp.EditarDesfazer);
            await j.DefinirSituacaoDoMapaAsync("CONFIRMADO");
            var situacao = TabelasRevisao.SituacaoEfetiva(s.Revisao.Projeto, Loc) == "CONFIRMADO" && j.SituacaoDoMapaNaJanela == "CONFIRMADO";
            await j.ExecutarComandoAsync(ComandosApp.EditarDesfazer);
            j.CriarVersaoDoMapa("de novo", valor, png);
            var feitasAntes = perguntas.Feitas.Count;
            perguntas.Fechamento = RespostaFechamento.Descartar;
            bool perguntou;
            try { perguntou = await j.FecharJanelaGrupoAsync() && perguntas.Feitas.Skip(feitasAntes).Contains("fechamento 1") && MapaDoRelatorio.Imagem(s.Revisao.Projeto) == imagemAntes; }
            finally { perguntas.Fechamento = RespostaFechamento.Validar; }
            p["estrutura"] = estrutura;
            p["sem_qgis_desligado_com_motivo"] = semQgis;
            p["resposta_invalida_sem_versao"] = invalida;
            p["versao_nao_validada"] = pendente;
            p["original_volta_a_previa"] = original;
            p["valida_no_check"] = validou;
            p["um_desfazer_volta_sem_vazar_imagem"] = desfez;
            p["dado_sai_da_tabela"] = tirou;
            p["situacao_no_menu"] = situacao;
            p["fechar_pergunta"] = perguntou;
            p["ok"] = estrutura && semQgis && invalida && iaSemQgis && pendente && original && validou && desfez && tirou && situacao && perguntou;
        });

        await Passo("plugins_e_ferramentas", async p =>
        {
            // Tarefa 21: o cartão "Plugins e ferramentas" (Ajustes › Kit PMVNI), com uma linha por plugin da análise. As pastas lidas são fictícias
            // (Codex, fonte e cópia do kit, estado.json do instalador) e o lançador é falso: nenhum .cmd é aberto de verdade. A fonte tem o
            // analise-chatgpt 1.2.0 e o Codex o 1.1.5; o analise-claude não está instalado. O "Atualizar" de cada linha grava o .cmd só do plugin dela;
            // "Atualizar kit completo" grava o do instalador do kit.
            var raiz = Path.Combine(pasta, "kit-componentes");
            string Em(string nome) { var d = Path.Combine(raiz, nome); Directory.CreateDirectory(d); return d; }
            var (codexHomeKit, motor, pmvni, kitLocal, fonte, scripts) = (Em("codex"), Em("MotorPdf"), Em("PMVNI"), Em("KIT"), Em("fonte"), Em("bootstrap"));
            foreach (var kit in new[] { fonte, kitLocal })
            {
                var d = Directory.CreateDirectory(Path.Combine(kit, "01 - PLUGINS", "plugins", "analise-chatgpt", ".codex-plugin")).FullName;
                await File.WriteAllTextAsync(Path.Combine(d, "plugin.json"), "{\"name\":\"analise-chatgpt\",\"version\":\"1.2.0\"}");
            }
            await File.WriteAllTextAsync(Path.Combine(kitLocal, ComponentesDoKit.InstaladorDoKit), "rem fictício");
            Directory.CreateDirectory(Path.Combine(codexHomeKit, "plugins", "cache", "pmvni-kit", "analise-chatgpt", "1.1.5"));
            await File.WriteAllTextAsync(Path.Combine(codexHomeKit, "pmvni-kit.json"), new JsonObject { ["kit_root"] = kitLocal, ["fonte"] = fonte }.ToJsonString());
            await File.WriteAllTextAsync(Path.Combine(pmvni, "estado.json"), "{\"modo\":\"atualizar\",\"atualizado\":\"2026-11-21T10:15:00\",\"situacao\":\"CONCLUIDO\"}");
            await File.WriteAllTextAsync(Path.Combine(scripts, "atualizar-kit.ps1"), "# fictício");
            var bootstrap = await AtualizadorDoKit.ExtrairAsync(motor);
            var atualizador = Path.Combine(bootstrap, "atualizar-kit.ps1");
            var esperado = File.Exists(atualizador) ? ShaDe(atualizador) : null;
            await File.WriteAllTextAsync(atualizador, "# cópia anterior");
            await AtualizadorDoKit.ExtrairAsync(motor);
            var fonteRestaurada = esperado is not null && ShaDe(atualizador) == esperado && Directory.GetFiles(bootstrap).Length == 1;
            p["bootstrap_recuperado"] = fonteRestaurada;
            var lancados = new List<(string Programa, string Cmd)>();
            j.OrigensDoKitDoRoteiro = new OrigensDoKit(codexHomeKit, null, pmvni, kitLocal, () => true);
            j.PastaScriptsDoKitDoRoteiro = scripts;
            j.LancadorDoKit = (programa, cmd) => lancados.Add((programa, cmd));
            try
            {
                await j.MudarModuloAsync(Modulo.Ajustes);
                var pag = j.AjustesPagina;
                pag.MostrarCategoria(CategoriasAjustes.Kit);
                await j.VerificarComponentesAsync();
                await Esperar(300);
                var l = j.LeituraDoKitAtual ?? throw new InvalidOperationException("o cartão não leu os componentes");
                LinhaComponente Linha(string id) => l.Linhas.Single(x => x.Componente.Id == id);
                // Reorganização de 2026-11-23: a pasta do kit fica em Kit PMVNI, num cartão de linha inteira acima dos componentes.
                var painelKit = pag.CartoesDoKit;
                painelKit.UpdateLayout();
                var kitCartao = (FrameworkElement)painelKit.Children[0];
                var linhaInteira = painelKit.ActualWidth > 0 && painelKit.Children.Count == 1 && Math.Abs(kitCartao.ActualWidth - painelKit.ActualWidth) < 1;
                var cartao = linhaInteira && pag.ListaComponentesKit.Children.Count == 2 && l.FonteAcessivel
                    && l.Linhas.Select(x => x.Componente.Id).SequenceEqual(["analise-chatgpt", "plugin-analise-claude"])
                    && Linha("analise-chatgpt").TextoVersoes == "Instalada: 1.1.5 · disponível: 1.2.0"
                    && Linha("analise-chatgpt").Situacao is SituacaoComponente.AtualizacaoDisponivel or SituacaoComponente.ComErro
                    && Linha("plugin-analise-claude").Situacao == SituacaoComponente.Ausente
                    && !l.Linhas.Any(x => x.Componente.Nome.Contains("espacho", StringComparison.Ordinal))
                    && pag.TextoTarefaKit.Text.StartsWith("Última execução do instalador do kit: 21/11/2026 às 10:15 (atualizar) · concluída sem pendências.", StringComparison.Ordinal);
                pag.ListaComponentesKit.StartBringIntoView();
                await Esperar(300);
                await CapturarXamlAsync(j.ElementoRaiz, Path.Combine(pasta, "plugins-e-ferramentas-xaml.png"));

                ((IInvokeProvider)new ButtonAutomationPeer(j.BotoesDosComponentes["analise-chatgpt"]).GetPattern(PatternInterface.Invoke)).Invoke();
                await Esperar(500);
                var umSo = lancados.Count == 1 && Path.GetFileName(lancados[0].Programa).Equals("explorer.exe", StringComparison.OrdinalIgnoreCase)
                    && lancados[0].Cmd == Path.Combine(scripts, ComponentesDoKit.CmdDe("analise-chatgpt"))
                    && File.ReadAllText(lancados[0].Cmd).Contains("\" -SomentePlugin -KitLocal \"", StringComparison.Ordinal)
                    && pag.TextoResultadoComponentes.Text.StartsWith("Atualização iniciada fora do Editor: o plugin analise-chatgpt no Codex", StringComparison.Ordinal);
                ((IInvokeProvider)new ButtonAutomationPeer(pag.BotaoAtualizarTodosComponentes).GetPattern(PatternInterface.Invoke)).Invoke();
                await Esperar(500);
                var todos = lancados.Count == 2 && lancados[1].Cmd == Path.Combine(scripts, ComponentesDoKit.CmdTodos)
                    && File.ReadAllText(lancados[1].Cmd).Contains("\" -KitLocal \"" + kitLocal + "\"", StringComparison.Ordinal);
                var todosOsBotoes = true;
                foreach (var linha in l.Linhas)
                {
                    var antes = lancados.Count;
                    ((IInvokeProvider)new ButtonAutomationPeer(j.BotoesDosComponentes[linha.Componente.Id]).GetPattern(PatternInterface.Invoke)).Invoke();
                    await Esperar(300);
                    var cmdEsperado = linha.SoPeloTodos || linha.Componente.Parte is null
                        ? ComponentesDoKit.CmdTodos : ComponentesDoKit.CmdDe(linha.Componente.Parte);
                    todosOsBotoes &= lancados.Count == antes + 1 && Path.GetFileName(lancados[^1].Cmd) == cmdEsperado;
                }
                pag.TextoResultadoComponentes.StartBringIntoView();
                await Esperar(300);
                pag.TextoResultadoComponentes.UpdateLayout();
                var resultado = pag.TextoResultadoComponentes;
                // O resultado fica abaixo do expansor "Fontes e última execução" (Ajustes reorganizados): inteiro = visível, sem corte e com a
                // largura da coluna.
                var rodapeInteiro = !resultado.IsTextTrimmed && resultado.ActualHeight > 0 && resultado.ActualWidth > 0
                    && resultado.Visibility == Visibility.Visible;
                ((IInvokeProvider)new ButtonAutomationPeer(pag.BotaoVerificarComponentes).GetPattern(PatternInterface.Invoke)).Invoke();
                await Esperar(500);
                var verificou = resultado.Text.StartsWith("Verificado às ", StringComparison.Ordinal);
                p["botoes_das_linhas"] = todosOsBotoes;
                p["verificar"] = verificou;
                p["rodape_inteiro"] = rodapeInteiro;
                p["resultado"] = pag.TextoResultadoComponentes.Text;
                p["linhas"] = new JsonArray(l.Linhas.Select(x => (JsonNode)(x.Componente.Nome + ": " + x.TextoSituacao + " (" + x.TextoVersoes + ")")).ToArray());
                p["conferencias"] = new JsonObject { ["cartao"] = cartao, ["atualizar_um_so"] = umSo, ["atualizar_todos"] = todos };
                // Desconectar apenas a fonte da cópia de teste e usar o mesmo comando da tela.
                static string[] LogsDeErro() => Directory.Exists(RegistroErros.Pasta)
                    ? Directory.GetFiles(RegistroErros.Pasta, "erro-*.txt").Order().ToArray() : [];
                var logsAntes = LogsDeErro();
                Directory.Move(fonte, fonte + "-desconectada");
                await j.VerificarComponentesAsync();
                var offline = j.LeituraDoKitAtual is { FonteAcessivel: false } indisponivel
                    && indisponivel.TextoFonte.Contains("fora do alcance") && logsAntes.SequenceEqual(LogsDeErro());
                p["fonte_desconectada_sem_log_de_erro"] = offline;
                p["ok"] = cartao && umSo && todos && todosOsBotoes && verificou && rodapeInteiro && fonteRestaurada && offline;
            }
            finally
            {
                j.OrigensDoKitDoRoteiro = null;
                j.PastaScriptsDoKitDoRoteiro = null;
                j.LancadorDoKit = null;
                try { Directory.Delete(raiz, true); } catch (IOException) { }
            }
        });

        await j.FecharSessaoAsync();
        void RegistrarProgramasIniciados()
        {
            if (Directory.Exists(documentosDoRoteiro)) ApagarArvore(documentosDoRoteiro);
            string[] iniciados;
            lock (programasIniciados) iniciados = programasIniciados.ToArray();
            var foraDosPermitidos = iniciados.Count(c => !TravaDeProgramas.Permitido(c, programasPermitidos));
            saida["programas_iniciados"] = new JsonObject
            {
                ["programas"] = new JsonArray(iniciados
                    .Select(c => c.StartsWith(pastaDoAgenteFalso + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) ? Path.GetRelativePath(pastaDoAgenteFalso, c) : c)
                    .Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.Ordinal).Select(c => (JsonNode)c).ToArray()),
                ["permitidos"] = new JsonArray(programasPermitidos.Select(c => (JsonNode)c).ToArray()),
                ["inicios"] = iniciados.Length,
                ["libreoffice"] = iniciados.Count(c => string.Equals(c, sofficeDoRoteiro, StringComparison.OrdinalIgnoreCase)),
                ["fora_do_agente_falso"] = foraDosPermitidos,
            };
            if (foraDosPermitidos > 0 || TravaDeProgramas.Permitidos != programasPermitidos) falhas.Add("programas_iniciados");
        }
        RegistrarProgramasIniciados();
        saida["perguntas_feitas"] = new JsonArray(perguntas.Feitas.Select(s => (JsonNode)s).ToArray());
        Concluir();
    }

    /// <summary>A chave como poderia aparecer num arquivo: UTF-8, UTF-16 e base64 (nas três posições possíveis dentro de um texto em base64).</summary>
    static IReadOnlyList<byte[]> TrechosDaChave(string chave)
    {
        var utf8 = System.Text.Encoding.UTF8.GetBytes(chave);
        var lista = new List<byte[]> { utf8, System.Text.Encoding.Unicode.GetBytes(chave) };
        for (var deslocamento = 0; deslocamento < 3; deslocamento++)
        {
            var b64 = Convert.ToBase64String(new byte[deslocamento].Concat(utf8).ToArray());
            var pular = deslocamento switch { 0 => 0, 1 => 2, _ => 3 };
            lista.Add(System.Text.Encoding.ASCII.GetBytes(b64.Substring(pular, b64.Length - pular - 2)));
        }
        return lista;
    }

    /// <summary>true se o arquivo contém algum dos trechos (lido em blocos, sem trancar o arquivo para quem o usa).</summary>
    static bool ArquivoContem(string arquivo, IReadOnlyList<byte[]> trechos)
    {
        var maior = trechos.Max(t => t.Length);
        const int Bloco = 1 << 20;
        var buffer = new byte[Bloco + maior];
        var resto = 0;
        using var f = new FileStream(arquivo, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        while (true)
        {
            var n = f.Read(buffer, resto, Bloco);
            if (n <= 0) return false;
            var total = resto + n;
            var janela = buffer.AsSpan(0, total);
            foreach (var t in trechos)
                if (janela.IndexOf(t) >= 0) return true;
            resto = Math.Min(maior - 1, total);
            buffer.AsSpan(total - resto, resto).CopyTo(buffer);
        }
    }

    /// <summary>Procura os trechos da chave em todos os arquivos das pastas. Um arquivo trancado por outro programa (o perfil do WebView2) é contado à parte.</summary>
    static (int Lidos, int Ilegiveis, List<string> Achados) VarrerChave(IEnumerable<string> pastas, IReadOnlyList<byte[]> trechos, Func<string, bool>? ignorar = null)
    {
        int lidos = 0, ilegiveis = 0;
        var achados = new List<string>();
        foreach (var raiz in pastas.Where(Directory.Exists))
            foreach (var arquivo in Directory.EnumerateFiles(raiz, "*", SearchOption.AllDirectories))
            {
                if (ignorar?.Invoke(arquivo) == true) continue;
                try
                {
                    if (ArquivoContem(arquivo, trechos)) achados.Add(Path.GetRelativePath(raiz, arquivo));
                    lidos++;
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { ilegiveis++; }
            }
        return (lidos, ilegiveis, achados);
    }

    /// <summary>Os atributos sem os bits de placeholder do OneDrive (fixado, não fixado, recuperar ao abrir/ao acessar): o OneDrive os muda sozinho nos
    /// arquivos do roteiro (tests\saida fica dentro do OneDrive), sem tocar no conteúdo, nas datas nem nos atributos que o editor poderia mudar.</summary>
    static FileAttributes SemNuvem(FileAttributes a) => a & ~(FileAttributes)(0x00040000 | 0x00080000 | 0x00100000 | 0x00400000);

    /// <summary>Arquivos do repositório gravados desde <paramref name="desde"/> fora das pastas permitidas (tests\saida\roteiro, dados-app e
    /// agente-falso). Ficam de fora só, na raiz do repositório, o .git, o .superpowers e o .claude (relatórios, progresso e worktrees que os agentes
    /// de desenvolvimento escrevem enquanto o roteiro roda; o app nunca escreve ali), o web\paginador\node_modules e o desktop.ini do OneDrive. Nenhuma exclusão por
    /// nome em outro nível (um bin ou obj gravado durante o roteiro aparece: o tools\roteiro.ps1 publica o agente falso antes de abrir o app).</summary>
    static List<string> EscritasFora(string raiz, DateTime desde, IReadOnlyList<string> permitidas)
    {
        var achados = new List<string>();
        var pendentes = new Stack<string>([raiz]);
        // .claude na raiz: as worktrees e a memória dos agentes de desenvolvimento (outro agente pode compilar nela enquanto o roteiro roda).
        var ignoradas = new[] { Path.Combine(raiz, ".git"), Path.Combine(raiz, ".superpowers"), Path.Combine(raiz, ".claude"), Path.Combine(raiz, "web", "paginador", "node_modules") };
        while (pendentes.Count > 0)
        {
            var dir = pendentes.Pop();
            try
            {
                foreach (var sub in Directory.EnumerateDirectories(dir))
                {
                    if (ignoradas.Any(i => string.Equals(Path.GetFullPath(sub).TrimEnd('\\'), Path.GetFullPath(i).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))) continue;
                    if (permitidas.Any(pp => string.Equals(Path.GetFullPath(sub).TrimEnd('\\'), Path.GetFullPath(pp).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))) continue;
                    pendentes.Push(sub);
                }
                foreach (var f in Directory.EnumerateFiles(dir))
                    if (!Path.GetFileName(f).Equals("desktop.ini", StringComparison.OrdinalIgnoreCase) && File.GetLastWriteTimeUtc(f) >= desde)
                        achados.Add(Path.GetRelativePath(raiz, f));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
        return achados;
    }

    /// <summary>Um PDF fictício mínimo (uma página em branco com um comentário): só serve de anexo, o editor não o abre.</summary>
    static byte[] PdfFicticio(string comentario) => System.Text.Encoding.ASCII.GetBytes(
        "%PDF-1.4\n% " + new string(comentario.Select(c => c < 128 ? c : '?').ToArray()) + "\n1 0 obj<</Type/Catalog/Pages 2 0 R>>endobj\n2 0 obj<</Type/Pages/Kids[3 0 R]/Count 1>>endobj\n"
        + "3 0 obj<</Type/Page/Parent 2 0 R/MediaBox[0 0 595 842]>>endobj\ntrailer<</Root 1 0 R>>\n%%EOF\n");

    /// <summary>Copia a árvore (pastas e arquivos, ocultos inclusive) para um destino novo.</summary>
    static void CopiarArvore(string origem, string destino)
    {
        Directory.CreateDirectory(destino);
        foreach (var d in Directory.GetDirectories(origem, "*", SearchOption.AllDirectories))
            Directory.CreateDirectory(Path.Combine(destino, Path.GetRelativePath(origem, d)));
        foreach (var f in Directory.GetFiles(origem, "*", SearchOption.AllDirectories))
            File.Copy(f, Path.Combine(destino, Path.GetRelativePath(origem, f)));
    }

    /// <summary>Apaga uma árvore que o próprio roteiro criou antes (arquivos ocultos ou só-leitura inclusive).</summary>
    static void ApagarArvore(string pasta)
    {
        // A pasta fica no OneDrive: o sincronizador (ou o Explorer) pode segurar um arquivo ou uma subpasta por instantes e o Delete lança
        // "O diretório não está vazio". Tenta de novo por até ~10 s antes de desistir.
        for (var tentativa = 1; ; tentativa++)
        {
            try
            {
                if (!Directory.Exists(pasta)) return;
                foreach (var f in Directory.GetFiles(pasta, "*", SearchOption.AllDirectories))
                {
                    File.SetAttributes(f, FileAttributes.Normal);
                    File.Delete(f);
                }
                // As subpastas que o OneDrive marca (reparse point "sempre neste dispositivo") não são percorridas pelo Delete recursivo, que
                // então recusa a pasta de cima ("acesso negado"/"não está vazia"): apaga uma a uma, da mais funda para cima.
                // O OneDrive também marca essas pastas como somente leitura (e "fixadas"): o atributo sai antes de apagar cada uma.
                foreach (var d in Directory.GetDirectories(pasta, "*", SearchOption.AllDirectories).OrderByDescending(d => d.Length))
                {
                    File.SetAttributes(d, FileAttributes.Directory);
                    Directory.Delete(d, false);
                }
                File.SetAttributes(pasta, FileAttributes.Directory);
                Directory.Delete(pasta, false);
                return;
            }
            catch (Exception e) when ((e is IOException or UnauthorizedAccessException) && tentativa < 40) { Thread.Sleep(250); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                var restantes = Directory.Exists(pasta) ? string.Join(", ", Directory.GetFileSystemEntries(pasta, "*", SearchOption.AllDirectories).Take(5)) : "";
                throw new IOException($"não consegui apagar {pasta} ({e.Message}); ainda há: {restantes}", e);
            }
        }
    }

    /// <summary>Os modelos de despacho do kit, em <c>02 - MODELOS DE DOCUMENTOS</c> (caminho, tamanho e data de cada arquivo e pasta): o roteiro prova
    /// que o kit só foi lido.</summary>
    static string[] RetratoDoKit(string kit) =>
        new[] { Path.Combine(kit, "02 - MODELOS DE DOCUMENTOS") }
            .Where(Directory.Exists)
            .SelectMany(d => Directory.GetFileSystemEntries(d, "*", SearchOption.AllDirectories).Append(d))
            .Select(f =>
            {
                FileSystemInfo info = File.Exists(f) ? new FileInfo(f) : new DirectoryInfo(f);
                var tamanho = info is FileInfo fi ? fi.Length.ToString(CultureInfo.InvariantCulture) : "pasta";
                return Path.GetRelativePath(kit, f) + " | " + tamanho + " | " + info.LastWriteTimeUtc.ToString("O", CultureInfo.InvariantCulture);
            })
            .Order(StringComparer.Ordinal).ToArray();

    /// <summary>Caminho relativo → sha256 de cada arquivo da árvore (para provar que o app só leu).</summary>
    static Dictionary<string, string> FotografarArvore(string raiz) =>
        Directory.GetFiles(raiz, "*", SearchOption.AllDirectories)
            .ToDictionary(f => Path.GetRelativePath(raiz, f), f => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(f))), StringComparer.OrdinalIgnoreCase);

    /// <summary>As linhas do diário (aberto pela sessão para escrita; lido sem atrapalhar).</summary>
    static string[] LinhasDoDiario(string arquivo)
    {
        if (!File.Exists(arquivo)) return [];
        using var f = new FileStream(arquivo, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var r = new StreamReader(f);
        return r.ReadToEnd().Split('\n').Where(l => l.Trim().Length > 0).ToArray();
    }

    /// <summary>Uma trava "de outro" no formato da <see cref="Trava"/> (datas UTC com 7 casas).</summary>
    static void EscreverTrava(string caminho, string maquina, string usuario, int pid, DateTimeOffset inicio, DateTimeOffset batimento)
    {
        static string Utc(DateTimeOffset t) => t.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.fffffff'Z'", CultureInfo.InvariantCulture);
        if (File.Exists(caminho)) { File.SetAttributes(caminho, FileAttributes.Normal); File.Delete(caminho); }
        File.WriteAllText(caminho, new JsonObject { ["maquina"] = maquina, ["usuario"] = usuario, ["pid"] = pid, ["inicio_utc"] = Utc(inicio), ["batimento_utc"] = Utc(batimento) }.ToJsonString());
    }

    static int? LerPidDaTrava(string caminho)
    {
        try
        {
            using var f = new FileStream(caminho, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            return JsonNode.Parse(f)?["pid"]?.GetValue<int>();
        }
        catch (Exception e) when (e is IOException or JsonException) { return null; }
    }

    /// <summary>Centro (um pouco à esquerda, no texto) do campo <paramref name="campo"/> do item, depois de rolar até ele.</summary>
    static async Task<(double X, double Y)> PontoDoCampoAsync(MainWindow j, string item, string campo)
    {
        var achar = $"[...document.querySelectorAll('section.folha .card[data-ref=\"{item}\"] [data-campo=\"{campo}\"]')][0]";
        var ok = await Js(j, $"(() => {{ const e = {achar}; if (!e) return false; e.scrollIntoView({{ block: 'center', behavior: 'instant' }}); return true; }})()");
        if (ok.ValueKind != JsonValueKind.True) throw new InvalidOperationException($"o campo {campo} do item {item} não está nas folhas");
        await Esperar(250);
        var r = await Js(j, $"(() => {{ const r = {achar}.getBoundingClientRect(); return {{ x: r.left + Math.min(r.width / 2, 60), y: r.top + Math.min(r.height / 2, 9) }}; }})()");
        return (r.GetProperty("x").GetDouble(), r.GetProperty("y").GetDouble());
    }

    static async Task CliqueAsync(MainWindow j, (double X, double Y) ponto, int cliques = 1, string botao = "left")
    {
        var mascara = botao == "right" ? 2 : 1;
        await Cdp(j, "Input.dispatchMouseEvent", new { type = "mouseMoved", x = ponto.X, y = ponto.Y, button = "none", buttons = 0 });
        for (var n = 1; n <= cliques; n++)
        {
            await Cdp(j, "Input.dispatchMouseEvent", new { type = "mousePressed", x = ponto.X, y = ponto.Y, button = botao, buttons = mascara, clickCount = n });
            await Cdp(j, "Input.dispatchMouseEvent", new { type = "mouseReleased", x = ponto.X, y = ponto.Y, button = botao, buttons = 0, clickCount = n });
        }
        await Esperar(150);
    }

    /// <summary>Tecla pelo CDP (modificadores: 1 Alt, 2 Ctrl, 8 Shift).</summary>
    static async Task TeclaAsync(MainWindow j, string key, string code, int vk, int modificadores = 0)
    {
        await Cdp(j, "Input.dispatchKeyEvent", new { type = "rawKeyDown", key, code, windowsVirtualKeyCode = vk, nativeVirtualKeyCode = vk, modifiers = modificadores });
        await Cdp(j, "Input.dispatchKeyEvent", new { type = "keyUp", key, code, windowsVirtualKeyCode = vk, nativeVirtualKeyCode = vk, modifiers = modificadores });
    }

    /// <summary>Foco nas folhas e o teclado chegando à página: manda Shift (fora da lista de atalhos, sem efeito) até ela registrar um keydown.</summary>
    static async Task GarantirTecladoAsync(MainWindow j)
    {
        j.FocarFolhas();
        await Js(j, "window.__pmvniTeclas = 0; if (!window.__pmvniEscuta) { window.__pmvniEscuta = true; addEventListener('keydown', () => { window.__pmvniTeclas++; }, true); } 1");
        for (var k = 0; k < 40; k++)
        {
            await TeclaAsync(j, "Shift", "ShiftLeft", 16, 8);
            await Esperar(50);
            if ((await Js(j, "window.__pmvniTeclas")).GetInt32() > 0) return;
        }
        throw new InvalidOperationException("O teclado não chegou à página (40 tentativas com Shift).");
    }

    static Task Cdp(MainWindow j, string metodo, object parametros) =>
        j.NucleoWeb.CallDevToolsProtocolMethodAsync(metodo, JsonSerializer.Serialize(parametros)).AsTask();

    static async Task<bool> EsperarAteAsync(Func<Task<bool>> condicao, int ms)
    {
        var fim = DateTime.UtcNow.AddMilliseconds(ms);
        while (true)
        {
            if (await condicao()) return true;
            if (DateTime.UtcNow > fim) return false;
            await Esperar(50);
        }
    }

    static async Task<string?> EsperarValorAsync(MainWindow j, string expressao, int ms)
    {
        string? valor = null;
        await EsperarAteAsync(async () => { var v = await Js(j, expressao); valor = v.ValueKind == JsonValueKind.String ? v.GetString() : null; return valor is not null; }, ms);
        return valor;
    }

    static async Task<JsonElement> Js(MainWindow j, string expressao)
    {
        var json = await j.NucleoWeb.ExecuteScriptAsync(expressao);
        using var doc = JsonDocument.Parse(json);
        return doc.RootElement.Clone();
    }

    static Task Esperar(int ms) => Task.Delay(ms);

    static async Task CapturarWebAsync(MainWindow j, string arquivo)
    {
        using var fluxo = new InMemoryRandomAccessStream();
        await j.NucleoWeb.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, fluxo);
        fluxo.Seek(0);
        var bytes = new byte[fluxo.Size];
        await fluxo.ReadAsync(bytes.AsBuffer(), (uint)fluxo.Size, InputStreamOptions.None);
        await File.WriteAllBytesAsync(arquivo, bytes);
    }

#endif
    internal static async Task CapturarXamlAsync(FrameworkElement elemento, string arquivo)
    {
        // O Mica não entra na captura: fundo sólido do tema só durante a captura, para o texto não sumir.
        var grade = elemento as Microsoft.UI.Xaml.Controls.Grid;
        var anterior = grade?.Background;
        if (grade is not null) grade.Background = new Microsoft.UI.Xaml.Media.SolidColorBrush(elemento.ActualTheme == ElementTheme.Dark ? Windows.UI.Color.FromArgb(255, 32, 32, 32) : Windows.UI.Color.FromArgb(255, 243, 243, 243));
        var rtb = new RenderTargetBitmap();
        try { await rtb.RenderAsync(elemento); }
        finally { if (grade is not null) grade.Background = anterior; }
        var pixels = await rtb.GetPixelsAsync();
        using var fluxo = new InMemoryRandomAccessStream();
        var codificador = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, fluxo);
        codificador.SetPixelData(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied, (uint)rtb.PixelWidth, (uint)rtb.PixelHeight, 96, 96, pixels.ToArray());
        await codificador.FlushAsync();
        fluxo.Seek(0);
        var bytes = new byte[fluxo.Size];
        await fluxo.ReadAsync(bytes.AsBuffer(), (uint)fluxo.Size, InputStreamOptions.None);
        await File.WriteAllBytesAsync(arquivo, bytes);
    }

#if !PMVNI_DISTRIBUICAO
    // Grava num temporário ao lado e renomeia: quem espera pelo arquivo nunca lê JSON pela metade.
    static void Gravar(string arquivo, JsonObject dados)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(arquivo)!);
        var temporario = arquivo + ".tmp";
        File.WriteAllText(temporario, dados.ToJsonString(new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }));
        File.Move(temporario, arquivo, overwrite: true);
    }
#endif
}
