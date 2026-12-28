using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Pmvni.Correio;
using Pmvni.Correio.Composicao;
using System.Security.Cryptography;
using Windows.System;

namespace Pmvni.App.Correio.Composicao;

public sealed partial class PainelDeEscrita : UserControl
{
    readonly Compositor dono;
    readonly SessaoDeEscrita sessao;
    readonly EditorNativo editor;
    readonly IReadOnlyList<Identidade> identidades;
    readonly CancellationTokenSource vida = new();
    double alturaEmLinha = 184;
    PreferenciasDeEscrita preferencias;
    CancellationTokenSource? operacao;
    bool emLinha, preenchendo = true, corpoAlterado, encerrado, confirmando, formatacaoVisivel;
    string? corpoInicial;
    ElementTheme temaDoTexto;
    bool relevoPreparado;
    int dialogos, quantidadeExibida;
    internal bool Ocupado => operacao != null || confirmando || dialogos > 0 || sessao.Enviando;
    MensagemEmEdicao Edicao => sessao.Edicao;
    ServicosDeComposicao Servicos => dono.Servicos;

    internal PainelDeEscrita(Compositor dono, SessaoDeEscrita sessao, bool emLinha, PreferenciasDeEscrita preferencias)
    {
        this.dono = dono;
        this.sessao = sessao;
        this.emLinha = emLinha;
        this.preferencias = preferencias;
        InitializeComponent();
        // O WinUI pode adiar o estilo dos atalhos enquanto os campos estão recolhidos.
        // A primeira medição da janela já usa a altura e os cantos desses botões.
        MostrarCc.Height = MostrarCco.Height = MotorInterface.Altura;
        MostrarCc.CornerRadius = MostrarCco.CornerRadius = MotorInterface.Raio;
        PrepararMoldura();
        Loaded += (_, _) =>
        {
            // TransformToVisual registra as áreas clicáveis no primeiro layout.
            // A legenda integrada já deve estar na posição final nesse instante.
            if (!integrado) Movimento.Suspenso(Cabecalho);
            Movimento.Painel(Folha);
            Movimento.Painel(Envelope);
            Movimento.Painel(AreaCorpo);
            Movimento.Faixa(Barra);
        };
        foreach (var botao in new FrameworkElement[] { Enviar, Fechar, Expandir, Cartao, Citacao, Cancelar, MostrarCc, MostrarCco, Resumo, ConferirArquivos })
            Movimento.SetPressao(botao, true);
        editor = new(Corpo, Edicao);
        identidades = Enderecamento.Identidades(Edicao.Conta);
        IconeEnviar.Glyph = Glifos.Enviar;
        IconeFechar.Glyph = Glifos.Fechar;
        IconeExpandir.Glyph = Glifos.AbrirEmOutraJanela;
        Corpo.IsSpellCheckEnabled = preferencias.Ortografia;
        Enviar.Click += async (_, _) => await ExecutarAsync(() => EnviarMensagemAsync(agendar: false));
        Agendar.Click += async (_, _) => await ExecutarAsync(() => EnviarMensagemAsync(agendar: true));
        Cancelar.Click += (_, _) => operacao?.Cancel();
        MostrarCc.Click += (_, _) => ExibirCopia(Cc, RotuloCc, MostrarCc, true);
        MostrarCco.Click += (_, _) => ExibirCopia(Cco, RotuloCco, MostrarCco, true);
        Cc.LostFocus += (_, _) => { if (Cc.Text.Length == 0 && !Cc.IsSuggestionListOpen) ExibirCopia(Cc, RotuloCc, MostrarCc, false); };
        Cco.LostFocus += (_, _) => { if (Cco.Text.Length == 0 && !Cco.IsSuggestionListOpen) ExibirCopia(Cco, RotuloCco, MostrarCco, false); };
        Aviso.Closed += (_, _) => Dimensionar();
        Resumo.Click += async (_, _) =>
        {
            if (emLinha && alturaEmLinha < 208)
            {
                await ExecutarAsync(() => dono.ExpandirAsync(sessao));
                return;
            }
            if (emLinha && alturaEmLinha < 280) formatacaoVisivel = false;
            Movimento.JanelaFlutuante(Campos, Campos.Visibility != Visibility.Visible);
            Dimensionar();
        };
        Expandir.Click += async (_, _) => await ExecutarAsync(() => dono.ExpandirAsync(sessao));
        Fechar.Click += async (_, _) => await dono.FecharAsync(sessao);
        Cartao.Click += async (_, _) => await ExecutarAsync(EscolherCartaoAsync);
        Citacao.Click += async (_, _) => await ExecutarAsync(ExibirCitacaoAsync);
        ConferirArquivos.Click += async (_, _) => await ExecutarAsync(ConferirAnexosAsync);
        De.SelectionChanged += async (_, _) =>
        {
            ToolTipService.SetToolTip(De, De.SelectedItem);
            if (preenchendo || De.SelectedIndex < 0 ||
                (!Edicao.RevisarIdentidade && identidades[De.SelectedIndex] == Edicao.Identidade)) return;
            var remetente = identidades[De.SelectedIndex];
            if (Ocupado)
            {
                De.SelectedIndex = Edicao.RevisarIdentidade ? -1 : identidades.ToList().IndexOf(Edicao.Identidade);
                return;
            }
            var ct = IniciarOperacao("Conferindo assinatura…");
            try
            {
                await Edicao.SelecionarRemetenteAsync(Servicos.Cofre, remetente,
                    Servicos.Vinculo?.Invoke(Edicao.Conta.Id, remetente.Endereco), ct);
                Edicao.AplicarSeguranca(Servicos.SegurancaIdentidade?.Invoke(Edicao.Conta.Id, Edicao.Identidade.Endereco));
                Alterar();
                if (Edicao.AvisoAssinatura != null) Avisar(Edicao.AvisoAssinatura);
            }
            catch (Exception erro)
            {
                De.SelectedIndex = Edicao.RevisarIdentidade ? -1 : identidades.ToList().IndexOf(Edicao.Identidade);
                if (erro is not OperationCanceledException)
                    Avisar(erro is InvalidDataException or AvisoComposicao ? erro.Message : "Não foi possível conferir a assinatura da identidade.");
            }
            finally { FinalizarOperacao(); }
        };
        Destinatario(Para, valor => Edicao.Para = valor);
        Destinatario(Cc, valor => Edicao.Cc = valor);
        Destinatario(Cco, valor => Edicao.Cco = valor);
        var refletirAssunto = DicaDeCampo(Assunto);
        Assunto.Loaded += (_, _) => refletirAssunto(Assunto.Text);
        Assunto.TextChanged += (_, _) =>
        {
            refletirAssunto(Assunto.Text);
            if (preenchendo || Edicao.Assunto == Assunto.Text) return;
            Edicao.Assunto = Assunto.Text;
            Alterar();
        };
        Corpo.TextChanged += (_, _) =>
        {
            if (preenchendo || encerrado) return;
            // O RichEdit pode sinalizar a troca de cores antes de ActualThemeChanged.
            // Só compare o corpo rico nessa transição, sem serializá-lo a cada tecla.
            bool mudouTema = temaDoTexto != ActualTheme;
            temaDoTexto = ActualTheme;
            // TextChanged também pode ser entregue depois de carregar o XAML. Abrir uma
            // conversa ou expandir sua resposta não deve criar um rascunho por si só.
            if (corpoInicial != null)
            {
                Corpo.Document.GetText(TextGetOptions.None, out var atual);
                if (atual == corpoInicial && !Corpo.Document.CanUndo()) return;
                corpoInicial = null;
            }
            if (mudouTema && !corpoAlterado)
            {
                try { if (editor.Capturar() == Edicao.Corpo) return; }
                catch (Exception erro) when (erro is AvisoComposicao or System.Runtime.InteropServices.COMException)
                {
                    // Na dúvida, preserve a revisão para a rotina de gravação conferir o documento.
                }
            }
            // O RichEdit altera fonte e cor já escolhidas quando seu tema muda.
            // Mantenha a folha em edição estável sem interferir no tema da janela.
            if (!Edicao.Simples && Corpo.RequestedTheme == ElementTheme.Default)
                Corpo.RequestedTheme = Corpo.ActualTheme;
            corpoAlterado = true;
            Alterar();
        };
        Corpo.SelectionChanged += (_, _) => EstadoDaFormatacao();
        Corpo.Paste += AoColar;
        Raiz.DragOver += AoArrastar;
        Raiz.Drop += AoSoltar;
        SizeChanged += (_, _) => Dimensionar();
        Anexos.SizeChanged += (_, _) =>
        {
            if (Anexos.ItemsPanelRoot is ItemsWrapGrid grade && Anexos.ActualWidth > 0)
            {
                // Preserve o espaço da barra de rolagem e distribua a sobra entre cartões.
                double largura = Math.Max(100, Anexos.ActualWidth - 10);
                grade.ItemWidth = Math.Floor(largura / Math.Max(1, (int)(largura / 224)));
            }
        };
        Loaded += (_, _) => { Dimensionar(); if (!emLinha) Focar(); };
        sessao.Mudou += AtualizarRodape;
        sessao.Capturar += Capturar;
        MontarComandos();
        Acelerador(VirtualKey.S, SalvarAsync);
        Acelerador(VirtualKey.K, LinkAsync, VirtualKeyModifiers.Control | VirtualKeyModifiers.Shift);
        Acelerador(VirtualKey.O, () => EscolherArquivosAsync(false));
        Acelerador(VirtualKey.V, ColarArquivosAsync, VirtualKeyModifiers.Control | VirtualKeyModifiers.Shift);
        // Enter e Ctrl+Enter nunca são vinculados ao envio.
    }

    void Acelerador(VirtualKey tecla, Func<Task> acao, VirtualKeyModifiers modificadores = VirtualKeyModifiers.Control)
    {
        // A resposta em linha compartilha a janela com a pesquisa e a conversa.
        // Seus atalhos só valem enquanto o foco está dentro do compositor.
        var acelerador = new KeyboardAccelerator { Key = tecla, Modifiers = modificadores, ScopeOwner = this };
        acelerador.Invoked += async (_, args) =>
        {
            args.Handled = true;
            if (Ocupado || encerrado || sessao.Bloqueada) return;
            await ExecutarAsync(acao);
        };
        KeyboardAccelerators.Add(acelerador);
    }

    // O WinUI mantém a mesma dica durante a digitação e as trocas de foco.
    Action<string> DicaDeCampo(FrameworkElement campo)
    {
        var nome = AutomationProperties.GetName(campo);
        var dica = new TextBlock { MaxWidth = 320, MaxLines = 6, TextWrapping = TextWrapping.Wrap, TextTrimming = TextTrimming.CharacterEllipsis,
            Text = nome };
        ToolTipService.SetToolTip(campo, dica);
        return texto =>
        {
            if (!encerrado) dica.Text = string.IsNullOrWhiteSpace(texto) ? nome : texto;
        };
    }

    void Destinatario(AutoSuggestBox caixa, Action<string> definir)
    {
        var refletirEndereco = DicaDeCampo(caixa);
        caixa.Loaded += (_, _) => refletirEndereco(caixa.Text);
        caixa.TextChanged += (origem, args) =>
        {
            refletirEndereco(origem.Text);
            if (preenchendo || encerrado || args.Reason != AutoSuggestionBoxTextChangeReason.UserInput) return;
            definir(origem.Text);
            Alterar();
            origem.ItemsSource = Enderecamento.Sugerir(Servicos.Contatos(Edicao.Conta.Id), origem.Text).ToArray();
        };
        caixa.SuggestionChosen += (origem, args) =>
        {
            if (args.SelectedItem is not SugestaoDeContato contato) return;
            try
            {
                origem.Text = Enderecamento.Completar(origem.Text, contato);
                origem.IsSuggestionListOpen = false;
                definir(origem.Text);
                Alterar();
            }
            catch (AvisoComposicao aviso) { Avisar(aviso.Message); }
        };
    }

    internal async Task PreencherAsync(CancellationToken ct, ElementTheme tema = ElementTheme.Default)
    {
        preenchendo = true;
        // Preserve o endereço que distingue contas com o mesmo nome, mesmo em janela estreita.
        De.ItemsSource = identidades.Select(i => string.IsNullOrWhiteSpace(i.Nome) || i.Nome == i.Endereco
            ? i.Endereco : $"{i.Endereco} · {i.Nome}").ToArray();
        De.SelectedIndex = Edicao.RevisarIdentidade ? -1 : identidades.ToList().IndexOf(Edicao.Identidade);
        De.PlaceholderText = "Escolha a identidade remetente";
        Para.Text = Edicao.Para;
        Cc.Text = Edicao.Cc;
        Cco.Text = Edicao.Cco;
        Assunto.Text = Edicao.Assunto;
        ExibirCopia(Cc, RotuloCc, MostrarCc, Cc.Text.Length > 0);
        ExibirCopia(Cco, RotuloCco, MostrarCco, Cco.Text.Length > 0);
        Campos.Visibility = Visivel(!emLinha);
        formatacaoVisivel = !emLinha && !Edicao.Simples;
        if (!string.IsNullOrEmpty(Edicao.Corpo.Html))
        {
            // A primeira medida aplica a fonte e a cor do WinUI. Faça isso com
            // o documento vazio, antes de importar os intervalos e as imagens.
            Corpo.RequestedTheme = tema == ElementTheme.Default ? ActualTheme : tema;
            Corpo.Measure(new Windows.Foundation.Size(double.PositiveInfinity, double.PositiveInfinity));
        }
        await editor.PreencherAsync(ct);
        Corpo.Document.GetText(TextGetOptions.None, out corpoInicial);
        temaDoTexto = ActualTheme;
        corpoAlterado = false;
        preenchendo = false;
        EstadoDaFormatacao();
        AtualizarAnexos();
        AtualizarRodape();
        Dimensionar();
        if (Edicao.RevisarIdentidade) Avisar("Confira o remetente original. Escolha uma identidade da conta atual.");
        else if (Edicao.AvisoAssinatura != null) Avisar(Edicao.AvisoAssinatura);
        else if (Edicao.ExigeOpenPgp) Avisar("Confirme a chave pessoal OpenPGP em Identidades para salvar no servidor ou enviar.");
    }

    internal void Focar()
    {
        if (encerrado) return;
        if (De.SelectedIndex < 0) De.Focus(FocusState.Programmatic);
        else if (Para.Text.Length == 0 && !emLinha) Para.Focus(FocusState.Programmatic);
        else Corpo.Focus(FocusState.Programmatic);
    }

    void ExibirCopia(AutoSuggestBox campo, TextBlock rotulo, Button mostrar, bool abrir)
    {
        if (encerrado || !abrir && campo.Text.Length > 0) return;
        rotulo.Visibility = campo.Visibility = Visivel(abrir);
        mostrar.Visibility = Visivel(!abrir);
        AtalhosCopia.Visibility = Visivel(MostrarCc.Visibility == Visibility.Visible || MostrarCco.Visibility == Visibility.Visible);
        if (abrir && !preenchendo)
        {
            Movimento.Suspenso(campo);
            campo.Focus(FocusState.Programmatic);
        }
        Dimensionar();
    }

    void PrepararMoldura()
    {
        // O seletor é o mesmo ao abrir uma resposta em janela. A conta e a
        // identidade escolhidas continuam no próprio ComboBox.
        var posicao = emLinha ? PosicaoEmLinha : PosicaoRemetente;
        // Antes de Loaded, Parent ainda pode ser nulo. As coleções XAML já existem.
        if (!posicao.Children.Contains(Remetente))
        {
            var atual = emLinha ? PosicaoRemetente : PosicaoEmLinha;
            atual.Children.Remove(Remetente);
            posicao.Children.Add(Remetente);
        }
        if (!emLinha)
        {
            // A legenda alta mede 48 DIP. O diâmetro de 28 deixa 10 DIP
            // acima e abaixo da conta sem afastar os comandos do eixo nativo.
            Remetente.CornerRadius = MotorInterface.RaioRotulo;
            Remetente.Height = 2 * Remetente.CornerRadius.TopLeft;
            De.MinHeight = 0;
            De.CornerRadius = MotorInterface.RaioSelo;
            De.Height = 2 * De.CornerRadius.TopLeft;
            De.Padding = new Thickness(8, 1, 8, 1);
        }
        Cabecalho.Visibility = Visivel(!emLinha);
        Grid.SetRowSpan(Folha, emLinha ? 2 : 5);
        MaterialDeEscrita(false, new Windows.UI.ViewManagement.AccessibilitySettings().HighContrast);
    }

    internal void MaterialDeEscrita(bool acrilico, bool altoContraste)
    {
        if (encerrado) return;
        Fundo.Opacity = MaterialFlutuante.OpacidadeFundo(acrilico, altoContraste);
        bool sombras = !emLinha && !altoContraste;
        if (sombras == (Folha.Shadow != null)) return;
        // Em versões que usam projeção, o receptor precisa ser irmão do alvo ou
        // de um dos seus ancestrais. Compartilhe as duas sombras entre os campos.
        ThemeShadow? plano = null, campos = null;
        if (sombras)
        {
            if (!relevoPreparado)
            {
                MaterialFlutuante.Relevo(Remetente, De);
                MaterialFlutuante.Relevo(Para, Para);
                MaterialFlutuante.Relevo(Cc, Cc);
                MaterialFlutuante.Relevo(Cco, Cco);
                MaterialFlutuante.Relevo(Assunto, Assunto);
                MaterialFlutuante.Relevo(Corpo, Corpo);
                relevoPreparado = true;
            }
            plano = new ThemeShadow();
            plano.Receivers.Add(Fundo);
            campos = new ThemeShadow();
            campos.Receivers.Add(Folha);
        }
        MaterialFlutuante.Elevar(Remetente, plano);
        MaterialFlutuante.Elevar(Folha, plano, MaterialFlutuante.ElevacaoFolha);
        MaterialFlutuante.Elevar(Para, campos);
        MaterialFlutuante.Elevar(Cc, campos);
        MaterialFlutuante.Elevar(Cco, campos);
        MaterialFlutuante.Elevar(Assunto, campos);
        MaterialFlutuante.Elevar(Corpo, campos);
        MaterialFlutuante.Elevar(Enviar, campos, MaterialFlutuante.ElevacaoAcao);
    }

    internal void ModoJanela()
    {
        if (emLinha)
        {
            emLinha = false;
            formatacaoVisivel = !Edicao.Simples;
        }
        PrepararMoldura();
        Campos.Visibility = Visibility.Visible;
        AtualizarDestinoAssunto();
        Height = double.NaN;
        Dimensionar();
    }

    // Enviar, folha e moldura terminam no mesmo centro. O recuo varia
    // com a largura e a margem externa é a mesma nas três faces livres.
    internal double RaioDaBase => GeometriaDoMotor.RaioExterno(
        Folha.CornerRadius.BottomRight, Folha.Margin.Right, 0);

    internal void LimitarAltura(double altura)
    {
        alturaEmLinha = altura;
        Dimensionar();
    }

    static void AjustarAcao(Control botao, TextBlock rotulo, bool compacto)
    {
        var visibilidade = Visivel(!compacto);
        if (rotulo.Visibility == visibilidade) return;
        rotulo.Visibility = visibilidade;
        if (compacto)
        {
            botao.Width = MotorInterface.Altura;
            botao.Padding = MotorInterface.SemRecuo;
        }
        else
        {
            botao.ClearValue(FrameworkElement.WidthProperty);
            botao.ClearValue(Control.PaddingProperty);
        }
    }

    void Dimensionar()
    {
        if (encerrado || Raiz == null) return;
        double largura = ActualWidth > 0 ? ActualWidth : 740;
        bool estreita = largura < 580;
        double margem = emLinha ? 4 : MaterialFlutuante.MargemTitulo;
        double topoFolha = emLinha ? 4 : integrado ? 0 : margem;
        int recuo = emLinha ? 4 : estreita ? 9 : 14;
        var larguraTitulo = largura - reservaTitulo.Esquerda - reservaTitulo.Direita;
        // As três ações mantêm o mesmo passo dos três botões de legenda do
        // sistema. Ambos os grupos ficam centralizados na altura real do título.
        var intervalo = Math.Max(0, reservaTitulo.Direita / 3 - MotorInterface.Altura);
        AcoesRascunho.Spacing = integrado ? intervalo : 4;
        Cabecalho.Padding = new Thickness(margem + reservaTitulo.Esquerda, integrado ? 0 : margem,
            integrado ? reservaTitulo.Direita + intervalo / 2 : margem + 4, 0);
        Cabecalho.ColumnSpacing = integrado ? 44 : 8;
        bool contaCurta = integrado && larguraTitulo < 245;
        IconeDe.Visibility = RotuloDe.Visibility = DivisorDe.Visibility = Visivel(!contaCurta);
        LinhaIdentidade.ColumnSpacing = contaCurta ? 0 : 6;
        // De fica dentro da borda do remetente. Desconte o traço ao calcular a folga.
        double folga = GeometriaDoMotor.Recuo(Remetente.CornerRadius.TopRight, De.CornerRadius.TopRight, Remetente.BorderThickness.Right);
        Remetente.Padding = new Thickness(contaCurta ? folga : 12, folga, folga, folga);
        // A superfície engloba também o aviso e o rodapé. Só o último item
        // visível reserva a folga inferior, inclusive durante o envio.
        var fim = margem + recuo;
        bool rodapeAberto = Rodape.Visibility == Visibility.Visible;
        bool avisoVisivel = Aviso.IsOpen && Aviso.Visibility == Visibility.Visible;
        Barra.Margin = emLinha ? new Thickness(margem, 8, margem, margem) :
            new Thickness(fim, 6, fim, rodapeAberto || avisoVisivel ? 6 : fim);
        PreviaCartao.Visibility = Visivel(!emLinha && ActualHeight >= 576 && PreviaCartao.Text.Length != 0);
        LegendaCartao.Visibility = Visivel(PreviaCartao.Visibility != Visibility.Visible);
        Resumo.MinHeight = 2 * MotorInterface.RaioRotulo.TopLeft;
        Resumo.Height = double.NaN;
        Corpo.MinHeight = 0;
        Corpo.Padding = emLinha ? new Thickness(8, 6, 8, 6) : new Thickness(12, 10, 12, 10);
        Corpo.Margin = emLinha ? default : new Thickness(0, 4, 0, 4);
        // Os centros de Cco e Enviar acompanham os cantos direitos da folha.
        // O recuo interno do ScrollViewer evita cortar a sombra dos campos.
        Folha.Margin = new Thickness(margem, topoFolha, margem, emLinha ? 0 : margem);
        GradeCampos.Padding = emLinha ? default : new Thickness(6, 0, 6, 0);
        double lateral = margem + recuo - GradeCampos.Padding.Right;
        Envelope.Margin = emLinha ? new Thickness(lateral, topoFolha + recuo, lateral, 0) :
            new Thickness(lateral, topoFolha + recuo - 4, lateral, 0);
        // Reserve pelo menos 136 DIPs para digitar o endereço. A linha extra
        // recolhe sozinha quando ambos os campos de cópia estão abertos.
        double larguraCampos = largura - 2 * (Envelope.Margin.Left + GradeCampos.Padding.Left);
        double atalhos = MostrarCc.Width + MostrarCco.Width + AtalhosCopia.Spacing + AtalhosCopia.Margin.Left;
        bool copiasAbaixo = larguraCampos - GradeCampos.ColumnDefinitions[0].Width.Value - atalhos < 136;
        Grid.SetColumnSpan(Para, copiasAbaixo ? 2 : 1);
        Grid.SetRow(AtalhosCopia, copiasAbaixo ? 2 : 1);
        Grid.SetColumn(AtalhosCopia, copiasAbaixo ? 0 : 2);
        Grid.SetColumnSpan(AtalhosCopia, copiasAbaixo ? 3 : 1);
        AreaCorpo.Margin = new Thickness(fim, 0, fim, emLinha ? recuo : 0);
        Expandir.Visibility = Fechar.Visibility = Resumo.Visibility = Visivel(emLinha);
        // A resposta em linha já mostra a contagem no resumo de destinatários.
        ConferirArquivos.Visibility = Visivel(!emLinha && Anexos.Items.Count > 1);
        Situacao.MaxLines = emLinha ? 1 : 0;
        Situacao.TextTrimming = emLinha ? TextTrimming.CharacterEllipsis : TextTrimming.None;
        Grid.SetRow(Aviso, emLinha ? 1 : 4);
        Grid.SetRowSpan(Aviso, emLinha ? 2 : 1);
        Aviso.VerticalAlignment = VerticalAlignment.Top;
        Aviso.Margin = !avisoVisivel ? default : emLinha ? new Thickness(8, 2, 8, 2) :
            new Thickness(fim, 2, fim, rodapeAberto ? 6 : fim);
        if (emLinha)
        {
            bool abrirJanela = alturaEmLinha < 208;
            if (abrirJanela) Campos.Visibility = Visibility.Collapsed;
            bool exibindo = Campos.Visibility == Visibility.Visible;
            Movimento.TrocarGlifo(IconeResumo, abrirJanela ? Glifos.AbrirEmOutraJanela :
                exibindo ? Glifos.Proximo : Glifos.ExpandirLinha);
            AutomationProperties.SetHelpText(Resumo, abrirJanela ? "Abrir a resposta em outra janela" :
                exibindo ? "Recolher destinatários" : "Expandir destinatários");
        }
        if (emLinha && alturaEmLinha < 194) formatacaoVisivel = false;
        if (formatacaoVisivel && !Edicao.Simples)
        {
            // A resposta curta e o modo texto não criam combos, menus e botões da faixa rica.
            if (ferramentas.Count == 0) MontarFormatacao();
            DimensionarFormato(largura - 2 * (margem + recuo));
            if (Formatacao.Visibility != Visibility.Visible) EstadoDaFormatacao();
        }
        // Mesmo em largura reduzida, as ações recolhidas continuam no menu.
        bool icones = emLinha || largura < 688;
        bool envioCurto = largura < (emLinha ? 445 : 410);
        bool cabecalhoCurto = larguraTitulo < 448;
        AjustarAcao(Enviar, RotuloEnviar, envioCurto);
        AjustarAcao(BotaoFormato, NomeFormato, icones);
        AjustarAcao(SelecionarAssinatura, NomeAssinatura, icones);
        AjustarAcao(InserirResposta, NomeResposta, icones);
        AjustarEnvio.Visibility = DescartarEdicao.Visibility = Visivel(!cabecalhoCurto);
        SalvarEdicao.Visibility = Visivel(larguraTitulo >= 335);
        AcoesDaMensagem.Spacing = emLinha || estreita ? 2 : 7;
        InserirResposta.Visibility = Visivel(largura >= (emLinha ? 370 : 334));
        SelecionarAssinatura.Visibility = Visivel(largura >= (emLinha ? 335 : 302));
        AnexarArquivos.Visibility = Visivel(largura >= (emLinha ? 295 : 260));
        Movimento.JanelaFlutuante(Formatacao, formatacaoVisivel && !Edicao.Simples);
        BotaoFormato.IsChecked = Formatacao.Visibility == Visibility.Visible;
        BotaoFormato.IsEnabled = !Edicao.Simples;
        if (emLinha)
        {
            // O rodapé da conversa informa o limite real em DIPs. Reserve primeiro a barra
            // Enviar e o estado da gravação. O restante fica com o histórico e o texto.
            var estado = Rodape.Visibility != Visibility.Visible ? 0 : Cancelar.Visibility == Visibility.Visible ? 43 : 24;
            var formato = Formatacao.Visibility == Visibility.Visible
                ? MotorInterface.Altura + Formatacao.Padding.Top + Formatacao.Padding.Bottom : 0;
            Campos.MaxHeight = Math.Clamp(alturaEmLinha - estado - formato - 145, 36, 108);
            var campos = Campos.Visibility == Visibility.Visible ? Campos.MaxHeight : 0;
            var anexos = Anexos.Items.Count > 0 && alturaEmLinha - estado - formato - campos >= 184 ? 42 : 0;
            Anexos.MaxHeight = 42;
            Movimento.JanelaFlutuante(Anexos, anexos > 0);
            var disponivel = alturaEmLinha - estado - campos - formato - anexos;
            // Na altura inicial de 184 DIPs, os 24 DIPs do estado ainda deixam
            // espaço para a assinatura e o histórico abaixo do texto.
            FinalDoTexto.Visibility = Visivel(disponivel >= 160);
            if (disponivel < 144)
            {
                Resumo.MinHeight = 0;
                Resumo.Height = 23;
                Barra.Margin = new Thickness(margem, 2, margem, rodapeAberto ? 0 : margem);
                Corpo.Padding = new Thickness(8, 1, 8, 1);
            }
            if (disponivel < 130 && Cancelar.Visibility == Visibility.Visible)
                Resumo.Visibility = Visibility.Collapsed;
            Height = Math.Min(alturaEmLinha, 172 + campos + formato + anexos + estado);
            Aviso.MaxHeight = Math.Max(72, Height - estado - 56);
            Rodape.Padding = new Thickness(12, 2, 12, 2);
        }
        else
        {
            FinalDoTexto.Visibility = Visibility.Visible;
            Aviso.MaxHeight = double.PositiveInfinity;
            Anexos.Visibility = Visivel(Anexos.Items.Count > 0);
            Rodape.Padding = new Thickness(fim, 0, fim, fim);
            Campos.MaxHeight = Math.Clamp(ActualHeight * .42, 86, 224);
            Anexos.MaxHeight = ActualHeight > 520 ? 80 : 40;
        }
        // Folha e Fundo são irmãos dos controles, então as margens já incluem a borda.
        // Em linha, Enviar fica sob a folha, diretamente sobre o fundo.
        double envio = Math.Min(Enviar.CornerRadius.BottomRight, MotorInterface.Altura / 2);
        double limiteResumo = (double.IsNaN(Resumo.Height) ? Resumo.MinHeight : Resumo.Height) / 2;
        Resumo.CornerRadius = FormasDoMotor.Botao(new CornerRadius(limiteResumo));
        double topo = emLinha && Resumo.Visibility == Visibility.Visible
            ? Math.Min(Resumo.CornerRadius.TopRight, limiteResumo) : MostrarCco.CornerRadius.TopRight;
        double raioTopo = GeometriaDoMotor.RaioExterno(topo, recuo, 0);
        double raioBase = GeometriaDoMotor.RaioExterno(emLinha ? Corpo.CornerRadius.BottomRight : envio, recuo, 0);
        Folha.CornerRadius = new CornerRadius(raioTopo, raioTopo, raioBase, raioBase);
        double topoFundo = GeometriaDoMotor.RaioExterno(raioTopo, topoFolha, 0);
        double baseFundo = GeometriaDoMotor.RaioExterno(envio, Barra.Margin.Right, 0);
        Fundo.CornerRadius = emLinha ? new CornerRadius(topoFundo, topoFundo, baseFundo, baseFundo) : MotorInterface.RaioReto;
    }

    internal void Desconectar()
    {
        if (encerrado) return;
        encerrado = true;
        sessao.Capturar -= Capturar;
        sessao.Mudou -= AtualizarRodape;
        vida.Cancel();
        vida.Dispose();
        foreach (var cartao in Anexos.Items.OfType<Border>()) LiberarCartao(cartao);
        Anexos.Items.Clear();
        // Depois que o SMTP aceita, o envio põe o RichEdit em leitura. O TOM só
        // permite limpar o texto e liberar as imagens após sair desse modo.
        Corpo.IsReadOnly = false;
        Corpo.Document.SetText(TextSetOptions.None, "");
        Corpo.Document.ClearUndoRedoHistory();
    }

    void Alterar()
    {
        if (preenchendo || encerrado) return;
        sessao.Alterar();
        AtualizarResumo();
    }

    void Capturar()
    {
        if (!corpoAlterado) return;
        Edicao.Corpo = editor.Capturar();
        corpoAlterado = false;
    }

    void AtualizarResumo()
    {
        string copias = (Edicao.Cc.Length > 0 ? " · Cc " + Edicao.Cc : "") + (Edicao.Cco.Length > 0 ? " · Cco " + Edicao.Cco : "");
        RotuloResumo.Text = $"De {Edicao.Identidade.Endereco}   →   {Edicao.Para}{copias}";
        if (Edicao.TemAnexo) RotuloResumo.Text = $"Anexos · {Anexos.Items.Count}    " + RotuloResumo.Text;
        if (Anexos.Items.Count > 1 && quantidadeExibida != Anexos.Items.Count)
        {
            quantidadeExibida = Anexos.Items.Count;
            TotalAnexos.Text = quantidadeExibida.ToString();
            string titulo = $"Conferir os {TotalAnexos.Text} anexos";
            ToolTipService.SetToolTip(ConferirArquivos, titulo);
            AutomationProperties.SetName(ConferirArquivos, titulo);
        }
        ToolTipService.SetToolTip(Resumo, RotuloResumo.Text);
        AutomationProperties.SetName(Resumo, "Conferir destinatários. " + RotuloResumo.Text);
    }

    void AtualizarRodape()
    {
        if (encerrado) return;
        AtualizarResumo();
        Cartao.Visibility = Visivel(Edicao.Assinatura != null);
        LegendaCartao.Text = Edicao.Assinatura == null ? "" : "Assinatura · " + Edicao.Assinatura.Nome;
        PreviaCartao.Text = Edicao.Assinatura?.Texto.Trim() ?? "";
        AutomationProperties.SetName(Cartao, "Conferir assinatura. " + PreviaCartao.Text);
        ToolTipService.SetToolTip(Cartao, Edicao.Assinatura?.Texto ?? "");
        Citacao.Visibility = Visivel(Edicao.Citacao != null);
        if (operacao == null)
        {
            var avisos = new List<string>();
            if (Edicao.Simples) avisos.Add("Texto simples");
            if (Edicao.Assinar) avisos.Add("Assinatura digital " + Edicao.Protocolo);
            if (Edicao.Criptografar) avisos.Add("Criptografia " + Edicao.Protocolo);
            if (sessao.Situacao.Length > 0) avisos.Add(sessao.Situacao);
            Situacao.Text = string.Join("  ·  ", avisos);
            Rodape.Visibility = Visivel(Situacao.Text.Length > 0);
        }
        Dimensionar();
    }

    void Avisar(string mensagem, InfoBarSeverity tipo = InfoBarSeverity.Warning)
    {
        if (encerrado) return;
        Aviso.Severity = tipo;
        Aviso.Message = mensagem;
        Aviso.AbrirAviso();
        Dimensionar();
    }

    async Task ExecutarAsync(Func<Task> acao)
    {
        if (encerrado) return;
        try { await acao(); }
        catch (OperationCanceledException) { Avisar("Operação cancelada.", InfoBarSeverity.Informational); }
        catch (AvisoComposicao erro) { Avisar(erro.Message); }
        catch (CryptographicException) { Avisar("O Windows não confirmou o certificado ou a chave. A mensagem não foi enviada."); }
        catch (Exception) { Avisar("Não foi possível concluir a operação. Confira a conexão, a conta e os arquivos selecionados."); }
    }

    async Task<ContentDialogResult> PerguntarAsync(string titulo, object conteudo, string confirmar,
        string voltar = "Cancelar", string? segundo = null, Action<ContentDialog>? configurar = null)
    {
        if (encerrado || XamlRoot == null || dialogos > 0) return ContentDialogResult.None;
        dialogos++;
        try
        {
            // Limitar somente o corpo. O rodapé continua acessível com DPI alto e ao redimensionar.
            if (conteudo is StackPanel or TextBlock or string)
                conteudo = new ScrollViewer { Content = conteudo is string texto ? Texto(texto) : conteudo };
            if (conteudo is ScrollViewer rolagem)
            {
                rolagem.Style = VisualDialogos.Estilo("PmvniRolagemFlutuante");
                rolagem.Padding = MotorInterface.RecuoRolagemPainel;
                rolagem.MaxHeight = Math.Min(rolagem.MaxHeight, Math.Clamp(XamlRoot.Size.Height - 220, 120, 570));
            }
            var pergunta = new ContentDialog
            {
                Title = titulo,
                Content = conteudo,
                XamlRoot = XamlRoot, RequestedTheme = ActualTheme,
                PrimaryButtonText = confirmar,
                CloseButtonText = voltar,
                SecondaryButtonText = segundo ?? "",
                DefaultButton = ContentDialogButton.Close
            };
            VisualDialogos.Preparar(pergunta, titulo switch
            {
                "Descartar este rascunho?" or "Excluir esta resposta?" => Glifos.Avisos,
                "Agendar envio" => Glifos.Ano,
                "Opções de escrita" => Glifos.Engrenagem,
                "Inserir tabela" => Glifos.Tabela,
                "Inserir link" => Glifos.Vinculo,
                "Anexos da mensagem" => Glifos.Anexar,
                "Assinatura visual" => Glifos.Conta,
                "Respostas prontas" or "Gerenciar respostas" => Glifos.Comentario,
                "Salvar o rascunho?" => Glifos.Salvar,
                "Revisar mensagem" => Glifos.Conferir,
                _ => Glifos.Despacho
            });
            configurar?.Invoke(pergunta);
            return await pergunta.ShowAsync();
        }
        finally { dialogos--; }
    }

    static Visibility Visivel(bool visivel) => visivel ? Visibility.Visible : Visibility.Collapsed;
    static FontIcon Icone(string glifo) => new() { Glyph = glifo, Style = (Style)Application.Current.Resources["PmvniIconeAcao"] };
    static TextBlock Texto(string texto) => new() { Text = texto, TextWrapping = TextWrapping.Wrap,
        TextAlignment = TextAlignment.Left, TextTrimming = TextTrimming.None };
}
