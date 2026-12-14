using Pmvni.Legislacao.Testes.Ficticios;
using Xunit;

namespace Pmvni.Legislacao.Testes;

public sealed class ConcorrenciaELeituraTestes
{
    [Fact]
    public async Task Trecho_pdf_respeita_posicao_e_limite_na_leitura_assincrona()
    {
        using var c = new Cenario("trecho-assincrono");
        var servidor = new ServidorLegislacao();
        var pdf = c.Original(Cenario.Lei);
        var resposta = servidor.Responder("GET", servidor.RegistrarPdf(pdf), "bytes=7-18");
        using var fluxo = resposta!.AbrirCorpo!();
        var esperado = File.ReadAllBytes(pdf)[7..19];
        Assert.False(fluxo.CanWrite);
        Assert.Equal(12, fluxo.Length);
        Assert.Equal(2, fluxo.Seek(2, SeekOrigin.Current));
        var buffer = new byte[20];
        Assert.Equal(10, await fluxo.ReadAsync(buffer.AsMemory()));
        Assert.Equal(esperado[2..], buffer[..10]);
        Assert.Equal(0, await fluxo.ReadAsync(buffer.AsMemory()));
        Assert.Equal(11, fluxo.Seek(-1, SeekOrigin.End));
        Assert.Equal(esperado[^1], fluxo.ReadByte());
        Assert.Throws<IOException>(() => fluxo.Seek(-13, SeekOrigin.End));
        Assert.Throws<NotSupportedException>(() => fluxo.SetLength(1));
        Assert.Throws<NotSupportedException>(() => fluxo.Write(buffer, 0, 1));
        fluxo.Flush();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Segunda_janela_nao_confirma_pdf_ja_publicado(bool substitui)
    {
        using var c = new Cenario("duas-janelas");
        var primeiro = c.Anexar(Cenario.Lei);
        var outra = c.Novo();
        var entrada = outra.Preparar(c.Original(Cenario.Lei2), substitui ? primeiro.Id : null);
        var extraido = c.Extrair(entrada.Caminho);
        var novo = c.Anexar(Cenario.Lei2);
        Assert.Throws<AnexoRecusadoException>(() => substitui
            ? outra.ConfirmarSubstituicao(primeiro.Id, entrada, extraido)
            : outra.Confirmar(entrada, extraido));
        Assert.False(File.Exists(entrada.Caminho));
        Assert.Equal(new[] { primeiro.Id, novo.Id }.Order(), outra.Listar().Select(a => a.Id).Order());
        Assert.Equal(primeiro.Sha256, outra.Listar().Single(a => a.Id == primeiro.Id).Sha256);
    }

    [Fact]
    public void Falha_na_gravacao_do_catalogo_preserva_pdf_e_indice_na_substituicao()
    {
        using var c = new Cenario("falha-substituicao");
        var original = c.Anexar(Cenario.Lei);
        var antes = c.ArquivosDaPasta();
        var entrada = c.Acervo.Preparar(c.Original(Cenario.Lei2), original.Id);
        var extraido = c.Extrair(entrada.Caminho);
        c.Acervo.AntesDeTrocarCatalogo = () => throw new IOException("disco indisponível");
        Assert.Throws<IOException>(() => c.Acervo.ConfirmarSubstituicao(original.Id, entrada, extraido));
        c.Acervo.Descartar(entrada);
        Assert.Equal(antes, c.ArquivosDaPasta());
        Assert.Equal(original.Sha256, Assert.Single(c.Novo().Listar()).Sha256);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Copia_em_uso_e_marca_indisponivel_preservam_a_lei_sem_recuperar_orfa(bool substituir)
    {
        using var c = new Cenario("marca-indisponivel");
        var lei = c.Anexar(Cenario.Lei);
        c.Acervo.DefinirResumo(lei.Id, "Art. 1º", "Resumo de teste");
        var original = Cenario.Marca.De(c.Original(Cenario.Lei));
        var catalogo = Path.Combine(c.Dados, "catalogo.json");
        var antes = File.ReadAllBytes(catalogo);
        var arquivos = c.ArquivosDaPasta();
        var pdf = c.Acervo.CaminhoPdf(lei.Id)!;
        var marca = Directory.CreateDirectory(Path.Combine(c.Dados, lei.Sha256 + ".excluir"));
        using (File.OpenRead(pdf))
        {
            void Alterar()
            {
                if (!substituir) { c.Acervo.Excluir(lei.Id); return; }
                var entrada = c.Acervo.Preparar(c.Original(Cenario.Lei2), lei.Id);
                try { c.Acervo.ConfirmarSubstituicao(lei.Id, entrada, c.Extrair(entrada.Caminho)); }
                finally { c.Acervo.Descartar(entrada); }
            }
            var erro = Assert.Throws<InvalidOperationException>(Alterar);
            Assert.Contains("A lei foi mantida", erro.Message);
            Assert.Equal(antes, File.ReadAllBytes(catalogo));
            Assert.Equal(arquivos, c.ArquivosDaPasta());
            Assert.True(File.Exists(pdf));
        }
        marca.Delete();
        var reaberto = c.Novo();
        var mantida = Assert.Single(reaberto.Listar());
        Assert.Equal((lei.Id, lei.Sha256, lei.Titulo), (mantida.Id, mantida.Sha256, mantida.Titulo));
        Assert.Equal(EstadoAnexo.Pronto, reaberto.Estado(lei.Id));
        Assert.Equal("Resumo de teste", reaberto.Resumos(lei.Id)["Art. 1º"]);
        Assert.Empty(reaberto.Avisos);
        Assert.Null(reaberto.Excluir(lei.Id));
        Assert.Empty(c.Novo().Listar());
        Assert.Equal(original, Cenario.Marca.De(c.Original(Cenario.Lei)));
    }

    [Fact]
    public void Falha_ao_trocar_catalogo_retira_marca_de_exclusao_e_mantem_copia()
    {
        using var c = new Cenario("cancelar-exclusao");
        var lei = c.Anexar(Cenario.Lei);
        var marca = Path.Combine(c.Dados, lei.Sha256 + ".excluir");
        c.Acervo.AntesDeTrocarCatalogo = () =>
        {
            Assert.True(File.Exists(marca));
            throw new IOException("Gravação interrompida");
        };
        Assert.Throws<IOException>(() => c.Acervo.Excluir(lei.Id));
        Assert.False(File.Exists(marca));
        Assert.Equal(EstadoAnexo.Pronto, c.Novo().Estado(lei.Id));
    }

    [Fact]
    public void Erro_ao_instalar_indice_desfaz_a_copia_da_entrada()
    {
        using var c = new Cenario("falha-indice");
        var entrada = c.Acervo.Preparar(c.Original(Cenario.Lei));
        var extraido = c.Extrair(entrada.Caminho);
        var original = Cenario.Marca.De(c.Original(Cenario.Lei));
        Directory.CreateDirectory(Path.Combine(c.Dados, entrada.Sha256 + ".texto.json.gz"));
        var erro = Record.Exception(() => c.Acervo.Confirmar(entrada, extraido));
        Assert.True(erro is IOException or UnauthorizedAccessException, erro?.ToString());
        Assert.Empty(c.Novo().Listar());
        Assert.False(File.Exists(Path.Combine(c.Dados, entrada.Sha256 + ".pdf")));
        Assert.Equal(original, Cenario.Marca.De(c.Original(Cenario.Lei)));
    }

    [Fact]
    public void Leitor_abre_pdf_e_texto_mesmo_com_cache_de_figuras_e_resumos_danificados()
    {
        using var c = new Cenario("cache-danificado");
        var lei = c.Anexar(Cenario.Lei);
        File.WriteAllBytes(Path.Combine(c.Dados, lei.Sha256 + ".figuras.json.gz"), [1, 2, 3, 4]);
        File.WriteAllText(Path.Combine(c.Dados, lei.Id + ".resumos.json"), "{");
        Assert.Null(c.Acervo.Figuras(lei.Id));
        Assert.Empty(c.Acervo.Resumos(lei.Id));
        Assert.NotNull(c.Acervo.TextoPorPagina(lei.Id));
        Assert.True(File.Exists(c.Acervo.CaminhoPdf(lei.Id)));
    }

    [Fact]
    public void Leitor_preserva_secao_e_subsecao_com_os_titulos()
    {
        var blocos = LeituraPadronizada.Estruturar(["SEÇÃO I - Do projeto\nSUBSEÇÃO II - Da planta\nArt. 1º Planta assinada."]);
        Assert.Contains(blocos, b => b is { Tipo: TipoBlocoLei.Secao, Rotulo: "SEÇÃO I", Texto: "Do projeto" });
        Assert.Contains(blocos, b => b is { Tipo: TipoBlocoLei.Subsecao, Rotulo: "SUBSEÇÃO II", Texto: "Da planta" });
    }
}
