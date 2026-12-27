using Microsoft.UI.Xaml.Controls;
using Pmvni.Agentes;
using Pmvni.App.Cad;

namespace Pmvni.App;

public sealed partial class MainWindow
{
    string[] modelosAgy = CatalogoIa.ModelosAntigravity.SelectMany(m => m.Niveis.Select(n => m.Id + "-" + n)).ToArray();
    IReadOnlyList<ModeloPrancha> opcoesPrancha = [];
    bool preenchendoPranchas, agyLido, lendoAgy;

    async Task AtualizarAgyPranchasAsync(Pecas p)
    {
        if (fechada || lendoAgy || p.Antigravity is null) return;
        lendoAgy = true;
        try
        {
            var (codigo, texto) = await ExecucaoProcesso.RodarAsync(p.Antigravity, ["models"], IaDespacho.PastaVazia(),
                ModeloPrancha.AmbienteAntigravity, TimeSpan.FromSeconds(25), vidaCad.Token);
            var ids = ModeloPrancha.DoAgy(texto).ToArray();
            if (codigo == 0 && ids.Length > 0 && !fechada)
            {
                modelosAgy = ids;
                agyLido = true;
                if (PaginaDeAjustes.CategoriaAtual == CategoriasAjustes.Modelos && !AguardarSeletoresDeModelo())
                    MostrarModelosPrancha();
            }
        }
        catch (Exception e) { System.Diagnostics.Debug.WriteLine(e.Message); }
        finally { lendoAgy = false; }
    }

    IReadOnlyList<ModeloPrancha> CatalogoPrancha() =>
        ModeloPrancha.Opcoes(CatalogoDeModelos.Lista(FonteIa.Codex).Modelos,
            CatalogoDeModelos.Lista(FonteIa.ClaudeCode).Modelos.Concat(CatalogoDeModelos.Lista(FonteIa.AnthropicApi).Modelos), modelosAgy);

    void MostrarModelosPrancha()
    {
        var p = PaginaDeAjustes;
        var opcoes = CatalogoPrancha();
        p.EstadoModelosPrancha.Text = "Cada página usa o modelo escolhido pela conta do respectivo aplicativo." +
            (agyLido ? "" : " O Antigravity mostra a lista de reserva do Editor.");
        if (opcoes.SequenceEqual(opcoesPrancha)
            && (p.NivelPaginaPdf.SelectedItem as ComboBoxItem)?.Tag as string == ajustes.ModeloPdf
            && (p.NivelPaginaCad.SelectedItem as ComboBoxItem)?.Tag as string == ajustes.ModeloCad) return;
        opcoesPrancha = opcoes;
        preenchendoPranchas = true;
        try
        {
            Montar(p.ModeloPaginaCad, p.NivelPaginaCad, ModeloPrancha.Ler(ajustes.ModeloCad));
            Montar(p.ModeloPaginaPdf, p.NivelPaginaPdf, ModeloPrancha.Ler(ajustes.ModeloPdf));
        }
        finally { preenchendoPranchas = false; }

        void Montar(ComboBox caixa, ComboBox nivel, ModeloPrancha atual)
        {
            caixa.Items.Clear();
            foreach (var grupo in opcoes.GroupBy(m => (m.Fonte, m.Id)))
            {
                var m = grupo.FirstOrDefault(x => x.Esforco == "medium" && x.Fonte == Provedor.Antigravity) ?? grupo.First();
                var item = new ComboBoxItem { Content = m.NomeModelo, Tag = m.Chave };
                caixa.Items.Add(item);
                if (grupo.Key == (atual.Fonte, atual.Id)) caixa.SelectedItem = item;
            }
            if (caixa.SelectedIndex < 0)
            {
                var anterior = new ComboBoxItem { Content = atual.NomeModelo + " (fora do catálogo)", Tag = atual.Chave };
                caixa.Items.Add(anterior);
                caixa.SelectedItem = anterior;
            }
            MontarNiveisPrancha(nivel, atual);
        }
    }

    void MontarNiveisPrancha(ComboBox caixa, ModeloPrancha atual)
    {
        caixa.Items.Clear();
        var niveis = opcoesPrancha.Where(m => m.Fonte == atual.Fonte && m.Id == atual.Id);
        foreach (var m in niveis.Append(atual).Distinct())
        {
            var nome = m.Esforco == "" ? "Padrão do app" : CatalogoIa.NomeNivel(m.Esforco);
            var item = new ComboBoxItem { Content = nome, Tag = m.Chave };
            caixa.Items.Add(item);
            if (m == atual) caixa.SelectedItem = item;
        }
        caixa.IsEnabled = caixa.Items.Count > 1;
    }

    void EscolherModeloPrancha(object sender, SelectionChangedEventArgs e)
    {
        if (preenchendoPranchas || sender is not ComboBox { SelectedItem: ComboBoxItem { Tag: string chave } }) return;
        var p = PaginaDeAjustes;
        bool pdf = ReferenceEquals(sender, p.ModeloPaginaPdf) || ReferenceEquals(sender, p.NivelPaginaPdf);
        if (ReferenceEquals(sender, p.ModeloPaginaPdf) || ReferenceEquals(sender, p.ModeloPaginaCad))
        {
            preenchendoPranchas = true;
            try { MontarNiveisPrancha(pdf ? p.NivelPaginaPdf : p.NivelPaginaCad, ModeloPrancha.Ler(chave)); }
            finally { preenchendoPranchas = false; }
        }
        if (pdf) ajustes.ModeloPdf = chave;
        else ajustes.ModeloCad = chave;
        SalvarAjustes();
        if (pdf) AtualizarModeloPdf();
    }

    Task<RespostaIaCad> ConsultarCadEscolhidoAsync(ModeloPrancha modelo, Pecas pecas, string instrucoes, string contexto, CancellationToken ct, bool json = true)
    {
        if (contexto.Length > IaCad.LimiteContexto) throw new InvalidOperationException("Reduza a seleção do CAD.");
        return PerguntarPranchaAsync(pecas, modelo, IaCad.MontarPedido(instrucoes, contexto, json), [], ct);
    }

    async Task<RespostaIaCad> PerguntarPranchaAsync(Pecas pecas, ModeloPrancha modelo, string pedido, List<string> imagens, CancellationToken ct)
    {
        IReadOnlyList<string> rotaCodex = [];
        if (modelo.Fonte == Provedor.ChatGpt)
        {
            var rota = RotaCodex.Resolver(ModoAcesso.Conta, ajustes.RotaCodex, pecas.CodexHome);
            if (rota.Recusa is { } recusa) throw new InvalidOperationException(recusa);
            rotaCodex = RotaCodex.ArgumentosConta(rota.Rota!);
        }
        var (texto, tokens) = await Task.Run(() => modelo.ConsultarAsync(pecas, pedido, imagens, rotaCodex, ct), ct);
        return new(texto, modelo.Nome) { Tokens = tokens };
    }
}
