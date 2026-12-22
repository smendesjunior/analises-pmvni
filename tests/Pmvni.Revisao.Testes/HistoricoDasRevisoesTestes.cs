using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using Pmvni.Composicao;
using Xunit;

namespace Pmvni.Revisao.Testes;

/// <summary>Todos os arquivos e dados de processo destes testes são fictícios.</summary>
public sealed class HistoricoDasRevisoesTestes
{
    sealed record Amostra(string Raiz, string Pacote, string Pdf, string Recibo, string Despacho, string PdfDespacho,
        string Docx, string Item, ConteudoPacote Conteudo);

    static readonly DateTimeOffset Em = new(2099, 3, 1, 12, 0, 0, TimeSpan.Zero);

    const string EtapaRelatorio = "RELATORIO 01 - 2099-03-01";

    static Amostra Emitir(string pasta, string numero = "0001", bool rascunho = true, bool ocultar = false, bool divergente = false,
        string etapaRelatorio = EtapaRelatorio, string etapaDespacho = "DESPACHO 01 - 2099-03-02")
    {
        var raiz = Path.Combine(pasta, "processos");
        var processo = Path.Combine(raiz, "2099", $"{numero} - 2099 - SIGILOSO");
        // Crie as etapas já no destino. Um sincronizador pode manter a pasta recém-gravada aberta para leitura.
        var rel = Directory.CreateDirectory(Path.Combine(processo, etapaRelatorio)).FullName;
        var desp = Directory.CreateDirectory(Path.Combine(processo, etapaDespacho)).FullName;
        var d = JsonFiel.Ler(RelatorioFicticio.CurtoJson(numero + "/2099", "SIGILOSO"));
        d["itens"]![0]!["id"] = "OF-SIGILOSO";
        d["itens"]![1]!["id"] = "OF-AFAST-G07";
        var c = Importador.Importar(JsonFiel.Escrever(d), Ambiente.Corpus("curto.json"), ModeloOficial.Carregar(), Ambiente.Contexto());
        var s = new SessaoRevisao(c.Projeto, c.Historico, Ambiente.Contexto());
        var itens = s.Projeto.Itens.OrderBy(i => i.Ordem).ToArray();
        s.Aplicar(new DefinirCampo(itens[1].Id, "providencia", "Apresentar o documento SIGILOSO."));
        if (ocultar)
        {
            s.Aplicar(new DefinirSituacao(itens[0].Id, "NAO_COMPROVADO"));
            s.Aplicar(new DefinirVisibilidadeDoCampo(itens[1].Id, "providencia", false));
            s.Aplicar(new DefinirVisibilidadeDoCampo(itens[0].Id, "verificacao", false));
            s.Aplicar(new DefinirCampo(itens[1].Id, "verificacao", "O documento SIGILOSO foi conferido."));
        }
        s.Aplicar(new DefinirSituacao(itens[1].Id, "NAO_ATENDE"));
        s.Aplicar(new DefinirSituacao(itens[2].Id, "ATENDE"));
        s.Aplicar(new Excluir(itens[2].Id));
        using var rng = RandomNumberGenerator.Create();
        var novo = IdItem.Novo(Em, rng);
        s.Aplicar(new CriarItem(novo));
        s.Aplicar(new DefinirCampo(novo, "titulo", "Outro achado SIGILOSO"));
        c = c with { Projeto = s.Projeto, Historico = s.HistoricoCompleto };
        if (divergente) c.Projeto.Itens.Single(i => i.Id == itens[1].Id).Campos["titulo"].Original = "Alterado desde o recebimento";
        var a = new Amostra(raiz, Path.Combine(rel, "RENOMEADO.rpmvni"), Path.Combine(rel, "Relatorio.pdf"),
            Path.Combine(rel, "Relatorio.RECIBO-EDITOR.JSON"), Path.Combine(desp, "Despacho_correcao.RECIBO-EDITOR.JSON"),
            Path.Combine(desp, "Despacho.pdf"), Path.Combine(desp, "Despacho.docx"), itens[1].Id, c);
        var pacote = Pacote.Gravar(a.Pacote, c, null);
        File.WriteAllText(a.Pdf, "relatório " + numero);
        File.WriteAllText(a.Docx, "docx " + numero);
        File.WriteAllText(a.PdfDespacho, "despacho " + numero);
        File.WriteAllBytes(a.Recibo, JsonSerializer.SerializeToUtf8Bytes(new
        {
            recibo_versao = 1, gerado_em = "2099-03-01T10:00:00Z", rascunho,
            sha256_pacote = pacote.Sha256, sha256_pdf = EstadoDisco.Ler(a.Pdf).Sha256,
        }));
        File.WriteAllBytes(a.Despacho, JsonSerializer.SerializeToUtf8Bytes(new
        {
            recibo_versao = 1, gerado_em = "2099-03-02T10:00:00Z", tipo = "correcao",
            relatorio = new { sha256_pacote = pacote.Sha256 },
            pdf = new { sha256 = EstadoDisco.Ler(a.PdfDespacho).Sha256 },
            docx = new { sha256 = EstadoDisco.Ler(a.Docx).Sha256, validacao = "OK" },
            exigencias = new[]
            {
                new { item = a.Item, situacao = "NAO_ATENDE" },
                new { item = "manual-SIGILOSO", situacao = "NAO ATENDE" },
            },
        }));
        return a;
    }

    static void Alterar(string arquivo, Action<JsonObject> mudar, string? destino = null)
    {
        var o = JsonNode.Parse(File.ReadAllBytes(arquivo))!.AsObject();
        mudar(o);
        File.WriteAllText(destino ?? arquivo, o.ToJsonString());
    }

    [Fact]
    public void confere_os_dois_recibos_por_hash_separa_edicoes_e_preserva_os_originais()
    {
        using var pasta = Ambiente.PastaDeTeste("hist-revisoes");
        var a = Emitir(pasta.Caminho);
        var antes = RelatorioFicticio.Retrato(a.Raiz);
        var acervo = HistoricoDasRevisoes.LerAcervo(a.Raiz, default);
        var r = HistoricoDasRevisoes.Resumir(acervo, []);
        Assert.Equal((1, 1, 0, 0), (acervo.Pacotes, acervo.Recibos, acervo.Ignorados, acervo.Falhas));
        Assert.NotNull(acervo.ImportadoEm);
        Assert.Equal((1, 1, 1), (r.Relatorios, r.Historicos, r.Rascunhos));
        Assert.Equal((3, 1, 1, 1, 1), (r.Gerados, r.Mantidos, r.Editados, r.Retirados, r.Acrescentados));
        Assert.Equal((0, 1, 1, 1), (r.VerificacoesAlteradas, r.ProvidenciasAlteradas, r.Reclassificados, r.ReclassificadosSemVerificacao));
        Assert.Equal((1, 1), (r.ExigenciasVinculadas, r.ExigenciasManuais));
        Assert.Equal(new TransicaoDeSituacao("NAO_COMPROVADO", "NAO_ATENDE", 1), Assert.Single(r.Transicoes));
        Assert.Empty(r.Reincidencias);
        Assert.Equal(antes, RelatorioFicticio.Retrato(a.Raiz));
    }

    [Fact]
    public void gravacao_repetida_guarda_so_indicadores_e_codigos_do_catalogo_e_nao_cria_vereditos()
    {
        using var pasta = Ambiente.PastaDeTeste("hist-gravar");
        var dados = Path.Combine(pasta.Caminho, "dados");
        Assert.Empty(HistoricoDasRevisoes.Ler(dados).Relatorios);
        var a = Emitir(pasta.Caminho);
        Emitir(pasta.Caminho, "0002", rascunho: false);
        var acervo = HistoricoDasRevisoes.LerAcervo(a.Raiz, default);
        HistoricoDasRevisoes.Gravar(dados, acervo);
        HistoricoDasRevisoes.Gravar(dados, acervo);
        var arquivo = Assert.Single(Directory.GetFiles(dados, "*", SearchOption.AllDirectories));
        var texto = File.ReadAllText(arquivo);
        foreach (var proibido in new[] { "SIGILOSO", "0001/2099", "teste 001", a.Item, ".rpmvni", "manual-" })
            Assert.DoesNotContain(proibido, texto, StringComparison.OrdinalIgnoreCase);
        var r = HistoricoDasRevisoes.Resumir(HistoricoDasRevisoes.Ler(dados), []);
        Assert.Equal((2, 1, 2), (r.Relatorios, r.Rascunhos, r.Reclassificados));
        Assert.Equal(new ReincidenciaDoTema("OF-AFAST", 2, 2), Assert.Single(r.Reincidencias));
        Assert.Empty(ArmazemDeVereditos.Ler(dados));
        ArmazemDeVereditos.DefinirUsarLicoes(dados, false);
        HistoricoDasRevisoes.Apagar(dados);
        HistoricoDasRevisoes.Apagar(dados);
        Assert.Empty(HistoricoDasRevisoes.Ler(dados).Relatorios);
        Assert.False(ArmazemDeVereditos.UsarLicoes(dados));
    }

    [Theory]
    [InlineData("pacote")]
    [InlineData("PDF do relatório")]
    [InlineData("PDF do despacho")]
    [InlineData("DOCX")]
    [InlineData("vínculo")]
    [InlineData("sem recibo de relatório")]
    [InlineData("sem indicação de rascunho")]
    [InlineData("sem validação")]
    [InlineData("versão")]
    [InlineData("item")]
    [InlineData("situação")]
    [InlineData("manual sem situação")]
    [InlineData("manual com situação incompatível")]
    [InlineData("recibo com chave duplicada")]
    [InlineData("duplicata")]
    [InlineData("JSON")]
    [InlineData("data")]
    [InlineData("histórico de outra emissão")]
    [InlineData("tipo diferente")]
    [InlineData("processo diferente")]
    public void vinculo_incompleto_ou_divergente_nao_conta_e_nao_interrompe_o_restante(string problema)
    {
        using var pasta = Ambiente.PastaDeTeste("hist-divergente");
        var b = Emitir(pasta.Caminho, "0002", false);
        var a = problema == "processo diferente"
            ? Emitir(pasta.Caminho, etapaDespacho: Path.Combine(Directory.GetParent(b.Despacho)!.Parent!.FullName, "DESPACHO 02 - 2099-03-03"))
            : Emitir(pasta.Caminho);
        switch (problema)
        {
            case "pacote": File.WriteAllText(a.Pacote, "não é um pacote"); break;
            case "PDF do relatório": File.WriteAllText(a.Pdf, "outro conteúdo"); break;
            case "PDF do despacho": File.WriteAllText(a.PdfDespacho, "outro conteúdo"); break;
            case "DOCX": File.WriteAllText(a.Docx, "outro conteúdo"); break;
            case "vínculo": Alterar(a.Despacho, o => o["relatorio"]!["sha256_pacote"] = new string('a', 64)); break;
            case "sem recibo de relatório": File.Delete(a.Recibo); break;
            case "sem indicação de rascunho": Alterar(a.Recibo, o => o.Remove("rascunho")); break;
            case "sem validação": Alterar(a.Despacho, o => o["docx"]!["validacao"] = "pendente"); break;
            case "versão": Alterar(a.Despacho, o => o["recibo_versao"] = 2); break;
            case "item": Alterar(a.Despacho, o => o["exigencias"]![0]!["item"] = "desconhecido"); break;
            case "situação": Alterar(a.Despacho, o => o["exigencias"]![0]!["situacao"] = "ATENDE"); break;
            case "manual sem situação": Alterar(a.Despacho, o => o["exigencias"]![1]!.AsObject().Remove("situacao")); break;
            case "manual com situação incompatível": Alterar(a.Despacho, o => o["exigencias"]![1]!["situacao"] = "ATENDE"); break;
            case "recibo com chave duplicada": File.WriteAllText(a.Despacho, "{\"tipo\":\"correcao\"," + File.ReadAllText(a.Despacho)[1..]); break;
            case "duplicata": Alterar(a.Despacho, o => o["exigencias"]!.AsArray().Add(o["exigencias"]![0]!.DeepClone())); break;
            case "JSON": File.WriteAllText(a.Despacho, "{"); break;
            case "data": Alterar(a.Despacho, o => o["gerado_em"] = "ontem"); break;
            case "histórico de outra emissão": Alterar(a.Despacho, o => o["relatorio"]!["historico_n"] = 999); break;
            case "tipo diferente": Alterar(a.Despacho, o => o["tipo"] = "aprovacao"); break;
        }
        var acervo = HistoricoDasRevisoes.LerAcervo(a.Raiz, default);
        if (problema == "tipo diferente") Assert.Equal(1, acervo.Recibos);
        else Assert.True(acervo.Ignorados + acervo.Falhas > 0);
        var r = HistoricoDasRevisoes.Resumir(acervo, []);
        Assert.Equal((1, 0), (r.Relatorios, r.Rascunhos));
    }

    [Fact]
    public void copias_e_reemissoes_valem_uma_vez_pela_data_do_recibo_e_pela_chave_do_original()
    {
        using var pasta = Ambiente.PastaDeTeste("hist-reemitir");
        var a = Emitir(pasta.Caminho);
        File.Copy(a.Pacote, a.Pacote + ".rpmvni");
        File.Copy(a.Despacho, a.Despacho + ".RECIBO-EDITOR.JSON");
        Alterar(a.Despacho, o =>
        {
            o["gerado_em"] = "2099-03-03T10:00:00Z";
            o["exigencias"]!.AsArray().RemoveAt(1);
        });
        var acervo = HistoricoDasRevisoes.LerAcervo(a.Raiz, default);
        var r = HistoricoDasRevisoes.Resumir(acervo, []);
        Assert.Equal((2, 2, 1), (acervo.Pacotes, acervo.Recibos, acervo.Ignorados));
        Assert.Equal((1, 1, 0), (r.Relatorios, r.ExigenciasVinculadas, r.ExigenciasManuais));
    }

    [Fact]
    public void uma_reincidencia_exige_reclassificacao_em_dois_relatorios_distintos_e_id_oficial()
    {
        using var pasta = Ambiente.PastaDeTeste("hist-resumo");
        var a = Emitir(pasta.Caminho);
        var acervo = HistoricoDasRevisoes.LerAcervo(a.Raiz, default);
        var v = VereditoDoAnalista.Calcular(a.Conteudo, Em);
        var i = v.Itens[1];
        var livre = i with { Id = "OF-SIGILOSO" };
        var novo = v with { Relatorio = new string('b', 64), Itens = [i, i, livre], Acrescentados = [] };
        var antigo = novo with { Em = Em.AddDays(-1), Itens = [livre] };
        var semMudanca = novo with { Relatorio = new string('c', 64), Itens = [v.Itens[0] with { Id = i.Id }, livre] };
        var r = HistoricoDasRevisoes.Resumir(acervo, [v, novo, antigo, semMudanca, novo]);
        Assert.Equal((3, 1, 1), (r.Relatorios, r.Historicos, r.Rascunhos));
        Assert.Equal((1, 1), (r.ExigenciasVinculadas, r.ExigenciasManuais));
        Assert.Equal(new ReincidenciaDoTema("OF-AFAST", 3, 2), Assert.Single(r.Reincidencias));
        Assert.Empty(HistoricoDasRevisoes.Resumir(AcervoDeRevisoes.Vazio, [novo, antigo]).Reincidencias);
    }

    [Fact]
    public void sem_correcao_correspondente_nao_ha_necessidade_de_abrir_pdf_ou_baixar_anexos()
    {
        using var pasta = Ambiente.PastaDeTeste("hist-economia");
        var a = Emitir(pasta.Caminho);
        File.Delete(a.Despacho);
        using var preso = File.Open(a.Pdf, FileMode.Open, FileAccess.Read, FileShare.None);
        var acervo = HistoricoDasRevisoes.LerAcervo(a.Raiz);
        Assert.Empty(acervo.Relatorios);
        Assert.Equal((1, 0, 0), (acervo.Pacotes, acervo.Recibos, acervo.Falhas));
    }

    [Fact]
    public void copia_dentro_dos_documentos_do_requerente_nao_e_etapa_do_editor()
    {
        using var pasta = Ambiente.PastaDeTeste("hist-anexos");
        var a = Emitir(pasta.Caminho, etapaRelatorio: "DOCUMENTOS");
        var acervo = HistoricoDasRevisoes.LerAcervo(a.Raiz);
        Assert.Empty(acervo.Relatorios);
        Assert.Equal((0, 1, 1), (acervo.Pacotes, acervo.Recibos, acervo.Ignorados));
    }

    [Fact]
    public void duas_exportacoes_simultaneas_do_mesmo_pacote_divergem_sobre_rascunho()
    {
        using var pasta = Ambiente.PastaDeTeste("hist-rascunhos");
        var a = Emitir(pasta.Caminho);
        var outra = Directory.CreateDirectory(Path.Combine(Path.GetDirectoryName(a.Pacote)!, "..", "RELATORIO 02 - 2099-03-01")).FullName;
        File.Copy(a.Pacote, Path.Combine(outra, "copia.rpmvni"));
        File.Copy(a.Pdf, Path.Combine(outra, "copia.pdf"));
        Alterar(a.Recibo, o => o["rascunho"] = false, Path.Combine(outra, "copia.RECIBO-EDITOR.JSON"));
        var acervo = HistoricoDasRevisoes.LerAcervo(a.Raiz);
        Assert.Empty(acervo.Relatorios);
        Assert.Equal((2, 1, 1), (acervo.Pacotes, acervo.Recibos, acervo.Ignorados));
    }

    [Fact]
    public void dois_pacotes_com_o_mesmo_recebido_contam_uma_vez_e_a_ultima_emissao_e_a_referencia()
    {
        using var pasta = Ambiente.PastaDeTeste("hist-reemitir-pacote");
        var a = Emitir(pasta.Caminho);
        var s = new SessaoRevisao(a.Conteudo.Projeto, a.Conteudo.Historico, Ambiente.Contexto());
        s.Aplicar(new DefinirCampo(a.Item, "verificacao", "Nova verificação."));
        var modificado = a.Conteudo with { Projeto = s.Projeto, Historico = s.HistoricoCompleto };
        var hash = Pacote.Gravar(a.Pacote + ".rpmvni", modificado, null).Sha256;
        Alterar(a.Recibo, o =>
        {
            o["sha256_pacote"] = hash;
            o["rascunho"] = false;
            o["gerado_em"] = "2099-03-02T12:00:00Z";
        }, a.Recibo + ".RECIBO-EDITOR.JSON");
        Alterar(a.Despacho, o =>
        {
            o["gerado_em"] = "2099-03-02T13:00:00Z";
            o["relatorio"]!["sha256_pacote"] = hash;
        }, a.Despacho + ".RECIBO-EDITOR.JSON");
        var acervo = HistoricoDasRevisoes.LerAcervo(a.Raiz);
        var r = HistoricoDasRevisoes.Resumir(acervo, []);
        Assert.Equal((2, 2, 1), (acervo.Pacotes, acervo.Recibos, acervo.Ignorados));
        Assert.Equal((1, 0, 1, 0), (r.Relatorios, r.Rascunhos, r.VerificacoesAlteradas, r.ReclassificadosSemVerificacao));
    }

    [Fact]
    public void veredito_posterior_substitui_os_itens_e_preserva_os_indicadores_da_emissao_conferida()
    {
        using var pasta = Ambiente.PastaDeTeste("hist-substituir");
        var a = Emitir(pasta.Caminho);
        var acervo = HistoricoDasRevisoes.LerAcervo(a.Raiz);
        var atual = VereditoDoAnalista.Calcular(a.Conteudo, Em.AddDays(3)) with { Itens = [new ItemDoVeredito()], Acrescentados = [] };
        var r = HistoricoDasRevisoes.Resumir(acervo, [atual]);
        Assert.Equal((1, 1, 0, 0), (r.Relatorios, r.Gerados, r.Editados, r.Reclassificados));
        Assert.Equal((1, 1, 1, 1), (r.Rascunhos, r.Historicos, r.ExigenciasVinculadas, r.ExigenciasManuais));
        Assert.Equal(1, r.ProvidenciasReescritasHistoricas);
    }

    [Fact]
    public void ocultar_um_campo_nao_e_reescrever_o_texto()
    {
        using var pasta = Ambiente.PastaDeTeste("hist-ocultacoes");
        var a = Emitir(pasta.Caminho, ocultar: true);
        Emitir(pasta.Caminho, "0002");
        var r = HistoricoDasRevisoes.Resumir(HistoricoDasRevisoes.LerAcervo(a.Raiz), []);
        Assert.Equal((2, 1, 1), (r.ProvidenciasAlteradas, r.ProvidenciasReescritasHistoricas, r.ProvidenciasOcultadasHistoricas));
        Assert.Equal((2, 1, 1), (r.VerificacoesAlteradas, r.VerificacoesReescritasHistoricas, r.VerificacoesOcultadasHistoricas));
        Assert.Equal((3, 2), (r.Reclassificados, r.ReclassificadosSemVerificacao));
    }

    [Fact]
    public void projeto_com_original_incompativel_com_o_recebido_nao_entra_mesmo_com_hash_valido()
    {
        using var pasta = Ambiente.PastaDeTeste("hist-original");
        var a = Emitir(pasta.Caminho, divergente: true);
        var acervo = HistoricoDasRevisoes.LerAcervo(a.Raiz);
        Assert.Empty(acervo.Relatorios);
        Assert.Equal(1, acervo.Ignorados);
    }

    [Fact]
    public void nao_atravessa_juncoes_nem_grava_ou_apaga_fora_da_pasta_de_dados()
    {
        using var pasta = Ambiente.PastaDeTeste("hist-juncao");
        var a = Emitir(pasta.Caminho);
        var acervo = HistoricoDasRevisoes.LerAcervo(a.Raiz);
        Assert.Single(acervo.Relatorios);
        var link = Path.Combine(pasta.Caminho, "atalho");
        Assert.True(ArquivamentoTestes.CriarJuncao(link, a.Raiz));
        try { Assert.Empty(HistoricoDasRevisoes.LerAcervo(link).Relatorios); }
        finally { Directory.Delete(link); } // desfaz só a junção, antes de a pasta de teste remover o alvo
        var alvo = Path.Combine(pasta.Caminho, "origem");
        var externo = Emitir(Path.Combine(pasta.Caminho, "outro"), etapaRelatorio: alvo);
        var etapa = Path.Combine(Directory.GetParent(externo.Despacho)!.Parent!.FullName, EtapaRelatorio);
        Assert.True(ArquivamentoTestes.CriarJuncao(etapa, alvo));
        try
        {
            Assert.True(File.Exists(Path.Combine(etapa, Path.GetFileName(externo.Pacote))));
            var filtrado = HistoricoDasRevisoes.LerAcervo(externo.Raiz);
            Assert.Empty(filtrado.Relatorios);
            Assert.Equal((0, 1, 1, 0), (filtrado.Pacotes, filtrado.Recibos, filtrado.Ignorados, filtrado.Falhas));
        }
        finally { Directory.Delete(etapa); }
        var dados = Directory.CreateDirectory(Path.Combine(pasta.Caminho, "dados")).FullName;
        var fora = Directory.CreateDirectory(Path.Combine(pasta.Caminho, "fora")).FullName;
        var aprendizado = Path.Combine(dados, ArmazemDeVereditos.NomeDaPasta);
        Assert.True(ArquivamentoTestes.CriarJuncao(aprendizado, fora));
        try
        {
            Assert.Throws<IOException>(() => HistoricoDasRevisoes.Gravar(dados, acervo));
            Assert.Throws<IOException>(() => HistoricoDasRevisoes.Apagar(dados));
            Assert.Empty(Directory.GetFiles(fora));
        }
        finally { Directory.Delete(aprendizado); }
    }

    [Fact]
    public void data_empatada_com_exigencias_diferentes_nao_autoriza_escolha_aleatoria()
    {
        using var pasta = Ambiente.PastaDeTeste("hist-empate");
        var a = Emitir(pasta.Caminho);
        Alterar(a.Despacho, o => o["exigencias"]!.AsArray().RemoveAt(1), a.Despacho + ".RECIBO-EDITOR.JSON");
        var acervo = HistoricoDasRevisoes.LerAcervo(a.Raiz);
        Assert.Empty(acervo.Relatorios);
        Assert.Equal((2, 2), (acervo.Recibos, acervo.Ignorados));
    }

    [Fact]
    public void campo_omisso_numero_negativo_e_tema_injetado_nao_substituem_o_ultimo_acervo_integro()
    {
        using var pasta = Ambiente.PastaDeTeste("hist-invalido");
        var a = Emitir(pasta.Caminho);
        var acervo = HistoricoDasRevisoes.LerAcervo(a.Raiz);
        var dados = Path.Combine(pasta.Caminho, "dados");
        HistoricoDasRevisoes.Gravar(dados, acervo);
        var r = Assert.Single(acervo.Relatorios);
        foreach (var falso in new[] { r with { Temas = ["OF-SIGILOSO"] }, r with { Retirados = -1 },
                     r with { Temas = null! }, r with { ProvidenciasOcultadas = 10 }, r with { Relatorio = "SIGILOSO" } })
        {
            Assert.Throws<InvalidDataException>(() => HistoricoDasRevisoes.Gravar(dados, acervo with { Relatorios = [falso] }));
            Assert.Single(HistoricoDasRevisoes.Ler(dados).Relatorios);
        }
    }

    [Fact]
    public void raiz_ausente_cancelamento_e_cache_corrompido_nao_criam_resultados()
    {
        using var pasta = Ambiente.PastaDeTeste("hist-cancelar");
        var a = Emitir(pasta.Caminho);
        Assert.Throws<OperationCanceledException>(() => HistoricoDasRevisoes.LerAcervo(a.Raiz, new CancellationToken(true)));
        var dados = Path.Combine(pasta.Caminho, "dados");
        Assert.True(HistoricoDasRevisoes.LerAcervo(dados, default).Falhas > 0);
        var acervo = HistoricoDasRevisoes.LerAcervo(a.Raiz, default);
        HistoricoDasRevisoes.Gravar(dados, acervo);
        var arquivo = Assert.Single(Directory.GetFiles(dados, "*", SearchOption.AllDirectories));
        var json = File.ReadAllText(arquivo);
        foreach (var invalido in new[] { "{}", "null", "{", json.Replace("OF-AFAST", "OF-SIGILOSO"), json.Replace("NAO_ATENDE", "SIGILOSO") })
        {
            File.WriteAllText(arquivo, invalido);
            Assert.Empty(HistoricoDasRevisoes.Ler(dados).Relatorios);
        }
    }
}
