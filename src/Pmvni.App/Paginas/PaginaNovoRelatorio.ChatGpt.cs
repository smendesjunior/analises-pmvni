using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Pmvni.Agentes;

namespace Pmvni.App;

public sealed partial class PaginaNovoRelatorio
{
    Provedor provedorDoMonitor;
    internal Provedor ProvedorDoMonitor
    {
        get => provedorDoMonitor;
        set
        {
            if (provedorDoMonitor == value) return;
            provedorDoMonitor = value;
            if (monitorChatGpt is not null) MostrarEtapas(etapasMostradas, execucaoAtivaNaBarra);
        }
    }
    MonitorAnaliseChatGpt? monitorChatGpt;
    internal MonitorAnaliseChatGpt? MonitorChatGpt
    {
        get => monitorChatGpt;
        set
        {
            var antes = monitorChatGpt;
            monitorChatGpt = value?.ComLeituraAnterior(antes);
            if (antes?.Roteiro?.Chave != value?.Roteiro?.Chave || (antes is null) != (value is null) || antes?.Percentual != value?.Percentual || antes?.RodadasConcluidas != value?.RodadasConcluidas
                || antes?.Auditoria != value?.Auditoria || antes?.Reauditoria != value?.Reauditoria || antes?.Revisao != value?.Revisao
                || antes?.ReauditoriaIntegral != value?.ReauditoriaIntegral || (antes?.Evidencias > 0) != (value?.Evidencias > 0)
                || antes?.RevalidandoVersao != monitorChatGpt?.RevalidandoVersao || antes?.Coleta != monitorChatGpt?.Coleta
                || (antes is not null && value is not null && CalibracaoProgresso.Aplica(antes, ProvedorDoMonitor) != CalibracaoProgresso.Aplica(value, ProvedorDoMonitor)))
                MostrarEtapas(etapasMostradas, execucaoAtivaNaBarra);
        }
    }
    internal PerfilRodadaChatGpt? PerfilChatGptAtivo { get; set; }
    internal string? AtividadeChatGpt { get; set; }

    static string TextoQgisChatGpt(MonitorAnaliseChatGpt dados) => dados.Qgis switch
    {
        "RELATORIO_PDF" => "PDF territorial consultado. Falta a consulta direta à base QGIS.",
        "CONSULTADA" => dados.Candidatos switch
        {
            0 => "Base consultada. Nenhum candidato retornado.",
            1 => "Base consultada. Uma feição candidata retornada.",
            int total => $"Base consultada. {total} feições candidatas retornadas.",
            _ => "Base consultada."
        },
        "INDISPONIVEL" => "Base indisponível. A tentativa ficou registrada na execução.",
        _ => "Aguardando a consulta local obrigatória."
    };

    static string ResumoAuditoria(MonitorAnaliseChatGpt m)
    {
        if (m.SomenteItens) return m.Auditoria.Texto;
        if (m.Revisao.VersaoDivergente) return "O relatório mudou após a conferência. A revisão anterior perdeu a validade.";
        if (m.Auditoria.Total == 0) return m.Auditoria.Texto;
        var revisao = m.Revisao.Integral ? "Revisão integral confirmada para esta versão." : "Revisão integral ainda não confirmada.";
        var movimento=m.Auditoria.Devolvidos>0 ? m.Auditoria.Atividade+". " : "";
        return movimento+$"{m.Revisao.Secoes}/{m.SecoesDaAuditoria} seções auditadas · {m.Revisao.Controles}/8 controles finais. {revisao}";
    }

    Border IndicadorDoPlano(string titulo, int valor, int total, string legenda)
    {
        var cartao = Cartao();
        var corpo = new StackPanel { Margin = new Thickness(16, 12, 16, 12), Spacing = 6 };
        corpo.Children.Add(Texto(titulo, "MnCorpoForte"));
        var formato = total > 0 ? $"{valor} / {total}" : "—";
        var linha = new LinhaComAcoes { LarguraMinimaDoTexto = 94 };
        var texto = Texto(formato, "MnValorIndicador");
        linha.Children.Add(texto);
        linha.Children.Add(MatrizDePontos(valor, total, false));
        AutomationProperties.SetName(texto, $"{titulo}. {formato}. {legenda}");
        corpo.Children.Add(linha);
        corpo.Children.Add(Texto(legenda, "MnLegendaQuebra"));
        cartao.Child = corpo;
        return cartao;
    }

    void MostrarResumoChatGpt(MonitorAnaliseChatGpt dados)
    {
        Adicionar(TituloDePagina(Glifos.Painel, "Resumo da análise", $"{OrquestradorAnalise.NomeDoPlugin(ProvedorDoMonitor)} · Conta {Provedores.Nome(ProvedorDoMonitor)}"), 0);
        if (!dados.Reauditoria && dados.Rodadas.Count > 0)
        {
            var grade = new GradeAdaptavel { MaxColunas = 4, LarguraMinima = 190, Espaco = 12 };
            grade.Children.Add(IndicadorDoPlano("Seções com resultado", dados.VerificacoesInformadas, dados.TotalVerificacoes,
                $"{dados.NaoVerificaveis} {(dados.NaoVerificaveis == 1 ? "não verificável" : "não verificáveis")} · " +
                $"{dados.NaoAplicaveis} {(dados.NaoAplicaveis == 1 ? "não aplicável" : "não aplicáveis")}"));
            var abertos = dados.Rodadas.Count(r => r.Reaberta);
            grade.Children.Add(IndicadorDoPlano("Grupos conferidos", dados.GruposConcluidos, dados.Rodadas.Count,
                (dados.VerificacoesConcluidas == 1 ? "1 seção na matriz" : $"{dados.VerificacoesConcluidas} seções na matriz") +
                (abertos == 1 ? " · 1 grupo reaberto" : abertos > 0 ? $" · {abertos} grupos reabertos" : "")));
            grade.Children.Add(IndicadorDoPlano("Evidências vinculadas", dados.Vinculadas, dados.Evidencias,
                "Cada evidência conta uma vez no total."));
            grade.Children.Add(IndicadorDoPlano("Itens auditados", dados.Auditoria.Feitos, dados.Auditoria.Total,
                dados.Auditoria.Atividade));
            Adicionar(grade, 14);
            var alertas = dados.Rodadas.Where(r => r.Ambigua || r.Reaberta || r.NaoVerificaveis > 0)
                .Select(r => $"{r.Grupos[0].Id:00} · {r.Grupos[0].Nome} — " +
                    (r.Ambigua ? "registro inconsistente" : r.Reaberta ? "reaberto" : "há seção não verificável")).ToList();
            if (alertas.Count > 0) Adicionar(CartaoChatGpt("Pontos de atenção", string.Join(Environment.NewLine, alertas)), 12);
        }
        else if (!dados.Reauditoria)
            Adicionar(CartaoChatGpt("Plano de trabalho", "Aguardando o plano de grupos do plugin."), 14);
        var entregue = etapasMostradas.Length > 0 && etapasMostradas.All(e => e.Estado == EstadoEtapa.Feita);
        var etapa = dados.ReauditoriaIntegral ? "Reauditoria do relatório" : dados.SomenteItens ? "Reauditoria dos itens" : "Auditoria final";
        var resumo = dados.ReauditoriaIntegral && dados.Auditoria.Total > 0 ? dados.Auditoria.Texto + " · " + ResumoAuditoria(dados) : ResumoAuditoria(dados);
        Adicionar(CartaoChatGpt(etapa, resumo), 12);
        if (!dados.SomenteItens && dados.Resultados is { } i)
            Adicionar(CartaoChatGpt((i.Total == 1 ? "Situação de 1 item" : $"Situações de {i.Total} itens") + (dados.CoberturaConfirmada ? "" : " · preliminar"),
                $"Atende {i.Atende}   ·   Não atende {i.NaoAtende}   ·   Não comprovado {i.Comprovar}   ·   Divergência interna {i.Divergencias}   ·   Decisão do analista {i.Decisao}" +
                (i.Outros > 0 ? $"   ·   Outros {i.Outros}" : "")), 12);
        if (AtividadeChatGpt is { Length: > 0 } atividade)
            Adicionar(CartaoChatGpt("Atividade da análise", atividade), 12);
        if (!dados.Reauditoria) Adicionar(CartaoChatGpt("Consulta QGIS", TextoQgisChatGpt(dados)), 12);
        Adicionar(CartaoChatGpt(entregue && !dados.CoberturaConfirmada ? "Entrega com conferência pendente" : "Relatório técnico",
            entregue
                ? dados.CoberturaConfirmada ? "Pacote conferido e salvo para revisão."
                    : "O Editor confirmou a entrega. Confira os pontos em aberto antes de concluir a revisão técnica. Os 100% indicam o fim da execução."
                : "Os achados serão apresentados no relatório editável após a auditoria e a validação do pacote."), 12);
    }

    Border CartaoChatGpt(string titulo, string texto, string? detalhe = null)
    {
        var cartao = Cartao();
        var corpo = new StackPanel { Margin = new Thickness(16, 12, 16, 12), Spacing = 5 };
        corpo.Children.Add(Texto(titulo, "MnCorpoForte"));
        corpo.Children.Add(Texto(texto, "MnCorpo"));
        if (!string.IsNullOrWhiteSpace(detalhe)) corpo.Children.Add(Texto(detalhe, "MnSecundario"));
        cartao.Child = corpo;
        return cartao;
    }

    internal static async Task<Microsoft.UI.Xaml.Media.Imaging.SvgImageSource> CarregarMarcaOpenAI()
    {
        using var marca = typeof(PaginaNovoRelatorio).Assembly.GetManifestResourceStream("Pmvni.App.openai.svg")
            ?? throw new InvalidDataException("Marca OpenAI ausente.");
        using var fluxo = new MemoryStream();
        marca.CopyTo(fluxo);
        fluxo.Position = 0;
        var imagem = new Microsoft.UI.Xaml.Media.Imaging.SvgImageSource { RasterizePixelWidth = 78 };
        var status = await imagem.SetSourceAsync(fluxo.AsRandomAccessStream());
        if (status != Microsoft.UI.Xaml.Media.Imaging.SvgImageSourceLoadStatus.Success)
            throw new InvalidDataException("Falha ao carregar a marca OpenAI: " + status);
        return imagem;
    }

    static Task<Microsoft.UI.Xaml.Media.Imaging.SvgImageSource>? marcaOpenAI;

    FrameworkElement CartoesDosGrupos(IEnumerable<RodadaDoMonitorChatGpt> rodadas, bool mostrarModelo, EstadoEtapa estadoEtapa)
    {
        var grade = new PainelQuebra { Espaco = 8, EspacoLinhas = 8, AlturaUniforme = true };
        foreach (var rodada in rodadas)
        {
            var grupo = rodada.Grupos[0];
            var estado = rodada.Ambigua ? "Registro inconsistente" : rodada.Reaberta ? "Reaberto para conferência" :
                rodada.Confirmada ? "Grupo conferido" : rodada.Realizadas == rodada.Verificacoes
                ? "Aguardando conferência" : rodada.Realizadas > 0 || rodada.Registradas > 0 ? "Em análise" : "Aguardando evidências";
            var modelo = (rodada.PerfilConfirmado ? "Confirmado · " : "Previsto · ") + rodada.Perfil.Texto;
            var detalhe = $"{rodada.Vinculadas} evidências vinculadas · {rodada.Registradas} registradas pelo grupo";
            if (rodada.NaoVerificaveis > 0) detalhe += $" · {rodada.NaoVerificaveis} sem comprovação";
            if (rodada.NaoAplicaveis > 0) detalhe += $" · {rodada.NaoAplicaveis} não aplicáveis";
            var cartao = CartaoChatGpt($"{grupo.Id:00} · {grupo.Nome}", $"{rodada.Realizadas}/{rodada.Verificacoes} seções · {estado}",
                detalhe + Environment.NewLine + modelo);
            cartao.MaxWidth = 260;
            var corpo = (StackPanel)cartao.Child;
            var barra = new ProgressBar { Minimum = 0, Maximum = 100, Value = rodada.Percentual };
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(barra, $"Progresso de {grupo.Nome}");
            corpo.Children.Add(barra);
            var linhas = rodada.Plano.Select(p => $"Seção {p.Secao} · {p.Resultado ?? (p.Estado == "concluida" ? "Registrada" : "Pendente")}");
            ToolTipService.SetToolTip(cartao, string.Join(Environment.NewLine, linhas) + Environment.NewLine + modelo);
            grade.Children.Add(cartao);
        }
        if (mostrarModelo)
        {
            var perfil = PerfilChatGptAtivo;
            var bloco = Cartao();
            bloco.Width = 260;
            var linha = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12, Margin = new Thickness(16, 12, 16, 12) };
            var logo = new Image { Width = 26, Height = 26 };
            if (ProvedorDoMonitor != Provedor.ChatGpt)
            {
                logo.Source = ProvedorDoMonitor == Provedor.Claude
                    ? new Microsoft.UI.Xaml.Media.Imaging.SvgImageSource(new Uri("ms-appx:///Recursos/Provedores/claude-color.svg"))
                    : new Microsoft.UI.Xaml.Media.Imaging.BitmapImage(new Uri("ms-appx:///Recursos/Provedores/antigravity.png"));
            }
            else logo.Loaded += async (_, _) =>
            {
                try { logo.Source = await (marcaOpenAI ??= CarregarMarcaOpenAI()); }
                catch (Exception erro) { marcaOpenAI = null; RegistroErros.Gravar("monitor.marca-openai", erro); }
            };
            linha.Children.Add(new Border { Child = logo, Width = 38, Height = 38, CornerRadius = MotorInterface.RaioDestaque,
                Background = new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.White), VerticalAlignment = VerticalAlignment.Center });
            var rotulo = new StackPanel { Spacing = 2, MaxWidth = 176, VerticalAlignment = VerticalAlignment.Center };
            if (perfil?.Papel is { } papel) rotulo.Children.Add(Texto(papel, "MnSecundario"));
            rotulo.Children.Add(Texto(perfil?.Modelo ?? Provedores.Nome(ProvedorDoMonitor), "MnCorpoForte"));
            rotulo.Children.Add(Texto(perfil is null ? (estadoEtapa == EstadoEtapa.Agora ? "Aguardando perfil ativo" : "Sem modelo ativo")
                : DetalhesDasEtapas.NomeDoEsforco(perfil.Esforco) is { } nivel ? "Esforço " + nivel : "Esforço não informado", "MnSecundario"));
            linha.Children.Add(rotulo);
            bloco.Child = linha;
            grade.Children.Add(bloco);
        }
        return grade;
    }

    FrameworkElement FaixaDaEtapaChatGpt(MonitorAnaliseChatGpt dados, string? etapa, EstadoEtapa estado)
    {
        var corpo = new StackPanel { Padding = new Thickness(62, 0, 16, 16), Spacing = 10 };
        if (estado is EstadoEtapa.Agora or EstadoEtapa.Erro && AtividadeChatGpt is { Length: > 0 } atividade)
            corpo.Children.Add(Texto(atividade, "MnSecundario"));
        Border? qgis = null;
        if (etapa == "analisar_grupos")
        {
            qgis = CartaoChatGpt("Consulta QGIS", TextoQgisChatGpt(dados));
            qgis.HorizontalAlignment = HorizontalAlignment.Left;
            var barra = new ProgressBar { Minimum = 0, Maximum = 100, Value = dados.Qgis == "CONSULTADA" ? 100 : 0 };
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(barra, "Consulta QGIS. " + TextoQgisChatGpt(dados));
            ((StackPanel)qgis.Child).Children.Add(barra);
            corpo.Children.Add(qgis);
        }
        if (etapa is "analisar_grupos" or "auditar_relatorio")
        {
            if (etapa == "auditar_relatorio")
            {
                corpo.Children.Add(Texto(dados.Auditoria.Texto, "MnCorpo"));
                if (!dados.SomenteItens && dados.Auditoria.Total > 0) corpo.Children.Add(Texto(ResumoAuditoria(dados), "MnSecundario"));
                if (dados.Auditoria.Total > 0 || dados.Auditoria.Concluida)
                {
                    var barra = new ProgressBar { Maximum = 100, Value = 100 * dados.FracaoDaAuditoria };
                    Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(barra, dados.Auditoria.Texto);
                    corpo.Children.Add(barra);
                }
            }
            else if (dados.Rodadas.Count == 0)
                corpo.Children.Add(Texto("Aguardando a leitura do plano do plugin.", "MnLegenda"));
            var grade = CartoesDosGrupos(etapa == "analisar_grupos" ? dados.Rodadas : [], estado == EstadoEtapa.Agora, estado);
            grade.HorizontalAlignment = HorizontalAlignment.Left;
            if (qgis is not null)
                grade.SizeChanged += (_, e) => qgis.Width = e.NewSize.Width;
            corpo.Children.Add(grade);
        }
        else
        {
            var texto = etapa == "preparar_fontes"
                ? $"O Editor confere a conta {Provedores.Nome(ProvedorDoMonitor)} e a seleção de documentos."
                : "O plugin gera o .rpmvni. O Editor confere o pacote e salva na etapa de despacho.";
            corpo.Children.Add(Texto(texto, "MnSecundario"));
        }
        return corpo;
    }
}
