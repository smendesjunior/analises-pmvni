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
        p.CaixaPreDefinicao.SelectionChanged += (_, _) =>
        {
            if (montandoPreDefinicao || p.CaixaPreDefinicao.SelectedItem is not ComboBoxItem { Tag: string id } || id == PreDefinicoesModelos.Personalizada) return;
            // A escolha atualiza apenas os valores dos cartões, sem remover o item em uso pelo WinUI.
            aplicarPreDefinicao?.Invoke(id);
        };
        p.CaixaPluginDoComparativo.SelectionChanged += (_, _) =>
        {
            if (montandoComparativo || p.CaixaPluginDoComparativo.SelectedItem is not ComboBoxItem { Tag: string tag }) return;
            var provedor = tag == "claude" ? Provedor.Claude : Provedor.ChatGpt;
            try { AjustesDoComparativo.EscolherPlugin(PastaDados.Raiz, provedor); }
            catch (Exception erro) when (erro is IOException or UnauthorizedAccessException)
            {
                p.ResumoComparativo.Text = "Não foi possível salvar o plugin do comparativo. " + erro.Message;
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
        if (fechada || PaginaDeAjustes.CategoriaAtual != CategoriasAjustes.Modelos || AguardarSeletoresDeModelo()) return;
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

    /// <summary>2026-12-06: o perfil do comparativo como roda neste computador: no Codex, modelo que ele não conhece vira o mais novo
    /// da mesma família (como nos grupos da análise).</summary>
    PerfilComparativo PerfilDoComparativo(Provedor provedor, IReadOnlyList<ModeloIa>? catalogo = null)
    {
        var perfil = AjustesDoComparativo.Perfil(PastaDados.Raiz, provedor);
        if (provedor == Provedor.Claude) return perfil;
        var ids = (catalogo ?? ModelosDoProvedor(provedor)).Select(m => m.Id).ToList();
        return ids.Count == 0 || ids.Contains(perfil.Modelo) ? perfil
            : ModelosInstalados.FamiliaDe(perfil.Modelo) is { } f && ModelosInstalados.MaisNovo(ids, f) is { } novo ? perfil with { Modelo = novo } : perfil;
    }

    /// <summary>2026-12-06: Ajustes › Modelos da análise › Comparativo de projetos: o plugin (comparativo-chatgpt ou comparativo-claude) e
    /// o modelo e a inteligência dele (<see cref="AjustesDoComparativo"/>, nos dados do Editor).</summary>
    void MostrarComparativoDoPlugin(PaginaAjustes pagina)
    {
        if (fechada) return;
        var provedor = AjustesDoComparativo.Plugin(PastaDados.Raiz);
        montandoComparativo = true;
        try { pagina.CaixaPluginDoComparativo.SelectedIndex = provedor == Provedor.Claude ? 1 : 0; }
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
    bool montandoPreDefinicao;

    Provedor ProvedorDaAnalise => ajustes.PluginDaAnalise switch { "claude" => Provedor.Claude, "antigravity" => Provedor.Antigravity, _ => Provedor.ChatGpt };

    void MostrarGruposDoPlugin(PaginaAjustes pagina)
    {
        pagina.GruposDoPlugin.Children.Clear();
        aplicarPreDefinicao = null;
        var provedor = ProvedorDaAnalise;
        if (pecasAgentes.SkillDoPlugin(provedor) is not { } skill)
        {
            MontarPreDefinicoes(pagina, provedor, [], new Dictionary<string, PerfilDoPlugin>());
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
            var ids = catalogo.Select(m => m.Id).ToList();
            PerfilDoPlugin Instalado(PerfilDoPlugin p) => provedor != Provedor.ChatGpt || ids.Count == 0 || ids.Contains(p.Modelo) ? p
                : ModelosInstalados.FamiliaDe(p.Modelo) is { } f && ModelosInstalados.MaisNovo(ids, f) is { } novo ? p with { Modelo = novo } : p;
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
                        MarcarPreDefinicao(pagina.CaixaPreDefinicao, provedor, catalogo, atuais);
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
            var modeloCartao = (DataTemplate)pagina.Resources["ModeloGrupoAnalise"];
            foreach (var cartao in cartoes)
                pagina.GruposDoPlugin.Children.Add(new ContentPresenter { Content = cartao, ContentTemplate = modeloCartao,
                    HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Stretch });
            DistribuirCartoes(pagina.GruposDoPlugin, pagina.GruposDoPlugin.ActualWidth, 255, 3);
            MontarPreDefinicoes(pagina, provedor, catalogo, atuais);
            aplicarPreDefinicao = id =>
            {
                if (fechada || provedor != ProvedorDaAnalise) return;
                var pre = PreDefinicoesModelos.Do(provedor).FirstOrDefault(x => x.Id == id);
                if (pre is null || PreDefinicoesModelos.Perfis(pre, catalogo, atuais.Keys, provedor) is not { } perfis) return;
                try
                {
                    var novos = perfis.ToDictionary(par => par.Key, par => new PerfilDoPlugin(par.Value.Modelo, par.Value.Esforco));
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
                    pagina.ResumoGrupos.Text = "Não foi possível aplicar a pré-definição " + pre.Nome + ". " + erro.Message;
                    DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
                    {
                        if (!fechada && provedor == ProvedorDaAnalise)
                            MarcarPreDefinicao(pagina.CaixaPreDefinicao, provedor, catalogo, atuais);
                    });
                }
            };
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Text.Json.JsonException or KeyNotFoundException or InvalidOperationException or FormatException or InvalidDataException)
        {
            MontarPreDefinicoes(pagina, provedor, [], new Dictionary<string, PerfilDoPlugin>());
            pagina.ResumoGrupos.Text = "Não foi possível ler os grupos ou os perfis salvos do plugin. Confira a instalação em Kit PMVNI.";
        }
    }

    /// <summary>2026-12-02: os itens do seletor de pré-definição do plugin, com a que as escolhas de agora reproduzem (ou "Personalizada").
    /// Família ausente da lista do provedor: o item fica desabilitado, com o motivo na dica.</summary>
    void MontarPreDefinicoes(PaginaAjustes pagina, Provedor provedor, IReadOnlyList<ModeloIa> catalogo, IReadOnlyDictionary<string, PerfilDoPlugin> atuais)
    {
        var caixa = pagina.CaixaPreDefinicao;
        montandoPreDefinicao = true;
        try
        {
            // O menu pode ainda estar terminando a animação de fechamento. Reutilize os itens,
            // inclusive ao trocar de plugin ou quando uma nova lista de modelos chega em segundo plano.
            var opcoes = PreDefinicoesModelos.Do(provedor);
            while (caixa.Items.Count < opcoes.Count + 1) caixa.Items.Add(new ComboBoxItem());
            for (int i = 0; i < opcoes.Count; i++)
            {
                var pre = opcoes[i];
                var modelo = PreDefinicoesModelos.MaisNovo(catalogo.Select(m => m.Id), pre.Familia, provedor);
                var item = (ComboBoxItem)caixa.Items[i];
                item.Content = pre.Nome;
                item.Tag = pre.Id;
                item.IsEnabled = atuais.Count > 0 && modelo is not null;
                var nomeModelo = modelo is null ? null : catalogo.First(m => m.Id == modelo).Nome;
                Dicas.Aplicar(item, nomeModelo is null ? pre.Nome : $"{pre.Nome} ({nomeModelo})", pre.Descricao,
                    motivo: atuais.Count == 0 ? "Instale o kit PMVNI para consultar os grupos da análise."
                        : modelo is null ? "A lista de modelos deste computador não tem essa família." : null);
            }
            var personalizada = (ComboBoxItem)caixa.Items[opcoes.Count];
            personalizada.Content = "Personalizada";
            personalizada.Tag = PreDefinicoesModelos.Personalizada;
            personalizada.IsEnabled = false;
            Dicas.Aplicar(personalizada, "Personalizada", "Algum grupo foi escolhido à mão. As escolhas continuam guardadas até você aplicar uma pré-definição.");
            for (int i = 0; i < caixa.Items.Count; i++)
                ((ComboBoxItem)caixa.Items[i]).Visibility = i <= opcoes.Count ? Visibility.Visible : Visibility.Collapsed;
            caixa.IsEnabled = atuais.Count > 0;
        }
        finally { montandoPreDefinicao = false; }
        MarcarPreDefinicao(caixa, provedor, catalogo, atuais);
    }

    void MarcarPreDefinicao(ComboBox caixa, Provedor provedor, IReadOnlyList<ModeloIa> catalogo, IReadOnlyDictionary<string, PerfilDoPlugin> atuais)
    {
        var atual = PreDefinicoesModelos.Identificar(atuais.ToDictionary(a => a.Key, a => (a.Value.Modelo, a.Value.Esforco)), catalogo, provedor);
        if (atuais.Count > 0 && caixa.SelectedItem is ComboBoxItem item && Equals(item.Tag, atual)) return;
        montandoPreDefinicao = true;
        try { caixa.SelectedItem = atuais.Count == 0 ? null : caixa.Items.OfType<ComboBoxItem>().FirstOrDefault(i => Equals(i.Tag, atual)); }
        finally { montandoPreDefinicao = false; }
    }
}
