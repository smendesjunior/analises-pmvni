using System.Globalization;
using System.Text;
using Pmvni.Legislacao;
using Pmvni.Revisao;

namespace Pmvni.App;

/// <summary>O tipo de um resultado da pesquisa geral (a caixa da barra de título): define o grupo, o ícone e o que acontece ao escolher.</summary>
public enum TipoResultadoGeral { Funcao, Modulo, Ajuste, Processo, Acompanhamento, Relatorio, Despacho, Lei, TrechoDeLei, Documento }

/// <summary>Uma linha dos Ajustes como está na tela: a etiqueta da categoria (<see cref="CategoriasAjustes"/>), o grupo, o título, a frase de
/// ajuda e, para a janela, o elemento que é trazido à vista ao escolher (null nos testes). <see cref="EhGrupo"/>: o título de um grupo de cartões.</summary>
public sealed record OpcaoAjusteTela(string Categoria, string Grupo, string Titulo, string Ajuda, object? Alvo = null, bool EhGrupo = false);

/// <summary>Reúne os rótulos na ordem da página. A seção distingue linhas homônimas, como as pastas do QGIS e do Alfresco.</summary>
internal sealed class OpcoesCategoriaAjustes(CategoriaAjustes categoria, List<OpcaoAjusteTela> opcoes)
{
    internal const string EstiloGrupo = "PmvniTituloSecao";
    internal const string EstiloTitulo = "PmvniAjusteTitulo";
    string grupo = "";

    internal void Grupo(string titulo, object alvo)
    {
        grupo = titulo == categoria.Titulo ? "" : titulo;
        if (grupo.Length > 0) opcoes.Add(new(categoria.Tag, "", grupo, "", alvo, EhGrupo: true));
    }

    internal void Linha(string titulo, object alvo, string ajuda = "")
    {
        if (string.IsNullOrWhiteSpace(titulo)) return;
        // Quando a única linha repete o título da seção, prefira o resultado que dá foco ao controle.
        if (titulo == grupo && opcoes.Count > 0 && opcoes[^1].EhGrupo) opcoes.RemoveAt(opcoes.Count - 1);
        opcoes.Add(new(categoria.Tag, grupo, titulo, ajuda, alvo));
    }

    internal void Campo(string rotulo, string? nomeAcessivel, object alvo)
    {
        // Por exemplo, os dois seletores "Esforço" têm nomes acessíveis distintos para CAD e PDF.
        if (string.IsNullOrWhiteSpace(nomeAcessivel) || nomeAcessivel == rotulo) Linha(rotulo, alvo);
        else Linha(nomeAcessivel, alvo, rotulo);
    }
}

/// <summary>Uma linha da planilha do Acompanhamento, sem os tipos da planilha (a lógica é compilada também nos testes).</summary>
public sealed record ProcessoAcompanhado(string Processo, string Requerente, string Status, string Chave);

/// <summary>Um trecho achado no texto das leis e o termo que o achou.</summary>
public sealed record TrechoAchado(ResultadoPesquisa Resultado, string Termo);

/// <summary>Um item que a pesquisa geral pode achar: título e "onde" (o que a lista mostra), glifo, chave única (duplicados ficam com o
/// primeiro), palavras extras que também casam (descrição, requerente, nome do arquivo…) e o dado que a janela usa para abrir o resultado.</summary>
public sealed class ItemPesquisaGeral
{
    public ItemPesquisaGeral(TipoResultadoGeral tipo, string titulo, string onde, string glifo, string chave,
        IEnumerable<string?>? palavras = null, object? dado = null, Modulo? modulo = null, int? pontosFixos = null)
    {
        Tipo = tipo;
        Titulo = titulo;
        Onde = onde;
        Glifo = glifo;
        Chave = chave;
        Dado = dado;
        Modulo = modulo;
        PontosFixos = pontosFixos;
        TituloNormal = PesquisaGeral.Normalizar(titulo);
        PalavrasTitulo = PesquisaGeral.Palavras(TituloNormal);
        var extras = string.Join(' ', (palavras ?? []).Where(p => !string.IsNullOrWhiteSpace(p)));
        TudoNormal = PesquisaGeral.Normalizar(titulo + " " + onde + " " + extras);
        TodasPalavras = PesquisaGeral.Palavras(TudoNormal);
    }

    public TipoResultadoGeral Tipo { get; }
    public string Titulo { get; }
    public string Onde { get; }
    public string Glifo { get; }
    public string Chave { get; }
    public object? Dado { get; }
    /// <summary>Funções: o módulo em cuja faixa o comando está (o primeiro, na ordem do trilho).</summary>
    public Modulo? Modulo { get; }
    /// <summary>Resultado que já vem casado de fora (trechos do índice das leis): entra com estes pontos, sem comparar o termo.</summary>
    public int? PontosFixos { get; }

    internal string TituloNormal { get; }
    internal string[] PalavrasTitulo { get; }
    internal string TudoNormal { get; }
    internal string[] TodasPalavras { get; }
    internal string[] Atalhos { get; init; } = [];

    /// <summary>A categoria do item na lista (1.0.0): Arquivos, Processos, Legislação, Configurações, Funções ou Módulos.</summary>
    public string Categoria => PesquisaGeral.NomeDoGrupo(Tipo);

    /// <summary>O nome acessível da linha: "Tema, Configurações, Ajustes › Geral › Aparência › Janela".</summary>
    public string NomeAcessivel => Onde.Length == 0 ? $"{Titulo}, {Categoria}" : $"{Titulo}, {Categoria}, {Onde}";

    public override string ToString() => $"{Tipo}: {Titulo} ({Onde})";
}

/// <summary>Um grupo da lista de resultados ("Funções", "Ajustes", "Processos"…), já na ordem de mostrar.</summary>
public sealed record GrupoPesquisaGeral(string Nome, IReadOnlyList<ItemPesquisaGeral> Itens);

/// <summary>Pesquisa geral da barra de título (2026-11-17; categorias e documentos em 1.0.0): procura em ajustes, funções da faixa, módulos,
/// processos, relatórios, despachos, documentos das pastas dos processos, leis (título e texto) e processos da planilha do Acompanhamento. Sem acento e sem caixa; cada palavra digitada tem de começar uma palavra do
/// item (ou estar dentro dele, com menos pontos). Ordem: igual &gt; começa com &gt; palavras &gt; contém. No máximo 8 por grupo e 30 ao todo.
/// Sem tipos WinUI: compilada também nos testes.</summary>
public static class PesquisaGeral
{
    public const int MinimoDoTermo = 1;
    public const int PorGrupo = 8;
    public const int Total = 30;
    public const string Placeholder = "Pesquisar arquivos, funções, leis e configurações...";
    public const string NomeAcessivel = "Pesquisar no app";
    public const string ComandoAparencia = "pesquisa.aparencia";
    public const string ComandoAlternarTema = "pesquisa.alternarTema";

    public sealed record AcaoRapidaSugerida(string Id, string? Titulo, string Descricao, string Glifo = "");

    /// <summary>Ações rápidas sugeridas quando a caixa de pesquisa abre vazia, adaptadas ao módulo aberto.</summary>
    public static IReadOnlyList<AcaoRapidaSugerida> AcoesRapidasPara(Modulo modulo, bool relatorioAberto = false,
        bool despachoLiberado = true, bool temaEscuro = false, Func<TipoDespacho, bool>? disponivel = null)
    {
        var lista = new List<AcaoRapidaSugerida>(6);
        void Add(string id, string descricao, string? titulo = null, string glifo = "")
        {
            if (ComandosApp.TipoDoNovoDespacho(id) is { } tipo && disponivel?.Invoke(tipo) == false) return;
            lista.Add(new(id, titulo, descricao, glifo));
        }
        switch (modulo)
        {
            case Modulo.Relatorios when relatorioAberto:
                Add(ComandosApp.ArquivoSalvar, "Gravar alterações no relatório aberto", "Salvar relatório");
                Add(ComandosApp.ArquivoExportarPdf, "Gerar o PDF final do relatório", "Exportar PDF");
                Add(ComandosApp.ArquivoImprimir, "Imprimir ou salvar visualização em PDF", "Imprimir relatório");
                Add(ComandosApp.ArquivoEnviarEmail, "Anexar o relatório a uma nova mensagem", "Enviar por e-mail");
                Add(ComandosApp.EmitirProcessoAprovado, "Carimbar, assinar e gerar QR de pranchas", "Emitir projeto aprovado");
                Add(ComandosApp.ArquivoAbrir, "Escolher outro arquivo .rpmvni ou .pmvrel", "Abrir relatório");
                break;
            case Modulo.Relatorios:
                Add(ComandosApp.RelatoriosNovo, "Iniciar nova análise assistida por IA", "Novo relatório");
                Add(ComandosApp.ArquivoAbrir, "Escolher um arquivo .rpmvni ou .pmvrel", "Abrir relatório");
                Add(ComandosApp.EmitirProcessoAprovado, "Carimbar, assinar e gerar QR de pranchas", "Emitir projeto aprovado");
                Add(ComandosApp.ProjetosAprovados, "Consultar processos e despachos arquivados no e-mail", "Processos aprovados");
                Add(ComandosApp.RelatoriosComparar, "Comparar duas versões de projeto", "Comparar projetos");
                break;
            case Modulo.Correio:
                Add(ComandosApp.CorreioNovo, "Escrever uma nova mensagem", "Novo e-mail");
                Add(ComandosApp.CorreioAtualizar, "Sincronizar mensagens da conta", "Atualizar e-mails");
                Add(ComandosApp.CorreioPesquisar, "Filtrar mensagens na caixa atual", "Pesquisar no e-mail");
                Add("correio.pesquisaAvancada", "Filtrar por remetente, período, anexos ou etiqueta", "Busca avançada no e-mail");
                Add(ComandosApp.CorreioAjustes, "Gerenciar contas, assinaturas e regras", "Ajustes do e-mail");
                break;
            case Modulo.Despachos:
                if (despachoLiberado)
                {
                    Add(ComandosApp.DespachosNovoCorrecao, "Montar despacho com exigências de correção", "Novo despacho de correção");
                    Add(ComandosApp.DespachosNovoGenerico, "Definir título e texto livres", "Novo despacho de uso geral");
                    Add(ComandosApp.DespachosNovoAprovacao, "Emitir despacho de aprovação de projeto", "Novo despacho de aprovação");
                    Add(ComandosApp.DespachosNovoEntrega, "Emitir despacho de entrega de documentos", "Novo despacho de entrega");
                }
                Add(ComandosApp.DespachosGerarPdf, "Converter despacho existente em PDF com QR", "Gerar PDF de despacho");
                Add(ComandosApp.EmitirProcessoAprovado, "Carimbar e assinar pranchas aprovadas", "Emitir projeto aprovado");
                break;
            case Modulo.Processos:
                Add(ComandosApp.ProcessosNovo, "Criar a pasta estruturada do processo", "Novo processo");
                Add(ComandosApp.ProcessosAtualizar, "Recarregar pastas de processos", "Atualizar processos");
                Add(ComandosApp.ProjetosAprovados, "Consultar projetos e despachos arquivados", "Processos aprovados");
                if (despachoLiberado)
                    Add(ComandosApp.DespachosNovoGenerico, "Definir título e texto livres", "Novo despacho de uso geral");
                Add(ComandosApp.ArquivoAbrir, "Escolher um arquivo .rpmvni ou .pmvrel", "Abrir relatório");
                break;
            case Modulo.Pdf:
                Add(ComandosApp.PdfAbrir, "Escolher um PDF para análise", "Abrir PDF");
                Add(ComandosApp.EmitirProcessoAprovado, "Carimbar, assinar e gerar QR de pranchas", "Emitir projeto aprovado");
                Add(ComandosApp.RelatoriosComparar, "Comparar duas versões de projeto", "Comparar projetos");
                Add(ComandosApp.RelatoriosNovo, "Iniciar nova análise assistida por IA", "Novo relatório");
                break;
            case Modulo.Cad:
                Add(ComandosApp.CadAbrir, "Abrir um arquivo DWG ou DXF", "Abrir desenho CAD");
                Add(ComandosApp.CadNovo, "Criar uma prancha CAD em branco", "Novo desenho CAD");
                Add(ComandosApp.CadIaConferirPrancha, "Executar conferência automática com IA", "Conferir prancha");
                Add(ComandosApp.CadExibirCamadas, "Alternar visibilidade das camadas", "Camadas");
                Add(ComandosApp.EmitirProcessoAprovado, "Carimbar e assinar pranchas aprovadas", "Emitir projeto aprovado");
                break;
            case Modulo.Legislacao:
                Add(ComandosApp.LegislacaoConsultar, "Pesquisar artigos e termos na legislação", "Consultar legislação");
                Add(ComandosApp.LegislacaoAnexar, "Adicionar uma nova lei em PDF ao acervo", "Anexar lei");
                Add(ComandosApp.LegislacaoGerenciar, "Organizar e revisar leis anexadas", "Gerenciar leis");
                Add(ComandosApp.LegislacaoEscopoTodas, "Ampliar a busca para todas as leis", "Pesquisar em todas as leis");
                break;
            case Modulo.Acompanhamento:
                Add(ComandosApp.AcompanhamentoNovo, "Cadastrar novo processo na planilha", "Novo processo na planilha");
                Add(ComandosApp.AcompanhamentoRecarregar, "Reler a planilha de acompanhamento", "Atualizar planilha");
                Add(ComandosApp.AcompanhamentoAbrirExcel, "Abrir a planilha original no Excel", "Abrir no Excel");
                Add(ComandosApp.ProcessosNovo, "Criar a pasta do processo", "Novo processo");
                break;
            case Modulo.Alvaras:
                Add(ComandosApp.AlvarasRecarregar, "Reler a lista de alvarás", "Atualizar alvarás");
                Add(ComandosApp.AlvarasAbrirExcel, "Abrir a planilha de alvarás no Excel", "Abrir no Excel");
                Add(ComandosApp.EmitirProcessoAprovado, "Carimbar e assinar pranchas aprovadas", "Emitir projeto aprovado");
                break;
            case Modulo.Imoveis:
                Add(ComandosApp.ProcessosNovo, "Criar a pasta do processo", "Novo processo");
                Add(ComandosApp.ImoveisRecarregar, "Atualizar consulta de imóveis", "Recarregar imóveis");
                Add(ComandosApp.ImoveisConfigurar, "Definir pastas da base QGIS", "Configurar base QGIS");
                break;
            case Modulo.WhatsApp:
                Add(ComandosApp.WhatsAppAtualizar, "Recarregar a página do WhatsApp", "Atualizar WhatsApp");
                Add(ComandosApp.WhatsAppInicio, "Voltar à tela inicial do WhatsApp", "Início do WhatsApp");
                Add(ComandosApp.WhatsAppNavegador, "Abrir a conversa no navegador padrão", "Abrir no navegador");
                Add(ComandosApp.CorreioNovo, "Escrever uma nova mensagem", "Novo e-mail");
                break;
            case Modulo.Ajustes:
                Add(ComandoAparencia, "Ajustar tema, vidro, desfoque e animações", "Aparência e transparência", Glifos.CamadasMapa);
                Add(ComandoAlternarTema, "Alternar imediatamente a aparência da janela", temaEscuro ? "Usar tema claro" : "Usar tema escuro",
                    temaEscuro ? Glifos.TemaClaro : Glifos.TemaEscuro);
                Add(ComandosApp.AjudaAtalhos, "Consultar todos os atalhos disponíveis", "Atalhos de teclado");
                Add(ComandosApp.ProjetosAprovados, "Consultar processos e despachos arquivados", "Processos aprovados");
                Add(ComandosApp.EmitirProcessoAprovado, "Carimbar e assinar pranchas aprovadas", "Emitir projeto aprovado");
                break;
            default:
                Add(ComandosApp.SiteAtualizar, "Recarregar a página atual", "Atualizar página");
                Add(ComandosApp.SiteInicio, "Voltar à página inicial do portal", "Página inicial");
                Add(ComandosApp.SiteNavegador, "Abrir este endereço no navegador externo", "Abrir no navegador");
                Add(ComandosApp.ProcessosNovo, "Criar a pasta do processo", "Novo processo");
                Add(ComandosApp.CorreioNovo, "Escrever uma nova mensagem", "Novo e-mail");
                break;
        }
        return lista;
    }

    // Os filtros locais também sincronizam o texto da barra, sem receber as teclas da lista geral.
    internal static bool PodeSugerir(string termo, bool caixaComFoco) =>
        caixaComFoco && termo.Trim().Length >= MinimoDoTermo;

    // Só estes módulos usam o termo da barra em uma vista própria. Em Despachos a lista
    // de arquivos fica oculta e o Enter abre o primeiro resultado da pesquisa geral.
    internal static bool TemPesquisaPropria(Modulo modulo) =>
        modulo is Modulo.Relatorios or Modulo.Processos or Modulo.Legislacao or Modulo.Acompanhamento;

    // ---------- comparação ----------

    /// <summary>Minúsculas e sem acentos ("Relatórios" → "relatorios").</summary>
    public static string Normalizar(string? texto)
    {
        if (string.IsNullOrEmpty(texto)) return "";
        var sb = new StringBuilder(texto.Length);
        string decomposto;
        try { decomposto = texto.Normalize(NormalizationForm.FormD); }
        catch (ArgumentException)
        {
            // Uma edição ou um nome de arquivo pode conter metade de um par substituto.
            // Repare apenas as sequências inválidas e conserve os demais caracteres.
            decomposto = Encoding.Unicode.GetString(Encoding.Unicode.GetBytes(texto)).Normalize(NormalizationForm.FormD);
        }
        foreach (var c in decomposto)
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark) sb.Append(c);
        return sb.ToString().Normalize(NormalizationForm.FormC).ToLowerInvariant();
    }

    /// <summary>As palavras de um texto já normalizado: sequências de letras e dígitos ("15004/2026" → "15004", "2026").</summary>
    public static string[] Palavras(string normalizado)
    {
        var lista = new List<string>();
        var inicio = -1;
        for (var i = 0; i <= normalizado.Length; i++)
        {
            var letra = i < normalizado.Length && char.IsLetterOrDigit(normalizado[i]);
            if (letra && inicio < 0) inicio = i;
            else if (!letra && inicio >= 0) { lista.Add(normalizado[inicio..i]); inicio = -1; }
        }
        return lista.ToArray();
    }

    /// <summary>Os pontos do item para o termo (0 = não casa). Igual ao título ou ao atalho 1000; o título começa com o termo 900; toda palavra digitada
    /// começa uma palavra do título 800 (750 se a primeira não é a primeira do título); começa uma palavra do item (onde, descrição…) 500;
    /// o título contém o termo 400; o item contém cada palavra 200.</summary>
    public static int Pontuar(ItemPesquisaGeral item, string termo)
    {
        var q = Normalizar(termo).Trim();
        return Pontuar(item, q, Palavras(q), Tecla(q));
    }

    // A dica mostra o sinal de menos tipográfico. Aceite também a tecla comum e espaços entre teclas.
    static string Tecla(string termo) => termo.Replace(" ", "").Replace('−', '-');

    static int Pontuar(ItemPesquisaGeral item, string q, string[] tokens, string tecla)
    {
        if (item.PontosFixos is { } fixos) return fixos;
        if (q.Length == 0 || tokens.Length == 0) return 0;
        var t = item.TituloNormal;
        if (t == q || (item.Atalhos.Length > 0 && item.Atalhos.Contains(tecla, StringComparer.OrdinalIgnoreCase))) return 1000;
        if (t.StartsWith(q, StringComparison.Ordinal)) return 900;
        if (tokens.All(tok => item.PalavrasTitulo.Any(w => w.StartsWith(tok, StringComparison.Ordinal))))
            return item.PalavrasTitulo.Length > 0 && item.PalavrasTitulo[0].StartsWith(tokens[0], StringComparison.Ordinal) ? 800 : 750;
        if (tokens.All(tok => item.TodasPalavras.Any(w => w.StartsWith(tok, StringComparison.Ordinal)))) return 500;
        if (t.Contains(q, StringComparison.Ordinal)) return 400;
        if (tokens.All(tok => item.TudoNormal.Contains(tok, StringComparison.Ordinal))) return 200;
        return 0;
    }

    /// <summary>O grupo do tipo (1.0.0: as seis categorias da lista — Arquivos, Processos, Legislação, Configurações, Funções, Módulos) e a
    /// ordem dos grupos quando empatam, nessa mesma sequência.</summary>
    public static string NomeDoGrupo(TipoResultadoGeral t) => t switch
    {
        TipoResultadoGeral.Relatorio or TipoResultadoGeral.Despacho or TipoResultadoGeral.Documento => "Arquivos",
        TipoResultadoGeral.Processo or TipoResultadoGeral.Acompanhamento => "Processos",
        TipoResultadoGeral.Lei or TipoResultadoGeral.TrechoDeLei => "Legislação",
        TipoResultadoGeral.Ajuste => "Configurações",
        TipoResultadoGeral.Funcao => "Funções",
        TipoResultadoGeral.Modulo => "Módulos",
        _ => "Outros",
    };

    /// <summary>As categorias, na ordem de desempate.</summary>
    public static readonly IReadOnlyList<string> Categorias = ["Arquivos", "Processos", "Legislação", "Configurações", "Funções", "Módulos"];

    static int OrdemDoGrupo(string nome)
    {
        for (var i = 0; i < Categorias.Count; i++) if (Categorias[i] == nome) return i;
        return Categorias.Count;
    }

    /// <summary>O título partido em trechos, com os que casam com as palavras do termo marcados (sem acento e sem caixa), para o destaque na
    /// lista (1.0.0). Sem termo ou sem casamento: o título inteiro, sem destaque.</summary>
    public static IReadOnlyList<(string Texto, bool Destaque)> Destacar(string titulo, string termo)
    {
        var tokens = Palavras(Normalizar(termo).Trim());
        if (tokens.Length == 0 || titulo.Length == 0) return [(titulo, false)];
        // O título normalizado letra a letra, lembrando de que letra original veio cada caractere (acentos e caixa não mudam a posição).
        var norm = new StringBuilder(titulo.Length);
        var origem = new List<int>(titulo.Length);
        for (var i = 0; i < titulo.Length; i++)
        {
            // Par substituto (emoji num nome de arquivo) vai inteiro: metade dele faz o Normalize lançar ArgumentException.
            var par = char.IsSurrogatePair(titulo, i);
            var pedaco = titulo.Substring(i, par ? 2 : 1);
            foreach (var c in char.IsSurrogate(pedaco[0]) && !par ? pedaco : Normalizar(pedaco)) { norm.Append(c); origem.Add(i); }
            if (par) i++;
        }
        var n = norm.ToString();
        var marca = new bool[titulo.Length];
        foreach (var tok in tokens)
            for (var k = n.IndexOf(tok, StringComparison.Ordinal); k >= 0; k = n.IndexOf(tok, k + 1, StringComparison.Ordinal))
                for (var j = k; j < k + tok.Length && j < origem.Count; j++) marca[origem[j]] = true;
        for (var i = 0; i + 1 < titulo.Length; i++)
            if (char.IsSurrogatePair(titulo, i)) marca[i + 1] = marca[i];
        var trechos = new List<(string, bool)>();
        var ini = 0;
        for (var i = 1; i <= titulo.Length; i++)
            if (i == titulo.Length || marca[i] != marca[ini]) { trechos.Add((titulo[ini..i], marca[ini])); ini = i; }
        return trechos;
    }

    /// <summary>Pesquisa <paramref name="termo"/> nos itens: termo com menos de <see cref="MinimoDoTermo"/> letras não acha nada. Grupos na
    /// ordem do melhor resultado de cada um (empate: Funções, Ajustes, Processos, Acompanhamento, Arquivos, Leis, Texto das leis); dentro do
    /// grupo, mais pontos, título mais curto, ordem alfabética. Itens com a mesma <see cref="ItemPesquisaGeral.Chave"/>: fica o primeiro.</summary>
    public static IReadOnlyList<GrupoPesquisaGeral> Pesquisar(string termo, IEnumerable<ItemPesquisaGeral> itens, CancellationToken ct = default,
        int porGrupo = PorGrupo, int total = Total)
    {
        var q = Normalizar(termo).Trim();
        var tokens = Palavras(q);
        if (q.Length < MinimoDoTermo || tokens.Length == 0) return [];
        var tecla = Tecla(q);
        var unicos = new Dictionary<string, ItemPesquisaGeral>(StringComparer.Ordinal);
        var achados = new List<(ItemPesquisaGeral Item, int Pontos)>();
        var n = 0;
        foreach (var item in itens)
        {
            if ((++n & 255) == 0) ct.ThrowIfCancellationRequested();
            if (!unicos.TryAdd(item.Chave, item) && item.Chave.StartsWith("arquivo:", StringComparison.Ordinal))
            {
                // O arquivo recente e o encontrado na pasta têm destinos iguais,
                // mas cada fonte conhece palavras que a outra pode não conhecer.
                var primeiro = unicos[item.Chave];
                unicos[item.Chave] = new(primeiro.Tipo, primeiro.Titulo, primeiro.Onde, primeiro.Glifo,
                    primeiro.Chave, [primeiro.TudoNormal, item.TudoNormal], primeiro.Dado);
            }
        }
        foreach (var item in unicos.Values)
        {
            if ((++n & 255) == 0) ct.ThrowIfCancellationRequested();
            var p = Pontuar(item, q, tokens, tecla);
            if (p > 0) achados.Add((item, p));
        }
        ct.ThrowIfCancellationRequested();
        var grupos = achados
            .GroupBy(a => NomeDoGrupo(a.Item.Tipo))
            .Select(g => (Nome: g.Key, Melhor: g.Max(a => a.Pontos),
                Itens: g.OrderByDescending(a => a.Pontos).ThenBy(a => a.Item.Titulo.Length).ThenBy(a => a.Item.Titulo, StringComparer.CurrentCultureIgnoreCase)
                    .Select(a => a.Item).ToList()))
            .OrderByDescending(g => g.Melhor).ThenBy(g => OrdemDoGrupo(g.Nome))
            .ToList();
        var resultado = new List<GrupoPesquisaGeral>();
        var restam = total;
        foreach (var g in grupos)
        {
            if (restam <= 0) break;
            var itensDoGrupo = g.Itens.Take(Math.Min(porGrupo, restam)).ToList();
            restam -= itensDoGrupo.Count;
            resultado.Add(new GrupoPesquisaGeral(g.Nome, itensDoGrupo));
        }
        return resultado;
    }

    // ---------- catálogo: funções, módulos e ajustes ----------

    // A pesquisa pode abrir telas e campos. Ações que dependem da mensagem ou da conta
    // devem ser confirmadas pelo usuário na faixa, depois de conferir a seleção.
    internal static bool ApenasLocalizarNoCorreio(string id) =>
        id.StartsWith("correio.", StringComparison.Ordinal) && id is not
            (ComandosApp.CorreioPesquisar or ComandosApp.CorreioNovo or ComandosApp.CorreioAtualizar
             or ComandosApp.CorreioEmail or ComandosApp.CorreioPessoas or ComandosApp.CorreioCalendario
             or ComandosApp.CorreioTarefas or ComandosApp.CorreioConversa or ComandosApp.CorreioAjustes
             or "correio.contas" or "correio.adicionarConta" or "correio.pesquisaAvancada");

    /// <summary>Os módulos do trilho e os comandos das faixas (os itens dos menus como "Tipo › Correção"; menus com itens que só a janela
    /// conhece, como Recentes e Ano, ficam de fora). Cada comando compartilhado entra uma vez, com seu módulo de origem.
    /// O dado é o id do comando.</summary>
    public static IReadOnlyList<ItemPesquisaGeral> Funcoes()
    {
        var lista = new List<ItemPesquisaGeral>();
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var m in Faixas.Disponiveis)
        {
            var atalho = Modulos.TemAtalho(m) ? $"Ctrl+{Modulos.Numero(m)}" : null;
            lista.Add(new ItemPesquisaGeral(TipoResultadoGeral.Modulo, Modulos.Rotulo(m), atalho is null ? "Módulo" : $"Módulo · {atalho}",
                Modulos.Glifo(m), "modulo:" + m, [Modulos.Descricao(m), "ir para", "abrir", SinonimosDoModulo(m)], Modulos.Comando(m), m)
                { Atalhos = atalho is null ? [] : [atalho] });
        }
        // Complete o catálogo básico com as abas da página de mensagens, preservando a
        // ordem de comandos homônimos como Imprimir e os atalhos das outras páginas.
        // O Gemini reutiliza a navegação dos sites e a impressão de Relatórios. Preserve esses destinos na busca.
        var modulos = Faixas.Disponiveis.OrderBy(m => m == Modulo.Gemini);
        foreach (var f in modulos.Select(Faixas.Para).Append(GlifosDoCorreio.Faixa("")))
        {
            var m = f.Modulo;
            var rotulo = Modulos.Rotulo(m);
            foreach (var c in new[] { f.Primario, f.Secundario }.OfType<ComandoFaixa>())
                Acrescentar(c, rotulo);
            foreach (var aba in f.Abas)
                foreach (var c in aba.Comandos)
                    Acrescentar(c, f.SomenteComandos ? rotulo : $"{rotulo} › {aba.Nome}");
            foreach (var c in Faixas.CartoesDaTelaInicial(m))
                Acrescentar(c, $"{rotulo} › Começar");

            void Acrescentar(ComandoFaixa c, string onde)
            {
                if (c.Tipo == TipoComando.Menu)
                {
                    foreach (var i in c.Itens ?? [])
                        Item(i.Id, $"{c.Rotulo} › {i.Rotulo}", c.Glifo, onde, [c.TextoCompleto, i.TextoCompleto]);
                    return;
                }
                Item(c.Id, c.Rotulo, c.Glifo, onde, [c.Descricao]);
            }

            void Item(string id, string titulo, string glifo, string onde, string?[] palavras)
            {
                if (!ids.Add(id)) return;
                onde = (ApenasLocalizarNoCorreio(id) ? "Localizar na faixa · " : "Comando · ") + onde;
                var atalho = DicasComandos.Atalho(id, m);
                DicasComandos.Descricoes.TryGetValue(id, out var descricao);
                lista.Add(new ItemPesquisaGeral(TipoResultadoGeral.Funcao, titulo, atalho is null ? onde : $"{onde} · {atalho}",
                    string.IsNullOrEmpty(glifo) ? Glifos.Pesquisar : glifo, "funcao:" + id, [.. palavras, descricao], id, m)
                    { Atalhos = atalho?.Split(" ou ").Select(Tecla).ToArray() ?? [] });
            }
        }
        if (ids.Add(ComandoAparencia))
            lista.Add(new ItemPesquisaGeral(TipoResultadoGeral.Funcao, "Aparência e transparência", "Comando · Barra superior",
                Glifos.CamadasMapa, "funcao:" + ComandoAparencia,
                ["acrílico", "acrilico", "vidro", "desfoque", "blur", "transparência", "animações", "movimento"], ComandoAparencia));
        return lista;
    }

    static string SinonimosDoModulo(Modulo m) => m switch
    {
        Modulo.Ajustes => "configurações preferências opções",
        Modulo.Legislacao => "leis normas",
        Modulo.Acompanhamento => "planilha tramitação",
        Modulo.Alvaras => "alvará alvaras licença obra projeto aprovado lista",
        Modulo.Pdf => "projeto prancha recorte perguntas rampa PDF",
        Modulo.Cad => "dwg desenho projetos cotas escala conferência",
        Modulo.WhatsApp => "zap mensagens conversa chat extensões chrome",
        Modulo.Gemini => "ia inteligência artificial chat assistente google gemini web",
        Modulo.Imoveis => "qgis cadastro lotes",
        _ => "",
    };

    /// <summary>As categorias dos Ajustes (<see cref="CategoriasAjustes.Menu"/>) e as linhas e grupos que a página mostra. O dado é a
    /// <see cref="OpcaoAjusteTela"/> (a categoria inteira: título da categoria, sem alvo).</summary>
    public static IReadOnlyList<ItemPesquisaGeral> Ajustes(IEnumerable<OpcaoAjusteTela> opcoes)
    {
        var lista = new List<ItemPesquisaGeral>();
        static string Raiz(CategoriaAjustes c) => c.Pai is { } pai ? $"Ajustes › {CategoriasAjustes.De(pai).Titulo}" : "Ajustes";
        foreach (var c in CategoriasAjustes.Menu)
        {
            // Uma busca exata por "Legislação" continua abrindo primeiro o leitor, que tem o mesmo nome da categoria.
            var titulo = c.Tag == CategoriasAjustes.Legislacao ? $"{c.Titulo} · pesquisa e anexos" : c.Titulo;
            lista.Add(new ItemPesquisaGeral(TipoResultadoGeral.Ajuste, titulo, Raiz(c), c.Glifo, "ajuste:" + c.Tag,
                [c.Ajuda, "configurações"], new OpcaoAjusteTela(c.Tag, "", c.Titulo, c.Ajuda)));
        }
        foreach (var o in opcoes)
        {
            if (string.IsNullOrWhiteSpace(o.Titulo)) continue;
            var c = CategoriasAjustes.De(o.Categoria);
            var onde = o.EhGrupo || o.Grupo.Length == 0 ? $"{Raiz(c)} › {c.Titulo}" : $"{Raiz(c)} › {c.Titulo} › {o.Grupo}";
            lista.Add(new ItemPesquisaGeral(TipoResultadoGeral.Ajuste, o.Titulo, onde, c.Glifo,
                $"ajuste:{c.Tag}:{(o.EhGrupo ? "grupo" : o.Grupo)}:{o.Titulo}", [o.Ajuda], o));
        }
        return lista;
    }

    // ---------- catálogo: processos, arquivos, leis, planilha ----------

    /// <summary>O protocolo confirmado pelo leitor. Sem marcador válido, o código da pasta não identifica o processo.</summary>
    public static string? NumeroDoProcesso(Processo? p)
    {
        if (p is null) return null;
        var id = p.Numero?.ToString(CultureInfo.InvariantCulture) ?? p.Identificador;
        if (string.IsNullOrWhiteSpace(id) || id.StartsWith("PMVNI-ID-", StringComparison.OrdinalIgnoreCase)) return null;
        return p.Ano is { } a ? $"{id}/{a.ToString(CultureInfo.InvariantCulture)}" : id;
    }

    static string NomePublico(Processo p) => p.NomePasta.Contains("PMVNI-ID-", StringComparison.OrdinalIgnoreCase)
        ? $"{p.Requerente} {p.Ano}".Trim() : p.NomePasta;

    static bool Marcador(string nome) => nome.Equals(CriacaoProcesso.ArquivoIdentificador, StringComparison.OrdinalIgnoreCase);

    /// <summary>Uma linha por pasta de processo: o título é o requerente (ou o nome da pasta), o "onde" é "Processo 15004/2026". Dado: o <see cref="Processo"/>.</summary>
    public static IReadOnlyList<ItemPesquisaGeral> DeProcessos(IEnumerable<Processo> processos) =>
        processos.Select(p =>
        {
            var numero = NumeroDoProcesso(p);
            return new ItemPesquisaGeral(TipoResultadoGeral.Processo, p.Requerente ?? NomePublico(p), numero is null ? "Pasta de processo" : "Processo " + numero,
                Glifos.Pasta, "processo:" + p.Pasta.ToUpperInvariant(), [NomePublico(p), numero], p);
        }).ToList();

    /// <summary>Lista apenas os nomes dos arquivos da raiz e de um nível de subpastas. O limite vale
    /// para a varredura inteira, inclusive se todos os arquivos estiverem na pasta de um único processo.</summary>
    internal static List<(string Caminho, Processo? Processo)> ArquivosDosProcessos(
        IReadOnlyList<Processo> processos, CancellationToken ct = default, int limite = 20000, Action<string>? avisar = null)
    {
        bool incompleta = false;
        bool Ignorar(FileSystemInfo i)
        {
            try { return i.LinkTarget is not null || i.Attributes.HasFlag(FileAttributes.Hidden); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { incompleta = true; return true; }
        }
        var lista = new List<(string, Processo?)>();
        void LerPasta(Processo p, string pasta, bool raiz, bool etapa)
        {
            try
            {
                foreach (var f in new DirectoryInfo(pasta).EnumerateFiles())
                {
                    ct.ThrowIfCancellationRequested();
                    if (f.Name.StartsWith("~$", StringComparison.Ordinal) || raiz && Marcador(f.Name)) continue;
                    var incluir = f.Extension.ToLowerInvariant() switch
                    {
                        ".rpmvni" or ".pmvrel" => raiz || etapa,
                        ".pdf" or ".docx" or ".doc" => true,
                        ".odt" or ".xlsx" or ".xls" or ".ods" or ".dwg" or ".dxf" or ".jpg" or ".jpeg" or ".png"
                            or ".tif" or ".tiff" or ".txt" or ".rtf" or ".kml" or ".kmz" => !etapa,
                        _ => false,
                    };
                    if (!incluir || Ignorar(f)) continue;
                    lista.Add((f.FullName, p));
                    if (lista.Count > limite) return;
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException) { incompleta = true; }
        }
        foreach (var p in processos)
        {
            ct.ThrowIfCancellationRequested();
            if (lista.Count > limite) break;
            LerPasta(p, p.Pasta, raiz: true, etapa: false);
            if (lista.Count > limite) break;
            try
            {
                foreach (var d in new DirectoryInfo(p.Pasta).EnumerateDirectories())
                {
                    ct.ThrowIfCancellationRequested();
                    if (Ignorar(d)) continue;
                    var etapa = Etapas.PastaDeRelatorio(d.FullName) || d.Name.StartsWith("DESPACHO", StringComparison.OrdinalIgnoreCase);
                    LerPasta(p, d.FullName, raiz: false, etapa);
                    if (lista.Count > limite) break;
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException) { incompleta = true; }
        }
        if (incompleta) avisar?.Invoke("Algumas pastas não puderam ser lidas.");
        if (lista.Count > limite && lista.Count > 0)
        {
            lista.RemoveAt(lista.Count - 1);
            avisar?.Invoke($"Busca limitada aos primeiros {lista.Count} arquivos.");
        }
        return lista;
    }

    /// <summary>Arquivos achados nas pastas dos processos: <c>.rpmvni</c>/<c>.pmvrel</c> são relatórios (abrem no editor); <c>.docx</c>,
    /// <c>.doc</c> e <c>.pdf</c> das pastas <c>DESPACHO NN</c> são despachos (abrem no programa deles); os demais (1.0.0: DOCUMENTOS,
    /// PROJETO e a raiz do processo) são documentos, que também abrem no programa deles. Dado: o caminho.</summary>
    public static IReadOnlyList<ItemPesquisaGeral> DeArquivos(IEnumerable<(string Caminho, Processo? Processo)> arquivos) =>
        arquivos.Where(a => !Marcador(Path.GetFileName(a.Caminho)) ||
            a.Processo is not null && !string.Equals(Path.GetDirectoryName(a.Caminho),
                Path.TrimEndingDirectorySeparator(a.Processo.Pasta), StringComparison.OrdinalIgnoreCase)).Select(a =>
        {
            var ext = Path.GetExtension(a.Caminho);
            var relatorio = ext.Equals(".rpmvni", StringComparison.OrdinalIgnoreCase) || ext.Equals(".pmvrel", StringComparison.OrdinalIgnoreCase);
            var numero = NumeroDoProcesso(a.Processo);
            var pasta = Path.GetFileName(Path.GetDirectoryName(a.Caminho)) ?? "";
            var nomePublico = a.Processo is null ? null : NomePublico(a.Processo);
            var doProcesso = numero is not null ? " · Processo " + numero : nomePublico is not null ? " · " + nomePublico : "";
            var despacho = !relatorio && (pasta.StartsWith("DESPACHO", StringComparison.OrdinalIgnoreCase) || a.Processo is null);
            var tipo = relatorio ? TipoResultadoGeral.Relatorio : despacho ? TipoResultadoGeral.Despacho : TipoResultadoGeral.Documento;
            var naRaiz = a.Processo is not null && string.Equals(Path.GetDirectoryName(a.Caminho), a.Processo.Pasta, StringComparison.OrdinalIgnoreCase);
            var onde = tipo switch
            {
                TipoResultadoGeral.Relatorio => "Relatório" + doProcesso,
                TipoResultadoGeral.Despacho => "Despacho" + doProcesso + (pasta.StartsWith("DESPACHO", StringComparison.OrdinalIgnoreCase) ? " · " + pasta : ""),
                _ => "Documento" + doProcesso + (naRaiz ? "" : " · " + pasta),
            };
            var glifo = tipo switch { TipoResultadoGeral.Relatorio => Glifos.Relatorio, TipoResultadoGeral.Despacho => Glifos.Despacho, _ => Glifos.Documento };
            var palavra = tipo switch { TipoResultadoGeral.Relatorio => "relatório", TipoResultadoGeral.Despacho => "despacho", _ => "documento arquivo" };
            return new ItemPesquisaGeral(tipo, Path.GetFileName(a.Caminho), onde, glifo, "arquivo:" + a.Caminho.ToUpperInvariant(),
                [a.Processo?.Requerente, nomePublico, naRaiz ? null : pasta, palavra], a.Caminho);
        }).ToList();

    /// <summary>Relatórios abertos há pouco (Arquivo › Recentes). Dado: o caminho.</summary>
    public static IReadOnlyList<ItemPesquisaGeral> DeRecentes(IEnumerable<string> caminhos) =>
        caminhos.Select(c => new ItemPesquisaGeral(TipoResultadoGeral.Relatorio, Path.GetFileName(c), "Relatório recente",
            Glifos.Relatorio, "arquivo:" + c.ToUpperInvariant(), [Path.GetFileName(Path.GetDirectoryName(c)), "relatório recente"], c)).ToList();

    /// <summary>Os despachos já lidos pelo módulo Despachos: o arquivo que "Abrir" abriria (o .docx, senão o PDF). Dado: o caminho.</summary>
    public static IReadOnlyList<ItemPesquisaGeral> DeDespachos(IEnumerable<Despacho> despachos) =>
        despachos.Select(d => (d, Arquivo: d.Arquivos.FirstOrDefault(a => Path.GetExtension(a).ToLowerInvariant() is ".docx" or ".doc")
                                          ?? d.Arquivos.FirstOrDefault()))
            .Where(x => x.Arquivo is not null)
            .SelectMany(x => DeArquivos([(x.Arquivo!, x.d.Processo)]))
            .ToList();

    /// <summary>As leis anexadas: título, esfera e nome do arquivo original. Dado: o id do anexo.</summary>
    public static IReadOnlyList<ItemPesquisaGeral> DeLeis(IEnumerable<Anexo> leis) =>
        leis.Select(a => new ItemPesquisaGeral(TipoResultadoGeral.Lei, a.Titulo, "Lei · " + Esferas.Rotulo(a.Esfera), Glifos.Livro,
            "lei:" + a.Id, [a.ArquivoOriginal, "lei legislação"], a.Id)).ToList();

    /// <summary>Trechos achados pelo índice de texto das leis (já casados: entram com 150 pontos, abaixo de qualquer título). Dado: o
    /// <see cref="TrechoAchado"/> (a lei abre na página, com o termo procurado nela).</summary>
    public static IReadOnlyList<ItemPesquisaGeral> DeTrechos(IEnumerable<ResultadoPesquisa> resultados, IReadOnlyDictionary<string, Anexo> leis, string termo) =>
        resultados.Select(r => new ItemPesquisaGeral(TipoResultadoGeral.TrechoDeLei, Encurtar(r.Trecho, 120),
            $"{(leis.TryGetValue(r.AnexoId, out var a) ? a.Titulo : "Lei")} · p. {r.Pagina.ToString(CultureInfo.InvariantCulture)}{(r.Ocr ? " · OCR" : "")}",
            Glifos.Citacao, $"trecho:{r.AnexoId}:{r.Pagina.ToString(CultureInfo.InvariantCulture)}", null, new TrechoAchado(r, termo), pontosFixos: 150)).ToList();

    /// <summary>Os processos da planilha do Acompanhamento. Dado: a chave do processo (o número sem espaços).</summary>
    public static IReadOnlyList<ItemPesquisaGeral> DeAcompanhamento(IEnumerable<ProcessoAcompanhado> linhas) =>
        linhas.Where(l => l.Processo.Length > 0).Select(l => new ItemPesquisaGeral(TipoResultadoGeral.Acompanhamento,
            l.Requerente.Length > 0 ? $"{l.Processo} · {l.Requerente}" : l.Processo,
            "Acompanhamento" + (l.Status.Length > 0 ? " · " + l.Status : ""), Glifos.Grafico, "acompanhamento:" + l.Chave,
            [l.Chave, l.Status, "planilha"], l.Chave)).ToList();

    static string Encurtar(string s, int max)
    {
        var t = string.Join(' ', s.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return t.Length <= max ? t : t[..(max - 1)].TrimEnd() + "…";
    }
}
