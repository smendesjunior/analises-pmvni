using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Pmvni.Correio;

namespace Pmvni.App;

public sealed partial class PaginaCorreio
{
    internal IReadOnlyList<Marca> MarcasAtuais() => MarcasDaSelecao(Selecionadas());

    IReadOnlyList<Marca> MarcasDaSelecao(Resumo[] itens)
    {
        if (itens.Length != 1) return [];
        var chave = itens[0].Chave;
        return conversa?.Cartoes.FirstOrDefault(c => c.Mensagem.Chave == chave)?.Marcas ??
            linhas.FirstOrDefault(l => l.Mensagem.Chave == chave)?.Alvo.Marcas ?? [];
    }

    Task EtiquetarConversaAsync(Resumo origem) =>
        NaConversaInteiraAsync(origem, mensagens => EtiquetarAsync(mensagens, daConversa: true));

    IEnumerable<Resumo> MensagensDoCatalogo() => resumos.Concat(contextoMensagens.Values)
        .Concat(conversa?.Cartoes.SelectMany(c => c.Ocorrencias) ?? []);

    internal async Task EtiquetarAsync(IReadOnlyList<Resumo> mensagens, bool daConversa = false)
    {
        if (mensagens.Count == 0 || mensagens.Select(m => m.Chave.ContaId).Distinct().Count() != 1)
            throw new InvalidOperationException("Escolha as mensagens de apenas uma conta.");
        string id = mensagens[0].Chave.ContaId;
        var sessao = central.Sessao(id);
        var verificadas = new List<Resumo>();
        foreach (var lote in mensagens.Chunk(Buscador.PorPagina))
        {
            var relidas = (await sessao.AtualizarResumosAsync(lote.Select(m => m.Chave).ToArray(), vida.Token))
                .ToDictionary(m => m.Chave);
            vida.Token.ThrowIfCancellationRequested();
            foreach (var mensagem in lote)
            {
                if (!relidas.TryGetValue(mensagem.Chave, out var atual) || !Operacoes.MesmaMensagem(mensagem, atual))
                    throw new InvalidOperationException("A mensagem mudou no servidor. Atualize a pasta.");
                verificadas.Add(atual);
                if (!atual.Etiquetas.ToHashSet(atual.ComparadorEtiquetas).SetEquals(mensagem.Etiquetas)) AtualizarResumo(atual);
            }
        }
        SeletorEtiquetasEmail.Proposta? proposta = null;
        while (Ativa)
        {
            var catalogo = Opcoes.Catalogo(id, verificadas.Concat(MensagensDoCatalogo()), ChavesDaEntrada(id)).ToArray();
            var chave = verificadas[0].Chave;
            IReadOnlyList<Marca> marcas = verificadas.Count != 1 ? [] :
                conversa?.Cartoes.FirstOrDefault(c => c.Mensagem.Chave == chave)?.Marcas ??
                linhas.FirstOrDefault(l => l.Mensagem.Chave == chave)?.Alvo.Marcas ?? [];
            var seletor = new SeletorEtiquetasEmail(catalogo, verificadas, marcas, proposta);
            var dialogo = new ContentDialog { Title = daConversa ? "Etiquetas da conversa" : "Etiquetas", XamlRoot = XamlRoot,
                Content = Campos(Legenda(sessao.Conta.Endereco + " · " + (verificadas.Count == 1 ?
                    "Somente esta mensagem" : daConversa ? $"{verificadas.Count} mensagens da conversa" : $"{verificadas.Count} mensagens selecionadas"), true), seletor),
                PrimaryButtonStyle = (Style)Application.Current.Resources["PmvniBaseDestaque"],
                PrimaryButtonText = verificadas.Count > 1 ? $"Aplicar a {verificadas.Count}" : "Aplicar",
                IsPrimaryButtonEnabled = catalogo.Length > 0 || marcas.Count > 0,
                SecondaryButtonText = "Gerenciar", CloseButtonText = "Cancelar", DefaultButton = ContentDialogButton.None };
            bool editar = false;
            Etiqueta? anterior = null;
            seletor.Editar += etiqueta =>
            {
                editar = true;
                anterior = etiqueta;
                dialogo.Hide();
            };
            var resultado = await dialogos.MostrarAsync(dialogo, Glifos.Etiqueta);
            if (!Ativa) return;
            proposta = seletor.EstadoAtual;
            if (editar)
            {
                if (anterior != null)
                {
                    await AlterarCorEtiquetaAsync(anterior);
                    proposta = proposta with { Focar = anterior.Chave };
                }
                else if (await EditarEtiquetaAsync(id, null, verificadas) is { } criada)
                {
                    // Só "Aplicar" muda as mensagens. Cancelar mantém a etiqueta criada.
                    proposta = proposta with { Busca = "", Incluir = [.. proposta.Incluir, criada.Chave], Focar = criada.Chave };
                }
                continue;
            }
            if (resultado == ContentDialogResult.Secondary) { await CatalogoAsync(id); continue; }
            if (resultado != ContentDialogResult.Primary || !Ativa) return;
            var incluir = seletor.Adicionar;
            var retirar = seletor.Remover;
            if (incluir.Length + retirar.Length > 0)
                await AlterarAsync(verificadas, new(Adicionar: incluir, Remover: retirar), revisada: true);
            return;
        }
    }

    async Task CatalogoAsync(string id)
    {
        while (Ativa)
        {
            var etiquetas = Opcoes.Catalogo(id, MensagensDoCatalogo(), ChavesDaEntrada(id)).ToArray();
            var lista = new ListView { SelectionMode = ListViewSelectionMode.Single, MaxHeight = 280 };
            foreach (var etiqueta in etiquetas)
            {
                var linha = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
                linha.Children.Add(CoresEmail.Amostra(etiqueta));
                linha.Children.Add(Legenda(etiqueta.Tipo == TipoEtiqueta.Responsavel ? "Responsável" : "Categoria"));
                lista.Items.Add(linha);
            }
            if (etiquetas.Length > 0) lista.SelectedIndex = 0;
            var conteudo = Campos(Legenda("O Editor sincroniza nome, cor, tipo e ordem entre computadores pela sua conta. A pasta técnica pode aparecer em outros aplicativos de e-mail."), lista);
            if (Opcoes.UsaMarcadoresGmail(id) && Opcoes.Etiquetas.Any(t => t.ContaId == id && t.ImportadaImap))
            {
                var anteriores = new Expander { Header = "Consultar chaves do perfil anterior" };
                anteriores.Expanding += (_, _) =>
                {
                    if (anteriores.Content != null) return;
                    var antigas = Opcoes.Etiquetas.Where(t => t.ContaId == id && t.ImportadaImap).OrderBy(t => t.Ordem).ToArray();
                    var escolher = Escolha("Etiqueta anterior", antigas);
                    var detalhe = Legenda("");
                    detalhe.IsTextSelectionEnabled = true;
                    void Mostrar()
                    {
                        if (escolher.SelectedItem is not Etiqueta t) return;
                        detalhe.Text = $"{t.Nome} · {t.Cor} · {t.Tipo}\nChave IMAP · {t.Chave}\nOrdem · " +
                            (string.IsNullOrWhiteSpace(t.OrdemOriginal) ? t.Ordem.ToString() : t.OrdemOriginal);
                    }
                    escolher.SelectionChanged += (_, _) => Mostrar();
                    Mostrar();
                    anteriores.Content = Campos(Legenda("As chaves antigas ficam disponíveis para consulta. Aplique somente os marcadores da conta do Gmail."),
                        escolher, detalhe);
                };
                conteudo.Children.Add(anteriores);
            }
            var gerenciar = new ContentDialog
            {
                Title = "Gerenciar etiquetas", XamlRoot = XamlRoot,
                Content = new ScrollViewer { Content = conteudo, MaxHeight = Math.Max(145, Math.Min(XamlRoot.Size.Height - 255, 540)),
                    HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled },
                PrimaryButtonText = "Nova etiqueta", SecondaryButtonText = "Editar", IsSecondaryButtonEnabled = etiquetas.Length > 0,
                CloseButtonText = "Fechar"
            };
            var escolha = await dialogos.MostrarAsync(gerenciar, Glifos.Etiqueta);
            if (escolha == ContentDialogResult.None) return;
            if (escolha == ContentDialogResult.Secondary && lista.SelectedIndex < 0) continue;
            await EditarEtiquetaAsync(id, escolha == ContentDialogResult.Primary ? null : etiquetas[lista.SelectedIndex]);
        }
    }

    async Task AlterarCorEtiquetaAsync(Etiqueta anterior)
    {
        var cores = new SeletorCorEtiqueta(anterior);
        var painel = Campos(cores,
            Legenda("A nova cor aparecerá nos outros computadores desta conta. As mensagens permanecem como estão."));
        if (await PerguntarAsync("Alterar cor", painel, "Salvar cor", glifo: Glifos.Etiqueta, padrao: ContentDialogButton.None, destacarAplicar: true))
            await SalvarEtiquetaAsync(anterior with { Cor = cores.Cor }, somenteCor: true);
    }

    async Task<Etiqueta?> EditarEtiquetaAsync(string id, Etiqueta? anterior, IEnumerable<Resumo>? selecao = null)
    {
        if (anterior == null && central.Ativa(id) && PastasDe(id).Count == 0)
            await central.PastasAsync(id, vida.Token);
        bool gmail = Opcoes.UsaMarcadoresGmail(id);
        var nome = new TextBox { Header = "Nome", Text = anterior?.Nome ?? "", MaxLength = Math.Max(100, anterior?.Nome.Length ?? 0) };
        AutomationProperties.SetAutomationId(nome, "EmailNomeEtiqueta");
        var chave = new TextBox { Header = gmail ? "Marcador do Gmail" : "Chave IMAP", Text = anterior?.Chave ?? "",
            PlaceholderText = gmail ? "Usar o nome se ficar em branco" : "Gerar uma chave se ficar em branco",
            IsReadOnly = anterior != null, MaxLength = 1024 };
        var tipo = Escolha("Tipo", ["Categoria", "Responsável"], anterior?.Tipo == TipoEtiqueta.Responsavel ? 1 : 0);
        var posicao = new NumberBox { Header = "Ordem", Value = anterior?.Ordem is >= 0 and < 10000 ? anterior.Ordem :
            Opcoes.Etiquetas.Count(t => t.ContaId == id) + 1, Minimum = 0, Maximum = 9999, SpinButtonPlacementMode = NumberBoxSpinButtonPlacementMode.Compact };
        var posicaoInicial = posicao.Value;
        IEnumerable<Etiqueta> CatalogoAtual() => Opcoes.Catalogo(id, MensagensDoCatalogo().Concat(selecao ?? []), ChavesDaEntrada(id));
        var cores = new SeletorCorEtiqueta(anterior ?? new(id, "", "Nova etiqueta",
            PaletaEtiquetasEmail.Sugerir(CatalogoAtual()), TipoEtiqueta.Categoria));
        nome.TextChanged += (_, _) => cores.Exibir(nome.Text, (TipoEtiqueta)tipo.SelectedIndex);
        tipo.SelectionChanged += (_, _) => cores.Exibir(nome.Text, (TipoEtiqueta)tipo.SelectedIndex);
        var painel = Campos(nome, cores, tipo, posicao, chave, Legenda(gmail ?
            "O nome de exibição é compartilhado no Editor. A primeira aplicação pode criar o marcador no Gmail. Editar uma etiqueta preserva a chave do Gmail." :
            "Uma chave existente mantém o vínculo com as mensagens. Use uma palavra curta, sem espaços, em IMAP comum."));
        while (await PerguntarAsync(anterior == null ? "Nova etiqueta" : "Editar etiqueta", painel, "Salvar", glifo: Glifos.Etiqueta, padrao: ContentDialogButton.None, destacarAplicar: true))
        {
            string titulo = nome.Text.Trim(), codigo = anterior?.Chave ?? chave.Text.Trim();
            if (codigo == "") codigo = gmail ? titulo : "pmvni-" + Guid.NewGuid().ToString("N")[..12];
            if (gmail != Opcoes.UsaMarcadoresGmail(id))
                throw new InvalidOperationException("O servidor atualizou os recursos da conta. Confira a etiqueta novamente.");
            if (anterior == null && Opcoes.ChaveAnteriorSemMarcador(id, codigo))
                throw new ArgumentException("Essa chave pertence ao perfil anterior. Escolha outro nome de marcador ou consulte as chaves em Gerenciar etiquetas.");
            if (titulo.Length == 0 || titulo.Any(char.IsControl) ||
                !Pmvni.Correio.Transporte.CorreioMailKit.ChaveValida(codigo, gmail) ||
                anterior == null && CatalogoAtual().Any(t => Opcoes.ComparadorEtiquetas(id).Equals(t.Chave, codigo)))
            {
                Informar("Confira o nome e a chave. Ela deve ser única na conta e não pode ser um marcador de sistema.", InfoBarSeverity.Warning);
                return null;
            }
            var ordem = anterior != null && posicao.Value == posicaoInicial ? anterior.Ordem :
                double.IsNaN(posicao.Value) ? 0 : (int)posicao.Value;
            var etiqueta = new Etiqueta(id, codigo, titulo, cores.Cor, (TipoEtiqueta)tipo.SelectedIndex, ordem);
            await SalvarEtiquetaAsync(etiqueta, aoAbrir: anterior);
            return etiqueta;
        }
        return null;
    }

    async Task SalvarEtiquetaAsync(Etiqueta etiqueta, bool somenteCor = false, Etiqueta? aoAbrir = null)
    {
        await central.AlterarAsync(p => CatalogoCompartilhado.Editar(p, etiqueta, somenteCor, aoAbrir), vida.Token);
        if (!Ativa) return;
        if (consultadas.TryGetValue(etiqueta.ContaId, out var consulta))
            _ = ConsultarCatalogoAsync(etiqueta.ContaId, consulta, edicao: true);
        else if (central.Ativa(etiqueta.ContaId))
            await CarregarPastasAsync(vida.Token, false, aguardarRede: false, somente: etiqueta.ContaId);
        else Informar("Etiqueta salva neste computador. A sincronização aguarda a reconexão da conta.");
        if (!somenteCor) AgendarContagem(etiqueta.ContaId);
        if (conversa != null && alvo is { } c)
        {
            conversa = Conversas.Agrupar(conversa.Cartoes.SelectMany(a => a.Ocorrencias), Opcoes.Etiquetas, c,
                referencias: Opcoes.ReferenciasEtiquetas).FirstOrDefault(g => g.Contem(c));
            InserirBloco();
        }
        Reagrupar();
    }

    async Task RapidasAsync(string id)
    {
        while (Ativa)
        {
            var anteriores = Opcoes.Acoes.Where(a => a.ContaId == id).ToArray();
            var lista = Escolha("Ação da conta", anteriores.Select(a => a.Nome).Prepend("Criar ação…"));
            var texto = Legenda("A primeira ação fica acessível em um clique na lista. Alterar o responsável substitui os responsáveis explícitos da mensagem. As categorias se somam às existentes.");
            if (!await PerguntarAsync("Ações rápidas", Campos(texto, lista), "Continuar", glifo: Glifos.Executar)) return;
            var antiga = lista.SelectedIndex > 0 ? anteriores[lista.SelectedIndex - 1] : null;
            var nome = new TextBox { Header = "Nome da ação", Text = antiga?.Nome ?? "" };
            var etiquetas = Opcoes.Catalogo(id, resumos, ChavesDaEntrada(id)).ToArray();
            if (etiquetas.Length == 0) { await CatalogoAsync(id); continue; }
            var opcoes = etiquetas.Select(t => new CheckBox { IsChecked = antiga?.Etiquetas.Contains(t.Chave, Opcoes.ComparadorEtiquetas(id)) ?? false,
                Content = CoresEmail.Amostra(t), Tag = t.Chave }).ToArray();
            var remover = new CheckBox { Content = "Excluir esta ação", Visibility = Ver(antiga != null) };
            var topo = new CheckBox { Content = "Usar como atalho na lista", IsChecked = true };
            var painel = Campos(nome, topo);
            foreach (var b in opcoes) painel.Children.Add(b);
            painel.Children.Add(remover);
            if (!await PerguntarAsync("Configurar ação rápida", painel, "Salvar", glifo: Glifos.Executar)) return;
            var chaves = opcoes.Where(b => b.IsChecked == true).Select(b => (string)b.Tag).ToArray();
            var nova = new AcaoRapida(id, nome.Text.Trim(), chaves);
            if (remover.IsChecked != true && (chaves.Length == 0 || nova.Nome.Length == 0)) throw new ArgumentException("Informe o nome e uma ou mais etiquetas.");
            await central.AlterarAsync(p =>
            {
                var outras = p.Acoes.Where(a => a != antiga);
                if (remover.IsChecked != true) outras = topo.IsChecked == true ? outras.Prepend(nova) : outras.Append(nova);
                return p with { Acoes = outras.ToArray() };
            }, vida.Token);
            Reagrupar();
            return;
        }
    }

    async Task VistasAsync()
    {
        var vistas = Opcoes.Vistas;
        var lista = Escolha("Pesquisa salva", vistas.Select(v => v.Nome).Prepend("Criar pesquisa…"));
        if (await PerguntarAsync("Pesquisas salvas", Campos(Legenda("Estas pastas virtuais não movem nem duplicam mensagens."), lista), "Editar", glifo: Glifos.Favoritar))
            await VistaAsync(lista.SelectedIndex > 0 ? vistas[lista.SelectedIndex - 1] : null, TermoDaPesquisa);
    }

    async Task RemoverVistaAsync(VistaSalva v)
    {
        if (!await ConfirmarAsync("Remover pesquisa salva?", v.Nome + "\nSuas mensagens ficarão nas pastas atuais.", "Remover")) return;
        await central.AlterarAsync(p => p with { Vistas = p.Vistas.Where(x => x != v).ToArray() }, vida.Token);
        MontarPastas();
    }

    async Task VistaAsync(VistaSalva? antiga, string? inicial = null)
    {
        var nome = new TextBox { Header = "Nome", Text = antiga?.Nome ?? "" };
        var consulta = new TextBox { Header = "Critérios", Text = antiga?.Consulta ?? inicial ?? "", PlaceholderText = "de:ana tem:anexo etiqueta:Urgente" };
        var ajuda = Legenda("Busca nas contas ativas. processo:* encontra processos no assunto. estado:aguardando mostra conversas marcadas até chegar nova resposta. estado:prazo e estado:adiado usam as datas que você definiu neste computador.");
        var remover = new CheckBox { Content = "Remover dos favoritos", Visibility = Ver(antiga != null) };
        if (!await PerguntarAsync("Pesquisa salva", Campos(nome, consulta, ajuda, remover), "Salvar", glifo: Glifos.Favorito)) return;
        if (remover.IsChecked == true && antiga != null) { await RemoverVistaAsync(antiga); return; }
        var nova = new VistaSalva(nome.Text.Trim(), consulta.Text.Trim()) { UsaAnalista = antiga?.PorAnalista == true };
        if (nova.PorAnalista && Opcoes.Vistas.Any(v => v.PorAnalista && v != antiga))
            throw new ArgumentException("Já existe uma pasta Meus processos. Edite a pesquisa existente.");
        if (nova.Nome.Length == 0 || nova.Consulta.Length == 0) throw new ArgumentException("Preencha o nome e os critérios da pesquisa.");
        _ = Pesquisa.Interpretar(nova.Consulta);
        await central.AlterarAsync(p => p with { Vistas = antiga == null ? [.. p.Vistas, nova] :
            p.Vistas.Select(x => x == antiga ? nova : x).ToArray() }, vida.Token);
        MontarPastas();
    }
}
