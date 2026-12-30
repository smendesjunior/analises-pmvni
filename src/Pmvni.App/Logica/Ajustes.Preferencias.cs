using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Pmvni.App;

public sealed partial class Ajustes
{
    internal const string NomePreferencias = "Preferências do Editor PMVNI.json";
    const string FormatoPreferencias = "pmvni.editor.preferencias";
    const int VersaoPreferencias = 1;

    // A inclusão é explícita. Não transferir texto livre, caminhos, dados profissionais, contas,
    // aceites, rotas, assinaturas, prévias de mensagens, histórico ou estado da sessão.
    sealed record OpcaoPortatil(string Titulo, Action<Ajustes, Ajustes> Copiar, bool AoReabrir = false);
    static readonly Dictionary<string, OpcaoPortatil> Portateis = new(StringComparer.Ordinal)
    {
        ["tema"] = new("Tema", (a, p) => a.Tema = p.Tema),
        ["mica_alt"] = new("Fundo Mica Alt", (a, p) => a.MicaAlt = p.MicaAlt),
        ["animacoes"] = new("Animações", (a, p) => a.Animacoes = p.Animacoes),
        ["transparencia"] = new("Transparência", (a, p) => a.Transparencia = p.Transparencia),
        ["vidro"] = new("Transparência do vidro", (a, p) => a.Vidro = p.Vidro),
        ["desfoque"] = new("Desfoque", (a, p) => a.Desfoque = p.Desfoque),
        ["abrir_em"] = new("Módulo inicial", (a, p) => a.AbrirEm = p.AbrirEm, true),
        ["lembrar_janela"] = new("Lembrar posição e tamanho", (a, p) => a.LembrarJanela = p.LembrarJanela, true),
        ["antecipar_sites"] = new("Pré-carregar sites", (a, p) => a.AnteciparSites = p.AnteciparSites, true),
        ["iniciar_correio"] = new("Iniciar e-mail em segundo plano", (a, p) => a.IniciarCorreio = p.IniciarCorreio, true),
        ["iniciar_whatsapp"] = new("Iniciar WhatsApp em segundo plano", (a, p) => a.IniciarWhatsApp = p.IniciarWhatsApp, true),
        ["visual_whatsapp"] = new("Visual do WhatsApp", (a, p) => a.VisualWhatsApp = p.VisualWhatsApp),
        ["faixa_rotulos"] = new("Rótulos da faixa", (a, p) => a.FaixaRotulos = p.FaixaRotulos),
        ["trilho_expandido"] = new("Nomes no menu lateral", (a, p) => a.TrilhoExpandido = p.TrilhoExpandido),
        ["avisos_layout"] = new("Avisos de layout", (a, p) => a.AvisosLayout = p.AvisosLayout),
        ["zoom_inicial"] = new("Zoom inicial", (a, p) => a.ZoomInicial = p.ZoomInicial),
        ["lista_secoes"] = new("Lista de seções", (a, p) => a.ListaSecoes = p.ListaSecoes),
        ["lembrar_paineis"] = new("Lembrar painéis", (a, p) => a.LembrarPaineis = p.LembrarPaineis, true),
        ["marcas_revisao"] = new("Marcas de revisão", (a, p) => a.MarcasRevisao = p.MarcasRevisao),
        ["intervalo_autosave_s"] = new("Salvamento automático", (a, p) => a.IntervaloAutosaveS = p.IntervaloAutosaveS),
        ["recuperacao_dias"] = new("Prazo de recuperação", (a, p) => a.RecuperacaoDias = p.RecuperacaoDias, true),
        ["recentes_max"] = new("Limite de arquivos recentes", (a, p) => a.RecentesMax = p.RecentesMax),
        ["processos_ordem"] = new("Ordem dos processos", (a, p) => a.ProcessosOrdem = p.ProcessosOrdem),
        ["arquivos_exibicao"] = new("Exibição dos arquivos", (a, p) => a.ArquivosExibicao = p.ArquivosExibicao),
        ["arquivos_agrupar"] = new("Agrupamento dos arquivos", (a, p) => a.ArquivosAgrupar = p.ArquivosAgrupar),
        ["arquivos_ordenar"] = new("Ordem dos arquivos", (a, p) => a.ArquivosOrdenar = p.ArquivosOrdenar),
        ["arquivos_decrescente"] = new("Arquivos em ordem decrescente", (a, p) => a.ArquivosDecrescente = p.ArquivosDecrescente),
        ["despachos_agrupar"] = new("Agrupamento dos despachos", (a, p) => a.DespachosAgrupar = p.DespachosAgrupar),
        ["despachos_ordem"] = new("Ordem dos despachos", (a, p) => a.DespachosOrdem = p.DespachosOrdem),
        ["despacho_abrir_pdf"] = new("Abrir PDF do despacho", (a, p) => a.DespachoAbrirPdf = p.DespachoAbrirPdf),
        ["mostrar_certificado_despacho"] = new("Exibir certificado no despacho", (a, p) => a.MostrarCertificadoDespacho = p.MostrarCertificadoDespacho),
        ["mostrar_certificado_carimbo"] = new("Exibir certificado no carimbo", (a, p) => a.MostrarCertificadoCarimbo = p.MostrarCertificadoCarimbo),
        ["acompanhamento_detectar"] = new("Preenchimento no Acompanhamento", (a, p) => a.AcompanhamentoDetectar = p.AcompanhamentoDetectar),
        ["acompanhamento_resumo"] = new("Resumo do Acompanhamento", (a, p) => a.AcompanhamentoResumo = p.AcompanhamentoResumo),
        ["legislacao_escopo"] = new("Pesquisa na legislação", (a, p) => a.LegislacaoEscopo = p.LegislacaoEscopo),
        ["plugin_da_analise"] = new("Plugin da análise", (a, p) => a.PluginDaAnalise = p.PluginDaAnalise),
        ["modelo_cad"] = new("Modelo do CAD", (a, p) => a.ModeloCad = p.ModeloCad),
        ["modelo_pdf"] = new("Modelo do PDF", (a, p) => a.ModeloPdf = p.ModeloPdf),
        ["confirmar_cancelar"] = new("Confirmar cancelamento da análise", (a, p) => a.ConfirmarCancelar = p.ConfirmarCancelar),
        ["confirmar_fechar"] = new("Confirmar fechamento", (a, p) => a.ConfirmarFechar = p.ConfirmarFechar),
        ["atualizar_automaticamente"] = new("Atualizações automáticas", (a, p) => a.AtualizarAutomaticamente = p.AtualizarAutomaticamente),
    };

    // Identificadores dos catálogos locais podem conter texto arbitrário. Só são portáteis os
    // modelos conhecidos pelo próprio Editor, inclusive quando se importa sem conexão.
    static readonly HashSet<string> ModelosPortateis = ModeloPrancha.Opcoes(
        CatalogoIa.Reserva(FonteIa.Codex).Modelos,
        CatalogoIa.Reserva(FonteIa.ClaudeCode).Modelos,
        CatalogoIa.ModelosAntigravity.SelectMany(m => m.Niveis.Select(n => m.Id + "-" + n)))
        .Select(m => m.Chave).ToHashSet(StringComparer.Ordinal);

    static bool ModeloPortatil(string chave, JsonNode? valor) => chave is not ("modelo_cad" or "modelo_pdf")
        || valor is JsonValue v && v.TryGetValue<string>(out var nome) && ModelosPortateis.Contains(nome);

    internal JsonObject ExportarPreferencias()
    {
        if (SomenteLeitura) throw new InvalidDataException("Reabra o Editor para carregar os ajustes antes de exportar.");
        var dados = DadosParaGravacao();
        var opcoes = new JsonObject();
        foreach (var chave in Portateis.Keys)
            if (ModeloPortatil(chave, dados[chave])) opcoes[chave] = dados[chave]?.DeepClone();
        ValidarPreferencias(opcoes);
        return new JsonObject { ["formato"] = FormatoPreferencias, ["versao"] = VersaoPreferencias, ["preferencias"] = opcoes };
    }

    internal static void GravarPreferencias(string destino, JsonObject arquivo)
    {
        if (!Path.GetExtension(destino).Equals(".json", StringComparison.OrdinalIgnoreCase)
            || Path.GetFileName(destino).Equals(NomeArquivo, StringComparison.OrdinalIgnoreCase)
            || Path.GetFileName(destino).Equals("ajustes.anterior.json", StringComparison.OrdinalIgnoreCase)
            || Path.GetFileName(destino).Equals("dados.json", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Escolha outro nome de arquivo JSON para as preferências.");
        GravarArquivo(destino, arquivo);
    }

    internal static JsonObject LerPreferencias(string caminho)
    {
        const int limite = 64 * 1024;
        using var arquivo = File.OpenRead(caminho);
        if (arquivo.Length > limite) throw new InvalidDataException("O arquivo de preferências excede 64 KB.");
        var bytes = new byte[(int)arquivo.Length];
        arquivo.ReadExactly(bytes);
        ReadOnlySpan<byte> json = bytes;
        if (json.StartsWith(Encoding.UTF8.Preamble)) json = json[Encoding.UTF8.Preamble.Length..];
        try
        {
            return JsonNode.Parse(json, documentOptions: new JsonDocumentOptions { AllowDuplicateProperties = false, MaxDepth = 4 })
                as JsonObject ?? throw new InvalidDataException("Escolha um arquivo de preferências do Editor.");
        }
        catch (JsonException) { throw new InvalidDataException("O JSON está incompleto, contém campos repetidos ou não é válido."); }
    }

    static Ajustes ValidarPreferencias(JsonObject opcoes)
    {
        if (opcoes.Count == 0 || opcoes.Any(p => !Portateis.ContainsKey(p.Key)))
            throw new InvalidDataException("O arquivo está vazio ou contém opções que não podem ser transferidas.");
        // O leitor do perfil substitui opções inválidas pelo padrão. Na importação isso seria
        // uma alteração não solicitada, então cada valor deve voltar idêntico, inclusive o tipo.
        var lidos = LerAjustes(opcoes);
        var validos = lidos.DadosParaGravacao();
        foreach (var (chave, valor) in opcoes)
            if (!ModeloPortatil(chave, valor) || !JsonNode.DeepEquals(valor, validos[chave])
                || validos[chave]!.AsValue().TryGetValue<int>(out _) && Inteiro(opcoes, chave) is null)
                throw new InvalidDataException($"Valor inválido para “{Portateis[chave].Titulo}”.");
        return lidos;
    }

    internal ImportacaoPreferencias PrepararImportacao(JsonObject arquivo)
    {
        if (SomenteLeitura) throw new InvalidDataException("Reabra o Editor para carregar os ajustes antes de importar.");
        try
        {
            if (arquivo.Count != 3 || Texto(arquivo, "formato") != FormatoPreferencias || arquivo["preferencias"] is not JsonObject opcoes)
                throw new InvalidDataException("Escolha um arquivo de preferências exportado pelo Editor PMVNI.");
            if (Inteiro(arquivo, "versao") != VersaoPreferencias)
                throw new InvalidDataException("Versão de preferências incompatível com este Editor.");
            return ImportacaoPreferencias.Preparar(this, opcoes);
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or ArgumentException)
        {
            throw new InvalidDataException("O arquivo de preferências contém dados inválidos.");
        }
    }

    internal sealed class ImportacaoPreferencias
    {
        readonly Ajustes destino, proposta;
        readonly JsonObject anteriores = new(), novos = new();
        internal int Quantidade => novos.Count;
        internal bool AoReabrir => novos.Any(p => Portateis[p.Key].AoReabrir);
        internal string Resumo { get; }
        internal bool Muda(string chave) => novos.ContainsKey(chave);

        internal static ImportacaoPreferencias Preparar(Ajustes destino, JsonObject opcoes) =>
            new(destino, ValidarPreferencias(opcoes), opcoes);

        ImportacaoPreferencias(Ajustes destino, Ajustes proposta, JsonObject opcoes)
        {
            this.destino = destino;
            this.proposta = proposta;
            var atuais = destino.DadosParaGravacao();
            var linhas = new List<string>();
            var preservarRecentes = opcoes.ContainsKey("recentes_max") && proposta.RecentesMax < destino.Recentes.Count;
            foreach (var (chave, campo) in Portateis)
            {
                if (!opcoes.TryGetPropertyValue(chave, out var valor) || JsonNode.DeepEquals(atuais[chave], valor)
                    || chave == "recentes_max" && preservarRecentes) continue;
                anteriores[chave] = atuais[chave]!.DeepClone();
                novos[chave] = valor!.DeepClone();
                var quando = campo.AoReabrir ? " (ao reabrir)" : "";
                linhas.Add($"• {campo.Titulo} — {Exibir(chave, atuais[chave]!)} → {Exibir(chave, valor)}{quando}");
            }
            if (linhas.Count == 0) linhas.Add("Nenhuma alteração a aplicar.");
            if (preservarRecentes) linhas.Add("O limite de recentes será mantido para preservar a lista atual.");
            Resumo = string.Join("\n", linhas);
        }

        static string Exibir(string chave, JsonNode valor)
        {
            if (valor.AsValue().TryGetValue<bool>(out var sim)) return sim ? "sim" : "não";
            var texto = valor.ToString();
            return chave switch
            {
                "tema" => TextosTema.De(texto),
                "vidro" => texto + "%",
                "desfoque" => texto + " px",
                "intervalo_autosave_s" => texto + " s",
                "recuperacao_dias" => texto + " dias",
                "abrir_em" => texto == "ultimo" ? "Último usado" : Modulos.Rotulo(Enum.Parse<Modulo>(texto)),
                "modelo_cad" or "modelo_pdf" => ModelosPortateis.Contains(texto) ? ModeloPrancha.Ler(texto).Nome : "modelo local",
                _ => texto switch
                {
                    "numero" => "número", "automatico" => "automático", "icones" => "só ícones",
                    "pagina" => "página inteira", "largura" => "ajustar largura", "100" => "100 %",
                    "confortavel" => "confortável", "indicador" => "indicador no rodapé", "faixas" => "faixas no topo",
                    "lei" => "nesta lei", "todas" => "em todas as leis", "chatgpt" => "ChatGPT",
                    "claude" => "Claude", "antigravity" => "Antigravity", _ => texto
                }
            };
        }

        // Conferência dentro do mutex de Ajustes. Uma janela que alterou outra opção pode
        // continuar trabalhando. Um conflito na mesma opção exige uma nova prévia.
        internal void ConferirDisco(JsonObject? locais, JsonObject disco, string arquivo)
        {
            if (locais is null || !string.Equals(destino.perfil, arquivo, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("O perfil local mudou. Reabra o Editor antes de importar.");
            if (Muda("recentes_max") && disco["recentes"]!.AsArray().Count > proposta.RecentesMax)
                throw new InvalidDataException("A lista de arquivos recentes mudou. Importe novamente.");
            if (novos.Any(p => !JsonNode.DeepEquals(locais[p.Key], disco[p.Key])
                    && !JsonNode.DeepEquals(p.Value, disco[p.Key])))
                throw new InvalidDataException("Outra janela alterou uma das preferências. Reabra o Editor antes de importar.");
        }

        internal async Task<bool> AplicarAsync(string raizDados, Func<string, Task<bool>> confirmar)
        {
            if (Quantidade == 0 || !await confirmar(Resumo)) return false;
            var copia = destino.Capturar() with { Importacao = this };
            if (destino.SomenteLeitura || anteriores.Any(p => !JsonNode.DeepEquals(p.Value, copia.Dados[p.Key]))
                || Muda("recentes_max") && destino.Recentes.Count > proposta.RecentesMax)
                throw new InvalidDataException("Os ajustes mudaram desde a prévia. Importe novamente.");
            foreach (var (chave, valor) in novos) copia.Dados[chave] = valor!.DeepClone();
            var id = Interlocked.Increment(ref destino.pedido);
            Interlocked.Exchange(ref destino.pendente, 0);
            if (!destino.Gravar(raizDados, copia, id, restaurar: false))
                throw new IOException("Outra gravação dos ajustes está em andamento. Tente novamente.");
            foreach (var (chave, _) in novos) Portateis[chave].Copiar(destino, proposta);
            return true;
        }
    }
}
