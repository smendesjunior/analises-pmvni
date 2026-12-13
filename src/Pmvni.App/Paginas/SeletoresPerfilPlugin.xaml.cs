using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Pmvni.Agentes;

namespace Pmvni.App;

public sealed partial class SeletoresPerfilPlugin : UserControl
{
    public SeletoresPerfilPlugin() => InitializeComponent();

    /// <summary>Devolve a atualização visual usada depois de gravar uma pré-definição em lote.</summary>
    internal Action<PerfilDoPlugin> Configurar(string etapa, PerfilDoPlugin atual, PerfilDoPlugin padrao,
        IReadOnlyList<ModeloIa> catalogo, Func<PerfilDoPlugin, bool> salvar)
    {
        var modelos = catalogo.ToList();
        foreach (var perfil in new[] { atual, padrao })
            if (!modelos.Any(m => m.Id == perfil.Modelo))
                // 2026-11-29: modelo fora do catálogo (o Codex-LB só lista os seus) ficava só com o nível gravado e o menu
                // "Inteligência" tinha uma opção. Ele recebe os níveis padrão, mais o gravado se for outro.
                modelos.Add(new(perfil.Modelo, CatalogoIa.NomeDe(perfil.Modelo),
                    CatalogoIa.NiveisPadrao.Contains(perfil.Esforco) ? CatalogoIa.NiveisPadrao : [.. CatalogoIa.NiveisPadrao, perfil.Esforco], perfil.Esforco));

        var ativo = atual;
        void Exibir(PerfilDoPlugin perfil)
        {
            ativo = perfil;
            var modelo = modelos.First(m => m.Id == ativo.Modelo);
            ModeloAtual.Text = modelo.Nome;
            NivelAtual.Text = CatalogoIa.NomeNivel(ativo.Esforco);
            AutomationProperties.SetName(EscolherModelo, $"{etapa}, modelo {ModeloAtual.Text}");
            AutomationProperties.SetName(EscolherNivel, $"{etapa}, inteligência {NivelAtual.Text}");
        }

        void Aplicar(PerfilDoPlugin novo)
        {
            if (novo == ativo || !salvar(novo)) return;
            Exibir(novo);
        }

        // O WinUI ainda usa o menu durante o Click e o fechamento. Mantenha os dois flyouts
        // ligados aos mesmos botões e só monte os itens na abertura, com o perfil vigente.
        EscolherModelo.Flyout = Menu(() => modelos.Select(m => (m.Id, m.Nome)), () => ativo.Modelo, id =>
        {
            var escolhido = modelos.First(m => m.Id == id);
            var niveis = Niveis(escolhido);
            var nivel = niveis.Contains(ativo.Esforco) ? ativo.Esforco
                : escolhido.NivelPadrao is { } n && niveis.Contains(n) ? n : niveis[0];
            Aplicar(new(id, nivel));
        });
        EscolherNivel.Flyout = Menu(() => Niveis(modelos.First(m => m.Id == ativo.Modelo)).Select(n => (n, CatalogoIa.NomeNivel(n))),
            () => ativo.Esforco, nivel => Aplicar(ativo with { Esforco = nivel }));
        Exibir(atual);
        return Exibir;
    }

    static IReadOnlyList<string> Niveis(ModeloIa m) => m.Niveis.Count > 0 ? m.Niveis : CatalogoIa.NiveisPadrao;

    internal MenuFlyout? MenuAberto => EscolherModelo.Flyout is MenuFlyout { IsOpen: true } modelo ? modelo
        : EscolherNivel.Flyout is MenuFlyout { IsOpen: true } nivel ? nivel : null;

    static MenuFlyout Menu(Func<IEnumerable<(string Id, string Nome)>> opcoes, Func<string> ativo, Action<string> escolher)
    {
        var menu = new MenuFlyout();
        // Cada seletor tem seu grupo. Marcar o nível não desmarca o modelo.
        var grupo = Guid.NewGuid().ToString("N");
        menu.Opening += (_, _) =>
        {
            menu.Items.Clear();
            var selecionado = ativo();
            foreach (var (id, nome) in opcoes())
            {
                var item = new RadioMenuFlyoutItem { GroupName = grupo, Text = nome, IsChecked = id == selecionado };
                Dicas.Aplicar(item, item.Text, "Aplica esta opção à etapa de análise selecionada.");
                item.Click += (_, _) => escolher(id);
                menu.Items.Add(item);
            }
        };
        return menu;
    }
}

