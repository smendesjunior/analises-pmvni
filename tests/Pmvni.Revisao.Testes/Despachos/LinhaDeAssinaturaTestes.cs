using System.Globalization;
using Xunit;

namespace Pmvni.Revisao.Testes.DespachosTestes;

/// <summary>Todo despacho emitido sai com o fecho (data, linha de assinatura, responsável e cargo), porque a assinatura digital vai em cima
/// da linha "____". O modelo de Uso geral do kit termina no texto livre, sem fecho; o editor completa o fecho no lugar (2026-12-02).</summary>
public class LinhaDeAssinaturaTestes
{
    public static TheoryData<TipoDespacho> Tipos => new(RegistroModelos.TiposEmitidos);

    /// <summary>O despacho final de cada tipo, como a tela o deixa: os de formulário com todos os campos preenchidos.</summary>
    static (DespachoFinal Final, ModeloDespacho Modelo) Cena(string kit, TipoDespacho tipo)
    {
        var modelo = FormularioDespacho.IncluirModelos(RegistroModelos.Ler(kit), kit).Modelos.Single(m => m.Tipo == tipo);
        if (!FormularioDespacho.UsaFormulario(tipo)) return (PreenchimentoDocxTestes.Final(tipo, 2), modelo);
        var bytes = File.ReadAllBytes(modelo.Caminho);
        var info = PreenchimentoDocx.LerModelo(bytes, tipo);
        var textos = new TextosFixos(tipo, modelo.CaminhoRelativo, modelo.Sha256, []);
        var r = ConteudoDespacho.MontarEmBranco(tipo, info, new DateOnly(2099, 3, 10), "1000/2099", "Exemplo");
        foreach (var c in ConteudoDespacho.Previa(info, r, textos).SelectMany(p => p.TrechosOuTexto).Where(t => t.Faltando != null))
            Assert.True(ConteudoDespacho.AplicarEdicao(r, c.Chave!, c.Chave == "formulario:Texto" ? "Primeiro parágrafo.\nSegundo parágrafo." : "Valor fictício"));
        Assert.Empty(r.Faltando());
        return (r.Congelar(textos), modelo);
    }

    /// <summary>2026-12-02: a assinatura de todo tipo segue a de Correção (e Aprovação): a data à direita e, depois da linha, os mesmos
    /// parágrafos (nome em negrito, profissão, registro, matrícula e o espaço final), centralizados. Nada de [Responsável], [Cargo] ou REQUERENTE.</summary>
    [Theory]
    [MemberData(nameof(Tipos))]
    public void a_assinatura_de_todo_tipo_e_a_de_correcao(TipoDespacho tipo)
    {
        var kit = Ambiente.ExigirKit();
        var modelos = FormularioDespacho.IncluirModelos(RegistroModelos.Ler(kit), kit).Modelos;
        static List<ParagrafoModelo> Fecho(ModeloDespacho m)
        {
            var ps = PreenchimentoDocx.LerModelo(File.ReadAllBytes(m.Caminho), m.Tipo).Paragrafos.ToList();
            var linha = ps.FindLastIndex(p => p.Texto.Trim() is { Length: >= 10 } t && t.All(c => c == '_'));
            Assert.True(linha > 0);
            return ps.Skip(linha - 2).ToList();   // a data, o espaço, a linha e o que vem depois
        }
        var padrao = Fecho(modelos.Single(m => m.Tipo == TipoDespacho.Correcao));
        var fecho = Fecho(modelos.Single(m => m.Tipo == tipo));
        Assert.Equal(padrao.Select(p => (p.Negrito, p.Alinhamento, p.Texto.Trim().Length > 0)), fecho.Select(p => (p.Negrito, p.Alinhamento, p.Texto.Trim().Length > 0)));
        Assert.DoesNotContain(fecho, p => p.Texto.Contains("[Responsável]", StringComparison.Ordinal) || p.Texto.Contains("[Cargo]", StringComparison.Ordinal)
            || p.Texto.Trim() == "REQUERENTE");
    }

    [Theory]
    [MemberData(nameof(Tipos))]
    public void todo_tipo_tem_data_linha_responsavel_e_cargo_no_modelo_lido(TipoDespacho tipo)
    {
        var kit = Ambiente.ExigirKit();
        var modelo = FormularioDespacho.IncluirModelos(RegistroModelos.Ler(kit), kit).Modelos.Single(m => m.Tipo == tipo);
        var textos = PreenchimentoDocx.LerModelo(File.ReadAllBytes(modelo.Caminho), tipo).Paragrafos.Select(p => p.Texto.Trim()).ToList();
        var linha = textos.FindLastIndex(t => t.Length >= 10 && t.All(c => c == '_'));
        Assert.True(linha > 0, "o modelo lido de " + tipo + " não tem a linha de assinatura");
        Assert.Contains(textos.Take(linha), t => t.StartsWith("Venda Nova do Imigrante/ES,", StringComparison.Ordinal));
        Assert.Equal("", textos[linha - 1]);
        Assert.True(textos.Skip(linha + 1).Any(t => t.Length > 0), "falta quem assina abaixo da linha de " + tipo);
        if (FormularioDespacho.UsaFormulario(tipo))
            Assert.Contains("Data", PreenchimentoDocx.LerModelo(File.ReadAllBytes(modelo.Caminho), tipo).Formulario!.Campos);
    }

    [Theory]
    [MemberData(nameof(Tipos))]
    public void o_docx_gerado_passa_na_validacao_e_traz_a_linha_de_assinatura(TipoDespacho tipo)
    {
        var kit = Ambiente.ExigirKit();
        var (final, modelo) = Cena(kit, tipo);
        using var pasta = Ambiente.PastaDeTeste("linha-" + tipo);
        // Conversor que só registra o DOCX: a conferência do DOCX vem antes da conversão.
        byte[]? docx = null;
        var conv = new ConversorFalso(c => { docx = File.ReadAllBytes(c); return new ResultadoConversao(null, "teste", null); });
        var p = EmissaoDespacho.Preparar(final, modelo, Path.Combine(pasta.Caminho, "t"), conv, CancellationToken.None);
        Assert.Empty(p.Erros);
        Assert.NotNull(docx);
        var textos = PreenchimentoDocx.LerDocumento(docx!).Root!.Element(PreenchimentoDocx.W + "body")!.Elements(PreenchimentoDocx.W + "p")
            .Select(x => PreenchimentoDocx.Texto(x).Trim()).ToList();
        var linha = textos.FindLastIndex(t => t.Length >= 10 && t.All(c => c == '_'));
        Assert.True(linha > 0, "o DOCX de " + tipo + " saiu sem a linha de assinatura");
        Assert.Contains(textos.Take(linha), t => t.Contains(final.DataPorExtenso, StringComparison.Ordinal));
        Assert.DoesNotContain(textos, t => t.Contains("[Data]", StringComparison.Ordinal) || t.Contains("[Responsável]", StringComparison.Ordinal));
    }

    [Theory]
    [MemberData(nameof(Tipos))]
    public void pdf_com_titular_visivel_omite_so_o_nome_repetido_e_preserva_o_docx(TipoDespacho tipo)
    {
        var (final, modelo) = Cena(Ambiente.ExigirKit(), tipo);
        using var pasta = Ambiente.PastaDeTeste("nome-na-assinatura");
        byte[]? fonte = null;
        var conv = new ConversorFalso(c => { fonte = File.ReadAllBytes(c); return new ResultadoConversao(null, "teste", null); });

        static string[] Textos(byte[] bytes)
        {
            var w = PreenchimentoDocx.W;
            return PreenchimentoDocx.LerDocumento(bytes).Root!.Element(w + "body")!.Elements(w + "p")
                .Select(p => PreenchimentoDocx.Texto(p).Trim()).ToArray();
        }

        var semCertificado = EmissaoDespacho.Preparar(final, modelo, Path.Combine(pasta.Caminho, "original"), conv, CancellationToken.None);
        Assert.Empty(semCertificado.Erros);
        var original = Textos(semCertificado.Docx);
        var linha = Array.FindLastIndex(original, t => t.Length >= 10 && t.All(c => c == '_'));
        var nome = original.Skip(linha + 1).First(t => t.Length > 0);
        Assert.Equal(original, Textos(fonte!));

        var outro = EmissaoDespacho.Preparar(final, modelo, Path.Combine(pasta.Caminho, "outro"), conv,
            new AssinadorDeTeste("Outro Titular"), CancellationToken.None);
        Assert.Empty(outro.Erros);
        Assert.Equal(original, Textos(fonte!));

        var repetido = EmissaoDespacho.Preparar(final, modelo, Path.Combine(pasta.Caminho, "assinado"), conv,
            new AssinadorDeTeste(nome.ToLowerInvariant() + ":00000000000"), CancellationToken.None);
        Assert.Empty(repetido.Erros);
        Assert.Equal(original, Textos(repetido.Docx));
        Assert.Equal(original.Where((_, i) => i != Array.IndexOf(original, nome, linha + 1)), Textos(fonte!));
    }

    private sealed class AssinadorDeTeste(string titular) : IAssinadorPdf
    {
        public string TitularVisivel => titular;
        public PdfAssinado Assinar(byte[] pdf, byte[] docx, CancellationToken ct) => throw new InvalidOperationException();
    }

    /// <summary>Os cinco tipos convertidos pelo LibreOffice real e assinados: a linha é achada no PDF e a assinatura fica na página do fecho.</summary>
    [FatoComLibreOffice]
    public void os_cinco_tipos_sao_assinados_no_pdf_do_libreoffice()
    {
        var kit = Ambiente.ExigirKit();
        var raiz = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".pmvni-fid", "lg-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(raiz);
        try
        {
            var conv = new ConversorLibreOffice(ConversorLibreOffice.Localizar(), TimeSpan.FromMinutes(4), Path.Combine(raiz, "lo"));
            var agora = DateTimeOffset.Now;
            using var c = CertificadoDigital.AbrirArquivo(AssinaturaFicticia.GravarPfx(raiz, AssinaturaFicticia.Pfx()), AssinaturaFicticia.Senha);
            foreach (var tipo in RegistroModelos.TiposEmitidos)
            {
                var (final, modelo) = Cena(kit, tipo);
                var p = EmissaoDespacho.Preparar(final, modelo, Path.Combine(raiz, tipo.ToString()), conv, new AssinadorComCertificado(c, () => agora), CancellationToken.None);
                Assert.True(p.Erros.Count == 0, tipo + ": " + string.Join(" | ", p.Erros));
                Assert.True(p.Pdf is not null, p.MensagemSemPdf);
                Assert.Equal(p.Paginas!.Value - 1, p.Assinatura!.Local.Pagina);
                Assert.InRange(p.Assinatura.Local.LarguraPt, 200, 300);
                if (Environment.GetEnvironmentVariable("PMVNI_TESTES_GUARDAR_PDF") is { Length: > 0 } guardar && Directory.Exists(guardar))
                    File.WriteAllBytes(Path.Combine(guardar, "assinado-" + tipo.ToString().ToLower(CultureInfo.InvariantCulture) + ".pdf"), p.Pdf!);
            }
        }
        finally
        {
            try { Directory.Delete(raiz, true); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
    }
}
