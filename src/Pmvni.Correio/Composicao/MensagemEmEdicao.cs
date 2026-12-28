using System.Net;
using System.Text;
using AngleSharp.Html.Parser;
using MimeKit;
using MimeKit.Utils;

namespace Pmvni.Correio.Composicao;

internal enum ModoEscrita { Nova, Resposta, Todos, Encaminhar, Rascunho, Modelo }

/// <summary>Um único estado editável para os dois tamanhos de compositor. Não retém o MIME recebido.</summary>
internal sealed class MensagemEmEdicao : IDisposable
{
    readonly HashSet<ArquivoDaMensagem> omitidosNoTexto = [];
    readonly List<ArquivoDaMensagem> imagensDoHistorico = [];
    MailboxAddress[] remetentesOriginais = [];

    internal MensagemEmEdicao(Conta conta) : this(conta, nova: true) { }

    MensagemEmEdicao(Conta conta, bool nova)
    {
        Conta = conta;
        Identidade = Enderecamento.Identidades(conta)[0];
        if (nova) Assinatura = CartaoInstitucional.DaIdentidade(Identidade);
    }

    internal Conta Conta { get; private set; }
    internal string Id { get; private set; } = MimeUtils.GenerateMessageId("editor.invalid");
    internal Chave? Origem { get; private set; }
    internal Chave? Rascunho { get; set; }
    internal ModoEscrita Modo { get; private set; }
    internal Identidade Identidade { get; private set; }
    internal bool RevisarIdentidade { get; private set; }
    internal string Para { get; set; } = "";
    internal string Cc { get; set; } = "";
    internal string Cco { get; set; } = "";
    internal string Assunto { get; set; } = "";
    internal string? EmRespostaA { get; private set; }
    internal string[] Referencias { get; private set; } = [];
    internal ConteudoEditado Corpo { get; set; } = new();
    internal ConteudoEditado? Citacao { get; set; }
    internal CartaoInstitucional? Assinatura { get; private set; }
    internal bool AssinaturaHerdada { get; private set; } = true;
    internal string? AvisoAssinatura { get; private set; }
    internal List<ArquivoDaMensagem> Arquivos { get; } = [];
    internal bool Simples { get; set; }
    internal bool SolicitarLeitura { get; set; }
    internal bool SolicitarEntrega { get; set; }
    internal bool Assinar { get; set; }
    bool criptografar;
    internal bool Criptografar { get => ManterCriptografia || criptografar; set => criptografar = value; }
    internal bool Importante { get; set; }
    internal bool UsaOpenPgp => !string.IsNullOrWhiteSpace(Seguranca?.ImpressaoOpenPgp);
    internal bool ManterCriptografia { get; private set; }
    bool rascunhoOpenPgp;
    internal bool ExigeOpenPgp => !UsaOpenPgp && (rascunhoOpenPgp ||
        Seguranca is { ImpressaoOpenPgp: null } s && !string.IsNullOrWhiteSpace(s.ChavePgp) &&
        (s.Assinar || s.Criptografar) && string.IsNullOrWhiteSpace(s.CertificadoAssinatura) && string.IsNullOrWhiteSpace(s.CertificadoCifra));
    internal string Protocolo => UsaOpenPgp || ExigeOpenPgp ? "OpenPGP" : "S/MIME";

    internal void PreservarSigiloOpenPgp()
    {
        ManterCriptografia = Criptografar = true;
        rascunhoOpenPgp = true;
    }
    internal SegurancaIdentidade? Seguranca { get; private set; }
    internal IEnumerable<ArquivoDaMensagem> Anexos => Arquivos.Where(ComoAnexo);
    internal bool TemAnexo => Arquivos.Any(ComoAnexo);

    bool ImagemDoTexto(string? cid) => ArquivoDaMensagem.Referido(Corpo.Html, cid) ||
        ArquivoDaMensagem.Referido(Citacao?.Html, cid);

    bool ComoAnexo(ArquivoDaMensagem a) => a.Cid == null ||
        Simples && !omitidosNoTexto.Contains(a) && ImagemDoTexto(a.Cid);

    internal bool RetirarAnexo(ArquivoDaMensagem arquivo)
    {
        if (!Arquivos.Contains(arquivo) || !ComoAnexo(arquivo)) return false;
        // Em texto simples a imagem é enviada como anexo. Retirá-la nessa modalidade
        // não descarta o original usado pelo RichEdit e pelo histórico de desfazer.
        if (arquivo.Cid != null) return omitidosNoTexto.Add(arquivo);
        Arquivos.Remove(arquivo);
        arquivo.Dispose();
        return true;
    }

    internal void AplicarSeguranca(SegurancaIdentidade? preferencias, bool aplicarPadroes = true)
    {
        if (UsaOpenPgp && Criptografar) PreservarSigiloOpenPgp();
        Seguranca = null;
        if (aplicarPadroes)
        {
            Assinar = SolicitarEntrega = SolicitarLeitura = false;
            Criptografar = ManterCriptografia;
        }
        if (preferencias == null || preferencias.ContaId != Conta.Id ||
            !Identidade.Endereco.Equals(preferencias.Endereco, StringComparison.OrdinalIgnoreCase)) return;
        Seguranca = preferencias;
        if (!aplicarPadroes) return;
        SolicitarEntrega = preferencias.ReciboEntrega;
        SolicitarLeitura = preferencias.ReciboLeitura;
        Assinar = preferencias.Assinar;
        Criptografar = ManterCriptografia || preferencias.Criptografar;
    }

    internal void AplicarVinculo(VinculoIdentidade? vinculo)
    {
        if (vinculo == null || vinculo.ContaId != Conta.Id ||
            !Identidade.Endereco.Equals(vinculo.Endereco, StringComparison.OrdinalIgnoreCase)) return;
        Simples = !vinculo.FormatoHtml;
        if (Modo is ModoEscrita.Resposta or ModoEscrita.Todos)
        {
            if (!vinculo.AssinaturaNaResposta) DefinirAssinatura(null, herdada: true);
            if (!vinculo.Citar) Citacao = null;
        }
        if (Modo == ModoEscrita.Encaminhar && !vinculo.AssinaturaNoEncaminhamento) DefinirAssinatura(null, herdada: true);
    }

    bool AdmiteAssinatura(Identidade identidade, VinculoIdentidade? vinculo) => vinculo == null ||
        vinculo.ContaId != Conta.Id || !identidade.Endereco.Equals(vinculo.Endereco, StringComparison.OrdinalIgnoreCase)
        || Modo switch
        {
            ModoEscrita.Resposta or ModoEscrita.Todos => vinculo.AssinaturaNaResposta,
            ModoEscrita.Encaminhar => vinculo.AssinaturaNoEncaminhamento,
            _ => true
        };

    // Prepare o cartão completo antes de alterar a mensagem. Cancelamento ou
    // falha ao ler o cofre deixa todos os dados da conta de origem intactos.
    internal async Task TrocarContaAsync(CofreCorreio cofre, Conta conta, Identidade identidade,
        VinculoIdentidade? vinculo, CancellationToken ct)
    {
        if (!conta.Ativa || conta.Id == Conta.Id || !Enderecamento.Identidades(conta).Contains(identidade))
            throw new AvisoComposicao("Confira a conta e a identidade selecionadas.");
        using var destino = new MensagemEmEdicao(conta, nova: false)
        {
            Modo = Modo, Identidade = identidade, Assinatura = CartaoInstitucional.DaIdentidade(identidade)
        };
        await destino.SelecionarRemetenteAsync(cofre, identidade, vinculo, ct);
        ct.ThrowIfCancellationRequested();

        // A nova gravação é independente. O UID e o Message-ID da revisão
        // anterior nunca podem substituir um rascunho de outra caixa.
        if (Criptografar) ManterCriptografia = true;
        Conta = conta;
        Identidade = identidade;
        Id = destino.Id;
        Rascunho = null;
        RevisarIdentidade = false;
        remetentesOriginais = [];
        var imagem = destino.Arquivos.SingleOrDefault();
        DefinirAssinatura(destino.Assinatura, imagem, herdada: true);
        destino.Arquivos.Clear();
        AvisoAssinatura = destino.AvisoAssinatura;
    }

    internal async Task SelecionarRemetenteAsync(CofreCorreio cofre, Identidade identidade,
        VinculoIdentidade? vinculo, CancellationToken ct)
    {
        if (!Enderecamento.Identidades(Conta).Contains(identidade))
            throw new AvisoComposicao("A identidade não pertence à conta escolhida.");
        if (AssinaturaHerdada && !AdmiteAssinatura(identidade, vinculo))
            DefinirAssinatura(null, herdada: true);
        else if (AssinaturaHerdada)
        {
            try
            {
                var salvo = await PadraoDeAssinatura.ObterAsync(cofre, Conta, identidade, ct);
                if (salvo.Configurado)
                {
                    var arquivo = salvo.Cartao?.Imagem == null ? null :
                        await CartoesInstitucionais.AbrirAsync(cofre, salvo.Cartao, ct);
                    DefinirAssinatura(salvo.Cartao, arquivo, herdada: true);
                    Identidade = identidade;
                    RevisarIdentidade = false;
                    return;
                }
            }
            catch (AvisoComposicao aviso)
            {
                // O cartão foi retirado ou o vínculo não está mais disponível. A mensagem
                // continua editável, mas requer uma escolha explícita antes do envio.
                DefinirAssinatura(null, herdada: true);
                AvisoAssinatura = aviso.Message;
                Identidade = identidade;
                RevisarIdentidade = false;
                return;
            }
        }
        EscolherIdentidade(identidade, vinculo);
    }

    internal void EscolherIdentidade(Identidade identidade, VinculoIdentidade? vinculo = null)
    {
        if (!Enderecamento.Identidades(Conta).Contains(identidade))
            throw new AvisoComposicao("A identidade não pertence à conta escolhida.");
        if (AssinaturaHerdada && Identidade != identidade)
        {
            DefinirAssinatura(AdmiteAssinatura(identidade, vinculo)
                ? CartaoInstitucional.DaIdentidade(identidade) : null, herdada: true);
        }
        Identidade = identidade;
        RevisarIdentidade = false;
    }

    internal void DefinirAssinatura(CartaoInstitucional? nova, ArquivoDaMensagem? png = null, bool herdada = false)
    {
        foreach (var remover in Arquivos.Where(i => Assinatura?.Pertence(i.Cid) == true &&
            !ImagemDoTexto(i.Cid) && (nova?.Pertence(i.Cid) != true ||
                nova.Imagens.Any(imagem => imagem.Cid == i.Cid) || png?.Cid == i.Cid)).ToArray())
        {
            if (ReferenceEquals(remover, png)) continue;
            Arquivos.Remove(remover);
            // O RichEdit pode restaurar o CID com Ctrl+Z. Separe o temporário
            // dos anexos e dos recursos ativos até a mensagem ser encerrada.
            imagensDoHistorico.Add(remover);
        }
        AvisoAssinatura = null;
        AssinaturaHerdada = herdada;
        Assinatura = nova;
        if (png != null && nova != null)
        {
            imagensDoHistorico.Remove(png);
            if (!Arquivos.Contains(png)) Arquivos.Add(png);
            Assinatura = nova with { Cid = png.Cid };
        }
        ConferirImagensDaAssinatura();
    }

    internal void FalhaNaAssinatura(AvisoComposicao? motivo)
    {
        DefinirAssinatura(null, herdada: true);
        AvisoAssinatura = (motivo?.Message ?? "Não foi possível inserir a assinatura.") +
            " Escolha outra assinatura ou confirme o envio sem assinatura.";
    }

    // Só uma imagem efetivamente presente no documento do RichEdit pode
    // voltar do histórico. Ao montar o MIME ainda é necessário o src correspondente.
    internal ArquivoDaMensagem? ImagemDoEditor(string cid)
    {
        if (Arquivos.Find(a => a.Imagem && a.Cid == cid) is { } ativa) return ativa;
        var indice = imagensDoHistorico.FindLastIndex(a => a.Imagem && a.Cid == cid);
        if (indice < 0) return null;
        var imagem = imagensDoHistorico[indice];
        imagensDoHistorico.RemoveAt(indice);
        Arquivos.Add(imagem);
        return imagem;
    }

    // O editor usa os mesmos CIDs do MIME. Uma imagem do HTML da identidade pode
    // ser movida ou apagada como qualquer outra, inclusive com desfazer e refazer.
    internal async Task PrepararImagensDaAssinaturaAsync(CofreCorreio cofre, CancellationToken ct)
    {
        if (Assinatura is not { Imagens.Length: > 0 } cartao) return;
        var arquivos = new List<ArquivoDaMensagem>();
        try
        {
            foreach (var imagem in cartao.Imagens)
            {
                using var origem = new MemoryStream(imagem.Dados, writable: false);
                var extensao = imagem.Tipo == "image/jpeg" ? "jpg" : imagem.Tipo[6..];
                arquivos.Add(await ArquivoDaMensagem.CopiarAsync(cofre, origem, "assinatura." + extensao,
                    imagem.Tipo, imagem.Cid, null, ct));
            }
            ct.ThrowIfCancellationRequested();
            if (Assinatura != cartao) return;
            Arquivos.AddRange(arquivos);
            arquivos.Clear();
            Assinatura = cartao with { Imagens = [] };
        }
        finally { foreach (var arquivo in arquivos) arquivo.Dispose(); }
    }

    // Uma alteração no documento vale só para esta mensagem. Conserve tanto
    // os arquivos usados pelo histórico de desfazer quanto um aviso pendente.
    internal void EditarAssinatura(CartaoInstitucional? cartao, bool herdada)
    {
        Assinatura = cartao;
        AssinaturaHerdada = herdada;
    }

    void ConferirImagensDaAssinatura()
    {
        if (Assinatura?.Html is not { } html || !html.Contains("cid:", StringComparison.OrdinalIgnoreCase)) return;
        using var doc = new HtmlParser().ParseDocument(html);
        foreach (var imagem in doc.QuerySelectorAll("img"))
        {
            var origem = imagem.GetAttribute("src");
            if (origem?.StartsWith("cid:", StringComparison.OrdinalIgnoreCase) != true) continue;
            var cid = origem[4..];
            if (Assinatura.Imagens.Any(i => i.Cid.Equals(cid, StringComparison.OrdinalIgnoreCase)) ||
                Arquivos.Any(i => i.Imagem && string.Equals(i.Cid, cid, StringComparison.OrdinalIgnoreCase))) continue;
            AvisoAssinatura = "A imagem da assinatura está ausente. Escolha outra assinatura ou confirme o envio sem assinatura visual.";
            return;
        }
    }

    internal static async Task<MensagemEmEdicao> CarregarAsync(CofreCorreio cofre, Conta conta,
        Chave? origem, MimeMessage mensagem, ModoEscrita modo, CancellationToken ct, bool cifradaSmime = false)
    {
        ct.ThrowIfCancellationRequested();
        if (origem.HasValue && origem.Value.ContaId != conta.Id)
            throw new AvisoComposicao("A mensagem é de outra conta.");
        var estado = new MensagemEmEdicao(conta, nova: false) { Modo = modo };
        try
        {
            bool editar = modo is ModoEscrita.Rascunho or ModoEscrita.Modelo;
            bool encaminhar = modo == ModoEscrita.Encaminhar;
            if (editar)
            {
                estado.Identidade = Enderecamento.Escolher(conta, mensagem.From.Mailboxes);
                var remetentes = mensagem.From.Mailboxes.ToArray();
                estado.RevisarIdentidade = remetentes.Length != 1 || !Enderecamento.MesmaCaixa(estado.Identidade, remetentes[0]);
                if (estado.RevisarIdentidade) estado.remetentesOriginais = remetentes;
                estado.Para = Enderecamento.Exibir(mensagem.To.Mailboxes);
                estado.Cc = Enderecamento.Exibir(mensagem.Cc.Mailboxes);
                estado.Cco = Enderecamento.Exibir(mensagem.Bcc.Mailboxes);
                estado.Assunto = mensagem.Subject ?? "";
                estado.EmRespostaA = modo == ModoEscrita.Rascunho ? mensagem.InReplyTo : null;
                estado.Referencias = modo == ModoEscrita.Rascunho ? [.. mensagem.References] : [];
                estado.SolicitarLeitura = mensagem.Headers.Contains(HeaderId.DispositionNotificationTo);
                estado.SolicitarEntrega = mensagem.Headers.Contains(HeaderId.ReturnReceiptTo);
                estado.Importante = mensagem.Importance == MessageImportance.High;
                if (modo == ModoEscrita.Rascunho)
                {
                    estado.Rascunho = origem;
                    if (!string.IsNullOrWhiteSpace(mensagem.MessageId)) estado.Id = mensagem.MessageId;
                }
                estado.ReabrirConteudo(mensagem);
            }
            else
            {
                estado.Origem = origem;
                estado.Identidade = Enderecamento.Escolher(conta, mensagem.To.Mailboxes.Concat(mensagem.Cc.Mailboxes).Concat(mensagem.From.Mailboxes));
                estado.Assinatura = CartaoInstitucional.DaIdentidade(estado.Identidade);
                estado.Assunto = Enderecamento.Assunto(mensagem.Subject, encaminhar);
                if (!encaminhar)
                {
                    var destinatarios = Enderecamento.Resposta(conta, mensagem, modo == ModoEscrita.Todos);
                    estado.Para = Enderecamento.Exibir(destinatarios.Para);
                    estado.Cc = Enderecamento.Exibir(destinatarios.Cc);
                    estado.EmRespostaA = mensagem.MessageId;
                    IEnumerable<string> referencias = mensagem.References;
                    if (!referencias.Any() && !string.IsNullOrWhiteSpace(mensagem.InReplyTo))
                        referencias = [mensagem.InReplyTo];
                    estado.Referencias = [.. referencias.Append(mensagem.MessageId)
                        .Where(i => !string.IsNullOrWhiteSpace(i)).Select(i => i!).Distinct(StringComparer.Ordinal)];
                }
                estado.Citacao = Citar(mensagem, encaminhar);
            }

            // A obrigação decorre da abertura do envelope CMS, mesmo em mensagens
            // externas sem os campos privados do Editor ou com outra identidade.
            if (cifradaSmime) estado.ManterCriptografia = true;

            // Resposta rápida não abre os anexos da origem. Editar e encaminhar preservam todos.
            if (editar || encaminhar)
            {
                var conteudo = string.Concat(estado.Corpo.Html, estado.Assinatura?.CorpoHtml(estado.Assinatura.Cid), estado.Citacao?.Html);
                foreach (var parte in mensagem.BodyParts)
                    if (await ArquivoDaMensagem.DoMimeAsync(cofre, parte, ct, conteudo).ConfigureAwait(false) is { } arquivo)
                        estado.Arquivos.Add(arquivo);
                estado.ConferirImagensDaAssinatura();
            }

            return estado;
        }
        catch { estado.Dispose(); throw; }
    }

    internal void RetomarVinculo(Chave? origem, ModoEscrita modo)
    {
        if (origem?.ContaId != Conta.Id) return;
        Origem = origem;
        Modo = modo;
    }

    void ReabrirConteudo(MimeMessage mensagem)
    {
        var html = mensagem.HtmlBody;
        var texto = CorpoMensagem.ExtrairTexto(mensagem.TextBody, html);
        Simples = html == null;
        Assinatura = null;
        AssinaturaHerdada = false;
        var dados = CamposDeRascunho.Ler(mensagem);
        if (dados != null)
        {
            if (Para.Length == 0) Para = dados.ParaIncompleto ?? "";
            if (Cc.Length == 0) Cc = dados.CcIncompleto ?? "";
            if (Cco.Length == 0) Cco = dados.CcoIncompleto ?? "";
            Assinar = dados.Assinar;
            Criptografar = dados.Criptografar;
            rascunhoOpenPgp = dados.OpenPgp && (Assinar || Criptografar);
            // A recuperação local protegida precede o empacotamento S/MIME ou OpenPGP.
            if (Criptografar) ManterCriptografia = true;
            if (dados.ConferirAssinatura) AvisoAssinatura = "Confira a assinatura visual antes de enviar este rascunho.";
            var p = dados.Texto.Separar(texto, "\n\n");
            var h = html != null ? dados.Html?.Separar(html, "<br><br>") : null;
            if (p is { } divisao && (html == null || h.HasValue))
            {
                AssinaturaHerdada = dados.AssinaturaHerdada;
                Corpo = new(divisao.Principal, h.HasValue ? HtmlSeguro.Limpar(h.Value.Principal) : null);
                if (divisao.Assinatura.Length > 0 || h?.Assinatura.Length > 0)
                    Assinatura = new(dados.Assinatura ?? "Assinatura", divisao.Assinatura, null,
                        h.HasValue ? HtmlSeguro.Limpar(h.Value.Assinatura) : null, dados.Cid, Pronto: true);
                if (Simples && AssinaturaHerdada && Assinatura != null)
                {
                    // O rascunho em texto não carrega imagens da assinatura. Se a identidade
                    // ainda corresponde, permite voltar ao formato rico na mesma revisão.
                    try
                    {
                        if (CartaoInstitucional.DaIdentidade(Identidade) is { } original &&
                            original.Texto.ReplaceLineEndings("\n") == divisao.Assinatura.ReplaceLineEndings("\n"))
                            Assinatura = original;
                    }
                    catch (InvalidDataException) { /* A versão textual gravada continua íntegra. */ }
                }
                if (divisao.Citacao.Length > 0 || h?.Citacao.Length > 0)
                    Citacao = new(divisao.Citacao, h.HasValue ? HtmlSeguro.Limpar(h.Value.Citacao) : null);
                return;
            }
        }
        Corpo = new(texto, html != null ? HtmlSeguro.Limpar(html) : null);
    }

    static ConteudoEditado Citar(MimeMessage mensagem, bool encaminhar)
    {
        string de = mensagem.From.ToString(false);
        var data = mensagem.Date.ToLocalTime().ToString("dd/MM/yyyy HH:mm zzz");
        string topo = encaminhar
            ? $"---------- Mensagem original ----------\nDe: {de}\nData: {data}\nAssunto: {mensagem.Subject}\nPara: {mensagem.To.ToString(false)}" +
              (mensagem.Cc.Count == 0 ? "" : $"\nCc: {mensagem.Cc.ToString(false)}")
            : $"Em {data}, {de} escreveu:";
        var html = mensagem.HtmlBody;
        string texto = CorpoMensagem.ExtrairTexto(mensagem.TextBody, html);
        string limpo = html != null ? HtmlSeguro.Limpar(html) : ParaHtml(texto);
        if (!encaminhar && limpo.Contains("<img", StringComparison.Ordinal))
        {
            using var doc = new HtmlParser().ParseDocument(limpo);
            foreach (var img in doc.QuerySelectorAll("img"))
                img.Replace(doc.CreateTextNode(img.GetAttribute("alt") ?? "[imagem]"));
            limpo = doc.Body?.InnerHtml ?? "";
        }
        var prefixo = encaminhar ? "" : "> ";
        return new(topo + "\n" + prefixo + texto.ReplaceLineEndings("\n" + prefixo),
            $"<div>{ParaHtml(topo)}</div><blockquote type=\"cite\">{limpo}</blockquote>");
    }

    static string ParaHtml(string s) => WebUtility.HtmlEncode(s).ReplaceLineEndings("<br>");

    internal Enderecamento Conferir()
    {
        if (AvisoAssinatura != null) throw new AvisoComposicao(AvisoAssinatura);
        if (ExigeOpenPgp)
            throw new AvisoComposicao("Confirme a chave pessoal OpenPGP da identidade antes de enviar.");
        if (RevisarIdentidade) throw new AvisoComposicao("O remetente original não pertence à conta. Escolha e confirme uma identidade.");
        if (!Conta.Minha(Identidade.Endereco) || Identidade.Nome.Any(char.IsControl) ||
            !Enderecamento.TentarLer(Identidade.Endereco, out var de) || de.Length != 1)
            throw new AvisoComposicao("Confira o endereço do remetente.");
        if (Assunto.Any(char.IsControl)) throw new AvisoComposicao("Remova as quebras de linha do assunto.");
        if (Criptografar && !string.IsNullOrWhiteSpace(Cco))
            throw new AvisoComposicao("Para preservar o sigilo dos destinatários de Cco, envie mensagens criptografadas separadas.");
        var destino = Enderecamento.Validar(Para, Cc, Cco);
        if (Conta.LimiteBytes is > 0 && Anexos.Sum(a => a.EstimativaMime) > Conta.LimiteBytes)
            throw new AvisoComposicao("Os anexos codificados excedem o limite da conta. Remova arquivos antes de enviar.");
        return destino;
    }

    /// <summary>Gera um instantâneo imutável. O remetente SMTP retira Cco dos cabeçalhos transmitidos.</summary>
    internal MimeMessage Montar(bool rascunho)
    {
        var destino = rascunho ? null : Conferir();
        var mensagem = new MimeMessage();
        try
        {
            mensagem.MessageId = Id;
            mensagem.Date = DateTimeOffset.Now;
            // A recuperação de um rascunho importado não confirma um alias por
            // inferência. Preserve inclusive a ausência ou a multiplicidade de From.
            if (rascunho && RevisarIdentidade) mensagem.From.AddRange(remetentesOriginais);
            else mensagem.From.Add(new MailboxAddress(Identidade.Nome, Identidade.Endereco));
            if (!RevisarIdentidade && !string.IsNullOrWhiteSpace(Identidade.ResponderPara))
            {
                if (!Enderecamento.TentarLer(Identidade.ResponderPara, out var resposta) || resposta.Length == 0)
                {
                    if (!rascunho) throw new AvisoComposicao("Confira o campo Responder para da identidade remetente.");
                }
                else mensagem.ReplyTo.AddRange(resposta);
            }
            mensagem.Subject = Assunto;
            if (EmRespostaA is { Length: > 0 }) mensagem.InReplyTo = EmRespostaA;
            foreach (var referencia in Referencias) mensagem.References.Add(referencia);
            if (SolicitarLeitura) mensagem.Headers.Add(HeaderId.DispositionNotificationTo, Identidade.Endereco);
            if (SolicitarEntrega) mensagem.Headers.Add(HeaderId.ReturnReceiptTo, Identidade.Endereco);
            if (Importante) mensagem.Importance = MessageImportance.High;
            var faltaPara = Preencher(mensagem.To, Para, destino?.Para);
            var faltaCc = Preencher(mensagem.Cc, Cc, destino?.Cc);
            var faltaCco = Preencher(mensagem.Bcc, Cco, destino?.Cco);

            var texto = Secoes.Juntar(Corpo.Texto, Assinatura?.Texto, Citacao?.Texto, "\n\n");
            (string Tudo, Secoes Divisoes)? html = Simples ? null :
                Secoes.Juntar(Corpo.Html ?? ParaHtml(Corpo.Texto), Assinatura?.HtmlDaMensagem(Arquivos),
                    Citacao is { } c ? c.Html ?? ParaHtml(c.Texto) : null, "<br><br>");
            if (rascunho)
                new CamposDeRascunho(texto.Divisoes, html?.Divisoes, Assinatura?.Nome, Assinatura?.Cid,
                    Assinar, Criptografar, faltaPara, faltaCc, faltaCco, AssinaturaHerdada, AvisoAssinatura != null,
                    UsaOpenPgp || ExigeOpenPgp).Gravar(mensagem);

            var partes = new BodyBuilder { TextBody = texto.Tudo, HtmlBody = html?.Tudo };
            if (!Simples && Assinatura != null)
                foreach (var imagem in Assinatura.Imagens) partes.LinkedResources.Add(imagem.CriarParte());
            foreach (var item in Arquivos)
            {
                bool embutir = ArquivoDaMensagem.Referido(html?.Tudo, item.Cid);
                if (embutir) partes.LinkedResources.Add(item.CriarParte(true));
                else if (ComoAnexo(item)) partes.Attachments.Add(item.CriarParte(false));
            }
            mensagem.Body = partes.ToMessageBody();
            return mensagem;
        }
        catch { mensagem.Dispose(); throw; }

        static string? Preencher(InternetAddressList lista, string texto, MailboxAddress[]? validos)
        {
            if (validos != null) lista.AddRange(validos);
            else if (Enderecamento.TentarLer(texto, out var lidos)) lista.AddRange(lidos);
            else return texto;
            return null;
        }
    }

    public void Dispose()
    {
        foreach (var arquivo in Arquivos) arquivo.Dispose();
        foreach (var arquivo in imagensDoHistorico) arquivo.Dispose();
        Arquivos.Clear();
        imagensDoHistorico.Clear();
        omitidosNoTexto.Clear();
    }
}
