using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Pmvni.Correio;
using MimeKit;
using Pmvni.Correio.Composicao;

namespace Pmvni.App;

public sealed partial class PaginaCorreio
{
    async Task IdentidadesAsync(Conta conta, string? sugerida = null)
    {
        var existentes = conta.Identidades;
        var selecao = Escolha("Remetente", existentes.Select(i => i.Endereco).Append("Adicionar identidade…"),
            Math.Max(0, Array.FindIndex(existentes, i => i.Endereco == sugerida)));
        if (!await PerguntarAsync("Identidades da conta", Campos(Legenda(conta.Endereco), selecao), "Continuar", glifo: Glifos.Conta)) return;
        var antiga = selecao.SelectedIndex < existentes.Length ? existentes[selecao.SelectedIndex] : null;
        var nome = new TextBox { Header = "Nome para exibição", Text = antiga?.Nome ?? conta.Nome };
        var endereco = CampoDeConta("EmailIdentidadeEndereco", "Endereço autorizado pelo provedor", antiga?.Endereco ?? "", antiga != null);
        var resposta = CampoDeConta("EmailIdentidadeResposta", "Receber as respostas em", antiga?.ResponderPara ?? "");
        var assinatura = new TextBox { Header = "Assinatura da identidade", Text = antiga?.Assinatura ?? "", AcceptsReturn = true,
            TextWrapping = TextWrapping.Wrap, MinHeight = 100, MaxHeight = 190 };
        var assinaturaHtml = new CheckBox { Content = "Assinatura em HTML", IsChecked = antiga != null && AssinaturasDaIdentidade.Html(antiga) };
        var seg = Opcoes.SegurancaIdentidades.FirstOrDefault(s => s.ContaId == conta.Id && s.Endereco == antiga?.Endereco);
        var vinculo = Opcoes.VinculosIdentidades.FirstOrDefault(v => v.ContaId == conta.Id && v.Endereco == antiga?.Endereco);
        var padrao = new CheckBox { Content = "Usar como remetente padrão", IsChecked = selecao.SelectedIndex == 0 };
        var citar = new CheckBox { Content = "Citar a mensagem original", IsChecked = vinculo?.Citar ?? true };
        var html = new CheckBox { Content = "Compor com formatação", IsChecked = vinculo?.FormatoHtml ?? true };
        var responder = new CheckBox { Content = "Assinatura nas respostas", IsChecked = vinculo?.AssinaturaNaResposta ?? true };
        var encaminhar = new CheckBox { Content = "Assinatura ao encaminhar", IsChecked = vinculo?.AssinaturaNoEncaminhamento ?? true };
        var pessoais = (await new ChavesOpenPgp(central.Cofre, conta.Id).ListarAsync(vida.Token))
            .Where(c => c.Privada && c.Endereco.Equals(antiga?.Endereco, StringComparison.OrdinalIgnoreCase)).ToArray();
        var usarPgp = Array.FindIndex(pessoais, c => c.Impressao == seg?.ImpressaoOpenPgp);
        bool naoConfirmada = usarPgp < 0 && (!string.IsNullOrWhiteSpace(seg?.ImpressaoOpenPgp) ||
            seg is { ImpressaoOpenPgp: null } && !string.IsNullOrWhiteSpace(seg.ChavePgp) &&
            string.IsNullOrWhiteSpace(seg.CertificadoAssinatura) && string.IsNullOrWhiteSpace(seg.CertificadoCifra));
        var metodos = new List<string> { "S/MIME · certificados do Windows" };
        metodos.AddRange(pessoais.Select(c => "OpenPGP · " + c.Exibir));
        if (naoConfirmada) metodos.Add("OpenPGP · chave pendente de confirmação");
        var metodo = Escolha("Proteção da identidade", metodos, naoConfirmada ? metodos.Count - 1 : usarPgp + 1);
        var assinar = new CheckBox { Content = "Assinar digitalmente", IsChecked = seg?.Assinar ?? false };
        var cifrar = new CheckBox { Content = "Criptografar as mensagens", IsChecked = seg?.Criptografar ?? false };
        var certificadoAssinatura = new TextBox { Header = "Certificado de assinatura", Text = seg?.CertificadoAssinatura ?? "",
            PlaceholderText = "Nome ou impressão digital" };
        var certificadoCifra = new TextBox { Header = "Certificado de criptografia", Text = seg?.CertificadoCifra ?? "",
            PlaceholderText = "Nome ou impressão digital" };
        var leitura = new CheckBox { Content = "Solicitar recibo de leitura", IsChecked = seg?.ReciboLeitura ?? false };
        var entrega = new CheckBox { Content = "Solicitar recibo de entrega", IsChecked = seg?.ReciboEntrega ?? false };
        var remover = new CheckBox { Content = "Remover este alias", Visibility = Ver(antiga != null && antiga.Endereco != conta.Endereco && existentes.Length > 1) };
        var certificados = Campos(certificadoAssinatura, certificadoCifra,
            Legenda("Deixe em branco para escolher pelo e-mail. Se indicar um certificado, o Editor vai exigir que ele esteja disponível para esta identidade."));
        var chavePgp = Legenda("");
        void AtualizarMetodo()
        {
            certificados.Visibility = Ver(metodo.SelectedIndex == 0);
            chavePgp.Text = metodo.SelectedIndex > 0 && metodo.SelectedIndex <= pessoais.Length
                ? pessoais[metodo.SelectedIndex - 1].Descricao
                : "Para usar OpenPGP, importe a chave pessoal protegida em Chaves OpenPGP no menu da conta e selecione-a aqui.";
        }
        metodo.SelectionChanged += (_, _) => AtualizarMetodo();
        AtualizarMetodo();
        var painel = Campos(nome, endereco, resposta, padrao, assinatura, assinaturaHtml, html, citar, responder, encaminhar, leitura, entrega,
            metodo, chavePgp, assinar, cifrar, certificados);
        if (naoConfirmada) painel.Children.Add(Legenda("A referência anterior foi preservada. Confirme a chave antes de usar a proteção desta identidade."));
        bool pendente = vinculo != null && (vinculo.RevisarSmtp || vinculo.RevisarPastas.Length > 0);
        var usarConta = new CheckBox { Content = "Usar os mesmos servidores e pastas da conta", IsChecked = vinculo == null ||
            (!pendente && vinculo.Pastas.Count == 0 && (vinculo.Smtp == null || vinculo.Smtp == conta.Smtp)) };
        if (vinculo != null)
        {
            painel.Children.Add(Legenda("Preferências anteriores desta identidade\n" +
                (vinculo.Smtp != null ? "SMTP " + vinculo.Smtp.Host + "\n" : "") +
                string.Join("\n", vinculo.Pastas.Select(x => $"{x.Key} · {x.Value}"))));
            if (pendente)
                painel.Children.Add(Legenda("Confirme na conta os vínculos que não puderam ser identificados. " +
                    string.Join(", ", (vinculo.RevisarSmtp ? new[] { "SMTP" } : []).Concat(vinculo.RevisarPastas.Select(p => p.ToString()))) +
                    ". Os destinos anteriores estão no relatório de migração."));
            painel.Children.Add(usarConta);
        }
        painel.Children.Add(remover);
        if (!await PerguntarAsync("Editar identidade", painel, "Salvar", glifo: Glifos.Conta)) return;
        var alias = new Identidade(nome.Text.Trim(), endereco.Text.Trim(),
            assinaturaHtml.IsChecked == true ? AssinaturasDaIdentidade.PrepararHtml(assinatura.Text) : assinatura.Text,
            resposta.Text.Trim().Length == 0 ? null : resposta.Text.Trim()) { AssinaturaHtml = assinaturaHtml.IsChecked == true };
        static bool Valido(string texto) => MailboxAddress.TryParse(texto, out var caixa) && caixa.Address == texto && texto.Contains('@');
        if (!Valido(alias.Endereco) || alias.ResponderPara is { } para && !Valido(para) ||
            antiga == null && existentes.Any(i => i.Endereco.Equals(alias.Endereco, StringComparison.OrdinalIgnoreCase)))
            throw new ArgumentException("Confira os endereços. Uma identidade não pode ser duplicada.");
        if (remover.IsChecked != true && vinculo != null && usarConta.IsChecked == true &&
            (pendente || vinculo.Smtp != null && vinculo.Smtp != conta.Smtp || vinculo.Pastas.Any(p => conta.Pastas.GetValueOrDefault(p.Key) != p.Value)) &&
            !await ConfirmarAsync("Confirmar os servidores da conta?", $"{alias.Endereco}\nAs novas mensagens usarão o SMTP {conta.Smtp.Host} e as pastas da conta {conta.Endereco}. Os vínculos anteriores desta identidade serão substituídos.", "Usar esta conta")) return;
        if (remover.IsChecked == true && !await ConfirmarAsync("Remover alias?", alias.Endereco, "Remover")) return;
        var lista = existentes.ToList();
        if (antiga != null) lista.Remove(antiga);
        if (remover.IsChecked != true) lista.Insert(padrao.IsChecked == true ? 0 : lista.Count, alias);
        var nova = conta with { Identidades = lista.ToArray() };
        var escolhida = metodo.SelectedIndex > 0 && metodo.SelectedIndex <= pessoais.Length ? pessoais[metodo.SelectedIndex - 1] : null;
        if (remover.IsChecked != true && escolhida != null &&
            (assinar.IsChecked == true && !escolhida.Assina || cifrar.IsChecked == true && !escolhida.Cifra))
            throw new InvalidOperationException("A chave escolhida não permite a assinatura ou a criptografia solicitada.");
        string? impressao = metodo.SelectedIndex == 0 ? "" : escolhida?.Impressao ?? seg?.ImpressaoOpenPgp;
        if (remover.IsChecked != true && impressao == "" && (naoConfirmada || usarPgp >= 0) &&
            !await ConfirmarAsync("Usar S/MIME nesta identidade?", "As novas mensagens usarão os certificados do Windows. As chaves OpenPGP disponíveis serão mantidas.", "Usar S/MIME")) return;
        var protecao = new SegurancaIdentidade(conta.Id, alias.Endereco, assinar.IsChecked == true, cifrar.IsChecked == true,
            certificadoAssinatura.Text.Trim(), certificadoCifra.Text.Trim(), seg?.ChavePgp ?? "", leitura.IsChecked == true, entrega.IsChecked == true)
        { ImpressaoOpenPgp = impressao };
        var v = new VinculoIdentidade(conta.Id, alias.Endereco, usarConta.IsChecked == true ? null : vinculo?.Smtp,
            usarConta.IsChecked == true ? [] : vinculo?.Pastas ?? [], html.IsChecked == true, citar.IsChecked == true,
            responder.IsChecked == true, encaminhar.IsChecked == true)
        {
            RevisarSmtp = usarConta.IsChecked != true && vinculo?.RevisarSmtp == true,
            RevisarPastas = usarConta.IsChecked == true ? [] : vinculo?.RevisarPastas ?? []
        };
        await central.SalvarContaAsync(nova, null, vida.Token);
        await central.AlterarAsync(o => o with
        {
            SegurancaIdentidades = remover.IsChecked == true ? o.SegurancaIdentidades.Where(x => x != seg).ToArray() :
                [.. o.SegurancaIdentidades.Where(x => x != seg), protecao],
            VinculosIdentidades = remover.IsChecked == true ? o.VinculosIdentidades.Where(x => x != vinculo).ToArray() :
                [.. o.VinculosIdentidades.Where(x => x != vinculo), v]
        }, vida.Token);
        await AreaAsync(5);
    }

    async Task MapearPastasAsync(Conta conta)
    {
        var ct = vida.Token;
        await CarregarPastasAsync(ct, true);
        var nomes = PastasDe(conta.Id).Where(p => p.Selecionavel && p.Nome != "INBOX").Select(p => p.Nome)
            .Concat(conta.Pastas.Values.Where(n => n != "INBOX")).Distinct().Prepend("Automática pelo servidor").ToArray();
        var painel = Campos(Legenda(conta.Endereco, true), Legenda("Confira os destinos. Uma pasta configurada será preservada mesmo sem conexão."));
        Dictionary<FuncaoPasta, ComboBox> escolhas = [];
        foreach (var papel in new[] { FuncaoPasta.Enviados, FuncaoPasta.Rascunhos, FuncaoPasta.Modelos, FuncaoPasta.Arquivo, FuncaoPasta.Spam, FuncaoPasta.Lixeira })
        {
            string nome = NomePasta(new("", papel), "");
            if (PastasDe(conta.Id).FirstOrDefault(p => p.Funcao == papel) is { } p) nome += "   ·   " + p.Nome;
            escolhas[papel] = Escolha(nome, nomes, Math.Max(0, Array.IndexOf(nomes, conta.Pastas.GetValueOrDefault(papel))));
            painel.Children.Add(escolhas[papel]);
        }
        if (!await PerguntarAsync("Pastas especiais", painel, "Salvar", glifo: Glifos.Pasta)) return;
        var alteradas = new Dictionary<FuncaoPasta, string>(conta.Pastas);
        foreach (var (funcao, escolha) in escolhas)
        {
            if (escolha.SelectedIndex <= 0) alteradas.Remove(funcao);
            else alteradas[funcao] = nomes[escolha.SelectedIndex];
        }
        if (alteradas.Values.Distinct().Count() != alteradas.Count) throw new ArgumentException("Escolha pastas diferentes para cada função.");
        await central.SalvarContaAsync(conta with { Pastas = alteradas }, null, ct);
        consultadas.Remove(conta.Id);
        await AreaAsync(5);
    }

    async Task RegrasAsync(string id)
    {
        var existentes = Opcoes.Regras.Where(r => r.ContaId == id).ToArray();
        var selecionar = Escolha("Regra", existentes.Select(r => r.ToString()).Prepend("Criar regra…"));
        if (!await PerguntarAsync("Regras locais", Campos(Legenda("Aplicadas a novas mensagens não lidas enquanto o Editor está aberto, na ordem indicada. A primeira movimentação encerra as regras."), selecionar), "Continuar", glifo: Glifos.Filtro)) return;
        var antiga = selecionar.SelectedIndex > 0 ? existentes[selecionar.SelectedIndex - 1] : null;
        await CarregarPastasAsync(vida.Token, false);
        var nome = new TextBox { Header = "Nome", Text = antiga?.Nome ?? "" };
        var de = new TextBox { Header = "Remetente contém", Text = antiga?.De ?? "" };
        var para = new TextBox { Header = "Para ou Cc contém", Text = antiga?.Para ?? "" };
        var assunto = new TextBox { Header = "Assunto contém", Text = antiga?.Assunto ?? "" };
        var pastas = PastasDe(id).Where(p => p.Selecionavel && p.Funcao != FuncaoPasta.Entrada).Select(p => p.Nome)
            .Concat(antiga?.Pasta == null ? [] : new[] { antiga.Pasta }).Distinct().ToList();
        var destino = Escolha("Mover para", pastas.Prepend("Manter na Entrada"), 1 + pastas.IndexOf(antiga?.Pasta ?? ""));
        var catalogo = Opcoes.Catalogo(id, resumos, ChavesDaEntrada(id)).ToList();
        if (antiga?.Etiqueta is { } anterior && catalogo.All(x => x.Chave != anterior))
        {
            var ausente = Etiqueta.Desconhecida(id, anterior);
            catalogo.Add(Opcoes.ChaveAnteriorSemMarcador(id, anterior) ?
                ausente with { Nome = "Escolha um marcador · chave anterior " + anterior } : ausente);
        }
        var et = Escolha("Aplicar etiqueta", catalogo.Select(t => t.Nome).Prepend("Sem alteração"), 1 + catalogo.FindIndex(e => e.Chave == antiga?.Etiqueta));
        var lida = new CheckBox { Content = "Marcar como lida", IsChecked = antiga?.MarcarLida ?? false };
        var ativa = new CheckBox { Content = "Regra ativa", IsChecked = antiga?.Ativa ?? true };
        var excluir = new CheckBox { Content = "Excluir regra", Visibility = Ver(antiga != null) };
        if (!await PerguntarAsync("Regra de recebimento", Campos(nome, de, para, assunto, destino, et, lida, ativa, excluir), "Salvar", glifo: Glifos.Filtro)) return;
        var regra = new RegraLocal(id, nome.Text.Trim(), de.Text.Trim(), para.Text.Trim(), assunto.Text.Trim(),
            destino.SelectedIndex > 0 ? pastas[destino.SelectedIndex - 1] : null, et.SelectedIndex > 0 ? catalogo[et.SelectedIndex - 1].Chave : null,
            lida.IsChecked == true, ativa.IsChecked == true);
        if (excluir.IsChecked == true)
        {
            if (!await ConfirmarAsync("Excluir regra?", antiga!.Nome, "Excluir")) return;
        }
        else if (regra.Ativa && Opcoes.ChaveAnteriorSemMarcador(id, regra.Etiqueta))
            throw new ArgumentException("A chave anterior não corresponde a um marcador do Gmail. Escolha o marcador antes de ativar a regra.");
        else if (regra.Nome.Length == 0 || regra.De.Length + regra.Para.Length + regra.Assunto.Length == 0 ||
            regra.Pasta == null && regra.Etiqueta == null && !regra.MarcarLida)
            throw new ArgumentException("Informe o nome, um critério e ao menos uma ação.");
        await central.AlterarAsync(o => o with { Regras = excluir.IsChecked == true ? o.Regras.Where(r => r != antiga).ToArray() :
            antiga == null ? [.. o.Regras, regra] : o.Regras.Select(r => r == antiga ? regra : r).ToArray() }, vida.Token);
    }

    async Task PendenciasAsync(string id)
    {
        var ct = vida.Token;
        var pendentes = await central.Entrega.PendentesAsync(id, ct);
        if (pendentes.Count == 0) { await compositor.ExibirPendenciasAsync(id, ct); return; }
        var lista = new ListView { MaxHeight = 300, SelectionMode = ListViewSelectionMode.Single };
        foreach (var p in pendentes)
        {
            var titulo = p.Aceite == AceiteSmtp.Incerto ? "Envio a confirmar" :
                p.Aceite == AceiteSmtp.Parcial ? "Aceite parcial" : "Enviado. Cópia em Enviados pendente.";
            var detalhe = Legenda($"{p.Data.LocalDateTime:g} · {titulo}\n" +
                (p.CopiaConfirmada ? "Cópia confirmada." : "Confira Enviados.") +
                (p.Recusados.Length == 0 ? "" : "\nRecusados · " + string.Join(", ", p.Recusados)));
            detalhe.Margin = new(0, 5, 0, 5);
            lista.Items.Add(detalhe);
        }
        lista.SelectedIndex = 0;
        var d = new ContentDialog { Title = "Envios para conferir", Content = lista, XamlRoot = XamlRoot,
            PrimaryButtonText = "Revisar", SecondaryButtonText = "Rascunhos", CloseButtonText = "Fechar" };
        var acao = await dialogos.MostrarAsync(d, Glifos.Pendente);
        if (acao == ContentDialogResult.Secondary) { await compositor.ExibirPendenciasAsync(id, ct); return; }
        if (acao != ContentDialogResult.Primary || lista.SelectedIndex < 0) return;
        var selecionada = pendentes[lista.SelectedIndex];
        using var mime = await central.Entrega.LerPendenteAsync(id, selecionada.Id, ct);
        if (mime == null) throw new InvalidOperationException("A pendência já foi resolvida.");
        bool incerto = selecionada.Aceite == AceiteSmtp.Incerto;
        var destinos = "Para " + mime.To + (mime.Cc.Count == 0 ? "" : "\nCc " + mime.Cc) +
            (mime.Bcc.Count == 0 ? "" : "\nCco " + mime.Bcc);
        var painel = Campos(Legenda(mime.Subject ?? "(Sem assunto)", true), Legenda(destinos),
            Legenda("A conferência não reenvia a mensagem."), Legenda(selecionada.CopiaConfirmada ?
                "Enviados contém a mensagem. Marque como resolvida após conferir os destinatários." :
                incerto ? "Confira no servidor antes de decidir sobre um novo envio." :
                "Verificaremos o servidor e tentaremos apenas registrar a cópia ausente."));
        if (selecionada.Recusados.Length != 0)
            painel.Children.Add(Legenda("O servidor recusou " + string.Join(", ", selecionada.Recusados) +
                (selecionada.CopiaConfirmada ? ". Resolva a pendência só depois de tratar essas recusas. O rascunho original será removido se não tiver sido alterado." : "."), true));
        var revisar = new ContentDialog { Title = "Revisar envio", XamlRoot = XamlRoot, Content = painel,
            PrimaryButtonText = selecionada.CopiaConfirmada ? "Resolver" : incerto ? "Conferir" : "Salvar cópia",
            SecondaryButtonText = "Salvar EML", CloseButtonText = "Cancelar" };
        var resposta = await dialogos.MostrarAsync(revisar, Glifos.Desfazer);
        if (resposta == ContentDialogResult.Secondary)
        {
            await SalvarArquivoAsync("Mensagem.eml", (stream, token) => mime.WriteToAsync(stream, token), ct);
            return;
        }
        if (resposta != ContentDialogResult.Primary) return;
        if (selecionada.CopiaConfirmada)
        {
            await central.Entrega.ResolverAposRevisaoAsync(id, selecionada.Id, ct);
            Informar("Conferência registrada. A mensagem não foi reenviada.");
            return;
        }
        var resultado = await central.Entrega.ReconciliarAsync(id, selecionada.Id, !incerto, ct);
        Informar(resultado.Mensagem);
        if (!incerto) return;
        var revisada = (await central.Entrega.PendentesAsync(id, ct)).SingleOrDefault(p => p.Id == selecionada.Id);
        if (revisada == null) return;
        if (revisada.CopiaConfirmada)
        {
            Informar("Cópia localizada em Enviados. Confira os destinatários antes de marcar a pendência como resolvida.");
            return;
        }
        bool parcial = revisada.Recusados.Length != 0;
        var decidir = new ContentDialog { Title = "Entrega sem confirmação", XamlRoot = XamlRoot,
            Content = Campos(Legenda(parcial
                    ? "O servidor recusou " + string.Join(", ", revisada.Recusados) + ". Verifique se os demais receberam a mensagem."
                    : "A mensagem ainda pode chegar. Antes de agir, confira com os destinatários."),
                Legenda(parcial ? "Use Recebido se todos os demais confirmaram. A entrega ficará parcial e o rascunho será mantido. Se preparar outra mensagem, retire quem já recebeu."
                    : "Se recebeu a confirmação, registre apenas a cópia em Enviados. Caso contrário, você pode preparar outra mensagem. Um novo envio pode chegar em duplicidade.")),
            PrimaryButtonText = "Recebido", SecondaryButtonText = "Preparar outra",
            CloseButtonText = "Aguardar", DefaultButton = ContentDialogButton.Close };
        var decisao = await dialogos.MostrarAsync(decidir, Glifos.Pendente);
        if (decisao == ContentDialogResult.Primary)
        {
            if (!await ConfirmarAsync("Registrar uma cópia em Enviados?",
                parcial ? "O servidor recusou " + string.Join(", ", revisada.Recusados) +
                    ". Confirme somente se todos os demais receberam. A entrega ficará parcial e o rascunho continuará disponível para revisão." :
                    "Use esta opção somente se todos os destinatários confirmaram o recebimento. A entrega será registrada manualmente.",
                "Registrar cópia")) return;
            Informar((await central.Entrega.ConfirmarRecebimentoAsync(id, selecionada.Id, ct, parcial)).Mensagem);
        }
        else if (decisao == ContentDialogResult.Secondary && await ConfirmarAsync("Criar uma nova mensagem?",
            "Revise os destinatários e remova quem já recebeu. O envio anterior continuará pendente e protegido.", "Abrir para revisar"))
        {
            var revisarNovamente = await central.Entrega.ReconciliarAsync(id, selecionada.Id, false, ct);
            if (revisarNovamente.Estado != EstadoEnvio.AConfirmar ||
                !(await central.Entrega.PendentesAsync(id, ct)).Any(p => p.Id == selecionada.Id && !p.CopiaConfirmada))
            {
                Informar("O servidor encontrou a cópia durante a revisão. Confira Enviados.");
                return;
            }
            await compositor.UsarModeloAsync(id, mime, ct);
        }
    }
}
