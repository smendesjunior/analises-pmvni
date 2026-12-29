using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Pmvni.Correio;
using System.Globalization;
using Windows.Foundation;
using Windows.UI;
using Windows.UI.ViewManagement;

namespace Pmvni.App;

/// <summary>Faixa intrínseca de metadados do cartão. Um selo sempre quebra como uma unidade.</summary>
public sealed class EstiloEmailFaixa : Panel
{
    internal double Espaco { get; init; } = 4;

    protected override Size MeasureOverride(Size availableSize) => Dispor(availableSize.Width, false);
    protected override Size ArrangeOverride(Size finalSize)
    {
        Dispor(finalSize.Width, true);
        return finalSize;
    }

    Size Dispor(double largura, bool posicionar)
    {
        int inicio = 0;
        double x = 0, y = 0, linha = 0, maior = 0;
        void OrganizarAte(int fim)
        {
            if (!posicionar) return;
            double esquerda = 0;
            for (int i = inicio; i < fim; i++)
            {
                var filho = Children[i];
                if (filho.Visibility == Visibility.Collapsed) continue;
                var tamanho = filho.DesiredSize;
                filho.Arrange(new Rect(esquerda, y + (linha - tamanho.Height) / 2, tamanho.Width, tamanho.Height));
                esquerda += tamanho.Width + Espaco;
            }
        }
        for (int i = 0; i < Children.Count; i++)
        {
            var filho = Children[i];
            if (filho.Visibility == Visibility.Collapsed) continue;
            if (!posicionar) filho.Measure(new Size(largura, double.PositiveInfinity));
            var tamanho = filho.DesiredSize;
            // Size devolve a largura medida em precisão simples. Na organização,
            // a mesma soma em double não deve abrir uma linha extra por arredondamento.
            if (x > 0 && (float)(x + tamanho.Width) > largura)
            {
                OrganizarAte(i);
                inicio = i;
                x = 0;
                y += linha + 3;
                linha = 0;
            }
            linha = Math.Max(linha, tamanho.Height);
            maior = Math.Max(maior, x + tamanho.Width);
            x += tamanho.Width + Espaco;
        }
        OrganizarAte(Children.Count);
        return new Size(maior, y + linha);
    }
}

/// <summary>Um mesmo contato recebe as mesmas iniciais e matiz na lista e no histórico.
/// A apresentação acompanha a reciclagem da linha e mudanças de tema sem guardar imagens.</summary>
public static class EstiloEmailAvatar
{
    public static readonly DependencyProperty NomeProperty = DependencyProperty.RegisterAttached(
        "Nome", typeof(string), typeof(EstiloEmailAvatar), new PropertyMetadata(null, AlterouNome));
    public static string GetNome(DependencyObject alvo) => (string?)alvo.GetValue(NomeProperty) ?? "";
    public static void SetNome(DependencyObject alvo, string nome) => alvo.SetValue(NomeProperty, nome);

    static void AlterouNome(DependencyObject alvo, DependencyPropertyChangedEventArgs args)
    {
        if (alvo is not TextBlock sigla) return;
        sigla.Text = LinhaMensagemEmail.Sigla(GetNome(sigla));
        sigla.Loaded -= Atualizar;
        sigla.Loaded += Atualizar;
        sigla.ActualThemeChanged -= Atualizar;
        sigla.ActualThemeChanged += Atualizar;
        // A reciclagem pode trocar o contato antes de Loaded e conservar a moldura anterior.
        if (sigla.Parent != null) Atualizar(sigla, null);
    }

    static void Atualizar(object sender, object? args)
    {
        if (sender is TextBlock sigla) CoresEmail.PintarAvatar(sigla, GetNome(sigla));
    }
}

internal static class CoresEmail
{
    static readonly AccessibilitySettings Acessibilidade = new();

    // Pares de fundo e texto com contraste próprio. A cor estável acompanha o remetente em todas as pastas.
    static readonly (uint Fundo, uint Texto)[] Avatares =
    [
        (0xDADFFF, 0x343C85), (0xCDEFE6, 0x11584E), (0xF7D8DF, 0x833449),
        (0xD7EAFE, 0x174E89), (0xF8E4C7, 0x7C4615), (0xE9DDFB, 0x644293),
        (0xDCEBC9, 0x3E5A20), (0xFCDCD0, 0x8C4029), (0xCFEAF2, 0x14596D)
    ];

    static (uint Fundo, uint Texto) Avatar(string nome)
    {
        uint hash = 17;
        foreach (var c in nome.AsSpan().Trim()) hash = unchecked(hash * 31 + char.ToUpperInvariant(c));
        return Avatares[hash % Avatares.Length];
    }

    static SolidColorBrush Cor(uint rgb) => new(Color.FromArgb(255, (byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb));
    public static void PintarAvatar(TextBlock sigla, string nome)
    {
        if (sigla.Parent is not Border avatar) return;
        if (Acessibilidade.HighContrast)
        {
            avatar.ClearValue(Border.BackgroundProperty);
            sigla.ClearValue(TextBlock.ForegroundProperty);
            return;
        }
        var (fundo, texto) = Avatar(nome);
        if (sigla.ActualTheme == ElementTheme.Dark) (fundo, texto) = (texto, fundo);
        avatar.Background = Cor(fundo);
        sigla.Foreground = Cor(texto);
    }

    public static void Cartao(Border moldura, TextBlock sigla, string autor, bool saida)
    {
        EstiloEmailAvatar.SetNome(sigla, autor);
        moldura.RequestedTheme = saida ? ElementTheme.Default : ElementTheme.Dark;
        Grid.SetColumn(moldura, saida ? 1 : 0);
        moldura.Style = (Style)moldura.Resources[saida ? "CartaoEnviado" : "CartaoRecebido"];
    }

    public static void DensidadeCartao(Border moldura, TextBlock texto, bool expandido)
    {
        moldura.Padding = expandido ? new(12, 8, 12, 4) : new(12, 6, 12, 3);
        texto.Margin = expandido ? new(0, 5, 0, 4) : new(0, 2, 0, 0);
    }

    // Só o rótulo visual muda de caixa. Preserve a grafia do catálogo, inclusive nas
    // descrições acessíveis, e a chave literal que diferencia etiquetas homônimas.
    internal static string Rotulo(this Etiqueta etiqueta, bool comChave = false)
    {
        var nome = etiqueta.Nome.ToUpperInvariant();
        return comChave ? $"{nome} · {etiqueta.Chave}" : nome;
    }

    public static string Descrever(Marca marca) =>
        $"{(marca.Etiqueta.Tipo == TipoEtiqueta.Responsavel ? "Responsável" : "Categoria")} · {marca.Dica}";

    public static Border Selo(Marca marca) => CriarSelo(marca, false);

    public static Border Amostra(Etiqueta etiqueta)
    {
        var selo = CriarSelo(new Marca(etiqueta, false), false);
        var descricao = $"{(etiqueta.Tipo == TipoEtiqueta.Responsavel ? "Responsável" : "Categoria")} · {etiqueta.Nome} · {etiqueta.Chave}";
        ToolTipService.SetToolTip(selo, descricao);
        AutomationProperties.SetName(selo, descricao);
        return selo;
    }

    static Border CriarSelo(Marca marca, bool detalhar, bool naLista = false)
    {
        bool pessoa = marca.Etiqueta.Tipo == TipoEtiqueta.Responsavel;
        var conteudo = new Grid { ColumnSpacing = 5, VerticalAlignment = VerticalAlignment.Center };
        conteudo.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        conteudo.ColumnDefinitions.Add(new());
        var icone = new FontIcon { Glyph = pessoa ? Glifos.Conta : Glifos.Etiqueta, FontSize = detalhar ? Tipografia.Glifo14 : Tipografia.Glifo12,
            VerticalAlignment = VerticalAlignment.Center };
        var texto = new TextBlock { Text = marca.Etiqueta.Rotulo(), FontSize = Tipografia.Legenda,
            TextWrapping = naLista ? TextWrapping.Wrap : TextWrapping.NoWrap,
            TextTrimming = naLista ? TextTrimming.None : TextTrimming.CharacterEllipsis,
            MaxWidth = naLista ? double.PositiveInfinity : detalhar ? 220 : 180,
            VerticalAlignment = VerticalAlignment.Center, FontWeight = Tipografia.PesoForte };
        conteudo.Children.Add(icone);
        Grid.SetColumn(texto, 1);
        conteudo.Children.Add(texto);
        if (marca.Herdada)
        {
            conteudo.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
            FrameworkElement origem = detalhar
                ? new TextBlock { Text = "· herdada", FontSize = Tipografia.Legenda, VerticalAlignment = VerticalAlignment.Center }
                : new FontIcon { Glyph = Glifos.Vinculo, FontSize = Tipografia.Glifo11 };
            Grid.SetColumn(origem, 2);
            conteudo.Children.Add(origem);
        }
        var selo = new Border
        {
            Child = conteudo, Padding = detalhar ? new(9, 2, 9, 2) : new(7, 1, 7, 1),
            CornerRadius = pessoa ? (detalhar ? MotorInterface.RaioSelo : MotorInterface.RaioBlocoCompacto) : MotorInterface.RaioEtiqueta, BorderThickness = MotorInterface.Borda, MinHeight = detalhar ? 24 : 20,
            VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Left,
            Tag = marca
        };
        // Na lista, mantenha o raio de uma linha mesmo se o nome quebrar.
        // Arredondar pela altura total recortaria os acentos nos cantos.
        if (pessoa && !naLista) Pilulas.SetAdaptar(selo, true);
        selo.ActualThemeChanged += AtualizarSelo;
        AtualizarSelo(selo, null);
        ToolTipService.SetToolTip(selo, Descrever(marca));
        AutomationProperties.SetName(selo, Descrever(marca));
        return selo;
    }

    static void AtualizarSelo(FrameworkElement elemento, object? _)
    {
        if (elemento is not Border { Tag: Marca marca, Child: Grid conteudo } selo) return;
        if (Acessibilidade.HighContrast)
        {
            selo.Background = null;
            selo.BorderBrush = (Brush)Application.Current.Resources["TextFillColorPrimaryBrush"];
            foreach (var filho in conteudo.Children) filho.ClearValue(filho is TextBlock ? TextBlock.ForegroundProperty : IconElement.ForegroundProperty);
            return;
        }
        var (fundo, borda, frente) = Paleta(marca.Etiqueta, selo.ActualTheme);
        selo.Background = fundo;
        selo.BorderBrush = borda;
        foreach (var filho in conteudo.Children)
        {
            if (filho is TextBlock t) t.Foreground = frente;
            if (filho is FontIcon i) i.Foreground = frente;
        }
    }

    internal static Color CorEtiqueta(Etiqueta etiqueta)
    {
        string cor = PaletaEtiquetasEmail.Valida(etiqueta.Cor) ? etiqueta.Cor :
            PaletaEtiquetasEmail.Automatica(etiqueta.Chave, etiqueta.MarcadorGmail);
        uint valor = uint.Parse(cor.AsSpan(1), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        return Color.FromArgb(255, (byte)(valor >> 16), (byte)(valor >> 8), (byte)valor);
    }

    internal static (Brush Fundo, Brush Borda, Brush Texto) Paleta(Etiqueta etiqueta, ElementTheme tema)
    {
        var cor = CorEtiqueta(etiqueta);
        bool escuro = tema == ElementTheme.Dark;
        SolidColorBrush Mistura(int baseCanal, double proporcao)
        {
            byte Aplicar(byte canal) => (byte)(baseCanal + (canal - baseCanal) * proporcao);
            return new(Color.FromArgb(255, Aplicar(cor.R), Aplicar(cor.G), Aplicar(cor.B)));
        }
        return escuro
            ? (Mistura(28, .30), Mistura(104, .58), Mistura(255, .26))
            : (Mistura(255, .22), Mistura(220, .51), Mistura(0, .43));
    }

    static void DescreverBotao(Button botao, string dica)
    {
        AutomationProperties.SetName(botao, dica);
        ToolTipService.SetToolTip(botao, dica);
    }

    public static Button SeloEditavel(Marca marca)
    {
        var botao = new Button
        {
            Style = EstiloEmailRecursos.Obter(marca.Etiqueta.Tipo == TipoEtiqueta.Responsavel
                ? "SeloResponsavelEmail" : "SeloCategoriaEmail"),
            Content = CriarSelo(marca, true)
        };
        EstiloEmailMovimento.Realcar(botao);
        DescreverBotao(botao, Descrever(marca) + ". Editar etiquetas desta mensagem");
        return botao;
    }

    public static void MarcasDaLista(StackPanel destino, LinhaMensagemEmail linha)
    {
        var marcas = linha.Alvo.Marcas;
        if (destino.Children.Count == 1 && destino.Children[0] is Grid vista && ReferenceEquals(vista.Tag, marcas)) return;
        destino.Children.Clear();
        if (marcas.Count == 0) return;
        // Cada etiqueta pode aproveitar a coluna toda em vez de dividir sua
        // largura com outra etiqueta. O contador cobre as duas linhas.
        var grade = new Grid { ColumnSpacing = 5, RowSpacing = 2, HorizontalAlignment = HorizontalAlignment.Left, Tag = marcas };
        grade.ColumnDefinitions.Add(new());
        // Mesmo com dois responsáveis explícitos, preserve uma categoria visível.
        var primeira = marcas.FirstOrDefault(m => m.Etiqueta.Tipo == TipoEtiqueta.Responsavel) ?? marcas[0];
        var segunda = marcas.FirstOrDefault(m => m.Etiqueta.Tipo != primeira.Etiqueta.Tipo)
            ?? marcas.FirstOrDefault(m => m != primeira);
        foreach (var marca in segunda == null ? new[] { primeira } : new[] { primeira, segunda })
        {
            // Só o nome ocupa a coluna flexível. A linha cresce se faltar espaço,
            // preservando o ícone de origem e o contador de etiquetas adicionais.
            var selo = CriarSelo(marca, detalhar: false, naLista: true);
            Grid.SetRow(selo, grade.RowDefinitions.Count);
            grade.RowDefinitions.Add(new() { Height = GridLength.Auto });
            grade.Children.Add(selo);
        }
        if (marcas.Count > 2)
        {
            var extra = new TextBlock { Text = $"+{marcas.Count - 2}", FontSize = Tipografia.Legenda, VerticalAlignment = VerticalAlignment.Center };
            ToolTipService.SetToolTip(extra, string.Join("\n", marcas.Select(Descrever)));
            Grid.SetColumn(extra, 1);
            Grid.SetRowSpan(extra, 2);
            grade.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
            grade.Children.Add(extra);
        }
        destino.Children.Add(grade);
    }

    internal sealed record AnalistaVisivel(string Nome, string Descricao);
    public static void Filtros(EstiloEmailFaixa area, FiltroRapido filtro, Etiqueta? responsavel,
        Action<FiltroRapido> alterar, AnalistaVisivel? analista = null, Action? escolherAnalista = null)
    {
        // Reagrupar também é chamado quando chegam mensagens. Não substitua botões que
        // continuam válidos nem roube o foco de quem está lendo o histórico.
        if (area.Tag is ValueTuple<FiltroRapido, Etiqueta?, AnalistaVisivel?> anterior &&
            anterior == (filtro, responsavel, analista)) return;
        area.Tag = (filtro, responsavel, analista);
        var foco = area.Children.OfType<Button>().FirstOrDefault(b => b.FocusState != FocusState.Unfocused);
        var indice = foco == null ? -1 : area.Children.IndexOf(foco);
        var estado = foco?.FocusState == FocusState.Keyboard ? FocusState.Keyboard : FocusState.Programmatic;
        area.Children.Clear();
        void Incluir(string titulo, string icone, FiltroRapido novo, Etiqueta? marca = null, AnalistaVisivel? escolha = null)
        {
            var botao = new Button { Style = EstiloEmailRecursos.Obter("FiltroEmail") };
            var conteudo = new Grid { ColumnSpacing = 5 };
            conteudo.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
            conteudo.ColumnDefinitions.Add(new());
            conteudo.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
            conteudo.Children.Add(new FontIcon { Glyph = icone, FontSize = Tipografia.Glifo13 });
            var texto = new TextBlock { Text = marca?.Rotulo() ?? titulo, FontSize = Tipografia.Legenda, FontWeight = Tipografia.PesoForte,
                VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.NoWrap,
                TextTrimming = TextTrimming.CharacterEllipsis };
            Grid.SetColumn(texto, 1);
            conteudo.Children.Add(texto);
            var acao = new FontIcon { Glyph = escolha != null ? Glifos.Editar : Glifos.Fechar, FontSize = Tipografia.Glifo11 };
            Grid.SetColumn(acao, 2);
            conteudo.Children.Add(acao);
            botao.Content = conteudo;
            if (marca != null) EstiloEmailComandos.Marcar(botao, new(marca, false));
            EstiloEmailMovimento.Realcar(botao);
            if (escolha == null)
            {
                DescreverBotao(botao, "Remover filtro · " + titulo);
                botao.Click += (_, _) => alterar(novo);
            }
            else
            {
                DescreverBotao(botao, escolha.Descricao);
                AutomationProperties.SetAutomationId(botao, "EmailAnalistaAtual");
                botao.Click += (_, _) => escolherAnalista?.Invoke();
            }
            area.Children.Add(botao);
        }
        if (analista != null)
            Incluir(analista.Nome, Glifos.Pessoas, filtro, escolha: analista);
        if (filtro.Responsavel != "")
        {
            var nome = responsavel?.Nome ?? (Etiqueta.ChaveExibivel(filtro.Responsavel, gmail: false)
                ? filtro.Responsavel : "Etiqueta indisponível");
            Incluir("Responsável · " + nome, Glifos.Conta, filtro with { Responsavel = "" }, responsavel);
        }
        if (filtro.NaoLidas) Incluir("Não lidas", Glifos.Despacho, filtro with { NaoLidas = false });
        if (filtro.Estrela) Incluir("Com estrela", Glifos.Favoritar, filtro with { Estrela = false });
        if (filtro.ComAnexos) Incluir("Com anexos", Glifos.Anexar, filtro with { ComAnexos = false });
        area.Visibility = area.Children.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        Movimento.Faixa(area);
        if (indice >= 0)
        {
            var proximo = area.Children.Count == 0 ? area.FindName("Filtrar") as Button :
                area.Children[Math.Min(indice, area.Children.Count - 1)] as Button;
            if (proximo == null) return;
            if (proximo.IsLoaded) proximo.Focus(estado);
            else proximo.Loaded += AoCarregar;

            void AoCarregar(object sender, RoutedEventArgs args)
            {
                proximo.Loaded -= AoCarregar;
                proximo.Focus(estado);
            }
        }
    }

    internal static Border Protocolo(int numero, int ano, bool compacto = false)
    {
        var estilos = Application.Current.Resources;
        var texto = new TextBlock { Style = (Style)estilos["PmvniNumeroProcesso"], TextWrapping = TextWrapping.NoWrap };
        texto.Inlines.Add(new Microsoft.UI.Xaml.Documents.Run { Text = numero.ToString(CultureInfo.InvariantCulture),
            FontSize = compacto ? Tipografia.Detalhe : Tipografia.Corpo, FontWeight = Tipografia.PesoNegrito });
        texto.Inlines.Add(new Microsoft.UI.Xaml.Documents.Run { Text = "/" + ano, FontSize = compacto ? Tipografia.Indicador : Tipografia.Legenda });
        // No Correio o protocolo é uma informação secundária, abaixo do remetente.
        var selo = new Border
        {
            Style = (Style)estilos["PmvniSeloProcesso"], Child = texto,
            MinWidth = 0, MinHeight = compacto ? 20 : 22,
            Padding = compacto ? new Thickness(6, 0, 6, 0) : new Thickness(7, 1, 7, 1)
        };
        AutomationProperties.SetName(selo, $"Processo {numero}/{ano}");
        return selo;
    }

    internal static void Processo(Button botao, int numero, int ano, bool compacto = false)
    {
        botao.Style = EstiloEmailRecursos.Obter("ProcessoEmail");
        botao.ContentTemplate = null;
        botao.Content = Protocolo(numero, ano, compacto);
        EstiloEmailMovimento.Realcar(botao);
        DescreverBotao(botao, $"Abrir processo {numero}/{ano}");
        AutomationProperties.SetAutomationId(botao, compacto ? "EmailProcessoLista" : "EmailProcesso");
    }

    public static Grid GrupoAnexo(Button arquivo, Button acoes)
    {
        var grupo = new Grid { Style = EstiloEmailRecursos.Obter("GrupoAnexoEmail") };
        grupo.ColumnDefinitions.Add(new());
        grupo.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        grupo.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        var separador = new Border { Style = EstiloEmailRecursos.Obter("SeparadorAnexoEmail") };
        acoes.Style = EstiloEmailRecursos.Obter("MenuAnexoEmail");
        Grid.SetColumn(separador, 1);
        Grid.SetColumn(acoes, 2);
        grupo.Children.Add(arquivo);
        grupo.Children.Add(separador);
        grupo.Children.Add(acoes);
        return grupo;
    }

    internal static Grid QuadroDeAnexo(string nome, out Image imagem, bool compacto = false)
    {
        var tipo = Path.GetExtension(nome).TrimStart('.').ToUpperInvariant();
        bool pdf = tipo == "PDF";
        var distintivo = new Border { CornerRadius = MotorInterface.RaioDetalhe, Padding = new(5, 2, 5, 3),
            VerticalAlignment = VerticalAlignment.Center, BorderThickness = MotorInterface.Borda,
            Child = new TextBlock
            {
                FontSize = Tipografia.Indicador, FontWeight = Tipografia.PesoForte,
                Text = tipo.Length is > 0 and <= 5 ? tipo : "ARQ", HorizontalAlignment = HorizontalAlignment.Center
            }
        };
        if (!Acessibilidade.HighContrast)
        {
            distintivo.Background = Cor(pdf ? 0xB52C24u : 0x245E8Eu);
            ((TextBlock)distintivo.Child).Foreground = Cor(0xFFFFFF);
        }
        imagem = new Image { Visibility = Visibility.Collapsed,
            Stretch = pdf || compacto ? Stretch.Uniform : Stretch.UniformToFill, IsHitTestVisible = false, Tag = distintivo };
        int lado = compacto ? 28 : 38;
        // O recuo da miniatura é medido dentro do botão, que não tem borda.
        var raio = compacto ? MotorInterface.RaioDetalhe :
            new CornerRadius(GeometriaDoMotor.RaioInterno(MotorInterface.RaioCartao.TopLeft, MotorInterface.RecuoAnexo.Left, 0));
        return new Grid { Width = lado, Height = lado, CornerRadius = raio,
            VerticalAlignment = VerticalAlignment.Center, Children = { distintivo, imagem } };
    }

    public static Image Anexo(Button botao, string nome, string tamanho)
    {
        var conteudo = new Grid { ColumnSpacing = 7 };
        conteudo.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        conteudo.ColumnDefinitions.Add(new());
        var previa = QuadroDeAnexo(nome, out var imagem);
        var detalhes = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        detalhes.Children.Add(new TextBlock { Text = nome, TextAlignment = TextAlignment.Left,
            TextWrapping = TextWrapping.NoWrap, FontWeight = Tipografia.PesoForte,
            FontSize = Tipografia.Detalhe, TextTrimming = TextTrimming.CharacterEllipsis });
        if (!string.IsNullOrEmpty(tamanho))
            detalhes.Children.Add(new TextBlock { Text = tamanho, TextWrapping = TextWrapping.NoWrap, TextTrimming = TextTrimming.CharacterEllipsis, Style = (Style)Application.Current.Resources["PmvniSecondaryTextStyle"] });
        Grid.SetColumn(detalhes, 1);
        conteudo.Children.Add(previa);
        conteudo.Children.Add(detalhes);
        botao.ContentTemplate = null;
        botao.Content = conteudo;
        botao.Style = EstiloEmailRecursos.Obter("AnexoEmail");
        EstiloEmailMovimento.Realcar(botao);
        botao.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        DescreverBotao(botao, "Abrir " + nome + (tamanho.Length == 0 ? "" : $" · {tamanho}"));
        return imagem;
    }

    internal static void Miniatura(Image imagem, ImageSource? fonte)
    {
        if (imagem.Tag is not Border { Child: TextBlock tipo } reserva) return;
        bool pdf = tipo.Text == "PDF";
        imagem.Source = fonte;
        imagem.Visibility = fonte == null ? Visibility.Collapsed : Visibility.Visible;
        reserva.Visibility = fonte == null || pdf ? Visibility.Visible : Visibility.Collapsed;
        if (!pdf) return;
        // O tipo fica à frente, sem atravessar o fundo transparente da página.
        Canvas.SetZIndex(reserva, 1);
        reserva.HorizontalAlignment = fonte == null ? HorizontalAlignment.Stretch : HorizontalAlignment.Left;
        reserva.VerticalAlignment = fonte == null ? VerticalAlignment.Center : VerticalAlignment.Bottom;
        reserva.Padding = fonte == null ? new(5, 2, 5, 3) : new(2, 0, 2, 1);
        tipo.FontSize = fonte == null ? Tipografia.Indicador : Tipografia.Miniatura;
    }
}
