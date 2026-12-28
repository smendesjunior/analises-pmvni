using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Pmvni.Correio;
using MimeKit;
using Pmvni.Correio.Migracao;

namespace Pmvni.App;

public sealed partial class PaginaCorreio
{
    internal void ExibirProgressoPerfil(string? etapa)
    {
        ProgressoPerfil.Text = etapa == null ? "" : $"Importando o perfil anterior em segundo plano · {etapa}";
        ProgressoPerfil.Visibility = Ver(etapa != null);
    }

    internal void PerfilImportado()
    {
        if (!Ativa) return;
        if (paginaAuxiliar == 6 && Opcoes.Contas.Length > 0) Fazer(EntradaAsync);
        else
        {
            if (paginaAuxiliar == 0) MontarPastas();
            Informar("Perfil importado. Confira as contas e o relatório em Ajustes › E-mail.");
        }
    }

    sealed record GrupoMigracao(ResumoContaMigrada Conta, bool Filtros)
    {
        public override string ToString() => (Filtros ? $"Filtros anteriores ({Conta.FiltrosPendentes.Length})" :
            $"Vínculos anteriores ({Conta.VinculosPendentes.Length})") + " · " + Conta.Endereco;
    }

    async Task MigracaoAsync()
    {
        if (ProgressoPerfil.Visibility == Visibility.Visible)
        {
            Informar("A importação já está em andamento. Você pode continuar usando o E-mail.");
            return;
        }
        var migrador = new MigradorCorreio(raiz);
        var ct = vida.Token;
        var relatorio = await migrador.UltimoAsync(central, ct);
        if (relatorio == null)
        {
            var inventario = await migrador.InventariarAsync(ct);
            if (!inventario.Encontrado) { Informar(inventario.Resumo); return; }
            var corpo = Campos(Legenda(inventario.Resumo, true));
            foreach (var conta in inventario.Contas) corpo.Children.Add(Legenda(conta.ToString()));
            foreach (var aviso in inventario.Avisos) corpo.Children.Add(Legenda(aviso));
            corpo.Children.Add(Legenda("Feche o cliente anterior. O Editor verificará a cópia de segurança antes de importar. O perfil original e o servidor permanecem intactos. Conecte as contas que ainda não têm acesso no Editor."));
            if (!await PerguntarAsync("Migrar e-mail do Editor", corpo, "Copiar e importar", glifo: Glifos.Importar)) return;
            await TrabalharAsync(async token =>
            {
                var progresso = new Progress<string>(s => { if (Ativa && operacao != null) Situacao.Text = s; });
                relatorio = await migrador.ImportarAsync(central, progresso, token);
            });
            if (!Ativa || relatorio == null) return;
            await AreaAsync(5);
        }
        while (Ativa)
        {
            var dados = Campos(Legenda(relatorio.Resumo, true), Legenda("Cópia verificada · " + relatorio.Backup));
            var opcoes = new List<object>();
            if (relatorio.Pendentes.Length > 0) opcoes.Add($"Recuperar mensagens locais ({relatorio.Pendentes.Length})");
            opcoes.AddRange(relatorio.AssinaturasPendentes);
            var porConta = new HashSet<string>();
            foreach (var conta in relatorio.Contas)
            {
                dados.Children.Add(Legenda(conta.Endereco + "\n" + conta, true));
                if (conta.VinculosPendentes.Length > 0) opcoes.Add(new GrupoMigracao(conta, false));
                if (conta.FiltrosPendentes.Length > 0) opcoes.Add(new GrupoMigracao(conta, true));
                foreach (var alerta in conta.Avisos)
                {
                    dados.Children.Add(Legenda(alerta));
                    porConta.Add(alerta);
                }
            }
            foreach (var alerta in relatorio.Avisos.Except(porConta)) dados.Children.Add(Legenda(alerta));
            var recuperar = Escolha("Revisão e recuperação assistida", opcoes);
            AutomationProperties.SetAutomationId(recuperar, "EmailMigracaoRevisao");
            if (opcoes.Count > 0) dados.Children.Insert(1, recuperar);
            var d = new ContentDialog { XamlRoot = XamlRoot, Title = "Relatório da migração", Content = new ScrollViewer { Content = dados,
                MaxHeight = Math.Max(130, Math.Min(400, XamlRoot.Size.Height - 260)) }, PrimaryButtonText = "Revisar",
                IsPrimaryButtonEnabled = opcoes.Count > 0, SecondaryButtonText = "Reverter", CloseButtonText = "Fechar" };
            var escolha = await dialogos.MostrarAsync(d, Glifos.Importar);
            if (escolha == ContentDialogResult.None || !Ativa) return;
            if (escolha == ContentDialogResult.Primary)
            {
                if (recuperar.SelectedItem is GrupoMigracao grupo)
                {
                    await RevisarConfiguracaoAsync(grupo);
                    relatorio = await migrador.UltimoAsync(central, ct);
                    if (relatorio == null) return;
                }
                else if (recuperar.SelectedItem is AssinaturaPendente item)
                {
                    var conta = Opcoes.Contas.Single(c => c.Id == item.ContaId);
                    if (!await ConfirmarAsync("Recuperar assinatura?", $"{conta.Endereco}\nIdentidade {item.Endereco}\n{item.Motivo}\n" +
                        "Escolha um arquivo de texto, HTML com imagens incorporadas ou uma imagem PNG, JPEG ou GIF.", "Escolher arquivo")) continue;
                    if (await dialogos.AbrirArquivoAsync(".txt;.htm;.html;.png;.jpg;.jpeg;.gif") is not { } caminho) continue;
                    var nome = Path.GetFileName(caminho);
                    if (!await ConfirmarAsync("Usar esta assinatura?", nome + "\n" + item.Endereco +
                        "\nConfira a assinatura antes do próximo envio.", "Importar")) continue;
                    await using var fluxo = new FileStream(caminho, FileMode.Open, FileAccess.Read, FileShare.Read, 65536, true);
                    await migrador.RecuperarAssinaturaAsync(central, item, nome, fluxo, ct);
                    relatorio = await migrador.UltimoAsync(central, ct);
                    if (relatorio == null) return;
                    await AreaAsync(5);
                    Informar("Assinatura recuperada para " + item.Endereco, InfoBarSeverity.Success);
                }
                else await RevisarLocaisAsync(migrador, relatorio.Pendentes);
                continue;
            }
            if (!await ConfirmarAsync("Reverter a importação?", "Os dados importados sem edições serão retirados da configuração nova. O perfil original, a cópia de segurança e as ações confirmadas no servidor ficam preservados.", "Reverter")) continue;
            if (!await compositor.PrepararSaidaAsync()) return;
            await migrador.RestaurarAsync(central, ct);
            await central.SincronizarContasAsync(ct);
            navegacao.Abas.RemoveAll(a => Opcoes.Contas.All(c => c.Id != a.ContaId));
            consultadas.Clear();
            pastas.Clear();
            await AreaAsync(5);
            Informar("Importação revertida. O perfil anterior permanece disponível.", InfoBarSeverity.Success);
            return;
        }
    }

    async Task RevisarConfiguracaoAsync(GrupoMigracao grupo)
    {
        var conta = Opcoes.Contas.FirstOrDefault(c => c.Id == grupo.Conta.Id);
        object[] itens = grupo.Filtros ? grupo.Conta.FiltrosPendentes : grupo.Conta.VinculosPendentes;
        var lista = new ListView { ItemsSource = itens, SelectionMode = ListViewSelectionMode.Single, MaxHeight = 168 };
        AutomationProperties.SetName(lista, grupo.Filtros ? "Filtros não convertidos" : "Vínculos a revisar");
        AutomationProperties.SetAutomationId(lista, grupo.Filtros ? "EmailMigracaoFiltros" : "EmailMigracaoVinculos");
        var detalhes = Legenda("");
        detalhes.IsTextSelectionEnabled = true;
        var pesquisa = new TextBox { Header = grupo.Filtros ? "Pesquisar filtro" : "Pesquisar identidade ou destino" };
        string Descricao(object? item) => item switch
        {
            FiltroAnterior f => $"{f}\n{f.Condicao}\n{string.Join("\n", f.Acoes)}\n{f.Motivo}",
            VinculoAnterior v => $"{v}\n{v.Origem}\n{v.Motivo}",
            _ => "Selecione um item para ver os detalhes."
        };
        var conteudo = Campos(Legenda(grupo.Conta.Endereco, true), Legenda(grupo.Filtros ?
            "Estes filtros ficaram na cópia. Consulte as condições e ações antes de criar uma nova regra." :
            "Este é o registro do perfil anterior. Confira em Identidades os vínculos atuais e as confirmações pendentes."),
            pesquisa, lista, detalhes);
        var dialogo = new ContentDialog
        {
            XamlRoot = XamlRoot, Title = grupo.Filtros ? "Filtros anteriores" : "Vínculos anteriores",
            Content = new ScrollViewer { Content = conteudo, MaxHeight = Math.Max(145, Math.Min(XamlRoot.Size.Height - 255, 540)),
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled },
            PrimaryButtonText = grupo.Filtros ? "Regras locais" : "Identidades", CloseButtonText = "Voltar",
            DefaultButton = ContentDialogButton.Close, IsPrimaryButtonEnabled = false
        };
        void Atualizar()
        {
            detalhes.Text = Descricao(lista.SelectedItem);
            dialogo.IsPrimaryButtonEnabled = conta != null && lista.SelectedItem != null;
        }
        lista.SelectionChanged += (_, _) => Atualizar();
        lista.SelectedIndex = 0;
        Atualizar();
        pesquisa.TextChanged += (_, _) =>
        {
            lista.ItemsSource = pesquisa.Text.Length == 0 ? itens :
                itens.Where(i => Pesquisa.Contem(Descricao(i), pesquisa.Text)).ToArray();
            lista.SelectedIndex = lista.Items.Count == 0 ? -1 : 0;
            Atualizar();
        };
        if (await dialogos.MostrarAsync(dialogo, grupo.Filtros ? Glifos.Filtro : Glifos.Conta) != ContentDialogResult.Primary ||
            !Ativa || conta == null) return;
        if (grupo.Filtros) await RegrasAsync(conta.Id);
        else if (lista.SelectedItem is VinculoAnterior vinculo) await IdentidadesAsync(conta, vinculo.Endereco);
    }

    async Task RevisarLocaisAsync(MigradorCorreio migrador, ItemLocal[] locais)
    {
        var lista = new ListView { ItemsSource = locais, SelectionMode = ListViewSelectionMode.Single, MaxHeight = 174 };
        AutomationProperties.SetName(lista, "Mensagens locais preservadas");
        AutomationProperties.SetAutomationId(lista, "EmailMigracaoLocais");
        var pesquisa = new TextBox { Header = "Pesquisar por assunto, remetente ou pasta" };
        pesquisa.TextChanged += (_, _) =>
        {
            var texto = pesquisa.Text.Trim();
            lista.ItemsSource = texto.Length == 0 ? locais : locais.Where(i => Pesquisa.Contem(i.Assunto, texto) ||
                Pesquisa.Contem(i.Remetente, texto) || Pesquisa.Contem(i.Pasta, texto)).ToArray();
        };
        var detalhes = Legenda("Selecione uma mensagem.");
        detalhes.IsTextSelectionEnabled = true;
        var conta = Escolha("Conta de destino para recuperação", [], -1);
        AutomationProperties.SetAutomationId(conta, "EmailMigracaoDestino");
        var d = new ContentDialog { XamlRoot = XamlRoot, Title = "Mensagens locais para revisão",
            Content = new ScrollViewer { Content = Campos(Legenda("Salvar EML extrai uma cópia local. Para recuperar no servidor, escolha a conta e confirme uma pasta."),
                pesquisa, lista, detalhes, conta), MaxHeight = Math.Max(145, Math.Min(XamlRoot.Size.Height - 255, 540)),
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled },
            PrimaryButtonText = "Salvar EML", SecondaryButtonText = "Recuperar", CloseButtonText = "Voltar",
            DefaultButton = ContentDialogButton.Close, IsPrimaryButtonEnabled = false, IsSecondaryButtonEnabled = false };
        void Mudou()
        {
            d.IsPrimaryButtonEnabled = lista.SelectedItem is ItemLocal;
            d.IsSecondaryButtonEnabled = d.IsPrimaryButtonEnabled && conta.SelectedItem is Conta;
        }
        int revisao = 0;
        MigradorCorreio.TentativaLocal? anterior = null;
        lista.SelectionChanged += (_, _) =>
        {
            var selecao = ++revisao;
            conta.Items.Clear();
            conta.SelectedIndex = -1;
            anterior = null;
            detalhes.Text = "Selecione uma mensagem.";
            if (lista.SelectedItem is ItemLocal local)
            {
                detalhes.Text = $"{local.Assunto}\n{local.Remetente} · {local.Data?.LocalDateTime:g} · {local.Bytes:N0} bytes\n" +
                    (local.Etiquetas.Length > 0 ? "Etiquetas anteriores · " + local.Etiquetas + "\n" : "") + local.Motivo;
                d.SecondaryButtonText = local.Funcao == FuncaoPasta.Modelos ? "Usar modelo" : "Recuperar";
                Fazer(async () =>
                {
                    var tentativa = await migrador.DestinoAnteriorAsync(central, local, vida.Token);
                    if (!Ativa || revisao != selecao) return;
                    anterior = tentativa;
                    foreach (var c in Opcoes.Contas.Where(c => local.Permite(c) && central.Ativa(c.Id) &&
                        (tentativa == null || tentativa.ContaId == c.Id))) conta.Items.Add(c);
                    if (tentativa != null)
                    {
                        var origem = Opcoes.Contas.FirstOrDefault(c => c.Id == tentativa.ContaId);
                        detalhes.Text += (tentativa.Confirmada ? "\nCópia confirmada em " : "\nTentativa sem confirmação em ") +
                            $"{origem?.Endereco ?? "conta anterior"} · {tentativa.Pasta}. A conferência não repete a cópia.";
                        d.SecondaryButtonText = "Conferir";
                    }
                    if (conta.Items.Count == 0) detalhes.Text += "\nAutentique a conta de destino para recuperar no servidor.";
                });
            }
            Mudou();
        };
        conta.SelectionChanged += (_, _) => Mudou();
        var escolha = await dialogos.MostrarAsync(d, Glifos.Restaurar);
        revisao++;
        if (!Ativa || lista.SelectedItem is not ItemLocal item || escolha == ContentDialogResult.None) return;
        if (escolha == ContentDialogResult.Primary)
        {
            await SalvarArquivoAsync("Mensagem recuperada.eml", (fluxo, token) => migrador.SalvarLocalAsync(item, fluxo, token), vida.Token);
            return;
        }
        if (conta.SelectedItem is not Conta selecionada || !item.Permite(selecionada) || !central.Ativa(selecionada.Id)) return;
        if (item.Funcao == FuncaoPasta.Modelos)
        {
            if (!await ConfirmarAsync("Usar modelo em uma nova mensagem?", item.Assunto + "\n" + selecionada.Endereco +
                "\nConfira os destinatários e os dados antes de enviar.", "Abrir para revisão")) return;
            await using var fluxo = central.Cofre.Temporario();
            await migrador.SalvarLocalAsync(item, fluxo, vida.Token);
            fluxo.Position = 0;
            await compositor.UsarModeloAsync(selecionada.Id,
                await MimeMessage.LoadAsync(fluxo, MimeContentStorage.Source, vida.Token), vida.Token);
            return;
        }
        var candidatas = (await central.PastasAsync(selecionada.Id, vida.Token)).Where(p => p.Selecionavel &&
            p.Funcao is not (FuncaoPasta.Lixeira or FuncaoPasta.Spam or FuncaoPasta.Todas)).ToArray();
        PastaRemota destino;
        if (anterior != null)
            destino = candidatas.SingleOrDefault(p => p.Nome == anterior.Pasta)
                ?? throw new InvalidOperationException("A pasta anterior não está disponível. Confira no servidor.");
        else
        {
            var selecionar = Escolha("Pasta do servidor", candidatas.Select(p => p.Nome), -1);
            if (!await PerguntarAsync("Recuperar uma mensagem", Campos(Legenda(item.Assunto, true),
                Legenda($"{item.Remetente}\nPasta anterior · {item.Pasta}\nConta de destino · {selecionada.Endereco}"),
                selecionar, Legenda("A recuperação copia para o IMAP e tenta manter leitura, estrela e etiquetas. Não haverá envio SMTP.")),
                "Continuar", glifo: Glifos.Importar)) return;
            if (selecionar.SelectedIndex < 0) { Informar("Selecione uma pasta no servidor."); return; }
            destino = candidatas[selecionar.SelectedIndex];
            if (!await ConfirmarAsync("Confirmar a cópia?", (item.ContaSugerida == null ?
                "A conta de origem não foi identificada com certeza. Confira a mensagem e o destino.\n" : "") +
                $"{item.Assunto}\n{selecionada.Endereco} · {destino.Nome}", "Copiar")) return;
        }
        ResultadoCopiaLocal? resultado = null;
        await TrabalharAsync(async token =>
        {
            resultado = await migrador.RecuperarLocalAsync(central, item, selecionada, destino, token);
        });
        if (Ativa && resultado != null)
            await dialogos.MostrarAsync(new ContentDialog { XamlRoot = XamlRoot, Title = "Recuperação de mensagem",
                Content = Campos(Legenda(selecionada.Endereco, true), Legenda(resultado.Mensagem)), CloseButtonText = "Voltar" },
                resultado.Conferir ? Glifos.Alerta : Glifos.Restaurar);
    }

    async Task ImportarMensagemAsync(Conta conta, MimeMessage mensagem)
    {
        var ct = vida.Token;
        var sessao = central.Sessao(conta.Id);
        var candidatas = (await central.PastasAsync(conta.Id, ct)).Where(p => p.Selecionavel &&
            p.Funcao is not (FuncaoPasta.Lixeira or FuncaoPasta.Spam or FuncaoPasta.Todas)).ToList();
        var selecionar = Escolha("Pasta do servidor", candidatas.Select(p => p.Nome), -1);
        if (!await PerguntarAsync("Copiar uma mensagem para o IMAP", Campos(Legenda(conta.Endereco, true),
            Legenda($"De {mensagem.From}\n{mensagem.Subject}\n{mensagem.Date.LocalDateTime:g}"), selecionar,
            Legenda("A mensagem será copiada apenas para a pasta escolhida. Não haverá envio SMTP.")), "Copiar", glifo: Glifos.Importar)
            || selecionar.SelectedIndex < 0) return;
        var pasta = candidatas[selecionar.SelectedIndex];
        if (!string.IsNullOrWhiteSpace(mensagem.MessageId) &&
            await sessao.ProcurarMessageIdAsync(pasta.Nome, mensagem.MessageId, ct) != null)
            throw new InvalidOperationException("Já existe uma mensagem com este identificador na pasta. Confira antes de continuar.");
        var chave = await sessao.AnexarAsync(pasta.Nome, mensagem, pasta.Funcao == FuncaoPasta.Rascunhos, ct);
        if (chave == null && !string.IsNullOrWhiteSpace(mensagem.MessageId))
            chave = await sessao.ProcurarMessageIdAsync(pasta.Nome, mensagem.MessageId, ct);
        if (chave is not { } c || (await sessao.ResumoAsync(c, ct)).Chave != c)
        {
            Informar("Confira a pasta antes de repetir. Não foi possível verificar a cópia pelo UID.", InfoBarSeverity.Warning);
            return;
        }
        Informar("Mensagem confirmada em " + pasta.Nome + ".", InfoBarSeverity.Success);
    }
}
