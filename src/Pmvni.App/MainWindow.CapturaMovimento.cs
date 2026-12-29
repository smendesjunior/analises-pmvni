using System.Diagnostics;
using System.Text.Json;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace Pmvni.App;

public sealed partial class MainWindow
{
    // --captura com PMVNI_CAPTURA_APENAS=movimento. O relógio observa a thread de interface,
    // não os quadros finais do monitor. Não injeta eventos de mouse nem acessa um processo.
    async Task MedirMovimentoAsync(string pasta)
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("PMVNI_DADOS_DIR")))
            throw new InvalidOperationException("Use um perfil de teste.");
        TrilhoModulos.Expandido = false;
        await MudarModuloAsync(Modulo.Relatorios);
        await Task.Delay(700);
        var resultados = new List<object>();
        var quadros = new List<double>(64);
        var relogio = new Stopwatch();
        void Quadro(object? _, object args) => quadros.Add(relogio.Elapsed.TotalMilliseconds);
        async Task Medir(string acao, int rodada, Func<Task> executar)
        {
            quadros.Clear();
            CompositionTarget.Rendering += Quadro;
            relogio.Restart();
            double retorno;
            try
            {
                await executar();
                retorno = relogio.Elapsed.TotalMilliseconds;
                await Task.Delay(330);
            }
            finally { CompositionTarget.Rendering -= Quadro; }
            if (quadros.Count < 2) throw new InvalidOperationException("A janela não recebeu eventos de renderização.");
            var intervalos = quadros.Zip(quadros.Skip(1), (a,b) => b - a).Order().ToArray();
            resultados.Add(new { acao, rodada, retorno, primeiro = quadros[0], amostras = quadros.Count,
                p95 = intervalos[(int)((intervalos.Length-1)*.95)], maior = intervalos[^1],
                acima33 = intervalos.Count(t => t > 33.4) });
        }
        // Uma janela de ensaio fora da tela não deve abrir o menu no monitor do usuário.
        var menu = new MenuFlyout { ShouldConstrainToRootBounds = true };
        foreach (var nome in new[] { "Abrir", "Duplicar", "Renomear", "Copiar caminho", "Excluir", "Propriedades" })
            menu.Items.Add(new MenuFlyoutItem { Text = nome });
        var botao = TrilhoModulos.Botao(Modulo.Relatorios)!;
        var vidro = (Border)TrilhoModulos.FindName("Vidro");
        void ConferirTrilho(bool aberto)
        {
            if ((vidro.Visibility == Visibility.Visible) != aberto ||
                Math.Abs(vidro.Opacity - (aberto ? 1 : 0)) > .01 || vidro.Scale != System.Numerics.Vector3.One ||
                TrilhoModulos.EmPrevia != aberto)
                throw new InvalidOperationException($"O trilho não concluiu a transição após {resultados.Count} medições. " +
                    $"Aberto esperado={aberto}, prévia={TrilhoModulos.EmPrevia}, visibilidade={vidro.Visibility}, " +
                    $"opacidade={vidro.Opacity}, escala={vidro.Scale}, tempo={relogio.ElapsedMilliseconds} ms.");
        }
        for (int i = 0; i < 7; i++)
        {
            await Medir("ajustes", i, () => MudarModuloAsync(Modulo.Ajustes));
            await Medir("trilho", i, () => { TrilhoModulos.AbrirPrevia(); return Task.CompletedTask; });
            ConferirTrilho(true);
            await Medir("recolher", i, () => { TrilhoModulos.FecharPrevia(); return Task.CompletedTask; });
            ConferirTrilho(false);
            await Medir("menu", i, () => { menu.ShowAt(botao); return Task.CompletedTask; });
            if (!menu.IsOpen) throw new InvalidOperationException("O menu não abriu.");
            menu.Hide();
            await Task.Delay(220);
            await Medir("apontar", i, () => {
                if (!VisualStateManager.GoToState(botao, "PointerOver", true) ||
                    (Movimento.Permitido && (!Movimento.AplicarEscalaBotao(botao, false, true) ||
                        Movimento.EscalaDestino(botao) <= 1)))
                    throw new InvalidOperationException("O botão não recebeu a animação.");
                return Task.CompletedTask;
            });
            VisualStateManager.GoToState(botao, "Normal", true);
            if (Movimento.Permitido) Movimento.AplicarEscalaBotao(botao, false, false);
            await Task.Delay(200);
            await Medir("relatorios", i, () => MudarModuloAsync(Modulo.Relatorios));
            var cartao = R.TextoVazio.Clicaveis.Where(b => b.IsLoaded && b.IsEnabled).ElementAt(i % 3);
            var superficie = (Grid)VisualTreeHelper.GetChild(cartao, 0);
            var posicao = superficie.Translation;
            await Medir("cartao", i, () => {
                if (!VisualStateManager.GoToState(cartao, "PointerOver", true) ||
                    (Movimento.Permitido && superficie.ActualTheme != ElementTheme.Dark && superficie.BackgroundTransition is null))
                    throw new InvalidOperationException("O cartão não recebeu o realce.");
                return Task.CompletedTask;
            });
            if (superficie.Translation != posicao || superficie.Scale != System.Numerics.Vector3.One ||
                Movimento.GetPressao(cartao) || !VisualStateManager.GoToState(cartao, "Normal", true))
                throw new InvalidOperationException("O cartão se moveu ao apontar.");
            await Task.Delay(120);
        }
        TrilhoModulos.AbrirPrevia();
        await Task.Delay(100);
        TrilhoModulos.FecharPrevia();
        await Task.Delay(55);
        TrilhoModulos.AbrirPrevia();
        await Task.Delay(420);
        ConferirTrilho(true);
        await File.WriteAllTextAsync(Path.Combine(pasta, "movimento.json"),
            JsonSerializer.Serialize(new { animacoes = Movimento.Permitido, vidro = Movimento.TransparenciaPermitida,
                escala = Raiz.XamlRoot.RasterizationScale, resultados }));
    }
}
