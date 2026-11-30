using System.Globalization;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Pmvni.Agentes;
using Pmvni.Composicao.Web;

namespace Pmvni.App;

/// <summary>Ajustes › Modelos da análise: os grupos do plugin escolhido (analise-chatgpt ou analise-claude), lidos do <c>grupos.json</c> dele, com o modelo
/// e o esforço de cada grupo e da auditoria final (<see cref="PerfisDoPlugin"/>). A escolha fica nos dados do Editor (<see cref="PastaDados.Raiz"/>).</summary>
public sealed partial class MainWindow
{
    void IniciarModelosDaAnalise()
    {
        var p = PaginaDeAjustes;
        p.GruposDoPlugin.SizeChanged += (_, e) => DistribuirCartoes(p.GruposDoPlugin, e.NewSize.Width, 255, 3);
        p.CategoriaMostrada += async tag =>
        {
            if (tag != CategoriasAjustes.Modelos) return;
            await LerPecasAsync();
            MostrarModelosDaAnalise();
            // 2026-11-30: a lista guardada (ou a reserva) aparece na hora; a da conta é relida em seguida e a seção é remontada.
            if (await AtualizarListasAntigasAsync(FonteIa.Codex, FonteIa.ClaudeCode, FonteIa.AnthropicApi)) MostrarModelosDaAnalise();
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

    /// <summary>Monta a seção: os grupos do plugin escolhido.</summary>
    void MostrarModelosDaAnalise()
    {
        if (fechada) return;
        MostrarGruposDoPlugin(PaginaDeAjustes);
    }

    Provedor ProvedorDaAnalise => ajustes.PluginDaAnalise == "claude" ? Provedor.Claude : Provedor.ChatGpt;

    void MostrarGruposDoPlugin(PaginaAjustes pagina)
    {
        pagina.GruposDoPlugin.Children.Clear();
        var provedor = ProvedorDaAnalise;
        if (pecasAgentes.SkillDoPlugin(provedor) is not { } skill)
        {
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
            PerfilDoPlugin Instalado(PerfilDoPlugin p) => provedor == Provedor.Claude || ids.Count == 0 || ids.Contains(p.Modelo) ? p
                : ModelosInstalados.FamiliaDe(p.Modelo) is { } f && ModelosInstalados.MaisNovo(ids, f) is { } novo ? p with { Modelo = novo } : p;
            SeletoresPerfilPlugin Seletores(string chave, string nome, System.Text.Json.JsonElement perfil)
            {
                var padrao = Instalado(new PerfilDoPlugin(perfil.GetProperty("modelo").GetString()!, perfil.GetProperty("esforco").GetString()!));
                var seletores = new SeletoresPerfilPlugin();
                seletores.Configurar(nome, Instalado(escolhas.GetValueOrDefault(chave) ?? padrao), padrao, catalogo, escolhido =>
                {
                    try
                    {
                        PerfisDoPlugin.Escolher(PastaDados.Raiz, chave, escolhido, padrao, provedor);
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
            pagina.ResumoGrupos.Text = $"{cartoes.Count} grupos · {secoes.Count} verificações";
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
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Text.Json.JsonException or KeyNotFoundException or InvalidOperationException or FormatException or InvalidDataException)
        {
            pagina.ResumoGrupos.Text = "Não foi possível ler os grupos do plugin. Confira a instalação em Kit PMVNI.";
        }
    }
}
