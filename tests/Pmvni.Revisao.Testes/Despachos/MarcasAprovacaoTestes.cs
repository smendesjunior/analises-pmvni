using Pmvni.App;
using Xunit;

namespace Pmvni.Revisao.Testes.DespachosTestes;

/// <summary>Carimbo e observações do projeto aprovado: arrastar depois de postos, distinguir clique de arraste, reescolher as observações
/// mantendo o bloco no lugar e levar a posição final da tela ao PDF.</summary>
public class MarcasAprovacaoTestes
{
    const double Folha = 1000;

    [Fact]
    public void Conferencia_com_QR_aponta_a_folha_e_o_campo_antes_de_abrir_o_Drive()
    {
        var a = new PranchaAprovacao("A.pdf", [], "1/2026", [(800, 600)]);
        var b = new PranchaAprovacao("B.pdf", [], "", [(800, 600)]) { DataAlvara = "31/02/2026" };
        var lote = new LoteAprovacao([a, b]);
        a.Folhas[0].TemCarimbo = true;
        var aviso = lote.Pendencia(exigirQr: true)!.Value;
        Assert.Same(b.Folhas[0], aviso.Folha);
        Assert.Contains("QR", aviso.Motivo);
        b.Folhas[0].TemCarimbo = true;
        Assert.Equal(LoteAprovacao.Campo.Alvara, lote.Pendencia(true)!.Value.Alvo);
        b.DataAlvara = "";
        Assert.DoesNotContain("petição", b.Resumo());
        Assert.Null(lote.Pendencia(true));
    }

    [Theory]
    [InlineData("01022026")]
    [InlineData("01 02 2026")]
    [InlineData("1/2/2026")]
    [InlineData("01.02.2026")]
    [InlineData("01-02-2026")]
    [InlineData(" 01/02/2026 ")]
    public void Data_de_emissao_aceita_separadores_e_numeros_sem_mudar_o_dia(string texto)
    {
        var a = new PranchaAprovacao("A.pdf", [], "42/2026", [(800, 600)]) { DataAlvara = texto };
        a.Folhas[0].TemCarimbo = true;
        Assert.Null(new LoteAprovacao([a]).Pendencia());
        Assert.Equal(new DateOnly(2026, 2, 1), a.Alvara);
        Assert.Equal("01/02/2026", a.DataAlvara);
    }

    [Theory]
    [InlineData("29/02/2025")]
    [InlineData("31042026")]
    [InlineData("01 02 26")]
    [InlineData("01/02/20260")]
    [InlineData("01a02a2026")]
    public void Data_impossivel_ou_incompleta_continua_editavel(string texto)
    {
        var a = new PranchaAprovacao("A.pdf", [], "42/2026", [(800, 600)]) { DataAlvara = texto };
        a.Folhas[0].TemCarimbo = true;
        var lote = new LoteAprovacao([a]);
        Assert.Contains("data", lote.Pendencia()!.Value.Motivo);
        Assert.Null(a.Alvara);
        Assert.Equal(texto, a.DataAlvara);
        a.DataAlvara = "";
        Assert.Null(lote.Pendencia());
    }

    [Fact]
    public void Folhas_de_varios_pdfs_guardam_marcacoes_ao_avancar_voltar_e_revisar()
    {
        var a = new PranchaAprovacao("A.pdf", [], "42/2026", [(800, 600), (600, 800)]);
        var b = new PranchaAprovacao("B.pdf", [], "43/2026", [(900, 700)]);
        var lote = new LoteAprovacao([a, b]);
        var primeira = lote.Folhas[0];
        primeira.TemCarimbo = true;
        primeira.X = 40;
        primeira.LarguraSelo = 300;
        primeira.Nx = 80;
        primeira.Ny = 360;
        primeira.LarguraNotas = 380;
        primeira.Alterar(() =>
        {
            primeira.NotasPosicionadas = true;
            primeira.Escolhidas = [new("Nota da primeira folha", "")];
        });
        lote.Folhas[1].TemCarimbo = true;
        lote.Folhas[1].Y = 32;
        lote.Folhas[2].NotasPosicionadas = true;
        lote.Folhas[2].Escolhidas = [new("Nota do segundo PDF", "")];
        Assert.Null(lote.Pendencia());
        Assert.Equal([0, 1, 0], lote.Folhas.Select(f => f.Pagina));
        Assert.Same(primeira, a.Folhas[0]);
        var marcas = a.Marcacoes();
        Assert.Equal([0, 1], marcas.Select(m => m.Pagina));
        Assert.Equal(30, marcas[0].X);
        Assert.Equal(225, marcas[0].LarguraCarimbo);
        Assert.Equal(60, marcas[0].Bloco!.Value.X);
        Assert.Equal(270, marcas[0].Bloco!.Value.Y);
        Assert.Equal(285, marcas[0].Bloco!.Value.Width);
        Assert.Equal(24, marcas[1].Y);
        Assert.Empty(marcas[1].Observacoes);
        Assert.False(Assert.Single(b.Marcacoes()).TemCarimbo);
        primeira.Desfazer();
        primeira.X = 60;
        var nova = a.Marcacoes();
        Assert.Equal(45, nova[0].X);
        Assert.Null(nova[0].Bloco);
        Assert.Equal("Nota da primeira folha", Assert.Single(marcas[0].Observacoes).Texto);
        Assert.Equal(marcas[1].Y, nova[1].Y);
        Assert.Equal("Nota do segundo PDF", Assert.Single(b.Marcacoes()[0].Observacoes).Texto);
    }

    [Fact]
    public void Conferencia_indica_folha_com_nota_pendente_ou_pdf_sem_marca_e_avisa_folhas_sem_carimbo()
    {
        var a = new PranchaAprovacao("A.pdf", [], "42/2026", [(800, 600), (600, 800)]);
        var b = new PranchaAprovacao("B.pdf", [], "", [(900, 700), (900, 700)]);
        var lote = new LoteAprovacao([a, b]);
        a.Folhas[0].TemCarimbo = true;
        a.Folhas[1].Alterar(() => a.Folhas[1].Escolhidas = [new("Falta posicionar", "")]);
        Assert.Same(a.Folhas[1], lote.Pendencia()!.Value.Folha);
        a.Folhas[1].Desfazer();
        Assert.Same(b.Folhas[0], lote.Pendencia()!.Value.Folha);
        b.Folhas[1].TemCarimbo = true;
        Assert.Null(lote.Pendencia());
        b.Peticao = "43/2026";
        Assert.Null(lote.Pendencia());
        Assert.Equal(1, Assert.Single(b.Marcacoes()).Pagina);
        Assert.EndsWith("sem carimbo — 1", b.Resumo());
        byte[] previaA = [1], previaB = [2];
        var emissao = lote.PrepararEmissao(Path.GetTempPath(), new Dictionary<PranchaAprovacao, byte[]> { [a] = previaA, [b] = previaB });
        Assert.Same(previaA, emissao.Itens[0].Desenhada);
        Assert.Same(previaB, emissao.Itens[1].Desenhada);
        Assert.Equal([0, 1], emissao.Itens.Select(item => item.Pagina));
    }

    [Fact]
    public void Outra_folha_repete_as_observacoes_da_primeira_que_as_tem_e_escolhe_a_propria_posicao()
    {
        var a = new PranchaAprovacao("A.pdf", [], "42/2026", [(800, 600), (600, 800)]);
        var b = new PranchaAprovacao("B.pdf", [], "43/2026", [(900, 700)]);
        var lote = new LoteAprovacao([a, b]);
        // Sem observações em nenhuma folha, não há de onde repetir.
        Assert.Null(lote.PrimeiraComNotas(lote.Folhas[1]));
        var primeira = lote.Folhas[0];
        var livre = new ObservacaoPrancha("Nota livre.", "");
        primeira.TemCarimbo = primeira.NotasPosicionadas = true;
        primeira.X = 10;
        primeira.Nx = 500;
        primeira.Ny = 600;
        primeira.LarguraNotas = 380;
        primeira.Escolhidas = [ObservacaoPrancha.Predefinidas[1], livre];
        var terceira = lote.Folhas[2];
        terceira.TemCarimbo = terceira.NotasPosicionadas = true;
        terceira.X = 77;
        terceira.Nx = 40;
        terceira.Ny = 50;
        terceira.Escolhidas = [new("Nota antiga do segundo PDF.", "")];
        // A origem é sempre a primeira folha com observações; nela mesma não há o que repetir.
        Assert.Same(primeira, lote.PrimeiraComNotas(lote.Folhas[1]));
        Assert.Same(primeira, lote.PrimeiraComNotas(terceira));
        Assert.Null(lote.PrimeiraComNotas(primeira));

        // Folha sem observações: recebe a seleção e a largura, e fica esperando a posição nela.
        var segunda = lote.Folhas[1];
        segunda.Alterar(() => segunda.RepetirNotasDe(primeira));
        Assert.Equal([ObservacaoPrancha.Predefinidas[1], livre], segunda.Escolhidas);
        Assert.Equal(380, segunda.LarguraNotas);
        Assert.True(segunda.FaltaPosicionar);
        Assert.False(segunda.TemCarimbo);
        // Folha que já tinha bloco: a seleção é substituída e o bloco fica onde estava, com o carimbo dela.
        terceira.RepetirNotasDe(primeira);
        Assert.Equal(primeira.Escolhidas, terceira.Escolhidas);
        Assert.True(terceira.TemNotas);
        Assert.Equal((40d, 50d, 77d), (terceira.Nx, terceira.Ny, terceira.X));
        // A primeira folha não muda, e cada folha continua independente.
        Assert.Equal((500d, 600d, 380d), (primeira.Nx, primeira.Ny, primeira.LarguraNotas));
        segunda.Desfazer();
        terceira.Escolhidas.RemoveAt(0);
        Assert.Equal(2, primeira.Escolhidas.Count);
        Assert.Single(terceira.Escolhidas);
        Assert.Empty(segunda.Escolhidas);
        segunda.Refazer();
        Assert.Equal(primeira.Escolhidas, segunda.Escolhidas);
        Assert.True(segunda.FaltaPosicionar);
        segunda.Alterar(() => { segunda.Nx = 130; segunda.Ny = 180; segunda.NotasPosicionadas = true; });
        segunda.Desfazer();
        Assert.Empty(segunda.Escolhidas);
        Assert.False(segunda.FaltaPosicionar);
        Assert.False(segunda.PodeDesfazer);
        segunda.Refazer();
        Assert.Equal(primeira.Escolhidas, segunda.Escolhidas);
        Assert.Equal((true, 130d, 180d, 380d), (segunda.TemNotas, segunda.Nx, segunda.Ny, segunda.LarguraNotas));
    }

    [Fact]
    public void Historico_registra_um_passo_por_acao_e_preserva_as_demais_folhas()
    {
        var a = new PranchaAprovacao("A.pdf", [], "42/2026", [(800, 600), (600, 800)]);
        var b = new PranchaAprovacao("B.pdf", [], "43/2026", [(900, 700)]);
        var lote = new LoteAprovacao([a, b]);
        var f = lote.Folhas[1];
        var outra = lote.Folhas[2];
        f.GirarCarimbo();
        Assert.False(f.PodeDesfazer);
        f.Alterar(() => { f.TemCarimbo = true; f.X = f.Y = 160; });
        f.Alterar(() => { f.Escolhidas = [new("Primeira", "")]; f.NotasPosicionadas = true; f.Ny = 500; });
        f.Alterar(() => { f.X = 234; f.Y = 90; });
        f.GirarCarimbo();
        var girada = f.ParaPdf();
        f.Alterar(() => { f.LarguraSelo = 190; f.X = 200; });
        f.Alterar(() => { f.Nx = 50; f.Ny = 560; f.LarguraNotas = 310; f.Escolhidas.Clear(); });
        outra.Alterar(() => outra.TemCarimbo = true);
        outra.GirarCarimbo();
        f.Desfazer();
        Assert.Equal(("Primeira", 0d, 500d, 420d), (Assert.Single(f.Escolhidas).Texto, f.Nx, f.Ny, f.LarguraNotas));
        f.Desfazer();
        Assert.Equal((girada.X, girada.Y, girada.LarguraCarimbo), (f.ParaPdf().X, f.ParaPdf().Y, f.ParaPdf().LarguraCarimbo));
        f.Desfazer();
        Assert.Equal((234d, 90d, 0), (f.X, f.Y, f.RotacaoSelo));
        f.Desfazer();
        Assert.Equal((160d, 160d), (f.X, f.Y));
        Assert.True(f.TemNotas);
        f.Desfazer();
        Assert.False(f.TemNotas);
        Assert.True(f.TemCarimbo);
        f.Desfazer();
        Assert.False(f.Marcada);
        Assert.False(f.PodeDesfazer);
        Assert.True(f.PodeRefazer);
        for (int i = 0; i < 6; i++) f.Refazer();
        Assert.False(f.PodeRefazer);
        Assert.Equal((90, 190d, 200d, 310d), (f.RotacaoSelo, f.LarguraSelo, f.X, f.LarguraNotas));
        Assert.Empty(f.Escolhidas);
        f.Desfazer();
        f.Alterar(() => f.Escolhidas = [.. f.Escolhidas]); // confirmar sem mudar nada
        Assert.True(f.PodeRefazer);
        f.Alterar(() => f.Nx = 80);
        Assert.False(f.PodeRefazer);
        Assert.Equal(90, Assert.Single(b.Marcacoes()).RotacaoCarimbo);
        Assert.False(lote.Folhas[0].PodeDesfazer);
    }

    [Fact]
    public void Giro_mantem_o_centro_e_limita_a_caixa_a_folhas_pequenas()
    {
        var a = new PranchaAprovacao("A.pdf", [], "42/2026", [(800, 600), (400, 165)]);
        var f = a.Folhas[0];
        f.TemCarimbo = true; f.X = f.Y = 200;
        var centroX = f.X + f.LarguraSelo / 2;
        var centroY = f.Y + CarimboAprovado.AlturaPara(f.LarguraSelo) / 2;
        foreach (var angulo in new[] { 90, 180, 270, 0 })
        {
            f.GirarCarimbo();
            var caixa = CarimboAprovado.Caixa(f.LarguraSelo, angulo);
            Assert.Equal(angulo, f.ParaPdf().RotacaoCarimbo);
            Assert.Equal(centroX, f.X + caixa.Largura / 2, 6);
            Assert.Equal(centroY, f.Y + caixa.Altura / 2, 6);
        }
        var pequena = a.Folhas[1];
        pequena.TemCarimbo = true; pequena.X = 250; pequena.Y = 10;
        pequena.GirarCarimbo();
        var m = pequena.ParaPdf();
        Assert.Equal(165, m.LarguraCarimbo, 6);
        Assert.Equal(0, m.Y);
        Assert.True(m.X + CarimboAprovado.AlturaPara(m.LarguraCarimbo) <= 400);
        pequena.Desfazer();
        Assert.Equal(165 * 1024d / 850, pequena.ParaPdf().LarguraCarimbo, 6);
    }

    [Theory]
    [InlineData(90)]
    [InlineData(270)]
    public void Alcas_do_carimbo_em_pe_seguem_a_largura_visivel_e_respeitam_a_altura(int giro)
    {
        var direita = 120 + CarimboAprovado.AlturaPara(300);
        var (x, largura) = MarcasAprovacao.RedimensionarCarimbo(true, 120, 80, 300, -40, 900, 900, 300, giro);
        Assert.Equal(80, x, 6);
        Assert.Equal(direita, x + CarimboAprovado.AlturaPara(largura), 6);
        (x, largura) = MarcasAprovacao.RedimensionarCarimbo(false, 120, 80, 300, 200, 900, 420, 300, giro);
        Assert.Equal((120d, 340d), (x, largura));
        var pdf = MarcasAprovacao.CarimboEmPontos(1000, 1000, 400, 450, 250, giro);
        Assert.Equal(400 - CarimboAprovado.AlturaPara(250), pdf.X, 6);
        Assert.Equal(200, pdf.Y);
    }

    [Fact]
    public void Primeira_com_observacoes_pode_ser_uma_folha_adiante_ainda_sem_posicao()
    {
        var a = new PranchaAprovacao("A.pdf", [], "42/2026", [(800, 600), (800, 600), (800, 600)]);
        var lote = new LoteAprovacao([a]);
        lote.Folhas[1].Escolhidas = [new("Escolhida e ainda sem posição.", "")];
        lote.Folhas[2].Escolhidas = [new("Outra nota.", "")];
        Assert.Same(lote.Folhas[1], lote.PrimeiraComNotas(lote.Folhas[0]));
        Assert.Same(lote.Folhas[1], lote.PrimeiraComNotas(lote.Folhas[2]));
        Assert.Null(lote.PrimeiraComNotas(lote.Folhas[1]));
    }

    [Fact]
    public void Arraste_move_a_marca_pelo_deslocamento_do_ponteiro()
    {
        var arraste = new ArrasteMarca();
        arraste.Iniciar(100, 200, 150, 230);
        var nova = arraste.Mover(190, 300, Folha, Folha, 50, 40);
        Assert.Equal((140d, 270d), nova);
        Assert.True(arraste.Moveu);
    }

    [Fact]
    public void Pequeno_tremor_continua_sendo_clique()
    {
        var arraste = new ArrasteMarca();
        arraste.Iniciar(100, 200, 150, 230);
        Assert.Null(arraste.Mover(152, 232, Folha, Folha, 50, 40));
        Assert.False(arraste.Moveu);
        arraste.Encerrar();
        Assert.Null(arraste.Mover(400, 400, Folha, Folha, 50, 40));
    }

    [Fact]
    public void Depois_de_passar_o_limiar_o_arraste_acompanha_mesmo_ao_voltar_perto_do_inicio()
    {
        var arraste = new ArrasteMarca();
        arraste.Iniciar(100, 200, 150, 230);
        Assert.NotNull(arraste.Mover(170, 230, Folha, Folha, 50, 40));
        Assert.Equal((101d, 200d), arraste.Mover(151, 230, Folha, Folha, 50, 40));
    }

    [Theory]
    [InlineData(-500, -500, 0, 0)]
    [InlineData(5000, 5000, 950, 960)]
    public void Arraste_mantem_a_marca_inteira_na_folha(double px, double py, double x, double y)
    {
        var arraste = new ArrasteMarca();
        arraste.Iniciar(100, 200, 150, 230);
        Assert.Equal((x, y), arraste.Mover(px, py, Folha, Folha, 50, 40));
    }

    [Fact]
    public void Acerta_so_dentro_da_marca()
    {
        Assert.True(MarcasAprovacao.Contem(10, 10, 100, 50, 60, 30));
        Assert.False(MarcasAprovacao.Contem(10, 10, 100, 50, 5, 30));
        Assert.False(MarcasAprovacao.Contem(10, 10, 0, 0, 10, 10)); // marca ainda sem tamanho (não medida)
    }

    [Fact]
    public void Reescolha_abre_com_as_atuais_marcadas_e_substitui_o_bloco()
    {
        var personalizada = new ObservacaoPrancha("Observação do analista.", "");
        var itens = ObservacaoPrancha.Predefinidas.Append(personalizada).ToList();
        var atuais = new[] { ObservacaoPrancha.Predefinidas[1], personalizada };
        var marcadas = MarcasAprovacao.Marcadas(itens, atuais);
        Assert.Equal([1, itens.Count - 1], marcadas.Select((m, i) => (m, i)).Where(t => t.m).Select(t => t.i));

        marcadas[1] = false;
        marcadas[3] = true;
        var nova = new ObservacaoPrancha("Nova observação.", "(Ref.)");
        var escolha = MarcasAprovacao.Reescolher(itens, marcadas, nova);
        Assert.Equal([ObservacaoPrancha.Predefinidas[3], personalizada, nova], escolha);
    }

    [Fact]
    public void Reescolha_nao_repete_observacao_ja_marcada()
    {
        var itens = ObservacaoPrancha.Predefinidas.ToList();
        var marcadas = new bool[itens.Count];
        marcadas[0] = true;
        var escolha = MarcasAprovacao.Reescolher(itens, marcadas, itens[0] with { });
        Assert.Single(escolha);
    }

    [Fact]
    public void Bloco_reescolhido_mais_alto_so_sobe_o_necessario()
    {
        // Mesmo lugar quando cabe; quando o bloco novo passaria do pé da folha, sobe só até caber.
        Assert.Equal((300d, 600d), MarcasAprovacao.Limitar(300, 600, Folha, Folha, 420, 200));
        Assert.Equal((300d, 500d), MarcasAprovacao.Limitar(300, 600, Folha, Folha, 420, 500));
    }

    [Fact]
    public void Posicao_da_tela_vira_pontos_do_pdf()
    {
        var (x, y) = MarcasAprovacao.CarimboEmPontos(400, 200, 842, 595);
        Assert.Equal(300, x, 6);
        Assert.Equal(150, y, 6);
        var bloco = MarcasAprovacao.NotasEmPontos(400, 200, 842, 595);
        Assert.Equal(300, bloco.X, 6);
        Assert.Equal(150, bloco.Y, 6);
        Assert.Equal(315, bloco.Largura, 6);
        Assert.Equal(445, bloco.Altura, 6);
        // Fora da página (folha menor que a tela): encosta na borda sem deixar o carimbo ou o bloco sair.
        Assert.Equal(842 - CarimboAprovado.LarguraPt, MarcasAprovacao.CarimboEmPontos(5000, 0, 842, 595).X, 6);
        Assert.Equal(842 - 315, MarcasAprovacao.NotasEmPontos(5000, 0, 842, 595).X, 6);
    }

    [Fact]
    public void Pdf_sai_com_o_carimbo_e_as_observacoes_na_posicao_final_do_arraste()
    {
        var quando = new DateTimeOffset(2031, 3, 10, 13, 38, 45, TimeSpan.FromHours(-3));
        using var pasta = Ambiente.PastaDeTeste("carimbo-arrastado");
        using var c = CertificadoDigital.AbrirArquivo(AssinaturaFicticia.GravarPfx(pasta,
            AssinaturaFicticia.Pfx(de: quando.AddDays(-1), ate: quando.AddYears(1))), AssinaturaFicticia.Senha);
        var original = AssinaturaFicticia.Pdf(1, comLinha: false).Bytes;
        var pagina = Assert.Single(CarimboAprovado.DimensoesVisiveis(original));
        double larguraTela = pagina.Largura * MarcasAprovacao.DipPorPonto, alturaTela = pagina.Altura * MarcasAprovacao.DipPorPonto;

        // Carimbo posto em (20, 20) e arrastado; observações postas no alto e arrastadas para baixo.
        var carimbo = new ArrasteMarca();
        carimbo.Iniciar(20, 20, 30, 30);
        var (cx, cy) = carimbo.Mover(330, 430, larguraTela, alturaTela,
            CarimboAprovado.LarguraPt * MarcasAprovacao.DipPorPonto, CarimboAprovado.AlturaPt * MarcasAprovacao.DipPorPonto)!.Value;
        var notas = new ArrasteMarca();
        notas.Iniciar(20, 20, 40, 40);
        var (nx, ny) = notas.Mover(140, 840, larguraTela, alturaTela, MarcasAprovacao.LarguraNotas(larguraTela), 200)!.Value;

        var selo = MarcasAprovacao.CarimboEmPontos(cx, cy, pagina.Largura, pagina.Altura);
        var bloco = MarcasAprovacao.NotasEmPontos(nx, ny, pagina.Largura, pagina.Altura);
        Assert.Equal(240, selo.X, 6);
        Assert.Equal(315, selo.Y, 6);
        Assert.Equal(90, bloco.X, 6);
        Assert.Equal(615, bloco.Y, 6);
        var desenhada = CarimboAprovado.Desenhar(original, 0, selo.X, selo.Y, "TESTE-42", c, quando,
            [new ObservacaoPrancha("Nota arrastada.", "")], new PdfSharp.Drawing.XRect(bloco.X, bloco.Y, bloco.Largura, bloco.Altura),
            mostrarCertificado: true, matricula: "969744");
        var assinado = CarimboAprovado.Assinar(desenhada, 0, c, quando);

        using var pdf = UglyToad.PdfPig.PdfDocument.Open(assinado.Pdf);
        var palavras = pdf.GetPage(1).GetWords().ToList();
        var peticao = Assert.Single(palavras, p => p.Text == "TESTE-42").BoundingBox;
        Assert.InRange(peticao.Left, selo.X, selo.X + CarimboAprovado.LarguraPt);
        Assert.InRange(pagina.Altura - peticao.Top, selo.Y, selo.Y + CarimboAprovado.AlturaPt);
        // Observações centralizadas na largura do bloco.
        var titulo = Assert.Single(palavras, p => p.Text == "OBSERVAÇÕES:").BoundingBox;
        Assert.Equal(bloco.X + bloco.Largura / 2, (titulo.Left + titulo.Right) / 2, 1.5);
        Assert.InRange(pagina.Altura - titulo.Top, bloco.Y, bloco.Y + 12);

        // O visto do analista (titular e data da assinatura) fica no campo "Analista Técnico" do carimbo: na arte normalizada para
        // 1024 de largura, de (548, 510) a (960, 658), à direita da divisória e acima do sublinhado.
        var escala = CarimboAprovado.LarguraPt / 1024;
        double vistoX = selo.X + 548 * escala, vistoY = selo.Y + 510 * escala, vistoL = 412 * escala, vistoA = 148 * escala;
        // (A prancha fictícia já traz o nome do titular fora do carimbo: só contam as palavras dentro do carimbo.)
        var noCarimbo = palavras.Where(p => p.BoundingBox.Left >= selo.X && p.BoundingBox.Right <= selo.X + CarimboAprovado.LarguraPt
            && pagina.Altura - p.BoundingBox.Top >= selo.Y && pagina.Altura - p.BoundingBox.Bottom <= selo.Y + CarimboAprovado.AlturaPt).ToList();
        var visto = noCarimbo.Where(p => p.Text is "ASSINADO" or "DIGITALMENTE" or "POR" or "FULANO" or "EXEMPLO" or "(FICTICIO)" or "10/03/2031" or "MATRÍCULA" or "969744").ToList();
        foreach (var esperada in new[] { "ASSINADO", "POR", "FULANO", "(FICTICIO)", "10/03/2031", "MATRÍCULA", "969744" }) Assert.Contains(visto, p => p.Text == esperada);
        Assert.DoesNotContain(noCarimbo, p => p.Text.Contains("00000000000", StringComparison.Ordinal)); // sem o CPF do titular
        // Centralizado no campo: a linha "ASSINADO DIGITALMENTE POR" tem o meio no meio do campo.
        var rotulo = visto.Where(p => p.Text is "ASSINADO" or "DIGITALMENTE" or "POR").ToList();
        Assert.Equal(vistoX + vistoL / 2, (rotulo.Min(p => p.BoundingBox.Left) + rotulo.Max(p => p.BoundingBox.Right)) / 2, 1.0);
        foreach (var p in visto)
        {
            var b = p.BoundingBox;
            Assert.True(b.Left >= vistoX - .5 && b.Right <= vistoX + vistoL + .5
                && pagina.Altura - b.Top >= vistoY - .5 && pagina.Altura - b.Bottom <= vistoY + vistoA + .5,
                $"\"{p.Text}\" em ({b.Left:0.0}; {pagina.Altura - b.Top:0.0})–({b.Right:0.0}; {pagina.Altura - b.Bottom:0.0}), fora do visto " +
                $"({vistoX:0.0}; {vistoY:0.0})–({vistoX + vistoL:0.0}; {vistoY + vistoA:0.0})");
        }
    }

    [Fact]
    public void Carimbo_redimensionado_pela_lateral_mantem_a_proporcao_e_fica_na_folha()
    {
        const double padrao = 300;
        // Lateral direita: a esquerda fica parada.
        var (x, l) = MarcasAprovacao.RedimensionarCarimbo(false, 100, 100, padrao, 60, 2000, 2000, padrao);
        Assert.Equal((100d, 360d), (x, l));
        // Lateral esquerda: a direita fica parada.
        (x, l) = MarcasAprovacao.RedimensionarCarimbo(true, 100, 100, padrao, -60, 2000, 2000, padrao);
        Assert.Equal(40, x, 6); Assert.Equal(360, l, 6);
        // Limites de tamanho.
        Assert.Equal(padrao * MarcasAprovacao.EscalaMinimaCarimbo, MarcasAprovacao.RedimensionarCarimbo(false, 100, 100, padrao, -5000, 2000, 2000, padrao).Largura, 6);
        Assert.Equal(padrao * MarcasAprovacao.EscalaMaximaCarimbo, MarcasAprovacao.RedimensionarCarimbo(false, 100, 100, padrao, 5000, 9000, 9000, padrao).Largura, 6);
        // Não passa da borda direita, da esquerda, nem do pé da folha (a altura acompanha a largura).
        Assert.Equal(200, MarcasAprovacao.RedimensionarCarimbo(false, 800, 0, padrao, 400, 1000, 2000, padrao).Largura, 6);
        Assert.Equal((0d, 400d), MarcasAprovacao.RedimensionarCarimbo(true, 100, 0, padrao, -400, 2000, 2000, padrao));
        var alturaLivre = 250;
        var largura = MarcasAprovacao.RedimensionarCarimbo(false, 0, 1000 - alturaLivre, padrao, 400, 2000, 1000, padrao).Largura;
        Assert.Equal(alturaLivre, CarimboAprovado.AlturaPara(largura), 6);
    }

    [Fact]
    public void Carimbo_cabe_na_altura_exata_da_folha_pequena_na_tela_e_no_pdf()
    {
        const double dip = MarcasAprovacao.DipPorPonto;
        foreach (var altura in new[] { 54, 71, 76, 88, 108, 142, 143 })
        {
            var folha = new PranchaAprovacao("Pequena.pdf", [], "11/2099", [(300, altura)]).Folhas[0];
            folha.LarguraSelo = MarcasAprovacao.AjustarLarguraCarimbo(folha.LarguraSelo, folha.Largura * dip, altura * dip);
            var alturaSelo = CarimboAprovado.AlturaPara(folha.LarguraSelo);
            Assert.InRange(alturaSelo, altura * dip - 1e-8, altura * dip);
            folha.TemCarimbo = true;
            Assert.InRange(CarimboAprovado.AlturaPara(folha.ParaPdf().LarguraCarimbo), altura - 1e-8, altura);
        }
    }

    [Fact]
    public void Observacoes_mudam_so_de_largura_pela_lateral_e_ficam_na_folha()
    {
        // Direita: a esquerda fica parada; esquerda: a direita fica parada.
        Assert.Equal((100d, 300d), MarcasAprovacao.RedimensionarNotas(false, 100, 420, -120, 2000));
        Assert.Equal((220d, 300d), MarcasAprovacao.RedimensionarNotas(true, 100, 420, 120, 2000));
        // Nunca abaixo do mínimo nem além das bordas da folha.
        Assert.Equal(MarcasAprovacao.LarguraMinimaNotasDip, MarcasAprovacao.RedimensionarNotas(false, 100, 420, -5000, 2000).Largura);
        Assert.Equal(900, MarcasAprovacao.RedimensionarNotas(false, 100, 420, 5000, 1000).Largura);
        Assert.Equal((0d, 520d), MarcasAprovacao.RedimensionarNotas(true, 100, 420, -5000, 1000));
        // A largura escolhida vai para o PDF, em pontos.
        Assert.Equal(300 / MarcasAprovacao.DipPorPonto, MarcasAprovacao.NotasEmPontos(0, 0, 842, 595, 300).Largura, 6);
    }

    [Fact]
    public void Observacoes_mais_estreitas_mantem_a_letra_e_ficam_mais_altas()
    {
        AssinaturaPdf.PrepararFontes();
        var itens = ObservacaoPrancha.Predefinidas.Take(3).ToList();
        double Altura(double largura)
        {
            using var doc = new PdfSharp.Pdf.PdfDocument();
            var pagina = doc.AddPage();
            using var g = PdfSharp.Drawing.XGraphics.FromPdfPage(pagina);
            return ObservacaoPrancha.Desenhar(g, new PdfSharp.Drawing.XRect(0, 0, largura, 2000), itens);
        }
        Assert.True(Altura(200) > Altura(315));
    }

    [Theory]
    [InlineData("\r\n", 12)]
    [InlineData("\n", 12)]
    [InlineData("\r", 12)]
    [InlineData("\r\n\r\n", 24)]
    public void Observacao_preserva_as_quebras_de_linha_digitadas_no_pdf(string quebra, int distancia)
    {
        var (dados, altura) = DesenharNota("Primeira" + quebra + "Segunda");
        using var pdf = UglyToad.PdfPig.PdfDocument.Open(dados);
        var palavras = pdf.GetPage(1).GetWords().ToList();
        double Base(string palavra) => Assert.Single(palavras, p => p.Text == palavra).Letters[0].StartBaseLine.Y;
        Assert.Equal(distancia, Base("Primeira") - Base("Segunda"), 4);
        Assert.Equal(DesenharNota("Primeira Segunda").Altura + distancia, altura, 4);
    }

    [Fact]
    public void Estreitar_observacao_com_identificador_longo_preserva_todos_os_caracteres_sem_reduzir_a_letra()
    {
        var identificador = new string('X', 48);
        var (dados, altura) = DesenharNota(identificador);
        using var pdf = UglyToad.PdfPig.PdfDocument.Open(dados);
        var letras = pdf.GetPage(1).Letters.Where(l => l.Value == "X").ToArray();
        Assert.Equal(identificador.Length, letras.Length);
        Assert.True(letras.Select(l => l.StartBaseLine.Y).Distinct().Count() > 1);
        Assert.All(letras, l =>
        {
            Assert.Equal(9, l.PointSize, 3);
            Assert.InRange(l.StartBaseLine.X, 20, 170);
            Assert.InRange(l.EndBaseLine.X, 20, 170);
        });
        Assert.True(altura > DesenharNota("Curta").Altura);
    }

    static (byte[] Dados, double Altura) DesenharNota(string texto)
    {
        AssinaturaPdf.PrepararFontes();
        using var doc = new PdfSharp.Pdf.PdfDocument();
        var pagina = doc.AddPage();
        var largura = MarcasAprovacao.LarguraMinimaNotasDip / MarcasAprovacao.DipPorPonto;
        double altura;
        using (var g = PdfSharp.Drawing.XGraphics.FromPdfPage(pagina))
            altura = ObservacaoPrancha.Desenhar(g, new PdfSharp.Drawing.XRect(20, 20, largura, 400), [new(texto, "")]);
        using var dados = new MemoryStream();
        doc.Save(dados);
        return (dados.ToArray(), altura);
    }

    [Fact]
    public void Novas_observacoes_padrao_estao_na_lista()
    {
        Assert.Contains(ObservacaoPrancha.Predefinidas, o => o.Texto.Contains("movimentação de terra") && o.Referencia.Contains("4.177/2022"));
        Assert.Contains(ObservacaoPrancha.Predefinidas, o => o.Texto.Contains("desmembramento da área original"));
        Assert.Contains(ObservacaoPrancha.Predefinidas, o => o.Texto.StartsWith("A área demarcada não caracteriza loteamento") && o.Referencia.Contains("Art. 82"));
    }

    [Fact]
    public void Lateral_do_carimbo_sob_o_ponteiro()
    {
        Assert.True(MarcasAprovacao.LateralEm(100, 100, 300, 200, 103, 150, 7));
        Assert.False(MarcasAprovacao.LateralEm(100, 100, 300, 200, 396, 150, 7));
        Assert.Null(MarcasAprovacao.LateralEm(100, 100, 300, 200, 250, 150, 7)); // meio: mover
        Assert.Null(MarcasAprovacao.LateralEm(100, 100, 300, 200, 100, 320, 7)); // abaixo do carimbo
    }

    [Fact]
    public void Carimbo_redimensionado_leva_peticao_e_visto_com_a_data_na_mesma_proporcao()
    {
        var quando = new DateTimeOffset(2031, 3, 10, 13, 38, 45, TimeSpan.FromHours(-3));
        using var pasta = Ambiente.PastaDeTeste("carimbo-redimensionado");
        using var c = CertificadoDigital.AbrirArquivo(AssinaturaFicticia.GravarPfx(pasta,
            AssinaturaFicticia.Pfx(de: quando.AddDays(-1), ate: quando.AddYears(1))), AssinaturaFicticia.Senha);
        var original = AssinaturaFicticia.Pdf(1, comLinha: false).Bytes;
        var pagina = Assert.Single(CarimboAprovado.DimensoesVisiveis(original));
        (double Peticao, double Ano, double Rotulo) Tamanhos(double largura)
        {
            var desenhada = CarimboAprovado.Desenhar(original, 0, 20, 20, "TESTE-42", c, quando, mostrarCertificado: true, largura: largura);
            using var pdf = UglyToad.PdfPig.PdfDocument.Open(desenhada);
            var palavras = pdf.GetPage(1).GetWords().Where(p => p.BoundingBox.Left >= 20 && p.BoundingBox.Right <= 20 + largura
                && pagina.Altura - p.BoundingBox.Top >= 20 && pagina.Altura - p.BoundingBox.Bottom <= 20 + CarimboAprovado.AlturaPara(largura)).ToList();
            double Tamanho(string texto) => Assert.Single(palavras, p => p.Text == texto).Letters[0].PointSize;
            // 2026-12-07: os campos de data da arte ficam em branco; a data que escala é a do visto.
            Assert.DoesNotContain(palavras, p => p.Text == "2031");
            return (Tamanho("TESTE-42"), Tamanho("10/03/2031"), Tamanho("ASSINADO"));
        }
        var normal = Tamanhos(CarimboAprovado.LarguraPt);
        var maior = Tamanhos(CarimboAprovado.LarguraPt * 1.5);
        var menor = Tamanhos(CarimboAprovado.LarguraPt * 0.6);
        Assert.Equal(1.5, maior.Peticao / normal.Peticao, 2);
        Assert.Equal(1.5, maior.Ano / normal.Ano, 2);
        Assert.Equal(1.5, maior.Rotulo / normal.Rotulo, 2);
        Assert.Equal(0.6, menor.Peticao / normal.Peticao, 2);
        Assert.Equal(0.6, menor.Ano / normal.Ano, 2);
        Assert.Equal(0.6, menor.Rotulo / normal.Rotulo, 2);
    }

    [Theory]
    [InlineData("NOME FICTICIO MUITO COMPRIDO DA FAMILIA DE TESTES LONGUISSIMOS", "123456")]
    [InlineData("FAMILIAFICTICIADEUMTESTEMUITOMUITOLONGO", "12345678-123456789012345678901234567890")]
    public void Visto_com_nome_ou_matricula_longos_fica_dentro_do_campo(string titular, string matricula)
    {
        AssinaturaPdf.PrepararFontes();
        using var doc = new PdfSharp.Pdf.PdfDocument();
        var pagina = doc.AddPage();
        var escala = CarimboAprovado.LarguraPt / 1024;
        var campo = new PdfSharp.Drawing.XRect(40, 40, 412 * escala, 148 * escala);
        var quando = new DateTimeOffset(2031, 3, 10, 13, 38, 45, TimeSpan.FromHours(-3));
        using (var g = PdfSharp.Drawing.XGraphics.FromPdfPage(pagina))
            CarimboAprovado.DesenharVisto(g, campo, titular, quando, matricula);
        using var dados = new MemoryStream();
        doc.Save(dados);
        using var pdf = UglyToad.PdfPig.PdfDocument.Open(dados.ToArray());
        var p = pdf.GetPage(1);
        Assert.Contains(titular.Replace(" ", ""), p.Text.Replace(" ", ""));
        Assert.Contains(matricula, p.Text);
        Assert.Contains("10/03/2031", p.Text);
        foreach (var palavra in p.GetWords())
        {
            var caixa = palavra.BoundingBox;
            Assert.InRange(caixa.Left, campo.X - .1, campo.Right + .1);
            Assert.InRange(caixa.Right, campo.X - .1, campo.Right + .1);
            Assert.InRange(p.Height - caixa.Top, campo.Y - .1, campo.Bottom + .1);
            Assert.InRange(p.Height - caixa.Bottom, campo.Y - .1, campo.Bottom + .1);
        }
    }

    [Theory]
    [InlineData("969744", "MATRÍCULA 969744")]
    [InlineData("  matrícula 969744 ", "MATRÍCULA 969744")]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void Matricula_do_visto_ganha_o_rotulo_so_quando_falta(string? digitada, string? esperada) =>
        Assert.Equal(esperada, CarimboAprovado.MatriculaDoVisto(digitada));

    [Theory]
    [InlineData("FULANO DE TAL:12345678901", "FULANO DE TAL")]
    [InlineData("FULANO DE TAL", "FULANO DE TAL")]
    public void Nome_do_visto_vem_sem_o_cpf(string titular, string esperado) =>
        Assert.Equal(esperado, CarimboAprovado.NomeDoVisto(titular));
}
