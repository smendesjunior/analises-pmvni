using System.Security.Cryptography;
using MimeKit;
using Pmvni.Correio.Transporte;
using Pmvni.Revisao;

namespace Pmvni.Correio.Testes.Transporte;

public sealed class ProjetosImapTestes
{
    static readonly byte[] Pdf = "%PDF-1.7\n%arquivo ficticio\n%%EOF"u8.ToArray();
    static readonly string Hash = Convert.ToHexStringLower(SHA256.HashData(Pdf));
    static readonly ViaConferida Via = new(RegistroProjeto.ReservarImap(), "https://example.invalid/", 1, Hash, Hash);
    const string Processo = "00002345789-2026 - Sra. Fictícia";
    static readonly DestinoArquivoImap Destino = new(["PROCESSOS", "2026", Processo, "PROJETO", "PROJETO APROVADO"],
        [["PROCESSOS", "2026", Processo, "DOCUMENTOS"], ["PROCESSOS", "2026", Processo, "DESPACHOS"]]);

    [Theory]
    [InlineData("", '/')]
    [InlineData("INBOX.", '.')]
    public void Identifica_ano_pasta_e_etapa_com_delimitador_da_conta(string prefixo, char delimitador)
    {
        var arvore = PastaArquivoImap.Validar(Destino, false, delimitador);
        var caminho = prefixo + string.Join(delimitador, arvore[^1]);
        var projeto = Assert.IsType<PastaArquivoImap>(PastaArquivoImap.Identificar(caminho, prefixo, delimitador));
        Assert.Equal(Processo, projeto.Processo);
        Assert.Equal(2026, projeto.Ano);
        Assert.Empty(projeto.Etapa);
        Assert.Equal(caminho, projeto.Caminho);
        Assert.Null(PastaArquivoImap.Identificar(prefixo + string.Join(delimitador, arvore[0]), prefixo, delimitador));
        const string etapa = "DESPACHO 01 - 2026-12-30";
        var despacho = new DestinoArquivoImap(["PROCESSOS", "2026", Processo, "DESPACHOS", etapa], Destino.Estrutura);
        var alvo = PastaArquivoImap.Validar(despacho, true, delimitador)[^1];
        var pasta = PastaArquivoImap.Identificar(prefixo + string.Join(delimitador, alvo), prefixo, delimitador);
        Assert.Equal(etapa, pasta?.Etapa);
        Assert.Equal(Processo, pasta?.Processo);
        Assert.NotNull(PastaArquivoImap.Identificar(prefixo + "Projetos aprovados", prefixo, delimitador));
        Assert.Null(PastaArquivoImap.Identificar("Equipes" + delimitador + caminho, prefixo, delimitador));
    }

    [Fact]
    public void Processos_finalizados_conservam_a_identidade_e_pastas_ambiguas_nao_se_agrupam()
    {
        var primeira = MensagemProjetoImap.Preparar(Via, "A.pdf", Pdf) with
            { Processo = "FINALIZADO - 0007-2025 - ANA - TESTE", AnoProcesso = 2025 };
        var segunda = primeira with { Processo = "FINALIZADO - 0008-2025 - BIA" };
        Assert.Equal("0007/2025", primeira.Identificar().Numero);
        Assert.Equal("ANA - TESTE", primeira.Identificar().Nome);
        Assert.NotNull(primeira.Identificar().Chave);
        Assert.NotEqual(primeira.Identificar().Chave, segunda.Identificar().Chave);
        Assert.Equal(primeira.Identificar().Chave, (primeira with { Processo = "7 - 2025 - ANA" }).Identificar().Chave);
        Assert.Null((primeira with { Processo = "FINALIZADO - SEM PROCESSO" }).Identificar().Chave);
        Assert.Null((primeira with { AnoProcesso = 2026 }).Identificar().Chave);
        Assert.Equal("2025:23B", (primeira with { Processo = "PROC. 23B - 2025 - EXEMPLO" }).Identificar().Chave);
    }

    [Fact]
    public void Mesmo_id_em_outra_pasta_ou_em_dois_uids_impede_nova_gravacao()
    {
        var nova = MensagemProjetoImap.Preparar(Via, "A.pdf", Pdf);
        var gravada = nova with { Uid = 1, Validade = 2, Pasta = "A" };
        Assert.Equal(gravada, MensagemProjetoImap.Existente([gravada], nova, "A"));
        Assert.Throws<InvalidDataException>(() => MensagemProjetoImap.Existente([gravada], nova, "B"));
        Assert.Throws<InvalidDataException>(() => MensagemProjetoImap.Existente([gravada, gravada with { Uid = 2 }], nova));
        Assert.Throws<InvalidDataException>(() => MensagemProjetoImap.Existente([gravada, gravada with { Pasta = "B" }], nova));
        Assert.Throws<InvalidDataException>(() => MensagemProjetoImap.Existente([gravada with { Assinaturas = 0 }], nova));
    }

    [Fact]
    public void Estrutura_nao_pode_invadir_outro_processo_nem_alterar_o_tipo_de_arquivo()
    {
        var outra = new DestinoArquivoImap(Destino.Pasta, [["PROCESSOS", "2026", "OUTRO", "PROJETO"]]);
        Assert.Throws<InvalidDataException>(() => PastaArquivoImap.Validar(outra, false, '/'));
        Assert.Throws<InvalidDataException>(() => PastaArquivoImap.Validar(Destino, true, '/'));
        Assert.Throws<InvalidDataException>(() => PastaArquivoImap.Validar(Destino, false, '\0'));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void Despacho_usa_um_hash_com_ou_sem_assinatura(int assinaturas)
    {
        var via = Via with { Id = "pmvni_desp_" + Guid.NewGuid().ToString("N"), Assinaturas = assinaturas };
        var item = MensagemProjetoImap.Preparar(via, "Despacho.pdf", Pdf);
        using var mensagem = MensagemProjetoImap.Criar(item, Pdf);
        Assert.True(item.Despacho);
        Assert.Equal(item with { Uid = 3, Validade = 4 }, MensagemProjetoImap.Ler(mensagem.Headers, 3, 4, item.Data));
        Assert.Throws<InvalidDataException>(() => MensagemProjetoImap.Preparar(via with { Assinaturas = 2 }, item.Nome, Pdf));
        Assert.Throws<InvalidDataException>(() => MensagemProjetoImap.Preparar(Via with { Assinaturas = 0 }, item.Nome, Pdf));
    }

    [Fact]
    public void Registro_mime_tem_um_pdf_sem_destinatarios_e_cabecalhos_para_listar()
    {
        var nome = "1123-2026 - 2026-12-30 - Requerente João do Espírito Santo " + new string('Á', 145) + ".pdf";
        var item = MensagemProjetoImap.Preparar(Via, nome, Pdf);
        using var registro = MensagemProjetoImap.Criar(item, Pdf);
        using var formato = new MemoryStream();
        registro.WriteTo(formato);
        formato.Position = 0;
        using var mensagem = MimeMessage.Load(formato);
        Assert.Empty(mensagem.To);
        Assert.Empty(mensagem.Cc);
        Assert.Empty(mensagem.Bcc);
        Assert.Equal("Projeto aprovado", mensagem.Subject);
        Assert.Equal(item with { Uid = 12, Validade = 30 }, MensagemProjetoImap.Ler(mensagem.Headers, 12, 30, item.Data));
        var anexo = Assert.IsType<MimePart>(Assert.Single(mensagem.Attachments));
        Assert.Equal(nome, anexo.FileName);
        Assert.Equal("application/pdf", anexo.ContentType.MimeType);
        using var dados = new MemoryStream();
        anexo.Content!.DecodeTo(dados);
        Assert.Equal(Pdf, dados.ToArray());
        MensagemProjetoImap.ConferirPdf(item, dados.ToArray());
        var alterado = dados.ToArray();
        alterado[^1] ^= 1;
        Assert.Throws<InvalidDataException>(() => MensagemProjetoImap.ConferirPdf(item, alterado));
    }

    [Fact]
    public void Recusa_cabecalhos_duplicados_mensagem_comum_nome_inseguro_ou_via_trocada()
    {
        var item = MensagemProjetoImap.Preparar(Via, "Ensaio", Pdf);
        using var mensagem = MensagemProjetoImap.Criar(item, Pdf);
        Assert.Equal("Ensaio.pdf", item.Nome);
        Assert.Null(MensagemProjetoImap.Ler(new HeaderList(), 7, 1, item.Data));
        Assert.Null(MensagemProjetoImap.Ler(mensagem.Headers, 7, 0, item.Data));
        mensagem.Headers.Add(HeaderId.Received, "from exemplo.invalid");
        Assert.Null(MensagemProjetoImap.Ler(mensagem.Headers, 7, 1, item.Data));
        mensagem.Headers.Remove(HeaderId.Received);
        Assert.Throws<InvalidDataException>(() => MensagemProjetoImap.Preparar(Via with { Id = "reservaDrive123" }, "teste.pdf", Pdf));
        mensagem.Headers.Add(MensagemProjetoImap.Projeto, "outroProjeto123");
        Assert.Null(MensagemProjetoImap.Ler(mensagem.Headers, 7, 1, item.Data));
        Assert.Throws<InvalidDataException>(() => MensagemProjetoImap.Preparar(Via, "../arquivo.pdf", Pdf));
        Assert.Throws<InvalidDataException>(() => MensagemProjetoImap.Preparar(Via, "arquivo.pdf", [.. Pdf, 10]));
    }

    [Fact]
    public void Aceita_apenas_a_emissao_original_e_preserva_a_leitura_do_acervo_anterior()
    {
        var primeira = MensagemProjetoImap.Preparar(Via, "Ensaio", Pdf) with { Uid = 1, Validade = 2 };
        byte[] dupla = [.. Pdf, 10, 32];
        var alterada = Via with { Assinaturas = 2, Hash = Convert.ToHexStringLower(SHA256.HashData(dupla)) };
        Assert.Throws<InvalidDataException>(() => MensagemProjetoImap.Preparar(alterada, "Ensaio final", dupla));
        var segunda = primeira with { Hash = alterada.Hash, Assinaturas = 2, Tamanho = dupla.Length, Uid = 2 };
        using var antiga = MensagemProjetoImap.Criar(segunda, dupla);
        Assert.Equal(segunda, MensagemProjetoImap.Ler(antiga.Headers, 2, 2, segunda.Data));
        Assert.Equal(primeira, MensagemProjetoImap.Existente([primeira], primeira with { Nome = "renomeado.pdf" }));
        Assert.Equal(segunda, MensagemProjetoImap.Existente([primeira, segunda], segunda));
        Assert.Throws<InvalidOperationException>(() => MensagemProjetoImap.Existente([primeira, segunda], primeira));
        Assert.Throws<InvalidDataException>(() => MensagemProjetoImap.Existente([primeira], segunda with { PrimeiroHash = new string('b', 64) }));
        Assert.Throws<InvalidDataException>(() => MensagemProjetoImap.Existente([segunda], segunda with { Hash = new string('c', 64) }));
    }

    [Fact]
    public void fronteira_do_pdf_para_gravacao_e_leitura()
    {
        MensagemProjetoImap.ConferirTamanho(268435456);
        Assert.Throws<InvalidDataException>(() => MensagemProjetoImap.ConferirTamanho(268435457));
        Assert.Throws<InvalidDataException>(() => MensagemProjetoImap.ConferirTamanho(0));
    }

    [Fact]
    public async Task recusa_mime_acima_do_limite_antes_de_abrir_a_conexao()
    {
        var pdf = new byte[1024 * 1024];
        Pdf.CopyTo(pdf, 0);
        var hash = Convert.ToHexStringLower(SHA256.HashData(pdf));
        var via = Via with { Hash = hash, PrimeiroHash = hash };
        var usuario = MensagemProjetoImap.Conta;
        using var mensagem = MensagemProjetoImap.Criar(MensagemProjetoImap.Preparar(via, "Teste.pdf", pdf), pdf);
        using var mime = new MemoryStream();
        var formato = FormatOptions.Default.Clone();
        formato.NewLineFormat = NewLineFormat.Dos;
        formato.EnsureNewLine = true;
        mensagem.WriteTo(formato, mime);
        var conta = new Conta("offline", usuario, new("imap.invalid", 993, usuario), new("smtp.invalid", 465, usuario))
            { LimiteBytes = mime.Length - 1 };
        await using var sessao = new CorreioMailKit(conta, (_, _) => throw new Exception("Não deve pedir credenciais."));
        await Assert.ThrowsAsync<InvalidDataException>(() => sessao.ArquivarProjetoAsync(via, "Teste.pdf", pdf, Destino, default));
    }

    [Fact]
    public async Task Nenhuma_operacao_aceita_alias_ou_login_de_outra_conta()
    {
        const string outro = "teste@laboratorio.invalid";
        var conta = new Conta("offline", outro, new("imap.invalid", 993, outro), new("smtp.invalid", 465, outro))
            { Identidades = [new("Alias", MensagemProjetoImap.Conta)] };
        var item = MensagemProjetoImap.Preparar(Via, "Teste", Pdf);
        foreach (var c in new[] { conta, conta with { Endereco = MensagemProjetoImap.Conta },
                     conta with { Imap = conta.Imap with { Usuario = MensagemProjetoImap.Conta } } })
        {
            await using var sessao = new CorreioMailKit(c, (_, _) => throw new Exception("Não deve pedir credenciais."));
            await Assert.ThrowsAsync<InvalidOperationException>(() => sessao.ListarProjetosAsync(default));
            await Assert.ThrowsAsync<InvalidOperationException>(() => sessao.BaixarProjetoAsync(item, default));
            await Assert.ThrowsAsync<InvalidOperationException>(() => sessao.ArquivarProjetoAsync(Via, item.Nome, Pdf, Destino, default));
            await Assert.ThrowsAsync<InvalidOperationException>(() => sessao.MoverProjetoParaLixeiraAsync(item, default));
        }
    }
}
