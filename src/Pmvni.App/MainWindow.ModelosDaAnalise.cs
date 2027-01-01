using System.Globalization;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Pmvni.Agentes;
using Pmvni.Composicao.Web;

namespace Pmvni.App;

/// <summary>Ajustes › Modelos da análise: os grupos do plugin escolhido (analise-chatgpt, analise-claude ou analise-antigravity), lidos do <c>grupos.json</c> dele, com o modelo
/// e o esforço de cada grupo e da auditoria final (<see cref="PerfisDoPlugin"/>). A escolha fica nos dados do Editor (<see cref="PastaDados.Raiz"/>).</summary>
public sealed partial class MainWindow
{
    void IniciarModelosDaAnalise()
    {
        var p = PaginaDeAjustes;
        p.ModeloPaginaPdf.SelectionChanged += EscolherModeloPrancha;
        p.ModeloPaginaCad.SelectionChanged += EscolherModeloPrancha;
        p.NivelPaginaPdf.SelectionChanged += EscolherModeloPrancha;
        p.NivelPaginaCad.SelectionChanged += EscolherModeloPrancha;
        p.GruposDoPlugin.SizeChanged += (_, e) => DistribuirCartoes(p.GruposDoPlugin, e.NewSize.Width, 255, 3);
        // Um cartão só, com a largura de um cartão dos grupos (a grade tem três colunas; as outras ficam vazias).
        p.GradeComparativo.SizeChanged += (_, e) => DistribuirCartoesComo(p.GradeComparativo, e.NewSize.Width, 255, 3);
        p.SalvarPreDefinicao.Click += async (_, _) =>
        {
            if (salvarPreDefinicao is { } salvar) await salvar();
        };
        p.CaixaPreDefinicao.SelectionChanged += (_, _) =>
        {
            if (montandoPreDefinicao || p.CaixaPreDefinicao.SelectedItem is not ComboBoxItem { IsEnabled: true, Tag: string id }) return;
            // A escolha atualiza apenas os valores dos cartões, sem remover o item em uso pelo WinUI.
            aplicarPreDefinicao?.Invoke(id);
        };
        p.CaixaPluginDoComparativo.SelectionChanged += (_, e) =>
        {
            if (montandoComparativo || p.CaixaPluginDoComparativo.SelectedItem is not ComboBoxItem { Tag: string tag } item) return;
            if (Provedores.DoSufixo(tag) is not { } provedor) return;
            try { AjustesDoComparativo.EscolherPlugin(PastaDados.Raiz, provedor); }
            catch (Exception erro) when (erro is IOException or UnauthorizedAccessException)
            {
                p.ResumoComparativo.Text = "Não foi possível salvar o plugin do comparativo. " + erro.Message;
                // O cartão continua com o provedor anterior. Desfaça a seleção após o fechamento do menu.
                if (e.RemovedItems.OfType<ComboBoxItem>().FirstOrDefault() is { } anterior)
                    DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
                    {
                        if (fechada || !ReferenceEquals(p.CaixaPluginDoComparativo.SelectedItem, item)) return;
                        montandoComparativo = true;
                        try { p.CaixaPluginDoComparativo.SelectedItem = anterior; }
                        finally { montandoComparativo = false; }
                    });
                return;
            }
            DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
            {
                if (!fechada && p.CategoriaAtual == CategoriasAjustes.Modelos && !AguardarSeletoresDeModelo())
                    MostrarComparativoDoPlugin(p);
            });
        };
        p.CategoriaMostrada += async tag =>
        {
            if (tag != CategoriasAjustes.Modelos) return;
            var instalacao = await LerPecasAsync();
            if (fechada || p.CategoriaAtual != tag) return;
            _ = AtualizarAgyPranchasAsync(instalacao);
            MostrarModelosDaAnalise();
            // 2026-11-30: a lista guardada (ou a reserva) aparece na hora; a da conta é relida em seguida e a seção é remontada.
            if (await AtualizarListasAntigasAsync(FonteIa.Codex, FonteIa.ClaudeCode, FonteIa.AnthropicApi) && p.CategoriaAtual == tag)
                MostrarModelosDaAnalise();
        };
    }

    static void DistribuirCartoes(Grid grade, double largura, int larguraPorCartao = 134, int maximoColunas = int.MaxValue)
    {
        var total = grade.Children.Count;
        var colunas = Math.Clamp((int)((largura + grade.ColumnSpacing) / larguraPorCartao), 0, Math.Min(total, maximoColunas));
        if (total == 0) return;
        colunas = Math.Max(1, colunas);
        grade.ColumnDefinitions.Clear();
        grade.RowDefinitions.Clear();
        for (var i = 0; i < colunas; i++) grade.ColumnDefinitions.Add(new ColumnDefinition());
        for (var i = 0; i < total; i++)
        {
            if (i % colunas == 0) grade.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var cartao = (FrameworkElement)grade.Children[i];
            Grid.SetRow(cartao, i / colunas);
            Grid.SetColumn(cartao, i % colunas);
        }
    }

    bool aguardandoSeletor;

    void MostrarModelosDaAnalise()
    {
        if (fechada || ajustesCriados?.CategoriaAtual != CategoriasAjustes.Modelos || AguardarSeletoresDeModelo()) return;
        MostrarModelosPrancha();
        MostrarGruposDoPlugin(PaginaDeAjustes);
        MostrarComparativoDoPlugin(PaginaDeAjustes);
    }

    // A leitura em segundo plano pode terminar durante uma escolha. Só refazer os cartões quando
    // o WinUI tiver encerrado o menu e devolvido o foco ao botão. Várias leituras geram uma só atualização.
    bool AguardarSeletoresDeModelo()
    {
        if (aguardandoSeletor) return true;
        var p = PaginaDeAjustes;
        void Retomar()
        {
            DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
            {
                aguardandoSeletor = false;
                MostrarModelosDaAnalise();
            });
        }
        foreach (var caixa in new[] { p.CaixaPluginDaAnalise, p.CaixaPreDefinicao, p.CaixaPluginDoComparativo,
                     p.ModeloPaginaCad, p.ModeloPaginaPdf, p.NivelPaginaCad, p.NivelPaginaPdf })
        {
            if (!caixa.IsDropDownOpen) continue;
            aguardandoSeletor = true;
            void Fechou(object? sender, object args) { caixa.DropDownClosed -= Fechou; Retomar(); }
            caixa.DropDownClosed += Fechou;
            return true;
        }
        foreach (var item in p.GruposDoPlugin.Children.Concat(p.GradeComparativo.Children).OfType<ContentPresenter>())
        {
            if (item.Content is not CartaoGrupoAnalise { Seletores.MenuAberto: { } menu }) continue;
            aguardandoSeletor = true;
            void Fechou(object? sender, object args) { menu.Closed -= Fechou; Retomar(); }
            menu.Closed += Fechou;
            return true;
        }
        return false;
    }

    bool montandoComparativo;

    static PerfilDoPlugin PerfilNoCatalogo(PerfilDoPlugin perfil, IReadOnlyList<ModeloIa> modelos)
    {
        try
        {
            return ModelosInstalados.Ajustar(perfil, modelos.Select(m => new ModeloCodex(m.Id, m.Nome, m.Niveis, m.NivelPadrao)).ToArray());
        }
        // Mantenha o cartão editável quando o usuário precisar escolher um nível.
        catch (InvalidDataException) { return perfil; }
    }

    /// <summary>2026-12-06: o perfil do comparativo como roda neste computador: no Codex, modelo que ele não conhece vira o mais novo
    /// da mesma família (como nos grupos da análise). No Claude Code e no Antigravity vale o perfil escolhido.</summary>
    PerfilComparativo PerfilDoComparativo(Provedor provedor, IReadOnlyList<ModeloIa>? catalogo = null)
    {
        var perfil = AjustesDoComparativo.Perfil(PastaDados.Raiz, provedor);
        if (provedor != Provedor.ChatGpt) return perfil;
        var efetivo = PerfilNoCatalogo(new(perfil.Modelo, perfil.Esforco), catalogo ?? ModelosDoProvedor(provedor));
        return new(efetivo.Modelo, efetivo.Esforco);
    }

    /// <summary>2026-12-06: Ajustes › Modelos da análise › Comparativo de projetos: o plugin (comparativo-chatgpt, comparativo-claude ou,
    /// desde 2026-12-21, comparativo-antigravity) e o modelo e a inteligência dele (<see cref="AjustesDoComparativo"/>, nos dados do Editor).</summary>
    void MostrarComparativoDoPlugin(PaginaAjustes pagina)
    {
        if (fechada) return;
        var provedor = AjustesDoComparativo.Plugin(PastaDados.Raiz);
        montandoComparativo = true;
        // O item é achado pelo provedor (a Tag é o sufixo dele), não pela posição na lista.
        try { pagina.CaixaPluginDoComparativo.SelectedItem = pagina.CaixaPluginDoComparativo.Items.OfType<ComboBoxItem>().FirstOrDefault(i => Equals(i.Tag, Provedores.Sufixo(provedor))); }
        finally { montandoComparativo = false; }
        var catalogo = ModelosDoProvedor(provedor);
        var padrao = AjustesDoComparativo.Padrao(provedor);
        var atual = PerfilDoComparativo(provedor, catalogo);
        var nome = OrquestradorComparativo.NomeDoPlugin(provedor);
        pagina.ResumoComparativo.Text = pecasAgentes.SkillDoComparativo(provedor) is null
            ? $"O plugin {nome} não está instalado neste computador. Instale ou atualize o kit em Ajustes › Kit PMVNI."
            : pecasAgentes.VersaoDoComparativo(provedor) is { } versao ? $"Relatórios › Comparar projetos usa o {nome} {versao}."
            : $"Relatórios › Comparar projetos usa o {nome}.";
        var seletores = new SeletoresPerfilPlugin();
        seletores.Configurar("Comparativo de projetos", new(atual.Modelo, atual.Esforco), new(padrao.Modelo, padrao.Esforco), catalogo, escolhido =>
        {
            try
            {
                AjustesDoComparativo.EscolherPerfil(PastaDados.Raiz, provedor, new(escolhido.Modelo, escolhido.Esforco));
                return true;
            }
            catch (Exception erro) when (erro is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
            {
                pagina.ResumoComparativo.Text = "Não foi possível salvar o modelo do comparativo. " + erro.Message;
                return false;
            }
        });
        var cartao = new CartaoGrupoAnalise("Comparativo", "Comparação dos projetos",
            "Compara os dois projetos (desenho, textos e cotas), folha a folha, e diz se estão iguais.", seletores, Glifos.Comparar);
        pagina.GradeComparativo.Children.Clear();
        pagina.GradeComparativo.Children.Add(new ContentPresenter { Content = cartao, ContentTemplate = (DataTemplate)pagina.Resources["ModeloGrupoAnalise"],
            HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Stretch });
        DistribuirCartoesComo(pagina.GradeComparativo, pagina.GradeComparativo.ActualWidth, 255, 3);
    }

    /// <summary>Como <see cref="DistribuirCartoes"/>, mas o número de colunas vem só da largura: poucos cartões ficam com a largura dos da grade de grupos.</summary>
    static void DistribuirCartoesComo(Grid grade, double largura, int larguraPorCartao, int maximoColunas)
    {
        var colunas = Math.Clamp((int)((largura + grade.ColumnSpacing) / larguraPorCartao), 1, maximoColunas);
        if (grade.ColumnDefinitions.Count == colunas) return;
        grade.ColumnDefinitions.Clear();
        for (var i = 0; i < colunas; i++) grade.ColumnDefinitions.Add(new ColumnDefinition());
    }

    /// <summary>2026-12-02: a pré-definição escolhida em Ajustes › Modelos da análise, gravada pelos perfis do plugin (montada a cada exibição).</summary>
    Action<string>? aplicarPreDefinicao;
    Func<Task>? salvarPreDefinicao;
    bool montandoPreDefinicao;

    Provedor ProvedorDaAnalise => ajustes.PluginDaAnalise switch { "claude" => Provedor.Claude, "antigravity" => Provedor.Antigravity, _ => Provedor.ChatGpt };

    void MostrarGruposDoPlugin(PaginaAjustes pagina)
    {
        pagina.GruposDoPlugin.Children.Clear();
        aplicarPreDefinicao = null;
        salvarPreDefinicao = null;
        var provedor = ProvedorDaAnalise;
        if (pecasAgentes.SkillDoPlugin(provedor) is not { } skill)
        {
            MontarPreDefinicoes(pagina, provedor, [], null, null);
            pagina.ResumoGrupos.Text = "Instale o kit PMVNI para consultar os grupos da análise.";
            return;
        }
        try
        {
            using var json = System.Text.Json.JsonDocument.Parse(File.ReadAllBytes(Path.Combine(skill, "references", "grupos.json")));
            var escolhas = PerfisDoPlugin.Ler(PastaDados.Raiz, provedor);
            var catalogo = ModelosDoProvedor(provedor);
            // 2026-11-29: no Codex, os modelos são os do Codex instalado; perfil com modelo que ele não conhece aparece (e roda,
            // PerfisDoPlugin.AjustarAoCodexInstalado) como o mais novo da mesma família.
            PerfilDoPlugin Instalado(PerfilDoPlugin p) => provedor == Provedor.ChatGpt ? PerfilNoCatalogo(p, catalogo) : p;
            // O perfil de cada etapa agora e o padrão do plugin: a pré-definição se reconhece por eles e grava cada etapa contra o padrão.
            var atuais = new Dictionary<string, PerfilDoPlugin>();
            var padroes = new Dictionary<string, PerfilDoPlugin>();
            var exibir = new Dictionary<string, Action<PerfilDoPlugin>>();
            var resumo = "";
            SeletoresPerfilPlugin Seletores(string chave, string nome, System.Text.Json.JsonElement perfil)
            {
                var modelo = perfil.GetProperty("modelo").GetString();
                var esforco = perfil.GetProperty("esforco").GetString();
                if (string.IsNullOrWhiteSpace(modelo) || string.IsNullOrWhiteSpace(esforco) || padroes.ContainsKey(chave))
                    throw new InvalidDataException("Etapa ou perfil de modelo inválido.");
                var padrao = Instalado(new PerfilDoPlugin(modelo, esforco));
                var seletores = new SeletoresPerfilPlugin();
                padroes[chave] = padrao;
                atuais[chave] = Instalado(escolhas.GetValueOrDefault(chave) ?? padrao);
                exibir[chave] = seletores.Configurar(nome, atuais[chave], padrao, catalogo, escolhido =>
                {
                    if (fechada || provedor != ProvedorDaAnalise) return false;
                    try
                    {
                        PerfisDoPlugin.Escolher(PastaDados.Raiz, chave, escolhido, padrao, provedor);
                        atuais[chave] = escolhido;
                        // Não selecione um ComboBoxItem desativado. O WinUI pode conservar o nome da família anterior.
                        MarcarPreDefinicao(pagina.CaixaPreDefinicao, PreDefinicoesModelos.Personalizada);
                        pagina.ResumoGrupos.Text = resumo;
                        return true;
                    }
                    catch (Exception erro) when (erro is IOException or UnauthorizedAccessException or System.Text.Json.JsonException or InvalidDataException)
                    {
                        pagina.ResumoGrupos.Text = "Não foi possível salvar o perfil de " + nome + ". " + erro.Message;
                        return false;
                    }
                });
                return seletores;
            }
            var cartoes = new List<CartaoGrupoAnalise>();
            var secoes = new HashSet<int>();
            foreach (var grupo in json.RootElement.EnumerateArray().OrderBy(g => g.GetProperty("id").GetInt32()))
            {
                var id = grupo.GetProperty("id").GetInt32();
                var nome = grupo.GetProperty("nome").GetString() ?? throw new InvalidDataException();
                var numeros = grupo.GetProperty("secoes").EnumerateArray().Select(s => s.GetInt32()).ToArray();
                secoes.UnionWith(numeros);
                var (icone, descricao) = CartaoGrupoAnalise.Explicar(nome, numeros);
                cartoes.Add(new($"Grupo {id:00}", nome, descricao, Seletores(id.ToString(CultureInfo.InvariantCulture), nome, grupo), icone));
            }
            if (cartoes.Count == 0) throw new InvalidDataException();
            pagina.ResumoGrupos.Text = resumo = $"{cartoes.Count} grupos · {secoes.Count} verificações";
            var arquivoAuditoria = Path.Combine(skill, "references", "perfil-auditoria.json");
            if (File.Exists(arquivoAuditoria))
            {
                using var auditoria = System.Text.Json.JsonDocument.Parse(File.ReadAllBytes(arquivoAuditoria));
                cartoes.Add(new("Auditoria", "Auditoria final", "Confere os 15 grupos, as evidências e o relatório completo.",
                    Seletores(PerfisDoPlugin.Auditoria, "Auditoria final", auditoria.RootElement), Glifos.Conferir));
            }
            if (!PreDefinicoesModelos.Completa(atuais.Keys))
                throw new InvalidDataException("O plano precisa dos 15 grupos e da auditoria final.");
            var modeloCartao = (DataTemplate)pagina.Resources["ModeloGrupoAnalise"];
            foreach (var cartao in cartoes)
                pagina.GruposDoPlugin.Children.Add(new ContentPresenter { Content = cartao, ContentTemplate = modeloCartao,
                    HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Stretch });
            DistribuirCartoes(pagina.GruposDoPlugin, pagina.GruposDoPlugin.ActualWidth, 255, 3);
            static Dictionary<string, (string Modelo, string Esforco)> Valores(IReadOnlyDictionary<string, PerfilDoPlugin> perfis) =>
                perfis.ToDictionary(a => a.Key, a => (a.Value.Modelo, a.Value.Esforco));

            Dictionary<string, PerfilDoPlugin> salva = [];
            string? erroLeitura = null;
            try { salva = PerfisDoPlugin.LerPreDefinicao(PastaDados.Raiz, provedor); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException)
            {
                // Um erro na cópia salva não deve impedir a edição das escolhas ativas.
                erroLeitura = "Não foi possível ler a configuração salva. " + e.Message;
                pagina.ResumoGrupos.Text = erroLeitura;
            }
            string? impedimento = null;
            string Identificar() => PreDefinicoesModelos.Identificar(Valores(atuais), catalogo, provedor, Valores(padroes),
                impedimento is null ? Valores(salva) : null);
            void Montar()
            {
                impedimento = erroLeitura ?? PreDefinicoesModelos.Impedimento(Valores(salva), catalogo, Valores(padroes));
                MontarPreDefinicoes(pagina, provedor, catalogo, Identificar(), impedimento);
            }
            Montar();
            salvarPreDefinicao = async () =>
            {
                if (fechada || provedor != ProvedorDaAnalise) return;
                // Não substitua a cópia por um perfil que o próprio seletor recusará restaurar.
                if (PreDefinicoesModelos.Impedimento(Valores(atuais), catalogo, Valores(padroes)) is { } motivo)
                {
                    pagina.ResumoGrupos.Text = "Não foi possível salvar a pré-definição. " + motivo;
                    return;
                }
                var salvar = salvarPreDefinicao;
                if ((salva.Count > 0 || erroLeitura is not null) && !await Perguntas.Atual.ConfirmarAsync("Substituir a configuração salva?",
                    $"Os modelos e níveis atuais dos 15 grupos e da auditoria substituirão a configuração salva do {Provedores.Nome(provedor)}.",
                    "Substituir", "Cancelar")) return;
                if (fechada || provedor != ProvedorDaAnalise || salvar != salvarPreDefinicao) return;
                try
                {
                    PerfisDoPlugin.SalvarPreDefinicao(PastaDados.Raiz, provedor, atuais);
                    salva = new(atuais);
                    erroLeitura = null;
                    Montar();
                    pagina.ResumoGrupos.Text = resumo + " · " + (impedimento ?? "Configuração salva.");
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or System.Text.Json.JsonException)
                {
                    pagina.ResumoGrupos.Text = "Não foi possível salvar a pré-definição. " + e.Message;
                }
            };
            aplicarPreDefinicao = id =>
            {
                if (fechada || provedor != ProvedorDaAnalise) return;
                IReadOnlyDictionary<string, PerfilDoPlugin> novos;
                if (id == PreDefinicoesModelos.Padrao) novos = padroes;
                else if (id == PreDefinicoesModelos.Salva && impedimento is null) novos = salva;
                else
                {
                    var pre = PreDefinicoesModelos.Do(provedor).FirstOrDefault(x => x.Id == id);
                    if (pre is null || PreDefinicoesModelos.Perfis(pre, catalogo, atuais.Keys, provedor) is not { } perfis) return;
                    novos = perfis.ToDictionary(par => par.Key, par => new PerfilDoPlugin(par.Value.Modelo, par.Value.Esforco));
                }
                try
                {
                    PerfisDoPlugin.EscolherTodos(PastaDados.Raiz, novos, padroes, provedor);
                    foreach (var (chave, perfil) in novos)
                    {
                        atuais[chave] = perfil;
                        exibir[chave](perfil);
                    }
                    pagina.ResumoGrupos.Text = resumo;
                }
                catch (Exception erro) when (erro is IOException or UnauthorizedAccessException or System.Text.Json.JsonException or InvalidDataException)
                {
                    pagina.ResumoGrupos.Text = "Não foi possível aplicar a pré-definição. " + erro.Message;
                    var aplicar = aplicarPreDefinicao;
                    DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
                    {
                        if (!fechada && provedor == ProvedorDaAnalise && aplicar == aplicarPreDefinicao)
                            MarcarPreDefinicao(pagina.CaixaPreDefinicao, Identificar());
                    });
                }
            };
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Text.Json.JsonException or KeyNotFoundException or InvalidOperationException or FormatException or InvalidDataException)
        {
            MontarPreDefinicoes(pagina, provedor, [], null, null);
            pagina.ResumoGrupos.Text = "Não foi possível ler os grupos ou os perfis salvos do plugin. Confira a instalação em Kit PMVNI.";
        }
    }

    void MontarPreDefinicoes(PaginaAjustes pagina, Provedor provedor, IReadOnlyList<ModeloIa> catalogo, string? atual, string? impedimento)
    {
        var caixa = pagina.CaixaPreDefinicao;
        montandoPreDefinicao = true;
        try
        {
            // Reutilize os itens mesmo ao trocar de plugin ou renovar o catálogo durante o fechamento do menu.
            var opcoes = PreDefinicoesModelos.Do(provedor);
            while (caixa.Items.Count < opcoes.Count + 2) caixa.Items.Add(new ComboBoxItem());
            void Opcao(int indice, string id, string nome, string descricao, string? motivo = null)
            {
                var item = (ComboBoxItem)caixa.Items[indice];
                item.Content = nome;
                item.Tag = id;
                item.IsEnabled = atual is not null && motivo is null;
                Dicas.Aplicar(item, nome, descricao, motivo: motivo);
            }
            for (int i = 0; i < opcoes.Count; i++)
            {
                var pre = opcoes[i];
                var id = PreDefinicoesModelos.MaisNovo(catalogo.Select(m => m.Id), pre.Familia, provedor);
                var modelo = catalogo.FirstOrDefault(m => m.Id == id);
                Opcao(i, pre.Id, pre.Nome, modelo is null ? pre.Descricao : pre.Descricao + " Modelo selecionado: " + modelo.Nome + ".",
                    modelo is null ? "A lista de modelos deste computador não tem essa família." : null);
            }
            Opcao(opcoes.Count, PreDefinicoesModelos.Padrao, "Padrão do plugin", "Restaura as escolhas de cada grupo e da auditoria do plugin instalado.");
            Opcao(opcoes.Count + 1, PreDefinicoesModelos.Salva, "Configuração salva", "Recupera os modelos e níveis guardados com Salvar atual.", impedimento);
            caixa.IsEnabled = pagina.SalvarPreDefinicao.IsEnabled = atual is not null;
        }
        finally { montandoPreDefinicao = false; }
        MarcarPreDefinicao(caixa, atual);
    }

    void MarcarPreDefinicao(ComboBox caixa, string? atual)
    {
        montandoPreDefinicao = true;
        try
        {
            caixa.PlaceholderText = atual is null ? "Indisponível" : "Personalizado";
            caixa.SelectedItem = caixa.Items.OfType<ComboBoxItem>().FirstOrDefault(i => Equals(i.Tag, atual));
        }
        finally { montandoPreDefinicao = false; }
    }
}
