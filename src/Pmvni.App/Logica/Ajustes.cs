using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Pmvni.Agentes;
using Pmvni.Revisao;

namespace Pmvni.App;

/// <summary>Ajustes de um agente local (ChatGPT ou Claude), sem nenhum segredo: a chave de API fica só no <c>CofreChaves</c> (DPAPI), nunca aqui.</summary>
public sealed class AjustesAgente
{
    /// <summary>Entra pela conta do programa (padrão) ou pela chave de API guardada.</summary>
    public ModoAcesso Modo { get; set; } = ModoAcesso.Conta;

    /// <summary>O programa escolhido em Ajustes (ChatGPT: <c>codex.exe</c>; Claude: <c>python.exe</c>); null = o padrão, achado pelo editor.</summary>
    public string? Executavel { get; set; }

    /// <summary>A versão do aviso que o usuário aceitou (<see cref="Ajustes.VersaoAviso"/>); null = ainda não aceitou.</summary>
    public int? AvisoVersao { get; set; }

    /// <summary>Quando aceitou o aviso (UTC).</summary>
    public DateTimeOffset? AvisoEm { get; set; }

    /// <summary>O aviso vigente já foi aceito (texto novo, com versão maior, pede de novo).</summary>
    public bool AvisoAceito => AvisoVersao is { } v && v >= Ajustes.VersaoAviso;
}

/// <summary>Uma análise do Claude que seguia quando o editor fechou (desenho §12.7): a pasta do processo e a do registro da execução
/// (<c>.pmvni-ai\editor\…</c>). Ao abrir, o editor consulta a situação de cada uma.</summary>
public sealed record ExecucaoClaudePendente(string Processo, string Registro);

/// <summary>Posição e tamanho da janela ao fechar (pixels da tela), para reabrir do mesmo jeito (Ajustes › Geral).</summary>
public sealed record JanelaGuardada(int X, int Y, int Largura, int Altura, bool Maximizada)
{
    /// <summary>Tamanho plausível (um valor estragado no arquivo não abre a janela minúscula nem gigante).</summary>
    public bool Valida => Largura is >= 320 and <= 20000 && Altura is >= 240 and <= 20000;
}

/// <summary>Ajustes locais do app em <c>&lt;raiz de dados&gt;\ajustes.json</c> (nunca no pacote): módulo e aba ativos, tema, intervalo
/// do salvamento automático, marcas de revisão, recentes, pasta de processos e pasta do kit PMVNI. Arquivo ilegível vira <c>ajustes.corrompido.json</c>
/// (sem sobrescrever outro) e o app segue com o padrão; valores fora do permitido voltam ao padrão.</summary>
public sealed partial class Ajustes
{
    public const string NomeArquivo = "ajustes.json";
    public static readonly IReadOnlyList<int> Intervalos = [15, 30, 60, 120];
    public static readonly IReadOnlyList<string> Temas = ["sistema", "claro", "escuro"];
    /// <summary>O máximo padrão de recentes (Ajustes › Geral › Arquivos recentes: <see cref="OpcoesRecentes"/>).</summary>
    public const int MaxRecentes = 10;
    public static readonly IReadOnlyList<int> OpcoesRecentes = [5, 10, 20];

    // Opções da tela de Ajustes (auditoria da interface, §3.3). Cada lista tem o padrão primeiro: o comportamento de antes desta rodada.
    public static readonly IReadOnlyList<string> OpcoesAbrirEm =
        ["ultimo", .. Faixas.Disponiveis.Where(m => !Modulos.Embaixo(m)).Select(m => m.ToString())];
    public static readonly IReadOnlyList<string> OpcoesFaixaRotulos = ["automatico", "sempre", "icones"];
    public static readonly IReadOnlyList<string> OpcoesZoomInicial = ["largura", "pagina", "100"];
    public static readonly IReadOnlyList<int> OpcoesRecuperacaoDias = [30, 7, 90];
    public static readonly IReadOnlyList<string> OpcoesProcessosOrdem = ["numero", "data", "requerente"];
    public static readonly IReadOnlyList<string> OpcoesDespachosAgrupar = ["data", "processo"];
    public static readonly IReadOnlyList<string> OpcoesDespachosOrdem = ["recentes", "antigos"];
    public static readonly IReadOnlyList<string> OpcoesLegislacaoEscopo = ["lei", "todas"];
    // A página do processo (2026-11-16): como os arquivos aparecem. Não estão na tela de Ajustes: a própria página muda e lembra.
    public static readonly IReadOnlyList<string> OpcoesArquivosExibicao = ["lista", "miniaturas"];
    public static readonly IReadOnlyList<string> OpcoesArquivosAgrupar = ["etapa", "tipo", "data", "nenhum"];
    public static readonly IReadOnlyList<string> OpcoesArquivosOrdenar = ["nome", "data", "tipo"];
    public const int MaxPedidoPadrao = 2000;

    /// <summary>A versão do texto do aviso dos agentes (desenho §12.8): texto novo pede o aceite de novo.</summary>
    /// <para>3 (2026-11-28): o aviso do Claude descreve o plugin analise-claude no Claude Code com a conta Claude.</para>
    public const int VersaoAviso = 3;

    /// <summary>Os ajustes dos agentes locais (sempre todos, com o padrão no que faltar). Um <c>ajustes.json</c> antigo com o agente <c>gemini</c> (a rota
    /// que saiu do editor) é lido sem erro: esse trecho é ignorado e some na próxima gravação.</summary>
    public IReadOnlyDictionary<Provedor, AjustesAgente> Agentes { get; } = new Dictionary<Provedor, AjustesAgente>
    {
        [Provedor.ChatGpt] = new(),
        [Provedor.Claude] = new(),
        [Provedor.Antigravity] = new(),
    };

    /// <summary>A última versão vista de cada plugin do kit em Ajustes › Inteligência artificial (<c>"plugins_vistos"</c>; chave
    /// <c>chatgpt.analise</c>, <c>claude.analise</c>): quando a instalada muda, o cartão avisa "Atualizado desde a última vez".
    /// "Restaurar os ajustes" não a apaga (não é uma opção).</summary>
    public Dictionary<string, string> PluginsVistos { get; } = new(StringComparer.Ordinal);

    /// <summary>Análises iniciadas e ainda não terminadas de vez (<c>"execucoes_chatgpt"</c>, as dos dois plugins; 2026-11-17): se o editor cair ou a cota
    /// acabar, a reabertura oferece "Continuar a análise". A lista <c>"execucoes_claude"</c> do fluxo antigo é ignorada na leitura e some na próxima
    /// gravação: aquelas análises continuam no histórico, mas não são retomadas.</summary>
    public List<ExecucaoClaudePendente> ExecucoesChatGpt { get; } = new();

    public Modulo Modulo { get; set; } = Modulo.Relatorios;
    public Dictionary<Modulo, string> AbaPorModulo { get; } = new();
    /// <summary>2026-12-02: a largura de cada painel lateral ajustada pela alça (chave da AlcaDeLargura → DIPs).</summary>
    public Dictionary<string, double> LargurasPaineis { get; } = new(StringComparer.Ordinal);
    public string Tema { get; set; } = "sistema";
    public bool MicaAlt { get; set; } = true;
    public bool Animacoes { get; set; } = true;
    public bool Transparencia { get; set; } = true;
    public int Vidro { get; set; } = VidroPadrao;
    public int Desfoque { get; set; } = DesfoquePadrao;
    internal const int VidroPadrao = 100, DesfoquePadrao = 10, DesfoqueMaximo = 48;
    public int IntervaloAutosaveS { get; set; } = 30;
    public bool MarcasRevisao { get; set; } = true;
    public List<string> Recentes { get; } = new();
    // A janela pode estar com uma lista antiga. Só os arquivos que ela realmente abriu
    // desde a última gravação podem voltar ao topo da lista compartilhada.
    readonly List<(long Ordem, string Caminho)> aberturas = [];
    long ultimaAberturaGravada;
    static long ultimoInstante;
    static long InstanteRecente()
    {
        // A ordem deve valer inclusive entre duas janelas que ainda não gravaram.
        long antes, agora;
        do
        {
            antes = Interlocked.Read(ref ultimoInstante);
            agora = Math.Max(DateTime.UtcNow.Ticks, antes + 1);
        } while (Interlocked.CompareExchange(ref ultimoInstante, agora, antes) != antes);
        return agora;
    }

    int recentesMax = MaxRecentes;
    /// <summary>Quantos recentes ficam (5, 10 ou 20); diminuir corta os mais antigos.</summary>
    public int RecentesMax
    {
        get => recentesMax;
        set
        {
            if (!OpcoesRecentes.Contains(value)) throw new ArgumentOutOfRangeException(nameof(value), value, "Quantidade de recentes fora das opções.");
            recentesMax = value;
            if (Recentes.Count > value) Recentes.RemoveRange(value, Recentes.Count - value);
            if (aberturas.Count > value) aberturas.RemoveRange(value, aberturas.Count - value);
        }
    }

    /// <summary>Ao abrir o editor: <c>ultimo</c> (o módulo usado por último, padrão) ou o nome de um módulo.</summary>
    public string AbrirEm { get; set; } = "ultimo";
    /// <summary>Reabrir a janela com a posição e o tamanho de quando fechou (desligado: 1600 x 1000, como sempre).</summary>
    public bool LembrarJanela { get; set; }
    public bool AnteciparSites { get; set; }
    public bool IniciarCorreio { get; set; } = true;
    public bool IniciarWhatsApp { get; set; } = true;
    public bool VisualWhatsApp { get; set; } = true;
    public bool PreviaWhatsApp { get; set; } = true;
    public JanelaGuardada? Janela { get; set; }
    /// <summary>Rótulos da faixa: <c>automatico</c> (só ícones abaixo de 1000 px), <c>sempre</c> ou <c>icones</c>.</summary>
    public string FaixaRotulos { get; set; } = "automatico";
    /// <summary>O trilho inicia só com ícones. O botão no alto alterna a exibição dos nomes.</summary>
    public bool TrilhoExpandido { get; set; }
    /// <summary>Avisos de layout: <c>indicador</c> no rodapé ou <c>faixas</c> no topo (<see cref="global::Pmvni.App.AvisosLayout.Modos"/>).</summary>
    public string AvisosLayout { get; set; } = global::Pmvni.App.AvisosLayout.ModoPadrao;
    /// <summary>Zoom ao abrir um relatório: <c>largura</c> (cabe na janela, no máximo 100 %), <c>pagina</c> ou <c>100</c>.</summary>
    public string ZoomInicial { get; set; } = "100";
    /// <summary>Abrir o painel lateral e as Propriedades como ficaram da última vez (desligado: os dois abertos, como sempre).</summary>
    public bool LembrarPaineis { get; set; }
    public bool PainelLateral { get; set; } = true;
    public bool PainelPropriedades { get; set; } = true;
    /// <summary>Por quantos dias a pasta de recuperação guarda o que não foi gravado (7, 30 ou 90).</summary>
    public int RecuperacaoDias { get; set; } = 30;
    public string ProcessosOrdem { get; set; } = "numero";
    public string DespachosAgrupar { get; set; } = "data";
    public string DespachosOrdem { get; set; } = "recentes";
    /// <summary>Os arquivos do processo em <c>lista</c> (três colunas) ou em <c>miniaturas</c> (grade com a prévia, como o Explorador).</summary>
    public string ArquivosExibicao { get; set; } = "lista";
    /// <summary>Agrupar os arquivos do processo por <c>etapa</c> (a pasta), <c>tipo</c>, <c>data</c> ou <c>nenhum</c>.</summary>
    public string ArquivosAgrupar { get; set; } = "etapa";
    /// <summary>Ordenar os arquivos do processo por <c>nome</c>, <c>data</c> ou <c>tipo</c>.</summary>
    public string ArquivosOrdenar { get; set; } = "nome";
    public bool ArquivosDecrescente { get; set; }
    /// <summary>O soffice do LibreOffice escolhido em Ajustes; null = o editor acha sozinho.</summary>
    public string? Soffice { get; set; }
    public bool DespachoAbrirPdf { get; set; }
    /// <summary>Acompanhamento de processos: preencher sozinho o local e o autor do projeto vazios (relatórios, consulta QGIS, pranchas).</summary>
    public bool AcompanhamentoDetectar { get; set; } = true;

    /// <summary>De onde vem o certificado da assinatura digital dos despachos (Ajustes › Profissional e assinatura › Assinatura digital, 2026-11-16):
    /// <c>nenhuma</c> (padrão: o PDF sai sem assinatura), <c>arquivo</c> (.pfx/.p12, em <see cref="AssinaturaArquivo"/>) ou <c>windows</c>
    /// (repositório do Windows, token ou cartão; em <see cref="AssinaturaImpressaoDigital"/>). Nenhuma senha fica aqui: a que o usuário
    /// pede para lembrar vai, cifrada, para o <c>CofreSenhaCertificado</c>.</summary>
    public string AssinaturaOrigem { get; set; } = "nenhuma";
    public static readonly IReadOnlyList<string> OpcoesAssinaturaOrigem = ["nenhuma", "arquivo", "windows"];
    /// <summary>O arquivo do certificado (.pfx ou .p12); só vale com <see cref="AssinaturaOrigem"/> = <c>arquivo</c>.</summary>
    public string? AssinaturaArquivo { get; set; }
    /// <summary>A impressão digital (SHA-1) do certificado do repositório do Windows; só vale com <c>windows</c>.</summary>
    public string? AssinaturaImpressaoDigital { get; set; }
    /// <summary>Guardar a senha do arquivo, cifrada (DPAPI), para não pedi-la a cada assinatura. Padrão: pedir sempre.</summary>
    public bool MostrarCertificadoDespacho { get; set; } = true;
    public bool MostrarCertificadoCarimbo { get; set; } = true;
    public bool AssinaturaLembrarSenha { get; set; }

    /// <summary>Profissional responsável (2026-11-17): nome, profissão, registro (CAU/CREA) e matrícula que assinam despachos e relatórios.
    /// Vazios = o texto dos modelos do kit.</summary>
    public string? ProfissionalNome { get; set; }
    public string? ProfissionalProfissao { get; set; }
    public string? ProfissionalRegistro { get; set; }
    public string? ProfissionalMatricula { get; set; }

    public Pmvni.Composicao.Profissional Profissional => new(ProfissionalNome, ProfissionalProfissao, ProfissionalRegistro, ProfissionalMatricula);

    /// <summary>Há um certificado escolhido: os despachos saem assinados.</summary>
    public bool AssinaturaConfigurada => AssinaturaOrigem switch
    {
        "arquivo" => !string.IsNullOrWhiteSpace(AssinaturaArquivo),
        "windows" => !string.IsNullOrWhiteSpace(AssinaturaImpressaoDigital),
        _ => false,
    };

    /// <summary>O que identifica o certificado escolhido (o caminho do arquivo ou a impressão digital): a senha lembrada vale só para ele.</summary>
    public string AssinaturaIdentidade => AssinaturaOrigem switch
    {
        "arquivo" => AssinaturaArquivo ?? "",
        "windows" => AssinaturaImpressaoDigital ?? "",
        _ => "",
    };

    /// <summary>Escolhe o certificado (ou nenhum, com <paramref name="origem"/> = <c>nenhuma</c>); os campos da outra origem são limpos.</summary>
    public void DefinirAssinatura(string origem, string? valor)
    {
        if (!OpcoesAssinaturaOrigem.Contains(origem)) throw new ArgumentOutOfRangeException(nameof(origem), origem, "Origem do certificado desconhecida.");
        var limpo = string.IsNullOrWhiteSpace(valor) ? null : valor.Trim();
        AssinaturaOrigem = limpo is null ? "nenhuma" : origem;
        AssinaturaArquivo = AssinaturaOrigem == "arquivo" ? limpo : null;
        AssinaturaImpressaoDigital = AssinaturaOrigem == "windows" ? CertificadoDigital.Limpar(limpo!) : null;
        if (AssinaturaOrigem != "arquivo") AssinaturaLembrarSenha = false;
    }
    /// <summary>Alvo da pesquisa ao abrir uma lei: <c>lei</c> (Nesta lei) ou <c>todas</c>.</summary>
    public string LegislacaoEscopo { get; set; } = "lei";
    string pedidoPadrao = "";
    public string PluginDaAnalise { get; set; } = "chatgpt";
    public string RotaCodex { get; set; } = "openai";

    /// <summary>O texto que já vem na caixa do Novo relatório (até <see cref="MaxPedidoPadrao"/> caracteres).</summary>
    public string PedidoPadrao
    {
        get => pedidoPadrao;
        set => pedidoPadrao = value is null ? "" : value.Length > MaxPedidoPadrao ? value[..MaxPedidoPadrao] : value;
    }
    public bool ConfirmarCancelar { get; set; } = true;
    /// <summary>Provedor, modelo e esforço independentes das páginas CAD e PDF.</summary>
    public string ModeloCad { get; set; } = ModeloPrancha.Padrao;
    public string ModeloPdf { get; set; } = ModeloPrancha.Padrao;
    /// <summary>Ajustes › Inteligência artificial › Modelos de IA (2026-11-17): a IA da revisão e dos ajustes (<c>ia_revisao_fonte</c>):
    /// <see cref="EscolhaIa.Automatico"/> ("Escolha por mim") ou uma <see cref="FonteIa"/> (<see cref="FontesIa.Valor"/>).</summary>
    public string IaRevisaoFonte { get; set; } = EscolhaIa.Automatico;
    /// <summary>O modelo e o nível escolhidos em cada fonte (<c>ia_modelos</c>). Sem escolha guardada, o padrão (<see cref="EscolhaIa.Padrao"/>);
    /// o Codex herda a escolha antiga de <c>ia_ajuste_modelo</c>/<c>ia_ajuste_esforco</c>.</summary>
    public Dictionary<FonteIa, ModeloEscolhido> IaModelos { get; } = FontesIa.Todas.ToDictionary(f => f, EscolhaIa.Padrao);
    public bool ConfirmarFechar { get; set; } = true;
    /// <summary>Ajustes › Sistema › Atualizações: procurar e instalar versões novas sozinho (a cada 15 min, pelo GitHub).</summary>
    public bool AtualizarAutomaticamente { get; set; } = true;

    /// <summary>O módulo mostrado ao abrir o editor: o lembrado (<see cref="Modulo"/>) com "Último usado", senão o escolhido.</summary>
    public Modulo ModuloAoAbrir() =>
        AbrirEm != "ultimo" && Enum.TryParse<Modulo>(AbrirEm, out var m) && Enum.IsDefined(m) ? m : Modulo;

    /// <summary>"Limpar lista" de Arquivo › Recentes.</summary>
    public long RecentesLimposEmUtc { get; private set; }
    public void LimparRecentes()
    {
        Recentes.Clear();
        aberturas.Clear();
        RecentesLimposEmUtc = InstanteRecente();
    }

    /// <summary>"Restaurar os ajustes": todas as opções da tela voltam ao padrão. Ficam os recentes, os ajustes dos agentes (modo, programa,
    /// aviso aceito; a chave de API nem está aqui), as análises em andamento e o módulo/aba lembrados.</summary>
    public void RestaurarPadrao()
    {
        var p = new Ajustes();
        Tema = p.Tema;
        MicaAlt = p.MicaAlt;
        Animacoes = p.Animacoes;
        Transparencia = p.Transparencia;
        Vidro = p.Vidro;
        Desfoque = p.Desfoque;
        IntervaloAutosaveS = p.IntervaloAutosaveS;
        MarcasRevisao = p.MarcasRevisao;
        PastaProcessos = null;
        PastaKit = null;
        // A restauração preserva a lista. Só reduza o limite quando todos os arquivos ainda couberem.
        if (Recentes.Count <= p.RecentesMax) RecentesMax = p.RecentesMax;
        AbrirEm = p.AbrirEm;
        LembrarJanela = p.LembrarJanela;
        AnteciparSites = p.AnteciparSites;
        IniciarCorreio = p.IniciarCorreio;
        IniciarWhatsApp = p.IniciarWhatsApp;
        VisualWhatsApp = p.VisualWhatsApp;
        Janela = null;
        // PreviaWhatsApp é uma escolha de privacidade e fica preservada na restauração.
        FaixaRotulos = p.FaixaRotulos;
        TrilhoExpandido = p.TrilhoExpandido;
        AvisosLayout = p.AvisosLayout;
        ZoomInicial = p.ZoomInicial;
        ListaSecoes = p.ListaSecoes;
        AcompanhamentoResumo = p.AcompanhamentoResumo;
        AcompanhamentoLarguras.Clear();
        AcompanhamentoClassificacao = null;
        AcompanhamentoDecrescente = false;
        DefinirOrdemAcompanhamento([]);
        AcompanhamentoColunasExibidas.Clear();
        AcompanhamentoColunasOcultas.Clear();
        LembrarPaineis = p.LembrarPaineis;
        PainelLateral = p.PainelLateral;
        PainelPropriedades = p.PainelPropriedades;
        RecuperacaoDias = p.RecuperacaoDias;
        ProcessosOrdem = p.ProcessosOrdem;
        DespachosAgrupar = p.DespachosAgrupar;
        DespachosOrdem = p.DespachosOrdem;
        ArquivosExibicao = p.ArquivosExibicao;
        ArquivosAgrupar = p.ArquivosAgrupar;
        ArquivosOrdenar = p.ArquivosOrdenar;
        ArquivosDecrescente = p.ArquivosDecrescente;
        Soffice = null;
        DespachoAbrirPdf = p.DespachoAbrirPdf;
        AcompanhamentoDetectar = p.AcompanhamentoDetectar;
        MostrarCertificadoDespacho = p.MostrarCertificadoDespacho;
        MostrarCertificadoCarimbo = p.MostrarCertificadoCarimbo;
        DefinirAssinatura("nenhuma", null);
        LegislacaoEscopo = p.LegislacaoEscopo;
        PluginDaAnalise = p.PluginDaAnalise;
        RotaCodex = p.RotaCodex;
        PedidoPadrao = p.PedidoPadrao;
        ConfirmarCancelar = p.ConfirmarCancelar;
        ModeloCad = p.ModeloCad;
        ModeloPdf = p.ModeloPdf;
        IaRevisaoFonte = p.IaRevisaoFonte;
        foreach (var f in FontesIa.Todas) IaModelos[f] = p.IaModelos[f];
        ConfirmarFechar = p.ConfirmarFechar;
        AtualizarAutomaticamente = p.AtualizarAutomaticamente;
    }
    /// <summary>A pasta de processos escolhida em Ajustes; null = a padrão (<see cref="PastaProcessosPadrao"/>).</summary>
    public string? PastaProcessos { get; set; }

    /// <summary>A pasta de processos do usuário neste computador (<c>%OneDriveConsumer%\PMVNI\SIDNEY JUNIOR\PROCESSOS</c>).</summary>
    public static string PastaProcessosPadrao { get; } =
        Path.Combine(Environment.GetEnvironmentVariable("OneDriveConsumer") ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "OneDrive"), "PMVNI", "SIDNEY JUNIOR", "PROCESSOS");

    /// <summary>A pasta que Processos e Despachos leem: a escolhida em Ajustes ou, sem escolha, a padrão.</summary>
    public string PastaProcessosEfetiva => string.IsNullOrWhiteSpace(PastaProcessos) ? PastaProcessosPadrao : PastaProcessos;

    /// <summary>A pasta do kit PMVNI escolhida em Ajustes (de onde os modelos de despacho são lidos, no lugar); null = a padrão.</summary>
    public string? PastaKit { get; set; }

    // pasta_qgis já existia em perfis antigos e continua guardando a escolha alternativa.
    public string? PastaQgis { get; set; }
    public string? PastaQgisRede { get; set; }
    public string? PastaAlfrescoRede { get; set; }
    public string? PastaAlfrescoAlternativa { get; set; }

    const string KitCompartilhado = @"\\srv-fileserver.PMVNI.PREF\pmvni\Obras\Engenharia\KIT DE TREINAMENTO DE IA (PMVNI)";
    const string QgisNoKit = @"05 - GEOPROCESSAMENTO (QGIS, LOTEAMENTOS, ZONEAMENTO)\2 - QGIS";
    const string AlfrescoNoKit = @"04 - BASES DO MUNICIPIO\ALFRESCO - DIGITALIZADOS - BASE DE PROCESSOS";

    public string RedeQgisConfigurada => PastaQgisRede ?? Path.Combine(KitCompartilhado, QgisNoKit);
    public PastasDaBase PastasQgis => new(RedeQgisConfigurada,
        PastaQgis ?? Path.Combine(PastaKitEfetiva, QgisNoKit));
    public PastasDaBase PastasAlfresco => new(PastaAlfrescoRede ?? Path.Combine(KitCompartilhado, AlfrescoNoKit),
        PastaAlfrescoAlternativa ?? Path.Combine(PastaKitEfetiva, AlfrescoNoKit));

    public Task<string?> ResolverPastaQgisAsync() => PastasQgis.ResolverAsync(Pmvni.Imoveis.FontesQgis.TemFonteQgis);
    public Task<string?> ResolverPastaQgisAnaliseAsync() => PastasQgis.ResolverAsync(Pmvni.Imoveis.FontesQgis.TemFonteParaAnalise);
    public Task<string?> ResolverPastaAlfrescoAsync() => PastasAlfresco.ResolverAsync();
    public Task<string?> ResolverArquivoAlfrescoAsync(string relativo) => PastasAlfresco.ResolverArquivoAsync(relativo);

    // O perfil de ensaio não deve cair nas fontes reais enquanto a janela ainda está abrindo.
    // Cada cenário pode indicar sua própria amostra depois desta inicialização.
    internal void IsolarFontesDeTeste(string raiz)
    {
        PastaProcessos = Path.Combine(raiz, "processos");
        PastaQgisRede = PastaQgis = Path.Combine(raiz, "qgis");
        PastaAlfrescoRede = PastaAlfrescoAlternativa = Path.Combine(raiz, "alfresco");
    }

    /// <summary>A planilha de acompanhamento de processos (.xlsx no modelo padrão, 2026-11-17), escolhida em Ajustes › Pastas e fontes de dados ou
    /// pelo "Importar planilha" do módulo. Tudo o que muda no app é gravado nela.</summary>
    public string? PlanilhaAcompanhamento { get; set; }

    /// <summary>A aba da planilha de acompanhamento que o app mostra e grava (pelo nome; null = a primeira). Guardada na primeira leitura,
    /// para que reordenar as abas no Excel não troque a aba sem aviso.</summary>
    public string? PlanilhaAba { get; set; }

    /// <summary>2026-12-04 (ligação do e-mail com o processo): a última subpasta escolhida em "Salvar no processo" (relativa à pasta do
    /// processo, por exemplo <c>DOCUMENTOS</c>), já marcada na próxima vez; vale para todos os processos.</summary>
    public string? CorreioUltimaSubpasta { get; set; }

    /// <summary>O resumo por status do Acompanhamento aparece (o botão "Resumo"); lembrado entre um uso e outro.</summary>
    public bool AcompanhamentoResumo { get; set; } = true;

    /// <summary>Larguras das colunas do Acompanhamento que o usuário arrastou, pelo título normalizado da coluna (as outras ficam no padrão).</summary>
    public Dictionary<string, double> AcompanhamentoLarguras { get; } = new(StringComparer.Ordinal);

    public string? AcompanhamentoClassificacao { get; set; }
    public bool AcompanhamentoDecrescente { get; set; }
    public List<string> AcompanhamentoColunasOrdem { get; private set; } = [];
    // Perfis anteriores ao novo padrão não têm a indicação de um arraste posterior à atualização.
    public bool AcompanhamentoOrdemPersonalizada { get; private set; }

    /// <summary>Conserva no fim as colunas ocultas ou de outra aba. A lista vazia restaura a ordem padrão.</summary>
    public void DefinirOrdemAcompanhamento(IReadOnlyList<string> visiveis)
    {
        AcompanhamentoOrdemPersonalizada = visiveis.Count > 0;
        AcompanhamentoColunasOrdem = visiveis.Count == 0 ? [] : [.. visiveis, .. AcompanhamentoColunasOrdem.Except(visiveis)];
    }

    /// <summary>Visualizador QGIS (28/11/2026): a cor escolhida para cada camada (#rrggbb) e a ordem das camadas (de cima para baixo).</summary>
    public Dictionary<string, string> VisorCores { get; } = new(StringComparer.Ordinal);
    public List<string> VisorOrdem { get; } = [];
    public List<string> AcompanhamentoColunasExibidas { get; } = [];
    public List<string> AcompanhamentoColunasOcultas { get; } = [];

    /// <summary>A lista de seções do editor: "compacta" (uma linha por item, a situação como bolinha) ou "confortavel" (título em até
    /// duas linhas e a etiqueta da situação embaixo).</summary>
    public string ListaSecoes { get; set; } = "compacta";
    public static readonly IReadOnlyList<string> OpcoesListaSecoes = ["compacta", "confortavel"];

    /// <summary>As leis marcadas com a estrela na Legislação (ids dos anexos), na ordem em que foram marcadas.</summary>
    public List<string> LeisFavoritas { get; } = [];

    /// <summary>O kit PMVNI neste computador (<c>%OneDriveConsumer%\PMVNI\SIDNEY JUNIOR\KIT DE TREINAMENTO DE IA (PMVNI)</c>).</summary>
    public static string PastaKitPadrao
    {
        get
        {
            // A instalação da estação não participa de um perfil de teste ou de recuperação isolado.
            var dados = Environment.GetEnvironmentVariable("PMVNI_DADOS_DIR");
            var config = Path.Combine(string.IsNullOrWhiteSpace(dados)
                ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "PMVNI")
                : dados, "instalacao.json");
            try
            {
                if (File.Exists(config) && Texto(LerObjeto(config), "kit_root") is { } kit && !string.IsNullOrWhiteSpace(kit))
                    return kit;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException) { }
            return Path.Combine(Environment.GetEnvironmentVariable("OneDriveConsumer") ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "OneDrive"), "PMVNI", "SIDNEY JUNIOR", "KIT DE TREINAMENTO DE IA (PMVNI)");
        }
    }

    /// <summary>O kit que o Novo despacho lê: <c>PMVNI_KIT_RAIZ</c> (testes) se definida, senão a escolhida em Ajustes, senão a padrão.</summary>
    public string PastaKitEfetiva =>
        Environment.GetEnvironmentVariable("PMVNI_KIT_RAIZ") is { } env && !string.IsNullOrWhiteSpace(env) ? env
        : string.IsNullOrWhiteSpace(PastaKit) ? PastaKitPadrao : PastaKit;

    /// <summary>Chaves que o app deixou de usar de propósito: saem do arquivo na próxima gravação (as desconhecidas, não).</summary>
    static readonly HashSet<string> Aposentadas = new(StringComparer.Ordinal)
    {
        "pasta_legislacao", "execucoes_claude", "processos_pastas", "ia_ajuste_modelo", "ia_ajuste_esforco",
    };
    static readonly JsonSerializerOptions OpcoesGravacao = new() { WriteIndented = true };

    // Sem esta verificação, chaves duplicadas só falham quando o JsonObject materializa o dicionário.
    static JsonObject LerObjeto(string arquivo) =>
        JsonNode.Parse(File.ReadAllText(arquivo), documentOptions: new JsonDocumentOptions { AllowDuplicateProperties = false })
            as JsonObject ?? throw new JsonException("não é um objeto");

    // Antivírus, indexador ou OneDrive podem segurar o arquivo por um instante, inclusive durante a leitura.
    static void RepetirSeOcupado(Action executar)
    {
        for (var tentativa = 1; ; tentativa++)
        {
            try { executar(); return; }
            catch (Exception e) when (tentativa < 5 && e is IOException or UnauthorizedAccessException)
            {
                Thread.Sleep(50 * tentativa);
            }
        }
    }

    /// <summary>Uma cor #rrggbb (em minúsculas), ou null se não for uma.</summary>
    public static string? CorDoVisor(string? cor) =>
        cor is { Length: 7 } && cor[0] == '#' && cor.Skip(1).All(Uri.IsHexDigit) ? cor.ToLowerInvariant() : null;

    public static Ajustes Carregar(string raizDados)
    {
        var arquivo = Path.Combine(raizDados, NomeArquivo);
        if (!File.Exists(arquivo)) return ComOrigem(new Ajustes(), arquivo);
        Ajustes? resultado = null;
        try { RepetirSeOcupado(() => resultado = LerAjustes(LerObjeto(arquivo))); }
        // Um escape Unicode incompleto só é detectado quando o texto é lido.
        catch (Exception e) when (e is JsonException or InvalidOperationException)
        {
            File.Move(arquivo, ArquivoGerado.Caminho(NomesArquivo.Livre(raizDados, "ajustes.corrompido.json")));
        }
        return ComOrigem(resultado ?? new Ajustes(), arquivo);
    }

    // A consulta do atualizador não deve migrar nem mover um perfil em uso.
    internal static IReadOnlyList<ExecucaoClaudePendente> ExecucoesDoPerfil(string raizDados)
    {
        var arquivo = Path.Combine(raizDados, NomeArquivo);
        if (!File.Exists(arquivo)) return [];
        IReadOnlyList<ExecucaoClaudePendente> execucoes = [];
        RepetirSeOcupado(() => execucoes = LerAjustes(LerObjeto(arquivo)).ExecucoesChatGpt);
        return execucoes;
    }

    static Ajustes ComOrigem(Ajustes ajustes, string arquivo)
    {
        ajustes.perfil = Path.GetFullPath(arquivo);
        ajustes.locais = ajustes.DadosParaGravacao();
        return ajustes;
    }

    static Ajustes LerAjustes(JsonObject j)
    {
        var a = new Ajustes();
        if (Texto(j, "modulo") is { } m && Enum.TryParse<Modulo>(m, out var modulo) && Enum.IsDefined(modulo)) a.Modulo = modulo;
        if (j["aba_por_modulo"] is JsonObject abas)
            foreach (var (chave, valor) in abas)
                if (Enum.TryParse<Modulo>(chave, out var mm) && Enum.IsDefined(mm) && valor is JsonValue v && v.TryGetValue<string>(out var aba))
                    a.AbaPorModulo[mm] = aba;
        if (j["larguras_paineis"] is JsonObject larguras)
            foreach (var (chave, valor) in larguras)
                if (valor is JsonValue lv && lv.TryGetValue<double>(out var largura) && largura is >= 80 and <= 2000) a.LargurasPaineis[chave] = largura;
        if (Texto(j, "tema") is { } t && Temas.Contains(t)) a.Tema = t;
        if (Inteiro(j, "vidro") is int vidro && vidro is >= 0 and <= 100) a.Vidro = vidro;
        if (Inteiro(j, "desfoque") is int raio && raio is >= 0 and <= DesfoqueMaximo) a.Desfoque = raio;
        if (j["intervalo_autosave_s"] is JsonValue iv && iv.TryGetValue<int>(out var s) && Intervalos.Contains(s)) a.IntervaloAutosaveS = s;
        if (j["marcas_revisao"] is JsonValue mv && mv.TryGetValue<bool>(out var marcas)) a.MarcasRevisao = marcas;
        if (j["recentes_limpos_utc"] is JsonValue corte && corte.TryGetValue<long>(out var instante)
            && instante >= 0 && instante <= DateTime.MaxValue.Ticks) a.RecentesLimposEmUtc = instante;
        if (j["recentes_max"] is JsonValue rm && rm.TryGetValue<int>(out var max) && OpcoesRecentes.Contains(max)) a.recentesMax = max;
        if (j["recentes"] is JsonArray rec)
            foreach (var r in rec)
            {
                if (a.Recentes.Count == a.recentesMax) break;
                if (r is JsonValue rv && rv.TryGetValue<string>(out var c) && !string.IsNullOrWhiteSpace(c)
                    && !a.Recentes.Contains(c, StringComparer.OrdinalIgnoreCase)) a.Recentes.Add(c);
            }
        LerOpcoes(j, a);
        a.PastaProcessos = Texto(j, "pasta_processos");
        a.PastaKit = Texto(j, "pasta_kit");
        // Uma origem vazia deve usar a pasta padrão, sem resolver arquivos na pasta de trabalho.
        string? PastaDaBase(string chave)
        {
            var pasta = Texto(j, chave);
            return string.IsNullOrWhiteSpace(pasta) ? null : pasta;
        }
        a.PastaQgis = PastaDaBase("pasta_qgis");
        a.PastaQgisRede = PastaDaBase("pasta_qgis_rede");
        a.PastaAlfrescoRede = PastaDaBase("pasta_alfresco_rede");
        a.PastaAlfrescoAlternativa = PastaDaBase("pasta_alfresco_alternativa");
        if (!j.ContainsKey("pasta_qgis_rede") && a.PastaQgis is { } antiga &&
            CaminhoCompartilhado.Obter(antiga) is { } rede)
        {
            a.PastaQgisRede = rede;
            a.PastaQgis = null;
        }
        a.PlanilhaAcompanhamento = Texto(j, "planilha_acompanhamento");
        a.AcompanhamentoClassificacao = Texto(j, "acompanhamento_classificacao");
        a.AcompanhamentoDecrescente = j["acompanhamento_decrescente"] is JsonValue sentido && sentido.TryGetValue<bool>(out var decrescente) && decrescente;
        a.PlanilhaAba = Texto(j, "planilha_aba");
        a.CorreioUltimaSubpasta = Texto(j, "correio_ultima_subpasta");
        if (j["acompanhamento_resumo"] is JsonValue jr && jr.TryGetValue<bool>(out var resumo)) a.AcompanhamentoResumo = resumo;
        if (j["acompanhamento_larguras"] is JsonObject larg)
            foreach (var (k, v) in larg)
                if (k is { Length: > 0 and <= 128 } && v is JsonValue lv && lv.TryGetValue<double>(out var w) && w is >= 40 and <= 1200) a.AcompanhamentoLarguras[k] = w;
        if (j["visor_cores"] is JsonObject cores)
            foreach (var (k, v) in cores)
                if (k is { Length: > 0 and <= 64 } && v is JsonValue cv && cv.TryGetValue<string>(out var cor) && CorDoVisor(cor) is { } valida) a.VisorCores[k] = valida;
        if (j["visor_ordem"] is JsonArray ordemVisor)
            foreach (var valor in ordemVisor.OfType<JsonValue>())
                if (valor.TryGetValue<string>(out var id) && id is { Length: > 0 and <= 64 } && !a.VisorOrdem.Contains(id)) a.VisorOrdem.Add(id);
        if (j["acompanhamento_colunas_ordem"] is JsonArray ordem)
            foreach (var valor in ordem.OfType<JsonValue>())
                if (valor.TryGetValue<string>(out var chave) && chave is { Length: > 0 and <= 128 } && !a.AcompanhamentoColunasOrdem.Contains(chave)) a.AcompanhamentoColunasOrdem.Add(chave);
        a.AcompanhamentoOrdemPersonalizada = a.AcompanhamentoColunasOrdem.Count > 0 &&
            j["acompanhamento_ordem_personalizada"] is JsonValue personalizada && personalizada.TryGetValue<bool>(out var movida) && movida;
        if (j["acompanhamento_colunas_exibidas"] is JsonArray exibidas)
            foreach (var valor in exibidas.OfType<JsonValue>())
                if (valor.TryGetValue<string>(out var chave) && chave is { Length: > 0 and <= 128 } && !a.AcompanhamentoColunasExibidas.Contains(chave)) a.AcompanhamentoColunasExibidas.Add(chave);
        if (j["acompanhamento_colunas_ocultas"] is JsonArray ocultas)
            foreach (var o in ocultas)
                if (o is JsonValue ov && ov.TryGetValue<string>(out var oculta) && oculta is { Length: > 0 and <= 128 } && !a.AcompanhamentoColunasOcultas.Contains(oculta)) a.AcompanhamentoColunasOcultas.Add(oculta);
        if (Texto(j, "lista_secoes") is { } ls && OpcoesListaSecoes.Contains(ls)) a.ListaSecoes = ls;
        if (j["leis_favoritas"] is JsonArray fav)
            foreach (var f in fav)
                if (f is JsonValue fv && fv.TryGetValue<string>(out var id) && id is { Length: > 0 and <= 128 } && !a.LeisFavoritas.Contains(id)) a.LeisFavoritas.Add(id);
        if (j["agentes"] is JsonObject agentes)
            foreach (var p in Enum.GetValues<Provedor>())
                if (agentes[Provedores.Sufixo(p)] is JsonObject o) LerAgente(o, a.Agentes[p]);
        if (j["plugins_vistos"] is JsonObject vistos)
            foreach (var (chave, valor) in vistos)
                if (valor is JsonValue vv && vv.TryGetValue<string>(out var versao) && versao is { Length: > 0 and <= 64 } && chave.Length <= 64) a.PluginsVistos[chave] = versao;
        if (j["execucoes_chatgpt"] is JsonArray execucoesG)
            foreach (var e in execucoesG)
                if (e is JsonObject eo && Texto(eo, "processo") is { Length: > 0 } processo && Texto(eo, "registro") is { Length: > 0 } registro)
                    a.ExecucoesChatGpt.Add(new ExecucaoClaudePendente(processo, registro));
        return a;
    }

    /// <summary>Põe o arquivo no topo dos recentes (sem repetir, ignorando maiúsculas; no máximo <see cref="MaxRecentes"/>).</summary>
    public void AdicionarRecente(string caminho)
    {
        if (string.IsNullOrWhiteSpace(caminho)) return;
        Recentes.RemoveAll(r => string.Equals(r, caminho, StringComparison.OrdinalIgnoreCase));
        Recentes.Insert(0, caminho);
        if (Recentes.Count > recentesMax) Recentes.RemoveRange(recentesMax, Recentes.Count - recentesMax);
        aberturas.RemoveAll(a => string.Equals(a.Caminho, caminho, StringComparison.OrdinalIgnoreCase));
        aberturas.Insert(0, (InstanteRecente(), caminho));
        if (aberturas.Count > recentesMax) aberturas.RemoveAt(recentesMax);
    }

    /// <summary>Os recentes que ainda existem, do mais novo ao mais antigo: o que sumiu não aparece (nada fica desabilitado). A lista
    /// guardada não muda: um arquivo numa unidade que está fora do ar pode voltar.</summary>
    public IReadOnlyList<string> RecentesExistentes() => Recentes.Where(r => File.Exists(r)).ToList();

    JsonObject DadosParaGravacao()
    {
        var abas = new JsonObject();
        foreach (var (m, aba) in AbaPorModulo.OrderBy(p => p.Key)) abas[m.ToString()] = aba;
        var larguras = new JsonObject();
        foreach (var (chave, largura) in LargurasPaineis.OrderBy(p => p.Key, StringComparer.Ordinal)) larguras[chave] = Math.Round(largura);
        return new JsonObject
        {
            ["modulo"] = Modulo.ToString(),
            ["aba_por_modulo"] = abas,
            ["larguras_paineis"] = larguras,
            ["tema"] = Tema,
            ["mica_alt"] = MicaAlt,
            ["animacoes"] = Animacoes,
            ["transparencia"] = Transparencia,
            ["vidro"] = Vidro,
            ["desfoque"] = Desfoque,
            ["intervalo_autosave_s"] = IntervaloAutosaveS,
            ["marcas_revisao"] = MarcasRevisao,
            ["recentes_limpos_utc"] = RecentesLimposEmUtc,
            ["recentes_max"] = recentesMax,
            ["recentes"] = new JsonArray(Recentes.Take(recentesMax).Select(r => (JsonNode)r).ToArray()),
            ["pasta_processos"] = PastaProcessos,
            ["pasta_kit"] = PastaKit,
            ["pasta_qgis"] = PastaQgis,
            ["pasta_qgis_rede"] = PastaQgisRede,
            ["pasta_alfresco_rede"] = PastaAlfrescoRede,
            ["pasta_alfresco_alternativa"] = PastaAlfrescoAlternativa,
            ["planilha_acompanhamento"] = PlanilhaAcompanhamento,
            ["planilha_aba"] = PlanilhaAba,
            ["correio_ultima_subpasta"] = CorreioUltimaSubpasta,
            ["acompanhamento_resumo"] = AcompanhamentoResumo,
            ["acompanhamento_larguras"] = new JsonObject(AcompanhamentoLarguras.OrderBy(p => p.Key, StringComparer.Ordinal).Select(p => KeyValuePair.Create(p.Key, (JsonNode?)Math.Round(p.Value)))),
            ["acompanhamento_classificacao"] = AcompanhamentoClassificacao,
            ["acompanhamento_decrescente"] = AcompanhamentoDecrescente,
            ["acompanhamento_colunas_ordem"] = new JsonArray(AcompanhamentoColunasOrdem.Select(c => (JsonNode)c).ToArray()),
            ["acompanhamento_ordem_personalizada"] = AcompanhamentoOrdemPersonalizada,
            ["visor_cores"] = new JsonObject(VisorCores.Where(p => CorDoVisor(p.Value) is not null).OrderBy(p => p.Key, StringComparer.Ordinal)
                .Select(p => KeyValuePair.Create(p.Key, (JsonNode?)CorDoVisor(p.Value)))),
            ["visor_ordem"] = new JsonArray(VisorOrdem.Distinct(StringComparer.Ordinal).Select(c => (JsonNode)c).ToArray()),
            ["acompanhamento_colunas_exibidas"] = new JsonArray(AcompanhamentoColunasExibidas.Select(c => (JsonNode)c).ToArray()),
            ["acompanhamento_colunas_ocultas"] = new JsonArray(AcompanhamentoColunasOcultas.Select(c => (JsonNode)c).ToArray()),
            ["lista_secoes"] = ListaSecoes,
            ["leis_favoritas"] = new JsonArray(LeisFavoritas.Select(f => (JsonNode)f).ToArray()),
            ["agentes"] = new JsonObject(Agentes.Select(par => KeyValuePair.Create(Provedores.Sufixo(par.Key), (JsonNode?)EscreverAgente(par.Value)))),
            ["plugins_vistos"] = new JsonObject(PluginsVistos.OrderBy(p => p.Key, StringComparer.Ordinal).Select(p => KeyValuePair.Create(p.Key, (JsonNode?)p.Value))),
            ["execucoes_chatgpt"] = new JsonArray(ExecucoesChatGpt.Select(e => (JsonNode)new JsonObject { ["processo"] = e.Processo, ["registro"] = e.Registro }).ToArray()),
            ["abrir_em"] = AbrirEm,
            ["lembrar_janela"] = LembrarJanela,
            ["antecipar_sites"] = AnteciparSites,
            ["iniciar_correio"] = IniciarCorreio,
            ["iniciar_whatsapp"] = IniciarWhatsApp,
            ["visual_whatsapp"] = VisualWhatsApp,
            ["previa_whatsapp"] = PreviaWhatsApp,
            ["janela"] = Janela is { } jg ? new JsonObject { ["x"] = jg.X, ["y"] = jg.Y, ["l"] = jg.Largura, ["a"] = jg.Altura, ["max"] = jg.Maximizada } : null,
            ["faixa_rotulos"] = FaixaRotulos,
            ["trilho_expandido"] = TrilhoExpandido,
            ["avisos_layout"] = AvisosLayout,
            ["zoom_inicial"] = ZoomInicial,
            ["lembrar_paineis"] = LembrarPaineis,
            ["paineis"] = new JsonObject { ["lateral"] = PainelLateral, ["propriedades"] = PainelPropriedades },
            ["recuperacao_dias"] = RecuperacaoDias,
            ["processos_ordem"] = ProcessosOrdem,
            ["despachos_agrupar"] = DespachosAgrupar,
            ["despachos_ordem"] = DespachosOrdem,
            ["arquivos_exibicao"] = ArquivosExibicao,
            ["arquivos_agrupar"] = ArquivosAgrupar,
            ["arquivos_ordenar"] = ArquivosOrdenar,
            ["arquivos_decrescente"] = ArquivosDecrescente,
            ["soffice"] = Soffice,
            ["despacho_abrir_pdf"] = DespachoAbrirPdf,
            ["acompanhamento_detectar"] = AcompanhamentoDetectar,
            // Assinatura digital: só de onde vem o certificado. A senha nunca vem para este arquivo.
            ["assinatura_origem"] = AssinaturaOrigem,
            ["assinatura_arquivo"] = AssinaturaArquivo,
            ["assinatura_certificado_sha1"] = AssinaturaImpressaoDigital,
            ["mostrar_certificado_despacho"] = MostrarCertificadoDespacho,
            ["mostrar_certificado_carimbo"] = MostrarCertificadoCarimbo,
            ["assinatura_lembrar_senha"] = AssinaturaLembrarSenha,
            ["profissional_nome"] = ProfissionalNome,
            ["profissional_profissao"] = ProfissionalProfissao,
            ["profissional_registro"] = ProfissionalRegistro,
            ["profissional_matricula"] = ProfissionalMatricula,
            ["legislacao_escopo"] = LegislacaoEscopo,
            ["plugin_da_analise"] = PluginDaAnalise,
            ["rota_codex"] = RotaCodex,
            ["pedido_padrao"] = PedidoPadrao,
            ["confirmar_cancelar"] = ConfirmarCancelar,
            // Modelos de IA: só o nome do modelo e o nível de cada fonte. Nenhuma chave nem token vem para este arquivo.
            ["modelo_cad"] = ModeloCad,
            ["modelo_pdf"] = ModeloPdf,
            ["ia_revisao_fonte"] = IaRevisaoFonte,
            ["ia_modelos"] = new JsonObject(IaModelos.OrderBy(p => p.Key).Select(p => KeyValuePair.Create(FontesIa.Valor(p.Key),
                (JsonNode?)new JsonObject { ["modelo"] = p.Value.Modelo, ["nivel"] = p.Value.Nivel }))),
            ["confirmar_fechar"] = ConfirmarFechar,
            ["atualizar_automaticamente"] = AtualizarAutomaticamente,
        };
    }

    // Após falha de leitura, os padrões provisórios não podem substituir o perfil do usuário.
    internal bool SomenteLeitura { get; init; }

    string? perfil;
    JsonObject? locais;
    long pedido, pendente;
    internal bool NavegacaoPendente => Interlocked.Read(ref pendente) != 0;
    sealed record Gravacao(JsonObject Dados, (long Ordem, string Caminho)[] Aberturas, ImportacaoPreferencias? Importacao = null);
    Gravacao Capturar() => new(DadosParaGravacao(), [.. aberturas]);

    /// <summary>Captura na janela e grava fora dela. Uma nova navegação ou uma gravação explícita
    /// substitui o pedido pendente, inclusive durante a restauração e o fechamento.</summary>
    internal async Task<bool> SalvarNavegacaoAsync(string raizDados)
    {
        if (SomenteLeitura) return false;
        var copia = Capturar();
        var id = Interlocked.Increment(ref pedido);
        Interlocked.Exchange(ref pendente, id);
        await Task.Delay(180).ConfigureAwait(false);
        if (id != Interlocked.Read(ref pedido)) return false;
        if (!Gravar(raizDados, copia, id, restaurar: false)) return false;
        return Interlocked.CompareExchange(ref pendente, 0, id) == id;
    }

    /// <summary>Grava num temporário ao lado e troca. Só efetiva a restauração em memória depois de salvar.</summary>
    public void Salvar(string raizDados, bool restaurar = false)
    {
        if (SomenteLeitura) throw new IOException("Não foi possível carregar os ajustes. Reabra o editor para tentar de novo.");
        var id = Interlocked.Increment(ref pedido);
        Interlocked.Exchange(ref pendente, 0);
        if (Gravar(raizDados, Capturar(), id, restaurar) && restaurar) RestaurarPadrao();
    }

    bool Gravar(string raizDados, Gravacao copia, long id, bool restaurar)
    {
        var arquivo = Path.GetFullPath(Path.Combine(raizDados, NomeArquivo));
        var chave = System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(arquivo.ToUpperInvariant()));
        // A leitura, a combinação e a troca pertencem à mesma operação, inclusive entre dois Editores.
        using var mutex = new Mutex(false, "PMVNI-Ajustes-" + Convert.ToHexStringLower(chave));
        try
        {
            if (!mutex.WaitOne(TimeSpan.FromSeconds(2))) throw new IOException("Outra janela está salvando os ajustes. Tente novamente.");
        }
        catch (AbandonedMutexException) { /* esta janela assumiu a trava */ }
        try
        {
            if (id != Interlocked.Read(ref pedido)) return false;
            GravarPerfil(raizDados, arquivo, copia, restaurar);
            return true;
        }
        finally { mutex.ReleaseMutex(); }
    }

    void GravarPerfil(string raizDados, string arquivo, Gravacao gravacao, bool restaurar)
    {
        var copia = gravacao.Dados;
        Directory.CreateDirectory(raizDados);
        var versao = typeof(Ajustes).Assembly.GetName().Version?.ToString() ?? "";
        JsonObject? antigo = null, existente = null;
        // Uma leitura bloqueada não pode apagar opções de outra versão.
        RepetirSeOcupado(() =>
        {
            if (!File.Exists(arquivo)) return;
            try
            {
                var lido = LerObjeto(arquivo);
                var opcoes = LerAjustes(lido).DadosParaGravacao();
                gravacao.Importacao?.ConferirDisco(locais, opcoes, arquivo);
                if (Texto(lido, "versao_gravada") != versao)
                    File.Copy(arquivo, ArquivoGerado.Caminho(Path.Combine(raizDados, "ajustes.anterior.json")), overwrite: true);
                antigo = lido;
                existente = opcoes;
            }
            catch (Exception e) when (e is JsonException or InvalidOperationException)
            {
                if (gravacao.Importacao is not null)
                    throw new InvalidDataException("Os ajustes locais estão ilegíveis. Reabra o Editor antes de importar preferências.");
                File.Copy(arquivo, NomesArquivo.Livre(raizDados, "ajustes.corrompido.json"));
            }
        });
        var j = copia.DeepClone().AsObject();
        // O instante da abertura acompanha somente os caminhos ainda presentes.
        // Uma limpeza antiga também pode chegar ao disco depois de uma abertura nova.
        var instantes = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        if (antigo?["recentes_abertos_utc"] is JsonObject registrosDeAbertura)
            foreach (var (caminho, valor) in registrosDeAbertura)
                if (valor is JsonValue v && v.TryGetValue<long>(out var tempo) && tempo > 0 && tempo <= DateTime.MaxValue.Ticks)
                    instantes[caminho] = tempo;
        foreach (var abertura in gravacao.Aberturas)
            instantes[abertura.Caminho] = Math.Max(instantes.GetValueOrDefault(abertura.Caminho), abertura.Ordem);
        // Compare com o último estado DESTA janela. Opções que ela não alterou continuam
        // com o valor atual do disco, validado pelo mesmo leitor usado na abertura.
        if (existente is not null && locais is not null && string.Equals(perfil, arquivo, StringComparison.OrdinalIgnoreCase))
        {
            // A aba só tem significado dentro do arquivo no qual foi escolhida.
            static bool MesmoPar(JsonObject a, JsonObject b) =>
                JsonNode.DeepEquals(a["planilha_acompanhamento"], b["planilha_acompanhamento"]) &&
                JsonNode.DeepEquals(a["planilha_aba"], b["planilha_aba"]);
            bool mudouPlanilha = !MesmoPar(copia, locais);
            if (mudouPlanilha && !MesmoPar(existente, locais) && !MesmoPar(existente, copia))
                throw new IOException("Outra janela alterou a planilha ou a aba. Reabra o Editor e confira a seleção antes de trocar.");
            foreach (var (chave, valor) in copia)
            {
                if (mudouPlanilha && chave is "planilha_acompanhamento" or "planilha_aba") continue;
                if (JsonNode.DeepEquals(valor, locais[chave]))
                {
                    if (!JsonNode.DeepEquals(valor, existente[chave])) j[chave] = existente[chave]?.DeepClone();
                }
                else if (chave == "execucoes_chatgpt")
                {
                    // Aplique apenas as inclusões e baixas desta janela sobre o disco.
                    // Um registro inalterado localmente pode já ter sido concluído.
                    static Dictionary<string, JsonNode> Registros(JsonObject dados)
                    {
                        var itens = new Dictionary<string, JsonNode>(StringComparer.OrdinalIgnoreCase);
                        foreach (var item in dados["execucoes_chatgpt"]!.AsArray())
                            itens[Path.TrimEndingDirectorySeparator(item!["registro"]!.GetValue<string>())] = item;
                        return itens;
                    }
                    var anteriores = Registros(locais);
                    var atuais = Registros(copia);
                    var finais = Registros(existente);
                    foreach (var id in anteriores.Keys)
                        if (!atuais.ContainsKey(id)) finais.Remove(id);
                    foreach (var (id, item) in atuais)
                        if (!anteriores.ContainsKey(id)) finais.TryAdd(id, item);
                    j[chave] = new JsonArray(finais.Values.Select(n => n.DeepClone()).ToArray());
                }
                else if (chave == "agentes")
                {
                    foreach (var (provedor, dados) in j[chave]!.AsObject())
                    {
                        var anterior = locais[chave]![provedor]!;
                        var disco = existente[chave]![provedor]!;
                        foreach (var campo in new[] { "executavel", "modo" })
                            if (JsonNode.DeepEquals(dados![campo], anterior[campo]))
                                dados[campo] = disco[campo]?.DeepClone();
                        // Versão e data descrevem o mesmo aceite.
                        if (JsonNode.DeepEquals(dados!["aviso_versao"], anterior["aviso_versao"])
                            && JsonNode.DeepEquals(dados["aviso_em"], anterior["aviso_em"]))
                        {
                            dados["aviso_versao"] = disco["aviso_versao"]?.DeepClone();
                            dados["aviso_em"] = disco["aviso_em"]?.DeepClone();
                        }
                    }
                }
                else if (chave is "aba_por_modulo" or "larguras_paineis" or "acompanhamento_larguras" or "visor_cores"
                    or "plugins_vistos" or "ia_modelos" or "paineis")
                    CombinarMapa(j[chave]!.AsObject(), locais[chave]!.AsObject(), existente[chave]!.AsObject());
            }
            // Limpar deve prevalecer mesmo quando esta janela já via uma lista vazia.
            long corte = existente["recentes_limpos_utc"]!.GetValue<long>();
            long limpeza = copia["recentes_limpos_utc"]!.GetValue<long>();
            j["recentes_limpos_utc"] = Math.Max(corte, limpeza);
            if (corte != limpeza || !JsonNode.DeepEquals(existente["recentes"], locais["recentes"]))
            {
                var novos = gravacao.Aberturas.TakeWhile(a => a.Ordem > Math.Max(corte, ultimaAberturaGravada)).Select(a => a.Caminho);
                var disco = existente["recentes"]!.AsArray().Select(r => r!.GetValue<string>());
                var combinados = limpeza > corte
                    ? novos.Concat(disco).Where(c => instantes.GetValueOrDefault(c) > limpeza)
                        .Distinct(StringComparer.OrdinalIgnoreCase).OrderByDescending(c => instantes[c])
                    : novos.Concat(disco).Distinct(StringComparer.OrdinalIgnoreCase);
                var limite = j["recentes_max"]!.GetValue<int>();
                if (gravacao.Importacao?.Muda("recentes_max") == true && combinados.Skip(limite).Any())
                    throw new InvalidDataException("A lista de arquivos recentes mudou. Importe novamente.");
                j["recentes"] = new JsonArray(combinados.Take(limite).Select(r => (JsonNode)r).ToArray());
            }
        }
        if (restaurar)
        {
            var combinado = LerAjustes(j);
            combinado.RestaurarPadrao();
            j = combinado.DadosParaGravacao();
            var local = LerAjustes(copia);
            local.RestaurarPadrao();
            copia = local.DadosParaGravacao();
        }
        var tempos = new JsonObject();
        foreach (var recente in j["recentes"]!.AsArray())
        {
            var caminho = recente!.GetValue<string>();
            if (instantes.TryGetValue(caminho, out var tempo)) tempos[caminho] = tempo;
        }
        j["recentes_abertos_utc"] = tempos;
        j["versao_gravada"] = versao;
        if (antigo is not null)
            foreach (var (chave, valor) in antigo)
                if (!j.ContainsKey(chave) && !Aposentadas.Contains(chave)) j[chave] = valor?.DeepClone();
        if (!JsonNode.DeepEquals(antigo, j)) GravarArquivo(arquivo, j);
        perfil = arquivo;
        locais = copia;
        if (gravacao.Aberturas.Length > 0) ultimaAberturaGravada = gravacao.Aberturas[0].Ordem;
    }

    // Cada módulo, painel ou fonte é independente. Modelo e nível de uma fonte ficam juntos.
    static void CombinarMapa(JsonObject mapa, JsonObject anterior, JsonObject disco)
    {
        foreach (var chave in anterior.Select(p => p.Key).Union(disco.Select(p => p.Key)))
        {
            if (!JsonNode.DeepEquals(mapa[chave], anterior[chave])) continue;
            if (disco.ContainsKey(chave)) mapa[chave] = disco[chave]?.DeepClone();
            else mapa.Remove(chave);
        }
    }

    static void GravarArquivo(string arquivo, JsonObject j)
    {
        var tmp = ArquivoGerado.Caminho($"{arquivo}.{Guid.NewGuid():N}.tmp");
        try
        {
            File.WriteAllText(tmp, j.ToJsonString(OpcoesGravacao));
            RepetirSeOcupado(() => File.Move(tmp, ArquivoGerado.Caminho(arquivo), overwrite: true));
        }
        catch
        {
            try { File.Delete(tmp); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            throw;
        }
    }

    /// <summary>As opções da tela de Ajustes (§3.3): só valores das listas entram; o resto (chave ausente num arquivo antigo, tipo errado,
    /// valor desconhecido) fica no padrão.</summary>
    static void LerOpcoes(JsonObject j, Ajustes a)
    {
        string Escolha(string chave, IReadOnlyList<string> opcoes, string atual) => Texto(j, chave) is { } s && opcoes.Contains(s) ? s : atual;
        bool Logico(JsonObject o, string chave, bool atual) => o[chave] is JsonValue v && v.TryGetValue<bool>(out var b) ? b : atual;
        a.MicaAlt = Logico(j, "mica_alt", a.MicaAlt);
        a.Animacoes = Logico(j, "animacoes", a.Animacoes);
        a.Transparencia = Logico(j, "transparencia", a.Transparencia);
        a.AbrirEm = Escolha("abrir_em", OpcoesAbrirEm, a.AbrirEm);
        a.LembrarJanela = Logico(j, "lembrar_janela", a.LembrarJanela);
        a.AnteciparSites = Logico(j, "antecipar_sites", a.AnteciparSites);
        a.IniciarCorreio = Logico(j, "iniciar_correio", a.IniciarCorreio);
        a.IniciarWhatsApp = Logico(j, "iniciar_whatsapp", a.IniciarWhatsApp);
        a.VisualWhatsApp = Logico(j, "visual_whatsapp", a.VisualWhatsApp);
        a.PreviaWhatsApp = Logico(j, "previa_whatsapp", a.PreviaWhatsApp);
        if (j["janela"] is JsonObject jo && Inteiro(jo, "x") is { } x && Inteiro(jo, "y") is { } y && Inteiro(jo, "l") is { } l && Inteiro(jo, "a") is { } al)
        {
            var g = new JanelaGuardada(x, y, l, al, Logico(jo, "max", false));
            if (g.Valida) a.Janela = g;
        }
        a.FaixaRotulos = Escolha("faixa_rotulos", OpcoesFaixaRotulos, a.FaixaRotulos);
        a.TrilhoExpandido = Logico(j, "trilho_expandido", a.TrilhoExpandido);
        a.AvisosLayout = Escolha("avisos_layout", global::Pmvni.App.AvisosLayout.Modos, a.AvisosLayout);
        a.ZoomInicial = Escolha("zoom_inicial", OpcoesZoomInicial, a.ZoomInicial);
        // Até a 8.0.1 o Editor gravava "largura" mesmo sem escolha. A partir da 8.0.2 a opção é explícita.
        if (a.ZoomInicial == "largura" && Version.TryParse(Texto(j, "versao_gravada"), out var anterior) &&
            anterior < new Version(8, 0, 2))
            a.ZoomInicial = "100";
        a.LembrarPaineis = Logico(j, "lembrar_paineis", a.LembrarPaineis);
        if (j["paineis"] is JsonObject po)
        {
            a.PainelLateral = Logico(po, "lateral", a.PainelLateral);
            a.PainelPropriedades = Logico(po, "propriedades", a.PainelPropriedades);
        }
        if (Inteiro(j, "recuperacao_dias") is { } dias && OpcoesRecuperacaoDias.Contains(dias)) a.RecuperacaoDias = dias;
        a.ProcessosOrdem = Escolha("processos_ordem", OpcoesProcessosOrdem, a.ProcessosOrdem);
        a.DespachosAgrupar = Escolha("despachos_agrupar", OpcoesDespachosAgrupar, a.DespachosAgrupar);
        a.DespachosOrdem = Escolha("despachos_ordem", OpcoesDespachosOrdem, a.DespachosOrdem);
        a.ArquivosExibicao = Escolha("arquivos_exibicao", OpcoesArquivosExibicao, a.ArquivosExibicao);
        a.ArquivosAgrupar = Escolha("arquivos_agrupar", OpcoesArquivosAgrupar, a.ArquivosAgrupar);
        a.ArquivosOrdenar = Escolha("arquivos_ordenar", OpcoesArquivosOrdenar, a.ArquivosOrdenar);
        a.ArquivosDecrescente = Logico(j, "arquivos_decrescente", a.ArquivosDecrescente);
        a.Soffice = Texto(j, "soffice") is { } so && !string.IsNullOrWhiteSpace(so) ? so : null;
        a.DespachoAbrirPdf = Logico(j, "despacho_abrir_pdf", a.DespachoAbrirPdf);
        a.AcompanhamentoDetectar = Logico(j, "acompanhamento_detectar", a.AcompanhamentoDetectar);
        var origem = Escolha("assinatura_origem", OpcoesAssinaturaOrigem, "nenhuma");
        a.DefinirAssinatura(origem, origem == "arquivo" ? Texto(j, "assinatura_arquivo") : origem == "windows" ? Texto(j, "assinatura_certificado_sha1") : null);
        a.MostrarCertificadoDespacho = Logico(j, "mostrar_certificado_despacho", true);
        a.MostrarCertificadoCarimbo = Logico(j, "mostrar_certificado_carimbo", true);
        a.AssinaturaLembrarSenha = a.AssinaturaOrigem == "arquivo" && Logico(j, "assinatura_lembrar_senha", false);
        a.ProfissionalNome = Texto(j, "profissional_nome");
        a.ProfissionalProfissao = Texto(j, "profissional_profissao");
        a.ProfissionalRegistro = Texto(j, "profissional_registro");
        a.ProfissionalMatricula = Texto(j, "profissional_matricula");
        a.LegislacaoEscopo = Escolha("legislacao_escopo", OpcoesLegislacaoEscopo, a.LegislacaoEscopo);
        a.PluginDaAnalise = Escolha("plugin_da_analise", ["chatgpt", "claude", "antigravity"], a.PluginDaAnalise);
        a.RotaCodex = Escolha("rota_codex", ["openai", "codex-lb", "herdar"], a.RotaCodex);
        a.PedidoPadrao = Texto(j, "pedido_padrao") ?? "";
        a.ConfirmarCancelar = Logico(j, "confirmar_cancelar", a.ConfirmarCancelar);
        a.ModeloCad = ModeloPrancha.TentarLer(Texto(j, "modelo_cad"))?.Chave ?? ModeloPrancha.Padrao;
        a.ModeloPdf = ModeloPrancha.TentarLer(Texto(j, "modelo_pdf"))?.Chave ?? ModeloPrancha.Padrao;
        a.IaRevisaoFonte = Escolha("ia_revisao_fonte", EscolhaIa.Opcoes, a.IaRevisaoFonte);
        LerModelosIa(j, a);
        a.ConfirmarFechar = Logico(j, "confirmar_fechar", a.ConfirmarFechar);
        a.AtualizarAutomaticamente = Logico(j, "atualizar_automaticamente", a.AtualizarAutomaticamente);
    }

    /// <summary><c>ia_modelos</c>: {"codex":{"modelo","nivel"},…}. Modelo ou nível inválido fica vazio (o padrão do app); sem a chave
    /// (arquivo de antes da 0.5), o Codex vem da escolha antiga (<see cref="EscolhaIa.Migrar"/>) e o resto fica no padrão.</summary>
    static void LerModelosIa(JsonObject j, Ajustes a)
    {
        var codexGuardado = false;
        if (j["ia_modelos"] is JsonObject modelos)
            foreach (var f in FontesIa.Todas)
                if (modelos[FontesIa.Valor(f)] is JsonObject o)
                {
                    var modelo = Texto(o, "modelo") is { } m && CatalogoIa.ModeloValido(m) ? m : "";
                    var nivel = Texto(o, "nivel") is { } n && CatalogoIa.NivelValido(n) ? n : "";
                    a.IaModelos[f] = new ModeloEscolhido(modelo, nivel);
                    codexGuardado |= f == FonteIa.Codex;
                }
        if (!codexGuardado && (j.ContainsKey("ia_ajuste_modelo") || j.ContainsKey("ia_ajuste_esforco")))
        {
            var modelo = Texto(j, "ia_ajuste_modelo");
            var esforco = Texto(j, "ia_ajuste_esforco");
            a.IaModelos[FonteIa.Codex] = EscolhaIa.Migrar(
                ModeloIaAjuste.ModeloValido(modelo) ? modelo : ModeloIaAjuste.ModeloPadrao,
                ModeloIaAjuste.EsforcoValido(esforco) ? esforco : ModeloIaAjuste.EsforcoPadrao);
        }
    }

    static int? Inteiro(JsonObject j, string nome) => j[nome] is JsonValue v && v.TryGetValue<int>(out var i) ? i : null;

    // Só valores conhecidos entram; qualquer outra coisa (inclusive o antigo "conta_gemini") fica no padrão. Nenhuma chave de API é lida nem escrita aqui.
    static void LerAgente(JsonObject o, AjustesAgente a)
    {
        if (Texto(o, "modo") is { } m) a.Modo = m == "chave" ? ModoAcesso.Chave : ModoAcesso.Conta;
        a.Executavel = Texto(o, "executavel") is { } e && !string.IsNullOrWhiteSpace(e) ? e : null;
        if (o["aviso_versao"] is JsonValue v && v.TryGetValue<int>(out var versao) && versao > 0) a.AvisoVersao = versao;
        if (Texto(o, "aviso_em") is { } em && DateTimeOffset.TryParse(em, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var quando)) a.AvisoEm = quando;
    }

    static JsonObject EscreverAgente(AjustesAgente a)
    {
        var o = new JsonObject
        {
            ["modo"] = a.Modo == ModoAcesso.Chave ? "chave" : "conta",
            ["executavel"] = a.Executavel,
            ["aviso_versao"] = a.AvisoVersao,
            ["aviso_em"] = a.AvisoEm?.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture),
        };
        return o;
    }

    static string? Texto(JsonObject j, string nome) => j[nome] is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;
}
