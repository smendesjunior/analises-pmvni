using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Pmvni.Correio;

namespace Pmvni.App;

public sealed partial class PaginaCorreio
{
    internal static DefinicaoFaixa FaixaEmail(string categoria = "") => GlifosDoCorreio.Faixa(categoria);
    // O lote da lista continua selecionado ao abrir a leitura pelo menu.
    // Apenas a aba visível pode ser o destino de um comando ou atalho.
    bool DestinoDaFaixaVisivel()
    {
        if (carregando && !ResultadosDisponiveis || Paineis.Visibility != Visibility.Visible || aba?.Tipo == TipoAbaEmail.Anexo) return false;
        return alvo == null ? PainelLista.Visibility == Visibility.Visible :
            Leitura.Visibility == Visibility.Visible && conversa != null;
    }

    Resumo[] Selecionadas()
    {
        if (!Ativa || !DestinoDaFaixaVisivel()) return [];
        if (alvo is { } c)
            return conversa?.Cartoes.SelectMany(a => a.Ocorrencias).FirstOrDefault(r => r.Chave == c) is { } m ? [m] : [];
        return MensagensDaLista();
    }

    // A seleção representa as mensagens das linhas marcadas. Não inclua as outras
    // mensagens da conversa ou cópias da mesma mensagem em outras pastas.
    static Resumo[] MensagensDasLinhas(IEnumerable<LinhaMensagemEmail> itens) =>
        itens.Select(l => l.Mensagem).DistinctBy(m => m.Chave).ToArray();

    Resumo[] MensagensDaLista(Resumo? acionada = null)
    {
        if (Lista.SelectionMode == ListViewSelectionMode.Multiple)
        {
            var marcadas = MensagensDasLinhas(Lista.SelectedItems.OfType<LinhaMensagemEmail>());
            if (acionada == null || marcadas.Any(m => m.Chave == acionada.Chave)) return marcadas;
        }
        // O menu e os botões de uma linha fora do lote atuam só nessa linha.
        if (acionada != null) return [acionada];
        return Lista.SelectedItem is LinhaMensagemEmail linha ? [linha.Mensagem] : [];
    }

    // Uma leitura da seleção por atualização síncrona. Nada é mantido entre eventos.
    // ExecutarAsync e os atalhos sempre voltam a validar a seleção que está visível.
    internal static void SincronizarComandos(FaixaDeOpcoes controle, PaginaCorreio? pagina)
    {
        var modelo = FaixaEmail(pagina?.Categoria ?? "");
        controle.AtualizarAbasDoCorreio(modelo);
        var itens = pagina?.Selecionadas() ?? [];
        foreach (var comando in Faixas.Comandos(modelo))
        {
            if (!comando.Id.StartsWith("correio.", StringComparison.Ordinal)) continue;
            controle.Habilitar(comando.Id, pagina?.HabilitadoPara(comando.Id, itens) == true);
            if (comando.Tipo == TipoComando.Alternar)
                controle.Ligar(comando.Id, pagina?.LigadoPara(comando.Id, itens) == true);
        }
        controle.EtiquetasDoCorreio(pagina?.MarcasDaSelecao(itens) ?? []);
    }

    internal bool Habilitado(string id) => HabilitadoPara(id, null);

    bool HabilitadoPara(string id, Resumo[]? selecao)
    {
        if (!Ativa) return false;
        if (id is ComandosApp.CorreioEmail or ComandosApp.CorreioAjustes or "correio.contas" or "correio.adicionarConta") return true;
        if (id is ComandosApp.CorreioPessoas or ComandosApp.CorreioCalendario or ComandosApp.CorreioTarefas or ComandosApp.CorreioConversa)
            return ContaAtual != null;
        if (operacao != null) return false;
        if (id == "correio.abrir") return true;
        if (id == "correio.desfazer") return desfazer != null;
        if (id == "correio.pendencias") return ContaAtual != null;
        if (!central.Ativa(ContaDaAba)) return false;
        var itens = selecao ?? Selecionadas();
        bool unica = itens.Length == 1, lote = itens.Length > 0 && (unica || itens.All(m => m.Chave.ContaId == itens[0].Chave.ContaId));
        return id switch
        {
            ComandosApp.CorreioNovo or ComandosApp.CorreioPesquisar or ComandosApp.CorreioAtualizar or
            "correio.preparar" or "correio.exportar" or "correio.novapasta" or "correio.regras" or
            "correio.pesquisaAvancada" or "correio.vistas" or "correio.rapidas" => true,
            "correio.filtros" or "correio.pastas" or "correio.compacta" or "correio.unificada" or
            "correio.recentes" => Paineis.Visibility == Visibility.Visible,
            "correio.ampla" => conversa != null || Opcoes.LeituraAmpla,
            "correio.mais" => conversa != null && navegacao.Zoom < 200,
            "correio.menos" => conversa != null && navegacao.Zoom > 70,
            "correio.normal" => conversa != null && navegacao.Zoom != 100,
            "correio.anexos" => unica && itens[0].Anexos.Length > 0,
            "correio.lida" or "correio.estrela" => itens.Length > 0,
            "correio.etiquetas" => lote || itens.Length == 0 && DestinoDaFaixaVisivel() && alvo == null,
            "correio.mover" or "correio.copiar" or ComandosApp.CorreioExcluir => lote,
            "correio.restaurar" => lote && itens.All(m => Funcao(m.Chave) != FuncaoPasta.Entrada),
            "correio.spam" => lote && itens.All(m => Funcao(m.Chave) != FuncaoPasta.Spam),
            ComandosApp.CorreioArquivar => lote && itens.All(m => Funcao(m.Chave) != FuncaoPasta.Arquivo),
            ComandosApp.CorreioResponder or "correio.todos" or ComandosApp.CorreioEncaminhar or
            "correio.salvar" or "correio.imprimir" => unica,
            _ => false
        };
    }

    internal bool Ligado(string id) => LigadoPara(id, null);

    bool LigadoPara(string id, Resumo[]? selecao) => id switch
    {
        "correio.lida" => (selecao ?? Selecionadas()) is { Length: > 0 } a && a.All(m => m.Lida),
        "correio.estrela" => (selecao ?? Selecionadas()) is { Length: > 0 } b && b.All(m => m.Estrela),
        "correio.pastas" => Lateral.Visibility == Visibility.Visible,
        "correio.ampla" => Opcoes.LeituraAmpla,
        "correio.compacta" => Opcoes.Compacta,
        "correio.unificada" => Opcoes.Unificada,
        "correio.recentes" => Opcoes.RecentesPrimeiro,
        _ => false
    };

    internal Task ExecutarAsync(string id) => ExecutarComSelecaoAsync(id, Selecionadas());

    async Task ExecutarComSelecaoAsync(string id, Resumo[] itens)
    {
        if (!HabilitadoPara(id, itens)) { faixa(); return; }
        try
        {
            switch (id)
            {
                case ComandosApp.CorreioEmail: await EntradaAsync(); break;
                case ComandosApp.CorreioPessoas: await AreaAsync(1); break;
                case ComandosApp.CorreioCalendario: await AreaAsync(2); break;
                case ComandosApp.CorreioTarefas: await AreaAsync(3); break;
                case ComandosApp.CorreioConversa: await AreaAsync(4); break;
                case "correio.adicionarConta": await ContaAsync(null); break;
                case ComandosApp.CorreioAjustes:
                case "correio.contas": await AreaAsync(5); break;
                case ComandosApp.CorreioNovo: await compositor.NovaAsync(ContaDaAba, ct: vida.Token); break;
                case ComandosApp.CorreioAtualizar: await AtualizarAsync(); break;
                case ComandosApp.CorreioPesquisar: buscar(); break;
                case ComandosApp.CorreioResponder: await ResponderAsync(itens[0]); break;
                case "correio.todos": await ResponderAsync(itens[0], todos: true); break;
                case ComandosApp.CorreioEncaminhar: await ResponderAsync(itens[0], encaminhar: true); break;
                case ComandosApp.CorreioArquivar: await EspecialAsync(itens, FuncaoPasta.Arquivo); break;
                case ComandosApp.CorreioExcluir: await ExcluirAsync(itens); break;
                case "correio.restaurar": await EspecialAsync(itens, FuncaoPasta.Entrada); break;
                case "correio.spam": await EspecialAsync(itens, FuncaoPasta.Spam); break;
                case "correio.copiar": case "correio.mover":
                    await EscolherDestinoAsync(itens, id == "correio.copiar"); break;
                case "correio.lida": await AlterarAsync(itens, new(Lida: !LigadoPara(id, itens))); break;
                case "correio.estrela": await AlterarAsync(itens, new(Estrela: !LigadoPara(id, itens))); break;
                case "correio.etiquetas":
                    if (itens.Length == 0) await CatalogoAsync(ContaId);
                    else await EtiquetarAsync(itens);
                    break;
                case "correio.desfazer": await DesfazerAsync(); break;
                case "correio.preparar": await PrepararEmailAsync(); break;
                case "correio.anexos": await EscolherAnexosAsync(itens[0]); break;
                case "correio.salvar": await SalvarEmlAsync(itens[0]); break;
                case "correio.imprimir": await ImprimirAsync(itens[0]); break;
                case "correio.exportar": await ExportarAsync(); break;
                case "correio.abrir": await AbrirEmlAsync(); break;
                case "correio.novapasta": await PastaRemotaAsync(ContaDaAba, null, true); break;
                case "correio.regras": await RegrasAsync(ContaDaAba); break;
                case "correio.pendencias": await PendenciasAsync(ContaDaAba); break;
                case "correio.pesquisaAvancada": await BuscaAvancadaAsync(); break;
                case "correio.filtros":
                    if (PainelLista.Visibility == Visibility.Visible) MostrarFiltros();
                    else await BuscaAvancadaAsync();
                    break;
                case "correio.pastas": await AlternarPastasAsync(); break;
                case "correio.vistas": await VistasAsync(); break;
                case "correio.rapidas": await RapidasAsync(ContaDaAba); break;
                case "correio.ampla": case "correio.compacta": case "correio.unificada": case "correio.recentes":
                    await central.AlterarAsync(p => id switch
                    {
                        "correio.ampla" => p with { LeituraAmpla = !p.LeituraAmpla },
                        "correio.compacta" => p with { Compacta = !p.Compacta },
                        "correio.unificada" => p with { Unificada = !p.Unificada },
                        _ => p with { RecentesPrimeiro = !p.RecentesPrimeiro }
                    }, vida.Token);
                    if (id == "correio.unificada") await EntradaAsync();
                    else if (id == "correio.recentes") InserirBloco();
                    else { Dispor(); Reagrupar(); }
                    break;
                case "correio.menos": case "correio.mais": case "correio.normal":
                    navegacao.Zoom = id == "correio.normal" ? 100 : Math.Clamp(navegacao.Zoom + (id == "correio.mais" ? 10 : -10), 70, 200);
                    foreach (var c in visiveis.ToArray()) c.Atualizar();
                    break;
            }
        }
        catch (Exception e) { Falha(e); }
        finally { if (Ativa) faixa(); }
    }

    void MenuResultado(object sender, RightTappedRoutedEventArgs e)
    {
        if (LinhaDoEvento(Lista, e.OriginalSource) is { Content: LinhaMensagemEmail linha } elemento)
            MenuMensagem(elemento, linha.Alvo, e, linha.Conversa);
    }

    internal void MenuMensagem(FrameworkElement elemento, Cartao item, RightTappedRoutedEventArgs? e = null, Conversa? grupo = null)
    {
        if (!Ativa || grupo != null && (alvo != null || PainelLista.Visibility != Visibility.Visible)) return;
        var m = item.Mensagem;
        var c = grupo ?? conversa;
        var menu = PartesDoMotor.CriarMenu();
        menu.AreOpenCloseAnimationsEnabled = false;
        var origem = transicao;
        bool visivel = DestinoDaFaixaVisivel();
        Resumo[] itens = grupo == null ? [m] : MensagensDaLista(m);
        bool varias = itens.Length > 1;
        bool mesmaConta = itens.All(r => r.Chave.ContaId == m.Chave.ContaId);
        string quantidade = varias ? $" ({itens.Length})" : "";
        Task ExecutarDoMenuAsync(string id)
        {
            if (!Ativa || origem != transicao || !DestinoDaFaixaVisivel()) return Task.CompletedTask;
            if (grupo != null && (!linhas.Any(l => l.Mensagem.Chave == m.Chave) ||
                !itens.Select(r => r.Chave).ToHashSet().SetEquals(MensagensDaLista(m).Select(r => r.Chave))))
            {
                Informar("A seleção mudou. Confira as mensagens e abra o menu novamente.");
                return Task.CompletedTask;
            }
            return ExecutarComSelecaoAsync(id, itens);
        }
        MenuFlyoutItem Comando(string id, string rotulo, string glifo, string automacao)
        {
            var texto = rotulo + quantidade + (id == "correio.etiquetas" ? "…" : "");
            var botao = Item(texto, glifo, () => ExecutarDoMenuAsync(id), visivel && HabilitadoPara(id, itens));
            AutomationProperties.SetAutomationId(botao, "EmailMenu" + automacao);
            if (!mesmaConta && !botao.IsEnabled)
                AutomationProperties.SetHelpText(botao, "Marque mensagens de uma única conta para esta ação.");
            else if (varias)
                AutomationProperties.SetHelpText(botao, $"Aplicar às {itens.Length} mensagens marcadas.");
            return botao;
        }
        void Acao(string rotulo, string glifo, Func<Task> executar) => menu.Items.Add(Item(rotulo, glifo, executar));
        var etiquetas = Comando("correio.etiquetas", varias ? "Etiquetas das mensagens marcadas" : "Etiquetas desta mensagem",
            Glifos.Etiqueta, "Etiquetas");
        if (!varias) AutomationProperties.SetHelpText(etiquetas, "Adicionar ou remover etiquetas desta mensagem");
        menu.Items.Add(etiquetas);
        if (!varias)
        {
            if (c != null && c.Cartoes.Count > 1)
                Acao("Etiquetas da conversa inteira…", Glifos.Comentario, () => EtiquetarConversaAsync(m));
            // O prazo vale para a conversa clicada, mesmo se outra linha estiver selecionada.
            if (c != null)
            {
                var prazo = Item("Acompanhar com prazo", Glifos.Ano, () => PrazoAsync(c, false));
                AutomationProperties.SetAutomationId(prazo, "EmailMenuAcompanhar");
                AutomationProperties.SetHelpText(prazo, "Escolher a data e a hora do lembrete desta conversa neste computador");
                menu.Items.Add(prazo);
            }
            menu.Items.Add(new MenuFlyoutSeparator());
            if (grupo != null)
            {
                Acao("Abrir conversa", Glifos.Comentario, () => AbrirResumoAsync(m));
                Acao("Só esta mensagem", Glifos.Despacho, () => AbrirResumoAsync(m, true));
                Acao("Localizar na pasta", Glifos.AbrirPasta, () => LocalizarNaPastaAsync(ConferirAsync(m, vida.Token)));
            }
            if (EdicaoDaMensagem(m) is { } edicao)
                Acao(edicao.Menu, Glifos.Editar, () => EditarAsync(m, edicao));
            Acao("Responder", Glifos.Responder, () => ResponderAsync(m));
            Acao("Responder a todos", Glifos.ResponderATodos, () => ResponderAsync(m, true));
            Acao("Encaminhar", Glifos.Avancar, () => ResponderAsync(m, encaminhar: true));
        }
        menu.Items.Add(new MenuFlyoutSeparator());
        var leitura = LigadoPara("correio.lida", itens) ? "Marcar como não lida" : "Marcar como lida";
        menu.Items.Add(Comando("correio.lida", varias ? leitura + "s" : leitura, Glifos.Despacho, "Lida"));
        menu.Items.Add(Comando("correio.estrela", LigadoPara("correio.estrela", itens) ? "Remover estrela" : "Marcar com estrela",
            Glifos.Favoritar, "Estrela"));
        if (!varias && c != null) menu.Items.Add(MenuOpcoesConversa(c));
        var mover = new MenuFlyoutSubItem { Text = "Mover ou copiar", Icon = new FontIcon { Glyph = Glifos.Mover } };
        mover.Items.Add(Comando("correio.mover", "Mover para pasta", Glifos.Mover, "Mover"));
        mover.Items.Add(Comando("correio.copiar", "Copiar para pasta", Glifos.Copiar, "Copiar"));
        var pastas = itens.Select(r=>Funcao(r.Chave)).ToHashSet();
        foreach (var especial in new[] { FuncaoPasta.Entrada, FuncaoPasta.Arquivo, FuncaoPasta.Spam })
        {
            if (pastas.Count == 1 && pastas.Contains(especial)) continue;
            var (id, texto, automacao) = especial switch
            {
                FuncaoPasta.Entrada => ("correio.restaurar", "Restaurar na Entrada", "Restaurar"),
                FuncaoPasta.Arquivo => (ComandosApp.CorreioArquivar, "Arquivar", "Arquivar"),
                _ => ("correio.spam", "Marcar spam", "Spam")
            };
            mover.Items.Add(Comando(id, texto, IconePasta(especial), automacao));
        }
        menu.Items.Add(mover);
        if (!varias)
        {
            if (m.Anexos.Length > 0) Acao("Salvar anexos no processo", Glifos.Pasta, () => EscolherAnexosAsync(m));
            var detalhes = new MenuFlyoutSubItem { Text = "Mensagem", Icon = new FontIcon { Glyph = Glifos.Documento } };
            detalhes.Items.Add(Item("Detalhes e cabeçalhos", Glifos.Propriedades, () => DetalhesAsync(m)));
            // Adiar os comandos fora da primeira superfície até a abertura.
            // O primeiro comando já existe para navegação por teclado.
            menu.Opened += (_,_) =>
            {
                if (detalhes.Items.Count != 1) return;
                detalhes.Items.Add(Item("Ver original", Glifos.Original, () => DetalhesAsync(m, original: true)));
                detalhes.Items.Add(Item("Verificar ou abrir S/MIME e OpenPGP", Glifos.Certificado, () => VerificarAssinaturaAsync(m)));
                detalhes.Items.Add(Item("Copiar texto", Glifos.Copiar, () => CopiarTextoAsync(m)));
                detalhes.Items.Add(Item("Imprimir", Glifos.Imprimir, () => ImprimirAsync(m)));
                detalhes.Items.Add(Item("Salvar como EML", Glifos.SalvarComo, () => SalvarEmlAsync(m)));
                foreach (var outra in item.Ocorrencias.Where(o => o.Chave != m.Chave))
                    detalhes.Items.Add(Item("Abrir cópia em " + outra.Chave.Pasta, Glifos.Pasta, () => AbrirResumoAsync(outra)));
            };
            menu.Items.Add(detalhes);
        }
        var exclusao = pastas.Count == 1 && pastas.Contains(FuncaoPasta.Lixeira)
            ? "Excluir definitivamente" : pastas.Contains(FuncaoPasta.Lixeira) ? "Excluir" : "Mover para a Lixeira";
        menu.Items.Add(Comando(ComandosApp.CorreioExcluir, exclusao, Glifos.Excluir, "Excluir"));
        MostrarMenu(menu, elemento, e);
    }

    internal async Task LocalizarNaPastaAsync(Task<Resumo> conferencia)
    {
        var origem = transicao;
        Resumo mensagem;
        try { mensagem = await conferencia; }
        catch (Exception) when (!Ativa || origem != transicao) { return; }
        if (!Ativa || origem != transicao) return;
        var chave = mensagem.Chave;
        await AbrirPastaAsync(chave.ContaId, chave.Pasta, reiniciar: true, selecionada: chave);
    }

    void MenuConversa(object sender, RoutedEventArgs e)
    {
        if (conversa is not { } c) return;
        var menu = PartesDoMotor.CriarMenu();
        var origem = c.Ultima.Mensagem;
        Task Marcar(bool lida) => NaConversaInteiraAsync(origem, todas => AlterarAsync(todas, new(Lida: lida)));
        menu.Items.Add(MenuOpcoesConversa(c));
        menu.Items.Add(Item("Etiquetas da conversa inteira…", Glifos.Etiqueta, () => EtiquetarConversaAsync(c.Ultima.Mensagem)));
        menu.Items.Add(Item("Marcar conversa como lida", Glifos.Despacho, () => Marcar(true)));
        menu.Items.Add(Item("Marcar conversa como não lida", Glifos.Despacho, () => Marcar(false)));
        menu.Items.Add(Item("Mover conversa", Glifos.Mover, () => NaConversaInteiraAsync(origem, todas => EscolherDestinoAsync(todas, false))));
        menu.Items.Add(Item("Inverter ordem das mensagens", Glifos.Ordenar, () => ExecutarAsync("correio.recentes")));
        menu.Items.Add(Item("Expandir todas", Glifos.ExpandirLinha, ExpandirLeituraAsync));
        menu.Items.Add(Item("Recolher todas", Glifos.Diminuir, () =>
        {
            foreach (var visual in cartoes) Expandir(visual, false);
            foreach (var cartao in visiveis.ToArray()) cartao.Atualizar();
            return Task.CompletedTask;
        }));
        MostrarMenu(menu, (FrameworkElement)sender);
    }
}
