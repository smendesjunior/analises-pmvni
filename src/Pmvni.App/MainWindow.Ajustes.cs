using System.Globalization;
using System.Reflection;
using System.Text.Json.Nodes;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Pmvni.Agentes;
using Pmvni.Composicao;
using Pmvni.Composicao.Web;
using Pmvni.Legislacao;
using Pmvni.Revisao;

namespace Pmvni.App;

/// <summary>Ajustes, tema, Recentes e Comparar com o original (Tarefa 11; desenho §5.5, §8.5 e §9): a página Ajustes (tema, intervalo do
/// salvamento automático, pasta de recuperação, versões), o menu Exibir › Tema, o menu Arquivo › Recentes (só o que ainda existe) e a
/// janela "Comparar com o original". As escolhas ficam em <c>ajustes.json</c> (<see cref="Ajustes"/>); nada disso entra no pacote.</summary>
public sealed partial class MainWindow
{
    bool atualizandoAjustes;
    bool haRecentes;

    // ---------- acessores ----------
    internal ElementTheme TemaAtual => Raiz.ActualTheme;
    internal bool PaginaAjustesVisivel => PaginaDeAjustes.Visibility == Visibility.Visible;

    /// <summary>As caixas de escolha da página: cada opção tem o texto e o valor guardado em ajustes.json.</summary>
    static readonly (string Valor, string Texto)[] TextosRotulos = [("automatico", "Automático"), ("sempre", "Sempre"), ("icones", "Só ícones")];
    static readonly (string Valor, string Texto)[] TextosAvisos = [("indicador", "Indicador no rodapé"), ("faixas", "Faixas no topo")];
    static readonly (string Valor, string Texto)[] TextosZoom = [("largura", "Ajustar largura"), ("pagina", "Página inteira"), ("100", "100 %")];
    static readonly (string Valor, string Texto)[] TextosOrdemProcessos = [("numero", "Número"), ("data", "Data"), ("requerente", "Requerente")];
    static readonly (string Valor, string Texto)[] TextosAgrupar = [("data", "Por data"), ("processo", "Por processo")];
    static readonly (string Valor, string Texto)[] TextosOrdemDespachos = [("recentes", "Mais recentes primeiro"), ("antigos", "Mais antigos primeiro")];
    static readonly (string Valor, string Texto)[] TextosEscopo = [("lei", "Nesta lei"), ("todas", "Em todas as leis")];
    static readonly (string Valor, string Texto)[] TextosArquivosExibicao = [("lista", "Lista"), ("miniaturas", "Miniaturas")];
    static readonly (string Valor, string Texto)[] TextosArquivosAgrupar = [("etapa", "Por etapa"), ("tipo", "Por tipo"), ("data", "Por data"), ("nenhum", "Sem grupos")];
    static readonly (string Valor, string Texto)[] TextosArquivosOrdenar = [("nome", "Nome"), ("data", "Data"), ("tipo", "Tipo")];

    void IniciarAjustes()
    {
        var p = PaginaDeAjustes;
        TrilhoModulos.ExpansaoAlterada += expandido =>
        {
            Raiz.ColumnDefinitions[0].Width = new GridLength(TrilhoModulos.LarguraReservada);
            if (expandido == ajustes.TrilhoExpandido || Autoteste.Ativo) return;
            ajustes.TrilhoExpandido = expandido;
            SalvarAjustes();
        };
        static void Preencher(ComboBox c, IEnumerable<(object Valor, string Texto)> itens)
        {
            foreach (var (valor, texto) in itens) c.Items.Add(new ComboBoxItem { Content = texto, Tag = valor });
        }
        Preencher(p.CaixaIntervalo, Ajustes.Intervalos.Select(s => ((object)s, s + " segundos")));
        Preencher(p.CaixaTema, Ajustes.Temas.Select(t => ((object)t, TextosTema.De(t))));
        Preencher(p.CaixaAbrirEm, Ajustes.OpcoesAbrirEm.Select(valor =>
            ((object)valor, valor == "ultimo" ? "Último usado" : Modulos.Rotulo(Enum.Parse<Modulo>(valor)))));
        Preencher(p.CaixaRecentes, Ajustes.OpcoesRecentes.Select(n => ((object)n, n + " arquivos")));
        Preencher(p.CaixaRotulosFaixa, TextosRotulos.Select(x => ((object)x.Valor, x.Texto)));
        Preencher(p.CaixaAvisosLayout, TextosAvisos.Select(x => ((object)x.Valor, x.Texto)));
        Preencher(p.CaixaZoomInicial, TextosZoom.Select(x => ((object)x.Valor, x.Texto)));
        Preencher(p.CaixaListaSecoes, new (object Valor, string Texto)[] { ("compacta", "Compacta"), ("confortavel", "Confortável") });
        Preencher(p.CaixaRecuperacao, Ajustes.OpcoesRecuperacaoDias.Order().Select(d => ((object)d, d + " dias")));
        Preencher(p.CaixaOrdemProcessos, TextosOrdemProcessos.Select(x => ((object)x.Valor, x.Texto)));
        Preencher(p.CaixaAgruparDespachos, TextosAgrupar.Select(x => ((object)x.Valor, x.Texto)));
        Preencher(p.CaixaOrdemDespachos, TextosOrdemDespachos.Select(x => ((object)x.Valor, x.Texto)));
        Preencher(p.CaixaEscopo, TextosEscopo.Select(x => ((object)x.Valor, x.Texto)));
        Preencher(p.CaixaArquivosExibicao, TextosArquivosExibicao.Select(x => ((object)x.Valor, x.Texto)));
        Preencher(p.CaixaArquivosAgrupar, TextosArquivosAgrupar.Select(x => ((object)x.Valor, x.Texto)));
        Preencher(p.CaixaArquivosOrdenar, TextosArquivosOrdenar.Select(x => ((object)x.Valor, x.Texto)));

        // Cada escolha grava na hora (barra "Alterações salvas automaticamente") e vale já onde é lida.
        void AoEscolher(ComboBox c, Action<object> aplicar) => c.SelectionChanged += (_, _) =>
        {
            if (atualizandoAjustes || c.SelectedItem is not ComboBoxItem { Tag: { } valor }) return;
            aplicar(valor);
            SalvarAjustes();
        };
        void AoAlternar(ToggleSwitch t, Action<bool> aplicar) => t.Toggled += (_, _) =>
        {
            if (atualizandoAjustes) return;
            aplicar(t.IsOn);
            SalvarAjustes();
        };
        p.CaixaIntervalo.SelectionChanged += (_, _) =>
        {
            if (atualizandoAjustes || p.CaixaIntervalo.SelectedItem is not ComboBoxItem { Tag: int s } || s == ajustes.IntervaloAutosaveS) return;
            DefinirIntervaloAutosave(s);
            ReiniciarAutosave();
        };
        p.CaixaTema.SelectionChanged += (_, _) =>
        {
            if (!atualizandoAjustes && p.CaixaTema.SelectedItem is ComboBoxItem { Tag: string tema } && tema != ajustes.Tema) EscolherTema(tema);
        };
        AoEscolher(p.CaixaAbrirEm, v => ajustes.AbrirEm = (string)v);
        AoAlternar(p.AlternarAnteciparSites, sim => ajustes.AnteciparSites = sim);
        AoAlternar(p.AlternarIniciarCorreio, sim => ajustes.IniciarCorreio = sim);
        AoAlternar(p.AlternarIniciarWhatsApp, sim => ajustes.IniciarWhatsApp = sim);
        AoAlternar(p.AlternarPreviaWhatsApp, sim =>
        {
            ajustes.PreviaWhatsApp = sim;
            ConfigurarAvisosWhatsApp();
            if (!sim) EncerrarAvisoWhatsApp();
        });
        AoAlternar(p.AlternarJanela, sim => { ajustes.LembrarJanela = sim; if (!sim) ajustes.Janela = null; });
        AoEscolher(p.CaixaRecentes, v => { ajustes.RecentesMax = (int)v; AtualizarRecentes(); });
        p.BotaoLimparRecentes.Click += (_, _) => LimparListaDeRecentes();
        AoEscolher(p.CaixaRotulosFaixa, v => { ajustes.FaixaRotulos = (string)v; AplicarLargura(Raiz.ActualWidth); });
        AoEscolher(p.CaixaAvisosLayout, v =>
        {
            ajustes.AvisosLayout = (string)v;
            if (sessao?.Atual is { } r) MostrarRecomposicao(r);
        });
        AoEscolher(p.CaixaZoomInicial, v => ajustes.ZoomInicial = (string)v);
        AoEscolher(p.CaixaListaSecoes, v => { ajustes.ListaSecoes = (string)v; ItemNavegacao.Compacta = ajustes.ListaSecoes == "compacta"; MontarSecoes(); });
        // Marcas de revisão: o mesmo que Revisão › Marcas de revisão (a faixa e a página andam juntas).
        p.AlternarMarcas.Toggled += async (_, _) =>
        {
            if (atualizandoAjustes || p.AlternarMarcas.IsOn == ajustes.MarcasRevisao) return;
            await TentarAsync(AlternarMarcasAsync);
        };
        AoAlternar(p.AlternarPaineis, sim =>
        {
            ajustes.LembrarPaineis = sim;
            ajustes.PainelLateral = R.PainelNavegacao.Visibility == Visibility.Visible;
        });
        AoEscolher(p.CaixaRecuperacao, v => ajustes.RecuperacaoDias = (int)v);
        p.BotaoAbrirRecuperacao.Click += async (_, _) => await AbrirPastaDosAjustesAsync(Path.Combine(PastaDados.Raiz, "recuperacao"));
        p.BotaoAbrirPastaProcessos.Click += async (_, _) => await AbrirPastaDosAjustesAsync(ajustes.PastaProcessosEfetiva);
        p.BotaoAbrirPastaKit.Click += async (_, _) => await AbrirPastaDosAjustesAsync(ajustes.PastaKitEfetiva);
        AoEscolher(p.CaixaOrdemProcessos, v => ajustes.ProcessosOrdem = (string)v);
        AoEscolher(p.CaixaAgruparDespachos, v => ajustes.DespachosAgrupar = (string)v);
        AoEscolher(p.CaixaOrdemDespachos, v => ajustes.DespachosOrdem = (string)v);
        // Arquivos do processo (2026-11-23): a mesma escolha do Exibir da página do processo, que vale na hora e fica lembrada.
        AoEscolher(p.CaixaArquivosExibicao, v => { ajustes.ArquivosExibicao = (string)v; SincronizarPastas(); });
        AoEscolher(p.CaixaArquivosAgrupar, v => { ajustes.ArquivosAgrupar = (string)v; SincronizarPastas(); });
        AoEscolher(p.CaixaArquivosOrdenar, v => { ajustes.ArquivosOrdenar = (string)v; SincronizarPastas(); });
        AoAlternar(p.AlternarArquivosDecrescente, sim => { ajustes.ArquivosDecrescente = sim; SincronizarPastas(); });
        p.BotaoTestarSoffice.Click += (_, _) => TestarSoffice();
        p.BotaoEscolherSoffice.Click += async (_, _) => await NaFilaAsync(() => TentarAsync(EscolherSofficeAsync));
        p.BotaoSofficeAutomatico.Click += (_, _) => DefinirSoffice(null);
        p.BotaoRedefinirPerfil.Click += async (_, _) => await NaFilaAsync(() => TentarAsync(RedefinirPerfilSofficeAsync));
        AoAlternar(p.AlternarAbrirPdf, sim => ajustes.DespachoAbrirPdf = sim);
        AoAlternar(p.AlternarDetectarAcompanhamento, sim => ajustes.AcompanhamentoDetectar = sim);
        AoEscolher(p.CaixaEscopo, v => ajustes.LegislacaoEscopo = (string)v);
        IniciarModelosIa();
        IniciarModelosDaAnalise();
        IniciarSites();
        // Grava ao digitar também (antes só ao sair da caixa, e o texto se perdia se a janela fechasse com o cursor nela).
        p.CaixaPedidoPadrao.TextChanged += (_, _) =>
        {
            if (atualizandoAjustes || p.CaixaPedidoPadrao.Text == ajustes.PedidoPadrao) return;
            ajustes.PedidoPadrao = p.CaixaPedidoPadrao.Text;
            SalvarAjustes();
        };
        // Profissional responsável (2026-11-17): grava a cada letra e já vale para o próximo despacho e relatório.
        foreach (var (caixa, definir) in new (TextBox, Action<string?>)[]
        {
            (p.CaixaProfissionalNome, v => ajustes.ProfissionalNome = v),
            (p.CaixaProfissionalProfissao, v => ajustes.ProfissionalProfissao = v),
            (p.CaixaProfissionalRegistro, v => ajustes.ProfissionalRegistro = v),
            (p.CaixaProfissionalMatricula, v => ajustes.ProfissionalMatricula = v),
        })
            caixa.TextChanged += (_, _) =>
            {
                if (atualizandoAjustes) return;
                definir(string.IsNullOrWhiteSpace(caixa.Text) ? null : caixa.Text.Trim());
                Pmvni.Composicao.Profissional.Atual = ajustes.Profissional;
                SalvarAjustes();
                p.TextoProfissionalSalvo.Text = "";
            };
        // "Salvar dados" (pedido do usuário): grava na hora e confirma (os campos também gravam sozinhos ao digitar).
        p.BotaoSalvarProfissional.Click += (_, _) =>
        {
            string? Valor(TextBox c) => string.IsNullOrWhiteSpace(c.Text) ? null : c.Text.Trim();
            ajustes.ProfissionalNome = Valor(p.CaixaProfissionalNome);
            ajustes.ProfissionalProfissao = Valor(p.CaixaProfissionalProfissao);
            ajustes.ProfissionalRegistro = Valor(p.CaixaProfissionalRegistro);
            ajustes.ProfissionalMatricula = Valor(p.CaixaProfissionalMatricula);
            Pmvni.Composicao.Profissional.Atual = ajustes.Profissional;
            p.TextoProfissionalSalvo.Text = SalvarAjustes()
                ? "Dados salvos. Valem a partir do próximo despacho e relatório."
                : "Não foi possível salvar os dados do profissional.";
        };
        AoAlternar(p.AlternarConfirmarCancelar, sim => ajustes.ConfirmarCancelar = sim);
        AoEscolher(p.CaixaPluginDaAnalise, valor =>
        {
            ajustes.PluginDaAnalise = (string)valor;
            DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, MostrarModelosDaAnalise);
            AtualizarBotoesNR();
        });
        AoEscolher(p.CaixaRotaCodex, valor => ajustes.RotaCodex = (string)valor);
        AoAlternar(p.AlternarConfirmarFechar, sim => ajustes.ConfirmarFechar = sim);
        IniciarAtualizacoes();
        p.BotaoCopiarVersoes.Click += (_, _) =>
        {
            if (AreaTransferencia.Copiar(p.TextoVersoes.Text))
                MostrarMensagem(InfoBarSeverity.Success, "Diagnóstico copiado", "As informações de versão estão na área de transferência.");
            else
                MostrarMensagem(InfoBarSeverity.Warning, "Não foi possível copiar o diagnóstico", "Verifique se outro aplicativo está usando a área de transferência e tente de novo.");
        };
        p.BotaoVerAtalhos.Click += async (_, _) => await TentarAsync(MostrarAtalhosAsync);
        p.TextoPastaDados.Text = PastaDados.Raiz;
        p.BotaoAbrirPastaDados.Click += async (_, _) => await AbrirPastaDosAjustesAsync(PastaDados.Raiz);
        p.BotaoRestaurarAjustes.Click += async (_, _) => await NaFilaAsync(() => TentarAsync(async () => await RestaurarAjustesAsync()));
        p.TextoPerfilSoffice.Text = Path.Combine(PastaDados.Raiz, "lo");

        Faixa.ItensDinamicos = ItensDoMenuDaFaixa;
        Faixa.ItemDinamicoEscolhido += async (menu, valor) =>
        {
            if (menu == ComandosApp.ArquivoRecentes && valor == ValorLimparRecentes) LimparListaDeRecentes();
            else if (menu == ComandosApp.ArquivoRecentes) await AbrirRecenteAsync(valor);
            else if (menu == ComandosApp.ProcessosAno) await DefinirAnoAsync(valor);
            else if (menu == ComandosApp.FigurasAbrirEditor && valor == ValorAdicionarFigura) AbrirRecortePrancha(figuraSelecionada);
            else if (menu == ComandosApp.FigurasAbrirEditor) AbrirEditorFigura(valor);
        };
        foreach (var t in Ajustes.Temas)
        {
            var tema = t;
            manipuladores["exibir.tema." + tema] = () => { EscolherTema(tema); return Task.CompletedTask; };
        }
        manipuladores[ComandosApp.RevisaoComparar] = CompararAsync;
        Activated += (_, e) => { if (e.WindowActivationState != WindowActivationState.Deactivated) AtualizarRecentes(); };
        p.TextoPastaRecuperacao.Text = Path.Combine(PastaDados.Raiz, "recuperacao");
        IniciarSobre();
        SincronizarAjustes();
        AtualizarRecentes();
    }

    /// <summary>Ajustes › Módulos › Arquivos do processo acompanha o Exibir da página do processo (sem gravar de novo).</summary>
    void MostrarArquivosNosAjustes()
    {
        var anterior = atualizandoAjustes;
        atualizandoAjustes = true;
        try
        {
            var p = PaginaDeAjustes;
            foreach (var (caixa, valor) in new[] { (p.CaixaArquivosExibicao, ajustes.ArquivosExibicao), (p.CaixaArquivosAgrupar, ajustes.ArquivosAgrupar), (p.CaixaArquivosOrdenar, ajustes.ArquivosOrdenar) })
                caixa.SelectedItem = caixa.Items.OfType<ComboBoxItem>().FirstOrDefault(i => Equals(i.Tag, valor)) ?? caixa.SelectedItem;
            p.AlternarArquivosDecrescente.IsOn = ajustes.ArquivosDecrescente;
        }
        finally { atualizandoAjustes = anterior; }
    }

    // ---------- tema ----------

    /// <summary>Exibir › Tema e a página Ajustes: guarda a escolha, aplica ao app (as folhas continuam brancas) e marca o item em uso.</summary>
    internal void EscolherTema(string tema)
    {
        if (!Ajustes.Temas.Contains(tema)) throw new ArgumentOutOfRangeException(nameof(tema), tema, "Tema desconhecido.");
        ajustes.Tema = tema;
        SalvarAjustes();
        AplicarTemaDosAjustes();
        SincronizarAjustes();
    }

    /// <summary>Põe a faixa e a página Ajustes de acordo com os ajustes (cada caixa no valor guardado, cada chave ligada ou não).</summary>
    void SincronizarAjustes()
    {
        atualizandoAjustes = true;
        try
        {
            var p = PaginaDeAjustes;
            foreach (var t in Ajustes.Temas) Faixa.MarcarItem("exibir.tema." + t, t == ajustes.Tema);
            static void Escolher(ComboBox c, object valor)
            {
                foreach (var item in c.Items.OfType<ComboBoxItem>())
                    if (Equals(item.Tag, valor)) { c.SelectedItem = item; return; }
            }
            Escolher(p.CaixaTema, ajustes.Tema);
            Escolher(p.CaixaIntervalo, ajustes.IntervaloAutosaveS);
            Escolher(p.CaixaAbrirEm, ajustes.AbrirEm);
            Escolher(p.CaixaRecentes, ajustes.RecentesMax);
            Escolher(p.CaixaRotulosFaixa, ajustes.FaixaRotulos);
            TrilhoModulos.Expandido = ajustes.TrilhoExpandido;
            Escolher(p.CaixaAvisosLayout, ajustes.AvisosLayout);
            Escolher(p.CaixaZoomInicial, ajustes.ZoomInicial);
            Escolher(p.CaixaListaSecoes, ajustes.ListaSecoes);
            ItemNavegacao.Compacta = ajustes.ListaSecoes == "compacta";
            Escolher(p.CaixaRecuperacao, ajustes.RecuperacaoDias);
            Escolher(p.CaixaOrdemProcessos, ajustes.ProcessosOrdem);
            Escolher(p.CaixaAgruparDespachos, ajustes.DespachosAgrupar);
            Escolher(p.CaixaOrdemDespachos, ajustes.DespachosOrdem);
            Escolher(p.CaixaEscopo, ajustes.LegislacaoEscopo);
            MostrarArquivosNosAjustes();
            MostrarModelosIa();
            p.AlternarJanela.IsOn = ajustes.LembrarJanela;
            p.AlternarAnteciparSites.IsOn = ajustes.AnteciparSites;
            p.AlternarIniciarCorreio.IsOn = ajustes.IniciarCorreio;
            p.AlternarIniciarWhatsApp.IsOn = ajustes.IniciarWhatsApp;
            p.AlternarAnteciparSites.IsEnabled = p.AlternarIniciarCorreio.IsEnabled =
                p.AlternarIniciarWhatsApp.IsEnabled = !ajustes.SomenteLeitura;
            p.AlternarPreviaWhatsApp.IsOn = ajustes.PreviaWhatsApp && !ajustes.SomenteLeitura;
            p.AlternarPreviaWhatsApp.IsEnabled = !ajustes.SomenteLeitura;
            p.AlternarMarcas.IsOn = ajustes.MarcasRevisao;
            p.AlternarPaineis.IsOn = ajustes.LembrarPaineis;
            p.AlternarAbrirPdf.IsOn = ajustes.DespachoAbrirPdf;
            p.AlternarDetectarAcompanhamento.IsOn = ajustes.AcompanhamentoDetectar;
            p.AlternarConfirmarCancelar.IsOn = ajustes.ConfirmarCancelar;
            Escolher(p.CaixaPluginDaAnalise, ajustes.PluginDaAnalise);
            Escolher(p.CaixaRotaCodex, ajustes.RotaCodex);
            p.AlternarConfirmarFechar.IsOn = ajustes.ConfirmarFechar;
            p.AlternarAtualizarSozinho.IsOn = ajustes.AtualizarAutomaticamente;
            p.CaixaPedidoPadrao.Text = ajustes.PedidoPadrao;
            p.CaixaProfissionalNome.Text = ajustes.ProfissionalNome ?? "";
            p.CaixaProfissionalProfissao.Text = ajustes.ProfissionalProfissao ?? "";
            p.CaixaProfissionalRegistro.Text = ajustes.ProfissionalRegistro ?? "";
            p.CaixaProfissionalMatricula.Text = ajustes.ProfissionalMatricula ?? "";
            Pmvni.Composicao.Profissional.Atual = ajustes.Profissional;
            AtualizarTextoSoffice();
            // PMVNI_KIT_RAIZ (testes, roteiro) manda no kit: a escolha da página não vale enquanto ela estiver definida.
            var env = Environment.GetEnvironmentVariable("PMVNI_KIT_RAIZ");
            p.TextoAvisoKitAmbiente.Text = string.IsNullOrWhiteSpace(env) ? "" : "A variável PMVNI_KIT_RAIZ está definida: o editor lê o kit em " + env + ".";
            p.TextoAvisoKitAmbiente.Visibility = string.IsNullOrWhiteSpace(env) ? Visibility.Collapsed : Visibility.Visible;
        }
        finally { atualizandoAjustes = false; }
    }

    async Task AbrirPastaDosAjustesAsync(string pasta)
    {
        try
        {
            var acessivel = await Task.Run(() => Directory.Exists(pasta)).WaitAsync(TimeSpan.FromSeconds(5));
            if (fechada) return;
            if (acessivel) AberturaExterna.AbrirPasta(pasta);
            else MostrarMensagem(InfoBarSeverity.Warning, "Pasta indisponível", "Confira o caminho e a permissão de acesso a " + pasta + ".");
        }
        catch (TimeoutException)
        {
            if (!fechada) MostrarMensagem(InfoBarSeverity.Warning, "A pasta não respondeu", "Confira a conexão e tente abrir " + pasta + " novamente.");
        }
    }

    // ---------- LibreOffice (Ajustes › Módulos › Despachos e PDF) ----------

    /// <summary>O programa que o Novo despacho vai usar (o escolhido, se vale; senão o achado sozinho) e de onde ele veio.</summary>
    void AtualizarTextoSoffice()
    {
        var efetivo = ConversorLibreOffice.Localizar(ajustes.Soffice);
        var origem = ajustes.Soffice is null ? "achado pelo editor" : ConversorLibreOffice.ProgramaValido(ajustes.Soffice) ? "escolhido" : "o escolhido não foi encontrado; achado pelo editor";
        var lo = efetivo is null ? "LibreOffice: não encontrado" : $"LibreOffice (reserva): {efetivo}  ({origem})";
        PaginaDeAjustes.TextoSoffice.Text = ConversorWord.Instalado ? "Microsoft Word (principal) · " + lo
            : efetivo is null ? "Word e LibreOffice indisponíveis. Sem gerar o PDF, o editor não grava o despacho." : lo;
        // Sempre clicável (correções 2026-11-15): sem escolha manual, procura o LibreOffice de novo.
        PaginaDeAjustes.BotaoSofficeAutomatico.IsEnabled = true;
    }

    /// <summary>"Testar": confere o programa e a versão pelo arquivo (nada é executado).</summary>
    void TestarSoffice()
    {
        var c = new ConversorLibreOffice(ConversorLibreOffice.Localizar(ajustes.Soffice));
        var w = new ConversorWord();
        var t = PaginaDeAjustes.TextoTesteSoffice;
        var lo = c.Disponivel ? (c.Versao ?? "LibreOffice (versão não informada)") : "LibreOffice não encontrado";
        t.Text = w.Disponivel ? $"{w.Versao} gera o PDF dos despachos; reserva: {lo}."
            : c.Disponivel ? lo + " pronto para gerar o PDF dos despachos (Word não encontrado)."
            : "Instale o Word ou o LibreOffice para gerar o PDF e gravar o despacho.";
        t.Visibility = Visibility.Visible;
    }

    async Task EscolherSofficeAsync()
    {
        var arquivo = await Perguntas.Atual.AbrirArquivoAsync(".exe");
        if (arquivo is null) return;
        if (!ConversorLibreOffice.ProgramaValido(arquivo))
        {
            MostrarMensagem(InfoBarSeverity.Warning, "Programa não aceito", "Escolha o soffice.exe da pasta program do LibreOffice.");
            return;
        }
        DefinirSoffice(arquivo);
    }

    void DefinirSoffice(string? caminho)
    {
        ajustes.Soffice = caminho;
        SalvarAjustes();
        conversor = null; // o próximo despacho usa o programa novo
        AtualizarTextoSoffice();
        PaginaDeAjustes.TextoTesteSoffice.Visibility = Visibility.Collapsed;
    }

    /// <summary>"Redefinir perfil" (Avançado): apaga <c>&lt;dados&gt;\lo</c>, com confirmação; nunca com um despacho em preparo.</summary>
    async Task RedefinirPerfilSofficeAsync()
    {
        if (novo is not null)
        {
            MostrarMensagem(InfoBarSeverity.Warning, "Perfil não redefinido", "Termine ou cancele o despacho em edição antes de redefinir o perfil do LibreOffice.");
            return;
        }
        var perfil = Path.Combine(PastaDados.Raiz, "lo");
        if (!await Perguntas.Atual.ConfirmarAsync("Redefinir o perfil do LibreOffice?",
                "O perfil do LibreOffice usado pelo editor será apagado. O próximo PDF de despacho demora perto de um minuto, enquanto ele é criado de novo.",
                "Redefinir", "Cancelar")) return;
        try
        {
            if (Directory.Exists(perfil)) await Task.Run(() => Directory.Delete(perfil, recursive: true));
            conversor = null;
            PaginaDeAjustes.TextoTesteSoffice.Text = "Perfil redefinido: o próximo PDF cria um perfil novo.";
            PaginaDeAjustes.TextoTesteSoffice.Visibility = Visibility.Visible;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            MostrarMensagem(InfoBarSeverity.Error, "Perfil não redefinido", Erro(e));
        }
    }

    // ---------- Restaurar os ajustes (Ajustes › Sistema) ----------

    /// <summary>Volta todas as opções ao padrão, com confirmação; não toca nas chaves de API, nas leis anexadas nem nos recentes.
    /// true = restaurou.</summary>
    internal async Task<bool> RestaurarAjustesAsync()
    {
        if (!await Perguntas.Atual.ConfirmarAsync("Restaurar os ajustes?",
                PaginaDeAjustes.DescricaoRestaurar.Text,
                "Restaurar", "Cancelar")) return false;
        var tinhaSoffice = ajustes.Soffice is not null;
        var pastaAnterior = ajustes.PastaProcessosEfetiva;
        var tinhaKit = ajustes.PastaKit is not null;
        var qgisAnterior = ajustes.PastasQgis;
        if (!SalvarAjustes(restaurar: true))
        {
            MostrarMensagem(InfoBarSeverity.Error, "Ajustes não restaurados", "Não foi possível gravar as mudanças. Os ajustes anteriores foram mantidos.");
            return false;
        }
        if (!string.Equals(pastaAnterior, ajustes.PastaProcessosEfetiva, StringComparison.OrdinalIgnoreCase))
            InvalidarPastaProcessos();
        // A assinatura volta a "nenhuma": a senha lembrada do certificado sai do cofre junto.
        CofreSenhaCertificado.Remover(PastaDados.Raiz);
        certificadoConferido = null;
        MostrarAssinaturaNosAjustes();
        PaginaDeAjustes.TextoConferenciaCertificado.Visibility = Visibility.Collapsed;
        PaginaDeAjustes.TextoTesteSoffice.Visibility = Visibility.Collapsed;
        if (tinhaKit) AplicarPastaKit(qgisAnterior);
        AplicarTemaDosAjustes();
        ReiniciarAutosave();
        AplicarLargura(Raiz.ActualWidth);
        if (tinhaSoffice) conversor = null;
        AtualizarPaginaDePastas();
        SincronizarAjustes();
        AplicarListasDosAjustes();
        SincronizarPastas();
        AtualizarRecentes();
        AtualizarBotoesNR();
        MontarSecoes();
        AtualizarComandos();
        if (sessao is { Atual: { } r } s) { MostrarRecomposicao(r); await s.EnviarEstadoAsync(); }
        if (CofreSenhaCertificado.Existe(PastaDados.Raiz))
            MostrarMensagem(InfoBarSeverity.Warning, "Ajustes restaurados com uma pendência", "O certificado foi desativado, mas a senha lembrada ainda está guardada neste computador.");
        else MostrarMensagem(InfoBarSeverity.Success, "Ajustes restaurados", "As opções voltaram ao padrão.");
        return true;
    }

    // ---------- atualizações (Ajustes › Sistema, no padrão do WinStatusBar) ----------

    /// <summary>Liga a seção Atualizações ao <see cref="Atualizador"/>: versão instalada, botão, estado, chave automática e "O que mudou".</summary>
    void IniciarAtualizacoes()
    {
        var p = PaginaDeAjustes;
        p.TextoVersaoInstalada.Text = RegrasAtualizacao.TextoVersao(Atualizador.Versao, Atualizador.Compilacao);
        p.AlternarAtualizarSozinho.Toggled += (_, _) =>
        {
            if (atualizandoAjustes) return;
            ajustes.AtualizarAutomaticamente = p.AlternarAtualizarSozinho.IsOn;
            SalvarAjustes();
        };
        p.BotaoVerificarAtualizacoes.Click += async (_, _) => await Atualizador.VerificarAsync();
        p.BotaoReiniciarAtualizacao.Click += (_, _) => ReiniciarParaAtualizacao();
        var fila = DispatcherQueue;
        Atualizador.SincronizarComponentes = entrega => SincronizarEntregaAsync(entrega, fila);
        Atualizador.AutomaticaLigada = () => ajustes.AtualizarAutomaticamente;
        void EstadoMudou(EstadoAtualizacao e) => DispatcherQueue.TryEnqueue(() => MostrarEstadoAtualizacao(e));
        Atualizador.EstadoMudou += EstadoMudou;
        Closed += (_, _) =>
        {
            relogioLembreteAtualizacao?.Stop();
            Atualizador.Agendar(false);
            Atualizador.EstadoMudou -= EstadoMudou;
            Atualizador.AutomaticaLigada = () => false;
            Atualizador.SincronizarComponentes = null;
        };
        MostrarEstadoAtualizacao(Atualizador.UltimoEstado ?? (Atualizador.Habilitado
            ? new EstadoAtualizacao(EtapaAtualizacao.EmDia, "Ainda não verificado nesta abertura.")
            : new EstadoAtualizacao(EtapaAtualizacao.Desligada, "Compilação de desenvolvimento: a atualização automática fica desligada.")));
        Atualizador.Iniciar();
        IniciarComponentesDoKit();

    }

    async Task SincronizarEntregaAsync(ComponentesDaEntrega entrega, Microsoft.UI.Dispatching.DispatcherQueue fila)
    {
        var origens = OrigensDoKitDoComputador();
        var opcoes = OpcoesLocalizacao.DoAmbiente(ajustes.PastaKitEfetiva, null);
        var (fonte, kit) = ComponentesDoKit.FonteDoKit(origens);
        bool AntigravityEmDia(string raiz) => entrega.Antigravity is null ||
            ComponentesDoKit.VersaoDoPlugin(raiz, "analise-antigravity") == entrega.Antigravity;
        bool PluginsEmDia() => AntigravityEmDia(kit) &&
            PluginsInstalados.NoCodex(origens.CodexHome, "analise-chatgpt")?.Versao == entrega.ChatGpt &&
            PluginsInstalados.NoClaude(opcoes.PastaClaude, "analise-claude")?.Versao == entrega.Claude;
        bool CorreioEmDia() => InstalacaoCorreio.EmDia(RaizCorreio, entrega.CorreioSha256);
        if (PluginsEmDia() && CorreioEmDia()) return;

        bool Compativel(string raiz) => AntigravityEmDia(raiz) &&
            ComponentesDoKit.VersaoDoPlugin(raiz, "analise-chatgpt") == entrega.ChatGpt &&
            ComponentesDoKit.VersaoDoPlugin(raiz, "analise-claude") == entrega.Claude &&
            File.Exists(Path.Combine(raiz, "06 - COMPLEMENTOS", "Correio", "Aplicativo.zip")) &&
            File.Exists(Path.Combine(raiz, "06 - COMPLEMENTOS", "Correio", "Aplicativo.sha256")) &&
            string.Equals(File.ReadAllText(Path.Combine(raiz, "06 - COMPLEMENTOS", "Correio", "Aplicativo.sha256")).Trim(),
                entrega.CorreioSha256, StringComparison.OrdinalIgnoreCase);
        if (fonte is null || !await Task.Run(() => Compativel(fonte)).WaitAsync(TimeSpan.FromSeconds(30)))
            throw new InvalidDataException("A fonte do kit ainda não tem a combinação de plugins e e-mail desta entrega.");
        if (!PluginsEmDia() || !Compativel(kit))
        {
            var scripts = await AtualizadorDoKit.ExtrairAsync();
            // O atualizador roda fora da interface. Leia as sessões na fila da janela antes de trocar os plugins.
            var consulta = new TaskCompletionSource<IReadOnlyList<string>>(TaskCreationOptions.RunContinuationsAsynchronously);
            if (!fila.TryEnqueue(() =>
            {
                try
                {
                    if (fechada || atualizandoComponente) throw new InvalidOperationException("Não foi possível conferir as análises agora. A atualização será tentada novamente.");
                    consulta.TrySetResult(ProcessosComAnaliseEmAndamento());
                }
                catch (Exception e) { consulta.TrySetException(e); }
            })) throw new InvalidOperationException("A janela do Editor já foi fechada.");
            var analises = await consulta.Task.WaitAsync(TimeSpan.FromSeconds(10));
            await SincronizarCopiaDoKitAsync(analises, scripts, kit, origens.PastaPmvni);
        }
        if (!Compativel(kit) || !PluginsEmDia())
            throw new InvalidDataException("Os plugins ou o pacote local ainda divergem da entrega. A atualização será tentada novamente.");
        if (!CorreioEmDia())
        {
            // O cliente pode estar aberto, inclusive oculto. Só a janela do Editor pode liberá-lo e reabri-lo.
            var troca = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            if (!fila.TryEnqueue(async () =>
            {
                try
                {
                    if (fechada || atualizandoComponente) throw new IOException("A atualização do e-mail será tentada novamente.");
                    await AplicarPacoteDoCorreioAsync(kit);
                    troca.TrySetResult();
                }
                catch (Exception e) { troca.TrySetException(e); }
            })) throw new InvalidOperationException("A janela do Editor já foi fechada.");
            await troca.Task;
        }
        if (!CorreioEmDia()) throw new InvalidDataException("O complemento de e-mail ainda diverge da entrega.");
    }

    static async Task SincronizarCopiaDoKitAsync(IReadOnlyList<string> analises, string scripts, string kit, string pastaPmvni)
    {
        var inicio = ComponentesDoKit.InicioAutomatico(analises, scripts, kit, pastaPmvni, out var motivo)
            ?? throw new InvalidDataException(motivo);
        using var processo = TravaDeProgramas.Iniciar(inicio) ?? throw new IOException("Não foi possível iniciar a atualização do kit.");
        await processo.WaitForExitAsync();
        if (processo.ExitCode != 0)
            throw new InvalidDataException(ComponentesDoKit.TextoDoCodigo(processo.ExitCode.ToString(CultureInfo.InvariantCulture)));
    }

    // O cartão compara com a fonte da rede. A próxima abertura usa a cópia da estação.
    // Atualizar direto da fonte deixaria o pacote anterior pronto para voltar no próximo arranque.
    async Task<string> KitParaAtualizarCorreioAsync(Action<string> andamento)
    {
        var origens = OrigensDoKitDoComputador();
        var (fonte, kit) = await Task.Run(() => ComponentesDoKit.FonteDoKit(origens)).WaitAsync(ComponentesDoKit.EsperaDaFonte);
        if (string.IsNullOrWhiteSpace(fonte) ||
            string.Equals(Path.TrimEndingDirectorySeparator(fonte), Path.TrimEndingDirectorySeparator(kit), StringComparison.OrdinalIgnoreCase))
            return kit;
        string? esperado;
        try { esperado = await Task.Run(() => InstalacaoCorreio.HashDoPacote(fonte)).WaitAsync(ComponentesDoKit.EsperaDaFonte); }
        catch (TimeoutException e) { throw new IOException("A fonte do e-mail não respondeu. Confira a conexão com a rede da Prefeitura.", e); }
        if (esperado is null) throw new IOException("O pacote de e-mail não está disponível na fonte do kit. Confira a conexão com a rede da Prefeitura.");
        bool IgualAFonte() => string.Equals(InstalacaoCorreio.HashDoPacote(kit), esperado, StringComparison.OrdinalIgnoreCase);
        if (await Task.Run(IgualAFonte)) return kit;
        andamento("Sincronizando a cópia local do kit para obter o e-mail atualizado…");
        var scripts = await AtualizadorDoKit.ExtrairAsync();
        if (fechada) throw new IOException("A janela do Editor já foi fechada.");
        await SincronizarCopiaDoKitAsync(ProcessosComAnaliseEmAndamento(), scripts, kit, origens.PastaPmvni);
        if (!await Task.Run(IgualAFonte))
            throw new InvalidDataException("O pacote local do e-mail ainda difere da fonte. Verifique a conexão e atualize o kit novamente.");
        return kit;
    }

    // ---------- Plugins e ferramentas (Tarefa 21; Ajustes › Kit PMVNI) ----------

    internal Action<System.Diagnostics.ProcessStartInfo>? LancadorDoKit { get; set; }
    /// <summary>A última leitura mostrada no cartão (null = ainda não lido).</summary>
    internal LeituraDoKit? LeituraDoKitAtual { get; private set; }
    readonly Dictionary<string, Button> botoesDosComponentes = new(StringComparer.Ordinal);
    readonly Dictionary<string, (StackPanel Painel, TextBlock Texto)> andamentoDosComponentes = new(StringComparer.Ordinal);
    DateTime? verificadoAs;
    int geracaoComponentes;
    bool atualizandoComponente;

    void IniciarComponentesDoKit()
    {
        var p = PaginaDeAjustes;
        p.BotaoVerificarComponentes.Click += async (_, _) => await VerificarComponentesAsync();
        p.BotaoAtualizarTodosComponentes.Click += async (_, _) => await AtualizarComponenteAsync(null);
        p.ListaComponentesKit.SizeChanged += (_, _) => OrganizarCartoesDoKit();
        p.LinhasModelos.SizeChanged += (_, _) => OrganizarEmColunas(p.LinhasModelos, 900, 520);
        // A fonte do kit pode ser uma pasta de rede: só lê quando a página Kit PMVNI é vista (e pelo botão).
        p.ReabrirPreferencias.Click += ReabrirCorreio;
        p.CategoriaMostrada += _ => { if (moduloAtual == Modulo.Ajustes) AlternarCorreio(PreferenciasCorreio); };
        p.CategoriaMostrada += tag => { if (tag == CategoriasAjustes.Kit && PaginaAjustesVisivel && !atualizandoComponente) _ = VerificarComponentesAsync(); };
    }

    OrigensDoKit OrigensDoKitDoComputador()
    {
        var o = Pmvni.Agentes.OpcoesLocalizacao.DoAmbiente(ajustes.PastaKitEfetiva, null);
        var pmvni = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "PMVNI");
        var tarefa = new Lazy<(bool? Existe, bool? Ativa)>(ConsultarTarefaDoKit);
        return new OrigensDoKit(o.CodexHome, null, pmvni, ajustes.PastaKitEfetiva, () => tarefa.Value.Existe, () => tarefa.Value.Ativa);
    }

    /// <summary>A tarefa "PMVNI\Atualizar kit" existe e está habilitada? (<c>schtasks /Query /FO CSV /NH</c>, só leitura; código 0 = existe,
    /// 1 = não existe; outro = não se sabe. A coluna do status diz "Desabilitado"/"Disabled" quando a tarefa foi desativada.)</summary>
    static (bool? Existe, bool? Ativa) ConsultarTarefaDoKit()
    {
        try
        {
            var inicio = new System.Diagnostics.ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "schtasks.exe"))
            {
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true
            };
            foreach (var a in new[] { "/Query", "/TN", @"\PMVNI\Atualizar kit", "/FO", "CSV", "/NH" }) inicio.ArgumentList.Add(a);
            using var consulta = ProcessoInterno.Iniciar(inicio);
            // 2026-11-28: os canais são lidos em paralelo; o prazo de 5 s vale mesmo se o schtasks não fechar a saída, e ele é encerrado.
            var saida = consulta.StandardOutput.ReadToEndAsync();
            var erro = consulta.StandardError.ReadToEndAsync();
            if (!consulta.Processo.WaitForExit(5000))
            {
                try { consulta.Processo.Kill(entireProcessTree: true); }
                catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) { }
                return (null, null);
            }
            try { Task.WaitAll([saida, erro], 2000); } catch (AggregateException) { }
            var existe = consulta.Processo.ExitCode switch { 0 => true, 1 => false, _ => (bool?)null };
            if (existe != true || !saida.IsCompletedSuccessfully) return (existe, null);
            var desativada = saida.Result.Split('\n').Any(l => l.Contains("\"Desabilitado\"", StringComparison.OrdinalIgnoreCase) || l.Contains("\"Disabled\"", StringComparison.OrdinalIgnoreCase));
            return (true, !desativada);
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException) { return (null, null); }
    }

    /// <summary>"Verificar atualizações": lê as versões (sem travar a janela; a fonte fora do alcance não é erro) e remonta as linhas.</summary>
    internal async Task VerificarComponentesAsync()
    {
        if (fechada) return;
        var p = PaginaDeAjustes;
        var geracao = ++geracaoComponentes;
        p.BotaoVerificarComponentes.IsEnabled = false;
        MostrarResumoKit(null, "Verificando o kit…", "Lendo as versões instaladas e as disponíveis na fonte.", true);
        try
        {
            var leitura = await ComponentesDoKit.LerAsync(OrigensDoKitDoComputador());
            string? fontesAnalise = null;
            await LerPecasAsync();
            var provedor = ProvedorDaAnalise;
            var origens = OrigensDoKitDoComputador();
            var pastaClaude = Pmvni.Agentes.OpcoesLocalizacao.DoAmbiente(ajustes.PastaKitEfetiva, null).PastaClaude;
            // 2026-11-28: uma linha por plugin da análise (2026-12-06: e do comparativo). O ChatGPT fica no cache do Codex; o Claude, no registro do Claude Code.
            var linhasPlugins = new List<LinhaComponente>();
            foreach (var (componente, dono, daAnalise) in ComponentesDoKit.Plugins)
            {
                var motivo = daAnalise ? OrquestradorAnalise.MotivoDoPlugin(dono, pecasAgentes) : OrquestradorComparativo.MotivoDoPlugin(dono, pecasAgentes);
                var versao = await Task.Run(() => dono == Provedor.Claude
                    ? PluginsInstalados.NoClaude(pastaClaude, componente.Chave)?.Versao
                    : PluginsInstalados.NoCodex(origens.CodexHome, componente.Chave)?.Versao);
                string? disponivel = null;
                if (leitura.FonteAcessivel && leitura.Fonte is { } fonte)
                    try { disponivel = await Task.Run(() => ComponentesDoKit.VersaoDoPlugin(fonte, componente.Chave)).WaitAsync(ComponentesDoKit.EsperaDaFonte); }
                    catch (TimeoutException) { }
                if (daAnalise && dono == provedor && pecasAgentes.SkillDoPlugin(provedor) is { } skill && pecasAgentes.Node is not null)
                {
                    var resolucao = await OrquestradorAnalise.ResolverFontesChatGptAsync(pecasAgentes, ajustes.PastaKit, CancellationToken.None, provedor: provedor);
                    var raiz = resolucao["fonte"]?["raiz"]?.ToString();
                    fontesAnalise = raiz is null ? "Nenhuma origem de fontes acessível." : "Fontes da análise · " + raiz;
                    if (resolucao["diferem"] is JsonArray { Count: > 0 } divergencias)
                        motivo = "Origens com fontes divergentes · " + string.Join(" · ", divergencias.Select(d => d?["raiz"]?.ToString()));
                    else if (raiz is null && resolucao["avisos"] is JsonArray avisos)
                        motivo = string.Join(Environment.NewLine, avisos.Select(a => a?["raiz"] + " · " + a?["motivo"]));
                    fontesAnalise += Environment.NewLine + "Plugin em uso · " + skill;
                }
                var estado = ComponentesDoKit.Comparar(versao, disponivel, versao is not null && motivo is not null);
                linhasPlugins.Add(new LinhaComponente(componente, versao, disponivel, estado, motivo ?? componente.Ajuda, false));
            }
            // 2026-12-06: um cartão por módulo do kit, cada um com o próprio botão.
            var correio = await ComponentesDoKit.LerCorreioUnicoAsync(RaizCorreio, leitura.FonteAcessivel ? leitura.Fonte : null);
            var lida = leitura;
            var modelos = await Task.Run(() => ComponentesDoKit.LerModelos(lida.KitLocal, lida.Fonte, lida.FonteAcessivel));
            var soffice = ajustes.Soffice;
            var pdf = await Task.Run(() => ComponentesDoKit.LerPdf(soffice));
            var poppler = await Task.Run(() => ComponentesDoKit.LerPoppler(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData)));
            leitura = leitura with { Linhas = [modelos, .. linhasPlugins, correio, pdf, poppler, .. leitura.Linhas] };
            if (fechada || geracao != geracaoComponentes) return;
            LeituraDoKitAtual = leitura;
            MostrarComponentes(leitura);
            if (fontesAnalise is not null) p.TextoFonteComponentes.Text += Environment.NewLine + fontesAnalise;
            verificadoAs = DateTime.Now;
            if (!atualizandoComponente) MostrarResumoKit(leitura);
        }
        catch (Exception e)
        {
            RegistroErros.Gravar("kit.componentes", e);
            if (!fechada && geracao == geracaoComponentes)
            {
                // Uma falha após a instalação não pode reutilizar o kit de uma leitura anterior.
                LeituraDoKitAtual = null;
                p.ListaComponentesKit.Children.Clear();
                botoesDosComponentes.Clear();
                andamentoDosComponentes.Clear();
                p.TextoFonteComponentes.Text = p.TextoTarefaKit.Text = "";
                MostrarResumoKit(null, "Não foi possível verificar o kit", MensagensDeErro.ParaUsuario(e), false, SituacaoComponente.ComErro);
            }
        }
        finally { if (!fechada && geracao == geracaoComponentes) p.BotaoVerificarComponentes.IsEnabled = !atualizandoComponente; }
    }

    // 2026-12-06: o ícone de cada módulo (Segoe Fluent Icons).
    static string GlifoDoModulo(string id) => id switch
    {
        "modelos" => Glifos.Relatorio,
        "analise-chatgpt" => Glifos.Ia,
        "plugin-analise-claude" => Glifos.Lampada,
        "comparativo-chatgpt" or "plugin-comparativo-claude" => Glifos.Comparar,
        "correio" => Glifos.Despacho,
        "pdf" => Glifos.Exportar,
        "poppler" => Glifos.Figuras,
        _ => Glifos.Sobre,
    };

    // O tema pode mudar com os cartões já montados. O estilo resolve os pincéis na árvore da janela.
    static (Style Fundo, Style Icone, string Glifo) EstilosDoKit(SituacaoComponente? situacao, bool resumo = false, bool trabalhando = false)
    {
        var (fundo, icone, glifo) = situacao switch
        {
            SituacaoComponente.EmDia => ("PmvniSeloStatusSucessoStyle", "PmvniIconeSeloSucesso", Glifos.Marca),
            SituacaoComponente.AtualizacaoDisponivel or SituacaoComponente.Ausente =>
                ("PmvniSeloStatusAtencaoStyle", "PmvniIconeSeloAtencao", !resumo && situacao == SituacaoComponente.Ausente ? Glifos.Avisos : Glifos.ImportarAnalise),
            SituacaoComponente.ComErro => ("PmvniSeloStatusErroStyle", "PmvniIconeSeloErro", Glifos.Erro),
            _ => ("PmvniFundoSuaveKit", resumo ? "PmvniIconeDestaqueStyle" : "PmvniIconeSeloNeutro", trabalhando ? Glifos.Sincronizar : Glifos.Sobre),
        };
        var recursos = Application.Current.Resources;
        return ((Style)recursos[fundo], (Style)recursos[icone], glifo);
    }

    /// <summary>O selo colorido da situação: verde em dia, amarelo atualização ou ausente, vermelho com erro, neutro sem verificar.</summary>
    static Border SeloDaSituacao(SituacaoComponente s, string texto)
    {
        var (fundo, icone, glifo) = EstilosDoKit(s);
        var linha = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        linha.Children.Add(new FontIcon { Glyph = glifo, FontSize = 12, Style = icone });
        linha.Children.Add(new TextBlock { Text = texto, FontSize = 12, Style = (Style)Application.Current.Resources["PmvniSecondaryTextStyle"] });
        var b = new Border { Style = fundo, CornerRadius = new CornerRadius(10), Padding = new Thickness(10, 3, 10, 4), VerticalAlignment = VerticalAlignment.Top, Child = linha };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(b, texto);
        return b;
    }

    /// <summary>O resumo no topo: o ícone, a frase e o andamento. Com <paramref name="leitura"/>, conta os módulos; senão usa os textos dados.</summary>
    void MostrarResumoKit(LeituraDoKit? leitura, string? titulo = null, string? texto = null, bool trabalhando = false, SituacaoComponente? situacao = null)
    {
        if (fechada) return;
        var p = PaginaDeAjustes;
        if (leitura is not null)
        {
            var linhas = leitura.Linhas;
            var emDia = linhas.Count(l => l.Situacao == SituacaoComponente.EmDia);
            var atualizar = linhas.Count(l => l.Situacao is SituacaoComponente.AtualizacaoDisponivel or SituacaoComponente.Ausente or SituacaoComponente.ComErro);
            situacao = atualizar > 0 ? SituacaoComponente.AtualizacaoDisponivel : emDia == linhas.Count ? SituacaoComponente.EmDia : SituacaoComponente.NaoVerificado;
            titulo = atualizar > 0 ? (atualizar == 1 ? "1 módulo precisa de atenção" : $"{atualizar} módulos precisam de atenção")
                : emDia == linhas.Count ? "O kit está em dia"
                : "Kit funcionando, sem acesso à fonte";
            var partes = new List<string> { $"{emDia} de {linhas.Count} módulos em dia" };
            partes.Add(leitura.Fonte is null ? "fonte não configurada" : leitura.FonteAcessivel ? "fonte: " + leitura.Fonte : "fonte fora do alcance agora (fora da rede da Prefeitura?)");
            if (verificadoAs is { } v) partes.Add("verificado às " + v.ToString("HH:mm", CultureInfo.InvariantCulture));
            texto = string.Join(" · ", partes);
        }
        var (fundo, icone, glifo) = EstilosDoKit(situacao, resumo: true, trabalhando: trabalhando);
        p.SeloResumoKit.ClearValue(Border.BackgroundProperty); // O fundo inicial do XAML tem precedência sobre o estilo.
        p.SeloResumoKit.Padding = new Thickness(0);
        p.SeloResumoKit.Style = fundo;
        p.IconeResumoKit.Style = icone;
        p.IconeResumoKit.Glyph = glifo;
        p.TituloResumoKit.Text = titulo ?? "";
        p.TextoResumoKit.Text = texto ?? "";
        p.BarraKit.Visibility = trabalhando ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>O texto do botão de cada cartão, pela situação.</summary>
    static string TextoDoBotao(LinhaComponente l) => l.Situacao switch
    {
        SituacaoComponente.Ausente => "Instalar",
        SituacaoComponente.EmDia when l.Componente.Id == "pdf" => "Conferir",
        SituacaoComponente.EmDia => "Reinstalar",
        _ => "Atualizar",
    };

    void MostrarComponentes(LeituraDoKit leitura)
    {
        var p = PaginaDeAjustes;
        var recursos = Application.Current.Resources;
        p.TextoFonteComponentes.Text = leitura.TextoFonte;
        p.TextoTarefaKit.Text = leitura.TextoTarefa;
        p.ListaComponentesKit.Children.Clear();
        botoesDosComponentes.Clear();
        andamentoDosComponentes.Clear();
        foreach (var linha in leitura.Linhas)
        {
            var cartao = new Grid { Padding = new Thickness(16), RowSpacing = 10 };
            for (var k = 0; k < 4; k++) cartao.RowDefinitions.Add(new RowDefinition { Height = k == 1 ? new GridLength(1, GridUnitType.Star) : GridLength.Auto });

            var topo = new Grid { ColumnSpacing = 12 };
            topo.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            topo.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            topo.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var icone = new Border { Width = 40, Height = 40, CornerRadius = new CornerRadius(8), Style = (Style)recursos["PmvniFundoSuaveKit"], VerticalAlignment = VerticalAlignment.Top,
                Child = new FontIcon { Glyph = GlifoDoModulo(linha.Componente.Id), FontSize = 18, Style = (Style)recursos["PmvniIconeDestaqueStyle"] } };
            topo.Children.Add(icone);
            var nomes = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
            nomes.Children.Add(new TextBlock { Text = linha.Componente.Nome, TextWrapping = TextWrapping.Wrap, Style = (Style)recursos["PmvniAjusteTitulo"] });
            var versao = linha.Instalada is null ? "não instalado"
                : linha.Situacao == SituacaoComponente.AtualizacaoDisponivel && linha.Disponivel is not null ? linha.Instalada + "  →  " + linha.Disponivel
                : linha.Instalada;
            nomes.Children.Add(new TextBlock { Text = versao, TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true, Style = (Style)recursos["PmvniAjusteAjuda"] });
            Grid.SetColumn(nomes, 1);
            topo.Children.Add(nomes);
            var selo = SeloDaSituacao(linha.Situacao, linha.Situacao == SituacaoComponente.AtualizacaoDisponivel ? "Nova versão" : linha.TextoSituacao);
            Grid.SetColumn(selo, 2);
            topo.Children.Add(selo);
            cartao.Children.Add(topo);

            var detalhe = new TextBlock { Text = linha.Detalhe, TextWrapping = TextWrapping.Wrap,
                Style = (Style)recursos[linha.Situacao == SituacaoComponente.ComErro ? "PmvniAjusteAjudaErro" : "PmvniAjusteAjuda"] };
            Grid.SetRow(detalhe, 1);
            cartao.Children.Add(detalhe);

            var andamento = new StackPanel { Spacing = 4, Visibility = Visibility.Collapsed };
            andamento.Children.Add(new ProgressBar { IsIndeterminate = true });
            var textoAndamento = new TextBlock { TextWrapping = TextWrapping.Wrap, Style = (Style)recursos["PmvniAjusteAjuda"] };
            andamento.Children.Add(textoAndamento);
            Grid.SetRow(andamento, 2);
            cartao.Children.Add(andamento);

            var botao = new Button { Content = TextoDoBotao(linha), HorizontalAlignment = HorizontalAlignment.Right, IsEnabled = !atualizandoComponente };
            if (linha.Situacao is SituacaoComponente.AtualizacaoDisponivel or SituacaoComponente.Ausente) botao.Style = (Style)recursos["AccentButtonStyle"];
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(botao, TextoDoBotao(linha) + " " + linha.Componente.Nome);
            Dicas.Aplicar(botao, TextoDoBotao(linha), linha.Componente.Parte == "correio"
                ? "Atualiza o e-mail. Se faltar o pacote mais recente, sincroniza a cópia local do kit antes de instalar."
                : linha.Componente.Parte is { } parte
                ? "Atualiza só " + ComponentesDoKit.NomeDaParte(parte) + ". O andamento aparece neste cartão."
                : linha.TextoDica);
            botao.Click += async (_, _) => await AtualizarComponenteAsync(linha);
            Grid.SetRow(botao, 3);
            cartao.Children.Add(botao);

            p.ListaComponentesKit.Children.Add(new Border { Style = (Style)recursos["PmvniAjusteGrupo"], Child = cartao });
            botoesDosComponentes[linha.Componente.Id] = botao;
            andamentoDosComponentes[linha.Componente.Id] = (andamento, textoAndamento);
        }
        OrganizarCartoesDoKit();
    }

    /// <summary>Os cartões em 1, 2 ou 3 colunas, conforme a largura da página.</summary>
    void OrganizarCartoesDoKit() => OrganizarEmColunas(PaginaDeAjustes.ListaComponentesKit, 1080, 620);

    /// <summary>Ajustes › Kit PMVNI › Biblioteca de modelos (2026-12-06): um cartão por tipo de despacho, no desenho dos cartões do kit —
    /// ícone, nome, selo Disponível/Indisponível e o motivo quando falta algo. Chamado por MostrarKitNosAjustes (MainWindow.NovoDespacho.cs).</summary>
    void MostrarBibliotecaDeModelos()
    {
        if (fechada) return;
        var p = PaginaDeAjustes;
        var recursos = Application.Current.Resources;
        var padrao = string.IsNullOrWhiteSpace(ajustes.PastaKit);
        p.TextoPastaKit.Text = ajustes.PastaKitEfetiva;
        p.TextoSeloPastaKit.Text = !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("PMVNI_KIT_RAIZ"))
            ? "Pasta definida pelo ambiente" : padrao ? "Pasta padrão" : "Pasta escolhida";
        p.BotaoKitPadrao.IsEnabled = !padrao;
        p.LinhasModelos.Children.Clear();
        if (modelos is not { } m) { p.TextoModelos.Text = "Lendo os modelos de despacho do kit…"; return; }
        foreach (var tipo in RegistroModelos.TiposEmitidos)
        {
            var motivo = FluxoNovoDespacho.MotivoDesabilitado(tipo, m, false);
            var cartao = new Grid { ColumnSpacing = 12 };
            cartao.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            cartao.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            cartao.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            cartao.Children.Add(new Border
            {
                Width = 36, Height = 36, CornerRadius = new CornerRadius(8), VerticalAlignment = VerticalAlignment.Top,
                Style = (Style)recursos["PmvniFundoSuaveKit"],
                Child = new FontIcon { Glyph = GlifoDoTipo(tipo), FontSize = 16, Style = (Style)recursos["PmvniIconeDestaqueStyle"] },
            });
            var textos = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
            textos.Children.Add(new TextBlock { Text = RegistroModelos.Rotulo(tipo), TextWrapping = TextWrapping.Wrap, Style = (Style)recursos["PmvniAjusteTitulo"] });
            if (motivo is not null)
                textos.Children.Add(new TextBlock { Text = motivo, TextWrapping = TextWrapping.Wrap, Style = (Style)recursos["PmvniAjusteAjudaAtencao"] });
            Grid.SetColumn(textos, 1);
            cartao.Children.Add(textos);
            var selo = SeloDaSituacao(motivo is null ? SituacaoComponente.EmDia : SituacaoComponente.Ausente, motivo is null ? "Disponível" : "Indisponível");
            selo.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(selo, 2);
            cartao.Children.Add(selo);
            p.LinhasModelos.Children.Add(new Border
            {
                Style = (Style)recursos["PmvniCartaoModeloKit"],
                BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8), Padding = new Thickness(12, 10, 12, 10), Child = cartao,
            });
        }
        OrganizarEmColunas(p.LinhasModelos, 900, 520);
        p.TextoModelos.Text = string.Join(Environment.NewLine,
            (m.Fonte is { } f ? new[] { "Modelos lidos de: " + f.Origem } : Array.Empty<string>()).Concat(m.Falhas));
    }

    static string GlifoDoTipo(TipoDespacho tipo) => tipo switch
    {
        TipoDespacho.Correcao => Glifos.Editar,
        TipoDespacho.Aprovacao => Glifos.Validar,
        TipoDespacho.Entrega => Glifos.Saida,
        TipoDespacho.Devolucao => Glifos.Voltar,
        _ => Glifos.Documento,
    };

    /// <summary>Os filhos de <paramref name="grade"/> em 3 colunas a partir de <paramref name="tres"/> px, 2 a partir de <paramref name="duas"/>, senão 1.</summary>
    static void OrganizarEmColunas(Grid grade, double tres, double duas)
    {
        var largura = grade.ActualWidth;
        var colunas = largura >= tres ? 3 : largura >= duas ? 2 : 1;
        var n = grade.Children.Count;
        var linhas = (n + colunas - 1) / colunas;
        if (grade.ColumnDefinitions.Count != colunas)
        {
            grade.ColumnDefinitions.Clear();
            for (var c = 0; c < colunas; c++) grade.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        }
        if (grade.RowDefinitions.Count != linhas)
        {
            grade.RowDefinitions.Clear();
            for (var r = 0; r < linhas; r++) grade.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        }
        for (var k = 0; k < n; k++)
        {
            var filho = (FrameworkElement)grade.Children[k];
            Grid.SetColumn(filho, k % colunas);
            Grid.SetRow(filho, k / colunas);
        }
    }

    /// <summary>O botão de um cartão (ou "Atualizar tudo", com <paramref name="linha"/> null). O e-mail é reinstalado pelo próprio Editor; os outros
    /// módulos avulsos em segundo plano. Para o kit completo, abra a janela do instalador e
    /// acompanhe os mesmos eventos no cartão até o usuário fechar a janela.</summary>
    internal async Task AtualizarComponenteAsync(LinhaComponente? linha)
    {
        var p = PaginaDeAjustes;
        void Habilitar(bool sim)
        {
            p.BotaoAtualizarTodosComponentes.IsEnabled = sim;
            p.BotaoVerificarComponentes.IsEnabled = sim;
            foreach (var b in botoesDosComponentes.Values) b.IsEnabled = sim;
        }
        if (fechada || atualizandoComponente) return;
        atualizandoComponente = true;
        geracaoComponentes++;
        Habilitar(false);
        var nome = linha?.Componente.Nome ?? "o kit";
        void Andamento(string texto)
        {
            if (fechada) return;
            if (linha is not null && andamentoDosComponentes.TryGetValue(linha.Componente.Id, out var a))
            {
                a.Painel.Visibility = Visibility.Visible;
                a.Texto.Text = texto;
            }
            else MostrarResumoKit(null, "Atualizando o kit…", texto, true);
        }
        void Resultado(string codigo, string texto)
        {
            if (fechada) return;
            var severidade = codigo switch { "0" => InfoBarSeverity.Success, "3" => InfoBarSeverity.Informational, "1" or "2" or "42" or "sem-confirmacao" => InfoBarSeverity.Error, _ => InfoBarSeverity.Warning };
            MostrarMensagem(severidade, linha is null ? "Atualização do kit" : linha.Componente.Nome, texto);
            p.TextoResultadoComponentes.Text = texto;
            if (!fechada && codigo != "3")
            {
                // Falhas de abertura do instalador podem conter caminhos e dados do processo.
                var resumo = codigo == "1" ? "Não foi possível atualizar. Veja o motivo no painel Kit PMVNI."
                    : codigo == "4" ? ComponentesDoKit.TextoDoCodigo("4")
                    : codigo == "10" ? "Há itens a verificar. Confira o andamento no painel Kit PMVNI."
                    : texto;
                NotificacoesWindows.Mostrar(AssuntoAviso.Kit, linha is null ? "Atualização do kit PMVNI" : "Kit PMVNI · " + nome, resumo);
            }
        }
        try
        {
            if (linha?.Componente.Parte == "correio")
            {
                Andamento("Conferindo o pacote do e-mail…");
                var kitDoCorreio = await KitParaAtualizarCorreioAsync(Andamento);
                if (fechada) return;
                Andamento("Instalando o e-mail a partir do kit…");
                await AplicarPacoteDoCorreioAsync(kitDoCorreio);
                await VerificarComponentesAsync();
                if (CodigoAposConferirCorreio("0", LeituraDoKitAtual) == "0")
                    Resultado("0", "E-mail instalado e em dia.");
                else Resultado("10", "A instalação terminou, mas não foi possível confirmar a versão do e-mail. Verifique o kit novamente.");
                return;
            }
            var analises = ProcessosComAnaliseEmAndamento();
            if (analises.Count > 0)
            {
                Resultado("4", AtualizacaoKit.AvisoAnaliseEmAndamento(analises));
                return;
            }
            var completo = linha is null || linha.SoPeloTodos || linha.Componente.Parte is null;
            Andamento(completo ? "Abrindo a janela do instalador do kit…" : "Iniciando…");
            var origens = OrigensDoKitDoComputador();
            // Releia a configuração da estação no clique. A leitura do cartão pode preceder
            // uma reinstalação, uma troca de pasta ou uma atualização pela tarefa do Windows.
            var (fonte, kit) = await Task.Run(() => ComponentesDoKit.FonteDoKit(origens)).WaitAsync(ComponentesDoKit.EsperaDaFonte);
            var pasta = completo ? Directory.CreateDirectory(AtualizadorDoKit.BaseLocal).FullName : await AtualizadorDoKit.ExtrairAsync();
            var eventos = Path.Combine(pasta, $"kit-{Guid.NewGuid():N}.jsonl");
            System.Diagnostics.Process? processo = null;
            void Iniciar(System.Diagnostics.ProcessStartInfo inicio)
            {
                if (LancadorDoKit is { } simulado) { simulado(inicio); return; }
                processo = TravaDeProgramas.Iniciar(inicio) ?? throw new IOException("O Windows não iniciou o instalador do kit.");
            }
            var texto = await ComponentesDoKit.AtualizarAsync(linha, analises, pasta, kit, Iniciar, eventos, origens.PastaPmvni, fonte);
            using var execucao = processo;
            if (execucao is null)
            {
                Resultado("1", texto);
                await VerificarComponentesAsync();
                return;
            }
            Andamento(texto);
            var leitor = new AndamentoDoKit(eventos);
            var espera = System.Diagnostics.Stopwatch.StartNew();
            while (!fechada && !execucao.HasExited)
            {
                if (espera.Elapsed >= TimeSpan.FromMinutes(30))
                {
                    Resultado("10", "O Windows ainda não confirmou o término. Use Verificar daqui a pouco.");
                    return;
                }
                if (await Task.Run(leitor.Ler))
                    Andamento(completo && leitor.CodigoFinal is not null
                        ? "Confira o resultado e feche a janela do instalador para o Editor continuar."
                        : leitor.Texto);
                await Task.Delay(500);
            }
            if (fechada) return;
            var codigo = execucao.ExitCode.ToString(CultureInfo.InvariantCulture);
            if (completo && codigo == "0")
            {
                // A janela permite tentar de novo. O arquivo pode ter sido recriado até com
                // o mesmo tamanho, por isso confirme a última tentativa desde o início.
                codigo = await Task.Run(() => AndamentoDoKit.ConfirmarTermino(eventos));
            }
            try { File.Delete(eventos); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            await VerificarComponentesAsync();
            if (fechada) return;
            // A mesma versão do Thunderbird e da extensão pode vir em um pacote corrigido.
            string? pendenciaCorreio = null;
            if (linha is null && codigo is "0" or "10" && LeituraDoKitAtual is { } leitura)
            {
                Andamento("Conferindo o pacote do e-mail…");
                try
                {
                    if (await AplicarPacoteDoCorreioAsync(leitura.KitLocal)) await VerificarComponentesAsync();
                }
                catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
                {
                    RegistroErros.Gravar("kit.correio", e);
                    codigo = "10";
                    pendenciaCorreio = MensagensDeErro.Traduzir(e);
                    await VerificarComponentesAsync();
                }
            }
            if (linha is null) codigo = CodigoAposConferirCorreio(codigo, LeituraDoKitAtual);
            else if (codigo == "0" && LeituraDoKitAtual is null) codigo = "10";
            var resultado = linha is null ? ComponentesDoKit.TextoDoCodigo(codigo)
                : codigo == "0" ? nome + ": pronto." : ComponentesDoKit.TextoDoCodigo(codigo);
            if (pendenciaCorreio is not null) resultado += " Não foi possível atualizar o e-mail. " + pendenciaCorreio + ".";
            Resultado(codigo, resultado);
        }
        catch (System.ComponentModel.Win32Exception e) when (e.NativeErrorCode is 5 or 740 or 1260)
        {
            RegistroErros.Gravar("kit.componentes.abrir", e);
            Resultado("1", "O Windows bloqueou a abertura do instalador. Confira a permissão para executar o kit nesta estação com o suporte da Prefeitura.");
        }
        catch (Exception e)
        {
            RegistroErros.Gravar("kit.componentes.atualizar", e);
            Resultado("1", "Não foi possível atualizar " + (linha is null ? "o kit" : nome) + ". " + MensagensDeErro.ParaUsuario(e));
        }
        finally
        {
            atualizandoComponente = false;
            if (!fechada)
            {
                Habilitar(true);
                foreach (var a in andamentoDosComponentes.Values) a.Painel.Visibility = Visibility.Collapsed;
                if (LeituraDoKitAtual is { } l) MostrarResumoKit(l);
                else if (p.BarraKit.Visibility == Visibility.Visible)
                    MostrarResumoKit(null, "Confira o kit", p.TextoResultadoComponentes.Text, false, SituacaoComponente.NaoVerificado);
            }
        }
    }

    // O instalador do kit pode terminar com êxito mesmo quando o complemento do Editor ficou pendente.
    internal static string CodigoAposConferirCorreio(string codigo, LeituraDoKit? leitura) =>
        codigo == "0" && leitura?.Linhas.FirstOrDefault(l => l.Componente.Id == "correio")?.Situacao != SituacaoComponente.EmDia
            ? "10" : codigo;

    /// <summary>As execuções em andamento na janela e as guardadas para retomada com a trava de execução viva.</summary>
    IReadOnlyList<string> ProcessosComAnaliseEmAndamento()
    {
        var nomes = new List<string>();
        if (sessaoNR is not null)
            nomes.AddRange(sessaoNR.Execucoes.Where(e => e.Fim is not { IsCompleted: true }).Select(e => e.Processo.NomePasta));
        nomes.AddRange(AtualizacaoKit.ChatGptEmAndamento(ajustes.ExecucoesChatGpt)
            .Select(e => Path.GetFileName(Path.TrimEndingDirectorySeparator(e.Processo))));
        return nomes.Where(n => !string.IsNullOrWhiteSpace(n)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    bool notificouAtualizacaoPronta;

    void MostrarEstadoAtualizacao(EstadoAtualizacao e)
    {
        if (fechada) return;
        var p = PaginaDeAjustes;
        p.TextoEstadoAtualizacao.Text = e.Texto;
        p.BotaoVerificarAtualizacoes.IsEnabled = e.Etapa is EtapaAtualizacao.EmDia or EtapaAtualizacao.ComponentesPendentes or EtapaAtualizacao.Falhou;
        p.BotaoReiniciarAtualizacao.Visibility = e.Etapa == EtapaAtualizacao.Pronta ? Visibility.Visible : Visibility.Collapsed;
        p.AlternarAtualizarSozinho.IsEnabled = Atualizador.Habilitado;
        p.TextoOQueMudou.Text = string.IsNullOrWhiteSpace(e.Notas) ? "As notas aparecem aqui depois da primeira verificação." : e.Notas;
        if (e.Etapa == EtapaAtualizacao.Pronta && !notificouAtualizacaoPronta)
        {
            notificouAtualizacaoPronta = true;
            NotificacoesWindows.Mostrar(AssuntoAviso.Atualizacao, "Atualização do Editor pronta", e.Texto);
            if (Raiz.XamlRoot is not null) _ = PerguntarAtualizacaoObrigatoriaAsync(e);
            else
            {
                void AoCarregar(object s, RoutedEventArgs a)
                {
                    Raiz.Loaded -= AoCarregar;
                    if (!fechada && Atualizador.UltimoEstado is { Etapa: EtapaAtualizacao.Pronta } pronto)
                        _ = PerguntarAtualizacaoObrigatoriaAsync(pronto);
                }
                Raiz.Loaded += AoCarregar;
            }
        }
    }

    Microsoft.UI.Dispatching.DispatcherQueueTimer? relogioLembreteAtualizacao;
    bool avisoAtualizacaoAberto;

    void ReiniciarParaAtualizacao()
    {
        relogioLembreteAtualizacao?.Stop();
        Atualizador.PedirReabertura();
        // Fecha pelo mesmo caminho do X da janela (grava e pergunta o que for preciso); desistir de fechar cancela a reabertura em 10 min.
        PostMessage(WinRT.Interop.WindowNative.GetWindowHandle(this), 0x0010 /* WM_CLOSE */, IntPtr.Zero, IntPtr.Zero);
    }

    async Task PerguntarAtualizacaoObrigatoriaAsync(EstadoAtualizacao e)
    {
        if (fechada || avisoAtualizacaoAberto || Autoteste.Ativo || Raiz.XamlRoot is null) return;
        avisoAtualizacaoAberto = true;
        relogioLembreteAtualizacao?.Stop();
        try
        {
            var painel = new StackPanel { Spacing = 10, MaxWidth = 460 };
            painel.Children.Add(new TextBlock
            {
                Text = e.Texto,
                TextWrapping = TextWrapping.Wrap,
                TextAlignment = TextAlignment.Left,
            });
            if (!string.IsNullOrWhiteSpace(e.Notas))
            {
                painel.Children.Add(new ScrollViewer
                {
                    MaxHeight = 240,
                    Content = new TextBlock
                    {
                        Text = e.Notas,
                        TextWrapping = TextWrapping.Wrap,
                        TextAlignment = TextAlignment.Left,
                        Style = (Style)Application.Current.Resources["PmvniSecondaryTextStyle"],
                    },
                });
            }
            var dialogo = new ContentDialog
            {
                Title = "Atualização disponível",
                Content = painel,
                PrimaryButtonText = "Atualizar agora",
                CloseButtonText = "Lembrar em 10 minutos",
                DefaultButton = ContentDialogButton.Primary,
            };
            var resposta = await filaDialogos.MostrarAsync(dialogo);
            if (fechada) return;
            if (resposta == ContentDialogResult.Primary)
            {
                ReiniciarParaAtualizacao();
                return;
            }
            AgendarLembreteAtualizacao(e);
        }
        catch (Exception erro)
        {
            RegistroErros.Gravar("atualizacao.prompt", erro);
            if (!fechada) AgendarLembreteAtualizacao(e);
        }
        finally { avisoAtualizacaoAberto = false; }
    }

    void AgendarLembreteAtualizacao(EstadoAtualizacao e)
    {
        if (fechada) return;
        if (relogioLembreteAtualizacao is null)
        {
            relogioLembreteAtualizacao = DispatcherQueue.CreateTimer();
            relogioLembreteAtualizacao.Interval = TimeSpan.FromMinutes(10);
            relogioLembreteAtualizacao.IsRepeating = false;
            relogioLembreteAtualizacao.Tick += (_, _) =>
            {
                if (!fechada && Atualizador.UltimoEstado is { Etapa: EtapaAtualizacao.Pronta } estado)
                    _ = PerguntarAtualizacaoObrigatoriaAsync(estado);
            };
        }
        relogioLembreteAtualizacao.Stop();
        relogioLembreteAtualizacao.Start();
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
    internal static extern bool PostMessage(IntPtr janela, uint mensagem, IntPtr w, IntPtr l);

    string TextoDasVersoes()
    {
        var versao = typeof(MainWindow).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion?.Split('+')[0]
            ?? typeof(MainWindow).Assembly.GetName().Version?.ToString() ?? "?";
        var webview = R.Navegador.CoreWebView2?.Environment.BrowserVersionString ?? FabricaWebView2.VersaoDisponivel() ?? "ausente";
        // 1.0.0: a versão exibida ("1.0") e, entre parênteses, a técnica ("1.0.0"), que o suporte usa.
        var exibida = RegrasAtualizacao.VersaoExibida(versao);
        return $"Versão do app: {(exibida == versao ? versao : $"{exibida} ({versao})")}{Environment.NewLine}Modelo do relatório: rev{ModeloOficial.Revisao}{Environment.NewLine}WebView2: {webview}"
            + $"{Environment.NewLine}PDF.js {RecursosLegislacao.VersaoPdfJs} (Apache-2.0)";
    }

    // ---------- recentes ----------

    /// <summary>O arquivo que acabou de ser aberto ou gravado vai para o topo do menu e dos cartões iniciais.</summary>
    void RegistrarRecente(string caminho)
    {
        var completo = Path.GetFullPath(caminho);
        ajustes.AdicionarRecente(completo);
        SalvarAjustes();
        if (fechada) return;
        // O arquivo que acabou de abrir já existe, mesmo se outro recente estiver numa rede lenta.
        recentesConferidos.Add(completo);
        MostrarRecentesConferidos();
        AtualizarRecentes();
    }

    int geracaoRecentes;
    readonly HashSet<string> recentesConferidos = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Confere quais recentes ainda existem (só o que existe aparece; nada fica desabilitado) e habilita o menu se houver algum. A conferência
    /// do disco corre fora da thread da interface: um recente numa pasta de rede lenta não congela a janela a cada ativação.</summary>
    void AtualizarRecentes()
    {
        if (fechada) return;
        _ = AtualizarRecentesAsync();
    }

    async Task AtualizarRecentesAsync()
    {
        var lista = ajustes.Recentes.ToList();
        var geracao = ++geracaoRecentes;
        List<string> existentes;
        try { existentes = await Task.Run(() => lista.Where(File.Exists).ToList()); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return; }
        if (fechada || geracao != geracaoRecentes) return;
        recentesConferidos.Clear();
        recentesConferidos.UnionWith(existentes);
        MostrarRecentesConferidos();
    }

    void MostrarRecentesConferidos()
    {
        recentesConferidos.IntersectWith(ajustes.Recentes);
        haRecentes = recentesConferidos.Count > 0 || HistoricoRecente.Any();
        // A tela inicial de Relatórios mostra os 3 mais recentes que ainda existem (do acesso mais recente ao mais antigo).
        R.TextoVazio.DefinirRecentes(ajustes.Recentes.Where(recentesConferidos.Contains).Take(3).Select(c => (Path.GetFileName(c), c)).ToList());
        AtualizarComandos();
    }

    const string ValorLimparRecentes = "comando:limpar-recentes";
    IEnumerable<AnaliseHistorica> HistoricoRecente => historicoAnalises.Where(h => h.Alterada.Ticks > ajustes.RecentesLimposEmUtc);
    void LimparListaDeRecentes()
    {
        ajustes.LimparRecentes();
        SalvarAjustes();
        geracaoRecentes++;
        MostrarRecentesConferidos();
    }

    IReadOnlyList<(string Texto, string Valor, string Dica)> ItensDoMenuDaFaixa(string menu)
    {
        if (menu == ComandosApp.ProcessosAno) return ItensDoMenuAno();
        if (menu == ComandosApp.FigurasAbrirEditor) return ItensDoMenuFiguras();
        if (menu == ComandosApp.CadLayout) return ItensDoMenuLayoutCad();
        if (menu != ComandosApp.ArquivoRecentes) return [];
        // Nunca repetir File.Exists no clique do menu. A abertura valida novamente o item escolhido.
        var lista = ajustes.Recentes.Where(recentesConferidos.Contains).ToList();
        // O histórico filtrado uma vez (antes era refiltrado para cada recente).
        var historico = HistoricoRecente.ToList();
        haRecentes = lista.Count > 0 || historico.Count > 0;
        return historico.Select(h => (h.Identificacao, h.Registro, h.Registro)).Concat(lista.Where(c => !historico.Any(h => string.Equals(h.Pacote, c, StringComparison.OrdinalIgnoreCase))).Select(c =>
        {
            var pasta = Path.GetFileName(Path.GetDirectoryName(c)) ?? "";
            return (pasta.Length == 0 ? Path.GetFileName(c) : Path.GetFileName(c) + "  ·  " + pasta, c, c);
        })).Concat(haRecentes ? new[] { ("Limpar recentes", ValorLimparRecentes, "Limpar a lista de recentes") } : []).ToList();
    }

    /// <summary>Arquivo › Recentes: abre o relatório escolhido (na fila de comandos, como Abrir); se ele sumiu, avisa.</summary>
    internal Task AbrirRecenteAsync(string caminho) => historicoAnalises.FirstOrDefault(h => MesmoRegistro(h.Registro, caminho)) is { } item
        ? TentarAsync(() => AbrirHistoricoAsync(item)) : NaFilaAsync(() => TentarAsync(async () =>
    {
        var existe = await Task.Run(() => File.Exists(caminho));
        if (fechada) return;
        if (!existe)
        {
            MostrarMensagem(InfoBarSeverity.Warning, "O arquivo não existe mais", Path.GetFileName(caminho) + " não está mais em " + Path.GetDirectoryName(caminho) + ".");
            AtualizarRecentes();
            return;
        }
        await AbrirPacoteAsync(caminho);
    }));

    // ---------- comparar com o original ----------

    /// <summary>O texto de "Comparar com o original" para o relatório aberto (o mesmo que a janela mostra).</summary>
    internal string TextoComparacao()
    {
        if (sessao?.Atual is null) return "Nenhum relatório aberto.";
        var p = sessao.Revisao.Projeto;
        var h = sessao.Revisao.HistoricoCompleto;
        var texto = Comparacao.Texto(Comparacao.Diferencas(p, h), Comparacao.CitacoesImportadas(p, h), Comparacao.DiferencasLinhas(p));
        // Figuras (Etapa 4): marcações, recortes e textos das figuras, à parte (só quando alguma figura mudou).
        return ComparacaoFiguras.Texto(p) is { Length: > 0 } figuras ? texto + "\n\n" + figuras : texto;
    }

    Task CompararAsync() => Perguntas.Atual.InformarAsync("Comparar com o original", TextoComparacao());

    // ---------- Ajustes › Legislação ----------

    SessaoLegislacao legislacao = null!;
    CancellationTokenSource? cancelarAnexo;
    readonly CancellationTokenSource cancelarReindexacao = new();
    Task reindexacao = Task.CompletedTask;
    IReadOnlyList<LinhaAnexo> linhasLegislacao = [];
    readonly SemaphoreSlim releituraLegislacao = new(1, 1);
    readonly System.Collections.ObjectModel.ObservableCollection<LinhaAnexo> linhasNaTela = [];
    bool releituraAdiada;

    internal SessaoLegislacao Legislacao => legislacao;

    void IniciarLegislacaoAjustes()
    {
        // 2026-11-29: o roteiro e o autoteste (pasta de dados própria) nunca publicam normas no kit, nem com PMVNI_KIT_RAIZ apontando para o
        // kit real: as normas fictícias dos passos 57 a 60 ficavam no inventário do kit (NormaDoKit.Sincronizar).
        var perfilReal = Environment.GetEnvironmentVariable(PastaDados.VariavelAmbiente) is null;
        legislacao = new SessaoLegislacao(PastaDados.PastaLegislacao, CriarExtratorLegislacaoAsync,
            () => perfilReal ? ajustes.PastaKitEfetiva : null,
            pastaOcr: perfilReal || Environment.GetEnvironmentVariable("PMVNI_CAPTURA_APENAS") == "leis"
                ? Path.Combine(PastaDados.Raiz, "legislacao-ocr") : null, removerExemplos: perfilReal);
        legislacao.OcrConcluido += () => DispatcherQueue.TryEnqueue(() => _ = AtualizarConsultaAposOcrAsync());
        legislacao.Mudou += () => DispatcherQueue.TryEnqueue(() => _ = AtualizarListaLegislacaoAsync());
        var a = PaginaDeAjustes;
        a.ListaAnexos.ItemsSource = linhasNaTela;
        // Os manipuladores daqui são async void: nenhuma exceção sai deles (mensagem em português na InfoBar, detalhe no registro).
        a.BotaoAnexarLegislacao.Click += async (_, _) => await SemDerrubarAsync(() => AnexarLegislacaoAsync());
        a.BotaoCancelarLegislacao.Click += (_, _) => cancelarAnexo?.Cancel();
        PaginaDeLegislacao.BotaoCancelarAnexo.Click += (_, _) => cancelarAnexo?.Cancel();
        a.TituloEditado = async (id, t) =>
        {
            try { return await RenomearAnexoAsync(id, t); }
            catch (Exception e) { var texto = Erro(e); MostrarAvisoLegislacao(InfoBarSeverity.Error, "Título não alterado", texto); return texto; }
        };
        a.TituloConcluido += async () => { if (releituraAdiada) await SemDerrubarAsync(AtualizarListaLegislacaoAsync); };
        a.EsferaEscolhida = async (id, e) =>
        {
            try { return await DefinirEsferaAnexoAsync(id, e); }
            catch (Exception x) { MostrarAvisoLegislacao(InfoBarSeverity.Error, "Esfera não alterada", Erro(x)); return false; }
        };
        a.SubstituirPedido += async id => await SemDerrubarAsync(() => SubstituirAnexoAsync(id));
        a.ExcluirPedido += async id => await SemDerrubarAsync(() => ExcluirAnexoAsync(id));
        a.CategoriaMostrada += tag =>
        {
            if (tag == CategoriasAjustes.Legislacao && PaginaAjustesVisivel) Soltar(EntrarNaLegislacaoDosAjustesAsync);
        };
    }

    /// <summary>O extrator real (PDF.js num WebView2 oculto e InPrivate sobre esta janela, no ambiente da tela), criado na thread da
    /// interface, de onde quer que a sessão o peça.</summary>
    Task<IExtratorPdf> CriarExtratorLegislacaoAsync()
    {
        var tcs = new TaskCompletionSource<IExtratorPdf>(TaskCreationOptions.RunContinuationsAsynchronously);
        if (!DispatcherQueue.TryEnqueue(async () =>
        {
            try
            {
                if (fechada) throw new InvalidOperationException("A janela foi fechada.");
                var ambiente = R.Navegador.CoreWebView2?.Environment ?? await ambienteDaTela.Task.WaitAsync(TimeSpan.FromSeconds(60));
                var janela = WinRT.Interop.WindowNative.GetWindowHandle(this);
                tcs.TrySetResult(await Pmvni.Composicao.Web.Legislacao.ExtratorPdfJs.CriarAsync(ambiente, janela, legislacao.Servidor));
            }
            catch (Exception e) { tcs.TrySetException(e); }
        })) tcs.TrySetException(new InvalidOperationException("A janela foi fechada."));
        return tcs.Task;
    }

    /// <summary>Ao abrir Ajustes › Legislação, apaga entradas órfãs (mais de 1 dia), mostra os avisos da carga e refaz em segundo plano os índices
    /// que faltam (selo "Preparando a pesquisa…").</summary>
    async Task EntrarNaLegislacaoDosAjustesAsync()
    {
        try
        {
            await Task.Run(legislacao.Acervo.LimparEntradasOrfas);
            await AtualizarListaLegislacaoAsync();
            if (reindexacao.IsCompleted && !legislacao.Acervo.SomenteLeitura)
                reindexacao = legislacao.ReindexarPendentesAsync(cancelarReindexacao.Token);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { MostrarAvisoLegislacao(InfoBarSeverity.Error, "Legislação", Erro(e)); }
    }

    /// <summary>Relê o acervo e redesenha a seção: total, linhas, só leitura e os avisos pendentes do acervo (lidos uma vez).</summary>
    internal async Task AtualizarListaLegislacaoAsync()
    {
        // Uma releitura por vez, na ordem: a que termina por último leu o acervo por último (quem espera esta vê o estado de agora).
        await releituraLegislacao.WaitAsync();
        try { await RelerLegislacaoAsync(); }
        catch (Exception e)
        {
            MostrarAvisoLegislacao(InfoBarSeverity.Error, "Não foi possível ler a legislação anexada", Erro(e));
            ReabilitarLegislacao();
        }
        finally { releituraLegislacao.Release(); }
    }

    /// <summary>Roda uma ação da tela da legislação sem deixar exceção escapar (manipuladores async void).</summary>
    async Task SemDerrubarAsync(Func<Task> acao)
    {
        try { await acao(); }
        catch (Exception e) { MostrarAvisoLegislacao(InfoBarSeverity.Error, "A operação falhou", Erro(e)); }
    }

    void ReabilitarLegislacao()
    {
        if (fechada) return;
        var livre = !legislacao.Acervo.SomenteLeitura && cancelarAnexo is null;
        PaginaDeAjustes.BotaoAnexarLegislacao.IsEnabled = livre;
        PaginaDeAjustes.ConteudoAnexos.IsEnabled = livre;
    }

    /// <summary>Uma caixa de título das linhas está com o foco (o usuário está digitando).</summary>
    bool EditandoTituloDeAnexo() =>
        Raiz.XamlRoot is not null && FocusManager.GetFocusedElement(Raiz.XamlRoot) is TextBox { DataContext: LinhaAnexo };

    /// <summary>Atualiza as linhas na tela no lugar, por id: o que não mudou fica com o mesmo elemento (foco, rolagem e texto).</summary>
    void SincronizarLinhas(IReadOnlyList<LinhaAnexo> novas)
    {
        var col = linhasNaTela;
        var ids = novas.Select(l => l.Id).ToHashSet(StringComparer.Ordinal);
        for (var i = col.Count - 1; i >= 0; i--) if (!ids.Contains(col[i].Id)) col.RemoveAt(i);
        for (var i = 0; i < novas.Count; i++)
        {
            var j = -1;
            for (var k = i; k < col.Count; k++) if (col[k].Id == novas[i].Id) { j = k; break; }
            if (j < 0) { col.Insert(i, novas[i]); continue; }
            if (j != i) col.Move(j, i);
            if (col[i] != novas[i]) col[i] = novas[i];
        }
    }

    async Task RelerLegislacaoAsync()
    {
        IReadOnlyList<Anexo> anexos;
        IReadOnlyList<LinhaAnexo> linhas;
        try { (anexos, linhas) = await legislacao.ListarAsync(TimeZoneInfo.Local); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            MostrarAvisoLegislacao(InfoBarSeverity.Error, "Não foi possível ler a legislação anexada", Erro(e));
            ReabilitarLegislacao();     // depois de uma anexação, Anexar e as linhas não ficam desabilitados
            return;
        }
        if (fechada) return;
        linhasLegislacao = linhas;
        var a = PaginaDeAjustes;
        // Com um título em edição, a tela espera o usuário sair da caixa (o texto digitado nunca se perde); os dados já estão novos.
        releituraAdiada = EditandoTituloDeAnexo();
        if (!releituraAdiada) SincronizarLinhas(linhas);
        a.TextoTotalLegislacao.Text = ListaLegislacao.Total(anexos);
        var somenteLeitura = legislacao.Acervo.SomenteLeitura;
        a.TextoSomenteLeituraLegislacao.Text = somenteLeitura ? MensagensAnexo.SomenteLeitura :
            PastaDados.LegislacaoNaOrigem ? "O Editor está usando a biblioteca local anterior. Feche os arquivos em uso e reabra o Editor para concluir a cópia." : "";
        a.TextoSomenteLeituraLegislacao.Visibility = a.TextoSomenteLeituraLegislacao.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        a.BotaoAnexarLegislacao.IsEnabled = !somenteLeitura && cancelarAnexo is null;
        a.ConteudoAnexos.IsEnabled = !somenteLeitura && cancelarAnexo is null;
        var avisos = legislacao.Acervo.LerAvisos();
        if (avisos.Count > 0)
        {
            a.AvisosAcervoLegislacao.Title = "Legislação";
            a.AvisosAcervoLegislacao.Message = string.Join("\n", avisos);
            a.AvisosAcervoLegislacao.IsOpen = true;
        }
        LinhasLegislacaoMudaram(anexos);
    }

    /// <summary>Gancho para o módulo Legislação acompanhar a lista (Tarefa 18).</summary>
    partial void LinhasLegislacaoMudaram(IReadOnlyList<Anexo> anexos);

    /// <summary>O aviso da legislação em Ajustes e, com o módulo Legislação à frente, também nele (onde o usuário está).</summary>
    void MostrarAvisoLegislacao(InfoBarSeverity severidade, string titulo, string mensagem)
    {
        if (fechada) return;
        foreach (var aviso in moduloAtual == Modulo.Legislacao
                     ? new[] { PaginaDeAjustes.AvisoLegislacao, PaginaDeLegislacao.AvisoMensagem }
                     : new[] { PaginaDeAjustes.AvisoLegislacao })
        {
            aviso.Severity = severidade;
            aviso.Title = titulo;
            aviso.Message = mensagem;
            aviso.IsOpen = true;
        }
    }

    /// <summary>O texto do segundo "Anexar PDFs…" com outra anexação correndo.</summary>
    internal const string AnexacaoEmAndamento = "Uma anexação já está em andamento.";

    /// <summary>"Anexar PDFs…": o seletor (múltiplo, .pdf) na fila de comandos; a leitura dos arquivos (cópia, sha, PDF.js) corre fora
    /// dela, com a linha de progresso e "Cancelar". No fim, a InfoBar com o resumo exato (<see cref="ListaLegislacao.Resumo"/>), que
    /// também é devolvido ("" se nada foi escolhido ou outra anexação já corre).</summary>
    internal async Task<string> AnexarLegislacaoAsync(IReadOnlyList<string>? escolhidos = null)
    {
        IReadOnlyList<string> caminhos = [];
        CancellationTokenSource? cts = null;
        var emAndamento = false;
        await NaFilaAsync(() => TentarAsync(async () =>
        {
            if (!PodeAlterarLegislacao()) return;
            if (cancelarAnexo is not null)
            {
                MostrarAvisoLegislacao(InfoBarSeverity.Informational, "Anexar PDFs", AnexacaoEmAndamento);
                emAndamento = true;
                return;
            }
            caminhos = escolhidos ?? await Perguntas.Atual.AbrirArquivosAsync(".pdf");
            if (caminhos.Count == 0) return;
            if (cancelarAnexo is not null)
            {
                MostrarAvisoLegislacao(InfoBarSeverity.Informational, "Anexar PDFs", AnexacaoEmAndamento);
                emAndamento = true;
                return;
            }
            cts = cancelarAnexo = new CancellationTokenSource();
            ComecarProgressoLegislacao();
        }));
        if (cts is null) return emAndamento ? AnexacaoEmAndamento : "";
        try
        {
            var progresso = new Progress<ProgressoAnexo>(p => MostrarProgressoLegislacao("Anexando", p));
            var (anexados, recusas, ignorados) = await legislacao.AnexarContandoAsync(caminhos, progresso, cts.Token);
            var resumo = ListaLegislacao.Resumo(anexados.Count, recusas, ignorados);
            var cancelado = cts.IsCancellationRequested;
            if (cancelado) resumo += "\nAnexação cancelada: o arquivo em andamento não entrou.";
            // Cancelar não é erro: aviso neutro (só as recusas pedem atenção).
            var severidade = recusas.Count > 0 ? InfoBarSeverity.Warning : cancelado ? InfoBarSeverity.Informational : InfoBarSeverity.Success;
            MostrarAvisoLegislacao(severidade, "Anexar PDFs", resumo);
            return resumo;
        }
        catch (Exception e)
        {
            var texto = Erro(e);
            MostrarAvisoLegislacao(InfoBarSeverity.Error, "Não foi possível anexar", texto);
            return texto;
        }
        finally
        {
            TerminarProgressoLegislacao(cts);
            await AtualizarListaLegislacaoAsync();
        }
    }

    /// <summary>"Excluir" de uma linha: confirma com os textos do desenho §11.1 e apaga a linha, a cópia e o índice (o original nunca).
    /// true se excluiu. Cópia presa por outro programa: excluída do catálogo e o aviso aparece.</summary>
    internal Task<bool> ExcluirAnexoAsync(string id) => NaFilaAsync(async () =>
    {
        if (!PodeAlterarLegislacao()) return false;
        Anexo? anexo;
        try { anexo = (await Task.Run(legislacao.Acervo.Listar)).FirstOrDefault(a => a.Id == id); }
        catch (Exception e)
        {
            MostrarAvisoLegislacao(InfoBarSeverity.Error, "Não foi possível excluir", Erro(e));
            return false;
        }
        if (anexo is null) return false;
        var confirmou = await Perguntas.Atual.ConfirmarAsync($"Excluir “{anexo.Titulo}”?",
            $"O editor apagará a cópia do PDF e o índice de pesquisa da biblioteca. O arquivo original ({anexo.ArquivoOriginal}) e os arquivos já publicados no kit PMVNI serão preservados.",
            "Excluir", "Cancelar");
        if (!confirmou) return false;
        try
        {
            var aviso = await legislacao.ExcluirAsync(id, anexo.Sha256);
            if (aviso is not null) MostrarAvisoLegislacao(InfoBarSeverity.Warning, $"“{anexo.Titulo}” foi excluído", aviso);
            else MostrarAvisoLegislacao(InfoBarSeverity.Success, "Excluído", $"“{anexo.Titulo}” foi excluído. O arquivo original não foi alterado.");
            return true;
        }
        catch (Exception e)
        {
            MostrarAvisoLegislacao(InfoBarSeverity.Error, "Não foi possível excluir", Erro(e));
            return false;
        }
        finally { await AtualizarListaLegislacaoAsync(); }
    });

    /// <summary>"Substituir arquivo…": o seletor na fila de comandos; a leitura do arquivo novo corre fora dela (com o progresso). Devolve a
    /// mensagem de recusa, ou null (substituído, ou nada escolhido).</summary>
    internal async Task<string?> SubstituirAnexoAsync(string id)
    {
        var shaEsperado = anexosDoModulo.FirstOrDefault(a => a.Id == id)?.Sha256;
        string? caminho = null;
        CancellationTokenSource? cts = null;
        await NaFilaAsync(() => TentarAsync(async () =>
        {
            if (!PodeAlterarLegislacao()) return;
            caminho = await Perguntas.Atual.AbrirArquivoAsync(".pdf");
            if (caminho is null || cancelarAnexo is not null) return;
            cts = cancelarAnexo = new CancellationTokenSource();
            ComecarProgressoLegislacao();
        }));
        if (cts is null || caminho is null) return null;
        try
        {
            var progresso = new Progress<ProgressoAnexo>(p => MostrarProgressoLegislacao("Substituindo pelo arquivo", p));
            var recusa = await legislacao.SubstituirAsync(id, caminho, cts.Token, progresso, shaEsperado);
            if (recusa is not null) MostrarAvisoLegislacao(InfoBarSeverity.Warning, "Substituir arquivo", recusa);
            else MostrarAvisoLegislacao(InfoBarSeverity.Success, "Substituir arquivo", $"O arquivo foi substituído por “{Path.GetFileName(caminho)}”.");
            return recusa;
        }
        catch (OperationCanceledException)
        {
            MostrarAvisoLegislacao(InfoBarSeverity.Informational, "Substituir arquivo", "Substituição cancelada: o arquivo anterior continua.");
            return null;
        }
        catch (Exception e)
        {
            var texto = Erro(e);
            MostrarAvisoLegislacao(InfoBarSeverity.Error, "Não foi possível substituir", texto);
            return texto;
        }
        finally
        {
            TerminarProgressoLegislacao(cts);
            await AtualizarListaLegislacaoAsync();
        }
    }

    /// <summary>Título de uma linha (ao sair da caixa ou com Enter): devolve a mensagem de recusa ("O título não pode ficar vazio.",
    /// "O título pode ter até 200 caracteres.") ou null.</summary>
    internal Task<string?> RenomearAnexoAsync(string id, string titulo) => NaFilaAsync(async () =>
    {
        string? recusa = null;
        try { await legislacao.RenomearAsync(id, titulo); }
        catch (Exception e)
        {
            recusa = MotivoLegislacao(e);
            MostrarAvisoLegislacao(InfoBarSeverity.Warning, "Título não alterado", recusa);
        }
        await AtualizarListaLegislacaoAsync();
        return recusa;
    });

    internal Task<bool> DefinirEsferaAnexoAsync(string id, Esfera e) => NaFilaAsync(async () =>
    {
        var aceita = false;
        try { await legislacao.DefinirEsferaAsync(id, e); aceita = true; }
        catch (Exception x) { MostrarAvisoLegislacao(InfoBarSeverity.Warning, "Esfera não alterada", MotivoLegislacao(x)); }
        await AtualizarListaLegislacaoAsync();
        return aceita;
    });

    /// <summary>O motivo de uma alteração recusada, em português: as mensagens do acervo já são (título vazio, só leitura); o resto passa
    /// por <see cref="Erro"/> (o detalhe vai para o registro).</summary>
    string MotivoLegislacao(Exception e) => e switch
    {
        ArgumentException or InvalidOperationException => e.Message,
        KeyNotFoundException => "Esta lei não está mais anexada.",
        _ => Erro(e),
    };

    bool PodeAlterarLegislacao()
    {
        if (!legislacao.Acervo.SomenteLeitura) return true;
        MostrarAvisoLegislacao(InfoBarSeverity.Warning, "Legislação só para leitura", MensagensAnexo.SomenteLeitura);
        return false;
    }

    void ComecarProgressoLegislacao()
    {
        var a = PaginaDeAjustes;
        a.AvisoLegislacao.IsOpen = false;
        a.TextoProgressoLegislacao.Text = "Preparando…";
        a.BarraProgressoLegislacao.IsIndeterminate = true;
        a.ProgressoLegislacao.Visibility = Visibility.Visible;
        a.BotaoAnexarLegislacao.IsEnabled = false;
        a.ConteudoAnexos.IsEnabled = false;
        var l = PaginaDeLegislacao;
        l.AvisoMensagem.IsOpen = false;
        l.TextoProgressoAnexo.Text = "Preparando…";
        l.BarraProgressoAnexo.IsIndeterminate = true;
        l.ProgressoAnexo.Visibility = Visibility.Visible;
    }

    /// <summary>"Anexando “LEI 1.382-2020.pdf” — página 12 de 81".</summary>
    void MostrarProgressoLegislacao(string acao, ProgressoAnexo p)
    {
        if (fechada) return;
        var texto = p.Total > 0 ? $"{acao} “{p.Nome}” — página {p.Pagina} de {p.Total}" : $"{acao} “{p.Nome}”…";
        foreach (var (rotulo, barra) in new[] { (PaginaDeAjustes.TextoProgressoLegislacao, PaginaDeAjustes.BarraProgressoLegislacao),
                                                (PaginaDeLegislacao.TextoProgressoAnexo, PaginaDeLegislacao.BarraProgressoAnexo) })
        {
            rotulo.Text = texto;
            barra.IsIndeterminate = p.Total <= 0;
            if (p.Total > 0) { barra.Maximum = p.Total; barra.Value = p.Pagina; }
        }
    }

    void TerminarProgressoLegislacao(CancellationTokenSource cts)
    {
        if (ReferenceEquals(cancelarAnexo, cts)) cancelarAnexo = null;
        cts.Dispose();
        if (fechada) return;
        PaginaDeAjustes.ProgressoLegislacao.Visibility = Visibility.Collapsed;
        PaginaDeLegislacao.ProgressoAnexo.Visibility = Visibility.Collapsed;
    }
}
