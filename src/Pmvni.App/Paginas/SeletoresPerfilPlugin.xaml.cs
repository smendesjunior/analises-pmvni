using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Pmvni.Agentes;

namespace Pmvni.App;

public sealed partial class SeletoresPerfilPlugin : UserControl
{
    public SeletoresPerfilPlugin() => InitializeComponent();

    internal void Configurar(string etapa, PerfilDoPlugin atual, PerfilDoPlugin padrao,
        IReadOnlyList<ModeloIa> catalogo, Func<PerfilDoPlugin, bool> salvar)
    {
        var modelos = catalogo.ToList();
        foreach (var perfil in new[] { atual, padrao })
            if (!modelos.Any(m => m.Id == perfil.Modelo))
                // 2026-11-29: modelo fora do catálogo (o Codex-LB só lista os seus) ficava só com o nível gravado e o menu
                // "Inteligência" tinha uma opção. Ele recebe os níveis padrão, mais o gravado se for outro.
                modelos.Add(new(perfil.Modelo, CatalogoIa.NomeDe(perfil.Modelo),
                    CatalogoIa.NiveisPadrao.Contains(perfil.Esforco) ? CatalogoIa.NiveisPadrao : [.. CatalogoIa.NiveisPadrao, perfil.Esforco], perfil.Esforco));

        void Exibir(PerfilDoPlugin ativo)
        {
            var modelo = modelos.First(m => m.Id == ativo.Modelo);
            ModeloAtual.Text = Nome(modelo);
            NivelAtual.Text = CatalogoIa.NomeNivel(ativo.Esforco);
            AutomationProperties.SetName(EscolherModelo, $"{etapa}, modelo {ModeloAtual.Text}");
            AutomationProperties.SetName(EscolherNivel, $"{etapa}, inteligência {NivelAtual.Text}");
            EscolherModelo.Flyout = Menu(modelos.Select(m => (m.Id, Nome(m))), modelo.Id, id =>
            {
                var escolhido = modelos.First(m => m.Id == id);
                var niveis = Niveis(escolhido);
                var nivel = niveis.Contains(ativo.Esforco) ? ativo.Esforco
                    : escolhido.NivelPadrao is { } n && niveis.Contains(n) ? n : niveis.First();
                Aplicar(new(id, nivel));
            });
            EscolherNivel.Flyout = Menu(Niveis(modelo).Select(n => (n, CatalogoIa.NomeNivel(n))), ativo.Esforco,
                nivel => Aplicar(ativo with { Esforco = nivel }));
        }

        IReadOnlyList<string> Niveis(ModeloIa m) => m.Niveis.Count > 0 ? m.Niveis : CatalogoIa.NiveisPadrao;
        void Aplicar(PerfilDoPlugin novo) { if (salvar(novo)) Exibir(novo); }
        Exibir(atual);
    }

    /// <summary>2026-11-30: o nome como o app de origem mostra ("GPT-6.2 Sol", "Opus 5.5"; <see cref="CatalogoIa.ComoNoApp"/>).</summary>
    static string Nome(ModeloIa modelo) => modelo.Nome;

    static MenuFlyout Menu(IEnumerable<(string Id, string Nome)> opcoes, string ativo, Action<string> escolher)
    {
        var menu = new MenuFlyout();
        foreach (var (id, nome) in opcoes)
        {
            var item = new RadioMenuFlyoutItem { Text = nome, IsChecked = id == ativo };
            item.Click += (_, _) => escolher(id);
            menu.Items.Add(item);
        }
        return menu;
    }
}

