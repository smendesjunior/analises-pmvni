using Pmvni.Legislacao.Testes.Ficticios;
using Xunit;

namespace Pmvni.Legislacao.Testes;

public sealed class ConcorrenciaELeituraTestes
{
    [Fact]
    public void Consulta_nao_usa_indice_sem_copia_nem_lei_sem_texto_e_respeita_cancelamento()
    {
        using var c = new Cenario("consulta-versoes");
        var lei = c.Anexar(Cenario.Lei);
        var sem = c.Anexar(Cenario.Nt);
        c.Anexar(Cenario.Digitalizada);
        File.Delete(c.Acervo.CaminhoPdf(sem.Id)!);
        var item = Assert.Single(c.Acervo.TextosParaConsulta(default));
        Assert.Equal(lei.Titulo, item.Lei);
        Assert.Equal(c.Acervo.TextoPorPagina(lei.Id), item.Paginas);
        Assert.Null(c.Acervo.TextoDaVersao(sem));
        Assert.Null(c.Acervo.TextoDaVersao(lei with { Paginas = lei.Paginas + 1 }));
        Assert.ThrowsAny<OperationCanceledException>(() => c.Acervo.TextosParaConsulta(new CancellationToken(true)).ToList());
        c.Anexar(Cenario.Federal);
        using var cancelar = new CancellationTokenSource();
        using var it = c.Acervo.TextosParaConsulta(cancelar.Token).GetEnumerator();
        Assert.True(it.MoveNext());
        cancelar.Cancel();
        Assert.ThrowsAny<OperationCanceledException>(() => it.MoveNext());
    }

    [Fact]
    public void Consulta_nao_combina_titulo_e_texto_de_versoes_diferentes()
    {
        using var c = new Cenario("consulta-substituida");
        c.Anexar(Cenario.Lei);
        c.Anexar(Cenario.Nt);
        var segunda = c.Acervo.Listar()[1];
        using var it = c.Acervo.TextosParaConsulta(default).GetEnumerator();
        Assert.True(it.MoveNext());
        var outra = c.Novo();
        var entrada = outra.Preparar(c.Original(Cenario.Federal), segunda.Id);
        outra.ConfirmarSubstituicao(segunda.Id, entrada, c.Extrair(entrada.Caminho));
        Assert.False(it.MoveNext());
        Assert.Null(c.Acervo.TextoDaVersao(segunda));
        Assert.Null(c.Acervo.Figuras(segunda.Id, segunda.Sha256));
        Assert.Null(c.Acervo.CaminhoPdf(segunda.Id, segunda.Sha256));
        Assert.Equal(2, c.Acervo.TextosParaConsulta(default).Count());
    }

    [Fact]
    public void Confirmacoes_antigas_de_exclusao_resumo_ou_selecao_nao_alteram_lei_substituida()
    {
        using var c = new Cenario("lei-versao");
        var lei = c.Anexar(Cenario.Lei);
        var outra = c.Novo();
        var entrada = c.Acervo.Preparar(c.Original(Cenario.Lei2), lei.Id);
        var nova = c.Acervo.ConfirmarSubstituicao(lei.Id, entrada, c.Extrair(entrada.Caminho));
        Assert.Throws<InvalidOperationException>(() => outra.Excluir(lei.Id, lei.Sha256));
        Assert.Throws<InvalidOperationException>(() => outra.DefinirResumo(lei.Id, "1", "Antigo", lei.Sha256));
        Assert.Throws<AnexoRecusadoException>(() => outra.Preparar(c.Original(Cenario.Nt), lei.Id, shaEsperado: lei.Sha256));
        Assert.Empty(outra.Resumos(lei.Id));
        Assert.Equal(nova.Sha256, Assert.Single(outra.Listar()).Sha256);
    }

    [Fact]
    public void Duas_janelas_preservam_edicoes_de_artigos_diferentes_e_recusam_conflito_no_mesmo()
    {
        using var c = new Cenario("resumo-versao");
        var lei = c.Anexar(Cenario.Lei);
        var outra = c.Novo();
        c.Acervo.DefinirResumo(lei.Id, "1", "Antes", lei.Sha256);
        outra.DefinirResumo(lei.Id, "1", "Atual", lei.Sha256, "Antes");
        c.Acervo.DefinirResumo(lei.Id, "2", "Outro", lei.Sha256);
        Assert.Throws<InvalidOperationException>(() => c.Acervo.DefinirResumo(lei.Id, "1", "Antigo", lei.Sha256, "Antes"));
        Assert.Throws<InvalidOperationException>(() => c.Acervo.DefinirResumo(lei.Id, "1", null, lei.Sha256, "Antes"));
        outra.DefinirResumo(lei.Id, "1", "Atual", lei.Sha256, "Antes");
        Assert.Equal("Atual", c.Acervo.Resumos(lei.Id)["1"]);
        Assert.Equal("Outro", c.Acervo.Resumos(lei.Id)["2"]);
    }

    [Fact]
    public void Copia_cancelada_ou_com_original_modificado_nao_publica_pdf_parcial()
    {
        using var c = new Cenario("lei-cancelada");
        var original = c.Original(Cenario.Lei);
        Assert.ThrowsAny<OperationCanceledException>(() => c.Acervo.Preparar(original, ct: new CancellationToken(true)));
        var bytes = File.ReadAllBytes(original);
        var sha = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(bytes));
        using var segundaLeitura = new MemoryStream(bytes);
        AcervoLegislacao.ConferirOrigemCompartilhada(segundaLeitura, new byte[1024], bytes.Length, sha, default);
        bytes[^2] ^= 1;
        Assert.Throws<IOException>(() => AcervoLegislacao.ConferirOrigemCompartilhada(segundaLeitura, new byte[1024], bytes.Length, sha, default));
        Assert.ThrowsAny<OperationCanceledException>(() => AcervoLegislacao.ConferirOrigemCompartilhada(
            segundaLeitura, new byte[1024], bytes.Length, sha, new CancellationToken(true)));
        Assert.Empty(c.Acervo.Listar());
    }


    [Fact]
    public void Troca_que_demora_na_extracao_nao_apaga_pdf_mais_recente_da_outra_janela()
    {
        using var c = new Cenario("trocas-distintas");
        var primeiro = c.Anexar(Cenario.Lei);
        var outra = c.Novo();
        var atrasada = outra.Preparar(c.Original(Cenario.Lei2), primeiro.Id);
        var extraido = c.Extrair(atrasada.Caminho);
        var entrada = c.Acervo.Preparar(c.Original(Cenario.Nt), primeiro.Id);
        var nova = c.Acervo.ConfirmarSubstituicao(primeiro.Id, entrada, c.Extrair(entrada.Caminho));
        var caminho = c.Acervo.CaminhoPdf(primeiro.Id)!;
        var antes = File.ReadAllBytes(caminho);

        var erro = Assert.Throws<AnexoRecusadoException>(() => outra.ConfirmarSubstituicao(primeiro.Id, atrasada, extraido));

        Assert.Contains("outra janela", erro.Message);
        Assert.False(File.Exists(atrasada.Caminho));
        Assert.Equal(nova.Sha256, Assert.Single(outra.Listar()).Sha256);
        Assert.Equal(antes, File.ReadAllBytes(caminho));
        Assert.Equal(EstadoAnexo.Pronto, outra.Estado(primeiro.Id));
    }

    [Theory]
    [InlineData("{")]
    [InlineData("""{"versao":2,"resumos":{"Art. 1":"Futuro"}}""")]
    [InlineData("""{"versao":1,"resumos":{"Art. 1":"Válido","Art. 2":3}}""")]
    [InlineData("""{"versao":1,"resumos":{"Art. 1":"A","Art. 1":"B"}}""")]
    public void Edicao_nao_sobrescreve_arquivo_de_resumos_ilegivel_ou_incompativel(string anterior)
    {
        using var c = new Cenario("resumos-ilegivel");
        var lei = c.Anexar(Cenario.Lei);
        var arquivo = Path.Combine(c.Dados, lei.Id + ".resumos.json");
        File.WriteAllText(arquivo, anterior);
        var antes = File.ReadAllBytes(arquivo);

        Assert.Throws<IOException>(() => c.Acervo.DefinirResumo(lei.Id, "Art. 3", "Teste"));
        Assert.Equal(antes, File.ReadAllBytes(arquivo));
        Assert.Empty(c.Acervo.Resumos(lei.Id));
        Assert.Contains(c.Acervo.Avisos, aviso => aviso.Contains("resumos"));
    }

    [Fact]
    public void Remocao_do_ultimo_resumo_em_uso_nao_anuncia_sucesso_antes_de_gravar()
    {
        using var c = new Cenario("resumos-ocupado");
        var lei = c.Anexar(Cenario.Lei);
        c.Acervo.DefinirResumo(lei.Id, "Art. 1", "Manter até a exclusão");
        using (File.OpenRead(Path.Combine(c.Dados, lei.Id + ".resumos.json")))
            Assert.ThrowsAny<IOException>(() => c.Acervo.DefinirResumo(lei.Id, "Art. 1", null));
        Assert.Equal("Manter até a exclusão", c.Acervo.Resumos(lei.Id)["Art. 1"]);
    }

    [Fact]
    public void Resumo_longo_nao_corta_um_caractere_no_meio()
    {
        using var c = new Cenario("resumos-unicode");
        var lei = c.Anexar(Cenario.Lei);
        var inicio = new string('a', AcervoLegislacao.MaximoResumo - 1);
        c.Acervo.DefinirResumo(lei.Id, "Art. 1", inicio + "📌 item");
        Assert.Equal(inicio, c.Acervo.Resumos(lei.Id)["Art. 1"]);
    }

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
