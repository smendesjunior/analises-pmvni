using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Pmvni.Correio;
using Pmvni.Correio.Composicao;
using Windows.System;

namespace Pmvni.App.Correio.Composicao;

public sealed partial class PainelDeEscrita
{
    /// <summary>Exercita o RichEdit, a revisão e o mesmo fluxo do botão Enviar. Exige o
    /// laboratório temporário em loopback, as portas validadas e os dois endereços reservados.</summary>
    internal async Task<string> EnsaiarRespostaAsync(Chave origem, string texto, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (!Autoteste.Ativo || LaboratorioEmail.CarregarSeAutoteste() is not { } lab ||
            !emLinha || encerrado || Ocupado || !Enviar.IsEnabled || Corpo.IsReadOnly || Edicao.Origem != origem ||
            origem is not { ContaId: "ana", Pasta: "INBOX", Uid: > 0, UidValidity: > 0 } ||
            Edicao.Modo != ModoEscrita.Resposta || Edicao.Conta.Id != origem.ContaId ||
            Edicao.Conta.Endereco != lab.Contas[0] || Edicao.Identidade.Endereco != lab.Contas[0] ||
            Edicao.Conta.Imap.Host != lab.Host || Edicao.Conta.Imap.Porta != lab.Imap ||
            Edicao.Conta.Smtp.Host != lab.Host || Edicao.Conta.Smtp.Porta != lab.Smtp ||
            Edicao.Conta.Imap.Usuario != lab.Contas[0] || Edicao.Conta.Smtp.Usuario != lab.Contas[0] ||
            Edicao.Rascunho != null || Edicao.Arquivos.Count > 0 || !string.IsNullOrEmpty(Edicao.Corpo.Texto) ||
            string.IsNullOrWhiteSpace(Edicao.EmRespostaA) || string.IsNullOrWhiteSpace(Edicao.Assunto) ||
            string.IsNullOrWhiteSpace(texto) || texto.Length > 4096 ||
            Enderecamento.MencionaAnexo(Edicao.Assunto + "\n" + texto))
            throw new InvalidOperationException("O ensaio só pode preencher uma resposta nova e isolada do laboratório.");

        var destino = Edicao.Conferir();
        if (destino.Para is not [var bia] || bia.Address != lab.Contas[1] || destino.Cc.Length != 0 || destino.Cco.Length != 0)
            throw new InvalidOperationException("A resposta simulada deve ter apenas a segunda conta do laboratório como destinatária.");

        await EnsaiarEditorAsync(ct);
        string id = Edicao.Id;
        Corpo.Document.SetText(TextSetOptions.None, texto);
        corpoAlterado = true;
        Capturar();
        Edicao.DefinirAssinatura(new CartaoInstitucional("Analista de laboratório",
            "Analista de laboratório\nEquipe de projetos · Laboratório"));
        await AtualizarAssinaturaAsync();
        Alterar();
        AtualizarRodape();
        if (Edicao.Corpo.Texto.ReplaceLineEndings("\n") != texto.ReplaceLineEndings("\n") ||
            Edicao.Assinatura == null || Edicao.Citacao == null)
            throw new InvalidOperationException("Confira o corpo, o cartão e o histórico da resposta em linha.");
        ct.ThrowIfCancellationRequested();
        if (Corpo.SelectionFlyout != null)
            throw new InvalidOperationException("A seleção ainda pode sobrepor a barra de formatação da resposta.");
        var resultado = await EnviarMensagemAsync(agendar: false, ct);
        if (resultado?.Estado != EstadoEnvio.Concluido || !encerrado)
            throw new InvalidOperationException($"O ensaio não confirmou a entrega e o encerramento da resposta ({resultado?.Estado}).");
        return id;
    }

    // O teste corre somente após validar o laboratório. O RichEdit e o MIME desta
    // prova são separados da resposta para que a figura nunca seja transmitida.
    async Task EnsaiarEditorAsync(CancellationToken ct)
    {
        var ctrl = VirtualKeyModifiers.Control;
        var shift = ctrl | VirtualKeyModifiers.Shift;
        var esperados = new[] { (VirtualKey.S, ctrl), (VirtualKey.O, ctrl), (VirtualKey.K, shift), (VirtualKey.V, shift) };
        if (KeyboardAccelerators.Any(k => k.Key == VirtualKey.Enter) ||
            esperados.Any(tecla => !KeyboardAccelerators.Any(k => (k.Key, k.Modifiers) == tecla && ReferenceEquals(k.ScopeOwner, this))))
            throw new InvalidOperationException("Confira os atalhos e o escopo de foco da composição.");

        using var edicao = new MensagemEmEdicao(Edicao.Conta);
        var cid = ArquivoDaMensagem.NovoCid();
        const string pixel = "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNk+A8AAQUBAScY42YAAAAASUVORK5CYII=";
        using var origem = new MemoryStream(Convert.FromBase64String(pixel), writable: false);
        var arquivo = await ArquivoDaMensagem.CopiarAsync(Servicos.Cofre, origem, "amostra.png", "image/png", cid, null, ct);
        edicao.Arquivos.Add(arquivo);
        var campo = new RichEditBox();
        var escritor = new EditorNativo(campo, edicao, Servicos.Cofre);
        campo.Document.SetText(TextSetOptions.None, "Antes figura depois");
        campo.Document.Selection.SetRange(6, 12);
        campo.IsReadOnly = true;
        await escritor.InserirImagemAsync(arquivo, ct);
        edicao.Corpo = escritor.Capturar();
        if (!campo.IsReadOnly || !ArquivoDaMensagem.Referido(edicao.Corpo.Html, cid))
            throw new InvalidOperationException("A inserção CID não manteve a imagem e o bloqueio durante o preparo.");
        using var mime = edicao.Montar(rascunho: true);
        using var relida = await MensagemEmEdicao.CarregarAsync(Servicos.Cofre, edicao.Conta, null, mime, ModoEscrita.Rascunho, ct);
        campo.IsReadOnly = false;
        var reaberto = new EditorNativo(campo, relida, Servicos.Cofre);
        await reaberto.PreencherAsync(ct);
        var texto = reaberto.Capturar();
        if (!ArquivoDaMensagem.Referido(texto.Html, cid) || !texto.Texto.Contains("Antes", StringComparison.Ordinal) ||
            !texto.Texto.Contains("depois", StringComparison.Ordinal) || texto.Texto.Contains("figura", StringComparison.Ordinal))
            throw new InvalidOperationException("A reabertura da imagem alterou o texto ao redor da seleção.");

        // Digitar depois da colagem deve continuar o texto, sem apagar o HTML.
        campo.Document.SetText(TextSetOptions.None, "Antes trecho depois");
        campo.Document.Selection.SetRange(6, 12);
        await reaberto.InserirHtmlAsync("<strong>colado</strong>", false, ct);
        campo.Document.Selection.TypeText("!");
        if (reaberto.Capturar().Texto != "Antes colado! depois")
            throw new InvalidOperationException("A digitação substituiu o bloco colado.");
        campo.Document.Selection.SetRange(6, 13);
        reaberto.InserirTabela(2, 2);
        campo.Document.Selection.TypeText("Item");
        var tabela = reaberto.Capturar();
        if (tabela.Html?.Split("<td>").Length != 5 || !tabela.Texto.Contains("Item\t", StringComparison.Ordinal))
            throw new InvalidOperationException("A digitação não preservou a tabela e sua primeira célula.");
        // A primeira abertura do cartão precede a medição do campo. Passe o
        // PNG original pela mesma rotina do compositor, sem ativar uma conta real.
        using var comCartao = new MensagemEmEdicao(Edicao.Conta);
        origem.Position = 0;
        var imagem = await ArquivoDaMensagem.CopiarAsync(Servicos.Cofre, origem, "assinatura.png", "image/png",
            ArquivoDaMensagem.NovoCid(), null, ct);
        comCartao.DefinirAssinatura(new("Laboratório", "Equipe"), imagem);
        var corpoCartao = new RichEditBox();
        var redator = new EditorNativo(corpoCartao, comCartao, Servicos.Cofre);
        await redator.PreencherAsync(ct);
        corpoCartao.Document.Selection.TypeText("Antes da assinatura");
        comCartao.Corpo = redator.Capturar();
        using var rascunho = comCartao.Montar(true);
        if (comCartao.Corpo.Texto != "Antes da assinatura" || comCartao.Assinatura?.Cid != imagem.Cid ||
            !ArquivoDaMensagem.Referido(rascunho.HtmlBody, imagem.Cid) ||
            rascunho.HtmlBody?.Contains("height=\"246\"", StringComparison.Ordinal) != true)
            throw new InvalidOperationException("A assinatura no corpo perdeu a imagem ou a altura de 6,5 cm.");
        origem.Position = 0;
        var segunda = await ArquivoDaMensagem.CopiarAsync(Servicos.Cofre, origem, "assinatura.png", "image/png",
            ArquivoDaMensagem.NovoCid(), null, ct);
        comCartao.DefinirAssinatura(new("Revisão", "Outra equipe"), segunda);
        await redator.AplicarAssinaturaAsync(ct);
        void ConferirCartao(ArquivoDaMensagem esperado)
        {
            comCartao.Corpo = redator.Capturar();
            using var salvo = comCartao.Montar(true);
            if (!ArquivoDaMensagem.Referido(salvo.HtmlBody, esperado.Cid) ||
                salvo.BodyParts.Single(i => i.ContentType.MimeType == "image/png").ContentId != esperado.Cid)
                throw new InvalidOperationException("A troca de assinatura não conservou o cartão visível no RichEdit.");
        }
        ConferirCartao(segunda);
        corpoCartao.Document.Undo();
        ConferirCartao(imagem);
        corpoCartao.Document.Redo();
        ConferirCartao(segunda);
        // O 49º PNG falha após a inserção do RTF. Nem o documento nem o
        // histórico de refazer podem conservar o marcador temporário da imagem.
        using var limite = new MensagemEmEdicao(Edicao.Conta) { Corpo = new("Mensagem intacta") };
        limite.DefinirAssinatura(new("Anterior", "Equipe anterior"));
        var campoLimite = new RichEditBox();
        var editorLimite = new EditorNativo(campoLimite, limite, Servicos.Cofre);
        await editorLimite.PreencherAsync(ct);
        for (int i = 0; i < 48; i++)
        {
            origem.Position = 0;
            limite.Arquivos.Add(await ArquivoDaMensagem.CopiarAsync(Servicos.Cofre, origem, "amostra.png",
                "image/png", ArquivoDaMensagem.NovoCid(), null, ct));
        }
        origem.Position = 0;
        var excedente = await ArquivoDaMensagem.CopiarAsync(Servicos.Cofre, origem, "assinatura.png", "image/png",
            ArquivoDaMensagem.NovoCid(), null, ct);
        limite.DefinirAssinatura(new("Novo", "Nova equipe"), excedente, herdada: true);
        await editorLimite.AplicarAssinaturaAsync(ct);
        void ConferirFalha()
        {
            limite.Corpo = editorLimite.Capturar();
            using var salvo = limite.Montar(true);
            if (limite.AvisoAssinatura == null || limite.Assinatura != null || limite.Arquivos.Count != 48 ||
                salvo.TextBody != "Mensagem intacta" || salvo.HtmlBody?.Contains("PMVNI_", StringComparison.Ordinal) == true)
                throw new InvalidOperationException("A falha na assinatura alterou o corpo ou deixou um marcador temporário.");
        }
        ConferirFalha();
        campoLimite.Document.Undo();
        campoLimite.Document.Redo();
        ConferirFalha();
        await EnsaiarTemaAsync(arquivo, ct);
    }

    void ConferirArcosDeEscrita()
    {
        static void Conferir(string alvo, double externo, double interno, double x, double y)
        {
            if (Math.Abs(externo - interno - x) > .01 || Math.Abs(externo - interno - y) > .01)
                throw new InvalidOperationException($"Os cantos de {alvo} não coincidem. Raios {externo} e {interno}, recuos {x} e {y}.");
        }

        Conferir("remetente", Remetente.CornerRadius.TopRight, De.CornerRadius.TopRight,
            Remetente.Padding.Right + Remetente.BorderThickness.Right, Remetente.Padding.Top + Remetente.BorderThickness.Top);
        if (emLinha)
        {
            if (Balao.Visibility != Visibility.Visible || Fundo.Visibility != Visibility.Collapsed ||
                Folha.Visibility != Visibility.Collapsed || Campos.Visibility != Visibility.Visible ||
                Expandir.Visibility != Visibility.Visible || Fechar.Visibility != Visibility.Visible ||
                !Balao.CornerRadius.Equals((CornerRadius)Application.Current.Resources["PmvniRaioMensagemEnviada"]))
                throw new InvalidOperationException("A resposta deve usar a moldura de enviada com cabeçalho e campos completos.");
        }
        else
        {
            Conferir("moldura", RaioDaBase, Folha.CornerRadius.BottomRight, Folha.Margin.Right, Folha.Margin.Bottom);
            Conferir("folha", Folha.CornerRadius.TopRight, Remetente.CornerRadius.TopRight,
                Envelope.Margin.Right + GradeCampos.Padding.Right - Folha.Margin.Right,
                Envelope.Margin.Top + Remetente.Margin.Top - Folha.Margin.Top);
        }
    }

    // Painel temporário com seu próprio rascunho e sem acesso ao transporte.
    // A troca de tema jamais deve repercutir na resposta ou no UID do laboratório.
    async Task EnsaiarTemaAsync(ArquivoDaMensagem imagem, CancellationToken ct)
    {
        uint gravacoes = 0;
        string? textoModelo = null;
        var local = Servicos with
        {
            SalvarRascunhoAsync = (id, _, _, _, _) => Task.FromResult(new Chave(id, "Ensaio", 1, ++gravacoes)),
            SalvarModeloAsync = (id, mensagem, _) =>
            {
                textoModelo = mensagem.TextBody;
                return Task.FromResult(new Chave(id, "Modelos", 1, 1));
            },
            ProtegerAsync = (_, _, _, _) => Task.CompletedTask,
            ApagarAsync = (_, _, _) => Task.CompletedTask,
            EnviarAsync = (_, _, _, _, _) => throw new InvalidOperationException()
        };
        using var escrita = new SessaoDeEscrita(local, new MensagemEmEdicao(Edicao.Conta));
        var painel = new PainelDeEscrita(dono, escrita, true, new())
        {
            RequestedTheme = ElementTheme.Light, IsHitTestVisible = false, Opacity = 0
        };
        void ConferirPapel()
        {
            if (new Windows.UI.ViewManagement.AccessibilitySettings().HighContrast) return;
            if (painel.Corpo.ActualTheme != ElementTheme.Light ||
                painel.Corpo.Background is not Microsoft.UI.Xaml.Media.SolidColorBrush
                    { Color: { A: 255, R: 255, G: 255, B: 255 }, Opacity: 1 } ||
                painel.editor.TintaAutomatica is not { R: < 128, G: < 128, B: < 128 })
                throw new InvalidOperationException("O corpo da mensagem precisa de papel branco e texto automático escuro.");
        }
        try
        {
            await painel.PreencherAsync(ct);
            Grid.SetRowSpan(painel, Raiz.RowDefinitions.Count);
            Raiz.Children.Add(painel);
            await Task.Delay(100, ct);
            ConferirPapel();
            painel.ConferirArcosDeEscrita();
            painel.LimitarAltura(450);
            painel.ConferirArcosDeEscrita();
            painel.LimitarAltura(520);
            var opcao = AmostraDeCor(Cor(amostras[0].Rgb));
            if (opcao.Content is not Border amostra || opcao.Width != opcao.Height ||
                amostra.CornerRadius.TopLeft + (opcao.Width - amostra.Width) / 2 != opcao.CornerRadius.TopLeft)
                throw new InvalidOperationException("A amostra de cor saiu do centro do botão.");
            var documento = painel.Corpo.Document;
            documento.SetText(TextSetOptions.None, "Parecer de laboratório");
            var escolhido = Cor(amostras[2].Rgb);
            documento.GetRange(0, 7).CharacterFormat.ForegroundColor = escolhido;
            documento.GetRange(0, 7).CharacterFormat.Name = "Consolas";
            for (int i = 0; i < 3; i++)
            {
                using var dados = new MemoryStream([(byte)i]);
                var anexo = await ArquivoDaMensagem.CopiarAsync(local.Cofre, dados, $"amostra-{i}.txt", "text/plain", null, null, ct);
                await painel.IncorporarAsync(anexo, ct);
            }
            var primeiro = painel.Anexos.Items[0];
            var ultimo = painel.Anexos.Items[2];
            if (primeiro is not Border { Child: Grid { Tag: Button retirar } } cartao ||
                cartao.CornerRadius.TopRight != retirar.CornerRadius.TopRight + cartao.BorderThickness.Right + cartao.Padding.Right ||
                cartao.Padding.Right != cartao.Padding.Top || retirar.Height != retirar.Width)
                throw new InvalidOperationException("O botão de remover não acompanha o contorno do anexo.");
            escrita.Edicao.RetirarAnexo(escrita.Edicao.Arquivos[1]);
            painel.AtualizarAnexos();
            await painel.AguardarEdicaoAsync(ct);
            if (painel.Anexos.Items.Count != 2 || !ReferenceEquals(primeiro, painel.Anexos.Items[0]) ||
                !ReferenceEquals(ultimo, painel.Anexos.Items[1]) || !await escrita.SalvarAsync(ct))
                throw new InvalidOperationException("A revisão não preservou os cartões de anexo.");
            var corpo = escrita.Edicao.Corpo;
            var chave = escrita.Edicao.Rascunho;
            if (gravacoes != 1 || escrita.Alterada || corpo != painel.editor.Capturar() ||
                corpo.Texto != "Parecer de laboratório")
                throw new InvalidOperationException("O rascunho divergiu antes da troca de tema.");
            painel.RequestedTheme = ElementTheme.Dark;
            await Task.Delay(120, ct);
            ConferirPapel();
            if (escrita.Alterada || chave != escrita.Edicao.Rascunho || gravacoes != 1 || corpo != painel.editor.Capturar() ||
                !ReferenceEquals(ultimo, painel.Anexos.Items[1]) || documento.GetRange(0, 7).CharacterFormat.ForegroundColor != escolhido ||
                documento.GetRange(0, 7).CharacterFormat.Name != "Consolas")
                throw new InvalidOperationException("O tema alterou o rascunho, a formatação ou os anexos.");
            painel.RequestedTheme = ElementTheme.Light;
            documento.GetRange(0, 7).CharacterFormat.Bold = FormatEffect.On;
            await Task.Delay(120, ct);
            if (!escrita.Alterada || !await escrita.SalvarAsync(ct) || escrita.Edicao.Corpo.Texto != corpo.Texto ||
                escrita.Edicao.Corpo.Html == corpo.Html || gravacoes != 2)
                throw new InvalidOperationException("A edição de formato simultânea à troca de tema não foi gravada.");
            painel.RequestedTheme = ElementTheme.Dark;
            await Task.Delay(120, ct);
            documento.Undo();
            if (painel.editor.Capturar() != corpo)
                throw new InvalidOperationException("A mudança visual entrou no histórico de desfazer.");
            documento.Redo();
            if (painel.editor.Capturar() != escrita.Edicao.Corpo)
                throw new InvalidOperationException("Refazer não recuperou a formatação original.");

            // Nenhuma espera entre a edição e a ação. A gravação do modelo
            // não pode confirmar o rascunho, que ainda deve ser salvo à parte.
            documento.SetText(TextSetOptions.None, "Modelo atualizado");
            await painel.GravarAsync(modelo: true);
            if (textoModelo?.Contains("Modelo atualizado", StringComparison.Ordinal) != true || !escrita.Alterada)
                throw new InvalidOperationException("O modelo perdeu a última edição ou confirmou o rascunho.");
            await painel.SalvarAsync();
            if (escrita.Alterada) throw new InvalidOperationException("O rascunho do ensaio não foi salvo.");

            documento.SetText(TextSetOptions.None, "Resposta antes de sair");
            var saida = painel.ConferirSaidaAsync();
            if (!painel.Ocupado || !painel.Corpo.IsReadOnly || await painel.ConferirSaidaAsync())
                throw new InvalidOperationException("A saída aceitou uma segunda ação durante a conferência.");
            if (!await saida || !escrita.Alterada || painel.Ocupado || painel.Corpo.IsReadOnly ||
                !await escrita.SalvarAsync(ct) || escrita.Edicao.Corpo.Texto != "Resposta antes de sair")
                throw new InvalidOperationException("A saída não preservou a última edição da resposta.");

            foreach (bool html in new[] { false, true })
            {
                documento.SetText(TextSetOptions.None, "Antes trecho depois");
                documento.Selection.SetRange(6, 12);
                var conteudo = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
                var colagem = painel.ColarTrechoAsync(() => conteudo.Task, html);
                if (!painel.Ocupado || !painel.Corpo.IsReadOnly || painel.Enviar.IsEnabled || await painel.ConferirSaidaAsync())
                    throw new InvalidOperationException("A colagem pendente não protegeu a edição.");
                documento.Selection.SetRange(0, 0);
                conteudo.SetResult(html ? "<strong>colado</strong>" : "colado");
                await colagem;
                if (painel.Ocupado || painel.Corpo.IsReadOnly || painel.editor.Capturar().Texto != "Antes colado depois")
                    throw new InvalidOperationException("A colagem não preservou a seleção original.");
            }

            using var dadosImagem = imagem.AbrirLeitura();
            escrita.Edicao.Arquivos.Add(await ArquivoDaMensagem.CopiarAsync(local.Cofre, dadosImagem, imagem.Nome,
                imagem.Tipo, imagem.Cid, null, ct));
            escrita.Edicao.Simples = true;
            escrita.Edicao.Citacao = new("Citação", $"<img src=\"cid:{imagem.Cid}\">");
            painel.AtualizarAnexos();
            if (painel.Anexos.Items.Count != 3)
                throw new InvalidOperationException("A imagem citada não apareceu entre os anexos de texto simples.");
            painel.RemoverCitacao();
            if (painel.Anexos.Items.Count != 2 || !ReferenceEquals(ultimo, painel.Anexos.Items[1]))
                throw new InvalidOperationException("Remover o histórico deixou uma imagem sem referência na faixa.");
            painel.ModoJanela();
            foreach (var atalho in new[] { painel.MostrarCc, painel.MostrarCco })
                if (!atalho.CornerRadius.Equals(MotorInterface.Raio) || atalho.Height != MotorInterface.Altura)
                    throw new InvalidOperationException("Os atalhos de cópia ainda não têm a forma do botão ao abrir a janela.");
            painel.ConferirArcosDeEscrita();

            // Mesmo compositor e mesmo cartão do RichEdit, agora com a camada de
            // alta resolução montada. O PNG é a amostra local e não será enviado.
            if (new FrameworkElement[] { painel.Remetente, painel.Para, painel.Cc, painel.Cco, painel.Assunto, painel.Corpo }
                .Any(campo => campo.Shadow != null))
                throw new InvalidOperationException("Um campo da nova mensagem ainda projeta sombra na folha.");
            escrita.Edicao.Simples = false;
            using var dadosCartao = imagem.AbrirLeitura();
            var cartaoPng = await ArquivoDaMensagem.CopiarAsync(local.Cofre, dadosCartao, "assinatura.png",
                imagem.Tipo, ArquivoDaMensagem.NovoCid(), null, ct);
            escrita.Edicao.DefinirAssinatura(new("Equipe", "Equipe do laboratório"), cartaoPng);
            await painel.editor.AplicarAssinaturaAsync(ct);
            painel.UpdateLayout();
            for (int i = 0; i < 40 && painel.PreviaCartao.Children.Count == 0; i++)
                await Task.Delay(25, ct);
            documento.GetText(TextGetOptions.None, out string textoComCartao);
            if (textoComCartao.Split("Atenciosamente,").Length != 2 ||
                painel.PreviaCartao.Children.Count != 1 || painel.PreviaCartao.Children[0] is not Image { Source: not null } ||
                painel.PreviaCartao.IsHitTestVisible)
                throw new InvalidOperationException("A prévia precisa de uma saudação e um único cartão no corpo da mensagem.");
            escrita.Edicao.Corpo = painel.editor.Capturar();
            using var mensagem = escrita.Edicao.Montar(rascunho: true);
            if (!ArquivoDaMensagem.Referido(mensagem.HtmlBody, cartaoPng.Cid) ||
                mensagem.HtmlBody?.Split("Atenciosamente,").Length != 2)
                throw new InvalidOperationException("A prévia alterou a saudação ou a referência da imagem no rascunho.");
        }
        finally
        {
            painel.Desconectar();
            Raiz.Children.Remove(painel);
            await new IndiceDeEdicao(local.Cofre).RemoverAsync(escrita.Edicao.Conta.Id, escrita.Edicao.Id);
        }
    }
}
