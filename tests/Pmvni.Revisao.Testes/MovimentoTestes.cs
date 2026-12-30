using System.Diagnostics;
using Pmvni.App;
using Xunit;

namespace Pmvni.Revisao.Testes;

public class MovimentoTestes
{
    static string App => Path.Combine(Path.GetDirectoryName(Ambiente.PastaTestes)!, "src", "Pmvni.App");

    static long Instante(int ms) => ms * Stopwatch.Frequency / 1000;

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void barra_comeca_no_primeiro_quadro_mesmo_apos_carregamento_demorado(bool abrir)
    {
        var barra = new TransicaoDoTrilho();
        barra.Concluir(!abrir);
        barra.Iniciar(abrir);
        barra.Avancar(Instante(2000));
        Assert.Equal(abrir ? 0d : 1d, barra.Abertura);
        Assert.True(barra.EmCurso);
        for (var ms = 2016; ms <= 2400; ms += 16)
        {
            var antes = barra.Abertura;
            barra.Avancar(Instante(ms));
            var passo = abrir ? barra.Abertura - antes : antes - barra.Abertura;
            Assert.InRange(passo, 0, .13);
        }
        Assert.Equal(abrir ? 1d : 0d, barra.Abertura);
        Assert.False(barra.EmCurso);
    }

    [Fact]
    public void inverter_mantem_a_posicao_e_fixar_nao_reinicia_a_previa()
    {
        var barra = new TransicaoDoTrilho();
        barra.Iniciar(true);
        barra.Avancar(Instante(0));
        barra.Avancar(Instante(100));
        var parcial = barra.Abertura;
        Assert.InRange(parcial, .1, .8);
        barra.Iniciar(true);
        barra.Avancar(Instante(116));
        Assert.True(barra.Abertura > parcial);
        var origem = barra.Abertura;
        barra.Iniciar(false);
        barra.Avancar(Instante(160));
        Assert.Equal(origem, barra.Abertura);
        barra.Avancar(Instante(176));
        Assert.InRange(barra.Abertura, 0, origem);
        barra.Concluir(false);
        barra.Avancar(Instante(200));
        Assert.Equal(0, barra.Abertura);
        Assert.False(barra.EmCurso);
    }

    [Fact]
    public void a_troca_de_modulo_preserva_a_area_das_paginas_e_a_opacidade_dos_paineis()
    {
        var janela = File.ReadAllText(Path.Combine(App, "MainWindow.xaml.cs"));
        Assert.DoesNotContain("Movimento.Pagina(AreaPaginas)", janela);
        Assert.Contains("Faixa.AnimarTrocaDeModulo()", janela);
        var movimento = File.ReadAllText(Path.Combine(App, "Controles", "Movimento.cs"));
        var entrada = movimento[movimento.IndexOf("static void Entrar(", StringComparison.Ordinal)..];
        Assert.DoesNotContain("Opacity", entrada);
        Assert.Contains("nameof(UIElement.Translation)", entrada);
    }

    [Fact]
    public void menu_tem_uma_unica_entrada_suave_que_respeita_a_opacidade_do_modelo()
    {
        var motor = File.ReadAllText(Path.Combine(App, "Controles", "Movimento.cs"));
        var menu = motor[motor.IndexOf("static void AnimarMenu(", StringComparison.Ordinal)..
            motor.IndexOf("internal static void AnimarDialogo(", StringComparison.Ordinal)];
        var reserva = menu.IndexOf("if (!PodeEntrar(alvo, Ritmo.Revelar)) return;", StringComparison.Ordinal);
        Assert.InRange(reserva, 0, menu.IndexOf("alvo.StartAnimation(", StringComparison.Ordinal));
        Assert.DoesNotContain("GetElementVisual", menu);
        Assert.Contains("nameof(UIElement.Opacity)", menu);
        Assert.Contains("Ritmo.OpacidadeMenu * (float)alvo.Opacity", menu);
        Assert.Contains("CreateSpringVector3Animation()", menu);
        Assert.Contains("nameof(UIElement.Scale)", menu);
        Assert.Contains("Deslocar(alvo, 0, Ritmo.DeslocamentoMenu", menu);
    }

    [Fact]
    public void apontar_preserva_texto_de_cartoes_pastas_e_comandos()
    {
        var cartoes = File.ReadAllText(Path.Combine(App, "Recursos", "TelasIniciais.xaml"));
        Assert.Contains("Property=\"local:Movimento.Pressao\" Value=\"False\"", cartoes);
        var sobre = cartoes[cartoes.IndexOf("x:Name=\"PointerOver\"", StringComparison.Ordinal)..
            cartoes.IndexOf("x:Name=\"Disabled\"", StringComparison.Ordinal)];
        Assert.DoesNotContain("Elevacao.Altura", sobre);
        Assert.Contains("Raiz.Background", sobre);
        var pastas = File.ReadAllText(Path.Combine(App, "Correio", "PaginaCorreio.MovimentoPastas.cs"));
        Assert.DoesNotContain("SaltoLateral(", pastas);
        var movimento = File.ReadAllText(Path.Combine(App, "Controles", "Movimento.cs"));
        Assert.Contains("!AceitaEscala(elemento)", movimento);
        Assert.DoesNotContain("Ritmo.PicoMaximo", movimento);
    }

    [Fact]
    public void inverter_um_clique_nao_repete_a_compressao_e_solta_com_mola_do_compositor()
    {
        var movimento = File.ReadAllText(Path.Combine(App, "Controles", "Movimento.cs"));
        var escala = movimento[movimento.IndexOf("static ICompositionAnimationBase EscalaDoBotao(", StringComparison.Ordinal)..
            movimento.IndexOf("sealed class EstadoDeslize", StringComparison.Ordinal)];
        Assert.Contains("InsertExpressionKeyFrame(0, \"this.StartingValue\")", escala);
        Assert.Contains("InsertKeyFrame(1,", escala);
        Assert.Equal(2, escala.Split("InsertKeyFrame(").Length);
        Assert.Contains("CreateSpringVector3Animation()", escala);
        Assert.DoesNotContain("InitialValue =", escala);
    }

    [Fact]
    public void selecao_dialogos_glifos_e_dicas_usam_molas_e_compositor_sem_storyboard_legado()
    {
        var movimento = File.ReadAllText(Path.Combine(App, "Controles", "Movimento.cs"));
        Assert.Contains("internal static void DeslizarPara(", movimento);
        Assert.Contains("internal static void AnimarDialogo(", movimento);
        Assert.Contains("internal static void TrocarConteudo(", movimento);
        var trilho = File.ReadAllText(Path.Combine(App, "Controles", "Trilho.xaml.cs"));
        Assert.Contains("Movimento.DeslizarPara(DestaqueDaSelecao", trilho);
        Assert.Contains("Movimento.CurvaPadrao(c)", trilho);
        var pastas = File.ReadAllText(Path.Combine(App, "Correio", "PaginaCorreio.MovimentoPastas.cs"));
        Assert.Contains("Movimento.DeslizarPara(DestaqueDaPasta", pastas);
        var voceSabia = File.ReadAllText(Path.Combine(App, "MainWindow.VoceSabia.cs"));
        Assert.Contains("Movimento.TrocarConteudo(", voceSabia);
        Assert.DoesNotContain("DoubleAnimation", voceSabia);
        Assert.DoesNotContain("Storyboard", voceSabia);
        var pesquisa = File.ReadAllText(Path.Combine(App, "MainWindow.PesquisaGeral.cs"));
        Assert.Contains("Movimento.JanelaFlutuante(molduraGeral", pesquisa);
        var motorHtml = File.ReadAllText(Path.Combine(App, "Interface", "MotorInterface.cs"));
        Assert.Contains("@starting-style", motorHtml);
        Assert.Contains("--pmvni-curva-mola", motorHtml);
    }

    [Fact]
    public void botoes_observam_o_estado_nativo_e_as_abas_ouvem_o_clique_tratado()
    {
        var movimento = File.ReadAllText(Path.Combine(App, "Controles", "Movimento.cs"));
        foreach (var estado in new[] { "IsPointerOver", "IsPressed" })
        {
            Assert.Contains($"RegisterPropertyChangedCallback(ButtonBase.{estado}Property, AoMudarEstado)", movimento);
            Assert.Contains($"UnregisterPropertyChangedCallback(ButtonBase.{estado}Property,", movimento);
        }
        Assert.Contains("new PropertyMetadata(true, AoMudarAmpliacao)", movimento);
        Assert.Contains("AplicarEscalaBotao(botao, botao.IsPressed, botao.IsPointerOver)", movimento);
        foreach (var evento in new[] { "PointerPressed", "PointerReleased" })
        {
            Assert.Contains($"aba.AddHandler(UIElement.{evento}Event, PonteiroAba, true)", movimento);
            Assert.Contains($"aba.RemoveHandler(UIElement.{evento}Event, PonteiroAba)", movimento);
        }
    }

    [Fact]
    public void pressao_e_revelacao_preservam_a_elevacao_xaml()
    {
        var motor = File.ReadAllText(Path.Combine(App, "Controles", "Movimento.cs"));
        var pressao = motor[motor.IndexOf("static void RestaurarEscala(", StringComparison.Ordinal)..
            motor.IndexOf("static CompositionEasingFunction Curva(", StringComparison.Ordinal)];
        Assert.DoesNotContain("GetElementVisual", pressao);
        Assert.Contains("nameof(UIElement.Scale)", pressao);
        var revelar = motor[motor.IndexOf("internal static void Revelar(", StringComparison.Ordinal)..];
        Assert.DoesNotContain("GetElementVisual", revelar);
        Assert.Contains("nameof(UIElement.Opacity)", revelar);
    }

    [Fact]
    public void cartoes_e_brilho_obedecem_a_preferencia_comum_de_movimento()
    {
        var cartoes = File.ReadAllText(Path.Combine(App, "Recursos", "TelasIniciais.xaml"));
        Assert.Contains("Movimento.TransicaoFundo=", cartoes);
        Assert.DoesNotContain("<Vector3Transition", cartoes);
        Assert.DoesNotContain("<BrushTransition", cartoes);
        var brilho = File.ReadAllText(Path.Combine(App, "Controles", "Brilho.cs"));
        Assert.Contains("!Movimento.Permitido", brilho);
        var fundo = File.ReadAllText(Path.Combine(App, "Controles", "Movimento.Fundo.cs"));
        Assert.Contains("Aplicar(Permitido)", fundo);
        Assert.Contains("ColorValuesChanged += AoMudarPreferencia", fundo);
        Assert.Contains("ColorValuesChanged -= AoMudarPreferencia", fundo);
        Assert.Contains("fila.TryEnqueue(", fundo);
        Assert.Contains("AnimationsEnabledChanged -=", fundo);
    }
}
